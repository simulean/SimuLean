"""
SimuLean kit: the steel of a flat double-bottom block at each stage of its construction -- cut plate, stiffened
panel, web panel, the parts (shell, floors, girder, tank top), the three sub-blocks and the finished block, plus the
material kits that meet them at the assembly stations.  Every piece uses one set of frames (specs/ShipStages.json), so a
part has its floors, longitudinals and manholes where the block has them.  For the items of a block-shop model: an item prefab picks one
of them by a label (ParametricBlockLook.kindLabel / LookByLabel) and scales it to the item's length x depth x breadth.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/ship_stages.py -- [--quick] [--bake 2048] [--save 2048]
                                                                           [--cpu] [--look] [--baked] [--out DIR] [--only A,B]

Outputs (a kit: one FBX per piece, one shared texture set / material ShipStages.mat)
    Assets/SimuLean.Packs/Shipbuilding/Art/Models/ShipStages/<Piece>.fbx, ShipStages_*.png; Tools/Blender/build/ShipStages.blend

| piece              | what (L x B x H, m)                                                                     |
|--------------------|-----------------------------------------------------------------------------------------|
| CutPlate           | a cut plate 7.2 x 2.0, 16 mm, with marking lines and a part-number box                  |
| Panel_Plain        | 3 plates butt-welded (7.2 x 6.0), the stiffeners only marked                            |
| Panel_Stiffened    | the panel with its 8 bulb-flat longitudinals 0.30, every 0.75 m                         |
| Panel_WebPlain     | a plate floor 12.0 x 1.77 lying flat: cut-outs for the longitudinals, lightening holes  |
| Panel_Web          | the same floor with its flat-bar stiffeners standing, clear of the holes                |
| Part_Shell         | 2 stiffened panels (14.4 x 6.0) with the open frames near the butts                     |
| Part_Floors        | 2 floors standing at their distance in the block (12.0 x 3.6), tied, with braces        |
| Part_Girder        | the centre girder standing on timbers (14.4) with docking brackets on both sides        |
| Part_TankTop       | 2 tank-top panels (14.4 x 6.0), built upside down: stiffeners up, 2 manholes            |
| SB_Bottom          | bottom-shell sub-block 14.4 x 12.0 (2 shell parts), 4 lugs                              |
| SB_Structure       | 4 floors + the centre girder, 14.4 x 12.0 x 1.77, braces and 4 lugs                     |
| SB_TankTop         | tank-top sub-block 14.4 x 12.0 (2 tank-top parts), 4 lugs                               |
| Block_DoubleBottom_Bare | the welded block 14.4 x 12.0 x 1.8: sides closed, butts open, 4 lugs, no outfitting     |
| Block_DoubleBottom | the same block outfitted: manhole covers, pipe runs, air / sounding pipes               |
| Kit_Brackets       | a steel stillage 2.4 x 1.2 with brackets, collars and lugs (assembly kits)              |
| Kit_Pipes          | a pipe rack 6.0 x 1.4 with flanged pipe spools and supports (outfitting kits)           |

Frame (kit rules, simulean_modular): authored +X = Unity +X (the length), authored +Y = Unity +Z (the breadth), authored
+Z = Unity +Y.  Each root is on the floor at the centre of the footprint (a ParametricBlockLook item: length along X,
breadth along Z, base on the pivot).  Generic design, no marks.  Nodes: LoadSocket on top of each piece; `Lug_1..4` on the
pieces a crane lifts (LIFT): where its slings hold them, a lug's hole or the steel a clamp grips.
"""

import os
import sys
import argparse
import time
from math import pi, sin, cos

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
from mathutils import Euler, Matrix, Vector  # noqa: E402
from simulean_library import library_dir    # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as LK                  # noqa: E402
from simulean_kit import Part, finish       # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('ShipStages')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'ShipStages'

# one set of frames for every stage (Tools/Blender/specs/ShipStages.json): what is built in a part is where the block has it
_v = lambda key: LK.value(PREFIX, key)                                       # noqa: E731
L, B, H = _v('block_length'), _v('block_breadth'), _v('block_height')
PANEL_L, PLATE_W = _v('plate_length'), _v('plate_width')
FLOOR_PITCH = _v('floor_pitch')
FLOORS = tuple(FLOOR_PITCH * k for k in (-1.5, -0.5, 0.5, 1.5))              # plate floors
FRAMES = (-2.5 * FLOOR_PITCH, 2.5 * FLOOR_PITCH)                             # open frames near the butts
LONG_S, LONG_H, TOP_H = _v('longitudinal_spacing'), _v('bottom_longitudinal'), _v('top_longitudinal')
T_SHELL, T_TOP = 0.016, 0.013
WEB_H = H - T_SHELL - T_TOP

MATS = {}
SHELL = (0.33, 0.12, 0.07)          # red-brown shop primer (shell and tank top plates)
INNER = (0.24, 0.25, 0.24)          # grey shop primer (internal structure)


def build_materials():
    MATS.update({
        'Shell': M.paint('Shell', SHELL, rough=0.62, wear=0.45, dirt=0.8),
        'Inner': M.paint('Inner', INNER, rough=0.6, wear=0.5, dirt=0.8),
        'Weld': M.dark_steel('Weld', color=(0.07, 0.065, 0.06), rough=0.55, metal=0.6),
        'Edge': M.dark_steel('Edge', color=(0.34, 0.33, 0.33), rough=0.3, metal=0.95),
        'Chalk': M.paint('Chalk', (0.80, 0.80, 0.74), rough=0.85, wear=0.1, dirt=0.2),
        'Mark': M.paint('Mark', (0.85, 0.62, 0.04), rough=0.6, wear=0.3, dirt=0.3),
        'Wood': M.wood('Wood', color=(0.36, 0.25, 0.14), grain='x', dirt=1.4),
        'Galv': M.galvanised('Galv'),
        'Pipe': M.paint('Pipe', (0.10, 0.24, 0.14), rough=0.5, wear=0.3, dirt=0.5),
        'Frame': M.paint('Frame', (0.05, 0.15, 0.32), rough=0.5, wear=0.6, dirt=0.6),
    })


# =============================================================================
# geometry helpers (authored frame: x = length, y = breadth, z = up)
# =============================================================================

def plate(p, cx, cy, z, lx, ly, t, mat='Shell'):
    """A plate lx by ly, t thick, its underside at z."""
    p.box((cx, cy, z + t / 2), (lx, ly, t), mat)


def quad_x(p, x0, x1, y, z, w=0.03, mat='Weld'):
    """A weld seam along x: one face just above the plate (a box would cost six thin islands of the atlas)."""
    p.add([Vector((x0, y - w / 2, z)), Vector((x1, y - w / 2, z)), Vector((x1, y + w / 2, z)), Vector((x0, y + w / 2, z))],
          [(0, 1, 2, 3)], mat, recalc=False)


def quad_y(p, y0, y1, x, z, w=0.03, mat='Weld'):
    p.add([Vector((x - w / 2, y0, z)), Vector((x + w / 2, y0, z)), Vector((x + w / 2, y1, z)), Vector((x - w / 2, y1, z))],
          [(0, 1, 2, 3)], mat, recalc=False)


def bulb_flat_x(p, x0, x1, y, z, h=LONG_H, t=0.012, mat='Shell', up=1):
    """A bulb flat standing on a plate (up=+1) or hanging under it (up=-1), along x: one closed profile."""
    prof = [(-t / 2, 0.0), (t / 2, 0.0), (t / 2, h - 0.05), (t / 2 + 0.032, h - 0.022), (t / 2 + 0.028, h), (-t / 2, h)]
    p.extrude([(y + a, z + up * b) for a, b in prof], 'X', x0, x1, mat)


def long_ys(breadth, centre=0.0):
    """The longitudinals across a breadth: every LONG_S, half a spacing from the edges."""
    n = round(breadth / LONG_S)
    return [centre - breadth / 2 + LONG_S * (k + 0.5) for k in range(n)]


def lug(p, cx, cy, z0, mat='Mark', w=0.30, h=0.18, r=0.15, hole=0.055, th=0.035, n=16):
    """Pad-eye lifting lug in the XZ plane (hole axis Y) standing on z0.
    Returns the hole centre."""
    hc = (cx, z0 + h)                        # hole centre (x, z)
    outer, inner = [], []
    for i in range(n):
        a = pi / 2 + 2 * pi * i / n          # start at the top
        dx, dz = cos(a), sin(a)
        if dz >= 0:
            rad = r
        else:                                # rectangle below the hole centre
            ts = []
            if abs(dx) > 1e-6:
                ts.append((w / 2) / abs(dx))
            ts.append(h / -dz)
            rad = min(ts)
        outer.append((hc[0] + dx * rad, hc[1] + dz * rad))
        inner.append((hc[0] + dx * hole, hc[1] + dz * hole))
    y0, y1 = cy - th / 2, cy + th / 2
    verts = ([Vector((x, y0, z)) for x, z in outer] + [Vector((x, y1, z)) for x, z in outer] +
             [Vector((x, y0, z)) for x, z in inner] + [Vector((x, y1, z)) for x, z in inner])
    O0, O1, I0, I1 = 0, n, 2 * n, 3 * n
    faces = []
    for i in range(n):
        j = (i + 1) % n
        faces += [(O0 + i, O0 + j, I0 + j, I0 + i), (O1 + i, I1 + i, I1 + j, O1 + j),
                  (O0 + i, O1 + i, O1 + j, O0 + j), (I0 + i, I0 + j, I1 + j, I1 + i)]
    p.add(verts, faces, mat)
    # doubler pad under the lug
    p.box((cx, cy, z0 + 0.015), (w + 0.24, 0.40, 0.030), mat)
    return Vector((hc[0], cy, hc[1]))


def oval_section(a, b, n=20):
    return [(a * c[0], b * c[1]) for c in K.circle(1.0, n)]


def holes_cutter(name, centres, axis, a, b, depth=0.2):
    """One object holding elongated cylinders (a x b) through a plate, along `axis` ('y' | 'z')."""
    p = Part(name)
    for c in centres:
        c = Vector(c)
        d = Vector({'y': (0, depth, 0), 'z': (0, 0, depth)}[axis])
        p.sweep([c - d, c + d], oval_section(a / 2, b / 2), 'Weld', side=(1, 0, 0))
    return p.build(MATS)


def cut(ob, centres, axis, a, b):
    if centres:
        K.boolean(ob, holes_cutter(ob.name + '_cut', centres, axis, a, b))
    finish(ob, 0.0, 1, 40, 40)
    return ob


def mk(name, fn, bevel=0.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40)
    return ob


def moved(ob, at=(0, 0, 0), rot=(0, 0, 0)):
    """The object's mesh turned (Euler, about the origin) and moved."""
    ob.data.transform(Matrix.Translation(Vector(at)) @ Euler(rot).to_matrix().to_4x4())
    ob.data.update()
    return ob


def weigh(ob, inside=None, thin=0.07, w=0.25):
    """Few texels for what is hardly seen: thin faces (plate edges, bulbs: long narrow islands and their gaps), undersides
    and, with `inside` (a test on the face centre), the inside of a closed block."""
    me = ob.data
    a = me.attributes.get(K.TEXEL_ATTR) or me.attributes.new(K.TEXEL_ATTR, 'FLOAT', 'FACE')
    for f in me.polygons:
        long = max((me.vertices[f.vertices[i]].co - me.vertices[f.vertices[i - 1]].co).length for i in range(len(f.vertices)))
        if f.area / max(long, 1e-6) < thin or (inside and inside(f.center)):
            a.data[f.index].value = w
        else:
            a.data[f.index].value = 0.4 if f.normal.z < -0.9 else 1.0
    return ob


# =============================================================================
# the structure: every stage and the finished block are made of these
# =============================================================================

def slotted(length, h, low=(), high=(), low_d=0.0, high_d=0.0, w=0.11):
    """Outline (along, up) of an upright plate with a cut-out for each longitudinal: `low` through its bottom edge,
    `high` through its top edge."""
    pts = [(-length / 2, 0.0)]
    for s in sorted(low):
        pts += [(s - w / 2, 0.0), (s - w / 2, low_d - 0.03), (s - w / 4, low_d), (s + w / 4, low_d),
                (s + w / 2, low_d - 0.03), (s + w / 2, 0.0)]
    pts += [(length / 2, 0.0), (length / 2, h)]
    for s in sorted(high, reverse=True):
        pts += [(s + w / 2, h), (s + w / 2, h - high_d + 0.03), (s + w / 4, h - high_d), (s - w / 4, h - high_d),
                (s - w / 2, h - high_d + 0.03), (s - w / 2, h)]
    return pts + [(-length / 2, h)]


FLOOR_HOLES = [s * y for y in (1.125, 2.625, 4.125) for s in (-1, 1)]      # lightening holes, between the stiffeners
FLOOR_STIFFS = [s * y for y in (0.375, 1.875, 3.375, 4.875) for s in (-1, 1)]


def floor_web(name, stiffened=True, t=0.012):
    """A plate floor standing along x, centred: cut-outs for the longitudinals, lightening holes, flat bars standing on
    one side (+y) between the cut-outs."""
    p = Part(name)
    ys = long_ys(B)
    p.extrude(slotted(B, WEB_H, ys, ys, LONG_H + 0.05, TOP_H + 0.05), 'Y', -t / 2, t / 2, 'Inner')
    ob = cut(p.build(MATS), [(x, 0.0, WEB_H / 2) for x in FLOOR_HOLES], 'y', 1.0, 0.6)
    if not stiffened:
        return ob

    def f(q):
        z0, z1 = LONG_H + 0.07, WEB_H - TOP_H - 0.07
        for x in FLOOR_STIFFS:
            q.box((x, t / 2 + 0.06, (z0 + z1) / 2), (0.012, 0.12, z1 - z0), 'Inner')
    return K.join([ob, mk(name + '_bars', f)], name)


GIRDER_BAYS = (-6.0, -3.6, -1.2, 1.2, 3.6)                    # a hole and a docking bracket in each bay between frames


def centre_girder(name, reach=0.88, t=0.014):
    """The centre girder standing along x, with docking brackets on both sides."""
    p = Part(name)
    p.box((0, 0, WEB_H / 2), (L, t, WEB_H), 'Inner')
    ob = cut(p.build(MATS), [(x + 0.75, 0.0, WEB_H / 2) for x in GIRDER_BAYS], 'y', 1.0, 0.6)

    def f(q):
        d = LONG_H + 0.05
        prof = [(0.0, 0.0), (0.32, 0.0), (0.32, d), (0.43, d), (0.43, 0.0), (reach, 0.0), (reach, 0.45), (0.18, 1.25),
                (0.18, WEB_H), (0.0, WEB_H)]
        for x in GIRDER_BAYS:
            for s in (-1, 1):
                q.extrude([(s * (t / 2 + a), b) for a, b in prof], 'X', x + 1.744, x + 1.756, 'Inner')
    return K.join([ob, mk(name + '_brackets', f)], name)


def frame_y(p, y0, y1, x, z, h, d, ys, up=1, mat='Shell'):
    """An open transverse frame (a T: web with cut-outs over the longitudinals, face bar) across the breadth."""
    c, w = (y0 + y1) / 2, y1 - y0
    prof = [(c + a, z + up * b) for a, b in slotted(w, h, [y - c for y in ys if y0 < y < y1], (), d)]
    p.extrude(prof, 'X', x - 0.006, x + 0.006, mat)
    p.box((x, c, z + up * (h + 0.0075)), (0.15, w, 0.015), mat)


def plating(p, cx, cy, lx, ly, z, t, mat='Shell', seams=None):
    """Plates 2.0 m wide butt-welded along x (one slab: the seams are drawn), its underside at z."""
    plate(p, cx, cy, z, lx, ly, t, mat)
    n = round(ly / PLATE_W)
    for i in range(1, n):
        for zz in ((z + t + 0.002,) if seams is None else seams):
            quad_x(p, cx - lx / 2, cx + lx / 2, cy - ly / 2 + ly / n * i, zz)


def shell(p, breadth=B, cy=0.0):
    """The bottom shell: two panels long, its longitudinals, the open frames near the butts, the floors' marking lines."""
    plating(p, 0, cy, L, breadth, 0.0, T_SHELL)
    quad_y(p, cy - breadth / 2, cy + breadth / 2, 0.0, T_SHELL + 0.003)
    ys = long_ys(breadth, cy)
    for y in ys:
        bulb_flat_x(p, -L / 2, L / 2, y, T_SHELL)
    for x in FRAMES:
        frame_y(p, cy - breadth / 2, cy + breadth / 2, x, T_SHELL, 0.60, LONG_H + 0.05, ys)
    for x in FLOORS:
        quad_y(p, cy - breadth / 2, cy + breadth / 2, x, T_SHELL + 0.003, w=0.015, mat='Chalk')


MANHOLES = (-4.8, 4.8)                                        # between two frames; across, midway between longitudinals


def tank_top(name, centres, z=0.0, up=1, covers=False):
    """The tank top made of strips 6 m wide centred on `centres`: plating with manholes, longitudinals and open frames on
    its upper side (up=+1, built upside down) or under it (up=-1, in the block)."""
    lo, hi = min(centres) - 3.0, max(centres) + 3.0
    holes = [(x, c, z + T_TOP / 2) for c in centres for x in MANHOLES]
    p = Part(name)
    plate(p, 0, (lo + hi) / 2, z, L, hi - lo, T_TOP, 'Shell')
    ob = cut(p.build(MATS), holes, 'z', 0.6, 0.4)
    face = z + T_TOP if up > 0 else z

    def f(q):
        for i in range(1, round((hi - lo) / PLATE_W)):
            y = lo + PLATE_W * i
            cuts = [-L / 2] + [v for m in MANHOLES for v in (m - 0.36, m + 0.36)] + [L / 2] \
                if any(abs(y - c) < 0.25 for c in centres) else [-L / 2, L / 2]
            for a, b in zip(cuts[::2], cuts[1::2]):
                quad_x(q, a, b, y, z + T_TOP + 0.002)
        quad_y(q, lo, hi, 0.0, z + T_TOP + 0.003)
        ys = [y for c in centres for y in long_ys(6.0, c)]
        for y in ys:
            bulb_flat_x(q, -L / 2, L / 2, y, face, h=TOP_H, up=up)
        for x in FRAMES:
            frame_y(q, lo, hi, x, face, 0.45, TOP_H + 0.05, ys, up=up)
        for x, y, _ in holes if up < 0 else ():                               # coamings, once it is the right way up
            top = z + T_TOP
            ring = [(1.0, 0.0), (1.0, 0.03), (1.12, 0.03), (1.12, 0.0)]
            q.loft([[Vector((x + a * k, y + b * k, top + h)) for a, b in oval_section(0.30, 0.20)] for k, h in ring],
                   'Edge', cap0=False, cap1=False)
            if covers:
                q.loft([[Vector((x + a * k, y + b * k, top + h)) for a, b in oval_section(0.30, 0.20)]
                        for k, h in ((1.12, 0.03), (1.12, 0.045))], 'Mark', cap0=False)
    return K.join([ob, mk(name + '_bars', f)], name)


# =============================================================================
# pieces
# =============================================================================

PLATES = (1.0, 1.0)                                           # plates and bars: already few triangles, torn by decimation
WEBS = (1.0, 1.0)                                             # perforated webs shade in black triangles when decimated
FITTINGS = (0.5, 0.2)
HIDDEN = (0.4, 0.2)                                           # the webs inside the closed block


# where a crane's slings hold each piece: (x, y, z), used at (+-x, +-y); y = 0 for the girder, held along its edge
LUG_HOLE = 0.18                                               # a lug's hole above its foot
LIFT = {
    'Panel_Plain': (2.4, 1.875, T_SHELL), 'Panel_Stiffened': (2.4, 1.875, T_SHELL + LONG_H),
    'Panel_WebPlain': (3.6, 0.6, 0.012), 'Panel_Web': (3.6, 0.6, 0.012),
    'Part_Shell': (FRAMES[1], 1.875, T_SHELL + 0.615), 'Part_Floors': (3.6, FLOOR_PITCH / 2, WEB_H),
    'Part_Girder': (4.5, 0.0, WEB_H + 0.1), 'Part_TankTop': (FRAMES[1], 1.875, T_TOP + 0.465),
    'SB_Bottom': (FRAMES[1], 3.0, T_SHELL + 0.615 + LUG_HOLE), 'SB_Structure': (FLOORS[-1], 3.75, WEB_H + LUG_HOLE),
    'SB_TankTop': (FRAMES[1], 4.5, T_TOP + 0.465 + LUG_HOLE),
    'Block_DoubleBottom_Bare': (FLOORS[-1], 4.125, H + LUG_HOLE), 'Block_DoubleBottom': (FLOORS[-1], 4.125, H + LUG_HOLE),
}


def lift_points(name):
    """{Lug_1..4: position}, numbered as the slings of the crane's spreader: -x -y, +x -y, -x +y, +x +y."""
    if name not in LIFT:
        return {}
    x, y, z = LIFT[name]
    return {f'Lug_{i}': (sx * x, sy * y, z) for i, (sx, sy) in enumerate(((-1, -1), (1, -1), (-1, 1), (1, 1)), 1)}


def piece(name, parts, top, levels=3, inside=None):
    """parts: [(objects, LOD ratios)], each group one mesh until the export joins them."""
    obs, lod = [], {}
    for i, (group, ratios) in enumerate(parts):
        ob = K.join(group, f'{name}_{i}') if len(group) > 1 else group[0]
        ob.name = ob.data.name = f'{name}_{i}'
        obs.append(weigh(ob, inside))
        lod[ob.name] = ratios[:levels - 1]
    return KM.Piece(name, 'fixed', {None: obs}, levels=levels, lod=lod,
                    sockets={'LoadSocket': (0.0, 0.0, top), **lift_points(name)})


def build_cut_plate():
    T = T_SHELL

    def f(p):
        plate(p, 0, 0, 0, PANEL_L, PLATE_W, T)
        for y in long_ys(PLATE_W + 0.25):                                     # stiffener marking lines
            quad_x(p, -3.45, 3.45, y, T + 0.001, w=0.012, mat='Chalk')
        for x in (-2.4, 0.0, 2.4):                                            # frame lines
            quad_y(p, -0.95, 0.95, x, T + 0.0015, w=0.012, mat='Chalk')
        quad_x(p, -3.3, -2.5, -0.62, T + 0.002, w=0.3, mat='Mark')            # part-number box
    return piece('CutPlate', [([mk('CP', f)], PLATES)], T, levels=2)


def build_panel_plain():
    """The panel as butt welding makes it: plates and seams, the stiffeners only marked."""
    def f(p):
        plating(p, 0, 0, PANEL_L, 6.0, 0.0, T_SHELL)
        for y in long_ys(6.0):
            quad_x(p, -PANEL_L / 2 + 0.1, PANEL_L / 2 - 0.1, y, T_SHELL + 0.0015, w=0.015, mat='Chalk')
    return piece('Panel_Plain', [([mk('PP', f)], PLATES)], T_SHELL)


def build_panel_stiffened():
    def f(p):
        plating(p, 0, 0, PANEL_L, 6.0, 0.0, T_SHELL)
        for y in long_ys(6.0):
            bulb_flat_x(p, -PANEL_L / 2, PANEL_L / 2, y, T_SHELL)
    return piece('Panel_Stiffened', [([mk('PS', f)], PLATES)], T_SHELL + LONG_H)


def web_flat(name, stiffened):
    ob = moved(floor_web(name, stiffened), rot=(pi / 2, 0, 0))                # lying: the bars up
    lo = min(v.co.z for v in ob.data.vertices)
    return moved(ob, at=(0, WEB_H / 2, -lo))


def build_panel_web_plain():
    return piece('Panel_WebPlain', [([web_flat('PWP', False)], WEBS)], 0.012)


def build_panel_web():
    return piece('Panel_Web', [([web_flat('PW', True)], WEBS)], 0.132)


def build_part_shell():
    return piece('Part_Shell', [([mk('SH', lambda p: shell(p, 6.0))], PLATES)], T_SHELL + 0.615)


def build_part_floors():
    """Two floors at their distance in the block, tied by intercostal plates; temporary braces across the top."""
    webs = [moved(floor_web(f'PF_{i}'), at=(0, y, 0)) for i, y in enumerate((-FLOOR_PITCH / 2, FLOOR_PITCH / 2))]

    def f(p):
        z0, z1 = LONG_H + 0.07, WEB_H - TOP_H - 0.07
        for x in (-3.375, 3.375):
            p.box((x, 0, (z0 + z1) / 2), (0.012, FLOOR_PITCH - 0.012, z1 - z0), 'Inner')
        for x in (-5.4, 0.0, 5.4):
            p.box((x, 0, WEB_H + 0.04), (0.08, 1.5 * FLOOR_PITCH, 0.08), 'Mark')
    return piece('Part_Floors', [(webs, WEBS), ([mk('PF_ties', f)], PLATES)], WEB_H)


def build_part_girder():
    def f(p):
        for x in (-5.6, 0.0, 5.6):                                            # timbers, over the trestles of its bay
            p.box((x, 0, 0.05), (0.2, 1.7, 0.1), 'Wood')
    return piece('Part_Girder', [([moved(centre_girder('PG'), at=(0, 0, 0.1))], WEBS), ([mk('PG_feet', f)], PLATES)], WEB_H + 0.1)


def build_part_tanktop():
    return piece('Part_TankTop', [([tank_top('PT', (0.0,))], PLATES)], 0.48)


def web_lugs(xs, ys, z):
    """Lugs standing on the edge of a plate that runs across the breadth: in the plate's plane, without a doubler."""
    out = []
    for x in xs:
        for y in ys:
            ob = mk('Lug', lambda p: lug(p, 0, 0, 0))
            K.cull_faces(ob, lambda c, n: c.z < 0.031)
            out.append(moved(ob, at=(x, y, z), rot=(0, 0, pi / 2)))
    return K.join(out, 'Lugs')


def build_sb_bottom():
    # the lugs stand on the open frames' face bars
    return piece('SB_Bottom', [([mk('SBB', shell)], PLATES), ([web_lugs(FRAMES, (-3.0, 3.0), T_SHELL + 0.615)], FITTINGS)],
                 T_SHELL + 0.615)


def structure(name):
    obs = [moved(floor_web(f'{name}_{i}'), rot=(0, 0, pi / 2), at=(x, 0, 0)) for i, x in enumerate(FLOORS)]
    return obs + [centre_girder(name + '_CG', reach=0.36)]


def build_sb_structure():
    def f(p):
        for y in (-B / 2 + 0.3, B / 2 - 0.3):                                 # temporary braces over the floors
            p.box((0, y, WEB_H + 0.04), (2 * FLOORS[-1] + 0.6, 0.08, 0.08), 'Mark')
    return piece('SB_Structure', [(structure('SBS'), WEBS), ([mk('SBS_braces', f)], PLATES),
                                  ([web_lugs((FLOORS[0], FLOORS[-1]), (-3.75, 3.75), WEB_H)], FITTINGS)], WEB_H)


def build_sb_tanktop():
    top = tank_top('SBT', (-3.0, 3.0))
    return piece('SB_TankTop', [([top], PLATES), ([web_lugs(FRAMES, (-4.5, 4.5), T_TOP + 0.465)], FITTINGS)], 0.48)


def block(outfitted):
    """Shell, structure and tank top as built, in place; sides closed by margin girders, open at both butts."""
    plates = [mk('BLK_shell', shell), tank_top('BLK_top', (-3.0, 3.0), z=H - T_TOP, up=-1, covers=outfitted)]
    webs = [moved(o, at=(0, 0, T_SHELL)) for o in structure('BLK')]

    def f(p):
        for s in (-1, 1):
            p.box((0, s * (B / 2 - 0.006), H / 2), (L, 0.012, H - 0.04), 'Shell')
            for x in FLOORS + FRAMES:                                          # the floors' weld lines on the side
                p.add([Vector((x + a, s * (B / 2 + 0.001), z)) for a, z in ((-.015, .05), (.015, .05), (.015, H - .05), (-.015, H - .05))],
                      [(0, 1, 2, 3) if s < 0 else (3, 2, 1, 0)], 'Weld', recalc=False)
        for x in (-L / 2 + 0.2, L / 2 - 0.2):                                 # reference lines
            quad_y(p, -B / 2 + 0.2, B / 2 - 0.2, x, H + 0.004, w=0.02, mat='Chalk')

    def g(p):
        for x in (FLOORS[0], FLOORS[-1]):
            for y in (-4.125, 4.125):
                lug(p, x, y, H)
        if not outfitted:
            return
        for sx in (-1, 1):                                                    # sounding / air pipes
            for y in (-5.0, -1.4, 1.4, 5.0):
                p.cylinder((sx * 6.6, y, H), (sx * 6.6, y, H + 0.8), 0.045, 'Pipe', n=10)
                p.lathe([(H + 0.75, 0.0), (H + 0.75, 0.08), (H + 0.85, 0.08), (H + 0.85, 0.0)], 12, 'Pipe',
                        center=(sx * 6.6, y, 0), axis='Z')
        for y in (-0.6, 0.6):                                                 # a pipe run on supports, flanged
            p.cylinder((-6.8, y, H + 0.35), (6.8, y, H + 0.35), 0.11, 'Pipe', n=14)
            for x in (-6.0, -3.0, 0.0, 3.0, 6.0):
                p.box((x, y, H + 0.12), (0.1, 0.3, 0.24), 'Galv')
            for x in (-6.78, -4.5, -1.5, 1.5, 4.5, 6.78):
                p.lathe([(-0.02, 0.0), (-0.02, 0.17), (0.02, 0.17), (0.02, 0.0)], 14, 'Galv', center=(x, y, H + 0.35), axis='X')
    return [(plates + [mk('BLK_sides', f)], PLATES), (webs, HIDDEN), ([mk('BLK_fittings', g)], FITTINGS)]


def inside_block(c):
    return 0.01 < c.z < H - 0.005 and abs(c.y) < B / 2 - 0.02


def build_block():
    return piece('Block_DoubleBottom', block(True), H, inside=inside_block)


def build_block_bare():
    """The block as assembly and welding leave it: open manholes, lugs, no outfitting."""
    return piece('Block_DoubleBottom_Bare', block(False), H, inside=inside_block)


def build_kit_brackets():
    def f(p):
        for x in (-1.1, 1.1):                                                 # stillage frame
            for y in (-0.5, 0.5):
                p.box((x, y, 0.45), (0.08, 0.08, 0.9), 'Frame')
        p.box((0, 0, 0.12), (2.4, 1.2, 0.04), 'Frame')
        for y in (-0.6, 0.6):
            p.box((0, y, 0.85), (2.3, 0.05, 0.05), 'Frame')
            p.box((0, y, 0.5), (2.3, 0.04, 0.04), 'Frame')
        z = 0.14
        for row in range(4):                                                  # brackets stacked (triangles)
            for k in range(6):
                x = -0.95 + k * 0.38
                tri = [(x - 0.16, -0.45, z), (x + 0.16, -0.45, z), (x - 0.16, 0.25, z)]
                p.add([Vector(v) for v in tri] + [Vector((v[0], v[1], v[2] + 0.012)) for v in tri],
                      [(0, 1, 2), (5, 4, 3), (0, 3, 4, 1), (1, 4, 5, 2), (2, 5, 3, 0)], 'Inner')
            z += 0.03
        for k in range(5):                                                    # collars / lugs on top
            p.box((-0.8 + k * 0.4, 0.35, z + 0.05), (0.3, 0.2, 0.1), 'Shell')
        p.box((0.0, -0.61, 0.55), (0.6, 0.004, 0.4), 'Chalk')                # kit label board
    body = mk('KB_Body', f)
    return KM.Piece('Kit_Brackets', 'fixed', {None: [body]}, levels=3, lod={'KB_Body': PLATES},
                    sockets={'LoadSocket': (0.0, 0.0, 0.9)})


def build_kit_pipes():
    def rack(p):
        for x in (-2.6, 0.0, 2.6):                                            # rack bents
            for y in (-0.6, 0.6):
                p.box((x, y, 0.55), (0.1, 0.1, 1.1), 'Frame')
            for z in (0.15, 0.6, 1.05):
                p.box((x, 0, z), (0.12, 1.3, 0.08), 'Frame')
        p.box((0, -0.6, 0.15), (5.4, 0.08, 0.08), 'Frame')
        p.box((0, 0.6, 0.15), (5.4, 0.08, 0.08), 'Frame')

    def pipes(p):
        for lvl, z in enumerate((0.19, 0.64)):
            for k in range(4):
                y = -0.45 + k * 0.3
                r = 0.06 + 0.02 * ((k + lvl) % 3)
                x0, x1 = -2.9 + 0.2 * k, 2.6 - 0.15 * k
                p.cylinder((x0, y, z + r), (x1, y, z + r), r, 'Pipe' if (k + lvl) % 2 else 'Galv', n=14)
                for x in (x0, x1):
                    p.lathe([(-0.015, 0.0), (-0.015, r + 0.05), (0.015, r + 0.05), (0.015, 0.0)], 14, 'Galv',
                            center=(x, y, z + r), axis='X')
        p.cylinder((2.0, 0.0, 1.09 + 0.08), (2.0, 0.0, 1.09 + 0.6), 0.08, 'Pipe', n=14)   # a bent spool on top
        p.cylinder((-1.8, 0.0, 1.09 + 0.08), (2.0, 0.0, 1.09 + 0.08), 0.08, 'Pipe', n=14)
        for x in (-1.0, 0.5):                                                 # valves
            p.box((x, 0.3, 1.2), (0.25, 0.2, 0.2), 'Mark')
            p.cylinder((x, 0.3, 1.3), (x, 0.3, 1.45), 0.015, 'Galv', n=8)
            p.lathe([(1.45, 0.0), (1.45, 0.1), (1.47, 0.1), (1.47, 0.0)], 12, 'Mark', center=(x, 0.3, 0), axis='Z')
    return KM.Piece('Kit_Pipes', 'fixed', {None: [mk('KP_Rack', rack), mk('KP_Pipes', pipes)]}, levels=3,
                    lod={'KP_Rack': PLATES, 'KP_Pipes': (0.5, 0.25)},
                    sockets={'LoadSocket': (0.0, 0.0, 1.1)})


BUILDERS = [build_cut_plate, build_panel_plain, build_panel_stiffened, build_panel_web_plain, build_panel_web,
            build_part_shell, build_part_floors, build_part_girder, build_part_tanktop, build_sb_bottom,
            build_sb_structure, build_sb_tanktop, build_block_bare, build_block, build_kit_brackets, build_kit_pipes]


def build_pieces(only=None):
    build_materials()
    pieces = []
    for b in BUILDERS:
        pc = b()
        if only and pc.name not in only:
            K.remove_objects(pc.parts)
            continue
        pieces.append(pc)
    return pieces


def preview(pieces, path, cols=4, pitch=(17.0, 15.0)):
    """Lay the pieces out on a grid and render them (procedural materials or the baked atlas)."""
    scene = bpy.context.scene
    for i, pc in enumerate(pieces):
        r, c = divmod(i, cols)
        for o in pc.parts:
            o.location.x += (c - (cols - 1) / 2) * pitch[0]
            o.location.y += -r * pitch[1]
    rows = (len(pieces) + cols - 1) // cols
    KM.studio(scene, k=10.0, floor=200.0)
    cy = -(rows - 1) * pitch[1] / 2
    cam = KM.camera(scene, 'PreviewCam', (34.0, cy - 80.0, 62.0), (0.0, cy, 0.0), lens=42)
    KM.render(scene, cam, path, res=(1800, 1200), samples=48)


def export_one_by_one(pieces, out):
    for pc in pieces:
        root = KM.rig(pc)
        K.export_fbx(root, os.path.join(out, f'{pc.name}.fbx'))
        for o in root.children_recursive:
            if o.name in pc.sockets:
                o.name = f'{pc.name}_{o.name}'


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--only', default='')
    args = LK.parse(LK.add_args(ap))
    if args.quick:
        args.bake, args.save = 1024, 1024
    only = set(s for s in args.only.split(',') if s)
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(BUILD_DIR, exist_ok=True)
    build = args.out or BUILD_DIR
    if args.baked:
        for name in sorted(only) or ('Part_Floors', 'SB_Structure', 'Block_DoubleBottom'):
            LK.baked_sheet(name, os.path.join(build, f'{PREFIX}.blend'), args.out and os.path.join(args.out, LK.snake(name)),
                           piece=name, quick=args.quick)
        return
    pieces = build_pieces(only)
    if args.look:
        sizes = {}
        for pc in pieces:
            lo, hi = LK.bounds(pc.parts)
            sizes.update({f'{pc.name}_{k}': float(hi[i] - lo[i]) for i, k in enumerate(('length', 'breadth', 'height'))})
        ok = LK.check(PREFIX, {pc.name: [pc.parts] for pc in pieces}, values=sizes)
        preview(pieces, os.path.join(args.out or PREVIEW_DIR, 'ship_stages_look.png'))
        print(f'[ship stages] look in {time.time() - t0:.1f}s')
        sys.exit(0 if ok else 1)
    out = args.out or OUT_DIR if not only else os.path.join(BUILD_DIR, 'ShipStages_test')
    old_slot, KM.SLOT = KM.SLOT, 18.0                                         # pieces up to 14.4 m
    try:
        KM.bake_kit(pieces, out, PREFIX, args.bake, args.save, ao_distance=0.4)
    finally:
        KM.SLOT = old_slot
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    if not only:
        export_one_by_one(pieces, out)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build, f'{PREFIX}.blend'))
    print(f'[ship stages] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
