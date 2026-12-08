using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Trio;

class BrowserTests
{
    static int passed;
    static int failed;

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

    static string DocText(FlowDocument doc)
    {
        if (doc == null || doc.Blocks == null) return "";
        var sb = new StringBuilder();
        foreach (var b in doc.Blocks)
        {
            if (b.Runs == null) continue;
            foreach (var r in b.Runs) sb.Append(r.Text);
            sb.Append('\n');
        }
        return sb.ToString();
    }

    static bool HasBlock(FlowDocument doc, FlowBlockKind kind, string containsText)
    {
        if (doc == null || doc.Blocks == null) return false;
        foreach (var b in doc.Blocks)
        {
            if (b.Kind != kind) continue;
            if (string.IsNullOrEmpty(containsText)) return true;
            var sb = new StringBuilder();
            if (b.Runs != null) foreach (var r in b.Runs) sb.Append(r.Text);
            if (sb.ToString().IndexOf(containsText, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        return false;
    }

    static void TestProseAndField()
    {
        var field = FieldParser.Parse("fields/browser.trio");
        Check(field.Count == 7, "browser.trio parses 7 intentions");

        var sp = SpeciesHost.Read(field, Path.GetFullPath("fields/browser.trio"));
        var bsp = sp as BrowserSpecies;
        Check(bsp != null && bsp.Name == "browser", "SpeciesHost claims browser.trio as browser");

        int heldCount = 0;
        int outsideCount = 0;
        foreach (var it in field)
        {
            if (SpeciesBase.Outside(it))
            {
                outsideCount++;
                Check(!bsp.Holds(it), "outside intention is never held");
            }
            else if (bsp.Holds(it))
            {
                heldCount++;
            }
            else
            {
                Console.WriteLine("  UNHELD: " + it.ShortName() + " -> " + bsp.Why(it));
            }
        }
        Check(heldCount == 6 && outsideCount == 1, "browser.trio holds 6 of 6 local intentions and witnesses 1 outside");
        Check(bsp.Spec.InitialUrl == "https://example.com", "browser.trio initial URL is https://example.com");
        Check(bsp.Spec.HasTrail && bsp.Spec.HasReload && bsp.Spec.HasAddress && bsp.Spec.HasCrossing &&
              bsp.Spec.HasPage && bsp.Spec.HasFollow && bsp.Spec.HasConfession,
              "browser.trio enables all 6 local browser capabilities");

        // SpeciesForm offline check: must build cleanly without starting network I/O
        using (var form = new SpeciesForm(field, bsp))
        {
            Check(form.Unheld == 0, "SpeciesForm reports 0 unheld for browser.trio");
            Check(form.Strip.IndexOf("6 of 6 intentions held", StringComparison.Ordinal) >= 0,
                  "SpeciesForm strip says 6 of 6 intentions held");
            Check(form.Strip.IndexOf("outside, not ours to hold: \u201Cthe remote\u201D", StringComparison.Ordinal) >= 0,
                  "SpeciesForm strip witnesses outside 'the remote'");
            BrowserPanel panel = null;
            foreach (System.Windows.Forms.Control c in form.Controls)
                if (c is BrowserPanel) panel = (BrowserPanel)c;
            Check(panel != null && panel.CurrentCrossing == null,
                  "BrowserPanel constructor performs zero network I/O");
        }

        // Order independence: reversed & custom permutation
        var rev = new List<Intention>(field);
        rev.Reverse();
        var revSp = new BrowserSpecies(rev);
        int revHeld = 0;
        foreach (var it in rev) if (!SpeciesBase.Outside(it) && revSp.Holds(it)) revHeld++;
        Check(revHeld == 6 && revSp.Spec.InitialUrl == "https://example.com",
              "reversed intention order holds all 6 identically");

        int[] perm = { 6, 2, 0, 4, 3, 5, 1 };
        var shuf = new List<Intention>();
        foreach (int idx in perm) shuf.Add(field[idx]);
        var shufSp = new BrowserSpecies(shuf);
        int shufHeld = 0;
        foreach (var it in shuf) if (!SpeciesBase.Outside(it) && shufSp.Holds(it)) shufHeld++;
        Check(shufHeld == 6 && shufSp.Spec.HasReload && shufSp.Spec.HasFollow,
              "shuffled intention order holds all 6 identically");

        // Rejection tests: unknown clause, wrong place, unread modifier, broken ref, cascade
        var badField = new List<Intention>(field);
        var unknownIt = new Intention { There = "anywhere", That = "a submarine sailing north", Result = "[sub] — unknown" };
        badField.Add(unknownIt);
        var badSp = new BrowserSpecies(badField);
        Check(!badSp.Holds(unknownIt) && badSp.Why(unknownIt).StartsWith("no noun begins with"),
              "unknown browser clause rejected with honest Why");

        var wrongPlaceField = new List<Intention>();
        foreach (var it in field)
        {
            if (Clause.NameOf(it) == "crossing")
                wrongPlaceField.Add(new Intention { There = "in the basement", That = it.That, Result = it.Result });
            else
                wrongPlaceField.Add(it);
        }
        var wpSp = new BrowserSpecies(wrongPlaceField);
        Intention wpCrossing = wrongPlaceField.Find(x => Clause.NameOf(x) == "crossing");
        Intention wpPage = wrongPlaceField.Find(x => Clause.NameOf(x) == "page");
        Check(!wpSp.Holds(wpCrossing) && wpSp.Why(wpCrossing).IndexOf("the border", StringComparison.OrdinalIgnoreCase) >= 0,
              "invalid place on crossing rejected with honest Why");
        Check(!wpSp.Holds(wpPage) && wpSp.Why(wpPage).IndexOf("[crossing]", StringComparison.OrdinalIgnoreCase) >= 0,
              "broken crossing cascades unheld to page");

        var unreadModField = new List<Intention>();
        foreach (var it in field)
        {
            if (Clause.NameOf(it) == "page")
                unreadModField.Add(new Intention { There = it.There, That = it.That + ", running javascript", Result = it.Result });
            else
                unreadModField.Add(it);
        }
        var umSp = new BrowserSpecies(unreadModField);
        Intention umPage = unreadModField.Find(x => Clause.NameOf(x) == "page");
        Check(!umSp.Holds(umPage) && umSp.Why(umPage).IndexOf("unread", StringComparison.OrdinalIgnoreCase) >= 0
              && umSp.Why(umPage).IndexOf("running javascript", StringComparison.OrdinalIgnoreCase) >= 0,
              "unread modifier on page rejected honestly by name");

        // Unrelated fields must NOT be claimed by BrowserSpecies
        Check(!BrowserSpecies.IsBrowser(FieldParser.Parse("fields/calendar.trio")), "calendar.trio not claimed as browser");
        Check(!BrowserSpecies.IsBrowser(FieldParser.Parse("fields/sand.trio")), "sand.trio not claimed as browser");
        if (File.Exists("tests/border/door.trio"))
            Check(!BrowserSpecies.IsBrowser(FieldParser.Parse("tests/border/door.trio")), "tests/border/door.trio not claimed as browser");
        if (File.Exists("tests/border/through.trio"))
            Check(!BrowserSpecies.IsBrowser(FieldParser.Parse("tests/border/through.trio")), "tests/border/through.trio not claimed as browser");
    }

    static void TestHtmlReader()
    {
        string html =
            "<!DOCTYPE html>\n" +
            "<html><head>\n" +
            "  <title>Reykjav\u00EDk &amp; \u00DE\u00F3r&#39;s Page</title>\n" +
            "  <style>body { background: red; } /* HEAD_CSS_SECRET */</style>\n" +
            "  <link rel=\"stylesheet\" href=\"site.css\">\n" +
            "  <script>var x = 'HEAD_JS_SECRET'; if (a < b) {}</script>\n" +
            "</head><body>\n" +
            "  <!-- HTML_COMMENT_SECRET -->\n" +
            "  <noscript>NOSCRIPT_SECRET</noscript>\n" +
            "  <h1 id=\"top\">Main Heading &mdash; &#254;&#x00F0;</h1>\n" +
            "  <p>Hello <strong>bold</strong>, <em>italic</em>, <code>code()</code>, and <a href=\"/next\">Go Next</a>.</p>\n" +
            "  <div id=\"sec2\"><h2>Second Level</h2></div>\n" +
            "  <h3>Third</h3><h4>Fourth</h4>\n" +
            "  <ul><li>Outer item<ul><li>Nested item</li></ul></li></ul>\n" +
            "  <ol><li>First ordered</li><li>Second ordered</li></ol>\n" +
            "  <pre><code>line 1\n  indented &lt;tag&gt;</code></pre>\n" +
            "  <hr>\n" +
            "  <p>Before break<br>After break</p>\n" +
            "  <style>.inline { display: none; } BODY_CSS_SECRET</style>\n" +
            "  <script>console.log('BODY_JS_SECRET');</script>\n" +
            "  <img src=\"a.png\" alt=\"pic\"><img src=\"b.png\">\n" +
            "  <form action=\"/go\"><input type=\"text\" name=\"q\"></form>\n" +
            "  <iframe src=\"x.html\">IFRAME_SECRET</iframe>\n" +
            "  <video src=\"v.mp4\"></video><audio src=\"a.mp3\"></audio>\n" +
            "  <table><tr><td>Cell A</td><td>Cell B</td></tr></table>\n" +
            "  <svg><text>SVG_SECRET</text></svg><canvas></canvas>\n" +
            "</body></html>";

        HtmlReadResult res = HtmlReader.Read(html, "http://127.0.0.1/test");
        FlowDocument doc = res.Document;
        PageConfession conf = res.Confession;
        string all = DocText(doc);

        Check(doc.Title == "Reykjav\u00EDk & \u00DE\u00F3r's Page", "HtmlReader decodes title entities");
        Check(all.IndexOf("HEAD_CSS_SECRET", StringComparison.Ordinal) < 0 &&
              all.IndexOf("BODY_CSS_SECRET", StringComparison.Ordinal) < 0 &&
              all.IndexOf("HEAD_JS_SECRET", StringComparison.Ordinal) < 0 &&
              all.IndexOf("BODY_JS_SECRET", StringComparison.Ordinal) < 0 &&
              all.IndexOf("HTML_COMMENT_SECRET", StringComparison.Ordinal) < 0 &&
              all.IndexOf("SVG_SECRET", StringComparison.Ordinal) < 0 &&
              all.IndexOf("IFRAME_SECRET", StringComparison.Ordinal) < 0,
              "HtmlReader strips head/script/style/comment/svg/iframe text");
        Check(all.IndexOf("NOSCRIPT_SECRET", StringComparison.Ordinal) >= 0,
              "HtmlReader keeps noscript fallback text");

        Check(HasBlock(doc, FlowBlockKind.Heading1, "Main Heading \u2014 \u00FE\u00F0"), "HtmlReader preserves h1 + numeric/named entities");
        Check(HasBlock(doc, FlowBlockKind.Heading2, "Second Level"), "HtmlReader preserves h2");
        Check(HasBlock(doc, FlowBlockKind.Heading3, "Third"), "HtmlReader preserves h3");
        Check(HasBlock(doc, FlowBlockKind.Heading4, "Fourth"), "HtmlReader preserves h4");
        Check(HasBlock(doc, FlowBlockKind.Rule, null), "HtmlReader preserves hr as Rule");
        Check(HasBlock(doc, FlowBlockKind.Preformatted, "  indented <tag>"), "HtmlReader preserves pre indentation and decodes entities");
        Check(HasBlock(doc, FlowBlockKind.Paragraph, "Before break") && HasBlock(doc, FlowBlockKind.Paragraph, "After break"),
              "HtmlReader splits br cleanly");

        bool hasAnchorSec2 = false;
        bool hasNestedList = false;
        bool hasOrderedTwo = false;
        bool hasStrong = false, hasEm = false, hasCode = false, hasLink = false;
        foreach (var b in doc.Blocks)
        {
            if (b.AnchorId == "sec2" && b.Kind == FlowBlockKind.Heading2) hasAnchorSec2 = true;
            if (b.Kind == FlowBlockKind.ListItem && b.IndentLevel == 1 && b.Bullet == "\u2022") hasNestedList = true;
            if (b.Kind == FlowBlockKind.ListItem && b.Bullet == "2.") hasOrderedTwo = true;
            if (b.Runs != null)
            {
                foreach (var r in b.Runs)
                {
                    if (r.Kind == FlowRunKind.Strong && r.Text == "bold") hasStrong = true;
                    if (r.Kind == FlowRunKind.Emphasis && r.Text == "italic") hasEm = true;
                    if (r.Kind == FlowRunKind.Code && r.Text == "code()") hasCode = true;
                    if (r.Kind == FlowRunKind.Link && r.Text == "Go Next" && r.Target == "/next") hasLink = true;
                }
            }
        }
        Check(hasAnchorSec2, "HtmlReader attaches id anchor from container to heading");
        Check(hasNestedList, "HtmlReader tracks nested list IndentLevel and bullet");
        Check(hasOrderedTwo, "HtmlReader numbers ordered list items");
        Check(hasStrong && hasEm && hasCode && hasLink, "HtmlReader preserves strong, emphasis, code, and link runs");

        Check(conf.Scripts == 2, "PageConfession counts 2 scripts");
        Check(conf.Styles == 3, "PageConfession counts 3 styles (2 style + 1 link stylesheet)");
        Check(conf.Images == 2, "PageConfession counts 2 images");
        Check(conf.Forms == 2, "PageConfession counts 2 form controls (form + input)");
        Check(conf.Iframes == 1, "PageConfession counts 1 iframe");
        Check(conf.Media == 2, "PageConfession counts 2 media elements (video + audio)");
        Check(conf.Tables == 1, "PageConfession counts 1 table");
        Check(conf.VectorCanvas == 2, "PageConfession counts 2 svg/canvas elements");
        Check(conf.TotalUnheld == 15, "PageConfession total unheld is 15");
        string summary = conf.Summary();
        Check(summary.IndexOf("2 scripts", StringComparison.Ordinal) >= 0 &&
              summary.IndexOf("3 styles", StringComparison.Ordinal) >= 0 &&
              summary.IndexOf("2 images", StringComparison.Ordinal) >= 0 &&
              summary.IndexOf("1 table", StringComparison.Ordinal) >= 0,
              "PageConfession summary names unheld features plainly");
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
        if (!string.IsNullOrEmpty(contentType)) resp.ContentType = contentType;
        resp.ContentLength64 = body.Length;
        using (var s = resp.OutputStream)
        {
            if (body.Length > 0) s.Write(body, 0, body.Length);
        }
    }

    static void TestEndToEndLocalServer()
    {
        int port = FreePort();
        int deadPort = FreePort();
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
                try
                {
                    string p = ctx.Request.Url.AbsolutePath;
                    if (p == "/home")
                    {
                        var sb = new StringBuilder();
                        sb.Append("<!doctype html><html><head><title>Home</title><style>h1{color:white}</style></head><body>");
                        sb.Append("<h1 id=\"top\">Welcome to \u00CDsland</h1>");
                        sb.Append("<p><a href=\"page2\">Go to Page 2</a> | <a href=\"#bottom\">Jump bottom</a> | <a href=\"mailto:a@b.test\">Mail</a> | <a href=\"javascript:alert(1)\">JS</a></p>");
                        for (int i = 0; i < 24; i++)
                            sb.Append("<p>Filler paragraph " + i + " to make the document tall enough to scroll to the bottom anchor cleanly.</p>");
                        sb.Append("<h2 id=\"bottom\">Bottom Section</h2>");
                        sb.Append("<script>var ignored = 1;</script><img src=\"x.png\">");
                        sb.Append("</body></html>");
                        WriteResponse(ctx.Response, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(sb.ToString()));
                    }
                    else if (p == "/page2")
                    {
                        ctx.Response.StatusCode = 302;
                        ctx.Response.Headers["Location"] = "/final";
                        ctx.Response.ContentLength64 = 0;
                        ctx.Response.OutputStream.Close();
                    }
                    else if (p == "/final")
                    {
                        string body = "<html><head><title>Final Page</title></head><body><h1>Arrived at Final</h1><p><a href=\"/home\">Back Home</a></p></body></html>";
                        WriteResponse(ctx.Response, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(body));
                    }
                    else if (p == "/missing")
                    {
                        string body = "<html><head><title>404</title></head><body><h1>Not Found Here</h1><p>Custom 404 body</p></body></html>";
                        WriteResponse(ctx.Response, 404, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(body));
                    }
                    else if (p == "/plain")
                    {
                        WriteResponse(ctx.Response, 200, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("hello plain\nline two"));
                    }
                    else if (p == "/data.json")
                    {
                        WriteResponse(ctx.Response, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true,\"city\":\"Reykjav\u00EDk\"}"));
                    }
                    else if (p == "/blob")
                    {
                        byte[] bin = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01, 0xFF, 0xFE };
                        WriteResponse(ctx.Response, 200, "application/octet-stream", bin);
                    }
                    else
                    {
                        WriteResponse(ctx.Response, 404, "text/plain", Encoding.UTF8.GetBytes("unknown route"));
                    }
                }
                catch { }
            }
        }));
        serverThread.IsBackground = true;
        serverThread.Start();

        try
        {
            var field = FieldParser.Parse("fields/browser.trio");
            var sp = new BrowserSpecies(field);
            using (var panel = (BrowserPanel)sp.Build())
            {
                panel.Size = new Size(800, 500);
                panel.Surface.Size = new Size(800, 380);

                // 1. Navigate to /home
                BorderCrossing c1 = panel.Navigate(prefix + "home");
                Check(c1.Kind == BorderKind.Open && c1.StatusCode == 200, "local /home crossing opens with 200");
                Check(panel.CurrentDocument != null && DocText(panel.CurrentDocument).IndexOf("Welcome to \u00CDsland", StringComparison.Ordinal) >= 0,
                      "local /home renders Icelandic heading");
                Check(panel.CurrentConfession != null && panel.CurrentConfession.Scripts == 1 &&
                      panel.CurrentConfession.Styles == 1 && panel.CurrentConfession.Images == 1,
                      "local /home confession counts 1 script, 1 style, 1 image");
                Check(panel.CurrentConfessionText.IndexOf("200", StringComparison.Ordinal) >= 0 &&
                      panel.CurrentConfessionText.IndexOf("1 script", StringComparison.Ordinal) >= 0,
                      "local /home confession strip names status and unheld features");

                // 2. In-page #bottom anchor jump
                bool jumped = panel.ActivateLink("#bottom");
                Check(jumped && panel.CurrentAddress == prefix + "home", "in-page #bottom anchor scrolls without leaving /home");

                // 3. Non-HTTP link refusals (mailto: and javascript:)
                bool mailOk = panel.ActivateLink("mailto:a@b.test");
                Check(!mailOk && panel.CurrentAddress == prefix + "home" &&
                      panel.CurrentConfessionText.IndexOf("unsupported-scheme", StringComparison.OrdinalIgnoreCase) >= 0,
                      "mailto: link refused honestly in confession while keeping current page");

                bool jsOk = panel.ActivateLink("javascript:alert(1)");
                Check(!jsOk && panel.CurrentAddress == prefix + "home" &&
                      panel.CurrentConfessionText.IndexOf("unsupported-scheme", StringComparison.OrdinalIgnoreCase) >= 0,
                      "javascript: link refused honestly in confession");

                // 4. Relative link follow + 302 redirect -> /final
                bool followed = panel.ActivateLink("page2");
                Check(followed && panel.CurrentCrossing != null && panel.CurrentCrossing.Kind == BorderKind.Open &&
                      panel.CurrentCrossing.FinalUrl == prefix + "final" && panel.CurrentCrossing.RedirectCount == 1,
                      "relative link page2 follows 302 redirect to /final");
                Check(DocText(panel.CurrentDocument).IndexOf("Arrived at Final", StringComparison.Ordinal) >= 0,
                      "/final HTML content displayed");
                Check(panel.CanGoBack && !panel.CanGoForward && panel.TrailCount == 2,
                      "trail records 2 entries and enables Back");

                // 5. Trail Back & Forward & Reload
                BorderCrossing back = panel.GoBack();
                Check(back != null && back.FinalUrl == prefix + "home" && !panel.CanGoBack && panel.CanGoForward,
                      "GoBack returns to /home and enables Forward");
                BorderCrossing fwd = panel.GoForward();
                Check(fwd != null && fwd.FinalUrl == prefix + "final" && panel.CanGoBack && !panel.CanGoForward,
                      "GoForward returns to /final");
                int beforeReload = panel.TrailCount;
                BorderCrossing rel = panel.Reload();
                Check(rel != null && rel.FinalUrl == prefix + "final" && panel.TrailCount == beforeReload,
                      "Reload re-crosses /final without growing trail");

                // 6. HTTP 404 page shown honestly
                BorderCrossing c404 = panel.Navigate(prefix + "missing");
                Check(c404.Kind == BorderKind.Open && c404.StatusCode == 404 && c404.IsHttpError,
                      "404 returns Open with IsHttpError=true");
                Check(HasBlock(panel.CurrentDocument, FlowBlockKind.Notice, "404") &&
                      DocText(panel.CurrentDocument).IndexOf("Not Found Here", StringComparison.Ordinal) >= 0,
                      "404 renders Notice banner plus remote 404 body");
                Check(panel.CurrentConfessionText.IndexOf("404", StringComparison.Ordinal) >= 0,
                      "404 confession strip names HTTP 404");

                // 7. Plain text & JSON
                BorderCrossing cPlain = panel.Navigate(prefix + "plain");
                Check(cPlain.Kind == BorderKind.Open && cPlain.Payload == PayloadKind.PlainText &&
                      HasBlock(panel.CurrentDocument, FlowBlockKind.Preformatted, "hello plain"),
                      "text/plain renders as Preformatted");

                BorderCrossing cJson = panel.Navigate(prefix + "data.json");
                Check(cJson.Kind == BorderKind.Open && cJson.Payload == PayloadKind.PlainText &&
                      HasBlock(panel.CurrentDocument, FlowBlockKind.Preformatted, "Reykjav\u00EDk"),
                      "application/json renders as Preformatted with UTF-8");

                // 8. Binary payload
                BorderCrossing cBin = panel.Navigate(prefix + "blob");
                Check(cBin.Kind == BorderKind.Open && cBin.Payload == PayloadKind.Binary &&
                      HasBlock(panel.CurrentDocument, FlowBlockKind.Notice, "application/octet-stream") &&
                      panel.CurrentConfessionText.IndexOf("binary", StringComparison.OrdinalIgnoreCase) >= 0,
                      "binary response shows honest Notice + confession without dumping raw bytes");

                // 9. Broken border (connection refused on unused localhost port + unsupported scheme direct nav)
                panel.BorderOptions = new BorderOptions { TimeoutMs = 4000 };
                BorderCrossing cDead = panel.Navigate("http://127.0.0.1:" + deadPort + "/down");
                Check(cDead.Kind == BorderKind.Closed && cDead.Fault != null &&
                      HasBlock(panel.CurrentDocument, FlowBlockKind.Heading1, "Border closed") &&
                      panel.CurrentConfessionText.IndexOf("border closed", StringComparison.OrdinalIgnoreCase) >= 0,
                      "closed border renders honest Border closed page and confession");

                BorderCrossing cScheme = panel.Navigate("file:///C:/Windows/win.ini");
                Check(cScheme.Kind == BorderKind.Closed && cScheme.Fault != null && cScheme.Fault.Code == "unsupported-scheme" &&
                      panel.CurrentConfessionText.IndexOf("unsupported-scheme", StringComparison.OrdinalIgnoreCase) >= 0,
                      "direct non-HTTP navigation refused honestly as closed border");
            }
        }
        finally
        {
            running = false;
            try { listener.Stop(); } catch { }
            try { listener.Close(); } catch { }
        }
    }

    static void TestLiveExampleCom()
    {
        var field = FieldParser.Parse("fields/browser.trio");
        var sp = new BrowserSpecies(field);
        using (var panel = (BrowserPanel)sp.Build())
        {
            panel.BorderOptions = new BorderOptions { TimeoutMs = 15000 };
            BorderCrossing c = panel.Navigate("https://example.com");
            Check(c.Kind == BorderKind.Open && c.StatusCode == 200 && c.Payload == PayloadKind.Html,
                  "live https://example.com crosses open with 200 HTML");
            string text = DocText(panel.CurrentDocument);
            Check(panel.CurrentDocument != null &&
                  panel.CurrentDocument.Title.IndexOf("Example", StringComparison.OrdinalIgnoreCase) >= 0 &&
                  (text.IndexOf("documentation examples", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Example Domain", StringComparison.OrdinalIgnoreCase) >= 0),
                  "live https://example.com renders Example title and body prose");
            Check(panel.CurrentConfessionText.IndexOf("200", StringComparison.Ordinal) >= 0,
                  "live https://example.com confession strip reports HTTP 200");
            Console.WriteLine("  LIVE example.com -> " + panel.CurrentConfessionText);
        }
    }

    static void Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        bool offline = false;
        foreach (string a in args) if (a == "--offline") offline = true;

        TestProseAndField();
        TestHtmlReader();
        TestEndToEndLocalServer();
        if (!offline) TestLiveExampleCom();

        Console.WriteLine(string.Format("BrowserTests: {0} passed, {1} failed", passed, failed));
        if (failed > 0) Environment.Exit(1);
    }
}
