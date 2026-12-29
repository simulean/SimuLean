using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    /// <summary>
    /// The parking places a team's spatial members share (<c>parkingNodes</c>): one member per node. A member that goes
    /// back after a task (<see cref="Resource.ReturnHome"/>) claims the nearest free node from where it is — at equal
    /// distance the first in the list — and drives there instead of to its home; it gives the node up when it starts its
    /// next task. A member standing on a free parking node at the start holds it. With every node taken it goes home —
    /// to the team's <see cref="Home"/> when its own home is a parking node (another member may stand there).
    /// Deterministic: the list order breaks every tie.
    /// </summary>
    public sealed class ParkingPool
    {
        private readonly List<string> nodes;
        private readonly Dictionary<string, TaskExecutor> holderOf = new Dictionary<string, TaskExecutor>(StringComparer.Ordinal);
        private readonly Dictionary<TaskExecutor, string> nodeOf = new Dictionary<TaskExecutor, string>();

        public ParkingPool(IEnumerable<string> nodes, string home = null)
        {
            Home = home;
            this.nodes = new List<string>();
            foreach (var n in nodes ?? Array.Empty<string>())
                if (!string.IsNullOrWhiteSpace(n) && !this.nodes.Contains(n.Trim())) this.nodes.Add(n.Trim());
        }

        /// <summary>The parking nodes, in their order.</summary>
        public IReadOnlyList<string> Nodes => nodes;

        /// <summary>The team's home: where a member goes when every parking node is taken and its own home is one of them.</summary>
        public string Home { get; }

        /// <summary>Where <paramref name="member"/> goes when no parking node is free: its home, unless that is a parking
        /// node (taken), then the team's <see cref="Home"/>.</summary>
        public string Fallback(TaskExecutor member)
            => member.HomeNode != null && nodes.Contains(member.HomeNode) && Home != null ? Home : member.HomeNode;

        /// <summary>The node <paramref name="member"/> holds (null: none).</summary>
        public string NodeOf(TaskExecutor member) => member != null && nodeOf.TryGetValue(member, out var n) ? n : null;

        /// <summary>The member holding <paramref name="node"/> (null: free or not a parking node).</summary>
        public TaskExecutor HolderOf(string node) => node != null && holderOf.TryGetValue(node, out var m) ? m : null;

        /// <summary>Gives up the node <paramref name="member"/> holds, if any.</summary>
        public void Release(TaskExecutor member)
        {
            if (member != null && nodeOf.TryGetValue(member, out var n)) { nodeOf.Remove(member); holderOf.Remove(n); }
        }

        /// <summary>At the start of a run: <paramref name="member"/> holds the parking node it stands on. A claim left
        /// on that node by another member from an earlier run gives way (that member starts elsewhere: each starting
        /// place is one member's).</summary>
        public void TakeStartingPlace(TaskExecutor member)
        {
            Release(member);
            string at = member?.Location;
            if (at == null || !nodes.Contains(at)) return;
            if (holderOf.TryGetValue(at, out var other)) nodeOf.Remove(other);
            Hold(member, at);
        }

        /// <summary>The nearest free parking node for <paramref name="member"/> (by its travel distance from where it is;
        /// ties: the list order), now held by it; null when every node is taken (it goes home).</summary>
        public string Claim(TaskExecutor member)
        {
            Release(member);
            string best = Nearest(member);
            if (best != null) Hold(member, best);
            return best;
        }

        /// <summary>The nearest free parking node for <paramref name="member"/>, not taken (null: none is free).</summary>
        public string Nearest(TaskExecutor member) => Nearest(member, member.Location);

        /// <summary>The same, once it is at <paramref name="from"/>.</summary>
        internal string Nearest(TaskExecutor member, string from)
        {
            string best = null;
            double bestDistance = double.PositiveInfinity;
            foreach (var n in nodes)
            {
                if (holderOf.ContainsKey(n)) continue;
                double d = from == n ? 0 : member.TravelModel?.Distance(from, n) ?? 0;
                if (d < bestDistance) { best = n; bestDistance = d; }
            }
            return best;
        }

        private void Hold(TaskExecutor member, string node) { holderOf[node] = member; nodeOf[member] = node; }
    }
}
