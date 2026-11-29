using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The run-time tools' input (<see cref="SimInput"/>): the wheel in notches and the pointer in use.</summary>
    public class SimInputTests
    {
        [Test]
        public void AWheelNotchIsOneNotchWhateverTheInputSystemReports()
        {
            Assert.AreEqual(new Vector2(0, 1), SimInput.Notches(new Vector2(0, 1), platformRange: false, windows: true),
                            "the Input System's default: already ±1 per notch, never divided again");
            Assert.AreEqual(new Vector2(0, 1), SimInput.Notches(new Vector2(0, 120), platformRange: true, windows: true),
                            "Windows' own range: 120 per notch");
            Assert.AreEqual(new Vector2(0, 1), SimInput.Notches(new Vector2(0, 1), platformRange: true, windows: false),
                            "other platforms report about 1 per notch in their own range");
        }

        [Test]
        public void APenOrATouchScreenPointsAndSelectsAsTheMouseDoes()
        {
            var pen = InputSystem.AddDevice<Pen>();
            try
            {
                InputSystem.QueueStateEvent(pen, new PenState { position = new Vector2(321, 123) }.WithButton(PenButton.Tip));
                InputSystem.Update();
                Assert.AreSame(pen, Pointer.current, "the pen is the pointer in use");
                Assert.AreEqual(new Vector3(321, 123, 0), SimInput.MousePosition, "its position is the pointer's");
                Assert.IsTrue(SimInput.GetMouseButton(0), "its tip is the left button");
                Assert.IsFalse(SimInput.GetMouseButton(2), "it has no middle button");
            }
            finally { InputSystem.RemoveDevice(pen); }
        }
    }
}
