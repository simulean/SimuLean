using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>What a model that brings code, or starts something, is asked with: no key accepts by itself.</summary>
    public class CautiousQuestionTests
    {
        private CautiousQuestion window;

        [TearDown]
        public void TearDown() { if (window != null) window.Close(); }

        private CautiousQuestion Shown()
        {
            window = CautiousQuestion.Make("Open model file", "It starts a program.", "Open and accept it");
            window.ShowUtility();
            Assert.IsNotNull(window.No, "the window is drawn");
            window.Focus();
            return window;
        }

        [TestCase(KeyCode.Return)]
        [TestCase(KeyCode.KeypadEnter)]
        [TestCase(KeyCode.Escape)]
        public void AKeyPressedWithoutChoosingCancels(KeyCode key)
        {
            var w = Shown();
            w.SendEvent(new Event { type = EventType.KeyDown, keyCode = key });
            Assert.IsTrue(w == null, "the question is closed");
            Assert.IsFalse(CautiousQuestion.Answer);
        }

        [Test]
        public void EnterAcceptsOnlyOnTheButtonThatAccepts()
        {
            var w = Shown();
            w.Yes.Focus();
            w.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Return });
            Assert.IsTrue(w == null);
            Assert.IsTrue(CautiousQuestion.Answer);
        }

        [Test]
        public void AModelThatBringsCodeOrStartsSomethingIsAskedAboutWithIt()
        {
            var before = CautiousQuestion.Ask;
            var asked = new List<string>();
            try
            {
                CautiousQuestion.Ask = (title, text, accept) => { asked.Add(accept); return accept != "Open and accept it"; };
                Assert.IsTrue(SimuLeanWindow.Accepted(null, null), "nothing to ask");
                Assert.IsTrue(SimuLeanWindow.Accepted("brings code", null));
                Assert.IsFalse(SimuLeanWindow.Accepted("brings code", "starts a planner"));
                CollectionAssert.AreEqual(new[] { "Open and take its code", "Open and take its code", "Open and accept it" }, asked);
            }
            finally { CautiousQuestion.Ask = before; }
        }
    }
}
