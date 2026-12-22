using System.Runtime.CompilerServices;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The rules of a carried load's view on its carrier (<see cref="UnityVehicleAnimator"/>), kept apart so they are
    /// tested without a run:
    /// <list type="bullet">
    /// <item><b>Carry socket</b>: a load whose model has a child <c>CarrySocket</c> (the name is the animator's
    /// <c>carrySocketName</c>) is placed so that socket meets the carrier's <c>LoadSocket</c> — a shelf pod with its pivot on
    /// the floor rests its frame on the robot's lift table; a load without one keeps the former rule (its bottom on the
    /// socket).</item>
    /// <item><b>Heading</b>: with <c>loadKeepsHeading</c> a load has a heading of its own (<see cref="ItemHeading"/>): the one
    /// it stood with when it was lifted, kept as the carrier turns under it and where it is set down. It changes only at a
    /// place that presents a face (<see cref="IFacePresentingPlace"/>, a Picking Station's face turn), over that turn's time,
    /// to the ABSOLUTE heading that shows the asked face to the operator (<see cref="HeadingPresenting"/>).</item>
    /// <item><b>Turning on the spot</b>: a member under traffic control that turns at a node (<c>TravelLeg.SegmentTurnTime</c>)
    /// rotates over that time instead of snapping (<see cref="TurnPose"/>).</item>
    /// </list>
    /// </summary>
    public static class LoadHeading
    {
        /// <summary>The number (1..<paramref name="faces"/>) of a face label as the engine writes it (1-based; a text holding
        /// a number counts; rounded and wrapped into 1..faces); 0 when it is not a number.</summary>
        public static int FaceNumber(string face, int faces)
        {
            if (string.IsNullOrEmpty(face)) return 0;
            if (!double.TryParse(face, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
                || double.IsNaN(v) || double.IsInfinity(v)) return 0;
            int n = Mathf.Max(1, faces);
            int k = ((int)System.Math.Round(v) - 1) % n;
            return (k < 0 ? k + n : k) + 1;
        }

        /// <summary>The heading (degrees about the vertical) of a container showing face <paramref name="face"/> (1-based, of
        /// <paramref name="faces"/>) towards an operator in direction <paramref name="operatorYaw"/> from it. The one face →
        /// heading mapping: face 1 is the container's front (local −Z, the models' rule), the next faces follow clockwise
        /// seen from above, <c>360 / faces</c> apart.</summary>
        public static float HeadingPresenting(int face, int faces, float operatorYaw)
        {
            int n = Mathf.Max(1, faces);
            int k = face >= 1 ? (face - 1) % n : 0;
            return Mathf.Repeat(operatorYaw - 180f - k * 360f / n, 360f);
        }

        /// <summary>The face (1..<paramref name="faces"/>) a container with heading <paramref name="heading"/> shows towards an
        /// operator in direction <paramref name="operatorYaw"/> — the nearest one (<see cref="HeadingPresenting"/> inverted).</summary>
        public static int FaceTowards(float heading, int faces, float operatorYaw)
        {
            int n = Mathf.Max(1, faces);
            float step = 360f / n;
            int k = Mathf.RoundToInt(Mathf.Repeat(operatorYaw - 180f - heading, 360f) / step) % n;
            return k + 1;
        }

        /// <summary>The heading (degrees about the vertical, Unity's: 0 = +Z, 90 = +X) of a horizontal direction.</summary>
        public static float YawOf(Vector3 direction) => Mathf.Repeat(Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg, 360f);

        /// <summary>The heading of a load turning from <paramref name="from"/> to <paramref name="to"/> (the shorter way) over
        /// a turn starting at <paramref name="start"/> and lasting <paramref name="duration"/> (simulation time), eased in and
        /// out: <paramref name="from"/> before it, <paramref name="to"/> once it is over or without a duration.</summary>
        public static float TurnYaw(float from, float to, double start, double duration, double now)
        {
            if (now <= start) return from;
            if (!(duration > 0) || now >= start + duration) return to;
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((float)((now - start) / duration)));
            return Mathf.Repeat(from + Mathf.DeltaAngle(from, to) * u, 360f);
        }

        /// <summary>A member's heading while it turns on the spot before a segment: from <paramref name="from"/> to
        /// <paramref name="to"/>, eased in and out over the turn that ends at <paramref name="segmentStart"/> and lasts
        /// <paramref name="turnTime"/> (simulation time); <paramref name="to"/> once it is over or without a turn.</summary>
        public static Quaternion TurnPose(Quaternion from, Quaternion to, double segmentStart, double turnTime, double now)
        {
            if (!(turnTime > 0) || double.IsNaN(segmentStart) || now >= segmentStart) return to;
            float u = Mathf.Clamp01((float)((now - (segmentStart - turnTime)) / turnTime));
            return Quaternion.Slerp(from, to, Mathf.SmoothStep(0f, 1f, u));
        }

        /// <summary>Places <paramref name="load"/> so its child <paramref name="socket"/> (a carry socket) is at
        /// <paramref name="point"/>, the load turned to <paramref name="rotation"/> first.</summary>
        public static void PlaceBySocket(Transform load, Transform socket, Vector3 point, Quaternion rotation)
        {
            load.rotation = rotation;
            load.position += point - socket.position;
        }

        /// <summary>Where a carrier stands when it is held under a load that stands on the floor (at a station): its
        /// <paramref name="loadSocket"/> under the load's carry socket <paramref name="carrySocket"/> in plan, its own height
        /// kept. The same rule as <see cref="PlaceBySocket"/>, from the other side.</summary>
        public static Vector3 CarrierUnder(Transform carrier, Transform loadSocket, Transform carrySocket)
        {
            Vector3 p = carrier.position + (carrySocket.position - loadSocket.position);
            p.y = carrier.position.y;
            return p;
        }

        /// <summary>The carry socket of a load: the child of <paramref name="root"/> named <paramref name="name"/> at any depth
        /// (breadth first), or null. None on a rigged model (a skinned mesh): a person carried on a bed has a
        /// <c>CarrySocket</c> bone where it holds things, which is not where it rests.</summary>
        public static Transform FindSocket(Transform root, string name)
        {
            if (root == null || string.IsNullOrEmpty(name)) return null;
            if (root.GetComponentInChildren<SkinnedMeshRenderer>(true) != null) return null;
            var queue = new System.Collections.Generic.Queue<Transform>();
            foreach (Transform c in root) queue.Enqueue(c);
            while (queue.Count > 0)
            {
                var t = queue.Dequeue();
                if (t.name == name) return t;
                foreach (Transform c in t) queue.Enqueue(c);
            }
            return null;
        }
    }

    /// <summary>
    /// The heading a container keeps as view state, carried with its visual across places and carriers (read-only for the
    /// model). A visual has one once a carrier that keeps its load's heading (<c>loadKeepsHeading</c>) lifts it — the
    /// heading it stood with — or a face turn sets it; from then on every place draws it with that heading (its yaw; a
    /// place's tilt is kept) instead of the place's own, and only a face turn changes it. A visual without one is drawn as
    /// its place draws it, so the headings a scene gives at the start (a field of cells turned per cell) stay until lifted.
    /// </summary>
    public static class ItemHeading
    {
        private sealed class State
        {
            // the HEADING: state, always a resting heading — a face turn's target from the moment the turn is seen, never
            // an eased in-between value
            public float Yaw;
            // the last face turn (start, duration, from, to): what is DISPLAYED during it, a pure function of simulation time
            public double TurnStart = double.NaN, TurnDuration;
            public float TurnFrom, TurnTo;
        }

        private static readonly ConditionalWeakTable<GameObject, State> table = new ConditionalWeakTable<GameObject, State>();

        /// <summary>True when <paramref name="go"/> has a heading of its own (<paramref name="yaw"/>, degrees).</summary>
        public static bool TryGet(GameObject go, out float yaw)
        {
            yaw = 0f;
            if (go == null || !table.TryGetValue(go, out var s)) return false;
            yaw = s.Yaw;
            return true;
        }

        /// <summary>The heading of <paramref name="go"/>: its own, else the one it stands with now, which becomes its own.</summary>
        public static float Keep(GameObject go)
        {
            if (TryGet(go, out float yaw)) return yaw;
            yaw = Mathf.Repeat(go.transform.eulerAngles.y, 360f);
            Set(go, yaw);
            return yaw;
        }

        /// <summary>Gives <paramref name="go"/> the heading <paramref name="yaw"/> (degrees); any face turn shown ends.</summary>
        public static void Set(GameObject go, float yaw)
        {
            if (go == null) return;
            var s = table.GetOrCreateValue(go);
            s.Yaw = Mathf.Repeat(yaw, 360f);
            s.TurnStart = double.NaN;
        }

        /// <summary>Forgets the heading of <paramref name="go"/> (it is drawn as its places draw it again).</summary>
        public static void Forget(GameObject go)
        {
            if (go != null) table.Remove(go);
        }

        /// <summary>Of a place's two headings along its axis (<paramref name="placeRotation"/> and the same turned 180° about
        /// the vertical), the one nearer <paramref name="current"/>: a load set on a socket, or lifted off a deck onto it, keeps
        /// the end it leads with instead of turning round in the air (a box's footprint is the same either way).</summary>
        public static Quaternion NearerEnd(Quaternion placeRotation, Quaternion current)
        {
            Quaternion turned = Quaternion.Euler(0f, 180f, 0f) * placeRotation;
            return Quaternion.Angle(turned, current) < Quaternion.Angle(placeRotation, current) ? turned : placeRotation;
        }

        /// <summary>The rotation a place gives <paramref name="go"/> where it would give <paramref name="placeRotation"/>: the
        /// place's, with its yaw replaced by the item's own heading when it has one.</summary>
        public static Quaternion InPlace(GameObject go, Quaternion placeRotation)
        {
            if (!TryGet(go, out float yaw)) return placeRotation;
            float placeYaw = placeRotation.eulerAngles.y;
            return Quaternion.Euler(0f, yaw, 0f) * (Quaternion.Inverse(Quaternion.Euler(0f, placeYaw, 0f)) * placeRotation);
        }

        /// <summary>Records a face turn of <paramref name="go"/> to <paramref name="target"/> starting at
        /// <paramref name="start"/> and lasting <paramref name="duration"/> (once per turn: the same start again changes
        /// nothing). Its HEADING becomes the target at once — wherever it goes next, cut short or not, it stands square; the
        /// turn is only displayed (<see cref="Displayed"/>), from what was displayed at the turn's start.</summary>
        public static void BeginTurn(GameObject go, float target, double start, double duration)
        {
            if (go == null) return;
            Keep(go);
            var s = table.GetOrCreateValue(go);
            if (s.TurnStart == start) return;
            float from = Displayed(go, start);
            s.TurnStart = start;
            s.TurnDuration = duration;
            s.TurnFrom = from;
            s.TurnTo = Mathf.Repeat(target, 360f);
            s.Yaw = s.TurnTo;
        }

        /// <summary>True when the face turn starting at <paramref name="start"/> is the last one <paramref name="go"/> was
        /// given (a view that has not drawn since a new step started has not).</summary>
        public static bool HasTurn(GameObject go, double start)
            => go != null && table.TryGetValue(go, out var s) && s.TurnStart == start;

        /// <summary>True while <paramref name="go"/>'s last face turn is under way at <paramref name="now"/>.</summary>
        public static bool InTurn(GameObject go, double now)
            => go != null && table.TryGetValue(go, out var s) && !double.IsNaN(s.TurnStart)
               && now > s.TurnStart && now < s.TurnStart + s.TurnDuration;

        /// <summary>The heading <paramref name="go"/> is DRAWN with at <paramref name="now"/>: during its last face turn the
        /// eased value — a pure function of simulation time (start, duration, from, to), the same whatever the frame rate,
        /// a pause or a capture at any time —, else its heading. It may leave the place that turned it mid-turn and goes on
        /// turning to the end of the turn's time.</summary>
        public static float Displayed(GameObject go, double now)
        {
            if (go == null || !table.TryGetValue(go, out var s)) return go != null ? Mathf.Repeat(go.transform.eulerAngles.y, 360f) : 0f;
            if (double.IsNaN(s.TurnStart) || now >= s.TurnStart + s.TurnDuration) return s.Yaw;
            if (now <= s.TurnStart) return s.TurnFrom;
            return LoadHeading.TurnYaw(s.TurnFrom, s.TurnTo, s.TurnStart, s.TurnDuration, now);
        }

        /// <summary><see cref="BeginTurn"/> then <see cref="Displayed"/>: the yaw to draw <paramref name="go"/> with at
        /// <paramref name="now"/> during the face turn to <paramref name="target"/>.</summary>
        public static float Turning(GameObject go, float target, double start, double duration, double now)
        {
            BeginTurn(go, target, start, duration);
            return Displayed(go, now);
        }

        /// <summary>How far (degrees, 0 … half a step) <paramref name="yaw"/> is from the nearest heading that shows a face
        /// squarely towards <paramref name="referenceYaw"/> (an operator's direction) for a container of
        /// <paramref name="faces"/> faces: 0 = square.</summary>
        public static float OffSquare(float yaw, int faces, float referenceYaw)
        {
            float step = 360f / Mathf.Max(1, faces);
            float d = Mathf.Repeat(yaw - (referenceYaw - 180f), step);
            return Mathf.Min(d, step - d);
        }
    }

    /// <summary>The view of a place that turns a container to present one of its faces (a Picking Station's face turn in
    /// the source-container mode). Read-only.</summary>
    public interface IFacePresentingPlace
    {
        /// <summary>True when <paramref name="item"/>, standing at <paramref name="loadPosition"/> in <paramref name="at"/>
        /// (this view's element or one of its ports), turns or has turned in its present visit: the heading it ends at
        /// (<paramref name="targetYaw"/>, the asked face towards the operator) and the turn's start and duration (simulation
        /// time).</summary>
        bool FaceTurn(SimuLean.Element at, SimuLean.Item item, Vector3 loadPosition, out float targetYaw, out double start, out double duration);
    }
}
