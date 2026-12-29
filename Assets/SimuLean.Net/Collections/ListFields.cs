using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Expressions;

namespace SimuLean.Collections
{
    /// <summary>
    /// The field names list queries and order keys read, per kind of entry, and the build-time
    /// check of a query: a bare field the entries cannot have, or a root they do not serve, fails the build with a "did you
    /// mean". One name per value, as in expressions: <c>item.x</c> is the entry's item (its labels and built-ins
    /// <c>type</c>, <c>priority</c>, <c>id</c>, <c>age</c>, <c>created</c>), <c>origin.x</c> the element it comes from (its
    /// properties and built-ins <c>name</c>, <c>state</c>, <c>content</c>, <c>free</c>), <c>destination.x</c> where a carrier
    /// goes. A bare name is the entry's own field. In a list of items it may also be one of the item's labels (set during
    /// the run), so it is not checked there; a missing one warns once at run time.
    /// </summary>
    public static class ListFields
    {
        /// <summary>A team's request: the fields of <see cref="SimuLean.Resources.ResourceRequest"/>; <c>origin.x</c> = the
        /// requesting element, <c>item.x</c> = the load it is for, <c>destination.x</c> = where that load goes.</summary>
        public static readonly IReadOnlyList<string> Request = new[] { "priority", "turn", "age", "requestTime", "count", "oldestItemTime", "dueTime", "distance", "location", "taskType", "skill" };
        /// <summary>A team's member (<see cref="SimuLean.Resources.Resource"/>): these, and its properties by name.</summary>
        public static readonly IReadOnlyList<string> Member = new[] { "idleTime", "utilization", "tasks", "capacity", "distance", "name", "location" };
        /// <summary>The roots each kind serves.</summary>
        public static readonly IReadOnlyList<string> ListRoots = new[] { "item", "origin" };
        public static readonly IReadOnlyList<string> RequestRoots = new[] { "origin", "item", "destination", "lane" };
        public static readonly IReadOnlyList<string> MemberRoots = new string[0];

        private static void CheckFormula(string formula, string text, List<string> known, ExpressionContext context, string where)
        {
            Expression ex;
            try { ex = Expression.Parse(formula, context); }
            catch (FormatException e) { throw new FormatException($"{where}: '{formula}' in '{text}': {e.Message}", e); }
            foreach (string r in ex.References)
            {
                string name = r.StartsWith("entry.", StringComparison.Ordinal) ? r.Substring(6) : r;
                if (name.IndexOf('.') > 0 || known.Contains(name)) continue;
                throw new FormatException($"{where}: unknown field '{name}' in '{formula}'." + SimuLean.Serialization.NameSuggestions.DidYouMean(name, known) +
                                          $" Fields: {string.Join(", ", known)}.");
            }
        }

        /// <summary>
        /// Checks the fields of <paramref name="query"/> (written as <paramref name="text"/> in <paramref name="where"/>):
        /// a root not in <paramref name="roots"/>, or — unless <paramref name="bareIsDynamic"/> — a bare name not in
        /// <paramref name="known"/>, throws <see cref="FormatException"/>. An order key may be a formula in
        /// <paramref name="formulas"/> (null = field names only), whose bare names are the same fields.
        /// </summary>
        public static void Check(ListQuerySpec query, string text, IEnumerable<string> known, IReadOnlyList<string> roots,
                                 bool bareIsDynamic, string where, ExpressionContext formulas = null)
        {
            if (query == null) return;
            var names = new List<string>();
            foreach (var c in query.conditions ?? new List<ListCondition>()) if (c != null && !string.IsNullOrEmpty(c.field)) names.Add(c.field);
            foreach (var k in query.OrderKeys()) names.Add(k.Key);
            var knownList = known?.ToList() ?? new List<string>();
            foreach (string f in names)
            {
                // a key / condition written as an expression: a list of items evaluates it over the entry (checked when
                // parsed and at build, as any expression), and so does a team over its request; members have no scope
                if (ListQuerySpec.IsExpression(f))
                {
                    if (bareIsDynamic) continue;
                    if (formulas != null && query.OrderKeys().Any(k => k.Key == f)) { CheckFormula(f, text, knownList, formulas, where); continue; }
                    throw new FormatException($"{where}: '{f}' in '{text}' is an expression; here order keys and conditions are field names " +
                                              "(expressions in a list of items only)." + (knownList.Count > 0 ? $" Fields: {string.Join(", ", knownList)}." : "") +
                                              (f.Contains("||") ? " Conditions separated by ';' must all hold; for either of two kinds, give the " +
                                                                  "entries that may serve a property that marks them (e.g. pool_c = 1) and ask for it." : ""));
                }
                int dot = f.IndexOf('.');
                if (dot > 0)
                {
                    string root = f.Substring(0, dot);
                    if (!roots.Contains(root))
                        throw new FormatException($"{where}: '{f}' in '{text}': '{root}.' is not a root of these entries" +
                                                  (roots.Count > 0 ? $" (roots: {string.Join(", ", roots)})." : " (they have no roots: use their fields)."));
                    continue;
                }
                if (bareIsDynamic || knownList.Contains(f)) continue;
                throw new FormatException($"{where}: unknown field '{f}' in '{text}'." +
                                          SimuLean.Serialization.NameSuggestions.DidYouMean(f, knownList) +
                                          $" Fields: {string.Join(", ", knownList)}" + (roots.Count > 0 ? $"; roots: {string.Join(", ", roots.Select(r => r + ".x"))}." : "."));
            }
        }
    }
}
