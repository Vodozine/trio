// Exports the film a cut field makes through the editor's own export (reflection into Trio.exe):
// CutExport.exe Trio.exe field.trio out.mp4
using System; using System.Reflection; using System.Threading;
static class CutExport {
  [STAThread] static int Main(string[] a) {
    var asm = Assembly.LoadFrom(a[0]);
    string path = System.IO.Path.GetFullPath(a[1]);
    var field = asm.GetType("Trio.FieldParser").GetMethod("Parse").Invoke(null, new object[] { path });
    var sp = Activator.CreateInstance(asm.GetType("Trio.CutSpecies"), new object[] { field, path });
    var p = sp.GetType().GetField("project", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(sp);
    using (var media = (IDisposable)Activator.CreateInstance(asm.GetType("Trio.CutMedia")))
      media.GetType().GetMethod("Export").Invoke(media, new object[] { p, System.IO.Path.GetFullPath(a[2]), null, CancellationToken.None });
    return 0;
  }
}
