using UnityEngine;

namespace SimuLean.Unity.Naval
{
    /// <summary>
    /// What stands round a station that takes whole blocks — a paint hall, assembly or outfitting bays —, made from the size of
    /// the largest block: one place for each of the station's slots, side by side along X. The station's capacity is the number
    /// of places, whoever changes it; <see cref="Fit"/> draws it again and gives the station the places of its blocks and of its
    /// people. It tells a crane where the block it brings will rest. View only.
    /// </summary>
    [ExecuteAlways]
    public abstract class UnityBlockStation : ModularAssetBehaviour, IItemRestPlace
    {
        private const string WorkPointName = "Block Place";

        [Header("Largest block")]
        [Tooltip("Length (along X), breadth (along Z) and height of the largest block a place takes (m).")]
        [Min(1f)] public float blockLength = 14.4f;
        [Min(1f)] public float blockBreadth = 12f;
        [Min(0.5f)] public float blockHeight = 7.2f;
        [Tooltip("Free floor round the block (m).")]
        [Range(1.5f, 10f)] public float clearance = 3f;

        /// <summary>The number of places: the slots of its station.</summary>
        public int Cells =>
            Mathf.Clamp(TryGetComponent(out UnityMultiServer s) ? s.capacity : TryGetComponent(out UnityCombiner c) ? c.capacity : 1,
                        1, UnityMultiServer.MaxSlotsInARow);
        public float CellLength => blockLength + 2f * clearance;
        public float Depth => blockBreadth + 2f * clearance;
        public float Length => Cells * CellLength;

        /// <summary>The middle of place <paramref name="cell"/> along X.</summary>
        public float CellCentre(int cell) => (cell - (Cells - 1) * 0.5f) * CellLength;

        /// <summary>The height a block lies at: the top of its supports.</summary>
        public abstract float SupportTop { get; }

        /// <summary>Where the two people of a place stand, from its middle, on the floor.</summary>
        protected abstract Vector3 StaffPlace(bool second);

        /// <summary>What the pieces are drawn from.</summary>
        protected virtual string Drawing => $"{GetSummary()}|{clearance}|{combine}|{chunkLength}";
        private string drawn;
        private int drawnCells;

        /// <summary>True when the pieces show other data than the fields have now (an undone change, or a new capacity of
        /// its station, changes the data, not the pieces).</summary>
        public bool Stale => !HasGenerated || drawn != Drawing;

        public override void Rebuild()
        {
            var root = BeginBuild();
            drawn = Drawing;
            drawnCells = Cells;
            Build(root);
        }

        /// <summary>Makes the pieces under <paramref name="root"/>.</summary>
        protected abstract void Build(Transform root);

        /// <summary>Draws it again and gives the station its places: the blocks on the supports, two people at each.</summary>
        [ContextMenu("Rebuild")]
        public void Fit()
        {
            Rebuild();
            var place = Child(WorkPointName);
            place.localPosition = Vector3.up * SupportTop;
            if (TryGetComponent(out UnityMultiServer station)) (station.separation, station.inItemPosition) = (CellLength, place);
            if (TryGetComponent(out UnityCombiner combiner)) (combiner.assemblySpacing, combiner.itemPosition) = (CellLength, place);
            int wanted = 2 * Cells;
            for (int i = 0; i < wanted; i++)
            {
                Vector3 at = StaffPlace(i % 2 == 1);
                var staff = Child(ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, i));
                staff.localPosition = new Vector3(CellCentre(i / 2) + at.x, at.y, at.z);
                bool atEnd = Mathf.Abs(at.x) > blockLength / 2f;                         // at the block's end or at its side, facing it
                staff.localRotation = Quaternion.LookRotation(atEnd ? Vector3.left * Mathf.Sign(at.x) : Vector3.back * Mathf.Sign(at.z));
            }
            for (int i = wanted; ; i++)
            {
                var extra = transform.Find(ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, i));
                if (extra == null) break;
                extra.SetParent(null, false);
                UnityCompat.DestroyObject(extra.gameObject);
            }
        }

        private Transform Child(string name)
        {
            var t = transform.Find(name);
            return t != null ? t : Group(transform, name, Vector3.zero);
        }

        protected static Transform Group(Transform parent, string name, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            return go.transform;
        }

        // the station's capacity is the number of places, whoever changes it (the inspector, a command, an undo, a study)
        protected virtual void Update()
        {
            if (drawnCells == 0 && HasGenerated) drawnCells = Cells;     // drawn before the scripts were loaded again
            else if (drawnCells != 0 && drawnCells != Cells) Fit();
        }

        protected virtual void OnEnable() => ItemRestPlaces.Register(this);
        protected virtual void OnDisable() => ItemRestPlaces.Unregister(this);

        /// <summary>The place of the slot a Multi-Server will put the item in, its first free one. A Combiner answers for itself.</summary>
        public bool RestOf(Item item, string node, SimuLean.Resources.TaskExecutor carrier, out Vector3 pivot)
        {
            pivot = default;
            if (node == null || !(item?.vItem is GameObject go) || go == null) return false;
            if (!TryGetComponent(out UnityMultiServer server) || !(server.GetElement() is MultiServer ms)) return false;
            if (node != ms.ArrivalNodeFor(item) || !ItemRestPlaces.DeliversInto(carrier, ms)) return false;
            int slot = 0;
            while (slot < Cells - 1 && Taken(ms, slot)) slot++;
            pivot = transform.TransformPoint(CellCentre(slot), SupportTop, 0f) + Vector3.up * ItemVisuals.PivotHeight(go);
            return true;
        }

        private static bool Taken(MultiServer ms, int slot)
        {
            foreach (var sp in ms.workInProgress) if (sp != null && sp.Index == slot && sp.theItem != null) return true;
            return false;
        }
    }
}
