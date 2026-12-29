using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The trailers of a team member that is a whole train (a tractor and its carts in one prefab): each follows the way the
    /// tractor drove, by the trail and the hitches of the milk run's trains (<see cref="MilkRunTrainView"/>), instead of
    /// turning with it as one long body. A trailer is a node of the prefab with one <c>Hitch_Front</c> and one
    /// <c>Hitch_Rear</c> under it, behind a <c>Hitch_Rear</c> of the tractor; the prefab holds the train in a straight line.
    /// What the member carries bends with it: each part of the load goes with the trailer it stands on. View only: for the
    /// traffic the member keeps the length its team declares.
    /// </summary>
    public sealed class TrailerChain
    {
        private sealed class Trailer
        {
            public Transform node;
            public Vector3 restPosition;      // the prefab's straight train, in its parent's frame
            public Quaternion restRotation;
            public float front, length;       // its front hitch's distance behind the member's pivot, hitch to hitch
        }

        private sealed class Part
        {
            public Transform node;
            public Vector3 localPosition;
            public Quaternion localRotation;
            public Trailer on;
        }

        private sealed class Load { public int nodes; public readonly List<Part> parts = new List<Part>(); }

        private readonly Transform member;
        private readonly Quaternion toFacing;   // from the member's turn to the way it drives (its model's yaw offset)
        private readonly List<Trailer> trailers = new List<Trailer>();
        private readonly List<Vector3> trail = new List<Vector3>();
        private readonly float keep;
        private readonly Dictionary<GameObject, Load> loads = new Dictionary<GameObject, Load>();
        private readonly List<GameObject> left = new List<GameObject>();

        private TrailerChain(Transform member, float yawOffset)
        {
            this.member = member;
            toFacing = Quaternion.Euler(0f, -yawOffset, 0f);
            if (!Find(member)) { trailers.Clear(); return; }
            trailers.Sort((a, b) => a.front.CompareTo(b.front));
            float end = trailers[trailers.Count - 1].front + trailers[trailers.Count - 1].length;
            keep = end + 5f;
            trail.Add(member.position - Facing * Vector3.forward * end);
            trail.Add(member.position);
        }

        /// <summary>The trailers of <paramref name="member"/>, standing in the prefab's straight line; null when it has none.</summary>
        public static TrailerChain Of(Transform member, float yawOffset)
        {
            var chain = new TrailerChain(member, yawOffset);
            return chain.trailers.Count > 0 ? chain : null;
        }

        /// <summary>The carts of a train that is one model; empty when <paramref name="member"/>
        /// is none.</summary>
        public static List<Transform> CartsOf(Transform member)
            => Of(member, 0f)?.trailers.ConvertAll(t => t.node) ?? new List<Transform>();

        private Quaternion Facing => member.rotation * toFacing;

        // how far behind the member's pivot a point is, along the way it faces
        private float Behind(Vector3 point) => -(Quaternion.Inverse(Facing) * (point - member.position)).z;

        private bool Find(Transform root)
        {
            bool tractor = false;   // a hitch that is no trailer's: something pulls them
            void Walk(Transform t)
            {
                Transform front = null, rear = null;
                int fronts = 0, rears = 0;
                foreach (var n in t.GetComponentsInChildren<Transform>(true))
                    if (n.name == "Hitch_Front") { front = n; fronts++; }
                    else if (n.name == "Hitch_Rear") { rear = n; rears++; }
                if (t != root && fronts == 1 && rears == 1 && t != front && t != rear)
                {
                    trailers.Add(new Trailer
                    {
                        node = t, restPosition = t.localPosition, restRotation = t.localRotation,
                        front = Behind(front.position), length = Mathf.Max(0.1f, Vector3.Distance(front.position, rear.position)),
                    });
                    return;
                }
                if (t.name == "Hitch_Rear") tractor = true;
                if (fronts + rears == 0) return;
                foreach (Transform c in t) Walk(c);
            }
            Walk(root);
            return tractor && trailers.Count > 0;
        }

        /// <summary>The member passed <paramref name="point"/> (a node of its route a fast clock drove through between two
        /// frames): the trailers go round it too, not straight across the corner.</summary>
        public void Passed(Vector3 point) => MilkRunTrainView.RecordTrail(trail, point, keep);

        /// <summary>Back in the prefab's straight line, and every load as it was made: before the member and its load are
        /// placed as one body, and when the chain is let go.</summary>
        public void Straighten()
        {
            foreach (var t in trailers)
                if (t.node != null) t.node.SetLocalPositionAndRotation(t.restPosition, t.restRotation);
            foreach (var kv in loads)
                foreach (var p in kv.Value.parts)
                    // (a load that is one part whole is placed by the member, or by the place it was set down in)
                    if (p.node != null && kv.Key != null && p.node != kv.Key.transform) p.node.SetLocalPositionAndRotation(p.localPosition, p.localRotation);
        }

        /// <summary>Bends the train — placed straight — along the way the member drove, with what it carries.</summary>
        public void Bend(IReadOnlyList<GameObject> carried)
        {
            MilkRunTrainView.RecordTrail(trail, member.position, keep);
            left.Clear();
            foreach (var kv in loads) if (kv.Key == null || !Holds(carried, kv.Key)) left.Add(kv.Key);
            foreach (var gone in left) loads.Remove(gone);
            for (int i = 0; i < carried.Count; i++) Read(carried[i]);

            Vector3 back = Facing * Vector3.back;
            Quaternion straight = Quaternion.Inverse(Facing);
            foreach (var t in trailers)
            {
                if (t.node == null) continue;
                Vector3 front = MilkRunTrainView.PointBehind(trail, t.front, back);
                Vector3 way = front - MilkRunTrainView.PointBehind(trail, t.front + t.length, back);
                way.y = 0f;
                if (way.sqrMagnitude <= 1e-6f) continue;
                // the turn about the front hitch that takes the straight train's trailer to its place on the trail
                Quaternion turn = Quaternion.LookRotation(way.normalized, Vector3.up) * straight;
                Vector3 hitch = member.position + back * t.front;
                Move(t.node, hitch, front, turn);
                foreach (var l in loads.Values)
                    foreach (var p in l.parts)
                        if (p.on == t && p.node != null) Move(p.node, hitch, front, turn);
            }
        }

        private static void Move(Transform t, Vector3 from, Vector3 to, Quaternion turn)
            => t.SetPositionAndRotation(to + turn * (t.position - from), turn * t.rotation);

        private static bool Holds(IReadOnlyList<GameObject> carried, GameObject load)
        {
            for (int i = 0; i < carried.Count; i++) if (carried[i] == load) return true;
            return false;
        }

        // the parts of a load by the trailer they stand on: read once, and again when something is added to it or taken away
        private void Read(GameObject load)
        {
            int nodes = load.transform.hierarchyCount;
            if (loads.TryGetValue(load, out var known) && known.nodes == nodes) return;
            loads[load] = known = new Load { nodes = nodes };
            Split(load.transform, known.parts);
        }

        // the largest nodes that stand on one trailer whole
        private void Split(Transform node, List<Part> parts)
        {
            var renderers = node.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;
            Trailer on = null;
            bool one = true;
            foreach (var r in renderers)
            {
                var under = Under(Behind(r.bounds.center));
                if (on == null) on = under;
                else if (on != under) { one = false; break; }
            }
            if (!one && node.childCount > 0 && node.GetComponent<Renderer>() == null)
            {
                foreach (Transform c in node) Split(c, parts);
                return;
            }
            parts.Add(new Part { node = node, localPosition = node.localPosition, localRotation = node.localRotation, on = on });
        }

        private Trailer Under(float behind)
        {
            Trailer best = null;
            float bestD = float.MaxValue;
            foreach (var t in trailers)
            {
                float d = Mathf.Abs(behind - t.front - t.length / 2f);
                if (d < bestD) { bestD = d; best = t; }
            }
            return best;
        }
    }
}
