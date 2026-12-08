using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Trio;

class BrowserPictureTests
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

    static BrowserPanel MakePanel()
    {
        var spec = new BrowserSpec();
        spec.HasCrossing = true;
        spec.HasPage = true;
        spec.HasConfession = true;
        spec.HasFollow = true;
        var panel = new BrowserPanel(spec);
        panel.Size = new Size(800, 500);
        panel.Surface.Size = new Size(800, 380);
        return panel;
    }

    static byte[] TinyPng()
    {
        return new byte[]
        {
            137, 80, 78, 71, 13, 10, 26, 10,
            0, 0, 0, 13, 73, 72, 68, 82,
            0, 0, 0, 1, 0, 0, 0, 1,
            8, 2, 0, 0, 0, 144, 119, 83,
            222, 0, 0, 0, 12, 73, 68, 65,
            84, 8, 215, 99, 248, 15, 4, 0,
            0, 1, 1, 1, 0, 27, 182, 238,
            86, 0, 0, 0, 0, 73, 69, 78,
            68, 174, 66, 96, 130
        };
    }

    static void Main()
    {
        int port = FreePort();
        string prefix = "http://127.0.0.1:" + port + "/";
        byte[] png = TinyPng();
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
                    string path = ctx.Request.Url.AbsolutePath;
                    if (path == "/dot.png")
                    {
                        WriteResponse(ctx.Response, 200, "image/png", png);
                    }
                    else if (path == "/page")
                    {
                        string html = "<html><head><title>Held</title></head><body><p>Before</p><img src=\"dot.png\" alt=\"dot\" width=\"16\" height=\"16\"></body></html>";
                        WriteResponse(ctx.Response, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
                    }
                    else if (path == "/missing-page")
                    {
                        string html = "<html><head><title>Missing</title></head><body><img src=\"missing.png\" alt=\"gone\"></body></html>";
                        WriteResponse(ctx.Response, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
                    }
                    else if (path == "/svg-page")
                    {
                        string html = "<html><head><title>Svg</title></head><body><img src=\"mark.svg\" alt=\"mark\"></body></html>";
                        WriteResponse(ctx.Response, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
                    }
                    else if (path == "/bad.png")
                    {
                        WriteResponse(ctx.Response, 200, "image/png", Encoding.UTF8.GetBytes("not-a-real-png"));
                    }
                    else if (path == "/corrupt-page")
                    {
                        string html = "<html><head><title>Corrupt</title></head><body><img src=\"bad.png\" alt=\"bad\"></body></html>";
                        WriteResponse(ctx.Response, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
                    }
                    else if (path == "/noscript-page")
                    {
                        string html = "<html><head><title>NoScript</title></head><body><noscript><img src=\"dot.png\" alt=\"dot\"></noscript></body></html>";
                        WriteResponse(ctx.Response, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
                    }
                    else if (path == "/lazy-page")
                    {
                        string html = "<html><head><title>Lazy</title></head><body><img data-mbl-postload=\"dot.png\" width=\"640\" height=\"400\"><noscript><img src=\"dot.png\" width=\"640\" height=\"400\"></noscript></body></html>";
                        WriteResponse(ctx.Response, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
                    }
                    else if (path == "/hidden-img-page")
                    {
                        string html = "<html><head><title>Hidden</title></head><body><p>Visible</p><img style=\"display:none\" src=\"dot.png\" alt=\"tracker\"></body></html>";
                        WriteResponse(ctx.Response, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
                    }
                    else
                    {
                        WriteResponse(ctx.Response, 404, "text/plain", Encoding.UTF8.GetBytes("missing"));
                    }
                }
                catch { }
            }
        }));
        serverThread.IsBackground = true;
        serverThread.Start();

        try
        {
            using (BrowserPanel panel = MakePanel())
            {
                panel.Navigate(prefix + "page");
                FlowBlock pic = FirstPicture(panel.CurrentDocument);
                Check(pic != null, "held page has a Picture block");
                Check(pic != null && pic.PictureHeld, "held page PictureHeld is true");
                Check(pic != null && pic.PictureBytes != null && pic.PictureBytes.Length == png.Length,
                    "held page PictureBytes length matches the PNG");
                Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 0,
                    "held page confession Images is 0");
                Check(pic != null && pic.PictureWidthHint == 16 && pic.PictureHeightHint == 16,
                    "held page keeps width and height hints");
            }

            using (BrowserPanel panel = MakePanel())
            {
                panel.Navigate(prefix + "missing-page");
                FlowBlock pic = FirstPicture(panel.CurrentDocument);
                Check(pic != null && !pic.PictureHeld, "404 image PictureHeld is false");
                Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 1,
                    "404 image confession Images is 1");
            }

            using (BrowserPanel panel = MakePanel())
            {
                panel.Navigate(prefix + "svg-page");
                FlowBlock pic = FirstPicture(panel.CurrentDocument);
                Check(pic != null && !pic.PictureHeld, "svg image is not held");
                Check(pic != null && pic.PictureFault == "not held (svg/webp)", "svg image fault names svg/webp");
                Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 1,
                    "svg image confession Images is 1");
            }

            using (BrowserPanel panel = MakePanel())
            {
                panel.Navigate(prefix + "corrupt-page");
                FlowBlock pic = FirstPicture(panel.CurrentDocument);
                Check(pic != null && !pic.PictureHeld, "corrupt png PictureHeld is false");
                Check(pic != null && pic.PictureBytes == null, "corrupt png keeps PictureBytes empty");
                Check(pic != null && !string.IsNullOrEmpty(pic.PictureFault), "corrupt png PictureFault is set");
                Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 1,
                    "corrupt png confession Images is 1");
            }
            using (BrowserPanel panel = MakePanel())
            {
                panel.Navigate(prefix + "noscript-page");
                FlowBlock pic = FirstPicture(panel.CurrentDocument);
                Check(pic != null && pic.PictureHeld, "noscript image PictureHeld is true");
                Check(pic != null && pic.PictureBytes != null && pic.PictureBytes.Length == png.Length,
                    "noscript image PictureBytes length matches the PNG");
                Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 0,
                    "noscript image confession Images is 0");
            }

            using (BrowserPanel panel = MakePanel())
            {
                panel.Navigate(prefix + "lazy-page");
                int pictures = 0;
                FlowBlock held = null;
                if (panel.CurrentDocument != null && panel.CurrentDocument.Blocks != null)
                {
                    for (int i = 0; i < panel.CurrentDocument.Blocks.Count; i++)
                    {
                        FlowBlock b = panel.CurrentDocument.Blocks[i];
                        if (b != null && b.Kind == FlowBlockKind.Picture)
                        {
                            pictures++;
                            if (b.PictureHeld) held = b;
                        }
                    }
                }
                Check(pictures == 1, "lazy stub plus noscript emits one picture");
                Check(held != null, "lazy stub plus noscript picture is held");
                Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 0,
                    "lazy stub plus noscript confession Images is 0");
            }

            using (BrowserPanel panel = MakePanel())
            {
                panel.Navigate(prefix + "hidden-img-page");
                FlowBlock pic = FirstPicture(panel.CurrentDocument);
                Check(pic == null, "display-none image emits no picture");
                Check(panel.CurrentConfession != null && panel.CurrentConfession.Images == 0,
                    "display-none image confession Images is 0");
            }
        }
        finally
        {
            running = false;
            try { listener.Stop(); } catch { }
            try { listener.Close(); } catch { }
        }

        Console.WriteLine("BrowserPictureTests: " + passed + " passed, " + failed + " failed");
        if (failed > 0) Environment.Exit(1);
    }
}
