using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Media;
using System.Windows.Forms;

namespace Trio
{
    class DrawSpecies : SpeciesBase
    {
        public override string Name { get { return "draw"; } }
        public override string Signature { get { return "a canvas of one hundred, open to the hand"; } }
        public override string[] Extra { get { return new[] {
            "hand-holds choosing the ink and the kind — disc, bar, or free line",
            "the chosen kind drawn where the hand presses",
            "the canvas kept as a picture",
            "a hand-hold sweeping the canvas empty"
        }; } }
        public override Control Build() { return new DrawPanel(); }
    }

    class Stroke
    {
        public int Kind; // 0 line, 1 disc, 2 bar
        public Color Color;
        public List<PointF> Pts = new List<PointF>();
        public PointF A, B;
    }

    class DrawPanel : UserControl
    {
        readonly BufferedPanel view = new BufferedPanel();
        readonly List<Stroke> strokes = new List<Stroke>();
        readonly Color[] inks = { Theme.Purple, Cals.Colors[3], Cals.Colors[2], Theme.Coral, Theme.Text };
        int kind, ink;
        bool drawing;
        Stroke current;
        public DrawPanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar();
            string[] kinds = { "Line", "Disc", "Bar" };
            for (int i = 0; i < kinds.Length; i++)
            {
                int k = i; var b = Ui.Pill(kinds[i], 80); top.Controls.Add(b);
                b.Click += delegate { kind = k; };
            }
            for (int i = 0; i < inks.Length; i++)
            {
                int c = i;
                var b = new Button { Width = 32, Height = 32, FlatStyle = FlatStyle.Flat, BackColor = inks[i], Margin = new Padding(4, 6, 4, 6) };
                b.Click += delegate { ink = c; };
                top.Controls.Add(b);
            }
            var keep = Ui.Pill("Keep", 80); var sweep = Ui.Pill("Sweep", 80);
            top.Controls.Add(keep); top.Controls.Add(sweep);
            keep.Click += delegate { Keep(); };
            sweep.Click += delegate { strokes.Clear(); view.Invalidate(); };
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintCanvas;
            view.MouseDown += delegate(object s, MouseEventArgs e)
            {
                drawing = true;
                current = new Stroke { Kind = kind, Color = inks[ink], A = e.Location, B = e.Location };
                current.Pts.Add(e.Location);
                strokes.Add(current);
            };
            view.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!drawing || current == null) return;
                current.B = e.Location; current.Pts.Add(e.Location); view.Invalidate();
            };
            view.MouseUp += delegate { drawing = false; view.Invalidate(); };
        }
        void PaintCanvas(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Back);
            foreach (var st in strokes) DrawStroke(g, st);
        }
        void DrawStroke(Graphics g, Stroke st)
        {
            using (var pen = new Pen(st.Color, st.Kind == 2 ? 10f : 3f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var b = new SolidBrush(st.Color))
            {
                if (st.Kind == 1)
                {
                    float r = Dist(st.A, st.B);
                    g.FillEllipse(b, st.A.X - r, st.A.Y - r, r * 2, r * 2);
                }
                else if (st.Pts.Count > 1)
                    g.DrawLines(pen, st.Pts.ToArray());
            }
        }
        static float Dist(PointF a, PointF b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }
        void Keep()
        {
            Directory.CreateDirectory(TrioPaths.Store);
            string png = TrioPaths.StoreFile("draw.png");
            using (var bmp = new Bitmap(Math.Max(1, view.Width), Math.Max(1, view.Height), PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Theme.Back); g.SmoothingMode = SmoothingMode.AntiAlias;
                    foreach (var st in strokes) DrawStroke(g, st);
                }
                bmp.Save(png, ImageFormat.Png);
            }
        }
    }

    class SynthSpecies : SpeciesBase
    {
        public override string Name { get { return "synth"; } }
        public override string Signature { get { return "a voice of three waves — sine, square, and saw"; } }
        public override string[] Extra { get { return new[] {
            "a slider named hz — Pitch, from 110 to 880 Hz, starting at 220",
            "a slider named vol — Loudness, from 0 to 100 %, starting at 40",
            "sounding while the hand holds play",
            "a short phrase kept as sound when asked"
        }; } }
        public override Control Build() { return new SynthPanel(); }
    }

    class SynthPanel : UserControl
    {
        readonly TrackBar hz = new TrackBar();
        readonly TrackBar vol = new TrackBar();
        readonly Label hzLab = new Label();
        readonly Label volLab = new Label();
        int wave;
        SoundPlayer player;
        public SynthPanel()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Back;
            var top = Ui.TopBar(); top.Height = 120;
            var sine = Ui.Pill("Sine", 80); var sq = Ui.Pill("Square", 80); var saw = Ui.Pill("Saw", 80);
            var play = Ui.Pill("Play", 90); var keep = Ui.Pill("Keep", 90);
            top.Controls.Add(sine); top.Controls.Add(sq); top.Controls.Add(saw);
            top.Controls.Add(play); top.Controls.Add(keep);
            sine.Click += delegate { wave = 0; };
            sq.Click += delegate { wave = 1; };
            saw.Click += delegate { wave = 2; };
            play.Click += delegate { Play(false); };
            keep.Click += delegate { Play(true); };
            hz.Minimum = 110; hz.Maximum = 880; hz.Value = 220; hz.Width = 280; hz.TickFrequency = 110;
            vol.Minimum = 0; vol.Maximum = 100; vol.Value = 40; vol.Width = 180;
            hzLab.AutoSize = true; hzLab.ForeColor = Theme.Text; hzLab.Margin = new Padding(8, 10, 8, 0);
            volLab.AutoSize = true; volLab.ForeColor = Theme.Text; volLab.Margin = new Padding(8, 10, 8, 0);
            hz.ValueChanged += delegate { hzLab.Text = hz.Value + " Hz"; };
            vol.ValueChanged += delegate { volLab.Text = vol.Value + " %"; };
            hzLab.Text = "220 Hz"; volLab.Text = "40 %";
            var row = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 60, BackColor = Theme.Side, Padding = new Padding(12, 8, 8, 0) };
            row.Controls.Add(Ui.Dim("Pitch")); row.Controls.Add(hz); row.Controls.Add(hzLab);
            row.Controls.Add(Ui.Dim("Loudness")); row.Controls.Add(vol); row.Controls.Add(volLab);
            var help = new Label {
                Dock = DockStyle.Fill, ForeColor = Theme.Dim, TextAlign = ContentAlignment.MiddleCenter,
                Text = "Three waves from numbers. Play sounds a short phrase; Keep writes store\\synth.wav"
            };
            Controls.Add(help); Controls.Add(row); Controls.Add(top);
        }
        void Play(bool keep)
        {
            byte[] wav = Wav.Tone(hz.Value, 900, vol.Value / 100.0, wave);
            if (keep)
            {
                Directory.CreateDirectory(TrioPaths.Store);
                File.WriteAllBytes(TrioPaths.StoreFile("synth.wav"), wav);
            }
            if (player != null) { try { player.Stop(); player.Dispose(); } catch { } }
            player = Wav.Player(wav);
            player.Play();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && player != null) player.Dispose();
            base.Dispose(disposing);
        }
    }

    class MixSpecies : SpeciesBase
    {
        public override string Name { get { return "mix"; } }
        public override string Signature { get { return "two lanes of sound, mixed to the speakers"; } }
        public override string[] Extra { get { return new[] {
            "a slider named one — Lane one, from 0 to 100 %, starting at 70",
            "a slider named two — Lane two, from 0 to 100 %, starting at 70",
            "a slider named ha — Pitch A, from 110 to 880 Hz, starting at 220",
            "a slider named hb — Pitch B, from 110 to 880 Hz, starting at 330",
            "both lanes sounding together while play is held"
        }; } }
        public override Control Build() { return new MixPanel(); }
    }

    class MixPanel : UserControl
    {
        readonly TrackBar one = Bar(0, 100, 70);
        readonly TrackBar two = Bar(0, 100, 70);
        readonly TrackBar ha = Bar(110, 880, 220);
        readonly TrackBar hb = Bar(110, 880, 330);
        SoundPlayer player;
        static TrackBar Bar(int a, int b, int v)
        {
            return new TrackBar { Minimum = a, Maximum = b, Value = v, Width = 240, TickFrequency = Math.Max(1, (b - a) / 8) };
        }
        public MixPanel()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Back;
            var top = Ui.TopBar();
            var play = Ui.Pill("Play mix", 110); top.Controls.Add(play);
            play.Click += delegate { Play(); };
            top.Controls.Add(Ui.Dim("Two sine lanes, mixed"));
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(24), BackColor = Theme.Back };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            AddRow(body, 0, "Lane one %", one);
            AddRow(body, 1, "Lane two %", two);
            AddRow(body, 2, "Pitch A Hz", ha);
            AddRow(body, 3, "Pitch B Hz", hb);
            Controls.Add(body); Controls.Add(top); body.BringToFront();
        }
        void AddRow(TableLayoutPanel t, int row, string name, TrackBar bar)
        {
            t.Controls.Add(new Label { Text = name, ForeColor = Theme.Dim, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            t.Controls.Add(bar, 1, row);
        }
        void Play()
        {
            byte[] wav = Wav.Mix(ha.Value, hb.Value, one.Value / 100.0, two.Value / 100.0, 1200);
            if (player != null) { try { player.Stop(); player.Dispose(); } catch { } }
            player = Wav.Player(wav);
            player.Play();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && player != null) player.Dispose();
            base.Dispose(disposing);
        }
    }

    class AnimSpecies : SpeciesBase
    {
        public override string Name { get { return "anim"; } }
        public override string Signature { get { return "a disc traveling the path of its marks"; } }
        public override string[] Extra { get { return new[] {
            "a tap leaving a mark on the path",
            "hand-holds — running the path, resting, sweeping marks empty",
            "the count of marks and the moment, written plainly"
        }; } }
        public override Control Build() { return new AnimPanel(); }
    }

    class AnimPanel : UserControl
    {
        readonly BufferedPanel view = new BufferedPanel();
        readonly List<PointF> marks = new List<PointF>();
        readonly Timer timer = new Timer();
        readonly Label tally = new Label();
        bool running;
        float t;
        public AnimPanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar();
            var run = Ui.Pill("Run", 80); var rest = Ui.Pill("Rest", 80); var sweep = Ui.Pill("Sweep", 80);
            top.Controls.Add(run); top.Controls.Add(rest); top.Controls.Add(sweep);
            tally.AutoSize = true; tally.ForeColor = Theme.Text; tally.Margin = new Padding(12, 12, 0, 0);
            top.Controls.Add(tally);
            top.Controls.Add(Ui.Dim("Click to leave marks — the disc travels them in order"));
            run.Click += delegate { if (marks.Count >= 2) running = true; };
            rest.Click += delegate { running = false; };
            sweep.Click += delegate { marks.Clear(); t = 0; running = false; };
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintPath;
            view.MouseDown += delegate(object s, MouseEventArgs e) { marks.Add(e.Location); view.Invalidate(); };
            timer.Interval = 16;
            timer.Tick += delegate
            {
                if (running && marks.Count >= 2)
                {
                    t += 0.016f * 0.35f;
                    if (t >= marks.Count - 1) t = 0;
                }
                tally.Text = "Marks " + marks.Count + "   ·   t " + t.ToString("0.00");
                view.Invalidate();
            };
            timer.Start();
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        PointF At(float u)
        {
            if (marks.Count == 0) return PointF.Empty;
            if (marks.Count == 1) return marks[0];
            int i = Math.Max(0, Math.Min(marks.Count - 2, (int)Math.Floor(u)));
            float f = u - i;
            return new PointF(marks[i].X + (marks[i + 1].X - marks[i].X) * f, marks[i].Y + (marks[i + 1].Y - marks[i].Y) * f);
        }
        void PaintPath(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Theme.Back);
            if (marks.Count > 1)
                using (var p = new Pen(Theme.Line, 2f)) g.DrawLines(p, marks.ToArray());
            using (var b = new SolidBrush(Theme.Faint))
                foreach (var m in marks) g.FillEllipse(b, m.X - 5, m.Y - 5, 10, 10);
            if (marks.Count > 0)
            {
                PointF p = At(t);
                using (var gold = new SolidBrush(Cals.Colors[3]))
                    g.FillEllipse(gold, p.X - 14, p.Y - 14, 28, 28);
            }
        }
    }

    class ComposeSpecies : SpeciesBase
    {
        public override string Name { get { return "compose"; } }
        public override string Signature { get { return "layers of picture and words, playing as one"; } }
        public override string[] Extra { get { return new[] {
            "a rounded tile of midnight, filling the frame",
            "words living on the frame, sliding as time runs",
            "a disc of gold traveling across the frame",
            "hand-holds — running, resting, and the words themselves"
        }; } }
        public override Control Build() { return new ComposePanel(); }
    }

    class ComposePanel : UserControl
    {
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        readonly TextBox words = new TextBox();
        bool running;
        float t;
        public ComposePanel()
        {
            Dock = DockStyle.Fill;
            var top = Ui.TopBar(); top.Height = 52;
            var run = Ui.Pill("Run", 80); var rest = Ui.Pill("Rest", 80);
            top.Controls.Add(run); top.Controls.Add(rest);
            words.Width = 360; words.Margin = new Padding(12, 10, 4, 4);
            words.BackColor = Theme.Pill; words.ForeColor = Theme.Text; words.BorderStyle = BorderStyle.FixedSingle;
            words.Text = "Trio — the field settles";
            top.Controls.Add(Ui.Dim("Title")); top.Controls.Add(words);
            run.Click += delegate { running = true; };
            rest.Click += delegate { running = false; };
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += PaintFrame;
            timer.Interval = 16;
            timer.Tick += delegate { if (running) t += 0.016f; view.Invalidate(); };
            timer.Start();
            Disposed += delegate { timer.Stop(); timer.Dispose(); };
        }
        void PaintFrame(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(26, 26, 34));
            int w = view.Width, h = view.Height;
            float u = (float)(0.5 + 0.45 * Math.Sin(t * 1.4));
            using (var gold = new SolidBrush(Cals.Colors[3]))
                g.FillEllipse(gold, u * (w - 48), h * 0.38f, 48, 48);
            using (var f = new Font("Segoe UI Semibold", 28f))
            {
                float x = w * 0.1f + (float)Math.Sin(t * 0.8) * 40;
                TextRenderer.DrawText(g, words.Text, f, new Point((int)x, (int)(h * 0.62)), Theme.Text, TextFormatFlags.NoPadding);
            }
        }
    }
}
