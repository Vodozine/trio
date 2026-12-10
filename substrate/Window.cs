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
            var head = Regex.Match(it.That.Trim(), "\\Aa window titled \"(?<title>[ -!#-~]+)\", earlier discussion \"(?<message>[ -!#-~]*)\"\\z", RegexOptions.IgnoreCase);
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
        readonly Dictionary<Intention,string> controls=new Dictionary<Intention,string>();   // buttons and playheads: why each is unheld, null when held
        readonly Dictionary<Intention,ButtonSpec> buttons=new Dictionary<Intention,ButtonSpec>();
        Intention headIt; PlayheadSpec head; HarbourDeck.Slot headShip; FrameSlot headFrame;
        Intention listIt; ListSpec list; int chosen=-1;   // the list and the row its ship reads (-1 until the store is read)
        public readonly Transport Transport=new Transport();
        bool prepared;
        const string NotSailed="the ship has not sailed";
        public WindowSpecies(List<Intention> source) {
            field=source;
            deck=new HarbourDeck(field,false);
            foreach(var it in field) if(FrameSpec.Claims(it) || FrameSpec.ClaimsShown(it)) frames.Add(new FrameSlot(it));
            ReadControls();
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
        // Hand-holds and the playhead stand inside a held window (or a hand-hold on the space key);
        // a hand-hold holds the field's playhead, a playhead one clip, and a ship at [playhead]
        // takes that playhead's clip.
        void ReadControls() {
            var heads=new List<Intention>();
            var lists=new List<Intention>();
            foreach(var it in field) {
                if(SpeciesBase.Outside(it)) continue;
                string why=null;ControlPlace place=null;
                if(ButtonSpec.Claims(it)) {var b=ButtonSpec.Read(it,out why);if(b!=null) {buttons[it]=b;place=b.Place;}}
                else if(PlayheadSpec.Claims(it)) {var p=PlayheadSpec.Read(it,out why);if(p!=null) {heads.Add(it);head=p;headIt=it;place=p.Place;}}
                else if(ListSpec.Claims(it)) {var l=ListSpec.Read(it,out why);if(l!=null) {lists.Add(it);list=l;listIt=it;place=l.Place;}}
                else continue;
                if(why==null && place!=null) why=WindowRef(place.Window);
                controls[it]=why;
            }
            // One list per field; each member is one clip intention. A clip the store lacks stays a row.
            if(lists.Count>1) {foreach(var l in lists) controls[l]="one list per field";list=null;listIt=null;}
            if(listIt!=null && controls[listIt]==null)
                foreach(string member in list.Members) {
                    string why=Material(member,"a clip",n=>deck.IsClip(n));
                    if(why!=null) {controls[listIt]=why;break;}
                }
            // One ship reads every member: a list holds clips of one kind (one file ending).
            if(listIt!=null && controls[listIt]==null && System.Linq.Enumerable.Count(System.Linq.Enumerable.Distinct(System.Linq.Enumerable.Select(list.Members,n=>System.IO.Path.GetExtension(deck.FileOf(n)??"").ToLowerInvariant())))>1)
                controls[listIt]="a list holds clips of one kind";
            deck.Resolve=n=>ListHeld && n==ListName ? list.Members[Chosen] : n;
            foreach(var s in deck.Slots)
                if(s.Spec!=null && s.Spec.ReadsName!=null && IsList(s.Spec.ReadsName) && !ListHeld) deck.Refuse(s,"its material ["+s.Spec.ReadsName+"] is not held");
            if(heads.Count>1) {foreach(var h in heads) controls[h]="one playhead per field";head=null;headIt=null;}
            if(head!=null && controls[headIt]==null) {
                controls[headIt]=Material(head.Clip,"a clip",n=>deck.IsClip(n) || IsList(n));
                if(controls[headIt]==null && IsList(head.Clip) && !ListHeld) controls[headIt]="its material ["+head.Clip+"] is not held";
            }
            foreach(var kv in buttons) if(controls[kv.Key]==null) {
                controls[kv.Key]=headIt!=null && controls[headIt]==null ? null : NoPlayhead;
            }
            foreach(var s in deck.Slots) {
                if(s.Spec==null || s.Spec.Playhead==null) continue;
                string why=Material(s.Spec.Playhead,"a playhead",n=>headIt!=null && ResultName.Of(headIt)==n);
                if(why==null && controls[headIt]!=null) why="its material ["+s.Spec.Playhead+"] is not held";
                if(why==null && head.Clip!=s.Spec.ReadsName) why="its playhead runs over another clip";
                if(why!=null) deck.Refuse(s,why); else headShip=s;
            }
        }
        const string NoPlayhead="a hand-hold for play or stop holds the field's playhead, and no playhead is held";
        bool ListHeld { get { return listIt!=null && controls[listIt]==null; } }
        string ListName { get { return listIt==null ? null : ResultName.Of(listIt); } }
        bool IsList(string name) { return lists_named(name); }
        bool lists_named(string name) { foreach(var it in field) if(ResultName.Of(it)==name && ListSpec.Claims(it)) return true; return false; }
        // The list opens on its first clip the store holds (the first row when it holds none).
        public int Chosen { get {
            if(chosen<0) {chosen=0;for(int k=0;k<list.Members.Length;k++) if(deck.Loaded(list.Members[k])) {chosen=k;break;}}
            return chosen;
        } }
        public ListSpec HeldList { get { return ListHeld ? list : null; } }
        public string RowText(int k) { return deck.FileOf(list.Members[k]) ?? list.Members[k]; }
        public bool RowHeld(int k) { PrepareShips(); return deck.Loaded(list.Members[k]); }
        // A row was pressed: the playhead stops and stands at the start of that clip. A clip the
        // store does not hold is not chosen; what was chosen stays.
        public bool Choose(int k) {
            if(!ListHeld || k<0 || k>=list.Members.Length) return false;
            PrepareShips();
            string member=list.Members[k],file=RowText(k);
            if(!deck.Loaded(member)) {Transport.Witness.Add("refused \""+file+"\": no such clip in the store");return false;}
            Transport.Stop();
            chosen=k;
            Transport.PositionMs=0;Transport.ShownMs=0;
            Transport.Witness.Add("chose \""+file+"\"");
            byte[] clip=deck.ClipBytes(member);
            long d,us;
            if(!Transport.Timing(clip,out d,out us)) {d=0;us=0;}
            Transport.DurationMs=d;Transport.FrameUs=us;
            var ship=deck.Slots.Find(s=>s.Spec!=null && s.Spec.ReadsName==ListName);
            if(ship==null) return true;
            string why=deck.Choose(ship,clip);
            var frame=frames.Find(f=>f.FromShip && f.Spec.Ship==ResultName.Of(ship.It));
            if(frame!=null && frame.Window!=null) {if(why!=null) {frame.Dispose();frame.Error=why;} else frame.Show(ship.Output);}
            Transport.Witness.Add(why==null ? "frame at 0 ms, CRC32 0x"+Crc32.Of(ship.Output).ToString("X8") : "refused at 0 ms: "+why);
            return true;
        }
        string WindowRef(string name) {
            int count=0;bool window=false;
            foreach(var it in field) if(ResultName.Of(it)==name) {count++;window=WindowSpec.Read(it)!=null;}
            if(count==0) return "its place ["+name+"] is named by no intention";
            if(count>1) return "its place ["+name+"] is named twice";
            return window ? null : "its place ["+name+"] is not a window";
        }
        string Material(string name,string kind,Func<string,bool> fits) {
            int count=0;
            foreach(var it in field) if(ResultName.Of(it)==name) count++;
            if(count==0) return "its material ["+name+"] is named by no intention";
            if(count>1) return "its material ["+name+"] is named twice";
            return fits(name) ? null : "its material ["+name+"] is not "+kind;
        }
        // The playhead's clip must be in the store; its timing comes from the clip's own header.
        void SettleHead() {
            if(headIt==null || controls[headIt]!=null) return;
            byte[] clip=deck.ClipBytes(head.Clip);
            long d,us;
            if(clip==null) controls[headIt]="its material ["+head.Clip+"] is not held";
            else if(!Transport.Timing(clip,out d,out us)) controls[headIt]="its clip carries no frame timing";
            else {Transport.DurationMs=d;Transport.FrameUs=us;}
            foreach(var kv in buttons) if(controls[kv.Key]==null && controls[headIt]!=null) controls[kv.Key]=NoPlayhead;
            if(headShip!=null) headFrame=frames.Find(f=>f.FromShip && f.Spec.Ship==ResultName.Of(headShip.It));
        }
        // The playhead moved into another frame: its ship reads the clip there, the frame shows it.
        public bool ShowAt(long ms) {
            if(headShip==null || headShip.Error!=null) return false;
            string why=deck.Sail(headShip,ms);
            if(headFrame!=null) {if(why!=null) {headFrame.Dispose();headFrame.Error=why;} else headFrame.Show(headShip.Output);}
            Transport.Witness.Add(why==null ? "frame at "+ms+" ms, CRC32 0x"+Crc32.Of(headShip.Output).ToString("X8") : "refused at "+ms+" ms: "+why);
            if(why!=null) Transport.Playing=false;
            return why==null;
        }
        public byte[] ShownBytes { get { return headFrame!=null ? headFrame.Bytes : null; } }
        public void Tick(long now) {
            if(!Transport.Playing) return;
            long ms=Transport.Tick(now);
            bool shown=ms<0 || ShowAt(ms);
            if(shown && Transport.Ended) Transport.Witness.Add("end at "+Transport.PositionMs+" ms");
        }
        // What the space key holds, when a held hand-hold stands on it; null otherwise.
        public ButtonSpec SpaceKey { get { foreach(var kv in buttons) if(controls[kv.Key]==null && kv.Value.Key) return kv.Value; return null; } }
        public bool HasSpaceKey { get { return SpaceKey!=null; } }
        public IEnumerable<KeyValuePair<Intention,ButtonSpec>> HeldButtons { get { foreach(var kv in buttons) if(controls[kv.Key]==null) yield return kv; } }
        public PlayheadSpec HeldPlayhead { get { return headIt!=null && controls[headIt]==null ? head : null; } }
        public WindowSpec WindowNamed(string name) { foreach(var it in field) if(ResultName.Of(it)==name) return WindowSpec.Read(it); return null; }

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
            SettleHead();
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
            string why;if(controls.TryGetValue(it,out why)) return why;
            return deck.Owns(it) ? deck.Why(it) : null;
        }
        public string Name { get {
            if(frames.Count==0) return "windows (layout only; video not held)";
            if(listIt!=null) return "windows, a list of clips to choose from"+(headIt!=null ? ", Play and Stop over the chosen one a native ship decodes" : "");
            if(headIt!=null) return "windows, Play and Stop over a clip a native ship decodes";
            return frames.Exists(f=>f.FromShip) ? "windows and a frame decoded by a native ship (still only)" : "windows and HTTP video frame (still only)";
        } }
        public bool Claims(List<Intention> source) { return source.Exists(WindowSpec.Claims); }
        public bool Owns(Intention it) { return controls.ContainsKey(it); }
        public bool Holds(Intention it) {
            if(WindowSpec.Read(it)!=null) return true;
            PrepareShips();
            foreach(var slot in frames) if(slot.Intention==it) return slot.Error==null && slot.Image!=null;
            string why;if(controls.TryGetValue(it,out why)) return why==null;
            return deck.Owns(it) && deck.Holds(it);
        }
        public Control Build() {Prepare();return new WindowPanel(field,frames,this);}
    }

    sealed class WindowPanel : Panel
    {
        readonly List<WindowSpec> windows = new List<WindowSpec>();
        readonly List<FrameSlot> frames;
        readonly WindowSpecies species;
        public readonly Timer Clock=new Timer {Interval=40};   // the wall clock moves a playing playhead
        public WindowPanel(List<Intention> field,List<FrameSlot> delivered,WindowSpecies owner)
        {
            frames=delivered; species=owner;
            DoubleBuffered=true; ResizeRedraw=true; BackColor=Theme.Back;
            SetStyle(ControlStyles.Selectable,true); TabStop=true;
            Clock.Tick+=delegate {if(species.Transport.Playing) {species.Tick(Environment.TickCount);Invalidate();}};
            Clock.Start();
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
            PaintControls(e.Graphics);
        }
        // A held hand-hold under the pointer, or on the space key, holds play, stop, or both in turn.
        void Hold(ButtonSpec b,long now) {
            if(b.Action==ButtonSpec.Play) species.Transport.Play(now);
            else if(b.Action==ButtonSpec.Stop) species.Transport.Stop();
            else species.Transport.Toggle(now);
        }
        public bool Press(Point p,long now)
        {
            foreach(var kv in species.HeldButtons) {
                if(kv.Value.Key) continue;
                var w=species.WindowNamed(kv.Value.Place.Window);
                if(w!=null && kv.Value.Place.Bounds(w.Bounds(ClientSize)).Contains(p)) {
                    Hold(kv.Value,now);
                    Invalidate();return true;
                }
            }
            var l=species.HeldList;
            if(l!=null) {
                var w=species.WindowNamed(l.Place.Window);
                int k=w==null ? -1 : l.RowAt(l.Place.Bounds(w.Bounds(ClientSize)),p);
                if(k>=0) {species.Choose(k);Invalidate();return true;}
            }
            return false;
        }
        public bool Space(long now) {var b=species.SpaceKey;if(b==null) return false;Hold(b,now);Invalidate();return true;}
        protected override void OnMouseDown(MouseEventArgs e) {Focus();if(e.Button==MouseButtons.Left) Press(e.Location,Environment.TickCount);base.OnMouseDown(e);}
        protected override bool IsInputKey(Keys k) {return k==Keys.Space || base.IsInputKey(k);}
        protected override void OnKeyDown(KeyEventArgs e) {if(e.KeyCode==Keys.Space && Space(Environment.TickCount)) e.Handled=true;base.OnKeyDown(e);}
        void PaintControls(Graphics g)
        {
            var t=species.Transport;
            foreach(var kv in species.HeldButtons) {
                if(kv.Value.Key) continue;
                var w=species.WindowNamed(kv.Value.Place.Window);if(w==null) continue;
                var r=kv.Value.Place.Bounds(w.Bounds(ClientSize));
                if(r.Width<4 || r.Height<4) continue;
                bool on=kv.Value.Action==ButtonSpec.Stop ? !t.Playing : t.Playing;
                using(var b=new SolidBrush(on ? Color.FromArgb(70,110,190) : Color.FromArgb(34,34,56))) g.FillRectangle(b,r);
                using(var p=new Pen(Color.FromArgb(68,68,92))) g.DrawRectangle(p,r.X,r.Y,r.Width-1,r.Height-1);
                TextRenderer.DrawText(g,kv.Value.Label,Font,r,Theme.Text,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            }
            var l=species.HeldList;
            if(l!=null) {
                var w=species.WindowNamed(l.Place.Window);
                if(w!=null) {
                    var r=l.Place.Bounds(w.Bounds(ClientSize));
                    for(int k=0;k<l.Members.Length && r.Width>=16 && (k+1)*ListSpec.RowHeight<=r.Height;k++) {
                        var row=new Rectangle(r.X,r.Y+k*ListSpec.RowHeight,r.Width,ListSpec.RowHeight);
                        bool held=species.RowHeld(k);
                        if(held && k==species.Chosen) using(var b=new SolidBrush(Color.FromArgb(70,110,190))) g.FillRectangle(b,row);
                        TextRenderer.DrawText(g,species.RowText(k),Font,new Rectangle(row.X+6,row.Y+2,row.Width-8,16),held ? Theme.Text : Theme.Coral,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
                    }
                }
            }
            var h=species.HeldPlayhead;
            if(h!=null) {
                var w=species.WindowNamed(h.Place.Window);
                if(w!=null) {
                    var r=h.Place.Bounds(w.Bounds(ClientSize));
                    if(r.Width>=8 && r.Height>=8) {
                        if(r.Height>=34) TextRenderer.DrawText(g,t.Label,Font,new Rectangle(r.X,r.Y,r.Width,20),Theme.Text,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
                        int ty=Math.Min(r.Y+r.Height/2+(r.Height>=34 ? 6 : 0),r.Bottom-4);
                        using(var b=new SolidBrush(Color.FromArgb(48,48,72))) g.FillRectangle(b,r.X,ty,r.Width,4);
                        if(t.DurationMs>0) {
                            int filled=(int)(r.Width*Math.Min(t.PositionMs,t.DurationMs)/t.DurationMs);
                            using(var b=new SolidBrush(Color.FromArgb(242,180,90))) g.FillRectangle(b,r.X,ty,filled,4);
                            g.FillRectangle(Brushes.Gainsboro,Math.Min(r.X+filled,r.Right-2),ty-6,2,16);
                        }
                    }
                }
            }
        }
        protected override void Dispose(bool disposing) {if(disposing) {Clock.Dispose();foreach(var slot in frames) slot.Dispose();}base.Dispose(disposing);}
    }
}
