using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// <c>simulean_model section=layout</c>: the scene's layout as data (<see cref="LayoutCheck"/>). By default a summary
    /// line and the problems — what an agent decides from; the rows (name, type, where it stands, its footprint, its 3D
    /// model, its stage along the flow), the transport nodes and the decoration only when asked (<c>fields=</c>,
    /// <c>objects=</c>, <c>detail=full</c>). Metres to the centimetre, angles to 0.1°, defaults left out. Read-only.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        /// <summary>The problems a compact answer lists (the rest are counted: <c>problems=only</c> pages them all).</summary>
        internal const int LayoutProblemsShown = 30;

        /// <summary>The transport nodes a compact answer lists (as the network description caps its lists).</summary>
        internal const int LayoutNodesShown = 40;

        /// <summary>The row fields <c>fields=</c> chooses from (the name is always given; <c>all</c> = every one).</summary>
        internal static readonly string[] LayoutFields = { "type", "at", "y", "rotY", "footprint", "model", "stage", "members", "home", "lanes" };

        /// <summary>How to ask for the rows, said in the summary when they are not given.</summary>
        internal const string LayoutRowsHint = "rows: fields=at,footprint (or all), objects='A;B' or detail=full";

        /// <summary>The names of an <c>objects</c> argument 'A;B' (trimmed, empty ones left out).</summary>
        internal static List<string> NameList(string text)
            => (text ?? "").Split(';').Select(o => o.Trim()).Where(o => o.Length > 0).ToList();

        /// <summary>Why <c>section=layout</c> is refused in Play, and what to ask instead.</summary>
        internal const string PlayLayoutRefusal =
            "section=layout reads the layout as edited, and in Play the views add objects of their own that nothing marks as the " +
            "run's (the items, the member views, a milk run's tractors, fitted parts, carriers): they would read as decoration and " +
            "larger footprints. In Play, section=view answers what the run shows (what each element holds, " +
            "where each item and member stands, and their problems); for the layout stop Play (simulean_capture cancel=true for a " +
            "job's Play) and ask again.";

        internal static Dictionary<string, object> LayoutSection(GameObject root, string objects, string fields, string problems,
                                                                 float aisle, bool full)
        {
            // in Play the views add objects of their own that nothing marks as the run's — the items, the member views, a milk
            // run's tractors under its element, parts fitted to items, carriers —: read as the layout they would be decoration
            // and larger footprints, so the edited layout is read outside Play; what the run's views show is section=view
            if (Application.isPlaying)
                throw new InvalidOperationException(PlayLayoutRefusal);
            string mode = (problems ?? "").Trim().ToLowerInvariant();
            if (mode != "" && mode != "only" && mode != "none")
                throw new ArgumentException($"problems: '{problems}' is not only or none (empty = the problems, and the rows when asked).");
            if (aisle < 0f) throw new ArgumentException($"aisle: {aisle} — the narrowest clear gap in metres (0 = no gap check).");
            var wanted = (fields ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim()).Where(f => f.Length > 0).ToList();
            bool rowsAsked = wanted.Count > 0;
            if (wanted.Count == 1 && wanted[0].Equals("all", StringComparison.OrdinalIgnoreCase)) wanted.Clear();
            foreach (var f in wanted)
                if (!LayoutFields.Contains(f))
                    throw new ArgumentException($"fields: '{f}' is not a layout field ({string.Join(", ", LayoutFields)}, or all)." +
                                                SimuLean.Serialization.NameSuggestions.DidYouMean(f, LayoutFields));

            var layout = LayoutCheck.Of(root);
            var named = NameList(objects);
            HashSet<string> only = null;
            var byPath = new Dictionary<GameObject, string>();   // named by a path: that object, not the others of its name
            var byName = new HashSet<string>();
            var pieces = new List<LayoutCheck.Item>();           // the building kit's, which the layout's objects leave out
            if (named.Count > 0)
            {
                pieces = layout.BuildingPieces.Where(kv => kv.Key != null).Select(kv => PieceItem(kv.Key, kv.Value)).ToList();
                var names = new HashSet<string>(layout.Items.Concat(pieces).Select(i => i.Name));
                only = new HashSet<string>();
                foreach (var n in named)
                {
                    if (n == SimuLean.Optimization.ModelDescription.NetworkKey && !names.Contains(n))
                    {
                        // the transport network, as the other sections name it: its nodes
                        var nodes = layout.Of(LayoutCheck.ItemKind.Node).Select(i => i.Name).ToList();
                        if (nodes.Count == 0) throw new ArgumentException($"objects: '{layout.Scene.name}' has no transport network.");
                        only.UnionWith(nodes);
                        byName.UnionWith(nodes);
                        continue;
                    }
                    if (!names.Contains(n) && (n.Contains("/") || n.Contains("#")))
                    {
                        // a path, as the other commands take it (or name#2, one of several of a name)
                        var go = FindObject(n);
                        var item = layout.Items.Concat(pieces).FirstOrDefault(i => i.Object == go)
                                   ?? throw new ArgumentException($"objects: '{n}' is in the scene, but it is not an object of the layout of '{layout.Scene.name}' " +
                                                                  "(an element, a team, a node, a decoration…; a part of one goes with it: name that one).");
                        byPath[go] = item.Name;
                        only.Add(item.Name);
                        continue;
                    }
                    if (!names.Contains(n))
                        throw new ArgumentException($"objects: no object '{n}' in the layout of '{layout.Scene.name}'." +
                                                    SimuLean.Serialization.NameSuggestions.DidYouMean(n, names));
                    only.Add(n);
                    byName.Add(n);
                }
            }
            bool Asked(LayoutCheck.Item item) => byName.Contains(item.Name) || byPath.ContainsKey(item.Object);
            bool rows = mode != "only" && (rowsAsked || only != null || full || mode == "none");

            var found = LayoutCheck.Check(layout, aisle).Where(p => p.Names(only)).ToList();
            var answer = new Dictionary<string, object> { ["layout"] = Summary(layout, found, only) + (rows || mode == "only" ? "" : "; " + LayoutRowsHint) };
            if (mode != "none" && found.Count > 0)
            {
                bool all = mode == "only" || full || only != null;
                var shown = all ? found : found.Take(LayoutProblemsShown).ToList();
                var list = shown.Select(p => full
                    ? (object)new Dictionary<string, object>
                    {
                        ["kind"] = p.Kind.ToString(), ["severity"] = p.Severity.ToString().ToLowerInvariant(), ["text"] = p.Text,
                        ["objects"] = p.Objects.ToList(),
                    }
                    : p.Text).ToList();
                if (shown.Count < found.Count)
                    list.Add($"… {found.Count - shown.Count} more: problems=only lists them all.");
                answer["problems"] = list;
            }
            if (!rows) return answer;

            var objectRows = new List<object>();
            var nodeRows = new List<object>();
            var decor = new List<object>();
            foreach (var item in layout.Items)
            {
                if (only != null)
                {
                    if (Asked(item)) objectRows.Add(Row(item, wanted, full));
                    continue;
                }
                switch (item.Kind)
                {
                    case LayoutCheck.ItemKind.Node:
                        if (full) nodeRows.Add(Row(item, wanted, true));
                        else if (nodeRows.Count < LayoutNodesShown) nodeRows.Add($"{item.Name} {Xz(item.Position)}");
                        break;
                    case LayoutCheck.ItemKind.Decor:
                        if (full) decor.Add(Row(item, wanted, true));
                        break;
                    default:
                        objectRows.Add(Row(item, wanted, full));
                        break;
                }
            }
            foreach (var piece in pieces.Where(Asked))
            {
                var row = Row(piece, wanted, full);
                if (piece.Object.GetComponent<UnityModularWall>() is UnityModularWall wall && (wanted.Count == 0 || wanted.Contains("at"))) row["runs"] = WallRun(wall);
                objectRows.Add(row);
            }
            int nodeCount = layout.Of(LayoutCheck.ItemKind.Node).Count();
            if (only == null && !full && nodeCount > nodeRows.Count) nodeRows.Add($"… {nodeCount - nodeRows.Count} more: detail=full lists them.");
            answer["objects"] = objectRows;
            if (nodeRows.Count > 0) answer["nodes"] = nodeRows;
            if (decor.Count > 0) answer["decor"] = decor;
            return answer;
        }

        // "12 elements, 2 teams (5 members), …; the model spans 24 × 12 m (x 0..24, z -2..10), 3.2 m high; floor 60 × 40 m;
        // 3 problems (1 error, 2 warnings)"
        private static string Summary(LayoutCheck.Layout layout, List<LayoutCheck.Problem> found, ICollection<string> only)
        {
            var parts = new List<string>();
            void Count(int n, string one, string many, string extra = "") { if (n > 0) parts.Add($"{n} {(n == 1 ? one : many)}{extra}"); }
            var items = layout.Items;
            Count(items.Count(i => i.Kind == LayoutCheck.ItemKind.Element), "element", "elements");
            var teams = items.Where(i => i.Kind == LayoutCheck.ItemKind.Team).ToList();
            if (teams.Count > 0)
                parts.Add(ModelLayout.Content.TeamsText(teams.Count, teams.Sum(t => t.Object.GetComponent<UnityResourceTeam>()?.members?.Count ?? t.Members.Count),
                                                        teams.Sum(t => t.Members.Count)));
            foreach (var g in items.Where(i => i.Kind == LayoutCheck.ItemKind.Tool).GroupBy(i => i.Type))
                Count(g.Count(), Lower(g.Key), Lower(g.Key) + "s");
            Count(items.Count(i => i.Kind == LayoutCheck.ItemKind.Node), "transport node", "transport nodes");
            Count(items.Count(i => i.Kind == LayoutCheck.ItemKind.Decor), "decoration", "decorations");
            string text = parts.Count == 0 ? $"'{layout.Scene.name}' has no model object" : string.Join(", ", parts);

            var box = layout.ModelBounds;
            if (box != null)
            {
                var b = box.Value;
                text += $"; the model spans {M(b.size.x)} × {M(b.size.z)} m (x {M(b.min.x)}..{M(b.max.x)}, z {M(b.min.z)}..{M(b.max.z)}), {M(b.size.y)} m high";
            }
            if (layout.Floors.Count > 0)
            {
                var floor = layout.Floors.Aggregate((a, c) => { a.Encapsulate(c); return a; });
                text += $"; floor {M(floor.size.x)} × {M(floor.size.z)} m";
            }
            else text += "; no floor";
            if (layout.Building != null) text += $"; building {M(layout.Building.Value.size.x)} × {M(layout.Building.Value.size.z)} m";
            if (found.Count == 0) return text + (only != null ? "; no problems with them" : "; no problems");
            var bySeverity = new List<string>();
            int errors = found.Count(p => p.Severity == LayoutCheck.Severity.Error);
            int warnings = found.Count(p => p.Severity == LayoutCheck.Severity.Warning);
            int notes = found.Count(p => p.Severity == LayoutCheck.Severity.Info);
            if (errors > 0) bySeverity.Add($"{errors} {(errors == 1 ? "error" : "errors")}");
            if (warnings > 0) bySeverity.Add($"{warnings} {(warnings == 1 ? "warning" : "warnings")}");
            if (notes > 0) bySeverity.Add($"{notes} {(notes == 1 ? "note" : "notes")}");
            return text + $"; {found.Count} {(found.Count == 1 ? "problem" : "problems")} ({string.Join(", ", bySeverity)})";
        }

        // a wall or a column of the building kit as an object of the layout: its rows are given when it is named
        private static LayoutCheck.Item PieceItem(GameObject piece, Bounds box)
            => new LayoutCheck.Item
            {
                Object = piece, Name = piece.name, Kind = LayoutCheck.ItemKind.Decor,
                Type = piece.GetComponent<UnityModularWall>() != null ? "Wall" : "Column", Box = box, Plan = ModelLayout.FootprintOf(piece),
            };

        // one object: its name, then the fields asked for (all by default), defaults left out; the footprint in the object's
        // own frame (length along its X, depth along its Z, height), turned by its rotY
        private static Dictionary<string, object> Row(LayoutCheck.Item item, List<string> wanted, bool full)
        {
            var row = new Dictionary<string, object> { ["name"] = item.Name };
            bool Want(string f) => wanted.Count == 0 || wanted.Contains(f);
            var t = item.Object.transform;
            if (Want("type")) row["type"] = item.Type;
            if (Want("at")) row["at"] = new[] { R2(t.position.x), R2(t.position.z) };
            if (Want("y") && Mathf.Abs(t.position.y) >= 0.005f) row["y"] = R2(t.position.y);
            float rot = Mathf.DeltaAngle(0f, t.eulerAngles.y);
            if (Want("rotY") && Mathf.Abs(rot) >= 0.05f) row["rotY"] = (float)Math.Round(rot, 1);
            if (Want("footprint") && item.Plan != null)
            {
                var p = item.Plan.Value;
                row["footprint"] = new[] { R2(p.Half.x * 2f), R2(p.Half.y * 2f), R2(p.MaxY - p.MinY) };
            }
            if (Want("model") && item.Model != null && item.Model != item.Name) row["model"] = item.Model;
            if (Want("stage") && item.Stage >= 0) row["stage"] = item.Stage;
            var team = item.Object.GetComponent<UnityResourceTeam>();
            if (team != null)
            {
                if (Want("members")) row["members"] = team.members?.Count ?? 0;
                if (Want("home") && team.homeNode != null) row["home"] = team.homeNode.name;
            }
            var storage = item.Object.GetComponent<UnityStorageSystem>();
            if (storage != null && Want("lanes") && ((storage.lanes != null && storage.lanes.Count > 0)
                                                     || (storage.lanesParent != null ? storage.lanesParent : storage.transform).childCount > 0))
            {
                // where its lanes are: the first and last lane's place (all of them with detail=full)
                var lanes = storage.ResolveLanes();
                if (lanes.Count > 0)
                {
                    row["lanes"] = lanes.Count;
                    row["laneEnds"] = new[] { Xyz(lanes[0].Position), Xyz(lanes[lanes.Count - 1].Position) };
                    if (full) row["lanePlaces"] = lanes.Select(l => $"{l.LaneId} [{M(l.Position.x)}, {M(l.Position.y)}, {M(l.Position.z)}]").ToList();
                }
            }
            return row;
        }

        private static float R2(float v) => (float)Math.Round(v, 2);
        private static float[] Xyz(Vector3 v) => new[] { R2(v.x), R2(v.y), R2(v.z) };
        private static string Xz(Vector3 v) => $"[{M(v.x)}, {M(v.z)}]";
        private static string M(float v) => LayoutCheck.M(v);
        private static string Lower(string type) => type == "FloorZone" ? "floor zone" : type.ToLowerInvariant();
    }
}
