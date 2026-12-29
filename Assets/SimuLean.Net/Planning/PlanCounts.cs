using System;

namespace SimuLean.Planning
{
    /// <summary>What the plans of a team came to, since start or warm-up (<see cref="SimuLean.Resources.IPlanningReport"/>).</summary>
    internal sealed class PlanCounts
    {
        public int Plans, NoPlans, ServedOutside, Changed, Dropped, WaysTaken, WaysNotTaken;

        /// <summary>Real time (s) spent waiting for plans: of the whole run, a warm-up does not forget it.</summary>
        public double SolvingSeconds;

        private int predicted;
        private double predictionErrors;

        public double PredictionError => predicted > 0 ? predictionErrors / predicted : 0;

        /// <summary>A task expected to end at one time ended at another.</summary>
        public void Predicted(double expected, double actual)
        {
            predicted++;
            predictionErrors += Math.Abs(actual - expected);
        }

        public void CountWay(bool taken) { if (taken) WaysTaken++; else WaysNotTaken++; }

        public void Reset()
        {
            Plans = NoPlans = ServedOutside = Dropped = Changed = predicted = WaysTaken = WaysNotTaken = 0;
            predictionErrors = 0;
        }
    }
}
