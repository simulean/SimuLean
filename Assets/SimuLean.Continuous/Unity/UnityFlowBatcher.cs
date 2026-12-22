using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>Scene component of a <see cref="SimuLean.Continuous.FlowBatcher"/> (flow becomes items): collects material up to
    /// its batch size, then makes an item carrying it and sends it on by its item connection (bales, lots, drums).</summary>
    [SimuLeanElement(SimuLeanModules.Continuous, "Flow Batcher", Description = "Flow becomes items: collects a batch, then sends an item carrying it",
                     Order = 8, Icon = "ProcessSilo/ProcessSilo.fbx")]
    public class UnityFlowBatcher : UnityFlowElement
    {
        [Tooltip("The quantity of one item.")]
        public double batchSize = 1;
        [Tooltip("The most it takes in per time unit.")]
        public double maxRate = 1;
        [Tooltip("The label its items carry their quantity in.")]
        public string quantityLabel = "quantity";
        [Tooltip("The name of its items.")]
        public string itemName = "Batch";
        [Tooltip("With grades: the item text label its items carry their grade in (the batch's one grade, else off-spec; empty: none).")]
        public string gradeLabel = "grade";
        [Tooltip("The look of its items (empty: none drawn). View only.")]
        public GameObject itemPrefab;

        private readonly List<GameObject> itemViews = new List<GameObject>();

        public override int FlowInputs => 1;
        public override int FlowOutputs => 0;
        public override bool SendsItems => true;

        protected override object NewItemView(int id)
        {
            if (itemPrefab == null) return null;
            var go = Instantiate(itemPrefab);
            go.SetActive(true);
            if (itemViews.Count > 256) itemViews.RemoveAll(v => v == null);   // views destroyed downstream (sinks)
            itemViews.Add(go);
            foreach (var init in go.GetComponentsInChildren<IItemViewInit>(true)) init.OnItemCreated(id);
            go.transform.SetPositionAndRotation(ItemPoint() + Vector3.up * ItemVisuals.PivotHeight(go), transform.rotation * ItemVisuals.AlongFlow * itemPrefab.transform.rotation);
            return go;
        }

        public override void ClearViews()
        {
            foreach (var go in itemViews) if (go != null) UnityCompat.DestroyObject(go);
            itemViews.Clear();
        }
    }
}
