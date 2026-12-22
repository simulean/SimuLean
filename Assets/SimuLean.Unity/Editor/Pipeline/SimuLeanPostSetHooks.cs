using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What an edit of a component's field sets off once <c>simulean_set</c> has applied it, by component type: a rack's
    /// lanes rebuilt, a rule parameter list checked, an element's flow warnings, the labels an expression reads. Inside a
    /// <c>simulean_apply</c> (an <see cref="EditSession"/>) the rebuild and the cross-object checks wait for its last edit.
    /// A new follow-up of an edit is a hook here, not a type test in <c>SetOf</c>.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        /// <summary>One applied field edit: what the hooks read, and what they add to the answer.</summary>
        private sealed class FieldEdit
        {
            public GameObject Owner;
            public Component Component;
            public string Key, Path;
            public SimuLeanExpressionAttribute Expression;   // null when the field is not an expression
            public EditSession Session;                      // null for a single simulean_set
            public string Rebuilt;
            public readonly List<string> Warnings = new List<string>();
        }

        /// <summary>A follow-up of the edits of one component type: a rebuild runs before the answer's own checks (they read
        /// the rebuilt object), a check adds its warnings after them.</summary>
        private sealed class PostSetHook
        {
            public readonly bool Rebuild;
            private readonly Type component;
            private readonly Func<Component, FieldEdit, bool> when;
            private readonly Action<Component, FieldEdit> run;

            private PostSetHook(bool rebuild, Type component, Func<Component, FieldEdit, bool> when, Action<Component, FieldEdit> run)
            {
                Rebuild = rebuild;
                this.component = component;
                this.when = when;
                this.run = run;
            }

            public static PostSetHook Rebuilds<T>(Func<T, FieldEdit, bool> when, Action<T, FieldEdit> run) where T : Component
                => new PostSetHook(true, typeof(T), (c, e) => when((T)c, e), (c, e) => run((T)c, e));

            public static PostSetHook Checks<T>(Func<T, FieldEdit, bool> when, Action<T, FieldEdit> run) where T : Component
                => new PostSetHook(false, typeof(T), (c, e) => when((T)c, e), (c, e) => run((T)c, e));

            public void RunIfApplies(FieldEdit e)
            {
                if (component.IsInstanceOfType(e.Component) && when(e.Component, e)) run(e.Component, e);
            }
        }

        // in this order: the warnings of the answer keep it
        private static readonly PostSetHook[] PostSetHooks =
        {
            // a rack's layout changed: its lanes follow at once (in a session once, after its last edit)
            PostSetHook.Rebuilds<UnityStorageRack>((rack, e) => IsRackLayoutField(e.Path), (rack, e) =>
            {
                if (e.Session != null) e.Session.RebuildLater(rack);
                else e.Rebuilt = RebuildRack(rack);
            }),
            // a lane's lengths or spacing changed: its rollers / floor marking follow (the inspector's OnValidate runs only on
            // an inspector edit)
            // (a lane on a shaped bed keeps its bed's centre line: the value set is replaced, and said)
            PostSetHook.Rebuilds<UnityLengthLimitedQueue>((q, e) => e.Path.StartsWith("laneLengths", StringComparison.Ordinal) || e.Path == "laneSpacing",
                                                         (q, e) =>
                                                         {
                                                             for (int i = 0; q.laneLengths != null && i < q.laneLengths.Count; i++)
                                                                 if (q.ShapedBed(i) is UnityRollerConveyor bed && Mathf.Abs(bed.CentreLength - q.laneLengths[i]) > 1e-3f)
                                                                     AddWarning(e, $"'{q.name}' lane {i} is drawn by a shaped bed: its length is the bed's centre line " +
                                                                                   $"({bed.CentreLength:0.###} m), not the value set; change the bed's segments to change it.");
                                                             q.FitLaneViews();
                                                         }),
            // a station's look changed (its model, option, turn, hidden parts): the model is rebuilt at once
            PostSetHook.Rebuilds<StationModel>((sm, e) => StationModel.LookFields.Contains(e.Path.Split('.')[0].Split('[')[0]), (sm, e) =>
            {
                sm.Rebuild();
                e.Rebuilt = "station model";
            }),
            // a Delay's derived view or its settings changed (no inspector OnValidate): its path and a transfer's track at once
            PostSetHook.Rebuilds<UnityDelay>((d, e) => IsDelayViewField(e.Path), AfterDelayViewEdit),
            // a placed model's hidden parts changed: switched off / on at once
            PostSetHook.Rebuilds<HiddenModelParts>((hp, e) => true, (hp, e) =>
            {
                hp.Apply();
                e.Rebuilt = "hidden parts";
            }),
            // a hidden part name that picks nothing in the model (a misspelt or quoted name hid nothing, silently)
            PostSetHook.Checks<StationModel>((sm, e) => StationModel.LookFields.Contains(e.Path.Split('.')[0].Split('[')[0]),
                                             (sm, e) =>
                                             {
                                                 AddWarning(e, sm.Instance != null ? ModelParts.UnmatchedWarning(sm.name, sm.Instance, sm.hiddenParts) : null);
                                                 if (e.Path.Split('.')[0].Split('[')[0] == HiddenPartsKey) AddWarning(e, PiecesUnderStationWarning(sm));
                                             }),
            PostSetHook.Checks<HiddenModelParts>((hp, e) => true,
                                                 (hp, e) => AddWarning(e, ModelParts.UnmatchedWarning(hp.name, hp.transform, hp.hiddenParts))),
            // a floor zone's size, corners or caption changed: the zone is rebuilt at once
            PostSetHook.Rebuilds<UnityFloorZone>((zone, e) => true, (zone, e) =>
            {
                zone.Rebuild();
                e.Rebuilt = "floor zone";
            }),
            // the network floor markings' sizes, colours or filters changed: rebuilt at once
            PostSetHook.Rebuilds<UnityNetworkMarkings>((m, e) => true, (m, e) =>
            {
                m.Rebuild();
                e.Rebuilt = "network floor markings";
            }),
            // a network's tracks changed (one-way, type, capacity): the markings drawing it follow
            PostSetHook.Rebuilds<UnityTransportNetwork>((net, e) => true, (net, e) =>
            {
                int n = 0;
                foreach (var m in UnityCompat.FindAll<UnityNetworkMarkings>())
                    if (m != null && m.isActiveAndEnabled && m.Network == net) { m.Rebuild(); n++; }
                if (n > 0) e.Rebuilt = "network floor markings";
            }),
            // a combiner's input order given before its connections: they must not replace it
            PostSetHook.Checks<UnityCombiner>((comb, e) => e.Key == "inputOrder", (comb, e) => comb.NoteInputOrderSet()),
            // a rule parameter list that changes nothing: without its rule, or a name its rule lacks (in a session checked
            // once after its last edit: the rule may be set after its parameters)
            PostSetHook.Checks<Component>((c, e) => IsRuleSitePath(e.Path), (c, e) =>
            {
                if (e.Session != null) e.Session.CheckRulesLater(c);
                else e.Warnings.AddRange(RuleParameterChecks.Problems(c));
            }),
            // what the edit of an element's flow leaves without effect
            PostSetHook.Checks<SElement>((se, e) => true, (se, e) => e.Warnings.AddRange(FlowWarnings(se, e.Key))),
            // a label read that nothing sets (a session checks every object it set once, after its last edit)
            PostSetHook.Checks<Component>((c, e) => e.Expression != null && e.Session == null,
                                          (c, e) => e.Warnings.AddRange(LabelWarnings(new[] { e.Owner.name }))),
        };

        // a station's hiddenParts hides parts of its own model only: the pieces placed under it (kit pieces, decoration that
        // moves with it) which have a part of those names and do not hide it are named, with the command that hides it
        private static string PiecesUnderStationWarning(StationModel sm)
        {
            var names = ModelParts.Names(sm.hiddenParts);
            if (names.Count == 0) return null;
            var pieces = new List<string>();
            // the placed pieces anywhere under it (in a group too), not inside its own model nor a nested element
            void Visit(Transform parent)
            {
                foreach (Transform child in parent)
                {
                    if (child == sm.Instance || child.GetComponent<SElement>() != null) continue;
                    if (!IsPlacedObject(child.gameObject)) { Visit(child); continue; }
                    var own = child.GetComponent<HiddenModelParts>();
                    var shown = ModelParts.Names(names.Where(n => own == null || !ModelParts.Names(own.hiddenParts).Contains(n)));
                    if (shown.Count > 0 && ModelParts.Find(child, shown).Count > 0) pieces.Add(child.name);
                }
            }
            Visit(sm.transform);
            if (pieces.Count == 0) return null;
            string list = "[" + string.Join(",", names.Select(n => "\"" + n + "\"")) + "]";
            return $"'{sm.name}'.hiddenParts hides parts of its own model only; placed under it, {string.Join(", ", pieces.Select(p => "'" + p + "'"))} " +
                   $"{(pieces.Count == 1 ? "has" : "have")} such parts and keep{(pieces.Count == 1 ? "s" : "")} them: " +
                   $"simulean_set object=<piece> key=hiddenParts value={list}.";
        }

        private static void AddWarning(FieldEdit edit, string warning)
        {
            if (warning != null) edit.Warnings.Add(warning);
        }

        private static void RunPostSetHooks(FieldEdit edit, bool rebuild)
        {
            foreach (var hook in PostSetHooks)
                if (hook.Rebuild == rebuild) hook.RunIfApplies(edit);
        }
    }
}
