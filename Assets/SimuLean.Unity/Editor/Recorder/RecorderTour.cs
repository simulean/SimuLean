using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SimuLean.Serialization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// An automatic tour of a model as Recorder shots (<c>simulean_record_shot auto=tour</c>): an overview of the whole
    /// model, then its areas in the order of the material flow (<see cref="TourStages"/>: the longest path through the
    /// flow, a feeding branch shown just before it joins) — the stages split where they lie apart and grouped while they
    /// fit a workcell-sized footprint, each seen as an element shot of a sizeable element near its centre at the distance
    /// that fits the whole area; returns and sinks of empties join the area nearest them rather than leading one; a tiny
    /// area joins its neighbour —, an orbit of a focus element, and back to the overview; glides between the shots,
    /// captions naming each area by its main element or role. Built from the layout and the connections only (nothing
    /// runs); the shots are data, edited and checked like any.
    /// </summary>
    internal static class RecorderTour
    {
        public const float DefaultSeconds = 30f;
        /// <summary>A shorter tour has no time for an overview, an area, the orbit and the way back.</summary>
        public const float MinSeconds = 8f;
        /// <summary>An area is at most this wide or deep (m) when the model is large: about a workcell — a few stations —
        /// so that a station still fills a readable share of the picture.</summary>
        public const float AreaSpan = 15f;
        /// <summary>Areas are at least this wide (m): smaller models are toured stage by stage.</summary>
        public const float MinAreaSpan = 4f;
        /// <summary>An area shot lasts at least this (s): a glide in and a moment to read the caption.</summary>
        public const float MinAreaSeconds = 3f;
        /// <summary>The share of the tour's time of each part: overview, areas, orbit, way back.</summary>
        private const float OverviewShare = 0.14f, AreasShare = 0.5f, OrbitShare = 0.24f, BackShare = 0.12f;
        /// <summary>The camera angles: the overview from higher up, the areas and the orbit closer to eye level; all from the
        /// front-left of the line (the flow runs along +X and the fronts face −Z: an azimuth of 30° sees the fronts and the
        /// flow from left to right).</summary>
        private const float OverviewElevation = 40f, AreaElevation = 35f, OrbitElevation = 28f, Azimuth = 30f;
        /// <summary>The orbit turns at most this (°), and keeps its own context: the focus is framed this much wider.</summary>
        private const float OrbitDegrees = 90f, OrbitContext = 1.3f;
        /// <summary>Margin kept free on each side of the picture (as <c>simulean_capture</c> frames).</summary>
        private const float FrameMargin = 0.08f;
        /// <summary>An element shot is never closer than this (m).</summary>
        private const float MinDistance = 3f;

        /// <summary>The tour: its shots and what it is made of.</summary>
        public sealed class Plan
        {
            public readonly List<SimRecorder.Shot> Shots = new List<SimRecorder.Shot>();
            /// <summary>Each area shot and its elements, in flow order.</summary>
            public readonly List<(string shot, List<GameObject> elements)> Areas = new List<(string, List<GameObject>)>();
            public GameObject Focus;
            public string FocusWhy;
            /// <summary>The elements whose material inputs could not be read: the tour's order leaves them out.</summary>
            public List<string> UnknownInputs = new List<string>();

            /// <summary>The answer's note on <see cref="UnknownInputs"/> (null when there are none).</summary>
            public string UnknownNote
                => UnknownInputs.Count == 0 ? null
                   : $"material inputs of {UnknownInputs.Count} element{(UnknownInputs.Count == 1 ? "" : "s")} unknown (their wiring could " +
                     $"not be read; the tour's order leaves them out): {string.Join(", ", UnknownInputs.Take(10))}" +
                     (UnknownInputs.Count > 10 ? ", …" : "");

            /// <summary>"Overview → Area 1 (A, B) → … → Orbit Press → Overview end".</summary>
            public string Describe()
                => string.Join(" → ", Shots.Select(s =>
                {
                    var area = Areas.FirstOrDefault(a => a.shot == s.name);
                    if (area.elements != null) return $"{s.name} ({Names(area.elements)})";
                    if (s.framing == SimRecorder.ShotFraming.Orbit && s.target != null) return $"{s.name} {s.target.name}";
                    return s.name;
                }));
        }

        /// <summary>The tour of <paramref name="elements"/> (null = the active scene's elements) lasting
        /// <paramref name="seconds"/>, orbiting <paramref name="focus"/> (null = chosen: <see cref="ChooseFocus"/>), for a
        /// picture of <paramref name="aspect"/> and a vertical field of view <paramref name="fov"/>.</summary>
        public static Plan Build(float seconds, List<GameObject> elements, GameObject focus, float aspect, float fov)
        {
            if (seconds < MinSeconds)
                throw new ArgumentException($"seconds: a tour lasts at least {MinSeconds} s (an overview, an area, the orbit and the way back).");
            bool subset = elements != null && elements.Count > 0;
            var scene = SceneManager.GetActiveScene();
            elements = subset ? elements.Distinct().ToList()
                              : ModelLayout.Elements().Where(e => e.scene == scene).ToList();
            if (elements.Count == 0)
                throw new ArgumentException($"auto=tour: the scene '{scene.name}' has no model element to tour; build the model first or name objects=.");

            var plan = new Plan();
            var rank = TourStages(elements, out var side, out plan.UnknownInputs);
            var boxes = elements.ToDictionary(e => e, e => ModelLayout.BoundsOf(e) ?? new Bounds(e.transform.position, Vector3.zero));
            var degree = Degrees(elements);

            // the overview: the whole model (or the objects named), as simulean_capture frames it
            var content = subset ? ModelLayout.OfObjects(elements) : ModelLayout.OfModel(scene);
            if (content.IsEmpty) content = ModelLayout.OfObjects(elements);
            var overview = SimuLeanCommands.Frame(content, OverviewElevation, Azimuth, 0f, fov, aspect);

            // time: an overview, the areas, the orbit, the way back
            float tOverview = seconds * OverviewShare, tAreas = seconds * AreasShare, tOrbit = seconds * OrbitShare, tBack = seconds * BackShare;
            int maxAreas = Mathf.Max(1, Mathf.FloorToInt(tAreas / MinAreaSeconds));
            var areas = Areas(elements, rank, side, boxes, maxAreas);
            float tArea = tAreas / areas.Count;

            string title = scene.name;
            plan.Shots.Add(new SimRecorder.Shot
            {
                name = "Overview", framing = SimRecorder.ShotFraming.Fixed, position = overview.position,
                rotation = overview.rotation.eulerAngles, seconds = tOverview, title = title,
            });
            for (int i = 0; i < areas.Count; i++)
            {
                var area = areas[i];
                var box = Union(area.Select(e => boxes[e]));
                // a sizeable element of the flow near the area's centre: the shot follows it when the layout changes, and a
                // small one (a flat buffer, a return bin) would be a tiny target in a picture that fits the whole area
                float small = Mathf.Max(box.size.x, box.size.z) * 0.15f;
                var target = area.OrderBy(e => side.Contains(e)).ThenBy(e => Mathf.Max(boxes[e].size.x, boxes[e].size.z) < small)
                                 .ThenBy(e => Flat(boxes[e].center - box.center)).ThenBy(e => rank[e]).First();
                float lookHeight = box.center.y - target.transform.position.y;
                Vector3 look = target.transform.position + Vector3.up * lookHeight;
                float distance = Mathf.Max(MinDistance, Fit(look, AreaElevation, Azimuth, fov, aspect, Corners(area.Select(e => boxes[e]))));
                string name = $"Area {i + 1}";
                plan.Shots.Add(new SimRecorder.Shot
                {
                    name = name, framing = SimRecorder.ShotFraming.Element, target = target.transform, distance = distance,
                    elevation = AreaElevation, azimuth = Azimuth, lookHeight = lookHeight, orbitDegrees = 0f,
                    seconds = tArea, glide = true, glideSeconds = tArea * 0.5f, title = Caption(area, side, degree),
                    focus = string.Join(";", area.Select(e => e.name)),   // the HUD rings the area's elements
                });
                plan.Areas.Add((name, area));
            }

            // the orbit: around the focus, sweeping across the front view
            if (focus == null) focus = ChooseFocus(elements.Where(e => !side.Contains(e)).DefaultIfEmpty(elements[0]).ToList(), rank, boxes, out plan.FocusWhy);
            else plan.FocusWhy = "named";
            plan.Focus = focus;
            var fbox = boxes.TryGetValue(focus, out var fb) ? fb : ModelLayout.BoundsOf(focus) ?? new Bounds(focus.transform.position, Vector3.zero);
            float fLook = fbox.center.y - focus.transform.position.y;
            float orbitGlide = Mathf.Min(2.5f, tOrbit * 0.35f);
            float degrees = Mathf.Min(OrbitDegrees, (tOrbit - orbitGlide) * RecorderShotCheck.MaxTurnDegreesPerSecond * 0.6f);
            float fDistance = 0f;
            var fCorners = Corners(new[] { fbox });
            Vector3 fPoint = focus.transform.position + Vector3.up * fLook;
            for (int k = 0; k <= 4; k++)
                fDistance = Mathf.Max(fDistance, Fit(fPoint, OrbitElevation, Azimuth - degrees * 0.5f + degrees * k / 4f, fov, aspect, fCorners));
            plan.Shots.Add(new SimRecorder.Shot
            {
                name = "Orbit", framing = SimRecorder.ShotFraming.Orbit, target = focus.transform,
                distance = Mathf.Max(MinDistance, fDistance * OrbitContext), elevation = OrbitElevation, azimuth = Azimuth - degrees * 0.5f,
                orbitDegrees = degrees, lookHeight = fLook, seconds = tOrbit, glide = true, glideSeconds = orbitGlide, title = focus.name,
                focus = focus.name,
            });

            plan.Shots.Add(new SimRecorder.Shot
            {
                name = "Overview end", framing = SimRecorder.ShotFraming.Fixed, position = overview.position,
                rotation = overview.rotation.eulerAngles, seconds = tBack, glide = true, glideSeconds = 0f, title = title,
            });
            return plan;
        }

        /// <summary>Lengthens the glides the shot check finds too fast to the whole of their shot (in place, on the shots
        /// <paramref name="recorder"/> now holds); answers how many were lengthened.</summary>
        public static int Smooth(SimRecorder recorder, ViewCheck.Occluders occluders)
        {
            int lengthened = 0;
            for (int i = 1; i < recorder.shots.Count; i++)
            {
                var shot = recorder.shots[i];
                if (shot == null || !shot.glide || shot.glideSeconds <= 0f) continue;
                var c = new RecorderShotCheck.ShotCheck();
                RecorderShotCheck.Motion(recorder, i, 1f, occluders, c);
                if (c.Move <= RecorderShotCheck.MaxMoveDistancesPerSecond && c.Turn <= RecorderShotCheck.MaxTurnDegreesPerSecond) continue;
                if (shot.framing == SimRecorder.ShotFraming.Orbit)
                {
                    // the orbit keeps turning after its glide: give the glide more of the shot, not all of it
                    float more = Mathf.Min(Mathf.Max(0.1f, shot.seconds) * 0.6f, shot.glideSeconds * 1.6f);
                    if (more <= shot.glideSeconds + 1e-3f) continue;
                    shot.glideSeconds = more;
                }
                else shot.glideSeconds = 0f;   // the whole shot
                lengthened++;
            }
            return lengthened;
        }

        /// <summary>The areas: the flow's stages in order, each split into the groups that lie within a span of each other
        /// (one stage may stand in two places: the dock and the line's own feeder), consecutive groups merged while their
        /// footprint stays within the span (half the model, between <see cref="MinAreaSpan"/> and <see cref="AreaSpan"/>), the
        /// span widened until there are at most <paramref name="maxAreas"/>. An area smaller than <see cref="MinAreaSpan"/>
        /// joins its neighbour (a tiny target is not shot alone); the <paramref name="side"/> elements (returns, empties,
        /// what the flow does not reach) join the area of the element of the flow nearest them. Each area in flow order.</summary>
        private static List<List<GameObject>> Areas(List<GameObject> elements, Dictionary<GameObject, int> rank, HashSet<GameObject> side,
                                                    Dictionary<GameObject, Bounds> boxes, int maxAreas)
        {
            var main = elements.Where(e => !side.Contains(e)).ToList();
            if (main.Count == 0) main = elements;
            var all = Union(elements.Select(e => boxes[e]));
            float span = Mathf.Clamp(Mathf.Max(all.size.x, all.size.z) * 0.5f, MinAreaSpan, AreaSpan);
            List<List<GameObject>> areas;
            for (int attempt = 0; ; attempt++)
            {
                areas = new List<List<GameObject>>();
                var current = new List<GameObject>();
                foreach (var group in Groups(main, rank, boxes, span))
                {
                    var merged = current.Concat(group).ToList();
                    if (current.Count > 0 && Span(merged, boxes) > span)
                    {
                        areas.Add(current);
                        current = new List<GameObject>(group);
                    }
                    else current = merged;
                }
                if (current.Count > 0) areas.Add(current);
                if (areas.Count <= maxAreas || attempt > 40) break;
                span *= 1.4f;
            }
            // a tiny area joins the neighbour nearest it (the one before, else after)
            for (int i = 0; i < areas.Count && areas.Count > 1; i++)
            {
                if (Span(areas[i], boxes) >= MinAreaSpan) continue;
                int into = i == 0 ? 1 : i == areas.Count - 1 ? i - 1
                         : Gap(areas[i], areas[i - 1], boxes) <= Gap(areas[i], areas[i + 1], boxes) ? i - 1 : i + 1;
                if (into < i) areas[into].AddRange(areas[i]); else areas[into].InsertRange(0, areas[i]);
                areas.RemoveAt(i);
                i--;
            }
            if (main != elements)
                foreach (var e in elements.Where(side.Contains))
                {
                    var near = main.OrderBy(m => Flat(boxes[m].center - boxes[e].center)).First();
                    areas.First(a => a.Contains(near)).Add(e);
                }
            foreach (var a in areas)
            {
                var ordered = a.OrderBy(side.Contains).ThenBy(e => rank[e]).ThenBy(e => e.transform.position.x).ToList();
                a.Clear();
                a.AddRange(ordered);
            }
            return areas;
        }

        // the stages in order, each split into the groups that lie within the span (by +X, then +Z), one group at a time
        private static IEnumerable<List<GameObject>> Groups(List<GameObject> elements, Dictionary<GameObject, int> rank,
                                                            Dictionary<GameObject, Bounds> boxes, float span)
        {
            foreach (var stage in elements.GroupBy(e => rank[e]).OrderBy(g => g.Key))
            {
                var groups = new List<List<GameObject>>();
                foreach (var e in stage.OrderBy(e => e.transform.position.x).ThenBy(e => e.transform.position.z))
                {
                    var into = groups.FirstOrDefault(g => Span(g.Concat(new[] { e }).ToList(), boxes) <= span);
                    if (into != null) into.Add(e); else groups.Add(new List<GameObject> { e });
                }
                foreach (var g in groups.OrderBy(g => g.Min(e => e.transform.position.x))) yield return g;
            }
        }

        // the floor distance between two areas' footprints (0 when they touch or overlap)
        private static float Gap(List<GameObject> a, List<GameObject> b, Dictionary<GameObject, Bounds> boxes)
        {
            Bounds x = Union(a.Select(e => boxes[e])), y = Union(b.Select(e => boxes[e]));
            float dx = Mathf.Max(0f, Mathf.Max(x.min.x - y.max.x, y.min.x - x.max.x));
            float dz = Mathf.Max(0f, Mathf.Max(x.min.z - y.max.z, y.min.z - x.max.z));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        // ── the material flow ──────────────────────────────────────────────────

        /// <summary>The order of the tour: each element's stage along the material flow — the scene's forward connections
        /// (<see cref="ModelLayout.IsForwardFlow"/>) and the material the elements take from each other (a station's stock
        /// sources, a feeder's port), not the empties and returns going back — counted as late as the flow allows: a
        /// branch that feeds the line further on (a body source, the tote source of a picking station) stands just before
        /// the element it feeds, not at the start with the dock. <paramref name="side"/> = the elements that flow does not
        /// reach (returns, sinks of empties, what stands apart): they follow the area nearest them. Without any flow, the
        /// stages of <see cref="ModelLayout.FlowStages"/> (along +X) and no side elements.</summary>
        internal static Dictionary<GameObject, int> TourStages(List<GameObject> elements, out HashSet<GameObject> side)
            => TourStages(elements, out side, out _);

        /// <summary><see cref="TourStages(List{GameObject}, out HashSet{GameObject})"/>; <paramref name="unknown"/> = the
        /// elements whose material inputs could not be read (<see cref="MaterialInputs"/>, by <paramref name="registry"/>:
        /// null = the built-in extractors).</summary>
        internal static Dictionary<GameObject, int> TourStages(List<GameObject> elements, out HashSet<GameObject> side, out List<string> unknown,
                                                               ElementExtractorRegistry registry = null)
        {
            side = new HashSet<GameObject>();
            var inTour = new HashSet<GameObject>(elements);
            var next = new Dictionary<GameObject, List<GameObject>>();
            var incoming = new HashSet<GameObject>();
            var nodes = new List<GameObject>();
            var known = new HashSet<GameObject>();
            void Edge(GameObject a, GameObject b)
            {
                if (a == null || b == null || a == b) return;
                if (!next.TryGetValue(a, out var list)) next[a] = list = new List<GameObject>();
                if (!list.Contains(b)) list.Add(b);
                incoming.Add(b);
                if (known.Add(a)) nodes.Add(a);
                if (known.Add(b)) nodes.Add(b);
            }
            foreach (var c in SceneConnections.All())
                if (c.IsValid && ModelLayout.IsForwardFlow(c.Kind)) Edge(c.From.gameObject, c.To.gameObject);
            foreach (var (from, to) in MaterialInputs(registry ?? ElementExtractorRegistry.CreateDefault(), out unknown)) Edge(from, to);

            var asap = ModelLayout.LongestPaths(next, nodes, incoming, out var back, out var finished);
            if (!elements.Any(asap.ContainsKey)) return ModelLayout.FlowStages(elements);
            // as late as possible: an object's stage is one before the earliest of those it feeds (the walk's finishing
            // order has every object after those it leads to); an object feeding nothing keeps its own
            var late = new Dictionary<GameObject, int>();
            foreach (var n in finished)
            {
                var outs = next.TryGetValue(n, out var l) ? l.Where(m => !back.Contains((n, m)) && late.ContainsKey(m)).ToList() : null;
                late[n] = outs == null || outs.Count == 0 ? asap[n] : Math.Max(asap[n], outs.Min(m => late[m]) - 1);
            }
            var stage = new Dictionary<GameObject, int>();
            foreach (var e in elements)
            {
                if (late.TryGetValue(e, out int s)) stage[e] = s;
                else side.Add(e);
            }
            var reached = elements.Where(late.ContainsKey).ToList();
            foreach (var e in side)   // their own stage only orders them inside the area they join
                stage[e] = late[reached.OrderBy(m => Flat(m.transform.position - e.transform.position)).First()];
            return stage;
        }

        /// <summary>The material one element takes from another that the scene's connections do not show: what the
        /// extractors write as a stock input (a picking station's pick faces, an assembly station's material sources) or a
        /// port of the flow (a feeder's port input, a line supply's port output) — the model's own build path names them.
        /// Not the empties' port nor the returns: those go back. <paramref name="unknown"/> = the elements whose extractor
        /// failed on them (half set up): their material inputs are left out, the rest of the tour stands.</summary>
        private static List<(GameObject from, GameObject to)> MaterialInputs(ElementExtractorRegistry registry, out List<string> unknown)
        {
            unknown = new List<string>();
            var inputs = new List<(GameObject, GameObject)>();
            var all = UnityCompat.FindAll<SElement>().Where(e => e != null).ToList();
            var ids = new Dictionary<SElement, string>();
            var byId = new Dictionary<string, SElement>();
            for (int i = 0; i < all.Count; i++) { ids[all[i]] = "e" + i; byId["e" + i] = all[i]; }
            var found = new List<ConnectionConfig>();
            foreach (var e in all)
            {
                if (!registry.TryGetExtractor(e.GetType().Name, out var extractor)) continue;
                try { extractor.ExtractConnections(e, ids[e], found, ids); }
                catch (Exception) { unknown.Add(e.name); }
            }
            foreach (var c in found)
            {
                bool forward = c.ConnectionType == "StockInput" || c.ConnectionType == "PortInput"
                               || (c.ConnectionType == "PortOutput" && c.Port != SimuLean.Separator.PortEmpties);
                if (forward && byId.TryGetValue(c.SourceId ?? "", out var a) && byId.TryGetValue(c.TargetId ?? "", out var b))
                    inputs.Add((a.gameObject, b.gameObject));
            }
            return inputs;
        }

        /// <summary>Each element's connections of any kind (flow, lists, teams, downtimes…): where the model is busiest.</summary>
        private static Dictionary<GameObject, int> Degrees(List<GameObject> elements)
        {
            var degree = elements.ToDictionary(e => e, e => 0);
            foreach (var c in SceneConnections.All())
            {
                if (!c.IsValid) continue;
                if (degree.ContainsKey(c.From.gameObject)) degree[c.From.gameObject]++;
                if (c.To.gameObject != c.From.gameObject && degree.ContainsKey(c.To.gameObject)) degree[c.To.gameObject]++;
            }
            return degree;
        }

        // ── captions ───────────────────────────────────────────────────────────

        /// <summary>The place of a library module in an area's caption: the work done there before what stores, carries,
        /// buffers, brings or takes away items.</summary>
        private static int RoleRank(GameObject e)
        {
            var element = e.GetComponent<SElement>();
            string module = element != null ? element.GetType().GetCustomAttribute<SimuLeanElementAttribute>()?.Module : null;
            switch (module)
            {
                case SimuLeanModules.Processors: case SimuLeanModules.Assembly: case SimuLeanModules.Shipbuilding: case SimuLeanModules.Healthcare: return 0;
                case SimuLeanModules.Storage: return 1;
                case SimuLeanModules.Transport: return 2;
                case SimuLeanModules.Sources: return 4;
                case SimuLeanModules.Sinks: return 5;
                default: return 3;
            }
        }

        private static string DisplayName(GameObject e)
        {
            var element = e.GetComponent<SElement>();
            return element == null ? "Element" : element.GetType().GetCustomAttribute<SimuLeanElementAttribute>()?.DisplayName ?? element.GetType().Name;
        }

        /// <summary>An area's caption: its main element — of the kind that does the area's work (a station before a store,
        /// a vehicle, a buffer, a source or a sink), the kind with the most elements there, then the busiest — by name; a
        /// role when the area holds several of that kind ("Picking Station: PickA, PickB", "Multi-Server (4)") — plain
        /// characters, which every caption font draws.</summary>
        internal static string Caption(List<GameObject> area, HashSet<GameObject> side, Dictionary<GameObject, int> degree)
        {
            var main = area.Where(e => !side.Contains(e)).DefaultIfEmpty(area[0]).ToList();
            int role = main.Min(RoleRank);
            var kind = main.Where(e => RoleRank(e) == role).GroupBy(DisplayName)
                           .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Sum(e => degree.TryGetValue(e, out int d) ? d : 0))
                           .First().ToList();
            if (kind.Count == 1) return kind[0].name;
            return kind.Count <= 3 ? $"{DisplayName(kind[0])}: {string.Join(", ", kind.Select(e => e.name))}"
                                   : $"{DisplayName(kind[0])} ({kind.Count})";
        }

        /// <summary>The element the orbit circles: the one with the most connections of any kind (flow, lists, teams,
        /// downtimes…) — where the model is busiest —, ties going to the one furthest along the flow (the last station before
        /// the exit); elements with a body before those without.</summary>
        internal static GameObject ChooseFocus(List<GameObject> elements, Dictionary<GameObject, int> rank,
                                               Dictionary<GameObject, Bounds> boxes, out string why)
        {
            var degree = Degrees(elements);
            int maxRank = elements.Max(e => rank[e]);
            bool upstream = elements.Any(e => rank[e] < maxRank);
            // the exit itself (the last stage, when there is an earlier one) only when nothing else ties
            var focus = elements.OrderByDescending(e => boxes[e].size.sqrMagnitude > 1e-6f)
                                .ThenByDescending(e => degree[e])
                                .ThenBy(e => upstream && rank[e] == maxRank)
                                .ThenByDescending(e => rank[e]).First();
            int ties = elements.Count(e => degree[e] == degree[focus]);
            why = $"the most connections ({degree[focus]})" + (ties > 1 ? $", the furthest along the flow of the {ties} that have as many" : "");
            return focus;
        }

        // ── geometry ───────────────────────────────────────────────────────────

        /// <summary>The distance at which a camera looking at <paramref name="look"/> from <paramref name="elevation"/> /
        /// <paramref name="azimuth"/> holds every point in the picture with a margin (the look point stays at its centre).</summary>
        internal static float Fit(Vector3 look, float elevation, float azimuth, float fov, float aspect, IEnumerable<Vector3> points)
        {
            var rot = Quaternion.Euler(elevation, azimuth, 0f);
            Vector3 right = rot * Vector3.right, up = rot * Vector3.up, fwd = rot * Vector3.forward;
            float tanV = Mathf.Tan(Mathf.Deg2Rad * Mathf.Clamp(fov, 5f, 120f) * 0.5f) * (1f - FrameMargin);
            float tanH = tanV * Mathf.Max(0.1f, aspect);
            float d = 0.5f;
            foreach (var p in points)
            {
                Vector3 rel = p - look;
                float x = Vector3.Dot(rel, right), y = Vector3.Dot(rel, up), z = Vector3.Dot(rel, fwd);
                d = Mathf.Max(d, Mathf.Max(Mathf.Abs(x) / tanH - z, Mathf.Abs(y) / tanV - z, 0.5f - z));
            }
            return d;
        }

        private static IEnumerable<Vector3> Corners(IEnumerable<Bounds> boxes)
        {
            foreach (var b in boxes)
                for (int i = 0; i < 8; i++)
                    yield return new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
        }

        private static Bounds Union(IEnumerable<Bounds> boxes)
        {
            Bounds? all = null;
            foreach (var b in boxes) { if (all == null) all = b; else { var x = all.Value; x.Encapsulate(b); all = x; } }
            return all ?? new Bounds();
        }

        private static float Span(List<GameObject> area, Dictionary<GameObject, Bounds> boxes)
        {
            var b = Union(area.Select(e => boxes[e]));
            return Mathf.Max(b.size.x, b.size.z);
        }

        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).sqrMagnitude;

        /// <summary>An area's caption: its elements' names in flow order, the first and last when there are more than three.</summary>
        internal static string Names(List<GameObject> area)
            => area.Count <= 3 ? string.Join(", ", area.Select(e => e.name)) : $"{area[0].name} … {area[area.Count - 1].name} ({area.Count})";
    }
}
