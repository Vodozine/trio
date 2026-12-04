// Settles a field without showing it and prints private substrate state by name (reflection into Trio.exe):
// Probe.exe Trio.exe field.trio turnTaking turnSounding holdKeeping tapeTracks
using System; using System.Collections; using System.Reflection; using System.Windows.Forms;
static class Probe {
  [STAThread] static int Main(string[] a) {
    var asm = Assembly.LoadFrom(a[0]);
    var field = asm.GetType("Trio.FieldParser").GetMethod("Parse").Invoke(null, new object[] { System.IO.Path.GetFullPath(a[1]) });
    var form = (Form)Activator.CreateInstance(asm.GetType("Trio.SubstrateForm"), new object[] { field });
    var parts = new System.Collections.Generic.List<string>();
    for (int i = 2; i < a.Length; i++) {
      object v = form.GetType().GetField(a[i], BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
      var list = v as IList; string s;
      if (list != null) { var xs = new string[list.Count]; for (int k = 0; k < list.Count; k++) xs[k] = list[k].ToString(); s = string.Join(",", xs); }
      else s = v.ToString();
      parts.Add(a[i] + "=" + s);
    }
    Console.WriteLine(string.Join(" ", parts.ToArray()));
    form.Dispose(); return 0;
  }
}
