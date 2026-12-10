using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Trio;

// Windows: fields/video-editor-decode.trio end to end, in a scratch store. A clip in the
// store, [clip] through [harbour.mjpeg] at N ms inside [mother.video-room], and [frame]
// shown inside the preview window. Only field text and Mother's definitions change.
class DecodeTests
{
    static int passed;
    static void Check(bool ok,string name,string detail="") {Console.WriteLine((ok?"PASS ":"FAIL ")+name+(detail==""?"":": "+detail));if(!ok) throw new Exception("FAIL "+name);passed++;}
    static string source;
    static List<Intention> Field(Func<string,string> edit=null) {
        string text=edit==null ? source : edit(source);
        return FieldParser.ParseLines(text.Replace("\r","").Split('\n'),null);
    }
    static Intention Named(List<Intention> f,string name) {return f.Single(i=>ResultName.Of(i)==name);}
    static WindowSpecies Read(List<Intention> f) {return (WindowSpecies)SpeciesHost.Read(f);}
    static string Define(string dir,string text) {
        string p=Path.Combine(dir,"defs.trio");File.WriteAllText(p,text);string refusal;
        return MotherScope.Install(p,out refusal) ?? ("refused: "+refusal);
    }
    const string Room="field: video-room\n\nthere: the harbour\nthat: an environment with {0} bytes of working memory\nresult: [video-room]\n";

    // Renders the field's real panel and returns the preview pixels' agreement with a BMP.
    static int PreviewDifferences(List<Intention> field,WindowSpecies species,byte[] bmp,string save)
    {
        using(var form=new SpeciesForm(field,species)) {
            form.ClientSize=new Size(800,600);form.Show();Application.DoEvents();
            var panel=form.Controls.OfType<WindowPanel>().Single();
            using(var capture=new Bitmap(panel.Width,panel.Height)) {
                panel.DrawToBitmap(capture,panel.ClientRectangle);
                if(save!=null) capture.Save(save,ImageFormat.Png);
                var spec=WindowSpec.Read(Named(field,"preview-window"));Rectangle pane=spec.Bounds(panel.ClientSize);
                Rectangle body=new Rectangle(pane.X+2,pane.Y+30,pane.Width-4,pane.Height-32);
                int differences=0;
                using(var image=FrameBitmap.Decode(bmp)) {
                    Rectangle target=FrameBitmap.Fit(image.Size,body);
                    for(int y=8;y<image.Height-8;y+=11) for(int x=8;x<image.Width-8;x+=13) {
                        int dx=target.X+(2*x+1)*target.Width/(2*image.Width);
                        int dy=target.Y+(2*y+1)*target.Height/(2*image.Height);
                        if(capture.GetPixel(dx,dy).ToArgb()!=image.GetPixel(x,y).ToArgb()) differences++;
                    }
                }
                form.Close();
                return differences;
            }
        }
    }

    [STAThread] static int Main(string[] args)
    {
        try {
            string ships=Path.GetFullPath(args[0]),repo=Path.GetFullPath(args[1]);
            source=File.ReadAllText(Path.Combine(repo,"fields","video-editor-decode.trio"));
            string scratch=Path.Combine(ships,"decode-scratch");
            if(Directory.Exists(scratch)) Directory.Delete(scratch,true);
            string store=Path.Combine(scratch,"store");Directory.CreateDirectory(Path.Combine(store,"harbour"));
            File.Copy(Path.Combine(ships,"mjpeg.trioshp"),Path.Combine(store,"harbour","mjpeg.trioshp"));
            File.WriteAllLines(Path.Combine(store,"harbour","keep.ships"),File.ReadAllLines(Path.Combine(ships,"kept.txt")).Where(l=>l.StartsWith("mjpeg ")).ToArray());
            File.Copy(Path.Combine(repo,"tests","native","clip","sample.avi"),Path.Combine(store,"sample.avi"));
            using(TrioPaths.StandIn(store,Path.Combine(scratch,"fields"))) {
                var f=Field();var s=Read(f);
                Check(f.Count==6,"the editor field reads as six intentions");
                Check(s.Holds(Named(f,"clip")),"[clip]: sample.avi found in the store");
                Check(!s.Holds(Named(f,"frame")) && s.Why(Named(f,"frame"))=="Mother holds no [video-room]","before Mother holds the room the ship is refused",s.Why(Named(f,"frame")));
                Check(!s.Holds(Named(f,"shown-frame")) && s.Why(Named(f,"shown-frame"))=="its ship [frame] did not run","and nothing is shown in its place",s.Why(Named(f,"shown-frame")));

                Check(Define(scratch,string.Format(Room,65536)).EndsWith("generation 1"),"Mother holds [video-room] with 65536 bytes");
                f=Field();s=Read(f);
                Check(f.All(s.Holds),"all six intentions held: windows, clip, ship and shown frame");
                var deck=typeof(WindowSpecies);
                byte[] frame0=NativeRun.Run(NativeShip.Read(File.ReadAllBytes(Path.Combine(store,"harbour","mjpeg.trioshp")),File.ReadAllLines(Path.Combine(store,"harbour","keep.ships"))[0].Split(' ')[1]),
                    new NativeGrant(65536,65536,1<<20),Request(0,File.ReadAllBytes(Path.Combine(store,"sample.avi"))),1<<20,1UL<<30,FrameBitmap.MaxBytes).Output;
                Check(PreviewDifferences(f,s,frame0,Path.Combine(ships,"windows-decode.png"))==0,"the real Windows preview shows the ship's decoded frame, sampled pixel for pixel");

                var later=Field(t=>t.Replace("at 0 ms","at 800 ms"));var ls=Read(later);
                Check(later.All(ls.Holds) && PreviewDifferences(later,ls,frame0,Path.Combine(ships,"windows-decode-800ms.png"))>0,"at 800 ms the same field shows a different frame");
                var beyond=Field(t=>t.Replace("at 0 ms","at 1000 ms"));var bs=Read(beyond);
                Check(!bs.Holds(Named(beyond,"frame")) && bs.Why(Named(beyond,"frame"))=="module reported error 0x80000013","1000 ms is beyond the clip: the ship's own refusal is named",bs.Why(Named(beyond,"frame")));
                Check(!bs.Holds(Named(beyond,"shown-frame")),"and no old frame is shown");

                var missing=Field(t=>t.Replace("a clip \"sample.avi\"","a clip \"missing.avi\""));var ms=Read(missing);
                Check(ms.Why(Named(missing,"clip"))=="no clip \"missing.avi\" in the store","a clip not in the store is refused",ms.Why(Named(missing,"clip")));
                Check(ms.Why(Named(missing,"frame"))=="its material [clip] is not held","the clip through the ship is refused before entry",ms.Why(Named(missing,"frame")));
                var stray=Field(t=>t.Replace("that: [clip], through","that: [tape], through"));var ss=Read(stray);
                Check(ss.Why(Named(stray,"frame"))=="its material [tape] names no clip in this field","a name no clip carries, through a ship, is refused",ss.Why(Named(stray,"frame")));
                var noShip=Field(t=>t.Replace("that: [frame]","that: [still]"));var ns=Read(noShip);
                Check(ns.Why(Named(noShip,"shown-frame"))=="[still] names no ship result in this field","showing a name no ship carries is refused",ns.Why(Named(noShip,"shown-frame")));
                var twice=Field(t=>t+"\nthere: inside [files-window]\nthat: [frame]\nresult: [second]\n");var ts=Read(twice);
                Check(!ts.Holds(Named(twice,"shown-frame")) && !ts.Holds(Named(twice,"second")),"two shown frames at once are refused (one receive room)");
                var badPlace=Field(t=>t.Replace("a clip \"sample.avi\"","a clip \"sample.avi\" twice"));var bp=Read(badPlace);
                Check(!bp.Holds(Named(badPlace,"clip")),"unread words after a clip are refused",bp.Why(Named(badPlace,"clip")));

                Check(Define(scratch,string.Format(Room,8)).EndsWith("generation 2"),"Mother redefines [video-room] with 8 bytes");
                f=Field();s=Read(f);
                Check(s.Why(Named(f,"frame"))=="insufficient scratch grant" && !s.Holds(Named(f,"shown-frame")),"same field: refused before entry, nothing shown",s.Why(Named(f,"frame")));
                Check(Define(scratch,string.Format(Room,65536)).EndsWith("generation 3"),"Mother gives 65536 bytes back");
                f=Field();s=Read(f);
                Check(f.All(s.Holds),"same field holds again with no rebuild");
                Check(NativeInstance.LiveRegions==0,"no grant is still held after every run",NativeInstance.LiveRegions+" regions");
            }
            Console.WriteLine("DECODE_WINDOWS: "+passed+" passed");
            return 0;
        } catch(Exception e) {Console.WriteLine(e.Message);Console.WriteLine("DECODE_WINDOWS: failed after "+passed);return 1;}
    }
    static byte[] Request(long atMs,byte[] clip) {
        var b=new byte[16+clip.Length];System.Text.Encoding.ASCII.GetBytes("TRIOREQ1").CopyTo(b,0);
        BitConverter.GetBytes(atMs).CopyTo(b,8);clip.CopyTo(b,16);return b;
    }
}
