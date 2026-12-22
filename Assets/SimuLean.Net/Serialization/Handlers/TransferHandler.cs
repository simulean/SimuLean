using System;
using System.Collections.Generic;

namespace SimuLean.Serialization
{
    /// <summary>Headless build of a <see cref="Transfer"/>: speed, lift time (its own stream <c>name/lift</c>) and angle, the
    /// legs and headings of its inputs and outputs, the admission. Its inputs and outputs must be plain connections: the time
    /// of an item depends on the input it came by, which a carried, walking or list input does not name.</summary>
    internal sealed class TransferHandler : ElementHandlerBase
    {
        public override string TypeName => "Transfer";

        public override Element Build(ElementConfig config, SimClock clock, IVElement vElement)
        {
            var s = config.SettingsAs<TransferSettings>();
            if (!(s.Speed > 0)) throw new FormatException($"Transfer '{config.Name}': speed is {s.Speed}; it must be > 0.");
            if (!(s.LiftAngle >= 0)) throw new FormatException($"Transfer '{config.Name}': liftAngle is {s.LiftAngle}; it must be ≥ 0 degrees.");
            IRandomSampler lift = s.LiftTime == null ? null : ElementBuildHelpers.SamplerOf(s.LiftTime, clock, config.Name, "lift", "liftTime");
            try
            {
                return new Transfer(config.Name, clock, s.Speed, lift, s.LiftAngle, s.InputLegs, s.OutputLegs, s.InputHeadings, s.OutputHeadings,
                                    ElementBuildHelpers.BuildInputStrategy(config), vElement);
            }
            catch (ArgumentOutOfRangeException e) { throw new FormatException($"Transfer '{config.Name}': {e.Message}"); }
        }

        // its legs and headings follow its listed inputs (a scene's input ports), else the order of the connections into it,
        // not the order the links were made
        public override void WireInputs(Element element, ElementConfig config, IReadOnlyList<Element> sources)
        {
            var transfer = (Transfer)element;
            if (transfer.InputOrder == null) { transfer.InputOrder = sources; return; }
            foreach (var source in sources)
            {
                bool listed = false;
                foreach (var e in transfer.InputOrder) if (ReferenceEquals(e, source)) { listed = true; break; }
                if (!listed)
                    throw new FormatException($"Transfer '{config.Name}': '{source.Name}' connects into it but is not in its inputs; " +
                                              "list every feeder in inputs (the order of its input legs and headings).");
            }
        }

        // the links exist: every input and the output are plain connections
        public override void Wire(Element element, ElementConfig config, IReadOnlyDictionary<string, Element> created)
        {
            var ids = config.SettingsAs<TransferSettings>().Inputs;
            if (ids != null && ids.Count > 0)
            {
                var order = new List<Element>();
                foreach (string id in ids)
                {
                    if (string.IsNullOrEmpty(id) || !created.TryGetValue(id, out Element e))
                        throw new FormatException($"Transfer '{config.Name}': its inputs name '{id}', which is not an element of the model.");
                    order.Add(e);
                }
                ((Transfer)element).InputOrder = order;
            }
            element.PlainFeeders(out bool other);
            if (other)
                throw new FormatException($"Transfer '{config.Name}': an input comes carried by a team, walking or from a list; a Transfer " +
                                          "takes plain connections only (its time depends on the input an item came by).");
            var output = element.GetOutput();
            if (output != null && !(output is GeneralLink))
                throw new FormatException($"Transfer '{config.Name}': its output is carried, walks or goes to a list; a Transfer hands its " +
                                          "items over by plain connections only.");
        }
    }
}
