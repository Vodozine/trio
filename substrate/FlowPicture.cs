using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Trio
{
    // Decode, measure, and paint one held picture. No network, no HTML.
    // The MemoryStream must outlive Image.FromStream; dispose the image first.
    public sealed class FlowPicture
    {
        const int MinSide = 16;
        const int MinHeight = 48;
        const int MaxHeight = 480;
        const int UnheldChipHeight = 30;
        const int UnheldChipMaxWidth = 320;

        FlowPicture()
        {
        }

        public static bool TryDecode(byte[] bytes, out int pixelWidth, out int pixelHeight, out string fault)
        {
            pixelWidth = 0;
            pixelHeight = 0;
            fault = null;

            MemoryStream stream = null;
            Image image = null;
            try
            {
                if (!TryOpen(bytes, out stream, out image, out fault))
                    return false;
                pixelWidth = image.Width;
                pixelHeight = image.Height;
                if (pixelWidth <= 0 || pixelHeight <= 0)
                {
                    pixelWidth = 0;
                    pixelHeight = 0;
                    fault = "empty image";
                    return false;
                }
                fault = null;
                return true;
            }
            catch (Exception ex)
            {
                pixelWidth = 0;
                pixelHeight = 0;
                fault = ShortFault(ex);
                return false;
            }
            finally
            {
                if (image != null) image.Dispose();
                if (stream != null) stream.Dispose();
            }
        }

        public static int LayoutHeight(int maxWidth, int pixelWidth, int pixelHeight, int hintWidth, int hintHeight, bool hasBytes)
        {
            return LayoutSize(maxWidth, pixelWidth, pixelHeight, hintWidth, hintHeight, hasBytes).Height;
        }

        public static Size LayoutSize(int maxWidth, int pixelWidth, int pixelHeight, int hintWidth, int hintHeight, bool hasBytes)
        {
            if (!hasBytes)
            {
                return new Size(UnheldChipWidth(maxWidth), UnheldChipHeight);
            }

            int srcW = pixelWidth;
            int srcH = pixelHeight;
            if (srcW <= 0 || srcH <= 0)
            {
                return new Size(UnheldChipWidth(maxWidth), UnheldChipHeight);
            }

            int fit = maxWidth;
            if (fit < MinSide) fit = MinSide;

            double scale = 1.0;
            if (srcW > fit) scale = Math.Min(scale, (double)fit / srcW);
            if (srcH > MaxHeight) scale = Math.Min(scale, (double)MaxHeight / srcH);

            int drawW = Math.Max(1, (int)Math.Round(srcW * scale));
            int drawH = Math.Max(1, (int)Math.Round(srcH * scale));
            if (drawW > fit) drawW = fit;
            if (drawH > MaxHeight) drawH = MaxHeight;

            // Only floor a downscaled height when the source itself is at least MinHeight.
            if (srcH >= MinHeight && srcW > fit && drawH < MinHeight) drawH = MinHeight;
            if (drawH > MaxHeight) drawH = MaxHeight;

            return new Size(drawW, drawH);
        }

        static int UnheldChipWidth(int maxWidth)
        {
            if (maxWidth < MinSide) return Math.Max(1, maxWidth);
            int w = maxWidth;
            if (w > UnheldChipMaxWidth) w = UnheldChipMaxWidth;
            if (w < MinSide) w = MinSide;
            return w;
        }

        public static void Paint(Graphics g, Rectangle bounds, byte[] bytes, string alt, string fault, FlowPalette palette)
        {
            if (g == null) return;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            // One decode for the whole paint. The stream stays alive until the image is disposed.
            string decodeFault = null;
            MemoryStream stream = null;
            Image image = null;
            bool opened = false;
            try
            {
                opened = TryOpen(bytes, out stream, out image, out decodeFault);
            }
            catch
            {
                opened = false;
                decodeFault = "cannot decode";
            }

            if (opened)
            {
                try
                {
                    DrawFitted(g, bounds, image);
                }
                catch
                {
                }
                finally
                {
                    if (image != null) image.Dispose();
                    if (stream != null) stream.Dispose();
                }
                return;
            }

            if (image != null) image.Dispose();
            if (stream != null) stream.Dispose();

            PaintChip(g, bounds, alt, fault, decodeFault, palette);
        }

        static void PaintChip(Graphics g, Rectangle bounds, string alt, string fault, string decodeFault, FlowPalette palette)
        {
            Color fill = Color.FromArgb(30, 27, 46);
            Color border = Color.FromArgb(75, 59, 118);
            Color dim = Color.FromArgb(134, 134, 158);
            if (palette != null)
            {
                fill = palette.NoticeBg;
                border = palette.NoticeBorder;
                dim = palette.Dim;
            }

            try
            {
                using (SolidBrush brush = new SolidBrush(fill))
                {
                    g.FillRectangle(brush, bounds);
                }
            }
            catch
            {
            }

            try
            {
                using (Pen pen = new Pen(border, 1f))
                {
                    int rw = bounds.Width - 1;
                    int rh = bounds.Height - 1;
                    if (rw < 1) rw = 1;
                    if (rh < 1) rh = 1;
                    g.DrawRectangle(pen, bounds.X, bounds.Y, rw, rh);
                }
            }
            catch
            {
            }

            string label = ChipLabel(alt, fault, decodeFault);
            if (string.IsNullOrEmpty(label)) return;

            try
            {
                using (Font font = new Font("Segoe UI", 9f))
                using (SolidBrush brush = new SolidBrush(dim))
                using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
                {
                    format.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.LineLimit;
                    format.Trimming = StringTrimming.EllipsisCharacter;
                    format.Alignment = StringAlignment.Near;
                    format.LineAlignment = StringAlignment.Center;

                    Rectangle text = bounds;
                    text.Inflate(-6, 0);
                    if (text.Width < 1) text = bounds;
                    g.DrawString(label, font, brush, text, format);
                }
            }
            catch
            {
            }
        }

        static string ChipLabel(string alt, string fault, string decodeFault)
        {
            bool hasAlt = !string.IsNullOrEmpty(alt);
            bool hasFault = !string.IsNullOrEmpty(fault);
            if (hasAlt && hasFault) return alt + " \u2014 " + fault;
            if (hasAlt) return alt;
            if (hasFault) return fault;
            if (!string.IsNullOrEmpty(decodeFault)) return decodeFault;
            return null;
        }

        // Opens one image. Caller disposes image, then stream. Never throws.
        static bool TryOpen(byte[] bytes, out MemoryStream stream, out Image image, out string fault)
        {
            stream = null;
            image = null;
            fault = null;

            if (bytes == null)
            {
                fault = "no bytes";
                return false;
            }
            if (bytes.Length == 0)
            {
                fault = "empty bytes";
                return false;
            }

            try
            {
                stream = new MemoryStream(bytes, false);
                image = Image.FromStream(stream);
                SelectFirstFrame(image);
                if (image.Width <= 0 || image.Height <= 0)
                {
                    fault = "empty image";
                    image.Dispose();
                    image = null;
                    stream.Dispose();
                    stream = null;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                fault = ShortFault(ex);
                if (image != null)
                {
                    image.Dispose();
                    image = null;
                }
                if (stream != null)
                {
                    stream.Dispose();
                    stream = null;
                }
                return false;
            }
        }

        static void SelectFirstFrame(Image image)
        {
            if (image == null) return;
            int frame = 0;
            try
            {
                frame = image.GetFrameCount(FrameDimension.Time);
            }
            catch
            {
                frame = 0;
            }
            if (frame > 1)
            {
                image.SelectActiveFrame(FrameDimension.Time, 0);
            }
        }

        static void DrawFitted(Graphics g, Rectangle bounds, Image image)
        {
            if (g == null || image == null) return;
            int srcW = image.Width;
            int srcH = image.Height;
            if (srcW <= 0 || srcH <= 0) return;

            int destW = bounds.Width;
            int destH = bounds.Height;
            if (destW < 1) destW = 1;
            if (destH < 1) destH = 1;

            double scaleW = (double)destW / srcW;
            double scaleH = (double)destH / srcH;
            double scale = scaleW < scaleH ? scaleW : scaleH;
            if (scale <= 0) scale = 1;

            int drawW = (int)Math.Round(srcW * scale);
            int drawH = (int)Math.Round(srcH * scale);
            if (drawW < 1) drawW = 1;
            if (drawH < 1) drawH = 1;
            if (drawW > destW) drawW = destW;
            if (drawH > destH) drawH = destH;

            int x = bounds.X + (destW - drawW) / 2;
            int y = bounds.Y + (destH - drawH) / 2;
            Rectangle dest = new Rectangle(x, y, drawW, drawH);

            InterpolationMode oldInterp = g.InterpolationMode;
            PixelOffsetMode oldOffset = g.PixelOffsetMode;
            try
            {
                if (scale < 1.0)
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                }
                else
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                }
                g.DrawImage(image, dest);
            }
            finally
            {
                g.InterpolationMode = oldInterp;
                g.PixelOffsetMode = oldOffset;
            }
        }

        static string ShortFault(Exception ex)
        {
            if (ex == null) return "cannot decode";
            string msg = ex.Message;
            if (string.IsNullOrEmpty(msg)) return "cannot decode";
            if (msg.Length > 80) msg = msg.Substring(0, 80);
            return msg;
        }
    }
}
