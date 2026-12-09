using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Trio;

class WindowTests
{
    static void Check(bool b,string s) { if(!b) throw new Exception(s); Console.WriteLine("PASS "+s); }
    [STAThread] static void Main()
    {
        var f=FieldParser.Parse("fields/video-editor.trio");
        var s=SpeciesHost.Read(f);
        Check(s is WindowSpecies,"shared editor layout uses generic windows");
        foreach(var it in f) Check(s.Holds(it),it.ShortName());
        var files=WindowSpec.Read(f[0]);
        Check(files.Bounds(new Size(800,500))==new Rectangle(16,10,176,340),"narrow upper-left pane geometry");
        foreach(var place in new[]{"the canvas, from 2,2 to 101,98","the canvas, from 24,2 to 2,70","the canvas, from 2,2 to 2,70","the canvas, from -1,2 to 98,98","the canvas, from 2.5,2 to 98,98","elsewhere"})
            Check(WindowSpec.Read(new Intention {There=place,That=f[0].That})==null,"refuse "+place);
        Check(WindowSpec.Read(new Intention {There=f[0].There,That=f[0].That+", playing"})==null,"unread words refused");
        Check(WindowSpec.Read(new Intention {There="outside",That=f[0].That})==null,"outside is never held");
        Directory.CreateDirectory("artifacts/video-editor");
        using(var form=new SpeciesForm(f,s)) {
            form.ClientSize=new Size(1000,660);
            form.Show(); System.Windows.Forms.Application.DoEvents();
            using(var bmp=new Bitmap(form.ClientSize.Width,form.ClientSize.Height)) {
                form.DrawToBitmap(bmp,form.ClientRectangle);
                bmp.Save("artifacts/video-editor/windows.png",ImageFormat.Png);
            }
            Check(form.Unheld==0,"all layout intentions held in real form");
            form.Close();
        }
    }
}
