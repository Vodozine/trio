using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Drawing;
using Trio;

internal static partial class CutUiTests
{
    static void ActionableErrors()
    {
        using (var s = new Session(new CutProject())) {
            var ui = s.Ui; string initial = Fingerprint(Project(ui));
            string invalid = Path.Combine(output, "invalid.mp4"); File.WriteAllText(invalid, "This is not a media container.");
            Call(ui, "ImportFiles", (object)new[] { invalid }); Idle(ui);
            Require(Status(ui).Contains("Error") && Status(ui).Contains("invalid.mp4") && Fingerprint(Project(ui)) == initial, "Invalid-media error is not actionable or changed project");
            string originalPath = Environment.GetEnvironmentVariable("PATH");
            try {
                Environment.SetEnvironmentVariable("PATH", Path.Combine(output, "no-backend")); // This process only; never rename tools.
                Call(ui, "ImportFiles", (object)new[] { Fixture("a.mp4") }); Idle(ui);
                Require(Status(ui).Contains("Cannot start ffprobe") && Fingerprint(Project(ui)) == initial, "Missing-backend error not actionable or changed project");
            } finally { Environment.SetEnvironmentVariable("PATH", originalPath); }
            Call(ui, "ImportFiles", (object)new[] { Fixture("a.mp4") }); Idle(ui); Require(Project(ui).Assets.Count == 1, "Import retry failed");
            Set(ui, "sourceOut", 40L); Call(ui, "AddAsset"); string before = Fingerprint(Project(ui));
            string noBackend = Path.Combine(output, "missing-backend.mp4");
            try {
                Environment.SetEnvironmentVariable("PATH", Path.Combine(output, "no-backend"));
                Call(ui, "ExportTo", noBackend); Idle(ui);
                Require(Status(ui).Contains("Cannot start") && Status(ui).Contains("missing-backend.mp4") && Fingerprint(Project(ui)) == before && !File.Exists(noBackend), "Missing export backend lost action/path/project or left output");
            } finally { Environment.SetEnvironmentVariable("PATH", originalPath); }
            string locked = Path.Combine(output, "locked-output.mp4"); byte[] sentinel = { 1, 3, 5, 7 }; File.WriteAllBytes(locked, sentinel);
            using (var held = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
                Call(ui, "ExportTo", locked); Idle(ui);
                Require(Status(ui).Contains("Error") && Status(ui).Contains("locked-output.mp4") && Status(ui).Contains("Exporting") && Fingerprint(Project(ui)) == before, "Unwritable-output error lost project/action/path");
                Console.WriteLine("  locked-output diagnostic=" + Status(ui));
            }
            Require(File.ReadAllBytes(locked).SequenceEqual(sentinel), "Failed overwrite damaged existing destination");
            Require(!Directory.GetFiles(output, ".cut-*.mp4").Any(), "Failed export left partial output");
            Call(ui, "ExportTo", locked); Idle(ui); Require(File.ReadAllBytes(locked).Length > 4, "Export retry failed");
        }
    }
    static int[] MediaChildren(int parent)
    {
        using (var query = new ManagementObjectSearcher("SELECT ProcessId FROM Win32_Process WHERE ParentProcessId=" + parent + " AND (Name='ffmpeg.exe' OR Name='ffprobe.exe')"))
        using (var rows = query.Get()) return rows.Cast<ManagementObject>().Select(row => Convert.ToInt32(row["ProcessId"])).ToArray();
    }
    static bool Running(int pid) { try { using (var p = Process.GetProcessById(pid)) return !p.HasExited; } catch (ArgumentException) { return false; } }
    static int CloseWorker(string directory, string mode)
    {
        output = directory; visible = false; Application.EnableVisualStyles(); Directory.CreateDirectory(directory);
        var p = Pair(40); p.Tracks.Add(new CutTrack { Id = "title", Kind = "title", Order = 2 }); p.Clips.Add(new CutClip { Id = "long", TrackId = "title", Text = "bounded close test", Length = 1800 });
        // No message pumping after close: reproduce a real main message loop exiting immediately.
        using (var form = new Form { Location = new Point(-2500, -2500), StartPosition = FormStartPosition.Manual })
        using (var ui = new CutPanel(p)) {
            Set(ui, "recoveryFolder", directory); Set(ui, "recoveryPath", Path.Combine(directory, "recovery.trio")); form.Controls.Add(ui);
            var timer = new System.Windows.Forms.Timer { Interval = 10 }; var clock = Stopwatch.StartNew();
            form.Shown += delegate { if (mode.EndsWith("export")) Call(ui, "ExportTo", Path.Combine(directory, "closed.mp4")); else Call(ui, "TogglePlayback"); timer.Start(); };
            timer.Tick += delegate {
                var bar = (ProgressBar)Get(ui, "progress");
                if (bar.Value > 0 && (bool)Get(ui, "busy")) {
                    timer.Stop(); File.WriteAllLines(Path.Combine(directory, "children.txt"), MediaChildren(Process.GetCurrentProcess().Id).Select(id => id.ToString()));
                    File.WriteAllText(Path.Combine(directory, "cache.txt"), (string)Get(ui, "sessionFolder"));
                    File.WriteAllText(Path.Combine(directory, "closing.txt"), DateTime.UtcNow.ToString("O"));
                    var closeClock = Stopwatch.StartNew(); if (mode.StartsWith("dispose-")) ui.Dispose(); form.Close(); File.WriteAllText(Path.Combine(directory, "close-ms.txt"), closeClock.ElapsedMilliseconds.ToString());
                } else if (clock.ElapsedMilliseconds > 20000) { timer.Stop(); File.WriteAllText(Path.Combine(directory, "failure.txt"), Status(ui)); form.Close(); }
            };
            Application.Run(form); timer.Dispose();
        }
        return 0;
    }
    static void ActiveClose()
    {
        foreach (string mode in new[] { "export", "prepare", "dispose-export", "dispose-prepare" }) {
            string dir = Path.Combine(output, "close-" + mode); Directory.CreateDirectory(dir); int[] owned = new int[0];
            using (var child = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--close-worker \"" + dir + "\" " + mode) { UseShellExecute = false, CreateNoWindow = true })) {
                try {
                    Until(() => File.Exists(Path.Combine(dir, "closing.txt")) || child.HasExited, 25000, "Close worker never reached active progress");
                    Require(File.Exists(Path.Combine(dir, "closing.txt")), "Could not exercise active " + mode + " close");
                    owned = File.ReadAllLines(Path.Combine(dir, "children.txt")).Select(int.Parse).ToArray(); Require(owned.Length > 0, "No owned encoder process observed before close");
                    Require(child.WaitForExit(5000), "Normal close hung beyond 5 seconds"); Require(child.ExitCode == 0, "Close worker failed");
                    var cleanup = Stopwatch.StartNew(); while (owned.Any(Running) && cleanup.ElapsedMilliseconds < 3000) Thread.Sleep(20);
                    Require(!owned.Any(Running), "Normal close orphaned encoder PID(s): " + string.Join(",", owned.Where(Running)));
                    string cache = File.ReadAllText(Path.Combine(dir, "cache.txt"));
                    Require(!File.Exists(Path.Combine(dir, "closed.mp4")) && !Directory.GetFiles(dir, ".cut-*.mp4").Any() && !Directory.Exists(cache), "Normal close left incomplete output/cache");
                    Console.WriteLine("  normal_close_" + mode + "_ms=" + File.ReadAllText(Path.Combine(dir, "close-ms.txt")) + " owned_children=" + owned.Length + " all_exited=true");
                } finally {
                    if (!child.HasExited) { child.Kill(); child.WaitForExit(); }
                    // Only PIDs positively attributed to our child above are cleaned up on failure.
                    foreach (int pid in owned) if (Running(pid)) using (var leftover = Process.GetProcessById(pid)) { leftover.Kill(); leftover.WaitForExit(); }
                }
            }
        }
    }
}
