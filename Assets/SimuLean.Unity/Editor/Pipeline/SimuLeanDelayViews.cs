using System;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The Delay's derived views through the commands (<c>simulean_add_element itemView=</c>, <c>simulean_set key=itemView</c>
    /// and the <c>conveyor.*</c> fields): the view chosen and its path brought up to date at once. View settings only: never
    /// extracted, no catalog key.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        // a field of the Delay's derived views
        private static bool IsDelayViewField(string path)
        {
            string head = path.Split('.')[0].Split('[')[0];
            return head == nameof(UnityDelay.itemView) || head == nameof(UnityDelay.conveyor) || head == nameof(UnityDelay.separation);
        }

        // an itemView argument's value (checked before anything is placed)
        private static DelayItemView ParseItemView(string itemView)
        {
            if (!Enum.TryParse(itemView.Trim(), true, out DelayItemView kind) || !Enum.IsDefined(typeof(DelayItemView), kind))
                throw new ArgumentException($"itemView: '{itemView}' is not one of {string.Join(", ", Enum.GetNames(typeof(DelayItemView)))}.");
            return kind;
        }

        // simulean_add_element itemView=: the placed Delay drawn by that view (undone with the placement); a placed object that
        // is not a Delay is taken back (the command fails, nothing is left)
        private static void ApplyItemView(GameObject go, string itemView)
        {
            var kind = ParseItemView(itemView);
            var d = go.GetComponent<UnityDelay>();
            if (d == null)
            {
                string placed = go.name;
                Undo.DestroyObjectImmediate(go);
                throw new ArgumentException($"itemView chooses how a Delay draws its items: '{placed}' is not a Delay (nothing placed).");
            }
            Undo.RecordObject(d, "Item view " + kind);
            d.itemView = kind;
            EditorUtility.SetDirty(d);
            d.RefreshItemView(force: true);
        }

        // after simulean_set on a Delay's view field: the path at once
        private static void AfterDelayViewEdit(UnityDelay d, FieldEdit e)
        {
            d.RefreshItemView(force: true);
            if (d.itemView != DelayItemView.Layout) e.Rebuilt = "item view";
        }
    }
}
