// Metal — the first fields written for a bare machine: a clock, a timer, and a built-in tone.
// They stand on the places the machine offers (pixels, a clock, sound out).
//   there: pixels, at the middle     that: the time of day, in large digits — hours, minutes and seconds
//   there: pixels, under [face]      that: the seconds since the machine woke, counting up
//   there: the image, inside Mother  that: one short WAV, 48 kHz, 16-bit, stereo
//   there: sound out                 that: [tone], once, from its first sample to its last
// Held here on Windows first, so the target is real before any bare hands are written.
// The strip then says exactly which of the machine's places the field uses: that sentence
// is the list of hands a bare machine must offer, decided by the field, not by us.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Trio
{
    static class MetalWords
    {
        // On pixels, at the middle, or under another result that itself stands on pixels.
        const string OnPixels = @"pixels(?:, (?:at the middle|under \[(?<s>[\w-]+)\]))?";
        const string OnPixelsSay = "pixels[, at the middle | under [name]]";
        static readonly string[] Shown = { "face", "timer" };

        public static readonly Noun[] Nouns = {
            new Noun { Name = "face", Whole = true, Flag = "face-of-day",
                Head = @"the time of day(?:, in (?<size>large|small) digits)?(?:, (?<parts>hours and minutes|hours, minutes and seconds))?",
                Say = "the time of day[, in large|small digits][, hours and minutes | hours, minutes and seconds]",
                HeadFlag = m => m.Groups["parts"].Value.EndsWith("seconds") ? "face-seconds" : "face-minutes",
                CheckHead = m => Offered("pixels") ?? Offered("a clock"),
                Place = OnPixels, PlaceSay = OnPixelsSay, InsideKinds = Shown,
                PlaceWhy = "the time of day is shown only on pixels, at the middle or under a shown result" },

            new Noun { Name = "timer", Flag = "awake",
                Head = "the seconds since the machine woke",
                CheckHead = m => Offered("pixels") ?? Offered("a clock"),
                Place = OnPixels, PlaceSay = OnPixelsSay, InsideKinds = Shown,
                PlaceWhy = "the seconds awake are shown only on pixels, at the middle or under a shown result",
                Mods = new[] { new Modifier("counting up", null) } },

            new Noun { Name = "tone", Whole = true, Flag = "metal-tone",
                Head = @"one short WAV,\s*(?<hz>\d+)\s*(?<unit>kHz|Hz),\s*(?<bits>\d+)-bit,\s*(?<ch>stereo|mono)",
                Say = "one short WAV, 48 kHz, 16-bit, stereo",
                CheckHead = CheckToneFormat,
                Place = @"the image, inside Mother",
                PlaceSay = "the image, inside Mother",
                PlaceWhy = "a built-in tone stands only in the image, inside Mother" },

            new Noun { Name = "heard", Flag = "metal-heard",
                Head = @"\[(?<m>[\w-]+)\]",
                Say = "[tone]",
                MaterialKinds = new[] { "tone" },
                CheckHead = m => Offered("sound out"),
                Place = @"sound out",
                PlaceSay = "sound out",
                PlaceWhy = "a tone plays only on sound out",
                Mods = new[] {
                    new Modifier("once", "tone-once"),
                    new Modifier("from its first sample to its last", "tone-full") } },
        };

        static string CheckToneFormat(Match m)
        {
            int raw = int.Parse(m.Groups["hz"].Value);
            bool khz = m.Groups["unit"].Value.Equals("kHz", StringComparison.OrdinalIgnoreCase);
            int hz = khz ? raw * 1000 : raw;
            int bits = int.Parse(m.Groups["bits"].Value);
            string ch = m.Groups["ch"].Value.ToLowerInvariant();
            if (hz != 48000 || bits != 16 || ch != "stereo")
                return hz + " Hz, " + bits + "-bit, " + ch + " — only 48 kHz, 16-bit, stereo PCM is held; never converted";
            return null;
        }

        // A noun that needs a place the machine does not offer is not held; the machine says why.
        static string Offered(string place)
        {
            MachinePlace p = Machine.Place(place);
            return p != null && p.Offered ? null : "the machine does not offer " + place + (p == null ? "" : " (" + p.How + ")");
        }

        // The machine's places these nouns stand on: what a bare machine must offer for them.
        public static readonly string[] Uses = { "pixels", "a clock" };

        public static string UsesLine(IEnumerable<Reading> readings)
        {
            var places = new List<string>();
            Action<string> add = p => { if (!places.Contains(p)) places.Add(p); };
            foreach (var r in readings)
            {
                if (r == null || !r.Held) continue;
                if (r.Noun.Name == "face" || r.Noun.Name == "timer") { add("pixels"); add("a clock"); }
                else if (r.Noun.Name == "heard") { add("sound out"); }
            }
            if (places.Count == 0) return "no outer machine places";
            if (places.Count == 1) return places[0];
            if (places.Count == 2) return places[0] + " and " + places[1];
            return string.Join(", ", places.GetRange(0, places.Count - 1).ToArray()) + " and " + places[places.Count - 1];
        }

        // How long the machine has been awake: the high-resolution counter starts when it wakes.
        public static long SecondsAwake()
        {
            return Stopwatch.GetTimestamp() / Stopwatch.Frequency;
        }

        public static string Awake(long s)
        {
            long h = s / 3600, m = s / 60 % 60, sec = s % 60;
            return (h > 0 ? h + ":" + m.ToString("00") : m.ToString()) + ":" + sec.ToString("00");
        }
    }

    sealed class MetalWav
    {
        public string SourcePath;
        public byte[] Bytes;
        public int PcmOffset;
        public int PcmBytes;
        public int SampleRate;
        public int BitsPerSample;
        public int Channels;
        public int SampleCount { get { return PcmBytes / 2; } }   // 16-bit mono-equivalent samples (L and R counted)
        public int FrameCount { get { return PcmBytes / 4; } }    // stereo frames
    }

    sealed class MetalPlayResult
    {
        public bool Ok;
        public int ConsumedSamples;
        public int TotalSamples;
        public long ElapsedMs;
        public string Why;
    }

    // Strict 48 kHz / 16-bit / stereo PCM WAV validator and Win32 waveOut player (polling, no callbacks).
    static class MetalSound
    {
        [StructLayout(LayoutKind.Sequential)]
        struct WaveFormat
        {
            public ushort Tag, Channels;
            public uint SamplesPerSec, AvgBytesPerSec;
            public ushort BlockAlign, BitsPerSample, Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WaveHdr
        {
            public IntPtr Data;
            public uint BufferLength, BytesRecorded;
            public IntPtr User;
            public uint Flags, Loops;
            public IntPtr Next, Reserved;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct MmTime
        {
            public uint Type;
            public uint Value;
            public uint Pad;
        }

        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int device, ref WaveFormat f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutGetPosition(IntPtr h, ref MmTime pmmt, int cbmmt);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);

        const int WAVE_MAPPER = -1;
        const int WHDR_DONE = 1;
        const uint TIME_SAMPLES = 0x0002;
        const uint TIME_BYTES = 0x0004;

        public static bool LoadFor(List<Intention> field, out MetalWav wav, out string why)
        {
            wav = null; why = null;
            string path = ResolvePath(field);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                why = "no built-in tone WAV found" + (string.IsNullOrEmpty(path) ? "" : " at " + Path.GetFileName(path));
                return false;
            }
            byte[] data;
            try { data = File.ReadAllBytes(path); }
            catch (Exception ex) { why = "could not read tone WAV (" + ex.Message + ")"; return false; }
            if (!ParseWav(data, out wav, out why)) return false;
            wav.SourcePath = path;
            return true;
        }

        static string ResolvePath(List<Intention> field)
        {
            string env = Environment.GetEnvironmentVariable("TRIO_TONE_WAV");
            if (!string.IsNullOrEmpty(env)) return env;
            string src = FieldParser.SourcePath(field);
            if (!string.IsNullOrEmpty(src))
            {
                string beside = Path.Combine(Path.GetDirectoryName(src), "tone.wav");
                if (File.Exists(beside)) return beside;
            }
            string fallback = Path.Combine(TrioPaths.BaseDir, "tests\\metal\\tone.wav");
            if (File.Exists(fallback)) return fallback;
            return !string.IsNullOrEmpty(src) ? Path.Combine(Path.GetDirectoryName(src), "tone.wav") : fallback;
        }

        public static bool ParseWav(byte[] data, out MetalWav wav, out string why)
        {
            wav = null; why = null;
            if (data == null || data.Length < 12 ||
                Encoding.ASCII.GetString(data, 0, 4) != "RIFF" ||
                Encoding.ASCII.GetString(data, 8, 4) != "WAVE")
            {
                why = "not a RIFF/WAVE file — never converted";
                return false;
            }

            bool hasFmt = false, hasData = false;
            ushort audioFormat = 0, channels = 0, blockAlign = 0, bitsPerSample = 0;
            uint sampleRate = 0, byteRate = 0;
            int dataOffset = 0, dataLength = 0;

            int off = 12;
            while (off + 8 <= data.Length)
            {
                string id = Encoding.ASCII.GetString(data, off, 4);
                uint size = BitConverter.ToUInt32(data, off + 4);
                long end = (long)off + 8L + (long)size;
                if (end > data.Length)
                {
                    why = "truncated WAV chunk “" + id + "”";
                    return false;
                }
                if (id == "fmt ")
                {
                    if (size < 16) { why = "WAV fmt chunk shorter than 16 bytes"; return false; }
                    audioFormat = BitConverter.ToUInt16(data, off + 8);
                    channels = BitConverter.ToUInt16(data, off + 10);
                    sampleRate = BitConverter.ToUInt32(data, off + 12);
                    byteRate = BitConverter.ToUInt32(data, off + 16);
                    blockAlign = BitConverter.ToUInt16(data, off + 20);
                    bitsPerSample = BitConverter.ToUInt16(data, off + 22);
                    hasFmt = true;
                }
                else if (id == "data")
                {
                    dataOffset = off + 8;
                    dataLength = (int)size;
                    hasData = true;
                }
                off = (int)end + ((size & 1) != 0 ? 1 : 0);
            }

            if (!hasFmt) { why = "WAV missing fmt chunk"; return false; }
            if (!hasData) { why = "WAV missing data chunk"; return false; }
            if (audioFormat != 1)
            {
                why = "WAV format " + audioFormat + " (not PCM) — never converted";
                return false;
            }
            if (sampleRate != 48000 || bitsPerSample != 16 || channels != 2)
            {
                string chName = channels == 1 ? "mono" : channels == 2 ? "stereo" : channels + " channels";
                why = sampleRate + " Hz, " + bitsPerSample + "-bit, " + chName + " — only 48 kHz, 16-bit, stereo PCM is held; never converted";
                return false;
            }
            if (blockAlign != 4 || byteRate != 192000)
            {
                why = "WAV blockAlign=" + blockAlign + ", byteRate=" + byteRate + " (expected 4 / 192000)";
                return false;
            }
            if (dataLength <= 0 || (dataLength % 4) != 0)
            {
                why = "WAV data length " + dataLength + " is empty or not whole stereo 16-bit frames";
                return false;
            }

            wav = new MetalWav {
                Bytes = data,
                PcmOffset = dataOffset,
                PcmBytes = dataLength,
                SampleRate = (int)sampleRate,
                BitsPerSample = bitsPerSample,
                Channels = channels,
            };
            return true;
        }

        public static MetalPlayResult Play(MetalWav wav)
        {
            var res = new MetalPlayResult { TotalSamples = wav != null ? wav.SampleCount : 0 };
            if (wav == null) { res.Why = "no WAV held"; return res; }

            var fmt = new WaveFormat {
                Tag = 1,
                Channels = 2,
                SamplesPerSec = 48000,
                AvgBytesPerSec = 192000,
                BlockAlign = 4,
                BitsPerSample = 16,
                Size = 0
            };

            IntPtr hOut = IntPtr.Zero;
            IntPtr pcmPtr = IntPtr.Zero;
            IntPtr hdrPtr = IntPtr.Zero;
            bool prepared = false;
            int hdrSize = Marshal.SizeOf(typeof(WaveHdr));
            int flagsAt = (int)Marshal.OffsetOf(typeof(WaveHdr), "Flags");

            try
            {
                int rc = waveOutOpen(out hOut, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
                if (rc != 0 || hOut == IntPtr.Zero)
                {
                    res.Why = "waveOutOpen failed (code " + rc + ")";
                    return res;
                }

                pcmPtr = Marshal.AllocHGlobal(wav.PcmBytes);
                Marshal.Copy(wav.Bytes, wav.PcmOffset, pcmPtr, wav.PcmBytes);
                hdrPtr = Marshal.AllocHGlobal(hdrSize);
                Marshal.StructureToPtr(new WaveHdr { Data = pcmPtr, BufferLength = (uint)wav.PcmBytes }, hdrPtr, false);

                rc = waveOutPrepareHeader(hOut, hdrPtr, hdrSize);
                if (rc != 0) { res.Why = "waveOutPrepareHeader failed (code " + rc + ")"; return res; }
                prepared = true;

                var sw = Stopwatch.StartNew();
                rc = waveOutWrite(hOut, hdrPtr, hdrSize);
                if (rc != 0) { res.Why = "waveOutWrite failed (code " + rc + ")"; return res; }

                int expectedMs = (int)Math.Ceiling(wav.FrameCount * 1000.0 / 48000.0);
                int deadlineMs = expectedMs + 4000;
                bool done = false;
                while (sw.ElapsedMilliseconds <= deadlineMs)
                {
                    int flags = Marshal.ReadInt32(hdrPtr, flagsAt);
                    if ((flags & WHDR_DONE) != 0) { done = true; break; }
                    Thread.Sleep(10);
                }
                sw.Stop();
                res.ElapsedMs = sw.ElapsedMilliseconds;

                int posSamples = ReadPositionSamples(hOut);
                if (!done)
                {
                    waveOutReset(hOut);
                    res.ConsumedSamples = Math.Min(wav.SampleCount, Math.Max(0, posSamples));
                    res.Why = "sound out stalled before completion after " + res.ElapsedMs + " ms";
                    return res;
                }

                // Require WHDR_DONE and confirmed device consumption matching the submitted PCM.
                if (posSamples >= 0)
                    res.ConsumedSamples = Math.Min(wav.SampleCount, posSamples);
                else
                    res.ConsumedSamples = 0;

                if (res.ConsumedSamples < wav.SampleCount)
                {
                    res.Why = "sound out completed short (" + res.ConsumedSamples + " of " + wav.SampleCount + " samples consumed)";
                    return res;
                }

                res.Ok = true;
                return res;
            }
            finally
            {
                if (hOut != IntPtr.Zero)
                {
                    if (prepared) waveOutUnprepareHeader(hOut, hdrPtr, hdrSize);
                    waveOutClose(hOut);
                }
                if (hdrPtr != IntPtr.Zero) Marshal.FreeHGlobal(hdrPtr);
                if (pcmPtr != IntPtr.Zero) Marshal.FreeHGlobal(pcmPtr);
            }
        }

        static int ReadPositionSamples(IntPtr hOut)
        {
            var t = new MmTime { Type = TIME_BYTES };
            int sz = Marshal.SizeOf(typeof(MmTime));
            if (waveOutGetPosition(hOut, ref t, sz) != 0) return -1;
            if (t.Type == TIME_BYTES) return (int)(t.Value / 2);
            if (t.Type == TIME_SAMPLES) return (int)(t.Value * 2);
            return -1;
        }
    }
}
