using System.Collections.Generic;
using UnityEngine;
using SimuLean.Resources;

namespace SimuLean.Unity
{
    /// <summary>How a riding buffer with ride sockets draws its carriers' hand-overs (<see cref="UnityQueue.rideHandOver"/>).
    /// </summary>
    public enum RideHandOver
    {
        /// <summary>The carrier holds the load for its whole load / unload step; it appears on the socket at the hand-over.</summary>
        Off,
        /// <summary>A carrier setting a load down here: the load rises from the carrier's deck to its socket over the unload step.</summary>
        SetDown,
        /// <summary>A carrier taking a load from here: the load comes down from its socket to the carrier's deck over the load step.</summary>
        PickUp,
        /// <summary>Both.</summary>
        Both,
    }

    /// <summary>
    /// Where a buffer riding on a team member (<see cref="Element.Ride"/>: a quay crane's platform) draws its items when it
    /// names sockets of the member's model (<see cref="UnityQueue.rideSockets"/>): item <c>i</c> (in the buffer's order) on
    /// socket <c>i</c> of the member's view, in the socket's frame (its bottom on the socket, along the socket's Z — a
    /// container's frame), the items beyond the last socket stacked on it; so two buffers on one member (a platform's
    /// discharge and load sides) keep their own places, and both follow the member as its view moves. The member's view is
    /// found among the teams' <see cref="UnityResourceTeam.MemberViews"/> (searched only when asked, at an item event, not
    /// each frame); without it — members not shown, a socket missing — the buffer's own layout draws. The items are laid
    /// again whenever a socket moves — the member's whole view, or only the part of it that carries the sockets (a quay
    /// crane's bridge, which travels along the rail while the crane's root stands still). A carrier setting a load down on
    /// the buffer is told where it will rest (<see cref="RestOf"/>, <see cref="IItemRestPlace"/>); the carriers'
    /// hand-overs can be drawn (<see cref="StepHandOver"/>), with a part of the member's model lifting the load
    /// (<see cref="LifterRig"/>). Drawing only.
    /// </summary>
    public sealed class RideSocketLayout
    {
        private object member;          // the engine member last resolved
        private Transform view;         // its view
        private bool searched;          // searched for it since the last reset
        // where the sockets stood when the items were last placed (the first and the last socket: they ride on one part)
        private Vector3 placedFirst = new Vector3(float.NaN, 0f, 0f), placedLast;
        private Quaternion placedRot;
        private readonly List<Transform> sockets = new List<Transform>();
        private readonly List<string> socketNames = new List<string>();
        private readonly Dictionary<GameObject, (float lift, float height)> measured = new Dictionary<GameObject, (float, float)>();

        /// <summary>The member's view the items are drawn on (null: none found).</summary>
        public Transform MemberView => view;
        /// <summary>The sockets found on it, in the order named (a name not found is left out).</summary>
        public IReadOnlyList<Transform> Sockets => sockets;

        /// <summary>A new run: the member is looked up again.</summary>
        public void Reset()
        {
            member = null; view = null; searched = false; placedFirst = new Vector3(float.NaN, 0f, 0f);
            sockets.Clear(); socketNames.Clear(); measured.Clear(); claims.Clear(); reachFrom.Clear();
            // a lifter left down by the last run stands at its rest again (its view may be gone with that run)
            if (lifter != null && lifter.Part != null) lifter.Rest();
            lifter = null; lifterName = null;
        }

        /// <summary>Takes <paramref name="memberView"/> as the view of <paramref name="engineMember"/> without searching the
        /// teams for it (a caller that knows it; the tests).</summary>
        public void UseView(object engineMember, Transform memberView)
        {
            member = engineMember; view = memberView; searched = true;
            socketNames.Clear(); sockets.Clear();
            placedFirst = new Vector3(float.NaN, 0f, 0f);
        }

        /// <summary>
        /// Draws <paramref name="owner"/>'s items on the sockets <paramref name="names"/> of the view of the member
        /// <paramref name="element"/> rides on; <paramref name="search"/> lets it look the view up (at an item event).
        /// False when it did not draw them (no ride, no view, no socket): the caller's layout draws.
        /// </summary>
        public bool Place(SElement owner, Element element, IList<string> names, bool search)
        {
            if (names == null || names.Count == 0 || element?.Ride == null) return false;
            var m = element.Ride.Member;
            if (!ReferenceEquals(m, member) || view == null)
            {
                if (!search && ReferenceEquals(m, member) && searched) return false;
                member = m; searched = true;
                view = MemberViewOf(m);
                socketNames.Clear();
            }
            if (view == null) return false;
            if (!SameNames(names)) FindSockets(view, names);
            if (sockets.Count == 0) return false;
            // between item events only a moving member moves its items: its sockets, which may ride on a part of its view
            // that moves while the view's root stands still (a quay crane's bridge along its rail)
            sockets[0].GetPositionAndRotation(out Vector3 first, out Quaternion rot);
            Vector3 last = sockets[sockets.Count - 1].position;
            if (!search && first == placedFirst && last == placedLast && rot == placedRot) return true;
            placedFirst = first; placedLast = last; placedRot = rot;
            // one still on its carrier (being set down) or driven by the stage: placed again at the next frame, not only
            // when the member moves
            if (!PlaceOn(owner, sockets, Items(element), measured)) placedFirst = new Vector3(float.NaN, 0f, 0f);
            return true;
        }

        /// <summary>
        /// Where <paramref name="item"/>, set down by <paramref name="carrier"/> at <paramref name="node"/>, will rest on
        /// this buffer's sockets (its pivot): on its own socket when it is in the buffer already, else on the next free one
        /// (stacked on the last one beyond it) — so a crane lowers it onto its platform, not onto the ground under it. Only
        /// for a load meant for this buffer: <paramref name="node"/> is one of its ride's places and the carrier's task
        /// delivers into it — its requester's output reaches the buffer (a ship's storage feeding the platform that rides
        /// on its crane), or, with no requester, the carrier is the member it rides on. False otherwise, or before the
        /// sockets are found.
        /// </summary>
        public bool RestOf(Element element, Item item, string node, TaskExecutor carrier, out Vector3 pivot)
        {
            pivot = default;
            if (element?.Ride == null || item == null || node == null || carrier == null || view == null || sockets.Count == 0) return false;
            if (!ContainsNode(element.Ride.Nodes, node) || !DeliversInto(carrier, element)) return false;
            int index = IndexOf(element, item);
            if (index < 0) index = Count(element);
            (float lift, float height) m = item.vItem is GameObject go && go != null ? Measure(go) : (0f, 0f);
            var s = sockets[Mathf.Min(index, sockets.Count - 1)];
            pivot = s.position + s.up * (m.lift + StackedBelow(element, index, m.height));
            return true;
        }

        private static bool ContainsNode(IReadOnlyList<string> nodes, string node)
        {
            for (int i = 0; i < nodes.Count; i++) if (nodes[i] == node) return true;
            return false;
        }

        // the carrier's task delivers into `element`: its requester sends there (the storage the crane works for), else the
        // carrier is the member the element rides on
        private static bool DeliversInto(TaskExecutor carrier, Element element) => ItemRestPlaces.DeliversInto(carrier, element);

        private static IEnumerable<Item> Items(Element element) => element is ItemsQueue q ? q.GetItems() : (IEnumerable<Item>)System.Array.Empty<Item>();

        /// <summary>
        /// Puts <paramref name="items"/> (in order) on <paramref name="sockets"/>: item i on socket i, its bottom on the socket
        /// and its frame the socket's (a load with a heading of its own keeps it, <see cref="ItemHeading"/>), those beyond the
        /// last socket stacked on it. Skips an item a member carries or the visual stage drives — it keeps its socket, so the
        /// others do not shift while it is handed over; writes only what moved. False when it skipped one.
        /// </summary>
        public static bool PlaceOn(SElement owner, IReadOnlyList<Transform> sockets, IEnumerable<Item> items,
                                   Dictionary<GameObject, (float lift, float height)> measured = null)
        {
            if (sockets == null || sockets.Count == 0) return true;
            if (Application.isPlaying && UnityElementLabel.HidesItemsOf(owner)) return true;
            bool complete = true;
            int i = 0;
            float above = 0f;   // on the last socket: the height of the items stacked there so far
            foreach (Item it in items)
            {
                int k = i++;
                if (!(it?.vItem is GameObject go) || go == null) continue;
                if (UnityVehicleAnimator.DrawsOnCarrier(it) || VisualStage.Drives(it, owner)) { complete = false; continue; }
                if (measured == null || !measured.TryGetValue(go, out var m))
                {
                    bool person = go.GetComponent<PersonAnimator>() != null;
                    m = (person ? 0f : ItemVisuals.PivotHeight(go), ItemVisuals.SizeOf(go).y);
                    if (measured != null) measured[go] = m;
                }
                var s = sockets[Mathf.Min(k, sockets.Count - 1)];
                float stacked = k >= sockets.Count - 1 ? above : 0f;
                if (k >= sockets.Count - 1) above += m.height;
                Vector3 pos = s.position + s.up * (m.lift + stacked);
                var tr = go.transform;
                tr.GetPositionAndRotation(out Vector3 was, out Quaternion wasRot);
                Quaternion rot = ItemHeading.InPlace(go, s.rotation);
                if ((was - pos).sqrMagnitude > 1e-10f || Mathf.Abs(Quaternion.Dot(wasRot, rot)) < 0.9999999f) tr.SetPositionAndRotation(pos, rot);
            }
            return complete;
        }

        /// <summary>The share of a load / unload step the lift takes, from its start (the carrier settles first and the
        /// lift ends a little before the step does). With a lifter part the load moves over <see cref="LifterReachTo"/>–
        /// <see cref="LifterCarryTo"/> instead.</summary>
        public const float LiftFrom = 0.1f, LiftTo = 0.9f;
        /// <summary>The share of the lift's way spent going straight up (or down) before it moves across to the socket.</summary>
        public const float RiseShare = 0.7f;
        /// <summary>With a lifter part (<see cref="UnityQueue.rideLifter"/>): the share of the step it takes to reach the load
        /// (over it, then down to its top), the load carried until <see cref="LifterCarryTo"/>, then the lifter hoisted
        /// clear of it.</summary>
        public const float LifterReachTo = 0.25f, LifterCarryTo = 0.85f;

        /// <summary>
        /// Draws the hand-overs of the carriers working at this buffer now (<paramref name="mode"/>): a carrier that began an
        /// unload at the ride's place (<see cref="ElementRide.CurrentNode"/>; kept for the whole step, if the member moves on
        /// meanwhile) — its load goes up from the carrier's deck to the place it will take, after the items there and the
        /// loads set down before it —, a carrier loading one of the buffer's items — it comes down from its place to the deck.
        /// Straight up first, then across (a crane's trolley lifting it), eased, over the step's <see cref="LiftFrom"/>–
        /// <see cref="LiftTo"/>; so the carrier is seen to stay under the crane until the load is up. With a
        /// <paramref name="lifterPart"/> (a node of the member's model: a quay crane's portal trolley, <see cref="LifterRig"/>)
        /// the load is lifted by it: the part travels over the load and goes down to its top (to
        /// <see cref="LifterReachTo"/> of the step), the load hangs from it on the same way up and across (to
        /// <see cref="LifterCarryTo"/>), then the part is hoisted clear; the reverse for a pick-up. Without one, or when the
        /// model has no such part, the load moves alone. Called every frame after the carriers have drawn their loads; needs
        /// the sockets found by <see cref="Place"/>. Drawing only: the step's times are the model's, nothing is fed back.
        /// </summary>
        public void StepHandOver(Element element, RideHandOver mode, double now, string lifterPart = null)
        {
            if (mode == RideHandOver.Off || view == null || sockets.Count == 0 || element?.Ride == null) { claims.Clear(); return; }
            ResolveLifter(lifterPart);
            bool setDown = mode == RideHandOver.SetDown || mode == RideHandOver.Both;
            bool pickUp = mode == RideHandOver.PickUp || mode == RideHandOver.Both;
            string place = null;
            handOvers.Clear();
            var carriers = UnityVehicleAnimator.Active;
            for (int c = 0; c < carriers.Count; c++)
            {
                var animator = carriers[c];
                var ex = animator != null ? animator.Executor : null;
                var step = ex?.CurrentStep;
                if (step?.Item == null || !(step.Item.vItem is GameObject go) || go == null) continue;
                if (double.IsNaN(ex.StepStartTime) || double.IsNaN(ex.StepEndTime) || ex.StepEndTime <= ex.StepStartTime) continue;
                if (setDown && step.Kind == StepKind.Unload)
                {
                    if (!(claims.TryGetValue(ex, out var claimed) && ReferenceEquals(claimed, step)))
                    {
                        place ??= element.Ride.CurrentNode();
                        if (ex.Location != place) continue;
                        claims[ex] = step;
                    }
                    handOvers.Add((animator, go, -1, true));
                }
                else if (pickUp && step.Kind == StepKind.Load)
                {
                    int index = IndexOf(element, step.Item);
                    if (index >= 0) handOvers.Add((animator, go, index, false));
                }
            }
            // claims of steps that are over
            if (claims.Count > 0)
            {
                staleClaims.Clear();
                foreach (var kv in claims)
                    if (!ReferenceEquals(kv.Key.CurrentStep, kv.Value)) staleClaims.Add(kv.Key);
                foreach (var ex in staleClaims) claims.Remove(ex);
            }
            if (reachFrom.Count > 0)
            {
                staleSteps.Clear();
                foreach (var kv in reachFrom)
                {
                    bool on = false;
                    foreach (var h in handOvers) if (ReferenceEquals(h.carrier.Executor.CurrentStep, kv.Key)) { on = true; break; }
                    if (!on) staleSteps.Add(kv.Key);
                }
                foreach (var st in staleSteps) reachFrom.Remove(st);
            }
            if (handOvers.Count == 0)
            {
                // no hand-over drew the lifter last frame or this one (a step can end between two frames, before its
                // hoist was drawn): it is hoisted clear where it stands
                if (lifter != null && lifter.Part != null && lifter.DrivenFrame < Time.frameCount - 1)
                    lifter.SetHook(lifter.HoistedOver(lifter.HookWorld), driven: false);
                return;
            }
            // loads set down take the places after the buffer's items, the first to end its unload first
            handOvers.Sort((x, y) => x.up != y.up ? (x.up ? 1 : -1)
                                     : x.up ? x.carrier.Executor.StepEndTime.CompareTo(y.carrier.Executor.StepEndTime) : 0);
            int next = Count(element);
            foreach (var (animator, go, at, up) in handOvers)
            {
                var ex = animator.Executor;
                float u = Mathf.Clamp01((float)((now - ex.StepStartTime) / (ex.StepEndTime - ex.StepStartTime)));
                if (!animator.DeckPose(go, out Vector3 deck, out Quaternion deckRot)) continue;
                int index = up ? next++ : at;
                var m = Measure(go);
                var s = sockets[Mathf.Min(index, sockets.Count - 1)];
                Vector3 top = s.position + s.up * (m.lift + StackedBelow(element, index, m.height));
                // the socket's heading nearer the deck's: the lifter carries it across without turning it round
                Quaternion topRot = ItemHeading.InPlace(go, s.rotation);
                if (up && !ItemHeading.TryGet(go, out _))
                {
                    // set down without a heading of its own: it keeps the end it leads with, recorded so the socket's layout
                    // keeps it too
                    topRot = ItemHeading.NearerEnd(s.rotation, deckRot);
                    ItemHeading.Set(go, topRot.eulerAngles.y);
                }
                float from = lifter != null ? LifterReachTo : LiftFrom, to = lifter != null ? LifterCarryTo : LiftTo;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, u));
                HandOverPose(deck, deckRot, top, topRot, up ? k : 1f - k, out Vector3 pos, out Quaternion rot, ClearOver(element, go, m.lift));
                go.transform.SetPositionAndRotation(pos, rot);
                if (lifter == null) continue;
                // the lifter: over the load and down to its top, with it on its way, then hoisted clear
                float topAbove = m.height - m.lift;
                Vector3 hookOnLoad = pos + rot * Vector3.up * topAbove;
                if (u <= LifterReachTo)
                {
                    var step = ex.CurrentStep;
                    if (!reachFrom.TryGetValue(step, out Vector3 startLocal))
                        reachFrom[step] = startLocal = view.InverseTransformPoint(lifter.HookWorld);
                    Vector3 start = view.TransformPoint(startLocal);
                    // across at its own height first, then down: the deck's (set-down) or the socket's (pick-up) load
                    HandOverPose(hookOnLoad, Quaternion.identity, start, Quaternion.identity,
                                 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, LifterReachTo, u)), out Vector3 hook, out _);
                    lifter.SetHook(hook);
                }
                else if (u < LifterCarryTo) lifter.SetHook(hookOnLoad);
                else
                {
                    Vector3 clear = lifter.HoistedOver(hookOnLoad);
                    lifter.SetHook(Vector3.Lerp(hookOnLoad, clear, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(LifterCarryTo, 1f, u))));
                }
            }
        }

        // the member's part that lifts the loads here (resolved on its view, once per name)
        private LifterRig lifter;
        private string lifterName;
        // where the lifter's hook stood (in the member view's frame) when it set out for a hand-over's load, by its step
        private readonly Dictionary<TaskStep, Vector3> reachFrom = new Dictionary<TaskStep, Vector3>();
        private readonly List<TaskStep> staleSteps = new List<TaskStep>();

        /// <summary>The lifter part found on the member's view (null: none named, or none there).</summary>
        public LifterRig Lifter => lifter;

        private void ResolveLifter(string name)
        {
            name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            if (name == lifterName && (lifter == null || lifter.Part != null)) return;
            if (lifter != null && lifter.Part != null) lifter.Rest();
            lifterName = name;
            lifter = name != null ? LifterRig.Find(view, name) : null;
            if (name != null && lifter == null)
                Debug.LogWarning($"[SimuLean] Riding buffer: no part '{name}' on the model of '{view.name}' to lift the loads; they move alone.");
        }

        // the carriers whose unload here was claimed, by the step claimed (kept while that step lasts)
        private readonly Dictionary<TaskExecutor, TaskStep> claims = new Dictionary<TaskExecutor, TaskStep>();
        private readonly List<TaskExecutor> staleClaims = new List<TaskExecutor>();
        private readonly List<(UnityVehicleAnimator carrier, GameObject go, int index, bool up)> handOvers =
            new List<(UnityVehicleAnimator, GameObject, int, bool)>();

        private (float lift, float height) Measure(GameObject go)
        {
            if (!measured.TryGetValue(go, out var m)) measured[go] = m = (ItemVisuals.PivotHeight(go), ItemVisuals.SizeOf(go).y);
            return m;
        }

        // the height stacked on the last socket under place `index` (as PlaceOn stacks them): the buffer's items there, and
        // the loads set down before this one (not in the buffer yet) taken as tall as this one
        private float StackedBelow(Element element, int index, float ownHeight)
        {
            int last = sockets.Count - 1;
            if (index <= last) return 0f;
            float h = 0f;
            int i = 0;
            foreach (var it in Items(element))
            {
                if (i >= index) break;
                if (i++ >= last && it?.vItem is GameObject g && g != null) h += Measure(g).height;
            }
            return h + Mathf.Max(0, index - Mathf.Max(last, i)) * ownHeight;
        }

        /// <summary>The share of the way spent setting the load down onto its socket from <c>clear</c> (a hand-over that
        /// passes over the loads already there).</summary>
        public const float SetDownShare = 0.1f;
        /// <summary>The gap a handed-over load keeps over the loads it passes (m).</summary>
        public const float ClearGap = 0.3f;

        /// <summary>The pose of a load handed between a carrier's deck and a socket at the share <paramref name="k"/> of the
        /// way (0 = on the deck, 1 = on the socket): straight up over the first <see cref="RiseShare"/>, then across at the
        /// socket's height, turning to the socket's frame on the way across. With <paramref name="clear"/> above the socket
        /// (a height that passes over the loads on the other sockets) it goes up to that height, across, and down onto the
        /// socket over the last <see cref="SetDownShare"/>.</summary>
        public static void HandOverPose(Vector3 deck, Quaternion deckRot, Vector3 socket, Quaternion socketRot, float k,
                                        out Vector3 position, out Quaternion rotation, float clear = float.NegativeInfinity)
        {
            k = Mathf.Clamp01(k);
            if (!(clear > socket.y))
            {
                float rise = Mathf.Clamp01(k / RiseShare), across = Mathf.Clamp01((k - RiseShare) / (1f - RiseShare));
                position = new Vector3(Mathf.Lerp(deck.x, socket.x, across), Mathf.Lerp(deck.y, socket.y, rise), Mathf.Lerp(deck.z, socket.z, across));
                rotation = Quaternion.Slerp(deckRot, socketRot, across);
                return;
            }
            float up = Mathf.Clamp01(k / RiseShare);
            float over = Mathf.Clamp01((k - RiseShare) / (1f - RiseShare - SetDownShare));
            float down = Mathf.Clamp01((k - (1f - SetDownShare)) / SetDownShare);
            float y = k < 1f - SetDownShare ? Mathf.Lerp(deck.y, clear, up) : Mathf.Lerp(clear, socket.y, down);
            position = new Vector3(Mathf.Lerp(deck.x, socket.x, over), y, Mathf.Lerp(deck.z, socket.z, over));
            rotation = Quaternion.Slerp(deckRot, socketRot, over);
        }

        // the pivot height at which a handed-over load (its pivot `lift` above its bottom) passes over the buffer's other
        // loads (on their sockets, those beyond the last stacked on it), ClearGap above the highest; -inf: none there
        private float ClearOver(Element element, GameObject handed, float lift)
        {
            float clear = float.NegativeInfinity, stack = 0f;
            int i = 0, last = sockets.Count - 1;
            foreach (var it in Items(element))
            {
                var s = sockets[Mathf.Min(i++, last)];
                if (!(it?.vItem is GameObject g) || g == null || g == handed) continue;
                float h = Measure(g).height;
                float top = s.position.y + (i - 1 >= last ? stack += h : h);
                clear = Mathf.Max(clear, top + lift + ClearGap);
            }
            return clear;
        }

        private static int Count(Element element) => element is ItemsQueue q ? q.GetQueueLength() : 0;

        private static int IndexOf(Element element, Item item)
        {
            int i = 0;
            foreach (var it in Items(element)) { if (ReferenceEquals(it, item)) return i; i++; }
            return -1;
        }

        // the view of a team's member (a crane), or null
        private static Transform MemberViewOf(object m)
        {
            foreach (var team in UnityCompat.FindAll<UnityResourceTeam>())
            {
                if (team == null) continue;
                var executors = team.Executors;
                for (int i = 0; i < executors.Count; i++)
                    if (ReferenceEquals(executors[i], m))
                    {
                        var views = team.MemberViews;
                        return i < views.Count && views[i] != null ? views[i].transform : null;
                    }
            }
            return null;
        }

        private bool SameNames(IList<string> names)
        {
            if (names.Count != socketNames.Count) return false;
            for (int i = 0; i < names.Count; i++) if (names[i] != socketNames[i]) return false;
            return true;
        }

        private void FindSockets(Transform root, IList<string> names)
        {
            socketNames.Clear(); socketNames.AddRange(names);
            sockets.Clear();
            var all = root.GetComponentsInChildren<Transform>(true);
            foreach (string n in names)
            {
                if (string.IsNullOrWhiteSpace(n)) continue;
                string name = n.Trim();
                foreach (var t in all) if (t.name == name) { sockets.Add(t); break; }
            }
        }
    }
}
