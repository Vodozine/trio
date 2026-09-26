using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Trio
{
    // Exact clause vocabulary: unsupported additions remain unheld.
    class MatterSpec
    {
        public const string Bed = "a bed of a hundred thousand grains — empty air until poured into";
        public const string Sand = "sand falling and piling in heaps, resting at its own angle";
        public const string Water = "water falling, slipping sideways, finding its level";
        public const string Stone = "stone standing where placed, unmoved by anything";
        public const string Pour = "the chosen matter pouring where the hand presses";
        public const string Choose = "hand-holds choosing the matter — sand, water, stone, or air to erase";
        public const string Clear = "a hand-hold sweeping the bed empty";
        public bool HasSand, HasWater, HasStone, HasPour, HasChoose, HasClear;
        public int Width = 400, Height = 250, Radius = 6;
        static string Clause(Intention it) { return it.That.Trim().ToLowerInvariant(); }
        static bool Local(Intention it) { return !it.There.Trim().StartsWith("outside", StringComparison.OrdinalIgnoreCase); }
        public static MatterSpec Read(List<Intention> field)
        {
            MatterSpec spec = null;
            foreach (var it in field) if (Local(it) && Clause(it) == Bed) spec = new MatterSpec();
            if (spec == null) return null;
            foreach (var it in field)
            {
                if (!Local(it)) continue;
                string s = Clause(it);
                spec.HasSand |= s == Sand; spec.HasWater |= s == Water; spec.HasStone |= s == Stone;
                spec.HasPour |= s == Pour; spec.HasChoose |= s == Choose; spec.HasClear |= s == Clear;
                var m = Regex.Match(s, @"^a round brush of radius ([1-9]|1[0-9]|20) grains$");
                if (m.Success) spec.Radius = int.Parse(m.Groups[1].Value);
            }
            return spec;
        }
        public bool Holds(Intention it)
        {
            string s = Clause(it);
            return Local(it) && (s == Bed || s == Sand || s == Water || s == Stone || s == Pour || s == Clear ||
                (s == Choose && HasSand && HasWater && HasStone) || Regex.IsMatch(s, @"^a round brush of radius ([1-9]|1[0-9]|20) grains$"));
        }
    }

    // Closed cellular bed: moves are swaps, so settling cannot create or lose matter.
    class MatterBed
    {
        public readonly int Width, Height;
        public readonly byte[] Cells; // 0 air, 1 sand, 2 water, 3 stone
        readonly int[] touched;
        readonly Random random;
        int tick;
        public MatterBed(int w, int h, int seed)
        { Width = w; Height = h; Cells = new byte[w*h]; touched = new int[w*h]; random = new Random(seed); }
        public void Clear() { Array.Clear(Cells, 0, Cells.Length); }
        public int Count(byte material) { int n = 0; foreach (byte c in Cells) if (c == material) n++; return n; }
        public void Paint(int cx, int cy, int radius, byte material)
        {
            for (int y = Math.Max(0, cy-radius); y <= Math.Min(Height-1, cy+radius); y++)
                for (int x = Math.Max(0, cx-radius); x <= Math.Min(Width-1, cx+radius); x++)
                    if ((x-cx)*(x-cx)+(y-cy)*(y-cy) <= radius*radius && (material == 0 || Cells[y*Width+x] == 0))
                        Cells[y*Width+x] = material;
        }
        bool Move(int from, int x, int y, byte material)
        {
            if (x < 0 || x >= Width || y < 0 || y >= Height) return false;
            int to = y*Width+x;
            if (Cells[to] != 0 && !(material == 1 && Cells[to] == 2 && touched[to] != tick)) return false;
            Cells[from] = Cells[to]; Cells[to] = material;
            touched[from] = touched[to] = tick;
            return true;
        }
        public void Step()
        {
            if (tick == int.MaxValue) { Array.Clear(touched, 0, touched.Length); tick = 0; }
            tick++;
            for (int y = Height-1; y >= 0; y--)
            {
                bool forward = random.Next(2) == 0;
                for (int k = 0; k < Width; k++)
                {
                    int x = forward ? k : Width-1-k, i = y*Width+x;
                    byte c = Cells[i];
                    if ((c != 1 && c != 2) || touched[i] == tick) continue;
                    int d = random.Next(2) == 0 ? -1 : 1;
                    if (Move(i,x,y+1,c) || Move(i,x+d,y+1,c) || Move(i,x-d,y+1,c)) continue;
                    if (c == 2 && !Move(i,x+d,y,c)) Move(i,x-d,y,c);
                }
            }
        }
    }

    class MatterPanel : UserControl
    {
        readonly MatterSpec spec;
        readonly MatterBed bed;
        readonly BufferedPanel view = new BufferedPanel();
        readonly Timer timer = new Timer();
        readonly Bitmap bitmap;
        readonly int[] pixels;
        readonly Label counts = new Label();
        readonly List<Button> choices = new List<Button>();
        readonly Color[] colors = { Theme.Back, Color.FromArgb(232,190,104), Color.FromArgb(70,158,226), Color.FromArgb(142,149,165) };
        byte selected = 1;
        bool pouring, erasing, paused;
        Point hand, previous;
        Rectangle viewport;
        int frames;
        public MatterPanel(MatterSpec configuration)
        {
            spec = configuration; bed = new MatterBed(spec.Width,spec.Height,173);
            bitmap = new Bitmap(bed.Width,bed.Height,PixelFormat.Format32bppArgb); pixels = new int[bed.Cells.Length];
            Dock = DockStyle.Fill;
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 90, Padding = new Padding(12,8,8,0), BackColor = Theme.Side };
            if (!spec.HasSand) selected = spec.HasWater ? (byte)2 : spec.HasStone ? (byte)3 : (byte)0;
            string[] names = { "Air / erase", "Sand", "Water", "Stone" };
            if (spec.HasChoose && spec.HasSand && spec.HasWater && spec.HasStone)
                foreach (byte m in new byte[] {1,2,3,0})
                {
                    byte material = m;
                    Button b = ButtonFor(names[m]); b.Tag = m; choices.Add(b); top.Controls.Add(b);
                    b.Click += delegate { selected = material; SelectColor(); };
                }
            Button pause = ButtonFor("Pause"); top.Controls.Add(pause);
            pause.Click += delegate { paused = !paused; pause.Text = paused ? "Resume" : "Pause"; };
            if (spec.HasClear) { Button clear = ButtonFor("Clear"); top.Controls.Add(clear); clear.Click += delegate { bed.Clear(); Render(); }; }
            counts.AutoSize = true; counts.Margin = new Padding(12,10,0,0); counts.ForeColor = Theme.Text; top.Controls.Add(counts);
            var help = new Label { AutoSize = true, ForeColor = Theme.Dim, Text = "Hold / drag to pour  ·  Right-drag erases  ·  Wheel changes brush  ·  Closed edges  ·  Grid water, no pressure or waves" };
            top.SetFlowBreak(counts,true); top.Controls.Add(help);
            Controls.Add(view); Controls.Add(top); view.Dock = DockStyle.Fill; view.BringToFront();
            view.Paint += delegate(object sender, PaintEventArgs e) {
                float scale = Math.Min((view.Width-24f)/bed.Width,(view.Height-24f)/bed.Height);
                if (scale <= 0) return;
                viewport = new Rectangle((view.Width-(int)(bed.Width*scale))/2,(view.Height-(int)(bed.Height*scale))/2,(int)(bed.Width*scale),(int)(bed.Height*scale));
                e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor; e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
                e.Graphics.DrawImage(bitmap,viewport); e.Graphics.DrawRectangle(Pens.DimGray,viewport);
            };
            view.MouseDown += delegate(object sender, MouseEventArgs e) {
                if (!spec.HasPour || !viewport.Contains(e.Location) || (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right)) return;
                view.Focus(); pouring = true; erasing = e.Button == MouseButtons.Right; hand = previous = e.Location; view.Capture = true; PourLine(); Render();
            };
            view.MouseMove += delegate(object sender, MouseEventArgs e) { hand = e.Location; if (pouring) { PourLine(); Render(); } };
            view.MouseUp += delegate { pouring = false; view.Capture = false; };
            view.MouseCaptureChanged += delegate { if (!view.Capture) pouring = false; };
            view.MouseWheel += delegate(object sender, MouseEventArgs e) { spec.Radius = Math.Max(1,Math.Min(20,spec.Radius+Math.Sign(e.Delta))); Render(); };
            timer.Interval = 16;
            timer.Tick += delegate { if (pouring) PourLine(); if (!paused) { bed.Step(); bed.Step(); } Render(); };
            SelectColor(); Render(); timer.Start();
        }
        Button ButtonFor(string text) { return new Button { Text = text, Width = 94, Height = 32, FlatStyle = FlatStyle.Flat, BackColor = Theme.Pill, ForeColor = Theme.Text }; }
        void SelectColor() { foreach (Button b in choices) b.BackColor = (byte)b.Tag == selected ? Theme.PurpleDk : Theme.Pill; }
        void PourLine()
        {
            int steps = Math.Max(1,Math.Max(Math.Abs(hand.X-previous.X),Math.Abs(hand.Y-previous.Y)));
            for (int k=0; k<=steps; k++)
            {
                Point p = new Point(previous.X+(hand.X-previous.X)*k/steps,previous.Y+(hand.Y-previous.Y)*k/steps);
                if (viewport.Contains(p)) bed.Paint((p.X-viewport.X)*bed.Width/viewport.Width,(p.Y-viewport.Y)*bed.Height/viewport.Height,spec.Radius,erasing ? (byte)0 : selected);
            }
            previous = hand;
        }
        void Render()
        {
            int[] palette = new int[4]; for (int c=0;c<4;c++) palette[c] = colors[c].ToArgb();
            for (int i=0;i<pixels.Length;i++) pixels[i] = palette[bed.Cells[i]];
            var data = bitmap.LockBits(new Rectangle(0,0,bed.Width,bed.Height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try { Marshal.Copy(pixels,0,data.Scan0,pixels.Length); } finally { bitmap.UnlockBits(data); }
            if (frames++ % 10 == 0) counts.Text = string.Format("Sand {0:N0}   Water {1:N0}   Brush {2}",bed.Count(1),bed.Count(2),spec.Radius);
            view.Invalidate();
        }
        protected override void Dispose(bool disposing)
        { if (disposing) { timer.Stop(); timer.Dispose(); bitmap.Dispose(); } base.Dispose(disposing); }
    }
}
