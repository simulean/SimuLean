using SimuLean.Continuous;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>Scene component of a <see cref="SimuLean.Continuous.FlowSplit"/>: one stream into several, by fixed fractions or
    /// in priority order (the first output takes what it can, the rest goes on).</summary>
    [SimuLeanElement(SimuLeanModules.Continuous, "Flow Split", Description = "Divides one stream: by fractions, or in priority order",
                     Order = 3, Icon = "ProcessPipe/PPipe_Tee.fbx", Model = "ProcessPipe/PPipe_Tee.fbx", Role = SimuLeanRoles.Queues)]
    public class UnityFlowSplit : UnityFlowElement
    {
        [Tooltip("Fractions: each output its share. Priority: the first output first, the rest to the next.")]
        public SplitMode mode = SplitMode.Fractions;
        [Tooltip("The share of each output, in output order (Fractions; empty = equal shares).")]
        public double[] fractions = new double[0];

        public override int FlowInputs => 1;
        public override int FlowOutputs => Any;
    }
}
