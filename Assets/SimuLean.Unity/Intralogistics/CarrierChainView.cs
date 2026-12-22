using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Draws a sorter's (or chain conveyor's) carriers moving with the model: on one piece of the loop (a straight or a
    /// curve of the sorter kit) it moves the node <see cref="carriersNode"/> by the ring's phase
    /// φ = (speed × (t − phase) − <see cref="ringPosition"/>) mod pitch — along the piece's local +X on a straight, turned by
    /// −φ / <see cref="radius"/> about the vertical through <see cref="curveCentre"/> on a curve — so a carrier's centre is at
    /// the lane's entry exactly when the model has one there (φ = 0). The carriers are one pitch apart on the piece, so a
    /// shift of one pitch looks the same and the node never travels more than a pitch. Speed, pitch and phase are the
    /// model's: those of <see cref="ring"/>'s lane (its speed, entry pitch and entry phase) while it runs; the fields below
    /// only when no lane with carriers is bound. A view: it reads the clock and the lane, schedules nothing, moves no item.
    /// Items ride with their own views (the lane's path); the carriers' belt discharge is the chute's path.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Visualization, "Carrier Chain View", Pack = SimuLeanPacks.Intralogistics, Order = 60,
        Description = "Moves a sorter piece's carriers (node 'Carriers') with the ring's speed and phase: along the piece on a " +
                      "straight, about the curve's centre on a curve.")]
    [AddComponentMenu("SimuLean/Visuals/Carrier Chain View")]
    public sealed class CarrierChainView : MonoBehaviour
    {
        public enum Shape { Straight, Curve }

        [Tooltip("The ring's lane with carriers (a Length-Limited Lane with an entry pitch, e.g. the sorter's induction lane): " +
                 "its speed, pitch and phase move the carriers. Empty = the fields below.")]
        public UnityLengthLimitedQueue ring;
        [Tooltip("Straight: the carriers move along the piece's local +X. Curve: they turn about the curve's centre.")]
        public Shape shape = Shape.Straight;
        [Tooltip("The distance along the ring from the ring lane's entry to this piece's start (m). Only its remainder by the " +
                 "pitch matters: 0 for pieces of whole pitches.")]
        public float ringPosition;
        [Tooltip("Curve: the centre of the curve, in the piece's local frame (the carriers' node turns about the vertical " +
                 "through it).")]
        public Vector3 curveCentre = new Vector3(0f, 1.5f, 4.0107f);
        [Tooltip("Curve: the radius of the carriers' centre line (m).")]
        [Min(0.01f)] public float radius = 4.0107f;
        [Tooltip("The node that holds the piece's carriers.")]
        public string carriersNode = "Carriers";
        [Tooltip("Without a ring lane: the distance between two carriers (m).")]
        [Min(0.01f)] public float pitch = 0.7f;
        [Tooltip("Without a ring lane: the carriers' speed (m per model time unit).")]
        [Min(0f)] public float speed = 1.5f;
        [Tooltip("Without a ring lane: a model time when a carrier is at the lane's entry.")]
        public float phase;

        private Transform node;
        private Vector3 restPosition;
        private Quaternion restRotation;
        private int searchedHierarchy = -1;

        /// <summary>The carriers' shift at <paramref name="time"/>: (speed × (time − phase) − ringPosition) mod pitch, in
        /// [0, pitch).</summary>
        public static double Displacement(double time, double speed, double pitch, double phase, double ringPosition)
        {
            if (!(pitch > 0)) return 0;
            double d = (speed * (time - phase) - ringPosition) % pitch;
            if (d < 0) d += pitch;
            if (pitch - d < 1e-9 * pitch) d = 0;   // a carrier at the entry, within rounding
            return d;
        }

        /// <summary>The speed, pitch and phase that move the carriers: the bound lane's in a run, else the fields.</summary>
        public (double speed, double pitch, double phase) Motion()
        {
            var lane = ring != null ? ring.GetElement() as LengthLimitedQueue : null;
            if (lane != null && lane.EntryPitch > 0) return (lane.Speed, lane.EntryPitch, lane.EntryPhase);
            return (speed, pitch, phase);
        }

        /// <summary>Places the carriers' node shifted by <paramref name="displacement"/> (m) from its rest pose. False when the
        /// piece has no such node.</summary>
        public bool Pose(double displacement)
        {
            if (!FindNode()) return false;
            float d = (float)displacement;
            if (shape == Shape.Straight)
            {
                node.localPosition = restPosition + Vector3.right * d;
                node.localRotation = restRotation;
            }
            else
            {
                var turn = Quaternion.AngleAxis(-d / Mathf.Max(0.01f, radius) * Mathf.Rad2Deg, Vector3.up);
                // the centre in the node's parent frame (the node may sit under an intermediate node of the piece)
                Vector3 c = node.parent == transform ? curveCentre : node.parent.InverseTransformPoint(transform.TransformPoint(curveCentre));
                node.localPosition = c + turn * (restPosition - c);
                node.localRotation = turn * restRotation;
            }
            return true;
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            var clock = UnitySimClock.Instance;
            if (clock == null) return;
            var (v, p, ph) = Motion();
            Pose(Displacement(clock.ViewTime, v, p, ph, ringPosition));
        }

        private bool FindNode()
        {
            if (node != null) return true;
            // none last time: search again only when the hierarchy changed (a model swapped), not every frame
            if (searchedHierarchy == transform.hierarchyCount) return false;
            searchedHierarchy = transform.hierarchyCount;
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t != transform && t.name == carriersNode)
                {
                    node = t;
                    restPosition = t.localPosition;
                    restRotation = t.localRotation;
                    return true;
                }
            return false;
        }

        private void OnDisable()
        {
            if (node == null) return;
            node.localPosition = restPosition;
            node.localRotation = restRotation;
        }
    }
}
