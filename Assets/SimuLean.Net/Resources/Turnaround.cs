using System;

namespace SimuLean.Resources
{
    /// <summary>
    /// A member's turnaround (a team's <c>turnaround.*</c>): after each task it completes the member is not free until it
    /// has been turned round — a bay or a bed cleaned, a vehicle readied — for <see cref="Time"/>, with the crew of
    /// <see cref="Crew"/> when there is one. Why: a pool member released by its job is not ready for the next one at once,
    /// and holding it at an element of the flow for its cleaning makes the item wait for the cleaning too.
    /// <para>The turnaround is the member's own work (<see cref="OwnWorkKind.Turnaround"/>): never taken by a request or by
    /// priority, paused (not interrupted) by the member's stop, and an AfterCurrent stop waits for it as for a task. While
    /// the crew is on its way the member shows <see cref="ElementState.WAITING_FOR_RESOURCE"/> (not busy); during the time
    /// <see cref="ElementState.SETUP"/> (busy: the work that readies it between two uses, as a station's setup), and the crew
    /// PROCESSING with the member as its requester. A task that gave up its wait (withdrawn) is not followed by one.</para>
    /// </summary>
    public sealed class MemberTurnaround
    {
        /// <param name="time">The turnaround's time, drawn when it starts (a negative or NaN draw is 0).</param>
        /// <param name="crew">The crew's use (its own per member), or null: the member turns round alone.</param>
        public MemberTurnaround(Func<double> time, StationResources crew = null)
        {
            Time = time ?? throw new ArgumentNullException(nameof(time));
            Crew = crew;
        }

        /// <summary>The turnaround's time, drawn when the timed part starts.</summary>
        public Func<double> Time { get; }

        /// <summary>The crew's use (dispatcher, requirements, priority), or null.</summary>
        public StationResources Crew { get; }

        private ResourceJob job;
        private bool crewThere;

        // ── the steps of one turnaround (TaskExecutor.Turn) ──

        internal void AskCrew(TaskExecutor member)
        {
            crewThere = Crew == null;
            if (Crew == null) return;
            job = Crew.Acquire(member, null, () => { crewThere = true; member.Continue(); });
        }

        internal bool CrewThere() => crewThere;

        internal double Draw()
        {
            double t = Time();
            return double.IsNaN(t) || t < 0 ? 0 : t;
        }

        internal void ReleaseCrew()
        {
            if (Crew != null && job != null) Crew.ProcessEnded(job);
            job = null;
        }

        /// <summary>A new run: a crew still asked for or at work is let go.</summary>
        internal void Reset()
        {
            if (Crew != null && job != null && job.Request.State == RequestState.Pending) Crew.Cancel(job);
            job = null;
            crewThere = false;
        }
    }
}
