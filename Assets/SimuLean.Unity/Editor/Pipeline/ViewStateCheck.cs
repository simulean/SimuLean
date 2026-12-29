using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Resources;
using UnityEngine;
using Footprint = SimuLean.Unity.Editor.ModelLayout.Footprint;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What the views of a scene run show now, read as data — for <c>simulean_model section=view</c> and the checks of
    /// <c>simulean_capture at=</c> — so an agent needs neither a picture nor a view's private fields: per element the items
    /// it holds (the link layer's <see cref="Statistics.ElementStatsCollector.ItemsInside"/>) against their visuals, where
    /// each stands, and per team its members (where each stands, its way, its load), with each view's own state
    /// (<see cref="IViewState"/>). The anomalies are <see cref="Problem"/>s: an item not drawn or not shown, standing
    /// outside its element, floating, two items inside each other, a pile far above its station, a member off its way or
    /// inside an element, a load drawn away from who carries it (a train's trailers coupled one behind the other are
    /// carried), two vehicles inside each other, a part fitted to an item poking out of it; over a span (<see cref="Motion"/>) also items leaving out of the
    /// order they came in. Boxes only (renderers' bounds).
    /// Read-only: it reads the views and the engine and moves nothing.
    /// </summary>
    internal static class ViewStateCheck
    {
        /// <summary>An item's centre more than this (m) outside its element's footprint (and off every place its view
        /// draws items at) stands outside it.</summary>
        public const float OutsideMargin = 0.25f;

        /// <summary>An item whose bottom is more than this (m) above the floor with nothing under it floats (as the layout's).</summary>
        public const float FloatHeight = LayoutCheck.FloatHeight;

        /// <summary>Two items whose boxes enter each other by more than this (m) along every axis, over at least
        /// <see cref="IntersectShare"/> of the smaller one, intersect (touching neighbours and a load on a pallet do not).</summary>
        public const float IntersectDepth = 0.05f;
        public const float IntersectShare = 0.2f;

        /// <summary>Items piled more than this (m) above their element's own top make a stack taller than the station.</summary>
        public const float TallStack = 2f;

        /// <summary>A member more than this (m) from its way (a travel) or from its place (a node, a station's front) is
        /// off it — a person works up to a metre or two in front of a station's node.</summary>
        public const float OffPath = 2f;

        /// <summary>A member stands inside an element when it is this far (m) inside its footprint's edges.</summary>
        public const float InsideInset = 0.3f;

        /// <summary>A carried load whose box is more than this (m) from its carrier's box is drawn away from it.</summary>
        public const float LoadGap = 0.5f;

        /// <summary>A load that reaches more than this (m) past a side of the cart it rides on sticks out of it.</summary>
        public const float CartOverhang = 0.1f;

        /// <summary>Two vehicles whose footprints enter each other by more than this (m) are drawn one through the other.</summary>
        public const float VehicleOverlap = 0.1f;

        /// <summary>Two vehicles under way whose headings differ by more than this (degrees) go in opposite directions.</summary>
        public const float Opposite = 150f;

        /// <summary>The problems a compact answer lists (the rest are counted).</summary>
        public const int ProblemsShown = 30;

        /// <summary>The items a row lists (detail=full).</summary>
        public const int ItemsShown = 40;

        /// <summary>A container's heading more than this (degrees) off the nearest square heading stands askew.</summary>
        public const float AskewTolerance = 1f;

        /// <summary>A part fitted to an item pokes out of it when its box reaches more than this (m) past a side of the
        /// item's own body, and more than <see cref="PokeShare"/> of its own size along that axis (wheels below a body's
        /// sills, a mirror past its doors do not).</summary>
        public const float PokeOut = 0.3f;
        public const float PokeShare = 0.25f;

        public enum ProblemKind
        {
            NotDrawn, Hidden, Outside, Floating, Intersecting, TallStack, OffPath, InsideElement, LoadDetached, LoadHidden, Askew,
            WrongFace, PartPokesOut, OutOfOrder, VehiclesOverlap, LoadSticksOut,
            // what the visual stage noticed while it drew the visual reactions (VisualStage.Log)
            PoseJump, Late, PartShared, Compressed,
        }

        /// <summary>One anomaly: its kind, severity, sentence, the objects it is about (elements, teams; by name) and its
        /// size (m; 0 when none).</summary>
        public readonly struct Problem
        {
            public readonly ProblemKind Kind;
            public readonly LayoutCheck.Severity Severity;
            public readonly string Text;
            public readonly IReadOnlyList<string> Objects;
            public readonly float Amount;

            public Problem(ProblemKind kind, LayoutCheck.Severity severity, string text, float amount, params string[] objects)
            {
                Kind = kind; Severity = severity; Text = text; Amount = amount; Objects = objects;
            }

            /// <summary>The object it is about first: the key of a problem over a run (one per kind and object).</summary>
            public string Key => Kind + ":" + string.Join("+", Objects);

            public bool Names(ICollection<string> names) => names == null || Objects.Any(names.Contains);

            public override string ToString() => Text;
        }

        /// <summary>An item and its visual.</summary>
        public sealed class ItemView
        {
            public Item Item;
            public string Name;
            public GameObject Visual;
            /// <summary>Its visual is active with a renderer on.</summary>
            public bool Shown;
            /// <summary>Its enabled renderers' world box (null: none).</summary>
            public Bounds? Box;
            /// <summary>Who holds it: an element's or a member's name.</summary>
            public string Holder;
            /// <summary>The item it is a part of (its <see cref="Item.subItems"/> hold it: a piece in its carrier, a case on
            /// its pallet), or null.</summary>
            public ItemView Container;
            /// <summary>Its own body's box: its visual's renderers without its carrier, the parts fitted to it and the items
            /// it holds (null: none).</summary>
            public Bounds? Body;
            /// <summary>The views fitted to it (<see cref="ItemVisuals.FittedPart"/>) with their boxes.</summary>
            public readonly List<(string name, Bounds box)> Fitted = new List<(string, Bounds)>();
            /// <summary>Its look as drawn (the reaction's model, its body's material, a tint, the look variant asked) and
            /// what it rides on (its <see cref="ItemCarrier"/>); null when not drawn / none.</summary>
            public string Look, Carrier;
            /// <summary>On a train that is one model (a tractor and its carts): how far (m) the part of it that reaches out most
            /// goes past a side of the cart that part rides on, and that cart's name; 0 on any other carrier.</summary>
            public float PastCart;
            public string Cart;
            /// <summary>Its drawn heading (degrees), null when not drawn.</summary>
            public float? Heading;

            /// <summary>No visual of its own, but its container is shown: the container's view draws it (a load's pieces).</summary>
            public bool DrawnByContainer
            {
                get
                {
                    if (Visual != null) return false;
                    int depth = 0;
                    for (var c = Container; c != null && depth < MaxDepth; c = c.Container, depth++)
                        if (c.Shown) return true;
                    return false;
                }
            }

            // containers within containers, at most this deep (a loop of parts would never end)
            private const int MaxDepth = 16;

            /// <summary>It is a part of <paramref name="other"/>, at any depth.</summary>
            public bool PartOf(ItemView other)
            {
                int depth = 0;
                for (var c = Container; c != null && depth < MaxDepth; c = c.Container, depth++) if (c == other) return true;
                return false;
            }
        }

        /// <summary>An element of the run and what its view shows.</summary>
        public sealed class ElementView
        {
            public GameObject Object;
            public string Name, Type;
            /// <summary>The link layer's content now.</summary>
            public int Content;
            /// <summary>The items inside it (not those a member carries).</summary>
            public readonly List<ItemView> Items = new List<ItemView>();
            /// <summary>A label hides its items on purpose (<see cref="UnityElementLabel.hideItems"/>).</summary>
            public bool LabelHides;
            /// <summary>Its own renderers' footprint and box, without the items in it.</summary>
            public Footprint? Plan;
            /// <summary>A loop of carriers (a sorter): people stand in its middle, and its items turn as they round its ends.</summary>
            public bool IsLoop;
            public Bounds? Box;
            /// <summary>Where its view draws items besides its footprint, and its own state (<see cref="IViewState"/>).</summary>
            public ViewState State = new ViewState();
        }

        /// <summary>A team member and what its view shows.</summary>
        public sealed class MemberView
        {
            public string Name, State, Node, Task, Way;
            public GameObject View;
            public Vector3 At;
            public Bounds? Box;
            /// <summary>Its way while it travels (world points), else null.</summary>
            public List<Vector3> Route;
            /// <summary>Its place while it stands (its location node), else null.</summary>
            public Vector3? Place;
            /// <summary>The elements it may stand in or beside now (where it is, where it goes, whom it works for).</summary>
            public readonly HashSet<string> AtElements = new HashSet<string>();
            /// <summary>The element whose work it does now, standing (PROCESSING), else null.</summary>
            public string WorksAt;
            public readonly List<ItemView> Carried = new List<ItemView>();
            /// <summary>The carried load it is setting down now and where that place will hold it (<see cref="ItemRestPlaces"/>):
            /// a lift slides it across onto a shelf before it hands it over. Null when it sets none down or no place says.</summary>
            public ItemView SetDown;
            public Vector3 SetDownAt;
            /// <summary>The carried load it is taking or setting down now (null: none).</summary>
            public ItemView Handling;
            /// <summary>The loads its view couples behind it (a tugger train's trailers, <see cref="ViewState.Coupled"/>), in
            /// train order, and the gap (m) the view leaves between two coupled units; null when none.</summary>
            public List<GameObject> Trailers;
            public float TrailerGap;
            public bool CheckWay, CheckInside;
            /// <summary>A vehicle's own footprint, without what it carries; null for a person, an arm, a crane or a member without a view.</summary>
            public Footprint? Body;
            public readonly List<KeyValuePair<string, object>> Values = new List<KeyValuePair<string, object>>();
        }

        public sealed class TeamView
        {
            public GameObject Object;
            public string Name, Travel;
            /// <summary>It moves under traffic control on a network that reserves its nodes: its vehicles keep off each other.</summary>
            public bool Traffic;
            public readonly List<MemberView> Members = new List<MemberView>();
        }

        /// <summary>The run's views at one moment.</summary>
        public sealed class Snapshot
        {
            public double Time;
            /// <summary>The calendar date (empty without a start date).</summary>
            public string Date = "";
            public readonly List<ElementView> Elements = new List<ElementView>();
            public readonly List<TeamView> Teams = new List<TeamView>();
            /// <summary>The floors and what may hold an item up (every other renderer's box with its object).</summary>
            public readonly List<Bounds> Floors = new List<Bounds>();
            public readonly List<(Bounds box, Transform owner)> Solids = new List<(Bounds, Transform)>();
            public float DefaultGround;
            /// <summary>Some item of the model has a visual (a model without item prefabs draws none).</summary>
            public bool AnyVisual;
            /// <summary>What the visual stage noticed so far in the run (<see cref="VisualStage.Log"/>; empty without visual reactions).</summary>
            public readonly List<VisualStage.Entry> Stage = new List<VisualStage.Entry>();

            public IEnumerable<ItemView> AllItems => Elements.SelectMany(e => e.Items).Concat(Teams.SelectMany(t => t.Members).SelectMany(m => m.Carried));
        }

        // ── reading the run ──────────────────────────────────────────────────

        /// <summary>The scene run's views now (in Play, also paused). Throws when no run is going on.</summary>
        public static Snapshot Of()
        {
            if (!Application.isPlaying)
                throw new InvalidOperationException("section=view reads what the run's views show, in Play: simulean_capture at=<time> check=true " +
                                                    "enters Play, drives the run to that time and answers the same check.");
            var sim = UnitySimClock.Instance;
            if (sim == null || sim.Model == null || !sim.SimStarted)
                throw new InvalidOperationException("No run in the scene yet (the clock has not built its model): wait for the run to start.");
            var model = sim.Model;
            var snap = new Snapshot { Time = sim.clock.GetSimulationTime() };
            if (sim.Stage != null) snap.Stage.AddRange(sim.Stage.Log);
            if (!string.IsNullOrWhiteSpace(sim.StartDateTime)) snap.Date = sim.clock.GetDateTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            var controller = UnityCompat.FindAny<SimCameraController>();
            snap.DefaultGround = controller != null ? controller.groundHeight : 0f;

            // the elements by their location node (a member standing there works at them)
            var elements = UnityCompat.FindAllInHierarchyOrder<SElement>()
                .Where(e => e != null && e.gameObject.activeInHierarchy && EngineElementsOf(e).Any()).ToList();
            var atNode = new Dictionary<string, List<string>>();
            // the scene's automatic points by what they are (an element's point, a team's home, a robot's work point)
            var pointNames = new Dictionary<string, string>();
            foreach (var e in elements)
            {
                string id = e.location != null ? e.location.NodeId : SceneExtractor.AutoPointPrefix + SceneExtractor.ElementId(e);
                if (!atNode.TryGetValue(id, out var list)) atNode[id] = list = new List<string>();
                list.Add(e.name);
                if (e.pickupLocation != null)
                {
                    if (!atNode.TryGetValue(e.pickupLocation.NodeId, out var from)) atNode[e.pickupLocation.NodeId] = from = new List<string>();
                    if (!from.Contains(e.name)) from.Add(e.name);
                }
                pointNames[SceneExtractor.AutoPointPrefix + SceneExtractor.ElementId(e)] = e.name;
                pointNames[SceneExtractor.AutoWorkPrefix + SceneExtractor.ElementId(e)] = e.name + " (work point)";
            }
            foreach (var team in UnityCompat.FindAllInHierarchyOrder<UnityResourceTeam>())
                if (team != null) pointNames[ExtractionRules.AutoHomeId(SceneExtractor.TeamId(team))] = team.name + " (home)";
            string NodeName(string id) => id == null ? null : pointNames.TryGetValue(id, out var n) ? n : id;
            var servedBy = ServedBy(elements);

            // the members first: what they carry is theirs, not the element's it still counts in
            var carried = new HashSet<Item>();
            var network = model.Network;
            foreach (var team in UnityCompat.FindAllInHierarchyOrder<UnityResourceTeam>())
            {
                if (team == null || team.Dispatcher == null || !team.gameObject.activeInHierarchy) continue;
                var state = new ViewState();
                team.DescribeView(state);
                var tv = new TeamView { Object = team.gameObject, Name = team.name, Travel = team.travel.ToString(), Traffic = team.traffic && team.travel == TeamTravel.Network && model.Space?.Traffic?.ReservesNodes == true };
                bool spatial = team.travel != TeamTravel.Abstract && team.travel != TeamTravel.UnityPhysics && network != null;
                bool fixedPlace = team.MembersAreArms || UnityResourceTeam.IsCraneMember(team.memberPrefab)
                                  || (team.craneRigs != null && team.craneRigs.Any(r => r != null));
                foreach (var part in state.Parts)
                {
                    var ex = part.Executor;
                    if (ex == null) continue;
                    var mv = new MemberView
                    {
                        Name = ex.Name, State = ex.CurrentState.Name, Node = NodeName(ex.Location), View = part.View, At = part.At,
                        Box = BoxOf(part.View), Task = ex.CurrentTask?.Name,
                    };
                    mv.Values.AddRange(part.Values);
                    bool stacker = part.View != null && part.View.GetComponent<StackerCraneView>() != null;
                    mv.CheckWay = spatial && part.View != null && !fixedPlace && !stacker;
                    mv.CheckInside = part.View != null && !fixedPlace && !stacker;
                    var leg = ex.CurrentLeg;
                    void Works(string node) { if (node != null && atNode.TryGetValue(node, out var names)) mv.AtElements.UnionWith(names); }
                    Works(ex.Location);
                    if (ex.CurrentTask?.Requester?.vElement is SElement requester)
                    {
                        mv.AtElements.Add(requester.name);
                        if (leg == null && ex.CurrentState == ElementState.PROCESSING) mv.WorksAt = requester.name;
                    }
                    if (servedBy.TryGetValue(team, out var serves)) mv.AtElements.UnionWith(serves);
                    if (leg != null)
                    {
                        Works(leg.From);
                        Works(leg.To);
                        mv.Way = $"{NodeName(leg.From)} → {NodeName(leg.To)}";
                        mv.Route = RouteOf(leg, network);
                    }
                    else if (ex.Location != null && network?.GetNode(ex.Location) is SimuLean.Transport.TransportNode n)
                        mv.Place = new Vector3((float)n.X, (float)n.Y, (float)n.Z);
                    foreach (Item item in ex.Carried)
                    {
                        carried.Add(item);
                        var load = ItemOf(item, ex.Name);
                        mv.Carried.Add(load);
                        if (leg == null && ReferenceEquals(ex.CurrentStep?.Item, item)) mv.Handling = load;
                        if (leg == null && ex.CurrentStep?.Kind == StepKind.Unload && ReferenceEquals(ex.CurrentStep.Item, item)
                            && ItemRestPlaces.Find(item, ex.Location, ex, out Vector3 rest)) { mv.SetDown = load; mv.SetDownAt = rest; }
                    }
                    tv.Members.Add(mv);
                }
                snap.Teams.Add(tv);
            }

            foreach (var e in elements)
            {
                var ev = new ElementView
                {
                    Object = e.gameObject, Name = e.name, Type = SimuLeanCommands.WithoutUnityPrefix(e.GetType().Name),
                    LabelHides = UnityElementLabel.HidesItemsOf(e), IsLoop = e is ICompositeElement,
                };
                foreach (var el in EngineElementsOf(e))
                {
                    // a sink's content counts what it received (its items have left the model)
                    ev.Content += el is Sink ? 0 : (int)Math.Round(el.GetStatsContentCurrent());
                    var inside = el.StatsCollector?.ItemsInside;
                    if (inside != null)
                        foreach (Item item in inside)
                            if (!carried.Contains(item)) ev.Items.Add(ItemOf(item, e.name));
                }
                foreach (var own in e.GetComponents<IViewState>()) own.DescribeView(ev.State);
                snap.Elements.Add(ev);
            }

            // each item's container (the item whose parts hold it)
            var byItem = new Dictionary<Item, ItemView>();
            foreach (var i in snap.AllItems) byItem[i.Item] = i;
            foreach (var i in byItem.Values)
                if (i.Item.subItems != null)
                    foreach (var sub in i.Item.subItems)
                        if (sub != null && sub != i.Item && byItem.TryGetValue(sub, out var part) && part.Container == null) part.Container = i;

            // each element's own renderers, without the items standing in it (a queue's items are no part of its pad)
            var visuals = new HashSet<Transform>(snap.AllItems.Where(i => i.Visual != null).Select(i => i.Visual.transform));
            snap.AnyVisual = visuals.Count > 0;
            foreach (var ev in snap.Elements)
            {
                var own = ModelLayout.OwnRenderers(ev.Object).Where(r => !UnderAny(r.transform, visuals)).ToList();
                ev.Plan = ModelLayout.FootprintOf(ev.Object.transform, own);
                foreach (var r in own) ev.Box = Union(ev.Box, r.bounds);
            }
            foreach (var i in snap.AllItems) Dress(i, visuals);
            foreach (var m in snap.Teams.SelectMany(t => t.Members))
                if (m.CheckInside && !PeopleViewCheck.IsPerson(m.View))
                {
                    var own = ModelLayout.OwnRenderers(m.View).Where(r => r.enabled && r.gameObject.activeInHierarchy && !UnderAny(r.transform, visuals)).ToList();
                    m.Body = ModelLayout.FootprintOf(m.View.transform, own);
                    if (m.Carried.Count > 0) PastTheirCarts(m, own);
                }

            // the trailers a view couples behind a member (a milk run's tugger train): carried in a chain, not on the member
            var trains = new Dictionary<GameObject, CoupledLoads>();
            foreach (var ev in snap.Elements)
                foreach (var c in ev.State.Coupled)
                    if (c?.Carrier != null) trains[c.Carrier] = c;
            foreach (var tv in snap.Teams)
                foreach (var m in tv.Members)
                    if (m.View != null && trains.TryGetValue(m.View, out var train)) { m.Trailers = train.Loads; m.TrailerGap = train.Gap; }

            // the floors and what may hold an item up: every other renderer of the scene
            foreach (var r in UnityCompat.FindAll<Renderer>())
            {
                if (!ModelLayout.IsSolid(r) || !r.gameObject.activeInHierarchy || (r.gameObject.hideFlags & HideFlags.HideInHierarchy) != 0) continue;
                var box = r.bounds;
                if (SceneFloor.IsFloor(r)) { snap.Floors.Add(box); continue; }
                if (box.size.x > LayoutCheck.MaxObjectSize || box.size.z > LayoutCheck.MaxObjectSize) continue;
                snap.Solids.Add((box, r.transform));
            }
            return snap;
        }

        // what holds the items of a scene element: its engine element, or its parts when it is built as several (a sorter)
        internal static IEnumerable<Element> EngineElementsOf(SElement e)
            => e is ICompositeElement composite ? composite.Parts : e.GetElement() != null ? new[] { e.GetElement() } : Enumerable.Empty<Element>();

        /// <summary>An item as its view draws it.</summary>
        internal static ItemView ItemOf(Item item, string holder)
        {
            var go = item.vItem as GameObject;
            if (go == null) go = null;   // a destroyed visual
            var v = new ItemView { Item = item, Name = NameOf(item), Visual = go, Holder = holder };
            if (go != null && go.activeInHierarchy)
                foreach (var r in go.GetComponentsInChildren<Renderer>())
                    if (ModelLayout.IsSolid(r)) v.Box = Union(v.Box, r.bounds);
            v.Shown = v.Box != null;
            return v;
        }

        /// <summary>What <paramref name="i"/>'s visual shows beyond its box: its own body (without its carrier, the parts
        /// fitted to it and the visuals of the items in it — <paramref name="itemVisuals"/>), the parts fitted to it, its look,
        /// heading and carrier.</summary>
        internal static void Dress(ItemView i, HashSet<Transform> itemVisuals)
        {
            var go = i.Visual;
            if (go == null || !go.activeInHierarchy) return;
            var root = go.transform;
            i.Heading = Mathf.Repeat(root.eulerAngles.y, 360f);
            var carrier = root.Find(ItemCarrier.CarrierChild);
            if (carrier != null && carrier.gameObject.activeInHierarchy)
            {
                var source = carrier.GetComponent<ItemCarrier.CarrierSource>();
                i.Carrier = PlainName(source != null && source.source != null ? source.source.name : carrier.name);
            }
            var fitted = go.GetComponentsInChildren<ItemVisuals.FittedPart>();
            var notBody = new HashSet<Transform>(fitted.Select(f => f.transform));
            if (carrier != null) notBody.Add(carrier);
            Renderer paint = null;
            float most = -1f;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (!ModelLayout.IsSolid(r) || NotBody(r.transform, root, notBody, itemVisuals)) continue;
                i.Body = Union(i.Body, r.bounds);
                float v = Volume(r.bounds);
                if (v > most) { most = v; paint = r; }
            }
            foreach (var f in fitted)
            {
                Bounds? b = null;
                foreach (var r in f.GetComponentsInChildren<Renderer>())
                    if (ModelLayout.IsSolid(r)) b = Union(b, r.bounds);
                if (b != null) i.Fitted.Add((PlainName(f.name), b.Value));
            }
            if (paint == null) return;
            var look = new List<string>();
            string model = ItemLooks.ModelOf(go);
            if (model != null) look.Add(model);
            if (paint.sharedMaterial != null) look.Add(PlainName(paint.sharedMaterial.name));
            var tint = ItemLooks.TintOf(paint);
            if (tint != null) look.Add("#" + ColorUtility.ToHtmlStringRGB(tint.Value));
            string variant = i.Item?.Look?.Variant;
            if (!string.IsNullOrEmpty(variant)) look.Add("variant " + variant);
            if (look.Count > 0) i.Look = string.Join(" ", look);
        }

        // a renderer under the item's carrier, a part fitted to it or an item it holds is not the item's own body
        private static bool NotBody(Transform t, Transform root, HashSet<Transform> notBody, HashSet<Transform> itemVisuals)
        {
            for (var p = t; p != null && p != root; p = p.parent)
                if (notBody.Contains(p) || (itemVisuals != null && itemVisuals.Contains(p))) return true;
            return false;
        }

        // an object's name without what instancing adds to it
        internal static string PlainName(string name)
            => (name ?? "").Replace("(Clone)", "").Replace(" (Instance)", "").Trim();

        /// <summary>An item's name in the answers: its type and id (Box#12).</summary>
        internal static string NameOf(Item item) => $"{item.Name}#{item.GetId()}";

        private static List<Vector3> RouteOf(TravelLeg leg, SimuLean.Transport.TransportNetwork network)
        {
            var points = new List<Vector3>();
            if (leg.Path != null)
                foreach (var w in leg.Path) points.Add(new Vector3((float)w.X, (float)w.Y, (float)w.Z));
            else
            {
                IEnumerable<string> ids = leg.Route ?? (IEnumerable<string>)new[] { leg.From, leg.To };
                foreach (string id in ids)
                    if (id != null && network?.GetNode(id) is SimuLean.Transport.TransportNode n) points.Add(new Vector3((float)n.X, (float)n.Y, (float)n.Z));
            }
            return points.Count > 0 ? points : null;
        }

        private static Bounds? BoxOf(GameObject go)
        {
            if (go == null || !go.activeInHierarchy) return null;
            Bounds? b = null;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
                if (ModelLayout.IsSolid(r)) b = Union(b, r.bounds);
            return b;
        }

        private static bool UnderAny(Transform t, HashSet<Transform> roots)
        {
            for (var p = t; p != null; p = p.parent) if (roots.Contains(p)) return true;
            return false;
        }

        private static Bounds? Union(Bounds? a, Bounds b)
        {
            if (a == null) return b;
            var x = a.Value;
            x.Encapsulate(b);
            return x;
        }

        // ── the checks ───────────────────────────────────────────────────────

        /// <summary>Every anomaly of <paramref name="s"/>: errors first, then by kind and object.</summary>
        public static List<Problem> Check(Snapshot s)
        {
            var all = new List<Problem>();
            all.AddRange(NotDrawn(s));
            foreach (var e in s.Elements)
            {
                if (e.LabelHides) continue;
                all.AddRange(Outside(e));
                all.AddRange(Stack(e));
            }
            all.AddRange(Floating(s));
            all.AddRange(Intersecting(s.AllItems.ToList()));
            all.AddRange(PokingParts(s));
            all.AddRange(ThroughEachOther(s));
            var plans = s.Elements.Where(e => e.Plan != null).ToList();
            foreach (var t in s.Teams)
                foreach (var m in t.Members)
                {
                    all.AddRange(Way(t, m, s.Elements));
                    all.AddRange(Inside(t, m, plans));
                    all.AddRange(Load(t, m));
                    all.AddRange(PastCarts(t, m));
                }
            all.AddRange(Headings(s));
            all.AddRange(StageProblems(s));
            return all.OrderByDescending(p => p.Severity).ToList();
        }

        /// <summary>
        /// What the visual stage noticed while drawing the visual reactions, one problem per kind and element (how many
        /// times, the first moment, the largest amount): a <b>pose jump</b> — an element took an item more than
        /// <see cref="VisualStage.PoseJumpDistance"/> away from where the stage left it (warning); <b>late</b> — an item left
        /// before its chain ended and was taken over where it was drawn (information: the model wins); a <b>part shared</b> —
        /// two items on one exclusive part (warning); <b>compressed</b> — a chain longer than its stay (information).
        /// </summary>
        public static IEnumerable<Problem> StageProblems(Snapshot s)
        {
            var groups = new Dictionary<(StageCheck, string), (VisualStage.Entry first, int count, float max)>();
            var order = new List<(StageCheck, string)>();
            foreach (var e in s.Stage)
            {
                var key = (e.Kind, e.Element ?? "");
                if (groups.TryGetValue(key, out var g)) groups[key] = (g.first, g.count + 1, Mathf.Max(g.max, e.Amount));
                else { groups[key] = (e, 1, e.Amount); order.Add(key); }
            }
            foreach (var key in order)
            {
                var (first, count, max) = groups[key];
                string text = Moment(first.Time, "") + (count == 1 ? "" : $" (and {count - 1} more like it)") + ": " + first.Text;
                string[] objects = key.Item2.Length > 0 ? new[] { key.Item2 } : new string[0];
                switch (key.Item1)
                {
                    case StageCheck.PoseJump:
                        yield return new Problem(ProblemKind.PoseJump, LayoutCheck.Severity.Warning, text, max, objects); break;
                    case StageCheck.Late:
                        yield return new Problem(ProblemKind.Late, LayoutCheck.Severity.Info, text, 0, objects); break;
                    case StageCheck.PartShared:
                        yield return new Problem(ProblemKind.PartShared, LayoutCheck.Severity.Warning, text, 0, objects); break;
                    default:
                        yield return new Problem(ProblemKind.Compressed, LayoutCheck.Severity.Info, text, 0, objects); break;
                }
            }
        }

        /// <summary>Containers with a heading of their own (<see cref="ItemHeading"/>: lifted by a carrier that keeps its
        /// load's heading) that stand askew — their heading, or their drawn rotation outside a face turn, more than
        /// <see cref="AskewTolerance"/> off a square heading (one that shows a face squarely to a station's operator:
        /// <see cref="ViewState.Squares"/>; without a station, the world axes and four faces) — and containers presented at a
        /// station showing its operator another face than the one the model presents.</summary>
        public static IEnumerable<Problem> Headings(Snapshot s)
        {
            var squares = s.Elements.SelectMany(e => e.State.Squares).ToList();
            if (squares.Count == 0) squares.Add((180f, 4));
            float Off(float yaw) => squares.Min(q => ItemHeading.OffSquare(yaw, q.faces, q.yaw));
            foreach (var e in s.Elements)
                foreach (var p in e.State.Presented)
                    if (!p.Turning && p.AskedNumber > 0 && p.Towards != p.AskedNumber)
                        yield return new Problem(ProblemKind.WrongFace, LayoutCheck.Severity.Warning,
                            $"{e.Name}: {p.Item} shows face {p.Towards} of {p.Faces} to the operator, the model presents face {p.Asked}.",
                            0, e.Name);
            var rounding = new HashSet<ItemView>(s.Elements.Where(e => e.IsLoop).SelectMany(e => e.Items));
            foreach (var i in s.AllItems)
            {
                if (rounding.Contains(i) || i.Visual == null || !ItemHeading.TryGet(i.Visual, out float heading)) continue;
                bool turning = ItemHeading.InTurn(i.Visual, s.Time);
                float drawn = Mathf.Repeat(i.Visual.transform.eulerAngles.y, 360f);
                float offHeading = Off(heading), offDrawn = turning ? 0f : Off(drawn);
                float off = Mathf.Max(offHeading, offDrawn);
                if (off <= AskewTolerance) continue;
                string what = offHeading > AskewTolerance ? $"its heading {M1(heading)}°" : $"drawn at {M1(drawn)}° (its heading {M1(heading)}°)";
                yield return new Problem(ProblemKind.Askew, LayoutCheck.Severity.Warning,
                    $"{i.Name} in {i.Holder} stands askew: {what}, {M1(off)}° off square.", off, i.Holder);
            }
        }

        private static string M1(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);

        /// <summary>Items an element holds that are not drawn: no visual (when other items have one) or a visual that is
        /// not shown (inactive, no renderer on) — not those a label hides on purpose. A model with no item visual at all
        /// says so once.</summary>
        public static IEnumerable<Problem> NotDrawn(Snapshot s)
        {
            if (!s.AnyVisual)
            {
                int held = s.Elements.Sum(e => e.Items.Count);
                if (held > 0)
                    yield return new Problem(ProblemKind.NotDrawn, LayoutCheck.Severity.Info,
                        $"No item has a visual: the {held} items in the model are not drawn (the sources have no item prefab).", 0);
                yield break;
            }
            foreach (var e in s.Elements)
            {
                if (e.LabelHides || e.Items.Count == 0) continue;
                var none = e.Items.Where(i => i.Visual == null && !i.DrawnByContainer).ToList();
                if (none.Count > 0)
                    yield return new Problem(ProblemKind.NotDrawn, LayoutCheck.Severity.Warning,
                        $"{e.Name} holds {e.Items.Count} items, {none.Count} not drawn (no visual: {Names(none)}).", none.Count, e.Name);
                var off = e.Items.Where(i => i.Visual != null && !i.Shown).ToList();
                if (off.Count > 0)
                    yield return new Problem(ProblemKind.Hidden, LayoutCheck.Severity.Warning,
                        $"{e.Name}: {off.Count} of its {e.Items.Count} items are not shown (their visual is inactive or has no renderer on: {Names(off)}).",
                        off.Count, e.Name);
            }
        }

        // the elements whose fields name a team (a line station's operators, a process's or repair's crew): its members
        // stand at their posts there between tasks
        private static Dictionary<UnityResourceTeam, List<string>> ServedBy(IEnumerable<SElement> elements)
        {
            var served = new Dictionary<UnityResourceTeam, List<string>>();
            foreach (var e in elements)
            {
                var p = new UnityEditor.SerializedObject(e).GetIterator();
                while (p.Next(true))
                {
                    if (p.propertyType != UnityEditor.SerializedPropertyType.ObjectReference ||
                        !(p.objectReferenceValue is UnityResourceTeam team) || team == null) continue;
                    if (!served.TryGetValue(team, out var list)) served[team] = list = new List<string>();
                    if (!list.Contains(e.name)) list.Add(e.name);
                }
            }
            return served;
        }

        /// <summary>Items standing outside their element: their centre more than <see cref="OutsideMargin"/> outside its
        /// footprint and off every place its view draws items at (<see cref="ViewState.Places"/>). One problem per element,
        /// the furthest named.</summary>
        public static IEnumerable<Problem> Outside(ElementView e)
        {
            if (e.Plan == null) yield break;
            var plan = e.Plan.Value;
            ItemView worst = null;
            float far = 0f;
            int count = 0, shown = 0;
            foreach (var i in e.Items)
            {
                if (!i.Shown || i.Box == null) continue;
                shown++;
                if (VisualStage.CarriesOut(i.Item)) continue;   // carried out of the element it left: on its way here
                Vector3 c = i.Box.Value.center;
                float d = DistanceOutside(plan, new Vector2(c.x, c.z));
                if (d <= OutsideMargin) continue;
                if (e.State.Places.Any(p => Flat(p.at - c) <= p.radius + OutsideMargin)) continue;
                count++;
                if (d > far) { far = d; worst = i; }
            }
            if (count > 0)
                yield return new Problem(ProblemKind.Outside, LayoutCheck.Severity.Warning,
                    $"{e.Name}: {count} of its {shown} items stand outside its footprint, up to {M(far)} m beyond ({worst.Name} at {Xz(worst.Box.Value.center)}).",
                    far, e.Name);
        }

        /// <summary>Items piled more than <see cref="TallStack"/> above their element's own top (a pad holding pallets in
        /// many layers).</summary>
        public static IEnumerable<Problem> Stack(ElementView e)
        {
            if (e.Plan == null) yield break;
            // an item carried out of the element it left is on its way here, not piled on it
            var shown = e.Items.Where(i => i.Shown && i.Box != null && !VisualStage.CarriesOut(i.Item)).ToList();
            if (shown.Count < 2) yield break;
            // above its top, or above the highest place its view draws items at (a store's upper compartments)
            float floor = e.State.Places.Count > 0 ? Mathf.Max(e.Plan.Value.MaxY, e.State.Places.Max(pl => pl.at.y)) : e.Plan.Value.MaxY;
            float top = shown.Max(i => i.Box.Value.max.y), above = top - floor;
            if (above <= TallStack) yield break;
            object layers = e.State.Get("layers");
            yield return new Problem(ProblemKind.TallStack, LayoutCheck.Severity.Warning,
                $"{e.Name}: its items pile {M(above)} m above its top" + (layers != null ? $" ({layers} layers)" : "") +
                ": a larger footprint or grid area, or a lower capacity.", above, e.Name);
        }

        /// <summary>Items (in elements or carried) whose bottom is more than <see cref="FloatHeight"/> above the floor below
        /// them with nothing under them — another box (an element, an item, a member, decoration) whose top is near their
        /// bottom or that spans it — nor over them (hung from a hook). One problem per holder, the highest named.</summary>
        public static IEnumerable<Problem> Floating(Snapshot s)
        {
            var ground = new LayoutCheck.Layout { DefaultGround = s.DefaultGround };
            ground.Floors.AddRange(s.Floors);
            var worst = new Dictionary<string, (int count, float above, ItemView item)>();
            // an element whose label hides its items draws none of them on purpose (an ambulance out on a call)
            var hidden = new HashSet<ItemView>(s.Elements.Where(e => e.LabelHides).SelectMany(e => e.Items));
            foreach (var i in s.AllItems)
            {
                if (!i.Shown || i.Box == null || hidden.Contains(i)) continue;
                var box = i.Box.Value;
                float above = box.min.y - ground.GroundBelow(box.center, box.min.y);
                if (above <= FloatHeight) continue;
                if (Held(box, i.Visual != null ? i.Visual.transform : null, s.Solids) || HangsFromItsCarrier(i.Visual)) continue;
                worst.TryGetValue(i.Holder ?? "", out var w);
                worst[i.Holder ?? ""] = (w.count + 1, Mathf.Max(w.above, above), above > w.above ? i : w.item);
            }
            foreach (var kv in worst)
                yield return new Problem(ProblemKind.Floating, LayoutCheck.Severity.Error,
                    $"{kv.Key}: {kv.Value.count} item(s) float, up to {M(kv.Value.above)} m above the floor with nothing under them " +
                    $"({kv.Value.item.Name} at {Xyz(kv.Value.item.Box.Value.center)}).", kv.Value.above, kv.Key);
        }

        // an item on a hanging carrier (an overhead hanger, ItemCarrier.HangSocket) is held from above by its own carrier
        private static bool HangsFromItsCarrier(GameObject visual)
        {
            var carrier = ItemCarrier.Of(visual);
            return carrier != null && carrier.GetComponentsInChildren<Transform>(true).Any(t => t.name == ItemCarrier.HangSocket);
        }

        /// <summary>Something holds <paramref name="box"/> up: a solid not of <paramref name="self"/> (its visual and its
        /// children) touching it on the floor whose top is near its bottom, spanning its bottom, or whose bottom is near its
        /// top (hung) — the layout's rule.</summary>
        internal static bool Held(Bounds box, Transform self, IReadOnlyList<(Bounds box, Transform owner)> solids)
        {
            const float touch = LayoutCheck.Touch;
            foreach (var (sb, owner) in solids)
            {
                if (Overlap1(sb.min.x, sb.max.x, box.min.x, box.max.x) < -touch || Overlap1(sb.min.z, sb.max.z, box.min.z, box.max.z) < -touch) continue;
                bool under = sb.min.y <= box.min.y + touch && sb.max.y >= box.min.y - FloatHeight;
                bool over = sb.min.y >= box.max.y - FloatHeight && sb.min.y <= box.max.y + FloatHeight;
                if (!under && !over) continue;
                if (self != null && owner != null && owner.IsChildOf(self)) continue;
                return true;
            }
            return false;
        }

        /// <summary>Pairs of items whose boxes enter each other by more than <see cref="IntersectDepth"/> along every axis
        /// over at least <see cref="IntersectShare"/> of the smaller one (an item and one it carries — a load on its pallet,
        /// a part on its assembly — are not compared). One problem per pair of holders, the deepest pair named.</summary>
        public static IEnumerable<Problem> Intersecting(IReadOnlyList<ItemView> items)
        {
            var boxes = items.Where(i => i.Shown && i.Box != null).OrderBy(i => i.Box.Value.min.x).ToList();
            var worst = new Dictionary<string, (int count, float depth, ItemView a, ItemView b, Vector3 o)>();
            for (int a = 0; a < boxes.Count; a++)
            {
                var A = boxes[a].Box.Value;
                for (int b = a + 1; b < boxes.Count; b++)
                {
                    var B = boxes[b].Box.Value;
                    if (B.min.x >= A.max.x - IntersectDepth) break;   // sorted by min.x: none further on enters A
                    var o = new Vector3(Overlap1(A.min.x, A.max.x, B.min.x, B.max.x), Overlap1(A.min.y, A.max.y, B.min.y, B.max.y),
                                        Overlap1(A.min.z, A.max.z, B.min.z, B.max.z));
                    if (o.x <= IntersectDepth || o.y <= IntersectDepth || o.z <= IntersectDepth) continue;
                    float smaller = Mathf.Min(Volume(A), Volume(B));
                    if (smaller <= 0f || o.x * o.y * o.z < IntersectShare * smaller) continue;
                    if (Nested(boxes[a].Visual, boxes[b].Visual) || boxes[a].PartOf(boxes[b]) || boxes[b].PartOf(boxes[a])) continue;
                    string key = string.Join(" and ", new[] { boxes[a].Holder ?? "", boxes[b].Holder ?? "" }.Distinct().OrderBy(h => h, StringComparer.Ordinal));
                    float depth = Mathf.Min(o.x, Mathf.Min(o.y, o.z));
                    worst.TryGetValue(key, out var w);
                    worst[key] = depth > w.depth ? (w.count + 1, depth, boxes[a], boxes[b], o) : (w.count + 1, w.depth, w.a, w.b, w.o);
                }
            }
            foreach (var kv in worst)
            {
                var w = kv.Value;
                var holders = new[] { w.a.Holder, w.b.Holder }.Where(h => !string.IsNullOrEmpty(h)).Distinct().ToArray();
                yield return new Problem(ProblemKind.Intersecting, LayoutCheck.Severity.Warning,
                    $"{kv.Key}: {w.count} pair(s) of items inside each other, the deepest {w.a.Name} and {w.b.Name} by " +
                    $"{M(w.o.x)} × {M(w.o.y)} × {M(w.o.z)} m (at {Xz(w.a.Box.Value.center)}).", w.depth, holders);
            }
        }

        /// <summary>Vehicles whose footprints enter each other by more than <see cref="VehicleOverlap"/>: one problem per pair of
        /// teams, the deepest pair named. Without traffic control the model lets them pass (a note, and none for two that meet and
        /// pass in opposite directions); under it they should keep apart (a warning).</summary>
        public static IEnumerable<Problem> ThroughEachOther(Snapshot s)
        {
            var bodies = s.Teams.SelectMany(t => t.Members.Where(m => m.Body != null).Select(m => (team: t, member: m, plan: m.Body.Value))).ToList();
            var worst = new Dictionary<string, (int count, float depth, int a, int b)>();
            for (int a = 0; a < bodies.Count; a++)
                for (int b = a + 1; b < bodies.Count; b++)
                {
                    Footprint p = bodies[a].plan, q = bodies[b].plan;
                    if ((p.Center - q.Center).magnitude > p.Half.magnitude + q.Half.magnitude || p.MinY >= q.MaxY || q.MinY >= p.MaxY) continue;
                    float depth = LayoutCheck.PlanOverlap(p, q).depth;
                    if (depth <= VehicleOverlap) continue;
                    // two that meet on a road drawn as one line pass, as on a road they would
                    if (!(bodies[a].team.Traffic && bodies[b].team.Traffic) && bodies[a].member.Route != null && bodies[b].member.Route != null
                        && Mathf.Abs(Mathf.DeltaAngle(p.Yaw, q.Yaw)) > Opposite) continue;
                    string key = string.Join("|", new[] { bodies[a].team.Name, bodies[b].team.Name }.OrderBy(n => n, StringComparer.Ordinal));
                    worst.TryGetValue(key, out var w);
                    worst[key] = depth > w.depth ? (w.count + 1, depth, a, b) : (w.count + 1, w.depth, w.a, w.b);
                }
            foreach (var w in worst.Values)
            {
                var (a, b) = (bodies[w.a], bodies[w.b]);
                bool kept = a.team.Traffic && b.team.Traffic;
                yield return new Problem(ProblemKind.VehiclesOverlap, kept ? LayoutCheck.Severity.Warning : LayoutCheck.Severity.Info,
                    $"{w.count} pair{(w.count == 1 ? "" : "s")} of vehicles drawn through each other, the deepest {a.member.Name} and {b.member.Name} by {M(w.depth)} m (at {Xz(a.member.At)}): " +
                    (kept ? "their bodies are longer than the traffic control knows (the team's vehicleLength and vehicleGap)."
                          : "without traffic control nothing keeps vehicles apart, in the times either (traffic = true on a network that reserves its nodes)."),
                    w.depth, new[] { a.team.Name, b.team.Name }.Distinct().ToArray());
            }
        }

        /// <summary>A member of a spatial team more than <see cref="OffPath"/> from its way while it travels, or from its
        /// place while it stands (its node, or the station there: a person works in front of it).</summary>
        public static IEnumerable<Problem> Way(TeamView t, MemberView m, IReadOnlyList<ElementView> elements)
        {
            if (!m.CheckWay) yield break;
            var at = new Vector2(m.At.x, m.At.z);
            if (m.Route != null)
            {
                float d = DistanceToPolyline(at, m.Route);
                if (d > OffPath)
                    yield return new Problem(ProblemKind.OffPath, LayoutCheck.Severity.Warning,
                        $"{m.Name} ({t.Name}) stands {M(d)} m off its way {m.Way} (at {Xz(m.At)}).", d, t.Name);
                yield break;
            }
            if (m.Place == null) yield break;
            float off = Flat(m.Place.Value - m.At);
            // a person at a station stands at its staff position, in front of it: the station's footprint is its place too
            foreach (var e in elements)
            {
                if (!m.AtElements.Contains(e.Name)) continue;
                if (e.Plan != null) off = Mathf.Min(off, DistanceOutside(e.Plan.Value, at));
                // or at one of its staff places (a bay's or a desk's, from the models the service rule reads)
                var se = e.Object != null ? e.Object.GetComponent<SElement>() : null;
                if (se != null)
                    foreach (var s in ServiceRule.StaffPlacesOf(se))
                        if (s != null) off = Mathf.Min(off, Flat(s.position - m.At));
            }
            if (off > OffPath)
                yield return new Problem(ProblemKind.OffPath, LayoutCheck.Severity.Warning,
                    $"{m.Name} ({t.Name}) stands {M(off)} m from its place {m.Node} (at {Xz(m.At)}).", off, t.Name);
        }

        /// <summary>A member standing inside an element's footprint (by <see cref="InsideInset"/> or more) that it does not
        /// work at, come from or go to — walking through a machine. Robot arms, cranes and stacker cranes are not checked.</summary>
        public static IEnumerable<Problem> Inside(TeamView t, MemberView m, IReadOnlyList<ElementView> elements)
        {
            if (!m.CheckInside) yield break;
            var at = new Vector2(m.At.x, m.At.z);
            foreach (var e in elements)
            {
                if (e.Plan == null || e.IsLoop || m.AtElements.Contains(e.Name)) continue;
                var plan = e.Plan.Value;
                if (m.At.y > plan.MaxY || (m.Box != null && m.Box.Value.max.y < plan.MinY)) continue;   // above or below it
                Vector2 l = plan.Local(at);
                float depth = Mathf.Min(plan.Half.x - Mathf.Abs(l.x), plan.Half.y - Mathf.Abs(l.y));
                if (depth < InsideInset) continue;
                yield return new Problem(ProblemKind.InsideElement, LayoutCheck.Severity.Warning,
                    $"{m.Name} ({t.Name}) stands inside {e.Name}'s footprint, {M(depth)} m from its edge (at {Xz(m.At)}).", depth, t.Name, e.Name);
            }
        }

        /// <summary>A member's load drawn away from it (more than <see cref="LoadGap"/> from its box) or not drawn; one it is
        /// setting down (<see cref="MemberView.SetDown"/>) may be between it and its place. Loads its
        /// view couples behind it (<see cref="MemberView.Trailers"/>: a tugger train) are a chain: each within
        /// <see cref="LoadGap"/> plus the view's coupling gap of the unit before it — the member for the first.</summary>
        public static IEnumerable<Problem> Load(TeamView t, MemberView m)
        {
            var coupled = new HashSet<ItemView>();
            if (m.Trailers != null && m.Box != null)
            {
                Bounds before = m.Box.Value;
                string ahead = m.Name;
                int k = 0;
                foreach (var visual in m.Trailers)
                {
                    k++;
                    var i = m.Carried.FirstOrDefault(c => c.Visual != null && c.Visual == visual);
                    if (i == null) continue;
                    coupled.Add(i);
                    if (!i.Shown || i.Box == null) continue;   // said below
                    float gap = Gap(i.Box.Value, before);
                    if (gap > LoadGap + m.TrailerGap)
                        yield return new Problem(ProblemKind.LoadDetached, LayoutCheck.Severity.Error,
                            $"{m.Name} ({t.Name}) pulls {i.Name} as trailer {k} of {m.Trailers.Count} but it is drawn {M(gap)} m behind " +
                            $"{ahead} (at {Xz(i.Box.Value.center)}).", gap, t.Name);
                    before = i.Box.Value;
                    ahead = i.Name;
                }
            }
            foreach (var i in m.Carried)
            {
                if (!i.Shown || i.Box == null)
                {
                    if (i.Visual != null)
                        yield return new Problem(ProblemKind.LoadHidden, LayoutCheck.Severity.Warning,
                            $"{m.Name} ({t.Name}) carries {i.Name}, which is not shown.", 0, t.Name);
                    continue;
                }
                if (m.Box == null || coupled.Contains(i)) continue;
                float gap = Gap(i.Box.Value, m.Box.Value);
                // being set down: on its way across to its place, or there already
                if (i == m.SetDown && Gap(i.Box.Value, new Bounds(m.SetDownAt, Vector3.zero)) <= Gap(m.Box.Value, new Bounds(m.SetDownAt, Vector3.zero))) continue;
                if (gap > LoadGap)
                    yield return new Problem(ProblemKind.LoadDetached, LayoutCheck.Severity.Error,
                        $"{m.Name} ({t.Name}) carries {i.Name} but it is drawn {M(gap)} m away from it (at {Xz(i.Box.Value.center)}).", gap, t.Name);
            }
        }

        // how far each load of a train in one model reaches past the cart it rides on, each of its parts on its own cart: the one
        // it reaches past least. A load being taken or set down goes across: not measured.
        internal static void PastTheirCarts(MemberView m, List<Renderer> own)
        {
            var carts = TrailerChain.CartsOf(m.View.transform)
                                    .Select(c => (node: c, body: ModelLayout.FootprintOf(c, own.Where(r => r.transform.IsChildOf(c))))).Where(c => c.body != null).ToList();
            if (carts.Count == 0) return;
            foreach (var i in m.Carried)
            {
                if (!i.Shown || i == m.Handling) continue;
                foreach (var r in i.Visual.GetComponentsInChildren<Renderer>())
                {
                    if (!ModelLayout.IsSolid(r) || !r.enabled) continue;
                    float least = float.MaxValue;
                    string on = null;
                    foreach (var cart in carts)
                    {
                        var part = ModelLayout.FootprintOf(cart.node, new[] { r }).Value;
                        float past = PastSide(cart.body.Value, part);
                        if (past < least) { least = past; on = PlainName(cart.node.name); }
                    }
                    if (least > i.PastCart) { i.PastCart = least; i.Cart = on; }
                }
            }
        }

        // how far `part`, turned as `body`, reaches past a side of it (0: within)
        private static float PastSide(Footprint body, Footprint part)
        {
            Vector2 d = part.Center - body.Center;
            return Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, body.AxisX)) + part.Half.x - body.Half.x, Mathf.Abs(Vector2.Dot(d, body.AxisZ)) + part.Half.y - body.Half.y);
        }

        /// <summary>Loads that stick out of the cart they ride on by more than <see cref="CartOverhang"/> (a train that is one
        /// model): one problem per member, the furthest named. Other carriers are not looked at: a pallet is wider than the
        /// forks under it.</summary>
        public static IEnumerable<Problem> PastCarts(TeamView t, MemberView m)
        {
            var over = m.Carried.Where(i => i.PastCart > CartOverhang).OrderByDescending(i => i.PastCart).ToList();
            if (over.Count == 0) yield break;
            yield return new Problem(ProblemKind.LoadSticksOut, LayoutCheck.Severity.Warning,
                $"{m.Name} ({t.Name}): {over[0].Name} sticks out {M(over[0].PastCart)} m past a side of {over[0].Cart}" +
                (over.Count > 1 ? $", and {over.Count - 1} more load(s) of it out of theirs" : "") +
                ": a load as large as the cart's floor or smaller stays in it.", over[0].PastCart, t.Name);
        }

        /// <summary>Parts fitted to an item (<see cref="ItemView.Fitted"/>) that poke out of its own body
        /// (<see cref="PokeOutOf"/>): a powertrain through a car body's side, a part left where the station laid it. The
        /// item's carrier (a skid, a hanger) is no part of the body nor a fitted part; a load laid on top of an item is not
        /// fitted. One problem per holder, the furthest named.</summary>
        public static IEnumerable<Problem> PokingParts(Snapshot s)
        {
            var worst = new Dictionary<string, (int count, float exit, ItemView item, string part)>();
            foreach (var i in s.AllItems)
            {
                if (!i.Shown || i.Body == null || i.Fitted.Count == 0) continue;
                foreach (var (name, box) in i.Fitted)
                {
                    float exit = PokeOutOf(i.Body.Value, box);
                    if (exit <= 0f) continue;
                    worst.TryGetValue(i.Holder ?? "", out var w);
                    worst[i.Holder ?? ""] = exit > w.exit ? (w.count + 1, exit, i, name) : (w.count + 1, w.exit, w.item, w.part);
                }
            }
            foreach (var kv in worst)
                yield return new Problem(ProblemKind.PartPokesOut, LayoutCheck.Severity.Warning,
                    $"{kv.Key}: {kv.Value.count} fitted part(s) poke out of their item, up to {M(kv.Value.exit)} m ({kv.Value.part} out of " +
                    $"{kv.Value.item.Name} at {Xyz(kv.Value.item.Box.Value.center)}): the station's vehicle socket or fitted model.",
                    kv.Value.exit, kv.Key);
        }

        /// <summary>How far (m) <paramref name="part"/> reaches past a side of <paramref name="body"/>, the most of any axis
        /// where it reaches more than <see cref="PokeOut"/> and more than <see cref="PokeShare"/> of its own size; 0 when
        /// within.</summary>
        internal static float PokeOutOf(Bounds body, Bounds part)
        {
            float worst = 0f;
            for (int a = 0; a < 3; a++)
            {
                float reach = Mathf.Max(part.max[a] - body.max[a], body.min[a] - part.min[a]);
                if (reach > PokeOut && reach > PokeShare * part.size[a]) worst = Mathf.Max(worst, reach);
            }
            return worst;
        }

        // ── over a span: motion between samples ──────────────────────────────

        /// <summary>
        /// What a check over a span remembers from one sample to the next, to judge what one moment cannot: an item leaving
        /// an element before one that was there earlier (only for elements whose view says the order it draws:
        /// <see cref="ViewState.Order"/> — a line jumped is a warning, slots side by side overtaking is information). Items
        /// are known by name; an item's order is the first sample it was seen in (two first seen in one sample are not
        /// compared). Elements a label hides are not judged.
        /// </summary>
        internal sealed class Motion
        {
            private struct Track { public int First; public double Since; }

            private readonly Dictionary<string, Dictionary<string, Track>> elements = new Dictionary<string, Dictionary<string, Track>>();
            private int sample;

            /// <summary>The problems of <paramref name="s"/> against the sample before (none for the first).</summary>
            public List<Problem> Step(Snapshot s)
            {
                var found = new List<Problem>();
                foreach (var e in s.Elements)
                {
                    elements.TryGetValue(e.Name, out var before);
                    var now = new Dictionary<string, Track>();
                    foreach (var i in e.Items)
                    {
                        var t = new Track { First = sample, Since = s.Time };
                        if (before != null && before.TryGetValue(i.Name, out var b)) { t.First = b.First; t.Since = b.Since; }
                        now[i.Name] = t;
                    }
                    if (before != null && !e.LabelHides)
                    {
                        var order = OutOfOrder(e, before, now);
                        if (order != null) found.Add(order.Value);
                    }
                    elements[e.Name] = now;
                }
                sample++;
                return found;
            }

            // an item gone since the sample before while one that was seen before it came is still there: the earliest named
            private static Problem? OutOfOrder(ElementView e, Dictionary<string, Track> before, Dictionary<string, Track> now)
            {
                if (e.State.Order == ItemOrder.Unknown) return null;
                string left = null, stayed = null;
                int first = int.MaxValue;
                double since = 0;
                foreach (var gone in before)
                {
                    if (now.ContainsKey(gone.Key)) continue;
                    foreach (var o in before)
                        if (o.Value.First < gone.Value.First && o.Value.First < first && now.ContainsKey(o.Key))
                        {
                            left = gone.Key; stayed = o.Key; first = o.Value.First; since = o.Value.Since;
                        }
                }
                if (left == null) return null;
                string when = Moment(since, "");
                return e.State.Order == ItemOrder.Sequence
                    ? new Problem(ProblemKind.OutOfOrder, LayoutCheck.Severity.Warning,
                        $"{e.Name}: {left} left before {stayed}, which was there earlier (since {when}): its view draws its items in a line, " +
                        "so it jumped the line — different times inside release them out of the order they came in.", 0, e.Name)
                    : new Problem(ProblemKind.OutOfOrder, LayoutCheck.Severity.Info,
                        $"{e.Name}: {left} left before {stayed}, which was there earlier (since {when}): its slots work side by side and a " +
                        "quicker item overtakes; if the items should keep their order, a line keeps it (a paced line, a queue).", 0, e.Name);
            }
        }

        // ── geometry ─────────────────────────────────────────────────────────

        /// <summary>How far (m) the floor point <paramref name="p"/> lies outside <paramref name="plan"/> (0 inside).</summary>
        internal static float DistanceOutside(Footprint plan, Vector2 p)
        {
            Vector2 l = plan.Local(p);
            float dx = Mathf.Max(0f, Mathf.Abs(l.x) - plan.Half.x), dz = Mathf.Max(0f, Mathf.Abs(l.y) - plan.Half.y);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        internal static float DistanceToPolyline(Vector2 p, IReadOnlyList<Vector3> points)
        {
            if (points.Count == 1) return Flat(points[0] - new Vector3(p.x, 0f, p.y));
            float best = float.MaxValue;
            for (int k = 1; k < points.Count; k++)
            {
                Vector2 a = new Vector2(points[k - 1].x, points[k - 1].z), b = new Vector2(points[k].x, points[k].z), ab = b - a;
                float u = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                best = Mathf.Min(best, Vector2.Distance(p, a + ab * u));
            }
            return best;
        }

        /// <summary>The clear distance between two boxes (0 when they touch or overlap).</summary>
        internal static float Gap(Bounds a, Bounds b)
        {
            float dx = Mathf.Max(0f, Mathf.Max(a.min.x - b.max.x, b.min.x - a.max.x));
            float dy = Mathf.Max(0f, Mathf.Max(a.min.y - b.max.y, b.min.y - a.max.y));
            float dz = Mathf.Max(0f, Mathf.Max(a.min.z - b.max.z, b.min.z - a.max.z));
            return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static float Overlap1(float a0, float a1, float b0, float b1) => Mathf.Min(a1, b1) - Mathf.Max(a0, b0);
        private static float Volume(Bounds b) => b.size.x * b.size.y * b.size.z;
        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        private static bool Nested(GameObject a, GameObject b)
            => a != null && b != null && (a.transform.IsChildOf(b.transform) || b.transform.IsChildOf(a.transform));

        private static string Names(List<ItemView> items)
            => string.Join(", ", items.Take(5).Select(i => i.Name)) + (items.Count > 5 ? $" and {items.Count - 5} more" : "");

        internal static string M(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        internal static float R2(float v) => (float)Math.Round(v, 2);
        internal static string Xz(Vector3 v) => $"[{M(v.x)}, {M(v.z)}]";
        internal static string Xyz(Vector3 v) => $"[{M(v.x)}, {M(v.y)}, {M(v.z)}]";

        // ── the answer ───────────────────────────────────────────────────────

        /// <summary>The moment in words: the model time and, with a calendar, its date.</summary>
        internal static string Moment(double time, string date)
            => "t = " + time.ToString("0.###", CultureInfo.InvariantCulture) + (string.IsNullOrEmpty(date) ? "" : $" ({date})");

        /// <summary>The answer of <c>simulean_model section=view</c> (and of a check at a moment): a summary line and the
        /// problems; the rows with <paramref name="only"/> (those objects) or <paramref name="full"/>.
        /// <paramref name="mode"/>: only = the problems, never rows; none = the rows, no problems.</summary>
        public static Dictionary<string, object> Answer(Snapshot s, ICollection<string> only, string mode, bool full)
        {
            mode = (mode ?? "").Trim().ToLowerInvariant();
            if (mode != "" && mode != "only" && mode != "none")
                throw new ArgumentException($"problems: '{mode}' is not only or none (empty = the problems, and the rows when asked).");
            if (only != null) CheckNames(only, s.Elements.Select(e => e.Name).Concat(s.Teams.Select(t => t.Name)), "in the run");
            var problems = Check(s).Where(p => p.Names(only)).ToList();
            bool rows = mode != "only" && (only != null || full || mode == "none");
            var answer = new Dictionary<string, object> { ["view"] = Summary(s, problems, only) + (rows || mode == "only" ? "" : "; rows: objects='A;B' or detail=full") };
            if (mode != "none" && problems.Count > 0)
            {
                bool all = mode == "only" || full || only != null;
                var shown = all ? problems : problems.Take(ProblemsShown).ToList();
                var list = shown.Select(p => full
                    ? (object)new Dictionary<string, object>
                    {
                        ["kind"] = p.Kind.ToString(), ["severity"] = p.Severity.ToString().ToLowerInvariant(), ["text"] = p.Text,
                        ["objects"] = p.Objects.ToList(),
                    }
                    : p.Text).ToList();
                if (shown.Count < problems.Count) list.Add($"… {problems.Count - shown.Count} more: problems=only lists them all.");
                answer["problems"] = list;
            }
            if (!rows) return answer;
            var objects = new List<object>();
            foreach (var e in s.Elements)
            {
                if (only != null ? !only.Contains(e.Name) : !full && e.Items.Count == 0) continue;
                objects.Add(Row(e, full || only != null));
            }
            foreach (var t in s.Teams)
                if (only == null || only.Contains(t.Name)) objects.Add(Row(t, full || only != null));
            answer["objects"] = objects;
            return answer;
        }

        /// <summary>Every name of <paramref name="names"/> is one of <paramref name="known"/> (an element or a team), else
        /// an error with "did you mean".</summary>
        internal static void CheckNames(IEnumerable<string> names, IEnumerable<string> known, string where)
        {
            var set = new HashSet<string>(known);
            foreach (var n in names)
                if (!set.Contains(n))
                    throw new ArgumentException($"objects: no element or team '{n}' {where}." + SimuLean.Serialization.NameSuggestions.DidYouMean(n, set));
        }

        /// <summary>The elements and teams of the open scenes by name (what <c>objects=</c> of a view check may name),
        /// read outside Play too.</summary>
        internal static IEnumerable<string> SceneNames()
            => UnityCompat.FindAll<SElement>().Where(e => e != null).Select(e => e.name)
                          .Concat(UnityCompat.FindAll<UnityResourceTeam>().Where(t => t != null).Select(t => t.name));

        /// <summary>The teams that travel on the transport network (what <c>object=network</c> means to a view check).</summary>
        internal static List<string> NetworkTeams()
            => UnityCompat.FindAllInHierarchyOrder<UnityResourceTeam>().Where(t => t != null && t.travel == TeamTravel.Network).Select(t => t.name).ToList();

        /// <summary>One line: the moment, what the elements hold and draw, the teams, the problems by severity — of the
        /// elements and teams named in <paramref name="only"/> when given.</summary>
        internal static string Summary(Snapshot s, IReadOnlyCollection<Problem> problems, ICollection<string> only = null)
        {
            var elements = s.Elements.Where(e => only == null || only.Contains(e.Name)).ToList();
            var teams = s.Teams.Where(t => only == null || only.Contains(t.Name)).ToList();
            var holding = elements.Where(e => e.Items.Count > 0).ToList();
            int items = holding.Sum(e => e.Items.Count);
            int drawn = holding.Where(e => !e.LabelHides).Sum(e => e.Items.Count(i => i.Shown || i.DrawnByContainer));
            int byLabel = holding.Where(e => e.LabelHides).Sum(e => e.Items.Count);
            int members = teams.Sum(t => t.Members.Count), loads = teams.Sum(t => t.Members.Sum(m => m.Carried.Count));
            string text = Moment(s.Time, s.Date) + $": {holding.Count} of {elements.Count} elements hold {items} items, {drawn} drawn" +
                          (byLabel > 0 ? $" ({byLabel} hidden by a label)" : "");
            if (teams.Count > 0) text += $"; {teams.Count} teams, {members} members" + (loads > 0 ? $", {loads} loads carried" : "");
            if (problems.Count == 0) return text + "; no problems";
            int errors = problems.Count(p => p.Severity == LayoutCheck.Severity.Error);
            int warnings = problems.Count(p => p.Severity == LayoutCheck.Severity.Warning);
            int infos = problems.Count - errors - warnings;
            var parts = new List<string>();
            if (errors > 0) parts.Add($"{errors} error{(errors == 1 ? "" : "s")}");
            if (warnings > 0) parts.Add($"{warnings} warning{(warnings == 1 ? "" : "s")}");
            if (infos > 0) parts.Add($"{infos} info");
            return text + $"; {problems.Count} problem{(problems.Count == 1 ? "" : "s")} ({string.Join(", ", parts)})";
        }

        private static Dictionary<string, object> Row(ElementView e, bool full)
        {
            var row = new Dictionary<string, object> { ["name"] = e.Name, ["type"] = e.Type, ["content"] = e.Content };
            if (e.Items.Count != e.Content) row["items"] = e.Items.Count;
            if (e.LabelHides) row["hiddenByLabel"] = e.Items.Count;
            else
            {
                row["drawn"] = e.Items.Count(i => i.Shown);
                int inside = e.Items.Count(i => i.DrawnByContainer);
                if (inside > 0) row["inContainers"] = inside;
            }
            if (e.Plan != null)
            {
                var shown = e.Items.Where(i => i.Shown && i.Box != null).ToList();
                if (shown.Count > 0) row["top"] = R2(shown.Max(i => i.Box.Value.max.y) - e.Plan.Value.MaxY);
            }
            if (e.State.Values.Count > 0) row["view"] = Plain(e.State.Values);
            if (full && e.Items.Count > 0)
                row["at"] = e.Items.Take(ItemsShown).Select(i => (object)ItemLine(i)).ToList();
            return row;
        }

        /// <summary>One item as its view draws it, in one line: its name, its centre, then (when drawn) its heading, look,
        /// what it rides on and the parts fitted to it — or the item it is drawn in, or "not drawn".</summary>
        internal static string ItemLine(ItemView i)
        {
            if (i.Box == null) return i.DrawnByContainer ? $"{i.Name} (in {i.Container.Name})" : $"{i.Name} (not drawn)";
            string line = $"{i.Name} {Xyz(i.Box.Value.center)}";
            if (i.Heading != null) line += " heading " + Mathf.RoundToInt(i.Heading.Value) % 360 + "°";
            if (i.Look != null) line += " look " + i.Look;
            if (i.Carrier != null) line += " on " + i.Carrier;
            if (i.Fitted.Count > 0)
                line += " fitted " + string.Join(", ", i.Fitted.Take(5).Select(f => f.name)) + (i.Fitted.Count > 5 ? $" and {i.Fitted.Count - 5} more" : "");
            if (i.Container != null) line += $" (in {i.Container.Name})";
            return line;
        }

        private static Dictionary<string, object> Row(TeamView t, bool full)
        {
            var row = new Dictionary<string, object> { ["name"] = t.Name, ["type"] = "Team", ["travel"] = t.Travel };
            row["members"] = t.Members.Select(m =>
            {
                string line = $"{m.Name}: {m.State} at {Xz(m.At)}" + (m.View == null ? " (no member view)" : "") +
                              (m.Route != null ? $", travelling {m.Way}" : m.Node != null ? $", node {m.Node}" : "") +
                              (m.Task != null ? $", task {m.Task}" : "") +
                              (m.Carried.Count > 0 ? ", carrying " + string.Join(", ", m.Carried.Select(c => c.Name)) : "");
                if (!full || m.Values.Count == 0) return (object)line;
                return new Dictionary<string, object> { ["member"] = line, ["view"] = Plain(m.Values) };
            }).ToList();
            return row;
        }

        // a view's values as plain JSON: positions as [x, y, z] to the cm, numbers to the cm
        private static Dictionary<string, object> Plain(IEnumerable<KeyValuePair<string, object>> values)
        {
            var d = new Dictionary<string, object>();
            foreach (var kv in values)
                d[kv.Key] = kv.Value is Vector3 v ? new[] { R2(v.x), R2(v.y), R2(v.z) }
                          : kv.Value is float f ? R2(f)
                          : kv.Value is double x ? Math.Round(x, 3)
                          : kv.Value;
            return d;
        }
    }
}
