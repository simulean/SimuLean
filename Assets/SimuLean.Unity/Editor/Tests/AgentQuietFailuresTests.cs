using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Signals;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Edits through the agent commands that used to leave a wrong model or picture without a word: a list with an empty item,
    /// an incline without a length, a lane's length behind its bed, signs of several colours, a station shown as nothing, a
    /// renamed element that expressions read, items without a size and parts whose look is destroyed before they are used.
    /// </summary>
    public class AgentQuietFailuresTests : SceneTestFixture
    {
        private const string Root = "QuietModel";
        protected override string RootName => Root;

        private static JObject J(object answer) => JObject.FromObject(answer);
        private static string Warnings(object answer) => string.Join(" | ", ((JArray)J(answer)["warnings"]).Select(x => (string)x));
        private static void Add(string type, string name, float x = 0) => SimuLeanCommands.AddElement(type, name, x, 0, 0, Root);
        private static T Get<T>(string name) where T : Component => GameObject.Find(name).GetComponentInChildren<T>(true);
        private static GameObject Root_ => GameObject.Find(Root);

        // ── lists ───────────────────────────────────────────────────────────

        [Test]
        public void AnEmptyItemOfATextListKeepsItsPlace()
        {
            Add("UnityCrossBeltSorter", "Sorter");
            SimuLeanCommands.Set("Sorter", "chuteConditions", ",,item.a == 1,item.b == 1");
            CollectionAssert.AreEqual(new[] { "", "", "item.a == 1", "item.b == 1" }, Get<UnityCrossBeltSorter>("Sorter").chuteConditions);
            SimuLeanCommands.Apply("[{\"op\":\"set\",\"object\":\"Sorter\",\"key\":\"chuteConditions\",\"value\":[\"item.a == 1\",\"\",\"\"]}]");
            CollectionAssert.AreEqual(new[] { "item.a == 1", "", "" }, Get<UnityCrossBeltSorter>("Sorter").chuteConditions,
                                      "a condition for the first chute only is not the condition of every chute");
            SimuLeanCommands.Set("Sorter", "chuteConditions", "[]");
            CollectionAssert.IsEmpty(Get<UnityCrossBeltSorter>("Sorter").chuteConditions);
        }

        [Test]
        public void AnEmptyItemInTheMiddleOfANumberListIsRefused()
        {
            Add("Conveyor", "Lane");
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set("Lane", "laneLengths", "4,,6"));
            StringAssert.Contains("item 2", e.Message);
        }

        // ── a conveyor's bed ────────────────────────────────────────────────

        [Test]
        public void AStraightBedMadeAnInclineKeepsItsLengthAndGivesItToTheLane()
        {
            Add("Conveyor", "Slide");
            SimuLeanCommands.Set("Slide", "laneLengths", "5.8");
            var bed = Get<UnityRollerConveyor>("Slide");
            string path = SimuLeanCommands.PathOf(bed.transform);
            var answer = SimuLeanCommands.Set(path, "segments[0].kind", "Incline");
            StringAssert.Contains("5.8", Warnings(answer), "the length it took is told");
            SimuLeanCommands.Set(path, "segments[0].rise", "-3.4");
            Assert.AreEqual(5.8f, bed.segments[0].length, 1e-3f);
            Assert.AreEqual(Mathf.Sqrt(5.8f * 5.8f + 3.4f * 3.4f), Get<UnityLengthLimitedQueue>("Slide").laneLengths[0], 1e-3f, "the lane reads its bed's length at once");
        }

        [Test]
        public void APieceOfABedWithoutALengthIsAProblemOfTheConveyors()
        {
            Add("Conveyor", "Drop");
            var bed = Get<UnityRollerConveyor>("Drop");
            bed.segments = new List<ConveyorSegment> { ConveyorSegment.Straight(2f), ConveyorSegment.Incline(0f, -3f) };
            bed.Rebuild();
            var found = ConveyorLayout.Check(ConveyorLayout.Bodies(Root_)).Where(p => p.Kind == ConveyorLayout.ProblemKind.EmptyPiece).ToList();
            Assert.AreEqual(1, found.Count);
            StringAssert.Contains("vertical drop", found[0].Text);
            StringAssert.Contains("segments[1].length", found[0].Fix);
            bed.segments[1] = ConveyorSegment.Incline(5f, -3f);
            bed.Rebuild();
            Assert.IsFalse(ConveyorLayout.Check(ConveyorLayout.Bodies(Root_)).Any(p => p.Kind == ConveyorLayout.ProblemKind.EmptyPiece));
        }

        [Test]
        public void LegsThatEndAboveTheFloorAreTold()
        {
            Add("Conveyor", "High");
            CollectionAssert.IsEmpty(ConveyorLayout.RaisedLegs(Root_), "on the floor");
            SimuLeanEditCommands.MoveCommand("High", "", "", "", "", "", "", "", "", "", "", "", "", false, false, "", y: "3");
            Assert.AreEqual(3f, GameObject.Find("High").transform.position.y, 1e-4f, "moved straight up");
            StringAssert.Contains("'High' (3.00 m)", string.Join(" ", ConveyorLayout.RaisedLegs(Root_)));
            Get<UnityRollerConveyor>("High").generateLegs = false;
            CollectionAssert.IsEmpty(ConveyorLayout.RaisedLegs(Root_), "without legs there is nothing to tell");
        }

        [Test]
        public void AListOfEditsThatIsUndoneLeavesNothingDrawnFromThem()
        {
            Add("Conveyor", "Slide");
            Add("UnitySign", "Notice", 5);
            SimuLeanCommands.Set("Slide", "laneLengths", "5");
            SimuLeanCommands.Set("Notice", "text", "before");
            var bed = Get<UnityRollerConveyor>("Slide");
            float Drop() => bed.GetComponent<MeshFilter>().sharedMesh.bounds.size.y;
            string Shown() => string.Join(" ", GameObject.Find("Notice").GetComponentsInChildren<TextMesh>(true).Select(t => t.text));
            float drop = Drop();
            string shown = Shown(), path = SimuLeanCommands.PathOf(bed.transform);
            string ops = $"[{{\"op\":\"set\",\"object\":\"{path}\",\"key\":\"segments[0].kind\",\"value\":\"Incline\"}}," +
                         $"{{\"op\":\"set\",\"object\":\"{path}\",\"key\":\"segments[0].rise\",\"value\":\"-3\"}}," +
                         "{\"op\":\"set\",\"object\":\"Notice\",\"key\":\"text\",\"value\":\"after\"}]";
            SimuLeanCommands.Apply(ops, validateOnly: true);
            Assert.AreEqual(drop, Drop(), 1e-3f, "the bed as it was");
            Assert.AreEqual(5f, Get<UnityLengthLimitedQueue>("Slide").laneLengths[0], 1e-3f);
            Assert.AreEqual(shown, Shown(), "the sign as it was");
            SimuLeanCommands.Apply(ops);
            Assert.Greater(Drop(), drop + 2f, "a list that is kept is drawn");
            StringAssert.Contains("after", Shown());
        }

        [Test]
        public void ARenameLeavesTheReadsOfAListOfTheSameName()
        {
            Add("UnityQueue", "Buffer");
            Add("UnityQueue", "Reader", 5);
            var list = new GameObject("Orders list").AddComponent<UnitySimList>();
            list.transform.SetParent(Root_.transform);
            list.listName = "Buffer";
            var reader = Get<UnityQueue>("Reader");
            reader.exitLabels = new List<string> { "a = content('Buffer') + list('Buffer', 'content')" };
            SimuLeanEditCommands.RenameOf("Buffer", "Lane");
            Assert.AreEqual("a = content('Lane') + list('Buffer', 'content')", reader.exitLabels[0], "the list keeps its name");
            SimuLeanEditCommands.RenameOf("Orders list", "Orders");
            Assert.AreEqual("a = content('Lane') + list('Orders', 'content')", reader.exitLabels[0], "read by the list's own name");
        }

        // ── looks ───────────────────────────────────────────────────────────

        [Test]
        public void EachSignKeepsTheColourOfItsBoard()
        {
            Add("UnitySign", "Yellow");
            Add("UnitySign", "Blue", 5);
            SimuLeanCommands.Set("Yellow", "text", "1");
            SimuLeanCommands.Set("Blue", "boardColor", "#0000FF");
            Color Board(string name) => GameObject.Find(name).GetComponentsInChildren<Renderer>().First(r => r.name == "Panel").sharedMaterial.color;
            Assert.AreEqual((Color32)Color.blue, (Color32)Board("Blue"));
            Assert.AreEqual((Color32)new Color(1f, 0.85f, 0.2f), (Color32)Board("Yellow"));
        }

        [Test]
        public void AStationShownAsNothingLosesItsStandInAtOnce()
        {
            Add("UnityMultiServer", "Data");
            Object.DestroyImmediate(GameObject.Find("Data").GetComponent<StationModel>());   // one that never had a look
            var standIn = GameObject.Find("Data").transform.Find(StationModel.StandInChild);
            Assert.IsNotNull(standIn, "a placed Multi-Server is drawn as its stand-in");
            var body = standIn.gameObject;
            SimuLeanCommands.Set("Data", "look", "None");
            Assert.IsFalse(body.activeSelf, "hidden without opening the scene again");
            SimuLeanCommands.Set("Data", "look", "Model");
            Assert.IsTrue(body.activeSelf);
            StringAssert.Contains("look value=None", Warnings(SimuLeanCommands.Set("Data", "hiddenParts", "Anything")));
        }

        [Test]
        public void ItemsWithoutAMeshNorASizeAreToldWhenALaneMeasuresThem()
        {
            Add("UnitySource", "Bags");
            Add("Conveyor", "Belt", 8);
            SimuLeanCommands.Connect("Bags", "Belt");
            var source = Get<UnitySource>("Bags");
            var nothing = new GameObject("Nothing");
            nothing.transform.SetParent(Root_.transform, false);
            source.itemPrefab = nothing;
            StringAssert.Contains("'Belt' counts each as", string.Join(" ", ItemLookCheck.Warnings(Root_)));
            source.createLabels.Add("length = 0.7");
            CollectionAssert.IsEmpty(ItemLookCheck.Warnings(Root_), "the label gives them their length");
        }

        [Test]
        public void AMobilityWordTheViewsDoNotKnowIsTold()
        {
            Add("UnitySource", "Patients");
            Add("UnitySink", "Home", 8);
            SimuLeanCommands.Connect("Patients", "Home");
            var source = Get<UnitySource>("Patients");
            source.createLabels.Add("mobility = pick(0.8, 'Walk', 0.2, 'Scooter')");
            string told = Warnings(SimuLeanCommands.Validate());
            StringAssert.Contains("'Scooter'", told);
            StringAssert.Contains("Wheelchair", told, "the words there are");
            SimuLeanCommands.Set("Patients", "createLabels", "mobility = pick(0.8, 'walk', 0.2, 'Wheelchair')");
            CollectionAssert.Contains(source.createLabels, "mobility = pick(0.8, 'walk', 0.2, 'Wheelchair')");
            StringAssert.DoesNotContain("mobility", Warnings(SimuLeanCommands.Validate()));
        }

        [Test]
        public void PartsWhoseLookIsDestroyedBeforeTheyAreTakenOutAreTold()
        {
            Add("UnityCombiner", "Load");
            Add("UnitySeparator", "Unload", 8);
            SimuLeanCommands.Connect("Load", "Unload");
            var load = Get<UnityCombiner>("Load");
            load.visualMode = UnityCombiner.VisualMode.MainOnly;
            StringAssert.Contains("'Unload' takes them out again", string.Join(" ", ItemLookCheck.Warnings(Root_)));
            load.visualMode = UnityCombiner.VisualMode.Attach;
            CollectionAssert.IsEmpty(ItemLookCheck.Warnings(Root_));
        }

        // ── names ───────────────────────────────────────────────────────────

        [Test]
        public void AnExpressionThatReadsARenamedElementFollowsItsNewName()
        {
            Add("UnityQueue", "Buffer");
            Add("UnityMultiServer", "Reader", 6);
            SimuLeanCommands.Set("Reader", "entryLabels", "n = content('Buffer'), kind = 'Buffer'");
            var answer = J(SimuLeanEditCommands.RenameOf("Buffer", "Store"));
            CollectionAssert.AreEqual(new[] { "n = content('Store')", "kind = 'Buffer'" }, Get<UnityMultiServer>("Reader").entryLabels,
                                      "the function's name follows; a text that may be just a word does not");
            StringAssert.Contains("Reader.entryLabels", answer["renamedInTexts"].ToString());
            StringAssert.Contains("still names 'Buffer'", answer["warnings"].ToString());
            Undo.PerformUndo();
            Assert.IsNotNull(GameObject.Find("Buffer"), "one undo step");
            Assert.AreEqual("n = content('Buffer')", Get<UnityMultiServer>("Reader").entryLabels[0], "the expression with it");
        }

        // ── scenes ──────────────────────────────────────────────────────────

        [Test]
        public void ASceneWithOnlyItsSetUpHoldsNoWork()
        {
            var scene = Root_.scene;
            new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            new GameObject("Directional Light", typeof(Light));
            SimuLeanSceneSetup.SetUpScene(scene);
            Assert.IsTrue(SimuLeanTestRunner.HoldsOnlySetUp(scene));
            Add("UnityQueue", "Mine");
            Assert.IsFalse(SimuLeanTestRunner.HoldsOnlySetUp(scene), "an element is someone's work");
        }

        // ── conveyors that do not meet ──────────────────────────────────────

        private static List<ConveyorLayout.Problem> Jumps()
            => ConveyorLayout.Check(ConveyorLayout.Bodies(Root_), ConveyorLayout.Sorters(Root_)).Where(p => p.Kind == ConveyorLayout.ProblemKind.Jump).ToList();

        [Test]
        public void ItemsThatJumpBetweenTwoConveyorsAreTold()
        {
            Add("Conveyor", "Near", 0);
            Add("Conveyor", "Far", 40);
            SimuLeanCommands.Connect("Near", "Far", "none");
            var jump = Jumps().Single();
            Assert.IsTrue(jump.Warning);
            StringAssert.Contains("in no time", jump.Text);
            Assert.Greater(jump.Amount, 20f);
            // a team that carries them is what is between the two
            SimuLeanCommands.AddTeam("Carts", 1);
            SimuLeanCommands.Set("Far", "transportBy.team", "Carts");
            StringAssert.Contains("transportBy of the first", Jumps().Single().Text, "it carries what leaves Far, not what comes to it");
            SimuLeanCommands.Set("Far", "transportBy.team", "");
            SimuLeanCommands.Set("Near", "transportBy.team", "Carts");
            CollectionAssert.IsEmpty(Jumps());
            Object.DestroyImmediate(GameObject.Find("Carts"));
        }

        [Test]
        public void AConveyorAwayFromItsSorterOutletIsTold()
        {
            Add("UnityCrossBeltSorter", "Loop");
            Add("Conveyor", "Out", 0);
            SimuLeanCommands.Connect("Loop", "Out", "none");
            var sorter = Get<UnityCrossBeltSorter>("Loop");
            var lane = Get<UnityLengthLimitedQueue>("Out");
            void StartAt(Vector3 p)
            {
                var b = ConveyorLayout.LaneBody(lane);
                lane.transform.position += new Vector3(p.x - b.Entry.x, 0f, p.z - b.Entry.z);
            }
            var outlet = sorter.OutletsWorld()[0];
            StartAt(outlet);
            CollectionAssert.IsEmpty(Jumps());
            StartAt(outlet + new Vector3(0f, 0f, -5f));
            StringAssert.Contains("outlet 1", Jumps().Single().Text);
        }

        [Test]
        public void ACornerKeepsTheLengthOfTheWayAndSaysSo()
        {
            var a = Lane("A", new Vector3(10, 0, 0), 0f);
            var b = Lane("B", new Vector3(10, 0, 8), -90f);
            float before = a.laneLengths[0] + b.laneLengths[0];
            var answer = J(SimuLeanCommands.Connect("A", "B"));
            StringAssert.Contains("keeps its length", (string)answer["conveyor"]["path"]);
            var corner = Get<UnityTransfer>("A Corner");
            float through = corner.moduleLength / 2f + UnityTransfer.Leg(corner.moduleLength, corner.moduleWidth, -90f);
            Assert.AreEqual(before, a.laneLengths[0] + b.laneLengths[0] + through, 0.01f);
        }

        // an 8 m conveyor that ends at `exit`
        private static UnityLengthLimitedQueue Lane(string name, Vector3 exit, float yaw)
        {
            Add("Conveyor", name);
            var lane = Get<UnityLengthLimitedQueue>(name);
            lane.transform.SetPositionAndRotation(exit, Quaternion.Euler(0f, yaw, 0f));
            lane.laneLengths[0] = 8f;
            lane.FitLaneViews();
            return lane;
        }

        // ── names ───────────────────────────────────────────────────────────

        [Test]
        public void AnElementMadeLaterInTheListOrAPartOfASorterIsNotMissing()
        {
            var answer = SimuLeanCommands.Apply("[{\"op\":\"add\",\"type\":\"Queue\",\"name\":\"First\",\"parent\":\"" + Root + "\"}," +
                "{\"op\":\"set\",\"object\":\"First\",\"key\":\"inputStrategy.condition\",\"value\":\"content('Later') + content('Ring_Ring00') < 3\"}," +
                "{\"op\":\"set\",\"object\":\"First\",\"key\":\"entryLabels\",\"value\":\"n = content('Nowhere')\"}," +
                "{\"op\":\"add\",\"type\":\"Queue\",\"name\":\"Later\",\"parent\":\"" + Root + "\"}," +
                "{\"op\":\"add\",\"type\":\"UnityCrossBeltSorter\",\"name\":\"Ring\",\"parent\":\"" + Root + "\"}]");
            string warnings = Warnings(answer);
            StringAssert.DoesNotContain("'Later'", warnings);
            StringAssert.DoesNotContain("Ring_Ring00", warnings);
            StringAssert.Contains("No element 'Nowhere'", warnings);
        }

        // ── reactions and models by name ────────────────────────────────────

        [Test]
        public void AVisualActionOnAnotherElementsPartIsTold()
        {
            Add("Queue", "Here"); Add("Queue", "There", 5);
            foreach (string n in new[] { "Here", "There" }) SimuLeanCommands.PlaceModel("Marker", name: "Flag" + n, parent: n);
            SimuLeanCommands.AddElement("Reaction", "Show", 0, 0, 0, Root);
            var r = GameObject.Find("Show").GetComponent<UnityReaction>();
            r.sources.Add(Get<UnityQueue>("Here"));
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.HidePart, part = "FlagHere" });
            CollectionAssert.IsEmpty(ItemLookCheck.Warnings(Root_).Where(w => w.Contains("'Show'")));
            r.actions[0].target = Get<UnityQueue>("There");
            StringAssert.Contains("Listen to 'There'", ItemLookCheck.Warnings(Root_).Single(w => w.Contains("'Show'")));
            r.actions[0].target = null;
            r.actions[0].part = "FlagThere";
            StringAssert.Contains("'FlagThere'", ItemLookCheck.Warnings(Root_).Single(w => w.Contains("'Show'")));
        }

        [Test]
        public void AModelNamedWithoutItsFolderIsSuggested()
        {
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel("ConveyorKit_PopUpTransfr", parent: Root));
            StringAssert.Contains("'ConveyorKit/ConveyorKit_PopUpTransfer'", e.Message);
            Assert.AreEqual("", LibraryModels.DidYouMean("zzqqxxyyww"));
        }

        // ── several objects removed ─────────────────────────────────────────

        [Test]
        public void SeveralObjectsAreRemovedByTheirNumbersOfNowOrNotAtAll()
        {
            for (int i = 0; i < 4; i++) SimuLeanCommands.PlaceModel("Marker", name: "Post", x: i, parent: Root);
            int Posts() => Root_.transform.Cast<Transform>().Count(t => t.name == "Post");
            Assume.That(Posts(), Is.EqualTo(4));
            Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Remove(objects: "Post#1;Post#2;Post#9"));
            Assert.AreEqual(4, Posts(), "one of them is not there: none is removed");
            new GameObject("Plain").transform.SetParent(Root_.transform);
            StringAssert.Contains("None of the 2", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Remove(objects: "Post#1;Plain")).Message);
            Assert.AreEqual(4, Posts(), "one of them may not go: the one before it is back");
            SimuLeanEditCommands.Remove(objects: "Post#1;Post#2;Post#3;Post#4");
            Assert.AreEqual(0, Posts());
        }
    }
}
