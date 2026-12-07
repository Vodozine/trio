// cut's WinForms view. Composition semantics live in CutModel/CutField/CutMedia.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Trio
{
    public sealed class CutPanel : UserControl
    {
        CutHistory history;
        readonly ListBox bin = new ListBox();
        readonly ListBox checks = new ListBox();
        readonly PictureBox preview = new PictureBox();
        readonly CutTimeline timeline = new CutTimeline();
        readonly ComboBox track = new ComboBox();
        readonly ComboBox whereScope = new ComboBox(), whereBinding = new ComboBox();
        readonly ListBox whereDefinitions = new ListBox();
        readonly Label whereResolved = new Label();
        bool refreshingWhere;
        readonly Dictionary<string, NumericUpDown> numbers = new Dictionary<string, NumericUpDown>();
        readonly TextBox title = new TextBox();
        readonly Label status = new Label(), time = new Label(), selection = new Label();
        readonly ProgressBar progress = new ProgressBar();
        readonly CheckBox snap = new CheckBox(), ripple = new CheckBox();
        readonly System.Windows.Forms.Timer scrubTimer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer playTimer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer autosaveTimer = new System.Windows.Forms.Timer();
        readonly ToolTip tips = new ToolTip();
        readonly Dictionary<string, Bitmap> thumbnails = new Dictionary<string, Bitmap>();
        readonly Dictionary<string, float[]> waves = new Dictionary<string, float[]>();
        readonly Dictionary<string, long> sourceFrames = new Dictionary<string, long>();
        readonly string sessionFolder = Path.Combine(Path.GetTempPath(), "Trio-cut-" + Guid.NewGuid().ToString("N"));
        readonly string recoveryFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Trio", "cut", "recovery");
        string recoveryPath, filePath, selectedId, playbackFolder, audioAlias;
        long playhead, sourceIn, sourceOut = -1;
        int revision, previewGeneration, documentGeneration;
        bool dirtyNow; bool dirty { get { return dirtyNow; } set { if (dirtyNow != value) { dirtyNow = value; Unkept.Tell(value, recoveryPath); } } }
        bool updating, busy, playing, disposed, recoveryOffered, autosaving;
        CancellationTokenSource operationCancel, previewCancel;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly object workersGate = new object();
        readonly HashSet<Task> workers = new HashSet<Task>();
        readonly object recoveryGate = new object();
        readonly Dictionary<string, int> recoveryVersions = new Dictionary<string, int>();
        readonly SemaphoreSlim visualsGate = new SemaphoreSlim(2);
        readonly object playbackGate = new object();
        readonly Dictionary<long, Bitmap> playbackImages = new Dictionary<long, Bitmap>();
        CancellationTokenSource readAheadCancel;
        bool buffering, timerResolution;
        long displayedFrame = -1;
        // CPU paint-completion/device-clock telemetry, not display scanout or acoustic capture.
        internal event Action<long, long, long> PlaybackPresented;
        ToolStripButton playButton, cancelButton;
        CutProject Project { get { return history.Current; } }
        CutClip Selected { get { return Project.Clips.Find(c => c.Id == selectedId); } }

        public CutPanel(CutProject project) : this(project, null) { }
        // path: the field this film was read from, when the field keeps itself; Save freezes into it.
        public CutPanel(CutProject project, string path)
        {
            if (project == null) throw new ArgumentNullException("project");
            filePath = path;
            history = new CutHistory(project);
            recoveryPath = Path.Combine(recoveryFolder, Guid.NewGuid().ToString("N") + ".trio");
            Dock = DockStyle.Fill; BackColor = Color.FromArgb(24, 27, 33); ForeColor = Color.Gainsboro;
            Font = new Font("Segoe UI", 9F); MinimumSize = new Size(760, 540);
            BuildView();
            preview.Paint += delegate {
                var observer = PlaybackPresented;
                if (observer == null || !playing || audioAlias == null || displayedFrame < 0) return;
                long timestamp = Stopwatch.GetTimestamp(), milliseconds;
                if (long.TryParse(Mci("status " + audioAlias + " position"), out milliseconds)) observer(displayedFrame, milliseconds, timestamp);
            };
            scrubTimer.Interval = 160; scrubTimer.Tick += delegate { scrubTimer.Stop(); RenderPreview(); };
            playTimer.Interval = 5; playTimer.Tick += delegate { PlaybackTick(); };
            autosaveTimer.Interval = 30000; autosaveTimer.Tick += delegate { Autosave(); }; autosaveTimer.Start();
            timeline.Seek += delegate(long frame) { StopPlayback(); Seek(frame); };
            timeline.SelectClip += delegate(string id) { selectedId = id; UpdateInspector(); SelectWhereScope("clip:" + id); };
            timeline.MoveClip += delegate(string id, long frame, string lane) { Guard(delegate { Edit(delegate(CutProject p) { return CutEdits.Move(p, id, frame, lane); }); }); };
            bin.SelectedIndexChanged += delegate { sourceIn = 0; sourceOut = -1; ShowSourceRange(); var a = bin.SelectedItem as AssetItem; if (!updating && a != null) SelectWhereScope("asset:" + a.Asset.Id); };
            track.SelectedIndexChanged += delegate { var t = track.SelectedItem as TrackItem; if (!updating && t != null) SelectWhereScope("track:" + t.Track.Id); };
            RefreshProject();
        }

        void BuildView()
        {
            var tools = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, BackColor = Color.FromArgb(38, 42, 50), ForeColor = ForeColor, AutoSize = true };
            AddTool(tools, "Import", Import); AddTool(tools, "Open", Open); AddTool(tools, "Save", delegate { Save(false); }); AddTool(tools, "Save as", delegate { Save(true); });
            tools.Items.Add(new ToolStripSeparator()); AddTool(tools, "Undo", Undo); AddTool(tools, "Redo", Redo);
            tools.Items.Add(new ToolStripSeparator()); AddTool(tools, "Export MP4", Export);
            cancelButton = AddTool(tools, "Cancel task", delegate { if (operationCancel != null) operationCancel.Cancel(); }); cancelButton.Enabled = false;
            AddTool(tools, "Recover", Recover);
            AddTool(tools, "Dismiss recovery", DeclineRecovery);
            var transport = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(4), WrapContents = false };
            ButtonTo(transport, "|<", delegate { StopPlayback(); Seek(0); }); ButtonTo(transport, "< frame", delegate { Step(-1); });
            var playTools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, BackColor = BackColor, ForeColor = ForeColor };
            playButton = AddTool(playTools, "Play", TogglePlayback); transport.Controls.Add(playTools);
            ButtonTo(transport, "frame >", delegate { Step(1); });
            time.AutoSize = true; time.Padding = new Padding(8, 6, 8, 0); transport.Controls.Add(time);
            snap.Text = "Snap"; snap.Checked = true; snap.AutoSize = true; transport.Controls.Add(snap);
            ripple.Text = "Ripple delete"; ripple.AutoSize = true; transport.Controls.Add(ripple);
            snap.CheckedChanged += delegate { timeline.Snapping = snap.Checked; };
            var body = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6, BackColor = BackColor, Size = new Size(1000, 650), SplitterDistance = 380 };
            var left = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1000, 380), SplitterDistance = 205, SplitterWidth = 6 };
            var right = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(790, 380), SplitterDistance = 510, SplitterWidth = 6 };
            var media = new Panel { Dock = DockStyle.Fill };
            bin.Dock = DockStyle.Fill; bin.BackColor = Color.FromArgb(32, 36, 43); bin.ForeColor = ForeColor; bin.BorderStyle = BorderStyle.None;
            var mediaActions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 108, AutoScroll = true };
            ButtonTo(mediaActions, "Add at cursor", AddAsset); ButtonTo(mediaActions, "Source in/out", SourceRange); ButtonTo(mediaActions, "Relink", Relink);
            ButtonTo(mediaActions, "Source preview", PreviewSource);
            media.Controls.Add(bin); media.Controls.Add(mediaActions); media.Controls.Add(Heading("MEDIA BIN")); left.Panel1.Controls.Add(media);
            preview.Dock = DockStyle.Fill; preview.BackColor = Color.Black; preview.SizeMode = PictureBoxSizeMode.Zoom;
            right.Panel1.Controls.Add(preview); right.Panel1.Controls.Add(Heading("COMPOSITION PREVIEW"));
            right.Panel2.Controls.Add(BuildInspector()); left.Panel2.Controls.Add(right); body.Panel1.Controls.Add(left);
            var timelineTools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, WrapContents = false, AutoScroll = true };
            ButtonTo(timelineTools, "Split (S)", Split); ButtonTo(timelineTools, "Delete", Delete); ButtonTo(timelineTools, "Dissolve", Dissolve);
            ButtonTo(timelineTools, "+ Video", delegate { AddTrack("video"); }); ButtonTo(timelineTools, "+ Audio", delegate { AddTrack("audio"); });
            ButtonTo(timelineTools, "+ Title", AddTitle); ButtonTo(timelineTools, "Link", LinkSelection); ButtonTo(timelineTools, "Unlink", UnlinkSelection);
            ButtonTo(timelineTools, "Zoom +", delegate { timeline.Zoom *= 1.4; timeline.UpdateExtent(); }); ButtonTo(timelineTools, "Zoom -", delegate { timeline.Zoom /= 1.4; timeline.UpdateExtent(); });
            timeline.Dock = DockStyle.Fill; timeline.Snapping = true; timeline.Thumbs = thumbnails; timeline.Waves = waves; timeline.SourceFrames = sourceFrames;
            body.Panel2.Controls.Add(timeline); body.Panel2.Controls.Add(timelineTools);
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 86 };
            checks.Dock = DockStyle.Right; checks.Width = 400; checks.BackColor = BackColor; checks.ForeColor = ForeColor; checks.BorderStyle = BorderStyle.None;
            checks.HorizontalScrollbar = true; tips.SetToolTip(checks, "Named structural and result checks. Output promises stay pending until independently verified.");
            status.Dock = DockStyle.Fill; status.Padding = new Padding(8); status.Text = "Ready";
            progress.Dock = DockStyle.Bottom; progress.Height = 7; bottom.Controls.Add(status); bottom.Controls.Add(checks); bottom.Controls.Add(progress);
            Controls.Add(body); Controls.Add(transport); Controls.Add(tools); Controls.Add(bottom);
            tips.SetToolTip(timeline, "Click ruler to seek; click clip to select; drag to reorder/move tracks. S splits, Delete removes. Ctrl+S saves; Ctrl+Z/Y history. Space plays.");
        }

        Control BuildInspector()
        {
            var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(6) };
            panel.Controls.Add(Heading("INSPECTOR (project frames)")); selection.AutoSize = true; panel.Controls.Add(selection);
            track.Width = 220; track.DropDownStyle = ComboBoxStyle.DropDownList; panel.Controls.Add(track);
            foreach (string name in new[] { "Start", "Source in", "Length", "Gain", "Opacity", "X", "Y", "Scale", "Fade in", "Fade out" })
            {
                var row = new FlowLayoutPanel { Width = 235, Height = 28, WrapContents = false };
                row.Controls.Add(new Label { Text = name, Width = 85, Padding = new Padding(0, 5, 0, 0) });
                bool scalar = name == "Gain" || name == "Opacity" || name == "Scale";
                var number = new NumericUpDown { Width = 135, Maximum = scalar ? 100 : 1000000000, Minimum = name == "X" || name == "Y" ? -1000000 : 0, DecimalPlaces = scalar || name == "X" || name == "Y" ? 3 : 0, Increment = scalar ? .05M : 1M };
                if (name == "Opacity") number.Maximum = 1; if (name == "Scale") number.Minimum = .001M;
                numbers.Add(name, number); row.Controls.Add(number); panel.Controls.Add(row);
            }
            tips.SetToolTip(numbers["Gain"], "Gain affects audio-lane clips. Select the linked audio clip to change a video's sound level.");
            title.Width = 220; title.Multiline = true; title.Height = 48; panel.Controls.Add(new Label { Text = "Title text", AutoSize = true }); panel.Controls.Add(title);
            ButtonTo(panel, "Apply clip changes", ApplyInspector);
            ButtonTo(panel, "Trim in to cursor (I)", TrimIn); ButtonTo(panel, "Trim out at cursor (O)", TrimOut);
            ButtonTo(panel, "Toggle selected track mute", ToggleMute);
            ButtonTo(panel, "Track earlier in stack", delegate { ReorderTrack(-1); });
            ButtonTo(panel, "Track later in stack", delegate { ReorderTrack(1); });
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var clipTab = new TabPage("Clip") { BackColor = BackColor, ForeColor = ForeColor };
            var placesTab = new TabPage("Places") { BackColor = BackColor, ForeColor = ForeColor };
            clipTab.Controls.Add(panel); placesTab.Controls.Add(BuildPlaces()); tabs.TabPages.Add(clipTab); tabs.TabPages.Add(placesTab);
            return tabs;
        }
        Control BuildPlaces()
        {
            var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(6) };
            panel.Controls.Add(new Label { Text = "Definition scope / intention", AutoSize = true });
            whereScope.Width = 220; whereScope.DropDownStyle = ComboBoxStyle.DropDownList; panel.Controls.Add(whereScope);
            whereScope.SelectedIndexChanged += delegate { if (!refreshingWhere) RefreshWhereDetails(); };
            ButtonTo(panel, "Edit definitions", EditWhereDefinitions);
            panel.Controls.Add(new Label { Text = "Visible names (local / global)", AutoSize = true });
            whereDefinitions.Size = new Size(220, 115); whereDefinitions.HorizontalScrollbar = true; panel.Controls.Add(whereDefinitions);
            panel.Controls.Add(new Label { Text = "there binding (blank = legacy prose)", AutoSize = true });
            whereBinding.Width = 220; whereBinding.DropDownStyle = ComboBoxStyle.DropDownList; panel.Controls.Add(whereBinding);
            whereBinding.SelectedIndexChanged += delegate { if (!refreshingWhere) ShowResolvedPlace(); };
            ButtonTo(panel, "Apply binding", delegate { var scope = whereScope.SelectedItem as PlaceScope; if (scope != null && scope.Key != "global") ApplyWhere(scope.Key, null, Convert.ToString(whereBinding.SelectedItem)); });
            whereResolved.AutoSize = true; whereResolved.MaximumSize = new Size(220, 0); panel.Controls.Add(whereResolved);
            tips.SetToolTip(whereDefinitions, "Definitions name existing places. They do not create tracks or clips. Edit definitions also lets you change the binding atomically.");
            return panel;
        }
        // Scope adapters only expose model data; parsing, resolution and validation stay in CutWhere.
        sealed class PlaceScope
        {
            internal string Key, Label, Reference;
            internal List<CutBinding> Definitions;
            internal Action<List<CutBinding>, string> Replace;
            public override string ToString() { return Label; }
        }
        static List<PlaceScope> PlaceScopes(CutProject p)
        {
            var scopes = new List<PlaceScope> {
                new PlaceScope { Key = "global", Label = "Global (all intentions)", Reference = "", Definitions = p.GlobalWheres, Replace = (d, r) => p.GlobalWheres = d },
                new PlaceScope { Key = "cut", Label = "Cut intention", Reference = p.Where, Definitions = p.Wheres, Replace = (d, r) => { p.Wheres = d; p.Where = r; } }
            };
            foreach (var item in p.Assets) { var a = item; scopes.Add(new PlaceScope { Key = "asset:" + a.Id, Label = "Asset: " + a.Id, Reference = a.Where, Definitions = a.Wheres, Replace = (d, r) => { a.Wheres = d; a.Where = r; } }); }
            foreach (var item in p.Tracks) { var t = item; scopes.Add(new PlaceScope { Key = "track:" + t.Id, Label = "Track: " + t.Id, Reference = t.Where, Definitions = t.Wheres, Replace = (d, r) => { t.Wheres = d; t.Where = r; } }); }
            foreach (var item in p.Clips) { var c = item; scopes.Add(new PlaceScope { Key = "clip:" + c.Id, Label = "Clip: " + c.Id, Reference = c.Where, Definitions = c.Wheres, Replace = (d, r) => { c.Wheres = d; c.Where = r; } }); }
            for (int i = 0; i < p.Promises.Count; i++) { var pr = p.Promises[i]; scopes.Add(new PlaceScope { Key = "promise:" + i, Label = "Promise: " + pr.Name, Reference = pr.Where, Definitions = pr.Wheres, Replace = (d, r) => { pr.Wheres = d; pr.Where = r; } }); }
            return scopes;
        }
        void RefreshWhere()
        {
            var old = whereScope.SelectedItem as PlaceScope; string key = old == null ? "global" : old.Key;
            refreshingWhere = true; whereScope.Items.Clear(); foreach (var s in PlaceScopes(Project)) whereScope.Items.Add(s);
            refreshingWhere = false; SelectWhereScope(key);
        }
        void SelectWhereScope(string key)
        {
            int index = whereScope.Items.Cast<PlaceScope>().ToList().FindIndex(s => s.Key == key);
            refreshingWhere = true; whereScope.SelectedIndex = index < 0 ? 0 : index; refreshingWhere = false; RefreshWhereDetails();
        }
        void RefreshWhereDetails()
        {
            var scope = whereScope.SelectedItem as PlaceScope; if (scope == null) return;
            refreshingWhere = true; whereDefinitions.Items.Clear(); whereBinding.Items.Clear(); whereBinding.Items.Add("");
            foreach (var b in scope.Definitions) { whereDefinitions.Items.Add((scope.Key == "global" ? "global: " : "local: ") + CutWhere.Definition(b)); whereBinding.Items.Add(b.Name); }
            if (scope.Key != "global") foreach (var b in Project.GlobalWheres) { whereDefinitions.Items.Add("global: " + CutWhere.Definition(b)); if (!whereBinding.Items.Contains(b.Name)) whereBinding.Items.Add(b.Name); }
            string reference = scope.Reference ?? ""; if (!whereBinding.Items.Contains(reference)) whereBinding.Items.Add(reference);
            whereBinding.SelectedItem = reference; whereBinding.Enabled = scope.Key != "global";
            refreshingWhere = false; ShowResolvedPlace();
        }
        void ShowResolvedPlace()
        {
            var scope = whereScope.SelectedItem as PlaceScope; if (scope == null) return;
            string reference = Convert.ToString(whereBinding.SelectedItem);
            string prefix = reference == (scope.Reference ?? "") ? "Saved binding: " : "Proposed binding (apply to save): ";
            if (scope.Key == "global") whereResolved.Text = "Global names are visible in every intention.";
            else if (reference.Length == 0) whereResolved.Text = prefix + "legacy prose; no named place reference.";
            else {
                var b = CutWhere.Resolve(Project, scope.Definitions, reference);
                whereResolved.Text = prefix + reference + (b == null ? " — undefined in " + scope.Label : " — " + (scope.Definitions.Contains(b) ? "local" : "global") + "\nResolved place: " + CutWhere.Definition(b).Substring(b.Name.Length + 3));
            }
            var errors = CutWhere.Check(Project);
            if (errors.Count > 0) whereResolved.Text += "\nUnmet place checks are listed below the timeline.";
        }
        void EditWhereDefinitions()
        {
            var scope = whereScope.SelectedItem as PlaceScope; if (scope == null) return;
            ShowDefinitions(scope.Label + " — where", scope.Definitions.Select(b => new[] { b.Name, CutWhere.Definition(b).Substring(b.Name.Length + 3) }),
                scope.Key == "global" ? null : scope.Reference, (rows, reference) => ApplyWhere(scope.Key, rows, reference));
        }
        void ApplyWhere(string key, List<string[]> rows, string reference)
        {
            Edit(delegate(CutProject p) {
                var next = CutModel.Clone(p); var scope = PlaceScopes(next).Find(s => s.Key == key);
                if (scope == null) throw new ArgumentException("The intention no longer exists: " + key);
                var definitions = rows == null ? scope.Definitions : rows.Select((row, i) => CutWhere.ParseDefinition(row[0] + " = " + row[1], "where:" + scope.Label + ": row " + (i + 1))).ToList();
                scope.Replace(definitions, reference ?? "");
                var previousErrors = new HashSet<string>(CutWhere.Check(p).Where(c => c.State == "unmet").Select(c => c.Name + c.Detail));
                var invalid = CutWhere.Check(next).FirstOrDefault(c => c.State == "unmet" && !previousErrors.Contains(c.Name + c.Detail));
                if (invalid != null) throw new ArgumentException(invalid.Name + ": " + invalid.Detail);
                return next;
            });
        }
        Label Heading(string text) { return new Label { Text = text, Dock = DockStyle.Top, Height = 27, Padding = new Padding(5), AutoSize = false, ForeColor = Color.FromArgb(139, 190, 225) }; }
        ToolStripButton AddTool(ToolStrip bar, string text, Action action) { var b = new ToolStripButton(text); b.Click += delegate { Guard(action); }; bar.Items.Add(b); return b; }
        void ButtonTo(Control parent, string text, Action action) { var b = new Button { Text = text, AutoSize = true, Height = 28, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(45, 50, 60), ForeColor = Color.White, Margin = new Padding(2) }; b.Click += delegate { Guard(action); }; parent.Controls.Add(b); }
        void Guard(Action action) { try { action(); } catch (Exception ex) { Error(ex); } }
        void Error(Exception ex) { if (ex is OperationCanceledException) { status.Text = "Task cancelled. Composition retained."; return; } status.Text = "Error: " + ex.Message; tips.SetToolTip(status, ex.ToString()); }
        string Id(string prefix) { return prefix + Guid.NewGuid().ToString("N").Substring(0, 12); }
        void Post(Action action, Action dropped = null) { if (disposed || !IsHandleCreated) { if (dropped != null) dropped(); return; } try { BeginInvoke(new Action(delegate { if (!disposed) Guard(action); else if (dropped != null) dropped(); })); } catch (InvalidOperationException) { if (dropped != null) dropped(); } }
        void RunWorker(Action action)
        {
            Task task = null;
            task = new Task(delegate {
                try { action(); }
                finally { lock (workersGate) workers.Remove(task); }
            });
            lock (workersGate) workers.Add(task);
            task.Start(TaskScheduler.Default);
        }
        void DrainWorkers()
        {
            // Workers never synchronously invoke the UI. Once disposed, Post drops callbacks.
            // Cancellation is not cleanup: let media finally blocks reap owned child processes
            // before the application's main thread exits and abandons thread-pool workers.
            Task[] pending; lock (workersGate) pending = workers.ToArray();
            try { Task.WaitAll(pending); }
            catch (AggregateException ex) { Trace.TraceError("cut worker shutdown: " + ex.Flatten()); }
        }
        protected override void OnLoad(EventArgs e) { base.OnLoad(e); Guard(delegate { if (!recoveryOffered) { recoveryOffered = true; if (DiscoverRecovery().Length > 0) status.Text = "Autosaved work is available. Choose Recover to review it, or Dismiss recovery to leave it untouched."; foreach (var a in Project.Assets) if (File.Exists(a.Path)) QueueAssetVisual(a); } Seek(playhead); }); }
        string[] DiscoverRecovery() { Directory.CreateDirectory(recoveryFolder); return Directory.GetFiles(recoveryFolder, "*.trio"); }
        void DeclineRecovery() { recoveryOffered = true; status.Text = "Recovery dismissed. Autosaved files remain available through Recover."; }
        void RefreshProject()
        {
            updating = true;
            string assetId = (bin.SelectedItem as AssetItem) == null ? null : ((AssetItem)bin.SelectedItem).Asset.Id;
            bin.Items.Clear(); foreach (var a in Project.Assets) { int i = bin.Items.Add(new AssetItem(a)); if (a.Id == assetId) bin.SelectedIndex = i; }
            if (bin.SelectedIndex < 0 && bin.Items.Count > 0) bin.SelectedIndex = 0;
            track.Items.Clear(); foreach (var t in Project.Tracks.OrderBy(t => t.Order)) track.Items.Add(new TrackItem(t));
            checks.Items.Clear();
            try { foreach (var c in CutModel.Validate(Project).Concat(CutModel.CheckPromises(Project)).GroupBy(c => c.Name + c.State + c.Detail).Select(g => g.First())) checks.Items.Add(c.Name + " — " + c.State + ": " + c.Detail); }
            catch (Exception ex) { checks.Items.Add("Validation error: " + ex.Message); }
            timeline.Project = Project; timeline.Playhead = playhead; timeline.SelectedId = selectedId; timeline.UpdateExtent();
            UpdateInspector(); updating = false; RefreshWhere(); UpdateTime();
        }
        void UpdateInspector()
        {
            var c = Selected; selection.Text = c == null ? "Select a timeline clip" : c.Id + (string.IsNullOrEmpty(c.LinkId) ? "" : " (linked)");
            timeline.SelectedId = selectedId; timeline.Invalidate();
            foreach (var input in numbers.Values) input.Enabled = c != null; title.Enabled = c != null;
            if (c == null) { title.Clear(); return; }
            SetNumber("Start", c.Start); SetNumber("Source in", c.In); SetNumber("Length", c.Length); SetNumber("Gain", c.Gain); SetNumber("Opacity", c.Opacity);
            SetNumber("X", c.X); SetNumber("Y", c.Y); SetNumber("Scale", c.Scale); SetNumber("Fade in", c.FadeIn); SetNumber("Fade out", c.FadeOut); title.Text = c.Text ?? "";
            for (int i = 0; i < track.Items.Count; i++) if (((TrackItem)track.Items[i]).Track.Id == c.TrackId) track.SelectedIndex = i;
        }
        void SetNumber(string name, double value) { var n = numbers[name]; n.Value = Math.Max(n.Minimum, Math.Min(n.Maximum, (decimal)value)); }
        long N(string name) { return (long)numbers[name].Value; }
        double D(string name) { return (double)numbers[name].Value; }
        // The dialog edits declaration text only. The caller resolves and validates
        // the complete candidate through the shared model before committing history.
        void ShowDefinitions(string caption, IEnumerable<string[]> definitions, string reference, Action<List<string[]>, string> apply)
        {
            using (var form = new Form { Text = caption, Size = new Size(640, 430), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false })
            {
                var grid = new DataGridView { Dock = DockStyle.Fill, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                    AllowUserToAddRows = true, AllowUserToDeleteRows = true, RowHeadersWidth = 28 };
                grid.Columns.Add("Alias", "Place name"); grid.Columns.Add("Place", "Place definition");
                foreach (var pair in definitions) grid.Rows.Add(pair[0], pair[1]);
                var explanation = new Label { Dock = DockStyle.Top, Height = 68, Padding = new Padding(8),
                    Text = "Places: workspace, shelf, timeline, track \"id\", clip \"id\"; optionally in parent-name. Names bind existing places. Delete a row to release it. Definitions and the there binding below apply together." };
                var referenceRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 32, Visible = reference != null };
                var referenceInput = new TextBox { Width = 260, Text = reference ?? "" };
                referenceRow.Controls.Add(new Label { Text = "there (blank = legacy)", AutoSize = true }); referenceRow.Controls.Add(referenceInput);
                var message = new Label { Dock = DockStyle.Bottom, Height = 60, Padding = new Padding(8), ForeColor = Color.DarkRed };
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 38, FlowDirection = FlowDirection.RightToLeft };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
                var save = new Button { Text = "Apply definitions", AutoSize = true }; buttons.Controls.Add(cancel); buttons.Controls.Add(save);
                save.Click += delegate {
                    try {
                        grid.EndEdit(); var rows = new List<string[]>();
                        foreach (DataGridViewRow row in grid.Rows) if (!row.IsNewRow) {
                            string name = Convert.ToString(row.Cells[0].Value).Trim(), place = Convert.ToString(row.Cells[1].Value).Trim();
                            if (name.Length == 0 && place.Length == 0) continue;
                            rows.Add(new[] { name, place });
                        }
                        apply(rows, referenceInput.Text.Trim()); form.DialogResult = DialogResult.OK; form.Close();
                    } catch (Exception ex) { message.Text = ex.Message; }
                };
                form.Controls.Add(grid); form.Controls.Add(explanation); form.Controls.Add(referenceRow); form.Controls.Add(message); form.Controls.Add(buttons);
                form.CancelButton = cancel; form.ShowDialog(this);
            }
        }
        void Edit(Func<CutProject, CutProject> edit)
        {
            if (busy) throw new InvalidOperationException("Wait for the running task or cancel it before editing.");
            StopPlayback(); var next = edit(Project); if (next == null) return;
            var before = new HashSet<string>(CutModel.Validate(Project).Where(c => c.State == "unmet" || c.State == "unsupported").Select(c => c.Name + c.Detail));
            var invalid = CutModel.Validate(next).FirstOrDefault(c => (c.State == "unmet" || c.State == "unsupported") && !c.Name.StartsWith("promise", StringComparison.Ordinal) && !before.Contains(c.Name + c.Detail));
            if (invalid != null) throw new InvalidOperationException(invalid.Name + ": " + invalid.Detail);
            history.Apply(next); Changed();
        }
        void Changed()
        {
            dirty = true; revision++; ClearPlayback(); RefreshProject(); Seek(playhead); status.Text = "Edited — unsaved. Autosave every 30 seconds.";
        }
        void Undo() { if (busy) return; StopPlayback(); if (history.Undo()) Changed(); }
        void Redo() { if (busy) return; StopPlayback(); if (history.Redo()) Changed(); }
        void Split() { var c = Selected; if (c == null) return; Edit(p => CutEdits.Split(p, c.Id, playhead)); }
        void Delete() { var c = Selected; if (c == null) return; Edit(p => CutEdits.Remove(p, c.Id, ripple.Checked)); }
        void TrimIn() { var c = Selected; if (c == null) return; long delta = playhead - c.Start; if (delta < 0 || delta >= c.Length) throw new InvalidOperationException("Place the cursor inside the selected clip."); Edit(p => CutEdits.Move(LinkedTrim(p, c.Id, c.In + delta, c.Length - delta), c.Id, playhead, c.TrackId)); }
        void TrimOut() { var c = Selected; if (c == null) return; long len = playhead - c.Start; if (len <= 0 || len > c.Length) throw new InvalidOperationException("Place the cursor after the first frame and at or before the end of the selected clip."); Edit(p => LinkedTrim(p, c.Id, c.In, len)); }
        static CutProject LinkedTrim(CutProject p, string id, long sourceIn, long length)
        {
            return CutEdits.Trim(p, id, sourceIn, length);
        }
        void ApplyInspector()
        {
            var c = Selected; var lane = track.SelectedItem as TrackItem; if (c == null || lane == null) return;
            Edit(delegate(CutProject p) {
                p = LinkedTrim(p, c.Id, N("Source in"), N("Length"));
                p = CutEdits.Move(p, c.Id, N("Start"), lane.Track.Id);
                var target = p.Clips.Find(x => x.Id == c.Id); target.Gain = D("Gain"); target.Opacity = D("Opacity"); target.X = D("X"); target.Y = D("Y"); target.Scale = D("Scale");
                target.FadeIn = N("Fade in"); target.FadeOut = N("Fade out"); target.Text = title.Text;
                if (target.FadeIn + target.FadeOut > target.Length) throw new InvalidOperationException("A fade cannot exceed the clip length.");
                return p;
            });
        }
        void AddTrack(string kind)
        {
            Edit(delegate(CutProject p) { p = CutModel.Clone(p); EnsureTrack(p, kind, true); return p; });
        }
        string EnsureTrack(CutProject p, string kind, bool force)
        {
            var existing = p.Tracks.FirstOrDefault(lane => lane.Kind == kind); if (!force && existing != null) return existing.Id;
            var t = new CutTrack { Id = Id(kind.Substring(0, 1)), Kind = kind, Order = p.Tracks.Count == 0 ? 0 : p.Tracks.Max(x => x.Order) + 1 };
            p.Tracks.Add(t); return t.Id;
        }
        void AddTitle()
        {
            Edit(delegate(CutProject p) { p = CutModel.Clone(p); var t = EnsureTrack(p, "title", false); var c = new CutClip { Id = Id("title"), TrackId = t, AssetId = "", Text = "Your title", Start = playhead, Length = Math.Max(1, p.FpsNum * 3L / p.FpsDen) }; p.Clips.Add(c); selectedId = c.Id; return p; });
        }
        void ToggleMute()
        {
            var t = track.SelectedItem as TrackItem; if (t == null) return;
            Edit(delegate(CutProject p) { p = CutModel.Clone(p); var lane = p.Tracks.Find(x => x.Id == t.Track.Id); lane.Muted = !lane.Muted; return p; });
        }
        void ReorderTrack(int delta)
        {
            var item = track.SelectedItem as TrackItem; if (item == null) return;
            Edit(delegate(CutProject p) { p = CutModel.Clone(p); var ordered = p.Tracks.OrderBy(t => t.Order).ToList();
                int from = ordered.FindIndex(t => t.Id == item.Track.Id), to = from + delta;
                if (to < 0 || to >= ordered.Count) return null;
                var swap = ordered[from]; ordered[from] = ordered[to]; ordered[to] = swap;
                for (int i = 0; i < ordered.Count; i++) ordered[i].Order = i; return p; });
        }
        void LinkSelection()
        {
            var c = Selected; if (c == null) return;
            var candidates = Project.Clips.Where(x => x.Id != c.Id && x.Start == c.Start && x.In == c.In && x.Length == c.Length && x.TrackId != c.TrackId && string.IsNullOrEmpty(x.LinkId)).ToList();
            if (!string.IsNullOrEmpty(c.LinkId)) throw new InvalidOperationException("Unlink this clip before creating a new link.");
            if (candidates.Count != 1) throw new InvalidOperationException("Link requires exactly one unlinked partner on another track with identical start, source in and length. Align the pair first.");
            Edit(delegate(CutProject p) { p = CutModel.Clone(p); string link = Id("link"); p.Clips.Find(x => x.Id == c.Id).LinkId = link; p.Clips.Find(x => x.Id == candidates[0].Id).LinkId = link; return p; });
        }
        void UnlinkSelection()
        {
            var c = Selected; if (c == null || string.IsNullOrEmpty(c.LinkId)) return;
            Edit(delegate(CutProject p) { p = CutModel.Clone(p); foreach (var x in p.Clips.Where(x => x.LinkId == c.LinkId)) x.LinkId = ""; return p; });
        }
        void Dissolve()
        {
            var c = Selected; if (c == null) return;
            var previous = Project.Clips.Where(x => x.TrackId == c.TrackId && x.Start < c.Start).OrderByDescending(x => x.Start).FirstOrDefault();
            if (previous == null) throw new InvalidOperationException("Select the incoming clip after another clip on the same lane.");
            long amount = Math.Min(Math.Min(c.Length, previous.Length) / 2, Math.Max(1, Project.FpsNum / Project.FpsDen / 2));
            long newStart = previous.Start + previous.Length - amount;
            Edit(delegate(CutProject p) { p = CutEdits.Move(p, c.Id, newStart, c.TrackId); p.Clips.Find(x => x.Id == c.Id).FadeIn = amount; p.Clips.Find(x => x.Id == previous.Id).FadeOut = amount;
                foreach (var x in p.Clips.Where(x => !string.IsNullOrEmpty(c.LinkId) && x.LinkId == c.LinkId)) x.FadeIn = amount;
                foreach (var x in p.Clips.Where(x => !string.IsNullOrEmpty(previous.LinkId) && x.LinkId == previous.LinkId)) x.FadeOut = amount;
                return p; });
        }
        void ShowSourceRange() { if (updating) return; var a = bin.SelectedItem as AssetItem; if (a != null) status.Text = "Source " + a.Asset.Id + ": in " + sourceIn + ", out " + (sourceOut < 0 ? a.Asset.DurationFrames : sourceOut) + " (exclusive)."; }
        void SourceRange()
        {
            var item = bin.SelectedItem as AssetItem; if (item == null) return;
            if (!SourceReady(item.Asset, SourceRange)) return;
            using (var form = new Form { Text = "Source range — project frames, out exclusive", Size = new Size(390, 175), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false })
            {
                var a = new NumericUpDown { Left = 110, Top = 15, Width = 230, Maximum = Math.Max(1, item.Asset.DurationFrames), Value = sourceIn };
                var b = new NumericUpDown { Left = 110, Top = 48, Width = 230, Maximum = Math.Max(1, item.Asset.DurationFrames), Value = sourceOut < 0 ? Math.Max(1, item.Asset.DurationFrames) : sourceOut };
                form.Controls.Add(new Label { Text = "Source in", Left = 10, Top = 18 }); form.Controls.Add(a); form.Controls.Add(new Label { Text = "Source out", Left = 10, Top = 51 }); form.Controls.Add(b);
                var ok = new Button { Text = "Use range", Left = 230, Top = 85, DialogResult = DialogResult.OK }; form.Controls.Add(ok); form.AcceptButton = ok;
                if (form.ShowDialog(this) == DialogResult.OK) { if (b.Value <= a.Value) throw new InvalidOperationException("Source out must be greater than source in."); sourceIn = (long)a.Value; sourceOut = (long)b.Value; ShowSourceRange(); }
            }
        }
        void AddAsset()
        {
            var item = bin.SelectedItem as AssetItem; if (item == null) return;
            if (!SourceReady(item.Asset, AddAsset)) return;
            var a = item.Asset; long length = (sourceOut < 0 ? a.DurationFrames : sourceOut) - sourceIn;
            if (length <= 0) throw new InvalidOperationException("Set a positive source range.");
            Edit(delegate(CutProject p) { p = CutModel.Clone(p); string kind = a.Kind == "audio" ? "audio" : "video";
                string lane = EnsureTrack(p, kind, false); var chosen = track.SelectedItem as TrackItem; if (chosen != null && chosen.Track.Kind == kind) lane = chosen.Track.Id;
                var c = new CutClip { Id = Id("clip"), AssetId = a.Id, TrackId = lane, Start = playhead, In = sourceIn, Length = length };
                p.Clips.Add(c); selectedId = c.Id;
                if (a.Kind == "video" && a.HasAudio) { c.LinkId = Id("link"); p.Clips.Add(new CutClip { Id = Id("audio"), AssetId = a.Id, TrackId = EnsureTrack(p, "audio", false), Start = c.Start, In = c.In, Length = c.Length, LinkId = c.LinkId }); }
                return p;
            });
        }
        sealed class AssetItem { public CutAsset Asset; public AssetItem(CutAsset a) { Asset = a; } public override string ToString() { return (File.Exists(Asset.Path) ? "" : "MISSING: ") + Asset.Id + " · " + Path.GetFileName(Asset.Path); } }
        bool SourceReady(CutAsset asset, Action resume)
        {
            if (asset.DurationFrames > 0) return true;
            string id = asset.Id; CutProbe probe = null; int version = revision;
            RunOperation("Reading source duration and streams…", delegate(CancellationToken ct, Action<double> report) { ct.ThrowIfCancellationRequested(); using (var media = new CutMedia()) using (ct.Register(media.Dispose)) probe = media.Probe(asset.Path); }, delegate {
                if (revision != version) return;
                var p = CutModel.Clone(Project); var a = p.Assets.Find(x => x.Id == id); if (a == null) return;
                a.HasAudio = probe.HasAudio; a.DurationFrames = a.Kind == "image" ? Math.Max(1, p.FpsNum * 5L / p.FpsDen) : Math.Max(1, (long)Math.Floor(probe.DurationSeconds * p.FpsNum / p.FpsDen + .000001));
                history.Apply(p); Changed(); resume();
            });
            return false;
        }
        sealed class TrackItem { public CutTrack Track; public TrackItem(CutTrack t) { Track = t; } public override string ToString() { return Track.Id + " · " + Track.Kind + (Track.Muted ? " [muted]" : ""); } }
        void RunOperation(string message, Action<CancellationToken, Action<double>> work, Action done)
        {
            if (busy) throw new InvalidOperationException("A task is already running. Cancel it or wait for it to finish.");
            busy = true; cancelButton.Enabled = true; progress.Value = 0; status.Text = message;
            var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); operationCancel = cts;
            RunWorker(delegate {
                Exception error = null;
                try { work(cts.Token, delegate(double p) { Post(delegate { progress.Value = (int)Math.Max(0, Math.Min(100, p * 100)); }); }); cts.Token.ThrowIfCancellationRequested(); }
                catch (Exception ex) { error = ex; }
                Post(delegate { busy = false; cancelButton.Enabled = false; operationCancel = null; cts.Dispose(); progress.Value = 0; if (error != null) Error(error is OperationCanceledException ? error : new InvalidOperationException(message + " " + error.Message, error)); else { status.Text = "Ready"; if (done != null) done(); } }, delegate { cts.Dispose(); });
            });
        }
        void Import()
        {
            using (var dialog = new OpenFileDialog { Title = "Import media", Filter = "Media|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.wav;*.mp3;*.m4a;*.flac;*.png;*.jpg;*.jpeg;*.bmp|All files|*.*", Multiselect = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                ImportFiles(dialog.FileNames);
            }
        }
        void ImportFiles(string[] paths)
        {
                var imported = new List<CutAsset>(); var project = CutModel.Clone(Project);
                RunOperation("Probing media…", delegate(CancellationToken ct, Action<double> report) {
                    using (var media = new CutMedia()) using (ct.Register(media.Dispose)) for (int i = 0; i < paths.Length; i++) {
                        ct.ThrowIfCancellationRequested(); var probe = media.Probe(paths[i]); ct.ThrowIfCancellationRequested();
                        string ext = Path.GetExtension(paths[i]).ToLowerInvariant(); bool image = new[] { ".png", ".jpg", ".jpeg", ".bmp" }.Contains(ext);
                        if (!probe.HasVideo && !probe.HasAudio) throw new InvalidOperationException("No supported video or audio stream in " + paths[i]);
                        imported.Add(new CutAsset { Id = Id("asset"), Path = Path.GetFullPath(paths[i]), Kind = image ? "image" : probe.HasVideo ? "video" : "audio", HasAudio = probe.HasAudio,
                            DurationFrames = image ? Math.Max(1, project.FpsNum * 5L / project.FpsDen) : Math.Max(1, (long)Math.Floor(probe.DurationSeconds * project.FpsNum / project.FpsDen + .000001)) }); report((i + 1.0) / paths.Length);
                    }
                }, delegate { Edit(delegate(CutProject p) { p = CutModel.Clone(p); p.Assets.AddRange(imported); return p; }); foreach (var a in imported) QueueAssetVisual(a); status.Text = "Imported " + imported.Count + " media source(s). Select a source and Add at cursor."; });
        }
        void QueueAssetVisual(CutAsset asset)
        {
            string id = asset.Id, path = asset.Path; var p = SourceProject(Project, asset, 0); var ct = lifetime.Token; int document = documentGeneration;
            RunWorker(delegate {
                Bitmap thumb = null; float[] wave = null; bool entered = false; long duration = asset.DurationFrames;
                try { visualsGate.Wait(ct); entered = true; using (var media = new CutMedia()) using (ct.Register(media.Dispose)) {
                    var probe = media.Probe(path); duration = Math.Max(1, (long)Math.Floor(probe.DurationSeconds * p.FpsNum / p.FpsDen + .000001));
                    if (asset.Kind != "audio") {
                        using (var full = media.RenderFrame(p, 0, ct)) thumb = new Bitmap(full, new Size(100, 56));
                    }
                    if (probe.HasAudio || asset.Kind == "audio") wave = media.Waveform(path, 400, ct);
                }
                var ready = thumb; thumb = null;
                if (disposed) { if (ready != null) ready.Dispose(); return; }
                Post(delegate { if (document != documentGeneration || !Project.Assets.Any(a => a.Id == id && a.Path == path)) { if (ready != null) ready.Dispose(); return; } if (ready != null) { Bitmap old; if (thumbnails.TryGetValue(id, out old)) old.Dispose(); thumbnails[id] = ready; } if (wave != null) waves[id] = wave; sourceFrames[id] = duration; timeline.Invalidate(); }, delegate { if (ready != null) ready.Dispose(); });
                } catch (OperationCanceledException) { } catch (Exception ex) { Post(delegate {
                    // Optional background visuals must not erase a command's actionable failure.
                    if (document == documentGeneration && !busy && !status.Text.StartsWith("Error:", StringComparison.Ordinal)) status.Text = "Media visual unavailable: " + ex.Message;
                }); }
                finally { if (thumb != null) thumb.Dispose(); if (entered) visualsGate.Release(); }
            });
        }
        void Relink()
        {
            var item = bin.SelectedItem as AssetItem; if (item == null) return;
            using (var dialog = new OpenFileDialog { Title = "Relink " + item.Asset.Id, Filter = "All media|*.*" }) {
                RelinkTo(item.Asset.Id, dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null);
            }
        }
        void RelinkTo(string id, string path)
        {
                if (string.IsNullOrEmpty(path)) return; // Dialog cancellation preserves the complete composition.
                CutProbe probe = null; var p = CutModel.Clone(Project);
                RunOperation("Checking replacement media…", delegate(CancellationToken ct, Action<double> report) { using (var media = new CutMedia()) using (ct.Register(media.Dispose)) { ct.ThrowIfCancellationRequested(); probe = media.Probe(path); } }, delegate {
                    var old = Project.Assets.Find(a => a.Id == id); if (old == null) return;
                    if ((old.Kind == "audio" && !probe.HasAudio) || (old.Kind != "audio" && !probe.HasVideo) || (old.HasAudio && !probe.HasAudio)) throw new InvalidOperationException("Replacement does not contain the required streams.");
                    long frames = old.Kind == "image" ? old.DurationFrames : (long)Math.Floor(probe.DurationSeconds * p.FpsNum / p.FpsDen + .000001);
                    if (Project.Clips.Any(c => c.AssetId == id && c.In + c.Length > frames)) throw new InvalidOperationException("Replacement is shorter than a referenced source range.");
                    Edit(delegate(CutProject next) { next = CutModel.Clone(next); var a = next.Assets.Find(x => x.Id == id); a.Path = path; a.DurationFrames = frames; a.HasAudio = probe.HasAudio; return next; }); QueueAssetVisual(Project.Assets.Find(a => a.Id == id));
                });
        }
        bool CanReplace()
        {
            if (busy) throw new InvalidOperationException("Cancel the current task before opening another composition.");
            if (!dirty) return true;
            return MessageBox.Show(this, "Open another composition? Unsaved work will be retained as an autosave recovery file.", "Open composition", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
        }
        void Open()
        {
            if (!CanReplace()) return;
            using (var dialog = new OpenFileDialog { Filter = "Trio composition|*.trio|All files|*.*" }) { if (dialog.ShowDialog(this) == DialogResult.OK) LoadProject(dialog.FileName, false); }
        }
        void LoadProject(string path, bool recovering)
        {
            StopPlayback(); var previous = dirty ? CutModel.Clone(Project) : null; string oldRecovery = recoveryPath; int oldVersion = revision; CutProject loaded = null;
            RunOperation("Opening composition…", delegate(CancellationToken ct, Action<double> report) {
                ct.ThrowIfCancellationRequested(); loaded = CutField.Load(path);
                if (previous != null) WriteRecovery(previous, oldRecovery, oldVersion);
            }, delegate {
                history = new CutHistory(loaded); filePath = recovering ? null : path; recoveryPath = Path.Combine(recoveryFolder, Guid.NewGuid().ToString("N") + ".trio");
                dirty = recovering; revision++; documentGeneration++; selectedId = null; playhead = 0; ClearPlayback(); ClearVisuals(); RefreshProject(); Seek(0);
                foreach (var a in Project.Assets) if (File.Exists(a.Path)) QueueAssetVisual(a);
                status.Text = recovering ? "Recovered autosave. Save as a composition to keep it." : "Opened " + path;
            });
        }
        void Save(bool choose)
        {
            string path = filePath;
            if (choose || string.IsNullOrEmpty(path)) using (var dialog = new SaveFileDialog { Filter = "Trio composition|*.trio", DefaultExt = "trio", FileName = Project.Name + ".trio" }) { if (dialog.ShowDialog(this) != DialogResult.OK) return; path = dialog.FileName; }
            var p = CutModel.Clone(Project); int savedRevision = revision; string destination = path;
            if (p.Assets.Any(a => string.Equals(Path.GetFullPath(a.Path), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Saving a field cannot overwrite source media.");
            // A field that keeps itself ("the state of [film]", in the project) is frozen as prose;
            // the freeze is read back first and refused, by name, if it would not reopen the same.
            bool freezing = p.Kept != null && p.Kept.Keeping != null;
            RunOperation(freezing ? "Freezing the state of the film…" : "Saving composition…", delegate(CancellationToken ct, Action<double> report) {
                ct.ThrowIfCancellationRequested();
                if (!freezing) { CutField.Save(p, destination); return; }
                string why, text = CutProse.Freeze(p, Path.GetDirectoryName(Path.GetFullPath(destination)), out why);
                if (text == null) throw new InvalidOperationException("Not frozen: " + why + ". The recovery copy still holds your work.");
                File.WriteAllText(destination, text, new UTF8Encoding(false));
            }, delegate {
                filePath = destination; if (revision == savedRevision) { dirty = false; SealRecovery(recoveryPath); recoveryPath = Path.Combine(recoveryFolder, Guid.NewGuid().ToString("N") + ".trio"); } status.Text = (freezing ? "Frozen into " : "Saved ") + destination;
            });
        }
        void Autosave()
        {
            if (!dirty || autosaving || busy || disposed) return; autosaving = true;
            var p = CutModel.Clone(Project); string path = recoveryPath; int savedRevision = revision;
            RunWorker(delegate { Exception error = null; try { WriteRecovery(p, path, savedRevision); } catch (Exception ex) { error = ex; }
                Post(delegate { autosaving = false; if (error != null) status.Text = "Autosave failed: " + error.Message; else if (revision == savedRevision && dirty) status.Text = "Autosaved recovery at " + DateTime.Now.ToShortTimeString(); else if (!dirty && path == recoveryPath) SealRecovery(path); });
            });
        }
        void WriteRecovery(CutProject p, string path, int version)
        {
            lock (recoveryGate) { int previous; if (recoveryVersions.TryGetValue(path, out previous) && previous > version) return;
                Directory.CreateDirectory(recoveryFolder); CutField.Save(p, path); recoveryVersions[path] = version; }
        }
        void SealRecovery(string path) { lock (recoveryGate) { recoveryVersions[path] = int.MaxValue; TryDeleteFile(path); } }
        void Recover()
        {
            if (!CanReplace()) return; Directory.CreateDirectory(recoveryFolder);
            using (var dialog = new OpenFileDialog { Title = "Recover an autosaved composition", InitialDirectory = recoveryFolder, Filter = "Trio recovery|*.trio" }) if (dialog.ShowDialog(this) == DialogResult.OK) LoadProject(dialog.FileName, true);
        }
        void Export()
        {
            if (CutModel.Duration(Project) <= 0) throw new InvalidOperationException("Add a clip before exporting.");
            using (var dialog = new SaveFileDialog { Filter = "MP4 H.264 + AAC|*.mp4", DefaultExt = "mp4", FileName = Project.Name + ".mp4" }) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                ExportTo(dialog.FileName);
            }
        }
        void ExportTo(string destination)
        {
            var p = CutModel.Clone(Project); string path = Path.GetFullPath(destination);
            if (p.Assets.Any(a => string.Equals(Path.GetFullPath(a.Path), path, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Export cannot overwrite source media.");
            StopPlayback(); RunOperation("Exporting 1080p SDR MP4 to " + path + "…", delegate(CancellationToken ct, Action<double> report) { using (var media = new CutMedia()) media.Export(p, path, report, ct); }, delegate { status.Text = "Export completed: " + path + ". Output promises require verification; see named checks."; });
        }
        void Seek(long frame)
        {
            playhead = Math.Max(0, Math.Min(Math.Max(0, CutModel.Duration(Project) - 1), frame)); timeline.Playhead = playhead; timeline.Invalidate(); UpdateTime();
            if (!playing) { scrubTimer.Stop(); scrubTimer.Start(); }
        }
        void UpdateTime() { time.Text = "Frame " + playhead + " / " + CutModel.Duration(Project) + "   " + (playhead * (double)Project.FpsDen / Project.FpsNum).ToString("0.000", CultureInfo.InvariantCulture) + " s"; }
        void Step(int delta) { StopPlayback(); Seek(playhead + delta); }
        void ReplaceImage(Bitmap image) { var previous = preview.Image; preview.Image = image; if (previous != null) previous.Dispose(); }
        void RenderPreview()
        {
            if (disposed || playing || CutModel.Duration(Project) == 0) { if (!playing && CutModel.Duration(Project) == 0) ReplaceImage(null); return; }
            RenderPreviewProject(CutModel.Clone(Project), playhead);
        }
        void PreviewSource()
        {
            var item = bin.SelectedItem as AssetItem; if (item == null) return; StopPlayback(); scrubTimer.Stop();
            var p = SourceProject(Project, item.Asset, sourceIn);
            RenderPreviewProject(p, 0); status.Text = "Source preview at source-in " + sourceIn + ". Timeline seeking restores composition preview.";
        }
        static CutProject SourceProject(CutProject project, CutAsset asset, long sourceIn)
        {
            // A source-only preview is a separate temporary composition, not an edit of
            // the user's bound timeline. Do not carry its places or promises into it.
            var p = new CutProject { Width = project.Width, Height = project.Height, FpsNum = project.FpsNum, FpsDen = project.FpsDen, AudioRate = project.AudioRate };
            p.Assets.Add(new CutAsset { Id = asset.Id, Path = asset.Path, Kind = asset.Kind, HasAudio = asset.HasAudio, DurationFrames = asset.DurationFrames });
            p.Tracks.Add(new CutTrack { Id = "source", Kind = asset.Kind == "audio" ? "audio" : "video" });
            p.Clips.Add(new CutClip { Id = "source", AssetId = asset.Id, TrackId = "source", In = sourceIn, Length = Math.Max(1, asset.DurationFrames - sourceIn) });
            return p;
        }
        void CancelPreview() { var old = previewCancel; previewCancel = null; if (old != null) { try { old.Cancel(); } catch (ObjectDisposedException) { } } }
        void RenderPreviewProject(CutProject p, long frame)
        {
            CancelPreview(); var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); previewCancel = cts; int generation = ++previewGeneration;
            RunWorker(delegate { Bitmap result = null; Exception error = null;
                try { using (var media = new CutMedia()) result = media.RenderFrame(p, frame, cts.Token); } catch (Exception ex) { error = ex; }
                if (disposed || cts.IsCancellationRequested) { if (result != null) result.Dispose(); cts.Dispose(); return; }
                Post(delegate { if (generation != previewGeneration || playing) { if (result != null) result.Dispose(); } else if (error != null) Error(error); else ReplaceImage(result); if (previewCancel == cts) previewCancel = null; cts.Dispose(); }, delegate { if (result != null) result.Dispose(); cts.Dispose(); });
            });
        }
        void TogglePlayback()
        {
            if (playing) { StopPlayback(); return; }
            long count = CutModel.Duration(Project); if (count == 0) return;
            if (playhead >= count - 1) playhead = 0;
            if (playbackFolder != null) { StartPlayback(); return; }
            var p = CutModel.Clone(Project); int version = revision; string folder = Path.Combine(sessionFolder, "play-" + Guid.NewGuid().ToString("N"));
            StopPlayback(); scrubTimer.Stop(); CancelPreview();
            RunOperation("Preparing synchronized playback (audio + frame cache). Cancel is available…", delegate(CancellationToken ct, Action<double> report) {
                bool complete = false;
                try {
                    Directory.CreateDirectory(sessionFolder);
                    using (var media = new CutMedia()) media.PreparePlayback(p, folder, report, ct);
                    ct.ThrowIfCancellationRequested(); complete = true;
                } finally { if (!complete || disposed) DeleteFolder(folder); }
            }, delegate { if (revision != version) { DeleteFolder(folder); status.Text = "Composition changed while preparing playback. Press Play again."; return; } playbackFolder = folder; StartPlayback(); });
        }
        static string FramePath(string folder, long frame) { return Path.Combine(folder, "frame" + frame.ToString("D9", CultureInfo.InvariantCulture) + ".jpg"); }
        void StartPlayback()
        {
            try {
                audioAlias = "cut" + Guid.NewGuid().ToString("N");
                Mci("open \"" + Path.Combine(playbackFolder, "audio.wav") + "\" type waveaudio alias " + audioAlias);
                Mci("set " + audioAlias + " time format milliseconds");
                long ms = (long)Math.Round(playhead * 1000.0 * Project.FpsDen / Project.FpsNum, MidpointRounding.AwayFromZero);
                Mci("seek " + audioAlias + " to " + ms.ToString(CultureInfo.InvariantCulture));
                buffering = true; playing = true; BeginReadAhead(playbackFolder, CutModel.Duration(Project));
                timerResolution = NativeMci.timeBeginPeriod(1) == 0;
                playButton.Text = "Pause"; playTimer.Start(); status.Text = "Starting buffered playback…";
            } catch { StopPlayback(); throw; }
        }
        void PlaybackTick()
        {
            if (!playing) return;
            try {
                long milliseconds; if (!long.TryParse(Mci("status " + audioAlias + " position"), out milliseconds)) throw new InvalidOperationException("Audio device returned an invalid playback position.");
                long frame = Math.Min(CutModel.Duration(Project) - 1, (long)Math.Floor(milliseconds * (double)Project.FpsNum / (1000.0 * Project.FpsDen)));
                if (frame != playhead || buffering) {
                    if (!ShowCachedFrame(frame)) {
                        if (!buffering) Mci("pause " + audioAlias);
                        buffering = true; Interlocked.Exchange(ref playhead, frame); status.Text = "Buffering preview frames — audio paused to retain synchronization."; return;
                    }
                    Interlocked.Exchange(ref playhead, frame); timeline.Playhead = frame; timeline.Invalidate(); UpdateTime();
                    if (buffering) { Mci("play " + audioAlias); buffering = false; status.Text = "Playing cached preview — mixed audio device is the master clock."; }
                }
                if (!buffering && Mci("status " + audioAlias + " mode").Trim() == "stopped") { StopPlayback(); status.Text = "Playback finished."; }
            } catch (Exception ex) { StopPlayback(); Error(ex); }
        }
        bool ShowCachedFrame(long frame)
        {
            Bitmap copy;
            lock (playbackGate) { Bitmap image; if (!playbackImages.TryGetValue(frame, out image)) return false; copy = new Bitmap(image); }
            displayedFrame = frame; ReplaceImage(copy); preview.Update(); return true;
        }
        void BeginReadAhead(string folder, long count)
        {
            var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); readAheadCancel = cts;
            RunWorker(delegate {
                try { while (!cts.IsCancellationRequested) {
                    long current = Interlocked.Read(ref playhead);
                    lock (playbackGate) foreach (long old in playbackImages.Keys.Where(f => f < current - 2 || f > current + 16).ToArray()) { playbackImages[old].Dispose(); playbackImages.Remove(old); }
                    for (long frame = current; frame < Math.Min(count, current + 16); frame++) {
                        cts.Token.ThrowIfCancellationRequested(); lock (playbackGate) if (playbackImages.ContainsKey(frame)) continue;
                        Bitmap loaded; using (var image = Image.FromFile(FramePath(folder, frame))) loaded = new Bitmap(image);
                        lock (playbackGate) { if (cts.IsCancellationRequested || playbackImages.ContainsKey(frame)) loaded.Dispose(); else playbackImages.Add(frame, loaded); }
                    }
                    if (cts.Token.WaitHandle.WaitOne(5)) break;
                } } catch (OperationCanceledException) { } catch (Exception ex) { if (!cts.IsCancellationRequested) Post(delegate { StopPlayback(); Error(ex); }); }
                finally { cts.Dispose(); }
            });
        }
        void StopPlayback()
        {
            playTimer.Stop(); playing = false; if (playButton != null) playButton.Text = "Play";
            if (timerResolution) { NativeMci.timeEndPeriod(1); timerResolution = false; }
            var readAhead = readAheadCancel; readAheadCancel = null; if (readAhead != null) { try { readAhead.Cancel(); } catch (ObjectDisposedException) { } }
            if (audioAlias != null) { NativeMci.mciSendString("close " + audioAlias, null, 0, IntPtr.Zero); audioAlias = null; }
        }
        static string Mci(string command)
        {
            var result = new StringBuilder(512); int code = NativeMci.mciSendString(command, result, result.Capacity, IntPtr.Zero);
            if (code != 0) { var error = new StringBuilder(512); NativeMci.mciGetErrorString(code, error, error.Capacity); throw new InvalidOperationException("Audio playback: " + error); } return result.ToString();
        }
        static class NativeMci
        {
            [DllImport("winmm.dll", CharSet = CharSet.Unicode)] internal static extern int mciSendString(string command, StringBuilder result, int length, IntPtr callback);
            [DllImport("winmm.dll", CharSet = CharSet.Unicode)] internal static extern bool mciGetErrorString(int error, StringBuilder result, int length);
            [DllImport("winmm.dll")] internal static extern uint timeBeginPeriod(uint period);
            [DllImport("winmm.dll")] internal static extern uint timeEndPeriod(uint period);
        }
        void ClearPlayback() { StopPlayback(); lock (playbackGate) { foreach (var frame in playbackImages.Values) frame.Dispose(); playbackImages.Clear(); } string folder = playbackFolder; playbackFolder = null; if (folder != null) RunWorker(delegate { DeleteFolder(folder); }); }
        void ClearVisuals() { foreach (var b in thumbnails.Values) b.Dispose(); thumbnails.Clear(); waves.Clear(); sourceFrames.Clear(); }
        static void TryDeleteFile(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        // Only generated, privately named cache directories are ever passed here.
        static void DeleteFolder(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.S)) { Guard(delegate { Save(false); }); return true; }
            if (keyData == (Keys.Control | Keys.O)) { Guard(Open); return true; }
            Control focused = FindFocused(this);
            if (focused is TextBoxBase || focused is NumericUpDown || focused is ComboBox) return base.ProcessCmdKey(ref msg, keyData);
            Action action = null;
            if (keyData == (Keys.Control | Keys.Z)) action = Undo;
            else if (keyData == (Keys.Control | Keys.Y)) action = Redo;
            else if (keyData == Keys.Space) action = TogglePlayback;
            else if (keyData == Keys.Left) action = delegate { Step(-1); };
            else if (keyData == Keys.Right) action = delegate { Step(1); };
            else if (keyData == Keys.S) action = Split;
            else if (keyData == Keys.I) action = TrimIn;
            else if (keyData == Keys.O) action = TrimOut;
            else if (keyData == Keys.Delete) action = Delete;
            if (action != null) { Guard(action); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        static Control FindFocused(Control root) { foreach (Control c in root.Controls) { if (c.Focused) return c; if (c.ContainsFocus) return FindFocused(c); } return root; }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed) {
                // The final small field snapshot is persisted before the host can exit. No media work runs here.
                if (dirty) { try { WriteRecovery(CutModel.Clone(Project), recoveryPath, revision); } catch (Exception ex) { MessageBox.Show(this, "Could not preserve unsaved composition: " + ex.Message, "cut recovery failed", MessageBoxButtons.OK, MessageBoxIcon.Error); } }
                Unkept.Tell(false);   // the window is gone; its recovery copy remains, brace no longer stands around it
                disposed = true; lifetime.Cancel(); if (previewCancel != null) { try { previewCancel.Cancel(); } catch (ObjectDisposedException) { } }
                ClearPlayback(); scrubTimer.Dispose(); playTimer.Dispose(); autosaveTimer.Dispose(); tips.Dispose(); ReplaceImage(null); ClearVisuals();
                DrainWorkers();
                // Read-ahead/FFmpeg no longer hold files open. Retry private cache cleanup now.
                DeleteFolder(sessionFolder);
            }
            base.Dispose(disposing);
        }
    }

    // The timeline paints only model values; edits are routed back through CutEdits.
    internal sealed class CutTimeline : ScrollableControl
    {
        internal CutProject Project;
        internal string SelectedId;
        internal long Playhead;
        internal bool Snapping;
        internal Dictionary<string, Bitmap> Thumbs;
        internal Dictionary<string, float[]> Waves;
        internal Dictionary<string, long> SourceFrames;
        double zoom = 4;
        internal double Zoom { get { return zoom; } set { zoom = Math.Max(.03, Math.Min(40, value)); } }
        internal event Action<long> Seek;
        internal event Action<string> SelectClip;
        internal event Action<string, long, string> MoveClip;
        const int Header = 115, Ruler = 29, Lane = 72;
        CutClip drag;
        Point down;
        long proposed;
        string proposedLane;
        bool moved;
        internal CutTimeline() { DoubleBuffered = true; AutoScroll = true; BackColor = Color.FromArgb(25, 28, 34); ForeColor = Color.Gainsboro; TabStop = true; SetStyle(ControlStyles.Selectable, true); }
        List<CutTrack> Tracks { get { return Project == null ? new List<CutTrack>() : Project.Tracks.OrderBy(t => t.Order).ToList(); } }
        internal void UpdateExtent()
        {
            if (Project == null) return;
            AutoScrollMinSize = new Size((int)Math.Min(100000000, Header + (CutModel.Duration(Project) + 90) * Zoom), Ruler + Tracks.Count * Lane + 12); Invalidate();
        }
        long FrameAt(int x) { return Math.Max(0, (long)Math.Round((x - AutoScrollPosition.X - Header) / Zoom)); }
        Rectangle ClipRect(CutClip c, List<CutTrack> tracks)
        {
            int lane = tracks.FindIndex(t => t.Id == c.TrackId);
            return new Rectangle((int)Math.Min(int.MaxValue / 2, Header + c.Start * Zoom) + AutoScrollPosition.X, Ruler + lane * Lane + 5 + AutoScrollPosition.Y, (int)Math.Max(3, Math.Min(int.MaxValue / 2, c.Length * Zoom)), Lane - 10);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); if (Project == null) return; var g = e.Graphics; var tracks = Tracks;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            long step = Math.Max(1, (long)Math.Pow(10, Math.Ceiling(Math.Log10(75 / Zoom))));
            long first = FrameAt(Header); first -= first % step;
            for (long f = first; f < FrameAt(Width) + step; f += step) {
                float x = (float)(Header + f * Zoom + AutoScrollPosition.X);
                using (var pen = new Pen(Color.FromArgb(43, 48, 56))) g.DrawLine(pen, x, 0, x, Height);
                using (var brush = new SolidBrush(ForeColor)) g.DrawString(f.ToString(), Font, brush, x + 3, 4);
            }
            for (int i = 0; i < tracks.Count; i++) {
                int y = Ruler + i * Lane + AutoScrollPosition.Y;
                using (var pen = new Pen(Color.FromArgb(60, 65, 75))) g.DrawLine(pen, 0, y, Width, y);
            }
            foreach (var c in Project.Clips) {
                var r = ClipRect(c, tracks); if (!r.IntersectsWith(ClientRectangle)) continue;
                var lane = tracks.Find(t => t.Id == c.TrackId); if (lane == null) continue;
                Color color = lane.Kind == "audio" ? Color.FromArgb(43, 106, 88) : lane.Kind == "title" ? Color.FromArgb(120, 78, 133) : Color.FromArgb(48, 84, 127);
                if (lane.Muted) color = Color.FromArgb(62, 62, 66);
                using (var brush = new SolidBrush(color)) g.FillRectangle(brush, r);
                var oldClip = g.Clip; g.SetClip(r);
                Bitmap thumb;
                if (lane.Kind != "audio" && !string.IsNullOrEmpty(c.AssetId) && Thumbs != null && Thumbs.TryGetValue(c.AssetId, out thumb)) g.DrawImage(thumb, new Rectangle(r.X + 1, r.Y + 18, 65, 39));
                float[] wave; var asset = Project.Assets.Find(a => a.Id == c.AssetId); long sourceLength = asset == null ? 0 : asset.DurationFrames;
                if (SourceFrames != null && !string.IsNullOrEmpty(c.AssetId)) { long probed; if (SourceFrames.TryGetValue(c.AssetId, out probed)) sourceLength = probed; }
                if (lane.Kind == "audio" && Waves != null && !string.IsNullOrEmpty(c.AssetId) && Waves.TryGetValue(c.AssetId, out wave) && wave.Length > 0 && sourceLength > 0) {
                    using (var pen = new Pen(Color.FromArgb(146, 224, 185))) for (int x = Math.Max(r.X, Header); x < Math.Min(r.Right, Width); x += 2) {
                        double source = c.In + (x - r.X) / Zoom; int index = (int)Math.Min(wave.Length - 1, Math.Max(0, source / sourceLength * wave.Length));
                        float amplitude = Math.Min(1, Math.Abs(wave[index]) * (float)c.Gain) * 17; g.DrawLine(pen, x, r.Y + 39 - amplitude, x, r.Y + 39 + amplitude);
                    }
                }
                using (var brush = new SolidBrush(Color.White)) g.DrawString((string.IsNullOrEmpty(c.LinkId) ? "" : "↔ ") + (lane.Kind == "title" ? c.Text : c.Id), Font, brush, r.X + 4, r.Y + 2);
                using (var pen = new Pen(Color.FromArgb(190, 220, 235))) { if (c.FadeIn > 0) g.DrawLine(pen, r.Left, r.Bottom, r.Left + (float)(c.FadeIn * Zoom), r.Top); if (c.FadeOut > 0) g.DrawLine(pen, r.Right - (float)(c.FadeOut * Zoom), r.Top, r.Right, r.Bottom); }
                g.Clip = oldClip; oldClip.Dispose();
                using (var pen = new Pen(c.Id == SelectedId ? Color.FromArgb(255, 209, 100) : Color.FromArgb(91, 112, 130), c.Id == SelectedId ? 2 : 1)) g.DrawRectangle(pen, r);
            }
            using (var brush = new SolidBrush(BackColor)) g.FillRectangle(brush, 0, 0, Header, Height);
            for (int i = 0; i < tracks.Count; i++) using (var brush = new SolidBrush(tracks[i].Muted ? Color.Gray : ForeColor)) g.DrawString(tracks[i].Id + "\n" + tracks[i].Kind + (tracks[i].Muted ? " · mute" : ""), Font, brush, 6, Ruler + i * Lane + 12 + AutoScrollPosition.Y);
            float head = (float)(Header + Playhead * Zoom + AutoScrollPosition.X); if (head >= Header) using (var pen = new Pen(Color.FromArgb(255, 192, 77), 2)) g.DrawLine(pen, head, 0, head, Height);
            if (drag != null && moved) { int index = tracks.FindIndex(t => t.Id == proposedLane); using (var pen = new Pen(Color.White, 2) { DashStyle = DashStyle.Dash }) g.DrawRectangle(pen, (float)(Header + proposed * Zoom + AutoScrollPosition.X), Ruler + index * Lane + 5 + AutoScrollPosition.Y, (float)(drag.Length * Zoom), Lane - 10); }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus(); if (Project == null || e.Button != MouseButtons.Left) return;
            var tracks = Tracks; drag = null;
            if (e.X >= Header && e.Y >= Ruler) drag = Project.Clips.LastOrDefault(c => ClipRect(c, tracks).Contains(e.Location));
            if (drag != null) { down = e.Location; moved = false; proposed = drag.Start; proposedLane = drag.TrackId; Capture = true; if (SelectClip != null) SelectClip(drag.Id); }
            else if (e.X >= Header && Seek != null) Seek(FrameAt(e.X));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (drag == null) return;
            if (Math.Abs(e.X - down.X) + Math.Abs(e.Y - down.Y) < 5 && !moved) return; moved = true;
            proposed = Math.Max(0, drag.Start + (long)Math.Round((e.X - down.X) / Zoom));
            var tracks = Tracks; int index = Math.Max(0, Math.Min(tracks.Count - 1, (e.Y - AutoScrollPosition.Y - Ruler) / Lane));
            if (index >= 0 && index < tracks.Count && tracks[index].Kind == tracks.First(t => t.Id == drag.TrackId).Kind) proposedLane = tracks[index].Id;
            if (Snapping && (ModifierKeys & Keys.Alt) == 0) {
                long tolerance = Math.Max(1, (long)(8 / Zoom)); var targets = new List<long> { 0, Playhead };
                foreach (var c in Project.Clips.Where(c => c.Id != drag.Id && (string.IsNullOrEmpty(drag.LinkId) || c.LinkId != drag.LinkId))) { targets.Add(c.Start); targets.Add(c.Start + c.Length); }
                long bestDistance = tolerance + 1, best = proposed;
                foreach (long target in targets) foreach (long start in new[] { target, target - drag.Length }) { long distance = Math.Abs(proposed - start); if (start >= 0 && distance < bestDistance) { best = start; bestDistance = distance; } }
                proposed = best;
            }
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); var clip = drag; bool changed = moved; drag = null; moved = false; Capture = false; Invalidate();
            if (clip != null && changed && MoveClip != null) MoveClip(clip.Id, proposed, proposedLane);
        }
    }
}




