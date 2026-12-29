using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>How a person moves along its pathway: on foot, in a wheelchair, on a bed or on a stretcher.</summary>
    public enum MobilityKind { Walk, Wheelchair, Bed, Stretcher }

    /// <summary>
    /// The people's carriers by one item label, <see cref="Label"/> (<c>mobility</c> = <c>Walk</c> | <c>Wheelchair</c> |
    /// <c>Bed</c> | <c>Stretcher</c>, case ignored): set where the item is created (a source's labels) or changed on the
    /// way (a reaction's Set Label: triage puts a patient on a bed), it is read by the view each time the person gets a
    /// visual and each time the label changes (<see cref="ItemViews"/>). Wheelchair, Bed and Stretcher mount the pack's
    /// carrier model (<see cref="ModelId"/>) under the person — lying on a bed or a stretcher, seated in a wheelchair; Walk
    /// takes a person's carrier off. Who pushes it is the member who moves the person (a bed is never self-propelled; a
    /// wheelchair with no member rolls alone). An element's own carrier setting (<see cref="ItemCarrier"/> Mount) does not
    /// put a carrier under a person whose item has the label: the label decides. An item without the label is not touched.
    /// <para>A view only: the label is the model's data, read and never written here; a run gives the same results with or
    /// without carriers.</para>
    /// </summary>
    public static class Mobility
    {
        /// <summary>The item label the view reads.</summary>
        public const string Label = "mobility";

        /// <summary>The values the label takes, in order.</summary>
        public static readonly string[] Values = Enum.GetNames(typeof(MobilityKind));

        /// <summary>The library model of a mobility's carrier (null for Walk).</summary>
        public static string ModelId(MobilityKind kind)
        {
            int i = (int)kind;
            return i >= 0 && i < Carriers.ids.Length ? Carriers.ids[i] : null;
        }

        // the carriers come with the Healthcare pack (by MobilityKind: Walk has none)
        private static readonly (string[] ids, string pack) Carriers =
            (new[] { null, "Wheelchair", "HospitalBed", "Stretcher" }, SimuLeanPacks.Healthcare);

        /// <summary>A label's value as a mobility (case and surrounding spaces ignored); false for any other text.</summary>
        public static bool TryParse(string text, out MobilityKind kind)
        {
            kind = MobilityKind.Walk;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();
            if (!char.IsLetter(text[0])) return false;   // a number is no mobility (the enum would read it as an index)
            return Enum.TryParse(text, true, out kind) && Enum.IsDefined(typeof(MobilityKind), kind);
        }

        /// <summary>One warning per word <paramref name="model"/> gives the label that is no mobility: the view draws that person
        /// on foot, so a misspelt wheelchair is missing without a sign.</summary>
        public static List<string> Problems(SimuLean.Serialization.SimulationConfig model)
        {
            var warnings = new List<string>();
            foreach (var (value, by) in SimuLean.Logic.ModelLogic.KnownLabelValues(model, Label))
                if (!TryParse(value, out _))
                    warnings.Add($"Label {Label} = '{value}' (set by {by}) is no mobility the views know ({string.Join(", ", Values)}): that person is drawn on foot.");
            return warnings;
        }

        /// <summary>The item's mobility, or null when it has no (valid) <see cref="Label"/>.</summary>
        public static MobilityKind? Of(Item item)
        {
            var text = item != null && item.HasLabel(Label) ? item.GetLabelText(Label) : null;
            return TryParse(text, out var kind) ? kind : (MobilityKind?)null;
        }

        /// <summary>True when the label decides the carrier of this item's visual (a person with a mobility).</summary>
        public static bool Decides(Item item, GameObject visual)
            => visual != null && visual.GetComponent<PersonAnimator>() != null && Of(item) != null;

        /// <summary>The carrier model of a mobility: the library's (the editor finds it by id), else null with one warning.
        /// Built players reach no library models by id: their people walk.</summary>
        public static GameObject CarrierModel(MobilityKind kind)
        {
            string id = ModelId(kind);
            return id == null ? null : LibraryModels.LoadOrWarn(id, "mobility = " + kind);
        }

        /// <summary>Gives <paramref name="visual"/> the carrier of its item's mobility: Walk takes a ridden carrier off, the
        /// others mount theirs (replacing another carrier). Nothing for an item without the label or a visual that is not
        /// a person.</summary>
        public static void Apply(Item item, GameObject visual)
        {
            // a carrier parked by the element serving the item comes back on release: changing it now would leave two
            if (!Decides(item, visual) || ItemCarrier.IsParked(item)) return;
            var kind = Of(item).Value;
            if (kind == MobilityKind.Walk)
            {
                var ridden = ItemCarrier.Of(visual);
                if (ridden != null && ItemCarrier.HasRiderSocket(ridden)) ItemCarrier.TakeOff(visual);
                return;
            }
            var model = CarrierModel(kind);
            if (model != null) ItemCarrier.Mount(visual, model);
        }
    }
}
