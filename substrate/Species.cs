// Species host — take-out door for fields the original substrate does not hold.
// Program.Main asks SpeciesHost.Read; a match is hosted here, SubstrateForm is untouched.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Media;
using System.Text;
using System.Windows.Forms;

namespace Trio
{
    interface ISpecies
    {
        string Name { get; }
        bool Claims(List<Intention> field);
        bool Holds(Intention it);
        Control Build();
    }

    abstract class SpeciesBase : ISpecies
    {
        public abstract string Name { get; }
        public abstract string Signature { get; }
        public abstract string[] Extra { get; }
        public abstract Control Build();

        public bool Claims(List<Intention> field)
        {
            foreach (var it in field)
                if (!Outside(it) && Match(it, Signature)) return true;
            return false;
        }

        public bool Holds(Intention it)
        {
            if (Outside(it)) return false;
            if (Match(it, Signature)) return true;
            foreach (string c in Extra) if (Match(it, c)) return true;
            return false;
        }

        public static bool Outside(Intention it)
        {
            return it.There.Trim().StartsWith("outside", StringComparison.OrdinalIgnoreCase);
        }

        public static bool Match(Intention it, string clause)
        {
            return string.Equals(it.That.Trim(), clause, StringComparison.OrdinalIgnoreCase);
        }

        public static string Clause(Intention it) { return it.That.Trim().ToLowerInvariant(); }
    }

    static class SpeciesHost
    {
        static readonly ISpecies[] All = {
            new PongSpecies(), new BreakoutSpecies(), new PlatformSpecies(),
            new DefenseSpecies(), new LifeSpecies(),
            new EditorSpecies(), new BoardSpecies(), new SheetSpecies(),
            new FilesSpecies(), new DeskSpecies(),
            new DrawSpecies(), new SynthSpecies(), new MixSpecies(),
            new AnimSpecies(), new ComposeSpecies(),
            new OrbitSpecies(), new WavesSpecies(), new HeatSpecies(),
            new EcoSpecies(), new SpringSpecies()
        };

        public static ISpecies Read(List<Intention> field)
        { return Read(field, FieldParser.SourcePath(field)); }

        public static ISpecies Read(List<Intention> field, string sourcePath)
        {
            // Windows first: an editor field holds windows, a clip, a ship and the frame it shows.
            if (field.Exists(WindowSpec.Claims) || field.Exists(FrameSpec.Claims)) return new WindowSpecies(field);
            if (HarbourSpecies.IsHarbour(field)) return new HarbourSpecies(field);
            if (CutSpecies.IsCut(field)) return new CutSpecies(field, sourcePath);
            if (BrowserSpecies.IsBrowser(field)) return new BrowserSpecies(field);
            if (BindingsSpecies.IsBindings(field)) return new BindingsSpecies(field);
            foreach (var s in All) if (s.Claims(field)) return s;
            return null;
        }
    }

    static class TrioPaths
    {
        public static string BaseDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        // A proof may stand trio in a scratch place for a moment, so it never touches the real store.
        [ThreadStatic] static string storeAt, fieldsAt;
        public static string Store { get { return storeAt ?? Path.Combine(BaseDir, "store"); } }
        public static string Fields { get { return fieldsAt ?? Path.Combine(BaseDir, "fields"); } }
        public static IDisposable StandIn(string store, string fields)
        {
            string oldStore = storeAt, oldFields = fieldsAt;
            storeAt = store; fieldsAt = fields;
            return new Restore(delegate { storeAt = oldStore; fieldsAt = oldFields; });
        }
        sealed class Restore : IDisposable
        {
            readonly Action undo; public Restore(Action undo) { this.undo = undo; }
            public void Dispose() { undo(); }
        }
        public static string StoreFile(string name) { return Path.Combine(Store, name); }
    }

    static class Ui
    {
        public static Button Pill(string text, int w)
        {
            return new Button {
                Text = text, Width = w, Height = 32, FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Pill, ForeColor = Theme.Text, Margin = new Padding(4, 6, 4, 6)
            };
        }

        public static Label Dim(string text)
        {
            return new Label { AutoSize = true, ForeColor = Theme.Dim, Text = text, Margin = new Padding(8, 12, 4, 0) };
        }

        public static FlowLayoutPanel TopBar()
        {
            return new FlowLayoutPanel {
                Dock = DockStyle.Top, Height = 48, Padding = new Padding(8, 4, 8, 0), BackColor = Theme.Side
            };
        }

        public static GraphicsPath Rounded(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2f;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillPill(Graphics g, Rectangle r, Color fill, Color edge, float rad)
        {
            using (var path = Rounded(new RectangleF(r.X, r.Y, r.Width, r.Height), rad))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (edge != Color.Empty)
                    using (var p = new Pen(edge)) g.DrawPath(p, path);
            }
        }

        public static void Center(Graphics g, string s, Font f, Color c, Rectangle r)
        {
            TextRenderer.DrawText(g, s, f, r, c,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    static class Wav
    {
        public static byte[] Tone(int hz, int ms, double vol, int wave)
        {
            int rate = 22050;
            int n = Math.Max(1, rate * ms / 1000);
            var data = new short[n];
            double amp = 8000.0 * Math.Max(0, Math.Min(1, vol));
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                double p = t * hz;
                double s = 0;
                if (wave == 0) s = Math.Sin(2 * Math.PI * p);
                else if (wave == 1) s = ((p - Math.Floor(p)) < 0.5) ? 1 : -1;
                else s = 2 * (p - Math.Floor(p)) - 1;
                double fade = 1;
                if (i < 400) fade = i / 400.0;
                if (i > n - 400) fade = (n - i) / 400.0;
                data[i] = (short)(amp * s * fade);
            }
            return Wrap(data, rate);
        }

        public static byte[] Mix(int hzA, int hzB, double volA, double volB, int ms)
        {
            int rate = 22050;
            int n = Math.Max(1, rate * ms / 1000);
            var data = new short[n];
            double a = 5000.0 * Math.Max(0, Math.Min(1, volA));
            double b = 5000.0 * Math.Max(0, Math.Min(1, volB));
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                double fade = 1;
                if (i < 400) fade = i / 400.0;
                if (i > n - 400) fade = (n - i) / 400.0;
                data[i] = (short)((a * Math.Sin(2 * Math.PI * hzA * t) + b * Math.Sin(2 * Math.PI * hzB * t)) * fade);
            }
            return Wrap(data, rate);
        }

        static byte[] Wrap(short[] samples, int rate)
        {
            int dataBytes = samples.Length * 2;
            var ms = new MemoryStream();
            var bw = new BinaryWriter(ms);
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataBytes);
            bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            bw.Write(16); bw.Write((short)1); bw.Write((short)1);
            bw.Write(rate); bw.Write(rate * 2); bw.Write((short)2); bw.Write((short)16);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataBytes);
            foreach (short s in samples) bw.Write(s);
            bw.Flush();
            return ms.ToArray();
        }

        public static SoundPlayer Player(byte[] wav)
        {
            var p = new SoundPlayer(new MemoryStream(wav));
            p.Load();
            return p;
        }
    }

    class SpeciesForm : Form
    {
        public string Strip = ""; public int Unheld;   // the honesty strip, for --check
        public SpeciesForm(List<Intention> field, ISpecies species)
        {
            var windowSpecies=species as WindowSpecies;
            if(windowSpecies!=null) windowSpecies.Prepare();
            Text = "Trio — " + FieldParser.NameOf(field);
            try
            {
                string face = Path.Combine(TrioPaths.BaseDir, "store\\icon.ico");
                if (File.Exists(face)) Icon = new Icon(face);
            }
            catch { }
            BackColor = Theme.Back; ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 10f);
            ClientSize = new Size(1180, 740);
            MinimumSize = new Size(940, 620);
            KeyPreview = true;

            var unheld = new List<Intention>();
            var outside = new List<Intention>();
            foreach (var it in field)
            {
                if (SpeciesBase.Outside(it)) { it.Outside = true; outside.Add(it); continue; }
                it.Held = species.Holds(it);
                if (!it.Held) unheld.Add(it);
            }

            var status = new Label();
            status.Dock = DockStyle.Bottom; status.Height = 24;
            status.BackColor = Theme.StatusBg; status.ForeColor = Theme.Faint;
            status.Font = new Font("Segoe UI", 8.25f);
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Padding = new Padding(10, 0, 0, 0);
            var proofs = Proofs.CheckSpecies(field, species);
            int holdable = field.Count - outside.Count;
            var sb = new StringBuilder();
            sb.Append(string.Format("{0} of {1} intentions held  ·  {2}", holdable - unheld.Count, holdable, species.Name));
            string proofSeg = proofs.StripSegment();
            if (proofSeg.Length > 0) sb.Append("  ·  ").Append(proofSeg);
            foreach (var it in outside)
                sb.Append("  ·  outside, not ours to hold: “" + it.ShortName() + "”");
            if (unheld.Count > 0)
            {
                var names = new List<string>();
                var cut = species as CutSpecies;
                var browser = species as BrowserSpecies;
                bool anyNoNoun = false;
                foreach (var it in unheld)
                {
                    string w = cut != null && cut.Prose != null ? cut.Prose.Why(it)
                             : (browser != null ? browser.Why(it) : windowSpecies!=null ? windowSpecies.Why(it) : null);
                    names.Add("“" + it.ShortName() + "”" + (w != null ? " (" + w + ")" : ""));
                    if (w != null && w.StartsWith("no noun begins with")) anyNoNoun = true;
                }
                sb.Append("  ·  not holdable by this substrate: " + string.Join(", ", names.ToArray()));
                if (anyNoNoun) sb.Append("  ·  " + Clause.HeldNouns(browser != null ? BrowserWords.Nouns : CutWords.Nouns));
            }
            sb.Append("  ·  " + Machine.Line());                // the outermost place, said last
            status.Text = sb.ToString();
            Strip = status.Text; Unheld = unheld.Count;
            if (species is CutSpecies && ((CutSpecies)species).Prose == null)
                status.Text = "cut composition loaded — see Checks for model and named promises; loading is not output verification.";

            Control body = species.Build();
            body.Dock = DockStyle.Fill;
            Controls.Add(body);
            Controls.Add(status);
            body.BringToFront();
        }
    }
}
