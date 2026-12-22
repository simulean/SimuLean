"""
SimuLean kit: the pop-up wheel transfer module, the body a Transfer element shows at its exact size (0.80 x 0.56,
left / right); every other conveyor shape (straights, arcs, inclines) is generated in Unity (UnityRollerConveyor).
Generic, no brands.  One FBX per piece in Art/Models/ConveyorKit/, one shared atlas / material (ConveyorKit.mat).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/conveyor_kit.py --
            [--bake 2048] [--save 1024] [--quick] [--cpu] [--no-render] [--look | --baked] [--out DIR]

Frame: station frame, exported with turn 0 (specs/ConveyorKit_*.json): the flow runs Unity +X, up is +Y, the origin is
on the floor; an authored point is built from its Unity coordinates (x, y, z) at (-x, -z, y).  Metres.  Sizes,
sockets and budgets: specs/ConveyorKit_PopUpTransfer.json.

The section matches the procedural straight (Assets/SimuLean.Unity/Visuals/RollerConveyorMesh.cs defaults) so the
pieces butt onto it: roller top 0.85 (the spec's roller_top), rollers dia 60 at ~0.15 pitch with tapered ends,
folded C-channel side frames 0.12 high with their top 15 mm under the roller tops, web towards the rollers, sheet
5 mm; 50 mm square legs inset 55 mm from the ends with foot plates, a cross member under the frames and a low tie;
frame paint dark blue-grey, rollers galvanised.  Frame depth 55 mm, so 450 / 650 between frames are 0.56 / 0.76
overall (design sheet, conveyor widths).

ConveyorKit_PopUpTransfer   0.80 x 0.56 module set into a tote lane (450 between frames) (5 rollers at 0.16), four rows of four
        polyurethane wheels between the rollers that move a tote sideways without turning it.  Origin on the floor
        under the module centre; main lane along +X, the spur on -Z.
    Wheels  (0, 0.845, 0): the wheel rows with their lift beams and drive; at rest the wheel tops are 5 mm under the
            roller tops; translate local +Y by wheel_lift (0.02) for a side move (wheel tops 15 mm above the rollers).
    Path_Through_1..2   upstream edge -> downstream edge (through transfer)
    Path_Side_1..3      upstream edge -> centre -> spur edge (-Z)   (divert)
    Path_Merge_1..3     spur edge -> centre -> downstream edge      (merge: a merging tote moves with the flow)
ConveyorKit_PopUpTransfer_Left   the same module for a spur on +Z (mirrored; Path_Side_3 / Path_Merge_1 at z +0.28).
LODs are built per level (not decimated): LOD1 square frames and 6-sided rollers, LOD2 open boxes and 3-sided
rollers; the PopUpTransfer keeps two renderers (body, Wheels) per level.

    --look    no bake: LODs with the source materials, the spec check per piece (exit code 1 on a miss) and one
              contact sheet: the module joined to straight stubs, a tote on it, a 1.75 m person.
"""

import os
import sys
import argparse
import time
from math import pi, sin, cos, tan, atan2, radians, degrees, sqrt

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
import simulean_look as L                   # noqa: E402
from simulean_kit import Part               # noqa: E402

NAME = 'ConveyorKit'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir(NAME)
BUILD_DIR = os.path.join(KIT, 'build')

P_POP = 'ConveyorKit_PopUpTransfer'
U = Vector                                   # Unity-space vectors (x, y up, z)

# ---- the pieces' own numbers (specs)
RT = L.value(P_POP, 'roller_top')
MOD_L = L.value(P_POP, 'module_length')
MOD_W = L.load_spec(P_POP)['size'][2]
LIFT = L.value(P_POP, 'wheel_lift')

# ---- the procedural straight's section (RollerConveyorMesh defaults) and the design's frame depth
PITCH, ROLLER_R = 0.15, 0.03
FRAME_H, FRAME_T, FRAME_GAP, FRAME_D = 0.12, 0.005, 0.015, 0.055
LEG, LEG_INSET = 0.05, 0.05 / 2 + 0.03
ROLLER_CLEAR = 0.006
TOP, BOT = RT - FRAME_GAP, RT - FRAME_GAP - FRAME_H       # frame top / bottom
TIE_H, TIE_Y = min(0.05, BOT * 0.25), min(0.16, BOT * 0.35)
TOTE_LANE_W = 0.56                                        # racetrack lane (450 between frames): preview stubs only

# ---- pop-up wheels
WHEEL_R, WHEEL_W = 0.035, 0.024
WHEEL_TOP = RT - 0.005                                    # at rest
SIDES = {0: dict(roller=10, curve_roller=8, wheel=10), 1: dict(roller=6, curve_roller=6, wheel=0),
         2: dict(roller=3, curve_roller=3, wheel=0)}

MATS = {}
MZ = [1.0]                                                # -1 builds the mirrored (left) pieces


def build_materials():
    MATS.clear()
    MATS.update({
        # RollerConveyorMesh's default frame (0.13, 0.16, 0.20) sRGB and roller (0.60, 0.62, 0.65), in linear
        'Frame': M.paint('Frame', (0.016, 0.022, 0.033), rough=0.45, wear=0.12, dirt=0.35),
        'Roller': M.galvanised('Roller', rough=0.32),
        'Zinc': M.galvanised('Zinc', rough=0.45),
        'Wheel': M.plastic('Wheel', color=(0.045, 0.047, 0.05), rough=0.62),
        'Belt': M.rubber('Belt', color=(0.028, 0.028, 0.03), rough=0.82),
        'Motor': M.paint('Motor', (0.10, 0.11, 0.115), rough=0.4, wear=0.5),
        'Rod': M.chrome('Rod'),
        'Tote': M.plastic('Tote', color=(0.10, 0.15, 0.20), rough=0.5),
    })


# =============================================================================
# geometry in Unity coordinates
# =============================================================================

def bv(u):
    """Unity point / direction -> authored (turn 0; MZ mirrors the piece across its x-y plane)."""
    return Vector((-u[0], -MZ[0] * u[2], u[1]))


def newell(pts):
    n = Vector((0, 0, 0))
    for i, a in enumerate(pts):
        b = pts[(i + 1) % len(pts)]
        n.x += (a.y - b.y) * (a.z + b.z)
        n.y += (a.z - b.z) * (a.x + b.x)
        n.z += (a.x - b.x) * (a.y + b.y)
    return n


def poly(p, pts_u, mat, out=None, inner=None):
    """One face from Unity points, wound so its normal points along `out` or away from the point `inner`."""
    pts = [bv(q) for q in pts_u]
    ref = bv(out) if out is not None else sum(pts, Vector()) / len(pts) - bv(inner)
    if newell(pts).dot(ref) < 0:
        pts.reverse()
    p.add(pts, [tuple(range(len(pts)))], mat, recalc=False)


FACES = {'+x': ((1, -1, -1), (1, 1, -1), (1, 1, 1), (1, -1, 1)), '-x': ((-1, -1, -1), (-1, -1, 1), (-1, 1, 1), (-1, 1, -1)),
         '+y': ((-1, 1, -1), (-1, 1, 1), (1, 1, 1), (1, 1, -1)), '-y': ((-1, -1, -1), (1, -1, -1), (1, -1, 1), (-1, -1, 1)),
         '+z': ((-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1)), '-z': ((-1, -1, -1), (-1, 1, -1), (1, 1, -1), (1, -1, -1))}


def obox(p, c, ax, ay, az, size, mat, skip=(), inward=False):
    """Box centred on c with edges along the unit vectors ax, ay, az (Unity) of lengths size; skip: faces left out;
    inward: faces wound towards the centre (the inside of a tote)."""
    c = U(c)
    h = (ax * (size[0] / 2), ay * (size[1] / 2), az * (size[2] / 2))
    for key, corners in FACES.items():
        if key not in skip:
            pts = [c + h[0] * i + h[1] * j + h[2] * k for i, j, k in corners]
            if inward:
                poly(p, pts, mat, out=c - sum(pts, U()) / 4)
            else:
                poly(p, pts, mat, inner=c)


X, Y, Z = U((1, 0, 0)), U((0, 1, 0)), U((0, 0, 1))


def abox(p, lo, hi, mat, skip=()):
    lo, hi = U(lo), U(hi)
    obox(p, (lo + hi) / 2, X, Y, Z, hi - lo, mat, skip)


def tube(p, centres, radii, e1, e2, sides, mat, caps=(False, False), a0=pi / 2):
    """Rings of `sides` points round the axis through `centres` (e1, e2 span the ring plane); outward quads."""
    angs = [a0 + 2 * pi * k / sides for k in range(sides)]
    rings = [[U(c) + (e1 * cos(a) + e2 * sin(a)) * r for a in angs] for c, r in zip(centres, radii)]
    for i in range(len(rings) - 1):
        mid = (U(centres[i]) + U(centres[i + 1])) / 2
        for j in range(sides):
            k = (j + 1) % sides
            poly(p, [rings[i][j], rings[i][k], rings[i + 1][k], rings[i + 1][j]], mat, inner=mid)
    d = U(centres[-1]) - U(centres[0])
    if caps[0]:
        poly(p, rings[0], mat, out=-d)
    if caps[1]:
        poly(p, rings[-1], mat, out=d)


def cyl(p, a, b, r, sides, mat, caps=(True, True)):
    a, b = U(a), U(b)
    d = (b - a).normalized()
    e1 = d.cross(Y if abs(d.y) < 0.9 else X).normalized()
    tube(p, [a, b], [r, r], e1, d.cross(e1), sides, mat, caps)


def sweep(p, rings, prof, axes, mat, caps=None, closed=False):
    """Side faces of a 2D profile swept through `rings` (lists of Unity points, one per profile point); axes[i] =
    (A, B) the profile's axes at ring i (outward normals come from the profile); caps: convex index lists of the end
    faces (None: open ends)."""
    area = sum(prof[i][0] * prof[(i + 1) % len(prof)][1] - prof[(i + 1) % len(prof)][0] * prof[i][1]
               for i in range(len(prof)))
    sgn = 1.0 if area > 0 else -1.0
    n, m = len(prof), len(rings)
    for i in range(m if closed else m - 1):
        i2 = (i + 1) % m
        A, B = axes[i]
        for j in range(n):
            k = (j + 1) % n
            da, db = prof[k][0] - prof[j][0], prof[k][1] - prof[j][1]
            out = (A * db - B * da) * sgn
            poly(p, [rings[i][j], rings[i][k], rings[i2][k], rings[i2][j]], mat, out=out)
    if caps and not closed:
        d0 = sum(rings[1], U()) / n - sum(rings[0], U()) / n
        d1 = sum(rings[-1], U()) / n - sum(rings[-2], U()) / n
        for idx in caps:
            poly(p, [rings[0][q] for q in idx], mat, out=-d0)
            poly(p, [rings[-1][q] for q in idx], mat, out=d1)


def c_profile(side, hw):
    """The procedural straight's C-channel (web on the roller side, flanges outward), lateral a / vertical y."""
    xw, t = hw - FRAME_D, FRAME_T
    prof = [(xw, BOT), (hw, BOT), (hw, BOT + t), (xw + t, BOT + t), (xw + t, TOP - t), (hw, TOP - t), (hw, TOP),
            (xw, TOP)]
    return [(a * side, y) for a, y in prof], [(0, 1, 2, 3), (3, 4, 7, 0), (4, 5, 6, 7)]


def frame_profile(side, hw, lvl):
    if lvl == 0:
        return c_profile(side, hw)
    xw = hw - FRAME_D
    if lvl == 1:
        return [(xw * side, BOT), (hw * side, BOT), (hw * side, TOP), (xw * side, TOP)], [(0, 1, 2, 3)]
    return [(xw * side, BOT + 0.02), (xw * side, TOP), (hw * side, TOP), (hw * side, BOT + 0.02)], None   # open below


# ---- a centre line: stations (P on the floor, T along, Lat to the left / outside)

def st_line(P0, T, s):
    T = U(T).normalized()
    return U(P0) + T * s, T, U((-T.z, 0, T.x))


def st_arc(theta, R):
    """Right-hand curve entering along +X at the origin, centre (0, -R): the radial direction is the lateral +."""
    P = U((R * sin(theta), 0.0, -R + R * cos(theta)))
    T = U((cos(theta), 0.0, -sin(theta)))
    return P, T, U((sin(theta), 0.0, cos(theta)))


def frame_rings(stations, prof):
    return [[P + Lat * a + Y * y for a, y in prof] for P, T, Lat in stations]


def frames_along(p, stations, hw, lvl, mat='Frame', cut=None):
    """Both side frames along the stations.  cut(point, T) -> the point moved along T onto an end plane (oblique
    ends), applied to the last ring."""
    for side in (-1, 1):
        prof, caps = frame_profile(side, hw, lvl)
        rings = frame_rings(stations, prof)
        if cut:
            T = stations[-1][1]
            rings[-1] = [cut(q, T) for q in rings[-1]]
        sweep(p, rings, prof, [(Lat, Y) for P, T, Lat in stations], mat, caps)


def roller(p, P, T, Lat, a0, a1, lvl, rho=None, sides=None, mat='Roller'):
    """One roller across the lane at station P from lateral a0 to a1; rho(a) -> taper factor (radius / ROLLER_R).
    The roller top stays at RT (tapered rollers tilt their axis)."""
    sides = sides or SIDES[lvl]['roller']
    f = rho or (lambda a: 1.0)
    if lvl == 0:
        e = min(0.006, (a1 - a0) * 0.05)
        aa = [a0, a0 + e, a1 - e, a1]
        rr = [ROLLER_R * f(a) * k for a, k in zip(aa, (0.82, 1, 1, 0.82))]
    else:
        aa = [a0, a1]
        rr = [ROLLER_R * f(a) for a in aa]
    cs = [P + Lat * a + Y * (RT - ROLLER_R * f(a)) for a in aa]
    tube(p, cs, rr, T, Y, sides, mat)


def stand(p, P, T, Lat, hw, lvl, bot=BOT, mat='Frame', legs=(-1, 1), tie=True):
    """A leg stand across the lane at P: square legs (outer face flush with the frame), foot plates, the cross
    member under the frames and a low tie."""
    xl = hw - LEG / 2
    for side in legs:
        c = P + Lat * (side * xl) + Y * (bot / 2)
        sk = ('-y',) if lvl == 0 else ('+y', '-y') if lvl == 1 else ('+y', '-y', '-x' if side > 0 else '+x')
        obox(p, c, Lat, Y, T, (LEG, bot, LEG), mat, skip=sk)
        if lvl == 0:                                    # foot plate, its outer edge flush with the frame
            obox(p, P + Lat * (side * (hw - LEG)) + Y * 0.006, Lat, Y, T, (LEG * 2, 0.012, LEG * 2), mat, skip=('-y',))
    if len(legs) < 2 or lvl == 2:
        return
    obox(p, P + Y * (bot - TIE_H / 2), Lat, Y, T, (2 * xl - LEG, TIE_H, LEG * 0.8), mat, skip=('+x', '-x'))
    if tie and lvl == 0 and bot - TIE_H > TIE_Y + TIE_H:
        obox(p, P + Y * TIE_Y, Lat, Y, T, (2 * xl - LEG, TIE_H * 0.8, LEG * 0.6), mat, skip=('+x', '-x'))


def straight(p, x0, x1, hw, lvl, legs=True, rollers=True, P0=(0, 0, 0), T=(1, 0, 0)):
    """A straight run as the procedural conveyor draws it (preview stubs and the module's bed)."""
    L_ = x1 - x0
    st = [st_line(P0, T, x0), st_line(P0, T, x1)]
    frames_along(p, st, hw, lvl)
    xr = hw - FRAME_D - ROLLER_CLEAR
    if rollers:
        n = max(1, round(L_ / PITCH))
        for i in range(n):
            P, Tn, Lat = st_line(P0, T, x0 + (i + 0.5) * L_ / n)
            roller(p, P, Tn, Lat, -xr, xr, lvl)
    if legs:
        for s in (x0 + LEG_INSET, x1 - LEG_INSET):
            P, Tn, Lat = st_line(P0, T, s)
            stand(p, P, Tn, Lat, hw, lvl)


# =============================================================================
# units: per piece and LOD level, {node: [parts]}
# =============================================================================

class Unit:
    def __init__(self, name, build, mirror=False, spec_name=None, pivots=None):
        self.name, self.build, self.mirror = name, build, mirror
        self.spec_name = spec_name or name
        self.levels = []                     # [{node: obj}] per LOD
        self.sockets = {}                    # authored positions
        self.unity_sockets = {}
        self.values = {}
        self.pivots = pivots or {}
        self.piece = None


def mk(name, fn, sharp=40.0):
    p = Part(name, bevel=False)
    fn(p)
    ob = p.build(MATS)
    K.finish(ob, 0, 1, 40, sharp, check=False)
    return ob


def build_unit(u):
    MZ[0] = -1.0 if u.mirror else 1.0
    for lvl in range(3):
        nodes, socks, vals = u.build(lvl)
        joined = {}
        for node, parts in nodes.items():
            objs = [mk(f'{u.name}_{node or "Body"}_{k}_L{lvl}', fn, sh) for k, (fn, sh) in enumerate(parts)]
            joined[node] = K.join(objs, f'{u.name}__{node or u.name}_LOD{lvl}')
        u.levels.append(joined)
        if lvl == 0:
            u.unity_sockets = {k: U((v[0], v[1], v[2] * MZ[0])) for k, v in socks.items()}
            u.sockets = {k: bv(v) for k, v in socks.items()}
            u.values = vals
    u.pivot_auth = {n: bv(pv) for n, pv in u.pivots.items()}
    MZ[0] = 1.0
    return u


# ---- ConveyorKit_PopUpTransfer

def popup(lvl):
    hw = MOD_W / 2
    x0, x1 = -MOD_L / 2, MOD_L / 2
    n = max(1, round(MOD_L / PITCH))
    pitch = MOD_L / n
    gaps = [x0 + (i + 1) * pitch for i in range(n - 1)]                     # wheel rows between the rollers
    xr = hw - FRAME_D - ROLLER_CLEAR
    wz = [(-0.75 + 0.5 * k) * (xr - WHEEL_R - 0.012) / 0.75 for k in range(4)]   # four wheels per row
    wy = WHEEL_TOP - WHEEL_R

    def body(p):
        straight(p, x0, x1, hw, lvl, rollers=False, legs=True)
        sk = () if lvl == 0 else ('-y',)
        obox(p, (0, BOT - TIE_H - 0.0225, 0), X, Y, Z, (2 * (MOD_L / 2 - LEG_INSET) + LEG * 0.8, 0.045, 0.05), 'Frame',
             skip=sk)                                                       # lift-unit beam under the cross members
        if lvl < 2:
            for sx in (-1, 1):                                              # short-stroke lift cylinders
                c0 = U((sx * 0.15, BOT - TIE_H, 0))
                cyl(p, c0, c0 + Y * 0.03, 0.04, 10 if lvl == 0 else 6, 'Motor', caps=(False, True))

    def rollers(p):
        for i in range(n):
            P, T, Lat = st_line((0, 0, 0), X, x0 + (i + 0.5) * pitch)
            roller(p, P, T, Lat, -xr, xr, lvl)

    def wheels(p):
        zr = (wz[0] - WHEEL_R - 0.01, wz[-1] + WHEEL_R + 0.01)
        for gx in gaps:
            if lvl == 0:
                for z in wz:
                    cyl(p, (gx - WHEEL_W / 2, wy, z), (gx + WHEEL_W / 2, wy, z), WHEEL_R, SIDES[0]['wheel'], 'Wheel')
                abox(p, (gx - 0.016, wy - 0.045, zr[0]), (gx + 0.016, wy - 0.005, zr[1]), 'Zinc')   # row bar
            elif lvl == 1:
                abox(p, (gx - WHEEL_W / 2, wy - 0.01, zr[0] + 0.01), (gx + WHEEL_W / 2, WHEEL_TOP, zr[1] - 0.01), 'Wheel',
                     skip=('-y',))
                abox(p, (gx - 0.016, wy - 0.045, zr[0]), (gx + 0.016, wy - 0.01, zr[1]), 'Zinc', skip=('+y',))
            else:
                abox(p, (gx - 0.016, wy - 0.03, zr[0]), (gx + 0.016, WHEEL_TOP, zr[1]), 'Wheel', skip=('-y', '+z', '-z'))
        if lvl < 2:
            for z in (-0.13, 0.13):                                         # lift beams under the rows
                abox(p, (gaps[0] - 0.03, BOT - TIE_H + 0.035, z - 0.02), (gaps[-1] + 0.03, wy - 0.045, z + 0.02),
                     'Zinc', skip=() if lvl == 0 else ('-y',))
            for sx in (-1, 1):                                              # cross bars on the lift cylinders
                abox(p, (sx * 0.15 - 0.03, BOT - TIE_H + 0.031, -0.15), (sx * 0.15 + 0.03, BOT - TIE_H + 0.045, 0.15),
                     'Zinc', skip=() if lvl == 0 else ('-y',))
            # wheel drive: gear motor under the lift beam on the side away from the spur
            ytop = BOT - TIE_H + 0.035
            obox(p, (0.0, ytop - 0.04, 0.15), X, Y, Z, (0.16, 0.08, 0.09), 'Motor')
            if lvl == 0:
                cyl(p, (0.08, ytop - 0.045, 0.15), (0.2, ytop - 0.045, 0.15), 0.035, 10, 'Motor')

    socks = {'Path_Through_1': (x0, RT, 0), 'Path_Through_2': (x1, RT, 0),
             'Path_Side_1': (x0, RT, 0), 'Path_Side_2': (0, RT, 0), 'Path_Side_3': (0, RT, -hw),
             'Path_Merge_1': (0, RT, -hw), 'Path_Merge_2': (0, RT, 0), 'Path_Merge_3': (x1, RT, 0)}
    return ({None: [(body, 30.0), (rollers, 70.0)], 'Wheels': [(wheels, 50.0)]}, socks,
            {'roller_top': RT, 'wheel_lift': LIFT, 'wheel_top_at_rest': WHEEL_TOP, 'rollers': n, 'roller_pitch': pitch})


# =============================================================================
# measurements and the check
# =============================================================================

def measure(u):
    lv0 = list(u.levels[0].values())
    co = L.world_coords(lv0)
    ux, uy, uz = -co[:, 0], co[:, 2], -co[:, 1] * (-1.0 if u.mirror else 1.0)   # the unmirrored frame
    s = {k: v for k, v in u.unity_sockets.items()}
    v = dict(u.values)
    if u.spec_name == P_POP:
        v['module_length'] = float(ux.max() - ux.min())
        body = u.levels[0][None]
        v['roller_top'] = float(L.world_coords([body])[:, 2].max())
    return v


def spec_for(u):
    sp = dict(L.load_spec(u.spec_name))
    if u.mirror:
        sp['sockets'] = {k: [a, b, -c] for k, (a, b, c) in sp['sockets'].items()}
    return sp


def check(units):
    ok = True
    for u in units:
        lv = [list(u.levels[i].values()) for i in range(3)]
        ok &= L.check(u.name, {u.name: lv}, u.sockets, measure(u), spec=spec_for(u))
    return ok


# =============================================================================
# --look: the pieces joined to straight stubs, a tote on each
# =============================================================================

TOTE = 'Tote_SmallLoadCarrier_600x400x280'


def tote_dims():
    """(length, width, height) of the tote: its spec when there is one, else the sizes in its name."""
    sp = L.load_spec(TOTE, required=False)
    if sp:
        w, h, l = sp['size']                          # Unity (x, y, z): an item's length is its z
        return l, w, h
    return tuple(int(t) / 1000 for t in TOTE.rsplit('_', 1)[1].split('x'))


def tote(name, c, T):
    """A preview tote standing at c (bottom centre, Unity) with its length along T (open top, rim)."""
    l, w, h = tote_dims()
    T = U(T).normalized()
    lat = T.cross(Y).normalized()
    up = lat.cross(T).normalized()
    if up.y < 0:
        up = -up
    c = U(c)

    def fn(p):
        t = 0.012
        cc = c + up * (h / 2)
        obox(p, cc, T, up, lat, (l, h, w), 'Tote', skip=('+y',))
        obox(p, cc + up * (t / 2), T, up, lat, (l - 2 * t, h - t, w - 2 * t), 'Tote', skip=('+y',), inward=True)
        top = c + up * h
        for sx in (-1, 1):
            poly(p, [top + T * (sx * l / 2) + lat * (w / 2), top + T * (sx * (l / 2 - t)) + lat * (w / 2 - t),
                     top + T * (sx * (l / 2 - t)) - lat * (w / 2 - t), top + T * (sx * l / 2) - lat * (w / 2)], 'Tote',
                 out=up)
            poly(p, [top + lat * (sx * w / 2) + T * (l / 2), top + lat * (sx * (w / 2 - t)) + T * (l / 2 - t),
                     top + lat * (sx * (w / 2 - t)) - T * (l / 2 - t), top + lat * (sx * w / 2) - T * (l / 2)], 'Tote',
                 out=up)
    return mk(name, fn, 30.0)


def place(objs, yaw_deg, t):
    """Move authored objects by a Unity yaw (degrees, +X towards -Z for +90) and a Unity translation."""
    M_ = Matrix.Translation(bv(t)) @ Matrix.Rotation(-radians(yaw_deg), 4, 'Z')
    for o in objs:
        o.matrix_world = M_ @ o.matrix_world


def stub(name, x0, x1, hw, yaw, t, legs=True):
    ob = mk(name, lambda p: straight(p, x0, x1, hw, 0, legs=legs), 70.0)
    place([ob], yaw, t)
    return ob


def look(args, units):
    ok = check(units)
    if args.no_render:
        return ok
    by = {u.name: u for u in units}
    # LOD close-up first (copies of the module's three levels side by side, behind the assembly)
    lodc = []
    for k in range(3):
        base = U((-0.2 + 2.4 * k, 0, 4.6))
        for o in by[P_POP].levels[k].values():
            cp = o.copy()
            bpy.context.scene.collection.objects.link(cp)
            cp.matrix_world = Matrix.Translation(bv(base)) @ o.matrix_world
            lodc.append(cp)
    o_pop = U((0.0, 0, 0.0))
    hwt = TOTE_LANE_W / 2
    props = []
    # pop-up module in a tote lane, the spur on -Z
    pop = list(by[P_POP].levels[0].values())
    place(pop, 0, o_pop)
    by[P_POP].levels[0]['Wheels'].location.z += LIFT                     # shown mid side-move: wheels up
    props += [stub('StubLaneIn', -1.4, -MOD_L / 2, hwt, 0, o_pop), stub('StubLaneOut', MOD_L / 2, 1.6, hwt, 0, o_pop),
              stub('StubSpur', MOD_W / 2, MOD_W / 2 + 1.2, hwt, 90, o_pop),
              tote('ToteModule', o_pop + U((0, WHEEL_TOP + LIFT, -0.2)), X)]
    model = pop + props
    ex = []
    for nm, loc, tgt, lens, objs in (
            ('pop-up transfer: wheels between rollers', o_pop + U((-0.9, 1.75, 1.2)), o_pop + U((0.05, 0.8, -0.05)), 32,
             model),
            ('pop-up: lift unit and drive (under)', o_pop + U((-0.9, 0.35, 1.25)), o_pop + U((0, 0.68, 0)), 30, model),
            ('LOD0 | LOD1 | LOD2', U((2.6, 4.2, 10.5)), U((2.6, 0.5, 5.6)), 30, lodc)):
        ex.append(dict(name=nm, loc=tuple(bv(loc)), target=tuple(bv(tgt)), lens=lens, objs=objs))
    L.contact_sheet(NAME, model, args.out, extras=ex, quick=args.quick)
    return ok


# =============================================================================
# production: bake (after checkpoint C, one at a time) and export
# =============================================================================

WEIGHT = {0: 1.0, 1: 0.45, 2: 0.25}


def bake_and_export(units, bake, save):
    objs, weights, moved = [], {}, []
    for i, u in enumerate(units):
        for lvl, nodes in enumerate(u.levels):
            for o in nodes.values():
                d = Vector((6.0 * i, 8.0 * lvl, 0))                    # pieces and levels apart: no shared AO
                o.location = o.location + d
                moved.append((o, d))
                objs.append(o)
                weights[o.name] = WEIGHT[lvl]
    K.atlas_unwrap(objs, margin=0.003, weights=weights)
    scene = bpy.context.scene
    scene.world = scene.world or bpy.data.worlds.new('BakeWorld')
    scene.world.light_settings.distance = 0.3
    paths = K.bake_texture_set(objs, OUT_DIR, NAME, bake, save, margin=max(2, int(0.003 * bake / 2)))
    for o, d in moved:
        o.location = o.location - d
    mat = K.make_runtime_material(NAME, paths)
    K.assign_single_material(objs, mat)
    for u in units:
        nodes = {n: [] for n in u.levels[0]}
        pc = KM.Piece(u.name, 'fixed', nodes, levels=3, pivots=u.pivot_auth, sockets=u.sockets)
        pc.meshes = {n: [u.levels[l][n] for l in range(3)] for n in u.levels[0]}
        root = KM.rig(pc)
        bpy.context.view_layer.update()
        meshes = [m for ms in pc.meshes.values() for m in ms]
        for m in meshes:
            m.name = m.name.split('__', 1)[1]
        K.export_fbx(root, os.path.join(OUT_DIR, f'{u.name}.fbx'), turn=0)
        for o in root.children_recursive:
            o.name = f'{u.name}__{o.name}'
        u.piece = pc
    KM.report([u.piece for u in units])


def make_units():
    wheels = {'Wheels': (0.0, WHEEL_TOP, 0.0)}
    return [Unit(P_POP, popup, pivots=wheels), Unit(P_POP + '_Left', popup, mirror=True, spec_name=P_POP, pivots=wheels)]


def main():
    global OUT_DIR, BUILD_DIR
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=2048)
    ap.add_argument('--save', type=int, default=1024)
    args = L.parse(L.add_args(ap))
    if args.baked:
        blend = os.path.join(args.out or BUILD_DIR, f'{NAME}.blend')
        for pc in (P_POP, P_POP + '_Left'):
            d = os.path.join(args.out, L.snake(pc)) if args.out else ''
            L.baked_sheet(pc, blend, d, piece=pc, quick=args.quick)
        return
    if args.out:
        OUT_DIR = BUILD_DIR = args.out
        os.makedirs(args.out, exist_ok=True)
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    build_materials()
    units = [build_unit(u) for u in make_units()]
    if args.look:
        ok = look(args, units)
        print(f'[conveyor] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    os.makedirs(OUT_DIR, exist_ok=True)
    bake_and_export(units, args.bake, args.save)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{NAME}.blend'))
    print(f'[conveyor] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
