// Runtime proofs for the browser and for brace, the orbit around trio.
//
// Both stay side-effect free like every other check proof:
//   browser — crosses only to a loopback fixture this proof stands up on 127.0.0.1 for a moment;
//             the remote at the field's own address stays outside, witnessed, never crossed in a check.
//   brace   — stands trio in a scratch store and scratch fields folder (TrioPaths.StandIn), tells,
//             rescues and keeps there, then removes the scratch place. The real store is never touched.
//
// What is proven is the mechanism the window itself runs (the same BrowserPanel, the same
// BraceClock edge, the same Unkept notes and shelf). What is not proven is said plainly:
// a check never waits a real minute, and never crosses to the real remote.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Trio
{
    static partial class Proofs
    {
        // ================= browser =================

        sealed class BrowserEvidence
        {
            public string Fixture = "";
            public string SetupError;
            public bool CrossOpen, CrossRedirect, CrossClosed, AddressOk, PageOk, FlowOk, FollowOk, FollowRefusesScript, TrailOk, ReloadOk, ConfessOk;
            public string CrossSay = "", ClosedSay = "", AddressSay = "", PageSay = "", FlowSay = "", FollowSay = "", TrailSay = "", ConfessSay = "";
            public int Scripts, Styles, Images;
        }

        const string HomeHtml =
            "<html><head><title>Proof Home</title><style>p{color:red}</style><script>document.title='ran';</script></head><body>" +
            "<h1>Proof home</h1>" +
            "<p>A paragraph long enough to wrap when the window is narrow: the quick brown fox jumps over the lazy dog, " +
            "and keeps on running across the field while the border watches it go and the page flows to fit.</p>" +
            "<ul><li>first item</li><li>second item</li></ul>" +
            "<p><a href=\"next\">onward</a> <a href=\"javascript:alert(1)\">a script link</a></p>" +
            "<img src=\"pic.png\" alt=\"a picture\"></body></html>";
        const string NextHtml =
            "<html><head><title>Proof Next</title></head><body><h1>Proof next</h1><p>Arrived by following.</p>" +
            "<p><a href=\"/\">home</a></p></body></html>";

        static BrowserEvidence GatherBrowser(BrowserSpec spec)
        {
            var ev = new BrowserEvidence();
            TcpListener listener = null;
            Thread server = null;
            bool stop = false;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                string prefix = "http://127.0.0.1:" + port + "/";
                ev.Fixture = "loopback fixture " + prefix;
                var l = listener;
                server = new Thread(delegate () { ServeFixture(l, ref stop); }) { IsBackground = true };
                server.Start();

                int deadPort;
                var probe = new TcpListener(IPAddress.Loopback, 0);
                probe.Start(); deadPort = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();

                using (var panel = new BrowserPanel(spec))
                {
                    panel.BorderOptions = new BorderOptions { TimeoutMs = 4000 };

                    // [address]: what the hand types is held as the place asked for, normalized.
                    var home = panel.Navigate("127.0.0.1:" + port + "/");
                    ev.AddressOk = panel.CurrentAddress == prefix;
                    ev.AddressSay = "typed “127.0.0.1:" + port + "/” held as " + panel.CurrentAddress;

                    // [crossing]: open crossing carries status, final address, type and document back.
                    ev.CrossOpen = spec.HasCrossing && home.Kind == BorderKind.Open && home.StatusCode == 200
                        && home.MediaType == "text/html" && home.FinalUrl == prefix && home.Text.Contains("Proof home");
                    var moved = panel.Navigate(prefix + "moved");
                    ev.CrossRedirect = moved.Kind == BorderKind.Open && moved.FinalUrl == prefix + "next" && moved.RedirectCount == 1
                        && panel.CurrentAddress == prefix + "next";
                    ev.CrossSay = "open " + home.StatusCode + " " + home.MediaType + " " + home.ByteLength + " bytes; /moved → "
                        + moved.FinalUrl.Replace(prefix, "/") + " after " + moved.RedirectCount + " redirect";
                    var dead = panel.Navigate("http://127.0.0.1:" + deadPort + "/down");
                    ev.CrossClosed = dead.Kind == BorderKind.Closed && dead.Fault != null && dead.Fault.Code.Length > 0
                        && panel.CurrentConfessionText.Contains(dead.Fault.Code);
                    ev.ClosedSay = "closed door named [" + (dead.Fault != null ? dead.Fault.Code : "none") + "]";

                    // [page]: home again; laid out as headings, paragraphs, lists, links; reflows to width.
                    panel.Navigate(prefix);
                    var doc = panel.CurrentDocument;
                    bool h = false, para = false, li = false, link = false;
                    if (doc != null)
                        foreach (var b in doc.Blocks)
                        {
                            if (b.Kind == FlowBlockKind.Heading1) h = true;
                            if (b.Kind == FlowBlockKind.Paragraph) para = true;
                            if (b.Kind == FlowBlockKind.ListItem) li = true;
                            foreach (var r in b.Runs) if (r.Kind == FlowRunKind.Link) link = true;
                        }
                    ev.PageOk = spec.HasPage && h && para && li && link;
                    ev.PageSay = "heading " + h + ", paragraph " + para + ", list " + li + ", link " + link;
                    if (doc != null)
                        using (var bmp = new Bitmap(1, 1))
                        using (var g = Graphics.FromImage(bmp))
                        {
                            var narrow = FlowLayout.Compute(doc, g, 280, 8, 8);
                            var wide = FlowLayout.Compute(doc, g, 1000, 8, 8);
                            ev.FlowOk = narrow.ContentHeight > wide.ContentHeight && narrow.MaxInkRight <= 280 && wide.MaxInkRight <= 1000;
                            ev.FlowSay = "280px: " + narrow.ContentHeight + "px tall, ink to " + narrow.MaxInkRight
                                + "; 1000px: " + wide.ContentHeight + "px tall, ink to " + wide.MaxInkRight;
                        }

                    // [confession]: what the page holds that this substrate cannot, counted and named.
                    var conf = panel.CurrentConfession;
                    if (conf != null) { ev.Scripts = conf.Scripts; ev.Styles = conf.Styles; ev.Images = conf.Images + conf.Media; }
                    ev.ConfessOk = spec.HasConfession && conf != null && conf.Scripts >= 1 && conf.Styles >= 1 && conf.Images >= 1
                        && panel.CurrentConfessionText.Contains("script");
                    ev.ConfessSay = "confessed " + ev.Scripts + " script, " + ev.Styles + " style, " + ev.Images + " image; the script did not run";

                    // [follow]: a tap names its target as [address]; a script link is refused, address unchanged.
                    string before = panel.CurrentAddress;
                    bool refused = !panel.ActivateLink("javascript:alert(1)") && panel.CurrentAddress == before;
                    ev.FollowRefusesScript = refused;
                    bool followed = panel.ActivateLink("next") && panel.CurrentAddress == prefix + "next"
                        && panel.CurrentCrossing != null && panel.CurrentCrossing.Kind == BorderKind.Open;
                    ev.FollowOk = spec.HasFollow && followed && refused;
                    ev.FollowSay = "tap “next” → " + panel.CurrentAddress.Replace(prefix, "/") + "; javascript: link refused " + refused;
                    if (!spec.HasFollow) panel.Navigate(prefix + "next");

                    // [trail]: one touch back, one touch forward; reload re-crosses without growing the trail.
                    int count = panel.TrailCount;
                    var back = panel.GoBack();
                    bool backOk = back != null && panel.CurrentAddress == prefix;
                    var fwd = panel.GoForward();
                    bool fwdOk = fwd != null && panel.CurrentAddress == prefix + "next";
                    ev.TrailOk = spec.HasTrail && backOk && fwdOk && panel.TrailCount == count;
                    if (spec.HasReload)
                    {
                        var re = panel.Reload();
                        ev.ReloadOk = re != null && re.Kind == BorderKind.Open && panel.TrailCount == count && panel.CurrentAddress == prefix + "next";
                    }
                    else ev.ReloadOk = true;
                    ev.TrailSay = "back → " + (back != null ? "/" : "nothing") + ", forward → /next, trail of " + panel.TrailCount
                        + (spec.HasReload ? ", reload kept it " + panel.TrailCount : "");
                }
            }
            catch (Exception ex)
            {
                ev.SetupError = ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                stop = true;
                try { if (listener != null) listener.Stop(); } catch { }
                if (server != null) server.Join(1000);
            }
            return ev;
        }

        static void ServeFixture(TcpListener listener, ref bool stop)
        {
            while (!stop)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { return; }
                using (c)
                {
                    try
                    {
                        c.ReceiveTimeout = 3000;
                        var ns = c.GetStream();
                        var head = new StringBuilder();
                        var buf = new byte[4096];
                        while (head.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
                        {
                            int n = ns.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            head.Append(Encoding.ASCII.GetString(buf, 0, n));
                        }
                        string first = head.ToString().Split('\n')[0];
                        string[] parts = first.Split(' ');
                        string path = parts.Length > 1 ? parts[1] : "/";
                        string status = "200 OK", type = "text/html; charset=utf-8", body = "", extra = "";
                        if (path == "/") body = HomeHtml;
                        else if (path == "/next") body = NextHtml;
                        else if (path == "/moved") { status = "302 Found"; extra = "Location: /next\r\n"; }
                        else { status = "404 Not Found"; type = "text/plain"; body = "not here"; }
                        byte[] b = Encoding.UTF8.GetBytes(body);
                        string resp = "HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\n" + extra
                            + "Content-Length: " + b.Length + "\r\nConnection: close\r\n\r\n";
                        byte[] hb = Encoding.ASCII.GetBytes(resp);
                        ns.Write(hb, 0, hb.Length);
                        ns.Write(b, 0, b.Length);
                        ns.Flush();
                    }
                    catch { }
                }
            }
        }

        public static ProofReport CheckBrowser(List<Intention> field, BrowserSpecies species)
        {
            var report = new ProofReport();
            var spec = species.Spec;
            BrowserEvidence ev = null;

            foreach (var it in field)
            {
                if (it.Outside || !it.Held) continue;
                Reading reading;
                if (!species.Prose.Readings.TryGetValue(it, out reading)) continue;
                if (ev == null) ev = GatherBrowser(spec);
                string noun = reading.Noun.Name;
                string body = ResultClause.Body(it);
                var claims = new List<string>();
                var unread = new List<string>();
                string broken = null;

                foreach (string piece in ResultClause.Pieces(body))
                {
                    string pl = piece.ToLowerInvariant();
                    if (Regex.IsMatch(pl, @"\b(?:scripts? run|runs? scripts?|scripts? (?:are )?executed)\b"))
                    { claims.Add(piece); broken = "this substrate runs no scripts — the fixture's script was confessed, not run"; }
                    else if (Regex.IsMatch(pl, @"\b(?:always open|never (?:stays? )?closed)\b"))
                    { claims.Add(piece); if (ev.CrossClosed) broken = "the door does close: a dead loopback port came back " + ev.ClosedSay; }
                    else if (Regex.IsMatch(pl, @"\b(?:nothing hidden|every (?:page )?feature shown|all features shown)\b"))
                    { claims.Add(piece); if (ev.Scripts + ev.Styles + ev.Images > 0) broken = "features are not shown: " + ev.ConfessSay; }
                    else if (Regex.IsMatch(pl, @"\bone touch away\b|\bwhere you have been\b"))
                    { claims.Add(piece); if (!ev.TrailOk) broken = "trail did not step back and forward in one touch (" + ev.TrailSay + ")"; }
                    else if (Regex.IsMatch(pl, @"\bthe place being asked for\b"))
                    { claims.Add(piece); if (!ev.AddressOk) broken = "address not held as asked (" + ev.AddressSay + ")"; }
                    else if (Regex.IsMatch(pl, @"\bcrossed the wire\b"))
                    { claims.Add(piece); if (!ev.CrossOpen || !ev.CrossRedirect) broken = "crossing did not carry back what crossed (" + ev.CrossSay + ")"; }
                    else if (Regex.IsMatch(pl, @"\bwhy the door stayed closed\b|\bbroken borders\b"))
                    { claims.Add(piece); if (!ev.CrossClosed) broken = "a closed door was not named (" + ev.ClosedSay + ")"; }
                    else if (Regex.IsMatch(pl, @"\breadable text\b|\bflowing to the window'?s width\b"))
                    { claims.Add(piece); if (!ev.FlowOk) broken = "text did not flow to the width (" + ev.FlowSay + ")"; }
                    else if (Regex.IsMatch(pl, @"\bchanging the held address\b|\bacross the web\b"))
                    { claims.Add(piece); if (!ev.FollowOk) broken = "following did not change the held address (" + ev.FollowSay + ")"; }
                    else if (Regex.IsMatch(pl, @"^(?:scripts|styles|media|images)\b"))
                    {
                        claims.Add(piece);
                        if (pl.StartsWith("scripts") && ev.Scripts < 1) broken = "the fixture's script was not confessed";
                        else if (pl.StartsWith("styles") && ev.Styles < 1) broken = "the fixture's style was not confessed";
                        else if ((pl.StartsWith("media") || pl.StartsWith("images")) && ev.Images < 1) broken = "the fixture's image was not confessed";
                    }
                    else unread.Add(piece);
                }

                string claimStr = claims.Count > 0 ? string.Join("; ", claims.ToArray()) : null;
                string unreadStr = unread.Count > 0 ? string.Join("; ", unread.ToArray()) : null;

                if (ev.SetupError != null)
                {
                    report.Add(new ResultProof { Intention = it, State = ProofState.Unverified,
                        Summary = "loopback fixture could not stand (" + ev.SetupError + ")", Claim = claimStr, UnreadResult = unreadStr, Species = "browser" });
                    continue;
                }
                if (broken != null)
                {
                    report.Add(new ResultProof { Intention = it, State = ProofState.Broken, Summary = broken, Claim = claimStr, UnreadResult = unreadStr, Species = "browser" });
                    continue;
                }

                bool ok; string sum;
                switch (noun)
                {
                    case "trail": ok = ev.TrailOk && ev.ReloadOk; sum = ev.TrailSay; break;
                    case "address": ok = ev.AddressOk; sum = ev.AddressSay; break;
                    case "crossing": ok = ev.CrossOpen && ev.CrossRedirect && ev.CrossClosed; sum = ev.CrossSay + "; " + ev.ClosedSay; break;
                    case "page": ok = ev.PageOk && ev.FlowOk; sum = ev.PageSay + "; " + ev.FlowSay; break;
                    case "follow": ok = ev.FollowOk; sum = ev.FollowSay; break;
                    case "confession": ok = ev.ConfessOk && ev.CrossClosed; sum = ev.ConfessSay + "; " + ev.ClosedSay; break;
                    default: ok = false; sum = "no browser proof for " + noun; break;
                }
                report.Add(new ResultProof {
                    Intention = it,
                    State = ok ? ProofState.Proven : ProofState.Broken,
                    Summary = (ok ? "" : "mechanism failed: ") + sum + " — against " + ev.Fixture,
                    Claim = claimStr, UnreadResult = unreadStr, Species = "browser"
                });
            }
            return report;
        }

        // ================= brace =================

        sealed class BraceEvidence
        {
            public string SetupError;
            public bool ClockOk, UnkeptOk, EmptyWhenKept, StaleIgnored, RescueOk, RescueNamesUnwritten, StopsWhenKept;
            public string ClockSay = "", UnkeptSay = "", RescueSay = "";
        }

        static BraceEvidence GatherBrace()
        {
            var ev = new BraceEvidence();
            string scratch = Path.Combine(Path.GetTempPath(), "trio-brace-proof-" + Guid.NewGuid().ToString("N"));
            string store = Path.Combine(scratch, "store"), fields = Path.Combine(scratch, "fields");
            string savedField = Unkept.Field;
            try
            {
                Directory.CreateDirectory(store);
                Directory.CreateDirectory(fields);
                string alpha = Path.Combine(fields, "alpha.trio"), beta = Path.Combine(fields, "beta.trio");
                File.WriteAllText(alpha, "field: alpha\r\n");
                File.WriteAllText(beta, "field: beta\r\n");
                string work = Path.Combine(scratch, "alpha-work.trio");
                string workText = "field: alpha\r\n\r\nthere: the work\r\nthat: unkept changes " + Guid.NewGuid().ToString("N") + "\r\nresult: [w]\r\n";
                File.WriteAllText(work, workText);

                using (TrioPaths.StandIn(store, fields))
                {
                    string[] children = Unkept.Children();

                    // A stale note from a window that is gone counts for nothing.
                    string unkeptDir = Path.Combine(store, "unkept");
                    Directory.CreateDirectory(unkeptDir);
                    File.WriteAllText(Path.Combine(unkeptDir, "999999.txt"), Path.GetFullPath(beta) + "\r\n0\r\n");
                    ev.StaleIgnored = Unkept.Now(children).Count == 0;

                    // [unkept]: a window tells brace it is unkept; brace sees exactly that child.
                    Unkept.Field = Path.GetFullPath(alpha);
                    Unkept.Tell(true, work);
                    var now = Unkept.Now(children);
                    ev.UnkeptOk = children.Length == 2 && now.Count == 1 && now[0] == "alpha";

                    // [clock] + [rescued]: three edges of the same clock the window runs.
                    int minutes = 0;
                    var r1 = BraceClock.Edge(ref minutes, true);
                    string shelved = Path.Combine(Unkept.Shelf, "alpha.trio");
                    ev.RescueOk = r1 != null && r1.Count == 1 && r1[0] == "alpha" && File.Exists(shelved) && File.ReadAllText(shelved) == workText;
                    File.Delete(work);
                    var r2 = BraceClock.Edge(ref minutes, true);
                    ev.RescueNamesUnwritten = r2 != null && r2.Count == 1 && r2[0] == "alpha (nothing written down yet)";
                    File.WriteAllText(work, workText);

                    // Kept: the note goes, [unkept] is empty, and the next edge rescues nothing.
                    Unkept.Tell(false);
                    ev.EmptyWhenKept = Unkept.Now(children).Count == 0;
                    var r3 = BraceClock.Edge(ref minutes, true);
                    ev.StopsWhenKept = r3 != null && r3.Count == 0;

                    ev.ClockOk = BraceClock.MinuteMs == 60000 && minutes == 3 && BraceClock.Strip(minutes) == "clock: minute 4 since brace stood";
                    ev.ClockSay = "3 edges stepped, minute " + (minutes + 1) + " shown; one edge every " + BraceClock.MinuteMs / 1000 + " s (no real minute waited)";
                    ev.UnkeptSay = "told: " + (ev.UnkeptOk ? "alpha" : "?") + " of " + children.Length + "; kept → " + (ev.EmptyWhenKept ? "none" : "still listed")
                        + "; stale note from a gone window ignored " + ev.StaleIgnored;
                    ev.RescueSay = "edge 1 copied alpha's state byte-identical onto the shelf " + ev.RescueOk
                        + "; edge 2 named “nothing written down yet” " + ev.RescueNamesUnwritten + "; after keeping, edge 3 rescued none " + ev.StopsWhenKept;
                }
            }
            catch (Exception ex) { ev.SetupError = ex.GetType().Name + ": " + ex.Message; }
            finally
            {
                Unkept.Field = savedField;
                try { Directory.Delete(scratch, true); } catch { }
            }
            return ev;
        }

        static int TimesWord(string w)
        {
            switch (w)
            {
                case "once": return 1;
                case "twice": return 2;
                case "thrice": return 3;
            }
            int n = ResultClause.CountWord(w);
            return n;
        }

        public static ProofReport CheckBrace(List<Intention> field, Dictionary<Intention, Reading> readings)
        {
            var report = new ProofReport();
            BraceEvidence ev = null;
            int edgesPerMinute = 60000 / BraceClock.MinuteMs;

            foreach (var it in field)
            {
                if (it.Outside || !it.Held) continue;
                Reading r = null;
                if (readings != null) readings.TryGetValue(it, out r);
                string body = ResultClause.Body(it);
                if (r == null || (r.Noun.Name != "clock" && r.Noun.Name != "children" && r.Noun.Name != "rescue"))
                {
                    report.Add(new ResultProof { Intention = it, State = ProofState.Unverified, Summary = "result prose not yet runtime-checked",
                        UnreadResult = string.IsNullOrEmpty(body) ? null : body, Species = "brace" });
                    continue;
                }
                if (ev == null) ev = GatherBrace();

                var claims = new List<string>();
                var unread = new List<string>();
                string broken = null;
                foreach (string piece in ResultClause.Pieces(body))
                {
                    string pl = piece.ToLowerInvariant();
                    // Denials first: a lie inside an otherwise honest piece must not hide behind it.
                    var tm = Regex.Match(pl, @"\b(once|twice|thrice|[a-z0-9]+ times) (?:a|per|each) minute\b");
                    if (Regex.IsMatch(pl, @"\bevery field\b|\ball (?:the )?(?:fields|children)\b"))
                    { claims.Add(piece); broken = "brace rescues only the unkept children that told it, not every field"; }
                    else if (tm.Success)
                    {
                        string w = tm.Groups[1].Value.Replace(" times", "");
                        int claimed = TimesWord(w);
                        claims.Add(piece);
                        if (claimed != edgesPerMinute) broken = "brace stands on " + edgesPerMinute + " edge a minute (every " + BraceClock.MinuteMs / 1000 + " s), not " + tm.Groups[1].Value;
                    }
                    else if (Regex.IsMatch(pl, @"\bempty when all are kept\b"))
                    { claims.Add(piece); if (!ev.EmptyWhenKept) broken = "unkept was not empty after keeping"; }
                    else if (Regex.IsMatch(pl, @"\buntil it is kept\b"))
                    { claims.Add(piece); if (!ev.StopsWhenKept) broken = "rescue went on after the child was kept"; }
                    else if (Regex.IsMatch(pl, @"\b(?:a )?recovery copy\b|\bautosave\b"))
                    { claims.Add(piece); if (!ev.RescueOk) broken = "the shelf copy was not the child's own state"; }
                    else if (Regex.IsMatch(pl, @"\bheld in plain sight\b|\bown minutes\b"))
                    { claims.Add(piece); if (!ev.ClockOk) broken = "the clock did not step and show its minutes"; }
                    else if (Regex.IsMatch(pl, @"\bwith changes not yet kept\b"))
                    { claims.Add(piece); if (!ev.UnkeptOk) broken = "the told child was not seen as unkept"; }
                    else unread.Add(piece);
                }
                string claimStr = claims.Count > 0 ? string.Join("; ", claims.ToArray()) : null;
                string unreadStr = unread.Count > 0 ? string.Join("; ", unread.ToArray()) : null;

                if (ev.SetupError != null)
                {
                    report.Add(new ResultProof { Intention = it, State = ProofState.Unverified,
                        Summary = "scratch store could not stand (" + ev.SetupError + ")", Claim = claimStr, UnreadResult = unreadStr, Species = "brace" });
                    continue;
                }
                if (broken != null)
                {
                    report.Add(new ResultProof { Intention = it, State = ProofState.Broken, Summary = broken, Claim = claimStr, UnreadResult = unreadStr, Species = "brace" });
                    continue;
                }
                bool ok; string sum;
                switch (r.Noun.Name)
                {
                    case "clock": ok = ev.ClockOk; sum = ev.ClockSay; break;
                    case "children": ok = ev.UnkeptOk && ev.EmptyWhenKept && ev.StaleIgnored; sum = ev.UnkeptSay; break;
                    default: ok = ev.RescueOk && ev.RescueNamesUnwritten && ev.StopsWhenKept; sum = ev.RescueSay; break;
                }
                report.Add(new ResultProof {
                    Intention = it, State = ok ? ProofState.Proven : ProofState.Broken,
                    Summary = (ok ? "" : "mechanism failed: ") + sum + " — in a scratch store",
                    Claim = claimStr, UnreadResult = unreadStr, Species = "brace"
                });
            }
            return report;
        }
    }
}
