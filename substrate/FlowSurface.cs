// Flow UI Surface — reusable HTML-free rich-text layout and scrollable surface.
// Renders structured blocks and inline runs using GDI TextRenderer with word wrapping,
// anchor lookup, link hit-testing, vertical scrollbar, and keyboard navigation.
// Standalone-compilable inside Trio (no System.Net, no markup parsing, no Substrate.cs dependency).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace Trio
{
    public enum FlowBlockKind
    {
        Heading1,
        Heading2,
        Heading3,
        Heading4,
        Paragraph,
        ListItem,
        Preformatted,
        Rule,
        Notice,
        Picture,
        NavBar
    }

    public enum FlowRunKind
    {
        Plain,
        Strong,
        Emphasis,
        Code,
        Link
    }

    public sealed class FlowPalette
    {
        public static readonly FlowPalette Midnight = new FlowPalette();

        public Color Back;
        public Color Text;
        public Color Dim;
        public Color Link;
        public Color LinkHover;
        public Color Rule;
        public Color CodeBg;
        public Color Focus;
        public Color NoticeBg;
        public Color NoticeBorder;
        public Color ScrollTrack;
        public Color ScrollThumb;
        public Color ScrollThumbHover;

        public FlowPalette()
        {
            Back = Color.FromArgb(20, 20, 32);
            Text = Color.FromArgb(230, 230, 240);
            Dim = Color.FromArgb(134, 134, 158);
            Link = Color.FromArgb(82, 174, 221);
            LinkHover = Color.FromArgb(167, 139, 250);
            Rule = Color.FromArgb(52, 52, 78);
            CodeBg = Color.FromArgb(34, 34, 56);
            Focus = Color.FromArgb(232, 180, 74);
            NoticeBg = Color.FromArgb(29, 26, 49);
            NoticeBorder = Color.FromArgb(75, 59, 118);
            ScrollTrack = Color.FromArgb(25, 25, 39);
            ScrollThumb = Color.FromArgb(68, 68, 102);
            ScrollThumbHover = Color.FromArgb(106, 106, 148);
        }
    }

    public sealed class FlowRun
    {
        public readonly FlowRunKind Kind;
        public readonly string Text;
        public readonly string Target; // non-null for Link

        public FlowRun(FlowRunKind kind, string text, string target)
        {
            Kind = kind;
            Text = text != null ? text : "";
            if (kind == FlowRunKind.Link)
                Target = target != null ? target : "";
            else
                Target = target;
        }
    }

    public sealed class FlowBlock
    {
        public readonly FlowBlockKind Kind;
        public readonly int IndentLevel;
        public readonly string Bullet;   // e.g. "•" or "1." for ListItem, else null
        public readonly List<FlowRun> Runs;
        public readonly string AnchorId; // optional fragment id, else null

        // Picture slot. Mutable so a later fetch can fill bytes without rebuilding the block.
        // Defaults stay null / 0 / false. Not part of the constructor.
        public string PictureUrl;
        public string PictureAlt;
        public int PictureWidthHint;
        public int PictureHeightHint;
        public byte[] PictureBytes;
        public string PictureFault;
        public bool PictureHeld;

        public FlowBlock(FlowBlockKind kind, List<FlowRun> runs, int indentLevel, string bullet, string anchorId)
        {
            Kind = kind;
            Runs = runs != null ? runs : new List<FlowRun>();
            IndentLevel = indentLevel < 0 ? 0 : indentLevel;
            Bullet = bullet;
            AnchorId = !string.IsNullOrEmpty(anchorId) ? anchorId : null;
        }
    }

    public sealed class FlowDocument
    {
        public readonly string Title;
        public readonly List<FlowBlock> Blocks;

        public FlowDocument(string title, List<FlowBlock> blocks)
        {
            Title = title != null ? title : "";
            Blocks = blocks != null ? blocks : new List<FlowBlock>();
        }
    }

    public sealed class FlowLinkHit
    {
        public readonly int LinkIndex;
        public readonly string Target;
        public readonly string Label;
        public readonly Rectangle Bounds; // document coordinates (y >= 0)

        public FlowLinkHit(int linkIndex, string target, string label, Rectangle bounds)
        {
            LinkIndex = linkIndex;
            Target = target != null ? target : "";
            Label = label != null ? label : "";
            Bounds = bounds;
        }
    }

    internal static class FlowFontCache
    {
        private static readonly object Sync = new object();
        private static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();
        private static readonly Dictionary<string, int> SpaceWidths = new Dictionary<string, int>();
        private static readonly Dictionary<string, int> LineHeights = new Dictionary<string, int>();

        public const TextFormatFlags MeasureFlags =
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

        public const TextFormatFlags DrawFlags =
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;

        public static Font GetFont(FlowBlockKind blockKind, FlowRunKind runKind)
        {
            string family = "Segoe UI";
            float size = 10.5f;
            FontStyle style = FontStyle.Regular;

            switch (blockKind)
            {
                case FlowBlockKind.Heading1:
                    size = 20f;
                    style = FontStyle.Bold;
                    break;
                case FlowBlockKind.Heading2:
                    size = 16f;
                    style = FontStyle.Bold;
                    break;
                case FlowBlockKind.Heading3:
                    size = 13.5f;
                    style = FontStyle.Bold;
                    break;
                case FlowBlockKind.Heading4:
                    size = 11.5f;
                    style = FontStyle.Bold;
                    break;
                case FlowBlockKind.Preformatted:
                    family = "Consolas";
                    size = 9.75f;
                    style = FontStyle.Regular;
                    break;
                case FlowBlockKind.Notice:
                    size = 10f;
                    style = FontStyle.Regular;
                    break;
                default:
                    size = 10.5f;
                    style = FontStyle.Regular;
                    break;
            }

            switch (runKind)
            {
                case FlowRunKind.Strong:
                    style = style | FontStyle.Bold;
                    break;
                case FlowRunKind.Emphasis:
                    style = style | FontStyle.Italic;
                    break;
                case FlowRunKind.Code:
                    family = "Consolas";
                    size = Math.Max(9f, size - 0.75f);
                    style = FontStyle.Regular;
                    break;
                case FlowRunKind.Link:
                    // Keep base weight/size; underline is drawn crisply during Paint.
                    break;
            }

            return GetOrCreate(family, size, style);
        }

        public static Font GetBulletFont()
        {
            return GetOrCreate("Segoe UI", 10.5f, FontStyle.Regular);
        }

        private static Font GetOrCreate(string family, float size, FontStyle style)
        {
            string key = family + "|" + size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "|" + ((int)style).ToString();
            lock (Sync)
            {
                Font f;
                if (!Fonts.TryGetValue(key, out f))
                {
                    f = new Font(family, size, style, GraphicsUnit.Point);
                    Fonts[key] = f;
                }
                return f;
            }
        }

        public static Size Measure(Graphics g, string text, Font font)
        {
            if (string.IsNullOrEmpty(text))
                return new Size(0, GetLineHeight(g, font));

            Size proposed = new Size(int.MaxValue, int.MaxValue);
            if (g != null)
                return TextRenderer.MeasureText(g, text, font, proposed, MeasureFlags);
            return TextRenderer.MeasureText(text, font, proposed, MeasureFlags);
        }

        public static int MeasureSpaceWidth(Graphics g, Font font)
        {
            string key = font.Name + "|" + font.Size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "|" + ((int)font.Style).ToString();
            lock (Sync)
            {
                int cached;
                if (SpaceWidths.TryGetValue(key, out cached))
                    return cached;
            }

            Size withSpace = Measure(g, "a a", font);
            Size withoutSpace = Measure(g, "aa", font);
            int width = withSpace.Width - withoutSpace.Width;
            if (width <= 0)
            {
                Size single = Measure(g, " ", font);
                width = single.Width > 0 ? single.Width : Math.Max(4, (int)(font.Size * 0.35f));
            }

            lock (Sync)
            {
                SpaceWidths[key] = width;
            }
            return width;
        }

        public static int GetLineHeight(Graphics g, Font font)
        {
            string key = font.Name + "|" + font.Size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "|" + ((int)font.Style).ToString();
            lock (Sync)
            {
                int cached;
                if (LineHeights.TryGetValue(key, out cached))
                    return cached;
            }

            Size sz = Measure(g, "Ágþy", font);
            int h = sz.Height > 0 ? sz.Height : (int)Math.Ceiling(font.GetHeight());
            lock (Sync)
            {
                LineHeights[key] = h;
            }
            return h;
        }
    }

    public sealed class FlowLayout
    {
        private enum DecorationKind
        {
            Rule,
            PreBox,
            NoticeBox,
            NavBarBox,
            Bullet,
            Picture
        }

        private sealed class LayoutDecoration
        {
            public DecorationKind Kind;
            public Rectangle Bounds;
            public string Text;
            public Font Font;
            public byte[] PictureBytes;
            public string PictureAlt;
            public string PictureFault;
            public int LinkIndex;
        }

        private sealed class LayoutSegment
        {
            public FlowBlockKind BlockKind;
            public FlowRunKind RunKind;
            public string Text;
            public Font Font;
            public Rectangle Bounds;
            public int LinkIndex; // -1 if not a link
            public int CodePadX;
        }

        private sealed class InlineToken
        {
            public FlowRunKind RunKind;
            public string Text;
            public int LinkIndex;
            public bool IsSpace;
            public bool IsLineBreak;
        }

        public readonly int ViewportWidth;
        public readonly int ContentHeight;
        public readonly List<FlowLinkHit> Links;

        // The right-most edge any laid-out text reaches; a proof reads it to see text flow to the width.
        public int MaxInkRight
        {
            get { int m = 0; foreach (var s in _segments) if (s.Bounds.Right > m) m = s.Bounds.Right; return m; }
        }

        private readonly List<LayoutDecoration> _decorations;
        private readonly List<LayoutSegment> _segments;
        private readonly List<LayoutSegment> _linkSegments;
        private readonly List<LayoutDecoration> _pictures;
        private readonly Dictionary<string, int> _anchorsExact;
        private readonly Dictionary<string, int> _anchorsIgnoreCase;

        private FlowLayout(
            int viewportWidth,
            int contentHeight,
            List<FlowLinkHit> links,
            List<LayoutDecoration> decorations,
            List<LayoutSegment> segments,
            List<LayoutSegment> linkSegments,
            List<LayoutDecoration> pictures,
            Dictionary<string, int> anchorsExact,
            Dictionary<string, int> anchorsIgnoreCase)
        {
            ViewportWidth = viewportWidth;
            ContentHeight = contentHeight;
            Links = links;
            _decorations = decorations;
            _segments = segments;
            _linkSegments = linkSegments;
            _pictures = pictures != null ? pictures : new List<LayoutDecoration>();
            _anchorsExact = anchorsExact;
            _anchorsIgnoreCase = anchorsIgnoreCase;
        }

        public static FlowLayout Compute(FlowDocument doc, Graphics g, int viewportWidth, int paddingX, int paddingY)
        {
            int vw = viewportWidth < 1 ? 1 : viewportWidth;
            int px = paddingX < 0 ? 0 : paddingX;
            int py = paddingY < 0 ? 0 : paddingY;

            if (g == null)
            {
                using (Bitmap bmp = new Bitmap(1, 1))
                using (Graphics tmpG = Graphics.FromImage(bmp))
                {
                    return ComputeCore(doc, tmpG, vw, px, py);
                }
            }
            return ComputeCore(doc, g, vw, px, py);
        }

        private static FlowLayout ComputeCore(FlowDocument doc, Graphics g, int vw, int px, int py)
        {
            var links = new List<FlowLinkHit>();
            var decorations = new List<LayoutDecoration>();
            var segments = new List<LayoutSegment>();
            var linkSegments = new List<LayoutSegment>();
            var pictures = new List<LayoutDecoration>();
            var anchorsExact = new Dictionary<string, int>(StringComparer.Ordinal);
            var anchorsIgnoreCase = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            if (doc == null || doc.Blocks == null || doc.Blocks.Count == 0)
            {
                return new FlowLayout(vw, py * 2, links, decorations, segments, linkSegments, new List<LayoutDecoration>(), anchorsExact, anchorsIgnoreCase);
            }

            // Track logical links: index -> target, label, union bounds
            var linkTargets = new List<string>();
            var linkLabels = new List<string>();
            var linkBounds = new List<Rectangle>();
            var linkHasBounds = new List<bool>();

            int y = py;
            FlowBlockKind? prevKind = null;

            for (int bi = 0; bi < doc.Blocks.Count; bi++)
            {
                FlowBlock block = doc.Blocks[bi];
                if (block == null) continue;

                if (prevKind.HasValue)
                    y += TopSpacing(prevKind.Value, block.Kind);

                if (!string.IsNullOrEmpty(block.AnchorId))
                {
                    if (!anchorsExact.ContainsKey(block.AnchorId))
                        anchorsExact[block.AnchorId] = y;
                    if (!anchorsIgnoreCase.ContainsKey(block.AnchorId))
                        anchorsIgnoreCase[block.AnchorId] = y;
                }

                int contentLeft = px;
                int contentRight = vw - px;
                if (contentRight < contentLeft + 16)
                    contentRight = contentLeft + 16;

                if (block.Kind == FlowBlockKind.Picture)
                {
                    int slotWidth = Math.Max(1, contentRight - contentLeft);
                    int pixelWidth = 0;
                    int pixelHeight = 0;
                    bool hasBytes = false;
                    string fault = block.PictureFault;
                    if (block.PictureBytes != null)
                    {
                        string decodeFault;
                        int decodedW;
                        int decodedH;
                        if (FlowPicture.TryDecode(block.PictureBytes, out decodedW, out decodedH, out decodeFault))
                        {
                            pixelWidth = decodedW;
                            pixelHeight = decodedH;
                            hasBytes = true;
                        }
                        else
                        {
                            hasBytes = false;
                            if (!string.IsNullOrEmpty(decodeFault))
                                fault = decodeFault;
                        }
                    }

                    Size picSize = FlowPicture.LayoutSize(
                        slotWidth,
                        pixelWidth,
                        pixelHeight,
                        block.PictureWidthHint,
                        block.PictureHeightHint,
                        hasBytes);
                    int picW = picSize.Width;
                    int picH = picSize.Height;
                    if (picW < 1) picW = 1;
                    if (picW > slotWidth) picW = slotWidth;
                    if (picH < 1) picH = 1;

                    int pictureLink = -1;
                    if (block.Runs != null)
                    {
                        for (int ri = 0; ri < block.Runs.Count; ri++)
                        {
                            FlowRun run = block.Runs[ri];
                            if (run == null) continue;
                            if (run.Kind != FlowRunKind.Link) continue;
                            if (string.IsNullOrEmpty(run.Target)) continue;

                            pictureLink = linkTargets.Count;
                            string label = run.Text;
                            if (string.IsNullOrEmpty(label))
                                label = block.PictureAlt;
                            if (string.IsNullOrEmpty(label))
                                label = "image";
                            linkTargets.Add(run.Target);
                            linkLabels.Add(label);
                            linkBounds.Add(new Rectangle(contentLeft, y, picW, picH));
                            linkHasBounds.Add(true);
                            break;
                        }
                    }

                    pictures.Add(new LayoutDecoration
                    {
                        Kind = DecorationKind.Picture,
                        Bounds = new Rectangle(contentLeft, y, picW, picH),
                        PictureBytes = hasBytes ? block.PictureBytes : null,
                        PictureAlt = block.PictureAlt,
                        PictureFault = fault,
                        LinkIndex = pictureLink
                    });
                    y += picH;
                    prevKind = block.Kind;
                    continue;
                }

                if (block.Kind == FlowBlockKind.NavBar)
                {
                    int barPadX = 10;
                    int barPadY = 6;
                    int boxLeft = contentLeft;
                    int boxWidth = Math.Max(24, contentRight - contentLeft);
                    int innerLeft = boxLeft + barPadX;
                    int innerWidth = Math.Max(8, boxWidth - barPadX * 2);
                    int boxTop = y;
                    int textY = boxTop + barPadY;

                    textY = LayoutNavBar(
                        block, g, innerLeft, innerWidth, textY,
                        segments, linkSegments, linkTargets, linkLabels, linkBounds, linkHasBounds);

                    int minH = barPadY * 2 + FlowFontCache.GetLineHeight(g, FlowFontCache.GetFont(FlowBlockKind.NavBar, FlowRunKind.Plain));
                    int boxHeight = Math.Max(minH, (textY - boxTop) + barPadY);
                    decorations.Add(new LayoutDecoration
                    {
                        Kind = DecorationKind.NavBarBox,
                        Bounds = new Rectangle(boxLeft, boxTop, boxWidth, boxHeight)
                    });
                    y = boxTop + boxHeight;
                    prevKind = block.Kind;
                    continue;
                }

                if (block.Kind == FlowBlockKind.Rule)
                {
                    int ruleY = y + 6;
                    decorations.Add(new LayoutDecoration
                    {
                        Kind = DecorationKind.Rule,
                        Bounds = new Rectangle(contentLeft, ruleY, Math.Max(1, contentRight - contentLeft), 1)
                    });
                    y += 14;
                    prevKind = block.Kind;
                    continue;
                }

                if (block.Kind == FlowBlockKind.Preformatted)
                {
                    int boxPadX = 12;
                    int boxPadY = 9;
                    int boxLeft = contentLeft;
                    int boxWidth = Math.Max(24, contentRight - contentLeft);
                    int innerLeft = boxLeft + boxPadX;
                    int innerWidth = Math.Max(16, boxWidth - boxPadX * 2);
                    int boxTop = y;
                    int textY = boxTop + boxPadY;

                    textY = LayoutPreformattedBlock(
                        block, g, innerLeft, innerWidth, textY,
                        segments, linkSegments, linkTargets, linkLabels, linkBounds, linkHasBounds);

                    int boxHeight = Math.Max(boxPadY * 2 + FlowFontCache.GetLineHeight(g, FlowFontCache.GetFont(FlowBlockKind.Preformatted, FlowRunKind.Plain)), (textY - boxTop) + boxPadY);
                    decorations.Add(new LayoutDecoration
                    {
                        Kind = DecorationKind.PreBox,
                        Bounds = new Rectangle(boxLeft, boxTop, boxWidth, boxHeight)
                    });
                    y = boxTop + boxHeight;
                    prevKind = block.Kind;
                    continue;
                }

                int boxStartY = y;
                int blockLeft = contentLeft;
                int blockRight = contentRight;
                int noticePadX = 0;
                int noticePadY = 0;

                if (block.Kind == FlowBlockKind.Notice)
                {
                    noticePadX = 14;
                    noticePadY = 9;
                    blockLeft = contentLeft + noticePadX + 3; // leave room for left accent bar
                    blockRight = Math.Max(blockLeft + 16, contentRight - noticePadX);
                    y += noticePadY;
                }
                else if (block.Kind == FlowBlockKind.ListItem)
                {
                    int desiredIndent = 24 + block.IndentLevel * 20;
                    int maxIndent = Math.Max(0, (contentRight - contentLeft) - 64);
                    int actualIndent = Math.Min(desiredIndent, maxIndent);
                    blockLeft = contentLeft + actualIndent;

                    string bulletText = !string.IsNullOrEmpty(block.Bullet) ? block.Bullet : "\u2022";
                    Font bulletFont = FlowFontCache.GetBulletFont();
                    Size bsz = FlowFontCache.Measure(g, bulletText, bulletFont);
                    int bulletX = Math.Max(contentLeft, blockLeft - bsz.Width - 7);
                    decorations.Add(new LayoutDecoration
                    {
                        Kind = DecorationKind.Bullet,
                        Bounds = new Rectangle(bulletX, y, bsz.Width, bsz.Height),
                        Text = bulletText,
                        Font = bulletFont
                    });
                }

                int availWidth = Math.Max(16, blockRight - blockLeft);
                int endY = LayoutInlineBlock(
                    block, g, blockLeft, availWidth, y,
                    segments, linkSegments, linkTargets, linkLabels, linkBounds, linkHasBounds);

                if (block.Kind == FlowBlockKind.Notice)
                {
                    int minH = noticePadY * 2 + FlowFontCache.GetLineHeight(g, FlowFontCache.GetFont(FlowBlockKind.Notice, FlowRunKind.Plain));
                    int boxH = Math.Max(minH, (endY - boxStartY) + noticePadY);
                    decorations.Add(new LayoutDecoration
                    {
                        Kind = DecorationKind.NoticeBox,
                        Bounds = new Rectangle(contentLeft, boxStartY, Math.Max(24, contentRight - contentLeft), boxH)
                    });
                    y = boxStartY + boxH;
                }
                else
                {
                    y = endY;
                }

                prevKind = block.Kind;
            }

            for (int i = 0; i < linkTargets.Count; i++)
            {
                Rectangle bounds = linkHasBounds[i] ? linkBounds[i] : Rectangle.Empty;
                links.Add(new FlowLinkHit(i, linkTargets[i], linkLabels[i], bounds));
            }

            int totalHeight = y + py;
            return new FlowLayout(vw, totalHeight, links, decorations, segments, linkSegments, pictures, anchorsExact, anchorsIgnoreCase);
        }

        private static int TopSpacing(FlowBlockKind prev, FlowBlockKind current)
        {
            switch (current)
            {
                case FlowBlockKind.Heading1:
                    return 22;
                case FlowBlockKind.Heading2:
                    return 18;
                case FlowBlockKind.Heading3:
                    return 14;
                case FlowBlockKind.Heading4:
                    return 11;
                case FlowBlockKind.ListItem:
                    return prev == FlowBlockKind.ListItem ? 4 : 10;
                case FlowBlockKind.Rule:
                    return 12;
                case FlowBlockKind.Preformatted:
                case FlowBlockKind.Notice:
                case FlowBlockKind.Picture:
                    return 12;
                case FlowBlockKind.NavBar:
                    return prev == FlowBlockKind.NavBar ? 6 : 8;
                default:
                    if (prev == FlowBlockKind.Heading1 || prev == FlowBlockKind.Heading2)
                        return 8;
                    if (prev == FlowBlockKind.Heading3 || prev == FlowBlockKind.Heading4)
                        return 6;
                    return 11;
            }
        }

        private static int LineGapFor(FlowBlockKind kind)
        {
            switch (kind)
            {
                case FlowBlockKind.Heading1:
                case FlowBlockKind.Heading2:
                    return 4;
                case FlowBlockKind.Preformatted:
                    return 2;
                default:
                    return 4;
            }
        }

        private static int LayoutPreformattedBlock(
            FlowBlock block,
            Graphics g,
            int innerLeft,
            int innerWidth,
            int startY,
            List<LayoutSegment> segments,
            List<LayoutSegment> linkSegments,
            List<string> linkTargets,
            List<string> linkLabels,
            List<Rectangle> linkBounds,
            List<bool> linkHasBounds)
        {
            Font baseFont = FlowFontCache.GetFont(FlowBlockKind.Preformatted, FlowRunKind.Plain);
            int lineHeight = FlowFontCache.GetLineHeight(g, baseFont);
            int lineGap = LineGapFor(FlowBlockKind.Preformatted);
            int y = startY;
            int cursorX = innerLeft;
            bool drewAny = false;

            for (int ri = 0; ri < block.Runs.Count; ri++)
            {
                FlowRun run = block.Runs[ri];
                if (run == null) continue;

                int linkIndex = -1;
                if (run.Kind == FlowRunKind.Link)
                {
                    linkIndex = linkTargets.Count;
                    linkTargets.Add(run.Target != null ? run.Target : "");
                    linkLabels.Add(run.Text != null ? run.Text : "");
                    linkBounds.Add(Rectangle.Empty);
                    linkHasBounds.Add(false);
                }

                Font font = FlowFontCache.GetFont(FlowBlockKind.Preformatted, run.Kind);
                string normalized = NormalizeNewlines(run.Text).Replace("\t", "    ");
                string[] rawLines = normalized.Split('\n');

                for (int li = 0; li < rawLines.Length; li++)
                {
                    if (li > 0)
                    {
                        y += lineHeight + lineGap;
                        cursorX = innerLeft;
                    }

                    string piece = rawLines[li];
                    drewAny = true;
                    int offset = 0;
                    while (offset < piece.Length)
                    {
                        int remWidth = (innerLeft + innerWidth) - cursorX;
                        if (remWidth <= 0)
                        {
                            y += lineHeight + lineGap;
                            cursorX = innerLeft;
                            remWidth = innerWidth;
                        }

                        string remaining = piece.Substring(offset);
                        int take = FitPrefixLength(g, remaining, font, remWidth, cursorX == innerLeft);
                        if (take == 0)
                        {
                            // Start a fresh line and force progress
                            y += lineHeight + lineGap;
                            cursorX = innerLeft;
                            take = FitPrefixLength(g, remaining, font, innerWidth, true);
                        }

                        string chunk = remaining.Substring(0, take);
                        Size sz = MeasurePreservingSpaces(g, chunk, font);
                        int h = Math.Max(lineHeight, sz.Height);

                        var seg = new LayoutSegment
                        {
                            BlockKind = FlowBlockKind.Preformatted,
                            RunKind = run.Kind,
                            Text = chunk,
                            Font = font,
                            Bounds = new Rectangle(cursorX, y, sz.Width, h),
                            LinkIndex = linkIndex,
                            CodePadX = 0
                        };
                        segments.Add(seg);
                        if (linkIndex >= 0)
                        {
                            linkSegments.Add(seg);
                            UpdateLinkBounds(linkBounds, linkHasBounds, linkIndex, seg.Bounds);
                        }

                        cursorX += sz.Width;
                        offset += take;
                    }
                }
            }

            if (drewAny)
                y += lineHeight;
            else
                y += lineHeight;

            return y;
        }

        private static int LayoutNavBar(
            FlowBlock block,
            Graphics g,
            int innerLeft,
            int innerWidth,
            int startY,
            List<LayoutSegment> segments,
            List<LayoutSegment> linkSegments,
            List<string> linkTargets,
            List<string> linkLabels,
            List<Rectangle> linkBounds,
            List<bool> linkHasBounds)
        {
            Font sepFont = FlowFontCache.GetFont(FlowBlockKind.NavBar, FlowRunKind.Plain);
            string sepText = " \u00B7 ";
            Size sepSize = FlowFontCache.Measure(g, sepText, sepFont);
            int sepW = sepSize.Width > 0 ? sepSize.Width : 12;

            var pieces = new List<NavPiece>();
            if (block.Runs != null)
            {
                bool needSep = false;
                for (int ri = 0; ri < block.Runs.Count; ri++)
                {
                    FlowRun run = block.Runs[ri];
                    if (run == null) continue;
                    if (string.IsNullOrEmpty(run.Text)) continue;
                    if (IsWhitespaceOnly(run.Text)) continue;

                    if (needSep)
                    {
                        pieces.Add(new NavPiece
                        {
                            Text = sepText,
                            Font = sepFont,
                            RunKind = FlowRunKind.Plain,
                            LinkIndex = -1,
                            Width = sepW,
                            IsSeparator = true
                        });
                    }

                    int linkIndex = -1;
                    if (run.Kind == FlowRunKind.Link && !string.IsNullOrEmpty(run.Target))
                    {
                        linkIndex = linkTargets.Count;
                        linkTargets.Add(run.Target);
                        string label = run.Text;
                        if (string.IsNullOrEmpty(label))
                            label = run.Target;
                        linkLabels.Add(label);
                        linkBounds.Add(Rectangle.Empty);
                        linkHasBounds.Add(false);
                    }

                    Font font = FlowFontCache.GetFont(FlowBlockKind.NavBar, run.Kind);
                    pieces.Add(new NavPiece
                    {
                        Text = run.Text,
                        Font = font,
                        RunKind = run.Kind,
                        LinkIndex = linkIndex,
                        Width = 0,
                        IsSeparator = false
                    });
                    needSep = true;
                }
            }

            int lineHeight = FlowFontCache.GetLineHeight(g, sepFont);
            int lineGap = 3;
            int y = startY;
            int cursorX = innerLeft;
            int right = innerLeft + innerWidth;
            bool drewAny = false;

            for (int pi = 0; pi < pieces.Count; pi++)
            {
                NavPiece piece = pieces[pi];
                if (piece.IsSeparator)
                {
                    int nextW = 0;
                    if (pi + 1 < pieces.Count)
                        nextW = MeasureNavPiece(g, pieces[pi + 1], innerWidth);
                    if (cursorX > innerLeft && cursorX + piece.Width + nextW > right)
                    {
                        y += lineHeight + lineGap;
                        cursorX = innerLeft;
                        continue;
                    }
                    if (cursorX == innerLeft)
                        continue;

                    int sepH = sepSize.Height > 0 ? sepSize.Height : lineHeight;
                    int h = Math.Max(lineHeight, sepH);
                    segments.Add(new LayoutSegment
                    {
                        BlockKind = FlowBlockKind.NavBar,
                        RunKind = FlowRunKind.Plain,
                        Text = piece.Text,
                        Font = piece.Font,
                        Bounds = new Rectangle(cursorX, y, piece.Width, h),
                        LinkIndex = -1,
                        CodePadX = 0
                    });
                    cursorX += piece.Width;
                    drewAny = true;
                    continue;
                }

                string remaining = piece.Text;
                int offset = 0;
                while (offset < remaining.Length)
                {
                    int remWidth = right - cursorX;
                    if (remWidth < 4 && cursorX > innerLeft)
                    {
                        y += lineHeight + lineGap;
                        cursorX = innerLeft;
                        remWidth = innerWidth;
                    }

                    string tail = remaining.Substring(offset);
                    int take = FitPrefixLength(g, tail, piece.Font, Math.Max(4, remWidth), cursorX == innerLeft);
                    if (take == 0)
                    {
                        y += lineHeight + lineGap;
                        cursorX = innerLeft;
                        take = FitPrefixLength(g, tail, piece.Font, innerWidth, true);
                    }
                    if (take <= 0)
                        break;

                    string chunk = tail.Substring(0, take);
                    Size sz = FlowFontCache.Measure(g, chunk, piece.Font);
                    int h = Math.Max(lineHeight, sz.Height);
                    int drawW = sz.Width;
                    if (drawW < 1) drawW = 1;
                    if (cursorX + drawW > right && cursorX == innerLeft)
                        drawW = Math.Max(1, right - cursorX);

                    var seg = new LayoutSegment
                    {
                        BlockKind = FlowBlockKind.NavBar,
                        RunKind = piece.RunKind,
                        Text = chunk,
                        Font = piece.Font,
                        Bounds = new Rectangle(cursorX, y, drawW, h),
                        LinkIndex = piece.LinkIndex,
                        CodePadX = 0
                    };
                    segments.Add(seg);
                    if (piece.LinkIndex >= 0)
                    {
                        linkSegments.Add(seg);
                        UpdateLinkBounds(linkBounds, linkHasBounds, piece.LinkIndex, seg.Bounds);
                    }

                    cursorX += drawW;
                    offset += take;
                    drewAny = true;
                    if (offset < remaining.Length && cursorX >= right)
                    {
                        y += lineHeight + lineGap;
                        cursorX = innerLeft;
                    }
                }
            }

            if (drewAny)
                y += lineHeight;
            else
                y += lineHeight;
            return y;
        }

        private static int MeasureNavPiece(Graphics g, NavPiece piece, int innerWidth)
        {
            if (piece == null) return 0;
            if (piece.IsSeparator) return piece.Width;
            Size sz = FlowFontCache.Measure(g, piece.Text, piece.Font);
            int w = sz.Width;
            if (w > innerWidth) w = innerWidth;
            if (w < 1) w = 1;
            return w;
        }

        private static bool IsWhitespaceOnly(string text)
        {
            if (string.IsNullOrEmpty(text)) return true;
            for (int i = 0; i < text.Length; i++)
            {
                if (!char.IsWhiteSpace(text[i]))
                    return false;
            }
            return true;
        }

        private sealed class NavPiece
        {
            public string Text;
            public Font Font;
            public FlowRunKind RunKind;
            public int LinkIndex;
            public int Width;
            public bool IsSeparator;
        }
        private static int LayoutInlineBlock(
            FlowBlock block,
            Graphics g,
            int blockLeft,
            int availWidth,
            int startY,
            List<LayoutSegment> segments,
            List<LayoutSegment> linkSegments,
            List<string> linkTargets,
            List<string> linkLabels,
            List<Rectangle> linkBounds,
            List<bool> linkHasBounds)
        {
            var tokens = TokenizeRuns(block.Runs, linkTargets, linkLabels, linkBounds, linkHasBounds);
            Font defaultFont = FlowFontCache.GetFont(block.Kind, FlowRunKind.Plain);
            int defaultLineHeight = FlowFontCache.GetLineHeight(g, defaultFont);
            int lineGap = LineGapFor(block.Kind);

            if (tokens.Count == 0)
                return startY + defaultLineHeight;

            int y = startY;
            int lineStartX = blockLeft;
            int cursorX = lineStartX;
            var currentLine = new List<LayoutSegment>();
            int currentLineHeight = defaultLineHeight;
            bool hasPendingSpace = false;
            InlineToken pendingSpaceToken = null;

            for (int ti = 0; ti < tokens.Count; ti++)
            {
                InlineToken tok = tokens[ti];
                if (tok.IsLineBreak)
                {
                    FlushLine(currentLine, y, currentLineHeight, segments, linkSegments, linkBounds, linkHasBounds);
                    y += currentLineHeight + lineGap;
                    cursorX = lineStartX;
                    currentLineHeight = defaultLineHeight;
                    hasPendingSpace = false;
                    pendingSpaceToken = null;
                    continue;
                }

                if (tok.IsSpace)
                {
                    if (currentLine.Count > 0)
                    {
                        hasPendingSpace = true;
                        pendingSpaceToken = tok;
                    }
                    continue;
                }

                Font font = FlowFontCache.GetFont(block.Kind, tok.RunKind);
                int codePadX = tok.RunKind == FlowRunKind.Code ? 3 : 0;
                int spaceWidth = 0;
                Font spaceFont = font;
                if (hasPendingSpace && pendingSpaceToken != null)
                {
                    spaceFont = FlowFontCache.GetFont(block.Kind, pendingSpaceToken.RunKind);
                    spaceWidth = FlowFontCache.MeasureSpaceWidth(g, spaceFont);
                }

                Size tokenSize = FlowFontCache.Measure(g, tok.Text, font);
                int totalTokenWidth = tokenSize.Width + codePadX * 2;
                int remWidth = (lineStartX + availWidth) - cursorX;

                // If it fits on the current line (including pending space), place it directly.
                if (currentLine.Count > 0 && (spaceWidth + totalTokenWidth) <= remWidth)
                {
                    if (hasPendingSpace && pendingSpaceToken != null)
                    {
                        AppendSpaceIfLinked(block.Kind, pendingSpaceToken, spaceFont, cursorX, spaceWidth, defaultLineHeight, currentLine);
                        cursorX += spaceWidth;
                        hasPendingSpace = false;
                        pendingSpaceToken = null;
                    }

                    var seg = new LayoutSegment
                    {
                        BlockKind = block.Kind,
                        RunKind = tok.RunKind,
                        Text = tok.Text,
                        Font = font,
                        Bounds = new Rectangle(cursorX, 0, totalTokenWidth, tokenSize.Height),
                        LinkIndex = tok.LinkIndex,
                        CodePadX = codePadX
                    };
                    currentLine.Add(seg);
                    if (tokenSize.Height > currentLineHeight)
                        currentLineHeight = tokenSize.Height;
                    cursorX += totalTokenWidth;
                    continue;
                }

                // If current line has items and token does not fit, wrap to a new line first.
                if (currentLine.Count > 0)
                {
                    FlushLine(currentLine, y, currentLineHeight, segments, linkSegments, linkBounds, linkHasBounds);
                    y += currentLineHeight + lineGap;
                    cursorX = lineStartX;
                    currentLineHeight = defaultLineHeight;
                    hasPendingSpace = false;
                    pendingSpaceToken = null;
                }

                // Now we are at start of a fresh line. If the token fits within availWidth, place it whole.
                if (totalTokenWidth <= availWidth)
                {
                    var seg = new LayoutSegment
                    {
                        BlockKind = block.Kind,
                        RunKind = tok.RunKind,
                        Text = tok.Text,
                        Font = font,
                        Bounds = new Rectangle(cursorX, 0, totalTokenWidth, tokenSize.Height),
                        LinkIndex = tok.LinkIndex,
                        CodePadX = codePadX
                    };
                    currentLine.Add(seg);
                    if (tokenSize.Height > currentLineHeight)
                        currentLineHeight = tokenSize.Height;
                    cursorX += totalTokenWidth;
                    continue;
                }

                // Otherwise, token is an unbroken long token wider than availWidth:
                // split it cleanly into chunks that each fit inside availWidth.
                string remaining = tok.Text;
                int maxTextWidth = Math.Max(4, availWidth - codePadX * 2);
                int offset = 0;
                while (offset < remaining.Length)
                {
                    if (currentLine.Count > 0)
                    {
                        FlushLine(currentLine, y, currentLineHeight, segments, linkSegments, linkBounds, linkHasBounds);
                        y += currentLineHeight + lineGap;
                        cursorX = lineStartX;
                        currentLineHeight = defaultLineHeight;
                    }

                    string tail = remaining.Substring(offset);
                    int take = FitPrefixLength(g, tail, font, maxTextWidth, true);
                    string chunk = tail.Substring(0, take);
                    Size chunkSize = FlowFontCache.Measure(g, chunk, font);
                    int chunkTotalWidth = chunkSize.Width + codePadX * 2;

                    var seg = new LayoutSegment
                    {
                        BlockKind = block.Kind,
                        RunKind = tok.RunKind,
                        Text = chunk,
                        Font = font,
                        Bounds = new Rectangle(cursorX, 0, chunkTotalWidth, chunkSize.Height),
                        LinkIndex = tok.LinkIndex,
                        CodePadX = codePadX
                    };
                    currentLine.Add(seg);
                    if (chunkSize.Height > currentLineHeight)
                        currentLineHeight = chunkSize.Height;
                    cursorX += chunkTotalWidth;
                    offset += take;
                }
            }

            if (currentLine.Count > 0)
            {
                FlushLine(currentLine, y, currentLineHeight, segments, linkSegments, linkBounds, linkHasBounds);
                y += currentLineHeight;
            }
            else if (y == startY)
            {
                y += defaultLineHeight;
            }

            return y;
        }

        private static void AppendSpaceIfLinked(
            FlowBlockKind blockKind,
            InlineToken spaceToken,
            Font spaceFont,
            int cursorX,
            int spaceWidth,
            int lineHeight,
            List<LayoutSegment> currentLine)
        {
            // Keep link hover/underline continuous across spaces inside the same link run.
            if (spaceToken.LinkIndex >= 0 && currentLine.Count > 0)
            {
                LayoutSegment prev = currentLine[currentLine.Count - 1];
                if (prev.LinkIndex == spaceToken.LinkIndex)
                {
                    currentLine.Add(new LayoutSegment
                    {
                        BlockKind = blockKind,
                        RunKind = FlowRunKind.Link,
                        Text = " ",
                        Font = spaceFont,
                        Bounds = new Rectangle(cursorX, 0, spaceWidth, prev.Bounds.Height > 0 ? prev.Bounds.Height : lineHeight),
                        LinkIndex = spaceToken.LinkIndex,
                        CodePadX = 0
                    });
                }
            }
        }

        private static void FlushLine(
            List<LayoutSegment> line,
            int lineY,
            int lineHeight,
            List<LayoutSegment> allSegments,
            List<LayoutSegment> linkSegments,
            List<Rectangle> linkBounds,
            List<bool> linkHasBounds)
        {
            if (line.Count == 0)
                return;

            // Merge adjacent segments on the same line that belong to the same run/style/link
            // to keep hit-testing and underline/focus rendering clean and contiguous.
            for (int i = 0; i < line.Count; i++)
            {
                LayoutSegment seg = line[i];
                int drawY = lineY + Math.Max(0, lineHeight - seg.Bounds.Height);
                seg.Bounds = new Rectangle(seg.Bounds.X, drawY, seg.Bounds.Width, seg.Bounds.Height);

                if (allSegments.Count > 0 && seg.RunKind != FlowRunKind.Code)
                {
                    LayoutSegment prev = allSegments[allSegments.Count - 1];
                    bool sameLineAndStyle =
                        prev.Bounds.Y == seg.Bounds.Y &&
                        prev.Bounds.Right == seg.Bounds.X &&
                        prev.BlockKind == seg.BlockKind &&
                        prev.RunKind == seg.RunKind &&
                        prev.LinkIndex == seg.LinkIndex &&
                        object.ReferenceEquals(prev.Font, seg.Font);

                    if (sameLineAndStyle)
                    {
                        prev.Text = prev.Text + seg.Text;
                        prev.Bounds = new Rectangle(
                            prev.Bounds.X,
                            Math.Min(prev.Bounds.Y, seg.Bounds.Y),
                            prev.Bounds.Width + seg.Bounds.Width,
                            Math.Max(prev.Bounds.Height, seg.Bounds.Height));
                        if (prev.LinkIndex >= 0)
                            UpdateLinkBounds(linkBounds, linkHasBounds, prev.LinkIndex, prev.Bounds);
                        continue;
                    }
                }

                allSegments.Add(seg);
                if (seg.LinkIndex >= 0)
                {
                    linkSegments.Add(seg);
                    UpdateLinkBounds(linkBounds, linkHasBounds, seg.LinkIndex, seg.Bounds);
                }
            }

            line.Clear();
        }

        private static void UpdateLinkBounds(List<Rectangle> linkBounds, List<bool> linkHasBounds, int linkIndex, Rectangle rect)
        {
            if (linkIndex < 0 || linkIndex >= linkBounds.Count)
                return;
            if (!linkHasBounds[linkIndex])
            {
                linkBounds[linkIndex] = rect;
                linkHasBounds[linkIndex] = true;
            }
            else
            {
                linkBounds[linkIndex] = Rectangle.Union(linkBounds[linkIndex], rect);
            }
        }

        private static List<InlineToken> TokenizeRuns(
            List<FlowRun> runs,
            List<string> linkTargets,
            List<string> linkLabels,
            List<Rectangle> linkBounds,
            List<bool> linkHasBounds)
        {
            var tokens = new List<InlineToken>();
            if (runs == null) return tokens;

            for (int ri = 0; ri < runs.Count; ri++)
            {
                FlowRun run = runs[ri];
                if (run == null) continue;

                int linkIndex = -1;
                if (run.Kind == FlowRunKind.Link)
                {
                    linkIndex = linkTargets.Count;
                    linkTargets.Add(run.Target != null ? run.Target : "");
                    linkLabels.Add(run.Text != null ? run.Text : "");
                    linkBounds.Add(Rectangle.Empty);
                    linkHasBounds.Add(false);
                }

                string text = NormalizeNewlines(run.Text);
                int i = 0;
                while (i < text.Length)
                {
                    char ch = text[i];
                    if (ch == '\n')
                    {
                        tokens.Add(new InlineToken
                        {
                            RunKind = run.Kind,
                            Text = "\n",
                            LinkIndex = linkIndex,
                            IsLineBreak = true
                        });
                        i++;
                        continue;
                    }

                    if (char.IsWhiteSpace(ch))
                    {
                        while (i < text.Length && text[i] != '\n' && char.IsWhiteSpace(text[i]))
                            i++;
                        tokens.Add(new InlineToken
                        {
                            RunKind = run.Kind,
                            Text = " ",
                            LinkIndex = linkIndex,
                            IsSpace = true
                        });
                        continue;
                    }

                    int start = i;
                    while (i < text.Length && !char.IsWhiteSpace(text[i]))
                        i++;
                    tokens.Add(new InlineToken
                    {
                        RunKind = run.Kind,
                        Text = text.Substring(start, i - start),
                        LinkIndex = linkIndex
                    });
                }
            }

            return tokens;
        }

        private static string NormalizeNewlines(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOf('\r') < 0) return s;
            return s.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private static Size MeasurePreservingSpaces(Graphics g, string text, Font font)
        {
            if (string.IsNullOrEmpty(text))
                return new Size(0, FlowFontCache.GetLineHeight(g, font));

            // Count leading/trailing spaces because GDI DrawText may trim trailing spaces in some configurations.
            int lead = 0;
            while (lead < text.Length && text[lead] == ' ') lead++;
            int trail = 0;
            while (trail < text.Length - lead && text[text.Length - 1 - trail] == ' ') trail++;

            if (lead + trail == text.Length)
            {
                int sw = FlowFontCache.MeasureSpaceWidth(g, font);
                return new Size(sw * text.Length, FlowFontCache.GetLineHeight(g, font));
            }

            string core = text.Substring(lead, text.Length - lead - trail);
            Size coreSize = FlowFontCache.Measure(g, core, font);
            int spaceW = FlowFontCache.MeasureSpaceWidth(g, font);
            return new Size(coreSize.Width + (lead + trail) * spaceW, coreSize.Height);
        }

        private static int FitPrefixLength(Graphics g, string text, Font font, int maxWidth, bool forceAtLeastOne)
        {
            if (string.IsNullOrEmpty(text))
                return 0;

            Size full = MeasurePreservingSpaces(g, text, font);
            if (full.Width <= maxWidth)
                return text.Length;

            int lo = 1;
            int hi = text.Length;
            int best = 0;

            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) / 2);
                // Avoid splitting a UTF-16 surrogate pair
                if (mid < text.Length && char.IsHighSurrogate(text[mid - 1]) && char.IsLowSurrogate(text[mid]))
                {
                    if (mid + 1 <= hi) mid++;
                    else if (mid - 1 >= lo) mid--;
                }

                Size sz = MeasurePreservingSpaces(g, text.Substring(0, mid), font);
                if (sz.Width <= maxWidth)
                {
                    best = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            if (best == 0 && forceAtLeastOne)
            {
                if (text.Length >= 2 && char.IsHighSurrogate(text[0]) && char.IsLowSurrogate(text[1]))
                    return 2;
                return 1;
            }

            return best;
        }

        public FlowLinkHit HitTest(int docX, int docY)
        {
            for (int i = 0; i < _linkSegments.Count; i++)
            {
                LayoutSegment seg = _linkSegments[i];
                if (seg.Bounds.Contains(docX, docY))
                {
                    if (seg.LinkIndex >= 0 && seg.LinkIndex < Links.Count)
                        return Links[seg.LinkIndex];
                }
            }

            for (int p = 0; p < _pictures.Count; p++)
            {
                LayoutDecoration pic = _pictures[p];
                if (pic.LinkIndex < 0)
                    continue;
                if (!pic.Bounds.Contains(docX, docY))
                    continue;
                if (pic.LinkIndex < Links.Count)
                    return Links[pic.LinkIndex];
            }
            return null;
        }

        public int AnchorY(string anchorId)
        {
            if (string.IsNullOrEmpty(anchorId))
                return -1;

            int y;
            if (_anchorsExact.TryGetValue(anchorId, out y))
                return y;
            if (_anchorsIgnoreCase.TryGetValue(anchorId, out y))
                return y;

            if (anchorId.Length > 1 && anchorId[0] == '#')
            {
                string trimmed = anchorId.Substring(1);
                if (_anchorsExact.TryGetValue(trimmed, out y))
                    return y;
                if (_anchorsIgnoreCase.TryGetValue(trimmed, out y))
                    return y;
            }

            return -1;
        }

        internal int SegmentCount()
        {
            return _segments.Count;
        }

        internal int MaxSegmentRight()
        {
            int maxRight = 0;
            for (int i = 0; i < _segments.Count; i++)
            {
                if (_segments[i].Bounds.Right > maxRight)
                    maxRight = _segments[i].Bounds.Right;
            }
            return maxRight;
        }

        public void Paint(Graphics g, Rectangle viewport, int scrollY, int hoveredLinkIndex, int focusedLinkIndex)
        {
            Paint(g, viewport, scrollY, hoveredLinkIndex, focusedLinkIndex, FlowPalette.Midnight);
        }

        internal void Paint(Graphics g, Rectangle viewport, int scrollY, int hoveredLinkIndex, int focusedLinkIndex, FlowPalette palette)
        {
            if (g == null || viewport.Width <= 0 || viewport.Height <= 0)
                return;

            FlowPalette pal = palette != null ? palette : FlowPalette.Midnight;
            GraphicsState state = g.Save();
            try
            {
                g.SetClip(viewport);
                using (SolidBrush bg = new SolidBrush(pal.Back))
                {
                    g.FillRectangle(bg, viewport);
                }

                int visTop = scrollY - 64;
                int visBottom = scrollY + viewport.Height + 64;

                // 1. Decorations (rules, preformatted boxes, notice boxes, list bullets)
                for (int i = 0; i < _decorations.Count; i++)
                {
                    LayoutDecoration dec = _decorations[i];
                    if (dec.Bounds.Bottom < visTop || dec.Bounds.Top > visBottom)
                        continue;

                    Rectangle r = new Rectangle(
                        viewport.X + dec.Bounds.X,
                        viewport.Y + dec.Bounds.Y - scrollY,
                        dec.Bounds.Width,
                        dec.Bounds.Height);

                    if (dec.Kind == DecorationKind.Rule)
                    {
                        using (Pen p = new Pen(pal.Rule, 1f))
                        {
                            g.DrawLine(p, r.Left, r.Top, r.Right, r.Top);
                        }
                    }
                    else if (dec.Kind == DecorationKind.PreBox)
                    {
                        using (SolidBrush b = new SolidBrush(pal.CodeBg))
                        using (Pen p = new Pen(pal.Rule, 1f))
                        {
                            g.FillRectangle(b, r);
                            g.DrawRectangle(p, r.X, r.Y, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1));
                        }
                    }
                    else if (dec.Kind == DecorationKind.NoticeBox)
                    {
                        using (SolidBrush b = new SolidBrush(pal.NoticeBg))
                        using (Pen p = new Pen(pal.NoticeBorder, 1f))
                        using (SolidBrush accent = new SolidBrush(pal.Focus))
                        {
                            g.FillRectangle(b, r);
                            g.DrawRectangle(p, r.X, r.Y, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1));
                            g.FillRectangle(accent, r.X, r.Y, 3, r.Height);
                        }
                    }
                    else if (dec.Kind == DecorationKind.NavBarBox)
                    {
                        using (SolidBrush b = new SolidBrush(pal.NoticeBg))
                        using (Pen p = new Pen(pal.NoticeBorder, 1f))
                        {
                            g.FillRectangle(b, r);
                            g.DrawRectangle(p, r.X, r.Y, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1));
                        }
                    }
                    else if (dec.Kind == DecorationKind.Bullet)
                    {
                        TextRenderer.DrawText(g, dec.Text, dec.Font, new Point(r.X, r.Y), pal.Dim, FlowFontCache.DrawFlags);
                    }
                }

                for (int i = 0; i < _pictures.Count; i++)
                {
                    LayoutDecoration pic = _pictures[i];
                    if (pic.Bounds.Bottom < visTop || pic.Bounds.Top > visBottom)
                        continue;

                    Rectangle pr = new Rectangle(
                        viewport.X + pic.Bounds.X,
                        viewport.Y + pic.Bounds.Y - scrollY,
                        pic.Bounds.Width,
                        pic.Bounds.Height);
                    bool pictureFocused = pic.LinkIndex >= 0 && pic.LinkIndex == focusedLinkIndex;
                    Rectangle focusRect = new Rectangle(pr.X - 2, pr.Y - 1, pr.Width + 4, pr.Height + 2);
                    if (pictureFocused)
                    {
                        using (SolidBrush fb = new SolidBrush(Color.FromArgb(42, pal.Focus.R, pal.Focus.G, pal.Focus.B)))
                        {
                            g.FillRectangle(fb, focusRect);
                        }
                    }

                    FlowPicture.Paint(g, pr, pic.PictureBytes, pic.PictureAlt, pic.PictureFault, pal);

                    if (pictureFocused)
                    {
                        using (Pen fp = new Pen(pal.Focus, 1.5f))
                        {
                            g.DrawRectangle(fp, focusRect.X, focusRect.Y, Math.Max(0, focusRect.Width - 1), Math.Max(0, focusRect.Height - 1));
                        }
                    }
                }

                // 2. Text segments & links
                for (int i = 0; i < _segments.Count; i++)
                {
                    LayoutSegment seg = _segments[i];
                    if (seg.Bounds.Bottom < visTop || seg.Bounds.Top > visBottom)
                        continue;

                    Rectangle r = new Rectangle(
                        viewport.X + seg.Bounds.X,
                        viewport.Y + seg.Bounds.Y - scrollY,
                        seg.Bounds.Width,
                        seg.Bounds.Height);

                    if (seg.RunKind == FlowRunKind.Code && seg.BlockKind != FlowBlockKind.Preformatted)
                    {
                        using (SolidBrush cb = new SolidBrush(pal.CodeBg))
                        {
                            g.FillRectangle(cb, r.X, r.Y, r.Width, r.Height);
                        }
                    }

                    bool isLink = seg.RunKind == FlowRunKind.Link && seg.LinkIndex >= 0;
                    bool isHovered = isLink && seg.LinkIndex == hoveredLinkIndex;
                    bool isFocused = isLink && seg.LinkIndex == focusedLinkIndex;

                    if (isFocused)
                    {
                        Rectangle focusRect = new Rectangle(r.X - 2, r.Y - 1, r.Width + 4, r.Height + 2);
                        using (SolidBrush fb = new SolidBrush(Color.FromArgb(42, pal.Focus.R, pal.Focus.G, pal.Focus.B)))
                        using (Pen fp = new Pen(pal.Focus, 1.5f))
                        {
                            g.FillRectangle(fb, focusRect);
                            g.DrawRectangle(fp, focusRect.X, focusRect.Y, Math.Max(0, focusRect.Width - 1), Math.Max(0, focusRect.Height - 1));
                        }
                    }

                    Color fg = pal.Text;
                    if (isLink)
                    {
                        fg = isHovered ? pal.LinkHover : pal.Link;
                    }
                    else if (seg.BlockKind == FlowBlockKind.Heading1 || seg.BlockKind == FlowBlockKind.Heading2)
                    {
                        fg = Color.FromArgb(244, 244, 252);
                    }
                    else if (seg.BlockKind == FlowBlockKind.Notice)
                    {
                        fg = pal.Text;
                    }

                    TextRenderer.DrawText(
                        g,
                        seg.Text,
                        seg.Font,
                        new Point(r.X + seg.CodePadX, r.Y),
                        fg,
                        FlowFontCache.DrawFlags);

                    if (isLink)
                    {
                        int underlineY = r.Bottom - 2;
                        using (Pen ul = new Pen(fg, isHovered ? 1.5f : 1f))
                        {
                            g.DrawLine(ul, r.Left, underlineY, r.Right, underlineY);
                        }
                    }
                }
            }
            finally
            {
                g.Restore(state);
            }
        }
    }

    public sealed class FlowSurfaceControl : Control
    {
        private const int ScrollbarWidth = 12;
        private const int DefaultPaddingX = 24;
        private const int DefaultPaddingY = 18;

        public event Action<string> LinkActivated;
        public event Action<string> LinkHovered;

        private FlowDocument _document;
        private FlowLayout _layout;
        private FlowPalette _palette;
        private int _scrollY;
        private int _hoveredLinkIndex;
        private int _focusedLinkIndex;
        private int _pressedLinkIndex;
        private bool _hoveringScrollbar;
        private bool _draggingThumb;
        private int _dragStartY;
        private int _dragStartScrollY;

        public FlowSurfaceControl()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.Selectable,
                true);

            TabStop = true;
            _palette = FlowPalette.Midnight;
            BackColor = _palette.Back;
            ForeColor = _palette.Text;
            _hoveredLinkIndex = -1;
            _focusedLinkIndex = -1;
            _pressedLinkIndex = -1;
        }

        public FlowDocument Document
        {
            get { return _document; }
            set
            {
                _document = value;
                _scrollY = 0;
                _focusedLinkIndex = -1;
                _pressedLinkIndex = -1;
                SetHoveredLink(-1);
                RecomputeLayout();
                Invalidate();
            }
        }

        public int ScrollY
        {
            get { return _scrollY; }
            set
            {
                int clamped = ClampScroll(value);
                if (clamped != _scrollY)
                {
                    _scrollY = clamped;
                    Invalidate();
                }
            }
        }

        public int MaxScrollY
        {
            get
            {
                EnsureLayout();
                int vh = EffectiveViewportHeight();
                return Math.Max(0, _layout.ContentHeight - vh);
            }
        }

        public int FocusedLinkIndex
        {
            get { return _focusedLinkIndex; }
            set
            {
                EnsureLayout();
                int next;
                if (value < 0 || _layout.Links.Count == 0)
                    next = -1;
                else if (value >= _layout.Links.Count)
                    next = _layout.Links.Count - 1;
                else
                    next = value;

                if (next != _focusedLinkIndex)
                {
                    _focusedLinkIndex = next;
                    Invalidate();
                }
            }
        }

        public FlowLayout CurrentLayout
        {
            get
            {
                EnsureLayout();
                return _layout;
            }
        }

        public bool ScrollToAnchor(string anchorId)
        {
            EnsureLayout();
            int y = _layout.AnchorY(anchorId);
            if (y < 0)
                return false;
            ScrollY = y;
            return true;
        }

        public void ScrollBy(int deltaY)
        {
            ScrollY = _scrollY + deltaY;
        }

        // Recompute after picture bytes arrive. Does not reset ScrollY; only clamps it.
        public void RefreshPictures()
        {
            RecomputeLayout();
            Invalidate();
        }

        private int EffectiveViewportWidth()
        {
            int w = ClientSize.Width > 0 ? ClientSize.Width : Width;
            if (w <= 0) w = 640;
            return Math.Max(40, w - ScrollbarWidth);
        }

        private int EffectiveViewportHeight()
        {
            int h = ClientSize.Height > 0 ? ClientSize.Height : Height;
            if (h <= 0) h = 480;
            return h;
        }

        private int EffectivePaddingX(int layoutWidth)
        {
            if (layoutWidth < 160) return 8;
            if (layoutWidth < 280) return 14;
            return DefaultPaddingX;
        }

        private void EnsureLayout()
        {
            if (_layout == null)
                RecomputeLayout();
        }

        private void RecomputeLayout()
        {
            int layoutW = EffectiveViewportWidth();
            int padX = EffectivePaddingX(layoutW);

            if (IsHandleCreated)
            {
                using (Graphics g = CreateGraphics())
                {
                    _layout = FlowLayout.Compute(_document, g, layoutW, padX, DefaultPaddingY);
                }
            }
            else
            {
                using (Bitmap bmp = new Bitmap(1, 1))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    _layout = FlowLayout.Compute(_document, g, layoutW, padX, DefaultPaddingY);
                }
            }

            int maxS = Math.Max(0, _layout.ContentHeight - EffectiveViewportHeight());
            if (_scrollY > maxS) _scrollY = maxS;
            if (_scrollY < 0) _scrollY = 0;

            if (_focusedLinkIndex >= _layout.Links.Count)
                _focusedLinkIndex = -1;
            if (_hoveredLinkIndex >= _layout.Links.Count)
                SetHoveredLink(-1);
        }

        private int ClampScroll(int value)
        {
            int max = MaxScrollY;
            if (value < 0) return 0;
            if (value > max) return max;
            return value;
        }

        private void SetHoveredLink(int linkIndex)
        {
            if (linkIndex == _hoveredLinkIndex)
                return;

            _hoveredLinkIndex = linkIndex;
            string target = null;
            if (linkIndex >= 0 && _layout != null && linkIndex < _layout.Links.Count)
                target = _layout.Links[linkIndex].Target;

            Cursor = linkIndex >= 0 ? Cursors.Hand : Cursors.Default;

            Action<string> handler = LinkHovered;
            if (handler != null)
                handler(target);

            Invalidate();
        }

        private void ActivateLinkIndex(int linkIndex)
        {
            EnsureLayout();
            if (linkIndex < 0 || linkIndex >= _layout.Links.Count)
                return;

            string target = _layout.Links[linkIndex].Target;
            Action<string> handler = LinkActivated;
            if (handler != null)
                handler(target);
        }

        private void EnsureLinkVisible(int linkIndex)
        {
            EnsureLayout();
            if (linkIndex < 0 || linkIndex >= _layout.Links.Count)
                return;

            Rectangle b = _layout.Links[linkIndex].Bounds;
            if (b.IsEmpty)
                return;

            int viewH = EffectiveViewportHeight();
            int margin = 24;
            if (b.Top - margin < _scrollY)
                ScrollY = b.Top - margin;
            else if (b.Bottom + margin > _scrollY + viewH)
                ScrollY = (b.Bottom + margin) - viewH;
        }

        private Rectangle ScrollbarTrackRect()
        {
            return new Rectangle(Math.Max(0, ClientSize.Width - ScrollbarWidth), 0, ScrollbarWidth, Math.Max(1, ClientSize.Height));
        }

        private Rectangle ScrollbarThumbRect()
        {
            EnsureLayout();
            int maxS = MaxScrollY;
            int trackH = Math.Max(1, ClientSize.Height);
            if (maxS <= 0 || _layout.ContentHeight <= 0)
                return Rectangle.Empty;

            int thumbH = (int)((double)trackH * trackH / _layout.ContentHeight);
            if (thumbH < 28) thumbH = 28;
            if (thumbH > trackH) thumbH = trackH;

            int travel = Math.Max(1, trackH - thumbH);
            int thumbY = (int)Math.Round((double)_scrollY / maxS * travel);
            return new Rectangle(Math.Max(0, ClientSize.Width - ScrollbarWidth) + 2, thumbY, Math.Max(4, ScrollbarWidth - 4), thumbH);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            RecomputeLayout();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            EnsureLayout();
            int contentW = Math.Max(1, ClientSize.Width - (MaxScrollY > 0 ? ScrollbarWidth : 0));
            Rectangle contentRect = new Rectangle(0, 0, contentW, Math.Max(1, ClientSize.Height));
            _layout.Paint(e.Graphics, contentRect, _scrollY, _hoveredLinkIndex, _focusedLinkIndex, _palette);

            if (MaxScrollY > 0)
            {
                Rectangle track = ScrollbarTrackRect();
                using (SolidBrush tb = new SolidBrush(_palette.ScrollTrack))
                {
                    e.Graphics.FillRectangle(tb, track);
                }

                Rectangle thumb = ScrollbarThumbRect();
                if (!thumb.IsEmpty)
                {
                    Color thumbColor = (_draggingThumb || _hoveringScrollbar) ? _palette.ScrollThumbHover : _palette.ScrollThumb;
                    using (SolidBrush sb = new SolidBrush(thumbColor))
                    {
                        e.Graphics.FillRectangle(sb, thumb);
                    }
                }
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int lines = SystemInformation.MouseWheelScrollLines > 0 ? SystemInformation.MouseWheelScrollLines : 3;
            int step = lines * 20;
            ScrollBy(-(e.Delta * step) / 120);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            EnsureLayout();

            if (_draggingThumb)
            {
                int maxS = MaxScrollY;
                Rectangle thumb = ScrollbarThumbRect();
                int travel = Math.Max(1, ClientSize.Height - thumb.Height);
                int dy = e.Y - _dragStartY;
                int nextScroll = _dragStartScrollY + (int)Math.Round((double)dy * maxS / travel);
                ScrollY = nextScroll;
                return;
            }

            bool overScrollbar = MaxScrollY > 0 && e.X >= ClientSize.Width - ScrollbarWidth;
            if (overScrollbar != _hoveringScrollbar)
            {
                _hoveringScrollbar = overScrollbar;
                Invalidate();
            }

            if (overScrollbar)
            {
                SetHoveredLink(-1);
                return;
            }

            FlowLinkHit hit = _layout.HitTest(e.X, e.Y + _scrollY);
            SetHoveredLink(hit != null ? hit.LinkIndex : -1);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoveringScrollbar)
            {
                _hoveringScrollbar = false;
                Invalidate();
            }
            if (!_draggingThumb)
                SetHoveredLink(-1);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;

            Focus();
            EnsureLayout();

            if (MaxScrollY > 0 && e.X >= ClientSize.Width - ScrollbarWidth)
            {
                Rectangle thumb = ScrollbarThumbRect();
                if (thumb.Contains(e.X, e.Y))
                {
                    _draggingThumb = true;
                    _dragStartY = e.Y;
                    _dragStartScrollY = _scrollY;
                    Capture = true;
                    Invalidate();
                }
                else if (e.Y < thumb.Top)
                {
                    ScrollBy(-Math.Max(48, EffectiveViewportHeight() - 48));
                }
                else if (e.Y > thumb.Bottom)
                {
                    ScrollBy(Math.Max(48, EffectiveViewportHeight() - 48));
                }
                return;
            }

            FlowLinkHit hit = _layout.HitTest(e.X, e.Y + _scrollY);
            _pressedLinkIndex = hit != null ? hit.LinkIndex : -1;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left)
                return;

            if (_draggingThumb)
            {
                _draggingThumb = false;
                Capture = false;
                Invalidate();
                return;
            }

            if (_pressedLinkIndex >= 0)
            {
                int pressed = _pressedLinkIndex;
                _pressedLinkIndex = -1;
                EnsureLayout();
                FlowLinkHit hit = _layout.HitTest(e.X, e.Y + _scrollY);
                if (hit != null && hit.LinkIndex == pressed)
                {
                    FocusedLinkIndex = hit.LinkIndex;
                    ActivateLinkIndex(hit.LinkIndex);
                }
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Tab ||
                code == Keys.Up ||
                code == Keys.Down ||
                code == Keys.Left ||
                code == Keys.Right ||
                code == Keys.PageUp ||
                code == Keys.PageDown ||
                code == Keys.Home ||
                code == Keys.End ||
                code == Keys.Enter ||
                code == Keys.Space)
            {
                return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (HandleKeyInput(e.KeyData))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        internal bool HandleKeyInput(Keys keyData)
        {
            EnsureLayout();
            Keys code = keyData & Keys.KeyCode;
            bool shift = (keyData & Keys.Shift) == Keys.Shift;
            int viewH = EffectiveViewportHeight();

            if (code == Keys.Tab)
            {
                int count = _layout.Links.Count;
                if (count == 0)
                {
                    FocusedLinkIndex = -1;
                    return true;
                }

                int next;
                if (shift)
                {
                    if (_focusedLinkIndex <= 0)
                        next = count - 1;
                    else
                        next = _focusedLinkIndex - 1;
                }
                else
                {
                    if (_focusedLinkIndex < 0 || _focusedLinkIndex >= count - 1)
                        next = 0;
                    else
                        next = _focusedLinkIndex + 1;
                }

                FocusedLinkIndex = next;
                EnsureLinkVisible(next);
                return true;
            }

            if (code == Keys.Enter || code == Keys.Space)
            {
                if (_focusedLinkIndex >= 0 && _focusedLinkIndex < _layout.Links.Count)
                {
                    ActivateLinkIndex(_focusedLinkIndex);
                    return true;
                }
                return false;
            }

            if (code == Keys.Up)
            {
                ScrollBy(-48);
                return true;
            }

            if (code == Keys.Down)
            {
                ScrollBy(48);
                return true;
            }

            if (code == Keys.PageUp)
            {
                ScrollBy(-Math.Max(48, viewH - 48));
                return true;
            }

            if (code == Keys.PageDown)
            {
                ScrollBy(Math.Max(48, viewH - 48));
                return true;
            }

            if (code == Keys.Home)
            {
                ScrollY = 0;
                return true;
            }

            if (code == Keys.End)
            {
                ScrollY = MaxScrollY;
                return true;
            }

            return false;
        }
    }
}
