// Metal — the first fields written for a bare machine: a clock and a timer, and nothing more.
// They stand on pixels, a place the machine offers, and read the machine's own clock.
//   there: pixels, at the middle     that: the time of day, in large digits — hours, minutes and seconds
//   there: pixels, under [face]      that: the seconds since the machine woke, counting up
// Held here on Windows first, so the target is real before any bare hands are written.
// The strip then says exactly which of the machine's places the field uses: that sentence
// is the list of hands a bare machine must offer, decided by the field, not by us.

using System;
using System.Text.RegularExpressions;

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
        };

        // A noun that needs a place the machine does not offer is not held; the machine says why.
        static string Offered(string place)
        {
            MachinePlace p = Machine.Place(place);
            return p != null && p.Offered ? null : "the machine does not offer " + place + (p == null ? "" : " (" + p.How + ")");
        }

        // The machine's places these nouns stand on: what a bare machine must offer for them.
        public static readonly string[] Uses = { "pixels", "a clock" };

        // How long the machine has been awake: the high-resolution counter starts when it wakes.
        public static long SecondsAwake()
        {
            return System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency;
        }

        public static string Awake(long s)
        {
            long h = s / 3600, m = s / 60 % 60, sec = s % 60;
            return (h > 0 ? h + ":" + m.ToString("00") : m.ToString()) + ":" + sec.ToString("00");
        }
    }
}
