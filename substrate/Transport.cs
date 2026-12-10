using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;

namespace Trio
{
    // Play and stop with no verbs: a playhead over a clip inside a window, hand-holds for play,
    // for stop, or for play and stop, standing inside a window or on the space key, and a clip
    // through a ship, standing `at [playhead]`. The same grammar and refusals as metal's transport.rs.
    sealed class ControlPlace
    {
        public string Window; public int X1, Y1, X2, Y2;
        static readonly Regex Place = new Regex(@"\Ainside \[(?<w>[A-Za-z0-9_.-]{1,32})\], from (?<x1>[0-9]{1,3}),(?<y1>[0-9]{1,3}) to (?<x2>[0-9]{1,3}),(?<y2>[0-9]{1,3})\z", RegexOptions.IgnoreCase);
        public static ControlPlace Read(string there, out string why)
        {
            why = null;
            var m = Place.Match(there.Trim());
            if (!m.Success) { why = "a control stands inside [a window], from x,y to x,y"; return null; }
            var p = new ControlPlace { Window = m.Groups["w"].Value.ToLowerInvariant(), X1 = int.Parse(m.Groups["x1"].Value), Y1 = int.Parse(m.Groups["y1"].Value), X2 = int.Parse(m.Groups["x2"].Value), Y2 = int.Parse(m.Groups["y2"].Value) };
            if (p.X1 > 100 || p.Y1 > 100 || p.X2 > 100 || p.Y2 > 100) { why = "control coordinates are whole percentages 0..100"; return null; }
            if (p.X1 >= p.X2 || p.Y1 >= p.Y2) { why = "control corners must have positive width and height"; return null; }
            return p;
        }
        // The same integer arithmetic as metal: the window's body, then whole percentages of it.
        public Rectangle Bounds(Rectangle pane)
        {
            int x = pane.X + 2, y = pane.Y + 30, w = Math.Max(0, pane.Width - 4), h = Math.Max(0, pane.Height - 32);
            return new Rectangle(x + w * X1 / 100, y + h * Y1 / 100, w * X2 / 100 - w * X1 / 100, h * Y2 / 100 - h * Y1 / 100);
        }
    }

    // `a hand-hold for play`, `for stop` or `for play and stop`: inside a window, or on the space
    // key (then Place is null). It holds the field's one playhead.
    sealed class ButtonSpec
    {
        public const int Play = 0, Stop = 1, PlayAndStop = 2;
        public int Action; public bool Key; public ControlPlace Place;
        public string Label { get { return Action == Play ? "Play" : Action == Stop ? "Stop" : "Play/Stop"; } }
        public static bool Claims(Intention it) { return !SpeciesBase.Outside(it) && it.That.Trim().StartsWith("a hand-hold for ", StringComparison.OrdinalIgnoreCase); }
        public static ButtonSpec Read(Intention it, out string why)
        {
            why = null;
            string rest = it.That.Trim().Substring("a hand-hold for ".Length);
            int action;
            if (rest.Equals("play", StringComparison.OrdinalIgnoreCase)) action = Play;
            else if (rest.Equals("stop", StringComparison.OrdinalIgnoreCase)) action = Stop;
            else if (rest.Equals("play and stop", StringComparison.OrdinalIgnoreCase)) action = PlayAndStop;
            else { why = "a hand-hold is a hand-hold for play, for stop, or for play and stop"; return null; }
            if (it.There.Trim().Equals("the space key", StringComparison.OrdinalIgnoreCase)) return new ButtonSpec { Action = action, Key = true };
            var place = ControlPlace.Read(it.There, out why);
            if (place == null) { if (why.StartsWith("a control stands")) why = "a hand-hold stands inside [a window], from x,y to x,y, or on the space key"; return null; }
            return new ButtonSpec { Action = action, Place = place };
        }
    }

    sealed class PlayheadSpec
    {
        public string Clip; public ControlPlace Place;
        static readonly Regex That = new Regex(@"\Aa playhead over \[(?<c>[A-Za-z0-9_.-]{1,32})\](?<rest>.*)\z", RegexOptions.IgnoreCase);
        public static bool Claims(Intention it) { return !SpeciesBase.Outside(it) && it.That.Trim().StartsWith("a playhead", StringComparison.OrdinalIgnoreCase); }
        public static PlayheadSpec Read(Intention it, out string why)
        {
            why = null;
            var m = That.Match(it.That.Trim());
            if (!m.Success) { why = "a playhead is a playhead over [clip]"; return null; }
            if (m.Groups["rest"].Value.Length > 0) { why = "unread words after the playhead"; return null; }
            var place = ControlPlace.Read(it.There, out why);
            if (place == null) return null;
            return new PlayheadSpec { Clip = m.Groups["c"].Value.ToLowerInvariant(), Place = place };
        }
    }

    // File selection: `a list of [a], [b]` inside a window. Members are clips named in the field;
    // its rows are hand-holds, and the list stands for the clip last held, so a playhead runs over
    // it and a ship takes it. Rows are 20 pixels high.
    sealed class ListSpec
    {
        public string[] Members; public ControlPlace Place;
        public const int RowHeight = 20, Max = 8;
        static readonly Regex That = new Regex(@"\Aa list of (?<m>\[[A-Za-z0-9_.-]{1,32}\](?:, \[[A-Za-z0-9_.-]{1,32}\])*)\z", RegexOptions.IgnoreCase);
        public static bool Claims(Intention it) { return !SpeciesBase.Outside(it) && it.That.Trim().StartsWith("a list of [", StringComparison.OrdinalIgnoreCase); }
        public static ListSpec Read(Intention it, out string why)
        {
            why = null;
            var m = That.Match(it.That.Trim());
            if (!m.Success) { why = "a list is a list of [clip], [clip]"; return null; }
            var members = new List<string>();
            foreach (string part in m.Groups["m"].Value.Split(new[] { ", " }, StringSplitOptions.None))
            {
                string name = part.Substring(1, part.Length - 2).ToLowerInvariant();
                if (members.Count == Max) { why = "a list holds at most 8 clips"; return null; }
                if (members.Contains(name)) { why = "a list names each clip once"; return null; }
                members.Add(name);
            }
            var place = ControlPlace.Read(it.There, out why);
            if (place == null) return null;
            return new ListSpec { Members = members.ToArray(), Place = place };
        }
        // The row under a point inside the list's rectangle, or -1; only whole rows are drawn.
        public int RowAt(Rectangle r, Point p)
        {
            if (!r.Contains(p)) return -1;
            int k = (p.Y - r.Y) / RowHeight;
            return k < Members.Length && (k + 1) * RowHeight <= r.Height ? k : -1;
        }
    }

    static class Crc32
    {
        public static uint Of(byte[] b)
        {
            uint c = 0xFFFFFFFF;
            foreach (byte x in b) { c ^= x; for (int k = 0; k < 8; k++) c = (c >> 1) ^ (0xEDB88320u & (uint)-(int)(c & 1)); }
            return ~c;
        }
    }

    // Where a playhead stands. Positions are whole milliseconds; a frame is shown from the start
    // of the frame interval its position falls in, exactly as metal computes it.
    sealed class Transport
    {
        public bool Playing; public long PositionMs, DurationMs, FrameUs;
        long startedAt, from;
        public long ShownMs;
        public readonly List<string> Witness = new List<string>();

        // Duration and frame interval from the AVI main header (avih): the numbers the ship walks.
        public static bool Timing(byte[] clip, out long durationMs, out long frameUs)
        {
            durationMs = frameUs = 0;
            if (clip != null && clip.Length >= 8 && clip[4] == 'f' && clip[5] == 't' && clip[6] == 'y' && clip[7] == 'p') return Mp4Timing(clip, out durationMs, out frameUs);
            if (clip == null || clip.Length < 12 || clip[0] != 'R' || clip[1] != 'I' || clip[2] != 'F' || clip[3] != 'F' || clip[8] != 'A' || clip[9] != 'V' || clip[10] != 'I' || clip[11] != ' ') return false;
            long i = 12;
            while (i + 8 <= clip.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(clip, (int)i, 4);
                long size = BitConverter.ToUInt32(clip, (int)i + 4);
                if (id == "LIST") { i += 12; continue; }
                if (id == "avih")
                {
                    if (i + 8 + 20 > clip.Length) return false;
                    long us = BitConverter.ToUInt32(clip, (int)i + 8), frames = BitConverter.ToUInt32(clip, (int)i + 8 + 16);
                    if (us == 0 || frames == 0) return false;
                    durationMs = frames * us / 1000; frameUs = us; return true;
                }
                i += 8 + size + (size & 1);
            }
            return false;
        }

        static long Be32(byte[] b, long at) { return at < 0 || at + 4 > b.Length ? -1 : ((long)b[at] << 24) | ((long)b[at + 1] << 16) | ((long)b[at + 2] << 8) | b[at + 3]; }

        // The box `kind` directly inside b[at..to): its payload's start and end, or false.
        static bool Box(byte[] b, long at, long to, string kind, out long start, out long end)
        {
            start = end = 0; to = Math.Min(to, b.Length);
            while (at + 8 <= to)
            {
                long s32 = Be32(b, at), hdr = 8, size = s32;
                if (s32 == 1) { if (at + 16 > to) return false; hdr = 16; size = (Be32(b, at + 8) << 32) | Be32(b, at + 12); }
                else if (s32 == 0) size = to - at;
                if (size < hdr || size > to - at) return false;
                if (System.Text.Encoding.ASCII.GetString(b, (int)at + 4, 4) == kind) { start = at + hdr; end = at + size; return true; }
                at += size;
            }
            return false;
        }

        // MP4: the first video track's frame count and frame length (its first
        // time-to-sample entry), read from the index (moov); the same numbers the ship reads.
        static bool Mp4Timing(byte[] clip, out long durationMs, out long frameUs)
        {
            durationMs = frameUs = 0;
            long ms, me, ts, te, ds, de, hs, he, hd, hde, ns, ne, bs, be, ss, se;
            if (!Box(clip, 0, clip.Length, "moov", out ms, out me)) return false;
            for (long at = ms; Box(clip, at, me, "trak", out ts, out te); at = te)
            {
                if (!Box(clip, ts, te, "mdia", out ds, out de) || !Box(clip, ds, de, "hdlr", out hs, out he)) continue;
                if (hs + 12 > clip.Length || System.Text.Encoding.ASCII.GetString(clip, (int)hs + 8, 4) != "vide") continue;
                if (!Box(clip, ds, de, "mdhd", out hd, out hde) || !Box(clip, ds, de, "minf", out ns, out ne) || !Box(clip, ns, ne, "stbl", out bs, out be) || !Box(clip, bs, be, "stts", out ss, out se)) return false;
                long scale = clip[hd] == 1 ? Be32(clip, hd + 20) : Be32(clip, hd + 12);
                long entries = Be32(clip, ss + 4), frames = 0;
                for (long i = 0; i < Math.Min(entries, 1 << 20); i++) { long n = Be32(clip, ss + 8 + 8 * i); if (n < 0) return false; frames += n; }
                long delta = Be32(clip, ss + 12);
                if (scale <= 0 || delta <= 0 || frames == 0) return false;
                long us = delta * 1000000 / scale;
                if (us == 0) return false;
                durationMs = frames * us / 1000; frameUs = us; return true;
            }
            return false;
        }

        public long FrameMs(long position) { return FrameUs == 0 ? 0 : position * 1000 / FrameUs * FrameUs / 1000; }
        public long LastMs { get { return FrameUs == 0 || DurationMs == 0 ? 0 : FrameMs((DurationMs * 1000 - 1) / 1000); } }

        public void Play(long now)
        {
            if (Playing || FrameUs == 0) return;
            if (PositionMs >= LastMs) PositionMs = 0;
            Playing = true; from = PositionMs; startedAt = now;
            Witness.Add("play at " + PositionMs + " ms");
        }
        public void Stop()
        {
            if (!Playing) return;
            Playing = false;
            Witness.Add("stop at " + PositionMs + " ms");
        }
        public void Toggle(long now) { if (Playing) Stop(); else Play(now); }

        // Advances by the clock; returns the frame start to show when it changed, else -1.
        // Reaching the last frame stops it (Ended tells the caller).
        public bool Ended { get { return !Playing && FrameUs > 0 && PositionMs == LastMs; } }
        public long Tick(long now)
        {
            if (!Playing) return -1;
            long pos = from + Math.Max(0, now - startedAt);
            bool end = pos >= LastMs;
            if (end) pos = LastMs;
            PositionMs = pos;
            long frame = FrameMs(pos);
            long show = frame != ShownMs ? frame : -1;
            if (show >= 0) ShownMs = frame;
            if (end) Playing = false;   // the caller witnesses the end after the last frame is shown
            return show;
        }

        public string Label
        {
            get
            {
                Func<long, string> s = ms => (ms / 1000) + "." + (ms % 1000).ToString("000") + " s";
                return s(PositionMs) + " / " + (DurationMs > 0 ? s(DurationMs) : "-");
            }
        }
    }
}
