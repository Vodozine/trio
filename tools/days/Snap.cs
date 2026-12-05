// Renders a held field's window to a PNG without user interaction (reflection into Trio.exe).
// Optional 4th arg: "record:<ms>" arms track one and records that long before the picture (tape).
using System; using System.Drawing; using System.Reflection; using System.Windows.Forms;
static class Snap {
  [STAThread] static int Main(string[] a) {
    var asm = Assembly.LoadFrom(a[0]);
    var parse = asm.GetType("Trio.FieldParser").GetMethod("Parse");
    var field = parse.Invoke(null, new object[] { System.IO.Path.GetFullPath(a[1]) });
    // A field a species claims (cut) opens in the species window, as Trio.exe does.
    var species = asm.GetType("Trio.SpeciesHost").GetMethod("Read", new[] { field.GetType(), typeof(string) }).Invoke(null, new object[] { field, System.IO.Path.GetFullPath(a[1]) });
    var form = species != null
      ? (Form)Activator.CreateInstance(asm.GetType("Trio.SpeciesForm"), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { field, species }, null)
      : (Form)Activator.CreateInstance(asm.GetType("Trio.SubstrateForm"), new object[] { field });
    form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-4000, -4000); form.ShowInTaskbar = false;
    form.Show(); Application.DoEvents();
    if (a.Length > 3 && a[3].StartsWith("record:")) {
      int ms = int.Parse(a[3].Substring(7));
      var t = form.GetType(); var flags = BindingFlags.NonPublic | BindingFlags.Instance;
      t.GetMethod("StartRecord", flags).Invoke(form, new object[] { 0 });
      var until = DateTime.Now.AddMilliseconds(ms);
      while (DateTime.Now < until) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
      Console.WriteLine("needleLevel=" + t.GetField("needleLevel", flags).GetValue(form) + " ear=" + (t.GetField("ear", flags).GetValue(form) != null));
      using (var bmp = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size)); bmp.Save(a[2]); }
      t.GetMethod("StopAll", flags).Invoke(form, null);
      form.Close(); return 0;
    }
    using (var bmp = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size)); bmp.Save(a[2]); }
    form.Close(); return 0;
  }
}
