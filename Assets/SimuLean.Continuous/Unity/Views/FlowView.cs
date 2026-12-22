using SimuLean.Continuous;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The view of a flow element's model (the process-equipment node contract, <c>Tools/Blender/README.md</c> §
    /// <i>Process equipment</i>): a holder's level on its <c>Level</c> node — local Y scaled from 0 (empty) to 1 (full), at the
    /// smooth view time, the initial level before a run —, and a filler's <c>Carousel</c> turning about its Y axis at a speed
    /// in proportion to its fill rate against its limit, only while the clock advances. The stack light (<c>Beacon</c> ›
    /// <c>Lamp_*</c>) is the <see cref="MachineStateView"/>'s. Read-only: it moves no item and schedules nothing.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class FlowView : MonoBehaviour
    {
        [Tooltip("The carousel's speed at the full fill rate, in degrees per real second (at 1× it turns slower with the rate).")]
        public float carouselDegreesPerSecond = 60f;

        /// <summary>The level node's name in the models.</summary>
        public const string LevelNode = "Level";
        /// <summary>The carousel node's name in the models.</summary>
        public const string CarouselNode = "Carousel";

        private UnityFlowElement element;
        private Transform level, carousel;
        private Vector3 levelRest;
        // the level node's own scale, kept with the component: the node itself is scaled by the view (also outside a run, and
        // saved so), so its scale after a reload is a fill, not its rest
        [SerializeField, HideInInspector] private Transform restNode;
        [SerializeField, HideInInspector] private Vector3 restScale;
        private float searchAt = -1f;
        private double lastSimTime = double.NaN;

        /// <summary>How full the level node shows it (0…1); -1 = no level shown.</summary>
        public float LevelShown { get; private set; } = -1f;
        /// <summary>The carousel's speed shown last, in degrees per real second.</summary>
        public float CarouselSpeedShown { get; private set; }

        /// <summary>The level node's local Y scale for a fill (0…1) and the node's own Y scale at rest.</summary>
        public static float LevelScale(double fill, float restY) => restY * Mathf.Clamp01((float)fill);

        /// <summary>The carousel's speed for a rate against its limit: in proportion, never above <paramref name="atLimit"/>; still
        /// with no rate or no limit.</summary>
        public static float CarouselSpeed(double rate, double limit, float atLimit)
            => rate > 0 && limit > 0 && !double.IsInfinity(limit) ? atLimit * Mathf.Clamp01((float)(rate / limit)) : 0f;

        private void OnEnable()
        {
            element = null; level = carousel = null; searchAt = -1f;
            EditTick.Add(this, LateUpdate);
        }

        private void OnDisable()
        {
            EditTick.Remove(this);
            if (level != null) level.localScale = levelRest;
            LevelShown = -1f;
        }

        private void Find()
        {
            element = GetComponentInParent<UnityFlowElement>();
            level = carousel = null;
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (level == null && t.name == LevelNode) level = t;
                if (carousel == null && t.name == CarouselNode) carousel = t;
            }
            if (level != null)
            {
                if (restNode != level) { restNode = level; restScale = level.localScale; }
                levelRest = restScale;
            }
        }

        private void LateUpdate()
        {
            // the model may be rebuilt (a look chosen): look again, at most once a second while nothing is found
            if (element == null || (level == null && carousel == null && Time.realtimeSinceStartup >= searchAt))
            {
                Find();
                searchAt = Time.realtimeSinceStartup + 1f;
            }
            var clock = UnitySimClock.Instance;
            bool running = Application.isPlaying && clock != null && clock.clock != null && element != null && element.Flow != null;
            double now = running ? clock.ViewTime : double.NaN;
            bool advancing = running && !double.IsNaN(lastSimTime) && now > lastSimTime;
            lastSimTime = now;
            Step(running ? element.Flow : null, now, advancing ? Time.deltaTime : 0f);
        }

        /// <summary>Shows <paramref name="flow"/> at <paramref name="time"/> (null: the component's set-up, before a run) and turns
        /// the carousel by <paramref name="dt"/> real seconds.</summary>
        public void Step(FlowElement flow, double time, float dt)
        {
            if (element == null) Find();
            if (level != null)
            {
                double fill = flow is Tank tank ? tank.FillAt(time) : element is UnityTank t ? t.InitialFill : -1;
                if (fill >= 0)
                {
                    level.localScale = new Vector3(levelRest.x, LevelScale(fill, levelRest.y), levelRest.z);
                    LevelShown = Mathf.Clamp01((float)fill);
                }
            }
            CarouselSpeedShown = flow == null ? 0f : CarouselSpeed(flow.InRate, flow.RateLimitNow, carouselDegreesPerSecond);
            if (carousel != null && dt > 0f && CarouselSpeedShown > 0f)
                carousel.Rotate(0f, CarouselSpeedShown * dt, 0f, Space.Self);
        }
    }
}
