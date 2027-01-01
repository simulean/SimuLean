using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The card of a tutorial can be read whatever the size of the view it is in.</summary>
    public class TourCardTests
    {
        private static readonly Vector2 Size = new Vector2(310, 250);

        [Test]
        public void InItsOwnPlaceItIsClearOfTheAxes([Values(247, 346, 387, 500, 747)] float high, [Values(520, 881, 1400)] float wide, [Values] bool last)
        {
            var view = new Vector2(wide, high);
            var at = TourCard.Own(view, last);
            Assert.IsTrue(view.y - at.y - TourCard.Most(view, false, last) >= 130 || at.x >= 112, "the axes take 112 × 130 of the top right corner");
            Assert.GreaterOrEqual(view.x - at.x - Size.x, 48, "and beside the tools of the left");
            Assert.IsTrue(at.y >= 40 || view.x - at.x - Size.x >= 384, "the bar takes 384 × 31 of the bottom left corner, over the buttons of the card");
        }

        /// <summary>In the default layout of Unity the Scene view is 881 × 346.</summary>
        [Test]
        public void TheLastCardHasTheHeightOfALowViewAndAStepLeavesTheModelInSight()
        {
            var low = new Vector2(881, 346);
            Assert.GreaterOrEqual(TourCard.Most(low, false, last: true), 320);
            Assert.AreEqual(12, TourCard.Own(low, last: false).x);
            Assert.AreEqual(12, TourCard.Own(new Vector2(1400, 747), last: true).x, "a high view has room below the axes");
        }

        [Test]
        public void ItIsNeverHigherThanTheView([Values(100, 247, 387, 747)] float view, [Values] bool moved)
            => Assert.LessOrEqual(TourCard.Most(new Vector2(700, view), moved, false), view);

        [Test]
        public void WhereThePersonLeavesItIsKeptWhileItFits()
            => Assert.AreEqual(new Vector2(600, 300), TourCard.Inside(new Vector2(600, 300), new Vector2(1400, 747), Size));

        [Test]
        public void ASmallerViewBringsItBackInsideClearOfTheTools()
        {
            var view = new Vector2(700, 387);
            var at = TourCard.Inside(new Vector2(900, 400), view, Size);
            Assert.AreEqual(view.y, at.y + Size.y, "its top is the view's");
            Assert.AreEqual(48, view.x - at.x - Size.x, "beside the tools of the left");
        }

        [Test]
        public void InAViewNarrowerThanItItKeepsItsRightSide()
            => Assert.AreEqual(Vector2.zero, TourCard.Inside(new Vector2(12, 56), new Vector2(200, 100), Size));

        [Test]
        public void InPlayAFinishedModelDoesNotOfferToFollowItsTutorial([Values] bool playing)
        {
            var card = new TourCard(() => { }, () => { }, () => { });
            card.Finished(GuidedTour.All[0], playing ? (System.Action)null : () => { }, () => { });
            var offered = card.Query<Button>().ToList().Select(b => b.text).ToList();
            Assert.AreEqual(!playing, offered.Any(b => b.Contains("Tutorial")), string.Join(", ", offered));
            CollectionAssert.Contains(offered, "Close");
        }

        private static string[] Offered(TourCard card) => card.Query<Button>().ToList().Select(b => b.text).ToArray();
        private static bool Says(TourCard card, string what) => card.Query<Label>().ToList().Any(l => l.text.Contains(what));

        private static Tour ToLookAt(bool done) => new Tour
        {
            Id = "CardTest", Title = "Card test",
            Steps = new[]
            {
                new Tour.Step { Name = "One", Text = "Do it.", Parts = () => new[] { ("A thing", true) } },
                new Tour.Step { Name = "Two", Text = "Look.", Look = true, Parts = () => new[] { ("It has run", done) } },
            },
        };

        [Test]
        public void NextCanBePressedOnceThereIsSomethingToSee([Values] bool done)
        {
            var card = new TourCard(() => { }, () => { }, () => { });
            card.Show(ToLookAt(done), 1);
            Assert.AreEqual(done, card.Query<Button>().ToList().Single(b => b.text == "Next").enabledSelf);
            Assert.AreEqual(done, Says(card, "Press Next when you have seen it"));
            Assert.AreEqual(!done, Offered(card).Contains("Do it for me"), "nothing is left to help with");
            CollectionAssert.Contains(Offered(card), "Back");
        }

        [Test]
        public void TheFirstStepHasNoneBeforeIt()
        {
            var card = new TourCard(() => { }, () => { }, () => { });
            card.Show(ToLookAt(false), 0);
            CollectionAssert.DoesNotContain(Offered(card), "Back");
        }

        [Test]
        public void APastStepSaysThatItIsOneAndOffersNothingToDoButTheWayBack()
        {
            var tour = ToLookAt(false);
            string prefs = Tour.Prefs;
            Tour.Prefs = "SimuLean.TourTest.";
            try
            {
                tour.At = 1;
                tour.Keep(0, "What was found.");
                var card = new TourCard(() => { }, () => { }, () => { });
                card.Past(tour, 0);
                CollectionAssert.AreEqual(new[] { "Leave", "Forward", "Return to step 2" }, Offered(card));
                Assert.IsTrue(Says(card, "A past step"));
                Assert.IsTrue(Says(card, "What was found."));
            }
            finally { tour.Forget(); Tour.Prefs = prefs; }
        }

        [Test]
        public void AStepThatHasToWaitForPlayToStopSaysSoAndOffersNoHelp()
        {
            var card = new TourCard(() => { }, () => { }, () => { });
            card.Show(GuidedTour.All[0], 2, waits: true);
            Assert.IsTrue(card.Query<Label>().ToList().Any(l => l.text.StartsWith("Stop Play first")));
            CollectionAssert.DoesNotContain(card.Query<Button>().ToList().Select(b => b.text), "Do it for me");
        }
    }
}
