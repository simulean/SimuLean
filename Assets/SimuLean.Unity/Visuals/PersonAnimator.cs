using SimuLean.Resources;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Plays the people clips on the look a
    /// person shows (<see cref="OperatorAppearance"/>): one clip set for every look — they share the operator's rig — in
    /// <c>People.controller</c>, on an Animator it adds to the shown look's armature (where the clips' paths
    /// <c>Root/Torso/…</c> start). Read only: it picks the clip from the model each frame and nothing feeds back.
    /// <list type="bullet">
    /// <item>A resource member (its <see cref="UnityVehicleAnimator"/>): walking → <c>Walk</c> / <c>CarryWalk</c> (scaled to
    /// the speed, 1.4 m a cycle), working at a station (a Process / Hold step, not moving) → <c>Examine</c> at a
    /// consultation model, <c>Assemble</c> at a vehicle on a paced line, <c>WorkDesk</c> elsewhere, carrying → <c>CarryIdle</c>, else <c>Idle</c> / <c>Idle2</c>.</item>
    /// <item>An item (a patient): <see cref="pose"/>, set by the <see cref="ServiceRule"/> from the place it takes (sit,
    /// lie, stand) or the carrier it rides — else standing.</item>
    /// </list>
    /// Only what has model time moves: a model walk (<see cref="ItemWalkView"/>), a member's legs. A move the model makes
    /// in no time (into a place, onto a carrier, out of a vehicle) is drawn at once, and a pose changes at once — unless
    /// <see cref="animatePlaceMoves"/> asks for the custom walk between places.
    /// Without a controller, or outside Play mode, it does nothing (the procedural limbs of the vehicle animator stay).
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]   // after the layouts that place the items this frame (a station's LateUpdate): no walk shown
                                   // with the person already at its place
    [AddComponentMenu("SimuLean/Visuals/Person Animator")]
    public sealed class PersonAnimator : MonoBehaviour
    {
        public enum Pose { Stand, Sit, Lie }

        /// <summary>What a member does at a station, from the station's model.</summary>
        public enum Work { Desk, Examine, Machine, Weld, Paint, Assemble }

        [Tooltip("The people clips (the library's Operator/People.controller).")]
        public RuntimeAnimatorController controller;
        [Tooltip("An item's pose (set by the layouts: seats → Sit, a patient socket → Lie).")]
        public Pose pose = Pose.Stand;
        [Tooltip("Distance of one walk cycle of the Walk clip (m), to match the feet to the speed.")]
        [Min(0.1f)] public float walkCycleMetres = 1.4f;
        [Tooltip("Cross-fade between clips (s).")]
        [Min(0f)] public float fade = 0.25f;
        [Tooltip("Custom animation, off by default: an item (a patient) moved by the model in no time to another place walks " +
                 "there (in by the place's way in, out by its way out, down from a raised place and up to the next, round the walls " +
                 "on a walk grid) instead of being drawn there at once. Invented motion: the model spends no time on it.")]
        public bool animatePlaceMoves;
        [Tooltip("With Animate Place Moves: the longest such walk (real seconds): farther places are reached faster.")]
        [Min(0.1f)] public float maxWalkSeconds = 1.5f;
        [Tooltip("With Animate Place Moves: places farther than this (m) are reached at once (e.g. appearing at the entrance).")]
        [Min(0f)] public float maxWalkDistance = 40f;

        /// <summary>A person's walking speed in model time (m per model second): the slowest a walk between places is drawn
        /// at, whatever the clock's speed.</summary>
        public const float ModelWalkSpeed = 1.2f;
        [Tooltip("A porter: walks pushing (hands on the bed / stretcher / wheelchair handles) instead of carrying.")]
        public bool pushes;

        public const string Idle = "Idle", Idle2 = "Idle2", Walk = "Walk", CarryIdle = "CarryIdle", CarryWalk = "CarryWalk",
                            WorkDesk = "WorkDesk", Examine = "Examine", SitIdle = "SitIdle", LieOnBed = "LieOnBed",
                            PushWalk = "PushWalk", HandOver = "HandOver", MachineTend = "MachineTend", Weld = "Weld", Paint = "Paint",
                            Assemble = "Assemble";

        private Animator animator;
        private Renderer[] renderers = new Renderer[0];
        private Transform armature;
        private UnityVehicleAnimator mover;
        private Vector3 lastPosition;
        private float speed;
        private bool hasLast;
        // an item's walk between two places: where it is shown, where the model put it
        private Vector3 shown, target;
        private Quaternion targetRotation;
        private bool hasShown, walking;
        private float walkSpeed;

        /// <summary>True while an item walks to the place the model gave it (only with <see cref="animatePlaceMoves"/>).</summary>
        public bool Walking => walking;

        // the way to the next place: through these points first (a box's door), then the place
        private readonly System.Collections.Generic.List<Vector3> via = new System.Collections.Generic.List<Vector3>();
        private readonly System.Collections.Generic.List<Vector3> path = new System.Collections.Generic.List<Vector3>();
        private readonly System.Collections.Generic.List<Vector3> rest = new System.Collections.Generic.List<Vector3>();
        private Vector3? exitVia;

        /// <summary>The next walk to a place goes through <paramref name="point"/> (a station's entry: the door of a box, not
        /// through its walls). A view: the model's times are unchanged.</summary>
        public void WalkVia(Vector3 point) { if (!animatePlaceMoves) return; via.Clear(); via.Add(point); }

        /// <summary>The rest of a model walk its drawing had not reached when it ended (<see cref="ItemWalkView"/>): the next
        /// walk to a place goes along it first — the route's nodes, then the station's entry — not straight through the
        /// walls, whatever its length.</summary>
        public void FinishWalk(System.Collections.Generic.IEnumerable<Vector3> points) { if (!animatePlaceMoves) return; rest.Clear(); rest.AddRange(points); }

        /// <summary>The next walk the model starts (leaving a station) goes out through <paramref name="point"/> first.</summary>
        public void LeaveVia(Vector3 point) { if (animatePlaceMoves) exitVia = point; }

        /// <summary>The way out set by <see cref="LeaveVia"/>, once (null when none).</summary>
        public Vector3? TakeExitVia() { var v = exitVia; exitVia = null; return v; }

        // set by ItemWalkView each frame the item is on foot in the model (a WalkLink): its position is the walk's
        private int drivenFrame = -1;
        private bool drivenMoving;

        /// <summary>The item is on foot in the model this frame (<see cref="ItemWalkView"/> places it): walking, or standing
        /// at a door (<paramref name="moving"/> false).</summary>
        public void DriveWalk(bool moving) { drivenFrame = Time.frameCount; drivenMoving = moving; }

        /// <summary>The clip playing now (null before the first frame in Play).</summary>
        public string State { get; private set; }

        /// <summary>True while the person rides a carrier lain on (a bed, a stretcher: <see cref="ItemCarrier.LyingSocket"/>):
        /// drawn lying, head to the carrier's head end, whatever pose its place sets.</summary>
        public bool Rides => ItemCarrier.LyingSocket(ItemCarrier.Of(gameObject)) != null;

        /// <summary>True while the person sits in a carrier (a wheelchair: <see cref="ItemCarrier.SeatedSocket"/>).</summary>
        public bool RidesSeated => ItemCarrier.SeatedSocket(ItemCarrier.Of(gameObject)) != null;

        /// <summary>The pose drawn now: lying while it <see cref="Rides"/>, seated in a wheelchair, else <see cref="pose"/>.</summary>
        public Pose DrawnPose => Rides ? Pose.Lie : RidesSeated ? Pose.Sit : pose;

        /// <summary>Sets the pose of an item's person, if it has one (the layouts call it).</summary>
        public static void SetPose(GameObject item, Pose p, Object by = null)
        {
            if (item == null) return;
            var a = item.GetComponent<PersonAnimator>();
            if (a == null) return;
            a.pose = p;
            a.PoseSetFrame = Application.isPlaying ? Time.frameCount : -1;
            a.PosedBy = by;
        }

        /// <summary>The frame a layout last posed this person by <see cref="SetPose"/> (playing only; −1 otherwise) and the
        /// element that did (<see cref="PosedBy"/>, null when not given).</summary>
        public int PoseSetFrame { get; private set; } = -1;

        /// <summary>The element that last posed this person (<see cref="SetPose"/>), or null.</summary>
        public Object PosedBy { get; private set; }

        /// <summary>True when an element other than <paramref name="by"/> posed this person in this frame: the element it
        /// just left does not stand it up again (a theatre laid it on its table first).</summary>
        public bool PosedThisFrameByOther(Object by) => PoseSetFrame == Time.frameCount && Application.isPlaying && PosedBy != by;

        /// <summary>The clip for a person's situation (see the class summary); a pure rule, tested in EditMode.</summary>
        public static string ClipFor(Pose pose, bool moving, bool carrying, bool pushing, Work? work, bool handing, bool altIdle)
        {
            if (pose == Pose.Sit) return SitIdle;
            if (pose == Pose.Lie) return LieOnBed;
            if (moving) return pushing ? PushWalk : carrying ? CarryWalk : Walk;
            if (handing) return HandOver;
            if (work.HasValue)
                switch (work.Value)
                {
                    case Work.Examine: return Examine;
                    case Work.Machine: return MachineTend;
                    case Work.Weld: return Weld;
                    case Work.Paint: return Paint;
                    case Work.Assemble: return Assemble;
                    default: return WorkDesk;
                }
            if (carrying && !pushing) return CarryIdle;
            return altIdle ? Idle2 : Idle;
        }

        /// <summary>True when a person walks pushing: a porter (<paramref name="porter"/>, the <see cref="pushes"/> setting)
        /// always, a member whose model pushes its load on the floor (<see cref="UnityVehicleAnimator.PushesLoad"/>: a cage
        /// pusher) while it has one.</summary>
        public static bool Pushing(bool porter, bool carrying, UnityVehicleAnimator mover)
            => porter || (carrying && mover != null && mover.PushesLoad);

        /// <summary>The work at a station, from its model's name (a consultation / bed: Examine; a CNC / inspection /
        /// palletizer / robot cell: Machine; a welding positioner or gantry: Weld; a paint booth: Paint; else Desk).</summary>
        public static Work WorkAt(string modelName)
        {
            string n = modelName ?? "";
            bool Has(string k) => n.IndexOf(k, System.StringComparison.OrdinalIgnoreCase) >= 0;
            if (Has("Consultation") || Has("Bed") || Has("Exam")) return Work.Examine;
            if (Has("Weld")) return Work.Weld;
            if (Has("Paint")) return Work.Paint;
            if (Has("Cnc") || Has("Machine") || Has("Inspection") || Has("Palletizer") || Has("Robot")) return Work.Machine;
            return Work.Desk;
        }

        private void Start()
        {
            mover = GetComponentInParent<UnityVehicleAnimator>();
        }

        // the people in the scene (a door opening for whoever comes near)
        private static readonly System.Collections.Generic.List<PersonAnimator> all = new System.Collections.Generic.List<PersonAnimator>();
        private void OnEnable() => all.Add(this);
        private void OnDisable() => all.Remove(this);

        /// <summary>True when a shown person stands within <paramref name="radius"/> (on the floor) of <paramref name="point"/>.</summary>
        public static bool AnyVisibleNear(Vector3 point, float radius)
        {
            float r2 = radius * radius;
            foreach (var a in all)
            {
                if (a == null) continue;
                Vector3 d = a.transform.position - point; d.y = 0f;
                if (d.sqrMagnitude > r2) continue;
                // its look's renderers, found once when the look was bound (no search per door per frame)
                var shown = a.renderers.Length > 0 ? a.renderers : a.GetComponentsInChildren<Renderer>(false);
                foreach (var r in shown) if (r != null && r.enabled) return true;
            }
            return false;
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || controller == null) return;
            if (!BindShownLook()) return;
            // hidden (e.g. a patient at home drawn as a count): no animation work
            bool visible = false;
            foreach (var r in renderers) if (r != null && r.enabled) { visible = true; break; }
            if (animator.enabled != visible) animator.enabled = visible;
            if (!visible) { hasShown = walking = false; rest.Clear(); return; }   // shown again: where the model puts it

            // speed from the motion of this object (members move along their legs; items are placed by the layouts)
            Vector3 p = transform.position;
            float dt = Time.deltaTime;
            if (hasLast && dt > 0)
            {
                Vector3 d = p - lastPosition; d.y = 0;
                speed = Mathf.Lerp(speed, d.magnitude / dt, 0.3f);
            }
            lastPosition = p; hasLast = true;

            var ex = mover != null ? mover.Executor : null;
            var sim = UnitySimClock.Instance;
            bool paused = sim != null && sim.SimPaused;
            bool driven = drivenFrame == Time.frameCount;
            if (driven) { shown = target = p; targetRotation = transform.rotation; hasShown = true; walking = false; rest.Clear(); }   // a model walk
            else if (mover == null) WalkToPlace(paused ? 0f : dt);
            // a person pushing a carrier (a crew held with its patient, an empty stretcher walked back) walks as it moves
            bool pushingCarrier = mover != null && mover.PushesCarrier;
            bool moving = ex != null ? (ex.CurrentLeg != null || mover.Stepping || pushingCarrier) && speed > 0.05f : driven ? drivenMoving && speed > 0.05f : walking;
            var step = ex?.CurrentStep;
            bool working = ex != null && ex.CurrentLeg == null && step != null && (step.Kind == StepKind.Process || step.Kind == StepKind.Hold) && !pushingCarrier;
            bool carrying = ex != null && (ex.Carried.Count > 0 || pushingCarrier) && !working;   // a station's item held while serving is not carried
            bool handing = ex != null && ex.CurrentLeg == null && step != null && (step.Kind == StepKind.Load || step.Kind == StepKind.Unload);
            Work? work = working ? WorkFor(ex.CurrentTask?.Requester) : (Work?)null;
            bool pushing = Pushing(pushes, carrying, mover);
            // riding a bed or stretcher it lies, wherever it is and however it moves (the carrier glides, it does not walk)
            bool riding = Rides;
            bool seated = !riding && RidesSeated;   // in a wheelchair it sits, rolled or still
            // a member working at a seated staff place (a desk, a consultation) sits
            Pose drawn = riding ? Pose.Lie : seated ? Pose.Sit : walking ? Pose.Stand : pose;
            if (working && mover != null && ServiceRule.StaffPose(mover) == PlacePose.Sit) drawn = Pose.Sit;
            // waiting idle at a seated staff place (a desk of the staff base) it sits too
            else if (!working && !walking && ex != null && ex.CurrentLeg == null && ex.CurrentTask == null
                     && ServiceRule.RestPose(mover) == PlacePose.Sit) drawn = Pose.Sit;
            string clip = ClipFor(drawn, moving && !riding && !seated, carrying, pushing, work, handing && !pushing, (Hash & 1u) == 1u);

            // (re)issue the clip until the Animator is in it: a request in the frame the Animator was added is lost
            var now = animator.GetCurrentAnimatorStateInfo(0);
            if (clip != State || (!animator.IsInTransition(0) && !now.IsName(clip)))
            {
                // a pose change (sitting, lying) is drawn at once — it takes no model time; at high speed any clip change is
                // (a cross-fade would span minutes of model time)
                if (State == null || !now.IsName(State) || ServiceRule.SnapsPoses || PoseClip(clip) || PoseClip(State))
                    animator.Play(clip, 0, Random01());
                else animator.CrossFadeInFixedTime(clip, fade);
                State = clip;
            }
            float pace = mover == null && !driven ? walkSpeed : speed;
            // standing clips at the person's own pace: people side by side never move in step
            animator.speed = paused ? 0f : moving ? Mathf.Clamp(pace / walkCycleMetres, 0.3f, 3f) : 0.88f + 0.24f * Random01();
            if (mover != null) mover.ProceduralLimbs = false;
            Retarget();
            if (visor != null)
            {
                float down = work.HasValue && !moving ? 1f : 0f;
                VisorDown = ServiceRule.SnapsPoses ? down : Mathf.MoveTowards(VisorDown, down, paused ? 0f : dt / VisorSeconds);
                visor.localRotation = VisorTurn(visorRest, VisorDown);
            }
        }

        // ── a welder's visor: up as modelled, down over the face while its wearer works at a station ──────────────────
        private Transform visor;
        private Quaternion visorRest;
        private const float VisorDegrees = 75f, VisorSeconds = 0.4f;   // VISOR_UP of shipyard_people.py

        /// <summary>How far the shown look's visor is down (0 = up, 1 = over the face); 0 for a look without one.</summary>
        public float VisorDown { get; private set; }

        /// <summary>The local rotation of a look's <c>Visor</c> bone, <paramref name="down"/> (0–1) of the way from its rest
        /// (flipped up) to covering the face.</summary>
        public static Quaternion VisorTurn(Quaternion rest, float down) => rest * Quaternion.Euler(VisorDegrees * down, 0f, 0f);

        private void BindVisor()
        {
            if (visor != null) visor.localRotation = visorRest;   // the look left: as modelled, for when it shows again
            visor = null;
            VisorDown = 0f;
            foreach (var t in armature.GetComponentsInChildren<Transform>(true))
                if (t.name == "Visor") { visor = t; visorRest = t.localRotation; break; }
        }

        // ── retarget: the clips are keyed on the operator's rig; every look has its own rest pose ─────────────────────
        [Tooltip("Bones the clips drive and their rest rotations in the clips' rig (written by Build People Animations).")]
        [HideInInspector] public string[] clipBones = new string[0];
        [HideInInspector] public Quaternion[] clipRest = new Quaternion[0];
        [Tooltip("The pelvis (Torso) rest position in the clips' rig (written by Build People Animations).")]
        [HideInInspector] public Vector3 clipPelvis;

        private Transform[] retargetBones = new Transform[0];
        private Quaternion[] retargetFix = new Quaternion[0], written = new Quaternion[0];
        private Transform pelvis;
        private Vector3 pelvisRest, pelvisWritten;
        private static readonly System.Collections.Generic.Dictionary<Transform, (Quaternion[] rot, Vector3 pelvis)> restOf =
            new System.Collections.Generic.Dictionary<Transform, (Quaternion[], Vector3)>();

        /// <summary>Correct the pose the Animator wrote this frame to the shown look's own rest: a clip holds the clips'
        /// rig's local rotations, which on a look of other proportions (another body, the female looks) bend and tilt the
        /// legs — the feet went into the floor. Each bone gets the clip's rotation relative to the clips' rest on its
        /// own rest; the pelvis the clip's offset from the clips' rest, scaled by the look's pelvis height (a shorter leg
        /// drops less over the same angles). A bone the Animator did not write since (the first frame after binding)
        /// is left alone, so a correction is never applied twice.</summary>
        private void Retarget()
        {
            if (animator == null || !animator.enabled) return;
            for (int i = 0; i < retargetBones.Length; i++)
            {
                var t = retargetBones[i];
                if (t == null) continue;
                var q = t.localRotation;
                if (q == written[i]) continue;
                written[i] = t.localRotation = retargetFix[i] * q;
            }
            if (pelvis != null && pelvis.localPosition != pelvisWritten)
                pelvisWritten = pelvis.localPosition = RetargetPelvis(pelvisRest, clipPelvis, pelvis.localPosition);
        }

        /// <summary>A clip's local rotation of a bone (keyed on a rig whose rest is <paramref name="clipRest"/>) on a look whose
        /// rest is <paramref name="lookRest"/>: the same turn from rest.</summary>
        public static Quaternion RetargetRotation(Quaternion lookRest, Quaternion clipRest, Quaternion animated)
            => lookRest * Quaternion.Inverse(clipRest) * animated;

        /// <summary>A clip's pelvis position on a look: the clip's offset from its rig's rest, scaled by the look's pelvis
        /// height over the clip rig's, from the look's rest.</summary>
        public static Vector3 RetargetPelvis(Vector3 lookRest, Vector3 clipRest, Vector3 animated)
        {
            float h = clipRest.magnitude;
            return lookRest + (animated - clipRest) * (h > 1e-4f ? lookRest.magnitude / h : 1f);
        }

        // the look's bones the clips drive and the fix of each (look rest × clips' rest⁻¹), read at its first bind
        private void BindRetarget(Transform root, bool fresh)
        {
            int n = clipBones?.Length ?? 0;
            var bones = new Transform[n];
            var byName = new System.Collections.Generic.Dictionary<string, Transform>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) byName[t.name] = t;
            for (int i = 0; i < n; i++) byName.TryGetValue(clipBones[i], out bones[i]);
            byName.TryGetValue("Torso", out pelvis);
            if (fresh || !restOf.ContainsKey(armature))
            {
                if (!fresh) { retargetBones = new Transform[0]; pelvis = null; return; }   // posed already: no rest to read
                if (restOf.Count > 512)                           // looks rebuilt over a long session: forget the destroyed
                {
                    var gone = new System.Collections.Generic.List<Transform>();
                    foreach (var k in restOf.Keys) if (k == null) gone.Add(k);
                    foreach (var k in gone) restOf.Remove(k);
                }
                var rot = new Quaternion[n];
                for (int i = 0; i < n; i++) rot[i] = bones[i] != null ? bones[i].localRotation : Quaternion.identity;
                restOf[armature] = (rot, pelvis != null ? pelvis.localPosition : Vector3.zero);
            }
            var rest = restOf[armature];
            retargetBones = bones;
            retargetFix = new Quaternion[n];
            written = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                retargetFix[i] = i < (clipRest?.Length ?? 0) ? RetargetRotation(rest.rot[i], clipRest[i], Quaternion.identity)
                                                              : Quaternion.identity;
                written[i] = bones[i] != null ? bones[i].localRotation : Quaternion.identity;
            }
            pelvisRest = rest.pelvis;
            pelvisWritten = pelvis != null ? pelvis.localPosition : Vector3.zero;
            if (clipPelvis.sqrMagnitude < 1e-8f) pelvis = null;  // a driver built before the clips' rest was stored
        }

        private static bool PoseClip(string clip) => clip == SitIdle || clip == LieOnBed;

        // the floor under the place a layout puts the person on now (NoteFloor), and under the place it is shown at
        private float floorNote;
        private int floorFrame = -10;
        private float? shownFloor;
        /// <summary>A place more than this above its floor is raised (a bed, a table): a walk from or to it goes down to the
        /// floor first and up at the end.</summary>
        public const float RaisedAbove = 0.25f;

        /// <summary>The layout that puts this person on a place says where the floor under it is (the height the person would
        /// stand at): a walk between two raised places (a bed, an operating table) goes down to it, walks, and goes up — never
        /// through the air. Called each time the place is written; a person riding a carrier keeps the carrier's heights.</summary>
        public void NoteFloor(float y) { floorNote = y; floorFrame = Time.frameCount; }

        // An item placed somewhere else by the model (a layout, a station) walks there from where it is shown, straight,
        // in at most maxWalkSeconds; small moves (a queue shuffling) and far ones (appearing) are taken at once.
        private void WalkToPlace(float dt)
        {
            Vector3 p = transform.position;
            if (!hasShown) { shown = target = p; targetRotation = transform.rotation; hasShown = true; shownFloor = FloorNow; return; }
            if ((p - shown).sqrMagnitude > 1e-8f && (p - target).sqrMagnitude > 1e-4f)
            {
                target = p;
                targetRotation = transform.rotation;
                // from a raised place down to its floor, and up to a raised one at the end (a person on a carrier rides it)
                float? fromFloor = shownFloor, toFloor = FloorNow;
                shownFloor = toFloor;
                bool riding = Rides || RidesSeated;
                bool down = !riding && fromFloor.HasValue && shown.y - fromFloor.Value > RaisedAbove;
                bool up = !riding && toFloor.HasValue && target.y - toFloor.Value > RaisedAbove;
                float low = Mathf.Min(down ? fromFloor.Value : shown.y, up ? toFloor.Value : target.y);
                // the rest of the model walk, then through the station's entry (a box's door), on the floor
                path.Clear();
                if (down) path.Add(new Vector3(shown.x, low, shown.z));
                bool alongRoute = rest.Count > 0;
                foreach (var v in rest) path.Add(new Vector3(v.x, low, v.z));
                rest.Clear();
                foreach (var v in via) path.Add(new Vector3(v.x, low, v.z));
                via.Clear();
                if (up) path.Add(new Vector3(target.x, low, target.z));
                path.Add(target);
                // the caps read the way as given (a place far away is still reached at once)
                float given = Length(shown, path);
                // a move the model makes in no time goes round the walls when the scene has a walk grid (view only)
                if (!alongRoute) AlongGrid(shown, path, low);
                float dist = Length(shown, path);
                walking = animatePlaceMoves && given > 0.6f && (alongRoute || given < maxWalkDistance);
                // never slower than a person walks in model time: at speed the walk ends before the service it goes to
                if (walking) walkSpeed = Mathf.Max(1.4f, dist / maxWalkSeconds, ModelWalkSpeed * ServiceRule.ModelSecondsPerSecond);
                else { shown = target; path.Clear(); }
                if (!walking) shownFloor = toFloor;
            }
            if (walking)
            {
                Vector3 goal = path.Count > 0 ? path[0] : target;
                Vector3 next = Vector3.MoveTowards(shown, goal, walkSpeed * dt);
                Vector3 dir = goal - shown; dir.y = 0;
                if (dir.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
                shown = next;
                if ((shown - goal).sqrMagnitude < 1e-6f)
                {
                    if (path.Count > 0) path.RemoveAt(0);
                    if (path.Count == 0) { walking = false; transform.rotation = targetRotation; }
                }
            }
            else shown = target;
            transform.position = shown;
        }

        // the floor the layout noted for the place written in this frame or the last one, else unknown
        private float? FloorNow => Time.frameCount - floorFrame <= 1 ? floorNote : (float?)null;

        /// <summary>True when <paramref name="go"/> draws a person: an animated look (<see cref="PersonAnimator"/>), or a skinned
        /// model with the people rig (its <c>Root</c> bone) — a library person FBX used as it is.</summary>
        public static bool IsPersonLook(GameObject go)
        {
            if (go == null) return false;
            if (go.GetComponentInChildren<PersonAnimator>(true) != null) return true;
            if (go.GetComponentInChildren<SkinnedMeshRenderer>(true) == null) return false;
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) if (t.name == "Root") return true;
            return false;
        }

        private static float Length(Vector3 start, System.Collections.Generic.List<Vector3> path)
        {
            float dist = 0f;
            Vector3 from = start;
            foreach (var q in path) { Vector3 d = q - from; d.y = 0; dist += d.magnitude; from = q; }
            return dist;
        }

        // each straight leg of path (from start) replaced by the walk grid's way, when the scene has one
        private static readonly System.Collections.Generic.List<Vector3> gridWay = new System.Collections.Generic.List<Vector3>();
        private static void AlongGrid(Vector3 start, System.Collections.Generic.List<Vector3> path, float y)
        {
            gridWay.Clear();
            Vector3 from = start;
            bool any = false;
            foreach (var q in path)
            {
                Vector3 d = q - from; d.y = 0f;
                if (d.sqrMagnitude > 1f && SceneWalkPaths.Corners(from, q, y, gridWay)) any = true;
                gridWay.Add(q);
                from = q;
            }
            if (!any) return;
            path.Clear();
            path.AddRange(gridWay);
        }

        // the Animator on the armature of the look shown (its child "Root" is where the clips' paths start)
        private bool BindShownLook()
        {
            if (armature != null && armature.gameObject.activeInHierarchy) return animator != null;
            armature = null;
            // no rig found last time: look again only when the hierarchy changed (a look applied), not every frame
            if (unboundHierarchy == transform.hierarchyCount) return false;
            foreach (var t in GetComponentsInChildren<Transform>(false))
                if (t.name == "Root" && t.parent != null && t.parent != transform) { armature = t.parent; break; }
            if (armature == null) { unboundHierarchy = transform.hierarchyCount; return false; }
            unboundHierarchy = -1;
            animator = armature.GetComponent<Animator>();
            bool fresh = animator == null;                       // a new look: its bones are still at rest
            if (fresh) animator = armature.gameObject.AddComponent<Animator>();
            BindRetarget(armature.Find("Root") ?? armature, fresh);
            BindVisor();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            // the look's meshes are siblings of the armature, not below it: culling by renderers would never update it
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            renderers = GetComponentsInChildren<Renderer>(false);
            animator.Rebind();
            State = null;
            return true;
        }

        // per instance: the idle variant and the start of the loop (a waiting line does not move in unison)
        private uint Hash => hash ?? (hash = (uint)UnityCompat.ObjectId(gameObject).GetHashCode()).Value;   // a string per frame before
        private uint? hash;
        private int unboundHierarchy = -1;
        private float Random01() => ((Hash * 2654435761u) % 1000u) / 1000f;

        // a vehicle on a paced line is worked on from beside it; any other station by its model
        private static Work WorkFor(Element station)
            => station?.vElement is UnityPacedLine ? Work.Assemble : WorkAt(ModelName(station));

        // the name of the model a station shows (its StationModel's choice, else its GameObject)
        private static string ModelName(Element station)
        {
            if (!(station?.vElement is Component c) || c == null) return null;
            var sm = c.GetComponent<StationModel>();
            var chosen = sm != null ? sm.Chosen : null;
            return chosen != null ? chosen.name : c.name;
        }
    }
}
