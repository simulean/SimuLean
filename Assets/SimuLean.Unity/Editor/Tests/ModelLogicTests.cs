using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The logic viewer on whole models: <c>simulean_model section=logic</c> answers every decision site
    /// of the extracted model (the engine's <see cref="SimuLean.Logic.ModelLogic"/>), the text that the Model Map
    /// exports tells the same decisions, and neither changes the scene.
    /// </summary>
    public class ModelLogicTests
    {
        private const string Workshop = IsolatedScene.FixtureFolder + "/05_Workshop.unity";

        private static JObject Logic(IsolatedScene iso)
            => (JObject)SimuLeanCommands.Model("", true, iso.Root.name, "logic");

        [Test]
        public void TheLogicSectionListsTheDecisionSitesOfAnExampleScene()
        {
            using (var iso = new IsolatedScene(Workshop))
            {
                bool dirty = iso.Scene.isDirty;
                var answer = Logic(iso);
                Assert.AreEqual(0, ((JArray)answer["errors"]).Count, "errors: " + answer["errors"]);
                var elements = (JArray)answer["elements"];
                Assert.IsNotNull(elements, "elements with decisions");
                Assert.Greater(elements.Count, 3);
                var teams = (JArray)answer["teams"];
                Assert.IsNotNull(teams, "the teams");
                foreach (var t in teams)
                    Assert.IsTrue(t["decisions"].Any(d => (string)d["site"] == "dispatch"
                                                          && (((string)d["say"]).StartsWith("Dispatch requests") || ((string)d["say"]).StartsWith("Rule "))),
                                  $"team {t["name"]}: its request order");
                Assert.IsTrue(teams.Any(t => t["usedBy"] != null), "the uses of the teams");
                var all = answer.Descendants().OfType<JProperty>().ToList();
                Assert.IsFalse(all.Any(p => p.Name == "problem"), "every expression and query parses");
                Assert.IsNull(answer["clock"], "the logic section only, not the model's structure");

                // one object; an unknown name suggests
                string name = (string)elements[0]["name"];
                var one = (JObject)SimuLeanCommands.Model(name, true, iso.Root.name, "logic");
                Assert.AreEqual(1, ((JArray)one["elements"]).Count, "one element");
                Assert.Throws<System.ArgumentException>(() => SimuLeanCommands.Model("", true, iso.Root.name, "logik"), "an unknown section");
                Assert.AreEqual(dirty, iso.Scene.isDirty, "read-only: the scene is not modified");
            }
        }

        [Test]
        public void TheLogicAsTextTellsTheRealDecisionsAndOnlyNamesTheRest()
        {
            using (var iso = new IsolatedScene(IsolatedScene.FixtureFolder + "/02_ChoiceLogic.unity"))
            {
                var model = SceneStudy.ModelOf(iso.Root);
                var report = SimuLean.Logic.ModelLogic.Of(model);
                var search = new LogicSearch(report, model);
                string text = ModelLogicText.Of(report, search, "Choice");
                foreach (string noise in new[] { "parameterKey", "routing_mode", "maxWait", "onTimeout", "KeepWaiting", "(default)" })
                    StringAssert.DoesNotContain(noise, text);
                StringAssert.Contains("- [routing] Route best score: (out.family == item.family ? 10 : 0) - out.content", text);
                StringAssert.Contains("- [admission] Admit when element.open == 1", text);
                StringAssert.Contains("- [order] Release order prio desc, age", text);
                StringAssert.Contains("- [routing] Rule ShortestQueueRule", text);
                StringAssert.Contains("\n- Cell A (", text, "named without a decision of its own");
                StringAssert.Contains("- item.family: set by ", text);

                var router = report.Find("Router");
                string part = ModelLogicText.Of(report, search, "Choice", new[] { router });
                StringAssert.Contains("### Router (", part);
                StringAssert.DoesNotContain("### Pack Queue", part);
            }
        }
    }
}
