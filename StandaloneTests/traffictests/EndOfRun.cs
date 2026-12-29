// What a run tells at its end of the vehicles on their way: the one that waits in traffic since long before, and the distance
// of the trips that have not ended.
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Headless;
using SimuLean.Results;
using SimuLean.Serialization;

static partial class Program
{
    static void EndOfRunTests()
    {
        Run("A vehicle that waits in traffic for a quarter of the run, and still does at its end, is told; not a short wait, one that ended, one off duty nor one on its way to park", TestLongTrafficWaitAtTheEnd);
        Run("The distance of the trips under way at the end is told when it is a noticeable share of the team's; the figure stays", TestDistanceUnderWayAtTheEnd);
        Run("A diagnosis up to a time tells of the trips under way what a run of that length does", TestDiagnosisOfATripUnderWay);
        Run("What is told at the end of a run is in its diagnosis, and once in a study whoever comes first in each run", TestEndNotesReachTheReader);
    }

    // The diagnosis is where the answers send the reader; and a study tells a cause once, whoever comes first in each run.
    static void TestEndNotesReachTheReader()
    {
        var set = new ResultSet();
        HeadlessModelFactory last = null;
        foreach (string who in new[] { "Ana", "Eva", "Leo" })
        {
            var c = Yard(true, "H", new[] { ("H", 0.0, 0.0), ("N", 100, 0), ("L", 1100, 0), ("D", 1200, 0) }, "H-N N-L L-D", ("one", "L", 0, 1), ("two", "L", 0, 1));
            var team = c.ResourceTeams[0];
            team.Members[0].Name = "V1"; team.Members[0].Properties = new List<string> { "first = 1" };
            team.Members.Add(new ResourceMemberConfig { Name = who });
            Break(c, "Vans[first == 1]", 400, 100000);
            Arrival(c, "elsewhere", Enumerable.Range(0, 100).Select(i => 90.0 * i).ToArray());
            Add(c, "out", "Sink");
            c.Connections.Add(new ConnectionConfig("elsewhere", "out", "General"));
            Leaves(c, out last, 8000);
            set.Runs.Add(new ResultRun { Scenario = "s", Replication = set.Runs.Count + 1, Results = RunResults.Capture(last) });
        }
        var told = ((System.Collections.IEnumerable)ModelDiagnosis.Of(last, last.Teams["Vans"].Clock)["warnings"]).Cast<string>().ToList();
        Check(told.Count(w => w.Contains("that have waited in traffic")) == 1, "the diagnosis lists it: " + string.Join(" | ", told));
        List<string> Notes(ResultSet s) => SimuLean.Optimization.StudySpec.ModelWarningNotes(s).Where(w => w.Contains("that have waited in traffic")).ToList();
        Check(Notes(set).Count == 1 && Notes(set)[0].Contains("'Ana'") && Notes(set)[0].Contains("in 2 more run(s)"), "one cause, one line: " + string.Join(" | ", Notes(set)));
        var back = ResultSetJson.Deserialize(ResultSetJson.Serialize(set));
        Check(Notes(back).Count == 1, "and from the results of a run outside the editor: " + string.Join(" | ", Notes(back)));
    }

    static List<string> EndWarnings(HeadlessModelFactory model, string about) => RunResults.Capture(model).Info.Warnings.Select(w => w.Text).Where(w => w.Contains(about)).ToList();

    static void Break(SimulationConfig c, string who, double at, double duration)
    {
        var off = new DowntimeConfig("off" + c.Downtimes.Count, "Timetable", who);
        off.Settings.Rows = new List<DowntimeIntervalSettings> { new DowntimeIntervalSettings { Start = at.ToString(System.Globalization.CultureInfo.InvariantCulture), Duration = duration } };
        c.Downtimes.Add(off);
    }

    static void TestLongTrafficWaitAtTheEnd()
    {
        const string Said = "that have waited in traffic";
        // V1 and V2 go from H for two loads at L; V1 stops between N and L, and V2 waits at N. Elsewhere items go on
        SimulationConfig Line(double from, double duration)
        {
            var c = Yard(true, "H", new[] { ("H", 0.0, 0.0), ("N", 100, 0), ("L", 1100, 0), ("D", 1200, 0) }, "H-N N-L L-D", ("one", "L", 0, 1), ("two", "L", 0, 1));
            var team = c.ResourceTeams[0];
            team.Members[0].Name = "V1"; team.Members[0].Properties = new List<string> { "first = 1" };
            team.Members.Add(new ResourceMemberConfig { Name = "V2" });
            if (duration > 0) Break(c, "Vans[first == 1]", from, duration);
            Arrival(c, "elsewhere", Enumerable.Range(0, 100).Select(i => 90.0 * i).ToArray());
            Add(c, "out", "Sink");
            c.Connections.Add(new ConnectionConfig("elsewhere", "out", "General"));
            return c;
        }
        List<string> Of(SimulationConfig c, double until = 8000)
        {
            Leaves(c, out var model, until);
            EndWarnings(model, Said);
            return EndWarnings(model, Said);
        }
        var said = Of(Line(400, 100000));
        Check(said.Count == 1 && said[0].Contains("'V2'") && said[0].Contains("'Vans'") && said[0].Contains("'N'") && said[0].Contains("'L'") && said[0].Contains("since t = 200") && said[0].Contains("simulean_diagnose"),
              "behind one that stopped: " + string.Join(" | ", said));
        var warm = Line(400, 100000);
        warm.WarmupTime = 7000;
        Check(Of(warm).Any(w => w.Contains("since t = 200")), "since when, whatever the warm-up: " + string.Join(" | ", Of(warm)));
        Check(Of(Line(400, 1000)).Count == 0, "a wait that ended: " + string.Join(" | ", Of(Line(400, 1000))));
        Check(Of(Line(0, 0), 250).Count == 0, "a short one under way");
        var night = Line(400, 100000);
        Break(night, "Vans", 450, 100000);
        Check(Of(night).Count == 0, "everybody off duty: " + string.Join(" | ", Of(night)));

        // V2 has nothing to do and goes to park behind V1, which stopped for good on the way
        var parks = Yard(true, "H", new[] { ("H", 0.0, 0.0), ("L", 100, 0), ("P", 1100, 0), ("D", 200, 100) }, "H-L L-P L-D", ("one", "L", 0, 1), ("two", "L", 0, 1));
        var vans = parks.ResourceTeams[0];
        vans.Members[0].Name = "V1"; vans.Members[0].Properties = new List<string> { "first = 1" };
        vans.Members.Add(new ResourceMemberConfig { Name = "V2" });
        vans.ParkingNodes = new List<string> { "P" }; vans.ParkWhenIdle = true;
        Break(parks, "Vans[first == 1]", 900, 100000);
        Leaves(parks, out var parked, 8000);
        Check(parked.Space.Traffic.LongestWait(8000) > 2000 && EndWarnings(parked, Said).Count == 0,
              $"one on its way to park holds up no work ({parked.Space.Traffic.LongestWait(8000)}): " + string.Join(" | ", EndWarnings(parked, Said)));
    }

    static void TestDiagnosisOfATripUnderWay()
    {
        const string Said = "a trip counts when it ends";
        int told = 0;
        foreach (var travel in new[] { TravelKind.Network, TravelKind.Straight })
            foreach (bool traffic in new[] { false, true })
                foreach (double warmup in new[] { 0.0, 20, 480 })
                foreach (double until in new[] { 40.0, 100, 101, 250, 499, 500, 640, 750, 3000 })
                {
                    var c = Yard(traffic && travel == TravelKind.Network, "H", new[] { ("H", 0.0, 0.0), ("L", 100, 0), ("M", 200, 0), ("D", 400, 0) }, "H-L L-M M-D", ("a", "L", 0, 1), ("b", "L", 0, 1));
                    c.ResourceTeams[0].Travel = travel;
                    if (warmup < until) c.WarmupTime = warmup;
                    var study = new SimuLean.Optimization.Study(c) { Threads = 1 }.WithRunTime(until);
                    var run = study.Run().Runs.Single().Results.Info.Warnings.Select(w => w.ToString()).Where(w => w.Contains(Said)).ToList();
                    var its = ((System.Collections.IEnumerable)study.Diagnose(until)["warnings"]).Cast<string>().Where(w => w.Contains(Said)).ToList();
                    told += run.Count;
                    Check(run.SequenceEqual(its), $"{travel}, traffic {traffic}, warm-up {warmup}, to t = {until}: the run '{string.Join(" | ", run)}', the diagnosis '{string.Join(" | ", its)}'");
                }
        Check(told > 10, "and most have something to tell: " + told);
    }

    static void TestDistanceUnderWayAtTheEnd()
    {
        const string Said = "a trip counts when it ends";
        foreach (bool traffic in new[] { false, true })
        {
            SimulationConfig Trips(int n) => Yard(traffic, "H", new[] { ("H", 0.0, 0.0), ("L", 100, 0), ("M", 200, 0), ("D", 400, 0) }, "H-L L-M M-D",
                                                 Enumerable.Range(0, n).Select(i => ("q" + i, "L", 0.0, 1.0)).ToArray());
            Leaves(Trips(1), out var first, 250);
            var said = EndWarnings(first, Said);
            Check(said.Count == 1 && said[0].Contains("'Vans'") && said[0].Contains("150 m") && said[0].Contains("100 m"), $"traffic {traffic}: 100 m empty counted, 150 loaded not: " + string.Join(" | ", said));
            Check(first.Teams["Vans"].Members[0].DistanceTravelled == 100, "the figure stays");
            Leaves(Trips(1), out var done, 1000);
            Check(EndWarnings(done, Said).Count == 0, "nobody on the way");
            Leaves(Trips(12), out var many, 100 + 9 * 600 + 150);
            // a slow track first: the time gone is not the share of the way
            var slow = Yard(traffic, "A", new[] { ("A", 0.0, 0.0), ("B", 40, 0), ("D", 60, 0) }, "A-B B-D", ("q", "A", 0.0, 1.0));
            slow.Network.Tracks[0].MaxSpeed = 0.1;
            Leaves(slow, out var crawl, 390);
            said = EndWarnings(crawl, Said);
            Check(said.Count == 1 && said[0].Contains("the 39 m "), $"traffic {traffic}: 390 s at 0.1 m/s: " + string.Join(" | ", said));
            Leaves(slow, out crawl, 410);
            Check(EndWarnings(crawl, Said).Any(w => w.Contains("the 50 m ")), $"traffic {traffic}: and 10 s at 1 m/s: " + string.Join(" | ", EndWarnings(crawl, Said)));
            Check(many.Teams["Vans"].Members[0].CurrentLeg != null && EndWarnings(many, Said).Count == 0, $"traffic {traffic}: 150 m of thousands: " + string.Join(" | ", EndWarnings(many, Said)));
        }
    }
}
