using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Signals;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Joins two generated conveyors where they meet — one service for <c>simulean_connect</c> and the editor's connect
    /// gesture. Its conveyors are Length-Limited Lanes drawn by their own bed (a straight or shaped
    /// <see cref="UnityRollerConveyor"/>: one lane) and Transfers (<see cref="UnityTransfer"/>).
    /// A joint is planned from the conveyors' ends before anything changes (<see cref="Plan"/>, refused whole with the reason)
    /// and applied in the caller's undo group (<see cref="Joint.Apply"/>):
    /// <list type="bullet">
    /// <item>in line (headings within <see cref="InLineHeading"/>, side offset within <see cref="InLineOffset"/>): a plain
    /// hand-over — the gap closed by the lane before (or the lane after moved along, when the lane before ends in an arc), the
    /// lane after moved sideways onto the line;</item>
    /// <item>end to end with a heading change: a corner Transfer where the centre lines meet, both lanes trimmed to its ports;
    /// <c>piece=curve</c> lays an arc at the start of the lane after instead (no element);</item>
    /// <item>a lane's exit (start) on another lane's side: that lane split there around a side Transfer, a merge (a divert) —
    /// the upstream part keeps its name, the downstream part is <c>&lt;name&gt; 2</c> with its settings and connections;</item>
    /// <item>a lane to or from a Transfer: a port on a free side of the module, the lane snapped onto it.</item>
    /// </list>
    /// Widths come from the lanes (a narrower side lane is allowed); connecting again lays nothing more. Editor only.
    /// </summary>
    internal static class ConveyorJoiner
    {
        /// <summary>Two headings within this (degrees) run in line.</summary>
        public const float InLineHeading = 2f;
        /// <summary>An in-line lane this far to the side (m) is moved onto the line; farther is no joint.</summary>
        public const float InLineOffset = 0.1f;
        /// <summary>A lane's end this far beyond the other's half width (m) still lands on its side.</summary>
        public const float SideReach = 0.1f;
        /// <summary>The shortest lane a joint may leave (m).</summary>
        public const float MinLane = 0.3f;
        /// <summary>Ends farther apart than this (m) do not meet: nothing is laid.</summary>
        public const float Reach = 3f;
        /// <summary>Two ends within this (m) in height are level.</summary>
        public const float Level = 0.01f;
        /// <summary>A side port's opening plus this (m) is a Transfer's length along its run. Why: 0.24 m of frame round a
        /// 0.56 m tote lane gives the 0.80 m pop-up module.</summary>
        public const float ModuleMargin = 0.24f;
        /// <summary>A side or corner joint turns by at least this (degrees) and at most 180 minus it.</summary>
        public const float MinTurn = 10f;

        public enum Piece { Auto, None, Curve, Transfer }

        /// <summary>The <c>piece</c> argument of <c>simulean_connect</c>.</summary>
        public static Piece Parse(string piece)
        {
            switch ((piece ?? "").Trim().ToLowerInvariant())
            {
                case "": case "auto": return Piece.Auto;
                case "none": return Piece.None;
                case "curve": return Piece.Curve;
                case "transfer": return Piece.Transfer;
                case "merge": throw new ArgumentException(MergeGone);
                default: throw new ArgumentException($"piece: '{piece}' is not auto, none, curve or transfer.");
            }
        }

        /// <summary>The refusal of <c>piece=merge</c>.</summary>
        public const string MergeGone = "piece=merge is gone: an angled inlet onto a lane's side is a side Transfer (piece=auto or transfer).";

        /// <summary>A lane's own bed when the joiner draws it (one lane), else null.</summary>
        public static UnityRollerConveyor BedOf(UnityLengthLimitedQueue lane)
        {
            if (lane == null || lane.laneLengths == null || lane.laneLengths.Count != 1) return null;
            return ConveyorLayout.StraightOf(lane);
        }

        /// <summary>A conveyor the joiner joins: a lane drawn by its own bed, or a Transfer.</summary>
        public static bool Joinable(SElement e) => e is UnityTransfer || e is UnityLengthLimitedQueue l && BedOf(l) != null;

        /// <summary>Whether the joiner joins <paramref name="a"/> → <paramref name="b"/> (two joinable conveyors, not two
        /// Transfers).</summary>
        public static bool Handles(SElement a, SElement b)
            => a != null && b != null && a != b && Joinable(a) && Joinable(b) && !(a is UnityTransfer && b is UnityTransfer);

        // ── a lane's ends ───────────────────────────────────────────────────

        internal sealed class Lane
        {
            public UnityLengthLimitedQueue Q;
            public UnityRollerConveyor Bed;
            public Vector3 Entry, Exit, EntryDir, ExitDir;
            public float Width, Length, BedHeight;
            public string Name => Q.name;
            public bool Shaped => Bed.IsShaped;
            public Vector3 Dir => ExitDir;   // a straight lane's one heading
            public bool Straight => !Shaped;

            public static Lane Of(UnityLengthLimitedQueue q)
            {
                var bed = BedOf(q);
                if (bed == null) return null;
                var l = new Lane { Q = q, Bed = bed, Width = bed.width, BedHeight = bed.bedHeight };
                if (bed.IsShaped)
                {
                    var pts = bed.CentreLineWorld();
                    l.Entry = pts[0];
                    l.Exit = pts[pts.Count - 1];
                    l.EntryDir = Dir(bed.EntryHeadingWorld);   // the end tangents, not the chords of an arc's first / last step
                    l.ExitDir = Dir(bed.ExitHeadingWorld);
                    l.Length = bed.CentreLength;
                }
                else
                {
                    // the lane's model (its exit at its origin, its length the field's): what FitLaneViews fits the bed to
                    l.Length = Mathf.Max(0.1f, q.laneLengths[0]);
                    l.ExitDir = l.EntryDir = Dir(q.transform.right);
                    l.Exit = new Vector3(q.transform.position.x, bed.transform.position.y + bed.bedHeight, q.transform.position.z);
                    l.Entry = l.Exit - l.ExitDir * l.Length;
                }
                return l;
            }

            // the straight at an end that a joint lengthens or shortens (a straight lane's whole length), or −1 (an arc there)
            public float ExitStraight => Straight ? Length : Bed.segments[Bed.segments.Count - 1].kind == ConveyorSegmentKind.Straight ? Bed.segments[Bed.segments.Count - 1].length : -1f;
            public float EntryStraight => Straight ? Length : Bed.segments[0].kind == ConveyorSegmentKind.Straight ? Bed.segments[0].length : -1f;
        }

        /// <summary>What a joint changes on one lane: its exit moved along its heading (+ = longer), its entry moved along its
        /// heading (+ = shorter), the whole lane moved, its bed reshaped, its width.</summary>
        internal sealed class LaneEdit
        {
            public Lane Lane;
            public Func<UnityLengthLimitedQueue> Target;   // the lane edited (a split's new part exists only when applied)
            public float ExitShift, EntryShift, Width = -1f;
            public Vector3 Move;
            public List<ConveyorSegment> Reshape;
            public Vector3 BedAt;
            public Quaternion BedRotation;
            public string Label;   // its name in the answer (a split's new part: its name to be)

            public float NewLength => Reshape != null ? ConveyorShape.Length(Reshape) : Lane.Length + ExitShift - EntryShift;
            public bool Changes => Mathf.Abs(ExitShift) > 1e-4f || Mathf.Abs(EntryShift) > 1e-4f || Move.sqrMagnitude > 1e-8f || Reshape != null
                                   || Width > 0f && Mathf.Abs(Width - Lane.Width) > 1e-4f;
        }

        // ── the plan ────────────────────────────────────────────────────────

        /// <summary>A joint planned before anything changes: <see cref="Apply"/> lays it (in the caller's undo group).</summary>
        public sealed class Joint
        {
            /// <summary>What is laid, in words.</summary>
            public string What;
            public readonly List<string> Notes = new List<string>();
            /// <summary>The elements it makes (a Transfer, a split lane's downstream part).</summary>
            public readonly List<string> Creates = new List<string>();
            /// <summary>How much longer (m) the way through the two conveyors gets; null = not told (a connection only).</summary>
            internal float? PathChange;
            internal readonly List<Action> Build = new List<Action>();     // elements made and wired, in order
            internal readonly List<LaneEdit> Edits = new List<LaneEdit>();  // then the lanes
            internal readonly List<Action> Finish = new List<Action>();    // then the bodies and markers built from them

            /// <summary>Whether it lays anything (a connection only is not a joint laid).</summary>
            public bool Lays => Creates.Count > 0 || Edits.Any(e => e.Changes);

            /// <summary>Lays it: the elements made and wired, the lanes edited, the bodies rebuilt. Undoable in the caller's
            /// group; the answer lists the joint, the lanes' lengths before → after and the elements made.</summary>
            public Dictionary<string, object> Apply()
            {
                foreach (var a in Build) a();
                var lanes = new List<string>();
                foreach (var e in Edits)
                {
                    float before = e.Lane.Length;
                    ApplyEdit(e);
                    if (e.Changes) lanes.Add($"'{e.Label ?? e.Lane.Name}': {F(before)} → {F(e.NewLength)} m");
                }
                // an edited lane's photo-eyes stand at their distance from its entry: a moved exit carries them rigidly
                foreach (var q in Edits.Select(e => e.Target != null ? e.Target() : e.Lane.Q).Where(q => q != null).Distinct())
                    SnapEyes(q);
                foreach (var a in Finish) a();
                var answer = new Dictionary<string, object> { ["joint"] = What };
                if (lanes.Count > 0) answer["lanes"] = lanes;
                if (PathChange is float change)
                    answer["path"] = Mathf.Abs(change) < 0.005f
                        ? "the way through both keeps its length" + (Creates.Count > 0 ? ": what the lanes lose, the Transfer carries at their speed" : "")
                        : $"the way through both is {F(Mathf.Abs(change))} m {(change > 0f ? "longer" : "shorter")}";
                if (Creates.Count > 0) answer["elements"] = Creates.ToList();
                if (Notes.Count > 0) answer["notes"] = Notes.ToList();
                return answer;
            }
        }

        /// <summary>Plans the joint <paramref name="a"/> → <paramref name="b"/> (both <see cref="Joinable"/>), the lanes set to
        /// <paramref name="laneWidth"/> first when it is positive. Changes nothing; throws <see cref="ArgumentException"/>
        /// (ending "Nothing changed.") when the joint cannot be laid as asked.</summary>
        public static Joint Plan(SElement a, SElement b, Piece piece, float laneWidth = 0f)
        {
            if (!Handles(a, b)) throw new ArgumentException($"'{a?.name}' and '{b?.name}' are not two conveyors the joiner joins. Nothing changed.");
            if (laneWidth < 0f) throw new ArgumentException($"laneWidth: {F(laneWidth)} is negative. Nothing changed.");
            var joint = new Joint();
            if (piece == Piece.None)
            {
                if (laneWidth > 0f) throw new ArgumentException("laneWidth: not with piece=none (it sets the width of the lanes a joint is laid for). Nothing changed.");
                joint.What = "connected only (piece=none)";
                joint.Build.Add(() => Wire(a, b));
                return joint;
            }
            var la = a is UnityLengthLimitedQueue qa ? Lane.Of(qa) : null;
            var lb = b is UnityLengthLimitedQueue qb ? Lane.Of(qb) : null;
            if (laneWidth > 0f)
                foreach (var l in new[] { la, lb }.Where(l => l != null)) l.Width = laneWidth;
            if (la != null && lb != null)
            {
                // already joined through a Transfer: re-laid onto its ports
                var via = a.nextElements.OfType<UnityTransfer>().FirstOrDefault(t => t != null && (t.nextElements.Contains(b) || b.nextElements.Contains(t)));
                if (via != null)
                {
                    PortJoint(joint, la, via, true, piece);
                    PortJoint(joint, lb, via, via.nextElements.Contains(b) ? false : true, piece);
                    joint.What = $"re-laid through '{via.name}'";
                }
                else PlanLanes(joint, la, lb, piece);
            }
            else if (la != null) { PortJoint(joint, la, (UnityTransfer)b, true, piece); joint.Build.Insert(0, () => Wire(a, b)); }
            else { PortJoint(joint, lb, (UnityTransfer)a, false, piece); joint.Build.Insert(0, () => Wire(a, b)); }
            WidthEdits(joint, laneWidth, la, lb);
            return joint;
        }

        /// <summary>The command the conveyor check proposes for the joint <paramref name="a"/> → <paramref name="b"/>: the
        /// connect, when the joiner would lay something there (planned as a dry run, nothing changed); else null.</summary>
        public static string FixFor(SElement a, SElement b)
        {
            try { return Plan(a, b, Piece.Auto).Lays ? $"simulean_connect from={Q(a.name)} to={Q(b.name)}" : null; }
            catch (ArgumentException) { return null; }
        }

        /// <summary>The editor's connect gesture: the joint laid in one undo step, or false (nothing changed) when the joiner
        /// refuses it — the warning logged, the caller then connects without a joint.</summary>
        public static bool JoinFromEditor(SElement a, SElement b)
        {
            Joint joint;
            try { joint = Plan(a, b, Piece.Auto); }
            catch (ArgumentException e)
            {
                Debug.LogWarning($"[SimuLean] Connect '{a.name}' → '{b.name}': {e.Message} Connected without a joint.", a);
                Notice.InScene($"Connected without a joint: {e.Message}");
                return false;
            }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try { joint.Apply(); }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                ConveyorRoute.RebuildRollers(a.gameObject.scene);   // a revert restores the fields, not the meshes rebuilt from them
                throw;
            }
            Undo.CollapseUndoOperations(group);
            foreach (var n in joint.Notes) Debug.Log($"[SimuLean] Connect '{a.name}' → '{b.name}': {n}", a);
            Notice.InScene(string.Join(" ", joint.Notes));
            return true;
        }

        // ── lane → lane ─────────────────────────────────────────────────────

        private static void PlanLanes(Joint joint, Lane a, Lane b, Piece piece)
        {
            float turn = Vector3.SignedAngle(a.ExitDir, b.EntryDir, Vector3.up);
            Vector3 d = b.Entry - a.Exit;
            float gap = Flat(d).magnitude;
            string pair = $"'{a.Name}' → '{b.Name}'";

            if (Mathf.Abs(turn) <= InLineHeading)
            {
                float along = Vector3.Dot(d, a.ExitDir), side = Vector3.Dot(d, RightOf(a.ExitDir));
                if (Mathf.Abs(side) <= InLineOffset && Mathf.Abs(along) <= Reach)
                {
                    if (piece != Piece.Auto)
                        throw new ArgumentException($"piece={Name(piece)}: {pair} run in line; nothing goes between them (piece=auto closes the joint). Nothing changed.");
                    RequireLevel(a.Exit, b.Entry, pair);
                    InLine(joint, a, b, along, side);
                    return;
                }
            }
            if (SideJoint(joint, a, b, piece, merge: true) || SideJoint(joint, a, b, piece, merge: false)) return;
            if (Mathf.Abs(turn) > InLineHeading && Mathf.Abs(turn) < 180f - MinTurn
                && Meet(a.Exit, a.ExitDir, b.Entry, -b.EntryDir, out float tA, out float tB) && Mathf.Abs(tA) <= Reach && Mathf.Abs(tB) <= Reach)
            {
                RequireLevel(a.Exit, b.Entry, pair);
                if (piece == Piece.Curve) Curve(joint, a, b, turn, tA, tB);
                else Corner(joint, a, b, turn, tA, tB);
                return;
            }
            if (gap > Reach && piece == Piece.Auto)
            {
                joint.What = "connected only";
                joint.Notes.Add($"{pair}: their ends are {F(gap)} m apart, too far for a joint: nothing laid.");
                joint.Build.Add(() => Wire(a.Q, b.Q));
                return;
            }
            string how = Mathf.Abs(turn) <= InLineHeading ? $"side by side, {F(Mathf.Abs(Vector3.Dot(d, RightOf(a.ExitDir))))} m apart: move one onto the other's line"
                       : Mathf.Abs(turn) >= 180f - MinTurn ? $"heading back ({turn:0}°): a U-turn is two corners"
                       : $"ends {F(gap)} m apart at {turn:0}°, their centre lines meeting more than {F(Reach)} m from them";
            throw new ArgumentException($"{pair} do not meet ({how}). Nothing changed (piece=none connects without a joint).");
        }

        // in line: the gap closed by the lane before (its exit straight), else by moving the lane after along; the lane after
        // moved sideways onto the line
        private static void InLine(Joint joint, Lane a, Lane b, float along, float side)
        {
            var eb = EditOf(joint, b);
            eb.Move += -RightOf(a.ExitDir) * side;
            if (Mathf.Abs(along) > 1e-4f)
            {
                if (a.ExitStraight >= 0f && a.ExitStraight + along >= (a.Straight ? MinLane : 0.05f) && a.Length + along >= MinLane)
                {
                    EditOf(joint, a).ExitShift += along;
                    joint.PathChange = along;
                }
                else { eb.Move += -a.ExitDir * along; joint.PathChange = 0f; }
            }
            joint.What = joint.Edits.Any(e => e.Changes) ? "in line: the joint closed" : "in line: they meet end to end (nothing to lay)";
            joint.Build.Add(() => Wire(a.Q, b.Q));
            CheckEdits(joint);
        }

        /// <summary>The length (m) of a module <paramref name="runWidth"/> wide whose side port, <paramref name="sideWidth"/>
        /// wide at <paramref name="turn"/>° to the run, opens inside it: the opening (side width ÷ sin) centred where the port's
        /// heading from the centre crosses the side (half the run width ÷ tan), plus <see cref="ModuleMargin"/>. At 90° the
        /// opening plus the margin; at a sharper or wider angle the opening stands off the centre and the module grows.</summary>
        public static float ModuleLengthFor(float sideWidth, float runWidth, float turn)
        {
            float sin = Mathf.Abs(Mathf.Sin(turn * Mathf.Deg2Rad)), cos = Mathf.Abs(Mathf.Cos(turn * Mathf.Deg2Rad));
            float opening = sideWidth / Mathf.Max(0.1f, sin);
            float off = runWidth / 2f * cos / Mathf.Max(0.1f, sin);
            return 2f * off + opening + ModuleMargin;
        }

        // a heading change end to end: a Transfer where the centre lines meet, its run along the lane before
        private static void Corner(Joint joint, Lane a, Lane b, float turn, float tA, float tB)
        {
            Vector3 c = a.Exit + a.ExitDir * tA;
            float width = a.Width;
            float length = Mathf.Max(ModuleLengthFor(b.Width, width, turn), a.Width);
            float legOut = UnityTransfer.Leg(length, width, turn);
            EditOf(joint, a).ExitShift += tA - length / 2f;
            EditOf(joint, b).EntryShift += legOut - tB;
            joint.PathChange = tA + tB;
            CheckEdits(joint);
            string name = FreeName(a.Name + " Corner");
            joint.What = $"corner: Transfer '{name}' ({turn:0}°) between them";
            joint.Creates.Add(name);
            UnityTransfer made = null;
            joint.Build.Add(() =>
            {
                made = NewTransfer(a.Q.transform.parent, name, c, a.ExitDir, a.BedHeight, length, width, Speed(a.Q));
                AddPort(made, a.Q, false, 0f, a.Width);
                AddPort(made, b.Q, true, turn, b.Width);
                Rewire(a.Q, b.Q, made);
                Wire(made, b.Q);
            });
            joint.Finish.Add(() => made.RebuildBody());
        }

        // a heading change end to end with piece=curve: the lane before trimmed to the arc's start, the lane after starting
        // with the arc
        private static void Curve(Joint joint, Lane a, Lane b, float turn, float tA, float tB)
        {
            float angle = Mathf.Abs(turn), r = CurveRadius(b.Width);
            float tangent = r * Mathf.Tan(angle / 2f * Mathf.Deg2Rad);
            if (b.EntryStraight < 0f)
                throw new ArgumentException($"piece=curve: '{b.Name}' starts with an arc already. Nothing changed.");
            float straight = b.EntryStraight + tB - tangent;   // its first straight, from the arc's end
            if (straight < -1e-3f)
                throw new ArgumentException($"piece=curve: an arc of radius {F(r)} m does not fit before '{b.Name}' (its first straight is " +
                                            $"{F(b.EntryStraight)} m). Nothing changed.");
            var shape = new List<ConveyorSegment> { ConveyorSegment.Arc(r, angle, turn > 0f) };
            if (straight > 1e-3f) shape.Add(ConveyorSegment.Straight(straight));
            if (b.Shaped) shape.AddRange(b.Bed.segments.Skip(1));
            Vector3 start = a.Exit + a.ExitDir * (tA - tangent);
            var eb = EditOf(joint, b);
            eb.Reshape = shape;
            eb.BedAt = new Vector3(start.x, b.Bed.transform.position.y, start.z);
            eb.BedRotation = Quaternion.LookRotation(a.ExitDir, Vector3.up);
            EditOf(joint, a).ExitShift += tA - tangent;
            joint.PathChange = tA + tB - 2f * tangent + r * angle * Mathf.Deg2Rad;
            CheckEdits(joint);
            joint.What = $"curve: an arc of {angle:0}° (radius {F(r)} m) at the start of '{b.Name}'";
            joint.Build.Add(() => Wire(a.Q, b.Q));
        }

        // a lane's exit (merge) or start (divert) on the other lane's side: the run's lane split around a side Transfer
        private static bool SideJoint(Joint joint, Lane a, Lane b, Piece piece, bool merge)
        {
            Lane side = merge ? a : b, run = merge ? b : a;
            Vector3 end = merge ? side.Exit : side.Entry;
            Vector3 heading = merge ? side.ExitDir : side.EntryDir;
            Vector3 runDir = run.Shaped ? Vector3.zero : run.Dir;
            if (run.Shaped)
            {
                // a shaped run is not split: said only when the end does land on its side
                if (NearSideOfLine(run, end)) throw new ArgumentException($"'{side.Name}' {(merge ? "ends" : "starts")} on the side of '{run.Name}', a shaped lane: " +
                                                                          "a side Transfer splits a straight lane only. Nothing changed.");
                return false;
            }
            float across = Mathf.Abs(Vector3.Dot(end - run.Entry, RightOf(runDir)));
            if (across > run.Width / 2f + SideReach) return false;
            float turn = Vector3.SignedAngle(runDir, heading, Vector3.up);
            if (Mathf.Abs(turn) < MinTurn || Mathf.Abs(turn) > 180f - MinTurn) return false;
            // where the side lane's centre line (ahead of its exit, behind its start) meets the run's
            if (!Meet(end, merge ? heading : -heading, run.Entry, runDir, out float tSide, out float s)) return false;
            if (tSide > Reach || tSide < -run.Width) return false;
            float width = run.Width, length = ModuleLengthFor(side.Width, width, turn);
            if (s - length / 2f < MinLane || run.Length - s - length / 2f < MinLane) return false;   // near an end: a corner
            string pair = $"'{a.Name}' → '{b.Name}'";
            if (piece == Piece.Curve)
                throw new ArgumentException($"piece=curve: {pair} is a side joint (a lane on another's side): a side Transfer, piece=auto or transfer. Nothing changed.");
            if (run.Q.slotLane || !string.IsNullOrWhiteSpace(run.Q.ridesOn))
                throw new ArgumentException($"{pair}: '{run.Name}' is a {(run.Q.slotLane ? "slot lane" : "lane riding on a carrier")}; a side Transfer splits a " +
                                            "plain conveyor lane only. Nothing changed.");
            RequireLevel(end, run.Entry + runDir * s, pair);
            Vector3 c = run.Entry + runDir * s;
            float leg = UnityTransfer.Leg(length, width, turn);
            if (merge) EditOf(joint, side).ExitShift += tSide - leg;
            else EditOf(joint, side).EntryShift += leg - tSide;
            joint.PathChange = tSide;
            // the run: its upstream part keeps its name, ending at the module; the downstream part a copy starting after it
            EditOf(joint, run).ExitShift += s - length / 2f - run.Length;
            string partName = FreeName(run.Name + " 2");
            UnityLengthLimitedQueue part = null;
            joint.Edits.Add(new LaneEdit { Lane = run, Target = () => part, EntryShift = s + length / 2f, Label = partName });
            CheckEdits(joint);
            string name = FreeName(run.Name + (merge ? " Merge" : " Divert"));
            joint.Creates.Add(name);
            joint.Creates.Add(partName);
            joint.What = $"{(merge ? "merge" : "divert")}: '{run.Name}' split around Transfer '{name}' ({turn:0}° {(turn > 0f ? "right" : "left")}), " +
                         $"its downstream part '{partName}'";
            if (!merge) joint.Notes.Add($"'{name}' routes by its outputStrategy: output 0 '{partName}' (on along the run), output 1 '{side.Name}' — " +
                                        "set its routing to send items down the side lane.");
            UnityTransfer made = null;
            float cut = s - length / 2f, from = s + length / 2f;
            joint.Build.Add(() =>
            {
                part = Split(run.Q, partName, cut, run.Length - from, joint);
                made = NewTransfer(run.Q.transform.parent, name, c, runDir, run.BedHeight, length, width, Speed(run.Q));
                AddPort(made, run.Q, false, 0f, run.Width);
                if (merge)
                {
                    AddPort(made, side.Q, false, turn, side.Width);
                    AddPort(made, part, true, 0f, run.Width);
                    Rewire(side.Q, run.Q, made);
                    Wire(made, part);
                }
                else
                {
                    part.nextElements.Remove(side.Q);   // the side lane is fed by the module now, not by the run's part
                    AddPort(made, part, true, 0f, run.Width);
                    AddPort(made, side.Q, true, turn, side.Width);
                    Wire(made, part);
                    Wire(made, side.Q);
                }
                Undo.RecordObject(run.Q, "Join conveyors");
                run.Q.nextElements = new List<SElement> { made };
                run.Q.outputStrategy = new OutputStrategyConfig();   // one output now: the module (its routing went with the part)
                run.Q.sendTo = SElement.SendMode.Elements;
                EditorUtility.SetDirty(run.Q);
            });
            joint.Finish.Add(() =>
            {
                var moved = SplitEyes(run.Q, part, cut, from, joint);
                Repoint(run.Q, part, moved, joint);
                made.RebuildBody();
            });
            return true;
        }

        // whether `p` lies on the side of a shaped lane's centre line, away from its ends
        private static bool NearSideOfLine(Lane run, Vector3 p)
        {
            var pts = run.Bed.CentreLineWorld();
            for (int i = 1; i < pts.Count; i++)
            {
                Vector3 a = Flat(pts[i - 1]), b = Flat(pts[i]), q = Flat(p);
                Vector3 ab = b - a;
                float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(q - a, ab) / ab.sqrMagnitude) : 0f;
                if ((a + ab * t - q).magnitude <= run.Width / 2f + SideReach
                    && (Flat(pts[0]) - q).magnitude > 1f && (Flat(pts[pts.Count - 1]) - q).magnitude > 1f) return true;
            }
            return false;
        }

        // ── lane ↔ Transfer ─────────────────────────────────────────────────

        // a lane's exit onto a Transfer's input port (input: the lane feeds it) or its start onto an output port: the port
        // listed (a new one on a free side, heading along the lane), the lane moved sideways onto the port's line and its end
        // to the port's edge
        private static void PortJoint(Joint joint, Lane lane, UnityTransfer t, bool input, Piece piece)
        {
            string pair = input ? $"'{lane.Name}' → '{t.name}'" : $"'{t.name}' → '{lane.Name}'";
            if (piece == Piece.Curve) throw new ArgumentException($"piece=curve: {pair} joins a lane and a Transfer: a port, piece=auto. Nothing changed.");
            Vector3 dir = input ? lane.ExitDir : lane.EntryDir;
            Vector3 end = input ? lane.Exit : lane.Entry;
            var listed = t.ports?.FirstOrDefault(p => p != null && p.element == lane.Q && p.output == !input);
            float heading = listed != null ? listed.heading : Mathf.Round(HeadingIn(t, dir) * 10f) / 10f;
            Vector3 portDir = Dir(t.transform.rotation * UnityTransfer.Direction(heading));
            float off = Vector3.Angle(portDir, dir);
            if (off > InLineHeading)
                throw new ArgumentException($"{pair}: the lane heads {off:0}° off its port (heading {heading:0}° on '{t.name}'). Nothing changed.");
            var port = new TransferPort { element = lane.Q, output = !input, heading = heading, width = lane.Width };
            string where = SideName(t, port);
            var taken = t.InputPorts().Concat(t.OutputPorts()).FirstOrDefault(p => p.element != lane.Q && SideName(t, p) == where);
            if (taken != null)
            {
                // a lane at a small angle still meets the module's end: say from which angle it meets a side
                float off0 = OffAxis(heading), corner = Mathf.Atan2(t.moduleWidth, t.moduleLength) * Mathf.Rad2Deg;
                string how = off0 >= corner ? "" : $" This lane runs {off0:0}° from the module's own line; from {Mathf.Ceil(corner):0}° on it meets a side instead " +
                                                   "(moduleWidth ÷ moduleLength): turn it more, or use another Transfer.";
                throw new ArgumentException($"{pair}: the {where} of '{t.name}' is taken by '{(taken.element != null ? taken.element.name : "?")}'.{how} Nothing changed.");
            }
            Vector3 socket = t.Socket(port);
            Vector3 d = socket - end;
            float along = Vector3.Dot(d, dir), side = Vector3.Dot(d, RightOf(dir));
            if (Flat(d).magnitude > Reach)
            {
                if (piece != Piece.Auto) throw new ArgumentException($"{pair}: the lane's end is {F(Flat(d).magnitude)} m from its port, too far for a joint. Nothing changed.");
                joint.Notes.Add($"{pair}: the lane's end is {F(Flat(d).magnitude)} m from its port, too far for a joint: nothing laid.");
                joint.What = joint.What ?? "connected only";
                return;
            }
            if (Mathf.Abs(side) > InLineOffset)
                throw new ArgumentException($"{pair}: the lane runs {F(Mathf.Abs(side))} m beside the port's line (at most {F(InLineOffset)} m is closed). Nothing changed.");
            RequireLevel(end, socket, pair);
            var e = EditOf(joint, lane);
            e.Move += RightOf(dir) * side;
            if (input) e.ExitShift += along;
            else e.EntryShift += along;
            CheckEdits(joint);
            joint.What = joint.What ?? $"port: '{lane.Name}' on the {where} of '{t.name}'";
            bool listedBefore = listed != null;
            joint.Build.Add(() =>
            {
                if (!listedBefore) AddPort(t, lane.Q, !input, heading, lane.Width);
                else if (Mathf.Abs(listed.width - lane.Width) > 1e-4f)
                {
                    Undo.RecordObject(t, "Join conveyors");
                    listed.width = lane.Width;
                    EditorUtility.SetDirty(t);
                }
            });
            if (!joint.Finish.Any()) joint.Finish.Add(() => t.RebuildBody());
        }

        // the angle between a heading and the module's through line (0 to 90 degrees)
        private static float OffAxis(float heading)
        {
            float a = Mathf.Abs(Mathf.DeltaAngle(0f, heading));
            return a > 90f ? 180f - a : a;
        }

        // the side of the module a port's edge is on
        private static string SideName(UnityTransfer t, TransferPort p)
        {
            Vector3 e = t.EdgeLocal(p);
            if (Mathf.Abs(Mathf.Abs(e.x) - t.moduleLength / 2f) < 1e-3f) return e.x > 0f ? "downstream end" : "upstream end";
            return e.z > 0f ? "left side" : "right side";
        }

        // the heading (module frame) of a world direction
        private static float HeadingIn(UnityTransfer t, Vector3 dir) => Vector3.SignedAngle(Dir(t.transform.right), dir, Vector3.up);

        // ── applying ────────────────────────────────────────────────────────

        private static LaneEdit EditOf(Joint joint, Lane lane)
        {
            var e = joint.Edits.FirstOrDefault(x => x.Lane == lane && x.Target == null);
            if (e == null) joint.Edits.Add(e = new LaneEdit { Lane = lane });
            return e;
        }

        // the lanes a joint leaves: long enough, their ends' straights long enough, no arc lengthened or shortened
        private static void CheckEdits(Joint joint)
        {
            foreach (var e in joint.Edits)
            {
                string name = e.Label ?? e.Lane.Name;
                if (e.NewLength < MinLane - 1e-4f)
                    throw new ArgumentException($"The joint leaves {F(Mathf.Max(0f, e.NewLength))} m of '{name}' (at least {F(MinLane)}): lengthen it or move it. " +
                                                "Nothing changed (piece=none connects without a joint).");
                if (e.Reshape != null) continue;
                if (Mathf.Abs(e.ExitShift) > 1e-4f && e.Lane.Shaped && (e.Lane.ExitStraight < 0f || e.Lane.ExitStraight + e.ExitShift < 0.05f))
                    throw new ArgumentException($"The joint would change the arc at the end of '{name}' (a shaped lane ends with a straight to trim). Nothing changed.");
                if (Mathf.Abs(e.EntryShift) > 1e-4f && e.Lane.Shaped && (e.Lane.EntryStraight < 0f || e.Lane.EntryStraight - e.EntryShift < 0.05f))
                    throw new ArgumentException($"The joint would change the arc at the start of '{name}' (a shaped lane starts with a straight to trim). Nothing changed.");
            }
        }

        private static void WidthEdits(Joint joint, float laneWidth, params Lane[] lanes)
        {
            if (laneWidth <= 0f) return;
            foreach (var l in lanes.Where(l => l != null)) EditOf(joint, l).Width = laneWidth;
            // a split's downstream part is the same lane: the same width
            foreach (var e in joint.Edits.Where(e => e.Target != null && lanes.Contains(e.Lane))) e.Width = laneWidth;
        }

        // every photo-eye of a lane put back at its distance on the lane's drawn path
        private static void SnapEyes(UnityLengthLimitedQueue q)
        {
            foreach (var eye in q.GetComponentsInChildren<UnityLaneSensor>(true).Where(x => x.Lane == q))
            {
                Undo.RecordObject(eye.transform, "Join conveyors");
                eye.Snap();
            }
        }

        private static void ApplyEdit(LaneEdit e)
        {
            var q = e.Target != null ? e.Target() : e.Lane.Q;
            var bed = BedOf(q);
            if (q == null || bed == null) return;
            Undo.RecordObject(q, "Join conveyors");
            Undo.RecordObject(q.transform, "Join conveyors");
            Undo.RecordObject(bed, "Join conveyors");
            Undo.RecordObject(bed.transform, "Join conveyors");
            if (e.Move.sqrMagnitude > 1e-10f) q.transform.position += Flat(e.Move);
            if (e.Width > 0f) bed.width = e.Width;
            if (e.Reshape != null)
            {
                bed.segments = new List<ConveyorSegment>(e.Reshape);
                bed.transform.SetPositionAndRotation(e.BedAt + Flat(e.Move), e.BedRotation);
            }
            else if (bed.IsShaped)
            {
                var segs = new List<ConveyorSegment>(bed.segments);
                if (Mathf.Abs(e.ExitShift) > 1e-4f) { var s = segs[segs.Count - 1]; s.length += e.ExitShift; segs[segs.Count - 1] = s; }
                if (Mathf.Abs(e.EntryShift) > 1e-4f)
                {
                    var s = segs[0];
                    s.length -= e.EntryShift;
                    segs[0] = s;
                    bed.transform.position += e.Lane.EntryDir * e.EntryShift;
                }
                bed.segments = segs;
            }
            else
            {
                // a straight lane: its exit is its origin, its length the field's (the bed is fitted to them)
                q.transform.position += e.Lane.ExitDir * e.ExitShift;
                // the shifts are differences of world coordinates: without the rounding a lane far from the origin keeps their noise
                float shift = e.ExitShift - e.EntryShift;
                if (shift != 0f) q.laneLengths[0] = Mathf.Max(0.1f, (float)Math.Round(q.laneLengths[0] + shift, 4));
            }
            bed.Rebuild();
            q.FitLaneViews();
            EditorUtility.SetDirty(bed);
            EditorUtility.SetDirty(bed.transform);
            EditorUtility.SetDirty(q);
            EditorUtility.SetDirty(q.transform);
        }

        // `from` sends to `to` (once), and to its next elements, not a list
        private static void Wire(SElement from, SElement to)
        {
            Undo.RecordObject(from, "Join conveyors");
            if (from.nextElements == null) from.nextElements = new List<SElement>();
            if (!from.nextElements.Contains(to)) from.nextElements.Add(to);
            if (from.sendTo == SElement.SendMode.List) from.sendTo = SElement.SendMode.Elements;
            EditorUtility.SetDirty(from);
        }

        // `from` sends to `via` where it sent to `to` (in its place), else besides its other next elements
        private static void Rewire(SElement from, SElement to, SElement via)
        {
            Undo.RecordObject(from, "Join conveyors");
            if (from.nextElements == null) from.nextElements = new List<SElement>();
            int i = from.nextElements.IndexOf(to);
            if (i >= 0) from.nextElements[i] = via;
            else if (!from.nextElements.Contains(via)) from.nextElements.Add(via);
            if (from.sendTo == SElement.SendMode.List) from.sendTo = SElement.SendMode.Elements;
            EditorUtility.SetDirty(from);
        }

        private static UnityTransfer NewTransfer(Transform parent, string name, Vector3 centre, Vector3 runDir, float bedHeight,
                                                 float length, float width, float speed)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Join conveyors");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(centre - Vector3.up * bedHeight, Quaternion.LookRotation(Vector3.Cross(runDir, Vector3.up), Vector3.up));
            var t = LibraryPresets.AddElement<UnityTransfer>(go);
            t.moduleLength = length;
            t.moduleWidth = width;
            t.bedHeight = bedHeight;
            t.speed = speed;
            t.ports = new List<TransferPort>();
            t.nextElements = new List<SElement>();
            EditorUtility.SetDirty(t);
            return t;
        }

        private static void AddPort(UnityTransfer t, SElement element, bool output, float heading, float width)
        {
            Undo.RecordObject(t, "Join conveyors");
            if (t.ports == null) t.ports = new List<TransferPort>();
            t.ports.RemoveAll(p => p != null && p.element == element && p.output == output);
            t.ports.Add(new TransferPort { element = element, output = output, heading = heading, width = width });
            EditorUtility.SetDirty(t);
        }

        // a lane's downstream part: a copy (its settings, its next elements and routing), the elements after it now fed by it.
        // What belongs to one end stays there: entry labels and pitch, input priorities and list pulls with the upstream part,
        // exit labels with the downstream one; a place limit shared by length; tallies stay on the upstream part (said)
        private static UnityLengthLimitedQueue Split(UnityLengthLimitedQueue lane, string name, float upstream, float downstream, Joint joint)
        {
            var go = UnityEngine.Object.Instantiate(lane.gameObject, lane.transform.parent);
            go.name = name;
            Undo.RegisterCreatedObjectUndo(go, "Join conveyors");
            go.transform.SetSiblingIndex(lane.transform.GetSiblingIndex() + 1);
            var part = go.GetComponent<UnityLengthLimitedQueue>();
            // the copy's bed still draws with the original's meshes: it builds its own (else both rebuild into one)
            foreach (var bed in go.GetComponentsInChildren<UnityRollerConveyor>(true)) bed.ReleaseMeshes();
            part.inputStrategy = new InputStrategyConfig();   // fed by the module only
            part.receiveFrom = SElement.ReceiveMode.Connections;
            part.entryLabels = new List<string>();
            part.entryPitch = 0f;
            part.tallies = new List<string>();
            part.tallySplit = "";
            Undo.RecordObject(lane, "Join conveyors");
            lane.exitLabels = new List<string>();
            if (lane.maxItems > 0)
            {
                int all = lane.maxItems;
                lane.maxItems = Mathf.Max(1, Mathf.RoundToInt(all * upstream / Mathf.Max(1e-3f, upstream + downstream)));
                part.maxItems = Mathf.Max(1, all - lane.maxItems);
                joint.Notes.Add($"'{lane.name}' held at most {all} items: now {lane.maxItems} on it and {part.maxItems} on '{name}' (by length).");
            }
            if (part.exitLabels.Count > 0) joint.Notes.Add($"the exit labels of '{lane.name}' moved to '{name}' (its exit now).");
            if (lane.tallies.Count > 0) joint.Notes.Add($"the tallies of '{lane.name}' stay on its upstream part; '{name}' has none.");
            EditorUtility.SetDirty(lane);
            foreach (var next in part.nextElements.Where(n => n != null).Distinct().ToList())
            {
                // what named the lane as its feeder now names the part
                int k = next.inputStrategy?.priority?.IndexOf(lane) ?? -1;
                bool port = next is UnityTransfer t && t.ports != null && t.ports.Any(p => p != null && !p.output && p.element == lane);
                if (k < 0 && !port) continue;
                Undo.RecordObject(next, "Join conveyors");
                if (k >= 0) next.inputStrategy.priority[k] = part;
                if (next is UnityTransfer tr && tr.ports != null)
                    foreach (var p in tr.ports) if (p != null && !p.output && p.element == lane) p.element = part;
                EditorUtility.SetDirty(next);
            }
            return part;
        }

        // the photo-eyes of a split lane: those before the cut stay, those after the module move to the part (their distance
        // from its entry), those under the module are removed (said). The names of the eyes now on the part.
        private static HashSet<string> SplitEyes(UnityLengthLimitedQueue run, UnityLengthLimitedQueue part, float cut, float from, Joint joint)
        {
            var moved = new HashSet<string>(StringComparer.Ordinal);
            foreach (var eye in run.GetComponentsInChildren<UnityLaneSensor>(true).Where(x => x.Lane == run).ToList())
                if (eye.distance > cut) Undo.DestroyObjectImmediate(eye.gameObject);
            if (part == null) return moved;
            foreach (var eye in part.GetComponentsInChildren<UnityLaneSensor>(true).Where(x => x.Lane == part).ToList())
            {
                if (eye.distance < from)
                {
                    if (eye.distance > cut) joint.Notes.Add($"photo-eye '{eye.sensorName}' stood under the module: removed.");
                    Undo.DestroyObjectImmediate(eye.gameObject);
                    continue;
                }
                Undo.RecordObject(eye, "Join conveyors");
                Undo.RecordObject(eye.transform, "Join conveyors");
                eye.distance -= from;
                eye.Snap();
                EditorUtility.SetDirty(eye);
                moved.Add(EyeName(eye));
            }
            return moved;
        }

        private static string EyeName(UnityLaneSensor eye) => string.IsNullOrWhiteSpace(eye.sensorName) ? eye.name : eye.sensorName.Trim();

        // after a split: a reaction to photo-eyes of the run listens to the part where its eyes went (a named eye: the part
        // instead of the run; any eye: the part as well); every other reaction or expression that names the run is listed,
        // left on the upstream part, which keeps the name
        private static void Repoint(UnityLengthLimitedQueue run, UnityLengthLimitedQueue part, HashSet<string> moved, Joint joint)
        {
            if (part == null) return;
            var scene = run.gameObject.scene;
            var kept = new HashSet<string>(run.GetComponentsInChildren<UnityLaneSensor>(true).Where(x => x.Lane == run).Select(EyeName), StringComparer.Ordinal);
            var reactions = UnityCompat.FindAll<UnityReaction>(true).Where(r => r != null && r.gameObject.scene == scene).OrderBy(r => r.name, StringComparer.Ordinal).ToList();
            var handled = new HashSet<UnityReaction>();
            foreach (var r in reactions)
            {
                if (r.sources == null || !r.sources.Contains(run) || !SignalKinds.IsEye(r.signal)) continue;
                string s = (r.sensor ?? "").Trim();
                bool named = s.Length > 0;
                if (named ? !moved.Contains(s) : moved.Count == 0) continue;
                Undo.RecordObject(r, "Join conveyors");
                if (named && !kept.Contains(s)) r.sources[r.sources.IndexOf(run)] = part;
                else if (!r.sources.Contains(part)) r.sources.Add(part);
                EditorUtility.SetDirty(r);
                handled.Add(r);
                joint.Notes.Add(named ? $"reaction '{r.name}' listens to photo-eye '{s}' on '{part.name}' now."
                                      : $"reaction '{r.name}' listens to the photo-eyes of '{part.name}' as well.");
            }
            string quoted1 = $"'{run.name}'", quoted2 = $"\"{run.name}\"";
            var naming = new List<string>();
            foreach (var c in reactions.Where(r => !handled.Contains(r)).Cast<Component>()
                                       .Concat(UnityCompat.FindAll<SElement>(true).Where(e => e != null && e.gameObject.scene == scene)
                                                          .OrderBy(e => e.name, StringComparer.Ordinal)))
            {
                var so = new SerializedObject(c);
                var p = so.GetIterator();
                bool names = false;
                while (!names && p.Next(true))
                    names = p.propertyType == SerializedPropertyType.String && p.stringValue != null && (p.stringValue.Contains(quoted1) || p.stringValue.Contains(quoted2))
                            || c is UnityReaction && p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue == run;
                if (names) naming.Add($"'{c.name}'" + (c is UnityReaction ? " (reaction)" : ""));
            }
            if (naming.Count > 0)
                joint.Notes.Add($"{string.Join(", ", naming.Distinct())} name '{run.name}': it is the upstream part now ('{part.name}' runs on after the module) — check them.");
        }

        // ── geometry and names ──────────────────────────────────────────────

        /// <summary>The centre-line radius of an arc for a lane of <paramref name="width"/> (m). Why: 1.8 lane widths (at
        /// least 0.8 m) keeps a tote or carton on a curve without jamming, the ratio of the usual 90° curves.</summary>
        public static float CurveRadius(float width) => Mathf.Max(0.8f, 1.8f * width);

        // where the line p + t·u meets the line q + s·v (horizontal), or false when they are parallel
        private static bool Meet(Vector3 p, Vector3 u, Vector3 q, Vector3 v, out float t, out float s)
        {
            float den = u.x * v.z - u.z * v.x;
            t = s = 0f;
            if (Mathf.Abs(den) < 1e-6f) return false;
            Vector3 w = q - p;
            t = (w.x * v.z - w.z * v.x) / den;
            s = (w.x * u.z - w.z * u.x) / den;
            return true;
        }

        private static void RequireLevel(Vector3 a, Vector3 b, string pair)
        {
            if (Mathf.Abs(a.y - b.y) > Level)
                throw new ArgumentException($"{pair}: a step of {F(b.y - a.y)} m between the conveying surfaces (a bed height to match, or an " +
                                            "incline). Nothing changed.");
        }

        private static float Speed(SElement e) => e is UnityLengthLimitedQueue q && q.speed > 0f ? q.speed : 1f;

        // a vector laid flat (its height dropped), and a horizontal unit heading
        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
        private static Vector3 Dir(Vector3 v) => Flat(v).normalized;

        // the horizontal right of a heading (the flow's right)
        private static Vector3 RightOf(Vector3 dir) => Vector3.Cross(Vector3.up, Dir(dir));

        private static string Name(Piece p) => p.ToString().ToLowerInvariant();
        private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        private static string Q(string name) => name.Any(char.IsWhiteSpace) ? $"'{name}'" : name;

        // the name, or the first free "name (k)"
        private static string FreeName(string name)
        {
            var taken = new HashSet<string>(UnityCompat.FindAll<SElement>(true).Where(e => e != null).Select(e => e.name));
            if (!taken.Contains(name)) return name;
            for (int k = 2; ; k++)
                if (!taken.Contains($"{name} ({k})")) return $"{name} ({k})";
        }
    }
}
