using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Results;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Building in bulk through the MCP — <c>simulean_apply</c> (a list of
    /// edits, all or nothing, one undo step), <c>simulean_repeat</c> (a group copied N times with its inner connections) and
    /// <c>simulean_invoke</c> (component actions). Each test builds its model in a scene of its own, closed at the end.
    /// </summary>
    public class AgentBulkCommandsTests : SceneTestFixture
    {
        private const string Root = "BulkModel";
        protected override string RootName => Root;

        [SetUp]
        public void SetUp()
        {
            ResultsOutput.StoreOverride = System.IO.Path.GetFullPath($"Temp/simulean_store_test_{Guid.NewGuid():N}.db");
        }

        [TearDown]
        public void TearDown()
        {
            ResultsOutput.StoreOverride = null;
        }

        // a command's answer (simulean_capture answers a task: done at once unless it waits for a job)
        private static JObject J(object answer) => (JObject)(answer is System.Threading.Tasks.Task<object> t ? t.Result : answer);
        private static GameObject Go(string name) => GameObject.Find(name);
        private static SElement El(string name) => Go(name).GetComponent<SElement>();
        private static string[] Next(string name) => El(name).nextElements.Where(e => e != null).Select(e => e.name).ToArray();

        // Source (every 1) → Queue → Multi-Server (0.5) → Sink, as one list of operations
        internal static string LineOps(string p, string root = Root) => @"[
            {""op"": ""add"", ""type"": ""UnitySource"", ""name"": """ + p + @"Src"", ""parent"": """ + root + @"""},
            {""op"": ""add"", ""type"": ""UnityQueue"", ""name"": """ + p + @"Buf"", ""x"": 2, ""parent"": """ + root + @"""},
            {""op"": ""add"", ""type"": ""UnityMultiServer"", ""name"": """ + p + @"Srv"", ""x"": 4, ""parent"": """ + root + @"""},
            {""op"": ""add"", ""type"": ""UnitySink"", ""name"": """ + p + @"Sink"", ""x"": 6, ""parent"": """ + root + @"""},
            {""op"": ""set"", ""object"": """ + p + @"Src"", ""key"": ""mode"", ""value"": ""InterArrival""},
            {""op"": ""set"", ""object"": """ + p + @"Src"", ""key"": ""interArrivalDistribution.strategyType"", ""value"": ""Constant""},
            {""op"": ""set"", ""object"": """ + p + @"Src"", ""key"": ""interArrivalDistribution.constantValue"", ""value"": 1},
            {""op"": ""set"", ""object"": """ + p + @"Srv"", ""key"": ""delayStrategy.strategyType"", ""value"": ""Constant""},
            {""op"": ""set"", ""object"": """ + p + @"Srv"", ""key"": ""delayStrategy.constantValue"", ""value"": 0.5},
            {""op"": ""connect"", ""from"": """ + p + @"Src"", ""to"": """ + p + @"Buf""},
            {""op"": ""connect"", ""from"": """ + p + @"Buf"", ""to"": """ + p + @"Srv""},
            {""op"": ""connect"", ""from"": """ + p + @"Srv"", ""to"": """ + p + @"Sink""}
        ]";

        [Test]
        public void ApplyBuildsAModelInOneCallAndOneUndoStep()
        {
            var a = J(SimuLeanCommands.Apply(LineOps("A")));
            Assert.AreEqual(12, (int)a["applied"], a.ToString());
            Assert.AreEqual(3, (int)a["operations"]["connect"], "a summary: the operations per kind");
            CollectionAssert.Contains(a["created"].Select(x => (string)x).ToArray(), "ASink");
            CollectionAssert.AreEqual(new[] { "ABuf" }, Next("ASrc"));
            var run = J(SimuLeanCommands.RunHeadless(20, 1, 1, "", "out=ASink.input", Root, "metrics"));
            Assert.Greater((double)run["scenarios"][0]["metrics"]["out"]["mean"], 15, "the model built by the list runs");
            UnityEditor.Undo.PerformUndo();
            Assert.IsNull(Go("ASrc"), "one undo step removes the whole list");
            Assert.IsNull(Go("ASink"));
        }

        [Test]
        public void ApplyIsAllOrNothing()
        {
            string ops = @"[{""op"": ""add"", ""type"": ""UnityQueue"", ""name"": ""NQ"", ""parent"": """ + Root + @"""},
                            {""op"": ""add"", ""type"": ""UnitySink"", ""name"": ""NS"", ""parent"": """ + Root + @"""},
                            {""op"": ""connect"", ""from"": ""NQ"", ""to"": ""Nowhere""}]";
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(ops));
            StringAssert.Contains("operation 3", e.Message, "the operation that failed");
            StringAssert.Contains("nothing was changed", e.Message);
            Assert.IsNull(Go("NQ"), "the operations before the error are undone");
            Assert.IsNull(Go("NS"));
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(@"[{""op"": ""paint""}]"));
            StringAssert.Contains("add, set, connect", e.Message, "the operations there are");
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(@"[{""op"": ""set"", ""object"": ""X""}]"));
            StringAssert.Contains("\"key\"", e.Message, "a missing field is named");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply("{not json"));
        }

        [Test]
        public void AnApplyThatFailsLateUndoesOnlyItsOwnOperations()
        {
            // right after a successful apply, a second one failing on its 12th operation
            // left a connection of the first as an empty Next Elements entry (the property-diff undo restored it as none)
            SimuLeanCommands.Apply(LineOps("O"));
            string ops = @"[{""op"": ""add"", ""type"": ""UnityQueue"", ""name"": ""OExtra"", ""x"": 2, ""z"": 3, ""parent"": """ + Root + @"""},
                            {""op"": ""connect"", ""from"": ""OSrc"", ""to"": ""OExtra""}";
            for (int i = 0; i < 9; i++) ops += @", {""op"": ""set"", ""object"": ""OBuf"", ""key"": ""capacity"", ""value"": " + (i + 2) + "}";
            ops += @", {""op"": ""set"", ""object"": ""OBuf"", ""key"": ""noSuchField"", ""value"": 1}]";
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(ops));
            StringAssert.Contains("operation 12", e.Message);
            Assert.IsNull(Go("OExtra"), "the failed apply's own element is undone");
            CollectionAssert.AreEqual(new[] { "OBuf" }, El("OSrc").nextElements.Select(x => x == null ? "<none>" : x.name).ToArray(),
                                      "the first apply's connection is kept as it was (not an empty entry)");
            CollectionAssert.AreEqual(new[] { "OSrv" }, Next("OBuf"));
            Assert.AreNotEqual(9, Go("OBuf").GetComponent<UnityQueue>().capacity, "the failed apply's sets are undone");
        }

        [Test]
        public void RepeatCopiesDecorationByTheNamePattern()
        {
            // decoration copies kept "(Clone)" names and the answer listed no copy
            var rack = new GameObject("DecoRack");
            rack.transform.SetParent(Test.Root.transform, false);
            new GameObject("Upright").transform.SetParent(rack.transform, false);
            UnityEditor.Undo.RegisterCreatedObjectUndo(rack, "test");
            var a = J(SimuLeanCommands.Repeat("DecoRack", 2, "0,0,3", "Rack_{i}"));
            var copies = a["copies"].Select(c => c.Select(x => (string)x).ToArray()).ToArray();
            CollectionAssert.AreEqual(new[] { "Rack_1" }, copies[0], a.ToString());
            CollectionAssert.AreEqual(new[] { "Rack_2" }, copies[1]);
            Assert.IsNotNull(Go("Rack_2"), "the copy carries the pattern's name");
            Assert.AreEqual("Upright", Go("Rack_2").transform.GetChild(0).name, "its parts keep their names");
            Assert.AreEqual(6f, Go("Rack_2").transform.position.z - rack.transform.position.z, 1e-4);
        }

        [Test]
        public void RepeatCopiesAGroupWithItsInnerConnections()
        {
            SimuLeanCommands.Apply(LineOps("R"));
            SimuLeanEditCommands.Disconnect("RSrc", "RBuf");
            SimuLeanEditCommands.Disconnect("RSrv", "RSink");
            // the group (queue → server) copied twice, each copy fed by the source and feeding the sink
            var a = J(SimuLeanCommands.Repeat("RBuf;RSrv", 2, "0,0,5", "", "RSrc>RBuf", "RSrv>RSink"));
            var copies = a["copies"].Select(c => c.Select(x => (string)x).OrderBy(x => x).ToArray()).ToArray();
            CollectionAssert.AreEqual(new[] { "RBuf_1", "RSrv_1" }, copies[0]);
            CollectionAssert.AreEqual(new[] { "RBuf_2", "RSrv_2" }, copies[1]);
            CollectionAssert.AreEqual(new[] { "RSrv_1" }, Next("RBuf_1"), "an inner connection points to the copy's own member");
            CollectionAssert.AreEqual(new[] { "RSrv_2" }, Next("RBuf_2"));
            CollectionAssert.AreEqual(new[] { "RSink" }, Next("RSrv_1"), "connectTo: each copy feeds the outside element");
            CollectionAssert.AreEquivalent(new[] { "RBuf_1", "RBuf_2" }, Next("RSrc"), "connectFrom: the outside element feeds each copy");
            CollectionAssert.IsEmpty(Next("RBuf").Except(new[] { "RSrv" }), "the original keeps its own connections");
            Assert.AreEqual(Go("RBuf").transform.position.z + 10, Go("RBuf_2").transform.position.z, 1e-4, "the offset per copy");
            var run = J(SimuLeanCommands.RunHeadless(20, 1, 1, "", "out=RSink.input", Root, "metrics"));
            Assert.Greater((double)run["scenarios"][0]["metrics"]["out"]["mean"], 15, "the items flow through the copies");
            UnityEditor.Undo.PerformUndo();
            Assert.IsNull(Go("RBuf_1"), "one undo step removes every copy");
            Assert.IsNull(Go("RSrv_2"));
        }

        [Test]
        public void AListThatNobodyPullsFromAndOneThatNobodyFillsAreTold()
        {
            SimuLeanCommands.Apply("[{\"op\":\"add\",\"parent\":\"" + Root + "\",\"type\":\"List\",\"name\":\"LStock\"},{\"op\":\"add\",\"parent\":\"" + Root + "\",\"type\":\"List\",\"name\":\"LStok\"}," +
                "{\"op\":\"add\",\"parent\":\"" + Root + "\",\"type\":\"Source\",\"name\":\"LSrc\",\"set\":{\"mode\":\"InterArrival\",\"interArrivalDistribution\":\"1\"}},{\"op\":\"add\",\"parent\":\"" + Root + "\",\"type\":\"Queue\",\"name\":\"LStore\",\"x\":5,\"set\":{\"capacity\":1000,\"sendTo\":\"List\",\"pushToList\":\"LStock\"}}," +
                "{\"op\":\"add\",\"parent\":\"" + Root + "\",\"type\":\"Multi-Server\",\"name\":\"LPack\",\"x\":12,\"set\":{\"receiveFrom\":\"List\",\"pullFromList\":\"LStok\"}},{\"op\":\"add\",\"parent\":\"" + Root + "\",\"type\":\"Sink\",\"name\":\"LOut\",\"x\":18}," +
                "{\"op\":\"connect\",\"from\":\"LSrc\",\"to\":\"LStore\"},{\"op\":\"connect\",\"from\":\"LPack\",\"to\":\"LOut\"}]");
            string Told() => string.Join("\n", (J(SimuLeanCommands.RunHeadless(20, 1, 1, "", "out=LOut.input", Root, "metrics"))["warnings"] ?? new JArray()).Select(w => (string)w));
            string told = Told();
            StringAssert.Contains("'LStore' (Queue) puts its items in the list 'LStock', and nothing takes them", told);
            StringAssert.Contains("'LPack' takes items from the list 'LStok', and nothing puts any in it", told);
            SimuLeanCommands.Apply("[{\"op\":\"set\",\"object\":\"LPack\",\"key\":\"pullFromList\",\"value\":\"LStock\"}]");
            StringAssert.DoesNotContain("the list", Told());
        }

        [Test]
        public void RepeatSaysWhatTheCopiesLackAndWhatTheyShare()
        {
            SimuLeanCommands.Apply(LineOps("N"));
            string Notes(JObject a) => string.Join("\n", a["notes"].Select(n => (string)n));
            string notes = Notes(J(SimuLeanCommands.Repeat("NBuf;NSrv", 1, "0,0,5", "{name}_a{i}", "", "NSrv>NSink")));
            StringAssert.Contains("'NBuf' is fed by 'NSrc', its copies are not", notes);
            StringAssert.DoesNotContain("'NSrv'", notes, "fed inside the group and connected as the original");
            Assert.AreEqual("", Notes(J(SimuLeanCommands.Repeat("NBuf;NSrv", 1, "0,0,10", "{name}_b{i}", "NSrc>NBuf", "NSrv>NSink"))), "all said: nothing to add");
            var listed = J(SimuLeanCommands.Apply("[{\"op\":\"repeat\",\"group\":\"NBuf;NSrv\",\"offset\":\"0,0,20\",\"names\":\"{name}_d{i}\",\"connectTo\":\"NSrv>NSink\"}]"));
            StringAssert.Contains("'NBuf' is fed by 'NSrc', its copies are not", string.Join("\n", listed["warnings"].Select(n => (string)n)), "told in a list of edits too");
            SimuLeanEditCommands.Disconnect("NSrc", "NBuf");
            SimuLeanEditCommands.Disconnect("NSrv", "NSink");
            notes = Notes(J(SimuLeanCommands.Repeat("NBuf;NSrv", 1, "0,0,15", "{name}_c{i}", "NSrc>NBuf", "NSrv>NSink")));
            StringAssert.Contains("nothing feeds the original 'NBuf'", notes);
            StringAssert.Contains("the original 'NSrv' leads nowhere", notes);
        }

        [Test]
        public void TheCopiesOfAStationJoinItsDowntimesAndTheAnswerSaysSo()
        {
            SimuLeanCommands.Apply(LineOps("J"));
            UnityDowntime Stops(string name, UnityDowntime.DowntimeKind kind, string target)
            {
                var d = new GameObject(name).AddComponent<UnityDowntime>();
                d.transform.SetParent(Test.Root.transform, false);
                d.kind = kind;
                d.targets.Add(El(target));
                return d;
            }
            var failures = Stops("JFailures", UnityDowntime.DowntimeKind.MtbfMttr, "JSrv");
            var other = Stops("JOther", UnityDowntime.DowntimeKind.MtbfMttr, "JSink");
            var table = Stops("JStops", UnityDowntime.DowntimeKind.Timetable, "JSrv");
            table.targets.Insert(0, El("JSink"));
            string[] Targets(UnityDowntime d) => d.targets.Select(t => t == null ? "<none>" : t.name).ToArray();
            var a = J(SimuLeanCommands.Repeat("JBuf;JSrv", 2, "0,0,5", "", "JSrc>JBuf", "JSrv>JSink"));
            string notes = string.Join("\n", a["notes"].Select(n => (string)n));
            CollectionAssert.AreEqual(new[] { "JSrv", "JSrv_1", "JSrv_2" }, Targets(failures));
            CollectionAssert.AreEqual(new[] { "JSink" }, Targets(other), "it stops nothing of the group");
            CollectionAssert.AreEqual(new[] { "JSink", "JSrv", "JSrv_1", "JSrv_2" }, Targets(table));
            StringAssert.Contains("The copies 'JSrv_1', 'JSrv_2' joined the downtime 'JFailures', which stops the original 'JSrv'", notes);
            StringAssert.Contains("remove=true", notes);
            StringAssert.DoesNotContain("JOther", notes);
            // the rows of a timetable name the original: its copies stop with it, and it still does
            table.rows.Add(new UnityDowntime.TimetableRow { target = "JSrv", start = "5", duration = 2 });
            var stops = SceneExtractor.Extract(Test.Root).Config.Downtimes.Single(d => d.Id == "JStops");
            Assert.AreEqual(3, stops.Settings.Rows.Count, "one for each");
            Assert.AreEqual(3, stops.Settings.Rows.Select(r => r.Target).Distinct().Count());
            // the way out it gives is a command that works
            var keysOf = table.targetKeys.ToArray();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(notes, @"object='(?<o>[^']+)' key='(?<k>[^']+)' remove=true(?:, and its key: key='(?<t>[^']+)')?"))
                foreach (string key in new[] { m.Groups["k"].Value, m.Groups["t"].Value }.Where(k => k.Length > 0))
                {
                    SimuLeanCommands.Set(m.Groups["o"].Value, key, remove: true);
                    UnityEditor.Undo.IncrementCurrentGroup();
                }
            CollectionAssert.AreEqual(new[] { "JSrv", "JSrv_2" }, Targets(failures));
            CollectionAssert.AreEqual(new[] { "JSink", "JSrv", "JSrv_2" }, Targets(table));
            Assert.AreEqual(keysOf.Length - 1, table.targetKeys.Count);
            for (int i = 0; i < 3; i++) UnityEditor.Undo.PerformUndo();
            CollectionAssert.AreEqual(new[] { "JSrv", "JSrv_1", "JSrv_2" }, Targets(failures));
            UnityEditor.Undo.PerformUndo();
            CollectionAssert.AreEqual(new[] { "JSrv" }, Targets(failures), "undone with the copies");

            // a downtime copied with its station stops the copy itself: not a second time
            var inside = Stops("JOwn", UnityDowntime.DowntimeKind.MtbfMttr, "JSrv");
            inside.transform.SetParent(Go("JSrv").transform, false);
            SimuLeanCommands.Repeat("JSrv", 1, "0,0,5", "{name}_c{i}");
            CollectionAssert.AreEqual(new[] { "JSrv" }, Targets(inside));
            CollectionAssert.AreEqual(new[] { "JSrv_c1" }, Targets(Go("JSrv_c1").GetComponentInChildren<UnityDowntime>()));
            var listed = J(SimuLeanCommands.Apply("[{\"op\":\"repeat\",\"group\":\"JSrv\",\"offset\":\"0,0,20\",\"names\":\"{name}_d{i}\"}]"));
            StringAssert.Contains("joined the downtime 'JFailures'", string.Join("\n", listed["warnings"].Select(n => (string)n)), "told in a list of edits too");
        }

        [Test]
        public void TheCopiesOfAListOfEditsAreToldByTheNamesTheyEndWith()
        {
            SimuLeanCommands.Apply(LineOps("K"));
            var d = new GameObject("KFailures").AddComponent<UnityDowntime>();
            d.transform.SetParent(Test.Root.transform, false);
            d.targets.Add(El("KSrv"));
            const string Edits = "[{\"op\":\"repeat\",\"group\":\"KSrv\",\"count\":2,\"offset\":\"0,0,5\"},{\"op\":\"rename\",\"object\":\"KSrv_1\",\"newName\":\"KMill\"}," +
                                 "{\"op\":\"rename\",\"object\":\"KSrv\",\"newName\":\"KLathe\"},{\"op\":\"rename\",\"object\":\"KFailures\",\"newName\":\"KStops\"}]";
            string Told(string edits, bool validateOnly = false, string detail = "summary")
                => string.Join("\n", J(SimuLeanCommands.Apply(edits, validateOnly, detail))["warnings"].Select(w => (string)w).Where(w => w.Contains("joined the downtime")));
            string tried = Told(Edits, true), told = Told(Edits);
            StringAssert.StartsWith("The copies 'KMill', 'KSrv_2' joined the downtime 'KStops', which stops the original 'KLathe'", told);
            Assert.AreEqual(told, tried, "as the list tried without keeping it");
            var way = System.Text.RegularExpressions.Regex.Match(told, @"object='(?<o>[^']+)' key='(?<k>[^']+)' remove=true");
            SimuLeanCommands.Set(way.Groups["o"].Value, way.Groups["k"].Value, remove: true);
            CollectionAssert.AreEqual(new[] { "KLathe", "KSrv_2" }, d.targets.Select(t => t.name).ToArray());
            // what the list itself takes out again is not told
            const string Again = "[{\"op\":\"repeat\",\"group\":\"KLathe\",\"offset\":\"0,0,20\"},";
            Assert.AreEqual("", Told(Again + "{\"op\":\"set\",\"object\":\"KStops\",\"key\":\"targets[KLathe_1]\",\"remove\":true}]"));
            Assert.AreEqual("", Told("[{\"op\":\"repeat\",\"group\":\"KMill;KSrv_2\",\"offset\":\"0,0,30\",\"names\":\"{name}_e{i}\"},{\"op\":\"remove\",\"object\":\"KSrv_2_e1\"}]"), "KMill was taken out");
            StringAssert.Contains("The copies 'KSrv_2_f1' joined", Told("[{\"op\":\"repeat\",\"group\":\"KSrv_2\",\"offset\":\"0,0,40\",\"names\":\"{name}_f{i}\"}]", detail: "full"));
        }

        [Test]
        public void CopiesOfWhatNoDowntimeStopsSayNothingOfThem()
        {
            SimuLeanCommands.Apply(LineOps("Q"));
            StringAssert.DoesNotContain("downtime", J(SimuLeanCommands.Repeat("QBuf;QSrv", 1, "0,0,5"))["notes"].ToString());
        }

        [Test]
        public void RenamingWhatDrawsRandomNumbersSaysThatTheyChange()
        {
            SimuLeanCommands.Apply(LineOps("D"));
            string Told(string was, string now) => string.Join("\n", J(SimuLeanEditCommands.Rename(was, now))["warnings"].Select(w => (string)w));
            const string Said = "its random numbers change";
            StringAssert.DoesNotContain(Said, Told("DSrv", "DMill"), "a constant time draws nothing");
            SimuLeanCommands.Apply("[{\"op\":\"set\",\"object\":\"DMill\",\"key\":\"delayStrategy\",\"value\":\"Triangular~2~3~7\"}]");
            StringAssert.Contains(Said, Told("DMill", "DLathe"));
            StringAssert.DoesNotContain(Said, Told("DBuf", "DStore"), "the buffer beside it draws nothing");
            Go("DSink").GetComponent<SElement>().entryLabels = new System.Collections.Generic.List<string> { "size = uniform(1, 3)" };
            StringAssert.Contains(Said, Told("DSink", "DExit"), "an expression that draws");
            Assert.IsTrue(SimuLean.Serialization.RandomUse.DrawsText("a: Uniform~1~3") && !SimuLean.Serialization.RandomUse.DrawsText("Constant~3"), "a distribution written as text");
            // a random downtime draws the stops of each target by its name
            var d = new GameObject("DFailures").AddComponent<UnityDowntime>();
            d.transform.SetParent(Test.Root.transform, false);
            d.timeToFailure = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 0.01f };
            d.targets.Add(El("DStore"));
            StringAssert.Contains(Said, Told("DStore", "DBuf"));
            StringAssert.Contains(Said, Told("DFailures", "DBreakdowns"));
            d.id = "Breakdowns";
            StringAssert.DoesNotContain(Said, Told("DBreakdowns", "DFailures"), "its id stays, and so do its numbers");
        }

        [Test]
        public void RenamingWhatDrawsWithoutADistributionInItsSettingsSaysSoToo()
        {
            SimuLeanCommands.Apply(LineOps("E"));
            string Told(string was, string now) => string.Join("\n", J(SimuLeanEditCommands.Rename(was, now))["warnings"].Select(w => (string)w));
            const string Said = "its random numbers change";
            // the gaps of a rate table are drawn; those of a constant time beside it are not, whatever the source keeps of its other modes
            var source = Go("ESrc").GetComponent<UnitySource>();
            StringAssert.DoesNotContain(Said, Told("ESrc", "EDoor"));
            source.mode = SourceMode.RateTable;
            source.ratePeriods.Add(new RatePeriodSpec { start = 0, rate = 0.5 });
            StringAssert.Contains(Said, Told("EDoor", "ESrc"));
            source.mode = SourceMode.InterArrival;
            source.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1 };
            StringAssert.DoesNotContain(Said, Told("ESrc", "EDoor"));
            // the times of a setup matrix, a cell each
            var matrix = new GameObject("EChanges").AddComponent<UnityDataTable>();
            matrix.transform.SetParent(Test.Root.transform, false);
            void Times(string time) => matrix.Rows = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>
                { ["from"] = new System.Collections.Generic.List<string> { "*" }, ["to"] = new System.Collections.Generic.List<string> { "*" }, ["time"] = new System.Collections.Generic.List<string> { time } };
            var setup = ((ISetupUser)El("ESrv")).Setup;
            setup.matrix = matrix;
            setup.when = SetupWhen.EachItem;
            Times("3");
            StringAssert.DoesNotContain(Said, Told("ESrv", "EMill"), "a number is not drawn");
            Times("Uniform~1~3");
            StringAssert.Contains(Said, Told("EMill", "ESrv"));
            StringAssert.DoesNotContain(Said, Told("EChanges", "ETimes"), "the station draws them, not the table");
            setup.when = SetupWhen.None;
            StringAssert.DoesNotContain(Said, Told("ESrv", "EMill"), "it does not set up");
            // cranes placed at random in their zones: those without a name of their own have the team's
            var team = new GameObject("ECranes").AddComponent<UnityResourceTeam>();
            team.transform.SetParent(Test.Root.transform, false);
            team.members.Add(new ResourceMemberSpec { name = "", zoneFrom = 0, zoneTo = 5 });
            team.useRail = true;
            StringAssert.DoesNotContain(Said, Told("ECranes", "EHoists"), "they start at their homes");
            team.rail.startInZone = true;
            StringAssert.Contains(Said, Told("EHoists", "ECranes"));
            team.members[0].name = "North crane";
            StringAssert.DoesNotContain(Said, Told("ECranes", "EHoists"), "the member keeps its name, and its place");
            team.useTurnaround = true;
            team.turnaround.time = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 1f };
            var stops = new GameObject("EFailures").AddComponent<UnityDowntime>();
            stops.transform.SetParent(Test.Root.transform, false);
            stops.teamTargets.Add(team);
            StringAssert.DoesNotContain(Said, Told("EHoists", "ECranes"), "its turnarounds and its breakdowns are drawn by the member's name");
            team.members[0].name = "";
            StringAssert.Contains(Said, Told("ECranes", "EHoists"));
        }

        [Test]
        public void RenamesBakeNoGridSayNothingOfOtherObjectsAndTellTheirRandomNumbersOnce()
        {
            SimuLeanCommands.Apply(LineOps("G"));
            SimuLeanCommands.Apply("[{\"op\":\"set\",\"object\":\"GSrv\",\"key\":\"delayStrategy\",\"value\":\"Triangular~2~3~7\"}," +
                                   "{\"op\":\"set\",\"object\":\"GSrc\",\"key\":\"interArrivalDistribution\",\"value\":\"Uniform~1~3\"}]");
            var grid = new GameObject("GFloor").AddComponent<UnityWalkGrid>();
            grid.transform.SetParent(Test.Root.transform, false);
            grid.size = new Vector2(30f, 30f);
            var team = new GameObject("GCrew").AddComponent<UnityResourceTeam>();
            team.transform.SetParent(Test.Root.transform, false);
            team.transform.localPosition = new Vector3(0f, 0f, -4f);
            team.members.Add(new ResourceMemberSpec { name = "GCrew_1" });
            team.travel = TeamTravel.Grid;
            team.walkGrid = grid;
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "GWall";
            wall.transform.SetParent(Test.Root.transform, false);
            wall.transform.localPosition = new Vector3(3f, 1f, 5f);
            wall.transform.localScale = new Vector3(6f, 2f, 0.4f);
            var a = J(SimuLeanCommands.Apply("[{\"op\":\"rename\",\"object\":\"GBuf\",\"newName\":\"GStore\"},{\"op\":\"rename\",\"object\":\"GSrv\",\"newName\":\"GMill\"}," +
                                             "{\"op\":\"rename\",\"object\":\"GSrc\",\"newName\":\"GDoor\"},{\"op\":\"rename\",\"object\":\"GMill\",\"newName\":\"GPress\"}," +
                                             "{\"op\":\"move\",\"object\":\"GPress\",\"x\":9,\"z\":3}]"));
            Assert.IsTrue(grid.NeedsBake, "a grid never baked is baked when the model is made, as it stands then");
            StringAssert.DoesNotContain("Walk grid", J(SimuLeanCommands.Validate(root: Root))["warnings"].ToString());
            var said = a["warnings"].Select(w => (string)w).Where(w => w.Contains("random numbers change")).ToList();
            Assert.AreEqual(1, said.Count, a.ToString());
            StringAssert.Contains("'GDoor'", said[0]);
            StringAssert.Contains("'GPress'", said[0], "by the name it ends with");
            StringAssert.DoesNotContain("GStore", said[0]);
            StringAssert.DoesNotContain("GMill", said[0]);
            // named back within the list: the same numbers
            StringAssert.DoesNotContain("random numbers change", J(SimuLeanCommands.Apply("[{\"op\":\"rename\",\"object\":\"GPress\",\"newName\":\"GX\"},{\"op\":\"rename\",\"object\":\"GX\",\"newName\":\"GPress\"}]"))["warnings"].ToString());

            // a source without its periods is not what a rename is about
            var rates = new GameObject("GRates").AddComponent<UnitySource>();
            rates.transform.SetParent(Test.Root.transform, false);
            rates.mode = SourceMode.RateTable;
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            var renamed = J(SimuLeanEditCommands.Rename("GPress", "GLathe"));
            Assert.AreEqual(0, renamed["errors"]?.Count() ?? 0, renamed.ToString());
            StringAssert.DoesNotContain("GRates", renamed.ToString());
            StringAssert.Contains("'GLathe'", renamed["warnings"].ToString());
            // nor what it says of itself: its check does
            StringAssert.DoesNotContain("without periods", J(SimuLeanEditCommands.Rename("GRates", "GTimes")).ToString());
        }

        [Test]
        public void RenamingTheOriginalOfARepeatLeavesItsTimetableRowsToItAndToItsCopies()
        {
            SimuLeanCommands.Apply(LineOps("N"));
            var stops = new GameObject("NStops").AddComponent<UnityDowntime>();
            stops.transform.SetParent(Test.Root.transform, false);
            stops.kind = UnityDowntime.DowntimeKind.Timetable;
            stops.targets.Add(El("NSrv"));
            stops.rows.Add(new UnityDowntime.TimetableRow { target = "NSrv", start = "5", duration = 2 });
            SimuLeanCommands.Repeat("NBuf;NSrv", 1, "0,0,5", "", "NSrc>NBuf", "NSrv>NSink");
            SimuLeanEditCommands.Rename("NSrv", "NMill");
            var settings = SceneExtractor.Extract(Test.Root).Config.Downtimes.Single(d => d.Id == "NStops").Settings;
            Assert.AreEqual(2, settings.Rows.Select(r => r.Target).Distinct().Count(), "one for the original, one for its copy");
        }

        [Test]
        public void MovingALocationOrAHomeNodeOnItsOwnSaysWhoseTravelChanges()
        {
            SimuLeanCommands.Apply(LineOps("L"));
            SimuLeanCommands.Apply("[{\"op\":\"add\",\"parent\":\"" + Root + "\",\"type\":\"Transport Node\",\"name\":\"LNode\",\"x\":8,\"z\":2},{\"op\":\"add\",\"parent\":\"" + Root + "\",\"type\":\"Transport Node\",\"name\":\"LHome\",\"x\":0,\"z\":-4}," +
                                   "{\"op\":\"add\",\"parent\":\"" + Root + "\",\"type\":\"Transport Node\",\"name\":\"LFree\",\"x\":0,\"z\":-8},{\"op\":\"set\",\"object\":\"LSrv\",\"key\":\"location\",\"value\":\"LNode\"}," +
                                   "{\"op\":\"add_team\",\"name\":\"LCrew\",\"members\":1,\"travel\":\"Straight\",\"x\":0,\"z\":-4},{\"op\":\"set\",\"object\":\"LCrew\",\"key\":\"homeNode\",\"value\":\"LHome\"}," +
                                   "{\"op\":\"set\",\"object\":\"LSrv\",\"key\":\"processBy.team\",\"value\":\"LCrew\"}]");
            string Told(string node) => J(SimuLeanCommands.Apply("[{\"op\":\"move\",\"object\":\"" + node + "\",\"x\":3,\"z\":9}]"))["warnings"]?.ToString() ?? "";
            string at = Told("LNode");
            StringAssert.Contains("travel distances changed", at);
            StringAssert.Contains("'LSrv'", at);
            StringAssert.Contains("'LCrew'", at);
            StringAssert.Contains("'LCrew'", Told("LHome"));
            Go("LSrv").GetComponent<SElement>().workNodes = new System.Collections.Generic.List<UnityTransportNode> { null, Go("LFree").GetComponent<UnityTransportNode>() };
            at = Told("LFree");
            StringAssert.Contains("travel distances changed: 'LFree' is a work node of 'LSrv'", at);
            StringAssert.Contains("'LCrew'", at);
            Go("LSrv").GetComponent<SElement>().workNodes.Clear();
            StringAssert.DoesNotContain("travel distances changed", Told("LFree"), "nobody goes there");
            Go("LCrew").GetComponent<UnityResourceTeam>().travel = TeamTravel.Abstract;
            StringAssert.DoesNotContain("travel distances changed", Told("LNode"), "nobody travels");
        }

        [Test]
        public void RenamingAnObjectLeavesAloneTheTextsOfOneWhoseNameHoldsIt()
        {
            SimuLeanCommands.Apply(LineOps("M"));
            SimuLeanEditCommands.Rename("MSrv", "MSrv 2");
            SimuLeanEditCommands.Rename("MBuf", "MSrv");
            var sink = Go("MSink").GetComponent<SElement>();
            sink.entryLabels = new System.Collections.Generic.List<string> { "a = 'MSrv 2 Cleared'" };
            var warnings = J(SimuLeanEditCommands.Rename("MSrv", "MFirst"))["warnings"];
            Assert.AreEqual(0, warnings.Count(), warnings.ToString());
            sink.entryLabels = new System.Collections.Generic.List<string> { "a = 'MSrv 2 Cleared'", "b = 'MFirst Cleared'" };
            warnings = J(SimuLeanEditCommands.Rename("MFirst", "MOther"))["warnings"];
            Assert.AreEqual(1, warnings.Count(), "a text of its own is still told: " + warnings);
        }

        [Test]
        public void RepeatChecksItsArguments()
        {
            SimuLeanCommands.Apply(LineOps("C"));
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Repeat("CBuf", 0), "at least one copy");
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Repeat("CBuf", 1, "", "", "CSrc>CSink"));
            StringAssert.Contains("not in the group", e.Message);
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Repeat("CBuf", 1, "", "{name}"));
            StringAssert.Contains("{i}", e.Message, "a pattern without the copy's number would repeat names");
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Repeat("CBuf", 1, "", "Mill 3"));
            StringAssert.Contains("'Mill 3' has none: write 'Mill 3 {i}'", e.Message);
            StringAssert.Contains("simulean_rename", e.Message, "a single copy gets a name of its own there");
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Repeat("CBuf", 2, "", "Mill"));
            StringAssert.DoesNotContain("simulean_rename", e.Message);
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Repeat("CBuf", 1, "0,5"));
            StringAssert.Contains("x,y,z", e.Message);
            SimuLeanCommands.Repeat("CBuf", 1);
            Assert.IsNotNull(Go("CBuf_1"));
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Repeat("CBuf", 1), "a name already taken (CBuf_1) is refused");
        }

        /// <summary>Without a graphics device (a batch run with -nographics) a capture refuses with a clear message instead
        /// of a Unity error; true when that is what was checked (the render itself needs a device).</summary>
        private static bool RefusedWithoutDevice()
        {
            if (SimuLeanCommands.HasGraphicsDevice) return false;
            string file = System.IO.Path.GetFullPath($"Temp/simulean_capture_test_{Guid.NewGuid():N}.png");
            var e = Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Capture("", 40, 30, 0, 40, "", 64, 64, file));
            StringAssert.Contains("No graphics device", e.Message);
            Assert.IsFalse(System.IO.File.Exists(file), "no picture is written");
            return true;
        }

        [Test]
        public void CaptureRendersAPictureOfTheModelOrOfElements()
        {
            SimuLeanCommands.Apply(LineOps("P"));
            if (RefusedWithoutDevice()) return;
            string file = System.IO.Path.GetFullPath($"Temp/simulean_capture_test_{Guid.NewGuid():N}.png");
            try
            {
                var all = J(SimuLeanCommands.Capture("", 40, 30, 0, 40, "", 320, 180, file));
                Assert.IsTrue(System.IO.File.Exists(file), all.ToString());
                var tex = new Texture2D(2, 2);
                Assert.IsTrue(tex.LoadImage(System.IO.File.ReadAllBytes(file)), "a PNG");
                Assert.AreEqual(320, tex.width);
                Assert.AreEqual(180, tex.height);
                Object.DestroyImmediate(tex);
                StringAssert.Contains("4 elements", (string)all["framed"]);

                var one = J(SimuLeanCommands.Capture("PSrv", 40, 30, 0, 40, "", 320, 180, file));
                Vector3 V(JToken p) => new Vector3((float)p[0], (float)p[1], (float)p[2]);
                Vector3 centre = Go("PSrv").transform.position;
                Assert.Less((V(one["camera"]["position"]) - centre).magnitude, (V(all["camera"]["position"]) - centre).magnitude,
                            "one element is framed closer than the whole model");
                var fixedDistance = J(SimuLeanCommands.Capture("PSrv", 90, 0, 10, 40, "", 64, 64, file));
                Assert.AreEqual(90f, (float)fixedDistance["camera"]["rotation"][0], 0.5f, "elevation 90: looking straight down");

                Assert.Throws<ArgumentException>(() => SimuLeanCommands.Capture("Nobody", 40, 30, 0, 40, "", 64, 64, file));
                Assert.Throws<ArgumentException>(() => SimuLeanCommands.Capture("", 40, 30, 0, 40, "", 8, 8, file), "a size too small");
            }
            finally { if (System.IO.File.Exists(file)) System.IO.File.Delete(file); }
        }

        [Test]
        public void CaptureFramesTheModelWithItsNodesAndTeamsNotTheFloor()
        {
            // the floor widened the framing; nodes and team members were left out
            SimuLeanCommands.Apply(LineOps("G"));
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);   // 100 × 100 m, as a new scene's
            floor.transform.SetParent(Test.Root.transform, false);
            floor.transform.localScale = new Vector3(10f, 1f, 10f);
            floor.AddComponent<SimuLeanFloor>();
            SimuLeanCommands.AddElement("Transport Network", "GNet", 0, 0, 0, Root);
            SimuLeanCommands.AddElement("Transport Node", "GCorner", 14, 0, 9, "GNet");
            SimuLeanCommands.AddTeam("GCrew", 2, "", 10, 0, -6, Root, "operator");
            TeamMemberPreviews.EnsureAll();

            var content = ModelLayout.OfModel(Test.Scene);
            Assert.AreEqual(4, content.Elements);
            Assert.AreEqual(1, content.Nodes);
            Assert.AreEqual(1, content.Teams);
            Assert.AreEqual(2, content.Members, "the team's members (their previews) are framed");
            var all = content.Boxes[0];
            foreach (var b in content.Boxes) all.Encapsulate(b);
            foreach (var p in content.Points) all.Encapsulate(p);
            Assert.Less(all.size.x, 30f, "the floor is not framed");
            Assert.GreaterOrEqual(all.max.x, 14f - 1e-3f, "the node is framed");
            Assert.GreaterOrEqual(all.max.z, 9f - 1e-3f, "the node is framed");
            Assert.LessOrEqual(all.min.z, -6f + 0.5f, "the team's members are framed");

            if (RefusedWithoutDevice()) return;
            string file = System.IO.Path.GetFullPath($"Temp/simulean_capture_test_{Guid.NewGuid():N}.png");
            try
            {
                var shot = J(SimuLeanCommands.Capture("", 40, 30, 0, 40, "", 320, 180, file));
                StringAssert.Contains("1 transport nodes", (string)shot["framed"]);
                StringAssert.Contains("1 team (2 members)", (string)shot["framed"]);
                Assert.GreaterOrEqual((int)shot["drawn"]["connections"], 3, "the flow is drawn");
                Assert.GreaterOrEqual((int)shot["drawn"]["markers"], 1, "the node is drawn as a marker");
                var none = J(SimuLeanCommands.Capture("", 40, 30, 0, 40, "", 64, 64, file, "none"));
                Assert.AreEqual(0, (int)none["drawn"]["connections"]);
                StringAssert.Contains("connection bands", (string)shot["overlay"], "the answer says the overlay is drawn");
                StringAssert.StartsWith("none", (string)none["overlay"]);
                Assert.Throws<ArgumentException>(() => SimuLeanCommands.Capture("", 40, 30, 0, 40, "", 64, 64, file, "flows"), "an unknown group");
            }
            finally { if (System.IO.File.Exists(file)) System.IO.File.Delete(file); }
        }

        [Test]
        public void CaptureResourcesDrawsEveryUseOfATeam()
        {
            // connections=resources drew no setup crew (setup.setupBy.team); a repair crew was a downtime
            // connection and a requirement-only process use was not drawn
            SimuLeanCommands.Apply(LineOps("R"));
            SimuLeanCommands.AddTeam("RSetters", 1, "", 4, 0, -4, Root, "operator");
            SimuLeanCommands.AddTeam("RFixers", 1, "", 6, 0, -4, Root, "operator");
            SimuLeanCommands.AddTeam("ROps", 1, "", 2, 0, -4, Root, "operator");
            SimuLeanCommands.Set("RSrv", "setup.when", "LabelChange");
            SimuLeanCommands.Set("RSrv", "setup.setupBy.team", "RSetters");
            var srv = Go("RSrv").GetComponent<UnityMultiServer>();
            srv.processBy.requirements.Add(new ResourceRequirementSpec { team = Go("ROps").GetComponent<UnityResourceTeam>() });
            SimuLeanCommands.AddElement("Downtime", "RDown", 0, 0, 0, Root);
            var down = Go("RDown").GetComponent<UnityDowntime>();
            down.targets.Add(srv);
            down.repairBy.team = Go("RFixers").GetComponent<UnityResourceTeam>();

            var res = SceneConnections.All().Where(c => SceneConnections.GroupOf(c.Kind) == ConnectionGroup.Resources).ToList();
            Assert.IsTrue(res.Any(c => c.Kind == ConnectionKind.SetupCrew && c.From == srv && c.To.name == "RSetters"), "the setup crew");
            Assert.IsTrue(res.Any(c => c.Kind == ConnectionKind.ProcessTeam && c.From == srv && c.To.name == "ROps"), "a requirement-only process use");
            Assert.IsTrue(res.Any(c => c.Kind == ConnectionKind.RepairCrew && c.From == down && c.To.name == "RFixers"), "the repair crew");
            Assert.AreEqual(3, res.Count, string.Join(", ", res.Select(c => $"{c.Kind} {c.From.name}-{c.To.name}")));

            if (RefusedWithoutDevice()) return;
            string file = System.IO.Path.GetFullPath($"Temp/simulean_capture_test_{Guid.NewGuid():N}.png");
            try
            {
                var shot = J(SimuLeanCommands.Capture("", 40, 30, 0, 40, "", 64, 64, file, "resources"));
                Assert.AreEqual(3, (int)shot["drawn"]["connections"], shot.ToString());
            }
            finally { if (System.IO.File.Exists(file)) System.IO.File.Delete(file); }

            // the Connect tool removes each one from the field that holds it
            ConnectionModel.Remove(res.First(c => c.Kind == ConnectionKind.SetupCrew));
            Assert.IsNull(srv.setup.setupBy.team);
            ConnectionModel.Remove(SceneConnections.All().First(c => c.Kind == ConnectionKind.ProcessTeam && c.From == srv));
            Assert.IsNull(srv.processBy.requirements[0].team);
        }

        [Test]
        public void ATeamWithoutAPositionStandsBesideTheModelAndItsMembersCountInOverlaps()
        {
            // a team placed without a position stood at the origin on a Source; overlaps ignored team members
            SimuLeanCommands.Apply(LineOps("T"));
            var placed = J(SimuLeanCommands.AddTeam("TCrew", 2, "", 0, 0, 0, Root, "operator"));
            Assert.IsNotNull((string)placed["placedAt"], placed.ToString());
            Assert.Less((float)placed["at"][1], -1f, "in front of the model (−Z): " + placed);
            Assert.IsFalse(placed["overlaps"].Any(), placed.ToString());
            var on = J(SimuLeanCommands.AddTeam("TOn", 1, "", 6, 0, 0, Root, "operator"));
            Assert.IsTrue(on["overlaps"].Any(o => ((string)o).Contains("team member 'TOn_1' of 'TOn'") && ((string)o).Contains("'TSink'")), on.ToString());
            var check = J(SimuLeanCommands.Validate(root: Root));
            Assert.IsTrue(check["info"].Any(i => ((string)i).Contains("'TOn'") && ((string)i).Contains("overlap")), check.ToString());
            Assert.IsFalse(check["info"].Any(i => ((string)i).Contains("'TCrew'")), "two members of one team are not compared: " + check);
        }

        [Test]
        public void ToolsWithoutAPositionStandBesideTheModelApart()
        {
            // a List / Downtime / Reaction without a position stood at the origin, on the Source
            SimuLeanCommands.Apply(LineOps("P"));
            var applied = J(SimuLeanCommands.Apply(@"[
                {""op"": ""add"", ""type"": ""List"", ""name"": ""PList"", ""parent"": """ + Root + @"""},
                {""op"": ""add"", ""type"": ""Downtime"", ""name"": ""PDown"", ""parent"": """ + Root + @"""}]"));
            Assert.IsNotNull(applied["placed"]?["at"]?["PList"], applied.ToString());
            var reaction = J(SimuLeanCommands.AddElement("Reaction", "PReact", 0, 0, 0, Root));
            Assert.IsNotNull((string)reaction["placedAt"], reaction.ToString());
            float maxZ = new[] { "PSrc", "PBuf", "PSrv", "PSink" }.Max(n => ModelLayout.BoundsOf(Go(n))?.max.z ?? Go(n).transform.position.z);
            var spots = new[] { "PList", "PDown", "PReact" }.Select(n => Go(n).transform.position).ToList();
            Assert.IsTrue(spots.All(p => p.z > maxZ + 1f), "behind the model: " + string.Join(", ", spots));
            Assert.AreEqual(3, spots.Select(p => Mathf.RoundToInt(p.x * 10)).Distinct().Count(), "apart: " + string.Join(", ", spots));
            var given = J(SimuLeanCommands.AddElement("List", "PGiven", 2, 0, 5, Root));
            Assert.IsNull((string)given["placedAt"], "a position given is kept");
            Assert.AreEqual(new Vector3(2, 0, 5), Go("PGiven").transform.position);
            var node = J(SimuLeanCommands.AddElement("Transport Node", "PNode", 0, 0, 0, Root));
            Assert.IsNull((string)node["placedAt"], "a node's position means its place: kept");
        }

        [Test]
        public void AnOperationThatGivesTheOriginPlacesThere()
        {
            SimuLeanCommands.Apply(LineOps("O"));
            string At(string at) => at + @", ""parent"": """ + Root + @"""}";
            SimuLeanCommands.Apply("[" + At(@"{""op"": ""add"", ""type"": ""List"", ""name"": ""OList"", ""x"": 0, ""z"": 0") + "," +
                                         At(@"{""op"": ""add_team"", ""name"": ""OCrew"", ""x"": 0, ""z"": 0") + "," +
                                         At(@"{""op"": ""add_team"", ""name"": ""OFree""") + "]");
            Assert.AreEqual(Vector3.zero, Go("OList").transform.position, "0, 0 given: the origin");
            Assert.AreEqual(Vector3.zero, Go("OCrew").transform.position);
            Assert.Less(Go("OFree").transform.position.z, -1f, "none given: in front of the model");
            var single = J(SimuLeanCommands.AddTeam("OSingle", 1, "", 0, 0, 0, Root));
            StringAssert.Contains("simulean_move x=0 z=0", (string)single["placedAt"], "the single command cannot tell: it says how");
        }

        [Test]
        public void ATeamsCatalogKeysAreGivenWithTheirValues()
        {
            SimuLeanCommands.AddTeam("KCrew", 2, "", 3, 0, -6, Root, "operator");
            var answer = J(SimuLeanCommands.Params("KCrew"));
            Assert.AreEqual("1.2", (string)answer["catalog"]["speed"], answer.ToString());
            var some = (JObject)J(SimuLeanCommands.Params("KCrew", fields: "speed"))["catalog"];
            Assert.IsTrue(some.Count > 0 && some.Properties().All(p => p.Name.StartsWith("speed")), some.ToString());
        }

        [Test]
        public void ParamsFieldsFilterTheCatalogToo()
        {
            // fields=lanes still returned every catalog key
            SimuLeanCommands.Apply(LineOps("C"));
            var all = J(SimuLeanCommands.Params("CSrv"));
            var some = J(SimuLeanCommands.Params("CSrv", fields: "delayStrategy"));
            var keys = ((JObject)some["catalog"]).Properties().Select(x => x.Name).ToList();
            Assert.IsNotEmpty(keys, some.ToString());
            Assert.IsTrue(keys.All(k => k.StartsWith("delayStrategy.")), string.Join(", ", keys));
            Assert.Less(keys.Count, ((JObject)all["catalog"]).Count, "fewer than the whole catalog");
        }

        [Test]
        public void AListItemIsReadWholeByItsIndex()
        {
            // a paced line's station sets more than six fields: its one-line text was cut short, the socket out of reach
            var go = new GameObject("IxLine");
            go.transform.SetParent(Test.Root.transform, false);
            var line = go.AddComponent<UnityPacedLine>();
            line.stations = new System.Collections.Generic.List<LineStationDef>
            {
                new LineStationDef { name = "Trim", position = 1 },
                new LineStationDef { name = "Seats", position = 3, matchLabel = "vehicle", portCapacity = 3, callOffAtLine = true,
                                     callOffPosition = 1, hasWork = true, crew = 2, vehicleSocket = "SeatSocket" },
            };
            var compact = J(SimuLeanCommands.Params("IxLine"));
            string stations = (string)compact["fields"].First(f => (string)f["path"] == "stations")["value"];
            StringAssert.Contains("…", stations, "the list's own line still cuts the item short (the answer stays small)");
            StringAssert.Contains("fields=stations[i]", (string)compact["items"], "and says how to read an item whole: " + compact["items"]);

            var item = J(SimuLeanCommands.Params("IxLine", fields: "stations[1]"));
            var paths = item["fields"].Select(f => (string)f["path"]).ToList();
            CollectionAssert.Contains(paths, "stations[1].vehicleSocket", string.Join(", ", paths));
            Assert.AreEqual("SeatSocket", (string)item["fields"].First(f => (string)f["path"] == "stations[1].vehicleSocket")["value"]);
            Assert.AreEqual("distribution", (string)item["fields"].First(f => (string)f["path"] == "stations[1].workTime")["type"], "a distribution as its text");
            Assert.IsFalse(paths.Any(p => p.StartsWith("stations[0]")), "only the item asked for");

            var one = J(SimuLeanCommands.Params("IxLine", fields: "stations[1].vehicleSocket"));
            Assert.AreEqual(1, one["fields"].Count(), one.ToString());

            var past = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Params("IxLine", fields: "stations[5]"));
            StringAssert.Contains("has 2 item(s)", past.Message);
            var typo = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Params("IxLine", fields: "stations[1].vehicleSoket"));
            StringAssert.Contains("vehicleSocket", typo.Message, "the item's fields, with the closest");
        }

        [Test]
        public void RackLanesAreSetByIdOrPatternAndListedWhenRebuilt()
        {
            // bay indexes are 0-based; many lanes set in one call
            SimuLeanCommands.AddElement("Pallet Rack", "LRack", 0, 0, 0, Root);
            SimuLeanCommands.AddElement("Transport Node", "LBay1", 2, 0, -3, Root);
            var rebuilt = J(SimuLeanCommands.Set("LRack", "bays", "2"));
            StringAssert.Contains("B0_S0_L0", (string)rebuilt["rebuilt"], rebuilt.ToString());
            StringAssert.Contains("0-based", (string)rebuilt["rebuilt"]);
            var r = Go("LRack").GetComponent<UnityStorageRack>();
            int perBay = r.slotsPerBay * r.levels;
            var set = J(SimuLeanCommands.Set("LRack", "lanes[B1_*].node", "LBay1"));
            Assert.AreEqual(perBay, (int)set["matched"], set.ToString());
            Assert.IsTrue(r.lanes.Where(l => l.laneId.StartsWith("B1_")).All(l => l.node != null && l.node.name == "LBay1"), "bay 1's lanes");
            Assert.IsTrue(r.lanes.Where(l => l.laneId.StartsWith("B0_")).All(l => l.node == null), "bay 0's untouched");
            var one = J(SimuLeanCommands.Set("LRack", "lanes[B0_S0_L0].capacity", "1"));
            Assert.AreEqual(1, (int)one["matched"], one.ToString());
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("LRack", "lanes[B9_*].node", "LBay1"), "no lane matches");
            // lanes follow the layout: taken out, the next rebuild would put them back
            int lanes = r.lanes.Count;
            var generated = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("LRack", "lanes[B1_*]", remove: true));
            StringAssert.Contains("layout", generated.Message);
            Assert.AreEqual(lanes, r.lanes.Count, "no lane taken out");
        }

        [Test]
        public void ALaneSetAfterTheRackLayoutInOneApplyFindsTheNewLanes()
        {
            // the lanes were rebuilt only after the whole list: a lane of the new layout set in the same list was not found
            SimuLeanCommands.AddElement("Pallet Rack", "ARack", 0, 0, 0, Root);
            SimuLeanCommands.AddElement("Transport Node", "ABay", 2, 0, -3, Root);
            var applied = J(SimuLeanCommands.Apply(
                "[{\"op\":\"set\",\"object\":\"ARack\",\"key\":\"bays\",\"value\":\"5\"}," +
                "{\"op\":\"set\",\"object\":\"ARack\",\"key\":\"lanes[B4_*].node\",\"value\":\"ABay\"}]"));
            Assert.AreEqual(0, ((JArray)applied["errors"]).Count, applied.ToString());
            var r = Go("ARack").GetComponent<UnityStorageRack>();
            Assert.IsTrue(r.lanes.Any(l => l.laneId.StartsWith("B4_")), "the new bay's lanes exist");
            Assert.IsTrue(r.lanes.Where(l => l.laneId.StartsWith("B4_")).All(l => l.node != null && l.node.name == "ABay"), "bay 4's lanes set");
        }

        [Test]
        public void ATeamSaysWhereItsSpeedCameFrom()
        {
            // the speed applied without a kind was not said
            var plain = J(SimuLeanCommands.AddTeam("SCrew", 1, "", 0, 0, 0, Root));
            StringAssert.Contains("no kind", (string)plain["speedFrom"], plain.ToString());
            var named = J(SimuLeanCommands.AddTeam("Forklifts", 1, "", 0, 0, 0, Root));
            StringAssert.Contains("name", (string)named["speedFrom"], named.ToString());
            StringAssert.Contains("forklift", (string)named["speedFrom"]);
            var kind = J(SimuLeanCommands.AddTeam("SOps", 1, "", 0, 0, 0, Root, "operator"));
            StringAssert.StartsWith("kind 'operator'", (string)kind["speedFrom"], kind.ToString());
        }

        [Test]
        public void ALoadedTableSaysHowItsRowsWereRead()
        {
            // the answer gave rows and columns only
            SimuLeanCommands.Apply(LineOps("M"));
            string dir = System.IO.Path.GetFullPath("Temp/simulean_load_table_test_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string matrix = System.IO.Path.Combine(dir, "matrix.csv");
                System.IO.File.WriteAllText(matrix, "from,to,time\n,*,10\nA,B,5\n*,*,8\n");
                var m = J(SimuLeanCommands.LoadTable("MSrv", matrix));
                var read = m["read"].Select(x => (string)x).ToList();
                CollectionAssert.AreEqual(new[] { "(first setup) → any: 10", "A → B: 5", "any → any: 8" }, read, m.ToString());
                StringAssert.Contains("most specific", (string)m["lookup"]);
                string arrivals = System.IO.Path.Combine(dir, "arrivals.csv");
                System.IO.File.WriteAllText(arrivals, "Time,Q,family,name\n0,1,A,x\n5,2,B,y\n");
                var a = J(SimuLeanCommands.LoadTable("MSrc", arrivals));
                StringAssert.Contains("Time 0 … 5", (string)a["read"], a.ToString());
                StringAssert.Contains("labels family, name", (string)a["read"]);
                Assert.IsTrue(a["notes"].Any(n => ((string)n).Contains("'name'")), "a column that differs from Name by its case: " + a);
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }

        [Test]
        public void MoveTakesAnObjectToANewPlaceAndSaysWhenTravelDistancesChange()
        {
            SimuLeanCommands.Apply(LineOps("M"));
            // no Straight team: an element's place does not enter a run
            var m = J(SimuLeanEditCommands.Move("MBuf", "2", "8"));
            Assert.AreEqual(2f, Go("MBuf").transform.position.x, 1e-4f);
            Assert.AreEqual(8f, Go("MBuf").transform.position.z, 1e-4f);
            CollectionAssert.AreEqual(new[] { 2f, 8f }, m["at"].Select(v => (float)v).ToArray());
            Assert.IsFalse(m["warnings"].Any(w => ((string)w).Contains("travel distances changed")), m.ToString());
            // with a Straight team, an element without a location node and the team itself are walked between
            SimuLeanCommands.AddTeam("MCrew", 1, "", 0, 0, 0, Root, "operator");
            SimuLeanCommands.Set("MSrv", "processBy.team", "MCrew");
            var e = J(SimuLeanEditCommands.Move("MSrv", "4", "12"));
            Assert.IsTrue(e["warnings"].Any(w => ((string)w).StartsWith("travel distances changed") && ((string)w).Contains("'MSrv'")), e.ToString());
            var t = J(SimuLeanEditCommands.Move("MCrew", "-3", "-6"));
            Assert.IsTrue(t["warnings"].Any(w => ((string)w).Contains("Straight / Grid team 'MCrew'")), t.ToString());
            // onto another element: the overlap is named; one undo step puts it back
            var onto = J(SimuLeanEditCommands.Move("MSink", "2", "8"));
            Assert.IsTrue(onto["overlaps"].Any(o => ((string)o).Contains("'MBuf'")), onto.ToString());
            UnityEditor.Undo.PerformUndo();
            Assert.AreEqual(6f, Go("MSink").transform.position.x, 1e-4f, "undone");
            Assert.AreEqual(-6f, Go("MCrew").transform.position.z, 1e-4f, "the move before is kept");
            // a transport node: its tracks' lengths
            SimuLeanCommands.Apply(@"[
                {""op"": ""add"", ""type"": ""Transport Network"", ""name"": ""MNet"", ""parent"": """ + Root + @"""},
                {""op"": ""add"", ""type"": ""Transport Node"", ""name"": ""MNa"", ""x"": 0, ""z"": -20, ""parent"": ""MNet""},
                {""op"": ""add"", ""type"": ""Transport Node"", ""name"": ""MNb"", ""x"": 10, ""z"": -20, ""parent"": ""MNet""},
                {""op"": ""connect"", ""from"": ""MNa"", ""to"": ""MNb""}]");
            var n = J(SimuLeanEditCommands.Move("MNb", "20", "-20"));
            Assert.IsTrue(n["warnings"].Any(w => ((string)w).Contains("MNa <-> MNb 10 → 20 m")), n.ToString());
            var bad = Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("Nothing here", "0", "0"));
            StringAssert.Contains("Nothing here", bad.Message);
        }

        [Test]
        public void ApplyMovesAndPlacesATeamWithoutAPositionOnceTheListStands()
        {
            SimuLeanCommands.Apply(LineOps("Q"));
            // where a team added now would stand: the list then puts an element there
            var spot = ModelLayout.FreeSpotForTeam();
            string x = spot.x.ToString(System.Globalization.CultureInfo.InvariantCulture), z = spot.z.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var a = J(SimuLeanCommands.Apply(@"[
                {""op"": ""add_team"", ""name"": ""QFirst"", ""members"": 1, ""kind"": ""operator"", ""parent"": """ + Root + @"""},
                {""op"": ""add"", ""type"": ""UnityQueue"", ""name"": ""QLate"", ""x"": " + x + @", ""z"": " + z + @", ""parent"": """ + Root + @"""},
                {""op"": ""move"", ""object"": ""QBuf"", ""x"": 1, ""z"": 14}]"));
            Assert.AreEqual(14f, Go("QBuf").transform.position.z, 1e-4f, "moved: " + a);
            Assert.IsNotNull(a["teamsPlaced"]?["at"]?["QFirst"], a.ToString());
            Assert.Less(Go("QFirst").transform.position.z, spot.z - 1f, "placed in front of the element the list added: " + a);
            Assert.IsFalse(a["overlaps"].Any(o => ((string)o).Contains("QFirst")), a.ToString());
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(@"[{""op"": ""move"", ""object"": ""QBuf"", ""x"": 1}]"));
            StringAssert.Contains("no \"z\"", e.Message);
        }

        [Test]
        public void TheModelShowsItsTransportNetwork()
        {
            // simulean_model showed no nodes, tracks or the teams on them
            SimuLeanCommands.Apply(@"[
                {""op"": ""add"", ""type"": ""Transport Network"", ""name"": ""NNet"", ""parent"": """ + Root + @"""},
                {""op"": ""add"", ""type"": ""Transport Node"", ""name"": ""NA"", ""x"": 0, ""z"": -4, ""parent"": ""NNet""},
                {""op"": ""add"", ""type"": ""Transport Node"", ""name"": ""NB"", ""x"": 10, ""z"": -4, ""parent"": ""NNet""},
                {""op"": ""connect"", ""from"": ""NA"", ""to"": ""NB""}]");
            var model = J(SimuLeanCommands.Model(root: Root, parameters: false));
            var tracks = model["network"]?["tracks"]?.Select(t => (string)t).ToList();
            Assert.IsNotNull(tracks, model.ToString());
            Assert.IsTrue(tracks.Any(t => t.StartsWith("NA – NB: 10") || t.StartsWith("NB – NA: 10")), string.Join(" | ", tracks));
            Assert.IsTrue(model["network"]["nodes"].Any(n => ((string)n).StartsWith("NA (0, -4)")), model["network"].ToString());
            var alone = J(SimuLeanCommands.Model("NNet", root: Root));
            Assert.IsNotNull(alone["network"], "object=<the network's name>: " + alone);
        }

        [Test]
        public void SettingAValueTurnsItsSwitchOn()
        {
            // transportBy.loadTime = 0 set without overrideLoadTimes was never used (nor exported)
            SimuLeanCommands.Apply(LineOps("W"));
            var set = J(SimuLeanCommands.Set("WSrv", "transportBy.loadTime.constantValue", "0"));
            StringAssert.Contains("transportBy.overrideLoadTimes", (string)set["alsoSet"], set.ToString());
            Assert.IsTrue(El("WSrv").transportBy.overrideLoadTimes);
            var again = J(SimuLeanCommands.Set("WSrv", "transportBy.unloadTime.constantValue", "0"));
            Assert.IsNull((string)again["alsoSet"], "already on: " + again);
        }

        [Test]
        public void FootprintsAreReportedAndOverlapsAreInformation()
        {
            // elements placed 2 m apart when a queue is 3 m wide; no command reported a footprint
            SimuLeanCommands.Apply(LineOps("O"));
            var placed = J(SimuLeanCommands.AddElement("UnityQueue", "OExtra", 0, 0, 0, Root));
            Assert.IsNotNull(placed["size"], placed.ToString());
            Assert.Greater((float)placed["size"][0], 0.5f, "a queue's footprint (its pad)");

            var applied = J(SimuLeanCommands.Apply(@"[{""op"": ""add"", ""type"": ""UnityQueue"", ""name"": ""OOver"", ""x"": 0.5, ""parent"": """ + Root + @"""}]"));
            Assert.IsNotNull(applied["sizes"]?["OOver"], applied.ToString());
            Assert.IsTrue(applied["overlaps"].Any(o => ((string)o).Contains("'OOver'") && ((string)o).Contains("'OExtra'")), applied.ToString());

            var model = J(SimuLeanCommands.Model(root: Root, parameters: false));
            var buf = model["elements"].First(e => (string)e["name"] == "OBuf");
            Assert.AreEqual(2, buf["size"].Count(), buf.ToString());
            Assert.AreEqual(2f, (float)buf["at"][0], 1e-3f, "where it stands [x, z]");

            var check = J(SimuLeanCommands.Validate(root: Root));
            Assert.IsTrue(check["info"].Any(i => ((string)i).Contains("'OExtra'") && ((string)i).Contains("overlap")), check.ToString());
            Assert.IsFalse(check["errors"].Any(e => ((string)e).Contains("overlap")), "an overlap is not an error");

            Go("OExtra").transform.position = new Vector3(0f, 0f, 20f);
            Go("OOver").transform.position = new Vector3(10f, 0f, 20f);
            check = J(SimuLeanCommands.Validate(root: Root));
            Assert.IsFalse(check["info"].Any(i => ((string)i).Contains("'OExtra'") || ((string)i).Contains("'OOver'")), check.ToString());
        }

        [Test]
        public void ADeadlockWarnedInEveryReplicationIsOneLineWithACount()
        {
            var answer = J(AgentReply.Of(() =>
            {
                Debug.LogWarning("[SimuLean] Deadlock at t = 4821.32: no event can move the 2 element(s) holding items — A: BLOCKED");
                Debug.LogWarning("[SimuLean] Deadlock at t = 5012.7: no event can move the 3 element(s) holding items — A: BLOCKED");
                Debug.LogWarning("[SimuLean] Deadlock at t = 18525: no event can move the 2 element(s) holding items — A: BLOCKED");
                Debug.LogWarning("another warning");
                return new { ok = true };
            }));
            var warnings = answer["warnings"].Select(w => (string)w).ToList();
            var deadlocks = warnings.Where(w => w.Contains("Deadlock at t")).ToList();
            Assert.AreEqual(1, deadlocks.Count, string.Join(" | ", warnings));
            StringAssert.Contains("t = 4821.32", deadlocks[0], "the first one is kept");
            StringAssert.Contains("2 more run(s)", deadlocks[0], "the others counted");
            CollectionAssert.Contains(warnings, "another warning", "other warnings untouched");
        }

        [Test]
        public void AnAnswerKeepsItsOwnWarningsNamedAndNotABackgroundJobs()
        {
            // a background run's warnings appeared in the answer of a command polled meanwhile
            var logger = new GameObject("WarnLogger");
            logger.transform.SetParent(Test.Root.transform, false);
            var job = new AgentReply.LogCapture(job: true);
            var release = new System.Threading.ManualResetEventSlim();
            System.Threading.Tasks.Task worker;
            using (job.Enter(detached: true))
                worker = System.Threading.Tasks.Task.Run(() => { release.Wait(); Debug.LogWarning("job warning"); });
            JObject answer;
            try
            {
                answer = J(AgentReply.Of(() =>
                {
                    release.Set();
                    worker.Wait();
                    Debug.LogWarning("own warning", logger);
                    return new { ok = true };
                }));
            }
            finally { job.Dispose(); }
            var warnings = answer["warnings"].Select(w => (string)w).ToList();
            CollectionAssert.DoesNotContain(warnings, "job warning", "the job's warning stays with the job");
            CollectionAssert.Contains(warnings, "[WarnLogger] own warning", "a warning names the object it was logged with");
            CollectionAssert.Contains(job.Warnings, "job warning");
            Assert.IsFalse(job.Warnings.Any(w => w.Contains("own warning")), "the command's warning is not the job's");
        }

        [Test]
        public void ApplyValidateOnlyReportsEveryBadOperationAndChangesNothing()
        {
            // one bad operation does not make the caller resend the whole list
            string ops = @"[{""op"": ""add"", ""type"": ""UnityQueue"", ""name"": ""VQ"", ""parent"": """ + Root + @"""},
                            {""op"": ""set"", ""object"": ""VQ"", ""key"": ""capacty"", ""value"": 3},
                            {""op"": ""set"", ""object"": ""VQ"", ""key"": ""capacity"", ""value"": 3},
                            {""op"": ""connect"", ""from"": ""VQ"", ""to"": ""Nowhere""}]";
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(ops, true));
            StringAssert.Contains("2 of 4 operation(s) failed", e.Message);
            StringAssert.Contains("operation 2", e.Message);
            StringAssert.Contains("operation 4", e.Message);
            Assert.IsNull(Go("VQ"), "validateOnly changes nothing");
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(ops));
            StringAssert.Contains("operation 2", e.Message, "a normal apply names every bad operation too");
            StringAssert.Contains("operation 4", e.Message);
            Assert.IsNull(Go("VQ"), "and changes nothing");
            var ok = J(SimuLeanCommands.Apply(LineOps("V"), true));
            Assert.IsTrue((bool)ok["valid"]);
            Assert.AreEqual(12, (int)ok["checked"]);
            Assert.IsNull(Go("VSrc"), "a valid list checked only: nothing placed");
        }

        [Test]
        public void ADiscreteDistributionIsSetByItsTextBuiltAndReadBack()
        {
            SimuLeanCommands.Apply(LineOps("K"));
            SimuLeanCommands.Set("KSrv", "delayStrategy", "Discrete~1:0.6~2:0.3~5:0.1");
            var srv = Go("KSrv").GetComponent<UnityMultiServer>();
            Assert.AreEqual(RandomProcessType.Discrete, srv.delayStrategy.strategyType);
            CollectionAssert.AreEqual(new[] { 1.0, 2.0, 5.0 }, srv.delayStrategy.discreteValues);
            CollectionAssert.AreEqual(new[] { 0.6, 0.3, 0.1 }, srv.delayStrategy.discreteWeights);
            var settings = srv.delayStrategy.ToSettings();
            Assert.AreEqual("Discrete~1:0.6~2:0.3~5:0.1", SimuLean.Serialization.SamplerSpec.Format(settings), "the engine reads what the scene holds");
            var so = new UnityEditor.SerializedObject(srv);
            Assert.AreEqual("Discrete~1:0.6~2:0.3~5:0.1", SimuLeanCommands.DistributionText(so.FindProperty("delayStrategy")), "and the commands answer it");
            Assert.IsNull(SimuLeanCommands.InactiveDistributionWarning(so, "delayStrategy.discreteValues"), "its own field is active");
            StringAssert.Contains("another distribution", SimuLeanCommands.InactiveDistributionWarning(so, "delayStrategy.discreteUniformMin") ?? "",
                                  "a DiscreteUniform field is not Discrete's");
            SimuLeanCommands.Set("KSrv", "delayStrategy", "Discrete~2~4");
            Assert.AreEqual(0, srv.delayStrategy.discreteWeights.Length, "values alone: equal weights");
        }

        [Test]
        public void ADistributionIsSetByItsTextAndListedWithEveryType()
        {
            SimuLeanCommands.Apply(LineOps("D"));
            SimuLeanCommands.Set("DSrv", "delayStrategy", "Triangular~0.6~1~1.6");
            var srv = Go("DSrv").GetComponent<UnityMultiServer>();
            Assert.AreEqual(RandomProcessType.Triangular, srv.delayStrategy.strategyType);
            Assert.AreEqual(0.6, srv.delayStrategy.triangularMin, 1e-12);
            Assert.AreEqual(1.6, srv.delayStrategy.triangularMax, 1e-12);
            SimuLeanCommands.Set("DSrv", "delayStrategy", "ExponentialMean~4");
            Assert.AreEqual(RandomProcessType.Exponential, srv.delayStrategy.strategyType, "a mean is stored as a rate");
            Assert.AreEqual(0.25, srv.delayStrategy.exponentialRate, 1e-12);
            SimuLeanCommands.Set("DSrv", "delayStrategy", "3");
            Assert.AreEqual(RandomProcessType.Constant, srv.delayStrategy.strategyType, "a number is a constant");
            Assert.AreEqual(3, srv.delayStrategy.constantValue, 1e-12);
            SimuLeanCommands.Apply(@"[{""op"": ""set"", ""object"": ""DSrc"", ""key"": ""interArrivalDistribution"", ""value"": ""Uniform~1~3""}]");
            Assert.AreEqual(RandomProcessType.Uniform, Go("DSrc").GetComponent<UnitySource>().interArrivalDistribution.strategyType, "by simulean_apply too");
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("DSrv", "delayStrategy", "Triangle~1~2"));
            StringAssert.Contains("triangularMin, triangularMode, triangularMax", e.Message, "the error names every type's keys");
            var p = J(SimuLeanCommands.Params("DSrv"));
            Assert.AreEqual("Constant~3", (string)p["fields"].First(f => (string)f["path"] == "delayStrategy")["value"]);
            Assert.AreEqual("weibullShape, weibullScale", (string)p["distributions"]["keys"]["Weibull"], "every distribution's keys");
        }

        [Test]
        public void TypesAndParamsAreCompactAndDescribeListItems()
        {
            // the shared groups are counted, not listed; a list's items are described
            var compact = J(SimuLeanCommands.Types("UnityMultiServer"));
            var full = J(SimuLeanCommands.Types("UnityMultiServer", "full"));
            var paths = compact["fields"].Select(f => (string)f["path"]).ToList();
            CollectionAssert.Contains(paths, "capacity");
            CollectionAssert.DoesNotContain(paths, "processBy.team", "a shared group at its defaults is left out");
            Assert.Greater((int)compact["shared"]["processBy"], 5, "and counted");
            Assert.Less(compact.ToString().Length, full.ToString().Length * 0.6, "compact is much smaller");
            var group = J(SimuLeanCommands.Types("UnityMultiServer", "compact", "processBy"));
            Assert.IsTrue(group["fields"].All(f => ((string)f["path"]).StartsWith("processBy")), "fields= lists a group");
            StringAssert.Contains("team: object(UnityResourceTeam)", (string)group["listItems"]["processBy.requirements[i]"]);
            var reaction = J(SimuLeanCommands.Types("UnityReaction"));
            Assert.IsNotNull(reaction["listItems"]?["actions[i]"], "a reaction's actions are described: " + reaction["listItems"]);
            SimuLeanCommands.Apply(LineOps("T"));
            SimuLeanCommands.Set("TSrv", "processBy.priority", "5");
            var p = J(SimuLeanCommands.Params("TSrv"));
            CollectionAssert.Contains(p["fields"].Select(f => (string)f["path"]).ToList(), "processBy.priority", "a changed shared field is listed");
        }

        [Test]
        public void APresetsTypesGiveTheFieldsOfTheTypeItPlaces()
        {
            // a preset answered only a note: an agent could not see which fields it sets
            var preset = J(SimuLeanCommands.Types("Pallet Rack"));
            Assert.AreEqual("Pallet Rack", (string)preset["name"], preset.ToString());
            Assert.IsNotNull(preset["variantOf"], preset.ToString());
            Assert.IsNotNull(preset["fields"], "the base type's fields: " + preset);
            CollectionAssert.Contains(preset["fields"].Select(f => (string)f["path"]).ToList(), "bays");
        }

        [Test]
        public void SettingARuleFillsItsParameters()
        {
            SimuLeanCommands.Apply(LineOps("Rule"));
            SimuLeanCommands.Set("RuleBuf", "outputStrategy.strategyType", "Rule");
            var a = J(SimuLeanCommands.Set("RuleBuf", "outputStrategy.rule", "ShortestQueueRule"));
            CollectionAssert.AreEqual(new[] { "FreeWeight = 0" }, a["ruleParameters"].Select(x => (string)x).ToArray(), a.ToString());
            SimuLeanCommands.Set("RuleBuf", "outputStrategy.ruleParameters", "FreeWeight = 0.5");
            var q = Go("RuleBuf").GetComponent<UnityQueue>();
            Assert.AreEqual(1, q.outputStrategy.ruleParameters.Count);
            Assert.AreEqual("0.5", q.outputStrategy.ruleParameters[0].value);
            var w = J(SimuLeanCommands.Set("RuleBuf", "outputStrategy.ruleParameters", "FreeWieght = 1"));
            StringAssert.Contains("FreeWeight", w["warnings"].ToString(), "an unknown parameter: did you mean");
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("RuleBuf", "outputStrategy.ruleParameters", "FreeWeight"));
            StringAssert.Contains("Name = value", e.Message);
            var bad = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("RuleBuf", "nextElements[0]", "Nowhere"));
            StringAssert.DoesNotContain(".Array.data[", bad.Message, "user-facing paths in errors");
        }

        [Test]
        public void AnUnquotedLabelTextIsFlagged()
        {
            // 'type = A' reads the label A, which nothing sets
            SimuLeanCommands.Apply(LineOps("L"));
            var a = J(SimuLeanCommands.Set("LSrc", "createLabels", "type = A"));
            StringAssert.Contains("did you mean the text 'A'", a["warnings"].ToString());
            var b = J(SimuLeanCommands.Set("LSrc", "createLabels", "type = 'A'"));
            StringAssert.DoesNotContain("did you mean the text", b["warnings"].ToString());
            var c = J(SimuLeanCommands.Apply(@"[{""op"": ""set"", ""object"": ""LSrc"", ""key"": ""createLabels"", ""value"": ""type = B""}]"));
            StringAssert.Contains("did you mean the text 'B'", c["warnings"].ToString(), "simulean_apply checks after its last edit");
            var v = J(SimuLeanCommands.Validate(root: Root));
            StringAssert.Contains("did you mean the text 'B'", v["warnings"].ToString(), "and simulean_validate");
        }

        // a spine S0 – S1 with a dead-end chain S1 – T – C.2 – C.1 – C.0 hanging off it: five tracks
        private static UnityTransportNetwork NetworkWithADeadEndChain()
        {
            SimuLeanCommands.AddElement("Transport Network", "XNet", 0, 0, 0, Root);
            var names = new[] { "S0", "S1", "T", "C.2", "C.1", "C.0" };
            for (int i = 0; i < names.Length; i++) SimuLeanCommands.AddElement("Transport Node", names[i], 2 * i, 0, 0, "XNet");
            for (int i = 0; i + 1 < names.Length; i++) SimuLeanCommands.Connect(names[i], names[i + 1]);
            var net = Go("XNet").GetComponent<UnityTransportNetwork>();
            Assert.AreEqual(5, net.edges.Count, "the network built");
            return net;
        }

        private static string[] Tracks(UnityTransportNetwork net) => net.edges.Select(e => e.nodeA.name + "-" + e.nodeB.name).ToArray();

        [Test]
        public void SetRemovesAListItemByIndexAndOneUndoPutsItBack()
        {
            var net = NetworkWithADeadEndChain();
            var a = J(SimuLeanCommands.Set("XNet", "edges[0]", remove: true));
            Assert.AreEqual(1, (int)a["removed"], a.ToString());
            Assert.AreEqual("S0 – S1", (string)a["items"][0], "the answer names the track by its nodes");
            Assert.AreEqual(4, (int)a["left"]);
            CollectionAssert.AreEqual(new[] { "S1-T", "T-C.2", "C.2-C.1", "C.1-C.0" }, Tracks(net));
            UnityEditor.Undo.PerformUndo();
            Assert.AreEqual(5, net.edges.Count, "undoable");
            var past = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("XNet", "edges[9]", remove: true));
            StringAssert.Contains("5 items", past.Message, "an index past the end is refused, not grown");
            Assert.AreEqual(5, net.edges.Count);
        }

        [Test]
        public void SetRemovesTheTracksOfADeadEndChainByTheirNodeNames()
        {
            // the tracks of a dead-end chain could not be removed without eval
            var net = NetworkWithADeadEndChain();
            var a = J(SimuLeanCommands.Set("XNet", "edges[nodeA=T|nodeB=T|nodeA=C.*|nodeB=C.*]", remove: true));
            Assert.AreEqual(4, (int)a["removed"], a.ToString());
            CollectionAssert.AreEqual(new[] { "S0-S1" }, Tracks(net), "the spine stays");
            // terms joined by &: one track between two named nodes
            UnityEditor.Undo.PerformUndo();
            J(SimuLeanCommands.Set("XNet", "edges[nodeA=C.1&nodeB=C.0]", remove: true));
            Assert.AreEqual(4, net.edges.Count);
            CollectionAssert.DoesNotContain(Tracks(net), "C.1-C.0");
            // a field match also chooses items to set
            var set = J(SimuLeanCommands.Set("XNet", "edges[nodeA=S*].capacity", "2"));
            Assert.AreEqual(2, (int)set["matched"], set.ToString());
            Assert.AreEqual(2, net.edges.Single(e => e.nodeA.name == "S0").capacity);
        }

        [Test]
        public void RemoveOfAnUnknownMatchIsRefusedWithTheItemsThere()
        {
            var net = NetworkWithADeadEndChain();
            var none = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("XNet", "edges[nodeA=Z*]", remove: true));
            StringAssert.Contains("No item of 'edges' matches 'nodeA=Z*'", none.Message);
            StringAssert.Contains("S0 – S1", none.Message, "the items it has");
            var field = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("XNet", "edges[nodeX=T]", remove: true));
            StringAssert.Contains("nodeA", field.Message, "the fields it can match");
            var noId = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("XNet", "edges[T*]", remove: true));
            StringAssert.Contains("field=pattern", noId.Message, "items without an id are chosen by a field");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("XNet", "edges[0]", "x", remove: true), "remove takes no value");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("XNet", "edges", remove: true), "remove names list items");
            Assert.AreEqual(5, net.edges.Count, "nothing changed");
        }

        [Test]
        public void ApplyRemovesListItemsAllOrNothing()
        {
            var net = NetworkWithADeadEndChain();
            var bad = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(
                "[{\"op\":\"set\",\"object\":\"XNet\",\"key\":\"edges[nodeB=C.*]\",\"remove\":true}," +
                "{\"op\":\"set\",\"object\":\"XNet\",\"key\":\"edges[nodeA=Nope]\",\"remove\":true}]"));
            StringAssert.Contains("1 of 2 operation(s) failed", bad.Message);
            StringAssert.Contains("nodeA=Nope", bad.Message);
            Assert.AreEqual(5, net.edges.Count, "a failed list changes nothing");
            var ok = J(SimuLeanCommands.Apply("[{\"op\":\"set\",\"object\":\"XNet\",\"key\":\"edges[nodeB=C.*]\",\"remove\":true}]", detail: "full"));
            Assert.AreEqual(0, ((JArray)ok["errors"]).Count, ok.ToString());
            CollectionAssert.AreEqual(new[] { "S0-S1", "S1-T" }, Tracks(net));
        }

        [Test]
        public void RemovingATransportNodeRemovesItsTracks()
        {
            // its tracks were left with an end set to none
            var net = NetworkWithADeadEndChain();
            var a = J(SimuLeanEditCommands.Remove("C.1"));
            Assert.AreEqual(3, net.edges.Count, a.ToString());
            Assert.IsTrue(net.edges.All(e => e.nodeA != null && e.nodeB != null), "no track to nowhere");
            StringAssert.Contains("C.2 – C.1", a["referencesCleared"].ToString(), "the tracks removed are listed");
            UnityEditor.Undo.PerformUndo();
            Assert.AreEqual(5, net.edges.Count, "undo puts the node and its tracks back");
            Assert.IsTrue(net.edges.All(e => e.nodeA != null && e.nodeB != null));
        }

        [Test, RequiresPack(SimuLeanPacks.Healthcare)]
        public void InvokeListsAndRunsTheActionsOfAnObject()
        {
            SimuLeanCommands.AddElement("Floor Zone", "Zone", 0, 0, 0, Root);
            var list = J(SimuLeanCommands.Invoke("Zone"));
            var actions = list["actions"].Select(x => (string)x["action"]).ToArray();
            CollectionAssert.Contains(actions, "Rebuild", "the actions marked for agents");
            Assert.IsNotEmpty((string)list["actions"].First(x => (string)x["action"] == "Rebuild")["description"]);
            var ran = J(SimuLeanCommands.Invoke("Zone", "rebuild"));
            Assert.IsTrue((bool)ran["ran"]);
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Invoke("Zone", "Explode"));
            StringAssert.Contains("Rebuild", e.Message, "the actions it has");
            var viaApply = J(SimuLeanCommands.Apply(@"[{""op"": ""invoke"", ""object"": ""Zone"", ""action"": ""Rebuild""}]"));
            Assert.AreEqual(1, (int)viaApply["applied"], "invoke inside a list");
        }
    }
}
