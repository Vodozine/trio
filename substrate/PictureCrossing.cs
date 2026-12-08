// PictureCrossing — fetch one picture across the network border and decide if its bytes are held.
// Zero WinForms, zero HTML parsing. Calls NetworkBorder only.
// Strict C# 5 for .NET Framework 4 csc.exe.

using System;

namespace Trio
{
    public sealed class PictureFetch
    {
        public string Url;
        public byte[] Bytes;
        public string MediaType;
        public BorderFault Fault;
        public bool Held;
    }

    public static class PictureCrossing
    {
        const int DefaultMaxBytes = 4 * 1024 * 1024;
        const string PictureAccept = "image/png,image/jpeg,image/gif,image/bmp,*/*;q=0.1";

        public static PictureFetch Fetch(string pageUrl, string src, BorderOptions options)
        {
            PictureFetch result = new PictureFetch();
            result.Url = "";
            result.Bytes = new byte[0];
            result.MediaType = "";
            result.Fault = null;
            result.Held = false;

            if (src == null || src.Trim().Length == 0)
            {
                result.Fault = new BorderFault("invalid-address", "The picture address is empty.", "Empty img src.");
                return result;
            }

            string trimmed = src.Trim();
            if (StartsWithData(trimmed))
            {
                result.Fault = new BorderFault(
                    "unsupported-scheme",
                    "Scheme 'data:' is not supported.",
                    "data: picture sources do not cross the network border.");
                return result;
            }

            string resolved;
            BorderFault linkFault;
            if (!NetworkBorder.TryResolveLink(pageUrl, trimmed, out resolved, out linkFault))
            {
                result.Fault = linkFault != null
                    ? linkFault
                    : new BorderFault("invalid-address", "The picture address could not be resolved.", trimmed);
                return result;
            }

            result.Url = resolved ?? "";

            BorderOptions fetchOptions = SnapshotForPicture(options);
            BorderCrossing crossing;
            try
            {
                crossing = NetworkBorder.Cross(resolved, fetchOptions);
            }
            catch (Exception ex)
            {
                result.Fault = new BorderFault("io-error", "The picture could not be fetched.", ex.GetType().Name + ": " + ex.Message);
                return result;
            }

            if (crossing == null)
            {
                result.Fault = new BorderFault("io-error", "The picture could not be fetched.", "NetworkBorder.Cross returned null.");
                return result;
            }

            if (crossing.Kind == BorderKind.Closed)
            {
                result.Fault = crossing.Fault != null
                    ? crossing.Fault
                    : new BorderFault("io-error", "The border stayed closed.", "");
                result.MediaType = crossing.MediaType ?? "";
                return result;
            }

            if (crossing.StatusCode >= 400)
            {
                string status = crossing.StatusCode.ToString();
                result.Fault = new BorderFault(
                    "http-error",
                    "The picture request failed with HTTP " + status + ".",
                    crossing.StatusText ?? "");
                result.MediaType = crossing.MediaType ?? "";
                return result;
            }

            string media = crossing.MediaType ?? "";
            byte[] raw = crossing.Bytes != null ? crossing.Bytes : new byte[0];
            result.MediaType = media;
            result.Bytes = raw;

            if (IsHeldMediaType(media))
            {
                result.Held = true;
                return result;
            }

            if (IsUnheldImageType(media))
            {
                result.Held = false;
                result.Bytes = new byte[0];
                result.Fault = new BorderFault(
                    "unheld-type",
                    "Picture type '" + media + "' is not held.",
                    "Only png, jpeg, gif, and bmp are held.");
                return result;
            }

            if (media.Length == 0 || media == "application/octet-stream")
            {
                string sniffed = SniffImageType(raw);
                if (sniffed != null)
                {
                    result.Held = true;
                    result.MediaType = sniffed;
                    return result;
                }
            }

            result.Held = false;
            result.Bytes = new byte[0];
            string shown = media.Length == 0 ? "empty" : media;
            result.Fault = new BorderFault(
                "unheld-type",
                "Picture type '" + shown + "' is not held.",
                "Only png, jpeg, gif, and bmp are held.");
            return result;
        }

        static bool StartsWithData(string src)
        {
            if (src.Length < 5) return false;
            return src.Substring(0, 5).Equals("data:", StringComparison.OrdinalIgnoreCase);
        }

        static BorderOptions SnapshotForPicture(BorderOptions options)
        {
            BorderOptions copy = new BorderOptions();
            copy.MaxBytes = DefaultMaxBytes;
            if (options != null)
            {
                copy.TimeoutMs = options.TimeoutMs;
                if (options.MaxBytes > 0)
                {
                    copy.MaxBytes = options.MaxBytes;
                }
                copy.MaxRedirects = options.MaxRedirects;
                copy.UserAgent = options.UserAgent;
                copy.KeepBytes = options.KeepBytes;
                copy.Accept = options.Accept;
            }
            copy.KeepBytes = true;
            copy.Accept = PictureAccept;
            return copy;
        }

        static bool IsHeldMediaType(string media)
        {
            return media == "image/png"
                || media == "image/jpeg"
                || media == "image/gif"
                || media == "image/bmp";
        }

        static bool IsUnheldImageType(string media)
        {
            return media == "image/svg+xml" || media == "image/webp";
        }

        static string SniffImageType(byte[] bytes)
        {
            if (bytes == null) return null;
            if (IsPng(bytes)) return "image/png";
            if (IsJpeg(bytes)) return "image/jpeg";
            if (IsGif(bytes)) return "image/gif";
            if (IsBmp(bytes)) return "image/bmp";
            return null;
        }

        static bool IsPng(byte[] bytes)
        {
            return bytes.Length >= 8
                && bytes[0] == 0x89
                && bytes[1] == 0x50
                && bytes[2] == 0x4E
                && bytes[3] == 0x47
                && bytes[4] == 0x0D
                && bytes[5] == 0x0A
                && bytes[6] == 0x1A
                && bytes[7] == 0x0A;
        }

        static bool IsJpeg(byte[] bytes)
        {
            return bytes.Length >= 3
                && bytes[0] == 0xFF
                && bytes[1] == 0xD8
                && bytes[2] == 0xFF;
        }

        static bool IsGif(byte[] bytes)
        {
            return bytes.Length >= 6
                && bytes[0] == (byte)'G'
                && bytes[1] == (byte)'I'
                && bytes[2] == (byte)'F'
                && bytes[3] == (byte)'8'
                && (bytes[4] == (byte)'7' || bytes[4] == (byte)'9')
                && bytes[5] == (byte)'a';
        }

        static bool IsBmp(byte[] bytes)
        {
            return bytes.Length >= 2
                && bytes[0] == (byte)'B'
                && bytes[1] == (byte)'M';
        }
    }
}
