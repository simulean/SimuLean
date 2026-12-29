using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Signals;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>What the visual stage reports to the view checks (<see cref="VisualStage.Log"/>).</summary>
    public enum StageCheck
    {
        /// <summary>An element took an item the stage had drawn and put it more than <see cref="VisualStage.PoseJumpDistance"/>
        /// away from that pose (a jump at the hand-over).</summary>
        PoseJump,
        /// <summary>An item left its element before the chain drawing it there had ended (the model wins: it is taken over
        /// from the pose drawn).</summary>
        Late,
        /// <summary>Two items attached to one part at once (an exclusive part shared).</summary>
        PartShared,
        /// <summary>A chain needed more than the stay it was drawn in and was compressed to fit.</summary>
        Compressed,
    }

    /// <summary>An element view the visual stage can ask to place its items now (those the stage draws are skipped):
    /// where an item the stage lets go is drawn next, and the pose a Move Item to <c>MySlot</c> goes to.
    /// <paramref name="item"/> is the item the stage lets go or asks about.</summary>
    public interface IStagePlaces
    {
        void PlaceItems(Item item);
    }

    /// <summary>An element view whose items move while they stay (a conveyor carries them along): it says where it draws an
    /// item now, read only and cheaply. A Move Item to <c>MySlot</c> on it follows that place every frame and ends on it — the
    /// element's view takes the item over there, never a jump.</summary>
    public interface IStageSlots
    {
        bool SlotOf(Item item, out Vector3 position, out Quaternion rotation);
    }

    /// <summary>
    /// The 3D side of the view-only visual actions (architecture §3.21, §4.1): attached to the model's signal table when a
    /// scene run binds (<see cref="Bind"/>, <see cref="SignalHub.AttachViews"/>), it turns each <see cref="VisualCue"/> into a
    /// chain of timed tweens in model time and draws them from the smooth clock (<see cref="Tick"/>). It keeps one holder per
    /// item visual (an item a chain drives is drawn by the stage alone: the core views yield, <see cref="Drives"/>) and one
    /// per model part (a part a chain uses is exclusive: another item's step on it waits until it is free).
    /// <para>Timing: fixed durations first (seconds, speeds), fractions of the stay scaled into it, Rest the remainder, a
    /// chain longer than its stay compressed (<see cref="StageCheck.Compressed"/>); time lost waiting for the item or a part
    /// comes out of Rest; a move waiting for a place another item still stands on starts at the latest when its item steps
    /// would no longer fit the stay left. A move to <c>MySlot</c> on a view whose items move (<see cref="IStageSlots"/>: a
    /// conveyor) follows the slot every frame and ends on it. The model wins: an item that leaves before its chain ends is let go where it is drawn
    /// (<see cref="StageCheck.Late"/>) — except a chain on its exit (a carry-out), which goes on, capped at
    /// <see cref="CarryOutScreenSeconds"/> on screen; part steps after the item's (a table's return) outlive it. An item a
    /// chain has drawn stays where it is (blocked: last pose held) until it leaves, unless the chain ends with a move to
    /// <c>MySlot</c>, which hands it back to the element's own view. Paused: frozen (the clock's smooth time stands);
    /// faster: scaled with model time, a speed keeping an on-screen floor (<see cref="ScreenFloorSeconds"/>); fast detail
    /// mode (<see cref="Fast"/>): each action jumps to its end. Outside Play no run binds it, so reactions never draw.</para>
    /// <para>Read only for the model: nothing is scheduled, no item is moved in the engine. Places, parts and waypoints are
    /// resolved when it binds; a frame allocates nothing and searches no scene.</para>
    /// </summary>
    public sealed class VisualStage : IVisualCueSink
    {
        /// <summary>A hand-over that moves the item further than this (m) is a <see cref="StageCheck.PoseJump"/>.</summary>
        public const float PoseJumpDistance = 0.25f;
        /// <summary>A step timed by a speed lasts at least this long on screen (real seconds), whatever the run's speed.</summary>
        public const float ScreenFloorSeconds = 0.2f;
        /// <summary>A chain on an item's exit (a carry-out) draws the item after it left for at most this long on screen.</summary>
        public const float CarryOutScreenSeconds = 1f;
        /// <summary>A Rest step whose remainder is unknown (no stay at the signal) lasts this long on screen.</summary>
        public const float RestUnknownScreenSeconds = 0.5f;
        /// <summary>Entries the log keeps (the oldest go first).</summary>
        public const int LogCapacity = 256;

        /// <summary>The stage of the scene run, or null (no run, or a model without visual reactions).</summary>
        public static VisualStage Current { get; private set; }

        /// <summary>THE yield rule of the core views: true while the stage draws <paramref name="item"/> (a visual reaction's
        /// chain drives it, or has left it where it drew it in its element) — the view does not place it. False when no
        /// stage is bound, so the views of a model without visual reactions place every item themselves.</summary>
        public static bool Drives(Item item)
        {
            var stage = Current;
            return stage != null && item != null && stage.holds.TryGetValue(item, out var h) && h.Driving;
        }

        /// <summary><see cref="Drives(Item)"/> asked by the view of <paramref name="owner"/> while it places its items: an item
        /// coming into an element that has a visual reaction on its entry (not inside it yet: the view places it while the
        /// item is handed over, before the reaction fires) is claimed for that reaction, so the view does not move it from
        /// where it is drawn first; let go at the end of the frame if the reaction does not fire.</summary>
        public static bool Drives(Item item, SElement owner)
        {
            var stage = Current;
            if (stage == null || item == null) return false;
            if (stage.holds.TryGetValue(item, out var h) && h.Driving) return true;
            return owner != null && stage.ClaimEntering(item, owner);
        }

        /// <summary>True while a carry-out (a chain on the exit of the element the item left) draws <paramref name="item"/>:
        /// it is on its way from that element, by design not yet where its new element draws it (the view checks).</summary>
        public static bool CarriesOut(Item item)
        {
            var stage = Current;
            return stage != null && item != null && stage.holds.TryGetValue(item, out var h) && h.Queue.Count > 0
                   && h.Queue[0].CarryOut && !h.Queue[0].ItemDone;
        }

        /// <summary>Model time units per real second (the clock's speed): the on-screen floor of a speed, the carry-out cap.</summary>
        public double TimeScale = 1;
        /// <summary>Fast detail mode: every action is drawn at its end (the timing stays the model's).</summary>
        public bool Fast;

        /// <summary>True when bound to a model with visual reactions (cues come in).</summary>
        public bool Active { get; private set; }

        /// <summary>One thing the stage noticed, for the view checks.</summary>
        public readonly struct Entry
        {
            public readonly StageCheck Kind;
            public readonly double Time;
            /// <summary>The element concerned (the one that took the item for a jump).</summary>
            public readonly string Element;
            public readonly string Item, Reaction, Text;
            /// <summary>Metres (a jump), model time (late, compressed), the count of items (shared).</summary>
            public readonly float Amount;

            public Entry(StageCheck kind, double time, string element, string item, string reaction, float amount, string text)
            {
                Kind = kind; Time = time; Element = element; Item = item; Reaction = reaction; Amount = amount; Text = text;
            }
        }

        private readonly List<Entry> log = new List<Entry>();
        private readonly int[] counts = new int[4];

        /// <summary>What the stage noticed, oldest first (at most <see cref="LogCapacity"/>).</summary>
        public IReadOnlyList<Entry> Log => log;

        /// <summary>How many times <paramref name="kind"/> was noticed this run (also those the log dropped).</summary>
        public int Count(StageCheck kind) => counts[(int)kind];

        // ── the model's places, parts and holds ─────────────────────────────

        private sealed class Places
        {
            public Element Element;
            public SElement View;
            /// <summary>The model whose nodes the actions name: the element's view, or a team member's view (no element view
            /// of its own: its parts only).</summary>
            public Transform Root;
            public readonly Dictionary<string, Transform> Nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
            public readonly Dictionary<string, List<Transform>> Paths = new Dictionary<string, List<Transform>>(StringComparer.Ordinal);
            public readonly Dictionary<string, Part> Parts = new Dictionary<string, Part>(StringComparer.Ordinal);
            /// <summary>The item a move last brought to each named place (a work socket): the next item's move to it waits
            /// until that one has cleared it.</summary>
            public readonly Dictionary<string, Occupant> Occupants = new Dictionary<string, Occupant>(StringComparer.Ordinal);
            public Transform BaseT, ExitT, NextT;
            /// <summary>The element it hands on to (the first connected), whose free places a move to Next.Take reads.</summary>
            public SElement NextView;
            public Vector3 BaseLocal, ExitLocal, NextLocal;
            public bool HasNext, ExitReactions, EntryReactions;
            public string Name => Element != null ? Element.Name : "?";
        }

        private sealed class Occupant
        {
            public Item Item;
            public float Span;
        }

        private struct Attachment
        {
            public Chain Chain;
            public Item Item;
            public Vector3 LocalPos;
            public Quaternion LocalRot;
        }

        private sealed class Part
        {
            public string Name;
            public Places Owner;
            public Transform T;
            public Vector3 RestPos;
            public Quaternion RestRot;
            public bool RestActive;
            public Chain Holder;
            public double FreedAt = double.NegativeInfinity;
            public readonly List<Attachment> Attached = new List<Attachment>(2);
            public readonly Dictionary<string, Component> Effects = new Dictionary<string, Component>(StringComparer.Ordinal);
        }

        private sealed class Hold
        {
            public Item Item;
            /// <summary>The chains that still need the item, in the order they draw it.</summary>
            public readonly List<Chain> Queue = new List<Chain>(2);
            /// <summary>The element in which the item stays where the last chain left it, until it leaves.</summary>
            public Element Keeper;
            /// <summary>It left an element with a reaction on its exit: held until that carry-out arrives (in the same step).</summary>
            public bool AwaitCarryOut;
            /// <summary>It is being handed to an element with a reaction on its entry: held until that chain arrives.</summary>
            public bool AwaitEntry;
            /// <summary>The element it is being handed to (<see cref="AwaitEntry"/>).</summary>
            public Element EntryAt;
            /// <summary>Where it went after its exit (from the link layer's entry).</summary>
            public Element Receiver;
            public double FreedAt = double.NegativeInfinity;
            /// <summary>The element whose chain drawing the item was cut by its exit, and when: a carry-out of that element
            /// at that instant takes the item from where it is drawn (<see cref="Direct"/>).</summary>
            public Element CutFrom;
            public double CutAt = double.NaN;
            /// <summary>The element's own view is asked where it would draw it (a move to MySlot).</summary>
            public bool Suspended;
            public bool Driving => !Suspended && (Queue.Count > 0 || Keeper != null || AwaitCarryOut || AwaitEntry);
        }

        private sealed class Run
        {
            public ReactionActionKind Kind;
            public VisualAction A;
            public string Place;
            public int Group;
            public double Nominal, Dur;
            public bool Rest, FractionClass, Done, Begun;
            public Part Part;
            public Vector3 FromPos, ToPos;
            public Quaternion FromRot, ToRot;
            public bool TurnToo;
            /// <summary>A move to MySlot: the element's content when its target was last read (-1: not MySlot), and the
            /// progress at which it was re-aimed from where the item was drawn (0: never).</summary>
            public int SlotContent = -1;
            public float ReaimAt;
            /// <summary>A move to MySlot on a view whose items move (<see cref="IStageSlots"/>): drawn towards where the slot
            /// is at each frame, on it at the end.</summary>
            public bool Follow;
            public readonly List<Vector3> Path = new List<Vector3>(4);
            public readonly List<float> Cum = new List<float>(4);
            public float Length;
            public Component Effect;
            public bool OnItem => ReactionActionKinds.NeedsItem(Kind);
        }

        private sealed class Chain
        {
            public int Seq;
            public string ReactionName;
            public SignalKind Signal;
            public Places Places;
            public Item Item;
            public double Time, Stay;
            public bool CarryOut, HandBack;
            /// <summary>A carry-out drawn straight from where the item was left (<see cref="Direct"/>).</summary>
            public bool Direct;
            /// <summary>A carry-out: the element its item went to on its exit, and the stay that element knows for it (its
            /// item steps fit into it: the item is drawn there before it leaves that element).</summary>
            public Element FirstReceiver;
            public double ReceiverStay = double.NaN;
            public readonly List<Run> Steps = new List<Run>(4);
            public readonly List<int> GroupFirst = new List<int>(4);
            public readonly List<double> GroupDur = new List<double>(4), GroupBase = new List<double>(4);
            public readonly List<bool> GroupRest = new List<bool>(4);
            public readonly List<Part> Parts = new List<Part>(2);
            public readonly List<int> PartLastGroup = new List<int>(2);
            public int LastItemGroup = -1, Group;
            public double GroupStart, NextStart, RestDebt;
            public bool Running, Finished, Cut, ItemDone, PartsTaken, WaitedForPlace;
            public int GroupCount => GroupFirst.Count;
            public int GroupEnd(int g) => g + 1 < GroupFirst.Count ? GroupFirst[g + 1] : Steps.Count;
        }

        private SimClock clock;
        private readonly Dictionary<Element, Places> places = new Dictionary<Element, Places>();
        private readonly Dictionary<Item, Hold> holds = new Dictionary<Item, Hold>();
        private readonly List<Chain> active = new List<Chain>();
        private readonly List<Part> parts = new List<Part>();
        private readonly List<Hold> awaiting = new List<Hold>();
        private readonly Dictionary<GameObject, float> pivots = new Dictionary<GameObject, float>();
        private readonly Dictionary<GameObject, float> spans = new Dictionary<GameObject, float>();
        private readonly List<Element> hooked = new List<Element>();
        private readonly List<Element> exitReactionElements = new List<Element>();
        // the items that left an element at the current model time (a deferred cue may come after its item has gone on)
        private readonly List<(Item item, Element from)> leftNow = new List<(Item, Element)>();
        private double leftAt = double.NaN;
        // the items that entered an element at the current model time (where a carry-out's item went)
        private readonly List<(Item item, Element to)> enteredNow = new List<(Item, Element)>();
        private double enteredAt = double.NaN;
        private readonly HashSet<string> warned = new HashSet<string>(StringComparer.Ordinal);
        private Action<Element, Item> onEnter, onExit;
        private int seq, ticks;
        private readonly List<Hold> sweep = new List<Hold>();

        private struct Pending
        {
            public Item Item;
            public Element Receiver;
            public string From;
            /// <summary>Where the stage left it.</summary>
            public Vector3 Drawn;
            /// <summary>Checked for a jump (not an item only held for a reaction that did not fire).</summary>
            public bool HasVisual;
        }
        private readonly List<Pending> pending = new List<Pending>();
        private readonly List<SElement> placed = new List<SElement>();

        // ── binding ─────────────────────────────────────────────────────────

        /// <summary>Binds the stage to the model built on <paramref name="simClock"/> (after the components are bound, so
        /// each element's view is its component): resolves the places, parts, waypoints and effects the visual reactions
        /// name, hooks the elements' entries and exits and attaches the stage as the model's view. False (nothing hooked)
        /// when the model has no reaction of visual actions.</summary>
        public bool Bind(SimClock simClock)
        {
            if (simClock == null) throw new ArgumentNullException(nameof(simClock));
            Clear();
            clock = simClock;
            var hub = clock.Context.Signals;
            bool any = false;
            foreach (var r in hub.Reactions)
            {
                if (r == null || !r.NeedsView) continue;
                any = true;
                foreach (var source in r.Sources)
                {
                    var p = PlacesOf(source);
                    if (r.Signal == SignalKind.ItemExited && !p.ExitReactions) { p.ExitReactions = true; exitReactionElements.Add(source); }
                    bool movesItems = false;
                    foreach (var a in r.Actions) if (ReactionActionKinds.NeedsItem(a.Kind)) movesItems = true;
                    if (r.Signal == SignalKind.ItemEntered && movesItems) p.EntryReactions = true;
                    foreach (var a in r.Actions)
                    {
                        var v = a.Visual;
                        if (v == null || p.Root == null) continue;
                        if (ReactionActionKinds.UsesPart(a.Kind) && !string.IsNullOrWhiteSpace(v.Part))
                        {
                            var part = PartOf(p, v.Part.Trim());
                            if (part != null && a.Kind == ReactionActionKind.Effect && !string.IsNullOrWhiteSpace(v.Effect))
                                EffectOf(part, v.Effect.Trim());
                        }
                        if (!string.IsNullOrWhiteSpace(v.Via)) PathOf(p, v.Via);
                    }
                }
            }
            if (!any) { clock = null; places.Clear(); exitReactionElements.Clear(); return false; }
            onEnter = OnEnter;
            onExit = OnExit;
            foreach (var e in clock.Context.Elements)
            {
                if (e == null) continue;
                e.ItemEntered += onEnter;
                e.ItemExited += onExit;
                hooked.Add(e);
            }
            hub.AttachViews(this);
            Active = true;
            Current = this;
            return true;
        }

        /// <summary>The run is over (restart, stop): the parts back at their rest pose and shown as modelled, the effects
        /// stopped, the hooks removed and the view detached.</summary>
        public void Clear()
        {
            foreach (var part in parts)
            {
                if (part.T == null) continue;
                part.T.localPosition = part.RestPos;
                part.T.localRotation = part.RestRot;
                if (part.T.gameObject.activeSelf != part.RestActive) part.T.gameObject.SetActive(part.RestActive);
                foreach (var kv in part.Effects) SetEffect(kv.Value, false);
            }
            foreach (var e in hooked)
            {
                e.ItemEntered -= onEnter;
                e.ItemExited -= onExit;
            }
            hooked.Clear();
            if (clock != null && clock.Context.Signals.Views == this) clock.Context.Signals.DetachViews();
            clock = null;
            places.Clear();
            exitReactionElements.Clear();
            leftNow.Clear();
            enteredNow.Clear();
            enteredAt = double.NaN;
            leftAt = double.NaN;
            parts.Clear();
            holds.Clear();
            active.Clear();
            awaiting.Clear();
            pending.Clear();
            pivots.Clear();
            spans.Clear();
            warned.Clear();
            log.Clear();
            Array.Clear(counts, 0, counts.Length);
            Active = false;
            if (Current == this) Current = null;
        }

        // the view of a team's member (a vehicle, a crane), or null
        private static Transform MemberRoot(Element element)
        {
            if (!(element is SimuLean.Resources.TaskExecutor member)) return null;
            foreach (var team in UnityCompat.FindAll<UnityResourceTeam>())
            {
                if (team == null) continue;
                var executors = team.Executors;
                for (int i = 0; i < executors.Count; i++)
                    if (executors[i] == member)
                    {
                        var views = team.MemberViews;
                        return i < views.Count && views[i] != null ? views[i].transform : null;
                    }
            }
            return null;
        }

        private Places PlacesOf(Element element)
        {
            if (places.TryGetValue(element, out var p)) return p;
            p = new Places { Element = element, View = element.vElement as SElement };
            if (p.View == null)
            {
                // a team's member: its view is spawned when the run starts — resolved again until it is there
                p.Root = MemberRoot(element);
                if (p.Root == null) return p;
                places[element] = p;
                foreach (var t in p.Root.GetComponentsInChildren<Transform>(true))
                    if (t != p.Root && !p.Nodes.ContainsKey(t.name)) p.Nodes[t.name] = t;
                p.BaseT = p.ExitT = p.Root;
                return p;
            }
            places[element] = p;
            var root = p.View.transform;
            p.Root = root;
            // a name resolves as the element's own places do (StationModel.Position): a direct child, then its station
            // model's node, then the first under it — a decoration model beside it (a second booth) never takes its sockets
            foreach (Transform t in root)
                if (!p.Nodes.ContainsKey(t.name)) p.Nodes[t.name] = t;
            var model = p.View.GetComponent<StationModel>();
            var instance = model != null ? model.Instance : null;
            if (instance != null)
                foreach (var t in instance.GetComponentsInChildren<Transform>(true))
                    if (!p.Nodes.ContainsKey(t.name)) p.Nodes[t.name] = t;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t != root && !p.Nodes.ContainsKey(t.name)) p.Nodes[t.name] = t;
            BasePoint(p.View, out p.BaseT, out p.BaseLocal);
            // the exit: the element's way out (or a node named Exit), else the end its view works out (a paced line's last
            // pitch), else the downstream end (+X) of the footprint
            p.ExitT = ServicePlaces.Of(p.View).WayOut;
            if (p.ExitT == null) p.Nodes.TryGetValue("Exit", out p.ExitT);
            if (p.ExitT != null) p.ExitLocal = Vector3.zero;
            else if (p.View is IItemEnds ends)
            {
                p.ExitT = root;
                p.ExitLocal = root.InverseTransformPoint(ends.ReleaseWorld());
            }
            else
            {
                ItemVisuals.Footprint(p.View, out Vector3 size, out Vector3 top);
                p.ExitT = root;
                Vector3 local = root.InverseTransformPoint(top);
                float sx = Mathf.Abs(root.lossyScale.x) > 1e-6f ? Mathf.Abs(root.lossyScale.x) : 1f;
                p.ExitLocal = local + Vector3.right * (size.x * 0.5f / sx);
            }
            // the take point of the element it hands on to (the first connected)
            if (p.View.nextElements != null)
                foreach (var next in p.View.nextElements)
                    if (next != null)
                    {
                        BasePoint(next, out p.NextT, out p.NextLocal);
                        p.NextView = next;
                        p.HasNext = true;
                        break;
                    }
            return p;
        }

        // where an element's own view puts an item that comes in: its item position, else its first occupant place, else the
        // entry its view works out (a paced line's first pitch), else the top of its footprint (an item's bottom goes there)
        private static void BasePoint(SElement view, out Transform t, out Vector3 local)
        {
            foreach (var f in StationModel.ItemPositionFields)
            {
                var fi = view.GetType().GetField(f);
                if (fi != null && fi.FieldType == typeof(Transform) && fi.GetValue(view) is Transform ip && ip != null && ip != view.transform)
                {
                    t = ip; local = Vector3.zero;
                    return;
                }
            }
            var socket = ServicePlaces.Of(view).First(PlaceRole.Occupant);
            if (socket != null) { t = socket; local = Vector3.zero; return; }
            if (view is IItemEnds ends)
            {
                t = view.transform;
                local = t.InverseTransformPoint(ends.TakeWorld());
                return;
            }
            ItemVisuals.Footprint(view, out _, out Vector3 top);
            t = view.transform;
            local = t.InverseTransformPoint(top);
        }

        private Part PartOf(Places p, string name)
        {
            if (p.Parts.TryGetValue(name, out var part)) return part;
            if (!p.Nodes.TryGetValue(name, out var t)) { p.Parts[name] = null; return null; }
            part = new Part { Name = name, Owner = p, T = t, RestPos = t.localPosition, RestRot = t.localRotation, RestActive = t.gameObject.activeSelf };
            p.Parts[name] = part;
            parts.Add(part);
            return part;
        }

        private static Component EffectOf(Part part, string effect)
        {
            if (part.Effects.TryGetValue(effect, out var c)) return c;
            c = null;
            // a particle system or a light on the node of that name under the part (the part itself included)
            foreach (var t in part.T.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != effect) continue;
                var ps = t.GetComponent<ParticleSystem>();
                if (ps != null) { c = ps; break; }
                var light = t.GetComponent<Light>();
                if (light != null) { c = light; break; }
            }
            part.Effects[effect] = c;
            return c;
        }

        // the waypoints of a via: a node pattern (Path_*: every node so named, by its number) or names separated by '|'
        private List<Transform> PathOf(Places p, string via)
        {
            if (p.Paths.TryGetValue(via, out var list)) return list;
            list = new List<Transform>();
            foreach (string raw in via.Split('|'))
            {
                string w = raw.Trim();
                if (w.Length == 0) continue;
                if (w.EndsWith("*", StringComparison.Ordinal))
                {
                    string prefix = w.Substring(0, w.Length - 1);
                    var found = new List<(int n, string name, Transform t)>();
                    foreach (var kv in p.Nodes)
                        if (kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                        {
                            int.TryParse(kv.Key.Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n);
                            found.Add((n, kv.Key, kv.Value));
                        }
                    found.Sort((a, b) => a.n != b.n ? a.n.CompareTo(b.n) : string.CompareOrdinal(a.name, b.name));
                    foreach (var f in found) list.Add(f.t);
                }
                else if (p.Nodes.TryGetValue(w, out var t)) list.Add(t);
            }
            p.Paths[via] = list;
            return list;
        }

        // ── the model's hooks (in the engine's step: bookkeeping only) ──────

        private void OnEnter(Element element, Item item)
        {
            double now = clock.GetSimulationTime();
            if (now != enteredAt) { enteredNow.Clear(); enteredAt = now; }
            enteredNow.Add((item, element));
            if (holds.TryGetValue(item, out var h))
            {
                h.Receiver = element;
                // a carry-out still drawing the item when it goes on past the element it was carried to (the run is faster
                // than the drawing): carried on to where the element it enters now draws it, never let go far from it
                for (int i = 0; i < h.Queue.Count; i++)
                {
                    var c = h.Queue[i];
                    if (!c.CarryOut || c.ItemDone || c.Places.Element == element) continue;
                    if (c.FirstReceiver == null)
                    {
                        c.FirstReceiver = element;
                        Replan(c, element.KnownStay(item));   // not started yet: fitted into the stay its receiver knows
                    }
                    else if (c.FirstReceiver != element) Retarget(h, i, element, now);
                }
            }
            for (int i = 0; i < pending.Count; i++)
                if (pending[i].Item == item)
                {
                    var p = pending[i];
                    p.Receiver = element;
                    pending[i] = p;
                }
        }

        // the model wins: the chains drawing the item in the element it leaves stop drawing it where it is
        private void OnExit(Element element, Item item)
        {
            double now = clock.GetSimulationTime();
            if (now != leftAt) { leftNow.Clear(); leftAt = now; }
            leftNow.Add((item, element));
            if (!holds.TryGetValue(item, out var h)) return;
            bool carryOut = false;
            for (int i = h.Queue.Count - 1; i >= 0; i--)
            {
                if (i >= h.Queue.Count) continue;
                var c = h.Queue[i];
                if (c.CarryOut) { carryOut = true; continue; }
                if (c.Places.Element != element) continue;
                // the chain up to the exit's instant first: one that ends by now hands the item on at its end pose
                Advance(c, now);
                Draw(c, now);
                if (c.ItemDone || !h.Queue.Contains(c)) continue;
                double left = PlannedItemEnd(c) - now;
                // a chain that ends as its item leaves is on time (a turn timed to the rest of the stay); in fast detail mode
                // every step is drawn at its end, a frame at the least, so a chain cut short there is by design: not noted
                if (left > SimTime.Epsilon && !Fast)
                    Note(StageCheck.Late, now, c.Places.Name, item, c.ReactionName, (float)left,
                         $"{ItemName(item)} left {c.Places.Name} {Num(left)} before the chain of reaction '{c.ReactionName}' " +
                         $"ended (on {c.Signal} at {Num(c.Time)}): taken over where it was drawn — shorten the chain or time it by fractions of the stay.");
                CutItem(c);
                h.Queue.Remove(c);
                h.CutFrom = element;
                h.CutAt = now;
            }
            // a carry-out of this element planned from where its chain would have left the item (its slot): the item is
            // not there, so it is carried straight from where it is drawn instead (its part steps go on without it)
            if (h.CutFrom == element && h.CutAt == now)
                for (int i = 0; i < h.Queue.Count; i++)
                    if (h.Queue[i].CarryOut && h.Queue[i].Places.Element == element && !h.Queue[i].Direct) Direct(h, i, now);
            if (h.Keeper == element) h.Keeper = null;
            if (h.EntryAt == element) h.AwaitEntry = false;   // not the giver's exit: the claim is the receiver's
            h.Receiver = null;
            if (!carryOut && places.TryGetValue(element, out var p) && p.ExitReactions && !h.AwaitCarryOut)
            {
                h.AwaitCarryOut = true;
                awaiting.Add(h);
            }
            if (!h.Driving) Release(h, null, element.Name);
        }

        // an item being handed to an element with an entry reaction (not inside it yet): held where it is drawn until the
        // reaction's chain arrives (in the same step), else let go at the end of the frame
        private bool ClaimEntering(Item item, SElement owner)
        {
            var e = owner.GetElement();
            if (e == null) return false;
            if (Inside(e, item)) return false;   // inside already: its view places it
            bool entry = places.TryGetValue(e, out var p) && p.EntryReactions;
            if (!entry && !InsideAnExitReactionElement(item)) return false;
            if (!holds.TryGetValue(item, out var h)) holds[item] = h = new Hold { Item = item };
            if (!h.AwaitEntry)
            {
                h.AwaitEntry = true;
                awaiting.Add(h);
            }
            h.Receiver = e;
            h.EntryAt = e;
            return true;
        }

        // inside the element or one of its entry ports (a combiner's component waits in its input)
        private static bool Inside(Element e, Item item)
        {
            if (((ICollection<Item>)e.StatsCollector.ItemsInside).Contains(item)) return true;
            var ports = e.EntryPorts;
            for (int i = 0; i < ports.Count; i++)
                if (((ICollection<Item>)ports[i].StatsCollector.ItemsInside).Contains(item)) return true;
            return false;
        }

        // still inside an element with a reaction on its exit: being handed on, its carry-out comes after the receiver's view
        // placed it
        private bool InsideAnExitReactionElement(Item item)
        {
            for (int i = 0; i < exitReactionElements.Count; i++)
                if (((ICollection<Item>)exitReactionElements[i].StatsCollector.ItemsInside).Contains(item)) return true;
            return false;
        }

        private bool LeftNow(Item item, Element from)
        {
            for (int i = 0; i < leftNow.Count; i++)
                if (leftNow[i].item == item && leftNow[i].from == from) return true;
            return false;
        }

        // ── the cues ────────────────────────────────────────────────────────

        /// <summary>A view-only reaction fired: its steps become a chain drawn from the cue's time on.</summary>
        public void OnCue(VisualCue cue)
        {
            if (!Active || cue == null || cue.Source == null || cue.Steps.Count == 0) return;
            var p = PlacesOf(cue.Source);
            if (p.Root == null) return;
            var c = new Chain
            {
                Seq = seq++, ReactionName = cue.Reaction.Name, Signal = cue.Signal, Places = p, Item = cue.Item,
                Time = cue.Time, Stay = cue.Stay, NextStart = cue.Time, CarryOut = cue.Signal == SignalKind.ItemExited,
            };
            Part ridden = null;
            for (int i = 0; i < cue.Steps.Count; i++)
            {
                var s = cue.Steps[i];
                var run = new Run { Kind = s.Kind, A = s.Action, Place = s.Place, Nominal = s.Duration };
                if (i == 0 || !s.Action.WithPrevious) c.GroupFirst.Add(i);
                run.Group = c.GroupFirst.Count - 1;
                if (ReactionActionKinds.UsesPart(s.Kind) && !string.IsNullOrWhiteSpace(s.Action.Part))
                {
                    run.Part = PartOf(p, s.Action.Part.Trim());
                    if (run.Part == null) WarnOnce(p, "part", s.Action.Part);
                    else
                    {
                        int k = c.Parts.IndexOf(run.Part);
                        if (k < 0) { c.Parts.Add(run.Part); c.PartLastGroup.Add(run.Group); }
                        else c.PartLastGroup[k] = run.Group;
                    }
                    if (run.Part != null && s.Kind == ReactionActionKind.Effect && !string.IsNullOrWhiteSpace(s.Action.Effect))
                        run.Effect = EffectOf(run.Part, s.Action.Effect.Trim());
                }
                if (c.Item != null && run.OnItem) c.LastItemGroup = run.Group;
                // a part the item rides moves the item, and so does a part that carries that one (a crane's travel carrying
                // its forks): their steps are the item's too
                if (s.Kind == ReactionActionKind.AttachItem) ridden = run.Part;
                else if (s.Kind == ReactionActionKind.DetachItem && (run.Part == null || run.Part == ridden)) ridden = null;
                else if (c.Item != null && ridden != null && run.Part != null
                         && (run.Part == ridden || (ridden.T != null && run.Part.T != null && ridden.T.IsChildOf(run.Part.T))))
                    c.LastItemGroup = run.Group;
                c.Steps.Add(run);
            }
            // the last move of the item to its own slot hands it back to the element's view
            for (int i = c.Steps.Count - 1; i >= 0; i--)
                if (c.Steps[i].OnItem)
                {
                    c.HandBack = c.Steps[i].Kind == ReactionActionKind.MoveItem && c.Steps[i].Place == "MySlot";
                    break;
                }
            Plan(c);
            if (c.LastItemGroup >= 0 && !c.CarryOut && clock != null && leftAt == clock.GetSimulationTime() && LeftNow(c.Item, p.Element))
            {
                // the cue came after its item went on (a deferred delivery): nothing of it is drawn on the item
                Note(StageCheck.Late, cue.Time, p.Name, c.Item, c.ReactionName, (float)Math.Max(0, PlannedItemEnd(c) - cue.Time),
                     $"{ItemName(c.Item)} left {p.Name} before the chain of reaction '{c.ReactionName}' (on {c.Signal} at {Num(cue.Time)}) " +
                     "began: its item steps are skipped — give the reaction Immediate timing, or put it on the element the item stays in.");
                c.Cut = true;
                c.ItemDone = true;
            }
            else if (c.LastItemGroup >= 0)
            {
                if (!holds.TryGetValue(c.Item, out var h)) holds[c.Item] = h = new Hold { Item = c.Item };
                if (c.CarryOut)
                {
                    h.AwaitCarryOut = false;
                    if (h.Receiver == null && clock != null && enteredAt == clock.GetSimulationTime())
                        for (int i = enteredNow.Count - 1; i >= 0; i--)
                            if (enteredNow[i].item == c.Item && enteredNow[i].to != p.Element) { h.Receiver = enteredNow[i].to; break; }
                    if (h.Receiver != p.Element && h.Receiver != null)
                    {
                        c.FirstReceiver = h.Receiver;
                        Replan(c, h.Receiver.KnownStay(c.Item));
                    }
                }
                if (c.Signal == SignalKind.ItemEntered) h.AwaitEntry = false;
                // drawn on by this chain: a release earlier in the step (the element it left let it go) is no hand-over to an
                // element's view any more — checked against its old pose once this chain had drawn it on within one frame
                // (a fast run), it counted the chain's own ride as a jump
                for (int i = pending.Count - 1; i >= 0; i--) if (pending[i].Item == c.Item) pending.RemoveAt(i);
                // in the order the item meets them: its entry before what the element does with it at the same instant
                int at = h.Queue.Count;
                while (at > 0 && Before(c, h.Queue[at - 1])) at--;
                h.Queue.Insert(at, c);
                active.Add(c);
                // a carry-out signalled after its element's chain was cut at the exit (a deferred delivery)
                if (c.CarryOut && h.CutFrom == p.Element && clock != null && h.CutAt == clock.GetSimulationTime()) Direct(h, at, cue.Time);
                return;
            }
            active.Add(c);
        }

        private static int Rank(SignalKind k) => k == SignalKind.ItemEntered || k == SignalKind.ItemExited ? 0 : 1;

        private static bool Before(Chain a, Chain b)
        {
            if (a.Time != b.Time) return a.Time < b.Time;
            int ra = Rank(a.Signal), rb = Rank(b.Signal);
            if (ra != rb) return ra < rb;
            return a.Seq < b.Seq;
        }

        // the durations: fixed first, fractions scaled into the stay, Rest the remainder; a chain longer than its stay
        // compressed. Speeds are measured along the poses the chain plans, from where the item is drawn now.
        private void Plan(Chain c)
        {
            var go = c.Item?.vItem as GameObject;
            Vector3 pos = go != null ? go.transform.position : c.Places.Root.position;
            Quaternion rot = go != null ? go.transform.rotation : c.Places.Root.rotation;
            double floor = ScreenFloorSeconds * Math.Max(0, TimeScale);
            foreach (var r in c.Steps)
            {
                var a = r.A;
                bool instant = r.Kind == ReactionActionKind.AttachItem || r.Kind == ReactionActionKind.DetachItem
                               || r.Kind == ReactionActionKind.ShowPart || r.Kind == ReactionActionKind.HidePart;
                if (instant) { r.Nominal = 0; continue; }
                switch (a.DurationMode)
                {
                    case VisualDuration.Seconds: r.Nominal = Positive(a.Duration); break;
                    case VisualDuration.Fraction:
                        if (double.IsNaN(r.Nominal)) r.Rest = true;   // a fraction of a stay the signal did not know
                        else r.FractionClass = true;
                        break;
                    case VisualDuration.Rest: r.Rest = true; break;
                    case VisualDuration.Speed:
                    {
                        double speed = Positive(a.Duration);
                        double distance = 0;
                        if (r.Kind == ReactionActionKind.MoveItem)
                        {
                            Vector3 to = EstimateTarget(c, r, pos, go);
                            distance = a.Motion == VisualMotion.Square ? SquareLength(c.Places, pos, to) : PathLength(c.Places, a.Via, pos, to, go);
                            pos = to;
                        }
                        else if (r.Kind == ReactionActionKind.TurnItem)
                        {
                            Quaternion to = TurnTarget(c, r, rot);
                            distance = Quaternion.Angle(rot, to);
                            rot = to;
                        }
                        else if (r.Kind == ReactionActionKind.AnimatePart && r.Part != null)
                        {
                            // estimated from the part's pose when the cue comes (a part's MySlot as the element's base
                            // point): a rotation back to rest in degrees, a translation to a place along its axis
                            var t = r.Part.T;
                            bool along = a.Motion == VisualMotion.Translate && double.IsNaN(a.Amount);
                            if (r.Place == RestPlace)
                                distance = a.Motion == VisualMotion.Rotate ? Quaternion.Angle(t.localRotation, r.Part.RestRot)
                                                                           : Vector3.Distance(t.localPosition, r.Part.RestPos);
                            else if ((along || a.Motion == VisualMotion.ToPlace) && PlacePoint(c, r.Place, null, out Vector3 at, out _))
                                distance = along ? Mathf.Abs(Vector3.Dot(at - t.position, (t.parent != null ? t.parent.rotation : Quaternion.identity) * t.localRotation * Axis(a.Axis)))
                                                 : Vector3.Distance(t.position, at);
                            else distance = Math.Abs(double.IsNaN(a.Amount) ? 0 : a.Amount);
                        }
                        r.Nominal = speed > 0 ? Math.Max(distance / speed, floor) : 0;
                        if (r.Kind == ReactionActionKind.Effect) r.Nominal = Positive(a.Duration);
                        break;
                    }
                }
                if (r.Kind == ReactionActionKind.AnimatePart && a.ReturnAfter && !r.Rest) r.Nominal *= 2;   // there and back
                if (r.Kind == ReactionActionKind.MoveItem && a.DurationMode != VisualDuration.Speed) pos = EstimateTarget(c, r, pos, go);
            }
            // a turn timed by a speed alongside a move timed by one turns on the way, over the move: the one speed given is
            // the move's metres per second, never read as the turn's degrees per second (0.75 m/s made a half turn 240 s)
            for (int g = 0; g < c.GroupCount; g++)
            {
                double move = -1;
                for (int i = c.GroupFirst[g]; i < c.GroupEnd(g); i++)
                    if (c.Steps[i].Kind == ReactionActionKind.MoveItem && c.Steps[i].A.DurationMode == VisualDuration.Speed)
                        move = Math.Max(move, c.Steps[i].Nominal);
                if (move < 0) continue;
                for (int i = c.GroupFirst[g]; i < c.GroupEnd(g); i++)
                    if (c.Steps[i].Kind == ReactionActionKind.TurnItem && c.Steps[i].A.DurationMode == VisualDuration.Speed)
                        c.Steps[i].Nominal = move;
            }

            int window = c.LastItemGroup >= 0 ? c.LastItemGroup : c.GroupCount - 1;
            double budget = c.CarryOut ? CarryOutScreenSeconds * Math.Max(0, TimeScale) : c.Stay;
            if (c.CarryOut && c.ReceiverStay > 0 && c.ReceiverStay < budget) budget = c.ReceiverStay;
            bool known = budget > 0 && !double.IsNaN(budget) && !double.IsInfinity(budget);
            double restUnknown = RestUnknownScreenSeconds * Math.Max(0, TimeScale);
            // the groups' fixed and fractional parts
            var fixedPart = new double[c.GroupCount];
            var fracPart = new double[c.GroupCount];
            var rest = new bool[c.GroupCount];
            foreach (var r in c.Steps)
            {
                if (r.Rest) rest[r.Group] = true;
                else if (r.FractionClass) fracPart[r.Group] = Math.Max(fracPart[r.Group], r.Nominal);
                else fixedPart[r.Group] = Math.Max(fixedPart[r.Group], r.Nominal);
            }
            double k = 1, s = 1;
            if (known)
            {
                double total = 0, sumFixed = 0;
                for (int g = 0; g <= window; g++) { total += Math.Max(fixedPart[g], fracPart[g]); sumFixed += fixedPart[g]; }
                if (total > budget + 1e-9)
                {
                    if (sumFixed >= budget) { k = 0; s = sumFixed > 0 ? budget / sumFixed : 1; }
                    else
                    {
                        double lo = 0, hi = 1;
                        for (int it = 0; it < 40; it++)
                        {
                            double mid = (lo + hi) * 0.5, sum = 0;
                            for (int g = 0; g <= window; g++) sum += Math.Max(fixedPart[g], mid * fracPart[g]);
                            if (sum > budget) hi = mid; else lo = mid;
                        }
                        k = lo;
                    }
                    // a carry-out is fitted on purpose (into its screen cap, or the stay of the element it went to)
                    if (!c.CarryOut)
                    Note(StageCheck.Compressed, c.Time, c.Places.Name, c.Item, c.ReactionName, (float)(total - budget),
                         $"{c.Places.Name}: the chain of reaction '{c.ReactionName}' (on {c.Signal} at {Num(c.Time)}) needs {Num(total)} but " +
                         (c.CarryOut ? $"a carry-out is capped at {Num(budget)}" : $"the stay is {Num(budget)}") +
                         ": compressed to fit — shorten its fixed durations or time it by fractions of the stay.");
                }
            }
            double baseSum = 0;
            int restGroups = 0;
            for (int g = 0; g < c.GroupCount; g++)
            {
                bool inWindow = g <= window;
                double gs = inWindow && known ? s : 1, gk = inWindow && known ? k : 1;
                double b = Math.Max(fixedPart[g] * gs, fracPart[g] * gk);
                c.GroupBase.Add(b);
                c.GroupDur.Add(b);
                c.GroupRest.Add(rest[g] && inWindow && known);
                if (inWindow) { baseSum += b; if (rest[g] && known) restGroups++; }
                else if (rest[g]) c.GroupDur[g] = Math.Max(b, restUnknown);
                if (inWindow && rest[g] && !known) c.GroupDur[g] = Math.Max(b, restUnknown);
            }
            if (known && restGroups > 0)
            {
                double share = Math.Max(0, budget - baseSum) / restGroups;
                for (int g = 0; g <= window; g++) if (c.GroupRest[g]) c.GroupDur[g] = c.GroupBase[g] + share;
            }
            foreach (var r in c.Steps)
            {
                bool inWindow = r.Group <= window && known;
                r.Dur = r.Rest ? c.GroupDur[r.Group] : r.Nominal * (inWindow ? (r.FractionClass ? k : s) : 1);
            }
        }

        private static double Positive(double v) => double.IsNaN(v) || v < 0 ? 0 : v;

        // ── the frame ───────────────────────────────────────────────────────

        /// <summary>Draws the chains at model time <paramref name="now"/> (the clock's smooth time; never past the clock).
        /// Nothing allocated, no scene searched.</summary>
        public void Tick(double now)
        {
            if (!Active) return;
            // the timelines up to now: groups that ended, the next ones started at their exact model time
            int passes = active.Count + 2;
            for (int pass = 0; pass < passes; pass++)
            {
                bool any = false;
                for (int i = 0; i < active.Count; i++) any |= Advance(active[i], now);
                if (!any) break;
            }
            // the drawing: parts, the items riding them, then the items moving on their own
            for (int i = 0; i < active.Count; i++) Evaluate(active[i], now, partsPass: true);
            UpdateAttachments();
            for (int i = 0; i < active.Count; i++) Evaluate(active[i], now, partsPass: false);

            // a carry-out that did not come (its condition did not hold): the item is let go
            for (int i = 0; i < awaiting.Count; i++)
            {
                var h = awaiting[i];
                if (!h.AwaitCarryOut && !h.AwaitEntry) continue;
                h.AwaitCarryOut = false;
                h.AwaitEntry = false;
                if (!h.Driving) Release(h, h.Receiver, null, check: false);
            }
            awaiting.Clear();

            // the items let go: the element that has them now draws them (its own view, once per view), from where the stage
            // left them; a view that places its items in its own frame step does so by itself
            for (int i = 0; i < pending.Count; i++)
            {
                var p = pending[i];
                if (IsDriving(p.Item) || p.Receiver == null || !(p.Receiver.vElement is SElement view) || !PlacesOnDemand(view)) continue;
                if (view is UnityPacedLine) PlaceByBaseView(view, p.Item);   // a line places each vehicle on its pitch
                else if (!placed.Contains(view)) { placed.Add(view); PlaceByBaseView(view, p.Item); }
            }
            placed.Clear();
            for (int i = 0; i < pending.Count; i++)
            {
                var p = pending[i];
                if (!p.HasVisual || IsDriving(p.Item) || p.Receiver == null || !(p.Item.vItem is GameObject go) || go == null) continue;
                if (!(p.Receiver.vElement is SElement view) || !PlacesOnDemand(view)) continue;
                float d = Vector3.Distance(p.Drawn, go.transform.position);
                if (d > PoseJumpDistance && !Fast)   // fast detail mode: a hand-over drawn at a step's end may leap, by design
                    Note(StageCheck.PoseJump, now, p.Receiver.Name, p.Item, null, d,
                         $"{p.Receiver.Name} took {ItemName(p.Item)} {d.ToString("0.00", CultureInfo.InvariantCulture)} m away from where the " +
                         $"stage left it{(p.From != null ? " at " + p.From : "")} (a jump at the hand-over): end the chain at Next.Take, or give " +
                         $"{p.Receiver.Name} a ride-in (a reaction on its ItemEntered: Move Item to MySlot).");
            }
            pending.Clear();

            // now and then, the holds of items whose visual is gone (consumed where no exit is signalled)
            if ((++ticks & 63) == 0)
            {
                foreach (var kv in holds)
                    if (kv.Value.Queue.Count == 0 && !(kv.Key.vItem is GameObject g && g != null)) sweep.Add(kv.Value);
                for (int i = 0; i < sweep.Count; i++) { holds.Remove(sweep[i].Item); Detach(sweep[i].Item, null); }
                sweep.Clear();
            }

            // the finished chains go (in place: nothing allocated)
            int w = 0;
            for (int i = 0; i < active.Count; i++) if (!active[i].Finished) active[w++] = active[i];
            if (w < active.Count) active.RemoveRange(w, active.Count - w);
        }

        private bool Advance(Chain c, double now)
        {
            bool progressed = false;
            while (!c.Finished)
            {
                if (!c.Running)
                {
                    if (c.Group >= c.GroupCount) { Finish(c); return true; }
                    double start = c.NextStart;
                    Hold h = null;
                    if (!c.ItemDone && c.LastItemGroup >= 0)
                    {
                        if (!holds.TryGetValue(c.Item, out h) || h.Queue.Count == 0 || h.Queue[0] != c) return progressed;   // another chain draws it first
                        if (h.FreedAt > start) start = h.FreedAt;
                    }
                    int end = c.GroupEnd(c.Group);
                    bool usesPart = false;
                    for (int i = c.GroupFirst[c.Group]; i < end; i++) usesPart |= c.Steps[i].Part != null;
                    if (usesPart && !c.PartsTaken)
                    {
                        // exclusive parts, all of the chain's at once (two chains never hold one part each and wait on the other)
                        for (int k = 0; k < c.Parts.Count; k++)
                        {
                            var part = c.Parts[k];
                            if (c.PartLastGroup[k] < c.Group) continue;
                            if (part.Holder != null && part.Holder != c)
                            {
                                // a carry-out never waits for a part another chain holds (its item is counted downstream
                                // already): the item is carried straight on, the part steps dropped
                                if (c.CarryOut && !c.Direct && !c.ItemDone && h != null && h.Queue.Count > 0 && h.Queue[0] == c)
                                {
                                    Direct(h, 0, Math.Max(start, c.NextStart));
                                    return true;
                                }
                                return progressed;   // it waits until the part is free
                            }
                            if (part.FreedAt > start) start = part.FreedAt;
                        }
                    }
                    // a move to a named place another item still stands on (it left the element, drawn there yet by the
                    // next one): it waits until that one has cleared it, and starts then — but never past the latest start
                    // that still draws the item's steps inside its stay (the model wins: an element after it that keeps the
                    // other item there, blocked, never leaves this one where it was until it goes on)
                    if (!c.ItemDone && c.Item != null && PlaceTaken(c, c.Group))
                    {
                        double latest = LatestStart(c, now, out double window);
                        if (!(latest <= now)) { c.WaitedForPlace = true; return progressed; }
                        c.WaitedForPlace = false;
                        if (latest > start) start = latest;
                        // the stay became known too late to start on time (after a setup): from now, fitted into what is left
                        if (start < now) { FitItemSteps(c, latest + window - now, window); start = now; }
                    }
                    if (c.WaitedForPlace) { c.WaitedForPlace = false; if (now > start) start = now; }
                    if (start > now) return progressed;
                    double wait = start - c.NextStart;
                    if (wait > 1e-9) c.RestDebt += wait;
                    if (c.GroupRest[c.Group] && c.RestDebt > 0)
                    {
                        // time lost waiting comes out of Rest
                        double take = Math.Min(c.RestDebt, c.GroupDur[c.Group] - c.GroupBase[c.Group]);
                        if (take > 0)
                        {
                            c.GroupDur[c.Group] -= take;
                            c.RestDebt -= take;
                            for (int i = c.GroupFirst[c.Group]; i < end; i++) if (c.Steps[i].Rest) c.Steps[i].Dur = c.GroupDur[c.Group];
                        }
                    }
                    if (usesPart && !c.PartsTaken)
                    {
                        for (int k = 0; k < c.Parts.Count; k++) if (c.PartLastGroup[k] >= c.Group) c.Parts[k].Holder = c;
                        c.PartsTaken = true;
                    }
                    c.GroupStart = start;
                    c.Running = true;
                    for (int i = c.GroupFirst[c.Group]; i < end; i++) Begin(c, c.Steps[i], h);
                    progressed = true;
                }
                double groupEnd = c.GroupStart + c.GroupDur[c.Group];
                if (groupEnd > now) return progressed;
                // the group ended: its steps at their end, the parts it was the last to use freed
                int last = c.GroupEnd(c.Group);
                for (int i = c.GroupFirst[c.Group]; i < last; i++) Complete(c, c.Steps[i]);
                UpdateAttachments();
                for (int k = 0; k < c.Parts.Count; k++)
                    if (c.PartLastGroup[k] == c.Group && c.Parts[k].Holder == c) { c.Parts[k].Holder = null; c.Parts[k].FreedAt = groupEnd; }
                if (c.Group == c.LastItemGroup && !c.ItemDone) ItemWindowDone(c, groupEnd);
                c.Running = false;
                c.NextStart = groupEnd;
                c.Group++;
                progressed = true;
            }
            return progressed;
        }

        private void Begin(Chain c, Run r, Hold h)
        {
            r.Begun = true;
            r.Done = false;
            if (r.OnItem && (c.ItemDone || c.Item == null)) { r.Done = true; return; }   // let go: the item steps are skipped
            var go = c.Item?.vItem as GameObject;
            switch (r.Kind)
            {
                case ReactionActionKind.MoveItem:
                {
                    if (go == null) { r.Done = true; return; }
                    Detach(c.Item, null);
                    var t = go.transform;
                    r.FromPos = t.position;
                    r.FromRot = t.rotation;
                    r.TurnToo = false;
                    r.ToRot = r.FromRot;
                    r.ReaimAt = 0f;
                    r.SlotContent = -1;
                    r.Follow = false;
                    if (r.Place == "MySlot")
                    {
                        r.ToPos = SlotPose(c, h, go, out r.ToRot, out r.TurnToo);
                        r.Follow = c.Places.View is IStageSlots;
                        if (!r.Follow && c.Places.Element != null) r.SlotContent = ContentKey(c.Places.Element);
                    }
                    else r.ToPos = PlacePoint(c, r.Place, go, out Vector3 at, out _) ? at : r.FromPos;
                    BuildPath(c.Places, r, go);
                    return;
                }
                case ReactionActionKind.TurnItem:
                    if (go == null) { r.Done = true; return; }
                    r.FromRot = go.transform.rotation;
                    r.ToRot = TurnTarget(c, r, r.FromRot);
                    return;
                case ReactionActionKind.AnimatePart:
                {
                    if (r.Part == null || r.Part.T == null) { r.Done = true; return; }
                    var t = r.Part.T;
                    r.FromPos = t.localPosition;
                    r.FromRot = t.localRotation;
                    r.ToPos = r.FromPos;
                    r.ToRot = r.FromRot;
                    var a = r.A;
                    if (r.Place == RestPlace) { r.ToPos = r.Part.RestPos; r.ToRot = r.Part.RestRot; return; }   // back to its rest pose
                    double amount = double.IsNaN(a.Amount) ? 0 : a.Amount;
                    switch (a.Motion)
                    {
                        case VisualMotion.Translate:
                            if (double.IsNaN(a.Amount) && r.Place != null) r.ToPos = AlongAxisTo(c, h, r, t);
                            else
                            {
                                // the amount is metres in the world: a parent of another scale (a queue's flat pad) does not change them
                                Vector3 along = r.FromRot * Axis(a.Axis) * (float)amount;
                                r.ToPos = r.FromPos + (t.parent != null ? t.parent.InverseTransformVector(t.parent.rotation * along) : along);
                            }
                            break;
                        case VisualMotion.ToPlace:
                            if (PartTarget(c, h, r.Place, out Vector3 world))
                                r.ToPos = t.parent != null ? t.parent.InverseTransformPoint(world) : world;
                            break;
                        default: r.ToRot = r.FromRot * Quaternion.AngleAxis((float)amount, Axis(a.Axis)); break;
                    }
                    return;
                }
                case ReactionActionKind.AttachItem:
                {
                    if (go == null || r.Part == null || r.Part.T == null) { r.Done = true; return; }
                    Detach(c.Item, null);
                    var part = r.Part;
                    for (int i = 0; i < part.Attached.Count; i++)
                        if (part.Attached[i].Item != c.Item)
                        {
                            Note(StageCheck.PartShared, c.NextStart, c.Places.Name, c.Item, c.ReactionName, part.Attached.Count + 1,
                                 $"{c.Places.Name}: part '{part.Name}' carries {ItemName(c.Item)} and {ItemName(part.Attached[i].Item)} at once " +
                                 "(an exclusive part shared): let the first item off (Detach Item) before the next one's chain uses the part.");
                            break;
                        }
                    var pt = part.T;
                    part.Attached.Add(new Attachment
                    {
                        Chain = c, Item = c.Item,
                        LocalPos = pt.InverseTransformPoint(go.transform.position),
                        LocalRot = Quaternion.Inverse(pt.rotation) * go.transform.rotation,
                    });
                    r.Done = true;
                    return;
                }
                case ReactionActionKind.DetachItem:
                    Detach(c.Item, r.Part);
                    r.Done = true;
                    return;
                case ReactionActionKind.ShowPart:
                case ReactionActionKind.HidePart:
                    if (r.Part != null && r.Part.T != null)
                    {
                        bool show = r.Kind == ReactionActionKind.ShowPart;
                        if (r.Part.T.gameObject.activeSelf != show) r.Part.T.gameObject.SetActive(show);
                    }
                    r.Done = true;
                    return;
                case ReactionActionKind.Effect:
                    if (r.Effect == null) { r.Done = true; return; }
                    SetEffect(r.Effect, true);
                    return;
            }
        }

        private void Complete(Chain c, Run r)
        {
            if (!r.Done) Apply(c, r, 1f);
            r.Done = true;
            // the item stands on that place now: the next item's move to it waits until it has cleared it
            if (r.Kind == ReactionActionKind.MoveItem && !c.ItemDone && c.Item?.vItem is GameObject go && go != null && ExclusivePlace(c.Places, r.Place))
            {
                if (!c.Places.Occupants.TryGetValue(r.Place, out var o)) c.Places.Occupants[r.Place] = o = new Occupant();
                o.Item = c.Item;
                o.Span = SpanOf(go);
            }
        }

        // changes whenever an item enters or leaves the element (one leaving as another comes in keeps the count)
        private static int ContentKey(Element e) => (int)e.GetStatsInputCount() * 7919 + e.GetQueueLength();

        // a node of the element's model a move may take an item to (not MySlot, Exit or the next element's take point:
        // those are the views' own places)
        private static bool ExclusivePlace(Places p, string place)
            => !string.IsNullOrEmpty(place) && place != "MySlot" && place != "Exit" && place != "Next.Take" && p.Nodes.ContainsKey(place);

        // the latest start of the chain's current group that still ends its item steps (taking `window`) by the end of the
        // item's stay in the element, read now from the element's own work (read only: known once its process runs);
        // +infinity when that end is not known — a setup or resource still to come, or the work done and the item blocked
        // (it leaves when the element after it lets it) — or the chain has no item steps left
        private double LatestStart(Chain c, double now, out double window)
        {
            window = 0;
            if (c.CarryOut || c.Places.Element == null || c.LastItemGroup < c.Group) return double.PositiveInfinity;
            double left = c.Places.Element.KnownStay(c.Item);
            if (double.IsNaN(left) || double.IsInfinity(left) || left <= 0) return double.PositiveInfinity;
            // a Rest the stay knew gives way first (time lost waiting comes out of it); any other group lasts as planned
            for (int g = c.Group; g <= c.LastItemGroup; g++) window += c.GroupRest[g] ? c.GroupBase[g] : c.GroupDur[g];
            double t = clock != null ? clock.GetSimulationTime() : now;   // the stay is the model's, from its own time
            return t + left - window - 1e-9;   // ended by the exit's instant, whatever the rounding
        }

        // the item steps still to draw (the current group on) scaled to last `available` instead of `window` (never longer)
        private static void FitItemSteps(Chain c, double available, double window)
        {
            if (!(window > 0) || !(available < window)) return;
            double f = Math.Max(0, available) / window;
            for (int g = c.Group; g <= c.LastItemGroup; g++)
            {
                c.GroupBase[g] *= f;
                c.GroupDur[g] = c.GroupRest[g] ? c.GroupBase[g] : c.GroupDur[g] * f;
                for (int i = c.GroupFirst[g]; i < c.GroupEnd(g); i++) c.Steps[i].Dur = c.Steps[i].Rest ? c.GroupDur[g] : c.Steps[i].Dur * f;
            }
        }

        // whether group g of the chain moves its item to a place another item has not cleared yet
        private bool PlaceTaken(Chain c, int g)
        {
            for (int i = c.GroupFirst[g]; i < c.GroupEnd(g); i++)
            {
                var r = c.Steps[i];
                if (r.Kind != ReactionActionKind.MoveItem || !c.Places.Occupants.TryGetValue(r.Place ?? "", out var o) || o.Item == null || o.Item == c.Item)
                    continue;
                if (!(o.Item.vItem is GameObject other) || other == null) { o.Item = null; continue; }
                Vector3 d = other.transform.position - c.Places.Nodes[r.Place].position;
                d.y = 0f;
                float span = c.Item.vItem is GameObject mine && mine != null ? SpanOf(mine) : 0f;
                if (d.magnitude < 0.5f * (o.Span + span)) return true;
                o.Item = null;   // cleared
            }
            return false;
        }

        private float SpanOf(GameObject go)
        {
            if (spans.TryGetValue(go, out float v)) return v;
            if (spans.Count > 512) spans.Clear();   // visuals gone downstream
            var size = ItemVisuals.SizeOf(go);
            v = Mathf.Max(size.x, size.z);
            spans[go] = v;
            return v;
        }

        // one chain drawn at now: its parts, the items riding them, its items
        private void Draw(Chain c, double now)
        {
            Evaluate(c, now, partsPass: true);
            UpdateAttachments();
            Evaluate(c, now, partsPass: false);
        }

        private void Evaluate(Chain c, double now, bool partsPass)
        {
            if (!c.Running || c.Finished) return;
            int end = c.GroupEnd(c.Group);
            for (int i = c.GroupFirst[c.Group]; i < end; i++)
            {
                var r = c.Steps[i];
                if (r.Done || !r.Begun) continue;
                bool isPart = r.Kind == ReactionActionKind.AnimatePart || r.Kind == ReactionActionKind.Effect;
                if (isPart != partsPass) continue;
                if (r.OnItem && c.ItemDone) { r.Done = true; continue; }
                double p = Fast || r.Dur <= 0 ? 1 : (now - c.GroupStart) / r.Dur;
                if (p < 0) p = 0;
                // a move following a moving slot stays on it until its group ends (fast detail mode, a step shorter than
                // its group): drawn there once and left, the item stood still while the conveyor carried its slot on, and
                // the lane took it over that far ahead at the hand-back
                if (p >= 1) { Apply(c, r, 1f); if (!r.Follow) r.Done = true; }
                else Apply(c, r, (float)p);
            }
        }

        private void Apply(Chain c, Run r, float p)
        {
            switch (r.Kind)
            {
                case ReactionActionKind.MoveItem:
                {
                    if (c.ItemDone || !(c.Item?.vItem is GameObject go) || go == null) return;
                    // a move to MySlot follows its slot: when the element's content changes (a queue moving up) the slot is
                    // read again and the rest of the move re-aimed from where the item is drawn — never a jump at its end
                    if (r.SlotContent >= 0 && p < 1f && ContentKey(c.Places.Element) != r.SlotContent)
                    {
                        r.SlotContent = ContentKey(c.Places.Element);
                        holds.TryGetValue(c.Item, out var hold);
                        Vector3 to = SlotPose(c, hold, go, out Quaternion toRot, out bool turn);
                        if ((to - r.ToPos).sqrMagnitude > 1e-6f)
                        {
                            go.transform.GetPositionAndRotation(out r.FromPos, out r.FromRot);
                            r.ToPos = to;
                            if (turn) { r.ToRot = toRot; r.TurnToo = true; }
                            r.Path.Clear(); r.Cum.Clear();
                            r.Path.Add(r.FromPos); r.Cum.Add(0f);
                            AddPoint(r, r.ToPos);   // straight on from here (its waypoints, if any, behind it)
                            r.Length = r.Cum[r.Cum.Count - 1];
                            r.ReaimAt = p;
                        }
                    }
                    float q = r.ReaimAt > 0f ? Mathf.Clamp01((p - r.ReaimAt) / (1f - r.ReaimAt)) : p;
                    float e = Ease(q, r.A.Ease);
                    Vector3 at = Sample(r, e * r.Length);
                    // a slot that moves on (a conveyor carrying it): the path planned plus, as the move goes on, how far the slot
                    // has gone since — on it at the end, where the element's view goes on drawing it
                    if (r.Follow && c.Places.View is IStageSlots slots && slots.SlotOf(c.Item, out Vector3 slot, out Quaternion slotRot))
                    {
                        at += (slot - r.ToPos) * e;
                        if (r.TurnToo) r.ToRot = slotRot;
                    }
                    Write(go.transform, at, r.TurnToo ? Quaternion.Slerp(r.FromRot, r.ToRot, e) : go.transform.rotation);
                    return;
                }
                case ReactionActionKind.TurnItem:
                {
                    if (c.ItemDone || !(c.Item?.vItem is GameObject go) || go == null) return;
                    Write(go.transform, go.transform.position, Quaternion.Slerp(r.FromRot, r.ToRot, Ease(p, r.A.Ease)));
                    return;
                }
                case ReactionActionKind.AnimatePart:
                {
                    if (r.Part == null || r.Part.T == null) return;
                    var t = r.Part.T;
                    Vector3 pos;
                    Quaternion rot;
                    if (r.A.ReturnAfter)
                    {
                        // there in the first half, back to its rest pose in the second
                        if (p < 0.5f) { float e = Ease(p * 2f, r.A.Ease); pos = Vector3.Lerp(r.FromPos, r.ToPos, e); rot = Quaternion.Slerp(r.FromRot, r.ToRot, e); }
                        else { float e = Ease((p - 0.5f) * 2f, r.A.Ease); pos = Vector3.Lerp(r.ToPos, r.Part.RestPos, e); rot = Quaternion.Slerp(r.ToRot, r.Part.RestRot, e); }
                    }
                    else
                    {
                        float e = Ease(p, r.A.Ease);
                        pos = Vector3.Lerp(r.FromPos, r.ToPos, e);
                        rot = Quaternion.Slerp(r.FromRot, r.ToRot, e);
                    }
                    if ((t.localPosition - pos).sqrMagnitude > 1e-12f) t.localPosition = pos;
                    if (Quaternion.Angle(t.localRotation, rot) > 1e-4f) t.localRotation = rot;
                    return;
                }
                case ReactionActionKind.Effect:
                    if (p >= 1f && r.Effect != null) SetEffect(r.Effect, false);
                    return;
            }
        }

        private void ItemWindowDone(Chain c, double end)
        {
            c.ItemDone = true;
            if (!holds.TryGetValue(c.Item, out var h)) return;
            h.Queue.Remove(c);
            h.FreedAt = end;
            if (c.CarryOut) { if (!h.Driving) Release(h, h.Receiver, c.Places.Name); return; }
            if (c.HandBack) { if (!h.Driving) Release(h, c.Places.Element, null); return; }
            if (!c.Places.View.HasOutput) { if (!h.Driving) Release(h, c.Places.Element, null); return; }   // it never leaves a sink
            h.Keeper = c.Places.Element;   // held where the chain left it until it leaves (blocked: last pose held)
        }

        private void Finish(Chain c)
        {
            c.Finished = true;
            c.Running = false;
            if (!c.ItemDone && c.LastItemGroup >= 0) ItemWindowDone(c, c.NextStart);
            for (int k = 0; k < c.Parts.Count; k++)
                if (c.Parts[k].Holder == c) { c.Parts[k].Holder = null; c.Parts[k].FreedAt = c.NextStart; }
            // an item still on a part when its chain ends stays there only while that chain lasts
            foreach (var part in c.Parts)
                for (int i = part.Attached.Count - 1; i >= 0; i--)
                    if (part.Attached[i].Chain == c) part.Attached.RemoveAt(i);
        }

        // the item is let go: its chains in the element it left stop drawing it (part steps go on, on schedule)
        private void CutItem(Chain c)
        {
            c.Cut = true;
            c.ItemDone = true;
            Detach(c.Item, null);
            if (!c.Running && c.Group == 0) c.Finished = true;   // it never started: nothing of it is drawn
        }

        private void Release(Hold h, Element receiver, string from, bool check = true)
        {
            if (h.Driving || !holds.TryGetValue(h.Item, out var current) || current != h) return;   // held, or let go already
            holds.Remove(h.Item);
            Detach(h.Item, null);
            var go = h.Item.vItem as GameObject;
            bool visual = go != null && check;
            pending.Add(new Pending { Item = h.Item, Receiver = receiver, From = from, Drawn = visual ? go.transform.position : default, HasVisual = visual });
        }

        private void Detach(Item item, Part only)
        {
            if (only != null) { RemoveAttachment(only, item); return; }
            for (int i = 0; i < parts.Count; i++) RemoveAttachment(parts[i], item);
        }

        private static void RemoveAttachment(Part part, Item item)
        {
            for (int i = part.Attached.Count - 1; i >= 0; i--)
                if (part.Attached[i].Item == item) part.Attached.RemoveAt(i);
        }

        private void UpdateAttachments()
        {
            for (int k = 0; k < parts.Count; k++)
            {
                var part = parts[k];
                if (part.Attached.Count == 0 || part.T == null) continue;
                for (int i = 0; i < part.Attached.Count; i++)
                {
                    var a = part.Attached[i];
                    if (!(a.Item.vItem is GameObject go) || go == null) continue;
                    Write(go.transform, part.T.TransformPoint(a.LocalPos), part.T.rotation * a.LocalRot);
                }
            }
        }

        // ── places and poses ────────────────────────────────────────────────

        // a named place as a world point (an item's bottom goes there: the point plus its pivot height)
        private bool PlacePoint(Chain c, string place, GameObject item, out Vector3 at, out Quaternion heading)
        {
            var p = c.Places;
            Transform t = null;
            Vector3 local = Vector3.zero;
            switch (place)
            {
                case null:
                case "":
                    at = default; heading = default;
                    return false;
                case "Exit": t = p.ExitT; local = p.ExitLocal; break;
                case "Next.Take":
                    // the next element's take point while it has room; full, the item waits on its own place (a body stays
                    // on its turntable: at the exit or the take point it would be drawn on the item at the next one's entry)
                    if (p.HasNext && p.NextT != null && !NextFull(p, p.NextT.TransformPoint(p.NextLocal), c.Item, item)) { t = p.NextT; local = p.NextLocal; }
                    else if (p.HasNext && p.BaseT != null) { t = p.BaseT; local = p.BaseLocal; }
                    else { t = p.ExitT; local = p.ExitLocal; }
                    break;
                case "MySlot": t = p.BaseT; local = p.BaseLocal; break;
                default:
                    if (!p.Nodes.TryGetValue(place, out t)) { WarnOnce(p, "place", place); at = default; heading = default; return false; }
                    break;
            }
            if (t == null) { at = default; heading = default; return false; }
            at = t.TransformPoint(local);
            heading = t.rotation;
            if (item != null) at += Vector3.up * PivotOf(item);
            return true;
        }

        // the element it hands on to cannot take the item now (read only): no free place (its free capacity, negative =
        // unlimited), or one of its items still drawn on the take point (a conveyor's entry not cleared yet)
        private static bool NextFull(Places p, Vector3 take, Item moving, GameObject item)
        {
            var next = p.NextView != null ? p.NextView.GetElement() : null;
            if (next == null) return false;
            // handed on already (a move on the exit): the next element holds it, it is not in its way
            if (moving != null && ((ICollection<Item>)next.StatsCollector.ItemsInside).Contains(moving)) return false;
            if (next.GetFreeCapacity() == 0) return true;
            if (item == null) return false;
            float reach = HalfLength(item);
            foreach (var other in next.StatsCollector.ItemsInside)
                if (other?.vItem is GameObject og && og != null && og != item
                    && Vector3.Distance(Flat(og.transform.position), Flat(take)) < reach + HalfLength(og))
                    return true;
            return false;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        // half the largest horizontal size of an item's drawn body (its renderers), 0 without any
        private static float HalfLength(GameObject go)
        {
            Bounds? b = null;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
                if (r.enabled) { if (b == null) b = r.bounds; else { var x = b.Value; x.Encapsulate(r.bounds); b = x; } }
            return b == null ? 0f : Mathf.Max(b.Value.extents.x, b.Value.extents.z) * 0.9f;
        }

        private const string RestPlace = VisualAction.RestPlace;

        // where a part brings its carry point (a place where an item's bottom goes): MySlot is the slot of the chain's item —
        // where the element's own view draws it, its bottom — else a named place
        private bool PartTarget(Chain c, Hold h, string place, out Vector3 at)
        {
            if (place == "MySlot" && !c.ItemDone && c.Item?.vItem is GameObject go && go != null)
            {
                at = SlotPose(c, h, go, out _, out _) - Vector3.up * PivotOf(go);
                return true;
            }
            return PlacePoint(c, place, null, out at, out _);
        }

        // Translate to a place (no amount): along the part's own axis only, by the distance that brings its carry point level
        // with the place on that axis — the bottom of the chain's item when it rides the part (attached to it or to a part
        // under it), else the part's origin. A crane reaches an item's slot one axis per part: travel, lift, forks.
        private Vector3 AlongAxisTo(Chain c, Hold h, Run r, Transform t)
        {
            if (!PartTarget(c, h, r.Place, out Vector3 target)) return r.FromPos;
            Vector3 carry = t.position;
            if (!c.ItemDone && c.Item?.vItem is GameObject go && go != null && Rides(c.Item, t))
                carry = go.transform.position - Vector3.up * PivotOf(go);
            var parent = t.parent;
            Vector3 d = parent != null ? parent.InverseTransformPoint(target) - parent.InverseTransformPoint(carry) : target - carry;
            Vector3 axis = r.FromRot * Axis(r.A.Axis);
            return r.FromPos + axis * Vector3.Dot(d, axis);
        }

        // the item is attached to this part or to a part under it
        private bool Rides(Item item, Transform part)
        {
            for (int k = 0; k < parts.Count; k++)
            {
                var p = parts[k];
                if (p.T == null || (p.T != part && !p.T.IsChildOf(part))) continue;
                for (int i = 0; i < p.Attached.Count; i++) if (p.Attached[i].Item == item) return true;
            }
            return false;
        }

        // a move's target as the cue plans it: an item's slot on a view that says where it draws it (a conveyor), else the place
        private Vector3 EstimateTarget(Chain c, Run r, Vector3 from, GameObject go)
        {
            if (r.Place == "MySlot" && c.Item != null && c.Places.View is IStageSlots slots && slots.SlotOf(c.Item, out Vector3 slot, out _))
                return slot;
            return PlacePoint(c, r.Place, go, out Vector3 at, out _) ? at : from;
        }

        // MySlot: where the element's own view draws the item now (asked with the stage's hold suspended), else its base point
        private Vector3 SlotPose(Chain c, Hold h, GameObject go, out Quaternion rot, out bool turn)
        {
            var view = c.Places.View;
            var t = go.transform;
            Vector3 p0 = t.position;
            Quaternion r0 = t.rotation;
            if (view is UnityMultiServer server && server.SlotOf(c.Item, out Vector3 slot))
            {
                rot = r0;
                turn = false;
                return slot;
            }
            if (view is UnityPacedLine line && line.SlotOf(c.Item, out Vector3 pitch, out rot))
            {
                turn = true;
                return pitch;
            }
            if (view is IStageSlots slots && slots.SlotOf(c.Item, out Vector3 at0, out rot))
            {
                turn = true;
                return at0;
            }
            if (h != null && PlacesOnDemand(view) && !(view is UnityMultiServer))
            {
                h.Suspended = true;
                try { PlaceByBaseView(view, c.Item); }
                finally { h.Suspended = false; }
                Vector3 p1 = t.position;
                rot = t.rotation;
                t.SetPositionAndRotation(p0, r0);
                turn = true;
                return p1;
            }
            rot = r0;
            turn = false;
            return PlacePoint(c, "MySlot", go, out Vector3 at, out _) ? at : p0;
        }

        /// <summary>The element views that place their items when asked (their layout on a state report, a server's slots).</summary>
        private static bool PlacesOnDemand(SElement view)
            => view is IStagePlaces || view is UnityQueue || view is UnityDelay || view is UnityAgenda
               || view is UnityResequencingBuffer || view is UnityLengthLimitedQueue;

        /// <summary>Asks an element's own view to place its items now (a server's slots, a layout's places): the items the
        /// stage drives are skipped by the view (<see cref="Drives"/>).</summary>
        private static void PlaceByBaseView(SElement view, Item item)
        {
            if (view is IStagePlaces places) places.PlaceItems(item);
            else if (view is IVElement v) v.ReportState("");   // a layout on a state report (Queue, Delay, Agenda, bank, lane)
        }

        /// <summary>The model takes the item over (a station fits it to another item, a picking station packs it): the
        /// stage stops drawing it at once — its unfinished chains noted <see cref="StageCheck.Late"/>, their part steps kept —
        /// and the caller's view places it. No effect when the stage does not hold it.</summary>
        public static void TakeOver(Item item)
        {
            var stage = Current;
            if (stage == null || item == null || !stage.holds.TryGetValue(item, out var h)) return;
            double now = stage.clock != null ? stage.clock.GetSimulationTime() : 0;
            for (int i = h.Queue.Count - 1; i >= 0; i--)
            {
                var c = h.Queue[i];
                if (c.ItemDone) continue;
                double left = stage.PlannedItemEnd(c) - now;
                if (left > 1e-9 && !stage.Fast)
                    stage.Note(StageCheck.Late, now, c.Places.Name, item, c.ReactionName, (float)left,
                               $"{ItemName(item)} was taken over at {c.Places.Name} {Num(left)} before the chain of reaction " +
                               $"'{c.ReactionName}' ended (on {c.Signal} at {Num(c.Time)}): the element's own view draws it from there.");
                stage.CutItem(c);
            }
            h.Queue.Clear();
            stage.holds.Remove(item);
            stage.Detach(item, null);
        }

        private Quaternion TurnTarget(Chain c, Run r, Quaternion from)
        {
            var a = r.A;
            switch (a.Motion)
            {
                case VisualMotion.ToPlace:
                    return PlacePoint(c, r.Place, null, out _, out Quaternion heading) ? heading * ItemVisuals.AlongFlow : from;
                case VisualMotion.Flow:
                    return c.Places.View.transform.rotation * ItemVisuals.AlongFlow;
                default:
                    return from * Quaternion.AngleAxis((float)(double.IsNaN(a.Amount) ? 0 : a.Amount), Axis(a.Axis));
            }
        }

        private float PathLength(Places p, string via, Vector3 from, Vector3 to, GameObject go)
        {
            float lift = go != null ? PivotOf(go) : 0f;
            float length = 0;
            Vector3 last = from;
            if (!string.IsNullOrWhiteSpace(via) && p.Paths.TryGetValue(via, out var list))
                foreach (var w in list)
                {
                    if (w == null) continue;
                    Vector3 at = w.position + Vector3.up * lift;
                    length += Vector3.Distance(last, at);
                    last = at;
                }
            return length + Vector3.Distance(last, to);
        }

        // a Square move: across the element's flow (its local Z) onto the place's line, then along it (local X)
        private static Vector3 SquareCorner(Places p, Vector3 from, Vector3 to)
        {
            Transform t = p.Root;
            if (t == null) return from;
            Quaternion yaw = Quaternion.Euler(0f, t.eulerAngles.y, 0f);
            Vector3 flow = yaw * Vector3.right;
            // the corner: as far along the flow as where it comes from, on the place's line (at the place's height)
            Vector3 d = from - to;
            d.y = 0f;
            return to + flow * Vector3.Dot(d, flow);
        }

        private static float SquareLength(Places p, Vector3 from, Vector3 to)
        {
            Vector3 corner = SquareCorner(p, from, to);
            return Vector3.Distance(from, corner) + Vector3.Distance(corner, to);
        }

        private void BuildPath(Places p, Run r, GameObject go)
        {
            r.Path.Clear();
            r.Cum.Clear();
            r.Path.Add(r.FromPos);
            r.Cum.Add(0f);
            if (r.A.Motion == VisualMotion.Square)
            {
                AddPoint(r, SquareCorner(p, r.FromPos, r.ToPos));
                AddPoint(r, r.ToPos);
                r.Length = r.Cum[r.Cum.Count - 1];
                return;
            }
            float lift = PivotOf(go);
            if (!string.IsNullOrWhiteSpace(r.A.Via))
            {
                var list = PathOf(p, r.A.Via);
                foreach (var w in list) if (w != null) AddPoint(r, w.position + Vector3.up * lift);
            }
            AddPoint(r, r.ToPos);
            r.Length = r.Cum[r.Cum.Count - 1];
        }

        private static void AddPoint(Run r, Vector3 v)
        {
            Vector3 last = r.Path[r.Path.Count - 1];
            r.Path.Add(v);
            r.Cum.Add(r.Cum[r.Cum.Count - 1] + Vector3.Distance(last, v));
        }

        private static Vector3 Sample(Run r, float s)
        {
            int n = r.Path.Count;
            if (n == 1 || r.Length <= 0f) return r.Path[n - 1];
            if (s <= 0f) return r.Path[0];
            if (s >= r.Length) return r.Path[n - 1];
            for (int i = 1; i < n; i++)
                if (r.Cum[i] >= s)
                {
                    float seg = r.Cum[i] - r.Cum[i - 1];
                    float u = seg > 1e-6f ? (s - r.Cum[i - 1]) / seg : 1f;
                    return Vector3.Lerp(r.Path[i - 1], r.Path[i], u);
                }
            return r.Path[n - 1];
        }

        private float PivotOf(GameObject go)
        {
            if (pivots.TryGetValue(go, out float v)) return v;
            if (pivots.Count > 512) pivots.Clear();   // visuals gone downstream
            v = ItemVisuals.PivotHeight(go);
            pivots[go] = v;
            return v;
        }

        // the carry-out h.Queue[index] cannot draw the item as planned (the chain that was to leave it in place was cut):
        // a chain of one move from where the item is drawn to the element's Exit, over the carry-out's own item time
        // (capped as a carry-out), takes its place for the item; the carry-out's part steps run on without the item
        private void Direct(Hold h, int index, double now)
        {
            var k = h.Queue[index];
            double window = PlannedItemEnd(k) - (k.Running ? k.GroupStart : k.NextStart);
            var d = new Chain
            {
                Seq = seq++, ReactionName = k.ReactionName, Signal = k.Signal, Places = k.Places, Item = k.Item,
                Time = now, Stay = k.Stay, NextStart = now, CarryOut = true, Direct = true,
                FirstReceiver = k.FirstReceiver ?? (h.Receiver != k.Places.Element ? h.Receiver : null),
            };
            // where the carry-out was to leave it: its last move's place, else the place its last part step carried it to
            string place = null;
            int end = k.GroupEnd(k.LastItemGroup);
            for (int i = 0; i < end && i < k.Steps.Count; i++)
            {
                var r = k.Steps[i];
                if (r.Kind == ReactionActionKind.MoveItem && !string.IsNullOrEmpty(r.Place)) place = r.Place;
                else if (r.Kind == ReactionActionKind.AnimatePart && !string.IsNullOrEmpty(r.Place) && r.Place != VisualAction.RestPlace
                         && r.Place != "MySlot") place = r.Place;
            }
            if (place == null) place = "Exit";
            var move = new VisualAction { Place = place, DurationMode = VisualDuration.Seconds, Duration = window > 0 ? window : 0 };
            d.GroupFirst.Add(0);
            d.Steps.Add(new Run { Kind = ReactionActionKind.MoveItem, A = move, Place = place, Group = 0 });
            d.LastItemGroup = 0;
            Plan(d);
            k.ItemDone = true;
            k.Direct = true;
            if (!k.Running && k.Group == 0) k.Finished = true;   // never started: its part steps would retrieve nothing
            Detach(k.Item, null);
            h.Queue[index] = d;
            active.Add(d);
        }

        // the carry-out h.Queue[index] goes on drawing its item after it left the element it was carried to: a chain of one
        // move from where it is drawn to its place in the element it entered now (MySlot there), over what was left of the
        // carry-out (at least a screen floor) — handed to that element's view at its end; the carry-out's part steps run on
        private void Retarget(Hold h, int index, Element to, double now)
        {
            var k = h.Queue[index];
            var view = PlacesOf(to);
            if (view.View == null) return;
            double left = Math.Max(PlannedItemEnd(k) - now, ScreenFloorSeconds * Math.Max(0, TimeScale));
            var d = new Chain
            {
                Seq = seq++, ReactionName = k.ReactionName, Signal = k.Signal, Places = view, Item = k.Item,
                Time = now, Stay = k.Stay, NextStart = now, CarryOut = true, Direct = true, FirstReceiver = to,
            };
            var move = new VisualAction { Place = "MySlot", DurationMode = VisualDuration.Seconds, Duration = left };
            d.GroupFirst.Add(0);
            d.Steps.Add(new Run { Kind = ReactionActionKind.MoveItem, A = move, Place = "MySlot", Group = 0 });
            d.LastItemGroup = 0;
            Plan(d);
            k.ItemDone = true;
            k.Direct = true;
            if (!k.Running && k.Group == 0) k.Finished = true;
            Detach(k.Item, null);
            h.Queue[index] = d;
            active.Add(d);
        }

        // a carry-out not started yet whose receiver became known: timed again, its item steps fitted into that stay
        private void Replan(Chain c, double stay)
        {
            if (c.Running || c.Group != 0 || c.Finished || !(stay > 0)) return;
            c.ReceiverStay = stay;
            c.GroupBase.Clear();
            c.GroupDur.Clear();
            c.GroupRest.Clear();
            foreach (var r in c.Steps) { r.Rest = false; r.FractionClass = false; }
            Plan(c);
        }

        private double PlannedItemEnd(Chain c)
        {
            if (c.LastItemGroup < 0) return c.NextStart;
            double t = c.Running ? c.GroupStart + c.GroupDur[c.Group] : c.NextStart;
            for (int g = c.Running ? c.Group + 1 : c.Group; g <= c.LastItemGroup; g++) t += c.GroupDur[g];
            return t;
        }

        // ── helpers ─────────────────────────────────────────────────────────

        private static void Write(Transform t, Vector3 pos, Quaternion rot)
        {
            bool move = (t.position - pos).sqrMagnitude > 1e-12f, turn = Quaternion.Angle(t.rotation, rot) > 1e-4f;
            if (move && turn) t.SetPositionAndRotation(pos, rot);
            else if (move) t.position = pos;
            else if (turn) t.rotation = rot;
        }

        private static Vector3 Axis(VisualAxis axis) => axis == VisualAxis.X ? Vector3.right : axis == VisualAxis.Z ? Vector3.forward : Vector3.up;

        private static float Ease(float p, VisualEase ease)
        {
            p = Mathf.Clamp01(p);
            switch (ease)
            {
                case VisualEase.Linear: return p;
                case VisualEase.In: return p * p;
                case VisualEase.Out: return 1f - (1f - p) * (1f - p);
                default: return p * p * (3f - 2f * p);
            }
        }

        private static void SetEffect(Component c, bool on)
        {
            if (c is ParticleSystem ps) { if (on) ps.Play(true); else ps.Stop(true); }
            else if (c is Light l) l.enabled = on;
        }

        private void WarnOnce(Places p, string what, string name)
        {
            string key = p.Name + "|" + what + "|" + name;
            if (!warned.Add(key)) return;
            Debug.LogWarning($"[SimuLean] Visual stage: {what} '{name}' is not a node of '{p.Name}''s model: the step is skipped.", p.Root);
        }

        private void Note(StageCheck kind, double time, string element, Item item, string reaction, float amount, string text)
        {
            counts[(int)kind]++;
            if (log.Count >= LogCapacity) log.RemoveAt(0);
            log.Add(new Entry(kind, time, element, item != null ? ItemName(item) : null, reaction, amount, text));
        }

        private static string ItemName(Item item) => item == null ? "(none)" : item.Name + " #" + item.GetId();
        private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        // ── for the tests and the inspector ─────────────────────────────────

        /// <summary>How many items ride the part <paramref name="part"/> of <paramref name="element"/> now.</summary>
        public int ItemsOn(Element element, string part)
            => element != null && places.TryGetValue(element, out var p) && p.Parts.TryGetValue(part, out var x) && x != null ? x.Attached.Count : 0;

        /// <summary>Chains still drawing (or waiting to).</summary>
        public int ChainCount => active.Count;

        /// <summary>True while this stage draws <paramref name="item"/> (see <see cref="Drives"/>).</summary>
        public bool IsDriving(Item item) => item != null && holds.TryGetValue(item, out var h) && h.Driving;
    }

    /// <summary>
    /// Ready-made visual reactions (data: the reaction's fields, no code of their own). Opt-in: a core view never does
    /// them by itself.
    /// </summary>
    public static class VisualRecipes
    {
        /// <summary>The ride-in: when an item enters <paramref name="element"/>, it rides from where it is drawn to its own
        /// place there (Move Item to <c>MySlot</c>, at <paramref name="speed"/> m/s) and is handed back to the element's view.
        /// Sets up <paramref name="reaction"/> (its signal, source and one action) and returns it.</summary>
        public static UnityReaction RideIn(UnityReaction reaction, SElement element, float speed = 1.5f)
        {
            if (reaction == null) throw new ArgumentNullException(nameof(reaction));
            reaction.signal = SignalKind.ItemEntered;
            reaction.timing = SignalDelivery.NextEvent;
            reaction.sources.Clear();
            if (element != null) reaction.sources.Add(element);
            reaction.actions.Clear();
            reaction.actions.Add(new UnityReaction.ActionSpec
            {
                kind = ReactionActionKind.MoveItem, place = "MySlot", durationMode = VisualDuration.Speed, duration = speed,
            });
            return reaction;
        }
    }
}
