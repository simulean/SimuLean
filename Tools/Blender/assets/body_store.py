"""
SimuLean kit: high-bay store for painted car bodies on skids (a painted-body store / sequencing buffer): rack walls on
both sides of an aisle, a stacker crane on a floor rail that puts skids into the compartments.  One FBX per piece, one
shared texture set BodyStore_*.png and material BodyStore.mat.  Generic, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/body_store.py --
            [--levels 4] [--level-height 2.0] [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render]

Outputs  Assets/SimuLean.Unity/Art/Models/BodyStore/<Piece>.fbx (+ BodyStore_*.png)
         Tools/Blender/build/BodyStore.blend, Tools/Blender/previews/bodystore_*.png

Real-world reference: automated stores of painted bodies between the paint shop and final assembly: steel rack walls
with one body on its skid per compartment, the skid's runners on two rails, a twin-mast stacker crane running on a
floor rail along the aisle and guided by a rail under the roof ties, its lift carriage carrying telescopic forks that
reach under the skid and shift it sideways into a compartment.

Frame (kit rules): authored +X = Unity +X, authored +Y = Unity +Z (along the aisle), authored +Z = Unity +Y.  Metres.
Every piece has its pivot on the floor at the aisle centre line.  Coordinates below are Unity's (x, y up, z aisle).
Skids lie along the aisle (nose along +Z), as on the conveyor.

Dimensions (defaults: 4 levels of 2.0 m): aisle 2.50 m between the front uprights' centres (x +-1.25 .. clear
+-1.19); compartment centres x = +-2.45 (wall A at -X, wall B at +X), front uprights x +-1.30, back uprights
x +-3.60 (120 mm square tubes), a mid upright pair at the compartment centre z; the skid seat (the top of the two
compartment rails, at the skid gauge: x = centre +-0.50) of level n is 0.50 + (n - 1) * 2.0 (level 1 at the conveyor's
roller top); the rails (80 mm) have 0.36 m gaps where the crane's forks pass (z = centre +-1.45); the rack top beams
at seat_top + 2.0 (8.50), the aisle ties and the crane's top guide at G = rack top + 0.70 (9.20, guide underside
9.00).  Clearance: a body on its skid is 1.82 m tall; the beams over it (the next level's mid cross beam and rails)
start 1.84 m above its seat, so 2.0 m is the least level height (the script warns below it).

BodyStore_Bay   tiling SEGMENT along local +Z over [0, 5.4] m: one compartment per level on each side.  Uprights at
                z 0.01-0.15 (the next bay's start the compartment), mid uprights at z 2.78, longitudinal beams
                (orange, top 0.16 under each seat, below the forks' path) front and back, cross beams carrying the
                rails, back-plane bracing, aisle tie on top.
                Sockets Slot_<k> (a Skid root there, no turn), wall A first, bottom up, then wall B:
                Slot_n (-2.45, seat_n, 2.78) and Slot_<N + n> (+2.45, seat_n, 2.78) for level n of N (by default
                Slot_1 .. Slot_4 wall A, Slot_5 .. Slot_8 wall B).  LOD1 drops the bracing and small parts, LOD2 also the rails (tiling: no
                decimation).
BodyStore_End   FIXED: the frame line that closes a run (the uprights, cross beams and tie of z 0.01-0.15); put it
                at z = n * 5.4 after the last bay.
BodyStore_Rail  tiling SEGMENT over [0, 6] m: the floor rail (crane rail on a sole plate, clips, top 0.12) and the
                top guide (square tube 0.12 x 0.20 under the aisle ties, underside 9.00).  Strip it along the aisle.
BodyStore_Crane FIXED: the twin-mast stacker crane, 7.3 m long (along z, buffers to cabinet) x 2.1 m (the fork
                carriage; x within the aisle's +-1.19), mast tops 8.65, on the floor rail.  Root = the bottom carriage on the rail (travel it along local Z).  Nodes:
                    Lift        pivot (0, 0.50, 0), the carry point (the forks' seat, where SkidSocket is at rest):
                                the lift carriage; translate local Y by seat_n - 0.50 to serve level n (0 .. 6.0 by
                                default)
                    Shuttle     under Lift, pivot (0, 0.50, 0): the telescopic forks' sliding stage; translate
                                local X by -2.45 (wall A) / +2.45 (wall B) to put a skid in a compartment, 0 on
                                the crane
                    SkidSocket  under Shuttle, (0, 0.50, 0): a Skid root (no turn) when Lift and Shuttle are 0
                Masts at z +-2.85 (carriage end frames at +-2.58..2.68); a skid (4.90 long) and its body fit
                between them.  Cabinet on the +Z end,
                ladder on the -Z mast.
"""

import os
import sys
import argparse
import time
import random
from math import atan2, sqrt

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import Part, NB, finish   # noqa: E402
import paint_shop_parts as PS               # noqa: E402
from paint_shop_parts import bx             # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('BodyStore')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'BodyStore'

BAY = 5.4
RAIL_SEG = 6.0
SEAT0 = PS.ROLLER_TOP            # level-1 skid seat
LEVELS, LH = 4, 2.0              # set from the command line
CX = 2.45                        # compartment centre |x|
XF, XB = 1.30, 3.60              # front / back upright centres |x|
UP = 0.06                        # upright half size
P0, P1 = 0.01, 0.15              # upright z span in a bay
CY = (P0 + P1) / 2 + BAY / 2     # compartment centre z (2.78)
FORK_Y = 1.45                    # fork centres from the compartment / carriage centre
RAIL_H, BEAM_H = 0.08, 0.14          # compartment rail height; frame-line cross beam depth
MID_H, LONG_TOP, LONG_H = 0.08, 0.16, 0.12   # mid cross beam depth; longitudinal beams: top below the seat, depth
RT = 0.12                        # floor rail top
MAST_Y, MAST_D, MAST_W = 2.85, 0.28, 0.40
TRUCK = (2.70, 3.45)              # end truck |z| span (under the masts)
GAP = 0.0025

MATS = {}
WEIGHTS = {}
LODS = {}


def seat(n):
    return SEAT0 + (n - 1) * LH


def rack_top():
    return seat(LEVELS) + LH


def guide_top():
    return rack_top() + 0.70


def build_materials():
    MATS.clear()
    NB.default_period = {'y': BAY}
    MATS.update(PS.common_materials())
    MATS.update({
        'Upright': M.paint('Upright', (0.035, 0.11, 0.26), rough=0.4, wear=0.25),
        'Beam': M.paint('Beam', (0.85, 0.20, 0.01), rough=0.38, wear=0.3),
        'Rail': M.galvanised('Rail', rough=0.35),
        'Brace': M.galvanised('Brace', rough=0.5),
    })
    NB.default_period = {'y': RAIL_SEG}
    MATS.update({
        'CraneRail': M.dark_steel('CraneRail', color=(0.09, 0.09, 0.09), rough=0.35, metal=0.9),
        'Sole': M.paint('Sole', (0.13, 0.14, 0.15), rough=0.5, wear=0.8),
        'Guide': M.paint('Guide', (0.13, 0.14, 0.15), rough=0.45, wear=0.4),
    })
    NB.default_period = {}
    MATS.update({
        'Crane': M.paint('Crane', (0.80, 0.42, 0.015), rough=0.38, wear=0.3),
        'CraneGrey': M.paint('CraneGrey', (0.30, 0.32, 0.34), rough=0.42, wear=0.4),
        'Fork': M.paint('Fork', (0.06, 0.065, 0.07), rough=0.45, wear=0.8),
        'Cabinet': M.paint('Cabinet', (0.45, 0.46, 0.47), rough=0.45, wear=0.2),
        'Frame': M.paint('Frame', (0.045, 0.05, 0.055), rough=0.45, wear=0.6),
        'Wheel': M.dark_steel('Wheel', color=(0.20, 0.20, 0.21), rough=0.35, metal=0.9),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.45),
        'Amber': M.lens('Amber', (1.0, 0.55, 0.05)),
        'Screen': M.lens('Screen', (0.15, 0.55, 0.30)),
    })


def mk(name, fn, bevel=0.0, weight=1.0, lod=None):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40)
    WEIGHTS[ob.name] = weight
    if lod is not None:
        LODS[ob.name] = lod
    return ob


# =============================================================================
# rack bay
# =============================================================================

def frame_line(p, y0, y1, mid=False):
    """Uprights (both walls, front and back) over y0..y1, the cross beams under every level's rails, base plates;
    the main line also gets the aisle tie on top (mid=False)."""
    top = rack_top()
    for k in (-1, 1):
        for x in (XF, XB):
            h = guide_top() + 0.20 if (x == XF and not mid) else top
            bx(p, k * (x - UP), k * (x + UP), y0, y1, 0.0, h, 'Upright')
            bx(p, k * (x - 0.11), k * (x + 0.11), y0 - 0.04, y1 + 0.04, 0.0, 0.012, 'DarkSteel')
        for n in range(1, LEVELS + 2):
            z = seat(n) - RAIL_H if n <= LEVELS else top
            bx(p, k * (XF + UP), k * (XB - UP), y0 + 0.02, y1 - 0.02, z - (MID_H if mid else BEAM_H), z, 'Beam')
    if not mid:
        g = guide_top()
        bx(p, -(XF + UP), XF + UP, y0, y1, g, g + 0.20, 'Upright')                    # aisle tie


def rail_supports(p):
    """Light cross beams under the two outer rail spans of every compartment (the frame lines carry the rest)."""
    for n in range(1, LEVELS + 1):
        z = seat(n) - RAIL_H
        for k in (-1, 1):
            for y in ((P1 + CY - FORK_Y) / 2, (CY + FORK_Y + BAY + P0) / 2):
                bx(p, k * (XF + 0.05), k * (XB - 0.05), y - 0.04, y + 0.04, z - 0.10, z, 'Beam')


def long_beams(p):
    """Front and back longitudinal beams under each level and on top (continuous along the bay)."""
    for k in (-1, 1):
        for x in (XF, XB):
            for n in range(1, LEVELS + 2):
                z = seat(n) - LONG_TOP if n <= LEVELS else rack_top()
                bx(p, k * (x - 0.05), k * (x + 0.05), 0.0, BAY, z - LONG_H, z, 'Beam')


def rail_spans():
    g = 0.18
    return [(P1 + 0.02, CY - FORK_Y - g), (CY - FORK_Y + g, CY + FORK_Y - g), (CY + FORK_Y + g, BAY + P0 - 0.02)]


def compartment_rails(p):
    """Two rails per compartment at the skid gauge (angle section, top = the seat), with fork gaps."""
    for n in range(1, LEVELS + 1):
        z = seat(n)
        for k in (-1, 1):
            for dx in (-PS.GAUGE / 2, PS.GAUGE / 2):
                x = k * (CX + dx)
                xw = x + 0.038 * (1 if dx * k > 0 else -1)                                  # web on the outer side
                for y0, y1 in rail_spans():
                    bx(p, x - 0.05, x + 0.05, y0, y1, z - 0.012, z, 'Rail')                  # flange
                    bx(p, xw - 0.006, xw + 0.006, y0, y1, z - RAIL_H, z - 0.012, 'Rail')     # web


def bracing(p):
    """Back-plane diagonals (flat bars), alternating per level, both halves of the bay."""
    pts = [(P1, CY - 0.05), (CY + 0.05, BAY - 0.02)]
    for k in (-1, 1):
        x = k * XB
        for n in range(1, LEVELS + 1):
            za, zb = seat(n) - RAIL_H - BEAM_H, (seat(n + 1) - RAIL_H - BEAM_H) if n < LEVELS else rack_top() - BEAM_H
            for i, (ya, yb) in enumerate(pts):
                if (n + i) % 2:
                    za_, zb_ = za, zb
                else:
                    za_, zb_ = zb, za
                ln = sqrt((yb - ya) ** 2 + (zb_ - za_) ** 2)
                ang = atan2(zb_ - za_, yb - ya)
                p.box((x + k * 0.07, (ya + yb) / 2, (za_ + zb_) / 2), (0.01, ln, 0.06), 'Brace',
                      rot=Matrix.Rotation(ang, 3, 'X'))


def details(p):
    """Rail end stops at the back, anchor bolts."""
    for n in range(1, LEVELS + 1):
        z = seat(n)
        for k in (-1, 1):
            for dx in (-PS.GAUGE / 2, PS.GAUGE / 2):
                x = k * (CX + dx)
                for y0, y1 in rail_spans():
                    for y in (y0 + 0.03, y1 - 0.03):
                        p.cylinder((x, y, z - 0.012), (x, y, z - 0.004), 0.012, 'Galv', n=6)
    for k in (-1, 1):
        for x in (XF, XB):
            for d in (-1, 1):
                p.cylinder((k * x + d * 0.085, (P0 + P1) / 2, 0.012), (k * x + d * 0.085, (P0 + P1) / 2, 0.03),
                           0.012, 'Galv', n=6)


def build_bay():
    LODS.clear()
    parts = [
        mk('BS_Frame', lambda p: (frame_line(p, P0, P1), frame_line(p, CY - 0.05, CY + 0.05, mid=True),
                                   rail_supports(p)), 0.003,
           0.5),
        mk('BS_Beams', long_beams, 0.0, 0.45),
        mk('BS_Rails', compartment_rails, 0.0, 0.6, (1.0, None)),
        mk('BS_Brace', bracing, 0.0, 0.3, (None, None)),
        mk('BS_Detail', details, 0.0, 0.3, (None, None)),
    ]
    for ob in parts:
        K.cull_open_ends(ob, 'y', 0.0, BAY)
    sockets = {}
    for n in range(1, LEVELS + 1):
        sockets[f'Slot_{n}'] = (-CX, CY, seat(n))
        sockets[f'Slot_{LEVELS + n}'] = (CX, CY, seat(n))
    return KM.Piece('BodyStore_Bay', 'segment', parts, levels=3, lod=dict(LODS), sockets=sockets,
                    ghosts=[('BodyStore_Bay', (0, BAY, 0)), ('BodyStore_Bay', (0, -BAY, 0))])


def build_end():
    LODS.clear()
    parts = [mk('BE_Frame', lambda p: frame_line(p, P0, P1), 0.003, 0.5)]
    return KM.Piece('BodyStore_End', 'fixed', parts, levels=3, lod={'BE_Frame': (1.0, 1.0)},
                    ghosts=[('BodyStore_Bay', (0, -BAY, 0))])


# =============================================================================
# rail
# =============================================================================

def floor_rail(p):
    bx(p, -0.15, 0.15, 0.0, RAIL_SEG, 0.0, 0.02, 'Sole')
    prof = [(-0.075, 0.02), (0.075, 0.02), (0.075, 0.035), (0.016, 0.05), (0.016, 0.085), (0.033, 0.09),
            (0.033, RT), (-0.033, RT), (-0.033, 0.09), (-0.016, 0.085), (-0.016, 0.05), (-0.075, 0.035)]
    p.extrude(prof, 'Y', 0.0, RAIL_SEG, 'CraneRail')


def top_guide(p):
    g = guide_top()
    bx(p, -0.06, 0.06, 0.0, RAIL_SEG, g - 0.20, g, 'Guide')
    bx(p, -0.065, 0.065, 0.0, RAIL_SEG, g - 0.012, g, 'Guide')


def clips(p):
    for i in range(10):
        y = 0.3 + i * 0.6
        for d in (-1, 1):
            bx(p, d * 0.04, d * 0.10, y - 0.05, y + 0.05, 0.02, 0.045, 'Sole')
            p.cylinder((d * 0.115, y, 0.02), (d * 0.115, y, 0.06), 0.012, 'Galv', n=6)


def build_rail():
    LODS.clear()
    parts = [mk('BR_Floor', floor_rail, 0.0, 1.6), mk('BR_Guide', top_guide, 0.0, 0.4),
             mk('BR_Clips', clips, 0.0, 0.6, (1.0, None))]
    for ob in parts:
        K.cull_open_ends(ob, 'y', 0.0, RAIL_SEG)
    return KM.Piece('BodyStore_Rail', 'segment', parts, levels=3, lod=dict(LODS),
                    ghosts=[('BodyStore_Rail', (0, RAIL_SEG, 0)), ('BodyStore_Rail', (0, -RAIL_SEG, 0))])


# =============================================================================
# crane
# =============================================================================

def crane_base(p):
    """End trucks with the wheels, the bottom beam, the cabinet platform and cabinet, buffers."""
    for s in (-1, 1):
        y0, y1 = sorted((s * TRUCK[0], s * TRUCK[1]))
        bx(p, -0.26, 0.26, y0, y1, 0.42, 0.66, 'CraneGrey')                                   # end truck
        for x in (-0.13, 0.10):                                                               # wheel side plates
            bx(p, x, x + 0.03, y0, y1, 0.16, 0.42, 'CraneGrey')
        bx(p, -0.10, 0.10, s * TRUCK[1], s * (TRUCK[1] + 0.12), 0.24, 0.42, 'Black')         # buffer
    bx(p, -0.18, 0.18, -TRUCK[0], TRUCK[0], 0.14, 0.24, 'CraneGrey')                          # bottom beam
    y0 = TRUCK[1]
    bx(p, -0.75, 0.75, y0, y0 + 0.30, 0.50, 0.58, 'CraneGrey')                                 # cabinet platform
    bx(p, -0.72, 0.72, y0 + 0.02, y0 + 0.28, 0.58, 2.30, 'Cabinet')                            # cabinet
    bx(p, -0.74, 0.74, y0, y0 + 0.30, 2.30, 2.34, 'Frame')
    bx(p, -0.25, 0.10, y0 + 0.28, y0 + 0.285, 1.50, 1.75, 'Screen')
    for x in (-0.40, 0.25):
        bx(p, x - 0.02, x + 0.02, y0 + 0.28, y0 + 0.30, 1.10, 1.30, 'Black')
    yw = (TRUCK[0] + TRUCK[1]) / 2                                                             # travel drive
    p.cylinder((0.26, yw, 0.52), (0.62, yw, 0.52), 0.12, 'CraneGrey', n=14)
    p.cylinder((0.62, yw, 0.52), (0.66, yw, 0.52), 0.11, 'Black', n=14)


def wheels(p):
    for s in (-1, 1):
        y = s * (TRUCK[0] + TRUCK[1]) / 2
        p.cylinder((-0.05, y, RT + 0.20), (0.05, y, RT + 0.20), 0.20, 'Wheel', n=20)
        p.cylinder((-0.065, y, RT + 0.20), (-0.05, y, RT + 0.20), 0.225, 'Wheel', n=20)       # flanges
        p.cylinder((0.05, y, RT + 0.20), (0.065, y, RT + 0.20), 0.225, 'Wheel', n=20)
        p.cylinder((-0.16, y, RT + 0.20), (0.16, y, RT + 0.20), 0.04, 'Wheel', n=10)          # axle


def masts(p):
    g = guide_top()
    mt = g - 0.55
    for s in (-1, 1):
        y0, y1 = sorted((s * (MAST_Y - MAST_D / 2), s * (MAST_Y + MAST_D / 2)))
        bx(p, -MAST_W / 2, MAST_W / 2, y0, y1, 0.66, mt, 'Crane')
        yi = s * (MAST_Y - MAST_D / 2)
        bx(p, -0.05, 0.05, min(yi, yi - s * 0.03), max(yi, yi - s * 0.03), 0.70, mt - 0.05, 'Rail')   # lift guide
    bx(p, -0.24, 0.24, -(MAST_Y + MAST_D / 2), MAST_Y + MAST_D / 2, mt, mt + 0.25, 'Crane')      # top carriage
    for s in (-1, 1):                                                                            # guide rollers
        y = s * MAST_Y
        for d in (-1, 1):
            bx(p, d * 0.10, d * 0.20, y - 0.10, y + 0.10, mt + 0.25, g - 0.02, 'CraneGrey')
            p.cylinder((d * 0.12, y, g - 0.18), (d * 0.12, y, g - 0.02), 0.055, 'Black', n=12)
    p.cylinder((0.0, 0.0, mt + 0.25), (0.0, 0.0, mt + 0.32), 0.06, 'Frame', n=10)                # beacon
    p.cylinder((0.0, 0.0, mt + 0.32), (0.0, 0.0, mt + 0.45), 0.055, 'Amber', n=10)


def ladder(p):
    g = guide_top()
    y = -(MAST_Y + MAST_D / 2 + 0.18)
    for x in (-0.22, 0.22):
        bx(p, x - 0.02, x + 0.02, y - 0.02, y + 0.02, 0.66, g - 0.55, 'Crane')
    z = 0.95
    while z < g - 0.7:
        p.cylinder((-0.20, y, z), (0.20, y, z), 0.012, 'Crane', n=6)
        z += 0.30
    for z in (2.6, 4.6, 6.6):
        if z < g - 0.7:
            bx(p, -0.24, 0.24, y - 0.02, -(MAST_Y + MAST_D / 2), z - 0.02, z + 0.02, 'Crane')


def carriage(p):
    """The lift carriage at its lowest position: guide frames on the masts, long beams, cross beams under the
    forks, the forks' fixed stages."""
    for s in (-1, 1):
        yi = s * (MAST_Y - MAST_D / 2 - 0.03)
        y0, y1 = sorted((yi, s * (MAST_Y - MAST_D / 2 - 0.13)))
        bx(p, -0.30, 0.30, y0, y1, 0.30, 1.40, 'Crane')                                          # end frame
        bx(p, -0.10, 0.10, min(yi, yi + s * 0.03), max(yi, yi + s * 0.03), 0.40, 1.30, 'Black')  # guide shoe
    for x in (-0.20, 0.20):
        bx(p, x - 0.06, x + 0.06, -(MAST_Y - MAST_D / 2 - 0.13), MAST_Y - MAST_D / 2 - 0.13, 0.26, 0.36, 'Crane')
    for s in (-1, 1):
        y = s * FORK_Y
        bx(p, -1.05, 1.05, y - 0.10, y + 0.10, 0.30, 0.38, 'Crane')                             # cross beam
        bx(p, -1.00, 1.00, y - 0.09, y + 0.09, 0.38, 0.43, 'Fork')                              # fixed stage
        p.cylinder((0.20, y + 0.10, 0.34), (0.20, y + 0.30, 0.34), 0.07, 'CraneGrey', n=12)    # fork drive
    bx(p, -0.45, 0.45, -0.20, 0.20, 0.36, 0.60, 'Cabinet')                                      # junction box


def forks(p):
    for s in (-1, 1):
        y = s * FORK_Y
        bx(p, -1.00, 1.00, y - 0.07, y + 0.07, 0.43, SEAT0 - 0.005, 'Fork')
        for x in (-0.97, 0.97):
            bx(p, x - 0.03, x + 0.03, y - 0.07, y + 0.07, SEAT0 - 0.005, SEAT0, 'Black')         # friction pads


def build_crane():
    LODS.clear()
    base = [mk('CR_Base', crane_base, 0.004, 0.6), mk('CR_Wheels', wheels, 0.0, 0.5),
            mk('CR_Mast', masts, 0.004, 0.5), mk('CR_Ladder', ladder, 0.0, 0.4)]
    lift = [mk('CR_Carriage', carriage, 0.004, 0.8)]
    shut = [mk('CR_Forks', forks, 0.003, 0.8)]
    return KM.Piece('BodyStore_Crane', 'fixed', {None: base, 'Lift': lift, 'Shuttle': shut}, levels=3,
                    lod={'CR_Base': (0.5, 0.25), 'CR_Wheels': (0.6, None), 'CR_Mast': (0.6, 0.35),
                         'CR_Ladder': (0.6, None), 'CR_Carriage': (0.5, 0.25), 'CR_Forks': (1.0, 0.5)},
                    # Lift and Shuttle pivot at the carry point (the forks' seat): a reaction that translates a part
                    # to a place brings that point there when no item rides it
                    pivots={'Lift': (0, 0, SEAT0), 'Shuttle': (0, 0, SEAT0)},
                    parents={'Shuttle': 'Lift', 'SkidSocket': 'Shuttle'},
                    sockets={'SkidSocket': (0, 0, SEAT0)})


def build_kit():
    build_materials()
    return [build_bay(), build_end(), build_rail(), build_crane()]


# =============================================================================
# previews
# =============================================================================

def preview_renders(pieces, quick):
    scene = bpy.context.scene
    pcs = {pc.name: pc for pc in pieces}
    KM.hide_kit(pieces)
    KM.studio(scene, k=3.0, floor=160)
    skid = PS.load_skid()
    bodies = [PS.load_body(c) for c in (None, 'Red', 'Blue', 'Silver', 'Black', 'Green')]
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'bodystore_{n}.png')        # noqa: E731
    T = Matrix.Translation
    n_bay = 5
    rng = random.Random(7)
    crane_y = 1 * BAY + CY
    lift = seat(3) - SEAT0

    def run(coll, level=0):
        for b in range(n_bay):
            KM.place(pcs['BodyStore_Bay'], T((0, b * BAY, 0)), coll, level)
        KM.place(pcs['BodyStore_End'], T((0, n_bay * BAY, 0)), coll, level)
        KM.strip(coll, n_bay * BAY + P1, pcs['BodyStore_Rail'], level=level, seg_len=RAIL_SEG)
        KM.place(pcs['BodyStore_Crane'], T((0, crane_y, 0)), coll, level,
                 node_pose={'Lift': T((0, 0, lift)), 'Shuttle': T((CX, 0, lift))})
        PS.carried_body(coll, skid, bodies[1], T((CX, crane_y, SEAT0 + lift)))
        for b in range(n_bay):
            for n in range(1, LEVELS + 1):
                for k in (-1, 1):
                    if (b == 1 and n == 3 and k > 0) or rng.random() < 0.18:
                        continue
                    PS.carried_body(coll, skid, rng.choice(bodies), T((k * CX, b * BAY + CY, seat(n))))
    rng.seed(7)
    coll = K.collection('PreviewStore')
    run(coll)
    KM.scale_figure(coll, (0.75, -2.0, 0.0), 0.3)
    hero = ((4.5, -13.0, 13.0), (0.0, 9.0, 4.0), 30)
    KM.render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Side', (14.0, -4.0, 5.0), (2.5, 10.0, 4.0), 30), out('side'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Aisle', (-0.5, -3.5, 1.8), (0.4, crane_y, 4.5), 24), out('aisle'), res,
              spp)
    coll.hide_render = True
    c = K.collection('PreviewCrane')
    KM.place(pcs['BodyStore_Crane'], Matrix.Identity(4), c, 0)
    PS.carried_body(c, skid, bodies[2], T((0, 0, SEAT0)))
    KM.scale_figure(c, (1.2, 4.6, 0.0), 0.2)
    KM.render(scene, KM.camera(scene, 'Cam_Crane', (9.0, -7.0, 5.0), (0.0, 0.0, 3.6), 30), out('crane'), res, spp)
    c.hide_render = True
    for lvl in (1, 2):
        rng.seed(7)
        cl = K.collection(f'PreviewStore_LOD{lvl}')
        run(cl, lvl)
        KM.render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 625), spp)
        cl.hide_render = True


def main():
    global LEVELS, LH
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--levels', type=int, default=4)
    ap.add_argument('--level-height', type=float, default=2.0)
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--no-render', action='store_true')
    args = ap.parse_args(argv)
    LEVELS, LH = args.levels, args.level_height
    if LH < PS.LOAD_TOP + RAIL_H + MID_H + 0.02 - 1e-6:
        print(f'[{PREFIX}] warning: a {LH} m level leaves no room for a body ({PS.LOAD_TOP} m on its skid)')
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))   # OptiX bakes black here
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(BUILD_DIR, exist_ok=True)
    os.makedirs(OUT_DIR, exist_ok=True)
    pieces = build_kit()
    KM.bake_kit(pieces, OUT_DIR, PREFIX, args.bake, args.save, weights=WEIGHTS, ao_distance=0.5)
    for pc in pieces:
        KM.build_lods(pc)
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
    print(f'[{PREFIX}] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
