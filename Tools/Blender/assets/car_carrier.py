"""
SimuLean asset: car carrier for the finished-car dispatch -- a low-deck tractor with a headrack and an open
two-deck semi-trailer (3 axles), eight car positions.  Generic design, no brands or marks.  One FBX, one atlas
(CarCarrier_*.png, CarCarrier.mat).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/car_carrier.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look]

Outputs
    Assets/SimuLean.Unity/Art/Models/CarCarrier/CarCarrier.fbx + CarCarrier_*.png
    Tools/Blender/build/CarCarrier.blend, Tools/Blender/previews/carcarrier_*.png

Frame (as truck_trailer.py, the vehicle frame): authored +X = Unity +X, authored +Y = Unity +Z (FORWARD, the
travel direction), authored +Z = Unity +Y.  Metres.  Unity position of an authored (x, y, z) is (x, z, y).
Pivot = the ground at the centre of the combination's footprint (front bumper at z = +10.375, trailer rear at
z = -10.375).  Exported with no turn (front = travel = Unity +Z).

CarCarrier  20.75 L x 2.55 W x 2.76 H empty (about 4.3 m loaded with the CarBody, 1.63 m high).  Eight
            CarBody positions (4.30 m bodies) need about 20.7 m of combination on two decks: a 16.5 m
            combination holds six or seven of them, so the carrier is sized to the bodies (EU car
            transporters with load supports reach 20.75 m).
            Tractor: low-deck cab-over 4x2 (dark blue cab, anthracite frames, 315/45 R22.5 wheels r 0.43, wheelbase 4.15 m, fifth
            wheel 1.00 m) carrying one car on its chassis (deck 0.94 m) and two on a headrack over the cab
            (deck 2.68 m, the front car over the windscreen).  Trailer: steel frame, gooseneck, low lower deck
            (0.45 m) rising to 0.85 m over three axles (r 0.385, 1.31 m spacing), side columns with hydraulic
            cylinders, an upper deck (2.30 m), wheel chocks at every position, stowed rear ramps.
    Car sockets (bare Transforms; put a CarBody root there with identity rotation: nose = +Z; the deck top
    is the body's ground)
        Car_1  (0, 2.68,  8.975)  headrack, over the cab        Car_5  (0, 0.94,  6.225)  tractor chassis
        Car_2  (0, 2.68,  4.575)  headrack, over the coupling   Car_6  (0, 0.45,  0.675)  trailer, lower
        Car_3  (0, 2.30,  0.125)  trailer, upper (UpperDeck)    Car_7  (0, 0.45, -3.725)  trailer, lower
        Car_4  (0, 2.30, -4.275)  trailer, upper (UpperDeck)    Car_8  (0, 0.85, -8.125)  trailer, over the axles
    Nodes
        Steer_FL / Steer_FR  (+-1.03, 0.43, 9.075): steering yaw about local Y; '- Wheel_FL / Wheel_FR spin
                             about local X (r 0.43)
        Axle_R               (0, 0.43, 4.925): tractor rear twin wheels, spin about local X
        Trailer              (0, 1.00, 3.625): the kingpin -- the whole trailer; yaw about local Y to articulate
          |- Axle_1..3       (0, 0.385, -7.025 / -8.335 / -9.645): spin about local X (r 0.385)
          |- UpperDeck       (0, 2.30, -2.075): the trailer's upper deck with Car_3 / Car_4; translate local Y
          |                  -1.10 .. 0 to lower it for loading (only with Car_6 / Car_7 empty)
          '- Car_3, Car_4 (under UpperDeck), Car_6..8
LOD2 merges the wheels into their vehicle (tractor body / Trailer) and the UpperDeck into the Trailer.
"""

import os
import sys
import argparse
import time
from math import pi

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import V, NB, rrect, finalize_material  # noqa: E402
import warehouse_load_units as LU                     # noqa: E402
import tugger_train as TT                   # noqa: E402  (Vehicle, mk, bake, export)
import truck_trailer as TR                  # noqa: E402  (truck materials)

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = os.path.join(REPO, 'Assets', 'SimuLean.Unity', 'Art', 'Models', 'CarCarrier')
CARBODY_DIR = os.path.join(REPO, 'Assets', 'SimuLean.Unity', 'Art', 'Models', 'CarBody')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'CarCarrier'
MATS = TT.MATS

LT = 20.75                                  # combination length
Y0 = LT / 2
WT, WS = 0.43, 0.385                        # tractor / trailer wheel radius
HALF = 1.27                                 # half width
TRK_X, TRK_W = 0.78, 0.50                   # deck tracks: centre x, width
CAB = 1.90                                  # cab depth
FRONT_AXLE, REAR_AXLE = 1.30, 5.45          # (distances from the front bumper)
KING = 6.75
TR_AXLES = (17.40, 18.71, 20.02)
D_TRACTOR, D_HEAD, D_LOW, D_HIGH, D_UP = 0.94, 2.68, 0.45, 0.85, 2.30
RAMP0, RAMP1 = 15.90, 16.70                 # lower deck rises from D_LOW to D_HIGH over the axles
UP_FRONT, UP_REAR = 8.02, 17.00             # trailer upper deck extent
HEAD_FRONT, HEAD_REAR = -0.80, 8.00         # headrack deck extent
CAR_L, CAR_FW, CAR_RW, CAR_WR = 4.30, 1.30, 1.35, 0.345   # CarBody length, wheel offsets, wheel radius

# (socket, centre distance from the front bumper, deck height, carried by)
CARS = (('Car_1', 1.40, D_HEAD, None), ('Car_2', 5.80, D_HEAD, None),
        ('Car_3', 10.25, D_UP, 'UpperDeck'), ('Car_4', 14.65, D_UP, 'UpperDeck'),
        ('Car_5', 4.15, D_TRACTOR, None), ('Car_6', 9.70, D_LOW, 'Trailer'),
        ('Car_7', 14.10, D_LOW, 'Trailer'), ('Car_8', 18.50, D_HIGH, 'Trailer'))


def Y(d):
    """Authored y of a point d metres behind the front bumper."""
    return Y0 - d


def lower_deck_z(d):
    if d <= RAMP0:
        return D_LOW
    if d >= RAMP1:
        return D_HIGH
    return D_LOW + (D_HIGH - D_LOW) * (d - RAMP0) / (RAMP1 - RAMP0)


# =============================================================================
# materials
# =============================================================================

def track_plate(name):
    """Galvanised deck track: rows of pressed oval holes (dark) with raised rims."""
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    fy = nb.m('FRACT', nb.m('DIVIDE', y, 0.075))
    fx = nb.m('FRACT', nb.m('DIVIDE', nb.m('ADD', x, 3.0), 0.085))
    hole = LU.mul(nb, LU.band(nb, fy, 0.5, 0.28, 0.04), LU.band(nb, fx, 0.5, 0.18, 0.04))
    up = nb.mr(nb.xyz(nb.geo.outputs['Normal'])[2], 0.6, 0.9)
    hole = nb.m('MULTIPLY', hole, up)
    spangle = nb.noise(90.0, 2, 0.5)
    col = nb.mixc(nb.mr(spangle, 0.35, 0.65), (0.36, 0.37, 0.38), (0.50, 0.51, 0.52))
    col = nb.mixc(nb.mr(nb.noise(2.0, 5, 0.6), 0.45, 0.75, 0.0, 0.45), col, (0.12, 0.11, 0.10))
    col = nb.mixc(hole, col, (0.01, 0.01, 0.011))
    col = LU.common_dirt(nb, col, cav=0.5, dust=0.4)
    nrm = nb.bump(nb.m('MULTIPLY', hole, -1.0), 0.6, 0.004)
    return finalize_material(nb, col, nb.mixf(hole, 0.45, 0.9), nb.mixf(hole, 0.9, 0.0), nrm)


def build_materials():
    TR.build_materials()
    MATS.update({
        'Frame': M.paint('Frame', (0.10, 0.105, 0.115), rough=0.40, wear=0.7),     # anthracite: the cars stand out
        'CabPaint': M.paint('CabPaint', (0.035, 0.11, 0.32), rough=0.30, wear=0.25),   # a coloured cab, not a grey box
        'TrackPlate': track_plate('TrackPlate'),
        'HydBody': M.paint('HydBody', (0.02, 0.02, 0.022), rough=0.4, wear=0.3),
        'Chrome': M.chrome('Chrome'),
        'TireT': M.tire('TireT', WT - 0.003, lugs=40, chevron=4.0),
        'TireS': M.tire('TireS', WS - 0.003, lugs=36, chevron=4.0),
    })


bx = LU.bx
mk = TT.mk
tube = TT.tube


def wheel(p, r, w, tire, rim='Alu'):
    """Truck wheel at the origin, axle along X (the truck_trailer wheel, scaled to radius r)."""
    h = w / 2
    k = r / 0.53
    pts = [(-h * 0.3, 0.0), (-h * 0.3, 0.09 * k), (-h * 0.55, 0.12 * k), (-h * 0.6, 0.26 * k),
           (-h * 0.85, 0.29 * k), (-h, 0.31 * k), (-h, 0.46 * k), (-h * 0.85, r - 0.008), (0.0, r),
           (h * 0.85, r - 0.008), (h, 0.46 * k), (h, 0.31 * k), (h * 0.85, 0.29 * k), (h * 0.6, 0.26 * k),
           (h * 0.55, 0.12 * k), (h * 0.3, 0.09 * k), (h * 0.3, 0.0)]
    mats = [rim] * 4 + [tire] * 8 + [rim] * 4
    p.lathe(pts, 24, rim, axis='X', mats=mats, cap0=False, cap1=False)


def chocks(p, cars):
    """Yellow wheel chocks: one before each front wheel and one behind each rear wheel, both tracks."""
    prof = [(0.0, 0.0), (0.17, 0.0), (0.17, 0.11), (0.12, 0.11), (0.0, 0.025)]   # (away from the tyre, up)
    for _, dc, zdeck, _c in cars:
        for dw, sgn in ((dc - CAR_FW, -1), (dc + CAR_RW, 1)):       # front wheel: chock ahead; rear: behind
            pts = [(Y(dw + sgn * (0.12 + a)), zdeck + v) for a, v in prof]
            if sgn < 0:
                pts.reverse()
            for s in (1, -1):
                p.extrude(pts, 'X', s * TRK_X - 0.17, s * TRK_X + 0.17, 'Yellow')


def tracks(p, d0, d1, z, zfn=None, n=1):
    """Two deck tracks (x = +-TRK_X) from d0 to d1 with top at z (or zfn(d), sampled n segments)."""
    for s in (1, -1):
        x0, x1 = s * TRK_X - TRK_W / 2, s * TRK_X + TRK_W / 2
        if zfn is None:
            bx(p, x0, x1, Y(d1), Y(d0), z - 0.06, z, 'TrackPlate')
            for xe in (x0, x1):                                     # raised edge flanges
                bx(p, xe - 0.006, xe + 0.006, Y(d1), Y(d0), z - 0.06, z + 0.04, 'Frame')
        else:
            prof = []
            for i in range(n + 1):
                d = d0 + (d1 - d0) * i / n
                prof.append((Y(d), zfn(d)))
            top = [(y_, z_) for y_, z_ in prof]
            bot = [(y_, z_ - 0.06) for y_, z_ in reversed(prof)]
            p.extrude(top + bot, 'X', x0, x1, 'TrackPlate')


# =============================================================================
# tractor
# =============================================================================

def build():
    yf = Y(0.0)
    yc = Y(CAB)

    def cab(p):
        rings = []
        for z, k, dy in ((1.00, 1.0, 0.0), (1.80, 1.0, 0.0), (1.92, 1.0, 0.02), (2.36, 0.985, 0.12),
                         (2.47, 0.96, 0.16)):
            L = (yf - dy - 0.12) - yc
            rings.append([V((u, yc + L / 2 + v, z)) for u, v in rrect(2.48 * k, L, 0.16, 4)])
        p.loft(rings, 'CabPaint')

    def cab_front(p):
        bx(p, -0.95, 0.95, yf - 0.125, yf - 0.105, 1.22, 1.75, 'Grille')
        wz = (1.95, 2.34)
        wy = [yf - 0.12 - 0.02 - (0.12 * (z - 1.92) / 0.44) + 0.012 for z in wz]
        v = [V((-1.10, wy[0], wz[0])), V((1.10, wy[0], wz[0])), V((1.10, wy[1], wz[1])), V((-1.10, wy[1], wz[1]))]
        p.add(v + [V((q.x, q.y - 0.01, q.z)) for q in v],
              [(3, 2, 1, 0), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], 'Glass')
        for s in (1, -1):
            bx(p, s * 1.241, s * 1.25, yc + 0.45, yc + 1.40, 1.88, 2.30, 'Glass')              # door windows
            bx(p, s * 1.20, s * 1.25, yc + 0.40, yc + 1.45, 1.05, 1.82, 'CabPaint')           # door
            bx(p, s * 1.0, s * 1.22, yc + 0.35, yc + 1.40, 0.45, 0.50, 'Black')               # steps
            bx(p, s * 1.0, s * 1.22, yc + 0.35, yc + 1.40, 0.75, 0.80, 'Black')
            tube(p, (s * 1.27, yf - 0.45, 2.05), (s * 1.42, yf - 0.35, 2.05), 0.02, 'Black', n=8)  # mirrors
            p.box((s * 1.45, yf - 0.38, 2.20), (0.05, 0.10, 0.38), 'Black')
            bx(p, s * 1.425, s * 1.426, yf - 0.42, yf - 0.34, 2.03, 2.37, 'Mirror')
        bx(p, -1.25, 1.25, yf - 0.20, yf, 0.50, 1.00, 'Chassis')                              # bumper
        for s in (1, -1):
            bx(p, s * 0.75, s * 1.15, yf, yf + 0.01, 0.75, 0.90, 'LensW')
        bx(p, -1.15, 1.15, yf - 0.30, yf - 0.10, 2.36, 2.40, 'Black')                         # sun visor

    def chassis(p):
        for s in (1, -1):
            bx(p, s * 0.40, s * 0.50, Y(7.25), Y(0.30), 0.62, 0.86, 'Chassis')
        for d in (0.6, 2.4, 4.2, 6.0, 7.1):
            bx(p, -0.40, 0.40, Y(d) - 0.04, Y(d) + 0.04, 0.66, 0.84, 'Chassis')
        bx(p, -1.22, 1.22, Y(7.25), Y(7.15), 0.42, 0.58, 'Chassis')                           # rear bar
        p.loft([[V((u, Y(KING) + v, 0.86)) for u, v in K.circle(0.42, 20)],
                [V((u, Y(KING) + v, 1.00)) for u, v in K.circle(0.42, 20)]], 'Black')        # fifth wheel
        p.loft([[V((0.95 + u, Y(2.9) + v, 0.55)) for u, v in rrect(0.40, 1.0, 0.12, 3)],
                [V((0.95 + u, Y(2.9) + v, 0.85)) for u, v in rrect(0.40, 1.0, 0.12, 3)]], 'Alu')   # fuel tank
        bx(p, -1.15, -0.70, Y(3.4), Y(2.4), 0.50, 0.85, 'Chassis')                            # battery box
        for s in (1, -1):                                                                    # mudguards
            bx(p, s * 0.55, s * 1.26, Y(REAR_AXLE + 0.55), Y(REAR_AXLE - 0.55), 0.865, 0.878, 'Black')
            bx(p, s * 0.60, s * 1.24, Y(REAR_AXLE + 0.57), Y(REAR_AXLE + 0.55), 0.30, 0.878, 'Black')
            bx(p, s * 0.80, s * 1.25, Y(FRONT_AXLE + 0.45), Y(FRONT_AXLE - 0.45), 0.96, 1.0, 'Black')
        # car deck on the chassis: outriggers + tracks
        for d in (2.3, 3.4, 4.6, 6.2):
            bx(p, -1.06, 1.06, Y(d) - 0.04, Y(d) + 0.04, D_TRACTOR - 0.14, D_TRACTOR - 0.06, 'Frame')
        tracks(p, 1.98, 6.40, D_TRACTOR)

    def headrack(p):
        for d in (1.98, 6.45):                                                               # posts
            for s in (1, -1):
                bx(p, s * 1.14, s * 1.24, Y(d) - 0.06, Y(d) + 0.06, 0.62, D_HEAD - 0.16, 'Frame')
                bx(p, s * 0.50, s * 1.14, Y(d) - 0.05, Y(d) + 0.05, 0.66, 0.80, 'Frame')        # outrigger
                # hydraulic cylinder beside each post
                tube(p, (s * 1.21, Y(d) - 0.14, 0.95), (s * 1.21, Y(d) - 0.14, 1.85), 0.055, 'HydBody', n=12)
                tube(p, (s * 1.21, Y(d) - 0.14, 1.85), (s * 1.21, Y(d) - 0.14, D_HEAD - 0.17), 0.03, 'Chrome', n=10)
                bx(p, s * 1.15, s * 1.25, Y(d) - 0.22, Y(d) - 0.06, 0.88, 0.95, 'Frame')
        for s in (1, -1):                                                                    # side beams
            bx(p, s * 1.10, s * 1.24, Y(HEAD_REAR), Y(HEAD_FRONT), D_HEAD - 0.16, D_HEAD - 0.04, 'Frame')
        for d in (HEAD_FRONT + 0.10, 0.9, 2.0, 3.4, 4.8, 6.45, HEAD_REAR - 0.10):
            bx(p, -1.12, 1.12, Y(d) - 0.04, Y(d) + 0.04, D_HEAD - 0.15, D_HEAD - 0.06, 'Frame')
        tracks(p, HEAD_FRONT, HEAD_REAR, D_HEAD)
        for s in (1, -1):                                                                    # front stops
            bx(p, s * TRK_X - TRK_W / 2, s * TRK_X + TRK_W / 2, Y(HEAD_FRONT) - 0.04, Y(HEAD_FRONT), D_HEAD,
               D_HEAD + 0.10, 'Yellow')

    # =========================================================================
    # trailer
    # =========================================================================

    def trailer_frame(p):
        yk = Y(KING)
        bx(p, -0.55, 0.55, Y(7.45), Y(6.38), 1.00, 1.40, 'Frame')                            # gooseneck box
        p.cylinder((0, yk, 0.93), (0, yk, 1.00), 0.045, 'DarkSteel', n=12)                   # kingpin
        bx(p, -0.80, 0.80, Y(7.10), Y(6.40), 1.00, 1.02, 'DarkSteel')                        # kingpin plate
        for s in (1, -1):
            # neck drops to the low side beams
            p.sweep([(s * 0.50, Y(6.90), 1.20), (s * 1.16, Y(7.25), 1.15), (s * 1.16, Y(8.05), 0.35)],
                    rrect(0.12, 0.20, 0.01, 1), 'Frame')
            # side beams: low, rising over the axles
            prof = [(Y(7.95), 0.25), (Y(RAMP0 + 0.1), 0.25), (Y(RAMP1 + 0.1), 0.65), (Y(LT - 0.05), 0.65),
                    (Y(LT - 0.05), D_HIGH - 0.06), (Y(RAMP1 - 0.05), D_HIGH - 0.06), (Y(RAMP0 - 0.05), D_LOW - 0.06),
                    (Y(7.95), D_LOW - 0.06)]
            p.extrude(prof, 'X', s * 1.08, s * 1.22, 'Frame')
            bx(p, s * 1.22, s * 1.224, Y(15.6), Y(8.2), 0.30, 0.34, 'Contour')
            bx(p, s * 1.22, s * 1.224, Y(LT - 0.2), Y(17.0), 0.70, 0.74, 'Contour')
        for d in (8.4, 9.6, 10.8, 12.0, 13.2, 14.4, 15.6):                                   # cross members
            bx(p, -1.10, 1.10, Y(d) - 0.04, Y(d) + 0.04, D_LOW - 0.16, D_LOW - 0.06, 'Frame')
        for d in (16.9, 17.9, 19.2, 20.5):
            bx(p, -1.10, 1.10, Y(d) - 0.04, Y(d) + 0.04, D_HIGH - 0.16, D_HIGH - 0.06, 'Frame')
        tracks(p, 7.50, RAMP0, D_LOW)
        tracks(p, RAMP0, RAMP1, None, lower_deck_z, 4)
        tracks(p, RAMP1, LT - 0.05, D_HIGH)
        for d in TR_AXLES:                                                                   # axles + suspension
            p.cylinder((-1.0, Y(d), WS), (1.0, Y(d), WS), 0.065, 'Chassis', n=10)
            for s in (1, -1):
                bx(p, s * 0.58, s * 0.70, Y(d) - 0.30, Y(d) + 0.45, 0.42, 0.66, 'Chassis')
                p.cylinder((s * 0.64, Y(d) + 0.22, 0.48), (s * 0.64, Y(d) + 0.22, 0.66), 0.10, 'Black', n=12)
        for s in (1, -1):                                                                    # mudguards
            bx(p, s * 0.92, s * 1.26, Y(TR_AXLES[2] + 0.55), Y(TR_AXLES[0] - 0.55), D_HIGH - 0.075, D_HIGH - 0.06,
               'Black')
        for s in (1, -1):                                                                    # landing legs
            bx(p, s * 0.40, s * 0.50, Y(7.35), Y(7.25), 0.06, 1.00, 'Chassis')
            bx(p, s * 0.36, s * 0.54, Y(7.40), Y(7.20), 0.0, 0.03, 'Chassis')
        # columns + hydraulic cylinders of the upper deck
        for d in (7.85, 12.30, 16.85):
            zb = 0.25 if d < RAMP0 else 0.65
            for s in (1, -1):
                bx(p, s * 1.13, s * 1.25, Y(d) - 0.06, Y(d) + 0.06, zb, D_UP - 0.18, 'Frame')
                tube(p, (s * 1.19, Y(d) + 0.16, zb + 0.12), (s * 1.19, Y(d) + 0.16, 1.45), 0.055, 'HydBody', n=12)
                bx(p, s * 1.13, s * 1.25, Y(d) + 0.06, Y(d) + 0.24, zb, zb + 0.10, 'Frame')
        # rear end: posts, lights, underrun bar, stowed loading ramps
        for s in (1, -1):
            bx(p, s * 1.10, s * 1.24, Y(LT), Y(LT - 0.12), 0.65, 2.22, 'Frame')
            bx(p, s * 0.70, s * 1.15, Y(LT) - 0.02, Y(LT), 0.66, 0.78, 'LensR')
            bx(p, s * 0.95, s * 1.12, Y(LT) - 0.021, Y(LT) - 0.015, 0.68, 0.76, 'LensA')
            bx(p, s * TRK_X - TRK_W / 2 + 0.02, s * TRK_X + TRK_W / 2 - 0.02, Y(LT), Y(LT) + 0.06, D_HIGH,
               D_HIGH + 1.35, 'TrackPlate')                                                    # ramp, stowed up
        bx(p, -1.10, 1.10, Y(LT), Y(LT) + 0.08, 2.15, 2.22, 'Frame')
        bx(p, -1.12, 1.12, Y(LT - 0.1) - 0.06, Y(LT - 0.1) + 0.06, 0.35, 0.50, 'Chassis')     # underrun bar
        for s in (1, -1):
            bx(p, s * 0.40, s * 0.52, Y(LT - 0.1), Y(LT - 0.6), 0.45, D_HIGH - 0.16, 'Chassis')

    def upper(p):
        for s in (1, -1):
            bx(p, s * 1.10, s * 1.24, Y(UP_REAR), Y(UP_FRONT), D_UP - 0.18, D_UP - 0.04, 'Frame')
        for d in (UP_FRONT + 0.08, 9.4, 10.8, 12.3, 13.7, 15.2, UP_REAR - 0.08):
            bx(p, -1.12, 1.12, Y(d) - 0.04, Y(d) + 0.04, D_UP - 0.15, D_UP - 0.06, 'Frame')
        tracks(p, UP_FRONT, UP_REAR, D_UP)
        for d in (7.85, 12.30, 16.85):                                                       # cylinder rods
            for s in (1, -1):
                tube(p, (s * 1.19, Y(d) + 0.16, 1.45), (s * 1.19, Y(d) + 0.16, D_UP - 0.18), 0.03, 'Chrome', n=10)
                bx(p, s * 1.13, s * 1.25, Y(d) + 0.06, Y(d) + 0.24, D_UP - 0.24, D_UP - 0.18, 'Frame')
        for s in (1, -1):                                                                    # rear stop
            bx(p, s * TRK_X - TRK_W / 2, s * TRK_X + TRK_W / 2, Y(UP_REAR), Y(UP_REAR) + 0.04, D_UP, D_UP + 0.10,
               'Yellow')

    head_cars = [c for c in CARS if c[3] is None]
    up_cars = [c for c in CARS if c[3] == 'UpperDeck']
    tr_cars = [c for c in CARS if c[3] == 'Trailer']
    parts = [mk('CC_Cab', cab, 0.01, 2, weight=0.55), mk('CC_Front', cab_front, 0.004, 1, weight=0.7),
             mk('CC_Chassis', chassis, 0.004, 1, weight=0.4), mk('CC_Headrack', headrack, 0.004, 1, weight=0.35),
             mk('CC_HeadChocks', lambda p: chocks(p, head_cars), 0.003, 1, weight=0.6)]
    tparts = [mk('CC_Trailer', trailer_frame, 0.004, 1, weight=0.35),
              mk('CC_TrChocks', lambda p: chocks(p, tr_cars), 0.003, 1, weight=0.6)]
    uparts = [mk('CC_Upper', upper, 0.004, 1, weight=0.35),
              mk('CC_UpChocks', lambda p: chocks(p, up_cars), 0.003, 1, weight=0.6)]
    plan = {'CC_Cab': (0.35, 0.2), 'CC_Front': (0.35, 0.15), 'CC_Chassis': (0.35, 0.08),
            'CC_Headrack': (0.4, 0.12), 'CC_HeadChocks': (0.5, None), 'CC_Trailer': (0.35, 0.10),
            'CC_TrChocks': (0.5, None), 'CC_Upper': (0.4, 0.12), 'CC_UpChocks': (0.5, None)}
    nodes = {None: parts, 'Trailer': tparts, 'UpperDeck': uparts}
    pivots = {'Trailer': (0, Y(KING), 1.00), 'UpperDeck': (0, Y((UP_FRONT + UP_REAR) / 2), D_UP)}
    parents = {'UpperDeck': 'Trailer'}
    merge = {'UpperDeck': 'Trailer'}
    for side, sx in (('L', -1), ('R', 1)):
        n = f'Wheel_F{side}'
        nodes[n] = [mk(f'CC_{n}', lambda p: wheel(p, WT, 0.315, 'TireT'), 0.0, weight=0.4,
                       loc=(sx * 1.03, Y(FRONT_AXLE), WT))]
        pivots[n] = (sx * 1.03, Y(FRONT_AXLE), WT)
        parents[n] = f'Steer_F{side}'
        plan[f'CC_{n}'] = (0.35, 0.08)
        merge[n] = None
    rw = []
    for s, x in (('LO', -1.08), ('LI', -0.75), ('RI', 0.75), ('RO', 1.08)):
        rw.append(mk(f'CC_Wheel_{s}', lambda p: wheel(p, WT, 0.315, 'TireT'), 0.0, weight=0.4,
                     loc=(x, Y(REAR_AXLE), WT)))
        plan[rw[-1].name] = (0.35, 0.08)
    nodes['Axle_R'] = rw
    pivots['Axle_R'] = (0, Y(REAR_AXLE), WT)
    merge['Axle_R'] = None
    for i, d in enumerate(TR_AXLES, 1):
        n = f'Axle_{i}'
        ws = [mk(f'CC_{n}{s}', lambda p: wheel(p, WS, 0.30, 'TireS'), 0.0, weight=0.35, loc=(sx * 1.10, Y(d), WS))
              for s, sx in (('L', -1), ('R', 1))]
        nodes[n] = ws
        pivots[n] = (0, Y(d), WS)
        parents[n] = 'Trailer'
        for w in ws:
            plan[w.name] = (0.35, 0.08)
        merge[n] = 'Trailer'
    sockets = {'Steer_FL': (-1.03, Y(FRONT_AXLE), WT), 'Steer_FR': (1.03, Y(FRONT_AXLE), WT)}
    for name, dc, z, carrier in CARS:
        sockets[name] = (0.0, Y(dc), z)
        if carrier:
            parents[name] = carrier
    u = TT.Vehicle('CarCarrier', nodes, pivots, parents, sockets, plan)
    u.merge_into = merge
    return u


# =============================================================================
# LODs (as tugger_train.build_lods, merging each node's far LOD into its own vehicle)
# =============================================================================

def build_lods(u):
    pc = u.piece
    extra2 = {}
    for node, parts in pc.nodes.items():
        stem = f'{u.name}__{node or u.name}'
        levels = []
        for lvl in (1, 2):
            keep = []
            for p in parts:
                rule = u.plan.get(p.name, (1.0, 1.0))[lvl - 1]
                if rule is not None:
                    keep.append(K.make_lod(p, rule, f'{p.name}_L{lvl}', sharp=40))
            if lvl == 2 and node in u.merge_into:
                extra2.setdefault(u.merge_into[node], []).extend(keep)
                continue
            if keep:
                levels.append(K.join(keep, f'{stem}_LOD{lvl}'))
        pc.meshes[node] = [K.join(parts, f'{stem}_LOD0')] + levels
    for target, objs in extra2.items():
        lod2 = pc.meshes[target][2]
        pc.meshes[target][2] = K.join([lod2] + objs, lod2.name)
    for meshes in pc.meshes.values():
        for m in meshes:
            TT.flatten(m)


# =============================================================================
# previews
# =============================================================================

def load_car():
    """CarBody / CarWheel LOD0 from build/CarBody.blend (previews only) and a few paint materials."""
    blend = os.path.join(BUILD_DIR, 'CarBody.blend')
    if not os.path.exists(blend):
        return None, None, []
    with bpy.data.libraries.load(blend, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n in ('CarBody_LOD0', 'CarWheel_LOD0')]
    by = {o.name: o for o in dst.objects}
    mats = []
    for colour in ('Red', 'Silver', 'Blue', None, 'Black', 'Green', 'Silver', 'Red'):
        stem = 'CarBody' if colour is None else f'CarBody_{colour}'
        paths = {k: os.path.join(CARBODY_DIR, f'{stem}_{m}.png') for k, m in
                 (('albedo', 'Albedo'), ('metallic', 'MetallicSmoothness'), ('normal', 'Normal'),
                  ('emission', 'Emission'))}
        if all(os.path.exists(v) for v in paths.values()):
            mats.append(K.make_runtime_material(f'Preview_{stem}', paths))
        else:
            mats.append(None)
    return by.get('CarBody_LOD0'), by.get('CarWheel_LOD0'), mats


def preview_renders(units, quick):
    scene = bpy.context.scene
    u = units[0]
    for o in [u.piece.root] + list(u.piece.root.children_recursive):
        o.hide_render = True
    KM.studio(scene, k=4.0, floor=200)
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'carcarrier_{n}.png')    # noqa: E731
    T, Rz = Matrix.Translation, lambda a: Matrix.Rotation(a, 4, 'Z')    # noqa: E731
    R180 = Matrix.Rotation(pi, 4, 'Z')
    body, cwheel, mats = load_car()

    def put(coll, src, M_, mat=None):
        c = src.copy()
        if mat is not None:
            c.data = src.data.copy()
            c.data.materials.clear()
            c.data.materials.append(mat)
        coll.objects.link(c)
        c.parent = None
        c.hide_render = False
        c.matrix_world = M_

    def rig(coll, level, cars=True):
        KM.place(u.piece, Matrix.Identity(4), coll, level)
        if not (cars and body):
            return
        for k, (name, dc, z, _c) in enumerate(CARS):
            base = T(u.auth_sockets[name])
            put(coll, body, base @ R180, mats[k] if mats else None)
            if cwheel and level == 0:
                for wx in (-0.78, 0.78):
                    for wy in (CAR_FW, -CAR_RW):
                        put(coll, cwheel, base @ T((wx, wy, CAR_WR)) @ (R180 if wx > 0 else Matrix.Identity(4)))
    coll = K.collection('PreviewCarrier')
    rig(coll, 0)
    KM.scale_figure(coll, (2.2, 6.0, 0), 2.0)
    hero = ((15.0, 17.0, 5.0), (0.0, 1.0, 1.8), 30)
    TT._render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    TT._render(scene, KM.camera(scene, 'Cam_Side', (-26.0, 0.0, 2.4), (0.0, 0.0, 2.1), 35), out('side'), res, spp)
    TT._render(scene, KM.camera(scene, 'Cam_Rear', (-7.0, -19.0, 3.0), (0.0, -7.0, 1.6), 32), out('rear'), res, spp)
    coll.hide_render = True
    c = K.collection('PreviewCarrier_Empty')
    rig(c, 0, cars=False)
    TT._render(scene, KM.camera(scene, 'Cam_Empty', *hero), out('empty'), res, spp)
    TT._render(scene, KM.camera(scene, 'Cam_EmptySide', (-26.0, 0.0, 2.4), (0.0, 0.0, 2.1), 35), out('empty_side'),
               res, spp)
    c.hide_render = True
    for lvl in (1, 2):
        c = K.collection(f'PreviewCarrier_LOD{lvl}')
        rig(c, lvl)
        TT._render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 625), spp)
        c.hide_render = True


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
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(BUILD_DIR, exist_ok=True)
    build_materials()
    units = [build()]
    if args.look:
        KM.studio(scene, k=4.0, floor=200)
        KM.render(scene, KM.camera(scene, 'Cam_Look', (15.0, 17.0, 5.0), (0.0, 1.0, 1.8), 30),
                  os.path.join(PREVIEW_DIR, 'carcarrier_look.png'), (1600, 900), 24 if args.quick else 96)
        return
    TT.OUT_DIR, TT.PREFIX, TT.SPACING = OUT_DIR, PREFIX, 30.0
    TT.bake(units, args.bake, args.save)
    build_lods(units[0])
    pieces = [x.piece for x in units]
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    TT.export(units)
    blend = os.path.join(BUILD_DIR, f'{PREFIX}.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    if not args.no_render:
        preview_renders(units, args.quick)
        bpy.ops.wm.save_as_mainfile(filepath=blend)
    print(f'[carcarrier] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
