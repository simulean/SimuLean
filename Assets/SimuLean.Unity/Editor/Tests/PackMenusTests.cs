using System.Linq;
using NUnit.Framework;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The GameObject ▸ SimuLean menu and the installed packs: a preset that cannot be placed (its pack, or one it
    /// needs, is not installed) is not in the menu, and its pack's folder offers the install instead.
    /// </summary>
    public class PackMenusTests
    {
        [Test]
        public void TheEditorLetsThePresetMenuFollowThePacks()
        {
            Assert.IsTrue(PackMenus.Supported, "UnityEditor.Menu no longer has RemoveMenuItem / AddMenuItem / MenuItemExists with the " +
                                               "signatures PackMenus looks up: adapt it there, or a missing pack's presets stay in the menu");
        }

        [Test]
        public void OnlyThePresetsThatCanBePlacedAreInTheMenu()
        {
            PackMenus.Apply();
            var presets = SimuLeanWindow.CollectEntries().Where(e => e.MenuPath != null).ToList();
            Assert.IsNotEmpty(presets);
            foreach (var e in presets)
                Assert.AreEqual(SimuLeanCommands.NotPlaceable(e) == null, PackMenus.InMenu(e.MenuPath), e.MenuPath);
            foreach (string pack in presets.Where(e => e.NotInstalled).Select(e => e.Pack).Distinct())
                Assert.IsTrue(PackMenus.InMenu(PackMenus.InstallItem(pack)), $"the {pack} folder of the menu offers its install");
        }
    }
}
