using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Unity;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Gis.Editor
{
    /// <summary>The servers of one kind in a window: each with its rule and a switch, the way to add one, and the one to ask.</summary>
    internal sealed class ServerList
    {
        private readonly RoadSource.Way[] kinds;
        private List<RoadSource> sources;
        private HashSet<string> on;
        private bool adding;
        private string newName = "", newUrl = "", chosen = "";
        private RoadSource.Way newKind;

        public ServerList(params RoadSource.Way[] kinds) { this.kinds = kinds; newKind = kinds[kinds.Length - 1]; }

        private void Refresh()
        {
            sources = RoadDownloads.Sources().Where(s => kinds.Contains(s.Kind)).ToList();
            on = new HashSet<string>(sources.Where(RoadDownloads.IsOn).Select(s => s.Name));
        }

        /// <summary>Draws them; <paramref name="wrong"/> gets why one could not be added (null: nothing to say).</summary>
        public void Draw(ref string wrong)
        {
            if (sources == null) Refresh();
            EditorGUILayout.LabelField("From where", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Nothing is asked until you turn a server on. Turning it on says that you read and accept the rule of its owner.", EditorStyles.wordWrappedMiniLabel);
            foreach (var s in sources)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool was = on.Contains(s.Name), now = EditorGUILayout.ToggleLeft(s.Name, was);
                    if (now != was) { RoadDownloads.SetOn(s, now); Refresh(); GUIUtility.ExitGUI(); }
                    if (s.RuleLink.Length > 0 && GUILayout.Button("Its Rule", GUILayout.Width(70))) Application.OpenURL(s.RuleLink);
                    if (RoadDownloads.IsOwn(s) && GUILayout.Button("Remove", GUILayout.Width(70))
                        && EditorUtility.DisplayDialog("SimuLean", $"Remove the server '{s.Name}' you added?", "Remove", "Cancel")) { RoadDownloads.Remove(s); Refresh(); GUIUtility.ExitGUI(); }
                }
                EditorGUILayout.LabelField(s.Rule, EditorStyles.wordWrappedMiniLabel);
            }
            adding = EditorGUILayout.Foldout(adding, "Add a Server", true);
            if (!adding) return;
            EditorGUI.indentLevel++;
            newName = EditorGUILayout.TextField("Name", newName);
            if (kinds.Length > 1)
            {
                int at = EditorGUILayout.Popup(new GUIContent("Kind", "Overpass: a server of OpenStreetMap data. GeoJson: an address that answers GeoJSON for a rectangle, as official services (OGC API Features) and those of a company do."),
                                               Array.IndexOf(kinds, newKind), kinds.Select(k => new GUIContent(k.ToString())).ToArray());
                newKind = kinds[at];
            }
            newUrl = EditorGUILayout.TextField(new GUIContent("Address", newKind == RoadSource.Way.Picture
                ? "With {west}, {south}, {east}, {north}, {width} and {height}, as https://maps.example.com/wms?service=WMS&version=1.3.0&request=GetMap&layers=photo&styles=&crs=CRS:84&bbox={west},{south},{east},{north}&width={width}&height={height}&format=image/jpeg"
                : "GeoJson: with {west}, {south}, {east} and {north} where the rectangle goes, as https://maps.example.com/items?f=json&bbox={west},{south},{east},{north}"), newUrl);
            if (GUILayout.Button("Add"))
                try
                {
                    bool osm = newKind == RoadSource.Way.Overpass;
                    RoadDownloads.Add(new RoadSource { Name = newName.Trim(), Url = newUrl.Trim(), Kind = newKind, Credit = osm ? RoadSource.OsmCredit : newName.Trim(), Licence = osm ? RoadSource.OsmLicence : "ask its owner" });
                    newName = newUrl = "";
                    adding = false;
                    wrong = null;
                    Refresh();
                }
                catch (FormatException e) { wrong = e.Message; }
            EditorGUI.indentLevel--;
        }

        /// <summary>The server to ask: the one turned on, or the one chosen of several; null: none is on.</summary>
        public RoadSource Chosen(string label)
        {
            var ready = sources.Where(s => on.Contains(s.Name)).ToList();
            if (ready.Count > 1)
            {
                int at = Math.Max(0, ready.FindIndex(s => s.Name == chosen));
                chosen = ready[EditorGUILayout.Popup(label, at, ready.Select(s => s.Name).ToArray())].Name;
            }
            return ready.Find(s => s.Name == chosen) ?? ready.FirstOrDefault();
        }
    }

    /// <summary>Puts the picture of a map under the roads of a network (<see cref="MapUnderRoads"/>): from a server, or a file of the person.</summary>
    public sealed class MapPictureWindow : EditorWindow
    {
        [SerializeField] private UnityTransportNetwork network;
        [SerializeField] private string rectangle = "";
        [SerializeField] private float around = 1;
        private readonly ServerList servers = new ServerList(RoadSource.Way.Picture);
        private string said = "";
        private MessageType kind;
        private Vector2 scroll;
        private RoadDownloads.Job shown;

        public static void Open(UnityTransportNetwork network)
        {
            var w = GetWindow<MapPictureWindow>(true, "The Map under the Roads");
            w.minSize = new Vector2(430, 420);
            w.network = network != null ? network : UnityCompat.FindAny<UnityTransportNetwork>();
        }

        private void OnInspectorUpdate()
        {
            if (shown == null) return;
            if (shown.State != "running")
            {
                bool done = shown.State == "done";
                said = done ? "Laid under the roads. Saved in " + shown.File : shown.State == "failed" ? shown.Error : "Stopped.";
                kind = done ? MessageType.Info : MessageType.Warning;
                shown.Told = true;
                shown = null;
            }
            Repaint();
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            network = (UnityTransportNetwork)EditorGUILayout.ObjectField(new GUIContent("Network", "The roads the map goes under: imported from a map, they say where it goes."), network, typeof(UnityTransportNetwork), true);
            var maps = MapUnderRoads.All(network);
            if (maps.Count > 0)
            {
                var map = maps[0];
                bool was = MapUnderRoads.Shown(map), now = EditorGUILayout.Toggle(new GUIContent("Show the Map", $"In the editor and at the start of a run; in Play the key {map.toggleKey} shows and hides it too."), was);
                if (now != was) maps.ForEach(m => MapUnderRoads.Show(m, now));
                EditorGUI.BeginChangeCheck();
                float opacity = EditorGUILayout.Slider(new GUIContent("Opacity", "Lower, the roads stand out more."), map.opacity, 0, 1);
                if (EditorGUI.EndChangeCheck()) foreach (var m in maps) { Undo.RecordObject(m, "Opacity of the map"); m.opacity = opacity; m.RefreshLook(); EditorUtility.SetDirty(m); }
                string credit = string.Join(", ", maps.Select(m => m.credit).Where(c => c.Length > 0).Distinct());
                if (credit.Length > 0) EditorGUILayout.LabelField("Name its source where you show it: " + credit, EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.Space();
            string wrong = "";
            servers.Draw(ref wrong);
            if (!string.IsNullOrEmpty(wrong)) { said = wrong; kind = MessageType.Error; } else if (wrong == null) said = "";
            var source = servers.Chosen("Map");
            var job = RoadDownloads.Current;
            if (job != null && job.State == "running")
            {
                EditorGUILayout.LabelField($"Downloading… {job.Bytes / 1048576.0:0.0} MB");
                if (GUILayout.Button("Stop", GUILayout.Height(28))) job.Stop.Cancel();
            }
            else
                using (new EditorGUI.DisabledScope(source == null || network == null || EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button(source == null ? "Turn On a Server First" : "Put It under the Roads", GUILayout.Height(28)))
                        Try(() =>
                        {
                            shown = MapUnderRoads.Ask(network, source, MapUnderRoads.AreaOf(network));
                            return shown == null ? "Laid under the roads: it was downloaded before." : "";
                        });
            if (job == null || job.State != "running")
                using (new EditorGUILayout.HorizontalScope())
                using (new EditorGUI.DisabledScope(source == null || network == null || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button(new GUIContent("Finer round Each Place", "One picture covers everything, so the larger the map the less it shows. This lays sharper ones over it, only round the places.")))
                        Try(() =>
                        {
                            shown = MapUnderRoads.AskFine(network, source, around);
                            return shown == null ? "Laid round the places: they were downloaded before." : "";
                        });
                    around = EditorGUILayout.FloatField(around, GUILayout.Width(50));
                    EditorGUILayout.LabelField("km", GUILayout.Width(25));
                }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Or a picture of yours", EditorStyles.boldLabel);
            rectangle = EditorGUILayout.TextField(new GUIContent("Its Rectangle", "west,south,east,north in degrees. Empty when a world file (.pgw, .jgw) lies beside the picture: a GIS program writes it with the picture."), rectangle);
            using (new EditorGUI.DisabledScope(network == null || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button(new GUIContent("Choose a Picture…", "A PNG or JPEG in EPSG:4326 (longitude and latitude), north up.")))
                {
                    string f = EditorUtility.OpenFilePanelWithFilters("The picture of a map", "", new[] { "Pictures", "png,jpg,jpeg" });
                    if (!string.IsNullOrEmpty(f)) Try(() => { MapUnderRoads.PutFile(network, f, rectangle); return "Laid under the roads."; });
                    GUIUtility.ExitGUI();
                }
            if (said.Length > 0) EditorGUILayout.HelpBox(said, kind);
            EditorGUILayout.EndScrollView();
        }

        private void Try(Func<string> act)
        {
            try { said = act(); kind = MessageType.Info; }
            catch (Exception e) when (e is FormatException || e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) { said = e.Message; kind = MessageType.Error; }
        }
    }
}
