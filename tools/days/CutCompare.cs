// Prints the film a cut field makes, one line per asset, lane and clip (reflection into Trio.exe),
// so a prose field and a token field can be compared: CutCompare.exe Trio.exe field.trio
using System; using System.Collections; using System.Collections.Generic; using System.Reflection;
static class CutCompare {
  static object F(object o, string n) { return o.GetType().GetField(n).GetValue(o); }
  [STAThread] static int Main(string[] a) {
    var asm = Assembly.LoadFrom(a[0]);
    string path = System.IO.Path.GetFullPath(a[1]);
    var field = asm.GetType("Trio.FieldParser").GetMethod("Parse").Invoke(null, new object[] { path });
    var sp = Activator.CreateInstance(asm.GetType("Trio.CutSpecies"), new object[] { field, path });
    var p = sp.GetType().GetField("project", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(sp);
    var lines = new List<string>();
    lines.Add("cut " + F(p,"Width") + "x" + F(p,"Height") + " " + F(p,"FpsNum") + "/" + F(p,"FpsDen") + " " + F(p,"AudioRate"));
    foreach (var x in (IEnumerable)F(p,"Assets")) lines.Add("asset " + F(x,"Id") + " " + F(x,"Kind") + " " + System.IO.Path.GetFileName((string)F(x,"Path")));
    foreach (var x in (IEnumerable)F(p,"Tracks")) lines.Add("lane " + F(x,"Id") + " " + F(x,"Kind") + " order " + F(x,"Order"));
    var clips = new List<string>();
    foreach (var x in (IEnumerable)F(p,"Clips")) clips.Add("clip " + F(x,"TrackId") + " " + F(x,"AssetId") + " start " + F(x,"Start") + " in " + F(x,"In") + " length " + F(x,"Length") + " fade " + F(x,"FadeIn") + "/" + F(x,"FadeOut") + " gain " + F(x,"Gain"));
    clips.Sort(); lines.AddRange(clips);
    var dur = asm.GetType("Trio.CutModel").GetMethod("Duration", BindingFlags.Public | BindingFlags.Static);
    if (dur != null) lines.Add("duration " + dur.Invoke(null, new object[] { p }));
    foreach (var l in lines) Console.WriteLine(l);
    return 0;
  }
}
