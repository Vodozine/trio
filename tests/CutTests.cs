// Independent contract gate. Compile with product sources and /main:CutTests.
// C# 5 / .NET Framework; never links substitute model/media implementations.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Trio;

public static class CutTests
{
    static int passed, failed, pending;
    static string root, output, fixtures;
    static void Need(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Test(string name, Action action)
    {
        try { action(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.GetType().Name + ": " + e.Message); }
    }
    static void Reject(Action action)
    {
        bool rejected = false;
        try { action(); } catch (ArgumentException) { rejected = true; }
        catch (InvalidOperationException) { rejected = true; } catch (FormatException) { rejected = true; }
        catch (InvalidDataException) { rejected = true; }
        catch (OverflowException) { rejected = true; }
        Need(rejected, "invalid operation was accepted (or threw an unrelated error)");
    }
    static CutClip Clip(string id, string track, string asset, long start, long source, long length)
    {
        return new CutClip { Id = id, TrackId = track, AssetId = asset, LinkId = "", Text = "",
            Start = start, In = source, Length = length, Gain = 1, Opacity = 1, Scale = 1 };
    }
    static CutProject Project()
    {
        var p = new CutProject { Name = "independent export", Width = 1920, Height = 1080,
            FpsNum = 30, FpsDen = 1, AudioRate = 48000 };
        p.Assets.Add(new CutAsset { Id = "a", Path = Path.Combine(fixtures, "a.mp4"), Kind = "video", DurationFrames = 120, HasAudio = true });
        p.Assets.Add(new CutAsset { Id = "b", Path = Path.Combine(fixtures, "b.mp4"), Kind = "video", DurationFrames = 120, HasAudio = true });
        p.Assets.Add(new CutAsset { Id = "dialogue", Path = Path.Combine(fixtures, "dialogue.wav"), Kind = "audio", DurationFrames = 120, HasAudio = true });
        p.Assets.Add(new CutAsset { Id = "music", Path = Path.Combine(fixtures, "music.wav"), Kind = "audio", DurationFrames = 120, HasAudio = true });
        p.Tracks.Add(new CutTrack { Id = "v1", Kind = "video", Order = 0 });
        p.Tracks.Add(new CutTrack { Id = "v2", Kind = "video", Order = 1 });
        p.Tracks.Add(new CutTrack { Id = "dialogue", Kind = "audio", Order = 2 });
        p.Tracks.Add(new CutTrack { Id = "music", Kind = "audio", Order = 3 });
        p.Clips.Add(Clip("picture", "v1", "a", 0, 0, 90));
        p.Clips.Add(Clip("overlay", "v2", "b", 45, 0, 30));
        p.Clips[1].Scale = .5; p.Clips[1].Opacity = .5;
        p.Clips.Add(Clip("speech", "dialogue", "dialogue", 0, 0, 90)); p.Clips[2].Gain = .5;
        p.Clips.Add(Clip("score", "music", "music", 0, 0, 90)); p.Clips[3].Gain = .25;
        p.Promises.Add(new CutPromise { Name = "ninety frames", Metric = "duration-frames", Expected = 90, Tolerance = 0 });
        return p;
    }
    static CutProject Linked()
    {
        var p = Project(); p.Clips.Clear(); p.Promises.Clear();
        p.Clips.Add(Clip("v", "v1", "a", 0, 0, 30));
        p.Clips.Add(Clip("a", "dialogue", "a", 0, 0, 30));
        p.Clips[0].LinkId = p.Clips[1].LinkId = "pair";
        p.Clips.Add(Clip("next-v", "v1", "b", 30, 0, 30));
        p.Clips.Add(Clip("next-a", "dialogue", "b", 30, 0, 30));
        p.Clips[2].LinkId = p.Clips[3].LinkId = "next-pair";
        return p;
    }
    static CutClip Find(CutProject p, string id)
    {
        foreach (var c in p.Clips) if (c.Id == id) return c;
        throw new Exception("missing clip " + id);
    }
    static string Meaning(CutProject p)
    {
        // Asset probe metadata is derived, not required field vocabulary.
        var b = new StringBuilder(); Action<object> add = delegate(object v) {
            string s = Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
            b.Append(s.Length).Append(':').Append(s).Append('|'); };
        add(p.Name); add(p.Width); add(p.Height); add(p.FpsNum); add(p.FpsDen); add(p.AudioRate);
        foreach (var a in p.Assets) { add(a.Id); add(Path.GetFullPath(a.Path)); add(a.Kind); }
        foreach (var t in p.Tracks) { add(t.Id); add(t.Kind); add(t.Order); add(t.Muted); }
        foreach (var c in p.Clips) {
            add(c.Id); add(c.TrackId); add(c.AssetId); add(c.LinkId); add(c.Text);
            add(c.Start); add(c.In); add(c.Length); add(c.FadeIn); add(c.FadeOut);
            add(c.Gain); add(c.Opacity); add(c.X); add(c.Y); add(c.Scale);
        }
        foreach (var r in p.Promises) { add(r.Name); add(r.Metric); add(r.Expected); add(r.Tolerance); }
        return b.ToString();
    }
    static bool Has(List<CutCheck> checks, string state)
    { foreach (var c in checks) if (c.State == state) return true; return false; }
    static CutCheck Named(List<CutCheck> checks, string name)
    { foreach (var c in checks) if (c.Name == name) return c; throw new Exception("check failed to name promise: " + name); }
    static void Invalid(Action<CutProject> change)
    {
        var p = Project(); change(p);
        var checks = CutModel.Validate(p);
        Need(Has(checks, "unmet") || Has(checks, "unsupported"), "invalid model was not rejected: " + Describe(checks));
    }
    static string Describe(List<CutCheck> checks)
    { var b = new StringBuilder(); foreach (var c in checks) b.Append(c.Name).Append('=').Append(c.State).Append(' ').Append(c.Detail).Append("; "); return b.ToString(); }
    static CutProject Parse(string clause, string result)
    {
        return CutField.Parse(new List<Intention> {
            new Intention { There = "the workspace", That = "cut version=1 width=1920 height=1080 fps=30/1 audio-rate=48000", Result = result },
            new Intention { There = "the composition", That = clause } }, fixtures);
    }
    static void ModelTests()
    {
        Test("baseline model valid and duration counts overlapping intervals once", delegate {
            var p = Project(); Need(CutModel.Duration(p) == 90, "duration !=90");
            Need(!Has(CutModel.Validate(p), "unmet") && !Has(CutModel.Validate(p), "unsupported"), "valid project rejected");
        });
        Test("deep clone owns assets tracks clips promises", delegate {
            var p = Project(); string before = Meaning(p); var q = CutModel.Clone(p);
            q.Assets[0].Path = "other"; q.Tracks[0].Muted = true; q.Clips[0].Length = 2; q.Promises[0].Expected = 2;
            Need(Meaning(p) == before, "clone aliases original");
        });
        Test("history snapshots and branching redo", delegate {
            var p = Project(); string initial = Meaning(p); var h = new CutHistory(p);
            p.Clips[0].Length = 1; Need(Meaning(h.Current) == initial, "history aliases constructor input");
            var next = CutModel.Clone(h.Current); next.Clips[0].X = 15; string changed = Meaning(next);
            h.Apply(next); next.Clips[0].X = 99; Need(Meaning(h.Current) == changed, "history aliases Apply input");
            Need(h.Undo() && Meaning(h.Current) == initial, "undo fails to restore all fields");
            Need(!h.Undo(), "undo before initial should be false");
            Need(h.Redo() && Meaning(h.Current) == changed && !h.Redo(), "redo boundaries");
            h.Undo(); next = CutModel.Clone(h.Current); next.Name = "branch"; h.Apply(next);
            Need(!h.Redo() && h.Current.Name == "branch", "new edit must discard redo branch");
        });
        Test("named deliberately unmet promise", delegate {
            var p = Project(); p.Promises[0].Name = "deliberate-failure"; p.Promises[0].Expected = 91;
            var c = Named(CutModel.CheckPromises(p), "deliberate-failure");
            Need(c.State == "unmet" && !String.IsNullOrWhiteSpace(c.Detail), "failure must be named and explained");
            p.Promises[0].Expected = 90; Need(Named(CutModel.CheckPromises(p), "deliberate-failure").State == "satisfied", "true duration promise");
        });
        Test("unknown and output promises never falsely satisfied", delegate {
            var p = Project(); p.Promises.Add(new CutPromise { Name = "future", Metric = "telepathy", Expected = 1 });
            p.Promises.Add(new CutPromise { Name = "unrendered", Metric = "output-frame-count", Expected = 90 });
            var checks = CutModel.CheckPromises(p);
            Need(Named(checks, "future").State == "unsupported", "unknown metric must be unsupported");
            string state = Named(checks, "unrendered").State;
            Need(state == "pending" || state == "unsupported", "unrendered output asserted verified");
        });
        Test("negative start", delegate { Invalid(delegate(CutProject p) { p.Clips[0].Start = -1; }); });
        Test("negative source in", delegate { Invalid(delegate(CutProject p) { p.Clips[0].In = -1; }); });
        Test("zero length", delegate { Invalid(delegate(CutProject p) { p.Clips[0].Length = 0; }); });
        Test("unknown track", delegate { Invalid(delegate(CutProject p) { p.Clips[0].TrackId = "absent"; }); });
        Test("unknown asset", delegate { Invalid(delegate(CutProject p) { p.Clips[0].AssetId = "absent"; }); });
        Test("duplicate clip id", delegate { Invalid(delegate(CutProject p) { p.Clips[1].Id = p.Clips[0].Id; }); });
        Test("NaN gain", delegate { Invalid(delegate(CutProject p) { p.Clips[0].Gain = Double.NaN; }); });
        foreach (string property in new[] { "Gain", "Opacity", "X", "Y", "Scale" }) {
            foreach (double bad in new[] { Double.NaN, Double.PositiveInfinity, Double.NegativeInfinity }) {
                string selected = property; double value = bad;
                Test("nonfinite " + selected + "=" + value, delegate {
                    Invalid(delegate(CutProject p) { typeof(CutClip).GetField(selected).SetValue(p.Clips[0], value); });
                });
            }
        }
        Test("opacity outside range", delegate { Invalid(delegate(CutProject p) { p.Clips[0].Opacity = 2; }); });
        Test("zero scale", delegate { Invalid(delegate(CutProject p) { p.Clips[0].Scale = 0; }); });
        Test("zero rational denominator", delegate { Invalid(delegate(CutProject p) { p.FpsDen = 0; }); });
        Test("frame overflow", delegate { Invalid(delegate(CutProject p) { p.Clips[0].Start = Int64.MaxValue - 1; }); });
        Test("source end overflow", delegate { Invalid(delegate(CutProject p) { p.Clips[0].In = Int64.MaxValue - 1; }); });
        Test("duration above Int32 stays exact", delegate {
            var p = Project(); p.Clips[0].Start = (long)Int32.MaxValue + 100;
            Need(CutModel.Duration(p) == (long)Int32.MaxValue + 190, "duration narrowed or lost integer precision");
        });
        Test("overflowing move rejected atomically", delegate {
            var p = Linked(); string before = Meaning(p);
            Reject(delegate { CutEdits.Move(p, "v", Int64.MaxValue - 1, "v1"); });
            Need(Meaning(p) == before, "overflowing move corrupted input");
        });
        Test("strict unknown vocabulary", delegate { Reject(delegate { Parse("teleport speed=9", ""); }); });
        Test("strict unknown keys", delegate { Reject(delegate { Parse("track id=\"v\" kind=video order=0 mystery=1", ""); }); });
        Test("strict malformed quoting", delegate { Reject(delegate { Parse("track id=\"unfinished kind=video", ""); }); });
        Test("strict duplicate keys", delegate { Reject(delegate { Parse("track id=\"v\" id=\"w\" kind=video", ""); }); });
        Test("strict unsupported version", delegate {
            Reject(delegate { CutField.Parse(new List<Intention> { new Intention { That = "cut version=999" } }, fixtures); });
        });
        Test("unrecognized result prose retained or reported unsupported", delegate {
            const string prose = "everything is magically perfect";
            var p = Parse("track id=\"v\" kind=video", prose);
            string file = Path.Combine(output, "unknown-result.trio"); CutField.Save(p, file);
            Need(Has(CutModel.Validate(p), "unsupported") || Has(CutModel.CheckPromises(p), "unsupported") || File.ReadAllText(file).Contains(prose),
                "result prose silently dropped: " + Describe(CutModel.Validate(p)) + Describe(CutModel.CheckPromises(p)));
        });
        Test("unknown result survives clone save and repeated reopen honestly", delegate {
            const string prose = "independent-unknown-result-987 must never disappear";
            var p = Parse("track id=\"v\" kind=video", prose);
            for (int i = 0; i < 3; i++) {
                p = CutModel.Clone(p);
                string file = Path.Combine(output, "unknown-roundtrip-" + i + ".trio"); CutField.Save(p, file);
                p = CutField.Load(file);
                bool retained = File.ReadAllText(file).Contains(prose);
                foreach (var c in CutModel.Validate(p)) if (c.State == "unsupported" && ((c.Name ?? "") + (c.Detail ?? "")).Contains(prose)) retained = true;
                foreach (var c in CutModel.CheckPromises(p)) if (c.State == "unsupported" && ((c.Name ?? "") + (c.Detail ?? "")).Contains(prose)) retained = true;
                Need(retained, "specific unknown result disappeared on roundtrip " + i);
            }
        });
        Test("linked split preserves ranges and both members", delegate {
            var p = Linked(); string before = Meaning(p); var q = CutEdits.Split(p, "v", 15);
            Need(Meaning(p) == before && q.Clips.Count == 6, "split mutates input or fails linked member");
            int heads = 0, tails = 0;
            foreach (var c in q.Clips) if (c.Start < 30) {
                Need(!String.IsNullOrEmpty(c.LinkId), "split lost link");
                if (c.Start == 0 && c.In == 0 && c.Length == 15) heads++;
                if (c.Start == 15 && c.In == 15 && c.Length == 15) tails++;
            }
            Need(heads == 2 && tails == 2, "linked split source/timeline intervals");
        });
        Test("linked move preserves audio lane and input", delegate {
            var p = Linked(); string before = Meaning(p); var q = CutEdits.Move(p, "v", 5, "v2");
            Need(Meaning(p) == before, "move mutates input");
            Need(Find(q, "v").Start == 5 && Find(q, "a").Start == 5, "linked move drift");
            Need(Find(q, "v").TrackId == "v2" && Find(q, "a").TrackId == "dialogue", "move changes linked audio kind");
        });
        Test("linked trim preserves source alignment", delegate {
            var p = Linked(); var q = CutEdits.Trim(p, "v", 5, 20);
            Need(Find(q, "v").In == 5 && Find(q, "a").In == 5 && Find(q, "v").Length == 20 && Find(q, "a").Length == 20,
                "trim pair v in/length=" + Find(q, "v").In + "/" + Find(q, "v").Length + " a in/length=" + Find(q, "a").In + "/" + Find(q, "a").Length);
            Need(Find(p, "v").In == 0, "trim mutates input");
        });
        Test("linked trim preserves relative source offset and undo", delegate {
            var p = Linked(); Find(p, "a").In = 10; string before = Meaning(p);
            var h = new CutHistory(p); var q = CutEdits.Trim(p, "v", 5, 20); h.Apply(q);
            Need(Find(q, "a").In == 15 && Find(q, "a").Length == 20, "linked trim must retain original 10-frame source offset");
            Need(Find(q, "v").Start == Find(q, "a").Start, "linked timeline shifted out of sync");
            Need(Meaning(p) == before && h.Undo() && Meaning(h.Current) == before, "linked trim input/undo not atomic");
        });
        Test("linked trim rejects member source underrun atomically", delegate {
            var p = Linked(); Find(p, "v").In = 10; string before = Meaning(p);
            Reject(delegate { CutEdits.Trim(p, "v", 0, 20); });
            Need(Meaning(p) == before, "rejected linked trim mutated input");
        });
        Test("linked ripple remove closes sequential gap", delegate {
            var p = Linked(); var q = CutEdits.Remove(p, "v", true);
            Need(q.Clips.Count == 2, "linked removal left orphan");
            Need(Find(q, "next-v").Start == 0 && Find(q, "next-a").Start == 0, "ripple gap or linked drift");
            Need(p.Clips.Count == 4, "remove mutates input");
            q = CutEdits.Remove(p, "v", false);
            Need(q.Clips.Count == 2 && Find(q, "next-v").Start == 30 && Find(q, "next-a").Start == 30, "non-ripple unexpectedly shifts clips");
        });
        Test("split boundaries rejected without mutation", delegate {
            var p = Linked(); string before = Meaning(p);
            Reject(delegate { CutEdits.Split(p, "v", 0); }); Reject(delegate { CutEdits.Split(p, "v", 30); });
            Need(Meaning(p) == before, "rejected edit corrupted input");
        });
        Test("negative trim rejected", delegate { Reject(delegate { CutEdits.Trim(Linked(), "v", -1, 10); }); });
        Test("negative move rejected", delegate { Reject(delegate { CutEdits.Move(Linked(), "v", -1, "v1"); }); });
        Test("move to nonexistent lane rejected", delegate { Reject(delegate { CutEdits.Move(Linked(), "v", 0, "nonexistent"); }); });
        Test("independently authored field compositions", delegate {
            var one = CutField.Load(Path.Combine(root, "tests/cut/composition-one.trio"));
            Need(Meaning(one) == Meaning(Project()), "handwritten composition one differs from declared model");
            var two = CutField.Load(Path.Combine(root, "tests/cut/composition-two.trio"));
            Need(two.FpsNum == 30000 && two.FpsDen == 1001 && CutModel.Duration(two) == 60, "second composition timing");
            Need(two.Clips.Count == 3 && Find(two, "blue-picture").X == -40 && Find(two, "blue-picture").Opacity == .75, "second composition geometry");
            Need(Find(two, "caption").Text == "A \"quote\" and \\ path\nsecond line", "escaped title meaning");
            Need(Named(CutModel.CheckPromises(two), "deliberately unmet second composition").State == "unmet", "handwritten failed promise");
            string file = Path.Combine(output, "handwritten-roundtrip.trio"); CutField.Save(two, file);
            Need(Meaning(two) == Meaning(CutField.Load(file)), "handwritten second composition lost on roundtrip");
        });
        foreach (string example in new[] { "cut-first", "cut-layers", "cut-broken" }) {
            string selected = example;
            Test("actual example " + selected + " roundtrip and promise", delegate {
                string file = Path.Combine(root, "fields", selected + ".trio");
                Need(File.Exists(file), "example missing: " + file);
                var p = CutField.Load(file); string before = Meaning(p);
                long expected = selected == "cut-first" ? 165 : selected == "cut-layers" ? 120 : 90;
                Need(CutModel.Duration(p) == expected, "example composition duration");
                string promise = selected == "cut-broken" ? "two-seconds" : "duration";
                string state = selected == "cut-broken" ? "unmet" : "satisfied";
                Need(Named(CutModel.CheckPromises(p), promise).State == state, "example named promise state");
                foreach (var asset in p.Assets) Need(File.Exists(asset.Path), "example unresolved asset " + asset.Path);
                string saved = Path.Combine(output, selected + "-roundtrip.trio"); CutField.Save(p, saved);
                string cwd = Directory.GetCurrentDirectory(); CutProject reopened;
                try { Directory.SetCurrentDirectory(Path.GetTempPath()); reopened = CutField.Load(saved); }
                finally { Directory.SetCurrentDirectory(cwd); }
                Need(Meaning(reopened) == before, "example lost composition meaning");
                Need(Named(CutModel.CheckPromises(reopened), promise).State == state, "example lost named failure/success");
                if (selected == "cut-layers") Need(reopened.Tracks.Count >= 5 && reopened.Clips.Count >= 5, "layers example no longer multitrack");
                var edited = CutEdits.Move(reopened, reopened.Clips[0].Id, reopened.Clips[0].Start + 1, reopened.Clips[0].TrackId);
                CutField.Save(edited, saved); Need(Meaning(CutField.Load(saved)) == Meaning(edited), "example edit-save-reopen");
            });
        }
        var hostField = FieldParser.Parse(Path.Combine(root, "fields/cut-first.trio"));
        var cutSpecies = SpeciesHost.Read(hostField);
        if (cutSpecies == null) { pending++; Console.WriteLine("PENDING integrated SpeciesHost does not yet recognize cut-first"); }
        else Test("integrated host registers cut field", delegate { Need(cutSpecies.Name == "cut", "cut field routed to wrong species"); });
        Test("two different field compositions round-trip and edit under foreign cwd", delegate {
            var a = Project(); a.Name = "quoted composition";
            string spaced = Path.Combine(output, "media with spaces"); Directory.CreateDirectory(spaced);
            File.Copy(Path.Combine(fixtures, "a.mp4"), Path.Combine(spaced, "a quoted name.mp4"), true);
            a.Assets[0].Path = Path.Combine(spaced, "a quoted name.mp4");
            var b = CutModel.Clone(a); b.Name = "second composition"; b.FpsNum = 30000; b.FpsDen = 1001;
            b.Clips[0].In = 7; b.Clips[0].Length = 70; b.Clips[0].Gain = .37;
            b.Clips[1].X = -20; b.Clips[1].Y = 15; b.Clips[1].Scale = .4; b.Clips[1].Opacity = .7;
            b.Clips[1].FadeIn = 7; b.Clips[1].FadeOut = 8; b.Tracks[3].Muted = true;
            b.Tracks.Add(new CutTrack { Id = "titles", Kind = "title", Order = 5 });
            var title = Clip("caption", "titles", "", 4, 0, 20); title.Text = "A \"quote\" \\ path\nsecond line"; b.Clips.Add(title);
            b.Promises[0].Name = "intentionally wrong"; b.Promises[0].Expected = 1;
            Need(Meaning(a) != Meaning(b), "fixtures not distinct");
            foreach (var p in new CutProject[] { a, b }) {
                string file = Path.Combine(output, p == a ? "composition-one.trio" : "composition-two.trio");
                CutField.Save(p, file);
                Need(!File.ReadAllText(file).Contains(fixtures.Replace("\\", "/")), "absolute fixture paths not relativized");
                string cwd = Directory.GetCurrentDirectory(); CutProject loaded;
                try { Directory.SetCurrentDirectory(Path.GetTempPath()); loaded = CutField.Load(file); }
                finally { Directory.SetCurrentDirectory(cwd); }
                Need(Meaning(loaded) == Meaning(p), "save/reopen changed composition meaning");
                var edited = CutEdits.Move(loaded, "overlay", 42, "v2"); CutField.Save(edited, file);
                Need(Meaning(CutField.Load(file)) == Meaning(edited), "edit-save-reopen lost meaning");
            }
        });
        Test("missing media is not silently valid", delegate {
            var p = Project(); p.Assets[0].Path = Path.Combine(output, "does-not-exist.mp4");
            var checks = CutModel.Validate(p);
            Need(Has(checks, "unmet") || Has(checks, "pending"), "missing path not surfaced");
        });
        Test("recovery field preserves composition", delegate {
            var p = Project(); p.Clips[0].X = 123;
            string file = Path.Combine(output, "recovery.trio"); CutField.Save(p, file);
            Need(Meaning(p) == Meaning(CutField.Load(file)), "recovery round-trip lost work");
        });
    }

#if CUT_MEDIA
    static void MediaTests(bool export)
    {
        using (var media = new CutMedia()) {
            foreach (string example in new[] { "cut-first", "cut-layers", "cut-broken" }) {
                string selected = example;
                Test("actual example source bounds " + selected, delegate {
                    var p = CutField.Load(Path.Combine(root, "fields", selected + ".trio"));
                    foreach (var c in p.Clips) {
                        if (String.IsNullOrEmpty(c.AssetId)) continue;
                        CutAsset asset = null; foreach (var a in p.Assets) if (a.Id == c.AssetId) asset = a;
                        Need(asset != null, "missing example asset");
                        var probe = media.Probe(asset.Path);
                        double sourceEnd = ((double)c.In + c.Length) * p.FpsDen / p.FpsNum;
                        Need(sourceEnd <= probe.DurationSeconds + (double)p.FpsDen / p.FpsNum,
                            "clip " + c.Id + " needs " + sourceEnd.ToString(CultureInfo.InvariantCulture) + "s but " + asset.Id + " provides " + probe.DurationSeconds.ToString(CultureInfo.InvariantCulture) + "s");
                    }
                });
            }
            Test("probe decodes known fixture metadata", delegate {
                var p = media.Probe(Path.Combine(fixtures, "a.mp4"));
                Need(p.Width == 320 && p.Height == 180 && p.HasVideo && p.HasAudio, "probe streams");
                Need(p.FpsNum * 1L == 30L * p.FpsDen && Math.Abs(p.DurationSeconds - 4) < .05, "probe rational/duration");
            });
            Test("missing probe returns actionable error", delegate {
                bool caught = false; try { media.Probe(Path.Combine(output, "absent.mp4")); }
                catch (Exception e) { caught = e.Message.IndexOf("absent", StringComparison.OrdinalIgnoreCase) >= 0; }
                Need(caught, "missing path not identified");
            });
            Test("preview exact frame seek and scaled overlap", delegate {
                var p = Project();
                using (var before = media.RenderFrame(p, 29, CancellationToken.None))
                using (var flash = media.RenderFrame(p, 30, CancellationToken.None))
                using (var after = media.RenderFrame(p, 31, CancellationToken.None))
                using (var overlap = media.RenderFrame(p, 60, CancellationToken.None)) {
                    Need(flash.Width == 1920 && flash.Height == 1080, "preview output dimensions");
                    Color x = before.GetPixel(240, 216), y = flash.GetPixel(240, 216), z = after.GetPixel(240, 216);
                    Need(x.R > 180 && x.B < 65 && y.R > 200 && y.G > 200 && y.B > 200 && z.R > 180 && z.B < 65, "frame29/30/31 seek");
                    Color c = overlap.GetPixel(960, 540), edge = overlap.GetPixel(120, 600);
                    Need(c.R > 75 && c.R < 180 && c.B > 75 && c.B < 180 && c.G < 65, "overlap wrong order or opacity");
                    Need(edge.R > 180 && edge.B < 65, "scale/position outside overlay");
                }
                p.Clips.Reverse();
                using (var ordered = media.RenderFrame(p, 60, CancellationToken.None)) {
                    Color c = ordered.GetPixel(960, 540);
                    Need(c.R > 75 && c.R < 180 && c.B > 75 && c.B < 180, "track order incorrectly depends on clip list order");
                }
            });
            Test("pre-cancelled operations cancel and do not publish output", delegate {
                using (var cancel = new CancellationTokenSource()) {
                    cancel.Cancel(); string file = Path.Combine(output, "pre-cancel.mp4");
                    bool caught = false; try { media.Export(Project(), file, null, cancel.Token); }
                    catch (OperationCanceledException) { caught = true; }
                    Need(caught && !File.Exists(file), "pre-cancelled export published output or returned success");
                    caught = false; try { using (var b = media.RenderFrame(Project(), 30, cancel.Token)) {} }
                    catch (OperationCanceledException) { caught = true; } Need(caught, "frame cancellation ignored");
                    caught = false; try { media.Waveform(Path.Combine(fixtures, "dialogue.wav"), 64, cancel.Token); }
                    catch (OperationCanceledException) { caught = true; } Need(caught, "waveform cancellation ignored");
                    string wav = Path.Combine(output, "pre-cancel.wav"); caught = false;
                    try { media.RenderAudio(Project(), wav, cancel.Token); }
                    catch (OperationCanceledException) { caught = true; }
                    Need(caught && !File.Exists(wav), "audio cancellation ignored or published output");
                }
            });
            Test("waveform finite bins with energy", delegate {
                var values = media.Waveform(Path.Combine(fixtures, "dialogue.wav"), 120, CancellationToken.None);
                Need(values.Length == 120, "wrong bin count"); bool energy = false;
                foreach (float v in values) { Need(!Single.IsNaN(v) && !Single.IsInfinity(v), "nonfinite waveform"); if (Math.Abs(v) > .05) energy = true; }
                Need(energy, "silent waveform for audible source");
            });
            if (!export) { pending++; Console.WriteLine("PENDING actual export and in-flight cancellation (--export)"); return; }
            foreach (string mode in new string[] { "composite", "trim", "rational", "fade" }) {
                string selected = mode;
                Test("export " + selected + " (independent decoder gate follows)", delegate {
                    var p = Project();
                    if (selected == "rational") { p.FpsNum = 30000; p.FpsDen = 1001; }
                    if (selected == "fade") {
                        p.Clips[1].Opacity = 1; p.Clips[1].FadeIn = 15; p.Clips[1].FadeOut = 15;
                        p.Clips[2].FadeIn = p.Clips[2].FadeOut = 30;
                        p.Clips[3].FadeIn = p.Clips[3].FadeOut = 30;
                    }
                    if (selected == "trim") {
                        p.Clips.RemoveAt(1); foreach (var c in p.Clips) { c.In = 15; c.Length = 60; }
                        p.Promises[0].Expected = 60;
                    }
                    string field = Path.Combine(output, selected + "-export.trio"); CutField.Save(p, field);
                    p = CutField.Load(field);
                    string path = Path.Combine(output, selected + ".mp4");
                    string before = Meaning(p); var progress = new List<double>();
                    media.Export(p, path, delegate(double value) { progress.Add(value); }, CancellationToken.None);
                    Need(Meaning(p) == before, "export mutated model");
                    foreach (double value in progress) Need(!Double.IsNaN(value) && !Double.IsInfinity(value), "invalid progress");
                    // No success assertion based on existence/duration; Python owns decoded gate.
                });
            }
            Test("in-flight export cancellation removes partial and preserves sources", delegate {
                var p = Project(); p.Clips[0].Length = 90;
                string file = Path.Combine(output, "cancelled.mp4");
                byte[] original = File.ReadAllBytes(p.Assets[0].Path);
                using (var cancel = new CancellationTokenSource()) {
                    bool caught = false; var watch = Stopwatch.StartNew(); cancel.CancelAfter(80);
                    try { media.Export(p, file, null, cancel.Token); }
                    catch (OperationCanceledException) { caught = true; }
                    Need(caught, "export finished/returned success before cancellation; in-flight cancellation NOT proved");
                    Need(watch.Elapsed.TotalSeconds < 15, "cancellation exceeded15s");
                    Need(!File.Exists(file), "partial output left after cancellation");
                    byte[] after = File.ReadAllBytes(p.Assets[0].Path);
                    Need(Convert.ToBase64String(original) == Convert.ToBase64String(after), "source changed");
                }
            });
            Test("late cancellation after positive encoder progress and subsequent export", delegate {
                var p = Project(); string file = Path.Combine(output, "late-cancel.mp4");
                bool progressed = false, caught = false; double observed = 0;
                using (var cancel = new CancellationTokenSource()) {
                    cancel.CancelAfter(30000); // deadlock guard, never counts as progress-based proof
                    var watch = Stopwatch.StartNew();
                    try { media.Export(p, file, delegate(double value) {
                        if (value > 0 && value < .95) { observed = value; progressed = true; cancel.Cancel(); }
                    }, cancel.Token); } catch (OperationCanceledException) { caught = true; }
                    Need(progressed && caught, "positive-progress cancellation was not observed");
                    Need(!File.Exists(file), "late cancellation published partial output");
                    Need(watch.Elapsed.TotalSeconds < 30, "late cancellation exceeded guard");
                    Console.WriteLine("EVIDENCE late cancellation progress=" + observed.ToString("R", CultureInfo.InvariantCulture));
                }
                var shortProject = Project(); shortProject.Clips.Clear();
                shortProject.Clips.Add(Clip("retry", "v1", "a", 0, 0, 1)); shortProject.Promises.Clear();
                media.Export(shortProject, Path.Combine(output, "after-cancel.mp4"), null, CancellationToken.None);
                using (var b = media.RenderFrame(shortProject, 0, CancellationToken.None)) Need(b.Width == 1920, "media unusable after cancellation");
            });
            Test("unsupported output settings rejected", delegate {
                var p = Project(); p.Width = 1280;
                Reject(delegate { media.Export(p, Path.Combine(output, "invalid-size.mp4"), null, CancellationToken.None); });
            });
        }
    }
#endif
    public static int Main(string[] args)
    {
        root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
        output = Path.GetFullPath(args.Length > 1 ? args[1] : Path.Combine(root, "tests/cut/output/direct-run"));
        fixtures = Path.Combine(root, "tests/cut/fixtures"); Directory.CreateDirectory(output);
        foreach (string name in new string[] { "a.mp4", "b.mp4", "dialogue.wav", "music.wav" })
            if (!File.Exists(Path.Combine(fixtures, name))) { Console.WriteLine("PENDING fixture " + name + "; run generate_fixtures.py"); return 2; }
        ModelTests();
#if CUT_MEDIA
        MediaTests(Array.IndexOf(args, "--export") >= 0);
#else
        pending++; Console.WriteLine("PENDING media checks (compile with /define:CUT_MEDIA after CutMedia.cs is available)");
#endif
        Console.WriteLine("RESULT pass=" + passed + " fail=" + failed + " pending=" + pending);
        return failed > 0 ? 1 : pending > 0 ? 2 : 0;
    }
}
