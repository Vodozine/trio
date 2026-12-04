// Independent G0 glow acceptance. Compiles against the real substrate.
// Expected pixels come from the halo equation in docs/UI-SUBSTRATE-ROADMAP.md,
// not from whatever the painter happens to emit. C# 5 / .NET Framework.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using Trio;

class GlowContractTests
{
    static int passed, failed;
    static string output;
    static readonly StringBuilder probes = new StringBuilder();

    static void Check(bool condition, string name)
    {
        Console.WriteLine((condition ? "PASS " : "FAIL ") + name);
        if (condition) passed++; else failed++;
    }
    static Intention Mark(string clause, string name, string above)
    {
        return new Intention {
            There = above == null ? "the canvas" : "the canvas, above [" + above + "]",
            That = clause, Result = "[" + name + "]" };
    }
    static PictureSpec Scene(params Intention[] marks)
    { return PictureSpec.Read(new List<Intention>(marks)); }
    static ShapeSpec One(string clause, string name)
    {
        var spec = Scene(Mark(clause, name, null));
        return spec.Shapes.Count == 1 ? spec.Shapes[0] : null;
    }
    static byte[] Lock(Bitmap bitmap)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try {
            int stride = Math.Abs(data.Stride);
            var bytes = new byte[stride * data.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return bytes;
        } finally { bitmap.UnlockBits(data); }
    }
    static bool Same(Bitmap a, Bitmap b)
    {
        if (a == null || b == null || a.Size != b.Size) return false;
        var ba = Lock(a); var bb = Lock(b);
        if (ba.Length != bb.Length) return false;
        for (int i = 0; i < ba.Length; i++) if (ba[i] != bb[i]) return false;
        return true;
    }
    static Color Pixel(Bitmap bitmap, int x, int y)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try {
            var raw = new byte[4];
            System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride + x * 4), raw, 0, 4);
            return Color.FromArgb(raw[3], raw[2], raw[1], raw[0]);
        } finally { bitmap.UnlockBits(data); }
    }
    static void Probe(string line) { probes.AppendLine(line); Console.WriteLine("PROBE " + line); }
    static double Dist(double x1, double y1, double x2, double y2)
    { double dx = x2 - x1, dy = y2 - y1; return Math.Sqrt(dx * dx + dy * dy); }
    static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
    static double RoundedRectDistance(double px, double py, double x1, double y1, double x2, double y2, double radius)
    {
        double cx = (x1 + x2) / 2, cy = (y1 + y2) / 2, hx = (x2 - x1) / 2, hy = (y2 - y1) / 2;
        double r = Math.Max(0, Math.Min(radius, Math.Min(hx, hy)));
        double qx = Math.Abs(px - cx) - (hx - r), qy = Math.Abs(py - cy) - (hy - r);
        double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
        return Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - r;
    }
    static double DiscDistance(double px, double py, double cx, double cy, double span)
    { return Dist(px, py, cx, cy) - span / 2; }
    static double Seg(double px, double py, double ax, double ay, double bx, double by)
    {
        double abx = bx - ax, aby = by - ay, len2 = abx * abx + aby * aby;
        double t = len2 == 0 ? 0 : Clamp(((px - ax) * abx + (py - ay) * aby) / len2, 0, 1);
        return Dist(px, py, ax + abx * t, ay + aby * t);
    }
    static double Cross(double ax, double ay, double bx, double by, double cx, double cy)
    { return (bx - ax) * (cy - ay) - (by - ay) * (cx - ax); }
    static bool InsideTri(double px, double py, double ax, double ay, double bx, double by, double cx, double cy)
    {
        double c1 = Cross(ax, ay, bx, by, px, py), c2 = Cross(bx, by, cx, cy, px, py), c3 = Cross(cx, cy, ax, ay, px, py);
        return !((c1 < 0 || c2 < 0 || c3 < 0) && (c1 > 0 || c2 > 0 || c3 > 0));
    }
    static double WedgeDistance(double px, double py, double ax, double ay, double bx, double by, double cx, double cy)
    {
        double d = Math.Min(Seg(px, py, ax, ay, bx, by), Math.Min(Seg(px, py, bx, by, cx, cy), Seg(px, py, cx, cy, ax, ay)));
        return InsideTri(px, py, ax, ay, bx, by, cx, cy) ? -d : d;
    }
    static double HaloOf(double d, double extent, double strength)
    { return extent <= 0 ? 0 : (strength / 100.0) * Math.Pow(Math.Max(0, 1 - Math.Max(0, d) / extent), 2); }
    static int EA(double h) { return (int)Math.Round(255.0 * h); }
    static Color Over(Color under, Color over)
    {
        double ua = under.A / 255.0, oa = over.A / 255.0, a = oa + ua * (1 - oa);
        if (a <= 0) return Color.FromArgb(0, 0, 0, 0);
        int r = (int)Math.Round((over.R * oa + under.R * ua * (1 - oa)) / a);
        int g = (int)Math.Round((over.G * oa + under.G * ua * (1 - oa)) / a);
        int b = (int)Math.Round((over.B * oa + under.B * ua * (1 - oa)) / a);
        return Color.FromArgb((int)Math.Round(a * 255), r, g, b);
    }
    static Color InkA(string name, double h)
    { Color ink = Inks.Of(name); return Color.FromArgb(EA(h), ink.R, ink.G, ink.B); }
    static void COf(int side, int x, int y, out double cx, out double cy)
    { cx = (x + 0.5) / (side / 100.0); cy = (y + 0.5) / (side / 100.0); }
    static bool Near(Color got, Color expect, int tol)
    {
        return Math.Abs(got.A - expect.A) <= tol && Math.Abs(got.R - expect.R) <= tol
            && Math.Abs(got.G - expect.G) <= tol && Math.Abs(got.B - expect.B) <= tol;
    }
    static string Argb(Color c) { return c.A + "," + c.R + "," + c.G + "," + c.B; }
    static void Miss(params string[] names) { foreach (string n in names) Check(false, n); }

    const string Disc = "a disc of white at 50,50, spanning 20";
    const string Halo = ", with a halo of teal extending 10 hundredths at 80 percent strength";

    static void Recognition()
    {
        var field = FieldParser.Parse("fields/glow.trio");
        var glow = PictureSpec.Read(field);
        int held = 0;
        foreach (var it in field) if (glow.Holds(it)) held++;
        Probe("glow.trio held " + held + "/" + field.Count + " Keep=" + glow.Keep + " Animated=" + glow.Animated);
        foreach (var it in field)
            if (!glow.Holds(it)) Probe("UNHELD " + it.ShortName() + ": " + (glow.Unheld.ContainsKey(it) ? glow.Unheld[it] : "(missing reason)"));
        Check(held == 6 && glow.Keep && !glow.Animated, "glow.trio: 6 of 6 held, Keep, not animated");
        if (held == 6)
        {
            var shuffled = new List<Intention>(field); shuffled.Reverse();
            using (var a = PicturePainter.Render(glow, 500, 0))
            using (var b = PicturePainter.Render(PictureSpec.Read(shuffled), 500, 0))
                Check(Same(a, b), "shuffled glow.trio declarations render identical pixels");
        }
        else Check(false, "shuffled glow.trio declarations render identical pixels");

        string tile = "a rounded tile of coral, from 24,65 to 36,77, with radius 3";
        string halo = ", with a halo of teal extending 7 hundredths at 60 percent strength";
        Check(One(tile + halo, "ok") != null, "canonical halo modifier is recognized");
        string[] rejected = {
            tile + ", with a halo of teal extending 0 hundredths at 60 percent strength",
            tile + ", with a halo of teal extending 101 hundredths at 60 percent strength",
            tile + ", with a halo of teal extending 7 hundredths at 101 percent strength",
            tile + ", with a halo of teal extending -1 hundredths at 60 percent strength",
            tile + ", with a halo of neon extending 7 hundredths at 60 percent strength",
            tile + ", with a halo of teal extending 7 at 60 percent strength",
            tile + ", with a halo of teal extending 7 hundredths",
            tile + halo + halo,
            tile + halo + ", pulsing",
            tile + ", with a halo of #4fd1c5 extending 7 hundredths at 60 percent strength",
            "a stroke of teal through 20,20 and 80,20, open, with width 2, with a halo of gold extending 4 hundredths at 50 percent strength",
            "a disc of gold spanning 8, traveling [path] at 10 hundredths per second, with a halo of gold extending 4 hundredths at 50 percent strength"
        };
        foreach (string clause in rejected)
            Check(PictureWords.Read(Mark(clause, "bad", null)) == null, "rejected halo clause: " + clause);

        string zero = tile + ", with a halo of teal extending 7 hundredths at 0 percent strength";
        Check(One(zero, "zero") != null, "zero halo strength is a held modifier");
        if (One(zero, "zero") != null)
        {
            using (var z = PicturePainter.Render(Scene(Mark(zero, "zero", null)), 400))
            using (var bare = PicturePainter.Render(Scene(Mark(tile, "bare", null)), 400))
                Check(Same(z, bare), "zero strength matches the otherwise identical no-halo pixels");
        }
        else Check(false, "zero strength matches the otherwise identical no-halo pixels");

        string core = "a rounded bar of white, from 40,40 to 70,50, with radius 2, at 40 percent strength, washing into gold across";
        string ordered = core + halo;
        string shuffledMods = "a rounded bar of white, from 40,40 to 70,50" + halo + ", washing into gold across, at 40 percent strength, with radius 2";
        bool both = One(ordered, "ord") != null && One(shuffledMods, "shuf") != null;
        Check(both, "halo coexists with radius, core strength and wash in either order");
        if (both)
        {
            using (var a = PicturePainter.Render(Scene(Mark(ordered, "ord", null)), 300))
            using (var b = PicturePainter.Render(Scene(Mark(shuffledMods, "shuf", null)), 300))
            using (var c = PicturePainter.Render(Scene(Mark(core, "core", null)), 300))
            {
                Check(Same(a, b), "modifier order does not change halo pixels");
                Check(!Same(a, c), "halo pixels differ from the halo-free core");
            }
        }
        else Miss("modifier order does not change halo pixels", "halo pixels differ from the halo-free core");
        var broken = Scene(Mark(PictureSpec.Canvas, "keeping", null), Mark(tile + halo + halo, "dup", null));
        Check(!broken.Keep && broken.Shapes.Count == 0, "duplicate halo withholds keeping and does not quietly keep the core");
    }

    static void CanonicalDisc()
    {
        var spec = Scene(Mark(Disc + Halo, "fixture", null));
        Check(spec.Shapes.Count == 1, "canonical fixture holds");
        if (spec.Shapes.Count != 1)
        {
            Miss("canonical probes within 3 of A=127,71,31,7,0",
                "canonical exterior ray strictly decreases",
                "halo samples with A>=25 stay within 3 of teal",
                "opaque white core hides its own underlay",
                "exterior ray has at least 25 distinct nonzero alpha levels",
                "exterior ray does not increase alpha outward beyond a 1-unit tolerance",
                "falloff matches quadratic, not a linear wash");
            return;
        }
        using (var bmp = PicturePainter.Render(spec, 500, 0))
        {
            bmp.Save(Path.Combine(output, "canonical-disc.png"), ImageFormat.Png);
            int[] xs = { 310, 320, 330, 340, 351 };
            int[] expectA = { 127, 71, 31, 7, 0 };
            int prev = 256; bool decrease = true, alphas = true, teal = true;
            for (int i = 0; i < xs.Length; i++)
            {
                double cx, cy; COf(500, xs[i], 250, out cx, out cy);
                double d = Math.Max(0, Dist(cx, cy, 50, 50) - 10);
                int mathA = EA(HaloOf(d, 10, 80));
                Color got = Pixel(bmp, xs[i], 250);
                Probe("canonical (" + xs[i] + ",250) d=" + d.ToString("0.###", CultureInfo.InvariantCulture) + " mathA=" + mathA + " got=" + Argb(got));
                if (mathA != expectA[i]) Probe("CONTRACT MATH DRIFT published " + expectA[i] + " computed " + mathA);
                if (Math.Abs(got.A - expectA[i]) > 3) alphas = false;
                if (i < 4 && got.A >= prev) decrease = false;
                prev = got.A;
                if (expectA[i] >= 25 && (Math.Abs(got.R - 79) > 3 || Math.Abs(got.G - 209) > 3 || Math.Abs(got.B - 197) > 3)) teal = false;
            }
            Check(alphas, "canonical probes within 3 of A=127,71,31,7,0");
            Check(decrease, "canonical exterior ray strictly decreases");
            Check(teal, "halo samples with A>=25 stay within 3 of teal");
            Color center = Pixel(bmp, 250, 250);
            Probe("canonical center " + Argb(center));
            Check(center.A == 255 && center.R >= 252 && center.G >= 252 && center.B >= 252, "opaque white core hides its own underlay");
            var seen = new Dictionary<int, bool>(); int last = 256; bool mono = true;
            for (int x = 300; x < 400; x++)
            {
                int a = Pixel(bmp, x, 250).A;
                if (a > 0) seen[a] = true;
                if (a > last + 1) mono = false;
                last = a;
            }
            Probe("canonical ray distinct nonzero alphas=" + seen.Count);
            Check(seen.Count >= 25, "exterior ray has at least 25 distinct nonzero alpha levels");
            Check(mono, "exterior ray does not increase alpha outward beyond a 1-unit tolerance");
            double cx2, cy2; COf(500, 325, 250, out cx2, out cy2);
            double d2 = Math.Max(0, Dist(cx2, cy2, 50, 50) - 10);
            int quad = EA(HaloOf(d2, 10, 80));
            int linear = EA(0.8 * Math.Max(0, 1 - d2 / 10));
            int got2 = Pixel(bmp, 325, 250).A;
            Probe("quadratic-vs-linear quad=" + quad + " linear=" + linear + " got=" + got2);
            Check(Math.Abs(got2 - quad) <= 3 && Math.Abs(quad - linear) > 6, "falloff matches quadratic, not a linear wash");
        }
    }

    static void ExtentStrengthScale()
    {
        var wide = Scene(Mark(Disc + Halo, "wide", null));
        var tight = Scene(Mark(Disc + ", with a halo of teal extending 5 hundredths at 80 percent strength", "tight", null));
        var half = Scene(Mark(Disc + ", with a halo of teal extending 10 hundredths at 40 percent strength", "half", null));
        if (wide.Shapes.Count != 1 || tight.Shapes.Count != 1 || half.Shapes.Count != 1)
        {
            Miss("E=5 is zero at (330,250) where E=10 remains visible",
                "S=40 halves S=80 halo alpha within 2 away from the core",
                "core pixels stay unchanged when extent or strength changes",
                "normalized probes at 256 follow the same canvas equation",
                "normalized probes at 1000 follow the same canvas equation");
            return;
        }
        using (var w = PicturePainter.Render(wide, 500))
        using (var t = PicturePainter.Render(tight, 500))
        using (var h = PicturePainter.Render(half, 500))
        using (var bare = PicturePainter.Render(Scene(Mark(Disc, "bare", null)), 500))
        {
            int tA = Pixel(t, 330, 250).A, wA = Pixel(w, 330, 250).A;
            Probe("extent at (330,250): E5=" + tA + " E10=" + wA);
            Check(tA == 0 && wA > 10 && Pixel(w, 310, 250).A > 20, "E=5 is zero at (330,250) where E=10 remains visible");
            bool halved = true, coreSame = true, saw = false;
            for (int x = 310; x <= 345; x += 5)
            {
                int a80 = Pixel(w, x, 250).A, a40 = Pixel(h, x, 250).A;
                if (a80 > 8) saw = true;
                if (Math.Abs(a40 - a80 / 2.0) > 2) halved = false;
                Probe("strength (" + x + ",250) S80=" + a80 + " S40=" + a40);
            }
            for (int x = 230; x <= 270; x += 10)
            {
                Color c0 = Pixel(bare, x, 250);
                if (c0.A != 255 || Pixel(w, x, 250).ToArgb() != c0.ToArgb() || Pixel(h, x, 250).ToArgb() != c0.ToArgb() || Pixel(t, x, 250).ToArgb() != c0.ToArgb())
                    coreSame = false;
            }
            Check(saw && halved, "S=40 halves S=80 halo alpha within 2 away from the core");
            Check(coreSame, "core pixels stay unchanged when extent or strength changes");
        }
        foreach (int side in new[] { 256, 1000 })
        {
            using (var scaled = PicturePainter.Render(wide, side))
            {
                bool ok = true; int saw = 0;
                foreach (double canvasX in new[] { 62.0, 64.0, 66.0, 68.0 })
                {
                    int px = (int)Math.Floor(canvasX * side / 100.0 - 0.5);
                    double cx, cy; COf(side, px, side / 2, out cx, out cy);
                    double d = Math.Max(0, Dist(cx, cy, 50, 50) - 10);
                    int expect = EA(HaloOf(d, 10, 80));
                    Color got = Pixel(scaled, px, side / 2);
                    Probe("scale " + side + " px=" + px + " expectA=" + expect + " got=" + Argb(got));
                    if (expect > 8) saw++;
                    if (Math.Abs(got.A - expect) > 3) ok = false;
                    if (expect >= 25 && (Math.Abs(got.R - 79) > 3 || Math.Abs(got.G - 209) > 3 || Math.Abs(got.B - 197) > 3)) ok = false;
                }
                Check(ok && saw >= 2, "normalized probes at " + side + " follow the same canvas equation");
            }
        }
    }

    static void Silhouettes()
    {
        var square = Scene(Mark("a rounded tile of white, from 40,40 to 60,60, with radius 0, with a halo of teal extending 10 hundredths at 100 percent strength", "square", null));
        Check(square.Shapes.Count == 1, "radius-0 tile with halo holds");
        if (square.Shapes.Count == 1)
        {
            using (var bmp = PicturePainter.Render(square, 500))
            {
                bmp.Save(Path.Combine(output, "silhouette-tile.png"), ImageFormat.Png);
                double inX, inY, outX, outY;
                COf(500, 327, 327, out inX, out inY); COf(500, 339, 339, out outX, out outY);
                double dIn = RoundedRectDistance(inX, inY, 40, 40, 60, 60, 0);
                double dOut = RoundedRectDistance(outX, outY, 40, 40, 60, 60, 0);
                double boxD = Math.Max(Math.Abs(inX - 50) - 10, Math.Abs(inY - 50) - 10);
                int aIn = Pixel(bmp, 327, 327).A, aOut = Pixel(bmp, 339, 339).A, expect = EA(HaloOf(dIn, 10, 100));
                int boxA = EA(HaloOf(boxD, 10, 100));
                Probe("tile in d=" + dIn.ToString("0.###", CultureInfo.InvariantCulture) + " expect=" + expect + " boxA=" + boxA + " gotA=" + aIn + " out d=" + dOut.ToString("0.###", CultureInfo.InvariantCulture) + " gotA=" + aOut);
                Check(dIn > 0 && dIn < 10 && expect > 8 && Math.Abs(expect - boxA) > 6 && Math.Abs(aIn - expect) <= 3, "square corner halo follows Euclidean distance, not the bounding box");
                Check(dOut > 10 && aOut == 0, "point beyond the corner support is transparent");
            }
        }
        else Miss("square corner halo follows Euclidean distance, not the bounding box", "point beyond the corner support is transparent");

        var round = Scene(Mark("a rounded tile of white, from 40,40 to 60,60, with radius 6, with a halo of purple extending 8 hundredths at 100 percent strength", "round", null));
        Check(round.Shapes.Count == 1, "rounded tile halo holds");
        if (round.Shapes.Count == 1)
        {
            using (var bmp = PicturePainter.Render(round, 500))
            {
                bmp.Save(Path.Combine(output, "silhouette-round.png"), ImageFormat.Png);
                double cx, cy; COf(500, 204, 204, out cx, out cy);
                double d = RoundedRectDistance(cx, cy, 40, 40, 60, 60, 6);
                double arc = Dist(cx, cy, 46, 46);
                int expect = EA(HaloOf(d, 8, 100)); Color got = Pixel(bmp, 204, 204);
                Probe("rounded corner d=" + d.ToString("0.###", CultureInfo.InvariantCulture) + " arc=" + arc.ToString("0.###", CultureInfo.InvariantCulture) + " expectA=" + expect + " got=" + Argb(got));
                Check(d > 0.5 && d < 8 && arc > 6 && expect > 8 && Math.Abs(got.A - expect) <= 3 && Math.Abs(got.R - 167) <= 3, "declared rounded corner uses arc distance");
            }
        }
        else Check(false, "declared rounded corner uses arc distance");

        var wedge = Scene(Mark("a wedge of white, at 40,40 and 60,50 and 40,60, with a halo of gold extending 5 hundredths at 100 percent strength", "wedge", null));
        Check(wedge.Shapes.Count == 1, "wedge halo holds");
        if (wedge.Shapes.Count == 1)
        {
            using (var bmp = PicturePainter.Render(wedge, 500))
            {
                bmp.Save(Path.Combine(output, "silhouette-wedge.png"), ImageFormat.Png);
                double cx, cy, ex, ey;
                COf(500, 294, 204, out cx, out cy); COf(500, 249, 214, out ex, out ey);
                double d = WedgeDistance(cx, cy, 40, 40, 60, 50, 40, 60);
                double de = WedgeDistance(ex, ey, 40, 40, 60, 50, 40, 60);
                int a = Pixel(bmp, 294, 204).A, ae = Pixel(bmp, 249, 214).A, expect = EA(HaloOf(de, 5, 100));
                Probe("wedge box d=" + d.ToString("0.###", CultureInfo.InvariantCulture) + " A=" + a + " slope d=" + de.ToString("0.###", CultureInfo.InvariantCulture) + " expect=" + expect + " A=" + ae);
                Check(d > 5 && a == 0, "wedge halo is the triangle, not its bounding rectangle");
                Check(de > 0.4 && de < 5 && expect > 8 && Math.Abs(ae - expect) <= 3, "wedge sloping edge carries halo by Euclidean distance");
            }
        }
        else Miss("wedge halo is the triangle, not its bounding rectangle", "wedge sloping edge carries halo by Euclidean distance");

        var bar = Scene(Mark("a rounded bar of white, from 40,46 to 60,54, with radius 4, with a halo of purple extending 6 hundredths at 100 percent strength", "bar", null));
        Check(bar.Shapes.Count == 1, "bar halo holds");
        if (bar.Shapes.Count == 1)
        {
            using (var bmp = PicturePainter.Render(bar, 500))
            {
                bmp.Save(Path.Combine(output, "silhouette-bar.png"), ImageFormat.Png);
                double endX, endY, cornerX, cornerY;
                COf(500, 184, 250, out endX, out endY); COf(500, 184, 234, out cornerX, out cornerY);
                double dEnd = RoundedRectDistance(endX, endY, 40, 46, 60, 54, 4);
                double dCorner = RoundedRectDistance(cornerX, cornerY, 40, 46, 60, 54, 4);
                int aEnd = Pixel(bmp, 184, 250).A, aCorner = Pixel(bmp, 184, 234).A;
                Probe("bar end d=" + dEnd.ToString("0.###", CultureInfo.InvariantCulture) + " A=" + aEnd + " corner d=" + dCorner.ToString("0.###", CultureInfo.InvariantCulture) + " A=" + aCorner);
                Check(dEnd > 0 && dEnd < 6 && aEnd > 8 && Math.Abs(aEnd - EA(HaloOf(dEnd, 6, 100))) <= 3, "bar halo follows the rounded end");
                Check(dCorner > dEnd + 0.5 && Math.Abs(aCorner - EA(HaloOf(dCorner, 6, 100))) <= 3, "bar corner is the round-rect distance, not a box");
            }
        }
        else Miss("bar halo follows the rounded end", "bar corner is the round-rect distance, not a box");
    }

    static void LayersAndBounds()
    {
        string lower = "a disc of white at 40,50, spanning 10, with a halo of teal extending 8 hundredths at 80 percent strength";
        string upper = "a disc of white at 52,50, spanning 10, with a halo of coral extending 8 hundredths at 80 percent strength";
        Check(Scene(Mark(lower, "lower", null), Mark(upper, "upper", null)).Shapes.Count == 0, "overlapping halo bounds without an above relation are unheld");
        var lowerIt = Mark(lower, "lower", null);
        var upperIt = Mark(upper, "upper", "lower");
        var held = Scene(lowerIt, upperIt);
        var also = Scene(upperIt, lowerIt);
        Check(held.Shapes.Count == 2 && also.Shapes.Count == 2, "halo overlap holds once an above relation is declared");
        if (held.Shapes.Count == 2 && also.Shapes.Count == 2)
        {
            using (var a = PicturePainter.Render(held, 400))
            using (var b = PicturePainter.Render(also, 400))
                Check(Same(a, b), "reversing declarations with the same above relation keeps pixels");
        }
        else Check(false, "reversing declarations with the same above relation keeps pixels");

        string back = "a rounded tile of white, from 30,30 to 70,70, with radius 0";
        string front = "a disc of coral at 50,50, spanning 16, with a halo of teal extending 8 hundredths at 100 percent strength";
        var stack = Scene(Mark(back, "back", null), Mark(front, "front", "back"));
        Check(stack.Shapes.Count == 2, "opaque core over a halo-bearing shape holds");
        if (stack.Shapes.Count == 2)
        {
            using (var bmp = PicturePainter.Render(stack, 500))
            {
                bmp.Save(Path.Combine(output, "layers.png"), ImageFormat.Png);
                Color hidden = Pixel(bmp, 250, 250);
                Probe("front core " + Argb(hidden));
                Check(hidden.R >= 230 && hidden.G < 160 && hidden.B < 160 && hidden.A == 255, "front opaque core hides the lower shape and its own underlay");
                double cx, cy; COf(500, 299, 250, out cx, out cy);
                double d = DiscDistance(cx, cy, 50, 50, 16), h = HaloOf(d, 8, 100);
                Color expect = Over(Color.FromArgb(255, 255, 255, 255), InkA("teal", h));
                Color got = Pixel(bmp, 299, 250);
                Probe("upper halo d=" + d.ToString("0.###", CultureInfo.InvariantCulture) + " expect=" + Argb(expect) + " got=" + Argb(got));
                Check(d > 0.4 && d < 8 && EA(h) > 8 && Near(got, expect, 3), "upper halo tints a lower opaque shape outside the upper core");
            }
        }
        else Miss("front opaque core hides the lower shape and its own underlay", "upper halo tints a lower opaque shape outside the upper core");

        Check(Scene(Mark(front, "front", "gone")).Shapes.Count == 0, "halo shape with a missing anchor is unheld");
        Check(Scene(Mark(lower, "a", "b"), Mark(upper, "b", "a")).Shapes.Count == 0, "cyclic halo layers are unheld");
        Check(PictureWords.Read(Mark("a disc of white at 10,50, spanning 10, with a halo of teal extending 6 hundredths at 40 percent strength", "over", null)) == null, "E=6 on a disc at the edge is unheld rather than cropped");
        Check(One("a disc of white at 10,50, spanning 10, with a halo of teal extending 5 hundredths at 40 percent strength", "fit") != null, "E=5 on the same disc fits the canvas");
        string z1 = "a disc of white at 40,50, spanning 10, with a halo of teal extending 8 hundredths at 0 percent strength";
        Check(One(z1, "z") != null && Scene(Mark(z1, "z", null), Mark("a disc of coral at 52,50, spanning 10", "c", null)).Shapes.Count == 0, "zero-strength halo bounds still require an above relation");
        var keep = Mark(PictureSpec.Canvas, "keeping", null);
        var kept = Scene(keep, Mark(front, "front", "missing"));
        Check(!kept.Keep && !kept.Holds(keep), "missing halo dependency withholds keeping");
    }

    static void CoreFidelity()
    {
        string core = "a rounded tile of purple, from 30,30 to 70,70, with radius 8, at 100 percent strength, washing into teal across";
        string with = core + ", with a halo of gold extending 6 hundredths at 70 percent strength";
        var bare = Scene(Mark(core, "core", null));
        var halo = Scene(Mark(with, "core", null));
        Check(bare.Shapes.Count == 1 && halo.Shapes.Count == 1, "washed core with halo holds");
        if (bare.Shapes.Count != 1 || halo.Shapes.Count != 1)
        {
            Miss("opaque washed core is byte-identical to its halo-free version",
                "Render matches Draw onto a cleared bitmap",
                "Draw restores Graphics smoothing",
                "Draw restores the Graphics transform",
                "translated Draw origin matches the unshifted picture",
                "static glow is identical at time 0 and time 2");
        }
        else
        {
            using (var a = PicturePainter.Render(bare, 400))
            using (var b = PicturePainter.Render(halo, 400))
            {
                bool same = true; int compared = 0;
                for (int y = 140; y < 260; y += 8)
                    for (int x = 140; x < 260; x += 8)
                    {
                        Color ca = Pixel(a, x, y);
                        if (ca.A != 255) continue;
                        compared++;
                        if (Pixel(b, x, y).ToArgb() != ca.ToArgb()) same = false;
                    }
                Probe("opaque core samples compared=" + compared);
                Check(compared > 20 && same, "opaque washed core is byte-identical to its halo-free version");
            }
            using (var rendered = PicturePainter.Render(halo, 240, 0))
            using (var drawn = new Bitmap(240, 240, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(drawn))
            {
                g.Clear(Color.Transparent);
                var smooth = g.SmoothingMode;
                var before = (float[])g.Transform.Elements.Clone();
                PicturePainter.Draw(g, halo.Shapes, 0, 0, 2.4f, 0);
                Check(Same(rendered, drawn), "Render matches Draw onto a cleared bitmap");
                Check(g.SmoothingMode == smooth, "Draw restores Graphics smoothing");
                var after = g.Transform.Elements;
                bool matrix = before.Length == after.Length;
                for (int i = 0; matrix && i < before.Length; i++) if (before[i] != after[i]) matrix = false;
                Check(matrix, "Draw restores the Graphics transform");
                using (var shifted = new Bitmap(300, 300, PixelFormat.Format32bppArgb))
                using (var gs = Graphics.FromImage(shifted))
                {
                    gs.Clear(Color.Transparent);
                    PicturePainter.Draw(gs, halo.Shapes, 30, 20, 2.4f, 0);
                    bool origin = true;
                    for (int y = 40; y < 200; y += 20)
                        for (int x = 40; x < 200; x += 20)
                            if (Pixel(shifted, x + 30, y + 20).ToArgb() != Pixel(drawn, x, y).ToArgb()) origin = false;
                    Check(origin, "translated Draw origin matches the unshifted picture");
                }
            }
            using (var t0 = PicturePainter.Render(halo, 200, 0))
            using (var t2 = PicturePainter.Render(halo, 200, 2))
                Check(Same(t0, t2), "static glow is identical at time 0 and time 2");
        }

        string soft = "a disc of white at 50,50, spanning 20, at 40 percent strength, with a halo of teal extending 8 hundredths at 80 percent strength";
        var softSpec = Scene(Mark(soft, "soft", null));
        Check(softSpec.Shapes.Count == 1, "translucent core with halo holds");
        if (softSpec.Shapes.Count != 1)
        {
            Miss("translucent core reveals halo underlay by source-over", "transparent halo composes over white and midnight without a dark fringe");
            return;
        }
        using (var bmp = PicturePainter.Render(softSpec, 500))
        {
            bmp.Save(Path.Combine(output, "translucent-core.png"), ImageFormat.Png);
            Color got = Pixel(bmp, 250, 250);
            Color expect = Over(InkA("teal", 0.80), Color.FromArgb(102, 255, 255, 255));
            Probe("translucent center expect=" + Argb(expect) + " got=" + Argb(got));
            Check(Near(got, expect, 3), "translucent core reveals halo underlay by source-over");
            bool fringe = true;
            foreach (Color paper in new[] { Color.White, Color.FromArgb(255, 26, 26, 34) })
            {
                using (var composed = new Bitmap(500, 500, PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(composed))
                {
                    g.Clear(paper);
                    g.CompositingMode = CompositingMode.SourceOver;
                    g.DrawImage(bmp, 0, 0);
                    Color straight = Pixel(bmp, 330, 250);
                    Color painted = Pixel(composed, 330, 250);
                    Color over = Over(paper, Color.FromArgb(straight.A, straight.R, straight.G, straight.B));
                    Probe("compose over " + paper.R + " straightA=" + straight.A + " expect=" + Argb(over) + " got=" + Argb(painted));
                    if (straight.A < 8 || !Near(painted, over, 3)) fringe = false;
                }
            }
            Check(fringe, "transparent halo composes over white and midnight without a dark fringe");
        }
    }

    static void FieldSilhouettes()
    {
        var field = FieldParser.Parse("fields/glow.trio");
        var glow = PictureSpec.Read(field);
        int held = 0;
        foreach (var it in field) if (glow.Holds(it)) held++;
        if (held != 6)
        {
            Miss("real glow.trio isolates four silhouettes over midnight", "real glow.trio is static between time 0 and 2");
            return;
        }
        using (var fieldBmp = PicturePainter.Render(glow, 500, 0))
        {
            fieldBmp.Save(Path.Combine(output, "glow-field-500.png"), ImageFormat.Png);
            string[] names = { "beacon", "signal", "badge", "pointer" };
            string[] clauses = {
                "a disc of white at 26,32, spanning 12, with a halo of teal extending 9 hundredths at 70 percent strength",
                "a rounded bar of white, from 54,28 to 78,34, with radius 3, with a halo of purple extending 7 hundredths at 60 percent strength",
                "a rounded tile of coral, from 24,65 to 36,77, with radius 3, with a halo of coral extending 7 hundredths at 60 percent strength",
                "a wedge of gold, at 58,59 and 76,71 and 58,79, with a halo of gold extending 6 hundredths at 60 percent strength"
            };
            bool isolated = true;
            Color midnight = Color.FromArgb(255, 26, 26, 34);
            for (int i = 0; i < clauses.Length; i++)
            {
                using (var alone = PicturePainter.Render(Scene(Mark(clauses[i], names[i], null)), 500))
                {
                    alone.Save(Path.Combine(output, "isolate-" + names[i] + ".png"), ImageFormat.Png);
                    int hits = 0, mismatches = 0;
                    for (int y = 2; y < 498; y += 3)
                        for (int x = 2; x < 498; x += 3)
                        {
                            Color a = Pixel(alone, x, y);
                            if (a.A < 12) continue;
                            hits++;
                            if (!Near(Pixel(fieldBmp, x, y), Over(midnight, a), 4)) mismatches++;
                        }
                    Probe("isolate " + names[i] + " hits=" + hits + " mismatches=" + mismatches);
                    if (hits < 20 || mismatches > Math.Max(2, hits / 20)) isolated = false;
                }
            }
            Check(isolated, "real glow.trio isolates four silhouettes over midnight");
        }
        using (var small = PicturePainter.Render(glow, 256, 0))
        {
            small.Save(Path.Combine(output, "glow-field-256.png"), ImageFormat.Png);
            using (var t2 = PicturePainter.Render(glow, 256, 2))
                Check(Same(small, t2), "real glow.trio is static between time 0 and 2");
        }
    }

    static void ClipSentinel()
    {
        var spec = Scene(Mark(Disc + Halo, "clip", null));
        Check(spec.Shapes.Count == 1, "clip fixture holds");
        if (spec.Shapes.Count != 1) { Check(false, "bitmap clip leaves pixels outside the clip unchanged"); return; }
        int side = 200;
        var clip = new Rectangle(110, 90, 20, 20);
        Color sentinel = Color.FromArgb(255, 17, 34, 51);
        using (var bmp = new Bitmap(side, side, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(sentinel);
            g.SetClip(clip);
            PicturePainter.Draw(g, spec.Shapes, 0, 0, side / 100f, 0);
            Color inside = Pixel(bmp, 124, 100);
            int dirty = 0;
            var rect = new Rectangle(0, 0, side, side);
            var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                var bytes = new byte[stride * side];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                for (int y = 0; y < side; y++)
                    for (int x = 0; x < side; x++)
                    {
                        if (clip.Contains(x, y)) continue;
                        int i = y * stride + x * 4;
                        if (bytes[i] != sentinel.B || bytes[i + 1] != sentinel.G || bytes[i + 2] != sentinel.R || bytes[i + 3] != sentinel.A) dirty++;
                    }
            }
            finally { bmp.UnlockBits(data); }
            Probe("clip inside=" + Argb(inside) + " outsideDirty=" + dirty);
            Check(inside.ToArgb() != sentinel.ToArgb() && dirty == 0, "bitmap clip leaves pixels outside the clip unchanged");
        }
    }
    static void Main(string[] args)
    {
        output = args.Length > 0 ? args[0] : "artifacts/pictures/glow-contract";
        Directory.CreateDirectory(output);
        try
        {
            Recognition();
            CanonicalDisc();
            ExtentStrengthScale();
            Silhouettes();
            LayersAndBounds();
            CoreFidelity();
            FieldSilhouettes();
            ClipSentinel();
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL uncaught: " + ex.GetType().Name + ": " + ex.Message);
            failed++;
        }
        File.WriteAllText(Path.Combine(output, "probes.txt"), probes.ToString());
        Console.WriteLine(passed + " passed, " + failed + " failed");
        Environment.ExitCode = failed == 0 ? 0 : 1;
    }
}

