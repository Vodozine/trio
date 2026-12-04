using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Trio
{
    // Blocking worker-thread API. Each operation owns its process and temporary files.
    public sealed class CutMedia : IDisposable
    {
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly object gate = new object();
        readonly Dictionary<string, Bitmap> frames = new Dictionary<string, Bitmap>();
        readonly Queue<string> frameOrder = new Queue<string>();
        bool disposed;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string N(double n) { return n.ToString("0.################", Inv); }
        static string I(long n) { return n.ToString(Inv); }
        static double Seconds(CutProject p, long n) { return (double)n * p.FpsDen / p.FpsNum; }
        static long Samples(CutProject p, long n) { return checked((long)Math.Round((decimal)n * p.FpsDen * 48000 / p.FpsNum, MidpointRounding.AwayFromZero)); }
        static string Rate(CutProject p) { return I(p.FpsNum) + "/" + I(p.FpsDen); }

        sealed class Job : IDisposable
        {
            public readonly string Dir = Path.Combine(Path.GetTempPath(), "Trio-cut-" + Guid.NewGuid().ToString("N"));
            public Job() { Directory.CreateDirectory(Dir); }
            public void Dispose() { try { Directory.Delete(Dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        CancellationTokenSource Token(CancellationToken cancel)
        {
            lock (gate) { if (disposed) throw new ObjectDisposedException("CutMedia"); return CancellationTokenSource.CreateLinkedTokenSource(cancel, lifetime.Token); }
        }
        // Windows CommandLineToArgvW quoting, no cmd.exe, shell or filter interpolation of paths.
        static string Quote(string s)
        {
            var b = new StringBuilder("\""); int slashes = 0;
            foreach (char c in s) { if (c == '\\') { slashes++; continue; } if (c == '"') b.Append('\\', slashes * 2 + 1); else b.Append('\\', slashes); b.Append(c); slashes = 0; }
            return b.Append('\\', slashes * 2).Append('"').ToString();
        }
        static string Binary(string name)
        {
            string bundled = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "cut-media", name + ".exe");
            if (File.Exists(bundled)) return bundled;
            foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                string folder = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));
                if (folder.Length == 0) continue;
                try { string candidate = Path.GetFullPath(Path.Combine(folder, name + ".exe")); if (File.Exists(candidate)) return candidate; }
                catch (ArgumentException) { } catch (NotSupportedException) { } catch (PathTooLongException) { }
            }
            throw new InvalidOperationException("Cannot start " + name + ". Install matching FFmpeg/ffprobe 8.x on PATH or place them in " + Path.GetDirectoryName(bundled) + ". No executable was found in either location.");
        }
        static string Run(string exe, List<string> args, string directory, CancellationToken cancel, Action<string> line)
        {
            cancel.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo(Binary(exe), string.Join(" ", args.Select(Quote).ToArray()));
            info.UseShellExecute = false; info.CreateNoWindow = true; info.RedirectStandardError = true; info.RedirectStandardOutput = true;
            if (directory != null) info.WorkingDirectory = directory;
            var errors = new StringBuilder(); var output = new StringBuilder(); object sync = new object(); Exception callbackError = null;
            using (var process = new Process())
            {
                process.StartInfo = info;
                process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) lock (sync) { errors.AppendLine(e.Data); if (errors.Length > 32768) errors.Remove(0, errors.Length - 32768); } };
                process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data == null) return; lock (sync) { if (output.Length < 1048576) output.AppendLine(e.Data); } if (line != null) try { line(e.Data); } catch (Exception ex) { callbackError = ex; } };
                try { process.Start(); }
                catch (Exception ex) { throw new InvalidOperationException("Cannot start " + exe + ". Install FFmpeg/ffprobe 8.x or package them in tools/cut-media. " + ex.Message, ex); }
                process.BeginErrorReadLine(); process.BeginOutputReadLine();
                try
                {
                    while (!process.WaitForExit(50)) { cancel.ThrowIfCancellationRequested(); if (callbackError != null) throw new InvalidOperationException("Media progress callback failed", callbackError); }
                    process.WaitForExit(); cancel.ThrowIfCancellationRequested();
                    if (callbackError != null) throw new InvalidOperationException("Media progress callback failed", callbackError);
                    if (process.ExitCode != 0) throw new InvalidOperationException(exe + " exited " + process.ExitCode + ": " + errors);
                    return output.ToString();
                }
                finally { if (!process.HasExited) { try { process.Kill(); } catch (InvalidOperationException) { } process.WaitForExit(); } }
            }
        }
        static List<string> Args() { return new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-filter_complex_threads", "1" }; }
        static void LocalFile(string path) { if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) throw new FileNotFoundException("Media file is missing; relink it: " + path, path); }

        public CutProbe Probe(string path)
        { return Probe(path, CancellationToken.None); }
        CutProbe Probe(string path, CancellationToken cancel)
        {
            LocalFile(path);
            using (var token = Token(cancel))
            {
                string data = Run("ffprobe", new List<string> { "-v", "error", "-show_entries", "stream=codec_type,width,height,avg_frame_rate,sample_rate,color_transfer:format=duration", "-of", "default=noprint_wrappers=0", Path.GetFullPath(path) }, null, token.Token, null);
                var p = new CutProbe(); string kind = "";
                foreach (string raw in data.Split('\n'))
                {
                    string s = raw.Trim(); if (s == "[STREAM]") kind = "";
                    int pos = s.IndexOf('='); if (pos < 0) continue; string k = s.Substring(0, pos), v = s.Substring(pos + 1); int n; double d;
                    if (k == "codec_type") { kind = v; p.HasVideo |= v == "video"; p.HasAudio |= v == "audio"; }
                    if (k == "width" && p.Width == 0 && int.TryParse(v, out n)) p.Width = n;
                    if (k == "height" && p.Height == 0 && int.TryParse(v, out n)) p.Height = n;
                    if (k == "sample_rate" && p.AudioRate == 0 && int.TryParse(v, out n)) p.AudioRate = n;
                    if (k == "avg_frame_rate" && kind == "video" && p.FpsNum == 0) { string[] f = v.Split('/'); if (f.Length == 2) { int.TryParse(f[0], out p.FpsNum); int.TryParse(f[1], out p.FpsDen); } }
                    if (k == "duration" && double.TryParse(v, NumberStyles.Float, Inv, out d)) p.DurationSeconds = d;
                    if (k == "color_transfer" && (v == "smpte2084" || v == "arib-std-b67")) throw new NotSupportedException("HDR input requires tone mapping and is outside cut's SDR contract: " + path);
                }
                if (!p.HasVideo && !p.HasAudio) throw new NotSupportedException("No decodable audio/video stream: " + path);
                return p;
            }
        }
        static CutProject Snapshot(CutProject project)
        {
            if (project == null) throw new ArgumentNullException("project");
            CutProject p = CutModel.Clone(project);
            foreach (CutCheck check in CutModel.Validate(p))
                if ((check.State == "unmet" || check.State == "unsupported") && !check.Name.StartsWith("promise", StringComparison.Ordinal) && !check.Name.StartsWith("result:", StringComparison.Ordinal))
                    throw new InvalidOperationException(check.Name + ": " + check.Detail);
            if (p.Width != 1920 || p.Height != 1080 || p.AudioRate != 48000 || p.FpsNum <= 0 || p.FpsDen <= 0 || (double)p.FpsNum / p.FpsDen > 120)
                throw new NotSupportedException("cut supports 1920x1080 SDR, 48 kHz stereo and rational frame rates up to 120 fps.");
            if (CutModel.Duration(p) <= 0) throw new InvalidOperationException("The composition is empty.");
            foreach (CutClip c in p.Clips)
            {
                if (c.Start < 0 || c.In < 0 || c.Length <= 0 || c.FadeIn < 0 || c.FadeOut < 0 || c.FadeIn > c.Length || c.FadeOut > c.Length || !Finite(c.Gain) || c.Gain < 0 || !Finite(c.Opacity) || c.Opacity < 0 || c.Opacity > 1 || !Finite(c.Scale) || c.Scale <= 0 || c.Scale > 8 || !Finite(c.X) || !Finite(c.Y)) throw new InvalidOperationException("Invalid media parameters in clip " + c.Id);
                CutTrack t = p.Tracks.Find(x => x.Id == c.TrackId); if (t == null || (t.Kind != "video" && t.Kind != "audio" && t.Kind != "title")) throw new InvalidOperationException("Unknown track for " + c.Id);
                if (t.Kind != "title") { CutAsset a = p.Assets.Find(x => x.Id == c.AssetId); if (a == null) throw new InvalidOperationException("Unknown asset for " + c.Id); LocalFile(a.Path); a.Path = Path.GetFullPath(a.Path); }
            }
            return p;
        }
        static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        sealed class Graph { public List<string> Args = CutMedia.Args(); public string Video, Audio; public string Text; }
        Graph Translate(CutProject p, Job job, bool video, bool audio, CancellationToken cancel)
        {
            var g = new Graph(); var filters = new List<string>(); long duration = CutModel.Duration(p); int input = 0, layer = 0; var sounds = new List<string>();
            if (video) { filters.Add("color=c=black:s=1920x1080:r=" + Rate(p) + ",trim=end_frame=" + I(duration) + ",settb=expr=" + I(p.FpsDen) + "/" + I(p.FpsNum) + "[base]"); g.Video = "base"; }
            if (audio) { filters.Add("anullsrc=r=48000:cl=stereo,atrim=end_sample=" + I(Samples(p, duration)) + "[silence]"); sounds.Add("silence"); }
            foreach (CutTrack track in p.Tracks.OrderBy(t => t.Order))
            foreach (CutClip c in p.Clips.Where(x => x.TrackId == track.Id))
            {
                cancel.ThrowIfCancellationRequested();
                if (track.Muted || (track.Kind == "audio" ? !audio : !video)) continue;
                string tag = "c" + I(layer++), source;
                if (track.Kind == "title")
                {
                    source = Path.Combine(job.Dir, tag + ".png");
                    using (var bmp = new Bitmap(1920, 1080, PixelFormat.Format32bppArgb))
                    using (var canvas = Graphics.FromImage(bmp))
                    using (var font = new Font("Segoe UI", 64, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    { canvas.Clear(Color.Transparent); canvas.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; canvas.DrawString(c.Text ?? "", font, Brushes.White, new RectangleF(80, 80, 1760, 920), format); bmp.Save(source, ImageFormat.Png); }
                    g.Args.AddRange(new[] { "-loop", "1", "-framerate", Rate(p), "-i", source });
                }
                else
                {
                    CutAsset asset = p.Assets.Find(a => a.Id == c.AssetId); source = asset.Path;
                    CutProbe probe = Probe(source, cancel);
                    if (track.Kind == "audio" && !probe.HasAudio) throw new InvalidOperationException("Audio clip has no audio stream: " + c.Id);
                    if (track.Kind != "audio" && !probe.HasVideo) throw new InvalidOperationException("Video clip has no video stream: " + c.Id);
                    if (asset.Kind != "image" && probe.DurationSeconds > 0 && Seconds(p, checked(c.In + c.Length)) > probe.DurationSeconds + Seconds(p, 1))
                        throw new InvalidOperationException("Source range exceeds available media in clip " + c.Id);
                    if (asset.Kind == "image") g.Args.AddRange(new[] { "-loop", "1", "-framerate", Rate(p) });
                    g.Args.AddRange(new[] { "-i", source });
                }
                int index = input++;
                if (track.Kind == "audio")
                {
                    long len = Samples(p, c.Length);
                    string f = "[" + index + ":a:0]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,asetpts=PTS-STARTPTS,atrim=start_sample=" + I(Samples(p, c.In)) + ":end_sample=" + I(Samples(p, checked(c.In + c.Length))) + ",asetpts=PTS-STARTPTS,apad=whole_len=" + I(len) + ",atrim=end_sample=" + I(len) + ",volume=" + N(c.Gain);
                    if (c.FadeIn > 0) f += ",afade=t=in:ss=0:ns=" + I(Samples(p, c.FadeIn));
                    if (c.FadeOut > 0) f += ",afade=t=out:ss=" + I(Samples(p, c.Length - c.FadeOut)) + ":ns=" + I(Samples(p, c.FadeOut));
                    f += ",adelay=" + I(Samples(p, c.Start)) + "S:all=1[" + tag + "]";
                    filters.Add(f); sounds.Add(tag);
                }
                else
                {
                    string f = "[" + index + ":v:0]setpts=PTS-STARTPTS,fps=fps=" + Rate(p) + ":start_time=0:round=near,trim=start_frame=" + I(c.In) + ":end_frame=" + I(checked(c.In + c.Length)) + ",setpts=PTS-STARTPTS,scale=w='max(2,trunc(iw*sar*min(1920/(iw*sar),1080/ih)*" + N(c.Scale) + "/2)*2)':h='max(2,trunc(ih*min(1920/(iw*sar),1080/ih)*" + N(c.Scale) + "/2)*2)',setsar=1,format=rgba,colorchannelmixer=aa=" + N(c.Opacity);
                    if (c.FadeIn > 0) f += ",fade=t=in:s=0:n=" + I(c.FadeIn) + ":alpha=1";
                    if (c.FadeOut > 0) f += ",fade=t=out:s=" + I(c.Length - c.FadeOut) + ":n=" + I(c.FadeOut) + ":alpha=1";
                    f += ",settb=expr=" + I(p.FpsDen) + "/" + I(p.FpsNum) + ",setpts=PTS+" + I(c.Start) + "[" + tag + "]";
                    filters.Add(f); string next = "v" + I(layer);
                    filters.Add("[" + g.Video + "][" + tag + "]overlay=x='(W-w)/2+" + N(c.X) + "':y='(H-h)/2+" + N(c.Y) + "':eof_action=pass:repeatlast=0:format=auto:alpha=straight:enable='gte(n," + I(c.Start) + ")*lt(n," + I(checked(c.Start + c.Length)) + ")'[" + next + "]"); g.Video = next;
                }
            }
            if (audio) { filters.Add(string.Concat(sounds.Select(s => "[" + s + "]")) + "amix=inputs=" + sounds.Count + ":normalize=0:duration=longest,aeval=exprs='clip(val(0),-1,1)|clip(val(1),-1,1)',atrim=end_sample=" + I(Samples(p, duration)) + "[audio]"); g.Audio = "audio"; }
            g.Text = string.Join(";\n", filters.ToArray()); return g;
        }
        static void Filter(Graph g, Job job)
        {
            string file = Path.Combine(job.Dir, "graph.txt"); File.WriteAllText(file, g.Text, new UTF8Encoding(false)); g.Args.AddRange(new[] { "-filter_complex_script", file });
        }
        static string Key(CutProject p, long frame)
        {
            var s = new StringBuilder(); s.Append(Rate(p)).Append('|').Append(frame);
            foreach (CutAsset a in p.Assets) { var f = new FileInfo(a.Path); s.Append('|').Append(a.Id).Append('|').Append(a.Path).Append('|').Append(f.Exists ? f.Length : -1).Append('|').Append(f.Exists ? f.LastWriteTimeUtc.Ticks : 0); }
            foreach (CutTrack t in p.Tracks) s.Append('|').Append(t.Id).Append('|').Append(t.Kind).Append('|').Append(t.Order).Append('|').Append(t.Muted);
            foreach (CutClip c in p.Clips) s.Append('|').Append(c.Id).Append('|').Append(c.TrackId).Append('|').Append(c.AssetId).Append('|').Append(c.Text).Append('|').Append(c.Start).Append('|').Append(c.In).Append('|').Append(c.Length).Append('|').Append(c.FadeIn).Append('|').Append(c.FadeOut).Append('|').Append(N(c.Opacity)).Append('|').Append(N(c.Gain)).Append('|').Append(N(c.Scale)).Append('|').Append(N(c.X)).Append('|').Append(N(c.Y));
            using (var hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(s.ToString())));
        }
        public Bitmap RenderFrame(CutProject project, long frame, CancellationToken cancel)
        {
            using (var token = Token(cancel))
            {
                token.Token.ThrowIfCancellationRequested(); CutProject p = Snapshot(project);
                if (frame < 0 || frame >= CutModel.Duration(p)) throw new ArgumentOutOfRangeException("frame");
                string key = Key(p, frame);
                lock (gate) { Bitmap cached; if (frames.TryGetValue(key, out cached)) return (Bitmap)cached.Clone(); }
                using (var job = new Job())
                {
                    Graph g = Translate(p, job, true, false, token.Token);
                    g.Text += ";\n[" + g.Video + "]select=eq(n\\," + I(frame) + ")[frame]"; Filter(g, job);
                    string file = Path.Combine(job.Dir, "frame.bmp"); g.Args.AddRange(new[] { "-map", "[frame]", "-frames:v", "1", "-c:v", "bmp", file });
                    Run("ffmpeg", g.Args, job.Dir, token.Token, null);
                    if (!File.Exists(file)) throw new InvalidOperationException("No video frame at " + frame);
                    Bitmap result; using (var loaded = new Bitmap(file)) result = new Bitmap(loaded);
                    lock (gate)
                    {
                        if (!disposed && !frames.ContainsKey(key)) { frames.Add(key, (Bitmap)result.Clone()); frameOrder.Enqueue(key); while (frames.Count > 8) { string old = frameOrder.Dequeue(); frames[old].Dispose(); frames.Remove(old); } }
                    }
                    return result;
                }
            }
        }
        public void Export(CutProject project, string outputPath, Action<double> progress, CancellationToken cancel)
        { RenderFile(project, outputPath, progress, cancel, true, false); }
        // Same composition, 640x360 proxy for a native media player's synchronized playback.
        public void RenderPreview(CutProject project, string outputPath, Action<double> progress, CancellationToken cancel)
        { RenderFile(project, outputPath, progress, cancel, true, true); }
        // Portable WinForms fallback: index JPEGs by the PCM device's playback clock.
        // Destination must be new. Caller owns/deletes the completed directory.
        public void PreparePlayback(CutProject project, string directory, Action<double> progress, CancellationToken cancel)
        {
            using (var token = Token(cancel))
            {
                CutProject p = Snapshot(project); string target = Path.GetFullPath(directory);
                if (Directory.Exists(target) || File.Exists(target)) throw new IOException("Playback destination must be a new directory: " + target);
                string parent = Path.GetDirectoryName(target);
                if (!Directory.Exists(parent)) throw new DirectoryNotFoundException(parent);
                string temporary = Path.Combine(parent, ".cut-playback-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temporary);
                try
                {
                    using (var job = new Job())
                    {
                        Graph g = Translate(p, job, true, true, token.Token);
                        g.Text += ";\n[" + g.Video + "]scale=640:360,format=yuvj420p[playback]";
                        Filter(g, job);
                        g.Args.AddRange(new[] { "-progress", "pipe:1", "-nostats", "-map", "[playback]", "-an", "-c:v", "mjpeg", "-q:v", "2", "-r", Rate(p), "-frames:v", I(CutModel.Duration(p)), "-start_number", "0", Path.Combine(temporary, "frame%09d.jpg"), "-map", "[audio]", "-vn", "-c:a", "pcm_s16le", "-ar", "48000", "-ac", "2", "-t", N(Seconds(p, CutModel.Duration(p))), Path.Combine(temporary, "audio.wav") });
                        if (progress != null) progress(0);
                        Run("ffmpeg", g.Args, job.Dir, token.Token, delegate(string line) { double us; if (progress != null && line.StartsWith("out_time_us=") && double.TryParse(line.Substring(12), NumberStyles.Float, Inv, out us)) progress(Math.Min(.99, Math.Max(0, us / 1000000 / Seconds(p, CutModel.Duration(p))))); });
                    }
                    token.Token.ThrowIfCancellationRequested();
                    if (Directory.GetFiles(temporary, "frame*.jpg").LongLength != CutModel.Duration(p)) throw new InvalidOperationException("Playback frame cache is incomplete.");
                    File.WriteAllText(Path.Combine(temporary, "timing.txt"), "fps=" + Rate(p) + "\nframes=" + I(CutModel.Duration(p)) + "\nwidth=640\nheight=360\n");
                    Directory.Move(temporary, target);
                    if (progress != null) progress(1);
                }
                finally { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); }
            }
        }
        public void RenderAudio(CutProject project, string wavPath, CancellationToken cancel)
        { RenderFile(project, wavPath, null, cancel, false, false); }
        void RenderFile(CutProject project, string path, Action<double> progress, CancellationToken cancel, bool video, bool proxy)
        {
            using (var token = Token(cancel))
            {
                token.Token.ThrowIfCancellationRequested(); CutProject p = Snapshot(project); string target = Path.GetFullPath(path);
                if (p.Assets.Any(a => string.Equals(Path.GetFullPath(a.Path), target, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Output must not overwrite source media.");
                string directory = Path.GetDirectoryName(target); if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
                string temp = Path.Combine(directory, ".cut-" + Guid.NewGuid().ToString("N") + (video ? ".mp4" : ".wav"));
                try
                {
                    using (var job = new Job())
                    {
                        Graph g = Translate(p, job, video, true, token.Token);
                        if (video) { g.Text += ";\n[" + g.Video + "]" + (proxy ? "scale=640:360," : "") + "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709[outvideo]"; }
                        Filter(g, job);
                        if (video) g.Args.AddRange(new[] { "-map", "[outvideo]", "-c:v", "libx264", "-preset", proxy ? "ultrafast" : "veryfast", "-crf", proxy ? "25" : "18", "-pix_fmt", "yuv420p", "-r", Rate(p), "-frames:v", I(CutModel.Duration(p)), "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709", "-color_range", "tv" });
                        g.Args.AddRange(new[] { "-map", "[audio]", "-c:a", video ? "aac" : "pcm_s16le", "-ar", "48000", "-ac", "2", "-t", N(Seconds(p, CutModel.Duration(p))) });
                        if (video) g.Args.AddRange(new[] { "-b:a", "192k", "-movflags", "+faststart" });
                        g.Args.AddRange(new[] { "-progress", "pipe:1", "-nostats", temp });
                        if (progress != null) progress(0);
                        Run("ffmpeg", g.Args, job.Dir, token.Token, delegate(string line) { if (progress == null || !line.StartsWith("out_time_us=")) return; double us; if (double.TryParse(line.Substring(12), NumberStyles.Float, Inv, out us)) progress(Math.Min(.99, Math.Max(0, us / 1000000 / Seconds(p, CutModel.Duration(p))))); });
                    }
                    token.Token.ThrowIfCancellationRequested();
                    if (video)
                    {
                        CutProbe result = Probe(temp, token.Token);
                        if (!result.HasVideo || !result.HasAudio || result.Width != (proxy ? 640 : 1920) || result.Height != (proxy ? 360 : 1080)) throw new InvalidOperationException("Export verification failed: missing streams or wrong dimensions.");
                    }
                    if (File.Exists(target)) File.Replace(temp, target, null); else File.Move(temp, target);
                    if (progress != null) progress(1);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
        }
        public float[] Waveform(string path, int bins, CancellationToken cancel)
        {
            if (bins <= 0 || bins > 1000000) throw new ArgumentOutOfRangeException("bins"); LocalFile(path);
            using (var token = Token(cancel))
            using (var job = new Job())
            {
                string raw = Path.Combine(job.Dir, "wave.f32"); var args = Args();
                args.AddRange(new[] { "-i", Path.GetFullPath(path), "-map", "0:a:0", "-vn", "-ac", "1", "-ar", "8000", "-c:a", "pcm_f32le", "-f", "f32le", raw });
                Run("ffmpeg", args, job.Dir, token.Token, null); var result = new float[bins];
                using (var reader = new BinaryReader(File.OpenRead(raw)))
                {
                    long count = reader.BaseStream.Length / 4;
                    for (long i = 0; i < count; i++) { if (i % 8192 == 0) token.Token.ThrowIfCancellationRequested(); int bin = (int)((decimal)i * bins / count); float value = Math.Abs(reader.ReadSingle()); if (!float.IsNaN(value)) result[bin] = Math.Max(result[bin], Math.Min(1, value)); }
                }
                return result;
            }
        }
        public void Dispose()
        {
            lock (gate) { if (disposed) return; disposed = true; lifetime.Cancel(); foreach (Bitmap b in frames.Values) b.Dispose(); frames.Clear(); frameOrder.Clear(); }
        }
    }
}
