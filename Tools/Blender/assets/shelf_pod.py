"""
SimuLean asset: shelf pod of a goods-to-person warehouse (the mobile rack an AGV drives under,
lifts and carries to a picking station).  Generic, no brands or logos.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/shelf_pod.py --
            [--look | --baked] [--quick] [--bake 4096] [--save 2048] [--cpu] [--no-render] [--out DIR]

    --look       no bake / export: build everything, check sizes, socket and triangles per LOD against
                 specs/ShelfPod.json (exit code 1 on a miss) and render the LOD0 source materials into
                 one contact sheet (simulean_look: the tuning loop)
    --baked      after a bake: the baked textures of LOD0 / LOD1 / LOD2 at 5 m and 25 m, one sheet, and
                 the mean albedo per material region (the step before a production bake)
    --quick      fewer samples with --look; a 1024 px bake without it
    --out DIR    write everything (contact sheet, textures, FBX, .blend) into DIR instead of the
                 repository folders; nothing is written under Assets/ or Tools/Blender/

Outputs (a kit of two pieces on one atlas and one material)
    Assets/SimuLean.Unity/Art/Models/ShelfPod/ShelfPod.fbx          about 70 % of the cells filled
    Assets/SimuLean.Unity/Art/Models/ShelfPod/ShelfPod_Sparse.fbx   about 35 % of the cells filled
    Assets/SimuLean.Unity/Art/Models/ShelfPod/ShelfPod_{Albedo,MetallicSmoothness,Normal,Occlusion,Emission}.png
    Tools/Blender/build/ShelfPod.blend, Tools/Blender/previews/shelf_pod/contact-sheet.jpg

Frame (kit rules): authored +X = Unity +X, authored +Y = Unity +Z, authored +Z = Unity +Y (up).
Pivot = floor centre.  The pod is symmetric, it has no front.  Metres.

Sizes
    frame 1.20 x 1.20 m, height 2.20 m
    four steel legs 40 x 40 mm at the corners (centres +-0.58), clear gap between them 1.12 m,
    on rubber feet (12 mm, inside the footprint); slots every 0.10 m on their two outer faces
    lower frame: a 40 x 60 mm steel rail between the legs, underside 0.42 m above the floor,
    with a steel tray and a gusset at every leg
    above the rail steel does not show: the fabric wraps the corner posts (0.48 .. 2.20 m) and
    the top rail (2.17 .. 2.20 m); the fabric top lies 50 mm below the rail, with ridges on the
    cell walls and a sag in every panel
    fabric body 0.48 .. 2.17 m, its faces 15 mm behind the posts' faces
    fine faces (Unity +-Z):  4 columns x 8 levels of cells 0.28 m wide, 0.14 m deep
                             (levels A..H upward: 0.24, 6 x 0.20, 0.25 m high)
    deep faces (Unity +-X):  2 columns x 6 cells 0.43 m wide, 0.22 m deep (0.29, 4 x 0.27,
                             0.32 m high) between two side strips (the fine cells' sides: a seam, strap tabs)
    every cell: a front lip that sags with the fabric, elastic strap(s) across the opening, a
    label plate on the lip (column number + level letter, a small code block); goods (cartons,
    bags, bottles, in low relief) in part of the cells
    pod number plate on the top band of both deep faces

Socket (bare Transform, Unity axes)
    CarrySocket (0, 0.42, 0)   the underside of the lower frame: an AGV's LoadSocket goes here
                               (the AGV drives under it - its highest point and lift come from
                               specs/AGV.json, the clearance is checked by --look)

Built for a field of pods: ONE renderer per LOD and one shared material (GPU instancing).
LOD1 / LOD2 are hand-made proxies with their own islands in the same atlas, baked from LOD0
(simulean_kit.transfer_to_proxies): LOD1 keeps the cell grid as shallow recesses, LOD2 is a
box on four legs.  Budgets: LOD0 <= 6 000 triangles, LOD1 <= 1 500, LOD2 <= 250.
ShelfPod_Sparse is ShelfPod without part of the goods: same meshes, same UV islands.
"""

import os
import sys
import argparse
import random
import time
from math import pi, sin, cos

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
import numpy as np                          # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import V, Part, NB, rrect, finish, finalize_material  # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('ShelfPod')
BUILD_DIR = os.path.join(KIT, 'build')
PREFIX = 'ShelfPod'
FONT = 'C:/Windows/Fonts/bahnschrift.ttf'
GAP = 0.0015                                # atlas island gap (UV units)

# ---- sizes (specs/ShelfPod.json holds what other models depend on) -----------------------
SPEC = L.load_spec(PREFIX)
HALF = SPEC['size'][0] / 2                  # half of the 1.20 m frame
LEG = L.value(PREFIX, 'upright_section')    # upright section
LEGC = HALF - LEG / 2                       # upright centre
INNER = HALF - LEG                          # 0.56: half of the clear gap between uprights
Z_FOOT = 0.012                              # rubber foot
Z_TOP = SPEC['size'][1]
Z_BEAM0 = L.socket(PREFIX, 'CarrySocket')[1]   # underside of the lower frame (60 mm rail)
Z_BEAM1 = Z_BEAM0 + 0.06
Z_FAB0, Z_FAB1 = 0.48, 2.17                 # fabric body
Z_WALL = Z_FAB1 - 0.045                     # top of the cell walls (under the top band)
Z_ROOF = Z_TOP - 0.05                       # the fabric top, dropped below the rail
FACE = 0.585                                # fabric face plane (15 mm behind the upright face)
LIP = 0.035                                 # front lip of a cell
FINE_ROWS = (0.24, 0.20, 0.20, 0.20, 0.20, 0.20, 0.20, 0.25)
DEEP_ROWS = (0.29, 0.27, 0.27, 0.27, 0.27, 0.32)
FINE_COLS = (-0.56, -0.28, 0.0, 0.28, 0.56)
DEEP_COLS = (-0.43, 0.0, 0.43)             # 15 mm inside the fine cells' back wall: more than the
                                            # fabric's shader bevel, which reads any surface nearer as an edge
D_FINE, D_DEEP = 0.14, 0.22                 # cell depth
D_PROXY = 0.05                              # LOD1 recess (in front of every item)
SLOT_PITCH, SLOT_W, SLOT_H, SLOT_D = 0.10, 0.010, 0.045, 0.006
POD_NUMBER = '0417'
SHEET_U, SHEET_V0, SHEET_V1 = 1.2, 0.38, 2.20   # the printed sheet covers a whole face
FILL = (0.35, 0.70)                         # share of filled cells: sparse, full
SOCKETS = {'CarrySocket': (0.0, 0.0, Z_BEAM0)}
NUMBER_V = Z_FAB1 - 0.0225                  # pod number plate: on the top band

MATS = {}
WEIGHTS = {}                                # part name -> texel weight
ZUP = V((0, 0, 1))


class Face:
    """One side of the pod: n = outward normal, r = to the right as seen from outside."""

    def __init__(self, key, n, r, deep):
        self.key, self.n, self.r, self.deep = key, V(n), V(r), deep
        self.cols = DEEP_COLS if deep else FINE_COLS
        self.rows = DEEP_ROWS if deep else FINE_ROWS
        self.depth = D_DEEP if deep else D_FINE
        self.sag, self.bow = (0.010, 0.005) if deep else (0.006, 0.003)
        self.spans = 4 if deep else 2       # lip segments per cell (the hang of the fabric)

    def P(self, u, v, w=0.0):
        """u across, v up, w depth behind the fabric face."""
        return self.n * (FACE - w) + self.r * u + ZUP * v

    def cells(self):
        """(column, level, u0, u1, floor height, cell height)."""
        z = Z_FAB0
        for k, h in enumerate(self.rows):
            for i in range(len(self.cols) - 1):
                yield i, k, self.cols[i], self.cols[i + 1], z, h
            z += h


FACES = [Face('S', (0, -1, 0), (1, 0, 0), False), Face('N', (0, 1, 0), (-1, 0, 0), False),
         Face('E', (1, 0, 0), (0, 1, 0), True), Face('W', (-1, 0, 0), (0, -1, 0), True)]


# =============================================================================
# materials
# =============================================================================

def fabric(name, color):
    """Coated polyester fabric: matte, soft folds, a little darker (never grey) in the cells."""
    mat = M._new(name)
    nb = NB(mat, period={})
    tone = nb.mr(nb.noise(2.2, 4, 0.55), 0.3, 0.7, 0.93, 1.04)
    col = nb.multc(color, nb.vec(tone, tone, tone))
    folds = nb.noise(7.0, 5, 0.6, dist=0.4)
    col = nb.mixc(nb.mr(folds, 0.6, 0.85, 0.0, 0.12), col, tuple(c * 0.7 for c in color))
    # the albedo carries colour only (occlusion has its own map): inside a cell the fabric is a
    # little darker, by position, never by a cavity term
    x, y, z = nb.xyz(nb.obj)
    behind = nb.m('SUBTRACT', FACE, nb.m('MAXIMUM', nb.m('ABSOLUTE', x), nb.m('ABSOLUTE', y)))
    inside = nb.m('MULTIPLY', nb.mr(behind, 0.012, 0.06), nb.mr(z, Z_WALL + 0.02, Z_WALL))
    col = nb.mixc(nb.m('MULTIPLY', inside, 0.2), col, (color[0] * 0.5, color[1] * 0.42, color[2] * 0.5))
    dust = nb.m('MULTIPLY', nb.up_mask(0.6, 0.95), nb.mr(nb.noise(5.0, 6, 0.6), 0.4, 0.8, 0.05, 0.30))
    col = nb.mixc(dust, col, M.DUST)
    nrm = nb.bevel_normal(0.007)
    nrm = nb.bump(folds, 0.30, 0.006, nrm)
    nrm = nb.bump(nb.noise(900, 2, 0.5), 0.08, 0.0004, nrm)
    return finalize_material(nb, col, nb.mr(folds, 0.3, 0.7, 0.84, 0.92), 0.0, nrm)


def steel(name, color=(0.50, 0.51, 0.53)):
    """Powder-coated / galvanised steel section: light grey, a soft radius on every edge."""
    mat = M._new(name)
    nb = NB(mat, period={})
    col = nb.mixc(nb.mr(nb.noise(60.0, 2, 0.5), 0.35, 0.65), tuple(c * 0.90 for c in color), color)
    col = nb.mixc(nb.mr(nb.noise(3.0, 6, 0.6), 0.5, 0.8, 0.0, 0.3), col, tuple(c * 0.7 for c in color))
    x, y, z = nb.xyz(nb.obj)
    scuff = nb.m('MULTIPLY', nb.mr(z, 0.30, 0.0), nb.mr(nb.noise(25.0, 5, 0.6), 0.45, 0.7))
    col = nb.mixc(nb.m('MULTIPLY', scuff, 0.5), col, (0.10, 0.10, 0.10))
    r = nb.m('ADD', 0.48, nb.mr(nb.noise(12.0, 3), 0.3, 0.7, -0.06, 0.08))
    return finalize_material(nb, col, r, 0.6, nb.bevel_normal(0.003))


def webbing(name):
    """Elastic strap: cream woven band (warmer and duller than the steel), fine ribs along it."""
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    ribs = nb.m('SINE', nb.m('MULTIPLY', z, 2 * pi / 0.004))
    col = nb.mixc(nb.mr(nb.noise(40.0, 3), 0.3, 0.7), (0.60, 0.51, 0.36), (0.70, 0.61, 0.44))
    col = nb.mixc(nb.mr(nb.noise(6.0, 5, 0.6), 0.55, 0.8, 0.0, 0.3), col, (0.40, 0.33, 0.23))
    return finalize_material(nb, col, 0.92, 0.0, nb.bump(ribs, 0.25, 0.0006))


def printed(name, sheets, paper, ink):
    """A plate printed from the face sheets (white-on-transparent images covering a whole
    fine / deep face): the text reads left to right on every side of the pod."""
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    on_fine = nb.m('GREATER_THAN', nb.m('ABSOLUTE', y), nb.m('ABSOLUTE', x))
    u_fine = nb.m('MULTIPLY', nb.m('MULTIPLY', x, nb.m('SIGN', y)), -1.0)
    u_deep = nb.m('MULTIPLY', y, nb.m('SIGN', x))
    sv = nb.m('DIVIDE', nb.m('SUBTRACT', z, SHEET_V0), SHEET_V1 - SHEET_V0)

    def alpha(img, u):
        su = nb.m('DIVIDE', nb.m('ADD', u, SHEET_U / 2), SHEET_U)
        return nb.image(img, nb.vec(su, sv, 0.0), 'CLIP', 'Cubic')[1]
    a = nb.mixf(on_fine, alpha(sheets[True], u_deep), alpha(sheets[False], u_fine))
    col = nb.mixc(nb.mr(nb.noise(30.0, 3), 0.3, 0.7), paper, tuple(c * 0.9 for c in paper))
    col = nb.mixc(a, col, ink)
    return finalize_material(nb, col, 0.45, 0.0, nb.bevel_normal(0.0015))


def goods(name, color, rough=0.6, band=None, bevel=0.004):
    """A carton, bag or bottle: one colour, optionally a printed band (colour, pitch, share)."""
    mat = M._new(name)
    nb = NB(mat, period={})
    tone = nb.mr(nb.noise(4.0, 3, 0.5), 0.3, 0.7, 0.90, 1.07)
    col = nb.multc(color, nb.vec(tone, tone, tone))
    if band:
        x, y, z = nb.xyz(nb.obj)
        f = nb.m('FRACT', nb.m('DIVIDE', z, band[1]))
        col = nb.mixc(nb.m('LESS_THAN', f, band[2]), col, band[0])
    return finalize_material(nb, col, rough, 0.0, nb.bevel_normal(bevel))


# goods palette: about 2/3 kraft and white, 1/4 muted, the rest saturated
BOX_MATS = (('Kraft', 4.0), ('KraftDark', 1.5), ('BoxWhite', 2.5), ('BoxSlate', 1.0), ('BoxSage', 1.0),
            ('BoxSand', 1.0), ('BoxRed', 0.5), ('BoxBlue', 0.5))
BAG_MATS = (('BagClear', 3.0), ('BagGrey', 1.0), ('BagSand', 1.0))
BOTTLE_MATS = (('BottleWhite', 3.0), ('BottleAmber', 1.0), ('BottleSlate', 1.0))
CAP_MATS = (('CapDark', 1.0), ('CapWhite', 1.0))


def pick(rng, table):
    return rng.choices([n for n, _ in table], [w for _, w in table])[0]


def build_materials():
    MATS.clear()
    sheets = {deep: label_sheet(deep) for deep in (False, True)}
    MATS.update({
        'Fabric': fabric('Fabric', (0.87, 0.72, 0.03)),
        'Steel': steel('Steel'),
        'Rubber': M.rubber('Rubber'),
        'Strap': webbing('Strap'),
        'Label': printed('Label', sheets, (0.84, 0.84, 0.80), (0.02, 0.02, 0.022)),
        'NumberPlate': printed('NumberPlate', sheets, (0.03, 0.03, 0.035), (0.86, 0.86, 0.84)),
        'Kraft': goods('Kraft', (0.36, 0.22, 0.11), 0.85, ((0.30, 0.18, 0.07), 0.11, 0.2)),
        'KraftDark': goods('KraftDark', (0.25, 0.15, 0.075), 0.85, ((0.55, 0.52, 0.45), 0.17, 0.12)),
        'BoxWhite': goods('BoxWhite', (0.74, 0.74, 0.70), 0.6, ((0.50, 0.52, 0.55), 0.09, 0.25)),
        'BoxSlate': goods('BoxSlate', (0.16, 0.21, 0.27), 0.55, ((0.62, 0.62, 0.60), 0.12, 0.2)),
        'BoxSage': goods('BoxSage', (0.24, 0.30, 0.21), 0.6, ((0.66, 0.64, 0.56), 0.10, 0.2)),
        'BoxSand': goods('BoxSand', (0.50, 0.41, 0.29), 0.7, ((0.20, 0.17, 0.14), 0.13, 0.12)),
        'BoxRed': goods('BoxRed', (0.42, 0.05, 0.04), 0.5, ((0.72, 0.70, 0.66), 0.13, 0.2)),
        'BoxBlue': goods('BoxBlue', (0.04, 0.14, 0.38), 0.5, ((0.72, 0.72, 0.70), 0.09, 0.25)),
        'BagClear': goods('BagClear', (0.66, 0.67, 0.67), 0.25, bevel=0.01),
        'BagGrey': goods('BagGrey', (0.20, 0.20, 0.21), 0.35, bevel=0.01),
        'BagSand': goods('BagSand', (0.52, 0.46, 0.36), 0.35, bevel=0.01),
        'BottleWhite': goods('BottleWhite', (0.74, 0.74, 0.71), 0.3, ((0.30, 0.34, 0.40), 0.16, 0.35)),
        'BottleAmber': goods('BottleAmber', (0.30, 0.15, 0.05), 0.25, ((0.72, 0.70, 0.62), 0.15, 0.4)),
        'BottleSlate': goods('BottleSlate', (0.15, 0.20, 0.26), 0.3, ((0.70, 0.70, 0.68), 0.14, 0.3)),
        'CapDark': goods('CapDark', (0.03, 0.03, 0.035), 0.4),
        'CapWhite': goods('CapWhite', (0.85, 0.85, 0.85), 0.4),
    })


def label_spot(f, u0, u1, z):
    """Centre of a cell's label plate on its lip (it hangs with the lip)."""
    return (u0 + u1) / 2, z + 0.0145 - f.sag


def label_sheet(deep):
    """White-on-transparent print of a whole face (Workbench): one code per cell - column
    number + level letter, A at the bottom - with a small code block, and the pod number."""
    f = FACES[2] if deep else FACES[0]
    rng = random.Random(11)
    texts, quads = [], []
    for i, k, u0, u1, z, h in f.cells():
        uc, vc = label_spot(f, u0, u1, z)
        texts.append((f'{i + 1}{"ABCDEFGH"[k]}', (uc - 0.015, vc), 0.025))
        n, s = 6, 0.018 / 6
        for a in range(n):
            for b in range(n):
                if a == 0 or b == 0 or rng.random() < 0.5:
                    x0, y0 = uc + 0.011 + a * s, vc - 0.009 + b * s
                    quads.append([(x0, y0), (x0 + s, y0), (x0 + s, y0 + s), (x0, y0 + s)])
    if deep:
        texts.append((POD_NUMBER, (0.0, NUMBER_V), 0.036))
    # one render per face for all its labels; packed into the .blend (the bake needs it, no file stays)
    return K.render_layout_sheet(texts, (-SHEET_U / 2, SHEET_U / 2, SHEET_V0, SHEET_V1), 1100, font_path=FONT,
                                 quads=quads)


# =============================================================================
# geometry helpers
# =============================================================================

def poly(p, pts, mat, hint):
    """A face through pts, wound so that its normal points along `hint`."""
    pts = [V(q) for q in pts]
    n = V((0, 0, 0))
    for i, a in enumerate(pts):
        b = pts[(i + 1) % len(pts)]
        n += V(((a.y - b.y) * (a.z + b.z), (a.z - b.z) * (a.x + b.x), (a.x - b.x) * (a.y + b.y)))
    if n.dot(hint) < 0:
        pts.reverse()
    p.add(pts, [tuple(range(len(pts)))], mat, recalc=False)


def tube(p, r0, r1, mat):
    """Side faces between two rings (no caps), outwards from the ring centre."""
    c = sum((V(q) for q in r0), V((0, 0, 0))) / len(r0)
    n = len(r0)
    for i in range(n):
        j = (i + 1) % n
        poly(p, [r0[i], r0[j], r1[j], r1[i]], mat, (V(r0[i]) + V(r0[j])) / 2 - c)


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def mk(name, fn, weight=1.0, sharp=35.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, 0, 1, 40, sharp)
    WEIGHTS[ob.name] = weight
    return ob


# =============================================================================
# steel frame
# =============================================================================

def slotted_flat(p, a, b, z0, z1, n, slots):
    """One flat of an upright between the plan points a, b: a row of slots pressed into it."""
    a, b, n = V((*a, 0)), V((*b, 0)), V((*n, 0))
    t = (b - a).normalized()
    s = ((b - a).length - SLOT_W) / 2
    a1, b1 = a + t * s, b - t * s
    at = lambda q, z: q + ZUP * z                                           # noqa: E731
    poly(p, [at(a, z0), at(a1, z0), at(a1, z1), at(a, z1)], 'Steel', n)
    poly(p, [at(b1, z0), at(b, z0), at(b, z1), at(b1, z1)], 'Steel', n)
    cur, back = z0, -n * SLOT_D
    for zc in slots:
        lo, hi = zc - SLOT_H / 2, zc + SLOT_H / 2
        poly(p, [at(a1, cur), at(b1, cur), at(b1, lo), at(a1, lo)], 'Steel', n)
        poly(p, [at(a1, lo) + back, at(b1, lo) + back, at(b1, hi) + back, at(a1, hi) + back], 'Steel', n)
        poly(p, [at(a1, lo), at(b1, lo), at(b1, lo) + back, at(a1, lo) + back], 'Steel', ZUP)
        poly(p, [at(a1, hi), at(b1, hi), at(b1, hi) + back, at(a1, hi) + back], 'Steel', -ZUP)
        poly(p, [at(a1, lo), at(a1, hi), at(a1, hi) + back, at(a1, lo) + back], 'Steel', t)
        poly(p, [at(b1, lo), at(b1, hi), at(b1, hi) + back, at(b1, lo) + back], 'Steel', -t)
        cur = hi
    poly(p, [at(a1, cur), at(b1, cur), at(b1, z1), at(a1, z1)], 'Steel', n)


def slot_heights():
    out, z = [], 0.10
    while z < Z_BEAM0 - 0.06:
        out.append(z)
        z += SLOT_PITCH
    return out


def legs(p):
    """Steel shows only below the fabric: four slotted legs up to the top of the lower rail."""
    for sx in (1, -1):
        for sy in (1, -1):
            ring = rrect(LEG, LEG, 0.004, 1, sx * LEGC, sy * LEGC)
            for i, a in enumerate(ring):
                b = ring[(i + 1) % len(ring)]
                d = V((b[0] - a[0], b[1] - a[1]))
                n = (d.y / d.length, -d.x / d.length)
                if n[0] * sx > 0.99 or n[1] * sy > 0.99:                    # the two outer flats
                    slotted_flat(p, a, b, Z_FOOT, Z_BEAM1, n, slot_heights())
                else:
                    poly(p, [(*a, Z_FOOT), (*b, Z_FOOT), (*b, Z_BEAM1), (*a, Z_BEAM1)], 'Steel', V((*n, 0)))


def feet(p):
    for sx in (1, -1):
        for sy in (1, -1):
            ring = rrect(0.046, 0.046, 0.006, 1, sx * (LEGC - 0.003), sy * (LEGC - 0.003))
            lo = [V((*q, 0.0)) for q in ring]
            hi = [V((*q, Z_FOOT)) for q in ring]
            tube(p, lo, hi, 'Rubber')
            poly(p, hi, 'Rubber', ZUP)


def beams(p):
    """The lower rail (60 mm, underside at 0.42 m) and the tray the AGV lifts."""
    z0, z1 = Z_BEAM0, Z_BEAM1
    sec = rrect(LEG, z1 - z0, 0.004, 1)
    for s in (1, -1):
        tube(p, [V((-INNER, s * LEGC + a, (z0 + z1) / 2 + b)) for a, b in sec],
             [V((INNER, s * LEGC + a, (z0 + z1) / 2 + b)) for a, b in sec], 'Steel')
        tube(p, [V((s * LEGC + a, -INNER, (z0 + z1) / 2 + b)) for a, b in sec],
             [V((s * LEGC + a, INNER, (z0 + z1) / 2 + b)) for a, b in sec], 'Steel')
    i = INNER
    poly(p, [(-i, -i, Z_BEAM0), (i, -i, Z_BEAM0), (i, i, Z_BEAM0), (-i, i, Z_BEAM0)], 'Steel', -ZUP)


def gussets(p, size=0.07, t=0.002):
    """A small plate in the corner of every leg and rail (outside the AGV's path)."""
    for sx in (1, -1):
        for sy in (1, -1):
            for along_x in (True, False):
                def pt(a, c, z):                                            # a along the rail, c across it
                    return V((a, c, z)) if along_x else V((c, a, z))
                sa, sc = (sx, sy) if along_x else (sy, sx)

                def tri(c):
                    return [pt(sa * INNER, c, Z_BEAM0), pt(sa * (INNER - size), c, Z_BEAM0),
                            pt(sa * INNER, c, Z_BEAM0 - size)]
                c0, c1 = sc * (LEGC - t), sc * (LEGC + t)
                out = pt(0, sc, 0)
                poly(p, tri(c1), 'Steel', out)
                poly(p, tri(c0), 'Steel', -out)
                poly(p, [tri(c0)[1], tri(c1)[1], tri(c1)[2], tri(c0)[2]], 'Steel', pt(-sa, 0, -1))


def corners(p):
    """The fabric round the corner posts and the top rail: no steel shows above the lower rail."""
    for sx in (1, -1):
        for sy in (1, -1):
            ring = rrect(LEG, LEG, 0.012, 2, sx * LEGC, sy * LEGC)
            tube(p, [V((*q, Z_BEAM1)) for q in ring], [V((*q, Z_TOP)) for q in ring], 'Fabric')
            poly(p, [(*q, Z_TOP) for q in ring], 'Fabric', ZUP)
    z0, z1 = Z_FAB1, Z_TOP
    sec = rrect(LEG, z1 - z0, 0.009, 1)
    for s in (1, -1):
        tube(p, [V((-INNER, s * LEGC + a, (z0 + z1) / 2 + b)) for a, b in sec],
             [V((INNER, s * LEGC + a, (z0 + z1) / 2 + b)) for a, b in sec], 'Fabric')
        tube(p, [V((s * LEGC + a, -INNER, (z0 + z1) / 2 + b)) for a, b in sec],
             [V((s * LEGC + a, INNER, (z0 + z1) / 2 + b)) for a, b in sec], 'Fabric')


# =============================================================================
# fabric body
# =============================================================================

def shelf(p, f, bounds, z, depth, sag, bow, cap=False, spans=2):
    """A row of cell floors: the front lip and the fabric running back from it.  With sag the
    lip of every cell hangs and bows out between its ends.  cap: the band under the top frame."""
    lo, hi, blo, bhi = (z - 0.045, z, z - 0.045, z) if cap else (z - 0.006, z + LIP, z - 0.006, z + 0.004)
    for u0, u1 in zip(bounds[:-1], bounds[1:]):
        n = spans if sag else 1
        us = [u0 + (u1 - u0) * i / n for i in range(n + 1)]
        drop = {u: sag * 4 * (i / n) * (1 - i / n) for i, u in enumerate(us)}
        out = {u: bow * 4 * (i / n) * (1 - i / n) for i, u in enumerate(us)}
        for a, b in zip(us[:-1], us[1:]):
            T = lambda u: f.P(u, hi - drop[u], -out[u])                      # noqa: E731
            B = lambda u: f.P(u, lo - drop[u], -out[u])                      # noqa: E731
            KT = lambda u: f.P(u, bhi - drop[u] / 2, depth + 0.002)          # noqa: E731
            KB = lambda u: f.P(u, blo - drop[u] / 2, depth + 0.002)          # noqa: E731
            poly(p, [B(a), B(b), T(b), T(a)], 'Fabric', f.n)
            if not cap:                                                     # the top band has no top: the roof is lower
                poly(p, [T(a), T(b), KT(b), KT(a)], 'Fabric', ZUP)
            poly(p, [B(a), B(b), KB(b), KB(a)], 'Fabric', -ZUP)


def divider(p, f, uc, depth, half=0.008):
    """Fabric wall between two columns: a narrow front, both sides running to the back."""
    v0, v1, w = Z_FAB0, Z_WALL, 0.002
    poly(p, [f.P(uc - half, v0, w), f.P(uc + half, v0, w), f.P(uc + half, v1, w), f.P(uc - half, v1, w)],
         'Fabric', f.n)
    for s in (-1, 1):
        poly(p, [f.P(uc + s * half, v0, w), f.P(uc, v0, depth), f.P(uc, v1, depth), f.P(uc + s * half, v1, w)],
             'Fabric', f.r * s)


def face_shell(p, f, depth, sag=True):
    """The cell grid of one face: back wall, row floors, column walls, end walls and, on a
    deep face, the two strips beside the cells (a seam groove down the middle)."""
    U = f.cols[-1]
    poly(p, [f.P(-U, Z_FAB0, depth), f.P(U, Z_FAB0, depth), f.P(U, Z_WALL, depth), f.P(-U, Z_WALL, depth)],
         'Fabric', f.n)
    z = Z_FAB0
    for h in f.rows:
        shelf(p, f, f.cols if sag else (-U, U), z, depth, f.sag if sag else 0.0, f.bow if sag else 0.0,
              spans=f.spans)
        z += h
    shelf(p, f, (-U, U), Z_FAB1, depth, 0.0, 0.0, cap=True)
    for uc in f.cols[1:-1]:
        divider(p, f, uc, depth)
    for s in (-1, 1):
        e = s * (U if f.deep else U - 0.002)                                # clear of the post's inner face
        poly(p, [f.P(e, Z_FAB0, 0), f.P(e, Z_FAB0, depth), f.P(e, Z_WALL, depth), f.P(e, Z_WALL, 0)],
             'Fabric', f.r * -s)
        if f.deep:
            um, g = (U + INNER) / 2, (0.007 if sag else 0.0)
            v0, v1 = Z_FAB0, Z_WALL
            poly(p, [f.P(s * U, v0), f.P(s * um, v0, g), f.P(s * um, v1, g), f.P(s * U, v1)], 'Fabric', f.n)
            poly(p, [f.P(s * um, v0, g), f.P(s * INNER, v0), f.P(s * INNER, v1), f.P(s * um, v1, g)], 'Fabric', f.n)


def top_panel(p, detail=True):
    """The fabric top, 50 mm below the rail: a ridge over every cell wall, each panel sagging."""
    e, z = INNER, Z_ROOF
    if not detail:
        poly(p, [(-e, -e, z), (e, -e, z), (e, e, z), (-e, e, z)], 'Fabric', ZUP)
        return
    xs = (-e, -0.28, 0.0, 0.28, e)
    ys = (-e, -(FACE - D_FINE), 0.0, FACE - D_FINE, e)
    for x0, x1 in zip(xs[:-1], xs[1:]):
        for y0, y1 in zip(ys[:-1], ys[1:]):
            c = [V((x0, y0, z)), V((x1, y0, z)), V((x1, y1, z)), V((x0, y1, z))]
            mid = V(((x0 + x1) / 2, (y0 + y1) / 2, z - min(0.022, 0.08 * min(x1 - x0, y1 - y0))))
            for i in range(4):
                poly(p, [c[i], c[(i + 1) % 4], mid], 'Fabric', ZUP)
    half, up = 0.012, 0.015
    for x in xs[1:-1]:
        for s in (-1, 1):
            poly(p, [(x + s * half, -e, z), (x + s * half, e, z), (x, e, z + up), (x, -e, z + up)], 'Fabric',
                 V((s, 0, 1)))
    for y in ys[1:-1]:
        for s in (-1, 1):
            poly(p, [(-e, y + s * half, z), (e, y + s * half, z), (e, y, z + up), (-e, y, z + up)], 'Fabric',
                 V((0, s, 1)))
    for s in (-1, 1):                                                       # skirt up to the rail
        poly(p, [(s * e, -e, z), (s * e, e, z), (s * e, e, Z_FAB1), (s * e, -e, Z_FAB1)], 'Fabric', V((-s, 0, 0)))
        poly(p, [(-e, s * e, z), (e, s * e, z), (e, s * e, Z_FAB1), (-e, s * e, Z_FAB1)], 'Fabric', V((0, -s, 0)))


def fabric_body(p):
    for f in FACES:
        face_shell(p, f, f.depth)
    top_panel(p)


def strap_heights(z, h):
    span = h - LIP
    return [z + LIP + span * k for k in ((0.34, 0.70) if h > 0.22 else (0.52,))]


def straps(p):
    """One elastic band per strap height and cell: it ends at the cell walls, hangs 10 mm and
    bows out.  Small tabs of the same webbing on the side strips of the deep faces."""
    for f in FACES:
        for i, k, u0, u1, z, h in f.cells():
            a, b = u0 + 0.010, u1 - 0.010
            us = [a + (b - a) * t for t in (0.0, 1 / 3, 2 / 3, 1.0)]
            ws = (0.0005, -0.004 - f.bow, -0.004 - f.bow, 0.0005)
            dz = (0.0, -0.010, -0.010, 0.0)
            for vc in strap_heights(z, h):
                for j in range(3):
                    poly(p, [f.P(us[j], vc - 0.010 + dz[j], ws[j]), f.P(us[j + 1], vc - 0.010 + dz[j + 1], ws[j + 1]),
                             f.P(us[j + 1], vc + 0.010 + dz[j + 1], ws[j + 1]), f.P(us[j], vc + 0.010 + dz[j], ws[j])],
                         'Strap', f.n)
        if f.deep:
            z = Z_FAB0
            for h in f.rows:
                for s in (-1, 1):
                    plate(p, f, s * (f.cols[-1] + 0.026), z + LIP + 0.5 * (h - LIP), 0.034, 0.022, -0.003, 0.002,
                          'Strap', chamfer=0.003)
                z += h


def plate(p, f, uc, vc, su, sv, w_front, w_back, mat, chamfer=0.0015):
    """A plate standing proud of the face: front and four chamfered sides."""
    a, b = su / 2, sv / 2
    back = [f.P(uc + x * a, vc + y * b, w_back) for x, y in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    front = [f.P(uc + x * (a - chamfer), vc + y * (b - chamfer), w_front) for x, y in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    poly(p, front, mat, f.n)
    for i, side in enumerate((-ZUP, f.r, ZUP, -f.r)):
        j = (i + 1) % 4
        poly(p, [back[i], back[j], front[j], front[i]], mat, side)


def labels(p):
    for f in FACES:
        for i, k, u0, u1, z, h in f.cells():
            uc, vc = label_spot(f, u0, u1, z)
            plate(p, f, uc, vc, 0.078, 0.028, -(f.bow + 0.0035), 0.003, 'Label')
        if f.deep:                                                          # pod number on the top band
            plate(p, f, 0.0, NUMBER_V, 0.17, 0.034, -0.004, 0.001, 'NumberPlate')


# =============================================================================
# goods in the cells (low relief: fronts, tops and sides only)
# =============================================================================

def g_box(p, f, uc, a, zb, zt, wf, depth, yaw, mat):
    wb = depth + 0.01
    wf = max(wf, 0.055 + a * abs(sin(yaw)))
    cw = (wf + wb) / 2

    def pt(du, dw, v):
        return f.P(uc + du * cos(yaw) - dw * sin(yaw), v, cw + du * sin(yaw) + dw * cos(yaw))
    d = (wb - wf) / 2
    fl, fr, bl, br = (-a, -d), (a, -d), (-a, d), (a, d)
    poly(p, [pt(*fl, zb), pt(*fr, zb), pt(*fr, zt), pt(*fl, zt)], mat, f.n)
    poly(p, [pt(*fl, zt), pt(*fr, zt), pt(*br, zt), pt(*bl, zt)], mat, ZUP)
    poly(p, [pt(*fl, zb), pt(*bl, zb), pt(*bl, zt), pt(*fl, zt)], mat, -f.r)
    poly(p, [pt(*fr, zb), pt(*br, zb), pt(*br, zt), pt(*fr, zt)], mat, f.r)


def g_bag(p, f, ua, ub, zb, zt, wf, mat):
    """A filled polybag: a pillow, its top pinched and leaning back."""
    wb = wf + 0.04
    um, vm, pinch = (ua + ub) / 2, (zb + zt) / 2, (ub - ua) * 0.13
    g = [[f.P(ua, zb, wb), f.P(um, zb, wb - 0.012), f.P(ub, zb, wb)],
         [f.P(ua - 0.004, vm, wb - 0.006), f.P(um, vm - 0.01, wf), f.P(ub + 0.004, vm, wb - 0.006)],
         [f.P(ua + pinch, zt, wb + 0.012), f.P(um, zt, wb + 0.006), f.P(ub - pinch, zt, wb + 0.012)]]
    for j in (0, 1):
        for i in (0, 1):
            poly(p, [g[j][i], g[j][i + 1], g[j + 1][i + 1], g[j + 1][i]], mat, f.n)


def g_bottle(p, f, uc, r, zb, h, wc, mat, cap):
    """The front half of a bottle: body, shoulder and cap."""
    angs = (0.0, pi / 3, 2 * pi / 3, pi)
    rings = [[f.P(uc + rr * cos(a), zb + v, wc - rr * sin(a)) for a in angs]
             for v, rr in ((0.0, r), (0.66 * h, r), (0.83 * h, 0.42 * r), (h, 0.42 * r))]
    for k in range(3):
        axis = f.P(uc, 0.0, wc) + ZUP * (rings[k][0].z + rings[k + 1][0].z) / 2
        for i in range(3):
            q = [rings[k][i], rings[k][i + 1], rings[k + 1][i + 1], rings[k + 1][i]]
            poly(p, q, cap if k == 2 else mat, sum(q, V((0, 0, 0))) / 4 - axis)
    poly(p, rings[3], cap, ZUP)


def fill_cell(p, f, u0, u1, z, h, rng):
    """Goods standing side by side over 60-80 % of the cell's width and 50-70 % of its height."""
    cw = u1 - u0
    W, H = cw * rng.uniform(0.60, 0.80), h * rng.uniform(0.50, 0.70)
    zb, depth, gap = z + 0.006, f.depth, 0.004
    cur = (u0 + u1) / 2 - W / 2 + rng.uniform(-0.012, 0.012)
    front = lambda: rng.uniform(0.058, 0.08 if not f.deep else 0.11)        # noqa: E731
    n = rng.choice((2, 2, 3)) if f.deep else rng.choice((1, 2, 2))
    cuts = [rng.uniform(0.8, 1.25) for _ in range(n)]
    for share in cuts:
        w = W * share / sum(cuts)
        hh = H * rng.uniform(0.72, 1.0)
        kind = rng.choices(('box', 'bag', 'bottle', 'packs'), (5, 2, 1.3, 1.7))[0]
        if kind == 'bag' and w > 0.2:
            kind = 'box'
        if kind == 'box':
            g_box(p, f, cur + w / 2, (w - gap) / 2, zb, zb + hh, front(), depth, rng.uniform(-0.06, 0.06),
                  pick(rng, BOX_MATS))
        elif kind == 'bag':
            g_bag(p, f, cur + gap / 2, cur + w - gap / 2, zb, zb + hh, front(), pick(rng, BAG_MATS))
        elif kind == 'bottle':
            k = max(1, min(3, int(w / 0.075)))
            r = min(0.042, (w - gap) / (2 * k) - 0.002)
            mat, cap, wf = pick(rng, BOTTLE_MATS), pick(rng, CAP_MATS), front()
            for j in range(k):
                g_bottle(p, f, cur + (w / k) * (j + 0.5), r, zb, max(hh, 2.6 * r), wf + r + rng.uniform(0, 0.01),
                         mat, cap)
        else:                                                               # upright packs
            k = max(2, min(4, int(w / 0.04)))
            mat, wf, t = pick(rng, BOX_MATS[2:]), front(), (w - gap) / k
            for j in range(k):
                g_box(p, f, cur + gap / 2 + t * (j + 0.5), t / 2 - 0.0015, zb, zb + hh * rng.uniform(0.92, 1.0),
                      wf + rng.uniform(0.0, 0.01), depth, 0.0, mat)
        cur += w


def plan_goods():
    """Which cells hold goods: per face, the sparse share first, then up to the full share.  On
    a deep face every level gets goods before any second cell does (no empty level when full)."""
    rng = random.Random(7)
    sparse, extra = [], []
    for f in FACES:
        cells = list(f.cells())
        rng.shuffle(cells)
        if f.deep:
            first = {}
            for c in cells:
                first.setdefault(c[1], c)
            head = list(first.values())
            cells = head + [c for c in cells if c not in head]
        a, b = round(len(cells) * FILL[0]), round(len(cells) * FILL[1])
        sparse += [(f, c, rng.randrange(1 << 30)) for c in cells[:a]]
        extra += [(f, c, rng.randrange(1 << 30)) for c in cells[a:b]]
    return sparse, extra


def goods_part(name, cells):
    def fn(p):
        for f, (i, k, u0, u1, z, h), seed in cells:
            fill_cell(p, f, u0, u1, z, h, random.Random(seed))
    return mk(name, fn, 1.0)


# =============================================================================
# proxies (LOD1, LOD2) and the two pieces
# =============================================================================

def proxy_lod1(p):
    """The cell grid as 50 mm recesses (all goods lie behind them and bake onto the back)."""
    for sx in (1, -1):
        for sy in (1, -1):
            bx(p, sx * INNER, sx * HALF, sy * INNER, sy * HALF, 0.0, Z_TOP, 'Steel')
    for z0, z1 in ((Z_BEAM0, Z_BEAM1), (Z_FAB1, Z_TOP)):
        for s in (1, -1):
            bx(p, -INNER, INNER, s * INNER, s * HALF, z0, z1, 'Steel')
            bx(p, s * INNER, s * HALF, -INNER, INNER, z0, z1, 'Steel')
    i = INNER
    poly(p, [(-i, -i, Z_BEAM0), (i, -i, Z_BEAM0), (i, i, Z_BEAM0), (-i, i, Z_BEAM0)], 'Steel', -ZUP)
    for f in FACES:
        face_shell(p, f, D_PROXY, sag=False)
    top_panel(p, detail=False)


def proxy_lod2(p):
    """A box as wide as the frame (the 15 mm step of the faces does not show this far away)."""
    bx(p, -HALF, HALF, -HALF, HALF, Z_BEAM0, Z_TOP, 'Steel')


def proxy_lod2_legs(p):
    """The legs below the box: a part of their own, so that a higher texel weight keeps their
    40 mm faces a few texels wide (narrower islands than a texel are never baked: black)."""
    for sx in (1, -1):
        for sy in (1, -1):
            bx(p, sx * INNER, sx * HALF, sy * INNER, sy * HALF, 0.0, Z_BEAM0, 'Steel')


class Pod:
    """One kit piece: its LOD0 sources (shared with the other piece) and its own proxies."""

    def __init__(self, name, sources):
        self.name, self.sources = name, sources
        self.levels = [[mk(f'{name}_P1', proxy_lod1, 0.35)],
                       [mk(f'{name}_P2', proxy_lod2, 0.18), mk(f'{name}_P2L', proxy_lod2_legs, 0.7)]]
        self.proxies = [o for lv in self.levels for o in lv]
        self.lod0 = None

    def tris(self):
        return [sum(K.tri_count(o) for o in self.sources)] + [sum(K.tri_count(o) for o in lv) for lv in self.levels]


def build_kit():
    build_materials()
    structure = [mk('Pod_Legs', legs, 1.0, sharp=50.0), mk('Pod_Feet', feet, 0.6, sharp=50.0),
                 mk('Pod_Beams', beams, 0.8, sharp=50.0), mk('Pod_Gussets', gussets, 0.8),
                 mk('Pod_Corners', corners, 0.8, sharp=50.0), mk('Pod_Fabric', fabric_body, 0.9),
                 mk('Pod_Straps', straps, 1.2), mk('Pod_Labels', labels, 4.0)]
    sparse, extra = plan_goods()
    a, b = goods_part('Pod_Goods_A', sparse), goods_part('Pod_Goods_B', extra)
    return Pod('ShelfPod', structure + [a, b]), Pod('ShelfPod_Sparse', structure + [a]), (len(sparse), len(extra))


def report(pods, filled):
    """Sizes, socket, the AGV's clearance and triangles per LOD against specs/ShelfPod.json; False if anything
    is off."""
    pod = pods[0]
    co = {o.name: np.array([tuple(v.co) for v in o.data.vertices]) for o in pod.sources}
    leg = co['Pod_Legs']
    one = leg[(leg[:, 0] > 0) & (leg[:, 1] > 0)]
    gap = 2 * np.abs(leg[:, 0]).min()
    under = co['Pod_Beams'][:, 2].min()
    agv_top = L.value('AGV', 'highest_point')
    lift = L.value('AGV', 'turntable_top') + L.value('AGV', 'lift_stroke')
    cells = sum(len(list(f.cells())) for f in FACES)
    info = [f'upright section {np.ptp(one[:, 0]) * 1000:.0f} x {np.ptp(one[:, 1]) * 1000:.0f} mm, lower rail '
            f'{1000 * (Z_BEAM1 - Z_BEAM0):.0f} mm; the AGV (specs/AGV.json) is {agv_top:.3f} m high and lifts its '
            f'LoadSocket to {lift:.3f} m',
            f'cells {cells}: fine faces 2 x {len(FINE_COLS) - 1} x {len(FINE_ROWS)}, deep faces 2 x '
            f'{len(DEEP_COLS) - 1} x {len(DEEP_ROWS)}; filled {filled[0] + filled[1]} '
            f'({100 * (filled[0] + filled[1]) / cells:.0f} %) in ShelfPod, {filled[0]} '
            f'({100 * filled[0] / cells:.0f} %) in ShelfPod_Sparse',
            'LOD0 parts: ' + ', '.join(f'{o.name[4:]} {K.tri_count(o)}' for o in pod.sources)]
    # one renderer per LOD: every level is joined into one mesh at export
    pieces = {pd.name: [(pd.sources, 1)] + [(lv, 1) for lv in pd.levels] for pd in pods}
    return L.check(PREFIX, pieces, SOCKETS,
                   {'upright_section': float(np.ptp(one[:, 0])), 'clear_gap': float(gap),
                    'frame_underside': float(under), 'agv_clearance': float(under - agv_top)}, info=info)


# =============================================================================
# --look: one contact sheet of the LOD0 source materials (simulean_look)
# =============================================================================

def dup(ob, coll=None):
    c = ob.copy()
    c.data = ob.data.copy()
    (coll or bpy.context.scene.collection).objects.link(c)
    return c


def look(pods, out_dir, quick):
    """The kit's contact sheet with the AGV under the pod as the reference, plus a fine face at picking distance,
    the underside, a deep face and ShelfPod_Sparse."""
    full, sparse = pods
    extra = K.collection('LookExtras')
    sp = [dup(o, extra) for o in sparse.sources]
    for o in sp:
        o.location.x += 1.9
    agv = (L.value('AGV', 'width'), L.value('AGV', 'length'), L.value('AGV', 'turntable_top'))
    L.contact_sheet(PREFIX, full.sources, out_dir, reference=dict(size=agv, center=(0, 0, 0), color=(0.80, 0.22, 0.02)),
                    lods=[full.levels[0], full.levels[1]], quick=quick, extras=[
                        dict(name='picking distance', loc=(0.12, -FACE - 1.5, 1.6), target=(0.0, -FACE, 1.28), lens=30),
                        dict(name='underside', loc=(1.5, -2.1, 0.13), target=(0, 0, 0.36), lens=28),
                        dict(name='deep face', loc=(FACE + 1.5, 0.1, 1.5), target=(FACE, 0.0, 1.3), lens=24),
                        dict(name='ShelfPod_Sparse', loc=(1.9 + 2.5, -3.5, 2.5), target=(1.9, 0, 1.08), lens=50,
                             objs=sp)])


# =============================================================================
# bake and export
# =============================================================================

def gpu_or_cpu(fn, *args, **kw):
    """Run a bake step; if the GPU faults, switch the scene to the CPU and run it again."""
    try:
        return fn(*args, **kw)
    except RuntimeError as ex:
        print(f'[shelfpod] GPU bake failed ({str(ex).splitlines()[0]}); retrying on the CPU')
        from rail_shuttle import use_cpu
        use_cpu(bpy.context.scene)
        return fn(*args, **kw)


def bake(pods, out_dir, bake_size, save_size):
    """One atlas for the LOD0 parts and the proxies of both pieces; the proxies' texels come from LOD0.
    ShelfPod_Sparse is baked as ShelfPod without Goods_B: its LOD0 reuses the same islands (the
    occlusion of an emptied cell keeps the faint shadow of the goods that stood there)."""
    full, sparse = pods
    scene = bpy.context.scene
    parts = full.sources
    proxies = full.proxies + sparse.proxies
    K.atlas_unwrap(parts + proxies, margin=GAP, weights=WEIGHTS)
    scene.world = scene.world or bpy.data.worlds.new('BakeWorld')
    scene.world.light_settings.distance = 0.25
    for p in proxies:
        p.hide_render = True
    margin = max(2, int(GAP * bake_size / 2))
    paths = gpu_or_cpu(K.bake_texture_set, parts, out_dir, PREFIX, bake_size, save_size, margin=margin,
                       atlas=parts + proxies)
    for p in proxies:
        p.hide_render = False
    maps = [(paths['albedo'], 'rgb', (0.025, 0.023, 0.022, 1.0)), (paths['metallic'], 'rgba', (0, 0, 0, 0.25)),
            (paths['normal'], 'normal', (0.5, 0.5, 1.0, 1)), (paths['occlusion'], 'rgb', (0.45, 0.45, 0.45, 1))]
    pm = max(1, int(GAP * save_size / 2))
    # LOD1: the cage starts in front of the straps and labels; LOD2: in front of the uprights
    for lvl, reach, cage in ((0, D_DEEP + 0.03, D_PROXY + 0.015), (1, D_DEEP + 0.05, 0.03)):
        jobs = [(o, pd.sources, reach) for pd in pods for o in pd.levels[lvl]]
        gpu_or_cpu(K.transfer_to_proxies, jobs, maps, margin=pm, extrusion=cage)
    K.fill_map_files([m[0] for m in maps], parts + proxies)        # the gutters, once every island is baked
    mat = K.make_runtime_material(PREFIX, paths)
    K.assign_single_material(parts + proxies, mat)
    return paths


def export(pods, out_dir, build_dir):
    full, sparse = pods
    copies = [dup(o) for o in sparse.sources]                               # after the bake: the same UVs
    pieces = []
    for pd, src in ((full, full.sources), (sparse, copies)):
        pc = KM.Piece(pd.name, 'fixed', {None: src}, levels=3, sockets=dict(SOCKETS))
        meshes = [K.join(src, f'{pd.name}_LOD0')]
        for i, lv in enumerate(pd.levels, 1):
            meshes.append(K.join(lv, f'{pd.name}_LOD{i}'))
        pc.meshes[None] = meshes
        pieces.append(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        root = KM.rig(pc)
        K.export_fbx(root, os.path.join(out_dir, f'{pc.name}.fbx'))
        for o in root.children_recursive:
            if o.type == 'EMPTY':
                o.name = f'{o.name}_{pc.name}'
    os.makedirs(build_dir, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build_dir, f'{PREFIX}.blend'))


# =============================================================================
# main
# =============================================================================

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    args = L.parse(L.add_args(ap))
    if args.baked:
        L.baked_main(PREFIX, args.out, BUILD_DIR, quick=args.quick)
        return
    if args.quick:
        args.bake, args.save = 1024, 1024
    out = args.out
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    full, sparse, filled = build_kit()
    pods = (full, sparse)
    ok = report(pods, filled)
    if args.look:
        if not args.no_render:
            look(pods, out, args.quick)
        print(f'[shelfpod] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    out_dir = out or OUT_DIR
    os.makedirs(out_dir, exist_ok=True)
    bake(pods, out_dir, args.bake, args.save)
    export(pods, out_dir, out or BUILD_DIR)
    print(f'[shelfpod] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
