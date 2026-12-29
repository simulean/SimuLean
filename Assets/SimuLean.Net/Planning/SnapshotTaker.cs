using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Resources;

namespace SimuLean.Planning
{
    /// <summary>The state of a team at one question, and what its ids stand for.</summary>
    internal sealed class TakenSnapshot
    {
        public FleetSnapshot State;
        public readonly Dictionary<string, ResourceRequest> RequestOf = new Dictionary<string, ResourceRequest>(StringComparer.Ordinal);
        public readonly Dictionary<string, TaskExecutor> MemberOf = new Dictionary<string, TaskExecutor>(StringComparer.Ordinal);
    }

    /// <summary>Writes down the state of a team for its planner: looking changes nothing, and draws nothing.</summary>
    internal sealed class SnapshotTaker
    {
        private readonly WorkBook work;
        private readonly Dictionary<TaskExecutor, string> memberIds = new Dictionary<TaskExecutor, string>();
        private readonly List<PlanClass> classes = new List<PlanClass>();
        private readonly List<TaskExecutor> classSample = new List<TaskExecutor>();
        private int number;

        public SnapshotTaker(WorkBook work) { this.work = work; }

        public void Start()
        {
            memberIds.Clear();
            classes.Clear();
            classSample.Clear();
            number = 0;
        }

        /// <param name="reads">What the planner says it reads: the rest is not told.</param>
        /// <param name="last">The last plan (null: none).</param>
        public TakenSnapshot Take(ResourceDispatcher team, double now, PlannerReads reads, FleetPlan last, List<ResourceRequest> waiting,
            List<ResourceRequest> held, List<TaskExecutor> free, Func<ResourceRequest, TaskExecutor, bool> accepts)
        {
            bool Reads(PlannerReads what) => (reads & what) != 0;
            var s = new FleetSnapshot { Number = ++number, Now = now, AppliesAt = now, Period = team.BatchPeriod, Last = last };
            var taken = new TakenSnapshot { State = s };
            var inHand = new Dictionary<TaskExecutor, List<string>>();
            work.Follow(waiting, held, inHand, s.Closed);
            foreach (var r in waiting) if (r.Location != null) team.SayOutOfReach(r);

            foreach (var m in team.Members) IdOf(m);   // in the team's order, whoever is free
            // the members: the free ones in member order, then the others in the team's
            var isFree = new HashSet<TaskExecutor>(free);
            var members = new List<TaskExecutor>(free);
            foreach (var m in team.Members) if (!isFree.Contains(m)) members.Add(m);
            foreach (var m in members)
            {
                string id = IdOf(m);
                taken.MemberOf[id] = m;
                var p = new PlanMember { Id = id, Class = ClassOf(m).Name };
                if (isFree.Contains(m)) { p.State = PlanMemberState.Free; p.FreePlace = m.PlaceIfTaken(out double at); p.FreeAt = at; }
                else
                {
                    p.State = m.IsDown || m.IsInputBlocked ? PlanMemberState.Stopped : PlanMemberState.Busy;
                    if (m.ExpectFree(out double then, out string place)) { p.FreeAt = then; p.FreePlace = m.Mode == ResourceMode.Spatial ? place : null; }
                }
                if (inHand.TryGetValue(m, out var has)) p.InHand = has;
                if (Reads(PlannerReads.Absences) && m.NextPlannedStop(out double from, out double until, out bool finishesFirst)) { p.AbsentFrom = from; p.AbsentUntil = until; p.FinishesFirst = finishesFirst; }
                if (Reads(PlannerReads.Charge) && m.Energy != null && m.Battery != null)
                {
                    p.Charge = m.Battery.Fraction;
                    p.ChargeBelow = m.Energy.ChargeBelow;
                    p.ChargeTime = m.Battery.TimeToCharge(m.Energy.ChargeTo);
                }
                if (Reads(PlannerReads.Rounds) && team.CanCarrySeveral(m)) p.Capacity = team.Capacity;
                if (Reads(PlannerReads.Rounds)) p.IdlePlace = m.IdlePlaceFrom(p.FreePlace);
                s.Members.Add(p);
            }
            s.Classes.AddRange(classes);
            if (Reads(PlannerReads.Traffic)) s.Traffic = PlanTraffic.Of(team.Members, IdOf);

            foreach (var r in waiting)
            {
                work.TryWork(r.Work, out var k);
                var t = Told(r, k, s, members, accepts);
                if (Reads(PlannerReads.Rounds) && team.Capacity > 0 && t.Pickup != null && t.Drop != null && Round.CanBeMade(r)) t.Size = r.Size;
                taken.RequestOf[t.Id] = r;
                s.Tasks.Add(t);
            }
            foreach (var k in work.InOrder)
            {
                if (k.Announced == null) continue;
                k.Announced.Renew();
                if (k.Announced.Blocked)
                {
                    if (!Reads(PlannerReads.Blocked)) continue;
                    var b = Told(k.Announced.Request, k, s, members, accepts);
                    b.AskedAt = double.NaN;
                    s.Blocked.Add(b);
                    continue;
                }
                if (!Reads(PlannerReads.Announced)) continue;
                double left = k.Announced.ReadyIn();
                if (double.IsNaN(left)) continue;   // not known now (its station is stopped, its carrier was taken): not told meanwhile
                var t = Told(k.Announced.Request, k, s, members, accepts);
                t.AskedAt = double.NaN;
                t.ReadyAt = now + WorkBook.ToldIn(k, left, now);
                if (t.Drop == null && !t.Travel.HasValue) t.Travel = double.NaN;   // where it goes is not chosen yet
                s.Announced.Add(t);
            }
            return taken;
        }

        // A request as a task; members: those of the snapshot, in its order.
        private static PlanTask Told(ResourceRequest r, KnownWork k, FleetSnapshot s, List<TaskExecutor> members, Func<ResourceRequest, TaskExecutor, bool> accepts)
        {
            var e = r.Estimate;
            bool transport = r.TaskType == TaskType.Transport;
            var t = new PlanTask
            {
                Id = k.Id, Kind = r.TaskType.ToString(), Pickup = r.Location, From = r.Requester?.Name, To = r.Destination?.Name,
                Drop = e != null ? e.EndPlace : transport ? r.DropLocation ?? r.Destination?.Location : r.Location,
                AskedAt = k.Since, Priority = r.Priority, Due = r.DueTime, NotBefore = r.NotBefore,
            };
            if (!transport) t.Work = e?.Work ?? double.NaN;
            else if (e == null) t.Load = t.Travel = t.Unload = double.NaN;   // its requester gives the times and does not tell them
            else { t.Load = e.Load; t.Travel = e.Travel; t.Unload = e.Unload; }
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (!accepts(r, m)) continue;
                // no way to it from where it is (or will be): it may not do it, as in a batch
                string from = s.Members[i].FreePlace ?? PlaceOf(m);
                if (from != null && r.Location != null && double.IsInfinity(m.TravelModel?.Distance(from, r.Location) ?? 0)) continue;
                t.Eligible.Add(s.Members[i].Id);
            }
            return t;
        }

        private static string PlaceOf(TaskExecutor m) => m.Mode == ResourceMode.Spatial ? m.Location : null;

        // A member's id is its name; two of the same name get a number, so an answer names one of them only.
        public string IdOf(TaskExecutor m)
        {
            if (memberIds.TryGetValue(m, out string id)) return id;
            id = m.Name ?? "";
            for (int n = 2; memberIds.ContainsValue(id); n++) id = (m.Name ?? "") + "#" + n.ToString(CultureInfo.InvariantCulture);
            memberIds[m] = id;
            return id;
        }

        // Members with the same distances, speeds and own load / unload times are of one class.
        private PlanClass ClassOf(TaskExecutor m)
        {
            for (int i = 0; i < classes.Count; i++)
            {
                var o = classSample[i];
                if (ReferenceEquals(o, m) || (o.Mode == m.Mode && o.LoadTime == m.LoadTime && o.UnloadTime == m.UnloadTime && SameTravel(o, m))) return classes[i];
            }
            var c = new PlanClass("C" + (classes.Count + 1).ToString(CultureInfo.InvariantCulture),
                                  (a, b) => m.Mode == ResourceMode.Spatial && m.TravelModel != null ? m.TravelModel.Distance(a, b) : 0,
                                  (a, b, loaded) => m.TravelTime(a, b, loaded))
            { Load = Math.Max(0, m.LoadTime), Unload = Math.Max(0, m.UnloadTime) };
            classes.Add(c);
            classSample.Add(m);
            return c;
        }

        private static bool SameTravel(TaskExecutor a, TaskExecutor b)
            => a.Mode != ResourceMode.Spatial || ReferenceEquals(a.TravelModel, b.TravelModel)
               || (a.TravelModel is ITravelTimes t && b.TravelModel != null && t.SameTimesAs(b.TravelModel));
    }
}
