// Windows: the razor and the eraser in the lived cut grammar, with no verbs.
// tests/razor/razor-turn.trio holds whole; black is a gap of its length; an in-point is a time
// place ("N seconds into [a]"). The cut editor's own edits freeze into those words: a piece
// split by the razor keeps its in-point, a piece removed without closing the gap is black, and
// every freeze reads back as the same film.
// Compile with the substrate sources and /main:RazorTests; run from the repository root.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Trio;

static class RazorTests
{
    static int passed;
    static void Check(bool ok, string what, string detail = null)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + what + (ok || detail == null ? "" : ": " + detail));
        if (!ok) throw new Exception(what);
        passed++;
    }
    static List<Intention> Field(string text) { return FieldParser.ParseLines(text.Replace("\r\n", "\n").Split('\n'), Path.GetFullPath("tests/razor/x.trio")); }
    static CutProse Read(string text) { return new CutProse(Field(text), Path.GetFullPath("tests/razor")); }
    static string Why(string text, string name)
    {
        var f = Field(text); var p = new CutProse(f, Path.GetFullPath("tests/razor"));
        var it = f.First(i => Clause.NameOf(i) == name);
        return p.Holds(it) ? null : p.Why(it);
    }

    static int Main()
    {
        try
        {
            string paper = File.ReadAllText("tests/razor/razor-turn.trio");
            var f = Field(paper); var p = new CutProse(f, Path.GetFullPath("tests/razor"));
            Check(f.All(p.Holds), "razor-turn.trio holds whole", string.Join("; ", f.Where(i => !p.Holds(i)).Select(i => Clause.NameOf(i) + ": " + p.Why(i)).ToArray()));
            var clips = p.Project.Clips;
            Check(clips.Count == 1 && clips[0].Id == "opening" && clips[0].Start == 0 && clips[0].Length == 30 && clips[0].In == 0,
                "[opening] is a second of [a] from its start", clips.Count + " clips");
            Check(!clips.Any(c => c.Id == "rest"), "black is nothing shown: a gap, not a clip");

            string turn = paper.Replace("that:    black for 2 seconds", "that:    [a] for 2 seconds");
            var q = Read(turn).Project.Clips.Find(c => c.Id == "rest");
            Check(q != null && q.Start == 30 && q.In == 30 && q.Length == 60, "a piece 1 second into [a] starts its reel at 1 second", q == null ? "none" : q.Start + "/" + q.In + "/" + q.Length);
            Check(Why(paper.Replace("1 second into [a]", "1 second into [b]"), "rest") == "piece: its in-point names [b], which is not a held reel", "black's in-point must name a reel",
                Why(paper.Replace("1 second into [a]", "1 second into [b]"), "rest"));
            Check((Why(turn.Replace("1 second into [a]", "1 second into [film]"), "rest") ?? "").Contains("names its own reel"), "a piece's in-point names its own reel",
                Why(turn.Replace("1 second into [a]", "1 second into [film]"), "rest"));
            Check(Why(paper.Replace("there:   the hand, over [reels]\nthat:    a razor", "there:   inside [reels]\nthat:    a razor").Replace("\r\n", "\n"), "razor") == "razor: a razor stands at the hand, over [a turn]",
                "a razor stands at the hand, over a turn");
            Check(Why(paper.Replace("that:    a razor", "that:    a razor cutting [reels]"), "razor") != null, "the old razor with a verb is not read");

            // The cut editor's own edits, frozen into words and read back.
            string cut = File.ReadAllText("fields/cut-turn.trio");
            var film = new CutProse(Field(cut.Replace("../tests/cut/fixtures/", "../cut/fixtures/")), Path.GetFullPath("tests/razor")).Project;
            Check(film.Clips.Count == 3, "cut-turn.trio reads as three pieces", film.Clips.Count.ToString());
            string why;
            var split = CutEdits.Split(film, "opening", 45);
            string text = CutProse.Freeze(split, Path.GetFullPath("tests/razor"), out why);
            Check(text != null, "a piece split by the razor freezes", why);
            var second = split.Clips.First(c => c.TrackId == "v1" && c.Start == 45);
            Check(text.Contains("inside [reels], 1.5 seconds into [a]\r\nthat:    [a] for 1.5 seconds"), "its second half stands 1.5 seconds into [a]", text);
            Check(second.In == 45, "and starts its reel there");
            var removed = CutEdits.Remove(split, second.Id, false);
            text = CutProse.Freeze(removed, Path.GetFullPath("tests/razor"), out why);
            Check(text != null, "a piece removed without closing the gap freezes", why);
            Check(text.Contains("that:    black for a second") && text.Contains("[opening], [black], [closing], in turn"), "the gap is black of its length (1.5 s less the half-second dissolve), in turn", text);
            var back = Read(text);
            Check(CutProse.Differ(removed, back.Project) == null, "read back, it is the same film", CutProse.Differ(removed, back.Project));
            string lower = text.ToLowerInvariant();
            Check(!new[] { "cutting", "removing", "choosing", "playing", "stopping", "reading" }.Any(lower.Contains), "no verb in the frozen words");
            File.WriteAllText("artifacts/tmp/razor-frozen.trio", text);
        }
        catch (Exception e) { Console.WriteLine("RAZOR_WINDOWS: failed after " + passed + " (" + e.Message + ")"); return 1; }
        Console.WriteLine("RAZOR_WINDOWS: " + passed + " passed");
        return 0;
    }
}
