using System.Collections.Generic;
using System.Linq;
using SimuLean.Unity.Naval;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor.Naval
{
    /// <summary>
    /// Makes the stations of a <see cref="UnityPanelLine"/> from its list: one Multi-Server each, with its place for the panel,
    /// its equipment and — when it is new, or its kind changes — the times and labels of its kind. A station that stays keeps
    /// what the user changed in it. Two stations are connected when they become neighbours and disconnected when they stop
    /// being so: a buffer the user puts between two neighbours stays. What came into the first station and left the last one
    /// follows the line's ends.
    /// </summary>
    public static class PanelLineBuilder
    {
        public const string EquipmentChild = "Equipment";
        public static readonly string PanelPlace = ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Work, 0);
        public static readonly string StaffPlace = ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, 0);

        /// <summary>The station properties the times read: the line writes the first two, the user the others.</summary>
        public const string Heads = "heads", Metres = "metres", Speed = "speed", Handling = "handling";

        [InitializeOnLoadMethod]
        private static void DrawAgainAfterUndo() => Undo.undoRedoPerformed += () =>
        {
            if (Application.isPlaying) return;
            foreach (var eq in UnityCompat.FindAll<PanelLineEquipment>(true))
            {
                if (eq.Stale) eq.Rebuild();
                eq.GetComponentInParent<SElementProperties>(true)?.Rebuild();   // its numbers are read through a cache
            }
            foreach (var berth in UnityCompat.FindAll<UnityBerth>(true)) if (berth.Stale) berth.Rebuild();
            foreach (var places in UnityCompat.FindAll<UnityBlockStation>(true)) if (places.Stale) places.Fit();
            foreach (var turner in UnityCompat.FindAll<UnityBlockTurner>(true)) if (turner.Stale) turner.Fit();
        };

        /// <summary>Makes the line again from its list (part of the caller's undo step).</summary>
        public static void Build(UnityPanelLine line)
        {
            if (line == null || Application.isPlaying) return;
            Undo.RecordObject(line, "Panel line");

            // a row copied in the inspector brings its original's element, and a row can be given any element: it gets one of its own
            var seen = new HashSet<SElement>();
            foreach (var s in line.stations)
                if (s.element != null && (!(s.element is UnityMultiServer) || !seen.Add(s.element) || s.element.transform.parent != line.transform)) s.element = null;

            float x = 0f;
            for (int i = 0; i < line.stations.Count; i++)
            {
                var s = line.stations[i];
                float length = line.LengthOf(s);
                x += i == 0 ? 0f : length / 2f;
                if (s.element == null) s.element = Create(line, s.kind);
                Fit(line, s, length, x);
                x += length / 2f;
            }

            var now = line.stations.Select(s => s.element).ToList();
            Reconnect(line.built, now);
            LabelThePanel(line, now);
            foreach (var old in Stations(line).Concat(line.built.Where(e => e != null && e.transform.parent == line.transform)).Distinct().Where(e => !now.Contains(e)).ToList()) Undo.DestroyObjectImmediate(old.gameObject);
            line.built = now;
            EditorUtility.SetDirty(line);
            EditorSceneManager.MarkSceneDirty(line.gameObject.scene);
        }

        /// <summary>The stations the line has in the scene, listed or not: its children with an equipment.</summary>
        public static IEnumerable<SElement> Stations(UnityPanelLine line)
        {
            foreach (Transform c in line.transform)
                if (c.Find(EquipmentChild)?.GetComponent<PanelLineEquipment>() != null && c.TryGetComponent(out SElement e)) yield return e;
        }

        // ------------------------------------------------------------------ one station

        public static string NameOf(PanelStationKind kind) => ObjectNames.NicifyVariableName(kind.ToString());

        private static SElement Create(UnityPanelLine line, PanelStationKind kind)
        {
            var go = new GameObject(FreeName(NameOf(kind)));
            go.transform.SetParent(line.transform, false);
            var server = LibraryPresets.AddElement<UnityMultiServer>(go);
            server.capacity = 1;
            Equip(go.transform, kind);
            Place(go.transform, PanelPlace);
            Place(go.transform, StaffPlace);
            go.AddComponent<SElementProperties>();
            Undo.RegisterCreatedObjectUndo(go, "Panel line station");
            ApplyKind(server, kind);
            return server;
        }

        private static PanelLineEquipment Equip(Transform station, PanelStationKind kind)
        {
            var go = new GameObject(EquipmentChild);
            go.transform.SetParent(station, false);
            var equipment = go.AddComponent<PanelLineEquipment>();
            equipment.kind = kind;
            return equipment;
        }

        private static void Place(Transform station, string name) => new GameObject(name).transform.SetParent(station, false);

        // a name no element of the scene has (elements are told apart by it in a model)
        private static string FreeName(string name)
        {
            var taken = new HashSet<string>(UnityCompat.FindAll<SElement>(true).Select(e => e.name));
            if (!taken.Contains(name)) return name;
            int n = 2;
            while (taken.Contains($"{name} {n}")) n++;
            return $"{name} {n}";
        }

        private static void Fit(UnityPanelLine line, PanelStation s, float length, float x)
        {
            var t = s.element.transform;
            Undo.RecordObject(t, "Panel line");
            t.localPosition = new Vector3(x, 0f, 0f);
            t.localRotation = Quaternion.identity;

            var eq = t.Find(EquipmentChild)?.GetComponent<PanelLineEquipment>();
            if (eq == null)   // deleted by the user: made again
            {
                eq = Equip(t, s.kind);
                Undo.RegisterCreatedObjectUndo(eq.gameObject, "Panel line equipment");
            }
            if (eq.kind != s.kind)
            {
                if (IsDefaultName(s.element.name, eq.kind))
                {
                    Undo.RecordObject(s.element.gameObject, "Panel line");
                    s.element.name = FreeName(NameOf(s.kind));
                }
                ApplyKind((UnityMultiServer)s.element, s.kind);
            }
            Undo.RecordObject(eq, "Panel line");
            eq.kind = s.kind;
            eq.panelWidth = line.panelWidth; eq.panelLength = line.panelLength; eq.stationLength = length;
            eq.portals = s.portals; eq.heads = s.heads;
            if (eq.Stale) eq.Rebuild();
            EditorUtility.SetDirty(eq);
            SetPlace(t, PanelPlace, new Vector3(0f, PanelLineEquipment.BedTop, 0f));
            SetPlace(t, StaffPlace, new Vector3(0f, 0f, -eq.Span / 2f - 1.5f));

            var p = s.element.GetComponent<SElementProperties>();
            if (p == null) p = Undo.AddComponent<SElementProperties>(s.element.gameObject);
            Undo.RecordObject(p, "Panel line");
            p.SetValue(Heads, WorkingHeads(s));
            p.SetValue(Metres, System.Math.Round(line.WorkMetres(s.kind), 1));
            EditorUtility.SetDirty(p);
        }

        private static void SetPlace(Transform station, string name, Vector3 at)
        {
            var place = station.Find(name);
            if (place == null || place.localPosition == at) return;
            Undo.RecordObject(place, "Panel line");
            place.localPosition = at;
        }

        private static bool IsDefaultName(string name, PanelStationKind kind)
        {
            string d = NameOf(kind);
            return name == d || (name.StartsWith(d + " ", System.StringComparison.Ordinal) && int.TryParse(name.Substring(d.Length + 1), out _));
        }

        /// <summary>The heads that share a station's metres: portals × heads; a mounting portal sets one stiffener at a time
        /// with all its cylinders, so only its portals count.</summary>
        public static int WorkingHeads(PanelStation s)
            => Mathf.Max(1, s.kind == PanelStationKind.StiffenerMounting ? s.portals : s.portals * s.heads);

        // the speed of a head (m/h) and the hours to bring the panel in, set it and let it go
        private static (double speed, double handling) FirstTimes(PanelStationKind kind)
        {
            switch (kind)
            {
                case PanelStationKind.PlateJoining: return (40, 0.5);
                case PanelStationKind.MarkingCutting: return (300, 0.25);
                case PanelStationKind.StiffenerMounting: return (120, 0.25);
                case PanelStationKind.StiffenerWelding: return (25, 0.25);
                case PanelStationKind.WebMounting: return (30, 0.5);
                default: return (0, 1);
            }
        }

        private static void ApplyKind(UnityMultiServer server, PanelStationKind kind)
        {
            Undo.RecordObject(server, "Panel line");
            string label = UnityPanelLine.WorkLabel(kind);
            server.delayStrategy.strategyType = RandomProcessType.Expression;
            server.delayStrategy.expression = label == null
                ? $"element.{Handling}"
                : $"(has({label}) ? {label} : element.{Metres}) / (element.{Speed} * element.{Heads}) + element.{Handling}";
            server.outputItemPrefab = kind == PanelStationKind.PlateJoining ? LibraryModels.Load(LibraryPresets.Items + "Panel.prefab") : null;
            SetLabel(server.exitLabels, "stage", kind == PanelStationKind.StiffenerMounting ? "'stiffened'"
                                                 : kind == PanelStationKind.WebMounting ? "'webbed'" : null);
            SetLabel(server.entryLabels, "stage", kind == PanelStationKind.PlateJoining ? "'plain'" : null);

            var p = server.GetComponent<SElementProperties>();
            Undo.RecordObject(p, "Panel line");
            var (speed, handling) = FirstTimes(kind);
            p.SetValue(Speed, speed);
            p.SetValue(Handling, handling);
            EditorUtility.SetDirty(p);
            EditorUtility.SetDirty(server);
        }

        // ------------------------------------------------------------------ the line's ends and connections

        // the first station gives the panel its size and kind when its item brings none (its look and the reports read them)
        private static void LabelThePanel(UnityPanelLine line, List<SElement> stations)
        {
            for (int i = 0; i < stations.Count; i++)
            {
                Undo.RecordObject(stations[i], "Panel line");
                bool first = i == 0;
                var labels = stations[i].entryLabels;
                SetDefault(labels, "kind", first ? "'flat'" : null);
                SetDefault(labels, "length", first ? Number(line.panelWidth) : null);
                SetDefault(labels, "breadth", first ? Number(line.panelLength) : null);
                EditorUtility.SetDirty(stations[i]);
            }
        }

        private static string Number(float v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        // a value for the items that bring none (null = no longer here); a record the user wrote for the label is left alone
        private static void SetDefault(List<string> records, string label, string value)
        {
            string own = $"{label} = has({label}) ? {label} : ";
            string there = records.Find(r => r != null && r.Split('=')[0].Trim() == label);
            if (there != null && !there.StartsWith(own, System.StringComparison.Ordinal)) return;
            SetLabel(records, label, value == null ? null : own.Substring(label.Length + 3) + value);
        }

        // the label's record replaced, added or (null) taken out
        private static void SetLabel(List<string> records, string label, string expression)
        {
            int at = records.FindIndex(r => r != null && r.Split('=')[0].Trim() == label);
            if (expression == null) { if (at >= 0) records.RemoveAt(at); return; }
            string record = $"{label} = {expression}";
            if (at >= 0) records[at] = record; else records.Add(record);
        }

        private static void Reconnect(List<SElement> before, List<SElement> now)
        {
            var was = before.Where(e => e != null).ToList();
            var line = new HashSet<SElement>(was.Concat(now));
            // what fed a station taken out feeds the next one that stays; what fed the line's start, its new start
            var instead = new Dictionary<SElement, SElement>();
            for (int i = 0; i < was.Count; i++)
                if (!now.Contains(was[i])) instead[was[i]] = was.Skip(i + 1).FirstOrDefault(now.Contains) ?? (i == 0 ? now.FirstOrDefault() : null);
            if (was.Count > 0 && now.Count > 0 && was[0] != now[0]) instead[was[0]] = now[0];
            if (instead.Count > 0)
                foreach (var from in UnityCompat.FindAll<SElement>(true).Where(e => !line.Contains(e) && e.nextElements != null && e.nextElements.Any(n => n != null && instead.ContainsKey(n))))
                {
                    Undo.RecordObject(from, "Panel line");
                    from.nextElements = from.nextElements.Select(n => n != null && instead.TryGetValue(n, out var other) ? other : n)
                                                         .Where(n => n != null).Distinct().ToList();
                    EditorUtility.SetDirty(from);
                }
            if (was.Count > 0 && now.Count > 0)
            {
                SElement end = was[was.Count - 1], newEnd = now[now.Count - 1];
                if (end != newEnd)
                    foreach (var to in end.nextElements.Where(e => e != null && !line.Contains(e)).ToList())
                    {
                        Undo.RecordObject(end, "Panel line");
                        end.nextElements.Remove(to);
                        Link(newEnd, to);
                    }
            }
            var pairs = new HashSet<(SElement, SElement)>(Pairs(now));
            foreach (var (a, b) in Pairs(was))
                if (!pairs.Contains((a, b)) && a.nextElements.Contains(b))
                {
                    Undo.RecordObject(a, "Panel line");
                    a.nextElements.Remove(b);
                    EditorUtility.SetDirty(a);
                }
            var old = new HashSet<(SElement, SElement)>(Pairs(was));
            foreach (var (a, b) in Pairs(now)) if (!old.Contains((a, b)) && !Joined(a, b)) Link(a, b);

            // two stations with an element of the user's between them (a buffer) are connected already
            bool Joined(SElement a, SElement b) => a.nextElements.Any(e => e != null && !line.Contains(e) && e.nextElements != null && e.nextElements.Contains(b));
        }

        private static IEnumerable<(SElement, SElement)> Pairs(List<SElement> l)
        {
            for (int i = 0; i + 1 < l.Count; i++) yield return (l[i], l[i + 1]);
        }

        private static void Link(SElement from, SElement to)
        {
            if (from.nextElements.Contains(to)) return;
            Undo.RecordObject(from, "Panel line");
            from.nextElements.Add(to);
            EditorUtility.SetDirty(from);
        }
    }

    /// <summary>The line's inspector: its fields, made again when a change is finished (not while a slider is dragged).</summary>
    [CustomEditor(typeof(UnityPanelLine))]
    internal sealed class UnityPanelLineEditor : UnityEditor.Editor
    {
        private bool stale;

        public override void OnInspectorGUI()
        {
            var line = (UnityPanelLine)target;
            EditorGUI.BeginChangeCheck();
            DrawDefaultInspector();
            if (EditorGUI.EndChangeCheck()) stale = true;
            EditorGUILayout.HelpBox($"{line.stations.Count} stations, {line.TotalLength:0.#} m. Each station is an element of its own: select it to " +
                                    "change its times, team or connections; they are kept when the line is made again.", MessageType.Info);
            bool now = GUILayout.Button("Rebuild");
            if ((stale && GUIUtility.hotControl == 0 && !EditorGUIUtility.editingTextField) || now)
            {
                stale = false;
                EditorApplication.delayCall += () => PanelLineBuilder.Build(line);
            }
        }
    }
}
