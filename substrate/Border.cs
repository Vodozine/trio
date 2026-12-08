// Border — the reusable HTTP/HTTPS network border for Trio.
// Zero UI dependencies (no System.Windows.Forms, no System.Drawing) and zero HTML parsing.
// Strict C# 5 for .NET Framework 4 csc.exe.

using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Trio
{
    public enum BorderKind { Open, Closed }
    public enum PayloadKind { Html, PlainText, Binary, Empty }

    public sealed class BorderFault
    {
        public readonly string Code;     // invalid-address | unsupported-scheme | dns | offline | tls | timeout | too-many-redirects | too-large | cancelled | io-error
        public readonly string Summary;  // concise human-readable reason
        public readonly string Detail;   // technical/diagnostic detail (never null)

        public BorderFault(string code, string summary, string detail)
        {
            Code = string.IsNullOrEmpty(code) ? "io-error" : code;
            Summary = summary ?? "";
            Detail = detail ?? "";
        }
    }

    public sealed class BorderOptions
    {
        public int TimeoutMs;      // default 15000
        public int MaxBytes;       // default 2 * 1024 * 1024
        public int MaxRedirects;   // default 8
        public string UserAgent;   // default "Trio-Browser/0.1 (Windows)"
        public bool KeepBytes;     // default false; when true, raw body bytes are retained for every payload kind
        public string Accept;      // default null; when set, sent as the Accept header

        public BorderOptions()
        {
            TimeoutMs = 15000;
            MaxBytes = 2 * 1024 * 1024;
            MaxRedirects = 8;
            UserAgent = "Trio-Browser/0.1 (Windows)";
            KeepBytes = false;
            Accept = null;
        }

        internal BorderOptions Snapshot()
        {
            BorderOptions copy = new BorderOptions();
            copy.TimeoutMs = TimeoutMs > 0 ? TimeoutMs : 15000;
            copy.MaxBytes = MaxBytes > 0 ? MaxBytes : (2 * 1024 * 1024);
            copy.MaxRedirects = MaxRedirects >= 0 ? MaxRedirects : 0;
            copy.UserAgent = string.IsNullOrEmpty(UserAgent) ? "Trio-Browser/0.1 (Windows)" : UserAgent;
            copy.KeepBytes = KeepBytes;
            copy.Accept = string.IsNullOrEmpty(Accept) ? null : Accept;
            return copy;
        }
    }

    public sealed class BorderCrossing
    {
        public readonly string RequestedUrl;
        public readonly string FinalUrl;
        public readonly BorderKind Kind;
        public readonly int StatusCode;      // 0 when Closed
        public readonly string StatusText;   // "" when Closed
        public readonly string ContentType;  // raw header or ""
        public readonly string MediaType;    // lowercase mime without params
        public readonly PayloadKind Payload;
        public readonly string Text;         // decoded body for Html/PlainText; "" for Binary/Empty/Closed
        public readonly long ByteLength;
        public readonly int RedirectCount;
        public readonly long ElapsedMs;
        public readonly BorderFault Fault;   // null when Kind == Open; non-null when Kind == Closed
        public readonly byte[] Bytes;    // raw body when constructed with bytes; otherwise empty. Not used unless KeepBytes.

        public bool IsHttpError
        {
            get { return Kind == BorderKind.Open && StatusCode >= 400; }
        }

        public BorderCrossing(
            string requestedUrl, string finalUrl, BorderKind kind,
            int statusCode, string statusText, string contentType, string mediaType,
            PayloadKind payload, string text, long byteLength, int redirectCount,
            long elapsedMs, BorderFault fault, byte[] bytes = null)
        {
            RequestedUrl = requestedUrl ?? "";
            FinalUrl = finalUrl ?? "";
            Kind = kind;
            StatusCode = kind == BorderKind.Open ? statusCode : 0;
            StatusText = kind == BorderKind.Open ? (statusText ?? "") : "";
            ContentType = contentType ?? "";
            MediaType = mediaType ?? "";
            Payload = kind == BorderKind.Open ? payload : PayloadKind.Empty;
            Text = (kind == BorderKind.Open && (payload == PayloadKind.Html || payload == PayloadKind.PlainText))
                ? (text ?? "")
                : "";
            ByteLength = byteLength < 0 ? 0 : byteLength;
            RedirectCount = redirectCount < 0 ? 0 : redirectCount;
            ElapsedMs = elapsedMs < 0 ? 0 : elapsedMs;
            Fault = kind == BorderKind.Open
                ? null
                : (fault ?? new BorderFault("io-error", "The border stayed closed.", ""));
            Bytes = bytes != null ? bytes : new byte[0];
        }

        public string Summary()
        {
            if (Kind == BorderKind.Closed)
            {
                string code = Fault != null ? Fault.Code : "io-error";
                string msg = (Fault != null && !string.IsNullOrEmpty(Fault.Summary))
                    ? Fault.Summary
                    : "The border stayed closed.";
                return "Border closed (" + code + "): " + msg;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append(StatusCode);
            if (!string.IsNullOrEmpty(StatusText))
            {
                sb.Append(' ');
                sb.Append(StatusText);
            }
            if (!string.IsNullOrEmpty(MediaType))
            {
                sb.Append(" \u00B7 ");
                sb.Append(MediaType);
            }
            sb.Append(" \u00B7 ");
            sb.Append(FormatBytes(ByteLength));
            if (RedirectCount > 0)
            {
                sb.Append(" \u00B7 ");
                sb.Append(RedirectCount);
                sb.Append(RedirectCount == 1 ? " redirect" : " redirects");
            }
            sb.Append(" \u00B7 ");
            sb.Append(ElapsedMs);
            sb.Append(" ms");
            return sb.ToString();
        }

        internal static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        }
    }

    public static class NetworkBorder
    {
        static NetworkBorder()
        {
            ConfigureTls();
        }

        static void ConfigureTls()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
            }
            catch
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                }
                catch
                {
                    // Fall back to runtime default if TLS 1.2 cannot be enabled on this machine.
                }
            }
        }

        public static string NormalizeAddress(string raw)
        {
            if (raw == null) return "";
            string s = raw.Trim();
            if (s.Length == 0) return "";

            if (s.StartsWith("//", StringComparison.Ordinal))
                return "https:" + s;

            if (IsWindowsDrivePath(s))
                return s;

            string scheme;
            if (TryExtractExplicitScheme(s, out scheme))
            {
                if (!LooksLikeHostPort(s, scheme))
                {
                    string lower = scheme.ToLowerInvariant();
                    if ((lower == "http" || lower == "https") &&
                        s.Length >= scheme.Length + 3 &&
                        s.Substring(scheme.Length, 3) == "://")
                    {
                        return lower + s.Substring(scheme.Length);
                    }
                    return s;
                }
            }

            if (ContainsWhitespaceOrControl(s))
                return s;

            if (IsLocalHostPrefix(s))
                return "http://" + s;

            return "https://" + s;
        }

        public static bool TryResolveLink(string baseUrl, string href, out string resolvedUrl, out BorderFault fault)
        {
            resolvedUrl = null;
            fault = null;

            if (href == null || href.Trim().Length == 0)
            {
                fault = new BorderFault("invalid-address", "The link target is empty.", "Empty href.");
                return false;
            }

            string target = href.Trim();
            if (ContainsControlChars(target))
            {
                fault = new BorderFault("invalid-address", "The link target is not a valid address.", "Link contains control characters.");
                return false;
            }

            if (IsWindowsDrivePath(target))
            {
                fault = new BorderFault("unsupported-scheme", "Local file links are not supported.", "Scheme 'file' is not allowed across the network border.");
                return false;
            }

            string explicitScheme;
            if (TryExtractExplicitScheme(target, out explicitScheme))
            {
                string lower = explicitScheme.ToLowerInvariant();
                if (lower != "http" && lower != "https")
                {
                    fault = new BorderFault(
                        "unsupported-scheme",
                        "Scheme '" + lower + ":' is not supported.",
                        "Only http:// and https:// links can cross the network border: " + target);
                    return false;
                }

                Uri abs;
                BorderFault absFault;
                if (!TryValidateHttpUri(target, out abs, out absFault))
                {
                    fault = absFault;
                    return false;
                }
                resolvedUrl = abs.AbsoluteUri;
                return true;
            }

            Uri baseUri;
            BorderFault baseFault;
            if (!TryValidateHttpUri(NormalizeAddress(baseUrl), out baseUri, out baseFault))
            {
                fault = new BorderFault(
                    "invalid-address",
                    "Cannot resolve relative link without a valid base address.",
                    "Invalid base URL: " + (baseUrl ?? ""));
                return false;
            }

            Uri combined;
            if (!Uri.TryCreate(baseUri, target, out combined))
            {
                fault = new BorderFault(
                    "invalid-address",
                    "The link target could not be resolved.",
                    "Could not combine base '" + baseUri.AbsoluteUri + "' with '" + target + "'.");
                return false;
            }

            string combinedScheme = combined.Scheme.ToLowerInvariant();
            if (combinedScheme != "http" && combinedScheme != "https")
            {
                fault = new BorderFault(
                    "unsupported-scheme",
                    "Scheme '" + combinedScheme + ":' is not supported.",
                    "Resolved link uses unsupported scheme: " + combined.AbsoluteUri);
                return false;
            }

            if (!HasValidHost(combined))
            {
                fault = new BorderFault(
                    "invalid-address",
                    "The resolved link has no valid host.",
                    "Invalid host in resolved URI: " + combined.AbsoluteUri);
                return false;
            }

            resolvedUrl = combined.AbsoluteUri;
            return true;
        }

        public static BorderCrossing Cross(string address, BorderOptions options)
        {
            Stopwatch sw = Stopwatch.StartNew();
            BorderOptions opts = options != null ? options.Snapshot() : new BorderOptions().Snapshot();
            string requested = NormalizeAddress(address);

            Uri currentUri;
            BorderFault addrFault;
            if (!TryValidateHttpUri(requested, out currentUri, out addrFault))
            {
                return Closed(requested, "", 0, sw.ElapsedMilliseconds, addrFault);
            }

            int redirectCount = 0;

            while (true)
            {
                int remainingMs = opts.TimeoutMs - (int)sw.ElapsedMilliseconds;
                if (remainingMs <= 0)
                {
                    return Closed(
                        requested,
                        currentUri.AbsoluteUri,
                        redirectCount,
                        sw.ElapsedMilliseconds,
                        new BorderFault("timeout", "The request timed out.", "Exceeded timeout of " + opts.TimeoutMs + " ms before connecting to " + currentUri.AbsoluteUri));
                }

                HttpWebRequest req;
                try
                {
                    req = (HttpWebRequest)WebRequest.Create(currentUri);
                }
                catch (Exception ex)
                {
                    return Closed(
                        requested,
                        currentUri.AbsoluteUri,
                        redirectCount,
                        sw.ElapsedMilliseconds,
                        new BorderFault("invalid-address", "Could not create request for address.", ex.Message));
                }

                req.Method = "GET";
                req.AllowAutoRedirect = false;
                req.UserAgent = opts.UserAgent;
                req.Accept = string.IsNullOrEmpty(opts.Accept)
                    ? "text/html, application/xhtml+xml, text/plain;q=0.9, application/json;q=0.9, */*;q=0.1"
                    : opts.Accept;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.Timeout = remainingMs;
                req.ReadWriteTimeout = remainingMs;
                req.KeepAlive = false;

                int timedOutFlag = 0;
                Timer abortTimer = null;
                HttpWebResponse resp = null;

                try
                {
                    abortTimer = new Timer(delegate(object state)
                    {
                        Interlocked.Exchange(ref timedOutFlag, 1);
                        try { req.Abort(); }
                        catch { }
                    }, null, remainingMs, Timeout.Infinite);

                    try
                    {
                        resp = (HttpWebResponse)req.GetResponse();
                    }
                    catch (WebException wex)
                    {
                        if (wex.Response is HttpWebResponse)
                        {
                            resp = (HttpWebResponse)wex.Response;
                        }
                        else
                        {
                            bool isTimeout = Interlocked.CompareExchange(ref timedOutFlag, 0, 0) != 0;
                            BorderFault fault = ClassifyWebException(wex, isTimeout, opts.TimeoutMs, currentUri);
                            return Closed(requested, currentUri.AbsoluteUri, redirectCount, sw.ElapsedMilliseconds, fault);
                        }
                    }

                    int statusCode = (int)resp.StatusCode;
                    string statusText = resp.StatusDescription ?? "";

                    if (IsRedirectStatus(statusCode))
                    {
                        string location = resp.Headers["Location"];
                        if (!string.IsNullOrEmpty(location))
                        {
                            if (redirectCount >= opts.MaxRedirects)
                            {
                                return Closed(
                                    requested,
                                    currentUri.AbsoluteUri,
                                    redirectCount,
                                    sw.ElapsedMilliseconds,
                                    new BorderFault(
                                        "too-many-redirects",
                                        "Too many redirects.",
                                        "Exceeded redirect limit of " + opts.MaxRedirects + " (next location: " + location + ")."));
                            }

                            string nextUrl;
                            BorderFault linkFault;
                            if (!TryResolveLink(currentUri.AbsoluteUri, location, out nextUrl, out linkFault))
                            {
                                return Closed(requested, currentUri.AbsoluteUri, redirectCount, sw.ElapsedMilliseconds, linkFault);
                            }

                            redirectCount++;
                            currentUri = new Uri(nextUrl);
                            continue;
                        }
                    }

                    string rawContentType = resp.ContentType ?? "";
                    string mediaType;
                    string charset;
                    ParseContentType(rawContentType, out mediaType, out charset);

                    bool uncompressedKnown = string.IsNullOrEmpty(resp.ContentEncoding);
                    if (uncompressedKnown && resp.ContentLength > opts.MaxBytes)
                    {
                        return Closed(
                            requested,
                            currentUri.AbsoluteUri,
                            redirectCount,
                            sw.ElapsedMilliseconds,
                            new BorderFault(
                                "too-large",
                                "Response exceeds maximum size of " + BorderCrossing.FormatBytes(opts.MaxBytes) + ".",
                                "Content-Length " + resp.ContentLength + " exceeds MaxBytes " + opts.MaxBytes + "."));
                    }

                    PayloadKind baseKind = ClassifyMediaType(mediaType);
                    bool keepTextBytes = opts.KeepBytes || (baseKind == PayloadKind.Html || baseKind == PayloadKind.PlainText);

                    byte[] payloadBytes;
                    long totalBytes;
                    BorderFault readFault;
                    if (!ReadBodyCapped(resp, opts.MaxBytes, keepTextBytes, out payloadBytes, out totalBytes, out readFault))
                    {
                        if (Interlocked.CompareExchange(ref timedOutFlag, 0, 0) != 0)
                        {
                            readFault = new BorderFault("timeout", "The request timed out while reading the response.", "Exceeded timeout of " + opts.TimeoutMs + " ms.");
                        }
                        return Closed(requested, currentUri.AbsoluteUri, redirectCount, sw.ElapsedMilliseconds, readFault);
                    }

                    PayloadKind finalKind = totalBytes == 0 ? PayloadKind.Empty : baseKind;
                    string text = "";
                    if (finalKind == PayloadKind.Html || finalKind == PayloadKind.PlainText)
                    {
                        text = DecodeText(payloadBytes, charset);
                    }

                    byte[] heldBytes = null;
                    if (opts.KeepBytes)
                    {
                        heldBytes = payloadBytes != null ? payloadBytes : new byte[0];
                    }

                    return new BorderCrossing(
                        requested,
                        currentUri.AbsoluteUri,
                        BorderKind.Open,
                        statusCode,
                        statusText,
                        rawContentType,
                        mediaType,
                        finalKind,
                        text,
                        totalBytes,
                        redirectCount,
                        sw.ElapsedMilliseconds,
                        null,
                        heldBytes);
                }
                catch (WebException wex)
                {
                    bool isTimeout = Interlocked.CompareExchange(ref timedOutFlag, 0, 0) != 0;
                    BorderFault fault = ClassifyWebException(wex, isTimeout, opts.TimeoutMs, currentUri);
                    return Closed(requested, currentUri.AbsoluteUri, redirectCount, sw.ElapsedMilliseconds, fault);
                }
                catch (IOException ioex)
                {
                    bool isTimeout = Interlocked.CompareExchange(ref timedOutFlag, 0, 0) != 0;
                    BorderFault fault = ClassifyIoException(ioex, isTimeout, opts.TimeoutMs);
                    return Closed(requested, currentUri.AbsoluteUri, redirectCount, sw.ElapsedMilliseconds, fault);
                }
                catch (OperationCanceledException oce)
                {
                    bool isTimeout = Interlocked.CompareExchange(ref timedOutFlag, 0, 0) != 0;
                    BorderFault fault = isTimeout
                        ? new BorderFault("timeout", "The request timed out.", oce.Message)
                        : new BorderFault("cancelled", "The request was cancelled.", oce.Message);
                    return Closed(requested, currentUri.AbsoluteUri, redirectCount, sw.ElapsedMilliseconds, fault);
                }
                catch (Exception ex)
                {
                    bool isTimeout = Interlocked.CompareExchange(ref timedOutFlag, 0, 0) != 0;
                    BorderFault fault = isTimeout
                        ? new BorderFault("timeout", "The request timed out.", ex.Message)
                        : new BorderFault("io-error", "The border stayed closed.", ex.GetType().Name + ": " + ex.Message);
                    return Closed(requested, currentUri.AbsoluteUri, redirectCount, sw.ElapsedMilliseconds, fault);
                }
                finally
                {
                    if (abortTimer != null)
                    {
                        try { abortTimer.Dispose(); }
                        catch { }
                    }
                    if (resp != null)
                    {
                        try { resp.Close(); }
                        catch { }
                    }
                }
            }
        }

        public static void CrossAsync(string address, BorderOptions options, Action<BorderCrossing> onDone)
        {
            BorderOptions snapshot = options != null ? options.Snapshot() : new BorderOptions().Snapshot();
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                BorderCrossing result;
                try
                {
                    result = Cross(address, snapshot);
                }
                catch (Exception ex)
                {
                    string requested = NormalizeAddress(address);
                    result = Closed(
                        requested,
                        "",
                        0,
                        0,
                        new BorderFault("io-error", "The border stayed closed.", ex.GetType().Name + ": " + ex.Message));
                }

                if (onDone != null)
                {
                    onDone(result);
                }
            });
        }

        static BorderCrossing Closed(string requestedUrl, string finalUrl, int redirectCount, long elapsedMs, BorderFault fault)
        {
            return new BorderCrossing(
                requestedUrl,
                finalUrl,
                BorderKind.Closed,
                0,
                "",
                "",
                "",
                PayloadKind.Empty,
                "",
                0,
                redirectCount,
                elapsedMs,
                fault);
        }

        static bool ReadBodyCapped(
            HttpWebResponse resp,
            int maxBytes,
            bool keepBytes,
            out byte[] bytes,
            out long totalBytes,
            out BorderFault fault)
        {
            bytes = null;
            totalBytes = 0;
            fault = null;

            Stream stream = resp.GetResponseStream();
            if (stream == null)
            {
                bytes = new byte[0];
                totalBytes = 0;
                return true;
            }

            using (stream)
            {
                MemoryStream ms = keepBytes ? new MemoryStream() : null;
                try
                {
                    byte[] buffer = new byte[8192];
                    while (true)
                    {
                        int read = stream.Read(buffer, 0, buffer.Length);
                        if (read <= 0) break;

                        if (totalBytes + read > maxBytes)
                        {
                            fault = new BorderFault(
                                "too-large",
                                "Response exceeds maximum size of " + BorderCrossing.FormatBytes(maxBytes) + ".",
                                "Response stream exceeded MaxBytes (" + maxBytes + " bytes).");
                            return false;
                        }

                        if (ms != null)
                        {
                            ms.Write(buffer, 0, read);
                        }
                        totalBytes += read;
                    }

                    bytes = ms != null ? ms.ToArray() : new byte[0];
                    return true;
                }
                finally
                {
                    if (ms != null) ms.Dispose();
                }
            }
        }

        static bool IsRedirectStatus(int statusCode)
        {
            return statusCode == 301 || statusCode == 302 || statusCode == 303 || statusCode == 307 || statusCode == 308;
        }

        static void ParseContentType(string raw, out string mediaType, out string charset)
        {
            mediaType = "";
            charset = null;
            if (string.IsNullOrEmpty(raw)) return;

            string[] parts = raw.Split(';');
            if (parts.Length > 0)
            {
                mediaType = parts[0].Trim().ToLowerInvariant();
            }

            for (int i = 1; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string key = part.Substring(0, eq).Trim();
                if (key.Equals("charset", StringComparison.OrdinalIgnoreCase))
                {
                    string val = part.Substring(eq + 1).Trim();
                    if (val.Length >= 2 &&
                        ((val[0] == '"' && val[val.Length - 1] == '"') ||
                         (val[0] == '\'' && val[val.Length - 1] == '\'')))
                    {
                        val = val.Substring(1, val.Length - 2).Trim();
                    }
                    if (val.Length > 0)
                    {
                        charset = val;
                    }
                    break;
                }
            }
        }

        static PayloadKind ClassifyMediaType(string mediaType)
        {
            if (string.IsNullOrEmpty(mediaType)) return PayloadKind.Binary;
            if (mediaType == "text/html" || mediaType == "application/xhtml+xml")
                return PayloadKind.Html;
            if (mediaType.StartsWith("text/", StringComparison.Ordinal))
                return PayloadKind.PlainText;
            if (mediaType == "application/json" || mediaType == "application/xml")
                return PayloadKind.PlainText;
            if (mediaType.EndsWith("+json", StringComparison.Ordinal) || mediaType.EndsWith("+xml", StringComparison.Ordinal))
                return PayloadKind.PlainText;
            return PayloadKind.Binary;
        }

        static string DecodeText(byte[] bytes, string charset)
        {
            if (bytes == null || bytes.Length == 0) return "";

            // Handle UTF-8 BOM explicitly when present.
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            }

            if (string.IsNullOrEmpty(charset))
            {
                if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                    return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
                if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                    return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            }

            Encoding enc = ResolveEncoding(charset);
            string decoded = enc.GetString(bytes, 0, bytes.Length);
            if (decoded.Length > 0 && decoded[0] == '\uFEFF')
            {
                decoded = decoded.Substring(1);
            }
            return decoded;
        }

        static Encoding ResolveEncoding(string charset)
        {
            if (string.IsNullOrEmpty(charset)) return Encoding.UTF8;
            string name = charset.Trim();
            if (name.Equals("utf8", StringComparison.OrdinalIgnoreCase)) name = "utf-8";
            else if (name.Equals("latin1", StringComparison.OrdinalIgnoreCase)) name = "iso-8859-1";

            try
            {
                return Encoding.GetEncoding(name);
            }
            catch
            {
                return Encoding.UTF8;
            }
        }

        static bool TryValidateHttpUri(string normalized, out Uri uri, out BorderFault fault)
        {
            uri = null;
            fault = null;

            if (string.IsNullOrEmpty(normalized))
            {
                fault = new BorderFault("invalid-address", "No address was given.", "The address is empty.");
                return false;
            }

            if (ContainsWhitespaceOrControl(normalized))
            {
                fault = new BorderFault("invalid-address", "The address is not a valid web address.", "Address contains whitespace or control characters: " + normalized);
                return false;
            }

            if (IsWindowsDrivePath(normalized))
            {
                fault = new BorderFault("unsupported-scheme", "Local file addresses are not supported.", "Scheme 'file' cannot cross the network border: " + normalized);
                return false;
            }

            string scheme;
            if (TryExtractExplicitScheme(normalized, out scheme))
            {
                string lower = scheme.ToLowerInvariant();
                if (lower != "http" && lower != "https")
                {
                    fault = new BorderFault(
                        "unsupported-scheme",
                        "Scheme '" + lower + ":' is not supported.",
                        "Only http:// and https:// addresses can cross the network border: " + normalized);
                    return false;
                }
            }

            if (!Uri.TryCreate(normalized, UriKind.Absolute, out uri))
            {
                fault = new BorderFault("invalid-address", "The address could not be parsed.", "Malformed URL: " + normalized);
                return false;
            }

            string uriScheme = uri.Scheme.ToLowerInvariant();
            if (uriScheme != "http" && uriScheme != "https")
            {
                fault = new BorderFault(
                    "unsupported-scheme",
                    "Scheme '" + uriScheme + ":' is not supported.",
                    "Only http:// and https:// addresses can cross the network border: " + normalized);
                return false;
            }

            if (!HasValidHost(uri))
            {
                fault = new BorderFault("invalid-address", "The address has no valid host.", "Missing or invalid host in: " + normalized);
                return false;
            }

            return true;
        }

        static bool HasValidHost(Uri uri)
        {
            if (uri == null || string.IsNullOrEmpty(uri.Host)) return false;
            UriHostNameType hostType = Uri.CheckHostName(uri.Host);
            if (hostType == UriHostNameType.Unknown) return false;
            if (uri.Host == "." || uri.Host == "..") return false;
            return true;
        }

        static bool IsWindowsDrivePath(string s)
        {
            return s.Length >= 3 &&
                ((s[0] >= 'A' && s[0] <= 'Z') || (s[0] >= 'a' && s[0] <= 'z')) &&
                s[1] == ':' &&
                (s[2] == '\\' || s[2] == '/');
        }

        static bool TryExtractExplicitScheme(string s, out string scheme)
        {
            scheme = null;
            if (string.IsNullOrEmpty(s)) return false;

            int colon = s.IndexOf(':');
            if (colon <= 0) return false;

            char first = s[0];
            if (!((first >= 'A' && first <= 'Z') || (first >= 'a' && first <= 'z')))
                return false;

            for (int i = 1; i < colon; i++)
            {
                char c = s[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                          (c >= '0' && c <= '9') || c == '+' || c == '-' || c == '.';
                if (!ok) return false;
            }

            scheme = s.Substring(0, colon);
            return true;
        }

        static bool LooksLikeHostPort(string s, string beforeColon)
        {
            if (string.IsNullOrEmpty(beforeColon)) return false;
            bool plausibleHost = beforeColon.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                                 beforeColon.IndexOf('.') >= 0;
            if (!plausibleHost) return false;

            int pos = beforeColon.Length + 1;
            if (pos >= s.Length) return false;

            int digits = 0;
            while (pos < s.Length && s[pos] >= '0' && s[pos] <= '9')
            {
                digits++;
                pos++;
                if (digits > 5) return false;
            }
            if (digits == 0) return false;
            if (pos == s.Length) return true;
            char after = s[pos];
            return after == '/' || after == '?' || after == '#';
        }

        static bool IsLocalHostPrefix(string s)
        {
            if (StartsWithHostToken(s, "localhost")) return true;
            if (StartsWithHostToken(s, "127.0.0.1")) return true;
            if (StartsWithHostToken(s, "[::1]")) return true;
            return false;
        }

        static bool StartsWithHostToken(string s, string host)
        {
            if (!s.StartsWith(host, StringComparison.OrdinalIgnoreCase)) return false;
            if (s.Length == host.Length) return true;
            char next = s[host.Length];
            return next == ':' || next == '/' || next == '?' || next == '#';
        }

        static bool ContainsWhitespaceOrControl(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c) || char.IsControl(c)) return true;
            }
            return false;
        }

        static bool ContainsControlChars(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsControl(s[i])) return true;
            }
            return false;
        }

        static BorderFault ClassifyWebException(WebException wex, bool timedOut, int timeoutMs, Uri uri)
        {
            string detail = BuildDetail(wex);
            if (timedOut || wex.Status == WebExceptionStatus.Timeout)
            {
                return new BorderFault("timeout", "The request timed out after " + timeoutMs + " ms.", detail);
            }

            if (wex.Status == WebExceptionStatus.NameResolutionFailure)
            {
                return new BorderFault("dns", "Could not resolve host '" + (uri != null ? uri.Host : "") + "'.", detail);
            }

            if (wex.Status == WebExceptionStatus.TrustFailure || wex.Status == WebExceptionStatus.SecureChannelFailure)
            {
                return new BorderFault("tls", "Could not establish a secure TLS connection.", detail);
            }

            if (wex.Status == WebExceptionStatus.RequestCanceled)
            {
                return new BorderFault("cancelled", "The request was cancelled.", detail);
            }

            SocketException sock = FindSocketException(wex);
            if (sock != null)
            {
                if (sock.SocketErrorCode == SocketError.HostNotFound || sock.SocketErrorCode == SocketError.TryAgain)
                    return new BorderFault("dns", "Could not resolve host '" + (uri != null ? uri.Host : "") + "'.", detail);
                if (sock.SocketErrorCode == SocketError.TimedOut)
                    return new BorderFault("timeout", "The connection timed out.", detail);
                if (sock.SocketErrorCode == SocketError.NetworkUnreachable ||
                    sock.SocketErrorCode == SocketError.NetworkDown ||
                    sock.SocketErrorCode == SocketError.HostUnreachable ||
                    sock.SocketErrorCode == SocketError.ConnectionRefused)
                    return new BorderFault("offline", "Could not reach the remote host.", detail);
            }

            if (wex.Status == WebExceptionStatus.ConnectFailure ||
                wex.Status == WebExceptionStatus.ProxyNameResolutionFailure)
            {
                return new BorderFault("offline", "Could not reach the remote host.", detail);
            }

            return new BorderFault("io-error", "The network crossing failed.", detail);
        }

        static BorderFault ClassifyIoException(IOException ioex, bool timedOut, int timeoutMs)
        {
            string detail = BuildDetail(ioex);
            if (timedOut)
                return new BorderFault("timeout", "The request timed out after " + timeoutMs + " ms.", detail);

            SocketException sock = FindSocketException(ioex);
            if (sock != null && sock.SocketErrorCode == SocketError.TimedOut)
                return new BorderFault("timeout", "The connection timed out while reading.", detail);

            return new BorderFault("io-error", "Network read failed.", detail);
        }

        static SocketException FindSocketException(Exception ex)
        {
            Exception cur = ex;
            while (cur != null)
            {
                SocketException se = cur as SocketException;
                if (se != null) return se;
                cur = cur.InnerException;
            }
            return null;
        }

        static string BuildDetail(Exception ex)
        {
            if (ex == null) return "";
            StringBuilder sb = new StringBuilder();
            sb.Append(ex.GetType().Name);
            sb.Append(": ");
            sb.Append(ex.Message ?? "");
            if (ex.InnerException != null && !string.IsNullOrEmpty(ex.InnerException.Message))
            {
                sb.Append(" (");
                sb.Append(ex.InnerException.GetType().Name);
                sb.Append(": ");
                sb.Append(ex.InnerException.Message);
                sb.Append(")");
            }
            return sb.ToString();
        }
    }
}
