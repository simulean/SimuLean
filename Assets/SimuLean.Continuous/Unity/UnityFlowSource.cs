using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>A lot of a flow source's campaign: a grade and the quantity of it supplied before the next lot.</summary>
    [Serializable]
    public class FlowCampaignLot
    {
        [Tooltip("The grade of the lot (a product type, a recipe).")]
        public string grade = "";
        [Tooltip("The quantity of it supplied before the next lot (> 0).")]
        public double quantity = 1;
    }

    /// <summary>Scene component of a <see cref="SimuLean.Continuous.FlowSource"/>: supplies material at up to its rate, an
    /// unlimited supply or a finite one (a reservoir, a delivery).</summary>
    [SimuLeanElement(SimuLeanModules.Continuous, "Flow Source", Description = "Supplies material at up to its rate; a finite quantity empties it",
                     Order = 0, Icon = "ProcessPipe/PPipe_Valve.fbx", Role = SimuLeanRoles.Arrivals)]
    public class UnityFlowSource : UnityFlowElement
    {
        [Tooltip("The most it supplies per time unit (quantity of the network: litres, tonnes…).")]
        public double maxRate = 1;
        [Tooltip("The quantity it can supply in all (0 = unlimited).")]
        public double quantity = 0;
        [Tooltip("The grade of what it supplies (empty: no grade), unless it has a campaign.")]
        public string grade = "";
        [Tooltip("Lots it supplies in turn, over and over (a grade and its quantity each): each lot's end is a grade change-over.")]
        public List<FlowCampaignLot> campaign = new List<FlowCampaignLot>();

        public override int FlowInputs => 0;
        public override int FlowOutputs => 1;
    }
}
