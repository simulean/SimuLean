using System;
using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>A carrier bound for a riding element, told when the element's place changes (<see cref="ElementRide.Follow"/>).</summary>
    internal interface IRideFollower
    {
        void PlaceChanged(ElementRide ride, string node);
    }

    /// <summary>
    /// An element that rides on a member of a team — a crane's platform, a buffer on a gantry's sill beam: its carriers
    /// drop and pick up its items at the <see cref="Nodes"/> place nearest to where the member is now (the member's own
    /// travel distance, so an axes crane's nearest place is the one it reaches fastest: a gantry crane's platform is the
    /// place at its gantry position). The items stay in the element — its links and statistics are unchanged — and move
    /// with it when the member moves; a carrier on its way to an old place drives on to the new one when it gets there
    /// (<see cref="Resources.TransportMoves"/>). An abstract member, or one with no location yet, gives the first place.
    /// </summary>
    public sealed class ElementRide
    {
        private readonly List<string> nodes;

        public ElementRide(Resources.Resource member, IEnumerable<string> nodes)
        {
            Member = member ?? throw new ArgumentNullException(nameof(member));
            this.nodes = new List<string>();
            foreach (string n in nodes ?? Array.Empty<string>())
                if (!string.IsNullOrWhiteSpace(n)) this.nodes.Add(n.Trim());
            if (this.nodes.Count == 0) throw new ArgumentException("A ride needs at least one place (node).", nameof(nodes));
            Member.Moved += MemberMoved;
        }

        // the carriers on their way to it or from it that follow it (their place, as they were told last)
        private readonly List<IRideFollower> followers = new List<IRideFollower>();
        private string told;
        private bool tellPending;

        /// <summary>A carrier bound for it follows it: told when its place changes (until <see cref="Unfollow"/>).</summary>
        internal void Follow(IRideFollower follower)
        {
            if (followers.Count == 0) told = CurrentNode();
            if (!followers.Contains(follower)) followers.Add(follower);
        }

        internal void Unfollow(IRideFollower follower) => followers.Remove(follower);

        // The member arrived somewhere: when its place changed, the carriers following it are told once the events of this
        // instant are over (the member may move on at once).
        private void MemberMoved(Resources.Resource member)
        {
            if (followers.Count == 0 || tellPending) return;
            tellPending = true;
            member.GetSimClock().ScheduleEvent(new Tell(this), 0);
        }

        private sealed class Tell : IEvent
        {
            private readonly ElementRide ride;
            public Tell(ElementRide ride) { this.ride = ride; }
            public void Execute()
            {
                ride.tellPending = false;
                string now = ride.CurrentNode();
                if (now == ride.told || ride.followers.Count == 0) return;
                ride.told = now;
                foreach (var f in ride.followers.ToArray()) f.PlaceChanged(ride, now);
            }
        }

        /// <summary>The member it rides on.</summary>
        public Resources.Resource Member { get; }

        /// <summary>The places it can be at (network nodes), in declaration order.</summary>
        public IReadOnlyList<string> Nodes => nodes;

        /// <summary>The place it will be at when the member stands at <paramref name="node"/>: the place nearest to that node by
        /// the member's travel (ties: the first declared); without a travel model, or no node, the place nearest now.</summary>
        public string NearestTo(string node)
        {
            var travel = (Member as Resources.TaskExecutor)?.TravelModel;
            if (node == null || travel == null || Member.Mode == Resources.ResourceMode.Abstract) return CurrentNode();
            string best = nodes[0];
            double bestDistance = double.PositiveInfinity;
            foreach (string n in nodes)
            {
                double d = travel.Distance(node, n);
                if (d < bestDistance) { bestDistance = d; best = n; }
            }
            return best;
        }

        /// <summary>The place nearest to the member now (ties: the first declared).</summary>
        public string CurrentNode()
        {
            if (Member.Location == null) return nodes[0];
            string best = nodes[0];
            double bestDistance = double.PositiveInfinity;
            foreach (string n in nodes)
            {
                double d = Member.DistanceTo(n);
                if (d < bestDistance) { bestDistance = d; best = n; }
            }
            return best;
        }
    }
}
