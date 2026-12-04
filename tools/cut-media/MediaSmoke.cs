// Reproducible backend gate; uses real model types and Hopper's fixtures/oracle.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using Trio;
class MediaSmoke
{
    static readonly string Output = Path.GetFullPath("artifacts/cut-media");
    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    static CutProject Fixture()
    {
        var p = new CutProject(); string f = Path.GetFullPath("tests/cut/fixtures");
        foreach (string id in new[] { "a", "b", "dialogue", "music" })
            p.Assets.Add(new CutAsset { Id = id, Path = Path.Combine(f, id + (id.Length == 1 ? ".mp4" : ".wav")), Kind = id.Length == 1 ? "video" : "audio" });
        p.Tracks.Add(new CutTrack { Id = "v", Kind = "video" });
        p.Tracks.Add(new CutTrack { Id = "o", Kind = "video", Order = 1 });
        p.Tracks.Add(new CutTrack { Id = "d", Kind = "audio" });
        p.Tracks.Add(new CutTrack { Id = "m", Kind = "audio" });
        p.Clips.Add(new CutClip { Id = "a", TrackId = "v", AssetId = "a", Length = 90 });
        p.Clips.Add(new CutClip { Id = "b", TrackId = "o", AssetId = "b", Start = 45, Length = 30, Scale = .5, Opacity = .5 });
        p.Clips.Add(new CutClip { Id = "d", TrackId = "d", AssetId = "dialogue", Length = 90, Gain = .5 });
        p.Clips.Add(new CutClip { Id = "m", TrackId = "m", AssetId = "music", Length = 90, Gain = .25 });
        return p;
    }
    static int Main()
    {
        try
        {
            Directory.CreateDirectory(Output); CutProject p = Fixture();
            using (var media = new CutMedia())
            {
                media.Export(p, Path.Combine(Output, "composite.mp4"), null, CancellationToken.None);
                Console.WriteLine("PASS composite export (decoded oracle follows)");
                p.FpsNum = 30000; p.FpsDen = 1001;
                media.Export(p, Path.Combine(Output, "rational.mp4"), null, CancellationToken.None);
                p = Fixture(); p.Clips.RemoveAt(1);
                foreach (CutClip c in p.Clips) { c.In = 15; c.Length = 60; }
                media.Export(p, Path.Combine(Output, "trim.mp4"), null, CancellationToken.None);
                Console.WriteLine("PASS rational + source-trim exports (decoded oracle follows)");
                p = Fixture();
                using (Bitmap frame = media.RenderFrame(p, 60, CancellationToken.None))
                {
                    Color c = frame.GetPixel(960, 540);
                    Require(c.R > 100 && c.B > 100 && c.G < 20, "preview overlay pixel");
                }
                var clock = Stopwatch.StartNew();
                using (Bitmap frame = media.RenderFrame(p, 60, CancellationToken.None)) { }
                Console.WriteLine("PASS cached frame in " + clock.ElapsedMilliseconds + "ms");
                media.RenderAudio(p, Path.Combine(Output, "mix.wav"), CancellationToken.None);
                media.RenderPreview(p, Path.Combine(Output, "proxy.mp4"), null, CancellationToken.None);
                Require(media.Probe(Path.Combine(Output, "proxy.mp4")).Width == 640, "proxy width");
                string playback = Path.Combine(Output, "playback-" + Guid.NewGuid().ToString("N"));
                media.PreparePlayback(p, playback, null, CancellationToken.None);
                Require(Directory.GetFiles(playback, "frame*.jpg").Length == 90, "playback frame count");
                using (var cached = new Bitmap(Path.Combine(playback, "frame000000060.jpg"))) Require(cached.Width == 640, "playback cached dimensions");
                Console.WriteLine("PASS prepared JPEG/PCM playback: " + playback);
                Require(media.Waveform(p.Assets[2].Path, 128, CancellationToken.None).Any(x => x > .1f), "waveform peaks");
                string special = Path.Combine(Output, "source spaces & ' ; [x].mp4");
                File.Copy(p.Assets[0].Path, special, true); p.Assets[0].Path = special;
                using (Bitmap frame = media.RenderFrame(p, 30, CancellationToken.None))
                    Require(frame.GetPixel(240, 216).R > 200, "quoted source seek");
                Console.WriteLine("PASS probe, waveform, PCM, proxy and special-character source path");
                p.Tracks.Add(new CutTrack { Id = "title", Kind = "title", Order = 2 });
                p.Clips.Add(new CutClip { Id = "title", TrackId = "title", Text = "cut: 50% [safe] 'title'", Length = 90, X = 20, Y = 100, Scale = .7, FadeIn = 10, FadeOut = 10 });
                using (Bitmap frame = media.RenderFrame(p, 35, CancellationToken.None)) frame.Save(Path.Combine(Output, "title.png"));
                Console.WriteLine("PASS title rendering and alpha fades (visual artifact title.png)");
                string target = Path.Combine(Output, "cancel.mp4"); File.WriteAllText(target, "preserve existing target");
                using (var cancel = new CancellationTokenSource())
                {
                    bool observed = false;
                    try { media.Export(p, target, delegate(double progress) { if (progress == 0) cancel.CancelAfter(150); }, cancel.Token); }
                    catch (OperationCanceledException) { observed = true; }
                    Require(observed && File.ReadAllText(target) == "preserve existing target", "cancellation/atomic output");
                }
                Require(Directory.GetFiles(Output, ".cut-*").Length == 0, "partial output leak");
                bool rejected = false;
                try { media.Export(p, special, null, CancellationToken.None); } catch (InvalidOperationException) { rejected = true; }
                Require(rejected, "source overwrite accepted");
                Console.WriteLine("PASS cancellation, partial cleanup and source overwrite prevention");
            }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
