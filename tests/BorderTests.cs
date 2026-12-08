// Independent Seam 1 (Network Border) verification suite.
// Uses a local HttpListener on an ephemeral 127.0.0.1 port.
// Compiles strictly with Border.cs (zero WinForms / Drawing / HTML dependencies), C# 5.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Trio;

class BorderTests
{
    static int passed;
    static int failed;

    static void Check(bool condition, string name)
    {
        Console.WriteLine((condition ? "PASS " : "FAIL ") + name);
        if (condition) passed++;
        else failed++;
    }

    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        RunPureTests();
        RunLocalHttpTests();

        Console.WriteLine("SUMMARY " + passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    static void RunPureTests()
    {
        // NormalizeAddress
        Check(NetworkBorder.NormalizeAddress(null) == "", "NormalizeAddress null -> empty");
        Check(NetworkBorder.NormalizeAddress("   ") == "", "NormalizeAddress whitespace -> empty");
        Check(NetworkBorder.NormalizeAddress("example.com") == "https://example.com", "NormalizeAddress bare domain adds https");
        Check(NetworkBorder.NormalizeAddress("  example.com/path?q=1  ") == "https://example.com/path?q=1", "NormalizeAddress trims and adds https");
        Check(NetworkBorder.NormalizeAddress("http://example.com/a") == "http://example.com/a", "NormalizeAddress preserves http");
        Check(NetworkBorder.NormalizeAddress("HTTPS://example.com/a") == "https://example.com/a", "NormalizeAddress lowercases https scheme");
        Check(NetworkBorder.NormalizeAddress("//example.com/a") == "https://example.com/a", "NormalizeAddress scheme-relative adds https:");
        Check(NetworkBorder.NormalizeAddress("localhost:8080/page") == "http://localhost:8080/page", "NormalizeAddress localhost:port adds http");
        Check(NetworkBorder.NormalizeAddress("127.0.0.1:9123/test") == "http://127.0.0.1:9123/test", "NormalizeAddress 127.0.0.1:port adds http");
        Check(NetworkBorder.NormalizeAddress("example.com:8443/x") == "https://example.com:8443/x", "NormalizeAddress host:port adds https");
        Check(NetworkBorder.NormalizeAddress("mailto:test@example.com") == "mailto:test@example.com", "NormalizeAddress keeps mailto scheme intact");
        Check(NetworkBorder.NormalizeAddress("javascript:void(0)") == "javascript:void(0)", "NormalizeAddress keeps javascript scheme intact");
        Check(NetworkBorder.NormalizeAddress("file:///C:/test.html") == "file:///C:/test.html", "NormalizeAddress keeps file scheme intact");

        // TLS 1.2+ static configuration check (triggered when NetworkBorder type initializes)
        bool tls12Enabled = (ServicePointManager.SecurityProtocol & (SecurityProtocolType)3072) != 0;
        Check(tls12Enabled, "TLS 1.2 enabled in ServicePointManager.SecurityProtocol");

        // TryResolveLink
        string resolved;
        BorderFault fault;
        string baseUrl = "https://example.com/docs/guide/index.html";

        Check(NetworkBorder.TryResolveLink(baseUrl, "next.html", out resolved, out fault)
            && resolved == "https://example.com/docs/guide/next.html" && fault == null,
            "TryResolveLink relative sibling");

        Check(NetworkBorder.TryResolveLink(baseUrl, "../intro?v=2", out resolved, out fault)
            && resolved == "https://example.com/docs/intro?v=2" && fault == null,
            "TryResolveLink parent relative with query");

        Check(NetworkBorder.TryResolveLink(baseUrl, "/about", out resolved, out fault)
            && resolved == "https://example.com/about" && fault == null,
            "TryResolveLink root-relative");

        Check(NetworkBorder.TryResolveLink(baseUrl, "#chapter-3", out resolved, out fault)
            && resolved == "https://example.com/docs/guide/index.html#chapter-3" && fault == null,
            "TryResolveLink fragment");

        Check(NetworkBorder.TryResolveLink(baseUrl, "//other.example/path", out resolved, out fault)
            && resolved == "https://other.example/path" && fault == null,
            "TryResolveLink scheme-relative");

        Check(NetworkBorder.TryResolveLink(baseUrl, "http://plain.example/ok", out resolved, out fault)
            && resolved == "http://plain.example/ok" && fault == null,
            "TryResolveLink absolute http");

        Check(!NetworkBorder.TryResolveLink(baseUrl, "mailto:hi@example.com", out resolved, out fault)
            && resolved == null && fault != null && fault.Code == "unsupported-scheme",
            "TryResolveLink rejects mailto:");

        Check(!NetworkBorder.TryResolveLink(baseUrl, "javascript:alert(1)", out resolved, out fault)
            && resolved == null && fault != null && fault.Code == "unsupported-scheme",
            "TryResolveLink rejects javascript:");

        Check(!NetworkBorder.TryResolveLink(baseUrl, "file:///C:/Windows/win.ini", out resolved, out fault)
            && resolved == null && fault != null && fault.Code == "unsupported-scheme",
            "TryResolveLink rejects file:");

        Check(!NetworkBorder.TryResolveLink(baseUrl, "ftp://ftp.example.com/a", out resolved, out fault)
            && resolved == null && fault != null && fault.Code == "unsupported-scheme",
            "TryResolveLink rejects ftp:");

        Check(!NetworkBorder.TryResolveLink(baseUrl, "data:text/plain,hello", out resolved, out fault)
            && resolved == null && fault != null && fault.Code == "unsupported-scheme",
            "TryResolveLink rejects data:");

        Check(!NetworkBorder.TryResolveLink(baseUrl, "   ", out resolved, out fault)
            && resolved == null && fault != null && fault.Code == "invalid-address",
            "TryResolveLink rejects empty href");

        Check(!NetworkBorder.TryResolveLink("not a base", "next.html", out resolved, out fault)
            && resolved == null && fault != null && fault.Code == "invalid-address",
            "TryResolveLink rejects relative link with invalid base");

        // Invalid addresses via Cross
        BorderCrossing cEmpty = NetworkBorder.Cross("", null);
        Check(cEmpty.Kind == BorderKind.Closed && cEmpty.StatusCode == 0 && cEmpty.Text == ""
            && !cEmpty.IsHttpError && cEmpty.Fault != null && cEmpty.Fault.Code == "invalid-address",
            "Cross empty address -> invalid-address");

        BorderCrossing cSpaces = NetworkBorder.Cross("not a valid address", null);
        Check(cSpaces.Kind == BorderKind.Closed && cSpaces.Fault != null && cSpaces.Fault.Code == "invalid-address",
            "Cross whitespace address -> invalid-address");

        BorderCrossing cNoHost = NetworkBorder.Cross("http://", null);
        Check(cNoHost.Kind == BorderKind.Closed && cNoHost.Fault != null && cNoHost.Fault.Code == "invalid-address",
            "Cross missing host -> invalid-address");

        // Unsupported schemes via Cross
        string[] badSchemes = new string[]
        {
            "mailto:user@example.com",
            "javascript:alert(1)",
            "file:///C:/Windows/win.ini",
            "ftp://example.com/readme.txt",
            "data:text/html,<h1>Hi</h1>",
            "C:\\Windows\\win.ini"
        };
        for (int i = 0; i < badSchemes.Length; i++)
        {
            BorderCrossing c = NetworkBorder.Cross(badSchemes[i], null);
            Check(c.Kind == BorderKind.Closed && c.StatusCode == 0 && c.Text == ""
                && c.Fault != null && c.Fault.Code == "unsupported-scheme"
                && c.Summary().IndexOf("unsupported-scheme", StringComparison.Ordinal) >= 0,
                "Cross unsupported scheme -> " + badSchemes[i]);
        }

        // BorderOptions defaults
        BorderOptions def = new BorderOptions();
        Check(def.TimeoutMs == 15000 && def.MaxBytes == 2 * 1024 * 1024 && def.MaxRedirects == 8
            && def.UserAgent == "Trio-Browser/0.1 (Windows)",
            "BorderOptions defaults match blueprint");
    }

    static void RunLocalHttpTests()
    {
        HttpListener listener = null;
        int port = 0;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            port = FindFreePort();
            HttpListener candidate = new HttpListener();
            candidate.Prefixes.Add("http://127.0.0.1:" + port + "/");
            try
            {
                candidate.Start();
                listener = candidate;
                break;
            }
            catch
            {
                try { candidate.Close(); }
                catch { }
            }
        }

        Check(listener != null, "Local HttpListener started on 127.0.0.1:" + port);
        if (listener == null) return;

        string root = "http://127.0.0.1:" + port;
        string icelandicHtml = "<!doctype html><html><head><title>Pr\u00F3f</title></head><body><h1>Hall\u00F3 heimur</h1><p>\u00E1 \u00F0 \u00E9 \u00ED \u00F3 \u00FA \u00FD \u00FE \u00E6 \u00F6 \u00C1 \u00D0 \u00C9 \u00CD \u00D3 \u00DA \u00DD \u00DE \u00C6 \u00D6</p></body></html>";
        byte[] pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0xFF, 0xFE, 0x00, 0x01, 0x80, 0x99 };
        byte[] pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n");
        byte[] binBytes = new byte[] { 0x00, 0x01, 0x02, 0xFF, 0xFE, 0xFD, 0x7F, 0x80 };

        volatileStop = false;
        Thread serverThread = new Thread(delegate()
        {
            while (!volatileStop && listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = listener.GetContext();
                }
                catch
                {
                    break;
                }

                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    HandleRequest((HttpListenerContext)state, icelandicHtml, pngBytes, pdfBytes, binBytes);
                }, ctx);
            }
        });
        serverThread.IsBackground = true;
        serverThread.Start();

        try
        {
            // 1. 200 HTML with UTF-8 Icelandic text
            BorderCrossing html = NetworkBorder.Cross(root + "/html", null);
            Check(html.Kind == BorderKind.Open && html.StatusCode == 200 && !html.IsHttpError && html.Fault == null,
                "200 HTML open and not error");
            Check(html.Payload == PayloadKind.Html && html.MediaType == "text/html",
                "200 HTML classified as Html with text/html media type");
            Check(html.Text == icelandicHtml && html.ByteLength == Encoding.UTF8.GetByteCount(icelandicHtml),
                "200 HTML preserves UTF-8 Icelandic text and exact ByteLength");
            Check(html.RedirectCount == 0 && html.FinalUrl == root + "/html" && html.Summary().IndexOf("200", StringComparison.Ordinal) >= 0,
                "200 HTML FinalUrl, RedirectCount=0, and Summary");

            // 1b. Invalid charset fallback + BOM stripping + ISO-8859-1 decoding
            BorderCrossing badCs = NetworkBorder.Cross(root + "/bad-charset", null);
            Check(badCs.Kind == BorderKind.Open && badCs.Payload == PayloadKind.Html
                && badCs.Text.IndexOf("\u00FE\u00F6kk", StringComparison.Ordinal) >= 0,
                "Invalid charset falls back gracefully to UTF-8");

            BorderCrossing bom = NetworkBorder.Cross(root + "/bom", null);
            Check(bom.Kind == BorderKind.Open && bom.Payload == PayloadKind.PlainText
                && bom.Text == "BOM-stripped \u00E6\u00F6",
                "UTF-8 BOM stripped cleanly");

            BorderCrossing latin = NetworkBorder.Cross(root + "/latin1", null);
            Check(latin.Kind == BorderKind.Open && latin.Payload == PayloadKind.PlainText
                && latin.Text == "Caf\u00E9 \u00FE",
                "ISO-8859-1 charset decoded accurately");

            // 1c. Empty 200 and 204
            BorderCrossing empty200 = NetworkBorder.Cross(root + "/empty", null);
            Check(empty200.Kind == BorderKind.Open && empty200.StatusCode == 200
                && empty200.Payload == PayloadKind.Empty && empty200.ByteLength == 0 && empty200.Text == "",
                "200 empty body classified as Empty");

            // 2. Redirect chain (301 -> 302 relative -> 200)
            BorderCrossing redir = NetworkBorder.Cross(root + "/redir-start", null);
            Check(redir.Kind == BorderKind.Open && redir.StatusCode == 200 && redir.RedirectCount == 2,
                "301/302 redirect chain completes with RedirectCount=2");
            Check(redir.FinalUrl == root + "/chain/final?step=done",
                "301/302 relative Location resolves exact FinalUrl");
            Check(redir.Payload == PayloadKind.Html && redir.Text.IndexOf("Arrived safely", StringComparison.Ordinal) >= 0,
                "301/302 redirect chain delivers final HTML body");
            Check(redir.Summary().IndexOf("2 redirects", StringComparison.Ordinal) >= 0,
                "Redirect summary reports redirect count");

            // 3. Too-many-redirects fault
            BorderOptions lowRedir = new BorderOptions();
            lowRedir.MaxRedirects = 3;
            BorderCrossing loop = NetworkBorder.Cross(root + "/loop", lowRedir);
            Check(loop.Kind == BorderKind.Closed && loop.StatusCode == 0 && !loop.IsHttpError
                && loop.Fault != null && loop.Fault.Code == "too-many-redirects"
                && loop.RedirectCount == 3 && loop.Text == "",
                "Too-many-redirects returns Closed with too-many-redirects fault");

            // 3b. Redirect to unsupported scheme
            BorderCrossing badRedir = NetworkBorder.Cross(root + "/redir-file", null);
            Check(badRedir.Kind == BorderKind.Closed && badRedir.Fault != null
                && badRedir.Fault.Code == "unsupported-scheme",
                "Redirect to file: scheme rejected with unsupported-scheme");

            // 4. 404 and 500 return Open with IsHttpError=true and body
            BorderCrossing notFound = NetworkBorder.Cross(root + "/404", null);
            Check(notFound.Kind == BorderKind.Open && notFound.StatusCode == 404 && notFound.IsHttpError
                && notFound.Fault == null && notFound.Payload == PayloadKind.Html
                && notFound.Text.IndexOf("Page not found here", StringComparison.Ordinal) >= 0,
                "404 returns Open with IsHttpError=true and HTML body");

            BorderCrossing serverErr = NetworkBorder.Cross(root + "/500", null);
            Check(serverErr.Kind == BorderKind.Open && serverErr.StatusCode == 500 && serverErr.IsHttpError
                && serverErr.Fault == null && serverErr.Payload == PayloadKind.PlainText
                && serverErr.Text == "Internal server failure",
                "500 returns Open with IsHttpError=true and plain-text body");

            // 5. Plain-text, JSON, +xml, xhtml classification
            BorderCrossing plain = NetworkBorder.Cross(root + "/text", null);
            Check(plain.Kind == BorderKind.Open && plain.Payload == PayloadKind.PlainText
                && plain.MediaType == "text/plain" && plain.Text == "Plain text line 1\nLine 2",
                "text/plain classified as PlainText");

            BorderCrossing json = NetworkBorder.Cross(root + "/json", null);
            Check(json.Kind == BorderKind.Open && json.Payload == PayloadKind.PlainText
                && json.MediaType == "application/json" && json.Text == "{\"ok\":true,\"lang\":\"is\"}",
                "application/json classified as PlainText");

            BorderCrossing atom = NetworkBorder.Cross(root + "/atom", null);
            Check(atom.Kind == BorderKind.Open && atom.Payload == PayloadKind.PlainText
                && atom.MediaType == "application/atom+xml" && atom.Text.IndexOf("<feed>", StringComparison.Ordinal) >= 0,
                "application/atom+xml classified as PlainText");

            BorderCrossing xhtml = NetworkBorder.Cross(root + "/xhtml", null);
            Check(xhtml.Kind == BorderKind.Open && xhtml.Payload == PayloadKind.Html
                && xhtml.MediaType == "application/xhtml+xml",
                "application/xhtml+xml classified as Html");

            // 6. Binary classification (never dumps raw bytes into Text)
            BorderCrossing png = NetworkBorder.Cross(root + "/png", null);
            Check(png.Kind == BorderKind.Open && png.StatusCode == 200 && png.Payload == PayloadKind.Binary
                && png.MediaType == "image/png" && png.ByteLength == pngBytes.Length && png.Text == "",
                "image/png classified as Binary with empty Text and exact ByteLength");

            BorderCrossing pdf = NetworkBorder.Cross(root + "/pdf", null);
            Check(pdf.Kind == BorderKind.Open && pdf.Payload == PayloadKind.Binary
                && pdf.MediaType == "application/pdf" && pdf.ByteLength == pdfBytes.Length && pdf.Text == "",
                "application/pdf classified as Binary with empty Text");

            BorderCrossing oct = NetworkBorder.Cross(root + "/bin", null);
            Check(oct.Kind == BorderKind.Open && oct.Payload == PayloadKind.Binary
                && oct.MediaType == "application/octet-stream" && oct.ByteLength == binBytes.Length && oct.Text == "",
                "application/octet-stream classified as Binary with empty Text");

            // 7. MaxBytes cap fault (fixed Content-Length, chunked stream, and exact boundary)
            BorderOptions capOpts = new BorderOptions();
            capOpts.MaxBytes = 512;

            BorderCrossing tooLargeFixed = NetworkBorder.Cross(root + "/large-fixed", capOpts);
            Check(tooLargeFixed.Kind == BorderKind.Closed && tooLargeFixed.Fault != null
                && tooLargeFixed.Fault.Code == "too-large" && tooLargeFixed.Text == "",
                "MaxBytes exceeded (Content-Length) -> too-large fault");

            BorderCrossing tooLargeChunked = NetworkBorder.Cross(root + "/large-chunked", capOpts);
            Check(tooLargeChunked.Kind == BorderKind.Closed && tooLargeChunked.Fault != null
                && tooLargeChunked.Fault.Code == "too-large" && tooLargeChunked.Text == "",
                "MaxBytes exceeded (chunked stream) -> too-large fault");

            BorderCrossing exactCap = NetworkBorder.Cross(root + "/exact-512", capOpts);
            Check(exactCap.Kind == BorderKind.Open && exactCap.ByteLength == 512 && exactCap.Text.Length == 512,
                "MaxBytes exact boundary (512 == 512) succeeds");

            // 8. Timeout fault (slow header AND slow body)
            BorderOptions fastTimeout = new BorderOptions();
            fastTimeout.TimeoutMs = 250;

            BorderCrossing slowHeader = NetworkBorder.Cross(root + "/slow-header", fastTimeout);
            Check(slowHeader.Kind == BorderKind.Closed && slowHeader.Fault != null
                && slowHeader.Fault.Code == "timeout" && slowHeader.Text == "",
                "Slow response triggers timeout fault");

            BorderCrossing slowBody = NetworkBorder.Cross(root + "/slow-body", fastTimeout);
            Check(slowBody.Kind == BorderKind.Closed && slowBody.Fault != null
                && slowBody.Fault.Code == "timeout" && slowBody.Text == "",
                "Slow body stream triggers timeout fault");

            // 9. Honest closed-door fault on refused localhost port
            int closedPort = FindFreePort();
            BorderOptions shortOpts = new BorderOptions();
            shortOpts.TimeoutMs = 3000;
            BorderCrossing refused = NetworkBorder.Cross("http://127.0.0.1:" + closedPort + "/", shortOpts);
            Check(refused.Kind == BorderKind.Closed && refused.StatusCode == 0 && refused.Fault != null
                && (refused.Fault.Code == "offline" || refused.Fault.Code == "io-error" || refused.Fault.Code == "timeout")
                && refused.Fault.Detail.Length > 0,
                "Unreachable port returns Closed with honest fault (" + (refused.Fault != null ? refused.Fault.Code : "null") + ")");

            // 10. CrossAsync callback delivery (success + fault)
            BorderCrossing asyncOk = null;
            int callerThreadId = Thread.CurrentThread.ManagedThreadId;
            int callbackThreadId = -1;
            using (ManualResetEvent done = new ManualResetEvent(false))
            {
                NetworkBorder.CrossAsync(root + "/html", null, delegate(BorderCrossing c)
                {
                    callbackThreadId = Thread.CurrentThread.ManagedThreadId;
                    asyncOk = c;
                    done.Set();
                });
                bool signaled = done.WaitOne(5000);
                Check(signaled && asyncOk != null && asyncOk.Kind == BorderKind.Open
                    && asyncOk.StatusCode == 200 && asyncOk.Text == icelandicHtml
                    && callbackThreadId != callerThreadId,
                    "CrossAsync delivers Open crossing asynchronously on worker thread");
            }

            BorderCrossing asyncBad = null;
            using (ManualResetEvent done2 = new ManualResetEvent(false))
            {
                NetworkBorder.CrossAsync("mailto:test@example.com", null, delegate(BorderCrossing c)
                {
                    asyncBad = c;
                    done2.Set();
                });
                bool signaled2 = done2.WaitOne(5000);
                Check(signaled2 && asyncBad != null && asyncBad.Kind == BorderKind.Closed
                    && asyncBad.Fault != null && asyncBad.Fault.Code == "unsupported-scheme",
                    "CrossAsync delivers Closed fault crossing without throwing");
            }

            BorderOptions keepOn = new BorderOptions();
            keepOn.KeepBytes = true;
            BorderCrossing kept = NetworkBorder.Cross(root + "/png", keepOn);
            bool keptMatch = kept.Bytes != null && kept.Bytes.Length == pngBytes.Length;
            if (keptMatch)
            {
                for (int i = 0; i < pngBytes.Length; i++)
                {
                    if (kept.Bytes[i] != pngBytes[i]) keptMatch = false;
                }
            }
            Check(kept.Kind == BorderKind.Open && kept.Payload == PayloadKind.Binary
                && kept.MediaType == "image/png" && kept.Text == "" && keptMatch,
                "KeepBytes true retains raw PNG bytes on a Binary crossing");

            BorderOptions keepOff = new BorderOptions();
            keepOff.KeepBytes = false;
            BorderCrossing dropped = NetworkBorder.Cross(root + "/png", keepOff);
            Check(dropped.Kind == BorderKind.Open && dropped.Payload == PayloadKind.Binary
                && dropped.Text == "" && (dropped.Bytes == null || dropped.Bytes.Length == 0),
                "KeepBytes false leaves PNG Text empty and Bytes unused");
        }
        finally
        {
            volatileStop = true;
            try { listener.Stop(); }
            catch { }
            try { listener.Close(); }
            catch { }
            try { serverThread.Join(1000); }
            catch { }
        }
    }

    static volatile bool volatileStop;

    static void HandleRequest(HttpListenerContext ctx, string icelandicHtml, byte[] pngBytes, byte[] pdfBytes, byte[] binBytes)
    {
        HttpListenerResponse res = ctx.Response;
        string path = ctx.Request.Url.AbsolutePath;
        try
        {
            if (path == "/html")
            {
                WriteBytes(res, 200, "OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(icelandicHtml), true);
            }
            else if (path == "/bad-charset")
            {
                WriteBytes(res, 200, "OK", "text/html; charset=bogus-encoding-xyz", Encoding.UTF8.GetBytes("<p>\u00FE\u00F6kk</p>"), true);
            }
            else if (path == "/bom")
            {
                byte[] body = Encoding.UTF8.GetBytes("BOM-stripped \u00E6\u00F6");
                byte[] withBom = new byte[body.Length + 3];
                withBom[0] = 0xEF; withBom[1] = 0xBB; withBom[2] = 0xBF;
                Buffer.BlockCopy(body, 0, withBom, 3, body.Length);
                WriteBytes(res, 200, "OK", "text/plain", withBom, true);
            }
            else if (path == "/latin1")
            {
                byte[] latinBytes = Encoding.GetEncoding("iso-8859-1").GetBytes("Caf\u00E9 \u00FE");
                WriteBytes(res, 200, "OK", "text/plain; charset=\"iso-8859-1\"", latinBytes, true);
            }
            else if (path == "/empty")
            {
                WriteBytes(res, 200, "OK", "text/html; charset=utf-8", new byte[0], true);
            }
            else if (path == "/redir-start")
            {
                res.StatusCode = 301;
                res.StatusDescription = "Moved Permanently";
                res.AddHeader("Location", "/chain/hop2");
                res.ContentLength64 = 0;
                res.Close();
            }
            else if (path == "/chain/hop2")
            {
                res.StatusCode = 302;
                res.StatusDescription = "Found";
                res.AddHeader("Location", "final?step=done");
                res.ContentLength64 = 0;
                res.Close();
            }
            else if (path == "/chain/final")
            {
                WriteBytes(res, 200, "OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<h1>Arrived safely</h1>"), true);
            }
            else if (path == "/loop")
            {
                res.StatusCode = 302;
                res.StatusDescription = "Found";
                res.AddHeader("Location", "/loop");
                res.ContentLength64 = 0;
                res.Close();
            }
            else if (path == "/redir-file")
            {
                res.StatusCode = 302;
                res.StatusDescription = "Found";
                res.AddHeader("Location", "file:///C:/Windows/win.ini");
                res.ContentLength64 = 0;
                res.Close();
            }
            else if (path == "/404")
            {
                WriteBytes(res, 404, "Not Found", "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<h1>404</h1><p>Page not found here</p>"), true);
            }
            else if (path == "/500")
            {
                WriteBytes(res, 500, "Internal Server Error", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Internal server failure"), true);
            }
            else if (path == "/text")
            {
                WriteBytes(res, 200, "OK", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Plain text line 1\nLine 2"), true);
            }
            else if (path == "/json")
            {
                WriteBytes(res, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true,\"lang\":\"is\"}"), true);
            }
            else if (path == "/atom")
            {
                WriteBytes(res, 200, "OK", "application/atom+xml; charset=utf-8", Encoding.UTF8.GetBytes("<feed><title>Trio</title></feed>"), true);
            }
            else if (path == "/xhtml")
            {
                WriteBytes(res, 200, "OK", "application/xhtml+xml; charset=utf-8", Encoding.UTF8.GetBytes("<html><body><p>XHTML</p></body></html>"), true);
            }
            else if (path == "/png")
            {
                WriteBytes(res, 200, "OK", "image/png", pngBytes, true);
            }
            else if (path == "/pdf")
            {
                WriteBytes(res, 200, "OK", "application/pdf", pdfBytes, true);
            }
            else if (path == "/bin")
            {
                WriteBytes(res, 200, "OK", "application/octet-stream", binBytes, true);
            }
            else if (path == "/large-fixed")
            {
                WriteBytes(res, 200, "OK", "text/plain; charset=utf-8", Encoding.ASCII.GetBytes(new string('A', 4096)), true);
            }
            else if (path == "/large-chunked")
            {
                res.StatusCode = 200;
                res.ContentType = "text/plain; charset=utf-8";
                res.SendChunked = true;
                byte[] chunk = Encoding.ASCII.GetBytes(new string('B', 256));
                for (int i = 0; i < 16; i++)
                {
                    res.OutputStream.Write(chunk, 0, chunk.Length);
                    res.OutputStream.Flush();
                }
                res.Close();
            }
            else if (path == "/exact-512")
            {
                WriteBytes(res, 200, "OK", "text/plain; charset=utf-8", Encoding.ASCII.GetBytes(new string('C', 512)), true);
            }
            else if (path == "/slow-header")
            {
                Thread.Sleep(1500);
                WriteBytes(res, 200, "OK", "text/plain", Encoding.ASCII.GetBytes("late"), true);
            }
            else if (path == "/slow-body")
            {
                res.StatusCode = 200;
                res.ContentType = "text/plain; charset=utf-8";
                res.SendChunked = true;
                byte[] first = Encoding.ASCII.GetBytes("start");
                res.OutputStream.Write(first, 0, first.Length);
                res.OutputStream.Flush();
                Thread.Sleep(1500);
                byte[] rest = Encoding.ASCII.GetBytes("end");
                res.OutputStream.Write(rest, 0, rest.Length);
                res.Close();
            }
            else
            {
                WriteBytes(res, 404, "Not Found", "text/plain", Encoding.ASCII.GetBytes("unknown route"), true);
            }
        }
        catch
        {
            try { res.Abort(); }
            catch { }
        }
    }

    static void WriteBytes(HttpListenerResponse res, int status, string desc, string contentType, byte[] data, bool setLength)
    {
        res.StatusCode = status;
        res.StatusDescription = desc;
        res.ContentType = contentType;
        if (setLength) res.ContentLength64 = data.Length;
        if (data.Length > 0)
        {
            res.OutputStream.Write(data, 0, data.Length);
        }
        res.Close();
    }

    static int FindFreePort()
    {
        TcpListener l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
