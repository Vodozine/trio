using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Trio;

// Windows: fields/video-editor-files.trio in a scratch store. A list of two clips in the files
// window, its rows hand-holds; the playhead runs over the chosen clip and [harbour.mjpeg]
// reads it. Time is given explicitly. tests/native/clip/screen.crc (frame start, CRC32 of the
// ship's BMP) is checked here against the ship, and is what the metal proof compares against.
class FilesTests
{
    static int passed;
    static void Check(bool ok,string name,string detail="") {Console.WriteLine((ok?"PASS ":"FAIL ")+name+(detail==""?"":": "+detail));if(!ok) throw new Exception("FAIL "+name);passed++;}
    static string source;
    static List<Intention> Field(Func<string,string> edit=null) {
        string text=(edit==null ? source : edit(source.Replace("\r",""))).Replace("\r","");
        return FieldParser.ParseLines(text.Split('\n'),null);
    }
    static Intention Named(List<Intention> f,string name) {return f.Single(i=>ResultName.Of(i)==name);}
    static WindowSpecies Read(List<Intention> f) {return (WindowSpecies)SpeciesHost.Read(f);}
    static string Why(List<Intention> f,string name) {var s=Read(f);return s.Holds(Named(f,name)) ? null : s.Why(Named(f,name));}
    static Rectangle ListRect(WindowSpecies s,Size size) {var l=s.HeldList;return l.Place.Bounds(s.WindowNamed(l.Place.Window).Bounds(size));}
    static Point Row(WindowSpecies s,Size size,int k) {var r=ListRect(s,size);return new Point(r.X+r.Width/2,r.Y+k*ListSpec.RowHeight+ListSpec.RowHeight/2);}
    static Point Centre(WindowSpecies s,List<Intention> f,string button,Size size) {
        string why;var b=ButtonSpec.Read(Named(f,button),out why);
        var r=b.Place.Bounds(s.WindowNamed(b.Place.Window).Bounds(size));
        return new Point(r.X+r.Width/2,r.Y+r.Height/2);
    }
    static byte[] Frame(NativeShip ship,byte[] clip,long ms) {
        var req=new byte[16+clip.Length];System.Text.Encoding.ASCII.GetBytes("TRIOREQ1").CopyTo(req,0);BitConverter.GetBytes(ms).CopyTo(req,8);clip.CopyTo(req,16);
        return NativeRun.Run(ship,new NativeGrant(65536,65536,1<<20),req,1<<20,1UL<<30,FrameBitmap.MaxBytes).Output;
    }
    static Color Pixel(WindowPanel panel,Point p,string save) {
        using(var capture=new Bitmap(panel.Width,panel.Height)) {
            panel.DrawToBitmap(capture,panel.ClientRectangle);
            if(save!=null) capture.Save(save,ImageFormat.Png);
            return capture.GetPixel(p.X,p.Y);
        }
    }

    [STAThread] static int Main(string[] args)
    {
        try {
            string ships=Path.GetFullPath(args[0]),repo=Path.GetFullPath(args[1]);
            source=File.ReadAllText(Path.Combine(repo,"fields","video-editor-files.trio"));
            string scratch=Path.Combine(ships,"files-scratch");
            if(Directory.Exists(scratch)) Directory.Delete(scratch,true);
            string store=Path.Combine(scratch,"store");Directory.CreateDirectory(Path.Combine(store,"harbour"));
            File.Copy(Path.Combine(ships,"mjpeg.trioshp"),Path.Combine(store,"harbour","mjpeg.trioshp"));
            File.WriteAllLines(Path.Combine(store,"harbour","keep.ships"),File.ReadAllLines(Path.Combine(ships,"kept.txt")).Where(l=>l.StartsWith("mjpeg ")).ToArray());
            string clips=Path.Combine(repo,"tests","native","clip");
            byte[] sample=File.ReadAllBytes(Path.Combine(clips,"sample.avi")),screen=File.ReadAllBytes(Path.Combine(clips,"screen.avi"));
            File.WriteAllBytes(Path.Combine(store,"sample.avi"),sample);
            File.WriteAllBytes(Path.Combine(store,"screen.avi"),screen);
            using(TrioPaths.StandIn(store,Path.Combine(scratch,"fields"))) {
                string defs=Path.Combine(scratch,"defs.trio");
                File.WriteAllText(defs,"field: video-room\n\nthere: the harbour\nthat: an environment with 65536 bytes of working memory\nresult: [video-room]\n");
                string refusal;Check((MotherScope.Install(defs,out refusal)??"").EndsWith("generation 1"),"Mother holds [video-room]");

                var ship=NativeShip.Read(File.ReadAllBytes(Path.Combine(store,"harbour","mjpeg.trioshp")),File.ReadAllLines(Path.Combine(store,"harbour","keep.ships"))[0].Split(' ')[1]);
                var crcs=File.ReadAllLines(Path.Combine(clips,"screen.crc")).Where(l=>l.Trim()!="").Select(l=>l.Split(' ')).ToDictionary(w=>long.Parse(w[0]),w=>w[1]);
                Check(crcs.Count==153,"screen.crc lists 153 frames");
                int wrong=0;foreach(long ms in new long[]{0,100,1000,5000,7700,15200}) if(Crc32.Of(Frame(ship,screen,ms)).ToString("X8")!=crcs[ms]) wrong++;
                Check(wrong==0,"screen.crc is what the ship decodes from screen.avi (six frames sampled)");
                byte[] sample0=Frame(ship,sample,0),sample200=Frame(ship,sample,200),screen0=Frame(ship,screen,0),screen300=Frame(ship,screen,300);

                var f=Field();var s=Read(f);
                Check(f.Count==12,"the files field reads as twelve intentions");
                Check(f.All(s.Holds),"all eleven intentions held",string.Join("; ",f.Where(i=>!s.Holds(i)).Select(i=>ResultName.Of(i)+": "+s.Why(i)).ToArray()));
                var t=s.Transport;
                Check(s.Chosen==0 && s.RowText(0)=="sample.avi" && s.RowText(1)=="screen.avi","the list opens on its first clip; rows carry the file names");
                Check(t.DurationMs==1000 && t.FrameUs==200000,"the playhead reads the first clip's 1.000 s",t.Label);
                Check(s.ShownBytes.SequenceEqual(sample0),"the preview holds frame 0 of sample.avi");
                using(var form=new SpeciesForm(f,s)) {
                    form.ClientSize=new Size(800,600);form.Show();Application.DoEvents();
                    var panel=form.Controls.OfType<WindowPanel>().Single();panel.Clock.Stop();   // time is given by the test
                    var lit=Color.FromArgb(70,110,190);
                    var r=ListRect(s,panel.ClientSize);
                    Point mark0=new Point(r.Right-3,r.Y+10),mark1=new Point(r.Right-3,r.Y+30);
                    Check(Pixel(panel,mark0,Path.Combine(ships,"windows-files-0.png")).ToArgb()==lit.ToArgb() && Pixel(panel,mark1,null).ToArgb()!=lit.ToArgb(),"the first row is lit, the second is not");

                    long now=100000;
                    Check(panel.Press(Row(s,panel.ClientSize,1),now) && s.Chosen==1,"clicking the second row chooses screen.avi");
                    Check(t.Witness[t.Witness.Count-2]=="chose \"screen.avi\"" && t.Witness.Last()=="frame at 0 ms, CRC32 0x"+crcs[0],"witnessed: chosen, then its frame 0",string.Join("; ",t.Witness.ToArray()));
                    Check(!t.Playing && t.PositionMs==0 && t.DurationMs==15300 && t.FrameUs==100000,"stopped at the start; the playhead now reads 15.300 s",t.Label);
                    Check(s.ShownBytes.SequenceEqual(screen0),"the preview holds frame 0 of screen.avi, byte for byte");
                    Check(Pixel(panel,mark1,Path.Combine(ships,"windows-files-1.png")).ToArgb()==lit.ToArgb() && Pixel(panel,mark0,null).ToArgb()!=lit.ToArgb(),"the second row is lit, the first is not");

                    Check(panel.Press(Centre(s,f,"play",panel.ClientSize),now) && t.Playing,"Play plays the chosen clip");
                    s.Tick(now+350);
                    Check(t.ShownMs==300 && s.ShownBytes.SequenceEqual(screen300),"350 ms later: frame 300 of screen.avi");
                    Check(panel.Press(Row(s,panel.ClientSize,0),now+400) && s.Chosen==0 && !t.Playing && t.PositionMs==0,"clicking the first row while playing stops and stands at its start");
                    Check(t.Witness.Skip(t.Witness.Count-3).SequenceEqual(new[]{"stop at 350 ms","chose \"sample.avi\"","frame at 0 ms, CRC32 0x"+Crc32.Of(sample0).ToString("X8")}),"witnessed: stop, chosen, frame 0",string.Join("; ",t.Witness.Skip(t.Witness.Count-3).ToArray()));
                    Check(t.DurationMs==1000 && s.ShownBytes.SequenceEqual(sample0),"the playhead reads 1.000 s again and the preview holds sample.avi's frame 0");
                    s.Tick(now+5000);
                    Check(t.PositionMs==0,"stopped means stopped after a choice");
                    Check(panel.Space(now+6000) && t.Playing,"space plays the newly chosen clip");
                    s.Tick(now+6250);
                    Check(t.ShownMs==200 && s.ShownBytes.SequenceEqual(sample200),"250 ms later: frame 200 of sample.avi");
                    panel.Space(now+6300);
                    int before=t.Witness.Count;
                    Check(!panel.Press(new Point(r.X+5,r.Y+2*ListSpec.RowHeight+5),now+7000) && t.Witness.Count==before && s.Chosen==0,"a click below the last row does nothing");
                    form.Close();
                }

                // A clip the store lacks stays a row, in the refusal colour, and cannot be chosen.
                var gone=Field(x=>x.Replace("a clip \"screen.avi\"","a clip \"missing.avi\""));var gs=Read(gone);
                Check(gs.Holds(Named(gone,"chosen")) && !gs.Holds(Named(gone,"second")) && gs.Holds(Named(gone,"frame")),"with one clip missing the list, the playhead and the ship still hold; only that clip is refused",gs.Why(Named(gone,"second")));
                using(var form=new SpeciesForm(gone,gs)) {
                    form.ClientSize=new Size(800,600);form.Show();Application.DoEvents();
                    var panel=form.Controls.OfType<WindowPanel>().Single();panel.Clock.Stop();
                    Check(panel.Press(Row(gs,panel.ClientSize,1),1) && gs.Chosen==0 && gs.Transport.Witness.Last()=="refused \"missing.avi\": no such clip in the store","clicking the missing clip is refused; the first stays chosen",gs.Transport.Witness.Last());
                    Check(gs.ShownBytes.SequenceEqual(sample0),"and the preview still holds sample.avi's frame 0");
                    form.Close();
                }
                var late=Field(x=>x.Replace("a clip \"sample.avi\"","a clip \"missing.avi\""));var ls=Read(late);
                Check(late.Where(i=>ResultName.Of(i)!="first").All(ls.Holds) && ls.Chosen==1 && ls.Transport.DurationMs==15300 && ls.ShownBytes.SequenceEqual(screen0),"with the first clip missing the list opens on the first clip the store holds");
                var none=Field(x=>x.Replace("a clip \"sample.avi\"","a clip \"a.avi\"").Replace("a clip \"screen.avi\"","a clip \"b.avi\""));
                Check(Why(none,"chosen")==null && Why(none,"playhead")=="its material [chosen] is not held" && Why(none,"frame")=="its material [chosen] is not held","with no clip in the store the list holds its rows; the playhead and the ship are refused",Why(none,"playhead")+" / "+Why(none,"frame"));

                Check(Why(Field(x=>x.Replace("a list of [first], [second]","a list of [first], [third]")),"chosen")=="its material [third] is named by no intention","a list naming nothing is refused");
                var broken=Field(x=>x.Replace("a list of [first], [second]","a list of [first], [third]"));
                Check(Why(broken,"playhead")=="its material [chosen] is not held" && Why(broken,"frame")=="its material [chosen] is not held" && Why(broken,"play")=="a hand-hold for play or stop holds the field's playhead, and no playhead is held","and what stands over it falls with it",Why(broken,"frame"));
                Check(Why(Field(x=>x.Replace("a list of [first], [second]","a list of [first], [playhead]")),"chosen")=="its material [playhead] is not a clip","a list naming a playhead is refused");
                Check(Why(Field(x=>x.Replace("a list of [first], [second]","a list of [first], [first]")),"chosen")=="a list names each clip once","a list naming a clip twice is refused");
                Check(Why(Field(x=>x.Replace("a list of [first], [second]","a list of [first], [second], the pointer choosing one")),"chosen")=="a list is a list of [clip], [clip]","unread words in a list are refused");
                Check(Why(Field(x=>x.Replace("inside [files-window], from 2,4 to 98,98","inside [first], from 2,4 to 98,98")),"chosen")=="its place [first] is not a window","a list inside a clip is refused");
                var two=Field(x=>x+"\nthere: inside [files-window], from 2,50 to 98,98\nthat: a list of [second]\nresult: [again]\n");
                Check(Why(two,"chosen")=="one list per field" && Why(two,"again")=="one list per field","two lists are refused (one chosen clip)");
                Check(NativeInstance.LiveRegions==0,"no grant is still held after every run",NativeInstance.LiveRegions+" regions");
            }
            Console.WriteLine("FILES_WINDOWS: "+passed+" passed");
            return 0;
        } catch(Exception e) {Console.WriteLine(e.Message);Console.WriteLine("FILES_WINDOWS: failed after "+passed);return 1;}
    }
}
