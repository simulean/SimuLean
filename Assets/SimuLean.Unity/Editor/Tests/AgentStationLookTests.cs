using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A station's look through the agent commands: setting a look field of an element without a station model adds one,
    /// the model is rebuilt at once, its hidden parts stay hidden when rebuilt, and an object field can name a part of the
    /// element's own model by its name.
    /// </summary>
    public class AgentStationLookTests : SceneTestFixture
    {
        private const string Root = "LookModel";
        protected override string RootName => Root;
        private const string Tunnel = "PaintTunnel/PaintTunnel.fbx";

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void ALookFieldAddsTheStationModelAndRebuildsIt()
        {
            SimuLeanCommands.AddElement("UnityMultiServer", "Booth", 0, 0, 0, Root);
            var booth = GameObject.Find("Booth");
            Object.DestroyImmediate(booth.GetComponent<StationModel>());   // a plain Multi-Server
            SimuLeanCommands.Set("Booth", "custom", Tunnel);
            var sm = booth.GetComponent<StationModel>();
            Assert.IsNotNull(sm, "setting the look added a station model");
            Assert.IsNotNull(booth.transform.Find(StationModel.ModelChild), "and built its model at once");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void HiddenPartsStayHiddenWhenTheModelIsRebuilt()
        {
            SimuLeanCommands.AddElement("UnityMultiServer", "Tunnel", 0, 0, 0, Root);
            SimuLeanCommands.Set("Tunnel", "custom", Tunnel);
            SimuLeanCommands.Set("Tunnel", "hiddenParts", "Glazing");
            var model = GameObject.Find("Tunnel").transform.Find(StationModel.ModelChild);
            Transform glazing = null;
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) if (t.name == "Glazing") glazing = t;
            Assert.IsNotNull(glazing, "the tunnel has a Glazing part");
            Assert.IsFalse(glazing.gameObject.activeSelf, "hidden");
            SimuLeanCommands.Set("Tunnel", "modelYaw", "90");   // rebuilt
            model = GameObject.Find("Tunnel").transform.Find(StationModel.ModelChild);
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name == "Glazing") Assert.IsFalse(t.gameObject.activeSelf, "still hidden after the rebuild");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void AnObjectFieldNamesAPartOfTheElementsOwnModel()
        {
            SimuLeanCommands.AddElement("UnityMultiServer", "Booth2", 0, 0, 0, Root);
            SimuLeanCommands.Set("Booth2", "custom", Tunnel);
            SimuLeanCommands.Set("Booth2", "inItemPosition", "Way_Out");
            var srv = GameObject.Find("Booth2").GetComponent<UnityMultiServer>();
            Assert.IsNotNull(srv.inItemPosition, "found inside the element");
            Assert.AreEqual("Way_Out", srv.inItemPosition.name);
            Assert.IsTrue(srv.inItemPosition.IsChildOf(srv.transform), "its own part, not another element's");
        }
    }
}
