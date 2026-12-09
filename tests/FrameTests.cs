using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Trio;

class FrameTests
{
    static int passed;
    static void Check(bool ok,string name) {if(!ok) throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
    static List<Intention> Field(string url,string suffix) {
        string text=File.ReadAllText("fields/video-editor-frame.trio").Replace("http://10.0.2.2:8790/frame?clip=sample&at_ms=0",url+suffix);
        return FieldParser.ParseLines(text.Split(new[]{'\n'}),null);
    }
    static WindowSpecies Settled(List<Intention> field) {var s=(WindowSpecies)SpeciesHost.Read(field);s.Prepare();return s;}
    [STAThread] static void Main(string[] args)
    {
        string url=args[0],output=args[1];Directory.CreateDirectory(output);
        byte[] expected=File.ReadAllBytes(Path.Combine(output,"expected.bmp"));
        using(var image=FrameBitmap.Decode(expected)) Check(image.Width<=320 && image.Height<=180,"actual ship BMP validates");
        foreach(int offset in new[]{10,14,18,22,30,34,46}) {
            byte[] bad=(byte[])expected.Clone();
            Array.Copy(BitConverter.GetBytes(offset==18 || offset==22 ? uint.MaxValue : 7u),0,bad,offset,4);
            bool refused=false;try {using(var image=FrameBitmap.Decode(bad)) {}}catch(FormatException) {refused=true;}
            Check(refused,"malformed BMP refused at header "+offset);
        }
        foreach(string suffix in new[]{"/frame?clip=sample&at_ms=0 with words","/frame#fragment"}) {
            var f=Field(url,suffix);Check(FrameSpec.Read(f[3])==null,"invalid frame URL refused");
        }
        var good=Field(url,"/frame?clip=sample&at_ms=0");
        var before=(WindowSpecies)SpeciesHost.Read(good);Check(!before.Holds(good[3]),"grammar alone never claims delivered frame");
        var species=Settled(good);Check(good.All(species.Holds),"all four intentions held after actual HTTP frame crossing");
        using(var form=new SpeciesForm(good,species)) {
            form.ClientSize=new Size(800,600);form.Show();Application.DoEvents();
            var panel=form.Controls.OfType<WindowPanel>().Single();
            using(var capture=new Bitmap(panel.Width,panel.Height)) {
                panel.DrawToBitmap(capture,panel.ClientRectangle);capture.Save(Path.Combine(output,"windows-frame.png"),ImageFormat.Png);
                var spec=WindowSpec.Read(good[1]);Rectangle pane=spec.Bounds(panel.ClientSize);
                Rectangle body=new Rectangle(pane.X+2,pane.Y+30,pane.Width-4,pane.Height-32);
                using(var image=FrameBitmap.Decode(expected)) {
                    Rectangle target=FrameBitmap.Fit(image.Size,body);
                    int differences=0;
                    // Samples at corresponding nearest-neighbour source cells, away from edges.
                    for(int y=8;y<image.Height-8;y+=11) for(int x=8;x<image.Width-8;x+=13) {
                        int dx=target.X+(2*x+1)*target.Width/(2*image.Width);
                        int dy=target.Y+(2*y+1)*target.Height/(2*image.Height);
                        if(capture.GetPixel(dx,dy).ToArgb()!=image.GetPixel(x,y).ToArgb()) differences++;
                    }
                    Check(differences==0,"actual Windows preview pixels match decoded video frame");
                }
            }
            Check(form.Unheld==0,"real form reports runtime delivery held");form.Close();
        }
        foreach(string suffix in new[]{"/frame?clip=missing&at_ms=0","/bad-type","/truncated","/bad-bmp","/redirect","/encoded"}) {
            var f=Field(url,suffix);var s=Settled(f);
            Check(!s.Holds(f[3]) && s.Why(f[3])!=null,"bad delivery is refused: "+suffix);
            using(var body=s.Build()) {}
        }
        var missing=Field(url,"/frame?clip=sample&at_ms=0");missing[3].There="inside [missing]";
        var missingSpecies=Settled(missing);Check(!missingSpecies.Holds(missing[3]),"missing window target refused before network");
        var duplicate=Field(url,"/frame?clip=sample&at_ms=0");duplicate.Add(new Intention {There=duplicate[3].There,That=duplicate[3].That,Result="[other]"});
        var duplicates=Settled(duplicate);Check(!duplicates.Holds(duplicate[3]) && !duplicates.Holds(duplicate[4]),"multiple simultaneous frames refused without partial acceptance");
        var portProbe=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);portProbe.Start();
        int closedPort=((System.Net.IPEndPoint)portProbe.LocalEndpoint).Port;portProbe.Stop();
        var offline=Field("http://127.0.0.1:"+closedPort,"/frame?clip=sample&at_ms=0");var offlineSpecies=Settled(offline);
        Check(!offlineSpecies.Holds(offline[3]),"disconnected ship is unheld, not an old frame");
        Console.WriteLine("FRAME_WINDOWS: "+passed+" passed");
    }
}
