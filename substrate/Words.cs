// Words — the shared reader for every species whose vocabulary is declared as nouns.
//
// A that-clause is read whole: it is cut into pieces at commas and dashes.
// The FIRST piece must be a noun's head, matched completely (anchored).
// Every other piece must be one of THAT noun's own modifiers, matched completely.
// Any piece no modifier claims is "unread": the intention is unheld and the
// honesty strip names the unread words.
//
// The there-clause never summons a noun (law 2). A noun may *require* a place.
// A place may refer to other intentions' named results:
//   inside [x]          — a place in space: stands within x
//   while [x] or [y]    — a place in time: holds only during x's (or y's) span
//   after [x]           — a place in time: holds from the edge where x's span ends
// A that may name results too, in its head:
//   [x] for 3 seconds   — material: what this intention is made of (group m)
//   [x], [y], in turn   — members: a list whose result is made of results (group e)
// A reference must name exactly one intention, of a kind the noun accepts, that is held.
// A place or time that is gone takes what stands in it along.
// The result-clause never steers behaviour: it is evidence and a name only.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Trio
{
    sealed class Modifier
    {
        public string Pattern;   // whole-piece pattern
        public string Flag;      // what holding it switches on; null = how this noun always is
        public string Say;       // spoken form for confession; defaults to Pattern
        public Modifier(string pattern, string flag, string say = null) { Pattern = pattern; Flag = flag; Say = say; }
        public string Spoken { get { return !string.IsNullOrEmpty(Say) ? Say : Pattern; } }
    }

    sealed class Noun
    {
        public string Name;
        public string Head;          // whole-piece pattern for the first piece
        public string Say;           // spoken form shown in confession; defaults to Head
        public string Flag;          // switched on when the noun is held
        public Func<Match, string> HeadFlag;    // optional: a flag carrying a value from the head
        public string Place;         // optional: required there-pattern; may capture (?<s>name) and (?<t>name)...
        public string PlaceSay;      // spoken form of Place for confession; defaults to Place
        public string PlaceWhy;
        public Func<Match, string> PlaceFlag;   // optional: a flag carrying a value from the place
        public string[] InsideKinds; // nouns an (?<s>…) reference may name
        public string[] TimeKinds;   // nouns a (?<t>…) reference may name
        public string[] MaterialKinds; // nouns a (?<m>…) reference in the head may name
        public string[] MemberKinds;   // nouns an (?<e>…) reference in the head may name
        public bool Whole;           // the head is read across the whole that, commas and all (a list)
        public Func<Match, string> CheckHead;   // optional: returns a reason when the head's values cannot be held
        public Modifier[] Mods = new Modifier[0];
    }

    sealed class Ref
    {
        public string Name;          // lower-case result name, without brackets
        public string Word;          // "place", "time", "material" or "member"
        public string[] Kinds;
        public string Kind;          // the noun it resolved to
    }

    sealed class Reading
    {
        public Noun Noun;
        public List<string> Flags = new List<string>();
        public List<string> Unread = new List<string>();
        public List<Ref> Refs = new List<Ref>();
        public Match Head, Place;    // kept so a substrate can read the numbers they carry
        public Dictionary<string, Match> Mods = new Dictionary<string, Match>();   // by modifier flag
        public string Why;           // null when held
        public bool Held { get { return Why == null; } }
    }

    static class Clause
    {
        // Pieces of a that-clause: split at commas and dashes; a leading "and" joins, it does not mean.
        public static List<string> Pieces(string that)
        {
            string s = Regex.Replace(that.Replace('’', '\''), @"\s+", " ").Trim();
            var pieces = new List<string>();
            foreach (string raw in Regex.Split(s, @"\s*(?:,|—|–|\s-\s)\s*"))
            {
                string p = raw.Trim().TrimEnd('.');
                if (pieces.Count > 0 && p.StartsWith("and ", StringComparison.OrdinalIgnoreCase)) p = p.Substring(4).Trim();
                if (p.Length > 0) pieces.Add(p);
            }
            return pieces;
        }

        public static Match Whole(string text, string pattern)
        {
            return Regex.Match(text, "^(?:" + pattern + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        static string Join(string[] kinds) { return string.Join(" or ", kinds); }

        // Read one intention against a vocabulary. Null means no noun's head begins this clause.
        public static Reading Read(Intention it, Noun[] vocabulary)
        {
            List<string> pieces = Pieces(it.That);
            if (pieces.Count == 0) return null;
            string whole = string.Join(", ", pieces.ToArray());
            foreach (Noun noun in vocabulary)
            {
                Match head = Whole(noun.Whole ? whole : pieces[0], noun.Head);
                if (!head.Success) continue;

                var r = new Reading { Noun = noun, Head = head };
                foreach (Capture c in head.Groups["m"].Captures)
                    r.Refs.Add(new Ref { Name = c.Value.ToLowerInvariant(), Word = "material", Kinds = noun.MaterialKinds });
                foreach (Capture c in head.Groups["e"].Captures)
                    r.Refs.Add(new Ref { Name = c.Value.ToLowerInvariant(), Word = "member", Kinds = noun.MemberKinds });
                if (noun.Flag != null) r.Flags.Add(noun.Flag);
                if (noun.HeadFlag != null) r.Flags.Add(noun.HeadFlag(head));
                if (noun.Place != null)
                {
                    Match place = Whole(Regex.Replace(it.There, @"\s+", " ").Trim(), noun.Place);
                    if (!place.Success) { r.Why = noun.Name + ": " + noun.PlaceWhy; return r; }
                    r.Place = place;
                    if (noun.PlaceFlag != null) r.Flags.Add(noun.PlaceFlag(place));
                    foreach (Capture c in place.Groups["s"].Captures)
                        r.Refs.Add(new Ref { Name = c.Value.ToLowerInvariant(), Word = "place", Kinds = noun.InsideKinds });
                    foreach (Capture c in place.Groups["t"].Captures)
                        r.Refs.Add(new Ref { Name = c.Value.ToLowerInvariant(), Word = "time", Kinds = noun.TimeKinds });
                }
                if (noun.CheckHead != null)
                {
                    string why = noun.CheckHead(head);
                    if (why != null) { r.Why = noun.Name + ": " + why; return r; }
                }
                var seen = new HashSet<Modifier>();
                for (int i = noun.Whole ? pieces.Count : 1; i < pieces.Count; i++)
                {
                    Modifier hit = null; Match hm = null;
                    foreach (Modifier m in noun.Mods)
                    {
                        hm = Whole(pieces[i], m.Pattern);
                        if (hm.Success) { hit = m; break; }
                    }
                    if (hit == null) { r.Unread.Add(pieces[i]); continue; }
                    if (!seen.Add(hit)) { r.Unread.Add(pieces[i] + " (said twice)"); continue; }
                    if (hit.Flag != null) { r.Flags.Add(hit.Flag); r.Mods[hit.Flag] = hm; }
                }
                if (r.Unread.Count > 0)
                {
                    string mods;
                    if (noun.Mods.Length > 0)
                    {
                        var ms = new List<string>();
                        foreach (Modifier m in noun.Mods) ms.Add(m.Spoken);
                        mods = " (holds: " + string.Join("; ", ms.ToArray()) + ")";
                    }
                    else mods = " (takes no modifiers)";
                    r.Why = noun.Name + ": unread — " + string.Join("; ", r.Unread.ToArray()) + mods;
                }
                return r;
            }
            return null;
        }

        public static string Spoken(Noun noun)
        {
            return !string.IsNullOrEmpty(noun.Say) ? noun.Say : noun.Head;
        }

        public static string SpokenPlace(Noun noun)
        {
            return !string.IsNullOrEmpty(noun.PlaceSay) ? noun.PlaceSay : noun.Place;
        }

        // The nouns a vocabulary holds, in spoken form (with required place when any),
        // for the confession when no noun matches.
        public static string HeldNouns(Noun[] vocabulary)
        {
            var list = new List<string>();
            foreach (Noun n in vocabulary)
            {
                string s = Spoken(n);
                if (!string.IsNullOrEmpty(n.Place)) s += " (there: " + SpokenPlace(n) + ")";
                list.Add(s);
            }
            return "nouns held by this substrate: " + string.Join("; ", list.ToArray());
        }

        // Why no noun claimed an intention: if its opening piece starts a Whole noun, name that form;
        // otherwise say plainly that no noun begins with that piece.
        public static string WhyNoNoun(Intention it, Noun[] vocabulary)
        {
            var pieces = Pieces(it.That ?? "");
            string first = pieces.Count > 0 ? pieces[0] : "";
            if (first.Length > 0 && vocabulary != null)
            {
                foreach (Noun n in vocabulary)
                {
                    if (!n.Whole) continue;
                    string spoken = Spoken(n);
                    int cut = spoken.IndexOfAny(new[] { ',', '[' });
                    string open = (cut > 0 ? spoken.Substring(0, cut) : spoken).Trim();
                    if (open.Length > 0 && string.Equals(first, open, StringComparison.OrdinalIgnoreCase))
                    {
                        string msg = n.Name + ": expected “" + spoken + "”";
                        if (!string.IsNullOrEmpty(n.Place) &&
                            !Whole(Regex.Replace(it.There ?? "", @"\s+", " ").Trim(), n.Place).Success)
                            msg += " (there: " + SpokenPlace(n) + ")";
                        return msg;
                    }
                }
            }
            return "no noun begins with “" + first + "”";
        }

        // The name an intention's result gives it: up to a dash, one bracket pair stripped.
        public static string NameOf(Intention it)
        {
            string r = it.Result;
            int dash = r.IndexOf('—');
            if (dash < 0) dash = r.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0) r = r.Substring(0, dash);
            r = r.Trim();
            if (r.Length > 1 && r[0] == '[' && r[r.Length - 1] == ']') r = r.Substring(1, r.Length - 2).Trim();
            return r.ToLowerInvariant();
        }

        // Read the whole field, then resolve references to other results, in space and time.
        // A place or time that is gone takes what stands in it along; repeated until nothing
        // changes, so a chain falls together. Order of intentions never matters.
        // Each resolved time reference adds the flag "<noun flag>:<kind>", so the substrate
        // knows which span an intention lives in, not only that it has one.
        public static Dictionary<Intention, Reading> ReadAll(List<Intention> field, Noun[] vocabulary)
        {
            var all = new Dictionary<Intention, Reading>();
            foreach (var it in field)
            {
                if (it.There.Trim().StartsWith("outside", StringComparison.OrdinalIgnoreCase)) continue;
                var r = Read(it, vocabulary);
                if (r != null) all[it] = r;
            }
            Cascade(all, field);
            foreach (var r in all.Values)
                if (r.Held && r.Noun.Flag != null)
                    foreach (Ref f in r.Refs)
                        if (f.Word == "time") r.Flags.Add(r.Noun.Flag + ":" + f.Kind);
            return all;
        }

        // A reading that names a result which is missing, of the wrong kind or not held is
        // itself unheld; repeated until nothing changes, so a chain falls together.
        // A substrate that unholds a reading for its own reasons calls this again.
        public static void Cascade(Dictionary<Intention, Reading> all, List<Intention> field)
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var pair in all)
                {
                    Reading r = pair.Value;
                    if (!r.Held) continue;
                    foreach (Ref f in r.Refs)
                    {
                        Intention target = null; int named = 0;
                        foreach (var it in field) if (NameOf(it) == f.Name) { target = it; named++; }
                        string why = null;
                        if (named == 0) why = "its " + f.Word + " [" + f.Name + "] is named by no intention";
                        else if (named > 1) why = "its " + f.Word + " [" + f.Name + "] is named twice";
                        else if (target == pair.Key) why = "its " + f.Word + " [" + f.Name + "] is itself";
                        else if (!all.ContainsKey(target) || Array.IndexOf(f.Kinds, all[target].Noun.Name) < 0)
                            why = "its " + f.Word + " must be a " + Join(f.Kinds) + "; [" + f.Name + "] is not one";
                        else if (!all[target].Held) why = "its " + f.Word + " [" + f.Name + "] is not held";
                        if (why != null) { r.Why = r.Noun.Name + ": " + why; changed = true; break; }
                        f.Kind = all[target].Noun.Name;
                    }
                }
            }
        }
    }

    // Keeping and copying, for every species: one intention, two places.
    //   there: the project                  that: the state of [x]   result: the freezing (this field, again)
    //   there: a field at "other.trio"      that: the state of [x]   result: a duplicate, made once, then its own
    // A species supplies only what it alone knows: the words of its frozen state, and its
    // belongings (files it owns by name, which a duplicate must own too). The rules are here.
    static class Keeping
    {
        public static Noun For(params string[] kinds)
        {
            return new Noun { Name = "state", Head = @"the state of \[(?<m>[\w-]+)\]", Say = "the state of [name]", Flag = "state", MaterialKinds = kinds,
                Place = @"(?:the project|a field at ""(?<path>[^""]+\.trio)"")",
                PlaceSay = "the project | a field at \"<path>.trio\"",
                PlaceWhy = "a state is kept in the project, or in a field at \"….trio\"" };
        }

        public static bool IsCopy(Reading r) { return r.Place != null && r.Place.Groups["path"].Success; }

        // Where a duplicate stands: beside the field that asks for it. Null if the field has no place.
        public static string Where(Reading r, List<Intention> field)
        {
            string src = FieldParser.SourcePath(field);
            if (src == null) return null;
            string p = r.Place.Groups["path"].Value;
            return Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(Path.GetDirectoryName(src), p));
        }

        // The rules every keeping and copy obeys. Null when held; otherwise the reason.
        public static string Refuse(Reading r, string name, List<Intention> field, Dictionary<string, string> copies, ref int keepings)
        {
            if (!IsCopy(r)) return ++keepings > 1 ? "the project keeps the state once" : null;
            string at = Where(r, field);
            if (at == null) return "a duplicate needs the field's own place to stand beside";
            if (string.Equals(at, Path.GetFullPath(FieldParser.SourcePath(field)), StringComparison.OrdinalIgnoreCase))
                return "a duplicate in the field's own place is not a copy; that is the project";
            if (!Directory.Exists(Path.GetDirectoryName(at))) return "there is no folder for “" + r.Place.Groups["path"].Value + "”";
            if (copies.ContainsKey(at)) return "[" + copies[at] + "] already duplicates it there";
            copies[at] = name;
            return null;
        }

        // The name a duplicate's field carries: its result's name.
        public static string NameOf(Intention it) { return Clause.NameOf(it); }

        // Makes the duplicate if it does not stand yet; never writes over it or its belongings.
        public static string Make(string name, string at, string words, Dictionary<string, string> belongings)
        {
            if (File.Exists(at)) return "[" + name + "] stands already; it is its own";
            foreach (var b in belongings)
                if (File.Exists(b.Value)) return "[" + name + "] not duplicated: “" + Path.GetFileName(b.Value) + "” already stands in its place";
            foreach (var b in belongings) { string dir = Path.GetDirectoryName(b.Value); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir); File.Copy(b.Key, b.Value); }
            File.WriteAllText(at, words, new UTF8Encoding(false));
            return "[" + name + "] duplicated into " + Path.GetFileName(at) + (belongings.Count > 0 ? ", with " + belongings.Count + " belonging" + (belongings.Count == 1 ? "" : "s") : "");
        }

        public static string Block(string there, string that, string result)
        {
            return "\r\nthere:   " + there + "\r\nthat:    " + that + "\r\nresult:  " + result + "\r\n";
        }
    }

    static class Vocabulary
    {
        // Every species read as nouns shares one vocabulary, so their names can meet in one field.
        public static Noun[] All()
        {
            var all = new List<Noun>();
            all.AddRange(DaysWords.Nouns);
            all.AddRange(TapeWords.Nouns);
            all.AddRange(BraceWords.Nouns);
            all.AddRange(MetalWords.Nouns);
            return all.ToArray();
        }
    }
}
