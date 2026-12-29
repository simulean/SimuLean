using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity.Naval
{
    /// <summary>What a station of a panel line does: its heads, its look of the panel and its times follow from it.</summary>
    public enum PanelStationKind
    {
        [Tooltip("Plates aligned under a clamping beam and butt welded from one side")]
        PlateJoining,
        [Tooltip("The panel trimmed and the lines of its stiffeners marked")]
        MarkingCutting,
        [Tooltip("The stiffeners pressed on the panel and tacked")]
        StiffenerMounting,
        [Tooltip("The stiffeners fillet welded, several at once")]
        StiffenerWelding,
        [Tooltip("Girders and floors set on the panel and welded")]
        WebMounting,
        [Tooltip("A length of rollers with no portal: inspection, repairs, a place to wait")]
        OpenBed
    }

    /// <summary>One station of a panel line, in flow order.</summary>
    [Serializable]
    public class PanelStation
    {
        [Tooltip("What the station does: its portal's heads and its first times follow from it.")]
        public PanelStationKind kind;
        [Tooltip("Length of the station along the flow (m). 0 = the panel and 4 m more.")]
        [Min(0f)] public float length;
        [Tooltip("Portals over the panel, side by side along the flow.")]
        [Range(0, 4)] public int portals = 1;
        [Tooltip("Heads on each portal. The welding, marking and web times divide by portals × heads.")]
        [Range(0, 12)] public int heads = 1;
        [Tooltip("The station's own element, made by the line: its times, team, connections and name are changed there and kept.")]
        public SElement element;

        public PanelStation() { }

        public PanelStation(PanelStationKind kind, int portals = 1, int heads = 1, float length = 0f)
        {
            this.kind = kind; this.portals = portals; this.heads = heads; this.length = length;
        }
    }

    /// <summary>
    /// A shipyard's flat panel line made from its data: the panel's size and the list of stations, in flow order. The
    /// stations are ordinary Multi-Servers under this object, spaced along its X and connected one after another, each with
    /// its rollers, portals and heads (<see cref="PanelLineEquipment"/>). Adding, removing, moving or changing a station
    /// makes the line again (<c>PanelLineBuilder</c>, in the editor): what the user changed in a station that stays — times,
    /// team, name, other connections — is kept. The line itself takes no part in a run.
    /// </summary>
    [SelectionBase]
    [DisallowMultipleComponent]
    [AddComponentMenu("SimuLean/Naval/Panel Line")]
    public class UnityPanelLine : MonoBehaviour
    {
        /// <summary>What a station is longer than its panel, when it has no length of its own (m).</summary>
        public const float StationMargin = 4f;

        [Tooltip("The panel's side across the line (m): its stiffeners' length. The portals span it.")]
        [Min(3f)] public float panelWidth = 14.4f;
        [Tooltip("The panel's side along the line (m).")]
        [Min(3f)] public float panelLength = 12f;
        [Tooltip("The stations in flow order. Add, remove or move a row and the line is made again.")]
        public List<PanelStation> stations = new List<PanelStation>();

        /// <summary>The stations as they were last made, in order: what tells a new pair of neighbours from an old one.</summary>
        [HideInInspector] public List<SElement> built = new List<SElement>();

        /// <summary>The line of a large yard: joining, marking, mounting, twin stiffener welding and web robots.</summary>
        public static List<PanelStation> DefaultStations() => new List<PanelStation>
        {
            new PanelStation(PanelStationKind.PlateJoining),
            new PanelStation(PanelStationKind.MarkingCutting),
            new PanelStation(PanelStationKind.StiffenerMounting, 1, 4),
            new PanelStation(PanelStationKind.StiffenerWelding, 2, 4),
            new PanelStation(PanelStationKind.WebMounting, 1, 2),
        };

        public float LengthOf(PanelStation s) => s.length > 0f ? s.length : panelLength + StationMargin;

        /// <summary>The line's length (m), all its stations.</summary>
        public float TotalLength
        {
            get { float l = 0f; foreach (var s in stations) l += LengthOf(s); return l; }
        }

        /// <summary>The metres a station of <paramref name="kind"/> works on a panel of this size: seams every plate's width,
        /// stiffeners at their spacing, webs along the panel. A panel's own label (<see cref="WorkLabel"/>) goes first.</summary>
        public float WorkMetres(PanelStationKind kind) => WorkMetres(kind, panelWidth, panelLength);

        /// <summary>Plate width, stiffener spacing and web spacing assumed for a panel without data (m).</summary>
        public const float PlateWidth = 2.4f, StiffenerSpacing = 0.75f, WebSpacing = 2.4f;

        public static float WorkMetres(PanelStationKind kind, float width, float length)
        {
            int stiffeners = Mathf.Max(1, Mathf.RoundToInt(length / StiffenerSpacing));
            switch (kind)
            {
                case PanelStationKind.PlateJoining: return Mathf.Max(1, Mathf.RoundToInt(length / PlateWidth) - 1) * width;
                case PanelStationKind.MarkingCutting: return 2f * (width + length) + stiffeners * width;
                case PanelStationKind.StiffenerMounting:
                case PanelStationKind.StiffenerWelding: return stiffeners * width;
                case PanelStationKind.WebMounting: return 2f * Mathf.Max(1, Mathf.RoundToInt(width / WebSpacing)) * length;
                default: return 0f;
            }
        }

        /// <summary>The item label with a panel's own metres for a station of <paramref name="kind"/> (null = none).</summary>
        public static string WorkLabel(PanelStationKind kind)
        {
            switch (kind)
            {
                case PanelStationKind.PlateJoining: return "seam_m";
                case PanelStationKind.MarkingCutting: return "mark_m";
                case PanelStationKind.StiffenerMounting:
                case PanelStationKind.StiffenerWelding: return "stiffener_m";
                case PanelStationKind.WebMounting: return "web_m";
                default: return null;
            }
        }
    }
}
