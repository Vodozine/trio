using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Trio
{
    // Mother's definitions, the harbour register and native ships on Windows.
    // docs/HARBOUR-NATIVE-AGREEMENT.md; decided with the user 2026-12-09:
    //  - an environment is a definition Mother holds, reached as [mother.name];
    //  - a ship's identity is its SHA-256, its name is given by the user's Keep,
    //    and fields reach it as [harbour.name];
    //  - a ship reads "literal text" (held) or [name] (named, not held yet).
    // Windows Mother holds environments and the numeric/text values of Bindings.cs
    // (the same vocabulary metal's Mother holds); displays are refused by name.

    sealed class EnvironmentSpec
    {
        public long WorkingBytes;
        static readonly Regex That = new Regex(@"\Aan environment with ([0-9]{1,10}) bytes of working memory\z", RegexOptions.IgnoreCase);
        public static bool Claims(Intention it)
        { return !SpeciesBase.Outside(it) && it.That.Trim().StartsWith("an environment", StringComparison.OrdinalIgnoreCase); }
        public static EnvironmentSpec Read(Intention it, out string why)
        {
            why = null;
            if (!string.Equals(it.There.Trim(), "the harbour", StringComparison.OrdinalIgnoreCase)) { why = "an environment stands in the harbour"; return null; }
            var m = That.Match(it.That.Trim());
            long n;
            if (!m.Success || !long.TryParse(m.Groups[1].Value, out n)) { why = "unread words in the environment"; return null; }
            if (n <= 0) { why = "working memory must be at least one byte"; return null; }
            return new EnvironmentSpec { WorkingBytes = n };
        }
    }

    // `"text", through [harbour.ship]` or `[clip], through [harbour.ship]`, standing inside
    // [mother.room]; a clip's time stands in the there: `, at N ms` or `, at [playhead]`.
    sealed class ShipSpec
    {
        public string Environment, Ship, Literal, ReadsName, Playhead;
        public long AtMs;
        static readonly Regex Place = new Regex(@"\Ainside \[mother\.(?<room>[a-z0-9-]+)\](?:, at (?<when>.*))?\z", RegexOptions.IgnoreCase);
        static readonly Regex That = new Regex("\\A(?:\"(?<lit>[ -!#-~]*)\"|\\[(?<ref>[a-z0-9.-]+)\\]), through \\[harbour\\.(?<ship>[a-z0-9-]+)\\]\\z", RegexOptions.IgnoreCase);
        static readonly Regex When = new Regex(@"\A(?:(?<ms>[0-9]{1,10}) ms|\[(?<head>[a-z0-9_-]+)\])\z", RegexOptions.IgnoreCase);
        public static bool Claims(Intention it)
        { return !SpeciesBase.Outside(it) && it.That.IndexOf(", through [harbour.", StringComparison.OrdinalIgnoreCase) >= 0; }
        public static ShipSpec Read(Intention it, out string why)
        {
            why = null;
            var t = That.Match(it.That.Trim());
            if (!t.Success) { why = "unread words after the ship"; return null; }
            var p = Place.Match(it.There.Trim());
            if (!p.Success) { why = "a ship stands inside an environment Mother holds: inside [mother.name]"; return null; }
            var s = new ShipSpec { Environment = p.Groups["room"].Value.ToLowerInvariant(), Ship = t.Groups["ship"].Value.ToLowerInvariant() };
            if (t.Groups["lit"].Success)
            {
                if (p.Groups["when"].Success) { why = "a time stands with a clip, not with words"; return null; }
                s.Literal = t.Groups["lit"].Value;
                return s;
            }
            s.ReadsName = t.Groups["ref"].Value.ToLowerInvariant();
            if (p.Groups["when"].Success)
            {
                var w = When.Match(p.Groups["when"].Value);
                if (!w.Success) { why = "a ship's time is , at N ms or , at [playhead]"; return null; }
                if (w.Groups["ms"].Success) s.AtMs = long.Parse(w.Groups["ms"].Value);
                else s.Playhead = w.Groups["head"].Value.ToLowerInvariant();
            }
            return s;
        }
    }

    // A clip is material in the store, named by a field: `a clip "sample.avi"` in the store.
    // Its bytes are read by a ship; Trio itself never parses a container or a codec.
    sealed class ClipSpec
    {
        public string File;
        static readonly Regex That = new Regex("\\Aa clip \"(?<f>[a-z0-9][a-z0-9._-]{0,30})\"\\z", RegexOptions.IgnoreCase);
        public static bool Claims(Intention it)
        { return !SpeciesBase.Outside(it) && it.That.Trim().StartsWith("a clip", StringComparison.OrdinalIgnoreCase); }
        public static ClipSpec Read(Intention it, out string why)
        {
            why = null;
            var m = That.Match(it.That.Trim());
            if (!m.Success) { why = "a clip is named by its file in the store: a clip \"name.avi\""; return null; }
            if (!string.Equals(it.There.Trim(), "the store", StringComparison.OrdinalIgnoreCase)) { why = "a clip stands in the store"; return null; }
            return new ClipSpec { File = m.Groups["f"].Value };
        }
    }

    // Result names, without brackets, lower-case; "[x] — prose" keeps only x.
    static class ResultName
    {
        public static string Of(Intention it)
        {
            var m = Regex.Match(it.Result.Trim(), @"\A\[([^\]]+)\]");
            return m.Success ? m.Groups[1].Value.Trim().ToLowerInvariant() : null;
        }
        public static bool Reserved(string name) { return name != null && (name.StartsWith("mother.") || name.StartsWith("harbour.")); }
    }

    // Mother's definition scope on Windows: one installed source in store/mother.
    static class MotherScope
    {
        static string Dir { get { return Path.Combine(TrioPaths.Store, "mother"); } }
        static string SourceFile { get { return Path.Combine(Dir, "definitions.trio"); } }
        static string GenerationFile { get { return Path.Combine(Dir, "generation"); } }

        public static int Generation
        { get { int g; return File.Exists(GenerationFile) && int.TryParse(File.ReadAllText(GenerationFile).Trim(), out g) ? g : 0; } }

        // Validates the whole candidate; only a fully valid one replaces the active source.
        public static string Install(string candidatePath, out string refusal)
        {
            refusal = Validate(candidatePath);
            if (refusal != null) return null;
            Directory.CreateDirectory(Dir);
            string tmp = SourceFile + ".new";
            File.WriteAllText(tmp, File.ReadAllText(candidatePath), new UTF8Encoding(false));
            if (File.Exists(SourceFile)) File.Delete(SourceFile);
            File.Move(tmp, SourceFile);
            int g = Generation + 1;
            File.WriteAllText(GenerationFile, g.ToString());
            return "Mother holds " + Definitions().Count + " definition(s), generation " + g;
        }

        static string Validate(string path)
        {
            if (!File.Exists(path)) return "no field at " + path;
            List<Intention> field;
            try { field = FieldParser.Parse(path); } catch (Exception e) { return "unreadable field: " + e.Message; }
            if (field.Count == 0) return "a definition field must hold at least one intention";
            var seen = new HashSet<string>();
            foreach (var it in field)
            {
                string name = ResultName.Of(it);
                if (name == null) return "every definition needs a [name] result";
                if (ResultName.Reserved(name)) return "[" + name + "]: mother. and harbour. are reserved for references";
                if (!seen.Add(name)) return "[" + name + "] is defined twice";
                if (SpeciesBase.Outside(it)) return "[" + name + "]: outside intentions are not definitions";
                string why;
                if (EnvironmentSpec.Claims(it))
                {
                    if (EnvironmentSpec.Read(it, out why) == null) return "[" + name + "]: " + why;
                    continue;
                }
                Binding b;
                try { b = Binding.Parse(it.That); } catch (BindingRefusal r) { return "[" + name + "]: " + r.Message; }
                if (b == null) return "[" + name + "]: Mother holds environments and numeric or text values; no noun begins with “" + it.That.Trim() + "”";
                if (!b.IsValue) return "[" + name + "]: shared definitions must be numeric or text values, with no displays or app effects";
            }
            // Every value must settle inside Mother alone: no [mother.x] inside Mother, no cycles, no missing names.
            var graph = new ValueGraph(field, null);
            graph.Settle(DateTime.Now);
            for (int i = 0; i < field.Count; i++)
                if (!EnvironmentSpec.Claims(field[i]) && !graph.Holds(i))
                    return "[" + ResultName.Of(field[i]) + "]: shared definitions contain unheld intentions (" + graph.Why(i) + ")";
            return null;
        }

        // Mother's number/text definitions, settled from one time snapshot; null when none are installed.
        public static ValueGraph Values(DateTime now)
        {
            if (!File.Exists(SourceFile)) return null;
            var g = new ValueGraph(FieldParser.Parse(SourceFile), null);
            g.Settle(now);
            return g;
        }

        public static Dictionary<string, EnvironmentSpec> Definitions()
        {
            var all = new Dictionary<string, EnvironmentSpec>();
            if (!File.Exists(SourceFile)) return all;
            foreach (var it in FieldParser.Parse(SourceFile))
            {
                string why; var env = EnvironmentSpec.Read(it, out why);
                string name = ResultName.Of(it);
                if (env != null && name != null) all[name] = env;
            }
            return all;
        }
    }

    // The harbour register: names the user's Keep gave, mapped to SHA-256 identities.
    static class HarbourRegister
    {
        public static string Dir { get { return Path.Combine(TrioPaths.Store, "harbour"); } }
        public static string Kept(string name)
        {
            string keep = Path.Combine(Dir, "keep.ships");
            if (!File.Exists(keep)) return null;
            foreach (string line in File.ReadAllLines(keep))
            {
                var w = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length == 2 && w[0].Equals(name, StringComparison.OrdinalIgnoreCase)) return w[1];
            }
            return null;
        }
        public static byte[] Cargo(string name)
        {
            string p = Path.Combine(Dir, name + ".trioshp");
            return File.Exists(p) ? File.ReadAllBytes(p) : null;
        }
    }

    // Ships, clips and environments of one field, shared by every species that holds them.
    // A ship through which "literal" passes gets those bytes; [clip] at N ms gives the
    // request "TRIOREQ1" + u64 N, then the clip's bytes from the store.
    sealed class HarbourDeck
    {
        public sealed class Slot
        {
            public Intention It; public ShipSpec Spec; public string Error; public byte[] Output; public int Yields, Calls; public long Granted;
            public byte[] Clip;   // the clip it reads, kept so a playhead can move it
            internal NativeShip Ship; internal EnvironmentSpec Env;
        }
        sealed class Clip { public Intention It; public ClipSpec Spec; public string Error; public byte[] Bytes; }
        readonly List<Intention> field;
        public readonly List<Slot> Slots = new List<Slot>();
        readonly List<Clip> clips = new List<Clip>();
        readonly Dictionary<Intention, string> refused = new Dictionary<Intention, string>();
        bool prepared;
        // A name that stands for another clip (a list stands for the clip chosen in it).
        public Func<string, string> Resolve;
        string Stands(string name) { return Resolve != null ? Resolve(name) : name; }

        public static bool Claims(Intention it) { return ShipSpec.Claims(it) || EnvironmentSpec.Claims(it) || ClipSpec.Claims(it); }

        public HarbourDeck(List<Intention> source, bool claimAll)
        {
            field = source;
            foreach (var it in field)
            {
                if (SpeciesBase.Outside(it)) continue;
                string why;
                if (EnvironmentSpec.Claims(it)) refused[it] = "environments are defined in Mother: Trio.exe --define <field>";
                else if (ShipSpec.Claims(it)) { var spec = ShipSpec.Read(it, out why); Slots.Add(new Slot { It = it, Spec = spec, Error = why }); }
                else if (ClipSpec.Claims(it)) { var spec = ClipSpec.Read(it, out why); clips.Add(new Clip { It = it, Spec = spec, Error = why }); }
                else if (claimAll) refused[it] = "no noun begins with “" + it.That.Trim() + "”";
            }
        }

        public bool Owns(Intention it) { return refused.ContainsKey(it) || Slots.Exists(s => s.It == it) || clips.Exists(c => c.It == it); }

        public void Prepare()
        {
            if (prepared) return; prepared = true;
            foreach (var c in clips)
            {
                if (c.Error != null) continue;
                string path = TrioPaths.StoreFile(c.Spec.File);
                if (!File.Exists(path)) { c.Error = "no clip \"" + c.Spec.File + "\" in the store"; continue; }
                c.Bytes = File.ReadAllBytes(path);
            }
            var env = MotherScope.Definitions();
            foreach (var s in Slots)
            {
                if (s.Error != null) continue;
                if (s.Spec.ReadsName != null)
                {
                    string reads = Stands(s.Spec.ReadsName);
                    var named = clips.FindAll(c => ResultName.Of(c.It) == reads);
                    if (named.Count != 1) { s.Error = "its material [" + s.Spec.ReadsName + "] " + (named.Count == 0 ? "names no clip in this field" : "is named twice"); continue; }
                    if (named[0].Bytes == null) { s.Error = "its material [" + s.Spec.ReadsName + "] is not held"; continue; }
                    s.Clip = named[0].Bytes;
                }
                EnvironmentSpec e;
                if (!env.TryGetValue(s.Spec.Environment, out e)) { s.Error = "Mother holds no [" + s.Spec.Environment + "]"; continue; }
                string kept = HarbourRegister.Kept(s.Spec.Ship);
                if (kept == null) { s.Error = "the Keep names no ship [harbour." + s.Spec.Ship + "]"; continue; }
                byte[] cargo = HarbourRegister.Cargo(s.Spec.Ship);
                if (cargo == null) { s.Error = "[harbour." + s.Spec.Ship + "] is named in the Keep but its cargo is not docked"; continue; }
                s.Granted = e.WorkingBytes; s.Env = e;
                try { s.Ship = NativeShip.Read(cargo, kept); }
                catch (NativeRefusal r) { s.Error = r.Reason; continue; }
                s.Error = Sail(s, s.Spec.AtMs);
            }
        }

        // One run of a slot's ship: literal input, or the clip read at a time. Null when it ran.
        public string Sail(Slot s, long atMs)
        {
            byte[] input; int outputCap;
            if (s.Clip != null)
            {
                input = new byte[16 + s.Clip.Length];
                Encoding.ASCII.GetBytes("TRIOREQ1").CopyTo(input, 0);
                BitConverter.GetBytes(atMs).CopyTo(input, 8);
                s.Clip.CopyTo(input, 16);
                outputCap = FrameBitmap.MaxBytes;
            }
            else { input = Encoding.ASCII.GetBytes(s.Spec.Literal); outputCap = 4096; }
            try
            {
                var o = NativeRun.Run(s.Ship, new NativeGrant((ulong)s.Env.WorkingBytes, 65536, 1 << 20), input, Math.Max(1, input.Length), 1UL << 30, outputCap);
                s.Output = o.Output; s.Yields = o.Yields; s.Calls = o.Calls;
                return null;
            }
            catch (NativeRefusal r) { s.Output = null; return r.Reason; }
        }

        // A reference the deck cannot see (a playhead) refuses the ship before it sails.
        public void Refuse(Slot s, string why) { if (s.Error == null) s.Error = why; }

        public byte[] ClipBytes(string name)
        {
            Prepare();
            name = Stands(name);
            var named = clips.FindAll(c => ResultName.Of(c.It) == name);
            return named.Count == 1 ? named[0].Bytes : null;
        }
        // Whether the store gave this clip's bytes (asked while preparing, so it prepares nothing).
        public bool Loaded(string name) { return clips.Exists(c => ResultName.Of(c.It) == name && c.Bytes != null); }
        public string FileOf(string name) { var c = clips.Find(x => ResultName.Of(x.It) == name && x.Spec != null); return c == null ? null : c.Spec.File; }
        // Another clip for a slot whose ship is already read: it sails at the start of that clip.
        public string Choose(Slot s, byte[] clip)
        {
            if (s.Ship == null || s.Env == null) return s.Error;
            s.Clip = clip;
            s.Error = Sail(s, 0);
            return s.Error;
        }
        public bool IsClip(string name) { return clips.Exists(c => ResultName.Of(c.It) == name && c.Spec != null); }

        public string Why(Intention it)
        {
            Prepare();
            string w; if (refused.TryGetValue(it, out w)) return w;
            foreach (var s in Slots) if (s.It == it) return s.Error;
            foreach (var c in clips) if (c.It == it) return c.Error;
            return null;
        }

        public bool Holds(Intention it)
        {
            Prepare();
            foreach (var s in Slots) if (s.It == it) return s.Error == null && s.Output != null;
            foreach (var c in clips) if (c.It == it) return c.Error == null && c.Bytes != null;
            return false;
        }

        public Slot ShipNamed(string name) { return Slots.Find(s => ResultName.Of(s.It) == name); }

        // How the strip names a ship's output: four bytes as hex, anything longer by size.
        public string Shown(Slot s)
        {
            if (s.Output == null) return null;
            return s.Output.Length <= 8 ? BitConverter.ToString(s.Output).Replace("-", "").ToLowerInvariant() : s.Output.Length + " bytes";
        }
    }

    sealed class HarbourSpecies : ISpecies
    {
        readonly HarbourDeck deck;
        public static bool IsHarbour(List<Intention> f) { return f.Exists(HarbourDeck.Claims); }
        public HarbourSpecies(List<Intention> source) { deck = new HarbourDeck(source, true); }
        public void Prepare() { deck.Prepare(); }
        public string Why(Intention it) { return deck.Why(it); }
        public string Output(Intention it)
        {
            deck.Prepare();
            foreach (var s in deck.Slots) if (s.It == it) return deck.Shown(s);
            return null;
        }
        public string Name
        {
            get
            {
                deck.Prepare();
                var parts = new List<string>();
                foreach (var s in deck.Slots)
                    if (s.Output != null) parts.Add("[" + (ResultName.Of(s.It) ?? "?") + "] = " + deck.Shown(s) + " in " + s.Granted + " bytes of working memory");
                return "harbour (native ships, trusted and cooperative)" + (parts.Count > 0 ? ": " + string.Join("; ", parts.ToArray()) : "");
            }
        }
        public bool Claims(List<Intention> source) { return IsHarbour(source); }
        public bool Holds(Intention it) { return deck.Holds(it); }
        public Control Build()
        {
            deck.Prepare();
            var box = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 11f), BackColor = Theme.Back, ForeColor = Color.White };
            var sb = new StringBuilder();
            foreach (var s in deck.Slots)
                sb.Append("[" + (ResultName.Of(s.It) ?? "?") + "]  " + (s.Output != null ? deck.Shown(s) : "refused: " + s.Error) + "\r\n");
            box.Text = sb.ToString();
            return box;
        }
    }
}
