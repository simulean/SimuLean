"""
SimuLean kit: hold bags (airport baggage), four shapes that lie flat on belts, trays and carts.  Generic: no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/suitcases.py -- --look [--quick]        (no bake)
    blender -b --factory-startup -P Tools/Blender/assets/suitcases.py -- --quick --out DIR       (test bake)
    blender -b --factory-startup -P Tools/Blender/assets/suitcases.py -- --baked [--out DIR] [--piece NAME]
    blender -b --factory-startup -P Tools/Blender/assets/suitcases.py                            (production)

    --look     source materials: every piece against its spec (exit code 1 on a miss), one contact sheet of the four
               bags together and a larger picture of them lying and standing in their colours, in
               Tools/Blender/previews/suitcases/

Outputs (a kit: one FBX per piece, one shared texture set, one more set per colour on the same UVs)
    Assets/SimuLean.Unity/Art/Models/Suitcases/<Piece>.fbx, Suitcases_*.png, Suitcases_<Colour>_*.png
    Tools/Blender/build/Suitcases.blend

Pieces (length x width x height lying, metres; sizes from Tools/Blender/specs/<Piece>.json)
    Suitcase_Cabin      0.60 x 0.40 x 0.24   hard shell, grooves across it
    Suitcase_Medium     0.72 x 0.48 x 0.28   hard shell, grooves along it
    Suitcase_Large      0.82 x 0.54 x 0.32   soft sides, two front pockets, piping, corner guards
    Suitcase_Holdall    0.70 x 0.40 x 0.30   soft holdall, web straps, handles folded down, no wheels

Frame: items in the vehicle frame (turn 0).  Authored front = -Y = Unity +Z: the end with the carry handle leads, the
wheels trail; authored +X = Unity -X; +Z up.  Pivot = bottom centre.  A suitcase lies on its back, so the telescopic
handle's tubes are underneath and its front looks up.  To stand one on its wheels turn it so that Unity +Z points up
and lift it by half its length.

Hierarchy (bare Transforms, <name>_LOD0/1/2 meshes under them)
    <Piece>             root; the bag's meshes are <Piece>_LOD0/1/2 directly under it
    '- Tag              the bag tag, pivot at the carry handle: a loop round the handle whose long flat face lies on the
                        bag, facing up.  A renderer of its own at every level, plain white, so that a view can colour it with
                        a property block; at LOD2 it is two larger faces, to be read from afar.  Nothing moves.

Up to hundreds are drawn at once: one renderer (plus the tag) on one material.  LOD1 and LOD2 are hand-made proxies whose
maps are baked from LOD0, because decimation tears the thin parts of such small meshes.
Colour sets (COLOURS): Navy (base), Graphite, Burgundy, Sage, Sand, Ochre.
"""

import os
import sys
import argparse
import shutil
import time
from math import pi, cos, sin, radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir    # noqa: E402

import bpy                                  # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as L                   # noqa: E402
from warehouse_load_units import pin_uvs    # noqa: E402
from simulean_kit import V, Part, NB, rrect  # noqa: E402

PREFIX = 'Suitcases'
BUILD_DIR = os.path.join(KIT, 'build')
PIECES = ('Suitcase_Cabin', 'Suitcase_Medium', 'Suitcase_Large', 'Suitcase_Holdall')
# muted luggage colours, linear RGB
COLOURS = {'Navy': (0.018, 0.034, 0.076), 'Graphite': (0.050, 0.053, 0.058), 'Burgundy': (0.092, 0.015, 0.021),
           'Sage': (0.072, 0.108, 0.076), 'Sand': (0.400, 0.325, 0.235), 'Ochre': (0.290, 0.155, 0.042)}
BASE_COLOUR = 'Navy'
PAINTED = ('Shell', 'Fabric')               # the materials a colour set replaces

RAIL = 0.004                                # the tubes under the back lift the body this much
WHEEL_OUT, GRIP_OUT = 0.045, 0.020          # how far the wheels and the carry handle stand out of the body's ends
TAG_X, TAG_W, TAG_T = -0.06, 0.055, 0.0016  # tag: across the handle, width, thickness

MATS = {}


def dims(name):
    return tuple(L.value(name, k) for k in ('length', 'width', 'height'))


# =============================================================================
# materials
# =============================================================================

def shell(name, color):
    """Moulded polycarbonate: satin, fine grain, light scuffs on the edges."""
    mat = M._new(name)
    nb = NB(mat)
    scuff = nb.m('MULTIPLY', nb.edge_mask(0.006), nb.mr(nb.noise(30, 6, 0.65), 0.52, 0.66))
    col = nb.mixc(nb.m('MULTIPLY', scuff, 0.35), color, tuple(min(1.0, 0.25 + c) for c in color))
    rough = nb.mixf(scuff, nb.mr(nb.noise(9, 4), 0.3, 0.7, 0.32, 0.42), 0.6)
    return K.finalize_material(nb, col, rough, 0.0, nb.bump(nb.noise(700, 2), 0.06, 0.0005))


def fabric(name, color):
    """Woven polyester: matte, a fine weave, slightly uneven in tone."""
    mat = M._new(name)
    nb = NB(mat)
    x, y, z = nb.xyz(nb.obj)
    k = 2 * pi / 0.004
    weave = nb.m('MULTIPLY', nb.m('SINE', nb.m('MULTIPLY', nb.m('ADD', x, z), k)), nb.m('SINE', nb.m('MULTIPLY', y, k)))
    tone = nb.mr(nb.noise(7, 5, 0.6), 0.3, 0.7, 0.86, 1.10)
    return K.finalize_material(nb, nb.multc(color, nb.vec(tone, tone, tone)), 0.92, 0.0, nb.bump(weave, 0.25, 0.0006))


def paint_set(colour, suffix=True):
    s = f'_{colour}' if suffix else ''
    return {'Shell': shell('Shell' + s, COLOURS[colour]), 'Fabric': fabric('Fabric' + s, COLOURS[colour])}


def build_materials():
    MATS.clear()
    MATS.update(paint_set(BASE_COLOUR, suffix=False))
    MATS.update({
        'Trim': M.plastic('Trim', color=(0.020, 0.020, 0.022), rough=0.6),
        'Zip': M.plastic('Zip', color=(0.012, 0.012, 0.013), rough=0.7),
        'Webbing': M.plastic('Webbing', color=(0.030, 0.030, 0.033), rough=0.95, grain=0.25),
        'Wheel': M.rubber('Wheel', color=(0.030, 0.030, 0.032), rough=0.6),
        'Alu': M.dark_steel('Alu', color=(0.55, 0.56, 0.57), rough=0.32, metal=0.95),
        'Tag': M.plastic('Tag', color=(0.80, 0.80, 0.78), rough=0.6, grain=0.02),
    })


def make(p, sharp=50.0):
    ob = p.build(MATS)
    K.finish(ob, 0, 1, 40, sharp, check=False)
    return ob


# =============================================================================
# shared parts
# =============================================================================

def tube(p, rings, mats, cap='Shell'):
    """Skin over `rings` (equal vertex counts); mats: the material of each segment round the ring."""
    n = len(rings[0])
    verts = [v for r in rings for v in r]
    faces, fm = [], []
    for i in range(len(rings) - 1):
        for j in range(n):
            faces.append((i * n + j, i * n + (j + 1) % n, (i + 1) * n + (j + 1) % n, (i + 1) * n + j))
            fm.append(mats[j])
    last = (len(rings) - 1) * n
    faces += [tuple(reversed(range(n))), tuple(range(last, last + n))]
    p.add(verts, faces, fm + [cap, cap])


def end_stations(r, steps):
    """(distance from the end face, inset) of the rings that round an end with radius r."""
    return [(r * (1 - cos(a)), r * (1 - sin(a))) for a in (0.5 * pi * k / steps for k in range(steps + 1))]


def arch(p, a, b, out, rise, width, thick, mat, side):
    """A handle from point a to point b standing `rise` out along `out`; `side` is the direction of its width."""
    a, b, out = V(a), V(b), V(out)
    d = b - a
    pts = [a, a + d * 0.12 + out * rise, a + d * 0.5 + out * rise, a + d * 0.88 + out * rise, b]
    s, t = width / 2, thick / 2
    p.sweep(pts, [(-s, -t), (s, -t), (s, t), (-s, t)], mat, side=side)


def wheels(p, W, H, y_body, L2, inset=0.052, r=0.022):
    """Four swivel wheels at the trailing end: a housing on the body, the wheel turning about X."""
    for sx in (-1, 1):
        for z in (RAIL + inset - 0.008, H - inset):
            x = sx * (W / 2 - inset)
            p.box_minmax((x - 0.024, y_body - 0.012, z - 0.024), (x + 0.024, y_body + 0.012, z + 0.024), 'Trim')
            p.cylinder((x - 0.015, L2 - r, z), (x + 0.015, L2 - r, z), r, 'Wheel', n=8)


def back_tubes(p, W, y0, y1):
    """The telescopic handle's two tubes on the back; the bag lies on them."""
    for sx in (-1, 1):
        x = sx * W * 0.21
        p.box_minmax((x - 0.012, y0, 0.0), (x + 0.012, y1, RAIL + 0.003), 'Alu')


def folded_grip(p, W, y_end, z):
    """The telescopic handle's grip, folded into its tray on the leading end."""
    w = W * 0.21 + 0.022
    p.box_minmax((-w, y_end - 0.004, z - 0.016), (w, y_end + 0.010, z + 0.016), 'Zip')
    p.box_minmax((-w + 0.008, y_end - 0.013, z - 0.009), (w - 0.008, y_end, z + 0.009), 'Trim')


def build_tag(name, length, height, top, y_end, r, lie=0.15):
    """The tag: from the handle over the leading end (rounded with radius r), its long face lying on the bag's top
    surface (height `top`)."""
    zc = height * 0.5 + 0.005
    y0 = -length / 2 + 0.004
    t = TAG_T

    def path(lift):
        return [(TAG_X, y0, zc - 0.022), (TAG_X, y0, top - r), (TAG_X, y_end + 0.29 * r - 0.004, top - 0.29 * r + 0.004),
                (TAG_X, y_end + r, top + lift), (TAG_X, y_end + r + lie, top + lift)]
    objs = []
    for lvl in (0, 1):
        p = Part(f'{name}_Tag{lvl}')
        pts = path(0.0018)
        p.sweep(pts, [(-TAG_W / 2, -t / 2), (TAG_W / 2, -t / 2), (TAG_W / 2, t / 2), (-TAG_W / 2, t / 2)], 'Tag',
                side=(1, 0, 0))
        objs.append(make(p, 30))
    # far away: one face on top and one down the leading end, half as wide again, just clear of the LOD2 body
    p = Part(f'{name}_Tag2')
    x0, x1 = TAG_X - 0.75 * TAG_W, TAG_X + 0.75 * TAG_W
    ya, yb, z0, z1 = y0, y_end + r + lie + 0.03, zc - 0.022, height + 0.002
    p.add([(x0, ya, z0), (x1, ya, z0), (x1, ya, z1), (x0, ya, z1), (x1, yb, z1), (x0, yb, z1)],
          [(0, 1, 2, 3), (3, 2, 4, 5)], 'Tag', recalc=False)
    objs.append(make(p, 30))
    return objs


# =============================================================================
# hard shells
# =============================================================================

SEAM_H, SEAM_D = 0.007, 0.006               # half height and depth of the zip groove round the shell


def shell_ring(y, W, z0, z1, r, inset, grooves=(), g=0.0, crown=0.0):
    """Cross-section of a two-part shell at y: rounded corners, a zip groove at mid height, `grooves` (x positions) of depth g
    along the top and bottom.  -> (points, material per segment)."""
    hw, hz, zm = W / 2 - inset, (z1 - z0) / 2 - inset, (z0 + z1) / 2
    r = max(r - inset, 0.010)
    pts, mats = [], []

    def add(x, z, mat='Shell'):
        pts.append(V((x, y, zm + z)))
        mats.append(mat)

    def corner(sx, sz, a0):
        for k in range(3):
            a = radians(a0 + 45 * k)
            add(sx * (hw - r) + r * cos(a), sz * (hz - r) + r * sin(a))

    def flat(sgn):
        w = 0.008
        xs = sorted(grooves, reverse=True) if sgn > 0 else sorted(grooves)[::4]       # fewer on the back
        for gx in xs:
            gx *= hw / (W / 2)
            c = crown * (1 - (gx / hw) ** 2) if sgn > 0 else 0.0
            for dx, d in ((sgn * w, 0.0), (0.0, g), (-sgn * w, 0.0)):
                add(gx + dx, sgn * (hz - d) + c)
        if not xs:
            add(0.0, sgn * hz + (crown if sgn > 0 else 0.0))
    d = SEAM_D
    add(hw, -SEAM_H, 'Zip')
    add(hw - d, 0.0, 'Zip')
    add(hw, SEAM_H)
    corner(1, 1, 0)
    flat(1)
    corner(-1, 1, 90)
    add(-hw, SEAM_H, 'Zip')
    add(-hw + d, 0.0, 'Zip')
    add(-hw, -SEAM_H)
    corner(-1, -1, 180)
    flat(-1)
    corner(1, -1, 270)
    return pts, mats


def hard_case(name, across=0, along=(), r=0.045, crown=0.004):
    Lb, W, H = dims(name)
    W -= 0.006                                          # the side handle stands out
    top = H - 0.003                                     # the tag lies on it
    y0, y1 = -Lb / 2 + GRIP_OUT, Lb / 2 - WHEEL_OUT
    z0, z1 = RAIL, top - crown
    p = Part(f'{name}_Body')
    ends = end_stations(r, 3)
    st = [(y0 + d, i, 0.0) for d, i in ends]
    if across:                                          # grooves that wrap round the shell
        a, b = y0 + r + 0.075, y1 - r - 0.03
        for k in range(across):
            yk = a + (b - a) * k / (across - 1)
            st += [(yk - 0.009, 0.0, 0.0), (yk, 0.006, 0.0), (yk + 0.009, 0.0, 0.0)]
    elif along:
        st[-1] = (y0 + r, 0.0, 0.0)
        st += [(y0 + r + 0.05, 0.0, 0.006), (y1 - r - 0.03, 0.0, 0.006)]
    st += [(y1 - d, i, 0.0) for d, i in reversed(ends)]
    rings = [shell_ring(y, W, z0, z1, r, i, along, g, crown if i < 1e-6 or across and i < 0.0061 else 0.0)
             for y, i, g in st]
    tube(p, [q for q, _ in rings], rings[0][1])
    zm = (z0 + z1) / 2
    for y in (y0, y1):                                  # the zip across both ends
        p.box_minmax((-W / 2 + r - 0.002, y - 0.0015, zm - SEAM_H), (W / 2 - r + 0.002, y + 0.0015, zm + SEAM_H), 'Zip')
    back_tubes(p, W, y0 + r * 0.7, y1 - r * 0.7)
    folded_grip(p, W, y0, RAIL + 0.050)
    zc = H * 0.5 + 0.005
    p.box_minmax((-0.085, y0 - 0.004, zc + 0.012), (0.085, y0 + 0.004, zc + 0.030), 'Trim')      # handle mount
    arch(p, (-0.085, y0, zc), (0.085, y0, zc), (0, -1, 0), GRIP_OUT - 0.005, 0.024, 0.010, 'Trim', (0, 0, 1))
    # carry handle and lock on the side
    arch(p, (W / 2 - 0.002, -0.075, zm + 0.032), (W / 2 - 0.002, 0.075, zm + 0.032), (1, 0, 0), 0.0, 0.026, 0.016, 'Trim',
         (0, 0, 1))
    p.box_minmax((-W / 2 - 0.001, y0 + 0.10, zm - 0.014), (-W / 2 + 0.010, y0 + 0.17, zm + 0.014), 'Trim')
    wheels(p, W, H - 0.003, y1, Lb / 2)
    return make(p), y0, top, r


# =============================================================================
# soft bags
# =============================================================================

def plan_ring(W, y0, y1, r, inset, z, seg=3):
    return [V((x, y, z)) for x, y in rrect(W - 2 * inset, y1 - y0 - 2 * inset, max(r - inset, 0.01), seg,
                                           0.0, (y0 + y1) / 2)]


def pad(p, W, y0, y1, r, z, h, mat, rim='Zip'):
    """A raised pocket: a dark zip line round it, then the padded panel."""
    p.loft([plan_ring(W, y0, y1, r, 0.0, z - 0.004, 2), plan_ring(W, y0, y1, r, 0.002, z + 0.45 * h, 2),
            plan_ring(W, y0, y1, r, 0.014, z + h, 2)], mat, band_mats=[rim, mat], cap0=False)


def soft_case(name):
    Lb, W, H = dims(name)
    top = H - 0.003
    y0, y1 = -Lb / 2 + GRIP_OUT, Lb / 2 - WHEEL_OUT
    z0, z1 = RAIL, top - 0.016
    r = 0.055
    p = Part(f'{name}_Body')
    zm = z0 + (z1 - z0) * 0.62
    b = 0.005                                           # the sides belly out between the pipings
    rows = [(0.022, z0, None), (0.007, z0 + 0.008, 'Fabric'), (0.003, z0 + 0.014, 'Trim'), (0.003, z0 + 0.024, 'Trim'),
            (b, z0 + 0.028, 'Trim'), (0.0, (z0 + zm) / 2, 'Fabric'), (b, zm - 0.007, 'Fabric'), (b + 0.003, zm, 'Zip'),
            (b, zm + 0.007, 'Zip'), (b, z1 - 0.026, 'Fabric'), (0.003, z1 - 0.022, 'Trim'), (0.003, z1 - 0.012, 'Trim'),
            (0.008, z1 - 0.006, 'Trim'), (0.030, z1, 'Fabric')]
    p.loft([plan_ring(W, y0, y1, r, i, z) for i, z, _ in rows], 'Fabric', band_mats=[m for _, _, m in rows[1:]])
    # two pockets on the front (which looks up)
    split = y0 + 0.36 * (y1 - y0)
    pad(p, W - 0.10, y0 + 0.045, split - 0.012, 0.035, z1, 0.013, 'Fabric')
    pad(p, W - 0.10, split + 0.012, y1 - 0.045, 0.045, z1, 0.016, 'Fabric')
    p.box_minmax((-0.045, split - 0.055, z1 + 0.010), (0.045, split - 0.049, z1 + 0.0155), 'Alu')       # zip pull
    back_tubes(p, W, y0 + 0.03, y1 - 0.03)
    folded_grip(p, W, y0, RAIL + 0.055)
    zc = H * 0.5 + 0.005
    arch(p, (-0.10, y0 + 0.003, zc), (0.10, y0 + 0.003, zc), (0, -1, 0), GRIP_OUT - 0.002, 0.034, 0.012, 'Webbing', (0, 0, 1))
    arch(p, (W / 2 - 0.008, -0.10, zc), (W / 2 - 0.008, 0.10, zc), (1, 0, 0), 0.002, 0.034, 0.012, 'Webbing', (0, 0, 1))
    # moulded guards on the four corners that meet the floor when it stands
    for sx in (-1, 1):
        for za, zb in ((z0, z0 + 0.075), (z1 - 0.075, z1 - 0.001)):
            c = V((sx * (W / 2 - r), y1 - r, 0))
            outer = [c + V((sx * (r + 0.0) * sin(a), (r + 0.004) * cos(a), 0)) for a in (0, pi / 4, pi / 2)]
            prof = [V((sx * (W / 2 - r - 0.035), y1 + 0.004, 0))] + outer + [V((sx * W / 2, y1 - r - 0.035, 0)),
                                                                            V((sx * (W / 2 - 0.02), y1 - r - 0.035, 0)),
                                                                            V((sx * (W / 2 - r - 0.035), y1 - 0.02, 0))]
            if sx < 0:
                prof.reverse()
            p.loft([[q + V((0, 0, z)) for q in prof] for z in (za, zb)], 'Trim')
    wheels(p, W, H - 0.018, y1, Lb / 2, inset=0.055, r=0.024)
    return make(p), y0, top, 0.03


def duffel_ring(y, W, H, k, z0=0.0, n=16):
    """Cross-section of the holdall at y, `k` (0-1) its fullness: flat underneath, round on top."""
    pts = []
    full = max(abs(sin(2 * pi * (i + 0.5) / n)) for i in range(n))      # the lowest points lie on z0
    for i in range(n):
        a = 2 * pi * (i + 0.5) / n
        c, s = cos(a), sin(a)
        e = 0.62 if s >= 0 else 0.34                    # superellipse exponents: a round top, a flat bottom
        x = (W / 2) * k * (abs(c) ** e) * (1 if c > 0 else -1)
        hz = H / 2
        z = hz + hz * ((abs(s) / full) ** e) * (1 if s > 0 else -1) * (k if s > 0 else 1.0)
        pts.append(V((x, y, z0 + z)))
    return pts


def holdall(name):
    Lb, W, H = dims(name)
    strap = 0.004
    Hb = H - 0.012                                      # body top; the folded handles and the tag lie on it
    Wb = W - 2 * strap
    y0, y1 = -Lb / 2 + 0.015, Lb / 2
    p = Part(f'{name}_Body')
    st = [(y0, 0.86, 'Trim'), (y0 + 0.008, 0.93, 'Trim'), (y0 + 0.018, 0.93, 'Fabric'), (y0 + 0.09, 0.985, 'Fabric'),
          (y0 + 0.24, 1.0, 'Fabric'), (y1 - 0.24, 0.985, 'Fabric'), (y1 - 0.09, 0.985, 'Fabric'),
          (y1 - 0.018, 0.93, 'Fabric'), (y1 - 0.008, 0.93, 'Trim'), (y1, 0.86, 'Trim')]
    rings = [duffel_ring(y, Wb, Hb, k) for y, k, _ in st]
    p.loft(rings, 'Fabric', band_mats=['Trim', 'Trim'] + ['Fabric'] * 5 + ['Trim', 'Trim'])
    topz = max(v.z for v in rings[4])
    # the zip along the top
    p.box_minmax((-0.012, y0 + 0.035, topz - 0.030), (0.012, y1 - 0.035, topz + 0.0015), 'Zip')
    # two web straps round the body, and the handle loops they carry, folded over to the sides
    ys = 0.115
    for sy in (-1, 1):
        a, b = (duffel_ring(sy * ys + dy, W, Hb + strap, 1.0) for dy in (-0.019, 0.019))
        n = len(a)
        idx = [i for i in range(n) if a[i].z > 0.02 or abs(a[i].x) > 0.3 * W]
        order = [i for i in range(n)]
        faces = [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in order if i in idx and (i + 1) % n in idx]
        p.add(a + b, faces, 'Webbing', recalc=False)
    for sx in (-1, 1):
        pts = [(sx * 0.085, -ys, topz - 0.012), (sx * 0.060, -ys + 0.02, topz + 0.004), (sx * 0.035, -0.055, topz + 0.008),
               (sx * 0.035, 0.055, topz + 0.008), (sx * 0.060, ys - 0.02, topz + 0.004), (sx * 0.085, ys, topz - 0.012)]
        p.sweep(pts, [(-0.016, -0.004), (0.016, -0.004), (0.016, 0.004), (-0.016, 0.004)], 'Webbing', side=(sx, 0, 0))
    # grab handle on the leading end
    zc = H * 0.5 + 0.005
    arch(p, (-0.085, y0 + 0.001, zc), (0.085, y0 + 0.001, zc), (0, -1, 0), 0.011, 0.032, 0.008, 'Webbing', (0, 0, 1))
    return make(p), y0, topz, 0.03


# =============================================================================
# proxies
# =============================================================================

def proxy_case(name, lvl, soft=False):
    """LOD1: a rounded body with a zip band, wheels and the handle; LOD2: a chamfered box."""
    Lb, W, H = dims(name)
    p = Part(f'{name}_LOD{lvl}')
    mat = 'Fabric' if soft else 'Shell'
    y0, y1 = -Lb / 2 + GRIP_OUT, Lb / 2 - WHEEL_OUT
    r = 0.05
    if lvl == 1:
        zt, zm = H - 0.004, H * (0.62 if soft else 0.5)
        rows = [(0.030, 0.0), (0.006, 0.020), (0.0, zm - 0.008), (0.0, zm + 0.008), (0.006, zt - 0.020), (0.030, zt)]
        p.loft([plan_ring(W, y0, y1, r, i, z, 2) for i, z in rows], mat, band_mats=[mat, mat, 'Zip', mat, mat])
        for sx in (-1, 1):
            for z in (0.050, H - 0.055):
                x = sx * (W / 2 - 0.053)
                p.box_minmax((x - 0.02, y1 - 0.01, z - 0.022), (x + 0.02, Lb / 2, z + 0.022), 'Wheel')
        zc = H * 0.5 + 0.005
        p.box_minmax((-0.085, -Lb / 2 + 0.003, zc - 0.014), (0.085, y0 + 0.004, zc + 0.014), 'Trim')
        w = W * 0.21 + 0.02
        p.box_minmax((-w, y0 - 0.012, 0.038), (w, y0 + 0.004, 0.072), 'Trim')
        p.box_minmax((W / 2 - 0.004, -0.085, zc + 0.010), (W / 2 + 0.001, 0.085, zc + 0.036), 'Trim')
    else:                                               # its ends halfway out: neither the wheels nor the grip are there
        c, e = 0.030, 0.5
        ya, yb = -Lb / 2 + GRIP_OUT * e, Lb / 2 - WHEEL_OUT * e
        p.loft([plan_ring(W, ya, yb, r, i, z, 1) for i, z in ((c, 0.0), (0.0, c), (0.0, H - 0.004 - c), (c, H - 0.004))], mat)
    return make(p, 35)


def proxy_holdall(name, lvl):
    Lb, W, H = dims(name)
    p = Part(f'{name}_LOD{lvl}')
    y0, y1 = -Lb / 2 + 0.012, Lb / 2
    if lvl == 1:
        st = [(y0, 0.86), (y0 + 0.018, 0.94), (-0.10, 1.0), (0.10, 1.0), (y1 - 0.018, 0.94), (y1, 0.86)]
        p.loft([duffel_ring(y, W, H - 0.014, k, n=12) for y, k in st], 'Fabric',
               band_mats=['Trim', 'Fabric', 'Fabric', 'Fabric', 'Trim'])
        for sx in (-1, 1):
            p.box_minmax((sx * 0.045 - 0.016, -0.10, H - 0.024), (sx * 0.045 + 0.016, 0.10, H - 0.007), 'Webbing')
    else:
        p.loft([duffel_ring(y, W, H - 0.014, k, n=8) for y, k in ((y0, 0.88), (-0.12, 1.0), (0.12, 1.0), (y1, 0.88))], 'Fabric')
    return make(p, 35)


# =============================================================================
# the kit
# =============================================================================

class Bag:
    """One piece: body and tag meshes per level, the tag's pivot."""

    def __init__(self, name, body, y_end, top, r, proxies):
        Lb, W, H = dims(name)
        self.name = name
        self.tag_pivot = (TAG_X, -Lb / 2 + 0.008, H * 0.5 + 0.005)
        tags = build_tag(name, Lb, H, top, y_end, r, 0.14 if name == 'Suitcase_Holdall' else 0.15)
        self.body = [body] + proxies
        self.tag = tags
        for i, o in enumerate(self.body):
            o.name = o.data.name = f'{name}_LOD{i}'

    @property
    def levels(self):
        return [[self.body[0], self.tag[0]], [self.body[1], self.tag[1]], [self.body[2], self.tag[2]]]

    @property
    def meshes(self):
        return self.body + self.tag


def build_bag(name):
    if name == 'Suitcase_Holdall':
        body, y, top, r = holdall(name)
        prox = [proxy_holdall(name, k) for k in (1, 2)]
    elif name == 'Suitcase_Large':
        body, y, top, r = soft_case(name)
        prox = [proxy_case(name, k, soft=True) for k in (1, 2)]
    elif name == 'Suitcase_Medium':
        W = dims(name)[1]
        body, y, top, r = hard_case(name, along=[W * f for f in (-0.30, -0.15, 0.0, 0.15, 0.30)], r=0.050)
        prox = [proxy_case(name, k) for k in (1, 2)]
    else:
        body, y, top, r = hard_case(name, across=4)
        prox = [proxy_case(name, k) for k in (1, 2)]
    return Bag(name, body, y, top, r, prox)


def placed(objs, Mx, coll, mats=None):
    """Copies of `objs` placed with Mx, the painted materials swapped by `mats` (a paint_set)."""
    out = []
    for o in objs:
        c = o.copy()
        c.data = o.data.copy()
        coll.objects.link(c)
        c.matrix_world = Mx @ o.matrix_world
        for i, m in enumerate(c.data.materials):
            if mats and m and m.name in PAINTED:
                c.data.materials[i] = mats[m.name]
        out.append(c)
    return out


def standing(length, x, y, yaw=0.0):
    """Matrix that stands a bag on its wheels at (x, y), its front towards -Y (turned by yaw degrees)."""
    return Matrix.Translation((x, y, length / 2)) @ Matrix.Rotation(pi + radians(yaw), 4, 'Z') @ Matrix.Rotation(-pi / 2, 4, 'X')


# =============================================================================
# --look
# =============================================================================

def look(bags, args):
    ok = True
    for b in bags:
        lo, hi = L.bounds(b.levels[0])
        s = hi - lo
        ok &= L.check(b.name, {b.name: b.levels}, {'Tag': b.tag_pivot},
                      {'length': float(s[1]), 'width': float(s[0]), 'height': float(s[2])})
    if args.no_render:
        return ok
    coll = K.collection('LookBags')
    x, row = 0.0, [[], [], []]
    T = Matrix.Translation
    for b in bags:
        W = dims(b.name)[1]
        x += W / 2
        for lvl in range(3):
            row[lvl] += placed(b.levels[lvl], T((x - 1.1, 0, 0)), coll)
        x += W / 2 + 0.16
    sets = {c: paint_set(c) for c in COLOURS}
    names = list(COLOURS)

    def cast(i, dy=0.0):
        """Six standing bags, one per colour, starting with shape i."""
        out = []
        for k, c in enumerate(names):
            b = bags[(k + i) % 3]                       # the holdall does not stand
            out += placed(b.levels[0], standing(dims(b.name)[0], (k - 2.5) * 0.62, dy, 18), coll, sets[c])
        return out
    stand = cast(0)
    lying = []
    for k, c in enumerate(names):
        b = bags[(k + 3) % 4]
        lying += placed(b.levels[0], T(((k - 2.5) * 0.62, 0, 0)), coll, sets[c])
    for b in bags:
        for o in b.meshes:
            o.hide_render = True
            o.hide_viewport = False
    ex = [dict(name='standing, six colours', loc=(0.5, -4.6, 1.5), target=(0, 0, 0.36), lens=40, objs=stand),
          dict(name='lying, six colours', loc=(0.8, -4.2, 2.4), target=(0, 0, 0.1), lens=40, objs=lying),
          dict(name='LOD1', loc=(0.7, -3.0, 1.9), target=(0, 0, 0.1), lens=40, objs=row[1]),
          dict(name='LOD2', loc=(0.7, -3.0, 1.9), target=(0, 0, 0.1), lens=40, objs=row[2]),
          dict(name='leading end and tag', loc=(-1.05, -1.25, 0.75), target=(-0.75, -0.2, 0.12), lens=35),
          dict(name='wheels', loc=(0.35, 1.25, 0.65), target=(-0.15, 0.3, 0.12), lens=35)]
    L.contact_sheet(PREFIX, row[0], args.out, turn=0, extras=ex, quick=args.quick)
    # one larger picture: a tile of the sheet is too small to judge a bag by
    scene = bpy.context.scene
    show = placed(stand, T((0, 1.15, 0)), coll) + row[0]
    for o in scene.objects:
        if o.type == 'MESH' and not o.name.startswith('Floor_Studio'):
            o.hide_render = o not in show
    KM.render(scene, KM.camera(scene, 'Cam_Bags', (1.3, -3.9, 2.0), (0.0, 0.35, 0.22), 42),
              os.path.join(L.preview_dir(PREFIX, args.out), 'bags.png'), (1400, 860), 32 if args.quick else 96)
    return ok


# =============================================================================
# bake and export
# =============================================================================

GAP = 0.0025                                # atlas island gap (UV units)
PROXY_WEIGHT = (0.45, 0.30)
SUFFIX = {'albedo': 'Albedo', 'emission': 'Emission', 'metallic': 'MetallicSmoothness', 'normal': 'Normal',
          'occlusion': 'Occlusion'}


def bake_kit(bags, args, out_dir, build_dir):
    """One atlas for the four bags; the proxies' maps from LOD0; one more albedo per colour on the same UVs."""
    scene = bpy.context.scene
    lod0 = [o for b in bags for o in b.levels[0]]
    tags = [o for b in bags for o in b.tag[1:]]
    far = [o for b in bags for o in b.body[1:]]
    every = lod0 + far
    weights = {b.body[1].name: PROXY_WEIGHT[0] for b in bags}
    weights.update({b.body[2].name: PROXY_WEIGHT[1] for b in bags})
    K.atlas_unwrap(every, margin=GAP, weights=weights, margin_method='FRACTION')
    for b in bags:                                      # the plain far tags share one texel of the near one
        for o in b.tag[1:]:
            pin_uvs(o, b.tag[0])
    for i, b in enumerate(bags):                        # apart, so that they do not shade each other
        for o in b.meshes:
            o.location.x += 2.0 * i
    scene.world = bpy.data.worlds.new('BakeWorld')
    scene.world.light_settings.distance = 0.15
    for o in far + tags:
        o.hide_render = True
    os.makedirs(out_dir, exist_ok=True)
    margin, tmargin = max(1, int(GAP * args.bake / 2)), max(1, int(GAP * args.save / 2))
    paths = K.bake_texture_set(lod0, out_dir, PREFIX, args.bake, args.save, margin=margin, atlas=every)
    colours = {}
    for c in COLOURS:
        if c == BASE_COLOUR:
            continue
        mats = paint_set(c)
        saved = [(o, list(o.data.materials)) for o in lod0]
        for o in lod0:
            for i, m in enumerate(o.data.materials):
                if m and m.name in PAINTED:
                    o.data.materials[i] = mats[m.name]
        used = sorted({s.material for o in lod0 for s in o.material_slots if s.material}, key=lambda m: m.name)
        img = K.new_image(f'bake_{c}', args.bake)
        K.bake_channel(lod0, used, 'albedo', img, samples=48, margin=margin)
        arr = {'albedo': K.downsample(K.image_array(img), args.bake // args.save)}
        bpy.data.images.remove(img)
        for o, ms in saved:
            for i, m in enumerate(ms):
                o.data.materials[i] = m
        K.fill_gutters(arr, K.atlas_cover(every, args.save, arr['albedo'], label=f' ({c})'))
        colours[c] = os.path.join(out_dir, f'{PREFIX}_{c}_Albedo.png')
        K.write_png(colours[c], arr['albedo'], 3)
    for o in far + tags:
        o.hide_render = False
    dim = {'albedo': (0.05, 0.05, 0.05, 1), 'emission': (0, 0, 0, 1), 'metallic': (0, 0, 0, 0.3),
           'normal': (0.5, 0.5, 1.0, 1), 'occlusion': (0.6, 0.6, 0.6, 1)}
    kind = {'albedo': 'rgb', 'emission': 'rgb', 'metallic': 'rgba', 'normal': 'normal', 'occlusion': 'rgb'}
    jobs = [(b.body[k], [b.body[0]], 0.05) for b in bags for k in (1, 2)]
    maps = [(paths[k], kind[k], dim[k]) for k in SUFFIX] + [(f, 'rgb', dim['albedo']) for f in colours.values()]
    K.transfer_to_proxies(jobs, maps, margin=tmargin, extrusion=0.03, atlas=every)
    for c in colours:
        for k, s in SUFFIX.items():
            if k != 'albedo':
                shutil.copyfile(paths[k], os.path.join(out_dir, f'{PREFIX}_{c}_{s}.png'))
    K.assign_single_material(every + tags, K.make_runtime_material(PREFIX, paths))
    for i, b in enumerate(bags):
        for o in b.meshes:
            o.location.x -= 2.0 * i
        root = K.empty(b.name, (0, 0, 0), size=0.3, display='ARROWS')
        tag = K.empty(f'Tag_{b.name}', b.tag_pivot, size=0.05)
        bpy.context.view_layer.update()
        for o in b.body:
            K.bake_into(o, root)
        for k, o in enumerate(b.tag):
            K.bake_into(o, tag)
        K.parent_keep_local(tag, root)
        tag.name = 'Tag'
        for k, o in enumerate(b.tag):
            o.name = o.data.name = f'Tag_LOD{k}'
        bpy.context.view_layer.update()
        K.export_fbx(root, os.path.join(out_dir, f'{b.name}.fbx'))
    os.makedirs(build_dir, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build_dir, f'{PREFIX}.blend'))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=1024)
    ap.add_argument('--piece', default=PIECES[0], choices=PIECES, help='the piece --baked shows')
    args = L.parse(L.add_args(ap))
    if args.baked:
        L.baked_main(PREFIX, args.out, BUILD_DIR, piece=args.piece, quick=args.quick, distances=(3.0, 15.0))
        return
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    build_materials()
    bags = [build_bag(n) for n in PIECES]
    if args.look:
        ok = look(bags, args)
        print(f'[suitcases] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    bake_kit(bags, args, args.out or library_dir(PREFIX), args.out or BUILD_DIR)
    print(f'[suitcases] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
