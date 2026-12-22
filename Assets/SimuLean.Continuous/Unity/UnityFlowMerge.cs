using SimuLean.Continuous;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>Scene component of a <see cref="SimuLean.Continuous.FlowMerge"/>: several streams into one, freely, by fixed
    /// ratios (a recipe) or in priority order.</summary>
    [SimuLeanElement(SimuLeanModules.Continuous, "Flow Merge", Description = "Joins streams: freely, by ratio (a recipe) or by priority",
                     Order = 4, Icon = "ProcessPipe/PPipe_Tee.fbx", Model = "ProcessPipe/PPipe_Tee.fbx", Role = SimuLeanRoles.Queues)]
    public class UnityFlowMerge : UnityFlowElement
    {
        [Tooltip("Free, by ratio, or by priority (the first input first).")]
        public MergeMode mode = MergeMode.Free;
        [Tooltip("The proportion of each input (Ratio), in the order its inputs appear in the model (empty = equal).")]
        public double[] ratios = new double[0];
        [Tooltip("The grade of what it makes (a recipe makes a product of its own); empty: the blend of its inputs.")]
        public string grade = "";
        [Tooltip("Without a grade of its own: its outlet is on spec while the share of other grades is at most this (0.01 = 1 %).")]
        public double gradeTolerance = 0.01;

        public override int FlowInputs => Any;
        public override int FlowOutputs => 1;
    }
}
