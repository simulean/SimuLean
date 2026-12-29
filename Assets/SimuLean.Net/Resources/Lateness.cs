using System;

namespace SimuLean.Resources
{
    /// <summary>
    /// How late a team's work with a due time (<see cref="StationResources.DueTime"/>) ends: a transport when it delivers,
    /// a job when its process ends. Counted by the team (<see cref="ResourceDispatcher.Lateness"/>), whoever decides the
    /// work: a local rule and a planner compare by it. Work that has not ended counts nothing here: what of it is overdue is a
    /// figure of its own (<see cref="Results.ResultMetrics.LateOpen"/>).
    /// </summary>
    public sealed class Lateness
    {
        /// <summary>Work with a due time that ended, and how much of it ended after it.</summary>
        public int Done { get; private set; }
        public int Late { get; private set; }
        /// <summary>The mean time by which it ended late, over all of it (0 for work on time), and the longest.</summary>
        public double TardinessAverage => Done > 0 ? total / Done : 0;
        public double TardinessMax { get; private set; }
        private double total;

        internal void Count(double end, double due)
        {
            Done++;
            if (!IsLate(end, due)) return;
            double late = end - due;
            Late++;
            total += late;
            if (late > TardinessMax) TardinessMax = late;
        }

        /// <summary><paramref name="at"/> is after <paramref name="due"/>, by more than the rounding of the clock (never without
        /// a due time).</summary>
        internal static bool IsLate(double at, double due) => at - due > 1e-9 * Math.Max(1, Math.Abs(at));

        internal void Reset() { Done = Late = 0; total = TardinessMax = 0; }
    }
}
