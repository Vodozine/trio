// Days — the calendar's vocabulary, declared as nouns (read by Clause in Words.cs).
// A word means something only inside the noun that owns it ("the year glowing" is the
// year's, not the world's). Parts of the heading stand inside it as their own intentions.

using System;
using System.Text.RegularExpressions;

namespace Trio
{
    static class DaysWords
    {
        const string Ref = @"inside \[(?<s>[\w-]+)\]";
        public static readonly Noun[] Nouns = {
            new Noun { Name = "month", Head = "the month", Flag = "grid",
                Mods = new[] {
                    new Modifier("weeks as rows", null),
                    new Modifier("sunday first", "sunday-first"),
                    new Modifier("days ruled by faint lines", null),
                    new Modifier("today wearing its badge", "today") } },

            new Noun { Name = "mini-month", Head = "the month at a glance", Flag = "mini",
                Mods = new[] { new Modifier("small", null), new Modifier("steppable", null) } },

            new Noun { Name = "upcoming", Head = "the next notes from today onward", Flag = "upcoming",
                Mods = new[] { new Modifier("few and brief", null) } },

            new Noun { Name = "palettes", Head = @"(\w+) calendars", Say = "six calendars", Flag = "palettes",
                CheckHead = m => {
                    int n = Words.Num(m.Groups[1].Value);
                    if (n == Cals.Names.Length) return null;
                    return "this substrate holds exactly " + Cals.Names.Length + " calendars, not " + m.Groups[1].Value;
                },
                Mods = new[] {
                    new Modifier("each a colored dot and a name", null),
                    new Modifier("one chosen by the hand", null) } },

            new Noun { Name = "returning", Head = "a hand-hold returning to today", Flag = "returning",
                Mods = new[] { new Modifier("hand-holds stepping the months", null) } },

            new Noun { Name = "heading", Head = "the month's name(?: large)?", Say = "the month's name", Flag = "heading",
                Mods = new[] { new Modifier("large", null) } },

            // Parts of the heading are their own intentions, standing inside it.
            // Leave one out and it is not there: no part is drawn without an intention holding it.
            new Noun { Name = "year", Head = "the year", Flag = "year",
                Place = Ref + ", after the name", PlaceSay = "inside [heading], after the name", InsideKinds = new[] { "heading" },
                PlaceWhy = "the year stands inside [a heading], after the name",
                Mods = new[] { new Modifier("glowing", null) } },

            new Noun { Name = "today-line", Head = "today", Flag = "today-line",
                Place = Ref + ", beneath the name", PlaceSay = "inside [heading], beneath the name", InsideKinds = new[] { "heading" },
                PlaceWhy = "today's line stands inside [a heading], beneath the name",
                Mods = new[] { new Modifier("written plainly", null) } },

            new Noun { Name = "views", Head = "a choice between month and week", Flag = "views" },

            new Noun { Name = "invitation", Head = "a hand-hold inviting a new note", Flag = "plus" },

            new Noun { Name = "asking", Head = "open to the hand", Flag = "asking",
                Mods = new[] { new Modifier("a tap invites words", null) } },

            new Noun { Name = "memory", Head = "every note kept", Flag = "memory",
                Place = "the store", PlaceWhy = "notes are kept only in the store",
                Mods = new[] {
                    new Modifier("the day", null),
                    new Modifier("the words", null),
                    new Modifier("the color", null) } },

            new Noun { Name = "marks", Head = "its notes small beneath the number", Flag = "marks",
                Mods = new[] { new Modifier("each wearing its color", null) } },
        };
    }
}
