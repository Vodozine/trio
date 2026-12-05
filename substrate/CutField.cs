// Trio cut — the field border. A cut field keeps the existing Trio shape
// (field: / there: / that: / result:) and puts the composition into that:
// clauses of whitespace-separated key=value tokens. The parser is strict:
// malformed tokens and unknown keys are rejected with their clause named,
// never silently dropped. The serializer writes a canonical field the parser
// reads back to the same composition — save and reopen lose no declared
// meaning. Paths resolve against the field's own directory, never the
// current directory, and are written back relative to the saved file.
//
// CutField takes List<Intention>, an internal Trio type, so this class stays
// internal like FieldParser; every member is public and all cut code compiles
// into the one Trio assembly, so nothing is hidden from the other owners.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Trio
{
    static class CutField
    {
        // ---- loading ----

        // Full-fidelity entry: reads the file itself (never through
        // FieldParser, which only detects species and skips where lines), so
        // global and local where sections and there-references are kept.
        // A field with no where section reads exactly as it always did.
        public static CutProject Load(string path)
        {
            if (path == null) throw new ArgumentNullException("path");
            if (!File.Exists(path))
                throw new FileNotFoundException("cut field not found: " + path, path);
            string full = Path.GetFullPath(path);
            // A film told in prose is read as nouns (CutProse.cs), not as tokens.
            var told = FieldParser.Parse(full);
            if (CutWords.Begins(told)) return new CutProse(told, Path.GetDirectoryName(full)).Project;
            string fieldName;
            List<CutBinding> globals;
            var blocks = ReadBlocks(File.ReadAllLines(full), out fieldName, out globals);
            var project = ParseBlocks(blocks, globals, Path.GetDirectoryName(full));
            if (fieldName.Length > 0) project.Name = fieldName;
            return project;
        }

        // One block of the raw field: an intention plus the where scope and
        // there-reference that belong to it.
        class RawBlock
        {
            public Intention It = new Intention();
            public List<CutBinding> Wheres = new List<CutBinding>();
            public string WhereRef = "";
        }

        // Raw line reader. Where sections are routed to their scope here;
        // every other line keeps FieldParser's exact there/that/result and
        // continuation behavior, so legacy fields parse unchanged.
        static List<RawBlock> ReadBlocks(string[] lines, out string fieldName, out List<CutBinding> globals)
        {
            fieldName = "";
            globals = new List<CutBinding>();
            var blocks = new List<RawBlock>();
            RawBlock cur = null;
            bool sawField = false, sawGlobal = false, anyWhere = false;
            int section = 0;                    // 0 outside, 1 global, 2 local
            int sectionLine = 0;
            List<CutBinding> scope = null;      // the open section's definitions
            List<CutBinding> pendingLocals = null; // a closed local section waiting for its block
            int no = 0;
            foreach (string raw in lines)
            {
                no++;
                string line = raw.Trim();
                if (line.Length == 0) continue;
                string label = "line " + no;
                if (line.Equals("end where", StringComparison.OrdinalIgnoreCase))
                {
                    if (section == 0)
                        throw new FormatException(label + ": end where without an open where section");
                    if (section == 2) pendingLocals = scope;
                    section = 0; scope = null;
                    continue;
                }
                bool openGlobal = line.Equals("where global:", StringComparison.OrdinalIgnoreCase);
                bool openLocal = line.Equals("where:", StringComparison.OrdinalIgnoreCase);
                if (openGlobal || openLocal)
                {
                    if (section != 0)
                        throw new FormatException(label + ": the where section opened at line " + sectionLine
                            + " never ends — end where is missing");
                    if (pendingLocals != null)
                        throw new FormatException(label + ": a local where section sits immediately before its block — "
                            + "the next line must be that block's there:, not another where section");
                    if (openGlobal)
                    {
                        if (sawGlobal)
                            throw new FormatException(label + ": a second where global section — globals are declared once");
                        if (blocks.Count > 0)
                            throw new FormatException(label + ": where global must come before the first intention");
                        sawGlobal = true; section = 1; scope = globals;
                    }
                    else { section = 2; scope = new List<CutBinding>(); }
                    anyWhere = true; sectionLine = no;
                    continue;
                }
                if (section != 0)
                {
                    var b = CutWhere.ParseDefinition(line, label);
                    foreach (var old in scope)
                        if (old.Name == b.Name)
                            throw new FormatException(label + ": \"" + b.Name + "\" is defined twice in this where section");
                    if (section == 2)
                        foreach (var g in globals)
                            if (g.Name == b.Name)
                                throw new FormatException(label + ": local \"" + b.Name + "\" shadows the global \""
                                    + g.Name + "\" — no silent shadowing, rename one");
                    scope.Add(b);
                    continue;
                }
                if (pendingLocals != null && !line.StartsWith("there:", StringComparison.OrdinalIgnoreCase))
                    throw new FormatException(label + ": a local where section binds the block that follows it — "
                        + "the next line must be that block's there:");
                if (line.StartsWith("field:", StringComparison.OrdinalIgnoreCase))
                {
                    if (!sawField) { sawField = true; fieldName = line.Substring(6).Trim(); }
                }
                else if (line.StartsWith("there:", StringComparison.OrdinalIgnoreCase))
                {
                    cur = new RawBlock();
                    cur.It.There = line.Substring(6).Trim();
                    if (pendingLocals != null) { cur.Wheres = pendingLocals; pendingLocals = null; }
                    blocks.Add(cur);
                }
                else if (line.StartsWith("that:", StringComparison.OrdinalIgnoreCase))
                { if (cur != null) cur.It.That = line.Substring(5).Trim(); }
                else if (line.StartsWith("result:", StringComparison.OrdinalIgnoreCase))
                { if (cur != null) cur.It.Result = line.Substring(7).Trim(); }
                else if (cur != null)
                {
                    if (cur.It.Result.Length > 0) cur.It.Result += " " + line;
                    else if (cur.It.That.Length > 0) cur.It.That += " " + line;
                    else cur.It.There += " " + line;
                }
            }
            if (section != 0)
                throw new FormatException("line " + sectionLine + ": this where section never ends — end where is missing");
            if (pendingLocals != null)
                throw new FormatException("the last local where section has no block — a local section sits "
                    + "immediately before its block's there:");
            // In a field that declares any where section, a there: whose whole
            // text is one name-shaped token must name a visible binding (own
            // locals, then globals). Multi-word prose stays legacy prose.
            if (anyWhere)
            {
                foreach (var b in blocks)
                {
                    string t = b.It.There == null ? "" : b.It.There.Trim();
                    if (t.Length == 0 || !CutWhere.IsName(t) || CutWhere.IsReserved(t)) continue;
                    bool found = false;
                    foreach (var w in b.Wheres) if (w.Name == t) { found = true; break; }
                    if (!found) foreach (var g in globals) if (g.Name == t) { found = true; break; }
                    if (!found)
                        throw new FormatException("there: " + t
                            + " — no where visible to this block defines that name (own locals, then globals)");
                    b.WhereRef = t;
                }
            }
            return blocks;
        }

        // ---- parsing intentions into a project ----

        // Legacy signature, deliberately without where support: host
        // intentions carry none. Load is the full-fidelity entry.
        public static CutProject Parse(List<Intention> intentions, string baseDirectory)
        {
            if (intentions == null) throw new ArgumentNullException("intentions");
            var blocks = new List<RawBlock>();
            foreach (var it in intentions)
            {
                var b = new RawBlock();
                b.It = it;
                blocks.Add(b);
            }
            return ParseBlocks(blocks, new List<CutBinding>(), baseDirectory);
        }

        static CutProject ParseBlocks(List<RawBlock> blocks, List<CutBinding> globals, string baseDirectory)
        {
            var p = new CutProject();
            p.GlobalWheres = globals;
            bool sawCut = false;
            int index = 0;
            foreach (var block in blocks)
            {
                var it = block.It;
                index++;
                string label = "clause " + index;
                string that = it.That == null ? "" : it.That.Trim();
                if (that.Length == 0)
                    throw new FormatException(label + ": empty that — a cut clause must state its tokens");
                var tokens = Tokenize(that, label);
                CutAsset madeAsset = null; CutTrack madeTrack = null;
                CutClip madeClip = null; CutPromise madePromise = null;
                switch (tokens.Kind)
                {
                    case "cut":
                        if (sawCut) throw new FormatException(label + ": a second cut clause — the room is declared once");
                        sawCut = true;
                        ReadCut(p, tokens, label);
                        break;
                    case "asset":
                        madeAsset = ReadAsset(tokens, baseDirectory, label);
                        p.Assets.Add(madeAsset);
                        break;
                    case "track":
                        madeTrack = ReadTrack(tokens, label);
                        p.Tracks.Add(madeTrack);
                        break;
                    case "clip":
                        madeClip = ReadClip(tokens, label);
                        p.Clips.Add(madeClip);
                        break;
                    case "promise":
                        madePromise = ReadPromise(tokens, label);
                        AddPromise(p, madePromise, label);
                        break;
                    default:
                        throw new FormatException(label + ": unknown cut vocabulary \"" + tokens.Kind +
                            "\" — rejected, not silently dropped");
                }

                // The block's own local scope and there-reference land on the
                // object this clause made; the cut clause's land on the project.
                if (madeAsset != null) { madeAsset.Wheres = block.Wheres; madeAsset.Where = block.WhereRef; }
                else if (madeTrack != null) { madeTrack.Wheres = block.Wheres; madeTrack.Where = block.WhereRef; }
                else if (madeClip != null) { madeClip.Wheres = block.Wheres; madeClip.Where = block.WhereRef; }
                else if (madePromise != null) { madePromise.Wheres = block.Wheres; madePromise.Where = block.WhereRef; }
                else { p.Wheres = block.Wheres; p.Where = block.WhereRef; }

                // The blueprint lets a result line declare a promise. Any
                // other result prose is retained on the clause's own object
                // (its Note) so it survives clone/history/save/reopen, and
                // CutModel.Validate reports it unsupported — a claim named,
                // never verified, never silently lost.
                string res = it.Result == null ? "" : it.Result.Trim();
                if (res == "promise" || res.StartsWith("promise ", StringComparison.Ordinal))
                {
                    var rt = Tokenize(res, label + " result");
                    AddPromise(p, ReadPromise(rt, label + " result"), label + " result");
                }
                else if (res.Length > 0)
                {
                    // Prose that exactly matches this serializer's own
                    // canonical naming is derivable from the model — it
                    // regenerates identically on save, so it is not a foreign
                    // claim and is not retained as one.
                    if (madeAsset != null) { if (res != CanonicalAsset(madeAsset)) madeAsset.Note = res; }
                    else if (madeTrack != null) { if (res != CanonicalTrack(madeTrack)) madeTrack.Note = res; }
                    else if (madeClip != null) { if (res != CanonicalClip(madeClip)) madeClip.Note = res; }
                    else if (madePromise != null) { if (res != CanonicalPromise(madePromise)) madePromise.Note = res; }
                    else if (res != CanonicalCut(p)) p.Note = res;
                }

                it.Held = true;
            }
            if (!sawCut)
                throw new FormatException("no cut clause — a cut field must declare the room " +
                    "(cut version=1 width=1920 height=1080 fps=30/1 audio-rate=48000)");
            return p;
        }

        static void AddPromise(CutProject p, CutPromise pr, string label)
        {
            foreach (var old in p.Promises)
                if (old.Name == pr.Name)
                    throw new FormatException(label + ": duplicate promise name \"" + pr.Name + "\"");
            p.Promises.Add(pr);
        }

        static void ReadCut(CutProject p, CutTokens t, string label)
        {
            t.Allow(label, "version", "width", "height", "fps", "audio-rate");
            long version = t.Long("version", 1, label);
            if (version != 1)
                throw new FormatException(label + ": cut version " + version + " is not held — this substrate holds version 1");
            p.Width = (int)t.Long("width", 1920, label);
            p.Height = (int)t.Long("height", 1080, label);
            p.AudioRate = (int)t.Long("audio-rate", 48000, label);
            string fps = t.Str("fps", "30/1", label);
            int num, den;
            ParseFps(fps, label, out num, out den);
            p.FpsNum = num; p.FpsDen = den;
        }

        static CutAsset ReadAsset(CutTokens t, string baseDirectory, string label)
        {
            t.Allow(label, "id", "path", "kind", "duration-frames", "has-audio");
            var a = new CutAsset();
            a.Id = t.Str("id", null, label);
            if (a.Id.Length == 0) throw new FormatException(label + ": asset id is empty");
            string path = t.Str("path", null, label);
            if (path.Length == 0) throw new FormatException(label + ": asset path is empty");
            a.Path = ResolvePath(path, baseDirectory);
            a.Kind = t.Str("kind", null, label);
            a.DurationFrames = t.Long("duration-frames", 0, label);
            a.HasAudio = t.Bool("has-audio", false, label);
            return a;
        }

        static CutTrack ReadTrack(CutTokens t, string label)
        {
            t.Allow(label, "id", "kind", "order", "muted");
            var tr = new CutTrack();
            tr.Id = t.Str("id", null, label);
            if (tr.Id.Length == 0) throw new FormatException(label + ": track id is empty");
            tr.Kind = t.Str("kind", null, label);
            tr.Order = (int)t.Long("order", 0, label);
            tr.Muted = t.Bool("muted", false, label);
            return tr;
        }

        static CutClip ReadClip(CutTokens t, string label)
        {
            t.Allow(label, "id", "track", "asset", "start", "in", "length", "fade-in", "fade-out",
                "gain", "opacity", "x", "y", "scale", "link", "text");
            var c = new CutClip();
            c.Id = t.Str("id", null, label);
            if (c.Id.Length == 0) throw new FormatException(label + ": clip id is empty");
            c.TrackId = t.Str("track", null, label);
            c.AssetId = t.Str("asset", "", label);
            c.Start = t.Long("start", 0, label);
            c.In = t.Long("in", 0, label);
            c.Length = t.Long("length", long.MinValue, label);
            if (c.Length == long.MinValue)
                throw new FormatException(label + ": clip \"" + c.Id + "\" states no length");
            c.FadeIn = t.Long("fade-in", 0, label);
            c.FadeOut = t.Long("fade-out", 0, label);
            c.Gain = t.Double("gain", 1, label);
            c.Opacity = t.Double("opacity", 1, label);
            c.X = t.Double("x", 0, label);
            c.Y = t.Double("y", 0, label);
            c.Scale = t.Double("scale", 1, label);
            c.LinkId = t.Str("link", "", label);
            c.Text = t.Str("text", "", label);
            return c;
        }

        static CutPromise ReadPromise(CutTokens t, string label)
        {
            t.Allow(label, "name", "metric", "expected", "tolerance");
            var pr = new CutPromise();
            pr.Name = t.Str("name", null, label);
            if (pr.Name.Length == 0) throw new FormatException(label + ": promise name is empty");
            pr.Metric = t.Str("metric", null, label);
            pr.Expected = t.Double("expected", double.NaN, label);
            if (double.IsNaN(pr.Expected))
                throw new FormatException(label + ": promise \"" + pr.Name + "\" states no expected value");
            pr.Tolerance = t.Double("tolerance", 0, label);
            return pr;
        }

        static void ParseFps(string s, string label, out int num, out int den)
        {
            string ns = s, ds = "1";
            int slash = s.IndexOf('/');
            if (slash >= 0) { ns = s.Substring(0, slash); ds = s.Substring(slash + 1); }
            int n, d;
            if (!int.TryParse(ns, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)
                || !int.TryParse(ds, NumberStyles.Integer, CultureInfo.InvariantCulture, out d)
                || n <= 0 || d <= 0)
                throw new FormatException(label + ": fps \"" + s + "\" is not a positive rational like 30/1");
            num = n; den = d;
        }

        static string ResolvePath(string path, string baseDirectory)
        {
            if (Path.IsPathRooted(path)) return Path.GetFullPath(path);
            if (baseDirectory == null || baseDirectory.Length == 0) return path;
            return Path.GetFullPath(Path.Combine(baseDirectory, path));
        }

        // ---- tokens ----

        class CutTokens
        {
            public string Kind = "";
            public Dictionary<string, string> Values = new Dictionary<string, string>();

            public void Allow(string label, params string[] keys)
            {
                foreach (var key in Values.Keys)
                {
                    bool known = false;
                    foreach (var k in keys) if (k == key) { known = true; break; }
                    if (!known)
                        throw new FormatException(label + ": unknown key \"" + key + "\" in " + Kind +
                            " clause — rejected, not silently dropped");
                }
            }

            public string Str(string key, string def, string label)
            {
                string v;
                if (!Values.TryGetValue(key, out v))
                {
                    if (def == null)
                        throw new FormatException(label + ": " + Kind + " clause is missing \"" + key + "\"");
                    return def;
                }
                return v;
            }

            public long Long(string key, long def, string label)
            {
                string v;
                if (!Values.TryGetValue(key, out v)) return def;
                long n;
                if (!long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    throw new FormatException(label + ": " + key + "=\"" + v + "\" is not a whole number");
                return n;
            }

            public double Double(string key, double def, string label)
            {
                string v;
                if (!Values.TryGetValue(key, out v)) return def;
                double d;
                if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                    || double.IsNaN(d) || double.IsInfinity(d))
                    throw new FormatException(label + ": " + key + "=\"" + v + "\" is not a finite number");
                return d;
            }

            public bool Bool(string key, bool def, string label)
            {
                string v;
                if (!Values.TryGetValue(key, out v)) return def;
                if (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)) return false;
                throw new FormatException(label + ": " + key + "=\"" + v + "\" is not true or false");
            }
        }

        static CutTokens Tokenize(string s, string label)
        {
            var t = new CutTokens();
            int i = 0, n = s.Length;
            while (i < n && char.IsWhiteSpace(s[i])) i++;
            int start = i;
            while (i < n && !char.IsWhiteSpace(s[i]) && s[i] != '=') i++;
            t.Kind = s.Substring(start, i - start).ToLowerInvariant();
            if (t.Kind.Length == 0)
                throw new FormatException(label + ": no leading word");
            if (i < n && s[i] == '=')
                throw new FormatException(label + ": clause must open with a bare word, not a token");

            while (true)
            {
                while (i < n && char.IsWhiteSpace(s[i])) i++;
                if (i >= n) break;
                start = i;
                while (i < n && !char.IsWhiteSpace(s[i]) && s[i] != '=') i++;
                string key = s.Substring(start, i - start);
                if (i >= n || s[i] != '=')
                    throw new FormatException(label + ": token \"" + key + "\" has no = value");
                if (key.Length == 0)
                    throw new FormatException(label + ": a token with no key before =");
                foreach (char ch in key)
                    if (!char.IsLetterOrDigit(ch) && ch != '-')
                        throw new FormatException(label + ": key \"" + key + "\" holds a character outside a-z, 0-9, -");
                i++; // past '='
                string value;
                if (i < n && s[i] == '"')
                {
                    i++;
                    var sb = new StringBuilder();
                    bool closed = false;
                    while (i < n)
                    {
                        char ch = s[i];
                        if (ch == '\\')
                        {
                            if (i + 1 >= n)
                                throw new FormatException(label + ": " + key + " ends inside an escape");
                            char e = s[i + 1];
                            if (e == '"') sb.Append('"');
                            else if (e == '\\') sb.Append('\\');
                            else if (e == 'n') sb.Append('\n');
                            else if (e == 'r') sb.Append('\r');
                            else if (e == 't') sb.Append('\t');
                            else throw new FormatException(label + ": " + key + " holds unknown escape \\" + e);
                            i += 2;
                        }
                        else if (ch == '"') { i++; closed = true; break; }
                        else { sb.Append(ch); i++; }
                    }
                    if (!closed)
                        throw new FormatException(label + ": " + key + " opens a quote it never closes");
                    value = sb.ToString();
                }
                else
                {
                    int vs = i;
                    while (i < n && !char.IsWhiteSpace(s[i])) i++;
                    value = s.Substring(vs, i - vs);
                    if (value.Length == 0)
                        throw new FormatException(label + ": " + key + "= states no value");
                }
                string keyLower = key.ToLowerInvariant();
                if (t.Values.ContainsKey(keyLower))
                    throw new FormatException(label + ": key \"" + keyLower + "\" appears twice");
                t.Values[keyLower] = value;
            }
            return t;
        }

        // ---- saving ----

        public static void Save(CutProject project, string path)
        {
            if (project == null) throw new ArgumentNullException("project");
            if (path == null) throw new ArgumentNullException("path");
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            if (dir != null && dir.Length > 0) Directory.CreateDirectory(dir);

            var sb = new StringBuilder();
            string name = project.Name == null || project.Name.Trim().Length == 0
                ? "cut" : project.Name.Trim();
            sb.Append("field: ").Append(name).Append("\r\n\r\n");

            if (project.GlobalWheres != null && project.GlobalWheres.Count > 0)
            {
                sb.Append("where global:\r\n");
                foreach (var b in project.GlobalWheres)
                    sb.Append("  ").Append(CutWhere.Definition(b)).Append("\r\n");
                sb.Append("end where\r\n\r\n");
            }

            AppendWheres(sb, project.Wheres);
            sb.Append(There(project.Where, "the cutting room"));
            sb.Append("that:    cut version=1 width=").Append(project.Width)
              .Append(" height=").Append(project.Height)
              .Append(" fps=").Append(project.FpsNum).Append('/').Append(project.FpsDen)
              .Append(" audio-rate=").Append(project.AudioRate).Append("\r\n");
            string wsNote = Prose(project.Note);
            bool promiseOnCut = wsNote.Length == 0 && project.Promises.Count > 0
                && Prose(project.Promises[0].Note).Length == 0;
            if (wsNote.Length > 0)
                sb.Append("result:  ").Append(wsNote).Append("\r\n");
            else if (promiseOnCut)
                sb.Append("result:  ").Append(PromiseTokens(project.Promises[0])).Append("\r\n");
            else
                sb.Append("result:  ").Append(CanonicalCut(project)).Append("\r\n");

            foreach (var a in project.Assets)
            {
                sb.Append("\r\n");
                AppendWheres(sb, a.Wheres);
                sb.Append(There(a.Where, "the shelf"));
                sb.Append("that:    asset id=").Append(Quote(a.Id))
                  .Append(" path=").Append(Quote(RelativePath(dir, a.Path)))
                  .Append(" kind=").Append(a.Kind);
                if (a.DurationFrames > 0) sb.Append(" duration-frames=").Append(a.DurationFrames);
                if (a.HasAudio) sb.Append(" has-audio=true");
                sb.Append("\r\n");
                string an = Prose(a.Note);
                sb.Append("result:  ").Append(an.Length > 0 ? an : CanonicalAsset(a)).Append("\r\n");
            }

            foreach (var t in project.Tracks)
            {
                sb.Append("\r\n");
                AppendWheres(sb, t.Wheres);
                sb.Append(There(t.Where, "the lanes"));
                sb.Append("that:    track id=").Append(Quote(t.Id))
                  .Append(" kind=").Append(t.Kind)
                  .Append(" order=").Append(t.Order)
                  .Append(" muted=").Append(t.Muted ? "true" : "false").Append("\r\n");
                string tn = Prose(t.Note);
                sb.Append("result:  ").Append(tn.Length > 0 ? tn : CanonicalTrack(t)).Append("\r\n");
            }

            foreach (var c in project.Clips)
            {
                sb.Append("\r\n");
                AppendWheres(sb, c.Wheres);
                sb.Append(There(c.Where, "lane " + Quote(c.TrackId)));
                sb.Append("that:    clip id=").Append(Quote(c.Id))
                  .Append(" track=").Append(Quote(c.TrackId))
                  .Append(" asset=").Append(Quote(c.AssetId))
                  .Append(" start=").Append(c.Start)
                  .Append(" in=").Append(c.In)
                  .Append(" length=").Append(c.Length)
                  .Append(" fade-in=").Append(c.FadeIn)
                  .Append(" fade-out=").Append(c.FadeOut)
                  .Append(" gain=").Append(CutModel.Fmt(c.Gain))
                  .Append(" opacity=").Append(CutModel.Fmt(c.Opacity))
                  .Append(" x=").Append(CutModel.Fmt(c.X))
                  .Append(" y=").Append(CutModel.Fmt(c.Y))
                  .Append(" scale=").Append(CutModel.Fmt(c.Scale))
                  .Append(" link=").Append(Quote(c.LinkId))
                  .Append(" text=").Append(Quote(c.Text)).Append("\r\n");
                string cn = Prose(c.Note);
                sb.Append("result:  ").Append(cn.Length > 0 ? cn : CanonicalClip(c)).Append("\r\n");
            }

            for (int i = promiseOnCut ? 1 : 0; i < project.Promises.Count; i++)
            {
                var pr = project.Promises[i];
                sb.Append("\r\n");
                AppendWheres(sb, pr.Wheres);
                sb.Append(There(pr.Where, "the promise"));
                sb.Append("that:    ").Append(PromiseTokens(pr)).Append("\r\n");
                string pn = Prose(pr.Note);
                sb.Append("result:  ").Append(pn.Length > 0 ? pn : CanonicalPromise(pr)).Append("\r\n");
            }

            // atomic: write beside the target, then swap in one motion.
            string tmp = full + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            if (File.Exists(full))
            {
                try { File.Replace(tmp, full, null); }
                catch (PlatformNotSupportedException) { File.Delete(full); File.Move(tmp, full); }
                catch (IOException) { File.Delete(full); File.Move(tmp, full); }
            }
            else File.Move(tmp, full);
        }

        // A block's local where section, written immediately before its
        // there:; nothing at all when the block declares no names.
        static void AppendWheres(StringBuilder sb, List<CutBinding> wheres)
        {
            if (wheres == null || wheres.Count == 0) return;
            sb.Append("where:\r\n");
            foreach (var b in wheres)
                sb.Append("  ").Append(CutWhere.Definition(b)).Append("\r\n");
            sb.Append("end where\r\n");
        }

        // there: the reference name when one is set, else the legacy prose.
        static string There(string whereRef, string prose)
        {
            return "there:   " + (whereRef != null && whereRef.Length > 0 ? whereRef : prose) + "\r\n";
        }

        // The serializer's own naming for each clause — derivable from the
        // model, regenerated identically on save, recognized (and not treated
        // as a foreign claim) on load.
        static string CanonicalCut(CutProject p)
        {
            return "the room — " + p.Width + "x" + p.Height + " frames and " + p.AudioRate
                + " sound, agreed before any cut";
        }

        static string CanonicalAsset(CutAsset a)
        {
            return "asset " + Quote(a.Id) + " — " + a.Kind + " on the shelf";
        }

        static string CanonicalTrack(CutTrack t)
        {
            return "lane " + Quote(t.Id) + " — " + t.Kind + ", order " + t.Order + (t.Muted ? ", muted" : "");
        }

        static string CanonicalClip(CutClip c)
        {
            return "clip " + Quote(c.Id) + " — from frame " + c.Start + " for " + c.Length
                + (c.LinkId.Length > 0 ? ", linked " + Quote(c.LinkId) : "");
        }

        static string CanonicalPromise(CutPromise pr)
        {
            return "the claim " + Quote(pr.Name) + " — answered by its check, never assumed";
        }

        // Retained prose written back as one line. A hand-set note whose exact
        // leading word is "promise" would re-parse as a promise declaration
        // (and likely fail to load), so it is set apart with a marker.
        static string Prose(string note)
        {
            if (note == null) return "";
            string s = note.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (s == "promise" || s.StartsWith("promise ", StringComparison.Ordinal))
                s = "prose — " + s;
            return s;
        }

        static string PromiseTokens(CutPromise pr)
        {
            return "promise name=" + Quote(pr.Name) + " metric=" + pr.Metric +
                " expected=" + CutModel.Fmt(pr.Expected) + " tolerance=" + CutModel.Fmt(pr.Tolerance);
        }

        static string Quote(string s)
        {
            if (s == null) s = "";
            var sb = new StringBuilder();
            sb.Append('"');
            foreach (char ch in s)
            {
                if (ch == '\\') sb.Append("\\\\");
                else if (ch == '"') sb.Append("\\\"");
                else if (ch == '\n') sb.Append("\\n");
                else if (ch == '\r') sb.Append("\\r");
                else if (ch == '\t') sb.Append("\\t");
                else sb.Append(ch);
            }
            sb.Append('"');
            return sb.ToString();
        }

        // Relative to the saved field's directory, forward slashes as the
        // examples write them; a path on another root stays absolute.
        public static string RelativePath(string fromDir, string toPath)
        {
            if (toPath == null || toPath.Length == 0) return "";
            if (!Path.IsPathRooted(toPath)) return toPath.Replace('\\', '/');
            if (fromDir == null || fromDir.Length == 0) return toPath.Replace('\\', '/');
            string from = Path.GetFullPath(fromDir).TrimEnd('\\', '/');
            string to = Path.GetFullPath(toPath);
            string[] a = from.Split('\\', '/');
            string[] b = to.Split('\\', '/');
            if (!string.Equals(a[0], b[0], StringComparison.OrdinalIgnoreCase))
                return to.Replace('\\', '/');
            int common = 0;
            while (common < a.Length && common < b.Length
                && string.Equals(a[common], b[common], StringComparison.OrdinalIgnoreCase))
                common++;
            var sb = new StringBuilder();
            for (int i = common; i < a.Length; i++) sb.Append("../");
            for (int i = common; i < b.Length; i++)
            {
                if (i > common) sb.Append('/');
                sb.Append(b[i]);
            }
            return sb.Length == 0 ? "." : sb.ToString();
        }
    }
}
