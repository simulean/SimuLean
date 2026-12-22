"""
SimuLean kit: skid conveyor for car bodies (paint shop, painted-body / selectivity bank lanes).  One FBX
per piece, one shared texture set SkidConveyor_*.png and material SkidConveyor.mat.  Generic, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/skid_conveyor.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look]

Outputs  Assets/SimuLean.Unity/Art/Models/SkidConveyor/<Piece>.fbx (+ SkidConveyor_*.png)
         Tools/Blender/build/SkidConveyor.blend, Tools/Blender/previews/skidconv_*.png

Frame (kit rules): authored +X = Unity +X, authored +Y = Unity +Z (the run), authored +Z = Unity +Y.
Metres.  Every piece has its pivot on the floor; a skid travels along local +Z (Unity).

Common dimensions (the framing station's bed uses the same, framing_station.py imports them):
    roller top ROLLER_TOP = 0.50 m above the floor (where a skid's runners ride), roller lines at
    x = +-0.50 (GAUGE 1.00 m between runner centres), rollers d 0.16 x 0.07 m at a 0.75 m pitch; the
    rollers of the -X line are flanged (they guide the skid), the +X line is the driven one: a roller
    chain over a sprocket on every roller, under a yellow guard, and a gearmotor per module.

RollerBed_6m    tiling SEGMENT along local +Z over [0, 6] m (Unity): two U-section roller beams (0.122 x
                0.18 m), 8 rollers per line, legs and cross ties every 3 m, chain + guard on +X, one
                gearmotor hanging outside +X at z = 3.0.  Repeat end to end (ModularKit.Strip, period 6).
                LOD1 drops the gearmotor, LOD2 also the rollers (tiling pieces are never decimated).
                Node SkidSocket (0, 0.50, 3.0): a Skid root at the middle of the module.
Turntable       6.0 m turntable (fixed piece) that turns a skid between lanes.  Root = the floor-fixed
                base: pedestal on a slewing ring, a circular support rail (r 2.45) and a yellow floor
                ring (r 3.0).  Node contract:
                    Table        pivot (0, 0, 0) at the deck centre: the rotating deck -- the 5.6 m roller bed
                                 with its two roller lines (rails), rollers, chain drive and support wheels.
                                 Rest pose: its rails along local Z (Unity), in line with a RollerBed_6m;
                                 rotate it about local Y (90 deg puts the rails along local X)
                    SkidSocket   under Table, (0, 0.50, 0): a Skid root (turns with the deck)
                    Place_Occupant_Stand_0   under Table, (0, 0.50, 0): the deck centre at roller top (turns with it)
                No Way_In / Way_Out: a skid comes onto and leaves the deck at its centre (Place_Occupant_Stand_0), and
                a turntable placed under a transfer Delay would otherwise give that Delay its ends.
                Place it so a lane's beds end at local z = +-3.0.
Skid            the steel carrier a body rides on (the carried item: one renderer per LOD, LOD1 / LOD2
                hand-made proxies baked from LOD0).  4.90 L x 1.56 W x 0.38 H: two runners 60 x 100 mm
                at x = +-0.50 with lead-in ends, four cross members, an X brace, four support posts at
                the body's jacking points (x +-0.70, z +-0.75) with rubber pads (0.38 m) and locating
                pins.  Pivot = the runners' underside at the middle (= the roller top in a bed).
                BodySocket (0, 0.19, 0): a CarBody root, nose along local +Z (its sills, 0.19 m above
                its pivot, rest on the pads at 0.38 m).
"""

import os
import sys
import argparse
import time
from math import pi, atan2, sqrt, cos, sin

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
from mathutils import Matrix, Vector        # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import Part, NB, finish, finalize_material  # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('SkidConveyor')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'SkidConveyor'
GAP = 0.0025

ROLLER_TOP = 0.50
ROLLER_R = 0.08
ROLLER_Z = ROLLER_TOP - ROLLER_R
LINE_X = 0.50
ROLLER_W = 0.07
PITCH = 0.75
SEG = 6.0
BEAM_W, BEAM_T, BEAM_Z0, BEAM_Z1 = 0.061, 0.008, 0.28, 0.46
SKID_L, SKID_H = 4.90, 0.10
BODY_Z = 0.19                       # BodySocket above the skid root
YELLOW = (0.80, 0.50, 0.02)

MATS = {}
WEIGHTS = {}


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


# =============================================================================
# materials
# =============================================================================

def chain_mat(name, axis='y', pitch=SEG / 315):
    """Roller chain running along `axis` (object space): link plates and pins in the colour and the normal.
    The default pitch divides the 6 m module, so the pattern tiles."""
    mat = M._new(name)
    nb = NB(mat)
    c = dict(zip('xyz', nb.xyz(nb.obj)))
    f = nb.m('FRACT', nb.m('DIVIDE', c[axis], pitch))
    plate = nb.m('ABSOLUTE', nb.m('SUBTRACT', f, 0.5))
    link = nb.mr(plate, 0.42, 0.30)
    pin = nb.mr(plate, 0.46, 0.5)
    h = nb.m('ADD', nb.m('MULTIPLY', link, 0.6), nb.m('MULTIPLY', pin, 1.0))
    oil = nb.mr(nb.noise(8.0, 4, 0.6), 0.4, 0.7)
    col = nb.mixc(link, (0.035, 0.033, 0.031), (0.15, 0.15, 0.15))
    col = nb.mixc(nb.m('MULTIPLY', oil, 0.5), col, (0.02, 0.018, 0.015))
    return finalize_material(nb, col, nb.mixf(link, 0.3, 0.45), 0.85, nb.bump(h, 0.8, 0.002))


def bed_materials(chain_axis='y'):
    """Materials of a roller bed (also used by framing_station's bed)."""
    return {
        'Frame': M.paint('Frame', (0.055, 0.10, 0.17), rough=0.42, wear=0.9),
        'Roller': M.plastic('Roller', color=(0.30, 0.30, 0.285), rough=0.55),
        'Hub': M.galvanised('Hub'),
        'Steel': M.dark_steel('Steel'),
        'Zinc': M.galvanised('Zinc', rough=0.5),
        'Chain': chain_mat('Chain', chain_axis),
        'Guard': M.paint('Guard', YELLOW, rough=0.4, wear=0.5, dirt=0.35, edge=0.002),   # thin sheet: little edge wear
        'Motor': M.paint('Motor', (0.17, 0.20, 0.22), rough=0.45, wear=0.5),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.45),
    }


def build_materials():
    MATS.clear()
    NB.default_period = {'y': SEG}          # the bed tiles along y: its noise must repeat every 6 m
    MATS.update(bed_materials())
    NB.default_period = {}
    MATS.update({
        'Yellow': M.paint('Yellow', YELLOW, rough=0.55, wear=0.0, dirt=0.15),   # floor paint (2 mm: no edge chips)
        'Rail': M.dark_steel('Rail', color=(0.09, 0.09, 0.09), rough=0.35, metal=0.9),
        'Plinth': M.paint('Plinth', (0.13, 0.14, 0.15), rough=0.5, wear=0.8),
        'SkidSteel': M.dark_steel('SkidSteel', color=(0.075, 0.075, 0.08), rough=0.5, metal=0.8),
        'SkidPaint': M.paint('SkidPaint', (0.11, 0.115, 0.12), rough=0.5, wear=1.3),
        'Rubber': M.rubber('Rubber'),
        'Pin': M.galvanised('Pin', rough=0.3),
    })


def mk(name, fn, bevel=0.003, seg=1, weight=1.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    WEIGHTS[ob.name] = weight
    return ob


# =============================================================================
# roller bed geometry (shared with framing_station.py)
# =============================================================================

def roller_ys(y0, y1):
    """Roller centres between y0 and y1 at PITCH, half a pitch in from the ends (tiles across modules)."""
    n = int(round((y1 - y0) / PITCH))
    return [y0 + PITCH / 2 + i * PITCH for i in range(n)]


def bed_rails(p, y0, y1, closed=False):
    """The two U-section roller beams, the chain strands and the chain guard (the continuous parts)."""
    w, t = BEAM_W, BEAM_T
    u = [(-w, BEAM_Z0), (w, BEAM_Z0), (w, BEAM_Z1), (w - t, BEAM_Z1), (w - t, BEAM_Z0 + t),
         (-w + t, BEAM_Z0 + t), (-w + t, BEAM_Z1), (-w, BEAM_Z1)]
    for s in (-1, 1):
        xc = s * LINE_X
        p.extrude([(xc + a, b) for a, b in u], 'Y', y0, y1, 'Frame')
        if closed:
            for yy in (y0, y1):
                d = 0.006 if yy == y0 else -0.006
                bx(p, xc - w, xc + w, yy, yy + d, BEAM_Z0, BEAM_Z1, 'Frame')
    xs = LINE_X + w                                         # outer face of the driven beam
    for z0 in (ROLLER_Z + 0.048, ROLLER_Z - 0.062):         # upper / lower chain strand
        bx(p, xs + 0.014, xs + 0.030, y0, y1, z0, z0 + 0.014, 'Chain')
    bx(p, xs + 0.004, xs + 0.075, y0, y1, 0.488, 0.494, 'Guard')       # guard: top sheet ...
    bx(p, xs + 0.069, xs + 0.075, y0, y1, 0.43, 0.488, 'Guard')        # ... and outer lip


def bed_rollers(p, ys):
    for s in (-1, 1):
        xc = s * LINE_X
        for y in ys:
            if s < 0:                                       # guide line: flange on the outside (-X)
                prof = [(-0.042, 0.02), (-0.042, 0.095), (-0.035, 0.095), (-0.035, ROLLER_R),
                        (0.031, ROLLER_R), (0.035, 0.074), (0.035, 0.02)]
                mats = ['Hub', 'Hub', 'Hub', 'Roller', 'Roller', 'Hub']
            else:
                prof = [(-0.035, 0.02), (-0.035, 0.074), (-0.031, ROLLER_R), (0.031, ROLLER_R),
                        (0.035, 0.074), (0.035, 0.02)]
                mats = ['Hub', 'Roller', 'Roller', 'Roller', 'Hub']
            p.lathe([(xc + a, r) for a, r in prof], 12, 'Hub', center=(0, y, ROLLER_Z), axis='X', mats=mats)
            x_in, x_out = xc - s * (BEAM_W + 0.012), xc + s * (BEAM_W + (0.045 if s > 0 else 0.012))
            p.cylinder((x_in, y, ROLLER_Z), (x_out, y, ROLLER_Z), 0.012, 'Zinc', n=8)       # axle
            p.cylinder((xc - s * (BEAM_W + 0.002), y, ROLLER_Z), (xc - s * (BEAM_W + 0.014), y, ROLLER_Z),
                       0.02, 'Zinc', n=6)                                                    # nut
            if s > 0:                                                                        # sprocket
                xs = LINE_X + BEAM_W
                p.cylinder((xs + 0.012, y, ROLLER_Z), (xs + 0.032, y, ROLLER_Z), 0.056, 'Steel', n=12)


def bed_frame(p, leg_ys, tie_ys):
    for y in leg_ys:
        for s in (-1, 1):
            xc = s * LINE_X
            bx(p, xc - 0.04, xc + 0.04, y - 0.04, y + 0.04, 0.02, BEAM_Z0, 'Frame')
            bx(p, xc - 0.10, xc + 0.10, y - 0.09, y + 0.09, 0.0, 0.02, 'Steel')
            for d in (-1, 1):
                p.cylinder((xc + d * 0.07, y, 0.02), (xc + d * 0.07, y, 0.035), 0.012, 'Zinc', n=6)
    for y in tie_ys:
        bx(p, -LINE_X + BEAM_W, LINE_X - BEAM_W, y - 0.03, y + 0.03, BEAM_Z0, BEAM_Z0 + 0.06, 'Frame')


def bed_motor(p, y, floor_post=True):
    """Shaft-mounted gearmotor outside the driven beam, its output under the chain guard; floor_post: its
    torque arm stands on the floor (not on a turntable)."""
    xs = LINE_X + BEAM_W
    bx(p, xs + 0.075, xs + 0.24, y - 0.10, y + 0.10, 0.26, 0.45, 'Motor')             # gearbox
    p.cylinder((xs + 0.03, y, ROLLER_Z), (xs + 0.075, y, ROLLER_Z), 0.03, 'Steel', n=10)
    p.cylinder((xs + 0.16, y + 0.10, 0.34), (xs + 0.16, y + 0.36, 0.34), 0.072, 'Motor', n=16)
    p.cylinder((xs + 0.16, y + 0.36, 0.34), (xs + 0.16, y + 0.40, 0.34), 0.068, 'Black', n=16)   # fan cover
    bx(p, xs + 0.11, xs + 0.21, y + 0.16, y + 0.26, 0.41, 0.46, 'Motor')               # terminal box
    if floor_post:
        bx(p, xs + 0.12, xs + 0.20, y - 0.04, y + 0.04, 0.02, 0.26, 'Frame')           # torque arm post
        bx(p, xs + 0.07, xs + 0.25, y - 0.08, y + 0.08, 0.0, 0.02, 'Steel')


# =============================================================================
# pieces
# =============================================================================

def build_bed():
    ys = roller_ys(0.0, SEG)
    a = mk('RB_Rails', lambda p: bed_rails(p, 0.0, SEG), 0.0, weight=0.6)
    b = mk('RB_Rollers', lambda p: bed_rollers(p, ys), 0.0, weight=1.0)
    c = mk('RB_Frame', lambda p: bed_frame(p, (1.5, 4.5), (1.5, 4.5)), 0.003, weight=0.5)
    d = mk('RB_Drive', lambda p: bed_motor(p, 3.0), 0.003, weight=0.8)
    K.cull_open_ends(a, 'y', 0.0, SEG)
    return KM.Piece('RollerBed_6m', 'segment', [a, b, c, d], levels=3,
                    lod={'RB_Rollers': (1.0, None), 'RB_Drive': (None, None)},
                    ghosts=[('RollerBed_6m', (0, SEG, 0)), ('RollerBed_6m', (0, -SEG, 0))],
                    sockets={'SkidSocket': (0, SEG / 2, ROLLER_TOP)})


def ring(p, r0, r1, z0, z1, mat, n=64):
    p.lathe([(z0, r0), (z0, r1), (z1, r1), (z1, r0)], n, mat, axis='Z', cap0=False, cap1=False)
    # close the inner wall
    p.lathe([(z1, r0), (z0, r0)], n, mat, axis='Z', cap0=False, cap1=False)


TT_HALF = 2.8                       # half the turntable deck's length


def tt_base(p):
    """The turntable's floor-fixed base: floor plate, pedestal, the fixed slewing ring, anchors and slew drive (the
    curing oven's turning chamber uses it too)."""
    p.lathe([(0.0, 0.0), (0.0, 0.75), (0.025, 0.75), (0.03, 0.72), (0.03, 0.0)], 32, 'Plinth', axis='Z',
            cap0=False, cap1=False)                                                    # floor plate
    p.lathe([(0.03, 0.46), (0.20, 0.46)], 32, 'Plinth', axis='Z', cap0=False, cap1=False)   # pedestal
    p.lathe([(0.20, 0.46), (0.20, 0.56), (0.24, 0.56), (0.24, 0.0)], 40, 'Steel', axis='Z', cap0=False,
            cap1=False)                                                                # slewing ring (fixed)
    for i in range(12):
        a = 2 * pi * (i + 0.5) / 12
        p.cylinder((0.66 * cos(a), 0.66 * sin(a), 0.03), (0.66 * cos(a), 0.66 * sin(a), 0.05), 0.016, 'Zinc',
                   n=6)                                                                # anchors
    p.cylinder((0.60, 0.0, 0.03), (0.60, 0.0, 0.19), 0.07, 'Motor', n=14)             # slew drive
    p.cylinder((0.60, 0.0, 0.19), (0.60, 0.0, 0.22), 0.066, 'Black', n=14)
    bx(p, 0.46, 0.56, -0.05, 0.05, 0.12, 0.18, 'Motor')


def tt_rail(p, r=2.45):
    ring(p, r - 0.04, r + 0.04, 0.0, 0.035, 'Rail', n=72)


def tt_floor_ring(p, r=3.0):
    ring(p, r - 0.04, r + 0.04, 0.002, 0.004, 'Yellow', n=72)


def tt_table_frame(p, half=TT_HALF, wheel_y=2.398):
    """The deck's frame: the closed roller beams, cross ties, table plate, end buffers and support wheels."""
    bed_rails(p, -half, half, closed=True)
    bed_frame(p, (), (-2.25, -0.75, 0.75, 2.25))
    bx(p, -0.60, 0.60, -0.60, 0.60, 0.26, BEAM_Z0, 'Frame')                          # table plate
    for sy in (-1, 1):                                                                 # end buffers
        for sx in (-1, 1):
            bx(p, sx * LINE_X - 0.05, sx * LINE_X + 0.05, sy * (half + 0.006), sy * (half + 0.05), 0.33,
               0.43, 'Rubber')
    for sy in (-1, 1):                                                                 # support wheels
        y = sy * wheel_y
        for sx in (-1, 1):
            x = sx * 0.50
            bx(p, x - 0.07, x + 0.07, y - 0.06, y + 0.06, 0.12, BEAM_Z0, 'Frame')
            p.cylinder((x - 0.045, y, 0.095), (x + 0.045, y, 0.095), 0.06, 'Steel', n=14)


def tt_table_rollers(p, half=TT_HALF):
    bed_rollers(p, roller_ys(-half, half))


def tt_table_drive(p):
    bed_motor(p, 0.375, floor_post=False)
    p.lathe([(0.24, 0.0), (0.24, 0.54), (0.26, 0.54)], 40, 'Steel', axis='Z', cap0=False, cap1=False)   # ring


def build_turntable():
    b0 = mk('TT_Base', tt_base, 0.003, weight=0.5)
    b1 = mk('TT_Rail', tt_rail, 0.0, weight=0.35)
    b2 = mk('TT_Ring', tt_floor_ring, 0.0, weight=0.2)
    t0 = mk('TT_Frame', tt_table_frame, 0.002, weight=0.5)
    t1 = mk('TT_Rollers', tt_table_rollers, 0.0, weight=0.8)
    t2 = mk('TT_Drive', tt_table_drive, 0.003, weight=0.6)
    return KM.Piece('Turntable', 'fixed', {None: [b0, b1, b2], 'Table': [t0, t1, t2]}, levels=3,
                    lod={'TT_Base': (0.45, 0.2), 'TT_Rail': (0.5, 0.25), 'TT_Ring': (0.5, 0.25),
                         'TT_Frame': (0.4, 0.15), 'TT_Rollers': (0.35, None), 'TT_Drive': (0.4, None)},
                    pivots={'Table': (0, 0, 0)}, parents={'SkidSocket': 'Table', 'Place_Occupant_Stand_0': 'Table'},
                    sockets={'SkidSocket': (0, 0, ROLLER_TOP), 'Place_Occupant_Stand_0': (0, 0, ROLLER_TOP)})


# ---- skid (bulk item: proxy LODs) -------------------------------------------

POSTS = [(sx * 0.70, sy * 0.75) for sx in (-1, 1) for sy in (-1, 1)]
CROSS = (-2.2, -0.75, 0.75, 2.2)


def skid_parts():
    L2 = SKID_L / 2

    def runners(p):
        prof = [(-L2, 0.035), (-L2 + 0.07, 0.0), (L2 - 0.07, 0.0), (L2, 0.035), (L2, SKID_H), (-L2, SKID_H)]
        for s in (-1, 1):
            p.extrude(prof, 'X', s * LINE_X - 0.03, s * LINE_X + 0.03, 'SkidSteel')

    def frame(p):
        for y in CROSS:
            w = 0.78 if abs(y) < 1 else LINE_X + 0.03
            bx(p, -w, w, y - 0.04, y + 0.04, SKID_H, SKID_H + 0.08, 'SkidPaint')
        a = atan2(1.5, 2 * LINE_X)
        ln = sqrt(1.5 ** 2 + (2 * LINE_X) ** 2) - 0.06
        for s in (-1, 1):                                                                  # X brace
            p.box((0, 0, SKID_H + 0.012), (ln, 0.05, 0.024), 'SkidPaint',
                  rot=Matrix.Rotation(s * a, 3, 'Z'))
        for x, y in POSTS:
            bx(p, x - 0.045, x + 0.045, y - 0.045, y + 0.045, SKID_H + 0.08, 0.355, 'SkidPaint')
        for s in (-1, 1):                                                                  # tow lugs
            bx(p, -0.10, 0.10, s * (L2 - 0.02), s * (L2 - 0.10), SKID_H, SKID_H + 0.07, 'Guard')

    def pads(p):
        for x, y in POSTS:
            bx(p, x - 0.055, x + 0.055, y - 0.065, y + 0.065, 0.355, 0.38, 'Rubber')
            if y > 0:                                                                      # locating pins
                p.lathe([(0.355, 0.016), (0.40, 0.012), (0.415, 0.006), (0.42, 0.0)], 10, 'Pin',
                        center=(x, y + 0.095, 0), axis='Z', cap1=False)
                bx(p, x - 0.03, x + 0.03, y + 0.065, y + 0.125, 0.33, 0.355, 'SkidPaint')
    return [mk('SK_Runners', runners, 0.004, weight=0.9), mk('SK_Frame', frame, 0.003, weight=0.9),
            mk('SK_Pads', pads, 0.0, weight=0.9)]


def proxy(name, fn, weight):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, 0, 1, 40, 30)
    WEIGHTS[ob.name] = weight
    return ob


def skid_proxies():
    """LOD1 / LOD2: boxes over the runners, cross members and posts (no undersides: a skid is seen from above)."""
    L2 = SKID_L / 2

    def base(p, cross):
        for s in (-1, 1):
            bx(p, s * LINE_X - 0.03, s * LINE_X + 0.03, -L2, L2, 0.0, SKID_H, 'SkidSteel')
        for y in cross:
            w = 0.78 if abs(y) < 1 else LINE_X - 0.03
            bx(p, -w, w, y - 0.04, y + 0.04, SKID_H, SKID_H + 0.08, 'SkidPaint')
        for x, y in POSTS:
            bx(p, x - 0.055, x + 0.055, y - 0.065, y + 0.065, SKID_H + 0.08, 0.38, 'SkidPaint')

    def lod1(p):
        base(p, CROSS)
        a = atan2(1.5, 2 * LINE_X)
        ln = sqrt(1.5 ** 2 + (2 * LINE_X) ** 2) - 0.06
        for s in (-1, 1):
            p.box((0, 0, SKID_H + 0.012), (ln, 0.05, 0.024), 'SkidPaint', rot=Matrix.Rotation(s * a, 3, 'Z'))
    out = [proxy('SK_P1', lod1, 0.30), proxy('SK_P2', lambda p: base(p, (-0.75, 0.75)), 0.18)]
    for o in out:
        K.cull_faces(o, lambda c, n: n[2] < -0.99)
    return out


def build_kit():
    build_materials()
    sk = KM.Piece('Skid', 'fixed', {None: skid_parts()}, levels=3, sockets={'BodySocket': (0, 0, BODY_Z)})
    sk.proxies = skid_proxies()
    return [build_bed(), build_turntable(), sk]


# =============================================================================
# bake (kit atlas + the skid's proxies)
# =============================================================================

def bake(pieces, out_dir, bake_size, save_size):
    parts = [p for pc in pieces for p in pc.parts]
    proxies = [p for pc in pieces for p in getattr(pc, 'proxies', [])]
    K.atlas_unwrap(parts + proxies, margin=GAP, weights=WEIGHTS)
    by_name = {pc.name: pc for pc in pieces}
    for i, pc in enumerate(pieces):
        pc.offset = Vector((i * KM.SLOT, 0, 0))
        for p in pc.parts + getattr(pc, 'proxies', []):
            p.location = p.location + pc.offset
    ghosts = []
    for pc in pieces:
        for src, d in pc.ghosts:
            s = by_name[src]
            for p in s.parts:
                ghosts += K.add_ghosts(p, [pc.offset - s.offset + Vector(d)])
    scene = bpy.context.scene
    scene.world = scene.world or bpy.data.worlds.new('BakeWorld')
    scene.world.light_settings.distance = 0.4
    for p in proxies:
        p.hide_render = True
    margin = max(2, int(GAP * bake_size / 2))
    paths = K.bake_texture_set(parts, out_dir, PREFIX, bake_size, save_size, margin=margin)
    K.remove_objects(ghosts)
    for p in proxies:
        p.hide_render = False
    jobs = []
    for pc in pieces:
        for prx, reach in zip(getattr(pc, 'proxies', []), (0.08, 0.14)):
            jobs.append((prx, pc.parts, reach))
    if jobs:
        dim = (0.03, 0.03, 0.03, 1.0)
        maps = [(paths['albedo'], 'rgb', dim), (paths['metallic'], 'rgba', (0, 0, 0, 0.3)),
                (paths['normal'], 'normal', (0.5, 0.5, 1.0, 1)), (paths['occlusion'], 'rgb', (0.5, 0.5, 0.5, 1))]
        K.transfer_to_proxies(jobs, maps, margin=max(1, int(GAP * save_size / 2)))
    for pc in pieces:
        for p in pc.parts + getattr(pc, 'proxies', []):
            p.location = p.location - pc.offset
    mat = K.make_runtime_material(PREFIX, paths)
    K.assign_single_material(parts + proxies, mat)
    return paths


def build_lods(pieces):
    for pc in pieces:
        prx = getattr(pc, 'proxies', None)
        if not prx:
            KM.build_lods(pc)
            continue
        meshes = [K.join(pc.parts, f'{pc.name}_LOD0')]
        for i, p in enumerate(prx, 1):
            p.name = p.data.name = f'{pc.name}_LOD{i}'
            meshes.append(p)
        pc.meshes[None] = meshes


# =============================================================================
# previews
# =============================================================================

def load_body():
    """A car body for the previews: the CarBody model's LOD0 from the Unity folder, in plain body-in-white
    grey (render only; the FBX comes back in Blender's frame, nose on -Y, turned to the kit frame here)."""
    fbx = os.path.join(library_dir('CarBody'), 'CarBody.fbx')
    if not os.path.exists(fbx):
        return None
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=fbx)
    new = [o for o in bpy.data.objects if o not in before]
    body = next((o for o in new if o.type == 'MESH' and o.name.startswith('CarBody_LOD0')), None)
    mat = bpy.data.materials.new('BIW')
    nb = NB(mat, period={})
    finalize_material(nb, (0.33, 0.34, 0.35), 0.38, 0.85, None)
    if body is not None:
        wm = body.matrix_world.copy()
        body.parent = None
        body.matrix_world = wm
        body.data.transform(Matrix.Rotation(pi, 4, 'Z') @ body.matrix_world)
        body.matrix_world = Matrix.Identity(4)
        body.data.materials.clear()
        body.data.materials.append(mat)
        body.hide_render = True
    for o in new:
        if o is not body:
            bpy.data.objects.remove(o, do_unlink=True)
    return body


def put(coll, src, M_):
    if src is None:
        return None
    c = src.copy()
    coll.objects.link(c)
    c.hide_render = False
    c.matrix_world = M_
    return c


def preview_renders(pieces, quick):
    scene = bpy.context.scene
    pcs = {pc.name: pc for pc in pieces}
    KM.hide_kit(pieces)
    KM.studio(scene, k=3.0, floor=150)
    body = load_body()
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'skidconv_{n}.png')        # noqa: E731
    T, Rz = Matrix.Translation, lambda a: Matrix.Rotation(a, 4, 'Z')     # noqa: E731

    def lanes(coll, level=0):
        # lane A along +Y into a turntable, lane B leaves it along +X (the table turned 90 deg)
        for k in range(3):
            KM.place(pcs['RollerBed_6m'], T((0, -21 + 6 * k, 0)), coll, level)
        KM.place(pcs['Turntable'], Matrix.Identity(4), coll, level, node_pose={'Table': Rz(pi / 4)})
        for k in range(2):
            KM.place(pcs['RollerBed_6m'], T((3 + 6 * k, 0, 0)) @ Rz(-pi / 2), coll, level)
        for k in range(3):                                                  # a parallel lane
            KM.place(pcs['RollerBed_6m'], T((-3.0, -21 + 6 * k, 0)), coll, level)
        for y, x in ((-18.0, 0.0), (-10.5, 0.0), (-16.0, -3.0), (-8.0, -3.0), (9.0, 0.0)):
            if x == 0.0 and y > 0:
                M_ = T((y, 0, ROLLER_TOP)) @ Rz(-pi / 2)
            else:
                M_ = T((x, y, ROLLER_TOP))
            KM.place(pcs['Skid'], M_, coll, level)
            put(coll, body, M_ @ T((0, 0, BODY_Z)))
        M_ = T((0, 0, ROLLER_TOP)) @ Rz(pi / 4)                             # a skid on the turning table
        KM.place(pcs['Skid'], M_, coll, level)
        put(coll, body, M_ @ T((0, 0, BODY_Z)))
    coll = K.collection('PreviewLanes')
    lanes(coll)
    KM.scale_figure(coll, (1.6, -5.0, 0), 0.4)
    hero = ((8.5, -15.0, 6.0), (0.5, -4.0, 0.6), 30)
    KM.render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Bed', (2.2, -13.2, 1.2), (0.0, -10.0, 0.45), 30), out('bed'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Table', (5.2, -2.2, 3.4), (0.0, 0.3, 0.3), 30), out('turntable'), res,
              spp)
    coll.hide_render = True
    c = K.collection('PreviewSkid')
    KM.place(pcs['Skid'], T((-2.2, -8, 0)), c, 0)
    for i, lvl in enumerate((1, 2)):
        KM.place(pcs['Skid'], T((2.2 * i, -8, 0)), c, lvl)
    KM.render(scene, KM.camera(scene, 'Cam_Skid', (3.5, -13.0, 2.6), (0.0, -8.0, 0.15), 35), out('skid'), res, spp)
    c.hide_render = True
    for lvl in (1, 2):
        cl = K.collection(f'PreviewLanes_LOD{lvl}')
        lanes(cl, lvl)
        KM.render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 625), spp)
        cl.hide_render = True


def look(pieces, quick):
    scene = bpy.context.scene
    KM.studio(scene, k=2.0)
    for pc in pieces:
        for o in getattr(pc, 'proxies', []):
            o.hide_render = True
    x = 0.0
    for pc in pieces:
        for o in pc.parts + getattr(pc, 'proxies', []):
            o.location.x += x
        x += 6.0
    KM.render(scene, KM.camera(scene, 'Cam_Look', (x / 2 - 3, -12.0, 5.0), (x / 2 - 3, 2.0, 0.4), 35),
              os.path.join(PREVIEW_DIR, 'skidconv_look.png'), (1800, 900), 24 if quick else 96)


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--no-render', action='store_true')
    ap.add_argument('--look', action='store_true')
    args = ap.parse_args(argv)
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))   # OptiX bakes black here
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(BUILD_DIR, exist_ok=True)
    pieces = build_kit()
    if args.look:
        look(pieces, args.quick)
        return
    bake(pieces, OUT_DIR, args.bake, args.save)
    build_lods(pieces)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        KM.rig(pc)
    KM.export_kit(pieces, OUT_DIR)
    blend = os.path.join(BUILD_DIR, f'{PREFIX}.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    if not args.no_render:
        preview_renders(pieces, args.quick)
        bpy.ops.wm.save_as_mainfile(filepath=blend)
    print(f'[skidconv] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
