using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Naval library, looks from labels: an item's visual gets its item when assigned (<see cref="Item.VisualAttached"/>
    /// → <see cref="ItemViews"/>); the block number shows over the item (<see cref="ItemLabelView"/>); a sub-block / block
    /// takes the model of its kind scaled to its length × breadth × depth, a block without its own from its sub-blocks
    /// (<see cref="ParametricBlockLook"/>), at the stage of its <c>stage</c> label; a label value picks a prefab (<see cref="LookByLabel"/>).
    /// </summary>
    public class ItemLooksTests
    {
        private const string Items = LibraryPresets.Items;
        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        private GameObject Spawn(string prefab)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(LibraryModels.Load(Items + prefab + ".prefab"));
            created.Add(go);
            return go;
        }

        private static Item SubBlock(string block, string kind, double length, double breadth, double depth)
        {
            var item = new Item(0);
            item.SetId("SubBlock", 1, 0);
            item.SetLabelValue("block", block);
            item.SetLabelText("kind", kind);
            item.SetLabelValue("length", length);
            item.SetLabelValue("breadth", breadth);
            item.SetLabelValue("depth", depth);
            return item;
        }

        private static Vector3 Size(GameObject look)
        {
            var b = new Bounds();
            bool any = false;
            foreach (var r in look.GetComponentsInChildren<Renderer>())
            {
                if (r.GetComponent<TextMesh>() != null) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b.size;
        }

        // A look variant shows the scene's Item Materials entry named <own material>_<variant> (a model's texture set), else
        // the one named <variant>; an unknown or empty variant puts the own material back. Library CarBody sets.
        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void ALookVariantShowsTheMaterialOfItsSetAndAnUnknownOneTheOwn()
        {
            const string folder = "CarBody/";
            var own = LibraryModels.Load<Material>(folder + "CarBody.mat");
            var primer = LibraryModels.Load<Material>(folder + "CarBody_Primer.mat");
            var red = LibraryModels.Load<Material>(folder + "CarBody_Red.mat");
            Assert.IsNotNull(own); Assert.IsNotNull(primer); Assert.IsNotNull(red);
            var tool = new GameObject("Item Materials").AddComponent<ItemMaterials>();
            created.Add(tool.gameObject);
            tool.materials.Add(primer); tool.materials.Add(red);
            tool.enabled = false; tool.enabled = true;   // registered
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            created.Add(body);
            var r = body.GetComponent<Renderer>();
            r.sharedMaterial = own;
            var item = new Item(0) { vItem = body };
            item.SetLook(new ItemLook(null, double.NaN, "Primer"));
            ItemLooks.Apply(item);
            Assert.AreEqual(primer, r.sharedMaterial, "Primer: the set's material");
            item.SetLook(new ItemLook(null, double.NaN, "red"));
            ItemLooks.Apply(item);
            Assert.AreEqual(red, r.sharedMaterial, "a variant names its set ignoring case");
            item.SetLook(new ItemLook(null, double.NaN, "Turquoise"));
            ItemLooks.Apply(item);
            Assert.AreEqual(own, r.sharedMaterial, "an unknown variant: the own material");
            item.SetLook(new ItemLook(null, double.NaN, ""));
            ItemLooks.Apply(item);
            Assert.AreEqual(own, r.sharedMaterial, "an empty variant: the own material");
        }

        // the variant's material is looked up in the lists as they are now: one added after an earlier lookup of the same
        // frame is found (only the materials' names are remembered within a frame)
        [Test]
        public void ALookVariantFindsAMaterialAddedToTheListInTheSameFrame()
        {
            const string folder = "CarBody/";
            var own = LibraryModels.Load<Material>(folder + "CarBody.mat");
            var primer = LibraryModels.Load<Material>(folder + "CarBody_Primer.mat");
            var red = LibraryModels.Load<Material>(folder + "CarBody_Red.mat");
            var tool = new GameObject("Item Materials").AddComponent<ItemMaterials>();
            created.Add(tool.gameObject);
            tool.materials.Add(primer);
            tool.enabled = false; tool.enabled = true;   // registered
            Assert.IsNull(ItemMaterials.Find(own, "Red"), "not listed yet");
            tool.materials.Add(red);
            Assert.AreEqual(red, ItemMaterials.Find(own, "Red"), "listed now, in the same frame");
            Assert.AreEqual(primer, ItemMaterials.Find(own, "primer"));
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ASubBlockTakesTheModelOfItsKindAndItsSize()
        {
            var go = Spawn("SubBlock");
            var item = SubBlock("2", "curved", 10, 6, 4);
            ItemViews.Install();
            item.vItem = go;                                     // the event binds the views
            var look = go.GetComponent<ParametricBlockLook>().Look;
            Assert.IsNotNull(look, "the look is built when the item gets its visual");
            Assert.AreEqual("Look", look.name);
            var size = Size(look);
            Assert.AreEqual(10f, size.x, 0.6f, "length along x");
            Assert.AreEqual(6f, size.z, 0.6f, "breadth along z");
            Assert.That(size.y > 3f && size.y < 6f, $"depth about 4 m (the model's lugs on top), got {size.y}");
            Assert.AreEqual("B2", go.GetComponent<ItemLabelView>().Text);

            var flat = Spawn("SubBlock");
            ItemViews.Bind(SubBlock("3", "flat", 14.4, 12, 1.8), flat);
            StringAssert.Contains("DoubleBottom", flat.GetComponent<ParametricBlockLook>().Look.GetComponentInChildren<Renderer>().name);
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ABlockWithoutItsOwnSizeTakesItsSubBlocks()
        {
            var go = Spawn("Block");
            var block = new Item(0);
            block.SetId("Block", 7, 0);
            block.SetLabelValue("block", "4");
            block.AddItem(SubBlock("4", "flat", 12, 16, 2));
            block.AddItem(SubBlock("4", "flat", 10, 14, 2));
            ItemViews.Bind(block, go);
            var size = Size(go.GetComponent<ParametricBlockLook>().Look);
            Assert.AreEqual(12f, size.x, 0.6f);
            Assert.AreEqual(16f, size.z, 0.6f);
            Assert.AreEqual("B4", go.GetComponent<ItemLabelView>().Text);
        }

        // lugs, pipes or timbers stand out of the piece the labels measure: the variant's nominal size leaves them out
        [Test]
        public void ANominalSizeKeepsThePieceAtItsLabelsWhateverStandsOutOfIt()
        {
            var model = GameObject.CreatePrimitive(PrimitiveType.Cube);      // the drawn box: 1 × 1 × 1
            created.Add(model);
            var go = new GameObject("Item");
            created.Add(go);
            var view = go.AddComponent<ParametricBlockLook>();
            var variant = new ParametricBlockLook.Variant { kinds = "flat", model = model };
            view.variants.Add(variant);
            var item = SubBlock("6", "flat", 1, 2, 0.5);

            view.Bind(item);
            Assert.AreEqual(new Vector3(1f, 0.5f, 2f), view.Look.transform.localScale, "none given: the meshes' box");
            variant.nominalSize = new Vector3(0f, 0.5f, 0f);
            view.Bind(item);
            Assert.AreEqual(new Vector3(1f, 1f, 2f), view.Look.transform.localScale, "given in height only: the piece is 0.5 m of the box");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [TestCase("SteelPlate", "plate", "", "CutPlate", 7.2, 2.0, 0.016)]
        [TestCase("Panel", "stiffened", "plain", "Panel_Plain", 7.2, 6.0, 0.32)]
        [TestCase("Panel", "stiffened", "stiffened", "Panel_Stiffened", 7.2, 6.0, 0.32)]
        [TestCase("Panel", "web", "plain", "Panel_WebPlain", 12.0, 1.8, 0.13)]
        [TestCase("Panel", "web", "", "Panel_Web", 12.0, 1.8, 0.13)]
        [TestCase("SubBlock", "shell", "part", "Part_Shell", 14.4, 6.0, 0.63)]
        [TestCase("SubBlock", "floors", "part", "Part_Floors", 12.0, 3.6, 1.8)]
        [TestCase("SubBlock", "girder", "part", "Part_Girder", 14.4, 1.8, 1.8)]
        [TestCase("SubBlock", "tank top", "part", "Part_TankTop", 14.4, 6.0, 0.48)]
        [TestCase("SubBlock", "bottom", "", "SB_Bottom", 14.4, 12.0, 0.63)]
        [TestCase("SubBlock", "structure", "", "SB_Structure", 14.4, 12.0, 1.8)]
        [TestCase("SubBlock", "tank top", "", "SB_TankTop", 14.4, 12.0, 0.48)]
        [TestCase("Block", "double bottom", "", "Block_DoubleBottom_Bare", 14.4, 12.0, 1.8)]
        [TestCase("Block", "double bottom", "outfitted", "Block_DoubleBottom", 14.4, 12.0, 1.8)]
        [TestCase("Block", "curved", "outfitted", "Block_Side", 14.4, 6.0, 7.2)]
        [TestCase("Block", "bow port", "outfitted", "Bow_Port", 14.4, 12.0, 7.2)]
        [TestCase("Block", "bow starboard", "", "Bow_Starboard", 14.4, 12.0, 7.2)]
        [TestCase("Block", "stern port", "", "Stern_Port", 14.4, 12.0, 7.2)]
        [TestCase("Block", "stern starboard", "", "Stern_Starboard", 14.4, 12.0, 7.2)]
        [TestCase("Block", "hatch", "", "Hatch", 14.4, 12.0, 2.2)]
        [TestCase("Block", "accommodation", "", "Accommodation", 9.6, 12.0, 7.2)]
        [TestCase("Block", "bridge", "", "Bridge", 6.6, 12.0, 2.82)]
        [TestCase("Block", "funnel", "", "Funnel", 3.6, 4.4, 5.0)]
        [TestCase("Block", "stern gear", "", "SternGear", 3.6, 3.0, 4.15)]
        public void AStageOfTheSteelIsDrawnAtItsOwnSize(string prefab, string kind, string stage, string model, double length,
                                                        double breadth, double depth)
        {
            var go = Spawn(prefab);
            var item = SubBlock("1", kind, length, breadth, depth);
            if (stage != "") item.SetLabelText("stage", stage);
            ItemViews.Bind(item, go);
            var look = go.GetComponentInChildren<ParametricBlockLook>().Look;
            StringAssert.StartsWith(model + "_LOD0", look.GetComponentInChildren<Renderer>().name);
            var scale = look.transform.localScale;
            Assert.AreEqual(1f, scale.x, 0.001f, "length");
            Assert.AreEqual(1f, scale.y, 0.001f, "depth");
            Assert.AreEqual(1f, scale.z, 0.001f, "breadth");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ABlockShowsItsOutfittingWhenItsStageLabelSaysSo()
        {
            var go = Spawn("Block");
            var item = SubBlock("1", "double bottom", 14.4, 12, 1.8);
            ItemViews.Install();
            item.vItem = go;
            var look = go.GetComponent<ParametricBlockLook>();
            StringAssert.StartsWith("Block_DoubleBottom_Bare", look.Look.GetComponentInChildren<Renderer>().name);
            item.SetLabelText("stage", "outfitted");
            StringAssert.StartsWith("Block_DoubleBottom_LOD0", look.Look.GetComponentInChildren<Renderer>().name);
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ABlockKeepsAReactionsColourWhenItsModelChangesWithItsStage()
        {
            var go = Spawn("Block");
            var item = SubBlock("1", "double bottom", 14.4, 12, 1.8);
            ItemViews.Install();
            item.vItem = go;
            item.SetLook(new ItemLook(new LookColor(0, 0, 1)));
            item.SetLabelText("stage", "outfitted");
            var block = new MaterialPropertyBlock();
            go.GetComponent<ParametricBlockLook>().Look.GetComponentInChildren<Renderer>().GetPropertyBlock(block);
            Assert.AreEqual(Color.blue, block.GetColor("_BaseColor"));
        }

        [Test]
        public void ASinkTurnsAKeptBlockToItsSideOfTheHull()
        {
            var at = new GameObject("Launch");
            created.Add(at);
            var sink = at.AddComponent<UnitySink>();
            sink.keepItems = true;
            var item = SubBlock("3", "curved", 14.4, 6, 7.2);
            item.SetLabelValue("hull_y", -9);
            item.SetLabelValue("hull_turn", 180);
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            created.Add(go);
            item.vItem = go;
            ((IVElement)sink).LoadItem(item);
            Assert.AreEqual(180f, go.transform.eulerAngles.y, 0.01f);
            Assert.AreEqual(-9f, go.transform.position.z, 0.01f);
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void AnItemWithATagShowsItInsteadOfItsBlockNumber()
        {
            var go = Spawn("SubBlock");
            var item = SubBlock("1", "shell", 14.4, 6, 0.63);
            item.SetLabelText("tag", "B1-S1-P1");
            ItemViews.Bind(item, go);
            Assert.AreEqual("B1-S1-P1", go.GetComponent<ItemLabelView>().Text);
        }

        // the reference ship: the side block beside the double bottom, one length and one tank top
        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void TheSideBlockMeetsTheDoubleBottom()
        {
            var bottom = Size(Model("ShipStages/Block_DoubleBottom_Bare.fbx"));
            var side = Model("ShipBlock/Block_Side.fbx");
            Assert.AreEqual(bottom.x, Size(side).x, 0.02f, "length");
            Assert.AreEqual(6f, Size(side).z, 0.05f, "breadth");
            var lugs = side.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("Lug_")).Select(t => t.position).ToList();
            Assert.AreEqual(4, lugs.Count);
            Assert.AreEqual(2, lugs.Count(p => Mathf.Abs(p.y - 1.98f) < 0.02f && p.z < 0), "two on the tank top (1.8 m), at the inner edge");
            Assert.AreEqual(2, lugs.Count(p => Mathf.Abs(p.y - 7.38f) < 0.02f && p.z > 0), "two on the double side (7.2 m)");
        }

        // the ends are closed solids whose butts have the middle body's section: half the hull wide, up to its deck
        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [TestCase("Bow_Port", 1, 1)]
        [TestCase("Bow_Starboard", 1, -1)]
        [TestCase("Stern_Port", -1, 1)]
        [TestCase("Stern_Starboard", -1, -1)]
        public void TheShipsEndsMeetItsMiddleBody(string model, int butt, int side)
        {
            var go = Model($"ShipEnds/{model}.fbx");
            var mesh = go.GetComponentsInChildren<MeshFilter>().First(m => m.name.EndsWith("_LOD0"));
            var at = mesh.sharedMesh.vertices.Select(v => mesh.transform.TransformPoint(v)).Where(v => Mathf.Abs(v.x - butt * 7.2f) < 0.01f).ToList();
            Assert.IsNotEmpty(at, "its butt is half a block from the middle");
            Assert.AreEqual(6f, at.Max(v => v.z * side), 0.02f, "the ship's side");
            Assert.AreEqual(-6f, at.Min(v => v.z * side), 0.02f, "the centre line");
            Assert.AreEqual(0f, at.Min(v => v.y), 0.02f, "the bottom");
            Assert.AreEqual(7.2f, at.Where(v => v.z * side > 5.9f).Max(v => v.y), 0.02f, "the deck at the side");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void AKindIsPaintedInItsOwnColour()
        {
            Color Painted(string kind)
            {
                var go = Spawn("Block");
                var item = SubBlock("1", kind, 9.6, 12, 7.2);
                item.SetLabelText("coat", "painted");
                ItemViews.Bind(item, go);
                var block = new MaterialPropertyBlock();
                go.GetComponentInChildren<ParametricBlockLook>().Look.GetComponentInChildren<Renderer>().GetPropertyBlock(block);
                return block.GetColor("_BaseColor");
            }
            Color hull = Painted("curved"), house = Painted("accommodation");
            Assert.Greater(hull.b, 2f * hull.r, "a blue hull");
            Assert.AreEqual(house.b, house.r, 0.1f * house.r, "a white deckhouse");
        }

        private GameObject Model(string id)
        {
            var go = Object.Instantiate(LibraryModels.Load(id));
            created.Add(go);
            return go;
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ALabelValuePicksTheLook()
        {
            var go = new GameObject("Item");
            created.Add(go);
            var byLabel = go.AddComponent<LookByLabel>();
            byLabel.label = "stage";
            byLabel.looks.Add(new LookByLabel.Entry { value = "kit", prefab = LibraryModels.Load(Items + "PlateKit.prefab") });
            byLabel.looks.Add(new LookByLabel.Entry { value = "sub", prefab = LibraryModels.Load(Items + "SubBlock.prefab") });
            var item = SubBlock("5", "flat", 12, 16, 1.6);
            item.SetLabelText("stage", "kit");
            ItemViews.Bind(item, go);
            Assert.IsNotNull(byLabel.Look.GetComponentInChildren<MeshRenderer>(), "the kit");
            Assert.IsNull(byLabel.Look.GetComponent<ParametricBlockLook>());
            item.SetLabelText("stage", "sub");
            ItemViews.Bind(item, go);
            Assert.IsNotNull(byLabel.Look.GetComponent<ParametricBlockLook>()?.Look, "the sub-block, its own look bound too");
        }

        /// <summary>A reaction's Set Item Look tints and scales the item's visual — not what it carries, not its
        /// label text — and a new visual of the item gets the look too.</summary>
        [Test]
        public void ASetLookTintsAndScalesTheVisualButNotWhatItCarries()
        {
            ItemViews.Install();
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            created.Add(go);
            go.transform.localScale = new Vector3(1f, 2f, 1f);
            var partGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            partGo.transform.SetParent(go.transform, false);
            var text = new GameObject("Label").AddComponent<TextMesh>();
            text.transform.SetParent(go.transform, false);

            var part = new Item(0);
            part.SetId("Part", 2, 0);
            part.vItem = partGo;
            var item = new Item(0);
            item.SetId("Box", 1, 0);
            item.AddItem(part);
            item.vItem = go;
            Assert.IsNull(ItemLooks.TintOf(go.GetComponent<Renderer>()), "no look yet");

            item.SetLook(new ItemLook(new LookColor(1, 0, 0), 2));
            Assert.AreEqual(Color.red, ItemLooks.TintOf(go.GetComponent<Renderer>()), "the visual is tinted");
            Assert.AreEqual(new Vector3(2f, 4f, 2f), go.transform.localScale, "and scaled from its own scale");
            Assert.IsNull(ItemLooks.TintOf(partGo.GetComponent<Renderer>()), "a carried item keeps its look");
            Assert.IsNull(ItemLooks.TintOf(text.GetComponent<Renderer>()), "a label text keeps its colour");
            Assert.IsNull(item.GetLabelText("color"), "no label written");

            item.SetLook(new ItemLook(new LookColor(0, 0, 1)));
            Assert.AreEqual(Color.blue, ItemLooks.TintOf(go.GetComponent<Renderer>()), "a new colour");
            Assert.AreEqual(new Vector3(2f, 4f, 2f), go.transform.localScale, "the scale stays (not compounded)");

            var replaced = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            created.Add(replaced);
            item.vItem = replaced;   // a station's output look
            Assert.AreEqual(Color.blue, ItemLooks.TintOf(replaced.GetComponent<Renderer>()), "a new visual gets the look");
            Assert.AreEqual(new Vector3(2f, 2f, 2f), replaced.transform.localScale);
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void TheShipItemsAreInTheLibraryFolder()
        {
            foreach (var n in new[] { "SteelPlate", "ProfileBundle", "PlateKit", "Panel", "SubBlock", "Block", "BlockOrder" })
                Assert.IsNotNull(LibraryModels.Load(Items + n + ".prefab"), n);
        }
    }
}
