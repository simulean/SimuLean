using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    /// <summary>How a team matches its free members with its pending requests (<see cref="ResourceDispatcher.Assignment"/>).
    /// Requests for several members (or over several teams) are always served task first: all or nothing needs every free
    /// member in view.</summary>
    public enum AssignmentMode
    {
        /// <summary>Requests in request order, each the best free member by the member order (the default).</summary>
        TaskFirst,
        /// <summary>Free members in member order, each the best request by the request order — read for that member: the request
        /// field <c>distance</c> is measured from it ("nearest task first").</summary>
        ResourceFirst,
        /// <summary>The free members and the waiting single-member requests matched at once by an assignment policy over a cost
        /// matrix (distance from the member to the request, or a rule's score); every <see cref="ResourceDispatcher.BatchPeriod"/>
        /// (0 = at every dispatch).</summary>
        Batch,
    }

    /// <summary>What is told of a team's planning beside the results: read by reports, never by the team.</summary>
    public interface IPlanningReport
    {
        /// <summary>The planner's name, for messages.</summary>
        string Name { get; }
        /// <summary>The version the planner gives of itself and the hash of what it is made of (null = not known).</summary>
        string Version { get; }
        string SourceHash { get; }
        /// <summary>Plans asked for, those answered with none, and requests served outside the plan (left out too long, no plan at
        /// that tick, or a member taken by a request of higher priority), since start or warm-up.</summary>
        int Plans { get; }
        int NoPlans { get; }
        int ServedOutside { get; }
        /// <summary>Tasks a plan gave to another member than the plan before; tasks of a plan that were over, or in somebody's
        /// hands, when it took effect; and the mean difference between when a task given by the plan was expected to end and when it
        /// ended.</summary>
        int Changed { get; }
        int Dropped { get; }
        double PredictionError { get; }
        /// <summary>Ways chosen by the plan that a move took, and those that none could (it was not where the way starts, or went
        /// somewhere else: it took the shortest, or kept its own).</summary>
        int WaysTaken { get; }
        int WaysNotTaken { get; }
        /// <summary>Real time (s) spent waiting for its plans in the whole run: a cost of the run, not a statistic of the model.</summary>
        double SolvingSeconds { get; }
        /// <summary>This waiting request could be under way: the last plan left it out, and a member it left without a task that
        /// may do it is still free.</summary>
        bool LeftOut(ResourceRequest request);
        /// <summary>What is left to do of the last plan, by member, the first <paramref name="steps"/> steps of each (null: no plan yet).</summary>
        ToldPlan Told(int steps = ToldPlan.StepsShown);
    }

    /// <summary>
    /// Who decides a team's batch in place of its <see cref="IAssignmentPolicy"/>, with more in view than who is free now
    /// (<see cref="ResourceDispatcher.Planning"/>; the engine's own is <c>SimuLean.Planning.FleetPlanning</c>, which asks a
    /// planner of the user's). The team calls it; it changes nothing of the team.
    /// </summary>
    public interface IBatchPlanning : IPlanningReport
    {
        // ── the run ──

        /// <summary>A run starts.</summary>
        void Start(ResourceDispatcher team);
        /// <summary>The run is over, failed or was given up: what the planner holds for it is given back.</summary>
        void EndRun();
        void ResetStatistics();

        // ── the decision ──

        /// <summary>
        /// The members to give now: pairs (request, member) in request order; null = no plan (the batch's own assignment serves
        /// the rest of the tick). <paramref name="waiting"/>: the requests of one member that may start, in request order;
        /// <paramref name="held"/>: those whose requester is stopped (not to be given, their work goes on being known);
        /// <paramref name="free"/>: the free members in member order; <paramref name="accepts"/>: whether a member (free or not)
        /// may take a request; <paramref name="mayAsk"/>: false between two times of the period, when a plan that is due takes
        /// effect and nothing new is asked.
        /// </summary>
        List<KeyValuePair<ResourceRequest, TaskExecutor>> Ask(ResourceDispatcher team, List<ResourceRequest> waiting, List<ResourceRequest> held,
            List<TaskExecutor> free, Func<ResourceRequest, TaskExecutor, bool> accepts, bool mayAsk);
        /// <summary>The ways the plan chose for a request that is given by it now (null: the shortest).</summary>
        PlannedWays WaysOf(ResourceRequest request);
        /// <summary>The round the plan makes from a request that is given by it now, by its stops (null: its load goes alone).</summary>
        IReadOnlyList<RoundStop> RoundOf(ResourceRequest request);
        /// <summary>The members on the move whose way the plan changes are told theirs (after its tasks are given).</summary>
        void ChangeWays();
        /// <summary>The free members the last plan keeps for work that is still not ready, and where it starts.</summary>
        IReadOnlyList<KeptMember> Kept { get; }

        // ── what the team tells ──

        /// <summary>A request of one member was served (after the member got its task), by the plan or outside it.</summary>
        void Served(ResourceRequest request, IReadOnlyList<TaskExecutor> got, bool byPlan);
        /// <summary>Work given to a member of the team ended.</summary>
        void Ended(object work);
        /// <summary>The planner wants to know of work before it is ready (<see cref="AnnouncedWork"/>); false: nobody announces
        /// any.</summary>
        bool LooksAhead { get; }
        /// <summary>It makes rounds: what the team gives by itself takes others along too.</summary>
        bool MakesRounds { get; }
        /// <summary>Work that will be asked for (told again: its time or place changed).</summary>
        void Announce(AnnouncedWork work);
        /// <summary>Announced work that will not be asked for (its <see cref="ResourceRequest.Work"/>).</summary>
        void Withdraw(object work);
        /// <summary>There is announced work whose time is known now.</summary>
        bool AnyAnnounced { get; }

        // ── when to ask ──

        /// <summary>A request left out for longer (finite, above 0) is served by the team's own batch, ahead of the plan.</summary>
        double LongestWait { get; }
        /// <summary>Since when the work of a waiting request has waited: over its earlier requests when it gave them up.</summary>
        double WaitingSince(ResourceRequest request);
        /// <summary>The time between a question and its plan taking effect (0: at once). Meanwhile the plan before is followed,
        /// and the next question waits; the team asks also when no member is free.</summary>
        double Latency { get; }
        /// <summary>When the plan asked for takes effect (+∞: none is awaited).</summary>
        double PlanDueAt { get; }
        /// <summary>When the plan wants to be asked again if nothing happens before (+∞: only when something does).</summary>
        double AskAgainAt { get; }
    }

    /// <summary>A free member kept for work that is not ready yet.</summary>
    public readonly struct KeptMember
    {
        public KeptMember(TaskExecutor member, object work, string place, double until, IReadOnlyList<string> way = null) { Member = member; Work = work; Place = place; Until = until; Way = way; }
        public TaskExecutor Member { get; }
        public object Work { get; }
        public string Place { get; }
        /// <summary>The way the plan chose to get there (null: the shortest).</summary>
        public IReadOnlyList<string> Way { get; }
        /// <summary>When its wait is over: the planner is asked again then.</summary>
        public double Until { get; }
    }

    /// <summary>
    /// Solves one batch of a team (<see cref="AssignmentMode.Batch"/>): <paramref name="cost"/>[r, m] is the cost of giving member
    /// m to request r (+∞ = not allowed); the answer is the member index per request, −1 for none. Rows are the requests in
    /// request order, columns the free members in member order: an implementation breaks ties by that order, so it is
    /// deterministic. No allowed pair may be left unmatched when both its request and its member are left free.
    /// </summary>
    public interface IAssignmentPolicy
    {
        int[] Assign(double[,] cost);
    }

    /// <summary>
    /// The optimal assignment (the Hungarian method, O(n² m)): the most allowed pairs, and among those the least total cost.
    /// Ties go to the earlier column (member order) for the earlier row. The default policy of a batch.
    /// </summary>
    public sealed class HungarianAssignment : IAssignmentPolicy
    {
        public static readonly HungarianAssignment Instance = new HungarianAssignment();

        public int[] Assign(double[,] cost) => Solve(cost);

        /// <summary>The optimal assignment of <paramref name="cost"/> (rows to columns; +∞ / NaN = not allowed); −1 = none.</summary>
        public static int[] Solve(double[,] cost)
        {
            if (cost == null) throw new ArgumentNullException(nameof(cost));
            int rows = cost.GetLength(0), cols = cost.GetLength(1);
            var result = new int[rows];
            for (int i = 0; i < rows; i++) result[i] = -1;
            if (rows == 0 || cols == 0) return result;
            bool transpose = rows > cols;   // the method assigns every row: the shorter side are the rows
            int n = transpose ? cols : rows, m = transpose ? rows : cols;
            double At(int i, int j) => transpose ? cost[j, i] : cost[i, j];

            // a pair not allowed costs more than any difference of allowed totals: the fewest of them are used, then dropped
            double maxAbs = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < m; j++)
                {
                    double c = At(i, j);
                    if (Allowed(c) && Math.Abs(c) > maxAbs) maxAbs = Math.Abs(c);
                }
            double big = (maxAbs + 1) * (2.0 * n + 2);

            // potentials u (rows), v (columns); p[j] = the row on column j (1-based, 0 = none); way = the augmenting path
            var u = new double[n + 1];
            var v = new double[m + 1];
            var p = new int[m + 1];
            var way = new int[m + 1];
            var minv = new double[m + 1];
            var off = new double[m + 1];   // what adding and taking away may have rounded off minv[j]: two that close are a tie
            var used = new bool[m + 1];
            for (int i = 1; i <= n; i++)
            {
                p[0] = i;
                int j0 = 0;
                for (int j = 0; j <= m; j++) { minv[j] = double.PositiveInfinity; used[j] = false; }
                do
                {
                    used[j0] = true;
                    int i0 = p[j0], j1 = 0;
                    double delta = double.PositiveInfinity;
                    for (int j = 1; j <= m; j++)
                    {
                        if (used[j]) continue;
                        double c = At(i0 - 1, j - 1);
                        if (!Allowed(c)) c = big;
                        double cur = c - u[i0] - v[j], rounded = 4e-15 * (Math.Abs(c) + Math.Abs(u[i0]) + Math.Abs(v[j]));
                        if (double.IsInfinity(minv[j]) || cur < minv[j] - Math.Max(rounded, off[j])) { minv[j] = cur; way[j] = j0; off[j] = rounded; }
                        if (j1 == 0 || minv[j] < delta - Math.Max(off[j], off[j1])) { delta = minv[j]; j1 = j; }   // ties keep the earlier column
                    }
                    for (int j = 0; j <= m; j++)
                    {
                        if (used[j]) { u[p[j]] += delta; v[j] -= delta; }
                        else minv[j] -= delta;
                    }
                    j0 = j1;
                } while (p[j0] != 0);
                do
                {
                    int j1 = way[j0];
                    p[j0] = p[j1];
                    j0 = j1;
                } while (j0 != 0);
            }
            for (int j = 1; j <= m; j++)
            {
                if (p[j] == 0) continue;
                int i = p[j] - 1, k = j - 1;
                int r = transpose ? k : i, c = transpose ? i : k;
                if (Allowed(cost[r, c])) result[r] = c;
            }
            return result;
        }

        internal static bool Allowed(double c) => !double.IsNaN(c) && !double.IsInfinity(c);
    }

    /// <summary>
    /// The greedy assignment: rows in order, each takes the cheapest column not taken yet (ties: the earlier column) — what
    /// task-first dispatching with a "nearest member" order does on the same snapshot. A policy of its own and the yardstick of
    /// <see cref="HungarianAssignment"/>.
    /// </summary>
    public sealed class GreedyAssignment : IAssignmentPolicy
    {
        public static readonly GreedyAssignment Instance = new GreedyAssignment();

        public int[] Assign(double[,] cost)
        {
            if (cost == null) throw new ArgumentNullException(nameof(cost));
            int rows = cost.GetLength(0), cols = cost.GetLength(1);
            var result = new int[rows];
            var taken = new bool[cols];
            for (int i = 0; i < rows; i++)
            {
                int best = -1;
                for (int j = 0; j < cols; j++)
                    if (!taken[j] && HungarianAssignment.Allowed(cost[i, j]) && (best < 0 || cost[i, j] < cost[i, best])) best = j;
                result[i] = best;
                if (best >= 0) taken[best] = true;
            }
            return result;
        }
    }

    /// <summary>Sums of an assignment, for comparisons and tests.</summary>
    public static class AssignmentCost
    {
        /// <summary>The pairs matched and their total cost.</summary>
        public static (int Pairs, double Total) Of(double[,] cost, IReadOnlyList<int> assignment)
        {
            int pairs = 0;
            double total = 0;
            for (int i = 0; i < assignment.Count; i++)
            {
                int j = assignment[i];
                if (j < 0) continue;
                pairs++;
                total += cost[i, j];
            }
            return (pairs, total);
        }
    }
}
