using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Several layouts of one model (<c>simulean_layout</c>): a layout is kept as edits beside the scene, trying, saving and
    /// comparing one leaves the scene as it was saved, the same layout gives the same model each time, and one that no longer
    /// fits its base is refused by name. On a model in a temporary folder.
    /// </summary>
    public class SceneLayoutsTests
    {
        private const string Temp = "Assets/__SceneLayoutsTest__";
        private const string Scene = Temp + "/Models/Line/Line.unity";
        private const string MovePress = "[{\"op\":\"move\",\"object\":\"Press\",\"x\":14,\"z\":3}]";

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(Temp);
            SimuLeanModels.EnsureFolder(Temp);
            SimuLeanModels.ModelsFolderOverride = Temp + "/Models";
            SimuLeanCommands.Models("new", "Line", horizon: 200);
            Edit("[{\"op\":\"add\",\"type\":\"Source\",\"name\":\"Parts\",\"x\":0,\"z\":0}," +
                 "{\"op\":\"add\",\"type\":\"UnityQueue\",\"name\":\"Buffer\",\"x\":4,\"z\":0}," +
                 "{\"op\":\"add\",\"type\":\"UnityMultiServer\",\"name\":\"Press\",\"x\":8,\"z\":0}," +
                 "{\"op\":\"add\",\"type\":\"UnitySink\",\"name\":\"Out\",\"x\":20,\"z\":0}," +
                 "{\"op\":\"connect\",\"from\":\"Parts\",\"to\":\"Buffer\"},{\"op\":\"connect\",\"from\":\"Buffer\",\"to\":\"Press\"},{\"op\":\"connect\",\"from\":\"Press\",\"to\":\"Out\"}," +
                 "{\"op\":\"add_team\",\"name\":\"Walkers\",\"members\":1,\"travel\":\"Straight\",\"x\":0,\"z\":-4}]");
        }

        [TearDown]
        public void TearDown()
        {
            SimuLeanModels.ModelsFolderOverride = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Temp);
        }

        private static JObject J(object answer) => JObject.FromObject(answer);
        private static JObject Do(string action, string name = "", string operations = "", bool append = false, string compareTo = "", bool validateOnly = false, bool force = false)
            => J(SimuLeanCommands.Layout(action, name, operations, append, compareTo, validateOnly: validateOnly, force: force));
        private static string All(JToken list) => string.Join(" | ", list.Select(x => (string)x));
        private static Vector3 At(string name) => GameObject.Find(name).transform.position;
        private static void Save() => Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));

        private static void Edit(string operations)
        {
            SimuLeanCommands.Apply(operations);
            Save();
        }

        [Test]
        public void SavingALayoutLeavesTheSceneAsItWasSaved()
        {
            byte[] file = File.ReadAllBytes(Scene);
            var answer = Do("save", "Far press", MovePress);
            Assert.IsTrue((bool)answer["saved"]);
            StringAssert.Contains("Press: moved", All(answer["moved"]));
            Assert.IsTrue((bool)answer["modelDiffers"], "the team walks to where the press stands: " + answer);
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
            Assert.AreEqual(8f, At("Press").x, 1e-4f);
            CollectionAssert.AreEqual(file, File.ReadAllBytes(Scene), "the scene's file is never written");
            var kept = JObject.Parse(File.ReadAllText(Temp + "/Models/Line/Layouts/Line/Far press.json"));
            Assert.AreEqual("UnityMultiServer", (string)kept["operations"][0]["expects"]);
            var listed = Do("list");
            Assert.AreEqual("base", (string)listed["open"]);
            Assert.IsFalse((bool)listed["layouts"][0]["baseChanged"], "the base is the one it was made on, read again: " + listed);
        }

        [Test]
        public void ALayoutMovesAndRenamesAPresetsGroupByItsName()
        {
            var group = new GameObject("Cell");
            GameObject.Find("Press").transform.SetParent(group.transform);
            PresetGroup.Mark(group);
            GameObject.Find("Press").name = "Cell Press";
            Save();
            Do("save", "Turned", "[{\"op\":\"move\",\"object\":\"Cell\",\"x\":3,\"z\":2},{\"op\":\"rename\",\"object\":\"Cell\",\"newName\":\"Bay\"}]");
            Assert.AreEqual(8f, At("Cell Press").x, 1e-4f, "the scene stays as it was saved");
            Do("open", "Turned");
            Assert.AreEqual(11f, At("Bay Press").x, 1e-4f);
            Assert.AreEqual(2f, At("Bay Press").z, 1e-4f);
            Do("base");
            Assert.AreEqual(8f, At("Cell Press").x, 1e-4f);
        }

        [Test]
        public void TryingALayoutWritesNothingAndAFailedOneChangesNothing()
        {
            Assert.IsFalse((bool)Do("save", "Trial", MovePress, validateOnly: true)["saved"]);
            var e = Assert.Throws<ArgumentException>(() => Do("save", "Bad", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":14,\"z\":3},{\"op\":\"move\",\"object\":\"Prees\",\"x\":1,\"z\":3}]"));
            StringAssert.Contains("Prees", e.Message);
            Assert.AreEqual(0, ((JArray)Do("list")["layouts"]).Count);
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
            Assert.AreEqual(8f, At("Press").x, 1e-4f);
        }

        [Test]
        public void OpeningALayoutShowsItAndTheBaseComesBackFromTheFile()
        {
            Do("save", "Far press", MovePress);
            Do("open", "far press");
            Assert.AreEqual(14f, At("Press").x, 1e-4f);
            Assert.AreEqual("Far press", (string)Do("list")["open"]);
            var e = Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Models("save"));
            StringAssert.Contains("layout 'Far press' is open", e.Message);
            Assert.Throws<InvalidOperationException>(() => Do("save", "Other", MovePress), "a layout is made from the base only");
            SimuLeanCommands.Apply("[{\"op\":\"set\",\"object\":\"Buffer\",\"key\":\"capacity\",\"value\":3}]");
            StringAssert.Contains("force=true", Assert.Throws<InvalidOperationException>(() => Do("base")).Message, "changes made since are not lost without a word");
            Do("base", force: true);
            Assert.AreEqual(8f, At("Press").x, 1e-4f);
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
            Assert.AreEqual("base", (string)Do("list")["open"]);
        }

        [Test]
        public void TheSameLayoutGivesTheSameModelEachTime()
        {
            Do("save", "A", "[{\"op\":\"move\",\"object\":\"Press\",\"near\":\"Out\",\"side\":\"left\",\"gap\":1.3},{\"op\":\"add\",\"type\":\"UnityQueue\",\"name\":\"Extra\"}]");
            var ops = (JArray)Do("list", "A")["operations"];
            Assert.IsNull(ops[0]["near"], "a place is kept as coordinates: " + ops);
            Assert.IsNotNull(ops[0]["x"]);
            Assert.IsNotNull(ops[1]["x"], "also the one found for a new object: " + ops);
            Do("save", "B", new JArray(ops.Select(o => { var c = (JObject)o.DeepClone(); c.Remove("expects"); return c; })).ToString());
            var diff = Do("diff", "A", compareTo: "B");
            Assert.IsFalse((bool)diff["modelDiffers"], diff.ToString());
            Assert.AreEqual(0, ((JArray)diff["moved"]).Count, diff.ToString());
            Assert.IsTrue((bool)Do("diff", "A")["modelDiffers"]);
        }

        [Test]
        public void ALayoutThatNoLongerFitsItsBaseIsRefusedByName()
        {
            Do("save", "Far press", MovePress);
            Edit("[{\"op\":\"set\",\"object\":\"Buffer\",\"key\":\"capacity\",\"value\":7}]");
            Assert.IsTrue((bool)Do("list")["layouts"][0]["baseChanged"]);
            Assert.IsTrue((bool)Do("diff", "Far press")["modelDiffers"], "a base that changed elsewhere still takes it");
            Edit("[{\"op\":\"rename\",\"object\":\"Press\",\"newName\":\"Old press\"},{\"op\":\"rename\",\"object\":\"Buffer\",\"newName\":\"Press\"}]");
            var e = Assert.Throws<ArgumentException>(() => Do("open", "Far press"));
            StringAssert.Contains("written for UnityMultiServer, the base has UnityQueue", e.Message);
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
        }

        [Test]
        public void TheWalkGridOfALayoutFollowsItsWalls()
        {
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Wall";
            wall.transform.position = new Vector3(6f, 1f, 6f);
            wall.transform.localScale = new Vector3(1f, 2f, 6f);
            var grid = new GameObject("Walkable").AddComponent<UnityWalkGrid>();
            grid.size = new Vector2(40f, 30f);
            grid.Bake();
            var team = GameObject.Find("Walkers").GetComponent<UnityResourceTeam>();
            team.travel = TeamTravel.Grid;
            team.walkGrid = grid;
            Save();
            var rows = grid.rows.ToArray();
            var answer = Do("save", "Clear way", MovePress);
            StringAssert.Contains("Walkable", All(answer["baked"]), "the press moved is an obstacle: " + answer);
            CollectionAssert.AreEqual(rows, GameObject.Find("Walkable").GetComponent<UnityWalkGrid>().rows, "the base keeps its own");
            Assert.AreEqual(0, ((JArray)Do("save", "Small buffer", "[{\"op\":\"set\",\"object\":\"Buffer\",\"key\":\"capacity\",\"value\":2}]")["baked"]).Count,
                            "a layout that moves nothing keeps the base's grid");
        }

        [Test]
        public void AWallOfTheBuildingKitIsBuiltAgainWhenItsLengthIsSet()
        {
            var wall = new GameObject("Hall wall").AddComponent<UnityModularWall>();
            wall.transform.position = new Vector3(2f, 0f, 6f);
            wall.length = 4f;
            wall.Rebuild();
            var grid = new GameObject("Walkable").AddComponent<UnityWalkGrid>();
            grid.size = new Vector2(40f, 30f);
            grid.Bake();
            var team = GameObject.Find("Walkers").GetComponent<UnityResourceTeam>();
            team.travel = TeamTravel.Grid;
            team.walkGrid = grid;
            Save();
            float Long() => GameObject.Find("Hall wall").GetComponentsInChildren<Renderer>().Aggregate(new Bounds(new Vector3(4f, 1f, 6f), Vector3.zero), (b, r) => { b.Encapsulate(r.bounds); return b; }).size.x;
            Assert.AreEqual(4f, Long(), 0.6f);

            var answer = Do("save", "Long wall", "[{\"op\":\"set\",\"object\":\"Hall wall\",\"key\":\"length\",\"value\":12}]");
            StringAssert.Contains("Walkable", All(answer["baked"]), "the wall is an obstacle: " + answer);
            Assert.IsTrue((bool)answer["modelDiffers"], "they walk round it: " + answer);
            Assert.AreEqual(4f, Long(), 0.6f, "the base keeps its own");

            // a list that fails further on leaves the wall as it was
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply("[{\"op\":\"set\",\"object\":\"Hall wall\",\"key\":\"length\",\"value\":12},{\"op\":\"set\",\"object\":\"Nobody\",\"key\":\"length\",\"value\":1}]"));
            Assert.AreEqual(4f, Long(), 0.6f, "undone");
            var set = Newtonsoft.Json.Linq.JObject.FromObject(SimuLeanCommands.Set("Hall wall", "length", "12"));
            Assert.AreEqual(12f, Long(), 0.6f, "set by itself: " + set);
            StringAssert.Contains("12 m", (string)set["rebuilt"]);

            // a size no wall can have is refused, and the wall stays; the smallest one is a wall
            foreach (string never in new[] { "-5", "0", "NaN" })
                StringAssert.Contains("must be 2 or more", Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("Hall wall", "length", never), never).Message);
            StringAssert.Contains("from 1 to 24", Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("Hall wall", "rows", "40")).Message);
            Assert.AreEqual(12f, Long(), 0.6f, "as it was");
            SimuLeanCommands.Set("Hall wall", "length", "2");
            Assert.AreEqual(2f, Long(), 0.6f);
            SimuLeanCommands.Set("Hall wall", "darkRows", "[0, 1]");   // (a list without limits of its own)
        }

        private static void Block(string name, float x, float z, float along, float across)
        {
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = name;
            wall.transform.position = new Vector3(x, 1f, z);
            wall.transform.localScale = new Vector3(along, 2f, across);
        }

        [Test]
        public void AStudyOfLayoutsSaysWhatIsWrongInEachThatTheBaseHasNot()
        {
            // an empty room without a door, and a team that walks to the press on a grid
            Block("Wall W", 9f, 8f, 0.5f, 10.5f); Block("Wall E", 19f, 8f, 0.5f, 10.5f); Block("Wall S", 14f, 3f, 10.5f, 0.5f); Block("Wall N", 14f, 13f, 10.5f, 0.5f);
            var grid = new GameObject("Walkable").AddComponent<UnityWalkGrid>();
            grid.size = new Vector2(60f, 40f);
            grid.Bake();
            var team = GameObject.Find("Walkers").GetComponent<UnityResourceTeam>();
            team.travel = TeamTravel.Grid;
            team.walkGrid = grid;
            Edit("[{\"op\":\"set\",\"object\":\"Press\",\"key\":\"processBy.team\",\"value\":\"Walkers\"}]");
            Do("save", "Boxed", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":14,\"z\":8}]");
            Do("save", "Stacked", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":20,\"z\":0}]");
            Do("save", "Apart", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":12,\"z\":0}]");
            JObject Checked(string layouts) => J(SimuLeanCommands.Validate(layouts: layouts));

            var boxed = Checked("base;Boxed");
            Assert.IsFalse((bool)boxed["ok"], "nobody reaches the press there: " + boxed);
            StringAssert.Contains("Layout 'Boxed': ", All(boxed["errors"]));
            StringAssert.Contains("cannot be reached", All(boxed["errors"]));

            var stacked = Checked("base;Stacked");
            Assert.IsTrue((bool)stacked["ok"], "it runs: " + stacked);
            var overlap = stacked["warnings"].Select(w => (string)w).Where(w => w.StartsWith("Layout 'Stacked': ")).ToList();
            Assert.IsTrue(overlap.Any(w => w.Contains("Press") && w.Contains("Out")), All(stacked["warnings"]));
            var ran = J(SimuLeanCommands.RunHeadless(horizon: 20, metrics: "out=Out.input", layouts: "base;Stacked"));
            StringAssert.Contains(overlap[0], All(ran["warnings"]), "a study says it too, with its results");

            var apart = Checked("base;Apart");
            Assert.IsTrue((bool)apart["ok"], apart.ToString());
            string OfApart(JObject answer) => All(new JArray(answer["errors"].Concat(answer["warnings"]).Where(w => ((string)w).StartsWith("Layout 'Apart'") && !((string)w).Contains("travel distances changed"))));
            Assert.AreEqual("", OfApart(apart), "a layout with nothing wrong says only that its walks are others");

            // what the base has too is the base's
            Edit("[{\"op\":\"move\",\"object\":\"Buffer\",\"x\":0,\"z\":0}]");
            var both = Checked("base;Apart");
            StringAssert.Contains("Buffer", All(both["info"]), "the base's own overlap: " + both);
            Assert.AreEqual("", OfApart(both));
        }

        [Test]
        public void AnObjectPlacedBesideAnotherAndCarriedByItsParentStandsWhereItWasAnswered()
        {
            // a station under another element moves with it
            GameObject.Find("Press").transform.SetParent(GameObject.Find("Buffer").transform, true);
            Save();
            var moved = All(Do("save", "Cell", "[{\"op\":\"move\",\"object\":\"Press\",\"near\":\"Out\",\"side\":\"left\",\"gap\":2},{\"op\":\"move\",\"object\":\"Buffer\",\"x\":2,\"z\":5}]")["moved"]);
            StringAssert.Contains("Press: moved", moved);
            Assert.AreEqual(moved, All(Do("diff", "Cell")["moved"]));
        }

        [Test]
        public void AStationMovedWithoutItsLocationNodeIsToldInAListOfEditsAndInALayout()
        {
            Edit("[{\"op\":\"add\",\"type\":\"Transport Node\",\"name\":\"NPress\",\"x\":8,\"z\":2},{\"op\":\"set\",\"object\":\"Press\",\"key\":\"location\",\"value\":\"NPress\"}]");
            const string Node = "{\"op\":\"move\",\"object\":\"NPress\",\"x\":14,\"z\":5}";
            string both = MovePress.Replace("]", "," + Node + "]");
            string Told(JObject answer) => All(answer["warnings"]);

            string told = Told(Do("save", "Press alone", MovePress.Replace("]", ",{\"op\":\"set\",\"object\":\"Press\",\"key\":\"capacity\",\"value\":\"2\"}]")));
            StringAssert.Contains("'Press' moved and its location node 'NPress' did not", told);
            StringAssert.Contains("travel distances not changed", told);
            StringAssert.DoesNotContain("location node", Told(Do("save", "Both", both)), "the node goes with it");
            StringAssert.Contains("'Press' moved", Told(Do("open", "Press alone")), "told when it is opened too");
            Do("base");
            StringAssert.Contains("'Press' moved and its location node", Told(J(SimuLeanCommands.Apply(MovePress))));
            StringAssert.DoesNotContain("location node", Told(J(SimuLeanCommands.Apply("[" + Node + "]"))), "the node goes after it");
        }

        [Test]
        public void ADistanceCorrectedWithTheNodeItMeasuresIsNotToldAsNotChanged()
        {
            Edit("[{\"op\":\"add\",\"type\":\"Transport Node\",\"name\":\"NPress\",\"x\":8,\"z\":2},{\"op\":\"add\",\"type\":\"Transport Node\",\"name\":\"NStore\",\"x\":0,\"z\":2}," +
                 "{\"op\":\"add\",\"type\":\"Transport Node\",\"name\":\"NEnd\",\"x\":20,\"z\":2},{\"op\":\"set\",\"object\":\"Press\",\"key\":\"location\",\"value\":\"NPress\"}," +
                 "{\"op\":\"add\",\"type\":\"Travel Matrix\",\"name\":\"Distances\",\"set\":{\"entries\":[{\"from\":\"NStore\",\"to\":\"NPress\",\"distance\":16},{\"from\":\"NPress\",\"to\":\"NEnd\",\"distance\":12}]}}," +
                 "{\"op\":\"set\",\"object\":\"Walkers\",\"key\":\"travel\",\"value\":\"Matrix\"},{\"op\":\"set\",\"object\":\"Walkers\",\"key\":\"matrix\",\"value\":\"Distances\"}]");
            const string Node = "{\"op\":\"move\",\"object\":\"NPress\",\"x\":14,\"z\":5}";
            string Distance(int entry, int metres) => $"{{\"op\":\"set\",\"object\":\"Distances\",\"key\":\"entries[{entry}].distance\",\"value\":\"{metres}\"}}";
            string Told(string name, params string[] more) => All(Do("save", name, MovePress.Replace("]", "," + string.Join(",", more) + "]"))["warnings"]);

            StringAssert.Contains("2 of the travel matrix 'Distances'", Told("Node", Node));
            StringAssert.Contains("1 of the travel matrix 'Distances'", Told("One of two", Node, Distance(0, 22)));
            StringAssert.DoesNotContain("not changed", Told("Both", Node, Distance(0, 22), Distance(1, 6)), "each distance corrected");
            StringAssert.DoesNotContain("not changed", Told("Before", Distance(0, 22), Distance(1, 6), Node), "in any order");
            StringAssert.Contains("'Press' moved and its location node", Told("Alone", Distance(1, 12)), "a value set as it was corrects nothing");
            StringAssert.DoesNotContain("not changed", Told("Distances alone", Distance(0, 22), Distance(1, 6)), "by a matrix, its distances say where it is");
            StringAssert.Contains("'Press' moved and its location node", Told("Another node", "{\"op\":\"move\",\"object\":\"NStore\",\"x\":-4,\"z\":2}", Distance(0, 20)),
                                  "corrected for the other node, not for this one");
        }

        [Test]
        public void AMatrixThatTheLayoutFillsAgainIsNotToldAsKept()
        {
            Edit("[{\"op\":\"add\",\"type\":\"Transport Node\",\"name\":\"NA\",\"x\":0,\"z\":2},{\"op\":\"add\",\"type\":\"Transport Node\",\"name\":\"NB\",\"x\":8,\"z\":2}," +
                 "{\"op\":\"add\",\"type\":\"Travel Matrix\",\"name\":\"Lines\"}]");
            var lines = GameObject.Find("Lines").GetComponent<UnityTravelMatrix>();
            lines.nodes = new System.Collections.Generic.List<UnityTransportNode> { GameObject.Find("NA").GetComponent<UnityTransportNode>(), GameObject.Find("NB").GetComponent<UnityTransportNode>() };
            lines.FillStraightLine();
            EditorUtility.SetDirty(lines);
            Edit("[{\"op\":\"move\",\"object\":\"NA\",\"x\":0,\"z\":2}]");
            var answer = Do("save", "Farther", "[{\"op\":\"move\",\"object\":\"NB\",\"x\":14,\"z\":2}]");
            StringAssert.Contains("Lines", All(answer["refilled"]));
            StringAssert.DoesNotContain("not changed", All(answer["warnings"]));
        }

        [Test]
        public void ANewObjectOfTheBaseDoesNotTakeTheEditsOfOneTheLayoutAdds()
        {
            Do("save", "Extra", "[{\"op\":\"add\",\"type\":\"UnityQueue\",\"name\":\"Extra\",\"x\":12,\"z\":6},{\"op\":\"set\",\"object\":\"Extra\",\"key\":\"capacity\",\"value\":9}]");
            Edit("[{\"op\":\"add\",\"type\":\"UnityQueue\",\"name\":\"Extra\",\"x\":0,\"z\":9}]");
            StringAssert.Contains("the layout itself makes", Assert.Throws<ArgumentException>(() => Do("open", "Extra")).Message);
        }

        [Test]
        public void WhatTheEditsWarnAndWorkOnAnOpenLayoutAreNotLostWithoutAWord()
        {
            string none = "[{\"op\":\"each\",\"rows\":[{\"n\":1}],\"save\":\"kit\",\"do\":[{\"op\":\"move\",\"object\":\"Press\",\"x\":14,\"z\":3},{\"op\":\"move\",\"object\":\"Out\",\"x\":1,\"z\":1,\"when\":\"n > 5\"}]}]";
            string warned = All(Do("save", "Kit", none)["warnings"]);
            StringAssert.Contains("no row meets", warned);
            StringAssert.Contains("'kit' is not kept", warned);
            var grid = new GameObject("Walkable").AddComponent<UnityWalkGrid>();
            grid.source = UnityWalkGrid.BakeSource.NavMesh;
            grid.size = new Vector2(4f, 4f);
            grid.Bake();
            new GameObject("Bench");
            Save();
            StringAssert.Contains("NavMesh", All(Do("diff", "Kit")["warnings"]));
            Do("open", "Kit");
            GameObject.Find("Bench").transform.position = Vector3.one;
            Assert.Throws<InvalidOperationException>(() => Do("base"), "nobody walks to a bench, but it was moved");
            Do("base", force: true);
            Assert.AreEqual(Vector3.zero, At("Bench"));
        }

        [Test]
        public void AnOpenLayoutIsNamedByTheModelARunItsResultsACaptureAndTheHud()
        {
            Do("save", "Far press", MovePress);
            JObject Ran() => J(SimuLeanCommands.RunHeadless(horizon: 20, metrics: "out=Out.input"));
            JObject Captured() => J(SimuLeanCommands.Capture(check: true).Result);
            var ofBase = Ran();
            Assert.AreEqual("Baseline", (string)ofBase["scenarios"][0]["scenario"]);
            Assert.IsNull(ofBase["settings"]["openLayout"], "the base is not a layout");
            Assert.IsNull(J(SimuLeanCommands.Model())["openLayout"]);
            Assert.IsNull(Captured()["openLayout"]);
            Do("open", "Far press");
            foreach (string section in new[] { "", "logic", "layout" }) Assert.AreEqual("Far press", (string)J(SimuLeanCommands.Model(section: section))["openLayout"], section);
            Assert.AreEqual("Far press", (string)Captured()["openLayout"]);
            var ran = Ran();
            Assert.AreEqual("Far press", (string)ran["scenarios"][0]["scenario"]);
            Assert.AreEqual("Far press", (string)ran["settings"]["openLayout"]);
            Assert.IsTrue(ResultsOutput.Last.Metadata.Any(m => m.Key == SimuLean.Optimization.Study.LayoutKey + "Far press"), "kept with the results");
            Assert.AreEqual("Far press", (string)J(SimuLeanCommands.Validate())["settings"]["openLayout"]);
            Assert.AreEqual("Line · Far press", OpenLayout.TitleOf(SceneManager.GetActiveScene()));
            Do("base");
            Assert.AreEqual("Line", OpenLayout.TitleOf(SceneManager.GetActiveScene()));
        }

        [Test]
        public void SavingAnOpenLayoutAnswersWhatSavingItsEditsDoes()
        {
            var edits = Do("save", "Far press", MovePress);
            Do("open", "Far press");
            var shown = Do("save");
            foreach (string part in new[] { "moved", "modelDiffers", "modelChanges", "newProblems" })
                Assert.AreEqual(edits[part].ToString(), shown[part]?.ToString(), part);
            GameObject.Find("Press").transform.position = new Vector3(14f, 0f, 9f);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            StringAssert.Contains("-> (14, 9)", All(Do("save")["moved"]), "from the base, not from the layout as it was");
            Do("base");
            var none = Do("list");
            Assert.AreEqual(1, ((JArray)none["layouts"]).Count);
        }

        [Test]
        public void WhatTheLayoutCheckFindsInALayoutAndNotInTheBaseIsANewProblem()
        {
            const string Behind = "[{\"op\":\"move\",\"object\":\"Press\",\"x\":-6,\"z\":0}]";
            string New(JObject answer) => All(answer["newProblems"]);
            StringAssert.DoesNotContain("against", New(Do("save", "Far press", MovePress)), "the flow still runs forward");
            string told = New(Do("save", "Behind", Behind));
            StringAssert.Contains("'Buffer'", told);
            StringAssert.Contains("+X", told);
            StringAssert.Contains("+X", New(Do("diff", "Behind")));
            Edit(Behind);
            StringAssert.DoesNotContain("+X", New(Do("save", "Aside", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":-7,\"z\":3}]")), "the base has it too");
        }

        [Test]
        public void DecorationAndWallsThatALayoutMovesAreListed()
        {
            GameObject Bench(float x)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "Bench";
                go.transform.position = new Vector3(x, 0.5f, 9f);
                return go;
            }
            Bench(0f); Bench(3f); Bench(6f);
            Save();
            StringAssert.DoesNotContain("Bench", All(Do("save", "Far press", MovePress)["moved"]), "three of one name, none of them moved");
            void Shift(params float[] from)
            {
                foreach (var t in SceneManager.GetActiveScene().GetRootGameObjects().Where(g => g.name == "Bench" && from.Contains(g.transform.position.x)).Select(g => g.transform)) t.position += new Vector3(0f, 0f, 5f);
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            }
            Do("save", "Benches", "[{\"op\":\"set\",\"object\":\"Buffer\",\"key\":\"capacity\",\"value\":9}]");
            Do("open", "Benches");
            Shift(3f);
            Assert.AreEqual("Bench: moved 5 m, (3, 9) -> (3, 14)", All(Do("save")["moved"]));
            Shift(0f, 6f);
            Assert.AreEqual("3 objects that are only drawn or walked round ('Bench'): moved by (0, 0, 5)", All(Do("save")["moved"]));
        }

        [Test]
        public void ThePlacesOfALayoutGoInTheOrderOfTheHierarchy()
        {
            for (int i = 0; i < 12; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "Bench";
                go.transform.position = new Vector3(3f * i, 0.5f, 9f);
                go.transform.SetSiblingIndex(0);   // the last one made goes first
            }
            var at = LayoutReplay.Places(LayoutCheck.Of()).Where(p => p.Name == "Bench").Select(p => p.At.x).ToList();
            CollectionAssert.AreEqual(Enumerable.Range(0, 12).Select(i => 33f - 3f * i), at, "the sentences name them in the same order every time");
        }

        [Test]
        public void ObjectsOfOneNameAreToldAlikeInWhateverOrderTheyCome()
        {
            List<LayoutReplay.Place> At(params (float x, float z)[] places)
                => places.Select(p => new LayoutReplay.Place { Path = "Bench", Name = "Bench", At = new Vector3(p.x, 0.5f, p.z), Drawn = true }).ToList();
            var orders = new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } };
            string Told(List<LayoutReplay.Place> was, List<LayoutReplay.Place> now)
            {
                var told = orders.SelectMany(a => orders.Select(b => string.Join(" | ", LayoutReplay.Moves(
                    a.Where(i => i < was.Count).Select(i => was[i]).ToList(), b.Where(i => i < now.Count).Select(i => now[i]).ToList())))).Distinct().ToList();
                return string.Join(" / ", told);
            }
            Assert.AreEqual("3 objects that are only drawn or walked round ('Bench'): moved by (0, 0, 5)", Told(At((0, 9), (3, 9), (6, 9)), At((0, 14), (3, 14), (6, 14))));
            Assert.AreEqual("3 objects that are only drawn or walked round ('Bench'): moved by (3, 0, 5)", Told(At((0, 9), (3, 9), (6, 9)), At((3, 14), (6, 14), (9, 14))), "each beside where another stood");
            Assert.AreEqual("Bench: moved 1 m, (0, 9) -> (1, 9) | Bench: moved 2 m, (6, 9) -> (8, 9)", Told(At((0, 9), (6, 9)), At((1, 9), (8, 9))), "moved each its own way: the shortest");
            Assert.AreEqual("Bench: moved 1 m, (6, 9) -> (7, 9) | - Bench", Told(At((0, 9), (6, 9)), At((7, 9))), "one gone, the nearest moved");
        }

        [Test]
        public void EverySentenceOfALayoutCarriesItsName()
        {
            var grid = new GameObject("Walkable").AddComponent<UnityWalkGrid>();
            grid.source = UnityWalkGrid.BakeSource.NavMesh;
            grid.size = new Vector2(4f, 4f);
            grid.Bake();
            Save();
            foreach (var answer in new[] { Do("save", "Far press", MovePress), Do("diff", "Far press") })
                StringAssert.Contains("Layout 'Far press': the walk grid 'Walkable' is baked from the NavMesh", All(answer["warnings"]));
            Do("save", "Farther", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":16,\"z\":3}]");
            string both = All(J(SimuLeanCommands.Validate(layouts: "Far press;Farther"))["warnings"]);
            foreach (string name in new[] { "Far press", "Farther" }) StringAssert.Contains($"Layout '{name}': the walk grid 'Walkable' is baked from the NavMesh", both);
        }

        [Test]
        public void TheListSaysWhichLayoutNoLongerFitsItsBaseAndWhy()
        {
            Do("save", "Far press", MovePress);
            Do("save", "More", "[{\"op\":\"set\",\"object\":\"Buffer\",\"key\":\"capacity\",\"value\":9}]");
            JToken Row(JObject list, string name) => list["layouts"].Single(l => (string)l["name"] == name);
            Assert.IsTrue((bool)Row(Do("list"), "Far press")["fits"]);
            Edit("[{\"op\":\"rename\",\"object\":\"Press\",\"newName\":\"Mill\"}]");
            var listed = Do("list");
            Assert.IsFalse((bool)Row(listed, "Far press")["fits"]);
            StringAssert.Contains("operation 1 (move Press): written for UnityMultiServer, the base has no such object", (string)Row(listed, "Far press")["why"]);
            Assert.IsTrue((bool)Row(listed, "More")["fits"], "the base changed, and it still takes this one: " + listed);
            Assert.IsNull((string)Row(listed, "More")["why"]);
            Do("open", "More");
            Assert.IsNull((bool?)Row(Do("list"), "Far press")["fits"], "not known while the scene shows another");
        }

        [Test]
        public void TheListDoesNotSayThatALayoutWhoseHandEditsAreOnWhatItMakesDoesNotFit()
        {
            Do("save", "Two presses", "[{\"op\":\"move\",\"object\":\"Out\",\"x\":24,\"z\":0},{\"op\":\"repeat\",\"group\":\"Press\",\"count\":1,\"offset\":\"0,0,5\"}]");
            Do("open", "Two presses");
            GameObject.Find("Press_1").transform.position = new Vector3(11f, 0f, 7f);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            LayoutReplay.SaveOpen("Two presses");
            Do("base");
            var row = Do("list")["layouts"].Single();
            Assert.AreNotEqual(false, (bool?)row["fits"], "it opens: " + row);
            Assert.IsNull((bool?)row["fits"], "and only opening it tells: " + row);
            StringAssert.Contains("Press_1", (string)row["why"]);
            Do("open", "Two presses");
            Assert.AreEqual(11f, At("Press_1").x, 1e-4f);
            Do("base");
            // an operation whose object is gone is known all the same
            Edit("[{\"op\":\"rename\",\"object\":\"Out\",\"newName\":\"Exit\"}]");
            Assert.IsFalse((bool)Do("list")["layouts"].Single()["fits"]);
        }

        [Test]
        public void TheCopiesALayoutMakesAreToldByTheNamesTheyHaveInIt()
        {
            var stops = new GameObject("Failures").AddComponent<UnityDowntime>();
            stops.transform.SetParent(GameObject.Find("Press").transform.parent, false);
            stops.targets.Add(GameObject.Find("Press").GetComponent<SElement>());
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Save();
            string Joined(JObject answer)
            {
                var said = answer["warnings"].Select(w => (string)w).Where(w => w.Contains("joined the downtime")).ToList();
                Assert.AreEqual(1, said.Count, All(answer["warnings"]));
                return said[0];
            }
            const string Told = "Layout 'Two': The copies 'Mill 2' joined the downtime 'Failures', which stops the original 'Mill'";
            string told = Joined(Do("save", "Two", "[{\"op\":\"repeat\",\"group\":\"Press\",\"offset\":\"0,0,5\"},{\"op\":\"rename\",\"object\":\"Press_1\",\"newName\":\"Mill 2\"}," +
                                                 "{\"op\":\"rename\",\"object\":\"Press\",\"newName\":\"Mill\"}]"));
            StringAssert.StartsWith(Told, told);
            Assert.AreEqual(told, Joined(Do("open", "Two")));
            Do("base");
            StringAssert.Contains(told, All(J(SimuLeanCommands.RunHeadless(horizon: 20, metrics: "out=Out.input", layouts: "base;Two"))["warnings"]), "a study of it");
            Do("open", "Two");
            // renamed by hand in the layout: the name it ends with
            GameObject.Find("Mill").name = "Lathe";
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            StringAssert.Contains("The copies 'Mill 2' joined the downtime 'Failures', which stops the original 'Lathe'", string.Join(" | ", LayoutReplay.SaveOpen("Two").done.Warnings));
            Do("base");
            told = Joined(Do("open", "Two"));
            StringAssert.Contains("The copies 'Mill 2' joined the downtime 'Failures', which stops the original 'Lathe'", told);
            var way = System.Text.RegularExpressions.Regex.Match(told, @"object='(?<o>[^']+)' key='(?<k>[^']+)' remove=true");
            SimuLeanCommands.Set(way.Groups["o"].Value, way.Groups["k"].Value, remove: true);
            CollectionAssert.AreEqual(new[] { "Lathe" }, GameObject.Find("Failures").GetComponent<UnityDowntime>().targets.Select(t => t.name).ToArray());
            LayoutReplay.SaveOpen("Two");
            Do("base");
            StringAssert.DoesNotContain("joined the downtime", All(Do("open", "Two")["warnings"]), "taken out by hand");
        }

        [Test]
        public void AStudyOfLayoutsSaysOnceThatTheGridOfTheBaseIsOld()
        {
            Block("Wall", 6f, 6f, 1f, 6f);
            var grid = new GameObject("Walkable").AddComponent<UnityWalkGrid>();
            grid.size = new Vector2(60f, 40f);
            grid.Bake();
            var team = GameObject.Find("Walkers").GetComponent<UnityResourceTeam>();
            team.travel = TeamTravel.Grid;
            team.walkGrid = grid;
            Edit("[{\"op\":\"set\",\"object\":\"Press\",\"key\":\"processBy.team\",\"value\":\"Walkers\"}]");
            Do("save", "MoveTeam", "[{\"op\":\"move\",\"object\":\"Walkers\",\"x\":2,\"z\":-6}]");
            int Said(JObject answer) => answer["warnings"].Count(w => ((string)w).ToLowerInvariant().Contains("walk grid 'walkable'"));
            JObject Checked() => J(SimuLeanCommands.Validate(layouts: "base;MoveTeam"));
            JObject Ran() => J(SimuLeanCommands.RunHeadless(horizon: 20, metrics: "out=Out.input", layouts: "base;MoveTeam"));
            Assert.AreEqual(0, Said(Checked()), "as baked: in silence");
            GameObject.Find("Wall").transform.position += new Vector3(2f, 0f, 0f);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Save();
            var told = Checked();
            Assert.AreEqual(1, Said(told), All(told["warnings"]));
            told = Ran();
            Assert.AreEqual(1, Said(told), All(told["warnings"]));
            // making or comparing a layout says it as well, once each
            Assert.AreEqual(1, Said(told = Do("diff", "MoveTeam")), All(told["warnings"]));
            Assert.AreEqual(1, Said(told = Do("save", "MoveTeam 2", "[{\"op\":\"move\",\"object\":\"Walkers\",\"x\":3,\"z\":-6}]")), All(told["warnings"]));
            // what opens a layout says it: there is no base beside it to say so
            StringAssert.Contains("the base's walk grid 'Walkable'", All(Do("open", "MoveTeam")["warnings"]));
            Do("base");
        }

        [Test]
        public void PlaySaysOfTheGridsWhatTheSceneSaidAsItWasEdited()
        {
            Block("Wall", 6f, 6f, 1f, 6f);
            var grid = new GameObject("Walkable").AddComponent<UnityWalkGrid>();
            grid.size = new Vector2(60f, 40f);
            grid.Bake();
            var team = GameObject.Find("Walkers").GetComponent<UnityResourceTeam>();
            team.travel = TeamTravel.Grid;
            team.walkGrid = grid;
            var scene = SceneManager.GetActiveScene();
            var wall = GameObject.Find("Wall").transform;
            // as baked: what Play adds to the floor afterwards does not make it old
            OldGeometry.KeepForPlay(scene);
            wall.position += new Vector3(2f, 0f, 0f);
            Assert.IsNotEmpty(OldGeometry.Of(scene), "the scene itself says it now");
            CollectionAssert.IsEmpty(OldGeometry.Kept(scene));
            // old when it starts: said all through it
            var old = OldGeometry.Of(scene);
            OldGeometry.KeepForPlay(scene);
            wall.position -= new Vector3(2f, 0f, 0f);
            CollectionAssert.IsEmpty(OldGeometry.Of(scene));
            CollectionAssert.AreEqual(old, OldGeometry.Kept(scene));
            Save();
            CollectionAssert.IsEmpty(OldGeometry.Kept(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single)), "they are of that scene only");
            OldGeometry.KeepForPlay(SceneManager.GetActiveScene());
        }

        [Test]
        public void SavingTheModelWithALayoutOpenSaysBothWaysOut()
        {
            Do("save", "Far press", MovePress);
            Do("open", "Far press");
            string said = Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Models("save")).Message;
            StringAssert.Contains("simulean_layout action=save", said);
            StringAssert.Contains("To change the model itself: simulean_layout action=base force=true", said);
        }

        [Test]
        public void AnotherLayoutTakesThePlaceOfAnOpenOneWithNothingToLose()
        {
            Do("save", "Far press", MovePress);
            Do("save", "Far exit", "[{\"op\":\"move\",\"object\":\"Out\",\"x\":26,\"z\":3}]");
            Assert.IsNull((string)Do("open", "Far press")["closed"], "none was open");
            var second = Do("open", "Far exit");
            Assert.AreEqual("Far press", (string)second["closed"], second.ToString());
            Assert.AreEqual("Far exit", (string)Do("list")["open"]);
            Assert.AreEqual(26f, At("Out").x, 1e-4f);
            Assert.AreEqual(8f, At("Press").x, 1e-4f, "made on the base, not on the other layout");
            // with changes not saved it stays, and it is said how to keep or lose them
            SimuLeanCommands.Apply("[{\"op\":\"set\",\"object\":\"Buffer\",\"key\":\"capacity\",\"value\":3}]");
            string said = Assert.Throws<InvalidOperationException>(() => Do("open", "Far press")).Message;
            StringAssert.Contains("'Far exit' is open with unsaved changes", said);
            StringAssert.Contains("action=base force=true", said);
            Assert.AreEqual("Far exit", (string)Do("list")["open"]);
            Assert.AreEqual(3, GameObject.Find("Buffer").GetComponent<UnityQueue>().capacity);
            Do("base", force: true);
        }

        [Test]
        public void ALayoutThatCannotBeOpenedSaysThatTheOpenOneWasClosed()
        {
            Do("save", "Far press", MovePress);
            Do("save", "Far exit", "[{\"op\":\"move\",\"object\":\"Out\",\"x\":26,\"z\":3}]");
            string file = Temp + "/Models/Line/Layouts/Line/Far exit.json";
            File.WriteAllText(file, File.ReadAllText(file).Replace("\"Out\"", "\"Gone\""));
            Do("open", "Far press");
            string said = Assert.Throws<ArgumentException>(() => Do("open", "Far exit")).Message;
            StringAssert.Contains("The layout 'Far press', which was open, was closed for it: the scene shows the base.", said);
            Assert.AreEqual("base", (string)Do("list")["open"]);
            Assert.AreEqual(8f, At("Press").x, 1e-4f);
            // the same when the scene, read again, is not one to make a layout on: something in it changes it as it opens
            Do("save", "Far exit", "[{\"op\":\"move\",\"object\":\"Out\",\"x\":26,\"z\":3}]");
            Do("open", "Far press");
            void Change(Scene scene, OpenSceneMode mode) => EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.sceneOpened += Change;
            try { said = Assert.Catch<Exception>(() => Do("open", "Far exit")).Message; }
            finally { EditorSceneManager.sceneOpened -= Change; }
            StringAssert.Contains("has unsaved changes", said);
            StringAssert.Contains("The layout 'Far press', which was open, was closed for it: the scene shows the base.", said);
        }

        [Test]
        public void EditsBeingAddedAreNumberedAsTheyWereGiven()
        {
            Do("save", "Two", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":14,\"z\":3},{\"op\":\"set\",\"object\":\"Buffer\",\"key\":\"capacity\",\"value\":4}]");
            string said = Assert.Throws<ArgumentException>(() => Do("save", "Two", "[{\"op\":\"move\",\"object\":\"Prees\",\"x\":1,\"z\":3}]", append: true)).Message;
            StringAssert.Contains("operation 1 (move", said);
            StringAssert.DoesNotContain("operation 3", said);
            StringAssert.Contains("the layout's 2 and the 1 given", said);
            StringAssert.DoesNotContain("the layout's", Assert.Throws<ArgumentException>(() => Do("save", "New", "[{\"op\":\"move\",\"object\":\"Prees\",\"x\":1,\"z\":3}]")).Message);
        }

        [Test]
        public void TheFoldersOfTheLayoutsGoWithTheLastOne()
        {
            string folder = Temp + "/Models/Line/Layouts";
            Do("save", "One", MovePress);
            Do("save", "Two", MovePress);
            Do("delete", "One");
            Assert.IsTrue(Directory.Exists(folder + "/Line"), "one is left");
            Do("delete", "Two");
            Assert.IsFalse(Directory.Exists(folder), "no empty folder stays");
            Do("save", "One", MovePress);
            File.WriteAllText(folder + "/Notes.txt", "mine");
            Do("delete", "One");
            Assert.IsFalse(Directory.Exists(folder + "/Line"));
            Assert.IsTrue(File.Exists(folder + "/Notes.txt"), "a folder with another file stays");
        }

        [Test]
        public void WhatStoodBesideAnElementThatALayoutMovesIsNamed()
        {
            const string beside = "what stood beside it stays";
            GameObject Bench(string name, string element, float gap)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = name;
                go.transform.localScale = Vector3.one * 0.5f;
                var plan = ModelLayout.FootprintOf(GameObject.Find(element)).Value;
                go.transform.position = new Vector3(plan.Center.x, 0.25f, plan.Along(Vector2.up).max + gap + 0.25f);
                return go;
            }
            var rack = Bench("Tool rack", "Press", 0.3f);
            rack.AddComponent<PlaceholderBox>();   // as a placed model, which the commands move
            Bench("Far cupboard", "Press", 2.5f);
            Bench("Exit desk", "Out", 0.3f);
            Save();
            var answer = Do("save", "Far press", MovePress);
            string said = All(answer["warnings"]);
            StringAssert.Contains($"Layout 'Far press': 'Press' moved, and {beside} where it was: 'Tool rack'. If it belongs to 'Press', move it too (operation move)", said);
            StringAssert.DoesNotContain("Far cupboard", said);
            StringAssert.DoesNotContain("Exit desk", said, "beside an element that did not move");
            rack = GameObject.Find("Tool rack");
            UnityEngine.Object.DestroyImmediate(rack.GetComponent<PlaceholderBox>());
            Save();
            StringAssert.Contains("move it too (by hand, with the layout open)", All(Do("save", "Far press", MovePress)["warnings"]), "the commands do not move a drawn box");
            GameObject.Find("Tool rack").AddComponent<PlaceholderBox>();
            Save();
            // another element comes to stand there: whose it is now is the reader's to say
            said = All(Do("save", "Swap", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":20,\"z\":0},{\"op\":\"move\",\"object\":\"Out\",\"x\":8,\"z\":0}]")["warnings"]);
            StringAssert.Contains("where it was: 'Tool rack' (now beside 'Out'). If it belongs to 'Press'", said);
            // moved too, moved a little or not moved: nothing to say
            StringAssert.DoesNotContain(beside, All(Do("save", "Both", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":14,\"z\":3},{\"op\":\"move\",\"object\":\"Tool rack\",\"x\":14,\"z\":6}]")["warnings"]));
            StringAssert.DoesNotContain(beside, All(Do("save", "Nudge", "[{\"op\":\"move\",\"object\":\"Press\",\"x\":8.2,\"z\":0}]")["warnings"]));
            StringAssert.DoesNotContain(beside, All(Do("save", "Smaller", "[{\"op\":\"set\",\"object\":\"Buffer\",\"key\":\"capacity\",\"value\":4}]")["warnings"]));
        }

        [Test]
        public void APlacedBoxLeftBesideAnElementIsNamedByItsOwnName()
        {
            var plan = ModelLayout.FootprintOf(GameObject.Find("Press")).Value;
            SimuLeanCommands.PlaceModel("Box", box: "0.5,0.5,0.5", name: "Bench", x: plan.Center.x, z: plan.Along(Vector2.up).max + 0.6f);
            Save();
            StringAssert.Contains("where it was: 'Bench'. If it belongs to 'Press', move it too (operation move)", All(Do("save", "Far press", MovePress)["warnings"]));
        }

        [Test]
        public void EditsAreAddedToALayoutAndItsNameIsChecked()
        {
            Do("save", "Two", MovePress);
            Assert.AreEqual(2, (int)Do("save", "Two", "[{\"op\":\"move\",\"object\":\"Out\",\"x\":26,\"z\":3}]", append: true)["edits"]);
            Do("open", "Two");
            Assert.AreEqual(14f, At("Press").x, 1e-4f);
            Assert.AreEqual(26f, At("Out").x, 1e-4f);
            Do("base");
            Assert.Throws<ArgumentException>(() => Do("save", "base", MovePress));
            Assert.Throws<ArgumentException>(() => Do("save", "a/b", MovePress));
            Assert.Throws<ArgumentException>(() => Do("save", "None", MovePress, append: true));
            Assert.Throws<ArgumentException>(() => Do("open", "None"));
            GameObject.Find("Press").transform.position += Vector3.right;
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            StringAssert.Contains("unsaved", Assert.Throws<InvalidOperationException>(() => Do("open", "Two")).Message);
        }

        [Test]
        public void AStudyOfLayoutsGivesEachOnesNumbersAsItsModelRunAlone()
        {
            const string metrics = "out=Out.input;wait=Buffer.stay_avg;late=Extra.stay_avg";
            Edit("[{\"op\":\"set\",\"object\":\"Press\",\"key\":\"delayStrategy\",\"value\":\"Triangular~2~3~7\"}]");
            Do("save", "Two buffers", "[{\"op\":\"add\",\"type\":\"UnityQueue\",\"name\":\"Extra\",\"x\":14,\"z\":0},{\"op\":\"disconnect\",\"from\":\"Press\",\"to\":\"Out\"}," +
                                      "{\"op\":\"connect\",\"from\":\"Press\",\"to\":\"Extra\"},{\"op\":\"connect\",\"from\":\"Extra\",\"to\":\"Out\"}," +
                                      "{\"op\":\"set\",\"object\":\"Press\",\"key\":\"capacity\",\"value\":2}]");
            JToken Metrics(JObject answer, int scenario) => answer["scenarios"][scenario]["metrics"];
            var together = J(SimuLeanCommands.RunHeadless(replications: 3, metrics: metrics, layouts: "base; two buffers"));
            Assert.AreEqual(2, ((JArray)together["scenarios"]).Count, together.ToString());
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty, "the scene is left as it was saved");
            Assert.IsNull(GameObject.Find("Extra"));
            var alone = J(SimuLeanCommands.RunHeadless(replications: 3, metrics: "out=Out.input;wait=Buffer.stay_avg"));
            foreach (string m in new[] { "out", "wait" }) Assert.AreEqual(Metrics(alone, 0)[m].ToString(), Metrics(together, 0)[m].ToString(), m);
            Do("open", "Two buffers");
            alone = J(SimuLeanCommands.RunHeadless(replications: 3, metrics: metrics));
            Do("base");
            foreach (string m in new[] { "out", "wait", "late" }) Assert.AreEqual(Metrics(alone, 0)[m].ToString(), Metrics(together, 1)[m].ToString(), m);
            Assert.AreNotEqual(Metrics(together, 0)["out"].ToString(), Metrics(together, 1)["out"].ToString());
        }

        [Test]
        public void LayoutsAreCountedAndCheckedBeforeAnyIsMade()
        {
            Do("save", "Far press", MovePress);
            var check = J(SimuLeanCommands.Validate(factors: "Buffer.capacity=2|4|8", layouts: "all"));
            Assert.AreEqual(6, (int)check["scenarios"], check.ToString());
            Assert.IsTrue((bool)check["ok"], check.ToString());
            Assert.AreEqual(2, (int)J(SimuLeanCommands.Validate(scenarios: "[{\"name\":\"A\",\"layout\":\"base\"},{\"name\":\"B\",\"layout\":\"Far press\"}]", layouts: "all"))["scenarios"]);
            Assert.AreEqual(2, (int)J(SimuLeanCommands.Validate(scenarios: "[]", layouts: "all"))["scenarios"], "an empty list of scenarios is none");
            foreach (string asked in new[] { "all", "base; Far press" })
                StringAssert.Contains("no scenario runs 'Far press'", Assert.Throws<ArgumentException>(
                    () => SimuLeanCommands.Validate(scenarios: "[{\"name\":\"A\",\"Buffer.capacity\":2},{\"name\":\"B\",\"Buffer.capacity\":4}]", layouts: asked)).Message);
            StringAssert.Contains("Far press", Assert.Throws<ArgumentException>(() => SimuLeanCommands.Validate(layouts: "base; Far pres")).Message);
            StringAssert.Contains("6 scenarios", Assert.Throws<ArgumentException>(() => SimuLeanCommands.Validate(factors: "Buffer.capacity=2|4|8", layouts: "all", maxScenarios: 5)).Message);
        }

        [Test]
        public void TheLayoutsGoWithTheModelWhenItIsCopiedOrRenamed()
        {
            Do("save", "Far press", MovePress);
            SimuLeanCommands.Models("duplicate", "Line", "Copy");
            var listed = Do("list");
            Assert.AreEqual("Far press", (string)listed["layouts"][0]["name"], listed.ToString());
            Assert.IsFalse((bool)listed["layouts"][0]["baseChanged"], "the copy is the same model");
            SimuLeanCommands.Models("rename", "Copy", "Renamed");
            Assert.AreEqual(1, LayoutFiles.Names(Temp + "/Models/Renamed/Renamed.unity").Count);
            SimuLeanCommands.Models("rename", "Renamed", "RENAMED");
            Assert.AreEqual(1, LayoutFiles.Names(Temp + "/Models/RENAMED/RENAMED.unity").Count, "also when only the case changes");
            Assert.AreEqual(1, LayoutFiles.Names(Scene).Count, "the first model keeps its own");
        }
    }
}
