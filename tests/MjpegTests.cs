using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using Trio;

// Windows proof of the Motion JPEG decoder ship (harbour-native/mjpeg/mjpeg.rs).
// The judge is independent: ffmpeg's own MJPEG decoder writes each frame's raw
// Y/Cb/Cr planes (no upsampling, no colour conversion). This test repeats only the
// trivial last step the ship also performs (nearest chroma, JFIF equations) and
// compares every pixel. A GDI+ decode is also compared on luminance, where chroma
// upsampling choices (GDI+ smooths across edges) cannot differ.
class MjpegTests
{
    static int passed;
    static void Check(bool ok,string name,string detail="") {Console.WriteLine((ok?"PASS ":"FAIL ")+name+(detail==""?"":": "+detail));if(!ok) throw new Exception("FAIL "+name);passed++;}
    static string Refusal(Action a) {try {a();} catch(NativeRefusal r) {return r.Reason;} return null;}

    static byte[] Request(long atMs,byte[] clip)
    {
        var b=new byte[16+clip.Length];
        System.Text.Encoding.ASCII.GetBytes("TRIOREQ1").CopyTo(b,0);
        BitConverter.GetBytes(atMs).CopyTo(b,8);clip.CopyTo(b,16);return b;
    }

    // The test's own AVI walk: every 00dc/00db chunk inside the movi list, in order.
    static List<byte[]> Frames(byte[] avi)
    {
        var all=new List<byte[]>();
        int movi=-1;
        for(int i=12;i+12<=avi.Length;i++) if(avi[i]=='L'&&avi[i+1]=='I'&&avi[i+2]=='S'&&avi[i+3]=='T'&&avi[i+8]=='m'&&avi[i+9]=='o'&&avi[i+10]=='v'&&avi[i+11]=='i') {movi=i;break;}
        int end=movi+8+BitConverter.ToInt32(avi,movi+4);
        for(int at=movi+12;at+8<=end;) {
            string fcc=System.Text.Encoding.ASCII.GetString(avi,at,4);int size=BitConverter.ToInt32(avi,at+4);
            if(fcc=="00dc"||fcc=="00db") {var f=new byte[size];Buffer.BlockCopy(avi,at+8,f,0,size);all.Add(f);}
            at+=8+size+(size&1);
        }
        return all;
    }

    static Bitmap Gdi(byte[] jpeg) {using(var ms=new MemoryStream(jpeg)) using(var img=Image.FromStream(ms)) return new Bitmap(img);}
    static byte Clamp(double v) {return (byte)Math.Max(0,Math.Min(255,Math.Round(v)));}

    // Ship BMP vs ffmpeg's planes for frame k (320x240, 4:2:0), every channel of every pixel.
    static void CompareFfmpeg(byte[] bmp,byte[] yuv,int k,out double mean,out int max)
    {
        const int w=320,h=240;int stride=(w*3+3)&~3,frame=w*h*3/2,cw=w/2;
        int Y=k*frame,U=Y+w*h,V=U+w*h/4;
        long sum=0;max=0;
        for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
            double yy=yuv[Y+y*w+x],cb=yuv[U+(y/2)*cw+x/2]-128,cr=yuv[V+(y/2)*cw+x/2]-128;
            var want=new[]{Clamp(yy+1.772*cb),Clamp(yy-0.344136*cb-0.714136*cr),Clamp(yy+1.402*cr)};
            int at=54+(h-1-y)*stride+x*3;
            for(int c=0;c<3;c++) {int d=Math.Abs(bmp[at+c]-want[c]);sum+=d;if(d>max) max=d;}
        }
        mean=(double)sum/(w*h*3);
    }

    // Luminance only, against GDI+'s independent decode.
    static void CompareLuma(byte[] bmp,Bitmap want,out double mean,out double max)
    {
        int w=BitConverter.ToInt32(bmp,18),h=BitConverter.ToInt32(bmp,22),stride=(w*3+3)&~3;
        double sum=0;max=0;
        for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
            Color c=want.GetPixel(x,y);int at=54+(h-1-y)*stride+x*3;
            double d=Math.Abs((0.299*bmp[at+2]+0.587*bmp[at+1]+0.114*bmp[at])-(0.299*c.R+0.587*c.G+0.114*c.B));
            sum+=d;if(d>max) max=d;
        }
        mean=sum/(w*h);
    }

    static int Main(string[] args)
    {
        try {
            string dir=args[0];byte[] clip=File.ReadAllBytes(args[1]);byte[] planes=File.ReadAllBytes(args[2]);
            var kept=File.ReadAllLines(Path.Combine(dir,"kept.txt")).Where(l=>l.Trim()!="").ToDictionary(l=>l.Split(' ')[0],l=>l.Split(' ')[1].Trim());
            var ship=NativeShip.Read(File.ReadAllBytes(Path.Combine(dir,"mjpeg.trioshp")),kept["mjpeg"]);
            var grant=new NativeGrant(65536,65536,1<<20);
            int frameCap=FrameBitmap.MaxBytes;
            var frames=Frames(clip);
            Check(frames.Count==5 && planes.Length==5*320*240*3/2,"test's own RIFF walk finds 5 frames; ffmpeg decoded 5",frames.Count+" frames");

            byte[] first=null;
            foreach(int k in new[]{0,1,2,4}) {
                long atMs=k*200;
                var o=NativeRun.Run(ship,grant,Request(atMs,clip),clip.Length+16,1L<<30,frameCap);
                var img=FrameBitmap.Decode(o.Output);  // Mother's own BMP check
                Check(img.Width==320 && img.Height==240,"at "+atMs+" ms: canonical 320x240 BMP accepted by Mother's frame check");
                img.Dispose();
                File.WriteAllBytes(Path.Combine(dir,"mjpeg-frame"+k+".bmp"),o.Output);
                double mean;int max;
                CompareFfmpeg(o.Output,planes,k,out mean,out max);
                Check(mean<1.0 && max<=8,"at "+atMs+" ms: frame "+k+" matches ffmpeg's decode, every channel",string.Format("mean |diff| {0:F3}, max {1}",mean,max));
                double lm,lx;
                using(var want=Gdi(frames[k])) CompareLuma(o.Output,want,out lm,out lx);
                Check(lm<1.0,"at "+atMs+" ms: luminance matches the GDI+ decode",string.Format("mean |diff| {0:F3}, max {1:F1}",lm,lx));
                if(k==0) first=o.Output;
            }
            Check(!NativeRun.Run(ship,grant,Request(800,clip),clip.Length+16,1L<<30,frameCap).Output.SequenceEqual(first),"a different time gives a different frame");
            Check(NativeRun.Run(ship,grant,Request(199,clip),clip.Length+16,1L<<30,frameCap).Output.SequenceEqual(first),"199 ms still shows frame 0 (5 fps: frames last 200 ms)");

            // Streaming: any chunking and any work allowance give byte-identical frames.
            var input=Request(0,clip);
            foreach(int chunk in new[]{1,7,4096,input.Length}) foreach(ulong budget in new ulong[]{1,100,1UL<<30}) {
                if(chunk==1 && budget>1) continue;
                var o=NativeRun.Run(ship,grant,input,chunk,budget,frameCap);
                Check(o.Output.SequenceEqual(first),"chunk "+chunk+", work allowance "+budget+": identical frame",o.Calls+" calls, "+o.Yields+" yields");
            }

            // Named refusals.
            Check(Refusal(()=>NativeRun.Run(ship,grant,Request(1000,clip),4096,1L<<30,frameCap))=="module reported error 0x80000013","1000 ms is beyond a 5-frame clip at 5 fps: refused");
            Check(Refusal(()=>NativeRun.Run(ship,grant,clip,4096,1L<<30,frameCap))=="module reported error 0x80000010","input without a TRIOREQ1 request: refused");
            var notAvi=Request(0,System.Text.Encoding.ASCII.GetBytes("RIFF\x04\x00\x00\x00WAVEfmt "));
            Check(Refusal(()=>NativeRun.Run(ship,grant,notAvi,4096,1L<<30,frameCap))=="module reported error 0x80000011","a RIFF that is not AVI: refused");
            Check(Refusal(()=>NativeRun.Run(ship,new NativeGrant(8,65536,1<<20),input,4096,1L<<30,frameCap))=="insufficient scratch grant","8 bytes of working memory: refused before entry");
            Check(Refusal(()=>NativeRun.Run(ship,grant,input,4096,1L<<30,4096))=="output room exhausted","4096 bytes of output room for a 230 KB frame: refused");
            var cut=input.Take(16+frames[0].Length/2+300).ToArray();
            Check(Refusal(()=>NativeRun.Run(ship,grant,cut,4096,1L<<30,frameCap))=="module reported error 0x80000011","clip cut mid-frame: refused");
            var broken=(byte[])input.Clone();
            int sos=-1;for(int i=16;i+1<broken.Length;i++) if(broken[i]==0xFF && broken[i+1]==0xC0) {sos=i;break;}
            broken[sos+1]=0xC2;  // frame 0 claims to be progressive
            Check(Refusal(()=>NativeRun.Run(ship,grant,broken,4096,1L<<30,frameCap))=="module reported error 0x80000016","progressive JPEG: refused as not held");
            Check(NativeInstance.LiveRegions==0 && NativeInstance.LiveBytes==0,"every grant released after success and refusal",NativeInstance.LiveRegions+" regions");
            Console.WriteLine("Mjpeg Windows proof: "+passed+" checks passed.");
            return 0;
        } catch(Exception e) {Console.WriteLine(e.Message);Console.WriteLine("Mjpeg Windows proof: failed after "+passed+" checks.");return 1;}
    }
}
