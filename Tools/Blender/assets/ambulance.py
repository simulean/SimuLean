"""
SimuLean asset: box-body ambulance (patient transport on a van chassis) for the emergency department: it reverses
into its bay, unfolds its tail-lift, opens its rear doors, and the crew rolls the stretcher onto the platform, which
lowers it level to the ground.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/ambulance.py -- [--bake 4096] [--save 2048]
            [--no-render] [--quick] [--cpu] [--look | --baked] [--out DIR]

    --look     no bake: LODs with the source materials, the spec check against specs/Ambulance.json (exit code 1 on
               a miss) and one contact sheet (simulean_look): the standard views with the doors closed, then the
               tail-lift unfolded up and down, the doors open 270 deg and the stretcher inside and on the platform
    --baked    after a bake: the baked textures per LOD at 5 m and 25 m (simulean_look)
    --out DIR  every output (maps, FBX, .blend, sheets) into DIR instead of the repository folders

Outputs
    Assets/SimuLean.Unity/Art/Models/Ambulance/Ambulance.fbx   (+ 5 PNG maps)
    Tools/Blender/build/Ambulance.blend                         (source, regenerable)

Real-world reference: box-body ambulances on 3.5-5 t van chassis -- a bonneted van cab, a 4.4 m insulated patient
box wider and taller than the cab, twin rear wheels, two rear doors hinged on the outer corners that swing round
against the sides, a sill about 0.7 m above the ground and a column tail-lift whose platform folds up behind the
doors; side door on the kerb side, lockers on the
other, a light bar over the cab, an air-conditioning unit on the roof.  Generic design: white body, a plain
fluorescent-yellow reflective band at belt height and a thin red line under the roof, no text, no emblem, no pattern of
any one country's service.

Frame as the vehicles: authored front = -Y (Unity +Z = the travel direction), +Z up (Unity +Y), origin on the floor
at the footprint centre.  Overall 6.50 x 2.30 (box) x 2.75 m; 2.62 m over the mirrors.

Animation hierarchy (Unity names; every name is a bare Transform with <name>_LOD0/1/2 meshes under it):
    Ambulance                root, on the floor at the footprint centre
    |- Body                  cab, box, glazing, lamps, bands, chassis, interior (static)
    |- Steer_FL / Steer_FR   front steering knuckles, pivot on the wheel centre: rotate about local Y to steer
    |   '- Wheel_FL / _FR    front wheels, r 0.36: spin about local X
    |- Wheel_RL / Wheel_RR   rear twin wheels (one node per side), r 0.36: spin about local X
    |- RearDoors             group on the door hinge line (0, 0.725, -3.124); no mesh
    |   |- RearDoor_L        left leaf (Unity -X), hinge (-1.16, 0.725, -3.124): rotate about local Y 0 .. +270 deg
    |   '- RearDoor_R        right leaf (Unity +X), hinge (+1.16, 0.725, -3.124): rotate about local Y 0 .. -270 deg
    |                        (open, each leaf lies back against its side of the box, 2.42 m over the doors)
    |- TailLift              the lift carriage on the two rear columns, pivot on the platform hinge (0, 0.70, -3.15):
    |   |                    translate along local Y 0 (deck at the 0.70 sill) .. -0.69 (deck 10 mm above the floor)
    |   |- Platform          inner leaf (1.10 m) of the 2.15 x 1.60 m deck, upright behind the closed doors (as
    |   |   |                modelled), hinge (0, 0.70, -3.15): rotate about local X 0 .. -90 deg to lay it level
    |   |   '- PlatformTip   outer leaf (1.05 m, bevelled roll-off lip), folded down behind the inner one, hinge on
    |   |                    the fold (0, 1.80, -3.20): rotate about local X 0 .. +180 deg (unfold it first)
    |   '- UnloadSocket      the stretcher's floor point at the deck centre (0, 0.70, -4.225), riding down with it
    '- RiderSocket         the lying patient on the stretcher inside (0, 1.59, -1.70): the hospital stretcher's
                             patient point on a stretcher standing on the box floor head forward
Order of the hand-over (the bay view): unfold PlatformTip, then Platform (at the sill), open the doors, roll the stretcher wholly onto
the deck (foot first, -Z), lower the TailLift, roll the stretcher off over the bevelled outer lip.
"""

import os
import sys
import argparse
import time
from math import radians, degrees, atan2, sin, cos, asin, pi, sqrt

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
import station_parts as SP                  # noqa: E402
import hospital_parts as HP                 # noqa: E402
import stretcher as ST                      # noqa: E402
from simulean_kit import V, Part, rrect, circle, finish  # noqa: E402

NAME = 'Ambulance'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir(NAME)
BUILD_DIR = os.path.join(KIT, 'build')

# ---------------------------------------------------------------- dimensions (metres, authored frame)
LENGTH = L.value(NAME, 'overall_length')
BOX_W = L.value(NAME, 'body_width')
TOP = L.value(NAME, 'highest_point')
_unload = L.socket(NAME, 'UnloadSocket')            # Unity (x, y, z)
SILL = L.value(NAME, 'sill_height')                 # box floor; the tail-lift deck when up
PLAT_D = L.value(NAME, 'platform_depth')            # tail-lift deck: depth (holds the whole stretcher), width
PLAT_W = L.value(NAME, 'platform_width')
LIFT = L.value(NAME, 'lift_travel')                 # deck 0.70 -> 0.01 (not flush: no coplanar face with the floor)
WB = L.value(NAME, 'wheelbase')
WR = L.value(NAME, 'wheel_radius')

PLAT_T = 0.05                                       # deck thickness
PLAT_IN = 1.10                                      # inner leaf (Platform); the tip leaf (PlatformTip) is the rest
Y_LIFT = LENGTH / 2 - 2 * PLAT_T                    # platform hinge line (the folded pair's rear face is the rear end)
Y_FRONT, Y_DOOR = -LENGTH / 2, Y_LIFT - 0.026       # front plate .. rear door outer face (the folded deck's side
                                                    # kerbs clear it)
DOOR_T = 0.05
Y_REAR = Y_DOOR - DOOR_T                            # rear face of the box (door inner face when closed)
HB = BOX_W / 2
BOX_FRONT = -1.22                                   # box front wall (the cab tucks under it)
BOX_BOT, BOX_TOP = 0.62, TOP - 0.09                 # box shell underside, roof
IN_HW, IN_TOP, IN_FRONT = HB - 0.06, BOX_TOP - 0.08, BOX_FRONT + 0.10
IN_BOT = SILL - 0.015                               # inner skin under the floor slab
FRAME_D = 0.10                                      # rear portal depth
OPEN_W, OPEN_TOP = 2.10, 2.46                       # door opening (the stretcher's passage)
Y_FA = -2.35                                        # front axle
Y_RA = Y_FA + WB                                    # rear axle
FX, RX_IN, RX_OUT = 0.88, 0.76, 0.985               # wheel centre x: front, rear inner / outer twin
RX = (RX_IN + RX_OUT) / 2
HX = HB + 0.01                                      # door hinge axis x
DOOR_Z0, DOOR_Z1 = SILL + 0.025, OPEN_TOP + 0.04    # door leaf bottom (clears the unfolded deck's kerbs) / top
Y_UNLOAD = Y_LIFT + PLAT_D / 2                      # deck centre
Y_FOLD = Y_LIFT + PLAT_IN                           # the leaves' fold line (deployed), on the deck underside
COL_X = (0.88, 0.96)                                # tail-lift columns (x span), beside the bumper
KERB = 0.012                                        # deck side kerbs
Y_STR = 1.65                                        # stretcher centre inside (head forward)
_st_pat = ST.NODES['RiderSocket'][0]              # the stretcher's patient point (its own frame)
PATIENT = (0.0, Y_STR - _st_pat[1], SILL + _st_pat[2])   # turned 180 deg: its -y offset becomes +y

# cab cross-sections: (y, bottom, top, width, top radius, bottom radius); the windscreen is planar between the
# -2.35 and -1.65 rings (the -2.00 ring lies on it)
_WS0, _WS1 = (-2.35, 1.30), (-1.65, 2.22)


def _ws_z(y):
    return _WS0[1] + (y - _WS0[0]) * (_WS1[1] - _WS0[1]) / (_WS1[0] - _WS0[0])


CAB = [(-3.22, 0.52, 0.90, 1.84, 0.10, 0.05),
       (-3.15, 0.44, 1.00, 1.96, 0.12, 0.05),
       (-3.00, 0.40, 1.10, 2.02, 0.12, 0.05),
       (-2.70, 0.40, 1.19, 2.05, 0.12, 0.05),
       (_WS0[0], 0.40, _WS0[1], 2.05, 0.12, 0.05),
       (-2.00, 0.40, _ws_z(-2.00), 2.05, 0.12, 0.05),
       (_WS1[0], 0.40, _WS1[1], 2.05, 0.12, 0.05),
       (-1.50, 0.40, 2.31, 2.05, 0.12, 0.05),
       (BOX_FRONT + 0.02, 0.40, 2.33, 2.05, 0.12, 0.05)]
CAB_HW = 2.05 / 2

MATS = {}
MEAS = {}


def build_materials():
    MATS.update(HP.materials(M))
    MATS.update({
        'Paint': M.paint('Paint', (0.80, 0.80, 0.78), rough=0.30, wear=0.15, dirt=0.35),
        'Band': M.paint('Band', (0.72, 0.78, 0.02), rough=0.25, wear=0.1, dirt=0.3),
        'Red': M.paint('Red', (0.50, 0.02, 0.02), rough=0.30, wear=0.1, dirt=0.3),
        'Trim': M.plastic('Trim', color=(0.035, 0.036, 0.038), rough=0.6),
        'Chassis': M.paint('Chassis', (0.025, 0.026, 0.028), rough=0.5, wear=0.5),
        'Glass': M.glass('Glass'),
        'Mirror': M.mirror('Mirror'),
        'Alu': M.dark_steel('Alu', color=(0.55, 0.56, 0.57), rough=0.35, metal=0.9),
        'Tread': M.tread_plate('Tread'),
        'Tyre': M.tire('Tyre', WR - 0.003, lugs=40, chevron=4.0),
        'Rim': M.paint('Rim', (0.42, 0.43, 0.44), rough=0.35, wear=0.3),
        'LensClear': M.lens('LensClear', (0.90, 0.90, 0.86), emit=0.3),
        'LensRed': M.lens('LensRed', (0.70, 0.03, 0.02), emit=0.3),
        'LensAmber': M.lens('LensAmber', (0.85, 0.36, 0.02), emit=0.3),
        'LensBlue': M.lens('LensBlue', (0.03, 0.12, 0.78), emit=0.3),
        'Inner': M.paint('Inner', (0.62, 0.64, 0.64), rough=0.45, wear=0.05, dirt=0.2),
        'Floor': M.plastic('Floor', color=(0.16, 0.20, 0.22), rough=0.6, grain=0.1),
    })


# =============================================================================
# helpers
# =============================================================================

def boolean(ob, cutters):
    """Difference with the EXACT solver; the cut faces take the cutter's material (material_mode TRANSFER)."""
    for c in cutters:
        m = ob.modifiers.new('bool', 'BOOLEAN')
        m.operation = 'DIFFERENCE'
        m.solver = 'EXACT'
        if hasattr(m, 'material_mode'):
            m.material_mode = 'TRANSFER'
        m.object = c
        c.hide_render = True
        c.hide_set(True)
        K.apply_modifiers(ob)
    for c in cutters:
        bpy.data.objects.remove(c, do_unlink=True)


def cutter(fn):
    p = Part('cutter', bevel=False)
    fn(p)
    return p.build(MATS)


def mk(name, fn, bevel=0.003, seg=1, cut=None, texel=None):
    p = Part(name, texel=texel)
    fn(p)
    ob = p.build(MATS)
    if cut:
        boolean(ob, [cutter(c) for c in cut])
    finish(ob, bevel, seg, 40, 40)
    return ob


def section_ring(y, w, h, cz, radii, seg=4):
    return [V((u, y, v)) for u, v in rrect(w, h, 0.05, seg, 0.0, cz, radii=radii)]


def panel(p, corners, n, off, thick, mat):
    """A thin closed plate on a surface: corners (a loop on the surface), n its outward normal; the outer face off
    along n, the inner off - thick."""
    n = V(n).normalized()
    outer = [V(c) + n * off for c in corners]
    inner = [V(c) + n * (off - thick) for c in corners]
    k = len(corners)
    faces = [tuple(range(k)), tuple(range(2 * k - 1, k - 1, -1))]
    for i in range(k):
        j = (i + 1) % k
        faces.append((i, j, k + j, k + i))
    p.add(outer + inner, faces, mat)


def side_slab(p, s, x_face, y0, y1, z0, z1, mat, t=0.004):
    """A strip on a side face x = s * x_face, t proud of it."""
    a, b = s * x_face, s * (x_face + t)
    p.box_minmax((min(a, b), y0, z0), (max(a, b), y1, z1), mat)


def arch_flare(p, s, x, yc, r, z_min, mat='Trim'):
    """A round flare tube following a wheel arch on the side x = s * x, above z_min."""
    a0 = asin(max(-1.0, min(1.0, (z_min - WR) / r)))
    pts = []
    for k in range(13):
        a = a0 + (pi - 2 * a0) * k / 12
        pts.append((s * x, yc + r * cos(a), WR + r * sin(a)))
    p.sweep(pts, circle(0.022, 6), mat, side=(1, 0, 0))


def wheel(p, cx, cy, s, nuts=True):
    """225/75 R16 on a steel disc wheel, centre (cx, cy, WR), axle along X, the dished face towards s * X."""
    prof = [(-0.06, 0.0), (-0.06, 0.06), (-0.07, 0.17), (-0.085, 0.20), (-0.105, 0.215), (-0.11, 0.25),
            (-0.105, 0.32), (-0.08, 0.352), (0.0, WR), (0.08, 0.352), (0.105, 0.32), (0.11, 0.25), (0.105, 0.215),
            (0.085, 0.20), (0.07, 0.18), (0.045, 0.17), (0.03, 0.09), (0.05, 0.065), (0.05, 0.0)]
    mats = ['Rim'] * 4 + ['Tyre'] * 10 + ['Rim'] * 4
    p.lathe([(s * t, r) for t, r in prof], 20, 'Rim', center=(cx, cy, WR), axis='X', mats=mats,
            cap0=False, cap1=False)
    if nuts:
        with p.no_bevel():
            for k in range(6):
                a = 2 * pi * k / 6
                c = V((cx, cy + 0.075 * cos(a), WR + 0.075 * sin(a)))
                p.cylinder(c + V((s * 0.048, 0, 0)), c + V((s * 0.066, 0, 0)), 0.013, 'Chrome', n=6)
            p.cylinder((cx + s * 0.050, cy, WR), (cx + s * 0.072, cy, WR), 0.035, 'Chrome', n=10)


# =============================================================================
# body
# =============================================================================

def arch_cut(yc, r, x0, x1):
    def f(p):
        for s in (1, -1):
            p.cylinder((s * x0, yc, WR), (s * x1, yc, WR), r, 'Trim', n=28)
    return f


def build_box_shell():
    """The patient box: one closed cup (outer skin, rear portal, inner skin) so the interior shows through the open
    doors; rear wheel arches cut through it."""
    out_r = (0.10, 0.10, 0.03, 0.03)
    hb, cz_out = BOX_TOP - BOX_BOT, (BOX_TOP + BOX_BOT) / 2
    hi, cz_in = IN_TOP - IN_BOT, (IN_TOP + IN_BOT) / 2
    ho, cz_op = OPEN_TOP - SILL, (OPEN_TOP + SILL) / 2
    MEAS['opening'] = (OPEN_W, ho)

    def f(p):
        rings = [section_ring(BOX_FRONT, BOX_W, hb, cz_out, out_r),
                 section_ring(Y_REAR, BOX_W, hb, cz_out, out_r),
                 section_ring(Y_REAR, OPEN_W, ho, cz_op, (0.03,) * 4),
                 section_ring(Y_REAR - FRAME_D, OPEN_W, ho, cz_op, (0.03,) * 4),
                 section_ring(Y_REAR - FRAME_D, 2 * IN_HW, hi, cz_in, (0.05,) * 4),
                 section_ring(IN_FRONT, 2 * IN_HW, hi, cz_in, (0.05,) * 4)]
        p.loft(rings, 'Paint', band_mats=['Paint', 'Trim', 'Trim', 'Inner', 'Inner'], cap_mat='Paint')
    ob = mk('BoxShell', f, bevel=0.02, seg=2, cut=[arch_cut(Y_RA, 0.46, 0.50, 1.40)], texel=0.6)
    lo, hi_ = L.bounds([ob])
    MEAS['box_width'] = float(hi_[0] - lo[0])
    return ob


def build_cab():
    def f(p):
        rings = [section_ring(y, w, zt - zb, (zt + zb) / 2, (rt, rt, rb, rb)) for y, zb, zt, w, rt, rb in CAB]
        p.loft(rings, 'Paint', cap_mat='Paint')
    return mk('Cab', f, bevel=0.01, seg=2, cut=[arch_cut(Y_FA, 0.44, 0.50, 1.20)], texel=0.8)


def build_glazing():
    def f(p):
        # windscreen on the planar slope between the -2.35 and -1.65 rings
        t = V((0, _WS1[0] - _WS0[0], _WS1[1] - _WS0[1])).normalized()
        n = V((0, -t.z, t.y))
        yb, yt = -2.31, -1.70
        panel(p, [(0.86, yb, _ws_z(yb)), (0.84, yt, _ws_z(yt)), (-0.84, yt, _ws_z(yt)), (-0.86, yb, _ws_z(yb))],
              n, 0.006, 0.012, 'Glass')
        for s in (1, -1):                                                   # cab side windows
            panel(p, [(s * CAB_HW, -2.12, 1.42), (s * CAB_HW, -1.30, 1.42), (s * CAB_HW, -1.30, 2.00),
                      (s * CAB_HW, -1.70, 2.00)], (s, 0, 0), 0.005, 0.012, 'Glass')
            wins = [(-0.80, 0.40)] if s > 0 else [(0.35, 1.45), (-0.85, -0.25)]   # box sides; kerb door
            for y0, y1 in wins:                                                 # tinted glass in a rubber frame
                panel(p, [(s * HB, y0 - 0.03, 1.55), (s * HB, y1 + 0.03, 1.55), (s * HB, y1 + 0.03, 2.21),
                          (s * HB, y0 - 0.03, 2.21)], (s, 0, 0), 0.006, 0.012, 'Trim')
                panel(p, [(s * HB, y0, 1.58), (s * HB, y1, 1.58), (s * HB, y1, 2.18), (s * HB, y0, 2.18)],
                      (s, 0, 0), 0.009, 0.006, 'Glass')
        panel(p, [(-0.88, BOX_FRONT, 2.36), (0.88, BOX_FRONT, 2.36), (0.88, BOX_FRONT, 2.50),
                  (-0.88, BOX_FRONT, 2.50)], (0, -1, 0), 0.004, 0.010, 'Red')  # red line over the cab
    return mk('Glazing', f, bevel=0.002, texel=0.7)


HEAD_Z = 0.81                                        # headlamp centre height
HEAD_PATH = [(0.55, -3.222), (0.86, -3.222), (0.925, -3.205), (0.965, -3.165), (0.99, -3.11), (1.007, -3.03)]


def _rect(a0, a1, b0, b1):
    return [(a0, b0), (a1, b0), (a1, b1), (a0, b1)]


def headlamp(p, s):
    """Wrap-round headlamp on the side s: a dark recessed housing following the nose into the wing, a clear lens with
    two chrome reflector bowls and projector lenses on the front, the amber indicator on the wrap."""
    def on(pts):
        q = [(s * x, y, HEAD_Z) for x, y in pts]
        return q if s > 0 else q[::-1]                      # keep the section's normal pointing outwards
    p.sweep(on(HEAD_PATH), _rect(-0.072, 0.072, -0.03, 0.004), 'Trim', side=(0, 0, 1))
    p.sweep(on(HEAD_PATH[:3]), _rect(-0.058, 0.058, -0.02, 0.008), 'LensClear', side=(0, 0, 1))
    p.sweep(on(HEAD_PATH[2:]), _rect(-0.050, 0.050, -0.02, 0.008), 'LensAmber', side=(0, 0, 1))
    for x in (0.63, 0.78):
        p.cylinder((s * x, -3.226, HEAD_Z), (s * x, -3.236, HEAD_Z), 0.048, 'Chrome', n=16)   # reflector bowl rim
        p.cylinder((s * x, -3.236, HEAD_Z), (s * x, -3.240, HEAD_Z), 0.030, 'Glass', n=14)    # projector lens


def build_cab_trim():
    def f(p):
        # front bumper, grille, lamps, plate
        p.extrude(rrect(0.22, 0.24, 0.06, 4, -3.125, 0.42), 'X', -1.00, 1.00, 'Trim')
        p.box_minmax((-0.50, -3.235, 0.64), (0.50, -3.17, 0.88), 'Trim')
        for k in range(4):
            z = 0.67 + 0.055 * k
            p.box_minmax((-0.48, -3.243, z), (0.48, -3.23, z + 0.018), 'Grey')
        p.box_minmax((-0.26, -3.25, 0.36), (0.26, -3.235, 0.47), 'Paint')        # blank plate
        for z0, z1 in ((0.875, 0.895), (0.625, 0.645)):                               # grille surround
            p.box_minmax((-0.53, -3.245, z0), (0.53, -3.17, z1), 'Chrome')
        for s in (1, -1):
            p.box_minmax((min(s * 0.51, s * 0.53), -3.245, 0.625), (max(s * 0.51, s * 0.53), -3.17, 0.895), 'Chrome')
            headlamp(p, s)
            p.cylinder((s * 0.72, -3.238, 0.42), (s * 0.72, -3.20, 0.42), 0.045, 'LensClear', n=12)  # fog lamps
            # mirrors: arm, housing, glass on the rear face
            p.box_minmax((min(s * CAB_HW, s * 1.18), -2.19, 1.55), (max(s * CAB_HW, s * 1.18), -2.15, 1.59), 'Trim')
            p.box_minmax((min(s * CAB_HW, s * 1.18), -2.19, 1.70), (max(s * CAB_HW, s * 1.18), -2.15, 1.74), 'Trim')
            p.extrude(rrect(0.10, 0.42, 0.03, 3, -2.17, 1.61), 'X', min(s * 1.16, s * 1.31), max(s * 1.16, s * 1.31),
                      'Trim')
            p.box_minmax((min(s * 1.175, s * 1.295), -2.121, 1.42), (max(s * 1.175, s * 1.295), -2.116, 1.80),
                         'Mirror')
            # cab door seams, handle, step, side indicator
            for y0, y1, z0, z1 in ((-2.215, -2.205, 0.50, 1.38), (-1.31, -1.30, 0.45, 2.03), (-2.21, -1.30, 0.45, 0.46)):
                side_slab(p, s, CAB_HW, y0, y1, z0, z1, 'Trim', 0.003)
            side_slab(p, s, CAB_HW, -1.52, -1.38, 1.22, 1.26, 'Trim', 0.02)
            p.box_minmax((min(s * 0.92, s * 1.06), -2.10, 0.33), (max(s * 0.92, s * 1.06), -1.40, 0.38), 'Tread')
            side_slab(p, s, CAB_HW, -2.62, -2.54, 1.00, 1.03, 'LensAmber', 0.01)
            side_slab(p, s, CAB_HW, -2.25, -1.22, 1.02, 1.22, 'Band', 0.003)      # the band on the cab door
            arch_flare(p, s, CAB_HW, Y_FA, 0.46, 0.40)
            # wipers
            yb = -2.29
            p.box_minmax((s * 0.05 - 0.01 + (0.38 if s > 0 else -0.38) - 0.33, yb - 0.02, _ws_z(yb) + 0.012),
                         (s * 0.05 + 0.01 + (0.38 if s > 0 else -0.38) + 0.33, yb + 0.02, _ws_z(yb) + 0.03), 'Trim')
    return mk('CabTrim', f, bevel=0.003, texel=1.2)


def build_box_trim():
    def f(p):
        for s in (1, -1):
            side_slab(p, s, HB, BOX_FRONT + 0.02, Y_REAR - 0.02, 1.02, 1.22, 'Band')   # reflective band
            side_slab(p, s, HB, BOX_FRONT + 0.02, Y_REAR - 0.02, 2.38, 2.44, 'Red')    # red line
            arch_flare(p, s, HB, Y_RA, 0.48, BOX_BOT)
            for y in (-0.60, 0.40, 2.40, 3.00):                                         # side marker lamps
                side_slab(p, s, HB, y - 0.04, y + 0.04, 0.70, 0.74, 'LensAmber', 0.012)
            # door hold-back catches just ahead of the open leaves, hinge brackets on the rear posts
            side_slab(p, s, HB, 2.02, 2.08, 1.58, 1.64, 'Chrome', 0.05)
            for z in (0.95, 1.60, 2.25):
                p.box_minmax((min(s * 1.10, s * HX), Y_REAR, z - 0.05), (max(s * 1.10, s * HX), Y_REAR + 0.03,
                                                                          z + 0.05), 'Chrome')
            # rear lamp clusters on the posts (red over amber over clear)
            for z0, z1, mat in ((2.05, 2.40, 'LensRed'), (1.86, 2.02, 'LensAmber'), (1.75, 1.83, 'LensClear')):
                p.box_minmax((min(s * 1.065, s * 1.14), Y_REAR - 0.01, z0), (max(s * 1.065, s * 1.14), Y_REAR + 0.02,
                                                                           z1), mat)
            # blue flashers: box front corners, rear roof corners
            p.box_minmax((min(s * 0.90, s * 1.08), BOX_FRONT - 0.015, 2.48), (max(s * 0.90, s * 1.08), BOX_FRONT,
                                                                             2.58), 'LensBlue')
            p.extrude(rrect(0.18, 0.08, 0.025, 3, 3.07, BOX_TOP + 0.035), 'X', min(s * 0.86, s * 1.02),
                      max(s * 0.86, s * 1.02), 'LensBlue')
        # kerb side (authored -X = Unity +X, the vehicle's right): side door seams, handle, step
        s = -1
        for y0, y1, z0, z1 in ((-1.005, -0.995, 0.86, 2.40), (-0.055, -0.045, 0.86, 2.40),
                               (-1.0, -0.05, 2.395, 2.405), (-1.0, -0.05, 0.855, 0.865)):
            side_slab(p, s, HB, y0, y1, z0, z1, 'Trim', 0.003)
        side_slab(p, s, HB, -0.27, -0.07, 1.34, 1.50, 'Trim', 0.003)                 # handle recess
        side_slab(p, s, HB, -0.24, -0.10, 1.40, 1.43, 'Chrome', 0.018)                # grip
        for z in (1.05, 1.62, 2.20):                                                    # hinges on the front edge
            p.cylinder((-HB - 0.012, -1.0, z - 0.06), (-HB - 0.012, -1.0, z + 0.06), 0.012, 'Chrome', n=8)
            side_slab(p, s, HB, -1.0, -0.92, z - 0.04, z + 0.04, 'Chrome', 0.006)
        p.box_minmax((-1.13, -0.98, 0.44), (-0.92, -0.08, 0.49), 'Tread')
        for x in (-1.10, -0.95):
            p.box_minmax((x - 0.01, -0.95, 0.49), (x + 0.01, -0.90, BOX_BOT), 'Chassis')
            p.box_minmax((x - 0.01, -0.16, 0.49), (x + 0.01, -0.11, BOX_BOT), 'Chassis')
        # the other side: two lockers below the band
        s = 1
        for y0, y1 in ((-1.05, 0.70), (1.92, 3.05)):
            for a0, a1, z0, z1 in ((y0, y0 + 0.01, 0.66, 1.00), (y1 - 0.01, y1, 0.66, 1.00),
                                   (y0, y1, 0.995, 1.005), (y0, y1, 0.655, 0.665)):
                side_slab(p, s, HB, a0, a1, z0, z1, 'Trim', 0.003)
            for yh in (y0 + 0.18, y1 - 0.18):
                side_slab(p, s, HB, yh - 0.06, yh + 0.06, 0.92, 0.95, 'Trim', 0.018)
        # roof: light bar over the cab (the air-conditioning unit is in Vents)
        p.extrude(rrect(0.28, 0.08, 0.03, 3, BOX_FRONT + 0.20, BOX_TOP + 0.045), 'X', -0.80, 0.80, 'Paint')
        for s in (1, -1):
            p.extrude(rrect(0.26, 0.075, 0.03, 3, BOX_FRONT + 0.20, BOX_TOP + 0.048), 'X', min(s * 0.42, s * 0.79),
                      max(s * 0.42, s * 0.79), 'LensBlue')
        p.extrude(rrect(0.26, 0.04, 0.015, 3, BOX_FRONT + 0.20, BOX_TOP + 0.03), 'X', -0.12, 0.12, 'LensClear')
        # rear bumper / step (tread top), blank plate, lamps at its ends
        p.box_minmax((-0.86, Y_REAR - 0.18, 0.40), (0.86, Y_DOOR, 0.555), 'Trim')
        p.box_minmax((-0.84, Y_REAR - 0.16, 0.555), (0.84, Y_DOOR - 0.01, 0.565), 'Tread')
        p.box_minmax((-0.26, Y_DOOR, 0.42), (0.26, Y_DOOR + 0.004, 0.53), 'Paint')
        p.box_minmax((-0.80, Y_REAR, SILL - 0.03), (0.80, Y_LIFT - 0.004, SILL), 'Tread')  # threshold to the deck
        for s in (1, -1):
            p.box_minmax((min(s * 0.60, s * 0.78), Y_DOOR, 0.44), (max(s * 0.60, s * 0.78), Y_DOOR + 0.004, 0.51),
                         'LensRed')
            # tail-lift columns (the carriage slides in them) with a cap, a base shoe and the mount under the floor
            c0, c1 = min(s * COL_X[0], s * COL_X[1]), max(s * COL_X[0], s * COL_X[1])
            p.box_minmax((c0, Y_LIFT - 0.09, 0.03), (c1, Y_LIFT - 0.01, SILL - 0.01), 'Chassis')
            p.box_minmax((c0 - 0.01, Y_LIFT - 0.10, SILL - 0.03), (c1 + 0.01, Y_LIFT, SILL - 0.01), 'Grey')
            p.box_minmax((c0 - 0.01, Y_LIFT - 0.10, 0.03), (c1 + 0.01, Y_LIFT, 0.05), 'Grey')
            p.box_minmax((c0, Y_REAR - 0.30, SILL - 0.08), (c1, Y_LIFT - 0.09, SILL - 0.03), 'Chassis')
    return mk('BoxTrim', f, bevel=0.003, texel=1.2)


def build_vents():
    """The roof air-conditioning unit and its grille slats, dropped at LOD2: decimated, the slats and then the unit's
    rounded box each collapsed into a grey triangle on the roof, and a roof unit does not read at LOD2 distances."""
    def f(p):
        p.extrude(rrect(0.90, 0.08, 0.03, 3, 2.05, BOX_TOP + 0.04), 'X', -0.45, 0.45, 'Paint')
        for k in range(5):
            y = 1.73 + 0.16 * k
            p.box_minmax((-0.40, y, BOX_TOP + 0.075), (0.40, y + 0.10, BOX_TOP + 0.082), 'Grey')
    return mk('Vents', f, bevel=0.002, texel=0.6)


def build_under():
    def f(p):
        for s in (1, -1):
            p.box_minmax((min(s * 0.40, s * 0.48), -2.95, 0.42), (max(s * 0.40, s * 0.48), 3.00, BOX_BOT), 'Chassis')
            p.box_minmax((min(s * 0.62, s * 1.08), Y_RA + 0.56, 0.18), (max(s * 0.62, s * 1.08), Y_RA + 0.575, BOX_BOT),
                         'Trim')                                                    # mud flaps
        p.cylinder((-0.70, Y_RA, WR), (0.70, Y_RA, WR), 0.06, 'Chassis', n=12)     # rear axle and differential
        p.sphere((0, Y_RA + 0.05, WR), 0.15, 'Chassis', u=12, v=8, scale=(1.0, 0.9, 0.8))
        p.cylinder((0, -1.80, 0.40), (0, Y_RA - 0.10, 0.40), 0.045, 'Chassis', n=10)  # propeller shaft
        p.extrude(rrect(0.40, 0.25, 0.04, 3, -0.45, 0.48), 'Y', -0.85, -0.15, 'Chassis')  # fuel tank (kerb side)
        p.box_minmax((-0.75, -0.85, 0.36), (-0.55, -0.15, 0.60), 'Chassis')
        p.cylinder((0.62, -1.20, 0.38), (0.62, 2.55, 0.38), 0.035, 'Grey', n=10)    # exhaust
        p.box_minmax((-1.00, -2.80, 0.30), (1.00, -1.25, 0.42), 'Chassis')         # under-cab tray
    return mk('Under', f, bevel=0.003, texel=0.3)


def build_interior():
    def f(p):
        zf = SILL
        for y0, y1, w in ((IN_FRONT, Y_RA - 0.52, IN_HW), (Y_RA - 0.52, Y_RA + 0.52, 0.55), (Y_RA + 0.52,
                                                                                         Y_REAR - FRAME_D, IN_HW)):
            p.box_minmax((-w, y0, zf - 0.012), (w, y1, zf), 'Floor')
        for s in (1, -1):
            p.box_minmax((min(s * 0.55, s * IN_HW), Y_RA - 0.52, 0.80), (max(s * 0.55, s * IN_HW), Y_RA + 0.52, 0.90),
                         'Inner')                                                   # wheel housings
            p.box_minmax((min(s * 0.55, s * 0.56), Y_RA - 0.52, zf), (max(s * 0.55, s * 0.56), Y_RA + 0.52, 0.80),
                         'Inner')
            p.box_minmax((min(s * 0.26, s * 0.30), -0.10, zf), (max(s * 0.26, s * 0.30), Y_REAR - FRAME_D - 0.05,
                                                                                    zf + 0.018),
                         'Chrome')                                                  # stretcher rails
        # +X wall: wall cabinets and a counter
        p.box_minmax((0.72, IN_FRONT, 1.75), (IN_HW, 1.20, 2.50), 'Shroud')
        for y in (-0.40, 0.40):
            p.box_minmax((0.715, y - 0.005, 1.76), (0.72, y + 0.005, 2.49), 'Grey')
        p.box_minmax((0.62, IN_FRONT, zf), (IN_HW, 0.20, 1.04), 'Shroud')
        p.box_minmax((0.60, IN_FRONT, 1.04), (IN_HW, 0.22, 1.07), 'Grey')
        # -X wall: bench seat with back cushion
        p.box_minmax((-IN_HW, 0.0, zf), (-0.64, 2.00, 1.10), 'Inner')
        p.extrude(rrect(0.44, 0.08, 0.03, 3, -0.86, 1.14), 'Y', 0.02, 1.98, 'Vinyl')
        p.extrude(rrect(0.07, 0.45, 0.03, 3, -IN_HW + 0.035, 1.50), 'Y', 0.10, 1.90, 'Vinyl')
        # ceiling light, bulkhead window
        p.box_minmax((-0.35, 0.20, IN_TOP - 0.015), (0.35, 2.20, IN_TOP), 'LensClear')
        p.box_minmax((-0.35, IN_FRONT, 1.50), (0.35, IN_FRONT + 0.01, 1.90), 'Glass')
    return mk('Interior', f, bevel=0.003, texel=0.4)


# =============================================================================
# moving parts
# =============================================================================

def build_door(s):
    """Rear door leaf on the side s (authored +X = Unity -X = the left leaf), closed; hinge axis (s * HX, Y_DOOR)."""
    name = 'RearDoor_L' if s > 0 else 'RearDoor_R'
    x0, x1 = 0.005, HB - 0.05
    w, cx = x1 - x0, s * (x0 + x1) / 2

    def f(p):
        p.extrude(rrect(w, DOOR_Z1 - DOOR_Z0, 0.04, 4, cx, (DOOR_Z0 + DOOR_Z1) / 2), 'Y', Y_REAR, Y_DOOR, 'Paint')
        p.box_minmax((min(s * 0.06, s * (x1 - 0.05)), Y_REAR - 0.004, DOOR_Z0 + 0.06),
                     (max(s * 0.06, s * (x1 - 0.05)), Y_REAR, DOOR_Z1 - 0.06), 'Inner')          # lining
        p.box_minmax((min(s * 0.22, s * 0.96), Y_DOOR, 1.77), (max(s * 0.22, s * 0.96), Y_DOOR + 0.003, 2.33),
                     'Trim')                                                                     # window seal
        p.box_minmax((min(s * 0.25, s * 0.93), Y_DOOR + 0.003, 1.80), (max(s * 0.25, s * 0.93), Y_DOOR + 0.005,
                                                                       2.30), 'Glass')
        p.box_minmax((min(s * 0.04, s * (x1 - 0.02)), Y_DOOR, 1.02), (max(s * 0.04, s * (x1 - 0.02)), Y_DOOR + 0.003,
                                                                      1.22), 'Band')
        p.box_minmax((min(s * 0.05, s * 0.11), Y_DOOR - 0.001, 1.30), (max(s * 0.05, s * 0.11), Y_DOOR + 0.004,
                                                                       1.50), 'Trim')            # flush handle
        p.box_minmax((min(s * 0.025, s * 0.05), Y_REAR + 0.01, DOOR_Z0 + 0.10),
                     (max(s * 0.025, s * 0.05), Y_DOOR, DOOR_Z1 - 0.10), 'Trim')                 # meeting-edge seal
        for z in (0.95, 1.60, 2.25):                                                             # hinge arms
            p.box_minmax((min(s * (x1 - 0.06), s * HX), Y_DOOR - 0.006, z - 0.03),
                         (max(s * (x1 - 0.06), s * HX), Y_DOOR + 0.004, z + 0.03), 'Chrome')
            p.cylinder((s * HX, Y_DOOR, z - 0.055), (s * HX, Y_DOOR, z + 0.055), 0.016, 'Chrome', n=10)
    return mk(name, f, bevel=0.004, texel=0.8)


def rot_x(deg, pivot):
    h = V(pivot)
    return Matrix.Translation(h) @ Matrix.Rotation(radians(deg), 4, 'X') @ Matrix.Translation(-h)


def fold_matrix():
    """Deployed -> stowed for the inner leaf: up about the main hinge (the deck's top face turns to the doors)."""
    return rot_x(90.0, (0, Y_LIFT, SILL))


def tip_fold_matrix():
    """Deployed -> stowed for the tip leaf: first folded under the inner leaf about the fold line on the underside,
    then up with it."""
    return fold_matrix() @ rot_x(180.0, (0, Y_FOLD, SILL - PLAT_T))


def deck_leaf(p, y0, y1, lip):
    """One deck leaf, deployed: tread top at the sill from y0 to y1, side kerbs, a bevelled roll-off lip at y1 when
    `lip`, the fold / main hinge knuckles at y0."""
    hw = PLAT_W / 2
    end = [(y1 - 0.10, SILL), (y1, SILL - 0.035)] if lip else [(y1, SILL)]
    prof = [(y0, SILL)] + end + [(y1, SILL - PLAT_T), (y0, SILL - PLAT_T)]
    p.extrude(prof, 'X', -hw, hw, 'Tread')
    for sx in (1, -1):
        a, b = min(sx * (hw - 0.03), sx * hw), max(sx * (hw - 0.03), sx * hw)
        p.box_minmax((a, y0 + 0.03, SILL), (b, y1 - (0.14 if lip else 0.03), SILL + KERB), 'Alu')
        p.box_minmax((min(sx * hw, sx * (hw + 0.004)), y0 + 0.02, SILL - PLAT_T + 0.008),
                     (max(sx * hw, sx * (hw + 0.004)), y1 - 0.02, SILL - 0.008), 'Band')     # edge marking


def build_tail_lift():
    """TailLift (carriage brackets on the columns), Platform (inner leaf) and PlatformTip (outer leaf), built deployed
    and folded into the stowed rest pose."""
    def carriage(p):
        for sx in (1, -1):
            a, b = min(sx * (PLAT_W / 2 + 0.005), sx * COL_X[0]), max(sx * (PLAT_W / 2 + 0.005), sx * COL_X[0])
            p.box_minmax((a, Y_LIFT - 0.09, SILL - 0.06), (b, Y_LIFT + 0.03, SILL - 0.005), 'Grey')
            c0, c1 = min(sx * (COL_X[0] - 0.012), sx * (COL_X[1] + 0.012)), max(sx * (COL_X[0] - 0.012),
                                                                              sx * (COL_X[1] + 0.012))
            p.box_minmax((c0, Y_LIFT - 0.10, SILL - 0.16), (c1, Y_LIFT, SILL - 0.04), 'Grey')   # slider block
            p.cylinder((sx * (PLAT_W / 2 - 0.10), Y_LIFT, SILL - 0.025), (sx * (PLAT_W / 2 + 0.005), Y_LIFT,
                                                                           SILL - 0.025), 0.02, 'Chrome', n=10)

    def inner(p):
        deck_leaf(p, Y_LIFT, Y_FOLD, False)
        for x0, x1 in ((-0.55, -0.35), (0.35, 0.55)):                              # fold hinges (underside)
            p.cylinder((x0, Y_FOLD, SILL - PLAT_T), (x1, Y_FOLD, SILL - PLAT_T), 0.014, 'Chrome', n=8)
        p.transform_verts(list(p.bm.verts), fold_matrix())

    def tip(p):
        deck_leaf(p, Y_FOLD, Y_LIFT + PLAT_D, True)
        p.transform_verts(list(p.bm.verts), tip_fold_matrix())
    return [mk('TailLift', carriage, bevel=0.003, texel=0.6), mk('Platform', inner, bevel=0.003, texel=0.8),
            mk('PlatformTip', tip, bevel=0.003, texel=0.8)]


def build_wheels():
    out = []
    for name, x, y, twins in (('Wheel_FL', FX, Y_FA, False), ('Wheel_FR', -FX, Y_FA, False),
                              ('Wheel_RL', RX, Y_RA, True), ('Wheel_RR', -RX, Y_RA, True)):
        s = 1 if x > 0 else -1

        def f(p, s=s, x=x, y=y, twins=twins):
            if twins:
                wheel(p, s * RX_OUT, y, s)
                wheel(p, s * RX_IN, y, -s, nuts=False)
            else:
                wheel(p, x, y, s)
        out.append(mk(name, f, bevel=0.002, texel=0.5))
    return out


def build_all():
    build_materials()
    parts = [build_box_shell(), build_cab(), build_glazing(), build_cab_trim(), build_box_trim(), build_vents(),
             build_under(), build_interior()]
    movers = build_wheels() + [build_door(1), build_door(-1)] + build_tail_lift()
    return parts, movers


# =============================================================================
# LODs, rig
# =============================================================================

# per part (LOD1 ratio, LOD2 ratio or None = dropped at LOD2); the body parts are joined into Body per level and the
# wheels fold into Body at LOD2; the carriage and the tip leaf have no LOD2 (renderers: 10 / 10 / 4)
LOD_PLAN = {'BoxShell': (0.5, 0.12), 'Cab': (0.45, 0.12), 'Glazing': (1.0, 0.3), 'CabTrim': (0.25, 0.04),
            'BoxTrim': (0.25, 0.04), 'Vents': (0.5, None), 'Under': (0.25, None), 'Interior': (0.25, None),
            'Wheel_FL': (0.3, 0.045), 'Wheel_FR': (0.3, 0.045), 'Wheel_RL': (0.3, 0.035), 'Wheel_RR': (0.3, 0.035),
            'RearDoor_L': (0.4, 0.08), 'RearDoor_R': (0.4, 0.08),
            'TailLift': (0.35, None), 'Platform': (0.35, 0.10), 'PlatformTip': (0.35, None)}
WHEELS = ('Wheel_FL', 'Wheel_FR', 'Wheel_RL', 'Wheel_RR')
TEXEL_WEIGHTS = {}                                    # set per face by Part(texel=...)

NODES = {
    'Body': ((0, 0, 0), NAME),
    'Steer_FL': ((FX, Y_FA, WR), NAME),
    'Wheel_FL': ((FX, Y_FA, WR), 'Steer_FL'),
    'Steer_FR': ((-FX, Y_FA, WR), NAME),
    'Wheel_FR': ((-FX, Y_FA, WR), 'Steer_FR'),
    'Wheel_RL': ((RX, Y_RA, WR), NAME),
    'Wheel_RR': ((-RX, Y_RA, WR), NAME),
    'RearDoors': ((0, Y_DOOR, DOOR_Z0), NAME),
    'RearDoor_L': ((HX, Y_DOOR, DOOR_Z0), 'RearDoors'),
    'RearDoor_R': ((-HX, Y_DOOR, DOOR_Z0), 'RearDoors'),
    'TailLift': ((0, Y_LIFT, SILL), NAME),
    'Platform': ((0, Y_LIFT, SILL), 'TailLift'),
    'PlatformTip': ((0, Y_LIFT + PLAT_T, SILL + PLAT_IN), 'Platform'),
    'UnloadSocket': ((0, Y_UNLOAD, SILL), 'TailLift'),
    'RiderSocket': (PATIENT, NAME),
}


def build_lods(parts, movers):
    """-> {node: [LOD0, LOD1, LOD2]}."""
    def lod(ob, r, suffix):
        return K.make_lod(ob, r, ob.name + suffix) if r else None

    body1 = [lod(p, LOD_PLAN[p.name][0], '_LOD1') for p in parts]
    body2 = [lod(p, LOD_PLAN[p.name][1], '_LOD2') for p in parts]
    lods, fold = {}, []
    for ob in movers:
        n = ob.name
        r1, r2 = LOD_PLAN[n]
        levels = [ob, lod(ob, r1, '_LOD1')]
        if n in WHEELS:
            fold.append(lod(ob, r2, '_fold'))
        elif r2:
            levels.append(lod(ob, r2, '_LOD2'))
        ob.name = ob.data.name = n + '_LOD0'
        lods[n] = levels
    lods = {'Body': [K.join(parts, 'Body_LOD0'), K.join(body1, 'Body_LOD1'), K.join(body2 + fold, 'Body_LOD2')],
            **lods}
    return lods


# =============================================================================
# --look
# =============================================================================

def posed(ob, mat, name):
    cp = ob.copy()
    bpy.context.scene.collection.objects.link(cp)
    cp.name = name
    cp.matrix_world = mat @ ob.matrix_world
    return cp


def door_open_matrix(s):
    h = V((s * HX, Y_DOOR, 0))
    return Matrix.Translation(h) @ Matrix.Rotation(radians(-270 * s), 4, 'Z') @ Matrix.Translation(-h)


def stretcher_at(objs, loc, tag):
    m = Matrix.Translation(V(loc)) @ Matrix.Rotation(pi, 4, 'Z')    # head forward: it leaves foot first
    return [posed(o, m, f'Stretcher_{tag}_{o.name}') for o in objs]


def deck_top(objs, y):
    """The deck's top at (0, y): a ray cast straight down onto the posed leaves."""
    best = None
    for o in objs:
        inv = o.matrix_world.inverted()
        hit, loc, _, _ = o.ray_cast(inv @ V((0.0, y, 5.0)), (inv.to_3x3() @ V((0, 0, -1))).normalized())
        if hit:
            z = (o.matrix_world @ loc).z
            best = z if best is None else max(best, z)
    return float(best if best is not None else -1.0)


def unity(p):
    return L.to_unity(p, 0)


def look(args):
    parts, movers = build_all()
    lods = build_lods(parts, movers)
    levels = [[ls[lvl] for ls in lods.values() if len(ls) > lvl and ls[lvl]] for lvl in range(3)]
    l0 = {n: ls[0] for n, ls in lods.items()}
    bpy.context.view_layer.update()

    # the poses: deck unfolded (up, at the sill) and lowered; doors swung 270 deg
    up = {n: posed(l0[n], m, 'Up_' + n) for n, m in (('Platform', fold_matrix().inverted()),
                                                         ('PlatformTip', tip_fold_matrix().inverted()),
                                                         ('TailLift', Matrix.Identity(4)))}
    drop = Matrix.Translation((0, 0, -LIFT))
    down = {n: posed(o, drop, 'Down_' + n) for n, o in up.items()}
    doors = [posed(l0['RearDoor_L'], door_open_matrix(1), 'Open_RearDoor_L'),
             posed(l0['RearDoor_R'], door_open_matrix(-1), 'Open_RearDoor_R')]
    bpy.context.view_layer.update()
    deck = L.world_coords([up['Platform'], up['PlatformTip']])
    top_up = deck_top([up['Platform'], up['PlatformTip']], Y_UNLOAD)
    top_dn = deck_top([down['Platform'], down['PlatformTip']], Y_UNLOAD)
    stowed = L.world_coords([l0['Platform'], l0['PlatformTip']])
    dp = L.world_coords(doors)
    leaf = dp[dp[:, 1] < Y_REAR - 0.03]                            # without the knuckles on the hinge axis
    lo, hi = L.bounds(levels[0])
    wl, wh = L.bounds([l0['Wheel_FL']])
    st_len = (ST.Y_HEAD + 0.12 + 0.016) - (ST.Y_FOOT - 0.035)     # hospital stretcher over handles and bumpers

    values = {'overall_length': float(hi[1] - lo[1]),
              'body_width': MEAS['box_width'],
              'highest_point': float(hi[2]),
              'sill_height': top_up,
              'platform_depth': float(deck[:, 1].max() - deck[:, 1].min()),
              'platform_width': float(deck[:, 0].max() - deck[:, 0].min()),     # with its 4 mm edge marking
              'lift_travel': top_up - top_dn,
              'width_doors_open': float(2 * abs(dp[:, 0]).max()),
              'door_opening_width': MEAS['opening'][0],
              'door_opening_height': MEAS['opening'][1],
              'wheelbase': Y_RA - Y_FA,
              'wheel_radius': float(wh[2] - wl[2]) / 2}
    info = [f'tail-lift: unfold PlatformTip about local X 0 .. +180 deg, then Platform 0 .. -90 deg (Unity); lower '
            f'TailLift along local Y 0 .. -{LIFT:.2f}',
            'deck up: %.3f .. %.3f m behind the pivot, top %.3f; down: top %.3f (floor 0); UnloadSocket at the deck '
            'centre (%.3f, %.3f, %.3f) Unity, down (%.3f, %.3f, %.3f)' % (
                float(deck[:, 1].min()), float(deck[:, 1].max()), top_up, top_dn, *unity((0, Y_UNLOAD, SILL)), *unity((0, Y_UNLOAD, SILL - LIFT))),
            f'deck folded: y {float(stowed[:, 1].min()):.3f} .. {float(stowed[:, 1].max()):.3f} (door outer face '
            f'{Y_DOOR:.3f}), top z {float(stowed[:, 2].max()):.3f} (roof {BOX_TOP:.3f})',
            f'stretcher on the deck: hospital Stretcher {st_len:.2f} m over its handles, AmbulanceStretcher 2.07 m '
            f'(props branch spec) vs deck {PLAT_D:.2f} m: wholly on it',
            f'doors open: leaves x {float(abs(leaf[:, 0]).min()):.3f} .. {float(abs(dp[:, 0]).max()):.3f} '
            f'(box side {HB:.3f}); y {float(dp[:, 1].min()):.3f} .. {float(dp[:, 1].max()):.3f}; they swing '
            f'{DOOR_Z0 - SILL - KERB:.3f} m over the unfolded deck kerbs',
            f'RiderSocket = stretcher at y {Y_STR:+.2f} (authored), patient point {_st_pat} turned 180 deg']
    sockets = {'UnloadSocket': NODES['UnloadSocket'][0], 'RiderSocket': NODES['RiderSocket'][0]}
    ok = L.check(NAME, {NAME: levels}, sockets, values, info=info)
    if args.no_render:
        return ok

    ST.MATS.update(MATS)            # the same hospital palette: rebuilding it would delete the materials in use
    st = [ST.build_body(), ST.build_lift(), ST.build_backrest()]
    s_in = stretcher_at(st, (0, Y_STR, SILL), 'in')
    s_up = stretcher_at(st, (0, Y_UNLOAD, SILL), 'up')
    s_dn = stretcher_at(st, (0, Y_UNLOAD, SILL - LIFT), 'down')
    for o in st:
        o.hide_render = True
    base = [l0[n] for n in ('Body',) + WHEELS]
    lift_up = base + doors + list(up.values())
    lift_dn = base + doors + list(down.values())
    extras = [
        dict(name='tail-lift unfolded, up; doors open', loc=(-6.0, 11.5, 4.2), target=(0, 2.6, 1.0), lens=35,
             objs=lift_up),
        dict(name='side: stretcher on the deck at 0.70', loc=(10.0, 3.6, 1.0), target=(0, 3.6, 0.9), lens=50,
             objs=lift_up + s_up),
        dict(name='side: deck lowered to the floor', loc=(10.0, 3.6, 1.0), target=(0, 3.6, 0.9), lens=50,
             objs=lift_dn + s_dn),
        dict(name='rear: stretcher inside (RiderSocket)', loc=(0.0, 12.0, 1.8), target=(0, 2.0, 1.35), lens=50,
             objs=lift_up + s_in),
        dict(name='stretcher on the lowered deck', loc=(-4.2, 9.0, 2.4), target=(0, 3.9, 0.7), lens=35,
             objs=lift_dn + s_dn),
        dict(name='front: headlamps, grille', loc=(-2.3, -7.4, 1.4), target=(-0.1, -3.0, 0.85), lens=50,
             objs=base + [l0['TailLift'], l0['Platform'], l0['PlatformTip']]),
    ]
    sheet = L.contact_sheet(NAME, levels[0], args.out, turn=0, lods=levels[1:], extras=extras, quick=args.quick)
    tmp = os.path.join(os.path.dirname(sheet), '_tile.png')
    if os.path.exists(tmp):
        os.remove(tmp)
    return ok


# =============================================================================
# main
# =============================================================================

def main():
    global OUT_DIR, BUILD_DIR
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    args = L.parse(L.add_args(ap))
    if args.baked:
        L.baked_main(NAME, args.out, BUILD_DIR, quick=args.quick)
        return
    if args.out:
        OUT_DIR = BUILD_DIR = args.out
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(BUILD_DIR, exist_ok=True)
    if args.look:
        ok = look(args)
        print(f'[ambulance] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return

    parts, movers = build_all()
    everything = parts + movers
    os.makedirs(OUT_DIR, exist_ok=True)
    K.atlas_unwrap(everything, margin=0.003, weights=TEXEL_WEIGHTS)
    scene.world = bpy.data.worlds.new('BakeWorld')
    try:
        scene.world.light_settings.distance = 0.3
    except AttributeError:
        pass
    paths = K.bake_texture_set(everything, OUT_DIR, NAME, args.bake, args.save)
    K.assign_single_material(everything, K.make_runtime_material(NAME, paths))
    lods = build_lods(parts, movers)
    print('[ambulance] triangles per LOD (renderers):')
    for lvl in range(3):
        obs = [ls[lvl] for ls in lods.values() if len(ls) > lvl and ls[lvl]]
        print(f'    LOD{lvl}  {sum(K.tri_count(o) for o in obs):>7}  ({len(obs)})')
    root = SP.rig(lods, NAME, NODES)
    K.export_fbx(root, os.path.join(OUT_DIR, NAME + '.fbx'))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, NAME + '.blend'))
    print(f'[ambulance] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
