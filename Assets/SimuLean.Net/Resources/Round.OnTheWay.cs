using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    // Collecting while it delivers: at every stop it looks again at what waits, and takes what lengthens the round little enough.
    // The stops there were keep their order. A load is only taken to be picked up before the next drop: one that suits better
    // after it is left until then, for whoever comes first. So nothing waits for a member that may be held at a full place.
    internal sealed partial class GatheredRound
    {
        private sealed class Stop
        {
            public IRoundLoad Load; public bool IsPickUp;
            public string Place => IsPickUp ? Load.PickUp : Load.Drop;
        }

        private readonly Dictionary<IRoundLoad, double> sizes = new Dictionary<IRoundLoad, double>();
        private readonly List<Stop> route = new List<Stop>();   // the stops to come, in order; its task has them laid out
        private bool delivering;
        private double on, most, detourLeft;   // aboard now; the most there has been; how much longer the round may still be made
        private (int pickUp, int drop) place;  // before which stops the load just accepted goes

        private void StartDelivering(TaskSequence t)
        {
            delivering = true;
            on = most = used;
            detourLeft = team.MaxDetour;
            var rest = new List<IRoundLoad>(taken);
            for (string at = Carrier.Location; rest.Count > 0; at = route[route.Count - 1].Place)
            {
                var next = NextDrop(rest, at);
                rest.Remove(next);
                route.Add(new Stop { Load = next });
            }
            team.GatherFor(this);
            LayOut(t);
        }

        private void LayOut(TaskSequence t)
        {
            string at = Carrier.Location;
            for (int k = 0; k < route.Count; k++)
            {
                var stop = route[k];
                if (stop.Place != at) t.Travel(stop.Place);
                at = stop.Place;
                if (stop.IsPickUp)
                {
                    t.Callback(() => Take(stop.Load));
                    stop.Load.AppendLoad(t);
                }
                else stop.Load.AppendDelivery(t);
                t.Callback(() => Done(stop));
                if (k < route.Count - 1) t.Expand(LookAgain).Passing();
            }
            t.Callback(() => team.RoundEnded(taken.Count, most, task));
        }

        private void Done(Stop stop)
        {
            route.Remove(stop);
            on += stop.IsPickUp ? sizes[stop.Load] : -sizes[stop.Load];
            most = Math.Max(most, on);
            if (stop.IsPickUp) stop.Load.SetOff();
        }

        private void LookAgain(TaskSequence t)
        {
            Watch(false);
            if (Carrier.IsWorkPaused)   // what it put down was taken in while it is stopped: it looks when it runs
            {
                Watch(true);
                t.HoldUntil(() => !Carrier.IsWorkPaused, ResourceStates.WAITING).Expand(LookAgain);
                return;
            }
            if (!team.GatherFor(this)) return;
            t.DropRest();
            LayOut(t);
        }

        private bool IsOnTheWay(ResourceRequest r)
        {
            if (!CanBeMade(r) || r.Size > team.Capacity + Tolerance) return false;
            var load = LoadOf(r);
            string drop = load.ExpectedDrop;
            if (drop == null || r.Location == null || (onlyDrop != null && drop != onlyDrop)) return false;
            return FindPlace(r.Location, drop, r.Size, load.NotBefore, detourLeft, granted: false);
        }

        // Where the round gets longer by least, if it may: the pick-up before stop i and the drop before stop j, or after the last.
        // Nothing waits for a place that is not open yet: a load for one is put down last, and the others before it.
        private bool FindPlace(string pickUp, string drop, double size, double opens, double allowed, bool granted)
        {
            int n = route.Count;
            double room = on;
            bool fits = false;
            for (int k = 0; k < n && !fits; k++)   // (most of what waits in a long line does not, and the ways to it take longer to work out)
            {
                fits = !(room + size > team.Capacity + Tolerance);
                room += route[k].IsPickUp ? sizes[route[k].Load] : -sizes[route[k].Load];
            }
            if (!fits) return false;
            double now = team.Clock.GetSimulationTime();
            bool opensLater = opens > now;
            bool WaitsAt(Stop s) => !s.IsPickUp && s.Load.NotBefore > now && !(s.Load.NotBefore <= opens);
            var toPickUp = new double[n + 1]; var fromPickUp = new double[n + 1]; var toDrop = new double[n + 1]; var fromDrop = new double[n + 1];
            var leg = new double[n + 1]; var aboard = new double[n + 1];   // [k]: from the stop before k (0 = where it stands) to stop k
            string before = Carrier.Location;
            double load = on;
            for (int k = 0; k <= n; k++)
            {
                string next = k < n ? route[k].Place : null;
                toPickUp[k] = DistanceOf(before, pickUp);
                toDrop[k] = DistanceOf(before, drop);
                fromPickUp[k] = next == null ? 0 : DistanceOf(pickUp, next);
                fromDrop[k] = next == null ? 0 : DistanceOf(drop, next);
                leg[k] = next == null ? 0 : DistanceOf(before, next);
                aboard[k] = load;
                if (k == n) break;
                load += route[k].IsPickUp ? sizes[route[k].Load] : -sizes[route[k].Load];
                before = next;
            }
            double direct = DistanceOf(pickUp, drop), best = allowed + 1e-9 * (1 + allowed + direct);
            bool found = false, afterADrop = false;
            for (int i = 0; i < n; i++)   // before the last drop: after it the round is over
            {
                if (i > 0 && WaitsAt(route[i - 1])) break;
                afterADrop |= i > 0 && !route[i - 1].IsPickUp;
                if (granted && afterADrop) break;
                if (!route[i].IsPickUp && route[i].Place == (i > 0 ? route[i - 1].Place : Carrier.Location)) continue;   // first all that is for the place where it stands
                double there = toPickUp[i] + fromPickUp[i] - leg[i];
                for (int j = i; j <= n && !(aboard[j] + size > team.Capacity + Tolerance); j++)
                {
                    if (j > i && WaitsAt(route[j - 1])) break;
                    double longer = j == i ? toPickUp[i] + direct + fromDrop[i] - leg[i] : there + toDrop[j] + fromDrop[j] - leg[j];
                    if (opensLater && j < n) continue;
                    if (!(found ? longer < best - 1e-9 : longer <= best) || !KeepsOrder(i, j, pickUp, drop)) continue;
                    best = longer;
                    if (afterADrop) return false;   // better later: it looks again there
                    found = true;
                    place = (i, j);
                }
            }
            return found;
        }

        // What it collects respects the team's order of the drops too: a load loaded last is not put down from behind another.
        private bool KeepsOrder(int pickUp, int drop, string newPickUp, string newDrop)
        {
            if (team.DropOrder == DropOrder.Nearest) return true;
            var there = new List<IRoundLoad>();   // aboard, in the order they were loaded; null = the new one
            foreach (var l in taken) if (route.Exists(s => s.Load == l && !s.IsPickUp)) there.Add(l);
            string at = Carrier.Location;
            bool Down(IRoundLoad l, string to)
            {
                int k = there.IndexOf(l);
                bool may = team.DropOrder == DropOrder.LastLoadedFirst ? k == there.Count - 1 : k == 0 || to == at;
                there.RemoveAt(k);
                at = to;
                return may;
            }
            for (int k = 0; k <= route.Count; k++)
            {
                if (k == pickUp) { there.Add(null); at = newPickUp; }
                if (k == drop && !Down(null, newDrop)) return false;
                if (k == route.Count) break;
                var s = route[k];
                if (s.IsPickUp) { there.Add(s.Load); at = s.Place; }
                else if (!Down(s.Load, s.Place)) return false;
            }
            return true;
        }

        // Its destination may have given it a place of its own (a slot, a lane) when it was granted: by that one now. False where
        // the order of the drops and the room aboard leave none for that place: picked up after a drop, it could be what that drop waits for.
        private bool PutOnTheWay(IRoundLoad load)
        {
            if (!FindPlace(load.PickUp, load.Drop, sizes[load], load.NotBefore, double.MaxValue, granted: true)) return false;
            double before = Length();
            route.Insert(place.drop, new Stop { Load = load });
            route.Insert(place.pickUp, new Stop { Load = load, IsPickUp = true });
            detourLeft = Math.Max(0, detourLeft - Math.Max(0, Length() - before));
            return true;
        }

        private double Length()
        {
            double d = 0;
            string at = Carrier.Location;
            foreach (var s in route) { d += DistanceOf(at, s.Place); at = s.Place; }
            return d;
        }
    }
}
