using System.Collections.Generic;
using SimuLean.Results.Charts;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>One port of a <see cref="UnityTransfer"/>: the conveyor connected there, whether items leave by it, the
    /// heading of travel through it in the module's frame and its lane's width.</summary>
    [System.Serializable]
    public class TransferPort
    {
        [Tooltip("The element connected at this port: a feeder (this module in its Next Elements) or a next element.")]
        public SElement element;
        [Tooltip("Items leave by this port (else they come in by it).")]
        public bool output;
        [Tooltip("The heading of travel through the port (degrees, module frame): 0 along the through run (+X), 90 towards " +
                 "the right of it (−Z), −90 towards the left, 45 an angled outlet to the right…")]
        [Range(-180f, 180f)] public float heading;
        [Tooltip("The width of the lane at this port (m).")]
        [Min(0.1f)] public float width = UnityTransfer.ToteWidth;
    }

    /// <summary>How a <see cref="UnityTransfer"/> draws an item that lifts for a side move (view only).</summary>
    public enum TransferItemTurn
    {
        /// <summary>The item turns smoothly to the output's heading over the lift and the out-leg, so it reaches the lane
        /// already aligned with it.</summary>
        Rotate,
        /// <summary>The item keeps its heading across the module (a pop-up's side move); the next lane turns it.</summary>
        KeepHeading,
    }

    /// <summary>
    /// Unity component of a <see cref="Transfer"/>: a conveyor junction module (a pop-up transfer, a corner, an angled
    /// merge) of <see cref="moduleLength"/> × <see cref="moduleWidth"/>, its ports (<see cref="ports"/>) on its edges. The
    /// extractor derives each port's leg (its edge to the centre) and heading from the module, so the time of a pair follows
    /// the drawn module; the input order is the order of the input ports (the build reads it, not the order connections
    /// were made). A connection with no port gets one from where the element stands. The body is generated from the ports
    /// (<see cref="RebuildBody"/>: a roller bed, chain strips that lift for a side move, a short inlet for an angled port) or,
    /// where the ports match the kit's 0.56 m pop-up exactly, the kit's model. Items are drawn by <see cref="TransferView"/>
    /// edge → centre → edge, a lifted item turning to its output's heading (<see cref="itemTurn"/>). Frame: the through run along local +X, up +Y, right −Z.
    /// </summary>
    [SimuLeanElement(SimuLeanModules.Buffers, "Transfer",
        Description = "A conveyor junction module: several inputs and outputs, one item at a time, the time set by the pair of ports " +
                      "(through, sideways with a lift, an angled merge)", Order = 6, Icon = "ConveyorKit/ConveyorKit_PopUpTransfer.fbx")]
    public class UnityTransfer : SElement, IVElement, IItemEnds, IElementInspectorContributor
    {
        /// <summary>The kit's tote lane width and module length (m): the default pop-up.</summary>
        public const float ToteWidth = 0.56f, KitModuleLength = 0.80f;
        /// <summary>The kit's roller top (m).</summary>
        public const float KitBedHeight = 0.85f;
        /// <summary>The kit's pop-up model ids (side ports on the right, on the left).</summary>
        public const string KitPopUp = "ConveyorKit/ConveyorKit_PopUpTransfer.fbx", KitPopUpLeft = "ConveyorKit/ConveyorKit_PopUpTransfer_Left.fbx";
        /// <summary>The lift height of the chain strips (m).</summary>
        public const float LiftHeight = 0.02f;

        [Tooltip("Speed along the legs (m per time unit).")]
        [Min(0.000001f)] public float speed = 1f;
        [Tooltip("The lift's time, drawn when an item's heading changes by Lift Angle or more.")]
        public RandomProcessConfig liftTime = new RandomProcessConfig { constantValue = Transfer.DefaultLiftTime };
        [Tooltip("The heading change from which an item lifts (degrees): 60 lifts a 90° side move, not a 45° merge.")]
        [Range(0f, 180f)] public float liftAngle = (float)Transfer.DefaultLiftAngle;

        [Header("Module")]
        [Tooltip("The module's length along its through run (m).")]
        [Min(0.1f)] public float moduleLength = KitModuleLength;
        [Tooltip("The module's width across its through run (m): the through lane's.")]
        [Min(0.1f)] public float moduleWidth = ToteWidth;
        [Tooltip("The height of the conveying surface (m).")]
        [Min(0.05f)] public float bedHeight = KitBedHeight;
        [Tooltip("Its ports: the conveyors connected on its edges, in or out, with their heading and width. The input ports' " +
                 "order is the module's input order.")]
        public List<TransferPort> ports = new List<TransferPort>();
        [Tooltip("Show the kit's pop-up model when the ports match it exactly (0.80 × 0.56 m, every side port on one side). " +
                 "Off: always generated.")]
        public bool useKitModel = true;

        [Header("View")]
        [Tooltip("How an item that lifts for a side move is drawn. Rotate: it turns smoothly to the output's heading over the " +
                 "lift and the out-leg, reaching the next lane aligned with it. Keep Heading: it keeps its heading across the " +
                 "module and the next lane turns it. Straight-through items never turn. View only: no effect on the model.")]
        public TransferItemTurn itemTurn = TransferItemTurn.Rotate;

        [SerializeField, HideInInspector] private string bodyKey = "";   // what the body was built from

        private Transfer theTransfer;
        [System.NonSerialized] private TransferView view;

        /// <summary>The wrapped engine element (null outside a run).</summary>
        public Transfer Engine => theTransfer;

        // ── geometry (module frame) ─────────────────────────────────────────

        /// <summary>The unit direction of a heading in the module frame (0 = +X, 90 = −Z).</summary>
        public static Vector3 Direction(float heading) => Quaternion.Euler(0f, heading, 0f) * Vector3.right;

        /// <summary>The distance from the centre to the module's edge along <paramref name="heading"/> (m).</summary>
        public float Leg(float heading) => Leg(moduleLength, moduleWidth, heading);

        /// <summary>The distance from the centre to the edge along <paramref name="heading"/> of a module of
        /// <paramref name="length"/> × <paramref name="width"/> (m): what a joint plans a module with before it exists.</summary>
        public static float Leg(float length, float width, float heading)
        {
            Vector3 d = Direction(heading);
            float c = Mathf.Abs(d.x), s = Mathf.Abs(d.z);
            float a = c > 1e-4f ? length / 2f / c : float.PositiveInfinity;
            float b = s > 1e-4f ? width / 2f / s : float.PositiveInfinity;
            return Mathf.Min(a, b);
        }

        /// <summary>A port's edge point in the module frame, at the bed height: an input's behind the centre, an output's ahead.</summary>
        public Vector3 EdgeLocal(TransferPort port)
        {
            Vector3 d = Direction(port.heading) * Leg(port.heading);
            return (port.output ? d : -d) + Vector3.up * bedHeight;
        }

        /// <summary>A port's edge point in world space (where its lane's end meets the module).</summary>
        public Vector3 Socket(TransferPort port) => transform.TransformPoint(EdgeLocal(port));

        /// <summary>The module's centre at the bed height, world space.</summary>
        public Vector3 CentreWorld => transform.TransformPoint(Vector3.up * bedHeight);

        // ── ports resolved against the connections ──────────────────────────

        /// <summary>The input ports in input order: the listed ones whose element feeds this module, then a port for every other
        /// feeder (heading from where it stands).</summary>
        public List<TransferPort> InputPorts()
        {
            var feeders = new List<SElement>();
            foreach (SElement se in UnityCompat.FindAll<SElement>(true))
                if (se != null && se != this && se.nextElements != null && se.nextElements.Contains(this)) feeders.Add(se);
            return InputPorts(feeders);
        }

        /// <summary>The input ports in input order for the given feeders.</summary>
        public List<TransferPort> InputPorts(IEnumerable<SElement> feeders)
        {
            var result = new List<TransferPort>();
            var all = new List<SElement>(feeders);
            if (ports != null)
                foreach (var p in ports)
                    if (p != null && !p.output && p.element != null && all.Contains(p.element) && result.Find(r => r.element == p.element) == null) result.Add(p);
            foreach (var f in all)
                if (result.Find(r => r.element == f) == null) result.Add(Derived(f, false));
            return result;
        }

        /// <summary>The output ports in connection order (<see cref="SElement.nextElements"/>), a port derived for a next element
        /// with none listed.</summary>
        public List<TransferPort> OutputPorts()
        {
            var result = new List<TransferPort>();
            if (nextElements == null) return result;
            foreach (var next in nextElements)
            {
                if (next == null) continue;
                var p = ports?.Find(x => x != null && x.output && x.element == next);
                result.Add(p ?? Derived(next, true));
            }
            return result;
        }

        /// <summary>The port of each engine input of the built module <paramref name="t"/> (its input order) and of each output
        /// (connection order) into <paramref name="ins"/> / <paramref name="outs"/>: the ports matched to the engine elements, so
        /// the view draws an item from the edge the engine took it by. One scene search; the view calls it once per binding.</summary>
        public void PortsOf(Transfer t, List<TransferPort> ins, List<TransferPort> outs)
        {
            ins.Clear();
            outs.Clear();
            var listedIn = InputPorts();
            var listedOut = OutputPorts();
            if (t?.InputOrder != null) foreach (var e in t.InputOrder) ins.Add(Match(listedIn, e));
            else ins.AddRange(listedIn);
            var outputs = (t?.GetOutput() as GeneralLink)?.Outputs;
            if (outputs != null) foreach (var e in outputs) outs.Add(Match(listedOut, e));
            else outs.AddRange(listedOut);
        }

        // the port of an engine element: the one whose scene element built it, else the one of its name among ports whose
        // element is not bound to another (a headless build, or a feeder not bound yet: OnRunStarted resolves again)
        private static TransferPort Match(List<TransferPort> ports, Element e)
        {
            if (e == null) return null;
            return ports.Find(p => p.element != null && p.element.GetElement() == e)
                   ?? ports.Find(p => p.element != null && p.element.GetElement() == null && p.element.name == e.Name);
        }

        // a port for a connection with none listed: the heading from where the element stands, snapped to 15°
        private TransferPort Derived(SElement other, bool output)
        {
            Vector3 local = transform.InverseTransformPoint(other.transform.position);
            local.y = 0f;
            float heading = 0f;
            if (local.sqrMagnitude > 1e-6f)
            {
                // the element's side of the module: an output travels towards it, an input away from it
                float towards = -Mathf.Atan2(local.z, local.x) * Mathf.Rad2Deg;
                heading = Mathf.Round((output ? towards : towards + 180f) / 15f) * 15f;
                heading = Mathf.Repeat(heading + 180f, 360f) - 180f;
            }
            return new TransferPort { element = other, output = output, heading = heading, width = moduleWidth };
        }

        // ── body ────────────────────────────────────────────────────────────

        private const string BodyName = "Body", WheelsName = "Wheels";

        /// <summary>The kit model the ports match exactly (the 0.80 × 0.56 m pop-up, every side port on the right or every one
        /// on the left, through ports along the run), or null: the body is generated.</summary>
        public string KitModelFor(IReadOnlyList<TransferPort> all)
        {
            if (!useKitModel || Mathf.Abs(moduleLength - KitModuleLength) > 0.01f || Mathf.Abs(moduleWidth - ToteWidth) > 0.01f
                || Mathf.Abs(bedHeight - KitBedHeight) > 0.01f) return null;
            int right = 0, left = 0;
            foreach (var p in all)
            {
                if (Mathf.Abs(p.width - ToteWidth) > 0.03f) return null;
                float h = Mathf.Repeat(p.heading + 180f, 360f) - 180f;
                if (Mathf.Abs(h) < 1f) continue;   // along the run
                if (Mathf.Abs(Mathf.Abs(h) - 180f) < 1f) return null;   // against the run
                if (Mathf.Abs(Mathf.Abs(h) - 90f) > 1f) return null;    // angled: generated
                // the side the port is on: an output's heading points to it, an input's away from it (right = heading 90)
                bool onRight = p.output ? h > 0f : h < 0f;
                if (onRight) right++; else left++;
            }
            if (right > 0 && left > 0) return null;
            if (right + left == 0) return null;   // a plain straight is a lane, not a pop-up
            return right > 0 ? KitPopUp : KitPopUpLeft;
        }

        /// <summary>Builds the body from the ports (editor and tests; never in a run): the kit's pop-up model when the ports
        /// match it, else a roller bed of the module's size, chain strips (<c>Wheels</c>, raised by the lift) when a port is at
        /// <see cref="liftAngle"/> or more to the run, and a short inlet bed for each angled port. Visual only.</summary>
        [ContextMenu("Rebuild Body")]
        public void RebuildBody()
        {
            var all = new List<TransferPort>(InputPorts());
            all.AddRange(OutputPorts());
            bodyKey = BodyKey(all);
            var old = transform.Find(BodyName);
            if (old != null) UnityCompat.DestroyObject(old.gameObject);
            var body = new GameObject(BodyName).transform;
            body.SetParent(transform, false);

            string kit = KitModelFor(all);
            var asset = kit != null ? LibraryModels.Load(kit) : null;
            if (asset != null)
            {
                var model = Instantiate(asset, body, false);
                model.name = asset.name;
                // centred on the module by its mesh bounds, its base on the floor (the piece's own origin is not its centre)
                var b = LocalBounds(model.transform, body);
                if (b.HasValue) model.transform.localPosition -= new Vector3(b.Value.center.x, b.Value.min.y, b.Value.center.z);
                return;
            }

            var bedGo = new GameObject("Bed");
            bedGo.transform.SetParent(body, false);
            bedGo.transform.localPosition = new Vector3(-moduleLength / 2f, 0f, 0f);
            bedGo.transform.localRotation = ItemVisuals.AlongFlow;
            var bed = bedGo.AddComponent<UnityRollerConveyor>();
            bed.length = moduleLength;
            bed.width = moduleWidth;
            bed.bedHeight = bedHeight;
            bed.rollerPitch = 0.1f;
            bed.generateLod = false;
            bed.Rebuild();
            var frameMat = bedGo.GetComponent<MeshRenderer>().sharedMaterials[0];

            bool side = all.Exists(p => AngleToRun(p.heading) >= liftAngle - 1e-3f);
            if (side)
            {
                var wheels = new GameObject(WheelsName);
                wheels.transform.SetParent(body, false);
                wheels.AddComponent<MeshFilter>().sharedMesh = Strips();
                wheels.AddComponent<MeshRenderer>().sharedMaterial = frameMat;
            }
            int k = 0;
            foreach (var p in all)
            {
                float a = AngleToRun(p.heading);
                if (a < 1f || Mathf.Abs(a - 90f) < 1f || a > 179f) continue;   // through and square side ports need no inlet
                var inlet = new GameObject("Inlet_" + k++);
                inlet.transform.SetParent(body, false);
                Vector3 d = Direction(p.heading);
                Vector3 edge = EdgeLocal(p) - Vector3.up * bedHeight;
                const float stub = 0.3f;
                inlet.transform.localPosition = p.output ? edge : edge - d * stub;
                inlet.transform.localRotation = Quaternion.LookRotation(d, Vector3.up);
                var r = inlet.AddComponent<UnityRollerConveyor>();
                r.length = stub;
                r.width = p.width;
                r.bedHeight = bedHeight;
                r.generateLegs = false;
                r.generateLod = false;
                r.Rebuild();
            }
        }

        // what the body is built from: the module, the lift angle and the ports' sides and widths
        private string BodyKey(List<TransferPort> all)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"{moduleLength:0.###}x{moduleWidth:0.###}@{bedHeight:0.###}/{liftAngle:0.#}/{useKitModel}");
            foreach (var p in all) sb.Append($";{(p.output ? "o" : "i")}{p.heading:0.#}w{p.width:0.###}");
            return sb.ToString();
        }

        // the smaller angle between a heading and the through run (degrees, 0–180)
        private static float AngleToRun(float heading)
        {
            float a = Mathf.Abs(Mathf.Repeat(heading + 180f, 360f) - 180f);
            return a;
        }

        // chain strips across the module between the rollers, their tops just under the roller tops
        private Mesh Strips()
        {
            var parts = new List<CombineInstance>();
            int n = Mathf.Max(2, Mathf.RoundToInt(moduleLength / 0.2f));
            for (int i = 0; i < n; i++)
            {
                float x = -moduleLength / 2f + moduleLength * (i + 0.5f) / n;
                var box = ConveyorSweepMesh.Box(new Vector3(0.025f, 0.03f, Mathf.Max(0.05f, moduleWidth - 0.08f)));
                parts.Add(new CombineInstance { mesh = box, transform = Matrix4x4.Translate(new Vector3(x, bedHeight - 0.004f - 0.015f, 0f)) });
            }
            var m = new Mesh { name = "TransferStrips" };
            m.CombineMeshes(parts.ToArray(), true, true);
            foreach (var p in parts) UnityCompat.DestroyObject(p.mesh);
            return m;
        }

        private static Bounds? LocalBounds(Transform root, Transform frame)
        {
            Bounds? b = null;
            foreach (var r in root.GetComponentsInChildren<MeshFilter>())
            {
                if (r.sharedMesh == null) continue;
                var mb = r.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var c = new Vector3((i & 1) == 0 ? mb.min.x : mb.max.x, (i & 2) == 0 ? mb.min.y : mb.max.y, (i & 4) == 0 ? mb.min.z : mb.max.z);
                    var p = frame.InverseTransformPoint(r.transform.TransformPoint(c));
                    if (b.HasValue) { var x = b.Value; x.Encapsulate(p); b = x; } else b = new Bounds(p, Vector3.zero);
                }
            }
            return b;
        }

        /// <summary>The part raised by the lift (the kit model's or the generated <c>Wheels</c>), or null.</summary>
        public Transform Wheels
        {
            get
            {
                var body = transform.Find(BodyName);
                if (body == null) return null;
                foreach (var t in body.GetComponentsInChildren<Transform>(true)) if (t.name == WheelsName) return t;
                return null;
            }
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this == null || Application.isPlaying || UnityEditor.EditorUtility.IsPersistent(this)) return;
                // rebuilt only when what it is built from changed (a scene opening must not modify it)
                var all = new List<TransferPort>(InputPorts());
                all.AddRange(OutputPorts());
                if (transform.Find(BodyName) == null || BodyKey(all) != bodyKey) RebuildBody();
            };
        }
#endif

        // ── run ─────────────────────────────────────────────────────────────

        /// <summary>The item view (edge → centre → edge).</summary>
        public TransferView View => view ?? (view = new TransferView(this));

        protected override void OnBound(Element built)
        {
            theTransfer = (Transfer)built;
            View.Bound(theTransfer);
        }

        /// <summary>Every element of the run is bound now: the ports are resolved again by the elements that built the
        /// module's inputs and outputs (at its own binding some lanes may not have been bound yet).</summary>
        public override void OnRunStarted()
        {
            base.OnRunStarted();
            if (theTransfer != null) View.Bound(theTransfer);
        }

        private void LateUpdate()
        {
            if (theTransfer == null) return;
            var sim = UnitySimClock.Instance;
            if (sim != null) View.Step(sim.ViewTime);
        }

        void IVElement.ReportState(string msg)
        {
            if (theTransfer != null && !Application.isPlaying) View.Step(theTransfer.GetSimClock().GetSimulationTime());
        }
        object IVElement.GenerateItem(int type) => null;
        void IVElement.LoadItem(Item vItem)
        {
            if (theTransfer != null) View.Step(theTransfer.GetSimClock().GetSimulationTime());
        }
        void IVElement.UnloadItem(Item vItem) { }

        public override void ClearViews()
        {
            view?.Clear();
            if (theTransfer?.Current?.vItem is GameObject g && g != null) UnityCompat.DestroyObject(g);
        }

        // ── ends: an item comes in at its input's edge and leaves at its output's ──

        /// <summary>Where an item from input <paramref name="input"/> (input order) comes in: its port's edge.</summary>
        public Vector3 TakeWorld(int input)
        {
            var port = theTransfer != null ? View.InPort(input) : PortAt(InputPorts(), input);
            return port != null ? Socket(port) : CentreWorld;
        }

        /// <summary>Where an item for output <paramref name="output"/> (connection order) leaves: its port's edge.</summary>
        public Vector3 ReleaseWorld(int output)
        {
            var port = theTransfer != null ? View.OutPort(output) : PortAt(OutputPorts(), output);
            return port != null ? Socket(port) : CentreWorld;
        }

        private static TransferPort PortAt(List<TransferPort> ports, int i) => i >= 0 && i < ports.Count ? ports[i] : null;

        public Vector3 TakeWorld() => TakeWorld(0);
        public Vector3 ReleaseWorld() => ReleaseWorld(0);

        // ── inspector sentences ─────────────────────────────────────────────

        bool IElementInspectorContributor.Supports(Element element) => element != null && element == theTransfer;

        void IElementInspectorContributor.AddKpis(Element element, ElementInspectorContext context, List<InspectorRow> rows)
        {
            if (theTransfer == null) return;
            rows.Add(InspectorRow.H("Module"));
            rows.Add(new InspectorRow("Now", TransferView.Sentence(theTransfer, context != null ? context.Now : theTransfer.GetSimClock().GetSimulationTime())));
        }

        void IElementInspectorContributor.AddDetail(Element element, ElementInspectorContext context, List<InspectorRow> rows)
        {
            if (theTransfer == null) return;
            rows.Add(InspectorRow.H("Ports"));
            var ins = theTransfer.InputOrder;
            int n = ins != null ? ins.Count : 0;
            for (int i = 0; i < n; i++)
                rows.Add(new InspectorRow("In " + i, $"{ins[i]?.Name ?? "?"}: leg {theTransfer.InputLeg(i):0.###} m, heading {theTransfer.InputHeading(i):0.#}°"));
            var outs = nextElements;
            for (int j = 0; outs != null && j < outs.Count; j++)
                rows.Add(new InspectorRow("Out " + j, $"{(outs[j] != null ? outs[j].name : "?")}: leg {theTransfer.OutputLeg(j):0.###} m, heading {theTransfer.OutputHeading(j):0.#}°"));
        }

        void IElementInspectorContributor.AddCharts(Element element, ElementInspectorContext context, List<ChartData> charts) { }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.7f, 0.2f, 0.8f);
            foreach (var p in InputPorts()) Gizmos.DrawLine(Socket(p), CentreWorld);
            Gizmos.color = new Color(0.2f, 0.9f, 0.4f, 0.8f);
            foreach (var p in OutputPorts()) Gizmos.DrawLine(CentreWorld, Socket(p));
        }
    }
}
