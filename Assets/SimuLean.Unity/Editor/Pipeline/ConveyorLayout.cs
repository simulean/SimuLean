using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The scene's conveyors as data and what is wrong where they meet. A conveyor body is a Length-Limited Lane drawn by its
    /// own bed (one lane, a straight or shaped <see cref="UnityRollerConveyor"/> child: its centre line's ends at the roller
    /// top, their headings, its width and its model length beside its drawn one) or a Transfer (<see cref="UnityTransfer"/>,
    /// a body of ports). The check looks only at conveyors: at each flow connection between two lanes whose ends are within
    /// <see cref="JointReach"/> (a gap, an overlap, a side offset or a height step over <see cref="Tolerance"/>; a heading
    /// change without a Transfer between them), at each lane connected to a Transfer (its end on its port's edge,
    /// <see cref="PortJoint"/>), at a lane ending or starting on another's side (a side joint without a Transfer), at lanes
    /// whose centre lines cross at one height and at lanes whose model length differs from what is drawn. Each problem's fix
    /// is the joiner's dry run (<see cref="ConveyorJoiner.FixFor"/>). <c>simulean_model section=conveyors</c> answers it,
    /// <c>simulean_validate</c> warns with it. Read-only.
    /// </summary>
    internal static class ConveyorLayout
    {
        /// <summary>Two conveyor ends this close (m) and this level meet; more is a gap, an overlap, an offset or a step.</summary>
        public const float Tolerance = 0.01f;

        /// <summary>Two headings within this (degrees) run on.</summary>
        public const float HeadingTolerance = 2f;

        /// <summary>A connection whose ends are farther apart than this (m) is no joint to close: a jump (<see cref="Jump"/>).</summary>
        public const float JointReach = 3f;

        /// <summary>A lane's end this near (m) to a sorter's outlet, or to its infeed point, is at it: beds and decks have a width.</summary>
        public const float SorterReach = 1f;

        /// <summary>Crossing centre lines this far apart in height (m) pass over each other (an incline, a bridge).</summary>
        public const float CrossingClearance = 0.5f;

        /// <summary>A lane's model length may differ from its drawn centre line by this (m).</summary>
        public const float LengthTolerance = 0.02f;

        /// <summary>Two ends this close (m) touch (a crossing there is a joint, not a conveyor running through another).</summary>
        public const float EndTouch = 0.05f;

        /// <summary>An end this close (m) to another conveyor's end is judged by the end-to-end checks, not as a side joint.
        /// Why: lanes side by side stand at least a tote lane's width (0.56 m) apart, so a closer end is a joint.</summary>
        public const float EndReach = 0.5f;

        /// <summary>An end this far (m) beyond another conveyor's side frame still lands on that side.</summary>
        public const float SideReach = 0.1f;

        /// <summary>Lane: a lane drawn by its own bed; Module: a Transfer (its ports); Machine: a lane that moves its items along a
        /// station's model (a screening machine), judged only where a conveyor meets it.</summary>
        public enum BodyKind { Lane, Module, Machine }

        public enum ProblemKind { MissingCorner, SideJoint, Gap, Overlap, SideOffset, HeightStep, RunsThrough, LengthMismatch, WidthChange, PortMisfit, EmptyPiece, Jump }

        public sealed class Body
        {
            public GameObject Object;
            public string Name;
            public BodyKind Kind;
            public SElement Element;
            /// <summary>A lane's bed.</summary>
            public UnityRollerConveyor Bed;
            public Vector3 Entry, Exit, EntryDir, ExitDir;
            public float Width;
            public readonly List<Vector3> Line = new List<Vector3>();
            /// <summary>A lane's <c>laneLengths[0]</c> and its drawn centre line (m); 0 for a module.</summary>
            public float ModelLength, DrawnLength;
            public override string ToString() => Name;
        }

        public readonly struct Problem
        {
            public readonly ProblemKind Kind;
            public readonly bool Warning;
            public readonly string Text;
            public readonly IReadOnlyList<string> Objects;
            public readonly float Amount;
            /// <summary>The command that clears it, or null.</summary>
            public readonly string Fix;
            /// <summary>A step at a machine that no command clears: the machine, and how much higher than the belt it stands (m;
            /// below 0 = lower). The joints of machines as high share it, so they are warned of once.</summary>
            public readonly (string name, float higher)? Machine;

            public Problem(ProblemKind kind, bool warning, string text, float amount, string fix, params string[] objects)
            {
                Kind = kind; Warning = warning; Text = text; Amount = amount; Fix = fix; Objects = objects; Machine = null;
            }

            internal Problem(Problem p, string machine, float higher)
            {
                this = p;
                Machine = (machine, higher);
            }

            public override string ToString() => Fix != null ? Text + " Fix: " + Fix + "." : Text;
        }

        // ── bodies ──────────────────────────────────────────────────────────

        /// <summary>A lane's own bed (its direct child, the Conveyor preset's <c>Rollers</c>), or null.</summary>
        public static UnityRollerConveyor StraightOf(UnityLengthLimitedQueue lane)
        {
            foreach (Transform child in lane.transform)
                if (child.TryGetComponent(out UnityRollerConveyor r)) return r;
            return null;
        }

        /// <summary>A heading on the floor (unit, y 0), or zero.</summary>
        public static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-10f ? v.normalized : Vector3.zero;
        }

        /// <summary>A lane as a conveyor body (its bed's centre line), or null when it has no bed of its own or several lanes.</summary>
        public static Body LaneBody(UnityLengthLimitedQueue lane)
        {
            if (lane == null || lane.laneLengths == null || lane.laneLengths.Count != 1) return null;
            var bed = StraightOf(lane);
            if (bed == null) return null;
            var body = new Body
            {
                Object = lane.gameObject, Name = lane.name, Kind = BodyKind.Lane, Element = lane, Bed = bed, Width = bed.width,
                ModelLength = (float)lane.GetLaneLengths()[0], DrawnLength = bed.CentreLength,
            };
            if (bed.IsShaped)
            {
                body.Line.AddRange(bed.CentreLineWorld());
                body.EntryDir = Flat(bed.EntryHeadingWorld);
                body.ExitDir = Flat(bed.ExitHeadingWorld);
            }
            else
            {
                var t = bed.transform;
                body.Line.Add(t.TransformPoint(new Vector3(0f, bed.bedHeight, 0f)));
                body.Line.Add(t.TransformPoint(new Vector3(0f, bed.bedHeight, bed.length)));
                body.EntryDir = body.ExitDir = Flat(t.forward);
            }
            body.Entry = body.Line[0];
            body.Exit = body.Line[body.Line.Count - 1];
            return body;
        }

        /// <summary>A Transfer as a body: its centre and run (its ports are read at each joint).</summary>
        public static Body ModuleBody(UnityTransfer t)
        {
            var dir = Flat(t.transform.right);
            return new Body
            {
                Object = t.gameObject, Name = t.name, Kind = BodyKind.Module, Element = t, Width = t.moduleWidth,
                Entry = t.CentreWorld, Exit = t.CentreWorld, EntryDir = dir, ExitDir = dir,
            };
        }

        /// <summary>A lane that moves its items through a station's model as a body: from where it takes them to where it
        /// releases them; null for any other lane.</summary>
        public static Body MachineBody(UnityLengthLimitedQueue lane)
        {
            if (lane == null || lane.laneLengths == null || lane.laneLengths.Count != 1 || lane.speed <= 0f || lane.slotLane
                || StraightOf(lane) != null || lane.GetComponent<StationModel>() == null) return null;
            float length = lane.LaneLength(0);
            lane.PoseOnLane(0, length, out Vector3 entry, out _);
            lane.PoseOnLane(0, 0f, out Vector3 exit, out _);
            var body = new Body { Object = lane.gameObject, Name = lane.name, Kind = BodyKind.Machine, Element = lane, Entry = entry, Exit = exit, ModelLength = length, DrawnLength = length };
            body.Line.Add(entry);
            body.Line.Add(exit);
            body.EntryDir = body.ExitDir = Flat(exit - entry);
            return body;
        }

        /// <summary>The machines that a conveyor feeds, or that feed one.</summary>
        internal static List<Body> Machines(GameObject root, List<Body> bodies)
        {
            var conveyors = new HashSet<SElement>(bodies.Select(b => b.Element));
            var fed = new HashSet<SElement>(bodies.SelectMany(b => b.Element.nextElements).Where(n => n != null));
            return UnityCompat.FindAll<UnityLengthLimitedQueue>(true)
                .Where(l => InScope(l, root) && !conveyors.Contains(l) && (fed.Contains(l) || l.nextElements.Any(n => n != null && conveyors.Contains(n))))
                .OrderBy(l => l.name, StringComparer.Ordinal).Select(MachineBody).Where(b => b != null).ToList();
        }

        /// <summary>The connections of a conveyor whose other end is no body of the check (a station, a rack): 'A' → 'B', those a
        /// team carries over left out.</summary>
        internal static List<string> NotChecked(GameObject root, List<Body> bodies, List<Body> machines, List<UnityCrossBeltSorter> sorters)
        {
            var conveyors = new HashSet<SElement>(bodies.Select(b => b.Element));
            var known = new HashSet<SElement>(conveyors.Concat(machines.Select(m => m.Element)).Concat(sorters));
            var list = new List<string>();
            foreach (var a in UnityCompat.FindAll<SElement>(true).Where(e => InScope(e, root)).OrderBy(e => e.name, StringComparer.Ordinal))
                foreach (var b in a.nextElements.Where(n => n != null).Distinct())
                    if ((conveyors.Contains(a) || conveyors.Contains(b)) && !(known.Contains(a) && known.Contains(b))
                        && !(b.transportBy != null && b.transportBy.IsUsed) && !(a.transportBy != null && a.transportBy.IsUsed))
                        list.Add($"'{a.name}' → '{b.name}'");
            return list;
        }

        // in the active scene (or under root), not an asset
        private static bool InScope(Component c, GameObject root)
            => c != null && c.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(c)
               && (root != null ? c.transform.IsChildOf(root.transform)
                                : c.gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene());

        /// <summary>Every conveyor body of the scene (or under <paramref name="root"/>): the lanes, then the Transfers.</summary>
        public static List<Body> Bodies(GameObject root)
        {
            var bodies = new List<Body>();
            foreach (var lane in UnityCompat.FindAll<UnityLengthLimitedQueue>(true).Where(l => InScope(l, root)).OrderBy(l => l.name, StringComparer.Ordinal))
                if (LaneBody(lane) is Body b) bodies.Add(b);
            foreach (var t in UnityCompat.FindAll<UnityTransfer>(true).Where(t => InScope(t, root)).OrderBy(t => t.name, StringComparer.Ordinal))
                bodies.Add(ModuleBody(t));
            return bodies;
        }

        // ── the check ───────────────────────────────────────────────────────

        private static string F(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        private static string Q(string name) => name.Any(char.IsWhiteSpace) ? $"'{name}'" : name;

        /// <summary>Every problem, warnings first, each kind in the order of the conveyors.</summary>
        public static List<Problem> Check(List<Body> bodies, List<UnityCrossBeltSorter> sorters = null, List<Body> machines = null)
        {
            var list = new List<Problem>();
            var joined = machines == null ? bodies : bodies.Concat(machines).ToList();
            var byElement = joined.Where(b => b.Element != null).GroupBy(b => b.Element).ToDictionary(g => g.Key, g => g.First());
            foreach (var a in joined)
                foreach (var next in a.Element.nextElements.Where(n => n != null).Distinct())
                {
                    if (!byElement.TryGetValue(next, out var b) || (a.Kind == BodyKind.Machine && b.Kind == BodyKind.Machine)) continue;
                    if (a.Kind == BodyKind.Module || b.Kind == BodyKind.Module) list.AddRange(PortJoint(a, b));
                    else list.AddRange(Joint(a, b));
                }
            foreach (var sorter in sorters ?? new List<UnityCrossBeltSorter>()) list.AddRange(SorterJoints(sorter, byElement, bodies));
            list.AddRange(EndsOnSides(bodies));
            list.AddRange(Crossings(bodies));
            foreach (var lane in bodies.Where(b => b.Kind == BodyKind.Lane))
                if (Mathf.Abs(lane.ModelLength - lane.DrawnLength) > LengthTolerance)
                    list.Add(new Problem(ProblemKind.LengthMismatch, true,
                        $"'{lane.Name}' is {F(lane.ModelLength)} m long in the model but drawn {F(lane.DrawnLength)} m (its bed): " +
                        "its transit time and room follow the model.", Mathf.Abs(lane.ModelLength - lane.DrawnLength),
                        $"simulean_set object={Q(lane.Name)} key=laneLengths value={F(lane.DrawnLength)}", lane.Name));
            foreach (var lane in bodies.Where(b => b.Kind == BodyKind.Lane && b.Bed.IsShaped)) list.AddRange(EmptyPieces(lane));
            return list.OrderByDescending(p => p.Warning).ToList();   // stable: each kind keeps its order
        }

        // a piece of a shaped bed without a length: an incline is then a vertical drop, a straight or an arc is not there
        private static IEnumerable<Problem> EmptyPieces(Body lane)
        {
            for (int i = 0; i < lane.Bed.segments.Count; i++)
            {
                var s = lane.Bed.segments[i];
                bool arc = s.kind == ConveyorSegmentKind.Arc;
                if (arc ? s.radius > 0f && s.angle > 0f : s.length > 0f) continue;
                string field = !arc ? "length" : s.radius > 0f ? "angle" : "radius";
                string what = s.kind == ConveyorSegmentKind.Incline ? $"rises {F(s.rise)} m over no length (a vertical drop)" : "is not there";
                yield return new Problem(ProblemKind.EmptyPiece, true, $"'{lane.Name}': segments[{i}] ({s.kind}) has {field} 0 and {what}.", 0f,
                                         $"simulean_set object={Q(PathOf(lane.Bed.transform))} key=segments[{i}].{field} value=<{(field == "angle" ? "degrees" : "m")}>", lane.Name);
            }
        }

        private static string PathOf(Transform t) => SimuLeanCommands.PathOf(t);

        /// <summary>The conveyors standing above the floor whose legs end at their own base: one line for
        /// <c>simulean_validate</c>'s information (right on a platform, legs in the air over an open floor).</summary>
        public static IEnumerable<string> RaisedLegs(GameObject root)
        {
            var raised = Bodies(root).Where(b => b.Kind == BodyKind.Lane && b.Bed.generateLegs && b.Bed.transform.position.y > RaisedBase).ToList();
            if (raised.Count == 0) yield break;
            string names = string.Join(", ", raised.Take(5).Select(b => $"'{b.Name}' ({F(b.Bed.transform.position.y)} m)")) + (raised.Count > 5 ? $" and {raised.Count - 5} more" : "");
            yield return $"conveyors: the legs of {names} end at the conveyor's own base, not at the floor: right on a platform. Over an open " +
                         "floor place it at y 0 and raise bedHeight (its bed) and itemHeight (the conveyor) instead, or set generateLegs=false.";
        }

        /// <summary>A conveyor's base above this (m) stands on something, or in the air.</summary>
        public const float RaisedBase = 0.3f;

        /// <summary>The problem of a lane's joint with a Transfer (<paramref name="a"/> feeds <paramref name="b"/>; one of them
        /// the module): the lane's exit must meet its input port's edge — or its start an output port's — end to end, heading
        /// along the port. Other conveyors at a module are not judged here.</summary>
        public static IEnumerable<Problem> PortJoint(Body a, Body b)
        {
            if ((a.Kind == BodyKind.Module) == (b.Kind == BodyKind.Module)) yield break;
            bool input = b.Kind == BodyKind.Module;
            var t = (UnityTransfer)(input ? b.Element : a.Element);
            var lane = input ? a : b;
            var port = (input ? t.InputPorts() : t.OutputPorts()).FirstOrDefault(p => p.element == lane.Element);
            if (port == null) yield break;
            Vector3 socket = t.Socket(port), dir = Flat(t.transform.rotation * UnityTransfer.Direction(port.heading));
            var d = input ? socket - lane.Exit : lane.Entry - socket;
            if (new Vector2(d.x, d.z).magnitude > JointReach)
            {
                if (Jump(a, b, new Vector2(d.x, d.z).magnitude) is Problem jump) yield return jump;
                yield break;
            }
            float amount;
            string why = input ? Misfit(lane.Exit, lane.ExitDir, socket, dir, out amount) : Misfit(socket, dir, lane.Entry, lane.EntryDir, out amount);
            if (why == null) yield break;
            yield return new Problem(ProblemKind.PortMisfit, true,
                $"'{a.Name}' → '{b.Name}': the lane does not meet its port on '{t.name}' end to end — {why}.", amount,
                ConveyorJoiner.FixFor(a.Element, b.Element), a.Name, b.Name);
        }

        /// <summary>The problems of the joint where lane <paramref name="a"/> hands its items to lane <paramref name="b"/>.</summary>
        public static IEnumerable<Problem> Joint(Body a, Body b)
        {
            var d = b.Entry - a.Exit;
            float flat = new Vector2(d.x, d.z).magnitude;
            if (flat > JointReach)
            {
                // an end on the other's side is a side joint (EndsOnSides), however far its start is
                float near = Mathf.Min(Nearest(b, a.Exit).dist, Nearest(a, b.Entry).dist);
                if (near > Mathf.Max(a.Width, b.Width) / 2f + SideReach && Jump(a, b, flat) is Problem jump) yield return jump;
                yield break;
            }
            string pair = $"'{a.Name}' → '{b.Name}'";
            float angle = Vector3.SignedAngle(a.ExitDir, b.EntryDir, Vector3.up);
            if (Mathf.Abs(angle) > HeadingTolerance)
            {
                yield return new Problem(ProblemKind.MissingCorner, true,
                    $"{pair} meet with a heading change of {angle:0}° without a Transfer between them (ends {F(flat)} m apart): a corner " +
                    "Transfer joins them (the way through both keeps its length), or an arc at the start of the lane after (simulean_connect piece=curve).", Mathf.Abs(angle),
                    ConveyorJoiner.FixFor(a.Element, b.Element), a.Name, b.Name);
                yield break;
            }
            float along = Vector3.Dot(d, a.ExitDir);
            float side = Vector3.Dot(d, Vector3.Cross(Vector3.up, a.ExitDir));
            // the fix is the connect that clears the joint, tried as a dry run: the check proposes nothing connect refuses
            bool needsFix = Mathf.Abs(along) > Tolerance || Mathf.Abs(side) > Tolerance;
            string fix = needsFix ? ConveyorJoiner.FixFor(a.Element, b.Element) : null;
            if (along > Tolerance)
                yield return new Problem(ProblemKind.Gap, true, $"{pair}: a gap of {F(along)} m between the two conveyors.", along, fix, a.Name, b.Name);
            else if (along < -Tolerance)
                yield return new Problem(ProblemKind.Overlap, true, $"{pair}: the conveyors overlap by {F(-along)} m.", -along, fix, a.Name, b.Name);
            if (Mathf.Abs(side) > Tolerance)
                yield return new Problem(ProblemKind.SideOffset, true,
                    $"{pair}: offset {F(Mathf.Abs(side))} m sideways ({SideOf(side)} of the flow).", Mathf.Abs(side),
                    fix, a.Name, b.Name);
            if (Mathf.Abs(d.y) > Tolerance)
            {
                var step = new Problem(ProblemKind.HeightStep, true,
                    $"{pair}: a step of {F(d.y)} m between the roller tops (a lane's bed height to match, or an incline missing).", Mathf.Abs(d.y),
                    ToTheMachine(a, b, d.y), a.Name, b.Name);
                bool from = a.Kind == BodyKind.Machine, to = b.Kind == BodyKind.Machine;
                yield return step.Fix != null || from == to ? step : new Problem(step, from ? a.Name : b.Name, from ? -d.y : d.y);
            }
            if (a.Width > 0f && b.Width > 0f && Mathf.Abs(a.Width - b.Width) > 2f * Tolerance)
                yield return new Problem(ProblemKind.WidthChange, false, $"{pair}: the width changes from {F(a.Width)} to {F(b.Width)} m.",
                    Mathf.Abs(a.Width - b.Width), null, a.Name, b.Name);
        }

        // what takes a step at a machine off: the belt's height, which is free, never the machine's; none when the belt's other end meets a
        // conveyor too, where the step would only go. A belt that stands on the floor stays on it: its rollers go up or down on their legs
        // and its items with them. It is moved when it is off the floor already, or by so little that it still counts as standing on it.
        private static string ToTheMachine(Body a, Body b, float step)
        {
            if ((a.Kind == BodyKind.Machine) == (b.Kind == BodyKind.Machine)) return null;
            bool before = b.Kind == BodyKind.Machine;
            var belt = before ? a : b;
            bool Conveyor(SElement e) => e is UnityLengthLimitedQueue || e is UnityTransfer || e is UnityCrossBeltSorter;
            if (before ? UnityCompat.FindAll<SElement>().Any(e => Conveyor(e) && !Carried(e) && e.nextElements.Contains(belt.Element))
                       : !Carried(belt.Element) && belt.Element.nextElements.Any(Conveyor)) return null;
            float up = before ? step : -step, y = belt.Object.transform.position.y;
            string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            if (belt.Bed == null || y > RaisedBase || Mathf.Abs(y + up) <= LayoutCheck.FloatHeight) return $"simulean_move object={Q(belt.Name)} y={N(y + up)}";
            if (belt.Bed.bedHeight + up < 0.05f) return null;   // no bed is that low
            string Set(GameObject go, string key, float value) => $"{{\"op\": \"set\", \"object\": {Newtonsoft.Json.JsonConvert.ToString(PathOf(go.transform))}, \"key\": \"{key}\", \"value\": {N(value)}}}";
            return $"simulean_apply operations=[{Set(belt.Bed.gameObject, "bedHeight", belt.Bed.bedHeight + up)}, " +
                   $"{Set(belt.Object, "itemHeight", ((UnityLengthLimitedQueue)belt.Element).itemHeight + up)}]";
        }

        // what leaves it is carried by a team, to its next elements
        private static bool Carried(SElement from) => from.transportBy != null && from.transportBy.IsUsed;

        /// <summary>A connection between two conveyors that do not meet: the items are at the second one the moment they leave
        /// the first, so the way between them is missing from their time as well as from the picture. Null when a team carries
        /// them (<c>transportBy</c> of the first: the one that sends).</summary>
        private static Problem? Jump(Body from, Body to, float distance)
        {
            if (Carried(from.Element)) return null;
            return new Problem(ProblemKind.Jump, true,
                $"'{from.Name}' → '{to.Name}': {F(distance)} m apart, with nothing between them: the items jump there in no time. Lay the conveyor " +
                "that is missing (simulean_add_element type=Conveyor route=), move one to the other, or let a team carry them (transportBy of the first).",
                distance, null, from.Name, to.Name);
        }

        /// <summary>The sorters of the scene (or under <paramref name="root"/>).</summary>
        public static List<UnityCrossBeltSorter> Sorters(GameObject root)
            => UnityCompat.FindAll<UnityCrossBeltSorter>(true).Where(s => InScope(s, root)).OrderBy(s => s.name, StringComparer.Ordinal).ToList();

        /// <summary>The conveyors a sorter feeds, each at its outlet, and those that feed it, at its infeed point: the ones that
        /// stand farther than <see cref="SorterReach"/> from it.</summary>
        private static IEnumerable<Problem> SorterJoints(UnityCrossBeltSorter sorter, Dictionary<SElement, Body> byElement, List<Body> bodies)
        {
            var ends = sorter.OutletsWorld();
            if (ends == null) yield break;   // it cannot be built: its own error says why
            for (int k = 0; k < ends.Count; k++)
            {
                bool reject = k == ends.Count - 1;
                var next = reject ? sorter.rejectTo : k < sorter.nextElements.Count ? sorter.nextElements[k] : null;
                if (next == null || !byElement.TryGetValue(next, out var lane) || lane.Kind != BodyKind.Lane) continue;
                var d = lane.Entry - ends[k];
                float apart = new Vector2(d.x, d.z).magnitude;
                string outlet = reject ? $"{sorter.name}' (its reject) → '{lane.Name}" : $"{sorter.name}' (outlet {k + 1}) → '{lane.Name}";
                if (apart > SorterReach && !Carried(sorter))
                    yield return new Problem(ProblemKind.Jump, true,
                        $"'{outlet}': the conveyor starts {F(apart)} m from the outlet, at {F(ends[k].x)}, {F(ends[k].z)}: the items jump there in no time. " +
                        "Start it at the outlet, or move the outlet (chutePositions).", apart, null, sorter.name, lane.Name);
            }
            foreach (var lane in bodies.Where(b => b.Kind == BodyKind.Lane && b.Element.nextElements.Contains(sorter)))
            {
                var at = sorter.InfeedWorld();
                var d = at - lane.Exit;
                float apart = new Vector2(d.x, d.z).magnitude - sorter.beltWidth / 2f;
                if (apart > SorterReach && !Carried(lane.Element))
                    yield return new Problem(ProblemKind.Jump, true,
                        $"'{lane.Name}' → '{sorter.name}': the conveyor ends {F(apart)} m from the sorter's infeed point, at {F(at.x)}, {F(at.z)}: the items " +
                        "jump there in no time. End it there, or move the point (inductionPosition).", apart, null, lane.Name, sorter.name);
            }
        }

        private static string SideOf(float side) => side > 0f ? "right" : "left";   // Cross(up, heading) points to the flow's right

        /// <summary>
        /// How the end of one stretch (its end face's centre <paramref name="exit"/>, heading <paramref name="exitDir"/>) and
        /// the start of the next (<paramref name="entry"/>, <paramref name="entryDir"/>) fail to meet end to end, or null when
        /// they meet: the end faces' centres within <see cref="Tolerance"/> along the flow, across it and in height, and the
        /// headings parallel within <see cref="HeadingTolerance"/>. <paramref name="amount"/>: how far apart the two centres are.
        /// </summary>
        public static string Misfit(Vector3 exit, Vector3 exitDir, Vector3 entry, Vector3 entryDir, out float amount)
        {
            var d = entry - exit;
            float along = Vector3.Dot(d, exitDir), side = Vector3.Dot(d, Vector3.Cross(Vector3.up, exitDir));
            float angle = Vector3.SignedAngle(exitDir, entryDir, Vector3.up);
            amount = Mathf.Max(new Vector2(d.x, d.z).magnitude, Mathf.Abs(d.y));
            var parts = new List<string>();
            bool turned = Mathf.Abs(angle) > HeadingTolerance;
            if (turned)
                parts.Add(Mathf.Abs(Mathf.Abs(angle) - 90f) <= HeadingTolerance ? $"at {angle:0}° to each other, one meeting the other's side"
                                                                                 : $"{angle:0}° apart in heading");
            if (Mathf.Abs(side) > Tolerance)
                parts.Add(turned ? $"{F(Mathf.Abs(side))} m to the {SideOf(side)}"
                                 : $"side by side, {F(Mathf.Abs(side))} m to the {SideOf(side)} of the flow (an S-join)");
            if (along > Tolerance) parts.Add($"a gap of {F(along)} m");
            else if (along < -Tolerance) parts.Add($"overlapping by {F(-along)} m");
            if (Mathf.Abs(d.y) > Tolerance) parts.Add($"a step of {F(d.y)} m");
            return parts.Count == 0 ? null : string.Join(", ", parts);
        }

        // a lane's two ends: where, and the heading out of it (an entry's outward heading is against the flow)
        private static IEnumerable<(Vector3 at, Vector3 outward, string end)> Ends(Body b)
        {
            yield return (b.Entry, -b.EntryDir, "start");
            yield return (b.Exit, b.ExitDir, "end");
        }

        // the point of a lane's centre line nearest to p (on the floor), with the line's heading there and the distance
        private static (Vector3 point, Vector3 dir, float dist) Nearest(Body b, Vector3 p)
        {
            var best = (point: b.Line[0], dir: Vector3.zero, dist: float.MaxValue);
            for (int i = 0; i + 1 < b.Line.Count; i++)
            {
                Vector3 q1 = b.Line[i], q2 = b.Line[i + 1];
                var s = P(q2) - P(q1);
                if (s.sqrMagnitude < 1e-8f) continue;
                float u = Mathf.Clamp01(Vector2.Dot(P(p) - P(q1), s) / s.sqrMagnitude);
                var at = Vector3.Lerp(q1, q2, u);
                float dist = (P(p) - P(at)).magnitude;
                if (dist < best.dist) best = (at, Flat(q2 - q1), dist);
            }
            return best;
        }

        /// <summary>
        /// Each lane end that lands on another lane's side away from its ends — within that lane's half width plus
        /// <see cref="SideReach"/> of its centre line, heading across it (more than 45° off its line), at one height
        /// (<see cref="CrossingClearance"/>), the nearest point of its centre line farther than <see cref="EndReach"/> from its
        /// ends and more than <see cref="EndTouch"/> off it (on it, the lanes run through each other): a side joint without a
        /// Transfer, which the connect lays (a merge from the lane that ends there, a divert to the lane that starts there).
        /// </summary>
        public static IEnumerable<Problem> EndsOnSides(List<Body> bodies)
        {
            var lanes = bodies.Where(b => b.Kind == BodyKind.Lane && b.Line.Count >= 2).ToList();
            foreach (var a in lanes)
                foreach (var (at, outward, end) in Ends(a))
                    foreach (var x in lanes)
                    {
                        if (x == a) continue;
                        var (point, dir, dist) = Nearest(x, at);
                        if (dir == Vector3.zero || dist <= EndTouch || Mathf.Abs(point.y - at.y) > CrossingClearance) continue;
                        if (dist > x.Width / 2f + SideReach) continue;
                        float across = Vector3.Angle(outward, dir);
                        if (across < 45f || across > 135f) continue;   // alongside it: conveyors side by side
                        float fromEnds = Ends(x).Min(e => (P(e.at) - P(point)).magnitude);
                        if (fromEnds <= EndReach) continue;
                        var (up, down) = end == "end" ? (a, x) : (x, a);
                        yield return new Problem(ProblemKind.SideJoint, true,
                            $"The {end} of '{a.Name}' lands on the side of '{x.Name}' ({F(dist)} m from its centre line, {F(fromEnds)} m from " +
                            $"its nearest end): a side joint without a Transfer (the connect splits '{x.Name}' round one).", dist,
                            ConveyorJoiner.FixFor(up.Element, down.Element), a.Name, x.Name);
                    }
        }

        /// <summary>Lanes whose centre lines cross (or lie along each other) at one height, other than at a joint.</summary>
        public static IEnumerable<Problem> Crossings(List<Body> bodies)
        {
            var lanes = bodies.Where(b => b.Kind == BodyKind.Lane && b.Line.Count >= 2).ToList();
            for (int i = 0; i < lanes.Count; i++)
                for (int j = i + 1; j < lanes.Count; j++)
                {
                    var a = lanes[i];
                    var b = lanes[j];
                    if (Linked(a, b)) continue;
                    if (FirstCrossing(a, b) is Vector3 at)
                        yield return new Problem(ProblemKind.RunsThrough, true,
                            $"'{a.Name}' and '{b.Name}' run through each other at ({F(at.x)}, {F(at.z)}): move one, or join them " +
                            "(simulean_connect: a side Transfer where one ends on the other's side).", 0f, null, a.Name, b.Name);
                }
        }

        private static bool Linked(Body a, Body b)
            => a.Element.nextElements.Contains(b.Element) || b.Element.nextElements.Contains(a.Element);

        private static float Cross2(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        private static Vector2 P(Vector3 v) => new Vector2(v.x, v.z);

        private static bool AtEnd(Body body, Vector3 p)
            => (P(body.Entry) - P(p)).magnitude <= EndTouch || (P(body.Exit) - P(p)).magnitude <= EndTouch;

        // where two lanes' centre lines first cross or lie along each other at one height (ends touching end to end are a
        // joint, not a crossing), or null
        private static Vector3? FirstCrossing(Body a, Body b)
        {
            for (int i = 0; i + 1 < a.Line.Count; i++)
                for (int j = 0; j + 1 < b.Line.Count; j++)
                {
                    Vector3 p1 = a.Line[i], p2 = a.Line[i + 1], q1 = b.Line[j], q2 = b.Line[j + 1];
                    Vector2 r = P(p2) - P(p1), s = P(q2) - P(q1), w = P(q1) - P(p1);
                    float rr = r.magnitude, ss = s.magnitude;
                    if (rr < 1e-4f || ss < 1e-4f) continue;
                    float denom = Cross2(r, s);
                    Vector3 at;
                    float ya, yb;
                    if (Mathf.Abs(denom) <= 1e-4f * rr * ss)
                    {
                        // parallel: along each other when on one line (within a few centimetres) for more than a touch
                        if (Mathf.Abs(Cross2(r, w)) / rr > 0.1f) continue;
                        float t0 = Vector2.Dot(w, r) / (rr * rr), t1 = Vector2.Dot(P(q2) - P(p1), r) / (rr * rr);
                        float lo = Mathf.Max(0f, Mathf.Min(t0, t1)), hi = Mathf.Min(1f, Mathf.Max(t0, t1));
                        if ((hi - lo) * rr <= EndTouch) continue;
                        float tm = (lo + hi) / 2f;
                        at = Vector3.Lerp(p1, p2, tm);
                        ya = at.y;
                        float u = Vector2.Dot(P(at) - P(q1), s) / (ss * ss);
                        yb = Mathf.Lerp(q1.y, q2.y, Mathf.Clamp01(u));
                    }
                    else
                    {
                        float t = Cross2(w, s) / denom, u = Cross2(w, r) / denom;
                        if (t < 0f || t > 1f || u < 0f || u > 1f) continue;
                        at = Vector3.Lerp(p1, p2, t);
                        ya = at.y;
                        yb = Mathf.Lerp(q1.y, q2.y, u);
                        if (AtEnd(a, at) && AtEnd(b, at)) continue;   // end to end: a joint
                    }
                    if (Mathf.Abs(ya - yb) > CrossingClearance) continue;
                    return at;
                }
            return null;
        }

        // ── the answer (simulean_model section=conveyors) ───────────────────

        /// <summary>The problems a compact answer lists (the rest are counted: <c>problems=only</c> lists them all).</summary>
        public const int ProblemsShown = 30;

        private static float[] V(Vector3 v) => new[] { R(v.x), R(v.y), R(v.z) };
        private static float R(float v) => Mathf.Round(v * 1000f) / 1000f;
        private static float Heading(Vector3 dir) => Mathf.Round(Mathf.Atan2(dir.z, dir.x) * Mathf.Rad2Deg * 10f) / 10f;

        // a bed's shape in words: its segments, or one straight
        private static List<string> ShapeOf(UnityRollerConveyor bed)
            => bed.Shape.Select(s => s.kind == ConveyorSegmentKind.Arc ? $"arc {s.angle:0.#}° {(s.right ? "right" : "left")} r {F(s.radius)} m"
                                   : s.kind == ConveyorSegmentKind.Incline ? $"incline {F(s.length)} m rising {F(s.rise)} m"
                                   : $"straight {F(s.length)} m").ToList();

        /// <summary><c>simulean_model section=conveyors</c>: a summary line and the problems (each with the command that
        /// clears it); the rows (each conveyor's ends, headings, width, lengths and shape; a Transfer's ports) with
        /// <paramref name="objects"/> or <paramref name="full"/>.</summary>
        public static Dictionary<string, object> Answer(GameObject root, string objects, string problems, bool full)
        {
            string mode = (problems ?? "").Trim().ToLowerInvariant();
            if (mode != "" && mode != "only" && mode != "none")
                throw new ArgumentException($"problems: '{problems}' is not only or none (empty = the problems, and the rows when asked).");
            var bodies = Bodies(root);
            var named = SimuLeanCommands.NameList(objects);
            HashSet<string> only = null;
            if (named.Count > 0)
            {
                var names = new HashSet<string>(bodies.Select(b => b.Name));
                foreach (var n in named)
                    if (!names.Contains(n))
                        throw new ArgumentException($"objects: '{n}' is not a conveyor (a lane drawn by its own bed, or a Transfer)." +
                                                    SimuLean.Serialization.NameSuggestions.DidYouMean(n, names));
                only = new HashSet<string>(named);
            }
            var sorters = Sorters(root);
            var machines = Machines(root, bodies);
            var notChecked = NotChecked(root, bodies, machines, sorters);
            var found = Check(bodies, sorters, machines).Where(p => only == null || p.Objects.Any(only.Contains)).ToList();
            var ends = bodies.Concat(machines).ToList();
            int joints = ends.Sum(a => a.Element.nextElements.Count(n => n != null && ends.Any(b => b.Element == n && (a.Kind != BodyKind.Machine || b.Kind != BodyKind.Machine))));
            int warnings = found.Count(p => p.Warning);
            string summary = $"{bodies.Count(b => b.Kind == BodyKind.Lane)} conveyor lanes, {bodies.Count(b => b.Kind == BodyKind.Module)} Transfer modules; " +
                             $"{joints} joints; {(warnings > 0 ? warnings + " problems" : notChecked.Count > 0 ? "no problems in them" : "no problems")}" +
                             (found.Count > warnings ? $" (+{found.Count - warnings} notes)" : "") +
                             (notChecked.Count == 0 ? "" : $"; {notChecked.Count} connection{(notChecked.Count == 1 ? "" : "s")} not checked, with what is no conveyor: " +
                                                           string.Join(", ", notChecked.Take(5)) + (notChecked.Count > 5 ? $" and {notChecked.Count - 5} more" : ""));
            bool rows = mode != "only" && (only != null || full || mode == "none");
            var answer = new Dictionary<string, object> { ["conveyors"] = summary + (rows || mode == "only" ? "" : "; rows: objects='A;B' or detail=full") };
            if (mode != "none" && found.Count > 0)
            {
                bool all = mode == "only" || full || only != null;
                var shown = all ? found : found.Take(ProblemsShown).ToList();
                var list = shown.Select(p => full
                    ? (object)new Dictionary<string, object>
                    {
                        ["kind"] = p.Kind.ToString(), ["severity"] = p.Warning ? "warning" : "info", ["text"] = p.Text,
                        ["objects"] = p.Objects.ToList(), ["fix"] = p.Fix,
                    }
                    : p.ToString()).ToList();
                if (shown.Count < found.Count) list.Add($"… {found.Count - shown.Count} more: problems=only lists them all.");
                answer["problems"] = list;
            }
            if (!rows) return answer;
            answer["objects"] = bodies.Where(b => only == null || only.Contains(b.Name)).Select(b =>
            {
                var row = new Dictionary<string, object>
                {
                    ["name"] = b.Name, ["kind"] = b.Kind.ToString(), ["entry"] = V(b.Entry), ["exit"] = V(b.Exit),
                    ["entryHeading"] = Heading(b.EntryDir), ["exitHeading"] = Heading(b.ExitDir),
                };
                if (b.Width > 0f) row["width"] = R(b.Width);
                if (b.Kind == BodyKind.Module && b.Element is UnityTransfer t)
                    row["ports"] = t.InputPorts().Concat(t.OutputPorts())
                                    .Select(p => $"{(p.output ? "out" : "in")} '{(p.element != null ? p.element.name : "?")}' heading {p.heading:0.#}° at {string.Join(", ", V(t.Socket(p)))}")
                                    .ToList();
                if (b.Kind == BodyKind.Lane)
                {
                    row["length"] = new Dictionary<string, object> { ["model"] = R(b.ModelLength), ["drawn"] = R(b.DrawnLength) };
                    row["shape"] = ShapeOf(b.Bed);
                }
                return (object)row;
            }).ToList();
            return answer;
        }

        /// <summary>The conveyor problems as <c>simulean_validate</c> warns them (warnings only, each with its fix; the joints of
        /// machines that stand as much higher or lower than their belts, once).</summary>
        public static IEnumerable<string> Warnings(GameObject root)
        {
            var bodies = Bodies(root);
            return Check(bodies, Sorters(root), Machines(root, bodies)).Where(p => p.Warning).Select((p, i) => (p, i))
                .GroupBy(x => x.p.Machine.HasValue ? F(x.p.Machine.Value.higher) : "#" + x.i).Select(g => "conveyors: " + Told(g.Select(x => x.p).ToList()));
        }

        private static string Told(List<Problem> same)
        {
            if (same.Count == 1) return same[0].ToString();
            var machines = same.Select(p => p.Machine.Value.name).Distinct().ToList();
            float higher = same[0].Machine.Value.higher;
            return $"{same.Count} joints with the same step: {string.Join(", ", machines.Take(5).Select(n => $"'{n}'"))}{(machines.Count > 5 ? $" and {machines.Count - 5} more" : "")} " +
                   $"{(machines.Count == 1 ? "carries its" : "carry their")} items {F(Mathf.Abs(higher))} m {(higher > 0f ? "higher" : "lower")} than the roller tops of the conveyors that meet {(machines.Count == 1 ? "it" : "them")} " +
                   $"(for example '{same[0].Objects[0]}' → '{same[0].Objects[1]}'; a lane's bed height to match, or an incline missing).";
        }
    }
}
