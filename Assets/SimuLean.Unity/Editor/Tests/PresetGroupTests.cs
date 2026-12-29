using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A preset of several parts is one thing by the name it was placed with: its parts carry that name wherever it is read, and the
    /// commands move, rename, remove and repeat it whole. A parent object made by hand is never taken for one.
    /// </summary>
    public class PresetGroupTests : SceneTestFixture
    {
        private const string Root = "GroupModel";
        protected override string RootName => Root;

        private static JObject J(object answer) => JObject.FromObject(answer);
        private static string Texts(object answer, string key) => string.Join(" | ", (J(answer)[key] as JArray ?? new JArray()).Select(x => (string)x));
        private static JObject Place(string preset, string name = "", float x = 0f, float z = 0f) => J(SimuLeanCommands.AddElement(preset, name, x, 0, z, Root));
        private GameObject Child(string name) => Test.Root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name)?.gameObject;
        private T Part<T>(string name) where T : Component => Child(name) is GameObject go ? go.GetComponent<T>() : null;
        private static List<string> PartNames(GameObject group) => SimuLeanCommands.PartsOf(group).Select(p => p.name).ToList();

        // a group as a preset places it: two stations, their team, a node, a reaction; "Line A" is in the parts' names and texts
        private GameObject MakeGroup(string name, float z = 0f)
        {
            var root = new GameObject(name);
            root.transform.SetParent(Test.Root.transform, false);
            root.transform.position = new Vector3(0f, 0f, z);
            T Make<T>(string part, float x) where T : Component
            {
                var go = new GameObject($"{name} {part}");
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = new Vector3(x, 0f, 0f);
                return go.AddComponent<T>();
            }
            var buffer = Make<UnityQueue>("Buffer", 0f);
            var press = Make<UnityMultiServer>("Press", 4f);
            buffer.nextElements = new List<SElement> { press };
            press.location = Make<UnityTransportNode>("Point", 4f);
            var crew = Make<UnityResourceTeam>("Crew", 6f);
            crew.AddMembers(2);
            press.processBy.team = crew;
            press.entryLabels = new List<string> { $"n = content('{name} Buffer')", $"to = '{name} Press'" };
            var told = Make<UnityReaction>("Told", 0f);
            told.sources = new List<SElement> { press };
            told.actions = new List<UnityReaction.ActionSpec> { new UnityReaction.ActionSpec { kind = SimuLean.Signals.ReactionActionKind.SendMessage, message = $"{name} Press Ready" } };
            PresetGroup.Mark(root);
            return root;
        }

        // ── placed with a name ──────────────────────────────────────────────

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void ThePartsOfAPresetTakeTheNameItIsPlacedWith()
        {
            var placed = Place("Two-Level Screening", "L9");
            Assert.AreEqual("L9", (string)placed["name"]);
            CollectionAssert.IsEmpty(PartNames(Child("L9")).Where(n => !n.StartsWith("L9 ")), "every part");
            StringAssert.Contains("L9 Machine (", placed["contains"].ToString(), "the answer gives the names to connect");
            var messages = Child("L9").GetComponentsInChildren<UnityReaction>(true).SelectMany(r => r.actions).Select(a => a.message).Where(m => m != "").Distinct().ToList();
            CollectionAssert.AreEqual(new[] { "L9 Decision Belt Cleared" }, messages, "the message made with a part's name");
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void TwoNamedCopiesOfAPresetAreIndependent()
        {
            Place("Make-Up Carousel");   // the first takes the preset's own names, so the next get numbers
            Place("Make-Up Carousel", "C1", z: 30f);
            Place("Make-Up Carousel", "C2", z: 60f);
            Assert.IsNotNull(Child("Make-Up Carousel Slide"), "without a name, as ever");
            foreach (string name in new[] { "C1", "C2" })
            {
                CollectionAssert.AreEquivalent(new[] { $"{name} Loop", $"{name} Slide" }, PartNames(Child(name)), "without the number the preset's own name needed");
                var loop = Part<UnityCrossBeltSorter>($"{name} Loop");
                string condition = Part<UnityLengthLimitedQueue>($"{name} Slide").inputStrategy.condition;
                foreach (string part in loop.PartNames()) StringAssert.Contains($"content('{part}')", condition, "the slide reads its own loop's parts");
                StringAssert.DoesNotContain("Make-Up", condition);
            }
        }

        [RequiresPack(SimuLeanPacks.Intralogistics)]
        [Test]
        public void AValueThatNamesAPartFollowsIt()
        {
            Place("Tote Spur Module", "S1");
            Assert.AreEqual("item.dest == 'S1 Spur In' && content('S1 Spur In') <", Part<UnityTransfer>("S1 Divert").outputStrategy.routingExpression.Split('<')[0] + "<");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void PartsWithoutThePresetsNameGetTheGivenOneBeforeTheirOwn()
        {
            Place("Outpatient Clinic", "North");
            Place("Outpatient Clinic", "South", z: 30f);
            foreach (string name in new[] { "North", "South" })
            {
                Assert.IsNotNull(Part<UnityMultiServer>($"{name} Consultation Room"));
                var doctors = Part<UnityResourceTeam>($"{name} Doctors");
                Assert.AreEqual($"{name} Doctors_1", doctors.members[0].name);
                Assert.AreSame(doctors, Part<UnityMultiServer>($"{name} Consultation Room").processBy.team);
            }
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void TheMembersOfATeamPresetTakeItsName()
        {
            Place("Baggage Trains", "L9");
            CollectionAssert.AreEqual(new[] { "L9_1" }, Part<UnityResourceTeam>("L9").members.Select(m => m.name).Take(1).ToArray());
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void APresetPlacedWithoutANameKeepsItsNames()
        {
            Place("Two-Level Screening");
            Assert.IsNotNull(Child("Two-Level Screening Machine"));
            Assert.IsNotNull(Child("Two-Level Screening To Next Check"));
        }

        [RequiresPack(SimuLeanPacks.Airport)]
        [Test]
        public void AnElementThatHasThePartsNewNameLeavesNothingPlaced()
        {
            Test.Make<UnityQueue>("L9 Machine");
            StringAssert.Contains("'L9 Machine'", Assert.Throws<ArgumentException>(() => Place("Two-Level Screening", "L9")).Message);
            Assert.IsNull(Child("L9"));
            Assert.AreEqual(1, SimuLeanCommands.PartsOf(Test.Root).Count);
        }

        // ── moved, renamed, removed ─────────────────────────────────────────

        [Test]
        public void AGroupIsMovedByItsNameInOneStep()
        {
            var group = MakeGroup("Line A");
            var answer = J(SimuLeanEditCommands.MoveOf("Line A", 10f, 5f));
            Assert.AreEqual("Line A", (string)answer["moved"]);
            Assert.AreEqual(new Vector3(14f, 0f, 5f), Child("Line A Point").transform.position, "its nodes with it");
            CollectionAssert.IsEmpty((JArray)answer["overlaps"], "its parts stand to one another as they did: " + answer);
            Undo.PerformUndo();
            Assert.AreEqual(Vector3.zero, group.transform.position);
            SimuLeanEditCommands.Move("Line A", x: "10", z: "5", rotY: "90");
            Assert.AreEqual(1f, Child("Line A Press").transform.position.z, 1e-3f, "turned about its own place: 4 m along its X are now towards -Z");
            Undo.PerformUndo();
            Assert.AreEqual(Vector3.zero, group.transform.position);
            Assert.AreEqual(0f, group.transform.eulerAngles.y, 1e-3f, "the turn and the move are one step");
        }

        [Test]
        public void ARenamedGroupGivesItsNameToItsPartsAndToWhatReadsThem()
        {
            MakeGroup("Line A");
            var reader = Test.Make<UnityQueue>("Reader");
            reader.entryLabels = new List<string> { "a = content('Line A Buffer')", "b = 'Line A Buffer'" };
            var answer = J(SimuLeanEditCommands.RenameOf("Line A", "Line B"));
            var press = Part<UnityMultiServer>("Line B Press");
            CollectionAssert.AreEqual(new[] { "n = content('Line B Buffer')", "to = 'Line B Press'" }, press.entryLabels, "its own texts say its parts");
            Assert.AreEqual("Line B Press Ready", Part<UnityReaction>("Line B Told").actions[0].message);
            CollectionAssert.AreEqual(new[] { "Line B Crew_1", "Line B Crew_2" }, Part<UnityResourceTeam>("Line B Crew").members.Select(m => m.name).ToArray());
            Assert.IsNotNull(Child("Line B Point"));
            CollectionAssert.AreEqual(new[] { "a = content('Line B Buffer')", "b = 'Line A Buffer'" }, reader.entryLabels, "elsewhere a value may be just a word");
            StringAssert.Contains("Reader.entryLabels[1] still names 'Line A Buffer'", Texts(answer, "warnings"));
            StringAssert.Contains("Line A Press → Line B Press", Texts(answer, "parts"));
            Undo.PerformUndo();
            Assert.IsNotNull(Child("Line A Press"), "one undo step");
            Assert.AreEqual("a = content('Line A Buffer')", reader.entryLabels[0]);
            Assert.AreEqual("Line A", Child("Line A").GetComponent<PresetGroup>().partsName);
        }

        [Test]
        public void AGroupThatAPersonChangedIsStillRenamedAndSaysWhatKeepsItsName()
        {
            var group = MakeGroup("Line A");
            Child("Line A Buffer").name = "Infeed";
            UnityEngine.Object.DestroyImmediate(Child("Line A Told"));
            var added = new GameObject("Extra");
            added.transform.SetParent(group.transform, false);
            added.AddComponent<UnityQueue>();
            group.name = "Hall";   // in the Hierarchy: the parts still carry the name before
            var answer = SimuLeanEditCommands.RenameOf("Hall", "Line B");
            Assert.IsNotNull(Child("Line B Press"));
            Assert.IsNotNull(Child("Infeed"));
            StringAssert.Contains("'Infeed'", Texts(answer, "warnings"));
            StringAssert.Contains("'Extra'", Texts(answer, "warnings"));
        }

        [Test]
        public void ANameThatOnlyStartsAlikeIsNotTheGroups()
        {
            MakeGroup("Line A");
            MakeGroup("Line A2", 20f);
            SimuLeanEditCommands.RenameOf("Line A", "Line B");
            Assert.IsNotNull(Child("Line A2 Press"));
            Assert.AreEqual("n = content('Line A2 Buffer')", Part<UnityMultiServer>("Line A2 Press").entryLabels[0]);
        }

        [Test]
        public void ARemovedGroupSaysWhatWentAndWhatPointedAtIt()
        {
            MakeGroup("Line A");
            var feeder = Test.Make<UnityQueue>("Feeder");
            feeder.nextElements = new List<SElement> { Part<UnityQueue>("Line A Buffer") };
            feeder.entryLabels = new List<string> { "n = content('Line A Buffer')" };
            var answer = J(SimuLeanEditCommands.Remove("Line A"));
            Assert.IsNull(Child("Line A"));
            CollectionAssert.AreEquivalent(new[] { "Line A Buffer", "Line A Press", "Line A Point", "Line A Crew", "Line A Told" }, answer["contained"].Select(x => (string)x).ToArray());
            StringAssert.Contains("Feeder.nextElements", Texts(answer, "referencesCleared"));
            StringAssert.Contains("Feeder.entryLabels[0] still names 'Line A Buffer'", Texts(answer, "warnings"));
            Undo.PerformUndo();
            Assert.IsNotNull(Child("Line A Press"), "one undo step");
            Assert.AreEqual("Line A Buffer", feeder.nextElements.Single().name);
        }

        [Test]
        public void AParentObjectMadeToTidyTheSceneIsNoGroup()
        {
            var tidy = new GameObject("Area");
            tidy.transform.SetParent(Test.Root.transform, false);
            Test.Make<UnityQueue>("Area Buffer").transform.SetParent(tidy.transform);
            foreach (var refused in new TestDelegate[] { () => SimuLeanEditCommands.MoveOf("Area", 1f, 1f), () => SimuLeanEditCommands.RenameOf("Area", "Zone"), () => SimuLeanEditCommands.Remove("Area") })
            {
                string said = Assert.Throws<ArgumentException>(refused).Message;
                StringAssert.Contains("'Area Buffer'", said, "what it holds");
                StringAssert.Contains("only when a preset placed it", said, "and why not");
            }
            Assert.IsNotNull(Child("Area Buffer"));
        }

        [RequiresPack(SimuLeanPacks.Intralogistics)]
        [Test]
        public void AGroupWithAPartOfItsNameIsTheOneMovedAndThePartTheOneSet()
        {
            Place("Put Wall + Packing Benches", "W1");
            SimuLeanCommands.Set("W1", "openOrders", "7");
            Assert.AreEqual(7, Child("W1").GetComponentInChildren<UnityPickingStation>(true).openOrders);
            SimuLeanEditCommands.MoveOf("W1", 12f, 0f);
            Assert.AreEqual(12f, Child("W1").transform.position.x, 1e-3f);
            Assert.AreEqual(12f, Child("W1").GetComponentInChildren<UnityPickingStation>(true).transform.position.x, 1e-3f);
        }

        // ── in a list, repeated ─────────────────────────────────────────────

        [Test]
        public void AListTakesAGroupByItsName()
        {
            MakeGroup("Line A");
            MakeGroup("Line C", 20f);
            SimuLeanCommands.Apply("[{\"op\":\"move\",\"object\":\"Line A\",\"x\":3,\"z\":8},{\"op\":\"rename\",\"object\":\"Line A\",\"newName\":\"Line B\"}," +
                                   "{\"op\":\"set\",\"object\":\"Line B Press\",\"key\":\"capacity\",\"value\":3},{\"op\":\"remove\",\"object\":\"Line C\"}]");
            Assert.AreEqual(new Vector3(7f, 0f, 8f), Child("Line B Press").transform.position);
            Assert.AreEqual(3, Part<UnityMultiServer>("Line B Press").capacity);
            Assert.IsNull(Child("Line C Press"));
            Undo.PerformUndo();
            Assert.IsNotNull(Child("Line A Press"), "one undo step");
            Assert.IsNotNull(Child("Line C Press"));
        }

        [Test]
        public void TheCopiesOfAGroupAreGroupsOfTheirOwn()
        {
            MakeGroup("Line A");
            SimuLeanCommands.Repeat("Line A", 2, "0,0,10");
            var press = Part<UnityMultiServer>("Line A_2 Press");
            Assert.IsNotNull(press, "the copy's name before the part's own");
            CollectionAssert.AreEqual(new[] { "n = content('Line A_2 Buffer')", "to = 'Line A_2 Press'" }, press.entryLabels);
            Assert.AreEqual("Line A_2 Press Ready", Part<UnityReaction>("Line A_2 Told").actions[0].message);
            Assert.AreSame(Part<UnityResourceTeam>("Line A_2 Crew"), press.processBy.team);
            Assert.AreEqual("Line A_2 Crew_1", press.processBy.team.members[0].name);
            Assert.AreEqual("n = content('Line A Buffer')", Part<UnityMultiServer>("Line A Press").entryLabels[0], "the original keeps its own");
            SimuLeanEditCommands.RenameOf("Line A_2", "Line D");
            Assert.IsNotNull(Child("Line D Press"));
            Assert.IsNotNull(Child("Line A_1 Press"));
        }

        [Test]
        public void AGroupInACopiedParentGetsANameOfItsOwn()
        {
            var area = new GameObject("Area");
            area.transform.SetParent(Test.Root.transform, false);
            MakeGroup("Line A").transform.SetParent(area.transform);
            SimuLeanCommands.Repeat("Area", 1, "0,0,10");
            Assert.AreEqual("n = content('Line A_1 Buffer')", Part<UnityMultiServer>("Line A_1 Press").entryLabels[0]);
            SimuLeanEditCommands.MoveOf("Line A_1", 0f, 30f);
            Assert.AreEqual(30f, Child("Line A_1 Press").transform.position.z, 1e-3f);
        }

        [Test]
        public void CopiesNamedWithoutTheOriginalsNameKeepTheirPartsApart()
        {
            var group = MakeGroup("Clinic");
            Child("Clinic Buffer").name = "Arrivals";
            Child("Clinic Press").name = "Room";
            Part<UnityMultiServer>("Room").entryLabels = new List<string> { "n = content('Arrivals')" };
            SimuLeanCommands.Repeat("Clinic", 2, "0,0,10", "Ward {i}");
            foreach (string name in new[] { "Ward 1", "Ward 2" })
            {
                CollectionAssert.AreEquivalent(new[] { $"{name} Arrivals", $"{name} Room", $"{name} Crew" }, PartNames(Child(name)));
                Assert.IsNotNull(Part<UnityTransportNode>($"{name} Point"));
                Assert.IsNotNull(Part<UnityReaction>($"{name} Told"));
                Assert.AreEqual($"n = content('{name} Arrivals')", Part<UnityMultiServer>($"{name} Room").entryLabels[0]);
            }
            CollectionAssert.Contains(PartNames(group), "Arrivals", "the original keeps its own");
        }

        [Test]
        public void ARenameThatWouldGiveTwoPartsOneNameIsRefused()
        {
            var group = MakeGroup("Line A");
            group.name = "Hall";   // in the Hierarchy, with a part named after it
            Child("Line A Buffer").name = "Hall Press";
            string said = Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.RenameOf("Hall", "South")).Message;
            StringAssert.Contains("'Hall Press'", said);
            StringAssert.Contains("'Line A Press'", said);
            StringAssert.Contains("'South Press'", said);
            Assert.IsNotNull(Child("Hall"), "nothing renamed");
            Assert.IsNotNull(Child("Line A Press"));
        }

        [Test]
        public void ARenameToANameThatAnotherObjectsPartHasIsRefused()
        {
            MakeGroup("Line A");
            Test.Make<UnityQueue>("Line B Press");
            StringAssert.Contains("'Line B Press', the new name of 'Line A Press', is already the name of",
                                  Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.RenameOf("Line A", "Line B")).Message);
            Assert.IsNotNull(Child("Line A Buffer"), "nothing renamed");
        }

        [Test]
        public void ACopyWithAPartsNameThatIsTakenLeavesNothingCopied()
        {
            MakeGroup("Line A");
            Test.Make<UnityQueue>("Line A_2 Press");
            object answer = null;
            string said = "";
            try { answer = SimuLeanCommands.Repeat("Line A", 2, "0,0,10"); }
            catch (Exception e) { said = e.Message; }
            StringAssert.Contains("'Line A_2 Press', the new name of 'Line A Press', is already the name of", said + (answer == null ? "" : J(answer).ToString()));
            Assert.IsNull(Child("Line A_1"), "the first copy neither");
        }

        [Test]
        public void AValueThatIsOnlyTheGroupsNameIsLeftAndTold()
        {
            MakeGroup("A");
            const string line = "mine = item.line == 'A'";   // the label's value comes from a source outside
            Part<UnityMultiServer>("A Press").entryLabels.Add(line);
            Part<UnityReaction>("A Told").actions[0].message = "A";
            var copied = J(SimuLeanCommands.Repeat("A", 1, "0,0,10"));
            Assert.AreEqual(line, Part<UnityMultiServer>("A_1 Press").entryLabels[2]);
            Assert.AreEqual("A", Part<UnityReaction>("A_1 Told").actions[0].message);
            StringAssert.Contains("A_1 Press.entryLabels[2] still has 'A'", Texts(copied, "warnings"));
            var renamed = J(SimuLeanEditCommands.RenameOf("A", "North"));
            var press = Part<UnityMultiServer>("North Press");
            Assert.AreEqual("n = content('North Buffer')", press.entryLabels[0], "a part's name follows");
            Assert.AreEqual(line, press.entryLabels[2]);
            Assert.AreEqual("A", Part<UnityReaction>("North Told").actions[0].message);
            StringAssert.Contains("North Press.entryLabels[2] still names 'A'", Texts(renamed, "warnings"));
        }

        [Test]
        public void AValueThatNamesThePartNamedAsItsGroupFollowsIt()
        {
            MakeGroup("W1");
            Child("W1 Buffer").name = "W1";   // as a put wall and its station
            Part<UnityMultiServer>("W1 Press").entryLabels = new List<string> { "to = 'W1'" };
            SimuLeanEditCommands.RenameOf("W1", "W2");
            Assert.AreEqual("to = 'W2'", Part<UnityMultiServer>("W2 Press").entryLabels[0]);
            Assert.AreEqual("W2", Child("W2").GetComponentInChildren<UnityQueue>().name);
        }

        [Test]
        public void ATurnedGroupTellsTheRailThatDoesNotTurnWithIt()
        {
            MakeGroup("Line A");
            Part<UnityResourceTeam>("Line A Crew").useRail = true;
            StringAssert.Contains("The rail of 'Line A Crew'", Texts(SimuLeanEditCommands.Move("Line A", rotY: "90"), "warnings"));
            StringAssert.DoesNotContain("The rail of", Texts(SimuLeanEditCommands.Move("Line A", rotY: "90"), "warnings"), "it stands so already");
        }

        [Test]
        public void ATurnedGroupTellsTheAxisSpeedsToSwap()
        {
            MakeGroup("Line A");
            var crew = Part<UnityResourceTeam>("Line A Crew");
            crew.travel = TeamTravel.Axes;
            crew.axisSpeed = new Vector3(2.5f, 1f, 0.5f);
            StringAssert.Contains("axisSpeed from 2.5,1,0.5 to 0.5,1,2.5", Texts(SimuLeanEditCommands.Move("Line A", rotY: "90"), "warnings"));
            StringAssert.DoesNotContain("axisSpeed", Texts(SimuLeanEditCommands.Move("Line A", rotY: "270"), "warnings"), "a half turn leaves each axis its own");
            StringAssert.Contains("multiple of 90", Texts(SimuLeanEditCommands.Move("Line A", rotY: "315"), "warnings"));
            crew.axisSpeed = new Vector3(1f, 0.5f, 1f);
            StringAssert.DoesNotContain("axisSpeed", Texts(SimuLeanEditCommands.Move("Line A", rotY: "45"), "warnings"), "the same speed along both");
            crew.axisAccel = new Vector3(1f, 0f, 2f);
            StringAssert.Contains("axisAccel from 1,0,2 to 2,0,1", Texts(SimuLeanEditCommands.Move("Line A", rotY: "135"), "warnings"));
        }

        [Test]
        public void ASorterRenamedAloneIsFollowedByWhatReadsItsParts()
        {
            var sorter = Test.Make<UnityCrossBeltSorter>("Sorter");
            var reader = Test.Make<UnityQueue>("Reader");
            string part = sorter.PartNames().First(n => n != "Sorter");
            reader.entryLabels = new List<string> { $"n = content('{part}')" };
            SimuLeanEditCommands.RenameOf("Sorter", "Loop");
            Assert.AreEqual($"n = content('{sorter.PartNames().First(n => n != "Loop")}')", reader.entryLabels[0]);
        }
    }
}
