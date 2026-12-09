// Trio substrate — first Windows port of the settling engine.
// Reads a field of intentions (there / that / result) and holds them true
// against what Windows rents us: a window as the workspace, a folder as the
// store, the mouse as the hand. Intentions this port cannot hold are reported
// honestly in the status strip, never silently dropped. An intention whose
// place is outside is witnessed, never held.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Trio
{
    class Intention
    {
        public string There = "";
        public string That = "";
        public string Result = "";
        public bool Held = false;
        public bool Outside = false;

        public string ShortName()
        {
            string r = Result;
            int dash = r.IndexOf('—');
            if (dash < 0) dash = r.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0) r = r.Substring(0, dash);
            r = r.Trim();
            if (r.Length == 0) r = There.Trim();
            return r;
        }
    }

    static class FieldParser
    {
        public static string FieldName = "field";
        sealed class Source { public string Path, Name; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<Intention>, Source> Sources =
            new System.Runtime.CompilerServices.ConditionalWeakTable<List<Intention>, Source>();
        public static string SourcePath(List<Intention> field) { Source source; return Sources.TryGetValue(field, out source) ? source.Path : null; }
        public static string NameOf(List<Intention> field) { Source source; return Sources.TryGetValue(field, out source) ? source.Name : "field"; }

        public static List<Intention> Parse(string path)
        {
            path = Path.GetFullPath(path);
            var field = ParseLines(File.ReadAllLines(path), path);
            FieldName = NameOf(field);
            return field;
        }

        // The same reading, of lines not yet on disk (a field about to be frozen, read back first).
        public static List<Intention> ParseLines(IEnumerable<string> lines, string path)
        {
            string fieldName = "field";
            var field = new List<Intention>();
            Intention cur = null;
            bool inWhere = false;
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                // where sections (named places, cut fields) are not clause text
                // for any species; CutField.Load reads them with full fidelity.
                if (line.Equals("end where", StringComparison.OrdinalIgnoreCase)) { inWhere = false; continue; }
                if (line.Equals("where:", StringComparison.OrdinalIgnoreCase)
                    || line.Equals("where global:", StringComparison.OrdinalIgnoreCase)) { inWhere = true; continue; }
                if (inWhere) continue;
                if (line.StartsWith("field:", StringComparison.OrdinalIgnoreCase))
                    fieldName = line.Substring(6).Trim();
                else if (line.StartsWith("there:", StringComparison.OrdinalIgnoreCase))
                {
                    cur = new Intention();
                    cur.There = line.Substring(6).Trim();
                    field.Add(cur);
                }
                else if (line.StartsWith("that:", StringComparison.OrdinalIgnoreCase))
                { if (cur != null) cur.That = line.Substring(5).Trim(); }
                else if (line.StartsWith("result:", StringComparison.OrdinalIgnoreCase))
                { if (cur != null) cur.Result = line.Substring(7).Trim(); }
                else if (cur != null)
                {
                    if (cur.Result.Length > 0) cur.Result += " " + line;
                    else if (cur.That.Length > 0) cur.That += " " + line;
                    else cur.There += " " + line;
                }
            }
            Sources.Add(field, new Source { Path = path, Name = fieldName });
            return field;
        }
    }

    static class Theme
    {
        public static readonly Color Back      = Color.FromArgb(20, 20, 32);
        public static readonly Color Side      = Color.FromArgb(25, 25, 39);
        public static readonly Color StatusBg  = Color.FromArgb(17, 17, 28);
        public static readonly Color Pill      = Color.FromArgb(34, 34, 56);
        public static readonly Color PillEdge  = Color.FromArgb(52, 52, 78);
        public static readonly Color Line      = Color.FromArgb(38, 38, 58);
        public static readonly Color Text      = Color.FromArgb(230, 230, 240);
        public static readonly Color Dim       = Color.FromArgb(134, 134, 158);
        public static readonly Color Faint     = Color.FromArgb(90, 90, 112);
        public static readonly Color Purple    = Color.FromArgb(167, 139, 250);
        public static readonly Color PurpleDk  = Color.FromArgb(124, 92, 196);
        public static readonly Color Pink      = Color.FromArgb(236, 106, 156);
        public static readonly Color PinkDeep  = Color.FromArgb(232, 84, 127);
        public static readonly Color Coral     = Color.FromArgb(224, 90, 109);
        public static readonly Color TodayFill = Color.FromArgb(29, 26, 49);
        public static readonly Color TodayEdge = Color.FromArgb(75, 59, 118);
        public static readonly Color Toggle    = Color.FromArgb(82, 174, 221);
        public static readonly Color GhostGrn  = Color.FromArgb(62, 142, 90);
    }

    static class Cals
    {
        public static readonly string[] Names = { "Coral", "Purple", "Teal", "Gold", "Pink", "Blue" };
        public static readonly Color[] Colors = {
            Color.FromArgb(242, 125, 114),
            Color.FromArgb(167, 139, 250),
            Color.FromArgb(79, 209, 197),
            Color.FromArgb(232, 180, 74),
            Color.FromArgb(236, 106, 156),
            Color.FromArgb(106, 155, 245)
        };
        public static int IndexOf(string name)
        {
            for (int i = 0; i < Names.Length; i++)
                if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return 1;
        }
    }

    class NoteEntry
    {
        public string Text;
        public int Cal;
        public NoteEntry(string t, int c) { Text = t; Cal = c; }
    }

    // ---- generic instrument primitives: expressions, sliders, maps ----

    static class Expr
    {
        public static Func<Dictionary<string, double>, double> Parse(string s)
        {
            int p = 0;
            return Sum(s, ref p);
        }

        static void Ws(string s, ref int p) { while (p < s.Length && char.IsWhiteSpace(s[p])) p++; }

        static Func<Dictionary<string, double>, double> Sum(string s, ref int p)
        {
            var left = Term(s, ref p);
            while (true)
            {
                Ws(s, ref p);
                if (p < s.Length && (s[p] == '+' || s[p] == '-'))
                {
                    char op = s[p]; p++;
                    var l = left; var r = Term(s, ref p);
                    if (op == '+') left = delegate(Dictionary<string, double> v) { return l(v) + r(v); };
                    else left = delegate(Dictionary<string, double> v) { return l(v) - r(v); };
                }
                else return left;
            }
        }

        static Func<Dictionary<string, double>, double> Term(string s, ref int p)
        {
            var left = Factor(s, ref p);
            while (true)
            {
                Ws(s, ref p);
                if (p < s.Length && (s[p] == '*' || s[p] == '/'))
                {
                    char op = s[p]; p++;
                    var l = left; var r = Factor(s, ref p);
                    if (op == '*') left = delegate(Dictionary<string, double> v) { return l(v) * r(v); };
                    else left = delegate(Dictionary<string, double> v) { return l(v) / r(v); };
                }
                else return left;
            }
        }

        static Func<Dictionary<string, double>, double> Factor(string s, ref int p)
        {
            var b = Unary(s, ref p);
            Ws(s, ref p);
            if (p < s.Length && s[p] == '^')
            {
                p++;
                var e = Factor(s, ref p);
                var bb = b;
                return delegate(Dictionary<string, double> v) { return Math.Pow(bb(v), e(v)); };
            }
            return b;
        }

        static Func<Dictionary<string, double>, double> Unary(string s, ref int p)
        {
            Ws(s, ref p);
            if (p < s.Length && s[p] == '-')
            {
                p++;
                var e = Unary(s, ref p);
                return delegate(Dictionary<string, double> v) { return -e(v); };
            }
            return Primary(s, ref p);
        }

        static Func<Dictionary<string, double>, double> Primary(string s, ref int p)
        {
            Ws(s, ref p);
            if (p >= s.Length) return delegate { return 0.0; };
            char c = s[p];
            if (c == '(')
            {
                p++;
                var e = Sum(s, ref p);
                Ws(s, ref p);
                if (p < s.Length && s[p] == ')') p++;
                return e;
            }
            if (char.IsDigit(c) || c == '.')
            {
                int st = p;
                while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.')) p++;
                double num = double.Parse(s.Substring(st, p - st), CultureInfo.InvariantCulture);
                return delegate { return num; };
            }
            if (char.IsLetter(c))
            {
                int st = p;
                while (p < s.Length && (char.IsLetterOrDigit(s[p]) || s[p] == '_')) p++;
                string name = s.Substring(st, p - st).ToLowerInvariant();
                Ws(s, ref p);
                if (p < s.Length && s[p] == '(')
                {
                    p++;
                    var arg = Sum(s, ref p);
                    Ws(s, ref p);
                    if (p < s.Length && s[p] == ')') p++;
                    if (name == "exp") return delegate(Dictionary<string, double> v) { return Math.Exp(arg(v)); };
                    if (name == "ln" || name == "log") return delegate(Dictionary<string, double> v) { return Math.Log(arg(v)); };
                    if (name == "sqrt") return delegate(Dictionary<string, double> v) { return Math.Sqrt(arg(v)); };
                    if (name == "abs") return delegate(Dictionary<string, double> v) { return Math.Abs(arg(v)); };
                    return delegate { return 0.0; };
                }
                return delegate(Dictionary<string, double> v)
                {
                    double val;
                    return v.TryGetValue(name, out val) ? val : 0.0;
                };
            }
            p++;
            return delegate { return 0.0; };
        }
    }

    class SliderSpec
    {
        public string Name, Label, Unit;
        public double Min, Max, Value;
        public Rectangle Track;
    }

    class ShaperSpec
    {
        public string Name, Unit;
        public Func<Dictionary<string, double>, double> F;
    }

    class MapZone { public Color Color; public double UpTo; }

    class MapSpec
    {
        public string Shaper;
        public string XVar; public double X0, X1;
        public string YVar; public double Y0, Y1;
        public string FollowVar, FollowRef;
        public List<MapZone> Zones = new List<MapZone>();
        public Color Beyond;
    }

    // ---- generic world primitives: bodies, gravity, the flinging hand ----

    class GBody
    {
        public float X, Y, W, H;      // center and size
        public float VX, VY;
        public bool Static;
        public int Kind;              // 0 block, 1 creature, 2 bird
        public float Mass;
        public GBody(float x, float y, float w, float h, bool st, int kind)
        {
            X = x; Y = y; W = w; H = h; Static = st; Kind = kind;
            Mass = kind == 2 ? 2.6f : (kind == 1 ? 0.7f : 1.0f);
        }
    }

    static class Words
    {
        public static int Num(string w)
        {
            switch (w.ToLowerInvariant())
            {
                case "one": return 1;
                case "two": return 2;
                case "three": return 3;
                case "four": return 4;
                case "five": return 5;
                case "six": return 6;
                default:
                    int n;
                    return int.TryParse(w, out n) ? n : 0;
            }
        }
    }

    // ---- generic drawing primitives: shapes on a canvas of one hundred ----

    class ShapeSpec
    {
        public int Kind;              // 0 tile, 1 bar, 2 disc, 3 wedge, 4 stroke
        public Color Color;
        public float X1, Y1, X2, Y2;  // disc: X1,Y1 center, X2 span
        public float X3, Y3;          // wedge: third corner
        public float Radius = -1;    // -1 preserves the original tile/bar defaults
        public float Strength = 1;
        public Color Wash;
        public bool WashDown, Modified;
        public string Name, Above;
        public Intention Intention;
        public PointF[] Points;
        public float Width, Speed;
        public bool Closed;
        public string Travel;
        public ShapeSpec TravelPath;
        public Color Halo;            // Empty = no halo
        public float HaloExtent;      // outward reach in canvas hundredths
        public float HaloStrength;    // peak strength in percent, independent of Strength
    }

    static class Inks
    {
        public static Color Of(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "midnight": return Color.FromArgb(26, 26, 34);
                case "purple": return Color.FromArgb(167, 139, 250);
                case "gold": return Color.FromArgb(232, 180, 74);
                case "teal": return Color.FromArgb(79, 209, 197);
                case "coral": return Color.FromArgb(242, 125, 114);
                case "pink": return Color.FromArgb(236, 106, 156);
                case "blue": return Color.FromArgb(106, 155, 245);
                case "white": return Color.White;
                case "black": return Color.FromArgb(16, 16, 20);
                default: return ZoneColors.Of(name);
            }
        }
    }

    // ---- generic tape primitives: capture and playback via the winmm border ----

    static class Mci
    {
        [DllImport("winmm.dll", CharSet = CharSet.Auto)]
        static extern int mciSendString(string cmd, StringBuilder ret, int retLen, IntPtr cb);
        [DllImport("winmm.dll", CharSet = CharSet.Auto)]
        static extern bool mciGetErrorString(int code, StringBuilder text, int len);

        public static int Send(string cmd) { return mciSendString(cmd, null, 0, IntPtr.Zero); }

        public static string Query(string cmd)
        {
            var sb = new StringBuilder(128);
            mciSendString(cmd, sb, 128, IntPtr.Zero);
            return sb.ToString();
        }

        public static string Err(int code)
        {
            var sb = new StringBuilder(256);
            mciGetErrorString(code, sb, 256);
            return sb.ToString();
        }
    }

    static class ZoneColors
    {
        public static Color Of(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "blue": return Color.FromArgb(43, 127, 184);
                case "teal": return Color.FromArgb(35, 166, 154);
                case "green": return Color.FromArgb(119, 181, 76);
                case "yellow": return Color.FromArgb(240, 194, 47);
                case "red": return Color.FromArgb(214, 74, 60);
                case "purple": return Color.FromArgb(167, 139, 250);
                case "gray": case "grey": return Color.FromArgb(120, 120, 130);
                default: return Color.FromArgb(90, 90, 112);
            }
        }
    }

    class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.UserPaint
                   | ControlStyles.ResizeRedraw, true);
        }
    }

    class NoteDialog : Form
    {
        private TextBox box;
        public string NoteText { get { return box.Text.Trim(); } }

        public NoteDialog(string title, Color accent)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(380, 96);
            BackColor = Theme.Side; ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 10f);

            box = new TextBox();
            box.Bounds = new Rectangle(14, 14, 352, 26);
            box.BackColor = Theme.Pill; box.ForeColor = Theme.Text;
            box.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(box);

            var ok = new Button();
            ok.Text = "Hold"; ok.DialogResult = DialogResult.OK;
            ok.Bounds = new Rectangle(202, 54, 78, 30);
            ok.FlatStyle = FlatStyle.Flat;
            ok.FlatAppearance.BorderColor = accent;
            ok.BackColor = Theme.Pill; ok.ForeColor = Theme.Text;
            Controls.Add(ok);

            var cancel = new Button();
            cancel.Text = "Release"; cancel.DialogResult = DialogResult.Cancel;
            cancel.Bounds = new Rectangle(288, 54, 78, 30);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.FlatAppearance.BorderColor = Theme.PillEdge;
            cancel.BackColor = Theme.Pill; cancel.ForeColor = Theme.Dim;
            Controls.Add(cancel);

            AcceptButton = ok; CancelButton = cancel;
        }
    }

    class SubstrateForm : Form
    {
        private List<Intention> field;
        private List<Intention> unheld = new List<Intention>();
        private List<Intention> outsideOnes = new List<Intention>();
        private Dictionary<Intention, string> why = new Dictionary<Intention, string>();

        private bool holdGrid, holdToday, sundayFirst, holdHeading, holdReturning,
                     holdViews, holdPlus, holdAsking, holdMemory, holdMarks,
                     holdMini, holdUpcoming, holdPalettes, holdYear, holdTodayLine;

        private List<SliderSpec> sliders = new List<SliderSpec>();
        private Dictionary<string, ShaperSpec> shapers = new Dictionary<string, ShaperSpec>();
        private MapSpec mapSpec;
        private bool holdReadout; private string readoutName;
        private bool holdMarker2; private string markX, markY;
        private int activeSlider = -1;

        private List<string> tapeTracks = new List<string>();
        private bool turnTaking, turnSounding;
        private bool holdNeedle, leapTaking;
        private Ear ear;                 // open only while the needle leaps in a taking
        private double needleLevel;      // 0..1, the needle's swing
        private bool holdReels, holdCounter, holdTransport, holdTaking, holdSounding, holdKeeping;
        private int tapeState = 0;              // 0 idle, 1 recording, 2 playing
        private int recTrack = -1;
        private double reelAngle = 0;
        private int counterMs = 0, playMaxMs = 0;
        private int[] trackMs;
        private Timer tapeTimer;
        private Rectangle[] rArm;
        private Rectangle rPlayBtn, rStopBtn;

        private List<ShapeSpec> shapes = new List<ShapeSpec>();
        private PictureSpec picture;
        private Timer pictureTimer;
        private readonly System.Diagnostics.Stopwatch pictureClock = new System.Diagnostics.Stopwatch();
        private bool holdFace;
        private bool holdClock; private int clockMinutes; private Timer clockTimer;   // brace: minutes, in turn
        private bool holdUnkept; private FileSystemWatcher unkeptWatch; private bool holdRescued; private List<string> rescued;            // brace: the children of trio, while unkept
        private bool holdDayFace, holdAwake; private Timer metalTimer; private long metalShown = -1;   // metal: a clock and a timer on pixels
        private bool holdMetalTone, holdMetalHeard; private MetalWav metalWav; private MetalPlayResult metalPlayResult;   // metal: a built-in tone on sound out
        private MatterSpec matterSpec;
        private Dictionary<Intention, Reading> wordReadings;
        private List<string[]> stateCopies = new List<string[]>();
        private bool checkOnly;
        private ProofReport proofs = new ProofReport();

        private bool holdWorld, holdSling, holdQueue, holdCastle, holdPopping, holdGScore, holdAgain;
        private int queueBirds = 2, pigTotal = 3;
        private List<GBody> gBodies = new List<GBody>();
        private GBody gBird;
        private int gBirdsLeft, gPopped, gPigsAlive, gStillTicks, gFlyTicks;
        private int gPhase = -1;              // -1 unbuilt, 0 loaded, 1 dragging, 2 flying, 3 round over
        private PointF gAnchor, gDrag;
        private Timer gTimer;
        private Rectangle rAgain;
        private float gGround;

        private DateTime shown;
        private bool weekView = false;
        private int selectedCal = 1; // Purple
        private Dictionary<string, List<NoteEntry>> notes = new Dictionary<string, List<NoteEntry>>();
        private string storeFile;

        private BufferedPanel side, header, grid;
        private Label status;

        // hit regions
        private Rectangle rTodayBtn, rPrev, rNext, rMonthPill, rWeekPill, rPlus;
        private Rectangle rMiniPrev, rMiniNext, rGoogle;
        private Rectangle[] rCalRows = new Rectangle[Cals.Names.Length];

        private static readonly string[] DayFull = { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" };
        private static readonly string[] DayMini = { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };

        public SubstrateForm(List<Intention> parsedField) : this(parsedField, false) { }

        public SubstrateForm(List<Intention> parsedField, bool checkOnlyMode)
        {
            field = parsedField;
            checkOnly = checkOnlyMode;
            Settle();
            RunProofs();

            if (checkOnly)
            {
                string sd = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "store");
                storeFile = Path.Combine(sd, FieldParser.FieldName + "-memory.tsv");
                BuildStatus();
                return;
            }

            Text = "Trio — " + FieldParser.FieldName;
            try
            {
                string face = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "store\\icon.ico");
                if (File.Exists(face)) Icon = new Icon(face);
            }
            catch { }
            BackColor = Theme.Back; ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 10f);
            ClientSize = new Size(1180, 740);
            MinimumSize = new Size(940, 620);

            DateTime now = DateTime.Today;
            shown = new DateTime(now.Year, now.Month, 1);

            string storeDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "store");
            storeFile = Path.Combine(storeDir, FieldParser.FieldName + "-memory.tsv");
            if (holdMemory) { Directory.CreateDirectory(storeDir); LoadNotes(); }

            BuildStatus();

            bool tapeMode = tapeTracks.Count > 0;
            bool instrument = sliders.Count > 0 || mapSpec != null;

            bool anySidebar = !instrument && !tapeMode && (holdMini || holdUpcoming || holdPalettes || outsideOnes.Count > 0);
            if (anySidebar)
            {
                side = new BufferedPanel();
                side.Dock = DockStyle.Left;
                side.Width = 250;
                side.BackColor = Theme.Side;
                side.Paint += SidePaint;
                side.MouseUp += SideMouseUp;
                Controls.Add(side);
                side.BringToFront();
            }

            var main = new Panel();
            main.Dock = DockStyle.Fill;
            main.BackColor = Theme.Back;
            Controls.Add(main);
            main.BringToFront();

            if (matterSpec != null)
            {
                main.Controls.Add(new MatterPanel(matterSpec));
                return;
            }

            if (picture != null)
            {
                BuildDrawing(main);
                return;
            }

            if (holdWorld || holdSling || holdCastle)
            {
                BuildGame(main);
                return;
            }

            if (holdDayFace || holdAwake || holdMetalTone || holdMetalHeard)
            {
                BuildMetal(main);
                return;
            }

            if (tapeMode)
            {
                BuildTape(main);
                return;
            }

            if (instrument)
            {
                header = new BufferedPanel();
                header.Dock = DockStyle.Top;
                header.Height = 96;
                header.BackColor = Theme.Back;
                header.Paint += InstrPaint;
                header.MouseDown += InstrMouseDown;
                header.MouseMove += InstrMouseMove;
                header.MouseUp += InstrMouseUp;
                main.Controls.Add(header);

                grid = new BufferedPanel();
                grid.Dock = DockStyle.Fill;
                grid.BackColor = Theme.Back;
                grid.Paint += MapPaint;
                main.Controls.Add(grid);
                grid.BringToFront();
                return;
            }

            if (holdHeading || holdReturning || holdViews || holdPlus)
            {
                header = new BufferedPanel();
                header.Dock = DockStyle.Top;
                header.Height = 92;
                header.BackColor = Theme.Back;
                header.Paint += HeaderPaint;
                header.MouseUp += HeaderMouseUp;
                main.Controls.Add(header);
            }

            grid = new BufferedPanel();
            grid.Dock = DockStyle.Fill;
            grid.BackColor = Theme.Back;
            grid.Paint += GridPaint;
            grid.MouseUp += GridMouseUp;
            main.Controls.Add(grid);
            grid.BringToFront();
        }

        // ---- settling: match the field against this port's vocabulary ----

        private void Settle()
        {
            matterSpec = MatterSpec.Read(field);
            var days = Clause.ReadAll(field, Vocabulary.All());
            bool anyToneFell = false;
            foreach (var pair in days)
            {
                if (pair.Value.Held && pair.Value.Noun.Name == "tone")
                {
                    MetalWav wav; string wavWhy;
                    if (!MetalSound.LoadFor(field, out wav, out wavWhy))
                    { pair.Value.Why = "tone: " + wavWhy; anyToneFell = true; }
                    else metalWav = wav;
                }
            }
            if (anyToneFell) Clause.Cascade(days, field);
            wordReadings = days;
            var lanes = new SortedDictionary<int, string>();
            int stateKeepings = 0;
            var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            picture = PictureSpec.Read(field);
            if (picture != null) { shapes = picture.Shapes; holdFace = picture.Keep; }
            foreach (var it in field)
            {
                string there = it.There.ToLowerInvariant();
                string that = it.That.ToLowerInvariant();

                if (there.StartsWith("outside"))
                { it.Outside = true; outsideOnes.Add(it); continue; }

                if (matterSpec != null)
                {
                    it.Held = matterSpec.Holds(it);
                    if (!it.Held) unheld.Add(it);
                    continue;
                }

                if (picture != null)
                {
                    it.Held = picture.Holds(it);
                    if (!it.Held) unheld.Add(it);
                    continue;
                }

                // Days: nouns declared in Days.cs, read head-first, modifiers owned by their noun.
                Reading day;
                if (days.TryGetValue(it, out day))
                {
                    it.Held = day.Held;
                    string track = null; int lane = -1;
                    foreach (string f in day.Flags)
                    {
                        if (f.StartsWith("track:")) track = f.Substring(6);
                        else if (f.StartsWith("lane:")) lane = int.Parse(f.Substring(5));
                    }
                    if (day.Held && track != null && lanes.ContainsKey(lane))
                    { day.Why = "track: the " + (lane + 1) + ". lane already holds track " + lanes[lane]; it.Held = false; }
                    if (day.Held && day.Noun.Name == "state")
                    {
                        string refuse = Keeping.Refuse(day, Keeping.NameOf(it), field, copies, ref stateKeepings);
                        if (refuse != null) { day.Why = "state: " + refuse; it.Held = false; }
                    }
                    if (day.Held) { foreach (string f in day.Flags) HoldWord(f); if (track != null) lanes[lane] = track; }
                    else { unheld.Add(it); why[it] = day.Why; }
                    continue;
                }

                if (that.Contains("a slider named"))
                {
                    var m = Regex.Match(it.That, @"a slider named (\w+)\s*[—-]\s*([^,]+),\s*from\s+(-?[\d.]+)\s+to\s+(-?[\d.]+)\s*([^,]*),\s*starting at\s+(-?[\d.]+)", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        var sl = new SliderSpec();
                        sl.Name = m.Groups[1].Value.ToLowerInvariant();
                        sl.Label = m.Groups[2].Value.Trim();
                        sl.Min = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                        sl.Max = double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
                        sl.Unit = m.Groups[5].Value.Trim();
                        sl.Value = double.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture);
                        sliders.Add(sl);
                        it.Held = true;
                    }
                }
                else if (that.Contains("a shaper"))
                {
                    var m = Regex.Match(it.That, @"a shaper of\s+[\w,\s]+?[—-]\s*(.+)$", RegexOptions.IgnoreCase);
                    var nm = Regex.Match(it.Result, @"\[(\w+)\]");
                    if (m.Success && nm.Success)
                    {
                        var sp = new ShaperSpec();
                        sp.Name = nm.Groups[1].Value.ToLowerInvariant();
                        var um = Regex.Match(it.Result, @"in\s+([A-Za-z]+)\s*$");
                        sp.Unit = um.Success ? um.Groups[1].Value : "";
                        sp.F = Expr.Parse(m.Groups[1].Value);
                        shapers[sp.Name] = sp;
                        it.Held = true;
                    }
                }
                else if (that.Contains("the number ["))
                {
                    var nm = Regex.Match(it.That, @"\[(\w+)\]");
                    if (nm.Success) { holdReadout = true; readoutName = nm.Groups[1].Value.ToLowerInvariant(); it.Held = true; }
                }
                else if (that.Contains("a map of ["))
                {
                    var nm = Regex.Match(it.That, @"a map of \[(\w+)\]", RegexOptions.IgnoreCase);
                    var ax = Regex.Match(it.That, @"(\w+) across from (-?[\d.]+) to (-?[\d.]+)", RegexOptions.IgnoreCase);
                    var ay = Regex.Match(it.That, @"(\w+) down from (-?[\d.]+) to (-?[\d.]+)", RegexOptions.IgnoreCase);
                    if (nm.Success && ax.Success && ay.Success)
                    {
                        var ms = new MapSpec();
                        ms.Shaper = nm.Groups[1].Value.ToLowerInvariant();
                        ms.XVar = ax.Groups[1].Value.ToLowerInvariant();
                        ms.X0 = double.Parse(ax.Groups[2].Value, CultureInfo.InvariantCulture);
                        ms.X1 = double.Parse(ax.Groups[3].Value, CultureInfo.InvariantCulture);
                        ms.YVar = ay.Groups[1].Value.ToLowerInvariant();
                        ms.Y0 = double.Parse(ay.Groups[2].Value, CultureInfo.InvariantCulture);
                        ms.Y1 = double.Parse(ay.Groups[3].Value, CultureInfo.InvariantCulture);
                        var fm = Regex.Match(it.That, @"(\w+) following (\w+)", RegexOptions.IgnoreCase);
                        if (fm.Success) { ms.FollowVar = fm.Groups[1].Value.ToLowerInvariant(); ms.FollowRef = fm.Groups[2].Value.ToLowerInvariant(); }
                        var pb = Regex.Match(it.That, @"painted (\w+) below ([\d.]+)", RegexOptions.IgnoreCase);
                        ms.Beyond = Theme.Faint;
                        if (pb.Success)
                        {
                            var z = new MapZone(); z.Color = ZoneColors.Of(pb.Groups[1].Value);
                            z.UpTo = double.Parse(pb.Groups[2].Value, CultureInfo.InvariantCulture);
                            ms.Zones.Add(z);
                            string zs = it.That.Substring(pb.Index);
                            foreach (Match zm in Regex.Matches(zs, @",\s*(\w+) to ([\d.]+)"))
                            {
                                var z2 = new MapZone(); z2.Color = ZoneColors.Of(zm.Groups[1].Value);
                                z2.UpTo = double.Parse(zm.Groups[2].Value, CultureInfo.InvariantCulture);
                                ms.Zones.Add(z2);
                            }
                            var bm = Regex.Match(zs, @",\s*(\w+) beyond", RegexOptions.IgnoreCase);
                            if (bm.Success) ms.Beyond = ZoneColors.Of(bm.Groups[1].Value);
                        }
                        mapSpec = ms;
                        it.Held = true;
                    }
                }
                else if (that.Contains("crosshair"))
                {
                    var m = Regex.Match(it.That, @"where (\w+) and (\w+)", RegexOptions.IgnoreCase);
                    if (m.Success) { holdMarker2 = true; markX = m.Groups[1].Value.ToLowerInvariant(); markY = m.Groups[2].Value.ToLowerInvariant(); it.Held = true; }
                }
                else if (that.Contains("gravity pulling"))
                { it.Held = true; holdWorld = true; }
                else if (that.Contains("a sling"))
                { it.Held = true; holdSling = true; }
                else if (Regex.IsMatch(that, @"\w+ more birds"))
                {
                    var m = Regex.Match(that, @"(\w+) more birds");
                    int n = Words.Num(m.Groups[1].Value);
                    if (n > 0) queueBirds = n;
                    it.Held = true; holdQueue = true;
                }
                else if (that.Contains("a castle of boxes"))
                {
                    var m = Regex.Match(that, @"(\w+) creatures");
                    if (m.Success) { int n = Words.Num(m.Groups[1].Value); if (n > 0) pigTotal = Math.Min(3, n); }
                    it.Held = true; holdCastle = true;
                }
                else if (that.Contains("popping when struck"))
                { it.Held = true; holdPopping = true; }
                else if (that.Contains("count of creatures"))
                { it.Held = true; holdGScore = true; }
                else if (that.Contains("round anew"))
                { it.Held = true; holdAgain = true; }

                if (!it.Held)
                {
                    unheld.Add(it);
                    if (!why.ContainsKey(it))
                        why[it] = Clause.WhyNoNoun(it, Vocabulary.All());
                }
            }
            foreach (var l in lanes) tapeTracks.Add(l.Value);
            foreach (var it in field)
            {
                Reading day;
                if (!it.Held || !days.TryGetValue(it, out day) || day.Noun.Name != "state" || !Keeping.IsCopy(day)) continue;
                string name = Keeping.NameOf(it);
                string at = Keeping.Where(day, field);
                string frozen = FreezeWords(name);
                var back = FieldParser.ParseLines(frozen.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None), at);
                var check = Clause.ReadAll(back, Vocabulary.All());
                bool ok = back.Count > 0;
                foreach (var bit in back) if (!check.ContainsKey(bit) || !check[bit].Held) { ok = false; break; }
                if (!ok) { it.Held = false; unheld.Add(it); why[it] = "state: cannot duplicate: frozen field does not read back whole"; }
                else stateCopies.Add(new[] { name, at });
            }
        }

        private string FreezeWords(string fieldName)
        {
            var sb = new StringBuilder();
            sb.Append("field: ").Append(fieldName).Append("\r\n");
            foreach (var it in field)
            {
                if (!it.Held) continue;
                Reading r;
                if (wordReadings != null && wordReadings.TryGetValue(it, out r) && r.Noun.Name == "state" && Keeping.IsCopy(r)) continue;
                sb.Append(Keeping.Block(it.There, it.That, it.Result));
            }
            return sb.ToString();
        }

        public List<string> Duplicate()
        {
            var told = new List<string>();
            string storeDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "store");
            string srcName = FieldParser.NameOf(field);
            foreach (var c in stateCopies)
            {
                string name = c[0], at = c[1];
                var belongings = new Dictionary<string, string>();
                foreach (string track in tapeTracks)
                {
                    string src = Path.Combine(storeDir, srcName + "-" + track + ".wav");
                    if (File.Exists(src))
                        belongings[src] = Path.Combine(storeDir, name + "-" + track + ".wav");
                }
                told.Add(Keeping.Make(name, at, FreezeWords(name), belongings));
            }
            return told;
        }

        private void HoldWord(string flag)
        {
            if (flag.StartsWith("track:") || flag.StartsWith("lane:")) return;   // gathered by lane in Settle
            switch (flag)
            {
                case "grid": holdGrid = true; break;
                case "sunday-first": sundayFirst = true; break;
                case "today": holdToday = true; break;
                case "mini": holdMini = true; break;
                case "upcoming": holdUpcoming = true; break;
                case "palettes": holdPalettes = true; break;
                case "returning": holdReturning = true; break;
                case "heading": holdHeading = true; break;
                case "views": holdViews = true; break;
                case "plus": holdPlus = true; break;
                case "asking": holdAsking = true; break;
                case "memory": holdMemory = true; break;
                case "marks": holdMarks = true; break;
                case "year": holdYear = true; break;
                case "today-line": holdTodayLine = true; break;
                case "reels": holdReels = true; break;
                case "turning": break;                                   // which spans: below
                case "turning:taking": turnTaking = true; break;
                case "turning:sounding": turnSounding = true; break;
                case "counter": holdCounter = true; break;
                case "transport": holdTransport = true; break;
                case "taking": holdTaking = true; break;
                case "sounding": holdSounding = true; break;
                case "keeping": holdKeeping = true; break;
                case "keeping:taking": break;                            // a take is kept at the end of its taking
                case "needle": holdNeedle = true; break;
                case "leaping": break;                                   // which span: below
                case "leaping:taking": leapTaking = true; break;
                case "clock": holdClock = true; break;                   // brace: minutes, in turn
                case "unkept": holdUnkept = true; break;                 // brace: the children of trio, while unkept
                case "rescued": holdRescued = true; break;               // brace: autosave, its state onto the shelf
                case "rescued:clock": break;                             // on each edge of brace's own minutes
                case "face-of-day": holdDayFace = true; break;          // metal: the time of day, on pixels
                case "face-seconds": break;                               // drawn per row, from its own words
                case "face-minutes": break;
                case "awake": holdAwake = true; break;                    // metal: the seconds since the machine woke
                case "metal-tone": holdMetalTone = true; break;           // metal: a built-in WAV held in the image
                case "metal-heard": holdMetalHeard = true; break;         // metal: the tone played once on sound out
                case "tone-once": break;
                case "tone-full": break;
                case "state": break;                                     // keeping / copying: handled in Settle & Duplicate
                default: throw new InvalidOperationException("Days declares a flag the substrate does not hold: " + flag);
            }
        }

        public string StatusText { get { return status == null ? "" : status.Text; } }
        public int UnheldCount { get { return unheld.Count; } }
        public int BrokenCount { get { return proofs.BrokenCount; } }
        public ProofReport Proofs { get { return proofs; } }
        public Dictionary<Intention, string> UnheldReasons
        {
            get
            {
                var map = new Dictionary<Intention, string>(why);
                if (picture != null)
                    foreach (var kv in picture.Unheld) map[kv.Key] = kv.Value;
                return map;
            }
        }
        public string SpeciesLabel
        {
            get
            {
                if (matterSpec != null) return "matter";
                if (picture != null) return "picture";
                if (tapeTracks.Count > 0 || holdReels || holdCounter || holdTransport || holdTaking || holdSounding) return "tape";
                if (sliders.Count > 0 || mapSpec != null || shapers.Count > 0) return "vpd";
                if (holdWorld || holdSling || holdCastle) return "birds";
                if (holdClock || holdUnkept || holdRescued) return "brace";
                if (holdDayFace || holdAwake) return "metal";
                if (holdGrid || holdHeading || holdMini || holdUpcoming || holdPalettes) return "calendar";
                return "field";
            }
        }

        private void RunProofs()
        {
            if (matterSpec != null)
                proofs = Trio.Proofs.CheckMatter(field, matterSpec);
            else if (picture != null)
                proofs = Trio.Proofs.CheckPicture(field, picture);
            else if (SpeciesLabel == "brace")
                proofs = Trio.Proofs.CheckBrace(field, wordReadings);
            else
                proofs = Trio.Proofs.CheckWordField(field, wordReadings, SpeciesLabel);
        }

        public bool HasMetalSound { get { return holdMetalHeard && metalWav != null; } }

        public MetalPlayResult PlayMetalTone()
        {
            if (!holdMetalHeard || metalWav == null || unheld.Count > 0)
                return new MetalPlayResult { Ok = false, Why = "field does not hold a playable tone" };
            metalPlayResult = MetalSound.Play(metalWav);
            BuildStatus();
            if (grid != null) grid.Invalidate();
            return metalPlayResult;
        }

        // ---- honesty strip ----

        private void BuildStatus()
        {
            if (status == null)
            {
                status = new Label();
                status.Dock = DockStyle.Bottom;
                status.Height = 24;
                status.BackColor = Theme.StatusBg;
                status.ForeColor = Theme.Faint;
                status.Font = new Font("Segoe UI", 8.25f);
                status.TextAlign = ContentAlignment.MiddleLeft;
                status.Padding = new Padding(10, 0, 0, 0);
                status.AutoEllipsis = true;
                Controls.Add(status);
            }

            int holdable = field.Count - outsideOnes.Count;
            int heldCount = holdable - unheld.Count;
            var sb = new StringBuilder();
            sb.Append(string.Format("{0} of {1} intentions held", heldCount, holdable));
            string proofSeg = proofs.StripSegment();
            if (proofSeg.Length > 0) sb.Append("  ·  ").Append(proofSeg);
            if (holdMemory) sb.Append("  ·  memory: store\\" + Path.GetFileName(storeFile));
            else if (holdKeeping) sb.Append("  ·  keeping: store\\" + FieldParser.FieldName + "-*.wav");
            else if (holdFace) sb.Append("  ·  face kept: store\\" + FieldParser.NameOf(field) + ".png + .ico");
            else if (holdAsking || holdGrid) sb.Append("  ·  no store held — notes live only this session");
            if (holdClock)
            {
                // The clock is held in plain sight: each edge between one minute and the next is shown.
                if (!checkOnly && clockTimer == null)
                {
                    clockTimer = new Timer();
                    clockTimer.Interval = BraceClock.MinuteMs;
                    clockTimer.Tick += (s, e) => {
                        // Standing on the edge between one minute and the next: each unkept child, rescued.
                        var r = BraceClock.Edge(ref clockMinutes, holdRescued && Unkept.Field != null);
                        if (r != null) rescued = r;
                        BuildStatus();
                    };
                    clockTimer.Start();
                }
                sb.Append("  ·  " + BraceClock.Strip(clockMinutes));
            }
            if (holdUnkept)
            {
                // The unkept children, held in plain sight; a window telling brace redraws the strip.
                string[] children = Unkept.Children();
                List<string> now = Unkept.Now(children);
                sb.Append("  ·  unkept: " + (now.Count == 0 ? "none" : string.Join(", ", now.ToArray()))
                    + " of " + children.Length + " children" + (children.Length == 0 ? " (no fields beside trio)" : "")
                    + " — only " + string.Join(", ", Unkept.Speakers) + " tells brace when it is unkept");
                if (holdRescued)
                    sb.Append("  ·  rescued: " + (rescued == null ? "at the first minute's edge"
                        : rescued.Count == 0 ? "none at minute " + (clockMinutes + 1)
                        : string.Join(", ", rescued.ToArray()) + " at minute " + (clockMinutes + 1)) + ", onto store\\shelf");
                if (!checkOnly && unkeptWatch == null && Unkept.Field != null)
                {
                    string folder = Path.Combine(TrioPaths.Store, "unkept");
                    Directory.CreateDirectory(folder);
                    unkeptWatch = new FileSystemWatcher(folder, "*.txt") { SynchronizingObject = this };
                    FileSystemEventHandler again = (s, e) => BuildStatus();
                    unkeptWatch.Created += again; unkeptWatch.Changed += again; unkeptWatch.Deleted += again;
                    unkeptWatch.EnableRaisingEvents = true;
                    Disposed += delegate { unkeptWatch.Dispose(); };
                }
            }
            foreach (var it in outsideOnes)
                sb.Append("  ·  outside, not ours to hold: “" + it.ShortName() + "”");
            if (unheld.Count > 0)
            {
                var names = new List<string>();
                bool anyNoNoun = false;
                foreach (var it in unheld)
                {
                    string w = picture != null && picture.Unheld.ContainsKey(it) ? picture.Unheld[it] :
                        why.ContainsKey(it) ? why[it] : null;
                    names.Add("“" + it.ShortName() + "”" + (w != null ? " (" + w + ")" : ""));
                    if (picture == null && matterSpec == null && w != null && w.StartsWith("no noun begins with"))
                        anyNoNoun = true;
                }
                sb.Append("  ·  not holdable by this substrate: " + string.Join(", ", names.ToArray()));
                if (anyNoNoun) sb.Append("  ·  " + Clause.HeldNouns(Vocabulary.All()));
            }
            if (MetalOnly())                                         // the exact list of hands a bare machine must offer
                sb.Append("  ·  of all the machine offers, this field uses " + MetalWords.UsesLine(wordReadings.Values) + " — nothing more");
            else sb.Append("  ·  " + Machine.Line());                // the outermost place, said last
            if (metalPlayResult != null)
                sb.Append("  ·  consumed: " + metalPlayResult.ConsumedSamples + " samples of " + metalPlayResult.TotalSamples
                    + (metalPlayResult.Ok ? "" : " (" + metalPlayResult.Why + ")"));
            status.Text = sb.ToString();
        }

        // ---- helpers ----

        private static GraphicsPath Rounded(RectangleF r, float rad)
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

        private void FillPill(Graphics g, Rectangle r, Color fill, Color edge, float rad)
        {
            using (var path = Rounded(new RectangleF(r.X, r.Y, r.Width, r.Height), rad))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (edge != Color.Empty)
                    using (var p = new Pen(edge)) g.DrawPath(p, path);
            }
        }

        private void CenterText(Graphics g, string s, Font f, Color c, Rectangle r)
        {
            TextRenderer.DrawText(g, s, f, r, c,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private int FirstDayIndex(DateTime firstOfMonth)
        {
            int dow = (int)firstOfMonth.DayOfWeek;           // Sunday = 0
            return sundayFirst ? dow : (dow + 6) % 7;        // Monday-first shift
        }

        private static string Key(DateTime d) { return d.ToString("yyyy-MM-dd"); }

        // ---- header ----

        private void HeaderPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Back);
            int x = 20;

            using (var pillFont = new Font("Segoe UI Semibold", 9.75f))
            {
                if (holdReturning)
                {
                    rTodayBtn = new Rectangle(x, 29, 78, 34);
                    FillPill(g, rTodayBtn, Theme.Pill, Theme.PillEdge, 9f);
                    CenterText(g, "Today", pillFont, Theme.Text, rTodayBtn);
                    x += 90;

                    rPrev = new Rectangle(x, 29, 34, 34);
                    FillPill(g, rPrev, Theme.Pill, Theme.PillEdge, 12f);
                    CenterText(g, "‹", new Font("Segoe UI", 13f), Theme.Text, rPrev);
                    x += 42;
                    rNext = new Rectangle(x, 29, 34, 34);
                    FillPill(g, rNext, Theme.Pill, Theme.PillEdge, 12f);
                    CenterText(g, "›", new Font("Segoe UI", 13f), Theme.Text, rNext);
                    x += 56;
                }

                if (holdHeading)
                {
                    string mon = shown.ToString("MMMM ", CultureInfo.InvariantCulture);
                    string yr = shown.Year.ToString();
                    using (var big = new Font("Segoe UI Semibold", 21.5f))
                    {
                        Size ms = TextRenderer.MeasureText(g, mon, big, Size.Empty, TextFormatFlags.NoPadding);
                        TextRenderer.DrawText(g, mon, big, new Point(x, 18), Theme.Text, TextFormatFlags.NoPadding);
                        if (holdYear) TextRenderer.DrawText(g, yr, big, new Point(x + ms.Width, 18), Theme.Purple, TextFormatFlags.NoPadding);
                    }
                    if (holdTodayLine)
                    using (var sub = new Font("Segoe UI", 9.25f))
                        TextRenderer.DrawText(g, DateTime.Today.ToString("dddd, MMMM d", CultureInfo.InvariantCulture),
                            sub, new Point(x + 2, 56), Theme.Dim, TextFormatFlags.NoPadding);
                }

                int right = header.ClientSize.Width - 20;
                if (holdPlus)
                {
                    rPlus = new Rectangle(right - 40, 26, 40, 40);
                    FillPill(g, rPlus, Theme.PinkDeep, Color.Empty, 11f);
                    CenterText(g, "+", new Font("Segoe UI", 16f), Color.White, rPlus);
                    right -= 52;
                }
                if (holdViews)
                {
                    var box = new Rectangle(right - 152, 29, 152, 34);
                    FillPill(g, box, Theme.Pill, Theme.PillEdge, 12f);
                    rMonthPill = new Rectangle(box.X + 3, box.Y + 3, 73, 28);
                    rWeekPill = new Rectangle(box.X + 76, box.Y + 3, 73, 28);
                    if (!weekView) FillPill(g, rMonthPill, Theme.Toggle, Color.Empty, 10f);
                    else FillPill(g, rWeekPill, Theme.Toggle, Color.Empty, 10f);
                    CenterText(g, "Month", pillFont, weekView ? Theme.Dim : Color.White, rMonthPill);
                    CenterText(g, "Week", pillFont, weekView ? Color.White : Theme.Dim, rWeekPill);
                }
            }
        }

        private void HeaderMouseUp(object sender, MouseEventArgs e)
        {
            var p = e.Location;
            if (holdReturning && rTodayBtn.Contains(p))
            { var n = DateTime.Today; shown = new DateTime(n.Year, n.Month, 1); RedrawAll(); }
            else if (holdReturning && rPrev.Contains(p)) { shown = shown.AddMonths(-1); RedrawAll(); }
            else if (holdReturning && rNext.Contains(p)) { shown = shown.AddMonths(1); RedrawAll(); }
            else if (holdViews && rMonthPill.Contains(p)) { weekView = false; RedrawAll(); }
            else if (holdViews && rWeekPill.Contains(p)) { weekView = true; RedrawAll(); }
            else if (holdPlus && rPlus.Contains(p)) AskFor(DateTime.Today);
        }

        // ---- sidebar ----

        private void SidePaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Side);
            int w = side.ClientSize.Width;
            int y = 18;

            using (var capsFont = new Font("Segoe UI Semibold", 8f))
            using (var smallFont = new Font("Segoe UI", 8.25f))
            using (var nameFont = new Font("Segoe UI", 9.5f))
            {
                if (holdMini)
                {
                    using (var t = new Font("Segoe UI Semibold", 10.5f))
                        TextRenderer.DrawText(g, shown.ToString("MMMM yyyy", CultureInfo.InvariantCulture),
                            t, new Point(18, y), Theme.Text, TextFormatFlags.NoPadding);
                    rMiniPrev = new Rectangle(w - 62, y - 2, 22, 22);
                    rMiniNext = new Rectangle(w - 38, y - 2, 22, 22);
                    CenterText(g, "‹", nameFont, Theme.Dim, rMiniPrev);
                    CenterText(g, "›", nameFont, Theme.Dim, rMiniNext);
                    y += 30;

                    float cw = (w - 36) / 7f;
                    for (int c = 0; c < 7; c++)
                    {
                        string init = sundayFirst ? DayMini[c] : DayMini[(c + 1) % 7];
                        var r = new Rectangle(18 + (int)(c * cw), y, (int)cw, 16);
                        CenterText(g, init, capsFont, Theme.Faint, r);
                    }
                    y += 20;

                    int lead = FirstDayIndex(shown);
                    DateTime d = shown.AddDays(-lead);
                    for (int row = 0; row < 6; row++)
                    {
                        for (int c = 0; c < 7; c++)
                        {
                            var r = new Rectangle(18 + (int)(c * cw), y + row * 21, (int)cw, 20);
                            bool inMonth = d.Month == shown.Month;
                            bool isToday = d == DateTime.Today;
                            if (isToday)
                            {
                                var badge = new Rectangle(r.X + (r.Width - 22) / 2, r.Y - 1, 22, 21);
                                FillPill(g, badge, Theme.PurpleDk, Color.Empty, 6f);
                                CenterText(g, d.Day.ToString(), smallFont, Color.White, badge);
                            }
                            else
                                CenterText(g, d.Day.ToString(), smallFont, inMonth ? Theme.Dim : Theme.Faint, r);
                            d = d.AddDays(1);
                        }
                    }
                    y += 6 * 21 + 18;
                }

                if (holdUpcoming)
                {
                    TextRenderer.DrawText(g, "UPCOMING", capsFont, new Point(18, y), Theme.Faint, TextFormatFlags.NoPadding);
                    y += 22;
                    var coming = Upcoming(4);
                    if (coming.Count == 0)
                    {
                        TextRenderer.DrawText(g, "No upcoming events", smallFont, new Point(18, y), Theme.Dim, TextFormatFlags.NoPadding);
                        y += 22;
                    }
                    else foreach (var kv in coming)
                    {
                        using (var b = new SolidBrush(Cals.Colors[kv.Value.Cal]))
                            g.FillEllipse(b, 18, y + 5, 7, 7);
                        string label = kv.Key.ToString("d MMM", CultureInfo.InvariantCulture) + "  ·  " + kv.Value.Text;
                        var r = new Rectangle(32, y, w - 50, 18);
                        TextRenderer.DrawText(g, label, smallFont, r, Theme.Dim,
                            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                        y += 22;
                    }
                    y += 14;
                }

                if (holdPalettes)
                {
                    TextRenderer.DrawText(g, "CALENDARS", capsFont, new Point(18, y), Theme.Faint, TextFormatFlags.NoPadding);
                    y += 24;
                    for (int i = 0; i < Cals.Names.Length; i++)
                    {
                        rCalRows[i] = new Rectangle(10, y - 3, w - 20, 26);
                        if (i == selectedCal)
                            FillPill(g, rCalRows[i], Theme.Pill, Color.Empty, 8f);
                        using (var b = new SolidBrush(Cals.Colors[i]))
                            g.FillEllipse(b, 22, y + 5, 9, 9);
                        TextRenderer.DrawText(g, Cals.Names[i], nameFont, new Point(40, y + 1),
                            i == selectedCal ? Theme.Text : Theme.Dim, TextFormatFlags.NoPadding);
                        y += 28;
                    }
                }

                if (outsideOnes.Count > 0)
                {
                    rGoogle = new Rectangle(18, side.ClientSize.Height - 54, w - 36, 38);
                    FillPill(g, rGoogle, Theme.Side, Theme.GhostGrn, 10f);
                    CenterText(g, "Connect Google Calendar", smallFont, Theme.GhostGrn, rGoogle);
                    var r2 = new Rectangle(18, side.ClientSize.Height - 74, w - 36, 16);
                    CenterText(g, "outside — not held", capsFont, Theme.Faint, r2);
                }
            }
        }

        private void SideMouseUp(object sender, MouseEventArgs e)
        {
            var p = e.Location;
            if (holdMini && rMiniPrev.Contains(p)) { shown = shown.AddMonths(-1); RedrawAll(); return; }
            if (holdMini && rMiniNext.Contains(p)) { shown = shown.AddMonths(1); RedrawAll(); return; }
            if (holdPalettes)
                for (int i = 0; i < rCalRows.Length; i++)
                    if (rCalRows[i].Contains(p)) { selectedCal = i; side.Invalidate(); return; }
            if (outsideOnes.Count > 0 && rGoogle.Contains(p))
                MessageBox.Show(this,
                    "That place is outside.\n\nThis substrate holds the world and witnesses the border, " +
                    "but Google's calendar is not ours to hold. The intention “the joining” stands in the " +
                    "field, unheld and honestly reported, until a border is built.",
                    "Trio — outside", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private List<KeyValuePair<DateTime, NoteEntry>> Upcoming(int max)
        {
            var list = new List<KeyValuePair<DateTime, NoteEntry>>();
            var keys = new List<string>(notes.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys)
            {
                DateTime d;
                if (!DateTime.TryParseExact(k, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                if (d < DateTime.Today) continue;
                foreach (var n in notes[k])
                {
                    list.Add(new KeyValuePair<DateTime, NoteEntry>(d, n));
                    if (list.Count >= max) return list;
                }
            }
            return list;
        }

        // ---- the month / the week ----

        private void GridLayout(out Rectangle area, out int headH, out float cw, out float ch, out int rows, out DateTime start)
        {
            area = grid.ClientRectangle;
            area.Inflate(-8, 0);
            area.Y += 2; area.Height -= 10;
            headH = 34;
            cw = area.Width / 7f;
            int lead = FirstDayIndex(shown);
            if (weekView && holdViews)
            {
                rows = 1;
                DateTime anchor = (DateTime.Today.Year == shown.Year && DateTime.Today.Month == shown.Month)
                    ? DateTime.Today : shown;
                int back = sundayFirst ? (int)anchor.DayOfWeek : ((int)anchor.DayOfWeek + 6) % 7;
                start = anchor.AddDays(-back);
            }
            else
            {
                int days = DateTime.DaysInMonth(shown.Year, shown.Month);
                rows = (int)Math.Ceiling((lead + days) / 7.0);
                start = shown.AddDays(-lead);
            }
            ch = (area.Height - headH) / (float)rows;
        }

        private void GridPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Back);

            if (!holdGrid)
            {
                CenterText(g, "No intention holds a month here.", new Font("Segoe UI", 12f), Theme.Dim, grid.ClientRectangle);
                return;
            }

            Rectangle area; int headH; float cw, ch; int rows; DateTime start;
            GridLayout(out area, out headH, out cw, out ch, out rows, out start);

            using (var capsFont = new Font("Segoe UI Semibold", 8.5f))
            using (var numFont = new Font("Segoe UI", 10f))
            using (var badgeFont = new Font("Segoe UI Semibold", 9.5f))
            using (var noteFont = new Font("Segoe UI", 8f))
            using (var linePen = new Pen(Theme.Line))
            {
                for (int c = 0; c < 7; c++)
                {
                    int di = sundayFirst ? c : (c + 1) % 7;
                    bool weekend = di == 0 || di == 6;
                    var r = new Rectangle(area.X + (int)(c * cw), area.Y, (int)cw, headH);
                    CenterText(g, DayFull[di], capsFont, weekend ? Theme.Coral : Theme.Dim, r);
                }
                g.DrawLine(linePen, area.X, area.Y + headH, area.Right, area.Y + headH);

                for (int c = 1; c < 7; c++)
                {
                    float x = area.X + c * cw;
                    g.DrawLine(linePen, x, area.Y + headH, x, area.Y + headH + rows * ch);
                }
                for (int rw = 1; rw <= rows; rw++)
                {
                    float yy = area.Y + headH + rw * ch;
                    g.DrawLine(linePen, area.X, yy, area.Right, yy);
                }

                DateTime d = start;
                for (int row = 0; row < rows; row++)
                {
                    for (int c = 0; c < 7; c++)
                    {
                        var cell = new RectangleF(area.X + c * cw, area.Y + headH + row * ch, cw, ch);
                        bool inMonth = d.Month == shown.Month;
                        bool isToday = holdToday && d == DateTime.Today;

                        if (isToday)
                        {
                            var inner = RectangleF.Inflate(cell, -1.5f, -1.5f);
                            using (var b = new SolidBrush(Theme.TodayFill)) g.FillRectangle(b, inner);
                            using (var p = new Pen(Theme.TodayEdge, 1.5f))
                                g.DrawRectangle(p, inner.X, inner.Y, inner.Width, inner.Height);
                            var badge = new Rectangle((int)cell.X + 10, (int)cell.Y + 8, 28, 24);
                            FillPill(g, badge, Theme.PinkDeep, Color.Empty, 7f);
                            CenterText(g, d.Day.ToString(), badgeFont, Color.White, badge);
                        }
                        else
                        {
                            TextRenderer.DrawText(g, d.Day.ToString(), numFont,
                                new Point((int)cell.X + 12, (int)cell.Y + 9),
                                inMonth ? Theme.Text : Theme.Faint, TextFormatFlags.NoPadding);
                        }

                        if (holdMarks)
                        {
                            List<NoteEntry> dayNotes;
                            if (notes.TryGetValue(Key(d), out dayNotes) && dayNotes.Count > 0)
                            {
                                int ny = (int)cell.Y + 36;
                                int maxLines = Math.Max(1, ((int)ch - 42) / 15);
                                for (int i = 0; i < dayNotes.Count && i < maxLines; i++)
                                {
                                    using (var b = new SolidBrush(Cals.Colors[dayNotes[i].Cal]))
                                        g.FillEllipse(b, (int)cell.X + 12, ny + 4, 6, 6);
                                    var nr = new Rectangle((int)cell.X + 23, ny, (int)cw - 32, 14);
                                    TextRenderer.DrawText(g, dayNotes[i].Text, noteFont, nr,
                                        inMonth ? Theme.Text : Theme.Dim,
                                        TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                                    ny += 15;
                                }
                                if (dayNotes.Count > maxLines)
                                    TextRenderer.DrawText(g, "…", noteFont,
                                        new Point((int)cell.X + 12, ny), Theme.Faint, TextFormatFlags.NoPadding);
                            }
                        }
                        d = d.AddDays(1);
                    }
                }
            }
        }

        private void GridMouseUp(object sender, MouseEventArgs e)
        {
            if (!holdGrid || !holdAsking) return;
            Rectangle area; int headH; float cw, ch; int rows; DateTime start;
            GridLayout(out area, out headH, out cw, out ch, out rows, out start);

            int col = (int)((e.X - area.X) / cw);
            int row = (int)((e.Y - area.Y - headH) / ch);
            if (col < 0 || col > 6 || row < 0 || row >= rows || e.Y < area.Y + headH) return;
            DateTime d = start.AddDays(row * 7 + col);

            if (e.Button == MouseButtons.Right)
            {
                if (notes.ContainsKey(Key(d)))
                {
                    notes.Remove(Key(d));
                    if (holdMemory) SaveNotes();
                    RedrawAll();
                }
                return;
            }
            AskFor(d);
        }

        private void AskFor(DateTime d)
        {
            if (!holdAsking) return;
            Color accent = holdPalettes ? Cals.Colors[selectedCal] : Theme.Purple;
            using (var dlg = new NoteDialog(d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture), accent))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.NoteText.Length > 0)
                {
                    List<NoteEntry> list;
                    if (!notes.TryGetValue(Key(d), out list))
                    { list = new List<NoteEntry>(); notes[Key(d)] = list; }
                    list.Add(new NoteEntry(dlg.NoteText, holdPalettes ? selectedCal : 1));
                    if (holdMemory) SaveNotes();
                    RedrawAll();
                }
            }
        }

        // ---- the memory ----

        private void LoadNotes()
        {
            if (!File.Exists(storeFile)) return;
            foreach (string line in File.ReadAllLines(storeFile))
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 2) continue;
                string k = parts[0];
                int cal = 1; string text;
                if (parts.Length >= 3) { cal = Cals.IndexOf(parts[1]); text = parts[2]; }
                else text = parts[1];
                List<NoteEntry> list;
                if (!notes.TryGetValue(k, out list)) { list = new List<NoteEntry>(); notes[k] = list; }
                list.Add(new NoteEntry(text, cal));
            }
        }

        private void SaveNotes()
        {
            var lines = new List<string>();
            foreach (var kv in notes)
                foreach (var n in kv.Value)
                    lines.Add(kv.Key + "\t" + Cals.Names[n.Cal] + "\t" +
                        n.Text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '));
            lines.Sort(StringComparer.Ordinal);
            File.WriteAllLines(storeFile, lines.ToArray());
        }

        // ---- the drawing: shapes settled on a canvas, kept as a picture ----

        private void BuildDrawing(Panel main)
        {
            // The window belongs to the held field, not to whichever field parsed last.
            Text = "Trio — " + FieldParser.NameOf(field);
            grid = new BufferedPanel();
            grid.Dock = DockStyle.Fill;
            grid.BackColor = Theme.Back;
            grid.Paint += DrawingPaint;
            main.Controls.Add(grid);
            grid.BringToFront();

            if (holdFace) KeepPicture();
            if (picture.Animated)
            {
                pictureTimer = new Timer();
                pictureTimer.Interval = 16;
                pictureTimer.Tick += delegate { grid.Invalidate(); };
                pictureClock.Start();
                pictureTimer.Start();
                Disposed += delegate { pictureTimer.Stop(); pictureTimer.Dispose(); pictureClock.Stop(); };
            }
        }

        private void DrawingPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Back);
            int w = grid.ClientSize.Width, h = grid.ClientSize.Height;
            float side = Math.Min(w, h) - 90;
            if (side < 40) return;
            float s = side / 100f;
            float ox = (w - side) / 2f, oy = (h - side) / 2f - 10;
            double seconds = pictureClock.Elapsed.TotalSeconds;
            PicturePainter.Draw(g, shapes, ox, oy, s, seconds);

            // the face at hand size, beside the large one
            PicturePainter.Draw(g, shapes, ox + side + (w - ox - side - 48) / 2f - 16, oy + side - 72, 0.32f, seconds);
            PicturePainter.Draw(g, shapes, ox - 90, oy + side - 40, 0.16f, seconds);
        }

        private void KeepPicture()
        {
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "store");
                Directory.CreateDirectory(dir);
                string png = Path.Combine(dir, FieldParser.NameOf(field) + ".png");
                string ico = Path.Combine(dir, FieldParser.NameOf(field) + ".ico");
                using (var bmp = PicturePainter.Render(picture, 256))
                {
                    bmp.Save(png, ImageFormat.Png);
                }
                byte[] data = File.ReadAllBytes(png);
                using (var bw = new BinaryWriter(new FileStream(ico, FileMode.Create)))
                {
                    bw.Write((short)0); bw.Write((short)1); bw.Write((short)1);
                    bw.Write((byte)0); bw.Write((byte)0);       // 256 x 256
                    bw.Write((byte)0); bw.Write((byte)0);
                    bw.Write((short)1); bw.Write((short)32);
                    bw.Write(data.Length);
                    bw.Write(22);
                    bw.Write(data);
                }
            }
            catch (Exception ex)
            {
                holdFace = false;
                picture.KeepingFailed("keeping failed: " + ex.Message);
                foreach (var it in field)
                    if (it.Held && !picture.Holds(it)) { it.Held = false; unheld.Add(it); }
                BuildStatus();
            }
        }

        // ---- the moving world: gravity, castle, sling, round ----

        private void BuildGame(Panel main)
        {
            grid = new BufferedPanel();
            grid.Dock = DockStyle.Fill;
            grid.BackColor = Theme.Back;
            grid.Paint += GamePaint;
            grid.MouseDown += GameMouseDown;
            grid.MouseMove += GameMouseMove;
            grid.MouseUp += GameMouseUp;
            main.Controls.Add(grid);
            grid.BringToFront();

            gTimer = new Timer();
            gTimer.Interval = 16;
            gTimer.Tick += GameTick;
            gTimer.Start();
        }

        private void ResetRound()
        {
            float w = grid.ClientSize.Width, h = grid.ClientSize.Height;
            gGround = h - 56;
            gAnchor = new PointF(150, gGround - 130);
            gBodies.Clear();
            gPopped = 0; gPigsAlive = 0;

            if (holdCastle)
            {
                float bx = w - 340;
                gBodies.Add(new GBody(bx, gGround - 24, 48, 48, false, 0));
                gBodies.Add(new GBody(bx, gGround - 72, 48, 48, false, 0));
                gBodies.Add(new GBody(bx + 150, gGround - 24, 48, 48, false, 0));
                gBodies.Add(new GBody(bx + 150, gGround - 72, 48, 48, false, 0));
                gBodies.Add(new GBody(bx + 75, gGround - 107, 210, 22, false, 0));
                var pigSpots = new PointF[] {
                    new PointF(bx + 75, gGround - 17),
                    new PointF(bx + 75, gGround - 135),
                    new PointF(bx + 228, gGround - 17)
                };
                for (int i = 0; i < pigTotal && i < 3; i++)
                {
                    gBodies.Add(new GBody(pigSpots[i].X, pigSpots[i].Y, 34, 34, false, 1));
                    gPigsAlive++;
                }
            }

            gBirdsLeft = holdSling ? 1 + (holdQueue ? queueBirds : 0) : 0;
            gBird = null;
            gPhase = 3;
            LoadBird();
        }

        private void LoadBird()
        {
            if (!holdSling) { gPhase = 3; return; }
            if (gPigsAlive == 0 && holdCastle) { gPhase = 3; return; }
            if (gBirdsLeft <= 0) { gPhase = 3; return; }
            gBirdsLeft--;
            gBird = new GBody(gAnchor.X, gAnchor.Y, 30, 30, false, 2);
            gBodies.Add(gBird);
            gPhase = 0;
        }

        private void GameMouseDown(object sender, MouseEventArgs e)
        {
            if (holdAgain && rAgain.Contains(e.Location)) { ResetRound(); return; }
            if (gPhase == 0 && gBird != null)
            {
                float dx = e.X - gBird.X, dy = e.Y - gBird.Y;
                if (dx * dx + dy * dy < 45 * 45) { gPhase = 1; gDrag = ClampDrag(e.Location); }
            }
        }

        private void GameMouseMove(object sender, MouseEventArgs e)
        {
            if (gPhase == 1) { gDrag = ClampDrag(e.Location); grid.Invalidate(); }
        }

        private void GameMouseUp(object sender, MouseEventArgs e)
        {
            if (gPhase != 1) return;
            gBird.X = gDrag.X; gBird.Y = gDrag.Y;
            gBird.VX = (gAnchor.X - gDrag.X) * 13f;
            gBird.VY = (gAnchor.Y - gDrag.Y) * 13f;
            gPhase = 2; gStillTicks = 0; gFlyTicks = 0;
        }

        private PointF ClampDrag(Point p)
        {
            float dx = p.X - gAnchor.X, dy = p.Y - gAnchor.Y;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d > 95f) { dx = dx / d * 95f; dy = dy / d * 95f; }
            return new PointF(gAnchor.X + dx, gAnchor.Y + dy);
        }

        private void GameTick(object sender, EventArgs e)
        {
            if (gPhase == -1)
            {
                if (grid.ClientSize.Width > 100) ResetRound();
                grid.Invalidate();
                return;
            }

            float dt = 0.016f;
            if (holdWorld)
            {
                foreach (var b in gBodies)
                {
                    if (b.Static) continue;
                    if (b == gBird && gPhase < 2) continue;
                    b.VY += 1500f * dt;
                    b.X += b.VX * dt;
                    b.Y += b.VY * dt;
                }

                for (int pass = 0; pass < 3; pass++)
                {
                    foreach (var b in gBodies)
                    {
                        if (b.Static) continue;
                        if (b == gBird && gPhase < 2) continue;
                        if (b.Y + b.H / 2 > gGround)
                        {
                            float impact = Math.Abs(b.VY);
                            b.Y = gGround - b.H / 2;
                            b.VY = -b.VY * 0.12f;
                            if (Math.Abs(b.VY) < 30) b.VY = 0;
                            b.VX *= 0.90f;
                            if (b.Kind == 1 && holdPopping && impact > 450) PopPig(b);
                        }
                        if (b.X - b.W / 2 < 0) { b.X = b.W / 2; b.VX = -b.VX * 0.3f; }
                        if (b.X + b.W / 2 > grid.ClientSize.Width) { b.X = grid.ClientSize.Width - b.W / 2; b.VX = -b.VX * 0.3f; }
                    }

                    for (int i = 0; i < gBodies.Count; i++)
                        for (int j = i + 1; j < gBodies.Count; j++)
                            Collide(gBodies[i], gBodies[j]);
                }
            }

            if (gPhase == 2 && gBird != null)
            {
                gFlyTicks++;
                float sp = Math.Abs(gBird.VX) + Math.Abs(gBird.VY);
                if (sp < 20f) gStillTicks++; else gStillTicks = 0;
                bool gone = gBird.X < -60 || gBird.X > grid.ClientSize.Width + 60;
                if (gone || gStillTicks > 45 || gFlyTicks > 420)
                {
                    if (gone) gBodies.Remove(gBird);
                    else gBird.Kind = 0;
                    gBird = null;
                    LoadBird();
                }
            }

            grid.Invalidate();
        }

        private void PopPig(GBody pig)
        {
            gBodies.Remove(pig);
            gPopped++; gPigsAlive--;
        }

        private void Collide(GBody a, GBody b)
        {
            if (a.Static && b.Static) return;
            if ((a == gBird || b == gBird) && gPhase < 2) return;
            float px = (a.W + b.W) / 2 - Math.Abs(b.X - a.X);
            if (px <= 0) return;
            float py = (a.H + b.H) / 2 - Math.Abs(b.Y - a.Y);
            if (py <= 0) return;

            float rvx = b.VX - a.VX, rvy = b.VY - a.VY;
            float hit = (float)Math.Sqrt(rvx * rvx + rvy * rvy);
            if (holdPopping && hit > 200)
            {
                if (a.Kind == 1) { PopPig(a); return; }
                if (b.Kind == 1) { PopPig(b); return; }
            }

            float ia = a.Static ? 0f : 1f / a.Mass;
            float ib = b.Static ? 0f : 1f / b.Mass;
            float tot = ia + ib;
            if (tot <= 0f) return;

            if (px < py)
            {
                float s = b.X > a.X ? 1f : -1f;
                a.X -= s * px * (ia / tot); b.X += s * px * (ib / tot);
                float vn = rvx * s;
                if (vn < 0)
                {
                    float j = -1.35f * vn / tot;
                    a.VX -= j * ia * s; b.VX += j * ib * s;
                }
                a.VY *= 0.97f; b.VY *= 0.97f;
            }
            else
            {
                float s = b.Y > a.Y ? 1f : -1f;
                a.Y -= s * py * (ia / tot); b.Y += s * py * (ib / tot);
                float vn = rvy * s;
                if (vn < 0)
                {
                    float j = -1.35f * vn / tot;
                    a.VY -= j * ia * s; b.VY += j * ib * s;
                }
                a.VX *= 0.92f; b.VX *= 0.92f;
                if (Math.Abs(a.VY) < 25) a.VY = 0;
                if (Math.Abs(b.VY) < 25) b.VY = 0;
            }
        }

        private void GamePaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Back);
            int w = grid.ClientSize.Width, h = grid.ClientSize.Height;

            using (var b = new SolidBrush(Color.FromArgb(34, 46, 34)))
                g.FillRectangle(b, 0, gGround, w, h - gGround);
            using (var p = new Pen(Color.FromArgb(54, 72, 50), 2f))
                g.DrawLine(p, 0, gGround, w, gGround);

            if (holdSling)
            {
                using (var post = new Pen(Color.FromArgb(74, 52, 36), 8f))
                {
                    post.StartCap = LineCap.Round; post.EndCap = LineCap.Round;
                    g.DrawLine(post, gAnchor.X - 12, gGround, gAnchor.X - 8, gAnchor.Y + 6);
                    g.DrawLine(post, gAnchor.X + 12, gGround, gAnchor.X + 8, gAnchor.Y + 6);
                }
                if (gPhase <= 1 && gBird != null)
                {
                    PointF bp = gPhase == 1 ? gDrag : new PointF(gBird.X, gBird.Y);
                    using (var band = new Pen(Color.FromArgb(92, 58, 46), 4f))
                    {
                        g.DrawLine(band, gAnchor.X - 8, gAnchor.Y + 6, bp.X, bp.Y);
                        g.DrawLine(band, gAnchor.X + 8, gAnchor.Y + 6, bp.X, bp.Y);
                    }
                }
                if (gPhase == 1)
                {
                    float vx = (gAnchor.X - gDrag.X) * 13f, vy = (gAnchor.Y - gDrag.Y) * 13f;
                    float tx = gDrag.X, ty = gDrag.Y;
                    using (var dot = new SolidBrush(Color.FromArgb(120, 255, 255, 255)))
                        for (int i = 0; i < 18; i++)
                        {
                            vx *= 1f; vy += 1500f * 0.05f;
                            tx += vx * 0.05f; ty += vy * 0.05f;
                            if (ty > gGround) break;
                            g.FillEllipse(dot, tx - 2.5f, ty - 2.5f, 5, 5);
                        }
                }
            }

            foreach (var bd in gBodies)
            {
                if (bd.Kind == 0)
                {
                    var r = new RectangleF(bd.X - bd.W / 2, bd.Y - bd.H / 2, bd.W, bd.H);
                    using (var fill = new SolidBrush(Color.FromArgb(138, 98, 56))) g.FillRectangle(fill, r);
                    using (var p = new Pen(Color.FromArgb(94, 67, 38), 2f)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                }
                else if (bd.Kind == 1)
                {
                    var r = new RectangleF(bd.X - 17, bd.Y - 17, 34, 34);
                    using (var fill = new SolidBrush(Color.FromArgb(124, 191, 77))) g.FillEllipse(fill, r);
                    using (var p = new Pen(Color.FromArgb(84, 138, 50), 2f)) g.DrawEllipse(p, r);
                    using (var wb = new SolidBrush(Color.White))
                    { g.FillEllipse(wb, bd.X - 10, bd.Y - 9, 7, 7); g.FillEllipse(wb, bd.X + 3, bd.Y - 9, 7, 7); }
                    using (var kb = new SolidBrush(Color.Black))
                    { g.FillEllipse(kb, bd.X - 8, bd.Y - 7, 3, 3); g.FillEllipse(kb, bd.X + 5, bd.Y - 7, 3, 3); }
                    using (var sn = new SolidBrush(Color.FromArgb(100, 160, 62)))
                        g.FillEllipse(sn, bd.X - 6, bd.Y - 1, 12, 9);
                }
                else
                {
                    var r = new RectangleF(bd.X - 15, bd.Y - 15, 30, 30);
                    using (var fill = new SolidBrush(Color.FromArgb(214, 74, 60))) g.FillEllipse(fill, r);
                    using (var p = new Pen(Color.FromArgb(150, 48, 40), 2f)) g.DrawEllipse(p, r);
                    using (var wb = new SolidBrush(Color.White)) g.FillEllipse(wb, bd.X + 1, bd.Y - 9, 8, 8);
                    using (var kb = new SolidBrush(Color.Black)) g.FillEllipse(kb, bd.X + 4, bd.Y - 7, 4, 4);
                    using (var bk = new SolidBrush(Color.FromArgb(232, 160, 60)))
                        g.FillPolygon(bk, new PointF[] {
                            new PointF(bd.X + 13, bd.Y - 2), new PointF(bd.X + 24, bd.Y + 2), new PointF(bd.X + 13, bd.Y + 6) });
                }
            }

            if (holdQueue)
                for (int i = 0; i < gBirdsLeft; i++)
                    using (var fill = new SolidBrush(Color.FromArgb(214, 74, 60)))
                        g.FillEllipse(fill, 34 + i * 34, gGround - 26, 26, 26);

            using (var f = new Font("Segoe UI Semibold", 10.5f))
            {
                if (holdGScore)
                {
                    string s = "Popped " + gPopped + " / " + (gPopped + gPigsAlive) + "   ·   Birds " +
                        (gBirdsLeft + (gBird != null && gPhase < 3 ? 1 : 0));
                    TextRenderer.DrawText(g, s, f, new Point(20, 18), Theme.Text, TextFormatFlags.NoPadding);
                }
                if (holdAgain)
                {
                    rAgain = new Rectangle(w - 110, 14, 90, 34);
                    FillPill(g, rAgain, Theme.Pill, Theme.PillEdge, 9f);
                    CenterText(g, "Again", f, Theme.Text, rAgain);
                }
                if (gPhase == 3)
                {
                    string msg = gPigsAlive == 0 ? "The castle is cleared." : "Out of birds.";
                    using (var big = new Font("Segoe UI Semibold", 20f))
                        TextRenderer.DrawText(g, msg, big,
                            new Rectangle(0, (int)(h * 0.32), w, 50), Theme.Text,
                            TextFormatFlags.HorizontalCenter);
                    TextRenderer.DrawText(g, "press Again for a new round", f,
                        new Rectangle(0, (int)(h * 0.32) + 52, w, 30), Theme.Dim,
                        TextFormatFlags.HorizontalCenter);
                }
            }
        }

        // ---- tape: reels, counter, tracks, transport ----

        private string TrackFile(int i)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "store\\" + FieldParser.NameOf(field) + "-" + tapeTracks[i] + ".wav");
        }

        // A field is metal-only when every intention is held and each is a metal noun: then the
        // places it uses are known exactly, and the strip may say "nothing more".
        private bool MetalOnly()
        {
            if (!(holdDayFace || holdAwake || holdMetalTone || holdMetalHeard) || unheld.Count > 0 || outsideOnes.Count > 0 || wordReadings == null) return false;
            foreach (var it in field)
            {
                Reading r;
                if (!wordReadings.TryGetValue(it, out r) || !r.Held || Array.IndexOf(MetalWords.Nouns, r.Noun) < 0) return false;
            }
            return true;
        }

        // Metal: one row per held intention, each drawn as its own words say (large or small digits,
        // with or without seconds), stacked in the order of their places: what stands at the middle
        // first, then whatever stands under it. Repainted on each new second.
        sealed class MetalRow { public bool Face, Small, Seconds; public string Name, Under; public int Depth; }
        private List<MetalRow> metalRows;

        private List<MetalRow> MetalRows()
        {
            var all = new List<MetalRow>();
            foreach (var it in field)
            {
                Reading r;
                if (!wordReadings.TryGetValue(it, out r) || !r.Held) continue;
                if (r.Noun.Name != "face" && r.Noun.Name != "timer") continue;
                var row = new MetalRow { Face = r.Noun.Name == "face" };
                Match name = Regex.Match(it.Result, @"\[([\w-]+)\]");
                row.Name = name.Success ? name.Groups[1].Value : "";
                row.Under = r.Place != null && r.Place.Groups["s"].Success ? r.Place.Groups["s"].Value : null;
                if (row.Face)
                {
                    row.Small = r.Head.Groups["size"].Value == "small";
                    row.Seconds = r.Head.Groups["parts"].Value.EndsWith("seconds");
                }
                all.Add(row);
            }
            // At the middle first, in the field's order; each row followed by what stands under it.
            var ordered = new List<MetalRow>();
            Action<MetalRow, int> place = null;
            place = (row, depth) => {
                if (ordered.Contains(row)) return;
                row.Depth = depth; ordered.Add(row);
                foreach (var c in all) if (c.Under == row.Name) place(c, depth + 1);
            };
            foreach (var row in all) if (row.Under == null) place(row, 0);
            return ordered;
        }

        private void BuildMetal(Panel main)
        {
            metalRows = MetalRows();
            grid = new BufferedPanel();
            grid.Dock = DockStyle.Fill;
            grid.BackColor = Color.Black;
            grid.Paint += MetalPaint;
            main.Controls.Add(grid);
            grid.BringToFront();
            if (holdDayFace || holdAwake)
            {
                metalTimer = new Timer();
                metalTimer.Interval = 100;
                metalTimer.Tick += delegate {
                    long now = DateTime.Now.Ticks / TimeSpan.TicksPerSecond;
                    if (now != metalShown) { metalShown = now; grid.Invalidate(); }
                };
                metalTimer.Start();
                FormClosed += delegate { metalTimer.Stop(); };
            }
            if (holdMetalHeard && metalWav != null)
                Shown += delegate { PlayMetalTone(); };
        }

        private void MetalPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Black);
            int w = grid.ClientSize.Width, h = grid.ClientSize.Height;
            if (metalRows.Count == 0 && (holdMetalTone || holdMetalHeard))
            {
                string top = metalWav != null
                    ? "tone: " + metalWav.SampleRate + " Hz, " + metalWav.BitsPerSample + "-bit, stereo (" + metalWav.SampleCount + " samples)"
                    : "tone: not held";
                string sub = metalPlayResult != null
                    ? "consumed: " + metalPlayResult.ConsumedSamples + " samples of " + metalPlayResult.TotalSamples
                        + (metalPlayResult.Ok ? " (" + metalPlayResult.ElapsedMs + " ms)" : " — " + metalPlayResult.Why)
                    : (holdMetalHeard ? "ready on sound out" : "held as bytes");
                using (var f1 = new Font("Consolas", Math.Max(14f, w / 42f), FontStyle.Bold))
                using (var f2 = new Font("Consolas", Math.Max(12f, w / 56f), FontStyle.Regular))
                {
                    CenterText(g, top, f1, Color.FromArgb(235, 235, 240), new Rectangle(0, h / 2 - 42, w, 40));
                    CenterText(g, sub, f2, Color.FromArgb(140, 140, 150), new Rectangle(0, h / 2 + 6, w, 34));
                }
                return;
            }
            bool anyFace = metalRows.Exists(r => r.Face);
            var texts = new List<string>(); var fonts = new List<Font>(); var colours = new List<Color>();
            try
            {
                foreach (var row in metalRows)
                {
                    float size; string text; Color c;
                    if (row.Face)
                    {
                        size = row.Small ? w / 22f : w / 9f;
                        text = DateTime.Now.ToString(row.Seconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);
                        c = Color.FromArgb(235, 235, 240);
                    }
                    else
                    {
                        bool alone = !anyFace && metalRows.Count == 1;
                        // A timer is drawn smaller than the clock it stands under, whatever that clock's size.
                        var top = metalRows.Find(r => r.Face);
                        size = alone ? w / 9f : top != null ? (top.Small ? w / 22f : w / 9f) * 0.4f : w / 14f;
                        text = MetalWords.Awake(MetalWords.SecondsAwake()) + (alone ? "" : "  awake");
                        c = row.Depth == 0 && !anyFace ? Color.FromArgb(235, 235, 240) : Color.FromArgb(140, 140, 150);
                    }
                    texts.Add(text); fonts.Add(new Font("Consolas", Math.Max(12f, size), row.Face ? FontStyle.Bold : FontStyle.Regular)); colours.Add(c);
                }
                var heights = new List<int>(); int total = 0;
                foreach (var f in fonts) { int rh = (int)(f.GetHeight(g) * 1.35f); heights.Add(rh); total += rh; }
                int y = Math.Max(0, (h - total) / 2);
                for (int i = 0; i < texts.Count; i++)
                {
                    CenterText(g, texts[i], fonts[i], colours[i], new Rectangle(0, y, w, heights[i]));
                    y += heights[i];
                }
            }
            finally { foreach (var f in fonts) f.Dispose(); }
        }

        private void BuildTape(Panel main)
        {
            Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "store"));
            trackMs = new int[tapeTracks.Count];
            rArm = new Rectangle[tapeTracks.Count];
            for (int i = 0; i < tapeTracks.Count; i++) trackMs[i] = QueryLengthMs(TrackFile(i));

            grid = new BufferedPanel();
            grid.Dock = DockStyle.Fill;
            grid.BackColor = Theme.Back;
            grid.Paint += TapePaint;
            grid.MouseUp += TapeMouseUp;
            main.Controls.Add(grid);
            grid.BringToFront();

            tapeTimer = new Timer();
            tapeTimer.Interval = 50;
            tapeTimer.Tick += TapeTick;
            tapeTimer.Start();

            FormClosed += delegate { try { StopAll(); } catch { } };
        }

        private int QueryLengthMs(string path)
        {
            if (!File.Exists(path)) return 0;
            Mci.Send("open \"" + path + "\" type waveaudio alias q");
            Mci.Send("set q time format ms");
            string s = Mci.Query("status q length");
            Mci.Send("close q");
            int ms; int.TryParse(s, out ms);
            return ms;
        }

        private void StartRecord(int i)
        {
            if (!holdTaking || tapeState != 0) return;
            int rc = Mci.Send("open new type waveaudio alias rec");
            if (rc != 0)
            {
                MessageBox.Show(this, "The taking cannot be held — " + Mci.Err(rc), "Trio — " + FieldParser.FieldName);
                return;
            }
            Mci.Send("set rec time format ms");
            Mci.Send("set rec format tag pcm bitspersample 16 samplespersec 44100 channels 1 bytespersec 88200 alignment 2");
            rc = Mci.Send("record rec");
            if (rc != 0)
            {
                Mci.Send("close rec");
                MessageBox.Show(this, "The taking cannot be held — " + Mci.Err(rc), "Trio — " + FieldParser.FieldName);
                return;
            }
            tapeState = 1; recTrack = i; counterMs = 0;
            if (leapTaking)
            {
                ear = new Ear();
                if (ear.Open() != 0) { ear.Dispose(); ear = null; }   // no ear: the needle stays at rest
            }
            grid.Invalidate();
        }

        private void StopAll()
        {
            if (tapeState == 1)
            {
                Mci.Send("stop rec");
                string f = TrackFile(recTrack);
                try { if (File.Exists(f)) File.Delete(f); } catch { }
                Mci.Send("save rec \"" + f + "\"");
                Mci.Send("close rec");
                if (ear != null) { ear.Dispose(); ear = null; }
                needleLevel = 0;
                if (holdKeeping) trackMs[recTrack] = QueryLengthMs(f);
                else { try { File.Delete(f); } catch { } }
                recTrack = -1;
            }
            else if (tapeState == 2)
            {
                for (int i = 0; i < tapeTracks.Count; i++)
                { Mci.Send("stop t" + i); Mci.Send("close t" + i); }
            }
            tapeState = 0;
            if (grid != null) grid.Invalidate();
        }

        private void PlayAll()
        {
            if (!holdSounding || tapeState != 0) return;
            playMaxMs = 0; bool any = false;
            for (int i = 0; i < tapeTracks.Count; i++)
            {
                string f = TrackFile(i);
                if (!File.Exists(f)) continue;
                Mci.Send("open \"" + f + "\" type waveaudio alias t" + i);
                Mci.Send("set t" + i + " time format ms");
                any = true;
                if (trackMs[i] > playMaxMs) playMaxMs = trackMs[i];
            }
            if (!any) return;
            for (int i = 0; i < tapeTracks.Count; i++)
                if (File.Exists(TrackFile(i))) Mci.Send("play t" + i + " from 0");
            tapeState = 2; counterMs = 0;
            grid.Invalidate();
        }

        // A needle beside a track: an arc from quiet to loud, its last fifth red; the needle swings with level 0..1.
        private static void DrawNeedle(Graphics g, int cx, int cy, double level)
        {
            const float R = 24f;
            var arc = new RectangleF(cx - R, cy - R, R * 2, R * 2);
            using (var p = new Pen(Color.FromArgb(70, 70, 84), 3f)) g.DrawArc(p, arc, 215f, 88f);
            using (var p = new Pen(Color.FromArgb(214, 74, 60), 3f)) g.DrawArc(p, arc, 303f, 22f);
            double a = (215 + 110 * level) * Math.PI / 180;
            using (var p = new Pen(level > 0.8 ? Color.FromArgb(214, 74, 60) : Theme.Text, 2f))
            {
                p.EndCap = LineCap.Round;
                g.DrawLine(p, cx, cy, cx + (float)(Math.Cos(a) * (R + 2)), cy + (float)(Math.Sin(a) * (R + 2)));
            }
            using (var b = new SolidBrush(Color.FromArgb(116, 116, 130))) g.FillEllipse(b, cx - 3, cy - 3, 6, 6);
        }

        private void TapeTick(object sender, EventArgs e)
        {
            if (tapeState == 0) return;
            // the reels turn only in the spans the field names: while [taking], while [sounding]
            if ((tapeState == 1 && turnTaking) || (tapeState == 2 && turnSounding)) reelAngle += 0.14;
            if (tapeState == 1)
            {
                if (ear != null)
                {
                    // a VU-like swing: loudness in decibels, -48..0 dB across the arc; up fast, down slow
                    ear.Hear();
                    double db = ear.Level > 0 ? 20 * Math.Log10(ear.Level) : -96;
                    double target = Math.Max(0, Math.Min(1, (db + 48) / 48));
                    needleLevel = target > needleLevel ? target : needleLevel * 0.85 + target * 0.15;
                }
                int ms; int.TryParse(Mci.Query("status rec position"), out ms);
                counterMs = ms;
            }
            else
            {
                for (int i = 0; i < tapeTracks.Count; i++)
                    if (File.Exists(TrackFile(i)))
                    {
                        int ms; int.TryParse(Mci.Query("status t" + i + " position"), out ms);
                        counterMs = ms; break;
                    }
                if (counterMs >= playMaxMs - 60) { StopAll(); return; }
            }
            grid.Invalidate();
        }

        private static string FmtMs(int ms)
        {
            return string.Format("{0}:{1:00}.{2}", ms / 60000, (ms / 1000) % 60, (ms / 100) % 10);
        }

        private void TapePaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Back);
            int w = grid.ClientSize.Width, h = grid.ClientSize.Height;

            var face = new Rectangle(30, 20, w - 60, h - 40);
            using (var path = Rounded(new RectangleF(face.X, face.Y, face.Width, face.Height), 18f))
            {
                using (var b = new SolidBrush(Theme.Side)) g.FillPath(b, path);
                using (var p = new Pen(Color.FromArgb(46, 46, 56), 1.5f)) g.DrawPath(p, path);
            }

            int cy = 180, R = 100;
            int cx1 = w / 2 - 190, cx2 = w / 2 + 190;

            if (holdReels)
            {
                using (var tapePen = new Pen(Color.FromArgb(58, 42, 28), 3f))
                {
                    g.DrawLine(tapePen, cx1, cy + R - 4, w / 2 - 56, cy + R + 34);
                    g.DrawLine(tapePen, w / 2 - 56, cy + R + 34, w / 2 + 56, cy + R + 34);
                    g.DrawLine(tapePen, w / 2 + 56, cy + R + 34, cx2, cy + R - 4);
                }
                using (var b = new SolidBrush(Color.FromArgb(42, 42, 49)))
                {
                    g.FillEllipse(b, w / 2 - 62, cy + R + 28, 12, 12);
                    g.FillEllipse(b, w / 2 + 50, cy + R + 28, 12, 12);
                }

                for (int r2 = 0; r2 < 2; r2++)
                {
                    int cx = r2 == 0 ? cx1 : cx2;
                    using (var b = new SolidBrush(Color.FromArgb(18, 18, 24)))
                        g.FillEllipse(b, cx - R, cy - R, R * 2, R * 2);
                    using (var p = new Pen(Color.FromArgb(60, 60, 72), 4f))
                        g.DrawEllipse(p, cx - R, cy - R, R * 2, R * 2);
                    using (var b = new SolidBrush(Color.FromArgb(46, 34, 24)))
                        g.FillEllipse(b, cx - 76, cy - 76, 152, 152);
                    using (var b = new SolidBrush(Color.FromArgb(18, 18, 24)))
                        g.FillEllipse(b, cx - 34, cy - 34, 68, 68);
                    using (var pen = new Pen(Color.FromArgb(116, 116, 130), 7f))
                    {
                        pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                        for (int k = 0; k < 3; k++)
                        {
                            double a = reelAngle + k * 2.0944 + (r2 == 1 ? 0.8 : 0);
                            g.DrawLine(pen,
                                cx + (float)(Math.Cos(a) * 12), cy + (float)(Math.Sin(a) * 12),
                                cx + (float)(Math.Cos(a) * 66), cy + (float)(Math.Sin(a) * 66));
                        }
                    }
                    using (var b = new SolidBrush(Color.FromArgb(52, 52, 62)))
                        g.FillEllipse(b, cx - 14, cy - 14, 28, 28);
                }
            }

            if (holdCounter)
            {
                var box = new Rectangle(w / 2 - 78, cy + R + 54, 156, 44);
                FillPill(g, box, Color.FromArgb(11, 11, 16), Color.FromArgb(46, 46, 56), 8f);
                using (var f = new Font("Consolas", 15f, FontStyle.Bold))
                    CenterText(g, FmtMs(counterMs), f, Cals.Colors[3], box);
            }

            int laneL = w / 2 - 320, laneR = w / 2 + 320;
            int y0 = cy + R + 128;
            using (var lab = new Font("Segoe UI Semibold", 10.5f))
            using (var dimF = new Font("Segoe UI", 9.5f))
            {
                for (int i = 0; i < tapeTracks.Count; i++)
                {
                    int y = y0 + i * 56;
                    rArm[i] = new Rectangle(laneL, y - 17, 34, 34);
                    bool live = tapeState == 1 && recTrack == i;
                    if (live)
                        using (var b = new SolidBrush(Color.FromArgb(214, 74, 60)))
                            g.FillEllipse(b, rArm[i].X, rArm[i].Y, 34, 34);
                    else
                        using (var p = new Pen(Color.FromArgb(214, 74, 60), 2.5f))
                            g.DrawEllipse(p, rArm[i].X + 3, rArm[i].Y + 3, 28, 28);
                    using (var b = new SolidBrush(live ? Color.White : Color.FromArgb(214, 74, 60)))
                        g.FillEllipse(b, rArm[i].X + 12, rArm[i].Y + 12, 10, 10);

                    string nm = "Track " + tapeTracks[i];
                    TextRenderer.DrawText(g, nm, lab, new Point(laneL + 48, y - 10), Theme.Text, TextFormatFlags.NoPadding);

                    string len = trackMs[i] > 0 ? FmtMs(trackMs[i]) : "empty";
                    TextRenderer.DrawText(g, len, dimF, new Point(laneR - 60, y - 9),
                        trackMs[i] > 0 ? Theme.Dim : Theme.Faint, TextFormatFlags.NoPadding);

                    using (var p = new Pen(Theme.Line))
                        g.DrawLine(p, laneL + 150, y, laneR - 80, y);

                    if (holdNeedle) DrawNeedle(g, laneR + 44, y + 12, live ? needleLevel : 0);
                }
            }

            if (holdTransport)
            {
                int ty = y0 + tapeTracks.Count * 56 + 22;
                rPlayBtn = new Rectangle(w / 2 - 66, ty, 56, 46);
                rStopBtn = new Rectangle(w / 2 + 10, ty, 56, 46);
                FillPill(g, rPlayBtn, tapeState == 2 ? Color.FromArgb(38, 92, 60) : Theme.Pill, Theme.PillEdge, 10f);
                FillPill(g, rStopBtn, Theme.Pill, Theme.PillEdge, 10f);
                using (var f = new Font("Segoe UI", 13f))
                {
                    CenterText(g, "▶", f, tapeState == 2 ? Color.White : Theme.Text, rPlayBtn);
                    CenterText(g, "■", f, Theme.Text, rStopBtn);
                }
            }
        }

        private void TapeMouseUp(object sender, MouseEventArgs e)
        {
            for (int i = 0; i < tapeTracks.Count; i++)
                if (rArm[i].Contains(e.Location))
                {
                    if (e.Button == MouseButtons.Right)
                    {
                        if (tapeState == 0)
                        {
                            try { File.Delete(TrackFile(i)); } catch { }
                            trackMs[i] = 0;
                            grid.Invalidate();
                        }
                        return;
                    }
                    if (tapeState == 1 && recTrack == i) StopAll();
                    else StartRecord(i);
                    return;
                }
            if (holdTransport && rPlayBtn.Contains(e.Location)) PlayAll();
            else if (holdTransport && rStopBtn.Contains(e.Location)) StopAll();
        }

        // ---- instrument: sliders, readout, map, crosshair ----

        private Dictionary<string, double> SliderValues()
        {
            var v = new Dictionary<string, double>();
            foreach (var s in sliders) v[s.Name] = s.Value;
            return v;
        }

        private void InstrPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Back);
            int x = 20;

            if (holdReadout && shapers.ContainsKey(readoutName))
            {
                var sp = shapers[readoutName];
                double val = sp.F(SliderValues());
                string txt = val.ToString("0.00", CultureInfo.InvariantCulture) + (sp.Unit.Length > 0 ? " " + sp.Unit : "");
                var pill = new Rectangle(x, 30, 118, 38);
                FillPill(g, pill, Cals.Colors[3], Color.Empty, 9f);
                using (var f = new Font("Segoe UI Semibold", 11.5f))
                    CenterText(g, txt, f, Color.FromArgb(40, 34, 12), pill);
                x += 142;
            }

            if (sliders.Count > 0)
            {
                int w = header.ClientSize.Width;
                int each = (w - x - 24) / sliders.Count;
                using (var lab = new Font("Segoe UI", 9f))
                using (var labB = new Font("Segoe UI Semibold", 9f))
                {
                    for (int i = 0; i < sliders.Count; i++)
                    {
                        var s = sliders[i];
                        int sx = x + i * each;
                        int sw = each - 36;
                        TextRenderer.DrawText(g, s.Label + ":", lab, new Point(sx, 26), Theme.Dim, TextFormatFlags.NoPadding);
                        Size ls = TextRenderer.MeasureText(g, s.Label + ":", lab, Size.Empty, TextFormatFlags.NoPadding);
                        string vt = " " + s.Value.ToString("0.#", CultureInfo.InvariantCulture) + " " + s.Unit;
                        TextRenderer.DrawText(g, vt, labB, new Point(sx + ls.Width, 26), Theme.Text, TextFormatFlags.NoPadding);

                        var track = new Rectangle(sx, 60, sw, 5);
                        s.Track = new Rectangle(sx - 6, 48, sw + 12, 32);
                        FillPill(g, track, Theme.Pill, Color.Empty, 2.5f);
                        float t = (float)((s.Value - s.Min) / (s.Max - s.Min));
                        var fill = new Rectangle(sx, 60, Math.Max(4, (int)(sw * t)), 5);
                        FillPill(g, fill, Theme.Toggle, Color.Empty, 2.5f);
                        int hx = sx + (int)(sw * t);
                        using (var b = new SolidBrush(Color.White))
                            g.FillEllipse(b, hx - 8, 54, 16, 16);
                    }
                }
            }
        }

        private void InstrMouseDown(object sender, MouseEventArgs e)
        {
            for (int i = 0; i < sliders.Count; i++)
                if (sliders[i].Track.Contains(e.Location)) { activeSlider = i; InstrDrag(e.X); return; }
        }

        private void InstrMouseMove(object sender, MouseEventArgs e)
        {
            if (activeSlider >= 0) InstrDrag(e.X);
        }

        private void InstrMouseUp(object sender, MouseEventArgs e) { activeSlider = -1; }

        private void InstrDrag(int mx)
        {
            var s = sliders[activeSlider];
            int sx = s.Track.X + 6, sw = s.Track.Width - 12;
            double t = (mx - sx) / (double)sw;
            if (t < 0) t = 0; if (t > 1) t = 1;
            s.Value = Math.Round(s.Min + t * (s.Max - s.Min));
            header.Invalidate();
            grid.Invalidate();
        }

        private void MapPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Back);
            if (mapSpec == null || !shapers.ContainsKey(mapSpec.Shaper))
            {
                using (var f = new Font("Segoe UI", 12f))
                    CenterText(g, "No intention holds a map here.", f, Theme.Dim, grid.ClientRectangle);
                return;
            }
            var sp = shapers[mapSpec.Shaper];
            var area = grid.ClientRectangle;
            var plot = new Rectangle(area.X + 46, area.Y + 24, area.Width - 60, area.Height - 38);
            if (plot.Width < 20 || plot.Height < 20) return;

            var vars = SliderValues();
            double follow = 0;
            if (mapSpec.FollowVar != null)
            {
                double fv, fr;
                vars.TryGetValue(mapSpec.FollowVar, out fv);
                vars.TryGetValue(mapSpec.FollowRef, out fr);
                follow = fv - fr;
            }

            int block = 8;
            for (int py = 0; py < plot.Height; py += block)
            {
                double yv = mapSpec.Y0 + (mapSpec.Y1 - mapSpec.Y0) * ((py + block / 2.0) / plot.Height);
                for (int px = 0; px < plot.Width; px += block)
                {
                    double xv = mapSpec.X0 + (mapSpec.X1 - mapSpec.X0) * ((px + block / 2.0) / plot.Width);
                    vars[mapSpec.XVar] = xv;
                    vars[mapSpec.YVar] = yv;
                    if (mapSpec.FollowVar != null) vars[mapSpec.FollowVar] = yv + follow;
                    double v = sp.F(vars);
                    Color c = mapSpec.Beyond;
                    for (int z = 0; z < mapSpec.Zones.Count; z++)
                        if (v < mapSpec.Zones[z].UpTo) { c = mapSpec.Zones[z].Color; break; }
                    using (var b = new SolidBrush(c))
                        g.FillRectangle(b, plot.X + px, plot.Y + py,
                            Math.Min(block, plot.Width - px), Math.Min(block, plot.Height - py));
                }
            }

            using (var tick = new Font("Segoe UI", 7.5f))
            {
                for (int i = 0; i <= 8; i++)
                {
                    double xv = mapSpec.X0 + (mapSpec.X1 - mapSpec.X0) * (i / 8.0);
                    int px = plot.X + (int)(plot.Width * (i / 8.0));
                    TextRenderer.DrawText(g, Math.Round(xv).ToString(), tick, new Point(px - 8, area.Y + 6), Theme.Dim, TextFormatFlags.NoPadding);
                    double yv = mapSpec.Y0 + (mapSpec.Y1 - mapSpec.Y0) * (i / 8.0);
                    int py = plot.Y + (int)(plot.Height * (i / 8.0));
                    TextRenderer.DrawText(g, Math.Round(yv).ToString(), tick, new Point(area.X + 14, py - 6), Theme.Dim, TextFormatFlags.NoPadding);
                }
            }

            if (holdMarker2)
            {
                double mxv, myv;
                var sv = SliderValues();
                if (sv.TryGetValue(markX, out mxv) && sv.TryGetValue(markY, out myv))
                {
                    float fx = (float)((mxv - mapSpec.X0) / (mapSpec.X1 - mapSpec.X0));
                    float fy = (float)((myv - mapSpec.Y0) / (mapSpec.Y1 - mapSpec.Y0));
                    if (fx >= 0f && fx <= 1f && fy >= 0f && fy <= 1f)
                    {
                        int cx = plot.X + (int)(plot.Width * fx);
                        int cy = plot.Y + (int)(plot.Height * fy);
                        using (var pen = new Pen(Color.FromArgb(235, 255, 255, 255), 1.5f))
                        {
                            pen.DashStyle = DashStyle.Dash;
                            g.DrawLine(pen, plot.X, cy, plot.Right, cy);
                            g.DrawLine(pen, cx, plot.Y, cx, plot.Bottom);
                        }
                        using (var b = new SolidBrush(Color.White))
                            g.FillRectangle(b, cx - 4, cy - 4, 8, 8);
                    }
                }
            }
        }

        private void RedrawAll()
        {
            grid.Invalidate();
            if (header != null) header.Invalidate();
            if (side != null) side.Invalidate();
        }
    }

    static class Program
    {
        static void UseUtf8Console()
        {
            try { Console.OutputEncoding = new UTF8Encoding(false); }
            catch
            {
                try
                {
                    var s = Console.OpenStandardOutput();
                    if (s != null && s != Stream.Null)
                        Console.SetOut(new StreamWriter(s, new UTF8Encoding(false)) { AutoFlush = true });
                }
                catch { }
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (args.Length > 0 && (args[0] == "--help" || args[0] == "-h" || args[0] == "/?"))
            {
                UseUtf8Console();
                Console.WriteLine("Trio — a substrate for .trio fields");
                Console.WriteLine("  Trio.exe <field.trio>                            open a field");
                Console.WriteLine("  Trio.exe --check [--proofs] [--strict] <field>   settle and prove results headlessly (exit 0 ok, 2 unheld/broken)");
                Console.WriteLine("  Trio.exe --harvest [--all] [folder|field.trio]   scan fields for grammar gaps and unverified results");
                Console.WriteLine("  Trio.exe --play <field.trio>                     settle and play a metal tone headlessly; print strip and consumed count");
                Console.WriteLine("  Trio.exe --define <field>                        install Mother's definitions (environments) into store/mother");
                Console.WriteLine("  Trio.exe --nouns                                 list every noun and required place held by this substrate");
                Console.WriteLine("  Trio.exe --machine                               list the places this machine offers");
                return;
            }
            if (args.Length > 0 && args[0] == "--harvest")
            {
                UseUtf8Console();
                bool showAll = false;
                string target = null;
                for (int i = 1; i < args.Length; i++)
                {
                    if (args[i] == "--all") showAll = true;
                    else if (target == null) target = args[i];
                }
                if (string.IsNullOrEmpty(target)) target = Path.Combine(baseDir, "fields");
                Environment.ExitCode = Harvester.Run(target, showAll);
                return;
            }
            if (args.Length > 0 && args[0] == "--nouns")
            {
                UseUtf8Console();
                Console.WriteLine(Clause.HeldNouns(Vocabulary.All()));
                Console.WriteLine("cut — " + Clause.HeldNouns(CutWords.Nouns));
                Console.WriteLine("browser — " + Clause.HeldNouns(BrowserWords.Nouns));
                return;
            }
            if (args.Length > 0 && args[0] == "--machine")
            {
                // The machine as a place: what it offers, before any field is read.
                UseUtf8Console();
                Console.WriteLine(Machine.Statement());
                return;
            }
            if (args.Length > 0 && args[0] == "--define")
            {
                // Mother's definitions on Windows: validate the whole candidate, install only if valid.
                UseUtf8Console();
                string refusal = null;
                string held = args.Length > 1 ? MotherScope.Install(Path.GetFullPath(args[1]), out refusal) : null;
                if (args.Length < 2) refusal = "usage: Trio.exe --define <definitions.trio>";
                else refusal = held == null ? refusal : null;
                if (held != null) Console.WriteLine(held);
                else Console.WriteLine("refused, previous definitions kept (generation " + MotherScope.Generation + "): " + refusal);
                Environment.ExitCode = held != null ? 0 : 2;
                return;
            }
            bool check = args.Length > 0 && args[0] == "--check";
            bool play = args.Length > 0 && args[0] == "--play";
            bool showProofs = false;
            bool strict = false;
            string argPath = null;
            if (check)
            {
                for (int i = 1; i < args.Length; i++)
                {
                    if (args[i] == "--proofs") showProofs = true;
                    else if (args[i] == "--strict") strict = true;
                    else if (argPath == null) argPath = args[i];
                }
            }
            else if (play) argPath = args.Length > 1 ? args[1] : null;
            else if (args.Length > 0) argPath = args[0];
            string path = argPath != null ? argPath : Path.Combine(baseDir, "fields\\calendar.trio");
            if (!File.Exists(path))
            {
                if (check || play)
                {
                    UseUtf8Console();
                    Console.Error.WriteLine("No field found at: " + path);
                    Environment.ExitCode = 2;
                    return;
                }
                MessageBox.Show("No field found at:\n" + path +
                    "\n\nA substrate with nothing to hold is just an empty frame.",
                    "Trio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                path = Path.GetFullPath(path);
                if (play)
                {
                    // Headless metal tone: settle, play once, print strip and consumed count.
                    UseUtf8Console();
                    var pfield = FieldParser.Parse(path);
                    using (var form = new SubstrateForm(pfield))
                    {
                        if (form.UnheldCount == 0 && form.HasMetalSound)
                        {
                            MetalPlayResult pr = form.PlayMetalTone();
                            Console.WriteLine(FieldParser.NameOf(pfield) + ": " + form.StatusText);
                            Console.WriteLine("consumed: " + pr.ConsumedSamples + " samples of " + pr.TotalSamples + " (" + pr.ElapsedMs + " ms)");
                            if (!pr.Ok) Console.Error.WriteLine("play failed: " + pr.Why);
                            Environment.ExitCode = pr.Ok ? 0 : 2;
                            return;
                        }
                        Console.WriteLine(FieldParser.NameOf(pfield) + ": " + form.StatusText);
                        Environment.ExitCode = 2;
                    }
                    return;
                }
                if (check)
                {
                    // Headless confession + runtime result proof stage: no window, no store writes.
                    UseUtf8Console();
                    var outcome = Harvester.Evaluate(path);
                    Console.WriteLine(outcome.Name + ": " + outcome.Strip);
                    if (showProofs) Console.Write(outcome.Proofs.DetailedLines(outcome.Field, outcome.UnheldReasons));
                    bool fail = outcome.Unheld > 0 || outcome.Proofs.BrokenCount > 0 || (strict && outcome.Proofs.UnverifiedCount > 0);
                    Environment.ExitCode = fail ? 2 : 0;
                    return;
                }
                Unkept.Field = path;
                var field = FieldParser.Parse(path);
                var species = SpeciesHost.Read(field, path);
                if (species != null)
                {
                    var shown = new SpeciesForm(field, species);
                    var cut = species as CutSpecies;
                    if (cut != null) shown.Shown += delegate { foreach (var told in cut.Duplicate()) shown.Text += "  ·  " + told; };
                    Application.Run(shown);
                }
                else
                {
                    var shown = new SubstrateForm(field);
                    shown.Shown += delegate { foreach (var told in shown.Duplicate()) shown.Text += "  ·  " + told; };
                    Application.Run(shown);
                }
            }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;
                if (check || play)
                {
                    UseUtf8Console();
                    Console.Error.WriteLine("Could not open field: " + path + " — " + ex.Message);
                    return;
                }
                MessageBox.Show("Could not open field:\n" + path + "\n\n" + ex.Message,
                    "Trio - field error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
