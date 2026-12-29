using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The names a renaming changes and where a text follows them (<see cref="SimuLeanCommands.RenameInTexts"/>): the name that a
    /// function of an expression reads always does; any other mention only of a name that is surely the object's own — a part of a group
    /// that carries the group's name, in the group's own texts — since elsewhere it may be just a word.
    /// </summary>
    internal sealed class Renames
    {
        private readonly Dictionary<string, string> to;
        private readonly HashSet<(string function, string name)> readAs;
        private readonly HashSet<string> own;
        private readonly Regex any, ownInText;

        /// <param name="to">Each old name with its new one.</param>
        /// <param name="readAs">The functions that read each name (an element and a list may share one name); null = any.</param>
        /// <param name="own">The names followed wherever a text says them; null = none.</param>
        /// <param name="others">Longer names of other objects that hold one of <paramref name="own"/>: never taken for it.</param>
        public Renames(Dictionary<string, string> to, HashSet<(string function, string name)> readAs = null, IEnumerable<string> own = null, IEnumerable<string> others = null)
        {
            this.to = to;
            this.readAs = readAs;
            this.own = new HashSet<string>(own ?? new string[0], StringComparer.Ordinal);
            Fields = own != null;
            any = Words(to.Keys);
            // a path that holds the name is a file's or an object's place, not the name
            ownInText = Words(this.own.Concat(others ?? new string[0]), @"\w/\\");
        }

        public bool IsEmpty => to.Count == 0;

        /// <summary>Whether the fields that hold a part's own name (a team's, a list's, its members') take the new one here.</summary>
        public bool Fields { get; }

        public bool TryGet(string name, out string now) => to.TryGetValue(name, out now);

        public bool Follows(string function, string name) => own.Contains(name) || function != null && (readAs == null || readAs.Contains((function, name)));

        /// <summary>The names a text holds as words.</summary>
        public List<string> In(string text) => any == null ? new List<string>() : any.Matches(text).Cast<Match>().Select(m => m.Value).Distinct().ToList();

        /// <summary>The text with the names followed anywhere; <paramref name="names"/> gets the new ones.</summary>
        public string Rewrite(string text, List<string> names)
            => ownInText == null ? text : ownInText.Replace(text, m =>
            {
                if (!own.Contains(m.Value) || !to.TryGetValue(m.Value, out string now)) return m.Value;
                names.Add(now);
                return now;
            });

        /// <summary>Any of these names as a word, the longest first ("Desk 2" is no mention of "Desk"); null without names.</summary>
        internal static Regex Words(IEnumerable<string> names, string letters = @"\w")
        {
            var all = names.Where(n => !string.IsNullOrEmpty(n)).Distinct().OrderByDescending(n => n.Length).Select(Regex.Escape).ToList();
            return all.Count == 0 ? null : new Regex($"(?<![{letters}])(?:{string.Join("|", all)})(?![{letters}])");
        }
    }

    /// <summary>
    /// What gets another name when an object does: the object alone, or with it the parts that carry its name before their own
    /// ("L9" → "L9 Machine"), with the names kept in their fields, their members' and those an element's parts derive from it. The one
    /// renaming behind a preset placed with a name, <c>simulean_rename</c> and the copies of <c>simulean_repeat</c>.
    /// </summary>
    internal sealed class NamePlan
    {
        /// <summary>The objects that get another name.</summary>
        public readonly List<(GameObject go, string was, string now)> Objects = new List<(GameObject, string, string)>();

        /// <summary>The model's objects in the group that do not carry its name: they keep theirs.</summary>
        public readonly List<string> Kept = new List<string>();

        private readonly Dictionary<string, string> to = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> insideOnly = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> own = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<(string, string)> readAs = new HashSet<(string, string)>();

        /// <summary>Every old name with its new one.</summary>
        public IReadOnlyDictionary<string, string> Names => to;

        // the functions that read a part an element derives from its own name (a sorter's ring)
        private static readonly string[] PartFunctions = { "content", "free", "get", "stat", "param", "count", "eye" };

        /// <summary>A name that is the prefix, or the prefix and then something of its own ("L9 Machine", "L9_1"; not "L90").</summary>
        internal static bool Carries(string name, string prefix)
            => !string.IsNullOrEmpty(prefix) && name != null && name.StartsWith(prefix, StringComparison.Ordinal)
               && (name.Length == prefix.Length || !char.IsLetterOrDigit(name[prefix.Length]));

        /// <summary>The object alone: its parts keep their names.</summary>
        public static NamePlan One(GameObject go, string name)
        {
            var plan = new NamePlan();
            plan.Objects.Add((go, go.name, name));
            plan.Read(go);
            foreach (string was in plan.readAs.Select(r => r.Item2).Append(go.name).Distinct().Where(n => n != name).ToList()) plan.to[was] = name;
            return plan;
        }

        /// <summary>The object with the parts that carry one of <paramref name="carried"/> before their own name.</summary>
        /// <param name="rest">The name of a part that carries none of them; null = it keeps its own.</param>
        /// <param name="taken">The names of the rest of the scene, for a preset just placed: the number a part got because its name was
        /// one of them goes, since its new name is not.</param>
        public static NamePlan WithParts(GameObject root, IEnumerable<string> carried, string name, Func<string, string> rest = null, ICollection<string> taken = null)
        {
            var plan = new NamePlan();
            bool group = PresetGroups.IsGroup(root);
            var prefixes = carried.Where(p => !string.IsNullOrEmpty(p)).Distinct().OrderByDescending(p => p.Length).ToList();
            var parts = root.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject).Where(g => g != root && PresetGroups.IsNamed(g)).ToList();
            var held = new HashSet<string>(parts.Select(g => g.name), StringComparer.Ordinal);

            string Plain(string n)
            {
                if (taken == null) return n;
                var m = Regex.Match(n, @"^(.+?) (?:\d+|\(\d+\))$");
                return m.Success && !held.Contains(m.Groups[1].Value) && taken.Contains(m.Groups[1].Value) ? m.Groups[1].Value : n;
            }
            string Carried(string n) => prefixes.Where(p => Carries(n, p)).Select(p => name + n.Substring(p.Length)).FirstOrDefault();
            // a name that no part's has before it may be a plain word of the texts (a sign's "Sign", the 'A' of a label's values): only the
            // functions follow it there, unless a part of the group has exactly that name
            void Add(string was, string now, bool follows)
            {
                if (was == now) return;
                plan.to[was] = now;
                if (follows && (!prefixes.Contains(was) || group && held.Contains(was))) plan.own.Add(was);
            }
            void Take(GameObject go, string was, string now, bool follows)
            {
                plan.Objects.Add((go, was, now));
                plan.Read(go);
                Add(was, now, follows);
                foreach (string s in OwnNames(go).Where(s => s != was))
                {
                    string plain = Plain(s), by = Carries(s, was) ? now + s.Substring(was.Length) : Carried(plain);
                    string its = by ?? rest?.Invoke(plain);
                    if (its != null) Add(s, its, by != null && follows);
                }
            }

            Take(root, root.name, name, true);
            foreach (var go in parts)
            {
                string plain = Plain(go.name), by = Carried(plain), its = by;
                if (its == null && PresetGroups.IsOfModel(go)) its = rest?.Invoke(plain);
                if (its != null && plain != go.name && plan.Objects.Skip(1).Any(o => o.now == its && o.was != go.name)) its = by != null ? Carried(go.name) : rest(go.name);
                if (its != null && its != go.name) Take(go, go.name, its, by != null);
                else if (its == null && PresetGroups.IsOfModel(go)) plan.Kept.Add(go.name);
            }
            // the name the parts carried, where the object itself has another: only its own texts may mean it by that one
            foreach (string p in prefixes.Where(p => !plan.to.ContainsKey(p) && p != name))
            {
                plan.insideOnly[p] = name;
                if (!group && root.GetComponent<SElement>() != null) foreach (string f in PartFunctions) plan.readAs.Add((f, p));
            }
            return plan;
        }

        // the names kept in an object's fields and not in its GameObject
        private static IEnumerable<string> OwnNames(GameObject go)
        {
            var names = new List<string>();
            if (go.GetComponent<UnityResourceTeam>() is UnityResourceTeam team) { names.Add(team.teamName); names.AddRange(team.members.Where(m => m != null).Select(m => m.name)); }
            if (go.GetComponent<UnitySimList>() is UnitySimList list) names.Add(list.listName);
            if (go.GetComponent<UnityDataTable>() is UnityDataTable table) names.Add(table.tableName);
            if (go.GetComponent<UnityTransportNode>() is UnityTransportNode node) names.Add(node.nodeId);
            if (go.GetComponent<PresetGroup>() is PresetGroup mark) names.Add(mark.partsName);
            return names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct();
        }

        // the functions of an expression that name this object, each with the name it reads it by (a team, a list and a table
        // carry one of their own)
        private void Read(GameObject go)
        {
            var by = new Dictionary<string, string>(StringComparer.Ordinal);
            void Add(string name, params string[] functions) { foreach (string f in functions) by[f] = name; }
            if (go.GetComponent<UnityDataTable>() is UnityDataTable table) Add(table.TableName, "table", "cell", "rows", "sum");
            else Add(go.name, "param");
            if (go.GetComponent<UnitySimList>() is UnitySimList list) Add(list.ListName, "list", "count", "param");
            if (go.GetComponent<UnityResourceTeam>() is UnityResourceTeam team) Add(team.TeamName, "team", "param");
            if (go.GetComponent<SElement>() != null) Add(go.name, PartFunctions);
            foreach (var kv in by) readAs.Add((kv.Key, kv.Value));
        }

        /// <summary>Refuses the plan when an object that is not in it has one of its new names, or when two parts that had different names
        /// would end with one. The root and a part may share theirs (a put wall and its station), and so may parts that did before.</summary>
        public void EnsureFree()
        {
            foreach (var same in Objects.Skip(1).GroupBy(o => o.now))
            {
                var were = same.Select(o => o.was).Distinct().ToList();
                if (were.Count > 1)
                    throw new ArgumentException($"{string.Join(" and ", were.Select(w => $"'{w}'"))}, parts of '{Objects[0].was}', would all get the name '{same.Key}': elements, teams and lists are found " +
                                                "by name in studies and metrics, so each name is used once. Rename one of them first.");
            }
            var taken = SimuLeanCommands.NamesTaken(new HashSet<GameObject>(Objects.Select(o => o.go)));
            foreach (var (_, was, now) in Objects)
                if (taken.TryGetValue(now, out var other))
                    throw new ArgumentException($"'{now}', the new name of '{was}', is already the name of '{SimuLeanCommands.PathOf(other.transform)}': elements, teams and lists are found " +
                                                "by name in studies and metrics, so each name is used once. Choose another name for the group.");
        }

        /// <summary>Gives the objects their names (recorded under <paramref name="undo"/>; null = objects just made); the texts follow with
        /// <see cref="Inside"/> and <see cref="Outside"/>.</summary>
        public void Apply(string undo)
        {
            var derived = Objects.Where(o => o.go.GetComponent<SElement>() is ICompositeElement)
                                 .Select(o => (element: (ICompositeElement)o.go.GetComponent<SElement>(), was: o.was, names: ((ICompositeElement)o.go.GetComponent<SElement>()).PartNames().ToList())).ToList();
            foreach (var (go, _, now) in Objects)
            {
                if (undo != null) Undo.RegisterCompleteObjectUndo(go, undo);
                go.name = now;
                if (!(go.GetComponent<PresetGroup>() is PresetGroup mark)) continue;
                if (undo != null) Undo.RegisterCompleteObjectUndo(mark, undo);
                mark.partsName = go == Objects[0].go ? now : to.TryGetValue(mark.partsName ?? "", out string carried) ? carried : mark.partsName;
            }
            foreach (var (element, was, names) in derived) Derived(names, element, own.Contains(was));
        }

        /// <summary>The names of an element's parts, which changed with its own.</summary>
        public void Derived(List<string> were, ICompositeElement element, bool follows)
        {
            var now = element.PartNames().ToList();
            for (int k = 0; k < were.Count && were.Count == now.Count; k++)
            {
                if (were[k] == now[k]) continue;
                to[were[k]] = now[k];
                foreach (string f in PartFunctions) readAs.Add((f, were[k]));
                if (follows) own.Add(were[k]);
            }
        }

        /// <summary>For the texts of the object and its parts. <paramref name="sceneNames"/>: the names of the scene, so that a longer one is
        /// not taken for a part's; <paramref name="also"/>: what else gets another name with it (the other copies of a repeat).</summary>
        public Renames Inside(IEnumerable<string> sceneNames = null, IReadOnlyDictionary<string, string> also = null)
        {
            var all = new Dictionary<string, string>(to, StringComparer.Ordinal);
            if (also != null) foreach (var kv in also) if (!all.ContainsKey(kv.Key)) all[kv.Key] = kv.Value;
            foreach (var kv in insideOnly) all[kv.Key] = kv.Value;
            var words = Renames.Words(own);
            return new Renames(all, also != null ? null : readAs, own, words == null ? null : sceneNames?.Where(n => !all.ContainsKey(n) && words.IsMatch(n)));
        }

        /// <summary>For the texts of the rest of the scene: a name that another object there still has (<paramref name="taken"/>) is its.</summary>
        public Renames Outside(ICollection<string> taken = null)
            => new Renames(to.Where(kv => taken == null || !taken.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value), readAs);
    }

    /// <summary>The groups of parts that a preset placed (<see cref="PresetGroup"/>).</summary>
    internal static class PresetGroups
    {
        internal static bool IsGroup(GameObject go) => go != null && go.GetComponent<PresetGroup>() != null;

        /// <summary>An object of the model: what a study, an expression or a command finds by its name.</summary>
        internal static bool IsOfModel(GameObject go)
            => IsGroup(go) || go.GetComponents<MonoBehaviour>().Any(c => c is SElement || c is UnityResourceTeam || SimuLeanCommands.IsModelTool(c));

        /// <summary>An object of the model, or a sign, a floor zone… of the scene.</summary>
        internal static bool IsNamed(GameObject go)
            => IsOfModel(go) || go.GetComponents<MonoBehaviour>().Any(c => c != null && Attribute.IsDefined(c.GetType(), typeof(SimuLeanToolAttribute)));

        /// <summary>The names by which the rest of the scene knows a group's parts, those its elements derive from theirs included.</summary>
        internal static List<string> NamesOf(GameObject group)
        {
            var parts = group.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject).Where(g => g == group || IsOfModel(g)).ToList();
            return parts.Select(g => g.name)
                        .Concat(parts.Select(g => g.GetComponent<UnityResourceTeam>()).Where(t => t != null).Select(t => t.TeamName))
                        .Concat(parts.Select(g => g.GetComponent<UnitySimList>()).Where(l => l != null).Select(l => l.ListName))
                        .Concat(parts.Select(g => g.GetComponent<UnityDataTable>()).Where(t => t != null).Select(t => t.TableName))
                        .Concat(parts.SelectMany(g => g.GetComponent<SElement>() is ICompositeElement whole ? whole.PartNames() : new string[0]))
                        .Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
        }

        /// <summary>What to add to a refusal about a parent object that is no group: what it holds, and why it is not taken as one.</summary>
        internal static string WhyNot(GameObject go, string doThis)
        {
            var parts = SimuLeanCommands.PartsOf(go).Select(p => $"'{p.name}'").ToList();
            return parts.Count == 0 ? "" : $" It holds {string.Join(", ", parts.Take(8))}{(parts.Count > 8 ? $" and {parts.Count - 8} more" : "")}: {doThis}. A parent object is taken as one only when a preset " +
                                           "placed it as a group: one made to tidy the scene, or placed before groups were marked, is not.";
        }
    }
}
