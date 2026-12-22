"""
SimuLean kit: line-side material supply and hall fixtures for a car-assembly hall -- a carton flow rack
with its bins, the same rack empty, a sequenced-parts kit cart, an LED high-bay lamp and an overhead cable
tray.  One FBX per piece, one shared texture set LinesideSupply_*.png and material LinesideSupply.mat.
Generic design, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/lineside_supply.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look]

Outputs  Assets/SimuLean.Unity/Art/Models/LinesideSupply/<Piece>.fbx (+ LinesideSupply_*.png)
         Tools/Blender/build/LinesideSupply.blend, Tools/Blender/previews/lineside_*.png

Frame (kit rules): authored +X = Unity +X, authored +Y = Unity +Z, authored +Z = Unity +Y.  Metres.  Unity
position of an authored (x, y, z) is (x, z, y).  Floor pieces: pivot on the floor.  Hanging pieces: pivot =
the suspension point at the top.

FlowRack        2.40 W x 1.24 D x 2.00 H carton flow rack (two 1.2 m bays, three frames of 40 mm square
                tube).  Three inclined levels of roller lanes (6 lanes, 2 roller tracks each, slope 1:10
                falling towards the PICKING FACE = local -Z), track tops at the front 0.35 / 0.85 / 1.35 m;
                a front stop lip and a label rail (white lane cards) on each level; a top return lane for
                empties (front 1.84 m, falling towards the back, +Z).  Blue KLT bins 400 x 300 x 147 (long
                side along the lane) slid to the front, 1 to 3 per lane, and three empties at the back of the
                return lane.  Node Bins (all the bins: hide it for an empty rack).
FlowRack_Empty  the same rack without bins (same mesh and UVs as FlowRack minus Bins).
KitCart         0.90 L x 0.55 W x 1.05 H sequenced-parts cart on four 125 mm castors (front pair
                swivelling, not rigged), three lined shelves (tops 0.25 / 0.55 / 0.85 m) with lips, push
                handle at the rear (local -Z); front = local +Z (the travel direction, as the tugger wagons).
                Shelf_0..2 (0, top, 0): shelf-top centres, bottom first.
HighBayLight    round LED high-bay lamp (dia 0.40 m), finned die-cast body, driver box, 0.25 m rod
                pendant with a hook eye.  Pivot = the suspension point (top of the hook eye); the diffuser
                faces down at y = -0.445.  Node Lamp (the diffuser, emission baked full white: with the
                folder material's emission x2 a bloom picks it up; toggle its renderer to switch it off).
CableTray_6m    tiling SEGMENT along local +Z over [0, 6] m (the strip rule of the kit: Unity's
                UnityModularStrip repeats it end to end): a 400 x 80 mm perforated galvanised tray with
                five cables, on trapeze hangers every 1.5 m (z = 0.75, 2.25, 3.75, 5.25: the spacing stays
                1.5 m across joints).  Pivot = centred across the tray, at the TOP of the hanger rods (the
                ceiling / beam fixing level, y = 0); the tray bottom is at y = -0.66, its rim at y = -0.58.
"""

import os
import sys
import argparse
import time
from math import pi, atan, cos, sin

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
from simulean_kit import V, Part, NB, rrect, finish, finalize_material  # noqa: E402
import warehouse_load_units as LU                     # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('LinesideSupply')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'LinesideSupply'
MATS = {}
WEIGHTS = {}
bx = LU.bx

# flow rack
RW, RD, RH = 2.40, 1.24, 2.00
POST = 0.04
SLOPE = atan(0.10)                          # 1:10, falling towards the picking face (-Y)
LEVELS = (0.35, 0.85, 1.35)                 # track top at the front edge
RETURN_FRONT = 1.84                         # return lane track top at the front (falls to the back)
LANE_X = (-0.995, -0.60, -0.205, 0.205, 0.60, 0.995)   # lane centres (3 per 1.2 m bay)
BIN_L, BIN_W, BIN_H = 0.40, 0.30, 0.147
TRACK_H = 0.03
# how many bins stand in each lane (level-major), varied like a real stock level
FILL = ((3, 2, 3, 1, 3, 2), (2, 3, 1, 3, 2, 3), (3, 1, 2, 2, 3, 1))

# tray
TP = 6.0
TRAY_W, TRAY_H, TRAY_Z = 0.40, 0.08, -0.66


# =============================================================================
# materials
# =============================================================================

def roller_track(name):
    """Galvanised flow track: a row of small dark wheels every 50 mm along the lane (object y)."""
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    f = nb.m('FRACT', nb.m('DIVIDE', y, 0.05))
    wheel = LU.band(nb, f, 0.5, 0.30, 0.04)
    top = nb.mr(nb.xyz(nb.geo.outputs['Normal'])[2], 0.6, 0.9)
    wh = nb.m('MULTIPLY', wheel, top)
    col = nb.mixc(nb.mr(nb.noise(80.0, 2), 0.35, 0.65), (0.42, 0.43, 0.44), (0.55, 0.56, 0.57))
    col = nb.mixc(wh, col, (0.05, 0.05, 0.055))
    col = LU.common_dirt(nb, col, cav=0.5, dust=0.3)
    nrm = nb.bump(nb.m('MULTIPLY', wh, 1.0), 0.6, 0.004)
    return finalize_material(nb, col, nb.mixf(wh, 0.4, 0.55), nb.mixf(wh, 0.9, 0.0), nrm)


def label_rail(name, pitch):
    """Clear label rail with a white lane card per lane (cards every `pitch` along x, text lines)."""
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    f = nb.m('FRACT', nb.m('DIVIDE', nb.m('ADD', x, 4 * pitch), pitch))
    card = LU.band(nb, f, 0.5, 0.20, 0.004)
    lines = LU.band(nb, nb.m('FRACT', nb.m('DIVIDE', z, 0.009)), 0.5, 0.18, 0.05)
    ink = LU.mul(nb, card, lines, LU.band(nb, f, 0.45, 0.12, 0.004))
    col = nb.mixc(card, (0.10, 0.11, 0.12), (0.78, 0.78, 0.74))
    col = nb.mixc(ink, col, (0.02, 0.02, 0.025))
    return finalize_material(nb, col, 0.3, 0.0, None)


def perforated(name):
    """Perforated galvanised tray sheet: rows of dark slots on the bottom (periodic along y)."""
    mat = M._new(name)
    nb = NB(mat)                                        # default_period {'y': TP}
    x, y, z = nb.xyz(nb.obj)
    fy = nb.m('FRACT', nb.m('DIVIDE', y, 0.05))
    fx = nb.m('FRACT', nb.m('DIVIDE', nb.m('ADD', x, 1.0), 0.05))
    slot = LU.mul(nb, LU.band(nb, fy, 0.5, 0.30, 0.02), LU.band(nb, fx, 0.5, 0.12, 0.02),
                  nb.mr(nb.m('ABSOLUTE', x), TRAY_W / 2 - 0.03, TRAY_W / 2 - 0.035))
    spangle = nb.noise(90.0, 2, 0.5)
    col = nb.mixc(nb.mr(spangle, 0.35, 0.65), (0.40, 0.41, 0.42), (0.56, 0.57, 0.58))
    col = nb.mixc(nb.mr(nb.noise(3.0, 5, 0.6), 0.45, 0.75, 0.0, 0.3), col, (0.30, 0.30, 0.29))
    col = nb.mixc(slot, col, (0.012, 0.012, 0.013))
    col = LU.common_dirt(nb, col, cav=0.4, dust=0.5)
    nrm = nb.bump(nb.m('MULTIPLY', slot, -1.0), 0.5, 0.002)
    return finalize_material(nb, col, nb.mixf(slot, 0.42, 0.9), nb.mixf(slot, 1.0, 0.0), nrm)


def build_materials():
    MATS.clear()
    NB.default_period = {'y': TP}
    MATS.update({
        'TrayPerf': perforated('TrayPerf'),
        'TrayZinc': M.galvanised('TrayZinc'),
        'Cable': M.rubber('Cable', color=(0.012, 0.012, 0.013), rough=0.6),
        'CableGrey': M.rubber('CableGrey', color=(0.20, 0.21, 0.22), rough=0.55),
        'CableOrange': M.rubber('CableOrange', color=(0.55, 0.16, 0.02), rough=0.55),
    })
    NB.default_period = {}
    MATS.update({
        'Frame': M.paint('Frame', (0.40, 0.42, 0.44), rough=0.42, wear=0.8),
        'Beam': M.paint('Beam', (0.80, 0.42, 0.02), rough=0.40, wear=1.0),
        'Track': roller_track('Track'),
        'Zinc': M.galvanised('Zinc'),
        'Label': label_rail('Label', 0.395),
        'KLT': M.plastic('KLT', color=(0.015, 0.075, 0.26), rough=0.5, grain=0.06),
        'KLTCard': M.plastic('KLTCard', color=(0.75, 0.75, 0.72), rough=0.4),
        'Rubber': M.rubber('Rubber'),
        'PU': M.rubber('PU', color=(0.03, 0.03, 0.032), rough=0.55),
        'Hub': M.paint('Hub', (0.36, 0.36, 0.35), rough=0.4, wear=0.6, edge=0.004),
        'CartFrame': M.paint('CartFrame', (0.05, 0.10, 0.20), rough=0.42, wear=0.45),
        'Liner': M.plastic('Liner', color=(0.045, 0.047, 0.05), rough=0.65, grain=0.12),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.45),
        'LampBody': M.dark_steel('LampBody', color=(0.10, 0.105, 0.11), rough=0.5, metal=0.6),
        'Steel': M.dark_steel('Steel'),
        'LensLamp': M.lens('LensLamp', (1.0, 1.0, 1.0)),
    })


def mk(name, fn, bevel=0.003, seg=1, weight=1.0, sharp=40.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, sharp)
    WEIGHTS[ob.name] = weight
    return ob


def tbox(p, Mx, lo, hi, mat):
    """Box lo..hi (local) placed with matrix Mx (rotation + translation)."""
    (x0, y0, z0), (x1, y1, z1) = lo, hi
    c = [V((x0, y0, z0)), V((x1, y0, z0)), V((x1, y1, z0)), V((x0, y1, z0)),
         V((x0, y0, z1)), V((x1, y0, z1)), V((x1, y1, z1)), V((x0, y1, z1))]
    vs = [Mx @ v for v in c]
    p.add(vs, [(3, 2, 1, 0), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], mat)


def bed(front_z, slope):
    """Matrix of an inclined bed: local y along the lane (-0.6 = picking face), local z = 0 on the track top."""
    return Matrix.Translation((0, 0, front_z + 0.6 * slope)) @ Matrix.Rotation(atan(slope), 4, 'X')


# =============================================================================
# flow rack
# =============================================================================

def klt(p, Mx):
    """KLT 400 x 300 x 147 at local origin (bottom centre), long side along local y."""
    def ring(w, l, r, z):
        return [Mx @ V((u, v, z)) for u, v in rrect(w, l, r, 2)]
    rings = [ring(BIN_W - 0.012, BIN_L - 0.012, 0.012, 0.0), ring(BIN_W - 0.002, BIN_L - 0.002, 0.016, 0.012),
             ring(BIN_W, BIN_L, 0.018, BIN_H - 0.014), ring(BIN_W + 0.006, BIN_L + 0.006, 0.020, BIN_H - 0.010),
             ring(BIN_W + 0.006, BIN_L + 0.006, 0.020, BIN_H), ring(BIN_W - 0.020, BIN_L - 0.020, 0.010, BIN_H),
             ring(BIN_W - 0.030, BIN_L - 0.030, 0.008, 0.018)]
    p.loft(rings, 'KLT')
    tbox(p, Mx, (-0.06, -BIN_L / 2 - 0.004, 0.045), (0.06, -BIN_L / 2 + 0.001, 0.100), 'KLTCard')
    tbox(p, Mx, (-0.06, BIN_L / 2 - 0.001, 0.045), (0.06, BIN_L / 2 + 0.004, 0.100), 'KLTCard')


def rack_parts(tag):
    xs = (-RW / 2 + POST / 2, 0.0, RW / 2 - POST / 2)
    ys = (-RD / 2 + POST / 2, RD / 2 - POST / 2)
    lv_beds = [(z, 0.10) for z in LEVELS] + [(RETURN_FRONT, -0.10)]

    def frame(p):
        for x in xs:
            for y in ys:
                bx(p, x - POST / 2, x + POST / 2, y - POST / 2, y + POST / 2, 0.03, RH, 'Frame')
                bx(p, x - 0.04, x + 0.04, y - 0.04, y + 0.04, 0.0, 0.012, 'Zinc')          # foot plate
                p.cylinder((x, y, 0.012), (x, y, 0.03), 0.012, 'Zinc', n=8)                # levelling screw
            for z in (0.12, 1.00, RH - 0.02):                                           # frame rungs
                bx(p, x - 0.015, x + 0.015, ys[0] + POST / 2, ys[1] - POST / 2, z - 0.015, z + 0.015, 'Frame')
            for z0, z1 in ((0.12, 1.00), (1.00, RH - 0.02)):                            # frame diagonal
                a, b = V((x, ys[0] + 0.02, z0 + 0.02)), V((x, ys[1] - 0.02, z1 - 0.02))
                p.sweep([a, b], rrect(0.025, 0.025, 0.003, 1), 'Frame', side=(1, 0, 0))
        for y in ys:                                                                    # top ties
            bx(p, -RW / 2, RW / 2, y - 0.015, y + 0.015, RH - 0.035, RH - 0.005, 'Frame')
        bx(p, -RW / 2, RW / 2, ys[1] - 0.015, ys[1] + 0.015, 0.105, 0.135, 'Frame')     # bottom back tie

    def beams(p):
        for zf, s in lv_beds:
            Mb = bed(zf, s)                                                          # bed frame: z = 0 on the tracks
            for y0, y1 in ((-RD / 2 + 0.005, -RD / 2 + 0.045), (RD / 2 - 0.045, RD / 2 - 0.005)):
                tbox(p, Mb, (-RW / 2 + 0.005, y0, -TRACK_H - 0.05), (RW / 2 - 0.005, y1, -TRACK_H), 'Beam')
            tbox(p, Mb, (-RW / 2 + 0.005, -0.03, -TRACK_H - 0.03), (RW / 2 - 0.005, 0.03, -TRACK_H), 'Zinc')
            # stop lip at the low end of the lane (front for the supply levels, back for the return lane)
            ya, yb = (-RD / 2 - 0.004, -RD / 2 + 0.008) if s > 0 else (RD / 2 - 0.008, RD / 2 + 0.004)
            tbox(p, Mb, (-RW / 2 + 0.01, ya, -0.012), (RW / 2 - 0.01, yb, 0.045), 'Zinc')
            # lane guides between lanes (flat bars on edge); none along the mid frame
            gxs = [-RW / 2 + POST + 0.004, RW / 2 - POST - 0.004]
            gxs += [(LANE_X[k - 1] + LANE_X[k]) / 2 for k in range(1, len(LANE_X)) if k != 3]
            for gx in gxs:
                tbox(p, Mb, (gx - 0.0025, -RD / 2 + 0.05, 0.0), (gx + 0.0025, RD / 2 - 0.05, 0.035), 'Zinc')

    def label(p):
        for zf, s in lv_beds:
            if s < 0:
                continue
            Mb = bed(zf, s)
            # label rail hung on the front of the front beam
            tbox(p, Mb, (-RW / 2 + 0.01, -RD / 2 - 0.010, -TRACK_H - 0.058), (RW / 2 - 0.01, -RD / 2 + 0.006,
                                                                              -TRACK_H - 0.004), 'Label')

    def tracks(p):
        for zf, s in lv_beds:
            Mb = bed(zf, s)
            for lx in LANE_X:
                for dx in (-0.095, 0.095):
                    tbox(p, Mb, (lx + dx - 0.018, -RD / 2 + 0.01, -TRACK_H), (lx + dx + 0.018, RD / 2 - 0.01, 0.0),
                         'Track')
    return [mk(f'{tag}_Frame', frame, 0.003, 1, weight=0.8), mk(f'{tag}_Beams', beams, 0.002, 1, weight=0.6),
            mk(f'{tag}_Label', label, 0.0, weight=1.2), mk(f'{tag}_Tracks', tracks, 0.0, weight=0.5)]


def build_flow_rack():
    parts = rack_parts('FR')

    def bins(p):
        for lvl, zf in enumerate(LEVELS):
            Mb = bed(zf, 0.10)
            for k, lx in enumerate(LANE_X):
                for j in range(FILL[lvl][k]):
                    yc = -RD / 2 + 0.010 + BIN_L / 2 + j * (BIN_L + 0.001)
                    klt(p, Mb @ Matrix.Translation((lx, yc, 0.0)))
        Mr = bed(RETURN_FRONT, -0.10)                                               # empties at the back
        for k in (0, 2, 4):
            yc = RD / 2 - 0.010 - BIN_L / 2
            klt(p, Mr @ Matrix.Translation((LANE_X[k], yc, 0.0)))
    b = mk('FR_Bins', bins, 0.0, weight=0.35)
    lod = {'FR_Frame': (0.5, 0.25), 'FR_Beams': (0.6, 0.3), 'FR_Label': (1.0, None), 'FR_Tracks': (1.0, 1.0),
           'FR_Bins': (0.35, 0.12)}
    return KM.Piece('FlowRack', 'fixed', {None: parts, 'Bins': [b]}, levels=3, lod=lod, pivots={'Bins': (0, 0, 0)})


def empty_rack_from(rack):
    """FlowRack_Empty: copies of the baked rack parts (same UVs / atlas) without the Bins node."""
    parts = []
    for o in rack.nodes[None]:
        c = o.copy()
        c.data = o.data.copy()
        c.name = c.data.name = o.name.replace('FR_', 'FRE_')
        for col in o.users_collection:
            col.objects.link(c)
        parts.append(c)
    lod = {'FRE_Frame': (0.5, 0.25), 'FRE_Beams': (0.6, 0.3), 'FRE_Label': (1.0, None), 'FRE_Tracks': (1.0, 1.0)}
    return KM.Piece('FlowRack_Empty', 'fixed', {None: parts}, levels=3, lod=lod)


# =============================================================================
# kit cart
# =============================================================================

CART_L, CART_W = 0.90, 0.55
SHELVES = (0.25, 0.55, 0.85)
CW_R = 0.0625


def build_kit_cart():
    L, W = CART_L, CART_W
    xc, yc = W / 2 - 0.07, L / 2 - 0.08

    def frame(p):
        for sx in (1, -1):
            for sy in (1, -1):
                bx(p, sx * (W / 2 - 0.03), sx * (W / 2), sy * (L / 2 - 0.03), sy * (L / 2), 0.16, 1.00, 'CartFrame')
        for z in SHELVES:
            bx(p, -W / 2, W / 2, -L / 2, L / 2, z - 0.025, z - 0.012, 'CartFrame')                # shelf pan
            bx(p, -W / 2 + 0.01, W / 2 - 0.01, -L / 2 + 0.01, L / 2 - 0.01, z - 0.012, z, 'Liner')  # mat
            for s in (1, -1):
                bx(p, s * (W / 2 - 0.012), s * (W / 2 + 0.002), -L / 2, L / 2, z - 0.04, z + 0.03, 'CartFrame')
                bx(p, -W / 2, W / 2, s * (L / 2 - 0.012), s * (L / 2 + 0.002), z - 0.04, z + 0.03, 'CartFrame')
        bx(p, -W / 2, W / 2, -L / 2, L / 2, 0.145, 0.16, 'CartFrame')                          # base frame
        for s in (1, -1):
            bx(p, -W / 2, W / 2, s * L / 2 - 0.03 * s, s * L / 2, 0.97, 1.00, 'CartFrame')       # top ties
            for sx in (1, -1):                                                             # corner bumpers
                p.cylinder((sx * (W / 2 + 0.004), s * (L / 2 + 0.004), 0.17),
                           (sx * (W / 2 + 0.004), s * (L / 2 + 0.004), 0.30), 0.022, 'Rubber', n=10)
        # dividers on the upper shelf (sequence positions)
        for yy in (-0.15, 0.15):
            bx(p, -W / 2 + 0.015, W / 2 - 0.015, yy - 0.004, yy + 0.004, SHELVES[2], SHELVES[2] + 0.10, 'Liner')

    def handle(p):
        for s in (1, -1):
            p.sweep([(s * (W / 2 - 0.05), -L / 2 + 0.01, 0.70), (s * (W / 2 - 0.05), -L / 2 - 0.08, 0.80),
                     (s * (W / 2 - 0.05), -L / 2 - 0.08, 1.05)], K.circle(0.013, 8), 'CartFrame')
        p.cylinder((-W / 2 + 0.03, -L / 2 - 0.08, 1.05), (W / 2 - 0.03, -L / 2 - 0.08, 1.05), 0.016, 'Black', n=10)

    def castors(p):
        for sx in (1, -1):
            for sy in (1, -1):
                x, y = sx * xc, sy * yc
                bx(p, x - 0.045, x + 0.045, y - 0.045, y + 0.045, 0.135, 0.145, 'Zinc')
                if sy > 0:
                    p.cylinder((x, y, 0.125), (x, y, 0.135), 0.03, 'Zinc', n=12)
                yo = -0.025 if sy > 0 else 0.0
                for s in (1, -1):
                    bx(p, x + s * 0.020, x + s * 0.025, y + yo - 0.025, y + yo + 0.025, CW_R - 0.005, 0.13, 'Zinc')
                p.lathe([(-0.016, 0.0), (-0.016, 0.035), (-0.019, 0.045), (-0.017, CW_R), (0.017, CW_R),
                         (0.019, 0.045), (0.016, 0.035), (0.016, 0.0)], 16, 'PU', center=(x, y + yo, CW_R), axis='X',
                        mats=['Hub', 'Hub', 'PU', 'PU', 'PU', 'Hub', 'Hub'], cap0=False, cap1=False)
                p.cylinder((x - 0.024, y + yo, CW_R), (x + 0.024, y + yo, CW_R), 0.006, 'Steel', n=8)
    parts = [mk('KC_Frame', frame, 0.002, 1, weight=0.8), mk('KC_Handle', handle, 0.0, weight=0.7),
             mk('KC_Castors', castors, 0.0015, 1, weight=0.6)]
    sockets = {f'Shelf_{i}': (0.0, 0.0, z) for i, z in enumerate(SHELVES)}
    return KM.Piece('KitCart', 'fixed', {None: parts}, levels=3, sockets=sockets,
                    lod={'KC_Frame': (0.6, 0.4), 'KC_Handle': (0.5, 0.25), 'KC_Castors': (0.4, None)})


# =============================================================================
# high-bay light
# =============================================================================

def build_high_bay():
    R = 0.20
    zb = -0.445                                     # diffuser face

    def body(p):
        # hook eye and rod pendant
        ring = [V((0.022 * cos(2 * pi * i / 12), 0.0, -0.025 + 0.022 * sin(2 * pi * i / 12))) for i in range(12)]
        p.sweep(ring, K.circle(0.004, 6), 'Steel', closed=True, side=(0, 1, 0))
        p.cylinder((0, 0, -0.045), (0, 0, -0.30), 0.006, 'Steel', n=8)
        p.cylinder((0, 0, -0.045), (0, 0, -0.06), 0.012, 'Steel', n=8)
        bx(p, -0.07, 0.07, -0.05, 0.05, -0.36, -0.30, 'LampBody')                    # driver box
        p.cylinder((0, 0, -0.36), (0, 0, -0.375), 0.03, 'LampBody', n=12)
        # die-cast body: domed top, rim, lens bezel
        p.lathe([(-0.375, 0.001), (-0.375, 0.05), (-0.385, 0.12), (-0.40, R - 0.01), (-0.405, R),
                 (-0.44, R), (-0.44, R - 0.012), (-0.435, R - 0.018)], 32, 'LampBody', axis='Z',
                cap0=False, cap1=False)
        for i in range(24):                                                            # radial fins
            a = 2 * pi * i / 24
            Mx = Matrix.Rotation(a, 3, 'Z')
            p.box(V((0, 0, 0)) + Mx @ V((0.135, 0.0, -0.375)), (0.11, 0.004, 0.045), 'LampBody',
                  rot=Mx)

    def lens(p):
        p.lathe([(-0.435, R - 0.018), (zb, R - 0.03), (zb, 0.0)], 32, 'LensLamp', axis='Z', cap0=False,
                cap1=False)
    parts = [mk('LB_Body', body, 0.0015, 1, weight=1.2)]
    ln = [mk('LB_Lens', lens, 0.0, weight=0.8)]
    return KM.Piece('HighBayLight', 'fixed', {None: parts, 'Lamp': ln}, levels=3, pivots={'Lamp': (0, 0, zb)},
                    lod={'LB_Body': (0.4, 0.15), 'LB_Lens': (0.5, 0.25)})


# =============================================================================
# cable tray
# =============================================================================

def build_cable_tray():
    w, h, zt = TRAY_W, TRAY_H, TRAY_Z
    t = 0.0025

    def tray(p):
        prof = [(-w / 2, zt + h), (-w / 2, zt), (w / 2, zt), (w / 2, zt + h), (w / 2 - 0.012, zt + h),
                (w / 2 - 0.012, zt + h - t), (w / 2 - t, zt + h - t), (w / 2 - t, zt + t), (-w / 2 + t, zt + t),
                (-w / 2 + t, zt + h - t), (-w / 2 + 0.012, zt + h - t), (-w / 2 + 0.012, zt + h)]
        p.extrude(prof, 'Y', 0.0, TP, 'TrayPerf')

    def cables(p):
        x = -w / 2 + 0.03
        for r, mat in ((0.016, 'Cable'), (0.011, 'CableGrey'), (0.016, 'Cable'), (0.009, 'CableOrange'),
                       (0.013, 'Cable'), (0.011, 'CableGrey'), (0.016, 'Cable')):
            x += r
            p.cylinder((x, 0.0, zt + t + r), (x, TP, zt + t + r), r, mat, n=8, cap=False)
            x += r + 0.006

    def hangers(p):
        for yy in (0.75, 2.25, 3.75, 5.25):
            bx(p, -w / 2 - 0.06, w / 2 + 0.06, yy - 0.0205, yy + 0.0205, zt - 0.041, zt, 'TrayZinc')   # strut
            for s in (1, -1):
                x = s * (w / 2 + 0.03)
                p.cylinder((x, yy, 0.0), (x, yy, zt - 0.05), 0.005, 'TrayZinc', n=6)                 # M10 rod
                bx(p, x - 0.012, x + 0.012, yy - 0.012, yy + 0.012, zt - 0.052, zt - 0.044, 'TrayZinc')  # nut
                bx(p, x - 0.04, x + 0.04, yy - 0.04, yy + 0.04, -0.008, 0.0, 'TrayZinc')               # anchor
    a = mk('CT_Tray', tray, 0.0, weight=0.35)
    b = mk('CT_Cables', cables, 0.0, weight=0.3)
    c = mk('CT_Hangers', hangers, 0.001, 1, weight=0.7)
    for o in (a, b):
        K.cull_open_ends(o, 'y', 0.0, TP)
    return KM.Piece('CableTray_6m', 'segment', [a, b, c], levels=3,
                    lod={'CT_Tray': (1.0, 1.0), 'CT_Cables': (1.0, None), 'CT_Hangers': (1.0, 1.0)},
                    ghosts=[('CableTray_6m', (0, TP, 0)), ('CableTray_6m', (0, -TP, 0))])


def build_kit():
    build_materials()
    return [build_flow_rack(), build_kit_cart(), build_high_bay(), build_cable_tray()]


# =============================================================================
# previews
# =============================================================================

def preview_renders(pieces, quick):
    scene = bpy.context.scene
    pcs = {pc.name: pc for pc in pieces}
    KM.hide_kit(pieces)
    KM.studio(scene, k=2.0, floor=120)
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'lineside_{n}.png')        # noqa: E731
    T, Rz = Matrix.Translation, lambda a: Matrix.Rotation(a, 4, 'Z')      # noqa: E731

    def scene_(coll, level=0):
        for k, name in enumerate(('FlowRack', 'FlowRack', 'FlowRack_Empty')):
            KM.place(pcs[name], T((-2.5 + k * 2.5, 0, 0)), coll, level)
        KM.place(pcs['KitCart'], T((2.8, -2.2, 0)) @ Rz(pi / 2), coll, level)
        for k in range(3):
            KM.place(pcs['CableTray_6m'], T((0.0, -6.0 + 6.0 * k, 4.6)) @ Rz(0), coll, level)
        for xx in (-3.0, 3.0):
            for yy in (-3.0, 3.0):
                KM.place(pcs['HighBayLight'], T((xx, yy, 5.2)), coll, level)
    coll = K.collection('PreviewLineside')
    scene_(coll)
    KM.scale_figure(coll, (0.6, -1.4, 0), 0.3)
    hero = ((5.5, -7.5, 3.2), (0.0, 0.0, 1.4), 30)
    LU._render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    LU._render(scene, KM.camera(scene, 'Cam_Rack', (-1.2, -3.3, 1.5), (-1.8, 0.0, 0.95), 35), out('rack'), res, spp)
    LU._render(scene, KM.camera(scene, 'Cam_Side', (-6.5, 0.5, 1.4), (-2.5, 0.0, 1.0), 40), out('side'), res, spp)
    LU._render(scene, KM.camera(scene, 'Cam_Cart', (4.6, -3.6, 1.6), (2.8, -2.2, 0.55), 35), out('cart'), res, spp)
    LU._render(scene, KM.camera(scene, 'Cam_Ceiling', (1.5, -6.5, 2.2), (0.0, 0.0, 4.8), 32), out('ceiling'), res,
               spp)
    coll.hide_render = True
    for lvl in (1, 2):
        c = K.collection(f'PreviewLineside_LOD{lvl}')
        scene_(c, lvl)
        LU._render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 625), spp)
        c.hide_render = True


def export_one_by_one(pieces):
    """Rig and export each piece; sockets / nodes are renamed after export so the next piece's names stay free."""
    for pc in pieces:
        root = KM.rig(pc)
        K.export_fbx(root, os.path.join(OUT_DIR, f'{pc.name}.fbx'))
        for o in root.children_recursive:
            if o.type == 'EMPTY':
                o.name = f'{pc.name}__{o.name}'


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
    pieces = build_kit()
    if args.look:
        KM.studio(scene, k=2.0)
        x = 0.0
        for pc in pieces:
            for o in pc.parts:
                o.location.x += x
            x += 3.0
        KM.render(scene, KM.camera(scene, 'Cam_Look', (x / 2, -9.0, 3.0), (x / 2, 0.0, 1.0), 40),
                  os.path.join(PREVIEW_DIR, 'lineside_look.png'), (1800, 900), 24 if args.quick else 96)
        return
    try:
        KM.bake_kit(pieces, OUT_DIR, PREFIX, args.bake, args.save, weights=WEIGHTS, ao_distance=0.4)
    except RuntimeError as ex:                     # GPU fault: every part is built at the origin
        print(f'[lineside] GPU bake failed ({str(ex).splitlines()[0]}); retrying on the CPU')
        for o in list(bpy.data.objects):
            if '_ghost' in o.name:
                bpy.data.objects.remove(o)
        for pc in pieces:
            for o in pc.parts:
                o.location = (0, 0, 0)
        from rail_shuttle import use_cpu
        use_cpu(scene)
        KM.bake_kit(pieces, OUT_DIR, PREFIX, args.bake, args.save, weights=WEIGHTS, ao_distance=0.4)
    pieces.insert(1, empty_rack_from(pieces[0]))
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    export_one_by_one(pieces)
    blend = os.path.join(BUILD_DIR, f'{PREFIX}.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    if not args.no_render:
        preview_renders(pieces, args.quick)
        bpy.ops.wm.save_as_mainfile(filepath=blend)
    print(f'[lineside] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
