using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Unity;
using SimuLean.Unity.Editor;
using Unity.Pipeline.Commands;
using UnityEditor;

namespace SimuLean.Gis.Editor
{
    /// <summary>The agent commands that make a network from map files (<see cref="RoadImporter"/>) and download them (<see cref="RoadDownloads"/>).</summary>
    public static class SimuLeanRoadCommands
    {
        [CliCommand("simulean_import_roads", "Make the network of the scene from the roads and places of map files (GeoJSON, as a GIS program exports a layer, or OpenStreetMap XML " +
                                             ".osm; longitude and latitude). It looks first: what the data lack or call by names of their own comes back as questions " +
                                             "and nothing is imported (imported=false). Show the person the questions and what is proposed, then call again with answers " +
                                             "(and assume=true when they agree with the proposals). " +
                                             "Imported: the roads are saved as an asset of the project, each place is a " +
                                             "Transport Node to give as location, and the roads are painted by class. Real lengths and speed " +
                                             "limits; one-way streets kept. report says what was read, assumed and left out: read it. Give the team " +
                                             "travel=Network and routeBy=Time. Again on the same network: the answers are remembered, the roads are replaced and the places " +
                                             "moved; changes says which, and the km and the limits of the classes of road that change. The elements on a place keep it as location and are not moved with it: a warning names " +
                                             "those left away from it.", Tags = new[] { "simulean" })]
        public static object ImportRoads(
            [CliArg("file", "Map files, separated by ';' (roads in one and places in another, for instance): absolute, or relative to the project.", Required = true)] string file,
            [CliArg("object", "The Transport Network that takes them (empty = the scene's, or a new one).")] string @object = "",
            [CliArg("answers", "What the data mean, as JSON by the questions' keys: {\"classProperty\":\"kind\",\"classes\":{\"A-road\":90,\"Farm\":\"no\",\"Toll\":{\"kmh\":120,\"like\":\"motorway\"},\"(rest)\":50}}. " +
                               "A class: km/h, no (left out) or a class it is like. Also tolerance (metres the drawing may be from the road, 5) reach (metres from a place to its road, 500) and elsewhere (yes: a map far from the one the network had is meant, and the model stops warning of it).")] string answers = "",
            [CliArg("assume", "true: the person agrees with every proposal an earlier call showed.")] bool assume = false,
            [CliArg("tag", "The tag of the points that are places, 'shop' or 'amenity=hospital' (empty = every point of a GeoJSON file, none of an OpenStreetMap one). For one file only: answers={\"tag\":{\"town.osm\":\"shop\"}}, which goes before this. It replaces the tags of an earlier import, those of one file too: say them again; only a file that was given none (\"\") keeps having none.")] string tag = "",
            [CliArg("scale", "Metres of the ground in a metre of the scene (-1 = the last import's, or 100).")] float scale = -1)
            => AgentReply.Of(() =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new ArgumentException("Roads are imported in Edit mode: leave Play first.");
                var files = file.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(f => SimuLeanCommands.FullPath(f.Trim())).ToList();
                string missing = files.FirstOrDefault(f => !File.Exists(f));
                if (missing != null) throw new ArgumentException($"Map file '{missing}' not found.");
                UnityTransportNetwork network = null;
                if (!string.IsNullOrWhiteSpace(@object))
                    network = SimuLeanCommands.FindObject(@object).GetComponent<UnityTransportNetwork>() ?? throw new ArgumentException($"'{@object}' is not a Transport Network.");
                else network = UnityCompat.FindAny<UnityTransportNetwork>();

                var said = RoadImporter.Known(network, files);
                if (!string.IsNullOrWhiteSpace(tag)) said.SetTagOfAll(tag.Trim());
                said.With(RoadAnswers.Parse(answers));      // (after the tag of all: what is said of one file holds)
                if (scale != -1) said.Set("scale", null, Math.Round((double)scale, 4));
                var survey = RoadSurvey.Of(RoadImporter.Read(files, said), said);
                // agreeing holds for what was shown: what an answer has just raised is shown first
                string about = string.Join(";", files);
                bool allShown = shownOf == about && survey.Open.Where(q => q.Proposal != null).All(q => shown.Contains(Shown(q)));
                if (assume && allShown) survey = survey.Assume();
                if (survey.Open.Any())
                {
                    if (shownOf != about) shown.Clear();
                    shownOf = about;
                    foreach (var q in survey.Open) shown.Add(Shown(q));
                    return Questions(survey);
                }

                var done = RoadImporter.Import(network, files, survey, RoadImporter.AssetPathFor(files[0], RoadImporter.SceneOf(network)));
                return new
                {
                    imported = true, network = done.Network.name, asset = done.AssetPath, places = done.Report.Places.Count, added = done.PlacesAdded,
                    notInTheFiles = done.PlacesNotInTheFiles, changes = done.Changes, nodes = done.Report.Nodes, tracks = done.Report.Tracks,
                    profiles = done.Network.roads.profiles.Select(p => p.id).ToList(), report = done.Report.ToString().Split('\n').Union(survey.Notes).ToList(),
                    answers = survey.Answers.ToJson(),
                    warnings = done.Report.Warnings.Concat(done.Stranded).Concat(done.LeftBehind == null ? new string[0] : new[] { done.LeftBehind }).ToList(),
                };
            });

        // what was already asked of these files
        private static readonly HashSet<string> shown = new HashSet<string>(StringComparer.Ordinal);
        private static string shownOf = "";
        private static string Shown(RoadQuestion q) => q.Key + "|" + q.Of + "|" + q.Proposal;

        private static object Questions(RoadSurvey survey)
        {
            var proposed = new RoadAnswers();
            foreach (var q in survey.Open.Where(q => q.Proposal != null)) proposed.Set(q.Key, q.Of, q.Proposal);
            survey.Preview(out string problem);
            var answer = new Dictionary<string, object>
            {
                ["imported"] = false,
                ["questions"] = survey.Open.Select(q =>
                {
                    var row = new Dictionary<string, object> { ["key"] = q.Key };
                    if (q.Of != null) row["of"] = q.Of;
                    row["question"] = q.Text;
                    if (q.Roads > 0) row["roads"] = q.Roads;
                    if (q.Km > 0) row["km"] = Math.Round(q.Km, 1);
                    if (q.Proposal != null) row["proposed"] = q.Proposal; else row["needsAnswer"] = true;
                    if (q.Options.Count > 0 && q.Options.Count <= 40) row["options"] = q.Options;
                    return row;
                }).ToList(),
                ["proposed"] = proposed.ToJson(),
                ["notes"] = survey.Notes,
                ["more"] = "Nothing was imported. answers takes {\"key\": answer} or {\"key\": {\"of\": answer}}; assume=true agrees with everything proposed. Show the person what would be assumed first.",
            };
            if (problem != null) answer["problem"] = problem;
            return answer;
        }

        [CliCommand("simulean_download_roads", "Download the roads of an area as a map file beside the model, for simulean_import_roads. From the server a person turned on (the first, if several): until then it is " +
                                               "refused, and the answer lists the servers with the rules of their owners (a person turns one on in the editor; never do it for them). Without area it says how " +
                                               "the download is going. It sends the server the area and the classes of road, nothing of the model. The data have a licence: file, credit and " +
                                               "licence come in the answer, and the credit goes with whatever shows them.", Tags = new[] { "simulean" })]
        public static object DownloadRoads(
            [CliArg("area", "A point 'latitude,longitude', a map page's link, or corners 'west,south,east,north' (empty = the state of the download).")] string area = "",
            [CliArg("around", "Kilometres round the point, to each side.")] float around = 5,
            [CliArg("streets", "true: streets too (up to 2500 km²); false: main roads (up to 20000 km²).")] bool streets = false,
            [CliArg("tag", "The points to bring as places, 'shop' or 'amenity=hospital'.")] string tag = "",
            [CliArg("cancel", "true: stops the download.")] bool cancel = false,
            [CliArg("wait", "Seconds to wait for it, at most 55.")] int wait = 25)
            => AgentReply.Of(() =>
            {
                var job = RoadDownloads.Current;
                if (job != null && job.What != "roads") job = null;       // (of simulean_map_picture or simulean_map_buildings)
                if (cancel)
                {
                    if (job == null || job.State != "running") throw new ArgumentException("cancel: no download is going on.");
                    job.Stop.Cancel();
                }
                else if (!string.IsNullOrWhiteSpace(area))
                {
                    var all = RoadDownloads.Sources().FindAll(s => s.Kind != RoadSource.Way.Picture);
                    var on = all.FindAll(RoadDownloads.IsOn);
                    if (on.Count == 0)
                        throw new InvalidOperationException("No server is turned on, and only a person can: SimuLean window ▸ Build ▸ From a file ▸ Roads from a Map… ▸ Download an Area. They are: " + Told(all) +
                                                            " A map file the person has is imported without any of them.");
                    job = RoadDownloads.Start(on[0], new RoadRequest { Area = GeoArea.Parse(area, around), Streets = streets, PlaceTag = tag }, null, RoadImporter.SceneOf(UnityCompat.FindAny<UnityTransportNetwork>()));
                }
                if (job == null) return new { state = "none", servers = RoadDownloads.Sources().Where(s => s.Kind != RoadSource.Way.Picture).Select(s => new { name = s.Name, on = RoadDownloads.IsOn(s), rule = s.Rule, link = s.RuleLink }).ToList() };
                try { if (job.State == "running") job.Task.Wait(TimeSpan.FromSeconds(Math.Max(0, Math.Min(55, wait)))); }
                catch (AggregateException) { }      // (said by the state)
                RoadDownloads.Pump();
                var answer = new Dictionary<string, object> { ["state"] = job.State, ["server"] = job.Source, ["squareKm"] = Math.Round(job.SquareKm, 1), ["megabytes"] = Math.Round(job.Bytes / 1048576.0, 2) };
                if (job.Error != null) answer["error"] = job.Error;
                if (job.State == "done")
                {
                    var note = RoadDownloads.NoteOf(job.File);
                    answer["file"] = job.File; answer["roads"] = job.Roads; answer["places"] = job.Places;
                    answer["credit"] = note?.GetString("credit"); answer["licence"] = note?.GetString("licence");
                    answer["more"] = "simulean_import_roads file=" + job.File + " puts them in the scene. Write the credit in the model card.";
                }
                else if (job.State == "running") answer["more"] = "Call again without area for its state (cancel=true stops it).";
                return answer;
            });

        private static string Told(IEnumerable<RoadSource> servers)
            => string.Join(" ", servers.Select(s => $"[{s.Name}: {s.Rule}{(s.RuleLink.Length > 0 ? " " + s.RuleLink : "")}]"));

        [CliCommand("simulean_map_picture", "Lay the picture of a map (an aerial photo, a street map) under the roads simulean_import_roads made, in its place and at their scale, so the scene " +
                                            "is read as a map; only drawn, no result changes. One picture covers everything: on a large map, around= then lays sharper ones over it round the " +
                                            "places. From a server a person turned on (until then it is refused, with the servers and the rules of their " +
                                            "owners: never turn one on for them), or a picture file of theirs. A download goes on in the background: call again the same for its state. What was " +
                                            "downloaded before is laid at once, so changing between two is free. The pictures lie beside the model; name their credit where they are shown.", Tags = new[] { "simulean" })]
        public static object MapPictureUnder(
            [CliArg("picture", "A PNG or JPEG file of one's own, or part of the name of a server turned on, 'photo' or 'street' (empty = the first turned on).")] string picture = "",
            [CliArg("area", "The rectangle, 'west,south,east,north' in degrees: what the file covers (empty = its world file, .pgw or .jgw, says it), or what to ask for (empty = that of the roads).")] string area = "",
            [CliArg("around", "Over 0: finer pictures with so many kilometres round each place, over the map there is (at most 12; 1 km = 1 m a pixel).")] float around = 0,
            [CliArg("object", "The Transport Network with the roads (empty = the scene's).")] string @object = "",
            [CliArg("cancel", "true: stops the download.")] bool cancel = false,
            [CliArg("wait", "Seconds to wait for it, at most 55.")] int wait = 25)
            => AgentReply.Of(() =>
            {
                var job = JobOf("pictures", cancel, out bool running);
                if (!cancel)
                {
                    var network = NetworkOf(@object);
                    string p = (picture ?? "").Trim();
                    if (MapPictureFile(p))
                    {
                        if (running) throw new ArgumentException(Other(job));
                        if (around > 0) throw new ArgumentException("around: finer pictures come from a server; a file is laid as the map of the whole.");
                        return Laid(new List<FloorPlanUnderlay> { MapUnderRoads.PutFile(network, SimuLeanCommands.FullPath(p), area) });
                    }
                    var on = TurnedOn(s => s.Kind == RoadSource.Way.Picture, "pictures", "The Map under the Roads", "A picture file the person has is laid without any of them.");
                    var source = p.Length == 0 ? on[0] : on.Find(s => s.Name.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)
                                 ?? throw new ArgumentException($"picture: '{p}' is not a PNG or JPEG file nor part of the name of a server turned on ({string.Join("; ", on.Select(s => s.Name))}).");
                    if (around > 0 && !string.IsNullOrWhiteSpace(area)) throw new ArgumentException("area, around: the finer pictures go round the places; give one of the two.");
                    double km = Math.Round((double)around, 4);
                    GeoArea ask = around > 0 ? default : string.IsNullOrWhiteSpace(area) ? MapUnderRoads.AreaOf(network) : GeoArea.Parse(area, 0);
                    string what = around > 0 ? MapUnderRoads.Fine(MapUnderRoads.Squares(network, km)) : ask.ToString();
                    if (!Same(job, running, MapUnderRoads.Request(network, source, what)))
                    {
                        job = around > 0 ? MapUnderRoads.AskFine(network, source, km) : MapUnderRoads.Ask(network, source, ask);
                        if (job == null) return Laid(MapUnderRoads.All(network).FindAll(m => m.layer > 0 == around > 0));
                    }
                }
                return Waited(job, wait) ?? Laid(job.Laid);
            });

        [CliCommand("simulean_map_buildings", "Raise the buildings of a map as simple volumes round the places of the network simulean_import_roads made (or in an area), so the plants and shops " +
                                              "are seen where they are; only drawn, no result changes. From OpenStreetMap by a server a person turned on (refused until then: never turn one on " +
                                              "for them), or a file of theirs (outlines: GeoJSON, .osm). It looks first: when some buildings do not say their height, or there are very many, it " +
                                              "answers raised=false with questions and what is proposed; show them to the person and call again with answers, or assume=true when they agree. A " +
                                              "download goes on in the background: call again the same for its state. The server gets the area, or the points of the places and the distance.", Tags = new[] { "simulean" })]
        public static object MapBuildingsRaised(
            [CliArg("file", "A file of buildings: absolute, or relative to the project (empty = a server's).")] string file = "",
            [CliArg("area", "Where: a point 'latitude,longitude', a map page's link, or corners 'west,south,east,north' (empty = round each place; with a file, all of it).")] string area = "",
            [CliArg("around", "Kilometres round each place or the point (-1 = 0.3).")] float around = -1,
            [CliArg("answers", "As JSON: {\"height\":7,\"heights\":{\"industrial\":10}} in metres for those that do not say it, all or by kind; spread (0.25: each up to a quarter more or less, so a street is not all alike); heightProperty or floorsProperty, what the data call it.")] string answers = "",
            [CliArg("assume", "true: the person agrees with what an earlier call proposed.")] bool assume = false,
            [CliArg("object", "The Transport Network with the roads (empty = the scene's).")] string @object = "",
            [CliArg("cancel", "true: stops the download.")] bool cancel = false,
            [CliArg("wait", "Seconds to wait for it, at most 55.")] int wait = 25)
            => AgentReply.Of(() =>
            {
                var job = JobOf("buildings", cancel, out bool running);
                if (cancel) return Waited(job, wait) ?? new Dictionary<string, object> { ["state"] = "done", ["file"] = job.File };
                var network = NetworkOf(@object);
                double km = around < 0 ? 0.3 : Math.Round((double)around, 4);
                BuildingRequest where = null;
                string from = (file ?? "").Trim();
                if (from.Length > 0)
                {
                    from = SimuLeanCommands.FullPath(from);
                    if (!string.IsNullOrWhiteSpace(area) || around > 0) where = BuildingsOnMap.Request(network, area, km);
                }
                else
                {
                    where = BuildingsOnMap.Request(network, area, km);
                    from = running ? null : BuildingsOnMap.Had(network, where);
                    if (from == null)
                    {
                        if (!Same(job, running, where.Query()))
                            job = BuildingsOnMap.Ask(network, TurnedOn(s => s.Kind == RoadSource.Way.Overpass, "OpenStreetMap data", "The Buildings round the Places", "A file the person has is raised without any of them.")[0], where);
                        if (Waited(job, wait) is Dictionary<string, object> state) return state;
                        from = job.File;
                    }
                }

                if (!System.IO.File.Exists(from)) throw new ArgumentException($"file: '{from}' does not exist.");
                var said = BuildingsOnMap.Known(network, from, where).With(answers);
                var look = BuildingsOnMap.Look(from, said, where);
                string about = from + "|" + where?.Query() + "|" + look.Proposal + "|" + look.Buildings.Count;
                if (assume && about == proposed && look.Open) { said.Height = look.Proposal; look = BuildingsOnMap.Look(from, said, where); }
                bool many = look.Buildings.Count > BuildingsOnMap.Many && !(assume && about == proposed);
                if (look.Open || many)
                {
                    proposed = about;
                    var questions = new List<object>();
                    if (look.Open)
                        questions.Add(new Dictionary<string, object>
                        {
                            ["key"] = "height", ["question"] = $"{look.Unsaid.Values.Sum()} of {look.Buildings.Count} buildings do not say their height: what is it, in metres?", ["proposed"] = look.Proposal,
                            ["why"] = look.Said >= 10 ? $"the middle height of the {look.Said} that say it" : "two floors", ["buildingsOfEachKind"] = look.Unsaid, ["also"] = "spread: 0.25 in the answers makes each up to a quarter higher or lower",
                        });
                    if (look.Properties.Count > 0) questions.Add(new Dictionary<string, object> { ["key"] = "heightProperty", ["question"] = "None says its height by a usual name: is it one of these properties?", ["options"] = look.Properties });
                    if (many) questions.Add(new Dictionary<string, object> { ["key"] = "many", ["question"] = $"{look.Buildings.Count} buildings make a large file and a heavier scene: raise them all (assume=true), or fewer kilometres around?" });
                    return new Dictionary<string, object> { ["raised"] = false, ["file"] = from, ["questions"] = questions, ["more"] = "Nothing was raised. Show the person what is proposed; then call again the same with answers, or assume=true if they agree." };
                }
                string but = BuildingsOnMap.Raise(network, look, said, from, where);
                var there = BuildingsOnMap.Of(network);
                string shapes = BuildingsOnMap.AssetOf(there);
                var done = new Dictionary<string, object>
                {
                    ["raised"] = true, ["object"] = there.name, ["buildings"] = look.Buildings.Count, ["heightsAssumed"] = look.Buildings.Count(b => b.Assumed), ["answers"] = said.ToJson(), ["file"] = from,
                    ["shapes"] = shapes, ["credit"] = there.credit, ["licence"] = RoadDownloads.NoteOf(shapes)?.GetString("licence"), ["more"] = "Name the credit where the scene is shown, and in the model card.",
                };
                if (but.Length > 0) done["leftOut"] = but;
                return done;
            });

        // what was proposed of which file
        private static string proposed = "";

        // The download of one kind there is or was last; with cancel, stopped.
        private static RoadDownloads.Job JobOf(string what, bool cancel, out bool running)
        {
            var job = RoadDownloads.Current;
            if (job != null && job.What != what) job = null;
            running = job != null && job.State == "running";
            if (!cancel) return job;
            if (!running) throw new ArgumentException($"cancel: no {what} are being downloaded.");
            job.Stop.Cancel();
            return job;
        }

        private static string Other(RoadDownloads.Job job) => $"Something else is being downloaded, of {job.Source}: wait for it, or stop it with cancel=true.";

        // Whether the job is of this request, and its state is what to answer: it goes on, or it ended badly between two calls, which is told once
        // before asking the server again.
        private static bool Same(RoadDownloads.Job job, bool running, string request)
        {
            bool same = job != null && job.Request == request;
            if (running && !same) throw new ArgumentException(Other(job));
            return running || same && job.State != "done" && !job.Told;
        }

        // Waits for a job: null when it is done, else its state to answer.
        private static Dictionary<string, object> Waited(RoadDownloads.Job job, int wait)
        {
            try { job.Task.Wait(TimeSpan.FromSeconds(Math.Max(0, Math.Min(55, wait)))); }
            catch (AggregateException) { }      // (said by the state)
            RoadDownloads.Pump();
            if (job.State == "done") return null;
            job.Told = job.State != "running";
            var answer = new Dictionary<string, object> { ["state"] = job.State, ["server"] = job.Source, ["megabytes"] = Math.Round(job.Bytes / 1048576.0, 2) };
            if (job.Error != null) answer["error"] = job.Error;
            answer["more"] = job.State == "running" ? "Call again the same for its state (cancel=true stops it)." : "Calling again the same asks the server once more.";
            return answer;
        }

        private static UnityTransportNetwork NetworkOf(string name)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new ArgumentException("A map is laid in Edit mode: leave Play first.");
            return MapUnderRoads.Placed(string.IsNullOrWhiteSpace(name) ? UnityCompat.FindAny<UnityTransportNetwork>()
                : SimuLeanCommands.FindObject(name).GetComponent<UnityTransportNetwork>() ?? throw new ArgumentException($"'{name}' is not a Transport Network."));
        }

        private static List<RoadSource> TurnedOn(Predicate<RoadSource> kind, string what, string window, string without)
        {
            var all = RoadDownloads.Sources().FindAll(kind);
            var on = all.FindAll(RoadDownloads.IsOn);
            if (on.Count > 0) return on;
            throw new InvalidOperationException($"No server of {what} is turned on, and only a person can: SimuLean window ▸ Build ▸ From a file ▸ Roads from a Map… ▸ {window}. They are: {Told(all)} {without}");
        }

        private static bool MapPictureFile(string name)
            => new[] { ".png", ".jpg", ".jpeg" }.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));

        private static object Laid(List<FloorPlanUnderlay> maps)
        {
            string file = AssetDatabase.GetAssetPath(maps[0].texture);
            var note = RoadDownloads.NoteOf(file);
            var answer = new Dictionary<string, object>
            {
                ["state"] = "done", ["object"] = string.Join(";", maps.Select(m => m.name)), ["file"] = file, ["area"] = maps[0].covers, ["pixels"] = $"{maps[0].texture.width} x {maps[0].texture.height}",
                ["credit"] = maps[0].credit, ["licence"] = note?.GetString("licence"),
                ["more"] = $"simulean_set object='{maps[0].name}' key=opacity value=0.5 makes it paler. Name the credit where the scene is shown, and in the model card.",
            };
            if (maps.Count > 1) answer["pictures"] = maps.Count;
            return answer;
        }
    }
}
