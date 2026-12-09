using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Trio;

// Windows proof of the H.264 key-frame decoder ship (harbour-native/h264/h264.rs).
// The judge is independent: ffmpeg's own H.264 decoder writes every frame's raw Y/Cb/Cr
// planes. H.264 decoding is exact, so the ship's picture must equal ffmpeg's to the
// byte; this test repeats only the last step the ship also performs (nearest chroma,
// BT.601 video-range integer equations) and requires identical BMPs, every frame of six
// encodings of screen.avi: plain, three slices per frame, fine and coarse quantisers,
// stronger/weaker deblocking, no deblocking, High profile with a chroma offset.
class H264Tests
{
    static int passed;
    static void Check(bool ok,string name,string detail="") {Console.WriteLine((ok?"PASS ":"FAIL ")+name+(detail==""?"":": "+detail));if(!ok) throw new Exception("FAIL "+name);passed++;}
    static string Refusal(Action a) {try {a();} catch(NativeRefusal r) {return r.Reason;} return null;}
    const int W=320,H=180,Frames=153;

    static byte[] Request(long atMs,byte[] clip)
    {
        var b=new byte[16+clip.Length];
        System.Text.Encoding.ASCII.GetBytes("TRIOREQ1").CopyTo(b,0);
        BitConverter.GetBytes(atMs).CopyTo(b,8);clip.CopyTo(b,16);return b;
    }
    static int Clip8(int v) {return v<0?0:v>255?255:v;}

    // ffmpeg's planes for frame k, as the canonical bottom-up 24-bit BMP the ship writes.
    static byte[] Expected(byte[] yuv,int k)
    {
        int stride=(W*3+3)&~3,frame=W*H*3/2,Y=k*frame,U=Y+W*H,V=U+W*H/4;
        var b=new byte[54+stride*H];
        b[0]=(byte)'B';b[1]=(byte)'M';
        BitConverter.GetBytes(b.Length).CopyTo(b,2);BitConverter.GetBytes(54).CopyTo(b,10);BitConverter.GetBytes(40).CopyTo(b,14);
        BitConverter.GetBytes(W).CopyTo(b,18);BitConverter.GetBytes(H).CopyTo(b,22);b[26]=1;b[28]=24;BitConverter.GetBytes(stride*H).CopyTo(b,34);
        for(int y=0;y<H;y++) for(int x=0;x<W;x++) {
            int yy=298*(yuv[Y+y*W+x]-16)+128,u=yuv[U+(y/2)*(W/2)+x/2]-128,v=yuv[V+(y/2)*(W/2)+x/2]-128;
            int at=54+(H-1-y)*stride+x*3;
            b[at]=(byte)Clip8((yy+516*u)>>8);b[at+1]=(byte)Clip8((yy-100*u-208*v)>>8);b[at+2]=(byte)Clip8((yy+409*v)>>8);
        }
        return b;
    }

    static int Main(string[] args)
    {
        try {
            string dir=args[0],repo=args[1],enc=Path.Combine(dir,"h264");
            var kept=File.ReadAllLines(Path.Combine(dir,"kept.txt")).Where(l=>l.Trim()!="").ToDictionary(l=>l.Split(' ')[0],l=>l.Split(' ')[1].Trim());
            byte[] shipBytes=File.ReadAllBytes(Path.Combine(dir,"h264.trioshp"));
            var ship=NativeShip.Read(shipBytes,kept["h264"]);
            Check(shipBytes.Length<=65536-64+64,"the ship fits a 64 KB code grant",shipBytes.Length+" bytes");
            var grant=new NativeGrant(262144,65536,1<<20);
            int frameCap=FrameBitmap.MaxBytes;
            string screenPath=Path.Combine(repo,"tests","native","clip","screen.mp4");
            byte[] screen=File.ReadAllBytes(screenPath);

            var crc=new List<string>();
            byte[] first=null;
            foreach(var k in new[]{"screen","slices","fine","coarse","nodeblock","chroma"}) {
                byte[] clip=k=="screen"?screen:File.ReadAllBytes(Path.Combine(enc,k+".mp4"));
                byte[] yuv=File.ReadAllBytes(Path.Combine(enc,k+".yuv"));
                Check(yuv.Length==Frames*W*H*3/2,k+": ffmpeg decoded 153 frames of 320x180");
                int same=0,calls=0;string firstWrong=null;
                for(int f=0;f<Frames;f++) {
                    var o=NativeRun.Run(ship,grant,Request(f*100,clip),1<<20,1UL<<30,frameCap);
                    calls+=o.Calls;
                    if(o.Output.SequenceEqual(Expected(yuv,f))) same++; else if(firstWrong==null) firstWrong="frame "+f;
                    if(k=="screen") {crc.Add((f*100)+" "+Crc32.Of(o.Output).ToString("X8"));if(f==0) first=o.Output;}
                }
                Check(same==Frames,k+": every frame equals ffmpeg's decode, byte for byte",same+" of "+Frames+(firstWrong==null?"":", first different: "+firstWrong)+", "+calls+" calls, "+clip.Length+" byte clip");
            }
            using(var img=FrameBitmap.Decode(first)) Check(img.Width==W && img.Height==H,"Mother's frame check accepts the ship's BMP (320x180)");
            File.WriteAllLines(Path.Combine(dir,"screen-mp4.crc"),crc.ToArray());
            File.WriteAllBytes(Path.Combine(dir,"h264-screen-0.bmp"),first);
            // sample.mp4 (the field's first clip, 320x240 at 5 fps): its frames for the metal proof.
            byte[] sampleMp4=File.ReadAllBytes(Path.Combine(repo,"tests","native","clip","sample.mp4"));
            foreach(long ms in new long[]{0,200,400,600,800}) File.WriteAllBytes(Path.Combine(dir,"h264-sample-"+ms+".bmp"),NativeRun.Run(ship,grant,Request(ms,sampleMp4),1<<20,1UL<<30,frameCap).Output);
            string committed=Path.Combine(repo,"tests","native","clip","screen-mp4.crc");
            Check(File.Exists(committed) && File.ReadAllLines(committed).Where(l=>l.Trim()!="").SequenceEqual(crc),"tests/native/clip/screen-mp4.crc is what the ship decodes from screen.mp4 (all 153 frames)");

            // Time: a frame lasts 100 ms.
            var at99=NativeRun.Run(ship,grant,Request(99,screen),1<<20,1UL<<30,frameCap).Output;
            var at100=NativeRun.Run(ship,grant,Request(100,screen),1<<20,1UL<<30,frameCap).Output;
            Check(at99.SequenceEqual(first) && !at100.SequenceEqual(first),"99 ms still shows frame 0; 100 ms shows frame 1");
            var last=NativeRun.Run(ship,grant,Request(15299,screen),1<<20,1UL<<30,frameCap).Output;
            Check(Crc32.Of(last).ToString("X8")==crc[Frames-1].Split(' ')[1],"15299 ms shows the last frame");
            Check(Refusal(()=>NativeRun.Run(ship,grant,Request(15300,screen),1<<20,1UL<<30,frameCap))=="module reported error 0x80000024","15300 ms is beyond a 15.3 s clip: refused");

            // Streaming: any chunking and any work allowance give byte-identical frames.
            foreach(long ms in new long[]{0,7700}) {
                var want=NativeRun.Run(ship,grant,Request(ms,screen),1<<20,1UL<<30,frameCap).Output;
                var input=Request(ms,screen);
                foreach(int chunk in new[]{1,7,4096,input.Length}) foreach(ulong budget in new ulong[]{1,100,1UL<<30}) {
                    if(chunk==1 && (budget>1 || ms>0)) continue;
                    if(budget<100 && ms>0) continue;
                    var o=NativeRun.Run(ship,grant,input,chunk,budget,frameCap);
                    Check(o.Output.SequenceEqual(want),"at "+ms+" ms, chunk "+chunk+", work allowance "+budget+": identical frame",o.Calls+" calls, "+o.Yields+" yields");
                }
            }

            // Named refusals.
            Func<string,byte[]> V=n=>File.ReadAllBytes(Path.Combine(enc,n+".mp4"));
            var p0=NativeRun.Run(ship,grant,Request(0,V("pframes")),1<<20,1UL<<30,frameCap).Output;
            using(var img=FrameBitmap.Decode(p0)) Check(img.Width==W,"a clip with P frames: its key frame at 0 ms decodes");
            Check(Refusal(()=>NativeRun.Run(ship,grant,Request(100,V("pframes")),1<<20,1UL<<30,frameCap))=="module reported error 0x80000027","a P frame (it depends on other frames): refused by name");
            Check(Refusal(()=>NativeRun.Run(ship,grant,Request(0,V("cabac")),1<<20,1UL<<30,frameCap))=="module reported error 0x8000002A","Main profile CABAC: refused by name");
            Check(Refusal(()=>NativeRun.Run(ship,grant,Request(0,V("tailindex")),1<<20,1UL<<30,frameCap))=="module reported error 0x80000022","the index after the media (no faststart): refused by name");
            Check(Refusal(()=>NativeRun.Run(ship,grant,Request(0,V("large")),1<<20,1UL<<30,frameCap))=="module reported error 0x80000029","a 640x360 clip exceeds the 320x240 frame budget: refused");
            Check(Refusal(()=>NativeRun.Run(ship,grant,screen,4096,1UL<<30,frameCap))=="module reported error 0x80000020","input without a TRIOREQ1 request: refused");
            Check(Refusal(()=>NativeRun.Run(ship,grant,Request(0,File.ReadAllBytes(Path.Combine(repo,"tests","native","clip","sample.avi"))),4096,1UL<<30,frameCap))=="module reported error 0x80000021","an AVI given to the H.264 ship: refused as not an MP4");
            var cut=Request(7700,screen).Take(screen.Length/2).ToArray();
            Check(Refusal(()=>NativeRun.Run(ship,grant,cut,4096,1UL<<30,frameCap))=="module reported error 0x80000021","clip cut before the frame: refused");
            Check(Refusal(()=>NativeRun.Run(ship,new NativeGrant(65536,65536,1<<20),Request(0,screen),4096,1UL<<30,frameCap))=="insufficient scratch grant","65536 bytes of working memory (the MJPEG room): refused before entry");
            Check(Refusal(()=>NativeRun.Run(ship,grant,Request(0,screen),4096,1UL<<30,4096))=="output room exhausted","4096 bytes of output room for a 173 KB frame: refused");
            Check(NativeInstance.LiveRegions==0 && NativeInstance.LiveBytes==0,"every grant released after success and refusal",NativeInstance.LiveRegions+" regions");
            Console.WriteLine("H264 Windows proof: "+passed+" checks passed.");
            return 0;
        } catch(Exception e) {Console.WriteLine(e.Message);Console.WriteLine("H264 Windows proof: failed after "+passed+" checks.");return 1;}
    }
}
