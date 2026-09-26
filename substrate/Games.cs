using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Trio
{
    class PongSpecies : SpeciesBase
    {
        public override string Name { get { return "pong"; } }
        public override string Signature { get { return "a court of bouncing — two paddles and a ball"; } }
        public override string[] Extra { get { return new[] {
            "the left paddle following the hand",
            "the right paddle keeping the ball in play",
            "the ball bouncing off paddles and walls",
            "the count of crossings, written plainly",
            "a hand-hold beginning the rally anew"
        }; } }
        public override Control Build() { return new PongPanel(); }
    }

    class PongPanel : UserControl
    {
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        float ballX = 400, ballY = 300, vx = 280, vy = 160;
        float leftY = 260, rightY = 260;
        int leftScore, rightScore;
        bool pause;
        const float PaddleH = 88, PaddleW = 12, Ball = 10;
        public PongPanel()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Back;
            var top = Ui.TopBar();
            var again = Ui.Pill("Again", 90); top.Controls.Add(again);
            again.Click += delegate { Reset(true); };
            var help = Ui.Dim("Move the mouse — left paddle follows  ·  right paddle keeps the ball in play");
            top.Controls.Add(help);
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintCourt;
            view.MouseMove += delegate(object s, MouseEventArgs e) { leftY = e.Y - PaddleH / 2; };
            timer.Interval = 16;
            timer.Tick += delegate { if (!pause) Step(); view.Invalidate(); };
            timer.Start();
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        void Reset(bool scores)
        {
            ballX = view.Width / 2f; ballY = view.Height / 2f;
            vx = 280 * (vx >= 0 ? 1 : -1); vy = 140;
            if (scores) { leftScore = rightScore = 0; }
        }
        void Step()
        {
            int w = view.Width, h = view.Height; if (w < 80) return;
            ballX += vx * 0.016f; ballY += vy * 0.016f;
            if (ballY < Ball) { ballY = Ball; vy = Math.Abs(vy); }
            if (ballY > h - Ball) { ballY = h - Ball; vy = -Math.Abs(vy); }
            leftY = Math.Max(0, Math.Min(h - PaddleH, leftY));
            float target = ballY - PaddleH / 2;
            rightY += (target - rightY) * 0.09f;
            rightY = Math.Max(0, Math.Min(h - PaddleH, rightY));
            if (ballX - Ball < 28 && ballX > 16 && ballY > leftY && ballY < leftY + PaddleH && vx < 0)
            {
                vx = Math.Abs(vx) + 12;
                vy += (ballY - (leftY + PaddleH / 2)) * 4;
            }
            if (ballX + Ball > w - 28 && ballX < w - 16 && ballY > rightY && ballY < rightY + PaddleH && vx > 0)
            {
                vx = -(Math.Abs(vx) + 12);
                vy += (ballY - (rightY + PaddleH / 2)) * 4;
            }
            if (Math.Abs(vy) > 420) vy = 420 * Math.Sign(vy);
            if (ballX < -20) { rightScore++; Reset(false); vx = 280; }
            if (ballX > w + 20) { leftScore++; Reset(false); vx = -280; }
        }
        void PaintCourt(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Back);
            int w = view.Width, h = view.Height;
            using (var dash = new Pen(Theme.Line, 2f) { DashStyle = DashStyle.Dash })
                g.DrawLine(dash, w / 2, 8, w / 2, h - 8);
            using (var b = new SolidBrush(Theme.Text))
            {
                g.FillRectangle(b, 16, leftY, PaddleW, PaddleH);
                g.FillRectangle(b, w - 28, rightY, PaddleW, PaddleH);
                g.FillEllipse(b, ballX - Ball, ballY - Ball, Ball * 2, Ball * 2);
            }
            using (var f = new Font("Segoe UI Semibold", 28f))
            {
                Ui.Center(g, leftScore.ToString(), f, Theme.Purple, new Rectangle(w / 2 - 120, 16, 80, 48));
                Ui.Center(g, rightScore.ToString(), f, Theme.Coral, new Rectangle(w / 2 + 40, 16, 80, 48));
            }
        }
    }

    class BreakoutSpecies : SpeciesBase
    {
        public override string Name { get { return "breakout"; } }
        public override string Signature { get { return "a wall of bricks above a paddle and a ball"; } }
        public override string[] Extra { get { return new[] {
            "the paddle following the hand along the ground",
            "the ball bouncing off paddle, walls, and bricks",
            "vanishing when struck",
            "three lives, the ball returning until they are gone",
            "the count of bricks and lives, written plainly",
            "a hand-hold beginning the wall anew"
        }; } }
        public override Control Build() { return new BreakoutPanel(); }
    }

    class BreakoutPanel : UserControl
    {
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        readonly List<RectangleF> bricks = new List<RectangleF>();
        float paddleX, ballX, ballY, vx, vy;
        int lives, startCount;
        bool running;
        public BreakoutPanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar();
            var again = Ui.Pill("Again", 90); top.Controls.Add(again);
            again.Click += delegate { BuildWall(); };
            top.Controls.Add(Ui.Dim("Move the mouse — click to serve"));
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintWall;
            view.MouseMove += delegate(object s, MouseEventArgs e) { paddleX = e.X - 50; };
            view.MouseDown += delegate { if (!running && lives > 0) Serve(); };
            timer.Interval = 16; timer.Tick += delegate { if (running) Step(); view.Invalidate(); };
            timer.Start();
            HandleCreated += delegate { BuildWall(); };
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        void BuildWall()
        {
            bricks.Clear();
            for (int r = 0; r < 5; r++)
                for (int c = 0; c < 10; c++)
                    bricks.Add(new RectangleF(40 + c * 86, 50 + r * 28, 78, 22));
            startCount = bricks.Count; lives = 3; running = false;
            ballX = 400; ballY = 400; vx = 220; vy = -260;
        }
        void Serve()
        {
            ballX = paddleX + 50; ballY = view.Height - 70;
            vx = 220; vy = -280; running = true;
        }
        void Step()
        {
            int w = view.Width, h = view.Height; if (w < 80) return;
            ballX += vx * 0.016f; ballY += vy * 0.016f;
            if (ballX < 8) { ballX = 8; vx = Math.Abs(vx); }
            if (ballX > w - 8) { ballX = w - 8; vx = -Math.Abs(vx); }
            if (ballY < 8) { ballY = 8; vy = Math.Abs(vy); }
            float py = h - 36;
            if (ballY + 7 > py && ballY < py + 14 && ballX > paddleX && ballX < paddleX + 100 && vy > 0)
            {
                vy = -Math.Abs(vy);
                vx += (ballX - (paddleX + 50)) * 3;
            }
            for (int i = bricks.Count - 1; i >= 0; i--)
            {
                if (!bricks[i].Contains(ballX, ballY)) continue;
                bricks.RemoveAt(i); vy = -vy; break;
            }
            if (bricks.Count == 0) running = false;
            if (ballY > h + 20) { lives--; running = false; if (lives > 0) { ballY = h - 70; } }
        }
        void PaintWall(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Back);
            Color[] row = { Theme.Coral, Theme.Pink, Cals.Colors[3], Theme.Toggle, Theme.Purple };
            foreach (var b in bricks)
            {
                int ri = Math.Max(0, Math.Min(4, (int)((b.Y - 50) / 28)));
                using (var fill = new SolidBrush(row[ri])) g.FillRectangle(fill, b);
            }
            using (var p = new SolidBrush(Theme.Text))
            {
                g.FillRectangle(p, paddleX, view.Height - 36, 100, 12);
                g.FillEllipse(p, ballX - 7, ballY - 7, 14, 14);
            }
            using (var f = new Font("Segoe UI Semibold", 11f))
                TextRenderer.DrawText(g, "Bricks " + bricks.Count + " / " + startCount + "   ·   Lives " + lives, f, new Point(16, 10), Theme.Text, TextFormatFlags.NoPadding);
            if (!running)
            {
                string msg = bricks.Count == 0 ? "The wall is cleared." : (lives <= 0 ? "Out of lives." : "Click to serve.");
                using (var big = new Font("Segoe UI Semibold", 18f))
                    Ui.Center(g, msg, big, Theme.Text, new Rectangle(0, view.Height / 2 - 20, view.Width, 40));
            }
        }
    }

    class PlatformSpecies : SpeciesBase
    {
        public override string Name { get { return "platform"; } }
        public override string Signature { get { return "a runner jumping between ledges, gravity pulling"; } }
        public override string[] Extra { get { return new[] {
            "the runner following left and right, leaping when asked",
            "ledges standing in the air, solid to the feet",
            "a door waiting to be reached",
            "the count of landings on the door, written plainly",
            "a hand-hold beginning the run anew"
        }; } }
        public override Control Build() { return new PlatformPanel(); }
    }

    class PlatformPanel : UserControl
    {
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        readonly List<RectangleF> ledges = new List<RectangleF>();
        RectangleF door;
        float x, y, vx, vy;
        bool left, right, jump, grounded;
        int wins;
        public PlatformPanel()
        {
            Dock = DockStyle.Fill; TabStop = true;
            var top = Ui.TopBar();
            var again = Ui.Pill("Again", 90); top.Controls.Add(again);
            again.Click += delegate { Place(); };
            top.Controls.Add(Ui.Dim("Arrows or A/D to run  ·  Space or W to jump  ·  reach the gold door"));
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintRun;
            view.Click += delegate { view.Focus(); };
            timer.Interval = 16; timer.Tick += delegate { Step(); view.Invalidate(); };
            timer.Start();
            HandleCreated += delegate { Place(); view.Focus(); };
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.A) { left = true; return true; }
            if (keyData == Keys.Right || keyData == Keys.D) { right = true; return true; }
            if (keyData == Keys.Space || keyData == Keys.W || keyData == Keys.Up) { jump = true; return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.A) left = false;
            if (e.KeyCode == Keys.Right || e.KeyCode == Keys.D) right = false;
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.W || e.KeyCode == Keys.Up) jump = false;
            base.OnKeyUp(e);
        }
        void Place()
        {
            ledges.Clear();
            int w = Math.Max(800, view.Width), h = Math.Max(500, view.Height);
            ledges.Add(new RectangleF(0, h - 40, w, 40));
            ledges.Add(new RectangleF(80, h - 140, 160, 18));
            ledges.Add(new RectangleF(300, h - 220, 150, 18));
            ledges.Add(new RectangleF(520, h - 300, 160, 18));
            ledges.Add(new RectangleF(740, h - 220, 140, 18));
            ledges.Add(new RectangleF(920, h - 140, 180, 18));
            door = new RectangleF(w - 70, h - 100, 36, 60);
            x = 40; y = h - 90; vx = 0; vy = 0; grounded = true;
        }
        void Step()
        {
            int w = view.Width, h = view.Height; if (w < 80) return;
            vx = 0;
            if (left) vx = -220; if (right) vx = 220;
            if (jump && grounded) { vy = -520; grounded = false; }
            vy += 1400 * 0.016f;
            x += vx * 0.016f; y += vy * 0.016f;
            grounded = false;
            var body = new RectangleF(x, y, 28, 40);
            foreach (var L in ledges)
            {
                if (body.Right > L.Left && body.Left < L.Right && body.Bottom > L.Top && body.Bottom < L.Top + 18 && vy >= 0)
                {
                    y = L.Top - 40; vy = 0; grounded = true; body.Y = y;
                }
            }
            if (y > h + 40) Place();
            if (body.IntersectsWith(door)) { wins++; Place(); }
            x = Math.Max(0, Math.Min(w - 28, x));
        }
        void PaintRun(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Back);
            using (var b = new SolidBrush(Color.FromArgb(46, 52, 70)))
                foreach (var L in ledges) g.FillRectangle(b, L);
            using (var gold = new SolidBrush(Cals.Colors[3])) g.FillRectangle(gold, door);
            using (var p = new SolidBrush(Theme.Purple)) g.FillRectangle(p, x, y, 28, 40);
            using (var f = new Font("Segoe UI Semibold", 11f))
                TextRenderer.DrawText(g, "Door " + wins, f, new Point(16, 10), Theme.Text, TextFormatFlags.NoPadding);
        }
    }

    class DefenseSpecies : SpeciesBase
    {
        public override string Name { get { return "defense"; } }
        public override string Signature { get { return "towers along a path, strangers walking it"; } }
        public override string[] Extra { get { return new[] {
            "strangers walking, falling when struck enough",
            "towers standing where placed, striking the nearest stranger",
            "a tower raised where the grass is tapped, if gold remains",
            "gold, lives, and the wave, written plainly",
            "a hand-hold beginning the path anew"
        }; } }
        public override Control Build() { return new DefensePanel(); }
    }

    class Creep { public float T, Hp; public bool Dead; }
    class Tower { public PointF P; }

    class DefensePanel : UserControl
    {
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        readonly List<PointF> path = new List<PointF>();
        readonly List<Creep> creeps = new List<Creep>();
        readonly List<Tower> towers = new List<Tower>();
        int gold = 80, lives = 8, wave, spawned, toSpawn;
        float spawnWait;
        public DefensePanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar();
            var again = Ui.Pill("Again", 90); top.Controls.Add(again);
            again.Click += delegate { Reset(); };
            top.Controls.Add(Ui.Dim("Click grass to raise a tower (25 gold)  ·  keep strangers from the end"));
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintPath;
            view.MouseDown += Place;
            timer.Interval = 16; timer.Tick += delegate { Step(); view.Invalidate(); };
            timer.Start();
            HandleCreated += delegate { Reset(); };
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        void Reset()
        {
            gold = 80; lives = 8; wave = 0; spawned = 0; toSpawn = 0; spawnWait = 0;
            creeps.Clear(); towers.Clear();
            NextWave();
        }
        void BuildPath()
        {
            path.Clear();
            int w = Math.Max(400, view.Width), h = Math.Max(300, view.Height);
            path.Add(new PointF(0, h * 0.72f));
            path.Add(new PointF(w * 0.22f, h * 0.72f));
            path.Add(new PointF(w * 0.22f, h * 0.28f));
            path.Add(new PointF(w * 0.55f, h * 0.28f));
            path.Add(new PointF(w * 0.55f, h * 0.72f));
            path.Add(new PointF(w * 0.95f, h * 0.72f));
        }
        void NextWave() { wave++; toSpawn = 4 + wave * 2; spawned = 0; spawnWait = 0; }
        PointF At(float t)
        {
            float len = 0;
            for (int i = 0; i < path.Count - 1; i++) len += Dist(path[i], path[i + 1]);
            float want = Math.Max(0, Math.Min(1, t)) * len, acc = 0;
            for (int i = 0; i < path.Count - 1; i++)
            {
                float d = Dist(path[i], path[i + 1]);
                if (acc + d >= want)
                {
                    float u = d < 1 ? 0 : (want - acc) / d;
                    return new PointF(path[i].X + (path[i + 1].X - path[i].X) * u, path[i].Y + (path[i + 1].Y - path[i].Y) * u);
                }
                acc += d;
            }
            return path[path.Count - 1];
        }
        static float Dist(PointF a, PointF b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }
        void Place(object sender, MouseEventArgs e)
        {
            if (gold < 25 || lives <= 0) return;
            foreach (var p in path) if (Dist(p, e.Location) < 28) return;
            PointF here = e.Location;
            for (int i = 0; i < path.Count - 1; i++)
            {
                PointF a = path[i], b = path[i + 1];
                float t = 0, d2 = Dist(a, b); if (d2 < 1) continue;
                t = ((here.X - a.X) * (b.X - a.X) + (here.Y - a.Y) * (b.Y - a.Y)) / (d2 * d2);
                t = Math.Max(0, Math.Min(1, t));
                var q = new PointF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
                if (Dist(here, q) < 26) return;
            }
            towers.Add(new Tower { P = here }); gold -= 25;
        }
        void Step()
        {
            if (path.Count == 0) BuildPath();
            if (lives <= 0) return;
            spawnWait += 0.016f;
            if (spawned < toSpawn && spawnWait > 0.7f)
            { creeps.Add(new Creep { T = 0, Hp = 18 + wave * 6 }); spawned++; spawnWait = 0; }
            foreach (var c in creeps)
            {
                if (c.Dead) continue;
                c.T += 0.07f * 0.016f;
                if (c.T >= 1) { c.Dead = true; lives--; }
            }
            foreach (var tw in towers)
            {
                Creep best = null; float bestD = 90;
                PointF here = tw.P;
                foreach (var c in creeps)
                {
                    if (c.Dead) continue;
                    PointF p = At(c.T);
                    float d = Dist(here, p);
                    if (d < bestD) { bestD = d; best = c; }
                }
                if (best != null) { best.Hp -= 18 * 0.016f; if (best.Hp <= 0) { best.Dead = true; gold += 8; } }
            }
            bool any = false;
            foreach (var c in creeps) if (!c.Dead) any = true;
            if (!any && spawned >= toSpawn && lives > 0) NextWave();
        }
        void PaintPath(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Back);
            if (path.Count > 1)
            {
                using (var pen = new Pen(Color.FromArgb(70, 78, 96), 28f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLines(pen, path.ToArray());
            }
            using (var tb = new SolidBrush(Theme.PurpleDk))
                foreach (var tw in towers) g.FillEllipse(tb, tw.P.X - 12, tw.P.Y - 12, 24, 24);
            foreach (var c in creeps)
            {
                if (c.Dead) continue;
                PointF p = At(c.T);
                using (var b = new SolidBrush(Theme.Coral)) g.FillEllipse(b, p.X - 9, p.Y - 9, 18, 18);
            }
            using (var f = new Font("Segoe UI Semibold", 11f))
            {
                string s = "Gold " + gold + "   ·   Lives " + lives + "   ·   Wave " + wave;
                TextRenderer.DrawText(g, s, f, new Point(16, 10), Theme.Text, TextFormatFlags.NoPadding);
                if (lives <= 0)
                    using (var big = new Font("Segoe UI Semibold", 20f))
                        Ui.Center(g, "The path is lost.", big, Theme.Text, new Rectangle(0, view.Height / 2 - 20, view.Width, 40));
            }
        }
    }

    class LifeSpecies : SpeciesBase
    {
        public override string Name { get { return "life"; } }
        public override string Signature { get { return "a grid of cells living by their neighbors"; } }
        public override string[] Extra { get { return new[] {
            "alive with two or three neighbors, born with three, else empty",
            "a tap flipping a cell, a drag painting life",
            "hand-holds — running, stepping once, sweeping empty, scattering life",
            "the count of living cells and the generation, written plainly"
        }; } }
        public override Control Build() { return new LifePanel(); }
    }

    class LifePanel : UserControl
    {
        const int W = 90, H = 50;
        readonly byte[] now = new byte[W * H];
        readonly byte[] next = new byte[W * H];
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        readonly Label census = new Label();
        bool running, painting, paintOn;
        int gen;
        public LifePanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar();
            var run = Ui.Pill("Run", 80); var step = Ui.Pill("Step", 80);
            var clear = Ui.Pill("Clear", 80); var scatter = Ui.Pill("Scatter", 90);
            top.Controls.Add(run); top.Controls.Add(step); top.Controls.Add(clear); top.Controls.Add(scatter);
            census.AutoSize = true; census.ForeColor = Theme.Text; census.Margin = new Padding(12, 12, 0, 0);
            top.Controls.Add(census);
            top.Controls.Add(Ui.Dim("Click / drag to seed"));
            run.Click += delegate { running = !running; run.Text = running ? "Rest" : "Run"; };
            step.Click += delegate { Tick(); Render(); };
            clear.Click += delegate { Array.Clear(now, 0, now.Length); gen = 0; Render(); };
            scatter.Click += delegate { var rng = new Random(); for (int i = 0; i < now.Length; i++) now[i] = (byte)(rng.Next(5) == 0 ? 1 : 0); gen = 0; Render(); };
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintGrid;
            view.MouseDown += delegate(object s, MouseEventArgs e) { painting = true; paintOn = e.Button == MouseButtons.Left; PaintAt(e.Location); };
            view.MouseMove += delegate(object s, MouseEventArgs e) { if (painting) PaintAt(e.Location); };
            view.MouseUp += delegate { painting = false; };
            timer.Interval = 80; timer.Tick += delegate { if (running) Tick(); Render(); };
            timer.Start();
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        void PaintAt(Point p)
        {
            float cw = view.Width / (float)W, ch = view.Height / (float)H;
            int x = (int)(p.X / cw), y = (int)(p.Y / ch);
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            now[y * W + x] = paintOn ? (byte)1 : (byte)0;
            view.Invalidate();
        }
        public void Tick()
        {
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int xx = (x + dx + W) % W, yy = (y + dy + H) % H;
                            n += now[yy * W + xx];
                        }
                    byte c = now[y * W + x];
                    next[y * W + x] = (byte)((c == 1 && (n == 2 || n == 3)) || (c == 0 && n == 3) ? 1 : 0);
                }
            Array.Copy(next, now, now.Length); gen++;
        }
        public int Alive() { int n = 0; foreach (byte c in now) n += c; return n; }
        void Render() { census.Text = "Living " + Alive() + "   ·   Generation " + gen; view.Invalidate(); }
        void PaintGrid(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Back);
            float cw = view.Width / (float)W, ch = view.Height / (float)H;
            using (var b = new SolidBrush(Cals.Colors[2]))
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                        if (now[y * W + x] != 0)
                            g.FillRectangle(b, x * cw, y * ch, cw - 0.5f, ch - 0.5f);
        }
    }
}
