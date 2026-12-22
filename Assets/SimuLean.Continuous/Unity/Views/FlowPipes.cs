using System.Collections.Generic;
using SimuLean.Continuous;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The pipes of a flow element's material connections: for each one a run from its model's <c>OutletSocket</c> to the
    /// next element's <c>InletSocket</c> (their positions when a model has none), routed square — out along the flow, across at
    /// the half-way point, in along the flow — and drawn, under a root hidden from the hierarchy, with the process pipe kit's straight piece (<see cref="straightPiece"/>,
    /// stretched to each leg; a plain cylinder without it). In Play, markers ride along the top of each run at a speed in
    /// proportion to its connection's rate (against the fastest of its connections so far), still and hidden at rate 0. The
    /// runs are rebuilt when a connection or an end moves and are never saved with the scene (built again when it loads).
    /// Read-only: it moves no item and schedules nothing.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class FlowPipes : MonoBehaviour
    {
        [Tooltip("The straight pipe piece (the kit's PPipe_Straight: Way_In / Way_Out at its ends); empty = a plain cylinder.")]
        public GameObject straightPiece;
        [Tooltip("Outer diameter of the plain cylinder drawn without a piece, m.")]
        public float diameter = 0.075f;
        [Tooltip("How far a run leaves its outlet and enters its inlet straight along the flow, m.")]
        public float stub = 0.35f;
        [Tooltip("Markers per metre of run, in Play.")]
        public float markersPerMetre = 1.2f;
        [Tooltip("The markers' speed at the fastest rate, m per real second at 1×.")]
        public float markerSpeed = 0.9f;

        public const string OutletSocket = "OutletSocket";
        public const string InletSocket = "InletSocket";
        private const string RootName = "Pipes";

        /// <summary>One pipe run: the connection it draws and its points.</summary>
        public sealed class Run
        {
            public UnityFlowElement To;
            public readonly List<Vector3> Points = new List<Vector3>();
            public float Length;
            /// <summary>The rate shown last (0 before a run).</summary>
            public double Rate;
            internal float Phase;
            internal readonly List<Transform> Markers = new List<Transform>();
        }

        private readonly List<Run> runs = new List<Run>();
        private UnityFlowElement element;
        private Transform root;
        private int signature;
        private double reference, lastSimTime = double.NaN;
        private FlowElement shown;
        private float checkAt;

        /// <summary>The runs drawn now.</summary>
        public IReadOnlyList<Run> Runs => runs;

        /// <summary>A square route from <paramref name="from"/> (leaving along <paramref name="outDir"/>) to <paramref name="to"/>
        /// (entering along <paramref name="inDir"/>): a straight stub at each end, the legs between them along X, then Y, then Z
        /// at the half-way point; no leg of zero length.</summary>
        public static List<Vector3> Route(Vector3 from, Vector3 outDir, Vector3 to, Vector3 inDir, float stub)
        {
            var a = from + outDir.normalized * stub;
            var b = to - inDir.normalized * stub;
            float xm = (a.x + b.x) * 0.5f;
            var pts = new List<Vector3> { from, a, new Vector3(xm, a.y, a.z), new Vector3(xm, b.y, a.z), new Vector3(xm, b.y, b.z), b, to };
            var route = new List<Vector3>();
            foreach (var p in pts)
                if (route.Count == 0 || (p - route[route.Count - 1]).sqrMagnitude > 1e-8f) route.Add(p);
            // a point on a straight line between its neighbours is no corner
            for (int i = route.Count - 2; i >= 1; i--)
            {
                Vector3 d1 = (route[i] - route[i - 1]).normalized, d2 = (route[i + 1] - route[i]).normalized;
                if (Vector3.Dot(d1, d2) > 0.9999f) route.RemoveAt(i);
            }
            return route;
        }

        /// <summary>The markers' speed for a rate against the fastest so far: in proportion, never above <paramref name="atFastest"/>.</summary>
        public static float MarkerSpeed(double rate, double fastest, float atFastest)
            => rate > 0 && fastest > 0 ? atFastest * Mathf.Clamp01((float)(rate / fastest)) : 0f;

        /// <summary>The socket <paramref name="name"/> of an element's model, else its transform.</summary>
        public static Transform Socket(Component element, string name)
        {
            foreach (var t in element.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return element.transform;
        }

        private void OnEnable()
        {
            signature = 0;
            EditTick.Add(this, LateUpdate);
        }

        private void OnDisable()
        {
            EditTick.Remove(this);
            Clear();
        }

        private void Clear()
        {
            if (root != null) UnityCompat.DestroyObject(root.gameObject);
            root = null;
            runs.Clear();
            signature = 0;
        }

        private int Signature()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (straightPiece != null ? UnityCompat.ObjectId(straightPiece).GetHashCode() : 0);
                h = h * 31 + diameter.GetHashCode() + stub.GetHashCode() * 7;
                Vector3 o = Socket(element, OutletSocket).position;
                h = h * 31 + o.GetHashCode();
                foreach (var next in element.MaterialOutputs())
                    h = h * 31 + UnityCompat.ObjectId(next).GetHashCode() * 13 + Socket(next, InletSocket).position.GetHashCode();
                return h;
            }
        }

        private void LateUpdate()
        {
            if (element == null) element = GetComponent<UnityFlowElement>();
            if (element == null) return;
            // in Play the ends seldom move: look for a change once a second, not every frame
            if (root == null || !Application.isPlaying || Time.realtimeSinceStartup >= checkAt)
            {
                checkAt = Time.realtimeSinceStartup + 1f;
                if (root == null || Signature() != signature) Rebuild();
            }
            var clock = UnitySimClock.Instance;
            bool running = Application.isPlaying && clock != null && clock.clock != null && element.Flow != null;
            double now = running ? clock.ViewTime : double.NaN;
            bool advancing = running && !double.IsNaN(lastSimTime) && now > lastSimTime;
            lastSimTime = now;
            Step(running ? element.Flow : null, advancing ? Time.deltaTime : 0f);
        }

        /// <summary>Builds the runs again from the connections and the sockets.</summary>
        public void Rebuild()
        {
            if (element == null) element = GetComponent<UnityFlowElement>();
            Clear();
            if (element == null) return;
            signature = Signature();
            var outs = element.MaterialOutputs();
            if (outs.Count == 0) return;
            // hidden: generated, and not the element's body (its footprint and framing leave it out)
            var go = new GameObject(RootName) { hideFlags = HideFlags.HideAndDontSave };
            root = go.transform;
            root.SetParent(transform, false);
            Vector3 ls = transform.lossyScale;   // the pieces are sized in metres, whatever the element's scale
            root.localScale = new Vector3(ls.x != 0 ? 1f / ls.x : 1f, ls.y != 0 ? 1f / ls.y : 1f, ls.z != 0 ? 1f / ls.z : 1f);
            var outlet = Socket(element, OutletSocket);
            foreach (var next in outs)
            {
                var inlet = Socket(next, InletSocket);
                var run = new Run { To = next };
                run.Points.AddRange(Route(outlet.position, element.transform.right, inlet.position, next.transform.right, stub));
                for (int i = 1; i < run.Points.Count; i++)
                {
                    float len = Vector3.Distance(run.Points[i - 1], run.Points[i]);
                    Leg(run.Points[i - 1], run.Points[i], len);
                    run.Length += len;
                }
                runs.Add(run);
            }
        }

        // one leg: the straight piece stretched along it (as many pieces as its length in whole metres), else a cylinder
        private void Leg(Vector3 a, Vector3 b, float length)
        {
            if (length < 1e-4f) return;
            Vector3 dir = (b - a) / length;
            if (straightPiece != null && PieceAxis(straightPiece, out Vector3 entry, out Vector3 axis, out float pieceLength))
            {
                int n = Mathf.Max(1, Mathf.RoundToInt(length / pieceLength));
                float stretch = length / n / pieceLength;
                var rot = Quaternion.FromToRotation(axis, dir);
                for (int k = 0; k < n; k++)
                {
                    var piece = Instantiate(straightPiece, root);
                    piece.hideFlags = HideFlags.DontSave;
                    piece.name = "Pipe";
                    var scale = piece.transform.localScale;
                    Vector3 abs = new Vector3(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z));
                    piece.transform.localScale = new Vector3(scale.x * (abs.x > 0.5f ? stretch : 1f), scale.y * (abs.y > 0.5f ? stretch : 1f), scale.z * (abs.z > 0.5f ? stretch : 1f));
                    Vector3 entryScaled = Vector3.Scale(entry, piece.transform.localScale);
                    piece.transform.SetPositionAndRotation(a + dir * (k * length / n) - rot * entryScaled, rot);
                }
                return;
            }
            var cyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cyl.name = "Pipe";
            cyl.hideFlags = HideFlags.DontSave;
            UnityCompat.DestroyObject(cyl.GetComponent<Collider>());
            cyl.transform.SetParent(root, false);
            cyl.transform.SetPositionAndRotation((a + b) * 0.5f, Quaternion.FromToRotation(Vector3.up, dir));
            cyl.transform.localScale = new Vector3(diameter, length * 0.5f, diameter);
        }

        // the piece's axis from its entry to its exit socket, in its own frame (unscaled), and its length
        private static bool PieceAxis(GameObject piece, out Vector3 entry, out Vector3 axis, out float length)
        {
            entry = axis = Vector3.zero; length = 0f;
            var ways = ServicePlaces.Of(piece.transform);
            Transform e = ways.WayIn, x = ways.WayOut;
            if (e == null || x == null) return false;
            // in the piece's own frame (its points unscaled; its length as its own scale draws it)
            entry = piece.transform.InverseTransformPoint(e.position);
            Vector3 exit = piece.transform.InverseTransformPoint(x.position), s = piece.transform.localScale;
            length = Vector3.Distance(Vector3.Scale(entry, s), Vector3.Scale(exit, s));
            if (length < 1e-3f) return false;
            axis = (exit - entry).normalized;
            return true;
        }

        /// <summary>Shows the rates of <paramref name="flow"/>'s connections (null: none, before a run) and moves the markers by
        /// <paramref name="dt"/> real seconds.</summary>
        public void Step(FlowElement flow, float dt)
        {
            if (flow != shown) { reference = 0; shown = flow; }   // a new run: its own fastest rate
            foreach (var run in runs)
            {
                run.Rate = 0;
                if (flow != null && run.To != null)
                {
                    var target = run.To.GetElement();
                    foreach (var e in flow.Outputs) if (e.To == target) { run.Rate = e.Rate; break; }
                }
                if (run.Rate > reference) reference = run.Rate;
            }
            foreach (var run in runs)
            {
                float speed = MarkerSpeed(run.Rate, reference, markerSpeed);
                bool show = flow != null && speed > 0f && run.Length > 0f;
                if (show && run.Markers.Count == 0) AddMarkers(run);
                if (run.Length > 0f) run.Phase = Mathf.Repeat(run.Phase + speed * dt / run.Length, 1f);
                for (int i = 0; i < run.Markers.Count; i++)
                {
                    var m = run.Markers[i];
                    if (m == null) continue;
                    m.gameObject.SetActive(show);
                    if (show) m.position = PointAt(run, Mathf.Repeat(run.Phase + (float)i / run.Markers.Count, 1f));
                }
            }
        }

        private void AddMarkers(Run run)
        {
            if (root == null) return;
            int n = Mathf.Max(1, Mathf.RoundToInt(run.Length * markersPerMetre));
            for (int i = 0; i < n; i++)
            {
                var m = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                m.name = "FlowMarker";
                m.hideFlags = HideFlags.DontSave;
                UnityCompat.DestroyObject(m.GetComponent<Collider>());
                m.transform.SetParent(root, false);
                m.transform.localScale = Vector3.one * diameter * 0.8f;
                run.Markers.Add(m.transform);
            }
        }

        // the point at a share of a run's length, lifted onto the top of the pipe (beside it on a vertical leg)
        private Vector3 PointAt(Run run, float share)
        {
            float d = share * run.Length;
            for (int i = 1; i < run.Points.Count; i++)
            {
                Vector3 a = run.Points[i - 1], b = run.Points[i];
                float len = Vector3.Distance(a, b);
                if (d <= len || i == run.Points.Count - 1)
                {
                    Vector3 dir = len > 0 ? (b - a) / len : Vector3.right;
                    Vector3 off = Mathf.Abs(dir.y) > 0.9f ? Vector3.Cross(dir, Vector3.forward).normalized : Vector3.up;
                    if (off.sqrMagnitude < 0.5f) off = Vector3.right;
                    return Vector3.Lerp(a, b, len > 0 ? Mathf.Clamp01(d / len) : 0f) + off * diameter * 0.75f;
                }
                d -= len;
            }
            return run.Points.Count > 0 ? run.Points[0] : transform.position;
        }
    }
}
