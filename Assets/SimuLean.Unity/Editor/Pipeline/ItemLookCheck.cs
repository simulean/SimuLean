using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What the look of the items does to the model or loses on the way, for <c>simulean_validate</c>: a source whose item
    /// prefab draws nothing also gives its items no size, so the lanes after it count each with their default length; and a
    /// combiner that destroys its parts' visuals before a station that takes the parts out again. Both follow the way of the item
    /// itself over Next Elements: packed in another one it goes where that one goes, until a station takes it out. Also a reaction whose visual actions name a part or place its element's model does
    /// not have, or a target they do not use: they draw nothing. Read-only.
    /// </summary>
    internal static class ItemLookCheck
    {
        public static List<string> Warnings(GameObject root)
        {
            var warnings = new List<string>();
            foreach (var source in InScope<UnitySource>(root)) if (SizelessItems(source) is string s) warnings.Add(s);
            foreach (var combiner in InScope<UnityCombiner>(root)) if (LostParts(combiner) is string s) warnings.Add(s);
            foreach (var reaction in InScope<UnityReaction>(root))
                foreach (string s in reaction.UnresolvedNames().Concat(reaction.IgnoredTargets())) warnings.Add($"Reaction '{reaction.name}': {s}");
            return warnings;
        }

        private static IEnumerable<T> InScope<T>(GameObject root) where T : Component
            => UnityCompat.FindAll<T>()
                .Where(c => c != null && c.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(c)
                            && (root != null ? c.transform.IsChildOf(root.transform)
                                             : c.gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene()))
                .OrderBy(c => c.name, StringComparer.Ordinal);

        // the elements that an item leaving the start reaches over Next Elements, nearest first, and whether it arrives by itself or
        // packed in another item: a combiner packs what does not come by its main input, a station that takes contents out gives
        // them to its next elements and sends the empty container its own way
        private static List<(SElement at, bool packed)> After(SElement start)
        {
            var seen = new HashSet<(SElement, bool)>();
            var found = new List<(SElement at, bool packed)>();
            void Reach(SElement from, IEnumerable<SElement> to, bool packed)
            {
                foreach (var next in to ?? Enumerable.Empty<SElement>())
                {
                    if (next == null) continue;
                    var step = (next, packed || next is UnityCombiner c && c.ResolveInputSlots().FirstOrDefault() != from);
                    if (seen.Add(step)) found.Add(step);
                }
            }
            Reach(start, start.nextElements, false);
            for (int i = 0; i < found.Count; i++)
            {
                var (at, packed) = found[i];
                bool opens = Opens(at, out var empties);
                Reach(at, opens && !packed && empties != null ? new List<SElement> { empties } : at.nextElements, packed && !opens);
            }
            return found;
        }

        // whether the element takes the contents out of its items, and where the empty ones go (null: after the contents)
        private static bool Opens(SElement element, out SElement empties)
        {
            empties = element is UnitySeparator s ? s.emptiesDestination : (element as UnityLineSideUnpacker)?.emptiesDestination;
            return element is UnityLineSideUnpacker || element is UnitySeparator { mode: SeparatorMode.Unpack };
        }

        private static bool Sets(IEnumerable<string> records, string label)
            => records != null && records.Any(r => r != null && r.IndexOf('=') is int eq && eq > 0 && string.Equals(r.Substring(0, eq).Trim(), label, StringComparison.OrdinalIgnoreCase));

        private static string SizelessItems(UnitySource source)
        {
            if (source.itemPrefab == null || !source.sizeFromModel || ItemVisuals.ModelSize(source.itemPrefab) != null) return null;
            var after = After(source);
            var lane = after.Where(a => !a.packed).Select(a => a.at).OfType<UnityLengthLimitedQueue>().FirstOrDefault();
            if (lane == null || string.IsNullOrWhiteSpace(lane.lengthLabel)) return null;
            string label = lane.lengthLabel.Trim();
            if (Sets(source.createLabels, label) || after.Any(a => Sets(a.at.entryLabels, label) || Sets(a.at.exitLabels, label)) || Sets(source.exitLabels, label)) return null;
            if (source.UsesTable && Columns(source).Any(c => string.Equals(c?.Trim(), label, StringComparison.OrdinalIgnoreCase))) return null;
            return $"'{source.name}' makes items of '{source.itemPrefab.name}', which has no mesh and so gives them no size: " +
                   $"'{lane.name}' counts each as {lane.defaultItemLength.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} m (its defaultItemLength). " +
                   $"Give the items their size: createLabels with {label} = …, width = … and height = ….";
        }

        private static IEnumerable<string> Columns(UnitySource source)
            => (source.ReadsDataTable ? source.dataTable.Rows : source.TableForRun(out _))?.Keys ?? Enumerable.Empty<string>();

        private static string LostParts(UnityCombiner combiner)
        {
            bool lost = combiner.visualMode == UnityCombiner.VisualMode.MainOnly
                        || (combiner.visualMode == UnityCombiner.VisualMode.NewItem && combiner.combinedItemPrefab != null);
            if (!lost) return null;
            var opens = After(combiner).Where(a => !a.packed).Select(a => a.at).FirstOrDefault(e => Opens(e, out _));
            return opens == null ? null
                : $"'{combiner.name}' destroys the look of the parts it joins (visualMode = {combiner.visualMode}), and '{opens.name}' takes them out again: " +
                  "from there on they are drawn as nothing. Use visualMode = Attach (drawMainItem = false hides the main item).";
        }
    }
}
