namespace SimuLean
{
    /// <summary>
    /// An element that carries continuous material (an engine module's flow element: a tank, a continuous unit). Material
    /// moves at rates held constant between events, so a model may be busy with no event pending: the run monitor reads
    /// this to tell that activity from an empty or stalled model (<see cref="Serialization.RunMonitor"/>). Read-only.
    /// </summary>
    public interface IContinuousActivity
    {
        /// <summary>Material moves through it now (a rate above zero).</summary>
        bool IsFlowing { get; }

        /// <summary>It holds material (a tank's level, a unit's hold-up): the model is not empty.</summary>
        bool HoldsMaterial { get; }
    }
}
