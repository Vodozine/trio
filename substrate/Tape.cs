// Tape — the recorder's vocabulary, declared as nouns (read by Clause in Words.cs).
//
// The first field to stand in time. Two of its nouns mint spans by being held:
//   [taking]   — the room flowing onto the armed track (at the microphone)
//   [sounding] — every held track sounding together (at the speakers)
// Others stand in those spans:
//   the reels turning   inside [reels], while [taking] or [sounding]
//   each take kept      the store, after [taking]
//   the needle leaping  inside [needle], while [taking]   (heard by the Ear, Ear.cs)
// A span named but not held takes what stands in it along, like a place does.

using System;
using System.Text.RegularExpressions;

namespace Trio
{
    static class TapeWords
    {
        const string Name = @"\[(?<{0}>[\w-]+)\]";
        static string S { get { return string.Format(Name, "s"); } }
        static string T { get { return string.Format(Name, "t"); } }

        public static readonly Noun[] Nouns = {
            new Noun { Name = "reels", Head = "two reels", Flag = "reels",
                Mods = new[] { new Modifier("tape drawn between them", null) } },

            new Noun { Name = "turning", Head = "the reels turning", Flag = "turning",
                Place = "inside " + S + ", while " + T + "(?: or " + T + ")*",
                PlaceSay = "inside [reels], while [taking] or [sounding]",
                InsideKinds = new[] { "reels" }, TimeKinds = new[] { "taking", "sounding" },
                PlaceWhy = "the reels turn inside [the reels], while [a taking] or [a sounding]" },

            new Noun { Name = "counter", Head = "a counter of seconds", Flag = "counter" },

            new Noun { Name = "track", Head = @"a track named (?<n>\w+)", Say = "a track named <name>",
                HeadFlag = m => "track:" + m.Groups["n"].Value.ToLowerInvariant(),
                Place = "below the reels, the (?<lane>first|second|third|fourth) lane",
                PlaceSay = "below the reels, the first|second|third|fourth lane",
                PlaceFlag = m => "lane:" + Array.IndexOf(Lanes, m.Groups["lane"].Value.ToLowerInvariant()),
                PlaceWhy = "a track stands below the reels, in the first to fourth lane",
                Mods = new[] {
                    new Modifier("armed by its red button", null),
                    new Modifier("its length written beside", null) } },

            new Noun { Name = "transport", Head = "hand-holds for play and stop", Flag = "transport" },

            new Noun { Name = "taking", Head = "the room flowing onto the armed track", Flag = "taking",
                Place = "the microphone", PlaceWhy = "the room is taken only at the microphone" },

            new Noun { Name = "sounding", Head = "every held track sounding together", Flag = "sounding",
                Place = "the speakers", PlaceWhy = "tracks sound only at the speakers" },

            new Noun { Name = "keeping", Head = "each take kept as sound", Flag = "keeping",
                Place = "the store, after " + T, PlaceSay = "the store, after [taking]", TimeKinds = new[] { "taking" },
                PlaceWhy = "a take is kept in the store, after [a taking]" },

            // The needle is a thing with a place; its leaping stands inside it, in the taking's time.
            new Noun { Name = "needle", Head = "a needle", Flag = "needle",
                Place = "beside each track", PlaceWhy = "a needle stands beside each track" },

            new Noun { Name = "leaping", Head = "the needle leaping", Flag = "leaping",
                Place = "inside " + S + ", while " + T, PlaceSay = "inside [needle], while [taking]",
                InsideKinds = new[] { "needle" }, TimeKinds = new[] { "taking" },
                PlaceWhy = "the needle leaps inside [a needle], while [a taking]",
                Mods = new[] { new Modifier("with the loudness", null) } },

            // Copying and keeping the tape's state: shared across every species (Keeping in Words.cs).
            Keeping.For("reels"),
        };

        static readonly string[] Lanes = { "first", "second", "third", "fourth" };
    }
}
