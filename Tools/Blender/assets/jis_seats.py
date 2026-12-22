"""
SimuLean kit: just-in-sequence (JIS) seats -- a generic car front seat and rear bench (the sequenced parts, cheap:
one renderer per LOD, hand-made proxy LODs) and the sequenced seat rack a tugger train pulls to the line side,
sharing ONE atlas / material (JisSeats.mat).  Generic design, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/jis_seats.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look]
            [--seat-set [--blend <path>]]   only SeatSet.fbx, from the saved .blend (no bake)

Outputs (a kit: every FBX is a piece using the folder material)
    Assets/SimuLean.Unity/Art/Models/JisSeats/{FrontSeat,RearBench,JisSeatRack,SeatSet}.fbx + JisSeats_*.png
    Tools/Blender/build/JisSeats.blend, Tools/Blender/previews/jis_*.png

Frame (kit rules, simulean_modular -- the vehicle frame): authored +X = Unity +X, authored +Y = Unity +Z (FORWARD:
the rack's travel direction, the seats' facing direction, as a CarBody's nose), authored +Z = Unity +Y.  Pivot =
floor centre of the footprint.  Metres.  Every named node is a bare Transform; meshes hang under it as
<Node>_LOD0/1/2 at identity.  Positions below are Unity (x, y, z).

FrontSeat   0.58 W x 0.85 D x 1.09 H generic bucket seat: seat tracks (rails 0.50 m), riser, cushion with side
            bolsters, backrest reclined 22 deg with lumbar and bolsters, headrest on two posts, recliner shield
            and lever on its outer (+X) side.  Charcoal fabric inserts, black leatherette bolsters.  Pivot = the
            rails' underside centre (the floor it is bolted to).  No nodes.  The shield is on the right (+X):
            a passenger seat of a left-hand-drive car; scale X by -1 for the driver's seat.  Reaches 0.28 m ahead
            of the pivot and 0.57 m behind it.
RearBench   1.30 W x 0.84 D x 0.98 H rear bench: base pan, cushion with three seat contours, 60 / 40 split
            backrest reclined 25 deg, three headrests.  Pivot = base underside centre.  No nodes.
SeatSet     one CarBody's seats as fitted (what a line's seat station shows on the body's SeatSocket): both front
            seats at 80 % (+-0.37 m; the driver's, -X, mirrored), the rear bench at 77 % 0.65 m behind them.  Pivot =
            the front row's centre on the floor.  Copies of the LOD meshes above (same UVs, nothing baked).  No nodes.
JisSeatRack 2.60 L x 1.40 W x 1.76 H sequenced seat trolley on the TuggerTrain coupling standard (same as its
            wagons): frame top 0.315 m, castors r 0.10 m (front pair swivelling), drawbar with the eye at the
            hitch height 0.30 m.  One deck (top 0.335 m) with 6 seat bays in 2 lanes x 3 rows, each with two
            rubber-lined rail cradles (top 0.365 m) and a sequence-number card; an open frame (corner and middle
            posts, top rails 1.76 m) with a push handle at the rear.
    Castor_FL / Castor_FR  (+-0.62, 0.235, 1.15): swivel yaw about local Y
      '- Wheel_FL / Wheel_FR   (trail 0.04 m) spin about local X
    Wheel_RL / Wheel_RR    (+-0.62, 0.10, -1.15): spin about local X
    Drawbar     (0, 0.27, 1.32): yellow tow bar, yaw about local Y
      '- Hitch_Front  (0, 0.30, 1.90): drawbar eye centre (goes on the Hitch_Rear pin of the unit in front)
    Hitch_Rear  (0, 0.30, -1.37): rear coupling pin centre
    SeatSocket_1..6   (-+0.33, 0.365, 0.98 / 0.14 / -0.70): one seat set's bay, identity rotation: a FrontSeat
                here faces +Z (the travel direction).  Sequence order: 1 = front row, -X lane (the left as you
                look forward); 2 = front row, +X lane; 3, 4 middle row; 5, 6 rear row.
    BenchSocket_1..3  (0, 0.365, 0.98 / 0.14 / -0.70): a row's centre: a RearBench here takes the whole row
                (both lanes' bays: 2k-1 and 2k).
"""

import os
import sys
import argparse
import time
from math import pi, cos, sin, radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
from mathutils import Matrix, Euler         # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import V, Part, finish, fillet_closed  # noqa: E402
import warehouse_load_units as LU           # noqa: E402  (Unit, bx, gpu_or_cpu)

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('JisSeats')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'JisSeats'
FONT = 'C:/Windows/Fonts/bahnschrift.ttf'

HZ = 0.30                                   # hitch height (the TuggerTrain standard)
ZT = 0.315                                  # wagon frame top
CR = 0.10                                   # castor wheel radius
DECK = 0.335                                # rack deck top
CRADLE = 0.03                               # rail cradle height: seats stand at DECK + CRADLE
RL, RW = 2.60, 1.40                         # rack length, width
LANES = (-0.33, 0.33)
ROWS = (0.98, 0.14, -0.70)                  # bay centres (a seat reaches 0.28 ahead, 0.58 behind)
GAP = 0.0025
SPACING = 4.0                               # bake layout pitch (m)

MATS = {}
WEIGHTS = {}


# =============================================================================
# materials
# =============================================================================

def fabric(name, color):
    """Seat fabric: a fine woven texture (two crossing fine noise bands) with a soft tone variation."""
    mat = M._new(name)
    nb = K.NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    weave = nb.m('MULTIPLY', nb.m('SINE', nb.m('MULTIPLY', nb.m('ADD', x, z), 2 * pi / 0.004)),
                 nb.m('SINE', nb.m('MULTIPLY', nb.m('SUBTRACT', y, z), 2 * pi / 0.004)))
    tone = nb.mr(nb.noise(6.0, 4, 0.6), 0.3, 0.7, 0.85, 1.12)
    col = nb.multc(color, nb.vec(tone, tone, tone))
    col = nb.mixc(nb.m('MULTIPLY', nb.cavity(0.04, 16), 0.6), col, tuple(c * 0.4 for c in color))
    nrm = nb.bump(nb.m('ADD', nb.m('MULTIPLY', weave, 0.5), nb.noise(300, 2)), 0.25, 0.0006)
    return K.finalize_material(nb, col, 0.92, 0.0, nrm)


def build_materials():
    MATS.clear()
    MATS.update({
        'Frame': M.paint('Frame', (0.30, 0.31, 0.32), rough=0.42, wear=0.9),
        'Blue': M.paint('Blue', (0.03, 0.09, 0.26), rough=0.38, wear=0.7),
        'Yellow': M.paint('Yellow', (0.80, 0.50, 0.02), rough=0.38, wear=1.1),
        'Zinc': M.galvanised('Zinc'),
        'DarkSteel': M.dark_steel('DarkSteel'),
        'PU': M.rubber('PU', color=(0.03, 0.03, 0.032), rough=0.55),
        'Hub': M.paint('Hub', (0.36, 0.36, 0.35), rough=0.4, wear=0.6, edge=0.004),
        'Rubber': M.rubber('Rubber'),
        'Liner': M.plastic('Liner', color=(0.045, 0.047, 0.05), rough=0.65, grain=0.12),
        'Card': M.paint('Card', (0.75, 0.75, 0.72), rough=0.6, wear=0.1, dirt=0.4, decals=number_decals()),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.45),
        'Fabric': fabric('Fabric', (0.040, 0.042, 0.047)),
        'Vinyl': M.vinyl('Vinyl', color=(0.016, 0.016, 0.018)),
        'Trim': M.plastic('Trim', color=(0.03, 0.03, 0.033), rough=0.5),
        'Post': M.dark_steel('Post', color=(0.55, 0.55, 0.56), rough=0.25, metal=0.95),
        'Proxy': M.plastic('Proxy'),
    })


# =============================================================================
# build helpers
# =============================================================================

bx = LU.bx


def mk(name, fn, bevel=0.003, seg=1, weight=1.0, loc=None, sharp=40.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, sharp)
    if loc is not None:
        ob.location = loc
    WEIGHTS[ob.name] = weight
    return ob


def proxy(name, fn, weight):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, 0, 1, 40, 30)
    WEIGHTS[ob.name] = weight
    return ob


def tube(p, a, b, r, mat, n=10):
    p.cylinder(a, b, r, mat, n=n)


def sq(p, a, b, s, mat):
    """Square tube between two points on an axis-aligned line."""
    a, b = V(a), V(b)
    lo = V((min(a.x, b.x) - s / 2, min(a.y, b.y) - s / 2, min(a.z, b.z) - s / 2))
    hi = V((max(a.x, b.x) + s / 2, max(a.y, b.y) + s / 2, max(a.z, b.z) + s / 2))
    for i in range(3):
        if abs(a[i] - b[i]) > 1e-6:
            lo[i], hi[i] = min(a[i], b[i]), max(a[i], b[i])
    p.box_minmax(lo, hi, mat)


def wheel(p, r, w, tread, rim, seg=16):
    """Wheel at the origin, axle along X (as tugger_train.wheel)."""
    h = w / 2
    pts = [(-h * 0.5, 0.0), (-h * 0.5, r * 0.22), (-h * 0.75, r * 0.30), (-h * 0.75, r * 0.56),
           (-h, r * 0.62), (-h, r * 0.86), (-h * 0.85, r * 0.98), (0.0, r), (h * 0.85, r * 0.98), (h, r * 0.86),
           (h, r * 0.62), (h * 0.75, r * 0.56), (h * 0.75, r * 0.30), (h * 0.5, r * 0.22), (h * 0.5, 0.0)]
    mats = [rim, rim, rim, tread, tread, tread, tread, tread, tread, tread, tread, rim, rim, rim]
    p.lathe(pts, seg, rim, axis='X', mats=mats, cap0=False, cap1=False)


def contour(p, xs, prof, lift, mats, T=None, cap='Vinyl'):
    """Upholstered pad: a side profile prof [(y, z)] lofted across X through the stations xs; lift(x) raises the
    upper (z above the profile's mid) points -- bolsters, seat contours; mats[i] = material of the band
    between xs[i] and xs[i + 1].  T: optional Matrix applied to every point (a reclined backrest)."""
    zmid = (min(v for _, v in prof) + max(v for _, v in prof)) / 2
    ymid = (min(u for u, _ in prof) + max(u for u, _ in prof)) / 2
    rings = []
    for k, x in enumerate(xs):
        dz, dy, shrink = lift(x)
        ring = []
        for u, v in prof:
            uu = u + (dy if u > ymid else 0.0)
            vv = v + (dz if v > zmid else 0.0)
            uu = ymid + (uu - ymid) * shrink
            vv = zmid + (vv - zmid) * shrink
            q = V((x, uu, vv))
            ring.append(T @ q if T is not None else q)
        rings.append(ring)
    p.loft(rings, mats[0], band_mats=mats, cap_mat=cap)


class Vehicle:
    """A rigged kit piece: nodes {node or None: [parts]}, decimation plan, LOD2 merges (as tugger_train)."""

    def __init__(self, name, nodes, pivots, parents, sockets, plan, merge=()):
        self.piece = KM.Piece(name, 'fixed', nodes, levels=3, pivots=pivots, parents=parents, sockets=sockets)
        self.name = name
        self.parts = [p for ps in nodes.values() for p in ps]
        self.proxies = []
        self.plan = plan
        self.merge = set(merge)
        self.auth_sockets = dict(sockets)


class Item(LU.Unit):
    """A bulk part with hand-made proxies (as the load units)."""


# =============================================================================
# front seat
# =============================================================================

SW = 0.27                                    # front seat half width
BACK_T = Matrix.Translation((0, -0.22, 0.30)) @ Matrix.Rotation(radians(22), 4, 'X')


def front_lift(x):
    a = abs(x)
    if a >= 0.19:
        return 0.040, 0.0, (0.94 if a > 0.262 else 1.0)
    return (0.0 if a < 0.17 else 0.02), 0.0, 1.0


def front_back_lift(x):
    a = abs(x)
    if a >= 0.18:
        return 0.0, 0.050, (0.94 if a > 0.252 else 1.0)
    return 0.0, (0.0 if a < 0.16 else 0.025), 1.0


def band_mats(xs, inner):
    return ['Fabric' if abs((a + b) / 2) < inner else 'Vinyl' for a, b in zip(xs[:-1], xs[1:])]


def build_front_seat():
    name = 'FrontSeat'
    cush = fillet_closed([(-0.25, 0.20), (0.24, 0.22), (0.28, 0.27), (0.27, 0.335), (0.20, 0.35),
                          (-0.18, 0.315), (-0.25, 0.30)], [0.01, 0.03, 0.03, 0.02, 0.03, 0.03, 0.01], 1)
    xs_c = [-0.265, -0.255, -0.19, -0.17, 0.17, 0.19, 0.255, 0.265]
    back = fillet_closed([(0.0, 0.0), (0.03, 0.20), (0.0, 0.42), (-0.01, 0.58), (-0.05, 0.62), (-0.13, 0.61),
                          (-0.14, 0.30), (-0.12, 0.02)], [0.01, 0.06, 0.04, 0.03, 0.03, 0.02, 0.03, 0.01], 1)
    xs_b = [-0.255, -0.245, -0.18, -0.16, 0.16, 0.18, 0.245, 0.255]
    head_c = BACK_T @ V((0, -0.07, 0.62))

    def body(p):
        for s in (1, -1):                                                        # seat tracks
            bx(p, s * 0.20 - 0.02, s * 0.20 + 0.02, -0.26, 0.26, 0.0, 0.035, 'DarkSteel')
            bx(p, s * 0.20 - 0.012, s * 0.20 + 0.012, -0.22, 0.22, 0.035, 0.07, 'DarkSteel')
            for yy in (-0.24, 0.24):
                bx(p, s * 0.20 - 0.03, s * 0.20 + 0.03, yy - 0.025, yy + 0.025, 0.0, 0.012, 'DarkSteel')
        bx(p, -0.23, 0.23, -0.22, 0.22, 0.07, 0.205, 'Black')                    # riser / pan
        contour(p, xs_c, cush, front_lift, band_mats(xs_c, 0.18))
        contour(p, xs_b, back, front_back_lift, band_mats(xs_b, 0.17), T=BACK_T)
        bx(p, SW - 0.005, SW + 0.02, -0.26, 0.10, 0.13, 0.30, 'Trim')            # recliner shield (outer side)
        p.cylinder((SW + 0.02, -0.20, 0.27), (SW + 0.035, -0.20, 0.27), 0.05, 'Trim', n=12)
        p.box((SW + 0.03, 0.02, 0.20), (0.02, 0.14, 0.025), 'Black', rot=Euler((radians(-8), 0, 0)))   # lever
        for s in (1, -1):                                                        # headrest posts
            p.cylinder(BACK_T @ V((s * 0.075, -0.07, 0.56)), head_c + V((s * 0.075, 0, 0.07)), 0.0065, 'Post', n=8)
        rings = []
        for dz, k in ((0.0, 0.93), (0.02, 1.0), (0.17, 1.0), (0.20, 0.88)):
            rings.append([head_c + V((u, v, 0.04 + dz)) for u, v in K.rrect(0.27 * k, 0.10 * k, 0.04, 2)])
        p.loft(rings, 'Vinyl')
    parts = [mk(name, body, 0.003, 1, weight=1.5)]

    def lod1(p):
        lp = [(-0.25, 0.20), (0.27, 0.22), (0.27, 0.34), (-0.25, 0.31)]
        p.extrude(lp, 'X', -SW, SW, 'Proxy')
        c = BACK_T @ V((0, -0.065, 0.31))
        p.box(c, (0.50, 0.15, 0.62), 'Proxy', rot=Euler((radians(22), 0, 0)))
        p.box(head_c + V((0, 0, 0.13)), (0.26, 0.10, 0.19), 'Proxy')
        bx(p, -0.23, 0.23, -0.24, 0.24, 0.0, 0.20, 'Proxy')

    def lod2(p):
        bx(p, -SW, SW, -0.25, 0.28, 0.0, 0.34, 'Proxy')
        c = BACK_T @ V((0, -0.065, 0.38))
        p.box(c, (0.50, 0.15, 0.82), 'Proxy', rot=Euler((radians(22), 0, 0)))
    l1 = proxy(f'{name}_P1', lod1, 0.35)
    l2 = proxy(f'{name}_P2', lod2, 0.2)
    return Item(name, parts, l1, l2, (0.05, 0.12), {})


# =============================================================================
# rear bench
# =============================================================================

BW = 0.65
BENCH_T = Matrix.Translation((0, -0.20, 0.26)) @ Matrix.Rotation(radians(25), 4, 'X')


def bench_lift(x):
    a = abs(x)
    if a > 0.635:
        return 0.0, 0.0, 0.94
    if a > 0.58:
        return 0.025, 0.0, 1.0
    return 0.0, 0.0, 1.0


def build_rear_bench():
    name = 'RearBench'
    cush = fillet_closed([(-0.24, 0.12), (0.24, 0.14), (0.29, 0.20), (0.27, 0.30), (0.18, 0.315),
                          (-0.18, 0.28), (-0.24, 0.26)], [0.01, 0.03, 0.03, 0.03, 0.03, 0.03, 0.01], 1)
    xs_c = [-0.65, -0.64, -0.58, -0.55, -0.22, -0.20, 0.20, 0.22, 0.55, 0.58, 0.64, 0.65]
    back = fillet_closed([(0.0, 0.0), (0.025, 0.18), (0.0, 0.40), (-0.02, 0.56), (-0.06, 0.60), (-0.12, 0.59),
                          (-0.13, 0.30), (-0.11, 0.02)], [0.01, 0.06, 0.04, 0.03, 0.03, 0.02, 0.03, 0.01], 1)

    def back_lift(x):
        a = abs(x)
        if a > 0.635:
            return 0.0, 0.0, 0.94
        if a > 0.58:
            return 0.0, 0.035, 1.0
        return 0.0, 0.0, 1.0

    def body(p):
        bx(p, -0.60, 0.60, -0.22, 0.22, 0.0, 0.12, 'Black')                       # base pan
        for s in (1, -1):                                                         # front hooks / rear feet
            bx(p, s * 0.40 - 0.03, s * 0.40 + 0.03, 0.20, 0.26, 0.0, 0.06, 'DarkSteel')
            bx(p, s * 0.45 - 0.03, s * 0.45 + 0.03, -0.26, -0.20, 0.0, 0.05, 'DarkSteel')
        seams = ['Vinyl' if 0.19 < abs((a + b) / 2) < 0.23 else m                 # seams between the three seats
                 for (a, b), m in zip(zip(xs_c[:-1], xs_c[1:]), band_mats(xs_c, 0.58))]
        contour(p, xs_c, cush, bench_lift, seams)
        # 60 / 40 split backrest (the 40 % part on the -X side)
        xs_l = [-0.65, -0.64, -0.58, -0.55, -0.15, -0.14]
        xs_r = [-0.12, -0.11, 0.55, 0.58, 0.64, 0.65]
        contour(p, xs_l, back, back_lift, band_mats(xs_l, 0.56), T=BENCH_T)
        contour(p, xs_r, back, back_lift, band_mats(xs_r, 0.56), T=BENCH_T)
        for hx, hw in ((-0.42, 0.24), (0.0, 0.20), (0.42, 0.24)):                  # headrests
            hc = BENCH_T @ V((hx, -0.065, 0.60))
            for s in (1, -1):
                p.cylinder(BENCH_T @ V((hx + s * 0.06, -0.065, 0.55)), hc + V((s * 0.06, 0, 0.08)), 0.006, 'Post',
                           n=8)
            rings = [[hc + V((u, v, 0.05 + dz)) for u, v in K.rrect(hw * k, 0.09 * k, 0.035, 2)]
                     for dz, k in ((0.0, 0.93), (0.02, 1.0), (0.13, 1.0), (0.155, 0.88))]
            p.loft(rings, 'Vinyl')
    parts = [mk(name, body, 0.003, 1, weight=1.3)]

    def lod1(p):
        lp = [(-0.24, 0.12), (0.28, 0.14), (0.28, 0.31), (-0.24, 0.27)]
        p.extrude(lp, 'X', -BW, BW, 'Proxy')
        p.box(BENCH_T @ V((0, -0.065, 0.30)), (1.30, 0.13, 0.60), 'Proxy', rot=Euler((radians(25), 0, 0)))
        for hx, hw in ((-0.42, 0.24), (0.0, 0.20), (0.42, 0.24)):
            p.box(BENCH_T @ V((hx, -0.065, 0.60)) + V((0, 0, 0.13)), (hw, 0.09, 0.16), 'Proxy')
        bx(p, -0.60, 0.60, -0.22, 0.22, 0.0, 0.12, 'Proxy')

    def lod2(p):
        bx(p, -BW, BW, -0.24, 0.29, 0.0, 0.31, 'Proxy')
        p.box(BENCH_T @ V((0, -0.065, 0.36)), (1.30, 0.13, 0.74), 'Proxy', rot=Euler((radians(25), 0, 0)))
    l1 = proxy(f'{name}_P1', lod1, 0.35)
    l2 = proxy(f'{name}_P2', lod2, 0.2)
    return Item(name, parts, l1, l2, (0.05, 0.12), {})


# =============================================================================
# JIS seat rack (a tugger wagon)
# =============================================================================

def chassis_parts(tag, L, W):
    """Frame, castors, drawbar, rear coupling (the TuggerTrain wagons' chassis and coupling standard)."""
    xc = W / 2 - 0.08
    yc = L / 2 - 0.15

    def frame(p):
        for s in (1, -1):
            bx(p, s * (W / 2 - 0.055), s * (W / 2 - 0.005), -L / 2, L / 2, ZT - 0.08, ZT, 'Frame')
        for yy in (-L / 2 + 0.025, -L / 6, L / 6, L / 2 - 0.025):
            bx(p, -W / 2 + 0.055, W / 2 - 0.055, yy - 0.025, yy + 0.025, ZT - 0.07, ZT - 0.01, 'Frame')
        for sx in (1, -1):
            for sy in (1, -1):
                p.cylinder((sx * W / 2, sy * L / 2, ZT - 0.04), (sx * W / 2, sy * (L / 2 + 0.035), ZT - 0.04), 0.035,
                           'Rubber', n=12)
                bx(p, sx * xc - 0.06, sx * xc + 0.06, sy * yc - 0.06, sy * yc + 0.06, ZT - 0.09, ZT - 0.08, 'Zinc')
        bx(p, -0.06, 0.06, L / 2, L / 2 + 0.04, 0.24, 0.30, 'DarkSteel')           # drawbar bracket
        bx(p, -0.07, 0.07, -L / 2 - 0.10, -L / 2, 0.25, 0.27, 'DarkSteel')         # rear coupling
        bx(p, -0.07, 0.07, -L / 2 - 0.10, -L / 2, 0.33, 0.35, 'DarkSteel')
        bx(p, -0.03, 0.03, -L / 2 - 0.02, -L / 2, 0.27, 0.33, 'DarkSteel')
        p.cylinder((0, -L / 2 - 0.07, 0.22), (0, -L / 2 - 0.07, 0.39), 0.012, 'Zinc', n=10)
        p.cylinder((0, -L / 2 - 0.07, 0.39), (0, -L / 2 - 0.07, 0.41), 0.028, 'Yellow', n=12)

    def fork(swivel):
        def f(p):
            if swivel:
                p.cylinder((0, 0, ZT - 0.09), (0, 0, ZT - 0.115), 0.04, 'Zinc', n=14)
            yo = -0.04 if swivel else 0.0
            bx(p, -0.05, 0.05, -0.05 + yo / 2, 0.05 + yo / 2, ZT - 0.125, ZT - 0.115, 'Zinc')
            for s in (1, -1):
                bx(p, s * 0.033, s * 0.039, yo - 0.03, yo + 0.03, CR - 0.01, ZT - 0.12, 'Zinc')
            p.cylinder((-0.042, yo, CR), (0.042, yo, CR), 0.008, 'DarkSteel', n=8)
        return f

    nodes, pivots, parents, sockets, plan = {}, {}, {}, {}, {}
    nodes[None] = [mk(f'{tag}_Frame', frame, 0.004, 1, weight=0.6)]
    plan[f'{tag}_Frame'] = (0.4, 0.06)
    merge = []
    for side, sx in (('L', -1), ('R', 1)):
        cn = f'Castor_F{side}'
        nodes[cn] = [mk(f'{tag}_{cn}', fork(True), 0.002, weight=0.5, loc=(sx * xc, yc, 0))]
        pivots[cn] = (sx * xc, yc, ZT - 0.08)
        plan[f'{tag}_{cn}'] = (0.4, None)
        wn = f'Wheel_F{side}'
        nodes[wn] = [mk(f'{tag}_{wn}', lambda p: wheel(p, CR, 0.05, 'PU', 'Hub', 16), 0.0, weight=0.5,
                        loc=(sx * xc, yc - 0.04, CR))]
        pivots[wn] = (sx * xc, yc - 0.04, CR)
        parents[wn] = cn
        plan[f'{tag}_{wn}'] = (0.4, 0.08)
        rn = f'Wheel_R{side}'
        rf = mk(f'{tag}_Fork_R{side}', fork(False), 0.002, weight=0.5, loc=(sx * xc, -yc, 0))
        nodes[None].append(rf)
        plan[rf.name] = (0.4, None)
        nodes[rn] = [mk(f'{tag}_{rn}', lambda p: wheel(p, CR, 0.05, 'PU', 'Hub', 16), 0.0, weight=0.5,
                        loc=(sx * xc, -yc, CR))]
        pivots[rn] = (sx * xc, -yc, CR)
        plan[f'{tag}_{rn}'] = (0.4, 0.08)
        merge += [cn, wn, rn]

    def drawbar(p):
        y0 = L / 2 + 0.02
        bx(p, -0.035, 0.035, y0, y0 + 0.06, 0.25, 0.29, 'DarkSteel')
        p.sweep([(0, y0 + 0.04, 0.27), (0, y0 + 0.50, 0.30)], K.rrect(0.04, 0.04, 0.006, 1), 'Yellow')
        p.lathe([(0.285, 0.022), (0.285, 0.045), (0.315, 0.045), (0.315, 0.022)], 16, 'DarkSteel',
                center=(0, y0 + 0.58, 0), axis='Z', cap0=False, cap1=False)
        p.lathe([(0.315, 0.022), (0.285, 0.022)], 16, 'DarkSteel', center=(0, y0 + 0.58, 0), axis='Z',
                cap0=False, cap1=False)
    nodes['Drawbar'] = [mk(f'{tag}_Drawbar', drawbar, 0.002, weight=0.6)]
    pivots['Drawbar'] = (0, L / 2 + 0.02, 0.27)
    plan[f'{tag}_Drawbar'] = (0.5, 0.15)
    sockets['Hitch_Front'] = (0, L / 2 + 0.60, HZ)
    parents['Hitch_Front'] = 'Drawbar'
    sockets['Hitch_Rear'] = (0, -L / 2 - 0.07, HZ)
    return nodes, pivots, parents, sockets, plan, merge


def build_rack():
    tag, L, W, H = 'JisSeatRack', RL, RW, 1.76
    xp, yps = W / 2 - 0.025, (-L / 2 + 0.025, -0.42, 0.42, L / 2 - 0.025)

    def structure(p):
        bx(p, -W / 2 + 0.01, W / 2 - 0.01, -L / 2 + 0.01, L / 2 - 0.01, ZT, DECK, 'Blue')     # deck plate
        for sx in (1, -1):
            for yy in yps:
                sq(p, (sx * xp, yy, DECK), (sx * xp, yy, H), 0.04, 'Blue')                  # posts
            sq(p, (sx * xp, -L / 2 + 0.045, H - 0.02), (sx * xp, L / 2 - 0.045, H - 0.02), 0.04, 'Blue')  # top rail
            sq(p, (sx * xp, -L / 2 + 0.045, 0.80), (sx * xp, L / 2 - 0.045, 0.80), 0.03, 'Blue')       # mid rail
        for yy in (-L / 2 + 0.025, L / 2 - 0.025):
            sq(p, (-W / 2 + 0.045, yy, H - 0.02), (W / 2 - 0.045, yy, H - 0.02), 0.04, 'Blue')
        for s in (1, -1):                                                           # push handle (rear)
            tube(p, (s * (W / 2 - 0.10), -L / 2 + 0.005, 0.95), (s * (W / 2 - 0.10), -L / 2 - 0.08, 1.05), 0.014,
                 'Frame')
        tube(p, (-W / 2 + 0.10, -L / 2 - 0.08, 1.05), (W / 2 - 0.10, -L / 2 - 0.08, 1.05), 0.016, 'Black')
        bx(p, -0.18, 0.18, L / 2 - 0.045, L / 2 - 0.035, 1.50, 1.72, 'Card')       # sequence sheet (front rail)
        for s in (1, -1):
            bx(p, s * 0.18 - 0.012, s * 0.18 + 0.012, L / 2 - 0.05, L / 2 - 0.03, 1.48, 1.74, 'Black')

    def cradles(p):
        for yr in ROWS:
            for xl in LANES:
                for s in (1, -1):
                    x = xl + s * 0.20
                    bx(p, x - 0.035, x + 0.035, yr - 0.27, yr + 0.27, DECK, DECK + CRADLE - 0.006, 'Yellow')
                    bx(p, x - 0.03, x + 0.03, yr - 0.27, yr + 0.27, DECK + CRADLE - 0.006, DECK + CRADLE, 'Liner')
                    for sy in (1, -1):                                              # end stops
                        bx(p, x - 0.035, x + 0.035, yr + sy * 0.27, yr + sy * 0.29, DECK, DECK + CRADLE + 0.03,
                           'Yellow')

    def cards(p):
        """Sequence-number cards on the deck edge in front of every bay (+-X sides)."""
        for k, s, yr in bay_cards():
            bx(p, s * (W / 2 - 0.004), s * (W / 2 + 0.001), yr - 0.09, yr + 0.09, DECK - 0.075, DECK - 0.005, 'Card')
    nodes, pivots, parents, sockets, plan, merge = chassis_parts(tag, L, W)
    for fn, bevel, r, w in ((structure, 0.002, (0.4, 0.05), 0.6), (cradles, 0.002, (0.4, None), 0.5),
                            (cards, 0.0, (1.0, None), 1.4)):
        ob = mk(f'{tag}_{fn.__name__}', fn, bevel, 1, weight=w)
        nodes[None].append(ob)
        plan[ob.name] = r
    k = 0
    for yr in ROWS:
        for xl in LANES:
            k += 1
            sockets[f'SeatSocket_{k}'] = (xl, yr, DECK + CRADLE)
    for i, yr in enumerate(ROWS, 1):
        sockets[f'BenchSocket_{i}'] = (0.0, yr, DECK + CRADLE)
    return Vehicle(tag, nodes, pivots, parents, sockets, plan, merge)


def bay_cards():
    """(bay number, side of the rack the card is on (-1 / +1 along X), y of the bay) for every bay."""
    return [(k + 1, 1 if xl > 0 else -1, yr) for k, (yr, xl) in enumerate([(yr, xl) for yr in ROWS for xl in LANES])]


def number_decals():
    """One projected digit per sequence card (the bay number)."""
    os.makedirs(BUILD_DIR, exist_ok=True)
    decals = []
    for k, s, yr in bay_cards():
        img, aspect = K.render_text_image(str(k), os.path.join(BUILD_DIR, f'decal_jis_{k}.png'), 256, FONT,
                                          bold_offset=0.02)
        h = 0.055
        decals.append(dict(image=img, origin=(s * (RW / 2 + 0.001), yr, DECK - 0.04), u=(0, -s, 0), v=(0, 0, 1),
                           size=(h * aspect, h), normal=(s, 0, 0), color=(0.02, 0.02, 0.02), depth=0.02))
    return decals



# =============================================================================
# kit, bake, LODs (as tugger_train)
# =============================================================================

def build_kit():
    build_materials()
    return [build_front_seat(), build_rear_bench(), build_rack()]


def bake(units, bake_size, save_size):
    parts = [p for u in units for p in u.parts]
    proxies = [p for u in units for p in u.proxies]
    K.atlas_unwrap(parts + proxies, margin=GAP, weights=WEIGHTS)
    offs = []
    for i, u in enumerate(units):
        d = V((i * SPACING, 0, 0))
        for o in u.parts + u.proxies:
            o.location = o.location + d
        offs.append(d)
    scene = bpy.context.scene
    scene.world = scene.world or bpy.data.worlds.new('BakeWorld')
    scene.world.light_settings.distance = 0.3
    for p in proxies:
        p.hide_render = True
    margin = max(2, int(GAP * bake_size / 2))
    paths = LU.gpu_or_cpu(K.bake_texture_set, parts, OUT_DIR, PREFIX, bake_size, save_size, margin=margin)
    for p in proxies:
        p.hide_render = False
    jobs = [(prx, u.parts, reach) for u in units if isinstance(u, Item) for prx, reach in zip(u.proxies, u.reach)]
    dim = (0.02, 0.02, 0.022, 1.0)
    maps = [(paths['albedo'], 'rgb', dim), (paths['metallic'], 'rgba', (0, 0, 0, 0.2)),
            (paths['normal'], 'normal', (0.5, 0.5, 1.0, 1)), (paths['occlusion'], 'rgb', (0.5, 0.5, 0.5, 1))]
    LU.gpu_or_cpu(K.transfer_to_proxies, jobs, maps, margin=max(1, int(GAP * save_size / 2)))
    for d, u in zip(offs, units):
        for o in u.parts + u.proxies:
            o.location = o.location - d
    mat = K.make_runtime_material(PREFIX, paths)
    K.assign_single_material(parts + proxies, mat)
    return paths


def flatten(o):
    if o.location.length > 0:
        o.data.transform(Matrix.Translation(o.location))
        o.location = (0, 0, 0)


def build_lods(units):
    for u in units:
        pc = u.piece
        if isinstance(u, Item):
            for o in u.parts + u.proxies:
                flatten(o)
            lod0 = K.join(u.parts, f'{u.name}__{u.name}_LOD0')        # exported as <Name>_LODn
            for i, p in enumerate(u.proxies, 1):
                p.name = p.data.name = f'{u.name}__{u.name}_LOD{i}'
            pc.meshes[None] = [lod0] + u.proxies
            continue
        extra2 = []
        for node, parts in pc.nodes.items():
            stem = f'{u.name}__{node or u.name}'
            levels = []
            for lvl in (1, 2):
                keep = []
                for p in parts:
                    rule = u.plan.get(p.name, (1.0, 1.0))[lvl - 1]
                    if rule is not None:
                        keep.append(K.make_lod(p, rule, f'{p.name}_L{lvl}', sharp=40))
                if lvl == 2 and node in u.merge:
                    extra2 += keep
                    continue
                if keep:
                    levels.append(K.join(keep, f'{stem}_LOD{lvl}'))
            pc.meshes[node] = [K.join(parts, f'{stem}_LOD0')] + levels
        if extra2:
            body2 = pc.meshes[None][2]
            pc.meshes[None][2] = K.join([body2] + extra2, body2.name)
        for meshes in pc.meshes.values():
            for m in meshes:
                flatten(m)


def export(units):
    for u in units:
        pc = u.piece
        root = KM.rig(pc)
        bpy.context.view_layer.update()
        for m in [m for ms in pc.meshes.values() for m in ms]:
            m.name = m.name.split('__', 1)[1]
        K.export_fbx(root, os.path.join(OUT_DIR, f'{pc.name}.fbx'))
        for o in root.children_recursive:
            o.name = f'{pc.name}__{o.name}'


# =============================================================================
# the seat set as fitted in a CarBody
# =============================================================================

# Where the seats of one set stand in a CarBody, from its SeatSocket (the front row's centre on the cabin floor;
# car_body.py: SeatSocket_FL / FR / R are the same places).  Unity (x, z) offsets.  The library seats are taller than
# the CarBody's cabin (floor 0.40, roof lining 1.30-1.32 m): a FrontSeat at full size would reach 1.49 m, through the
# roof, so the fitted set scales them -- the front seats to clear the lining by 4 cm, the bench to the 1.00 m between
# the rear wheelhouses.
SEAT_SET_FRONT = ((-0.37, 0.0), (0.37, 0.0))           # driver (left, -X: mirrored, shield outboard), passenger
SEAT_SET_BENCH = (0.0, -0.65)
SEAT_SET_SCALE = {'FrontSeat': 0.80, 'RearBench': 0.77}


def export_seat_set():
    """SeatSet.fbx: the two front seats and the rear bench of one car, as fitted (pivot = the front row's centre on the
    floor, front on +Z), one renderer per LOD built from copies of the FrontSeat / RearBench LOD meshes -- same atlas
    and UVs, so nothing is baked.  Needs those meshes in the export frame (after export(), or the saved .blend);
    the copies are removed after the export."""
    def src(name, lvl):
        o = bpy.data.objects.get(f'{name}__{name}_LOD{lvl}')
        if o is None:
            sys.exit(f'[jis] no mesh {name}__{name}_LOD{lvl}: build the kit first')
        return o

    # the export frame here: Unity (x, y, z) = (-x, z, -y) of the .blend, i.e. a Unity offset (ux, uz) is (-ux, -uz, 0)
    places = [('FrontSeat', ux, uz, ux < 0) for ux, uz in SEAT_SET_FRONT] + [('RearBench', *SEAT_SET_BENCH, False)]
    coll = bpy.context.scene.collection
    root = bpy.data.objects.new('SeatSet', None)
    coll.objects.link(root)
    made = [root]
    for lvl in range(3):
        copies = []
        for name, ux, uz, mirror in places:
            s = SEAT_SET_SCALE[name]
            o = src(name, lvl).copy()
            o.data = o.data.copy()
            coll.objects.link(o)
            o.parent = None
            o.matrix_world = Matrix.Identity(4)
            m = Matrix.Translation((-ux, -uz, 0.0)) @ Matrix.Diagonal((-s if mirror else s, s, s, 1.0))
            o.data.transform(m)
            if mirror:
                o.data.flip_normals()
            copies.append(o)
        lod = K.join(copies, f'SeatSet_LOD{lvl}')
        lod.parent = root
        made.append(lod)
    bpy.context.view_layer.update()
    tris = [K.tri_count(o) for o in made[1:]]
    print(f'[jis] SeatSet: LOD0 / LOD1 / LOD2 {tris[0]} / {tris[1]} / {tris[2]} tris')
    K.export_fbx(root, os.path.join(OUT_DIR, 'SeatSet.fbx'))
    for o in made:
        data = o.data
        bpy.data.objects.remove(o)
        if data is not None and data.users == 0:
            bpy.data.meshes.remove(data)


# =============================================================================
# previews
# =============================================================================

def _render(scene, cam, path, res, spp):
    try:
        KM.render(scene, cam, path, res, spp)
    except RuntimeError as ex:
        print(f'[jis] GPU render failed ({ex}); retrying on the CPU')
        from rail_shuttle import use_cpu
        use_cpu(scene)
        KM.render(scene, cam, path, res, spp)


def fill_rack(by, coll, base, level):
    """Rows 1 and 2: front seats in every bay; row 3: a rear bench."""
    rack = by['JisSeatRack']
    T = Matrix.Translation
    KM.place(rack.piece, base, coll, level)
    for k in range(1, 5):
        KM.place(by['FrontSeat'].piece, base @ T(rack.auth_sockets[f'SeatSocket_{k}']), coll, level)
    KM.place(by['RearBench'].piece, base @ T(rack.auth_sockets['BenchSocket_3']), coll, level)


def preview_renders(units, quick):
    scene = bpy.context.scene
    by = {u.name: u for u in units}
    for u in units:
        for o in [u.piece.root] + list(u.piece.root.children_recursive):
            o.hide_render = True
    KM.studio(scene, k=1.5, floor=120)
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'jis_{n}.png')        # noqa: E731
    I4 = Matrix.Identity(4)
    coll = K.collection('PreviewRack')
    fill_rack(by, coll, I4, 0)
    KM.scale_figure(coll, (1.30, -1.6, 0.0), 0.0)
    hero = ((3.6, 3.4, 2.6), (0.0, 0.0, 0.8), 32)
    _render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    _render(scene, KM.camera(scene, 'Cam_Side', (-4.6, -0.4, 1.5), (0.0, 0.0, 0.8), 32), out('side'), res, spp)
    coll.hide_render = True
    c = K.collection('PreviewSeats')
    T = Matrix.Translation
    KM.place(by['FrontSeat'].piece, T((-0.45, 0, 0)), c, 0)
    KM.place(by['RearBench'].piece, T((0.65, -0.1, 0)), c, 0)
    KM.place(by['FrontSeat'].piece, T((-1.15, 0, 0)), c, 1)
    KM.place(by['FrontSeat'].piece, T((-1.75, 0, 0)), c, 2)
    _render(scene, KM.camera(scene, 'Cam_Seats', (1.1, 2.6, 1.5), (-0.3, 0.0, 0.5), 38), out('seats'), res, spp)
    _render(scene, KM.camera(scene, 'Cam_SeatsB', (-1.0, -2.6, 1.4), (-0.3, 0.0, 0.5), 38), out('seats_back'), res,
            spp)
    c.hide_render = True
    for lvl in (1, 2):
        cl = K.collection(f'PreviewRack_LOD{lvl}')
        fill_rack(by, cl, I4, lvl)
        _render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 625), spp)
        cl.hide_render = True


def look(units):
    scene = bpy.context.scene
    KM.studio(scene, k=1.5)
    for u in units:
        for p in u.proxies:
            p.hide_render = True
    offs = {'FrontSeat': (-1.3, 0, 0), 'RearBench': (-1.3, -1.2, 0), 'JisSeatRack': (1.0, 0, 0)}
    for u in units:
        for o in u.parts:
            o.location = V(o.location) + V(offs[u.name])
    KM.render(scene, KM.camera(scene, 'Cam_Look', (3.2, 4.2, 2.6), (0.0, -0.3, 0.6), 35),
              os.path.join(PREVIEW_DIR, 'jis_look.png'), (1400, 900), 24)
    KM.render(scene, KM.camera(scene, 'Cam_LookS', (-0.2, 1.2, 1.2), (-1.3, -0.4, 0.5), 40),
              os.path.join(PREVIEW_DIR, 'jis_look_seats.png'), (1200, 800), 24)


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--no-render', action='store_true')
    ap.add_argument('--look', action='store_true')
    ap.add_argument('--seat-set', action='store_true', help='only SeatSet.fbx, from the saved build/JisSeats.blend '
                                                            '(no bake; the .blend is not saved)')
    ap.add_argument('--blend', default=os.path.join(BUILD_DIR, f'{PREFIX}.blend'), help='the .blend --seat-set reads')
    args = ap.parse_args(argv)
    if args.seat_set:
        bpy.ops.wm.open_mainfile(filepath=args.blend)
        export_seat_set()
        return
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))   # OptiX bakes black here
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    units = build_kit()
    if args.look:
        look(units)
        return
    bake(units, args.bake, args.save)
    build_lods(units)
    pieces = [u.piece for u in units]
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    export(units)
    blend = os.path.join(BUILD_DIR, f'{PREFIX}.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend, copy=True)
    export_seat_set()               # after the save: a failure here leaves the .blend --seat-set retries from
    if not args.no_render:
        preview_renders(units, args.quick)
    print(f'[jis] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
