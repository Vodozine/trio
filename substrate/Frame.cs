using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;

namespace Trio
{
    sealed class FrameSpec
    {
        public string Url, Target, Ship;   // Ship: a frame shown from a ship's result, `[name]` inside [window]
        static readonly Regex Shown = new Regex(@"\A\[(?<ship>[a-z0-9-]+)\]\z", RegexOptions.IgnoreCase);
        public static bool ClaimsShown(Intention it)
        { return !SpeciesBase.Outside(it) && Shown.IsMatch(it.That.Trim()) && it.There.Trim().StartsWith("inside [", StringComparison.OrdinalIgnoreCase); }
        public static FrameSpec ReadShown(Intention it)
        {
            var head=Shown.Match(it.That.Trim());
            var place=Regex.Match(it.There.Trim(),@"\Ainside \[(?<target>[A-Za-z0-9_-]+)\]\z",RegexOptions.IgnoreCase);
            if(!head.Success || !place.Success) return null;
            return new FrameSpec {Target=place.Groups["target"].Value,Ship=head.Groups["ship"].Value.ToLowerInvariant()};
        }
        public static bool Claims(Intention it)
        { return !SpeciesBase.Outside(it) && it.That.Trim().StartsWith("a video frame",StringComparison.OrdinalIgnoreCase); }
        public static FrameSpec Read(Intention it)
        {
            if (!Claims(it)) return null;
            var head=Regex.Match(it.That.Trim(),@"\Aa video frame from (?<url>[!-~]+)\z",RegexOptions.IgnoreCase);
            var place=Regex.Match(it.There.Trim(),@"\Ainside \[(?<target>[A-Za-z0-9_-]+)\]\z",RegexOptions.IgnoreCase);
            if(!head.Success || !place.Success) return null;
            string text=head.Groups["url"].Value;
            Uri url;
            if(text.Length>256 || text.IndexOf('@')>=0 || text.IndexOf('#')>=0 || !Uri.TryCreate(text,UriKind.Absolute,out url) || url.Scheme!="http" || url.Port<1 || !Regex.IsMatch(url.Host,@"\A[A-Za-z0-9.-]+\z")) return null;
            return new FrameSpec {Url=text,Target=place.Groups["target"].Value};
        }
        public static string Name(Intention it)
        {
            string name=it.ShortName();
            return name.Length>1 && name[0]=='[' && name[name.Length-1]==']' ? name.Substring(1,name.Length-2) : name;
        }
    }

    sealed class FrameSlot : IDisposable
    {
        public readonly Intention Intention;
        public FrameSpec Spec;
        public WindowSpec Window;
        public string Error="frame has not crossed the border";
        public Bitmap Image;
        public byte[] Bytes;
        public FrameSlot(Intention it) {Intention=it;Spec=FrameSpec.ClaimsShown(it) ? FrameSpec.ReadShown(it) : FrameSpec.Read(it);}
        public bool FromShip {get {return Spec!=null && Spec.Ship!=null;}}
        // A frame a ship produced: the same canonical BMP check as an HTTP crossing.
        public void Show(byte[] data)
        {
            Dispose(); Bytes=null;
            try {Image=FrameBitmap.Decode(data);Bytes=data;Error=null;}
            catch(FormatException ex) {Error=ex.Message;}
        }
        public void Fetch()
        {
            Dispose(); Bytes=null;
            try {
                var request=(HttpWebRequest)WebRequest.Create(Spec.Url);
                request.Proxy=null;
                request.Method="GET";
                request.Accept="image/bmp";
                request.Headers[HttpRequestHeader.AcceptEncoding]="identity";
                request.AutomaticDecompression=DecompressionMethods.None;
                request.AllowAutoRedirect=false;
                request.Timeout=20000;request.ReadWriteTimeout=20000;
                request.MaximumResponseHeadersLength=4;
                request.KeepAlive=false;
                using(var response=(HttpWebResponse)request.GetResponse()) {
                    if(response.StatusCode!=HttpStatusCode.OK) throw new FormatException("frame ship returned non-200 HTTP status");
                    if(!string.Equals(response.ContentType,"image/bmp",StringComparison.OrdinalIgnoreCase)) throw new FormatException("frame ship did not deliver image/bmp");
                    string encoding=response.Headers[HttpResponseHeader.ContentEncoding];
                    if(!string.IsNullOrEmpty(encoding) && !encoding.Equals("identity",StringComparison.OrdinalIgnoreCase)) throw new FormatException("compressed frame HTTP is not held");
                    if(!string.IsNullOrEmpty(response.Headers[HttpResponseHeader.TransferEncoding])) throw new FormatException("chunked frame delivery is not held");
                    long count=response.ContentLength;
                    if(count<0 || count>FrameBitmap.MaxBytes) throw new FormatException("frame content length missing or exceeds receive budget");
                    byte[] data=new byte[(int)count];
                    using(var stream=response.GetResponseStream()) {
                        int at=0;
                        while(at<data.Length) {int n=stream.Read(data,at,data.Length-at);if(n==0) throw new FormatException("frame HTTP body is incomplete");at+=n;}
                        if(stream.ReadByte()!=-1) throw new FormatException("frame HTTP body has extra bytes");
                    }
                    Image=FrameBitmap.Decode(data); Bytes=data; Error=null;
                }
            } catch(WebException ex) {
                if(ex.Response!=null) ex.Response.Close();
                Error=ex.Status==WebExceptionStatus.ProtocolError ? "frame ship returned non-200 HTTP status" : "frame ship unavailable or crossing timed out";
            } catch(Exception ex) {
                if(!(ex is IOException) && !(ex is FormatException) && !(ex is ArgumentException)) throw;
                Error=ex.Message;
            }
        }
        public void Dispose() {if(Image!=null) {Image.Dispose();Image=null;}}
    }

    static class FrameBitmap
    {
        public const int MaxPixels=320*240;
        public const int MaxBytes=54+MaxPixels*3;
        public static Bitmap Decode(byte[] b)
        {
            if(b==null || b.Length<54 || b[0]!='B' || b[1]!='M') throw new FormatException("frame is not a complete BMP");
            Func<int,uint> u32=p=>BitConverter.ToUInt32(b,p);
            Func<int,ushort> u16=p=>BitConverter.ToUInt16(b,p);
            uint w=u32(18),h=u32(22);
            if(u32(2)!=b.Length || u32(10)!=54 || u32(14)!=40 || u16(26)!=1 || u16(28)!=24 || u32(30)!=0 || u32(46)!=0 || u32(50)!=0) throw new FormatException("frame requires canonical uncompressed 24-bit BMP");
            if(w==0 || h==0 || w>MaxPixels || h>MaxPixels || (ulong)w*h>MaxPixels) throw new FormatException("frame dimensions exceed pixel budget");
            int width=(int)w,height=(int)h,stride=(width*3+3)&~3;
            int pixels=stride*height;
            if(pixels+54!=b.Length || b.Length>MaxBytes || (u32(34)!=0 && u32(34)!=pixels)) throw new FormatException("frame pixels are incomplete or exceed budget");
            var bmp=new Bitmap(width,height,PixelFormat.Format24bppRgb);
            try {
                var data=bmp.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,PixelFormat.Format24bppRgb);
                try {for(int y=0;y<height;y++) System.Runtime.InteropServices.Marshal.Copy(b,54+(height-1-y)*stride,IntPtr.Add(data.Scan0,y*data.Stride),width*3);}
                finally {bmp.UnlockBits(data);}
                return bmp;
            } catch {bmp.Dispose();throw;}
        }
        public static Rectangle Fit(Size image,Rectangle body)
        {
            int w,h;
            if(image.Width*body.Height>image.Height*body.Width) {w=body.Width;h=Math.Max(1,image.Height*w/image.Width);}
            else {h=body.Height;w=Math.Max(1,image.Width*h/image.Height);}
            return new Rectangle(body.X+(body.Width-w)/2,body.Y+(body.Height-h)/2,w,h);
        }
    }
}
