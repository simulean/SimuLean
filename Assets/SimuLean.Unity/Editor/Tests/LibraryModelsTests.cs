using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The library-model resolver (<see cref="LibraryModels"/>): models are found by id wherever their folder lives, a
    /// missing one is never an error, and no code names the library by path, so that moving a pack's folders out of the
    /// core changes no caller.
    /// </summary>
    public class LibraryModelsTests
    {
        [Test]
        public void ResolvesFolderKitPieceAndAssetPath()
        {
            Assert.AreEqual(LibraryModels.CoreRoot + "CncMachine/CncMachine.fbx", LibraryModels.Path("CncMachine"),
                "a folder: its own model");
            Assert.AreEqual(LibraryModels.CoreRoot + "SafetyFence/Fence_Panel.fbx", LibraryModels.Path("SafetyFence/Fence_Panel"),
                "a piece of a kit, without its extension");
            Assert.AreEqual(LibraryModels.CoreRoot + "SafetyFence/Fence_Panel.fbx", LibraryModels.Path("SafetyFence/Fence_Panel.fbx"),
                "a piece with its extension");
            Assert.IsNull(LibraryModels.Path("SafetyFence"), "a kit of several models needs the file");
            Assert.IsNotNull(LibraryModels.Load("SafetyFence/Fence_Panel"));
            string prefab = "Assets/SimuLean.Unity/Prefabs/Items/Tote.prefab";
            Assert.AreEqual(prefab, LibraryModels.Path(prefab), "a project path outside the library is kept");
            Assert.AreEqual(prefab, LibraryModels.Path(LibraryModels.Prefabs + "Items/Tote.prefab"), "a prefab id: the core's prefab");
            Assert.IsNull(LibraryModels.Path(LibraryModels.Prefabs + "Items/NoSuchItem.prefab"));
            Assert.IsNull(LibraryModels.FolderOf(LibraryModels.Prefabs + "Items/Tote.prefab"), "a prefab id is in no model folder");
            Assert.AreEqual(SimuLeanPacks.Core, LibraryModels.PackOf(LibraryModels.Prefabs + "Items/Tote.prefab"));
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void APacksFolderAndPrefabResolveFromItsOwnRoot()
        {
            Assert.AreEqual(LibraryModels.PackRoot(SimuLeanPacks.Healthcare) + "WaitingChairs/Seat_Table.fbx",
                LibraryModels.Path("WaitingChairs/Seat_Table"), "a pack's folder, by the same id as a core folder");
            Assert.AreEqual(LibraryModels.PacksRoot + "Healthcare/Prefabs/ResourceMembers/BedPorter.prefab",
                LibraryModels.Path(LibraryModels.Prefabs + "ResourceMembers/BedPorter.prefab"), "a pack's prefab, by its prefab id");
            Assert.AreEqual(SimuLeanPacks.Healthcare, LibraryModels.PackOf(LibraryModels.Prefabs + "ResourceMembers/BedPorter.prefab"));
            Assert.AreEqual(SimuLeanPacks.Healthcare,
                PackContents.PackOfAsset(LibraryModels.PacksRoot + "Healthcare/Scenes/Walk_In_Clinic/ModelCard.asset"),
                "anything in a pack's folder is the pack's");
            Assert.AreEqual(SimuLeanPacks.Healthcare, PackContents.PackOfPrefab(LibraryModels.Prefabs + "Items/Patient.prefab"),
                "the classification names the pack of a prefab that is not installed");
        }

        [Test]
        public void IdsAndFoldersComeBackFromPaths()
        {
            string path = LibraryModels.CoreRoot + "CncMachine/CncMachine.fbx";
            Assert.AreEqual("CncMachine/CncMachine.fbx", LibraryModels.IdOf(path));
            Assert.AreEqual("CncMachine", LibraryModels.FolderOf(path));
            Assert.AreEqual("CncMachine", LibraryModels.FolderOf("CncMachine/CncMachine.fbx"));
            Assert.IsTrue(LibraryModels.IsLibraryPath(path));
            Assert.IsTrue(LibraryModels.IsLibraryPath(LibraryModels.PackRoot("Healthcare") + "HospitalBed/HospitalBed.fbx"),
                "a pack's root is a library root");
            Assert.AreEqual("HospitalBed", LibraryModels.FolderOf(LibraryModels.PackRoot("Healthcare") + "HospitalBed/X.fbx"));
            Assert.IsFalse(LibraryModels.IsLibraryPath("Assets/SimuLean.Unity/Prefabs/Items/Tote.prefab"));
            Assert.IsNull(LibraryModels.FolderOf("Assets/SimuLean.Unity/Prefabs/Items/Tote.prefab"));
        }

        [Test]
        public void MissingModelWarnsOnce()
        {
            string id = "NoSuchFolder" + Guid.NewGuid().ToString("N") + "/NoSuchPiece";
            Assert.IsNull(LibraryModels.Load(id), "Load never logs");
            LogAssert.NoUnexpectedReceived();
            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape(id) + ".*not found"));
            Assert.IsNull(LibraryModels.LoadOrWarn(id, "a test"));
            Assert.IsNull(LibraryModels.LoadOrWarn(id, "a test"), "the second call logs nothing");
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void AbsentPackFolderNamesItsPack()
        {
            var healthcare = PackContents.FoldersOf(SimuLeanPacks.Healthcare);
            Assume.That(healthcare, Is.Not.Empty, "the classification gives Healthcare some folders");
            string folder = healthcare[0];
            Assert.AreEqual(SimuLeanPacks.Healthcare, LibraryModels.PackOf(folder));
            Assert.AreEqual(SimuLeanPacks.Healthcare, LibraryModels.PackOf(folder + "/Anything.fbx"));
            Assert.AreEqual(SimuLeanPacks.Core, LibraryModels.PackOf("CncMachine"));
            Assert.IsTrue(LibraryModels.IsInstalled(SimuLeanPacks.Core));
            Assert.AreEqual(Directory.Exists(LibraryModels.PacksRoot + SimuLeanPacks.Healthcare), LibraryModels.IsInstalled(SimuLeanPacks.Healthcare),
                "a pack with content is installed when its folder is in the project");
        }

        [Test]
        public void FolderNamesAreUniqueAcrossRoots()
        {
            Assert.IsEmpty(LibraryModels.DuplicateFolders(), "a library folder name under two roots makes its id ambiguous");
        }

        [Test]
        public void NoLibraryPathOutsideTheResolver()
        {
            string resolver = Path.GetFullPath("Assets/SimuLean.Unity/Core/LibraryModels.cs");
            string marker = LibraryModels.PackRoot("").Substring(LibraryModels.PacksRoot.Length + 1).TrimEnd('/');
            var offenders = Directory.GetFiles("Assets", "*.cs", SearchOption.AllDirectories)
                .Where(f => Path.GetFullPath(f) != resolver && File.ReadAllText(f).Contains(marker))
                .Select(f => f.Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal).ToList();
            Assert.IsEmpty(offenders, "name library models by id through LibraryModels (a pack's folders move): "
                                      + string.Join(", ", offenders));
        }
    }
}
