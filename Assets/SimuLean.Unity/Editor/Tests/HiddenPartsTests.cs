using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Hiding named parts of a 3D model: a part goes with every level of detail under it (or its <c>_LOD&lt;n&gt;</c> meshes),
    /// a list written as JSON names the parts and not their quotes, a name that picks nothing warns, and a placed model
    /// (decoration) hides parts as a station model does.
    /// </summary>
    public class HiddenPartsTests : SceneTestFixture
    {
        private const string Root = "HiddenPartsModel";
        protected override string RootName => Root;
        private const string Tunnel = "PaintTunnel/PaintTunnel.fbx";

        // a model as the library ships them: Shell › Roof › Roof_LOD0/1/2, Body › Body_LOD0/1, and flat Glazing_LOD0/1 meshes,
        // one LODGroup on the root over all levels
        private static GameObject LodModel(Transform under)
        {
            var root = new GameObject("LodModel");
            root.transform.SetParent(under, false);
            GameObject Mesh(string name, Transform parent)
            {
                var m = GameObject.CreatePrimitive(PrimitiveType.Cube);
                m.name = name;
                UnityEngine.Object.DestroyImmediate(m.GetComponent<Collider>());
                m.transform.SetParent(parent, false);
                return m;
            }
            Transform Node(string name, Transform parent)
            {
                var n = new GameObject(name).transform;
                n.SetParent(parent, false);
                return n;
            }
            var shell = Node("Shell", root.transform);
            var roof = Node("Roof", shell);
            var body = Node("Body", root.transform);
            var lods = new[]
            {
                new[] { Mesh("Roof_LOD0", roof), Mesh("Body_LOD0", body), Mesh("Glazing_LOD0", root.transform) },
                new[] { Mesh("Roof_LOD1", roof), Mesh("Body_LOD1", body), Mesh("Glazing_LOD1", root.transform) },
                new[] { Mesh("Roof_LOD2", roof) },
            };
            var group = root.AddComponent<LODGroup>();
            group.SetLODs(lods.Select((l, i) => new LOD(new[] { 0.25f, 0.07f, 0.01f }[i], l.Select(g => g.GetComponent<Renderer>()).ToArray())).ToArray());
            return root;
        }

        private static Transform Part(Transform model, string name)
            => model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        [Test]
        public void ANamedPartIsHiddenOnEveryLevelOfDetail()
        {
            SimuLeanCommands.AddElement("UnityMultiServer", "Booth", 0, 0, 0, Root);
            var booth = GameObject.Find("Booth");
            var template = LodModel(GameObject.Find(Root).transform);
            template.transform.position = new Vector3(50, 0, 50);
            var sm = booth.GetComponent<StationModel>() ?? booth.AddComponent<StationModel>();
            sm.custom = template;
            sm.hiddenParts = new System.Collections.Generic.List<string> { "Roof", "Glazing" };
            sm.Rebuild();

            var model = sm.Instance;
            Assert.IsNotNull(model);
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                bool hidden = r.name.StartsWith("Roof_LOD") || r.name.StartsWith("Glazing_LOD");
                Assert.AreEqual(!hidden, r.gameObject.activeInHierarchy, $"{r.name}: {(hidden ? "hidden" : "shown")} on its level");
            }
            Assert.IsFalse(Part(model, "Roof").gameObject.activeSelf, "the nested part node is switched off, its levels with it");
            Assert.IsTrue(Part(model, "Shell").gameObject.activeSelf, "its parent stays");
            var lodGroup = model.GetComponent<LODGroup>();
            foreach (var lod in lodGroup.GetLODs())
                foreach (var r in lod.renderers.Where(r => r != null && r.name.StartsWith("Roof")))
                    Assert.IsFalse(r.gameObject.activeInHierarchy, $"the LODGroup's {r.name} does not draw the roof");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void AListWrittenAsJsonNamesThePartsNotTheirQuotes()
        {
            SimuLeanCommands.AddElement("UnityMultiServer", "Tunnel", 0, 0, 0, Root);
            SimuLeanCommands.Set("Tunnel", "custom", Tunnel);
            var answer = (JObject)SimuLeanCommands.Set("Tunnel", "hiddenParts", "[\"Roof\",\"Glazing\"]");
            var sm = GameObject.Find("Tunnel").GetComponent<StationModel>();
            CollectionAssert.AreEqual(new[] { "Roof", "Glazing" }, sm.hiddenParts, answer.ToString());
            var roof = Part(sm.Instance, "Roof");
            Assert.IsNotNull(roof, "the tunnel has a Roof part");
            Assert.IsFalse(roof.gameObject.activeSelf, "hidden");
            Assert.IsTrue(roof.GetComponentsInChildren<Renderer>(true).All(r => !r.gameObject.activeInHierarchy), "on every level");
            Assert.IsFalse(Part(sm.Instance, "Glazing").gameObject.activeSelf);
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void APartNameThatPicksNothingWarns()
        {
            SimuLeanCommands.AddElement("UnityMultiServer", "Tunnel", 0, 0, 0, Root);
            SimuLeanCommands.Set("Tunnel", "custom", Tunnel);
            var answer = (JObject)SimuLeanCommands.Set("Tunnel", "hiddenParts", "Rooof");
            Assert.IsTrue(answer["warnings"].Any(w => ((string)w).Contains("'Rooof'") && ((string)w).Contains("Roof")), answer.ToString());
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void APlacedModelHidesPartsAndShowsThemAgain()
        {
            SimuLeanCommands.PlaceModel(asset: "PaintTunnel", name: "Clear Coat", x: 20, z: 0, parent: Root, hiddenParts: "Roof,Glazing");
            var placed = GameObject.Find("Clear Coat");
            Assert.IsNotNull(placed.GetComponent<HiddenModelParts>(), "kept in the scene");
            Assert.IsFalse(Part(placed.transform, "Roof").gameObject.activeSelf);
            Assert.IsFalse(Part(placed.transform, "Glazing").gameObject.activeSelf);
            Assert.IsTrue(SimuLeanCommands.IsDecoration(placed), "still decoration: moved and removed as before");

            SimuLeanCommands.Set("Clear Coat", "hiddenParts", "Glazing");
            Assert.IsTrue(Part(placed.transform, "Roof").gameObject.activeSelf, "a name taken out shows its part again");
            Assert.IsFalse(Part(placed.transform, "Glazing").gameObject.activeSelf);
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void SettingHiddenPartsOnAPlacedKitPieceAddsTheComponent()
        {
            SimuLeanCommands.PlaceModel(asset: "DipTank/DipTank_Module", name: "Dip 1", x: 0, z: 10, parent: Root);
            var piece = GameObject.Find("Dip 1");
            Assert.IsNull(piece.GetComponent<HiddenModelParts>());
            SimuLeanCommands.Set("Dip 1", "hiddenParts", "[\"Roof\"]");
            Assert.IsNotNull(piece.GetComponent<HiddenModelParts>(), "added by simulean_set");
            var roof = Part(piece.transform, "Roof");
            Assert.IsNotNull(roof, "the dip tank module has a Roof part");
            Assert.IsTrue(roof.GetComponentsInChildren<Renderer>(true).All(r => !r.gameObject.activeInHierarchy), "every level hidden");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void APartOfAStationsModelIsSetOnTheStation()
        {
            SimuLeanCommands.AddElement("UnityMultiServer", "Tunnel", 0, 0, 0, Root);
            SimuLeanCommands.Set("Tunnel", "custom", Tunnel);
            var e = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Set($"{Root}/Tunnel/Model", "hiddenParts", "Roof"));
            StringAssert.Contains("set hiddenParts on 'Tunnel'", e.Message);
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void AKitPiecePlacedUnderAStationKeepsItsOwnHiddenParts()
        {
            SimuLeanCommands.AddElement("UnityMultiServer", "Pretreat", 0, 0, 0, Root);
            SimuLeanCommands.Set("Pretreat", "custom", Tunnel);
            SimuLeanCommands.PlaceModel(asset: "DipTank/DipTank_Module", name: "Dip 1", x: 0, z: 10, parent: $"{Root}/Pretreat");
            var station = GameObject.Find("Pretreat").GetComponent<StationModel>();
            var piece = GameObject.Find("Dip 1");
            Assert.AreEqual(station.transform, piece.transform.parent, "placed under the station, as the scene's dip-tank kit");
            Assert.IsNull(StationModel.OwnerOfModelPart(piece.transform), "not part of the station's model");
            Assert.AreEqual(station, StationModel.OwnerOfModelPart(Part(station.Instance, "Roof")), "a node of its Model is");

            // the station's list hides its own model's parts and names the piece that still shows such a part
            var answer = (JObject)SimuLeanCommands.Set("Pretreat", "hiddenParts", "[\"Roof\"]");
            Assert.IsFalse(Part(station.Instance, "Roof").gameObject.activeSelf);
            Assert.IsTrue(Part(piece.transform, "Roof").gameObject.activeSelf, "the piece is not the station's model");
            Assert.IsTrue(answer["warnings"].Any(w => ((string)w).Contains("'Dip 1'") && ((string)w).Contains("key=hiddenParts")), answer.ToString());

            // the piece takes its own list (no refusal) and keeps it when the station's model is rebuilt
            answer = (JObject)SimuLeanCommands.Set("Dip 1", "hiddenParts", "[\"Roof\"]");
            Assert.IsNotNull(piece.GetComponent<HiddenModelParts>());
            Assert.IsFalse(Part(piece.transform, "Roof").gameObject.activeSelf);
            station.Rebuild();
            Assert.IsFalse(Part(piece.transform, "Roof").gameObject.activeSelf, "a rebuild of the station leaves its pieces");
            Assert.IsFalse(Part(station.Instance, "Roof").gameObject.activeSelf);
            answer = (JObject)SimuLeanCommands.Set("Pretreat", "hiddenParts", "[\"Roof\"]");
            Assert.IsFalse(answer["warnings"].Any(w => ((string)w).Contains("'Dip 1'")), "no hint once the piece hides it: " + answer);
        }

        [Test]
        public void AQuotedListItemLosesOnlyItsOwnQuotes()
        {
            Assert.AreEqual("Roof", SimuLeanCommands.Unquoted("\"Roof\""));
            Assert.AreEqual("Roof", SimuLeanCommands.Unquoted(" 'Roof' "));
            Assert.AreEqual("pick(0.5, 'A', 0.5, 'B')", SimuLeanCommands.Unquoted("pick(0.5, 'A', 0.5, 'B')"), "an expression keeps its literals");
            Assert.AreEqual("'A' + 'B'", SimuLeanCommands.Unquoted("'A' + 'B'"), "not one quoted text");
            Assert.AreEqual("\"", SimuLeanCommands.Unquoted("\""));
        }
    }
}
