using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Draws the item in a <see cref="UnityTransfer"/>: from its input port's edge to the centre (the in-leg), at the centre
    /// while it waits for its place, then — after the lift for a heading change of <see cref="Transfer.LiftAngle"/> or more,
    /// the chain strips (<see cref="UnityTransfer.Wheels"/>) raised by <see cref="UnityTransfer.LiftHeight"/> — out to its
    /// output port's edge, where the next lane takes it. A lifted item turns to the output's heading over the lift and the
    /// out-leg (<see cref="TransferItemTurn.Rotate"/>, so it meets the lane with the lane's own heading and the lane takes it
    /// without a turn) or keeps it (<see cref="TransferItemTurn.KeepHeading"/>, a pop-up's side move); an item that does not
    /// lift turns to the output's heading along the out-leg (an angled merge follows the tangent). The ports' edges
    /// are the lanes' ends, so an item crosses a joint without a jump. The ports of the engine's inputs and outputs are resolved
    /// once per binding (<see cref="UnityTransfer.PortsOf"/>), never per frame. Read only: it reads the element's phase and
    /// progress.
    /// </summary>
    public sealed class TransferView
    {
        private readonly UnityTransfer owner;
        private Transfer transfer;
        private Transform wheels;
        private Vector3 wheelsRest;
        private readonly List<TransferPort> ins = new List<TransferPort>(), outs = new List<TransferPort>();

        public TransferView(UnityTransfer owner) { this.owner = owner; }

        /// <summary>The engine element of the run: its inputs' and outputs' ports resolved here, once.</summary>
        public void Bound(Transfer built)
        {
            transfer = built;
            owner.PortsOf(built, ins, outs);
            wheels = owner.Wheels;
            if (wheels != null) wheelsRest = wheels.localPosition;
        }

        /// <summary>The port of engine input <paramref name="input"/> of the bound run, or null.</summary>
        public TransferPort InPort(int input) => input >= 0 && input < ins.Count ? ins[input] : null;

        /// <summary>The port of engine output <paramref name="output"/> of the bound run, or null.</summary>
        public TransferPort OutPort(int output) => output >= 0 && output < outs.Count ? outs[output] : null;

        /// <summary>The share of the item's out-phase the lift takes (the lift time drawn for it against the out-leg's), 0
        /// without a lift.</summary>
        public static float LiftShare(Transfer t, Item item, int input, int output)
        {
            if (t == null || input < 0 || output < 0 || !t.Lifts(input, output)) return 0f;
            double leg = t.OutputLeg(output) / t.Speed;
            double lift = t.LiftDuration(item);
            return lift + leg > 0 ? (float)(lift / (lift + leg)) : 0f;
        }

        /// <summary>Where the bound run's item is drawn at <paramref name="now"/>: <see cref="Pose(UnityTransfer, Transfer,
        /// IReadOnlyList{TransferPort}, IReadOnlyList{TransferPort}, Item, double, out Vector3, out Quaternion, out float)"/>
        /// with the ports resolved at binding.</summary>
        public bool Pose(Item item, double now, out Vector3 position, out Quaternion rotation, out float raised)
            => Pose(owner, transfer, ins, outs, item, now, out position, out rotation, out raised);

        /// <summary>Where the item is drawn at <paramref name="now"/> (world space; its pivot on the bed) and how far the strips
        /// are raised (0 … 1), the ports of the engine's inputs and outputs given (<see cref="UnityTransfer.PortsOf"/>). False
        /// when the module does not hold it.</summary>
        public static bool Pose(UnityTransfer o, Transfer t, IReadOnlyList<TransferPort> ins, IReadOnlyList<TransferPort> outs, Item item,
                                double now, out Vector3 position, out Quaternion rotation, out float raised)
        {
            position = o.CentreWorld;
            rotation = o.transform.rotation * ItemVisuals.AlongFlow;
            raised = 0f;
            if (t == null || item == null || t.Current != item) return false;
            int input = t.InputOf(item), output = t.OutputOf(item);
            TransferPort inPort = input >= 0 && input < ins.Count ? ins[input] : null;
            TransferPort outPort = output >= 0 && output < outs.Count ? outs[output] : null;
            float inHeading = inPort != null ? inPort.heading : 0f;
            float outHeading = outPort != null ? outPort.heading : inHeading;
            Vector3 centre = o.CentreWorld;
            float p = Mathf.Clamp01((float)t.Progress(item, now));
            float heading = inHeading;
            switch (t.Phase(item))
            {
                case Transfer.TransferPhase.InLeg:
                    position = inPort != null ? Vector3.Lerp(o.Socket(inPort), centre, p) : centre;
                    break;
                case Transfer.TransferPhase.AtCentre:
                    position = centre;
                    break;
                case Transfer.TransferPhase.OutLeg:
                case Transfer.TransferPhase.AtEdge:
                {
                    if (t.Phase(item) == Transfer.TransferPhase.AtEdge) p = 1f;
                    float share = LiftShare(t, item, input, output);
                    bool lifts = share > 0f;
                    float q = share < 1f ? Mathf.Clamp01((p - share) / (1f - share)) : 1f;
                    if (lifts) raised = p < share ? p / share : 1f;
                    position = outPort != null ? Vector3.Lerp(centre, o.Socket(outPort), q) : centre;
                    if (!lifts) heading = Mathf.LerpAngle(inHeading, outHeading, q);
                    else if (o.itemTurn == TransferItemTurn.Rotate) heading = Mathf.LerpAngle(inHeading, outHeading, Mathf.SmoothStep(0f, 1f, p));
                    break;
                }
            }
            rotation = o.transform.rotation * Quaternion.Euler(0f, heading, 0f) * ItemVisuals.AlongFlow;
            return true;
        }

        /// <summary>Places the item and the strips at <paramref name="now"/> (the frame step in Play, at once outside it).</summary>
        public void Step(double now)
        {
            if (transfer == null) return;
            float raised = 0f;
            var item = transfer.Current;
            if (item != null && Pose(item, now, out Vector3 pos, out Quaternion rot, out raised)
                && item.vItem is GameObject g && g != null)
                g.transform.SetPositionAndRotation(pos, rot);
            if (wheels != null) wheels.localPosition = wheelsRest + Vector3.up * (UnityTransfer.LiftHeight * raised);
        }

        /// <summary>The run ended: the strips back down.</summary>
        public void Clear()
        {
            if (wheels != null) wheels.localPosition = wheelsRest;
            transfer = null;
            ins.Clear();
            outs.Clear();
        }

        /// <summary>What the module is doing, in a sentence (the inspector's): the item, its phase, the input it came by and the
        /// output chosen.</summary>
        public static string Sentence(Transfer t, double now)
        {
            if (t == null) return "–";
            var item = t.Current;
            if (item == null) return "Empty: waiting for an item.";
            int input = t.InputOf(item), output = t.OutputOf(item);
            string from = input >= 0 && t.InputOrder != null && input < t.InputOrder.Count && t.InputOrder[input] != null
                ? $"input {input} ({t.InputOrder[input].Name})" : input >= 0 ? $"input {input}" : "an input";
            string to = output >= 0 ? $"output {output} ({OutputName(t, output)})" : "an output not chosen yet";
            string lift = input >= 0 && output >= 0 && t.Lifts(input, output) ? ", with a lift" : "";
            int pct = Mathf.RoundToInt(100f * Mathf.Clamp01((float)t.Progress(item, now)));
            switch (t.Phase(item))
            {
                case Transfer.TransferPhase.InLeg: return $"Item {item.GetId()} running in from {from} to the centre ({pct} %), bound for {to}.";
                case Transfer.TransferPhase.AtCentre: return $"Item {item.GetId()} from {from} waiting at the centre for a place at {to}.";
                case Transfer.TransferPhase.OutLeg: return $"Item {item.GetId()} from {from} going out to {to}{lift} ({pct} %).";
                case Transfer.TransferPhase.AtEdge: return $"Item {item.GetId()} at the edge of {to}, waiting for it to take the item.";
                default: return "Empty: waiting for an item.";
            }
        }

        private static string OutputName(Transfer t, int output)
        {
            var outs = (t.GetOutput() as GeneralLink)?.Outputs;   // a Transfer's output is a plain connection
            return outs != null && output < outs.Count && outs[output] != null ? outs[output].Name : "?";
        }
    }
}
