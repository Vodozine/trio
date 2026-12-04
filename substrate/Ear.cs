// Ear — the room's loudness, heard at the microphone (a primitive at the winmm border).
//
// MCI records the take but will not say how loud the room is ("status level" is refused).
// The ear opens the microphone a second time, beside the recording, and keeps only the peak
// of each short slice of sound. It keeps nothing else: the taking is still the recording's.
// Polled from the substrate's clock; no callbacks, no threads.

using System;
using System.Runtime.InteropServices;

namespace Trio
{
    sealed class Ear : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct WaveFormat
        {
            public ushort Tag, Channels; public uint SamplesPerSec, AvgBytesPerSec;
            public ushort BlockAlign, BitsPerSample, Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WaveHdr
        {
            public IntPtr Data; public uint BufferLength, BytesRecorded; public IntPtr User;
            public uint Flags, Loops; public IntPtr Next, Reserved;
        }

        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, int device, ref WaveFormat f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);

        const int WAVE_MAPPER = -1, WHDR_DONE = 1, Slices = 4, SliceBytes = 2 * 22050 / 20;  // 50 ms each
        static readonly int HdrSize = Marshal.SizeOf(typeof(WaveHdr));
        static readonly int FlagsAt = (int)Marshal.OffsetOf(typeof(WaveHdr), "Flags");
        static readonly int RecordedAt = (int)Marshal.OffsetOf(typeof(WaveHdr), "BytesRecorded");

        IntPtr wave;
        readonly IntPtr[] hdrs = new IntPtr[Slices];
        readonly IntPtr[] data = new IntPtr[Slices];
        readonly byte[] scratch = new byte[SliceBytes];

        /// <summary>Loudness 0..1 of the newest slices heard (the peak, not an average).</summary>
        public double Level { get; private set; }

        public int Open()
        {
            var f = new WaveFormat { Tag = 1, Channels = 1, SamplesPerSec = 22050, AvgBytesPerSec = 44100, BlockAlign = 2, BitsPerSample = 16 };
            int rc = waveInOpen(out wave, WAVE_MAPPER, ref f, IntPtr.Zero, IntPtr.Zero, 0);
            if (rc != 0) { wave = IntPtr.Zero; return rc; }
            for (int i = 0; i < Slices; i++)
            {
                data[i] = Marshal.AllocHGlobal(SliceBytes);
                hdrs[i] = Marshal.AllocHGlobal(HdrSize);
                Marshal.StructureToPtr(new WaveHdr { Data = data[i], BufferLength = SliceBytes }, hdrs[i], false);
                waveInPrepareHeader(wave, hdrs[i], HdrSize);
                waveInAddBuffer(wave, hdrs[i], HdrSize);
            }
            return waveInStart(wave);
        }

        /// <summary>Read every slice the microphone has filled, then hand it back.</summary>
        public void Hear()
        {
            if (wave == IntPtr.Zero) return;
            bool heard = false; int peak = 0;
            for (int i = 0; i < Slices; i++)
            {
                if ((Marshal.ReadInt32(hdrs[i], FlagsAt) & WHDR_DONE) == 0) continue;
                int n = Marshal.ReadInt32(hdrs[i], RecordedAt);
                Marshal.Copy(data[i], scratch, 0, n);
                for (int k = 0; k + 1 < n; k += 2)
                {
                    int s = Math.Abs((int)BitConverter.ToInt16(scratch, k));
                    if (s > peak) peak = s;
                }
                heard = true;
                Marshal.WriteInt32(hdrs[i], FlagsAt, Marshal.ReadInt32(hdrs[i], FlagsAt) & ~WHDR_DONE);
                waveInAddBuffer(wave, hdrs[i], HdrSize);
            }
            if (heard) Level = Math.Min(1.0, peak / 32768.0);
        }

        public void Dispose()
        {
            if (wave == IntPtr.Zero) return;
            waveInReset(wave);
            for (int i = 0; i < Slices; i++)
            {
                waveInUnprepareHeader(wave, hdrs[i], HdrSize);
                Marshal.FreeHGlobal(hdrs[i]); Marshal.FreeHGlobal(data[i]);
            }
            waveInClose(wave);
            wave = IntPtr.Zero; Level = 0;
        }
    }
}
