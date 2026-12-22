using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The model library's import (<see cref="SimuLeanModelPostprocessor"/>): a baked model that arrives with its textures and
    /// its material at once — as in a fresh checkout or a merge — shows its material the first time, whatever order the
    /// files import in; and every model of the library carries its material.
    /// </summary>
    public class ModelLibraryImportTests
    {
        private static string Source => LibraryModels.FolderPath("ContainerAgvCharger");

        [Test]
        public void EveryLibraryModelCarriesItsMaterial()
        {
            var models = AssetDatabase.FindAssets("t:Model", LibraryModels.Roots().Select(r => r.TrimEnd('/')).ToArray())
                .Select(AssetDatabase.GUIDToAssetPath).ToList();
            Assert.IsNotEmpty(models);
            var white = models.Where(SimuLeanModelPostprocessor.LacksItsMaterial).ToList();
            Assert.IsEmpty(white, "models imported without their material (the postprocessor reimports them on import and once per " +
                                  "Library after the editor loads): " + string.Join(", ", white));
        }

        [RequiresPack(SimuLeanPacks.Ports)]
        [UnityTest]
        public IEnumerator AModelCopiedWithItsTexturesAndMaterialImportsWithItsMaterial()
        {
            // a new library folder each run (a model is reimported for its material once per session)
            string name = "ImportProbe" + System.Guid.NewGuid().ToString("N").Substring(0, 8);
            string folder = LibraryModels.CoreRoot + name;   // a new folder: no root has it yet
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var file in Directory.GetFiles(Source).Where(f => !f.EndsWith(".meta")))
                {
                    string target = Path.GetFileName(file).Replace("ContainerAgvCharger", name);
                    File.Copy(file, Path.Combine(folder, target));
                }
                AssetDatabase.Refresh();   // every file at once, imported in the editor's own order

                string model = $"{folder}/{name}.fbx";
                var material = AssetDatabase.LoadAssetAtPath<Material>($"{folder}/{name}.mat");
                for (int frame = 0; frame < 600 && SimuLeanModelPostprocessor.LacksItsMaterial(model); frame++) yield return null;
                Assert.IsNotNull(material, "its material");
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(model);
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                Assert.IsNotEmpty(renderers);
                foreach (var r in renderers)
                    Assert.IsTrue(r.sharedMaterials.All(m => m == material), $"{r.name}: its library material, not the default white");
                Assert.IsNotNull(material.GetTexture("_BaseMap"), "the material keeps its albedo");
                Assert.IsNotNull(material.GetTexture("_BumpMap"), "and its normal map");
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }
    }
}
