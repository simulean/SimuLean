using System;
using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>
    /// Merge priority: an element fed by several origins serves some of them first. When a place frees, the origins named
    /// in <see cref="InputPriority"/> are offered it first, in that order, before the input's own fair turn (the link
    /// layer's longest-waiting first); an anti-starvation limit gives the place to an origin that waits after a run of
    /// items from origins ahead of it. The admission (input strategy) still decides on every item.
    /// </summary>
    public abstract partial class Element
    {
        private InputPriorityState inputPriority;

        /// <summary>The origins served first, by name, highest first (null: none — the input's own turn).</summary>
        public IReadOnlyList<string> InputPriority => inputPriority?.Names;

        /// <summary>After this many items in a row from origins ahead in <see cref="InputPriority"/> while an origin behind
        /// them waits, the next place goes to the origin that waits longest (0 = strict priority).</summary>
        public int InputPriorityLimit => inputPriority?.Limit ?? 0;

        /// <summary>Serves the origins named in <paramref name="originNames"/> first, in that order (highest first); origins
        /// not named come after them, in the input's own turn. With <paramref name="limit"/> &gt; 0, after that many items in a
        /// row from origins ahead of an origin that waits, the waiting one takes the next place: the others' items are
        /// refused until it entered. An origin waits from the moment this element refused its item for room (full, no carrier
        /// at the entry) or for the priority, until its item entered or it was offered a place and did not send. Null or
        /// empty names = no priority.</summary>
        public void SetInputPriority(IEnumerable<string> originNames, int limit = 0)
        {
            if (limit < 0) throw new ArgumentOutOfRangeException(nameof(limit), "The priority limit must be ≥ 0 (0 = strict priority).");
            var names = new List<string>();
            if (originNames != null)
                foreach (string n in originNames)
                    if (!string.IsNullOrWhiteSpace(n) && !names.Contains(n.Trim())) names.Add(n.Trim());
            inputPriority = names.Count == 0 ? null : new InputPriorityState(names, limit);
        }

        /// <summary>The names in <see cref="InputPriority"/> that two elements feeding this one bear (the build refuses them:
        /// the priority names elements, and a name must say which).</summary>
        internal List<string> PriorityNamesAmbiguous()
        {
            var twice = new List<string>();
            if (inputPriority == null) return twice;
            var feeders = InputPriorityState.Feeders(input, out _);
            foreach (string n in inputPriority.Names)
                if (feeders.FindAll(f => f.Name == n).Count > 1) twice.Add(n);
            return twice;
        }

        /// <summary>The names in <see cref="InputPriority"/> of no element feeding this one (the build refuses them).</summary>
        internal List<string> PriorityNamesNotFeeding()
        {
            var stray = new List<string>();
            if (inputPriority == null) return stray;
            var feeders = InputPriorityState.Feeders(input, out _);
            foreach (string n in inputPriority.Names)
                if (!feeders.Exists(f => f.Name == n)) stray.Add(n);
            return stray;
        }

        /// <summary>The elements connected to this one by a plain connection, in the order their links were made (the model's
        /// connections); <paramref name="other"/>: some input comes another way (a team's carry, a walk, a list, a port).</summary>
        internal List<Element> PlainFeeders(out bool other) => InputPriorityState.Feeders(input, out other);

        // the priority's state starts again with the run
        private void ResetInputPriority() => inputPriority?.Reset();

        // ── hooks: the admission, the hand-over, a freed place ───────────────

        // The admission of an item from `origin`: refused while the starvation turn belongs to another origin. Every
        // offer is seen here first (the link asks before the hand-over), so it also tells that `origin` tried.
        private bool PriorityAdmits(Element origin)
        {
            var p = inputPriority;
            if (p == null || origin == null) return true;
            if (onlyAsking) { Element holder = p.TurnOf(this); return holder == null || holder == origin; }
            p.Count(p.Tried, origin);
            Element turn = p.TurnOf(this);
            if (turn == null || turn == origin) return true;
            p.Wait(this, origin);
            WakeInput();   // the waiting origin is offered the place (or, gone, loses its turn) in a moment
            return false;
        }

        // the admission (input strategy) refused the item: its origin does not wait for room here
        private void PriorityNotWaiting(Element origin) { if (!onlyAsking) inputPriority?.Forget(origin); }

        // an origin asked whether this element can take its item and there is no room: it waits (a routing that skips a
        // full element asks here, without offering the item)
        private void PriorityNoRoom(Element origin)
        {
            var p = inputPriority;
            if (p != null && origin != null && !onlyAsking) p.Wait(this, origin);
        }

        // a question about the state, no offer: no origin waits, tries or loses its turn by it
        [ThreadStatic] private static bool onlyAsking;

        /// <summary><see cref="CanAccept"/> as a question: nothing is recorded, as no item is offered (a queue's state, whether the
        /// next item in line is worth offering).</summary>
        internal bool CouldAccept(Item item, Element origin)
        {
            bool was = onlyAsking;
            onlyAsking = true;
            try { return CanAccept(item, origin); }
            finally { onlyAsking = was; }
        }

        /// <summary>A hand-over from <paramref name="source"/> to this element ended: entered or refused (for room).</summary>
        internal void PriorityHandedOver(Element source, bool entered)
        {
            var p = inputPriority;
            if (p == null || source == null) return;
            if (entered) p.Entered(this, source);
            else p.Wait(this, source);
        }

        // A place freed: the named origins (the starvation turn first) are offered it before the input's own turn. True
        // when an item of one of them entered here (one it sent elsewhere leaves the place to the others).
        private bool OfferByPriority()
        {
            var p = inputPriority;
            if (p == null || input == null) return false;
            Element turn = p.TurnOf(this);
            // a copy: an offer may free a place here again and offer it (re-entrant), which rebuilds the order
            foreach (Element o in new List<Element>(p.OfferOrder(this)))
            {
                if (o.IsOutputBlocked)
                {
                    if (o == turn) p.Forget(o);   // stopped: it loses its turn (it waits again when it next tries), so the others are not refused meanwhile
                    continue;
                }
                long tried = p.CountOf(p.Tried, o), entered = p.CountOf(p.EnteredFrom, o);
                bool sent = o.NotifyUnblock();
                if (p.CountOf(p.EnteredFrom, o) != entered) return true;
                // its turn spent without an item here (it sent elsewhere or could not send), or it did not even try:
                // nothing of it waits here
                if (o == turn || (!sent && p.CountOf(p.Tried, o) == tried && !o.IsSending)) p.Forget(o);
                if (o == turn && !o.IsSending) p.Pass(this, o);
            }
            return false;
        }

        private sealed class InputPriorityState
        {
            public readonly List<string> Names;
            public readonly int Limit;
            // the origins waiting for a place, by turn (when they first waited)
            private readonly Dictionary<Element, long> waiting = new Dictionary<Element, long>();
            private long nextTurn;
            private int streak;        // items in a row from origins ahead of one that waited
            private int runRank = -1;  // the lowest rank (the highest number) among the items of that run
            // per origin, the items offered (the admission's record) and entered: an offer reads what it changed
            public readonly Dictionary<Element, long> Tried = new Dictionary<Element, long>();
            public readonly Dictionary<Element, long> EnteredFrom = new Dictionary<Element, long>();

            public void Count(Dictionary<Element, long> counts, Element origin)
                => counts[origin] = (counts.TryGetValue(origin, out long n) ? n : 0) + 1;

            public long CountOf(Dictionary<Element, long> counts, Element origin)
                => counts.TryGetValue(origin, out long n) ? n : 0;
            private List<Element> origins;   // the elements feeding this one, resolved at the first use
            private readonly List<Element> order = new List<Element>();

            public InputPriorityState(List<string> names, int limit) { Names = names; Limit = limit; }

            public void Reset() { waiting.Clear(); nextTurn = 0; streak = 0; runRank = -1; Tried.Clear(); EnteredFrom.Clear(); passed.Clear(); origins = null; }

            public int Rank(Element e)
            {
                int i = e != null ? Names.IndexOf(e.Name) : -1;
                return i >= 0 ? i : Names.Count;
            }

            // an origin that feeds the element waits for a place (one that does not is not counted)
            public void Wait(Element owner, Element origin)
            {
                if (Feeds(owner, origin) && !waiting.ContainsKey(origin)) waiting[origin] = nextTurn++;
            }

            public bool Feeds(Element owner, Element origin)
            {
                if (origins == null) origins = Feeders(owner.GetInput(), out _);
                return origin != null && origins.Contains(origin);
            }

            public void Forget(Element origin) { if (origin != null) waiting.Remove(origin); }

            // The origin had the turn and could not use it: it waits again as soon as it is asked, and with the turn back at the
            // same moment, with nothing moved, the others would be refused for it without end.
            private readonly Dictionary<Element, (double time, long moves)> passed = new Dictionary<Element, (double, long)>();

            public void Pass(Element owner, Element origin) => passed[origin] = Moment(owner);

            private bool Passed(Element owner, Element origin) => passed.TryGetValue(origin, out var at) && at.Equals(Moment(owner));

            private static (double, long) Moment(Element owner)
                => (owner.simClock.GetSimulationTime(), owner.simClock.Context.Moves);

            public void Entered(Element owner, Element source)
            {
                Count(EnteredFrom, source);
                bool hadTurn = TurnOf(owner) == source;
                waiting.Remove(source);
                if (hadTurn || Limit <= 0) { streak = 0; runRank = -1; return; }
                int r = Rank(source);
                bool behindWaits = false;
                foreach (var kv in waiting) if (Rank(kv.Key) > r) { behindWaits = true; break; }
                if (behindWaits) { streak++; runRank = Math.Max(runRank, r); }
                else { streak = 0; runRank = -1; }
            }

            // the origin whose turn it is (the limit reached: the longest waiting behind every origin of the run), or null
            public Element TurnOf(Element owner)
            {
                if (Limit <= 0 || streak < Limit || waiting.Count == 0) return null;
                Element best = null; long bestTurn = long.MaxValue;
                foreach (var kv in waiting)
                    if (Rank(kv.Key) > runRank && kv.Value < bestTurn && !Passed(owner, kv.Key)) { best = kv.Key; bestTurn = kv.Value; }
                return best;
            }

            // the starvation turn, then the named origins in their order (only the ones that feed this element)
            public List<Element> OfferOrder(Element owner)
            {
                Feeds(owner, null);
                order.Clear();
                Element turn = TurnOf(owner);
                if (turn != null) order.Add(turn);
                foreach (string n in Names)
                    foreach (Element o in origins)
                        if (o.Name == n && !order.Contains(o)) order.Add(o);
                return order;
            }

            // the elements connected to this one by a plain link (GeneralLink); `other`: some input comes another way (a
            // team's carry, a walk, a list, a port), whose origins a merge priority cannot name
            public static List<Element> Feeders(ILink input, out bool other)
            {
                var list = new List<Element>();
                bool o2 = false;
                void Add(ILink l)
                {
                    if (l is GeneralLink g) { foreach (var o in g.Origins) if (!list.Contains(o)) list.Add(o); }
                    else if (l is InputFanIn f) foreach (var x in f.Links) Add(x);
                    else if (l != null) o2 = true;
                }
                Add(input);
                other = o2;
                return list;
            }
        }
    }
}
