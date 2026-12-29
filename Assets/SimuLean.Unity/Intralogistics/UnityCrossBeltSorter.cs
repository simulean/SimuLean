using System;
using System.Collections.Generic;
using SimuLean.Intralogistics;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>What carries the items round a sorter (its look only).</summary>
    public enum SorterCarrier
    {
        [Tooltip("A small belt across each carrier")]
        CrossBelt,
        [Tooltip("A tray that tips its item off at its outlet")]
        TiltTray,
        [Tooltip("Flat plates one next to another: a baggage carousel")]
        Plate
    }

    /// <summary>
    /// A cross-belt (or tilt-tray) sorter given by its size: one element of the scene, its ring lanes and chutes in the model
    /// (<c>CrossBeltSorterHandler</c> expands it; results are those of its parts, <c>Name_ChuteNN</c>…). Connect what feeds it into
    /// it; its Next Elements are its chutes' in order (the first is chute 1's, the same element may repeat, an empty entry leaves
    /// that chute with nowhere to go) and <see cref="rejectTo"/> the reject chute's.
    /// <para>Its deck, carriers and chutes are generated from the same settings (<see cref="Rebuild"/>), so what is drawn is what
    /// runs. Frame: the first straight along local +X from the origin, the loop to its left (+Z), the chutes outwards; two chutes
    /// at one position are one on each side. Items ride the ring at the carriers' speed and slide down the chutes; an outlet
    /// without a chute (length 0) hands them to the next element, which draws them from there.</para>
    /// </summary>
    [AddComponentMenu("SimuLean/Intralogistics/Cross-Belt Sorter")]
    [SimuLeanElement(SimuLeanModules.Transport, "Cross-Belt Sorter Loop", InLibrary = false, Pack = SimuLeanPacks.Intralogistics,
        Role = SimuLeanRoles.Queues, Icon = "Assets/SimuLean.Unity/Editor/Icons/RollerConveyor.png",
        Description = "A cross-belt sorter given by its size: a loop of carriers at one speed, its chutes by the item's route label and a reject chute")]
    public sealed class UnityCrossBeltSorter : SElement, ICompositeElement
    {
        [Header("Loop")]
        [Tooltip("The length of each of the two straights (m).")]
        [Min(0.1f)] public float straightLength = 16.1f;
        [Tooltip("The radius of the two half-turns, at the carriers' centres (m).")]
        [Min(0.1f)] public float curveRadius = 4f;
        [Tooltip("The distance wanted between two carriers (m); the loop holds a whole number of them, so the real one is the nearest that closes it.")]
        [Min(0.05f)] public float carrierPitch = 0.7f;
        [Tooltip("The carriers' speed (m per time unit).")]
        [Min(0.000001f)] public float speed = 1.5f;
        [Tooltip("A model time when a carrier is at the induction.")]
        public float phase;
        [Tooltip("Where items get on, along the loop from the start of the first straight (m).")]
        [Min(0f)] public float inductionPosition = 1.05f;

        [Header("Chutes")]
        [Tooltip("The chutes on each straight, when Chute Positions is empty.")]
        [Min(1)] public int chutesPerStraight = 11;
        [Tooltip("The first chute of each straight, from the start of that straight (m).")]
        [Min(0f)] public float firstChute = 2.45f;
        [Tooltip("The distance between two chutes (m).")]
        [Min(0.05f)] public float chuteSpacing = 1.2f;
        [Tooltip("The position of each chute along the loop, from the start of the first straight (m). Empty = Chutes Per Straight on each " +
                 "straight. Two at one position: one on each side of the loop.")]
        public List<float> chutePositions = new List<float>();
        [Tooltip("The chutes' names, in order (empty = <the sorter's name>_ChuteNN).")]
        public List<string> chuteNames = new List<string>();
        [Tooltip("The value of the route label for each chute, in order (empty = its number, from 1).")]
        public List<string> chuteRoutes = new List<string>();
        [Tooltip("What else an item must meet to go down each chute, in order (one alone = every chute's).")]
        [SimuLeanExpression("admission")]
        public List<string> chuteConditions = new List<string>();
        [Tooltip("The length of a chute (m): it holds the items that fit. 0 = no chutes: an item goes from its carrier straight into the " +
                 "next element, and goes round again when that one cannot take it.")]
        [Min(0f)] public float chuteLength = 3f;
        [Tooltip("The length of each chute, in order (m); 0 = no chute there. Empty, or past its end = Chute Length.")]
        public List<float> chuteLengths = new List<float>();
        [Tooltip("The items' speed down the chutes (m per time unit).")]
        [Min(0.000001f)] public float chuteSpeed = 1.2f;
        [Tooltip("The gap between two items standing on a chute (m).")]
        [Min(0f)] public float chuteGap = 0.05f;

        [Header("Reject chute")]
        [Tooltip("Where the reject chute's items go.")]
        public SElement rejectTo;
        [Tooltip("The reject chute's position along the loop (m); negative = 1 m before the end of the second straight.")]
        public float rejectPosition = -1f;
        [Tooltip("The reject chute's length (m); 0 = no chute: straight into Reject To.")]
        [Min(0f)] public float rejectLength = 3f;
        [Tooltip("The rounds an item makes before the reject chute takes it (its chute full each time it passed).")]
        [Min(1)] public int maxRounds = 3;

        [Header("Items")]
        [Tooltip("The item label with the chute it goes to.")]
        public string routeLabel = "route";
        [Tooltip("The item label with its length (m).")]
        public string lengthLabel = "length";
        [Tooltip("The length of an item without the length label (m).")]
        [Min(0.01f)] public float defaultItemLength = 0.6f;
        [Tooltip("The item label that is 1 on an item with no destination: the reject chute takes it.")]
        public string noDestinationLabel = "nodest";
        [Tooltip("The item label where the sorter counts the rounds.")]
        public string roundsLabel = "rounds";

        [Header("Look")]
        [Tooltip("What carries the items: a cross belt, a tray that tips at its outlet, or flat plates. It changes nothing in the run.")]
        public SorterCarrier carrier = SorterCarrier.CrossBelt;
        [Tooltip("The height of the carriers' belts (m).")]
        [Min(0.3f)] public float deckHeight = 1.5f;
        [Tooltip("The width of the carriers' belts, across the travel (m).")]
        [Min(0.1f)] public float beltWidth = 0.6f;
        [Tooltip("The height of the chutes' foot (m).")]
        [Min(0.1f)] public float chuteFootHeight = 0.7f;
        [Tooltip("The width of a chute (m); never wider than the room between two.")]
        [Min(0.1f)] public float chuteWidth = 1f;
        [Tooltip("The material of the frame, the legs and the chutes' sides (empty = the default).")]
        public Material frameMaterial;
        [Tooltip("The material of the carriers' belts and the track (empty = the default).")]
        public Material beltMaterial;
        [Tooltip("The material of the chutes' sheet (empty = the default).")]
        public Material chuteMaterial;

        [SerializeField, HideInInspector] private string bodyKey = "";   // what the body was built from

        /// <summary>The Next Elements are the chutes', by their place in the list.</summary>
        public override bool NextElementsArePorts => true;

        /// <inheritdoc/>
        public override bool SendsTo(SElement next) => base.SendsTo(next) || (next != null && rejectTo == next);

        // ── settings ────────────────────────────────────────────────────────

        /// <summary>Writes its settings into the element's (the extractor's).</summary>
        public void Fill(CrossBeltSorterSettings s)
        {
            s.StraightLength = straightLength.AsTyped();
            s.CurveRadius = curveRadius.AsTyped();
            s.CarrierPitch = carrierPitch.AsTyped();
            s.Speed = speed.AsTyped();
            s.Phase = phase.AsTyped();
            s.InductionPosition = inductionPosition.AsTyped();
            s.ChutesPerStraight = chutesPerStraight;
            s.FirstChute = firstChute.AsTyped();
            s.ChuteSpacing = chuteSpacing.AsTyped();
            s.ChutePositions = chutePositions != null && chutePositions.Count > 0 ? chutePositions.ConvertAll(x => x.AsTyped()).ToArray() : null;
            s.ChuteNames = Given(chuteNames);
            s.ChuteRoutes = Given(chuteRoutes);
            s.ChuteConditions = Given(chuteConditions);
            s.ChuteLength = chuteLength.AsTyped();
            s.ChuteLengths = chuteLengths != null && chuteLengths.Count > 0 ? chuteLengths.ConvertAll(x => x.AsTyped()).ToArray() : null;
            s.ChuteSpeed = chuteSpeed.AsTyped();
            s.ChuteGap = chuteGap.AsTyped();
            s.RejectPosition = rejectPosition < 0f ? (double?)null : rejectPosition.AsTyped();
            s.RejectLength = rejectLength.AsTyped();
            s.MaxRounds = maxRounds;
            s.DefaultItemLength = defaultItemLength.AsTyped();
            s.RouteLabel = routeLabel;
            s.LengthLabel = lengthLabel;
            s.NoDestinationLabel = noDestinationLabel;
            s.RoundsLabel = roundsLabel;
        }

        private static List<string> Given(List<string> list) => list != null && list.Exists(x => !string.IsNullOrWhiteSpace(x)) ? new List<string>(list) : null;

        /// <summary>The sorter as it is built; fails with a <see cref="FormatException"/> naming it when it cannot be.</summary>
        public CrossBeltSorterSpec Spec()
        {
            var s = new CrossBeltSorterSettings();
            Fill(s);
            return s.ToSpec(name);
        }

        // ── geometry (local frame) ──────────────────────────────────────────

        private SorterLoop Loop => new SorterLoop(straightLength, curveRadius);

        // the top of the rails, and of the chutes: a tray stands above them to tip over them
        private float RailHeight => deckHeight - (carrier == SorterCarrier.TiltTray ? CrossBeltSorterMesh.TrayRise : 0f);

        // the drawn length of a way out (the last one is the reject chute's)
        private static float LengthOf(CrossBeltSorterSpec spec, int k)
            => (float)(k < spec.Chutes.Count ? spec.Chutes[k].Length ?? spec.ChuteLength : spec.RejectLength);

        // a chute as drawn: from the edge of the deck down to its foot; `inside` = into the loop
        private void ChuteEnds(float at, bool inside, float length, out Vector3 top, out Vector3 foot)
        {
            Vector3 p = Loop.At(at, out Vector3 dir), side = SorterLoop.Outwards(dir) * (inside ? -1f : 1f);
            float drop = Mathf.Clamp(RailHeight - chuteFootHeight, 0f, length * 0.7f);
            top = p + side * (beltWidth / 2f + CrossBeltSorterMesh.RailOffset) + Vector3.up * RailHeight;
            foot = top + side * Mathf.Sqrt(length * length - drop * drop) - Vector3.up * drop;
        }

        // the outlets of a sorter: their positions along the loop from the start of the first straight, the second of two at one
        // position on the inside
        private static List<(float at, bool inside)> Outlets(CrossBeltSorterSpec spec, double induction)
        {
            var list = new List<(float, bool)>();
            var all = spec.Chutes.ConvertAll(c => c.Position);
            all.Add(spec.RejectPosition);
            for (int k = 0; k < all.Count; k++)
            {
                bool shared = false;
                for (int j = 0; j < k; j++) shared |= Math.Abs(all[j] - all[k]) <= 1e-6;
                list.Add(((float)((all[k] + induction) % spec.RingLength), shared));
            }
            return list;
        }

        /// <summary>Where each outlet lets its items go in the scene, as drawn: the foot of its chute, or the edge of the deck
        /// without one; the last one is the reject's. Null when the sorter cannot be built.</summary>
        public List<Vector3> OutletsWorld()
        {
            CrossBeltSorterSpec spec;
            try { spec = Spec(); }
            catch (FormatException) { return null; }
            var outlets = Outlets(spec, inductionPosition.AsTyped());
            var list = new List<Vector3>();
            for (int k = 0; k < outlets.Count; k++)
            {
                ChuteEnds(outlets[k].at, outlets[k].inside, LengthOf(spec, k), out _, out Vector3 foot);
                list.Add(transform.TransformPoint(foot));
            }
            return list;
        }

        /// <summary>The point of the loop, in the scene, where the items get on.</summary>
        public Vector3 InfeedWorld() => transform.TransformPoint(Loop.At(inductionPosition, out _) + Vector3.up * RailHeight);

        /// <summary>The names of the engine elements it becomes (its ring's lanes and its chutes): what expressions and metrics
        /// may name; none when it cannot be built.</summary>
        public IEnumerable<string> PartNames()
        {
            try
            {
                var layout = CrossBeltSorter.AddTo(new SimulationConfig(), Spec());
                var names = new List<string>(layout.Ring);
                foreach (var exit in layout.Exits) if (exit.Chute != null) names.Add(exit.Chute);
                return names;
            }
            catch (FormatException) { return Array.Empty<string>(); }
        }

        // ── body ────────────────────────────────────────────────────────────

        private const string BodyName = "Body", DeckName = "Deck", CarriersName = "Carriers", ChutesName = "Chutes", TrayName = "Tray";

        /// <summary>Builds the deck, the carriers and the chutes from the settings (editor and tests; never in a run). A sorter that
        /// cannot be built keeps the body it had. Visual only.</summary>
        [ContextMenu("Rebuild")]
        public void Rebuild()
        {
            CrossBeltSorterSpec spec;
            try { spec = Spec(); }
            catch (FormatException e) { Debug.LogWarning("[SimuLean] " + e.Message + " Its look is not rebuilt.", this); return; }
            bodyKey = BodyKey();
            var body = Child(transform, BodyName);

            Material frame = frameMaterial != null ? frameMaterial : DefaultMaterial(0), belt = beltMaterial != null ? beltMaterial : DefaultMaterial(1),
                     sheet = chuteMaterial != null ? chuteMaterial : DefaultMaterial(2);
            Look(Child(body, DeckName), CrossBeltSorterMesh.Deck(Loop, RailHeight, beltWidth), frame, belt);

            var carriers = Child(body, CarriersName);
            float pitch = (float)spec.CarrierPitch;
            bool tilts = carrier == SorterCarrier.TiltTray;
            Mesh each = tilts ? CrossBeltSorterMesh.TrayTrolley(pitch, beltWidth)
                      : carrier == SorterCarrier.Plate ? CrossBeltSorterMesh.Plate(pitch, beltWidth) : CrossBeltSorterMesh.Carrier(pitch, beltWidth);
            Mesh tray = tilts ? CrossBeltSorterMesh.Tray(pitch, beltWidth) : null;
            int n = (int)Math.Round(spec.RingLength / spec.CarrierPitch);
            for (int i = 0; i < n; i++)
            {
                var t = Child(carriers, $"Carrier {i + 1:00}", i);
                Look(t, each, frame, belt);
                if (tilts) Look(Child(t, TrayName, 0), tray, frame, belt);
                Leave(t, tilts ? 1 : 0);
            }
            Leave(carriers, n);
            PoseCarriers(carriers, inductionPosition);

            var chutes = Child(body, ChutesName);
            var outlets = Outlets(spec, inductionPosition.AsTyped());
            float width = chuteWidth;
            for (int i = 0; i < outlets.Count; i++)
                for (int j = 0; j < i; j++)
                    if (outlets[i].inside == outlets[j].inside)
                        width = Mathf.Min(width, Mathf.Max(0.2f, Mathf.Abs(outlets[i].at - outlets[j].at) - 0.05f));
            var slides = new Dictionary<float, Mesh>();   // one mesh for the chutes of one length
            for (int k = 0; k < outlets.Count; k++)
            {
                bool last = k == outlets.Count - 1;
                float length = LengthOf(spec, k);
                var t = Child(chutes, last ? "Reject" : $"Chute {k + 1:00}", k);
                if (length <= 0f) { Look(t, null, frame, sheet); continue; }   // kept, empty: a chute is known by its place in the list
                ChuteEnds(outlets[k].at, outlets[k].inside, length, out Vector3 top, out Vector3 foot);
                Vector3 run = foot - top;
                run.y = 0f;
                t.localPosition = new Vector3(top.x, 0f, top.z);
                t.localRotation = Quaternion.LookRotation(run, Vector3.up);
                if (!slides.TryGetValue(length, out Mesh slide)) slides[length] = slide = CrossBeltSorterMesh.Chute(width, RailHeight, foot.y, run.magnitude);
                Look(t, slide, frame, sheet);
            }
            Leave(chutes, outlets.Count);
        }

        // the child it had (by its place among the generated ones, else by its name), or a new one: a prefab instance does not
        // let its objects be destroyed and made again
        private static Transform Child(Transform parent, string childName, int place = -1)
        {
            var t = place < 0 ? parent.Find(childName) : place < parent.childCount ? parent.GetChild(place) : null;
            if (t == null)
            {
                t = new GameObject(childName).transform;
                t.SetParent(parent, false);
            }
            if (t.name != childName) t.name = childName;
            if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
            return t;
        }

        // only the first `count` children stay; the ones a prefab instance keeps are switched off
        private static void Leave(Transform parent, int count)
        {
            for (int i = parent.childCount - 1; i >= count; i--)
            {
                var go = parent.GetChild(i).gameObject;
#if UNITY_EDITOR
                if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(go) && !UnityEditor.PrefabUtility.IsAddedGameObjectOverride(go)) { go.SetActive(false); continue; }
#endif
                UnityCompat.DestroyObject(go);
            }
        }

        // how many of the generated children are in use (the ones switched off come last)
        private static int InUse(Transform parent)
        {
            int n = parent.childCount;
            while (n > 0 && !parent.GetChild(n - 1).gameObject.activeSelf) n--;
            return n;
        }

        private static void Look(Transform t, Mesh mesh, Material a, Material b)
        {
            if (!t.TryGetComponent(out MeshFilter filter)) filter = t.gameObject.AddComponent<MeshFilter>();
            if (!t.TryGetComponent(out MeshRenderer look)) look = t.gameObject.AddComponent<MeshRenderer>();
            filter.sharedMesh = mesh;
            look.sharedMaterials = new[] { a, b };
        }

        private static readonly Material[] defaults = new Material[3];

        private static Material DefaultMaterial(int i)
        {
            if (defaults[i] != null) return defaults[i];
            return defaults[i] = i == 0 ? RollerConveyorMesh.CreateMaterial("SorterFrame(default)", new Color(0.16f, 0.20f, 0.26f), 0.15f, 0.45f)
                               : i == 1 ? RollerConveyorMesh.CreateMaterial("SorterBelt(default)", new Color(0.07f, 0.07f, 0.08f), 0f, 0.25f)
                                        : RollerConveyorMesh.CreateMaterial("SorterChute(default)", new Color(0.70f, 0.72f, 0.75f), 0.7f, 0.55f);
        }

        private string BodyKey()
        {
            var sb = new System.Text.StringBuilder();
            foreach (float x in new[] { straightLength, curveRadius, carrierPitch, inductionPosition, chutesPerStraight, firstChute, chuteSpacing, chuteLength,
                                        rejectPosition, rejectLength, deckHeight, beltWidth, chuteFootHeight, chuteWidth })
                sb.Append(x.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)).Append('/');
            if (chutePositions != null) foreach (float x in chutePositions) sb.Append(x.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
            // only when set: a scene saved without them is not built again as it opens
            if (carrier != SorterCarrier.CrossBelt) sb.Append(carrier);
            if (chuteLengths != null && chuteLengths.Count > 0) sb.Append('/');
            if (chuteLengths != null) foreach (float x in chuteLengths) sb.Append(x.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
            foreach (var m in new[] { frameMaterial, beltMaterial, chuteMaterial }) sb.Append('|').Append(m != null ? m.name : "");
            return sb.ToString();
        }

        /// <summary>Builds the body again when what it is built from changed (<see cref="Rebuild"/>).</summary>
        public void RebuildIfChanged()
        {
            var deck = transform.Find(BodyName + "/" + DeckName);
            // a prefab made of it keeps the objects without their generated meshes
            if (deck == null || !deck.TryGetComponent(out MeshFilter mesh) || mesh.sharedMesh == null || BodyKey() != bodyKey) Rebuild();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this == null || Application.isPlaying || UnityEditor.EditorUtility.IsPersistent(this)) return;
                RebuildIfChanged();   // only then: a scene opening must not modify it
            };
        }
#endif

        // the carriers at even steps round the loop, the first one `at` metres along it; their belts at the deck height
        private void PoseCarriers(Transform carriers, float at)
        {
            var loop = Loop;
            int n = InUse(carriers);
            for (int i = 0; i < n; i++)
            {
                Vector3 p = loop.At(at + loop.Length * i / n, out Vector3 dir);
                var t = carriers.GetChild(i);
                t.localPosition = p + Vector3.up * deckHeight;
                t.localRotation = Quaternion.LookRotation(dir, Vector3.up);
                if (carrier == SorterCarrier.TiltTray && t.childCount > 0) Tip(t.GetChild(0), loop, at + loop.Length * i / n);
            }
        }

        // ── tipping trays ───────────────────────────────────────────────────

        /// <summary>How far a tray tips at its outlet (degrees), and the travel over which it does and is level again (m).</summary>
        private const float TipAngle = 32f, TipOver = 0.35f, TipHeld = 0.9f, TipEnd = 1.8f;

        // a tray that let its item go: where it was then, how far it has travelled since, and to which side
        private struct Tipped { public float At, Travelled; public bool Inside; }

        private readonly List<Tipped> tipped = new List<Tipped>();

        /// <summary>The angle of a tray that let its item go <paramref name="travelled"/> metres ago (degrees).</summary>
        internal static float TipAngleAt(float travelled)
            => travelled < 0f || travelled >= TipEnd ? 0f
             : TipAngle * (travelled < TipOver ? Mathf.SmoothStep(0f, 1f, travelled / TipOver)
                         : travelled < TipHeld ? 1f : Mathf.SmoothStep(1f, 0f, (travelled - TipHeld) / (TipEnd - TipHeld)));

        // the tray of the carrier at `s` along the loop, tipped when it let its item go a moment ago
        private void Tip(Transform tray, SorterLoop loop, float s)
        {
            float angle = 0f;
            foreach (var d in tipped)
            {
                float apart = Mathf.Repeat(s - d.At - d.Travelled + loop.Length / 2f, loop.Length) - loop.Length / 2f;
                if (Mathf.Abs(apart) < carrierPitch * 0.4f) angle = TipAngleAt(d.Travelled) * (d.Inside ? 1f : -1f);
            }
            tray.localRotation = Quaternion.Euler(0f, 0f, angle);
            // it rises as it tips, so that its low side goes over the rail
            tray.localPosition = Vector3.up * (Mathf.Abs(Mathf.Sin(angle * Mathf.Deg2Rad)) * beltWidth * 0.2f);
        }

        // the items that leave the ring at the end of `lane` tip their tray: every one but those that go on to the next lane
        private void WatchOutlets(LengthLimitedQueue lane, Element next, float at, List<(SElement to, Element chute, bool inside)> ways)
        {
            Item leaving = null;
            lane.ItemExited += (e, item) => leaving = item;
            if (!(lane.GetOutput() is GeneralLink link)) return;
            foreach (Element output in link.Outputs)
                output.ItemEntered += (e, item) =>
                {
                    if (item != leaving) return;
                    leaving = null;
                    if (e == next) return;
                    var way = ways.Find(w => w.chute == e || (w.to != null && (w.to.GetElement() == e || (w.to is ICompositeElement parts && parts.HasPart(e)))));
                    // it let go between two frames: the next one adds the whole time since the last
                    double early = double.IsNaN(drawnAt) ? 0 : (lane.GetSimClock().GetSimulationTime() - drawnAt) * lane.Speed;
                    tipped.Add(new Tipped { At = at, Travelled = -(float)early, Inside = way.inside });
                };
        }

        // ── run ─────────────────────────────────────────────────────────────

        private readonly Dictionary<string, SorterPartView> parts = new Dictionary<string, SorterPartView>(StringComparer.Ordinal);
        private readonly List<SorterPartView> outlets = new List<SorterPartView>();   // the chutes in order, the reject chute last
        private LengthLimitedQueue ring;   // the lane at the induction: the carriers' speed and phase
        private Transform carriersRoot;
        private double drawnAt = double.NaN;   // the clock's time at the last step

        /// <inheritdoc/>
        public IVElement PartView(string partName)
        {
            if (!parts.TryGetValue(partName, out var view)) parts[partName] = view = new SorterPartView();
            return view;
        }

        /// <inheritdoc/>
        public void BindParts(ElementConfig config, Func<string, Element> part)
        {
            var settings = config.SettingsAs<CrossBeltSorterSettings>();
            var spec = settings.ToSpec(config.Name);
            var layout = CrossBeltSorter.AddTo(new SimulationConfig(), spec);
            double scale = Loop.Length / spec.RingLength;   // an experiment may run another size: its parts spread over the drawn loop
            void Bind(string partName, bool onRing, Func<float, (Vector3, Quaternion)> pose)
            {
                var view = (SorterPartView)PartView(partName);
                view.Bind((LengthLimitedQueue)part(partName), onRing, share =>
                {
                    var (p, r) = pose(share);
                    return (transform.TransformPoint(p), transform.rotation * r);
                });
            }
            double from = settings.InductionPosition;
            var ends = new Dictionary<string, float>(StringComparer.Ordinal);   // where each lane ends, along the drawn loop
            foreach (string lane in layout.Ring)
            {
                double start = from, length = ((LengthLimitedQueue)part(lane)).LaneLengths[0];
                Bind(lane, true, share =>
                {
                    Vector3 p = Loop.At((float)((start + length * share) * scale), out Vector3 dir);
                    return (p + Vector3.up * deckHeight, Quaternion.LookRotation(dir, Vector3.up));
                });
                from += length;
                ends[lane] = (float)(from * scale);
            }
            outlets.Clear();
            var at = Outlets(spec, settings.InductionPosition);
            for (int k = 0; k < at.Count; k++)
            {
                string partName = layout.Exits[k].Chute;
                if (partName == null) { outlets.Add(null); continue; }
                ChuteEnds((float)(at[k].at * scale), at[k].inside, LengthOf(spec, k), out Vector3 top, out Vector3 foot);
                var along = Quaternion.LookRotation(foot - top, Vector3.up);
                Bind(partName, false, share => (Vector3.Lerp(top, foot, share), along));
                outlets.Add((SorterPartView)PartView(partName));
            }
            tipped.Clear();
            drawnAt = double.NaN;
            if (carrier == SorterCarrier.TiltTray)
                for (int i = 0; i < layout.Ring.Count; i++)
                {
                    string lane = layout.Ring[i];
                    var ways = new List<(SElement, Element, bool)>();
                    for (int k = 0; k < layout.Exits.Count; k++)
                        if (layout.Exits[k].Lane == lane)
                            ways.Add((layout.Exits[k] == layout.Reject ? rejectTo : nextElements != null && k < nextElements.Count ? nextElements[k] : null, outlets[k]?.Lane, at[k].inside));
                    if (ways.Count > 0) WatchOutlets((LengthLimitedQueue)part(lane), part(layout.Ring[(i + 1) % layout.Ring.Count]), ends[lane], ways);
                }
            ring = (LengthLimitedQueue)part(layout.Induction);
            var body = transform.Find(BodyName);
            carriersRoot = body != null ? body.Find(CarriersName) : null;
        }

        /// <inheritdoc/>
        public Element PartAt(GameObject go)
        {
            for (var t = go != null ? go.transform : null; t != null && t != transform; t = t.parent)
                if (t.parent != null && t.parent.name == ChutesName)
                {
                    // the last one drawn is the reject chute; the run may have another number of chutes than the scene
                    int k = t.GetSiblingIndex(), rejectAt = outlets.Count - 1;
                    if (k == InUse(t.parent) - 1) k = rejectAt; else if (k >= rejectAt) return null;
                    return k >= 0 ? outlets[k]?.Lane : null;
                }
            return go == gameObject ? ring : null;   // the sorter chosen as a whole: the lane where its items get on
        }

        /// <inheritdoc/>
        public IEnumerable<Element> Parts
        {
            get { foreach (var view in parts.Values) if (view.Lane != null) yield return view.Lane; }
        }

        /// <inheritdoc/>
        public bool HasPart(Element element)
        {
            if (element != null)
                foreach (var view in parts.Values) if (view.Lane == element) return true;
            return false;
        }

        private void LateUpdate()
        {
            if (ring != null) Step();
        }

        /// <summary>Draws the carriers and the items for the clock's time. The carriers stand while the ring is stopped.</summary>
        public void Step()
        {
            if (ring == null) return;
            foreach (var view in parts.Values) view.Place();
            int carriers = carriersRoot != null ? InUse(carriersRoot) : 0;
            double now = ring.GetSimClock().GetSimulationTime(), since = double.IsNaN(drawnAt) ? 0 : now - drawnAt;
            drawnAt = now;
            if (carriers == 0 || ring.IsWorkPaused) return;
            for (int i = tipped.Count - 1; i >= 0; i--)
            {
                var d = tipped[i];
                d.Travelled += (float)(since * ring.Speed);
                if (d.Travelled >= TipEnd || since < 0) tipped.RemoveAt(i); else tipped[i] = d;
            }
            double moved = CarrierShift(now, ring.Speed, ring.EntryPitch, ring.EntryPhase);
            PoseCarriers(carriersRoot, inductionPosition + (float)(moved / ring.EntryPitch) * Loop.Length / carriers);
        }

        /// <summary>How far the carriers are past the places they have at <paramref name="phase"/>, in [0, pitch): they are one
        /// pitch apart, so a whole pitch looks the same.</summary>
        public static double CarrierShift(double time, double speed, double pitch, double phase)
        {
            if (!(pitch > 0)) return 0;
            double d = speed * (time - phase) % pitch;
            if (d < 0) d += pitch;
            if (pitch - d < 1e-9 * pitch) d = 0;   // a carrier at the induction, within rounding
            return d;
        }

        /// <inheritdoc/>
        public override void ClearViews()
        {
            foreach (var view in parts.Values) view.Clear();
            parts.Clear();
            outlets.Clear();
            tipped.Clear();
            ring = null;
        }
    }
}
