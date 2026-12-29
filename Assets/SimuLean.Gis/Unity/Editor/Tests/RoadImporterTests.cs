using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SimuLean.Gis;
using SimuLean.Gis.Editor;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>Roads and places of a map file in the scene: the roads as an asset, the places as nodes elements stand on, a run
    /// on them, and a second import of a corrected file.</summary>
    public class RoadImporterTests
    {
        private const string Folder = "Assets/SimuLeanModels/RoadImporterTests";
        private string file;

        [SetUp]
        public void SetUp() => file = Path.Combine(Path.GetTempPath(), "simulean-roads-" + Guid.NewGuid().ToString("N") + ".geojson");

        [TearDown]
        public void TearDown()
        {
            if (File.Exists(file)) File.Delete(file);
            AssetDatabase.DeleteAsset(Folder);
        }

        private static readonly GeoProjection Ground = new GeoProjection(new GeoPoint(-8.2, 43.5));

        private static string At(double x, double y)
        {
            var p = Ground.ToGeo(x, y);
            return FormattableString.Invariant($"[{p.Lon:R},{p.Lat:R}]");
        }

        // A main road of 4 km with a bend in the middle and a street of 1 km off it; a depot and a shop.
        private void Write(double shopX, bool shop = true)
        {
            string Feature(string properties, string type, string coordinates)
                => $"{{\"type\":\"Feature\",\"properties\":{{{properties}}},\"geometry\":{{\"type\":\"{type}\",\"coordinates\":{coordinates}}}}}";
            var f = new List<string>
            {
                Feature("\"highway\":\"primary\"", "LineString", $"[{At(0, 0)},{At(2000, 300)},{At(4000, 0)}]"),
                Feature("\"highway\":\"residential\"", "LineString", $"[{At(4000, 0)},{At(4000, 1000)}]"),
                Feature("\"name\":\"Depot\"", "Point", At(0, 20)),
            };
            if (shop) f.Add(Feature("\"name\":\"Shop\"", "Point", At(shopX, 900)));
            File.WriteAllText(file, "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",", f) + "]}");
        }

        private RoadImporter.Done Import(UnityTransportNetwork network)
        {
            var files = new[] { file };
            var answers = RoadImporter.Known(network, files);
            var survey = RoadSurvey.Of(RoadImporter.Read(files, answers), answers).Assume();
            if (network == null) survey.Settings.Origin = Ground.Origin;
            return RoadImporter.Import(network, files, survey, Folder + "/Roads.asset");
        }

        [Test]
        public void ALorryRunsOnTheRoadsOfAMapAndASecondImportKeepsWhatStandsOnThePlaces()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Write(4030);
                var done = Import(null);
                var net = done.Network;
                net.transform.SetParent(test.Root.transform);
                CollectionAssert.AreEquivalent(new[] { "Depot", "Shop" }, net.nodes.Select(n => n.NodeId), "only the places are scene objects");
                Assert.AreEqual(40.3f, net.nodes.First(n => n.NodeId == "Shop").transform.position.x, 0.01f, "drawn at 1:100");
                var markings = net.GetComponentInChildren<UnityNetworkMarkings>();
                Assert.AreEqual(UnityNetworkMarkings.LaneTint.ByProfile, markings.laneTint);
                Assert.Greater(markings.LaneCount, 3, "the roads are drawn");

                T Make<T>(string n) where T : Component
                {
                    var go = new GameObject(n);
                    go.transform.SetParent(test.Root.transform);
                    return go.AddComponent<T>();
                }
                var lorries = Make<UnityResourceTeam>("Lorries");
                lorries.AddMembers(1);
                lorries.travel = TeamTravel.Network;
                lorries.speed = 25;
                lorries.routeBy = RouteCriterion.Time;
                lorries.homeNode = net.nodes.First(n => n.NodeId == "Depot");
                var orders = Make<UnitySource>("Orders");
                orders.mode = SourceMode.InterArrival;
                orders.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1000f };
                var depot = Make<UnityQueue>("DepotStock"); depot.location = net.nodes.First(n => n.NodeId == "Depot");
                var shop = Make<UnityQueue>("ShopStock"); shop.location = net.nodes.First(n => n.NodeId == "Shop");
                var sink = Make<UnitySink>("Sold");
                orders.nextElements = new List<SElement> { depot };
                depot.nextElements = new List<SElement> { shop };
                shop.nextElements = new List<SElement> { sink };
                depot.transportBy = new TransportResourceUse { team = lorries };

                SimulationConfig cfg = SceneExtractor.Extract(test.Root).Config;
                Assert.AreEqual(net.roads.tracks.Count, cfg.Network.Tracks.Count);
                CollectionAssert.IsSubsetOf(new[] { "primary", "residential", "access" }, cfg.Network.Profiles.Select(p => p.Id));
                var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
                model.BuildModel(cfg);
                model.StartModel();
                model.Clock.AdvanceClock(1900);
                // 20 m off the road at 20 km/h, 4045 m at 70, 900 m at 30, 30 m off it
                double length = 2 * Math.Sqrt(2000.0 * 2000 + 300 * 300);
                double expected = 20 / (20 / 3.6) + length / (70 / 3.6) + 900 / (30 / 3.6) + 30 / (20 / 3.6);
                Assert.AreEqual(expected, model.Executors.First().GetTimeInState(ResourceStates.TRAVELING_LOADED) / model.Find("Sold").GetStatsInputCount(), 1);

                // the shop was drawn on the wrong side of the street: it moves, and its stock stays on it
                Write(3950);
                var again = Import(net);
                Assert.AreSame(net, again.Network);
                Assert.AreEqual(done.AssetPath, again.AssetPath);
                Assert.AreEqual(2, net.nodes.Count);
                Assert.AreSame(shop.location, net.nodes.First(n => n.NodeId == "Shop"));
                Assert.AreEqual(39.5f, shop.location.transform.position.x, 0.01f);
                CollectionAssert.IsEmpty(again.Stranded, "a road reaches every place somebody goes to");

                // a place of another name than the file's is another place: the import makes the file's, and what stands on the old one is told
                shop.location.name = "Kiosk";
                var renamed = Import(net);
                CollectionAssert.AreEqual(new[] { "Shop" }, renamed.PlacesAdded);
                Assert.AreEqual(1, renamed.Stranded.Count, string.Join(" | ", renamed.Stranded));
                StringAssert.StartsWith("No road reaches 'Kiosk', the location of 'ShopStock'", renamed.Stranded[0]);
                StringAssert.Contains("'Shop'", renamed.Stranded[0]);
                var kiosk = shop.location;
                shop.location = net.nodes.First(n => n.NodeId == "Shop");
                CollectionAssert.IsEmpty(Import(net).Stranded, "nobody goes to the old one any more");
                UnityEngine.Object.DestroyImmediate(kiosk.gameObject);

                // and a place that is not in the files any more stays, and is said
                Write(0, shop: false);
                var without = Import(net);
                CollectionAssert.AreEqual(new[] { "Shop" }, without.PlacesNotInTheFiles);
                StringAssert.Contains("'ShopStock'", without.Stranded.Single());
                Assert.IsNotNull(shop.location);
            }
        }

        [Test]
        public void AnotherMapSaysWhichPlacesMovedTheKilometresOfEachClassAndWhoWasLeftAwayFromItsPlace()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Write(4030);
                var first = Import(null);
                var net = first.Network;
                net.transform.SetParent(test.Root.transform);
                CollectionAssert.IsEmpty(first.Changes, "there was no map to compare with");
                Assert.IsNull(first.LeftBehind);
                var place = net.nodes.First(n => n.NodeId == "Shop");
                UnityQueue Stock(string name, Transform parent, Vector3 at)
                {
                    var go = new GameObject(name);
                    go.transform.SetParent(parent);
                    go.transform.position = at;
                    var q = go.AddComponent<UnityQueue>();
                    q.location = place;
                    return q;
                }
                Vector3 shop = place.transform.position;
                var stock = Stock("ShopStock", test.Root.transform, shop);
                Stock("Aside", test.Root.transform, shop + new Vector3(40, 0, 0));     // drawn beside the map on purpose
                Stock("OnThePlace", place.transform, shop);

                var same = Import(net);
                Assert.AreEqual("No place moved, and each class of road has the kilometres it had.", same.Changes.Single());
                Assert.IsNull(same.LeftBehind, "nothing moved");

                Write(3930);
                var corrected = Import(net);
                Assert.AreEqual("Places moved: 'Shop' 100 m.", corrected.Changes.Single(), "the roads are the same");
                StringAssert.Contains("'ShopStock' is now 1 m from 'Shop'", corrected.LeftBehind);
                StringAssert.DoesNotContain("Aside", corrected.LeftBehind);
                StringAssert.DoesNotContain("OnThePlace", corrected.LeftBehind);
                Assert.AreEqual(shop.x, stock.transform.position.x, 1e-4f, "the import does not move it");
                Assert.IsNull(Import(net).LeftBehind, "told once: the next import moves nothing");

                // the street closed: its class goes
                File.WriteAllText(file, File.ReadAllText(file).Replace("\"highway\":\"residential\"", "\"highway\":\"residential\",\"access\":\"no\""));
                var files = new[] { file };
                RoadImporter.Done Again(string key, object value)
                {
                    var answers = RoadImporter.Known(net, files);
                    answers.Set(key, null, value);
                    return RoadImporter.Import(net, files, RoadSurvey.Of(RoadImporter.Read(files, answers), answers).Assume(), Folder + "/Roads.asset");
                }
                StringAssert.StartsWith("Kilometres of road by class, before → after: residential 1 → 0.", Again("reach", 1000).Changes.Single());

                // at another scale the drawing moves whole, and no place of the ground does
                var smaller = Again("scale", 500);
                StringAssert.StartsWith("No place moved", smaller.Changes.Single());
                StringAssert.Contains("'ShopStock'", smaller.LeftBehind);
            }
        }

        [Test]
        public void AnotherImportKeepsTheHeightOfAPlaceAndSaysWhichLimitsItPutsBack()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Write(4030);
                var net = Import(null).Network;
                net.transform.SetParent(test.Root.transform);
                var shop = net.nodes.First(n => n.NodeId == "Shop").transform;
                shop.position += new Vector3(0, 2.5f, 0);
                int i = net.roads.profiles.FindIndex(p => p.id == "primary");
                var primary = net.roads.profiles[i];
                double limit = primary.maxSpeed;
                primary.maxSpeed = 15;
                net.roads.profiles[i] = primary;

                Write(3930);
                var again = Import(net);
                Assert.AreEqual(39.3f, shop.position.x, 0.01f, "it moved on the ground");
                Assert.AreEqual(2.5f, shop.position.y, 1e-4f, "and not in height");
                Assert.AreEqual(limit, net.roads.profiles.First(p => p.id == "primary").maxSpeed, 1e-9);
                Assert.AreEqual("Limits of the classes of road, before → after: primary 54 → 70 km/h.", again.Changes.Last());
                Assert.AreEqual(2, again.Changes.Count, string.Join(" | ", again.Changes));
            }
        }

        [Test]
        public void APlaceNoRoadReachesIsToldWhenATeamParksOrWorksThere()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Write(4030);
                var net = Import(null).Network;
                net.transform.SetParent(test.Root.transform);
                T Make<T>(string n, Transform parent) where T : Component
                {
                    var go = new GameObject(n);
                    go.transform.SetParent(parent);
                    return go.AddComponent<T>();
                }
                var yard = Make<UnityTransportNode>("Yard", net.transform);
                var bench = Make<UnityTransportNode>("Bench", net.transform);
                net.nodes.Add(yard);
                net.nodes.Add(bench);
                var fitters = Make<UnityResourceTeam>("Fitters", test.Root.transform);
                fitters.AddMembers(1);
                fitters.travel = TeamTravel.Network;
                fitters.homeNode = net.nodes.First(n => n.NodeId == "Depot");
                fitters.parkingNodes = new List<UnityTransportNode> { yard };
                var repair = Make<UnityMultiServer>("Repair", test.Root.transform);
                repair.location = net.nodes.First(n => n.NodeId == "Shop");
                repair.workNodes = new List<UnityTransportNode> { bench };
                repair.processBy = new ProcessResourceUse { team = fitters };

                var told = Import(net).Stranded;
                Assert.AreEqual(2, told.Count, string.Join(" | ", told));
                Assert.IsTrue(told.Any(s => s.StartsWith("No road reaches 'Yard', a parking node of 'Fitters'")), string.Join(" | ", told));
                Assert.IsTrue(told.Any(s => s.StartsWith("No road reaches 'Bench', a work node of 'Repair'")), string.Join(" | ", told));
            }
        }

        [Test]
        public void TheTagOfOneFileGoesBeforeThatOfAllAndTheAnswerNamesWhatWasLeftOut()
        {
            string osm = file + ".osm", before = SimuLeanModels.ModelsFolderOverride;
            using (new TestScene("Model", activate: true))
            {
                SimuLeanModels.ModelsFolderOverride = Folder;
                try
                {
                    File.WriteAllText(osm, "<osm><node id=\"1\" lat=\"43.5\" lon=\"-8.2\"/><node id=\"2\" lat=\"43.5\" lon=\"-8.19\"/><node id=\"3\" lat=\"43.5001\" lon=\"-8.195\"><tag k=\"shop\" v=\"yes\"/><tag k=\"name\" v=\"Corner\"/></node>" +
                                           "<way id=\"9\"><nd ref=\"1\"/><nd ref=\"2\"/><tag k=\"highway\" v=\"primary\"/></way></osm>");
                    Write(4030);
                    JObject Bring(string answers, string tag)
                    {
                        SimuLeanRoadCommands.ImportRoads(osm + ";" + file, answers: answers, tag: tag);
                        return JObject.FromObject(SimuLeanRoadCommands.ImportRoads(osm + ";" + file, answers: answers, assume: true, tag: tag));
                    }
                    var all = Bring("", "shop");
                    Assert.IsTrue((bool)all["imported"], all.ToString());
                    Assert.AreEqual(1, (int)all["places"], all.ToString());
                    Assert.AreEqual(1, all["report"].Count(r => ((string)r).Contains("2 points without the tag of the places, left out: 'Depot', 'Shop'.")), "once: " + all);
                    var own = Bring("{\"tag\":{\"" + Path.GetFileName(file) + "\":\"\"}}", "shop");
                    Assert.AreEqual(3, (int)own["places"], own.ToString());
                    Assert.IsNotEmpty(own["changes"], own.ToString());
                    var again = Bring("", "shop");
                    Assert.AreEqual(3, (int)again["places"], "the file that was given none keeps having none: " + again);
                }
                finally
                {
                    SimuLeanModels.ModelsFolderOverride = before;
                    File.Delete(osm);
                    var made = UnityCompat.FindAny<UnityTransportNetwork>();
                    if (made != null) UnityEngine.Object.DestroyImmediate(made.gameObject);
                }
            }
        }

        [Test]
        public void TheRoadsAreSavedBesideTheModelSoThatACopyOfItHasItsOwn()
        {
            string before = SimuLeanModels.ModelsFolderOverride;
            try
            {
                SimuLeanModels.ModelsFolderOverride = Folder;
                // (a folder with a scene of its name is a model; the file alone is enough here, and is never imported)
                Directory.CreateDirectory(Folder + "/Lorries");
                File.WriteAllText(Folder + "/Lorries/Lorries.unity", "");
                Assert.AreEqual(Folder + "/Lorries/town.asset", RoadImporter.AssetPathFor("C:/maps/town.osm", Folder + "/Lorries/Lorries.unity"));
                Assert.AreEqual(Folder + "/Roads/town.asset", RoadImporter.AssetPathFor("C:/maps/town.osm", ""), "a scene that is not a model's");
            }
            finally
            {
                SimuLeanModels.ModelsFolderOverride = before;
                if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
            }
        }

        [Test]
        public void AMapWithLatitudeAndLongitudeExchangedIsToldWhenItIsImportedOverAnother()
        {
            using (new TestScene("Model", activate: true))
            {
                string before = SimuLeanModels.ModelsFolderOverride;
                SimuLeanModels.ModelsFolderOverride = Folder;
                UnityTransportNetwork made = null;
                try
                {
                    JObject Import() => JObject.FromObject(SimuLeanRoadCommands.ImportRoads(file, assume: Asked()));
                    bool Asked() { SimuLeanRoadCommands.ImportRoads(file); return true; }
                    Write(4000);
                    var first = Import();
                    made = UnityCompat.FindAny<UnityTransportNetwork>();
                    Assert.IsTrue((bool)first["imported"], first.ToString());
                    Write(4100);
                    Assert.IsEmpty(Import()["warnings"].Where(w => ((string)w).Contains("This map lies")), "a corrected map of the same place");
                    File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file), @"\[(-?[\d.E-]+),(-?[\d.E-]+)\]", "[$2,$1]"));
                    var turned = Import();
                    Assert.IsTrue((bool)turned["imported"], turned.ToString());
                    Assert.AreEqual(1, turned["warnings"].Count(w => ((string)w).Contains("the wrong way round")), turned.ToString());
                    // back to the right one, then exchanged again at another scale
                    Write(4100);
                    Import();
                    File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file), @"\[(-?[\d.E-]+),(-?[\d.E-]+)\]", "[$2,$1]"));
                    SimuLeanRoadCommands.ImportRoads(file);
                    var smaller = JObject.FromObject(SimuLeanRoadCommands.ImportRoads(file, answers: "{\"scale\":200}", assume: true));
                    Assert.AreEqual(1, smaller["warnings"].Count(w => ((string)w).Contains("the wrong way round")), "at another scale too: " + smaller);
                }
                finally
                {
                    SimuLeanModels.ModelsFolderOverride = before;
                    if (made != null) UnityEngine.Object.DestroyImmediate(made.gameObject);
                }
            }
        }

        [Test]
        public void WhatAnImportWarnedOfIsToldByTheModelUntilTheMapIsCorrectedOrSaidToBeMeant()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                UnityTransportNetwork net = null;
                RoadImporter.Done Bring(GeoProjection ground, string answers = null)
                {
                    Write(4000);
                    if (ground != null)     // the same roads, elsewhere
                        File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file), @"\[(-?[\d.E-]+),(-?[\d.E-]+)\]", m =>
                        {
                            Ground.ToMetres(new GeoPoint(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)), out double x, out double y);
                            var p = ground.ToGeo(x, y);
                            return FormattableString.Invariant($"[{p.Lon:R},{p.Lat:R}]");
                        }));
                    var files = new[] { file };
                    var said = RoadImporter.Known(net, files).With(RoadAnswers.Parse(answers));
                    var done = RoadImporter.Import(net, files, RoadSurvey.Of(RoadImporter.Read(files, said), said).Assume(), Folder + "/Roads.asset");
                    net = done.Network;
                    net.transform.SetParent(test.Root.transform);
                    return done;
                }
                List<string> Told() => SceneExtractor.Extract(test.Root).Config.Warnings;
                var far = new GeoProjection(new GeoPoint(-4.2, 43.5));
                Bring(null);
                Assert.IsEmpty(Told(), "the first map has nothing to be compared with");
                Bring(far);
                StringAssert.Contains("This map lies", Told().Single());
                StringAssert.Contains("elsewhere = yes", Told().Single());
                Bring(far);
                Assert.AreEqual(1, Told().Count, "imported again without an answer");
                Bring(null);
                Assert.IsEmpty(Told(), "corrected: a new import takes the place of what the last one said");
                Bring(far, "{\"elsewhere\":\"yes\"}");
                Assert.IsEmpty(Told(), "it is meant");
                Bring(far);
                Assert.IsEmpty(Told(), "the answer is kept with the roads: a corrected map of the same region");
                Bring(new GeoProjection(new GeoPoint(-6.2, 40)));
                StringAssert.Contains("This map lies", Told().Single(), "the answer was of that region, not of any other");
            }
        }

        [Test]
        public void APlaceJoinedToAnotherRoadIsToldByTheImportAndNotByEveryRun()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                string Road(string more, string points) => $"{{\"type\":\"Feature\",\"properties\":{{\"highway\":\"primary\"{more}}},\"geometry\":{{\"type\":\"LineString\",\"coordinates\":[{points}]}}}}";
                string Place(string name, double x, double y) => $"{{\"type\":\"Feature\",\"properties\":{{\"name\":\"{name}\"}},\"geometry\":{{\"type\":\"Point\",\"coordinates\":{At(x, y)}}}}}";
                // the village stands at the end of a one-way road, which cannot be used to go and come back
                File.WriteAllText(file, "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",", Road("", $"{At(0, 0)},{At(3000, 0)},{At(5000, 0)}"), Road("", $"{At(0, 0)},{At(0, 5000)}"),
                    Road(",\"oneway\":\"yes\"", $"{At(3000, 0)},{At(3000, 3000)}"), Place("Depot", 0, 0), Place("Village", 3000, 3000)) + "]}");
                var files = new[] { file };
                var answers = RoadImporter.Known(null, files);
                var survey = RoadSurvey.Of(RoadImporter.Read(files, answers), answers).Assume();
                survey.Settings.Origin = Ground.Origin;
                survey.Settings.PlaceReach = 5000;
                var done = RoadImporter.Import(null, files, survey, Folder + "/Roads.asset");
                done.Network.transform.SetParent(test.Root.transform);
                StringAssert.Contains("The place 'Village' is joined to a road", done.Report.ToString());
                StringAssert.Contains("The place 'Village' is joined to a road", done.Network.roads.about);
                CollectionAssert.IsEmpty(SceneExtractor.Extract(test.Root).Config.Warnings);
            }
        }

        [Test]
        public void RoadsReplacedSinceTheSceneWasSavedAreNamedUntilItIsSavedAgain()
        {
            var host = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool untitled = string.IsNullOrEmpty(host.path);   // (no other scene can be made beside it)
            var scene = untitled ? host : UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Additive);
            try
            {
                Directory.CreateDirectory(Folder);
                AssetDatabase.Refresh();
                Assert.IsTrue(UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, Folder + "/Roads Kept.unity"));
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
                Write(4000);
                var made = Import(null).Network;
                Assert.IsEmpty(SavedAtOnce.Since(scene.path), "a new network goes with the scene's changes");
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
                Assert.IsEmpty(SavedAtOnce.Since(scene.path));
                Write(4100);
                Import(made);
                StringAssert.Contains("Roads.asset", SavedAtOnce.Since(scene.path).Single());
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
                Assert.IsEmpty(SavedAtOnce.Since(scene.path), "saved: there is nothing to bring back");
            }
            finally
            {
                if (untitled) UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.DefaultGameObjects, UnityEditor.SceneManagement.NewSceneMode.Single);
                else
                {
                    UnityEngine.SceneManagement.SceneManager.SetActiveScene(host);
                    UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        [Test]
        public void AWrongFileChangesNothing()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Write(9000);   // 5 km from any road
                Assert.Throws<FormatException>(() => Import(null));
                Assert.IsFalse(AssetDatabase.IsValidFolder(Folder));
                Assert.IsEmpty(test.Scene.GetRootGameObjects().Where(g => g.GetComponentInChildren<UnityTransportNetwork>() != null));
            }
        }

        // A layer whose classes have names of its own, and no limits.
        private void WriteLayer(string farm = "Farm")
            => File.WriteAllText(file, $"{{\"type\":\"FeatureCollection\",\"features\":[{{\"type\":\"Feature\",\"properties\":{{\"kind\":\"A-road\"}},\"geometry\":{{\"type\":\"LineString\",\"coordinates\":[{At(0, 0)},{At(4000, 0)}]}}}}," +
                                       $"{{\"type\":\"Feature\",\"properties\":{{\"kind\":\"{farm}\"}},\"geometry\":{{\"type\":\"LineString\",\"coordinates\":[{At(4000, 0)},{At(4000, 900)}]}}}}]}}");

        [Test]
        public void TheCommandAsksWhatTheDataLackImportsWithTheAnswersAndRemembersThem()
        {
            using (new TestScene("Model", activate: true))
            {
                string before = SimuLeanModels.ModelsFolderOverride;
                SimuLeanModels.ModelsFolderOverride = Folder;
                UnityTransportNetwork made = null;
                try
                {
                    JObject Import(string answers = "", bool assume = false) => JObject.FromObject(SimuLeanRoadCommands.ImportRoads(file, answers: answers, assume: assume));
                    WriteLayer();
                    var asked = Import();
                    Assert.IsFalse((bool)asked["imported"]);
                    CollectionAssert.Contains(asked["questions"].Select(q => (string)q["key"]).ToList(), "classProperty");
                    Assert.IsNull(UnityCompat.FindAny<UnityTransportNetwork>(), "nothing was made");

                    asked = Import("{\"classProperty\":\"kind\"}", assume: true);
                    CollectionAssert.AreEqual(new[] { "A-road", "Farm" }, asked["questions"].Select(q => (string)q["of"]), "agreeing does not say what the person alone knows");

                    var done = Import("{\"classProperty\":\"kind\",\"classes\":{\"A-road\":90,\"Farm\":20}}", assume: true);
                    Assert.IsTrue((bool)done["imported"], done.ToString());
                    made = UnityCompat.FindAny<UnityTransportNetwork>();
                    Assert.AreEqual(25, made.roads.profiles.First(p => p.id == "A-road").maxSpeed, 1e-3);

                    Assert.IsTrue((bool)Import()["imported"], "the same file again asks nothing");
                    WriteLayer("Forest");
                    asked = Import();
                    CollectionAssert.AreEqual(new[] { "Forest" }, asked["questions"].Select(q => (string)q["of"]), "a corrected one asks only what is new");
                }
                finally
                {
                    SimuLeanModels.ModelsFolderOverride = before;
                    if (made != null) UnityEngine.Object.DestroyImmediate(made.gameObject);
                }
            }
        }

        [Test]
        public void AgreeingWithWhatIsProposedHoldsOnlyForWhatWasShown()
        {
            using (new TestScene("Model", activate: true))
            {
                string before = SimuLeanModels.ModelsFolderOverride;
                SimuLeanModels.ModelsFolderOverride = Folder;
                UnityTransportNetwork made = null;
                try
                {
                    JObject Import(string answers = "", bool assume = false) => JObject.FromObject(SimuLeanRoadCommands.ImportRoads(file, answers: answers, assume: assume));
                    WriteLayer();
                    File.WriteAllText(file, File.ReadAllText(file).Replace("\"kind\":\"Farm\"", "\"other\":\"x\""));     // a road that says no class
                    CollectionAssert.Contains(Import()["questions"].Select(q => (string)q["key"]).ToList(), "classProperty");

                    const string Answers = "{\"classProperty\":\"kind\",\"classes\":{\"A-road\":90}}";
                    var asked = Import(Answers, assume: true);
                    Assert.IsFalse((bool)asked["imported"], "the speed of the roads without a class had not been shown");
                    Assert.IsTrue(asked["questions"].Any(q => q["proposed"] != null && (string)q["key"] == "classes"), asked.ToString());
                    Assert.IsNull(UnityCompat.FindAny<UnityTransportNetwork>(), "nothing was made");

                    var done = Import(Answers, assume: true);
                    Assert.IsTrue((bool)done["imported"], "now it had: " + done);
                    made = UnityCompat.FindAny<UnityTransportNetwork>();
                }
                finally
                {
                    SimuLeanModels.ModelsFolderOverride = before;
                    if (made != null) UnityEngine.Object.DestroyImmediate(made.gameObject);
                }
            }
        }

        [Test]
        public void ADownloadedFileBringsItsPlacesAndWhatItsSourceCallsThings()
        {
            string osm = file + ".osm", note = osm + ".source.json";
            try
            {
                File.WriteAllText(osm, "<osm><node id=\"1\" lat=\"43.5\" lon=\"-8.2\"/><node id=\"2\" lat=\"43.5\" lon=\"-8.19\"/><node id=\"3\" lat=\"43.5001\" lon=\"-8.195\"><tag k=\"shop\" v=\"yes\"/><tag k=\"name\" v=\"Corner\"/></node>" +
                                       "<way id=\"9\"><nd ref=\"1\"/><nd ref=\"2\"/><tag k=\"highway\" v=\"primary\"/></way></osm>");
                File.WriteAllText(note, "{\"source\":\"Test\",\"credit\":\"© Somebody\",\"licence\":\"Open\",\"date\":\"2026-01-01\",\"answers\":{\"tag\":\"shop\"}}");
                Write(4030);
                var files = new[] { osm, file };
                var map = RoadImporter.Read(files, RoadImporter.Known(null, files));
                CollectionAssert.AreEquivalent(new[] { "Corner", "Depot", "Shop" }, map.Places.Select(p => p.Name), "the tag is of its file: the points of the other are all places");
                StringAssert.Contains("© Somebody — Open", RoadDownloads.CreditOf(osm));
            }
            finally { File.Delete(osm); File.Delete(note); }
        }

        [Test]
        public void NothingIsDownloadedUntilAPersonTurnsAServerOn()
        {
            string before = RoadDownloads.SourcesFile;
            RoadDownloads.SourcesFile = Path.Combine(Path.GetTempPath(), "simulean-sources-" + Guid.NewGuid().ToString("N"), "sources.json");
            try
            {
                Assert.IsEmpty(RoadDownloads.Sources().Where(RoadDownloads.IsOn), "none comes turned on");
                var e = Assert.Throws<InvalidOperationException>(() => SimuLeanRoadCommands.DownloadRoads("43.48,-8.23"));
                StringAssert.Contains("only a person can", e.Message);
                StringAssert.Contains("overpass-api.de", e.Message, "it says which there are");

                RoadDownloads.Add(new RoadSource { Name = "Ours", Url = "http://localhost:1/items?bbox={west},{south},{east},{north}", Kind = RoadSource.Way.GeoJson });
                var ours = RoadDownloads.Sources().Last();
                Assert.IsFalse(RoadDownloads.IsOn(ours), "nor does one that is added");
                RoadDownloads.SetOn(ours, true);
                Assert.IsTrue(RoadDownloads.IsOn(ours));
                Assert.IsFalse(RoadDownloads.IsOn(new RoadSource { Name = "Ours", Url = "http://elsewhere/" }), "it is its address that was accepted");
                RoadDownloads.Remove(ours);
                Assert.IsEmpty(RoadDownloads.Sources().Where(RoadDownloads.IsOn));
            }
            finally
            {
                string folder = Path.GetDirectoryName(RoadDownloads.SourcesFile);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                RoadDownloads.SourcesFile = before;
            }
        }

        // A picture of so many pixels, of one colour.
        private static string Picture(string path, int width, int height)
        {
            var t = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                t.SetPixels32(Enumerable.Repeat(new Color32(40, 120, 60, 255), width * height).ToArray());
                File.WriteAllBytes(path, t.EncodeToPNG());
            }
            finally { UnityEngine.Object.DestroyImmediate(t); }
            return path;
        }

        [Test]
        public void AMapLiesUnderTheRoadsAtTheirPlaceAndScaleAndFollowsThem()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Write(4030);
                var bare = new GameObject("Bare");
                bare.transform.SetParent(test.Root.transform);
                string picture = Picture(Path.ChangeExtension(file, ".png"), 320, 200);
                try
                {
                    var e = Assert.Throws<InvalidOperationException>(() => MapUnderRoads.PutFile(bare.AddComponent<UnityTransportNetwork>(), picture, ""));
                    StringAssert.Contains("import them first", e.Message);
                    UnityEngine.Object.DestroyImmediate(bare);
                    var network = Import(null).Network;
                    network.transform.SetParent(test.Root.transform);
                    Assert.Throws<FormatException>(() => MapUnderRoads.PutFile(network, picture, ""), "nothing says what it covers");

                    // from 500 m west and south of the depot to 4.5 km east and 1.5 km north
                    GeoPoint a = Ground.ToGeo(-500, -500), b = Ground.ToGeo(4500, 1500);
                    string area = new GeoArea(a.Lon, a.Lat, b.Lon, b.Lat).ToString();
                    string without = JToken.FromObject(SceneExtractor.Extract(test.Root).Config).ToString();
                    var map = MapUnderRoads.PutFile(network, picture, area);
                    Assert.AreEqual(without, JToken.FromObject(SceneExtractor.Extract(test.Root).Config).ToString(), "only drawn: a run has nothing of it");
                    network.transform.position = new Vector3(7, 0, -3);

                    void OnTheGround(string when)
                    {
                        // where the picture has a point of the Earth, the network has it too
                        var roads = network.roads;
                        var frame = new GeoProjection(new GeoPoint(roads.longitude, roads.latitude));
                        foreach (var corner in new[] { (a, map.drawingRect.min), (b, map.drawingRect.max) })
                        {
                            frame.ToMetres(corner.Item1, out double east, out double north);
                            Assert.AreEqual(east / roads.scale, corner.Item2.x, 0.02, when);
                            Assert.AreEqual(north / roads.scale, corner.Item2.y, 0.02, when);
                        }
                        var quad = map.GetComponentInChildren<MeshRenderer>();
                        Assert.IsNotNull(quad, when + ": it is seen without Play");
                        Assert.AreEqual(5000 / roads.scale, quad.bounds.size.x, 0.05, when);
                        Assert.AreEqual(network.transform.TransformPoint(new Vector3(map.drawingRect.center.x, 0, map.drawingRect.center.y)).x, quad.bounds.center.x, 0.02, when);
                        Assert.AreEqual(1, quad.sharedMaterial.GetFloat("_Picture"), "with its own colours");
                    }
                    OnTheGround("laid");
                    Assert.AreSame(map, MapUnderRoads.Of(network));
                    Assert.AreEqual(320, map.texture.width, "the picture as it is, not stretched to a power of two");

                    // the roads again at another scale: the map follows
                    var files = new[] { file };
                    var answers = RoadImporter.Known(network, files);
                    answers.Set("scale", null, network.roads.scale * 2);
                    float wide = map.drawingRect.width;
                    RoadImporter.Import(network, files, RoadSurvey.Of(RoadImporter.Read(files, answers), answers).Assume(), Folder + "/Roads.asset");
                    Assert.AreEqual(wide / 2, map.drawingRect.width, 0.01, "half as large");
                    OnTheGround("after another import");

                    // the picture of the project again: what it covers is known, and there is one map
                    var again = MapUnderRoads.PutFile(network, AssetDatabase.GetAssetPath(map.texture), "");
                    Assert.AreSame(map, again);
                    OnTheGround("again");
                    string laid = AssetDatabase.GetAssetPath(map.texture);
                    MapUnderRoads.PutFile(network, picture, area);
                    Assert.AreEqual(laid, AssetDatabase.GetAssetPath(map.texture), "the same file again is not copied again");
                    // what the command says to make it paler does it
                    string more = (string)Answer(SimuLeanRoadCommands.MapPictureUnder(picture, area))["more"];
                    var said = System.Text.RegularExpressions.Regex.Match(more, @"simulean_set object='(.+?)' key=(\S+) value=(\S+)");
                    Assert.IsTrue(said.Success, more);
                    SimuLeanCommands.Set(said.Groups[1].Value, said.Groups[2].Value, said.Groups[3].Value);
                    Assert.AreEqual(0.5f, map.opacity, 1e-4f);
                    // moved by the person in the project: it is still the map
                    Assert.IsEmpty(AssetDatabase.RenameAsset(laid, "renamed"));
                    Assert.AreSame(map, MapUnderRoads.Of(network));
                    // a world file beside it says more than what it covered before
                    File.WriteAllText(Path.ChangeExtension(picture, ".pgw"), FormattableString.Invariant($"{(b.Lon - a.Lon) / 640:R}\n0\n0\n{(a.Lat - b.Lat) / 400:R}\n{a.Lon:R}\n{b.Lat:R}\n"));
                    MapUnderRoads.PutFile(network, picture, "");
                    Assert.AreEqual(2500 / network.roads.scale, map.drawingRect.width, 0.1, "half of each side");
                    Assert.AreEqual(1, network.GetComponentsInChildren<FloorPlanUnderlay>(true).Length);

                    MapUnderRoads.Show(map, false);
                    Assert.IsNull(map.GetComponentInChildren<MeshRenderer>(), "hidden");
                    MapUnderRoads.Show(map, true);
                    var copy = UnityEngine.Object.Instantiate(map.gameObject, test.Root.transform);
                    Assert.AreEqual(1, copy.GetComponentsInChildren<MeshRenderer>(true).Length, "a copy draws it once");

                    // the rectangle asked for has every road and place inside
                    var all = MapUnderRoads.AreaOf(network);
                    foreach (var p in new[] { Ground.ToGeo(0, 0), Ground.ToGeo(4000, 1000), Ground.ToGeo(2000, 300) })
                        Assert.IsTrue(p.Lon > all.West && p.Lon < all.East && p.Lat > all.South && p.Lat < all.North, all.ToString());
                }
                finally { File.Delete(picture); File.Delete(Path.ChangeExtension(picture, ".pgw")); }
            }
        }

        [Test]
        public void APictureIsNotAskedForUntilAPersonTurnsAServerOnAndOneHadIsNotAskedForAgain()
        {
            string before = RoadDownloads.SourcesFile;
            RoadDownloads.SourcesFile = Path.Combine(Path.GetTempPath(), "simulean-sources-" + Guid.NewGuid().ToString("N"), "sources.json");
            using (var test = new TestScene("Model", activate: true))
                try
                {
                    Write(4030);
                    var network = Import(null).Network;
                    network.transform.SetParent(test.Root.transform);
                    var e = Assert.Throws<InvalidOperationException>(() => SimuLeanRoadCommands.MapPictureUnder());
                    StringAssert.Contains("only a person can", e.Message);
                    StringAssert.Contains("ign.es", e.Message, "it says which there are");
                    StringAssert.DoesNotContain("overpass", e.Message, "and those of roads are not of pictures");

                    var ours = new RoadSource { Name = "Ours", Kind = RoadSource.Way.Picture, Url = "http://localhost:1/?bbox={west},{south},{east},{north}&w={width}&h={height}" };
                    RoadDownloads.Add(ours);
                    var added = RoadDownloads.Sources().Last();
                    Assert.AreEqual(RoadSource.Way.Picture, added.Kind, "its kind is kept");
                    Assert.Throws<InvalidOperationException>(() => MapUnderRoads.Ask(network, added, MapUnderRoads.AreaOf(network)), "off");
                    RoadDownloads.SetOn(added, true);

                    // one downloaded before, beside the model
                    var area = MapUnderRoads.AreaOf(network);
                    string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(network.roads)).Replace('\\', '/');
                    string had = Picture(folder + "/had.png", 64, 32);
                    RoadDownloads.WriteNote(had, new Dictionary<string, object> { ["address"] = added.Url, ["area"] = area.ToString(), ["credit"] = "Ours" });
                    string hidden = had + ".hidden";
                    File.Move(had, hidden);

                    // nobody answers there: said once to the one who asks, and again only by asking again
                    JObject Ask(bool cancel = false) => JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(SimuLeanRoadCommands.MapPictureUnder(cancel: cancel, wait: 0)));
                    var state = Ask();
                    var first = RoadDownloads.Current;
                    Assert.IsTrue(SpinWait.SpinUntil(() => first.Task.IsCompleted, 20000));
                    RoadDownloads.Pump();
                    if ((string)state["state"] == "running") state = Ask();
                    Assert.AreEqual("failed", (string)state["state"], state.ToString());
                    StringAssert.Contains("cannot be reached", (string)state["error"]);
                    Assert.AreSame(first, RoadDownloads.Current, "the server was asked once");
                    Assert.AreEqual("none", (string)JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(SimuLeanRoadCommands.DownloadRoads()))["state"], "it is no download of roads");

                    File.Move(hidden, had);
                    Assert.IsNull(MapUnderRoads.Ask(network, added, area), "nothing is asked");
                    var map = MapUnderRoads.Of(network);
                    Assert.AreEqual(had, AssetDatabase.GetAssetPath(map.texture));
                    Assert.AreEqual("Ours", map.credit);
                }
                finally
                {
                    string folder = Path.GetDirectoryName(RoadDownloads.SourcesFile);
                    if (Directory.Exists(folder)) Directory.Delete(folder, true);
                    RoadDownloads.SourcesFile = before;
                }
        }

        private static JObject Answer(object of) => JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(of));

        // Outlines on the ground of the test: each (east, north, side, properties).
        private static string Outlines(string path, IEnumerable<(double x, double y, double side, string properties)> of)
        {
            File.WriteAllText(path, "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",", of.Select(b =>
                $"{{\"type\":\"Feature\",\"properties\":{{{b.properties}}},\"geometry\":{{\"type\":\"Polygon\",\"coordinates\":[[{At(b.x, b.y)},{At(b.x + b.side, b.y)},{At(b.x + b.side, b.y + b.side)},{At(b.x, b.y + b.side)},{At(b.x, b.y)}]]}}}}")) + "]}");
            return path;
        }

        [Test]
        public void BuildingsAreRaisedWhereTheyAreOnceTheirHeightIsKnown()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Write(4030);
                var network = Import(null).Network;
                network.transform.SetParent(test.Root.transform);
                string without = JToken.FromObject(SceneExtractor.Extract(test.Root).Config).ToString();
                string outlines = Outlines(Path.ChangeExtension(file, ".buildings.geojson"), new[]
                {
                    (100.0, 100.0, 40.0, "\"height\":20"), (4100, 850, 30, "\"building\":\"yes\""), (4100, 800, 30, "\"building\":\"yes\",\"height\":12"),
                    (0, 3000, 50, "\"building\":\"yes\""),
                });
                try
                {
                    // what is not known is asked, and agreeing holds only for what was shown
                    var asked = Answer(SimuLeanRoadCommands.MapBuildingsRaised(outlines, around: 0.3f, assume: true));
                    Assert.IsFalse((bool)asked["raised"], asked.ToString());
                    Assert.AreEqual("height", (string)asked["questions"][0]["key"]);
                    Assert.AreEqual(MapBuildings.Usual, (double)asked["questions"][0]["proposed"]);
                    Assert.AreEqual(1, asked["questions"][0]["buildingsOfEachKind"].Sum(k => (int)k), asked.ToString());
                    Assert.IsNull(BuildingsOnMap.Of(network));
                    var done = Answer(SimuLeanRoadCommands.MapBuildingsRaised(outlines, around: 0.3f, assume: true));
                    Assert.IsTrue((bool)done["raised"], done.ToString());
                    // (one says it is a building, so the first, which does not, is something else; the last is far from every place)
                    Assert.AreEqual(2, (int)done["buildings"]);
                    Assert.AreEqual(1, (int)done["heightsAssumed"]);
                    Assert.AreEqual(without, JToken.FromObject(SceneExtractor.Extract(test.Root).Config).ToString(), "only drawn: a run has nothing of them");

                    void Stand(float scale, float highest)
                    {
                        var b = BuildingsOnMap.Of(network);
                        var box = new Bounds();
                        foreach (var r in b.GetComponentsInChildren<MeshRenderer>()) { if (box.size == Vector3.zero) box = r.bounds; else box.Encapsulate(r.bounds); }
                        var ground = new GeoProjection(new GeoPoint(network.roads.longitude, network.roads.latitude));
                        ground.ToMetres(Ground.ToGeo(4100, 800), out double x, out double z);
                        Assert.AreEqual(x / scale, box.min.x, 0.01, "east");
                        Assert.AreEqual(z / scale, box.min.z, 0.01, "north");
                        Assert.AreEqual(30 / scale, box.size.x, 0.01);
                        Assert.AreEqual(80 / scale, box.size.z, 0.01);
                        Assert.AreEqual(highest / scale, box.max.y, 0.005, "their height at the scale of the map");
                    }
                    Stand(100, 12);
                    Assert.IsTrue(BuildingsOnMap.Of(network).GetComponentsInChildren<MeshRenderer>().All(r => r.GetComponent<LODGroup>() != null), "from afar they are not drawn");

                    // answered: raised again, in their place, and one file of shapes
                    done = Answer(SimuLeanRoadCommands.MapBuildingsRaised(outlines, around: 0.3f, answers: "{\"height\":25}"));
                    Assert.IsTrue((bool)done["raised"], done.ToString());
                    Stand(100, 25);
                    Assert.AreEqual(1, network.GetComponentsInChildren<MapBuildingsView>(true).Length);
                    var near = BuildingsOnMap.Request(network, "", 0.3);
                    Assert.AreEqual(25, BuildingsOnMap.Known(network, outlines, near).Height, "the same again: not asked twice");
                    Assert.IsNull(BuildingsOnMap.Known(network, outlines, BuildingsOnMap.Request(network, "", 0.4)).Height, "what was said of some is not of others");

                    // undone, the ones before are back whole; their shapes go only when a saved scene no longer needs them
                    string last = BuildingsOnMap.AssetOf(BuildingsOnMap.Of(network));
                    Undo.PerformUndo();
                    Stand(100, 12);
                    Undo.PerformRedo();
                    Stand(100, 25);
                    Assert.AreEqual(2, Directory.GetFiles(Folder, "*_raised*.asset").Length);
                    BuildingsOnMap.ThrowAway(test.Root.scene);
                    CollectionAssert.AreEqual(new[] { last }, Directory.GetFiles(Folder, "*_raised*.asset").Select(f => f.Replace('\\', '/')));

                    // the roads at another scale: they follow
                    var files = new[] { file };
                    var answers = RoadImporter.Known(network, files);
                    answers.Set("scale", null, 50.0);
                    RoadImporter.Import(network, files, RoadSurvey.Of(RoadImporter.Read(files, answers), answers).Assume(), Folder + "/Roads.asset");
                    Stand(50, 25);

                    // the saved shapes are read back whole
                    string asset = Directory.GetFiles(Folder, "*_raised*.asset")[0];
                    AssetDatabase.ImportAsset(asset.Replace('\\', '/'), ImportAssetOptions.ForceUpdate);
                    Assert.AreEqual(2 * (4 * 4 + 6), AssetDatabase.LoadAllAssetsAtPath(asset.Replace('\\', '/')).OfType<Mesh>().Sum(m => m.vertexCount));
                }
                finally { File.Delete(outlines); }
            }
        }

        [Test]
        public void ATownIsAskedAboutBeforeItIsRaisedAndAWholeRegionIsRefused()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Write(4030);
                var network = Import(null).Network;
                network.transform.SetParent(test.Root.transform);
                string outlines = Path.ChangeExtension(file, ".buildings.geojson");
                try
                {
                    Outlines(outlines, Enumerable.Range(0, BuildingsOnMap.Many + 1).Select(i => (20.0 * (i % 100), 20.0 * (i / 100), 12.0, "\"height\":9")));
                    var asked = Answer(SimuLeanRoadCommands.MapBuildingsRaised(outlines));
                    Assert.IsFalse((bool)asked["raised"]);
                    Assert.AreEqual("many", (string)asked["questions"][0]["key"], asked.ToString());
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var done = Answer(SimuLeanRoadCommands.MapBuildingsRaised(outlines, assume: true));
                    Assert.AreEqual(BuildingsOnMap.Many + 1, (int)done["buildings"], done.ToString());
                    var drawn = BuildingsOnMap.Of(network).GetComponentsInChildren<MeshFilter>();
                    TestContext.WriteLine($"{BuildingsOnMap.Many + 1} buildings in {watch.Elapsed.TotalSeconds:0.0} s, {drawn.Length} squares, {new FileInfo(AssetDatabase.GetAssetPath(drawn[0].sharedMesh)).Length / 1048576.0:0.0} MB");
                    Assert.Less(watch.Elapsed.TotalSeconds, 20);
                    Assert.Greater(drawn.Length, 5, "in squares of ground, each drawn or not by itself");
                }
                finally { File.Delete(outlines); }
                var e = Assert.Throws<FormatException>(() => BuildingsOnMap.Request(network, "43.5,-8.2", 30));
                StringAssert.Contains("km² of ground", e.Message);
            }
        }

        [Test]
        public void FinerMapsLieOverTheMapOnlyRoundThePlaces()
        {
            string before = RoadDownloads.SourcesFile;
            RoadDownloads.SourcesFile = Path.Combine(Path.GetTempPath(), "simulean-sources-" + Guid.NewGuid().ToString("N"), "sources.json");
            using (var test = new TestScene("Model", activate: true))
                try
                {
                    Write(4030);
                    var network = Import(null).Network;
                    network.transform.SetParent(test.Root.transform);
                    var ours = new RoadSource { Name = "Ours", Kind = RoadSource.Way.Picture, Url = "http://localhost:1/?bbox={west},{south},{east},{north}&w={width}&h={height}" };
                    RoadDownloads.Add(ours);
                    RoadDownloads.SetOn(ours, true);

                    // as if they were downloaded before: the whole, and one round each of the two places
                    string Had(string name, GeoArea area, int pixels)
                    {
                        string path = Picture(Folder + "/" + name + ".png", 64, 64);
                        RoadDownloads.WriteNote(path, new Dictionary<string, object> { ["address"] = ours.Url, ["area"] = area.ToString(), ["pixels"] = pixels, ["credit"] = "Ours" });
                        return path;
                    }
                    Had("whole", MapUnderRoads.AreaOf(network), MapPicture.MaxPixels);
                    var squares = MapUnderRoads.Squares(network, 0.5);
                    Assert.AreEqual(2, squares.Count, "the depot and the shop are 4 km apart");
                    Assert.AreEqual(1, MapUnderRoads.Squares(network, 10).Count, "and in one picture of 10 km round");
                    for (int i = 0; i < 2; i++) Had("fine" + i, squares[i], MapPicture.FinePixels);

                    Assert.AreEqual("Map", (string)Answer(SimuLeanRoadCommands.MapPictureUnder())["object"]);
                    var fine = Answer(SimuLeanRoadCommands.MapPictureUnder(around: 0.5f));
                    Assert.AreEqual(2, (int)fine["pictures"], fine.ToString());
                    var maps = MapUnderRoads.All(network);
                    Assert.AreEqual(3, maps.Count);
                    Assert.AreEqual("Map", MapUnderRoads.Of(network).name, "the map of the whole is still that");
                    var whole = MapUnderRoads.Of(network).GetComponentInChildren<MeshRenderer>().sharedMaterial.renderQueue;
                    foreach (var m in maps.Where(m => m.layer > 0))
                    {
                        Assert.AreEqual(10, m.drawingRect.width, 0.05, "a kilometre at 1:100");
                        Assert.Greater(m.GetComponentInChildren<MeshRenderer>().sharedMaterial.renderQueue, whole, "drawn over it");
                    }
                    // again, and they are not more; the whole changed, and they stay
                    SimuLeanRoadCommands.MapPictureUnder(around: 0.5f);
                    SimuLeanRoadCommands.MapPictureUnder();
                    Assert.AreEqual(3, MapUnderRoads.All(network).Count);
                }
                finally
                {
                    string folder = Path.GetDirectoryName(RoadDownloads.SourcesFile);
                    if (Directory.Exists(folder)) Directory.Delete(folder, true);
                    RoadDownloads.SourcesFile = before;
                }
        }
    }
}
