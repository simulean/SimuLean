"""People animation clips.

One clip set for every person: the looks share the operator's MPFB rig and its bone contract (Torso, Leg_L/R,
Shin_L/R, Arm_L/R, Forearm_L/R, CarrySocket — README "Operator"), so the clips are keyed here on the operator rig
(operator.build_preview) and exported as the takes of one armature-only FBX:
Art/Models/Operator/People_Animations.fbx. In Unity (Generic import) the editor tool *Build People Clips* turns
its takes into .anim clips bound below each look's armature object (paths "Root/Torso/…"), and People.controller
plays them (driver: PersonAnimator).

Clips (30 fps, in place, no root motion; loops end where they start):
  Idle, Idle2 (weight shift)      everyone waiting / standing
  Walk (one 1.4 m cycle in 1 s)   walking; the driver scales it to the speed
  CarryIdle, CarryWalk            arms holding the item at CarrySocket
  WorkDesk                        standing at a desk, writing
  Examine                         leaning over a patient, hands forward
  SitIdle                         sitting (pelvis lowered to a 0.46 m seat)
  LieOnBed                        lying on the back (pelvis lowered to the bed top)
  PushWalk                        walking behind a bed / stretcher / wheelchair, hands on its handles (porters)
  HandOver                        reaching forward to give / take something (load and unload steps)
  MachineTend, Weld, Paint        working at a machine panel, welding (knees bent), spray painting
  Assemble                        at a car on a line: leaning in, reaching with one hand then the other

Standing clips are never still: the weight moves from foot to foot (the free knee bends), the head looks round
slowly, the shoulders breathe and the arms sway — a person held in one pose for seconds reads as a statue.

Poses are rotations about armature axes relative to the rest pose (front = -Y, lateral = X, up = Z): a negative
angle about X swings a hanging limb (arm, leg) forward, a positive one leans an upright bone (spine, neck) forward.

Run in an open Blender with MPFB (no --factory-startup):
    blender -b -P Tools/Blender/assets/people_animations.py
or from a session: exec the module, then build_clips(rig) and export(rig, path).
"""
import os
import sys
from math import sin, cos, pi, radians, degrees, atan2, acos

import bpy
from mathutils import Quaternion, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..', '..'))
sys.path.insert(0, os.path.dirname(HERE))
from simulean_library import library_dir, library_roots  # noqa: E402,F401
OUT = os.path.join(library_dir('Operator'), 'People_Animations.fbx')
FPS = 30

# bones keyed in every clip (the others keep their rest pose)
DRIVEN = ['Torso', 'spine_01', 'spine_02', 'spine_03', 'neck_01', 'head', 'clavicle_l', 'clavicle_r',
          'Arm_L', 'Arm_R', 'Forearm_L', 'Forearm_R', 'hand_l', 'hand_r',
          'Leg_L', 'Leg_R', 'Shin_L', 'Shin_R', 'foot_l', 'foot_r', 'ball_l', 'ball_r']

X, Y, Z = Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))
REST_FLEX = 45.0   # the rest pose bends the elbows 45° forward
RELAX = 30.0       # the forearms hang almost straight


def flex(degrees):
    """The forearm rotation for an elbow flexed `degrees` forward (the rest is already 45°)."""
    return REST_FLEX - degrees


def wave(t, phase=0.0, cycles=1.0):
    return sin(2 * pi * (cycles * t + phase))


# ── clips: t in [0, 1) → {bone: [(axis, degrees), …]}, {bone: Vector armature-space offset} ─────────────────

def idle(t, shift=2.0, look=10.0):
    b = 1.8 * wave(t, cycles=3)                       # breathing, three breaths per loop
    s = shift * wave(t)                               # weight from one foot to the other, once a loop
    off = max(0.0, s) / max(shift, 1e-6), max(0.0, -s) / max(shift, 1e-6)   # how free each leg is
    r = {'Torso': [(Y, s), (Z, 2.0 * wave(t, 0.3))],
         'spine_01': [(Y, -0.6 * s)], 'spine_03': [(X, -b), (Z, -1.5 * wave(t, 0.3))],
         'clavicle_l': [(X, 0.8 * b)], 'clavicle_r': [(X, 0.8 * b)],
         # the head looks round slowly (two looks a loop, not in step with the weight)
         'neck_01': [(Z, look * wave(t, 0.1, cycles=2)), (X, 3 + 2 * wave(t, 0.4, cycles=3))],
         'head': [(Z, 0.4 * look * wave(t, 0.15, cycles=2))],
         'Arm_L': [(X, 3 * wave(t, 0.25, cycles=2)), (Y, 2 + s * 0.6)],
         'Arm_R': [(X, -3 * wave(t, 0.6, cycles=2)), (Y, -2 + s * 0.6)],
         'Forearm_L': [(X, RELAX - 4 * wave(t, 0.5, cycles=3))], 'Forearm_R': [(X, RELAX - 4 * wave(t, 0.8, cycles=3))],
         # the free leg: its knee bends and its foot rolls
         'Leg_L': [(Y, -s), (X, -4 * off[1])], 'Leg_R': [(Y, -s), (X, -4 * off[0])],
         'Shin_L': [(X, 9 * off[1])], 'Shin_R': [(X, 9 * off[0])],
         'foot_l': [(X, -4 * off[1])], 'foot_r': [(X, -4 * off[0])]}
    return r, {}                                      # the standing leg stays straight: the pelvis keeps its height


# ── gait: the legs of the walking clips from where the feet are ──────────────────────────────────────────────
# A foot on the floor stays on it, moving back at the walking speed (WALK_CYCLE metres a cycle: what the driver
# matches to the speed), and rolls heel → flat → toes; in the swing it is lifted and carried forward, heel first.
# The hip and knee follow by two-bone IK in the side plane, and the pelvis is as high as the standing leg reaches
# (lowest with both feet down, highest over one straight leg: the walk's bob). Left heel strike at HEEL_L of the
# cycle, so the arms (keyed by phase) swing against the legs.
WALK_CYCLE = 1.4          # m a cycle (PersonAnimator.walkCycleMetres)
STANCE = 0.60             # of the cycle a foot is on the floor
FRONT = 0.30              # m the heel lands in front of the hip
HEEL_L = 0.22             # phase of the left heel strike
LIFT = 0.075              # m the ankle rises in the swing, over its path between the two floor positions
GAIT = {}                 # leg geometry of the rig the clips are keyed on (measure_legs)


def measure_legs(rig):
    """Rest positions (armature space, metres) of the left leg's joints the gait needs."""
    b = rig.data.bones
    hip, knee, ankle = (b[n].head_local.copy() for n in ('Leg_L', 'Shin_L', 'foot_l'))
    ball = b['ball_l'].head_local.copy() if 'ball_l' in b else ankle + Vector((0, -0.13, -ankle.z + 0.02))
    heel = Vector((ankle.x, ankle.y + 0.07, 0.0))          # the shoe's heel edge, on the floor
    yz = lambda v: Vector((v.y, v.z))
    GAIT.clear()
    GAIT.update(side=1.0 if hip.x > 0 else -1.0, hip=yz(hip), knee=yz(knee), ankle=yz(ankle), ball=yz(ball), heel=yz(heel),
                a=(knee - hip).length, b=(ankle - knee).length)
    GAIT['table'] = gait_table()


def _rot(p, c, phi):
    """p turned about c by phi radians, toes up for phi > 0 (front = -y)."""
    d = p - c
    return c + Vector((cos(phi) * d.x + sin(phi) * d.y, -sin(phi) * d.x + cos(phi) * d.y))


def _smooth(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3 - 2 * x)


def foot_at(p):
    """(ankle position, sole pitch in radians, toes up > 0) of a foot at gait phase p (0 = heel strike)."""
    g = GAIT
    v = WALK_CYCLE
    if p < STANCE:
        dy = -FRONT + v * p - (g['heel'].x - g['hip'].x)       # the floor under the heel, moved back
        shift = Vector((dy, 0.0))
        if p < 0.10:                                         # heel strike: toes come down about the heel
            phi = radians(12) * (1 - _smooth(p / 0.10))
            return _rot(g['ankle'] + shift, g['heel'] + shift, phi), phi
        if p < 0.34:                                         # flat
            return g['ankle'] + shift, 0.0
        q = (p - 0.34) / (STANCE - 0.34)                     # heel rises: the foot rolls over the ball
        phi = -radians(38) * q ** 1.4
        return _rot(g['ankle'] + shift, g['ball'] + shift, phi), phi
    s = (p - STANCE) / (1 - STANCE)
    a0, f0 = foot_at(STANCE - 1e-6)
    a1, f1 = foot_at(0.0)
    k = 0.5 - 0.5 * cos(pi * s)
    ankle = a0.lerp(a1, k) + Vector((0.0, LIFT * sin(pi * min(1.0, s * 1.15)) ** 0.8))
    phi = f0 + (f1 - f0) * _smooth(s / 0.8)
    return ankle, phi


def leg_ik(hip, ankle):
    """(thigh, shin) angles from the downward vertical, forward > 0, for the ankle at `ankle` (knee in front)."""
    a, b = GAIT['a'], GAIT['b']
    d = ankle - hip
    n = min(d.length, (a + b) * 0.9995)
    gamma = atan2(-d.x, -d.y)
    beta = acos(max(-1.0, min(1.0, (a * a + n * n - b * b) / (2 * a * n))))
    th = gamma + beta
    knee = hip + Vector((-a * sin(th), -a * cos(th)))
    e = ankle - knee
    return th, atan2(-e.x, -e.y)


def toe_bend(p):
    """The toes' bend (radians, about the ball): flat on the floor while the heel rises, easing in the swing."""
    if p < STANCE:
        return min(0.0, foot_at(p)[1])
    s = (p - STANCE) / (1 - STANCE)
    return foot_at(STANCE - 1e-6)[1] * (1 - _smooth(s / 0.45))


def gait_table(n=60):
    """Per sample of the cycle: the pelvis drop and (thigh, shin, sole) angles of both legs."""
    g = GAIT
    reach = (g['a'] + g['b']) * cos(radians(5))             # a standing knee is never locked straight
    rest_th, rest_sh = leg_ik(g['hip'], g['ankle'])
    rows = []
    for i in range(n):
        t = i / n
        feet = [foot_at((t - HEEL_L) % 1.0), foot_at((t - HEEL_L - 0.5) % 1.0)]
        drop = 0.0
        for (ankle, _), p in zip(feet, ((t - HEEL_L) % 1.0, (t - HEEL_L - 0.5) % 1.0)):
            if p < STANCE:
                dy = ankle.x - g['hip'].x
                top = ankle.y + (reach * reach - dy * dy) ** 0.5 if reach > abs(dy) else ankle.y
                drop = min(drop, top - g['hip'].y)
        rows.append([drop, feet])
    # smooth the pelvis path (a few samples round the cycle): it is the body's mass, it does not jerk
    drops = [r[0] for r in rows]
    sm = [min(drops[i], sum(drops[(i + j) % n] for j in range(-3, 4)) / 7) for i in range(n)]
    sm = [sum(sm[(i + j) % n] for j in (-1, 0, 1)) / 3 for i in range(n)]
    table = []
    for i, ((drop, feet), z) in enumerate(zip(rows, sm)):
        t = i / n
        hip = g['hip'] + Vector((0.0, z))
        legs = []
        for (ankle, phi), p in zip(feet, ((t - HEEL_L) % 1.0, (t - HEEL_L - 0.5) % 1.0)):
            th, sh = leg_ik(hip, ankle)
            legs.append((th - rest_th, sh - rest_sh, phi, toe_bend(p)))
        table.append((z, legs))
    return table


def gait(t):
    """Rotations of the legs and the pelvis drop at cycle time t (interpolated in the table)."""
    table = GAIT['table']
    n = len(table)
    x = (t % 1.0) * n
    i, f = int(x) % n, x - int(x)
    z0, l0 = table[i]
    z1, l1 = table[(i + 1) % n]
    r = {}
    for k, (leg, shin, foot, ball) in enumerate((('Leg_L', 'Shin_L', 'foot_l', 'ball_l'),
                                               ('Leg_R', 'Shin_R', 'foot_r', 'ball_r'))):
        th = l0[k][0] + (l1[k][0] - l0[k][0]) * f
        sh = l0[k][1] + (l1[k][1] - l0[k][1]) * f
        ph = l0[k][2] + (l1[k][2] - l0[k][2]) * f
        r[leg] = [(X, -degrees(th))]                         # − swings the thigh forward
        r[shin] = [(X, degrees(th - sh))]                    # + bends the knee
        r[foot] = [(X, degrees(sh) - degrees(ph))]           # the sole at its pitch
        r[ball] = [(X, degrees(l0[k][3] + (l1[k][3] - l0[k][3]) * f))]   # the toes stay on the floor
    return r, z0 + (z1 - z0) * f


def walk(t, carry=False):
    legs, drop = gait(t)
    r = dict(legs)
    r.update({
        # the hips turn with the leg forward and drop on the swinging side; the shoulders turn against them
        'Torso': [(Z, 6 * wave(t)), (Y, 3 * wave(t, 0.25))], 'spine_01': [(X, 3)],
        'spine_02': [(Z, -6 * wave(t)), (X, 3)], 'spine_03': [(Z, -4 * wave(t))],
        'neck_01': [(Z, 4 * wave(t)), (X, -3)],
    })
    if carry:
        r.update(carry_arms(t, small=True))
    else:
        r['Arm_L'] = [(X, 24 * wave(t, 0.03) - 4), (Y, 4)]
        r['Arm_R'] = [(X, -24 * wave(t, 0.03) - 4), (Y, -4)]
        r['Forearm_L'] = [(X, RELAX - 8 - 18 * max(0.0, -wave(t, 0.06)))]
        r['Forearm_R'] = [(X, RELAX - 8 - 18 * max(0.0, wave(t, 0.06)))]
    # the pelvis rides over the standing leg (the gait's drop) and sways a little towards it
    sway = 0.012 * GAIT['side'] * wave(t, 0.25 - (HEEL_L + 0.30))   # towards the left foot at its mid-stance
    return r, {'Torso': Vector((sway, 0, drop))}


def carry_arms(t, small=False):
    j = 1.5 * wave(t, cycles=2) if small else 0.0
    return {'Arm_L': [(X, -18 + j)], 'Arm_R': [(X, -18 + j)],
            'Forearm_L': [(X, flex(72))], 'Forearm_R': [(X, flex(72))],
            'clavicle_l': [(Z, -4)], 'clavicle_r': [(Z, 4)]}


def carry_idle(t):
    r, loc = idle(t)
    r.update(carry_arms(t))
    return r, loc


def work_desk(t):
    w = wave(t, cycles=4)                             # the writing hand
    return {'spine_02': [(X, 6)], 'spine_03': [(X, 4)], 'neck_01': [(X, 14)], 'head': [(X, 8), (Z, 3 * wave(t))],
            'Arm_L': [(X, -14), (Z, -6)], 'Forearm_L': [(X, flex(78))],
            'Arm_R': [(X, -20 + 2 * w), (Z, 6)], 'Forearm_R': [(X, flex(70 + 3 * w))],
            'hand_r': [(Z, 8 * wave(t, cycles=8))]}, {}


def examine(t):
    a, b = wave(t, cycles=2), wave(t, 0.3, cycles=3)
    return {'Torso': [(X, 4)], 'spine_02': [(X, 9)], 'spine_03': [(X, 7)], 'neck_01': [(X, 16)],
            'head': [(Z, 5 * wave(t))],
            'Arm_L': [(X, -26 + 4 * a), (Z, -8)], 'Forearm_L': [(X, flex(58 + 6 * b))],
            'Arm_R': [(X, -30 - 4 * b), (Z, 8)], 'Forearm_R': [(X, flex(52 - 6 * a))]}, {}


def sit_idle(t):
    b = 1.0 * wave(t, cycles=2)
    return ({'Leg_L': [(X, -86), (Y, -4)], 'Leg_R': [(X, -86), (Y, 4)],
             'Shin_L': [(X, 88)], 'Shin_R': [(X, 88)],
             'spine_01': [(X, -4)], 'spine_03': [(X, -b)], 'neck_01': [(X, 6), (Z, 6 * wave(t, 0.2))],
             'Arm_L': [(X, -14)], 'Arm_R': [(X, -14)], 'Forearm_L': [(X, flex(52))], 'Forearm_R': [(X, flex(52))]},
            {'Torso': Vector((0, 0.06, -0.47))})


def lie_on_bed(t):
    b = 0.8 * wave(t, cycles=2)
    return ({'Torso': [(X, -90)], 'spine_03': [(X, -b)], 'neck_01': [(X, 14)],
             'Arm_L': [(X, -4), (Y, 6)], 'Arm_R': [(X, -4), (Y, -6)], 'Forearm_L': [(X, flex(2))], 'Forearm_R': [(X, flex(2))]},
            {'Torso': Vector((0, 0.15, -0.72))})   # pelvis 15 cm towards the head: the feet end on a 1.8 m couch


def push_walk(t):
    """Walking behind a bed / stretcher / wheelchair: hands on the handles at hip-chest height, leaning a little."""
    r, loc = walk(t)
    r.update({'spine_01': [(X, 5)], 'spine_02': [(Z, -2 * wave(t)), (X, 4)],
              'Arm_L': [(X, -38), (Z, -4)], 'Arm_R': [(X, -38), (Z, 4)],
              'Forearm_L': [(X, flex(40))], 'Forearm_R': [(X, flex(40))]})
    return r, loc


def hand_over(t):
    """Handing something over (or taking it): the right arm reaching forward and back once a loop."""
    k = 0.5 - 0.5 * cos(2 * pi * t)                   # 0 → 1 → 0
    r, loc = idle(t)
    r.update({'spine_02': [(X, 4 * k)], 'Arm_R': [(X, -20 - 45 * k)], 'Forearm_R': [(X, flex(60 - 45 * k))],
              'neck_01': [(X, 8)]})
    return r, loc


def assemble(t):
    """At a car on a line: leaning in, the right hand reaching in and back, then the left; the head following."""
    kr = max(0.0, wave(t)) ** 1.5                     # right reach, first half of the loop
    kl = max(0.0, -wave(t)) ** 1.5                    # left reach, second half
    lean = 10 + 6 * (kr + kl)
    s = 2.0 * wave(t, 0.25)
    return ({'Torso': [(X, 3), (Y, s), (Z, 6 * (kr - kl))], 'spine_01': [(X, lean * 0.4)],
             'spine_02': [(X, lean * 0.6), (Z, 4 * (kr - kl))], 'spine_03': [(X, lean * 0.4)],
             'neck_01': [(X, 10 + 4 * (kr + kl)), (Z, 8 * (kr - kl))],
             'Arm_R': [(X, -30 - 38 * kr), (Z, 6)], 'Forearm_R': [(X, flex(70 - 45 * kr))],
             'Arm_L': [(X, -30 - 38 * kl), (Z, -6)], 'Forearm_L': [(X, flex(70 - 45 * kl))],
             'hand_r': [(Z, 10 * wave(t, cycles=6) * kr)], 'hand_l': [(Z, 10 * wave(t, cycles=6) * kl)],
             'Leg_L': [(X, -6), (Y, -s)], 'Leg_R': [(X, -6), (Y, -s)], 'Shin_L': [(X, 10)], 'Shin_R': [(X, 10)]},
            {'Torso': Vector((0, 0.02, -0.03))})


def machine_tend(t):
    """At a machine panel: both hands up at the controls, small presses."""
    a, b = wave(t, cycles=3), wave(t, 0.4, cycles=2)
    return {'spine_02': [(X, 4)], 'neck_01': [(X, 6), (Z, 4 * wave(t))],
            'Arm_L': [(X, -34 + 3 * b), (Z, -6)], 'Forearm_L': [(X, flex(88))],
            'Arm_R': [(X, -40 - 4 * a), (Z, 6)], 'Forearm_R': [(X, flex(84 + 6 * a))]}, {}


def weld(t):
    """Welding: knees bent, leaning over the work, the torch hand steady forward-down, the other guiding."""
    j = 1.2 * wave(t, cycles=4)
    return ({'Leg_L': [(X, -28)], 'Leg_R': [(X, -28)], 'Shin_L': [(X, 40)], 'Shin_R': [(X, 40)],
             'foot_l': [(X, -10)], 'foot_r': [(X, -10)],
             'spine_01': [(X, 10)], 'spine_02': [(X, 12)], 'neck_01': [(X, 18)],
             'Arm_R': [(X, -48 + j)], 'Forearm_R': [(X, flex(30))],
             'Arm_L': [(X, -40), (Z, -10)], 'Forearm_L': [(X, flex(50))]},
            {'Torso': Vector((0, 0.08, -0.10))})


def paint(t):
    """Spray painting: the right arm sweeping side to side at chest height, the body following a little."""
    w = wave(t, cycles=2)
    return {'Torso': [(Z, 6 * w)], 'spine_02': [(Z, 6 * w), (X, 3)],
            'Arm_R': [(X, -62), (Y, 18 * w)], 'Forearm_R': [(X, flex(20))],
            'Arm_L': [(X, -10)], 'Forearm_L': [(X, flex(30))]}, {}


CLIPS = {
    'Idle': (240, lambda t: idle(t)),
    'Idle2': (300, lambda t: idle(t, shift=3.5, look=16.0)),
    'Walk': (30, lambda t: walk(t)),
    'CarryIdle': (180, carry_idle),
    'CarryWalk': (30, lambda t: walk(t, carry=True)),
    'WorkDesk': (120, work_desk),
    'Examine': (120, examine),
    'SitIdle': (120, sit_idle),
    'LieOnBed': (120, lie_on_bed),
    'PushWalk': (30, push_walk),
    'HandOver': (60, hand_over),
    'MachineTend': (120, machine_tend),
    'Assemble': (150, assemble),
    'Weld': (120, weld),
    'Paint': (60, paint),
}


# ── keying ────────────────────────────────────────────────────────────────────────────────────────────────────

def pose(rig, rotations, offsets):
    """Rotations about armature axes and armature-space offsets, both relative to the rest pose."""
    for name in DRIVEN:
        pb = rig.pose.bones.get(name)
        if pb is None:
            continue
        rest = pb.bone.matrix_local.to_quaternion()
        q = Quaternion()
        for axis, deg in rotations.get(name, []):
            q = Quaternion(axis, radians(deg)) @ q
        pb.rotation_mode = 'QUATERNION'
        pb.rotation_quaternion = rest.inverted() @ q @ rest
        off = offsets.get(name)
        pb.location = (pb.bone.matrix_local.to_3x3().inverted() @ off) if off is not None else Vector()


def build_clips(rig):
    """One action per clip (fake user, so the FBX exporter writes each as a take)."""
    scene = bpy.context.scene
    scene.render.fps = FPS
    measure_legs(rig)
    rig.animation_data_create()
    actions = []
    for name, (frames, fn) in CLIPS.items():
        old = bpy.data.actions.get(name)
        if old is not None:
            bpy.data.actions.remove(old)
        act = bpy.data.actions.new(name)
        act.use_fake_user = True
        rig.animation_data.action = act
        for f in range(0, frames + 1, 2):
            rotations, offsets = fn((f % frames) / frames)
            pose(rig, rotations, offsets)
            for n in DRIVEN:
                pb = rig.pose.bones.get(n)
                if pb is None:
                    continue
                pb.keyframe_insert('rotation_quaternion', frame=f, group=n)
                pb.keyframe_insert('location', frame=f, group=n)
        act.frame_range = (0, frames)
        actions.append(act)
    rig.animation_data.action = None
    pose(rig, {}, {})
    print(f'[people_animations] {len(actions)} clips:', ', '.join(a.name for a in actions))
    return actions


def export(rig, path=OUT):
    """The armature with every action as a take (no meshes: the looks have their own)."""
    if bpy.context.object is not None and bpy.context.object.mode != 'OBJECT':
        bpy.ops.object.mode_set(mode='OBJECT')
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={'ARMATURE'},
                             add_leaf_bones=False, bake_anim=True, bake_anim_use_all_actions=True,
                             bake_anim_use_nla_strips=False, bake_anim_force_startend_keying=True,
                             bake_anim_simplify_factor=0.0, bake_anim_step=1.0,
                             apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z',
                             axis_up='Y', primary_bone_axis='Y', secondary_bone_axis='X',
                             use_armature_deform_only=False, path_mode='STRIP')
    print(f'[people_animations] exported {path}')


def main():
    sys.path.insert(0, HERE)
    sys.path.insert(0, os.path.dirname(HERE))
    import importlib.util
    spec = importlib.util.spec_from_file_location('sl_operator', os.path.join(HERE, 'operator.py'))
    op = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(op)
    objs = op.build_preview('M', helmet=False)
    rig = next(o for o in objs if o.type == 'ARMATURE')
    build_clips(rig)
    export(rig)


if __name__ == '__main__':
    main()
