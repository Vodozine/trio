using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace Trio
{
    class OrbitSpecies : SpeciesBase
    {
        public override string Name { get { return "orbit"; } }
        public override string Signature { get { return "masses in a void, gravity pulling each to each"; } }
        public override string[] Extra { get { return new[] {
            "a tap leaving a new mass where pressed",
            "hand-holds — running, resting, sweeping empty, scattering a system",
            "a trail of where it has been",
            "the count of masses, written plainly"
        }; } }
        public override Control Build() { return new OrbitPanel(); }
    }

    class Mass
    {
        public float X, Y, VX, VY, M;
        public readonly List<PointF> Trail = new List<PointF>();
        public Mass(float x, float y, float vx, float vy, float m) { X = x; Y = y; VX = vx; VY = vy; M = m; }
    }

    class OrbitPanel : UserControl
    {
        readonly BufferedPanel view = new BufferedPanel();
        readonly List<Mass> bodies = new List<Mass>();
        readonly Timer timer = new Timer();
        readonly Label census = new Label();
        bool running = true;
        public OrbitPanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar();
            var run = Ui.Pill("Run", 80); var rest = Ui.Pill("Rest", 80);
            var sweep = Ui.Pill("Sweep", 80); var scatter = Ui.Pill("Scatter", 90);
            top.Controls.Add(run); top.Controls.Add(rest); top.Controls.Add(sweep); top.Controls.Add(scatter);
            census.AutoSize = true; census.ForeColor = Theme.Text; census.Margin = new Padding(12, 12, 0, 0);
            top.Controls.Add(census);
            top.Controls.Add(Ui.Dim("Click to seed a mass  ·  trails show the orbit"));
            run.Click += delegate { running = true; };
            rest.Click += delegate { running = false; };
            sweep.Click += delegate { bodies.Clear(); };
            scatter.Click += delegate { Scatter(); };
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintVoid;
            view.MouseDown += delegate(object s, MouseEventArgs e)
            {
                bodies.Add(new Mass(e.X, e.Y, 0, 0, 8));
            };
            timer.Interval = 16;
            timer.Tick += delegate { if (running) Step(); census.Text = "Masses " + bodies.Count; view.Invalidate(); };
            timer.Start();
            HandleCreated += delegate { Scatter(); };
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        void Scatter()
        {
            bodies.Clear();
            int w = Math.Max(400, view.Width), h = Math.Max(300, view.Height);
            float cx = w / 2f, cy = h / 2f;
            bodies.Add(new Mass(cx, cy, 0, 0, 40));
            bodies.Add(new Mass(cx + 140, cy, 0, 70, 6));
            bodies.Add(new Mass(cx - 90, cy + 40, 40, -30, 4));
        }
        public void Step()
        {
            const float G = 1200f, dt = 0.016f;
            int n = bodies.Count;
            var ax = new float[n]; var ay = new float[n];
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    float dx = bodies[j].X - bodies[i].X, dy = bodies[j].Y - bodies[i].Y;
                    float d2 = dx * dx + dy * dy + 80f;
                    float d = (float)Math.Sqrt(d2);
                    float f = G * bodies[i].M * bodies[j].M / d2;
                    float fx = f * dx / d, fy = f * dy / d;
                    ax[i] += fx / bodies[i].M; ay[i] += fy / bodies[i].M;
                    ax[j] -= fx / bodies[j].M; ay[j] -= fy / bodies[j].M;
                }
            foreach (var b in bodies)
            {
                int i = bodies.IndexOf(b);
                b.VX += ax[i] * dt; b.VY += ay[i] * dt;
                b.X += b.VX * dt; b.Y += b.VY * dt;
                b.Trail.Add(new PointF(b.X, b.Y));
                if (b.Trail.Count > 180) b.Trail.RemoveAt(0);
            }
        }
        void PaintVoid(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Back);
            foreach (var b in bodies)
            {
                if (b.Trail.Count > 1)
                    using (var p = new Pen(Color.FromArgb(80, Theme.Purple), 1.5f))
                        g.DrawLines(p, b.Trail.ToArray());
                float r = 4 + b.M * 0.45f;
                using (var fill = new SolidBrush(b.M > 20 ? Cals.Colors[3] : Theme.Purple))
                    g.FillEllipse(fill, b.X - r, b.Y - r, r * 2, r * 2);
            }
        }
    }

    class WavesSpecies : SpeciesBase
    {
        public override string Name { get { return "waves"; } }
        public override string Signature { get { return "a tank of water, ripples traveling through it"; } }
        public override string[] Extra { get { return new[] {
            "a tap dropping a pebble, a ring spreading",
            "ripples reflecting when they meet an edge",
            "peaks adding, troughs canceling",
            "hand-holds — running, resting, sweeping still"
        }; } }
        public override Control Build() { return new WavesPanel(); }
    }

    class WavesPanel : UserControl
    {
        const int W = 120, H = 70;
        readonly float[] u = new float[W * H];
        readonly float[] v = new float[W * H];
        readonly float[] n = new float[W * H];
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        bool running = true;
        public WavesPanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar();
            var run = Ui.Pill("Run", 80); var rest = Ui.Pill("Rest", 80); var sweep = Ui.Pill("Sweep", 80);
            top.Controls.Add(run); top.Controls.Add(rest); top.Controls.Add(sweep);
            top.Controls.Add(Ui.Dim("Click to drop a pebble  ·  walls reflect  ·  two rings interfere"));
            run.Click += delegate { running = true; };
            rest.Click += delegate { running = false; };
            sweep.Click += delegate { Array.Clear(u, 0, u.Length); Array.Clear(v, 0, v.Length); };
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintTank;
            view.MouseDown += delegate(object s, MouseEventArgs e) { Drop(e.Location); };
            timer.Interval = 16;
            timer.Tick += delegate { if (running) { Step(); Step(); } view.Invalidate(); };
            timer.Start();
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        void Drop(Point p)
        {
            float cw = view.Width / (float)W, ch = view.Height / (float)H;
            int x = (int)(p.X / cw), y = (int)(p.Y / ch);
            Pebble(x, y, 1.2f);
        }
        public void Pebble(int cx, int cy, float amp)
        {
            for (int y = Math.Max(1, cy - 3); y <= Math.Min(H - 2, cy + 3); y++)
                for (int x = Math.Max(1, cx - 3); x <= Math.Min(W - 2, cx + 3); x++)
                {
                    float d2 = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                    if (d2 <= 9) u[y * W + x] += amp * (1 - d2 / 9f);
                }
        }
        public void Step()
        {
            const float c2 = 0.18f, damp = 0.994f;
            for (int y = 1; y < H - 1; y++)
                for (int x = 1; x < W - 1; x++)
                {
                    int i = y * W + x;
                    float lap = u[i - 1] + u[i + 1] + u[i - W] + u[i + W] - 4 * u[i];
                    n[i] = (2 * u[i] - v[i] + c2 * lap) * damp;
                }
            for (int x = 0; x < W; x++) { n[x] = 0; n[(H - 1) * W + x] = 0; }
            for (int y = 0; y < H; y++) { n[y * W] = 0; n[y * W + W - 1] = 0; }
            Array.Copy(u, v, u.Length);
            Array.Copy(n, u, u.Length);
        }
        public float Sample(int x, int y) { return u[y * W + x]; }
        void PaintTank(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back);
            float cw = view.Width / (float)W, ch = view.Height / (float)H;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float z = u[y * W + x];
                    int c = Math.Max(0, Math.Min(255, (int)(128 + z * 90)));
                    using (var b = new SolidBrush(Color.FromArgb(30, c, 180)))
                        g.FillRectangle(b, x * cw, y * ch, cw + 0.5f, ch + 0.5f);
                }
        }
    }

    class HeatSpecies : SpeciesBase
    {
        public override string Name { get { return "heat"; } }
        public override string Signature { get { return "a plate of metal, warmth spreading through it"; } }
        public override string[] Extra { get { return new[] {
            "a tap leaving a hot spot, warmth then spreading",
            "heat flowing toward the cold, never of itself the other way",
            "insulation — warmth staying inside",
            "hand-holds — running, resting, sweeping cold",
            "the hottest and the average, written plainly"
        }; } }
        public override Control Build() { return new HeatPanel(); }
    }

    class HeatPanel : UserControl
    {
        const int W = 80, H = 50;
        readonly float[] t = new float[W * H];
        readonly float[] n = new float[W * H];
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        readonly Label reading = new Label();
        bool running = true;
        public HeatPanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar();
            var run = Ui.Pill("Run", 80); var rest = Ui.Pill("Rest", 80); var sweep = Ui.Pill("Sweep", 80);
            top.Controls.Add(run); top.Controls.Add(rest); top.Controls.Add(sweep);
            reading.AutoSize = true; reading.ForeColor = Theme.Text; reading.Margin = new Padding(12, 12, 0, 0);
            top.Controls.Add(reading);
            top.Controls.Add(Ui.Dim("Click to heat  ·  edges insulated"));
            run.Click += delegate { running = true; };
            rest.Click += delegate { running = false; };
            sweep.Click += delegate { Array.Clear(t, 0, t.Length); };
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintPlate;
            view.MouseDown += HeatAt;
            view.MouseMove += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) HeatAt(s, e); };
            timer.Interval = 16;
            timer.Tick += delegate { if (running) { Step(); Step(); } Stats(); view.Invalidate(); };
            timer.Start();
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        void HeatAt(object sender, MouseEventArgs e)
        {
            float cw = view.Width / (float)W, ch = view.Height / (float)H;
            int x = (int)(e.X / cw), y = (int)(e.Y / ch);
            Iron(x, y, 1f);
        }
        public void Iron(int cx, int cy, float amp)
        {
            for (int y = Math.Max(0, cy - 2); y <= Math.Min(H - 1, cy + 2); y++)
                for (int x = Math.Max(0, cx - 2); x <= Math.Min(W - 1, cx + 2); x++)
                    t[y * W + x] = Math.Max(t[y * W + x], amp);
        }
        public void Step()
        {
            const float k = 0.18f;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x;
                    float s = t[i], c = 1;
                    if (x > 0) { s += t[i - 1]; c++; }
                    if (x < W - 1) { s += t[i + 1]; c++; }
                    if (y > 0) { s += t[i - W]; c++; }
                    if (y < H - 1) { s += t[i + W]; c++; }
                    n[i] = t[i] + k * (s / c - t[i]);
                }
            Array.Copy(n, t, t.Length);
        }
        public float MaxT() { float m = 0; foreach (float v in t) if (v > m) m = v; return m; }
        public float AvgT() { double s = 0; foreach (float v in t) s += v; return (float)(s / t.Length); }
        public float Energy() { double s = 0; foreach (float v in t) s += v; return (float)s; }
        void Stats()
        {
            reading.Text = "Hottest " + MaxT().ToString("0.00") + "   ·   Average " + AvgT().ToString("0.000");
        }
        void PaintPlate(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back);
            float cw = view.Width / (float)W, ch = view.Height / (float)H;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float z = Math.Max(0, Math.Min(1, t[y * W + x]));
                    int r = (int)(20 + z * 220), b = (int)(180 - z * 160), gg = (int)(40 + z * 40);
                    using (var br = new SolidBrush(Color.FromArgb(r, gg, b)))
                        g.FillRectangle(br, x * cw, y * ch, cw + 0.5f, ch + 0.5f);
                }
        }
    }

    class EcoSpecies : SpeciesBase
    {
        public override string Name { get { return "eco"; } }
        public override string Signature { get { return "a meadow of plants, grazers, and hunters"; } }
        public override string[] Extra { get { return new[] {
            "spreading into empty ground, eaten by grazers",
            "eating plants, hunted by hunters, wandering",
            "eating grazers, starving without them",
            "a chosen kind placed where pressed",
            "hand-holds choosing the kind, running, resting, sweeping empty",
            "the count of each kind, written plainly"
        }; } }
        public override Control Build() { return new EcoPanel(); }
    }

    class EcoPanel : UserControl
    {
        const int W = 70, H = 45;
        readonly byte[] cells = new byte[W * H]; // 0 empty, 1 plant, 2 grazer, 3 hunter
        readonly byte[] next = new byte[W * H];
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        readonly Label census = new Label();
        readonly Random rng = new Random(7);
        bool running = true;
        byte selected = 1;
        public EcoPanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar();
            var plant = Ui.Pill("Plant", 80); var graze = Ui.Pill("Grazer", 90); var hunt = Ui.Pill("Hunter", 90);
            var run = Ui.Pill("Run", 80); var rest = Ui.Pill("Rest", 80); var sweep = Ui.Pill("Sweep", 80);
            top.Controls.Add(plant); top.Controls.Add(graze); top.Controls.Add(hunt);
            top.Controls.Add(run); top.Controls.Add(rest); top.Controls.Add(sweep);
            census.AutoSize = true; census.ForeColor = Theme.Text; census.Margin = new Padding(12, 12, 0, 0);
            top.Controls.Add(census);
            plant.Click += delegate { selected = 1; };
            graze.Click += delegate { selected = 2; };
            hunt.Click += delegate { selected = 3; };
            run.Click += delegate { running = true; };
            rest.Click += delegate { running = false; };
            sweep.Click += delegate { Array.Clear(cells, 0, cells.Length); };
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintMeadow;
            view.MouseDown += PaintAt;
            view.MouseMove += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) PaintAt(s, e); };
            timer.Interval = 120;
            timer.Tick += delegate { if (running) Step(); Count(); view.Invalidate(); };
            timer.Start();
            HandleCreated += delegate { Seed(); };
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        void Seed()
        {
            for (int i = 0; i < cells.Length; i++)
            {
                int r = rng.Next(100);
                cells[i] = (byte)(r < 45 ? 1 : r < 55 ? 2 : r < 58 ? 3 : 0);
            }
        }
        void PaintAt(object sender, MouseEventArgs e)
        {
            float cw = view.Width / (float)W, ch = view.Height / (float)H;
            int x = (int)(e.X / cw), y = (int)(e.Y / ch);
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            cells[y * W + x] = selected;
        }
        public void Step()
        {
            Array.Copy(cells, next, cells.Length);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x;
                    byte c = cells[i];
                    int nx = x + rng.Next(3) - 1, ny = y + rng.Next(3) - 1;
                    if (nx < 0) nx = 0; if (nx >= W) nx = W - 1;
                    if (ny < 0) ny = 0; if (ny >= H) ny = H - 1;
                    int j = ny * W + nx;
                    if (c == 1)
                    {
                        if (cells[j] == 0 && rng.Next(100) < 18) next[j] = 1;
                    }
                    else if (c == 2)
                    {
                        if (cells[j] == 1) { next[j] = 2; next[i] = (byte)(rng.Next(3) == 0 ? 2 : 0); }
                        else if (cells[j] == 0) { next[j] = 2; next[i] = 0; if (rng.Next(12) == 0) next[j] = 0; }
                    }
                    else if (c == 3)
                    {
                        if (cells[j] == 2) { next[j] = 3; next[i] = (byte)(rng.Next(4) == 0 ? 3 : 0); }
                        else { next[j] = 3; next[i] = 0; if (rng.Next(6) == 0) next[j] = 0; }
                    }
                }
            Array.Copy(next, cells, cells.Length);
        }
        public int CountKind(byte k) { int n = 0; foreach (byte c in cells) if (c == k) n++; return n; }
        void Count()
        {
            census.Text = "Plants " + CountKind(1) + "   ·   Grazers " + CountKind(2) + "   ·   Hunters " + CountKind(3);
        }
        void PaintMeadow(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back);
            float cw = view.Width / (float)W, ch = view.Height / (float)H;
            Color[] pal = { Theme.Back, Color.FromArgb(70, 150, 80), Cals.Colors[3], Theme.Coral };
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    byte c = cells[y * W + x];
                    if (c == 0) continue;
                    using (var b = new SolidBrush(pal[c]))
                        g.FillRectangle(b, x * cw, y * ch, cw - 0.4f, ch - 0.4f);
                }
        }
    }

    class SpringSpecies : SpeciesBase
    {
        public override string Name { get { return "spring"; } }
        public override string Signature { get { return "a mass on a spring, gravity pulling, the spring pulling back"; } }
        public override string[] Extra { get { return new[] {
            "following the hand while held, flying free when released",
            "a slider named k — Stiffness, from 10 to 200 N/m, starting at 80",
            "a slider named d — Damping, from 0 to 20, starting at 2",
            "the stretch and the speed, written plainly",
            "a hand-hold beginning the rest anew"
        }; } }
        public override Control Build() { return new SpringPanel(); }
    }

    class SpringPanel : UserControl
    {
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        readonly TrackBar kBar = new TrackBar { Minimum = 10, Maximum = 200, Value = 80, Width = 180 };
        readonly TrackBar dBar = new TrackBar { Minimum = 0, Maximum = 20, Value = 2, Width = 160 };
        readonly Label reading = new Label();
        float y, vy;
        bool held;
        const float Rest = 180, Mass = 1.2f, G = 900f;
        public SpringPanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar(); top.Height = 52;
            var again = Ui.Pill("Again", 90); top.Controls.Add(again);
            again.Click += delegate { y = Rest; vy = 0; };
            top.Controls.Add(Ui.Dim("k")); top.Controls.Add(kBar);
            top.Controls.Add(Ui.Dim("damp")); top.Controls.Add(dBar);
            reading.AutoSize = true; reading.ForeColor = Theme.Text; reading.Margin = new Padding(12, 12, 0, 0);
            top.Controls.Add(reading);
            top.Controls.Add(Ui.Dim("Drag the mass, release to ring"));
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintLab;
            view.MouseDown += delegate(object s, MouseEventArgs e)
            {
                float cx = view.Width / 2f;
                if (Math.Abs(e.X - cx) < 40 && Math.Abs(e.Y - y) < 40) held = true;
            };
            view.MouseMove += delegate(object s, MouseEventArgs e) { if (held) { y = e.Y; vy = 0; } };
            view.MouseUp += delegate { held = false; };
            timer.Interval = 16;
            timer.Tick += delegate { Step(); view.Invalidate(); };
            timer.Start();
            y = Rest;
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        public void Step()
        {
            if (held) return;
            float k = kBar.Value, d = dBar.Value;
            float stretch = y - Rest;
            float a = (-k * stretch - d * vy) / Mass + G * 0.02f;
            vy += a * 0.016f;
            y += vy * 0.016f;
        }
        public float Stretch { get { return y - Rest; } }
        public float Speed { get { return vy; } }
        void PaintLab(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Back);
            float cx = view.Width / 2f;
            using (var p = new Pen(Theme.Dim, 3f))
            {
                int coils = 10;
                var pts = new PointF[coils * 2 + 2];
                pts[0] = new PointF(cx, 20);
                for (int i = 0; i <= coils; i++)
                {
                    float yy = 20 + (y - 36 - 20) * (i / (float)coils);
                    pts[i * 2] = new PointF(cx + ((i % 2 == 0) ? -18 : 18), yy);
                    if (i * 2 + 1 < pts.Length) pts[i * 2 + 1] = new PointF(cx + ((i % 2 == 0) ? 18 : -18), yy + 4);
                }
                pts[pts.Length - 1] = new PointF(cx, y - 36);
                g.DrawLines(p, pts);
            }
            using (var b = new SolidBrush(Theme.Coral))
                g.FillEllipse(b, cx - 28, y - 28, 56, 56);
            using (var f = new Font("Segoe UI Semibold", 11f))
                reading.Text = "Stretch " + Stretch.ToString("0.0", CultureInfo.InvariantCulture) +
                    "   ·   Speed " + Speed.ToString("0.0", CultureInfo.InvariantCulture);
        }
    }
}
