using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Unity-serializable configuration for InputStrategy.
    /// Can be embedded in any Unity element component that needs item validation.
    /// </summary>
    [Serializable]
    public class InputStrategyConfig
    {
        [Tooltip("Type of input validation strategy")]
        public InputStrategyType strategyType = InputStrategyType.Default;

        // ── Single Label Strategy ──────────────────────────────────────────
        [Tooltip("For SingleLabel: Label name to validate")]
        public string singleLabelName = "";

        [Tooltip("For SingleLabel: Required value (leave empty to update from main item)")]
        public string singleLabelValue = "";

        // ── Multi Label Strategy ───────────────────────────────────────────
        [Tooltip("For MultiLabel: label / value records; admitted when ANY matches (a value that reads as a number matches a numeric label)")]
        public List<LabelValuePair> multiLabelPairs = new List<LabelValuePair>();

        [Tooltip("For Condition: admits the item when this expression holds, e.g. item.color == 'red' && item.weight <= element.maxWeight")]
        [SimuLean.Unity.SimuLeanExpression("admission")]
        public string condition = "";

        // ── Merge priority (any rule) ──────────────────────────────────────
        [Tooltip("Merge priority: the elements feeding this one that are offered a freed place first, highest first (e.g. the " +
                 "main line before a side spur). The others come after them, in turn. Empty = no priority. The admission " +
                 "rule above still decides on every item.")]
        public List<SElement> priority = new List<SElement>();

        [Tooltip("Merge priority: after this many items in a row from the inputs ahead while one behind them waits, the " +
                 "waiting one takes the next place (1 = alternate when both wait). 0 = strict priority (it may starve).")]
        [Min(0)] public int priorityLimit = 0;

        /// <summary>
        /// Validates the configuration and returns an error message if invalid.
        /// </summary>
        public bool ValidateConfiguration(out string errorMessage)
        {
            errorMessage = null;

            switch (strategyType)
            {
                case InputStrategyType.SingleLabel:
                    if (string.IsNullOrEmpty(singleLabelName))
                    {
                        errorMessage = "SingleLabel strategy requires a label name";
                        return false;
                    }
                    break;

                case InputStrategyType.MultiLabel:
                    if (multiLabelPairs == null || multiLabelPairs.Count == 0)
                    {
                        errorMessage = "MultiLabel strategy requires at least one label-value pair";
                        return false;
                    }
                    break;
            }

            return true;
        }
    }

    /// <summary>A label and the value an item must have for it (a MultiLabel admission's record).</summary>
    [Serializable]
    public class LabelValuePair
    {
        [Tooltip("The item's label")] public string label = "";
        [Tooltip("The value: a number matches a numeric label, else a text label")] public string value = "";
    }

    /// <summary>
    /// Types of input validation strategies available.
    /// </summary>
    public enum InputStrategyType
    {
        /// <summary>Accepts all items (no filtering)</summary>
        Default,
        /// <summary>Validates based on a single label value</summary>
        SingleLabel,
        /// <summary>Validates based on multiple label-value pairs (OR logic)</summary>
        MultiLabel,
        /// <summary>Admits when an expression over the item and the element holds</summary>
        Condition
    }
}
