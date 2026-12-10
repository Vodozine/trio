using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Trio;

// Windows: fields/video-editor-play.trio in a scratch store. Hand-holds for play and stop, a
// playhead over the clip, a hand-hold for play and stop on the space key, and the clip through
// [harbour.mjpeg] at [playhead]. Time is given explicitly, so every step is deterministic. Also writes the
// reference frames (play-frame-<ms>.bmp) the metal proof compares against.
class PlayTests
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

    // The preview pixels against a BMP, sampled exactly as the decode test does.
    static int Differences(WindowPanel panel,List<Intention> field,byte[] bmp,string save)
    {
        using(var capture=new Bitmap(panel.Width,panel.Height)) {
            panel.DrawToBitmap(capture,panel.ClientRectangle);
            if(save!=null) capture.Save(save,ImageFormat.Png);
            Rectangle pane=WindowSpec.Read(Named(field,"preview-window")).Bounds(panel.ClientSize);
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
            return differences;
        }
    }
    static Point Centre(WindowSpecies s,List<Intention> f,string button,Size size) {
        string why;var b=ButtonSpec.Read(Named(f,button),out why);
        return Center(b.Place.Bounds(s.WindowNamed(b.Place.Window).Bounds(size)));
    }
    static Point Center(Rectangle r) {return new Point(r.X+r.Width/2,r.Y+r.Height/2);}

    [STAThread] static int Main(string[] args)
    {
        try {
            string ships=Path.GetFullPath(args[0]),repo=Path.GetFullPath(args[1]);
            source=File.ReadAllText(Path.Combine(repo,"fields","video-editor-play.trio"));
            string scratch=Path.Combine(ships,"play-scratch");
            if(Directory.Exists(scratch)) Directory.Delete(scratch,true);
            string store=Path.Combine(scratch,"store");Directory.CreateDirectory(Path.Combine(store,"harbour"));
            File.Copy(Path.Combine(ships,"mjpeg.trioshp"),Path.Combine(store,"harbour","mjpeg.trioshp"));
            File.WriteAllLines(Path.Combine(store,"harbour","keep.ships"),File.ReadAllLines(Path.Combine(ships,"kept.txt")).Where(l=>l.StartsWith("mjpeg ")).ToArray());
            byte[] clip=File.ReadAllBytes(Path.Combine(repo,"tests","native","clip","sample.avi"));
            File.WriteAllBytes(Path.Combine(store,"sample.avi"),clip);
            using(TrioPaths.StandIn(store,Path.Combine(scratch,"fields"))) {
                var f=Field();var s=Read(f);
                Check(f.Count==10,"the play field reads as ten intentions");
                Check(Why(f,"play")==null && Why(f,"stop")==null && Why(f,"playhead")==null,"buttons and playhead held before Mother holds the room");
                Check(Why(f,"frame")=="Mother holds no [video-room]" && Why(f,"shown-frame")!=null,"the ship waits for Mother's room",Why(f,"frame"));

                string defs=Path.Combine(scratch,"defs.trio");
                File.WriteAllText(defs,"field: video-room\n\nthere: the harbour\nthat: an environment with 65536 bytes of working memory\nresult: [video-room]\n");
                string refusal;Check((MotherScope.Install(defs,out refusal)??"").EndsWith("generation 1"),"Mother holds [video-room]");

                // Reference frames, straight from the ship, for every frame start.
                var ship=NativeShip.Read(File.ReadAllBytes(Path.Combine(store,"harbour","mjpeg.trioshp")),File.ReadAllLines(Path.Combine(store,"harbour","keep.ships"))[0].Split(' ')[1]);
                var frames=new Dictionary<long,byte[]>();
                foreach(long ms in new long[]{0,200,400,600,800}) {
                    var req=new byte[16+clip.Length];System.Text.Encoding.ASCII.GetBytes("TRIOREQ1").CopyTo(req,0);BitConverter.GetBytes(ms).CopyTo(req,8);clip.CopyTo(req,16);
                    frames[ms]=NativeRun.Run(ship,new NativeGrant(65536,65536,1<<20),req,1<<20,1UL<<30,FrameBitmap.MaxBytes).Output;
                    File.WriteAllBytes(Path.Combine(ships,"play-frame-"+ms+".bmp"),frames[ms]);
                }
                Check(frames.Values.Select(b=>Crc32.Of(b)).Distinct().Count()==5,"five frames, five different pictures",string.Join(" ",frames.Select(kv=>kv.Key+":"+Crc32.Of(kv.Value).ToString("X8")).ToArray()));

                f=Field();s=Read(f);
                Check(f.All(s.Holds),"all nine intentions held");
                var t=s.Transport;
                Check(t.DurationMs==1000 && t.FrameUs==200000 && t.LastMs==800,"the playhead reads 1.000 s at 200 ms a frame from the clip's header",t.Label);
                using(var form=new SpeciesForm(f,s)) {
                    form.ClientSize=new Size(800,600);form.Show();Application.DoEvents();
                    var panel=form.Controls.OfType<WindowPanel>().Single();panel.Clock.Stop();   // time is given by the test
                    Check(Differences(panel,f,frames[0],Path.Combine(ships,"windows-play-0.png"))==0,"stopped at 0 ms: the preview shows frame 0");

                    long now=100000;
                    Check(panel.Press(Centre(s,f,"play",panel.ClientSize),now) && t.Playing,"clicking Play plays",string.Join("; ",t.Witness.ToArray()));
                    s.Tick(now+150);
                    Check(t.PositionMs==150 && t.ShownMs==0,"150 ms later: still frame 0");
                    s.Tick(now+250);
                    Check(t.ShownMs==200 && s.ShownBytes.SequenceEqual(frames[200]),"250 ms later: the ship decoded frame 200, byte for byte");
                    Check(Differences(panel,f,frames[200],Path.Combine(ships,"windows-play-200.png"))==0,"and the preview shows it");
                    s.Tick(now+620);
                    Check(t.ShownMs==600 && s.ShownBytes.SequenceEqual(frames[600]),"620 ms: frame 600 (frame 400 skipped, the clock decides)");
                    s.Tick(now+5000);
                    Check(!t.Playing && t.PositionMs==800 && s.ShownBytes.SequenceEqual(frames[800]),"past the end: stops on the last frame",t.Label);
                    Check(t.Witness.Last()=="end at 800 ms",t.Witness.Last());
                    Check(Differences(panel,f,frames[800],Path.Combine(ships,"windows-play-end.png"))==0,"the preview shows the last frame");

                    now=200000;
                    Check(panel.Space(now) && t.Playing && t.PositionMs==0,"space at the end plays again from 0",t.Witness.Last());
                    s.Tick(now+450);
                    Check(panel.Space(now+450) && !t.Playing && t.Witness.Last()=="stop at 450 ms","space again stops at 450 ms",t.Witness.Last());
                    Check(t.ShownMs==400 && s.ShownBytes.SequenceEqual(frames[400]),"stopped on frame 400");
                    s.Tick(now+2000);
                    Check(t.PositionMs==450 && t.ShownMs==400,"stopped means stopped: the clock no longer moves it");

                    now=300000;
                    panel.Press(Centre(s,f,"play",panel.ClientSize),now);
                    Check(t.Witness.Last()=="play at 450 ms","Play resumes where it stopped",t.Witness.Last());
                    s.Tick(now+200);
                    Check(panel.Press(Centre(s,f,"stop",panel.ClientSize),now+200) && !t.Playing && t.Witness.Last()=="stop at 650 ms","clicking Stop stops at 650 ms",t.Witness.Last());
                    Check(t.ShownMs==600 && s.ShownBytes.SequenceEqual(frames[600]),"on frame 600");
                    Check(!panel.Press(new Point(5,5),now+300) && !t.Playing,"a click beside the buttons does nothing");

                    // The real clock: the panel's own timer plays to the end in about 150 ms.
                    panel.Clock.Start();
                    panel.Press(Centre(s,f,"play",panel.ClientSize),Environment.TickCount);
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    while(t.Playing && watch.ElapsedMilliseconds<3000) {Application.DoEvents();System.Threading.Thread.Sleep(5);}
                    Check(!t.Playing && t.Witness.Last()=="end at 800 ms" && s.ShownBytes.SequenceEqual(frames[800]),"on the wall clock it plays from 650 ms to the end and stops on frame 800",watch.ElapsedMilliseconds+" ms");
                    form.Close();
                }

                var noSpace=Field(x=>x.Replace("\n\nthere: the space key\nthat: a hand-hold for play and stop\nresult: [space]",""));var nss=Read(noSpace);
                Check(noSpace.All(nss.Holds),"without the space key's hand-hold the field still holds");
                using(var form=new SpeciesForm(noSpace,nss)) {
                    form.ClientSize=new Size(800,600);form.Show();Application.DoEvents();
                    var panel=form.Controls.OfType<WindowPanel>().Single();panel.Clock.Stop();   // time is given by the test
                    Check(!panel.Space(1) && !nss.Transport.Playing,"and space does nothing: no hand-hold stands on it");
                    form.Close();
                }

                Check(Why(Field(x=>x.Replace("a playhead over [clip]","a playhead over [tape]")),"playhead")=="its material [tape] is named by no intention","a playhead over a name nothing carries is refused");
                var stray=Field(x=>x.Replace("a playhead over [clip]","a playhead over [tape]"));
                Check(Why(stray,"play")=="a hand-hold for play or stop holds the field's playhead, and no playhead is held" && Why(stray,"space")=="a hand-hold for play or stop holds the field's playhead, and no playhead is held","and its hand-holds fall with it",Why(stray,"play"));
                Check(Why(stray,"frame")!=null && Why(stray,"shown-frame")!=null,"and the ship at it",Why(stray,"frame"));
                Check(Why(Field(x=>x.Replace("that: a hand-hold for play and stop","that: a hand-hold for rewind")),"space")=="a hand-hold is a hand-hold for play, for stop, or for play and stop","a hand-hold for something else is refused");
                Check(Why(Field(x=>x.Replace(", at [playhead]",", at [cursor]")),"frame")=="its material [cursor] is named by no intention","a ship at a playhead nothing carries is refused");
                var other=Field(x=>x.Replace("a playhead over [clip]","a playhead over [other]")+"\nthere: the store\nthat: a clip \"sample.avi\"\nresult: [other]\n");
                Check(Why(other,"frame")=="its playhead runs over another clip","a clip through a ship at a playhead over another clip is refused",Why(other,"frame"));
                var two=Field(x=>x+"\nthere: inside [timeline-window], from 30,10 to 60,50\nthat: a playhead over [clip]\nresult: [second]\n");
                Check(Why(two,"playhead")=="one playhead per field" && Why(two,"second")=="one playhead per field","two playheads are refused (one position, one shown frame)");
                Check(Why(Field(x=>x.Replace("inside [timeline-window], from 2,10 to 14,90","inside [clip], from 2,10 to 14,90")),"play")=="its place [clip] is not a window","a hand-hold inside a clip is refused");
                Check(Why(Field(x=>x.Replace("from 2,10 to 14,90","from 14,10 to 2,90")),"play")=="control corners must have positive width and height","a hand-hold with no width is refused");
                Check(Why(Field(x=>x.Replace("that: a hand-hold for play\n","that: a hand-hold for play loudly\n")),"play")=="a hand-hold is a hand-hold for play, for stop, or for play and stop","unread words after a hand-hold are refused");
                var oldButton=Field(x=>x.Replace("that: a hand-hold for play\n","that: a button \"Play\" playing [playhead]\n"));
                Check(!Read(oldButton).Holds(Named(oldButton,"play")),"the old button with a verb is no longer read");
                Check(Why(Field(x=>x.Replace("a playhead over [clip]","a playhead over [clip], the space key playing and stopping it")),"playhead")=="unread words after the playhead","unread words after a playhead are refused");
                Check(Why(Field(x=>x.Replace("a clip \"sample.avi\"","a clip \"missing.avi\"")),"playhead")=="its material [clip] is not held","a playhead over a clip the store lacks is refused");
                Check(NativeInstance.LiveRegions==0,"no grant is still held after every run",NativeInstance.LiveRegions+" regions");
            }
            Console.WriteLine("PLAY_WINDOWS: "+passed+" passed");
            return 0;
        } catch(Exception e) {Console.WriteLine(e.Message);Console.WriteLine("PLAY_WINDOWS: failed after "+passed);return 1;}
    }
}
