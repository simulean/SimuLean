using SimuLean.Unity;

namespace SimuLean.Serialization
{
    /// <summary>Extraction (Unity scene → <see cref="ElementConfig"/>) for <c>UnityDelay</c>; the headless build side is
    /// <c>DelayHandler</c> in the engine.</summary>
    internal sealed class UnityDelayExtractor : ElementExtractorBase
    {
        public override string TypeName => "Delay";

        public override void ExtractParameters(SElement element, ElementConfig config)
        {
            if (!(element is UnityDelay delay)) return;
            config.Set("capacity", delay.capacity);   // also at its default (0 = no limit): a study can vary it from there
            if (delay.delayStrategy != null)
                ExtractorHelpers.ExtractRandomProcessConfig(delay.delayStrategy, config, "delayStrategy");
        }
    }
}
