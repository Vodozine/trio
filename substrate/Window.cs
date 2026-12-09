using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Trio
{
    // Layout primitives only: no editor names, media, controls or playback claims.
    sealed class WindowSpec
    {
        public string Title, Message;
        public int X1, Y1, X2, Y2;
        public static bool Claims(Intention it)
        { return !SpeciesBase.Outside(it) && it.That.Trim().StartsWith("a window", StringComparison.OrdinalIgnoreCase); }
        public static WindowSpec Read(Intention it)
        {
            if (SpeciesBase.Outside(it)) return null;
            var head = Regex.Match(it.That.Trim(), "\\Aa window titled \"(?<title>[ -!#-~]+)\", saying \"(?<message>[ -!#-~]*)\"\\z", RegexOptions.IgnoreCase);
            var place = Regex.Match(it.There.Trim(), @"\Athe canvas, from ([0-9]+),([0-9]+) to ([0-9]+),([0-9]+)\z", RegexOptions.IgnoreCase);
            if (!head.Success || !place.Success) return null;
            var n = new int[4];
            for (int i=0;i<4;i++) if (!int.TryParse(place.Groups[i+1].Value, out n[i]) || n[i]>100) return null;
            if (n[0]>=n[2] || n[1]>=n[3]) return null;
            return new WindowSpec { Title=head.Groups["title"].Value, Message=head.Groups["message"].Value, X1=n[0], Y1=n[1], X2=n[2], Y2=n[3] };
        }
        public Rectangle Bounds(Size size)
        { return Rectangle.FromLTRB(size.Width*X1/100,size.Height*Y1/100,size.Width*X2/100,size.Height*Y2/100); }
    }

    sealed class WindowSpecies : ISpecies
    {
        readonly List<Intention> field;
        readonly List<FrameSlot> frames=new List<FrameSlot>();
        readonly HarbourDeck deck;   // ships, clips and environments named in this field
        bool prepared;
        const string NotSailed="the ship has not sailed";
        public WindowSpecies(List<Intention> source) {
            field=source;
            deck=new HarbourDeck(field,false);
            foreach(var it in field) if(FrameSpec.Claims(it) || FrameSpec.ClaimsShown(it)) frames.Add(new FrameSlot(it));
            foreach(var slot in frames) {
                if(slot.Spec==null) {slot.Error=FrameSpec.ClaimsShown(slot.Intention) ? "a shown frame stands inside [a window]" : "invalid video frame URL or window place";continue;}
                Intention target=null;int count=0;
                foreach(var it in field) if(FrameSpec.Name(it).Equals(slot.Spec.Target,StringComparison.OrdinalIgnoreCase)) {target=it;count++;}
                if(count!=1 || target==slot.Intention || (slot.Window=WindowSpec.Read(target))==null) {slot.Error="frame target must name exactly one held window";continue;}
                if(frames.Count>1) {slot.Error="prototype has receive room for one frame at a time";continue;}
                bool incompatible=CutSpecies.IsCut(field) || BrowserSpecies.IsBrowser(field);
                if(incompatible) {slot.Error="frame and browser or child composition need separate receive storage";continue;}
                slot.Error=slot.FromShip ? NotSailed : "frame has not crossed the border";
            }
        }
        // HTTP frames cross the border only when the field is opened (never in --check);
        // a frame from a ship is local computation and settles whenever it is asked about.
        public void Prepare() {
            if(prepared) return;prepared=true;
            PrepareShips();
            foreach(var slot in frames) if(slot.Error=="frame has not crossed the border") slot.Fetch();
        }
        bool shipsPrepared;
        void PrepareShips() {
            if(shipsPrepared) return;shipsPrepared=true;
            deck.Prepare();
            foreach(var slot in frames) {
                if(slot.Error==NotSailed) {
                    var ship=deck.ShipNamed(slot.Spec.Ship);
                    if(ship==null) slot.Error="["+slot.Spec.Ship+"] names no ship result in this field";
                    else if(ship.Output==null) slot.Error="its ship ["+slot.Spec.Ship+"] did not run";
                    else slot.Show(ship.Output);
                }
            }
        }
        public string Why(Intention it) {
            PrepareShips();
            foreach(var slot in frames) if(slot.Intention==it) return slot.Error;
            return deck.Owns(it) ? deck.Why(it) : null;
        }
        public string Name { get {
            if(frames.Count==0) return "windows (layout only; video not held)";
            return frames.Exists(f=>f.FromShip) ? "windows and a frame decoded by a native ship (still only)" : "windows and HTTP video frame (still only)";
        } }
        public bool Claims(List<Intention> source) { return source.Exists(WindowSpec.Claims); }
        public bool Holds(Intention it) {
            if(WindowSpec.Read(it)!=null) return true;
            PrepareShips();
            foreach(var slot in frames) if(slot.Intention==it) return slot.Error==null && slot.Image!=null;
            return deck.Owns(it) && deck.Holds(it);
        }
        public Control Build() {Prepare();return new WindowPanel(field,frames);}
    }

    sealed class WindowPanel : Panel
    {
        readonly List<WindowSpec> windows = new List<WindowSpec>();
        readonly List<FrameSlot> frames;
        public WindowPanel(List<Intention> field,List<FrameSlot> delivered)
        {
            frames=delivered;
            DoubleBuffered=true; ResizeRedraw=true; BackColor=Theme.Back;
            foreach (var it in field) { var w=WindowSpec.Read(it); if(w!=null) windows.Add(w); }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            foreach(var w in windows)
            {
                Rectangle r=w.Bounds(ClientSize);
                if(r.Width<4 || r.Height<4) continue;
                using(var b=new SolidBrush(Theme.Back)) e.Graphics.FillRectangle(b,r);
                using(var p=new Pen(Color.FromArgb(68,68,92))) e.Graphics.DrawRectangle(p,r.X,r.Y,r.Width-1,r.Height-1);
                int h=Math.Min(28,r.Height-2);
                using(var b=new SolidBrush(Theme.Pill)) e.Graphics.FillRectangle(b,r.X+1,r.Y+1,r.Width-2,h);
                if(r.Width>16 && h>=20) TextRenderer.DrawText(e.Graphics,w.Title,Font,new Rectangle(r.X+8,r.Y+6,r.Width-16,20),Theme.Text,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
                if(r.Width>16 && r.Height>=64) TextRenderer.DrawText(e.Graphics,w.Message,Font,new Rectangle(r.X+8,r.Y+40,r.Width-16,20),Theme.Dim,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
            }
            foreach(var slot in frames) {
                if(slot.Window==null) continue;
                Rectangle pane=slot.Window.Bounds(ClientSize);
                var body=new Rectangle(pane.X+2,pane.Y+30,Math.Max(0,pane.Width-4),Math.Max(0,pane.Height-32));
                if(body.Width==0 || body.Height==0) continue;
                e.Graphics.FillRectangle(Brushes.Black,body);
                if(slot.Image!=null && slot.Error==null) {
                    e.Graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                    e.Graphics.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    e.Graphics.DrawImage(slot.Image,FrameBitmap.Fit(slot.Image.Size,body));
                } else if(body.Width>16 && body.Height>=24) TextRenderer.DrawText(e.Graphics,slot.Error,Font,new Rectangle(body.X+8,body.Y+8,body.Width-16,20),Theme.Coral,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
            }
        }
        protected override void Dispose(bool disposing) {if(disposing) foreach(var slot in frames) slot.Dispose();base.Dispose(disposing);}
    }
}
