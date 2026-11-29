using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Serialization;
using SimuLean.Signals;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A reaction's visual actions in the scene: the component exports every field (the extractor), the engine builds the
    /// same data back (the handler), and a part or place its element's model lacks is reported with the model's names.
    /// </summary>
    public class VisualReactionTests
    {
        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        private UnityReaction Reaction(string name)
        {
            var go = new GameObject(name);
            created.Add(go);
            return go.AddComponent<UnityReaction>();
        }

        [Test]
        public void EveryVisualFieldRoundTripsThroughTheConfigAndTheBuild()
        {
            var r = Reaction("Turntable");
            r.signal = SignalKind.ItemEntered;
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.MoveItem, place = "Table", via = "Path_*", durationMode = VisualDuration.Fraction, duration = 0.25 });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.AttachItem, part = "Table" });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.AnimatePart, part = "Table", motion = VisualMotion.Rotate, amount = 90, axis = VisualAxis.Y,
                                                         ease = VisualEase.Linear, returnAfter = true, durationMode = VisualDuration.Speed, duration = 45 });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.DetachItem, withPrevious = true });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.MoveItem, place = "Exit", duration = 0 });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.TurnItem, motion = VisualMotion.Flow, durationMode = VisualDuration.Rest });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.Effect, effect = "Sparks", part = "Table", duration = 2 });
            var cfg = r.ToConfig(_ => null);
            var a = cfg.Settings.Actions;
            Assert.AreEqual("Table", a[0].Place);
            Assert.AreEqual("Path_*", a[0].Via);
            Assert.AreEqual(VisualDuration.Fraction, a[0].DurationMode);
            Assert.AreEqual(0.25, a[0].Duration.Value, 1e-9);
            Assert.AreEqual(VisualMotion.Rotate, a[2].Motion);
            Assert.AreEqual(90, a[2].Amount.Value, 1e-9);
            Assert.AreEqual(true, a[2].ReturnAfter);
            Assert.AreEqual(VisualEase.Linear, a[2].Ease);
            Assert.AreEqual(true, a[3].WithPrevious);
            Assert.AreEqual(0.0, a[4].Duration.Value, "an instant move in seconds keeps its 0");
            Assert.IsNull(a[5].Duration, "Rest writes no number");
            Assert.AreEqual("Sparks", a[6].Effect);
            Assert.IsNull(a[0].Name, "a visual action writes no name");

            // the engine builds the same data from it (a Delay knows its items' stay at their entry)
            var model = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 10 };
            var d = new ElementConfig("d", "Delay", "d");
            d.Set("delayStrategy.strategyType", "Constant");
            d.Set("delayStrategy.constantValue", 4.0);
            model.Elements.Add(d);
            cfg.Sources.Add("d");
            model.Reactions.Add(cfg);
            var factory = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
            factory.BuildModel(model);
            var built = factory.ReactionsById["Turntable"];
            Assert.IsTrue(built.ViewOnly && built.NeedsView, "view only, drawn only while a view listens");
            Assert.AreEqual("Path_*", built.Actions[0].Visual.Via);
            Assert.AreEqual(VisualMotion.Rotate, built.Actions[2].Visual.Motion);
            Assert.IsTrue(built.Actions[3].Visual.WithPrevious);
            Assert.AreEqual(VisualDuration.Rest, built.Actions[5].Visual.DurationMode);
        }

        [Test]
        public void AMixedReactionIsRefusedAtTheBuild()
        {
            var r = Reaction("Mixed");
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.SetItemLabel, name = "x", value = "1" });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.MoveItem, place = "Exit", duration = 1 });
            var model = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 10 };
            model.Elements.Add(new ElementConfig("q", "Queue", "q"));
            var cfg = r.ToConfig(_ => null);
            cfg.Sources.Add("q");
            model.Reactions.Add(cfg);
            var e = Assert.Throws<System.FormatException>(() => new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(model));
            StringAssert.Contains("either view only or a model reaction", e.Message);
        }

        [Test]
        public void APartOrPlaceTheModelLacksIsReportedWithItsNames()
        {
            var host = new GameObject("Transfer");
            created.Add(host);
            var element = host.AddComponent<UnityDelay>();
            foreach (string n in new[] { "Table", "Path_1", "Path_2" }) new GameObject(n).transform.SetParent(host.transform, false);
            var r = Reaction("Turn");
            r.sources.Add(element);
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.AnimatePart, part = "Table", amount = 90, duration = 1 });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.MoveItem, place = "Socket", via = "Path_*", duration = 1 });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.MoveItem, place = "Exit", via = "Lane_*", duration = 1 });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.MoveItem, place = "item.bay", duration = 1 });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.ShowPart, part = "Lamp" });
            var problems = r.UnresolvedNames();
            Assert.AreEqual(3, problems.Count, string.Join(" | ", problems));
            Assert.IsTrue(problems.Any(p => p.Contains("actions[1].place 'Socket'") && p.Contains("Table") && p.Contains("Path_1")), string.Join(" | ", problems));
            Assert.IsTrue(problems.Any(p => p.Contains("actions[2].via 'Lane_*'")), "a waypoint pattern no node matches");
            Assert.IsTrue(problems.Any(p => p.Contains("actions[4].part 'Lamp'")), "a missing part");
        }
    }
}
