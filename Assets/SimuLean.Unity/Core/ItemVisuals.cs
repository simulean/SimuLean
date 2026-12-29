using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Sizes for placing item visuals without fixed numbers: an element's footprint (its mesh, in its own axes) and the
    /// size of an item's visual. Used by the element views that lay items out (queue, combiner).
    /// </summary>
    public static class ItemVisuals
    {
        /// <summary>The turn of an item lying on an element's flow axis: items travel along their own +Z (as
        /// the library's carriers do), an element's flow runs along its +X (the library's element frame), so an element
        /// that lays its items along its flow (a lane, a stacker's row, a sink's kept items) turns them by this from its
        /// own rotation.</summary>
        public static readonly Quaternion AlongFlow = Quaternion.Euler(0f, 90f, 0f);

        /// <summary>Marks a view fitted into an item's view (a part a paced line's station fits to a vehicle, or the model
        /// shown for it), so the view checks tell it from the item's own body — a fitted part should stay within it. A mark
        /// only: nothing reads it at run time.</summary>
        public sealed class FittedPart : MonoBehaviour { }

        /// <summary>Marks <paramref name="part"/> as fitted into the item view it is a child of (<see cref="FittedPart"/>).</summary>
        public static void MarkFitted(GameObject part)
        {
            if (part != null && part.GetComponent<FittedPart>() == null) part.AddComponent<FittedPart>();
        }

        /// <summary>
        /// The element's footprint (x = width, y = height, z = depth; in its own axes for a single mesh) and the centre of
        /// its top — the element's own mesh, else its largest horizontal part.
        /// </summary>
        public static void Footprint(Component element, out Vector3 size, out Vector3 topCentre)
        {
            var t = element.transform;
            var mf = element.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                Bounds lb = mf.sharedMesh.bounds;
                size = Vector3.Scale(lb.size, t.lossyScale);
                topCentre = t.TransformPoint(new Vector3(lb.center.x, lb.max.y, lb.center.z));
                return;
            }
            // a model of several parts: the work surface is the top of its largest horizontal part (a table top, a pad),
            // not the highest point of the model (a column, a lamp)
            Renderer surface = null;
            float bestArea = -1f;
            foreach (var r in element.GetComponentsInChildren<Renderer>())
            {
                if (r.GetComponentInParent<SElement>() != element as SElement) continue;   // not a nested element's
                float area = r.bounds.size.x * r.bounds.size.z;
                if (area > bestArea) { bestArea = area; surface = r; }
            }
            if (surface != null)
            {
                Bounds sb = surface.bounds;
                size = sb.size;
                topCentre = new Vector3(sb.center.x, sb.max.y, sb.center.z);
                return;
            }
            size = Vector3.zero;
            topCentre = t.position;
        }

        /// <summary>
        /// Height of an item's pivot above the bottom of its visual: placing the pivot this high
        /// over a point puts the item's bottom on it, whatever the model's pivot — half the height for a centred pivot (the
        /// layouts' assumption), 0 for a model with its pivot at the base. Measured with the item standing upright (its
        /// heading kept): an item still pitched by the slope it came along (a dip tank's climb, a ramp) is placed level, and
        /// its tilted box would put the pivot too high above the place.
        /// </summary>
        public static float PivotHeight(GameObject item)
        {
            // a person's pivot is at its feet: its bounds change with the pose it plays (sitting, lying), so measuring
            // them would lift it a little differently every frame; one riding a bed has its origin on the bed's patient
            // socket: the bed alone (which no pose moves) says how high that is above its wheels
            if (item != null && item.GetComponent<PersonAnimator>() is PersonAnimator person)
                return person.Rides && Bounds(ItemCarrier.Of(item).gameObject, out Bounds bed) ? item.transform.position.y - bed.min.y : 0f;
            if (!Bounds(item, out Bounds b)) return 0f;
            var root = item.transform;
            Quaternion untilt = Quaternion.Inverse(Tilt(root.rotation));
            if (Quaternion.Angle(untilt, Quaternion.identity) < 0.01f) return root.position.y - b.min.y;
            // the renderers' own boxes, turned upright about the pivot
            float min = float.PositiveInfinity;
            foreach (var r in item.GetComponentsInChildren<Renderer>())
            {
                if (r.TryGetComponent<TextMesh>(out _)) continue;
                var mf = r is MeshRenderer ? r.GetComponent<MeshFilter>() : null;
                Bounds lb = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : r.localBounds;
                Matrix4x4 m = r.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    min = Mathf.Min(min, (untilt * (m.MultiplyPoint3x4(corner) - root.position)).y);
                }
            }
            return float.IsInfinity(min) ? root.position.y - b.min.y : -min;
        }

        // the pitch and roll of a rotation: what is left once its heading (the turn about the vertical) is taken out
        private static Quaternion Tilt(Quaternion rotation)
        {
            Vector3 f = rotation * Vector3.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 1e-8f)
            {
                // facing straight up or down: the heading from its up
                f = rotation * (Vector3.up * Mathf.Sign(-(rotation * Vector3.forward).y));
                f.y = 0f;
                if (f.sqrMagnitude < 1e-8f) return rotation;
            }
            // upside down (a block turned over) is level too: it lies on what was its top
            Vector3 up = (rotation * Vector3.up).y < -0.7f ? Vector3.down : Vector3.up;
            return rotation * Quaternion.Inverse(Quaternion.LookRotation(f.normalized, up));
        }

        /// <summary>Height of the top of an item's visual above its pivot (where things rest on it).</summary>
        public static float TopAbovePivot(GameObject item)
        {
            if (!Bounds(item, out Bounds b)) return 0f;
            return b.max.y - item.transform.position.y;
        }

        /// <summary>
        /// Where a container item's load rests: its <c>LoadSocket</c> node (the library's pallet, tote and roll cage
        /// mark their deck / inside floor with one), or null. Breadth-first, so the container's own socket wins over the
        /// sockets of items already attached to it.
        /// </summary>
        public static Transform LoadSocket(GameObject item)
        {
            if (item == null) return null;
            var queue = new System.Collections.Generic.Queue<Transform>();
            queue.Enqueue(item.transform);
            while (queue.Count > 0)
            {
                var t = queue.Dequeue();
                if (t != item.transform && t.name == "LoadSocket") return t;
                foreach (Transform c in t) queue.Enqueue(c);
            }
            return null;
        }

        /// <summary>
        /// Gives <paramref name="item"/> a new look: an instance of <paramref name="prefab"/> where
        /// its visual is, which becomes the item's <c>vItem</c>; the former visual is destroyed. Views only.
        /// </summary>
        public static GameObject ReplaceLook(Item item, GameObject prefab, string name)
        {
            if (item == null || prefab == null) return item?.vItem as GameObject;
            var old = item.vItem as GameObject;
            var at = old != null ? old.transform : null;
            var look = Object.Instantiate(prefab, at != null ? at.position : Vector3.zero, at != null ? at.rotation : Quaternion.identity);
            look.SetActive(true);
            look.name = name;
            if (old != null)
            {
                if (old.transform.parent != null) look.transform.SetParent(old.transform.parent, true);
                UnityCompat.DestroyObject(old);
            }
            item.vItem = look;
            return look;
        }

        /// <summary>The box of an item's visual, without the texts over it; false when it has none.</summary>
        public static bool Bounds(GameObject item, out Bounds b)
        {
            b = default;
            if (item == null) return false;
            bool any = false;
            foreach (var r in item.GetComponentsInChildren<Renderer>())
            {
                // a text over the item (its name, ItemLabelView) is not part of its size: it turns with the camera, and a
                // long one is wider than the item
                if (r.TryGetComponent<TextMesh>(out _)) continue;
                if (any) b.Encapsulate(r.bounds);
                else { b = r.bounds; any = true; }
            }
            return any;
        }

        /// <summary>The size of an item's visual (its renderers' bounds, without the texts over it), zero when it has none.</summary>
        public static Vector3 SizeOf(GameObject item) => Bounds(item, out Bounds b) ? b.size : Vector3.zero;

        /// <summary>The size of a prefab as it is drawn (its meshes, LOD0, times the root's scale), as (width, height,
        /// length) in metres rounded to 0.1 mm, or null when it has no mesh. What an element's extractor writes so that the
        /// items it creates get the size of their 3D model where their labels set none (source, replenisher, pick face).</summary>
        public static double[] ModelSize(GameObject prefab)
        {
            double[] size = ModelSize(prefab, Quaternion.identity);
            double floor = LoadFloor(prefab);
            return size == null || !(floor > 0) ? size : new[] { size[0], size[1], size[2], floor };
        }

        /// <summary>A walled container's inside floor above its bottom (its <c>LoadSocket</c> more than 5 cm below its top:
        /// a tote, a roll cage; the Combiner packs inside it), in metres rounded to 0.1 mm; 0 = its load rests on its top (a
        /// pallet) or it has no socket. The item label <c>loadFloor</c>.</summary>
        public static double LoadFloor(GameObject prefab)
        {
            Transform socket = prefab != null ? LoadSocket(prefab) : null;
            if (socket == null) return 0;
            Bounds b = ModularKit.LocalBounds(prefab);
            float scale = Mathf.Abs(prefab.transform.localScale.y);
            float y = prefab.transform.InverseTransformPoint(socket.position).y;
            float bottom = b.min.y, top = b.max.y;
            return top - y > 0.05f / scale && y > bottom ? System.Math.Round((y - bottom) * scale, 4) : 0;
        }

        /// <summary><see cref="ModelSize(GameObject)"/> of the prefab turned by <paramref name="turn"/> (the box around it,
        /// e.g. a pick face's piece rotation that lays a wheel flat).</summary>
        public static double[] ModelSize(GameObject prefab, Quaternion turn)
        {
            if (prefab == null) return null;
            Vector3 s = Vector3.Scale(ModularKit.LocalBounds(prefab).size, prefab.transform.localScale);
            Matrix4x4 r = Matrix4x4.Rotate(turn);
            var size = new double[3];
            for (int i = 0; i < 3; i++)
                size[i] = System.Math.Round(Mathf.Abs(r[i, 0]) * Mathf.Abs(s.x) + Mathf.Abs(r[i, 1]) * Mathf.Abs(s.y)
                                            + Mathf.Abs(r[i, 2]) * Mathf.Abs(s.z), 4);
            return size[0] > 0 || size[1] > 0 || size[2] > 0 ? size : null;
        }
    }
}
