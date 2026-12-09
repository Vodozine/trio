using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Trio;

class BrowserLayoutTests
{
    static int passed;
    static int failed;
    static readonly object gate = new object();
    static readonly List<string> requested = new List<string>();
    static readonly Dictionary<string, byte[]> pages = new Dictionary<string, byte[]>();
    static byte[] heroPng;
    static byte[] thumbPng;

    static void Check(bool ok, string name)
    {
        if (ok)
        {
            passed++;
            Console.WriteLine("PASS " + name);
        }
        else
        {
            failed++;
            Console.WriteLine("FAIL " + name);
        }
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    static void WriteResponse(HttpListenerResponse resp, int status, string contentType, byte[] body)
    {
        resp.StatusCode = status;
        resp.ContentType = contentType;
        byte[] payload = body ?? new byte[0];
        resp.ContentLength64 = payload.Length;
        resp.OutputStream.Write(payload, 0, payload.Length);
        resp.OutputStream.Close();
    }

    static byte[] MakePng(int width, int height, Color color)
    {
        using (var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb))
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                    bmp.SetPixel(x, y, color);
            }
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    static BrowserPanel MakePanel()
    {
        var spec = new BrowserSpec();
        spec.HasCrossing = true;
        spec.HasPage = true;
        spec.HasConfession = true;
        spec.HasFollow = true;
        var panel = new BrowserPanel(spec);
        panel.Size = new Size(960, 640);
        panel.Surface.Size = new Size(960, 520);
        return panel;
    }

    static int CountKind(FlowDocument doc, FlowBlockKind kind)
    {
        int n = 0;
        if (doc == null || doc.Blocks == null) return 0;
        for (int i = 0; i < doc.Blocks.Count; i++)
        {
            if (doc.Blocks[i] != null && doc.Blocks[i].Kind == kind) n++;
        }
        return n;
    }

    static bool DocHasText(FlowDocument doc, string needle)
    {
        if (doc == null || doc.Blocks == null || needle == null) return false;
        for (int i = 0; i < doc.Blocks.Count; i++)
        {
            FlowBlock block = doc.Blocks[i];
            if (block == null || block.Runs == null) continue;
            for (int r = 0; r < block.Runs.Count; r++)
            {
                FlowRun run = block.Runs[r];
                if (run != null && run.Text != null && run.Text.IndexOf(needle, StringComparison.Ordinal) >= 0)
                    return true;
            }
        }
        return false;
    }

    static FlowLayout LayoutOf(BrowserPanel panel)
    {
        panel.Surface.RefreshPictures();
        FlowLayout layout = panel.Surface.CurrentLayout;
        if (layout != null) return layout;
        return FlowLayout.Compute(panel.CurrentDocument, null, 960, 24, 18);
    }

    static FlowLinkHit HitAt(FlowLayout layout, int x, int y)
    {
        if (layout == null) return null;
        return layout.HitTest(x, y);
    }

    static bool LinkLabel(FlowLayout layout, string label)
    {
        if (layout == null || layout.Links == null) return false;
        for (int i = 0; i < layout.Links.Count; i++)
        {
            FlowLinkHit hit = layout.Links[i];
            if (hit != null && hit.Label != null && hit.Label.IndexOf(label, StringComparison.Ordinal) >= 0)
                return true;
        }
        return false;
    }

    static bool WasRequested(string needle)
    {
        lock (gate)
        {
            for (int i = 0; i < requested.Count; i++)
            {
                string path = requested[i];
                if (path != null && path.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
        }
        return false;
    }

    static void Serve(HttpListenerContext ctx)
    {
        string path = "/";
        try
        {
            if (ctx.Request.Url != null && ctx.Request.Url.AbsolutePath != null)
                path = ctx.Request.Url.AbsolutePath;
        }
        catch { }

        lock (gate) { requested.Add(path); }

        if (path == "/hero.png")
        {
            WriteResponse(ctx.Response, 200, "image/png", heroPng);
            return;
        }
        if (path == "/thumb.png")
        {
            WriteResponse(ctx.Response, 200, "image/png", thumbPng);
            return;
        }
        if (path.StartsWith("/raster/", StringComparison.Ordinal))
        {
            WriteResponse(ctx.Response, 200, "image/png", thumbPng);
            return;
        }

        byte[] html;
        lock (gate)
        {
            if (!pages.TryGetValue(path, out html)) html = null;
        }
        if (html != null)
        {
            WriteResponse(ctx.Response, 200, "text/html; charset=utf-8", html);
            return;
        }
        WriteResponse(ctx.Response, 404, "text/plain", Encoding.UTF8.GetBytes("missing"));
    }
    static void AddPage(string path, string html)
    {
        pages[path] = Encoding.UTF8.GetBytes(html);
    }

    static void Main()
    {
        heroPng = MakePng(80, 40, Color.FromArgb(180, 40, 40));
        thumbPng = MakePng(80, 40, Color.FromArgb(40, 140, 180));

        AddPage("/noscript-page",
            "<html><head><title>Noscript</title></head><body>" +
            "<noscript><img src=\"hero.png\" alt=\"hero\"></noscript>" +
            "</body></html>");
        AddPage("/lazy-page",
            "<html><head><title>Lazy</title></head><body>" +
            "<img data-mbl-postload=\"hero.png\" width=\"640\" height=\"400\">" +
            "<noscript><img src=\"hero.png\" width=\"640\" height=\"400\" alt=\"hero\"></noscript>" +
            "</body></html>");
        AddPage("/hidden-page",
            "<html><head><title>Hidden</title></head><body>" +
            "<p>Visible start</p>" +
            "<div hidden>HIDDENATTR <a href=\"/h1\">h1</a></div>" +
            "<div style=\"display:none\">STYLENONE <img src=\"tracker.png\"></div>" +
            "<span style=\"display: none;\">STYLESPACE</span>" +
            "<div aria-hidden=\"true\">ARIAHIDE</div>" +
            "<ul class=\"dropdown-menu\"><li>DROPITEM</li></ul>" +
            "<div class=\"d-none\">DNONE</div>" +
            "<span class=\"sr-only\">SRONLY</span>" +
            "<div hidden><div>NESTEDHIDE <a href=\"/nested\">nested</a></div></div>" +
            "<img style=\"display:none\" src=\"tracker.png\" alt=\"tracker\">" +
            "<p>Visible end</p>" +
            "</body></html>");
        AddPage("/responsive-page",
            "<html><head><title>Responsive</title></head><body>" +
            "<div class=\"d-none d-md-flex\">DESKTOPBAR <a href=\"/desk\">Desk</a></div>" +
            "</body></html>");

        var nav = new StringBuilder();
        nav.Append("<html><head><title>Nav</title></head><body><nav><ul>");
        for (int i = 1; i <= 10; i++)
            nav.Append("<li><a href=\"/n" + i + "\">Link" + i + "</a></li>");
        nav.Append("</ul></nav><p>After nav</p></body></html>");
        AddPage("/nav-page", nav.ToString());

        var tall = new StringBuilder();
        tall.Append("<html><head><title>Tall</title></head><body><ul>");
        for (int i = 1; i <= 10; i++)
            tall.Append("<li><a href=\"/t" + i + "\">Item" + i + "</a></li>");
        tall.Append("</ul></body></html>");
        AddPage("/tall-page", tall.ToString());

        AddPage("/logo-page",
            "<html><head><title>Logo</title></head><body>" +
            "<nav><a href=\"/\"><img src=\"brand.svg\" alt=\"Brand\"></a></nav>" +
            "</body></html>");
        AddPage("/unheld-page",
            "<html><head><title>Unheld</title></head><body>" +
            "<img src=\"missing.svg\" alt=\"gone\" width=\"640\" height=\"400\">" +
            "</body></html>");
        AddPage("/tight-page",
            "<html><head><title>Tight</title></head><body>" +
            "<img src=\"thumb.png\" alt=\"thumb\" width=\"80\" height=\"40\">" +
            "</body></html>");

        var many = new StringBuilder();
        many.Append("<html><head><title>Cap</title></head><body>");
        for (int i = 1; i <= 25; i++)
            many.Append("<img src=\"raster/" + i + ".png\" alt=\"p" + i + "\">");
        many.Append("</body></html>");
        AddPage("/cap-page", many.ToString());

        int port = FreePort();
        string prefix = "http://127.0.0.1:" + port + "/";
        var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();

        bool running = true;
        var serverThread = new Thread(new ThreadStart(delegate
        {
            while (running)
            {
                HttpListenerContext ctx;
                try { ctx = listener.GetContext(); }
                catch { break; }
                try { Serve(ctx); }
                catch { }
            }
        }));
        serverThread.IsBackground = true;
        serverThread.Start();

        try
        {
            CheckNoscript(prefix);
            CheckLazy(prefix);
            CheckHidden(prefix);
            CheckResponsive(prefix);
            CheckNav(prefix);
            CheckLogo(prefix);
            CheckUnheldChip(prefix);
            CheckTight(prefix);
            CheckCap(prefix);
        }
        finally
        {
            running = false;
            try { listener.Stop(); } catch { }
            try { listener.Close(); } catch { }
        }

        Console.WriteLine("BrowserLayoutTests: " + passed + " passed, " + failed + " failed");
        if (failed > 0) Environment.Exit(1);
    }

    static void CheckNoscript(string prefix)
    {
        using (BrowserPanel panel = MakePanel())
        {
            panel.Navigate(prefix + "noscript-page");
            FlowDocument doc = panel.CurrentDocument;
            int pictures = CountKind(doc, FlowBlockKind.Picture);
            Check(pictures == 1, "noscript page emits one Picture");
            FlowBlock pic = null;
            if (doc != null && doc.Blocks != null)
            {
                for (int i = 0; i < doc.Blocks.Count; i++)
                {
                    if (doc.Blocks[i] != null && doc.Blocks[i].Kind == FlowBlockKind.Picture)
                        pic = doc.Blocks[i];
                }
            }
            Check(pic != null && pic.PictureHeld, "noscript hero PictureHeld is true");
            Check(pic != null && pic.PictureBytes != null && pic.PictureBytes.Length == heroPng.Length,
                "noscript hero bytes match");
            Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 0,
                "noscript confession Images is 0");
        }
    }

    static void CheckLazy(string prefix)
    {
        using (BrowserPanel panel = MakePanel())
        {
            panel.Navigate(prefix + "lazy-page");
            FlowDocument doc = panel.CurrentDocument;
            int pictures = CountKind(doc, FlowBlockKind.Picture);
            Check(pictures == 1, "lazy stub plus noscript emits one Picture");
            FlowBlock pic = null;
            if (doc != null && doc.Blocks != null)
            {
                for (int i = 0; i < doc.Blocks.Count; i++)
                {
                    if (doc.Blocks[i] != null && doc.Blocks[i].Kind == FlowBlockKind.Picture)
                        pic = doc.Blocks[i];
                }
            }
            Check(pic != null && pic.PictureHeld, "lazy page held picture is the noscript hero");
            Check(pic != null && pic.PictureWidthHint == 640 && pic.PictureHeightHint == 400,
                "lazy page keeps the noscript width and height hints");
            Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 0,
                "lazy page confession Images is 0");
        }
    }

    static void CheckHidden(string prefix)
    {
        using (BrowserPanel panel = MakePanel())
        {
            panel.Navigate(prefix + "hidden-page");
            FlowDocument doc = panel.CurrentDocument;
            Check(DocHasText(doc, "Visible start") && DocHasText(doc, "Visible end"),
                "hidden page keeps the visible paragraphs");
            Check(!DocHasText(doc, "HIDDENATTR"), "hidden attribute subtree is omitted");
            Check(!DocHasText(doc, "STYLENONE"), "display:none subtree is omitted");
            Check(!DocHasText(doc, "STYLESPACE"), "display: none; subtree is omitted");
            Check(!DocHasText(doc, "ARIAHIDE"), "aria-hidden=true subtree is omitted");
            Check(!DocHasText(doc, "DROPITEM"), "dropdown-menu subtree is omitted");
            Check(!DocHasText(doc, "DNONE"), "d-none subtree is omitted");
            Check(!DocHasText(doc, "SRONLY"), "sr-only subtree is omitted");
            Check(!DocHasText(doc, "NESTEDHIDE"), "nested div inside hidden div is omitted");
            Check(CountKind(doc, FlowBlockKind.Picture) == 0, "hidden tracker image emits no Picture");
            Check(!WasRequested("tracker.png"), "hidden tracker.png is never requested");
        }
    }

    static void CheckResponsive(string prefix)
    {
        using (BrowserPanel panel = MakePanel())
        {
            panel.Navigate(prefix + "responsive-page");
            FlowDocument doc = panel.CurrentDocument;
            Check(DocHasText(doc, "DESKTOPBAR"), "d-none d-md-flex stays visible");
            FlowLayout layout = LayoutOf(panel);
            Check(LinkLabel(layout, "Desk"), "d-none d-md-flex link stays hit-testable");
        }
    }

    static void CheckNav(string prefix)
    {
        int navHeight;
        int tallHeight;
        using (BrowserPanel panel = MakePanel())
        {
            panel.Navigate(prefix + "nav-page");
            FlowDocument doc = panel.CurrentDocument;
            Check(CountKind(doc, FlowBlockKind.NavBar) >= 1, "nav emits NavBar");
            Check(CountKind(doc, FlowBlockKind.ListItem) == 0, "nav emits zero ListItems");
            FlowLayout layout = LayoutOf(panel);
            bool all = true;
            for (int i = 1; i <= 10; i++)
            {
                if (!LinkLabel(layout, "Link" + i)) all = false;
            }
            Check(layout != null && layout.Links != null && layout.Links.Count >= 10 && all,
                "nav has all 10 links in the layout");
            navHeight = layout != null ? layout.ContentHeight : int.MaxValue;
        }
        using (BrowserPanel panel = MakePanel())
        {
            panel.Navigate(prefix + "tall-page");
            FlowLayout layout = LayoutOf(panel);
            tallHeight = layout != null ? layout.ContentHeight : 0;
            Check(CountKind(panel.CurrentDocument, FlowBlockKind.ListItem) == 10,
                "comparison page still emits 10 ListItems");
        }
        Check(navHeight > 0 && navHeight * 2 < tallHeight,
            "nav layout height is far shorter than 10 vertical ListItems (" + navHeight + " vs " + tallHeight + ")");
    }

    static void CheckLogo(string prefix)
    {
        using (BrowserPanel panel = MakePanel())
        {
            panel.Navigate(prefix + "logo-page");
            FlowDocument doc = panel.CurrentDocument;
            Check(CountKind(doc, FlowBlockKind.Picture) == 0, "nav svg logo emits zero Picture blocks");
            Check(CountKind(doc, FlowBlockKind.NavBar) >= 1, "nav svg logo stays inside a NavBar");
            Check(DocHasText(doc, "Brand"), "nav svg alt becomes the text Brand");
            FlowLayout layout = LayoutOf(panel);
            Check(LinkLabel(layout, "Brand"), "Brand is a clickable NavBar link");
            Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 1,
                "nav svg logo confession Images is 1");
        }
    }

    static void CheckUnheldChip(string prefix)
    {
        using (BrowserPanel panel = MakePanel())
        {
            panel.Navigate(prefix + "unheld-page");
            FlowDocument doc = panel.CurrentDocument;
            Check(CountKind(doc, FlowBlockKind.Picture) == 1, "unheld svg outside nav is still a Picture");
            FlowLayout layout = LayoutOf(panel);
            FlowBlock pic = FirstPicture(doc);
            int baseHeight = EmptyHeight();
            int slot = layout != null ? layout.ContentHeight - baseHeight : -1;
            Size expected = ExpectedPictureSize(pic);
            Check(slot == 30 && expected.Height == 30,
                "unheld picture layout height is 30 (slot " + slot + ", expected " + expected.Height + ")");
        }
    }

    static void CheckTight(string prefix)
    {
        using (BrowserPanel panel = MakePanel())
        {
            panel.Navigate(prefix + "tight-page");
            FlowDocument doc = panel.CurrentDocument;
            FlowBlock pic = null;
            if (doc != null && doc.Blocks != null)
            {
                for (int i = 0; i < doc.Blocks.Count; i++)
                {
                    if (doc.Blocks[i] != null && doc.Blocks[i].Kind == FlowBlockKind.Picture)
                        pic = doc.Blocks[i];
                }
            }
            Check(pic != null && pic.PictureHeld, "80x40 png is held");
            FlowLayout layout = LayoutOf(panel);
            Size expected = ExpectedPictureSize(pic);
            int baseHeight = EmptyHeight();
            int slot = layout != null ? layout.ContentHeight - baseHeight : -1;
            Check(expected.Width == 80 && expected.Height == 40 && slot == 40,
                "held 80x40 bounds are tight (size " + expected.Width + "x" + expected.Height + ", slot " + slot + ")");
            int probeY = PadY + 4;
            FlowLinkHit outside = layout != null ? layout.HitTest(200, probeY) : null;
            Check(outside == null, "hit-test at x=200 on the tight picture returns null");
        }
    }

    static void CheckCap(string prefix)
    {
        using (BrowserPanel panel = MakePanel())
        {
            panel.Navigate(prefix + "cap-page");
            FlowDocument doc = panel.CurrentDocument;
            int held = 0;
            int capped = 0;
            string lastFault = null;
            if (doc != null && doc.Blocks != null)
            {
                for (int i = 0; i < doc.Blocks.Count; i++)
                {
                    FlowBlock block = doc.Blocks[i];
                    if (block == null || block.Kind != FlowBlockKind.Picture) continue;
                    if (block.PictureHeld) held++;
                    if (block.PictureFault == "picture cap")
                    {
                        capped++;
                        lastFault = block.PictureFault;
                    }
                }
            }
            Check(held == 24, "first 24 raster images are held (got " + held + ")");
            Check(capped == 1 && lastFault == "picture cap", "image 25 fault is picture cap");
            Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 1,
                "picture cap confession Images is 1");
        }
    }

    const int PadX = 24;
    const int PadY = 18;
    const int ViewW = 960;

    static int EmptyHeight()
    {
        FlowLayout empty = FlowLayout.Compute(new FlowDocument("empty", new List<FlowBlock>()), null, ViewW, PadX, PadY);
        return empty.ContentHeight;
    }

    static int SlotWidth()
    {
        return ViewW - PadX * 2;
    }

    static Size ExpectedPictureSize(FlowBlock pic)
    {
        int pixelW = 0;
        int pixelH = 0;
        bool hasBytes = false;
        if (pic != null && pic.PictureBytes != null)
        {
            string fault;
            hasBytes = FlowPicture.TryDecode(pic.PictureBytes, out pixelW, out pixelH, out fault);
            if (!hasBytes)
            {
                pixelW = 0;
                pixelH = 0;
            }
        }
        int hintW = pic != null ? pic.PictureWidthHint : 0;
        int hintH = pic != null ? pic.PictureHeightHint : 0;
        return FlowPicture.LayoutSize(SlotWidth(), pixelW, pixelH, hintW, hintH, hasBytes);
    }

    static FlowBlock FirstPicture(FlowDocument doc)
    {
        if (doc == null || doc.Blocks == null) return null;
        for (int i = 0; i < doc.Blocks.Count; i++)
        {
            if (doc.Blocks[i] != null && doc.Blocks[i].Kind == FlowBlockKind.Picture)
                return doc.Blocks[i];
        }
        return null;
    }
}