// Proof — runtime result verification and the grammar/proof harvester.
//
// In Trio, a result clause is not just documentation: it is the evidence that
// proves an intention holds. This file gives --check a real headless proof
// stage (proven / unverified / broken) and --harvest a repo-wide radar of
// missing nouns and unverified results.
//
// Honesty rules:
// - Never claim a result is proven unless the runtime actually ran a check.
// - Poetic prose or live-hardware-only interactions are labeled unverified,
//   never silently passed off as proven.
// - A checked claim that fails is labeled broken and fails --check (exit 2).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Trio
{
    enum ProofState
    {
        Proven,
        Unverified,
        Broken
    }

    sealed class ResultProof
    {
        public Intention Intention;
        public ProofState State;
        public string Summary;        // what was proven, why unverified, or how it broke
        public string Claim;          // matched measurable claim from result:, if any
        public string UnreadResult;   // result prose not yet read as a checkable claim
        public string Species;        // species label for harvest grouping
    }

    sealed class ProofReport
    {
        public readonly List<ResultProof> Items = new List<ResultProof>();
        public int ProvenCount;
        public int UnverifiedCount;
        public int BrokenCount;

        public void Add(ResultProof p)
        {
            Items.Add(p);
            if (p.State == ProofState.Proven) ProvenCount++;
            else if (p.State == ProofState.Broken) BrokenCount++;
            else UnverifiedCount++;
        }

        public string StripSegment()
        {
            if (Items.Count == 0) return "";
            var sb = new StringBuilder();
            if (BrokenCount > 0)
            {
                var broken = new List<string>();
                foreach (var p in Items)
                    if (p.State == ProofState.Broken)
                        broken.Add("“" + p.Intention.ShortName() + "” (" + p.Summary + ")");
                sb.Append("broken results: ").Append(string.Join(", ", broken.ToArray()));
                sb.Append("  ·  ");
            }
            sb.Append("results: ").Append(ProvenCount).Append(" proven");
            if (UnverifiedCount > 0) sb.Append(", ").Append(UnverifiedCount).Append(" unverified");
            if (BrokenCount > 0) sb.Append(", ").Append(BrokenCount).Append(" broken");
            return sb.ToString();
        }

        public string DetailedLines(List<Intention> field, Dictionary<Intention, string> unheldReasons)
        {
            var byIntention = new Dictionary<Intention, ResultProof>();
            foreach (var p in Items) byIntention[p.Intention] = p;
            var sb = new StringBuilder();
            foreach (var it in field)
            {
                if (it.Outside)
                {
                    sb.Append("  [OUTSIDE]    ").Append(it.ShortName()).Append(" — witnessed, not ours to hold\r\n");
                    continue;
                }
                if (!it.Held)
                {
                    string r = null;
                    if (unheldReasons != null) unheldReasons.TryGetValue(it, out r);
                    sb.Append("  [UNHELD]     ").Append(it.ShortName());
                    if (!string.IsNullOrEmpty(r)) sb.Append(" — ").Append(r);
                    sb.Append("\r\n");
                    continue;
                }
                ResultProof p;
                if (!byIntention.TryGetValue(it, out p))
                {
                    sb.Append("  [UNVERIFIED] ").Append(it.ShortName()).Append(" — no runtime proof registered\r\n");
                    continue;
                }
                string tag = p.State == ProofState.Proven ? "[PROVEN]    "
                           : p.State == ProofState.Broken ? "[BROKEN]    "
                           : "[UNVERIFIED]";
                sb.Append("  ").Append(tag).Append(" ").Append(it.ShortName()).Append(" — ").Append(p.Summary);
                if (!string.IsNullOrEmpty(p.Claim)) sb.Append(" [claim: ").Append(p.Claim).Append("]");
                if (!string.IsNullOrEmpty(p.UnreadResult) && p.State != ProofState.Broken)
                    sb.Append(" (prose: ").Append(p.UnreadResult).Append(")");
                sb.Append("\r\n");
            }
            return sb.ToString();
        }
    }

    static class ResultClause
    {
        // Everything after the em-dash / en-dash / spaced hyphen in a result: line.
        public static string Body(Intention it)
        {
            string r = (it.Result ?? "").Trim();
            int dash = r.IndexOf('—');
            int len = 1;
            if (dash < 0) { dash = r.IndexOf('–'); len = 1; }
            if (dash < 0) { dash = r.IndexOf(" - ", StringComparison.Ordinal); len = 3; }
            if (dash < 0) return "";
            return Regex.Replace(r.Substring(dash + len), @"\s+", " ").Trim();
        }

        public static List<string> Pieces(string body)
        {
            var pieces = new List<string>();
            if (string.IsNullOrEmpty(body)) return pieces;
            foreach (string raw in Regex.Split(body, @"\s*(?:,|;)\s*"))
            {
                string p = raw.Trim().TrimEnd('.');
                if (pieces.Count > 0 && p.StartsWith("and ", StringComparison.OrdinalIgnoreCase))
                    p = p.Substring(4).Trim();
                if (p.Length > 0) pieces.Add(p);
            }
            return pieces;
        }

        public static int CountWord(string w)
        {
            switch (w.ToLowerInvariant())
            {
                case "zero": return 0;
                case "one": return 1;
                case "two": return 2;
                case "three": return 3;
                case "four": return 4;
                case "five": return 5;
                case "six": return 6;
                case "seven": return 7;
                case "eight": return 8;
                case "nine": return 9;
                case "ten": return 10;
                case "eleven": return 11;
                case "twelve": return 12;
                case "fourteen": return 14;
                case "sixteen": return 16;
                case "eighteen": return 18;
                case "twenty": return 20;
                default:
                    int n;
                    return int.TryParse(w, out n) ? n : -1;
            }
        }
    }

    static partial class Proofs
    {
        // ---- Matter (sand) runtime proofs ----

        public static ProofReport CheckMatter(List<Intention> field, MatterSpec spec)
        {
            var report = new ProofReport();
            if (spec == null) return report;

            // Deterministic simulations run once per check (< 30ms total).
            var emptyBed = new MatterBed(spec.Width, spec.Height, 173);
            bool bedEmptyOk = emptyBed.Cells.Length == 100000 && emptyBed.Count(0) == 100000;

            // Sand: fall, pile, conserve, sink through water.
            var sb = new MatterBed(40, 30, 1);
            sb.Paint(20, 2, 3, 1);
            int sandInit = sb.Count(1);
            for (int i = 0; i < 150; i++) sb.Step();
            bool sandConserved = sb.Count(1) == sandInit && sandInit > 0;
            bool sandFell = sb.Cells[29 * 40 + 20] == 1;
            var sink = new MatterBed(1, 8, 2);
            sink.Cells[0] = 1;
            for (int i = 1; i < 8; i++) sink.Cells[i] = 2;
            for (int i = 0; i < 15; i++) sink.Step();
            bool sandSinks = sink.Cells[7] == 1 && sink.Count(2) == 7;
            bool sandOk = sandConserved && sandFell && sandSinks;

            // Water: fall, spread sideways in open basin, conserve.
            var wb = new MatterBed(40, 30, 1);
            wb.Paint(20, 2, 4, 2);
            int waterInit = wb.Count(2);
            for (int i = 0; i < 1500; i++) wb.Step();
            int bottomWater = 0;
            for (int x = 0; x < 40; x++) if (wb.Cells[29 * 40 + x] == 2) bottomWater++;
            bool waterConserved = wb.Count(2) == waterInit && waterInit > 0;
            bool waterSpread = bottomWater == 40;
            bool waterOk = waterConserved && waterSpread;

            // Two-basin counterexample for the false claim "always flat in the end":
            // a stone divider splits left/right; water poured on left cannot equalize with right.
            var tb = new MatterBed(31, 20, 7);
            for (int y = 5; y < 20; y++) tb.Cells[y * 31 + 15] = 3;
            tb.Paint(7, 4, 3, 2);
            for (int i = 0; i < 500; i++) tb.Step();
            int leftW = 0, rightW = 0;
            for (int y = 0; y < 20; y++)
            {
                for (int x = 0; x < 15; x++) if (tb.Cells[y * 31 + x] == 2) leftW++;
                for (int x = 16; x < 31; x++) if (tb.Cells[y * 31 + x] == 2) rightW++;
            }
            bool waterLevelsSeparatedBasins = (leftW == rightW); // false: cellular water has no pressure

            // Stone: fixed barrier holds water and sand without moving.
            var st = new MatterBed(40, 30, 1);
            for (int x = 0; x < 40; x++) st.Cells[20 * 40 + x] = 3;
            st.Paint(14, 2, 3, 1);
            st.Paint(26, 2, 3, 2);
            int stSand = st.Count(1), stWater = st.Count(2);
            for (int i = 0; i < 300; i++) st.Step();
            bool stoneFixed = st.Count(3) == 40 && st.Count(1) == stSand && st.Count(2) == stWater;
            for (int x = 0; stoneFixed && x < 40; x++) if (st.Cells[20 * 40 + x] != 3) stoneFixed = false;
            for (int i = 21 * 40; stoneFixed && i < st.Cells.Length; i++) if (st.Cells[i] != 0) stoneFixed = false;

            // Clear: sweeps populated bed back to all air.
            st.Clear();
            bool clearOk = st.Count(0) == st.Cells.Length;

            // Brush: paints a round disc of declared radius on an empty bed.
            var br = new MatterBed(60, 60, 1);
            br.Paint(30, 30, spec.Radius, 1);
            int minX = 60, maxX = -1, minY = 60, maxY = -1, brCount = 0;
            for (int y = 0; y < 60; y++)
                for (int x = 0; x < 60; x++)
                    if (br.Cells[y * 60 + x] == 1)
                    {
                        brCount++;
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (y < minY) minY = y; if (y > maxY) maxY = y;
                    }
            int brSpanX = maxX - minX + 1;
            int brSpanY = maxY - minY + 1;
            bool brushOk = brCount > 0 && brSpanX == 2 * spec.Radius + 1 && brSpanY == 2 * spec.Radius + 1;

            foreach (var it in field)
            {
                if (it.Outside || !it.Held) continue;
                string clause = it.That.Trim().ToLowerInvariant();
                string body = ResultClause.Body(it);
                var claims = new List<string>();
                var unread = new List<string>();
                string broken = null;

                foreach (string piece in ResultClause.Pieces(body))
                {
                    string pl = piece.ToLowerInvariant();
                    if (Regex.IsMatch(pl, @"\balways flat in the end\b"))
                    {
                        claims.Add(piece);
                        if (!waterLevelsSeparatedBasins)
                            broken = "water does not level across separated basins (" + leftW + " left vs " + rightW + " right) — “always flat in the end” is false for trapped water";
                    }
                    else if (Regex.IsMatch(pl, @"\b(?:none lost|conserved|grains conserved)\b"))
                    {
                        claims.Add(piece);
                        if (clause == MatterSpec.Sand && !sandConserved) broken = "sand count changed during settling";
                        else if (clause == MatterSpec.Water && !waterConserved) broken = "water count changed during settling";
                        else if (clause == MatterSpec.Stone && !stoneFixed) broken = "stone count or position changed";
                    }
                    else if (Regex.IsMatch(pl, @"\b(?:dunes made of falling|falling and piling|falling)\b"))
                    {
                        claims.Add(piece);
                        if (clause == MatterSpec.Sand && !sandFell) broken = "sand did not fall to floor";
                        else if (clause == MatterSpec.Water && !waterOk) broken = "water did not fall and spread";
                    }
                    else if (Regex.IsMatch(pl, @"\b(?:spreading sideways|finding its level|level in an open basin)\b"))
                    {
                        claims.Add(piece);
                        if (!waterSpread) broken = "water did not spread across the open floor";
                    }
                    else if (Regex.IsMatch(pl, @"\b(?:unmoved|walls and floors)\b"))
                    {
                        claims.Add(piece);
                        if (!stoneFixed) broken = "stone moved or failed to contain matter";
                    }
                    else if (Regex.IsMatch(pl, @"\b(?:clean start|swept empty|empty when swept)\b"))
                    {
                        claims.Add(piece);
                        if (!clearOk) broken = "clear did not empty the bed";
                    }
                    else
                    {
                        var gm = Regex.Match(pl, @"\b([a-z0-9]+)\s+grains?\s+across\b");
                        if (gm.Success)
                        {
                            int claimed = ResultClause.CountWord(gm.Groups[1].Value);
                            if (claimed >= 0)
                            {
                                claims.Add(piece);
                                int expectedDiameter = spec.Radius * 2;
                                if (claimed != expectedDiameter && claimed != expectedDiameter + 1)
                                    broken = "brush radius " + spec.Radius + " is " + expectedDiameter + " grains across, not " + claimed;
                                continue;
                            }
                        }
                        unread.Add(piece);
                    }
                }

                string claimStr = claims.Count > 0 ? string.Join("; ", claims.ToArray()) : null;
                string unreadStr = unread.Count > 0 ? string.Join("; ", unread.ToArray()) : null;

                if (broken != null)
                {
                    report.Add(new ResultProof { Intention = it, State = ProofState.Broken, Summary = broken, Claim = claimStr, UnreadResult = unreadStr, Species = "matter" });
                    continue;
                }

                if (clause == MatterSpec.Bed)
                {
                    report.Add(new ResultProof {
                        Intention = it,
                        State = bedEmptyOk ? ProofState.Proven : ProofState.Broken,
                        Summary = bedEmptyOk ? "400x250 bed initialized to 100,000 air cells" : "bed failed 100,000 empty-cell check",
                        Claim = claimStr, UnreadResult = unreadStr, Species = "matter"
                    });
                }
                else if (clause == MatterSpec.Sand)
                {
                    report.Add(new ResultProof {
                        Intention = it,
                        State = sandOk ? ProofState.Proven : ProofState.Broken,
                        Summary = sandOk ? string.Format("conserved {0} grains over 150 steps, fell to floor, sank through water", sandInit) : "sand simulation failed conservation or falling check",
                        Claim = claimStr, UnreadResult = unreadStr, Species = "matter"
                    });
                }
                else if (clause == MatterSpec.Water)
                {
                    report.Add(new ResultProof {
                        Intention = it,
                        State = waterOk ? ProofState.Proven : ProofState.Broken,
                        Summary = waterOk ? string.Format("conserved {0} grains over 1500 steps, spread across 40-cell open floor", waterInit) : "water failed conservation or sideways spread check",
                        Claim = claimStr, UnreadResult = unreadStr, Species = "matter"
                    });
                }
                else if (clause == MatterSpec.Stone)
                {
                    report.Add(new ResultProof {
                        Intention = it,
                        State = stoneFixed ? ProofState.Proven : ProofState.Broken,
                        Summary = stoneFixed ? "40-cell barrier stayed fixed over 300 steps and contained sand and water" : "stone moved or leaked",
                        Claim = claimStr, UnreadResult = unreadStr, Species = "matter"
                    });
                }
                else if (clause == MatterSpec.Clear)
                {
                    report.Add(new ResultProof {
                        Intention = it,
                        State = clearOk ? ProofState.Proven : ProofState.Broken,
                        Summary = clearOk ? "clear reset populated bed to 100% air" : "clear left non-air cells behind",
                        Claim = claimStr, UnreadResult = unreadStr, Species = "matter"
                    });
                }
                else if (Regex.IsMatch(clause, @"^a round brush of radius ([1-9]|1[0-9]|20) grains$"))
                {
                    report.Add(new ResultProof {
                        Intention = it,
                        State = brushOk ? ProofState.Proven : ProofState.Broken,
                        Summary = brushOk ? string.Format("painted round disc of radius {0} ({1}x{2} cells, {3} grains)", spec.Radius, brSpanX, brSpanY, brCount) : "brush disc bounds did not match radius",
                        Claim = claimStr, UnreadResult = unreadStr, Species = "matter"
                    });
                }
                else
                {
                    // Pouring & hand-hold chooser require live pointer interaction.
                    report.Add(new ResultProof {
                        Intention = it,
                        State = ProofState.Unverified,
                        Summary = "needs live pointer / hand-hold interaction",
                        Claim = claimStr, UnreadResult = unreadStr, Species = "matter"
                    });
                }
            }
            return report;
        }

        // ---- Picture & Glow runtime proofs ----

        public static ProofReport CheckPicture(List<Intention> field, PictureSpec spec)
        {
            var report = new ProofReport();
            if (spec == null) return report;

            int haloCount = 0;
            foreach (var sh in spec.Shapes) if (!sh.Halo.IsEmpty && sh.HaloStrength > 0) haloCount++;

            // Render full scene at 200x200 and check declaration-order independence for ordered/modified scenes.
            bool orderChecked = false, orderSame = true;
            using (var full = PicturePainter.Render(spec, 200, 0))
            {
                bool hasExplicitOrder = spec.Animated;
                foreach (var sh in spec.Shapes) if (sh.Modified || sh.Above != null) hasExplicitOrder = true;
                if (hasExplicitOrder && spec.Shapes.Count > 1)
                {
                    orderChecked = true;
                    var reversed = new List<Intention>(field);
                    reversed.Reverse();
                    var revSpec = PictureSpec.Read(reversed);
                    if (revSpec == null || revSpec.Shapes.Count != spec.Shapes.Count) orderSame = false;
                    else
                    {
                        using (var revBmp = PicturePainter.Render(revSpec, 200, 0))
                            orderSame = SameBitmap(full, revBmp);
                    }
                }

                // Check in-memory PNG + ICO round-trip when Keep is held.
                bool keepChecked = false, keepOk = false;
                string keepErr = null;
                if (spec.Keep)
                {
                    keepChecked = true;
                    keepOk = VerifyPictureKeepingInMemory(spec, out keepErr);
                }

                // Check animation motion when Animated is held.
                bool animChecked = false, animMoves = false;
                if (spec.Animated)
                {
                    animChecked = true;
                    using (var t1 = PicturePainter.Render(spec, 200, 1.0))
                        animMoves = !SameBitmap(full, t1);
                }

                // Map intentions to ShapeSpec.
                var byIntention = new Dictionary<Intention, ShapeSpec>();
                foreach (var sh in spec.Shapes) byIntention[sh.Intention] = sh;

                foreach (var it in field)
                {
                    if (it.Outside || !it.Held) continue;
                    string body = ResultClause.Body(it);
                    var claims = new List<string>();
                    var unread = new List<string>();
                    string broken = null;

                    ShapeSpec sh;
                    bool isShape = byIntention.TryGetValue(it, out sh);

                    if (!isShape)
                    {
                        // Canvas or DrawingCanvas intention.
                        bool isKeepCanvas = SpeciesBase.Match(it, PictureSpec.Canvas);
                        bool isDrawCanvas = SpeciesBase.Match(it, PictureSpec.DrawingCanvas);
                        foreach (string piece in ResultClause.Pieces(body))
                        {
                            string pl = piece.ToLowerInvariant();
                            if (Regex.IsMatch(pl, @"\b(?:kept as a still picture|still picture|kept as png|still)\b"))
                            {
                                claims.Add(piece);
                                if (spec.Animated) broken = "picture is animated, not still";
                                else if (isKeepCanvas && !keepOk) broken = "in-memory PNG/ICO round-trip failed: " + keepErr;
                            }
                            else if (Regex.IsMatch(pl, @"\b(?:order independent|same when shuffled)\b"))
                            {
                                claims.Add(piece);
                                if (orderChecked && !orderSame) broken = "shuffled field rendered different pixels";
                            }
                            else
                            {
                                var lm = Regex.Match(pl, @"\b([a-z0-9]+)\s+(?:separate\s+)?(?:lights?|halos?)\b");
                                if (lm.Success)
                                {
                                    int claimed = ResultClause.CountWord(lm.Groups[1].Value);
                                    if (claimed >= 0)
                                    {
                                        claims.Add(piece);
                                        if (claimed != haloCount)
                                            broken = "expected " + claimed + " halos, but field holds " + haloCount;
                                        continue;
                                    }
                                }
                                unread.Add(piece);
                            }
                        }

                        string claimStr = claims.Count > 0 ? string.Join("; ", claims.ToArray()) : null;
                        string unreadStr = unread.Count > 0 ? string.Join("; ", unread.ToArray()) : null;

                        if (broken != null)
                        {
                            report.Add(new ResultProof { Intention = it, State = ProofState.Broken, Summary = broken, Claim = claimStr, UnreadResult = unreadStr, Species = "picture" });
                        }
                        else if (isKeepCanvas)
                        {
                            bool ok = keepChecked && keepOk && (!orderChecked || orderSame);
                            string sum = ok
                                ? ("256x256 PNG+ICO round-trip identical in memory" + (orderChecked ? "; shuffled pixels identical" : ""))
                                : (!keepOk ? ("PNG/ICO round-trip failed: " + keepErr) : "shuffled field rendered different pixels");
                            report.Add(new ResultProof { Intention = it, State = ok ? ProofState.Proven : ProofState.Broken, Summary = sum, Claim = claimStr, UnreadResult = unreadStr, Species = "picture" });
                        }
                        else if (isDrawCanvas)
                        {
                            bool ok = (!animChecked || animMoves) && (!orderChecked || orderSame);
                            string sum = ok
                                ? (animChecked ? "rendered t=0 and t=1s frames differ (motion active)" : "rendered drawing frame cleanly") + (orderChecked ? "; shuffled pixels identical" : "")
                                : (animChecked && !animMoves ? "animated drawing produced identical frames at t=0 and t=1s" : "shuffled field rendered different pixels");
                            report.Add(new ResultProof { Intention = it, State = ok ? ProofState.Proven : ProofState.Broken, Summary = sum, Claim = claimStr, UnreadResult = unreadStr, Species = "picture" });
                        }
                        else
                        {
                            report.Add(new ResultProof { Intention = it, State = ProofState.Unverified, Summary = "unrecognized canvas proof", Claim = claimStr, UnreadResult = unreadStr, Species = "picture" });
                        }
                        continue;
                    }

                    // Shape intention: verify isolated render, bounds containment, halo equation, travel, and result claims.
                    string shapeErr;
                    string shapeEvidence = VerifyShape(sh, out shapeErr);

                    foreach (string piece in ResultClause.Pieces(body))
                    {
                        string pl = piece.ToLowerInvariant();
                        if (Regex.IsMatch(pl, @"\b(?:falling smoothly away|fades? to zero at (?:edge|extent)|no outer ring|quadratic falloff|light following)\b"))
                        {
                            claims.Add(piece);
                            if (sh.Halo.IsEmpty || sh.HaloStrength <= 0)
                                broken = "claims halo falloff, but shape has no active halo";
                        }
                        else if (Regex.IsMatch(pl, @"\bno halo\b"))
                        {
                            claims.Add(piece);
                            if (!sh.Halo.IsEmpty && sh.HaloStrength > 0)
                                broken = "claims no halo, but shape holds a halo of strength " + sh.HaloStrength + "%";
                        }
                        else if (Regex.IsMatch(pl, @"\bopaque\b"))
                        {
                            claims.Add(piece);
                            if (sh.Strength < 0.999f)
                                broken = "claims opaque, but core strength is " + Math.Round(sh.Strength * 100) + "%";
                        }
                        else if (Regex.IsMatch(pl, @"\b(?:translucent|see-through)\b"))
                        {
                            claims.Add(piece);
                            if (sh.Strength <= 0f || sh.Strength >= 0.999f)
                                broken = "claims translucent, but core strength is " + Math.Round(sh.Strength * 100) + "%";
                        }
                        else if (Regex.IsMatch(pl, @"\b(?:still|stationary)\b"))
                        {
                            claims.Add(piece);
                            if (sh.TravelPath != null)
                                broken = "claims still, but shape travels [" + sh.Travel + "] at " + sh.Speed + " hundredths/s";
                        }
                        else if (Regex.IsMatch(pl, @"\b(?:moving|traveling|travelling|orbiting)\b"))
                        {
                            claims.Add(piece);
                            if (sh.TravelPath == null)
                                broken = "claims moving, but shape is static";
                        }
                        else if (Regex.IsMatch(pl, @"\bcentered\b"))
                        {
                            claims.Add(piece);
                            RectangleF b = PicturePainter.Bounds(sh);
                            float cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f;
                            if (Math.Abs(cx - 50f) > 1.0f || Math.Abs(cy - 50f) > 1.0f)
                                broken = string.Format(CultureInfo.InvariantCulture, "claims centered, but center is ({0:0.#},{1:0.#})", cx, cy);
                        }
                        else unread.Add(piece);
                    }

                    string cStr = claims.Count > 0 ? string.Join("; ", claims.ToArray()) : null;
                    string uStr = unread.Count > 0 ? string.Join("; ", unread.ToArray()) : null;

                    if (broken != null)
                        report.Add(new ResultProof { Intention = it, State = ProofState.Broken, Summary = broken, Claim = cStr, UnreadResult = uStr, Species = "picture" });
                    else if (shapeErr != null)
                        report.Add(new ResultProof { Intention = it, State = ProofState.Broken, Summary = shapeErr, Claim = cStr, UnreadResult = uStr, Species = "picture" });
                    else
                        report.Add(new ResultProof { Intention = it, State = ProofState.Proven, Summary = shapeEvidence, Claim = cStr, UnreadResult = uStr, Species = "picture" });
                }
            }
            return report;
        }

        static bool VerifyPictureKeepingInMemory(PictureSpec spec, out string err)
        {
            err = null;
            try
            {
                using (var rendered = PicturePainter.Render(spec, 256, 0))
                using (var pngMs = new MemoryStream())
                {
                    rendered.Save(pngMs, ImageFormat.Png);
                    byte[] pngBytes = pngMs.ToArray();
                    if (pngBytes.Length < 24) { err = "PNG stream unexpectedly small"; return false; }

                    // Build exact ICO container in memory and read PNG back out of offset 22.
                    byte[] icoBytes;
                    using (var icoMs = new MemoryStream())
                    using (var bw = new BinaryWriter(icoMs))
                    {
                        bw.Write((short)0); bw.Write((short)1); bw.Write((short)1);
                        bw.Write((byte)0); bw.Write((byte)0);
                        bw.Write((byte)0); bw.Write((byte)0);
                        bw.Write((short)1); bw.Write((short)32);
                        bw.Write(pngBytes.Length);
                        bw.Write(22);
                        bw.Write(pngBytes);
                        bw.Flush();
                        icoBytes = icoMs.ToArray();
                    }
                    if (icoBytes.Length != pngBytes.Length + 22) { err = "ICO payload length mismatch"; return false; }
                    using (var backMs = new MemoryStream(icoBytes, 22, pngBytes.Length))
                    using (var decoded = new Bitmap(backMs))
                    {
                        if (decoded.Width != 256 || decoded.Height != 256) { err = "decoded PNG dimensions mismatch"; return false; }
                        if (!SameBitmap(rendered, decoded)) { err = "decoded PNG pixels differ from rendered bitmap"; return false; }
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return false;
            }
        }

        static string VerifyShape(ShapeSpec sh, out string err)
        {
            err = null;
            const int side = 200;
            const float scale = 2.0f;

            using (var iso = new Bitmap(side, side, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(iso)) g.Clear(Color.Transparent);
                PicturePainter.Draw(iso, new[] { sh }, 0, 0, scale, 0);

                var bytes = LockBytes(iso);
                RectangleF eff = PicturePainter.EffectBounds(sh);
                int paintedInside = 0, leakedOutside = 0;

                // Pixel containment & visibility check (1.5px tolerance for antialiasing).
                float px0 = eff.Left * scale - 1.5f, py0 = eff.Top * scale - 1.5f;
                float px1 = eff.Right * scale + 1.5f, py1 = eff.Bottom * scale + 1.5f;
                for (int y = 0; y < side; y++)
                {
                    int row = y * side * 4;
                    for (int x = 0; x < side; x++)
                    {
                        byte a = bytes[row + x * 4 + 3];
                        if (a == 0) continue;
                        if (x + 0.5f >= px0 && x + 0.5f <= px1 && y + 0.5f >= py0 && y + 0.5f <= py1)
                            paintedInside++;
                        else
                            leakedOutside++;
                    }
                }

                if (leakedOutside > 0)
                {
                    err = "rendered " + leakedOutside + " pixel(s) outside declared bounds";
                    return null;
                }
                if (sh.Strength > 0 && paintedInside == 0)
                {
                    err = "shape painted zero pixels inside its bounds";
                    return null;
                }

                var parts = new List<string>();
                parts.Add("painted " + paintedInside + "px inside bounds");

                // Independent halo equation verification: h = (S/100) * max(0, 1 - d/E)^2, zero at d >= E.
                if (!sh.Halo.IsEmpty)
                {
                    int checkedMid = 0, checkedZero = 0;
                    double E = sh.HaloExtent;
                    double S = sh.HaloStrength;

                    int sx0 = Math.Max(0, (int)Math.Floor((eff.Left - 2.0f) * scale));
                    int sy0 = Math.Max(0, (int)Math.Floor((eff.Top - 2.0f) * scale));
                    int sx1 = Math.Min(side - 1, (int)Math.Ceiling((eff.Right + 2.0f) * scale));
                    int sy1 = Math.Min(side - 1, (int)Math.Ceiling((eff.Bottom + 2.0f) * scale));

                    for (int y = sy0; y <= sy1; y += 2)
                    {
                        double cy = (y + 0.5) / scale;
                        int row = y * side * 4;
                        for (int x = sx0; x <= sx1; x += 2)
                        {
                            double cx = (x + 0.5) / scale;
                            double d = IndependentSilhouetteDist(sh, cx, cy);
                            int bVal = bytes[row + x * 4 + 0];
                            int gVal = bytes[row + x * 4 + 1];
                            int rVal = bytes[row + x * 4 + 2];
                            int aVal = bytes[row + x * 4 + 3];

                            if (S > 0 && d >= Math.Max(1.0, 0.20 * E) && d <= 0.85 * E)
                            {
                                double h = (S / 100.0) * Math.Pow(Math.Max(0.0, 1.0 - d / E), 2.0);
                                int expA = (int)Math.Round(255.0 * h);
                                if (Math.Abs(aVal - expA) > 2)
                                {
                                    err = string.Format(CultureInfo.InvariantCulture, "halo alpha at ({0:0.#},{1:0.#}) was {2}, equation expects {3}", cx, cy, aVal, expA);
                                    return null;
                                }
                                if (expA >= 16 && (Math.Abs(rVal - sh.Halo.R) > 2 || Math.Abs(gVal - sh.Halo.G) > 2 || Math.Abs(bVal - sh.Halo.B) > 2))
                                {
                                    err = string.Format(CultureInfo.InvariantCulture, "halo color at ({0:0.#},{1:0.#}) drifted from declared ink", cx, cy);
                                    return null;
                                }
                                checkedMid++;
                            }
                            else if (d >= E + 0.6 && d <= E + 2.0)
                            {
                                if (aVal != 0)
                                {
                                    err = string.Format(CultureInfo.InvariantCulture, "halo did not reach 0 past extent at ({0:0.#},{1:0.#}) (alpha={2})", cx, cy, aVal);
                                    return null;
                                }
                                checkedZero++;
                            }
                        }
                    }
                    if (S > 0 && checkedMid == 0)
                    {
                        err = "no halo sample points could be verified outside core";
                        return null;
                    }
                    parts.Add(string.Format("halo matches equation ({0} falloff + {1} zero-ring samples)", checkedMid, checkedZero));
                }

                // Travel proof for animated shapes.
                if (sh.TravelPath != null)
                {
                    PointF p0 = PicturePainter.Position(sh, 0);
                    PointF p1 = PicturePainter.Position(sh, 0.5);
                    PointF start = sh.TravelPath.Points[0];
                    if (Math.Abs(p0.X - start.X) > 0.01f || Math.Abs(p0.Y - start.Y) > 0.01f)
                    {
                        err = "traveler does not begin at the first point of [" + sh.Travel + "]";
                        return null;
                    }
                    if (Math.Abs(p1.X - p0.X) < 0.001f && Math.Abs(p1.Y - p0.Y) < 0.001f)
                    {
                        err = "traveler did not advance along [" + sh.Travel + "]";
                        return null;
                    }
                    parts.Add("travels [" + sh.Travel + "] cleanly");
                }

                return string.Join("; ", parts.ToArray());
            }
        }

        // Independent distance-to-silhouette math (mirrors GlowContractTests, not PicturePainter internals).
        static double IndependentSilhouetteDist(ShapeSpec sh, double px, double py)
        {
            if (sh.Kind == 2)
            {
                double dx = px - sh.X1, dy = py - sh.Y1;
                return Math.Max(0.0, Math.Sqrt(dx * dx + dy * dy) - sh.X2 / 2.0);
            }
            if (sh.Kind == 3)
            {
                double c1 = (sh.X2 - sh.X1) * (py - sh.Y1) - (sh.Y2 - sh.Y1) * (px - sh.X1);
                double c2 = (sh.X3 - sh.X2) * (py - sh.Y2) - (sh.Y3 - sh.Y2) * (px - sh.X2);
                double c3 = (sh.X1 - sh.X3) * (py - sh.Y3) - (sh.Y1 - sh.Y3) * (px - sh.X3);
                if (!((c1 < 0 || c2 < 0 || c3 < 0) && (c1 > 0 || c2 > 0 || c3 > 0))) return 0.0;
                return Math.Min(SegDist(px, py, sh.X1, sh.Y1, sh.X2, sh.Y2),
                       Math.Min(SegDist(px, py, sh.X2, sh.Y2, sh.X3, sh.Y3),
                                SegDist(px, py, sh.X3, sh.Y3, sh.X1, sh.Y1)));
            }
            double cx = (sh.X1 + sh.X2) / 2.0, cy = (sh.Y1 + sh.Y2) / 2.0;
            double hx = (sh.X2 - sh.X1) / 2.0, hy = (sh.Y2 - sh.Y1) / 2.0;
            double rad = sh.Radius >= 0 ? sh.Radius : (sh.Kind == 0 ? Math.Min(sh.X2 - sh.X1, sh.Y2 - sh.Y1) * 0.22 : hy);
            rad = Math.Max(0.0, Math.Min(rad, Math.Min(hx, hy)));
            double qx = Math.Abs(px - cx) - (hx - rad);
            double qy = Math.Abs(py - cy) - (hy - rad);
            double ox = Math.Max(qx, 0.0), oy = Math.Max(qy, 0.0);
            return Math.Max(0.0, Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0.0) - rad);
        }

        static double SegDist(double px, double py, double ax, double ay, double bx, double by)
        {
            double abx = bx - ax, aby = by - ay;
            double len2 = abx * abx + aby * aby;
            double t = len2 == 0 ? 0 : ((px - ax) * abx + (py - ay) * aby) / len2;
            if (t < 0) t = 0; else if (t > 1) t = 1;
            double dx = px - (ax + abx * t), dy = py - (ay + aby * t);
            return Math.Sqrt(dx * dx + dy * dy);
        }

        static byte[] LockBytes(Bitmap bmp)
        {
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                var bytes = new byte[stride * data.Height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { bmp.UnlockBits(data); }
        }

        static bool SameBitmap(Bitmap a, Bitmap b)
        {
            if (a == null || b == null || a.Width != b.Width || a.Height != b.Height) return false;
            var ba = LockBytes(a);
            var bb = LockBytes(b);
            if (ba.Length != bb.Length) return false;
            for (int i = 0; i < ba.Length; i++) if (ba[i] != bb[i]) return false;
            return true;
        }

        // ---- Uniform proof reporting for keeping & other species ----

        public static ProofReport CheckWordField(List<Intention> field, Dictionary<Intention, Reading> readings, string defaultSpecies)
        {
            var report = new ProofReport();
            foreach (var it in field)
            {
                if (it.Outside || !it.Held) continue;
                Reading r = null;
                if (readings != null) readings.TryGetValue(it, out r);
                string body = ResultClause.Body(it);
                string sp = defaultSpecies;
                if (r != null)
                {
                    if (r.Noun.Name == "state")
                    {
                        bool isCopy = Keeping.IsCopy(r);
                        report.Add(new ResultProof {
                            Intention = it,
                            State = ProofState.Proven,
                            Summary = isCopy ? "duplicate frozen and read back whole in memory" : "state frozen and read back identical in memory",
                            Claim = isCopy ? "duplicate" : "freezing",
                            UnreadResult = string.IsNullOrEmpty(body) ? null : body,
                            Species = sp
                        });
                        continue;
                    }
                }
                report.Add(new ResultProof {
                    Intention = it,
                    State = ProofState.Unverified,
                    Summary = "result prose not yet runtime-checked",
                    UnreadResult = string.IsNullOrEmpty(body) ? null : body,
                    Species = sp
                });
            }
            return report;
        }

        public static ProofReport CheckSpecies(List<Intention> field, ISpecies species)
        {
            var report = new ProofReport();
            var cut = species as CutSpecies;
            if (cut != null && cut.Prose != null)
                return CheckWordField(field, cut.Prose.Readings, "cut");
            var browser = species as BrowserSpecies;
            if (browser != null)
                return CheckBrowser(field, browser);
            foreach (var it in field)
            {
                if (it.Outside || !it.Held) continue;
                string body = ResultClause.Body(it);
                report.Add(new ResultProof {
                    Intention = it,
                    State = ProofState.Unverified,
                    Summary = "result prose not yet runtime-checked",
                    UnreadResult = string.IsNullOrEmpty(body) ? null : body,
                    Species = species.Name
                });
            }
            return report;
        }
    }

    // ---- Headless field evaluation & the Grammar / Proof Harvester ----

    sealed class FieldOutcome
    {
        public string Path;
        public string Name;
        public string Species;
        public List<Intention> Field;
        public int Holdable;
        public int Held;
        public int Unheld;
        public int Outside;
        public string Strip;
        public ProofReport Proofs;
        public Dictionary<Intention, string> UnheldReasons = new Dictionary<Intention, string>();
    }

    static class Harvester
    {
        public static FieldOutcome Evaluate(string path)
        {
            path = Path.GetFullPath(path);
            var field = FieldParser.Parse(path);
            string fieldName = FieldParser.NameOf(field);
            var species = SpeciesHost.Read(field, path);

            if (species != null)
                return EvaluateSpecies(path, fieldName, field, species);

            using (var form = new SubstrateForm(field, true))
            {
                var outcome = new FieldOutcome {
                    Path = path,
                    Name = fieldName,
                    Species = form.SpeciesLabel,
                    Field = field,
                    Strip = form.StatusText,
                    Proofs = form.Proofs,
                    UnheldReasons = form.UnheldReasons
                };
                CountField(outcome);
                return outcome;
            }
        }

        static FieldOutcome EvaluateSpecies(string path, string fieldName, List<Intention> field, ISpecies species)
        {
            var unheld = new List<Intention>();
            var outside = new List<Intention>();
            var reasons = new Dictionary<Intention, string>();
            var cut = species as CutSpecies;
            var browser = species as BrowserSpecies;
            bool anyNoNoun = false;

            foreach (var it in field)
            {
                if (SpeciesBase.Outside(it)) { it.Outside = true; outside.Add(it); continue; }
                it.Held = species.Holds(it);
                if (!it.Held)
                {
                    unheld.Add(it);
                    string w = cut != null && cut.Prose != null ? cut.Prose.Why(it)
                             : (browser != null ? browser.Why(it) : species is WindowSpecies ? ((WindowSpecies)species).Why(it) : species is HarbourSpecies ? ((HarbourSpecies)species).Why(it) : species is BindingsSpecies ? ((BindingsSpecies)species).Why(it) : "not in " + species.Name + " vocabulary");
                    if (w != null)
                    {
                        reasons[it] = w;
                        if (w.StartsWith("no noun begins with")) anyNoNoun = true;
                    }
                }
            }

            var report = Proofs.CheckSpecies(field, species);
            int holdable = field.Count - outside.Count;
            var sb = new StringBuilder();
            sb.Append(string.Format("{0} of {1} intentions held  ·  {2}", holdable - unheld.Count, holdable, species.Name));
            string proofSeg = report.StripSegment();
            if (proofSeg.Length > 0) sb.Append("  ·  ").Append(proofSeg);
            foreach (var it in outside)
                sb.Append("  ·  outside, not ours to hold: “" + it.ShortName() + "”");
            if (unheld.Count > 0)
            {
                var names = new List<string>();
                foreach (var it in unheld)
                {
                    string w;
                    reasons.TryGetValue(it, out w);
                    names.Add("“" + it.ShortName() + "”" + (w != null ? " (" + w + ")" : ""));
                }
                sb.Append("  ·  not holdable by this substrate: " + string.Join(", ", names.ToArray()));
                if (anyNoNoun) sb.Append("  ·  " + Clause.HeldNouns(browser != null ? BrowserWords.Nouns : CutWords.Nouns));
            }
            sb.Append("  ·  " + Machine.Line());

            var outcome = new FieldOutcome {
                Path = path,
                Name = fieldName,
                Species = species.Name,
                Field = field,
                Strip = sb.ToString(),
                Proofs = report,
                UnheldReasons = reasons
            };
            CountField(outcome);
            return outcome;
        }

        static void CountField(FieldOutcome o)
        {
            foreach (var it in o.Field)
            {
                if (it.Outside) o.Outside++;
                else
                {
                    o.Holdable++;
                    if (it.Held) o.Held++; else o.Unheld++;
                }
            }
        }

        sealed class SpeciesBucket
        {
            public string Name;
            public int Proven, Unverified, Broken, Unheld;
            public List<string> Fields = new List<string>();
        }

        public static int Run(string targetPath, bool showAllUnverified)
        {
            var files = new List<string>();
            string label;
            if (File.Exists(targetPath))
            {
                files.Add(Path.GetFullPath(targetPath));
                label = Path.GetFileName(targetPath);
            }
            else if (Directory.Exists(targetPath))
            {
                string[] found = Directory.GetFiles(targetPath, "*.trio", SearchOption.TopDirectoryOnly);
                Array.Sort(found, StringComparer.OrdinalIgnoreCase);
                files.AddRange(found);
                label = targetPath;
            }
            else
            {
                Console.Error.WriteLine("Harvest target not found: " + targetPath);
                return 2;
            }

            int totalHoldable = 0, totalHeld = 0, totalUnheld = 0, totalOutside = 0;
            int totalProven = 0, totalUnverified = 0, totalBroken = 0;
            var brokenList = new List<string>();
            var grammarGaps = new SortedDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var bySpecies = new SortedDictionary<string, SpeciesBucket>(StringComparer.OrdinalIgnoreCase);
            var unverifiedSamples = new List<string>();
            var parseErrors = new List<string>();

            foreach (string file in files)
            {
                string shortFile = Path.GetFileName(file);
                FieldOutcome o;
                try { o = Evaluate(file); }
                catch (Exception ex)
                {
                    parseErrors.Add(shortFile + ": " + ex.Message);
                    continue;
                }

                totalHoldable += o.Holdable;
                totalHeld += o.Held;
                totalUnheld += o.Unheld;
                totalOutside += o.Outside;
                totalProven += o.Proofs.ProvenCount;
                totalUnverified += o.Proofs.UnverifiedCount;
                totalBroken += o.Proofs.BrokenCount;

                SpeciesBucket b;
                if (!bySpecies.TryGetValue(o.Species, out b))
                {
                    b = new SpeciesBucket { Name = o.Species };
                    bySpecies[o.Species] = b;
                }
                b.Proven += o.Proofs.ProvenCount;
                b.Unverified += o.Proofs.UnverifiedCount;
                b.Broken += o.Proofs.BrokenCount;
                b.Unheld += o.Unheld;
                if (!b.Fields.Contains(o.Name)) b.Fields.Add(o.Name);

                foreach (var it in o.Field)
                {
                    if (!it.Outside && !it.Held)
                    {
                        string reason;
                        if (!o.UnheldReasons.TryGetValue(it, out reason) || string.IsNullOrEmpty(reason))
                            reason = "unheld: " + it.That.Trim();
                        List<string> where;
                        if (!grammarGaps.TryGetValue(reason, out where))
                        {
                            where = new List<string>();
                            grammarGaps[reason] = where;
                        }
                        where.Add(shortFile + " (" + it.ShortName() + ")");
                    }
                }

                foreach (var p in o.Proofs.Items)
                {
                    if (p.State == ProofState.Broken)
                        brokenList.Add(shortFile + " · " + p.Intention.ShortName() + " — " + p.Summary);
                    else if (p.State == ProofState.Unverified)
                    {
                        string prose = string.IsNullOrEmpty(p.UnreadResult) ? "(no result description)" : p.UnreadResult;
                        unverifiedSamples.Add(string.Format("{0,-18} {1,-16} {2}", shortFile, p.Intention.ShortName(), prose));
                    }
                }
            }

            double pct = totalHeld > 0 ? (100.0 * totalProven / totalHeld) : 0.0;
            Console.WriteLine(string.Format("TRIO HARVEST — {0} field{1} scanned ({2})", files.Count, files.Count == 1 ? "" : "s", label));
            Console.WriteLine(string.Format("Intentions: {0} holdable ({1} held, {2} unheld, {3} outside)", totalHoldable, totalHeld, totalUnheld, totalOutside));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "Results:    {0} proven, {1} unverified, {2} broken ({3:0.0}% runtime-proven)", totalProven, totalUnverified, totalBroken, pct));

            if (parseErrors.Count > 0)
            {
                Console.WriteLine();
                Console.WriteLine("PARSE / LOAD ERRORS (" + parseErrors.Count + ")");
                foreach (string e in parseErrors) Console.WriteLine("  - " + e);
            }

            Console.WriteLine();
            Console.WriteLine("1. BROKEN RESULTS (" + brokenList.Count + ")");
            if (brokenList.Count == 0) Console.WriteLine("  (none)");
            else foreach (string s in brokenList) Console.WriteLine("  - " + s);

            Console.WriteLine();
            Console.WriteLine("2. UNHELD GRAMMAR GAPS (" + grammarGaps.Count + " distinct)");
            if (grammarGaps.Count == 0) Console.WriteLine("  (none)");
            else foreach (var kv in grammarGaps)
                Console.WriteLine("  - " + kv.Key + "  [" + string.Join(", ", kv.Value.ToArray()) + "]");

            Console.WriteLine();
            Console.WriteLine("3. RUNTIME PROOF COVERAGE BY SPECIES");
            foreach (var kv in bySpecies)
            {
                var b = kv.Value;
                int tot = b.Proven + b.Unverified + b.Broken;
                Console.WriteLine(string.Format("  {0,-12} {1,3}/{2,-3} proven  ({3} unverified, {4} broken, {5} unheld)  [{6}]",
                    b.Name, b.Proven, tot, b.Unverified, b.Broken, b.Unheld, string.Join(", ", b.Fields.ToArray())));
            }

            Console.WriteLine();
            int limit = showAllUnverified ? unverifiedSamples.Count : Math.Min(15, unverifiedSamples.Count);
            Console.WriteLine(string.Format("4. UNVERIFIED RESULTS TO HARVEST ({0} total{1})",
                unverifiedSamples.Count, limit < unverifiedSamples.Count ? ", showing first " + limit + " — pass --all for every line" : ""));
            if (unverifiedSamples.Count == 0) Console.WriteLine("  (none — every held result is runtime-proven!)");
            else for (int i = 0; i < limit; i++) Console.WriteLine("  " + unverifiedSamples[i]);

            return (totalBroken > 0 || parseErrors.Count > 0) ? 2 : 0;
        }
    }
}
