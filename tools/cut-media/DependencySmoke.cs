using System;
using System.Drawing;
using System.Threading;
using Trio;
class CutDependencySmoke
{
    static int Main(string[] args)
    {
        string expected = args[1];
        try
        {
            using (var media = new CutMedia())
            {
                CutProbe probe = media.Probe(args[0]);
                if (probe.Width != 320 || probe.Height != 180) throw new Exception("Unexpected fixture probe");
                var project = new CutProject();
                project.Assets.Add(new CutAsset { Id="a", Path=args[0], Kind="video" });
                project.Tracks.Add(new CutTrack { Id="v", Kind="video" });
                project.Clips.Add(new CutClip { Id="c", AssetId="a", TrackId="v", Length=30 });
                using (Bitmap frame = media.RenderFrame(project, 0, CancellationToken.None))
                {
                    Color pixel = frame.GetPixel(960,540);
                    if (pixel.R < 200 || pixel.G > 30 || pixel.B > 30) throw new Exception("Decoded preview was not red");
                }
            }
            if (expected != "success") throw new Exception("Expected missing dependency did not fail");
            Console.WriteLine("PASS actual assembly probe + red decoded frame with isolated dependency discovery"); return 0;
        }
        catch (InvalidOperationException e)
        {
            if (expected != "success" && e.Message.Contains("Cannot start " + expected) && e.Message.Contains("tools") && e.Message.Contains("PATH"))
            { Console.WriteLine("PASS actionable missing " + expected + ": " + e.Message); return 0; }
            Console.Error.WriteLine(e); return 1;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
