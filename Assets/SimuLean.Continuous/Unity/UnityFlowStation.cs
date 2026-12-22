using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>A consumable of a flow station: what it uses per unit it takes in.</summary>
    [Serializable]
    public class FlowConsumable
    {
        [Tooltip("Its name (the statistic consumed:<name>): steam, a chemical, energy…")]
        public string name = "steam";
        [Tooltip("What the unit uses of it per unit of quantity it takes in.")]
        public double perUnit = 0;
    }

    /// <summary>Scene component of a <see cref="SimuLean.Continuous.FlowStation"/>: a continuous unit (pasteuriser, washer,
    /// filter, reactor) with a max rate, a hold-up, a yield and an optional second output.</summary>
    [SimuLeanElement(SimuLeanModules.Continuous, "Flow Station", Description = "A continuous unit: max rate, hold-up, yield, an optional second output, bypass",
                     Order = 2, Icon = "Pasteuriser/Pasteuriser.fbx", Model = "Pasteuriser/Pasteuriser.fbx")]
    public class UnityFlowStation : UnityFlowElement
    {
        [Tooltip("The most it takes in per time unit.")]
        public double maxRate = 1;
        [Tooltip("Out / in (0.97: 3 % lost).")]
        public double yield = 1;
        [Tooltip("What it holds when running; it fills before it sends (its retention time is hold-up / rate).")]
        public double holdUp = 0;
        [Tooltip("The share of its output that leaves by its second output (its second material connection: rejects, filtrate).")]
        public double secondFraction = 0;
        [Tooltip("Passes its flow unchanged and unlimited to its first output (a reaction's Bypass switches it during the run).")]
        public bool bypass = false;
        [Tooltip("What it consumes per unit it takes in (steam, a chemical, energy): reported as consumed:<name>.")]
        public List<FlowConsumable> consumption = new List<FlowConsumable>();

        public override int FlowInputs => 1;
        public override int FlowOutputs => 2;
    }
}
