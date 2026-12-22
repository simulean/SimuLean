using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The clock advances before the views place their items in a frame (they read its time; at a high speed a view
    /// updated first draws the frame before, one frame late), and after the inspector and the HUD, which consume their
    /// keys first.
    /// </summary>
    public class ClockExecutionOrderTests
    {
        private static int OrderOf(Type t) => t.GetCustomAttribute<DefaultExecutionOrder>()?.order ?? 0;

        [Test]
        public void TheClockRunsBeforeTheViewsAndAfterTheInspectorAndTheHud()
        {
            int clock = OrderOf(typeof(UnitySimClock));
            Assert.Less(clock, OrderOf(typeof(UnityLengthLimitedQueue)), "before a view that places its items every frame");
            Assert.Less(clock, 0, "before every view of the default order");
            Assert.Greater(clock, OrderOf(typeof(ElementInspector)), "after the inspector");
            Assert.Greater(clock, OrderOf(typeof(SimHud)), "after the HUD");
        }
    }
}
