using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>How the editor tells what came of something.</summary>
    public class ToldTests
    {
        [Test]
        public void ANoticeTakesThePlaceOfTheOneBeforeAndLetsTheMouseThrough()
        {
            var window = ScriptableObject.CreateInstance<EditorWindow>();
            try
            {
                Notice.Show(window, "one");
                Notice.Show(window, "two");
                var said = window.rootVisualElement.Query<Label>().ToList();
                Assert.AreEqual(1, said.Count);
                Assert.AreEqual("two", said[0].text);
                Assert.AreEqual(PickingMode.Ignore, said[0].parent.pickingMode);
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void ANoticeWithoutAWindowIsNoError() => Assert.DoesNotThrow(() => Notice.Show(null, "nobody there"));

        [Test]
        public void WhatAnActionWritesToTheConsoleIsItsAnswer()
        {
            var strip = new ToldStrip();
            strip.Listen(() => Debug.Log("3 placed"), "none");
            Assert.AreEqual(("3 placed", MessageType.Info), strip.Said);
            strip.Listen(() => Debug.LogWarning("no node near"), "none");
            Assert.AreEqual(("no node near", MessageType.Warning), strip.Said);
            strip.Listen(() => { }, "none");
            Assert.AreEqual(("none", MessageType.Info), strip.Said);
            strip.Listen(() => throw new System.InvalidOperationException("no team"), "none");
            StringAssert.Contains("no team", strip.Said.text);
            Assert.AreEqual(MessageType.Error, strip.Said.kind);
        }
    }
}
