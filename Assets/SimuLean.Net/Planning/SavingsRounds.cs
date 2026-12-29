using System;
using System.Collections.Generic;
using SimuLean.Rules;

namespace SimuLean.Planning
{
    /// <summary>
    /// Makes the rounds of a team with a capacity: which loads go together, on which member, and in what order it stops. It
    /// joins the trips that save most driving (the savings method), hands the rounds out, those due first, and then moves
    /// loads from place to place, and changes one for another, while that makes the whole better. The whole is what all its
    /// members drive, plus the time until each delivery and the time it is late, by their weights.
    /// <para>A member does not leave to wait where its load is not taken yet: the round is kept until it is time to go, and a load that would
    /// hold up a round for longer than it saves is taken off it.</para>
    /// <para>It counts on the members that are about to be free. A load that cannot share goes alone. It does not look at the
    /// priorities: what is urgent has a due time. It gives the same answer to the same question: nothing is drawn.</para>
    /// </summary>
    [ChoiceRule("Savings rounds", Why = "For a team that delivers several loads per trip: decides which loads go together, on which member and in " +
                                        "what order it stops, for little driving and few late deliveries. The team's own rounds only take what " +
                                        "waits when a member leaves.")]
    public sealed class SavingsRounds : IFleetPlanner, IPlannerReads
    {
        [RuleParameter("What a unit of time late counts, for each load, against one of driving", Min = 0)]
        public double LateWeight = 10;

        [RuleParameter("What a unit of time until its delivery counts, for each load, against one of driving: higher sends more members sooner, lower fills them", Min = 0)]
        public double WaitWeight = 0.1;

        [RuleParameter("The most loads it plans at once, the first in the team's order: the time it takes grows fast with them", Min = 1, Max = 100)]
        public int MostLoads = 40;

        [RuleParameter("A member leaves at once, also to wait where its load is not taken yet; if not, it leaves in time to be there when it is")]
        public bool GoEarly;

        public PlannerReads Reads => PlannerReads.Rounds | PlannerReads.Absences;

        public void StartRun(PlannerRun run) { }

        public FleetPlan Plan(FleetSnapshot snapshot)
        {
            var routes = new RoundRoutes(snapshot, LateWeight, WaitWeight, Math.Max(1, MostLoads), GoEarly);
            if (routes.Loads == 0 || routes.Members == 0) return FleetPlan.None;
            routes.Solve();
            return routes.Plan();
        }
    }

    /// <summary>The routes of one question to <see cref="SavingsRounds"/>. A route is the stops of a member, one after another:
    /// the number of a load where it is picked up, that number plus how many loads there are where it is dropped. A round ends
    /// where nothing is left on board.</summary>
    internal sealed class RoundRoutes
    {
        private const double Tiny = 1e-9;
        // the difference between sums of this size that is only what adding them rounds off
        private static double Off(double sum) => Math.Max(Tiny, 1e-13 * Math.Abs(sum));

        // How many stops it looks at, over all the routes it tries, before it stops improving: about a second. A count, never a
        // time, so that the answer is the same on any computer. Reached with many loads in one vehicle only.
        private const long MostStops = 100_000_000;
        private long stops;

        private readonly double lateWeight, waitWeight;
        private readonly double now, latency;
        private readonly List<PlanTask> loads = new List<PlanTask>();
        private readonly List<PlanMember> members = new List<PlanMember>();
        private readonly List<List<int>> routes = new List<List<int>>();   // by member
        private readonly List<double> costs = new List<double>();
        private readonly bool[,] able;       // member, load
        private readonly double[,] share;    // the part of the member the load takes (1: nothing goes with it)
        private readonly int[] from, to;     // the places of the loads
        private readonly int[] startsAt;     // and where the members start
        private readonly int[] idlesAt;      // and where they go while nothing is given to them (−1: they stay)
        private readonly bool goEarly;
        private readonly Times[] times;      // by member; those of a class share theirs

        // The times of a class between the places, asked for once each.
        private sealed class Times
        {
            public PlanClass Class;
            public double[,] Empty, Loaded;
        }

        private readonly List<string> places = new List<string>();

        public RoundRoutes(FleetSnapshot s, double lateWeight, double waitWeight, int mostLoads, bool goEarly)
        {
            this.lateWeight = lateWeight;
            this.waitWeight = waitWeight;
            this.goEarly = goEarly;
            now = s.AppliesAt > s.Now ? s.AppliesAt : s.Now;
            latency = now - s.Now;
            foreach (var m in s.Members) if (!double.IsNaN(m.FreeAt)) members.Add(m);
            foreach (var t in s.Tasks)
                if (members.Exists(m => t.Eligible.Contains(m.Id))) loads.Add(t);
            // more than it looks at: the first in the team's order, those a place takes by now before those it does not yet
            if (loads.Count > mostLoads)
            {
                bool Early(PlanTask t) => !goEarly && t.NotBefore > now;
                int early = Math.Max(0, mostLoads - loads.FindAll(t => !Early(t)).Count), others = mostLoads - early;
                loads.RemoveAll(t => Early(t) ? --early < 0 : --others < 0);
            }
            int n = loads.Count, k = members.Count;
            from = new int[n];
            to = new int[n];
            for (int i = 0; i < n; i++) { from[i] = PlaceOf(loads[i].Pickup); to[i] = PlaceOf(loads[i].Drop); }
            startsAt = new int[k];
            idlesAt = new int[k];
            for (int v = 0; v < k; v++) { startsAt[v] = PlaceOf(members[v].FreePlace); idlesAt[v] = PlaceOf(members[v].IdlePlace); }
            times = new Times[k];
            able = new bool[k, n];
            share = new double[k, n];
            for (int v = 0; v < k; v++)
            {
                var c = s.ClassOf(members[v]);
                for (int o = 0; o < v; o++) if (times[o].Class == c) { times[v] = times[o]; break; }
                if (times[v] == null) times[v] = new Times { Class = c, Empty = Unknown(places.Count), Loaded = Unknown(places.Count) };
                for (int i = 0; i < n; i++)
                {
                    able[v, i] = loads[i].Eligible.Contains(members[v].Id);
                    share[v, i] = double.IsNaN(loads[i].Size) || double.IsNaN(members[v].Capacity) ? 1 : loads[i].Size / members[v].Capacity;
                }
                routes.Add(new List<int>());
                costs.Add(0);
            }
        }

        public int Loads => loads.Count;
        public int Members => members.Count;

        private int PlaceOf(string place)
        {
            if (place == null) return -1;   // nowhere in particular
            int at = places.IndexOf(place);
            if (at < 0) { at = places.Count; places.Add(place); }
            return at;
        }

        private static double[,] Unknown(int n)
        {
            var t = new double[n, n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) t[i, j] = -1;
            return t;
        }

        private double Drive(int v, int a, int b, bool loaded)
        {
            if (a < 0 || b < 0 || a == b) return 0;
            var of = loaded ? times[v].Loaded : times[v].Empty;
            if (of[a, b] < 0)
            {
                double t = loaded ? times[v].Class.LoadedTime(places[a], places[b]) : times[v].Class.EmptyTime(places[a], places[b]);
                of[a, b] = double.IsNaN(t) ? double.PositiveInfinity : t;
            }
            return of[a, b];
        }

        /// <summary>The best of two beginnings, each made better step by step: the rounds that save most driving, and one load after
        /// another where it adds least, those due first. Where little can go together, or much is due, the second is better.</summary>
        public void Solve()
        {
            HandOut(Join());
            Improve();
            var first = routes.ToArray();
            var its = costs.ToArray();
            for (int v = 0; v < members.Count; v++) { routes[v] = new List<int>(); costs[v] = 0; }
            var order = new List<int>();
            for (int i = 0; i < loads.Count; i++) order.Add(i);
            order.Sort((a, b) => ByDue(loads[a].Due, loads[b].Due, a, b));
            foreach (int i in order) Place(i, -1, null, 0, double.PositiveInfinity);
            Improve();
            // (what is left out costs nothing: more loads placed first)
            int placed = Stops(routes), before = Stops(first);
            if (placed > before || (placed == before && Total(costs) < Total(its) - Off(Total(its)))) return;
            for (int v = 0; v < members.Count; v++) { routes[v] = first[v]; costs[v] = its[v]; }
        }

        private static int Stops(IReadOnlyList<List<int>> of)
        {
            int n = 0;
            foreach (var r in of) n += r.Count;
            return n;
        }

        private static double Total(IReadOnlyList<double> costs)
        {
            double sum = 0;
            foreach (double c in costs) sum += c;
            return sum;
        }

        // What is due first, first; what is not due, last (NaN).
        private static int ByDue(double due, double other, int a, int b)
        {
            double x = double.IsNaN(due) ? double.PositiveInfinity : due, y = double.IsNaN(other) ? double.PositiveInfinity : other;
            return x != y ? x.CompareTo(y) : a.CompareTo(b);
        }

        // ── what a route costs ───────────────────────────────────────────────

        // From where and when its member is free (+∞: it cannot be done).
        private double CostOf(int v, List<int> route) => Follow(v, route, startsAt[v], members[v].FreeAt, false, out _);

        // One round by itself, from its first pick-up now and back to it: what the savings are measured by.
        private double TourOf(int v, List<int> round, out double late) => Follow(v, round, from[round[0]], now, true, out late);

        private double Follow(int v, List<int> route, int at, double time, bool tour, out double late)
        {
            int n = loads.Count, on = 0;
            stops += route.Count;
            int start = at;
            double drives = 0, waits = 0, full = 0;
            late = 0;
            var c = times[v].Class;
            var m = members[v];
            // its next planned stop: its work stands meanwhile, or the stop waits for the round it is in to end
            bool stopsAhead = !tour && m.AbsentUntil > now;
            if (stopsAhead && time >= m.AbsentFrom)
            {
                time = m.AbsentFrom > now && m.State == PlanMemberState.Busy ? time + (m.AbsentUntil - m.AbsentFrom) : Math.Max(time, m.AbsentUntil);
                stopsAhead = false;
            }
            void Stands()
            {
                if (!(time > m.AbsentFrom)) return;
                time += m.AbsentUntil - m.AbsentFrom;
                stopsAhead = false;
            }
            foreach (int stop in route)
            {
                bool pickup = stop < n;
                int i = pickup ? stop : stop - n, place = pickup ? from[i] : to[i];
                var t = loads[i];
                double drive = Drive(v, at, place, on > 0);
                if (!pickup && t.Work.HasValue) drive = 0;
                else if (!pickup && t.Travel >= 0) drive = t.Travel.Value;   // a time of its own: it goes alone
                at = place;
                drives += drive;
                if (stopsAhead && m.FinishesFirst && on == 0 && time >= m.AbsentFrom) { time += m.AbsentUntil - m.AbsentFrom; stopsAhead = false; }
                time += drive;
                if (stopsAhead && !m.FinishesFirst) Stands();
                if (pickup)
                {
                    if (!able[v, i]) return double.PositiveInfinity;
                    full += share[v, i];
                    if (full > 1 + Tiny) return double.PositiveInfinity;
                    on++;
                    time += Known(t.Work ?? t.Load ?? c.Load);
                    if (stopsAhead && !m.FinishesFirst) Stands();
                    continue;
                }
                if (time < t.NotBefore)   // false when it has none
                {
                    time = t.NotBefore;
                    if (stopsAhead && !m.FinishesFirst && time > m.AbsentFrom) { time = Math.Max(time, m.AbsentUntil); stopsAhead = false; }
                }
                if (!t.Work.HasValue) time += Known(t.Unload ?? c.Unload);
                if (stopsAhead && !m.FinishesFirst) Stands();
                full -= share[v, i];
                on--;
                waits += time - now;
                if (time > t.Due) late += time - t.Due;
            }
            if (tour) return drives + Drive(v, at, start, false);
            double cost = drives + waitWeight * waits + lateWeight * late;
            return double.IsNaN(cost) ? double.PositiveInfinity : cost;
        }

        private static double Known(double time) => double.IsNaN(time) ? 0 : time;   // it is planned with what is known

        // ── the rounds ───────────────────────────────────────────────────────

        /// <summary>Each load by itself; then, again and again, the two rounds that save most driving become one, while any do
        /// and no more time is late by it.</summary>
        private List<List<int>> Join()
        {
            int n = loads.Count;
            var rounds = new List<List<int>>();
            var tours = new List<double>();
            var lates = new List<double>();
            for (int i = 0; i < n; i++)
            {
                var alone = new List<int> { i, i + n };
                rounds.Add(alone);
                tours.Add(TourOf(FirstAble(alone), alone, out double late));
                lates.Add(late);
            }
            // what each two save, one after the other; only those of a round just made are looked at again
            var saves = new Dictionary<(List<int>, List<int>), (double saving, List<int> joined, double tour, double late)>();
            void Look(int a, int b)
            {
                var joined = Joined(rounds[a], rounds[b]);
                int v = FirstAble(joined);
                if (v < 0) return;
                double tour = TourOf(v, joined, out double late), saving = tours[a] + tours[b] - tour;
                if (saving > Off(tours[a] + tours[b]) && late <= lates[a] + lates[b] + Off(late)) saves[(rounds[a], rounds[b])] = (saving, joined, tour, late);
            }
            for (int a = 0; a < rounds.Count; a++) for (int b = 0; b < rounds.Count; b++) if (a != b) Look(a, b);
            while (true)
            {
                int first = -1, second = -1;
                (double saving, List<int> joined, double tour, double late) best = default;
                for (int a = 0; a < rounds.Count; a++)
                    for (int b = 0; b < rounds.Count; b++)
                        if (a != b && saves.TryGetValue((rounds[a], rounds[b]), out var s) && s.saving > best.saving + Off(s.tour)) { best = s; first = a; second = b; }
                if (first < 0) return rounds;
                rounds[first] = best.joined;
                tours[first] = best.tour;
                lates[first] = best.late;
                rounds.RemoveAt(second);
                tours.RemoveAt(second);
                lates.RemoveAt(second);
                if (second < first) first--;
                for (int o = 0; o < rounds.Count; o++) if (o != first) { Look(first, o); Look(o, first); }
            }
        }

        // The pick-ups of both, then the drops of both.
        private List<int> Joined(List<int> a, List<int> b)
        {
            int n = loads.Count;
            var all = new List<int>(a.Count + b.Count);
            foreach (var r in new[] { a, b }) foreach (int stop in r) if (stop < n) all.Add(stop);
            foreach (var r in new[] { a, b }) foreach (int stop in r) if (stop >= n) all.Add(stop);
            return all;
        }

        // The first member that can carry these loads together (−1: none).
        private int FirstAble(List<int> round)
        {
            for (int v = 0; v < members.Count; v++) if (!double.IsInfinity(CostOf(v, round))) return v;
            return round.Count == 2 ? 0 : -1;
        }

        /// <summary>Each round to the member it costs least with after what it has already, those due first.</summary>
        private void HandOut(List<List<int>> rounds)
        {
            double DueOf(List<int> r)
            {
                double due = double.PositiveInfinity;
                foreach (int stop in r) if (stop < loads.Count && loads[stop].Due < due) due = loads[stop].Due;
                return due;
            }
            var order = new List<int>();
            var dues = rounds.ConvertAll(DueOf);
            for (int i = 0; i < rounds.Count; i++) order.Add(i);
            order.Sort((a, b) => ByDue(dues[a], dues[b], rounds[a][0], rounds[b][0]));
            foreach (int r in order) if (!Append(rounds[r])) foreach (int stop in rounds[r]) if (stop < loads.Count) Append(new List<int> { stop, stop + loads.Count });
        }

        private bool Append(List<int> round)
        {
            int best = -1;
            double least = double.PositiveInfinity, cost = 0;
            for (int v = 0; v < members.Count; v++)
            {
                var route = new List<int>(routes[v]);
                route.AddRange(round);
                double c = CostOf(v, route);
                if (double.IsInfinity(c) || !(c - costs[v] < least - Off(c))) continue;
                best = v; least = c - costs[v]; cost = c;
            }
            if (best < 0) return false;
            routes[best].AddRange(round);
            costs[best] = cost;
            return true;
        }

        // ── better, step by step ─────────────────────────────────────────────

        /// <summary>Moves one load to its best place, changes two for each other, and moves a round as it is, until none helps.</summary>
        private void Improve()
        {
            long most = stops + MostStops / 2;   // each beginning its half
            for (int pass = 0; pass < 50; pass++)   // each step makes it better, so it ends by itself; a bound for a rounding
            {
                bool any = false;
                for (int i = 0; i < loads.Count; i++) if (stops < most) any |= Move(i);
                for (int i = 0; i < loads.Count; i++) for (int j = i + 1; j < loads.Count; j++) if (stops < most) any |= Change(i, j);
                for (int v = 0; v < members.Count; v++) any |= MoveOneRound(v);
                if (!any || stops >= most) return;
            }
        }

        private int RouteOf(int load) => routes.FindIndex(r => r.Contains(load));

        private bool Move(int i)
        {
            int of = RouteOf(i);
            if (of < 0) return false;
            var without = new List<int>(routes[of]);
            without.Remove(i);
            without.Remove(i + loads.Count);
            double left = CostOf(of, without);
            return Place(i, of, without, left, costs[of] - left - Tiny * Math.Max(1, Math.Abs(costs[of])));
        }

        // The load where it adds least, if that is under `most`; `without`: the route it leaves (of −1: it had none).
        private bool Place(int i, int of, List<int> without, double left, double most)
        {
            int n = loads.Count, into = -1;
            double best = most, cost = 0;
            List<int> better = null;
            for (int v = 0; v < members.Count; v++)
            {
                if (!able[v, i]) continue;
                var route = new List<int>(v == of ? without : routes[v]);
                double before = v == of ? left : costs[v];
                for (int p = 0; p <= route.Count; p++)
                {
                    route.Insert(p, i);
                    for (int d = p + 1; d <= route.Count; d++)
                    {
                        route.Insert(d, i + n);
                        double c = CostOf(v, route);
                        if (c - before < best) { best = c - before - Off(c); into = v; cost = c; better = new List<int>(route); }
                        route.RemoveAt(d);
                        if (d < route.Count && route[d] < n && !Fits(v, route, d)) break;   // one more on board from here on: too much
                    }
                    route.RemoveAt(p);
                }
            }
            if (into < 0) return false;
            if (of >= 0) { routes[of] = without; costs[of] = left; }
            routes[into] = better;
            costs[into] = cost;
            return true;
        }

        // Up to and with the stop `last`, nothing is overloaded.
        private bool Fits(int v, List<int> route, int last)
        {
            double full = 0;
            for (int k = 0; k <= last; k++)
            {
                full += route[k] < loads.Count ? share[v, route[k]] : -share[v, route[k] - loads.Count];
                if (full > 1 + Tiny) return false;
            }
            return true;
        }

        // Where the round that begins at this stop of the member's route ends: the stop after it.
        private int RoundEnd(int v, int start)
        {
            int on = 0;
            do on += routes[v][start++] < loads.Count ? 1 : -1; while (on > 0);
            return start;
        }

        // The first of its rounds that is better somewhere else.
        private bool MoveOneRound(int v)
        {
            for (int start = 0; start < routes[v].Count; start = RoundEnd(v, start)) if (MoveRound(v, start)) return true;
            return false;
        }

        // A round, as it is, to its best place between two others (or first, or last).
        private bool MoveRound(int of, int start)
        {
            var round = routes[of].GetRange(start, RoundEnd(of, start) - start);
            var without = new List<int>(routes[of]);
            without.RemoveRange(start, round.Count);
            double left = CostOf(of, without), best = costs[of] - left - Tiny * Math.Max(1, Math.Abs(costs[of]));
            int into = -1;
            double cost = 0;
            List<int> better = null;
            for (int v = 0; v < members.Count; v++)
            {
                var others = v == of ? without : routes[v];
                double before = v == of ? left : costs[v];
                int on = 0;
                for (int p = 0; p <= others.Count; p++)
                {
                    if (on == 0)
                    {
                        var route = new List<int>(others);
                        route.InsertRange(p, round);
                        double c = CostOf(v, route);
                        if (c - before < best) { best = c - before - Off(c); into = v; cost = c; better = route; }
                    }
                    if (p < others.Count) on += others[p] < loads.Count ? 1 : -1;
                }
            }
            if (into < 0) return false;
            routes[of] = without;
            costs[of] = left;
            routes[into] = better;
            costs[into] = cost;
            return true;
        }

        private bool Change(int i, int j)
        {
            int n = loads.Count, a = RouteOf(i), b = RouteOf(j);
            if (a < 0 || b < 0) return false;
            List<int> Swapped(List<int> route) => route.ConvertAll(s => s == i ? j : s == j ? i : s == i + n ? j + n : s == j + n ? i + n : s);
            var ra = Swapped(routes[a]);
            double ca = CostOf(a, ra);
            if (double.IsInfinity(ca)) return false;
            if (a == b)
            {
                if (!(ca < costs[a] - Tiny * Math.Max(1, Math.Abs(costs[a])))) return false;
                routes[a] = ra; costs[a] = ca;
                return true;
            }
            var rb = Swapped(routes[b]);
            double cb = CostOf(b, rb), before = costs[a] + costs[b];
            if (!(ca + cb < before - Tiny * Math.Max(1, Math.Abs(before)))) return false;
            routes[a] = ra; costs[a] = ca;
            routes[b] = rb; costs[b] = cb;
            return true;
        }

        // ── not too early ────────────────────────────────────────────────────

        // The route without what is too early for its first round (`given`), and when to look at that again (+∞: nothing is). A load
        // that holds the round up for longer than a trip of its own takes is left off it, unless it is late then; where the round only waits at its first
        // drop it may as well leave later: the member is given nothing until then.
        private double InTime(int v, List<int> route, out List<int> given)
        {
            given = route;
            double again = double.PositiveInfinity;
            if (route.Count == 0) return again;
            int n = loads.Count, end = RoundEnd(v, 0);
            var round = route.GetRange(0, end);
            var rest = route.GetRange(end, route.Count - end);
            while (round.Count > 0)
            {
                double free = members[v].FreeAt, waits = WaitsOf(v, startsAt[v], round, free, out _, out _), drives = DriveOf(v, round);
                WaitsOf(v, startsAt[v], round, free + waits, out int load, out double held);
                if (waits > held + Tiny * Math.Max(1, now)) { held = waits; load = round.Find(s => s >= n) - n; }   // the first drop
                var without = load < 0 ? null : round.FindAll(s => s % n != load);
                if (load >= 0 && without.Count > 0)
                {
                    var alone = new List<int> { load, load + n };
                    if (held > DriveOf(v, without) + TourOf(v, alone, out _) - drives && !LaterAlone(v, round, without, alone))
                    {
                        double its = WaitsOf(v, startsAt[v], alone, free, out _, out _);
                        if (its > Tiny * Math.Max(1, now)) again = Math.Min(again, free + its);
                        round = without;
                        continue;
                    }
                }
                if (!(waits > Tiny * Math.Max(1, now))) break;
                double leaves = LeavesFrom(v, round, free + waits);
                if (!MayWait(v, leaves)) break;
                given = new List<int>();
                return Math.Min(again, leaves);
            }
            if (round.Count < end) { given = round; given.AddRange(rest); }
            return again;
        }

        // Whether every member would be later with a load on a trip of its own, after what it has, than it is in the round.
        private bool LaterAlone(int v, List<int> round, List<int> without, List<int> alone)
        {
            double LateOf(int m, List<int> route) { Follow(m, route, startsAt[m], members[m].FreeAt, false, out double late); return late; }
            double inRound = LateOf(v, round), tiny = Tiny * Math.Max(1, now);
            for (int m = 0; m < members.Count; m++)
            {
                if (!able[m, alone[0]]) continue;
                var before = m == v ? without : routes[m];
                var after = new List<int>(before);
                after.AddRange(alone);
                if (LateOf(m, after) - LateOf(m, before) <= inRound - LateOf(v, without) + tiny) return false;
            }
            return true;
        }

        // When a member given nothing has to be given the round: it goes to where it idles meanwhile, and leaves from there.
        private double LeavesFrom(int v, List<int> round, double leaves)
        {
            if (idlesAt[v] < 0 || idlesAt[v] == startsAt[v]) return leaves;
            double there = members[v].FreeAt + Drive(v, startsAt[v], idlesAt[v], false);
            double waits = WaitsOf(v, idlesAt[v], round, there, out _, out _);
            return waits > 0 ? Math.Min(leaves, there + waits) : double.NegativeInfinity;   // it would be late from there: now
        }

        // Whether it can be given nothing until it leaves: the question is asked in time for the plan to take effect by then, and
        // the member does not stop meanwhile until after it.
        private bool MayWait(int v, double leaves)
        {
            double tiny = Tiny * Math.Max(1, now), from = members[v].AbsentFrom, until = members[v].AbsentUntil;
            if (latency > 0 ? leaves - latency < now - tiny : !(leaves > now + tiny)) return false;
            return !(from <= leaves + tiny) || until <= leaves - tiny;
        }

        // How long the member, leaving at `time`, waits at the first drop of a round; and at which later one it waits longest (−1:
        // none), and how long.
        private double WaitsOf(int v, int start, List<int> round, double time, out int load, out double held)
        {
            int n = loads.Count, at = start, on = 0;
            double first = double.NaN;
            load = -1;
            held = 0;
            foreach (int stop in round)
            {
                bool pickup = stop < n;
                var t = loads[stop % n];
                int place = pickup ? from[stop] : to[stop - n];
                time += !pickup && t.Work.HasValue ? 0 : !pickup && t.Travel >= 0 ? t.Travel.Value : Drive(v, at, place, on > 0);
                at = place;
                on += pickup ? 1 : -1;
                if (pickup) { time += Known(t.Work ?? t.Load ?? times[v].Class.Load); continue; }
                double wait = time < t.NotBefore ? t.NotBefore - time : 0;
                time += wait;
                if (!t.Work.HasValue) time += Known(t.Unload ?? times[v].Class.Unload);
                if (double.IsNaN(first)) first = wait;
                else if (wait > held + Tiny * Math.Max(1, now)) { held = wait; load = stop - n; }
            }
            return double.IsNaN(first) ? 0 : first;
        }

        private double DriveOf(int v, List<int> round) => round.Count == 0 ? 0 : TourOf(v, round, out _);

        // ── the answer ───────────────────────────────────────────────────────

        public FleetPlan Plan()
        {
            int n = loads.Count;
            if (routes.TrueForAll(r => r.Count == 0)) return FleetPlan.None;   // the times are not known, or there is no way
            var plan = new FleetPlan { Objective = 0 };
            for (int v = 0; v < members.Count; v++)
            {
                string id = members[v].Id;
                plan.Objective += costs[v];
                var round = new List<PlanStop>();
                int on = 0;
                var route = routes[v];
                double leaves = goEarly ? double.PositiveInfinity : InTime(v, route, out route);
                if (!double.IsInfinity(leaves) && leaves > now + Tiny * Math.Max(1, now))
                {
                    double ask = latency > 0 ? Math.Max(leaves - latency, now) : leaves;   // before this plan takes effect it would not be heard
                    if (!(plan.AskAgainAt <= ask)) plan.AskAgainAt = ask;
                }
                foreach (int stop in route)
                {
                    on += stop < n ? 1 : -1;
                    round.Add(stop < n ? PlanStop.Pickup(loads[stop].Id) : PlanStop.Drop(loads[stop - n].Id));
                    if (on > 0) continue;
                    if (round.Count == 2) plan.Give(id, round[0].Task);
                    else plan.Round(id, round);
                    round.Clear();
                }
            }
            return plan;
        }
    }
}
