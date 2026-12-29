namespace SimuLean.Unity
{
    /// <summary>
    /// A station that works on several items at once and knows whose each is: a person of its team stands at the staff place
    /// nearest the item they work on. Read only.
    /// </summary>
    public interface IServesByItem
    {
        /// <summary>How many items it works on at once.</summary>
        int ServiceSlots { get; }

        /// <summary>The item <paramref name="member"/> works on here (or comes to), or null.</summary>
        Item ItemServedBy(SimuLean.Resources.TaskExecutor member);
    }
}
