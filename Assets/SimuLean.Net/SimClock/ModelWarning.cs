using System.Runtime.CompilerServices;

namespace SimuLean
{
    /// <summary>
    /// A warning of a model (<see cref="SimContext.Warn"/>): told once, at its first case, and counted from then on, so that
    /// one item in ten thousand is not read as four thousand. What gives it says what is counted: the items it happened to
    /// (<see cref="CountItem"/>) or the values drawn (<see cref="Count"/>).
    /// </summary>
    public sealed class ModelWarning
    {
        private ConditionalWeakTable<Item, object> items;   // by object: two sources may number their items alike
        private int times;

        public ModelWarning(string text) { Text = text ?? ""; }

        public string Text { get; }

        /// <summary>How often it happened since the run began, the warm-up included; 0 = not counted (it is about the model as
        /// built, or about a state that lasts).</summary>
        public int Times => times;

        /// <summary>One more case.</summary>
        public void Count() { if (times < int.MaxValue) times++; }

        /// <summary>One more item, unless it was counted already: an item that waits is looked at many times. Nothing for null.</summary>
        public void CountItem(Item item)
        {
            if (item == null) return;
            if (items == null) items = new ConditionalWeakTable<Item, object>();
            if (items.TryGetValue(item, out _)) return;
            items.Add(item, this);
            Count();
        }
    }
}
