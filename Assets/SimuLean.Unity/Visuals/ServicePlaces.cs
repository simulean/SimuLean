using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>Who a place is for: the item served or waiting (a patient, a box, a car body), who serves, a second seat by
    /// an occupant, where a carrier (a bed, a stretcher, a trolley) parks.</summary>
    public enum PlaceRole { Occupant, Staff, Companion, Carrier }

    /// <summary>How a person takes a place (a <see cref="PlaceRole.Carrier"/> place has none: <see cref="Stand"/>).</summary>
    public enum PlacePose { Stand, Sit, Lie, Work }

    /// <summary>One place of a model: its node (facing = the node's +Z; for <see cref="PlacePose.Lie"/> the head end as the
    /// model was made), role, pose and order (places are taken lowest first).</summary>
    public readonly struct Place
    {
        public readonly Transform Point;
        public readonly PlaceRole Role;
        public readonly PlacePose Pose;
        public readonly int Order;

        public Place(Transform point, PlaceRole role, PlacePose pose, int order)
        {
            Point = point; Role = role; Pose = pose; Order = order;
        }
    }

    /// <summary>
    /// The places of a model or an element, read from its nodes' names — the one way views find where people and items
    /// stand at an element. A library model names them <c>Place_&lt;Role&gt;_&lt;Pose&gt;_&lt;n&gt;</c> (e.g.
    /// <c>Place_Occupant_Sit_0</c>, <c>Place_Staff_Work_0</c>) and <c>Place_Carrier_&lt;n&gt;</c>, its way in and out
    /// <c>Way_In</c> / <c>Way_Out</c> (empties exported from Blender; a hand-made model or a scene node the same way). Read
    /// only; a model's places are read once per run (cached while playing, read fresh in edit mode, where models are rebuilt).
    /// </summary>
    public sealed class ServicePlaces
    {
        public const string Prefix = "Place_";
        public const string WayInName = "Way_In";
        public const string WayOutName = "Way_Out";

        /// <summary>A place's node name: <c>Place_&lt;Role&gt;_&lt;Pose&gt;_&lt;order&gt;</c>, a carrier's
        /// <c>Place_Carrier_&lt;order&gt;</c>.</summary>
        public static string NameOf(PlaceRole role, PlacePose pose, int order)
            => role == PlaceRole.Carrier ? $"{Prefix}{role}_{order}" : $"{Prefix}{role}_{pose}_{order}";

        /// <summary>Reads a place's role, pose and order from a node name; false when the name is no place.</summary>
        public static bool TryParse(string name, out PlaceRole role, out PlacePose pose, out int order)
        {
            role = default; pose = PlacePose.Stand; order = 0;
            if (name == null || !name.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            var parts = name.Substring(Prefix.Length).Split('_');
            if (parts.Length < 2 || !Enum.TryParse(parts[0], false, out role) || !Enum.IsDefined(typeof(PlaceRole), role)) return false;
            if (role == PlaceRole.Carrier)
                return parts.Length == 2 && int.TryParse(parts[1], out order) && order >= 0;
            return parts.Length == 3 && Enum.TryParse(parts[1], false, out pose) && Enum.IsDefined(typeof(PlacePose), pose)
                   && int.TryParse(parts[2], out order) && order >= 0;
        }

        /// <summary>The place <paramref name="t"/> is, when its name is one.</summary>
        public static bool TryGet(Transform t, out Place place)
        {
            place = default;
            if (t == null || !TryParse(t.name, out var role, out var pose, out int order)) return false;
            place = new Place(t, role, pose, order);
            return true;
        }

        /// <summary>True when <paramref name="t"/> is a place of that role (and pose, when given).</summary>
        public static bool Is(Transform t, PlaceRole role, PlacePose? pose = null)
            => TryGet(t, out var p) && p.Role == role && (pose == null || p.Pose == pose.Value);

        // the places in hierarchy order; an element's own nodes (its direct children) come in a level before its model's
        private readonly List<Place> own = new List<Place>(), model = new List<Place>();
        private Transform ownWayIn, ownWayOut, modelWayIn, modelWayOut;

        /// <summary>Every place, the element's own first, each level in hierarchy order.</summary>
        public IEnumerable<Place> All
        {
            get { foreach (var p in own) yield return p; foreach (var p in model) yield return p; }
        }

        /// <summary>Where people and items come in (a box's door, a tunnel's mouth), or null.</summary>
        public Transform WayIn => ownWayIn != null ? ownWayIn : modelWayIn;
        /// <summary>Where they go out (a tunnel's far end), or null.</summary>
        public Transform WayOut => ownWayOut != null ? ownWayOut : modelWayOut;

        /// <summary>The first place of <paramref name="role"/> (and <paramref name="pose"/>): the lowest order among the
        /// element's own nodes, else among its model's (hierarchy order between equal orders); null when there is none.</summary>
        public Transform First(PlaceRole role, PlacePose? pose = null)
            => Lowest(own, role, pose) ?? Lowest(model, role, pose);

        /// <summary>The places of <paramref name="role"/> (and <paramref name="pose"/>), the element's own first, each level in
        /// hierarchy order.</summary>
        public List<Transform> Of(PlaceRole role, PlacePose? pose = null)
        {
            var list = new List<Transform>();
            foreach (var p in All)
                if (p.Point != null && p.Role == role && (pose == null || p.Pose == pose.Value)) list.Add(p.Point);
            return list;
        }

        private static Transform Lowest(List<Place> places, PlaceRole role, PlacePose? pose)
        {
            Transform best = null;
            int bestOrder = int.MaxValue;
            foreach (var p in places)
                if (p.Point != null && p.Role == role && (pose == null || p.Pose == pose.Value) && p.Order < bestOrder)
                {
                    best = p.Point;
                    bestOrder = p.Order;
                }
            return best;
        }

        private static readonly ConditionalWeakTable<Transform, ServicePlaces> ofModel = new ConditionalWeakTable<Transform, ServicePlaces>();
        private static readonly ConditionalWeakTable<Component, ServicePlaces> ofElement = new ConditionalWeakTable<Component, ServicePlaces>();

        /// <summary>The places under <paramref name="root"/> (itself excluded), at any depth, inactive nodes too.</summary>
        public static ServicePlaces Of(Transform root)
        {
            if (root == null) return new ServicePlaces();
            if (Application.isPlaying && ofModel.TryGetValue(root, out var known)) return known;
            var sp = new ServicePlaces();
            Collect(root, sp.model, ref sp.modelWayIn, ref sp.modelWayOut);
            if (Application.isPlaying) ofModel.Add(root, sp);
            return sp;
        }

        /// <summary>The places of <paramref name="element"/>: its own direct children (a place the user put on it) before the
        /// shown model's (<see cref="StationModel.Instance"/>, any depth).</summary>
        public static ServicePlaces Of(Component element)
        {
            if (element == null) return new ServicePlaces();
            if (Application.isPlaying && ofElement.TryGetValue(element, out var known)) return known;
            var sp = new ServicePlaces();
            foreach (Transform c in element.transform) Add(c, sp.own, ref sp.ownWayIn, ref sp.ownWayOut);
            var sm = element.GetComponent<StationModel>();
            var inst = sm != null ? sm.Instance : null;
            if (inst != null) Collect(inst, sp.model, ref sp.modelWayIn, ref sp.modelWayOut);
            if (Application.isPlaying) ofElement.Add(element, sp);
            return sp;
        }

        private static void Collect(Transform root, List<Place> into, ref Transform wayIn, ref Transform wayOut)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t != root) Add(t, into, ref wayIn, ref wayOut);
        }

        private static void Add(Transform t, List<Place> into, ref Transform wayIn, ref Transform wayOut)
        {
            if (TryGet(t, out var p)) into.Add(p);
            else if (wayIn == null && t.name == WayInName) wayIn = t;
            else if (wayOut == null && t.name == WayOutName) wayOut = t;
        }

        // ── the scene's places (a bay placed at an element's work node, not under it) ──────────────────────────────

        // every place of the open scenes, inactive ones too, and the active ones of this frame
        private static readonly List<Place> scenePlaces = new List<Place>(), activePlaces = new List<Place>();
        private static bool sceneRead;
        private static int activeFrame = -1;

        /// <summary>A new run (its model is about to be built): the scene's places are read again when next asked for.</summary>
        public static void ForgetScene() => sceneRead = false;

        /// <summary>Every active place in the open scenes. While playing the scene is searched once a run, like a model's own
        /// places: the search visits every node of every item in the scene, so repeating it stops the picture on a large
        /// model. Read fresh in edit mode.</summary>
        public static IReadOnlyList<Place> InScene()
        {
            bool search = !Application.isPlaying || !sceneRead;
            if (!search && activeFrame == Time.frameCount) return activePlaces;
            if (search)
            {
                scenePlaces.Clear();
                foreach (var t in UnityCompat.FindAll<Transform>(true))
                    if (TryGet(t, out var p)) scenePlaces.Add(p);
                sceneRead = true;
            }
            activePlaces.Clear();
            foreach (var p in scenePlaces)
                if (p.Point != null && p.Point.gameObject.activeInHierarchy) activePlaces.Add(p);
            activeFrame = Time.frameCount;
            return activePlaces;
        }

        /// <summary>The scene's place of <paramref name="role"/> (and <paramref name="pose"/>) nearest <paramref name="near"/>
        /// within <paramref name="reach"/> (flat distance) among those of the lowest order found there, skipping the ones
        /// <paramref name="skip"/> rejects; null when there is none.</summary>
        public static Transform Nearest(Vector3 near, float reach, PlaceRole role, PlacePose? pose = null, Func<Transform, bool> skip = null)
            => NearestOf(InScene(), near, reach, role, pose, skip);

        /// <summary>As <see cref="Nearest"/> among <paramref name="places"/>.</summary>
        public static Transform NearestOf(IEnumerable<Place> places, Vector3 near, float reach, PlaceRole role, PlacePose? pose = null,
                                          Func<Transform, bool> skip = null)
        {
            Transform best = null;
            int bestOrder = int.MaxValue;
            float bestD = reach * reach;
            foreach (var p in places)
            {
                if (p.Point == null || p.Role != role || (pose != null && p.Pose != pose.Value) || p.Order > bestOrder) continue;
                if (skip != null && skip(p.Point)) continue;
                Vector3 d = p.Point.position - near; d.y = 0f;
                float dd = d.sqrMagnitude;
                if (dd > reach * reach) continue;
                if (p.Order < bestOrder || dd <= bestD) { best = p.Point; bestOrder = p.Order; bestD = dd; }
            }
            return best;
        }
    }
}
