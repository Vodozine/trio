using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace Trio
{
    // Windows port of metal/src/bindings.rs: a small, bounded value graph.
    // Same clause spellings, limits (16 intentions, 16 parts, 96 bytes, padding 0..8,
    // 16 passes) and refusal wording as metal, so both substrates confess alike.
    //   the clock         | the hour of day / the minute of hour / the second of minute
    //   the field itself  | text of [n], padded to N digits   |  text joining [a] ":" [b]
    //   pixels, at x,y, size s | [text], in <ink>
    // [mother.name] resolves only into Mother's installed definitions; no fallback.

    enum BindingKind { Hour, Minute, Second, Digits, Join, Show }

    sealed class Binding
    {
        public const int Max = 16, TextMax = 96;
        public BindingKind Kind;
        public string Source;      // Digits / Show
        public int Width;          // Digits
        public string Parts;       // Join
        public string Ink;         // Show
        public int X, Y, Scale;    // Show place

        public bool IsValue { get { return Kind != BindingKind.Show; } }

        // Returns null when the clause is not a binding at all; throws BindingRefusal when it is one but malformed.
        public static Binding Parse(string s)
        {
            s = s.Trim();
            if (s.Equals("the hour of day", StringComparison.OrdinalIgnoreCase)) return new Binding { Kind = BindingKind.Hour };
            if (s.Equals("the minute of hour", StringComparison.OrdinalIgnoreCase)) return new Binding { Kind = BindingKind.Minute };
            if (s.Equals("the second of minute", StringComparison.OrdinalIgnoreCase)) return new Binding { Kind = BindingKind.Second };
            if (s.StartsWith("text of ", StringComparison.Ordinal))
            {
                string rest; string name = Reference(s.Substring(8), out rest);
                if (name == null) throw new BindingRefusal("text of needs one [numeric result]");
                int width = 0;
                if (rest.Length > 0)
                {
                    if (!rest.StartsWith(", padded to ") || !rest.EndsWith(" digits") || !int.TryParse(rest.Substring(12, rest.Length - 19), out width) || width < 0 || width > 8)
                        throw new BindingRefusal("digit padding must be 0 to 8 digits");
                }
                return new Binding { Kind = BindingKind.Digits, Source = name, Width = width };
            }
            if (s.StartsWith("text joining ", StringComparison.Ordinal))
            {
                string parts = s.Substring(13), rest = parts.Trim();
                if (rest.Length == 0) throw new BindingRefusal("text joining needs at least one part");
                int count = 0;
                while (rest.Length > 0)
                {
                    string tail; bool literal; Token(rest, out tail, out literal);
                    if (++count > Max) throw new BindingRefusal("text joining exceeds 16 parts");
                    if (tail.Length > 0 && !char.IsWhiteSpace(tail[0])) throw new BindingRefusal("text parts need whitespace between them");
                    rest = tail.TrimStart();
                }
                return new Binding { Kind = BindingKind.Join, Parts = parts };
            }
            if (s.StartsWith("[") && s.Contains(", in "))
            {
                string rest; string name = Reference(s, out rest);
                if (name == null) throw new BindingRefusal("invalid displayed result reference");
                if (!rest.StartsWith(", in ") || !KnownInk(rest.Substring(5))) throw new BindingRefusal("a displayed result needs ', in <named ink>'");
                return new Binding { Kind = BindingKind.Show, Source = name, Ink = rest.Substring(5).ToLowerInvariant() };
            }
            return null;
        }

        static readonly string[] Inks = { "midnight", "purple", "gold", "teal", "coral", "pink", "blue", "white", "black", "gray", "grey", "green", "yellow", "red" };
        static bool KnownInk(string s) { foreach (var i in Inks) if (i.Equals(s, StringComparison.OrdinalIgnoreCase)) return true; return false; }

        // The place a binding needs; false when it stands in the wrong place.
        public bool Place(string there)
        {
            there = there.Trim();
            if (Kind == BindingKind.Hour || Kind == BindingKind.Minute || Kind == BindingKind.Second) return there.Equals("the clock", StringComparison.OrdinalIgnoreCase);
            if (Kind != BindingKind.Show) return there.Equals("the field itself", StringComparison.OrdinalIgnoreCase);
            if (!there.StartsWith("pixels, at ")) return false;
            string body = there.Substring(11);
            int sz = body.IndexOf(", size ", StringComparison.Ordinal); if (sz < 0) return false;
            string[] xy = body.Substring(0, sz).Split(',');
            int x, y, scale;
            if (xy.Length != 2 || !int.TryParse(xy[0], out x) || !int.TryParse(xy[1], out y) || !int.TryParse(body.Substring(sz + 7), out scale)) return false;
            if (x < 0 || y < 0 || x > 100 || y > 100 || scale < 1 || scale > 8) return false;
            X = x; Y = y; Scale = scale; return true;
        }

        public static string Reference(string s, out string rest)
        {
            rest = null;
            if (!s.StartsWith("[")) return null;
            int end = s.IndexOf(']'); if (end < 0) return null;
            string name = s.Substring(1, end - 1);
            string local = name.StartsWith("mother.") ? name.Substring(7) : name;
            if (local.Length == 0) return null;
            foreach (char c in local) if (!(c < 128 && (char.IsLetterOrDigit(c) || c == '-' || c == '_'))) return null;
            rest = s.Substring(end + 1);
            return name;
        }

        // One join token: a [reference] or a "literal". Returns the reference name or the literal text.
        public static string Token(string s, out string tail, out bool literal)
        {
            literal = false;
            if (s.StartsWith("["))
            {
                string name = Reference(s, out tail);
                if (name == null) throw new BindingRefusal("invalid result reference");
                return name;
            }
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end < 0) throw new BindingRefusal("unclosed text literal");
                string lit = s.Substring(1, end - 1);
                foreach (char c in lit) if (c < 32 || c > 126) throw new BindingRefusal("text literals currently hold printable ASCII only");
                tail = s.Substring(end + 1); literal = true; return lit;
            }
            throw new BindingRefusal("text joining needs quoted text or [named] values");
        }
    }

    sealed class BindingRefusal : Exception { public BindingRefusal(string why) : base(why) { } }

    // A settled graph: values (int or string) and named errors, per intention.
    sealed class ValueGraph
    {
        public readonly List<Intention> Field;
        public readonly Binding[] Nodes;
        public readonly string[] Unread;     // reader refusals (not a binding, malformed, wrong place)
        public readonly object[] Values;
        public readonly string[] Errors;
        readonly ValueGraph shared;

        public ValueGraph(List<Intention> field, ValueGraph sharedScope)
        {
            Field = field; shared = sharedScope;
            int n = field.Count;
            Nodes = new Binding[n]; Unread = new string[n]; Values = new object[n]; Errors = new string[n];
            var names = new Dictionary<string, int>();
            for (int i = 0; i < n; i++)
            {
                var it = field[i];
                if (SpeciesBase.Outside(it)) continue;
                try
                {
                    var b = Binding.Parse(it.That);
                    if (b == null) { Unread[i] = "no noun begins with “" + it.That.Trim() + "”"; continue; }
                    if (!b.Place(it.There)) { Unread[i] = "this binding stands in the wrong place"; continue; }
                    Nodes[i] = b;
                }
                catch (BindingRefusal r) { Unread[i] = r.Message; continue; }
                string name = ResultName.Of(field[i]);
                if (name == null) { Unread[i] = "a binding needs a result name"; Nodes[i] = null; continue; }
                if (name.StartsWith("mother.")) { Unread[i] = "mother. is reserved for shared references, not local result names"; Nodes[i] = null; continue; }
                int prior; if (names.TryGetValue(name, out prior)) { Unread[i] = "duplicate result name"; if (Nodes[prior] != null) { Unread[prior] = "duplicate result name"; Nodes[prior] = null; } Nodes[i] = null; continue; }
                names[name] = i;
            }
            if (n > Binding.Max) for (int i = 0; i < n; i++) if (Nodes[i] != null) { Nodes[i] = null; Unread[i] = "this reader holds at most 16 intentions per field"; }
        }

        // All nodes settle from one time snapshot, at most 16 passes; forward references work.
        public void Settle(DateTime now)
        {
            for (int i = 0; i < Values.Length; i++) { Values[i] = null; Errors[i] = null; }
            for (int pass = 0; pass < Binding.Max; pass++)
            {
                bool changed = false;
                for (int i = 0; i < Nodes.Length; i++)
                {
                    if (Nodes[i] == null || Values[i] != null || Errors[i] != null) continue;
                    try { object v = Evaluate(Nodes[i], now); if (v != null) { Values[i] = v; changed = true; } }
                    catch (BindingRefusal r) { Errors[i] = r.Message; changed = true; }
                }
                if (!changed) break;
            }
            for (int i = 0; i < Nodes.Length; i++)
                if (Nodes[i] != null && Values[i] == null && Errors[i] == null) Errors[i] = "binding is cyclic or depends on an unsettled result";
        }

        // null = not settled yet.
        object Resolve(string name, out bool pending)
        {
            pending = false;
            if (name.StartsWith("mother."))
            {
                int j = shared == null ? -1 : shared.IndexOf(name.Substring(7));
                if (j < 0 || shared.Values[j] == null) throw new BindingRefusal("Mother's named definition is missing or not held");
                return shared.Values[j];
            }
            int found = -1, count = 0;
            for (int i = 0; i < Field.Count; i++) { string r = ResultName.Of(Field[i]); if (r != null && r.Equals(name, StringComparison.OrdinalIgnoreCase)) { found = i; count++; } }
            if (count == 0) throw new BindingRefusal("binding refers to a missing result");
            if (count > 1) throw new BindingRefusal("binding refers to a duplicate result name");
            if (Nodes[found] == null || !Nodes[found].IsValue) throw new BindingRefusal(Nodes[found] == null ? "binding depends on an unheld result" : "binding needs a numeric or text result");
            if (Errors[found] != null) throw new BindingRefusal("binding depends on an unheld result");
            if (Values[found] == null) { pending = true; return null; }
            return Values[found];
        }

        public int IndexOf(string name)
        {
            for (int i = 0; i < Field.Count; i++) { string r = ResultName.Of(Field[i]); if (r != null && r.Equals(name, StringComparison.OrdinalIgnoreCase)) return i; }
            return -1;
        }

        object Evaluate(Binding b, DateTime now)
        {
            bool pending;
            switch (b.Kind)
            {
                case BindingKind.Hour: return now.Hour;
                case BindingKind.Minute: return now.Minute;
                case BindingKind.Second: return now.Second;
                case BindingKind.Digits:
                {
                    object v = Resolve(b.Source, out pending); if (pending) return null;
                    if (!(v is int)) throw new BindingRefusal("digit formatting needs a numeric result");
                    return ((int)v).ToString().PadLeft(b.Width, '0');
                }
                case BindingKind.Join:
                {
                    var sb = new StringBuilder(); string rest = b.Parts.Trim();
                    while (rest.Length > 0)
                    {
                        string tail; bool literal; string tok = Binding.Token(rest, out tail, out literal);
                        string piece = tok;
                        if (!literal)
                        {
                            object v = Resolve(tok, out pending); if (pending) return null;
                            if (!(v is string)) throw new BindingRefusal("text joining needs text; format numeric results first");
                            piece = (string)v;
                        }
                        if (sb.Length + piece.Length > Binding.TextMax) throw new BindingRefusal("composed text exceeds 96 bytes");
                        sb.Append(piece); rest = tail.TrimStart();
                    }
                    return sb.ToString();
                }
                default:
                {
                    object v = Resolve(b.Source, out pending); if (pending) return null;
                    if (!(v is string)) throw new BindingRefusal("display needs a text result");
                    return v;
                }
            }
        }

        public bool Holds(int i) { return Nodes[i] != null && Errors[i] == null && Values[i] != null; }
        public string Why(int i) { return Unread[i] ?? Errors[i]; }
    }

    sealed class BindingsSpecies : ISpecies
    {
        readonly List<Intention> field;
        readonly ValueGraph graph;
        public static bool IsBindings(List<Intention> f)
        {
            foreach (var it in f)
            {
                if (SpeciesBase.Outside(it)) continue;
                try { if (Binding.Parse(it.That) != null) return true; } catch (BindingRefusal) { }   // only a clause that reads as a binding claims the field ("[a], [b], in turn" is cut grammar)
            }
            return false;
        }
        public BindingsSpecies(List<Intention> source)
        {
            field = source;
            var now = DateTime.Now;   // one snapshot for Mother's values and this field's
            graph = new ValueGraph(field, MotherScope.Values(now));
            graph.Settle(now);
        }
        public string Name
        {
            get
            {
                var shown = new List<string>();
                for (int i = 0; i < field.Count; i++)
                    if (graph.Holds(i) && graph.Nodes[i].Kind == BindingKind.Show) shown.Add("[" + ResultName.Of(field[i]) + "] “" + graph.Values[i] + "”");
                return "values and text" + (shown.Count > 0 ? ": " + string.Join(", ", shown.ToArray()) : "");
            }
        }
        public bool Claims(List<Intention> f) { return IsBindings(f); }
        public bool Holds(Intention it) { int i = field.IndexOf(it); return i >= 0 && graph.Holds(i); }
        public string Why(Intention it) { int i = field.IndexOf(it); return i >= 0 ? graph.Why(i) : null; }
        public string ValueOf(string name) { int i = graph.IndexOf(name); return i >= 0 && graph.Values[i] != null ? graph.Values[i].ToString() : null; }
        public Control Build() { return new BindingsPanel(field); }
    }

    sealed class BindingsPanel : Panel
    {
        readonly List<Intention> field;
        readonly Timer tick = new Timer { Interval = 250 };
        public BindingsPanel(List<Intention> source)
        {
            field = source; DoubleBuffered = true; ResizeRedraw = true; BackColor = Theme.Back;
            tick.Tick += delegate { Invalidate(); }; tick.Start();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var now = DateTime.Now;
            var graph = new ValueGraph(field, MotherScope.Values(now));
            graph.Settle(now);
            for (int i = 0; i < field.Count; i++)
            {
                if (!graph.Holds(i) || graph.Nodes[i].Kind != BindingKind.Show) continue;
                var b = graph.Nodes[i];
                using (var font = new Font("Consolas", 16f * b.Scale, GraphicsUnit.Pixel))
                using (var ink = new SolidBrush(Inks.Of(b.Ink)))
                    e.Graphics.DrawString((string)graph.Values[i], font, ink, ClientSize.Width * b.X / 100f, ClientSize.Height * b.Y / 100f);
            }
        }
        protected override void Dispose(bool disposing) { if (disposing) tick.Dispose(); base.Dispose(disposing); }
    }
}
