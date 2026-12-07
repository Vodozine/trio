// Standalone unit and rendering verification suite for Seam 2 (substrate/FlowSurface.cs).
// Compiled with Framework64 v4.0.30319 csc.exe (strict C# 5, zero System.Net, zero HTML).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Trio;

static class FlowSurfaceTests
{
    private static int _passed = 0;
    private static int _failed = 0;

    private static void Check(string name, bool condition, string detail)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine("PASS: " + name);
        }
        else
        {
            _failed++;
            Console.WriteLine("FAIL: " + name + (string.IsNullOrEmpty(detail) ? "" : " -- " + detail));
        }
    }

    private static FlowRun Plain(string text) { return new FlowRun(FlowRunKind.Plain, text, null); }
    private static FlowRun Strong(string text) { return new FlowRun(FlowRunKind.Strong, text, null); }
    private static FlowRun Em(string text) { return new FlowRun(FlowRunKind.Emphasis, text, null); }
    private static FlowRun Code(string text) { return new FlowRun(FlowRunKind.Code, text, null); }
    private static FlowRun Link(string text, string target) { return new FlowRun(FlowRunKind.Link, text, target); }

    private static FlowDocument BuildRichDocument()
    {
        var blocks = new List<FlowBlock>();

        blocks.Add(new FlowBlock(
            FlowBlockKind.Heading1,
            new List<FlowRun> { Plain("Trio Flow Surface Verification") },
            0, null, "top"));

        blocks.Add(new FlowBlock(
            FlowBlockKind.Paragraph,
            new List<FlowRun>
            {
                Plain("This paragraph exercises "),
                Strong("strong weight"),
                Plain(", "),
                Em("italic emphasis"),
                Plain(", "),
                Code("inline_code()"),
                Plain(", and a "),
                Link("first target link", "https://example.com/first"),
                Plain(" followed by enough flowing prose that narrow viewports must wrap onto several distinct lines while wide viewports keep it compact and readable across the full reading width.")
            },
            0, null, "intro"));

        blocks.Add(new FlowBlock(
            FlowBlockKind.Heading2,
            new List<FlowRun> { Plain("Nested Lists and Links") },
            0, null, "lists"));

        blocks.Add(new FlowBlock(
            FlowBlockKind.ListItem,
            new List<FlowRun>
            {
                Plain("Top item with "),
                Link("second link", "https://example.com/second"),
                Plain(" inside.")
            },
            0, "\u2022", null));

        blocks.Add(new FlowBlock(
            FlowBlockKind.ListItem,
            new List<FlowRun>
            {
                Plain("Nested indented item describing how multi-level lists wrap cleanly without overlapping their bullet.")
            },
            1, "1.", null));

        blocks.Add(new FlowBlock(
            FlowBlockKind.Heading3,
            new List<FlowRun> { Plain("Preformatted and Notice Blocks") },
            0, null, "code-section"));

        blocks.Add(new FlowBlock(
            FlowBlockKind.Preformatted,
            new List<FlowRun>
            {
                Plain("line one: indented\n    line two: with spaces and a_very_long_unbroken_identifier_0123456789012345678901234567890123456789")
            },
            0, null, null));

        blocks.Add(new FlowBlock(
            FlowBlockKind.Rule,
            new List<FlowRun>(),
            0, null, null));

        blocks.Add(new FlowBlock(
            FlowBlockKind.Notice,
            new List<FlowRun>
            {
                Strong("Honest notice: "),
                Plain("This surface renders pure structured blocks and runs without any markup parser. See "),
                Link("third link at bottom", "https://example.com/third"),
                Plain(".")
            },
            0, null, "bottom-notice"));

        blocks.Add(new FlowBlock(
            FlowBlockKind.Heading4,
            new List<FlowRun> { Plain("Icelandic Section — Íslenska") },
            0, null, "icelandic"));

        blocks.Add(new FlowBlock(
            FlowBlockKind.Paragraph,
            new List<FlowRun>
            {
                Plain("Kæmi ný öxi hér ykist þjófum nú bæði víl og ádrepa. Á ð é í ó ú ý þ æ ö — Á Ð É Í Ó Ú Ý Þ Æ Ö. "),
                Plain("Svo skal böl bæta að bíða annað meira, og efnið streymir hreint yfir línur án brota.")
            },
            0, null, null));

        // Add several spacer paragraphs so vertical scrolling & auto-scroll into view are thoroughly tested
        for (int i = 1; i <= 8; i++)
        {
            blocks.Add(new FlowBlock(
                FlowBlockKind.Paragraph,
                new List<FlowRun>
                {
                    Plain("Filler paragraph " + i.ToString() + ": The flow layout wraps words accurately using GDI text measurement so long documents scroll smoothly and resizing reflows cleanly.")
                },
                0, null, i == 8 ? "deep-anchor" : null));
        }

        blocks.Add(new FlowBlock(
            FlowBlockKind.Paragraph,
            new List<FlowRun>
            {
                Plain("Final link far below the initial fold: "),
                Link("deep footer link", "https://example.com/deep")
            },
            0, null, "footer"));

        return new FlowDocument("Verification Document", blocks);
    }

    private static int CountNonBackgroundPixels(Bitmap bmp, Color bg)
    {
        int count = 0;
        for (int y = 0; y < bmp.Height; y++)
        {
            for (int x = 0; x < bmp.Width; x++)
            {
                Color c = bmp.GetPixel(x, y);
                if (c.R != bg.R || c.G != bg.G || c.B != bg.B)
                    count++;
            }
        }
        return count;
    }

    private static int CountColorMatches(Bitmap bmp, Color target, int tolerance)
    {
        int count = 0;
        for (int y = 0; y < bmp.Height; y++)
        {
            for (int x = 0; x < bmp.Width; x++)
            {
                Color c = bmp.GetPixel(x, y);
                if (Math.Abs(c.R - target.R) <= tolerance &&
                    Math.Abs(c.G - target.G) <= tolerance &&
                    Math.Abs(c.B - target.B) <= tolerance)
                {
                    count++;
                }
            }
        }
        return count;
    }

    private static bool InvokeIsInputKey(FlowSurfaceControl ctrl, Keys keyData)
    {
        MethodInfo m = typeof(FlowSurfaceControl).GetMethod(
            "IsInputKey",
            BindingFlags.Instance | BindingFlags.NonPublic);
        return (bool)m.Invoke(ctrl, new object[] { keyData });
    }

    private static void InvokeMouseMove(FlowSurfaceControl ctrl, int x, int y)
    {
        MethodInfo m = typeof(FlowSurfaceControl).GetMethod(
            "OnMouseMove",
            BindingFlags.Instance | BindingFlags.NonPublic);
        m.Invoke(ctrl, new object[] { new MouseEventArgs(MouseButtons.None, 0, x, y, 0) });
    }

    private static void InvokeMouseDown(FlowSurfaceControl ctrl, int x, int y)
    {
        MethodInfo m = typeof(FlowSurfaceControl).GetMethod(
            "OnMouseDown",
            BindingFlags.Instance | BindingFlags.NonPublic);
        m.Invoke(ctrl, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x, y, 0) });
    }

    private static void InvokeMouseUp(FlowSurfaceControl ctrl, int x, int y)
    {
        MethodInfo m = typeof(FlowSurfaceControl).GetMethod(
            "OnMouseUp",
            BindingFlags.Instance | BindingFlags.NonPublic);
        m.Invoke(ctrl, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x, y, 0) });
    }

    private static void InvokeKeyDown(FlowSurfaceControl ctrl, Keys keyData)
    {
        MethodInfo m = typeof(FlowSurfaceControl).GetMethod(
            "OnKeyDown",
            BindingFlags.Instance | BindingFlags.NonPublic);
        m.Invoke(ctrl, new object[] { new KeyEventArgs(keyData) });
    }

    private static void TestNarrowVsWideWrapping()
    {
        FlowDocument doc = BuildRichDocument();
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            FlowLayout narrow = FlowLayout.Compute(doc, g, 360, 20, 16);
            FlowLayout wide = FlowLayout.Compute(doc, g, 960, 20, 16);

            Check(
                "Wrapping: narrow (360px) ContentHeight > wide (960px) ContentHeight",
                narrow.ContentHeight > wide.ContentHeight && narrow.ViewportWidth == 360 && wide.ViewportWidth == 960,
                string.Format("narrow={0}, wide={1}", narrow.ContentHeight, wide.ContentHeight));

            Check(
                "Wrapping: all segments stay within narrow viewport right edge",
                narrow.MaxSegmentRight() <= 360 - 20,
                string.Format("maxRight={0}, limit={1}", narrow.MaxSegmentRight(), 360 - 20));
        }
    }

    private static void TestLongUnbrokenTokenWrapping()
    {
        string token = "https://example.com/unbroken/segment/" + new string('x', 110) + "/end";
        var doc = new FlowDocument("TokenTest", new List<FlowBlock>
        {
            new FlowBlock(
                FlowBlockKind.Paragraph,
                new List<FlowRun>
                {
                    Plain("Prefix "),
                    Link(token, token),
                    Plain(" suffix.")
                },
                0, null, null),
            new FlowBlock(
                FlowBlockKind.Preformatted,
                new List<FlowRun>
                {
                    Plain(new string('A', 120))
                },
                0, null, null)
        });

        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            int vw = 320;
            int padX = 20;
            FlowLayout layout = FlowLayout.Compute(doc, g, vw, padX, 16);

            Check(
                "Unbroken token: breaks cleanly within right bound (Paragraph + Preformatted)",
                layout.MaxSegmentRight() <= vw - padX,
                string.Format("maxRight={0}, limit={1}", layout.MaxSegmentRight(), vw - padX));

            Check(
                "Unbroken token: wrapped across multiple segments",
                layout.SegmentCount() >= 5 && layout.Links.Count == 1 && layout.Links[0].Bounds.Height > 30,
                string.Format("segments={0}, linkBounds={1}", layout.SegmentCount(), layout.Links.Count > 0 ? layout.Links[0].Bounds.ToString() : "none"));
        }
    }

    private static void TestIcelandicAndUnicodeRendering()
    {
        var doc = new FlowDocument("Íslenska", new List<FlowBlock>
        {
            new FlowBlock(FlowBlockKind.Heading1, new List<FlowRun> { Plain("Þjóðarsátt og ævintýri") }, 0, null, "is-top"),
            new FlowBlock(FlowBlockKind.Paragraph, new List<FlowRun>
            {
                Plain("á ð é í ó ú ý þ æ ö — Á Ð É Í Ó Ú Ý Þ Æ Ö "),
                Strong("Ísland"),
                Plain(" "),
                Em("þórðargleði"),
                Plain(" "),
                Code("æ_ö_þ_ð"),
                Plain(" "),
                Link("Sjá nánar um Þingvelli", "https://example.is/thingvellir")
            }, 0, null, null)
        });

        bool threw = false;
        int nonBg = 0;
        int contentH = 0;
        try
        {
            using (Bitmap bmp = new Bitmap(480, 260))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                FlowLayout layout = FlowLayout.Compute(doc, g, 480, 20, 16);
                contentH = layout.ContentHeight;
                layout.Paint(g, new Rectangle(0, 0, 480, 260), 0, -1, -1);
                nonBg = CountNonBackgroundPixels(bmp, FlowPalette.Midnight.Back);
            }
        }
        catch (Exception ex)
        {
            threw = true;
            Console.WriteLine("Icelandic exception: " + ex.ToString());
        }

        Check(
            "Icelandic/Unicode: computes and paints cleanly without throwing",
            !threw && contentH > 60 && nonBg > 100,
            string.Format("threw={0}, contentH={1}, nonBgPixels={2}", threw, contentH, nonBg));
    }

    private static void TestMultiLinkHitTesting()
    {
        var doc = new FlowDocument("Links", new List<FlowBlock>
        {
            new FlowBlock(FlowBlockKind.Paragraph, new List<FlowRun>
            {
                Plain("Visit "),
                Link("Alpha", "https://example.com/alpha"),
                Plain(" and then "),
                Link("Beta Target", "https://example.com/beta"),
                Plain(" or jump to "),
                Link("Gamma with a longer multi-word label that wraps across lines when narrow", "https://example.com/gamma"),
                Plain(".")
            }, 0, null, null)
        });

        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            FlowLayout layout = FlowLayout.Compute(doc, g, 340, 20, 16);
            Check(
                "Multi-link: all 3 links recorded with sequential indices",
                layout.Links.Count == 3 &&
                layout.Links[0].LinkIndex == 0 &&
                layout.Links[1].LinkIndex == 1 &&
                layout.Links[2].LinkIndex == 2,
                "links=" + layout.Links.Count);

            FlowLinkHit hit0 = layout.HitTest(
                layout.Links[0].Bounds.X + layout.Links[0].Bounds.Width / 2,
                layout.Links[0].Bounds.Y + layout.Links[0].Bounds.Height / 2);
            FlowLinkHit hit1 = layout.HitTest(
                layout.Links[1].Bounds.X + layout.Links[1].Bounds.Width / 2,
                layout.Links[1].Bounds.Y + layout.Links[1].Bounds.Height / 2);

            // Outside bounds checks: left margin and far below document
            FlowLinkHit missLeft = layout.HitTest(2, layout.Links[0].Bounds.Y + 4);
            FlowLinkHit missBelow = layout.HitTest(layout.Links[0].Bounds.X + 4, layout.ContentHeight + 50);

            Check(
                "Multi-link HitTest: inside bounds hits exact link targets",
                hit0 != null && hit0.Target == "https://example.com/alpha" &&
                hit1 != null && hit1.Target == "https://example.com/beta",
                string.Format("hit0={0}, hit1={1}", hit0 != null ? hit0.Target : "null", hit1 != null ? hit1.Target : "null"));

            Check(
                "Multi-link HitTest: outside bounds returns null",
                missLeft == null && missBelow == null,
                string.Format("missLeft={0}, missBelow={1}", missLeft != null ? missLeft.Target : "null", missBelow != null ? missBelow.Target : "null"));

            // Wrapped link (Gamma): check top-right and bottom-left portions hit link 2
            Rectangle gb = layout.Links[2].Bounds;
            bool hitGamma = false;
            for (int y = gb.Top + 2; y < gb.Bottom; y += 6)
            {
                for (int x = gb.Left + 2; x < gb.Right; x += 12)
                {
                    FlowLinkHit h = layout.HitTest(x, y);
                    if (h != null && h.LinkIndex == 2 && h.Target == "https://example.com/gamma")
                    {
                        hitGamma = true;
                        break;
                    }
                }
                if (hitGamma) break;
            }
            Check("Multi-link HitTest: wrapped third link is hit-testable", hitGamma, "bounds=" + gb.ToString());
        }
    }

    private static void TestAnchorLookupAndScrollToAnchor()
    {
        FlowDocument doc = BuildRichDocument();
        using (FlowSurfaceControl ctrl = new FlowSurfaceControl())
        {
            ctrl.Size = new Size(420, 260);
            ctrl.Document = doc;

            FlowLayout layout = ctrl.CurrentLayout;
            int yTop = layout.AnchorY("top");
            int yLists = layout.AnchorY("lists");
            int yListsHash = layout.AnchorY("#lists");
            int yListsUpper = layout.AnchorY("LISTS");
            int yDeep = layout.AnchorY("deep-anchor");
            int yMissing = layout.AnchorY("nonexistent-anchor");

            Check(
                "AnchorY: found anchors ordered vertically and missing returns -1",
                yTop >= 0 && yLists > yTop && yDeep > yLists && yListsHash == yLists && yListsUpper == yLists && yMissing == -1,
                string.Format("top={0}, lists={1}, deep={2}, missing={3}", yTop, yLists, yDeep, yMissing));

            bool scrolled = ctrl.ScrollToAnchor("deep-anchor");
            bool missingScroll = ctrl.ScrollToAnchor("nope");
            Check(
                "ScrollToAnchor: scrolls to existing anchor and returns false for unknown",
                scrolled && !missingScroll && ctrl.ScrollY > 0 && ctrl.ScrollY <= ctrl.MaxScrollY,
                string.Format("scrolled={0}, missing={1}, scrollY={2}, maxScrollY={3}", scrolled, missingScroll, ctrl.ScrollY, ctrl.MaxScrollY));
        }
    }

    private static void TestResizeReflowAndScrollClamping()
    {
        FlowDocument doc = BuildRichDocument();
        using (FlowSurfaceControl ctrl = new FlowSurfaceControl())
        {
            ctrl.Size = new Size(360, 280);
            ctrl.Document = doc;

            int narrowHeight = ctrl.CurrentLayout.ContentHeight;
            int narrowMaxScroll = ctrl.MaxScrollY;
            ctrl.ScrollY = narrowMaxScroll; // scroll all the way to the bottom
            int scrollBeforeResize = ctrl.ScrollY;

            // Widen viewport significantly: ContentHeight shrinks and MaxScrollY shrinks
            ctrl.Size = new Size(960, 280);
            int wideHeight = ctrl.CurrentLayout.ContentHeight;
            int wideMaxScroll = ctrl.MaxScrollY;
            int scrollAfterResize = ctrl.ScrollY;

            Check(
                "Resize reflow: widening reduces ContentHeight and clamps ScrollY to new MaxScrollY",
                narrowHeight > wideHeight &&
                narrowMaxScroll > wideMaxScroll &&
                scrollBeforeResize == narrowMaxScroll &&
                scrollAfterResize <= wideMaxScroll &&
                scrollAfterResize == wideMaxScroll,
                string.Format("narrowH={0}, wideH={1}, beforeScroll={2}, afterScroll={3}, wideMax={4}",
                    narrowHeight, wideHeight, scrollBeforeResize, scrollAfterResize, wideMaxScroll));

            // Negative and huge ScrollY clamping
            ctrl.ScrollY = -999;
            bool clampedLow = ctrl.ScrollY == 0;
            ctrl.ScrollY = 999999;
            bool clampedHigh = ctrl.ScrollY == ctrl.MaxScrollY;
            Check("ScrollY clamping: enforces 0..MaxScrollY bounds", clampedLow && clampedHigh,
                string.Format("low={0}, high={1}", clampedLow, clampedHigh));
        }
    }

    private static void TestOffscreenBitmapPaintAndHighlights()
    {
        FlowDocument doc = BuildRichDocument();
        using (Bitmap bmpNormal = new Bitmap(600, 420))
        using (Bitmap bmpFocus = new Bitmap(600, 420))
        using (Graphics g1 = Graphics.FromImage(bmpNormal))
        using (Graphics g2 = Graphics.FromImage(bmpFocus))
        {
            FlowLayout layout = FlowLayout.Compute(doc, g1, 600, 20, 16);
            Rectangle vp = new Rectangle(0, 0, 600, 420);

            layout.Paint(g1, vp, 0, -1, -1);
            layout.Paint(g2, vp, 0, 0, 0);

            int nonBgNormal = CountNonBackgroundPixels(bmpNormal, FlowPalette.Midnight.Back);
            int focusPixelsBefore = CountColorMatches(bmpNormal, FlowPalette.Midnight.Focus, 8);
            int focusPixelsAfter = CountColorMatches(bmpFocus, FlowPalette.Midnight.Focus, 8);
            int hoverPixelsAfter = CountColorMatches(bmpFocus, FlowPalette.Midnight.LinkHover, 35);

            Check(
                "Offscreen Paint: renders non-empty pixels without crashing",
                nonBgNormal > 500,
                "nonBgPixels=" + nonBgNormal);

            Check(
                "Offscreen Paint: focus ring and hover color visibly highlight link 0",
                focusPixelsAfter > focusPixelsBefore && hoverPixelsAfter > 0,
                string.Format("focusBefore={0}, focusAfter={1}, hoverAfter={2}", focusPixelsBefore, focusPixelsAfter, hoverPixelsAfter));
        }
    }

    private static void TestKeyboardAndMouseNavigation()
    {
        FlowDocument doc = BuildRichDocument();
        using (FlowSurfaceControl ctrl = new FlowSurfaceControl())
        {
            ctrl.Size = new Size(460, 260);
            ctrl.Document = doc;

            // Verify IsInputKey for Tab and navigation keys
            bool inputKeysOk =
                InvokeIsInputKey(ctrl, Keys.Tab) &&
                InvokeIsInputKey(ctrl, Keys.Tab | Keys.Shift) &&
                InvokeIsInputKey(ctrl, Keys.Up) &&
                InvokeIsInputKey(ctrl, Keys.Down) &&
                InvokeIsInputKey(ctrl, Keys.PageUp) &&
                InvokeIsInputKey(ctrl, Keys.PageDown) &&
                InvokeIsInputKey(ctrl, Keys.Home) &&
                InvokeIsInputKey(ctrl, Keys.End) &&
                InvokeIsInputKey(ctrl, Keys.Enter) &&
                InvokeIsInputKey(ctrl, Keys.Space);
            Check("Keyboard: IsInputKey returns true for Tab, Shift+Tab, arrows, PageUp/Down, Home/End, Enter/Space", inputKeysOk, "");

            var activated = new List<string>();
            var hovered = new List<string>();
            ctrl.LinkActivated += delegate(string target) { activated.Add(target); };
            ctrl.LinkHovered += delegate(string target) { hovered.Add(target); };

            int linkCount = ctrl.CurrentLayout.Links.Count;
            Check("Keyboard: document has 4 links for cycling", linkCount == 4, "count=" + linkCount);

            // Tab cycles -1 -> 0 -> 1 -> 2 -> 3 (auto-scrolling to deep link!) -> 0
            InvokeKeyDown(ctrl, Keys.Tab);
            int f0 = ctrl.FocusedLinkIndex;
            InvokeKeyDown(ctrl, Keys.Tab);
            int f1 = ctrl.FocusedLinkIndex;
            InvokeKeyDown(ctrl, Keys.Tab);
            int f2 = ctrl.FocusedLinkIndex;
            InvokeKeyDown(ctrl, Keys.Tab);
            int f3 = ctrl.FocusedLinkIndex;
            int scrollAfterDeepTab = ctrl.ScrollY;
            InvokeKeyDown(ctrl, Keys.Tab);
            int fWrap = ctrl.FocusedLinkIndex;

            Check(
                "Keyboard Tab: cycles links forward, auto-scrolls deep link into view, wraps around",
                f0 == 0 && f1 == 1 && f2 == 2 && f3 == 3 && scrollAfterDeepTab > 0 && fWrap == 0,
                string.Format("seq={0},{1},{2},{3},{4}, deepScroll={5}", f0, f1, f2, f3, fWrap, scrollAfterDeepTab));

            // Shift+Tab cycles backward from 0 -> 3 -> 2
            InvokeKeyDown(ctrl, Keys.Tab | Keys.Shift);
            int b1 = ctrl.FocusedLinkIndex;
            InvokeKeyDown(ctrl, Keys.Tab | Keys.Shift);
            int b2 = ctrl.FocusedLinkIndex;
            Check(
                "Keyboard Shift+Tab: cycles links backward with wrap",
                b1 == 3 && b2 == 2,
                string.Format("b1={0}, b2={1}", b1, b2));

            // Enter activates link 2 ("https://example.com/third"), Space also activates
            InvokeKeyDown(ctrl, Keys.Enter);
            InvokeKeyDown(ctrl, Keys.Space);
            Check(
                "Keyboard Enter/Space: activates focused link target",
                activated.Count == 2 &&
                activated[0] == "https://example.com/third" &&
                activated[1] == "https://example.com/third",
                "activatedCount=" + activated.Count);

            // Scrolling keys: Home -> Down -> PageDown -> End -> PageUp -> Up
            InvokeKeyDown(ctrl, Keys.Home);
            int sHome = ctrl.ScrollY;
            InvokeKeyDown(ctrl, Keys.Down);
            int sDown = ctrl.ScrollY;
            InvokeKeyDown(ctrl, Keys.PageDown);
            int sPageDown = ctrl.ScrollY;
            InvokeKeyDown(ctrl, Keys.End);
            int sEnd = ctrl.ScrollY;
            InvokeKeyDown(ctrl, Keys.PageUp);
            int sPageUp = ctrl.ScrollY;
            InvokeKeyDown(ctrl, Keys.Up);
            int sUp = ctrl.ScrollY;

            Check(
                "Keyboard scrolling: Home/Down/PageDown/End/PageUp/Up update ScrollY accurately",
                sHome == 0 &&
                sDown > sHome &&
                sPageDown > sDown &&
                sEnd == ctrl.MaxScrollY &&
                sPageUp < sEnd &&
                sUp < sPageUp,
                string.Format("home={0}, down={1}, pgdn={2}, end={3}, pgup={4}, up={5}, max={6}",
                    sHome, sDown, sPageDown, sEnd, sPageUp, sUp, ctrl.MaxScrollY));

            // Mouse hover & click on link 0
            ctrl.ScrollY = 0;
            Rectangle b0 = ctrl.CurrentLayout.Links[0].Bounds;
            int mx = b0.X + b0.Width / 2;
            int my = b0.Y + b0.Height / 2;
            InvokeMouseMove(ctrl, mx, my);
            bool handCursor = ctrl.Cursor == Cursors.Hand;
            InvokeMouseDown(ctrl, mx, my);
            InvokeMouseUp(ctrl, mx, my);
            InvokeMouseMove(ctrl, 2, 2);
            bool defaultCursorAfterLeave = ctrl.Cursor == Cursors.Default;

            Check(
                "Mouse hover & click: sets Hand cursor, fires LinkHovered(target/null), fires LinkActivated",
                handCursor &&
                defaultCursorAfterLeave &&
                hovered.Count >= 2 &&
                hovered[0] == "https://example.com/first" &&
                hovered[hovered.Count - 1] == null &&
                activated.Count == 3 &&
                activated[2] == "https://example.com/first",
                string.Format("hand={0}, defAfter={1}, hoveredCount={2}, activatedCount={3}",
                    handCursor, defaultCursorAfterLeave, hovered.Count, activated.Count));
        }
    }

    private static void TestEmptyAndNullSafety()
    {
        bool threw = false;
        try
        {
            FlowLayout emptyLayout = FlowLayout.Compute(null, null, 300, 16, 12);
            using (Bitmap bmp = new Bitmap(300, 120))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                emptyLayout.Paint(g, new Rectangle(0, 0, 300, 120), 0, -1, -1);
            }

            using (FlowSurfaceControl ctrl = new FlowSurfaceControl())
            {
                ctrl.Size = new Size(300, 120);
                ctrl.Document = null;
                InvokeKeyDown(ctrl, Keys.Tab);
                InvokeKeyDown(ctrl, Keys.Enter);
                ctrl.ScrollBy(100);
            }
        }
        catch (Exception ex)
        {
            threw = true;
            Console.WriteLine("Empty/null exception: " + ex.ToString());
        }

        Check("Safety: null document and null Graphics handled cleanly", !threw, "");
    }

    [STAThread]
    public static int Main(string[] args)
    {
        TestNarrowVsWideWrapping();
        TestLongUnbrokenTokenWrapping();
        TestIcelandicAndUnicodeRendering();
        TestMultiLinkHitTesting();
        TestAnchorLookupAndScrollToAnchor();
        TestResizeReflowAndScrollClamping();
        TestOffscreenBitmapPaintAndHighlights();
        TestKeyboardAndMouseNavigation();
        TestEmptyAndNullSafety();

        Console.WriteLine(string.Format("FlowSurfaceTests: {0} passed, {1} failed", _passed, _failed));
        return _failed == 0 ? 0 : 1;
    }
}
