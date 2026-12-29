// Standalone tests of the engine side of the agent interface: a study checked on
// the built model before it runs (unknown / ambiguous targets, statistics and states with "did you mean", factors on an
// unused distribution, unbuildable levels) and name lookups that fail on two objects with one name.
// Run: dotnet run  (from StandaloneTests/agentinterfacetests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Optimization;
using SimuLean.Serialization;
using SimuLean.Testing;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static int Main()
    {
        Run("Did you mean: closest names by edit distance, case-insensitive", TestSuggestions);
        Run("A metric written as a bare KPI name says how a KPI is written", TestKpiMetricPath);
        Run("Study.Check: a valid study has no problem and runs nothing", TestValidStudy);
        Run("Study.Check: unknown target, statistic and state are errors with suggestions (a state typo read 0)", TestMetricProblems);
        Run("Study.Check: vehicles in traffic stacked on one start node are warned about", TestStackedStartWarning);
        Run("Study.Check: places a team cannot get to over the tracks, a team with no members, a shift with no hours", TestOutOfReach);
        Run("A place on no track that the team must go to is an error where the run stops, and a warning where it goes on", TestPlaceOnNoTrack);
        Run("A move of a spatial team from or to an element placed nowhere is told, naming it", TestMoveWithoutAPlace);
        Run("A place without a way that no item or member needs does not refuse a model that runs", TestPlaceNotNeededIsNotRefused);
        Run("A run says that nobody has a way to work that waits; the diagnosis who is stuck, what is on its way and what waits for an opening", TestStuckMembers);
        Run("A study refuses what a team or a network cannot have instead of changing it", TestImpossibleLevels);
        Run("A study says which factor changes nothing, which metric counts nothing, and refuses an option that is not there", TestNothingToCompare);
        Run("A team's planner that is never asked, rounds without a capacity and settings only a planner reads are told, unless the study varies what they need", TestTeamSettingsWithoutUse);
        Run("Validate info: a team on reserved nodes has parking with parkingNodes and returnHome or parkWhenIdle", TestParkingInfo);
        Run("Study.Check: a factor on a key of another distribution is a warning; an unbuildable level an error", TestFactorProblems);
        Run("A metric on a team member says which team to read; scope 'resource' points to the team", TestMemberMetrics);
        Run("A team named like an element (metric or factor) gets the team: path in the error", TestScopePrefixHints);
        Run("A tally metric: an undefined tally or statistic is refused by Check; a defined tally with no value reads n 0", TestTallyMetrics);
        Run("Downtime metrics (downtime:Id.stat, repair crews) and preemption metrics (team / element) are checked and read", TestDowntimeAndPreemptionMetrics);
        Run("Diagnosis reports progress: last movement, oldest request, longest task; notes on a model frozen for long (facts, no verdict)", TestDiagnosisProgress);
        Run("Diagnosis names a circular wait: a rework loop with too little room deadlocks; a flowing loop has none", TestDiagnosisCircularWait);
        Run("Two elements with one name: factors and metrics fail instead of taking the first", TestAmbiguousNames);
        Run("ModelDescription: the whole model by name, every reference model; one object; an unknown name suggests", TestModelDescription);
        Run("ModelDescription: every team's and downtime's metric paths are valid study metrics; members by their built names", TestModelMetricPaths);
        Run("ModelDescription: a timetable downtime's rows and state; one downtime alone has no empty element list", TestDowntimeDescription);
        Run("Transport load / unload times are study factors by their key (a one-number distribution); others name their parts", TestTransportTimeFactors);
        Run("Vocabulary: every part built from the code; the built-ins resolve; one concept per argument; a model's states", TestVocabulary);
        Run("Factor paths: the key is the field path (dots); the owner is the longest known name (dots, spaces)", TestFactorPathGrammar);
        Run("Validate info: a team's member breakdowns do not interrupt a station using the team without a preemption mode", TestMemberStopInfo);
        Run("Validate info: the stations that one downtime does not interrupt are told in one line", TestMemberStopInfoGrouped);
        Run("The agents' guide cites only statistics the engine emits, for the element type it names", TestDocStatistics);
        Run("ModelDescription: the transport network — nodes with positions and elements, tracks with lengths, teams; alone by name", TestNetworkDescription);
        Run("ModelDescription: a node of a large network by its name - that node, its tracks and who is there, the rest counted", TestOneNodeOfALargeNetwork);
        Run("Diagnosis of a run that stops with an error: the error and the state it left; a run that goes well has none", TestDiagnosisOfABrokenRun);
        Run("A number of a list named by its index: the list is varied whole, with an example that works", TestFactorOnOneNumberOfAList);
        Run("Validate info: each exponential distribution by its mean", TestExponentialMeans);
        Run("Validate info: a Transfer before outputs that close with the model's state", TestTransfersToClosingOutputs);
        Run("The columns of a source's data table are labels of its items", TestDataTableColumnsAreLabels);
        Run("Validate info: each LogNormal / Gamma / Weibull distribution by its mean", TestShapeScaleMeans);
        Run("A connection without a type or 'Simple' is General in the build, ModelDescription and ModelLogic alike", TestConnectionTypeDefault);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    static void TestSuggestions()
    {
        var options = new[] { "input", "output", "content_avg", "utilization" };
        Check(NameSuggestions.Closest("inpt", options).FirstOrDefault() == "input", "inpt → input");
        Check(NameSuggestions.Closest("Utilisation", options).FirstOrDefault() == "utilization", "case and one letter");
        Check(NameSuggestions.Closest("content", options).FirstOrDefault() == "content_avg", "a prefix");
        Check(NameSuggestions.Closest("makespan", options).Count == 0, "nothing close: no suggestion");
        Check(NameSuggestions.DidYouMean("snk", new[] { "sink", "src" }).Contains("'sink'"), "the sentence names the option");
    }

    // A key is the field path: "Srv.delayStrategy.constantValue" splits after the owner, the owner found among the
    // model's names first (a name may hold dots or spaces), else at the first dot
    static void TestFactorPathGrammar()
    {
        Check(Study.Split("Srv.delayStrategy.constantValue") == ("element", "Srv", "delayStrategy.constantValue"), "no model: the owner ends at the first dot");
        Check(Study.Split("team:Welders.members") == ("team", "Welders", "members"), "a scope before the first dot");
        var config = ReferenceModels.MultiServer3();
        var ms = config.Elements.Find(e => e.Name == "ms");
        var dotted = SimuLean.Serialization.ConfigCloner.DeepClone(ms);
        dotted.Id = "dotted"; dotted.Name = "Line 1.ms";
        config.Elements.Add(dotted);
        Check(Study.Split("Line 1.ms.delayStrategy.strategyType", config) == ("element", "Line 1.ms", "delayStrategy.strategyType"), "an owner with a dot and a space, by its name");
        Check(Study.Split("ms.capacity", config) == ("element", "ms", "capacity"), "the plain name");
        Check(Study.Split("Line 1.ms.capacity", config).owner == "Line 1.ms", "the longest name wins");
        var p = new Study(config) { Threads = 1 }.ParameterOf("Line 1.ms.capacity", "1", "4") as ConfigParameter;
        Check(p != null && p.Owner == "Line 1.ms" && p.Info.Key == "capacity", "a factor on the dotted owner resolves: " + p?.Owner + " / " + p?.Info.Key);
        var t = new Study(config) { Threads = 1 }.ParameterOf("ms.delayStrategy.triangularMax", "2", "3") as ConfigParameter;
        Check(t != null && t.Info.Key == "delayStrategy.triangularMax", "a dotted key resolves");
    }

    static void TestTransportTimeFactors()
    {
        // 'Rack.transportBy.loadTime' — the key simulean_params lists — was "no parameter"
        Study Transport() => new Study(ReferenceModels.ResourceTransport()) { Threads = 1 }.WithRunTime(300);
        var load = Transport().ParameterOf("m1.transportBy.loadTime", "0.2", "3") as ConfigParameter;
        Check(load != null && load.Info.Key == "transportBy.loadTime.constantValue", "a one-number distribution key stands for its number: " + load?.Info.Key);
        var unload = Transport().ParameterOf("m1.transportBy.unloadTime.constantValue", "0.2", "3") as ConfigParameter;
        Check(unload != null && unload.Info.Key == "transportBy.unloadTime.constantValue", "and its part key as before");
        var copy = ReferenceModels.ResourceTransport();
        load.ApplyText(copy, "3");
        Check(copy.Elements.Find(e => e.Id == "m1").Get<SamplerSettings>("transportBy.loadTime")?.ConstantValue == 3, "the value is written into the distribution");

        var set = Transport().Factor("m1.transportBy.loadTime", "0.2", "3").Factor("m1.transportBy.unloadTime", "0.2", "3")
                             .Metric("out", "sink.input").Run();
        Check(set.Runs.All(r => r.Error == null), "a study varies the load / unload times: " + string.Join(" | ", set.Runs.Select(r => r.Error)));
        double fast = set.Runs.First().Metrics["out"], slow = set.Runs.Last().Metrics["out"];
        Check(slow < fast, $"longer load / unload times carry fewer items ({slow} < {fast})");

        string error = null;
        try { Transport().ParameterOf("m1.transportBy.travelTime", "1", "2"); } catch (ArgumentException e) { error = e.Message; }
        Check(error != null && error.Contains("transportBy.travelTime.uniformMin") && error.Contains("transportBy.travelTime.uniformMax"),
              "a distribution of two numbers names its parts: " + error);
        error = null;
        try { Transport().ParameterOf("m2.transportBy.loadTime", "1", "2"); } catch (ArgumentException e) { error = e.Message; }
        Check(error != null && error.Contains("loadTime") && error.Contains("overrideLoadTimes"),
              "an element without its own load times says where they are: " + error);
    }

    static Study MultiServer() =>new Study(ReferenceModels.MultiServer3()) { Threads = 1 }.WithRunTime(100);

    static void TestKpiMetricPath()
    {
        string Error(string path)
        {
            var c = ReferenceModels.MultiServer3();
            c.Kpis.Add("rate = stat('sink', 'input') / 100");
            try { return string.Join(" ", new Study(c) { Threads = 1 }.WithRunTime(100).Metric("m", path).Check().Errors); }
            catch (ArgumentException e) { return e.Message; }
        }
        Check(Error("rate").Contains("write 'model.kpi:rate'"), "a KPI's bare name: " + Error("rate"));
        Check(Error("kpi:rate").Contains("write 'model.kpi:rate'"), "with kpi: in front: " + Error("kpi:rate"));
        Check(Error("model.kpi:rate") == "", "and that path is read");
        Check(Error("speed").Contains("Element.statistic") && Error("speed").Contains("rate"), "another bare name: both forms and the KPIs there are: " + Error("speed"));
    }

    static void TestValidStudy()
    {
        var study = MultiServer().Factor("ms.capacity", 2, 3)
            .Metric("out", "sink.input").Metric("busy", "ms.utilization").Metric("proc", "ms.state:PROCESSING")
            .Metric("span", "model.makespan").Metric("wait", "q.stay_avg");
        var check = study.Check();
        Check(check.Ok && check.Warnings.Count == 0, "valid: " + string.Join(" | ", check.Errors.Concat(check.Warnings)));
    }

    // Vehicles in traffic that all start on one node queue to leave it: the check warns, naming the node and the way out;
    // members spread over parking nodes are not warned about.
    static void TestStackedStartWarning()
    {
        var check = new Study(ReferenceModels.ResourceAgvTraffic()) { Threads = 1 }.WithRunTime(100).Metric("out", "sink.input").Check();
        Check(check.Warnings.Any(w => w.Contains("3 members start on node 'A'") && w.Contains("parkingNodes")),
              "three vehicles stacked on A are warned about: " + string.Join(" | ", check.Warnings));
        var spread = ReferenceModels.ResourceAgvTraffic();
        foreach (var (m, n) in spread.ResourceTeams[0].Members.Zip(new[] { "A", "D", "B" }, (m, n) => (m, n))) m.HomeNode = n;
        check = new Study(spread) { Threads = 1 }.WithRunTime(100).Metric("out", "sink.input").Check();
        Check(!check.Warnings.Any(w => w.Contains("start on node")), "members with homes of their own: no warning: " + string.Join(" | ", check.Warnings));
    }

    // P → A → B, one-way: the rack at P, a shop at each end; the van starts at `home`
    static SimulationConfig OneWay(string home, bool back)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 200, Network = new NetworkConfig() };
        foreach (var (id, x) in new[] { ("P", 0), ("A", 10), ("B", 20) }) c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, 0));
        foreach (var (a, b) in new[] { ("P", "A"), ("A", "B") }) c.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, back, SimuLean.Transport.TrackType.TravelPath));
        ElementConfig El(string name, string type) { var e = new ElementConfig(name, type, name); c.Elements.Add(e); return e; }
        var src = El("Orders", "Source");
        src.Set("mode", "InterArrival");
        src.Set("interArrivalDistribution.strategyType", "Constant");
        src.Set("interArrivalDistribution.constantValue", 50.0);
        var rack = El("Rack", "Queue");
        rack.Set("capacity", 100); rack.Set("location", "P");
        rack.Set("transportBy.team", "Vans");
        var shop = El("Shop", "Queue");
        shop.Set("capacity", 100); shop.Set("location", "B");
        c.Connections.Add(new ConnectionConfig("Orders", "Rack", "General"));
        c.Connections.Add(new ConnectionConfig("Rack", "Shop", "General"));
        var team = new ResourceTeamConfig { Id = "Vans", Name = "Vans", Travel = TravelKind.Network, Speed = 1, Assignment = SimuLean.Resources.AssignmentMode.Batch };
        team.Members.Add(new ResourceMemberConfig { Name = "V1", HomeNode = home });
        c.ResourceTeams.Add(team);
        return c;
    }

    static StudyCheck CheckOf(SimulationConfig c) => new Study(c) { Threads = 1 }.WithRunTime(200).Metric("out", "Shop.input").Check();

    static void TestOutOfReach()
    {
        string All(StudyCheck k) => string.Join(" | ", k.Errors.Concat(k.Warnings));
        var check = CheckOf(OneWay("P", true));
        Check(check.Ok && !check.Warnings.Any(w => w.Contains("way") && !w.Contains("no way out")), "both ways: nothing to say: " + All(check));
        check = CheckOf(OneWay("A", false));
        Check(check.Warnings.Count(w => w.Contains("no member has a way from its home to 'P'") && w.Contains("'Rack'")) == 1, "cannot collect: " + All(check));
        check = CheckOf(OneWay("P", false));
        Check(check.Warnings.Count(w => w.Contains("delivers at 'B'") && w.Contains("takes no more")) == 1, "cannot come back: " + All(check));
        var apart = OneWay("P", true);
        apart.Network.Nodes.Add(NetworkNodeConfig.Of("Z", 50, 0, 0));
        apart.Elements.Find(e => e.Name == "Shop").Set("location", "Z");
        check = CheckOf(apart);
        Check(check.Ok && check.Warnings.Count(w => w.Contains("'Z', where the loads of 'Rack' go ('Shop'), is on no track")) == 1, "a place with no track: " + All(check));
        // brought at B, taken from A, which B has no way to: no member of the first team goes there
        var belt = OneWay("P", true);
        belt.Network.Nodes.Add(NetworkNodeConfig.Of("X", 50, 0, 0)); belt.Network.Nodes.Add(NetworkNodeConfig.Of("S", 60, 0, 0));
        belt.Network.Tracks.Add(NetworkTrackConfig.Of("X", "S", -1, true, SimuLean.Transport.TrackType.TravelPath));
        var shop = belt.Elements.Find(e => e.Name == "Shop");
        shop.Set("pickupLocation", "X"); shop.Set("transportBy.team", "East");
        var end = new ElementConfig("End", "Queue", "End"); end.Set("capacity", 100); end.Set("location", "S"); belt.Elements.Add(end);
        belt.Connections.Add(new ConnectionConfig("Shop", "End", "General"));
        var east = new ResourceTeamConfig { Id = "East", Name = "East", Travel = TravelKind.Network, Speed = 1 };
        east.Members.Add(new ResourceMemberConfig { Name = "E1", HomeNode = "S" });
        belt.ResourceTeams.Add(east);
        check = CheckOf(belt);
        Check(check.Ok && !check.Warnings.Any(w => w.Contains("way") && !w.Contains("no way out")), "a belt between two zones: " + All(check));
        // one gets to the load and not to the shop, the other from there only
        var two = OneWay("A", true);
        two.Network.Tracks.Clear();
        two.Network.Tracks.Add(NetworkTrackConfig.Of("A", "P", 10, true, SimuLean.Transport.TrackType.TravelPath));
        two.Network.Nodes.Add(NetworkNodeConfig.Of("C", 30, 0, 0));
        two.Network.Tracks.Add(NetworkTrackConfig.Of("B", "C", 10, true, SimuLean.Transport.TrackType.TravelPath));
        two.ResourceTeams[0].Members.Add(new ResourceMemberConfig { Name = "V2", HomeNode = "B" });
        check = CheckOf(two);
        Check(check.Warnings.Count(w => w.Contains("no way from 'P' ('Rack') to 'B' ('Shop')")) == 1, "nobody can do the whole move: " + All(check));
        // a storage that takes its loads at its own points, wherever it stands
        var store = OneWay("P", true);
        store.Network.Nodes.Add(NetworkNodeConfig.Of("MID", 5, 0, 5));
        store.Elements.RemoveAll(e => e.Name == "Shop");
        var wh = new ElementConfig("Shop", "StorageSystem", "Shop"); wh.Set("location", "MID"); wh.Set("locationPolicy", "FirstAvailable");
        wh.SettingsAs<StorageSystemSettings>().Lanes = new List<StorageLaneSettings> { StorageLaneSettings.Of("L1", 0, 0, 0, 100) };
        wh.SettingsAs<StorageSystemSettings>().IoNodes = new List<StorageIoNodeSettings> { StorageIoNodeSettings.Of("B", null) };
        store.Elements.Add(wh);
        check = CheckOf(store);
        Check(check.Ok && !check.Warnings.Any(w => w.Contains("way") && !w.Contains("no way out")), "a storage with its own points: " + All(check));
        wh.SettingsAs<StorageSystemSettings>().IoNodes[0] = StorageIoNodeSettings.Of("MID", null);
        Check(CheckOf(store).Warnings.Any(w => w.Contains("'MID', where the loads of 'Rack' go")), "a point nobody gets to: " + All(CheckOf(store)));
        // one of two that cannot get to the loads; a home it cannot go back to; a station nobody gets to
        var cut = OneWay("P", true);
        cut.ResourceTeams[0].Assignment = SimuLean.Resources.AssignmentMode.TaskFirst;
        cut.Network.Nodes.Add(NetworkNodeConfig.Of("Z", 50, 0, 0));
        cut.ResourceTeams[0].Members.Add(new ResourceMemberConfig { Name = "V2", HomeNode = "Z" });
        Check(CheckOf(cut).Warnings.Count(w => w.Contains("'V2' has no way from its home to 'P'") && w.Contains("the run stops")) == 1, "one cut off: " + All(CheckOf(cut)));
        cut.ResourceTeams[0].Assignment = SimuLean.Resources.AssignmentMode.Batch;
        Check(!CheckOf(cut).Warnings.Any(w => w.Contains("way") && !w.Contains("no way out")), "in batches the other does it: " + All(CheckOf(cut)));
        var home = OneWay("P", true);
        home.Network.Nodes.Add(NetworkNodeConfig.Of("H", -10, 0, 0));
        home.Network.Tracks.Add(NetworkTrackConfig.Of("H", "P", -1, false, SimuLean.Transport.TrackType.TravelPath));
        home.ResourceTeams[0].Members[0].HomeNode = "H"; home.ResourceTeams[0].ReturnHome = true;
        Check(CheckOf(home).Warnings.Count(w => w.Contains("'V1' has no way back to its home 'H' from 'B'")) == 1, "no way home: " + All(CheckOf(home)));
        var bench = OneWay("P", true);
        bench.Network.Nodes.Add(NetworkNodeConfig.Of("Z", 50, 0, 0));
        var work = new ElementConfig("Bench", "MultiServer", "Bench"); work.Set("capacity", 1); work.Set("location", "Z"); work.Set("processBy.team", "Vans"); bench.Elements.Add(work);
        bench.Connections.Add(new ConnectionConfig("Shop", "Bench", "General"));
        Check(CheckOf(bench).Warnings.Count(w => w.Contains("'Z', where 'Bench' needs a member, is on no track")) == 1, "a station nobody gets to: " + All(CheckOf(bench)));
        work.Set("workNodes", new List<string> { "A" });
        Check(!CheckOf(bench).Warnings.Any(w => w.Contains("'Bench'") && !w.Contains("no way out")), "its work place can be reached: " + All(CheckOf(bench)));
        var nobody = OneWay("P", true);
        nobody.ResourceTeams[0].Members.Clear();
        nobody.ResourceTeams[0].HomeNode = "P";
        check = new Study(nobody) { Threads = 1 }.WithRunTime(200).Factor("team:Vans.members", 1).Metric("out", "Shop.input").Check();
        Check(!check.Warnings.Any(w => w.Contains("no members")), "the study gives it one: " + All(check));
        Check(CheckOf(nobody).Warnings.Any(w => w.Contains("'Vans' has no members")), "nobody in the team: " + All(CheckOf(nobody)));
        var shut = OneWay("P", true);
        shut.Downtimes.Add(new DowntimeConfig("Hours", "Shift", "Shop"));
        Check(CheckOf(shut).Warnings.Any(w => w.Contains("'Hours'") && w.Contains("no working hours")), "a shift with no hours: " + All(CheckOf(shut)));
    }

    // What stops the run of the model; null: nothing.
    static string Stops(SimulationConfig c)
    {
        using var f = new SimuLean.Headless.HeadlessModelFactory(new SimuLean.SimClock(1), enableLogging: false);
        f.BuildModel(c);
        f.StartModel();
        try { f.Clock.AdvanceClock(200); return null; }
        catch (Exception e) { return e.Message; }
    }

    static void TestPlaceOnNoTrack()
    {
        string All(StudyCheck k) => string.Join(" | ", k.Errors.Concat(k.Warnings));
        SimulationConfig With(string element, SimuLean.Resources.AssignmentMode assignment)
        {
            var c = OneWay("A", true);
            c.Network.Nodes.Add(NetworkNodeConfig.Of("Z", 50, 0, 0));
            c.ResourceTeams[0].Assignment = assignment;
            if (element == "Bench")
            {
                var work = new ElementConfig("Bench", "MultiServer", "Bench");
                work.Set("capacity", 1); work.Set("processBy.team", "Vans"); c.Elements.Add(work);
                c.Connections.Add(new ConnectionConfig("Shop", "Bench", "General"));
            }
            c.Elements.Find(e => e.Name == element).Set("location", "Z");
            return c;
        }
        const SimuLean.Resources.AssignmentMode First = SimuLean.Resources.AssignmentMode.TaskFirst, Batch = SimuLean.Resources.AssignmentMode.Batch;
        foreach (var (element, assignment, stops) in new[] { ("Rack", First, true), ("Shop", First, true), ("Shop", Batch, true), ("Bench", First, true), ("Rack", Batch, false), ("Bench", Batch, false) })
        {
            var c = With(element, assignment);
            string run = Stops(c);
            var check = CheckOf(c);
            Check((run != null) == stops, $"{element}, {assignment}: the run {(stops ? "stops" : "goes on")}: {run}");
            Check(check.Ok && check.Warnings.Count(t => t.Contains("'Z'") && t.Contains(stops ? "the run stops" : "waits for ever") && t.Contains($"'{element}'") && t.Contains("no track") && t.Contains("nodeId") && t.Contains("location")) == 1
                  && !All(check).Contains("Check the tracks"), $"{element}, {assignment}: {All(check)}");
        }
        // nothing is sure to come to it: the run may well end
        var maybe = With("Bench", First);
        maybe.Connections.RemoveAll(x => x.TargetId == "Bench");
        maybe.Connections.Add(new ConnectionConfig("Orders", "Bench", "General"));
        Check(CheckOf(maybe).Ok && CheckOf(maybe).Warnings.Count(w => w.Contains("'Bench'") && w.Contains("no track")) == 1 && Stops(maybe) == null, "a bench no item gets to: " + All(CheckOf(maybe)) + Stops(maybe));
        // one of two places it may be taken to: the run stops only when that one is chosen
        var two = OneWay("P", true);
        two.Network.Nodes.Add(NetworkNodeConfig.Of("Z", 50, 0, 0));
        var spare = new ElementConfig("Spare", "Queue", "Spare"); spare.Set("capacity", 100); spare.Set("location", "Z"); two.Elements.Add(spare);
        two.Connections.Add(new ConnectionConfig("Rack", "Spare", "General"));
        Check(CheckOf(two).Ok && CheckOf(two).Warnings.Count(w => w.Contains("'Spare'") && w.Contains("no track")) == 1 && Stops(two) == null, "one of two: " + All(CheckOf(two)) + Stops(two));
        // on the tracks and cut off from the others: the tracks are what to look at
        var cut = With("Shop", First);
        cut.Network.Nodes.Add(NetworkNodeConfig.Of("Y", 60, 0, 0));
        cut.Network.Tracks.Add(NetworkTrackConfig.Of("Z", "Y", -1, true, SimuLean.Transport.TrackType.TravelPath));
        Check(CheckOf(cut).Ok && CheckOf(cut).Warnings.Count(w => w.Contains("Check the tracks")) == 1, "on another piece of the network: " + All(CheckOf(cut)));
        // everything at one place needs no track
        var still = OneWay("P", true);
        still.Network.Tracks.Clear();
        still.Elements.Find(e => e.Name == "Shop").Set("location", "P");
        Check(CheckOf(still).Ok && !All(CheckOf(still)).Contains("no track") && Stops(still) == null, "all at one place: " + All(CheckOf(still)));
    }

    // What nobody comes to, or nobody goes to, runs to its end: it is told, and never refused.
    static void TestPlaceNotNeededIsNotRefused()
    {
        string All(StudyCheck k) => string.Join(" | ", k.Errors.Concat(k.Warnings));
        SimulationConfig Lost(string at, Action<SimulationConfig> set)
        {
            var c = OneWay("P", true);
            c.Network.Nodes.Add(NetworkNodeConfig.Of("Z", 50, 0, 0));
            c.Elements.Find(e => e.Name == "Shop").Set("location", at);
            set(c);
            return c;
        }
        ElementConfig El(SimulationConfig c, string name) => c.Elements.Find(e => e.Name == name);
        foreach (string at in new[] { "Z", "" })
            foreach (var (why, set) in new (string, Action<SimulationConfig>)[]
            {
                ("its first arrival is after the end", c => El(c, "Orders").Set("interArrivalDistribution.constantValue", 500.0)),
                ("a product that is off", c => { El(c, "Orders").Set("mode", "RateTable"); ((SourceSettings)El(c, "Orders").Settings).RatePeriods = new List<RatePeriodSettings> { RatePeriodSettings.Of(0, 0) }; }),
                ("nobody in the team", c => c.ResourceTeams[0].Members.Clear()),
            })
            {
                var c = Lost(at, set);
                Check(Stops(c) == null && CheckOf(c).Ok, $"'{at}', {why}: {Stops(c)} {All(CheckOf(c))}");
            }

        // the members of another team do the work of the station: nobody of this one goes there
        SimulationConfig Bench(params string[] teams) => Lost("B", c =>
        {
            var work = new ElementConfig("Bench", "MultiServer", "Bench");
            work.Set("capacity", 1); work.Set("location", "Z"); work.Set("processBy.team", "Vans"); c.Elements.Add(work);
            work.SettingsAs<ElementSettings>().ProcessBy.Requirements = teams.Select(t => RequirementSettings.Of(1, team: t)).ToList();
            c.Connections.Add(new ConnectionConfig("Shop", "Bench", "General"));
            c.ResourceTeams[0].Assignment = SimuLean.Resources.AssignmentMode.TaskFirst;
            var men = new ResourceTeamConfig { Id = "Men", Name = "Men", Travel = TravelKind.Abstract };
            men.Members.Add(new ResourceMemberConfig { Name = "M1" });
            c.ResourceTeams.Add(men);
        });
        Check(Stops(Bench("Men")) == null && !All(CheckOf(Bench("Men"))).Contains("no track"), "only the other team's: " + Stops(Bench("Men")) + All(CheckOf(Bench("Men"))));
        Check(Stops(Bench("", "Men")) != null && CheckOf(Bench("", "Men")).Warnings.Count(w => w.Contains("'Bench'") && w.Contains("no track") && w.Contains("the run stops")) == 1, "one of each: " + All(CheckOf(Bench("", "Men"))));

        // a typed travel time takes the place of the way with the load, not of the way back to the next one
        SimulationConfig Typed(SimuLean.Resources.AssignmentMode mode, string shop, bool onlyBack = false) => Lost(shop, c =>
        {
            El(c, "Rack").Set("transportBy.travelTime", "Constant~5");
            c.ResourceTeams[0].Assignment = mode;
            if (!onlyBack) return;
            c.Network.Tracks.Clear();
            foreach (var (a, b) in new[] { ("B", "A"), ("A", "P") }) c.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, false, SimuLean.Transport.TrackType.TravelPath));
        });
        const SimuLean.Resources.AssignmentMode First = SimuLean.Resources.AssignmentMode.TaskFirst, Batch = SimuLean.Resources.AssignmentMode.Batch;
        foreach (var mode in new[] { First, Batch })
        {
            var c = Typed(mode, "B", onlyBack: true);
            Check(Stops(c) == null && !All(CheckOf(c)).Contains("no way from") && !All(CheckOf(c)).Contains("no track"), $"{mode}, no track with the load, one back: {Stops(c)} {All(CheckOf(c))}");
            c = Typed(mode, "Z");
            Check((Stops(c) != null) == (mode == First), $"{mode}, no way on from there: {Stops(c)}");
            Check(CheckOf(c).Ok && CheckOf(c).Warnings.Count(w => w.Contains("'Z'")) == 1 && CheckOf(c).Warnings.Any(w => w.Contains("no track") && w.Contains("no way on") && w.Contains(mode == First ? "the run stops" : "takes no more")), $"{mode}, no way on: {All(CheckOf(c))}");
        }
        var unplaced = Typed(First, "");
        Check(Stops(unplaced) != null && CheckOf(unplaced).Warnings.Any(w => w.Contains("'Shop'") && w.Contains("is at none")), "a typed time needs the place all the same: " + All(CheckOf(unplaced)));

        // two carriers for a load are not left waiting by the batch: they are sent, and the run stops
        var pair = Lost("B", c =>
        {
            El(c, "Rack").Set("location", "Z");
            El(c, "Rack").SettingsAs<ElementSettings>().TransportBy.Requirements = new List<RequirementSettings> { RequirementSettings.Of(2) };
            c.ResourceTeams[0].Members.Add(new ResourceMemberConfig { Name = "V2", HomeNode = "P" });
        });
        Check(Stops(pair) != null && CheckOf(pair).Warnings.Count(w => w.Contains("'Rack'") && w.Contains("the run stops") && !w.Contains("waits for ever")) == 1, "a load for two: " + Stops(pair) + All(CheckOf(pair)));
    }

    static void TestMoveWithoutAPlace()
    {
        string All(StudyCheck k) => string.Join(" | ", k.Errors.Concat(k.Warnings));
        SimulationConfig Without(string element, Action<SimulationConfig> set = null)
        {
            var c = OneWay("P", true);
            c.Elements.Find(e => e.Name == element).Set("location", "");
            set?.Invoke(c);
            return c;
        }
        foreach (string element in new[] { "Rack", "Shop" })
        {
            var c = Without(element);
            string run = Stops(c);
            Check(run != null && run.Contains("need a location"), $"{element}: the run stops: {run}");
            var check = CheckOf(c);
            Check(check.Ok && check.Warnings.Count(w => w.Contains($"'{element}'") && w.Contains("'Vans'") && w.Contains("location") && w.Contains("the run stops")) == 1, $"{element}: {All(check)}");
        }
        // told once for an element of several moves; one of two destinations is told and not refused
        var two = Without("Rack", c =>
        {
            var spare = new ElementConfig("Spare", "Queue", "Spare"); spare.Set("capacity", 100); c.Elements.Add(spare);
            c.Connections.Add(new ConnectionConfig("Rack", "Spare", "General"));
        });
        Check(CheckOf(two).Ok && CheckOf(two).Warnings.Count(w => w.Contains("'Rack', where it collects") && w.Contains("location")) == 1 && CheckOf(two).Warnings.Count(w => w.Contains("'Spare'") && w.Contains("location")) == 1, "each once: " + All(CheckOf(two)));
        two.Elements.Find(e => e.Name == "Rack").Set("location", "P");
        Check(CheckOf(two).Ok && Stops(two) == null, "it is taken to the other: " + All(CheckOf(two)) + Stops(two));
        // a team that goes nowhere needs no place; nor one whose place is known load by load
        Check(CheckOf(Without("Shop", c => c.ResourceTeams[0].Travel = TravelKind.Abstract)).Ok, "a team without places");
        var slots = Without("Shop", c => { c.Elements.Find(e => e.Name == "Shop").Set("slotLabel", "at"); c.Elements.Find(e => e.Name == "Shop").Set("workNodes", new List<string> { "B" }); c.Elements.Find(e => e.Name == "Orders").Set("createLabels", new List<string> { "at = 'B'" }); });
        Check(CheckOf(slots).Ok, "a place chosen by a label: " + All(CheckOf(slots)));
    }

    static Dictionary<string, object> At(SimulationConfig c, double time) => new Study(c) { Threads = 1 }.WithRunTime(200).Diagnose(time);

    static void TestStuckMembers()
    {
        List<string> Texts(Dictionary<string, object> d, string key) => (List<string>)d[key];
        var stuck = At(OneWay("P", false), 180);   // one load delivered at B, and no way back
        Check(Texts(stuck, "warnings").Count(w => w.Contains("no member has a way to 'P'") && w.Contains("'Rack'")) == 1, "said once: " + string.Join(" | ", Texts(stuck, "warnings")));
        Check(Texts(stuck, "notes").Any(n => n.Contains("1 free member(s) have no way") && n.Contains("'V1' at 'B'")), "who is stuck: " + string.Join(" | ", Texts(stuck, "notes")));
        var fine = At(OneWay("P", true), 180);
        Check(!Texts(fine, "warnings").Concat(Texts(fine, "notes")).Any(n => n.Contains("way") && !n.Contains("no way out")), "both ways: nothing");
        object InModel(double at) => ((Dictionary<string, object>)At(OneWay("P", true), at)["progress"])["itemsInModel"];
        Check(InModel(60).Equals(1) && InModel(80).Equals(1), $"a load on its way is in the model ({InModel(60)}, {InModel(80)})");
        // brought to a station that is stopped, and loaded at one that is
        foreach (string stopped in new[] { "Bench", "Rack" })
        {
            var c = OneWay("P", true);
            int shop = c.Elements.FindIndex(e => e.Name == "Shop");
            var bench = new ElementConfig("Shop", "MultiServer", "Bench"); bench.Set("capacity", 1); bench.Set("location", "B"); bench.Set("delayStrategy", "Constant~1");
            c.Elements[shop] = bench;
            c.Elements.Add(new ElementConfig("Out", "Sink", "Out"));
            c.Connections.Add(new ConnectionConfig("Shop", "Out", "General"));
            c.ResourceTeams[0].Members[0].LoadTime = 8;
            var d = new DowntimeConfig("fail", "MtbfMttr", stopped == "Rack" ? "Rack" : "Shop"); d.Set("timeToFailure", stopped == "Rack" ? "Constant~54" : "Constant~55"); d.Set("timeToRepair", "Constant~5000"); c.Downtimes.Add(d);
            object there = ((Dictionary<string, object>)At(c, 190)["progress"])["itemsInModel"];
            int waits = (int)((Dictionary<string, object>)((List<object>)At(c, 190)["elements"]).Cast<Dictionary<string, object>>().First(e => (string)e["name"] == "Rack"))["items"];
            Check(there.Equals(stopped == "Rack" ? waits : waits + 1), $"{stopped} stopped: {there} in the model, {waits} in the rack");
        }
        // a storage counts a load that its team puts away: once
        var wh = OneWay("P", true);
        wh.Elements.RemoveAll(e => e.Name != "Orders");
        var s = new ElementConfig("Shop", "StorageSystem", "Shop");
        s.Set("location", "P"); s.Set("transportBy.team", "Vans"); s.Set("putAwayByTransport", true); s.Set("locationPolicy", "FirstAvailable");
        s.SettingsAs<StorageSystemSettings>().Lanes = new List<StorageLaneSettings> { StorageLaneSettings.Of("L1", 20, 0, 0, 100, node: "B") };
        wh.Elements.Add(s);
        wh.Connections.Clear(); wh.Connections.Add(new ConnectionConfig("Orders", "Shop", "General"));
        foreach (double when in new[] { 60.0, 90 })
            Check(((Dictionary<string, object>)At(wh, when)["progress"])["itemsInModel"].Equals(1), $"put away by its team, at {when}: {((Dictionary<string, object>)At(wh, when)["progress"])["itemsInModel"]}");
        // pairs of a matrix that lead there from where another trip ends
        var pairs = OneWay("H", true);
        pairs.Network = null;
        foreach (bool missing in new[] { false, true })
        {
            pairs.TravelMatrices.Clear();
            var m = new TravelMatrixConfig { Id = "m", Symmetric = false };
            m.Entries = new List<TravelMatrixEntryConfig> { TravelMatrixEntryConfig.Of("H", "B", 10), TravelMatrixEntryConfig.Of("P", "B", 10) };
            if (!missing) m.Entries.Add(TravelMatrixEntryConfig.Of("B", "P", 10));
            pairs.TravelMatrices.Add(m);
            pairs.ResourceTeams[0].Travel = TravelKind.Matrix; pairs.ResourceTeams[0].Matrix = "m"; pairs.ResourceTeams[0].HomeNode = "H";
            var said = Texts(At(pairs, 120), "warnings").Where(w => w.Contains("no member has a way")).ToList();
            Check(missing ? said.Count == 1 && said[0].Contains("no pair that ends there") : said.Count == 0, $"a matrix, missing {missing}: " + string.Join(" | ", said));
        }
        var later = OneWay("P", true);
        later.Elements.Find(e => e.Name == "Rack").Set("transportBy.notBefore", "1000");
        var team = (Dictionary<string, object>)((List<object>)At(later, 120)["teams"])[0];
        var member = (Dictionary<string, object>)((List<object>)team["members"])[0];
        Check(member["waitsUntil"] is double t && t == 1000, $"a member waits for the opening until {member["waitsUntil"]}");
        Check(((List<object>)team["pending"]).Cast<Dictionary<string, object>>().Any(r => r.TryGetValue("opensAt", out var o) && o.Equals(1000.0)), "and what waits opens then");
    }

    static void TestNothingToCompare()
    {
        string All(StudyCheck k) => string.Join(" | ", k.Errors.Concat(k.Warnings));
        SimulationConfig Rounds(bool rounds)
        {
            var c = OneWay("P", true);
            var t = c.ResourceTeams[0];
            t.Capacity = 3; t.Rounds = rounds ? SimuLean.Resources.RoundRule.SamePickUp : SimuLean.Resources.RoundRule.None;
            t.Assignment = SimuLean.Resources.AssignmentMode.TaskFirst;
            return c;
        }
        StudyCheck Check1(SimulationConfig c, string path, string level) => new Study(c) { Threads = 1 }.WithRunTime(200).Factor(path, level).Metric("out", "Shop.input").Check();
        // an option by its place in the list, only where there is one
        foreach (string bad in new[] { "7", "-1", "3" })
        {
            string text;
            try { text = string.Join(" | ", Check1(Rounds(true), "team:Vans.rounds", bad).Errors); } catch (Exception e) when (e is ArgumentException || e is FormatException) { text = e.Message; }
            Check(text.Contains("is not one of"), $"rounds = {bad} is refused: {text}");
        }
        foreach (var (path, level) in new[] { ("fillWait", "30"), ("oneDrop", "true"), ("maxDetour", "50"), ("dropOrder", "AsLoaded"), ("longestWait", "100"), ("planLatency", "5") })
        {
            bool ofRounds = path != "longestWait" && path != "planLatency";
            var none = Check1(Rounds(false), "team:Vans." + path, level);
            Check(none.Ok && none.Warnings.Count(w => w.Contains("changes nothing") && w.Contains(path)) == 1, $"{path} without rounds or planner: " + All(none));
            Check(Check1(Rounds(true), "team:Vans." + path, level).Warnings.Any(w => w.Contains("changes nothing")) != ofRounds, $"{path} with rounds: " + All(Check1(Rounds(true), "team:Vans." + path, level)));
        }
        var both = new Study(Rounds(false)) { Threads = 1 }.WithRunTime(200).Factor("team:Vans.rounds", "None", "SamePickUp").Factor("team:Vans.fillWait", 0, 30).Metric("out", "Shop.input").Check();
        Check(both.Ok && !both.Warnings.Any(w => w.Contains("changes nothing")), "in some scenarios it counts: " + All(both));
        // a large study builds some of its scenarios: what one setting leaves without use another may turn on
        var large = new Study(Rounds(false)) { Threads = 1 }.WithRunTime(200).Factor("team:Vans.assignment", "Batch", "TaskFirst").Factor("team:Vans.planner", "SavingsRounds", "")
            .Factor("team:Vans.longestWait", 50).Factor("team:Vans.rounds", "None", "SamePickUp").Factor("team:Vans.fillWait", 0, 30)
            .Factor("team:Vans.speed", Enumerable.Range(1, 40).Select(v => (double)v).ToArray()).Metric("out", "Shop.input").Check();
        Check(large.Ok && !large.Warnings.Any(w => w.Contains("changes nothing")) && large.Info.Any(i => i.Contains("of the 640 scenarios")), "some of 640 scenarios: " + string.Join(" | ", large.Info) + All(large));
        // with a planner, what waits too long goes in the team's own rounds, in their order
        var plannedOnes = Rounds(false);
        plannedOnes.ResourceTeams[0].Assignment = SimuLean.Resources.AssignmentMode.Batch; plannedOnes.ResourceTeams[0].Planner = "SavingsRounds"; plannedOnes.ResourceTeams[0].LongestWait = 50;
        foreach (var (path, level, nothing) in new[] { ("dropOrder", "AsLoaded", false), ("oneDrop", "true", false), ("fillWait", "30", true), ("maxDetour", "50", true) })
            Check(Check1(plannedOnes, "team:Vans." + path, level).Warnings.Any(w => w.Contains("changes nothing")) == nothing, $"{path} with a planner: " + All(Check1(plannedOnes, "team:Vans." + path, level)));
        Check(Check1(Rounds(true), "team:Vans.waitAtEachPickUp", "true").Warnings.Any(w => w.Contains("AnyPickUp")), "a wait at each pick-up is for several pick-ups");
        Check(Check1(Rounds(true), "team:Vans.planner", "SavingsRounds").Warnings.Any(w => w.Contains("assignment = Batch")), "a planner without batches");
        // 0 late where nothing is due
        StudyCheck Metric(SimulationConfig c, string m) => new Study(c) { Threads = 1 }.WithRunTime(200).Metric("m", "team:Vans." + m).Check();
        foreach (string m in new[] { "late_done", "tardiness_avg", "plans", "charges" })
            Check(Metric(Rounds(true), m).Warnings.Count(w => w.Contains("counts nothing") && w.Contains(m)) == 1, m + ": " + All(Metric(Rounds(true), m)));
        Check(!Metric(Rounds(true), "round_loads_avg").Warnings.Any(w => w.Contains("counts nothing")), "it has a capacity: " + All(Metric(Rounds(true), "round_loads_avg")));
        var named = Rounds(true);
        named.ResourceTeams[0].Id = "t1";
        named.Elements.Find(e => e.Name == "Rack").Set("transportBy.team", "t1");
        Check(Metric(named, "late_done").Warnings.Any(w => w.Contains("counts nothing")), "a team whose id is not its name: " + All(Metric(named, "late_done")));
        var due = Rounds(true);
        due.Elements.Find(e => e.Name == "Rack").Set("transportBy.dueTime", "now() + 100");
        Check(!Metric(due, "late_done").Warnings.Any(w => w.Contains("counts nothing")), "it has a due time: " + All(Metric(due, "late_done")));
    }

    // A planner told of work before it is asked for.
    public sealed class AheadForTest : SimuLean.Planning.IFleetPlanner, SimuLean.Planning.IPlannerReads
    {
        private readonly SimuLean.Planning.OptimalAssignment inner = new SimuLean.Planning.OptimalAssignment();
        public SimuLean.Planning.PlannerReads Reads => SimuLean.Planning.PlannerReads.Announced;
        public void StartRun(SimuLean.Planning.PlannerRun run) => inner.StartRun(run);
        public SimuLean.Planning.FleetPlan Plan(SimuLean.Planning.FleetSnapshot s) => inner.Plan(s);
    }

    static void TestTeamSettingsWithoutUse()
    {
        SimulationConfig Team(Action<ResourceTeamConfig> set)
        {
            var c = OneWay("P", true);
            var t = c.ResourceTeams[0];
            t.LongestWait = 100;
            set(t);
            return c;
        }
        StudyCheck Of(SimulationConfig c, params (string key, string[] levels)[] varied)
        {
            var study = new Study(c) { Threads = 1 }.WithRunTime(200).Metric("out", "Shop.input");
            foreach (var (key, levels) in varied) study.Factor("team:Vans." + key, levels);
            return study.Check();
        }
        string All(StudyCheck k) => string.Join(" | ", k.Errors.Concat(k.Warnings).Concat(k.Info));
        bool Says(StudyCheck k, string text) => k.Warnings.Concat(k.Info).Any(w => w.Contains("Team 'Vans'") && w.Contains(text));
        const string Unasked = "is never asked", OneLoad = "one load per trip", Error = "announcementError", Latency = "planLatency";

        var unasked = Team(t => { t.Assignment = SimuLean.Resources.AssignmentMode.TaskFirst; t.Planner = "SavingsRounds"; t.PlanLatency = 5; });
        var k1 = Of(unasked);
        Check(k1.Ok && k1.Warnings.Count(w => w.Contains(Unasked) && w.Contains("'SavingsRounds'") && w.Contains("assignment = Batch")) == 1 && !Says(k1, Latency), "a planner without batches, told once: " + All(k1));
        Check(!Says(Of(unasked, ("assignment", new[] { "TaskFirst", "Batch" })), Unasked), "the study varies the assignment: " + All(Of(unasked, ("assignment", new[] { "TaskFirst", "Batch" }))));
        Check(!Says(Of(unasked, ("planner", new[] { "", "SavingsRounds" })), Unasked), "the study varies the planner");
        Check(!Says(Of(Team(t => t.Planner = "OptimalAssignment")), Unasked), "a planner that is asked");

        var alone = Team(t => t.Planner = "SavingsRounds");
        Check(Of(alone).Warnings.Count(w => w.Contains(OneLoad) && w.Contains("'SavingsRounds'") && w.Contains("capacity")) == 1, "rounds without a capacity: " + All(Of(alone)));
        Check(!Says(Of(alone, ("capacity", new[] { "0", "3" })), OneLoad), "the study varies the capacity: " + All(Of(alone, ("capacity", new[] { "0", "3" }))));
        Check(!Says(Of(Team(t => { t.Planner = "SavingsRounds"; t.Capacity = 3; })), OneLoad), "it has a capacity");
        Check(!Says(Of(Team(t => t.Planner = "OptimalAssignment")), OneLoad), "a planner of single loads needs none");
        var sized = Team(t => t.Planner = "SavingsRounds");
        sized.Elements.Find(e => e.Name == "Rack").Set("transportBy.loadSize", "1");
        Check(Of(sized).Warnings.Count(w => w.Contains("capacity")) == 1, "with a load size the build says it, once: " + All(Of(sized)));

        var error = Team(t => { t.Planner = "SavingsRounds"; t.Capacity = 3; t.AnnouncementError = 0.2; });
        Check(Of(error).Info.Count(w => w.Contains(Error) && w.Contains("'SavingsRounds'")) == 1, "an error of what this planner does not read: " + All(Of(error)));
        Check(!Says(Of(error, ("planner", new[] { "SavingsRounds", "OptimalAssignment" })), Error), "the study varies the planner");
        Check(!Says(Of(Team(t => { t.Planner = nameof(AheadForTest); t.AnnouncementError = 0.2; })), Error), "a planner that looks ahead reads it: " + All(Of(Team(t => { t.Planner = nameof(AheadForTest); t.AnnouncementError = 0.2; }))));

        var late = Team(t => { t.PlanLatency = 5; t.AnnouncementError = 0.2; });
        Check(Of(late).Info.Count(w => w.Contains(Latency) && w.Contains(Error) && w.Contains("no planner")) == 1, "a latency without a planner: " + All(Of(late)));
        Check(!Says(Of(late, ("planner", new[] { "", "OptimalAssignment" })), Latency), "the study varies the planner");
        Check(!Says(Of(Team(t => { t.PlanLatency = 5; t.Planner = "OptimalAssignment"; })), Latency), "a planner with a latency");
        Check(Of(Team(t => t.Planner = "")).Info.All(i => !i.Contains("planner")), "a team without any of them");

        var counts = new Study(unasked) { Threads = 1 }.WithRunTime(200).Metric("m", "team:Vans.plans").Check();
        Check(counts.Warnings.Any(w => w.Contains("counts nothing") && w.Contains("assignment = Batch")), "the metric of a planner that is not asked: " + All(counts));
    }

    static void TestImpossibleLevels()
    {
        var c = OneWay("P", true);
        foreach (var (path, bad, good) in new[] { ("team:Vans.members", 0, 1), ("network:network.segmentCapacity", 0, 1), ("network:network.nodeCapacity", -1, 0) })
        {
            string text = "";
            StudyCheck With(int v) => new Study(c) { Threads = 1 }.WithRunTime(100).Factor(path, v).Metric("out", "Shop.input").Check();
            try { var k = With(bad); text = string.Join(" | ", k.Errors); } catch (ArgumentException e) { text = e.Message; }
            Check(text.Contains("at least"), $"{path} = {bad} is refused: {text}");
            Check(With(good).Ok, $"{path} = {good}: {string.Join(" | ", With(good).Errors)}");
        }
    }

    // A team in traffic on reserved nodes is told it has no parking only when none of its free members drives to one:
    // parking nodes with returnHome (after each task) or with parkWhenIdle (while idle) are parking.
    static void TestParkingInfo()
    {
        SimulationConfig Model(bool returnHome, bool parkWhenIdle)
        {
            var c = ReferenceModels.ResourceAgvTraffic();
            c.Network.NodeCapacity = 1;
            var t = c.ResourceTeams[0];
            t.ParkingNodes = new List<string> { "A", "D", "B" };
            t.ReturnHome = returnHome;
            t.ParkWhenIdle = parkWhenIdle;
            return c;
        }
        bool NoParking(SimulationConfig c, out string all)
        {
            var check = new Study(c) { Threads = 1 }.WithRunTime(100).Metric("out", "sink.input").Check();
            all = string.Join(" | ", check.Errors.Concat(check.Info));
            return check.Info.Any(i => i.Contains("has no parking"));
        }
        Check(NoParking(Model(false, false), out string none), "parking nodes nobody drives to: told so: " + none);
        Check(!NoParking(Model(true, false), out string home), "returnHome to parking nodes: parking: " + home);
        Check(!NoParking(Model(false, true), out string idle), "parkWhenIdle with parking nodes: parking too: " + idle);
        SimulationConfig Homes(params string[] nodes)
        {
            var c = Model(true, false);
            c.ResourceTeams[0].ParkingNodes = new List<string>();
            foreach (var (m, n) in c.ResourceTeams[0].Members.Zip(nodes, (m, n) => (m, n))) m.HomeNode = n;
            return c;
        }
        Check(!NoParking(Homes("A", "D", "B"), out string own), "returnHome, each to a home of its own: parking too: " + own);
        Check(NoParking(Homes("A", "A", "A"), out string one), "returnHome, all to one node: no parking: " + one);
    }

    static void TestMetricProblems()
    {
        var check = MultiServer().Metric("out", "snk.input").Check();
        Check(!check.Ok && check.Errors[0].Contains("no element 'snk'") && check.Errors[0].Contains("'sink'"), "unknown target: " + string.Join(" | ", check.Errors));
        check = MultiServer().Metric("out", "sink.inpt").Check();
        Check(!check.Ok && check.Errors[0].Contains("'input'"), "unknown statistic suggests 'input': " + string.Join(" | ", check.Errors));
        check = MultiServer().Metric("busy", "ms.state:PROCESING").Check();
        Check(!check.Ok && check.Errors[0].Contains("no state 'PROCESING'") && check.Errors[0].Contains("'PROCESSING'"),
              "a misspelt state is an error (a run reads 0): " + string.Join(" | ", check.Errors));
        check = MultiServer().Metric("u", "team:crew.utilization").Check();
        Check(!check.Ok && check.Errors[0].Contains("no resource team 'crew'"), "a team the model has not: " + string.Join(" | ", check.Errors));
        check = MultiServer().Metric("u", "model.makespam").Check();
        Check(!check.Ok && check.Errors[0].Contains("'makespan'"), "model statistic: " + string.Join(" | ", check.Errors));
        // the runs still fail with the same message (the check reads the metrics the way a run does)
        var set = MultiServer().Metric("out", "snk.input").Run();
        Check(set.Runs.All(r => r.Error != null && r.Error.Contains("snk")), "a run of an unchecked study records the error");
    }

    static void TestFactorProblems()
    {
        // a scene exports every distribution's fields (the extractor), so the unused keys are in the config
        var config = ReferenceModels.MultiServer3();
        config.Elements.Find(e => e.Name == "ms").Set("delayStrategy.uniformMin", 0.2);
        var check = new Study(config) { Threads = 1 }.WithRunTime(100).Factor("ms.delayStrategy.uniformMin", 0.5, 1).Metric("out", "sink.input").Check();
        Check(check.Ok && check.Warnings.Count == 1 && check.Warnings[0].Contains("Triangular"),
              "a factor on Uniform keys of a Triangular service time: warned: " + string.Join(" | ", check.Warnings));
        check = MultiServer().Factor("ms.delayStrategy.uniformMin", 0.5, 1).Metric("out", "sink.input").Check();
        Check(!check.Ok && check.Errors[0].Contains("belongs to another distribution") && check.Errors[0].Contains("Triangular"),
              "the key not in the config (a scene exports the chosen distribution only): an error that says why: " + string.Join(" | ", check.Errors));
        check = MultiServer().Factor("ms.delayStrategy.triangularMax", 2, 3).Metric("out", "sink.input").Check();
        Check(check.Ok && check.Warnings.Count == 0, "a factor on the active distribution: no warning");
        check = MultiServer().Factor("ms.capacity", 2, -1).Metric("out", "sink.input").Check();
        Check(!check.Ok && check.Errors.Count == 1 && check.Errors[0].StartsWith("Scenario 'ms.capacity=-1'"),
              "the level the model cannot be built with is named: " + string.Join(" | ", check.Errors));
        check = MultiServer().Factor("mss.capacity", 2).Check();
        Check(!check.Ok && check.Errors[0].Contains("'ms'"), "an unknown factor owner suggests: " + string.Join(" | ", check.Errors));
    }

    static void TestMemberMetrics()
    {
        var team = new Study(ReferenceModels.ResourceSharedTeam()) { Threads = 1 }.WithRunTime(50);
        var check = team.Metric("w", "Team_1.utilization").Check();
        Check(!check.Ok && check.Errors[0].Contains("'Team_1' is a member of team 'team'") && check.Errors[0].Contains("'team:team.utilization'"),
              "a member named as an element: " + string.Join(" | ", check.Errors));
        string error = null;
        try { Study.MetricOf("w", "resource:Team_1.utilization"); } catch (ArgumentException e) { error = e.Message; }
        Check(error != null && error.Contains("unknown scope 'resource'") && error.Contains("through its team"), "scope resource: " + error);
        check = new Study(ReferenceModels.ResourceSharedTeam()) { Threads = 1 }.WithRunTime(50).Metric("w", "team:team.utilization").Check();
        Check(check.Ok, "the team's metric is valid: " + string.Join(" | ", check.Errors));
    }

    // A tally metric was not checked before the run (an undefined one failed every replication), and a defined tally that
    // got no value in a run (no item reached the element) failed the replication too, losing its other metrics.
    static void TestTallyMetrics()
    {
        var check = MultiServer().Metric("t", "sink.tally:tis:mean").Check();
        Check(!check.Ok && check.Errors[0].Contains("has no tally 'tis'") && check.Errors[0].Contains("key=tallies"),
              "an undefined tally is refused, saying how to define it: " + string.Join(" | ", check.Errors));
        var config = ReferenceModels.MultiServer3();
        config.Elements.Find(e => e.Name == "sink").Set("tallies", new List<string> { "tis = age" });
        check = new Study(config) { Threads = 1 }.WithRunTime(100).Metric("t", "sink.tally:tis:sum").Check();
        Check(!check.Ok && check.Errors[0].Contains("Statistics of a tally"), "an unknown tally statistic lists them: " + string.Join(" | ", check.Errors));
        var set = new Study(config) { Threads = 1 }.WithRunTime(0.001).Metric("n", "sink.tally:tis:count").Metric("t", "sink.tally:tis:mean")
            .Metric("in", "sink.input").Run();
        Check(set.Runs.All(r => r.Error == null), "a defined tally with no value does not fail the run: " + set.Runs[0].Error);
        Check(set.Runs[0].Metrics["n"] == 0 && double.IsNaN(set.Runs[0].Metrics["t"]) && set.Runs[0].Metrics["in"] == 0,
              "its count is 0, its mean NaN, the other metrics kept");
    }

    // A team (downtime, reaction) named without its scope prefix, the way an element is: the error names the prefixed
    // path, for a metric and for a factor — "no element 'AGVs'" alone leaves the caller to find the prefix in the docs.
    static void TestScopePrefixHints()
    {
        var check = new Study(ReferenceModels.ResourceSharedTeam()) { Threads = 1 }.WithRunTime(50).Metric("w", "team.utilization").Check();
        Check(!check.Ok && check.Errors[0].Contains("'team' is a resource team") && check.Errors[0].Contains("'team:team.utilization'"),
              "a team metric without team: names the prefixed path: " + string.Join(" | ", check.Errors));
        check = new Study(ReferenceModels.ResourceSharedTeam()) { Threads = 1 }.WithRunTime(50).Factor("team.members", 1, 2).Check();
        Check(!check.Ok && check.Errors[0].Contains("'team' is a resource team") && check.Errors[0].Contains("team:team.members"),
              "a team factor without team: names the prefixed path: " + string.Join(" | ", check.Errors));
        check = MultiServer().Metric("out", "snk.input").Check();
        Check(!check.Ok && !check.Errors[0].Contains("is a resource team"), "a misspelt element gets no scope hint: " + string.Join(" | ", check.Errors));
    }

    // The factory wired a connection without a type (a hand-written / JSON config) or "Simple" as General, but
    // ModelDescription and ModelLogic tested == "General" and listed no next element for it. One normaliser,
    // ConnectionConfig.EffectiveType, decides for all three.
    static void TestConnectionTypeDefault()
    {
        Check(ConnectionConfig.EffectiveType((string)null) == "General" && ConnectionConfig.EffectiveType("Simple") == "General"
              && ConnectionConfig.EffectiveType("General") == "General" && ConnectionConfig.EffectiveType("PushToList") == "PushToList"
              && ConnectionConfig.EffectiveType("") == "", "EffectiveType: null / Simple / General = General, the others as given");
        var general = ReferenceModelRunner.Run("general", ReferenceModels.BasicLine());
        foreach (string type in new[] { null, "Simple", "General" })
        {
            var config = ReferenceModels.BasicLine();
            foreach (var c in config.Connections) c.ConnectionType = type;
            string label = type ?? "no type";
            var elements = (System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)ModelDescription.Of(config, parameters: false)["elements"];
            var next = (System.Collections.Generic.List<string>)elements.First(e => (string)e["name"] == "q")["next"];
            Check(next.SequenceEqual(new[] { "srv" }), $"{label}: ModelDescription lists q -> srv ({string.Join(", ", next)})");
            var owner = SimuLean.Logic.ModelLogic.Of(config).OfKind("element").First(o => o.Name == "q");
            Check(owner.Next.SequenceEqual(new[] { "srv" }), $"{label}: ModelLogic lists q -> srv ({string.Join(", ", owner.Next)})");
            var r = ReferenceModelRunner.Run(label, config);
            bool same = r.Stats.Count == general.Stats.Count && r.Stats.All(kv => general.Stats.TryGetValue(kv.Key, out var g)
                        && kv.Value.Count == g.Count && kv.Value.All(s => g.TryGetValue(s.Key, out double v) && v.Equals(s.Value)));
            Check(same, $"{label}: the run equals the run with General connections");
        }
    }

    static void TestModelMetricPaths()
    {
        var config = ReferenceModels.RepairCrew();
        var d = ModelDescription.Of(config, parameters: false);
        var teams = (System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)d["teams"];
        var downtimes = (System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)d["downtimes"];
        var study = new Study(ReferenceModels.RepairCrew()) { Threads = 1 }.WithRunTime(3000);
        int n = 0;
        var paths = new System.Collections.Generic.List<string>();
        // every combination the description lists: path x statistics (states aside: any state name), and each target
        System.Collections.Generic.IEnumerable<string> Statistics(System.Collections.Generic.Dictionary<string, object> m)
            => ((string)m["statistics"]).Split(new[] { ", " }, StringSplitOptions.None).Where(x => !x.StartsWith("state:"));
        foreach (var t in teams)
        {
            var m = (System.Collections.Generic.Dictionary<string, object>)t["metrics"];
            Check(((string)m["path"]).StartsWith("team:" + t["name"] + ".") && ((string)m["statistics"]).Contains("utilization") && ((string)m["statistics"]).Contains("state:<STATE>")
                  && ((string)m["eachMember"]).Contains("not a study metric"), "a team's metric paths: " + SimuLean.Data.MiniJson.Serialize(m));
            foreach (string s in Statistics(m)) paths.Add(((string)m["path"]).Replace("<statistic>", s));
        }
        foreach (var x in downtimes)
        {
            var m = (System.Collections.Generic.Dictionary<string, object>)x["metrics"];
            foreach (string s in Statistics(m))
            {
                paths.Add(((string)m["path"]).Replace("<statistic>", s));
                if (m.ContainsKey("targets"))
                    foreach (string target in ((string)m["targets"]).Split(new[] { ", " }, StringSplitOptions.None))
                        paths.Add(((string)m["eachTarget"]).Replace("<target>", target).Replace("<statistic>", s));
            }
        }
        var fail = (System.Collections.Generic.Dictionary<string, object>)downtimes.First(x => (string)x["id"] == "operatorFail")["metrics"];
        Check((string)fail["eachTarget"] == "downtime:operatorFail@<target>.<statistic>" && (string)fail["targets"] == "Op1, Op2"
              && ((string)fail["statistics"]).Contains("repairs"), "a team target's members by name: " + SimuLean.Data.MiniJson.Serialize(fail));
        foreach (string p in paths) study.Metric("m" + n++, p);
        var check = study.Check();
        Check(paths.Count > 20 && check.Ok, $"all {paths.Count} paths listed are valid metrics: " + string.Join(" | ", check.Errors));
        // a downtime without a crew lists no repair statistic; one target: no '@'
        var single = (System.Collections.Generic.Dictionary<string, object>)((System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)
                         ModelDescription.Of(ReferenceModels.DowntimeModel())["downtimes"])[0]["metrics"];
        Check(!((string)single["statistics"]).Contains("repairs") && !single.ContainsKey("eachTarget"), "one target, no crew: " + SimuLean.Data.MiniJson.Serialize(single));
        // an unnamed member is <Team>_<n>, as built
        var shared = ModelDescription.Of(ReferenceModels.ResourceSharedTeam());
        var members = (System.Collections.Generic.List<string>)((System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)shared["teams"])[0]["members"];
        Check(members.SequenceEqual(new[] { "Team_1", "Team_2" }), "members by their built names: " + string.Join(", ", members));
    }

    // The pooled wait of a downtime on several targets weights each target's mean by its crews arrived, not by its
    // repairs completed: a repair still open at the end has its wait in the target's mean but not in its repairs.
    static void TestRepairWaitPooling()
    {
        SimuLean.Results.ResultObject Target(SimuLean.Results.RunResults r, string id, double repairs, double arrived, double waitAvg, double timeAvg)
        {
            var o = r.Add(new SimuLean.Results.ResultObject(SimuLean.Results.ResultScope.Downtime, id, id, "DowntimeGenerator"));
            o.Set(SimuLean.Results.ResultMetrics.Stops, arrived);
            o.Set(SimuLean.Results.ResultMetrics.DowntimeTotal, 0);
            o.Set(SimuLean.Results.ResultMetrics.Repairs, repairs);
            o.Set(SimuLean.Results.ResultMetrics.RepairWaits, arrived);
            o.Set(SimuLean.Results.ResultMetrics.RepairWaitAvg, waitAvg);
            o.Set(SimuLean.Results.ResultMetrics.RepairTimeAvg, timeAvg);
            return o;
        }
        double Read(SimuLean.Results.RunResults r, string statistic)
            => MetricCatalog.Read(new ModelMetric("m", MetricScope.Downtime, "fail", statistic), r);

        // A: 10 crews arrived, 10 repairs, wait 30; B: 11 crews arrived (the last repair open at the end), 10 repairs, wait 50
        var open = new SimuLean.Results.RunResults();
        Target(open, "fail@A", 10, 10, 30, 5);
        Target(open, "fail@B", 10, 11, 50, 7);
        double pooled = (30.0 * 10 + 50.0 * 11) / 21;
        Check(Math.Abs(Read(open, SimuLean.Results.ResultMetrics.RepairWaitAvg) - pooled) < 1e-12,
              $"a repair open at the end: the pooled wait {Read(open, SimuLean.Results.ResultMetrics.RepairWaitAvg)} is the mean over every crew arrived ({pooled})");
        Check(Math.Abs(Read(open, SimuLean.Results.ResultMetrics.RepairTimeAvg) - 6.0) < 1e-12, "the pooled repair time is over the repairs completed");
        Check(Read(open, SimuLean.Results.ResultMetrics.RepairWaits) == 21 && Read(open, SimuLean.Results.ResultMetrics.Repairs) == 20,
              "repair_waits and repairs are summed over the targets");

        // one crew arrived on A and no repair finished anywhere: the wait is that crew's, not NaN; the repair time NaN
        var first = new SimuLean.Results.RunResults();
        Target(first, "fail@A", 0, 1, 8.98, 0);
        Target(first, "fail@B", 0, 0, 0, 0);
        double w = Read(first, SimuLean.Results.ResultMetrics.RepairWaitAvg);
        Check(Math.Abs(w - 8.98) < 1e-12, $"one crew arrived, none finished: the pooled wait is its wait ({w})");
        Check(double.IsNaN(Read(first, SimuLean.Results.ResultMetrics.RepairTimeAvg)), "no repair completed: the pooled repair time is NaN");
    }

    static void TestDowntimeAndPreemptionMetrics()
    {
        string Errors(StudyCheck c) => string.Join(" | ", c.Errors);
        // repair crews: a downtime on two machines (one generator each: machineFail@m1, machineFail@m2), one on a team's members
        Study Crew() => new Study(ReferenceModels.RepairCrew()) { Threads = 1 }.WithRunTime(3000);
        var study = Crew().Metric("rep", "downtime:machineFail@m1.repairs").Metric("wait", "downtime:machineFail@m1.repair_wait_avg")
                          .Metric("fix", "downtime:machineFail@m2.repair_time_avg").Metric("stops", "downtime:operatorFail@Op1.stops")
                          .Metric("down", "downtime:operatorFail@Op2.downtime_total")
                          .Metric("pre", "team:mech.preemptions").Metric("inter", "team:ops.interruptions")
                          .Metric("jobs", "m1.interruptions").Metric("paused", "m1.interrupted_time_avg");
        var check = study.Check();
        Check(check.Ok, "the downtime and preemption metrics are valid: " + Errors(check));
        var run = study.Run().Runs[0];
        Check(run.Error == null, "the study runs: " + run.Error);
        var direct = run.Results.Find(SimuLean.Results.ResultScope.Downtime, "machineFail@m1");
        Check(run.Metrics["rep"] > 0 && run.Metrics["rep"] == direct[SimuLean.Results.ResultMetrics.Repairs], $"repairs as captured ({run.Metrics["rep"]})");
        Check(run.Metrics["wait"] > 0 && run.Metrics["fix"] > 0 && run.Metrics["stops"] > 0 && run.Metrics["down"] > 0, "repair waits / times and stops read");
        Check(run.Metrics["pre"] == run.Results.Find(SimuLean.Results.ResultScope.Team, "mech")[SimuLean.Results.ResultMetrics.Preemptions],
              "team preemptions as captured");
        Check(run.Metrics["inter"] > 0 && run.Metrics["jobs"] > 0, $"interruptions of the team and of a station's jobs ({run.Metrics["inter"]}, {run.Metrics["jobs"]})");

        // the downtime's config id alone reads all its targets together: counts summed, the wait over every crew
        // arrived (each target's mean weighted by its repair_waits), the repair time over every repair completed
        var all = Crew().Metric("r", "downtime:machineFail.repairs").Metric("s", "downtime:machineFail.stops")
                        .Metric("w", "downtime:machineFail.repair_wait_avg").Metric("w1", "downtime:machineFail@m1.repair_wait_avg")
                        .Metric("w2", "downtime:machineFail@m2.repair_wait_avg").Metric("r1", "downtime:machineFail@m1.repairs")
                        .Metric("r2", "downtime:machineFail@m2.repairs").Metric("s1", "downtime:machineFail@m1.stops")
                        .Metric("s2", "downtime:machineFail@m2.stops").Metric("a", "downtime:machineFail.repair_waits")
                        .Metric("a1", "downtime:machineFail@m1.repair_waits").Metric("a2", "downtime:machineFail@m2.repair_waits")
                        .Metric("t", "downtime:machineFail.repair_time_avg").Metric("t1", "downtime:machineFail@m1.repair_time_avg")
                        .Metric("t2", "downtime:machineFail@m2.repair_time_avg");
        Check(all.Check().Ok, "a downtime on several targets is a valid metric: " + Errors(all.Check()));
        var am = all.Run().Runs[0].Metrics;
        double wExpected = (am["w1"] * am["a1"] + am["w2"] * am["a2"]) / (am["a1"] + am["a2"]);
        double tExpected = (am["t1"] * am["r1"] + am["t2"] * am["r2"]) / (am["r1"] + am["r2"]);
        Check(am["r"] == am["r1"] + am["r2"] && am["s"] == am["s1"] + am["s2"] && am["a"] == am["a1"] + am["a2"]
              && Math.Abs(am["w"] - wExpected) < 1e-9 && Math.Abs(am["t"] - tExpected) < 1e-9,
              $"a downtime on several targets: repairs {am["r"]} = {am["r1"]} + {am["r2"]}, crews arrived {am["a"]}, wait {am["w"]} = {wExpected}, time {am["t"]} = {tExpected}");
        // a crew arrives before its repair ends: per target repairs <= repair_waits <= stops
        Check(am["r1"] <= am["a1"] && am["a1"] <= am["s1"] && am["r2"] <= am["a2"] && am["a2"] <= am["s2"],
              $"repairs <= crews arrived <= stops ({am["r1"]} {am["a1"]} {am["s1"]}; {am["r2"]} {am["a2"]} {am["s2"]})");
        TestRepairWaitPooling();
        check = Crew().Metric("r", "downtime:machineFail.repairz").Check();
        Check(!check.Ok && check.Errors[0].Contains("unknown statistic 'repairz'") && check.Errors[0].Contains("'repairs'"),
              "an unknown statistic of a downtime on several targets: " + Errors(check));
        check = Crew().Metric("r", "downtime:machinFail@m1.repairs").Check();
        Check(!check.Ok && check.Errors[0].Contains("no downtime 'machinFail@m1'") && check.Errors[0].Contains("'machineFail@m1'"), "unknown downtime: " + Errors(check));
        check = Crew().Metric("r", "downtime:machineFail@m1.repairz").Check();
        Check(!check.Ok && check.Errors[0].Contains("unknown statistic 'repairz'") && check.Errors[0].Contains("'repairs'"), "unknown statistic: " + Errors(check));

        // a downtime without a crew: stops and downtime_total; a repair statistic says it needs a crew
        Study Mtbf() => new Study(ReferenceModels.DowntimeModel()) { Threads = 1 }.WithRunTime(500);
        check = Mtbf().Metric("s", "downtime:fail.stops").Metric("t", "downtime:fail.downtime_total").Check();
        Check(check.Ok, "a downtime's stops: " + Errors(check));
        check = Mtbf().Metric("r", "downtime:fail.repairs").Check();
        Check(!check.Ok && check.Errors[0].Contains("repaired by a crew"), "repairs without a crew: " + Errors(check));

        // a study switches a downtime off: no stop, its statistics and the target's stops 0; on, the same runs as without
        // the factor (enabled true is the default)
        var onOff = Mtbf().WithSeed(4).Factor("downtime:fail.enabled", "true", "false")
                          .Metric("s", "downtime:fail.stops").Metric("t", "downtime:fail.downtime_total").Metric("out", "sink.input");
        check = onOff.Check();
        Check(check.Ok, "downtime:Id.enabled is a study factor: " + Errors(check));
        var oo = onOff.Run();
        var on = oo.Runs.First(r => oo.Scenarios.First(s => s.Name == r.Scenario).Parameters[0].Value == "true");
        var off = oo.Runs.First(r => oo.Scenarios.First(s => s.Name == r.Scenario).Parameters[0].Value == "false");
        Check(on.Error == null && off.Error == null && on.Metrics["s"] > 0 && off.Metrics["s"] == 0 && off.Metrics["t"] == 0,
              $"enabled: stops {on.Metrics["s"]} on, {off.Metrics["s"]} off");
        var plain = Mtbf().WithSeed(4).Metric("s", "downtime:fail.stops").Metric("out", "sink.input").Run().Runs[0];
        Check(plain.Metrics["s"] == on.Metrics["s"] && plain.Metrics["out"] == on.Metrics["out"], "enabled true runs as the model without the factor");
        Check(ModelParameterCatalog.ForDowntime(ReferenceModels.DowntimeModel().Downtimes[0]).Any(p => p.Key == "enabled"),
              "enabled is in a downtime's catalog");

        // preemption statistics of a team / station without a preemption use read 0 (nothing was ever interrupted)
        var none = new Study(ReferenceModels.ResourceSharedTeam()) { Threads = 1 }.WithRunTime(50)
            .Metric("pre", "team:team.preemptions").Metric("inter", "team:team.interruptions");
        check = none.Check();
        Check(check.Ok, "preemption statistics without preemption are valid: " + Errors(check));
        var r0 = none.Run().Runs[0];
        Check(r0.Metrics["pre"] == 0 && r0.Metrics["inter"] == 0, "and read 0");
        var p1 = new Study(ReferenceModels.ResourcePreemption()) { Threads = 1 }.WithRunTime(2000)
            .Metric("pre", "team:ops.preemptions").Metric("hit", "routine.interruptions").Metric("lost", "routine.interrupted_time");
        Check(p1.Check().Ok, "preemption metrics valid: " + Errors(p1.Check()));
        var r1 = p1.Run().Runs[0];
        Check(r1.Metrics["pre"] > 0 && r1.Metrics["hit"] > 0 && r1.Metrics["lost"] > 0, $"preemptions and interrupted jobs ({r1.Metrics["pre"]}, {r1.Metrics["hit"]})");

        // the scope list names downtime
        string error = null;
        try { Study.MetricOf("x", "failure:a.stops"); } catch (ArgumentException e) { error = e.Message; }
        Check(error != null && error.Contains("downtime"), "the scopes listed: " + error);
    }

    static void TestDiagnosisProgress()
    {
        // requests that waited 6 350 h with a crane held as long must not read "not stalled" (a shift calendar keeps
        // scheduling events): the diagnosis reports the facts and leaves the judgement to the modeller
        var frozen = SimuLean.Headless.ModelDiagnosis.Notes(8760, 2410, 12, 6350, "Robot", 6340, "Crane span 5", false);
        Check(frozen.Count == 3 && frozen[0].Contains("No item has moved since t = 2410") && frozen[0].Contains("12 item(s)")
              && frozen[0].Contains("what the design does"), "a frozen model: " + string.Join(" | ", frozen));
        Check(frozen[1].Contains("'Robot' has waited 6350") && frozen[2].Contains("'Crane span 5' has been on one task for 6340"), "request and task facts");
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("es-ES");
            string notes = string.Join(" ", SimuLean.Headless.ModelDiagnosis.Notes(1000.5, 100.25, 3, 700.125, "Robot", 600.5, "Crane", false));
            Check(notes.Contains("t = 100.25 ") && notes.Contains("(900.25 time units") && notes.Contains("waited 700.125 ") && notes.Contains("for 600.5 "),
                  "the notes write their figures with a decimal point whatever the computer's language: " + notes);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; }
        Check(SimuLean.Headless.ModelDiagnosis.Notes(8760, 2410, 12, 6350, "Robot", 6340, "Crane", true).Count == 0, "a stall / deadlock verdict says it already");
        Check(SimuLean.Headless.ModelDiagnosis.Notes(1000, 990, 12, 5, "a", 8, "b", false).Count == 0, "a short pause is no note");
        Check(SimuLean.Headless.ModelDiagnosis.Notes(1000, 100, 0, double.NaN, null, double.NaN, null, false).Count == 0, "an empty model is no note");
        var d = MultiServer().Diagnose(50);
        var progress = (System.Collections.Generic.Dictionary<string, object>)d["progress"];
        Check(progress["lastMovement"] is double t && t > 40 && ((System.Collections.Generic.List<string>)d["notes"]).Count == 0,
              "a flowing model: its last movement, no note");
    }

    // Source (every 1) → Lathe Buffer (2) → Lathe (1, takes 1) → Check Buffer (2) → Check (1, takes 1) → back to Lathe
    // Buffer, with no way out (or, flowing, a sink beside the loop): the loop holds at most 6 items, then every element
    // in it waits for room in the next
    static SimulationConfig LoopModel(bool exit)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 200 };
        ElementConfig El(string name, string type) { var e = new ElementConfig(name, type, name); c.Elements.Add(e); return e; }
        var src = El("Src", "Source");
        src.Set("mode", "InterArrival");
        src.Set("interArrivalDistribution.strategyType", "Constant");
        src.Set("interArrivalDistribution.constantValue", 1.0);
        El("Lathe Buffer", "Queue").Set("capacity", 2);
        foreach (var name in new[] { "Lathe", "Check" })
        {
            var m = El(name, "MultiServer");
            m.Set("capacity", 1);
            m.Set("delayStrategy.strategyType", "Constant");
            m.Set("delayStrategy.constantValue", exit ? 0.4 : 1.0);
        }
        El("Check Buffer", "Queue").Set("capacity", 2);
        void Connect(string from, string to) => c.Connections.Add(new ConnectionConfig(from, to, "General"));
        Connect("Src", "Lathe Buffer"); Connect("Lathe Buffer", "Lathe"); Connect("Lathe", "Check Buffer");
        Connect("Check Buffer", "Check"); Connect("Check", "Lathe Buffer");
        if (exit) { El("Exit", "Sink"); Connect("Check", "Exit"); }
        return c;
    }

    static void TestDiagnosisCircularWait()
    {
        var d = new Study(LoopModel(false)) { Threads = 1 }.WithRunTime(200).Diagnose(0);
        var notes = (List<string>)d["notes"];
        var circular = notes.Where(n => n.StartsWith("Circular wait:")).ToList();
        Check((bool)d["deadlocked"], "the closed loop deadlocks");
        Check(circular.Count == 1 && circular[0].Contains("Lathe Buffer → Lathe → Check Buffer → Check → Lathe Buffer"),
              "the loop is named once, in flow order, back to its start: " + string.Join(" | ", notes));
        var flowing = new Study(LoopModel(true)) { Threads = 1 }.WithRunTime(200).Diagnose(50);
        Check(!((List<string>)flowing["notes"]).Any(n => n.StartsWith("Circular wait:")), "a loop that flows has no circular wait: " +
              string.Join(" | ", (List<string>)flowing["notes"]));
        Check(SimuLean.Headless.ModelDiagnosis.CircularWaitNote(new List<string> { "A", "B", "A" }).StartsWith("Circular wait: A → B → A"), "the note's form");
    }

    static void TestAmbiguousNames()
    {
        // two queues named "Buffer" (ids differ, as a scene's Type_Name_instanceId do)
        var config = ReferenceModels.BasicLine();
        var q = config.Elements.Find(e => e.Name == "q");
        foreach (var id in new[] { "buffer_a", "buffer_b" })
        {
            var twin = ConfigCloner.DeepClone(q);
            twin.Id = id; twin.Name = "Buffer";
            config.Elements.Add(twin);
        }
        var check = new Study(config) { Threads = 1 }.WithRunTime(50).Factor("Buffer.capacity", 5).Check();
        Check(!check.Ok && check.Errors[0].Contains("2 elements are named 'Buffer'"), "a factor on a shared name: " + string.Join(" | ", check.Errors));
        check = new Study(config) { Threads = 1 }.WithRunTime(50).Metric("w", "Buffer.content_avg").Check();
        Check(!check.Ok && check.Errors[0].Contains("named 'Buffer'"), "a metric on a shared name: " + string.Join(" | ", check.Errors));
        check = new Study(config) { Threads = 1 }.WithRunTime(50).Metric("w", "buffer_b.content_avg").Check();
        Check(check.Ok, "an id still resolves: " + string.Join(" | ", check.Errors));
        check = new Study(config) { Threads = 1 }.WithRunTime(50).Metric("out", "sink.input").Check();
        Check(check.Ok, "a unique name still resolves: " + string.Join(" | ", check.Errors));
    }

    static void TestModelDescription()
    {
        int described = 0;
        foreach (var kv in ReferenceModels.All())
        {
            try { ModelDescription.Of(kv.Value); described++; }
            catch (Exception ex) { Check(false, kv.Key + ": " + ex.Message); }
        }
        Check(described == ReferenceModels.All().Count, $"every reference model described ({described})");
        var d = ModelDescription.Of(ReferenceModels.ResourceSharedTeam());
        var elements = (System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)d["elements"];
        var q = elements.Find(e => (string)e["name"] == "q");
        Check(q != null && (string)q["type"] == "Queue", "an element by name, its type without 'Unity'");
        CollectionAssertEqual((System.Collections.Generic.List<string>)q["next"], new[] { "a", "b", "c" }, "next elements in connection order");
        var a = elements.Find(e => (string)e["name"] == "a");
        var pa = (System.Collections.Generic.SortedDictionary<string, string>)a["parameters"];
        Check(pa["capacity"] == "1" && pa["delayStrategy.strategyType"] == "Uniform" && pa["delayStrategy.uniformMax"] == "2", "parameters under their catalog keys: " + string.Join(", ", pa));
        var teams = (System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)d["teams"];
        CollectionAssertEqual((System.Collections.Generic.List<string>)teams[0]["members"], new[] { "Team_1", "Team_2" }, "the team's members");
        var clock = (System.Collections.Generic.Dictionary<string, object>)d["clock"];
        Check((string)clock["timeUnit"] == "s" && (double)clock["horizon"] == 2000, "the clock: unit and horizon");
        var one = ModelDescription.Of(ReferenceModels.ResourceSharedTeam(), parameters: false, only: "slow");
        var oneElements = (System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)one["elements"];
        Check(oneElements.Count == 1 && !oneElements[0].ContainsKey("parameters") && one.ContainsKey("clock"), "one element, structure only; the clock kept");
        string error = null;
        try { ModelDescription.Of(ReferenceModels.ResourceSharedTeam(), only: "slwo"); } catch (ArgumentException ex) { error = ex.Message; }
        Check(error != null && error.Contains("'slow'"), "an unknown name suggests: " + error);
    }

    static void TestDowntimeDescription()
    {
        var c = ReferenceModels.BasicLine();
        var plan = new DowntimeConfig("Plan", "Timetable", "srv");
        plan.Settings.StateName = "PLANNED";
        plan.Settings.Rows = new System.Collections.Generic.List<DowntimeIntervalSettings>();
        for (int i = 0; i < 10; i++) plan.Settings.Rows.Add(DowntimeIntervalSettings.Of(i == 0 ? "srv" : "", 100 * i, 30, mode: i == 1 ? SimuLean.StopMode.AfterCurrent : (SimuLean.StopMode?)null));
        c.Downtimes.Add(plan);
        var d = ModelDescription.Of(c, only: "Plan");
        Check(!d.ContainsKey("elements"), "one downtime: no empty element list (" + string.Join(", ", d.Keys) + ")");
        var downtime = ((System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)d["downtimes"])[0];
        var p = (System.Collections.Generic.SortedDictionary<string, string>)downtime["parameters"];
        Check(p.TryGetValue("stateName", out string state) && state == "PLANNED", "its state: " + string.Join(", ", p));
        var rows = (System.Collections.Generic.List<string>)downtime["rows"];
        Check(rows.Count == ModelDescription.LongList + 1 && rows[0] == "0+30 srv" && rows[1] == "100+30 AfterCurrent" && rows.Last() == "… 2 more (full lists them)",
              "the rows, capped: " + string.Join(" | ", rows));
        var all = (System.Collections.Generic.List<string>)((System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)ModelDescription.Of(c, only: "Plan", full: true)["downtimes"])[0]["rows"];
        Check(all.Count == 10, "full: every row");
        Check(ModelDescription.Of(c).ContainsKey("elements"), "the whole model keeps its elements");
    }

    // docs/agents/topics/warehouse.md gave the replenisher the pick face's statistics
    // (loads_received / loads_ordered) and the milk run the sequencing station's (carriers). The doc-symbol check only asks
    // that a name exists somewhere in the code; this one runs every reference model, collects the statistic names each
    // engine type / scope really reports (RunResults.Capture) and checks every statistic quoted in a "Statistics …" or
    // "Metric paths …" sentence of docs/agents/** against them: a scoped path (team:, list:, downtime:, reaction:, model.)
    // against its scope, a bare name against the element type the paragraph (or its section) names as `UnityX`.
    static void TestDocStatistics()
    {
        var byType = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.HashSet<string>>(StringComparer.Ordinal);
        var byScope = new System.Collections.Generic.Dictionary<SimuLean.Results.ResultScope, System.Collections.Generic.HashSet<string>>();
        foreach (SimuLean.Results.ResultScope s in Enum.GetValues(typeof(SimuLean.Results.ResultScope)))
            byScope[s] = new System.Collections.Generic.HashSet<string>(SimuLean.Results.ResultMetrics.Of(s).Select(Base), StringComparer.Ordinal);
        foreach (var kv in ReferenceModels.All())
        {
            var cfg = kv.Value;
            var clock = new SimuLean.SimClock(cfg.Seed);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(cfg); model.StartModel(); clock.AdvanceClock(cfg.MaxSimulationTime);
            foreach (var o in SimuLean.Results.RunResults.Capture(model, kv.Key).Objects)
                foreach (var m in o.Metrics)
                {
                    byScope[o.Scope].Add(Base(m.Key));
                    if (o.Scope != SimuLean.Results.ResultScope.Element) continue;
                    if (!byType.TryGetValue(o.Type, out var set)) byType[o.Type] = set = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
                    set.Add(Base(m.Key));
                }
        }
        // names two engine types or more report (input, setups, carriers_emptied…) are any element's; one type's own are its own
        var generic = new System.Collections.Generic.HashSet<string>(byType.Values.SelectMany(v => v).GroupBy(n => n)
            .Where(g => g.Count() >= 2).Select(g => g.Key).Concat(SimuLean.Results.ResultMetrics.Of(SimuLean.Results.ResultScope.Element).Select(Base)), StringComparer.Ordinal);
        var elementAll = new System.Collections.Generic.HashSet<string>(byType.Values.SelectMany(v => v).Concat(byScope[SimuLean.Results.ResultScope.Element])
            .Concat(byScope[SimuLean.Results.ResultScope.Resource]), StringComparer.Ordinal);

        string root = AppContext.BaseDirectory;
        while (root != null && !System.IO.File.Exists(System.IO.Path.Combine(root, "CLAUDE.md"))) root = System.IO.Path.GetDirectoryName(root.TrimEnd('\\', '/'));
        Check(root != null, "repository root found");
        if (root == null) return;
        var tick = new System.Text.RegularExpressions.Regex("`([^`\r\n]+)`");
        var unityType = new System.Text.RegularExpressions.Regex(@"`Unity([A-Z][A-Za-z]+)`");
        var statSentence = new System.Text.RegularExpressions.Regex(@"(Statistics?|Metric paths)\b.*?(?=(?<=[.;])\s+[A-Z*]|$)", System.Text.RegularExpressions.RegexOptions.Singleline);
        var scoped = new System.Text.RegularExpressions.Regex(@"^(?<scope>team|list|downtime|reaction|resource):[^.\s]+\.(?<stat>[a-z][a-z0-9_]*(:\S+)?)$");
        var owned = new System.Text.RegularExpressions.Regex(@"^(?<owner>[A-Za-z][A-Za-z0-9_<>]*)\.(?<stat>[a-z][a-z0-9_]*(:\S+)?)$");
        var bare = new System.Text.RegularExpressions.Regex(@"^[a-z][a-z0-9]*(_[a-z0-9]+)*(:\S+)?$");
        int checkedNames = 0;
        foreach (string file in System.IO.Directory.EnumerateFiles(System.IO.Path.Combine(root, "docs", "agents"), "*.md", System.IO.SearchOption.AllDirectories))
        {
            string doc = System.IO.Path.GetRelativePath(root, file).Replace('\\', '/');
            string sectionType = null;
            foreach (var (line, para) in Paragraphs(System.IO.File.ReadAllLines(file)))
            {
                if (para.StartsWith("#")) { sectionType = null; continue; }
                var own = unityType.Matches(para).Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).FirstOrDefault(t => byType.ContainsKey(t));
                string type = own ?? sectionType;
                foreach (System.Text.RegularExpressions.Match s in statSentence.Matches(para))
                    foreach (System.Text.RegularExpressions.Match t in tick.Matches(s.Value))
                    {
                        string token = t.Groups[1].Value.Trim();
                        string problem = null;
                        var sc = scoped.Match(token);
                        var ow = owned.Match(token);
                        if (sc.Success)
                        {
                            var scope = sc.Groups["scope"].Value switch
                            {
                                "team" => SimuLean.Results.ResultScope.Team, "list" => SimuLean.Results.ResultScope.List,
                                "downtime" => SimuLean.Results.ResultScope.Downtime, "reaction" => SimuLean.Results.ResultScope.Reaction,
                                _ => SimuLean.Results.ResultScope.Resource,
                            };
                            if (!Known(sc.Groups["stat"].Value, byScope[scope])) problem = $"no {scope} statistic '{sc.Groups["stat"].Value}'";
                        }
                        else if (ow.Success)
                        {
                            string owner = ow.Groups["owner"].Value, stat = ow.Groups["stat"].Value;
                            if (owner == "model") { if (!stat.StartsWith(SimuLean.Results.ResultMetrics.KpiPrefix, StringComparison.Ordinal) && !Known(stat, byScope[SimuLean.Results.ResultScope.Model])) problem = $"no model statistic '{stat}'"; }
                            else if (char.IsUpper(owner[0]) && !Known(stat, elementAll)) problem = $"no element statistic '{stat}'";
                            else if (!char.IsUpper(owner[0])) continue;   // a key path (processBy.priority), not a metric
                        }
                        else if (bare.IsMatch(token))
                        {
                            var allowed = type != null ? new System.Collections.Generic.HashSet<string>(byType[type].Concat(generic)) : elementAll;
                            if (!Known(token, allowed)) problem = type != null ? $"{type} reports no statistic '{token}' (it reports {string.Join(", ", byType[type].OrderBy(x => x))})" : $"no element statistic '{token}'";
                        }
                        else continue;
                        checkedNames++;
                        Check(problem == null, $"{doc}:{line}: `{token}` — {problem}");
                    }
                if (own != null) sectionType = own;
            }
        }
        Check(checkedNames > 40, $"statistic names checked in docs/agents ({checkedNames})");
        // self-test: names that are easy to confuse are caught
        Check(!byType["BaseStockReplenisher"].Contains("loads_received") && !generic.Contains("loads_received"), "loads_received is not the replenisher's");
        Check(!byType["MilkRun"].Contains("carriers") && !generic.Contains("carriers"), "carriers is not the milk run's");
    }

    static void TestMemberStopInfo()
    {
        var c = ReferenceModels.ResourcePrimitives();
        Check(Study.MemberStopsNotInterrupting(c).Count == 0, "no downtime on a team: no line");
        var d = new DowntimeConfig { Id = "opFail", Kind = "MtbfMttr" };
        d.TargetIds.Add("ops");
        c.Downtimes.Add(d);
        var lines = Study.MemberStopsNotInterrupting(c);
        Check(lines.Count == 1 && lines[0].Contains("'cut'") && lines[0].Contains("'opFail'") && lines[0].Contains("preemption = None"),
              "the station using the team without a mode is named: " + string.Join(" | ", lines));
        c.Elements.Find(x => x.Id == "cut").Set("processBy.preemption", "Resume");
        Check(Study.MemberStopsNotInterrupting(c).Count == 0, "with a mode (Resume): no line");
        // the driver team of a two-team job counts too (a requirement's own team)
        d.TargetIds[0] = "drivers";
        var two = Study.MemberStopsNotInterrupting(c);
        Check(two.Count == 1 && two[0].Contains("'lift'") && two[0].Contains("'haul'"), "the lift (its driver) and the haul: " + string.Join(" | ", two));
    }

    static void TestMemberStopInfoGrouped()
    {
        var c = ReferenceModels.ResourcePrimitives();
        var cut = c.Elements.Find(x => x.Id == "cut");
        for (int i = 2; i <= 8; i++)
        {
            var more = ConfigCloner.DeepClone(cut);
            more.Id = more.Name = "cut" + i;
            c.Elements.Add(more);
        }
        DowntimeConfig Stops(string id, params string[] teams)
        {
            var d = new DowntimeConfig { Id = id, Kind = "MtbfMttr" };
            d.TargetIds.AddRange(teams);
            c.Downtimes.Add(d);
            return d;
        }
        Stops("shift", "ops", "drivers");
        var lines = Study.MemberStopsNotInterrupting(c);
        Check(lines.Count == 1 && lines[0].StartsWith("Downtime 'shift' stops members of teams 'ops', 'drivers', but 10 stations (") && lines[0].Contains(" and 5 more)"),
              "one downtime, one line with the first stations and how many: " + string.Join(" | ", lines));
        c.Elements.Find(x => x.Id == "cut2").Set("processBy.preemption", "Resume");
        Check(Study.MemberStopsNotInterrupting(c).Single().Contains("but 9 stations ("), "one with a mode is not counted");
        Stops("strike", "drivers");
        lines = Study.MemberStopsNotInterrupting(c);
        Check(lines.Count == 2 && lines.Count(l => l.Contains("'strike'") && l.Contains("'lift'") && !l.Contains("'cut'")) == 1,
              "teams that other downtimes stop have their own: " + string.Join(" | ", lines));
    }

    static void TestNetworkDescription()
    {
        var c = ReferenceModels.TransportModel();
        var d = ModelDescription.Of(c);
        var net = d.TryGetValue("network", out var n) ? n as System.Collections.Generic.Dictionary<string, object> : null;
        Check(net != null, "the whole model has its network: " + string.Join(", ", d.Keys));
        if (net == null) return;
        var nodes = ((System.Collections.IEnumerable)net["nodes"]).Cast<object>().Select(x => x.ToString()).ToList();
        var tracks = ((System.Collections.IEnumerable)net["tracks"]).Cast<object>().Select(x => x.ToString()).ToList();
        var teams = ((System.Collections.IEnumerable)net["teams"]).Cast<object>().Select(x => x.ToString()).ToList();
        Check(nodes.Contains("n1 (0, 0): q1") && nodes.Contains("n2 (10, 0): q2"), "nodes with x, z and the elements there: " + string.Join(" | ", nodes));
        Check(tracks.Count == 1 && tracks[0] == "n1 – n2: 10", "a two-way track with its length: " + string.Join(" | ", tracks));
        Check(teams.Count == 1 && teams[0].StartsWith("agv (Network") && teams[0].Contains("home n1"), "the team on it: " + string.Join(" | ", teams));
        var alone = ModelDescription.Of(c, only: "network");
        Check(alone.ContainsKey("network") && !alone.ContainsKey("elements"), "only=network: the network alone");
        Check(ModelDescription.Of(c, only: "n2").ContainsKey("network"), "only = one of its nodes: the network");
        // a track without a length: the straight distance; one-way
        c.Network.Tracks[0].Length = -1;
        c.Network.Tracks[0].Bidirectional = false;
        var t2 = ((System.Collections.IEnumerable)((System.Collections.Generic.Dictionary<string, object>)ModelDescription.Of(c)["network"])["tracks"]).Cast<object>().First().ToString();
        Check(t2 == "n1 → n2: 10", "no length = the distance, one-way →: " + t2);
        Check(!ModelDescription.Of(ReferenceModels.BasicLine()).ContainsKey("network"), "a model without nodes has no network");
    }

    static void TestOneNodeOfALargeNetwork()
    {
        var c = ReferenceModels.TransportModel();
        for (int i = 0; i < 100; i++)
        {
            c.Network.Nodes.Add(NetworkNodeConfig.Of("P" + i, 100 + i, 0, 0));
            if (i > 0) c.Network.Tracks.Add(NetworkTrackConfig.Of("P" + (i - 1), "P" + i, -1, true, SimuLean.Transport.TrackType.TravelPath));
        }
        c.Elements.Find(e => e.Name == "sink").Set("location", "P90");
        List<string> Lines(Dictionary<string, object> net, string key) => net[key] is string s ? new List<string> { s } : ((System.Collections.IEnumerable)net[key]).Cast<object>().Select(x => x.ToString()).ToList();
        var one = (Dictionary<string, object>)ModelDescription.Of(c, only: "P90")["network"];
        Check(Lines(one, "nodes").SequenceEqual(new[] { "P90 (190, 0): sink" }), "the node asked for: " + string.Join(" | ", Lines(one, "nodes")));
        Check(Lines(one, "tracks").SequenceEqual(new[] { "P89 – P90: 1", "P90 – P91: 1" }), "the tracks that meet at it: " + string.Join(" | ", Lines(one, "tracks")));
        Check(one.TryGetValue("rest", out var rest) && rest.ToString() == "101 other nodes, 98 other tracks (object=network describes them)", "the rest counted: " + rest);
        c.Network.Nodes.Add(NetworkNodeConfig.Of("Alone", 0, 0, 90));
        Check(Lines((Dictionary<string, object>)ModelDescription.Of(c, only: "Alone")["network"], "tracks")[0] == "none meets at it", "a node without tracks says so");
        var all = (Dictionary<string, object>)ModelDescription.Of(c, only: "network")["network"];
        Check(Lines(all, "nodes").Count == ModelDescription.NetworkShown + 1 && !all.ContainsKey("rest"), "the whole network as before: " + Lines(all, "nodes").Count);
    }

    static void TestDiagnosisOfABrokenRun()
    {
        // a van that starts where no track leads to the load: sent all the same, the run stops there
        var cut = OneWay("P", true);
        cut.ResourceTeams[0].Assignment = SimuLean.Resources.AssignmentMode.TaskFirst;
        cut.Network.Nodes.Add(NetworkNodeConfig.Of("Z", 50, 0, 0));
        cut.ResourceTeams[0].Members[0].HomeNode = "Z";
        Dictionary<string, object> d = null;
        try { d = At(cut, 50); } catch (Exception e) { Check(false, "the state is given, not only the error: " + e.Message); return; }
        var errors = d.TryGetValue("errors", out var x) ? (List<string>)x : new List<string>();
        Check((string)d["endReason"] == "Error" && errors.Count == 1 && errors[0].StartsWith("The run stopped with an error at 50: ") && errors[0].Contains("'V1' cannot reach node 'P'"),
              "the error and when: " + d["endReason"] + " / " + string.Join(" | ", errors));
        var member = ((List<object>)((List<object>)d["teams"]).Cast<Dictionary<string, object>>().First()["members"]).Cast<Dictionary<string, object>>().First();
        Check((string)member["name"] == "V1" && (string)member["for"] == "Rack", "and who was doing what: " + string.Join(", ", member.Select(kv => kv.Key + "=" + kv.Value)));
        var fine = At(OneWay("P", true), 50);
        Check(!fine.ContainsKey("errors") && (string)fine["endReason"] != "Error", "a run that goes well: no error (" + fine["endReason"] + ")");
    }

    static void TestFactorOnOneNumberOfAList()
    {
        SimulationConfig Lane(params double[] lengths)
        {
            var c = ReferenceModels.BasicLine();
            var belt = new ElementConfig("North", "LengthLimitedQueue", "North");
            belt.Set("laneLengths", lengths); belt.Set("defaultItemLength", 1.0); belt.Set("speed", 1.0);
            c.Elements.Add(belt);
            return c;
        }
        string Error(SimulationConfig c, string key)
        {
            try { new Study(c) { Threads = 1 }.ParameterOf("North." + key, "5", "6"); return ""; } catch (ArgumentException e) { return e.Message; }
        }
        string two = Error(Lane(12, 8), "laneLengths[1]");
        Check(two.Contains("is a list of 2 numbers, varied whole: each value gives all of them, e.g. North.laneLengths=12,8|12,16."), "two lanes: " + two);
        Check(Error(Lane(12), "laneLengths[0]").Contains("a list of 1 number, varied whole: each value gives all of them, e.g. North.laneLengths=12|24."), "one lane: " + Error(Lane(12), "laneLengths[0]"));
        var set = new Study(Lane(12, 8)) { Threads = 1 }.WithRunTime(50).Factor("North.laneLengths", "12,8", "12,16").Metric("out", "sink.input");
        Check(set.Check().Ok, "and the example is accepted: " + string.Join(" | ", set.Check().Errors));
        Check(Error(Lane(12, 8), "laneLengths[7]").Contains("(now 12,8)"), "an index past the end: " + Error(Lane(12, 8), "laneLengths[7]"));
        Check(Error(Lane(12, 8), "speeed[0]").Contains("no parameter") && !Error(Lane(12, 8), "speed[0]").Contains("is a list"), "a key that is no list: " + Error(Lane(12, 8), "speed[0]"));
    }

    static void TestExponentialMeans()
    {
        var lines = Study.ExponentialMeans(ReferenceModels.BasicLine());
        Check(lines.Count == 1 && lines[0].Contains("srv.") && lines[0].Contains("mean 0.8 (rate 1.25)") && lines[0].Contains("ExponentialMean~x a mean"),
              "the server's exponential by its mean: " + string.Join(" | ", lines));
        var check = new Study(ReferenceModels.BasicLine()) { Threads = 1 }.WithRunTime(100).Check();
        Check(check.Info.Any(i => i.Contains("mean 0.8 (rate 1.25)")), "in validate's info: " + string.Join(" | ", check.Info));
        var none = ReferenceModels.BasicLine();
        none.Elements.RemoveAll(e => e.Id == "srv" || e.Id == "src");
        Check(Study.ExponentialMeans(none).Count == 0, "no exponential: no line");
    }

    // Src -> Junction (Transfer) -> two sinks, the first admitting by the condition
    static SimulationConfig Junction(string condition)
    {
        var c = new SimulationConfig();
        void Add(string type, string name, Action<ElementConfig> set = null)
        {
            var e = new ElementConfig { Id = name, Name = name, Type = type };
            set?.Invoke(e);
            c.Elements.Add(e);
        }
        Add("Source", "Src", e => { e.Set("mode", "InterArrival"); e.Set("interArrivalDistribution.strategyType", "Constant"); e.Set("interArrivalDistribution.constantValue", 10.0); });
        Add("Transfer", "Junction");
        Add("Sink", "Lane 1", e => { e.Set("inputStrategy.strategyType", "Condition"); e.Set("inputStrategy.condition", condition); });
        Add("Sink", "Lane 2");
        foreach (var (a, b) in new[] { ("Src", "Junction"), ("Junction", "Lane 1"), ("Junction", "Lane 2") })
            c.Connections.Add(new ConnectionConfig { SourceId = a, TargetId = b });
        return c;
    }

    static void TestTransfersToClosingOutputs()
    {
        var lines = Study.TransfersToClosingOutputs(Junction("content('Lane 2') < 5"));
        Check(lines.Count == 1 && lines[0].Contains("'Junction'") && lines[0].Contains("'Lane 1'") && !lines[0].Contains("'Lane 2'"),
              "the Transfer and the output that can close: " + string.Join(" | ", lines));
        Check(Study.TransfersToClosingOutputs(Junction("item.kind == 'A'")).Count == 0, "a condition on the item never closes: no line");
        var check = new Study(Junction("now() < 50")) { Threads = 1 }.WithRunTime(100).Check();
        Check(check.Info.Any(i => i.Contains("'Junction'")), "in validate's info: " + string.Join(" | ", check.Info.Concat(check.Errors)));
    }

    static void TestDataTableColumnsAreLabels()
    {
        var c = Junction("item.wide == 1 || item.narow == 1");
        var src = c.Elements[0];
        src.Set("mode", "Schedule"); src.Set("dataTable", "Bags");
        c.Tables.Add(new DataTableConfig { Name = "Bags", Columns = new Dictionary<string, List<string>> {
            ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "bag" }, ["Q"] = new List<string> { "1" }, ["wide"] = new List<string> { "1" } } });
        var warnings = SimuLean.Logic.ModelLogic.UnsetLabelReads(c);
        Check(!warnings.Any(w => w.Contains("'wide'")), "a column of the table is a label: " + string.Join(" | ", warnings));
        Check(warnings.Any(w => w.Contains("'narow'")), "a name that is no column is still told: " + string.Join(" | ", warnings));
    }

    static void TestShapeScaleMeans()
    {
        var c = ReferenceModels.BasicLine();
        var srv = c.Elements.Find(e => e.Id == "srv");
        srv.Set("delayStrategy.strategyType", "LogNormal"); srv.Set("delayStrategy.logNormalMu", 1.0); srv.Set("delayStrategy.logNormalSigma", 0.5);
        var lines = Study.ShapeScaleMeans(c);
        Check(lines.Count == 1 && lines[0].Contains("srv.delayStrategy LogNormal~1~0.5 mean 3.0802") && lines[0].Contains("of ln x"), "a LogNormal by its mean: " + string.Join(" | ", lines));
        srv.Set("delayStrategy.strategyType", "Gamma"); srv.Set("delayStrategy.gammaShape", 2.0); srv.Set("delayStrategy.gammaScale", 3.0);
        Check(Study.ShapeScaleMeans(c)[0].Contains("Gamma~2~3 mean 6"), "a Gamma: shape × scale");
        srv.Set("delayStrategy.strategyType", "Weibull"); srv.Set("delayStrategy.weibullShape", 1.0); srv.Set("delayStrategy.weibullScale", 4.0);
        Check(Study.ShapeScaleMeans(c)[0].Contains("Weibull~1~4 mean 4"), "a Weibull of shape 1: its scale");
        var check = new Study(c).WithRunTime(100).Check();
        Check(check.Info.Any(i => i.Contains("Weibull~1~4 mean 4")), "in validate's info: " + string.Join(" | ", check.Info));
        Check(Study.ShapeScaleMeans(ReferenceModels.BasicLine()).Count == 0, "none: no line");
    }

    // a statistic's name without its argument (state:IDLE → state, tally:x:p90 → tally, delivered:FlowA → delivered)
    static string Base(string metric) { int i = metric.IndexOf(':'); return i < 0 ? metric : metric.Substring(0, i); }
    static bool Known(string stat, System.Collections.Generic.ICollection<string> names)
        => names.Contains(stat) || names.Contains(Base(stat)) || Base(stat) == "state" || Base(stat) == "tally" || Base(stat) == "property";

    // paragraphs of a markdown file with their first line: a list item, a table row and a heading are paragraphs of their own
    static System.Collections.Generic.List<(int, string)> Paragraphs(string[] lines)
    {
        var result = new System.Collections.Generic.List<(int, string)>();
        var para = new System.Text.StringBuilder(); int start = 0; bool fence = false;
        void Flush() { if (para.Length > 0) result.Add((start, para.ToString().Trim())); para.Clear(); }
        for (int i = 0; i < lines.Length; i++)
        {
            string l = lines[i];
            if (l.TrimStart().StartsWith("```")) { Flush(); fence = !fence; continue; }
            if (fence) continue;
            string tr = l.TrimStart();
            bool block = l.Trim().Length == 0 || tr.StartsWith("|") || tr.StartsWith("#") || System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*([-*]|\d+\.)\s");
            if (block) Flush();
            if (l.Trim().Length == 0) continue;
            if (para.Length == 0) start = i + 1;
            para.Append(' ').Append(l.Trim());
            if (tr.StartsWith("|") || tr.StartsWith("#")) Flush();
        }
        Flush();
        return result;
    }

    static void CollectionAssertEqual(System.Collections.Generic.List<string> got, string[] expected, string what)
        => Check(got != null && got.SequenceEqual(expected), what + ": " + (got == null ? "null" : string.Join(", ", got)));

    static void TestVocabulary()
    {
        var v = Vocabulary.Describe();
        foreach (string part in new[] { "arguments", "retired", "scopes", "paths", "statistics", "states", "expressions", "options", "catalog" })
            Check(v.ContainsKey(part), "part " + part);
        // one concept per argument name, the canonical names present, the retired ones not
        var args = Vocabulary.Concepts.SelectMany(c => c.Arguments).ToList();
        Check(args.Count == args.Distinct().Count(), "an argument is in one concept only: " + string.Join(", ", args.GroupBy(a => a).Where(g => g.Count() > 1).Select(g => g.Key)));
        foreach (string a in new[] { "object", "objects", "newName", "model", "asset", "factors", "resultSet", "horizon", "until", "warmup", "noProgress", "xAxis", "yAxis" })
            Check(Vocabulary.ConceptOf(a) != null, "canonical argument " + a);
        foreach (string a in new[] { "element", "source", "targets", "target", "set", "maxTime", "runTime" })
            Check(Vocabulary.ConceptOf(a) == null && Vocabulary.Retired.ContainsKey(a), "retired argument " + a);
        // scopes from the enums, the path grammar with an example each
        var scopes = (System.Collections.Generic.Dictionary<string, object>)v["scopes"];
        Check(Strings(scopes["factor"]).Contains("data") && Strings(scopes["metric"]).Contains("downtime"), "factor and metric scopes");
        Check(Vocabulary.PathGrammar.All(p => !string.IsNullOrEmpty(p.example)), "every path form has an example");
        // the expression built-ins resolve on an item and an element (the lists are the ones the scope answers)
        var clock = new SimuLean.SimClock(1);
        var item = new SimuLean.Item(0); item.SetId("part", 1, 0);
        var q = new SimuLean.ItemsQueue(3, "Q", clock);
        foreach (string b in SimuLean.Expressions.EntityScope.ItemBuiltIns)
            Check(!SimuLean.Expressions.EntityScope.OfItem(item, b, 1).Missing, "item built-in " + b);
        foreach (string b in SimuLean.Expressions.EntityScope.ElementBuiltIns)
            Check(!SimuLean.Expressions.EntityScope.OfElement(q, b).Missing, "element built-in " + b);
        Check(SimuLean.Expressions.Expression.FunctionArities["pick"].min == 2 && SimuLean.Expressions.Expression.FunctionArities.ContainsKey("table"), "functions with arities");
        // states: declared (static fields) and a built model's
        var declared = Vocabulary.DeclaredStates();
        Check(declared.Contains("IDLE") && declared.Contains("TRAVELING_EMPTY") && declared.Contains("OFF_SHIFT"), "declared states: " + string.Join(", ", declared));
        var withModel = (System.Collections.Generic.Dictionary<string, object>)Vocabulary.Describe(ReferenceModels.All().First().Value)["states"];
        Check(withModel.ContainsKey("model") && !withModel.ContainsKey("modelError"), "a model's states");
        // catalog keys with their rule: team keys camelCase, reaction actions once
        var catalog = (System.Collections.Generic.Dictionary<string, object>)v["catalog"];
        var team = ((System.Collections.Generic.List<object>)catalog["team"]).Cast<System.Collections.Generic.Dictionary<string, object>>().ToList();
        Check(team.Any(e => (string)e["key"] == "speed") && team.All(e => char.IsLower(((string)e["key"])[0])), "team keys camelCase");
        var reaction = ((System.Collections.Generic.List<object>)catalog["reaction"]).Cast<System.Collections.Generic.Dictionary<string, object>>().Select(e => (string)e["key"]).ToList();
        Check(reaction.Contains("actions[].kind") && !reaction.Any(k => k.StartsWith("actions[0].") || k.StartsWith("actions[1].")), "reaction action keys once (actions[].…)");
        Check(Strings(((System.Collections.Generic.Dictionary<string, object>)v["options"])["runEndReason"]).Contains("NoProgress"), "option enums");
    }

    static System.Collections.Generic.List<string> Strings(object list) => ((System.Collections.IEnumerable)list).Cast<object>().Select(o => o.ToString()).ToList();

}
