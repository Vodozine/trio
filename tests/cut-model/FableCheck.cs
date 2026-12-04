// FableCheck — private harness for the cut model/language owner.
// Compiles with the baseline substrate plus CutModel.cs/CutField.cs and
// exercises the blueprint contracts. Never shipped; lives only under
// .vodo/team/fable/.

using System;
using System.Collections.Generic;
using System.IO;

namespace Trio
{
    static class FableCheck
    {
        static int passes = 0, fails = 0;
        static string root;
        static string outDir;

        static string FindRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 8 && dir != null && dir.Length > 3; i++)
            {
                if (File.Exists(Path.Combine(dir, "fields\\cut-first.trio"))) return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd('\\'));
            }
            throw new InvalidOperationException("cannot find the trio root — pass it as the first argument");
        }

        static void Check(bool ok, string name)
        {
            if (ok) { passes++; Console.WriteLine("PASS  " + name); }
            else { fails++; Console.WriteLine("FAIL  " + name); }
        }

        static void ThrowsFormat(Action a, string name)
        {
            try { a(); Check(false, name + " — expected FormatException, none thrown"); }
            catch (FormatException ex) { Check(true, name + "  [" + ex.Message + "]"); }
            catch (Exception ex) { Check(false, name + " — wrong exception " + ex.GetType().Name); }
        }

        static void ThrowsArg(Action a, string name)
        {
            try { a(); Check(false, name + " — expected ArgumentException, none thrown"); }
            catch (ArgumentException ex) { Check(true, name + "  [" + ex.Message + "]"); }
            catch (Exception ex) { Check(false, name + " — wrong exception " + ex.GetType().Name); }
        }

        static List<Intention> Field(params string[] thats)
        {
            var list = new List<Intention>();
            foreach (var t in thats)
            {
                var it = new Intention();
                it.That = t;
                list.Add(it);
            }
            return list;
        }

        static string DiffWheres(string place, List<CutBinding> a, List<CutBinding> b)
        {
            if (a.Count != b.Count) return place + " where count";
            for (int i = 0; i < a.Count; i++)
                if (a[i].Name != b[i].Name || a[i].Kind != b[i].Kind
                    || a[i].TargetId != b[i].TargetId || a[i].Parent != b[i].Parent)
                    return place + " where \"" + a[i].Name + "\"";
            return null;
        }

        static string Diff(CutProject a, CutProject b)
        {
            if (a.Name != b.Name) return "Name " + a.Name + " vs " + b.Name;
            if (a.Note != b.Note) return "workspace note";
            string w = DiffWheres("global", a.GlobalWheres, b.GlobalWheres);
            if (w == null) w = DiffWheres("workspace", a.Wheres, b.Wheres);
            if (w != null) return w;
            if (a.Where != b.Where) return "workspace there-reference";
            if (a.Width != b.Width || a.Height != b.Height) return "size";
            if (a.FpsNum != b.FpsNum || a.FpsDen != b.FpsDen) return "fps";
            if (a.AudioRate != b.AudioRate) return "audio-rate";
            if (a.Assets.Count != b.Assets.Count) return "asset count";
            for (int i = 0; i < a.Assets.Count; i++)
            {
                CutAsset x = a.Assets[i], y = b.Assets[i];
                if (x.Id != y.Id || !string.Equals(x.Path, y.Path, StringComparison.OrdinalIgnoreCase)
                    || x.Kind != y.Kind || x.DurationFrames != y.DurationFrames || x.HasAudio != y.HasAudio
                    || x.Note != y.Note || x.Where != y.Where
                    || DiffWheres("asset", x.Wheres, y.Wheres) != null)
                    return "asset " + x.Id + " (" + x.Path + " vs " + y.Path + ")";
            }
            if (a.Tracks.Count != b.Tracks.Count) return "track count";
            for (int i = 0; i < a.Tracks.Count; i++)
            {
                CutTrack x = a.Tracks[i], y = b.Tracks[i];
                if (x.Id != y.Id || x.Kind != y.Kind || x.Order != y.Order || x.Muted != y.Muted
                    || x.Note != y.Note || x.Where != y.Where
                    || DiffWheres("track", x.Wheres, y.Wheres) != null)
                    return "track " + x.Id;
            }
            if (a.Clips.Count != b.Clips.Count) return "clip count";
            for (int i = 0; i < a.Clips.Count; i++)
            {
                CutClip x = a.Clips[i], y = b.Clips[i];
                if (x.Id != y.Id || x.TrackId != y.TrackId || x.AssetId != y.AssetId
                    || x.LinkId != y.LinkId || x.Text != y.Text
                    || x.Start != y.Start || x.In != y.In || x.Length != y.Length
                    || x.FadeIn != y.FadeIn || x.FadeOut != y.FadeOut
                    || x.Gain != y.Gain || x.Opacity != y.Opacity
                    || x.X != y.X || x.Y != y.Y || x.Scale != y.Scale || x.Note != y.Note
                    || x.Where != y.Where || DiffWheres("clip", x.Wheres, y.Wheres) != null)
                    return "clip " + x.Id;
            }
            if (a.Promises.Count != b.Promises.Count) return "promise count";
            for (int i = 0; i < a.Promises.Count; i++)
            {
                CutPromise x = a.Promises[i], y = b.Promises[i];
                if (x.Name != y.Name || x.Metric != y.Metric
                    || x.Expected != y.Expected || x.Tolerance != y.Tolerance || x.Note != y.Note
                    || x.Where != y.Where || DiffWheres("promise", x.Wheres, y.Wheres) != null)
                    return "promise " + x.Name;
            }
            return null;
        }

        static CutCheck Named(List<CutCheck> checks, string name)
        {
            foreach (var c in checks) if (c.Name == name) return c;
            return null;
        }

        static bool Has(List<CutCheck> checks, string state)
        {
            foreach (var c in checks) if (c.State == state) return true;
            return false;
        }

        // Clean apart from media files not yet present and retained result
        // prose (reported unsupported by design, never verified).
        static bool OnlyMissingMedia(List<CutCheck> checks)
        {
            foreach (var c in checks)
                if (c.State != "satisfied"
                    && !c.Name.StartsWith("asset-path:", StringComparison.Ordinal)
                    && !(c.State == "unsupported" && c.Name.StartsWith("result:", StringComparison.Ordinal)))
                    return false;
            return true;
        }

        static void Main(string[] args)
        {
            root = args.Length > 0 ? args[0] : FindRoot();
            Console.WriteLine("root: " + root);
            outDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "work");
            Directory.CreateDirectory(outDir);

            // ---- 1. load the two example compositions, same vocabulary ----
            var first = CutField.Load(Path.Combine(root, "fields\\cut-first.trio"));
            Check(first.Name == "cut — first cut", "first: field name");
            Check(first.Width == 1920 && first.Height == 1080 && first.FpsNum == 30
                && first.FpsDen == 1 && first.AudioRate == 48000, "first: settings");
            Check(first.Assets.Count == 3 && first.Tracks.Count == 2 && first.Clips.Count == 3
                && first.Promises.Count == 1, "first: counts 3/2/3/1");
            Check(first.Assets[0].Path.Equals(Path.Combine(root, "tests\\cut\\fixtures\\a.mp4"),
                StringComparison.OrdinalIgnoreCase), "first: path resolved against field directory");
            Check(CutModel.Duration(first) == 165, "first: duration 165 frames");
            var pc = CutModel.CheckPromises(first);
            Check(Named(pc, "duration") != null && Named(pc, "duration").State == "satisfied",
                "first: promise \"duration\" satisfied");
            Check(OnlyMissingMedia(CutModel.Validate(first)),
                "first: validates clean apart from fixtures not yet generated");
            var c2 = CutModel.FindClip(first, "c2");
            Check(c2 != null && c2.Start == 75 && c2.FadeIn == 15 && c2.Gain == 1 && c2.Opacity == 1,
                "first: defaults filled for omitted clip keys");

            var layers = CutField.Load(Path.Combine(root, "fields\\cut-layers.trio"));
            Check(layers.Assets.Count == 4 && layers.Tracks.Count == 5 && layers.Clips.Count == 5,
                "layers: counts 4/5/5 — meaningfully different, same vocabulary");
            Check(CutModel.Duration(layers) == 120, "layers: duration 120");
            var caption = CutModel.FindClip(layers, "caption");
            Check(caption != null && caption.AssetId == "" && caption.Text == "cut — a field of frames",
                "layers: title clip carries text, no asset");
            var win = CutModel.FindClip(layers, "window");
            Check(win != null && win.Opacity == 0.85 && win.Scale == 0.4 && win.X == 480 && win.Y == -240,
                "layers: transform keys parsed");
            Check(CutModel.FindClip(layers, "base").LinkId == "pair"
                && CutModel.FindClip(layers, "voice").LinkId == "pair", "layers: linked pair declared");
            var lpc = CutModel.CheckPromises(layers);
            Check(Named(lpc, "duration") != null && Named(lpc, "duration").State == "satisfied",
                "layers: promise satisfied");
            Check(OnlyMissingMedia(CutModel.Validate(layers)),
                "layers: validates clean apart from fixtures not yet generated");

            // ---- 2. the deliberately failing promise names itself ----
            var broken = CutField.Load(Path.Combine(root, "fields\\cut-broken.trio"));
            var bc = CutModel.CheckPromises(broken);
            Check(Named(bc, "two-seconds") != null && Named(bc, "two-seconds").State == "unmet",
                "broken: unmet promise named \"two-seconds\"");
            Check(Named(bc, "two-seconds") != null && Named(bc, "two-seconds").Detail.Contains("90"),
                "broken: detail states the actual 90 frames");

            // ---- 3. save / reopen round trips, different directory depth ----
            foreach (var pair in new[] {
                new KeyValuePair<string, CutProject>("first-copy.trio", first),
                new KeyValuePair<string, CutProject>("layers-copy.trio", layers),
                new KeyValuePair<string, CutProject>("broken-copy.trio", broken) })
            {
                string dest = Path.Combine(outDir, pair.Key);
                CutField.Save(pair.Value, dest);
                var back = CutField.Load(dest);
                string diff = Diff(pair.Value, back);
                Check(diff == null, "round trip " + pair.Key + (diff == null ? "" : " — differs at " + diff));
            }
            // saving over an existing file (the atomic replace branch)
            CutField.Save(first, Path.Combine(outDir, "first-copy.trio"));
            var again = CutField.Load(Path.Combine(outDir, "first-copy.trio"));
            Check(Diff(first, again) == null, "save over existing file, still equal");

            // ---- 4. awkward strings: quotes, escapes, spaces in paths ----
            string spacedDir = Path.Combine(outDir, "media with spaces");
            Directory.CreateDirectory(spacedDir);
            string spacedFile = Path.Combine(spacedDir, "clip one.mp4");
            File.WriteAllText(spacedFile, "stub");
            var tricky = new CutProject();
            tricky.Name = "cut — tricky";
            var ta = new CutAsset(); ta.Id = "sp"; ta.Path = spacedFile; ta.Kind = "video";
            ta.DurationFrames = 300; ta.HasAudio = true;
            tricky.Assets.Add(ta);
            var tt = new CutTrack(); tt.Id = "v1"; tt.Kind = "video"; tricky.Tracks.Add(tt);
            var tl = new CutTrack(); tl.Id = "t1"; tl.Kind = "title"; tl.Order = 1; tricky.Tracks.Add(tl);
            var tc = new CutClip(); tc.Id = "c1"; tc.TrackId = "v1"; tc.AssetId = "sp"; tc.Length = 60;
            tricky.Clips.Add(tc);
            var tx = new CutClip(); tx.Id = "cap"; tx.TrackId = "t1"; tx.Length = 30;
            tx.Text = "she said \"cut\"\\take\ttwo\nline"; tricky.Clips.Add(tx);
            string trickyPath = Path.Combine(outDir, "tricky.trio");
            CutField.Save(tricky, trickyPath);
            var trickyBack = CutField.Load(trickyPath);
            Check(CutModel.FindClip(trickyBack, "cap").Text == tx.Text
                && trickyBack.Assets[0].Path.Equals(spacedFile, StringComparison.OrdinalIgnoreCase)
                && trickyBack.Assets[0].DurationFrames == 300 && trickyBack.Assets[0].HasAudio,
                "tricky: quotes, backslash, tab, newline, spaced path survive save/reopen");
            // a loaded field is a save/load fixed point, retained prose included
            string trickyPath2 = Path.Combine(outDir, "tricky2.trio");
            CutField.Save(trickyBack, trickyPath2);
            string tdiff = Diff(trickyBack, CutField.Load(trickyPath2));
            Check(tdiff == null, "tricky: loaded field is a save/load fixed point"
                + (tdiff == null ? "" : " — differs at " + tdiff));
            Check(OnlyMissingMedia(CutModel.Validate(trickyBack)),
                "tricky: validates clean (prose reported, media stub present)");

            RunStrictness();
            RunValidation();
            RunEdits(first, layers);
            RunHistory(first);
            RunRational();
            RunFixRound1(first, outDir);
            RunRound2();

            Console.WriteLine();
            Console.WriteLine(passes + " passed, " + fails + " failed");
            Environment.Exit(fails == 0 ? 0 : 1);
        }

        static void RunStrictness()
        {
            ThrowsFormat(delegate { CutField.Parse(Field("montage id=\"x\""), null); },
                "strict: unknown clause word rejected");
            ThrowsFormat(delegate { CutField.Parse(Field("cut version=1 colour=red"), null); },
                "strict: unknown key rejected");
            ThrowsFormat(delegate { CutField.Parse(Field("cut version=2"), null); },
                "strict: unsupported version rejected");
            ThrowsFormat(delegate { CutField.Parse(Field("cut version=1", "cut version=1"), null); },
                "strict: second cut clause rejected");
            ThrowsFormat(delegate { CutField.Parse(Field("asset id=\"a\" path=\"x.mp4\" kind=video"), null); },
                "strict: field without cut clause rejected");
            ThrowsFormat(delegate { CutField.Parse(Field("cut version=1", "asset id=\"a\" kind=video"), null); },
                "strict: asset missing path rejected");
            ThrowsFormat(delegate {
                CutField.Parse(Field("cut version=1", "clip id=\"c\" track=\"v\""), null); },
                "strict: clip without length rejected");
            ThrowsFormat(delegate {
                CutField.Parse(Field("cut version=1", "asset id=\"a\" path=\"x", "track id=\"v\" kind=video"), null); },
                "strict: unterminated quote rejected");
            ThrowsFormat(delegate {
                CutField.Parse(Field("cut version=1", "clip id=\"c\" track=\"v\" length=abc"), null); },
                "strict: bad number rejected");
            ThrowsFormat(delegate {
                CutField.Parse(Field("cut version=1 width=1920 width=1920"), null); },
                "strict: duplicate key rejected");
            ThrowsFormat(delegate {
                CutField.Parse(Field("cut fps=0/1"), null); },
                "strict: fps 0/1 rejected");
            ThrowsFormat(delegate {
                CutField.Parse(Field("cut version=1",
                    "promise name=\"p\" metric=duration-frames expected=1",
                    "promise name=\"p\" metric=duration-frames expected=2"), null); },
                "strict: duplicate promise name rejected");
            ThrowsFormat(delegate {
                CutField.Parse(Field("cut version=1", "track id=\"v\" kind=video muted=maybe"), null); },
                "strict: bad boolean rejected");

            // promise accepted both as its own clause and as a result line
            var f = Field("cut version=1", "promise name=\"len\" metric=duration-frames expected=0 tolerance=0");
            var p = CutField.Parse(f, null);
            Check(p.Promises.Count == 1 && p.Promises[0].Name == "len",
                "promise clause form accepted");
            var f2 = Field("cut version=1");
            f2[0].Result = "promise name=\"len2\" metric=duration-frames expected=0 tolerance=0";
            var p2 = CutField.Parse(f2, null);
            Check(p2.Promises.Count == 1 && p2.Promises[0].Name == "len2",
                "promise as workspace result line accepted (blueprint form)");
            Check(f2[0].Held, "parsed clauses marked held");
        }

        static void RunValidation()
        {
            var p = new CutProject();
            var t = new CutTrack(); t.Id = "v1"; t.Kind = "video"; p.Tracks.Add(t);
            var ta = new CutTrack(); ta.Id = "a1"; ta.Kind = "audio"; p.Tracks.Add(ta);
            var a = new CutAsset(); a.Id = "x"; a.Path = "nowhere\\missing.mp4"; a.Kind = "video";
            a.DurationFrames = 100; p.Assets.Add(a);

            var bad = new CutClip(); bad.Id = "c1"; bad.TrackId = "v1"; bad.AssetId = "x";
            bad.Start = -5; bad.Length = 50; bad.In = 80; bad.FadeIn = 30; bad.FadeOut = 30;
            bad.Opacity = 2; bad.Scale = 0; p.Clips.Add(bad);
            var wrongLane = new CutClip(); wrongLane.Id = "c2"; wrongLane.TrackId = "a1";
            wrongLane.AssetId = "x"; wrongLane.Length = 10; p.Clips.Add(wrongLane);
            var pr = new CutPromise(); pr.Name = "odd"; pr.Metric = "sparkle"; p.Promises.Add(pr);

            var checks = CutModel.Validate(p);
            int unmetC1 = 0;
            foreach (var c in checks) if (c.Name == "clip:c1" && c.State == "unmet") unmetC1++;
            Check(unmetC1 >= 5, "validate: negative start, fades, opacity, scale, source overrun all named ("
                + unmetC1 + " findings)");
            Check(Named(checks, "asset-path:x") != null
                && Named(checks, "asset-path:x").State == "unmet", "validate: missing media named");
            bool laneCaught = false;
            foreach (var c in checks)
                if (c.Name == "clip:c2" && c.State == "unmet"
                    && c.Detail.Contains("no audio stream")) laneCaught = true;
            Check(laneCaught, "validate: probed video asset without audio refused on audio lane");
            Check(Named(checks, "promise:odd") != null && Named(checks, "promise:odd").State == "unsupported",
                "validate: unknown promise metric reported unsupported");

            var dup = new CutProject();
            var d1 = new CutTrack(); d1.Id = "v"; d1.Kind = "video"; dup.Tracks.Add(d1);
            var d2 = new CutTrack(); d2.Id = "v"; d2.Kind = "video"; dup.Tracks.Add(d2);
            bool dupCaught = false;
            foreach (var c in CutModel.Validate(dup))
                if (c.State == "unmet" && c.Detail.Contains("duplicate track id")) dupCaught = true;
            Check(dupCaught, "validate: duplicate ids named");

            var wrongSize = new CutProject(); wrongSize.Width = 1280; wrongSize.Height = 720;
            var ws = CutModel.Validate(wrongSize);
            Check(Named(ws, "settings-size") != null && Named(ws, "settings-size").State == "unmet",
                "validate: unsupported output size rejected explicitly");

            // unknown-metric promise flows through CheckPromises as unsupported,
            // output-* stays pending until a render exists
            var pending = new CutProject();
            var pr2 = new CutPromise(); pr2.Name = "look"; pr2.Metric = "output-frames";
            pr2.Expected = 165; pending.Promises.Add(pr2);
            var pcs = CutModel.CheckPromises(pending);
            Check(pcs.Count == 1 && pcs[0].State == "pending", "promises: output-* pending until rendered");
        }

        static void RunEdits(CutProject first, CutProject layers)
        {
            // split, unlinked, fades stay at the outer edges
            var split = CutEdits.Split(first, "c1", 40);
            Check(first.Clips.Count == 3 && CutModel.FindClip(first, "c1").Length == 90,
                "split: source project untouched");
            var left = CutModel.FindClip(split, "c1");
            var right = CutModel.FindClip(split, "c1.2");
            Check(left != null && right != null && left.Length == 40 && right.Length == 50
                && right.Start == 40 && right.In == 40, "split: [0,90) becomes [0,40)+[40,90), source in follows");
            Check(left.FadeOut == 0 && right.FadeOut == 15 && right.FadeIn == 0,
                "split: a cut is clean, outer fades kept");
            Check(split.Clips.IndexOf(right) == split.Clips.IndexOf(left) + 1,
                "split: right half sits beside its left");

            // linked split cuts the companion too, right halves re-linked together
            var lsplit = CutEdits.Split(layers, "base", 60);
            Check(CutModel.FindClip(lsplit, "base.2") != null && CutModel.FindClip(lsplit, "voice.2") != null,
                "split: linked companion cut at the same frame");
            Check(CutModel.FindClip(lsplit, "base.2").LinkId == CutModel.FindClip(lsplit, "voice.2").LinkId
                && CutModel.FindClip(lsplit, "base.2").LinkId != "pair"
                && CutModel.FindClip(lsplit, "base.2").LinkId.Length > 0,
                "split: right halves share a fresh link");
            ThrowsArg(delegate { CutEdits.Split(first, "c1", 0); }, "split: frame on the edge rejected");
            ThrowsArg(delegate { CutEdits.Split(first, "ghost", 10); }, "split: unknown clip rejected");

            // trim
            var trimmed = CutEdits.Trim(first, "c1", 10, 40);
            var tcl = CutModel.FindClip(trimmed, "c1");
            Check(tcl.In == 10 && tcl.Length == 40 && tcl.FadeOut == 15, "trim: source range moves, start stays");
            var clamp = CutEdits.Trim(first, "c1", 0, 10);
            Check(CutModel.FindClip(clamp, "c1").FadeOut == 10, "trim: fades clamp to the shorter clip");
            ThrowsArg(delegate { CutEdits.Trim(first, "c1", -1, 10); }, "trim: negative source in rejected");
            ThrowsArg(delegate { CutEdits.Trim(first, "c1", 0, 0); }, "trim: zero length rejected");

            // move slides linked companions, lane change touches only the named clip
            var moved = CutEdits.Move(layers, "base", 30, "");
            Check(CutModel.FindClip(moved, "base").Start == 30
                && CutModel.FindClip(moved, "voice").Start == 30
                && CutModel.FindClip(moved, "voice").TrackId == "a1",
                "move: linked pair slides together, lanes stay");
            var laneMove = CutEdits.Move(layers, "window", 30, "v1");
            Check(CutModel.FindClip(laneMove, "window").TrackId == "v1", "move: lane change held");
            ThrowsArg(delegate { CutEdits.Move(layers, "voice", 0, "v1"); },
                "move: audio clip refused a picture lane");
            ThrowsArg(delegate { CutEdits.Move(layers, "base", -1, ""); }, "move: negative start rejected");

            // remove, with and without ripple
            var plain = CutEdits.Remove(first, "c1", false);
            Check(CutModel.FindClip(plain, "c1") == null && CutModel.FindClip(plain, "c2").Start == 75,
                "remove: without ripple the gap stays");
            var rippled = CutEdits.Remove(first, "c1", true);
            Check(CutModel.FindClip(rippled, "c2").Start == 0,
                "remove: ripple closes the lane, c2 slides to 0");
            Check(CutModel.FindClip(rippled, "c3").Start == 0 && CutModel.FindClip(rippled, "c3").Length == 120,
                "remove: ripple leaves other lanes alone");
            var group = CutEdits.Remove(layers, "base", false);
            Check(CutModel.FindClip(group, "voice") == null,
                "remove: the linked group leaves together");
        }

        static void RunHistory(CutProject first)
        {
            var h = new CutHistory(first);
            var v1 = CutEdits.Split(h.Current, "c1", 40);
            h.Apply(v1);
            var v2 = CutEdits.Remove(h.Current, "c1.2", true);
            h.Apply(v2);
            Check(h.Current.Clips.Count == v2.Clips.Count, "history: current is the last applied");
            Check(h.Undo() && Diff(h.Current, v1) == null, "history: undo returns the prior snapshot");
            Check(h.Undo() && Diff(h.Current, first) == null, "history: undo again returns the first");
            Check(!h.Undo(), "history: undo past the beginning says no");
            Check(h.Redo() && Diff(h.Current, v1) == null, "history: redo walks forward");
            v1.Clips[0].Start = 999;
            Check(CutModel.FindClip(h.Current, "c1").Start != 999,
                "history: snapshots are not aliased to caller's objects");
            h.Apply(CutEdits.Trim(h.Current, "c1", 0, 20));
            Check(!h.Redo(), "history: a new edit clears the redo branch");
        }

        static CutProject LinkedPair()
        {
            var p = new CutProject();
            var a = new CutAsset(); a.Id = "src"; a.Path = "src.mp4"; a.Kind = "video";
            a.HasAudio = true; p.Assets.Add(a);
            var tv = new CutTrack(); tv.Id = "v1"; tv.Kind = "video"; p.Tracks.Add(tv);
            var ta = new CutTrack(); ta.Id = "a1"; ta.Kind = "audio"; ta.Order = 1; p.Tracks.Add(ta);
            var cv = new CutClip(); cv.Id = "v"; cv.TrackId = "v1"; cv.AssetId = "src";
            cv.Length = 30; cv.LinkId = "pair"; p.Clips.Add(cv);
            var ca = new CutClip(); ca.Id = "a"; ca.TrackId = "a1"; ca.AssetId = "src";
            ca.Length = 30; ca.LinkId = "pair"; p.Clips.Add(ca);
            return p;
        }

        static void RunFixRound1(CutProject first, string outDir)
        {
            // (1) nonfinite values named unmet, and refused at the border
            var q = CutModel.Clone(first);
            q.Clips[0].Gain = double.NaN;
            bool caught = false;
            foreach (var c in CutModel.Validate(q))
                if (c.Name == "clip:c1" && c.State == "unmet" && c.Detail.Contains("finite")) caught = true;
            Check(caught, "fix1: NaN gain is unmet, not satisfied");
            q = CutModel.Clone(first);
            q.Clips[0].Opacity = double.PositiveInfinity;
            caught = false;
            foreach (var c in CutModel.Validate(q))
                if (c.Name == "clip:c1" && c.State == "unmet" && c.Detail.Contains("finite")) caught = true;
            Check(caught, "fix1: infinite opacity is unmet");
            q = CutModel.Clone(first);
            q.Promises[0].Expected = double.NaN;
            caught = false;
            foreach (var c in CutModel.Validate(q))
                if (c.Name == "promise:duration" && c.State == "unmet") caught = true;
            Check(caught, "fix1: NaN promise expectation is unmet");
            ThrowsFormat(delegate {
                CutField.Parse(Field("cut version=1", "clip id=\"c\" track=\"v\" length=10 gain=NaN"), null); },
                "fix1: parser refuses gain=NaN");
            ThrowsFormat(delegate {
                CutField.Parse(Field("cut version=1",
                    "promise name=\"p\" metric=duration-frames expected=Infinity"), null); },
                "fix1: parser refuses expected=Infinity");

            // (2) frame arithmetic can neither wrap into a valid state nor crash
            q = CutModel.Clone(first);
            q.Clips[0].Start = long.MaxValue - 1;
            caught = false;
            foreach (var c in CutModel.Validate(q))
                if (c.Name == "clip:c1" && c.State == "unmet" && c.Detail.Contains("overflow")) caught = true;
            Check(caught, "fix2: Start near Int64.MaxValue named unmet, not satisfied");
            Check(CutModel.Duration(q) == long.MaxValue, "fix2: Duration saturates instead of wrapping negative");
            q = CutModel.Clone(first);
            q.Clips[0].In = long.MaxValue - 1;
            caught = false;
            foreach (var c in CutModel.Validate(q))
                if (c.Name == "clip:c1" && c.State == "unmet" && c.Detail.Contains("overflow")) caught = true;
            Check(caught, "fix2: source-in overflow named unmet");
            ThrowsArg(delegate { CutEdits.Move(first, "c1", long.MaxValue - 10, ""); },
                "fix2: move past countable time rejected");
            ThrowsArg(delegate { CutEdits.Trim(first, "c1", long.MaxValue - 5, 10); },
                "fix2: trim past countable time rejected");

            // (3) unrecognized result prose retained and reported, end to end
            const string prose = "everything is magically perfect";
            var f = Field("cut version=1", "track id=\"v\" kind=video");
            f[0].Result = prose;
            f[1].Result = "the lane — a bold claim";
            var p = CutField.Parse(f, null);
            Check(p.Note == prose && p.Tracks[0].Note == "the lane — a bold claim",
                "fix3: prose retained on parse");
            var vc = CutModel.CheckPromises(p);
            Check(Named(vc, "result:workspace") != null && Named(vc, "result:workspace").State == "unsupported"
                && Named(vc, "result:track:v") != null && Named(vc, "result:track:v").State == "unsupported",
                "fix3: prose reported unsupported among the claims, never verified");
            Check(!Has(CutModel.Validate(p), "unsupported"),
                "fix3: prose does not invalidate the model (rendering stays possible)");
            Check(CutModel.Clone(p).Note == prose, "fix3: prose survives clone");
            Check(new CutHistory(p).Current.Note == prose, "fix3: prose survives history");
            string prosePath = Path.Combine(outDir, "prose.trio");
            CutField.Save(p, prosePath);
            Check(File.ReadAllText(prosePath).Contains(prose), "fix3: prose retained in the saved field");
            var back = CutField.Load(prosePath);
            Check(back.Note == prose && back.Tracks[0].Note == "the lane — a bold claim",
                "fix3: prose survives save/reopen");

            // (4) linked trim is atomic and preserves source alignment
            var lp = LinkedPair();
            var lt = CutEdits.Trim(lp, "v", 5, 20);
            Check(CutModel.FindClip(lt, "v").In == 5 && CutModel.FindClip(lt, "a").In == 5
                && CutModel.FindClip(lt, "v").Length == 20 && CutModel.FindClip(lt, "a").Length == 20,
                "fix4: linked trim moves both members");
            Check(CutModel.FindClip(lp, "v").In == 0 && CutModel.FindClip(lp, "a").In == 0,
                "fix4: input untouched");
            var lp2 = LinkedPair();
            CutModel.FindClip(lp2, "a").In = 10;
            var lt2 = CutEdits.Trim(lp2, "v", 5, 20);
            Check(CutModel.FindClip(lt2, "a").In == 15 && CutModel.FindClip(lt2, "a").Length == 20
                && CutModel.FindClip(lt2, "v").Start == CutModel.FindClip(lt2, "a").Start,
                "fix4: relative source offset preserved, timeline in sync");
            var lp3 = LinkedPair();
            CutModel.FindClip(lp3, "v").In = 10;
            ThrowsArg(delegate { CutEdits.Trim(lp3, "v", 0, 20); },
                "fix4: member source underrun refuses the whole edit");
            Check(CutModel.FindClip(lp3, "v").In == 10 && CutModel.FindClip(lp3, "a").In == 0
                && CutModel.FindClip(lp3, "a").Length == 30,
                "fix4: rejected linked trim mutates nothing");
            var lp4 = LinkedPair();
            CutModel.FindAsset(lp4, "src").DurationFrames = 25;
            ThrowsArg(delegate { CutEdits.Trim(lp4, "v", 10, 20); },
                "fix4: member overrunning its own media refuses the whole edit");
        }

        // Round-2 verification: promise-name retention, the prose "promise"
        // marker, and linked-trim/arithmetic semantics against current code.
        static void RunRound2()
        {
            // promise names with escapes survive parse, check naming, save/reopen
            var f = Field("cut version=1",
                "promise name=\"ninety \\\"exact\\\" frames — final\" metric=duration-frames expected=0 tolerance=0");
            var p = CutField.Parse(f, null);
            string oddName = "ninety \"exact\" frames — final";
            Check(p.Promises.Count == 1 && p.Promises[0].Name == oddName,
                "round2: escaped promise name parsed");
            var ck = CutModel.CheckPromises(p);
            Check(Named(ck, oddName) != null && Named(ck, oddName).State == "satisfied",
                "round2: check names the promise exactly");
            string f1 = Path.Combine(outDir, "promise-name.trio");
            CutField.Save(p, f1);
            var back = CutField.Load(f1);
            Check(back.Promises.Count == 1 && back.Promises[0].Name == oddName,
                "round2: promise name survives save/reopen");

            // a hand-set note opening with the exact word "promise" cannot
            // masquerade: saved with the marker, loads cleanly, never becomes
            // a promise, and is stable from the second round trip on
            var q = CutField.Parse(Field("cut version=1"), null);
            q.Note = "promise of dawn";
            string f2 = Path.Combine(outDir, "prose-marker.trio");
            CutField.Save(q, f2);
            var q1 = CutField.Load(f2);
            Check(q1.Promises.Count == 0 && q1.Note == "prose — promise of dawn",
                "round2: promise-shaped prose marked, not promoted to a promise");
            CutField.Save(q1, f2);
            var q2 = CutField.Load(f2);
            Check(q2.Note == q1.Note && q2.Promises.Count == 0,
                "round2: marked prose is a save/load fixed point");

            // linked trim offset semantics on an uneven offset
            var lp = LinkedPair();
            CutModel.FindClip(lp, "a").In = 3;
            var lt = CutEdits.Trim(lp, "v", 7, 21);
            Check(CutModel.FindClip(lt, "v").In == 7 && CutModel.FindClip(lt, "a").In == 10
                && CutModel.FindClip(lt, "v").Length == 21 && CutModel.FindClip(lt, "a").Length == 21,
                "round2: linked trim keeps the 3-frame source offset");

            // checked arithmetic on linked companions, not just the named clip
            var gt = LinkedPair();
            CutModel.FindClip(gt, "a").In = long.MaxValue - 2;
            ThrowsArg(delegate { CutEdits.Trim(gt, "v", 10, 20); },
                "round2: companion source-in overflow refuses the trim");
            var gm = LinkedPair();
            CutModel.FindClip(gm, "a").Start = long.MaxValue - 5;
            ThrowsArg(delegate { CutEdits.Move(gm, "v", 100, ""); },
                "round2: companion start overflow refuses the move");
            var gs = LinkedPair();
            CutModel.FindClip(gs, "v").In = long.MaxValue - 5;
            ThrowsArg(delegate { CutEdits.Split(gs, "v", 15); },
                "round2: source-in overflow refuses the split");
        }

        static void RunRational()
        {
            var p = CutField.Parse(Field("cut version=1 fps=30000/1001"), null);
            Check(p.FpsNum == 30000 && p.FpsDen == 1001, "rational: 30000/1001 parsed");
            double s = CutModel.FrameToSeconds(p, 30000);
            Check(Math.Abs(s - 1001.0) < 1e-9, "rational: frame 30000 sits at 1001 seconds exactly");
            bool ok = true;
            foreach (long f in new long[] { 0, 1, 29, 30, 1000, 30000, 123457 })
                if (CutModel.SecondsToFrame(p, CutModel.FrameToSeconds(p, f)) != f) ok = false;
            Check(ok, "rational: seconds<->frame round trip, no drift accumulation");
            string tmp = Path.Combine(outDir, "ntsc.trio");
            CutField.Save(p, tmp);
            var back = CutField.Load(tmp);
            Check(back.FpsNum == 30000 && back.FpsDen == 1001, "rational: fps survives save/reopen");
        }
    }
}
