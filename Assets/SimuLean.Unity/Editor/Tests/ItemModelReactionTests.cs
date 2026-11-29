using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Signals;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A reaction's Set Item Model on the item's visual (<see cref="ItemLooks"/>): Replace swaps the visual for the model
    /// (the items it carries move along), Add Inside builds the model inside it — centred, on its inner floor, fitted or
    /// scaled, stacked — a visual attached later gets both, and a look by label follows its label.
    /// </summary>
    public class ItemModelReactionTests
    {
        private readonly List<Object> created = new List<Object>();

        [SetUp]
        public void SetUp() => ItemViews.Install();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        // a model registered by name, as a bound reaction registers its action's model (inactive: not in the scene's view)
        private GameObject Model(string name, PrimitiveType shape, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(shape);
            go.name = name;
            go.transform.localScale = scale;
            go.SetActive(false);
            created.Add(go);
            ItemLooks.RegisterModel(go);
            return go;
        }

        private GameObject Visual(PrimitiveType shape = PrimitiveType.Cube)
        {
            var go = GameObject.CreatePrimitive(shape);
            created.Add(go);
            return go;
        }

        private Item Track(Item item)
        {
            if (item.vItem is GameObject go) created.Add(go);
            return item;
        }

        [Test]
        public void ReplaceSwapsTheItemsVisualAndMovesWhatItCarries()
        {
            Model("TestModelCapsule", PrimitiveType.Capsule, Vector3.one);
            var old = Visual();
            old.transform.position = new Vector3(3, 0, 1);
            var partGo = Visual(PrimitiveType.Sphere);
            partGo.transform.SetParent(old.transform, false);
            var part = new Item(0);
            part.SetId("Part", 2, 0);
            part.vItem = partGo;
            var item = new Item(0);
            item.SetId("Tote", 7, 0);
            item.AddItem(part);
            item.vItem = old;

            item.SetLook(new ItemLook(new LookColor(1, 0, 0), model: "TestModelCapsule"));
            var shown = Track(item).vItem as GameObject;
            Assert.IsNotNull(shown);
            Assert.AreNotSame(old, shown, "a new visual");
            Assert.IsTrue(old == null, "the former visual is removed");
            Assert.AreEqual("TestModelCapsule", ItemLooks.ModelOf(shown));
            Assert.AreEqual("TestModelCapsule7", shown.name, "named as a station's output look");
            Assert.AreEqual(new Vector3(3, 0, 1), shown.transform.position, "where the former visual was");
            Assert.AreSame(shown.transform, partGo.transform.parent, "what it carries moves to the new visual");
            Assert.AreEqual(Color.red, ItemLooks.TintOf(shown.GetComponent<Renderer>()), "the rest of the look applies to it");
            Assert.IsNull(item.GetLabelText("model"), "no label written");

            item.SetLook(new ItemLook(new LookColor(0, 0, 1)));
            Assert.AreSame(shown, item.vItem, "a later look keeps the model (not swapped again)");
        }

        [Test]
        public void ReplaceWithKeepScaleKeepsTheFormerVisualsScale()
        {
            Model("TestModelBig", PrimitiveType.Cube, new Vector3(4, 4, 4));
            var old = Visual();
            old.transform.localScale = new Vector3(1, 2, 1);
            var item = new Item(0) { vItem = old };
            item.SetLook(new ItemLook(null, model: "TestModelBig", keepScale: true));
            Assert.AreEqual(new Vector3(1, 2, 1), ((GameObject)Track(item).vItem).transform.localScale);
        }

        [Test]
        public void AnItemWhoseVisualAttachesLaterGetsTheModelAndItsContents()
        {
            Model("TestModelLater", PrimitiveType.Cylinder, Vector3.one);
            Model("TestPieceLater", PrimitiveType.Cube, Vector3.one);
            var item = new Item(0);
            item.SetId("Tote", 3, 0);
            item.SetLook(new ItemLook(null, model: "TestModelLater"));
            item.SetLook(new ItemLook(null, contents: new[] { new ItemContentModel("TestPieceLater") }));
            Assert.IsNull(item.vItem, "no visual yet: nothing shown");

            item.vItem = Visual();   // a source creating it, a station's output look
            var shown = Track(item).vItem as GameObject;
            Assert.AreEqual("TestModelLater", ItemLooks.ModelOf(shown), "the visual it got became the model");
            Assert.AreEqual(1, ItemLooks.ContentsOf(shown).Count, "and shows the piece inside");
            Assert.AreSame(shown.transform, ItemLooks.ContentsOf(shown)[0].transform.parent);
        }

        [Test]
        public void AddInsideFitsTheModelOnTheInnerFloorAndStacksTheNext()
        {
            Model("TestCarton", PrimitiveType.Cube, new Vector3(2, 1, 2));   // larger than the tote: fitted down
            Model("TestSmall", PrimitiveType.Cube, Vector3.one);
            var tote = Visual();                                             // 1 m cube, bottom at -0.5
            var socket = new GameObject("LoadSocket").transform;
            socket.SetParent(tote.transform, false);
            socket.localPosition = new Vector3(0, -0.4f, 0);                 // its inner floor, 0.1 above its bottom
            var item = new Item(0) { vItem = tote };

            item.SetLook(new ItemLook(new LookColor(0, 1, 0), contents: new[] { new ItemContentModel("TestCarton") }));
            var pieces = ItemLooks.ContentsOf(tote);
            Assert.AreEqual(1, pieces.Count);
            var b = pieces[0].GetComponent<Renderer>().bounds;
            float f = (1f - 2 * ItemLooks.FitMargin) / 2f;   // the footprint limits it: 0.48
            Assert.AreEqual(2f * f, b.size.x, 1e-3f, "fitted across, with the margin");
            Assert.AreEqual(2f * f, b.size.z, 1e-3f, "and along");
            Assert.AreEqual(1f * f, b.size.y, 1e-3f, "uniformly");
            Assert.AreEqual(-0.4f, b.min.y, 1e-3f, "resting on the inner floor");
            Assert.AreEqual(0f, b.center.x, 1e-3f, "centred");
            Assert.AreEqual(0f, b.center.z, 1e-3f);
            Assert.IsNull(ItemLooks.TintOf(pieces[0].GetComponent<Renderer>()), "a piece keeps its own colour");

            item.SetLook(new ItemLook(null, contents: new[] { new ItemContentModel("TestSmall", 0.2) }));
            Assert.AreEqual(2, ItemLooks.ContentsOf(tote).Count, "each firing adds a piece");
            var s = ItemLooks.ContentsOf(tote)[1].GetComponent<Renderer>().bounds;
            Assert.AreEqual(0.2f, s.size.x, 1e-3f, "scaled by its factor");
            Assert.AreEqual(b.max.y, s.min.y, 1e-3f, "resting on the piece before it");
        }

        [Test]
        public void ALabelChangeReappliesALookByLabel()
        {
            var empty = Model("TestEmpty", PrimitiveType.Cube, Vector3.one);
            var full = Model("TestFull", PrimitiveType.Sphere, Vector3.one);
            var go = new GameObject("Tote");
            created.Add(go);
            var byLabel = go.AddComponent<LookByLabel>();
            byLabel.label = "state";
            byLabel.looks.Add(new LookByLabel.Entry { value = "empty", prefab = empty });
            byLabel.looks.Add(new LookByLabel.Entry { value = "full", prefab = full });
            var item = new Item(0);
            item.SetLabelText("state", "empty");
            item.vItem = go;
            Assert.IsNotNull(byLabel.Look.GetComponent<BoxCollider>(), "the empty look");

            item.SetLabelText("state", "full");   // a reaction's Set Item Label
            Assert.IsNotNull(byLabel.Look.GetComponent<SphereCollider>(), "the label change re-applied the look");
            item.SetLabelValue("weight", 3);
            Assert.IsNotNull(byLabel.Look.GetComponent<SphereCollider>(), "another label leaves it");
        }

        [Test]
        public void TheReactionExportsItsModelByName()
        {
            var model = Model("CardboardCarton_400x300x250", PrimitiveType.Cube, Vector3.one);
            var go = new GameObject("FillTote");
            created.Add(go);
            var r = go.AddComponent<UnityReaction>();
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.SetItemModel, model = model, modelMode = ItemModelMode.AddInside, scale = 0.5f });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.SetItemModel, model = model, keepScale = true });
            var a = r.ToConfig(_ => null).Settings.Actions;
            Assert.AreEqual("CardboardCarton_400x300x250", a[0].Model);
            Assert.AreEqual(ItemModelMode.AddInside, a[0].ModelMode);
            Assert.AreEqual(0.5, a[0].Scale.Value, 1e-6);
            Assert.AreEqual(ItemModelMode.Replace, a[1].ModelMode);
            Assert.AreEqual(true, a[1].KeepScale);
            Assert.IsNull(a[1].Scale, "Replace writes no scale");
        }
    }
}
