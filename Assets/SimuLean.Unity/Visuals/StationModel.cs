using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The 3D model of a station element, chosen from a list (the object's shape): e.g. a MultiServer
    /// shown as the library's CNC machine or as the classic workstation, or your own model in <see cref="custom"/>.
    /// The chosen model is a child named <c>Model</c>, placed in edit mode (the element is visible as soon as it is
    /// dragged into the scene). Its places (<see cref="ServicePlaces"/>) are where the element's items and staff go: by the
    /// <see cref="ServiceRule"/> for the elements it draws (Multi-Server, Queue, Delay, Agenda); for any other (a Source's
    /// door, a picking or unpacking station) the item position (<c>inItemPosition</c> / <c>itemPosition</c>) is bound to its
    /// first occupant place unless you set your own. View only: it never changes the model's parameters.
    /// <para>The <see cref="look"/> can also be <see cref="Look.Virtual"/> — a step done
    /// elsewhere or not face to face (a test at home, a report written later, a phone review): no model, a translucent
    /// marker on the floor with an optional caption — or <see cref="Look.None"/> (nothing drawn). Both hide the element's
    /// own model (its renderers); the marker is rebuilt when enabled and never saved.</para>
    /// <para>The element prefab's generic stand-in (its <c>StandIn</c> child, the workstation it is drawn as) shows only while
    /// the look is Model and no model is chosen: an element with its own model, a custom one, or none, never shows both.</para>
    /// <para>Where the element's own object is a shape (the pad of a Queue, a Source or a Sink) its scale would flatten the
    /// model: the <c>Model</c> child undoes that scale and the model stands inside it at its own size
    /// (<see cref="ModelRoot"/>), on the element's floor point. A Source's or a Sink's shape then steps aside, as a stand-in
    /// does; a Queue's pad, where its items stand, keeps its own switch.</para>
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [AddComponentMenu("SimuLean/Visuals/Station Model")]
    public class StationModel : MonoBehaviour
    {
        /// <summary>What the station shows.</summary>
        public enum Look
        {
            /// <summary>The chosen model (an option or <see cref="custom"/>).</summary>
            Model,
            /// <summary>A virtual step: a translucent marker on the floor and a caption, no model.</summary>
            Virtual,
            /// <summary>Nothing (the items, labels and counters only).</summary>
            None
        }

        [Serializable]
        public class Option
        {
            public string name;
            public GameObject model;
        }

        [Tooltip("The models this station can show.")]
        public List<Option> options = new List<Option>();
        [Tooltip("The option shown.")]
        [Min(0)] public int selected;
        [Tooltip("Your own model (a prefab or an FBX): shown instead of the options when set.")]
        public GameObject custom;
        // Applies to the chosen model (the Model child) only: a kit piece placed under the station is decoration with its
        // own HiddenModelParts, since the station neither builds nor rebuilds it.
        [Tooltip("Parts of the model to hide, by name (any depth; a part's levels of detail go with it): e.g. a tunnel's Roof " +
                 "and Glazing so the item inside shows. Kept when the model is rebuilt. Pieces placed under the station keep " +
                 "their own hiddenParts.")]
        public List<string> hiddenParts = new List<string>();

        /// <summary>The fields that change the model shown: setting one rebuilds it (the agent commands).</summary>
        public static readonly HashSet<string> LookFields = new HashSet<string>(StringComparer.Ordinal)
            { "options", "selected", "custom", "modelYaw", "hiddenParts" };
        [Tooltip("Turn of the model about the vertical (degrees), e.g. a door crossed along the flow (+X) instead of facing " +
                 "the front. Its sockets turn with it.")]
        public float modelYaw;

        [Tooltip("Model: the chosen model. Virtual: a step done elsewhere or not face to face — a translucent marker on the " +
                 "floor with a caption. None: nothing drawn. Virtual and None also hide the element's own model.")]
        public Look look = Look.Model;
        [Tooltip("Virtual look: size of the marker on the floor (X, Z in m).")]
        public Vector2 virtualSize = new Vector2(1.6f, 1.2f);
        [Tooltip("Virtual look: the caption on the marker (e.g. 'At home', 'Not face to face'); empty = none.")]
        public string virtualCaption = "";
        [Tooltip("Virtual look: the marker's colour (its alpha is the fill's).")]
        public Color virtualColor = new Color(0.20f, 0.55f, 0.75f, 0.22f);

        public const string VirtualChild = "VirtualMarker";
        /// <summary>The element's generic stand-in (the workstation an element prefab is drawn as until it gets a model): shown
        /// only while the look is Model and no model is chosen.</summary>
        public const string StandInChild = "StandIn";

        /// <summary>The element's stand-in (its <c>StandIn</c> child), or null.</summary>
        public Transform StandIn => transform.Find(StandInChild);

        /// <summary>The stand-in shows: the look is Model and no option or custom model is chosen.</summary>
        public bool ShowsStandIn => look == Look.Model && Chosen == null;

        /// <summary>The element fields an item position is bound to (elements the service rule does not draw).</summary>
        public static readonly string[] ItemPositionFields = { "inItemPosition", "itemPosition" };
        public const string ModelChild = "Model";

        [SerializeField, HideInInspector] private GameObject shownSource;

        /// <summary>The model to show: <see cref="custom"/>, else the selected option (none unless the look is Model).</summary>
        public GameObject Chosen => look != Look.Model ? null : custom != null ? custom
            : options != null && selected >= 0 && selected < options.Count ? options[selected].model : null;

        /// <summary>The model instance (the <c>Model</c> child), or null.</summary>
        public Transform Instance => transform.Find(ModelChild);

        /// <summary>The child of <see cref="Instance"/> that is the model, when the Model child undoes the element's scale.</summary>
        public const string AtItsSizeChild = "ModelAtItsSize";

        /// <summary>The model undoes the scale of the element, whose own object is a shape.</summary>
        public bool AtItsSize => Instance is Transform i && i != null && i.Find(AtItsSizeChild) != null;

        /// <summary>The root of the model itself: <see cref="Instance"/>, or what it holds when it undoes the element's scale; or null.</summary>
        public Transform ModelRoot
        {
            get
            {
                var i = Instance;
                var inner = i != null ? i.Find(AtItsSizeChild) : null;
                return inner != null ? inner : i;
            }
        }

        /// <summary>The station whose model (<see cref="Instance"/>, rebuilt from <see cref="Chosen"/>) <paramref name="t"/> is
        /// or is inside, or null. Other children of a station — kit pieces or models placed under it so they move with it —
        /// are not its model: they keep their own <see cref="HiddenModelParts"/>.</summary>
        public static StationModel OwnerOfModelPart(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
            {
                var sm = p.parent != null && p.name == ModelChild ? p.parent.GetComponent<StationModel>() : null;
                if (sm != null && sm.Instance == p) return sm;
            }
            return null;
        }

        /// <summary>The first occupant place of the shown model, or null.</summary>
        public Transform Socket() => Instance != null ? ServicePlaces.Of(Instance).First(PlaceRole.Occupant) : null;

        /// <summary>A named node of <paramref name="element"/>: a child of that name (the user's own, first), else one of
        /// its shown model's; null when there is none. Places and ways are read through <see cref="ServicePlaces"/>.</summary>
        public static Transform Position(Component element, params string[] names)
        {
            if (element == null) return null;
            foreach (var n in names)
                foreach (Transform c in element.transform)
                    if (c.name == n) return c;
            var sm = element.GetComponent<StationModel>();
            var inst = sm != null ? sm.Instance : null;
            if (inst == null) return null;
            foreach (var n in names)
                foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                    if (t.name == n) return t;
            return null;
        }

        /// <summary>Where a person works at <paramref name="element"/> (a view): its first staff place, else in front of it
        /// (<see cref="ServiceRule.StaffPosition"/>, which also keeps one place per member). <paramref name="face"/> is the
        /// point to look at.</summary>
        public static Vector3 StaffPosition(Component element, out Vector3 face) => ServiceRule.StaffPosition(element, null, out face);

        /// <summary>True when the shown model is not the chosen one (the editor rebuilds it).</summary>
        public bool Stale => Chosen != shownSource || (Chosen != null) != (Instance != null);

        private void OnEnable() => ApplyLook();
        private void OnDisable() => RemoveMarker();

        /// <summary>Shows or hides the element's own model and the virtual marker per <see cref="look"/>. View only.</summary>
        public void ApplyLook()
        {
            // the own renderers are switched back on only if this look switched them off (a pad hidden by hand stays
            // hidden); that flag is saved (else it is lost at a reload and the element stays invisible) and a queue's
            // pad setting is kept
            bool aside = AtItsSize && GetComponent<UnityQueue>() == null;   // the model stands in the place of the own shape
            bool hide = look != Look.Model || aside;
            if (hide || hidOwn)
            {
                bool show = OwnModelShown(look, gameObject) && !aside;
                foreach (var r in GetComponents<Renderer>()) if (r.enabled != show) r.enabled = show;
                hidOwn = hide;
            }
            // the stand-in steps aside for the element's own model (or for none); switched only when it differs, so a scene
            // already in step is not changed by opening it
            var body = StandIn;
            if (body != null && body.gameObject.activeSelf != ShowsStandIn) body.gameObject.SetActive(ShowsStandIn);
            RemoveMarker();
            if (look == Look.Virtual) BuildMarker();
        }

        /// <summary>The virtual marker (the <c>VirtualMarker</c> child), or null.</summary>
        public Transform Marker => transform.Find(VirtualChild);

        [SerializeField, HideInInspector] private bool hidOwn;

        /// <summary>Whether an element's own renderers show: its station look (if any) is Model and, for a queue, its pad is on.</summary>
        public static bool OwnModelShown(Look look, GameObject element)
        {
            var queue = element.GetComponent<UnityQueue>();
            return look == Look.Model && (queue == null || queue.showFootprint);
        }

        private void BuildMarker()
            => FloorMarker.Build(transform, VirtualChild, virtualSize, virtualColor, virtualCaption, 0.22f, FontStyle.Italic);

        private void RemoveMarker() => FloorMarker.Remove(transform, VirtualChild);

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (Application.isPlaying) return;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                if (Stale) Rebuild();
                ApplyLook();
            };
        }

        // the element scaled afterwards: the model keeps its size. Written only when it differs, so opening a scene changes nothing
        private void Update()
        {
            if (!Application.isPlaying && AtItsSize) UndoScale(Instance);
        }

        private void UndoScale(Transform holder)
        {
            float Undone(float s) => Mathf.Abs(s) > 1e-6f ? 1f / s : 1f;
            var of = transform.lossyScale;
            var scale = new Vector3(Undone(of.x), Undone(of.y), Undone(of.z));
            if ((Vector3.Scale(holder.localScale, of) - Vector3.one).magnitude > 1e-3f) holder.localScale = scale;
        }

        // the element's own object is drawn: seen now, or hidden only by the look
        private bool HasOwnShape()
        {
            var own = GetComponent<Renderer>();
            return own != null && (own.enabled || hidOwn || (transform.lossyScale - Vector3.one).magnitude > 1e-3f);
        }

        // the parts named in hiddenParts switched off: a node at any depth with its levels of detail, or the <name>_LOD<n>
        // meshes of a model that does not group them (ModelParts)
        private void HideParts(Transform model)
        {
            foreach (var t in ModelParts.Find(model, hiddenParts)) t.gameObject.SetActive(false);
        }

        /// <summary>Replaces the <c>Model</c> child by the chosen model; for an element the service rule does not draw, binds
        /// its item position to the first occupant place (when the field is empty or still points into the former model);
        /// for one it draws, clears a field still pointing into the former model (its items take the places). A field set to another named node of the former
        /// model (a cutting table's <c>PlatePoint</c>) goes to the same node of the new one, if it has it. Editor only.</summary>
        [SimuLeanAction("Rebuild the station model with the chosen look")]
        public void Rebuild()
        {
            if (Application.isPlaying) return;
            var old = Instance;
            var element = GetComponent<SElement>();
            bool byRule = ServiceRule.DrawsItemsOf(element);
            var fields = new List<System.Reflection.FieldInfo>();
            if (element != null)
                foreach (var f in ItemPositionFields)
                {
                    var fi = element.GetType().GetField(f);
                    if (fi != null && fi.FieldType == typeof(Transform)) fields.Add(fi);
                }
            // fields pointing into the old model are re-bound; others (the user's own points) are kept
            var rebind = new List<System.Reflection.FieldInfo>();
            var nodeOf = new Dictionary<System.Reflection.FieldInfo, string>();     // the node a field pointed to in the old model
            foreach (var fi in fields)
            {
                var v = fi.GetValue(element) as Transform;
                if ((v == null && !byRule) || (v != null && old != null && v.IsChildOf(old))) rebind.Add(fi);
                if (v != null && old != null && v != old && v.IsChildOf(old) && !v.name.StartsWith("Place_", System.StringComparison.Ordinal)) nodeOf[fi] = v.name;
            }
            if (old != null) UnityEditor.Undo.DestroyObjectImmediate(old.gameObject);

            var chosen = Chosen;
            shownSource = chosen;
            if (chosen != null)
            {
                Transform holder = null;
                if (HasOwnShape())
                {
                    holder = new GameObject(ModelChild).transform;
                    holder.SetParent(transform, false);
                    UndoScale(holder);
                }
                var under = holder != null ? holder : transform;
                var inst = UnityEditor.PrefabUtility.IsPartOfPrefabAsset(chosen)
                    ? (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(chosen, under)
                    : Instantiate(chosen, under);
                inst.name = holder != null ? AtItsSizeChild : ModelChild;
                inst.transform.localPosition = Vector3.zero;
                // the model's own root rotation / scale (e.g. a Z-up import turned 270° about X) are kept
                inst.transform.localRotation = Quaternion.Euler(0f, modelYaw, 0f) * chosen.transform.localRotation;
                inst.transform.localScale = chosen.transform.localScale;
                HideParts(inst.transform);
                UnityEditor.Undo.RegisterCreatedObjectUndo(holder != null ? holder.gameObject : inst, "Station model");
            }
            var socket = byRule ? null : Socket();
            foreach (var fi in rebind)
            {
                UnityEditor.Undo.RecordObject(element, "Station model socket");
                fi.SetValue(element, SameNode(nodeOf.TryGetValue(fi, out var node) ? node : null) ?? socket);
                UnityEditor.EditorUtility.SetDirty(element);
            }
            UnityEditor.EditorUtility.SetDirty(this);
        }

        // the node of that name in the model shown now: a place chosen in the former one is kept when the new one has it
        private Transform SameNode(string node)
        {
            if (node == null || Instance == null) return null;
            foreach (var t in Instance.GetComponentsInChildren<Transform>(true))
                if (t.name == node) return t;
            return null;
        }
#endif
    }
}
