// Browser -- natural-prose browser species, HTML-to-blocks reader, and BrowserPanel.
// Composes Seam 1 (NetworkBorder in Border.cs) and Seam 2 (FlowSurfaceControl in FlowSurface.cs)
// without leaking HTML into FlowSurface or UI into Border.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Trio
{
    static class BrowserWords
    {
        public static readonly Noun[] Nouns = {
            new Noun {
                Name = "trail",
                Head = @"hand-holds stepping back and forward through visited pages",
                Say = "hand-holds stepping back and forward through visited pages",
                Flag = "trail",
                Place = @"above the page, at the left",
                PlaceSay = "above the page, at the left",
                PlaceWhy = "a trail stands above the page, at the left",
                Mods = new[] {
                    new Modifier(@"reloading \[(?<r>[\w-]+)\]", "reload", "reloading [crossing]")
                }
            },
            new Noun {
                Name = "address",
                Head = @"an address bar open to the hand",
                Say = "an address bar open to the hand",
                Flag = "address",
                Place = @"above the page(?:, beside \[(?<s>[\w-]+)\])?",
                PlaceSay = "above the page, beside [trail]",
                InsideKinds = new[] { "trail" },
                PlaceWhy = "an address bar stands above the page, beside [trail]",
                Mods = new[] {
                    new Modifier(@"starting at (?<url>\S+)", "start", "starting at <url>")
                }
            },
            new Noun {
                Name = "crossing",
                Head = @"an HTTP crossing for \[(?<m>[\w-]+)\]",
                Say = "an HTTP crossing for [address]",
                Flag = "crossing",
                MaterialKinds = new[] { "address" },
                Place = "the border\\s*(?:\u2014|\u2013|-)\\s*the network door",
                PlaceSay = "the border \u2014 the network door",
                PlaceWhy = "a crossing stands at the border \u2014 the network door",
                Mods = new[] {
                    new Modifier(@"carrying back status", "carry-status", "carrying back status"),
                    new Modifier(@"final address", "carry-final", "final address"),
                    new Modifier(@"content type", "carry-type", "content type"),
                    new Modifier(@"document", "carry-doc", "document")
                }
            },
            new Noun {
                Name = "page",
                Head = @"the document of \[(?<m>[\w-]+)\]",
                Say = "the document of [crossing]",
                Flag = "page",
                MaterialKinds = new[] { "crossing" },
                Place = @"the wide remain of the workspace",
                PlaceSay = "the wide remain of the workspace",
                PlaceWhy = "a page stands in the wide remain of the workspace",
                Mods = new[] {
                    new Modifier(@"laid out as headings", "headings", "laid out as headings"),
                    new Modifier(@"paragraphs", "paragraphs", "paragraphs"),
                    new Modifier(@"lists", "lists", "lists"),
                    new Modifier(@"links", "links", "links"),
                    new Modifier(@"scrollable", "scrollable", "scrollable")
                }
            },
            new Noun {
                Name = "follow",
                Head = @"open to the hand",
                Say = "open to the hand",
                Flag = "follow",
                Place = @"each link inside \[(?<s>[\w-]+)\]",
                PlaceSay = "each link inside [page]",
                InsideKinds = new[] { "page" },
                PlaceWhy = "follow stands at each link inside [page]",
                Mods = new[] {
                    new Modifier(@"a tap names its target as \[(?<r>[\w-]+)\]", "target-address", "a tap names its target as [address]")
                }
            },
            new Noun {
                Name = "confession",
                Head = @"an honest report of \[(?<m>[\w-]+)\] and every page feature this substrate cannot yet hold",
                Say = "an honest report of [crossing] and every page feature this substrate cannot yet hold",
                Flag = "confession",
                MaterialKinds = new[] { "crossing" },
                Place = @"beneath \[(?<s>[\w-]+)\]",
                PlaceSay = "beneath [page]",
                InsideKinds = new[] { "page" },
                PlaceWhy = "a confession stands beneath [page]"
            }
        };

        public static bool Begins(List<Intention> field)
        {
            if (field == null) return false;
            foreach (var it in field)
            {
                if (SpeciesBase.Outside(it)) continue;
                var pieces = Clause.Pieces(it.That ?? "");
                if (pieces.Count == 0) continue;
                string first = pieces[0];
                if (Clause.Whole(first, @"an HTTP crossing for \[[\w-]+\]").Success) return true;
                if (Clause.Whole(first, @"an address bar open to the hand").Success) return true;
                if (Clause.Whole(first, @"hand-holds stepping back and forward through visited pages").Success) return true;
            }
            return false;
        }
    }

    sealed class BrowserSpec
    {
        public string InitialUrl = "";
        public bool HasTrail;
        public bool HasReload;
        public bool HasAddress;
        public bool HasCrossing;
        public bool HasPage;
        public bool HasFollow;
        public bool HasConfession;
        public List<string> OutsideNames = new List<string>();
    }

    sealed class BrowserProse
    {
        public readonly BrowserSpec Spec = new BrowserSpec();
        public readonly Dictionary<Intention, Reading> Readings = new Dictionary<Intention, Reading>();
        readonly List<Intention> field;

        public BrowserProse(List<Intention> field)
        {
            this.field = field ?? new List<Intention>();
            foreach (var it in this.field)
            {
                if (SpeciesBase.Outside(it))
                {
                    Spec.OutsideNames.Add(it.ShortName());
                    continue;
                }
                var r = Clause.Read(it, BrowserWords.Nouns);
                if (r != null)
                {
                    AttachModifierRefs(r);
                    Readings[it] = r;
                }
            }
            Clause.Cascade(Readings, this.field);
            while (Refuse()) Clause.Cascade(Readings, this.field);
            BuildSpec();
        }

        static void AttachModifierRefs(Reading r)
        {
            if (r == null || !r.Held) return;
            Match m;
            if (r.Noun.Name == "trail" && r.Mods.TryGetValue("reload", out m))
            {
                r.Refs.Add(new Ref {
                    Name = m.Groups["r"].Value.ToLowerInvariant(),
                    Word = "target",
                    Kinds = new[] { "crossing" }
                });
            }
            else if (r.Noun.Name == "follow" && r.Mods.TryGetValue("target-address", out m))
            {
                r.Refs.Add(new Ref {
                    Name = m.Groups["r"].Value.ToLowerInvariant(),
                    Word = "target",
                    Kinds = new[] { "address" }
                });
            }
        }

        static bool Unhold(Reading r, string why)
        {
            if (!r.Held) return false;
            r.Why = r.Noun.Name + ": " + why;
            return true;
        }

        bool Refuse()
        {
            bool fell = false;
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in Readings)
            {
                Reading r = pair.Value;
                if (!r.Held) continue;
                int n;
                counts.TryGetValue(r.Noun.Name, out n);
                counts[r.Noun.Name] = n + 1;
                if (n >= 1)
                {
                    fell |= Unhold(r, "the browser holds one " + r.Noun.Name);
                    continue;
                }
                if (r.Noun.Name == "follow" && !r.Mods.ContainsKey("target-address"))
                {
                    fell |= Unhold(r, "needs what a tap does: a tap names its target as [address]");
                }
            }
            return fell;
        }

        void BuildSpec()
        {
            foreach (var pair in Readings)
            {
                Reading r = pair.Value;
                if (!r.Held) continue;
                switch (r.Noun.Name)
                {
                    case "trail":
                        Spec.HasTrail = true;
                        Spec.HasReload = r.Mods.ContainsKey("reload");
                        break;
                    case "address":
                        Spec.HasAddress = true;
                        Match startMatch;
                        if (r.Mods.TryGetValue("start", out startMatch))
                            Spec.InitialUrl = startMatch.Groups["url"].Value.Trim();
                        break;
                    case "crossing":
                        Spec.HasCrossing = true;
                        break;
                    case "page":
                        Spec.HasPage = true;
                        break;
                    case "follow":
                        Spec.HasFollow = true;
                        break;
                    case "confession":
                        Spec.HasConfession = true;
                        break;
                }
            }
        }

        public bool Holds(Intention it)
        {
            if (it == null || SpeciesBase.Outside(it)) return false;
            Reading r;
            return Readings.TryGetValue(it, out r) && r.Held;
        }

        public string Why(Intention it)
        {
            if (it == null) return "empty intention";
            if (SpeciesBase.Outside(it)) return "outside \u2014 witnessed from our side of the border, never held";
            Reading r;
            if (Readings.TryGetValue(it, out r)) return r.Why;
            return Clause.WhyNoNoun(it, BrowserWords.Nouns);
        }
    }

    sealed class BrowserSpecies : ISpecies
    {
        readonly BrowserProse prose;
        public BrowserProse Prose { get { return prose; } }
        public BrowserSpec Spec { get { return prose.Spec; } }
        public string Name { get { return "browser"; } }

        public BrowserSpecies(List<Intention> field)
        {
            prose = new BrowserProse(field);
        }

        public static bool IsBrowser(List<Intention> field)
        {
            return BrowserWords.Begins(field);
        }

        public bool Claims(List<Intention> field) { return IsBrowser(field); }
        public bool Holds(Intention it) { return prose.Holds(it); }
        public string Why(Intention it) { return prose.Why(it); }
        public Control Build() { return new BrowserPanel(prose.Spec); }
    }

    // ---- HTML-to-FlowDocument reader + honest page confession ----

    sealed class PageConfession
    {
        public int Scripts;
        public int Styles;
        public int Images;
        public int Forms;
        public int Iframes;
        public int Media;
        public int Tables;
        public int VectorCanvas;

        public int TotalUnheld
        {
            get { return Scripts + Styles + Images + Forms + Iframes + Media + Tables + VectorCanvas; }
        }

        static void AddCount(List<string> parts, int count, string singular, string plural)
        {
            if (count <= 0) return;
            parts.Add(count == 1 ? ("1 " + singular) : (count + " " + plural));
        }

        public string Summary()
        {
            var parts = new List<string>();
            AddCount(parts, Scripts, "script", "scripts");
            AddCount(parts, Styles, "style", "styles");
            AddCount(parts, Images, "image", "images");
            AddCount(parts, Forms, "form control", "form controls");
            AddCount(parts, Iframes, "iframe", "iframes");
            AddCount(parts, Media, "media element", "media elements");
            AddCount(parts, Tables, "table", "tables");
            AddCount(parts, VectorCanvas, "svg/canvas", "svg/canvas elements");
            if (parts.Count == 0) return "no unheld page features detected";
            return "unheld on this page: " + string.Join(", ", parts.ToArray());
        }
    }

    sealed class HtmlReadResult
    {
        public readonly FlowDocument Document;
        public readonly PageConfession Confession;
        public HtmlReadResult(FlowDocument document, PageConfession confession)
        {
            Document = document;
            Confession = confession;
        }
    }

    static class HtmlReader
    {
        sealed class ListFrame
        {
            public bool Ordered;
            public int Counter;
        }

        static readonly Dictionary<string, string> NamedEntities = BuildEntities();

        static Dictionary<string, string> BuildEntities()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            d["amp"] = "&"; d["lt"] = "<"; d["gt"] = ">"; d["quot"] = "\""; d["apos"] = "'";
            d["nbsp"] = " ";
            d["mdash"] = "\u2014"; d["ndash"] = "\u2013"; d["hellip"] = "\u2026";
            d["copy"] = "\u00A9"; d["reg"] = "\u00AE"; d["trade"] = "\u2122";
            d["lsquo"] = "\u2018"; d["rsquo"] = "\u2019"; d["ldquo"] = "\u201C"; d["rdquo"] = "\u201D";
            d["laquo"] = "\u00AB"; d["raquo"] = "\u00BB";
            d["bull"] = "\u2022"; d["middot"] = "\u00B7";
            d["times"] = "\u00D7"; d["divide"] = "\u00F7";
            d["euro"] = "\u20AC"; d["pound"] = "\u00A3";
            d["aacute"] = "\u00E1"; d["eth"] = "\u00F0"; d["eacute"] = "\u00E9"; d["iacute"] = "\u00ED";
            d["oacute"] = "\u00F3"; d["uacute"] = "\u00FA"; d["yacute"] = "\u00FD"; d["thorn"] = "\u00FE";
            d["aelig"] = "\u00E6"; d["ouml"] = "\u00F6";
            d["Aacute"] = "\u00C1"; d["ETH"] = "\u00D0"; d["Eacute"] = "\u00C9"; d["Iacute"] = "\u00CD";
            d["Oacute"] = "\u00D3"; d["Uacute"] = "\u00DA"; d["Yacute"] = "\u00DD"; d["THORN"] = "\u00DE";
            d["AElig"] = "\u00C6"; d["Ouml"] = "\u00D6";
            return d;
        }

        public static string DecodeEntities(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('&') < 0) return s ?? "";
            var sb = new StringBuilder(s.Length);
            int i = 0;
            while (i < s.Length)
            {
                if (s[i] == '&')
                {
                    int semi = s.IndexOf(';', i + 1);
                    if (semi > i + 1 && semi - i <= 14)
                    {
                        string token = s.Substring(i + 1, semi - i - 1);
                        string decoded = TryDecodeEntity(token);
                        if (decoded != null)
                        {
                            sb.Append(decoded);
                            i = semi + 1;
                            continue;
                        }
                    }
                }
                sb.Append(s[i]);
                i++;
            }
            return sb.ToString();
        }

        static string TryDecodeEntity(string token)
        {
            if (token.Length == 0) return null;
            if (token[0] == '#')
            {
                int code = -1;
                if (token.Length > 2 && (token[1] == 'x' || token[1] == 'X'))
                {
                    int.TryParse(token.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code);
                }
                else if (token.Length > 1)
                {
                    int.TryParse(token.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
                }
                if (code > 0 && code <= 0x10FFFF && !(code >= 0xD800 && code <= 0xDFFF))
                {
                    if (code == 0xA0) return " ";
                    return char.ConvertFromUtf32(code);
                }
                return null;
            }
            string val;
            if (NamedEntities.TryGetValue(token, out val)) return val;
            if (NamedEntities.TryGetValue(token.ToLowerInvariant(), out val)) return val;
            return null;
        }

        static string CollapseWhitespace(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            bool inWs = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f')
                {
                    if (!inWs) { sb.Append(' '); inWs = true; }
                }
                else
                {
                    sb.Append(c);
                    inWs = false;
                }
            }
            return sb.ToString();
        }

        static bool HasWord(string attrValue, string word)
        {
            if (string.IsNullOrEmpty(attrValue)) return false;
            string[] parts = attrValue.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
                if (string.Equals(parts[i], word, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static Dictionary<string, string> ParseAttributes(string raw)
        {
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(raw)) return attrs;
            int i = 0;
            int len = raw.Length;
            while (i < len)
            {
                while (i < len && (char.IsWhiteSpace(raw[i]) || raw[i] == '/')) i++;
                if (i >= len) break;
                int nameStart = i;
                while (i < len && !char.IsWhiteSpace(raw[i]) && raw[i] != '=' && raw[i] != '/' && raw[i] != '>') i++;
                if (i == nameStart) { i++; continue; }
                string name = raw.Substring(nameStart, i - nameStart).ToLowerInvariant();
                while (i < len && char.IsWhiteSpace(raw[i])) i++;
                string val = "";
                if (i < len && raw[i] == '=')
                {
                    i++;
                    while (i < len && char.IsWhiteSpace(raw[i])) i++;
                    if (i < len && (raw[i] == '"' || raw[i] == '\''))
                    {
                        char q = raw[i++];
                        int vStart = i;
                        while (i < len && raw[i] != q) i++;
                        val = DecodeEntities(raw.Substring(vStart, i - vStart));
                        if (i < len && raw[i] == q) i++;
                    }
                    else
                    {
                        int vStart = i;
                        while (i < len && !char.IsWhiteSpace(raw[i]) && raw[i] != '>') i++;
                        val = DecodeEntities(raw.Substring(vStart, i - vStart));
                    }
                }
                attrs[name] = val;
            }
            return attrs;
        }

        static int FindTagEnd(string html, int start)
        {
            char quote = '\0';
            for (int i = start; i < html.Length; i++)
            {
                char c = html[i];
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                }
                else
                {
                    if (c == '"' || c == '\'') quote = c;
                    else if (c == '>') return i;
                }
            }
            return html.Length - 1;
        }

        static int FindClosingTag(string html, int from, string tagName)
        {
            string needle = "</" + tagName;
            int pos = from;
            while (pos < html.Length)
            {
                int idx = html.IndexOf(needle, pos, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return -1;
                int after = idx + needle.Length;
                if (after >= html.Length || char.IsWhiteSpace(html[after]) || html[after] == '>')
                    return idx;
                pos = idx + 2;
            }
            return -1;
        }

        const int PictureCap = 24;

        static void EmitPicture(
            List<FlowBlock> blocks,
            PageConfession confession,
            Dictionary<string, string> attrs,
            string currentHref,
            string finalUrl,
            string idAttr,
            ref int pendingPictures)
        {
            string src = "";
            string alt = "";
            string widthRaw = "";
            string heightRaw = "";
            if (attrs != null)
            {
                string tmp;
                if (attrs.TryGetValue("src", out tmp) && tmp != null) src = tmp;
                if (attrs.TryGetValue("alt", out tmp) && tmp != null) alt = tmp;
                if (attrs.TryGetValue("width", out tmp) && tmp != null) widthRaw = tmp;
                if (attrs.TryGetValue("height", out tmp) && tmp != null) heightRaw = tmp;
            }

            var runs = new List<FlowRun>();
            if (currentHref != null)
            {
                string linkText = alt.Trim();
                if (linkText.Length == 0) linkText = "image";
                runs.Add(new FlowRun(FlowRunKind.Link, linkText, currentHref));
            }

            var block = new FlowBlock(FlowBlockKind.Picture, runs, 0, null, idAttr);
            block.PictureUrl = src;
            block.PictureAlt = alt;
            block.PictureWidthHint = PositiveIntAttr(widthRaw);
            block.PictureHeightHint = PositiveIntAttr(heightRaw);
            block.PictureBytes = null;
            block.PictureFault = null;
            block.PictureHeld = false;

            string faultText;
            bool pending;
            ClassifyPicture(src, finalUrl, pendingPictures, out faultText, out pending);
            if (pending)
            {
                pendingPictures++;
                confession.Images++;
            }
            else
            {
                block.PictureFault = faultText;
                block.PictureHeld = false;
                confession.Images++;
            }

            blocks.Add(block);
        }

        static void ClassifyPicture(string src, string finalUrl, int seen, out string faultText, out bool pending)
        {
            faultText = null;
            pending = false;
            string raw = src ?? "";
            string trimmed = raw.Trim();
            if (trimmed.Length == 0)
            {
                faultText = "empty src";
                return;
            }
            if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                faultText = "not held (data:)";
                return;
            }
            if (SrcEndsWith(trimmed, ".svg") || SrcEndsWith(trimmed, ".webp"))
            {
                faultText = "not held (svg/webp)";
                return;
            }

            string resolved;
            BorderFault fault;
            if (!NetworkBorder.TryResolveLink(finalUrl, trimmed, out resolved, out fault))
            {
                faultText = PictureFaultText(fault);
                return;
            }

            if (seen >= PictureCap)
            {
                faultText = "picture cap";
                return;
            }

            pending = true;
        }

        static bool IsVoidTag(string tag)
        {
            return tag == "area" || tag == "base" || tag == "br" || tag == "col" ||
                tag == "embed" || tag == "hr" || tag == "img" || tag == "input" ||
                tag == "link" || tag == "meta" || tag == "param" || tag == "source" ||
                tag == "track" || tag == "wbr";
        }

        static bool StyleSaysDisplayNone(string style)
        {
            if (string.IsNullOrEmpty(style)) return false;
            int i = 0;
            while (i < style.Length)
            {
                int semi = style.IndexOf(';', i);
                string decl = semi < 0 ? style.Substring(i) : style.Substring(i, semi - i);
                int colon = decl.IndexOf(':');
                if (colon > 0)
                {
                    string name = decl.Substring(0, colon).Trim();
                    string val = decl.Substring(colon + 1).Trim();
                    if (string.Equals(name, "display", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(val, "none", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                if (semi < 0) break;
                i = semi + 1;
            }
            return false;
        }

        static bool IsHiddenElement(Dictionary<string, string> attrs)
        {
            if (attrs == null) return false;
            if (attrs.ContainsKey("hidden")) return true;

            string style;
            if (attrs.TryGetValue("style", out style) && StyleSaysDisplayNone(style))
                return true;

            string aria;
            if (attrs.TryGetValue("aria-hidden", out aria) &&
                string.Equals((aria ?? "").Trim(), "true", StringComparison.OrdinalIgnoreCase))
                return true;

            string cls;
            if (!attrs.TryGetValue("class", out cls) || string.IsNullOrEmpty(cls))
                return false;

            string[] parts = cls.Split(new[] { ' ', '\t', '\r', '\n', '\f' }, StringSplitOptions.RemoveEmptyEntries);
            bool dNone = false;
            bool desktopVisible = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string tok = parts[i];
                if (string.Equals(tok, "dropdown-menu", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "modal", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "sr-only", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "visually-hidden", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "screen-reader-text", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (string.Equals(tok, "d-none", StringComparison.OrdinalIgnoreCase))
                    dNone = true;
                if (string.Equals(tok, "d-sm-block", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-sm-flex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-sm-inline", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-sm-inline-block", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-sm-inline-flex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-md-block", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-md-flex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-md-inline", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-md-inline-block", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-md-inline-flex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-lg-block", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-lg-flex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-lg-inline", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-lg-inline-block", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-lg-inline-flex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-xl-block", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-xl-flex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-xl-inline", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-xl-inline-block", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "d-xl-inline-flex", StringComparison.OrdinalIgnoreCase))
                    desktopVisible = true;
            }
            return dNone && !desktopVisible;
        }

        static bool IsLazyImageStub(Dictionary<string, string> attrs)
        {
            if (attrs == null || attrs.ContainsKey("src")) return false;
            foreach (string key in attrs.Keys)
            {
                if (key != null && key.StartsWith("data-", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        static bool IsUnheldUpfrontSrc(string src)
        {
            string raw = src ?? "";
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) return true;
            if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return true;
            if (SrcEndsWith(trimmed, ".svg") || SrcEndsWith(trimmed, ".webp")) return true;
            return false;
        }

        static string PictureFaultText(BorderFault fault)
        {
            if (fault == null) return "unresolved src";
            if (!string.IsNullOrEmpty(fault.Summary)) return fault.Summary;
            if (!string.IsNullOrEmpty(fault.Code)) return fault.Code;
            return "unresolved src";
        }

        static bool SrcEndsWith(string src, string ext)
        {
            string path = src;
            int q = path.IndexOf('?');
            if (q >= 0) path = path.Substring(0, q);
            int h = path.IndexOf('#');
            if (h >= 0) path = path.Substring(0, h);
            return path.EndsWith(ext, StringComparison.OrdinalIgnoreCase);
        }

        static int PositiveIntAttr(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return 0;
            string s = raw.Trim();
            int cut = 0;
            while (cut < s.Length && char.IsDigit(s[cut])) cut++;
            if (cut == 0) return 0;
            int n;
            if (!int.TryParse(s.Substring(0, cut), NumberStyles.None, CultureInfo.InvariantCulture, out n))
                return 0;
            return n > 0 ? n : 0;
        }

        public static HtmlReadResult Read(string html, string finalUrl)
        {
            string src = html ?? "";
            var confession = new PageConfession();
            var blocks = new List<FlowBlock>();
            string title = "";

            bool inHead = false;
            bool inPre = false;
            int strongDepth = 0;
            int emDepth = 0;
            int codeDepth = 0;
            string currentHref = null;
            int pendingPictures = 0;
            var listStack = new Stack<ListFrame>();
            var hiddenStack = new Stack<string>();
            int navDepth = 0;

            bool blockOpen = false;
            FlowBlockKind curKind = FlowBlockKind.Paragraph;
            int curIndent = 0;
            string curBullet = null;
            string curAnchor = null;
            string pendingAnchor = null;
            var curRuns = new List<FlowRun>();
            var preText = new StringBuilder();

            Action flushBlock = delegate
            {
                if (!blockOpen) return;
                if (curKind == FlowBlockKind.Preformatted)
                {
                    string txt = preText.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
                    if (txt.StartsWith("\n")) txt = txt.Substring(1);
                    if (txt.EndsWith("\n")) txt = txt.Substring(0, txt.Length - 1);
                    if (txt.Length > 0)
                    {
                        var runs = new List<FlowRun>();
                        runs.Add(new FlowRun(FlowRunKind.Code, txt, null));
                        blocks.Add(new FlowBlock(FlowBlockKind.Preformatted, runs, curIndent, null, curAnchor));
                    }
                    preText.Length = 0;
                }
                else
                {
                    if (curKind == FlowBlockKind.NavBar)
                    {
                        for (int ri = curRuns.Count - 1; ri >= 0; ri--)
                        {
                            var run = curRuns[ri];
                            string trimmed = run.Text == null ? "" : run.Text.Trim();
                            if (trimmed.Length == 0) curRuns.RemoveAt(ri);
                            else if (!string.Equals(trimmed, run.Text, StringComparison.Ordinal))
                                curRuns[ri] = new FlowRun(run.Kind, trimmed, run.Target);
                        }
                    }
                    // Trim leading/trailing whitespace across runs
                    while (curRuns.Count > 0)
                    {
                        var first = curRuns[0];
                        string t = first.Text.TrimStart(' ');
                        if (t.Length == 0) curRuns.RemoveAt(0);
                        else { curRuns[0] = new FlowRun(first.Kind, t, first.Target); break; }
                    }
                    while (curRuns.Count > 0)
                    {
                        int lastIdx = curRuns.Count - 1;
                        var last = curRuns[lastIdx];
                        string t = last.Text.TrimEnd(' ');
                        if (t.Length == 0) curRuns.RemoveAt(lastIdx);
                        else { curRuns[lastIdx] = new FlowRun(last.Kind, t, last.Target); break; }
                    }
                    if (curRuns.Count > 0)
                    {
                        blocks.Add(new FlowBlock(curKind, new List<FlowRun>(curRuns), curIndent, curBullet, curAnchor));
                    }
                    else if (!string.IsNullOrEmpty(curAnchor) && string.IsNullOrEmpty(pendingAnchor))
                    {
                        pendingAnchor = curAnchor;
                    }
                    curRuns.Clear();
                }
                blockOpen = false;
                curKind = FlowBlockKind.Paragraph;
                curIndent = 0;
                curBullet = null;
                curAnchor = null;
            };

            Action ensureNavBar = delegate
            {
                if (blockOpen && curKind == FlowBlockKind.NavBar) return;
                flushBlock();
                blockOpen = true;
                curKind = FlowBlockKind.NavBar;
                curIndent = 0;
                curBullet = null;
                curAnchor = pendingAnchor;
                pendingAnchor = null;
            };

            Action breakNavRun = delegate
            {
                if (navDepth <= 0 || !blockOpen || curKind != FlowBlockKind.NavBar) return;
                if (curRuns.Count == 0) return;
                int lastIdx = curRuns.Count - 1;
                var last = curRuns[lastIdx];
                string t = last.Text.TrimEnd(' ');
                if (t.Length == 0) curRuns.RemoveAt(lastIdx);
                else if (t != last.Text) curRuns[lastIdx] = new FlowRun(last.Kind, t, last.Target);
            };

            Action<FlowBlockKind, int, string, string> startBlock = delegate(FlowBlockKind kind, int indent, string bullet, string anchor)
            {
                if (navDepth > 0)
                {
                    ensureNavBar();
                    if (!string.IsNullOrEmpty(anchor) && string.IsNullOrEmpty(curAnchor))
                        curAnchor = anchor;
                    return;
                }
                flushBlock();
                blockOpen = true;
                curKind = kind;
                curIndent = indent;
                curBullet = bullet;
                curAnchor = !string.IsNullOrEmpty(anchor) ? anchor : pendingAnchor;
                pendingAnchor = null;
            };

            Action<string> appendText = delegate(string rawText)
            {
                if (hiddenStack.Count > 0) return;
                if (inHead || string.IsNullOrEmpty(rawText)) return;
                string decoded = DecodeEntities(rawText);
                if (inPre)
                {
                    if (!blockOpen) startBlock(FlowBlockKind.Preformatted, 0, null, null);
                    preText.Append(decoded);
                    return;
                }
                string norm = CollapseWhitespace(decoded);
                if (norm.Length == 0) return;
                if (navDepth > 0)
                {
                    ensureNavBar();
                    norm = norm.Trim();
                    if (norm.Length == 0) return;
                }
                if (!blockOpen)
                {
                    if (norm == " ") return;
                    startBlock(FlowBlockKind.Paragraph, 0, null, null);
                }
                if (curRuns.Count == 0)
                {
                    norm = norm.TrimStart(' ');
                    if (norm.Length == 0) return;
                }
                else if (norm[0] == ' ' && curRuns[curRuns.Count - 1].Text.EndsWith(" "))
                {
                    norm = norm.Substring(1);
                    if (norm.Length == 0) return;
                }

                FlowRunKind rk;
                string target = null;
                if (currentHref != null) { rk = FlowRunKind.Link; target = currentHref; }
                else if (codeDepth > 0) rk = FlowRunKind.Code;
                else if (strongDepth > 0) rk = FlowRunKind.Strong;
                else if (emDepth > 0) rk = FlowRunKind.Emphasis;
                else rk = FlowRunKind.Plain;

                if (curRuns.Count > 0)
                {
                    var prev = curRuns[curRuns.Count - 1];
                    if (prev.Kind == rk && string.Equals(prev.Target, target, StringComparison.Ordinal))
                    {
                        string joined = prev.Text + norm;
                        if (navDepth > 0 && curKind == FlowBlockKind.NavBar
                            && prev.Text.Length > 0 && norm.Length > 0
                            && !prev.Text.EndsWith(" ") && !norm.StartsWith(" "))
                            joined = prev.Text + " " + norm;
                        curRuns[curRuns.Count - 1] = new FlowRun(rk, joined, target);
                        return;
                    }
                }
                curRuns.Add(new FlowRun(rk, norm, target));
            };

            int pos = 0;
            int len = src.Length;
            while (pos < len)
            {
                int lt = src.IndexOf('<', pos);
                if (lt < 0)
                {
                    appendText(src.Substring(pos));
                    break;
                }
                if (lt > pos)
                {
                    appendText(src.Substring(pos, lt - pos));
                }

                // Comment <!-- ... -->
                if (lt + 3 < len && src[lt + 1] == '!' && src[lt + 2] == '-' && src[lt + 3] == '-')
                {
                    int endC = src.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                    pos = endC >= 0 ? endC + 3 : len;
                    continue;
                }
                // DOCTYPE / declaration / processing instruction
                if (lt + 1 < len && (src[lt + 1] == '!' || src[lt + 1] == '?'))
                {
                    int endD = src.IndexOf('>', lt + 2);
                    pos = endD >= 0 ? endD + 1 : len;
                    continue;
                }

                int gt = FindTagEnd(src, lt + 1);
                string inside = src.Substring(lt + 1, gt - lt - 1).Trim();
                pos = gt + 1;
                if (inside.Length == 0) continue;

                bool closing = false;
                if (inside[0] == '/')
                {
                    closing = true;
                    inside = inside.Substring(1).Trim();
                }
                bool selfClosing = false;
                if (inside.EndsWith("/"))
                {
                    selfClosing = true;
                    inside = inside.Substring(0, inside.Length - 1).Trim();
                }

                int sp = 0;
                while (sp < inside.Length && !char.IsWhiteSpace(inside[sp])) sp++;
                if (sp == 0) continue;
                string tag = inside.Substring(0, sp).ToLowerInvariant();
                string attrRaw = sp < inside.Length ? inside.Substring(sp) : "";

                if (closing)
                {
                    if (hiddenStack.Count > 0 && string.Equals(tag, hiddenStack.Peek(), StringComparison.Ordinal))
                    {
                        hiddenStack.Pop();
                        continue;
                    }
                    if (hiddenStack.Count > 0) continue;

                    switch (tag)
                    {
                        case "head": inHead = false; break;
                        case "pre": inPre = false; flushBlock(); break;
                        case "h1": case "h2": case "h3": case "h4": case "h5": case "h6":
                        case "p": case "blockquote": case "li":
                        case "div": case "section": case "article": case "main":
                        case "header": case "footer": case "aside":
                        case "dl": case "dt": case "dd": case "tr":
                        case "figure": case "figcaption":
                            if (navDepth > 0)
                            {
                                if (tag == "li" || tag == "p") breakNavRun();
                            }
                            else flushBlock();
                            break;
                        case "nav":
                            if (navDepth > 0) navDepth--;
                            flushBlock();
                            break;
                        case "ul": case "ol":
                            if (navDepth > 0) flushBlock();
                            else flushBlock();
                            if (listStack.Count > 0) listStack.Pop();
                            break;
                        case "strong": case "b":
                            if (strongDepth > 0) strongDepth--;
                            break;
                        case "em": case "i":
                            if (emDepth > 0) emDepth--;
                            break;
                        case "code": case "kbd": case "samp":
                            if (codeDepth > 0) codeDepth--;
                            break;
                        case "a":
                            if (navDepth > 0) breakNavRun();
                            currentHref = null;
                            break;
                    }
                    continue;
                }

                // Opening tag
                var attrs = ParseAttributes(attrRaw);
                string idAttr = null;
                string tmpId;
                if (attrs.TryGetValue("id", out tmpId) && !string.IsNullOrEmpty(tmpId.Trim()))
                    idAttr = tmpId.Trim();

                bool tagHidden = IsHiddenElement(attrs);
                bool voidTag = IsVoidTag(tag) || selfClosing;
                if (hiddenStack.Count > 0)
                {
                    if (tagHidden && !voidTag) hiddenStack.Push(tag);
                    continue;
                }
                if (tagHidden)
                {
                    if (!voidTag) hiddenStack.Push(tag);
                    continue;
                }

                // Raw/skipped elements (still counted for confession!). noscript is visible fallback.
                if (tag == "script" || tag == "style" || tag == "template" || tag == "svg" || tag == "iframe")
                {
                    if (tag == "script") confession.Scripts++;
                    else if (tag == "style") confession.Styles++;
                    else if (tag == "svg") confession.VectorCanvas++;
                    else if (tag == "iframe") confession.Iframes++;
                    if (!selfClosing)
                    {
                        int closeIdx = FindClosingTag(src, pos, tag);
                        if (closeIdx >= 0)
                        {
                            int closeEnd = src.IndexOf('>', closeIdx);
                            pos = closeEnd >= 0 ? closeEnd + 1 : len;
                        }
                        else pos = len;
                    }
                    continue;
                }
                if (tag == "title")
                {
                    if (!selfClosing)
                    {
                        int closeIdx = FindClosingTag(src, pos, "title");
                        if (closeIdx >= 0)
                        {
                            string rawTitle = src.Substring(pos, closeIdx - pos);
                            if (string.IsNullOrEmpty(title))
                                title = CollapseWhitespace(DecodeEntities(rawTitle)).Trim();
                            int closeEnd = src.IndexOf('>', closeIdx);
                            pos = closeEnd >= 0 ? closeEnd + 1 : len;
                        }
                        else pos = len;
                    }
                    continue;
                }

                // Unheld tag accounting (works in both <head> and <body>)
                if (tag == "link")
                {
                    string rel;
                    if (attrs.TryGetValue("rel", out rel) && HasWord(rel, "stylesheet"))
                        confession.Styles++;
                    continue;
                }
                if (tag == "img")
                {
                    if (IsLazyImageStub(attrs)) continue;
                    if (navDepth > 0)
                    {
                        string navSrc = "";
                        string navAlt = "";
                        string navTmp;
                        if (attrs.TryGetValue("src", out navTmp) && navTmp != null) navSrc = navTmp;
                        if (attrs.TryGetValue("alt", out navTmp) && navTmp != null) navAlt = navTmp;
                        if (IsUnheldUpfrontSrc(navSrc))
                        {
                            confession.Images++;
                            string label = navAlt.Trim();
                            if (label.Length > 0)
                            {
                                ensureNavBar();
                                FlowRunKind rk = currentHref != null ? FlowRunKind.Link : FlowRunKind.Strong;
                                string target = currentHref;
                                curRuns.Add(new FlowRun(rk, label, target));
                            }
                            continue;
                        }
                    }
                    if (navDepth > 0) flushBlock();
                    EmitPicture(blocks, confession, attrs, currentHref, finalUrl, idAttr, ref pendingPictures);
                    continue;
                }
                if (tag == "form" || tag == "input" || tag == "select" || tag == "textarea") { confession.Forms++; }
                if (tag == "video" || tag == "audio") { confession.Media++; }
                if (tag == "table") { confession.Tables++; flushBlock(); }
                if (tag == "canvas") { confession.VectorCanvas++; }

                if (tag == "head") { inHead = true; continue; }
                if (tag == "body") { inHead = false; continue; }
                if (inHead)
                {
                    // HTML5 allows omitting </head> and <body> before flow elements.
                    if (tag == "h1" || tag == "h2" || tag == "h3" || tag == "h4" || tag == "h5" || tag == "h6" ||
                        tag == "p" || tag == "div" || tag == "main" || tag == "article" || tag == "section" ||
                        tag == "header" || tag == "footer" || tag == "nav" || tag == "ul" || tag == "ol" ||
                        tag == "pre" || tag == "blockquote" || tag == "hr" || tag == "table" || tag == "form")
                        inHead = false;
                    else
                        continue;
                }

                // Record non-block anchors
                if (!string.IsNullOrEmpty(idAttr) &&
                    tag != "h1" && tag != "h2" && tag != "h3" && tag != "h4" && tag != "h5" && tag != "h6" &&
                    tag != "p" && tag != "blockquote" && tag != "li" && tag != "pre" && tag != "hr")
                {
                    if (blockOpen && string.IsNullOrEmpty(curAnchor)) curAnchor = idAttr;
                    else if (string.IsNullOrEmpty(pendingAnchor)) pendingAnchor = idAttr;
                }

                switch (tag)
                {
                    case "h1": startBlock(FlowBlockKind.Heading1, 0, null, idAttr); break;
                    case "h2": startBlock(FlowBlockKind.Heading2, 0, null, idAttr); break;
                    case "h3": startBlock(FlowBlockKind.Heading3, 0, null, idAttr); break;
                    case "h4": case "h5": case "h6": startBlock(FlowBlockKind.Heading4, 0, null, idAttr); break;
                    case "p": startBlock(FlowBlockKind.Paragraph, 0, null, idAttr); break;
                    case "blockquote": startBlock(FlowBlockKind.Paragraph, 1, null, idAttr); break;
                    case "pre":
                        startBlock(FlowBlockKind.Preformatted, 0, null, idAttr);
                        if (!selfClosing) inPre = true;
                        break;
                    case "ul":
                        if (navDepth > 0) flushBlock();
                        else flushBlock();
                        listStack.Push(new ListFrame { Ordered = false, Counter = 0 });
                        break;
                    case "ol":
                        if (navDepth > 0) flushBlock();
                        else flushBlock();
                        listStack.Push(new ListFrame { Ordered = true, Counter = 0 });
                        break;
                    case "li":
                    {
                        if (navDepth > 0)
                        {
                            ensureNavBar();
                            breakNavRun();
                            if (!string.IsNullOrEmpty(idAttr) && string.IsNullOrEmpty(curAnchor))
                                curAnchor = idAttr;
                            break;
                        }
                        int indent = listStack.Count > 0 ? listStack.Count - 1 : 0;
                        string bullet = "\u2022";
                        if (listStack.Count > 0)
                        {
                            var top = listStack.Peek();
                            if (top.Ordered) { top.Counter++; bullet = top.Counter + "."; }
                        }
                        startBlock(FlowBlockKind.ListItem, indent, bullet, idAttr);
                        break;
                    }
                    case "hr":
                    {
                        flushBlock();
                        string hrAnchor = !string.IsNullOrEmpty(idAttr) ? idAttr : pendingAnchor;
                        pendingAnchor = null;
                        blocks.Add(new FlowBlock(FlowBlockKind.Rule, new List<FlowRun>(), 0, null, hrAnchor));
                        break;
                    }
                    case "br":
                        if (inPre) preText.Append('\n');
                        else if (navDepth > 0) breakNavRun();
                        else flushBlock();
                        break;
                    case "div": case "section": case "article": case "main":
                    case "header": case "footer": case "aside":
                    case "dl": case "dt": case "dd": case "tr":
                    case "figure": case "figcaption":
                        if (navDepth > 0) ensureNavBar();
                        else flushBlock();
                        break;
                    case "nav":
                        flushBlock();
                        navDepth++;
                        break;
                    case "td": case "th":
                        if (blockOpen && curRuns.Count > 0) appendText(" \u00B7 ");
                        break;
                    case "strong": case "b":
                        if (!selfClosing) strongDepth++;
                        break;
                    case "em": case "i":
                        if (!selfClosing) emDepth++;
                        break;
                    case "code": case "kbd": case "samp":
                        if (!selfClosing) codeDepth++;
                        break;
                    case "a":
                    {
                        if (navDepth > 0)
                        {
                            ensureNavBar();
                            breakNavRun();
                        }
                        string nameAttr;
                        if (string.IsNullOrEmpty(idAttr) && attrs.TryGetValue("name", out nameAttr) && !string.IsNullOrEmpty(nameAttr.Trim()))
                        {
                            if (blockOpen && string.IsNullOrEmpty(curAnchor)) curAnchor = nameAttr.Trim();
                            else if (string.IsNullOrEmpty(pendingAnchor)) pendingAnchor = nameAttr.Trim();
                        }
                        string href;
                        if (!selfClosing && attrs.TryGetValue("href", out href))
                        {
                            href = href.Trim();
                            if (href.Length > 0) currentHref = href;
                        }
                        break;
                    }
                }
            }

            flushBlock();

            if (blocks.Count == 0)
            {
                var emptyRuns = new List<FlowRun>();
                string msg = confession.TotalUnheld > 0
                    ? "This page had no readable text blocks to display (" + confession.Summary() + ")."
                    : "This page had no readable text blocks to display.";
                emptyRuns.Add(new FlowRun(FlowRunKind.Plain, msg, null));
                blocks.Add(new FlowBlock(FlowBlockKind.Notice, emptyRuns, 0, null, null));
            }

            if (string.IsNullOrEmpty(title)) title = finalUrl ?? "";
            return new HtmlReadResult(new FlowDocument(title, blocks), confession);
        }
    }

    // ---- BrowserPanel: trail + address + FlowSurfaceControl + confession ----

    sealed class BrowserPanel : Panel
    {
        readonly BrowserSpec spec;
        readonly Panel topBar;
        readonly Button backBtn;
        readonly Button forwardBtn;
        readonly Button reloadBtn;
        readonly TextBox addressBox;
        readonly Button goBtn;
        readonly FlowSurfaceControl surface;
        readonly Panel confessionBar;
        readonly Label confessionLabel;
        readonly Font uiFont;
        readonly Font smallFont;

        readonly List<string> trail = new List<string>();
        int trailIndex = -1;
        int requestSeq;
        bool initialCrossStarted;

        BorderOptions borderOptions = new BorderOptions();
        BorderCrossing currentCrossing;
        PageConfession currentConfession;
        FlowDocument currentDocument;
        string currentConfessionText = "";
        string currentAddress = "";

        public BorderOptions BorderOptions
        {
            get { return borderOptions; }
            set { borderOptions = value ?? new BorderOptions(); }
        }
        public BorderCrossing CurrentCrossing { get { return currentCrossing; } }
        public PageConfession CurrentConfession { get { return currentConfession; } }
        public string CurrentConfessionText { get { return currentConfessionText; } }
        public string CurrentAddress { get { return currentAddress; } }
        public FlowDocument CurrentDocument { get { return currentDocument; } }
        public FlowSurfaceControl Surface { get { return surface; } }
        public bool CanGoBack { get { return trailIndex > 0; } }
        public bool CanGoForward { get { return trailIndex >= 0 && trailIndex < trail.Count - 1; } }
        public int TrailCount { get { return trail.Count; } }
        public int TrailIndex { get { return trailIndex; } }

        public BrowserPanel(BrowserSpec spec)
        {
            this.spec = spec ?? new BrowserSpec();
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            uiFont = new Font("Segoe UI", 9.5f);
            smallFont = new Font("Segoe UI", 8.5f);

            // Top bar: [trail] at left, [address] beside [trail]
            topBar = new Panel();
            topBar.Dock = DockStyle.Top;
            topBar.Height = 46;
            topBar.BackColor = Theme.Side;
            topBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line))
                    e.Graphics.DrawLine(p, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
            };

            backBtn = MakeBarButton("\u2190", 34);
            backBtn.Click += delegate { if (IsHandleCreated) GoBackAsync(); else GoBack(); };
            forwardBtn = MakeBarButton("\u2192", 34);
            forwardBtn.Click += delegate { if (IsHandleCreated) GoForwardAsync(); else GoForward(); };
            reloadBtn = MakeBarButton("Reload", 64);
            reloadBtn.Click += delegate { if (IsHandleCreated) ReloadAsync(); else Reload(); };

            addressBox = new TextBox();
            addressBox.Font = uiFont;
            addressBox.BackColor = Theme.Pill;
            addressBox.ForeColor = Theme.Text;
            addressBox.BorderStyle = BorderStyle.FixedSingle;
            addressBox.Text = this.spec.InitialUrl ?? "";
            addressBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    if (IsHandleCreated) NavigateAsync(addressBox.Text);
                    else Navigate(addressBox.Text);
                }
            };

            goBtn = MakeBarButton("Go", 46);
            goBtn.Click += delegate
            {
                if (IsHandleCreated) NavigateAsync(addressBox.Text);
                else Navigate(addressBox.Text);
            };

            if (this.spec.HasTrail)
            {
                topBar.Controls.Add(backBtn);
                topBar.Controls.Add(forwardBtn);
                if (this.spec.HasReload) topBar.Controls.Add(reloadBtn);
            }
            if (this.spec.HasAddress)
            {
                topBar.Controls.Add(addressBox);
                topBar.Controls.Add(goBtn);
            }
            topBar.Resize += delegate { LayoutTopBar(); };

            // Bottom confession strip: beneath [page]
            confessionBar = new Panel();
            confessionBar.Dock = DockStyle.Bottom;
            confessionBar.Height = 50;
            confessionBar.BackColor = Theme.Side;
            confessionBar.Padding = new Padding(12, 6, 12, 6);
            confessionBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line))
                    e.Graphics.DrawLine(p, 0, 0, confessionBar.Width, 0);
            };

            confessionLabel = new Label();
            confessionLabel.Dock = DockStyle.Fill;
            confessionLabel.Font = smallFont;
            confessionLabel.ForeColor = Theme.Dim;
            confessionLabel.TextAlign = ContentAlignment.MiddleLeft;
            confessionLabel.AutoEllipsis = true;
            confessionBar.Controls.Add(confessionLabel);

            // Center flow surface: [page]
            surface = new FlowSurfaceControl();
            surface.Dock = DockStyle.Fill;
            surface.LinkActivated += delegate(string target) { HandleLink(target, IsHandleCreated); };
            surface.LinkHovered += OnLinkHovered;

            // Add controls in docking order
            if (this.spec.HasTrail || this.spec.HasAddress) Controls.Add(topBar);
            if (this.spec.HasConfession) Controls.Add(confessionBar);
            Controls.Add(surface);
            surface.BringToFront();

            currentAddress = this.spec.InitialUrl ?? "";
            SetConfession("ready \u2014 no crossing yet", false);
            UpdateTrailButtons();
            LayoutTopBar();
            // IMPORTANT: NEVER start network I/O in constructor! OnHandleCreated kicks off initial crossing.
        }

        Button MakeBarButton(string text, int width)
        {
            var b = new Button();
            b.Text = text;
            b.Width = width;
            b.Height = 28;
            b.Font = uiFont;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Theme.PillEdge;
            b.BackColor = Theme.Pill;
            b.ForeColor = Theme.Text;
            b.TabStop = true;
            return b;
        }

        void LayoutTopBar()
        {
            int x = 10;
            int y = 9;
            if (spec.HasTrail)
            {
                backBtn.SetBounds(x, y, 34, 28); x += 38;
                forwardBtn.SetBounds(x, y, 34, 28); x += 38;
                if (spec.HasReload) { reloadBtn.SetBounds(x, y, 64, 28); x += 70; }
                else x += 4;
            }
            if (spec.HasAddress)
            {
                int rightMargin = 10;
                int goW = 46;
                int addrW = Math.Max(120, topBar.ClientSize.Width - x - goW - rightMargin - 6);
                addressBox.SetBounds(x, y + 2, addrW, 24);
                goBtn.SetBounds(x + addrW + 6, y, goW, 28);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            LayoutTopBar();
            if (!initialCrossStarted && spec.HasCrossing && !string.IsNullOrEmpty(spec.InitialUrl))
            {
                initialCrossStarted = true;
                NavigateAsync(spec.InitialUrl);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                uiFont.Dispose();
                smallFont.Dispose();
            }
            base.Dispose(disposing);
        }

        void UpdateTrailButtons()
        {
            backBtn.Enabled = CanGoBack;
            forwardBtn.Enabled = CanGoForward;
            reloadBtn.Enabled = !string.IsNullOrEmpty(currentAddress);
        }

        void SetConfession(string text, bool highlightWarning)
        {
            currentConfessionText = text ?? "";
            confessionLabel.Text = currentConfessionText;
            confessionLabel.ForeColor = highlightWarning ? Color.FromArgb(232, 180, 74) : Theme.Dim;
        }

        void OnLinkHovered(string target)
        {
            if (string.IsNullOrEmpty(target))
            {
                confessionLabel.Text = currentConfessionText;
                return;
            }
            string resolved;
            BorderFault fault;
            if (target.StartsWith("#"))
            {
                confessionLabel.Text = "in-page anchor: " + target + "  \u00B7  " + currentConfessionText;
            }
            else if (NetworkBorder.TryResolveLink(BaseUrlForLinks(), target, out resolved, out fault))
            {
                confessionLabel.Text = "link: " + resolved + "  \u00B7  " + currentConfessionText;
            }
            else
            {
                confessionLabel.Text = "unheld link [" + fault.Code + "]: " + target + "  \u00B7  " + currentConfessionText;
            }
        }

        string BaseUrlForLinks()
        {
            if (currentCrossing != null && !string.IsNullOrEmpty(currentCrossing.FinalUrl))
                return currentCrossing.FinalUrl;
            return currentAddress ?? "";
        }

        static string SplitFragment(string url, out string fragment)
        {
            fragment = null;
            if (string.IsNullOrEmpty(url)) return "";
            int hash = url.IndexOf('#');
            if (hash < 0) return url;
            fragment = url.Substring(hash + 1);
            return url.Substring(0, hash);
        }

        void RecordTrail(string url)
        {
            if (trailIndex >= 0 && trailIndex < trail.Count - 1)
                trail.RemoveRange(trailIndex + 1, trail.Count - (trailIndex + 1));
            trail.Add(url);
            trailIndex = trail.Count - 1;
            UpdateTrailButtons();
        }

        // ---- Synchronous API (ideal for deterministic tests and headless checks) ----

        public BorderCrossing Navigate(string rawAddress)
        {
            return NavigateInternal(rawAddress, true, null);
        }

        BorderCrossing NavigateInternal(string rawAddress, bool pushTrail, string explicitFragment)
        {
            initialCrossStarted = true;
            requestSeq++;
            string raw = (rawAddress ?? "").Trim();
            string frag;
            string withoutFrag = SplitFragment(raw, out frag);
            if (explicitFragment != null) frag = explicitFragment;

            string normalized = NetworkBorder.NormalizeAddress(withoutFrag);
            string toCross = string.IsNullOrEmpty(normalized) ? withoutFrag : normalized;

            if (pushTrail) RecordTrail(toCross);
            currentAddress = toCross;
            addressBox.Text = toCross;

            if (!spec.HasCrossing)
            {
                var closed = new BorderCrossing(
                    toCross, "", BorderKind.Closed, 0, "", "", "", PayloadKind.Empty, "", 0, 0, 0,
                    new BorderFault("no-crossing", "This field does not hold a network crossing.", ""));
                ApplyCrossing(closed, frag, true);
                return closed;
            }

            BorderCrossing crossing = NetworkBorder.Cross(toCross, borderOptions);
            ApplyCrossing(crossing, frag, true);
            return crossing;
        }

        public BorderCrossing GoBack()
        {
            if (!CanGoBack) return null;
            trailIndex--;
            UpdateTrailButtons();
            return NavigateInternal(trail[trailIndex], false, null);
        }

        public BorderCrossing GoForward()
        {
            if (!CanGoForward) return null;
            trailIndex++;
            UpdateTrailButtons();
            return NavigateInternal(trail[trailIndex], false, null);
        }

        public BorderCrossing Reload()
        {
            string target = (trailIndex >= 0 && trailIndex < trail.Count) ? trail[trailIndex] : currentAddress;
            if (string.IsNullOrEmpty(target)) return null;
            return NavigateInternal(target, false, null);
        }

        public bool ActivateLink(string href)
        {
            return HandleLink(href, false);
        }

        // ---- Asynchronous API (used by interactive UI window) ----

        public void NavigateAsync(string rawAddress)
        {
            NavigateAsyncInternal(rawAddress, true, null);
        }

        void NavigateAsyncInternal(string rawAddress, bool pushTrail, string explicitFragment)
        {
            initialCrossStarted = true;
            int mySeq = ++requestSeq;
            string raw = (rawAddress ?? "").Trim();
            string frag;
            string withoutFrag = SplitFragment(raw, out frag);
            if (explicitFragment != null) frag = explicitFragment;

            string normalized = NetworkBorder.NormalizeAddress(withoutFrag);
            string toCross = string.IsNullOrEmpty(normalized) ? withoutFrag : normalized;

            if (pushTrail) RecordTrail(toCross);
            currentAddress = toCross;
            addressBox.Text = toCross;

            if (!spec.HasCrossing)
            {
                var closed = new BorderCrossing(
                    toCross, "", BorderKind.Closed, 0, "", "", "", PayloadKind.Empty, "", 0, 0, 0,
                    new BorderFault("no-crossing", "This field does not hold a network crossing.", ""));
                ApplyCrossing(closed, frag, false);
                return;
            }

            SetConfession("crossing " + toCross + "...", false);
            var loadingRuns = new List<FlowRun>();
            loadingRuns.Add(new FlowRun(FlowRunKind.Plain, "Crossing the border to " + toCross + "...", null));
            var loadingBlocks = new List<FlowBlock>();
            loadingBlocks.Add(new FlowBlock(FlowBlockKind.Notice, loadingRuns, 0, null, null));
            surface.Document = new FlowDocument("Loading", loadingBlocks);

            NetworkBorder.CrossAsync(toCross, borderOptions, delegate(BorderCrossing crossing)
            {
                Action finish = delegate
                {
                    if (IsDisposed || mySeq != requestSeq) return;
                    ApplyCrossing(crossing, frag, false);
                };
                if (IsHandleCreated && InvokeRequired)
                {
                    try { BeginInvoke(finish); } catch { }
                }
                else
                {
                    finish();
                }
            });
        }

        void GoBackAsync()
        {
            if (!CanGoBack) return;
            trailIndex--;
            UpdateTrailButtons();
            NavigateAsyncInternal(trail[trailIndex], false, null);
        }

        void GoForwardAsync()
        {
            if (!CanGoForward) return;
            trailIndex++;
            UpdateTrailButtons();
            NavigateAsyncInternal(trail[trailIndex], false, null);
        }

        void ReloadAsync()
        {
            string target = (trailIndex >= 0 && trailIndex < trail.Count) ? trail[trailIndex] : currentAddress;
            if (string.IsNullOrEmpty(target)) return;
            NavigateAsyncInternal(target, false, null);
        }

        bool HandleLink(string href, bool asyncNav)
        {
            if (!spec.HasFollow)
            {
                SetConfession("link following is not held by this field", true);
                return false;
            }
            string raw = (href ?? "").Trim();
            if (raw.Length == 0) return false;

            if (raw[0] == '#')
            {
                string anchor = raw.Substring(1);
                if (anchor.Length == 0)
                {
                    surface.ScrollY = 0;
                    return true;
                }
                bool jumped = surface.ScrollToAnchor(anchor);
                if (!jumped)
                    SetConfession("anchor #" + anchor + " not found on this page  \u00B7  " + currentConfessionText, true);
                return jumped;
            }

            string baseUrl = BaseUrlForLinks();
            string resolved;
            BorderFault fault;
            if (!NetworkBorder.TryResolveLink(baseUrl, raw, out resolved, out fault))
            {
                string code = fault != null ? fault.Code : "unsupported-scheme";
                string sum = fault != null ? fault.Summary : "unsupported link";
                SetConfession("link refused [" + code + "]: " + sum + " (" + raw + ")", true);
                return false;
            }

            string frag;
            string resolvedNoFrag = SplitFragment(resolved, out frag);
            string baseFrag;
            string baseNoFrag = SplitFragment(baseUrl, out baseFrag);
            if (!string.IsNullOrEmpty(frag) && string.Equals(resolvedNoFrag, baseNoFrag, StringComparison.Ordinal))
            {
                bool jumped = surface.ScrollToAnchor(frag);
                if (!jumped)
                    SetConfession("anchor #" + frag + " not found on this page  \u00B7  " + currentConfessionText, true);
                return jumped;
            }

            if (asyncNav) NavigateAsyncInternal(resolvedNoFrag, true, frag);
            else NavigateInternal(resolvedNoFrag, true, frag);
            return true;
        }

        void ApplyCrossing(BorderCrossing crossing, string pendingFragment, bool synchronous)
        {
            currentCrossing = crossing;
            if (crossing == null)
            {
                SetConfession("no crossing result", true);
                return;
            }

            if (crossing.Kind == BorderKind.Closed)
            {
                currentConfession = null;
                BorderFault f = crossing.Fault ?? new BorderFault("io-error", "The border stayed closed.", "");
                var blocks = new List<FlowBlock>();
                blocks.Add(MakeSingleBlock(FlowBlockKind.Heading1, FlowRunKind.Plain, "Border closed"));
                blocks.Add(MakeSingleBlock(FlowBlockKind.Notice, FlowRunKind.Plain, "[" + f.Code + "] " + f.Summary));
                if (!string.IsNullOrEmpty(crossing.RequestedUrl))
                    blocks.Add(MakeSingleBlock(FlowBlockKind.Paragraph, FlowRunKind.Plain, "Requested: " + crossing.RequestedUrl));
                if (!string.IsNullOrEmpty(f.Detail))
                    blocks.Add(MakeSingleBlock(FlowBlockKind.Paragraph, FlowRunKind.Code, f.Detail));

                currentDocument = new FlowDocument("Border closed", blocks);
                surface.Document = currentDocument;
                string conf = "border closed [" + f.Code + "]: " + f.Summary;
                if (!string.IsNullOrEmpty(f.Detail)) conf += "  \u00B7  " + f.Detail;
                SetConfession(conf, true);
                UpdateTrailButtons();
                return;
            }

            string displayUrl = !string.IsNullOrEmpty(crossing.FinalUrl) ? crossing.FinalUrl : crossing.RequestedUrl;
            currentAddress = displayUrl;
            addressBox.Text = displayUrl;
            if (trailIndex >= 0 && trailIndex < trail.Count)
                trail[trailIndex] = displayUrl;

            string wireSummary = FormatWireSummary(crossing);

            if (crossing.Payload == PayloadKind.Html)
            {
                HtmlReadResult read = HtmlReader.Read(crossing.Text, displayUrl);
                currentConfession = read.Confession;
                var docBlocks = new List<FlowBlock>();
                if (crossing.IsHttpError)
                {
                    docBlocks.Add(MakeSingleBlock(
                        FlowBlockKind.Notice, FlowRunKind.Plain,
                        "HTTP " + crossing.StatusCode + " " + crossing.StatusText + " \u2014 showing the response returned by the remote host."));
                }
                docBlocks.AddRange(read.Document.Blocks);
                currentDocument = new FlowDocument(read.Document.Title, docBlocks);

                if (synchronous)
                {
                    HoldPendingPictures(currentDocument, displayUrl, currentConfession);
                    surface.Document = currentDocument;
                    if (!string.IsNullOrEmpty(pendingFragment))
                        surface.ScrollToAnchor(pendingFragment);
                    bool warnSync = crossing.IsHttpError || currentConfession.TotalUnheld > 0;
                    SetConfession(wireSummary + "  \u00B7  " + currentConfession.Summary(), warnSync);
                }
                else
                {
                    surface.Document = currentDocument;
                    if (!string.IsNullOrEmpty(pendingFragment))
                        surface.ScrollToAnchor(pendingFragment);
                    bool warnAsync = crossing.IsHttpError || currentConfession.TotalUnheld > 0;
                    SetConfession(wireSummary + "  \u00B7  " + currentConfession.Summary(), warnAsync);
                    BeginPictureFill(currentDocument, displayUrl, requestSeq, wireSummary, crossing.IsHttpError);
                }
            }
            else if (crossing.Payload == PayloadKind.PlainText)
            {
                currentConfession = new PageConfession();
                var blocks = new List<FlowBlock>();
                if (crossing.IsHttpError)
                {
                    blocks.Add(MakeSingleBlock(
                        FlowBlockKind.Notice, FlowRunKind.Plain,
                        "HTTP " + crossing.StatusCode + " " + crossing.StatusText + " \u2014 plain-text response."));
                }
                string media = string.IsNullOrEmpty(crossing.MediaType) ? "text/plain" : crossing.MediaType;
                blocks.Add(MakeSingleBlock(FlowBlockKind.Notice, FlowRunKind.Plain, "Plain text (" + media + ") \u2014 " + displayUrl));
                blocks.Add(MakeSingleBlock(FlowBlockKind.Preformatted, FlowRunKind.Code, crossing.Text ?? ""));
                currentDocument = new FlowDocument(displayUrl, blocks);
                surface.Document = currentDocument;
                SetConfession(wireSummary + "  \u00B7  rendered as plain text (" + media + ")", crossing.IsHttpError);
            }
            else if (crossing.Payload == PayloadKind.Binary)
            {
                currentConfession = new PageConfession();
                string media = string.IsNullOrEmpty(crossing.MediaType) ? "application/octet-stream" : crossing.MediaType;
                var blocks = new List<FlowBlock>();
                blocks.Add(MakeSingleBlock(FlowBlockKind.Heading1, FlowRunKind.Plain, "Binary payload \u2014 not held as text"));
                blocks.Add(MakeSingleBlock(
                    FlowBlockKind.Notice, FlowRunKind.Plain,
                    "Received " + crossing.ByteLength + " bytes of " + media + " from " + displayUrl + "."));
                blocks.Add(MakeSingleBlock(
                    FlowBlockKind.Paragraph, FlowRunKind.Plain,
                    "This browser substrate renders readable text documents and refuses to dump raw binary bytes onto the page."));
                currentDocument = new FlowDocument(displayUrl, blocks);
                surface.Document = currentDocument;
                SetConfession(
                    wireSummary + "  \u00B7  binary payload (" + media + ", " + crossing.ByteLength + " B) \u2014 not held by this substrate",
                    true);
            }
            else
            {
                currentConfession = new PageConfession();
                var blocks = new List<FlowBlock>();
                blocks.Add(MakeSingleBlock(FlowBlockKind.Heading1, FlowRunKind.Plain, "Empty response"));
                blocks.Add(MakeSingleBlock(
                    FlowBlockKind.Notice, FlowRunKind.Plain,
                    "HTTP " + crossing.StatusCode + " " + crossing.StatusText + " returned 0 bytes from " + displayUrl + "."));
                currentDocument = new FlowDocument(displayUrl, blocks);
                surface.Document = currentDocument;
                SetConfession(wireSummary + "  \u00B7  empty body (0 B)", crossing.IsHttpError);
            }

            UpdateTrailButtons();
        }

        static List<FlowBlock> PendingPictures(FlowDocument doc)
        {
            var pending = new List<FlowBlock>();
            if (doc == null || doc.Blocks == null) return pending;
            for (int i = 0; i < doc.Blocks.Count; i++)
            {
                FlowBlock b = doc.Blocks[i];
                if (b != null && b.Kind == FlowBlockKind.Picture && b.PictureFault == null && !b.PictureHeld)
                    pending.Add(b);
            }
            return pending;
        }

        void HoldPendingPictures(FlowDocument doc, string displayUrl, PageConfession confession)
        {
            List<FlowBlock> pending = PendingPictures(doc);
            for (int i = 0; i < pending.Count; i++)
            {
                FlowBlock block = pending[i];
                PictureFetch fetch = PictureCrossing.Fetch(displayUrl, block.PictureUrl, borderOptions);
                ApplyPictureFetch(block, fetch, confession, true);
            }
        }

        static void ApplyPictureFetch(FlowBlock block, PictureFetch fetch, PageConfession confession, bool alreadyCounted)
        {
            if (block == null) return;
            bool wireHeld = fetch != null && fetch.Held && fetch.Bytes != null && fetch.Bytes.Length > 0;
            int decodedW = 0;
            int decodedH = 0;
            string decodeFault = null;
            bool decoded = false;
            if (wireHeld)
                decoded = FlowPicture.TryDecode(fetch.Bytes, out decodedW, out decodedH, out decodeFault);
            if (wireHeld && decoded)
            {
                block.PictureBytes = fetch.Bytes;
                block.PictureHeld = true;
                block.PictureFault = null;
                if (alreadyCounted && confession != null && confession.Images > 0)
                    confession.Images--;
            }
            else
            {
                block.PictureBytes = null;
                block.PictureHeld = false;
                if (wireHeld)
                {
                    if (!string.IsNullOrEmpty(decodeFault))
                        block.PictureFault = decodeFault;
                    else
                        block.PictureFault = "cannot decode";
                }
                else
                {
                    block.PictureFault = PictureFetchFault(fetch);
                }
                if (!alreadyCounted && confession != null)
                    confession.Images++;
            }
        }

        static string PictureFetchFault(PictureFetch fetch)
        {
            if (fetch == null) return "picture fetch failed";
            if (fetch.Fault != null)
            {
                if (!string.IsNullOrEmpty(fetch.Fault.Summary)) return fetch.Fault.Summary;
                if (!string.IsNullOrEmpty(fetch.Fault.Code)) return fetch.Fault.Code;
            }
            return "not held";
        }

        void BeginPictureFill(FlowDocument doc, string displayUrl, int seq, string wireSummary, bool httpError)
        {
            List<FlowBlock> pending = PendingPictures(doc);
            if (pending.Count == 0) return;
            BorderOptions opts = borderOptions;
            ThreadPool.QueueUserWorkItem(delegate
            {
                var fetches = new List<PictureFetch>();
                for (int i = 0; i < pending.Count; i++)
                {
                    if (seq != requestSeq || IsDisposed) return;
                    fetches.Add(PictureCrossing.Fetch(displayUrl, pending[i].PictureUrl, opts));
                }
                if (seq != requestSeq || IsDisposed) return;
                Action apply = delegate
                {
                    if (IsDisposed || seq != requestSeq) return;
                    if (currentDocument != doc || currentConfession == null) return;
                    for (int i = 0; i < pending.Count && i < fetches.Count; i++)
                    {
                        ApplyPictureFetch(pending[i], fetches[i], currentConfession, true);
                    }
                    surface.RefreshPictures();
                    bool warn = httpError || currentConfession.TotalUnheld > 0;
                    SetConfession(wireSummary + "  \u00B7  " + currentConfession.Summary(), warn);
                };
                if (IsDisposed || !IsHandleCreated) return;
                try { BeginInvoke(apply); }
                catch { }
            });
        }

        static FlowBlock MakeSingleBlock(FlowBlockKind blockKind, FlowRunKind runKind, string text)
        {
            var runs = new List<FlowRun>();
            runs.Add(new FlowRun(runKind, text ?? "", null));
            return new FlowBlock(blockKind, runs, 0, null, null);
        }

        static string FormatWireSummary(BorderCrossing c)
        {
            var sb = new StringBuilder();
            sb.Append("HTTP ").Append(c.StatusCode);
            if (!string.IsNullOrEmpty(c.StatusText)) sb.Append(' ').Append(c.StatusText);
            if (!string.IsNullOrEmpty(c.MediaType)) sb.Append("  \u00B7  ").Append(c.MediaType);
            sb.Append("  \u00B7  ").Append(c.ByteLength).Append(" B");
            sb.Append("  \u00B7  ").Append(c.ElapsedMs).Append(" ms");
            if (c.RedirectCount > 0)
                sb.Append("  \u00B7  ").Append(c.RedirectCount).Append(c.RedirectCount == 1 ? " redirect" : " redirects");
            return sb.ToString();
        }
    }
}
