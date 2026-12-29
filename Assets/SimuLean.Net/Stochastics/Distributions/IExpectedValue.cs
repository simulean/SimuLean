namespace SimuLean
{
    /// <summary>
    /// A sampler that knows its expected value. Read by whoever plans ahead (a team's planner), never by the model's own
    /// draws: reading it takes nothing from the random stream.
    /// </summary>
    public interface IExpectedValue
    {
        /// <summary>The expected value; NaN when it has none (or none is known).</summary>
        double Mean { get; }
    }
}
