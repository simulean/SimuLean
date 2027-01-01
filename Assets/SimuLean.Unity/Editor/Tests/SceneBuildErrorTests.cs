using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>A station processed by a team that is not part of the model is a clear error naming both
    /// (it was a KeyNotFoundException, which the clock retried every frame).</summary>
    public class SceneBuildErrorTests
    {
        [Test]
        public void AnInactiveTeamIsAClearError()
        {
            var root = new GameObject("Model");
            try
            {
                T Make<T>(string n) where T : Component
                {
                    var go = new GameObject(n);
                    go.transform.SetParent(root.transform);
                    return go.AddComponent<T>();
                }
                var team = Make<UnityResourceTeam>("Crew");
                team.AddMembers(1);
                var server = Make<UnityMultiServer>("Server");
                var sink = Make<UnitySink>("Sink");
                server.nextElements = new List<SElement> { sink };
                server.processBy = new ProcessResourceUse { team = team };
                team.gameObject.SetActive(false);

                var e = Assert.Throws<System.InvalidOperationException>(() => SceneExtractor.Extract(root));
                StringAssert.Contains("Server", e.Message);
                StringAssert.Contains("Crew", e.Message);
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// <summary>What the HUD says in short has the reason in it, where a message begins with a heading and a list, or a name or an example has a full stop.</summary>
        [TestCase("The model's expressions read names it does not have:\n- 'Press' (exitLabels): no element 'Bufer'.", "'Press' (exitLabels): no element 'Bufer'.")]
        [TestCase("KPI display names the model does not have:\n- 'Exit.outptu' is no metric. Did you mean output?\n- 'Ext.input'\n- 'x'", "'Exit.outptu' is no metric (and 2 more).")]
        [TestCase("They do not fit (7 problem(s)):\n- a\n- b\n- … 5 more", "a (and 6 more).")]
        [TestCase("'Machine No. 2': it has no delay. Give it one.", "'Machine No. 2': it has no delay.")]
        [TestCase("Shift of Machine No. 2 is not a timetable. Write one.", "Shift of Machine No. 2 is not a timetable.")]
        [TestCase("'St. James': the days (e.g. Mon-Fri. Or Sat) are missing. Write them.", "'St. James': the days (e.g. Mon-Fri. Or Sat) are missing.")]
        [TestCase("The team's days, e.g. Mon-Fri, are missing. Write them.", "The team's days, e.g. Mon-Fri, are missing.")]
        [TestCase("It reads:\n- no element 'Bufer' in the model; did you mean 'Buffer'?", "no element 'Bufer' in the model; did you mean 'Buffer'?")]
        [TestCase("It has no output", "It has no output.")]
        [TestCase("Nothing below:", "Nothing below.")]
        public void TheShortReasonOfAModelThatDoesNotRunHasTheReasonInIt(string message, string inShort) => Assert.AreEqual(inShort, SimHud.Short(message));

        [Test]
        public void AShortReasonIsNeverLongerThanTwoLinesAndStillCountsTheOthers()
        {
            string s = SimHud.Short("It reads:\n- " + new string('x', 400) + "\n- two");
            Assert.LessOrEqual(s.Length, 260);
            StringAssert.EndsWith("… (and 1 more).", s);
        }

        /// <summary>The clock: a scene model that cannot be built ends the run with one error; the next
        /// frames do not extract and build it again (they did, every frame, with a new seed logged each time).</summary>
        [Test]
        public void TheClockReportsABuildErrorOnce()
        {
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool temporary = !string.IsNullOrEmpty(active.path);
            var scene = temporary ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            var root = new GameObject("Model");
            var instanceField = typeof(UnitySimClock).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static);
            try
            {
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
                T Make<T>(string n) where T : Component
                {
                    var go = new GameObject(n);
                    go.transform.SetParent(root.transform);
                    return go.AddComponent<T>();
                }
                var clock = Make<UnitySimClock>("Clock");
                var team = Make<UnityResourceTeam>("Crew");
                team.AddMembers(1);
                var server = Make<UnityMultiServer>("Server");
                var sink = Make<UnitySink>("Sink");
                server.nextElements = new List<SElement> { sink };
                server.processBy = new ProcessResourceUse { team = team };
                team.gameObject.SetActive(false);

                void Call(string method) => typeof(UnitySimClock).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(clock, null);
                Call("Awake");
                Call("Start");
                clock.RunSimulation();
                LogAssert.Expect(LogType.Error, new Regex("cannot be built.*Crew"));
                Call("Update");
                Assert.IsFalse(clock.SimOn, "the run is switched off");
                Call("Update");   // no second error (LogAssert fails the test on an unexpected one)
                Call("Update");
                Assert.IsFalse(clock.SimStarted);

                // whoever presses Play sees it: the HUD says that the model does not run, and why
                var hud = Make<SimHud>("Hud");
                hud.simClock = clock;
                var tree = hud.BuildInto(new UnityEngine.UIElements.VisualElement());
                void Refresh()
                {
                    typeof(SimHud).GetField("nextTopBar", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(hud, -1f);
                    typeof(SimHud).GetMethod("UpdateTopBar", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hud, null);
                }
                bool Says(string text) => UnityEngine.UIElements.UQueryExtensions.Query<UnityEngine.UIElements.Label>(tree).ToList().Exists(l => l.text.Contains(text));
                var box = UnityEngine.UIElements.UQueryExtensions.Q(tree, "refusal");
                Refresh();
                Assert.IsTrue(Says("Does not run"), "the state of the run");
                Assert.AreEqual(UnityEngine.UIElements.DisplayStyle.Flex, box.style.display.value);
                Assert.IsTrue(Says("Crew"), "the reason");
                clock.RunSimulation();
                Refresh();
                Assert.IsFalse(Says("Does not run"), "a new run forgets it");
                Assert.AreEqual(UnityEngine.UIElements.DisplayStyle.None, box.style.display.value);
            }
            finally
            {
                instanceField?.SetValue(null, null);
                if (temporary) EditorSceneManager.CloseScene(scene, true);
                else Object.DestroyImmediate(root);
            }
        }
    }
}
