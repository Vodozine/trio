// Brace — the orbit around trio: a place that holds the fields together from outside.
// It is an ordinary field under the same rules: triads, no verbs, it confesses, and it
// writes only to its own places, never inside a field it holds.
//
// Time is a place (the user's reading): spans are stood in, instants are stood on as
// edges. So brace needs no timer of its own kind: its clock is a held result, minutes
// in turn, the same shape as reels in turn, and a rhythm is standing on its edges.
//   there: around trio      that: minutes, in turn      result: [clock]
//
// Places are a family tree (the user's reading): trio is the root, the fields are its
// children. Brace stands around the root, while unkept, and the children standing in that
// state are its [unkept]. A field steps in when it changes and out when it is kept:
//   there: around trio, while unkept      that: the children of trio      result: [unkept]
// Each field runs in its own window, so a window that can be unkept says so in brace's
// sight: a small note in store\unkept while it is, gone once kept. Brace only reads them.
//
// Autosave is standing around each unkept child, on each edge between one minute and the next:
//   there: the recovery shelf, around each of [unkept], between each of [clock] and the next
//   that:  its state            result: [rescued]
// "Its" is the child the intention stands around, never a guess. Its state is what the
// child itself last wrote of its unkept work, named in its note; brace copies that onto
// its own shelf (store\shelf). It never opens a child's window and never writes into one.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace Trio
{
    static class BraceWords
    {
        public static readonly Noun[] Nouns = {
            new Noun { Name = "clock", Whole = true, Head = "minutes, in turn", Flag = "clock",
                Place = "around trio", PlaceWhy = "brace's clock stands around trio" },
            new Noun { Name = "children", Head = "the children of trio", Flag = "unkept",
                Place = "around trio, while unkept", PlaceWhy = "trio's unkept children stand around trio, while unkept" },
            new Noun { Name = "rescue", Head = "its state", Flag = "rescued",
                Place = @"the recovery shelf, around each of \[(?<s>[\w-]+)\], between each of \[(?<t>[\w-]+)\] and the next",
                PlaceSay = "the recovery shelf, around each of [children], between each of [clock] and the next",
                PlaceWhy = "a rescue stands on the recovery shelf, around each of [unkept children], between each of [clock] and the next",
                InsideKinds = new[] { "children" }, TimeKinds = new[] { "clock" } },
        };
    }

    // Brace's own minutes. The window's timer stands on each edge through Edge; a proof steps the same edges.
    static class BraceClock
    {
        public const int MinuteMs = 60000;

        // One edge between a minute and the next: the minute turns, and (when rescuing) each unkept child is rescued.
        public static List<string> Edge(ref int minutes, bool rescue)
        {
            minutes++;
            return rescue ? Unkept.Rescue(Unkept.Children()) : null;
        }

        public static string Strip(int minutes) { return "clock: minute " + (minutes + 1) + " since brace stood"; }
    }

    // The unkept state, told across windows. A window tells only about its own field;
    // brace reads, never writes. A note from a window that is gone counts for nothing.
    static class Unkept
    {
        public static string Field;   // the field this window stands for; null when only confessing
        public static readonly string[] Speakers = { "cut" };   // the children that can tell brace they are unkept

        static string Folder { get { return Path.Combine(TrioPaths.Store, "unkept"); } }
        static string Mine { get { return Path.Combine(Folder, Process.GetCurrentProcess().Id + ".txt"); } }

        public static void Tell(bool unkept) { Tell(unkept, null); }

        // stateAt: where this window itself keeps its latest unkept work, if it does.
        public static void Tell(bool unkept, string stateAt)
        {
            if (Field == null) return;
            try
            {
                if (unkept)
                {
                    Directory.CreateDirectory(Folder);
                    File.WriteAllText(Mine, Field + "\r\n" + Process.GetCurrentProcess().StartTime.Ticks + "\r\n" + (stateAt ?? ""));
                }
                else if (File.Exists(Mine)) File.Delete(Mine);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // The children of trio: the fields beside it, the same ones the desk finds.
        public static string[] Children()
        {
            if (!Directory.Exists(TrioPaths.Fields)) return new string[0];
            string[] all = Directory.GetFiles(TrioPaths.Fields, "*.trio");
            Array.Sort(all, StringComparer.OrdinalIgnoreCase);
            return all;
        }

        // Which children stand in the unkept state now, by name.
        public static List<string> Now(string[] children)
        {
            var names = new List<string>(Told(children).Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        // The shelf brace keeps rescues on: its own place, never a child's.
        public static string Shelf { get { return Path.Combine(TrioPaths.Store, "shelf"); } }

        // One edge between a minute and the next: each unkept child's state onto the shelf.
        // A child that has not yet written its work down is named, not guessed at.
        public static List<string> Rescue(string[] children)
        {
            var told = new List<string>();
            foreach (var pair in Told(children))
            {
                string from = pair.Value;
                if (from.Length == 0 || !File.Exists(from)) { told.Add(pair.Key + " (nothing written down yet)"); continue; }
                try
                {
                    Directory.CreateDirectory(Shelf);
                    File.Copy(from, Path.Combine(Shelf, pair.Key + ".trio"), true);
                    told.Add(pair.Key);
                }
                catch (IOException) { told.Add(pair.Key + " (could not be copied)"); }
                catch (UnauthorizedAccessException) { told.Add(pair.Key + " (could not be copied)"); }
            }
            told.Sort(StringComparer.OrdinalIgnoreCase);
            return told;
        }

        // The unkept children, by name, with where each keeps its state ("" when it does not say).
        static Dictionary<string, string> Told(string[] children)
        {
            var told = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(Folder)) return told;
            foreach (string note in Directory.GetFiles(Folder, "*.txt"))
            {
                try
                {
                    int pid; string[] lines = File.ReadAllLines(note);
                    if (lines.Length < 2 || !int.TryParse(Path.GetFileNameWithoutExtension(note), out pid)) continue;
                    using (var p = Process.GetProcessById(pid))
                        if (p.HasExited || p.StartTime.Ticks.ToString() != lines[1].Trim()) continue;
                    foreach (string c in children)
                        if (string.Equals(Path.GetFullPath(c), lines[0].Trim(), StringComparison.OrdinalIgnoreCase))
                            told[Path.GetFileNameWithoutExtension(c)] = lines.Length > 2 ? lines[2].Trim() : "";
                }
                catch (ArgumentException) { } catch (InvalidOperationException) { }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            return told;
        }
    }
}
