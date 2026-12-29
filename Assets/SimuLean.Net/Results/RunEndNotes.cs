using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Collections;
using SimuLean.Headless;
using SimuLean.Resources;

namespace SimuLean.Results
{
    /// <summary>
    /// What can only be told once the run is over, from what is under way at its end or from all that happened in it: added to
    /// the run's warnings when its results are captured (<see cref="RunInfo.Warnings"/>). They only read the model, so that
    /// capturing twice, or in the middle of a run, says each thing once. A model that has not run says nothing.
    /// </summary>
    internal static class RunEndNotes
    {
        /// <summary>Due times that could not be kept are told from this many on, when they are nearly all: a few are orders that
        /// came late.</summary>
        private const int ManyImpossible = 5;
        private const double NearlyAll = 0.9;

        /// <summary>The distance of the trips under way is told from this share of the team's whole distance on. Each member leaves
        /// one trip uncounted at most, so this is a run of some ten trips each or fewer; in a longer one it changes no
        /// conclusion.</summary>
        private const double NoticeableShare = 0.1;

        public static IEnumerable<RunWarning> Of(HeadlessModelFactory model, double now)
        {
            if (!(now > 0)) yield break;
            string unit = ResultMetrics.TimeUnitName(model.Clock.Context.Calendar.SecondsPerUnit);
            foreach (var team in model.Teams.Values.Distinct())
            {
                if (DueTooSoon(team, unit) is string due) yield return new RunWarning(due, key: "due:" + team.Name);
                if (OpensTooLate(team, now, unit) is string opens) yield return new RunWarning(opens, key: "opens:" + team.Name);
                if (OnTheWay(team) is string way) yield return new RunWarning(way, key: "way:" + team.Name);
            }
            foreach (var reaction in model.ReactionsById.Values)
                foreach (var (wait, late) in reaction.LateMessages)
                    yield return new RunWarning($"[SimuLean] Reaction '{reaction.Name}': {late} message(s) '{wait.Message}' came after the wait for them had ended, so they changed nothing in this reaction: its limit is " +
                                 $"duration = {N(wait.Duration)}, and what follows the wait had been done as timed out. If they were meant to, give the wait a longer limit, or have them sent sooner.",
                                 key: "late:" + reaction.Name + ":" + wait.Index);
            foreach (var milk in model.GetAllElements().Values.OfType<MilkRun>())
                if (LeftUndelivered(milk, model, unit) is string left) yield return new RunWarning(left, key: "left:" + milk.Name);
            foreach (var list in model.Lists.Values.Distinct())
                foreach (var field in list.FieldStatistics.Values)
                    if (TextsLeftOut(list, field) is string texts) yield return new RunWarning(texts, key: "texts:" + list.Name + ":" + field.Field);
            if (WaitsInTraffic(model, now, unit) is string waits) yield return new RunWarning(waits, key: "traffic");
        }

        private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private static string DueTooSoon(ResourceDispatcher team, string unit)
        {
            int n = team.DueImpossible, of = team.DueLookedAt;
            if (n < ManyImpossible || n < NearlyAll * of) return null;
            // a time allowed (600) typed as a due time gives one before the item was made; else the due time is what it says, and too
            // soon. What most of them are: the first items of a run may come before a time allowed
            bool allowed = 2 * team.DueBeforeItWas > n;
            int alike = allowed ? team.DueBeforeItWas : n - team.DueBeforeItWas;
            var (item, from, asked, due, soonest) = team.FirstImpossible(allowed);
            string wayOut = allowed ? $"A due time is a time of the run, not a time allowed: for that, dueTime = now() + {N(due > 0 ? due : 100)}."
                : $"The time left when it was asked for ({(due < asked ? "none: it was past due by " + N(asked - due) : N(due - asked))}) is shorter than what the work takes ({N(soonest - asked)}): " +
                  "give it a later due time, or ask for it sooner.";
            string example = item != null ? $"'{item.GetId()}' of '{from?.Name}'" : $"that of '{from?.Name}'";
            return $"[SimuLean] Resource team '{team.Name}': {n} of its {of} tasks with a due time were due before it could be done, even with a member free at the place: the first{(alike < n ? $" of {alike} alike" : "")}, {example}, " +
                   $"was asked for at t = {N(asked)}, due at t = {N(due)}, and takes until t = {N(soonest)} at least (times in {unit}). So they are late whatever the team does. " +
                   wayOut;
        }

        // Places that nothing ever entered, brought by whoever it was: one that was served and opens again after the end is a run
        // cut there.
        private static string OpensTooLate(ResourceDispatcher team, double now, string unit)
        {
            int n = 0;
            ResourceDispatcher.OpenWork first = null;
            foreach (var w in team.Open)
            {
                if (!(w.NotBefore > now) || (w.To?.StatsCollector is { } its && !double.IsNaN(its.LastEntryTime))) continue;
                n++;
                if (first == null || w.NotBefore < first.NotBefore) first = w;
            }
            if (first == null) return null;
            return $"[SimuLean] Resource team '{team.Name}': {n} of its loads are for places that open after the end of the run, so nothing was delivered there: the first, for '{first.To?.Name}', " +
                   $"not before t = {N(first.NotBefore)}, and the run ended at t = {N(now)} (times in {unit}). Run it for longer, or correct transportBy.notBefore of '{first.From?.Name}': it is a time of the run.";
        }

        // Teams that move by times only (an axis, a time function) have no distances to speak of.
        private static string OnTheWay(ResourceDispatcher team)
        {
            int n = 0;
            double far = 0, counted = 0;
            foreach (var m in team.Members)
            {
                if (m.Mode != ResourceMode.Spatial || m.TravelModel is AxisTravel || m.TravelModel is FunctionTravel) continue;
                counted += m.DistanceTravelled;
                double d = m.DistanceUnderWay();
                if (!(d > 0) || double.IsInfinity(d)) continue;
                n++;
                far += d;
            }
            if (n == 0 || far < NoticeableShare * (counted + far)) return null;
            return $"[SimuLean] Resource team '{team.Name}': {n} of its members were on a trip when the run ended, and the {N(far)} m they had come on it are not in the team's distance ({N(counted)} m): " +
                   "a trip counts when it ends. If the distance matters, run it for longer, or until the last trip ends.";
        }

        // A field that holds texts only is one to choose by (a colour), monitored as every field is unless told otherwise: it has no
        // figures to mistake. With numbers beside the texts, its figures are of a part of the entries.
        private static string TextsLeftOut(SimList list, ListFieldStats field)
        {
            int n = field.TextsLeftOut, numbers = field.AtPush.Count;
            return n == 0 || numbers == 0 ? null
                : $"[SimuLean] List '{list.Name}': the statistics of the field '{field.Field}' leave out {n} of the {n + numbers} values that came in, which are texts (the first, '{field.FirstText}'): " +
                  "they are of the numbers only. Give the field a number in every entry, or do not monitor it.";
        }

        // Loads that a milk run leaves for good, with nothing left to happen: a run cut by its end has them on their way. That they stay
        // is what its settings say, so it tells what was left, and where to look.
        private static string LeftUndelivered(MilkRun milk, HeadlessModelFactory model, string unit)
        {
            double end = model.Clock.Context.Run.FinishTime;
            if (double.IsNaN(end) || RunMonitor.LastMovement(model.GetAllElements().Values) > end) return null;   // it went on: a shift began
            var left = milk.LeftAtOrigins();
            if (left.Count == 0) return null;
            string wait = milk.ReadyMaxWait > 0 ? $"its longest wait is over (readyMaxWait = {N(milk.ReadyMaxWait)})" : "it has no longest wait (readyMaxWait = 0)";
            return $"[SimuLean] Milk run '{milk.Name}': {left.Sum(o => o.Loads)} load(s) were left undelivered, with room where they go: {string.Join(", ", left.Select(o => $"{o.Loads} at '{o.Origin.Name}'"))}. " +
                   $"Nothing was left to happen from t = {N(end)} on (in {unit}): a train stood at the depot, no departure was due for them, and {wait}. " +
                   "Look at the filter of their flow (one that opens later is not waited for) and at readyRule.";
        }

        // A blocked fleet does not stall the model while something else moves: the symptom, not a verdict. A stall says it itself.
        private static string WaitsInTraffic(HeadlessModelFactory model, double now, string unit)
        {
            var traffic = model.Space?.Traffic;
            var run = model.Clock.Context.Run;
            if (traffic == null || run.Stalled || run.Deadlocked || run.NoProgress) return null;
            var waiting = traffic.WaitingSince(now * (1 - ModelDiagnosis.NoProgressShare));
            if (waiting.Count == 0) return null;
            var (vehicle, at, next, since) = waiting[0];
            foreach (var w in waiting) if (w.since < since) (vehicle, at, next, since) = w;
            return $"[SimuLean] Vehicles that have waited in traffic for a quarter of the run or more, and still do at its end: {waiting.Count}. The first, '{vehicle.Name}' of the team '{vehicle.Team?.Name}', " +
                   $"stands at '{at}' and waits to go on to '{next}' since t = {N(since)}, of {N(now)} (times in {unit}). A part of the fleet may be blocked while the rest of the model goes on, " +
                   "and then the results are those of the vehicles left. simulean_diagnose lists what each member is doing.";
        }
    }
}
