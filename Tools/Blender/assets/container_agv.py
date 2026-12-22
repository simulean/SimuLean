"""
SimuLean model: container-container AGV — a battery-powered, driverless container carrier (no cab) that shuttles
boxes between the quay cranes and the yard blocks.  Generic, no brand, logo or trade name.  Derived from the
pattern of spmt.py (long flat deck, steerable running gear) and built through station_parts.station_main with the
vehicle frame (turn 0).  One piece, one material / atlas.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/container_agv.py -- [--look | --baked] [--quick] [--out DIR]

    --look     no bake / export: the spec check against specs/ContainerAgv.json and one contact sheet with a 40 ft
               container on the deck, a person, two 20 ft boxes and close-ups (previews/container_agv/).
    (neither)  the bake + FBX export (station_main): Assets/SimuLean.Unity/Art/Models/ContainerAgv/ContainerAgv.fbx.

Real-world reference: automated container-container AGVs — a long low frame about 14.5 x 3.0 m, deck about 1.6 m,
two axle lines of large single tyres near the ends, both ends alike (bumper ends with vertical grilles, safety
scanners, lamps), machinery and battery boxes slung under the deck between the axles, container guides standing on
the deck at the box corners and ends.  Library orange frame, dark grey machinery.

Frame (vehicle frame, README "The model frame"): authored front on -Y = Unity +Z (the vehicle is bi-directional:
"front" names the +Z end only), +Z up, origin on the floor at the deck centre; an authored point (x, y, z) lands
at Unity (-x, z, -y).  Unity left (-X) is authored +X.  Metres.

Dimensions (specs/ContainerAgv.json; container sizes from specs/Container40.json / Container20.json)
    14.5 L x 3.0 W, deck top 1.60, highest point the amber warning beacons (1.82).  Wheels r 0.62, 0.45 wide,
    track 2.4, wheelbase 8.8 (axle lines at +-4.4).  Container guides 0.25 high with 45 deg lead-ins, 15 mm
    outside a 40 ft box's sides and ends; a pair of side guides at mid-length guides the inner ends of two 20 ft
    boxes (their 76 mm gap lies between them).
    Charging contact plate: on the LEFT side (Unity -X) at mid-length, in the middle battery bay, two horizontal
    copper rails in a recessed frame, centre 0.90 m high, its face 1.47 m from the centre line.  The charger
    (container_agv_charger.py) docks its side arm onto it.

Nodes / sockets (Unity axes)
    ContainerAgv          root: chassis, deck, guides, end modules, battery boxes (one renderer)
    Steer_FL/FR/RL/RR    steering yaw about local Y, pivot at the wheel centre (all-wheel steer; F = Unity +Z end,
                         L = Unity -X); the yoke and hub are the node's mesh
        '- Wheel_*       spin about local X, r = 0.62 (UnityVehicleAnimator reads the radius from the mesh)
    LoadSocket           (0, 1.6, 0)       a 40 ft container's Base (deck centre)
    LoadSocket_20A / _20B  (0, 1.6, +-3.067)  two 20 ft containers' Bases (A on the +Z end)
    ChargeSocket         (-1.47, 0.90, 0)  centre of the contact plate's face (left side)
LODs: LOD0 <= 6 000 tris (9 renderers), LOD1 ~2 000 (decimated), LOD2 <= 300: one hand-made proxy of boxes and
prisms including the wheels (steering / wheel nodes have no LOD2 mesh).
"""

import os
import sys
from math import radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
import numpy as np                          # noqa: E402
from mathutils import Matrix, Vector        # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
import station_parts as SP                  # noqa: E402
from simulean_kit import Part, rrect, finish, NB, finalize_material  # noqa: E402

NAME = 'ContainerAgv'

# ---- spec ------------------------------------------------------------------------------------------------------
LEN, WID = L.value(NAME, 'length'), L.value(NAME, 'width')
HL, HW = LEN / 2, WID / 2
DECK = L.value(NAME, 'deck_top')
WR = L.value(NAME, 'wheel_radius')
AX_Y = L.value(NAME, 'wheelbase') / 2
TR_X = L.value(NAME, 'track') / 2
GUIDE_H, GUIDE_GAP = L.value(NAME, 'guide_height'), L.value(NAME, 'guide_clearance')
CHG_Z = L.value(NAME, 'charge_contact_height')
C40 = (L.value('Container40', 'length'), L.value('Container40', 'width'), L.value('Container40', 'height'))
C20 = (L.value('Container20', 'length'), L.value('Container20', 'width'), L.value('Container20', 'height'))
Y20 = C40[0] / 2 - C20[0] / 2               # 20 ft box centres at -+Y20 (A on authored -Y = Unity +Z)
CHG_X = -L.socket(NAME, 'ChargeSocket')[0]  # authored x of the plate face (Unity -X = authored +X)
LIMITS = tuple(L.load_spec(NAME)['budget']['tris'])

WW = 0.45                                   # tyre width
END = 1.15                                  # length of each end module
YE = HL - END                               # deck / end module boundary
BEAM_Z = DECK - 0.28                        # side-beam underside (clears the tyre top, 1.24)
BOX_Z = (0.40, BEAM_Z - 0.02)               # battery / machinery boxes
BOX_X = (0.62, HW - 0.06)                   # their inner / outer face (outer 1.44)
BEAM_H = DECK - BEAM_Z
DT = DECK - 0.04                            # chassis top: the lifting deck (0.04 plate) rests on it
LIFT = L.value(NAME, 'lift_stroke')
DECK_Y = 6.30                               # the deck platform's half length (covers the end guides)
BAY_Y = AX_Y - WR - 0.22                    # battery bays between the wheel wells: |y| < BAY_Y
ORANGE = (0.82, 0.26, 0.02)
MATS = {}
LOD_PLAN = {}
DIMS = {}
WHEELS = {'FL': (TR_X, -AX_Y), 'FR': (-TR_X, -AX_Y), 'RL': (TR_X, AX_Y), 'RR': (-TR_X, AX_Y)}
WEIGHTS = {NAME: 1.0, NAME + '_P2': 0.45}
WEIGHTS.update({f'Steer_{k}': 0.5 for k in WHEELS})
WEIGHTS.update({f'Wheel_{k}': 0.4 for k in WHEELS})


def copper(name):
    mat = M._new(name)
    nb = NB(mat)
    n = nb.noise(1.0, 6, 0.6, vec=nb.scaled(2, 60, 2))
    col = nb.mixc(nb.m('MULTIPLY', n, 0.4), (0.74, 0.29, 0.15), (0.55, 0.21, 0.10))
    return finalize_material(nb, col, nb.mr(n, 0.3, 0.7, 0.2, 0.36), 1.0)


def build_materials():
    MATS.clear()
    MATS.update({
        'Paint': M.paint('Paint', ORANGE, rough=0.38, wear=0.6, dirt=0.8),
        'Hazard': M.paint('Hazard', (0.80, 0.52, 0.01), rough=0.4, wear=0.7,
                          color_fn=M.hazard_fn((0.80, 0.52, 0.01), width=0.10, axis=('x', 'z'))),
        'Housing': M.paint('Housing', (0.14, 0.15, 0.16), rough=0.45, wear=0.3, dirt=0.8),
        'Deck': M.tread_plate('Deck'),
        'Frame': M.dark_steel('Frame', color=(0.07, 0.07, 0.075), rough=0.5),
        'Guide': M.galvanised('Guide'),
        'Tire': M.tire('Tire', WR, lugs=30, chevron=4.0),
        'Rim': M.paint('Rim', (0.45, 0.46, 0.47), rough=0.4, wear=0.4),
        'Rubber': M.rubber('Rubber'),
        'Chrome': M.chrome('Chrome'),
        'Black': M.plastic('Black', color=(0.016, 0.016, 0.018), rough=0.45),
        'Vent': M.plastic('Vent', color=(0.006, 0.006, 0.007), rough=0.8),
        'Scanner': M.plastic('Scanner', color=(0.30, 0.31, 0.30), rough=0.4),
        'Window': M.lens('Window', (0.05, 0.05, 0.06), emit=0.0),
        'Copper': copper('Copper'),
        'LensA': M.lens('LensA', (1.0, 0.45, 0.02)),
        'LensW': M.lens('LensW', (1.0, 0.93, 0.80)),
        'LensR': M.lens('LensR', (1.0, 0.04, 0.02)),
    })


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def mk(name, fn, bevel=0.0, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40.0, 40.0)
    return ob


def bbox(ob):
    co = np.array([tuple(v.co) for v in ob.data.vertices]) @ np.array(ob.matrix_world)[:3, :3].T + \
        np.array(ob.matrix_world)[:3, 3]
    return co.min(axis=0), co.max(axis=0)


# =============================================================================
# body parts
# =============================================================================

def frame_and_deck(p):
    """Side beams (orange), cross beams and the spine (dark), deck plates, end-module tops."""
    for s in (1, -1):
        p.extrude(rrect(0.22, DT - BEAM_Z, 0.03, 2, s * (HW - 0.14), (DT + BEAM_Z) / 2), 'Y', -YE, YE, 'Paint')
    with p.no_bevel():
        deck_rest(p)


def deck_rest(p):
    bx(p, -0.60, 0.60, -YE, YE, 0.55, DT - 0.45, 'Frame')                                # spine
    for y in (-AX_Y, AX_Y):                                                              # axle cross beams
        bx(p, -HW + 0.28, HW - 0.28, y - 0.35, y + 0.35, BEAM_Z + 0.02, DT, 'Frame')
    for y in (-4.6, -1.8, 1.8, 4.6):                                                     # lift cylinder barrels
        p.cylinder((0, y, DT - 0.45), (0, y, DT - 0.20), 0.12, 'Frame', n=10)
        p.cylinder((0, y, DT - 0.22), (0, y, DT - 0.18), 0.15, 'Frame', n=10)


RIBS = 7                                    # transverse frame members between the end blocks
END_BLOCK = 0.40                            # length of the deck's end blocks


def rib_y(k):
    return -DECK_Y + END_BLOCK + k * (2 * (DECK_Y - END_BLOCK)) / (RIBS + 1)


def deck(p):
    """The lifting deck frame (node Deck): orange edge rails proud of the plates, transverse ribs, end blocks
    at both ends, edge skirts, the lift rams under it (chrome, inside the chassis barrels).  The tread plates
    (deck_plates) and the guides are joined into the same node."""
    for sx in (1, -1):                                                                   # edge rails
        bx(p, sx * HW, sx * (HW - 0.16), -DECK_Y, DECK_Y, DT, DECK + 0.03, 'Paint')
    for s in (1, -1):                                                                    # end blocks
        bx(p, -HW + 0.16, HW - 0.16, s * DECK_Y, s * (DECK_Y - END_BLOCK), DT, DECK + 0.015, 'Paint')
    with p.no_bevel():
        for k in range(1, RIBS + 1):                                                     # ribs (raised 8 mm)
            y = rib_y(k)
            bx(p, -HW + 0.16, HW - 0.16, y - 0.06, y + 0.06, DT, DECK + 0.008, 'Paint')
        bx(p, -0.30, 0.30, -DECK_Y + END_BLOCK, DECK_Y - END_BLOCK, DT, DECK - 0.012, 'Frame')   # centre girder
        for sx in (1, -1):
            bx(p, sx * HW, sx * (HW - 0.025), -DECK_Y, DECK_Y, DT - 0.08, DT, 'Paint')
        for y in (-4.6, -1.8, 1.8, 4.6):
            p.cylinder((0, y, DT - 0.75), (0, y, DT), 0.075, 'Chrome', n=10)


def deck_plates(p):
    """Tread plates in the bays between the ribs, 12 mm thick, their top = the deck top (where a box rests)."""
    for k in range(RIBS + 1):
        y0 = -DECK_Y + END_BLOCK if k == 0 else rib_y(k) + 0.06
        y1 = DECK_Y - END_BLOCK if k == RIBS else rib_y(k + 1) - 0.06
        bx(p, -HW + 0.16, HW - 0.16, y0 + 0.005, y1 - 0.005, DECK - 0.012, DECK, 'Deck')


def end_module(p, s):
    """One bumper end (s = -1 front / authored -Y, +1 rear): orange shell with vertical grille slots, rubber
    bumper bar, lamps, beacons; the scanners are added by scanners()."""
    y_in, y_out = s * YE, s * (HL - 0.10)
    z0 = 0.30
    # shell: two outer posts, a top band and a lower band in orange; a dark recessed core behind the slots
    for sx in (1, -1):
        bx(p, sx * HW, sx * (HW - 0.55), y_in, y_out, z0, DT, 'Paint')
    bx(p, -HW + 0.55, HW - 0.55, y_in, y_out, DECK - 0.30, DT, 'Paint')
    bx(p, -HW + 0.55, HW - 0.55, y_in, y_out, z0, 0.75, 'Paint')
    with p.no_bevel():
        end_grille(p, s, y_in, y_out)


def end_grille(p, s, y_in, y_out):
    bx(p, -HW + 0.55, HW - 0.55, y_in, y_out - s * 0.12, 0.75, DECK - 0.30, 'Vent')
    for k in range(5):                                                                   # grille bars
        x = -HW + 0.55 + (k + 0.5) * (2 * HW - 1.1) / 5
        bx(p, x - 0.06, x + 0.06, y_out - s * 0.12, y_out - s * 0.02, 0.75, DECK - 0.30, 'Paint')
    for sx in (1, -1):                                                                   # vertical slots in the posts
        for k in range(2):
            x = sx * (HW - 0.14 - k * 0.12)
            bx(p, x - 0.035, x + 0.035, y_out - s * 0.006, y_out + s * 0.004, 0.95, 1.40, 'Vent')
    # hazard band on the top edge of the end face
    bx(p, -HW + 0.02, HW - 0.02, y_out, y_out + s * 0.012, DECK - 0.18, DT - 0.02, 'Hazard')


def bumpers(p):
    for s in (1, -1):
        y_out = s * (HL - 0.10)
        p.extrude(rrect(0.14, 0.28, 0.05, 2, s * (HL - 0.07), 0.58), 'X', -HW + 0.10, HW - 0.10, 'Rubber')
        for sx in (1, -1):                                                               # bumper brackets
            bx(p, sx * (HW - 0.35), sx * (HW - 0.55), y_out, y_out + s * 0.02, 0.47, 0.69, 'Frame')


def battery_boxes(p):
    """Machinery / battery boxes both sides between the wheel wells; doors added separately."""
    for sx in (1, -1):
        bx(p, sx * BOX_X[0], sx * BOX_X[1], -BAY_Y, BAY_Y, BOX_Z[0], BOX_Z[1], 'Housing')
    # wheel-well walls (dark) inboard of the tyres, and fenders under the beams
    for sx in (1, -1):
        for sy in (1, -1):
            y = sy * AX_Y
            bx(p, sx * 0.62, sx * 0.80, y - WR - 0.20, y + WR + 0.20, 0.30, BEAM_Z, 'Frame')


def doors(p):
    """Three door leaves per side (2 mm proud, 20 mm gaps), the middle left one replaced by the charging bay."""
    n, gap = 3, 0.02
    leaf = (2 * BAY_Y - (n + 1) * gap) / n
    for sx in (1, -1):
        xo = sx * BOX_X[1]
        for i in range(n):
            y0 = -BAY_Y + gap + i * (leaf + gap)
            if sx == 1 and i == 1:
                continue
            bx(p, xo, xo + sx * 0.012, y0, y0 + leaf, BOX_Z[0] + 0.05, BOX_Z[1] - 0.05, 'Housing')
            # louvre band near the top of the leaf
            for k in range(4):
                z = BOX_Z[1] - 0.16 - k * 0.045
                bx(p, xo + sx * 0.012, xo + sx * 0.026, y0 + 0.25, y0 + leaf - 0.25, z - 0.012, z + 0.012, 'Housing')
            bx(p, xo + sx * 0.008, xo + sx * 0.011, y0 + 0.24, y0 + leaf - 0.24, BOX_Z[1] - 0.31, BOX_Z[1] - 0.10,
               'Vent')


def charge_bay(p):
    """The charging contact plate on the left (authored +X) at mid-length: a black recessed frame, an insulating
    back plate, two horizontal copper rails whose faces are the ChargeSocket plane, rubber lead-in lips."""
    xo = BOX_X[1]
    bx(p, xo, xo + 0.012, -0.55, 0.55, CHG_Z - 0.32, CHG_Z + 0.32, 'Black')              # frame (proud)
    bx(p, xo + 0.004, xo + 0.008, -0.45, 0.45, CHG_Z - 0.22, CHG_Z + 0.22, 'Vent')       # insulating back
    for dz in (-0.08, 0.08):
        p.extrude(rrect(0.035, 0.05, 0.008, 1, CHG_X - 0.0175, CHG_Z + dz), 'Y', -0.40, 0.40, 'Copper')
    for dz in (-0.27, 0.27):                                                             # lead-in lips
        bx(p, xo + 0.012, CHG_X + 0.01, -0.50, 0.50, CHG_Z + dz - 0.02, CHG_Z + dz + 0.02, 'Rubber')


def guides(p):
    """Container guides on the deck: side guides at the 40 ft corners and at mid-length, end guides at the 40 ft
    ends; each a block with a 45 deg lead-in on its container side."""
    l2, w2 = C40[0] / 2, C40[1] / 2
    t, h, lead = 0.14, GUIDE_H, 0.10
    for sx in (1, -1):
        x0 = sx * (w2 + GUIDE_GAP)
        x1 = sx * (w2 + GUIDE_GAP + t)
        prof = [(x0, DECK), (x1, DECK), (x1, DECK + h), (x0 + sx * lead, DECK + h), (x0, DECK + h - lead)]
        for yc in (-l2 + 0.45, 0.0, l2 - 0.45):
            p.extrude(prof if sx > 0 else prof[::-1], 'Y', yc - 0.22, yc + 0.22, 'Guide')
            bx(p, x1, x1 + sx * 0.08, yc - 0.12, yc + 0.12, DECK, DECK + 0.10, 'Guide')  # gusset foot
    for sy in (1, -1):
        y0 = sy * (l2 + GUIDE_GAP)
        y1 = sy * (l2 + GUIDE_GAP + t)
        prof = [(y0, DECK), (y1, DECK), (y1, DECK + h), (y0 + sy * lead, DECK + h), (y0, DECK + h - lead)]
        for xc in (-0.75, 0.75):
            p.extrude(prof if sy > 0 else prof[::-1], 'X', xc - 0.22, xc + 0.22, 'Guide')


def lights(p):
    """Amber beacons on the end-module corners, head / tail lamp clusters on both end faces (bi-directional)."""
    for s in (1, -1):
        y_out = s * (HL - 0.10)
        for sx in (1, -1):
            x, y = sx * (HW - 0.22), s * (HL - 0.30)
            p.cylinder((x, y, DT), (x, y, DT + 0.08), 0.085, 'Black', n=10)
            p.lathe([(DT + 0.08, 0.07), (DT + 0.19, 0.065), (DT + 0.22, 0.0)], 10, 'LensA', center=(x, y, 0),
                    axis='Z', cap0=False)
            xl = sx * (HW - 0.30)
            bx(p, xl - 0.13, xl + 0.13, y_out, y_out + s * 0.04, 1.08, 1.24, 'Black')     # lamp housing
            bx(p, xl - 0.12, xl - 0.005, y_out + s * 0.04, y_out + s * 0.05, 1.10, 1.22, 'LensW')
            bx(p, xl + 0.005, xl + 0.12, y_out + s * 0.04, y_out + s * 0.05, 1.10, 1.22, 'LensR')
            bx(p, xl - 0.12, xl + 0.12, y_out + s * 0.04, y_out + s * 0.05, 1.00, 1.06, 'LensA')   # indicator


def scanners(p):
    """Safety laser scanners in the lower corners of both ends (diagonal pairs cover 360 deg) plus a front one in
    each bumper's centre: a housing with a dark cylindrical window."""
    for s in (1, -1):
        y_out = s * (HL - 0.10)
        for sx in (1, -1):
            x = sx * (HW - 0.12)
            bx(p, x - 0.10, x + 0.10, y_out - s * 0.14, y_out + s * 0.06, 0.18, 0.30, 'Scanner')
            p.cylinder((x, y_out - s * 0.04, 0.30), (x, y_out - s * 0.04, 0.38), 0.065, 'Window', n=8)
            p.cylinder((x, y_out - s * 0.04, 0.38), (x, y_out - s * 0.04, 0.41), 0.075, 'Scanner', n=8)


def hardware(p):
    """Door hinges and latches, tie-down lugs, steps; small parts without bevel."""
    n, gap = 3, 0.02
    leaf = (2 * BAY_Y - (n + 1) * gap) / n
    for sx in (1, -1):
        xo = sx * (BOX_X[1] + 0.012)
        for i in range(n):
            if sx == 1 and i == 1:
                continue
            y0 = -BAY_Y + gap + i * (leaf + gap)
            for z in (BOX_Z[0] + 0.12, BOX_Z[1] - 0.12):                                  # hinges at the leaf's -y edge
                p.cylinder((xo + sx * 0.02, y0 + 0.03, z - 0.06), (xo + sx * 0.02, y0 + 0.03, z + 0.06), 0.018, 'Frame', n=6)
            bx(p, xo, xo + sx * 0.035, y0 + leaf - 0.12, y0 + leaf - 0.06, (BOX_Z[0] + BOX_Z[1]) / 2 - 0.09,
               (BOX_Z[0] + BOX_Z[1]) / 2 + 0.09, 'Black')                                 # latch handle
        for k in range(6):                                                                # lugs under the side beam
            y = -YE + 0.6 + k * (2 * YE - 1.2) / 5
            bx(p, sx * (HW - 0.02), sx * (HW - 0.22), y - 0.08, y + 0.08, DECK - BEAM_H - 0.06, DECK - BEAM_H, 'Frame')


def steer_yoke(name, x, y):
    """Steering yoke over the tyre (inboard kingpin up into the frame) and the hub; authored round the origin."""
    sx = 1 if x > 0 else -1

    def f(p):
        xi = -sx * (WW / 2 + 0.06)                                                         # inboard side of the tyre
        p.cylinder((xi, 0, 0), (xi + sx * 0.08, 0, 0), 0.20, 'Frame', n=10)               # hub carrier
        top = DECK - 0.10 - WR
        bx(p, xi - 0.06, xi + 0.06, -0.16, 0.16, -0.12, top - 0.06, 'Frame')              # arm up to the slew ring
        p.cylinder((xi, 0, top - 0.06), (xi, 0, top), 0.16, 'Frame', n=10)                # slew ring
    ob = mk(name, f, 0.0)
    ob.location = (x, y, WR)
    return ob


def wheel(name, x, y):
    def f(p):
        h = WW / 2
        prof = [(-h, WR - 0.06), (-h + 0.04, WR), (h - 0.04, WR), (h, WR - 0.06), (h, 0.36), (-h, 0.36)]
        p.lathe(prof, 20, 'Tire', axis='X', mats=['Tire', 'Tire', 'Tire', 'Tire', 'Rubber'])
        p.lathe([(-h + 0.03, 0.36), (h - 0.03, 0.36), (h - 0.06, 0.12), (-h + 0.06, 0.12)], 12, 'Rim', axis='X')
        side = 1 if x > 0 else -1
        p.cylinder((side * (h - 0.06), 0, 0), (side * (h - 0.02), 0, 0), 0.12, 'Rim', n=8)    # hub cap outboard
    ob = mk(name, f, 0.0)
    ob.location = (x, y, WR)
    return ob


# =============================================================================
# build, proxies, LODs
# =============================================================================

def build():
    build_materials()
    parts = {
        'Frame': mk('Frame', frame_and_deck, 0.008),
        'EndF': mk('EndF', lambda p: end_module(p, -1), 0.012),
        'EndR': mk('EndR', lambda p: end_module(p, 1), 0.012),
        'Bumpers': mk('Bumpers', bumpers, 0.0),
        'Boxes': mk('Boxes', battery_boxes, 0.008),
        'Doors': mk('Doors', doors, 0.0),
        'ChargeBay': mk('ChargeBay', charge_bay, 0.0),
        'Lights': mk('Lights', lights, 0.0),
        'Scanners': mk('Scanners', scanners, 0.0),
        'Hardware': mk('Hardware', hardware, 0.0),
    }
    dk = [mk('Platform', deck, 0.006), mk('Guides', guides, 0.0), mk('Plates', deck_plates, 0.0)]
    report_dims(parts, dk)
    print('[container_agv] triangles per part: ' + ', '.join(f'{n} {K.tri_count(o)}' for n, o in parts.items()) +
          ', ' + ', '.join(f'{o.name} {K.tri_count(o)}' for o in dk))
    body = K.join(list(parts.values()), NAME)
    out = [body, K.join(dk, 'Deck')]
    for k, (x, y) in WHEELS.items():
        out.append(steer_yoke(f'Steer_{k}', x, y))
        out.append(wheel(f'Wheel_{k}', x, y))
    fit_lod1(out)
    return out


def proxies():
    """LOD2: one proxy for the whole vehicle (boxes and octagonal wheels)."""
    b = Part(NAME + '_P2')
    for s in (1, -1):
        bx(b, -HW, HW, s * YE, s * (HL - 0.10), 0.30, DT, 'Paint')
        bx(b, -HW + 0.1, HW - 0.1, s * (HL - 0.10), s * (HL - 0.0), 0.44, 0.72, 'Rubber')
        bx(b, s * HW, s * (HW - 0.25), -YE, YE, BEAM_Z, DT, 'Paint')
    for sx in (1, -1):
        bx(b, sx * 0.62, sx * BOX_X[1], -BAY_Y, BAY_Y, BOX_Z[0], BOX_Z[1], 'Housing')
    for x, y in WHEELS.values():
        b.lathe([(-WW / 2, WR), (WW / 2, WR)], 8, 'Tire', center=(x, y, WR), axis='X', a0=radians(22.5))
    bo = b.build(MATS)
    finish(bo, 0.0, 1, 40, 40)
    d = Part('Deck_P2')
    bx(d, -HW, HW, -DECK_Y, DECK_Y, DT, DECK + 0.02, 'Paint')
    do = d.build(MATS)
    finish(do, 0.0, 1, 40, 40)
    return {(NAME, 2): bo, ('Deck', 2): do}


def fit_lod1(objs):
    """Decimation ratios so LOD1 (body + yokes + wheels) lands near the budget."""
    others = [o for o in objs if o.name not in (NAME, 'Deck')]
    for o in others:
        LOD_PLAN[o.name] = (0.35, None)
    LOD_PLAN['Deck'] = (0.4, 'proxy')
    small = sum(int(K.tri_count(o) * 0.35) for o in others) + int(K.tri_count(objs[1]) * 0.4)
    body = objs[0]
    room = LIMITS[1] - small
    r = min(1.0, room / K.tri_count(body) * 0.97)
    for _ in range(12):
        c = K.make_lod(body, r, 'tmp_body')
        n = K.tri_count(c)
        K.remove_objects([c])
        if n <= room:
            break
        r *= 0.92
    LOD_PLAN[NAME] = (r, 'proxy')


def report_dims(parts, dk):
    lo = np.min([bbox(o)[0] for o in list(parts.values()) + dk], axis=0)
    hi = np.max([bbox(o)[1] for o in list(parts.values()) + dk], axis=0)
    gl, gh = bbox(dk[1])
    DIMS['deck_top'] = float(bbox(dk[2])[1][2])
    DIMS.update({'length': float(hi[1] - lo[1]), 'width': float(hi[0] - lo[0]), 'highest_point': float(hi[2]),
                 'guide_height': float(gh[2] - DECK)})
    bl, bh = bbox(parts['ChargeBay'])
    DIMS['charge_face_x'] = float(bh[0])


NODES = {'Deck': ((0.0, 0.0, DT), NAME),
         'LoadSocket': ((0.0, 0.0, DECK), 'Deck'),
         'LoadSocket_20A': ((0.0, -Y20, DECK), 'Deck'),
         'LoadSocket_20B': ((0.0, Y20, DECK), 'Deck'),
         'ChargeSocket': ((CHG_X, 0.0, CHG_Z), NAME)}
for _k, (_x, _y) in WHEELS.items():
    NODES[f'Steer_{_k}'] = ((_x, _y, WR), NAME)
    NODES[f'Wheel_{_k}'] = ((_x, _y, WR), f'Steer_{_k}')


def preview(lods):
    body = lods[NAME][0]
    wheel_lo, wheel_hi = bbox(lods['Wheel_FL'][0])
    info = [f'container 40 ft {C40}, 20 ft {C20} (specs); 20 ft centres at Unity z = +-{Y20:.3f}, gap '
            f'{C40[0] - 2 * C20[0]:.3f}',
            f'charge plate face at authored x = {DIMS["charge_face_x"]:.3f} (socket {CHG_X:.3f}), centre z {CHG_Z}',
            f'body tris {K.tri_count(body)}']
    l2 = C40[0] / 2
    extras_boxes = []
    for s, nm in ((-1, 'Box20A'), (1, 'Box20B')):
        ob = L._box(nm, (C20[1], C20[0], C20[2]), (0.0, s * Y20, DECK), (0.10, 0.25, 0.55) if s < 0 else
                    (0.55, 0.12, 0.08))
        extras_boxes.append(ob)
    lod0 = [ls[0] for ls in lods.values()]
    d0 = lods['Deck'][0]
    up = d0.copy()
    up.data = d0.data.copy()
    bpy.context.scene.collection.objects.link(up)
    up.location = d0.location + Vector((0, 0, LIFT))
    raised = [o for o in lod0 if o is not d0] + [up]
    return dict(
        values={'length': DIMS['length'], 'width': DIMS['width'], 'highest_point': DIMS['highest_point'],
                'guide_height': DIMS['guide_height'], 'wheel_radius': float(wheel_hi[2] - WR),
                'wheelbase': 2 * AX_Y, 'track': 2 * TR_X, 'deck_top': DIMS['deck_top'], 'lift_stroke': LIFT,
                'guide_clearance': GUIDE_GAP, 'charge_contact_height': CHG_Z},
        info=info,
        reference=dict(size=(C40[1], C40[0], C40[2]), center=(0.0, 0.0, DECK), color=(0.55, 0.12, 0.08)),
        extras=[
            dict(name='two 20 ft boxes', loc=(14, -16, 9), target=(0, 0, 1.6), lens=35, objs=lod0 + extras_boxes),
            dict(name='end: bumper, scanners, lamps', loc=(2.6, -HL - 3.2, 1.4), target=(0.3, -HL, 0.9), lens=35),
            dict(name='charging plate (left side)', loc=(HW + 2.4, 1.2, 1.2), target=(HW, 0.0, 0.9), lens=35),
            dict(name='wheel, steering yoke', loc=(HW + 2.2, -AX_Y - 2.4, 1.0), target=(TR_X, -AX_Y, 0.7), lens=35),
            dict(name='guides at a 40 ft corner', loc=(2.8, -l2 - 1.8, 2.8), target=(1.2, -l2, 1.65), lens=35),
            dict(name=f'deck raised {LIFT} m', loc=(-HW - 5.5, -7.5, 3.2), target=(0, -2.0, 1.2), lens=35, objs=raised),
        ])


if __name__ == '__main__':
    SP.station_main(NAME, build, LOD_PLAN, NODES, WEIGHTS, turn=0.0, proxies=proxies, proxy_reach={NAME: 0.08},
                    preview=preview, uv_margin=0.002)
