using System.Collections.Generic;
using SimuLean.Unity;

namespace SimuLean.Serialization
{
    /// <summary>Extraction (Unity scene → <see cref="ElementConfig"/>) for <c>UnityTransfer</c>; the headless build side is
    /// <c>TransferHandler</c> in the engine. The legs and headings come from the module and its ports, never hand-set: the
    /// outputs in connection order (<c>nextElements</c>), the inputs in the order of the input ports, written with the feeders'
    /// ids (<c>inputs</c>) once every element has its id, so the build follows that order and not the connections'.</summary>
    internal sealed class UnityTransferExtractor : ElementExtractorBase, IElementReferenceExtractor
    {
        public override string TypeName => "Transfer";

        public override void ExtractParameters(SElement element, ElementConfig config)
        {
            if (!(element is UnityTransfer t)) return;
            config.Set("speed", (double)t.speed);
            config.Set("liftAngle", (double)t.liftAngle);
            if (t.liftTime != null) ExtractorHelpers.ExtractRandomProcessConfig(t.liftTime, config, "liftTime");
            var outs = t.OutputPorts();
            SetNumbers(config, "outputLegs", Legs(t, outs));
            SetNumbers(config, "outputHeadings", Headings(outs));
            // the listed input ports; rewritten with every feeder once the ids are known (ExtractReferences)
            var listed = new List<TransferPort>();
            if (t.ports != null) foreach (var p in t.ports) if (p != null && !p.output && p.element != null) listed.Add(p);
            SetNumbers(config, "inputLegs", Legs(t, listed));
            SetNumbers(config, "inputHeadings", Headings(listed));
        }

        // a module with no ports on a side writes nothing for it: absent is the engine's default, and an empty list would be
        // a key with no number to offer a study
        private static void SetNumbers(ElementConfig config, string key, double[] values)
        {
            if (values.Length > 0) config.Set(key, values);
            else if (config.Has(key)) config.Remove(key);
        }

        public void ExtractReferences(SElement element, ElementConfig config, IReadOnlyDictionary<SElement, string> ids)
        {
            if (!(element is UnityTransfer t) || config == null) return;
            var feeders = new List<SElement>();
            foreach (var kv in ids)
                if (kv.Key != null && kv.Key != t && kv.Key.nextElements != null && kv.Key.nextElements.Contains(t)) feeders.Add(kv.Key);
            var ins = t.InputPorts(feeders);
            var order = new List<string>();
            foreach (var p in ins) order.Add(ids.TryGetValue(p.element, out string id) ? id : "");
            config.Set("inputs", order);
            SetNumbers(config, "inputLegs", Legs(t, ins));
            SetNumbers(config, "inputHeadings", Headings(ins));
        }

        private static double[] Legs(UnityTransfer t, List<TransferPort> ports)
        {
            var a = new double[ports.Count];
            for (int i = 0; i < a.Length; i++) a[i] = System.Math.Round(t.Leg(ports[i].heading), 4);
            return a;
        }

        private static double[] Headings(List<TransferPort> ports)
        {
            var a = new double[ports.Count];
            for (int i = 0; i < a.Length; i++) a[i] = System.Math.Round(ports[i].heading, 3);
            return a;
        }
    }
}
