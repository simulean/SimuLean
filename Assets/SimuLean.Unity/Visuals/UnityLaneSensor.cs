using System.Collections.Generic;
using System.Linq;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A photo-eye on a conveyor lane (a child of a <see cref="UnityLengthLimitedQueue"/>): its name, its distance from the
    /// lane's entry, the parallel lane it watches and its jam time — what the lane extractor writes as the lane's
    /// <c>sensors[i]</c>, so a reaction filtered by <c>sensor</c> and <c>eye('Lane', 'name')</c> read it. Drawn as two posts
    /// either side of the lane at that distance (snapped onto the lane's drawn path) and an LED on one of them: green clear,
    /// red blocked, amber jammed (read from the lane's sensor in a run; grey outside one). The marker is a view of the
    /// setting: moving it does not move the eye, the distance does. Read only in a run.
    /// </summary>
    [ExecuteAlways]
    public class UnityLaneSensor : MonoBehaviour
    {
        [Tooltip("Its name, unique on the lane: a reaction's Sensor filter and eye('Lane', 'name') name it.")]
        public string sensorName = "Eye";
        [Tooltip("Distance from the lane's entry (m).")]
        [Min(0f)] public float distance = 1f;
        [Tooltip("The parallel lane it watches (0 = the first).")]
        [Min(0)] public int lane;
        [Tooltip("Blocked this long without a break signals a jam (EyeJammed); 0 = no jam signal.")]
        [Min(0f)] public float jamTime;

        /// <summary>The LED's colours: clear, blocked, jammed, outside a run.</summary>
        public static readonly Color Clear = new Color(0.15f, 0.85f, 0.25f), Blocked = new Color(0.95f, 0.15f, 0.1f),
                                     Jammed = new Color(1f, 0.65f, 0.05f), Idle = new Color(0.45f, 0.47f, 0.5f);

        private const string LedName = "LED";
        private static Material postMat, ledMat;
        private MaterialPropertyBlock block;
        // read in a run, resolved once per binding of the lane (the LED is set every frame from them)
        private UnityLengthLimitedQueue boundLane;
        private LengthLimitedQueue boundQueue;
        private int boundIndex = -1;
        private MeshRenderer ledRenderer;
        private Color shown;

        /// <summary>The lane it is on (its parent), or null.</summary>
        public UnityLengthLimitedQueue Lane => transform.parent != null ? transform.parent.GetComponentInParent<UnityLengthLimitedQueue>() : null;

        /// <summary>Its setting as the lane's <c>sensors[i]</c>.</summary>
        public LaneSensorSettings ToSettings()
            => LaneSensorSettings.Of(string.IsNullOrWhiteSpace(sensorName) ? name : sensorName.Trim(), distance, lane, jamTime);

        /// <summary>The LED colour now: from the lane's sensor in a run (amber jammed, red blocked, green clear), grey outside one.</summary>
        public Color LedColour()
        {
            var q = Lane != null ? Lane.Queue : null;
            if (q == null) return Idle;
            int i = q.SensorIndex(ToSettings().Name);
            if (i < 0) return Idle;
            var s = q.Sensors[i];
            return s.Jammed ? Jammed : s.Blocked ? Blocked : Clear;
        }

        /// <summary>Puts the marker at its distance on the lane's drawn path (its posts either side of the lane) and builds
        /// its parts when missing. Visual only.</summary>
        public void Snap()
        {
            var l = Lane;
            if (l == null) return;
            float length = (float)Mathf.Max(0.01f, (float)SafeLength(l));
            l.PoseOnLane(lane, Mathf.Clamp(length - distance, 0f, length), out Vector3 p, out Quaternion r);
            transform.SetPositionAndRotation(p, r * Quaternion.Inverse(ItemVisuals.AlongFlow));
            BuildParts(l);
        }

        private double SafeLength(UnityLengthLimitedQueue l)
        {
            var lengths = l.GetLaneLengths();
            return lane < lengths.Length ? lengths[lane] : lengths[lengths.Length - 1];
        }

        // two posts across the lane (its frame: flow +X, the lane's front −Z) from the floor to above the bed, an LED on the far one
        private void BuildParts(UnityLengthLimitedQueue l)
        {
            float half = HalfWidth(l) + 0.05f;
            float h = transform.position.y - l.transform.position.y;   // the marker (on the drawn path) above the lane's base
            float top = Mathf.Max(0.2f, h + 0.15f);                     // the posts' height from the floor
            Part("Post_Front", new Vector3(0.04f, top, 0.04f), new Vector3(0f, top / 2f - h, -half), PostMat);
            Part("Post_Back", new Vector3(0.04f, top, 0.04f), new Vector3(0f, top / 2f - h, half), PostMat);
            Part(LedName, new Vector3(0.05f, 0.04f, 0.05f), new Vector3(0f, top - h + 0.02f, half), LedMat);
        }
        private float HalfWidth(UnityLengthLimitedQueue l)
        {
            var bed = l.ShapedBed(lane);
            if (bed != null) return bed.width / 2f;
            foreach (Transform c in l.transform)
                if (c.TryGetComponent(out UnityRollerConveyor r)) return r.width / 2f;
            return Mathf.Max(0.2f, l.laneSpacing * 0.4f);
        }

        private void Part(string partName, Vector3 size, Vector3 at, Material mat)
        {
            var t = transform.Find(partName);
            if (t == null)
            {
                t = new GameObject(partName).transform;
                t.SetParent(transform, false);
                t.gameObject.AddComponent<MeshFilter>();
                t.gameObject.AddComponent<MeshRenderer>();
            }
            t.localPosition = at;
            t.localRotation = Quaternion.identity;
            var mf = t.GetComponent<MeshFilter>();
            // a part's mesh is a box of its size, never changed in place: eyes may share one (a copied eye keeps its
            // original's while the size fits). A new size gets a new box; the old one is destroyed only when no other part
            // draws it
            var old = mf.sharedMesh;
            if (old == null || old.bounds.size != size)
            {
                mf.sharedMesh = ConveyorSweepMesh.Box(size);
                mf.sharedMesh.name = partName;
                if (old != null && old.name == partName && !UnityCompat.FindAll<MeshFilter>(true).Any(f => f != null && f.sharedMesh == old))
                    UnityCompat.DestroyObject(old);
            }
            t.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private static Material PostMat => postMat != null ? postMat
            : (postMat = RollerConveyorMesh.CreateMaterial("LaneSensorPost(default)", new Color(0.75f, 0.76f, 0.78f), 0.6f, 0.5f));
        private static Material LedMat => ledMat != null ? ledMat
            : (ledMat = RollerConveyorMesh.CreateMaterial("LaneSensorLed(default)", Color.white, 0f, 0.8f));

        // placed and built while editing only: a run never adds components
        private void OnEnable()
        {
            if (!Application.isPlaying) Snap();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this == null || Application.isPlaying || UnityEditor.EditorUtility.IsPersistent(this)) return;
                Snap();
            };
        }
#endif

        // the LED follows the eye's state (read only; the lane, its sensor index and the LED resolved once per binding)
        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            if (boundLane == null) boundLane = Lane;
            var q = boundLane != null ? boundLane.Queue : null;
            if (q != boundQueue || ledRenderer == null)
            {
                boundQueue = q;
                boundIndex = q != null ? q.SensorIndex(ToSettings().Name) : -1;
                var led = transform.Find(LedName);
                ledRenderer = led != null ? led.GetComponent<MeshRenderer>() : null;
                shown = new Color(-1f, -1f, -1f);
                if (ledRenderer == null) return;
            }
            Color c = Idle;
            if (boundQueue != null && boundIndex >= 0 && boundIndex < boundQueue.Sensors.Count)
            {
                var s = boundQueue.Sensors[boundIndex];
                c = s.Jammed ? Jammed : s.Blocked ? Blocked : Clear;
            }
            if (c == shown) return;
            shown = c;
            var mr = ledRenderer;
            if (block == null) block = new MaterialPropertyBlock();
            mr.GetPropertyBlock(block);
            block.SetColor("_BaseColor", c);
            block.SetColor("_Color", c);
            block.SetColor("_EmissionColor", c * 1.5f);
            mr.SetPropertyBlock(block);
        }

        /// <summary>The photo-eyes of a lane in hierarchy order (its children's), as its <c>sensors</c>.</summary>
        public static List<LaneSensorSettings> Of(UnityLengthLimitedQueue l)
        {
            var list = new List<LaneSensorSettings>();
            if (l == null) return list;
            foreach (var s in l.GetComponentsInChildren<UnityLaneSensor>(true))
                if (s != null && s.Lane == l) list.Add(s.ToSettings());
            return list;
        }
    }
}
