using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// <c>simulean_model section=layout</c> and the checks behind it (<see cref="LayoutCheck"/>): the rows, the problems
    /// (overlaps of turned footprints, flow against +X, a connection through an element, floating objects, objects off the
    /// floor), the answer's shape and its pages. Each test builds its model in a scene of its own, far from the origin, on
    /// a floor of its own.
    /// </summary>
    public class AgentLayoutTests : SceneTestFixture
    {
        private const string Root = "LayoutModel";
        protected override string RootName => Root;

        /// <summary>Away from whatever the scene open in the editor holds.</summary>
        private static readonly Vector3 Away = new Vector3(5000f, 0f, 5000f);

        private static JObject J(object answer) => (JObject)answer;
        private static string[] Strings(JToken t) => t == null ? new string[0] : t.Select(x => (string)x).ToArray();

        private static JObject Layout(string objects = "", string fields = "", string problems = "", float aisle = 1f,
                                      string detail = "compact", int offset = 0)
            => J(SimuLeanCommands.Model("", true, Root, "layout", detail, offset, objects, fields, problems, aisle));

        private static string F(float v) => v.ToString(CultureInfo.InvariantCulture);

        // an element of a type at Away + (dx, dz), under the root
        private static string Add(string type, string name, float dx, float dz = 0f)
            => $@"{{""op"": ""add"", ""type"": ""{type}"", ""name"": ""{name}"", ""x"": {F(Away.x + dx)}, ""z"": {F(Away.z + dz)}, ""parent"": ""{Root}""}}";

        private static string Connect(string from, string to) => $@"{{""op"": ""connect"", ""from"": ""{from}"", ""to"": ""{to}""}}";

        private static void Build(params string[] ops) => SimuLeanCommands.Apply("[" + string.Join(",", ops) + "]");

        /// <summary>A line Source → Queue → Server → Sink along +X, 6 m apart.</summary>
        private static void Line(string p)
            => Build(Add("UnitySource", p + "Src", 0), Add("UnityQueue", p + "Buf", 6), Add("UnityMultiServer", p + "Srv", 12),
                     Add("UnitySink", p + "Sink", 18), Connect(p + "Src", p + "Buf"), Connect(p + "Buf", p + "Srv"), Connect(p + "Srv", p + "Sink"));

        /// <summary>A 200 × 200 m floor at <paramref name="height"/> under the test's objects (the test scene may have one at
        /// the origin). Under the root, as the decoration boxes: the floors and the decoration are the scene's, whatever their
        /// parent.</summary>
        private GameObject Floor(Vector3? at = null, float size = 200f)
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Test Floor";
            floor.transform.SetParent(Test.Root.transform, false);   // closed with the test's scene
            floor.transform.position = at ?? Away;
            floor.transform.localScale = new Vector3(size / 10f, 1f, size / 10f);
            floor.AddComponent<SimuLeanFloor>();
            return floor;
        }

        private GameObject Box(string name, Vector3 at, Vector3 size, Transform parent = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent != null ? parent : Test.Root.transform, false);
            go.transform.position = at;
            go.transform.localScale = size;
            return go;
        }

        // an element drawn as one box of its own (its footprint is the box, in its frame)
        private GameObject Body<T>(string name, Vector3 at, Vector3 size, float rotY = 0f) where T : SElement
        {
            var element = Test.Make<T>(name).gameObject;
            element.transform.position = at;
            Box(name + " body", at + Vector3.up * (size.y * 0.5f), size, element.transform);
            element.transform.rotation = Quaternion.Euler(0f, rotY, 0f);
            return element;
        }

        private static List<LayoutCheck.Problem> Problems(LayoutCheck.ProblemKind kind)
            => LayoutCheck.Check(LayoutCheck.Of(GameObject.Find(Root))).Where(p => p.Kind == kind).ToList();

        // ── rows ─────────────────────────────────────────────────────────────

        [Test]
        public void EachObjectIsARowWithItsPlaceFootprintAndStage()
        {
            Floor();
            Line("R");
            var answer = Layout(fields: "all");
            var rows = answer["objects"].ToList();
            CollectionAssert.AreEqual(new[] { "RSrc", "RBuf", "RSrv", "RSink" }, rows.Select(r => (string)r["name"]).ToArray(), answer.ToString());
            var srv = rows.First(r => (string)r["name"] == "RSrv");
            Assert.AreEqual("MultiServer", (string)srv["type"]);
            Assert.AreEqual(Away.x + 12f, (float)srv["at"][0], 0.005f);
            Assert.AreEqual(Away.z, (float)srv["at"][1], 0.005f);
            Assert.IsNull(srv["rotY"], "no turn: left out");
            Assert.IsNull(srv["y"], "on the ground: left out");
            var plan = ModelLayout.FootprintOf(GameObject.Find("RSrv")).Value;
            Assert.AreEqual(plan.Half.x * 2f, (float)srv["footprint"][0], 0.006f, "the footprint is the element's own renderers");
            Assert.AreEqual(plan.Half.y * 2f, (float)srv["footprint"][1], 0.006f);
            Assert.AreEqual(plan.MaxY - plan.MinY, (float)srv["footprint"][2], 0.006f);
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, rows.Select(r => (int)r["stage"]).ToArray(), "the stages along the flow");
            StringAssert.StartsWith("4 elements", (string)answer["layout"]);
            StringAssert.Contains("the model spans", (string)answer["layout"]);
            StringAssert.EndsWith("no problems", (string)answer["layout"], answer.ToString());
            Assert.IsNull(answer["problems"], "nothing when there is none");

            GameObject.Find("RSrv").transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            var turned = Layout(objects: "RSrv")["objects"].Single();
            Assert.AreEqual(90f, (float)turned["rotY"], 0.05f, "a turn is given to 0.1°");
            Assert.AreEqual(plan.Half.x * 2f, (float)turned["footprint"][0], 0.006f, "the footprint is in the object's own frame: turning it keeps it");
        }

        [Test]
        public void AnObjectIsAskedForByItsPathToo()
        {
            Line("H");
            var rows = Layout(Root + "/HSrv;HBuf", "at")["objects"];
            CollectionAssert.AreEquivalent(new[] { "HSrv", "HBuf" }, rows.Select(r => (string)r["name"]).ToArray());
            var none = Assert.Throws<ArgumentException>(() => Layout("HSrw"));
            StringAssert.Contains("HSrv", none.Message, "a name that is not there: the nearest");
            Assert.Throws<ArgumentException>(() => Layout(Root + "/Nothing"));
        }

        [Test]
        public void AWallAskedForByItsNameSaysWhereItStartsAndEnds()
        {
            Line("K");
            var wall = new GameObject("KWall").AddComponent<UnityModularWall>();
            wall.transform.SetParent(Test.Root.transform, false);
            wall.transform.position = Away + new Vector3(0f, 0f, 12f);
            wall.length = 8f;
            wall.Rebuild();
            var row = Layout("KWall")["objects"].Single();
            Assert.AreEqual("Wall", (string)row["type"], row.ToString());
            Assert.AreEqual(Away.x, (float)row["at"][0], 0.02f, "its place is its start");
            Assert.AreEqual(8f, (float)row["footprint"][0], 0.5f, "its length along its own X");
            StringAssert.Contains("runs 8 m along its own +X, to [5008, 5012]", (string)row["runs"]);
            Assert.IsFalse(Layout("", "at")["objects"].Any(r => (string)r["name"] == "KWall"), "not asked for: the rows stay as they were");
        }

        [Test]
        public void TheDefaultAnswerIsTheSummaryAndTheProblemsAndSaysHowToGetTheRows()
        {
            Floor();
            Line("D");
            Build(Add("UnityMultiServer", "DSrv2", 12.3f));
            var answer = Layout();
            CollectionAssert.AreEquivalent(new[] { "layout", "problems", "errors", "warnings" }, answer.Properties().Select(p => p.Name).ToArray(), answer.ToString());
            StringAssert.Contains(SimuLeanCommands.LayoutRowsHint, (string)answer["layout"]);
            StringAssert.DoesNotContain("rows:", (string)Layout(fields: "at")["layout"], "said only when the rows are not given");
        }

        // ── problems ────────────────────────────────────────────────────────

        [Test]
        public void OverlappingElementsAreAnErrorNamingBoth()
        {
            Floor();
            Line("O");
            Build(Add("UnityMultiServer", "OSrv2", 12.3f));
            var overlaps = Problems(LayoutCheck.ProblemKind.Overlap);
            var p = overlaps.Single(x => x.Objects.Contains("OSrv") && x.Objects.Contains("OSrv2"));
            Assert.AreEqual(LayoutCheck.Severity.Error, p.Severity);
            Assert.Greater(p.Amount, 0.1f, "the overlap in metres");
            StringAssert.Contains("overlap on the floor by", p.Text);
            var answer = Layout(problems: "only");
            Assert.AreEqual(p.Text, (string)answer["problems"][0], "errors first: " + answer);
            Assert.IsTrue(ModelLayout.Overlaps(GameObject.Find(Root)).Any(o => o.StartsWith(p.Text.TrimEnd('.'))),
                          "simulean_validate and simulean_move report the same overlap");
        }

        [Test]
        public void ATurnedFootprintCoversItsOwnStripNotTheSquareAroundIt()
        {
            Floor();
            // a 10 m conveyor turned 45°: its box on the world's axes is a 7.4 m square, its strip 0.8 m wide
            Body<UnitySink>("Conveyor", Away, new Vector3(10f, 0.5f, 0.8f), 45f);
            Body<UnitySink>("Beside", Away + new Vector3(2.5f, 0f, 2.5f), Vector3.one);    // in the empty triangle beside it
            Body<UnitySink>("OnIt", Away + new Vector3(2f, 0f, -2f), Vector3.one);         // on its strip (its own +X runs to +x, −z)
            var overlaps = Problems(LayoutCheck.ProblemKind.Overlap);
            Assert.IsFalse(overlaps.Any(p => p.Objects.Contains("Beside")), "nothing overlaps in the triangle: " + string.Join(" | ", overlaps));
            Assert.IsTrue(overlaps.Any(p => p.Objects.Contains("OnIt") && p.Objects.Contains("Conveyor")), "on the strip it does: " + string.Join(" | ", overlaps));

            var row = Layout(objects: "Conveyor")["objects"].Single();
            Assert.AreEqual(45f, (float)row["rotY"], 0.05f);
            CollectionAssert.AreEqual(new[] { 10f, 0.8f, 0.5f }, row["footprint"].Select(v => (float)v).ToArray(),
                                      "length along its own X, depth along its own Z, height: " + row);
        }

        [Test]
        public void AForwardFlowStepGoingAgainstXIsFoundButALoopBackIsNot()
        {
            Floor();
            Line("B");
            Build(Add("UnitySink", "BBack", -8, 8), Connect("BSrv", "BBack"),   // forward in the flow, 20 m behind along X
                  Connect("BSrv", "BBuf"));                                   // a rework loop back to the buffer
            var reversed = Problems(LayoutCheck.ProblemKind.ReversedFlow);
            Assert.AreEqual(1, reversed.Count, string.Join(" | ", reversed));
            CollectionAssert.AreEqual(new[] { "BSrv", "BBack" }, reversed[0].Objects);
            Assert.AreEqual(LayoutCheck.Severity.Warning, reversed[0].Severity);
            StringAssert.Contains("runs against +X", reversed[0].Text);
        }

        [Test]
        public void AStationTwoLinesMergeIntoStandsAfterTheLongerOne()
        {
            Floor();
            Line("M");
            Build(Add("UnitySource", "MSrc2", 0, 10), Connect("MSrc2", "MSink"),   // a short second line into the sink
                  Connect("MSrv", "MBuf"));                                      // and a rework loop
            GameObject.Find("MSink").transform.position = Away + new Vector3(0f, 0f, -8f);   // 12 m behind the server
            var stages = ModelLayout.FlowStages(new[] { "MSrc", "MBuf", "MSrv", "MSink", "MSrc2" }.Select(GameObject.Find).ToList());
            Assert.AreEqual(3, stages[GameObject.Find("MSink")], "the longest way in, not the shortest");
            Assert.AreEqual(1, stages[GameObject.Find("MBuf")], "the loop back does not push the buffer down the flow");
            var reversed = Problems(LayoutCheck.ProblemKind.ReversedFlow);
            Assert.AreEqual(1, reversed.Count, string.Join(" | ", reversed));
            CollectionAssert.AreEqual(new[] { "MSrv", "MSink" }, reversed[0].Objects);
        }

        [Test]
        public void AFlowLineThroughAnotherElementIsFound()
        {
            Floor();
            Build(Add("UnitySource", "CSrc", 0), Add("UnitySink", "CSink", 20), Add("UnityMultiServer", "CMid", 10),
                  Connect("CSrc", "CSink"));
            var crossing = Problems(LayoutCheck.ProblemKind.CrossingConnection);
            Assert.AreEqual(1, crossing.Count, string.Join(" | ", crossing));
            CollectionAssert.AreEqual(new[] { "CSrc", "CSink", "CMid" }, crossing[0].Objects);
            StringAssert.Contains("crosses 'CMid'", crossing[0].Text);

            GameObject.Find("CMid").transform.position = Away + new Vector3(10f, 0f, 6f);
            Assert.IsEmpty(Problems(LayoutCheck.ProblemKind.CrossingConnection), "out of the line's way");
        }

        [Test]
        public void AnObjectInTheAirWithNothingUnderItFloats()
        {
            Floor();
            Line("F");
            GameObject.Find("FSrv").transform.position = Away + new Vector3(12f, 2f, 0f);
            Box("Crate", Away + new Vector3(30f, 3f, 0f), Vector3.one);
            Box("Shelf", Away + new Vector3(40f, 0.5f, 0f), new Vector3(2f, 1f, 2f));
            Box("Lamp", Away + new Vector3(40f, 1.5f, 0f), new Vector3(0.5f, 1f, 0.5f));   // on the shelf

            var floating = Problems(LayoutCheck.ProblemKind.Floating);
            var srv = floating.Single(p => p.Objects.Contains("FSrv"));
            Assert.AreEqual(LayoutCheck.Severity.Error, srv.Severity, "an element in the air");
            Assert.AreEqual(2f, srv.Amount, 0.1f, "its height above the floor");
            var crate = floating.Single(p => p.Objects.Contains("Crate"));
            Assert.AreEqual(LayoutCheck.Severity.Warning, crate.Severity, "decoration in the air");
            Assert.IsFalse(floating.Any(p => p.Objects.Contains("Lamp") || p.Objects.Contains("Shelf")), "a box resting on another does not float: " +
                           string.Join(" | ", floating));

            var answer = Layout(detail: "full");
            CollectionAssert.IsSubsetOf(new[] { "Crate", "Shelf", "Lamp" }, answer["decor"].Select(d => (string)d["name"]).ToArray());
            Assert.AreEqual("Floating", (string)answer["problems"].First(p => ((JArray)p["objects"]).Any(o => (string)o == "FSrv"))["kind"]);
            Assert.IsNull(Layout(fields: "at")["decor"], "and only counted otherwise");
            StringAssert.Contains("decorations", (string)Layout()["layout"]);
        }

        [Test]
        public void ALightHungFromTheBuildingAndACrateOnAMezzanineDoNotFloat()
        {
            Floor();
            // a roof beam of the building kit and a light hung under it; a second light under nothing
            var beam = new GameObject("Roof beam");
            beam.transform.SetParent(Test.Root.transform, false);
            beam.AddComponent<UnityModularStrip>();
            Box("Beam body", Away + new Vector3(50f, 6.4f, 0f), new Vector3(0.3f, 0.4f, 10f), beam.transform);
            Box("Hall light", Away + new Vector3(50f, 6f, 0f), new Vector3(0.4f, 0.4f, 0.4f));
            Box("Lost light", Away + new Vector3(60f, 6f, 0f), new Vector3(0.4f, 0.4f, 0.4f));
            // a raised floor 3 m up, a crate standing on it
            Floor(Away + new Vector3(80f, 3f, 0f), 10f);
            Box("Mezzanine crate", Away + new Vector3(80f, 3.5f, 0f), Vector3.one);

            var floating = Problems(LayoutCheck.ProblemKind.Floating);
            Assert.IsFalse(floating.Any(p => p.Objects.Contains("Hall light")), "the beam holds it: " + string.Join(" | ", floating));
            Assert.IsFalse(floating.Any(p => p.Objects.Contains("Mezzanine crate")), "the raised floor holds it: " + string.Join(" | ", floating));
            Assert.IsTrue(floating.Any(p => p.Objects.Contains("Lost light")), "a light under nothing floats: " + string.Join(" | ", floating));
            Assert.IsFalse(Layout(detail: "full")["decor"].Any(d => ((string)d["name"]).StartsWith("Beam")), "the building kit is no decoration");
        }

        [Test]
        public void ObjectsOffTheFloorAreFound()
        {
            Floor();
            Line("L");
            GameObject.Find("LSink").transform.position = Away + new Vector3(150f, 0f, 0f);
            var off = Problems(LayoutCheck.ProblemKind.OffFloor);
            Assert.AreEqual(1, off.Count, string.Join(" | ", off));
            StringAssert.Contains("'LSink' stands off the floor", off[0].Text);
        }

        [Test]
        public void APadOfAnElementIsNoFloorButAFlatGroundIs()
        {
            var pad = Body<UnityQueue>("Big pad", Away, new Vector3(30f, 0.02f, 30f));
            var ground = Box("Plain ground", Away + new Vector3(0f, -0.05f, 100f), new Vector3(30f, 0.02f, 30f));
            Assert.IsFalse(SceneFloor.IsFloor(pad.GetComponentInChildren<Renderer>()), "an element's own pad");
            Assert.IsTrue(SceneFloor.IsFloor(ground.GetComponent<Renderer>()), "a flat ground of nobody's");
            var floors = LayoutCheck.Of(GameObject.Find(Root)).Floors;
            bool Near(Bounds f, Vector3 p) => new Vector2(f.center.x - p.x, f.center.z - p.z).magnitude < 1f;
            Assert.IsFalse(floors.Any(f => Near(f, Away)), "the layout reads the same floors: not the pad");
            Assert.IsTrue(floors.Any(f => Near(f, ground.transform.position)), "but the ground");
        }

        // ── the answer's shape ──────────────────────────────────────────────

        [Test]
        public void ProblemsOnlyAndFieldsShapeTheAnswer()
        {
            Floor();
            Line("S");
            Build(Add("UnityMultiServer", "SSrv2", 12.3f));
            var only = Layout(problems: "only");
            CollectionAssert.AreEquivalent(new[] { "layout", "problems", "errors", "warnings" }, only.Properties().Select(p => p.Name).ToArray(), only.ToString());
            StringAssert.Contains("problem", (string)only["layout"]);

            var none = Layout(problems: "none");
            Assert.IsNull(none["problems"], "problems=none: the rows only");
            Assert.IsNotNull(none["objects"]);

            var some = Layout(fields: "at,footprint");
            foreach (var row in some["objects"])
                CollectionAssert.IsSubsetOf(((JObject)row).Properties().Select(p => p.Name).ToArray(), new[] { "name", "at", "footprint" }, row.ToString());

            var named = Layout(objects: "SSrv;SSink");
            CollectionAssert.AreEqual(new[] { "SSrv", "SSink" }, named["objects"].Select(r => (string)r["name"]).ToArray());
            Assert.IsTrue(Strings(named["problems"]).All(p => p.Contains("SSrv") || p.Contains("SSink")), "only the problems naming them");

            StringAssert.Contains("not a layout field", Assert.Throws<ArgumentException>(() => Layout(fields: "colour")).Message);
            StringAssert.Contains("no object 'Nobody'", Assert.Throws<ArgumentException>(() => Layout(objects: "Nobody")).Message);
            StringAssert.Contains("only or none", Assert.Throws<ArgumentException>(() => Layout(problems: "some")).Message);
            StringAssert.Contains("no transport network", Assert.Throws<ArgumentException>(() => Layout(objects: "network")).Message);
        }

        [Test]
        public void TheLayoutArgumentsAreRefusedByTheOtherSections()
        {
            Line("A");
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Model("", true, Root, "model", fields: "at"));
            StringAssert.Contains("only section=layout takes it", e.Message);
            e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Model("", true, Root, "logic", objects: "ASrv"));
            StringAssert.Contains("use object=", e.Message);
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Model("", true, Root, "model", aisle: 3f));
        }

        [Test]
        public void ALargeLayoutComesAPageAtATimeAndThePagesAreTheWhole()
        {
            Floor();
            Line("P");
            Build(Add("UnityMultiServer", "PSrv2", 12.3f), Add("UnityQueue", "PBuf2", 6, 10), Add("UnityQueue", "PBuf3", 12, 10));
            Dictionary<string, object> Plain(JObject answer)
            {
                var d = (Dictionary<string, object>)SimuLean.Data.MiniJson.Parse(answer.ToString());
                d.Remove("errors");
                d.Remove("warnings");
                return d;
            }
            foreach (string detail in new[] { "compact", "full" })
            {
                var whole = Plain(Layout(fields: "all", detail: detail));
                Assert.IsFalse(whole.ContainsKey("page"), "a small layout answers as it is");
                int saved = SimuLeanCommands.MaxAnswer;
                var pages = new List<IDictionary<string, object>>();
                try
                {
                    SimuLeanCommands.MaxAnswer = Math.Max(400, SimuLean.Optimization.AnswerPages.SizeOf(whole) / 3);
                    int offset = 0;
                    for (int guard = 0; guard < 200; guard++)
                    {
                        var answer = Layout(fields: "all", detail: detail, offset: offset);
                        var page = answer["page"];
                        Assert.IsNotNull(page, $"{detail}: over the limit, a page");
                        pages.Add(Plain(answer));
                        string next = (string)page["next"];
                        if (next == null) break;
                        StringAssert.StartsWith("simulean_model section=layout" + (detail == "full" ? " detail=full" : "") + $" root={Root} fields=all offset=", next,
                                                "next: the same arguments and the offset");
                        offset = int.Parse(next.Substring(next.LastIndexOf('=') + 1));
                    }
                }
                finally { SimuLeanCommands.MaxAnswer = saved; }
                Assert.Greater(pages.Count, 1, $"{detail}: several pages");
                Assert.AreEqual(SimuLean.Data.MiniJson.Serialize(whole), SimuLean.Data.MiniJson.Serialize(SimuLean.Optimization.AnswerPages.Join(pages)),
                                $"{detail}: the pages joined are the whole answer");
            }
        }
    }
}
