// Freezes a cut field as the editor's Save would, after optional edits, and prints the frozen
// field or the reason it cannot be frozen (reflection into Trio.exe):
//   CutFreeze.exe Trio.exe field.trio [clip.Field=value ...]      e.g. closing.Length=120
//   CutFreeze.exe Trio.exe field.trio --duplicate                 makes the duplicates the field asks for
using System; using System.Collections; using System.Reflection;
static class CutFreeze {
  [STAThread] static int Main(string[] a) {
    var asm = Assembly.LoadFrom(a[0]);
    string path = System.IO.Path.GetFullPath(a[1]);
    if (a.Length > 2 && a[2] == "--duplicate") {   // as the window does when the field is shown
      var field = asm.GetType("Trio.FieldParser").GetMethod("Parse", new[] { typeof(string) }).Invoke(null, new object[] { path });
      var species = asm.GetType("Trio.SpeciesHost").GetMethod("Read", new[] { field.GetType(), typeof(string) }).Invoke(null, new object[] { field, path });
      System.Collections.Generic.List<string> results;
      if (species != null)
        results = (System.Collections.Generic.List<string>)species.GetType().GetMethod("Duplicate", Type.EmptyTypes).Invoke(species, null);
      else {
        using (var form = (System.IDisposable)System.Activator.CreateInstance(asm.GetType("Trio.SubstrateForm"), new object[] { field }))
          results = (System.Collections.Generic.List<string>)form.GetType().GetMethod("Duplicate", Type.EmptyTypes).Invoke(form, null);
      }
      foreach (var told in results) Console.WriteLine(told);
      return 0;
    }
    var p = asm.GetType("Trio.CutField").GetMethod("Load").Invoke(null, new object[] { path });
    for (int i = 2; i < a.Length; i++) {
      string[] kv = a[i].Split('='); string[] cf = kv[0].Split('.');
      foreach (var c in (IEnumerable)p.GetType().GetField("Clips").GetValue(p))
        if ((string)c.GetType().GetField("Id").GetValue(c) == cf[0]) {
          var f = c.GetType().GetField(cf[1]);
          f.SetValue(c, Convert.ChangeType(kv[1], f.FieldType, System.Globalization.CultureInfo.InvariantCulture));
        }
    }
    var freeze = asm.GetType("Trio.CutProse").GetMethod("Freeze", BindingFlags.Public | BindingFlags.Static);
    var args = new object[] { p, System.IO.Path.GetDirectoryName(path), null };
    var text = (string)freeze.Invoke(null, args);
    if (text == null) { Console.WriteLine("not frozen: " + args[2]); return 2; }
    Console.Write(text); return 0;
  }
}
