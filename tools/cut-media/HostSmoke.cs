using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;
using Trio;

class CutHostSmoke
{
    static void Check(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("PASS " + name); }
    static CutProject Project(ISpecies species) { return (CutProject)typeof(CutSpecies).GetField("project", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(species); }
    [STAThread] static int Main(string[] args)
    {
        string original = Environment.CurrentDirectory;
        string scratch = Path.Combine(Path.GetTempPath(), "Trio-host-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Application.EnableVisualStyles(); Directory.CreateDirectory(scratch);
            string root = args.Length > 0 ? Path.GetFullPath(args[0]) : original;
            Environment.CurrentDirectory = scratch;
            var layers = FieldParser.Parse(Path.Combine(root, "fields/cut-layers.trio"));
            string firstName = FieldParser.NameOf(layers);
            ISpecies first = SpeciesHost.Read(layers);
            var broken = FieldParser.Parse(Path.Combine(root, "fields/cut-broken.trio"));
            ISpecies second = SpeciesHost.Read(broken);
            Check(first is CutSpecies && second is CutSpecies && !object.ReferenceEquals(first, second), "cut creates per-field species instances");
            Check(FieldParser.NameOf(layers) == firstName && firstName != FieldParser.NameOf(broken), "parsed field names survive subsequent loads");
            Check(Project(first).Assets.All(a => Path.IsPathRooted(a.Path) && File.Exists(a.Path)), "original field directory resolves media under different cwd");
            Check(CutModel.Duration(Project(first)) == 120 && CutModel.Duration(Project(second)) == 90, "two compositions retain distinct durations");
            Check(CutModel.CheckPromises(Project(second)).Any(c => c.State == "unmet" && c.Name.Contains("two-seconds")), "deliberately unmet promise retained through host");
            Check(!first.Holds(new Intention { That = "invented rendering", There = "workspace" }), "unknown intention not claimed by adapter");
            using (var one = first.Build())
            using (var two = first.Build())
            {
                Check(one is CutPanel && two is CutPanel && !object.ReferenceEquals(one, two), "host builds independent actual CutPanel controls");
                var field = typeof(CutPanel).GetField("history", BindingFlags.Instance | BindingFlags.NonPublic);
                var a = (CutHistory)field.GetValue(one); var b = (CutHistory)field.GetValue(two);
                CutProject changed = CutModel.Clone(a.Current); changed.Name = "edited window"; a.Apply(changed);
                Check(b.Current.Name != "edited window" && Project(first).Name != "edited window", "editing one window cannot leak into another or host template");
            }
            using (var form = new SpeciesForm(layers, first))
            {
                Check(form.Text.Contains(firstName), "host title uses field-local name");
                Check(form.Controls.OfType<Label>().Any(l => l.Text.Contains("not output verification") && !l.Text.Contains("intentions held")), "host status distinguishes loading from result verification");
            }
            string bad = Path.Combine(scratch, "invalid.trio");
            File.WriteAllText(bad, "field: invalid\nthere: workspace\nthat: cut version=1 invented=oops\nresult: unsupported\n");
            bool rejected = false;
            try { SpeciesHost.Read(FieldParser.Parse(bad)); } catch (FormatException e) { rejected = e.Message.Contains("invented"); }
            Check(rejected, "host rejects malformed cut with named key diagnostic");
            File.WriteAllText(bad, "field: case-insensitive cut\nthere: workspace\nthat: CuT version=1\nresult: room\n");
            Check(SpeciesHost.Read(FieldParser.Parse(bad)) is CutSpecies, "host recognition matches case-insensitive cut parser");
            Check(SpeciesHost.Read(FieldParser.Parse(Path.Combine(root, "fields/calendar.trio"))) == null, "calendar remains in original substrate");
            string legacy = Path.Combine(scratch, "legacy.trio");
            File.WriteAllText(legacy, "field: legacy location prose\nthere: outside\nthat: witness a place\nresult: where the old path ends\n");
            var legacyField = FieldParser.Parse(legacy);
            Check(legacyField.Count == 1 && legacyField[0].Result == "where the old path ends", "legacy where result prose remains literal");
            Check(FieldParser.SourcePath(legacyField) == Path.GetFullPath(legacy) && FieldParser.NameOf(layers) == firstName, "legacy load preserves own path and earlier cut identity");
            Console.WriteLine("All cut host checks passed"); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { Environment.CurrentDirectory = original; try { Directory.Delete(scratch, true); } catch { } }
    }
}
