// PictureCrossing verification. Own exe. Local HttpListener on 127.0.0.1.
// Strict C# 5. Compiles with Border.cs and PictureCrossing.cs only.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Trio;

class PictureCrossingTests
{
    static int passed;
    static int failed;
    static int hits;
    static volatile bool stop;
    static readonly object hitLock = new object();

    static void Check(bool condition, string name)
    {
        Console.WriteLine((condition ? "PASS " : "FAIL ") + name);
        if (condition) passed++;
        else failed++;
    }

    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Run();
        Console.WriteLine("SUMMARY " + passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run()
    {
        int port = FindFreePort();
        HttpListener listener = null;
        for (int attempt = 0; attempt < 5 && listener == null; attempt++)
        {
            if (attempt > 0) port = FindFreePort();
            HttpListener candidate = new HttpListener();
            candidate.Prefixes.Add("http://127.0.0.1:" + port + "/");
            try
            {
                candidate.Start();
                listener = candidate;
            }
            catch
            {
                try { candidate.Close(); }
                catch { }
            }
        }

        Check(listener != null, "Local HttpListener started");
        if (listener == null) return;

        byte[] png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x11, 0x22, 0x33, 0x44 };
        byte[] jpegMagic = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
        byte[] svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>");
        string root = "http://127.0.0.1:" + port;
        hits = 0;
        stop = false;

        Thread server = new Thread(delegate()
        {
            while (!stop && listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = listener.GetContext(); }
                catch { break; }
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    Serve((HttpListenerContext)state, png, jpegMagic, svg);
                }, ctx);
            }
        });
        server.IsBackground = true;
        server.Start();

        try
        {
            int before = Hits();
            PictureFetch held = PictureCrossing.Fetch(root + "/page.html", "dot.png", null);
            bool match = BytesEqual(held.Bytes, png);
            Check(held.Held && held.Fault == null && held.MediaType == "image/png" && match
                && held.Url == root + "/dot.png" && Hits() == before + 1,
                "relative src resolves and PNG is Held with matching bytes");

            PictureFetch svgFetch = PictureCrossing.Fetch(root + "/page.html", "mark.svg", null);
            Check(!svgFetch.Held && svgFetch.Fault != null && svgFetch.Fault.Code == "unheld-type",
                "svg content-type is not Held");

            PictureFetch missing = PictureCrossing.Fetch(root + "/page.html", "missing.png", null);
            Check(!missing.Held && missing.Fault != null && missing.Fault.Code == "http-error",
                "404 is not Held");

            int beforeData = Hits();
            PictureFetch data = PictureCrossing.Fetch(root + "/page.html", "data:image/png;base64,AAAA", null);
            Check(!data.Held && data.Fault != null && data.Fault.Code == "unsupported-scheme" && Hits() == beforeData,
                "data: is not Held and does not hit the listener");

            int beforeEmpty = Hits();
            PictureFetch empty = PictureCrossing.Fetch(root + "/page.html", "   ", null);
            Check(!empty.Held && empty.Fault != null && empty.Fault.Code == "invalid-address" && Hits() == beforeEmpty,
                "missing src is not Held");

            PictureFetch sniffed = PictureCrossing.Fetch(root + "/page.html", "raw.bin", null);
            Check(sniffed.Held && sniffed.MediaType == "image/jpeg" && BytesEqual(sniffed.Bytes, jpegMagic),
                "octet-stream with JPEG magic is Held");

            PictureFetch webp = PictureCrossing.Fetch(root + "/page.html", "pic.webp", null);
            Check(!webp.Held && webp.Fault != null && webp.Fault.Code == "unheld-type",
                "image/webp is not Held");

            BorderOptions caller = new BorderOptions();
            caller.MaxBytes = 64;
            caller.KeepBytes = false;
            caller.Accept = "text/html";
            PictureFetch capped = PictureCrossing.Fetch(root + "/page.html", "dot.png", caller);
            Check(capped.Held && caller.KeepBytes == false && caller.Accept == "text/html" && caller.MaxBytes == 64,
                "Fetch does not mutate the caller's options");

            BorderOptions tiny = new BorderOptions();
            tiny.MaxBytes = 4;
            PictureFetch tooBig = PictureCrossing.Fetch(root + "/page.html", "dot.png", tiny);
            Check(!tooBig.Held && tooBig.Fault != null && tooBig.Fault.Code == "too-large",
                "caller MaxBytes still caps the picture fetch");
        }
        finally
        {
            stop = true;
            try { listener.Stop(); } catch { }
            try { listener.Close(); } catch { }
            try { server.Join(1000); } catch { }
        }
    }

    static void Serve(HttpListenerContext ctx, byte[] png, byte[] jpegMagic, byte[] svg)
    {
        HttpListenerResponse res = ctx.Response;
        try
        {
            lock (hitLock) { hits++; }
            string path = ctx.Request.Url.AbsolutePath;
            if (path == "/dot.png")
            {
                Write(res, 200, "OK", "image/png", png);
            }
            else if (path == "/mark.svg")
            {
                Write(res, 200, "OK", "image/svg+xml", svg);
            }
            else if (path == "/raw.bin")
            {
                Write(res, 200, "OK", "application/octet-stream", jpegMagic);
            }
            else if (path == "/pic.webp")
            {
                Write(res, 200, "OK", "image/webp", new byte[] { 0x52, 0x49, 0x46, 0x46 });
            }
            else if (path == "/missing.png")
            {
                Write(res, 404, "Not Found", "text/plain", Encoding.ASCII.GetBytes("missing"));
            }
            else
            {
                Write(res, 404, "Not Found", "text/plain", Encoding.ASCII.GetBytes("unknown"));
            }
        }
        catch
        {
            try { res.Abort(); } catch { }
        }
    }

    static void Write(HttpListenerResponse res, int status, string desc, string contentType, byte[] data)
    {
        res.StatusCode = status;
        res.StatusDescription = desc;
        res.ContentType = contentType;
        res.ContentLength64 = data.Length;
        if (data.Length > 0) res.OutputStream.Write(data, 0, data.Length);
        res.Close();
    }

    static int Hits()
    {
        lock (hitLock) { return hits; }
    }

    static bool BytesEqual(byte[] left, byte[] right)
    {
        if (left == null || right == null) return false;
        if (left.Length != right.Length) return false;
        for (int i = 0; i < left.Length; i++)
        {
            if (left[i] != right[i]) return false;
        }
        return true;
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
