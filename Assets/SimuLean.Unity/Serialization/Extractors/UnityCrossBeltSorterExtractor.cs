using System.Collections.Generic;
using System.Globalization;
using SimuLean.Intralogistics;
using SimuLean.Unity;

namespace SimuLean.Serialization
{
    /// <summary>The extractors of the Intralogistics pack's own wrappers (the engine side: <c>IntralogisticsModule</c>).</summary>
    public sealed class IntralogisticsExtractorModule : ExtractorModule
    {
        /// <inheritdoc/>
        public override IEnumerable<IElementExtractor> Extractors() { yield return new UnityCrossBeltSorterExtractor(); }
    }

    /// <summary>Extraction of <c>UnityCrossBeltSorter</c>; build: <c>CrossBeltSorterHandler</c> in the engine. The Next Element
    /// <c>k</c> → a <c>PortOutput</c> connection from chute <c>k</c> (1, 2…), the reject destination → one from <c>reject</c>.</summary>
    internal sealed class UnityCrossBeltSorterExtractor : ElementExtractorBase
    {
        public override string TypeName => "CrossBeltSorter";

        public override void ExtractParameters(SElement element, ElementConfig config)
        {
            if (element is UnityCrossBeltSorter s) s.Fill(config.SettingsAs<CrossBeltSorterSettings>());
        }

        public override void ExtractConnections(SElement element, string elementId, List<ConnectionConfig> connections,
                                                Dictionary<SElement, string> ids)
        {
            if (!(element is UnityCrossBeltSorter s)) return;
            void Port(SElement next, string port)
            {
                if (next != null && ids.TryGetValue(next, out string to)) connections.Add(new ConnectionConfig(elementId, to, "PortOutput") { Port = port });
            }
            if (s.PushList == null && s.nextElements != null)
                for (int k = 0; k < s.nextElements.Count; k++) Port(s.nextElements[k], (k + 1).ToString(CultureInfo.InvariantCulture));
            Port(s.rejectTo, "reject");
        }
    }
}
