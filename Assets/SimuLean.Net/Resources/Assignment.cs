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
                        double cur = (Allowed(c) ? c : big) - u[i0] - v[j];
                        if (cur < minv[j]) { minv[j] = cur; way[j] = j0; }
                        if (minv[j] < delta) { delta = minv[j]; j1 = j; }   // strict: ties keep the earlier column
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
