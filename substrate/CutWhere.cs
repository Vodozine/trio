// Trio cut — named places. A where section binds readable names to places
// that already exist in the composition: the workspace, the shelf, the
// timeline, a lane, a clip. Globals (one section, before the first
// intention) are visible in every block; a local section sits immediately
// before its block and is visible only there. Definitions resolve places,
// they never create them. Contract: .vodo/team/WHERE-CONTRACT.md.

using System;
using System.Collections.Generic;
using System.Text;

namespace Trio
{
    public class CutBinding
    {
        public string Name = "";
        public string Kind = "";      // workspace / shelf / timeline / track / clip
        public string TargetId = "";  // for track / clip
        public string Parent = "";    // optional name of another visible binding
    }

    public static class CutWhere
    {
        static readonly string[] Reserved = {
            "workspace", "shelf", "timeline", "track", "clip",
            "in", "where", "global", "end", "there", "that", "result", "field"
        };

        public static CutBinding CloneBinding(CutBinding b)
        {
            var c = new CutBinding();
            c.Name = b.Name; c.Kind = b.Kind; c.TargetId = b.TargetId; c.Parent = b.Parent;
            return c;
        }

        public static bool IsName(string s)
        {
            if (s == null || s.Length == 0 || !char.IsLetter(s[0])) return false;
            foreach (char ch in s)
                if (!char.IsLetterOrDigit(ch) && ch != '-') return false;
            return true;
        }

        public static bool IsReserved(string s)
        {
            foreach (var r in Reserved)
                if (string.Equals(r, s, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // Locals first, then globals. No shadowing exists (enforced), so the
        // order is a search path, never a tie-break.
        public static CutBinding Resolve(CutProject p, List<CutBinding> locals, string name)
        {
            if (locals != null)
                foreach (var b in locals) if (b.Name == name) return b;
            if (p != null && p.GlobalWheres != null)
                foreach (var b in p.GlobalWheres) if (b.Name == name) return b;
            return null;
        }

        // ---- definition line parsing: name = kind ["id"] [in parent] ----

        public static CutBinding ParseDefinition(string line, string label)
        {
            int eq = line.IndexOf('=');
            if (eq < 1)
                throw new FormatException(label + ": a where definition reads name = place — got \"" + line + "\"");
            string name = line.Substring(0, eq).Trim();
            if (!IsName(name))
                throw new FormatException(label + ": \"" + name + "\" is not a name — a letter, then letters, digits or hyphens");
            if (IsReserved(name))
                throw new FormatException(label + ": \"" + name + "\" is a reserved word, not a name");
            string rhs = line.Substring(eq + 1).Trim();
            int i = 0;
            string kind = ReadWord(rhs, ref i).ToLowerInvariant();
            var b = new CutBinding();
            b.Name = name;
            b.Kind = kind;
            if (kind == "workspace" || kind == "shelf" || kind == "timeline")
            {
                // no id
            }
            else if (kind == "track" || kind == "clip")
            {
                SkipWs(rhs, ref i);
                if (i >= rhs.Length || rhs[i] != '"')
                    throw new FormatException(label + ": " + kind + " needs a quoted id — " + name + " = " + kind + " \"…\"");
                b.TargetId = ReadQuoted(rhs, ref i, label, name);
            }
            else
            {
                throw new FormatException(label + ": unsupported place \"" + kind +
                    "\" — this vocabulary holds workspace, shelf, timeline, track \"id\", clip \"id\"");
            }
            SkipWs(rhs, ref i);
            if (i < rhs.Length)
            {
                string word = ReadWord(rhs, ref i);
                if (!string.Equals(word, "in", StringComparison.OrdinalIgnoreCase))
                    throw new FormatException(label + ": unexpected \"" + word + "\" after the place — only \"in <name>\" may follow");
                SkipWs(rhs, ref i);
                string parent = rhs.Substring(i).Trim();
                if (!IsName(parent))
                    throw new FormatException(label + ": \"in\" needs a binding name — got \"" + parent + "\"");
                b.Parent = parent;
                i = rhs.Length;
            }
            return b;
        }

        static void SkipWs(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static string ReadWord(string s, ref int i)
        {
            SkipWs(s, ref i);
            int start = i;
            while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '"') i++;
            return s.Substring(start, i - start);
        }

        static string ReadQuoted(string s, ref int i, string label, string name)
        {
            i++; // past the opening quote
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char ch = s[i];
                if (ch == '\\')
                {
                    if (i + 1 >= s.Length)
                        throw new FormatException(label + ": " + name + " ends inside an escape");
                    char e = s[i + 1];
                    if (e == '"') sb.Append('"');
                    else if (e == '\\') sb.Append('\\');
                    else if (e == 'n') sb.Append('\n');
                    else if (e == 'r') sb.Append('\r');
                    else if (e == 't') sb.Append('\t');
                    else throw new FormatException(label + ": " + name + " holds unknown escape \\" + e);
                    i += 2;
                }
                else if (ch == '"') { i++; return sb.ToString(); }
                else { sb.Append(ch); i++; }
            }
            throw new FormatException(label + ": " + name + " opens a quote it never closes");
        }

        public static string Definition(CutBinding b)
        {
            var sb = new StringBuilder();
            sb.Append(b.Name).Append(" = ").Append(b.Kind);
            if (b.Kind == "track" || b.Kind == "clip")
                sb.Append(' ').Append(QuoteId(b.TargetId));
            if (b.Parent != null && b.Parent.Length > 0)
                sb.Append(" in ").Append(b.Parent);
            return sb.ToString();
        }

        static string QuoteId(string s)
        {
            if (s == null) s = "";
            var sb = new StringBuilder();
            sb.Append('"');
            foreach (char ch in s)
            {
                if (ch == '\\') sb.Append("\\\\");
                else if (ch == '"') sb.Append("\\\"");
                else if (ch == '\n') sb.Append("\\n");
                else if (ch == '\r') sb.Append("\\r");
                else if (ch == '\t') sb.Append("\\t");
                else sb.Append(ch);
            }
            sb.Append('"');
            return sb.ToString();
        }

        // ---- semantic checks, included in CutModel.Validate ----

        public static List<CutCheck> Check(CutProject p)
        {
            var list = new List<CutCheck>();
            if (p == null) return list;
            CheckScope(p, p.GlobalWheres, null, "global", list);
            CheckScope(p, p.Wheres, p.GlobalWheres, "the cut block", list);
            CheckThere(p, p.Wheres, p.Where, "the cut block", "workspace", "", list);
            foreach (var a in p.Assets)
            {
                string label = "asset \"" + a.Id + "\"";
                CheckScope(p, a.Wheres, p.GlobalWheres, label, list);
                CheckThere(p, a.Wheres, a.Where, label, "shelf", "", list);
            }
            foreach (var t in p.Tracks)
            {
                string label = "track \"" + t.Id + "\"";
                CheckScope(p, t.Wheres, p.GlobalWheres, label, list);
                if (t.Where != null && t.Where.Length > 0)
                {
                    var b = Resolve(p, t.Wheres, t.Where);
                    if (b == null)
                        list.Add(new CutCheck("there:" + label, "unmet",
                            "there names \"" + t.Where + "\" but no where defines it"));
                    else if (!((b.Kind == "track" && b.TargetId == t.Id) || b.Kind == "timeline"))
                        list.Add(new CutCheck("there:" + label, "unmet",
                            "\"" + t.Where + "\" is " + Describe(b) + ", not this lane or the timeline"));
                }
            }
            foreach (var c in p.Clips)
            {
                string label = "clip \"" + c.Id + "\"";
                CheckScope(p, c.Wheres, p.GlobalWheres, label, list);
                if (c.Where != null && c.Where.Length > 0)
                {
                    var b = Resolve(p, c.Wheres, c.Where);
                    if (b == null)
                        list.Add(new CutCheck("there:" + label, "unmet",
                            "there names \"" + c.Where + "\" but no where defines it"));
                    else if (!((b.Kind == "clip" && b.TargetId == c.Id)
                        || (b.Kind == "track" && b.TargetId == c.TrackId)))
                        list.Add(new CutCheck("there:" + label, "unmet",
                            "\"" + c.Where + "\" is " + Describe(b) + ", not this clip or its own lane"));
                }
            }
            foreach (var pr in p.Promises)
            {
                string label = "promise \"" + pr.Name + "\"";
                CheckScope(p, pr.Wheres, p.GlobalWheres, label, list);
                CheckThere(p, pr.Wheres, pr.Where, label, "workspace", "", list);
            }
            return list;
        }

        static void CheckThere(CutProject p, List<CutBinding> locals, string where,
            string label, string wantKind, string wantId, List<CutCheck> list)
        {
            if (where == null || where.Length == 0) return;
            var b = Resolve(p, locals, where);
            if (b == null)
            {
                list.Add(new CutCheck("there:" + label, "unmet",
                    "there names \"" + where + "\" but no where defines it"));
                return;
            }
            if (b.Kind != wantKind || (wantId.Length > 0 && b.TargetId != wantId))
                list.Add(new CutCheck("there:" + label, "unmet",
                    "\"" + where + "\" is " + Describe(b) + ", but this block's place is the " + wantKind));
        }

        static void CheckScope(CutProject p, List<CutBinding> scope, List<CutBinding> globals,
            string label, List<CutCheck> list)
        {
            if (scope == null || scope.Count == 0) return;
            var seen = new Dictionary<string, bool>();
            foreach (var b in scope)
            {
                string name = "where:" + label + ":" + b.Name;
                if (!IsName(b.Name))
                { list.Add(new CutCheck("where:" + label, "unmet", "a binding without a proper name")); continue; }
                if (seen.ContainsKey(b.Name))
                { list.Add(new CutCheck(name, "unmet", "\"" + b.Name + "\" is defined twice in " + label)); continue; }
                seen[b.Name] = true;
                if (globals != null)
                    foreach (var g in globals)
                        if (g.Name == b.Name)
                            list.Add(new CutCheck(name, "unmet",
                                "\"" + b.Name + "\" in " + label + " shadows the global of the same name — no silent shadowing, rename one"));

                if (b.Kind == "workspace" || b.Kind == "shelf" || b.Kind == "timeline")
                {
                    if (b.TargetId != null && b.TargetId.Length > 0)
                        list.Add(new CutCheck(name, "unmet", b.Kind + " takes no id"));
                }
                else if (b.Kind == "track")
                {
                    if (CutModel.FindTrack(p, b.TargetId) == null)
                        list.Add(new CutCheck(name, "unmet",
                            "\"" + b.Name + "\" names lane \"" + b.TargetId + "\", which does not exist — definitions bind places, they never create them"));
                }
                else if (b.Kind == "clip")
                {
                    if (CutModel.FindClip(p, b.TargetId) == null)
                        list.Add(new CutCheck(name, "unmet",
                            "\"" + b.Name + "\" names clip \"" + b.TargetId + "\", which does not exist"));
                }
                else
                {
                    list.Add(new CutCheck(name, "unmet",
                        "unsupported place \"" + b.Kind + "\" — workspace, shelf, timeline, track, clip only"));
                    continue;
                }

                // parent: existence, cycles, containment
                if (b.Parent != null && b.Parent.Length > 0)
                {
                    var visited = new Dictionary<string, bool>();
                    visited[b.Name] = true;
                    var cur = b;
                    bool broken = false;
                    while (cur.Parent != null && cur.Parent.Length > 0 && !broken)
                    {
                        CutBinding parent = ResolveIn(scope, globals, cur.Parent);
                        if (parent == null)
                        {
                            list.Add(new CutCheck(name, "unmet",
                                "\"" + cur.Name + "\" sits in \"" + cur.Parent + "\", but no where defines it"));
                            broken = true;
                        }
                        else if (visited.ContainsKey(parent.Name))
                        {
                            list.Add(new CutCheck(name, "unmet",
                                "\"" + b.Name + "\" is caught in a parent cycle through \"" + parent.Name + "\""));
                            broken = true;
                        }
                        else
                        {
                            visited[parent.Name] = true;
                            if (cur == b) CheckContainment(p, b, parent, name, list);
                            cur = parent;
                        }
                    }
                }
            }
        }

        static CutBinding ResolveIn(List<CutBinding> scope, List<CutBinding> globals, string nm)
        {
            if (scope != null) foreach (var b in scope) if (b.Name == nm) return b;
            if (globals != null) foreach (var b in globals) if (b.Name == nm) return b;
            return null;
        }

        static void CheckContainment(CutProject p, CutBinding child, CutBinding parent,
            string checkName, List<CutCheck> list)
        {
            bool ok;
            if (child.Kind == "clip")
            {
                if (parent.Kind == "track")
                {
                    var clip = CutModel.FindClip(p, child.TargetId);
                    ok = clip != null && clip.TrackId == parent.TargetId;
                    if (!ok)
                        list.Add(new CutCheck(checkName, "unmet",
                            "\"" + child.Name + "\" claims clip \"" + child.TargetId + "\" sits in lane \"" +
                            parent.TargetId + "\", but it does not"));
                    return;
                }
                ok = parent.Kind == "timeline" || parent.Kind == "workspace";
            }
            else if (child.Kind == "track")
                ok = parent.Kind == "timeline" || parent.Kind == "workspace";
            else if (child.Kind == "shelf" || child.Kind == "timeline")
                ok = parent.Kind == "workspace";
            else // workspace
                ok = false;
            if (!ok)
                list.Add(new CutCheck(checkName, "unmet",
                    "a " + child.Kind + " cannot sit in " + Describe(parent)));
        }

        static string Describe(CutBinding b)
        {
            if (b.Kind == "track" || b.Kind == "clip")
                return b.Kind + " \"" + b.TargetId + "\"";
            return "the " + b.Kind;
        }

        // ---- edit guards (used by CutEdits; whole edit refused, input untouched) ----

        // Any surviving scope that still binds one of the removed clips.
        public static void GuardRemove(CutProject p, Dictionary<string, bool> removedIds)
        {
            GuardScope(p.GlobalWheres, "global", removedIds);
            GuardScope(p.Wheres, "the cut block", removedIds);
            foreach (var a in p.Assets) GuardScope(a.Wheres, "asset \"" + a.Id + "\"", removedIds);
            foreach (var t in p.Tracks) GuardScope(t.Wheres, "track \"" + t.Id + "\"", removedIds);
            foreach (var c in p.Clips)
                if (!removedIds.ContainsKey(c.Id))
                    GuardScope(c.Wheres, "clip \"" + c.Id + "\"", removedIds);
            foreach (var pr in p.Promises) GuardScope(pr.Wheres, "promise \"" + pr.Name + "\"", removedIds);
        }

        static void GuardScope(List<CutBinding> scope, string label, Dictionary<string, bool> removedIds)
        {
            if (scope == null) return;
            foreach (var b in scope)
                if (b.Kind == "clip" && removedIds.ContainsKey(b.TargetId))
                    throw new ArgumentException("remove: where \"" + b.Name + "\" (" + label +
                        ") still names clip \"" + b.TargetId + "\" — release the binding first");
        }

        // A lane change that would strand a binding or the clip's own place.
        public static void GuardMove(CutProject p, CutClip clip, string oldTrack, string newTrack)
        {
            if (oldTrack == newTrack) return;
            if (clip.Where != null && clip.Where.Length > 0)
            {
                var own = Resolve(p, clip.Wheres, clip.Where);
                if (own != null && own.Kind == "track" && own.TargetId == oldTrack)
                    throw new ArgumentException("move: clip \"" + clip.Id + "\" stands in \"" + clip.Where +
                        "\", lane \"" + oldTrack + "\" — rebind its place before moving it to another lane");
            }
            GuardMoveScope(p, p.GlobalWheres, null, "global", clip.Id, oldTrack);
            GuardMoveScope(p, p.Wheres, p.GlobalWheres, "the cut block", clip.Id, oldTrack);
            foreach (var a in p.Assets) GuardMoveScope(p, a.Wheres, p.GlobalWheres, "asset \"" + a.Id + "\"", clip.Id, oldTrack);
            foreach (var t in p.Tracks) GuardMoveScope(p, t.Wheres, p.GlobalWheres, "track \"" + t.Id + "\"", clip.Id, oldTrack);
            foreach (var c in p.Clips) GuardMoveScope(p, c.Wheres, p.GlobalWheres, "clip \"" + c.Id + "\"", clip.Id, oldTrack);
            foreach (var pr in p.Promises) GuardMoveScope(p, pr.Wheres, p.GlobalWheres, "promise \"" + pr.Name + "\"", clip.Id, oldTrack);
        }

        static void GuardMoveScope(CutProject p, List<CutBinding> scope, List<CutBinding> globals,
            string label, string clipId, string oldTrack)
        {
            if (scope == null) return;
            foreach (var b in scope)
            {
                if (b.Kind != "clip" || b.TargetId != clipId) continue;
                if (b.Parent == null || b.Parent.Length == 0) continue;
                var parent = ResolveIn(scope, globals, b.Parent);
                if (parent != null && parent.Kind == "track" && parent.TargetId == oldTrack)
                    throw new ArgumentException("move: where \"" + b.Name + "\" (" + label +
                        ") ties clip \"" + clipId + "\" to lane \"" + oldTrack +
                        "\" — release or rebind it before moving the clip to another lane");
            }
        }
    }
}
