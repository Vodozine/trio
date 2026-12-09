using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Trio;

// Windows half of the first native-environment proof (docs/HARBOUR-NATIVE-AGREEMENT.md).
class NativeTests
{
    static int passed;
    static void Check(bool ok,string name) {if(!ok) throw new Exception("FAIL "+name);passed++;Console.WriteLine("PASS "+name);}
    static string Refusal(Action a) {try {a();} catch(NativeRefusal r) {return r.Reason;} return null;}

    // Independent table-driven CRC-32 (the module computes bitwise, with no table).
    static readonly uint[] table=Enumerable.Range(0,256).Select(n=>{uint c=(uint)n;for(int k=0;k<8;k++) c=(c&1)!=0?0xEDB88320u^(c>>1):c>>1;return c;}).ToArray();
    static uint Crc(byte[] d) {uint c=0xFFFFFFFF;foreach(byte b in d) c=table[(c^b)&0xFF]^(c>>8);return ~c;}

    static byte[] Rehash(byte[] p,out string sha) {sha=NativeShip.Hash(p);return p;}

    static int Main(string[] args)
    {
        try {
            string dir=args[0];
            var kept=File.ReadAllLines(Path.Combine(dir,"kept.txt")).Where(l=>l.Trim()!="").ToDictionary(l=>l.Split(' ')[0],l=>l.Split(' ')[1].Trim());
            byte[] le=File.ReadAllBytes(Path.Combine(dir,"crc32-le.trioshp")),be=File.ReadAllBytes(Path.Combine(dir,"crc32-be.trioshp")),liar=File.ReadAllBytes(Path.Combine(dir,"crc32-liar.trioshp"));
            var grant=new NativeGrant(4096,65536,1<<20);
            Check(IntPtr.Size==8,"host is a 64-bit process");

            var shipLe=NativeShip.Read(le,kept["crc32-le"]);var shipBe=NativeShip.Read(be,kept["crc32-be"]);
            Check(kept["crc32-le"]!=kept["crc32-be"],"two independently built variants have their own hashes");

            byte[] nine=System.Text.Encoding.ASCII.GetBytes("123456789");
            var r9=NativeRun.Run(shipLe,grant,nine,9,1000,4);
            Check(BitConverter.ToUInt32(r9.Output,0)==0xCBF43926u,"standard check vector 123456789 = CBF43926");
            var r9b=NativeRun.Run(shipBe,grant,nine,9,1000,4);
            Check(r9b.Output.SequenceEqual(r9.Output.Reverse()),"big-endian variant changes the result without rebuilding Mother");

            var rng=new Random(1977);
            foreach(int size in new[]{0,1,7,1000,65537}) {
                var data=new byte[size];rng.NextBytes(data);uint want=Crc(data);
                int lastYields=-1;bool yieldsDiffer=false;
                foreach(int chunk in new[]{1,3,4096}) foreach(ulong budget in new ulong[]{1,13,100000}) {
                    if(size>20000 && chunk==1) continue;
                    var o=NativeRun.Run(shipLe,grant,data,chunk,budget,4);
                    if(BitConverter.ToUInt32(o.Output,0)!=want) Check(false,"size "+size+" chunk "+chunk+" budget "+budget);
                    if(lastYields>=0 && o.Yields!=lastYields) yieldsDiffer=true;lastYields=o.Yields;
                }
                Check(true,"size "+size+": all chunkings and allowances agree with host CRC "+want.ToString("X8"));
                if(size>=1000) Check(yieldsDiffer,"size "+size+": work allowance changes yield count, not result");
            }

            string s;
            var p=(byte[])le.Clone();p[12]=0x4C;p[13]=0x01;Check(Refusal(()=>NativeShip.Read(Rehash(p,out s),s))=="wrong architecture","wrong architecture refused");
            p=(byte[])le.Clone();p[8]=2;Check(Refusal(()=>NativeShip.Read(Rehash(p,out s),s))=="unsupported interface version","wrong version refused");
            p=le.Take(le.Length-10).ToArray();Check(Refusal(()=>NativeShip.Read(Rehash(p,out s),s))=="truncated payload","truncated payload refused");
            p=le.Take(40).ToArray();Check(Refusal(()=>NativeShip.Read(Rehash(p,out s),s))=="truncated header","truncated header refused");
            p=(byte[])le.Clone();p[200]^=0xFF;Check(Refusal(()=>NativeShip.Read(p,kept["crc32-le"]))=="hash differs from kept cargo","changed bytes under old hash refused");
            p=(byte[])le.Clone();BitConverter.GetBytes((ulong)(le.Length-64)).CopyTo(p,24);Check(Refusal(()=>NativeShip.Read(Rehash(p,out s),s))=="entry outside payload","out-of-range entry refused");
            p=(byte[])le.Clone();p[50]=1;Check(Refusal(()=>NativeShip.Read(Rehash(p,out s),s))=="reserved header bytes not zero","non-zero reserved refused");
            Check(Refusal(()=>new NativeInstance(shipLe,new NativeGrant(8,65536,1<<20)).Dispose())=="insufficient scratch grant","insufficient scratch refused before entry");
            Check(NativeInstance.LiveRegions==0,"refused grant held no memory");
            var shipLiar=NativeShip.Read(liar,kept["crc32-liar"]);
            Check(Refusal(()=>NativeRun.Run(shipLiar,grant,nine,9,1000,4))=="invalid returned count: consumed","invalid returned count refused");
            Check(Refusal(()=>NativeRun.Run(shipLe,grant,nine,9,0,4))=="zero-progress yield","zero work allowance refused as zero progress");

            // Lifetime: state lives in scratch, Stop clears it, a second instance starts fresh.
            using(var a=new NativeInstance(shipLe,grant)) {
                Check(a.ScratchSnapshot().All(b=>b==0),"scratch zeroed before Start");
                a.Start();var snap=a.ScratchSnapshot();
                Check(BitConverter.ToUInt32(snap,0)==0x31435243u && a.StateUsed==16,"Start initialised 16 bytes of state in scratch");
                a.Step(nine,0,5,false,new byte[0],100);
                a.Stop();Check(a.ScratchSnapshot().Take(12).All(b=>b==0),"Stop dropped logical state");
                Check(Refusal(()=>a.Step(nine,0,1,false,new byte[0],10))=="step outside Start/Stop","no Step after Stop");
            }
            Check(NativeInstance.LiveRegions==0 && NativeInstance.LiveBytes==0,"all grants released (0 regions, 0 bytes held)");
            var again=NativeRun.Run(shipLe,grant,nine,4,3,4);
            Check(BitConverter.ToUInt32(again.Output,0)==0xCBF43926u && NativeInstance.LiveRegions==0,"fresh instance after release gives the same answer and releases again");

            Console.WriteLine("Native Windows proof: "+passed+" checks passed.");
            return 0;
        } catch(Exception e) {Console.WriteLine(e.Message);Console.WriteLine("Native Windows proof failed after "+passed+" checks.");return 1;}
    }
}
