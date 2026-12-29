using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Statistics;

namespace SimuLean.Collections
{
    /// <summary>Statistics of a monitored list field: its values when entries are pushed and when pulled.</summary>
    public sealed class ListFieldStats
    {
        public string Field { get; internal set; }
        public StatTally AtPush { get; } = new StatTally();
        public StatTally AtPull { get; } = new StatTally();
        /// <summary>Entries pushed with a text in the field, which has no average: how many, and the first text.</summary>
        internal int TextsLeftOut { get; private set; }
        internal string FirstText { get; private set; }
        internal void LeaveOut(string text) { if (TextsLeftOut++ == 0) FirstText = text; }

        internal void Reset() { AtPush.Reset(); AtPull.Reset(); TextsLeftOut = 0; FirstText = null; }
    }
}
