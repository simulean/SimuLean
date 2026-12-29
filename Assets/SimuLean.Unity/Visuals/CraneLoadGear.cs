using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// What hangs between a crane's hook and a long, wide load: a finish of the crane (<see cref="CraneViewOptions.loadGear"/>,
    /// <see cref="UnityOverheadCrane.loadGear"/>), not another crane — the Shipbuilding pack's <c>SpreaderBeam</c>. Its model has
    /// the pivot at the hook point and the nodes <c>LoadSocket</c> (a load's top), <c>Sling_1..4</c> (the slings' upper ends,
    /// their mesh 1 m long down local −Y) and <c>Clamp_1..4</c> (at the slings' lower ends).
    /// <para>While the crane takes, carries and sets down a load, the beam turns along it and each sling reaches one of the
    /// load's lift points: its nodes <c>Lug_1..4</c>, else four points on its top. Without a load the slings hang straight.
    /// View only: the engine's times and places do not change.</para>
    /// </summary>
    [AddComponentMenu("")]
    public class CraneLoadGear : MonoBehaviour
    {
        /// <summary>The library's load gears, offered as the finish of a hall crane team: name and model id
        /// (<see cref="LibraryModels"/>; one whose pack is not installed is not offered).</summary>
        public static readonly (string name, string model)[] Library = { ("Spreader Beam", "CraneLoadGear/SpreaderBeam.fbx") };

        /// <summary>A clamp's length along its sling (m): the rope ends this far before the lift point.</summary>
        public const float ClampLength = 0.34f;
        const float RopeOverlap = 0.02f;
        const float TopShare = 0.3f;      // a load without lugs: held at this share of its size from its centre

        private readonly Transform[] slings = new Transform[4], clamps = new Transform[4];
        private readonly Vector3[] tops = new Vector3[4], rest = new Vector3[4];
        private readonly Vector3[] targets = new Vector3[4];
        private Transform load;
        private readonly List<Transform> lugs = new List<Transform>();
        private float restYaw, drop;
        private bool ready;

        /// <summary>From the hook point down to a load's top (m).</summary>
        public float Drop { get { Resolve(); return drop; } }

        /// <summary>The slings' lower ends now (world), in the order of <c>Sling_1..4</c>.</summary>
        public Vector3 SlingEnd(int i) => clamps[i].position;

        /// <summary>Hangs an instance of <paramref name="prefab"/> on <paramref name="hook"/>; null when it is no load gear.</summary>
        public static CraneLoadGear Mount(GameObject prefab, Transform hook)
        {
            if (prefab == null || hook == null) return null;
            var go = Instantiate(prefab, hook, false);
            go.name = prefab.name;
            go.transform.localPosition = Vector3.zero;
            var gear = go.GetComponent<CraneLoadGear>();
            if (gear == null) gear = go.AddComponent<CraneLoadGear>();
            if (gear.Resolve()) return gear;
            Debug.LogWarning($"[SimuLean] '{prefab.name}' is no crane load gear: it needs the nodes LoadSocket, Sling_1..4 and Clamp_1..4.", hook);
            UnityCompat.DestroyObject(go);
            return null;
        }

        // The nodes are found again after a scene load or a script reload: only the instance is saved.
        private bool Resolve()
        {
            if (ready) return true;
            var socket = ModularKit.FindDeep(transform, "LoadSocket");
            if (socket == null) return false;
            for (int i = 0; i < 4; i++)
            {
                slings[i] = ModularKit.FindDeep(transform, $"Sling_{i + 1}");
                clamps[i] = ModularKit.FindDeep(transform, $"Clamp_{i + 1}");
                if (slings[i] == null || clamps[i] == null) return false;
                tops[i] = transform.InverseTransformPoint(slings[i].position);
            }
            drop = -transform.InverseTransformPoint(socket.position).y;
            for (int i = 0; i < 4; i++) rest[i] = new Vector3(tops[i].x, -drop, tops[i].z);
            restYaw = transform.eulerAngles.y;
            ready = true;
            Release();
            return true;
        }

        /// <summary>No load: the slings hang straight, the beam keeps the heading it had.</summary>
        public void Release()
        {
            if (!Resolve()) return;
            load = null;
            transform.rotation = Quaternion.Euler(0f, restYaw, 0f);
            Pose(rest);
        }

        /// <summary>Reaches for <paramref name="item"/>: from hanging free (<paramref name="reach"/> 0) to holding it (1).</summary>
        public void Hold(GameObject item, float reach)
        {
            if (!Resolve()) return;
            if (item == null || reach <= 0f) { Release(); return; }
            if (load != item.transform) { load = item.transform; lugs.Clear(); }
            if (!LiftPoints(item)) { Release(); return; }

            // the beam along the longer side of the points, the nearer way round
            Vector3 a = Flat(targets[1] - targets[0]), b = Flat(targets[2] - targets[0]);
            float yaw = LoadHeading.YawOf(a.sqrMagnitude >= b.sqrMagnitude ? a : b) - 90f;
            yaw = restYaw + Mathf.DeltaAngle(0f, 2f * (yaw - restYaw)) * 0.5f;
            if (reach >= 1f) restYaw = yaw;
            transform.rotation = Quaternion.Euler(0f, Mathf.Lerp(restYaw, yaw, reach), 0f);

            var local = targets.Select(transform.InverseTransformPoint).OrderBy(p => p.x).ToArray();
            var ends = new Vector3[4];
            for (int side = 0; side < 2; side++)
            {
                var pair = local.Skip(2 * side).Take(2).OrderBy(p => p.z).ToArray();
                var own = Enumerable.Range(0, 4).Where(i => tops[i].x > 0f == (side == 1)).OrderBy(i => tops[i].z).ToArray();
                for (int k = 0; k < 2; k++) ends[own[k]] = Vector3.Lerp(rest[own[k]], pair[k], reach);
            }
            Pose(ends);
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        // The load's lift points (world) into targets: its active Lug_1..4, else four points on the top of its box. A load whose
        // look changed while it stood at a station has other nodes: they are searched again when one is gone.
        private bool LiftPoints(GameObject item)
        {
            if (lugs.Count == 0 || lugs.Any(l => l == null || !l.gameObject.activeInHierarchy))
            {
                lugs.Clear();
                for (int i = 1; i <= 4; i++)
                {
                    var lug = item.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == $"Lug_{i}");
                    if (lug != null) lugs.Add(lug);
                }
            }
            if (lugs.Count == 4)
            {
                for (int i = 0; i < 4; i++) targets[i] = lugs[i].position;
                return true;
            }
            lugs.Clear();
            var renderers = item.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return false;
            var box = renderers[0].bounds;
            foreach (var r in renderers) box.Encapsulate(r.bounds);
            for (int i = 0; i < 4; i++)
                targets[i] = new Vector3(box.center.x + (i % 2 == 0 ? -1 : 1) * TopShare * box.size.x, box.max.y,
                                         box.center.z + (i < 2 ? -1 : 1) * TopShare * box.size.z);
            return true;
        }

        private void Pose(Vector3[] ends)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector3 way = ends[i] - tops[i];
                float length = way.magnitude;
                var turn = length > 1e-4f ? Quaternion.FromToRotation(Vector3.down, way / length) : Quaternion.identity;
                slings[i].localPosition = tops[i];
                slings[i].localRotation = turn;
                slings[i].localScale = new Vector3(1f, Mathf.Max(0.01f, length - ClampLength + RopeOverlap), 1f);
                clamps[i].localPosition = ends[i];
                clamps[i].localRotation = turn;
            }
        }
    }
}
