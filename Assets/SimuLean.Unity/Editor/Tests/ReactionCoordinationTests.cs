using NUnit.Framework;
using SimuLean.Signals;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The scene's reaction writes the coordination actions as the engine builds them: a message listener's name, a Send
    /// Message's name and value, a wait's signal, message, condition and timeout, a hold's own state (the field's STOPPED
    /// default left out, so the engine's HELD applies).
    /// </summary>
    public class ReactionCoordinationTests
    {
        private GameObject go;

        [TearDown]
        public void TearDown() { if (go != null) Object.DestroyImmediate(go); }

        [Test]
        public void ACoordinatingReactionIsExtractedWithItsMessagesWaitsAndHold()
        {
            go = new GameObject("Hand-over");
            var r = go.AddComponent<UnityReaction>();
            r.signal = SignalKind.Message;
            r.message = " arrived ";
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.Hold, state = "WAITING_HANDOVER" });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.Hold, group = "gate" });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.SendMessage, message = "cleared", value = "signal.value" });
            r.actions.Add(new UnityReaction.ActionSpec
            {
                kind = ReactionActionKind.WaitForSignal, waitSignal = SignalKind.Message, message = "ack",
                until = "signal.value == item.id", duration = 3,
            });
            r.actions.Add(new UnityReaction.ActionSpec { kind = ReactionActionKind.ReleaseHold });

            var cfg = r.ToConfig(_ => null);
            var rs = cfg.Settings;
            Assert.AreEqual(SignalKind.Message, rs.Signal);
            Assert.AreEqual("arrived", rs.Message, "the message listened to, trimmed");
            var a = rs.Actions;
            Assert.AreEqual("WAITING_HANDOVER", a[0].State, "a hold's own state");
            Assert.IsNull(a[1].State, "the field's default STOPPED is left out: the engine holds as HELD");
            Assert.AreEqual("gate", a[1].Group, "a hold keeps its group");
            Assert.AreEqual("cleared", a[2].Message);
            Assert.AreEqual("signal.value", a[2].Value);
            Assert.AreEqual(SignalKind.Message, a[3].WaitSignal);
            Assert.AreEqual("ack", a[3].Message);
            Assert.AreEqual("signal.value == item.id", a[3].Until);
            Assert.AreEqual(3.0, a[3].Duration, "the wait's timeout");
            Assert.AreEqual(ReactionActionKind.ReleaseHold, a[4].Kind);
        }
    }
}
