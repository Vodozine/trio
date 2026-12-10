// Trio cut — the composition model.
// A cut project is a description of frames and sound: assets on the shelf,
// tracks as lanes, clips as spans of borrowed time, promises as named claims
// the render must answer for. The model is plain data plus honest checks;
// nothing here decodes media or draws pixels. Frame intervals are
// [Start, Start+Length). Frame seconds = frame * FpsDen / FpsNum.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Trio
{
    // ---- shared data types (blueprint contract; public, mutable, plain) ----

    public class CutProject
    {
        public string Name = "cut";
        public string Note = "";          // retained workspace result prose — reported, never verified
        public int Width = 1920;
        public int Height = 1080;
        public int FpsNum = 30;
        public int FpsDen = 1;
        public int AudioRate = 48000;
        public List<CutAsset> Assets = new List<CutAsset>();
        public List<CutTrack> Tracks = new List<CutTrack>();
        public List<CutClip> Clips = new List<CutClip>();
        public List<CutPromise> Promises = new List<CutPromise>();
        public List<CutBinding> GlobalWheres = new List<CutBinding>(); // named places, visible in every block
        public List<CutBinding> Wheres = new List<CutBinding>();       // the cut block's local names
        public string Where = "";                                      // the cut block's there-reference, "" = prose
        public CutKept Kept;              // names and words of a prose field, for freezing it again (CutProse.cs); null for tokens
    }

    public class CutAsset
    {
        public string Id = "";
        public string Path = "";
        public string Kind = "";          // video / audio / image
        public long DurationFrames = 0;   // in project frames; 0 = not probed yet
        public bool HasAudio = false;
        public string Note = "";          // retained result prose — reported, never verified
        public List<CutBinding> Wheres = new List<CutBinding>(); // this block's local names
        public string Where = "";                                // there-reference, "" = prose
    }

    public class CutTrack
    {
        public string Id = "";
        public string Kind = "";          // video / audio / title
        public int Order = 0;             // compositing order, ascending
        public bool Muted = false;
        public string Note = "";          // retained result prose — reported, never verified
        public List<CutBinding> Wheres = new List<CutBinding>(); // this block's local names
        public string Where = "";                                // there-reference, "" = prose
    }

    public class CutClip
    {
        public string Id = "";
        public string TrackId = "";
        public string AssetId = "";       // empty for title clips
        public string LinkId = "";        // shared by linked clips; editing relationship only
        public string Text = "";          // title text
        public long Start = 0;            // timeline frame
        public long In = 0;               // source frame (project frames)
        public long Length = 0;           // project frames, > 0
        public long FadeIn = 0;
        public long FadeOut = 0;
        public double Gain = 1;
        public double Opacity = 1;
        public double X = 0;
        public double Y = 0;
        public double Scale = 1;
        public string Note = "";          // retained result prose — reported, never verified
        public List<CutBinding> Wheres = new List<CutBinding>(); // this block's local names
        public string Where = "";                                // there-reference, "" = prose
    }

    public class CutPromise
    {
        public string Name = "";
        public string Metric = "";
        public double Expected = 0;
        public double Tolerance = 0;
        public string Note = "";          // retained result prose — reported, never verified
        public List<CutBinding> Wheres = new List<CutBinding>(); // this block's local names
        public string Where = "";                                // there-reference, "" = prose
    }

    public class CutCheck
    {
        public string Name = "";
        public string State = "";         // satisfied / unmet / pending / unsupported
        public string Detail = "";

        public CutCheck() { }
        public CutCheck(string name, string state, string detail)
        { Name = name; State = state; Detail = detail; }
    }

    public class CutProbe
    {
        public int Width;
        public int Height;
        public int FpsNum;
        public int FpsDen;
        public int AudioRate;
        public double DurationSeconds;
        public bool HasVideo;
        public bool HasAudio;
    }

    // ---- the model: cloning, duration, validation, promises ----

    public static class CutModel
    {
        public static CutProject Clone(CutProject project)
        {
            if (project == null) throw new ArgumentNullException("project");
            var p = new CutProject();
            p.Name = project.Name; p.Note = project.Note;
            p.Width = project.Width; p.Height = project.Height;
            p.FpsNum = project.FpsNum; p.FpsDen = project.FpsDen;
            p.AudioRate = project.AudioRate;
            foreach (var b in project.GlobalWheres) p.GlobalWheres.Add(CutWhere.CloneBinding(b));
            foreach (var b in project.Wheres) p.Wheres.Add(CutWhere.CloneBinding(b));
            p.Where = project.Where;
            p.Kept = project.Kept;        // read-only once read: shared, not copied
            foreach (var a in project.Assets)
            {
                var c = new CutAsset();
                c.Id = a.Id; c.Path = a.Path; c.Kind = a.Kind;
                c.DurationFrames = a.DurationFrames; c.HasAudio = a.HasAudio;
                c.Note = a.Note;
                foreach (var b in a.Wheres) c.Wheres.Add(CutWhere.CloneBinding(b));
                c.Where = a.Where;
                p.Assets.Add(c);
            }
            foreach (var t in project.Tracks)
            {
                var c = new CutTrack();
                c.Id = t.Id; c.Kind = t.Kind; c.Order = t.Order; c.Muted = t.Muted;
                c.Note = t.Note;
                foreach (var b in t.Wheres) c.Wheres.Add(CutWhere.CloneBinding(b));
                c.Where = t.Where;
                p.Tracks.Add(c);
            }
            foreach (var cl in project.Clips) p.Clips.Add(CloneClip(cl));
            foreach (var pr in project.Promises)
            {
                var c = new CutPromise();
                c.Name = pr.Name; c.Metric = pr.Metric;
                c.Expected = pr.Expected; c.Tolerance = pr.Tolerance;
                c.Note = pr.Note;
                foreach (var b in pr.Wheres) c.Wheres.Add(CutWhere.CloneBinding(b));
                c.Where = pr.Where;
                p.Promises.Add(c);
            }
            return p;
        }

        public static CutClip CloneClip(CutClip cl)
        {
            var c = new CutClip();
            c.Id = cl.Id; c.TrackId = cl.TrackId; c.AssetId = cl.AssetId;
            c.LinkId = cl.LinkId; c.Text = cl.Text;
            c.Start = cl.Start; c.In = cl.In; c.Length = cl.Length;
            c.FadeIn = cl.FadeIn; c.FadeOut = cl.FadeOut;
            c.Gain = cl.Gain; c.Opacity = cl.Opacity;
            c.X = cl.X; c.Y = cl.Y; c.Scale = cl.Scale;
            c.Note = cl.Note;
            foreach (var b in cl.Wheres) c.Wheres.Add(CutWhere.CloneBinding(b));
            c.Where = cl.Where;
            return c;
        }

        public static long Duration(CutProject project)
        {
            if (project == null) throw new ArgumentNullException("project");
            long end = 0;
            foreach (var c in project.Clips)
            {
                long e = ClipEnd(c);
                if (e > end) end = e;
            }
            return end;
        }

        // Exclusive end of [Start, Start+Length), saturating instead of
        // wrapping so a corrupt clip can never overflow into a valid state.
        public static long ClipEnd(CutClip c)
        {
            if (c.Length <= 0) return c.Start;
            if (c.Start > long.MaxValue - c.Length) return long.MaxValue;
            return c.Start + c.Length;
        }

        public static CutAsset FindAsset(CutProject project, string id)
        {
            foreach (var a in project.Assets) if (a.Id == id) return a;
            return null;
        }

        public static CutTrack FindTrack(CutProject project, string id)
        {
            foreach (var t in project.Tracks) if (t.Id == id) return t;
            return null;
        }

        public static CutClip FindClip(CutProject project, string id)
        {
            foreach (var c in project.Clips) if (c.Id == id) return c;
            return null;
        }

        // Frame timing. Never accumulate floating point steps: compute each
        // frame's time from the integers.
        public static double FrameToSeconds(CutProject project, long frame)
        {
            return frame * (double)project.FpsDen / project.FpsNum;
        }

        // Documented rounding for source timestamps: nearest frame, halves away
        // from zero. One conversion at the border, integers afterwards.
        public static long SecondsToFrame(CutProject project, double seconds)
        {
            return (long)Math.Round(seconds * project.FpsNum / (double)project.FpsDen,
                MidpointRounding.AwayFromZero);
        }

        // ---- validation: every finding is a named check, nothing silent ----

        public static List<CutCheck> Validate(CutProject project)
        {
            if (project == null) throw new ArgumentNullException("project");
            var list = new List<CutCheck>();

            if (project.Width != 1920 || project.Height != 1080)
                list.Add(new CutCheck("settings-size", "unmet",
                    "unsupported output size " + project.Width + "x" + project.Height +
                    " — this build holds 1920x1080 SDR only"));
            if (project.FpsNum <= 0 || project.FpsDen <= 0)
                list.Add(new CutCheck("settings-fps", "unmet",
                    "fps " + project.FpsNum + "/" + project.FpsDen + " is not a positive rational"));
            if (project.AudioRate != 48000)
                list.Add(new CutCheck("settings-audio", "unmet",
                    "unsupported audio rate " + project.AudioRate + " — this build holds 48000 only"));

            var assetIds = new Dictionary<string, bool>();
            foreach (var a in project.Assets)
            {
                string name = "asset:" + a.Id;
                if (a.Id == null || a.Id.Length == 0)
                { list.Add(new CutCheck("asset", "unmet", "asset with empty id")); continue; }
                if (assetIds.ContainsKey(a.Id))
                { list.Add(new CutCheck(name, "unmet", "duplicate asset id \"" + a.Id + "\"")); continue; }
                assetIds[a.Id] = true;
                if (a.Path == null || a.Path.Length == 0)
                    list.Add(new CutCheck(name, "unmet", "asset \"" + a.Id + "\" has no path"));
                else if (!File.Exists(a.Path))
                    list.Add(new CutCheck("asset-path:" + a.Id, "unmet",
                        "missing media: " + a.Path));
                if (a.Kind != "video" && a.Kind != "audio" && a.Kind != "image")
                    list.Add(new CutCheck(name, "unsupported",
                        "unknown asset kind \"" + a.Kind + "\" — reported, not silently dropped"));
                if (a.DurationFrames < 0)
                    list.Add(new CutCheck(name, "unmet", "negative duration-frames"));
            }

            var trackIds = new Dictionary<string, bool>();
            foreach (var t in project.Tracks)
            {
                string name = "track:" + t.Id;
                if (t.Id == null || t.Id.Length == 0)
                { list.Add(new CutCheck("track", "unmet", "track with empty id")); continue; }
                if (trackIds.ContainsKey(t.Id))
                { list.Add(new CutCheck(name, "unmet", "duplicate track id \"" + t.Id + "\"")); continue; }
                trackIds[t.Id] = true;
                if (t.Kind != "video" && t.Kind != "audio" && t.Kind != "title")
                    list.Add(new CutCheck(name, "unsupported",
                        "unknown track kind \"" + t.Kind + "\" — reported, not silently dropped"));
            }

            var clipIds = new Dictionary<string, bool>();
            foreach (var c in project.Clips)
            {
                string name = "clip:" + c.Id;
                if (c.Id == null || c.Id.Length == 0)
                { list.Add(new CutCheck("clip", "unmet", "clip with empty id")); continue; }
                if (clipIds.ContainsKey(c.Id))
                { list.Add(new CutCheck(name, "unmet", "duplicate clip id \"" + c.Id + "\"")); continue; }
                clipIds[c.Id] = true;

                var track = FindTrack(project, c.TrackId);
                if (track == null)
                    list.Add(new CutCheck(name, "unmet", "clip \"" + c.Id + "\" names no known track \"" + c.TrackId + "\""));

                CutAsset asset = null;
                if (c.AssetId != null && c.AssetId.Length > 0)
                {
                    asset = FindAsset(project, c.AssetId);
                    if (asset == null)
                        list.Add(new CutCheck(name, "unmet", "clip \"" + c.Id + "\" names no known asset \"" + c.AssetId + "\""));
                }
                else if (c.Text == null || c.Text.Length == 0)
                    list.Add(new CutCheck(name, "unmet", "clip \"" + c.Id + "\" has neither asset nor text"));

                if (track != null)
                {
                    if (track.Kind == "title")
                    {
                        if (c.AssetId != null && c.AssetId.Length > 0)
                            list.Add(new CutCheck(name, "unmet", "title lane \"" + track.Id + "\" holds text clips only"));
                    }
                    else if (track.Kind == "video")
                    {
                        if (asset != null && asset.Kind != "video" && asset.Kind != "image")
                            list.Add(new CutCheck(name, "unmet", "video lane \"" + track.Id + "\" cannot hold a " + asset.Kind + " asset"));
                        if (asset == null && (c.AssetId == null || c.AssetId.Length == 0))
                            list.Add(new CutCheck(name, "unmet", "text clip \"" + c.Id + "\" belongs on a title lane"));
                    }
                    else if (track.Kind == "audio")
                    {
                        // a video asset on an audio lane means its audio stream:
                        // source video audio is silent unless represented here.
                        if (asset != null && asset.Kind != "audio" && asset.Kind != "video")
                            list.Add(new CutCheck(name, "unmet", "audio lane \"" + track.Id + "\" cannot hold a " + asset.Kind + " asset"));
                        if (asset != null && asset.Kind == "video" && asset.DurationFrames > 0 && !asset.HasAudio)
                            list.Add(new CutCheck(name, "unmet", "asset \"" + asset.Id + "\" has no audio stream to lend"));
                        if (asset == null && (c.AssetId == null || c.AssetId.Length == 0))
                            list.Add(new CutCheck(name, "unmet", "text clip \"" + c.Id + "\" belongs on a title lane"));
                    }
                }

                if (c.Start < 0) list.Add(new CutCheck(name, "unmet", "start " + c.Start + " is before zero"));
                if (c.In < 0) list.Add(new CutCheck(name, "unmet", "source in " + c.In + " is before zero"));
                if (c.Length <= 0) list.Add(new CutCheck(name, "unmet", "length " + c.Length + " holds no frames"));
                // sums are guarded by subtraction: Start+Length and In+Length
                // must not overflow the exclusive end into a wrapped valid state.
                if (c.Start >= 0 && c.Length > 0 && c.Start > long.MaxValue - c.Length)
                    list.Add(new CutCheck(name, "unmet",
                        "start " + c.Start + " + length " + c.Length + " overflows the timeline — no such frame exists"));
                if (c.In >= 0 && c.Length > 0 && c.In > long.MaxValue - c.Length)
                    list.Add(new CutCheck(name, "unmet",
                        "source in " + c.In + " + length " + c.Length + " overflows the source range"));
                if (c.FadeIn < 0 || c.FadeOut < 0)
                    list.Add(new CutCheck(name, "unmet", "a fade cannot run backwards"));
                else if (c.Length > 0 && (c.FadeIn > c.Length || c.FadeOut > c.Length
                    || c.FadeIn > c.Length - c.FadeOut))
                    list.Add(new CutCheck(name, "unmet", "fades " + c.FadeIn + "+" + c.FadeOut + " exceed length " + c.Length));
                if (!Finite(c.Gain)) list.Add(new CutCheck(name, "unmet", "gain " + Fmt(c.Gain) + " is not a finite number"));
                else if (c.Gain < 0) list.Add(new CutCheck(name, "unmet", "gain " + Fmt(c.Gain) + " is negative"));
                if (!Finite(c.Opacity)) list.Add(new CutCheck(name, "unmet", "opacity " + Fmt(c.Opacity) + " is not a finite number"));
                else if (c.Opacity < 0 || c.Opacity > 1)
                    list.Add(new CutCheck(name, "unmet", "opacity " + Fmt(c.Opacity) + " is outside 0..1"));
                if (!Finite(c.X) || !Finite(c.Y))
                    list.Add(new CutCheck(name, "unmet", "offset " + Fmt(c.X) + "," + Fmt(c.Y) + " is not finite"));
                if (!Finite(c.Scale)) list.Add(new CutCheck(name, "unmet", "scale " + Fmt(c.Scale) + " is not a finite number"));
                else if (c.Scale <= 0) list.Add(new CutCheck(name, "unmet", "scale " + Fmt(c.Scale) + " shows nothing"));
                if (asset != null && asset.Kind != "image" && asset.DurationFrames > 0
                    && c.In >= 0 && c.Length > 0 && c.In <= long.MaxValue - c.Length
                    && c.In + c.Length > asset.DurationFrames)
                    list.Add(new CutCheck(name, "unmet",
                        "source range " + c.In + "+" + c.Length + " exceeds asset \"" + asset.Id +
                        "\" (" + asset.DurationFrames + " frames)"));
            }

            var promiseNames = new Dictionary<string, bool>();
            foreach (var pr in project.Promises)
            {
                string name = "promise:" + pr.Name;
                if (pr.Name == null || pr.Name.Length == 0)
                { list.Add(new CutCheck("promise", "unmet", "promise with empty name")); continue; }
                if (promiseNames.ContainsKey(pr.Name))
                { list.Add(new CutCheck(name, "unmet", "duplicate promise name \"" + pr.Name + "\"")); continue; }
                promiseNames[pr.Name] = true;
                if (pr.Metric != "duration-frames" && !pr.Metric.StartsWith("output-", StringComparison.Ordinal))
                    list.Add(new CutCheck(name, "unsupported",
                        "unknown metric \"" + pr.Metric + "\" — reported honestly, never asserted verified"));
                if (!Finite(pr.Expected) || !Finite(pr.Tolerance))
                    list.Add(new CutCheck(name, "unmet",
                        "expected " + Fmt(pr.Expected) + " ± " + Fmt(pr.Tolerance) + " is not finite — no render can answer it"));
                else if (pr.Tolerance < 0)
                    list.Add(new CutCheck(name, "unmet", "negative tolerance"));
            }

            // named places: scopes, targets, parents, there-agreement
            list.AddRange(CutWhere.Check(project));

            if (list.Count == 0)
                list.Add(new CutCheck("model", "satisfied",
                    project.Assets.Count + " assets, " + project.Tracks.Count + " tracks, " +
                    project.Clips.Count + " clips, " + project.Promises.Count + " promises — all held"));
            return list;
        }

        // Promises the model can answer now are answered; promises about a
        // rendered output stay pending until the render exists; promises in a
        // vocabulary we do not hold are named unsupported, never faked.
        public static List<CutCheck> CheckPromises(CutProject project)
        {
            if (project == null) throw new ArgumentNullException("project");
            var list = new List<CutCheck>();
            foreach (var pr in project.Promises)
            {
                if (pr.Metric == "duration-frames")
                {
                    long actual = Duration(project);
                    bool ok = Math.Abs(actual - pr.Expected) <= pr.Tolerance;
                    list.Add(new CutCheck(pr.Name, ok ? "satisfied" : "unmet",
                        "duration is " + actual + " frames; promised " + Fmt(pr.Expected) +
                        (pr.Tolerance > 0 ? " ± " + Fmt(pr.Tolerance) : "")));
                }
                else if (pr.Metric.StartsWith("output-", StringComparison.Ordinal))
                {
                    list.Add(new CutCheck(pr.Name, "pending",
                        "metric \"" + pr.Metric + "\" awaits a rendered output — checked during and after export, never before"));
                }
                else
                {
                    list.Add(new CutCheck(pr.Name, "unsupported",
                        "unknown metric \"" + pr.Metric + "\" — this substrate cannot answer for it"));
                }
            }

            // Retained result prose is a claim this substrate cannot answer:
            // it is kept through load/clone/history/save and reported here as
            // an unsupported check — surfaced, never silently lost, never
            // verified. It does not invalidate the model, so it lives with
            // the claims, not in Validate.
            if (project.Note != null && project.Note.Length > 0)
                list.Add(new CutCheck("result:workspace", "unsupported",
                    "unverified result prose retained: “" + project.Note + "”"));
            foreach (var a in project.Assets)
                if (a.Note != null && a.Note.Length > 0)
                    list.Add(new CutCheck("result:asset:" + a.Id, "unsupported",
                        "unverified result prose retained: “" + a.Note + "”"));
            foreach (var t in project.Tracks)
                if (t.Note != null && t.Note.Length > 0)
                    list.Add(new CutCheck("result:track:" + t.Id, "unsupported",
                        "unverified result prose retained: “" + t.Note + "”"));
            foreach (var c in project.Clips)
                if (c.Note != null && c.Note.Length > 0)
                    list.Add(new CutCheck("result:clip:" + c.Id, "unsupported",
                        "unverified result prose retained: “" + c.Note + "”"));
            foreach (var pr in project.Promises)
                if (pr.Note != null && pr.Note.Length > 0)
                    list.Add(new CutCheck("result:promise:" + pr.Name, "unsupported",
                        "unverified result prose retained: “" + pr.Note + "”"));
            return list;
        }

        internal static string Fmt(double d)
        {
            return d.ToString("R", CultureInfo.InvariantCulture);
        }

        internal static bool Finite(double d)
        {
            return !double.IsNaN(d) && !double.IsInfinity(d);
        }
    }

    // ---- history: snapshots, never aliased ----

    public class CutHistory
    {
        private List<CutProject> past = new List<CutProject>();
        private List<CutProject> future = new List<CutProject>();
        private CutProject current;

        public CutHistory(CutProject initial)
        {
            if (initial == null) throw new ArgumentNullException("initial");
            current = CutModel.Clone(initial);
        }

        // The held snapshot. Treat it as read-only: edits go through CutEdits,
        // which clone before changing, then come back via Apply.
        public CutProject Current { get { return current; } }

        public void Apply(CutProject next)
        {
            if (next == null) throw new ArgumentNullException("next");
            past.Add(current);
            current = CutModel.Clone(next);
            future.Clear();
        }

        public bool Undo()
        {
            if (past.Count == 0) return false;
            future.Add(current);
            current = past[past.Count - 1];
            past.RemoveAt(past.Count - 1);
            return true;
        }

        public bool Redo()
        {
            if (future.Count == 0) return false;
            past.Add(current);
            current = future[future.Count - 1];
            future.RemoveAt(future.Count - 1);
            return true;
        }
    }

    // ---- edits: each takes a project, returns a changed clone ----
    //
    // Link policy (documented in docs/CUT-LANGUAGE.md): a LinkId ties clips as
    // an editing relationship. Split cuts every linked clip the frame passes
    // through; the right-hand parts share a fresh link. Move slides linked
    // companions by the same delta (the lane change touches only the named
    // clip). Trim adjusts only the named clip — asymmetric trims are legal
    // cuts. Remove takes the whole linked group. Ripple closes the gap lane by
    // lane: later clips slide left by the removed length, never crossing the
    // removed clip's start.

    public static class CutEdits
    {
        public static CutProject Split(CutProject p, string clipId, long frame)
        {
            var probe = Require(p, clipId, "split");
            if (frame <= probe.Start || frame >= CutModel.ClipEnd(probe))
                throw new ArgumentException("split: frame " + frame + " is not inside clip \"" + clipId +
                    "\" [" + probe.Start + ", " + CutModel.ClipEnd(probe) + ")");
            var next = CutModel.Clone(p);
            var clip = CutModel.FindClip(next, clipId);

            var group = new List<CutClip>();
            group.Add(clip);
            if (clip.LinkId.Length > 0)
                foreach (var c in next.Clips)
                    if (c != clip && c.LinkId == clip.LinkId
                        && frame > c.Start && frame < CutModel.ClipEnd(c))
                        group.Add(c);

            string rightLink = "";
            if (clip.LinkId.Length > 0 && group.Count > 1)
                rightLink = UniqueLinkId(next, clip.LinkId);

            try
            {
                checked
                {
                    foreach (var c in group)
                    {
                        long cutOff = frame - c.Start;
                        var right = CutModel.CloneClip(c);
                        right.Id = UniqueClipId(next, c.Id);
                        right.Note = "";
                        // the left part keeps the id, so its block's names and
                        // place remap consistently to it; the right part is a
                        // new block with no names of its own yet.
                        right.Wheres = new List<CutBinding>();
                        right.Where = "";
                        right.Start = frame;
                        right.In = c.In + cutOff;
                        right.Length = c.Length - cutOff;
                        right.FadeIn = 0;
                        if (right.FadeOut > right.Length) right.FadeOut = right.Length;
                        right.LinkId = rightLink;
                        c.Length = cutOff;
                        c.FadeOut = 0;
                        if (c.FadeIn > c.Length) c.FadeIn = c.Length;
                        next.Clips.Insert(next.Clips.IndexOf(c) + 1, right);
                    }
                }
            }
            catch (OverflowException)
            {
                throw new ArgumentException("split: clip \"" + clipId +
                    "\" holds frame numbers past the end of countable time — fix the clip before cutting it");
            }
            return next;
        }

        // Linked trim is atomic: every companion takes the same source-in
        // delta and the same length delta, so relative source offsets between
        // linked clips are preserved. If any member of the group would land
        // outside its own source, the whole edit is refused and nothing moves.
        public static CutProject Trim(CutProject p, string clipId, long sourceIn, long length)
        {
            var named = Require(p, clipId, "trim");
            if (sourceIn < 0) throw new ArgumentException("trim: source in " + sourceIn + " is before zero");
            if (length <= 0) throw new ArgumentException("trim: length " + length + " holds no frames");
            if (sourceIn > long.MaxValue - length)
                throw new ArgumentException("trim: source range " + sourceIn + "+" + length + " overflows countable time");
            var next = CutModel.Clone(p);
            var clip = CutModel.FindClip(next, clipId);

            var group = new List<CutClip>();
            group.Add(clip);
            if (clip.LinkId.Length > 0)
                foreach (var c in next.Clips)
                    if (c != clip && c.LinkId == clip.LinkId) group.Add(c);

            long dIn = sourceIn - named.In;
            long dLen = length - named.Length;
            try
            {
                checked
                {
                    // validate the whole group before touching any member
                    foreach (var c in group)
                    {
                        long newIn = c.In + dIn;
                        long newLen = c.Length + dLen;
                        if (newIn < 0)
                            throw new ArgumentException("trim: linked clip \"" + c.Id + "\" would need source frame "
                                + newIn + ", before its media begins — whole edit refused");
                        if (newLen <= 0)
                            throw new ArgumentException("trim: linked clip \"" + c.Id + "\" would keep " + newLen
                                + " frames — whole edit refused");
                        var asset = CutModel.FindAsset(next, c.AssetId);
                        if (asset != null && asset.Kind != "image" && asset.DurationFrames > 0
                            && newIn + newLen > asset.DurationFrames)
                            throw new ArgumentException("trim: source range " + newIn + "+" + newLen +
                                " exceeds asset \"" + asset.Id + "\" (" + asset.DurationFrames +
                                " frames) on clip \"" + c.Id + "\" — whole edit refused");
                    }
                    foreach (var c in group)
                    {
                        c.In += dIn;
                        c.Length += dLen;
                        if (c.FadeIn > c.Length) c.FadeIn = c.Length;
                        if (c.FadeOut > c.Length - c.FadeIn) c.FadeOut = c.Length - c.FadeIn;
                    }
                }
            }
            catch (OverflowException)
            {
                throw new ArgumentException("trim: clip \"" + clipId +
                    "\" holds frame numbers past the end of countable time — fix the clip before trimming it");
            }
            return next;
        }

        public static CutProject Move(CutProject p, string clipId, long start, string trackId)
        {
            var probe = Require(p, clipId, "move");
            if (start < 0) throw new ArgumentException("move: start " + start + " is before zero");
            var next = CutModel.Clone(p);
            var clip = CutModel.FindClip(next, clipId);

            if (trackId != null && trackId.Length > 0 && trackId != clip.TrackId)
            {
                var track = CutModel.FindTrack(next, trackId);
                if (track == null) throw new ArgumentException("move: no lane \"" + trackId + "\"");
                CutWhere.GuardMove(next, clip, clip.TrackId, trackId);
                var asset = CutModel.FindAsset(next, clip.AssetId);
                bool isText = clip.AssetId == null || clip.AssetId.Length == 0;
                bool fits =
                    (track.Kind == "title" && isText) ||
                    (track.Kind == "video" && asset != null && (asset.Kind == "video" || asset.Kind == "image")) ||
                    (track.Kind == "audio" && asset != null && (asset.Kind == "audio" || asset.Kind == "video"));
                if (!fits)
                    throw new ArgumentException("move: clip \"" + clipId + "\" does not belong on " +
                        track.Kind + " lane \"" + trackId + "\"");
                clip.TrackId = trackId;
            }

            if (clip.Length > 0 && start > long.MaxValue - clip.Length)
                throw new ArgumentException("move: start " + start + " + length " + clip.Length +
                    " overflows the timeline — no such frame exists");
            try
            {
                checked
                {
                    long delta = start - clip.Start;
                    if (clip.LinkId.Length > 0 && delta != 0)
                    {
                        foreach (var c in next.Clips)
                            if (c != clip && c.LinkId == clip.LinkId && c.Start + delta < 0)
                                throw new ArgumentException("move: linked clip \"" + c.Id + "\" would start before zero");
                        foreach (var c in next.Clips)
                            if (c != clip && c.LinkId == clip.LinkId) c.Start += delta;
                    }
                    clip.Start = start;
                }
            }
            catch (OverflowException)
            {
                throw new ArgumentException("move: clip \"" + clipId +
                    "\" holds frame numbers past the end of countable time — fix the clip before moving it");
            }
            return next;
        }

        public static CutProject Remove(CutProject p, string clipId, bool ripple)
        {
            var probe = Require(p, clipId, "remove");
            var next = CutModel.Clone(p);
            var clip = CutModel.FindClip(next, clipId);

            var group = new List<CutClip>();
            group.Add(clip);
            if (clip.LinkId.Length > 0)
                foreach (var c in next.Clips)
                    if (c != clip && c.LinkId == clip.LinkId) group.Add(c);

            // a surviving scope must not be left pointing at a removed clip;
            // the removed blocks' own local names leave with their blocks.
            var removedIds = new Dictionary<string, bool>();
            foreach (var c in group) removedIds[c.Id] = true;
            CutWhere.GuardRemove(next, removedIds);

            foreach (var c in group) next.Clips.Remove(c);

            if (ripple)
            {
                // lane by lane, ascending: later clips slide left by the
                // removed length, clamped at the removed clip's own start.
                group.Sort(ByStart);
                try
                {
                    checked
                    {
                        foreach (var r in group)
                            foreach (var c in next.Clips)
                                if (c.TrackId == r.TrackId && c.Start >= r.Start && r.Length > 0)
                                    c.Start = Math.Max(r.Start, c.Start - r.Length);
                    }
                }
                catch (OverflowException)
                {
                    throw new ArgumentException("remove: clip \"" + clipId +
                        "\" holds frame numbers past the end of countable time — ripple refused");
                }
            }
            return next;
        }

        static int ByStart(CutClip a, CutClip b)
        {
            return a.Start.CompareTo(b.Start);
        }

        static CutClip Require(CutProject p, string clipId, string verb)
        {
            if (p == null) throw new ArgumentNullException("p");
            var clip = CutModel.FindClip(p, clipId);
            if (clip == null) throw new ArgumentException(verb + ": no clip \"" + clipId + "\"");
            return clip;
        }

        // A new piece's name is one prose can say: the old name, a dash, the first free number.
        static string UniqueClipId(CutProject p, string baseId)
        {
            for (int n = 2; ; n++)
            {
                string id = baseId + "-" + n;
                if (CutModel.FindClip(p, id) == null) return id;
            }
        }

        static string UniqueLinkId(CutProject p, string baseId)
        {
            for (int n = 2; ; n++)
            {
                string id = baseId + "." + n;
                bool taken = false;
                foreach (var c in p.Clips) if (c.LinkId == id) { taken = true; break; }
                if (!taken) return id;
            }
        }
    }
}
