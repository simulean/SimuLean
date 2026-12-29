"""
SimuLean asset: two parked airliners, static dressing on the apron outside a baggage hall: a low-wing single-aisle twin
and a four-engined full-length double-decker.  One script, the same lofting functions, one data table per aircraft.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/aircraft.py -- --variant single|double [--look [--tile 512]]
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--baked] [--out DIR] [--no-render]

    --variant  single = AircraftSingleAisle, double = AircraftDoubleDeck (specs/<Name>.json)
    --look     no bake: the three LODs with the source materials, the spec check (exit code 1 on a miss) and one contact
               sheet; --tile N renders its tiles N pixels wide (default 256, a sheet of 1024 px) for a closer reading

Outputs
    Assets/SimuLean.Unity/Art/Models/<Name>/<Name>.fbx   (+ 5 PNG maps)      Tools/Blender/build/<Name>.blend

Real-world reference: published plan, side and front drawings for airport planning.  Fuselage outline, wing, tail, engine,
gear and door positions are read from them, in metres from the nose ("station" s below).  Generic livery: off-white body
with a light grey belly, grey wings, one muted accent on the fin and in a thin line along the body; no name, no logo.

Frame as the vehicles: authored front = -Y (Unity +Z, the nose), +Z up (Unity +Y), origin on the floor under the centre
of the overall length, turn 0.  The aircraft's right-hand side is authored -X (Unity +X).

Hierarchy (nothing moves; every LOD is one renderer):
    <Name>                root
    |- Body               the whole aircraft: Body_LOD0 / _LOD1 / _LOD2
    |- HoldDoor_Front     on the body skin at the middle of the front hold door's sill, right-hand side (Unity +X)
    |- HoldDoor_Rear      the same for the rear hold door
    '- NoseGear           on the floor under the nose wheels' axle
The hold doors open low on the round belly: their sills lie well inboard of the body's side (see the sockets' x).

What is geometry and what is texture: window panes, cockpit glazing, the door seams and the cheat line are thin faces laid
on the hull (10-15 mm proud, no depth), so they stay sharp whatever texel density a 37-73 m model gets; the skin's panel
joints are texture only.  LOD2 shows each window row as a strip of the row's mean colour.  LOD1 and LOD2 are lofted again
with fewer sections (not decimated) and take their colours from LOD0's bake.
"""

import os
import sys
from math import sin, cos, pi, radians, sqrt, atan2

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402,F401
import numpy as np                          # noqa: E402
from mathutils.bvhtree import BVHTree       # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
import simulean_modular as KM               # noqa: E402
import station_parts as SP                  # noqa: E402
from simulean_kit import V, Part, rrect     # noqa: E402

NAMES = {'single': 'AircraftSingleAisle', 'double': 'AircraftDoubleDeck'}

# =============================================================================
# the two aircraft (metres; s = distance aft of the nose, x = distance from the centre line, z = height above the floor)
# =============================================================================
# fuselage   s: (top, bottom, half width, height of the widest point); exp: the section's upper / lower superellipse
# wing...    span stations (x or z, leading edge s, trailing edge s, mid height (0 for a fin), thickness)
# cockpit    panes of one side: the windscreen as (x, z) in the front view, the side panes as (s, z)
# tracks     flap-track fairings: (x, half width, lowest z, overhang behind the trailing edge)
# belly      height up to which the body is painted grey; joint: spacing of the skin joints; seam: width of a seam
# doors      (s, sill z, width, height, sides); hold (socket, s, sill z, width, top z); side +1 = left (authored +X), -1 = right

SINGLE = dict(
    fuselage={0.0: (3.16, 3.09, 0.06, 3.13), 0.05: (3.43, 2.83, 0.27, 3.13), 0.15: (3.56, 2.71, 0.40, 3.13),
              0.3: (3.70, 2.58, 0.53, 3.14), 0.6: (3.91, 2.41, 0.75, 3.16), 1.0: (4.13, 2.25, 0.98, 3.21),
              1.35: (4.33, 2.14, 1.13, 3.27), 1.7: (4.65, 2.06, 1.27, 3.33), 2.0: (4.92, 2.00, 1.38, 3.38),
              2.5: (5.21, 1.93, 1.53, 3.47), 3.0: (5.42, 1.87, 1.66, 3.55), 4.0: (5.70, 1.81, 1.84, 3.70),
              5.0: (5.85, 1.80, 1.93, 3.80), 6.0: (5.91, 1.79, 1.965, 3.85), 7.5: (5.93, 1.79, 1.975, 3.86),
              23.5: (5.93, 1.79, 1.975, 3.86), 25.0: (5.93, 1.86, 1.975, 3.88), 26.5: (5.93, 2.00, 1.965, 3.95),
              28.0: (5.93, 2.25, 1.91, 4.06), 30.0: (5.92, 2.67, 1.69, 4.30), 32.0: (5.89, 3.13, 1.34, 4.55),
              34.0: (5.80, 3.66, 0.98, 4.76), 35.5: (5.65, 4.07, 0.72, 4.88), 36.7: (5.47, 4.43, 0.47, 4.96),
              37.3: (5.34, 4.62, 0.33, 4.99), 37.57: (5.24, 4.76, 0.23, 5.0)},
    exp=(2.0, 2.0), length_body=37.57,
    fairing={10.9: (3.0, 2.2, 1.5), 11.6: (3.38, 1.86, 1.95), 12.8: (3.52, 1.68, 2.24), 14.5: (3.50, 1.63, 2.32),
             17.0: (3.30, 1.62, 2.32), 18.8: (3.02, 1.64, 2.22), 20.3: (2.72, 1.72, 1.85), 21.6: (2.35, 1.9, 1.1)},
    wing=[(1.2, 12.30, 18.95, 2.78, 0.86), (2.3, 13.05, 18.95, 2.88, 0.78), (4.0, 13.92, 18.95, 3.00, 0.66),
          (6.5, 15.20, 18.97, 3.30, 0.46), (9.0, 16.49, 19.68, 3.62, 0.34), (12.0, 18.02, 20.58, 3.90, 0.26),
          (15.0, 19.56, 21.50, 4.16, 0.19), (16.2, 20.18, 21.87, 4.27, 0.165), (16.7, 20.62, 22.0, 4.31, 0.13),
          (17.0, 21.10, 22.08, 4.34, 0.07)],
    tail=[(0.3, 31.75, 35.38, 4.55, 0.30), (1.4, 32.46, 35.63, 4.67, 0.26), (3.5, 33.82, 36.10, 4.90, 0.20),
          (5.65, 35.20, 36.60, 5.13, 0.13), (6.05, 35.62, 36.69, 5.18, 0.10), (6.225, 36.10, 36.73, 5.20, 0.05)],
    fin=[(5.35, 28.2, 35.37, 0, 0.50), (5.95, 28.7, 35.49, 0, 0.52), (6.15, 29.55, 35.53, 0, 0.52),
         (6.55, 30.30, 35.61, 0, 0.51), (7.12, 30.98, 35.73, 0, 0.49), (8.30, 32.03, 35.97, 0, 0.42),
         (10.0, 33.48, 36.33, 0, 0.32), (11.2, 34.50, 36.58, 0, 0.24), (11.62, 34.98, 36.67, 0, 0.18),
         (11.80, 35.5, 36.70, 0, 0.08)],
    rudder=(0.70, 0.62), tail_hinge=0.70,
    fence=dict(x=17.02, t=0.06, rows=[(3.80, 21.72, 21.98), (4.05, 21.28, 21.95), (4.34, 20.75, 22.08),
                                      (4.62, 21.55, 22.20), (4.85, 22.12, 22.40)]),
    engines=[dict(x=5.75, s=11.19, z=1.66, lip=0.93, R=1.05, throat=0.86, cowl=3.25, rear=0.82, core=(0.64, 0.42),
                  core_end=4.45, plug_end=4.95, fan=1.0, blades=24, pylon_front=1.0, wing_z=3.18)],
    tracks=[(4.87, 0.17, 2.60, 0.40), (8.30, 0.18, 3.03, 0.55), (11.91, 0.17, 3.36, 0.55)],
    flap=(0.70, 0.12, 0.76), nose_gear=dict(s=5.07, gauge=0.50, r=0.38, w=0.22, top=2.0),
    main_gear=[dict(s=17.71, x=3.795, rows=(0.0,), gauge=0.93, r=0.585, w=0.42, top=2.95)],
    window=(0.23, 0.33, 0.533), rows=[(4.56, 6.18, 27.7)],
    doors=[(5.04, 3.48, 0.92, 1.85, (1, -1)), (29.53, 3.49, 0.88, 1.85, (1, -1)),
           (14.43, 3.88, 0.55, 1.05, (1, -1)), (15.28, 3.88, 0.55, 1.05, (1, -1))],
    hold=[('HoldDoor_Front', 8.16, 1.88, 1.82, 3.12), ('HoldDoor_Rear', 22.69, 1.89, 1.82, 3.12),
          (None, 26.29, 2.14, 0.95, 3.02)],
    exits_glazed=(14.43, 15.28),
    cockpit=dict(front=[(0.04, 4.70), (0.74, 4.76), (0.87, 4.30), (0.17, 4.265), (0.04, 4.31)],
                 side=[[(2.11, 4.71), (2.60, 4.71), (2.60, 4.14), (2.50, 4.145), (1.76, 4.27)],
                       [(2.67, 4.71), (3.10, 4.72), (3.27, 4.58), (3.27, 4.17), (3.23, 4.14), (2.67, 4.14)]],
                 round=0.035),
    cheat=(4.06, 0.13, 3.75, 31.6), seam=0.035, belly=2.50, joint=2.13,
    beacons=[(12.4, 1), (16.0, -1)], blades_top=[(7.6, 0.32), (10.4, 0.32), (24.5, 0.32)])

DOUBLE = dict(
    fuselage={0.0: (4.78, 4.68, 0.09, 4.73), 0.05: (5.18, 4.28, 0.42, 4.73), 0.15: (5.43, 4.10, 0.66, 4.74),
              0.3: (5.66, 3.95, 0.86, 4.75), 0.6: (6.01, 3.73, 1.13, 4.78), 1.0: (6.37, 3.49, 1.41, 4.83),
              1.5: (6.76, 3.29, 1.66, 4.89), 2.0: (7.17, 3.13, 1.87, 4.95), 3.0: (8.00, 2.91, 2.19, 5.07),
              4.0: (8.69, 2.74, 2.46, 5.17), 5.0: (9.22, 2.62, 2.69, 5.25), 6.5: (9.77, 2.48, 2.95, 5.33),
              8.0: (10.12, 2.39, 3.15, 5.38), 10.0: (10.44, 2.31, 3.36, 5.40), 12.0: (10.64, 2.25, 3.48, 5.40),
              14.0: (10.72, 2.22, 3.54, 5.40), 16.0: (10.75, 2.21, 3.57, 5.40), 45.0: (10.75, 2.21, 3.57, 5.40),
              48.0: (10.75, 2.49, 3.56, 5.45), 50.0: (10.73, 2.83, 3.52, 5.55), 52.0: (10.67, 3.20, 3.43, 5.72),
              54.0: (10.56, 3.57, 3.24, 5.95), 57.0: (10.29, 4.15, 2.83, 6.36), 60.0: (10.00, 4.79, 2.33, 6.80),
              63.0: (9.72, 5.48, 1.80, 7.22), 66.0: (9.44, 6.26, 1.27, 7.62), 68.0: (9.22, 6.84, 0.93, 7.88),
              69.4: (9.02, 7.26, 0.66, 8.04), 70.1: (8.82, 7.50, 0.48, 8.10), 70.4: (8.62, 7.66, 0.34, 8.13)},
    exp=(2.25, 2.0), length_body=70.4,
    fairing={15.9: (4.3, 2.9, 2.9), 17.2: (4.90, 2.30, 3.75), 19.5: (5.25, 1.95, 4.20), 24.0: (5.30, 1.72, 4.36),
             31.0: (5.20, 1.65, 4.36), 37.0: (4.95, 1.65, 4.30), 41.0: (4.55, 1.78, 4.02), 44.5: (4.05, 2.02, 3.40),
             46.9: (3.5, 2.4, 2.4)},
    wing=[(2.2, 18.0, 36.5, 3.62, 2.45), (4.5, 20.0, 36.90, 3.82, 2.30), (6.0, 21.35, 37.38, 4.18, 1.95),
          (8.0, 23.05, 37.98, 4.62, 1.58), (11.4, 25.92, 39.05, 5.24, 1.12), (14.8, 28.45, 40.52, 5.72, 0.90),
          (20.0, 32.36, 42.45, 6.30, 0.74), (25.7, 36.58, 44.77, 6.74, 0.60), (31.0, 40.50, 47.07, 7.12, 0.46),
          (36.0, 44.20, 49.27, 7.45, 0.32), (38.3, 45.90, 50.27, 7.60, 0.25), (39.3, 47.10, 50.70, 7.66, 0.18),
          (39.78, 48.6, 50.92, 7.69, 0.08)],
    tail=[(0.6, 57.9, 67.35, 7.36, 0.95), (3.0, 59.72, 68.20, 7.60, 0.78), (8.0, 63.55, 70.02, 8.15, 0.50),
          (12.0, 66.62, 71.47, 8.58, 0.34), (14.0, 68.15, 72.18, 8.78, 0.22), (14.75, 69.15, 72.45, 8.85, 0.15),
          (15.185, 70.95, 72.57, 8.89, 0.06)],
    fin=[(9.0, 52.6, 65.76, 0, 1.15), (10.2, 53.0, 66.35, 0, 1.18), (10.80, 53.9, 66.63, 0, 1.17),
         (11.05, 55.2, 66.75, 0, 1.15), (11.55, 56.05, 66.98, 0, 1.12), (13.57, 58.0, 67.92, 0, 1.00),
         (17.7, 61.98, 69.82, 0, 0.76), (21.5, 65.62, 71.55, 0, 0.55), (23.3, 67.30, 72.36, 0, 0.42),
         (23.88, 68.05, 72.62, 0, 0.32), (24.12, 69.1, 72.73, 0, 0.14)],
    rudder=(0.72, 0.68), tail_hinge=0.70,
    fence=dict(x=39.825, t=0.10, rows=[(6.62, 50.75, 51.15), (7.10, 50.05, 51.25), (7.68, 48.95, 51.1),
                                       (8.25, 50.65, 51.65), (8.80, 51.72, 52.07)]),
    engines=[dict(x=14.8, s=22.23, z=3.00, lip=1.68, R=1.89, throat=1.50, cowl=6.0, rear=1.46, core=(1.12, 0.72),
                  core_end=7.7, plug_end=8.5, fan=1.7, blades=24, pylon_front=1.7, wing_z=5.62),
             dict(x=25.7, s=29.94, z=4.22, lip=1.68, R=1.89, throat=1.50, cowl=6.0, rear=1.46, core=(1.12, 0.72),
                  core_end=7.7, plug_end=8.5, fan=1.7, blades=24, pylon_front=1.7, wing_z=6.70)],
    tracks=[(9.36, 0.36, 3.16, 0.55), (13.49, 0.35, 3.52, 0.95), (17.65, 0.33, 4.90, 2.2), (21.87, 0.32, 5.36, 2.2),
            (25.97, 0.30, 5.74, 2.2)],
    flap=(0.74, 0.11, 0.66), nose_gear=dict(s=4.97, gauge=1.05, r=0.635, w=0.44, top=3.0),
    main_gear=[dict(s=33.58, x=6.23, rows=(-0.85, 0.85), gauge=1.35, r=0.70, w=0.53, top=3.85),
               dict(s=36.85, x=2.63, rows=(-1.70, 0.0, 1.70), gauge=1.53, r=0.70, w=0.53, top=2.4)],
    window=(0.28, 0.39, 0.533), rows=[(6.16, 7.9, 52.3), (8.92, 12.9, 52.7)],
    doors=[(6.32, 5.13, 1.18, 2.05, (1, -1)), (16.5, 5.14, 1.18, 2.05, (1, -1)), (32.68, 5.35, 1.18, 1.75, (1, -1)),
           (44.74, 5.15, 1.18, 2.05, (1, -1)), (53.63, 5.16, 1.18, 2.05, (1, -1)), (20.94, 7.89, 1.18, 1.95, (1, -1)),
           (40.3, 7.90, 1.18, 1.95, (1, -1)), (49.19, 7.91, 1.18, 1.95, (1, -1))],
    hold=[('HoldDoor_Front', 11.73, 3.08, 3.11, 4.83), ('HoldDoor_Rear', 48.07, 3.10, 2.79, 4.85),
          (None, 51.09, 3.32, 1.13, 3.95)],
    exits_glazed=(),
    cockpit=dict(front=[(0.10, 7.21), (0.75, 7.29), (0.90, 6.79), (0.10, 6.76)],
                 side=[[(2.56, 7.40), (3.06, 7.43), (3.06, 6.70), (2.66, 6.71), (2.14, 6.90)],
                       [(3.19, 7.42), (3.56, 7.40), (3.71, 7.20), (3.66, 6.76), (3.19, 6.66)]],
                 round=0.10),
    cheat=(7.44, 0.20, 5.2, 58.0), seam=0.05, belly=3.45, joint=2.54,
    beacons=[(24.0, 1), (30.0, -1)], blades_top=[(9.5, 0.4), (19.0, 0.4), (36.0, 0.4)])

DATA = {'single': SINGLE, 'double': DOUBLE}
A = {}                                       # the aircraft being built
NAME = ''
LEN = 0.0                                    # overall length: s -> authored y = s - LEN / 2
MATS = {}
MEASURED = {}

# per level: hull segments, hull stations (max step), aerofoil points per side, round segments, wheel segments
RES = [dict(seg=56, step=1.9, foil=11, round=40, wheel=18), dict(seg=28, step=3.6, foil=6, round=18, wheel=8),
       dict(seg=12, step=9.0, foil=3, round=8, wheel=6)]


NOSE_KNOTS = [(), (0.05, 0.15, 0.6, 1.5), (0.15, 0.6)]    # hull stations a coarse level never drops
RAY = {}                                     # the proxies' bake: how far outside a ray starts, how far it looks


def P(x, s, z):
    return V((x, s - LEN / 2, z))


# =============================================================================
# curves and the hull
# =============================================================================

def pchip(xs, ys):
    """Monotone cubic through the points: no overshoot between a straight body and a tapering end."""
    xs, ys = np.asarray(xs, float), np.asarray(ys, float)
    h, d = np.diff(xs), np.diff(ys) / np.diff(xs)
    m = np.zeros(len(xs))
    for i in range(1, len(xs) - 1):
        if d[i - 1] * d[i] > 0:
            w1, w2 = 2 * h[i] + h[i - 1], h[i] + 2 * h[i - 1]
            m[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i])
    m[0], m[-1] = d[0], d[-1]

    def f(x):
        i = int(np.clip(np.searchsorted(xs, x) - 1, 0, len(xs) - 2))
        t = float(np.clip((x - xs[i]) / h[i], 0, 1))
        return float((1 + 2 * t) * (1 - t) ** 2 * ys[i] + t * (1 - t) ** 2 * h[i] * m[i] +
                     t * t * (3 - 2 * t) * ys[i + 1] + t * t * (t - 1) * h[i] * m[i + 1])
    return f


class Hull:
    """A body lofted from superellipse sections: table {s: (top, bottom, half width, height of the widest point)}."""

    def __init__(self, table, exp):
        ks = sorted(table)
        u = [sqrt(k) for k in ks]            # the square root of s keeps a round nose round
        self.f = [pchip(u, [table[k][i] for k in ks]) for i in range(4)]
        self.exp = exp
        self.s0, self.s1 = ks[0], ks[-1]
        self.knots = ks

    def at(self, s):
        u = sqrt(max(s, 0.0))
        return [f(u) for f in self.f]

    def point(self, s, a):
        """Section angle a: 0 = the left side (+X), pi / 2 = the crown."""
        top, bot, hw, zm = self.at(s)
        n = self.exp[0 if sin(a) >= 0 else 1]
        c, q = cos(a), sin(a)
        x = hw * (1 if c >= 0 else -1) * abs(c) ** (2 / n)
        z = zm + ((top - zm) * abs(q) ** (2 / n) if q >= 0 else -(zm - bot) * abs(q) ** (2 / n))
        return P(x, s, z)

    def angle(self, s, z):
        """Section angle on the left side at height z."""
        top, bot, hw, zm = self.at(s)
        up = z >= zm
        n = self.exp[0 if up else 1]
        t = min(1.0, abs(z - zm) / ((top - zm) if up else (zm - bot)))
        a = atan2(t ** (n / 2), max(0.0, 1 - t ** n) ** 0.5)
        return a if up else -a


def grid(p, rings, mat, closed=True, caps=(True, True), cap_mat=None):
    """Quads between equal rings; mat: a name or f(ring, point) -> name.  -> BVH of the faces."""
    n = len(rings[0])
    verts = [v for r in rings for v in r]
    faces, mats = [], []
    fn = mat if callable(mat) else (lambda i, j: mat)
    for i in range(len(rings) - 1):
        for j in range(n if closed else n - 1):
            k = (j + 1) % n
            faces.append((i * n + j, i * n + k, (i + 1) * n + k, (i + 1) * n + j))
            mats.append(fn(i, j))
    cm = cap_mat or fn(0, 0)
    if caps[0]:
        faces.append(tuple(reversed(range(n))))
        mats.append(cm)
    if caps[1]:
        faces.append(tuple(range((len(rings) - 1) * n, len(rings) * n)))
        mats.append(cm)
    p.add(verts, faces, mats)
    return BVHTree.FromPolygons(verts, faces, all_triangles=False)


def stations(hull, step, coarse):
    """The knots of the table (every one, or only as many as the level needs) with long bays split."""
    ks = list(hull.knots)
    if coarse:
        nose = [ks[int(np.argmin([abs(k - q) for k in ks]))] for q in coarse]          # the round nose
        gap = 0.35 * step
        keep = [ks[0]]
        for k in ks[1:-1]:
            if k - keep[-1] >= gap * (0.35 + min(1.0, k / 6.0)) and ks[-1] - k > gap * 0.3:
                keep.append(k)
        ks = sorted(set(keep + nose + [ks[-1]]))
    out = [ks[0]]
    for a, b in zip(ks, ks[1:]):
        m = max(1, int(np.ceil((b - a) / step)))
        out += [a + (b - a) * i / m for i in range(1, m + 1)]
    return out


# =============================================================================
# thin faces laid on a surface
# =============================================================================

def lift_clear(bvh, verts, faces, normals):
    """Raise a patch until no body facet comes through it: a few large faces on a coarse hull cut its edges."""
    push = [0.0] * len(verts)
    for f in faces:
        n = sum((normals[k] for k in f), V((0, 0, 0))).normalized()
        need = 0.0
        for a in range(len(f)):
            for b in range(a + 1, len(f)):
                for u in (0.25, 0.5, 0.75):
                    q = verts[f[a]].lerp(verts[f[b]], u)
                    hit = bvh.ray_cast(q + n * 0.6, -n, 0.6)[0]
                    if hit:
                        need = max(need, (hit - q).dot(n) + 0.012)
        for k in f:
            push[k] = max(push[k], need)
    MEASURED['patch_lift'] = max(MEASURED.get('patch_lift', 0.0), max(push))
    return [v + n * d for v, n, d in zip(verts, normals, push)]


def lay(p, bvh, rows, off, mat, axis=None, clear=False):
    """A strip / patch of quads whose points are moved to the nearest place on `bvh` and lifted by `off`.
    axis(point) -> a point inside the body, telling outwards."""
    def on(q):
        loc, nrm, _, _ = bvh.find_nearest(q)
        c = axis(loc) if axis else V((0.0, loc.y, 0.5 * (A['zmid'] + loc.z)))
        if nrm.dot(loc - c) < 0:
            nrm = -nrm
        return loc + nrm * off, nrm
    pts = [[on(q) for q in r] for r in rows]
    n = len(rows[0])
    verts = [q[0] for r in pts for q in r]
    faces = []
    for i in range(len(rows) - 1):
        for j in range(n - 1):
            f = [i * n + j, i * n + j + 1, (i + 1) * n + j + 1, (i + 1) * n + j]
            a, b, c = (verts[k] for k in f[:3])
            if (b - a).cross(c - a).dot(pts[i][j][1]) < 0:
                f.reverse()
            faces.append(tuple(f))
    if clear:
        verts = lift_clear(bvh, verts, faces, [q[1] for r in pts for q in r])
    p.add(verts, faces, mat, recalc=False)


def lay_poly(p, bvh, loop, off, mat, out=None, clear=False):
    pts, ref, normals = [], None, []
    for q in loop:
        loc, nrm, _, _ = bvh.find_nearest(q)
        if nrm.dot(out or V((loc.x, 0, 0))) < 0:
            nrm = -nrm
        ref = ref or nrm
        pts.append(loc + nrm * off)
        normals.append(nrm)
    if clear:
        pts = lift_clear(bvh, pts, [tuple(range(len(pts)))], normals)
    if (pts[1] - pts[0]).cross(pts[2] - pts[0]).dot(ref) < 0:
        pts.reverse()
    p.add(pts, [tuple(range(len(pts)))], mat, recalc=False)


def dense(loop, step):
    """A closed 2D loop with its long edges split."""
    out = []
    for a, b in zip(loop, loop[1:] + loop[:1]):
        d = sqrt((b[0] - a[0]) ** 2 + (b[1] - a[1]) ** 2)
        m = max(1, int(np.ceil(d / step)))
        out += [(a[0] + (b[0] - a[0]) * i / m, a[1] + (b[1] - a[1]) * i / m) for i in range(m)]
    return out


def door_map(hull, s, z0, z1):
    """-> (height along the skin, f(ds, h, side) -> point): a door is flat in the skin, not in elevation."""
    a0, a1 = hull.angle(s, z0), hull.angle(s, z1)
    aa = np.linspace(a0, a1, 40)
    pts = [hull.point(s, a) for a in aa]
    acc = np.concatenate([[0], np.cumsum([(b - a).length for a, b in zip(pts, pts[1:])])])

    def f(ds, h, side):
        q = hull.point(s + ds, float(np.interp(h, acc, aa)))
        return V((q.x * side, q.y, q.z))
    return float(acc[-1]), f


def door_seam(p, bvh, hull, s, z0, z1, w, side, lvl, mat='Seam'):
    h, f = door_map(hull, s, z0, z1)
    t = A['seam'] * (1.0 if lvl == 0 else 1.5)
    r = min(0.16 * w, 0.22)
    seg, step = (3, 0.5) if lvl == 0 else (1, 1.2)
    outer = dense(rrect(w, h, r, seg, 0, h / 2), step)
    inner = [(x * (1 - 2 * t / w), h / 2 + (y - h / 2) * (1 - 2 * t / h)) for x, y in outer]
    lay(p, bvh, [[f(x, y, side) for x, y in lp + lp[:1]] for lp in (outer, inner)], 0.014, mat, clear=lvl > 0)


# =============================================================================
# parts
# =============================================================================

def spread(hull, s, a0, a1, n):
    """n + 1 section angles from a0 to a1, closer where the section turns: a boxy section keeps round corners."""
    aa = np.linspace(a0, a1, 121)
    q = np.array([hull.point(s, a)[:] for a in aa])[:, [0, 2]]
    d = np.diff(q, axis=0)
    ln = np.linalg.norm(d, axis=1)
    if ln.sum() < 1e-9:                              # a section shrunk to a point: any even spread will do
        return np.linspace(a0, a1, n + 1)
    th = np.unwrap(np.arctan2(d[:, 1], d[:, 0]))
    turn = np.abs(np.diff(th, prepend=th[0]))
    w = 0.35 * ln / max(ln.sum(), 1e-9) + 0.65 * turn / max(turn.sum(), 1e-9)
    return np.interp(np.linspace(0, 1, n + 1), np.concatenate([[0], np.cumsum(w) / w.sum()]), aa)


def painted(hull, ss, n, boxy=False, enclose=False):
    """Rings of n points at the stations ss, with an edge kept at the height where the grey belly starts, so that the
    paint line is level; it runs out where the body rises above it (nose, tail).  boxy: points by curvature.
    enclose: facets pushed out until they meet the true surface, so a far LOD wraps LOD0 instead of cutting inside it
    (its bake rays start outside LOD0's skin).  -> rings, material function."""
    nb = max(2, 2 * round((0.22 if boxy else 0.13) * n))
    angles, grey = [], []
    for s in ss:
        top, bot, _, _ = hull.at(s)
        a = -pi / 2 + 0.05
        if A['belly'] > bot:
            a = max(a, hull.angle(s, min(A['belly'], top)))
        grey.append(a > -pi / 2 + 0.051)
        if boxy:
            row = list(spread(hull, s, a, pi - a, n - nb)[:-1]) + list(spread(hull, s, pi - a, 2 * pi + a, nb)[:-1])
        else:
            row = [a + (pi - 2 * a) * j / (n - nb) for j in range(n - nb)] + \
                  [pi - a + (pi + 2 * a) * j / nb for j in range(nb)]
        angles.append(row)
    rings = [[hull.point(s, q) for q in row] for s, row in zip(ss, angles)]
    if enclose:
        push = np.zeros((len(ss), n))
        for i in range(len(ss) - 1):
            for j in range(n):
                k = (j + 1) % n
                wrap = 2 * pi if k == 0 else 0.0
                a, b, c, d = rings[i][j], rings[i][k], rings[i + 1][k], rings[i + 1][j]
                nrm = (c - a).cross(d - b).normalized()
                mid = (a + b + c + d) / 4
                if nrm.dot(mid - V((0, mid.y, 0.5 * (hull.at(ss[i])[0] + hull.at(ss[i])[1])))) < 0:
                    nrm = -nrm
                for u in (0.0, 0.25, 0.5, 0.75, 1.0):
                    for v in (0.0, 0.5, 1.0):
                        s = ss[i] + (ss[i + 1] - ss[i]) * u
                        q0 = angles[i][j] * (1 - v) + (angles[i][k] + wrap) * v
                        q1 = angles[i + 1][j] * (1 - v) + (angles[i + 1][k] + wrap) * v
                        flat = (a * (1 - v) + b * v) * (1 - u) + (d * (1 - v) + c * v) * u
                        sag = (hull.point(s, q0 * (1 - u) + q1 * u) - flat).dot(nrm)
                        for ii, jj in ((i, j), (i, k), (i + 1, j), (i + 1, k)):
                            push[ii, jj] = max(push[ii, jj], sag)
        for i, ring in enumerate(rings):
            out = []
            for j, q in enumerate(ring):
                e = ring[(j + 1) % n] - ring[j - 1]
                m = V((e.z, 0, -e.x)).normalized()
                cap = 0.6 * hull.at(ss[i])[2]
                out.append(q + m * min(float(push[i, j]), cap))
            rings[i] = out
    return rings, lambda i, j: 'Belly' if j >= n - nb and (grey[i] or grey[i + 1]) else 'Skin'


def build_hull(p, lvl):
    res = RES[lvl]
    hull = Hull(A['fuselage'], A['exp'])
    n = res['seg']
    ss = stations(hull, res['step'], NOSE_KNOTS[lvl])
    rings, mat = painted(hull, ss, n, enclose=lvl > 0)
    bvh = grid(p, rings, mat, cap_mat='Skin')
    if lvl < 2:                                                      # auxiliary-unit exhaust in the tail end
        top, bot, hw, zm = hull.at(hull.s1)
        r = 0.72 * min(hw, (top - bot) / 2)
        tail_pipe(p, hull.s1, (top + bot) / 2, r)
    f = Hull({k: (t, b, h, (t + b) / 2) for k, (t, b, h) in A['fairing'].items()}, (3.0, 3.0))
    m = (40, 18, 10)[lvl]
    fs = stations(f, res['step'], (f.s0,) if lvl > 1 else ())
    fr, fm = painted(f, fs, m, boxy=True, enclose=lvl > 0)
    grid(p, fr, fm, cap_mat='Skin')
    if lvl == 0:
        co = np.array([v[:] for r in rings for v in r])
        MEASURED['body_width'] = float(np.ptp(co[:, 0]))
    return hull, bvh


def tail_pipe(p, s, z, r):
    p.lathe([(P(0, s - 0.05, 0).y, 1.15 * r), (P(0, s + 0.0, 0).y, 1.12 * r), (P(0, s - 0.004, 0).y, 0.9 * r)],
            12, 'Hot', center=(0, 0, z), axis='Y', mats=['Hot', 'Hot'], cap0=False, cap1=False)
    p.lathe([(P(0, s + 0.004, 0).y, 0.9 * r), (P(0, s - 0.06, 0).y, 0.88 * r)], 12, 'Dark', center=(0, 0, z), axis='Y')


def foil(n, camber):
    """Aerofoil loop as (chord fraction, thickness share -0.5..0.5, camber share): upper side aft to front, lower front to
    aft; blunt trailing edge."""
    def yt(c):
        return 5 * (0.2969 * sqrt(c) - 0.1260 * c - 0.3516 * c * c + 0.2843 * c ** 3 - 0.1000 * c ** 4)
    cs = [0.5 * (1 - cos(pi * (i / n) ** 1.05)) for i in range(n + 1)]
    cam = lambda c: camber * 4 * c * (1 - c)                          # noqa: E731
    return [(c, yt(c), cam(c)) for c in reversed(cs)] + [(c, -yt(c), cam(c)) for c in cs[1:]]


def surface(p, table, side, lvl, mat, camber=0.0, vertical=False, slat=None):
    """A wing, tailplane or fin through its span stations.  side +1 / -1 (a fin: 1).  slat: (chord fraction, from, to
    span) of the bright leading edge.  -> BVH."""
    n = RES[lvl]['foil']
    prof = foil(n, camber)
    rows = table
    if lvl == 2:
        keep = {0, len(table) - 1, len(table) - 3} | set(range(2, len(table) - 3, 3))
        rows = [t for i, t in enumerate(table) if i in keep]
    rings = []
    for x, le, te, z, t in rows:
        ring = []
        for c, y, cm in prof:
            s = le + (te - le) * c
            h = t * y + cm * (te - le)
            ring.append(P(h, s, x) if vertical else P(side * x, s, z + h))
        rings.append(ring)
    m = len(prof)

    def fn(i, j):
        c = 0.5 * (prof[j][0] + prof[(j + 1) % m][0])
        if slat and lvl < 2 and c < slat[0] and slat[1] <= 0.5 * (rows[i][0] + rows[i + 1][0]) <= slat[2]:
            return 'Bare'
        return mat
    return grid(p, rings, fn, cap_mat=mat)


def span_at(table, x):
    xs = [t[0] for t in table]
    return [float(np.interp(x, xs, [t[i] for t in table])) for i in range(1, 5)]


def wing_line(p, bvh, table, pts, side, width, up, vertical=False):
    """A joint on a wing: pts [(span, chord fraction)], drawn `width` wide on the upper (up=1) or lower side."""
    q = []
    for a, b in zip(pts, pts[1:]):
        m = max(1, int(abs(b[0] - a[0]) / 2.5) + (1 if a[0] == b[0] else 0))
        q += [(a[0] + (b[0] - a[0]) * i / m, a[1] + (b[1] - a[1]) * i / m) for i in range(m)]
    q.append(pts[-1])
    along_chord = abs(pts[0][0] - pts[-1][0]) < 1e-6
    rows = []
    for d in (-0.5, 0.5):
        row = []
        for x, c in q:
            xx = x + (d * width if along_chord else 0)
            le, te, z, t = span_at(table, xx)
            s = le + (te - le) * c + (0 if along_chord else d * width)
            h = up * 0.5 * t
            row.append(P(h, s, xx) if vertical else P(side * xx, s, z + h))
        rows.append(row)
    ax = (lambda v: V((0, v.y, v.z))) if vertical else (lambda v: V((v.x, v.y, v.z - up)))
    lay(p, bvh, rows, 0.010, 'Seam', axis=ax)


def build_wings(p, lvl):
    w, t, f = A['wing'], A['tail'], A['fin']
    tip = w[-1][0]
    sw = A['seam']
    for side in (1, -1):
        b = surface(p, w, side, lvl, 'Wing', camber=0.012, slat=(0.075, w[2][0], 0.965 * tip))
        bt = surface(p, t, side, lvl, 'Wing', slat=(0.05, t[1][0], 0.93 * t[-1][0]))
        if lvl == 0:
            g = A['main_gear'][0]
            under = b.ray_cast(P(side * g['x'], g['s'] - 0.05, 0), V((0, 0, 1)))[0]
            MEASURED['strut_into_wing'] = g['top'] + 0.25 - under.z
            fc, sc, out = A['flap']
            x0, x1, x2 = w[2][0], out * tip, 0.955 * tip
            for up in (1, -1):
                wing_line(p, b, w, [(x0, fc), (x1, fc)], side, sw, up)
                wing_line(p, b, w, [(x1, fc), (x1, 0.985)], side, sw, up)
                wing_line(p, b, w, [(x1 + 0.1, fc + 0.03), (x2, fc + 0.03)], side, sw, up)
                wing_line(p, b, w, [(x2, fc + 0.03), (x2, 0.98)], side, sw, up)
                wing_line(p, bt, t, [(t[1][0] + 0.4, A['tail_hinge']), (0.94 * t[-1][0], A['tail_hinge'])], side, sw, up)
            wing_line(p, b, w, [(x0 + 0.02 * tip, 0.58), (x1, 0.56)], side, sw, 1)              # spoilers
            for k in range(6):
                x = x0 + 0.02 * tip + (x1 - x0 - 0.02 * tip) * k / 5
                wing_line(p, b, w, [(x, 0.57), (x, fc)], side, sw, 1)
        fe = A['fence']
        rows = fe['rows'] if lvl < 2 else fe['rows'][::2]
        rings = []
        for z, s0, s1 in rows:
            t2 = fe['t'] / 2 * (0.5 if z in (rows[0][0], rows[-1][0]) else 1)
            sm = s0 + 0.35 * (s1 - s0)
            rings.append([P(side * (fe['x'] + dx), s, z) for dx, s in ((0, s0), (t2, sm), (t2 * 0.6, s1), (-t2 * 0.6, s1),
                                                                      (-t2, sm))])
        grid(p, rings, 'Accent')
        lamp = 'NavRed' if side > 0 else 'NavGreen'
        if lvl < 2:
            i = len(w) - 3
            x, le, te, z, tk = w[i]
            p.sphere(P(side * (x + 0.35 * (w[i + 1][0] - x)), le + 0.42 * (w[i + 1][1] - le) + 0.03, z), 0.32 * tk + 0.03, lamp,
                     8, 6, (1.5, 1.1, 0.8))
        for x, hw, low, tail in A['tracks']:
            build_track(p, side, x, hw, low, tail, lvl)
    bf = surface(p, f, 1, lvl, 'Accent', vertical=True)
    if lvl == 0:
        r0, r1 = A['rudder'][0], A['rudder'][1]
        z0 = f[3][0]
        for up in (1, -1):
            wing_line(p, bf, f, [(z0, r0), (0.985 * f[-1][0], r1)], 1, sw, up, vertical=True)
            zm = z0 + 0.36 * (f[-1][0] - z0)
            wing_line(p, bf, f, [(zm, r0 + 0.01), (zm, 0.985)], 1, sw, up, vertical=True)


def build_track(p, side, x, hw, low, tail, lvl):
    """Flap-track fairing: a canoe under the wing that ends behind its trailing edge."""
    le, te, z, t = span_at(A['wing'], x)
    if lvl == 2:
        return
    s0, s1 = le + 0.50 * (te - le), te + tail
    zc = z - 0.34 * t
    h = zc + 0.018 * (s1 - s0) - low
    rings = []
    n = 12 if lvl == 0 else 8
    for u, k, d in ((0.0, 0.12, 0.10), (0.12, 0.6, 0.35), (0.35, 1.0, 0.85), (0.6, 1.0, 1.0), (0.82, 0.66, 0.72),
                    (1.0, 0.10, 0.30)):
        s = s0 + (s1 - s0) * u
        drop = -h * d
        top = 0.35 * h * k * (1 - 0.6 * u)
        if lvl == 0 and u == 0.6:
            MEASURED.setdefault('tracks', {})[x] = zc + drop + 0.03 * (s1 - s0) * u
        rings.append([P(side * x + hw * k * cos(2 * pi * j / n), s,
                        zc + (drop + top) / 2 + 0.03 * (s1 - s0) * u + (top - drop) / 2 * k ** 0.4 * sin(2 * pi * j / n)) for j in range(n)])
    grid(p, rings, 'Wing')


def build_engine(p, e, side, lvl):
    n = RES[lvl]['round']
    c = (side * e['x'], 0, e['z'])
    s0 = e['s']
    y = lambda d: P(0, s0 + d, 0).y                                    # noqa: E731
    lip, R, th, L1 = e['lip'], e['R'], e['throat'], e['cowl']
    f = lip - th
    c0, c1 = e['core']
    if lvl == 2:
        prof = [(e['fan'], 0.05, 'Dark'), (e['fan'], th, 'Dark'), (0.0, lip, 'Lip'), (0.32 * L1, R, 'Skin'),
                (L1, e['rear'], 'Dark'), (L1 - 0.1, c0, 'Hot'), (e['core_end'], c1, 'Hot'), (e['plug_end'], 0.06, 'Hot')]
    else:
        prof = [(e['fan'], 0.05, 'Dark'), (e['fan'], th, 'Duct'), (0.45 * e['fan'], th, 'Lip'),
                (0.10 * L1, th + 0.02 * f, 'Lip'), (0.030 * L1, th + 0.24 * f, 'Lip'), (0.006 * L1, th + 0.60 * f, 'Lip'),
                (0.0, lip, 'Lip'), (0.008 * L1, lip + 0.25 * (R - lip), 'Lip'), (0.035 * L1, lip + 0.50 * (R - lip), 'Lip'),
                (0.085 * L1, lip + 0.74 * (R - lip), 'Skin'), (0.20 * L1, R - 0.05 * (R - lip), 'Skin'),
                (0.36 * L1, R, 'Skin'), (0.44 * L1, R - 0.002, 'Seam'), (0.44 * L1 + 0.05, R - 0.004, 'Skin'),
                (0.62 * L1, R - 0.16 * (R - e['rear']), 'Skin'), (0.82 * L1, R - 0.52 * (R - e['rear']), 'Skin'),
                (L1, e['rear'], 'Bare'), (L1 - 0.01, e['rear'] - 0.03, 'Dark'), (L1 - 0.18 * L1, e['rear'] - 0.02, 'Dark'),
                (L1 - 0.18 * L1, c0, 'Hot'), (L1, c0 * 0.99, 'Hot'),
                (0.5 * (L1 + e['core_end']), 0.55 * c0 + 0.45 * c1, 'Hot'), (e['core_end'], c1, 'Dark'),
                (e['core_end'] - 0.25, c1 - 0.04, 'Dark'), (e['core_end'] - 0.2, 0.66 * c1, 'Hot'),
                (e['core_end'] + 0.3 * (e['plug_end'] - e['core_end']), 0.48 * c1, 'Hot'), (e['plug_end'], 0.03, 'Hot')]
        if lvl == 1:
            prof = [q for i, q in enumerate(prof) if i not in (2, 3, 5, 7, 10, 12, 13, 14, 17, 21, 23)]
    p.lathe([(y(d), r) for d, r, _ in prof], n, 'Skin', center=c, axis='Y', mats=[m for _, _, m in prof[:-1]])
    if lvl == 0:
        MEASURED[f'engine_clearance_{int(e["x"])}'] = e['z'] - max(r for _, r, _ in prof)
    if lvl < 2:                                                       # spinner and blades
        ns = 16 if lvl == 0 else 8
        rs = 0.33 * th
        p.lathe([(y(e['fan'] - 0.62 * th), 0.01), (y(e['fan'] - 0.52 * th), 0.35 * rs), (y(e['fan'] - 0.25 * th), 0.78 * rs),
                 (y(e['fan'] - 0.002), rs)], ns, 'Spinner', center=c, axis='Y')
        nb = e['blades'] if lvl == 0 else 0
        for k in range(nb):
            a = 2 * pi * k / nb
            verts = []
            for r, da, d0, d1 in ((0.95 * rs, 0.16, 0.20, 0.03), (0.62 * th, 0.12, 0.17, 0.04), (0.985 * th, 0.115, 0.10, 0.04)):
                sw = 0.10 * (r / th) ** 2
                for sg, d in ((-1, d0), (1, d1)):
                    b = a + sw + sg * da
                    verts.append(V((c[0] + r * cos(b), y(e['fan'] - d * th), c[2] + r * sin(b))))
            faces = [(0, 1, 3, 2), (2, 3, 5, 4)]
            q = verts
            if (q[1] - q[0]).cross(q[3] - q[0]).y > 0:                  # towards the intake (-Y)
                faces = [tuple(reversed(g)) for g in faces]
            p.add(verts, faces, 'Fan', recalc=False)
    build_pylon(p, e, side, lvl)
    if lvl == 0:                                                      # strake on the inboard shoulder
        a = radians(48)
        cx, cz = c[0] - side * R * cos(a), c[2] + R * sin(a)
        ux, uz = -side * cos(a), sin(a)
        k = 0.22 * R
        ring = lambda d, h: [P(cx + ux * g + w * uz, s0 + d * L1, cz + uz * g - w * ux)        # noqa: E731
                             for g, w in ((-0.06 * R, -0.015), (h, -0.008), (h, 0.008), (-0.06 * R, 0.015))]
        grid(p, [ring(0.22, 0.0), ring(0.36, k), ring(0.48, k)], 'Skin')


def build_pylon(p, e, side, lvl):
    """The strut from the top of the nacelle to the wing's underside, trailing off behind the core."""
    le, te, z, t = span_at(A['wing'], e['x'])
    s0, L1, R = e['s'], e['cowl'], e['R']
    top = e['z'] + R
    ch = te - le
    hw = 0.17 * R
    under = lambda c: z - 0.40 * t * (1 - c)                          # noqa: E731
    rows = [(s0 + e['pylon_front'], top - 0.12 * R, top - 0.02 * R, 0.25),
            (s0 + e['pylon_front'] + 0.16 * L1, top - 0.2 * R, top + 0.10 * R, 0.8),
            (0.5 * (s0 + e['pylon_front'] + 0.16 * L1 + le), top - 0.3 * R, 0.45 * (top + 0.10 * R) + 0.55 * z, 1.0),
            (le + 0.03 * ch, e['z'] + 0.62 * e['core'][0], z - 0.02 * t, 1.0),
            (max(s0 + L1 + 0.05 * R, le + 0.12 * ch), e['z'] + 0.80 * e['core'][0], under(0.2), 1.0),
            (s0 + e['core_end'], e['z'] + 0.96 * e['core'][0], under(0.3), 0.85),
            (max(s0 + e['core_end'] + 0.6 * R, le + 0.52 * ch), under(0.5) - 0.12 * R, under(0.5) + 0.1 * t, 0.18)]
    rows = [r for i, r in enumerate(sorted(rows)) if lvl < 2 or i in (0, 2, 4, 6)]
    rings = []
    for s, z0, z1, k in rows:
        z1 = max(z1, z0 + 0.03)
        b = min(0.35 * hw * k, 0.3 * (z1 - z0))
        x = side * e['x']
        w = hw * k
        rings.append([P(x + dx, s, zz) for dx, zz in ((-w, z0), (w, z0), (w, z1 - b), (w - b, z1), (-w + b, z1), (-w, z1 - b))])
    grid(p, rings, 'Wing')


def wheel(p, x, s, z, r, w, lvl):
    c = P(x, s, z)
    n = RES[lvl]['wheel']
    h = w / 2
    if lvl == 2:
        p.lathe([(-h, r), (h, r)], n, 'Tyre', center=c, axis='X', a0=pi / n + pi / 2)
        return
    a0 = -pi / 2                                                      # a vertex on the floor
    if lvl == 1:
        pr = [(-h, 0.62 * r, 'Tyre'), (-h * 0.7, r, 'Tyre'), (h * 0.7, r, 'Tyre'), (h, 0.62 * r, 'Tyre')]
        p.loft([[c + V((t, q * cos(a0 + 2 * pi * i / n), q * sin(a0 + 2 * pi * i / n))) for i in range(n)]
                    for t, q, _ in pr], 'Tyre', cap_mat='Hub')
        return
    pr = [(-h * 0.45, 0.16 * r, 'Hub'), (-h * 0.45, 0.46 * r, 'Hub'), (-h * 0.86, 0.54 * r, 'Tyre'), (-h, 0.78 * r, 'Tyre'),
          (-h * 0.86, 0.93 * r, 'Tyre'), (-h * 0.5, r, 'Tyre'), (h * 0.5, r, 'Tyre'), (h * 0.86, 0.93 * r, 'Tyre'),
          (h, 0.78 * r, 'Tyre'), (h * 0.86, 0.54 * r, 'Hub'), (h * 0.45, 0.46 * r, 'Hub'), (h * 0.45, 0.16 * r, 'Hub')]
    p.lathe([(t, q) for t, q, _ in pr], n, 'Hub', center=c, axis='X', mats=[m for _, _, m in pr[:-1]], a0=a0)


def tube(p, a, b, r, lvl, mat='Gear'):
    p.cylinder(a, b, r, mat, n=(12, 6, 4)[lvl])


def plate(p, pts, t, mat):
    """A thin panel: a quad thickened along its normal."""
    a, b, c, d = pts
    n = (b - a).cross(d - a).normalized() * (t / 2)
    p.loft([[q - n for q in pts], [q + n for q in pts]], mat)


def build_gear(p, lvl):
    g = A['nose_gear']
    r, s, k = g['r'], g['s'], g['r'] / 0.38
    count = 0
    for sd in (1, -1):
        wheel(p, sd * g['gauge'] / 2, s, r, r, g['w'], lvl)
        count += 1
    tube(p, P(0, s - 0.10 * k, g['top'] + 0.3), P(0, s, 0.9 * r), 0.075 * k, lvl)
    if lvl < 2:
        tube(p, P(0, s - 0.085 * k, g['top'] + 0.2), P(0, s - 0.035 * k, 2.1 * r), 0.115 * k, lvl)
        tube(p, P(-g['gauge'] / 2, s, r), P(g['gauge'] / 2, s, r), 0.055 * k, lvl)
        tube(p, P(0, s - 1.15 * k, g['top'] + 0.1), P(0, s - 0.06 * k, 3.0 * r), 0.045 * k, lvl)
        for sd in (1, -1):                                            # doors hanging beside the leg
            plate(p, [P(sd * 0.30 * k, s - 0.55 * k, g['top'] - 0.02), P(sd * 0.30 * k, s + 0.60 * k, g['top'] - 0.02),
                      P(sd * 0.42 * k, s + 0.55 * k, g['top'] - 0.50 * k), P(sd * 0.42 * k, s - 0.45 * k, g['top'] - 0.50 * k)],
                  0.03, 'Belly')
        if lvl == 0:
            p.box(P(0, s - 0.20 * k, 2.35 * r), (0.30 * k, 0.10 * k, 0.12 * k), 'Gear')
            for sd in (1, -1):
                p.lathe([(P(0, s - 0.30 * k, 0).y, 0.075 * k), (P(0, s - 0.24 * k, 0).y, 0.085 * k)], 10, 'Gear',
                        center=(sd * 0.11 * k, 0, 2.35 * r), axis='Y')
                p.lathe([(P(0, s - 0.306 * k, 0).y, 0.065 * k), (P(0, s - 0.30 * k, 0).y, 0.07 * k)], 10, 'Lamp',
                        center=(sd * 0.11 * k, 0, 2.35 * r), axis='Y')
            tube(p, P(0, s + 0.02, 1.3 * r), P(0, s + 0.24 * k, 1.75 * r), 0.03 * k, lvl)
            tube(p, P(0, s + 0.24 * k, 1.75 * r), P(0, s + 0.0, 2.3 * r), 0.03 * k, lvl)
    for g in A['main_gear']:
        r, s, k = g['r'], g['s'], g['r'] / 0.585
        for side in (1, -1):
            x = side * g['x']
            for row in g['rows']:
                for sd in (1, -1):
                    wheel(p, x + sd * g['gauge'] / 2, s + row, r, r, g['w'], lvl)
                    count += 1
                if lvl < 2:
                    tube(p, P(x - g['gauge'] / 2, s + row, r), P(x + g['gauge'] / 2, s + row, r), 0.075 * k, lvl)
            tube(p, P(x, s - 0.05, g['top'] + 0.25), P(x, s, r), 0.10 * k, lvl)
            if lvl == 2:
                continue
            if len(g['rows']) > 1:
                p.box(P(x, s, r), (0.24, g['rows'][-1] - g['rows'][0] + 0.3, 0.26), 'Gear')
            tube(p, P(x, s - 0.05, g['top'] + 0.25), P(x, s - 0.01, 1.9 * r), 0.15 * k, lvl)
            tube(p, P(x - side * 1.15 * k, s - 0.05, g['top'] + 0.10), P(x - side * 0.05, s, 2.3 * r), 0.055 * k, lvl)
            if lvl == 0:
                tube(p, P(x, s + 0.05, 1.25 * r), P(x, s + 0.42 * k, 1.75 * r), 0.045 * k, lvl)
                tube(p, P(x, s + 0.42 * k, 1.75 * r), P(x, s + 0.08, 2.3 * r), 0.045 * k, lvl)
            xo = x + side * (0.28 * k if g is A['main_gear'][0] else 0.0)
            if g is A['main_gear'][0]:                                # the leg door, outboard of the strut
                zt = g['top'] + 0.22
                plate(p, [P(xo, s - 0.50 * k, zt), P(xo, s + 0.42 * k, zt),
                          P(xo - side * 0.05, s + 0.36 * k, 1.95 * r), P(xo - side * 0.05, s - 0.40 * k, 1.95 * r)],
                      0.04, 'Belly')
                for z in (g['top'] - 0.45 * k, 2.3 * r) if lvl == 0 else ():              # links that carry the door
                    tube(p, P(x, s - 0.03, z), P(xo, s - 0.03, z), 0.04 * k, lvl)
    MEASURED['wheels'] = count


def window_columns(z, s0, s1):
    """Window centres of a row: a constant pitch, none in or beside a door."""
    w, h, pitch = A['window']
    out = []
    n = int(round((s1 - s0) / pitch))
    for i in range(n + 1):
        s = s0 + i * pitch
        if all(not (d[1] < z < d[1] + d[3] + 0.2 and abs(s - d[0]) < d[2] / 2 + 0.6 * w) for d in A['doors']):
            out.append(s)
    return out


def build_skin_marks(p, hull, bvh, lvl):
    ww, wh, pitch = A['window']
    side_pt = lambda s, z, sd: V((sd * hull.point(s, hull.angle(s, z)).x, s - LEN / 2, z))         # noqa: E731
    count = 0
    for z, s0, s1 in A['rows']:
        cols = window_columns(z, s0, s1)
        for sd in (1, -1):
            if lvl == 2:
                runs, start = [], cols[0]
                for a, b in zip(cols, cols[1:] + [1e9]):
                    if b - a > 2.6 * pitch:
                        runs.append((start, a))
                        start = b
                for a, b in runs:
                    m = max(1, int((b - a) / 9))
                    lay(p, bvh, [[side_pt(a + (b - a) * i / m, zz, sd) for i in range(m + 1)]
                                 for zz in (z - wh / 2, z + wh / 2)], 0.03, 'WindowRow', clear=True)
                continue
            for s in cols + (list(A['exits_glazed']) if z == A['rows'][0][0] else []):
                if lvl == 0:
                    loop = rrect(ww, wh, 0.46 * ww, 2)
                else:
                    loop = [(-0.46 * ww, -0.46 * wh), (0.46 * ww, -0.46 * wh), (0.46 * ww, 0.46 * wh), (-0.46 * ww, 0.46 * wh)]
                lay_poly(p, bvh, [side_pt(s + a, z + b, sd) for a, b in loop], 0.015 if lvl == 0 else 0.03, 'Glass',
                         clear=lvl > 0)
                count += 1
    if lvl == 0:
        MEASURED['cabin_windows'] = count
    if lvl < 2:
        for s, z0, w, h, sides in A['doors']:
            for sd in sides:
                door_seam(p, bvh, hull, s, z0, z0 + h, w, sd, lvl)
        for name, s, z0, w, z1 in A['hold']:
            door_seam(p, bvh, hull, s, z0, z1, w, -1, lvl)
    # the line along the body, pointed at both ends
    z, h, s0, s1 = A['cheat']
    m = (44, 12, 5)[lvl]
    for sd in (1, -1):
        rows = [[], []]
        cols = {s0 + (s1 - s0) * (0.5 - 0.5 * cos(pi * i / m)) for i in range(m + 1)}    # close where the body curves
        if lvl:                                                       # and one where the coarse hull has an edge
            cols |= {s for s in stations(hull, RES[lvl]['step'], NOSE_KNOTS[lvl]) if s0 < s < s1}
        for s in sorted(cols):
            u = (s - s0) / (s1 - s0)
            k = min(1.0, 0.1 + u * 8, 0.1 + (1 - u) * 5) * h / 2
            zz = z + max(0.0, s - A['tail_from']) * A['tail_rise']
            rows[0].append(side_pt(s, zz - k, sd))
            rows[1].append(side_pt(s, zz + k, sd))
        lay(p, bvh, rows, (0.011, 0.025, 0.06)[lvl], 'Accent', clear=lvl > 0)
    build_glazing(p, bvh, side_pt, lvl)


def build_glazing(p, bvh, side_pt, lvl):
    """Cockpit panes traced from the front view (windscreen) and the side view (side panes), laid on the hull."""
    ck = A['cockpit']

    def screen(x, z, sd):
        return bvh.ray_cast(P(sd * x, -5.0, z), V((0, 1, 0)))[0]
    for pane, at in [(ck['front'], screen)] + [(q, side_pt) for q in ck['side']]:
        n = len(pane)
        c = (sum(q[0] for q in pane) / n, sum(q[1] for q in pane) / n)
        loop = list(pane)
        if lvl == 0:
            loop = dense([tuple(q) for q in K.fillet_closed(pane, [ck['round']] * n, 2)], 0.22)

        def scaled(k, add=0.0):
            out = []
            for x, z in loop + loop[:1]:
                d = max(1e-6, sqrt((x - c[0]) ** 2 + (z - c[1]) ** 2))
                g = k + add / d
                out.append((c[0] + (x - c[0]) * g, c[1] + (z - c[1]) * g))
            return out
        for sd in (1, -1):
            row = lambda q: [at(x, z, sd) for x, z in q]               # noqa: E731
            if lvl == 2:
                lay_poly(p, bvh, row(loop), 0.05, 'Glass', out=V((0, -1, 0)) if at is screen else None,
                         clear=True)
                continue
            if lvl == 0:
                lay(p, bvh, [row(scaled(1.0, 0.028)), row(scaled(0.98))], 0.012, 'Seal')
            lay(p, bvh, [row(scaled(k)) for k in ((1.0, 0.5, 0.03) if lvl == 0 else (1.0, 0.03))],
                0.018 if lvl == 0 else 0.03, 'Glass', clear=lvl > 0)


def build_small(p, hull, lvl):
    if lvl == 2:
        return
    for s, up in A['beacons']:
        z = hull.at(s)[0] if up > 0 else min(v[1] for v in A['fairing'].values())
        p.sphere(P(0, s, z), 0.12 if NAME == NAMES['single'] else 0.17, 'NavRed', 8, 6, (1, 1.3, 1))
    for s, h in A['blades_top']:
        z = hull.at(s)[0]
        grid(p, [[P(dx, s + a, zz) for dx, a in ((0, a0), (w, a0 + 0.1), (0, a1), (-w, a0 + 0.1))]
                 for zz, a0, a1, w in ((z - 0.03, 0, 0.36, 0.025), (z + h, 0.22, 0.42, 0.012))], 'Skin')
    p.sphere(P(0, hull.s1 - 0.09, hull.at(hull.s1)[0] + 0.02), 0.07, 'NavWhite', 8, 6)
    for sd in (1, -1):                                                # air-data probes
        q = hull.point(2.6 if NAME == NAMES['single'] else 4.3, -0.35)
        p.box(V((sd * (q.x + 0.05), q.y, q.z)), (0.12, 0.18, 0.02), 'Gear')


# =============================================================================
# materials
# =============================================================================

def coat(name, color, rough, joint=None, metal=0.0, tone=0.03):
    """Aircraft paint: even, glossy, no chips; joint: spacing of the faint skin joints around the body (texture only)."""
    mat = M._new(name)
    nb = K.NB(mat)
    k = nb.mr(nb.noise(0.35, 4, 0.5), 0.3, 0.7, 1.0 - tone, 1.0 + tone)
    col = nb.multc(color, nb.vec(k, k, k))
    if joint:
        _, y, _ = nb.xyz(nb.obj)
        d = nb.m('ABSOLUTE', nb.m('SUBTRACT', nb.m('FRACT', nb.m('DIVIDE', y, joint)), 0.5))
        line = nb.mr(d, 0.5 - 0.022 / joint, 0.5 - 0.010 / joint)
        col = nb.mixc(nb.m('MULTIPLY', line, 0.30), col, tuple(0.45 * c for c in color))
    r = nb.m('ADD', rough, nb.mr(nb.noise(1.6, 4, 0.55), 0.3, 0.7, -0.04, 0.05))
    return K.finalize_material(nb, col, r, metal)


def build_materials():
    MATS.clear()
    MATS.update({
        'Skin': coat('Skin', (0.80, 0.805, 0.80), 0.27, A['joint']),
        'Belly': coat('Belly', (0.36, 0.38, 0.395), 0.34, A['joint']),
        'Wing': coat('Wing', (0.20, 0.212, 0.225), 0.42, tone=0.05),
        'Accent': coat('Accent', (0.028, 0.085, 0.108), 0.32),
        'Bare': coat('Bare', (0.60, 0.61, 0.62), 0.30, metal=0.85),
        'Lip': coat('Lip', (0.74, 0.74, 0.74), 0.20, metal=1.0),
        'Hot': coat('Hot', (0.30, 0.27, 0.24), 0.42, metal=0.9),
        'Duct': coat('Duct', (0.30, 0.31, 0.32), 0.5),
        'Dark': coat('Dark', (0.012, 0.012, 0.013), 0.7),
        'Fan': coat('Fan', (0.13, 0.135, 0.14), 0.32, metal=0.7),
        'Spinner': coat('Spinner', (0.16, 0.165, 0.17), 0.4),
        'Seam': coat('Seam', (0.05, 0.053, 0.056), 0.6),
        'Seal': coat('Seal', (0.10, 0.105, 0.11), 0.6),
        'Glass': coat('Glass', (0.014, 0.018, 0.024), 0.08),
        'WindowRow': coat('WindowRow', (0.40, 0.41, 0.415), 0.2),
        'Tyre': M.rubber('Tyre', (0.022, 0.022, 0.023), 0.82),
        'Hub': coat('Hub', (0.50, 0.51, 0.52), 0.42, metal=0.3),
        'Gear': coat('Gear', (0.46, 0.47, 0.48), 0.42),
        'Lamp': M.lens('Lamp', (0.9, 0.9, 0.85), 0.35),
        'NavRed': M.lens('NavRed', (0.95, 0.03, 0.02), 0.8),
        'NavGreen': M.lens('NavGreen', (0.03, 0.85, 0.25), 0.8),
        'NavWhite': M.lens('NavWhite', (0.95, 0.95, 0.9), 0.8),
    })


# =============================================================================
# assembly
# =============================================================================

def build_level(lvl):
    p = Part('Body' if lvl == 0 else f'BodyProxy{lvl}', bevel=False)
    hull, bvh = build_hull(p, lvl)
    build_wings(p, lvl)
    for e in A['engines']:
        for side in (1, -1):
            build_engine(p, e, side, lvl)
    build_gear(p, lvl)
    build_skin_marks(p, hull, bvh, lvl)
    build_small(p, hull, lvl)
    ob = p.build(MATS, merge=0)
    K.finish(ob, 0, sharp=(38.0, 45.0, 62.0)[lvl], check=False)
    return ob


def build():
    build_materials()
    return [build_level(0)]


def proxies():
    return {('Body', 1): build_level(1), ('Body', 2): build_level(2)}


def sockets():
    hull = Hull(A['fuselage'], A['exp'])
    out = {}
    for name, s, z0, _, _ in A['hold']:
        if name:
            q = hull.point(s, hull.angle(s, z0))
            out[name] = (-q.x, q.y, z0)
    out['NoseGear'] = tuple(P(0, A['nose_gear']['s'], 0))
    return out


def ray_test(source, proxy, start):
    """The far LODs' bake without baking: rays start `start` m outside the proxy, along its shading normals, and look
    RAY['reach'] m inwards for LOD0.  -> (share of the area that misses, share that finds another material)."""
    tables = []
    for ob in (source, proxy):
        me = ob.data
        me.calc_loop_triangles()
        tables.append(([v.co.copy() for v in me.vertices], me, [m.name for m in me.materials]))
    src, me, names = tables[0]
    tris = [tuple(t.vertices) for t in me.loop_triangles]
    mats = [names[t.material_index] for t in me.loop_triangles]
    bvh = BVHTree.FromPolygons(src, tris, all_triangles=True)
    co, me, names = tables[1]
    total = miss = other = 0.0
    for t in me.loop_triangles:
        a, b, c = (co[i] for i in t.vertices)
        na, nb, nc = (V(q) for q in t.split_normals)
        for u, v, w in ((0.6, 0.2, 0.2), (0.2, 0.6, 0.2), (0.2, 0.2, 0.6)):
            d = (na * u + nb * v + nc * w).normalized()
            hit = bvh.ray_cast(a * u + b * v + c * w + d * start, -d, RAY['reach'])
            total += t.area
            if hit[0] is None:
                miss += t.area
            elif mats[hit[2]] != names[t.material_index]:
                other += t.area
    return miss / total, other / total


def preview(lods):
    ob = lods['Body'][0]
    co = L.world_coords([ob])
    w = A['wing']
    vals = {'body_width': MEASURED['body_width'], 'tail_height': float(co[:, 2].max()),
            'nose_wheel_station': A['nose_gear']['s'],
            'wheelbase': A['main_gear'][0]['s'] - A['nose_gear']['s'], 'main_gear_track': 2 * A['main_gear'][0]['x'],
            'wheels': MEASURED['wheels'], 'cabin_windows': MEASURED['cabin_windows'],
            'front_hold_sill': A['hold'][0][2], 'rear_hold_sill': A['hold'][1][2],
            'engine_clearance': MEASURED[f'engine_clearance_{int(A["engines"][0]["x"])}'],
            'strut_into_wing': MEASURED['strut_into_wing'], 'inner_engine_x': A['engines'][0]['x'], 'tailplane_span': 2 * A['tail'][-1][0]}
    if len(A['engines']) > 1:
        vals['outer_engine_x'] = A['engines'][1]['x']
        vals['outer_engine_clearance'] = MEASURED[f'engine_clearance_{int(A["engines"][1]["x"])}']
    coll = K.collection('LookPeople')

    def man(x, s, rot=0.0):
        m = KM.scale_figure(coll, tuple(P(x, s, 0)), rot)
        m.scale = (L.PERSON_H / 1.78,) * 3
        return m
    single = NAME == NAMES['single']
    k = 1.0 if single else 1.9
    e = A['engines'][0]
    hs = A['hold'][0]
    people = [man(-2.6 * k, A['nose_gear']['s'] + 0.6, 0.5), man(-(e['x'] + 1.7 * k), e['s'] - 0.6, 0.3),
              man(-3.6 * k, hs[1], 1.5), man(-(e['x'] - 2.0 * k), A['main_gear'][0]['s'] + 2.4 * k, 0.2)]
    objs = [ob] + people
    zn = A['fuselage'][0.0][3]
    tip = w[-1]
    ex = [dict(name='nose + person', loc=P(-9 * k, -9.5 * k, zn + 1.2 * k), target=P(-0.2 * k, 4.2 * k, zn * 0.86), lens=42,
               objs=objs),
          dict(name='engine + person', loc=P(-(e['x'] + 5.5 * k), e['s'] - 8.5 * k, 2.6 * k),
               target=P(-e['x'] + 0.4 * k, e['s'] + 2.2 * k, e['z'] + 0.45 * k), lens=40, objs=objs),
          dict(name='main gear + person', loc=P(-(9.0 * k), A['main_gear'][0]['s'] + 8.5 * k, 1.7 * k),
               target=P(-2.4 * k, A['main_gear'][-1]['s'] - 0.3, 1.5 * k), lens=40, objs=objs),
          dict(name='tail', loc=P(-17 * k, LEN + 9 * k, 9.5 * k), target=P(0, LEN - 4.6 * k, 7.0 * k), lens=40),
          dict(name='from the roof, 60 m', loc=P(-46, -26, 12) if single else P(-75, -45, 16),
               target=P(-2, 0.47 * LEN, 3.2 * k), lens=46 if single else 38, objs=objs),
          dict(name='wing tip', loc=P(-(tip[0] + 5 * k), tip[1] - 9 * k, tip[3] + 4.2 * k),
               target=P(-(tip[0] - 4.2 * k), tip[1] + 0.2, tip[3] - 0.4), lens=40)]
    return dict(values=vals, extras=ex,
                info=[f"largest lift of a far LOD's patch off its hull: {MEASURED['patch_lift']:.2f} m"] +
                     [f'LOD{i} bake rays that miss LOD0: {m:.1%} of its area ({m0:.1%} from 0.02 m outside); another '
                      f'material found: {o:.1%}' for i in (1, 2) for (m, o), (m0, _) in
                      [(ray_test(ob, lods['Body'][i], RAY['start']), ray_test(ob, lods['Body'][i], 0.02))]] +
                     ['flap-track low points: ' + ', '.join(f'{z:.2f}' for z in MEASURED['tracks'].values()),
                      'windows, glazing, door seams and cheat line are thin faces on the hull; skin joints are texture'])


def daylight_studio():
    """The shared preview studio suits indoor equipment: an 80 m floor, area lights on a dark world, a 500 m camera range
    and frames around the bounding sphere.  An airliner stands outdoors: a wide apron, sun and sky, tighter frames."""
    studio, camera, frame = KM.studio, KM.camera, L._frame

    def outdoor(scene, k=1.0, floor=80.0, lanes=False):
        props = studio(scene, k, max(floor, 1600.0), lanes)
        for o in props.objects:
            if o.type == 'LIGHT':
                o.hide_render = True
        bg = scene.world.node_tree.nodes['Background']
        bg.inputs['Color'].default_value = (0.36, 0.53, 0.80, 1)
        bg.inputs['Strength'].default_value = 0.9
        sd = bpy.data.lights.new('Sun', 'SUN')
        sd.energy, sd.angle, sd.color = 5.5, radians(1.5), (1.0, 0.95, 0.87)
        sun = bpy.data.objects.new('Sun', sd)
        props.objects.link(sun)
        sun.rotation_euler = (radians(42), radians(-14), radians(-38))
        scene.view_settings.look = 'AgX - Medium High Contrast'
        scene.view_settings.exposure = 0.25
        return props

    def far(*a, **kw):
        ob = camera(*a, **kw)
        ob.data.clip_end = 3000.0
        return ob

    def tight(lo, hi, direction, lens=50.0, margin=0.80):
        wide = hi[0] - lo[0] > 2.5 * (hi[1] - lo[1])                  # the LODs side by side
        return frame(lo, hi, direction, lens, 1.0 if wide else margin)
    KM.studio, KM.camera, L._frame = outdoor, far, tight


def _option(flag, default):
    argv = sys.argv
    if flag in argv:
        i = argv.index(flag)
        v = argv[i + 1]
        del argv[i:i + 2]
        return v
    return default


if __name__ == '__main__':
    variant = _option('--variant', 'single')
    L.TILE = int(_option('--tile', L.TILE))
    NAME = NAMES[variant]
    A.update(DATA[variant])
    A['zmid'] = A['fuselage'][7.5 if variant == 'single' else 16.0][3]
    A['tail_from'], A['tail_rise'] = (25.0, 0.030) if variant == 'single' else (48.0, 0.030)
    LEN = L.load_spec(NAME)['size'][2]
    daylight_studio()
    RAY.update(dict(start=0.15, reach=0.55) if variant == 'single' else dict(start=0.28, reach=0.95))
    transfer = K.transfer_to_proxies
    K.transfer_to_proxies = lambda jobs, maps, **kw: transfer(jobs, maps, extrusion=RAY['start'], **kw)
    nodes = {'Body': ((0, 0, 0), NAME)}
    nodes.update({n: (q, NAME) for n, q in sockets().items()})
    look = preview

    def with_sockets(lods):
        d = look(lods)
        d['nodes'] = tuple(sockets())
        return d
    SP.station_main(NAME, build, {'Body': ('proxy', 'proxy')}, nodes, turn=0.0, proxies=proxies, proxy_reach=RAY['reach'],
                    weights={'BodyProxy1': 0.45, 'BodyProxy2': 0.22},
                    preview=with_sockets, uv_margin=0.002)
