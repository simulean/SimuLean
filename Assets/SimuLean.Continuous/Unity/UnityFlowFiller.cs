using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>Scene component of a <see cref="SimuLean.Continuous.FlowFiller"/> (flow fills items): fills each item it
    /// receives (a container, a tanker) at its rate up to the item's capacity, then sends it on. Its view turns the model's
    /// <c>Carousel</c> with the fill rate (<see cref="FlowView"/>).</summary>
    [SimuLeanElement(SimuLeanModules.Continuous, "Flow Filler", Description = "Flow fills items: fills each container it receives up to its capacity, then sends it on",
                     Order = 9, Icon = "RotaryFiller/RotaryFiller.fbx", Model = "RotaryFiller/RotaryFiller.fbx")]
    public class UnityFlowFiller : UnityFlowElement
    {
        [Tooltip("The most it fills per time unit.")]
        public double fillRate = 1;
        [Tooltip("The item label of its capacity (the quantity it takes).")]
        public string capacityLabel = "capacity";
        [Tooltip("The capacity of an item without the label (0 = the label is required).")]
        public double fillQuantity = 0;
        [Tooltip("The label of the quantity an item holds (written when it leaves; what it already holds counts).")]
        public string quantityLabel = "quantity";
        [Tooltip("With grades: the item text label of its grade (what it held counts; the one grade of all it holds, else off-spec; empty: none).")]
        public string gradeLabel = "grade";

        public override int FlowInputs => 1;
        public override int FlowOutputs => 0;
        public override bool TakesItems => true;
        public override bool SendsItems => true;
    }
}
