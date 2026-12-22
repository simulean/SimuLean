using System;
using System.Collections.Generic;
using SimuLean.Continuous;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>A named level threshold of a tank (the signal LevelReached): rising at <see cref="rising"/>, falling again only
    /// at the lower <see cref="falling"/> (the band), both in the tank's unit.</summary>
    [Serializable]
    public class TankThreshold
    {
        [Tooltip("Its name (signal.threshold in a reaction's condition).")]
        public string name = "high";
        [Tooltip("The level of its rising signal, in the tank's unit.")]
        public double rising;
        [Tooltip("The level of its falling signal (below the rising one), in the tank's unit.")]
        public double falling;
    }

    /// <summary>Scene component of a <see cref="SimuLean.Continuous.Tank"/>: holds material; neither full nor empty, it
    /// decouples its inflow from its outflow. Its view (<see cref="FlowView"/>) shows the level on the model's <c>Level</c>
    /// node.</summary>
    [SimuLeanElement(SimuLeanModules.Continuous, "Tank", Description = "Holds material: fills and empties at the exact instant; level thresholds raise signals",
                     Order = 1, Icon = "ProcessTank/ProcessTank.fbx", Model = "ProcessTank/ProcessTank.fbx", Role = SimuLeanRoles.Storage)]
    public class UnityTank : UnityFlowElement
    {
        [Tooltip("Capacity, in the tank's unit.")]
        public double capacity = 10;
        [Tooltip("Network quantity per unit of capacity (a tank of 1 000 m³ at 10 % solids holds 100 t of solids: 0.1).")]
        public double unitFactor = 1;
        [Tooltip("The level at the start, in the tank's unit.")]
        public double initialLevel = 0;
        [Tooltip("The most inflow per time unit (0 = no limit).")]
        public double maxIn = 0;
        [Tooltip("The most outflow per time unit (0 = no limit).")]
        public double maxOut = 0;
        [Tooltip("Named levels that raise LevelReached, each a band: rising above falling.")]
        public List<TankThreshold> thresholds = new List<TankThreshold>();
        [Tooltip("How it keeps grades: Mixed (agitated: the outlet carries the content's blend) or Fifo (plug flow: the oldest lot leaves first).")]
        public Holding holding = Holding.Mixed;
        [Tooltip("The grade of its initial level (empty: it takes the grade of the first material that comes in).")]
        public string initialGrade = "";
        [Tooltip("Mixed: its outlet is on spec for its leading grade while the share of the others is at most this (0.01 = 1 %).")]
        public double gradeTolerance = 0.01;

        public override int FlowInputs => 1;
        public override int FlowOutputs => 1;

        /// <summary>How full it starts, from 0 to 1 (what its view shows before a run).</summary>
        public double InitialFill => capacity > 0 ? Math.Max(0, Math.Min(1, initialLevel / capacity)) : 0;
    }
}
