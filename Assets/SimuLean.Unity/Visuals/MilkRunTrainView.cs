using System.Collections.Generic;
using UnityEngine;
using SimuLean.Resources;

namespace SimuLean.Unity
{
    /// <summary>
    /// View of a milk run's trains, read-only: it schedules nothing and moves no item in the model.
    /// <list type="bullet">
    /// <item><b>Tractor</b>: a spatial team's member view (its prefab, moved by <see cref="UnityVehicleAnimator"/> along the
    /// leg) is used as it is; an abstract team's train gets its own tractor (<see cref="UnityMilkRun.tractorPrefab"/>), moved
    /// straight between the stops' scene positions over the leg's time (<see cref="TravelLeg.Fraction"/>). Without a member
    /// view or a prefab nothing is drawn — a stand-in box would show a movement the model does not have — and one warning
    /// names the keys to set; the carriers are shown where they are handed over.</item>
    /// <item><b>Model part</b> (<see cref="MilkRunVehicleView.ModelPart"/>): a node of the milk run's own model
    /// (<see cref="UnityMilkRun.vehiclePart"/>, e.g. a lift's <c>Carriage</c>) draws the train: moved over the leg's time to
    /// each stop — only in height with <see cref="UnityMilkRun.vehicleVerticalOnly"/> (a lift) — the depot without a node
    /// being its rest pose in the model; restored by <see cref="Clear"/>.</item>
    /// <item><b>Trailers</b>: the carriers on board (<see cref="TaskExecutor.Carried"/>, in loading order — their item
    /// visuals) are coupled behind the tractor: each is placed where the tractor was a given distance earlier along its own
    /// path (a breadcrumb trail of the tractor's positions), so the train follows curves. With hitch nodes the couplings
    /// line up: the tractor's <c>Hitch_Rear</c>, each trailer's <c>Hitch_Front</c> / <c>Hitch_Rear</c>; without them the
    /// trailer's length is its bounds' depth (or <see cref="UnityMilkRun.defaultTrailerLength"/>) and
    /// <see cref="UnityMilkRun.trailerGap"/> separates them. A carrier is dropped at its stop by the destination's view
    /// (it leaves <c>Carried</c>) and empties are hitched on when loaded.</item>
    /// </list>
    /// Runs in <c>LateUpdate</c>, after the member views (which ride carried items on their load socket in <c>Update</c>).
    /// </summary>
    public class MilkRunTrainView : MonoBehaviour, IViewState
    {
        private MilkRun milkRun;
        private UnityMilkRun owner;
        private readonly Dictionary<MilkRunTrain, Train> trains = new Dictionary<MilkRunTrain, Train>();
        private readonly Dictionary<GameObject, (Transform front, Transform rear, float length)> hitches =
            new Dictionary<GameObject, (Transform, Transform, float)>();

        private readonly List<Train> made = new List<Train>();                               // drawn trains (Clear)
        private readonly Dictionary<string, Train> byMember = new Dictionary<string, Train>();  // by the member driving it
        private readonly HashSet<string> warned = new HashSet<string>();

        private sealed class Train
        {
            public Transform tractor;         // null: nothing draws this train
            public bool none;                 // nothing to draw it with (warned once)
            public bool own;
            public bool part;                 // a node of the milk run's own model (its rest pose in restLocal)
            public Vector3 restLocal;
            public float rearOffset;          // distance from the tractor's pivot back to its coupling
            public readonly List<Vector3> trail = new List<Vector3>();   // tractor positions, newest last
            // On Board: the slot of each carrier (kept while it is on board) and the indexing offset along the track
            public readonly Dictionary<Item, int> slotOf = new Dictionary<Item, int>();
            public float offset, stepFrom, stepTarget, stepShare, legFrom, legTo;
            public object lastStep, lastLeg;
            // the heading of each carrier relative to the vehicle, kept from the moment it was loaded
            public readonly Dictionary<Item, Quaternion> heading = new Dictionary<Item, Quaternion>();
        }

        public void Bind(MilkRun milkRun, UnityMilkRun owner)
        {
            Clear();
            this.milkRun = milkRun;
            this.owner = owner;
        }

        /// <summary>Removes the tractors this view created and puts a model part back in its rest pose (the next run binds
        /// again).</summary>
        public void Clear()
        {
            foreach (var t in made)
            {
                if (t.tractor == null) continue;
                if (t.own) UnityCompat.DestroyObject(t.tractor.gameObject);
                else if (t.part) t.tractor.localPosition = t.restLocal;
            }
            made.Clear();
            byMember.Clear();
            warned.Clear();
            trains.Clear();
            hitches.Clear();
            slotsOf.Clear();
            loadFrom.Clear();
            milkRun = null;
        }

        private void LateUpdate()
        {
            if (milkRun == null || owner == null || UnitySimClock.Instance == null) return;
            double now = UnitySimClock.Instance.clock.GetSimulationTime();
            foreach (var mt in milkRun.TrainStates)
            {
                var ex = mt.Executor;
                if (ex == null) continue;
                if (!trains.TryGetValue(mt, out var tv) || (tv.tractor == null && !tv.none)) trains[mt] = tv = MakeTrain(ex.Name);
                if (tv.tractor == null) continue;   // nothing draws it: the carriers stay where they are handed over
                if (tv.part) MovePart(tv, mt, ex, now);
                else if (tv.own) MoveOwnTractor(tv, mt, ex, now);
                if (owner.carrierView == MilkRunCarrierView.OnBoard) { PlaceOnBoard(tv, mt, ex, now); continue; }
                Record(tv);
                PlaceTrailers(tv, ex);
            }
        }

        /// <summary>The trailers each tractor pulls now (carriers shown as <see cref="MilkRunCarrierView.Trailers"/>), in
        /// train order with the gap left between two of them: a load coupled behind another is carried, however far it is
        /// from the tractor. Read-only.</summary>
        public void DescribeView(ViewState view)
        {
            if (milkRun == null || owner == null || owner.carrierView != MilkRunCarrierView.Trailers) return;
            foreach (var mt in milkRun.TrainStates)
            {
                var ex = mt.Executor;
                if (ex == null || !trains.TryGetValue(mt, out var tv) || tv.tractor == null) continue;
                var train = new CoupledLoads { Carrier = tv.tractor.gameObject, Gap = Mathf.Max(0f, owner.trailerGap) };
                foreach (Item item in ex.Carried)
                    if (item?.vItem is GameObject go && go != null) train.Loads.Add(go);
                if (train.Loads.Count > 0) view.Coupled.Add(train);
            }
        }

        // ── tractor ──────────────────────────────────────────────────────────

        /// <summary>The object that draws the train driven by team member <paramref name="memberName"/>: the milk run's model
        /// part (<see cref="MilkRunVehicleView.ModelPart"/>; the first train only), else the member's view, else a tractor made
        /// from <see cref="UnityMilkRun.tractorPrefab"/> (removed by <see cref="Clear"/>); null when there is none (a warning,
        /// once). The same object for the same member until <see cref="Clear"/> — the one the view moves.</summary>
        public Transform VehicleFor(string memberName) => MakeTrain(memberName).tractor;

        // A member's train, made once per run: a drawn one is made again only when its object is gone (a member view
        // rebuilt); one with nothing to draw it stays so (no search and no warning every frame).
        private Train MakeTrain(string memberName)
        {
            if (byMember.TryGetValue(memberName, out var known) && (known.none || known.tractor != null)) return known;
            var tv = new Train();
            byMember[memberName] = tv;
            if (owner.vehicleView == MilkRunVehicleView.ModelPart)
            {
                Transform part = string.IsNullOrEmpty(owner.vehiclePart) ? null : FindDeep(owner.transform, owner.vehiclePart);
                if (part == null)
                {
                    Warn($"Milk run '{owner.name}': no node '{owner.vehiclePart}' under it for Vehicle View = Model Part; its " +
                         "trains are not drawn — set vehiclePart to a node of its model (e.g. Carriage).");
                    tv.none = true;
                    return tv;
                }
                if (made.Exists(t => t.part && t.tractor == part))
                {
                    Warn($"Milk run '{owner.name}': '{part.name}' already draws another of its trains; the train of {memberName} " +
                         "is not drawn (one model part per milk run: trains = 1 for a lift).");
                    tv.none = true;
                    return tv;
                }
                tv.tractor = part;
                tv.part = true;
                tv.restLocal = part.localPosition;
            }
            else
            {
                // a spatial team shows its members (UnityResourceTeam names each view after its member)
                var team = owner.transportBy != null ? owner.transportBy.team : null;
                Transform member = team != null ? team.transform.Find(memberName) : null;
                if (member != null) tv.tractor = member;
                else if (owner.tractorPrefab != null)
                {
                    var go = Instantiate(owner.tractorPrefab);
                    go.name = owner.name + " " + memberName;
                    go.transform.SetParent(transform, worldPositionStays: true);
                    if (owner.TryStopPosition(owner.depotName, out Vector3 p)) go.transform.position = p;
                    tv.tractor = go.transform;
                    tv.own = true;
                }
                else
                {
                    // no stand-in box: it would glide between the stops' positions, a movement the model does not have
                    Warn($"Milk run '{owner.name}': its team shows no member views and tractorPrefab is empty, so its trains " +
                         "are not drawn (carriers shown where they are handed over) — set tractorPrefab, or vehicleView = " +
                         "ModelPart with vehiclePart (a lift's Carriage).");
                    tv.none = true;
                    return tv;
                }
            }
            made.Add(tv);
            var rear = FindDeep(tv.tractor, "Hitch_Rear");
            if (rear != null) tv.rearOffset = Mathf.Max(0f, -tv.tractor.InverseTransformPoint(rear.position).z);
            else
            {
                Vector3 size = ItemVisuals.SizeOf(tv.tractor.gameObject);
                tv.rearOffset = size.z > 0 ? size.z * 0.5f : 0.7f;
            }
            return tv;
        }

        private void Warn(string message)
        {
            if (warned.Add(message)) Debug.LogWarning("[SimuLean] " + message, owner);
        }

        // a model part: over a leg from the leg's start stop to its end stop, else at its stop (only in height when vertical)
        private void MovePart(Train tv, MilkRunTrain mt, TaskExecutor ex, double now)
        {
            var leg = ex.CurrentLeg;
            if (leg != null && mt.LegFrom != null && mt.LegTo != null
                && TryPartPosition(tv, mt.LegFrom.Name, out Vector3 a) && TryPartPosition(tv, mt.LegTo.Name, out Vector3 b))
                tv.tractor.position = Vector3.Lerp(a, b, (float)leg.Fraction(now));
            else if ((mt.At ?? mt.Position) is MilkRunStop at && TryPartPosition(tv, at.Name, out Vector3 s))
                tv.tractor.position = s;
        }

        /// <summary>Where the model part (<see cref="MilkRunVehicleView.ModelPart"/>) stands on the leg <paramref name="from"/>
        /// → <paramref name="to"/> (stop names) at fraction <paramref name="u"/> of its time, as the view draws it; false
        /// without a part or with a stop of no position.</summary>
        public bool TryPartPosition(string from, string to, float u, out Vector3 position)
        {
            position = default;
            var tv = made.Find(t => t.part && t.tractor != null);
            if (tv == null || !TryPartPosition(tv, from, out Vector3 a) || !TryPartPosition(tv, to, out Vector3 b)) return false;
            position = Vector3.Lerp(a, b, Mathf.Clamp01(u));
            return true;
        }

        private bool TryPartPosition(Train tv, string stop, out Vector3 position)
        {
            Transform parent = tv.tractor.parent;
            Vector3 rest = parent != null ? parent.TransformPoint(tv.restLocal) : tv.restLocal;
            // the depot without a node is where the part rests in the model (a lift's I/O): its first flow's origin may be
            // anywhere along a conveyor, or a level buffer
            if (stop == owner.depotName && owner.depotNode == null) { position = rest; return true; }
            position = default;
            if (!owner.TryStopPosition(stop, out Vector3 at)) return false;
            position = PartAt(rest, at, owner.vehicleVerticalOnly);
            return true;
        }

        /// <summary>A model part at a stop standing at <paramref name="stop"/>: there, or — <paramref name="verticalOnly"/> —
        /// at its rest position raised or lowered to the stop's height.</summary>
        public static Vector3 PartAt(Vector3 rest, Vector3 stop, bool verticalOnly) => verticalOnly ? new Vector3(rest.x, stop.y, rest.z) : stop;

        private void MoveOwnTractor(Train tv, MilkRunTrain mt, TaskExecutor ex, double now)
        {
            Vector3 pos = tv.tractor.position;
            var leg = ex.CurrentLeg;
            if (leg != null && mt.LegFrom != null && mt.LegTo != null
                && owner.TryStopPosition(mt.LegFrom.Name, out Vector3 a) && owner.TryStopPosition(mt.LegTo.Name, out Vector3 b))
            {
                var path = owner.LegPath(mt.LegFrom.Name, mt.LegTo.Name);   // through the leg's via points, else straight
                float u = (float)leg.Fraction(now);
                pos = path != null ? path.PointAt(u * path.Length) : Vector3.Lerp(a, b, u);
            }
            else if ((mt.At ?? mt.Position) is MilkRunStop at && owner.TryStopPosition(at.Name, out Vector3 s))
                pos = s;
            Vector3 d = pos - tv.tractor.position; d.y = 0;
            if (d.sqrMagnitude > 1e-6f) tv.tractor.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
            tv.tractor.position = pos;
        }

        // ── carriers on board (a shuttle's deck) ─────────────────────────────

        private readonly Dictionary<Transform, List<Transform>> slotsOf = new Dictionary<Transform, List<Transform>>();
        private readonly Dictionary<Item, Vector3> loadFrom = new Dictionary<Item, Vector3>();
        private readonly List<Item> onBoard = new List<Item>();

        /// <summary>Where carriers ride on a vehicle: its nodes <c>CargoSlot_0</c>, <c>CargoSlot_1</c>…, else
        /// <c>Place_1</c>, <c>Place_2</c>… (a lift carriage's places), else a transfer car's lane sockets
        /// (<see cref="LaneSlots"/>), else its <c>Deck</c> / <c>LoadSocket</c> node (or the vehicle itself), the row's basis.</summary>
        public static List<Transform> SlotsOf(Transform vehicle)
        {
            var slots = new List<Transform>();
            for (int k = 0; ; k++)
            {
                var s = FindDeep(vehicle, "CargoSlot_" + k);
                if (s == null) break;
                slots.Add(s);
            }
            if (slots.Count == 0)
                for (int k = 1; ; k++)
                {
                    var s = FindDeep(vehicle, "Place_" + k);
                    if (s == null) break;
                    slots.Add(s);
                }
            if (slots.Count == 0) slots.AddRange(LaneSlots(vehicle));
            Transform deck = FindDeep(vehicle, "Deck") ?? FindDeep(vehicle, "LoadSocket");
            if (slots.Count == 0) slots.Add(deck != null ? deck : vehicle);
            return slots;
        }

        private static bool IsSlotNode(Transform t) => t.name.StartsWith("CargoSlot_") || t.name.StartsWith("Slot_") || t.name.StartsWith("Place_");

        // Slot i: the vehicle's slot nodes (SlotsOf), else a row along the local X of its Deck / LoadSocket node (or its top).
        private Vector3 SlotPosition(Train tv, int i, out Quaternion rotation)
        {
            if (!slotsOf.TryGetValue(tv.tractor, out var slots) || slots.Exists(x => x == null || !x.gameObject.activeInHierarchy))
                slotsOf[tv.tractor] = slots = SlotsOf(tv.tractor);
            if (i < slots.Count && (slots.Count > 1 || IsSlotNode(slots[0])))
            {
                rotation = slots[i].rotation;
                return slots[i].position;
            }
            Transform basis = slots.Count > 0 && i >= slots.Count ? slots[slots.Count - 1] : slots[0];
            rotation = basis.rotation;
            if (IsSlotNode(basis))   // more carriers than slots: continue the row past the last slot
                return basis.position + basis.right * owner.deckSpacing * (i - slots.Count + 1);
            int n = Mathf.Max(1, CarriedCount);
            return basis.position + basis.right * owner.deckSpacing * (i - (n - 1) * 0.5f);
        }

        private int CarriedCount;

        /// <summary>A transfer car's sockets <c>Slot_&lt;lane&gt;_&lt;depth&gt;</c> (<see cref="UnityTransferCar"/>), depth first,
        /// then lane (active ones only).</summary>
        public static List<Transform> LaneSlots(Transform root)
        {
            var found = new List<(int d, int l, Transform t)>();
            void Walk(Transform t)
            {
                if (!t.gameObject.activeInHierarchy) return;
                var parts = t.name.Split('_');
                if (parts.Length == 3 && parts[0] == "Slot" && int.TryParse(parts[1], out int l) && int.TryParse(parts[2], out int d))
                    found.Add((d, l, t));
                foreach (Transform c in t) Walk(c);
            }
            Walk(root);
            found.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : a.l.CompareTo(b.l));
            return found.ConvertAll(x => x.t);
        }

        // ── lane indexing (a transfer car aligns the lane it serves with the stop's transfer point) ──

        /// <summary>The current indexing shift of a train's vehicle along the track (views, screenshots).</summary>
        public float OffsetOf(MilkRunTrain mt) => mt != null && trains.TryGetValue(mt, out var tv) ? tv.offset : 0f;

        /// <summary>The shift along the track (<paramref name="trackAxis"/>) that brings a slot at rest
        /// (<paramref name="slotAtRest"/>) in line with <paramref name="transferPoint"/>: the transfer is then perpendicular
        /// to the track.</summary>
        public static float LaneOffset(Vector3 slotAtRest, Vector3 transferPoint, Vector3 trackAxis)
        {
            trackAxis.y = 0;
            if (trackAxis.sqrMagnitude < 1e-8f) return 0f;
            return Vector3.Dot(transferPoint - slotAtRest, trackAxis.normalized);
        }

        /// <summary>Progress of the indexing move at fraction <paramref name="u"/> of a load / unload step (eased, done at
        /// <paramref name="share"/>).</summary>
        public static float IndexProgress(float u, float share) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u / Mathf.Max(1e-3f, share)));

        /// <summary>Share of a load / unload step used to index (<paramref name="share"/>), none when the served lane is
        /// already aligned (within 5 mm): the leg ended there, so the transfer starts at once.</summary>
        public static float StepShare(float fromOffset, float targetOffset, float share) => Mathf.Abs(targetOffset - fromOffset) < 0.005f ? 0f : share;

        /// <summary>Progress of the straight transfer at fraction <paramref name="u"/> (after the indexing share).</summary>
        public static float TransferProgress(float u, float share) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - share) / Mathf.Max(1e-3f, 1f - share)));

        private readonly Dictionary<Element, Transform> elementViews = new Dictionary<Element, Transform>();

        /// <summary>Where carriers transfer at an element: its child <c>TransferPoint</c>, else its own position.</summary>
        public static Transform TransferPointOf(Transform element) => element == null ? null : FindDeep(element, "TransferPoint") ?? element;

        private Transform ViewOf(Element e)
        {
            if (e == null) return null;
            if (elementViews.TryGetValue(e, out var t) && t != null) return t;
            foreach (var se in UnityCompat.FindAll<SElement>())
                if (se != null && se.GetElement() == e) { t = se.transform; break; }
            elementViews[e] = t;
            return t;
        }

        private int FreeSlot(Train tv, int count)
        {
            for (int k = 0; ; k++)
            {
                bool used = false;
                foreach (var v in tv.slotOf.Values) if (v == k) { used = true; break; }
                if (!used || k >= count + 8) return k;
            }
        }

        private void PlaceOnBoard(Train tv, MilkRunTrain mt, TaskExecutor ex, double now)
        {
            onBoard.Clear();
            onBoard.AddRange(ex.Carried);
            var step = ex.CurrentStep;
            bool loadStep = step != null && step.Kind == SimuLean.Resources.StepKind.Load;
            bool unloadStep = step != null && step.Kind == SimuLean.Resources.StepKind.Unload;
            Item served = loadStep || unloadStep ? step.Item : null;
            CarriedCount = onBoard.Count + (loadStep ? 1 : 0);

            // stable slots: a carrier keeps its slot (and its heading) while on board
            gone.Clear();
            foreach (var kv in tv.slotOf) if (!onBoard.Contains(kv.Key) && kv.Key != served) gone.Add(kv.Key);
            foreach (var g in gone) { tv.slotOf.Remove(g); tv.heading.Remove(g); }
            if (served != null && !tv.slotOf.ContainsKey(served)) tv.slotOf[served] = FreeSlot(tv, CarriedCount);
            foreach (var it in onBoard) if (!tv.slotOf.ContainsKey(it)) tv.slotOf[it] = FreeSlot(tv, CarriedCount);

            double a = ex.StepStartTime, b = ex.StepEndTime;
            float u = double.IsNaN(a) || double.IsNaN(b) || b <= a ? 1f : Mathf.Clamp01((float)((now - a) / (b - a)));
            Vector3 axis = tv.tractor.forward; axis.y = 0;
            axis = axis.sqrMagnitude > 1e-8f ? axis.normalized : Vector3.forward;
            Vector3 basePos = tv.tractor.position;   // the vehicle on its node / leg (no shift yet this frame)

            // the element the served carrier comes from / goes to, and its transfer point
            Transform tp = null;
            if (served != null)
                foreach (var c in mt.Cargo)
                    if (c.Item == served) { tp = TransferPointOf(ViewOf(loadStep ? c.Origin : c.Destination)); break; }

            // a model part moves only to its stops (a lift's carriage does not index along a track)
            bool indexes = owner.alignLanes && !tv.part;
            bool aligning = indexes && served != null && tp != null;
            if (!aligning) tv.stepShare = 0f;
            if (aligning)
            {
                // at a stop: the leg already ended with the first served lane aligned; a further lane indexes from there
                if (!ReferenceEquals(step, tv.lastStep))
                {
                    tv.lastStep = step;
                    tv.stepFrom = tv.offset;
                    Vector3 rest = SlotPosition(tv, tv.slotOf[served], out _);   // the vehicle at its node (no shift)
                    tv.stepTarget = LaneOffset(rest, tp.position, axis);
                    tv.stepShare = StepShare(tv.stepFrom, tv.stepTarget, owner.indexShare);   // aligned: transfer at once
                }
                tv.offset = Mathf.Lerp(tv.stepFrom, tv.stepTarget, IndexProgress(u, tv.stepShare));
            }
            else if (ex.CurrentLeg != null && indexes)
            {
                // a travel leg: the visual end of the leg is retargeted so the lane served first at the next stop arrives in
                // line with its transfer point; the shift follows the vehicle's progress along the leg, so the vehicle never
                // reverses and does not stop-and-shift on arrival (the engine's leg time is unchanged)
                var leg = ex.CurrentLeg;
                if (!ReferenceEquals(leg, tv.lastLeg))
                {
                    tv.lastLeg = leg;
                    tv.legFrom = tv.offset;
                    tv.legTo = 0f;
                    if (owner.alignLanes && mt.LegTo != null && owner.TryStopPosition(mt.LegTo.Name, out Vector3 end)
                        && PredictFirstService(tv, mt, mt.LegTo, out int slot, out Transform first))
                    {
                        Vector3 restAtEnd = SlotPosition(tv, slot, out _) - basePos + end;
                        tv.legTo = LaneOffset(restAtEnd, first.position, axis);
                    }
                }
                float p = float.NaN;
                if (mt.LegFrom != null && mt.LegTo != null && owner.TryStopPosition(mt.LegFrom.Name, out Vector3 la)
                    && owner.TryStopPosition(mt.LegTo.Name, out Vector3 lb))
                    p = LegProgress(basePos, la, lb);
                if (float.IsNaN(p)) p = (float)leg.Fraction(now);
                tv.offset = LegOffset(tv.legFrom, tv.legTo, p);
            }
            if (Mathf.Abs(tv.offset) > 1e-5f) tv.tractor.position = basePos + axis * tv.offset;

            // carriers on board at their slots, with the heading they were loaded with (the served one transfers)
            foreach (var it in onBoard)
            {
                if (it == served) continue;
                Vector3 slot = SlotPosition(tv, tv.slotOf[it], out Quaternion r);
                Place(it, slot, HeadingOf(tv, it, r));
            }
            if (served != null && served.vItem is GameObject go && go != null)
            {
                Vector3 slot = SlotPosition(tv, tv.slotOf[served], out Quaternion slotRot);
                float pivot = go.transform.position.y - Bottom(go);
                float t = TransferProgress(u, tv.stepShare);
                if (loadStep)
                {
                    if (t <= 0f || !loadFrom.ContainsKey(served) || !tv.heading.ContainsKey(served))
                    {
                        // until the transfer starts the carrier is its origin's (it may still roll to the head): where it
                        // waits and its heading are taken when it starts to move
                        loadFrom[served] = go.transform.position - Vector3.up * pivot;
                        tv.heading[served] = Quaternion.Inverse(tv.tractor.rotation) * go.transform.rotation;
                    }
                    if (t > 0f)
                    {
                        TransferPose(loadFrom[served], slot, tv.tractor.rotation * tv.heading[served], t, out Vector3 bottom, out Quaternion rot);
                        go.transform.SetPositionAndRotation(bottom + Vector3.up * pivot, rot);
                    }
                }
                else
                {
                    // unload: straight from the slot onto the transfer point (its height when it is a TransferPoint node)
                    Vector3 to = tp == null ? slot : (tp.name == "TransferPoint" ? tp.position : new Vector3(tp.position.x, slot.y, tp.position.z));
                    TransferPose(slot, to, HeadingOf(tv, served, slotRot), t, out Vector3 bottom, out Quaternion rot);
                    go.transform.SetPositionAndRotation(bottom + Vector3.up * pivot, rot);
                }
            }
            if (loadFrom.Count > 8) { var keep = new List<Item>(loadFrom.Keys); foreach (var k in keep) if (k != served) loadFrom.Remove(k); }
        }

        private readonly List<Item> gone = new List<Item>();

        // a carrier's heading on board: the one it was loaded with (relative to the vehicle), else its slot's
        private static Quaternion HeadingOf(Train tv, Item it, Quaternion slotRotation)
            => tv.heading.TryGetValue(it, out var h) ? tv.tractor.rotation * h : slotRotation;

        /// <summary>The first carrier the train will serve at <paramref name="stop"/>, as the engine serves a stop: the
        /// carriers due there are unloaded first (loading order), then it loads (a carrier reserved there, else from the
        /// stop's first pickup origin). Its slot and the transfer point; false when nothing is foreseen.</summary>
        private bool PredictFirstService(Train tv, MilkRunTrain mt, MilkRunStop stop, out int slot, out Transform tp)
        {
            slot = 0; tp = null;
            foreach (var c in mt.Cargo)
                if (c.Loaded && !c.Delivered && c.Flow != null && c.Flow.Stop == stop && tv.slotOf.TryGetValue(c.Item, out slot))
                {
                    tp = TransferPointOf(ViewOf(c.Destination));
                    return tp != null;
                }
            Element origin = null;
            foreach (var c in mt.Cargo) if (!c.Loaded && c.CollectedAt == stop) { origin = c.Origin; break; }
            if (origin == null) foreach (var o in stop.Pickups) if (o != null) { origin = o; break; }
            if (origin == null) return false;
            tp = TransferPointOf(ViewOf(origin));
            slot = FreeSlot(tv, CarriedCount + 1);
            return tp != null;
        }

        /// <summary>Progress (0..1) of a vehicle at <paramref name="position"/> along the leg from <paramref name="from"/> to
        /// <paramref name="to"/> (on the floor plane); NaN for a leg with no length.</summary>
        public static float LegProgress(Vector3 position, Vector3 from, Vector3 to)
        {
            Vector3 d = to - from; d.y = 0;
            if (d.sqrMagnitude < 1e-4f) return float.NaN;
            Vector3 r = position - from; r.y = 0;
            return Mathf.Clamp01(Vector3.Dot(r, d) / d.sqrMagnitude);
        }

        /// <summary>The shift along the track at <paramref name="progress"/> of a leg that leaves with
        /// <paramref name="fromOffset"/> and must arrive with <paramref name="toOffset"/>: proportional to the progress, so the
        /// leg's start and end are moved and its speed profile is kept (the vehicle never reverses within a leg).</summary>
        public static float LegOffset(float fromOffset, float toOffset, float progress) => Mathf.Lerp(fromOffset, toOffset, Mathf.Clamp01(progress));

        /// <summary>A carrier transferring straight between a vehicle's slot and an element: its bottom on the segment
        /// <paramref name="fromBottom"/> → <paramref name="toBottom"/> at progress <paramref name="t"/>, its heading kept.</summary>
        public static void TransferPose(Vector3 fromBottom, Vector3 toBottom, Quaternion heading, float t, out Vector3 bottom, out Quaternion rotation)
        {
            bottom = Vector3.Lerp(fromBottom, toBottom, Mathf.Clamp01(t));
            rotation = heading;
        }

        private static void Place(Item item, Vector3 slot, Quaternion rotation)
        {
            if (!(item?.vItem is GameObject go) || go == null) return;
            go.transform.rotation = rotation;
            float pivot = go.transform.position.y - Bottom(go);
            go.transform.position = slot + Vector3.up * pivot;
        }

        // ── trail and trailers ───────────────────────────────────────────────

        private const float TrailStep = 0.05f;

        private void Record(Train tv)
        {
            // keep only what the longest train needs (plus a margin)
            float keep = tv.rearOffset + 4f + 12f * (owner.defaultTrailerLength + owner.trailerGap) + 10f;
            RecordTrail(tv.trail, tv.tractor.position, keep);
        }

        /// <summary>A move back along the trail beyond this angle (degrees) is the tractor turning about.</summary>
        public const float TurnAboutAngle = 135f;

        /// <summary>
        /// Adds the tractor's <paramref name="position"/> to its <paramref name="trail"/> (positions, newest last) when it has
        /// moved on, keeping the last <paramref name="keep"/> metres. A tractor that drives back the way it came (a stop at
        /// the end of a line, the next one behind it) turns its train about: the trail starts again straight behind it,
        /// along the way it now goes — the old trail folded back on itself would draw the trailers inside one another.
        /// </summary>
        public static void RecordTrail(List<Vector3> trail, Vector3 position, float keep)
        {
            int n = trail.Count;
            if (n > 0 && (position - trail[n - 1]).sqrMagnitude <= TrailStep * TrailStep) return;
            if (n >= 2)
            {
                Vector3 move = position - trail[n - 1], came = trail[n - 1] - trail[n - 2];
                move.y = 0f; came.y = 0f;
                if (came.sqrMagnitude > 1e-8f && move.sqrMagnitude > 1e-8f && Vector3.Angle(move, came) > TurnAboutAngle)
                {
                    trail.Clear();
                    trail.Add(position - move.normalized * TrailStep);   // beyond it the trail goes on straight back
                }
            }
            trail.Add(position);
            float len = 0;
            for (int i = trail.Count - 1; i > 0; i--)
            {
                len += Vector3.Distance(trail[i], trail[i - 1]);
                if (len > keep) { trail.RemoveRange(0, i - 1); break; }
            }
        }

        private void PlaceTrailers(Train tv, TaskExecutor ex)
        {
            float d = tv.rearOffset;
            Vector3 back = -tv.tractor.forward;
            foreach (Item item in ex.Carried)
            {
                if (!(item?.vItem is GameObject go) || go == null) continue;
                var h = HitchesOf(go);
                Vector3 front = PointBehind(tv.trail, d, back);
                Vector3 rear = PointBehind(tv.trail, d + h.length, back);
                Vector3 dir = front - rear; dir.y = 0;
                Quaternion rot = dir.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : tv.tractor.rotation;
                go.transform.rotation = rot;
                if (h.front != null)
                {
                    // the trailer's front hitch on the coupling point (pivot kept at its height above the floor)
                    Vector3 offset = go.transform.position - h.front.position;
                    go.transform.position = new Vector3(front.x, go.transform.position.y, front.z) + new Vector3(offset.x, 0, offset.z);
                    go.transform.position = new Vector3(go.transform.position.x, front.y + (go.transform.position.y - Bottom(go)), go.transform.position.z);
                }
                else
                {
                    Vector3 mid = (front + rear) * 0.5f;
                    float pivotAboveBottom = go.transform.position.y - Bottom(go);
                    go.transform.position = new Vector3(mid.x, mid.y + pivotAboveBottom, mid.z);
                }
                d += h.length + (h.front != null && h.rear != null ? 0f : owner.trailerGap);   // hitched: rear hitch = next front hitch
            }
        }

        private (Transform front, Transform rear, float length) HitchesOf(GameObject go)
        {
            if (hitches.TryGetValue(go, out var h)) return h;
            Transform f = FindDeep(go.transform, "Hitch_Front"), r = FindDeep(go.transform, "Hitch_Rear");
            float length;
            if (f != null && r != null) length = Mathf.Max(0.1f, Vector3.Distance(f.position, r.position));
            else
            {
                Vector3 size = ItemVisuals.SizeOf(go);
                length = size.z > 0.05f ? Mathf.Max(size.x, size.z) : owner.defaultTrailerLength;
            }
            hitches[go] = h = (f, r, length);
            return h;
        }

        /// <summary>The point <paramref name="distance"/> back along <paramref name="trail"/> (positions, newest last), measured
        /// from its newest point; beyond its oldest point it continues straight along <paramref name="fallbackBack"/>.</summary>
        public static Vector3 PointBehind(IReadOnlyList<Vector3> trail, float distance, Vector3 fallbackBack)
        {
            if (trail == null || trail.Count == 0) return fallbackBack * distance;
            float left = distance;
            for (int i = trail.Count - 1; i > 0; i--)
            {
                float seg = Vector3.Distance(trail[i], trail[i - 1]);
                if (left <= seg) return seg > 0 ? Vector3.Lerp(trail[i], trail[i - 1], left / seg) : trail[i];
                left -= seg;
            }
            Vector3 dir = fallbackBack;
            if (trail.Count >= 2)
            {
                Vector3 last = trail[0] - trail[1];
                if (last.sqrMagnitude > 1e-8f) dir = last.normalized;
            }
            dir.y = 0;
            if (dir.sqrMagnitude < 1e-8f) dir = Vector3.back;
            return trail[0] + dir.normalized * left;
        }

        private static float Bottom(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return go.transform.position.y;
            float min = float.MaxValue;
            foreach (var r in rs) min = Mathf.Min(min, r.bounds.min.y);
            return min;
        }

        private static Transform FindDeep(Transform root, string n)
        {
            if (root == null) return null;
            if (root.name == n) return root;
            foreach (Transform c in root) { var r = FindDeep(c, n); if (r != null) return r; }
            return null;
        }
    }
}
