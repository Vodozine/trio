using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Trio;

class PictureTests
{
    static int passed, failed;
    static string output;
    static void Check(bool condition, string name)
    { Console.WriteLine((condition ? "PASS " : "FAIL ") + name); if (condition) passed++; else failed++; }
    static Intention Mark(string clause, string name, string above)
    { return new Intention { There = above == null ? "the canvas" : "the canvas, above ["+above+"]", That = clause, Result = "["+name+"]" }; }
    static PictureSpec Scene(params Intention[] marks) { return PictureSpec.Read(new List<Intention>(marks)); }
    static bool Same(Bitmap a, Bitmap b)
    {
        if (a.Size != b.Size) return false;
        for (int y = 0; y < a.Height; y++) for (int x = 0; x < a.Width; x++) if (a.GetPixel(x,y) != b.GetPixel(x,y)) return false;
        return true;
    }
    static void Glass()
    {
        var field = FieldParser.Parse("fields/glass.trio");
        var glass = PictureSpec.Read(field);
        Check(field.All(glass.Holds) && glass.Keep, "glass: every clause held, keeping available");
        using (var a = PicturePainter.Render(glass, 500))
        {
            a.Save(Path.Combine(output,"glass.png"),ImageFormat.Png);
            field.Reverse();
            using (var b = PicturePainter.Render(PictureSpec.Read(field),500)) Check(Same(a,b), "glass: declaration order does not change pixels");
        }
        const string tile = "a rounded tile of purple, from 10,10 to 90,90";
        var ink = Scene(Mark(tile+", with radius 12, at half strength, washing into teal across", "card", null));
        using (var a = PicturePainter.Render(ink,500))
        {
            Check(Math.Abs(a.GetPixel(250,250).A-128) <= 1,"half strength exports alpha 128");
            Check(a.GetPixel(51,51).A == 0 && a.GetPixel(100,100).A > 120,"spoken radius cuts corners");
            Color left=a.GetPixel(100,250), right=a.GetPixel(400,250);
            Check(left.R > right.R && left.G < right.G,"across wash moves purple into teal");
            using (var preview = new Bitmap(500,500))
            using (var g = Graphics.FromImage(preview))
            {
                PicturePainter.Draw(g,ink.Shapes,0,0,5);
                Check(Same(a,preview),"preview and exported bitmap share pixels");
            }
            string png = Path.Combine(output,"alpha.png"); a.Save(png,ImageFormat.Png);
            using (var loaded = new Bitmap(png)) Check(Same(a,loaded),"PNG preserves the rendered alpha and wash");
        }
        var down = Scene(Mark(tile+", washing into teal down", "card", null));
        using (var a = PicturePainter.Render(down,500))
            Check(a.GetPixel(250,100).R > a.GetPixel(250,400).R,"down wash follows vertical bounds");
        foreach (string suffix in new[] { ", glowing", ", with radius 41", ", with radius 2, with radius 3", ", at 101 percent strength", ", washing into neon across", ", washing into teal radially", ", with radius NaN", ", at half strength and pulsing", ", with a border" })
            Check(PictureWords.Read(Mark(tile+suffix,"bad",null)) == null,"unsupported modifier unheld: "+suffix);
        Check(PictureWords.Read(Mark(tile.Replace("purple","unobtainium"),"bad",null)) == null,"unknown ink unheld");
        Check(PictureWords.Read(Mark("a disc of gold at 50,50, spanning 10, with radius 2","bad",null)) == null,"radius does not silently mean disc/path smoothing");
        var zero=Scene(Mark(tile+", with radius 0, at 0 percent strength","zero",null));
        using(var a=PicturePainter.Render(zero,100)) Check(a.GetPixel(50,50).A==0,"zero radius/strength render safely");
        var a1=Mark(tile+", at half strength","one",null); var a2=Mark(tile,"two",null);
        var ambiguous=Scene(a1,a2);
        Check(!ambiguous.Holds(a1)&&!ambiguous.Holds(a2),"ambiguous overlapping bounds unheld");
        a2.There="the canvas, above [one]";
        Check(Scene(a1,a2).Shapes.Count==2,"explicit overlap held");
        a2.There="the canvas, below [one]";
        Check(!Scene(a1,a2).Holds(a2),"unsupported below relation cannot be silently ignored");
        a2.There="the canvas, above [one]";
        a1.There="the canvas, above [two]";
        Check(Scene(a1,a2).Shapes.Count==0,"cyclic layers unheld");
        a1.There="the canvas, above [missing]";
        Check(Scene(a1,a2).Shapes.Count==0,"missing reference and dependent unheld");
        a1.There="the canvas"; a2.Result=a1.Result;
        Check(Scene(a1,a2).Shapes.Count==0,"duplicate names unheld");
        var outside=Mark(tile,"outside",null); outside.There="outside the canvas";
        Check(!Scene(a1,outside).Holds(outside),"outside shapes never held");
        var stray=Mark(tile,"stray",null); stray.There="the upper band";
        var anchored=Mark(tile+", with radius 4","kept",null);
        var mixed=Scene(stray,anchored);
        Check(!mixed.Holds(stray)&&mixed.Unheld[stray].Contains("unsupported picture place"),"unheld place keeps its own reason");
        Check(mixed.Holds(anchored),"an unheld neighbor does not unhold a painted shape");
        var m1=Mark(tile+", at half strength","m1",null);
        var m2=Mark("a rounded tile of teal, from 20,20 to 80,80","m2",null);
        var m3=Mark("a disc of gold at 50,50, spanning 30","m3",null);
        Check(Scene(m1,m2,m3).Shapes.Count==0&&Scene(m3,m2,m1).Shapes.Count==0,"mutual overlap arbitration is declaration-order independent");
        var bad=Mark(tile+", glowing","unpaid glow",null);
        var canvas=Mark(PictureSpec.Canvas,"picture",null);
        Check(!Scene(canvas,bad).Keep,"incomplete field does not export partial picture as held");
        using(var form=new SubstrateForm(new List<Intention>{canvas,bad}))
        {
            var status=(Label)typeof(SubstrateForm).GetField("status",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            Check(!bad.Held && status.Text.Contains("unpaid glow") && status.Text.Contains("unsupported"),"host honesty strip names unsupported promise");
        }
        foreach(string name in new[]{"icon","cat"})
        {
            var legacyField=FieldParser.Parse("fields/"+name+".trio"); var legacy=PictureSpec.Read(legacyField);
            Check(legacyField.All(legacy.Holds),name+" all existing clauses held");
            using(var expected=new Bitmap("tests/pictures/"+name+".png"))
            using(var actual=PicturePainter.Render(legacy,256)) Check(Same(expected,actual),name+" pixels unchanged from original private painter");
        }
        using(var form=new SubstrateForm(FieldParser.Parse("fields/glass.trio")))
        {
            using(var png=new Bitmap(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"store/glass.png")))
            using(var expected=PicturePainter.Render(glass,256)) Check(Same(png,expected),"window keeping writes the same glass pixels to PNG");
            form.Show(); Application.DoEvents();
            using(var screenshot=new Bitmap(form.Width,form.Height))
            { form.DrawToBitmap(screenshot,new Rectangle(Point.Empty,screenshot.Size)); screenshot.Save(Path.Combine(output,"glass-window.png"),ImageFormat.Png); }
            form.Close();
        }
        string store=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"store");
        string failedPng=Path.Combine(store,"picture-keep-failure.png");
        Directory.CreateDirectory(failedPng);
        string tempField=Path.Combine(output,"picture-keep-failure.trio");
        File.WriteAllText(tempField,"field: picture-keep-failure\nthere: the canvas\nthat: "+PictureSpec.Canvas+"\nresult: the keeping\nthere: the canvas\nthat: "+tile+"\nresult: card\n");
        var failureField=FieldParser.Parse(tempField);
        try
        {
            using(var form=new SubstrateForm(failureField))
            {
                var status=(Label)typeof(SubstrateForm).GetField("status",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
                Check(!failureField[0].Held && status.Text.Contains("keeping failed") && !status.Text.Contains("face kept"),"failed PNG write is named unheld instead of claiming kept");
            }
        }
        finally { Directory.Delete(failedPng); }
    }
    static void Drawing()
    {
        var field=FieldParser.Parse("fields/drawing.trio");
        var drawing=PictureSpec.Read(field);
        Check(field.All(drawing.Holds) && drawing.Animated && !drawing.Keep,"drawing: all marks and travel held without flattening motion");
        Check(new[]{0,1,2,3,4}.All(k=>drawing.Shapes.Any(s=>s.Kind==k)),"drawing uses four existing shapes and the spoken stroke");
        var traveler=drawing.Shapes.Single(s=>s.TravelPath!=null);
        var p0=PicturePainter.Position(traveler,0);
        var p1=PicturePainter.Position(traveler,1);
        Check(p0==new PointF(50,22),"travel starts at first spoken point");
        double distance=Math.Sqrt((p1.X-p0.X)*(p1.X-p0.X)+(p1.Y-p0.Y)*(p1.Y-p0.Y));
        Check(Math.Abs(distance-18)<.001,"declared speed uses canvas distance, not segment count");
        double circuit=4*Math.Sqrt(28*28+28*28)/18;
        string frames=Path.Combine(output,"frames"); Directory.CreateDirectory(frames);
        for(int i=0;i<60;i++)
            using(var frame=PicturePainter.Render(drawing,400,i*circuit/60))
                frame.Save(Path.Combine(frames,i.ToString("00")+".png"),ImageFormat.Png);
        File.Copy("docs/pictures-preview.html",Path.Combine(output,"index.html"),true);
        var lap=PicturePainter.Position(traveler,circuit);
        Check(Math.Abs(lap.X-p0.X)<.001 && Math.Abs(lap.Y-p0.Y)<.001,"closed travel joins continuously at the seam");
        using(var a=PicturePainter.Render(drawing,500,0))
        using(var b=PicturePainter.Render(drawing,500,2))
        using(var again=PicturePainter.Render(drawing,500,2))
        {
            Check(!Same(a,b),"time changes the traveling accent");
            Check(Same(b,again),"rendering the same time repeats identical pixels");
            a.Save(Path.Combine(output,"drawing-0.png"),ImageFormat.Png);
            b.Save(Path.Combine(output,"drawing-2.png"),ImageFormat.Png);
            field.Reverse();
            using(var reversed=PicturePainter.Render(PictureSpec.Read(field),500,2)) Check(Same(b,reversed),"motion references independent of declaration order");
        }
        var stroke=Mark("a stroke of teal through 20,20 and 40,20 and 40,60, open, with width 2","path",null);
        var accent=Mark("a disc of gold spanning 4, traveling [path] at 10 hundredths per second","accent","path");
        var open=Scene(stroke,accent);
        var moving=open.Shapes.Single(s=>s.TravelPath!=null);
        Check(PicturePainter.Position(moving,3)==new PointF(40,30),"unequal straight segments preserve travel speed");
        Check(PicturePainter.Position(moving,6)==new PointF(40,60) && PicturePainter.Position(moving,9)==new PointF(40,30),"open travel returns along the stroke at endpoint");
        Check(PicturePainter.Position(moving,12)==new PointF(20,20),"open return reaches the first point");
        using(var a=PicturePainter.Render(Scene(stroke),100))
            Check(a.GetPixel(20,20).A>0 && a.GetPixel(30,40).A==0,"open stroke has no implicit closing edge");
        stroke.That=stroke.That.Replace(", open,",", closed,");
        using(var a=PicturePainter.Render(Scene(stroke),100))
            Check(a.GetPixel(30,40).A>0,"closed stroke includes the last-to-first edge");
        foreach(string clause in new[]{
            "a stroke of gold through 20,20, open, with width 1",
            "a stroke of gold through 20,20 and 20,20, open, with width 1",
            "a stroke of gold through 20,20 and 80,80, closed, with width 1",
            "a stroke of gold through 20,20 and 80,80, open, with width 0",
            "a stroke of gold through 20,20 and 101,80, open, with width 1",
            "a stroke of gold through 20,20 and 80,80, open, with width 1, with radius 2",
            "a stroke of gold through 20,20 and 80,80, curved, with width 1",
            "a stroke of gold through 20,20 and 80,80, open, with width 1, glowing",
            "a disc of gold spanning 4, traveling [path] at 0 hundredths per second",
            "a disc of gold spanning 4, traveling [path] at 10 hundredths per second, with easing",
            "a rounded tile of gold, from 0,0 to 9999999999999999999999999999999999999999999999999999999999,90" })
            Check(PictureWords.Read(Mark(clause,"bad",null))==null,"unsupported drawing clause unheld: "+clause);
        accent.That=accent.That.Replace("[path]","[missing]");
        Check(!Scene(stroke,accent).Holds(accent),"missing travel path unheld");
        var disc=Mark("a disc of gold at 50,50, spanning 10","path",null);
        accent.That=accent.That.Replace("[missing]","[path]");
        Check(!Scene(disc,accent).Holds(accent),"travel requires a stroke rather than another shape");
        var shifted=Mark("a stroke of gold through 1,1 and 10,10, open, with width 1","path",null);
        Check(!Scene(shifted,accent).Holds(accent),"full traveling disc must remain within canvas");
        var badPath=Mark(stroke.That,"path","missing");
        Check(!Scene(badPath,accent).Holds(accent),"travel cannot depend on an unheld stroke");
        var keep=Mark(PictureSpec.Canvas,"keeping",null);
        Check(!Scene(keep,stroke,accent).Holds(keep),"static keeping cannot falsely claim an animation");
        var live=Mark(PictureSpec.DrawingCanvas,"live",null);
        var plainA=Mark("a disc of gold at 50,50, spanning 10","a",null);
        var plainB=Mark("a disc of teal at 50,50, spanning 5","b",null);
        Check(!Scene(live,plainA,plainB).Holds(plainA),"live canvas cannot inherit legacy implicit paint order");
        var keep2=Mark(PictureSpec.Canvas,"keeping",null);
        var live2=Mark(PictureSpec.DrawingCanvas,"live",null);
        var rail=Mark("a stroke of teal through 20,20 and 80,20, open, with width 2","rail",null);
        var rider=Mark("a disc of gold spanning 4, traveling [rail] at 10 hundredths per second","rider","rail");
        var both=Scene(keep2,live2,rail,rider);
        Check(!both.Holds(keep2)&&!both.Holds(live2)&&both.Holds(rail)&&both.Holds(rider),"complete motion holds its marks while keeping and drawing are refused");
        Check(both.Unheld[live2].Contains("drawing withheld")&&!both.Unheld[live2].Contains("incomplete"),"withheld drawing is not blamed as incomplete");
        var deadRail=Mark("a stroke of teal through 20,20 and 80,20, open, with width 2","rail","missing");
        var freeRider=Mark("a disc of gold spanning 4, traveling [rail] at 10 hundredths per second","rider",null);
        var bystander=Mark("a disc of coral at 50,20, spanning 12","bystander",null);
        var wreck=Scene(deadRail,freeRider,bystander);
        Check(!wreck.Holds(deadRail)&&!wreck.Holds(freeRider)&&wreck.Holds(bystander),"dependents of an unheld rail fall without unholding bystanders");
        using(var form=new SubstrateForm(FieldParser.Parse("fields/drawing.trio")))
        {
            var timer=(Timer)typeof(SubstrateForm).GetField("pictureTimer",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            Check(timer!=null && timer.Enabled,"drawing host starts its animation clock");
            form.Show(); Application.DoEvents();
            using(var screenshot=new Bitmap(form.Width,form.Height))
            {
                form.DrawToBitmap(screenshot,new Rectangle(Point.Empty,screenshot.Size));
                Check(screenshot.GetPixel(form.Width/2,form.Height/2).ToArgb()!=Theme.Back.ToArgb(),"visible drawing window contains the rendered field");
                screenshot.Save(Path.Combine(output,"drawing-window.png"),ImageFormat.Png);
            }
            form.Dispose();
            Check(!timer.Enabled,"disposing drawing window stops its timer");
        }
    }
    static int Quad(double d,double extent,double percent)
    { return (int)Math.Round(255.0*(percent/100.0)*Math.Pow(Math.Max(0,1-Math.Max(0,d)/extent),2)); }
    static void Glow()
    {
        // Astra audit finding 1: canvas speakers must be placed on the canvas.
        var badKeep=new Intention{There="the speakers",That=PictureSpec.Canvas,Result="keeping"};
        var baseTile=Mark("a rounded tile of purple, from 10,10 to 90,90","base",null);
        var placed=Scene(badKeep,baseTile);
        Check(!placed.Holds(badKeep)&&!placed.Keep&&placed.Unheld[badKeep].Contains("unsupported picture place"),"keeping canvas spoken away from the canvas is unheld");
        var badLive=new Intention{There="the speakers",That=PictureSpec.DrawingCanvas,Result="live"};
        Check(!Scene(badLive,baseTile).Holds(badLive),"drawing canvas spoken away from the canvas is unheld");

        // Halo recognition essentials; the independent contract suite carries the full set.
        const string core="a disc of white at 50,50, spanning 20";
        const string halo=", with a halo of teal extending 10 hundredths at 80 percent strength";
        var fixture=Scene(Mark(core+halo,"fixture",null));
        Check(fixture.Shapes.Count==1,"halo modifier held on a static disc");
        Check(PictureWords.Read(Mark(core+halo+halo,"bad",null))==null,"duplicate halo unheld");
        Check(PictureWords.Read(Mark("a stroke of teal through 20,20 and 80,20, open, with width 2"+halo,"bad",null))==null,"halo on a stroke unheld");
        Check(PictureWords.Read(Mark("a disc of gold spanning 8, traveling [orbit] at 10 hundredths per second"+halo,"bad",null))==null,"halo on a traveling disc unheld");
        Check(PictureWords.Read(Mark("a disc of white at 10,50, spanning 10, with a halo of teal extending 6 hundredths at 40 percent strength","bad",null))==null,"halo effect bounds must fit the canvas");

        // The quadratic law at pixel centers, and the named ink at low alpha.
        using(var bmp=PicturePainter.Render(fixture,500))
        {
            bool law=true;
            foreach(int x in new[]{310,320,330,340})
            {
                double d=(x+0.5)/5.0-50-10;
                if(Math.Abs(bmp.GetPixel(x,250).A-Quad(d,10,80))>3) law=false;
            }
            Check(law&&bmp.GetPixel(351,250).A==0,"halo follows the quadratic falloff and ends at its extent");
            var c=bmp.GetPixel(330,250);
            Check(Math.Abs(c.R-79)<=3&&Math.Abs(c.G-209)<=3&&Math.Abs(c.B-197)<=3,"low-alpha halo keeps the named ink");
            Check(bmp.GetPixel(250,250).A==255,"opaque core covers its own underlay");
        }
        // Rounded corners glow by arc distance, not bounding-box distance.
        var rounded=Scene(Mark("a rounded tile of white, from 40,40 to 60,60, with radius 6, with a halo of purple extending 8 hundredths at 100 percent strength","round",null));
        using(var bmp=PicturePainter.Render(rounded,500))
        {
            double px=(204+0.5)/5.0, py=(204+0.5)/5.0;
            double d=Math.Sqrt((46-px)*(46-px)+(46-py)*(46-py))-6;
            int a=bmp.GetPixel(204,204).A;
            Check(d>0.5&&Math.Abs(a-Quad(d,8,100))<=3&&a<250,"rounded corner halo uses arc distance, not the bounding box");
        }

        // The Graphics caller contract holds for the halo like the core:
        // clip is honored, an explicit owned bitmap needs no reflection,
        // and a caller's translation moves the halo with everything else.
        using(var full=PicturePainter.Render(fixture,500))
        {
            using(var clipped=new Bitmap(500,500))
            using(var g=Graphics.FromImage(clipped))
            {
                g.Clear(Color.Transparent);
                g.SetClip(new Rectangle(0,0,250,500));
                PicturePainter.Draw(g,fixture.Shapes,0,0,5);
                Check(clipped.GetPixel(310,250).A==0&&full.GetPixel(310,250).A>0,"halo honors the caller's clip");
                bool leftSame=true;
                foreach(int x in new[]{170,200,230,249})
                    if(clipped.GetPixel(x,250)!=full.GetPixel(x,250)) leftSame=false;
                Check(leftSame,"clipped halo pixels match the unclipped picture inside the clip");
            }
            using(var owned=new Bitmap(500,500))
            {
                PicturePainter.Draw(owned,fixture.Shapes,0,0,5);
                Check(Same(owned,full),"explicit bitmap Draw matches Render without reflection");
            }
            using(var moved=new Bitmap(560,560))
            using(var g=Graphics.FromImage(moved))
            {
                g.Clear(Color.Transparent);
                g.TranslateTransform(30,20);
                PicturePainter.Draw(g,fixture.Shapes,0,0,5);
                bool shifted=true;
                for(int y=240;y<=260;y+=5) for(int x=260;x<=345;x+=5)
                    if(moved.GetPixel(x+30,y+20)!=full.GetPixel(x,y)) shifted=false;
                Check(shifted,"halo follows an integer Graphics translation");
            }
        }

        // Honesty reasons: the first specific failure survives later checks,
        // and extended shapes need a real result name.
        var rover=Mark("a disc of gold spanning 4, traveling [missing] at 10 hundredths per second","rover",null);
        rover.There="the upper band";
        Check(Scene(rover).Unheld[rover].Contains("travel needs one named held stroke"),"first specific reason survives later checks");
        var anon=new Intention{There="the canvas",That="a disc of gold at 20,20, spanning 6, at half strength",Result=""};
        var anonSpec=Scene(anon);
        Check(!anonSpec.Holds(anon)&&anonSpec.Unheld[anon].Contains("picture needs a name"),"extended shape without a result name is withheld");
        var nested=Mark("a disc of gold at 20,20, spanning 6, at half strength","[mark]",null);
        var plain=Mark("a disc of teal at 70,70, spanning 6","mark",null);
        var pair=Scene(nested,plain);
        Check(pair.Holds(nested)&&pair.Holds(plain),"nested brackets stay distinct from the plain name");

        // Effect bounds order shapes even at zero strength; zero strength changes no pixel.
        var zA=Mark("a disc of white at 40,50, spanning 10, with a halo of teal extending 8 hundredths at 0 percent strength","za",null);
        var zB=Mark("a disc of coral at 52,50, spanning 10","zb",null);
        Check(Scene(zA,zB).Shapes.Count==0,"zero-strength halo bounds still demand an above relation");
        zB.There="the canvas, above [za]";
        var related=Scene(zA,zB);
        Check(related.Shapes.Count==2,"related halo overlap holds");
        using(var withZero=PicturePainter.Render(related,300))
        {
            zA.That="a disc of white at 40,50, spanning 10";
            using(var bare=PicturePainter.Render(Scene(zA,zB),300))
                Check(Same(withZero,bare),"zero-strength halo renders exactly the bare picture");
        }

        // The real field, its keeping, and Astra audit finding 2: identity binding.
        var glowField=FieldParser.Parse("fields/glow.trio");
        var glow=PictureSpec.Read(glowField);
        Check(glowField.All(glow.Holds)&&glow.Keep&&!glow.Animated,"glow: all six held, keeping available, static");
        using(var full=PicturePainter.Render(glow,500))
            full.Save(Path.Combine(output,"glow.png"),ImageFormat.Png);
        FieldParser.Parse("fields/drawing.trio"); // poison the mutable global on purpose
        string store=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"store");
        string glowPng=Path.Combine(store,"glow.png"), glowIco=Path.Combine(store,"glow.ico");
        string wrongPng=Path.Combine(store,"drawing.png");
        if(File.Exists(glowPng)) File.Delete(glowPng);
        if(File.Exists(glowIco)) File.Delete(glowIco);
        if(File.Exists(wrongPng)) File.Delete(wrongPng);
        using(var form=new SubstrateForm(glowField))
        {
            var status=(Label)typeof(SubstrateForm).GetField("status",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            Check(File.Exists(glowPng)&&!File.Exists(wrongPng),"keeping writes the held field's name, not the last parsed field");
            Check(form.Text.Contains("glow")&&status.Text.Contains("glow.png"),"picture title and status follow the held field");
            using(var kept=new Bitmap(glowPng))
            using(var expected=PicturePainter.Render(glow,256))
                Check(Same(kept,expected),"kept glow PNG matches the shared painter at 256");
            byte[] ico=File.ReadAllBytes(glowIco);
            byte[] png=File.ReadAllBytes(glowPng);
            bool payload=ico.Length==png.Length+22;
            for(int i=0;payload&&i<png.Length;i++) if(ico[22+i]!=png[i]) payload=false;
            Check(payload,"kept glow ICO carries the identical PNG payload");
            form.Show(); Application.DoEvents();
            using(var shot=new Bitmap(form.Width,form.Height))
            {
                form.DrawToBitmap(shot,new Rectangle(Point.Empty,shot.Size));
                shot.Save(Path.Combine(output,"glow-window.png"),ImageFormat.Png);
            }
            Check(!glow.Animated&&typeof(SubstrateForm).GetField("pictureTimer",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form)==null,"static glow starts no timer");
            form.Close();
        }
    }
    [STAThread]
    static void Main(string[] args)
    {
        output=args.Length>0?args[0]:"artifacts/pictures/checks"; Directory.CreateDirectory(output);
        Glass();
        Drawing();
        Glow();
        Console.WriteLine(passed+" passed, "+failed+" failed");
        Environment.ExitCode=failed==0?0:1;
    }
}
