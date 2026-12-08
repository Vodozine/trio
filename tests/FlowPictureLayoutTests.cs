// Picture-slot layout checks for FlowSurface. Compiled with FlowSurface.cs and FlowPicture.cs.
// Strict C# 5. An unlinked picture is a slot. A picture with a link run is hit-testable. RefreshPictures must not jump back to the top.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Trio;

static class FlowPictureLayoutTests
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

    private static FlowBlock PictureBlock()
    {
        FlowBlock block = new FlowBlock(FlowBlockKind.Picture, null, 0, null, null);
        block.PictureUrl = "photo.png";
        block.PictureAlt = "a held photo";
        return block;
    }

    private static byte[] TinyPng()
    {
        return Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAEklEQVR4nGNgYGD4z8DAwMAAAIAAAb0C+s0AAAAASUVORK5CYII=");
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

    private static FlowBlock LinkedPicture(string target, string label)
    {
        var runs = new List<FlowRun>();
        runs.Add(new FlowRun(FlowRunKind.Link, label, target));
        FlowBlock block = new FlowBlock(FlowBlockKind.Picture, runs, 0, null, null);
        block.PictureUrl = "photo.png";
        block.PictureAlt = "a held photo";
        return block;
    }

    private static int CountDifferent(Bitmap a, Bitmap b)
    {
        int n = 0;
        for (int y = 0; y < a.Height; y++)
        {
            for (int x = 0; x < a.Width; x++)
            {
                if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb())
                    n++;
            }
        }
        return n;
    }
    private static void Main()
    {
        const int padY = 18;
        const int width = 400;

        FlowLayout emptyPad;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            emptyPad = FlowLayout.Compute(new FlowDocument("", new List<FlowBlock>()), g, width, 24, padY);
        }

        FlowBlock bare = PictureBlock();
        Check("picture fields default null, false, and zero",
            bare.PictureBytes == null && bare.PictureHeld == false && bare.PictureWidthHint == 0,
            "");

        FlowDocument one = new FlowDocument("pic", new List<FlowBlock> { bare });
        FlowLayout laid;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            laid = FlowLayout.Compute(one, g, width, 24, padY);
        }

        int expected = emptyPad.ContentHeight + 30;
        Check("a picture with no bytes lays out at the compact 30 chip plus page padding",
            laid.ContentHeight == expected,
            "content=" + laid.ContentHeight + " expected=" + expected + " empty=" + emptyPad.ContentHeight);

        Check("a picture slot is not a link",
            laid.Links.Count == 0,
            "links=" + laid.Links.Count);
        Check("hit-testing the picture slot returns no link",
            laid.HitTest(40, padY + 8) == null,
            "");

        FlowBlock para = new FlowBlock(
            FlowBlockKind.Paragraph,
            new List<FlowRun> { new FlowRun(FlowRunKind.Plain, "before", null) },
            0, null, null);
        FlowBlock pic = PictureBlock();
        FlowDocument two = new FlowDocument("gap", new List<FlowBlock> { para, pic });
        FlowLayout withGap;
        FlowLayout paraOnly;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            withGap = FlowLayout.Compute(two, g, width, 24, padY);
            paraOnly = FlowLayout.Compute(new FlowDocument("p", new List<FlowBlock> { para }), g, width, 24, padY);
        }
        int gap = withGap.ContentHeight - paraOnly.ContentHeight;
        Check("a picture after another block takes 12 of top spacing plus the 30 chip",
            gap == 12 + 30,
            "gap=" + gap);

        bool painted = false;
        string paintFault = null;
        try
        {
            using (Bitmap canvas = new Bitmap(width, 200))
            using (Graphics g = Graphics.FromImage(canvas))
            {
                laid.Paint(g, new Rectangle(0, 0, width, 200), 0, -1, -1);
            }
            painted = true;
        }
        catch (Exception ex)
        {
            paintFault = ex.GetType().Name + ": " + ex.Message;
        }
        Check("Paint of an empty picture slot does not throw", painted, paintFault);

        FlowBlock bad = PictureBlock();
        bad.PictureFault = "not held (svg/webp)";
        bad.PictureBytes = new byte[] { 1, 2, 3, 4 };
        FlowLayout badLayout;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            badLayout = FlowLayout.Compute(
                new FlowDocument("bad", new List<FlowBlock> { bad }), g, width, 24, padY);
        }
        Check("bytes that do not decode still reserve the compact 30 chip",
            badLayout.ContentHeight == expected,
            "content=" + badLayout.ContentHeight);

        bool faultPainted = false;
        string faultPaintError = null;
        try
        {
            using (Bitmap canvas = new Bitmap(width, 200))
            using (Graphics g = Graphics.FromImage(canvas))
            {
                badLayout.Paint(g, new Rectangle(0, 0, width, 200), 0, -1, -1);
            }
            faultPainted = true;
        }
        catch (Exception ex)
        {
            faultPaintError = ex.GetType().Name + ": " + ex.Message;
        }
        Check("Paint of a failed decode does not throw", faultPainted, faultPaintError);

        FlowBlock held = PictureBlock();
        held.PictureBytes = TinyPng();
        held.PictureHeld = true;
        FlowLayout heldLayout;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            heldLayout = FlowLayout.Compute(
                new FlowDocument("held", new List<FlowBlock> { held }), g, width, 24, padY);
        }
        int decodedH = FlowPicture.LayoutHeight(width - 48, 2, 2, 0, 0, true);
        Check("decoded picture bytes reserve LayoutSize height, not the empty 30 chip",
            heldLayout.ContentHeight == emptyPad.ContentHeight + decodedH,
            "held=" + heldLayout.ContentHeight + " decodedH=" + decodedH + " empty=" + emptyPad.ContentHeight);

        int narrowW = 80;
        int narrowPad = 8;
        int narrowSlot = Math.Max(1, (narrowW - narrowPad) - narrowPad);
        int narrowH = FlowPicture.LayoutHeight(narrowSlot, 2, 2, 0, 0, true);
        FlowLayout narrowHeld;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            narrowHeld = FlowLayout.Compute(
                new FlowDocument("narrow", new List<FlowBlock> { held }), g, narrowW, narrowPad, padY);
        }
        Check("a narrow column still uses the decoded pixel height",
            narrowHeld.ContentHeight == (padY * 2) + narrowH,
            "content=" + narrowHeld.ContentHeight + " slot=" + narrowH + " width=" + narrowSlot);
        Check("a held picture is still not a link",
            heldLayout.Links.Count == 0,
            "links=" + heldLayout.Links.Count);

        using (FlowSurfaceControl surface = new FlowSurfaceControl())
        {
            surface.Size = new Size(420, 80);
            FlowBlock live = PictureBlock();
            surface.Document = new FlowDocument("live", new List<FlowBlock>
            {
                new FlowBlock(FlowBlockKind.Paragraph, new List<FlowRun>
                {
                    new FlowRun(FlowRunKind.Plain, "spacer line one that wraps enough to make the page taller than the viewport so scroll can move", null)
                }, 0, null, null),
                new FlowBlock(FlowBlockKind.Paragraph, new List<FlowRun>
                {
                    new FlowRun(FlowRunKind.Plain, "spacer line two that also wraps so ContentHeight exceeds the short viewport and MaxScrollY is positive", null)
                }, 0, null, null),
                new FlowBlock(FlowBlockKind.Paragraph, new List<FlowRun>
                {
                    new FlowRun(FlowRunKind.Plain, "spacer line three keeps the page long after the picture bytes arrive and the slot grows", null)
                }, 0, null, null),
                live
            });

            int maxBefore = surface.MaxScrollY;
            Check("fixture page can scroll", maxBefore > 0, "max=" + maxBefore);
            int parked = 1;
            if (maxBefore > 1)
                parked = maxBefore / 2;
            surface.ScrollY = parked;
            int before = surface.ScrollY;
            Check("scroll parks away from zero", before == parked, "scroll=" + before + " parked=" + parked);

            live.PictureBytes = TinyPng();
            live.PictureHeld = true;
            surface.RefreshPictures();

            bool kept = surface.ScrollY == before || surface.ScrollY == surface.MaxScrollY;
            Check("RefreshPictures does not reset ScrollY to 0",
                surface.ScrollY != 0,
                "before=" + before + " after=" + surface.ScrollY);
            Check("RefreshPictures keeps ScrollY or only clamps it to the new MaxScrollY",
                kept,
                "before=" + before + " after=" + surface.ScrollY + " max=" + surface.MaxScrollY);
        }


        FlowBlock linked = LinkedPicture("https://example.com/photo", "image");
        FlowDocument linkedDoc = new FlowDocument("linked", new List<FlowBlock> { linked });
        FlowLayout linkedLayout;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            linkedLayout = FlowLayout.Compute(linkedDoc, g, width, 24, padY);
        }
        Size emptySize = FlowPicture.LayoutSize(width - 48, 0, 0, 0, 0, false);
        Rectangle slot = new Rectangle(24, padY, emptySize.Width, emptySize.Height);
        Check("a linked picture is one link covering the tight slot",
            linkedLayout.Links.Count == 1 &&
            linkedLayout.Links[0].Target == "https://example.com/photo" &&
            linkedLayout.Links[0].Label == "image" &&
            linkedLayout.Links[0].Bounds == slot,
            "links=" + linkedLayout.Links.Count);
        FlowLinkHit hit = linkedLayout.HitTest(slot.X + 8, slot.Y + 8);
        Check("hit-testing a linked picture returns its target",
            hit != null && hit.Target == "https://example.com/photo" && hit.LinkIndex == 0,
            hit == null ? "null" : hit.Target);
        Check("hit-testing outside a linked picture returns null",
            linkedLayout.HitTest(2, 2) == null,
            "");

        FlowBlock blankLink = LinkedPicture("", "image");
        FlowLayout blankLayout;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            blankLayout = FlowLayout.Compute(
                new FlowDocument("blank", new List<FlowBlock> { blankLink }), g, width, 24, padY);
        }
        Check("an empty picture link target is not a link",
            blankLayout.Links.Count == 0 && blankLayout.HitTest(slot.X + 8, slot.Y + 8) == null,
            "links=" + blankLayout.Links.Count);

        using (Bitmap plainBmp = new Bitmap(width, 140))
        using (Bitmap focusBmp = new Bitmap(width, 140))
        using (Graphics plainG = Graphics.FromImage(plainBmp))
        using (Graphics focusG = Graphics.FromImage(focusBmp))
        {
            plainG.Clear(FlowPalette.Midnight.Back);
            focusG.Clear(FlowPalette.Midnight.Back);
            Rectangle view = new Rectangle(0, 0, width, 140);
            linkedLayout.Paint(plainG, view, 0, -1, -1);
            linkedLayout.Paint(focusG, view, 0, -1, 0);
            int changed = CountDifferent(plainBmp, focusBmp);
            Check("a focused linked picture draws an outline",
                changed > 20,
                "changed=" + changed);
        }

        using (FlowSurfaceControl surface = new FlowSurfaceControl())
        {
            surface.Size = new Size(420, 220);
            FlowBlock before = new FlowBlock(FlowBlockKind.Paragraph, new List<FlowRun>
            {
                new FlowRun(FlowRunKind.Link, "before", "https://example.com/before")
            }, 0, null, null);
            FlowBlock photo = LinkedPicture("https://example.com/photo", "");
            FlowBlock after = new FlowBlock(FlowBlockKind.Paragraph, new List<FlowRun>
            {
                new FlowRun(FlowRunKind.Link, "after", "https://example.com/after")
            }, 0, null, null);
            surface.Document = new FlowDocument("cycle", new List<FlowBlock> { before, photo, after });

            Check("Tab order is text link, picture link, text link",
                surface.CurrentLayout.Links.Count == 3 &&
                surface.CurrentLayout.Links[1].Target == "https://example.com/photo" &&
                surface.CurrentLayout.Links[1].Label == "a held photo",
                "count=" + surface.CurrentLayout.Links.Count);

            var activated = new List<string>();
            var hovered = new List<string>();
            surface.LinkActivated += delegate(string target) { activated.Add(target); };
            surface.LinkHovered += delegate(string target) { hovered.Add(target); };

            surface.HandleKeyInput(Keys.Tab);
            int tab0 = surface.FocusedLinkIndex;
            surface.HandleKeyInput(Keys.Tab);
            int tab1 = surface.FocusedLinkIndex;
            surface.HandleKeyInput(Keys.Tab);
            int tab2 = surface.FocusedLinkIndex;
            surface.HandleKeyInput(Keys.Tab | Keys.Shift);
            int tabBack = surface.FocusedLinkIndex;
            Check("Tab cycles onto the linked picture and Shift+Tab returns to it",
                tab0 == 0 && tab1 == 1 && tab2 == 2 && tabBack == 1,
                "seq=" + tab0 + "," + tab1 + "," + tab2 + "," + tabBack);

            surface.HandleKeyInput(Keys.Enter);
            Check("Enter activates the focused picture target",
                activated.Count == 1 && activated[0] == "https://example.com/photo",
                "count=" + activated.Count);

            Rectangle picBounds = surface.CurrentLayout.Links[1].Bounds;
            int mx = picBounds.X + 12;
            int my = picBounds.Y + 12 - surface.ScrollY;
            InvokeMouseMove(surface, mx, my);
            bool hand = surface.Cursor == Cursors.Hand;
            InvokeMouseDown(surface, mx, my);
            InvokeMouseUp(surface, mx, my);
            Check("clicking a linked picture sets Hand and activates its target",
                hand &&
                hovered.Count >= 1 &&
                hovered[0] == "https://example.com/photo" &&
                activated.Count == 2 &&
                activated[1] == "https://example.com/photo" &&
                surface.FocusedLinkIndex == 1,
                "hand=" + hand + " hovered=" + hovered.Count + " activated=" + activated.Count);
        }

        FlowBlock nav = new FlowBlock(FlowBlockKind.NavBar, new List<FlowRun>
        {
            new FlowRun(FlowRunKind.Link, "News", "https://example.com/news"),
            new FlowRun(FlowRunKind.Link, "Sport", "https://example.com/sport"),
            new FlowRun(FlowRunKind.Link, "Culture", "https://example.com/culture")
        }, 0, null, null);
        FlowDocument navDoc = new FlowDocument("nav", new List<FlowBlock> { nav });
        FlowLayout navLayout;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            navLayout = FlowLayout.Compute(navDoc, g, 640, 24, padY);
        }
        Check("NavBar records three clickable links",
            navLayout.Links.Count == 3 &&
            navLayout.Links[0].Target == "https://example.com/news" &&
            navLayout.Links[2].Target == "https://example.com/culture",
            "links=" + navLayout.Links.Count);
        int navH = navLayout.ContentHeight - (padY * 2);
        Check("NavBar is one compact row, not three stacked items",
            navH > 20 && navH < 70,
            "navH=" + navH);
        FlowLinkHit navHit = navLayout.HitTest(navLayout.Links[1].Bounds.X + 2, navLayout.Links[1].Bounds.Y + 2);
        Check("clicking inside a NavBar link hits that target",
            navHit != null && navHit.Target == "https://example.com/sport",
            navHit == null ? "null" : navHit.Target);
        Check("a dim middle-dot separator sits between NavBar links",
            navLayout.SegmentCount() >= 5,
            "segments=" + navLayout.SegmentCount());

        FlowBlock narrowNav = new FlowBlock(FlowBlockKind.NavBar, new List<FlowRun>
        {
            new FlowRun(FlowRunKind.Link, "Forsida", "/a"),
            new FlowRun(FlowRunKind.Link, "Menning", "/b"),
            new FlowRun(FlowRunKind.Link, "Vidskipti", "/c"),
            new FlowRun(FlowRunKind.Link, "Ithrottir", "/d"),
            new FlowRun(FlowRunKind.Link, "Lifid", "/e")
        }, 0, null, null);
        FlowLayout narrowNavLayout;
        FlowLayout wideNavLayout;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            narrowNavLayout = FlowLayout.Compute(new FlowDocument("nn", new List<FlowBlock> { narrowNav }), g, 180, 8, padY);
            wideNavLayout = FlowLayout.Compute(new FlowDocument("wn", new List<FlowBlock> { narrowNav }), g, 900, 8, padY);
        }
        Check("a narrow NavBar wraps taller than a wide one and keeps every link",
            narrowNavLayout.ContentHeight > wideNavLayout.ContentHeight &&
            narrowNavLayout.Links.Count == 5 &&
            narrowNavLayout.MaxSegmentRight() <= 180 - 8,
            "narrow=" + narrowNavLayout.ContentHeight + " wide=" + wideNavLayout.ContentHeight + " right=" + narrowNavLayout.MaxSegmentRight());

        bool navPainted = false;
        string navPaintFault = null;
        int navChanged = 0;
        try
        {
            using (Bitmap plain = new Bitmap(640, 120))
            using (Bitmap focus = new Bitmap(640, 120))
            using (Graphics pg = Graphics.FromImage(plain))
            using (Graphics fg = Graphics.FromImage(focus))
            {
                Rectangle view = new Rectangle(0, 0, 640, 120);
                navLayout.Paint(pg, view, 0, -1, -1);
                navLayout.Paint(fg, view, 0, -1, 0);
                navChanged = CountDifferent(plain, focus);
                Color notice = FlowPalette.Midnight.NoticeBg;
                bool sawChip = false;
                for (int x = 24; x < 80 && !sawChip; x++)
                {
                    for (int y = padY; y < padY + 8; y++)
                    {
                        if (plain.GetPixel(x, y).ToArgb() == notice.ToArgb())
                            sawChip = true;
                    }
                }
                navPainted = sawChip;
            }
        }
        catch (Exception ex)
        {
            navPaintFault = ex.GetType().Name + ": " + ex.Message;
        }
        Check("NavBar paints a NoticeBg box and a focus outline",
            navPainted && navChanged > 8,
            navPaintFault != null ? navPaintFault : ("chip=" + navPainted + " changed=" + navChanged));

        using (FlowSurfaceControl surface = new FlowSurfaceControl())
        {
            surface.Size = new Size(640, 160);
            surface.Document = navDoc;
            surface.HandleKeyInput(Keys.Tab);
            int first = surface.FocusedLinkIndex;
            surface.HandleKeyInput(Keys.Tab);
            int second = surface.FocusedLinkIndex;
            surface.HandleKeyInput(Keys.Tab | Keys.Shift);
            int back = surface.FocusedLinkIndex;
            var activated = new List<string>();
            surface.LinkActivated += delegate(string target) { activated.Add(target); };
            surface.HandleKeyInput(Keys.Enter);
            Check("Tab cycles NavBar links and Enter activates the focused one",
                first == 0 && second == 1 && back == 0 &&
                activated.Count == 1 && activated[0] == "https://example.com/news",
                "seq=" + first + "," + second + "," + back + " act=" + activated.Count);
        }

        FlowBlock tight = LinkedPicture("https://example.com/tight", "tight");
        tight.PictureBytes = TinyPng();
        tight.PictureHeld = true;
        FlowLayout tightLayout;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            tightLayout = FlowLayout.Compute(
                new FlowDocument("tight", new List<FlowBlock> { tight }), g, width, 24, padY);
        }
        Size tightSize = FlowPicture.LayoutSize(width - 48, 2, 2, 0, 0, true);
        Rectangle tightBounds = new Rectangle(24, padY, tightSize.Width, tightSize.Height);
        Check("a held picture uses tight LayoutSize bounds, left-aligned",
            tightLayout.Links.Count == 1 && tightLayout.Links[0].Bounds == tightBounds,
            "bounds=" + tightLayout.Links[0].Bounds + " expected=" + tightBounds);
        Check("hit-testing outside the tight picture width returns null",
            tightLayout.HitTest(24 + tightSize.Width + 8, padY + 1) == null &&
            tightLayout.HitTest(24 + 1, padY + 1) != null,
            "");

        FlowBlock chip = PictureBlock();
        chip.PictureWidthHint = 640;
        chip.PictureHeightHint = 400;
        chip.PictureFault = "not held (svg/webp)";
        FlowLayout chipLayout;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            chipLayout = FlowLayout.Compute(
                new FlowDocument("chip", new List<FlowBlock> { chip }), g, width, 24, padY);
        }
        Check("an unheld picture with 640x400 hints is a compact 30px chip",
            chipLayout.ContentHeight == emptyPad.ContentHeight + 30,
            "content=" + chipLayout.ContentHeight + " empty=" + emptyPad.ContentHeight);

        Console.WriteLine("FlowPictureLayoutTests: " + _passed + " passed, " + _failed + " failed");
        if (_failed > 0)
            Environment.Exit(1);
    }
}
