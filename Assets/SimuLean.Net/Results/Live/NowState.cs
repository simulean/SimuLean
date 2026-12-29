using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Headless;

namespace SimuLean.Results.Live
{
    /// <summary>An element's or resource's state at the capture and since when.</summary>
    public readonly struct StateNow
    {
        public readonly string State;
        public readonly double Since;
        public StateNow(string state, double since) { State = state; Since = since; }
    }

    /// <summary>A team at the capture: members free, on a task, and requests waiting (<see cref="TeamMetrics"/>).</summary>
    public readonly struct TeamNow
    {
        public readonly int Free, Busy, Waiting;
        public TeamNow(int free, int busy, int waiting) { Free = free; Busy = busy; Waiting = waiting; }
    }

    /// <summary>
    /// What the model is doing at the moment of a capture — each element's and resource's current state and since when,
    /// each team's free / busy members and requests waiting, each list's pulls pending — beside the statistics of
    /// <see cref="RunResults"/>, for the live interface (<see cref="LiveSummary"/>). Opt-in
    /// (<see cref="Capture"/>, which sets <see cref="RunResults.Now"/>): a run's results and the reference baselines keep
    /// their shape. Read-only: it reads the state trackers and the readers <see cref="TeamMetrics"/> /
    /// <see cref="ListMetrics"/>, it computes no statistic.
    /// </summary>
    public sealed class NowState
    {
        public double Time { get; }
        /// <summary>By element name (and by the results' resource id for resources).</summary>
        public IReadOnlyDictionary<string, StateNow> Elements => elements;
        public IReadOnlyDictionary<string, StateNow> Resources => resources;
        /// <summary>By the team's name as the results name it.</summary>
        public IReadOnlyDictionary<string, TeamNow> Teams => teams;
        public IReadOnlyDictionary<string, int> ListPending => listPending;

        /// <summary>Loads aboard vehicles and trains, or set down by them and not taken in yet, and items on foot: in the model, and in the content
        /// statistic of none of its elements.</summary>
        public int LoadsUnderWay { get; private set; }

        private readonly Dictionary<string, StateNow> elements = new Dictionary<string, StateNow>(StringComparer.Ordinal);
        private readonly Dictionary<string, StateNow> resources = new Dictionary<string, StateNow>(StringComparer.Ordinal);
        private readonly Dictionary<string, TeamNow> teams = new Dictionary<string, TeamNow>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> listPending = new Dictionary<string, int>(StringComparer.Ordinal);

        public NowState(double time) { Time = time; }

        public void SetElement(string name, string state, double since) => elements[name] = new StateNow(state, since);
        public void SetResource(string id, string state, double since) => resources[id] = new StateNow(state, since);
        public void SetTeam(string name, int free, int busy, int waiting) => teams[name] = new TeamNow(free, busy, waiting);
        public void SetListPending(string name, int pending) => listPending[name] = pending;

        /// <summary>Reads the model now into <paramref name="results"/>' <see cref="RunResults.Now"/> (and returns it).</summary>
        public static NowState Capture(HeadlessModelFactory model, RunResults results)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            double now = model.Clock.GetSimulationTime();
            var s = new NowState(now);
            foreach (var kv in model.GetAllElements())
                s.SetElement(kv.Value.Name, kv.Value.CurrentState.Name ?? "", kv.Value.CurrentStateSince);
            var ids = RunResults.ResourceIds(model);
            foreach (var ex in model.Executors) s.SetResource(ids[ex].id, ex.CurrentState.Name ?? "", ex.CurrentStateSince);
            foreach (var kv in model.Teams)
            {
                var d = kv.Value;
                TeamMetrics.TryRead(d, TeamMetrics.Free, now, out double free);
                TeamMetrics.TryRead(d, TeamMetrics.Busy, now, out double busy);
                TeamMetrics.TryRead(d, TeamMetrics.Waiting, now, out double waiting);
                s.SetTeam(d.Name ?? kv.Key, (int)free, (int)busy, (int)waiting);
            }
            foreach (var kv in model.Lists)
                if (ListMetrics.TryRead(kv.Value, ListMetrics.Pending, now, out double pending))
                    s.SetListPending(kv.Value.Name ?? kv.Key, (int)pending);
            // a milk run counts its trains' loads as held, and no link enters them into its content
            s.LoadsUnderWay = ModelDiagnosis.LoadsUnderWay(model) + model.GetAllElements().Values.OfType<Resources.MilkRun>().Sum(m => m.GetQueueLength());
            if (results != null) results.Now = s;
            return s;
        }
    }
}
