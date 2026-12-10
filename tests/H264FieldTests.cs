using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Trio;

// Windows: fields/video-editor-h264.trio in a scratch store. The files field with H.264
// clips: a list of sample.mp4 and screen.mp4, its rows hand-holds, a playhead over
// the chosen clip, and that clip through [harbour.h264] in the 256 KB [h264-room]. Time is given
// explicitly. tests/native/clip/screen-mp4.crc (checked against ffmpeg by H264Tests) is
// what the preview must hold, and what the metal proof compares against.
class H264FieldTests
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
    static string Crc(byte[] b) {return Crc32.Of(b).ToString("X8");}

    [STAThread] static int Main(string[] args)
    {
        try {
            string ships=Path.GetFullPath(args[0]),repo=Path.GetFullPath(args[1]);
            source=File.ReadAllText(Path.Combine(repo,"fields","video-editor-h264.trio"));
            string scratch=Path.Combine(ships,"h264-field-scratch");
            if(Directory.Exists(scratch)) Directory.Delete(scratch,true);
            string store=Path.Combine(scratch,"store");Directory.CreateDirectory(Path.Combine(store,"harbour"));
            File.Copy(Path.Combine(ships,"h264.trioshp"),Path.Combine(store,"harbour","h264.trioshp"));
            File.Copy(Path.Combine(ships,"mjpeg.trioshp"),Path.Combine(store,"harbour","mjpeg.trioshp"));
            File.WriteAllLines(Path.Combine(store,"harbour","keep.ships"),File.ReadAllLines(Path.Combine(ships,"kept.txt")).Where(l=>l.StartsWith("h264 ")||l.StartsWith("mjpeg ")).ToArray());
            string clips=Path.Combine(repo,"tests","native","clip");
            foreach(var n in new[]{"sample.mp4","screen.mp4","sample.avi"}) File.Copy(Path.Combine(clips,n),Path.Combine(store,n));
            var crcs=File.ReadAllLines(Path.Combine(clips,"screen-mp4.crc")).Where(l=>l.Trim()!="").Select(l=>l.Split(' ')).ToDictionary(w=>long.Parse(w[0]),w=>w[1]);
            Check(crcs.Count==153,"screen-mp4.crc lists 153 frames");
            using(TrioPaths.StandIn(store,Path.Combine(scratch,"fields"))) {
                string defs=Path.Combine(scratch,"defs.trio");
                File.WriteAllText(defs,File.ReadAllText(Path.Combine(repo,"fields","h264-room.trio"))+"\n"+File.ReadAllText(Path.Combine(repo,"fields","video-room.trio")).Replace("field: video-room\n",""));
                string refusal;string installed=MotherScope.Install(defs,out refusal);
                Check((installed??"").EndsWith("generation 1"),"Mother holds [h264-room] (256 KB) and [video-room] (64 KB)",installed??refusal);

                var f=Field();var s=Read(f);
                Check(f.Count==12,"the H.264 editor field reads as twelve intentions");
                Check(f.All(s.Holds),"all eleven intentions held",string.Join("; ",f.Where(i=>!s.Holds(i)).Select(i=>ResultName.Of(i)+": "+s.Why(i)).ToArray()));
                var t=s.Transport;
                Check(s.Chosen==0 && s.RowText(0)=="sample.mp4" && s.RowText(1)=="screen.mp4","the list opens on sample.mp4; rows carry the file names");
                Check(t.DurationMs==1000 && t.FrameUs==200000,"the playhead reads sample.mp4's 1.000 s from the MP4 index",t.Label);
                using(var img=FrameBitmap.Decode(s.ShownBytes)) Check(img.Width==320 && img.Height==240,"the preview holds a 320x240 frame the H.264 ship decoded");
                string sample0=Crc(s.ShownBytes);
                using(var form=new SpeciesForm(f,s)) {
                    form.ClientSize=new Size(800,600);form.Show();Application.DoEvents();
                    var panel=form.Controls.OfType<WindowPanel>().Single();panel.Clock.Stop();
                    long now=100000;
                    Check(panel.Press(Row(s,panel.ClientSize,1),now) && s.Chosen==1,"clicking the second row chooses screen.mp4");
                    Check(t.Witness[t.Witness.Count-2]=="chose \"screen.mp4\"" && t.Witness.Last()=="frame at 0 ms, CRC32 0x"+crcs[0],"witnessed: chosen, then its frame 0 (the CRC H264Tests checked against ffmpeg)",string.Join("; ",t.Witness.ToArray()));
                    Check(!t.Playing && t.PositionMs==0 && t.DurationMs==15300 && t.FrameUs==100000,"stopped at the start; the playhead reads 15.300 s",t.Label);
                    using(var capture=new Bitmap(panel.Width,panel.Height)) {panel.DrawToBitmap(capture,panel.ClientRectangle);capture.Save(Path.Combine(ships,"windows-h264.png"),ImageFormat.Png);}
                    Check(panel.Press(Centre(s,f,"play",panel.ClientSize),now) && t.Playing,"Play plays screen.mp4");
                    int shown=0;
                    for(long ms=0;ms<=15300;ms+=100) {s.Tick(now+ms+50);if(Crc(s.ShownBytes)==crcs[Math.Min(ms,15200)]) shown++;}
                    Check(shown==154 && !t.Playing,"stepping 100 ms at a time every frame is shown, the right one, and playing ends at the last",shown+" of 154 steps");
                    Check(panel.Press(Row(s,panel.ClientSize,0),now+20000) && s.Chosen==0 && Crc(s.ShownBytes)==sample0,"choosing sample.mp4 again shows its frame 0");
                    Check(panel.Space(now+21000) && t.Playing,"space plays");
                    s.Tick(now+21450);
                    Check(t.ShownMs==400 && t.Witness.Last().StartsWith("frame at 400 ms"),"450 ms later: frame 400 of sample.mp4",t.Witness.Last());
                    form.Close();
                }

                // One ship reads every member: clips of one kind.
                var mixed=Field(x=>x.Replace("a clip \"sample.mp4\"","a clip \"sample.avi\""));
                Check(Why(mixed,"chosen")=="a list holds clips of one kind","a list of an AVI and an MP4 is refused (one ship reads every member)",Why(mixed,"chosen"));
                // The ship names its room: the H.264 ship in the 64 KB MJPEG room is refused.
                var small=Field(x=>x.Replace("inside [mother.h264-room]","inside [mother.video-room]"));var ss=Read(small);
                string w=ss.Holds(Named(small,"frame")) ? (ss.Transport.Witness.LastOrDefault()??"") : ss.Why(Named(small,"frame"));
                Check(w.Contains("insufficient scratch grant"),"the H.264 ship in the 64 KB room is refused: insufficient scratch grant",w);
                Check(NativeInstance.LiveRegions==0,"no grant is still held after every run",NativeInstance.LiveRegions+" regions");
            }
            Console.WriteLine("H264_FIELD_WINDOWS: "+passed+" passed");
            return 0;
        } catch(Exception e) {Console.WriteLine(e.Message);Console.WriteLine("H264_FIELD_WINDOWS: failed after "+passed);return 1;}
    }
}
