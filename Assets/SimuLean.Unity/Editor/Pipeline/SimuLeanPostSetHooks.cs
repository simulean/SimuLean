using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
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
                                                             e.Session?.RedrawIfUndone(q, q.FitLaneViews);
                                                         }),
            // a conveyor's bed changed: drawn again at once, and the lane it draws takes its length (an incline or a turn set
            // piece by piece left the lane's old length to be read until the scene was opened again)
            PostSetHook.Rebuilds<UnityRollerConveyor>((bed, e) => true, AfterBedEdit),
            // a panel line's size or stations changed: its stations are made again (in a session once, after its last edit)
            PostSetHook.Rebuilds<SimuLean.Unity.Naval.UnityPanelLine>((line, e) => true, (line, e) =>
            {
                if (e.Session != null) { e.Session.RebuildLater(line); return; }
                Naval.PanelLineBuilder.Build(line);
                e.Rebuilt = "panel line";
            }),
            // a berth's size or kind changed: it is drawn again
            PostSetHook.Rebuilds<SimuLean.Unity.Naval.UnityBerth>((berth, e) => true, (berth, e) =>
            {
                Naval.NavalPresets.FitBerth(berth);
                e.Rebuilt = berth.GetSummary();
            }),
            // a paint hall's, block bays' or a block turner's size changed, or its station's number of cells: it is drawn again
            PostSetHook.Rebuilds<SimuLean.Unity.Naval.UnityBlockStation>((places, e) => true, (places, e) => { places.Fit(); e.Rebuilt = places.GetSummary(); }),
            PostSetHook.Rebuilds<SimuLean.Unity.Naval.UnityBlockTurner>((turner, e) => true, (turner, e) => { turner.Fit(); e.Rebuilt = turner.GetSummary(); }),
            PostSetHook.Rebuilds<SElement>((station, e) => e.Path == "capacity" && station.TryGetComponent<SimuLean.Unity.Naval.UnityBlockStation>(out _), (station, e) =>
            {
                var places = station.GetComponent<SimuLean.Unity.Naval.UnityBlockStation>();
                places.Fit();
                e.Rebuilt = places.GetSummary();
            }),
            // a wall's, a column's, a strip's or a crane's sizes changed: built again at once, for what reads it next (a walk grid
            // baked further on in the list)
            PostSetHook.Rebuilds<ModularAssetBehaviour>((kit, e) => !(kit is SimuLean.Unity.Naval.UnityBerth || kit is SimuLean.Unity.Naval.UnityBlockStation || kit is SimuLean.Unity.Naval.UnityBlockTurner),
                                                        (kit, e) =>
                                                        {
                                                            kit.Rebuild();
                                                            e.Session?.RedrawIfUndone(kit, kit.Rebuild);
                                                            e.Rebuilt = kit.GetSummary();
                                                        }),
            PostSetHook.Rebuilds<RobotCellFence>((fence, e) => true, (fence, e) =>
            {
                fence.Rebuild();   // (its pieces are in the undo: an undone list has the former ones back)
                e.Rebuilt = "robot cell fence";
            }),
            // a sorter's size or look changed: its deck, carriers and chutes are generated again
            PostSetHook.Rebuilds<UnityCrossBeltSorter>((sorter, e) => true, (sorter, e) => sorter.RebuildIfChanged()),
            // a station's look changed (its model, option, turn, hidden parts): the model is rebuilt at once
            PostSetHook.Rebuilds<StationModel>((sm, e) => StationModel.LookFields.Contains(e.Path.Split('.')[0].Split('[')[0]), (sm, e) =>
            {
                sm.Rebuild();
                sm.ApplyLook();   // what stood in its place steps aside
                e.Rebuilt = "station model";
            }),
            // shown as a model, a virtual step or nothing: its own renderers and stand-in follow at once
            PostSetHook.Rebuilds<StationModel>((sm, e) => e.Path == nameof(StationModel.look) || e.Path.StartsWith("virtual", StringComparison.Ordinal), (sm, e) =>
            {
                void Draw()
                {
                    if (sm.Stale) sm.Rebuild();
                    sm.ApplyLook();
                }
                if (e.Session != null) { e.Session.DrawLater(sm, Draw); return; }
                Draw();
                e.Rebuilt = "station look";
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
                                                 AddWarning(e, ModelPlaceWarning(sm));
                                                 AddWarning(e, sm.Instance != null ? ModelParts.UnmatchedWarning(sm.name, sm.ModelRoot, sm.hiddenParts) : null);
                                                 if (e.Path.Split('.')[0].Split('[')[0] != HiddenPartsKey) return;
                                                 AddWarning(e, PiecesUnderStationWarning(sm));
                                                 if (sm.Instance == null && sm.StandIn != null && ModelParts.Names(sm.hiddenParts).Count > 0)
                                                     AddWarning(e, $"'{sm.name}' has no model of its own chosen: it shows its stand-in, and hiddenParts hides " +
                                                                   $"nothing of it. To draw nothing: simulean_set object='{sm.name}' key=look value=None.");
                                             }),
            PostSetHook.Checks<HiddenModelParts>((hp, e) => true,
                                                 (hp, e) => AddWarning(e, ModelParts.UnmatchedWarning(hp.name, hp.transform, hp.hiddenParts))),
            // a floor zone's size, corners or caption changed: the zone is rebuilt at once
            PostSetHook.Rebuilds<UnityFloorZone>((zone, e) => true, (zone, e) =>
            {
                zone.Rebuild();
                e.Rebuilt = "floor zone";
            }),
            // a sign's text, size or colours changed: its board is built again at once
            PostSetHook.Rebuilds<UnitySign>((sign, e) => true, (sign, e) =>
            {
                if (e.Session != null) { e.Session.DrawLater(sign, sign.Build); return; }
                sign.Build();
                e.Rebuilt = "sign";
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

        // The first piece made an incline or an arc in a bed that was one plain straight has no length of its own yet: the
        // incline takes the straight's (it became a vertical drop); an arc has nothing to take and the conveyor check names it.
        private static void AfterBedEdit(UnityRollerConveyor bed, FieldEdit e)
        {
            var lane = bed.transform.parent != null ? bed.transform.parent.GetComponent<UnityLengthLimitedQueue>() : null;
            if (lane != null) Undo.RegisterCompleteObjectUndo(lane, "Set " + e.Key);
            if (e.Path.EndsWith("].kind", StringComparison.Ordinal) && bed.segments.Count == 1 && bed.segments[0].kind == ConveyorSegmentKind.Incline
                && !(bed.segments[0].length > 0f))
            {
                var first = bed.segments[0];
                first.length = bed.length;
                bed.segments[0] = first;
                EditorUtility.SetDirty(bed);
                AddWarning(e, $"'{(lane != null ? lane.name : e.Owner.name)}' was one straight: its incline takes that length, segments[0].length = " +
                              $"{bed.length.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} m.");
            }
            bed.Rebuild();
            e.Session?.RedrawIfUndone(bed, bed.Rebuild);   // drawn now: the edits after it read the lane's length
            if (lane != null) EditorUtility.SetDirty(lane);
            e.Rebuilt = "conveyor bed";
        }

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

        // a station's model is a drawing: the words of the inspector's 3D model field
        private static void RefuseWhatIsNoModel(SerializedObject station, string path)
        {
            var given = new List<UnityEngine.Object>();
            if (path == nameof(StationModel.custom)) given.Add(station.FindProperty(path).objectReferenceValue);
            else if (path.StartsWith(nameof(StationModel.options), StringComparison.Ordinal))
            {
                var options = station.FindProperty(nameof(StationModel.options));
                for (int i = 0; i < options.arraySize; i++) given.Add(options.GetArrayElementAtIndex(i).FindPropertyRelative("model").objectReferenceValue);
            }
            foreach (var model in given)
                if (StationModelField.Refusal(model as GameObject) is string no) throw new ArgumentException(no);
        }

        // a model given over a body placed under the element
        private static string ModelPlaceWarning(StationModel sm)
        {
            var element = sm.GetComponent<SElement>();
            if (element == null || sm.Chosen == null) return null;
            var body = StationModelField.BodyOfItsOwn(element);
            return body.Count == 0 ? null : $"'{sm.name}' is drawn by {string.Join(", ", body.Select(b => "'" + b.name + "'"))} under it, which stays: the model given is drawn over it.";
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
