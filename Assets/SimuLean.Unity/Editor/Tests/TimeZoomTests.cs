using NUnit.Framework;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The time window of a Gantt under the wheel and the drag (<see cref="TimeZoom"/>).</summary>
    public class TimeZoomTests
    {
        private static readonly (double, double) Whole = (0, 1000);

        [Test]
        public void ZoomingInKeepsTheTimeUnderThePointerWhereItWas()
        {
            var w = TimeZoom.Zoom((0, 0), 250, 0.5, Whole);
            Assert.AreEqual(125, w.from, 1e-9, "a quarter of the way along, before and after");
            Assert.AreEqual(625, w.to, 1e-9);
            w = TimeZoom.Zoom(w, 250, 0.1, Whole);
            Assert.AreEqual(0.25, (250 - w.from) / (w.to - w.from), 1e-9);
            Assert.AreEqual(50, w.to - w.from, 1e-9);
        }

        [Test]
        public void ZoomingOutStopsAtTheWholeRun()
        {
            Assert.AreEqual((0.0, 0.0), TimeZoom.Zoom((400, 900), 500, 3, Whole), "(0, 0) is the whole run");
            var w = TimeZoom.Zoom((900, 1000), 1000, 2, Whole);
            Assert.AreEqual((800.0, 1000.0), w, "kept inside it");
        }

        [Test]
        public void ThereIsAClosestZoomAndAnEmptyRunHasNone()
        {
            var w = TimeZoom.Zoom((500, 500.02), 500.01, 1e-6, Whole);
            Assert.AreEqual(1000 * TimeZoom.Closest, w.to - w.from, 1e-9);
            Assert.AreEqual((0.0, 0.0), TimeZoom.Zoom((0, 0), 0, 0.5, (0, 0)));
        }

        [Test]
        public void TheEndsOfTheSliderSetTheWindow()
        {
            Assert.AreEqual((200.0, 300.0), TimeZoom.Between(200, 300, Whole));
            Assert.AreEqual((0.0, 0.0), TimeZoom.Between(0, 1000, Whole), "both ends at the ends: the whole run");
            var w = TimeZoom.Between(1000, 1000, Whole);
            Assert.AreEqual(1000 * TimeZoom.Closest, w.to - w.from, 1e-9, "the ends together: the closest zoom");
            Assert.AreEqual(1000, w.to, 1e-9);
        }

        [Test]
        public void DraggingMovesTheWindowAndStopsAtTheEnds()
        {
            Assert.AreEqual((150.0, 250.0), TimeZoom.Move((100, 200), 50, Whole));
            Assert.AreEqual((0.0, 100.0), TimeZoom.Move((100, 200), -500, Whole));
            Assert.AreEqual((900.0, 1000.0), TimeZoom.Move((100, 200), 5000, Whole));
            Assert.AreEqual((0.0, 0.0), TimeZoom.Move((0, 0), 50, Whole), "the whole run has nowhere to go");
        }
    }
}
