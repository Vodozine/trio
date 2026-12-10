// CutProse — cut read as nouns (Words.cs), not as key=value tokens.
//
// A film is told as places and results, never as positions on a ruler:
//
//   a film, 1920 by 1080, 30 frames a second          [film]      — the room
//   a reel from "a.mp4"   /   a voice from "line.wav" [a] [line]  — on the shelf
//   [opening], [closing], in turn                     [reels]     — a result made of results
//   [a] for 3 seconds                                 [opening]   — inside [reels]
//   a dissolve                                        [crossing]  — between [opening] and [closing], half a second wide
//   [a] for 2 seconds                                 [rest]      — inside [reels], 1 second into [a]: its in-point
//   black for 2 seconds                               [gap]       — inside [reels]: nothing shown, the same length
//   a razor / an eraser                               [razor]     — the hand, over [reels]: things the hand carries
//
// The cut is not the film and not a verb: it is a place in time, the edge where one piece
// of a turn meets the next. With no intention there, the edge is a plain cut. An intention
// standing "between [x] and [y]" says what happens at that edge; a dissolve lets the two
// pieces overlap and ease across each other. How wide the edge is belongs to the place
// ("between [x] and [y], half a second wide"), not to what stands there: the that only
// names the kind of cut.
// The list is the defining result: its order is the order of the film, whatever order the
// field is written in. No piece says where it starts. A piece in turn starts where the last
// one ends, less any dissolve at the cut between them; a piece standing directly in the
// film says when with a time place: "while [reels]" starts with the list.
// Held readings become the same CutProject the token dialect makes, so the editor, the
// preview and the export are unchanged. Unheld intentions are left out and named, by reason.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Trio
{
    static class CutWords
    {
        const string Name = @"\[(?<{0}>[\w-]+)\]";
        static string S { get { return string.Format(Name, "s"); } }
        static string T { get { return string.Format(Name, "t"); } }
        static string M { get { return string.Format(Name, "m"); } }
        static string E { get { return string.Format(Name, "e"); } }

        // A length of time, spoken: "3 seconds", "1.5 seconds", "half a second", "a second", "12 frames".
        public const string Dur = @"(?:(?<sec>\d+(?:\.\d+)?) seconds?|(?<half>half a second)|(?<one>a second)|(?<fr>\d+) frames?)";
        static string Named(string group) { return Dur.Replace("(?<sec>", "(?<" + group + "sec>").Replace("(?<half>", "(?<" + group + "half>").Replace("(?<one>", "(?<" + group + "one>").Replace("(?<fr>", "(?<" + group + "fr>"); }

        public static readonly Noun[] Nouns = {
            new Noun { Name = "film", Head = "a film", Flag = "film",
                Place = "the workspace", PlaceWhy = "a film stands in the workspace",
                Mods = new[] {
                    new Modifier(@"(?<w>\d+) by (?<h>\d+)", "size", "<w> by <h>"),
                    new Modifier(@"(?<fn>\d+)(?:/(?<fd>\d+))? frames a second", "rate", "<n> frames a second"),
                    new Modifier(@"sound at (?<ar>\d+) a second", "sound", "sound at <hz> a second") } },

            new Noun { Name = "reel", Head = "a reel from \"(?<path>[^\"]+)\"", Say = "a reel from \"<path>\"", Flag = "reel",
                Place = "the shelf", PlaceWhy = "a reel waits on the shelf" },

            new Noun { Name = "voice", Head = "a voice from \"(?<path>[^\"]+)\"", Say = "a voice from \"<path>\"", Flag = "voice",
                Place = "the shelf", PlaceWhy = "a voice waits on the shelf" },

            new Noun { Name = "turn", Whole = true, Head = @"(?:" + E + @", )+in turn", Say = "[a], [b], in turn", Flag = "turn",
                MemberKinds = new[] { "piece" },
                Place = "inside " + S + @", the (?<lane>picture|sound) lane",
                PlaceSay = "inside [film], the picture|sound lane", InsideKinds = new[] { "film" },
                PlaceWhy = "a turn stands inside [a film], in the picture lane or the sound lane" },

            // A piece, or black of a length. Its in-point is a time place: "N seconds into [its reel]".
            new Noun { Name = "piece", Head = "(?:" + M + "|(?<black>black))" + " for " + Named("len"), Say = "[name] for <length> / black for <length>", Flag = "piece",
                MaterialKinds = new[] { "reel", "voice" },
                Place = "inside " + S + @"(?:, the (?<lane>picture|sound) lane)?(?:, while " + T + ")?(?:, " + Named("into") + @" into \[(?<into>[\w-]+)\])?",
                PlaceSay = "inside [turn][, <length> into [reel]] | inside [film], the picture|sound lane, while [turn]",
                InsideKinds = new[] { "turn", "film" }, TimeKinds = new[] { "turn" },
                PlaceWhy = "a piece stands inside [a turn], or inside [a film], in a lane, while [a turn]",
                Mods = new[] {
                    new Modifier("easing in over " + Named("in"), "fade-in", "easing in over <length>"),
                    new Modifier("easing out over " + Named("out"), "fade-out", "easing out over <length>"),
                    new Modifier(@"at (?<gain>\d+(?:\.\d+)?) percent", "gain", "at <n> percent") } },

            // The cut: a place in time, the edge between two pieces in turn.
            // Its width is part of the place: "between [x] and [y], half a second wide".
            // The older wording, "a dissolve over half a second", is read only to be refused by name.
            new Noun { Name = "cut", Head = "(?:a dissolve(?<old> over " + Named("old") + ")?|(?<plain>a plain cut))", Say = "a dissolve / a plain cut", Flag = "cut",
                Place = "between " + T + " and " + T + "(?:, " + Named("d") + " wide)?",
                PlaceSay = "between [a] and [b][, <length> wide]", TimeKinds = new[] { "piece" },
                PlaceWhy = "a cut stands between [a piece] and [the next], as wide as it lasts",
                CheckHead = h => h.Groups["old"].Success ? "how long it lasts belongs to the place: between [a piece] and [the next], " + h.Groups["old"].Value.Substring(6) + " wide" : null },

            // The razor and the eraser: things the hand carries; the hand over the pieces is their place.
            new Noun { Name = "razor", Head = "a razor", Flag = "razor",
                Place = "the hand, over " + S, PlaceSay = "the hand, over [turn]", InsideKinds = new[] { "turn" },
                PlaceWhy = "a razor stands at the hand, over [a turn]" },
            new Noun { Name = "eraser", Head = "an eraser", Flag = "eraser",
                Place = "the hand, over " + S, PlaceSay = "the hand, over [turn]", InsideKinds = new[] { "turn" },
                PlaceWhy = "an eraser stands at the hand, over [a turn]" },

            // Saving and copying: shared across every species (Keeping in Words.cs).
            Keeping.For("film"),
        };

        public static bool Begins(List<Intention> field)
        {
            foreach (var it in field)
            {
                if (SpeciesBase.Outside(it)) continue;
                var pieces = Clause.Pieces(it.That ?? "");
                if (pieces.Count > 0 && Clause.Whole(pieces[0], "a film").Success) return true;
            }
            return false;
        }

        // Frames for a spoken length at this cut's rate; -1 when the words carry none.
        public static long Frames(Match m, string group, double fps)
        {
            if (m.Groups[group + "sec"].Success)
                return (long)Math.Round(double.Parse(m.Groups[group + "sec"].Value, CultureInfo.InvariantCulture) * fps);
            if (m.Groups[group + "half"].Success) return (long)Math.Round(fps / 2);
            if (m.Groups[group + "one"].Success) return (long)Math.Round(fps);
            if (m.Groups[group + "fr"].Success) return long.Parse(m.Groups[group + "fr"].Value);
            return -1;
        }
    }

    sealed class CutProse
    {
        public CutProject Project = new CutProject();
        public Dictionary<Intention, Reading> Readings;
        readonly List<Intention> field;

        public bool Holds(Intention it) { Reading r; return Readings.TryGetValue(it, out r) && r.Held; }
        public string Why(Intention it)
        {
            Reading r;
            if (Readings.TryGetValue(it, out r)) return r.Why;
            return Clause.WhyNoNoun(it, CutWords.Nouns);
        }

        public CutProse(List<Intention> field, string baseDirectory) : this(field, baseDirectory, true) { }

        // verify: whether a keeping's result is proven here (a field read back to prove a freeze is not).
        CutProse(List<Intention> field, string baseDirectory, bool verify)
        {
            this.field = field;
            Readings = Clause.ReadAll(field, CutWords.Nouns);
            // The substrate's own refusals may take others along; read again until nothing falls.
            while (Refuse()) Clause.Cascade(Readings, field);
            Build(baseDirectory);
            if (!verify) return;
            // The keeping's result is checked, not only read: the film is frozen in memory and
            // read back; held only if it comes back the same film.
            foreach (var pair in Readings)
            {
                if (!pair.Value.Held || pair.Value.Noun.Name != "state") continue;
                string why;
                if (!Keeping.IsCopy(pair.Value))
                { if (Freeze(Project, baseDirectory, out why) == null) Unhold(pair.Value, "cannot freeze: " + why); }
                else
                {
                    string at = Keeping.Where(pair.Value, field);
                    if (Freeze(DuplicateOf(Project, Keeping.NameOf(pair.Key)), Path.GetDirectoryName(at), out why) == null) Unhold(pair.Value, "cannot duplicate: " + why);
                }
            }
        }

        Intention Named(string name) { foreach (var it in field) if (Clause.NameOf(it) == name) return it; return null; }
        Reading Of(string name) { var it = Named(name); return it == null ? null : Readings[it]; }
        static Ref First(Reading r, string word) { foreach (var f in r.Refs) if (f.Word == word) return f; return null; }

        // The film a duplicate holds: the same state, its own name, keeping itself, asking for no copies.
        static CutProject DuplicateOf(CutProject p, string name)
        {
            var d = CutModel.Clone(p); var k = p.Kept ?? new CutKept();
            d.Name = name;
            d.Kept = new CutKept { Film = k.Film, Turns = k.Turns, Cuts = k.Cuts, While = k.While,
                Keeping = k.Keeping ?? new[] { "kept", "[kept] — the state of the app, frozen into this field each time it is saved" } };
            return d;
        }

        /// <summary>Makes each duplicate the field asks for that does not stand yet. A duplicate
        /// that stands is its own from then on and is never written over. Returns what happened.</summary>
        public static List<string> Duplicate(CutProject p)
        {
            var told = new List<string>();
            if (p.Kept == null) return told;
            var none = new Dictionary<string, string>();
            foreach (var c in p.Kept.Copies)
            {
                if (c[3] == null) continue;
                if (File.Exists(c[3])) { told.Add("[" + c[0] + "] stands already; it is its own"); continue; }
                string why, text = Freeze(DuplicateOf(p, c[0]), Path.GetDirectoryName(c[3]), out why);
                if (text == null) { told.Add("[" + c[0] + "] not duplicated: " + why); continue; }
                told.Add(Keeping.Make(c[0], c[3], text, none));
            }
            return told;
        }

        double Fps()
        {
            foreach (var r in Readings.Values)
                if (r.Held && r.Noun.Name == "film" && r.Mods.ContainsKey("rate"))
                {
                    var m = r.Mods["rate"];
                    double d = m.Groups["fd"].Success ? double.Parse(m.Groups["fd"].Value) : 1;
                    return double.Parse(m.Groups["fn"].Value) / d;
                }
            return 30;
        }

        bool Unhold(Reading r, string why) { if (!r.Held) return false; r.Why = r.Noun.Name + ": " + why; return true; }

        static long Len(Reading piece, double fps) { return CutWords.Frames(piece.Head, "len", fps); }
        static long Ease(Reading piece, string flag, string group, double fps) { return piece.Mods.ContainsKey(flag) ? CutWords.Frames(piece.Mods[flag], group, fps) : 0; }

        // The held cut standing between two pieces, or null: the edge is then a plain cut.
        Reading CutBetween(string a, string b)
        {
            foreach (var r in Readings.Values)
            {
                if (!r.Held || r.Noun.Name != "cut") continue;
                var t = new List<string>();
                foreach (var f in r.Refs) if (f.Word == "time") t.Add(f.Name);
                if (t.Count == 2 && t[0] == a && t[1] == b) return r;
            }
            return null;
        }

        // How long a dissolve lets two pieces overlap (0 for a plain cut).
        long Overlap(string a, string b, double fps)
        {
            var c = CutBetween(a, b);
            return c == null || c.Head.Groups["plain"].Success ? 0 : Math.Max(0, CutWords.Frames(c.Place, "d", fps));
        }

        // Members of a turn, in the list's order.
        List<string> Members(Reading turn)
        {
            var m = new List<string>();
            foreach (var f in turn.Refs) if (f.Word == "member") m.Add(f.Name);
            return m;
        }

        // What the shared reader cannot know: rules of the film itself. True if anything fell.
        bool Refuse()
        {
            bool fell = false; double fps = Fps();
            var lanes = new Dictionary<string, string>();
            var edges = new Dictionary<string, string>();
            int films = 0, keepings = 0;
            var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in Readings)
            {
                Reading r = pair.Value;
                if (!r.Held) continue;
                string name = Clause.NameOf(pair.Key);
                switch (r.Noun.Name)
                {
                    case "film":
                        if (++films > 1) fell |= Unhold(r, "the room holds one film");
                        break;
                    case "state":
                    {
                        string refuse = Keeping.Refuse(r, name, field, copies, ref keepings);
                        if (refuse != null) fell |= Unhold(r, refuse);
                        break;
                    }
                    case "turn":
                    {
                        string lane = r.Place.Groups["lane"].Value.ToLowerInvariant();
                        if (lanes.ContainsKey(lane)) { fell |= Unhold(r, "the " + lane + " lane already holds [" + lanes[lane] + "]"); break; }
                        lanes[lane] = name;
                        var seen = new HashSet<string>();
                        foreach (var m in Members(r))
                            if (!seen.Add(m)) { fell |= Unhold(r, "names [" + m + "] twice"); break; }
                        if (!r.Held) break;
                        foreach (var m in Members(r))
                        {
                            var place = First(Of(m), "place");
                            if (place == null || place.Name != name) fell |= Unhold(r, "its member [" + m + "] does not stand inside [" + name + "]");
                        }
                        break;
                    }
                    case "piece":
                    {
                        var place = First(r, "place"); var time = First(r, "time");
                        bool black = r.Head.Groups["black"].Success;
                        var material = black ? null : Of(First(r, "material").Name);
                        string lane = r.Place.Groups["lane"].Value.ToLowerInvariant();
                        long len = Len(r, fps);
                        if (len <= 0) { fell |= Unhold(r, "a piece lasts longer than no time"); break; }
                        if (r.Place.Groups["into"].Success)
                        {
                            string into = r.Place.Groups["into"].Value.ToLowerInvariant();
                            if (!black && into != First(r, "material").Name) { fell |= Unhold(r, "a piece's in-point names its own reel: [a] for …, inside [turn], N seconds into [a]"); break; }
                            var reel = Of(into);
                            if (black && (reel == null || !reel.Held || reel.Noun.Name != "reel")) { fell |= Unhold(r, "its in-point names [" + into + "], which is not a held reel"); break; }
                        }
                        if (black && place.Kind != "turn") { fell |= Unhold(r, "black stands inside [a turn], between pieces"); break; }
                        if (place.Kind == "turn")
                        {
                            if (lane.Length > 0 || time != null) { fell |= Unhold(r, "a piece in turn takes its lane and time from [" + place.Name + "]"); break; }
                            var list = Of(place.Name);
                            if (!Members(list).Contains(name)) { fell |= Unhold(r, "stands inside [" + place.Name + "] but is not one of its turns"); break; }
                            lane = list.Place.Groups["lane"].Value.ToLowerInvariant();
                        }
                        else
                        {
                            if (lane.Length == 0) { fell |= Unhold(r, "a piece standing in the film needs a lane"); break; }
                            if (time == null) { fell |= Unhold(r, "a piece standing in the film needs a time: while [a turn]"); break; }
                        }
                        if (black)
                        {
                            if (lane != "picture") fell |= Unhold(r, "black is a picture; the sound lane has no word for silence yet");
                            break;
                        }
                        string kind = material.Noun.Name;
                        if (lane == "picture" && kind != "reel") { fell |= Unhold(r, "the picture lane shows reels; [" + First(r, "material").Name + "] is a voice"); break; }
                        if (lane == "sound" && kind != "voice") { fell |= Unhold(r, "the sound lane plays voices; [" + First(r, "material").Name + "] is a reel"); break; }
                        if (Ease(r, "fade-in", "in", fps) + Ease(r, "fade-out", "out", fps) > len) fell |= Unhold(r, "its easing is longer than the piece");
                        break;
                    }
                    case "cut":
                    {
                        var t = new List<string>();
                        foreach (var f in r.Refs) if (f.Word == "time") t.Add(f.Name);
                        string a = t[0], b = t[1];
                        var pa = First(Of(a), "place"); var pb = First(Of(b), "place");
                        if (pa.Kind != "turn" || pb.Kind != "turn" || pa.Name != pb.Name)
                        { fell |= Unhold(r, "[" + a + "] and [" + b + "] are not in one turn: a cut is an edge between pieces in turn"); break; }
                        var members = Members(Of(pa.Name));
                        int ia = members.IndexOf(a), ib = members.IndexOf(b);
                        if (ia < 0 || ib != ia + 1) { fell |= Unhold(r, "[" + b + "] does not follow [" + a + "] in [" + pa.Name + "]"); break; }
                        string edge = a + "|" + b;
                        if (edges.ContainsKey(edge)) { fell |= Unhold(r, "the cut between [" + a + "] and [" + b + "] is already [" + edges[edge] + "]"); break; }
                        edges[edge] = name;
                        long d = CutWords.Frames(r.Place, "d", fps);
                        if (r.Head.Groups["plain"].Success)
                        {
                            if (d >= 0) fell |= Unhold(r, "a plain cut has no width; only a dissolve is as wide as it lasts");
                            break;
                        }
                        if (d < 0) { fell |= Unhold(r, "a dissolve needs a width: between [" + a + "] and [" + b + "], half a second wide"); break; }
                        if (d == 0) { fell |= Unhold(r, "a dissolve lasts longer than no time"); break; }
                        if (d > Len(Of(a), fps)) { fell |= Unhold(r, "the dissolve is longer than [" + a + "]"); break; }
                        if (d > Len(Of(b), fps)) { fell |= Unhold(r, "the dissolve is longer than [" + b + "]"); break; }
                        if (Of(a).Mods.ContainsKey("fade-out")) { fell |= Unhold(r, "[" + a + "] already eases out; the dissolve would say it twice"); break; }
                        if (Of(b).Mods.ContainsKey("fade-in")) { fell |= Unhold(r, "[" + b + "] already eases in; the dissolve would say it twice"); break; }
                        break;
                    }
                }
            }
            // A piece standing while a turn does not outlast it.
            if (!fell)
                foreach (var pair in Readings)
                {
                    Reading r = pair.Value;
                    if (!r.Held || r.Noun.Name != "piece") continue;
                    var time = First(r, "time");
                    if (time == null) continue;
                    if (Len(r, fps) > TurnLength(Of(time.Name), fps))
                        fell |= Unhold(r, "outlasts [" + time.Name + "]");
                }
            return fell;
        }

        // Where each member of a turn starts: where the last ended, less the dissolve between them.
        Dictionary<string, long> Starts(Reading turn, double fps, out long end)
        {
            var starts = new Dictionary<string, long>();
            long t = 0; end = 0; string last = null;
            foreach (var m in Members(turn))
            {
                if (last != null) t -= Overlap(last, m, fps);
                starts[m] = t;
                t += Len(Of(m), fps);
                end = Math.Max(end, t);
                last = m;
            }
            return starts;
        }

        long TurnLength(Reading turn, double fps) { long end; Starts(turn, fps, out end); return end; }

        void Build(string baseDirectory)
        {
            var p = Project; double fps = Fps();
            p.Name = FieldParser.NameOf(field);
            var kept = p.Kept = new CutKept();
            foreach (var pair in Readings)
            {
                Reading r = pair.Value; Intention it = pair.Key;
                if (!r.Held) continue;
                string name = Clause.NameOf(it);
                switch (r.Noun.Name)
                {
                    case "film": kept.Film = name; break;
                    case "turn": kept.Turns[r.Place.Groups["lane"].Value.ToLowerInvariant()] = new[] { name, it.Result ?? "" }; break;
                    case "state":
                        if (Keeping.IsCopy(r)) kept.Copies.Add(new[] { name, it.Result ?? "", r.Place.Groups["path"].Value, Keeping.Where(r, field) });
                        else kept.Keeping = new[] { name, it.Result ?? "" };
                        break;
                    case "cut":
                    {
                        var t = new List<string>();
                        foreach (var f in r.Refs) if (f.Word == "time") t.Add(f.Name);
                        kept.Cuts[t[0] + "|" + t[1]] = new[] { name, it.Result ?? "", r.Head.Groups["plain"].Success ? "plain" : "dissolve" };
                        break;
                    }
                    case "piece":
                    {
                        var time = First(r, "time");
                        if (time != null) kept.While[name] = time.Name;
                        break;
                    }
                }
            }
            foreach (var pair in Readings)
            {
                Reading r = pair.Value; Intention it = pair.Key;
                if (!r.Held) continue;
                string name = Clause.NameOf(it);
                if (r.Noun.Name == "film")
                {
                    p.Note = it.Result ?? "";
                    if (r.Mods.ContainsKey("size")) { p.Width = int.Parse(r.Mods["size"].Groups["w"].Value); p.Height = int.Parse(r.Mods["size"].Groups["h"].Value); }
                    if (r.Mods.ContainsKey("rate"))
                    {
                        p.FpsNum = int.Parse(r.Mods["rate"].Groups["fn"].Value);
                        p.FpsDen = r.Mods["rate"].Groups["fd"].Success ? int.Parse(r.Mods["rate"].Groups["fd"].Value) : 1;
                    }
                    if (r.Mods.ContainsKey("sound")) p.AudioRate = int.Parse(r.Mods["sound"].Groups["ar"].Value);
                }
                else if (r.Noun.Name == "reel" || r.Noun.Name == "voice")
                {
                    string path = r.Head.Groups["path"].Value;
                    if (!Path.IsPathRooted(path) && !string.IsNullOrEmpty(baseDirectory)) path = Path.Combine(baseDirectory, path);
                    p.Assets.Add(new CutAsset { Id = name, Path = Path.GetFullPath(path), Kind = r.Noun.Name == "reel" ? "video" : "audio", Note = it.Result ?? "" });
                }
            }
            // Turns lay their pieces end to end, in the list's order; a dissolve at a cut
            // overlaps the two pieces and eases one out as the other eases in.
            var starts = new Dictionary<string, long>();
            var easeIn = new Dictionary<string, long>(); var easeOut = new Dictionary<string, long>();
            foreach (var pair in Readings)
            {
                Reading r = pair.Value;
                if (!r.Held || r.Noun.Name != "turn") continue;
                long end;
                starts[Clause.NameOf(pair.Key)] = 0;
                foreach (var s in Starts(r, fps, out end)) starts[s.Key] = s.Value;
                string last = null;
                foreach (var m in Members(r))
                {
                    if (last != null) { long d = Overlap(last, m, fps); if (d > 0) { easeOut[last] = d; easeIn[m] = d; } }
                    last = m;
                }
            }
            foreach (var pair in Readings)
            {
                Reading r = pair.Value; Intention it = pair.Key;
                if (!r.Held || r.Noun.Name != "piece") continue;
                if (r.Head.Groups["black"].Success) continue;   // black: nothing shown there, a gap of its length
                string name = Clause.NameOf(it);
                var place = First(r, "place"); var time = First(r, "time");
                string lane = place.Kind == "turn" ? Of(place.Name).Place.Groups["lane"].Value : r.Place.Groups["lane"].Value;
                var c = new CutClip
                {
                    Id = name, AssetId = First(r, "material").Name,
                    TrackId = TrackFor(lane.ToLowerInvariant()),
                    Start = place.Kind == "turn" ? starts[name] : starts[time.Name],
                    In = r.Place.Groups["into"].Success ? Math.Max(0, CutWords.Frames(r.Place, "into", fps)) : 0, Length = Len(r, fps),
                    FadeIn = easeIn.ContainsKey(name) ? easeIn[name] : Ease(r, "fade-in", "in", fps),
                    FadeOut = easeOut.ContainsKey(name) ? easeOut[name] : Ease(r, "fade-out", "out", fps),
                    Gain = r.Mods.ContainsKey("gain") ? double.Parse(r.Mods["gain"].Groups["gain"].Value, CultureInfo.InvariantCulture) / 100 : 1,
                    Note = it.Result ?? ""
                };
                p.Clips.Add(c);
            }
            p.Clips.Sort((x, y) => x.TrackId == y.TrackId ? x.Start.CompareTo(y.Start) : string.CompareOrdinal(x.TrackId, y.TrackId));
        }

        // ---- freezing: the state of the film, written again as this field ----

        static string Word(long frames, double fps)
        {
            if (frames == (long)Math.Round(fps)) return "a second";
            if (frames == (long)Math.Round(fps / 2) && frames > 0) return "half a second";
            for (long n = 2; n <= frames; n++)
            {
                long f = (long)Math.Round(n * fps);
                if (f == frames) return n + " seconds";
                if (f > frames) break;
            }
            // Seconds with up to three decimals when they say the length exactly; frames otherwise.
            string d = (frames / fps).ToString("0.###", CultureInfo.InvariantCulture);
            if (frames > 0 && d.Contains(".") && (long)Math.Round(double.Parse(d, CultureInfo.InvariantCulture) * fps) == frames) return d + " seconds";
            return frames == 1 ? "1 frame" : frames + " frames";
        }

        static string Result(string note, string name, string fallback)
        {
            if (!string.IsNullOrEmpty(note) && Clause.NameOf(new Intention { Result = note }) == name) return note;
            return "[" + name + "] — " + (string.IsNullOrEmpty(note) ? fallback : note);
        }

        static bool Sayable(string id) { return Regex.IsMatch(id ?? "", @"^[a-z0-9_-]+$"); }

        /// <summary>The film as prose, or null with the reason prose cannot say it yet.
        /// The text is read back before it is returned: a freeze that would not reopen as the
        /// same film is refused, never written.</summary>
        public static string Freeze(CutProject p, string directory, out string why)
        {
            why = null;
            var kept = p.Kept ?? new CutKept();
            double fps = (double)p.FpsNum / p.FpsDen;
            var used = new HashSet<string>();
            Func<string, string, string> claim = delegate(string want, string fallback)
            {
                string n = want ?? fallback;
                if (used.Contains(n)) { n = fallback; int i = 2; while (used.Contains(n)) n = fallback + "-" + i++; }
                used.Add(n); return n;
            };
            if (p.Promises.Count > 0) { why = "a promise has no prose yet"; return null; }
            foreach (var a in p.Assets)
            {
                if (!Sayable(a.Id)) { why = "the name “" + a.Id + "” is not one prose can say ([a-z0-9_-])"; return null; }
                if (a.Kind != "video" && a.Kind != "audio") { why = "[" + a.Id + "] is " + (a.Kind == "image" ? "an image" : a.Kind) + "; prose has reels and voices only"; return null; }
                used.Add(a.Id);
            }
            foreach (var t in p.Tracks)
            {
                if (t.Id != "v1" && t.Id != "a1") { why = "the lane “" + t.Id + "” has no prose yet (only one picture and one sound lane)"; return null; }
                if (t.Muted) { why = "a muted lane has no prose yet"; return null; }
            }
            foreach (var c in p.Clips)
            {
                if (!Sayable(c.Id)) { why = "the name “" + c.Id + "” is not one prose can say ([a-z0-9_-])"; return null; }
                if (used.Contains(c.Id)) { why = "[" + c.Id + "] names two things"; return null; }
                used.Add(c.Id);
                if (string.IsNullOrEmpty(c.AssetId)) { why = "[" + c.Id + "] is a title; prose has no titles yet"; return null; }
                if (c.Opacity != 1 || c.X != 0 || c.Y != 0 || c.Scale != 1) { why = "[" + c.Id + "] is moved, scaled or faded in place; prose has no words for that yet"; return null; }
                if (!string.IsNullOrEmpty(c.LinkId)) { why = "[" + c.Id + "] is linked to another piece; prose has no link yet"; return null; }
                if (c.Length <= 0) { why = "[" + c.Id + "] lasts no time"; return null; }
            }
            string film = claim(kept.Film, "film");
            var lanes = new[] { "picture", "sound" };
            var laneTurn = new Dictionary<string, string>();
            var turnBlocks = new List<string>(); var pieceBlocks = new List<string>(); var cutBlocks = new List<string>();
            // Pass 1: names of the turns, so a piece in one lane may stand while the other's.
            var byLane = new Dictionary<string, List<CutClip>>();
            foreach (var lane in lanes)
            {
                string track = lane == "picture" ? "v1" : "a1";
                var clips = p.Clips.FindAll(c => c.TrackId == track);
                clips.Sort((x, y) => x.Start.CompareTo(y.Start));
                byLane[lane] = clips;
            }
            var standing = new Dictionary<string, string>();   // lane -> the turn its single piece stands while
            foreach (var lane in lanes)
            {
                var clips = byLane[lane];
                if (clips.Count == 0) continue;
                string other = lane == "picture" ? "sound" : "picture";
                string w;
                if (clips.Count == 1 && clips[0].Start == 0 && kept.While.TryGetValue(clips[0].Id, out w)
                    && kept.Turns.ContainsKey(other) && kept.Turns[other][0] == w && byLane[other].Count > 0) { standing[lane] = w; continue; }
                var t = kept.Turns.ContainsKey(lane) ? kept.Turns[lane] : null;
                laneTurn[lane] = claim(t == null ? null : t[0], lane == "picture" ? "reels" : "voices");
            }
            foreach (var lane in lanes)
            {
                var clips = byLane[lane];
                if (clips.Count == 0) continue;
                string kind = lane == "picture" ? "video" : "audio";
                foreach (var c in clips)
                {
                    var a = p.Assets.Find(x => x.Id == c.AssetId);
                    if (a == null || a.Kind != kind) { why = "[" + c.Id + "] plays [" + c.AssetId + "] in the " + lane + " lane, which takes " + (kind == "video" ? "reels" : "voices"); return null; }
                }
                if (standing.ContainsKey(lane))
                {
                    var c = clips[0];
                    pieceBlocks.Add(Block("inside [" + film + "], the " + lane + " lane, while [" + laneTurn[lane == "picture" ? "sound" : "picture"] + "]" + Into(c, fps),
                        Piece(c, c.FadeIn, c.FadeOut, fps), Result(c.Note, c.Id, "a piece")));
                    continue;
                }
                string turn = laneTurn[lane];
                var ins = new Dictionary<string, long>(); var outs = new Dictionary<string, long>();
                foreach (var c in clips) { ins[c.Id] = c.FadeIn; outs[c.Id] = c.FadeOut; }
                // A gap in the picture lane is black of its length; the sound lane has no word for silence yet.
                var blackBefore = new Dictionary<string, long>();
                if (clips[0].Start != 0)
                {
                    if (lane != "picture") { why = "[" + clips[0].Id + "] starts " + Word(clips[0].Start, fps) + " in; the sound lane has no word for silence yet"; return null; }
                    blackBefore[clips[0].Id] = clips[0].Start;
                }
                for (int i = 1; i < clips.Count; i++)
                {
                    CutClip x = clips[i - 1], y = clips[i];
                    long overlap = x.Start + x.Length - y.Start;
                    string[] k; kept.Cuts.TryGetValue(x.Id + "|" + y.Id, out k);
                    if (overlap < 0)
                    {
                        if (lane != "picture") { why = "a gap of " + Word(-overlap, fps) + " between [" + x.Id + "] and [" + y.Id + "]; the sound lane has no word for silence yet"; return null; }
                        blackBefore[y.Id] = -overlap;
                        continue;
                    }
                    if (overlap > 0)
                    {
                        if (x.FadeOut != overlap || y.FadeIn != overlap) { why = "[" + x.Id + "] and [" + y.Id + "] overlap by " + Word(overlap, fps) + " without dissolving into each other"; return null; }
                        outs[x.Id] = 0; ins[y.Id] = 0;
                        cutBlocks.Add(Block("between [" + x.Id + "] and [" + y.Id + "], " + Word(overlap, fps) + " wide", "a dissolve",
                            Result(k == null ? null : k[1], claim(k == null ? null : k[0], x.Id + "-to-" + y.Id), "the cut: [" + x.Id + "] giving way to [" + y.Id + "]")));
                    }
                    else if (k != null && k[2] == "plain")
                        cutBlocks.Add(Block("between [" + x.Id + "] and [" + y.Id + "]", "a plain cut", Result(k[1], claim(k[0], x.Id + "-to-" + y.Id), "the cut")));
                }
                var names = new List<string>();
                foreach (var c in clips)
                {
                    long gap;
                    if (blackBefore.TryGetValue(c.Id, out gap))
                    {
                        string b = claim(null, "black");
                        names.Add("[" + b + "]");
                        pieceBlocks.Add(Block("inside [" + turn + "]", "black for " + Word(gap, fps), Result(null, b, "black, nothing shown")));
                    }
                    names.Add("[" + c.Id + "]");
                    pieceBlocks.Add(Block("inside [" + turn + "]" + Into(c, fps), Piece(c, ins[c.Id], outs[c.Id], fps), Result(c.Note, c.Id, "a piece")));
                }
                var tk = kept.Turns.ContainsKey(lane) ? kept.Turns[lane] : null;
                turnBlocks.Add(Block("inside [" + film + "], the " + lane + " lane", string.Join(", ", names.ToArray()) + ", in turn",
                    Result(tk == null ? null : tk[1], turn, "the " + lane + " lane, in turn")));
            }
            var sb = new StringBuilder();
            sb.Append("field: ").Append(string.IsNullOrEmpty(p.Name) ? "cut" : p.Name).Append("\r\n");
            sb.Append(Block("the workspace", "a film, " + p.Width + " by " + p.Height + ", " + p.FpsNum + (p.FpsDen != 1 ? "/" + p.FpsDen : "") +
                " frames a second, sound at " + p.AudioRate + " a second", Result(p.Note, film, "the picture and sound together")));
            foreach (var a in p.Assets)
                sb.Append(Block("the shelf", (a.Kind == "video" ? "a reel" : "a voice") + " from \"" + CutField.RelativePath(directory, a.Path) + "\"",
                    Result(a.Note, a.Id, "on the shelf")));
            foreach (var b in turnBlocks) sb.Append(b);
            foreach (var b in pieceBlocks) sb.Append(b);
            foreach (var b in cutBlocks) sb.Append(b);
            if (kept.Keeping != null)
                sb.Append(Block("the project", "the state of [" + film + "]", Result(kept.Keeping[1], claim(kept.Keeping[0], "kept"), "the state of the app, frozen into this field")));
            foreach (var c in kept.Copies)
                sb.Append(Block("a field at \"" + c[2] + "\"", "the state of [" + film + "]", Result(c[1], claim(c[0], "copy"), "a duplicate")));
            string text = sb.ToString();
            // Read it back. The freeze holds only if it reopens as the same film.
            var back = new CutProse(FieldParser.ParseLines(text.Split(new[] { "\r\n" }, StringSplitOptions.None), Path.Combine(directory, "frozen.trio")), directory, false);
            foreach (var pair in back.Readings)
                if (!pair.Value.Held) { why = "read back, “" + Clause.NameOf(pair.Key) + "” does not hold: " + pair.Value.Why; return null; }
            if (back.Readings.Count != CountBlocks(text)) { why = "read back, not every intention is read"; return null; }
            why = Differ(p, back.Project);
            return why == null ? text : null;
        }

        static int CountBlocks(string text) { return Regex.Matches(text, @"^there:", RegexOptions.Multiline).Count; }

        static string Block(string there, string that, string result)
        {
            return "\r\nthere:   " + there + "\r\nthat:    " + that + "\r\nresult:  " + result + "\r\n";
        }

        // A piece's in-point, said as a time place: ", 4 seconds into [a]".
        static string Into(CutClip c, double fps)
        {
            return c.In == 0 ? "" : ", " + Word(c.In, fps) + " into [" + c.AssetId + "]";
        }

        static string Piece(CutClip c, long fadeIn, long fadeOut, double fps)
        {
            var s = new StringBuilder("[" + c.AssetId + "] for " + Word(c.Length, fps));
            if (c.Gain != 1) s.Append(", at ").Append((c.Gain * 100).ToString("0.######", CultureInfo.InvariantCulture)).Append(" percent");
            if (fadeIn > 0) s.Append(", easing in over ").Append(Word(fadeIn, fps));
            if (fadeOut > 0) s.Append(", easing out over ").Append(Word(fadeOut, fps));
            return s.ToString();
        }

        /// <summary>Null when two films are the same film; otherwise the first difference, named.</summary>
        public static string Differ(CutProject a, CutProject b)
        {
            if (a.Width != b.Width || a.Height != b.Height) return "the size differs";
            if (a.FpsNum * b.FpsDen != b.FpsNum * a.FpsDen) return "the rate differs";
            if (a.AudioRate != b.AudioRate) return "the sound rate differs";
            if (a.Assets.Count != b.Assets.Count) return "the shelf differs";
            foreach (var x in a.Assets)
            {
                var y = b.Assets.Find(z => z.Id == x.Id);
                if (y == null || y.Kind != x.Kind || !string.Equals(Path.GetFullPath(x.Path), Path.GetFullPath(y.Path), StringComparison.OrdinalIgnoreCase))
                    return "[" + x.Id + "] differs on the shelf";
            }
            if (a.Clips.Count != b.Clips.Count) return "the number of pieces differs";
            foreach (var x in a.Clips)
            {
                var y = b.Clips.Find(z => z.Id == x.Id);
                if (y == null) return "[" + x.Id + "] is missing";
                if (y.TrackId != x.TrackId || y.AssetId != x.AssetId || y.Start != x.Start || y.In != x.In || y.Length != x.Length
                    || y.FadeIn != x.FadeIn || y.FadeOut != x.FadeOut || Math.Abs(y.Gain - x.Gain) > 1e-9)
                    return "[" + x.Id + "] differs: start " + x.Start + "/" + y.Start + ", length " + x.Length + "/" + y.Length + ", fades " + x.FadeIn + "-" + x.FadeOut + "/" + y.FadeIn + "-" + y.FadeOut + ", gain " + x.Gain + "/" + y.Gain;
            }
            return null;
        }

        string TrackFor(string lane)
        {
            string id = lane == "picture" ? "v1" : "a1";
            foreach (var t in Project.Tracks) if (t.Id == id) return id;
            Project.Tracks.Add(new CutTrack { Id = id, Kind = lane == "picture" ? "video" : "audio", Order = 0 });
            return id;
        }
    }

    // What a prose field says that the film's numbers do not: names and words of the turns, the
    // cuts and the keeping, and which piece stands while which turn. Read once; never edited.
    public sealed class CutKept
    {
        public string Film;
        public Dictionary<string, string[]> Turns = new Dictionary<string, string[]>();  // lane -> name, result
        public Dictionary<string, string[]> Cuts = new Dictionary<string, string[]>();   // "a|b" -> name, result, plain|dissolve
        public Dictionary<string, string> While = new Dictionary<string, string>();      // piece -> turn it stands while
        public string[] Keeping;                                                         // name, result; null: the field does not keep itself
        public List<string[]> Copies = new List<string[]>();                             // name, result, path as written, full path
    }
}
