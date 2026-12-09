using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Trio;

// Any MJPEG AVI against ffmpeg: decodes every frame with the mjpeg ship at its frame time and
// compares every channel of every pixel with ffmpeg's yuvj420p planes (nearest chroma, JFIF).
// Args: ships-dir clip.avi planes.yuv width height [crc-list-out]
class ClipCheck
{
    static byte Clamp(double v) {return (byte)Math.Max(0,Math.Min(255,Math.Round(v)));}
    static int Main(string[] args)
    {
        string dir=args[0];byte[] clip=File.ReadAllBytes(args[1]);byte[] yuv=File.ReadAllBytes(args[2]);
        int w=int.Parse(args[3]),h=int.Parse(args[4]),frame=w*h*3/2,stride=(w*3+3)&~3,cw=w/2;
        var kept=File.ReadAllLines(Path.Combine(dir,"kept.txt")).Where(l=>l.StartsWith("mjpeg ")).Single().Split(' ')[1];
        var ship=NativeShip.Read(File.ReadAllBytes(Path.Combine(dir,"mjpeg.trioshp")),kept);
        long d,us;
        if(!Transport.Timing(clip,out d,out us)) {Console.WriteLine("FAIL no AVI timing");return 1;}
        int count=yuv.Length/frame;
        Console.WriteLine("clip "+clip.Length+" bytes, "+d+" ms, "+us+" us a frame, ffmpeg decoded "+count+" frames of "+w+"x"+h);
        var crcs=new System.Collections.Generic.List<string>();double worstMean=0;int worstMax=0;var watch=new Stopwatch();long slowest=0;
        for(int k=0;k<count;k++) {
            long ms=k*us/1000+(us/1000)/2;   // the middle of frame k
            var req=new byte[16+clip.Length];System.Text.Encoding.ASCII.GetBytes("TRIOREQ1").CopyTo(req,0);BitConverter.GetBytes(ms).CopyTo(req,8);clip.CopyTo(req,16);
            watch.Restart();
            var bmp=NativeRun.Run(ship,new NativeGrant(65536,65536,1<<20),req,1<<20,1UL<<30,FrameBitmap.MaxBytes).Output;
            slowest=Math.Max(slowest,watch.ElapsedMilliseconds);
            crcs.Add((k*us/1000)+" "+Crc32.Of(bmp).ToString("X8"));
            if(BitConverter.ToInt32(bmp,18)!=w || BitConverter.ToInt32(bmp,22)!=h) {Console.WriteLine("FAIL frame "+k+" size");return 1;}
            int Y=k*frame,U=Y+w*h,V=U+w*h/4;long sum=0;int max=0;
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                double yy=yuv[Y+y*w+x],cb=yuv[U+(y/2)*cw+x/2]-128,cr=yuv[V+(y/2)*cw+x/2]-128;
                var want=new[]{Clamp(yy+1.772*cb),Clamp(yy-0.344136*cb-0.714136*cr),Clamp(yy+1.402*cr)};
                int at=54+(h-1-y)*stride+x*3;
                for(int c=0;c<3;c++) {int e=Math.Abs(bmp[at+c]-want[c]);sum+=e;if(e>max) max=e;}
            }
            worstMean=Math.Max(worstMean,(double)sum/(w*h*3));worstMax=Math.Max(worstMax,max);
        }
        if(args.Length>5) File.WriteAllLines(args[5],crcs.ToArray());
        bool ok=worstMean<1.0 && worstMax<=8;
        Console.WriteLine((ok?"PASS ":"FAIL ")+count+" frames against ffmpeg: worst mean "+worstMean.ToString("0.000")+", worst max "+worstMax+"; slowest decode "+slowest+" ms");
        return ok?0:1;
    }
}
