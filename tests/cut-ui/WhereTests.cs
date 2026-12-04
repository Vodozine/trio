// Handler integration against the real model; no native input.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Trio;

internal static partial class CutUiTests
{
    static List<string[]> Definitions(params string[] lines)
    {
        return lines.Select(line => { int eq = line.IndexOf('='); return new[] { line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim() }; }).ToList();
    }
    static void Define(CutPanel ui, string scope, string reference, params string[] lines) { Call(ui, "ApplyWhere", scope, Definitions(lines), reference); }
    static string Places(CutProject p)
    {
        var parts = new List<string>();
        Action<string, List<CutBinding>, string> add = (key, defs, reference) => parts.Add(key + ":" + reference + "[" + string.Join(";", defs.Select(CutWhere.Definition)) + "]");
        add("global", p.GlobalWheres, ""); add("cut", p.Wheres, p.Where);
        foreach (var a in p.Assets) add("asset:" + a.Id, a.Wheres, a.Where);
        foreach (var t in p.Tracks) add("track:" + t.Id, t.Wheres, t.Where);
        foreach (var c in p.Clips) add("clip:" + c.Id, c.Wheres, c.Where);
        foreach (var pr in p.Promises) add("promise:" + pr.Name, pr.Wheres, pr.Where);
        return string.Join("\n", parts);
    }
    static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls) { yield return child; foreach (var descendant in Descendants(child)) yield return descendant; }
    }
    static void ScopedUiCreation()
    {
        using (var s = new Session(new CutProject())) {
            var ui = s.Ui; Call(ui, "AddTitle"); var p = Project(ui); string clip = p.Clips[0].Id, lane = p.Tracks[0].Id;
            Define(ui, "global", "", "room = workspace", "sequence = timeline in room");
            Define(ui, "cut", "room"); Define(ui, "track:" + lane, "sequence");
            Define(ui, "clip:" + clip, "me", "lane = track \"" + lane + "\" in sequence", "me = clip \"" + clip + "\" in lane");
            Call(ui, "SelectWhereScope", "clip:" + clip);
            string resolved = ((Label)Get(ui, "whereResolved")).Text;
            Require(resolved.Contains("me") && resolved.Contains("local") && resolved.Contains(clip), "Local resolved clip missing");
            Call(ui, "SelectWhereScope", "track:" + lane);
            Require(((Label)Get(ui, "whereResolved")).Text.Contains("global") && ((Label)Get(ui, "whereResolved")).Text.Contains("timeline"), "Track global resolution missing");
            Descendants(ui).OfType<TabControl>().Single().SelectedIndex = 1; Pump(20);
            Call(ui, "SelectWhereScope", "clip:" + clip); ((ComboBox)Get(ui, "whereBinding")).SelectedItem = "lane";
            Descendants(ui).OfType<Button>().Single(b => b.Text == "Apply binding").PerformClick(); Require(Project(ui).Clips[0].Where == "lane", "Binding button failed");
            using (var bitmap = new Bitmap(ui.Width, ui.Height)) { ui.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size)); bitmap.Save(Path.Combine(output, "where-layout.png")); }
            string file = Path.Combine(output, "where-created.trio"), expected = Places(Project(ui)); Save(ui, file);
            Require(File.ReadAllText(file).Contains("where global:") && File.ReadAllText(file).Contains("where:"), "Save omitted declarations");
            Call(ui, "LoadProject", file, false); Idle(ui); Require(Places(Project(ui)) == expected, "New composition places lost on reopen");
        }
    }
    static void ScopedUiScopes()
    {
        var p = Pair(60); p.Promises.Add(new CutPromise { Name = "length", Metric = "duration-frames", Expected = 60 });
        using (var s = new Session(p)) {
            var ui = s.Ui; Define(ui, "global", "", "room = workspace", "sequence = timeline", "media = shelf");
            Define(ui, "cut", "room"); Define(ui, "asset:source", "media"); Define(ui, "promise:0", "room"); Define(ui, "track:v", "sequence");
            Define(ui, "clip:picture", "lane", "lane = track \"v\""); Define(ui, "clip:sound", "lane", "lane = track \"a\"");
            Require(CutWhere.Resolve(Project(ui), Project(ui).Clips[0].Wheres, "lane").TargetId == "v" && CutWhere.Resolve(Project(ui), Project(ui).Clips[1].Wheres, "lane").TargetId == "a", "Local aliases leaked scopes");
            Define(ui, "global", "", "room = workspace", "sequence = timeline in room", "media = shelf in room");
            string after = Places(Project(ui)); Call(ui, "Undo"); Require(Places(Project(ui)) != after, "Definitions missing from undo"); Call(ui, "Redo"); Require(Places(Project(ui)) == after, "Definitions missing from redo");
            Call(ui, "SelectWhereScope", "promise:0"); Require(((Label)Get(ui, "whereResolved")).Text.Contains("workspace"), "Promise scope not inspectable");
            Call(ui, "SelectWhereScope", "asset:source"); Require(((Label)Get(ui, "whereResolved")).Text.Contains("shelf"), "Asset scope not inspectable");
        }
        p.Clips[0].Where = "missing";
        using (var s = new Session(p)) {
            Call(s.Ui, "SelectWhereScope", "clip:picture"); Require(((Label)Get(s.Ui, "whereResolved")).Text.Contains("missing") && ((Label)Get(s.Ui, "whereResolved")).Text.Contains("undefined"), "Undefined binding not actionable");
            Require(((ListBox)Get(s.Ui, "checks")).Items.Cast<object>().Any(x => x.ToString().Contains("there:clip") && x.ToString().Contains("missing")), "Named there check not surfaced");
        }
    }
    static void ScopedUiRejections()
    {
        using (var s = new Session(Pair(60))) {
            var ui = s.Ui; Define(ui, "global", "", "room = workspace"); Define(ui, "clip:picture", "me", "me = clip \"picture\"");
            string before = Fingerprint(Project(ui)) + Places(Project(ui)); int revision = (int)Get(ui, "revision");
            Action<Action, string> reject = (action, word) => {
                Call(ui, "Guard", action);
                Require(Status(ui).Contains("Error") && Status(ui).Contains(word), "Rejection did not name " + word + ": " + Status(ui));
                Require(Fingerprint(Project(ui)) + Places(Project(ui)) == before && (int)Get(ui, "revision") == revision, "Rejected edit changed snapshot/history revision");
            };
            reject(() => Define(ui, "clip:picture", "me", "me = clip \"picture\"", "room = workspace"), "room");
            reject(() => Define(ui, "clip:picture", "me", "me = clip \"picture\"", "me = track \"v\""), "me");
            reject(() => Define(ui, "clip:picture", "me", "me = clip \"picture\" in lane", "lane = track \"v\" in me"), "cycle");
            reject(() => Define(ui, "clip:picture", "me", "me = nebula"), "unsupported");
            reject(() => Define(ui, "clip:picture", "me", "me = track \"absent\""), "absent");
            reject(() => Define(ui, "clip:picture", "me", "me = clip \"picture\" in absent"), "absent");
            reject(() => Define(ui, "clip:picture", "me", "me = clip \"picture\" in wrong", "wrong = track \"a\""), "me");
            reject(() => Define(ui, "clip:picture", "missing", "me = clip \"picture\""), "missing");
            reject(() => Define(ui, "clip:picture", "me", "me = workspace"), "there:");
            reject(() => Define(ui, "clip:picture", "me", "me = clip \"picture\"", "track = timeline"), "reserved");
            Call(ui, "Undo"); Require(Project(ui).Clips[0].Wheres.Count == 0 && Project(ui).GlobalWheres.Count == 1, "Invalid edit added undo entry");
        }
    }
    static void ScopedUiEdits()
    {
        using (var s = new Session(Pair(60))) {
            var ui = s.Ui; Define(ui, "global", "", "picturePlace = clip \"picture\"", "videoLane = track \"v\"");
            Define(ui, "clip:picture", "me", "me = clip \"picture\" in videoLane"); Define(ui, "clip:sound", "me", "me = clip \"sound\"");
            string original = Places(Project(ui)); Select(ui, "picture"); Set(ui, "playhead", 20L); Call(ui, "Split");
            Require(Project(ui).Clips.Count == 4 && Project(ui).Clips.Where(c => c.Id != "picture" && c.Id != "sound").All(c => c.Wheres.Count == 0 && c.Where == ""), "Split right inherited places");
            Require(Project(ui).Clips.Find(c => c.Id == "picture").Where == "me", "Split left lost reference"); Call(ui, "Undo"); Call(ui, "Redo"); Call(ui, "Undo");
            Require(Places(Project(ui)) == original, "Split history lost declarations");
            Select(ui, "picture"); Set(ui, "playhead", 10L); Call(ui, "TrimIn"); Require(Places(Project(ui)) == original, "Trim changed declarations"); Call(ui, "Undo");
            Select(ui, "picture"); string before = Fingerprint(Project(ui)) + Places(Project(ui));
            Call(ui, "Guard", new Action(() => Call(ui, "Delete"))); Require(Status(ui).Contains("picturePlace") && Fingerprint(Project(ui)) + Places(Project(ui)) == before, "Bound remove not atomic/actionable");
            Call(ui, "AddTrack", "video"); string newLane = Project(ui).Tracks.Last().Id; Select(ui, "picture");
            var combo = (ComboBox)Get(ui, "track"); combo.SelectedIndex = combo.Items.Count - 1;
            before = Fingerprint(Project(ui)) + Places(Project(ui)); Call(ui, "Guard", new Action(() => Call(ui, "ApplyInspector")));
            Require(Status(ui).Contains("me") && Fingerprint(Project(ui)) + Places(Project(ui)) == before, "Bound move not atomic/actionable");
            Define(ui, "clip:picture", "me", "me = clip \"picture\""); Select(ui, "picture"); combo.SelectedIndex = combo.Items.Count - 1; Call(ui, "ApplyInspector");
            Require(Project(ui).Clips.Find(c => c.Id == "picture").TrackId == newLane, "Move after releasing parent failed");
            Define(ui, "global", "", "videoLane = track \"v\""); Select(ui, "picture"); Call(ui, "Delete"); Require(Project(ui).Clips.Count == 0, "Own local scope prevented linked removal"); Call(ui, "Undo");
            string places = Places(Project(ui)); Call(ui, "AddTitle"); Require(Project(ui).GlobalWheres.Count == 1 && Project(ui).Clips.Find(c => c.Id == "picture").Where == "me", "Insertion dropped existing declarations"); Call(ui, "Undo"); Require(Places(Project(ui)) == places, "Insertion undo lost places");
            Set(ui, "sourceOut", 15L); Call(ui, "AddAsset"); Require(Project(ui).Clips.Count == 4 && Project(ui).Clips.Find(c => c.Id == "picture").Where == "me", "Media insertion dropped scopes");
        }
    }
    static void ScopedUiPersistence()
    {
        using (var s = new Session(Pair(60))) {
            var ui = s.Ui; string legacy = Path.Combine(output, "legacy.trio"); Save(ui, legacy); string expectedLegacy = Fingerprint(Project(ui)); Call(ui, "LoadProject", legacy, false); Idle(ui);
            Require(Fingerprint(Project(ui)) == expectedLegacy && Project(ui).GlobalWheres.Count == 0, "Legacy meaning changed");
            Define(ui, "global", "", "room = workspace", "sequence = timeline"); Define(ui, "clip:picture", "me", "me = clip \"picture\"");
            string expected = Places(Project(ui)), model = Fingerprint(Project(ui)), file = Path.Combine(output, "scoped-roundtrip.trio"); Save(ui, file); Call(ui, "LoadProject", file, false); Idle(ui);
            Require(Places(Project(ui)) == expected && Fingerprint(Project(ui)) == model, "Save/reopen lost scoped composition");
            Define(ui, "clip:picture", "lane", "lane = track \"v\""); string edited = Places(Project(ui)); Call(ui, "Undo"); Require(Places(Project(ui)) == expected, "Reopened history aliases definitions"); Call(ui, "Redo"); Require(Places(Project(ui)) == edited, "Reopened redo lost definitions");
            Call(ui, "Autosave"); string recovery = (string)Get(ui, "recoveryPath"); Until(() => File.Exists(recovery) && !(bool)Get(ui, "autosaving"), 5000, "Scoped autosave missing");
            Call(ui, "LoadProject", recovery, true); Idle(ui); Require(Places(Project(ui)) == edited && (bool)Get(ui, "dirty"), "Recovery lost scoped edit");
            Call(ui, "SelectWhereScope", "clip:picture"); Require(((Label)Get(ui, "whereResolved")).Text.Contains("track \"v\""), "Recovered place resolution changed");
        }
    }
    static void ScopedUiDialog()
    {
        using (var s = new Session(Pair(60))) {
            var ui = s.Ui; Define(ui, "clip:picture", "me", "me = clip \"picture\""); Call(ui, "SelectWhereScope", "clip:picture");
            string before = Fingerprint(Project(ui)) + Places(Project(ui));
            Action<Action<Form>> dialog = interact => {
                Exception failure = null;
                using (var timer = new Timer { Interval = 20 }) {
                    timer.Tick += delegate {
                        var form = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "Clip: picture — where");
                        if (form == null) return;
                        timer.Stop();
                        try { interact(form); } catch (Exception ex) { failure = ex; }
                        finally { if (!form.IsDisposed) form.Close(); }
                    };
                    timer.Start(); Call(ui, "EditWhereDefinitions");
                }
                if (failure != null) throw failure;
            };
            dialog(form => {
                var grid = Descendants(form).OfType<DataGridView>().Single(); grid.Rows[0].Cells[1].Value = "clip \"missing\"";
                Descendants(form).OfType<Button>().Single(b => b.Text == "Apply definitions").PerformClick();
                Require(form.Visible && Descendants(form).OfType<Label>().Any(l => l.Text.Contains("missing") && l.Text.Contains("where:")), "Invalid dialog edit not retained with named error");
                Require(Fingerprint(Project(ui)) + Places(Project(ui)) == before, "Invalid dialog changed project");
                Descendants(form).OfType<Button>().Single(b => b.Text == "Cancel").PerformClick();
            });
            Require(Fingerprint(Project(ui)) + Places(Project(ui)) == before, "Cancel changed project");
            dialog(form => {
                var grid = Descendants(form).OfType<DataGridView>().Single(); grid.Rows[0].Cells[0].Value = "renamed";
                Descendants(form).OfType<TextBox>().Single().Text = "renamed";
                using (var bitmap = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size)); bitmap.Save(Path.Combine(output, "where-dialog.png")); }
                Descendants(form).OfType<Button>().Single(b => b.Text == "Apply definitions").PerformClick();
                Require(Project(ui).Clips[0].Where == "renamed" && Project(ui).Clips[0].Wheres[0].Name == "renamed", "Dialog rename was not atomic");
            });
            Call(ui, "Undo"); Require(Fingerprint(Project(ui)) + Places(Project(ui)) == before, "Dialog undo mismatch");
        }
    }
    static void ScopedUiVisuals()
    {
        var p = Pair(40);
        p.GlobalWheres.Add(new CutBinding { Name = "picturePlace", Kind = "clip", TargetId = "picture" });
        p.Clips[0].Where = "picturePlace";
        p.Assets[0].Wheres.Add(new CutBinding { Name = "lane", Kind = "track", TargetId = "v" });
        using (var s = new Session(p)) {
            var ui = s.Ui; string original = Places(Project(ui));
            Until(() => ((Dictionary<string, Bitmap>)Get(ui, "thumbnails")).ContainsKey("source"), 10000, "Scoped source thumbnail missing: " + Status(ui));
            Call(ui, "PreviewSource"); Until(() => Get(ui, "previewCancel") == null, 10000, "Scoped source preview did not finish");
            var image = (Bitmap)((PictureBox)Get(ui, "preview")).Image;
            Require(image != null && image.GetPixel(10, 10).R > image.GetPixel(10, 10).B + 100, "Scoped source preview did not render red fixture: " + Status(ui));
            Require(Places(Project(ui)) == original, "Source-only preview changed composition places");
        }
    }
    static void WhereTests()
    {
        Test("where UI creation/binding/resolution/save/reopen", ScopedUiCreation);
        Test("where all intention scopes/independent locals/undefined reference", ScopedUiScopes);
        Test("where invalid definitions atomic/named/no undo entry", ScopedUiRejections);
        Test("where linked edits/move/remove guards/insertion/history", ScopedUiEdits);
        Test("where legacy/save/reopen/autosave/recovery/history", ScopedUiPersistence);
        Test("where definition dialog/rejection/cancel/atomic rename", ScopedUiDialog);
        Test("where source preview/thumbnail retain composition scopes", ScopedUiVisuals);
    }
}
