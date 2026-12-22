using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>Scene component of a <see cref="SimuLean.Continuous.FlowSink"/>: takes material at up to its rate (a
    /// demand, a machine, an effluent).</summary>
    [SimuLeanElement(SimuLeanModules.Continuous, "Flow Sink", Description = "Takes material at up to its rate (a demand, a machine)",
                     Order = 6, Icon = "ProcessPipe/PPipe_Straight.fbx", Role = SimuLeanRoles.Arrivals)]
    public class UnityFlowSink : UnityFlowElement
    {
        [Tooltip("The most it takes per time unit.")]
        public double maxRate = 1;

        public override int FlowInputs => 1;
        public override int FlowOutputs => 0;
    }
}
