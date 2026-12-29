using System.Collections.Generic;
using SimuLean.Unity.Naval;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A turning station's view: while a station (MultiServer) processes an item, the item rolls about its long
    /// horizontal axis by <see cref="angle"/> (a sub-block turned over for the welding of its other side), in step with
    /// the process time; it leaves turned. With an <see cref="axisHeight"/> it is lifted to it first and set down after, by the
    /// <see cref="UnityBlockTurner"/> beside it when there is one; without, it rolls where it lies. Put it on the station; the
    /// station keeps placing the item. View only.
    /// </summary>
    [AddComponentMenu("SimuLean/Visuals/Block Turn View")]
    [DefaultExecutionOrder(50)]   // after the station has placed the item this frame
    public class BlockTurnView : MonoBehaviour
    {
        [Tooltip("Roll over the process (degrees).")]
        public float angle = 180f;
        [Tooltip("Height over the station of the axis a block is turned about (m): it is lifted there, rolled about the station's X and " +
                 "set down. 0 = it rolls about its own long axis where it lies.")]
        [Min(0f)] public float axisHeight;

        /// <summary>The parts of the process a block is lifted and set down in, when it is lifted.</summary>
        public const float LiftShare = 0.2f;

        private struct Turned
        {
            public Transform T;
            public Quaternion Start;
            public Vector3 Axis, Centre, ToCentre;      // the axis in the item's frame; its middle, and from its pivot to it
            public float Length, Breadth, Height;
        }

        private SElement element;
        private UnityBlockTurner turner;
        private readonly Dictionary<Item, Turned> turning = new Dictionary<Item, Turned>();
        private readonly List<Item> left = new List<Item>();

        private void Awake() => element = GetComponent<SElement>();

        private void LateUpdate()
        {
            if (element == null || UnitySimClock.Instance == null || !(element.GetElement() is MultiServer ms)) return;
            Turn(ms, UnitySimClock.Instance.SmoothSimTime, Time.deltaTime);
        }

        /// <summary>Poses the station's items at sim time <paramref name="now"/>, <paramref name="seconds"/> of the picture
        /// after the last call (the view's step; public for tests).</summary>
        public void Turn(MultiServer ms, float now, float seconds = 0f)
        {
            if (turner == null) TryGetComponent(out turner);
            bool holds = false;
            left.Clear();
            left.AddRange(turning.Keys);
            foreach (var sp in ms.workInProgress)
            {
                var item = sp?.theItem;
                if (item == null || !(item.vItem is GameObject go) || go == null || sp.GetState() != ElementState.PROCESSING) continue;
                left.Remove(item);
                if (!turning.TryGetValue(item, out var s)) turning[item] = s = Take(go);
                float p = sp.lastDelay > 0 ? Mathf.Clamp01((now - (float)sp.loadTime) / (float)sp.lastDelay) : 1f;
                float lifted = 0f, rolled = p;
                if (axisHeight > 0f)
                {
                    lifted = Mathf.SmoothStep(0f, 1f, Mathf.Min(p, 1f - p) / LiftShare);
                    rolled = Mathf.SmoothStep(0f, 1f, (p - LiftShare) / (1f - 2f * LiftShare));
                }
                var roll = Quaternion.AngleAxis(angle * rolled, s.Axis);
                go.transform.rotation = s.Start * roll;
                if (axisHeight <= 0f) continue;
                Vector3 middle = s.Centre;
                middle.y = Mathf.Lerp(middle.y, transform.position.y + axisHeight, lifted);
                go.transform.position = middle - s.Start * roll * Quaternion.Inverse(s.Start) * s.ToCentre;
                if (turner == null || holds) continue;          // its towers hold one block at a time
                turner.Hold(s.Length, s.Breadth, s.Height, middle.y - transform.position.y, angle * rolled, seconds);
                holds = true;
            }
            foreach (var item in left)                          // left the process: fully turned
            {
                var s = turning[item];
                if (s.T != null) s.T.rotation = s.Start * Quaternion.AngleAxis(angle, s.Axis);
                turning.Remove(item);
            }
            if (!holds && turner != null) turner.Release(seconds);
        }

        // the item as it lies before its turn
        private Turned Take(GameObject go)
        {
            var t = go.transform;
            if (turner != null)
            {
                // the crane may leave it still swinging: between the towers it lies square to them
                float yaw = Vector3.SignedAngle(transform.right, Vector3.ProjectOnPlane(t.right, Vector3.up), Vector3.up);
                t.rotation = Quaternion.AngleAxis(Mathf.Round(yaw / 90f) * 90f - yaw, Vector3.up) * t.rotation;
            }
            ItemVisuals.Bounds(go, out Bounds box);
            Vector3 toCentre = box.center - t.position, centre = box.center;
            if (turner != null)
            {
                Vector3 off = transform.InverseTransformPoint(centre);
                if (Mathf.Abs(off.x) < turner.blockLength / 2f) centre = transform.TransformPoint(0f, UnityBlockTurner.Rest + box.size.y / 2f, 0f);
            }
            Vector3 along = axisHeight > 0f ? transform.right : box.size.x >= box.size.z ? Vector3.right : Vector3.forward;
            return new Turned
            {
                T = t, Start = t.rotation, Axis = t.InverseTransformDirection(along), Centre = centre, ToCentre = toCentre,
                Length = Mathf.Abs(along.x) > 0.7f ? box.size.x : box.size.z, Breadth = Mathf.Abs(along.x) > 0.7f ? box.size.z : box.size.x, Height = box.size.y,
            };
        }
    }
}
