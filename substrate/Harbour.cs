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

    sealed class ShipSpec
    {
        public string Environment, Ship, Literal, ReadsName;
        static readonly Regex Place = new Regex(@"\Ainside \[mother\.([a-z0-9-]+)\]\z", RegexOptions.IgnoreCase);
        static readonly Regex That = new Regex("\\A\\[harbour\\.([a-z0-9-]+)\\] reading (?:\"(?<lit>[ -!#-~]*)\"|\\[(?<ref>[a-z0-9.-]+)\\])\\z", RegexOptions.IgnoreCase);
        public static bool Claims(Intention it)
        { return !SpeciesBase.Outside(it) && it.That.Trim().StartsWith("[harbour.", StringComparison.OrdinalIgnoreCase); }
        public static ShipSpec Read(Intention it, out string why)
        {
            why = null;
            var t = That.Match(it.That.Trim());
            if (!t.Success) { why = "unread words after the ship"; return null; }
            var p = Place.Match(it.There.Trim());
            if (!p.Success) { why = "a ship stands inside an environment Mother holds: inside [mother.name]"; return null; }
            var s = new ShipSpec { Environment = p.Groups[1].Value.ToLowerInvariant(), Ship = t.Groups[1].Value.ToLowerInvariant() };
            if (t.Groups["lit"].Success) s.Literal = t.Groups["lit"].Value; else s.ReadsName = t.Groups["ref"].Value;
            return s;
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

    sealed class HarbourSpecies : ISpecies
    {
        sealed class Slot { public Intention It; public ShipSpec Spec; public string Error; public byte[] Output; public int Yields; public long Granted; }
        readonly List<Intention> field;
        readonly List<Slot> slots = new List<Slot>();
        readonly Dictionary<Intention, string> refused = new Dictionary<Intention, string>();
        bool prepared;

        public static bool IsHarbour(List<Intention> f) { return f.Exists(ShipSpec.Claims) || f.Exists(EnvironmentSpec.Claims); }

        public HarbourSpecies(List<Intention> source)
        {
            field = source;
            foreach (var it in field)
            {
                if (SpeciesBase.Outside(it)) continue;
                string why;
                if (EnvironmentSpec.Claims(it)) refused[it] = "environments are defined in Mother: Trio.exe --define <field>";
                else if (ShipSpec.Claims(it))
                {
                    var spec = ShipSpec.Read(it, out why);
                    var slot = new Slot { It = it, Spec = spec, Error = why };
                    if (spec != null && spec.ReadsName != null) slot.Error = "reading a named result is not held yet; only \"literal\" input";
                    slots.Add(slot);
                }
                else refused[it] = "no noun begins with “" + it.That.Trim() + "”";
            }
        }

        public void Prepare()
        {
            if (prepared) return; prepared = true;
            var env = MotherScope.Definitions();
            foreach (var s in slots)
            {
                if (s.Error != null) continue;
                EnvironmentSpec e;
                if (!env.TryGetValue(s.Spec.Environment, out e)) { s.Error = "Mother holds no [" + s.Spec.Environment + "]"; continue; }
                string kept = HarbourRegister.Kept(s.Spec.Ship);
                if (kept == null) { s.Error = "the Keep names no ship [harbour." + s.Spec.Ship + "]"; continue; }
                byte[] cargo = HarbourRegister.Cargo(s.Spec.Ship);
                if (cargo == null) { s.Error = "[harbour." + s.Spec.Ship + "] is named in the Keep but its cargo is not docked"; continue; }
                s.Granted = e.WorkingBytes;
                try
                {
                    var ship = NativeShip.Read(cargo, kept);
                    var input = Encoding.ASCII.GetBytes(s.Spec.Literal);
                    var o = NativeRun.Run(ship, new NativeGrant((ulong)e.WorkingBytes, 65536, 1 << 20), input, Math.Max(1, input.Length), 1 << 20, 4096);
                    s.Output = o.Output; s.Yields = o.Yields;
                }
                catch (NativeRefusal r) { s.Error = r.Reason; }
            }
        }

        public string Why(Intention it)
        {
            Prepare();
            string w; if (refused.TryGetValue(it, out w)) return w;
            foreach (var s in slots) if (s.It == it) return s.Error;
            return null;
        }

        public string Output(Intention it)
        {
            Prepare();
            foreach (var s in slots) if (s.It == it && s.Output != null) return BitConverter.ToString(s.Output).Replace("-", "").ToLowerInvariant();
            return null;
        }

        public string Name
        {
            get
            {
                Prepare();
                var parts = new List<string>();
                foreach (var s in slots)
                    if (s.Output != null) parts.Add("[" + (ResultName.Of(s.It) ?? "?") + "] = " + Output(s.It) + " in " + s.Granted + " bytes of working memory");
                return "harbour (native ships, trusted and cooperative)" + (parts.Count > 0 ? ": " + string.Join("; ", parts.ToArray()) : "");
            }
        }
        public bool Claims(List<Intention> source) { return IsHarbour(source); }
        public bool Holds(Intention it)
        {
            Prepare();
            foreach (var s in slots) if (s.It == it) return s.Error == null && s.Output != null;
            return false;
        }
        public Control Build()
        {
            Prepare();
            var box = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 11f), BackColor = Theme.Back, ForeColor = Color.White };
            var sb = new StringBuilder();
            foreach (var s in slots)
                sb.Append("[" + (ResultName.Of(s.It) ?? "?") + "]  " + (s.Output != null ? Output(s.It) : "refused: " + s.Error) + "\r\n");
            box.Text = sb.ToString();
            return box;
        }
    }
}
