using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Trio;

// Windows holds metal's number/text vocabulary, locally and in Mother ([mother.name]).
// Runs the same field files metal's own proofs use.
class BindingsTests
{
    static int passed;
    static void Check(bool ok,string name) {if(!ok) throw new Exception("FAIL "+name);passed++;Console.WriteLine("PASS "+name);}
    static string Field(string dir,string name,string text) {string p=Path.Combine(dir,name);File.WriteAllText(p,text);return p;}
    static string Why(string text) {var f=FieldParser.ParseLines(text.Split('\n'),null);var g=new ValueGraph(f,null);g.Settle(DateTime.Now);for(int i=0;i<f.Count;i++) if(!g.Holds(i)) return g.Why(i);return null;}

    static int Main(string[] args)
    {
        try {
            string scratch=Path.Combine(Path.GetTempPath(),"trio-values-"+Guid.NewGuid().ToString("N"));
            string store=Path.Combine(scratch,"store"),tmp=Path.Combine(scratch,"f");
            Directory.CreateDirectory(store);Directory.CreateDirectory(tmp);
            using(TrioPaths.StandIn(store,Path.Combine(scratch,"fields"))) {
                var defined=Harvester.Evaluate("fields/clock-defined.trio");
                Check(defined.Held==9 && defined.Unheld==0,"clock-defined: 9 of 9 held on Windows (was 0 of 9)");
                Check(Regex.IsMatch(defined.Strip,"\\[main-face\\] “[0-2][0-9]:[0-5][0-9]:[0-5][0-9]”"),"[main-face] shows HH:MM:SS from one time snapshot");
                var quiet=Harvester.Evaluate("fields/clock-quiet.trio");
                Check(quiet.Held==6 && Regex.IsMatch(quiet.Strip,"“Time [0-2][0-9]\\.[0-5][0-9]”"),"clock-quiet: forward references, 6 of 6, \"Time HH.MM\"");

                var before=Harvester.Evaluate("fields/shared-clock-left.trio");
                Check(before.Held==0 && before.Strip.Contains("Mother's named definition is missing or not held"),"before define: [mother.clock-face] confessed, no fallback");

                string refusal;
                Check(MotherScope.Install(Path.GetFullPath("fields/mother-clock-definitions.trio"),out refusal)!=null,"Mother accepts metal's seven clock definitions");
                var left=Harvester.Evaluate("fields/shared-clock-left.trio");var right=Harvester.Evaluate("fields/shared-clock-right.trio");
                Check(left.Held==2 && right.Held==1,"shared-clock-left 2 of 2 and shared-clock-right 1 of 1 through [mother.clock-face]");
                Check(Regex.IsMatch(right.Strip,"“[0-2][0-9]:[0-5][0-9]:[0-5][0-9]”"),"child shows Mother's text without holding her seven intentions");

                string leftBytes=File.ReadAllText("fields/shared-clock-left.trio");
                Check(MotherScope.Install(Path.GetFullPath("tests/native/mother-room-and-clock.trio"),out refusal)!=null,"Mother holds an environment and values together");
                var after=Harvester.Evaluate("fields/shared-clock-left.trio");
                Check(after.Held==2 && Regex.IsMatch(after.Strip,"“Now [0-2][0-9]:[0-5][0-9]”") && File.ReadAllText("fields/shared-clock-left.trio")==leftBytes,"replacing Mother's definition changes the child view to \"Now HH:MM\"; child file unchanged");
                Check(MotherScope.Definitions().ContainsKey("crc-room"),"the same Mother still holds [crc-room] for ships");

                int gen=MotherScope.Generation;
                Check(MotherScope.Install(Field(tmp,"show.trio","field: s\n\nthere: the clock\nthat: the hour of day\nresult: [h]\n\nthere: the field itself\nthat: text of [h]\nresult: [t]\n\nthere: pixels, at 1,1, size 1\nthat: [t], in white\nresult: [v]\n"),out refusal)==null && refusal.Contains("no displays"),"display in Mother refused (metal's words)");
                Check(MotherScope.Install(Field(tmp,"cyc.trio","field: c\n\nthere: the field itself\nthat: text joining [b]\nresult: [a]\n\nthere: the field itself\nthat: text joining [a]\nresult: [b]\n"),out refusal)==null && refusal.Contains("cyclic"),"cyclic Mother candidate refused");
                Check(MotherScope.Install(Field(tmp,"ref.trio","field: r\n\nthere: the field itself\nthat: text joining [mother.clock-face]\nresult: [a]\n"),out refusal)==null && refusal.Contains("unheld"),"[mother.x] inside Mother refused");
                Check(MotherScope.Generation==gen && Harvester.Evaluate("fields/shared-clock-left.trio").Held==2,"all three refusals kept the previous generation");

                Check(Why("field: x\nthere: the field itself\nthat: text joining [absent]\nresult: [a]")=="binding refers to a missing result","missing local name (metal's words)");
                Check(Why("field: x\nthere: the field itself\nthat: text joining \"a\"\nresult: [mother.a]")=="mother. is reserved for shared references, not local result names","mother. reserved for local results");
                Check(Why("field: x\nthere: the clock\nthat: the hour of day\nresult: [h]\nthere: the field itself\nthat: text of [h], padded to 9 digits\nresult: [t]")=="digit padding must be 0 to 8 digits","padding above 8 refused");
                Check(Why("field: x\nthere: the field itself\nthat: text joining \"a\"\nresult: [t]\nthere: pixels, at 1,1, size 1\nthat: [t], in imaginary\nresult: [v]")=="a displayed result needs ', in <named ink>'","unknown ink refused");
                Check(Why("field: x\nthere: the field itself\nthat: text joining \"a\" junk\nresult: [t]")=="text joining needs quoted text or [named] values","junk in a join refused");
                Check(Why("field: x\nthere: the clock\nthat: the hour of day\nresult: [h]\nthere: the field itself\nthat: text joining [h]\nresult: [t]")=="text joining needs text; format numeric results first","number joined without formatting refused");
                Check(Why("field: x\nthere: the field itself\nthat: text joining \""+new string('a',60)+"\" \""+new string('b',60)+"\"\nresult: [t]")=="composed text exceeds 96 bytes","96-byte text limit");
            }
            Directory.Delete(scratch,true);
            Console.WriteLine("Values Windows proof: "+passed+" checks passed.");
            return 0;
        } catch(Exception e) {Console.WriteLine(e.Message);Console.WriteLine("Values Windows proof failed after "+passed+" checks.");return 1;}
    }
}
