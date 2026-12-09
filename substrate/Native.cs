using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Trio
{
    // The Windows hand for version-1 native ships (docs/HARBOUR-NATIVE-AGREEMENT.md).
    // Trusted, cooperative modules only: this validates before entry and checks every
    // returned count, but it cannot contain a module that overwrites memory or never returns.

    public class NativeRefusal : Exception
    {
        public readonly string Reason;
        public NativeRefusal(string reason) : base(reason) {Reason=reason;}
    }

    // What an environment field grants one instance.
    public struct NativeGrant
    {
        public ulong Scratch, Stack, CodeLimit;
        public NativeGrant(ulong scratch,ulong stack,ulong codeLimit) {Scratch=scratch;Stack=stack;CodeLimit=codeLimit;}
    }

    public class NativeShip
    {
        public const int HeaderBytes=64;
        public readonly byte[] Payload;
        public readonly ulong Entry, ScratchNeed, StackNeed;
        public readonly string Sha256;

        NativeShip(byte[] payload,ulong entry,ulong scratch,ulong stack,string sha) {Payload=payload;Entry=entry;ScratchNeed=scratch;StackNeed=stack;Sha256=sha;}

        public static string Hash(byte[] bytes)
        {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }

        // Validates the whole package against the kept hash. Any failure refuses; nothing is entered.
        public static NativeShip Read(byte[] package,string expectedSha256)
        {
            if(package==null || package.Length<HeaderBytes) throw new NativeRefusal("truncated header");
            string sha=Hash(package);
            if(expectedSha256==null || sha!=expectedSha256.ToLowerInvariant()) throw new NativeRefusal("hash differs from kept cargo");
            if(System.Text.Encoding.ASCII.GetString(package,0,8)!="TRIOSHP1") throw new NativeRefusal("not a Trio ship");
            if(BitConverter.ToUInt32(package,8)!=1) throw new NativeRefusal("unsupported interface version");
            if(BitConverter.ToUInt16(package,12)!=0x8664) throw new NativeRefusal("wrong architecture");
            if(BitConverter.ToUInt16(package,14)!=0) throw new NativeRefusal("unsupported flags");
            for(int i=48;i<64;i++) if(package[i]!=0) throw new NativeRefusal("reserved header bytes not zero");
            ulong length=BitConverter.ToUInt64(package,16),entry=BitConverter.ToUInt64(package,24);
            ulong scratch=BitConverter.ToUInt64(package,32),stack=BitConverter.ToUInt64(package,40);
            if(length==0 || length>(ulong)(package.Length-HeaderBytes)) throw new NativeRefusal("truncated payload");
            if(length!=(ulong)(package.Length-HeaderBytes)) throw new NativeRefusal("package length disagrees with header");
            if(entry>=length) throw new NativeRefusal("entry outside payload");
            var payload=new byte[length];Buffer.BlockCopy(package,HeaderBytes,payload,0,(int)length);
            return new NativeShip(payload,entry,scratch,stack,sha);
        }
    }

    public enum NativeStatus : uint {Done=0,Yield=1,NeedInput=2,NeedOutput=3}

    public class NativeInstance : IDisposable
    {
        // Allocation accounting across all instances: what is still held right now.
        public static int LiveRegions {get {return live;}}
        public static long LiveBytes {get {return liveBytes;}}
        static int live;static long liveBytes;

        const uint MEM_COMMIT=0x1000,MEM_RESERVE=0x2000,MEM_RELEASE=0x8000;
        const uint PAGE_READWRITE=0x04,PAGE_EXECUTE_READ=0x20;
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr VirtualAlloc(IntPtr a,UIntPtr size,uint type,uint protect);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool VirtualProtect(IntPtr a,UIntPtr size,uint protect,out uint old);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool VirtualFree(IntPtr a,UIntPtr size,uint type);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool FlushInstructionCache(IntPtr p,IntPtr a,UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate uint EntryFn(IntPtr call);

        public const int CallBytes=120;
        IntPtr code,scratch,record;ulong codeSize,scratchSize;
        EntryFn entry;bool started,stopped;
        public readonly ulong ScratchGranted;
        public ulong StateUsed {get;private set;}

        public NativeInstance(NativeShip ship,NativeGrant grant)
        {
            if(IntPtr.Size!=8) throw new NativeRefusal("host is not a 64-bit process");
            if(ship.ScratchNeed>grant.Scratch) throw new NativeRefusal("insufficient scratch grant");
            if(ship.StackNeed>grant.Stack) throw new NativeRefusal("insufficient stack grant");
            if((ulong)ship.Payload.Length>grant.CodeLimit) throw new NativeRefusal("code exceeds grant");
            if(grant.Scratch>int.MaxValue) throw new NativeRefusal("scratch grant exceeds this hand's budget");
            // Windows supplies the stack from the calling thread (1 MB default); the grant is checked, not separately mapped.
            codeSize=(ulong)ship.Payload.Length;scratchSize=grant.Scratch;ScratchGranted=grant.Scratch;
            code=Alloc(codeSize);
            Marshal.Copy(ship.Payload,0,code,ship.Payload.Length);
            uint old;if(!VirtualProtect(code,(UIntPtr)codeSize,PAGE_EXECUTE_READ,out old)) {Dispose();throw new NativeRefusal("could not mark code executable");}
            FlushInstructionCache(GetCurrentProcess(),code,(UIntPtr)codeSize);
            scratch=Alloc(scratchSize);   // VirtualAlloc returns zeroed pages
            record=Alloc(CallBytes);
            entry=(EntryFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(code.ToInt64()+(long)ship.Entry),typeof(EntryFn));
        }

        static IntPtr Alloc(ulong size)
        {
            if(size==0) size=1;
            IntPtr p=VirtualAlloc(IntPtr.Zero,(UIntPtr)size,MEM_COMMIT|MEM_RESERVE,PAGE_READWRITE);
            if(p==IntPtr.Zero) throw new NativeRefusal("host could not supply memory");
            live++;liveBytes+=(long)size;return p;
        }
        static void Free(ref IntPtr p,ulong size)
        {
            if(p==IntPtr.Zero) return;
            if(size==0) size=1;
            VirtualFree(p,UIntPtr.Zero,MEM_RELEASE);live--;liveBytes-=(long)size;p=IntPtr.Zero;
        }

        public struct Result {public NativeStatus Status;public ulong Consumed,Written,WorkDone;}

        // One checked entry. Only the four returned fields may change in the record.
        Result Enter(uint op,uint flags,IntPtr input,ulong inputLen,IntPtr output,ulong outputCap,ulong budget)
        {
            if(entry==null) throw new NativeRefusal("instance released");
            var before=new byte[CallBytes];
            Put(before,0,1u);Put(before,4,(uint)CallBytes);Put(before,8,op);Put(before,12,flags);
            Put(before,16,(ulong)input.ToInt64());Put(before,24,inputLen);Put(before,32,(ulong)output.ToInt64());Put(before,40,outputCap);
            Put(before,48,(ulong)scratch.ToInt64());Put(before,56,scratchSize);Put(before,88,budget);
            Marshal.Copy(before,0,record,CallBytes);
            uint status=entry(record);
            var after=new byte[CallBytes];Marshal.Copy(record,after,0,CallBytes);
            for(int i=0;i<CallBytes;i++) {
                bool returned=(i>=64 && i<88) || (i>=96 && i<104);
                if(!returned && after[i]!=before[i]) throw new NativeRefusal("module changed a supplied call field");
            }
            var r=new Result{Consumed=BitConverter.ToUInt64(after,64),Written=BitConverter.ToUInt64(after,72),WorkDone=BitConverter.ToUInt64(after,96)};
            ulong state=BitConverter.ToUInt64(after,80);
            if((status&0x80000000u)!=0) throw new NativeRefusal("module reported error 0x"+status.ToString("X8"));
            if(r.Consumed>inputLen) throw new NativeRefusal("invalid returned count: consumed");
            if(r.Written>outputCap) throw new NativeRefusal("invalid returned count: written");
            if(state>scratchSize) throw new NativeRefusal("invalid returned count: state");
            if(r.WorkDone>budget) throw new NativeRefusal("invalid returned count: work");
            if(op!=2 && (status!=0 || r.Consumed!=0 || r.Written!=0)) throw new NativeRefusal("start/stop must return success without input or output");
            if(status>3) throw new NativeRefusal("unsupported status "+status);
            StateUsed=state;r.Status=(NativeStatus)status;return r;
        }
        static void Put(byte[] b,int at,uint v) {Buffer.BlockCopy(BitConverter.GetBytes(v),0,b,at,4);}
        static void Put(byte[] b,int at,ulong v) {Buffer.BlockCopy(BitConverter.GetBytes(v),0,b,at,8);}

        public void Start() {if(started) throw new NativeRefusal("already started");Enter(1,0,IntPtr.Zero,0,IntPtr.Zero,0,0);started=true;}
        public void Stop() {if(!started || stopped) return;Enter(3,0,IntPtr.Zero,0,IntPtr.Zero,0,0);stopped=true;}

        // Step with Mother-owned input/output copies; output is published only after checks pass.
        public Result Step(byte[] input,int offset,int length,bool final,byte[] output,ulong budget)
        {
            if(!started || stopped) throw new NativeRefusal("step outside Start/Stop");
            IntPtr inP=IntPtr.Zero,outP=IntPtr.Zero;ulong inSize=(ulong)length,outSize=(ulong)(output==null?0:output.Length);
            try {
                if(length>0) {inP=Alloc(inSize);Marshal.Copy(input,offset,inP,length);}
                if(outSize>0) outP=Alloc(outSize);
                var r=Enter(2,final?1u:0u,inP,inSize,outP,outSize,budget);
                if(r.Written>0) Marshal.Copy(outP,output,0,(int)r.Written);
                return r;
            } finally {Free(ref inP,inSize);Free(ref outP,outSize);}
        }

        // Reads the scratch region: used only by proofs to show it was cleared.
        public byte[] ScratchSnapshot() {var b=new byte[scratchSize];Marshal.Copy(scratch,b,0,(int)scratchSize);return b;}

        public void Dispose()
        {
            try {Stop();} catch(NativeRefusal) {}
            if(scratch!=IntPtr.Zero) Marshal.Copy(new byte[scratchSize],0,scratch,(int)scratchSize);
            entry=null;
            Free(ref record,CallBytes);Free(ref scratch,scratchSize);Free(ref code,codeSize);
        }
    }

    // Mother's scheduler between calls: feeds chunks, grants output, refuses zero progress.
    public static class NativeRun
    {
        public class Outcome {public byte[] Output;public int Calls,Yields,NeedInput,NeedOutput;public ulong ScratchUsed;}

        public static Outcome Run(NativeShip ship,NativeGrant grant,byte[] input,int chunk,ulong budget,int outputCap)
        {
            var o=new Outcome();var produced=new System.Collections.Generic.List<byte>();
            using(var inst=new NativeInstance(ship,grant)) {
                inst.Start();
                int at=0;int grantOut=0;
                while(true) {
                    int len=Math.Min(chunk,input.Length-at);bool final=at+len==input.Length;
                    var outBuf=new byte[grantOut];
                    var r=inst.Step(input,at,len,final,outBuf,budget);o.Calls++;
                    for(ulong i=0;i<r.Written;i++) produced.Add(outBuf[i]);
                    at+=(int)r.Consumed;
                    if(r.Status==NativeStatus.Done) break;
                    bool progress=r.Consumed>0 || r.Written>0;
                    if(r.Status==NativeStatus.Yield) {o.Yields++;if(!progress) throw new NativeRefusal("zero-progress yield");}
                    else if(r.Status==NativeStatus.NeedInput) {o.NeedInput++;if(final && at==input.Length) throw new NativeRefusal("more input requested after final");}
                    else if(r.Status==NativeStatus.NeedOutput) {o.NeedOutput++;if(grantOut>=outputCap) throw new NativeRefusal("output room exhausted");grantOut=outputCap;}
                    if(o.Calls>1000000) throw new NativeRefusal("scheduler call budget exceeded");
                }
                o.ScratchUsed=inst.StateUsed;
                inst.Stop();
            }
            o.Output=produced.ToArray();return o;
        }
    }
}
