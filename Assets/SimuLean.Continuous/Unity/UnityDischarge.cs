using SimuLean.Continuous;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>Scene component of a <see cref="SimuLean.Continuous.Discharge"/> (items become flow): pours the quantity each
    /// item carries into its material output, at its rate or at once into the tank, then sends the emptied item on by its
    /// item connection. It admits an item only when the tank it feeds has room for all of it.</summary>
    [SimuLeanElement(SimuLeanModules.Continuous, "Flow Discharge", Description = "Items become flow: pours each item's quantity into its material output, then sends the item on",
                     Order = 7, Icon = "ProcessTank/ProcessTank.fbx")]
    public class UnityDischarge : UnityFlowElement
    {
        [Tooltip("The item label that carries the quantity.")]
        public string quantityLabel = "quantity";
        [Tooltip("The quantity of an item without the label (0 = the label is required).")]
        public double quantity = 0;
        [Tooltip("At its rate, or at once (a level jump in the tank it feeds, which must be a Tank).")]
        public DischargeMode mode = DischargeMode.AtRate;
        [Tooltip("At rate: the most it pours per time unit.")]
        public double dischargeRate = 1;
        [Tooltip("The item text label of the grade it pours (empty: its items carry no grade); an item labelled off-spec pours off-spec material.")]
        public string gradeLabel = "";

        public override int FlowInputs => 0;
        public override int FlowOutputs => 1;
        public override bool TakesItems => true;
        public override bool SendsItems => true;
    }
}
