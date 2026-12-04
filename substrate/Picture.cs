// The picture vocabulary and painter, shared by preview and keeping.
// No UI styling grammar: only complete, supported picture clauses enter here.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Trio
{
    static class PictureWords
    {
        const string N = @"(?:\d+(?:\.\d+)?)";
        const string P = @"(" + N + @")\s*,\s*(" + N + @")";
        static Match Match(string text, string pattern)
        { return Regex.Match(text, "^" + pattern + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
        static float Number(string text)
        { float value; return float.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) ? value : float.PositiveInfinity; }
        static bool Ink(string name)
        { return Regex.IsMatch(name, @"^(midnight|purple|gold|teal|coral|pink|blue|white|black|gray|grey|green|yellow|red)$", RegexOptions.IgnoreCase); }

        public static bool Candidate(string text)
        { return Regex.IsMatch(text, @"\b(?:rounded tile|rounded bar|disc|wedge|stroke) of\b|\bkept as a picture\b|\bholding a drawing\b", RegexOptions.IgnoreCase); }

        // The picture name comes from the result sentence alone: up to a dash,
        // one bracket pair stripped. No fallback to the place; a nameless shape
        // in an extended picture is withheld rather than colliding on its place.
        public static string ResultName(Intention intention)
        {
            string r = intention.Result;
            int dash = r.IndexOf('—');
            if (dash < 0) dash = r.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0) r = r.Substring(0, dash);
            r = r.Trim();
            if (r.Length > 1 && r[0] == '[' && r[r.Length-1] == ']') r = r.Substring(1, r.Length-2).Trim();
            return r;
        }

        public static ShapeSpec Read(Intention intention)
        {
            string clause = intention.That.Trim();
            // Separate the geometry from an unordered set of whole modifiers.
            string[] parts = Regex.Split(clause, @",\s*(?=with radius\b|at (?:half|\d+(?:\.\d+)? percent) strength\b|washing into\b|with a halo of\b)", RegexOptions.IgnoreCase);
            Match m = Match(parts[0], @"a rounded (tile|bar) of (\w+),\s*from\s+" + P + @"\s+to\s+" + P);
            var sh = new ShapeSpec { Intention = intention, Name = ResultName(intention) };
            string ink;
            if (m.Success)
            {
                sh.Kind = m.Groups[1].Value.Equals("tile", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                ink = m.Groups[2].Value;
                sh.X1 = Number(m.Groups[3].Value); sh.Y1 = Number(m.Groups[4].Value);
                sh.X2 = Number(m.Groups[5].Value); sh.Y2 = Number(m.Groups[6].Value);
                if (sh.X2 <= sh.X1 || sh.Y2 <= sh.Y1 || sh.X2 > 100 || sh.Y2 > 100) return null;
            }
            else
            {
                m = Match(parts[0], @"a disc of (\w+) at\s+" + P + @",\s*spanning\s+(" + N + ")");
                if (m.Success)
                {
                    sh.Kind = 2; ink = m.Groups[1].Value;
                    sh.X1 = Number(m.Groups[2].Value); sh.Y1 = Number(m.Groups[3].Value); sh.X2 = Number(m.Groups[4].Value);
                    float r = sh.X2 / 2;
                    if (r <= 0 || sh.X1 - r < 0 || sh.Y1 - r < 0 || sh.X1 + r > 100 || sh.Y1 + r > 100) return null;
                }
                else
                {
                    m = Match(parts[0], @"a wedge of (\w+),\s*at\s+" + P + @"\s+and\s+" + P + @"\s+and\s+" + P);
                    if (m.Success)
                    {
                        sh.Kind = 3; ink = m.Groups[1].Value;
                        sh.X1 = Number(m.Groups[2].Value); sh.Y1 = Number(m.Groups[3].Value);
                        sh.X2 = Number(m.Groups[4].Value); sh.Y2 = Number(m.Groups[5].Value);
                        sh.X3 = Number(m.Groups[6].Value); sh.Y3 = Number(m.Groups[7].Value);
                        if (sh.X1 > 100 || sh.Y1 > 100 || sh.X2 > 100 || sh.Y2 > 100 || sh.X3 > 100 || sh.Y3 > 100) return null;
                        if ((sh.X2-sh.X1)*(sh.Y3-sh.Y1) == (sh.X3-sh.X1)*(sh.Y2-sh.Y1)) return null;
                    }
                    else
                    {
                        m = Match(parts[0], @"a stroke of (\w+) through (.+),\s*(open|closed),\s*with width (" + N + ")");
                        if (m.Success)
                        {
                            sh.Kind = 4; ink = m.Groups[1].Value;
                            sh.Closed = m.Groups[3].Value.Equals("closed", StringComparison.OrdinalIgnoreCase);
                            sh.Width = Number(m.Groups[4].Value);
                            if (sh.Width <= 0 || sh.Width > 100) return null;
                            string[] points = Regex.Split(m.Groups[2].Value, @"\s+and\s+", RegexOptions.IgnoreCase);
                            if (points.Length < (sh.Closed ? 3 : 2)) return null;
                            sh.Points = new PointF[points.Length];
                            for (int i = 0; i < points.Length; i++)
                            {
                                Match point = Match(points[i], P);
                                if (!point.Success) return null;
                                sh.Points[i] = new PointF(Number(point.Groups[1].Value), Number(point.Groups[2].Value));
                                if (sh.Points[i].X > 100 || sh.Points[i].Y > 100 || (i > 0 && sh.Points[i] == sh.Points[i-1])) return null;
                            }
                            if (sh.Closed && sh.Points[0] == sh.Points[points.Length-1]) return null;
                            RectangleF bounds = PicturePainter.Bounds(sh);
                            if (bounds.Left < 0 || bounds.Top < 0 || bounds.Right > 100 || bounds.Bottom > 100) return null;
                        }
                        else
                        {
                            m = Match(parts[0], @"a disc of (\w+) spanning (" + N + @"),\s*traveling \[([^\[\]]+)\] at (" + N + @") hundredths per second");
                            if (!m.Success) return null;
                            sh.Kind = 2; ink = m.Groups[1].Value; sh.X2 = Number(m.Groups[2].Value);
                            sh.Travel = m.Groups[3].Value; sh.Speed = Number(m.Groups[4].Value);
                            if (sh.X2 <= 0 || sh.X2 > 100 || sh.Speed <= 0 || float.IsInfinity(sh.Speed)) return null;
                        }
                    }
                }
            }
            if (!Ink(ink)) return null;
            sh.Color = Inks.Of(ink);
            bool radius = false, strength = false, wash = false, halo = false;
            for (int i = 1; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                m = Match(part, @"with radius (" + N + ")");
                if (m.Success && !radius && sh.Kind < 2)
                {
                    sh.Radius = Number(m.Groups[1].Value); radius = true;
                    if (sh.Radius > Math.Min(sh.X2-sh.X1, sh.Y2-sh.Y1)/2) return null;
                }
                else if ((m = Match(part, @"at (half|" + N + @" percent) strength")).Success && !strength)
                {
                    sh.Strength = m.Groups[1].Value.Equals("half", StringComparison.OrdinalIgnoreCase) ? .5f : Number(m.Groups[1].Value.Split(' ')[0])/100;
                    if (sh.Strength > 1) return null;
                    strength = true;
                }
                else if ((m = Match(part, @"washing into (\w+) (across|down)")).Success && !wash)
                {
                    if (!Ink(m.Groups[1].Value)) return null;
                    sh.Wash = Inks.Of(m.Groups[1].Value); sh.WashDown = m.Groups[2].Value.Equals("down", StringComparison.OrdinalIgnoreCase); wash = true;
                }
                else if ((m = Match(part, @"with a halo of (\w+) extending (" + N + @") hundredths at (" + N + @") percent strength")).Success && !halo)
                {
                    // Static filled shapes only: no strokes, no travelers, no defaults.
                    if (sh.Kind > 3 || sh.Travel != null || !Ink(m.Groups[1].Value)) return null;
                    sh.Halo = Inks.Of(m.Groups[1].Value);
                    sh.HaloExtent = Number(m.Groups[2].Value);
                    sh.HaloStrength = Number(m.Groups[3].Value);
                    if (sh.HaloExtent <= 0 || sh.HaloExtent > 100 || sh.HaloStrength > 100) return null;
                    halo = true;
                }
                else return null;
            }
            if (!sh.Halo.IsEmpty)
            {
                // Effect bounds must fit the canvas even at zero strength; reject, never crop.
                RectangleF effect = PicturePainter.EffectBounds(sh);
                if (effect.Left < 0 || effect.Top < 0 || effect.Right > 100 || effect.Bottom > 100) return null;
            }
            sh.Modified = parts.Length > 1 || sh.Kind == 4 || sh.Travel != null;
            m = Match(intention.There.Trim(), @"the canvas,\s*above \[([^\[\]]+)\]");
            if (m.Success) sh.Above = m.Groups[1].Value;
            else if (Regex.IsMatch(intention.There, @"\babove\b", RegexOptions.IgnoreCase)) return null;
            return sh;
        }
    }

    sealed class PictureSpec
    {
        public const string Canvas = "a square, one hundred to a side, kept as a picture when it settles";
        public const string DrawingCanvas = "a square, one hundred to a side, holding a drawing as time runs";
        public readonly List<ShapeSpec> Shapes = new List<ShapeSpec>();
        readonly HashSet<Intention> held = new HashSet<Intention>();
        public readonly Dictionary<Intention, string> Unheld = new Dictionary<Intention, string>();
        public bool Keep;
        public bool Animated { get { return Shapes.Exists(delegate(ShapeSpec sh) { return sh.TravelPath != null; }); } }
        public bool Holds(Intention it) { return held.Contains(it); }
        // The first, most specific failure names the intention; later checks
        // may still invalidate but never overwrite an existing reason.
        void Withhold(Intention it, string reason) { if (!Unheld.ContainsKey(it)) Unheld[it] = reason; }
        public void KeepingFailed(string reason)
        {
            Keep = false;
            var failed = new List<Intention>();
            foreach (var it in held) if (SpeciesBase.Match(it, Canvas)) failed.Add(it);
            foreach (var it in failed) { held.Remove(it); Unheld[it] = reason; }
        }

        public static PictureSpec Read(List<Intention> field)
        {
            if (!field.Exists(delegate(Intention it) { return !SpeciesBase.Outside(it) && PictureWords.Candidate(it.That); })) return null;
            var spec = new PictureSpec();
            var canvases = new List<Intention>();
            var drawings = new List<Intention>();
            bool explicitOrder = false;
            foreach (var it in field)
            {
                if (SpeciesBase.Outside(it)) continue;
                if (SpeciesBase.Match(it, Canvas) || SpeciesBase.Match(it, DrawingCanvas))
                {
                    // The canvas speaks from the canvas; a misplaced speaker is unheld.
                    if (!it.There.Trim().Equals("the canvas", StringComparison.OrdinalIgnoreCase))
                    { spec.Unheld[it] = "unsupported picture place; use the canvas"; continue; }
                    if (SpeciesBase.Match(it, Canvas)) { canvases.Add(it); continue; }
                    drawings.Add(it); explicitOrder = true; continue;
                }
                var sh = PictureWords.Read(it);
                if (sh == null) spec.Unheld[it] = "unsupported picture clause or geometry";
                else { spec.Shapes.Add(sh); explicitOrder |= sh.Modified || sh.Above != null; }
            }
            spec.BindTravel();
            if (explicitOrder) spec.Order();
            foreach (var sh in spec.Shapes) spec.held.Add(sh.Intention);
            spec.Keep = canvases.Count > 0 && spec.Unheld.Count == 0 && !spec.Animated;
            foreach (var it in canvases)
                if (spec.Keep) spec.held.Add(it);
                else spec.Unheld[it] = spec.Animated ? "a kept picture cannot hold motion" : "picture incomplete; keeping withheld";
            foreach (var it in drawings)
                if (spec.Unheld.Count == 0) spec.held.Add(it);
                else spec.Unheld[it] = "picture not fully held; drawing withheld";
            return spec;
        }

        void BindTravel()
        {
            foreach (var sh in Shapes)
            {
                if (sh.Travel == null) continue;
                var targets = Shapes.FindAll(delegate(ShapeSpec candidate) { return string.Equals(candidate.Name, sh.Travel, StringComparison.OrdinalIgnoreCase); });
                if (targets.Count != 1 || targets[0].Kind != 4)
                { Withhold(sh.Intention, "travel needs one named held stroke"); continue; }
                sh.TravelPath = targets[0];
                RectangleF bounds = PicturePainter.Bounds(sh);
                if (bounds.Left < 0 || bounds.Top < 0 || bounds.Right > 100 || bounds.Bottom > 100)
                    Withhold(sh.Intention, "traveling disc leaves the canvas");
            }
        }

        void Order()
        {
            int n = Shapes.Count;
            var above = new bool[n,n];
            var invalid = new bool[n];
            for (int i = 0; i < n; i++)
            {
                invalid[i] |= Unheld.ContainsKey(Shapes[i].Intention);
                if (Shapes[i].Name.Length == 0)
                { invalid[i] = true; Withhold(Shapes[i].Intention, "picture needs a name"); }
                if (Shapes[i].Above == null && !Shapes[i].Intention.There.Trim().Equals("the canvas", StringComparison.OrdinalIgnoreCase))
                { invalid[i] = true; Withhold(Shapes[i].Intention, "unsupported picture place; use the canvas or an above relation"); }
                for (int j = 0; j < i; j++)
                    if (Shapes[i].Name.Length > 0 && string.Equals(Shapes[i].Name, Shapes[j].Name, StringComparison.OrdinalIgnoreCase))
                    {
                        invalid[i] = invalid[j] = true;
                        Withhold(Shapes[i].Intention, "duplicate picture name"); Withhold(Shapes[j].Intention, "duplicate picture name");
                    }
                if (Shapes[i].Above == null) continue;
                int target = Shapes.FindIndex(delegate(ShapeSpec s) { return string.Equals(s.Name, Shapes[i].Above, StringComparison.OrdinalIgnoreCase); });
                if (target < 0) { invalid[i] = true; Withhold(Shapes[i].Intention, "unknown above reference [" + Shapes[i].Above + "]"); }
                else above[i,target] = true;
            }
            for (int k = 0; k < n; k++) for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
                above[i,j] |= above[i,k] && above[k,j];
            for (int i = 0; i < n; i++)
                if (above[i,i]) { invalid[i] = true; Withhold(Shapes[i].Intention, "cyclic above relation"); }
            Propagate(invalid, above);
            // Only shapes that can still paint contend for overlap order; an unheld
            // shape is never painted, so it keeps its own reason and does not unhold
            // its neighbors. The snapshot keeps arbitration declaration-order independent.
            var painted = (bool[])invalid.Clone();
            for (int i = 0; i < n; i++)
                for (int j = 0; j < i; j++)
                    if (!painted[i] && !painted[j] && !above[i,j] && !above[j,i] && PicturePainter.EffectBounds(Shapes[i]).IntersectsWith(PicturePainter.EffectBounds(Shapes[j])))
                    {
                        invalid[i] = invalid[j] = true;
                        Withhold(Shapes[i].Intention, "overlapping bounds need an above relation"); Withhold(Shapes[j].Intention, "overlapping bounds need an above relation");
                    }
            Propagate(invalid, above);
            var sorted = new List<ShapeSpec>();
            var done = (bool[])invalid.Clone();
            while (true)
            {
                int next = -1;
                for (int i = 0; i < n; i++)
                {
                    if (done[i]) continue;
                    bool ready = true;
                    for (int j = 0; j < n; j++) if (above[i,j] && !done[j]) ready = false;
                    if (ready && (next < 0 || string.Compare(Shapes[i].Name, Shapes[next].Name, StringComparison.OrdinalIgnoreCase) < 0)) next = i;
                }
                if (next < 0) break;
                done[next] = true; sorted.Add(Shapes[next]);
            }
            Shapes.Clear(); Shapes.AddRange(sorted);
        }

        // If an anchor cannot be held, its dependents cannot claim their relation.
        void Propagate(bool[] invalid, bool[,] above)
        {
            int n = Shapes.Count;
            for (int pass = 0; pass < n; pass++) for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
                if (!invalid[i] && (above[i,j] || Shapes[i].TravelPath == Shapes[j]) && invalid[j])
                { invalid[i] = true; Withhold(Shapes[i].Intention, "picture reference is unheld"); }
        }
    }

    static class PicturePainter
    {
        public static RectangleF Bounds(ShapeSpec sh)
        {
            if (sh.TravelPath != null)
            {
                RectangleF travel = PointBounds(sh.TravelPath.Points);
                travel.Inflate(sh.X2/2, sh.X2/2); return travel;
            }
            if (sh.Kind == 4)
            {
                RectangleF stroke = PointBounds(sh.Points);
                stroke.Inflate(sh.Width/2,sh.Width/2); return stroke;
            }
            if (sh.Kind == 2) return new RectangleF(sh.X1-sh.X2/2, sh.Y1-sh.X2/2, sh.X2, sh.X2);
            if (sh.Kind == 3)
            {
                float x = Math.Min(sh.X1, Math.Min(sh.X2, sh.X3)), y = Math.Min(sh.Y1, Math.Min(sh.Y2, sh.Y3));
                return RectangleF.FromLTRB(x, y, Math.Max(sh.X1, Math.Max(sh.X2, sh.X3)), Math.Max(sh.Y1, Math.Max(sh.Y2, sh.Y3)));
            }
            return RectangleF.FromLTRB(sh.X1, sh.Y1, sh.X2, sh.Y2);
        }
        // Painted extent: core bounds inflated by the halo. Layer arbitration and
        // canvas containment use this; core geometry and wash rectangles never do.
        public static RectangleF EffectBounds(ShapeSpec sh)
        {
            RectangleF bounds = Bounds(sh);
            if (!sh.Halo.IsEmpty) bounds.Inflate(sh.HaloExtent, sh.HaloExtent);
            return bounds;
        }
        static RectangleF PointBounds(PointF[] points)
        {
            float x = points[0].X, y = points[0].Y, right = x, bottom = y;
            foreach (var p in points) { x = Math.Min(x,p.X); y = Math.Min(y,p.Y); right = Math.Max(right,p.X); bottom = Math.Max(bottom,p.Y); }
            return RectangleF.FromLTRB(x,y,right,bottom);
        }
        static double Length(PointF a, PointF b)
        { double x=b.X-a.X, y=b.Y-a.Y; return Math.Sqrt(x*x+y*y); }
        public static PointF Position(ShapeSpec traveler, double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) throw new ArgumentOutOfRangeException("seconds");
            var path=traveler.TravelPath;
            int segments=path.Points.Length-(path.Closed?0:1);
            double length=0;
            for(int i=0;i<segments;i++) length+=Length(path.Points[i],path.Points[(i+1)%path.Points.Length]);
            // Closed strokes circulate; open strokes travel back and forth at constant speed.
            double period=(path.Closed?length:2*length)/traveler.Speed;
            double distance=(seconds%period)*traveler.Speed;
            if(!path.Closed && distance>length) distance=2*length-distance;
            for(int i=0;i<segments;i++)
            {
                PointF a=path.Points[i], b=path.Points[(i+1)%path.Points.Length];
                double segment=Length(a,b);
                if(distance<=segment || i==segments-1)
                { float f=(float)(distance/segment); return new PointF(a.X+(b.X-a.X)*f,a.Y+(b.Y-a.Y)*f); }
                distance-=segment;
            }
            return path.Points[0];
        }
        static Color Ink(Color ink, float strength) { return Color.FromArgb((int)Math.Round(255*strength), ink); }
        // Callers with an arbitrary Graphics. When it is bitmap-backed, the halo
        // keeps its exact straight-alpha bytes by composing on that bitmap.
        public static void Draw(Graphics g, IList<ShapeSpec> shapes, float ox, float oy, float scale, double seconds = 0)
        { Draw(g, GraphicsBacking == null ? null : GraphicsBacking.GetValue(g) as Bitmap, shapes, ox, oy, scale, seconds); }

        // The explicit owned-surface path: callers who hold the bitmap say so,
        // and no reflection is involved. Render and keeping go through here.
        public static void Draw(Bitmap target, IList<ShapeSpec> shapes, float ox, float oy, float scale, double seconds = 0)
        { using (var g = Graphics.FromImage(target)) Draw(g, target, shapes, ox, oy, scale, seconds); }

        static void Draw(Graphics g, Bitmap target, IList<ShapeSpec> shapes, float ox, float oy, float scale, double seconds)
        {
            if (scale <= 0 || float.IsInfinity(scale) || float.IsNaN(scale)) throw new ArgumentOutOfRangeException("scale");
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) throw new ArgumentOutOfRangeException("seconds");
            var state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                foreach (var sh in shapes)
                {
                    RectangleF bounds = Bounds(sh);
                    if (sh.TravelPath != null)
                    {
                        PointF center=Position(sh,seconds);
                        bounds=new RectangleF(center.X-sh.X2/2,center.Y-sh.X2/2,sh.X2,sh.X2);
                    }
                    // The halo underlays its own core, over everything painted before it.
                    if (!sh.Halo.IsEmpty && sh.HaloStrength > 0) PaintHalo(g, target, sh, ox, oy, scale);
                    var rect = new RectangleF(ox+bounds.X*scale, oy+bounds.Y*scale, bounds.Width*scale, bounds.Height*scale);
                    using (Brush brush = sh.Wash.IsEmpty ? (Brush)new SolidBrush(Ink(sh.Color, sh.Strength)) :
                        new LinearGradientBrush(rect, Ink(sh.Color, sh.Strength), Ink(sh.Wash, sh.Strength), sh.WashDown ? LinearGradientMode.Vertical : LinearGradientMode.Horizontal))
                    {
                        if (sh.Kind == 4)
                        {
                            PointF[] points=Array.ConvertAll(sh.Points,delegate(PointF p) { return new PointF(ox+p.X*scale,oy+p.Y*scale); });
                            using(var pen=new Pen(brush,sh.Width*scale))
                            {
                                pen.LineJoin=LineJoin.Bevel;
                                if(sh.Closed) g.DrawPolygon(pen,points); else g.DrawLines(pen,points);
                            }
                        }
                        else if (sh.Kind == 3) g.FillPolygon(brush, new[] { new PointF(ox+sh.X1*scale, oy+sh.Y1*scale), new PointF(ox+sh.X2*scale, oy+sh.Y2*scale), new PointF(ox+sh.X3*scale, oy+sh.Y3*scale) });
                        else if (sh.Kind == 2) g.FillEllipse(brush, rect);
                        else
                        {
                            float radius = sh.Radius >= 0 ? sh.Radius*scale : sh.Kind == 0 ? Math.Min(rect.Width,rect.Height)*.22f : rect.Height/2;
                            using (var path = new GraphicsPath())
                            {
                                if (radius == 0) path.AddRectangle(rect);
                                else
                                {
                                    float d = radius*2;
                                    path.AddArc(rect.X,rect.Y,d,d,180,90); path.AddArc(rect.Right-d,rect.Y,d,d,270,90);
                                    path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90); path.AddArc(rect.X,rect.Bottom-d,d,d,90,90); path.CloseFigure();
                                }
                                g.FillPath(brush,path);
                            }
                        }
                    }
                }
            }
            finally { g.Restore(state); }
        }
        // ---- the halo: quadratic falloff on shortest distance to the filled silhouette ----

        // GDI+ premultiplies during composition, which shifts low-alpha ink up to
        // ~5 per channel on transparent surfaces. Bitmap-backed Graphics therefore
        // get an exact straight-alpha source-over written through LockBits; window
        // Graphics (opaque destination, where GDI+ blending is exact) get the same
        // pixels through a nearest-neighbour blit.
        static readonly System.Reflection.FieldInfo GraphicsBacking =
            typeof(Graphics).GetField("backingImage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        static void PaintHalo(Graphics g, Bitmap target, ShapeSpec sh, float ox, float oy, float scale)
        {
            RectangleF effect = EffectBounds(sh);
            // World coordinates: the space the core fills use (ox + X*scale).
            double wx0 = ox + effect.X*scale, wy0 = oy + effect.Y*scale;
            double wx1 = ox + effect.Right*scale, wy1 = oy + effect.Bottom*scale;
            // The caller's world-to-device mapping (transform and page units) and
            // clip apply to the halo exactly as they do to the core fills.
            var basis = new[] { new PointF(0,0), new PointF(1,0), new PointF(0,1) };
            g.TransformPoints(CoordinateSpace.Device, CoordinateSpace.World, basis);
            double tx = basis[0].X, ty = basis[0].Y;
            double m11 = basis[1].X - tx, m12 = basis[1].Y - ty;
            double m21 = basis[2].X - tx, m22 = basis[2].Y - ty;
            double det = m11*m22 - m12*m21;
            if (det == 0 || double.IsNaN(det) || double.IsInfinity(det)) return;
            bool identity = m11 == 1 && m12 == 0 && m21 == 0 && m22 == 1 && tx == 0 && ty == 0;
            RectangleF[] scans = null;
            using (Region clip = g.Clip)
                if (!clip.IsInfinite(g))
                    using (var device = new Matrix((float)m11, (float)m12, (float)m21, (float)m22, (float)tx, (float)ty))
                        scans = clip.GetRegionScans(device);
            int inkR = sh.Halo.R, inkG = sh.Halo.G, inkB = sh.Halo.B;
            if (target != null)
            {
                double dx0 = double.MaxValue, dy0 = double.MaxValue, dx1 = double.MinValue, dy1 = double.MinValue;
                foreach (var corner in new[] { new PointF((float)wx0,(float)wy0), new PointF((float)wx1,(float)wy0), new PointF((float)wx0,(float)wy1), new PointF((float)wx1,(float)wy1) })
                {
                    double cx = corner.X*m11 + corner.Y*m21 + tx, cy = corner.X*m12 + corner.Y*m22 + ty;
                    if (cx < dx0) dx0 = cx; if (cx > dx1) dx1 = cx;
                    if (cy < dy0) dy0 = cy; if (cy > dy1) dy1 = cy;
                }
                int x0 = Math.Max((int)Math.Floor(dx0), 0), y0 = Math.Max((int)Math.Floor(dy0), 0);
                int x1 = Math.Min((int)Math.Ceiling(dx1), target.Width), y1 = Math.Min((int)Math.Ceiling(dy1), target.Height);
                int w = x1 - x0, h = y1 - y0;
                if (w <= 0 || h <= 0) return;
                double i11 = m22/det, i12 = -m12/det, i21 = -m21/det, i22 = m11/det;
                var data = target.LockBits(new Rectangle(x0, y0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                try
                {
                    var row = new int[w];
                    for (int j = 0; j < h; j++)
                    {
                        IntPtr line = (IntPtr)(data.Scan0.ToInt64() + (long)j*data.Stride);
                        System.Runtime.InteropServices.Marshal.Copy(line, row, 0, w);
                        double deviceY = y0 + j + 0.5;
                        double rowCanvasY = (deviceY - oy)/scale;
                        for (int i = 0; i < w; i++)
                        {
                            double deviceX = x0 + i + 0.5;
                            if (scans != null && !InScans(scans, deviceX, deviceY)) continue;
                            double cxw, cyw;
                            if (identity) { cxw = (deviceX - ox)/scale; cyw = rowCanvasY; }
                            else
                            {
                                double ux = deviceX - tx, uy = deviceY - ty;
                                cxw = (ux*i11 + uy*i21 - ox)/scale; cyw = (ux*i12 + uy*i22 - oy)/scale;
                            }
                            int a = HaloAlpha(sh, cxw, cyw);
                            if (a <= 0) continue;
                            int dst = row[i], da = (dst >> 24) & 255;
                            if (da == 0) { row[i] = (a << 24) | (inkR << 16) | (inkG << 8) | inkB; continue; }
                            double sa = a/255.0, dav = da/255.0, outA = sa + dav*(1 - sa);
                            int r = (int)Math.Round((inkR*sa + ((dst >> 16) & 255)*dav*(1 - sa))/outA);
                            int gg = (int)Math.Round((inkG*sa + ((dst >> 8) & 255)*dav*(1 - sa))/outA);
                            int b = (int)Math.Round((inkB*sa + (dst & 255)*dav*(1 - sa))/outA);
                            row[i] = ((int)Math.Round(outA*255) << 24) | (r << 16) | (gg << 8) | b;
                        }
                        System.Runtime.InteropServices.Marshal.Copy(row, 0, line, w);
                    }
                }
                finally { target.UnlockBits(data); }
                return;
            }
            // Window fallback: a world-grid image; GDI+ applies clip and transform,
            // and blends exactly over the opaque window surface.
            int bx0 = (int)Math.Floor(wx0), by0 = (int)Math.Floor(wy0);
            int bw = (int)Math.Ceiling(wx1) - bx0, bh = (int)Math.Ceiling(wy1) - by0;
            if (bw <= 0 || bh <= 0) return;
            var pixels = new int[bw*bh];
            for (int j = 0; j < bh; j++)
            {
                double py = (by0 + j + 0.5 - oy)/scale;
                for (int i = 0; i < bw; i++)
                {
                    int a = HaloAlpha(sh, (bx0 + i + 0.5 - ox)/scale, py);
                    if (a > 0) pixels[j*bw + i] = (a << 24) | (inkR << 16) | (inkG << 8) | inkB;
                }
            }
            using (var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb))
            {
                var data = bmp.LockBits(new Rectangle(0, 0, bw, bh), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try { System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
                finally { bmp.UnlockBits(data); }
                InterpolationMode interp = g.InterpolationMode; PixelOffsetMode offset = g.PixelOffsetMode;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(bmp, new Rectangle(bx0, by0, bw, bh), 0, 0, bw, bh, GraphicsUnit.Pixel);
                g.InterpolationMode = interp; g.PixelOffsetMode = offset;
            }
        }

        static bool InScans(RectangleF[] scans, double x, double y)
        {
            foreach (var r in scans) if (x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom) return true;
            return false;
        }

        static int HaloAlpha(ShapeSpec sh, double px, double py)
        {
            double d = Silhouette(sh, px, py);
            if (d >= sh.HaloExtent) return 0;
            double t = 1 - d/sh.HaloExtent;
            return (int)Math.Round(255.0*(sh.HaloStrength/100.0)*t*t);
        }

        // Shortest Euclidean distance to the filled silhouette; zero inside.
        static double Silhouette(ShapeSpec sh, double px, double py)
        {
            if (sh.Kind == 2)
            {
                double dx = px - sh.X1, dy = py - sh.Y1;
                return Math.Max(0, Math.Sqrt(dx*dx + dy*dy) - sh.X2/2.0);
            }
            if (sh.Kind == 3)
            {
                double c1 = (sh.X2-sh.X1)*(py-sh.Y1) - (sh.Y2-sh.Y1)*(px-sh.X1);
                double c2 = (sh.X3-sh.X2)*(py-sh.Y2) - (sh.Y3-sh.Y2)*(px-sh.X2);
                double c3 = (sh.X1-sh.X3)*(py-sh.Y3) - (sh.Y1-sh.Y3)*(px-sh.X3);
                if ((c1 >= 0 && c2 >= 0 && c3 >= 0) || (c1 <= 0 && c2 <= 0 && c3 <= 0)) return 0;
                return Math.Min(Segment(px, py, sh.X1, sh.Y1, sh.X2, sh.Y2),
                       Math.Min(Segment(px, py, sh.X2, sh.Y2, sh.X3, sh.Y3),
                                Segment(px, py, sh.X3, sh.Y3, sh.X1, sh.Y1)));
            }
            double hx = (sh.X2 - sh.X1)/2.0, hy = (sh.Y2 - sh.Y1)/2.0;
            double r = sh.Radius >= 0 ? sh.Radius :
                sh.Kind == 0 ? Math.Min(sh.X2 - sh.X1, sh.Y2 - sh.Y1)*.22f : hy;
            r = Math.Max(0, Math.Min(r, Math.Min(hx, hy)));
            double qx = Math.Abs(px - (sh.X1 + sh.X2)/2.0) - (hx - r);
            double qy = Math.Abs(py - (sh.Y1 + sh.Y2)/2.0) - (hy - r);
            double ex = Math.Max(qx, 0), ey = Math.Max(qy, 0);
            return Math.Max(0, Math.Sqrt(ex*ex + ey*ey) + Math.Min(Math.Max(qx, qy), 0) - r);
        }

        static double Segment(double px, double py, double ax, double ay, double bx, double by)
        {
            double vx = bx - ax, vy = by - ay;
            double t = ((px - ax)*vx + (py - ay)*vy)/(vx*vx + vy*vy);
            if (t < 0) t = 0; else if (t > 1) t = 1;
            double dx = px - (ax + vx*t), dy = py - (ay + vy*t);
            return Math.Sqrt(dx*dx + dy*dy);
        }

        public static Bitmap Render(PictureSpec picture, int side, double seconds = 0)
        {
            var bitmap = new Bitmap(side,side,PixelFormat.Format32bppArgb);
            try { using (var g = Graphics.FromImage(bitmap)) { g.Clear(Color.Transparent); Draw(g,bitmap,picture.Shapes,0,0,side/100f,seconds); } }
            catch { bitmap.Dispose(); throw; }
            return bitmap;
        }
    }
}
