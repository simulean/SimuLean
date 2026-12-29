using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The templates of <c>simulean_apply</c> (<see cref="EditTemplates"/>): many alike from a table and the operations of
    /// one row, several fields in one operation, and the copies of <c>simulean_repeat</c> that read their own members.
    /// </summary>
    public class EditTemplatesTests : SceneTestFixture
    {
        private const string Root = "TemplateModel";
        protected override string RootName => Root;

        private static JObject Apply(string ops, bool validateOnly = false) => (JObject)SimuLeanCommands.Apply(ops.Replace('`', '"'), validateOnly);
        private static string Refused(string ops) => Assert.Throws<ArgumentException>(() => Apply(ops)).Message;
        private static GameObject Go(string name) => GameObject.Find(name);
        private static T Of<T>(string name) where T : Component { Assert.IsNotNull(Go(name), name); return Go(name).GetComponent<T>(); }

        // the plain operations a list stands for, as "add Q1", "set Q1.capacity=5", "connect A>B"
        private static string[] Plain(string ops)
            => EditTemplates.Expand(JArray.Parse(ops.Replace('`', '"'))).Edits.Select(e => e.Operation).Select(o =>
                (string)o["op"] == "set" ? $"set {o["object"]}.{o["key"]}={o["value"]}" : (string)o["op"] == "connect" ? $"connect {o["from"]}>{o["to"]}" : $"{o["op"]} {o["name"]}").ToArray();

        [Test]
        public void AnEachMakesEveryRowInOneUndoStep()
        {
            var a = Apply(@"[{`op`: `each`, `rows`: [{`c`: 0, `s`: 0}, {`c`: 0, `s`: 1}, {`c`: 1, `s`: 0}],
                `let`: {`p`: `${c}${s}`, `x0`: `=10 + 13.8 * c + (s == 0 ? -4.55 : 4.55)`},
                `do`: [
                  {`op`: `add`, `type`: `Queue`, `name`: `Pos${p}`, `x`: `${x0}`, `z`: `${s == 0 ? 6 : 58}`, `parent`: `TemplateModel`, `set`: {`capacity`: `${2 + c}`, `gated`: true}},
                  {`op`: `add`, `type`: `Reaction`, `name`: `Arrive${p}`, `parent`: `TemplateModel`, `set`: {`signal`: `ItemEntered`, `sources`: `Pos${p}`,
                     `condition`: `content('Pos${p}') > 0`, `actions`: [
                       {`kind`: `SetElementProperty`, `target`: `Pos${p}`, `name`: `flight`, `value`: `item.flight`},
                       {`kind`: `Release`, `target`: `Pos${p}`}]}}]}]");
            Assert.AreEqual(3, (int)a["templates"][0]["rows"], a.ToString());
            Assert.AreEqual(6, (int)a["templates"][0]["objects"]);
            Assert.AreEqual(3, Of<UnityQueue>("Pos10").capacity);
            Assert.AreEqual(14.55f, Go("Pos01").transform.position.x, 1e-4f);
            Assert.AreEqual(58f, Go("Pos01").transform.position.z, 1e-4f);
            var r = Of<UnityReaction>("Arrive01");
            Assert.AreEqual("content('Pos01') > 0", r.condition);
            Assert.AreEqual(2, r.actions.Count);
            Assert.AreEqual("Pos01", r.actions[0].target.name);
            Assert.AreEqual("item.flight", r.actions[0].value);
            UnityEditor.Undo.PerformUndo();
            Assert.IsNull(Go("Pos00"), "one undo step takes the three rows back");
            Assert.IsNull(Go("Arrive10"));
        }

        [Test]
        public void ValidateOnlyShowsTheFirstRowAndChangesNothing()
        {
            var a = Apply(@"[{`op`: `each`, `count`: 4, `do`: [{`op`: `add`, `type`: `Queue`, `name`: `Q${i|00}`, `x`: `${4 * i}`, `parent`: `TemplateModel`, `set`: {`capacity`: 3}}]}]", true);
            var first = (JArray)a["templates"][0]["firstRow"];
            Assert.AreEqual(2, first.Count, a.ToString());
            Assert.AreEqual("Q01", (string)first[0]["name"]);
            Assert.AreEqual("4", (string)first[0]["x"]);
            Assert.AreEqual("capacity", (string)first[1]["key"]);
            Assert.IsNull(Go("Q01"));
        }

        [Test]
        public void HolesAreCalculatedOverTheRow()
        {
            CollectionAssert.AreEqual(new[] { "add A07", "add A7-154.85" },
                Plain(@"[{`op`: `each`, `rows`: [{`g`: `07`}], `do`: [{`op`: `add`, `name`: `A${g}`}, {`op`: `add`, `name`: `A${g + 0}-${118 + 13.8 * 3 - 4.55}`}]}]"),
                "a column alone as the table has it; a number without the noise of its arithmetic");
            CollectionAssert.AreEqual(new[] { "connect P1>S1", "connect P1>S2", "connect P2>S1", "connect P2>S2" },
                Plain(@"[{`op`: `each`, `rows`: [{`p`: 1}, {`p`: 2}], `do`: [{`op`: `each`, `count`: 2, `do`: [{`op`: `connect`, `from`: `P${p}`, `to`: `S${i}`}]}]}]"), "an each inside another");
            CollectionAssert.AreEqual(new[] { "add W2" },
                Plain(@"[{`op`: `each`, `rows`: [{`n`: 1, `wide`: false}, {`n`: 2, `wide`: true}], `do`: [{`op`: `add`, `name`: `W${n}`, `when`: `wide == 1`}]}]"), "only the rows where when holds");
            CollectionAssert.AreEqual(new[] { "set A.properties.k=B", "set A.properties.k=none" },
                Plain(@"[{`op`: `each`, `rows`: [{`k`: `B`}, {`k`: ``}], `do`: [{`op`: `set`, `object`: `A`, `key`: `properties.k`, `value`: `${has(k) ? k : 'none'}`}]}]"), "a cell that may be empty");
        }

        [Test]
        public void AHoleThatCannotBeFilledIsAnError()
        {
            string Each(string row, string name) => $@"[{{`op`: `each`, `rows`: [{{{row}}}], `do`: [{{`op`: `add`, `type`: `Queue`, `name`: `{name}`}}]}}]";
            string e = Refused(Each("`gate`: 3", "Q${gat}"));
            StringAssert.Contains("operation 1, row 1 (gate=3), do[1]: name:", e);
            StringAssert.Contains("no name 'gat'", e);
            StringAssert.Contains("empty in this row", Refused(Each("`gate`: ``", "Q${gate}")));
            StringAssert.Contains("random", Refused(Each("`gate`: 3", "Q${rand()}")));
            StringAssert.Contains("the model", Refused(Each("`gate`: 3", "Q${content('Q1')}")));
            StringAssert.Contains("no time here", Refused(Each("`gate`: 3", "Q${gate + now()}")));
            StringAssert.Contains("arithmetic", Refused(Each("`gate`: `B`", "Q${gate + 1}")));
            StringAssert.Contains("whole number", Refused(Each("`gate`: 1.5", "Q${gate|00}")));
            StringAssert.Contains("a hole is written", Refused(Each("`gate`: 3", "Q${gate")));
            StringAssert.Contains("in the \"do\" of an each", Refused(@"[{`op`: `add`, `type`: `Queue`, `name`: `Q${i}`}]"));
            Assert.IsNull(Go("Q3"));
        }

        [Test]
        public void ATemplatesMistakesAreNamedOnceWithTheirRow()
        {
            string e = Refused(@"[{`op`: `each`, `count`: 5, `do`: [{`op`: `add`, `type`: `Queue`, `name`: `Q${i}`, `set`: {`nosuch`: 1}}]}]");
            StringAssert.Contains("operation 1, row 1, do[1], nosuch", e);
            StringAssert.Contains("and in 4 more rows", e);
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(e, "has no field").Count, e);
            Assert.IsNull(Go("Q1"));
            StringAssert.Contains("adds 'Q', which operation 1, row 1", Refused(@"[{`op`: `each`, `count`: 2, `do`: [{`op`: `add`, `type`: `Queue`, `name`: `Q`}]}]"));
            StringAssert.Contains("up to 40000 operations", Refused(@"[{`op`: `each`, `count`: 20000, `do`: [{`op`: `remove`, `object`: `A`}, {`op`: `remove`, `object`: `B`}]}]"));
            StringAssert.Contains("not evry", Refused(@"[{`op`: `each`, `count`: 2, `evry`: 1, `do`: [{`op`: `remove`, `object`: `A`}]}]"));
        }

        [Test]
        public void AColumnInNoHoleAndAWhenThatNeverHoldsAreTold()
        {
            var a = Apply(@"[{`op`: `each`, `rows`: [{`n`: 1, `gate`: 4}], `do`: [
                {`op`: `add`, `type`: `Queue`, `name`: `Q${n}`, `parent`: `TemplateModel`}, {`op`: `add`, `type`: `Sink`, `name`: `S${n}`, `when`: `n > 1`}]}]");
            var w = a["warnings"].Select(x => (string)x).ToArray();
            Assert.IsTrue(w.Any(x => x.Contains("gate is in the rows")), a.ToString());
            Assert.IsTrue(w.Any(x => x.Contains("do[2]: no row meets its when 'n > 1'")), a.ToString());
        }

        [Test]
        public void ARowsFileIsReadAsTheModelsTables()
        {
            string file = Path.GetFullPath($"Temp/template_rows_{Guid.NewGuid():N}.csv");
            File.WriteAllText(file, "n,closings\n1,\"300,420\"\n2,510\n");
            try
            {
                CollectionAssert.AreEqual(new[] { "set R1.atTimes=300,420", "set R2.atTimes=510" },
                    Plain($@"[{{`op`: `each`, `rows`: `{file.Replace('\\', '/')}`, `do`: [{{`op`: `set`, `object`: `R${{n}}`, `key`: `atTimes`, `value`: `${{closings}}`}}]}}]"));
            }
            finally { File.Delete(file); }
            StringAssert.Contains("no file 'nowhere.csv'", Refused(@"[{`op`: `each`, `rows`: `nowhere.csv`, `do`: [{`op`: `remove`, `object`: `A`}]}]"));
        }

        [Test]
        public void TheGuidesExampleBuilds()
        {
            string guide = File.ReadAllText("docs/agents/topics/series.md").Replace("\r", "");
            int from = guide.IndexOf("```json\n", StringComparison.Ordinal) + 8;
            var ops = JArray.Parse(guide.Substring(from, guide.IndexOf("```", from, StringComparison.Ordinal) - from));
            ops[0]["rows"] = JArray.Parse(@"[{'ward': 'A', 'bay': 1, 'beds': 2, 'longest': 60, 'isolation': 0}, {'ward': 'B', 'bay': 1, 'beds': 3, 'longest': 45, 'isolation': 1}]");
            ((JObject)ops[0]).Remove("save");
            ops.AddFirst(JObject.Parse("{'op': 'add', 'type': 'Queue', 'name': 'Triage'}"));
            ops.AddFirst(JObject.Parse("{'op': 'add', 'type': 'Queue', 'name': 'Isolation', 'x': 30}"));
            try
            {
                Apply(ops.ToString());
                Assert.AreEqual(3, Of<UnityMultiServer>("Bay B01").capacity);
                CollectionAssert.AreEqual(new[] { "Isolation" }, Of<SElement>("Bay B01").nextElements.Select(e => e.name));
                Assert.AreEqual(0, Of<SElement>("Bay A01").nextElements.Count);
                Assert.AreEqual("content('Bay A01') >= 2", Of<UnityReaction>("Full A01").condition);
            }
            finally { UnityEditor.Undo.PerformUndo(); }
        }

        [Test]
        public void AListIsWrittenWhole()
        {
            Apply(@"[{`op`: `add`, `type`: `Queue`, `name`: `Q`, `parent`: `TemplateModel`},
                     {`op`: `add`, `type`: `Reaction`, `name`: `R`, `parent`: `TemplateModel`, `set`: {`signal`: `ItemEntered`, `sources`: `Q`, `actions`: [
                        {`kind`: `SetItemLabel`, `name`: `a`, `value`: `1`}, {`kind`: `SetItemLabel`, `name`: `b`, `value`: `2`}]}}]");
            Assert.AreEqual(2, Of<UnityReaction>("R").actions.Count);
            Apply(@"[{`op`: `set`, `object`: `R`, `set`: {`actions`: [{`kind`: `SetItemLabel`, `name`: `c`, `value`: `min(1, 2)`}], `timing`: `Immediate`}}]");
            var r = Of<UnityReaction>("R");
            Assert.AreEqual(1, r.actions.Count, "the list given, not the old one with its first item changed");
            Assert.AreEqual("c", r.actions[0].name);
            Apply(@"[{`op`: `set`, `object`: `Q`, `key`: `entryLabels`, `value`: [`t = uniform(0, 25)`, `n = 1`]}]");
            CollectionAssert.AreEqual(new[] { "t = uniform(0, 25)", "n = 1" }, Of<UnityQueue>("Q").entryLabels, "a comma inside a text does not split it");
        }

        [Test]
        public void SaveNeedsAModelWithACard()
            => StringAssert.Contains("not a model with a card",
                Refused(@"[{`op`: `each`, `count`: 1, `save`: `Queues`, `do`: [{`op`: `add`, `type`: `Queue`, `name`: `Q${i}`}]}]"));

        [Test]
        public void ARepeatedGroupReadsItsOwnMembers()
        {
            Apply(@"[{`op`: `add`, `type`: `Queue`, `name`: `Pos`, `parent`: `TemplateModel`}, {`op`: `add`, `type`: `Queue`, `name`: `Other`, `x`: 9, `parent`: `TemplateModel`},
                     {`op`: `add`, `type`: `Reaction`, `name`: `Close`, `parent`: `TemplateModel`, `set`: {`signal`: `ItemEntered`, `sources`: `Pos`, `message`: `Pos closed`,
                        `condition`: `content('Pos') > 0 && content('Other') == 0 && item.kind != 'Position'`,
                        `actions`: [{`kind`: `SetElementProperty`, `target`: `Pos`, `name`: `n`, `value`: `content('Pos')`}]}}]");
            var a = (JObject)SimuLeanCommands.Repeat("Pos;Close", 2, "0,0,6");
            var r = Of<UnityReaction>("Close_2");
            Assert.AreEqual("content('Pos_2') > 0 && content('Other') == 0 && item.kind != 'Position'", r.condition);
            Assert.AreEqual("content('Pos_2')", r.actions[0].value);
            Assert.AreEqual("Pos_2", r.actions[0].target.name);
            Assert.AreEqual("content('Pos') > 0 && content('Other') == 0 && item.kind != 'Position'", Of<UnityReaction>("Close").condition, "the original is left alone");
            Assert.IsTrue(a["renamedInTexts"].Any(x => ((string)x).StartsWith("Close_2.condition")), a.ToString());
            Assert.IsTrue(a["warnings"].Any(x => ((string)x).Contains("Close_1.message still names 'Pos'")), "a plain text is told, not changed: " + a);
        }

        [Test]
        public void ALetJoinsAListIntoOneText()
        {
            CollectionAssert.AreEqual(new[] { "set Slide1.condition=content('Ring1_1') + content('Ring1_2') + content('Ring1_3') < 30" },
                Plain(@"[{`op`: `each`, `rows`: [{`c`: 1}], `let`: {`rings`: {`count`: 3, `text`: `content('Ring${c}_${i}')`, `join`: ` + `}},
                         `do`: [{`op`: `set`, `object`: `Slide${c}`, `key`: `condition`, `value`: `${rings} < 30`}]}]"));
            CollectionAssert.AreEqual(new[] { "set Kit A.sources=P1,P3", "set Kit B.sources=P2" },
                Plain(@"[{`op`: `each`, `rows`: [{`kit`: `A`}, {`kit`: `B`}],
                          `let`: {`parts`: {`rows`: [{`part`: `P1`, `of`: `A`}, {`part`: `P2`, `of`: `B`}, {`part`: `P3`, `of`: `A`}], `when`: `of == kit`, `text`: `${part}`, `join`: `,`}},
                          `do`: [{`op`: `set`, `object`: `Kit ${kit}`, `key`: `sources`, `value`: `${parts}`}]}]"), "the rows of one kit: a bill of materials");
            StringAssert.Contains("the text would be empty", Refused(@"[{`op`: `each`, `count`: 1, `let`: {`a`: {`count`: 2, `when`: `i > 5`, `text`: `x`}}, `do`: [{`op`: `remove`, `object`: `${a}`}]}]"));
        }

        [Test]
        public void ANetworkOfNodesWithOneWayTracks()
        {
            Apply(@"[{`op`: `add`, `type`: `Transport Network`, `name`: `Net`, `parent`: `TemplateModel`},
                     {`op`: `each`, `count`: 2, `do`: [{`op`: `each`, `rows`: [{`side`: `N`, `z0`: 0}, {`side`: `S`, `z0`: 5}], `do`: [
                        {`op`: `add`, `type`: `Transport Node`, `name`: `${side}${lane}`, `parent`: `Net`, `z`: `${z0}`}]}], `let`: {`lane`: `${i}`}},
                     {`op`: `each`, `count`: 2, `do`: [{`op`: `connect`, `from`: `N${i}`, `to`: `S${i}`, `oneWay`: true}]},
                     {`op`: `connect`, `from`: `S1`, `to`: `N1`, `oneWay`: true}]");
            var net = Of<UnityTransportNetwork>("Net");
            CollectionAssert.AreEqual(new[] { "N1>S1", "N2>S2", "S1>N1" }, net.edges.Select(e => e.nodeA.name + ">" + e.nodeB.name));
            Assert.IsTrue(net.edges.All(e => !e.bidirectional));
        }

        [Test]
        public void TheItemsOfOneListComeFromTheRows()
        {
            Apply(@"[{`op`: `add`, `type`: `Reaction`, `name`: `R`, `parent`: `TemplateModel`, `set`: {`signal`: `RunStarted`}},
                     {`op`: `each`, `rows`: [{`label`: `a`}, {`label`: `b`}, {`label`: `c`}], `do`: [
                        {`op`: `set`, `object`: `R`, `set`: {`actions[${i - 1}]`: {`kind`: `SetItemLabel`, `name`: `${label}`, `value`: `${10 * i}`}}}]}]");
            CollectionAssert.AreEqual(new[] { "a=10", "b=20", "c=30" }, Of<UnityReaction>("R").actions.Select(x => x.name + "=" + x.value));
        }

        [Test]
        public void DecorationAndTablesAreMadeInSeriesToo()
        {
            string file = Path.GetFullPath($"Temp/template_arrivals_{Guid.NewGuid():N}.csv").Replace('\\', '/');
            File.WriteAllText(file, "Time,Name,Q\n1,Part,1\n5,Part,2\n");
            try
            {
                Apply($@"[{{`op`: `each`, `count`: 2, `do`: [
                    {{`op`: `add`, `type`: `Source`, `name`: `Src${{i}}`, `x`: `${{5 * i}}`, `parent`: `TemplateModel`, `set`: {{`mode`: `Schedule`}}}},
                    {{`op`: `load_table`, `object`: `Src${{i}}`, `file`: `{file}`}},
                    {{`op`: `place_model`, `asset`: `Box`, `box`: `1,1,2`, `name`: `Post${{i}}`, `x`: `${{5 * i}}`, `z`: 3, `parent`: `TemplateModel`}}]}}]");
            }
            finally { File.Delete(file); }
            Assert.AreEqual(2, Of<UnitySource>("Src2").dataTable.Rows["Time"].Count);
            Assert.AreEqual(10f, Go("Post2").transform.position.x, 1e-3f);
        }

        [Test]
        public void OneOperationCannotGiveTwoObjectsTheSameName()
            => StringAssert.Contains("Cell1", Assert.Throws<ArgumentException>(() => Apply(@"[{`op`: `add`, `type`: `Queue`, `name`: `A`, `parent`: `TemplateModel`},
                {`op`: `add`, `type`: `Queue`, `name`: `B`, `x`: 5, `parent`: `TemplateModel`}, {`op`: `repeat`, `group`: `A;B`, `count`: 1, `offset`: `0,0,6`, `names`: `Cell{i}`}]")).Message);

        [Test]
        public void AKeyAnOperationDoesNotHaveIsRefused()
            => StringAssert.Contains("not sets", Assert.Throws<ArgumentException>(() => Apply("[{`op`: `each`, `count`: 3, `do`: [{`op`: `add`, `type`: `Queue`, `name`: `Q${i}`, `sets`: {`capacity`: 5}}]}]")).Message);

        [Test]
        public void ATextThatLooksLikeADateStaysAsWritten()
        {
            Apply(@"[{`op`: `each`, `rows`: [{`at`: `2026-05-04T10:00:00`}], `do`: [{`op`: `add`, `type`: `Reaction`, `name`: `R`, `parent`: `TemplateModel`, `set`: {`message`: `${at}`}}]}]");
            Assert.AreEqual("2026-05-04T10:00:00", Of<UnityReaction>("R").message);
        }

        [Test]
        public void AWordIsNotTheNumberZeroInAWhen()
        {
            Apply(@"[{`op`: `each`, `rows`: [{`gate`: 0}, {`gate`: 1}, {`gate`: `A`}], `do`: [{`op`: `add`, `type`: `Queue`, `name`: `Q${gate}`, `parent`: `TemplateModel`, `x`: `${5 * i}`, `when`: `gate == 'A' || gate == '1'`}]}]");
            Assert.IsNull(GameObject.Find("Q0"));
            Assert.IsNotNull(GameObject.Find("Q1"));
            Assert.IsNotNull(GameObject.Find("QA"));
        }

        [Test]
        public void ARepeatedConditionKeepsTheValuesItCompares()
        {
            Apply(@"[{`op`: `add`, `type`: `Queue`, `name`: `Bay`, `parent`: `TemplateModel`}, {`op`: `add`, `type`: `Reaction`, `name`: `Full`, `parent`: `TemplateModel`,
                      `set`: {`signal`: `ItemEntered`, `sources`: `Bay`, `condition`: `item.type == 'Bay' && content('Bay') > 1`}}]");
            var a = (JObject)SimuLeanCommands.Repeat("Bay;Full", 1, "0,0,6");
            Assert.AreEqual("item.type == 'Bay' && content('Bay_1') > 1", Of<UnityReaction>("Full_1").condition);
            Assert.IsTrue(a["warnings"].Any(w => ((string)w).Contains("Full_1.condition")), a.ToString());
        }

        [Test]
        public void WhatATablesReadingSaysIsInTheAnswer()
        {
            string file = Path.GetFullPath($"Temp/template_notes_{Guid.NewGuid():N}.csv").Replace('\\', '/');
            File.WriteAllText(file, "time,Name\n1,Part\n");
            try
            {
                var a = Apply($"[{{`op`: `add`, `type`: `Source`, `name`: `Src`, `parent`: `TemplateModel`}}, {{`op`: `load_table`, `object`: `Src`, `file`: `{file}`}}]");
                Assert.IsTrue(a["warnings"].Any(w => ((string)w).Contains("No column Time")), a.ToString());
            }
            finally { File.Delete(file); }
        }

        [Test]
        public void DisconnectingAOneWayTrackLeavesTheOneBack()
        {
            Apply(@"[{`op`: `add`, `type`: `Transport Network`, `name`: `Net`, `parent`: `TemplateModel`},
                     {`op`: `each`, `count`: 2, `do`: [{`op`: `add`, `type`: `Transport Node`, `name`: `N${i}`, `x`: `${5 * i}`, `parent`: `Net`}]},
                     {`op`: `connect`, `from`: `N1`, `to`: `N2`, `oneWay`: true}, {`op`: `connect`, `from`: `N2`, `to`: `N1`, `oneWay`: true}, {`op`: `disconnect`, `from`: `N1`, `to`: `N2`}]");
            CollectionAssert.AreEqual(new[] { "N2>N1" }, Of<UnityTransportNetwork>("Net").edges.Select(e => e.nodeA.name + ">" + e.nodeB.name));
        }

        [Test]
        public void ALongListOfOneFormIsAnsweredWithTheEach()
        {
            string ops = "[" + string.Join(",", Enumerable.Range(1, 45).Select(n => $"{{`op`: `add`, `type`: `Queue`, `name`: `Q{n}`, `x`: {4 * n}, `parent`: `TemplateModel`}}")) + "]";
            Assert.IsTrue(Apply(ops)["warnings"].Any(w => ((string)w).Contains("one each with a table writes them once")));
        }
    }
}
