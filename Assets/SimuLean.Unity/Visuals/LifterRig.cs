using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A part of a model that lifts loads on ropes — a quay crane's portal trolley with its head block and spreader: the
    /// part named travels across its parent's horizontal plane (the trolley), a descendant whose name ends in <c>Head</c>
    /// goes down below it (the head block and spreader), one ending in <c>Ropes</c> stretches along its Y as the head goes
    /// down (modelled as long as from its pivot to the head's at rest) and one ending in <c>HookSocket</c> is where the load's
    /// top hangs (else the head's pivot, else the part's). Without a head the whole part goes down. Drawing only: it is put
    /// where a hand-over needs it (<see cref="RideSocketLayout"/>), the model's time is the model's.
    /// </summary>
    public sealed class LifterRig
    {
        private readonly Transform part, head, ropes, hook, frame;
        private readonly Vector3 partRest, headRest, ropesScale, hookRestLocal;
        private readonly float ropesLength;

        private LifterRig(Transform part, Transform head, Transform ropes, Transform hook)
        {
            this.part = part; this.head = head; this.ropes = ropes; this.hook = hook;
            frame = part.parent;
            partRest = part.localPosition;
            if (head != null) headRest = head.localPosition;
            if (ropes != null) ropesScale = ropes.localScale;
            hookRestLocal = Local(HookPoint.position);
            ropesLength = ropes != null && head != null ? Vector3.Dot(Local(ropes.position) - Local(head.position), Vector3.up) : 0f;
        }

        /// <summary>The part that travels (the trolley).</summary>
        public Transform Part => part;
        /// <summary>The part that goes down below it (null: the whole part goes down).</summary>
        public Transform Head => head;
        /// <summary>Where the load's top hangs, now.</summary>
        public Vector3 HookWorld => HookPoint.position;

        private Transform HookPoint => hook != null ? hook : head != null ? head : part;

        private Vector3 Local(Vector3 world) => frame != null ? frame.InverseTransformPoint(world) : world;
        private Vector3 World(Vector3 local) => frame != null ? frame.TransformPoint(local) : local;

        // one rig per part: two buffers riding one crane drive the same lifter, and its rest is read once
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Transform, LifterRig> rigs =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Transform, LifterRig>();

        /// <summary>The lifter named <paramref name="name"/> under <paramref name="root"/>, its rest read in the pose it
        /// stands in when first asked for (the same rig for every caller); null when there is no such part.</summary>
        public static LifterRig Find(Transform root, string name)
        {
            if (root == null || string.IsNullOrWhiteSpace(name)) return null;
            Transform part = FindDeep(root, name.Trim());
            if (part == null) return null;
            if (rigs.TryGetValue(part, out var known)) return known;
            var rig = Build(part);
            rigs.Add(part, rig);
            return rig;
        }

        private static LifterRig Build(Transform part)
        {
            Transform head = null, ropes = null, hook = null;
            foreach (Transform t in part.GetComponentsInChildren<Transform>(true))
            {
                if (t == part) continue;
                if (head == null && t.name.EndsWith("Head", System.StringComparison.Ordinal)) head = t;
                else if (ropes == null && t.name.EndsWith("Ropes", System.StringComparison.Ordinal)) ropes = t;
                else if (hook == null && t.name.EndsWith("HookSocket", System.StringComparison.Ordinal)) hook = t;
            }
            return new LifterRig(part, head, ropes, hook);
        }

        /// <summary>Where the hook hangs at rest (hoisted) over the plan of <paramref name="world"/>.</summary>
        public Vector3 HoistedOver(Vector3 world)
        {
            Vector3 l = Local(world);
            return World(new Vector3(l.x, hookRestLocal.y, l.z));
        }

        /// <summary>The frame a hand-over last put the hook (<see cref="SetHook"/> with <c>driven</c>): two buffers riding one
        /// member share the lifter, and one with no hand-over hoists it only when neither drew it.</summary>
        public int DrivenFrame { get; private set; } = int.MinValue;

        /// <summary>Puts the hook at <paramref name="world"/>: the part over it (in its parent's horizontal plane), the head
        /// down to it (never above its rest), the ropes stretched with it. <paramref name="driven"/>: by a hand-over
        /// (<see cref="DrivenFrame"/>).</summary>
        public void SetHook(Vector3 world, bool driven = true)
        {
            if (driven) DrivenFrame = Time.frameCount;
            Vector3 d = Local(world) - hookRestLocal;
            float drop = Mathf.Max(0f, -d.y);
            if (head == null)
            {
                part.localPosition = partRest + new Vector3(d.x, -drop, d.z);
                return;
            }
            part.localPosition = partRest + new Vector3(d.x, 0f, d.z);
            Vector3 down = frame != null ? frame.TransformVector(Vector3.down * drop) : Vector3.down * drop;
            head.localPosition = headRest + (head.parent != null ? head.parent.InverseTransformVector(down) : down);
            if (ropes != null && ropesLength > 1e-3f)
                ropes.localScale = new Vector3(ropesScale.x, ropesScale.y * (ropesLength + drop) / ropesLength, ropesScale.z);
        }

        /// <summary>Back to its rest pose.</summary>
        public void Rest() => SetHook(World(hookRestLocal), driven: false);

        private static Transform FindDeep(Transform root, string n)
        {
            if (root.name == n) return root;
            foreach (Transform c in root) { var r = FindDeep(c, n); if (r != null) return r; }
            return null;
        }
    }
}
