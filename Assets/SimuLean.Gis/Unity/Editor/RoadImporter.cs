using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Serialization;
using SimuLean.Unity;
using SimuLean.Unity.Editor;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Gis.Editor
{
    /// <summary>
    /// Puts the roads and places of map files in the scene: the roads in a <see cref="NetworkAsset"/> of the project, each place as a
    /// Transport Node under the network, and floor markings that draw the roads by class. Importing again updates all of it: the
    /// roads are replaced in the same asset and places are moved to where they are now. The elements on a place keep it as their location and
    /// are not moved with it: some are drawn beside the map on purpose. It is said (<see cref="Done.LeftBehind"/>).
    /// </summary>
    public static class RoadImporter
    {
        /// <summary>What an import did.</summary>
        public sealed class Done
        {
            public UnityTransportNetwork Network;
            public RoadImportReport Report;
            public string AssetPath;
            public List<string> PlacesAdded = new List<string>(), PlacesNotInTheFiles = new List<string>();
            /// <summary>A sentence per place of the scene that no road reaches and that a team going by the roads needs.</summary>
            public List<string> Stranded = new List<string>();
            /// <summary>What the map changed in the one the network had, in sentences (<see cref="RoadChanges"/>); empty when it had none.</summary>
            public List<string> Changes = new List<string>();
            /// <summary>The elements that are drawn farther from their place than before, as it moved; null: none.</summary>
            public string LeftBehind;
        }

        /// <summary>Where the roads of <paramref name="file"/> are saved: beside the model whose scene is <paramref name="scenePath"/>, so
        /// a copy of the model has its own; a scene that is not a model's: the models' folder, under <c>Roads</c>.</summary>
        public static string AssetPathFor(string file, string scenePath)
            => (SimuLeanModels.ModelOfScene(scenePath)?.Folder ?? SimuLeanModels.ModelsFolder + "/Roads") + "/" + Path.GetFileNameWithoutExtension(file) + ".asset";

        internal static string SceneOf(UnityTransportNetwork network)
            => network != null ? network.gameObject.scene.path : UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;

        /// <summary>The answers known before asking: those of the network's last import, and what the sources the files were downloaded from say of them.</summary>
        public static RoadAnswers Known(UnityTransportNetwork network, IReadOnlyList<string> files)
        {
            var known = new RoadAnswers();
            var asset = network != null ? network.roads : null;
            if (asset != null && string.IsNullOrEmpty(asset.answers)) known.Set("scale", null, asset.scale);
            else if (asset != null) known.With(RoadAnswers.Parse(asset.answers));
            known.Set("elsewhere", null, null);     // it was said of that map: the next one may be wrong
            foreach (string f in files)
                if (RoadDownloads.NoteOf(f)?.GetObject("answers") is Dictionary<string, object> said) known.AddOfSource(Path.GetFileName(f), said);
            return known;
        }

        /// <summary>The roads and places of <paramref name="files"/>; <c>tag</c> of the answers says which points are places.</summary>
        public static GeoMap Read(IReadOnlyList<string> files, RoadAnswers answers)
        {
            if (files == null || files.Count == 0) throw new FormatException("No file to import.");
            var map = new GeoMap();
            foreach (string f in files)
            {
                string tag = answers.Of("tag", Path.GetFileName(f)) as string;
                map.Add(GeoFiles.Read(f, string.IsNullOrWhiteSpace(tag) ? null : tag.Trim()));
            }
            return map;
        }

        /// <summary>Imports what was looked at into <paramref name="network"/> (null: a new one). Nothing is imported while a question is open.
        /// <paramref name="assetPath"/>: where a new asset is saved (<c>Assets/….asset</c>). Nothing changes when something is wrong.</summary>
        public static Done Import(UnityTransportNetwork network, IReadOnlyList<string> files, RoadSurvey survey, string assetPath)
        {
            var open = survey.Open.ToList();
            if (open.Count > 0) throw new FormatException($"{open.Count} questions about the data are open: {open[0].Text}");
            var settings = survey.Settings;
            var asset = network != null ? network.roads : null;
            // the same place on the floor as before, at the same scale
            if (asset != null && settings.Origin == null && asset.scale == settings.Scale) settings.Origin = new GeoPoint(asset.longitude, asset.latitude);
            bool replaced = asset != null;
            if (replaced) settings.Before = asset.elsewhere && settings.MeantElsewhere != false ? new GeoPoint(asset.elsewhereLongitude, asset.elsewhereLatitude) : new GeoPoint(asset.longitude, asset.latitude);
            var made = RoadImport.Build(survey.Map, settings);

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Import roads");
            int group = Undo.GetCurrentGroup();
            var done = new Done { Report = made.Report };
            try
            {
                if (network == null)
                {
                    var go = new GameObject("Roads");
                    Undo.RegisterCreatedObjectUndo(go, "Import roads");
                    network = Undo.AddComponent<UnityTransportNetwork>(go);
                }
                else Undo.RegisterCompleteObjectUndo(network, "Import roads");
                done.Network = network;
                var places = new HashSet<string>(made.Report.Places.Select(p => p.Key), StringComparer.Ordinal);
                var stood = Stood(network);
                var ground = replaced ? OnTheGround(network, asset) : null;
                Places(network, made, places, done);
                done.LeftBehind = LeftBehind(stood);
                if (replaced)
                {
                    var had = asset.tracks.Select(t => new NetworkTrackConfig { From = t.from, To = t.to, Profile = t.profile, Length = t.length }).ToList();
                    var notBefore = RoadChanges.NotInTheMapBefore(ground.Keys, had, made);
                    done.Changes = RoadChanges.Told(RoadChanges.Moved(ground, asset.scale, made, settings.Scale, notBefore),
                        RoadChanges.KilometresByClass(had, settings.PlaceAccess.Id),
                        RoadChanges.KilometresByClass(made.Network.Tracks, settings.PlaceAccess.Id),
                        asset.profiles.Select(p => NetworkProfileConfig.Of(p.id, p.maxSpeed)), made.Network.Profiles, notBefore);
                }

                if (asset == null)
                {
                    asset = ScriptableObject.CreateInstance<NetworkAsset>();
                    Directory.CreateDirectory(Path.GetDirectoryName(assetPath));
                    AssetDatabase.CreateAsset(asset, AssetDatabase.GenerateUniqueAssetPath(assetPath));
                }
                else Undo.RegisterCompleteObjectUndo(asset, "Import roads");
                asset.Store(made.Network, places);
                asset.longitude = made.Projection.Origin.Lon;
                asset.latitude = made.Projection.Origin.Lat;
                asset.scale = settings.Scale;
                asset.about = "From " + string.Join(", ", files.Select(Path.GetFileName)) + "\n" + string.Concat(files.Select(RoadDownloads.CreditOf).Where(c => c != null).Distinct().Select(c => c + "\n")) + made.Report;
                // of the whole map; a place joined to another road is in the report, for whoever imports it to look at
                asset.warning = made.Report.Elsewhere ?? "";
                if (settings.MeantElsewhere is bool meant)
                {
                    asset.elsewhere = replaced && meant;
                    (asset.elsewhereLongitude, asset.elsewhereLatitude) = meant ? (made.Report.Middle.Lon, made.Report.Middle.Lat) : (0, 0);
                }
                asset.answers = survey.Answers.OfEach(files.Select(Path.GetFileName)).ToJson();
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(asset);
                network.roads = asset;
                network.InvalidateBuild();
                done.Stranded.AddRange(Stranded(network, done.PlacesAdded));
                Markings(network);
                MapUnderRoads.Follow(network);
                BuildingsOnMap.Follow(network);
                EditorUtility.SetDirty(network);
                done.AssetPath = AssetDatabase.GetAssetPath(asset);
                if (replaced) SavedAtOnce.Record(network.gameObject.scene.path, done.AssetPath, "the roads of the last import; to have others, import their file again");
                return done;
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
            finally { Undo.CollapseUndoOperations(group); }
        }

        private static void Places(UnityTransportNetwork network, RoadImportResult made, HashSet<string> places, Done done)
        {
            var had = network.SceneNodes().Where(n => n != null).ToList();
            var byId = new Dictionary<string, UnityTransportNode>(StringComparer.Ordinal);
            foreach (var n in had) byId[n.NodeId] = n;
            var added = new List<UnityTransportNode>();
            foreach (var n in made.Network.Nodes)
            {
                if (!places.Contains(n.Id)) continue;
                float height = (float)n.Y;
                if (byId.TryGetValue(n.Id, out var node)) height = network.transform.InverseTransformPoint(node.transform.position).y;     // a map says none: that a person gave it
                else
                {
                    var go = new GameObject(n.Id);
                    Undo.RegisterCreatedObjectUndo(go, "Import roads");
                    Undo.SetTransformParent(go.transform, network.transform, "Import roads");
                    node = Undo.AddComponent<UnityTransportNode>(go);
                    added.Add(node);
                    done.PlacesAdded.Add(n.Id);
                }
                Undo.RecordObject(node.transform, "Import roads");
                node.transform.position = network.transform.TransformPoint(new Vector3((float)n.X, height, (float)n.Z));
            }
            network.nodes = had.Concat(added).ToList();
            // a place of an earlier import that is not in the files any more: it stays (elements may stand on it), and it is said
            if (network.roads == null) return;
            var ends = new HashSet<string>(network.roads.tracks.SelectMany(t => new[] { t.from, t.to }), StringComparer.Ordinal);
            done.PlacesNotInTheFiles.AddRange(had.Select(n => n.NodeId).Where(id => ends.Contains(id) && !places.Contains(id)));
        }

        // Where on the Earth the places of the scene stand, by the roads the network has.
        private static Dictionary<string, GeoPoint> OnTheGround(UnityTransportNetwork network, NetworkAsset roads)
        {
            var projection = new GeoProjection(new GeoPoint(roads.longitude, roads.latitude));
            var at = new Dictionary<string, GeoPoint>(StringComparer.Ordinal);
            foreach (var n in network.SceneNodes().Where(n => n != null))
            {
                Vector3 p = network.transform.InverseTransformPoint(n.transform.position);
                at[n.NodeId] = projection.ToGeo(p.x * roads.scale, p.z * roads.scale);
            }
            return at;
        }

        private static float Apart(SElement e, UnityTransportNode n)
            => new Vector2(e.transform.position.x - n.transform.position.x, e.transform.position.z - n.transform.position.z).magnitude;

        // The elements with a place of the network as their location, and how far from it they are drawn.
        private static List<(SElement element, UnityTransportNode place, float apart)> Stood(UnityTransportNetwork network)
        {
            var nodes = new HashSet<UnityTransportNode>(network.SceneNodes().Where(n => n != null));
            return UnityCompat.FindAll<SElement>().SelectMany(e => new[] { e.location, e.pickupLocation }.Where(n => n != null && nodes.Contains(n)).Distinct().Select(n => (e, n, Apart(e, n))))
                .OrderBy(s => s.e.name, StringComparer.Ordinal).ToList();
        }

        // Those whose place went away from them. One drawn far aside on purpose is as well aside of a place that moved a little: that is not told.
        private static string LeftBehind(List<(SElement element, UnityTransportNode place, float apart)> stood)
        {
            var left = stood.Select(s => (s.element, s.place, s.apart, now: Apart(s.element, s.place))).Where(s => s.now - s.apart >= Mathf.Max(0.5f, s.apart / 4)).ToList();
            if (left.Count == 0) return null;
            return "Places moved in the scene and what stands on them did not: " +
                   string.Join(", ", left.Take(5).Select(s => FormattableString.Invariant($"'{s.element.name}' is now {s.now:0.#} m from '{s.place.NodeId}'"))) +
                   (left.Count > 5 ? $" and {left.Count - 5} more" : "") + ". A team that goes by the roads goes to the place all the same; to see them there, move them (simulean_move, or by hand).";
        }

        // the places no track reaches where a Network team starts or parks, or an element stands or is worked at that it serves: nobody can get there
        private static IEnumerable<string> Stranded(UnityTransportNetwork network, List<string> added)
        {
            var ends = new HashSet<string>(network.roads.tracks.SelectMany(t => new[] { t.from, t.to }), StringComparer.Ordinal);
            foreach (var e in network.edges) if (e?.nodeA != null && e.nodeB != null) { ends.Add(e.nodeA.NodeId); ends.Add(e.nodeB.NodeId); }
            var off = network.SceneNodes().Where(n => n != null && !ends.Contains(n.NodeId)).ToList();
            if (off.Count == 0) yield break;
            var teams = UnityCompat.FindAll<UnityResourceTeam>().Where(t => t.gameObject.scene == network.gameObject.scene && t.travel == TeamTravel.Network).ToList();
            var served = TravelEffects.ServedBy(teams).OrderBy(e => e.name, StringComparer.Ordinal).ToList();
            foreach (var n in off)
            {
                var stand = served.Where(e => e.location == n || e.pickupLocation == n).Select(e => e.name).ToList();
                var start = teams.Where(t => t.homeNode == n || t.members.Any(m => m != null && m.homeNode == n)).Select(t => t.name).ToList();
                var worked = served.Where(e => e.workNodes != null && e.workNodes.Contains(n)).Select(e => e.name).ToList();
                var park = teams.Where(t => t.parkingNodes != null && t.parkingNodes.Contains(n)).Select(t => t.name).ToList();
                if (stand.Count + start.Count + worked.Count + park.Count == 0) continue;
                string who = string.Join(" and ", new[]
                {
                    stand.Count > 0 ? $"the location of {TravelEffects.Names(stand)}" : null, worked.Count > 0 ? $"a work node of {TravelEffects.Names(worked)}" : null,
                    start.Count > 0 ? $"the home of {TravelEffects.Names(start)}" : null, park.Count > 0 ? $"a parking node of {TravelEffects.Names(park)}" : null,
                }.Where(s => s != null));
                yield return $"No road reaches '{n.NodeId}', {who}: nobody gets there. Give them another place" +
                             (added.Count > 0 ? $" (the import added {TravelEffects.Names(added)}, if it is one of these by another name)" : "") + ", or import a file that has it.";
            }
        }

        // The roads painted by class, on the floor markings the network has or on new ones.
        internal static void Markings(UnityTransportNetwork network)
        {
            var markings = UnityCompat.FindAll<UnityNetworkMarkings>(true).FirstOrDefault(m => m.network == network);
            if (markings == null)
            {
                var go = new GameObject("Road markings");
                Undo.RegisterCreatedObjectUndo(go, "Import roads");
                Undo.SetTransformParent(go.transform, network.transform, "Import roads");
                go.transform.localPosition = Vector3.zero;
                markings = Undo.AddComponent<UnityNetworkMarkings>(go);
                markings.network = network;
                markings.drawNodes = false;
                markings.laneTint = UnityNetworkMarkings.LaneTint.ByProfile;
                markings.laneWidth = 0.35f;
                markings.laneColors = new List<Color>
                {
                    new Color(0.86f, 0.36f, 0.30f), new Color(0.93f, 0.62f, 0.28f), new Color(0.95f, 0.82f, 0.40f),
                    // the lesser roads in blues: a grey is lost on an aerial photo and a white on a street map
                    new Color(0.30f, 0.72f, 0.95f), new Color(0.25f, 0.56f, 0.95f), new Color(0.45f, 0.46f, 0.92f),
                };
            }
            markings.Rebuild();
        }
    }
}
