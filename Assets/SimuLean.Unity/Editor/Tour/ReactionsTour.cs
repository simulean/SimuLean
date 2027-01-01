using System.Collections.Generic;
using System.Linq;
using SimuLean.Results;
using SimuLean.Signals;
using UnityEditor;
using UnityEngine;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>Two reactions that make a rule of control: a buffer that stops its source when it is full and starts it again when it is drained.</summary>
    internal static class ReactionsTour
    {
        private const string Title = "Signals and Reactions";
        private const string Full = "element.content >= 8", Drained = "element.content <= 2";

        internal static readonly Tour Tour = new Tour
        {
            Id = "Reactions",
            Title = Title,
            Learn = "Stop a supply when its buffer is full, and start it again when it is drained.",
            Level = Tour.Difficulty.Intermediate,
            Minutes = 9,
            Model = "Signals_and_Reactions",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "Two reactions stop the Supply when the Buffer holds 8 parts and start it again when 2 are left. Press Play to watch the Buffer fill and drain. Click a reaction in the Hierarchy to read its rule.",
            EndTitle = "A rule that looks after itself",
            EndText = "The buffer holds 8 at most, not 100, and as many parts come out: the machine always had work. That is a pull rule: make only what is used.\n\n" +
                      "A reaction can also change labels, call people in or send messages.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 4)] private static void Start() => GuidedTour.Start(Tour);

        private static void Lay()
        {
            Chain(LaySource("Supply", -6, 0, 3), Lay<UnityQueue>("Queue", "Buffer", -2, 0), LayMachine("Machine", 2, 0, 5), Lay<UnitySink>("Sink", "Exit", 6, 0));
            RunFor(3600);
        }

        private static UnityQueue Buffer => The<UnityQueue>("Buffer");
        private static UnitySource Supply => The<UnitySource>("Supply");

        // the reaction with that signal, or the one being made: the last that no rule has taken yet
        private static UnityReaction Of(SignalKind signal)
        {
            var all = UnityCompat.FindAll<UnityReaction>().Where(r => Buffer != null && r.sources.Contains(Buffer)).OrderBy(r => r.transform.GetSiblingIndex()).ToList();
            return signal == SignalKind.ItemEntered ? all.FirstOrDefault(r => r.signal == signal) : all.FirstOrDefault(r => r.signal != SignalKind.ItemEntered);
        }

        private static UnityReaction Stopper => Of(SignalKind.ItemEntered);
        private static UnityReaction Starter => Of(SignalKind.ItemExited);

        private static bool Does(UnityReaction reaction, ReactionActionKind kind) => reaction != null && reaction.actions.Any(a => a.kind == kind);
        private static bool ToSupply(UnityReaction reaction, ReactionActionKind kind) => reaction != null && Supply != null && reaction.actions.Any(a => a.kind == kind && a.target == Supply);

        private static void Do(UnityReaction reaction, ReactionActionKind kind) => Edit(reaction, r =>
        {
            r.actions.Clear();
            r.actions.Add(new UnityReaction.ActionSpec { kind = kind, target = Supply });
        });

        private static Tour.Step[] MakeSteps() => new[]
        {
            Run("First, without a rule", "A part comes every 3 seconds and the machine needs 5. Click SimClock in the Hierarchy, press Run Headless and open the Results tab. How many parts does the Buffer hold on average (Content avg)?",
                () => Say("{0} on average and {1} at most, all that it has room for.", ("Buffer", ResultMetrics.ContentAvg), ("Buffer", ResultMetrics.ContentMax))),
            new Tour.Step
            {
                Name = "Something that listens",
                Text = "Elements signal what happens to them, and a reaction listens. Click the Buffer, unfold Reactions in the Inspector and press + Reaction.",
                Enter = () => Unfold(Buffer),
                Parts = () => new[] { ("A reaction that listens to the Buffer", Stopper != null) },
                Marks = () => new[] { "UnityQueue.Reactions", "+ Reaction" },
                Pick = () => new[] { Buffer },
                Help = () => { if (Buffer != null) ReactionsSection.Create(Buffer); },
            },
            new Tour.Step
            {
                Name = "When it is full",
                Text = "It is selected now; its errors are for what it still lacks. Its Signal is Item Entered: it looks each time a part comes in. Write the Condition below, to act only when there are 8 or more.",
                Enter = () => Unfold(Stopper),
                Parts = () => new[] { ("Signal: Item Entered", Stopper != null), (Full, Stopper != null && Same(Stopper.condition, Full)) },
                Marks = () => new[] { "Condition" },
                Pick = () => new[] { Stopper },
                Help = () => Edit(Stopper, r => r.condition = Full),
            },
            new Tour.Step
            {
                Name = "Stop the supply",
                Text = "Under Do, choose Stop. Then drag Supply from the Hierarchy to its Element: left empty, it would stop the Buffer itself.",
                Enter = () => Unfold(Stopper),
                Parts = () => new[] { ("Do: Stop", Does(Stopper, ReactionActionKind.Stop)), ("Element: Supply", ToSupply(Stopper, ReactionActionKind.Stop)) },
                Marks = () => new[] { "Do" },
                Pick = () => new Component[] { Stopper, Supply },
                Help = () => Do(Stopper, ReactionActionKind.Stop),
            },
            new Tour.Step
            {
                Name = "When it is drained",
                Text = "Alone, that rule stops the supply for ever. Click the Buffer again and add a second reaction: Signal Item Exited, and the Condition below.",
                Enter = () => Unfold(Buffer),
                Parts = () => new[] { ("A second reaction, with Signal: Item Exited", Starter != null && Starter.signal == SignalKind.ItemExited), (Drained, Starter != null && Same(Starter.condition, Drained)) },
                Marks = () => Starter == null ? new[] { "UnityQueue.Reactions", "+ Reaction" } : Left(("Signal", Starter.signal == SignalKind.ItemExited), ("Condition", Same(Starter.condition, Drained))),
                Pick = () => new[] { Starter == null ? (Component)Buffer : Starter },
                Help = () =>
                {
                    if (Buffer == null) return;
                    // the second may have been made and not told its signal yet
                    var second = Starter ?? UnityCompat.FindAll<UnityReaction>().FirstOrDefault(r => r != Stopper && r.sources.Contains(Buffer)) ?? ReactionsSection.Create(Buffer);
                    Edit(second, r => { r.signal = SignalKind.ItemExited; r.condition = Drained; });
                },
            },
            new Tour.Step
            {
                Name = "Start the supply again",
                Text = "Under Do, choose Resume, with Supply as its Element. It ends the stop that the first reaction began.",
                Enter = () => Unfold(Starter),
                Parts = () => new[] { ("Do: Resume", Does(Starter, ReactionActionKind.Resume)), ("Element: Supply", ToSupply(Starter, ReactionActionKind.Resume)) },
                Marks = () => new[] { "Do" },
                Pick = () => new Component[] { Starter, Supply },
                Help = () => Do(Starter, ReactionActionKind.Resume),
            },
            Save("Ctrl+S saves the model with its two rules."),
            Watch("Watch the rule", "Press Play ▶, at the top of Unity. The Buffer fills and the Supply stops; then the Machine drains it. How many parts are left when the Supply starts again? The bar at the top sets the speed.", 120,
                  "2. It stops at 8, starts again at 2, and so on."),
            Run("The same run, with the rule", "Click SimClock, press Run Headless and open the Results tab. Compare with the first run: what the Buffer holds, and how many parts reach the Exit. Are fewer made?",
                () => Say("The Buffer held {0} at most, and {1} parts came out: practically as many as before.", ("Buffer", ResultMetrics.ContentMax), ("Exit", ResultMetrics.Input))),
        };
    }
}
