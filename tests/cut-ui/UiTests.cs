// Real WinForms/model/media integration tests. No mocks or copied product types.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using Trio;

internal static partial class CutUiTests
{
    static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static string output;
    static bool visible;
    static int passed, failed, pending;
    static object Get(object target, string name) { return target.GetType().GetField(name, Private).GetValue(target); }
    static void Set(object target, string name, object value) { target.GetType().GetField(name, Private).SetValue(target, value); }
    static object Call(object target, string name, params object[] args)
    {
        try { return target.GetType().GetMethod(name, Private).Invoke(target, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    static CutProject Project(CutPanel panel) { return ((CutHistory)Get(panel, "history")).Current; }
    static string Status(CutPanel panel) { return ((Label)Get(panel, "status")).Text; }
    static void Pump(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); Thread.Sleep(1); }
    }
    static void Until(Func<bool> condition, int timeout, string failure)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.ElapsedMilliseconds < timeout) Pump(3);
        Require(condition(), failure);
    }
    static void Idle(CutPanel panel)
    {
        Until(() => !(bool)Get(panel, "busy"), 60000, "Task did not finish within 60 seconds");
        Console.WriteLine("  " + Status(panel));
    }
    static void Test(string name, Action action)
    {
        try { action(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex); }
    }
    static string Fixture(string name) { return Path.GetFullPath(Path.Combine("tests/cut/fixtures", name)); }
    static CutProject Pair(long length)
    {
        var p = new CutProject();
        p.Assets.Add(new CutAsset { Id = "source", Path = Fixture("a.mp4"), Kind = "video", HasAudio = true, DurationFrames = 120 });
        p.Tracks.Add(new CutTrack { Id = "v", Kind = "video", Order = 0 });
        p.Tracks.Add(new CutTrack { Id = "a", Kind = "audio", Order = 1 });
        p.Clips.Add(new CutClip { Id = "picture", AssetId = "source", TrackId = "v", LinkId = "pair", Length = length });
        p.Clips.Add(new CutClip { Id = "sound", AssetId = "source", TrackId = "a", LinkId = "pair", Length = length });
        return p;
    }
    sealed class Session : IDisposable
    {
        internal readonly Form Form;
        internal readonly CutPanel Ui;
        internal readonly string Recovery;
        internal Session(CutProject p, Action<string> seed = null, string recoveryDirectory = null)
        {
            Recovery = recoveryDirectory ?? Path.Combine(output, "recovery-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Recovery);
            if (seed != null) seed(Recovery);
            Ui = new CutPanel(p);
            // Isolate recovery from the user's actual LocalAppData store.
            Set(Ui, "recoveryFolder", Recovery); Set(Ui, "recoveryPath", Path.Combine(Recovery, "current.trio"));
            Form = new Form { Text = "cut UI verification (isolated)", Size = new Size(1200, 850), StartPosition = FormStartPosition.Manual, Location = visible ? new Point(50, 50) : new Point(-2500, -2500) };
            Form.Controls.Add(Ui); Form.Show(); Pump(60);
        }
        public void Dispose() { Set(Ui, "dirty", false); Form.Close(); Ui.Dispose(); Form.Dispose(); Pump(60); }
    }
    static void Select(CutPanel ui, string id) { Set(ui, "selectedId", id); Call(ui, "UpdateInspector"); }
    static void Save(CutPanel ui, string path) { Set(ui, "filePath", path); Call(ui, "Save", false); Idle(ui); Require(File.Exists(path), "Field not saved"); }
    static bool Key(CutPanel ui, Keys key)
    {
        object[] args = { new Message(), key };
        return (bool)Call(ui, "ProcessCmdKey", args);
    }
    static string Fingerprint(CutProject p)
    {
        string path = Path.Combine(output, "compare.trio"); CutField.Save(p, path); return File.ReadAllText(path);
    }
    static long Beep(string path)
    {
        using (var r = new BinaryReader(File.OpenRead(path))) {
            r.ReadBytes(12);
            while (r.BaseStream.Position < r.BaseStream.Length) {
                string tag = new string(r.ReadChars(4)); uint size = r.ReadUInt32();
                if (tag == "data") { for (long sample = 0; sample < size / 4; sample++) { short left = r.ReadInt16(); r.ReadInt16(); if (Math.Abs((int)left) > 2000) return sample; } return -1; }
                r.BaseStream.Position += size + size % 2;
            }
        }
        return -1;
    }
    static void LinkedEdits()
    {
        using (var s = new Session(Pair(90))) {
            var ui = s.Ui; Select(ui, "picture"); Set(ui, "playhead", 15L); Call(ui, "TrimIn");
            Require(Project(ui).Clips.All(c => c.Start == 15 && c.In == 15 && c.Length == 75), "Linked trim must change both partners exactly once");
            Call(ui, "Undo"); Require(Project(ui).Clips.All(c => c.Start == 0 && c.In == 0 && c.Length == 90), "Trim undo");
            Set(ui, "playhead", 30L); Call(ui, "Split"); Require(Project(ui).Clips.Count == 4, "Linked split"); Call(ui, "Undo"); Call(ui, "Redo"); Require(Project(ui).Clips.Count == 4, "Redo"); Call(ui, "Undo");
            Call(ui, "AddTitle"); Call(ui, "Redo"); Require(Project(ui).Clips.Count == 3, "Branch invalidates redo");
            var title = (TextBox)Get(ui, "title"); title.Focus(); Pump(20); Require(title.ContainsFocus, "Title textbox focus unavailable");
            int count = Project(ui).Clips.Count; Require(!Key(ui, Keys.S) && !Key(ui, Keys.Delete) && !Key(ui, Keys.Space), "Editor stole typing keys from title"); Require(Project(ui).Clips.Count == count && !(bool)Get(ui, "playing"), "Typing mutated timeline");
            var input = ((Dictionary<string, NumericUpDown>)Get(ui, "numbers"))["Length"]; input.Focus(); Pump(10); Require(!Key(ui, Keys.Left), "Editor stole numeric edit arrow");
        }
    }
    static void Flow()
    {
        var p = new CutProject(); p.Promises.Add(new CutPromise { Name = "deliberately-unmet", Metric = "duration-frames", Expected = 999 });
        using (var s = new Session(p)) {
            var ui = s.Ui;
            Require(((ListBox)Get(ui, "checks")).Items.Cast<object>().Any(x => x.ToString().Contains("deliberately-unmet") && x.ToString().Contains("unmet")), "Named promise not exposed");
            string spaced = Path.Combine(output, "media with spaces"); Directory.CreateDirectory(spaced);
            foreach (string name in new[] { "a.mp4", "b.mp4", "dialogue.wav", "music.wav" }) File.Copy(Fixture(name), Path.Combine(spaced, name), true);
            Call(ui, "ImportFiles", (object)Directory.GetFiles(spaced)); Idle(ui); Require(Project(ui).Assets.Count == 4, "Import four media sources");
            var bin = (ListBox)Get(ui, "bin"); bin.SelectedIndex = Project(ui).Assets.FindIndex(a => a.Path.EndsWith("a.mp4")); Set(ui, "sourceIn", 5L); Set(ui, "sourceOut", 45L); Call(ui, "AddAsset");
            Require(Project(ui).Clips.Count == 2 && Project(ui).Clips.All(c => c.In == 5 && c.Length == 40), "Source range and linked insertion");
            string save = Path.Combine(output, "flow.trio"); Save(ui, save); string expected = Fingerprint(Project(ui)); Call(ui, "LoadProject", save, false); Idle(ui); Require(Fingerprint(Project(ui)) == expected, "Open changed composition");
            string exported = Path.Combine(output, "flow.mp4"); Call(ui, "ExportTo", exported); Idle(ui);
            using (var media = new CutMedia()) { var probe = media.Probe(exported); Require(probe.Width == 1920 && probe.Height == 1080 && probe.HasAudio, "UI export stream contract"); }
            Console.WriteLine("  Export stream check is not independent decoded-content verification.");
            using (var bitmap = new Bitmap(ui.Width, ui.Height)) { ui.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size)); bitmap.Save(Path.Combine(output, "layout.png")); }
        }
    }
    static void RecoveryAndRelink()
    {
        var p = Pair(40); string moved = Path.Combine(output, "replacement.mp4"); File.Copy(Fixture("a.mp4"), moved, true); p.Assets[0].Path = Path.Combine(output, "missing-original.mp4");
        using (var s = new Session(p, dir => CutField.Save(Pair(60), Path.Combine(dir, "offered.trio")))) {
            var ui = s.Ui; Require(((string[])Call(ui, "DiscoverRecovery")).Length == 1, "Recovery not discovered");
            string original = Fingerprint(Project(ui)); Call(ui, "DeclineRecovery"); Require(Fingerprint(Project(ui)) == original && File.Exists(Path.Combine(s.Recovery, "offered.trio")), "Decline changed composition or deleted recovery");
            Call(ui, "RelinkTo", "source", null); Require(Fingerprint(Project(ui)) == original && !(bool)Get(ui, "busy"), "Cancel relink changed project");
            Call(ui, "RelinkTo", "source", Path.Combine(output, "nonexistent.mp4")); Idle(ui); Require(Fingerprint(Project(ui)) == original && Status(ui).Contains("Error"), "Failed relink lost project/error");
            Call(ui, "RelinkTo", "source", moved); Idle(ui); Require(Project(ui).Assets[0].Path == moved && Project(ui).Clips.Count == 2, "Relink retry failed");
            string lastValid = Fingerprint(Project(ui)); string broken = Path.Combine(s.Recovery, "corrupt.trio"); File.WriteAllText(broken, "field: broken\nthere: room\nthat: cut version=\"unterminated");
            Call(ui, "LoadProject", broken, true); Idle(ui); Require(Fingerprint(Project(ui)) == lastValid && Status(ui).Contains("Error"), "Corrupt recovery replaced valid composition");
            Call(ui, "AddTitle"); string latest = Fingerprint(Project(ui)); Call(ui, "Autosave"); string path = (string)Get(ui, "recoveryPath"); Until(() => File.Exists(path) && !(bool)Get(ui, "autosaving"), 5000, "Autosave missing");
            Call(ui, "LoadProject", path, true); Idle(ui); Require(Fingerprint(Project(ui)) == latest && (bool)Get(ui, "dirty") && Get(ui, "filePath") == null, "Recovered composition mismatch");
        }
    }
    static void Multitrack()
    {
        var p = Pair(30);
        p.Assets.Add(new CutAsset { Id = "blue", Path = Fixture("b.mp4"), Kind = "video", DurationFrames = 120, HasAudio = true });
        p.Assets.Add(new CutAsset { Id = "dialogue", Path = Fixture("dialogue.wav"), Kind = "audio", DurationFrames = 120, HasAudio = true });
        p.Assets.Add(new CutAsset { Id = "music", Path = Fixture("music.wav"), Kind = "audio", DurationFrames = 120, HasAudio = true });
        p.Tracks.Add(new CutTrack { Id = "v2", Kind = "video", Order = 2 });
        p.Tracks.Add(new CutTrack { Id = "dialogue", Kind = "audio", Order = 3 }); p.Tracks.Add(new CutTrack { Id = "music", Kind = "audio", Order = 4 });
        p.Clips.Add(new CutClip { Id = "next", AssetId = "source", TrackId = "v", LinkId = "next-pair", Start = 40, Length = 30 });
        p.Clips.Add(new CutClip { Id = "next-sound", AssetId = "source", TrackId = "a", LinkId = "next-pair", Start = 40, Length = 30 });
        p.Clips.Add(new CutClip { Id = "overlay", AssetId = "blue", TrackId = "v2", Start = 45, Length = 30, Scale = .5, Opacity = .5 });
        p.Clips.Add(new CutClip { Id = "speech", AssetId = "dialogue", TrackId = "dialogue", Length = 90, Gain = .5 });
        p.Clips.Add(new CutClip { Id = "music", AssetId = "music", TrackId = "music", Length = 90, Gain = .25 });
        using (var s = new Session(p)) {
            var ui = s.Ui; Select(ui, "picture"); var timeline = (Control)Get(ui, "timeline");
            Call(timeline, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, 125, 45, 0)); Call(timeline, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, 301, 45, 0)); Call(timeline, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, 301, 45, 0));
            Require(Project(ui).Clips.Find(c => c.Id == "picture").Start == 45, "Snap did not choose nearby edge"); Call(ui, "Undo");
            ((CheckBox)Get(ui, "snap")).Checked = false;
            Call(timeline, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, 125, 45, 0)); Call(timeline, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, 301, 45, 0)); Call(timeline, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, 301, 45, 0));
            Require(Project(ui).Clips.Find(c => c.Id == "picture").Start == 44, "Snap-off altered precise drag"); Call(ui, "Undo");
            Select(ui, "picture"); ((CheckBox)Get(ui, "ripple")).Checked = false; Call(ui, "Delete"); Require(Project(ui).Clips.Find(c => c.Id == "next").Start == 40, "Nonripple delete closed gap"); Call(ui, "Undo");
            Select(ui, "picture"); ((CheckBox)Get(ui, "ripple")).Checked = true; Call(ui, "Delete"); Require(Project(ui).Clips.Where(c => c.LinkId == "next-pair").All(c => c.Start == 10), "Ripple pair did not close 30-frame interval"); Call(ui, "Undo");
            Select(ui, "next"); Call(ui, "Dissolve"); Require(Project(ui).Clips.Find(c => c.Id == "picture").FadeOut == 15 && Project(ui).Clips.Find(c => c.Id == "next").FadeIn == 15 && Project(ui).Clips.Find(c => c.Id == "next").Start == 15, "Dissolve ranges");
            Select(ui, "speech"); Call(ui, "ToggleMute"); Require(Project(ui).Tracks.Find(t => t.Id == "dialogue").Muted, "Mute"); Call(ui, "ToggleMute");
            Select(ui, "overlay"); var n = (Dictionary<string, NumericUpDown>)Get(ui, "numbers"); n["X"].Value = 24.5M; n["Opacity"].Value = .4M; n["Scale"].Value = .6M; Call(ui, "ApplyInspector"); Require(Project(ui).Clips.Find(c => c.Id == "overlay").X == 24.5, "Subpixel transform");
            Call(ui, "AddTitle"); ((TextBox)Get(ui, "title")).Text = "UI verified title"; Call(ui, "ApplyInspector"); Require(Project(ui).Clips.Any(c => c.Text == "UI verified title"), "Title inspector");
            Until(() => ((Dictionary<string, float[]>)Get(ui, "waves")).Count >= 3 && ((Dictionary<string, Bitmap>)Get(ui, "thumbnails")).Count >= 2, 15000, "Waveforms/thumbnails unavailable");
            Save(ui, Path.Combine(output, "multitrack.trio"));
        }
    }
    static void Playback()
    {
        using (var s = new Session(Pair(40))) {
            var ui = s.Ui; var paints = new List<string>(); long whitePosition = -1; long maxFrameDifference = 0; double maxAge = 0;
            ui.PlaybackPresented += delegate(long frame, long audioMs, long ticks) {
                var image = (Bitmap)((PictureBox)Get(ui, "preview")).Image;
                bool white = image != null && image.GetPixel(80, 72).R > 230 && image.GetPixel(80, 72).G > 230;
                paints.Add(ticks + "," + frame + "," + audioMs + "," + white);
                maxAge = Math.Max(maxAge, audioMs - frame * 1000.0 / 30);
                maxFrameDifference = Math.Max(maxFrameDifference, Math.Abs((long)Math.Floor(audioMs * .03) - frame));
                if (frame == 30 && white && whitePosition < 0) whitePosition = audioMs;
            };
            var prepare = Stopwatch.StartNew(); Call(ui, "TogglePlayback"); Idle(ui); long preparationMs = prepare.ElapsedMilliseconds;
            string cache = (string)Get(ui, "playbackFolder"); Require(cache != null, "Playback preparation failed"); long beep = Beep(Path.Combine(cache, "audio.wav"));
            Until(() => !(bool)Get(ui, "playing"), 6000, "Playback did not stop at end");
            File.WriteAllLines(Path.Combine(output, "presentation.csv"), new[] { "stopwatch_ticks,frame,mci_ms,white_marker" }.Concat(paints));
            Console.WriteLine("  prepare_ms=" + preparationMs + " beep_sample=" + beep + " white_paint_mci_ms=" + whitePosition + " max_frame_age_ms=" + maxAge.ToString("F3") + " max_frame_index_error=" + maxFrameDifference + " paint_events=" + paints.Count);
            Require(paints.Count > 15, "No real PictureBox paint telemetry"); Require(beep >= 47990 && beep <= 48010, "Unexpected decoded PCM beep onset");
            Require(whitePosition >= 1000 && whitePosition <= 1033, "White paint completion outside one frame of decoded beep/device clock"); Require(maxFrameDifference <= 1, "Painted frame more than one index behind device clock");
            Call(ui, "Seek", 10L); Call(ui, "TogglePlayback"); Pump(180); Call(ui, "TogglePlayback"); long paused = (long)Get(ui, "playhead"); Pump(120); Require(!(bool)Get(ui, "playing") && (long)Get(ui, "playhead") == paused, "Pause advances clock");
            Call(ui, "Seek", 20L); Call(ui, "TogglePlayback"); s.Form.Size = new Size(980, 720); Pump(100); Require((long)Get(ui, "playhead") >= 20, "Seek/resume failed"); Call(ui, "StopPlayback");
            Select(ui, "picture"); Set(ui, "playhead", 10L); Call(ui, "Split"); Require(Get(ui, "playbackFolder") == null && !(bool)Get(ui, "playing"), "Edit retained stale playback cache");
            string sessionFolder = (string)Get(ui, "sessionFolder"); ui.Dispose(); Pump(200); Require(Get(ui, "audioAlias") == null && !Directory.Exists(sessionFolder), "Dispose left device/cache open");
        }
    }
    static void LateCancellation()
    {
        using (var s = new Session(Pair(40))) {
            var ui = s.Ui; Call(ui, "AddTitle"); var n = (Dictionary<string, NumericUpDown>)Get(ui, "numbers"); n["Length"].Value = 1800; Call(ui, "ApplyInspector");
            string before = Fingerprint(Project(ui)); var bar = (ProgressBar)Get(ui, "progress"); string destination = Path.Combine(output, "late-cancel.mp4");
            Call(ui, "ExportTo", destination);
            Until(() => bar.Value > 0 || !(bool)Get(ui, "busy"), 30000, "No export progress"); Require((bool)Get(ui, "busy") && bar.Value > 0 && bar.Value < 99, "Export completed before late cancellation could be exercised");
            int positive = bar.Value; s.Form.Size = new Size(1050, 740); Pump(20); var cancel = Stopwatch.StartNew(); ((CancellationTokenSource)Get(ui, "operationCancel")).Cancel(); Idle(ui);
            Console.WriteLine("  export_cancel_progress=" + positive + "% cancel_ms=" + cancel.ElapsedMilliseconds);
            Require(cancel.ElapsedMilliseconds < 3000 && !File.Exists(destination) && !Directory.GetFiles(output, ".cut-*.mp4").Any(), "Late cancellation failed cleanup/deadline"); Require(Fingerprint(Project(ui)) == before, "Cancellation changed project");
            Call(ui, "TogglePlayback"); Until(() => bar.Value > 0 || !(bool)Get(ui, "busy"), 30000, "No preparation progress"); Require((bool)Get(ui, "busy") && bar.Value > 0, "Preparation completed before active cancellation");
            cancel.Restart(); ((CancellationTokenSource)Get(ui, "operationCancel")).Cancel(); Idle(ui); Console.WriteLine("  prepare_cancel_ms=" + cancel.ElapsedMilliseconds); Require(cancel.ElapsedMilliseconds < 3000 && Get(ui, "playbackFolder") == null, "Preparation cancellation");
            string cacheRoot = (string)Get(ui, "sessionFolder"); Require(!Directory.Exists(cacheRoot) || !Directory.GetDirectories(cacheRoot).Any(), "Cancelled preparation left temporary cache");
            Call(ui, "Undo"); Call(ui, "Undo"); string retry = Path.Combine(output, "retry.mp4"); Call(ui, "ExportTo", retry); Idle(ui); Require(File.Exists(retry), "Export retry after cancellation failed");
        }
    }
    static void CrashRecovery()
    {
        string dir = Path.Combine(output, "crash-recovery"); Directory.CreateDirectory(dir);
        var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--crash-writer \"" + dir + "\"") { UseShellExecute = false, CreateNoWindow = true };
        var clock = Stopwatch.StartNew();
        using (var child = Process.Start(start)) {
            try {
                Until(() => File.Exists(Path.Combine(dir, "current.trio")) || child.HasExited, 38000, "Default 30-second autosave timer did not fire");
                Require(!child.HasExited && File.Exists(Path.Combine(dir, "current.trio")), "Crash writer failed before autosave");
                Console.WriteLine("  default_timer_autosave_ms=" + clock.ElapsedMilliseconds);
                child.Kill(); child.WaitForExit(); // Deliberately bypass Dispose; kill only our child.
            } finally { if (!child.HasExited) { child.Kill(); child.WaitForExit(); } }
        }
        using (var s = new Session(new CutProject(), null, dir)) {
            Require(Status(s.Ui).Contains("Autosaved work is available"), "Restart did not offer recovery");
            Call(s.Ui, "LoadProject", Path.Combine(dir, "current.trio"), true); Idle(s.Ui);
            Require(Fingerprint(Project(s.Ui)) == Fingerprint(CutField.Load(Path.Combine(dir, "expected.trio"))), "Crash recovery changed composition fields");
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--close-worker") return CloseWorker(args[1], args[2]);
        if (args.Length == 2 && args[0] == "--crash-writer") {
            output = args[1]; visible = false; Application.EnableVisualStyles();
            using (var s = new Session(Pair(40), null, output)) { Call(s.Ui, "AddTitle"); CutField.Save(Project(s.Ui), Path.Combine(output, "expected.trio")); Application.Run(s.Form); }
            return 0;
        }
        if (args.Length == 0) { Console.Error.WriteLine("Usage: CutUiTests.exe <output-directory> [--visible]"); return 2; }
        output = Path.GetFullPath(args[0]); visible = args.Contains("--visible"); Directory.CreateDirectory(output); Application.EnableVisualStyles();
        Console.WriteLine("Windows=" + Environment.OSVersion + " CLR=" + Environment.Version + " StopwatchHz=" + Stopwatch.Frequency + " Visible=" + visible);
        if (args.Contains("--where-only")) { WhereTests(); Console.WriteLine("WHERE passed=" + passed + " failed=" + failed); return failed == 0 ? 0 : 1; }
        if (args.Contains("--round2-only")) { Test("isolated actionable errors and successful retries", ActionableErrors); Test("normal close during active export/preparation", ActiveClose); Console.WriteLine("ROUND2 passed=" + passed + " failed=" + failed); return failed == 0 ? 0 : 1; }
        Test("import/edit/save/open/export", Flow); Test("linked trim/history/keyboard focus", LinkedEdits); Test("relink/recovery discovery/decline/corruption/restore", RecoveryAndRelink);
        Test("multitrack/title/audio/snap/ripple/dissolve", Multitrack);
        if (visible) Test("paint/audio clock/play/pause/seek/end/resize/invalidation/disposal", Playback);
        else { pending++; Console.WriteLine("PENDING paint/playback telemetry: use --visible; Windows does not paint off-screen windows reliably."); }
        Test("positive-progress export/preparation cancellation and retry", LateCancellation); Test("default autosave timer/process termination/restart recovery", CrashRecovery);
        Test("isolated actionable errors and successful retries", ActionableErrors); Test("normal close during active export/preparation", ActiveClose);
        WhereTests();
        Console.WriteLine("RESULT passed=" + passed + " failed=" + failed + " pending=" + pending + "; physical audio/display synchronization NOT MEASURED");
        return failed != 0 ? 1 : pending != 0 ? 2 : 0;
    }
}
