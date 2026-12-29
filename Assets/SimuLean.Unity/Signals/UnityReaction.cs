using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Serialization;
using SimuLean.Signals;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// "When [elements] [signal] if [condition] do [actions]" a scene component, not an element. The scene
    /// extraction exports it as a <see cref="ReactionConfig"/>; the engine builds the <see cref="Reaction"/> (scene and
    /// headless alike) and the clock binds it here (<see cref="Bind"/>) so the views can show what it did. The element
    /// inspector lists the reactions that listen to an element and creates new ones (+ Reaction).
    /// </summary>
    [AddComponentMenu("SimuLean/Reaction")]
    [Icon("Assets/SimuLean.Unity/Editor/Icons/Reaction.png")]
    [SimuLeanTool(SimuLeanToolCategories.Logic, "Reaction", Icon = "Assets/SimuLean.Unity/Editor/Icons/Reaction.png",
        Description = "When an element signals (an item enters or leaves, a process starts or ends, an item is ready or blocked, a line indexes, a state changes, a stop starts or ends) or the clock does (run start, every period, a time) and a condition holds, do actions: set a label or a property, stop / resume an element or team members, push to a list, change an item's look, swap its 3D model or show a model inside it, or (view only) move / turn the item and animate, show or hide parts of the element's model")]
    public class UnityReaction : MonoBehaviour
    {
        [Serializable]
        public class ActionSpec
        {
            [Tooltip("Set Item Label: a label of the signal's item. Set Element Property: a property of an element (rules read it " +
                     "with get('Element', 'name')). Stop / Resume: an element. Push To List: a value to a list. Set Item Look: the " +
                     "colour / scale of the item's visual (view only). Set Item Model: swap the item's 3D model or show a model " +
                     "inside it (view only). Move Item, Turn Item, Animate Part, Attach / Detach Item, Show / Hide Part, Effect: " +
                     "timed visual actions (view only; a reaction is either view only or a model reaction).")]
            public ReactionActionKind kind = ReactionActionKind.SetElementProperty;
            [Tooltip("Stop / Resume: members of a resource team instead of an element (e.g. call an extra operator).")]
            public bool onTeam;
            [Tooltip("The element it acts on (empty = the element that signalled).")]
            public SElement target;
            [Tooltip("Stop / Resume: the team.")]
            public UnityResourceTeam team;
            [Tooltip("Stop / Resume: how many members (0 = all). Stop takes the last members still working; Resume calls back " +
                     "those reactions stopped, in the order they were stopped.")]
            [Min(0)] public int count = 1;
            [Tooltip("The label / property name.")]
            public string name = "";
            [Tooltip("The list (Push To List).")]
            public UnitySimList list;
            [Tooltip("A number (a study can vary it) or an expression over the item and the element: item.weight * 2, " +
                     "element.content, now(), 'red'. Set Item Look: the look variant, a text — 'Primer', or item.colour to pick " +
                     "it by a label (the Item Materials tool lists the materials; empty = no change, an unknown name = the model's own).")]
            [SimuLean.Unity.SimuLeanExpression("reaction")]
            public string value = "";
            [Tooltip("Stop: the state shown while stopped.")]
            public string state = "STOPPED";
            [Tooltip("Stop: Immediate pauses the work in progress; After Current lets the current job finish.")]
            public StopMode mode = StopMode.Immediate;
            [Tooltip("Stop: how long (0 = until a Resume action of any reaction in the same group). A visual action: its " +
                     "duration, read by Duration Mode (seconds, a fraction of the stay, a speed; unused for Rest).")]
            [Min(0)] public double duration = 0;
            [Tooltip("Stop / Resume: the group of the stop (empty = the default). A Resume ends only the stops of its group, so " +
                     "independent controls on one element (orders gating a station, an incident) do not end each other's stops.")]
            public string group = "";
            [Tooltip("Only if: the action runs only when this holds (empty = always), checked after the actions before it, " +
                     "e.g. decrement a counter, then stop if get('DC', 'open') <= 0.")]
            [SimuLean.Unity.SimuLeanExpression("reaction")]
            public string onlyIf = "";
            [Tooltip("Set Item Look: the colour of the item's visual (its alpha too; fully transparent = keep it). View only: no " +
                     "label, no result changes.")]
            [SimuLeanHelp("A colour as '#RRGGBB' (or '#RRGGBBAA', or a name: red, green, blue, yellow…), e.g. actions[0].color = #E53935. " +
                          "A reaction whose every action is Set Item Look is view only (inferred: the logic report marks it viewOnly; no result changes).")]
            public Color color = KeepColor;
            [Tooltip("Set Item Look: the scale of the item's visual, a factor of its own size (0 = keep it). Set Item Model, Add " +
                     "Inside: the added model's scale, a factor of its own size (0 = fitted to the item's inside). View only: the " +
                     "item's size labels, which lanes and packing read, do not change.")]
            [Min(0)] public float scale = 0;
            [Tooltip("Set Item Model: the 3D model, a library model (as simulean_place_model names it: actions[0].model = " +
                     "CardboardCarton) or any prefab. View only: no label, no result changes.")]
            public GameObject model;
            [Tooltip("Set Item Model: Replace swaps the item's model (as a station's output look); Add Inside shows the model " +
                     "inside the item — centred, on its inner floor or on the pieces already inside — fitted to its inside with " +
                     "a margin, or scaled by Scale (a factor of the model's own size). Each firing adds one more piece.")]
            public ItemModelMode modelMode = ItemModelMode.Replace;
            [Tooltip("Set Item Model, Replace: the new model keeps the scale of the item's former visual (off = the model's own).")]
            public bool keepScale;
            [Tooltip("Set Item Look: draws a fill level inside the item from this label — or the sum of the labels with a prefix, " +
                     "written stock_* — against Fill Capacity, following the label as it changes (a stock tote filled by decanting " +
                     "and emptied by picks). Empty = no fill. View only.")]
            public string fillLabel = "";
            [Tooltip("Set Item Look with a Fill Label: the value drawn full (0 = the item's capacity label).")]
            [Min(0)] public float fillCapacity = 0;
            [Tooltip("A visual action: how Duration is read. Seconds (model time); Fraction (0..1] of the stay known at the signal " +
                     "(a Delay's delay, a process time, a takt); Speed (m/s, or degrees/s for a turn); Rest (until the next action's " +
                     "signal or the exit).")]
            public VisualDuration durationMode = VisualDuration.Seconds;
            [Tooltip("Move Item / Turn Item / Animate Part: the place, a socket or node of the element's model (Place_Occupant_Stand_0), Exit, " +
                     "MySlot (the item's slot), Next.Take, or an expression (item.bay, item.lane == 1 ? 'Slot_1' : 'Slot_2'). " +
                     "Animate Part also Rest (back to its rest pose).")]
            public string place = "";
            [Tooltip("Move Item: the waypoints in order, a node pattern (Path_*: by their number) or names separated by '|'; " +
                     "empty = straight.")]
            public string via = "";
            [Tooltip("Animate Part / Attach Item / Detach Item / Show Part / Hide Part / Effect: a named node of the element's own " +
                     "model (Table, Lift, Robot_1). A name the model lacks is warned at the run's start, with the model's names.")]
            public string part = "";
            [Tooltip("Turn Item / Animate Part: Rotate (by Amount, degrees), Translate (by Amount, metres; with a Place and no " +
                     "Amount: along Axis only, until the item it carries — else the part's origin — is level with the place), " +
                     "To Place, Flow (Turn Item: to the flow); Move Item: Square (across the element's flow onto the place's " +
                     "line, then along it; no Via); Auto = from the fields given (Move Item: straight, or along its Via).")]
            public VisualMotion motion = VisualMotion.Auto;
            [Tooltip("Turn Item / Animate Part: degrees for a rotation (+/-), metres for a translation.")]
            public float amount;
            [Tooltip("Turn Item / Animate Part: the local axis, Y (up, the default), X (the flow), Z.")]
            public VisualAxis axis = VisualAxis.Y;
            [Tooltip("A visual action's easing: In Out (the default), Linear, In, Out.")]
            public VisualEase ease = VisualEase.InOut;
            [Tooltip("Animate Part: the part goes back to its rest pose after the motion (same duration).")]
            public bool returnAfter;
            [Tooltip("A visual action: runs alongside the action before it instead of after it.")]
            public bool withPrevious;
            [Tooltip("Effect: the cue's name, a particle system or light under the part (Sparks, Spray).")]
            public string effect = "";
            [Tooltip("Send Message: the message's name (the reactions listening to it hear it). Wait For Signal on Message: the " +
                     "message it waits for.")]
            public string message = "";
            [Tooltip("Wait For Signal: the signal waited for, of the element (Item Entered, Item Exited…) or of the team's members " +
                     "(Loading, Unloading, State Changed…), or a Message.")]
            public SignalKind waitSignal = SignalKind.ItemExited;
            [Tooltip("Wait For Signal: the condition the waited signal must meet (empty = any): item / element are this firing's, " +
                     "waited the waited signal's item, signal what it carries (signal.value of a message). E.g. waited.id == item.id.")]
            public string until = "";

            /// <summary>Set Item Look: "keep the item's colour" (a fully transparent colour, the default).</summary>
            public static readonly Color KeepColor = new Color(0, 0, 0, 0);

            /// <summary>Set Item Look: true when it changes the item's colour (a colour that is not fully transparent).</summary>
            public bool SetsColor => color.a > 0;
        }

        [Tooltip("Off: the reaction does nothing (a study can switch it: reaction:Name.reactionEnabled).")]
        public bool reactionEnabled = true;
        [Tooltip("The elements it listens to.")]
        public List<SElement> sources = new List<SElement>();
        [Tooltip("A resource team whose every member it listens to (empty = none): Loading / Unloading (a member starts to " +
                 "load / set down an item; signal.stay = its time), State Changed, Stopped, Resumed. Its visual actions " +
                 "animate the member's own model (Animate Part, Show / Hide Part, Effect).")]
        public UnityResourceTeam sourceTeam;
        [Tooltip("What it listens for. Process Started (signal.stay = the work's duration), Item Ready (a Delay's item reached " +
                 "its time), Item Blocked (an item ready but refused, once per item) and Indexed (a Paced Line, once per vehicle: " +
                 "signal.pitch, signal.stay = the takt) serve visual actions above all.")]
        public SignalKind signal = SignalKind.ItemEntered;
        [Tooltip("State Changed: only changes to this state; Stopped / Resumed: only stops in this state (empty = any).")]
        public string state = "";
        [Tooltip("Message: the message it listens to (sent by a Send Message action). With elements or a team it hears only the " +
                 "messages sent to them or to nobody in particular; without, every message of that name.")]
        public string message = "";
        [Tooltip("Eye Blocked / Eye Cleared / Eye Jammed: only the photo-eye so named on the lanes it listens to (empty = any " +
                 "of their eyes).")]
        public string sensor = "";
        [Tooltip("Every: the period (model time units).")]
        [Min(0)] public double period = 3600;
        [Tooltip("Every: the first time (negative — the default -1 — = one period after the start; 0 = at the start too).")]
        [SimuLeanHelp("Every fires at firstTime (-1, the default: one period after the start), then each period, up to and " +
                      "including the horizon — every event at the horizon time runs, as arrivals and process ends do: period 1800 " +
                      "with horizon 28800 fires 16 times (1800 … 28800), 17 with firstTime = 0 (0 … 28800).")]
        public double firstTime = -1;
        [Tooltip("At Time: the time (model time units).")]
        [Min(0)] public double atTime = 0;
        [Tooltip("At Times: the times it fires at, in time order (model time units; e.g. the carrier cut-offs; a time given twice fires twice).")]
        public double[] atTimes = new double[0];
        [Tooltip("Optional expression over the item and the element (empty = always): element.content >= 5, item.type == 'A'.")]
        [SimuLean.Unity.SimuLeanExpression("reaction")]
        public string condition = "";
        [Tooltip("Next Event (default): after the step that signalled. Immediate: inside it, before anything else moves.")]
        public SignalDelivery timing = SignalDelivery.NextEvent;
        [Tooltip("What the reaction does, in order, each time its signal fires and the condition holds (set a label or property, stop / resume an element, push to a list, change an item's look…).")]
        public List<ActionSpec> actions = new List<ActionSpec>();

        /// <summary>The reaction of the current run (null outside Play).</summary>
        [NonSerialized] public Reaction Bound;

        /// <summary>Its name in the model: the GameObject's.</summary>
        public string ConfigId => gameObject.name;

        /// <summary>Binds the reaction the model built from this component for this run.</summary>
        public void Bind(Reaction built)
        {
            Bound = built;
            // the models its Set Item Model actions name, for the item views (the engine records only the name)
            foreach (var a in actions)
                if (a != null && a.kind == ReactionActionKind.SetItemModel) ItemLooks.RegisterModel(a.model);
            if (built != null)
                foreach (string problem in UnresolvedNames().Concat(IgnoredTargets()))
                    Debug.LogWarning($"Reaction '{ConfigId}': {problem}", this);
        }

        /// <summary>Places a visual action may name that are not nodes of the model: resolved by the view from the item's
        /// own receiver or slot.</summary>
        public static readonly string[] RelativePlaces = { "Exit", "MySlot", "Next.Take" };

        /// <summary>The visual actions that name a target element, one line each: they draw the model of the element listened
        /// to, so another element's part stays as it is.</summary>
        public List<string> IgnoredTargets()
        {
            var ignored = new List<string>();
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || a.target == null || !ReactionActionKinds.IsVisual(a.kind) || (sources.Count == 1 && sources[0] == a.target)) continue;
                ignored.Add($"actions[{i}] ({a.kind}) has target = '{a.target.name}', which it does not use: it acts on the model of the element the " +
                            $"reaction listens to. Listen to '{a.target.name}', or place the part under the element listened to.");
            }
            return ignored;
        }

        /// <summary>
        /// The parts and places its visual actions name that no source element's model has (one line per name, with the
        /// model's node names). A place computed per item (an expression) and the relative places (<see cref="RelativePlaces"/>)
        /// are resolved when drawn, so they are not checked.
        /// </summary>
        public List<string> UnresolvedNames()
        {
            var problems = new List<string>();
            if (IsTimeSignal) return problems;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || !ReactionActionKinds.IsVisual(a.kind)) continue;
                var roots = new List<Transform>();
                foreach (var source in sources) if (source != null) roots.Add(source.transform);
                // a team's members: the parts of its member model
                if (sourceTeam != null && sourceTeam.memberPrefab != null) roots.Add(sourceTeam.memberPrefab.transform);
                foreach (var source in roots)
                {
                    var nodes = new List<string>();
                    foreach (var t in source.GetComponentsInChildren<Transform>(true)) if (t != source) nodes.Add(t.name);
                    void Need(string name, string what)
                    {
                        if (nodes.Contains(name)) return;
                        problems.Add($"actions[{i}].{what} '{name}' is not a node of '{source.name}''s model (its nodes: " +
                                     (nodes.Count == 0 ? "none" : string.Join(", ", nodes.Distinct().Take(40))) + ").");
                    }
                    if (ReactionActionKinds.UsesPart(a.kind) && !string.IsNullOrWhiteSpace(a.part)) Need(a.part.Trim(), "part");
                    string p = a.place?.Trim();
                    bool rest = p == VisualAction.RestPlace && a.kind == ReactionActionKind.AnimatePart;   // a part's rest pose
                    if (!string.IsNullOrEmpty(p) && !rest && !VisualAction.IsPlaceExpression(p) && System.Array.IndexOf(RelativePlaces, p) < 0
                        && (a.kind == ReactionActionKind.MoveItem || a.kind == ReactionActionKind.TurnItem || a.kind == ReactionActionKind.AnimatePart))
                        Need(p, "place");
                    if (a.kind == ReactionActionKind.MoveItem && !string.IsNullOrWhiteSpace(a.via))
                        foreach (string w in a.via.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            if (w.EndsWith("*"))
                            {
                                string prefix = w.Substring(0, w.Length - 1);
                                if (!nodes.Exists(nm => nm.StartsWith(prefix, System.StringComparison.Ordinal))) Need(w, "via");
                            }
                            else Need(w, "via");
                        }
                }
            }
            return problems;
        }

        /// <summary>True when it listens to the members of <paramref name="t"/> or one of its actions stops or resumes them.</summary>
        public bool Involves(UnityResourceTeam t)
        {
            if (t == null) return false;
            if (!IsTimeSignal && sourceTeam == t) return true;
            foreach (var a in actions) if (a != null && a.onTeam && a.team == t) return true;
            return false;
        }

        /// <summary>A time signal: no elements of its own.</summary>
        public bool IsTimeSignal => SignalKinds.IsTime(signal);

        /// <summary>A photo-eye signal (its <see cref="sensor"/> filter applies).</summary>
        public bool IsEyeSignal => SignalKinds.IsEye(signal);

        /// <summary>True when it listens to <paramref name="element"/> or acts on it.</summary>
        public bool Involves(SElement element)
        {
            if (element == null) return false;
            if (!IsTimeSignal && sources.Contains(element)) return true;   // a clock signal's leftover elements do not count
            foreach (var a in actions) if (a != null && !a.onTeam && a.target == element) return true;
            return false;
        }

        /// <summary>
        /// This component as a <see cref="ReactionConfig"/>, naming elements with <paramref name="idOf"/> (null = not in the
        /// model: a source is left out; an action's target fails the build, naming it).
        /// </summary>
        public ReactionConfig ToConfig(Func<SElement, string> idOf, Func<UnityResourceTeam, string> teamIdOf = null)
        {
            var cfg = new ReactionConfig { Id = ConfigId };
            if (!IsTimeSignal)
                foreach (var s in sources)
                {
                    string id = s != null ? idOf(s) : null;
                    if (id != null) cfg.Sources.Add(id);
                }
            var rs = cfg.Settings;
            if (!IsTimeSignal && sourceTeam != null) rs.SourceTeam = (teamIdOf != null ? teamIdOf(sourceTeam) : null) ?? sourceTeam.TeamName;
            if (signal == SignalKind.Every)
            {
                rs.Period = period;
                if (firstTime >= 0) rs.FirstTime = firstTime;
            }
            if (signal == SignalKind.AtTime) rs.AtTime = atTime;
            if (signal == SignalKind.AtTimes) rs.AtTimes = atTimes != null ? (double[])atTimes.Clone() : new double[0];
            rs.ReactionEnabled = reactionEnabled;
            rs.Signal = signal;
            rs.Timing = timing;
            if (!string.IsNullOrWhiteSpace(state)) rs.State = state.Trim();
            if (signal == SignalKind.Message && !string.IsNullOrWhiteSpace(message)) rs.Message = message.Trim();
            if (IsEyeSignal && !string.IsNullOrWhiteSpace(sensor)) rs.Sensor = sensor.Trim();
            if (!string.IsNullOrWhiteSpace(condition)) rs.Condition = condition.Trim();
            foreach (var a in actions)
            {
                if (a == null) continue;
                bool stopResume = a.kind == ReactionActionKind.Stop || a.kind == ReactionActionKind.Resume;
                bool send = a.kind == ReactionActionKind.SendMessage, wait = a.kind == ReactionActionKind.WaitForSignal;
                bool hold = a.kind == ReactionActionKind.Hold;
                bool team = (stopResume || send || wait) && a.onTeam;
                string target = !team && a.target != null ? idOf(a.target) ?? a.target.name : null;
                string teamId = team && a.team != null ? (teamIdOf != null ? teamIdOf(a.team) : null) ?? a.team.TeamName : null;
                bool look = a.kind == ReactionActionKind.SetItemLook;
                bool model = a.kind == ReactionActionKind.SetItemModel;
                bool inside = model && a.modelMode == ItemModelMode.AddInside;
                bool visual = ReactionActionKinds.IsVisual(a.kind);
                string name = a.kind == ReactionActionKind.PushToList ? (a.list != null ? a.list.ListName : null) : look || model || visual ? null : a.name?.Trim();
                bool stop = a.kind == ReactionActionKind.Stop;
                bool timed = visual && a.durationMode != VisualDuration.Rest;
                bool turnOrAnimate = a.kind == ReactionActionKind.TurnItem || a.kind == ReactionActionKind.AnimatePart;
                int k = cfg.AddAction(a.kind.ToString(), target: look || model || visual ? null : target, name: name,
                              value: model || visual || string.IsNullOrWhiteSpace(a.value) ? null : look ? VariantText(a.value) : a.value.Trim(),
                              state: stop && !string.IsNullOrWhiteSpace(a.state) ? a.state.Trim()
                                     : hold && !string.IsNullOrWhiteSpace(a.state) && a.state.Trim() != "STOPPED" ? a.state.Trim() : null,
                              mode: stop ? a.mode.ToString() : null, duration: stop || timed || wait ? a.duration : 0,
                              team: teamId, count: team ? a.count : 0,
                              group: stopResume || hold || a.kind == ReactionActionKind.ReleaseHold ? a.group : null, condition: a.onlyIf,
                              color: look && a.SetsColor ? ColorText(a.color) : null, scale: (look || inside) && a.scale > 0 ? a.scale : 0,
                              model: model && a.model != null ? a.model.name : null, keepScale: model && !inside && a.keepScale,
                              modelMode: inside ? a.modelMode.ToString() : null,
                              durationMode: visual && a.durationMode != VisualDuration.Seconds ? a.durationMode.ToString() : null,
                              place: visual ? a.place : null, via: a.kind == ReactionActionKind.MoveItem ? a.via : null,
                              part: visual ? a.part : null,
                              motion: turnOrAnimate && a.motion != VisualMotion.Auto ? a.motion.ToString()
                                      : a.kind == ReactionActionKind.MoveItem && a.motion == VisualMotion.Square ? a.motion.ToString() : null,
                              amount: turnOrAnimate && a.amount != 0 ? a.amount : (double?)null,
                              axis: turnOrAnimate && a.axis != VisualAxis.Y ? a.axis.ToString() : null,
                              ease: visual && a.ease != VisualEase.InOut ? a.ease.ToString() : null,
                              returnAfter: a.kind == ReactionActionKind.AnimatePart && a.returnAfter,
                              withPrevious: visual && a.withPrevious,
                              effect: a.kind == ReactionActionKind.Effect ? a.effect : null,
                              message: send || wait && a.waitSignal == SignalKind.Message ? a.message : null,
                              waitSignal: wait ? a.waitSignal.ToString() : null, until: wait ? a.until : null,
                              fillLabel: look ? a.fillLabel : null,
                              fillCapacity: look && !string.IsNullOrWhiteSpace(a.fillLabel) && a.fillCapacity > 0 ? a.fillCapacity : 0);
                // a visual action timed in seconds keeps its 0 (an instant move): absent would read as "no duration given"
                if (timed && a.durationMode == VisualDuration.Seconds && a.duration == 0) cfg.Set($"actions[{k - 1}].duration", 0.0);
            }
            return cfg;
        }

        // Set Item Look's variant: an expression; a bare number is a name, quoted — a look is view only, never a study parameter
        private static string VariantText(string value)
        {
            string v = value.Trim();
            return double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _) ? "'" + v + "'" : v;
        }

        /// <summary>A colour as the engine reads it: <c>#RRGGBB</c>, or <c>#RRGGBBAA</c> when not opaque.</summary>
        public static string ColorText(Color c)
            => "#" + (c.a < 1f ? ColorUtility.ToHtmlStringRGBA(c) : ColorUtility.ToHtmlStringRGB(c));

        /// <summary>A plain number as a number (a catalog parameter), anything else as an expression; empty = none.</summary>
        public static object Value(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) return n;
            return text;
        }
    }
}
