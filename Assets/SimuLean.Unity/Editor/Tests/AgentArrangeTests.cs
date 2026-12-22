using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The layout by parameters: <c>simulean_move action=arrange</c> (a model laid out from its flow — stages along +X,
    /// branches in rows, aisles between footprints, teams in front of their stations, location nodes with their elements,
    /// kept objects left alone, a preview, one undo step) and the relative placement of <c>simulean_move</c> /
    /// <c>simulean_place_model</c> (near / side / gap / align, rows of copies). Each test builds its model in a scene of its
    /// own, far from the origin, on a floor of its own, and checks the result with <see cref="LayoutCheck"/>.
    /// </summary>
    public class AgentArrangeTests : SceneTestFixture
    {
        private const string Root = "ArrangeModel";
        protected override string RootName => Root;

        /// <summary>Away from whatever the scene open in the editor holds.</summary>
        private static readonly Vector3 Away = new Vector3(5000f, 0f, 5000f);

        private static JObject J(object answer) => (JObject)answer;
        private static string F(float v) => v.ToString(CultureInfo.InvariantCulture);
        private static string AwayOrigin => $"{F(Away.x)},{F(Away.z)}";
        private static GameObject Go(string name) => GameObject.Find(name);

        private static string Add(string type, string name, float dx, float dz = 0f, string parent = Root)
            => $@"{{""op"": ""add"", ""type"": ""{type}"", ""name"": ""{name}"", ""x"": {F(Away.x + dx)}, ""z"": {F(Away.z + dz)}, ""parent"": ""{parent}""}}";

        private static string Connect(string from, string to) => $@"{{""op"": ""connect"", ""from"": ""{from}"", ""to"": ""{to}""}}";

        private static void Build(params string[] ops) => SimuLeanCommands.Apply("[" + string.Join(",", ops) + "]");

        /// <summary>An arrangement from <paramref name="origin"/> (null = <see cref="Away"/>; "" = none given: where the main row starts now).</summary>
        private static JObject Arrange(string origin = null, string style = "", string keep = "", string objects = "", bool preview = false, bool rotate = false,
                                       string detail = "")
            => J(SimuLeanEditCommands.Move(action: "arrange", origin: origin ?? AwayOrigin, style: style, keep: keep, objects: objects,
                                           preview: preview, rotate: rotate, detail: detail));

        private static void Crew(string name, string serves, float dx = 30f, float dz = 30f)
        {
            SimuLeanCommands.AddTeam(name, 2, "", Away.x + dx, 0f, Away.z + dz, Root, "operator");
            SimuLeanCommands.Set(serves, "processBy.team", name);
        }

        private GameObject Group(string name)
        {
            var g = new GameObject(name);
            g.transform.SetParent(Test.Root.transform, false);
            return g;
        }

        /// <summary>Source → Queue → Server → Sink, scattered on the floor (not in a line, not in order).</summary>
        private static void ScatteredLine(string p)
            => Build(Add("UnitySource", p + "Src", 10, 7), Add("UnityQueue", p + "Buf", -6, 3), Add("UnityMultiServer", p + "Srv", 4, -9),
                     Add("UnitySink", p + "Sink", -12, -4), Connect(p + "Src", p + "Buf"), Connect(p + "Buf", p + "Srv"), Connect(p + "Srv", p + "Sink"));

        private void Floor()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Test Floor";
            floor.transform.SetParent(Test.Root.transform, false);
            floor.transform.position = Away;
            floor.transform.localScale = new Vector3(20f, 1f, 20f);
            floor.AddComponent<SimuLeanFloor>();
        }

        // an element drawn as one box of its own (its footprint is the box, in its frame)
        private GameObject Body<T>(string name, Vector3 at, Vector3 size, float rotY = 0f) where T : SElement
        {
            var element = Test.Make<T>(name).gameObject;
            element.transform.position = at;
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name + " body";
            box.transform.SetParent(element.transform, false);
            box.transform.position = at + Vector3.up * (size.y * 0.5f);
            box.transform.localScale = size;
            element.transform.rotation = Quaternion.Euler(0f, rotY, 0f);
            return element;
        }

        private static ModelLayout.Footprint Plan(string name) => LayoutArrange.PlanOf(Go(name)).Value;

        private static (Vector2 min, Vector2 max) Rect(string name)
        {
            var p = Plan(name);
            var (x0, x1) = p.Along(Vector2.right);
            var (z0, z1) = p.Along(Vector2.up);
            return (new Vector2(x0, z0), new Vector2(x1, z1));
        }

        // the clear distance between two footprints (the larger of the gaps along X and Z; negative: they overlap)
        private static float Clear(string a, string b)
        {
            var (ra, rb) = (Rect(a), Rect(b));
            return Mathf.Max(Mathf.Max(ra.min.x - rb.max.x, rb.min.x - ra.max.x), Mathf.Max(ra.min.y - rb.max.y, rb.min.y - ra.max.y));
        }

        private static List<LayoutCheck.Problem> Problems(params LayoutCheck.ProblemKind[] kinds)
            => LayoutCheck.Check(LayoutCheck.Of(Go(Root))).Where(p => kinds.Contains(p.Kind)).ToList();

        private static readonly LayoutCheck.ProblemKind[] Bad =
            { LayoutCheck.ProblemKind.Overlap, LayoutCheck.ProblemKind.ReversedFlow, LayoutCheck.ProblemKind.NarrowGap, LayoutCheck.ProblemKind.CrossingConnection };

        private static Dictionary<string, Vector3> Places(params string[] names) => names.ToDictionary(n => n, n => Go(n).transform.position);

        // ── arrange ──────────────────────────────────────────────────────────

        [Test]
        public void ALineOfFourStationsIsLaidAlongXWithAisleGapsAndNoOverlaps()
        {
            Floor();
            ScatteredLine("L");
            var answer = Arrange();
            var names = new[] { "LSrc", "LBuf", "LSrv", "LSink" };
            Assert.AreEqual(Away.x, Rect("LSrc").min.x, 0.01f, "the line starts at the origin: " + answer);
            for (int i = 0; i < names.Length; i++)
            {
                Assert.AreEqual(Away.z, Plan(names[i]).Center.y, 0.01f, $"{names[i]} on the line's axis");
                if (i > 0) Assert.AreEqual(LayoutCheck.DefaultAisle, Rect(names[i]).min.x - Rect(names[i - 1]).max.x, 0.01f, $"an aisle before {names[i]}");
            }
            var problems = Problems(Bad);
            Assert.IsEmpty(problems, string.Join(" | ", problems));
            var moves = answer["moves"].Select(m => (string)m).ToList();
            Assert.AreEqual(4, moves.Count, answer.ToString());
            StringAssert.StartsWith("LSrc: 5010, 5007 → ", moves[0], "one compact row per object: name, from → to");
            StringAssert.StartsWith("4 objects moved (4 elements) — a line along +X from (5000, 5000), 4 stages", (string)answer["arranged"]);
            StringAssert.EndsWith("no problems left.", (string)answer["arranged"]);
            Assert.IsNull(answer["problems"], "nothing when there is none");

            var again = Arrange();
            Assert.IsEmpty(again["moves"], "arranged twice: nothing moves the second time");
        }

        [Test]
        public void ABranchAndAMergeAreLaidInTwoRowsWithTheMergeBetweenThem()
        {
            Floor();
            Build(Add("UnitySource", "BSrc", 0), Add("UnityMultiServer", "BUp", 3, 8), Add("UnityMultiServer", "BDown", 9, -5), Add("UnitySink", "BSink", 20),
                  Connect("BSrc", "BUp"), Connect("BSrc", "BDown"), Connect("BUp", "BSink"), Connect("BDown", "BSink"));
            Arrange();
            Assert.AreEqual(Plan("BUp").Center.x, Plan("BDown").Center.x, 0.01f, "the two branches in one column");
            Assert.Less(Plan("BUp").Center.y, Plan("BDown").Center.y, "the first output in front (−Z)");
            Assert.AreEqual(LayoutCheck.DefaultAisle, Rect("BDown").min.y - Rect("BUp").max.y, 0.01f, "an aisle between the rows");
            float middle = (Plan("BUp").Center.y + Plan("BDown").Center.y) * 0.5f;
            Assert.AreEqual(middle, Plan("BSrc").Center.y, 0.01f, "the split between its branches");
            Assert.AreEqual(middle, Plan("BSink").Center.y, 0.01f, "the merge between its branches");
            Assert.Greater(Plan("BSink").Center.x, Plan("BUp").Center.x);
            var problems = Problems(Bad);
            Assert.IsEmpty(problems, string.Join(" | ", problems));
        }

        [Test]
        public void AKeptObjectStaysAndTheOthersAreArrangedAroundIt()
        {
            Floor();
            ScatteredLine("K");
            var press = Go("KSrv").transform.position = Away + new Vector3(4f, 0f, 0f);   // where the line would go
            var answer = Arrange(keep: "KSrv");
            Assert.AreEqual(press, Go("KSrv").transform.position, "kept");
            Assert.IsFalse(answer["moves"].Any(m => ((string)m).StartsWith("KSrv")), answer.ToString());
            foreach (var other in new[] { "KSrc", "KBuf", "KSink" })
                Assert.GreaterOrEqual(Clear(other, "KSrv"), LayoutCheck.DefaultAisle - 0.01f, $"{other} an aisle clear of the kept server: " + answer);
            Assert.IsEmpty(Problems(LayoutCheck.ProblemKind.Overlap));
            StringAssert.Contains("1 kept", (string)answer["arranged"]);
        }

        [Test]
        public void APreviewAnswersTheMovesAndChangesNothing()
        {
            Floor();
            ScatteredLine("P");
            var names = new[] { "PSrc", "PBuf", "PSrv", "PSink" };
            var before = Places(names);
            var answer = Arrange(preview: true);
            foreach (var n in names) Assert.AreEqual(before[n], Go(n).transform.position, $"{n} where it was");
            Assert.AreEqual(4, answer["moves"].Count(), answer.ToString());
            StringAssert.StartsWith("Preview, nothing changed: 4 objects would move", (string)answer["arranged"]);
            var done = Arrange();
            CollectionAssert.AreEqual(answer["moves"].Select(m => (string)m).ToList(), done["moves"].Select(m => (string)m).ToList(), "the preview is what happens");
        }

        [Test]
        public void OneUndoPutsEverythingBack()
        {
            Floor();
            ScatteredLine("U");
            SimuLeanCommands.AddTeam("UCrew", 2, "", Away.x + 30f, 0f, Away.z + 30f, Root, "operator");
            SimuLeanCommands.Set("USrv", "processBy.team", "UCrew");
            var names = new[] { "USrc", "UBuf", "USrv", "USink", "UCrew" };
            var before = Places(names);
            var answer = Arrange();
            Assert.AreEqual(5, answer["moves"].Count(), answer.ToString());
            Undo.PerformUndo();
            foreach (var n in names) Assert.AreEqual(before[n], Go(n).transform.position, $"{n} back in one undo step");
        }

        [Test]
        public void ATeamStandsInFrontOfTheStationItServes()
        {
            Floor();
            ScatteredLine("T");
            SimuLeanCommands.AddTeam("TCrew", 2, "", Away.x + 30f, 0f, Away.z + 30f, Root, "operator");
            SimuLeanCommands.Set("TSrv", "processBy.team", "TCrew");
            var answer = Arrange();
            var team = Rect("TCrew");
            var srv = Rect("TSrv");
            Assert.AreEqual((srv.min.x + srv.max.x) * 0.5f, (team.min.x + team.max.x) * 0.5f, 0.05f, "centred on its station: " + answer);
            Assert.LessOrEqual(team.max.y, srv.min.y - LayoutCheck.DefaultAisle + 0.01f, "in front of it (−Z, where the fronts face), an aisle away");
            Assert.Greater(team.max.y, srv.min.y - LayoutCheck.DefaultAisle - 3f, "beside it, not across the hall");
            Assert.IsTrue(answer["moves"].Any(m => ((string)m).StartsWith("TCrew (team): ")), answer.ToString());
            Assert.IsTrue(answer["warnings"].Any(w => ((string)w).StartsWith("travel distances changed") && ((string)w).Contains("Straight / Grid team")),
                          "a Straight team walks to the moved stations: " + answer);
            Assert.IsEmpty(Problems(LayoutCheck.ProblemKind.Overlap), "the members stand clear of the stations");
        }

        [Test]
        public void ALocationNodeMovesWithItsElementAndTheNetworkLeftBehindIsNamed()
        {
            Floor();
            ScatteredLine("N");
            Build(@"{""op"": ""add"", ""type"": ""Transport Network"", ""name"": ""NNet"", ""parent"": """ + Root + @"""}",
                  Add("Transport Node", "NAtSrv", 4, -12).Replace(Root, "NNet"), Add("Transport Node", "NCorner", 30, -12).Replace(Root, "NNet"),
                  Connect("NAtSrv", "NCorner"));
            Go("NSrv").GetComponent<SElement>().location = Go("NAtSrv").GetComponent<UnityTransportNode>();
            var srv = Go("NSrv").transform.position;
            var node = Go("NAtSrv").transform.position;
            var answer = Arrange();
            var moved = Go("NSrv").transform.position - srv;
            Assert.Greater(moved.magnitude, 1f, "the server moved");
            Assert.AreEqual(node + moved, Go("NAtSrv").transform.position, "its location node by the same distance: " + answer);
            Assert.IsTrue(answer["moves"].Any(m => ((string)m).StartsWith("NAtSrv (node): ")), answer.ToString());
            Assert.IsTrue(answer["notes"].Any(n => ((string)n).Contains("'NNet' needs re-laying") && ((string)n).Contains("'NCorner'")), answer.ToString());
            Assert.IsTrue(answer["warnings"].Any(w => ((string)w).Contains("NAtSrv <-> NCorner")), "the track's length changed: " + answer);
        }

        [Test]
        public void AUFoldsTheLineBackBehindItselfAtHalfItsStages()
        {
            Floor();
            ScatteredLine("V");
            var answer = Arrange(style: "u", rotate: true);
            Assert.AreEqual(Plan("VSrc").Center.x, Plan("VSink").Center.x, 0.01f, "the last stage under the first: " + answer);
            Assert.AreEqual(Plan("VBuf").Center.x, Plan("VSrv").Center.x, 0.01f, "the fold");
            Assert.GreaterOrEqual(Rect("VSrv").min.y - Rect("VBuf").max.y, LayoutCheck.DefaultAisle - 0.01f, "the return leg behind (+Z), an aisle away");
            Assert.AreEqual(180f, Mathf.Repeat(Go("VSink").transform.eulerAngles.y, 360f), 0.1f, "the return leg turned to its flow");
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, Go("VSrc").transform.eulerAngles.y), 0.1f);
            Assert.IsNull(answer["problems"], "the return leg's flow against +X is meant: " + answer);
            Assert.IsTrue(answer["notes"].Any(n => ((string)n).Contains("return leg")), answer.ToString());
            Assert.IsEmpty(Problems(LayoutCheck.ProblemKind.Overlap));
        }

        [Test]
        public void TheArrangementArgumentsAreCheckedTogether()
        {
            Floor();
            ScatteredLine("E");
            StringAssert.Contains("takes no object", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("ESrv", action: "arrange")).Message);
            StringAssert.Contains("is not line, u or grid", Assert.Throws<ArgumentException>(() => Arrange(style: "zigzag")).Message);
            StringAssert.Contains("taken with action=arrange only", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("ESrv", "1", "2", keep: "ESrc")).Message);
            StringAssert.Contains("is not 'x,z'", Assert.Throws<ArgumentException>(() => Arrange(origin: "1;2")).Message);
            StringAssert.Contains("keep: No object 'Nobody'", Assert.Throws<ArgumentException>(() => Arrange(keep: "Nobody")).Message);
            StringAssert.Contains("is not arrange", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move(action: "tidy")).Message);
        }

        [Test]
        public void APreviewLeavesACleanSceneCleanAndItsObjectsWhereTheyWere()
        {
            Floor();
            ScatteredLine("C");
            Crew("CCrew", "CSrv");
            var lane = Go("CBuf").transform;
            lane.SetParent(Group("CLane").transform, true);   // under a turned parent: its local place must not drift
            lane.parent.SetPositionAndRotation(Away + new Vector3(3f, 0f, 1f), Quaternion.Euler(0f, 37f, 0f));
            var names = new[] { "CSrc", "CBuf", "CSrv", "CSink", "CCrew" };
            var local = names.ToDictionary(nm => nm, nm => (Go(nm).transform.localPosition, Go(nm).transform.localRotation));
            LayoutCheck.Of(Go(Root));   // the team's preview built first
            // a clean scene without saving one (a saved test scene, deleted while open, crashes the undo revert of the tear-down)
            var clear = typeof(UnityEditor.SceneManagement.EditorSceneManager).GetMethod("ClearSceneDirtiness",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            Assert.IsNotNull(clear, "the editor's scene-dirtiness reset");
            clear.Invoke(null, new object[] { Test.Scene });
            Assert.IsFalse(Test.Scene.isDirty, "clean to start with");

            var answer = Arrange(preview: true);
            Assert.AreEqual(5, (int)answer["moved"], answer.ToString());
            Assert.IsFalse(Test.Scene.isDirty, "a preview touches nothing: " + answer);
            foreach (var nm in names)
            {
                Assert.AreEqual(local[nm].Item1, Go(nm).transform.localPosition, $"{nm}'s local place");
                Assert.AreEqual(local[nm].Item2, Go(nm).transform.localRotation, $"{nm}'s local turn");
            }
            var done = Arrange();
            CollectionAssert.AreEqual(answer["moves"].Select(m => (string)m).ToList(), done["moves"].Select(m => (string)m).ToList(), "the preview is what happens");
            CollectionAssert.AreEqual(answer["problems"]?.Select(m => (string)m).ToList() ?? new List<string>(),
                                      done["problems"]?.Select(m => (string)m).ToList() ?? new List<string>(), "and the problems it plans are those left");
            Assert.IsTrue(Test.Scene.isDirty, "an arrangement changes the scene");
        }

        [Test]
        public void ArrangingTwiceWithoutAnOriginMovesNothingTheSecondTime()
        {
            Floor();
            ScatteredLine("I");
            Crew("ICrew", "ISrv");
            Assert.Greater((int)Arrange(origin: "")["moved"], 0);
            var again = Arrange(origin: "");
            Assert.AreEqual(0, (int)again["moved"], "a line with a team: " + again);

            var u = Arrange(origin: "", style: "u", rotate: true);
            Assert.Greater((int)u["moved"], 0, "the U moves the line: " + u);
            var uAgain = Arrange(origin: "", style: "u", rotate: true);
            Assert.AreEqual(0, (int)uAgain["moved"], "a U: " + uAgain);
        }

        [Test]
        public void TeamsStandOnTheOpenSideOfTheirLegNeverBetweenLegs()
        {
            Floor();
            // Source → Cut → Weld → Sink: in a U, Cut on the main row and Weld on the return leg
            Build(Add("UnitySource", "WSrc", 10, 7), Add("UnityMultiServer", "WCut", -6, 3), Add("UnityMultiServer", "WWeld", 4, -9),
                  Add("UnitySink", "WSink", -12, -4), Connect("WSrc", "WCut"), Connect("WCut", "WWeld"), Connect("WWeld", "WSink"));
            Crew("WFront", "WCut");
            Crew("WBack", "WWeld", 40f, 40f);
            var answer = Arrange(style: "u");
            float leg0 = Mathf.Max(Rect("WSrc").max.y, Rect("WCut").max.y), leg1 = Mathf.Min(Rect("WWeld").min.y, Rect("WSink").min.y);
            Assert.LessOrEqual(Rect("WFront").max.y, Rect("WCut").min.y - LayoutCheck.DefaultAisle + 0.01f, "the main row's team in front (−Z): " + answer);
            Assert.GreaterOrEqual(Rect("WBack").min.y, Rect("WWeld").max.y + LayoutCheck.DefaultAisle - 0.01f, "the return leg's team on its outer side (+Z): " + answer);
            foreach (var t in new[] { "WFront", "WBack" })
                Assert.IsFalse(Rect(t).max.y > leg0 && Rect(t).min.y < leg1, $"{t} not in the aisle between the legs");

            // a grid's later band (Weld, Sink): its team in a lane of its own in front of the band, an aisle clear of the band before
            var grid = Arrange(style: "grid");
            Assert.LessOrEqual(Rect("WBack").max.y, Rect("WWeld").min.y - LayoutCheck.DefaultAisle + 0.01f, "in front of its station: " + grid);
            foreach (var e in new[] { "WSrc", "WCut", "WFront" })
                Assert.GreaterOrEqual(Clear("WBack", e), LayoutCheck.DefaultAisle - 0.01f, $"an aisle clear of the first band's '{e}': " + grid);
            Assert.IsEmpty(Problems(LayoutCheck.ProblemKind.Overlap));
        }

        [Test]
        public void APartIsArrangedWithoutTheRestSettingItsExtent()
        {
            Floor();
            Group("PartA");
            Group("PartB");
            Build(Add("UnitySource", "ASrc", 0, 0, "PartA"), Add("UnitySink", "ASink", 8, 3, "PartA"), Add("List", "AList", 2, 2, "PartA"),
                  Connect("ASrc", "ASink"), Add("UnitySink", "BFar", 0, 60, "PartB"));
            var far = Go("BFar").transform.position;
            var answer = Arrange(objects: "PartA");
            Assert.AreEqual(far, Go("BFar").transform.position, "outside the part: not moved");
            float back = Mathf.Max(Rect("ASrc").max.y, Rect("ASink").max.y);
            Assert.AreEqual(back + LayoutArrange.ToolDistance, Go("AList").transform.position.z, 0.01f, "the list behind the part, not behind the far element: " + answer);
        }

        [Test]
        public void KeptNodesTeamsAndSharedLocationsStay()
        {
            Floor();
            ScatteredLine("S");
            Build(@"{""op"": ""add"", ""type"": ""Transport Network"", ""name"": ""SNet"", ""parent"": """ + Root + @"""}",
                  Add("Transport Node", "SAtSrv", 4, -12, "SNet"), Add("Transport Node", "SShared", -6, -12, "SNet"));
            Go("SSrv").GetComponent<SElement>().location = Go("SAtSrv").GetComponent<UnityTransportNode>();
            Go("SBuf").GetComponent<SElement>().location = Go("SShared").GetComponent<UnityTransportNode>();
            Go("SSink").GetComponent<SElement>().location = Go("SShared").GetComponent<UnityTransportNode>();
            // a kept team standing where the line would go
            SimuLeanCommands.AddTeam("SKept", 2, "", Away.x + 4f, 0f, Away.z, Root, "operator");
            var nodes = Places("SAtSrv", "SShared");
            var team = Go("SKept").transform.position;
            var answer = Arrange(keep: "SAtSrv;SSink;SKept");
            Assert.AreEqual(nodes["SAtSrv"], Go("SAtSrv").transform.position, "a kept node stays: " + answer);
            Assert.AreEqual(nodes["SShared"], Go("SShared").transform.position, "a node shared with a kept element stays");
            Assert.AreEqual(team, Go("SKept").transform.position, "a kept team stays");
            var notes = answer["notes"].Select(x => (string)x).ToList();
            Assert.IsTrue(notes.Any(x => x.Contains("'SShared'") && x.Contains("'SSink'")), "the shared node is named, with what holds it: " + answer);
            Assert.IsTrue(notes.Any(x => x.Contains("'SAtSrv'") && x.Contains("keep=")), answer.ToString());
            foreach (var e in new[] { "SSrc", "SBuf", "SSrv" })
                Assert.GreaterOrEqual(Clear(e, "SKept"), LayoutCheck.DefaultAisle - 0.01f, $"'{e}' an aisle clear of the kept team");
        }

        [Test]
        public void ALongArrangementAnswersTheCountAndTheFirstRows()
        {
            Floor();
            Build(Enumerable.Range(0, 25).Select(k => Add("UnitySink", $"Z{k:00}", (k % 5) * 3f, (k / 5) * 3f)).ToArray());
            var answer = Arrange();
            Assert.AreEqual(25, (int)answer["moved"]);
            var rows = answer["moves"].Select(m => (string)m).ToList();
            Assert.AreEqual(LayoutArrange.MaxRows + 1, rows.Count, answer.ToString());
            StringAssert.StartsWith("… and 5 more (simulean_move action=arrange detail=full", rows.Last());
            var all = Arrange(origin: $"{F(Away.x + 1f)},{F(Away.z)}", detail: "full");
            Assert.AreEqual(25, all["moves"].Count(), "detail=full: every row");
        }

        [Test]
        public void ApplyMovesAnObjectBesideAnotherWithoutCoordinates()
        {
            Floor();
            Body<UnitySink>("Desk", Away, new Vector3(4f, 1f, 2f));
            Body<UnitySink>("Cart", Away + new Vector3(20f, 0f, 20f), Vector3.one);
            var answer = J(SimuLeanCommands.Apply(@"[{""op"": ""move"", ""object"": ""Cart"", ""near"": ""Desk"", ""side"": ""back""}]", detail: "full"));
            Assert.AreEqual(Away.z + 1f + LayoutArrange.DefaultGap + 0.5f, Plan("Cart").Center.y, 0.01f, "an aisle behind the desk by default: " + answer);
            Assert.AreEqual(Away.x, Plan("Cart").Center.x, 0.01f);
            StringAssert.Contains("behind 'Desk'", (string)answer["results"][0]["near"]);
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(@"[{""op"": ""move"", ""object"": ""Cart"", ""near"": ""Desk"", ""side"": ""back"", ""x"": 1}]"));
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(@"[{""op"": ""move"", ""object"": ""Cart"", ""side"": ""back"", ""x"": 1, ""z"": 2}]"));
        }

        // ── relative placement ───────────────────────────────────────────────

        [Test]
        public void AnObjectIsPlacedOnEachSideOfAnotherInItsOwnFrame()
        {
            Floor();
            Body<UnitySink>("Desk", Away, new Vector3(4f, 1f, 2f));
            Body<UnitySink>("Cart", Away + new Vector3(20f, 0f, 20f), Vector3.one);
            void Check(string side, string align, float rotY, Vector2 expected)
            {
                Go("Desk").transform.rotation = Quaternion.Euler(0f, rotY, 0f);
                var answer = J(SimuLeanEditCommands.Move("Cart", near: "Desk", side: side, gap: "0.5", align: align));
                var c = Plan("Cart").Center;
                Assert.AreEqual(Away.x + expected.x, c.x, 0.01f, $"{side} {align} at {rotY}°: {answer}");
                Assert.AreEqual(Away.z + expected.y, c.y, 0.01f, $"{side} {align} at {rotY}°: {answer}");
                StringAssert.StartsWith("0.5 m ", (string)answer["near"]);
            }
            Check("front", "", 0f, new Vector2(0f, -2f));          // the desk's −Z: half its depth 1 + gap 0.5 + half the cart 0.5
            Check("back", "", 0f, new Vector2(0f, 2f));
            Check("upstream", "", 0f, new Vector2(-3f, 0f));
            Check("left", "", 0f, new Vector2(-3f, 0f));
            Check("downstream", "", 0f, new Vector2(3f, 0f));
            Check("right", "", 0f, new Vector2(3f, 0f));
            Check("front", "upstream", 0f, new Vector2(-1.5f, -2f));  // flush with the desk's upstream end
            Check("downstream", "back", 0f, new Vector2(3f, 0.5f));   // flush with the desk's back
            // the desk turned 90°: its own −Z (its front) faces the world's −X, its own +X (downstream) the world's −Z
            Check("front", "", 90f, new Vector2(-2f, 0f));
            Check("downstream", "", 90f, new Vector2(0f, -3f));

            var narrow = J(SimuLeanEditCommands.Move("Cart", near: "Desk", side: "front", gap: "0.2"));
            Assert.IsTrue(narrow["problems"].Any(p => ((string)p).Contains("narrower than an aisle")), "the problems naming it: " + narrow);
        }

        [Test]
        public void TheRelativePlacementArgumentsAreCheckedTogether()
        {
            Floor();
            Body<UnitySink>("Desk", Away, new Vector3(4f, 1f, 2f));
            Body<UnitySink>("Cart", Away + new Vector3(20f, 0f, 20f), Vector3.one);
            StringAssert.Contains("needs side=", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("Cart", near: "Desk")).Message);
            StringAssert.Contains("not both", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("Cart", "1", "2", near: "Desk", side: "front")).Message);
            StringAssert.Contains("give near=", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("Cart", "1", "2", side: "front")).Message);
            StringAssert.Contains("align=center, upstream or downstream",
                                  Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("Cart", near: "Desk", side: "front", align: "back")).Message);
            StringAssert.Contains("align=center, front or back",
                                  Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("Cart", near: "Desk", side: "left", align: "downstream")).Message);
            StringAssert.Contains("is not front, back", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("Cart", near: "Desk", side: "above")).Message);
            StringAssert.Contains("is the object moved itself", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("Cart", near: "Cart", side: "front")).Message);
            StringAssert.Contains("Give x and z", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Move("Cart", "1")).Message);
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel("HospitalBed", count: 0));
            StringAssert.Contains("give count=", Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel("HospitalBed", step: "2")).Message);
            StringAssert.Contains("not both", Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel("HospitalBed", x: 3f, near: "Desk", side: "back")).Message);
            StringAssert.Contains("give near=", Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel("HospitalBed", gap: "1")).Message);
            Assert.IsFalse(Test.Scene.GetRootGameObjects().Any(g => g.name == "Decor"), "a refused placement places nothing");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void CountAndStepPlaceARowOfCopiesAlongTheSideInOneUndoStep()
        {
            Floor();
            Body<UnitySink>("Desk", Away, new Vector3(6f, 1f, 2f));
            var answer = J(SimuLeanCommands.PlaceModel("HospitalBed", "Bed", near: "Desk", side: "back", gap: "0.5", count: 3));
            var beds = new[] { "Bed 1", "Bed 2", "Bed 3" };
            Assert.AreEqual(3, answer["placed"].Count(), answer.ToString());
            var desk = Plan("Desk");
            float size = 2f * (Plan("Bed 1").Along(desk.AxisX).max - Plan("Bed 1").Along(desk.AxisX).min) * 0.5f;
            var along = beds.Select(b => Vector2.Dot(Plan(b).Center - desk.Center, desk.AxisX)).ToList();
            Assert.AreEqual(size, along[1] - along[0], 0.01f, "side by side: " + answer);
            Assert.AreEqual(size, along[2] - along[1], 0.01f);
            Assert.AreEqual(0f, along[1], 0.01f, "the row centred on the desk");
            foreach (var b in beds)
            {
                var (n0, _) = Plan(b).Along(desk.AxisZ);
                Assert.AreEqual(Vector2.Dot(desk.Center, desk.AxisZ) + 1f + 0.5f, n0, 0.01f, $"{b} 0.5 m behind the desk");
            }
            Undo.PerformUndo();
            foreach (var b in beds) Assert.IsNull(Go(b), "the row is one undo step");

            // a turned desk, a given step: the row turns with it
            Go("Desk").transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            SimuLeanCommands.PlaceModel("HospitalBed", "Rail", near: "Desk", side: "front", align: "upstream", count: 2, step: "2.5");
            desk = Plan("Desk");
            var rails = new[] { "Rail 1", "Rail 2" }.Select(r => Vector2.Dot(Plan(r).Center - desk.Center, desk.AxisX)).ToList();
            Assert.AreEqual(2.5f, rails[1] - rails[0], 0.01f, "step= apart along the desk's own X");
            Assert.AreEqual(-desk.Half.x, Plan("Rail 1").Along(desk.AxisX).min - Vector2.Dot(desk.Center, desk.AxisX), 0.01f, "from its upstream end");
            Assert.AreEqual(Vector2.Dot(desk.Center, desk.AxisZ) - desk.Half.y - LayoutArrange.DefaultGap, Plan("Rail 1").Along(desk.AxisZ).max, 0.01f,
                            "an aisle in front of it by default, as simulean_move");
            Assert.AreEqual(90f, Mathf.Repeat(Go("Rail 1").transform.eulerAngles.y, 360f), 0.5f, "turned with the desk");
        }
    }
}
