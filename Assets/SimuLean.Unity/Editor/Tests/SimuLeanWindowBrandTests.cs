using NUnit.Framework;
using SimuLean.Results.Live;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The SimuLean window shows the brand: the icon on its tab and, above the tabs, the wordmark for the editor's skin at
    /// the smallest height the logo rules allow.
    /// </summary>
    public class SimuLeanWindowBrandTests
    {
        [Test]
        public void TheWindowFindsItsIconAndBothWordmarks()
        {
            foreach (var asset in new[] { UiTokens.Icon, UiTokens.WordmarkLight, UiTokens.WordmarkDark })
                Assert.IsNotNull(UnityEngine.Resources.Load<Texture2D>(SimuLeanWindow.BrandFolder + asset.File), asset.File);
            Assert.GreaterOrEqual(SimuLeanWindow.WordmarkHeight, UiTokens.WordmarkLight.MinHeight, "never below the wordmark's minimum height");
        }

        [Test]
        public void TheWindowShowsTheIconOnItsTabAndTheWordmarkForTheSkin()
        {
            var window = ScriptableObject.CreateInstance<SimuLeanWindow>();
            try
            {
                Assert.IsNotNull(window.titleContent.image, "the tab shows the icon");
                Assert.AreEqual("SimuLean", window.titleContent.text);
                var expected = EditorGUIUtility.isProSkin ? UiTokens.WordmarkDark : UiTokens.WordmarkLight;
                Assert.AreEqual(expected.File, window.Wordmark().name, "the wordmark matches the editor skin");
            }
            finally { Object.DestroyImmediate(window); }
        }
    }
}
