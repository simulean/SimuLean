using System;

namespace SimuLean.Resources
{
    /// <summary>
    /// Work a team will be asked for and is not yet: the transport of a load that is not ready to leave its element (in
    /// process there, on its way to it, or being brought out of its storage), told to a team whose planner looks ahead
    /// (<see cref="IBatchPlanning.LooksAhead"/>). It is a piece of information: nothing is requested, promised or kept for it.
    /// </summary>
    public sealed class AnnouncedWork
    {
        private readonly Func<bool> isComing;
        private readonly Action<ResourceRequest> renew;

        internal AnnouncedWork(ResourceRequest as_, Func<double> readyIn, Func<bool> isComing = null, Action<ResourceRequest> renew = null)
        {
            Request = as_; ReadyIn = readyIn; Blocked = readyIn == null;
            this.isComing = isComing;
            this.renew = renew;
        }

        /// <summary>Its load is in work in its element, or its carrier still has to put it down there, however late.</summary>
        internal bool IsComing() => isComing != null && isComing();

        /// <summary>Its priority and due time as they would be if it were asked for now.</summary>
        internal void Renew() => renew?.Invoke(Request);

        /// <summary>The request as it would be made now, never made: its load, place, priority and requirements. Its
        /// <see cref="ResourceRequest.Work"/> is the one the true request will have.</summary>
        public ResourceRequest Request { get; }

        /// <summary>The time until it is expected to be ready (NaN = not known now; draws nothing).</summary>
        public Func<double> ReadyIn { get; }

        /// <summary>The load is ready and nobody has been asked for: where it goes has no room (<see cref="ReadyIn"/> is
        /// null).</summary>
        public bool Blocked { get; }
    }
}
