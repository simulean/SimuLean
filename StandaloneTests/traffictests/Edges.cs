// Small floors by hand: what a vehicle that is stopped, cut short or taken back leaves behind for the others.
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Resources;
using SimuLean.Transport;

static partial class Program
{
    // tracks of 10 both ways, speed 1, one vehicle on a node
    sealed class Floor
    {
        public readonly SimClock Clock = new SimClock(1);
        public readonly TransportNetwork Net = new TransportNetwork();
        public readonly TrafficControl Traffic;
        public readonly TrafficNetworkTravel Travel;
        public readonly List<string> Said = new List<string>();

        public Floor(string tracks, double turn = 0)
        {
            int i = 0;
            foreach (string t in tracks.Split(' '))
            {
                var p = t.Split('-');
                foreach (string n in p) if (Net.GetNode(n) == null) Net.AddNode(n, turn > 0 && n == "B" ? 0 : 10 * i++, 0, turn > 0 && n == "B" ? 10 : 0);
                Net.AddTrack(p[0], p[1], 10, true, TrackType.TravelPath);
            }
            Traffic = new TrafficControl(Net, 1, 1);
            Travel = new TrafficNetworkTravel(new NetworkTravel(Net, 1), Traffic) { TurnTime = turn };
        }

        public TaskExecutor Car(string name, string home, string park = null)
        {
            var v = new TaskExecutor(name, Clock, ResourceMode.Spatial) { HomeNode = home, TravelModel = Travel };
            if (park != null) { v.ParkWhenIdle = true; v.Parking = new ParkingPool(new[] { park }); }
            Traffic.AddMember(v);
            cars.Add(v);
            return v;
        }

        private readonly List<TaskExecutor> cars = new List<TaskExecutor>();
        public void Go(double until) { Traffic.Reset(); foreach (var v in cars) v.Start(); foreach (var (t, a) in todo) Schedule(Clock, t, a); Clock.AdvanceClock(until); }
        private readonly List<(double, Action)> todo = new List<(double, Action)>();
        public void At(double t, Action a) => todo.Add((t, a));
        public void Say(string what) => Said.Add(what + "@" + Clock.GetSimulationTime().ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        public TaskSequence Way(params object[] steps)
        {
            var s = new TaskSequence(TaskType.Process);
            foreach (object x in steps) if (x is string node) s.Travel(node); else s.Process(Convert.ToDouble(x));
            return s;
        }
        public void Break(TaskExecutor v, double from, double to, StopMode mode)
        {
            StopToken token = null;
            At(from, () => token = v.Stop(new StopRequest(ElementState.STOPPED) { Mode = mode }));
            At(to, () => v.Resume(token));
        }

        private sealed class Crane : ICrossingUser
        {
            public LevelCrossing X; public bool Waits; public Action Close;
            public void CrossingClear(LevelCrossing c) { Waits = false; Close(); }
            public bool AwaitsCrossings(List<LevelCrossing> into) { if (Waits) into.Add(X); return Waits; }
        }
        public void CraneAt(LevelCrossing x, double at, double time)
        {
            var c = new Crane { X = x };
            c.Close = () => { Say("crane"); Schedule(Clock, Clock.GetSimulationTime() + time, () => Traffic.Open(x, c)); };
            At(at, () => { if (Traffic.Close(x, c)) c.Close(); else c.Waits = true; });
        }
        // the same, now
        public void CraneNow(LevelCrossing x, double time)
        {
            var c = new Crane { X = x };
            c.Close = () => { Say("crane"); Schedule(Clock, Clock.GetSimulationTime() + time, () => Traffic.Open(x, c)); };
            if (Traffic.Close(x, c)) c.Close(); else c.Waits = true;
        }
    }

    static void TestKnotAtACrossing()
    {
        // V1's body rests over the crossing the crane waits for, and V1 waits for A, where V2 waits for the crossing: whoever comes last
        foreach (double done in new[] { 45.0, 60 })
        {
            var f = new Floor("A-X X-S X-B A-D");
            var x = f.Traffic.DeclareCrossing("X");
            TaskExecutor v1 = f.Car("V1", "A"), v2 = f.Car("V2", "D");
            f.Traffic.SetBody(v1, 15, 0);
            f.At(0, () => v1.Execute(f.Way("S", 30, "D").Callback(() => f.Say("V1"))));
            f.At(16, () => v2.Execute(f.Way("A", done - 26, "B").Callback(() => f.Say("V2"))));
            f.CraneAt(x, 40, 5);
            f.Go(10000);
            Check(f.Said.Exists(s => s.StartsWith("V1")) && f.Said.Exists(s => s.StartsWith("V2")) && f.Said.Exists(s => s.StartsWith("crane")) && f.Traffic.DeadlocksResolved == 1,
                  $"V2 leaves at {done}: {string.Join(" ", f.Said)}, forced {f.Traffic.DeadlocksResolved} {f.Traffic.DescribeWaits()}");
        }
    }

    static void TestCutPastACrossing()
    {
        // on its way to park at C when its break begins: past the crossing, not on it
        var f = new Floor("A-X X-B B-C");
        var x = f.Traffic.DeclareCrossing("X");
        var v = f.Car("V", "A", "C");
        f.At(0, () => v.Execute(f.Way(1)));
        f.Break(v, 5, 1005, StopMode.AfterCurrent);
        f.At(6, () => Check(v.Location == "B", "it will rest at B: " + v.Location));
        f.CraneAt(x, 30, 5);
        f.At(500, () => Check(v.Location == "B" && f.Traffic.NodesHeldBy(v).SequenceEqual(new[] { "B" }), $"at {v.Location}"));
        f.Go(3000);
        Check(string.Join(" ", f.Said) == "crane@30", string.Join(" ", f.Said));
        Near(v.DistanceEmpty, 30, "every metre once");
    }

    static void TestBreakThatBeginsAtTheEnd()
    {
        // V1 rests at B: driven past, whether its break was asked for during its task or afterwards
        foreach (double asked in new[] { 5.0, 25 })
        {
            var f = new Floor("A-B B-C B-D");
            TaskExecutor v1 = f.Car("V1", "D"), v2 = f.Car("V2", "A");
            f.At(0, () => v1.Execute(f.Way("B", 10)));
            f.Break(v1, asked, 10000, StopMode.AfterCurrent);
            f.At(30, () => v2.Execute(f.Way("C").Callback(() => f.Say("V2"))));
            f.Go(20000);
            Check(string.Join(" ", f.Said) == "V2@50", $"asked for at {asked}: {string.Join(" ", f.Said)}");
        }
    }

    static void TestTakenBackIntoAZone()
    {
        // V1 leaves a zone of two, V2 enters, and V1 is given work in the same instant: it does not go back in
        var f = new Floor("P-D D-A D-B A-C");
        f.Traffic.DeclareZone("Z", new[] { "A", "B", "D" }, 2);
        TaskExecutor v1 = f.Car("V1", "A", "C"), v2 = f.Car("V2", "P"), v3 = f.Car("V3", "B");
        f.At(0, () => { v3.Execute(f.Way(100)); v1.Execute(f.Way(10)); });
        f.At(5, () => v2.Execute(f.Way("D", 50)));
        int most = 0;
        f.At(10, () => Schedule(f.Clock, 10, () => v1.Execute(f.Way(30))));
        for (int t = 10; t < 60; t += 5) f.At(t + 0.5, () => most = Math.Max(most, f.Traffic.ZoneOccupancy("Z")));
        f.Go(500);
        Check(most == 2, $"{most} in a zone of 2");
    }

    static void TestWaitCutShort()
    {
        // V2 waits for B from 5 on; at 95 it is given work where it stands
        var f = new Floor("A-B B-C");
        TaskExecutor v1 = f.Car("V1", "C"), v2 = f.Car("V2", "A", "C");
        f.At(0, () => v1.Execute(f.Way("B", 200)));
        f.At(4, () => v2.Execute(f.Way(1)));
        f.At(95, () => v2.Execute(f.Way(500)));
        f.Go(400);
        Check(f.Traffic.Waits == 1 && f.Traffic.TotalWait == 90 && f.Traffic.LongestWait(400) == 90, $"{f.Traffic.Waits} waits, {f.Traffic.TotalWait}, the longest {f.Traffic.LongestWait(400)}");
    }

    static void TestTrackTimesAfterAStop()
    {
        var f = new Floor("A-B");
        var v = f.Car("V", "A");
        f.At(0, () => v.Execute(f.Way("B").Callback(() => f.Say("V"))));
        f.Break(v, 4, 104, StopMode.Immediate);
        f.At(105, () =>
        {
            string place = v.PlaceIfTaken(out double at);
            Check(place == "B" && at == 110 && v.CurrentLeg.SegmentStartTime == 100, $"a planner is told {place} at {at}; the track from {v.CurrentLeg.SegmentStartTime}");
        });
        f.Go(500);
        Check(string.Join(" ", f.Said) == "V@110", string.Join(" ", f.Said));
    }

    static void TestNotBackOnAClosedCrossing()
    {
        // it leaves the crossing, which closes in that instant, and is given other work before the instant is over
        var f = new Floor("A-P A-B");
        var x = f.Traffic.DeclareCrossing("A");
        var v = f.Car("V", "A", "P");
        f.At(0, () => v.Execute(f.Way(1)));
        f.At(1, () => Schedule(f.Clock, 1, () =>
        {
            f.CraneNow(x, 5);
            v.Execute(f.Way("B").Callback(() => f.Say("V")));
            Check(!(x.IsClosed && x.Vehicles > 0), "the crane and the vehicle are both on the crossing");
        }));
        f.Go(100);
        Check(string.Join(" ", f.Said) == "crane@1 V@31", $"it goes on to P and comes back when the crossing is open: {string.Join(" ", f.Said)}");
    }

    sealed class RailUser : ICrossingUser
    {
        public LevelCrossing Awaits; public Action Clear;
        public void CrossingClear(LevelCrossing c) { Awaits = null; Clear(); }
        public bool AwaitsCrossings(List<LevelCrossing> into) { if (Awaits != null) into.Add(Awaits); return Awaits != null; }
    }

    static void TestKnotWithTwoRailUsers()
    {
        // V1 stands over Y and waits for A, where V2 waits for X; the crane that closes X waits for Y, another works on X until 200
        var f = new Floor("A-Y Y-S A-X X-B A-D");
        var y = f.Traffic.DeclareCrossing("Y"); var x = f.Traffic.DeclareCrossing("X");
        TaskExecutor v1 = f.Car("V1", "A"), v2 = f.Car("V2", "D");
        f.Traffic.SetBody(v1, 15, 0);
        f.At(0, () => v1.Execute(f.Way("S", 100, "D").Callback(() => f.Say("V1"))));
        f.At(26, () => v2.Execute(f.Way("A", 5, "B").Callback(() => f.Say("V2"))));
        RailUser worker = new RailUser(), waiter = new RailUser();
        f.At(30, () => f.Traffic.Close(x, worker));
        f.At(200, () => f.Traffic.Open(x, worker));
        waiter.Clear = () => { f.Say("crane"); f.Traffic.Open(x, waiter); f.Traffic.Open(y, waiter); };
        f.At(35, () => { f.Traffic.Close(x, waiter); if (!f.Traffic.Close(y, waiter)) waiter.Awaits = y; });
        var before = SimLog.WarningSink;
        SimLog.WarningSink = _ => { };
        try { f.Go(5000); } finally { SimLog.WarningSink = before; }
        Check(string.Join(" ", f.Said) == "crane@225 V1@230 V2@245", $"all go on once the first crane has left: {string.Join(" ", f.Said)}");
    }

    sealed class HandsOver : ITaskInterruption
    {
        public bool CanInterrupt(TaskSequence t, TaskStep s, PreemptMode m) => true;
        public bool InterruptsOnStop(TaskSequence t, TaskStep s) => true;
        public void Interrupted(TaskSequence t, TaskExecutor e, PreemptMode m, bool byStop) { }
        public void Paused(TaskSequence t, TaskExecutor e, bool p) { }
    }

    static void TestDrivenPastWhoeverTheStopLeavesFree()
    {
        foreach (string what in new[] { "idle", "charging", "at a job it hands over" })
        {
            var f = new Floor("A-B B-C B-D");
            TaskExecutor v1 = f.Car("V1", "B"), v2 = f.Car("V2", "A");
            if (what == "charging")
            {
                v1.Battery = new Battery(f.Clock, 100, "V1") { ChargePerTime = 0.01, Initial = 0.5 };
                v1.Energy = new EnergyPolicy { OpportunityBelow = 0.9, ChargeTo = 1, ReleaseAbove = 0, ChargeBelow = 0.1 };
            }
            bool job = what.EndsWith("over");
            f.At(0, () => { var w = f.Way(job ? 100 : 1); if (job) w.Interruption = new HandsOver(); v1.Execute(w); });
            f.Break(v1, 15, 10000, job ? StopMode.Immediate : StopMode.AfterCurrent);
            f.At(30, () => v2.Execute(f.Way("C").Callback(() => f.Say("V2"))));
            f.Go(20000);
            Check(string.Join(" ", f.Said) == "V2@50", $"stopped while {what}: {string.Join(" ", f.Said)}");
        }
    }

    static void TestTrackGivenDuringAStop()
    {
        // V2 waits at A for B, free from 50 on, and is stopped from 20 to 120
        var f = new Floor("A-B B-C");
        TaskExecutor v1 = f.Car("V1", "B"), v2 = f.Car("V2", "A");
        f.At(0, () => v1.Execute(f.Way(50, "C")));
        f.At(4, () => v2.Execute(f.Way("B").Callback(() => f.Say("V2"))));
        f.Break(v2, 20, 120, StopMode.Immediate);
        f.At(121, () => { string p = v2.PlaceIfTaken(out double at); Check(p == "B" && at == 130 && v2.CurrentLeg.SegmentStartTime == 120, $"a planner is told {p} at {at}"); });
        f.Go(1000);
        Check(string.Join(" ", f.Said) == "V2@130", string.Join(" ", f.Said));
    }

    static void TestTrafficStartedAgain()
    {
        // vehicles held back, breaks and a crane: the same whether the traffic was started once or several times
        string Once(int starts)
        {
            var f = new Floor("A-B B-C C-D D-A B-S C-T");
            var cars = new[] { f.Car("V1", "A", "S"), f.Car("V2", "C", "T"), f.Car("V3", "D") };
            for (int k = 1; k < starts; k++) { f.Traffic.Reset(); foreach (var v in cars) v.Start(); }
            int n = 0;
            for (int k = 0; k < 6; k++) { var v = cars[k % 3]; string to = "ACBTDS"[k].ToString(); f.At(60 * k, () => { if (v.IsAvailable) v.Execute(f.Way(to, 5).Callback(() => f.Say(v.Name + ++n))); }); }
            f.Break(cars[0], 3, 40, StopMode.AfterCurrent);
            f.Go(2000);
            var handlers = (Delegate)typeof(Resource).GetField("RestsStopped", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(cars[0]);
            return string.Join(" ", f.Said) + $" listened to by {handlers.GetInvocationList().Length}, {f.Traffic.TotalWait}";
        }
        Check(Once(1) == Once(6), $"started once: {Once(1)}; six times: {Once(6)}");
    }

    static void TestStandingOverACrossing()
    {
        // the place is 10 from the crossing
        foreach (var (length, over) in new[] { (12.0, true), (8.0, false) })
        {
            var f = new Floor("A-B B-C");
            f.Traffic.DeclareCrossing("B");
            var v = f.Car("V", "A");
            f.Traffic.SetBody(v, length, 1);
            f.At(0, () => v.Execute(f.Way("C", 5, "B", "A", "C")));
            var said = new List<string>();
            var before = SimLog.WarningSink;
            SimLog.WarningSink = said.Add;
            try { f.Go(200); } finally { SimLog.WarningSink = before; }
            Check(said.Count(w => w.Contains("'V' stands at 'C'") && w.Contains("level crossing 'B'")) == (over ? 1 : 0), $"{length} m long, said once: {string.Join(" | ", said)}");
        }
    }

    static void TestHeadingTakenBack()
    {
        // it had no heading yet: a first move taken back gives it none
        foreach (string park in new[] { null, "P" })
        {
            var f = new Floor("A-P A-B", turn: 4);
            var v = f.Car("V", "A", park);
            f.At(0, () => v.Execute(f.Way(1)));
            f.At(1, () => Schedule(f.Clock, 1, () => v.Execute(f.Way("B").Callback(() => f.Say("V")))));
            f.Go(100);
            Check(string.Join(" ", f.Said) == "V@11", $"set off to {park ?? "nowhere"} first: {string.Join(" ", f.Said)}");
        }
    }
}
