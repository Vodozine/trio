using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace Trio
{
    class EditorSpecies : SpeciesBase
    {
        public override string Name { get { return "editor"; } }
        public override string Signature { get { return "a page of words, open to the hand"; } }
        public override string[] Extra { get { return new[] {
            "hand-holds — keeping the page, beginning a blank page",
            "the page kept as words — nothing written is lost",
            "the count of words and whether the page is held, written plainly"
        }; } }
        public override Control Build() { return new EditorPanel(); }
    }

    class EditorPanel : UserControl
    {
        readonly TextBox page = new TextBox();
        readonly Label tally = new Label();
        string path;
        bool dirty;
        public EditorPanel()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Back;
            Directory.CreateDirectory(TrioPaths.Store);
            path = TrioPaths.StoreFile("editor-page.txt");
            var top = Ui.TopBar();
            var keep = Ui.Pill("Keep", 90); var blank = Ui.Pill("Blank", 90);
            top.Controls.Add(keep); top.Controls.Add(blank);
            tally.AutoSize = true; tally.ForeColor = Theme.Text; tally.Margin = new Padding(12, 12, 0, 0);
            top.Controls.Add(tally);
            keep.Click += delegate { Save(); };
            blank.Click += delegate { page.Text = ""; dirty = true; Count(); };
            page.Multiline = true; page.ScrollBars = ScrollBars.Both; page.WordWrap = false;
            page.Dock = DockStyle.Fill; page.Font = new Font("Consolas", 11f);
            page.BackColor = Theme.Side; page.ForeColor = Theme.Text; page.BorderStyle = BorderStyle.None;
            page.AcceptsTab = true;
            page.TextChanged += delegate { dirty = true; Count(); };
            Controls.Add(page); Controls.Add(top); page.BringToFront();
            if (File.Exists(path)) { page.Text = File.ReadAllText(path); dirty = false; }
            Count();
        }
        void Save()
        {
            File.WriteAllText(path, page.Text);
            dirty = false; Count();
        }
        void Count()
        {
            string t = page.Text.Trim();
            int words = t.Length == 0 ? 0 : t.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
            tally.Text = words + " words   ·   " + (dirty ? "unkept" : "held in store\\editor-page.txt");
        }
    }

    class BoardSpecies : SpeciesBase
    {
        public override string Name { get { return "board"; } }
        public override string Signature { get { return "columns of cards — waiting, doing, done"; } }
        public override string[] Extra { get { return new[] {
            "cards living there until moved",
            "a card dragged from column to column",
            "a hand-hold inviting a new card onto waiting",
            "every card kept — its words and its column"
        }; } }
        public override Control Build() { return new BoardPanel(); }
    }

    class Card
    {
        public string Text;
        public int Col;
        public Card(string t, int c) { Text = t; Col = c; }
    }

    class BoardPanel : UserControl
    {
        readonly ListBox[] cols = new ListBox[3];
        readonly List<Card> cards = new List<Card>();
        readonly string path;
        int dragging = -1;
        static readonly string[] Names = { "Waiting", "Doing", "Done" };
        public BoardPanel()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Back;
            Directory.CreateDirectory(TrioPaths.Store);
            path = TrioPaths.StoreFile("board-memory.tsv");
            var top = Ui.TopBar();
            var plus = Ui.Pill("+ Card", 90); top.Controls.Add(plus);
            plus.Click += delegate { AddCard(); };
            top.Controls.Add(Ui.Dim("Drag a card onto another column"));
            Controls.Add(top);
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, BackColor = Theme.Back };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.4f));
            row.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++)
            {
                var lab = new Label { Text = Names[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Text };
                cols[i] = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Side, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 11f), AllowDrop = true };
                int col = i;
                cols[i].MouseDown += delegate(object s, MouseEventArgs e)
                {
                    int idx = cols[col].IndexFromPoint(e.Location);
                    if (idx < 0) return;
                    dragging = IndexOf((string)cols[col].Items[idx], col);
                    cols[col].DoDragDrop(dragging, DragDropEffects.Move);
                };
                cols[i].DragEnter += delegate(object s, DragEventArgs e) { e.Effect = DragDropEffects.Move; };
                cols[i].DragDrop += delegate(object s, DragEventArgs e)
                {
                    if (dragging < 0 || dragging >= cards.Count) return;
                    cards[dragging].Col = col; dragging = -1; PaintCards(); Save();
                };
                row.Controls.Add(lab, i, 0);
                row.Controls.Add(cols[i], i, 1);
            }
            Controls.Add(row); row.BringToFront();
            LoadCards(); PaintCards();
        }
        int IndexOf(string text, int col)
        {
            for (int i = 0; i < cards.Count; i++)
                if (cards[i].Col == col && cards[i].Text == text) return i;
            return -1;
        }
        void AddCard()
        {
            using (var dlg = new NoteDialog("New card", Theme.Purple))
            {
                if (dlg.ShowDialog(FindForm()) == DialogResult.OK && dlg.NoteText.Length > 0)
                {
                    cards.Add(new Card(dlg.NoteText, 0));
                    PaintCards(); Save();
                }
            }
        }
        void PaintCards()
        {
            for (int i = 0; i < 3; i++) cols[i].Items.Clear();
            foreach (var c in cards) cols[c.Col].Items.Add(c.Text);
        }
        void LoadCards()
        {
            if (!File.Exists(path)) return;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] p = line.Split('\t');
                if (p.Length < 2) continue;
                int col; if (!int.TryParse(p[0], out col)) continue;
                cards.Add(new Card(p[1], Math.Max(0, Math.Min(2, col))));
            }
        }
        void Save()
        {
            var lines = new List<string>();
            foreach (var c in cards) lines.Add(c.Col + "\t" + c.Text.Replace('\t', ' '));
            File.WriteAllLines(path, lines.ToArray());
        }
    }

    class SheetSpecies : SpeciesBase
    {
        public override string Name { get { return "sheet"; } }
        public override string Signature { get { return "a grid of cells, each a number or a shaper"; } }
        public override string[] Extra { get { return new[] {
            "open to the hand — a tap invites a number or a shaper beginning with =",
            "a shaper speaking other cells by name — a1, b2 — shaped by + - * / ^ ( )",
            "every cell kept — its place and its words",
            "the chosen cell's words, written plainly"
        }; } }
        public override Control Build() { return new SheetPanel(); }
    }

    class SheetPanel : UserControl
    {
        const int Cols = 8, Rows = 16;
        readonly string[,] raw = new string[Rows, Cols];
        readonly DataGridView grid = new DataGridView();
        readonly TextBox bar = new TextBox();
        readonly string path;
        int cx, cy;
        public SheetPanel()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Back;
            Directory.CreateDirectory(TrioPaths.Store);
            path = TrioPaths.StoreFile("sheet-memory.tsv");
            var top = Ui.TopBar(); top.Height = 44;
            var lab = new Label { Text = "Formula", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(8, 12, 6, 0) };
            bar.Width = 520; bar.Height = 26; bar.Margin = new Padding(4, 8, 4, 4);
            bar.BackColor = Theme.Pill; bar.ForeColor = Theme.Text; bar.BorderStyle = BorderStyle.FixedSingle;
            bar.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { raw[cy, cx] = bar.Text; Recalc(); Save(); e.Handled = true; }
            };
            top.Controls.Add(lab); top.Controls.Add(bar);
            top.Controls.Add(Ui.Dim("=A1+B1  ·  cells named A1…H16"));
            grid.Dock = DockStyle.Fill; grid.BackgroundColor = Theme.Back; grid.ForeColor = Theme.Text;
            grid.DefaultCellStyle.BackColor = Theme.Side; grid.DefaultCellStyle.ForeColor = Theme.Text;
            grid.DefaultCellStyle.SelectionBackColor = Theme.PurpleDk;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Side;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Dim;
            grid.RowHeadersDefaultCellStyle.BackColor = Theme.Side;
            grid.RowHeadersDefaultCellStyle.ForeColor = Theme.Dim;
            grid.EnableHeadersVisualStyles = false; grid.AllowUserToAddRows = false;
            grid.RowHeadersWidth = 54; grid.Font = new Font("Consolas", 10f);
            for (int c = 0; c < Cols; c++)
            {
                var col = new DataGridViewTextBoxColumn { HeaderText = ((char)('A' + c)).ToString(), Width = 88, SortMode = DataGridViewColumnSortMode.NotSortable };
                grid.Columns.Add(col);
            }
            grid.RowCount = Rows;
            for (int r = 0; r < Rows; r++) grid.Rows[r].HeaderCell.Value = (r + 1).ToString();
            grid.CellClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                cy = e.RowIndex; cx = e.ColumnIndex;
                bar.Text = raw[cy, cx] ?? "";
            };
            grid.CellEndEdit += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                var v = grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value;
                raw[e.RowIndex, e.ColumnIndex] = v == null ? "" : v.ToString();
                Recalc(); Save();
            };
            Controls.Add(grid); Controls.Add(top); grid.BringToFront();
            LoadSheet(); Recalc();
        }
        static string NameOf(int r, int c) { return ((char)('a' + c)).ToString() + (r + 1); }
        double EvalCell(int r, int c, int depth)
        {
            if (depth > 20) return 0;
            string s = raw[r, c];
            if (string.IsNullOrEmpty(s)) return 0;
            s = s.Trim();
            if (s.StartsWith("="))
            {
                var vars = new Dictionary<string, double>();
                for (int rr = 0; rr < Rows; rr++)
                    for (int cc = 0; cc < Cols; cc++)
                    {
                        if (rr == r && cc == c) continue;
                        string cell = raw[rr, cc];
                        if (string.IsNullOrEmpty(cell)) continue;
                        vars[NameOf(rr, cc)] = cell.Trim().StartsWith("=") ? EvalCell(rr, cc, depth + 1) : ParseNum(cell);
                    }
                try { return Expr.Parse(s.Substring(1))(vars); }
                catch { return 0; }
            }
            return ParseNum(s);
        }
        static double ParseNum(string s)
        {
            double n; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n) ? n : 0;
        }
        void Recalc()
        {
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Cols; c++)
                {
                    string s = raw[r, c];
                    if (string.IsNullOrEmpty(s)) { grid.Rows[r].Cells[c].Value = ""; continue; }
                    if (s.Trim().StartsWith("="))
                        grid.Rows[r].Cells[c].Value = EvalCell(r, c, 0).ToString("0.####", CultureInfo.InvariantCulture);
                    else
                        grid.Rows[r].Cells[c].Value = s;
                }
            bar.Text = raw[cy, cx] ?? "";
        }
        void LoadSheet()
        {
            if (!File.Exists(path)) return;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] p = line.Split('\t');
                if (p.Length < 3) continue;
                int r, c;
                if (!int.TryParse(p[0], out r) || !int.TryParse(p[1], out c)) continue;
                if (r >= 0 && r < Rows && c >= 0 && c < Cols) raw[r, c] = p[2];
            }
        }
        void Save()
        {
            var lines = new List<string>();
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Cols; c++)
                    if (!string.IsNullOrEmpty(raw[r, c]))
                        lines.Add(r + "\t" + c + "\t" + raw[r, c].Replace('\t', ' '));
            File.WriteAllLines(path, lines.ToArray());
        }
    }

    class FilesSpecies : SpeciesBase
    {
        public override string Name { get { return "files"; } }
        public override string Signature { get { return "the store's files, listed and movable"; } }
        public override string[] Extra { get { return new[] {
            "each file named, sized, and dated",
            "a chosen file opened, copied, or released",
            "a hand-hold stepping to the parent folder, another into a folder",
            "the present folder, written plainly"
        }; } }
        public override Control Build() { return new FilesPanel(); }
    }

    class FilesPanel : UserControl
    {
        readonly ListView list = new ListView();
        readonly Label pathLab = new Label();
        string folder;
        public FilesPanel()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Back;
            folder = TrioPaths.Store;
            var top = Ui.TopBar();
            var up = Ui.Pill("Parent", 90); var open = Ui.Pill("Open", 90);
            var copy = Ui.Pill("Copy", 90); var del = Ui.Pill("Release", 90);
            top.Controls.Add(up); top.Controls.Add(open); top.Controls.Add(copy); top.Controls.Add(del);
            pathLab.AutoSize = true; pathLab.ForeColor = Theme.Text; pathLab.Margin = new Padding(12, 12, 0, 0);
            top.Controls.Add(pathLab);
            up.Click += delegate { TryParent(); };
            open.Click += delegate { OpenChosen(); };
            copy.Click += delegate { CopyChosen(); };
            del.Click += delegate { ReleaseChosen(); };
            list.Dock = DockStyle.Fill; list.View = View.Details; list.FullRowSelect = true;
            list.BackColor = Theme.Side; list.ForeColor = Theme.Text; list.BorderStyle = BorderStyle.None;
            list.Columns.Add("Name", 360); list.Columns.Add("Size", 100); list.Columns.Add("Date", 180);
            list.DoubleClick += delegate { OpenChosen(); };
            Controls.Add(list); Controls.Add(top); list.BringToFront();
            RefreshList();
        }
        void RefreshList()
        {
            list.Items.Clear();
            pathLab.Text = folder;
            try
            {
                foreach (string d in Directory.GetDirectories(folder))
                {
                    var info = new DirectoryInfo(d);
                    var it = new ListViewItem(info.Name + " /");
                    it.SubItems.Add("folder"); it.SubItems.Add(info.LastWriteTime.ToString("g"));
                    it.Tag = info.FullName; it.ForeColor = Theme.Purple;
                    list.Items.Add(it);
                }
                foreach (string f in Directory.GetFiles(folder))
                {
                    var info = new FileInfo(f);
                    var it = new ListViewItem(info.Name);
                    it.SubItems.Add(info.Length.ToString("N0") + " B");
                    it.SubItems.Add(info.LastWriteTime.ToString("g"));
                    it.Tag = info.FullName;
                    list.Items.Add(it);
                }
            }
            catch (Exception ex) { pathLab.Text = folder + "  ·  " + ex.Message; }
        }
        string Chosen()
        {
            if (list.SelectedItems.Count == 0) return null;
            return list.SelectedItems[0].Tag as string;
        }
        void TryParent()
        {
            string root = Path.GetFullPath(TrioPaths.Store);
            string parent = Directory.GetParent(folder) == null ? folder : Directory.GetParent(folder).FullName;
            if (parent.StartsWith(root, StringComparison.OrdinalIgnoreCase) || string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
                folder = parent;
            else folder = root;
            RefreshList();
        }
        void OpenChosen()
        {
            string p = Chosen(); if (p == null) return;
            if (Directory.Exists(p))
            {
                string root = Path.GetFullPath(TrioPaths.Store);
                if (p.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { folder = p; RefreshList(); }
                return;
            }
            try { Process.Start(p); } catch { }
        }
        void CopyChosen()
        {
            string p = Chosen(); if (p == null || Directory.Exists(p)) return;
            string dest = Path.Combine(folder, Path.GetFileNameWithoutExtension(p) + "-copy" + Path.GetExtension(p));
            try { File.Copy(p, dest, false); RefreshList(); } catch { }
        }
        void ReleaseChosen()
        {
            string p = Chosen(); if (p == null) return;
            try
            {
                if (Directory.Exists(p)) Directory.Delete(p, false);
                else File.Delete(p);
                RefreshList();
            }
            catch { }
        }
    }

    class DeskSpecies : SpeciesBase
    {
        public override string Name { get { return "desk"; } }
        public override string Signature { get { return "the fields of this substrate, each a door"; } }
        public override string[] Extra { get { return new[] {
            "a tap opening that field in its own window",
            "the count of fields found, written plainly"
        }; } }
        public override Control Build() { return new DeskPanel(); }
    }

    class DeskPanel : UserControl
    {
        public DeskPanel()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Back;
            var wrap = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), BackColor = Theme.Back, AutoScroll = true };
            string dir = TrioPaths.Fields;
            int n = 0;
            if (Directory.Exists(dir))
            {
                foreach (string f in Directory.GetFiles(dir, "*.trio"))
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    var b = new Button {
                        Text = name, Width = 160, Height = 72, FlatStyle = FlatStyle.Flat,
                        BackColor = Theme.Pill, ForeColor = Theme.Text, Margin = new Padding(10),
                        Font = new Font("Segoe UI Semibold", 12f)
                    };
                    string path = f;
                    b.Click += delegate { Launch(path); };
                    wrap.Controls.Add(b); n++;
                }
            }
            var tally = new Label {
                AutoSize = true, ForeColor = Theme.Dim, Text = n + " fields found",
                Margin = new Padding(12, 18, 0, 0), Font = new Font("Segoe UI", 10f)
            };
            wrap.Controls.Add(tally);
            Controls.Add(wrap);
        }
        static void Launch(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo {
                    FileName = Path.Combine(TrioPaths.BaseDir, "Trio.exe"),
                    Arguments = "\"" + path + "\"",
                    WorkingDirectory = TrioPaths.BaseDir
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open that field — " + ex.Message, "Trio — desk");
            }
        }
    }
}
