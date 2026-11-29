using System.Linq;
using SimuLean.Results;
using SimuLean.Results.Live;
using UnityEngine.UIElements;

namespace SimuLean.Unity
{
    /// <summary>
    /// The kind of model the HUD is laid out for: which panels lead and whether the likely-bottleneck mark means anything.
    /// <see cref="Auto"/> reads it from the model's content.
    /// </summary>
    public enum HudKind
    {
        /// <summary>From the model's content (the default).</summary>
        Auto,
        /// <summary>KPI tiles, legend and the selection only: any model.</summary>
        Basic,
        /// <summary>Stations in a flow: flow / bottlenecks first, the likely bottleneck marked, queues, teams, downtime.</summary>
        Manufacturing,
        /// <summary>Vehicles, operators and routes: the fleet (teams by state) first, then queues and downtime; no bottleneck mark.</summary>
        Logistics,
        /// <summary>Clients waiting for service (healthcare, offices): queues and waits first, the servers, no bottleneck mark.</summary>
        Service,
    }

    /// <summary>Whether the likely bottleneck is marked: as the model's kind says, always, or never.</summary>
    public enum HudBottleneck { Auto, On, Off }

    public partial class SimHud
    {
        private RunResults lastResults;

        /// <summary>The kind the HUD is laid out for now (<see cref="HudProfile.kind"/>, or what Auto read from the model).</summary>
        public HudKind EffectiveKind { get; private set; } = HudKind.Manufacturing;

        /// <summary>True when the likely bottleneck is marked (its note, its badge ring, its legend key).</summary>
        public bool ShowsBottleneck => profile.bottleneck == HudBottleneck.On
                                    || (profile.bottleneck == HudBottleneck.Auto && EffectiveKind == HudKind.Manufacturing);

        /// <summary>
        /// The kind of a model from its capture: <b>Service</b> when it books appointments (an agenda) or its waiting lines
        /// outnumber its stations; <b>Logistics</b> when it has traffic on a network or its teams spend a quarter of their
        /// time travelling and it has few stations; <b>Manufacturing</b> with two stations or more; else <b>Basic</b>.
        /// </summary>
        public static HudKind Detect(LiveSummary s, RunResults r)
        {
            if (s == null) return HudKind.Basic;
            // the results add what the summary does not say (an agenda, traffic); a summary alone is laid out by its counts
            if (r != null && r.Of(ResultScope.Element).Any(o => o.Type == "Agenda")) return HudKind.Service;
            double travel = 0; int teams = 0;
            foreach (var t in s.Teams)
            {
                teams++;
                foreach (var st in t.States) if (st.State.StartsWith("TRAVEL", System.StringComparison.Ordinal)) travel += st.Share;
            }
            bool travelling = teams > 0 && travel / teams >= 0.25;
            if (((r != null && r.Find(ResultScope.Traffic, "traffic") != null) || travelling) && s.StationCount < 3) return HudKind.Logistics;
            if (s.QueueCount > 0 && s.StationCount > 0 && s.QueueCount >= 2 * s.StationCount && s.Bottleneck == null) return HudKind.Service;
            if (s.StationCount >= 2) return HudKind.Manufacturing;
            return s.StationCount == 0 && s.QueueCount == 0 && s.Teams.Count == 0 ? HudKind.Basic : HudKind.Manufacturing;
        }

        // the kind of this capture; the panels are laid out again when it changes
        private void TakeKind(LiveSummary s)
        {
            var kind = profile.kind != HudKind.Auto ? profile.kind : Detect(s, lastResults);
            if (kind == EffectiveKind) return;
            EffectiveKind = kind;
            ApplyKindLayout();
        }

        // the rail's order and panels for the kind: the fleet first for logistics, the queues first for service
        private void ApplyKindLayout()
        {
            if (rail == null) return;
            var order = EffectiveKind == HudKind.Logistics ? new[] { teamPanel, queuePanel, downtimePanel, flowPanel }
                      : EffectiveKind == HudKind.Service ? new[] { queuePanel, teamPanel, flowPanel, downtimePanel }
                      : new[] { flowPanel, queuePanel, teamPanel, downtimePanel };
            foreach (var p in order) { rail.Remove(p); rail.Add(p); }
            ApplyProfile();
        }
    }
}
