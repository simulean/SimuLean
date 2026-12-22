"""
SimuLean kit: the steel of a flat double-bottom block at each stage of its construction -- cut plate, stiffened
panel, web panel, the parts (shell, floors, girder, tank top), the three sub-blocks and the finished block, plus the
material kits that meet them at the assembly stations.  For the items of a block-shop model: an item prefab picks one
of them by a label (ParametricBlockLook.kindLabel / LookByLabel) and scales it to the item's length x depth x breadth.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/ship_stages.py -- [--quick] [--bake 2048] [--save 2048]
                                                                           [--cpu] [--look] [--only A,B]

Outputs (a kit: one FBX per piece, one shared texture set / material ShipStages.mat)
    Assets/SimuLean.Packs/Shipbuilding/Art/Models/ShipStages/<Piece>.fbx, ShipStages_*.png; Tools/Blender/build/ShipStages.blend

| piece              | what (L x B x H, m)                                                                     |
|--------------------|-----------------------------------------------------------------------------------------|
| CutPlate           | a plasma-cut plate 7.2 x 2.0, 16 mm, bevelled edge, marking lines and a part number box |
| Panel_Stiffened    | 3 plates butt-welded (7.2 x 6.0) with 8 bulb-flat longitudinals 0.30 fillet-welded     |
| Panel_Web          | a floor / girder web 12.0 x 1.8, 12 mm, lying flat: 4 lightening holes, flat-bar stiffs |
| Part_Shell         | 2 stiffened panels (14.4 x 6.0) with 5 transverse web frames 0.6 + face bars            |
| Part_Floors        | 2 floors standing (12.0 x 3.6 x 1.8) tied by brackets and stub girders                  |
| Part_Girder        | the centre girder standing (14.4 x 1.8 x 1.8) with tripping brackets on both sides      |
| Part_TankTop       | 2 tank-top panels (14.4 x 6.0 x 0.6), built upside down: stiffeners up, 3 manholes     |
| SB_Bottom          | bottom-shell sub-block 14.4 x 12.0 x 0.9 (2 shell parts, keel seam, 4 lugs)             |
| SB_Structure       | internal structure 14.4 x 12.0 x 1.8: 4 floors + centre girder egg-crate, 4 lugs        |
| SB_TankTop         | tank-top sub-block 14.4 x 12.0 x 0.6 (2 tank-top parts, manholes, 4 lugs)               |
| Block_DoubleBottom | the closed double bottom 14.4 x 12.0 x 1.8: shell, floors, girder, tank top with        |
|                    | manhole covers, outfitting (pipe runs, air / sounding pipes), 4 lugs                    |
| Kit_Brackets       | a steel stillage 2.4 x 1.2 with brackets, collars and lugs (assembly kits)              |
| Kit_Pipes          | a pipe rack 6.0 x 1.4 with flanged pipe spools and supports (outfitting kits)           |

Frame (kit rules, simulean_modular): authored +X = Unity +X (the length), authored +Y = Unity +Z (the breadth), authored
+Z = Unity +Y.  Each root is on the floor at the centre of the footprint (a ParametricBlockLook item: length along X,
breadth along Z, base on the pivot).  Generic design, no marks.  Nodes: LoadSocket on top of each piece.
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
from mathutils import Euler, Vector         # noqa: E402
from simulean_library import library_dir    # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import Part, finish       # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('ShipStages')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'ShipStages'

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


def bead_x(p, x0, x1, y, z, w=0.022, h=0.005):
    p.box(((x0 + x1) / 2, y, z + h / 2), (x1 - x0, w, h), 'Weld')


def bead_y(p, y0, y1, x, z, w=0.022, h=0.005):
    p.box((x, (y0 + y1) / 2, z + h / 2), (w, y1 - y0, h), 'Weld')


def bulb_flat_x(p, x0, x1, y, z, h=0.30, t=0.012, mat='Shell', up=1):
    """A bulb flat standing on a plate (up=+1) or hanging under it (up=-1), along x; fillet welds at its root."""
    zc = z + up * h / 2
    p.box(((x0 + x1) / 2, y, zc), (x1 - x0, t, h), mat)
    p.box(((x0 + x1) / 2, y + 0.016, z + up * (h - 0.018)), (x1 - x0, 0.034, 0.036), mat)
    for s in (-1, 1):
        p.box(((x0 + x1) / 2, y + s * (t / 2 + 0.005), z + up * 0.005), (x1 - x0, 0.010, 0.010), 'Weld')


def flat_bar_y(p, y0, y1, x, z, h=0.15, t=0.012, mat='Inner'):
    p.box((x, (y0 + y1) / 2, z + h / 2), (t, y1 - y0, h), mat)


def tee_y(p, y0, y1, x, z, h, t=0.011, flange=0.15, tf=0.015, mat='Shell'):
    """A T web frame standing across the breadth: web h high, face bar on top."""
    p.box((x, (y0 + y1) / 2, z + h / 2), (t, y1 - y0, h), mat)
    p.box((x, (y0 + y1) / 2, z + h + tf / 2), (flange, y1 - y0, tf), mat)
    for s in (-1, 1):
        p.box((x + s * (t / 2 + 0.005), (y0 + y1) / 2, z + 0.005), (0.010, y1 - y0, 0.010), 'Weld')


def lug(p, x, y, z, mat='Mark'):
    """A pad-eye lifting lug on a deck at z: a plate with a hole drawn as a dark disc."""
    p.box((x, y, z + 0.14), (0.30, 0.03, 0.28), mat)
    p.cylinder((x, y - 0.017, z + 0.17), (x, y + 0.017, z + 0.17), 0.05, 'Weld', n=12)


def oval_section(a, b, n=16):
    return [(a * c[0] / 1.0, b * c[1] / 1.0) for c in K.circle(1.0, n)]


def holes_cutter(name, centres, axis, a, b, depth=0.2):
    """One object holding elongated cylinders (a x b) through a web, along `axis` ('x' | 'y' | 'z')."""
    p = Part(name)
    for c in centres:
        c = Vector(c)
        d = Vector({'x': (depth, 0, 0), 'y': (0, depth, 0), 'z': (0, 0, depth)}[axis])
        # section in the plane normal to the axis: first coordinate along the web's long direction
        side = {'x': (0, 1, 0), 'y': (1, 0, 0), 'z': (1, 0, 0)}[axis]
        p.sweep([c - d, c + d], oval_section(a / 2, b / 2), 'Weld', side=side)
    return p.build(MATS)


class Boxes:
    """Collects boxes (as Part.box) so each can be cut on its own: a boolean on overlapping boxes fails."""
    def __init__(self):
        self.items = []

    def box(self, center, size, mat, rot=None):
        self.items.append((Vector(center), Vector(size), mat))


def holed(name, build_web, centres, axis, a, b, bevel=0.0):
    """Build web plates and cut lightening holes: one object per plate (one boolean each, only the holes inside it),
    joined into one part."""
    bx = Boxes()
    build_web(bx)
    obs = []
    for i, (c, s, mat) in enumerate(bx.items):
        w = Part(f'{name}_{i}')
        w.box(c, s, mat)
        ob = w.build(MATS)
        inside = [h for h in centres
                  if all(abs(h[k] - c[k]) <= s[k] / 2 + 1e-4 for k in range(3) if 'xyz'[k] != axis)
                  and abs(h['xyz'.index(axis)] - c['xyz'.index(axis)]) <= s['xyz'.index(axis)] / 2 + 0.05]
        if inside:
            K.boolean(ob, holes_cutter(f'{name}_{i}_cut', inside, axis, a, b))
        finish(ob, bevel, 1, 40, 40)
        obs.append(ob)
    return K.join(obs, name)


def mk(name, fn, bevel=0.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40)
    return ob


# =============================================================================
# sub-assemblies drawn into a Part at an offset
# =============================================================================

def stiffened_panel(p, cx, cy, lx=7.2, ly=6.0, t=0.016, h=0.30, n_long=8, mat='Shell', up=1, z0=0.0):
    """Plates of 2.0 m butt-welded along x, longitudinals along x."""
    n_pl = max(1, round(ly / 2.0))
    w = ly / n_pl
    zt = z0 + t if up > 0 else z0
    for i in range(n_pl):
        plate(p, cx, cy - ly / 2 + w * (i + 0.5), z0, lx, w - 0.002, t, mat)
        if i:
            bead_x(p, cx - lx / 2, cx + lx / 2, cy - ly / 2 + w * i, z0 + t if up > 0 else z0 - 0.005, w=0.03)
    s = ly / n_long
    for k in range(n_long):
        bulb_flat_x(p, cx - lx / 2 + 0.05, cx + lx / 2 - 0.05, cy - ly / 2 + s * (k + 0.5), zt if up > 0 else z0,
                    h=h, mat=mat, up=up)


def web_floor_x(w, x0, x1, y, z, h, t=0.012, mat='Inner', stiff=0.8):
    """An upright web plate along x (in the xz plane at y), flat-bar stiffeners on one side."""
    w.box(((x0 + x1) / 2, y, z + h / 2), (x1 - x0, t, h), mat)
    x = x0 + stiff
    while x < x1 - 0.2:
        w.box((x, y + t / 2 + 0.006, z + h / 2), (0.15, 0.012, h - 0.05), mat)
        x += stiff


def web_floor_y(w, y0, y1, x, z, h, t=0.012, mat='Inner', stiff=0.8):
    """An upright web plate along y (in the yz plane at x)."""
    w.box((x, (y0 + y1) / 2, z + h / 2), (t, y1 - y0, h), mat)
    y = y0 + stiff
    while y < y1 - 0.2:
        w.box((x + t / 2 + 0.006, y, z + h / 2), (0.012, 0.15, h - 0.05), mat)
        y += stiff


def hole_row(x0, x1, step, fixed, z, along='x'):
    out = []
    v = x0
    while v <= x1 + 1e-6:
        out.append((v, fixed, z) if along == 'x' else (fixed, v, z))
        v += step
    return out


# =============================================================================
# pieces
# =============================================================================

def build_cut_plate():
    T = 0.016

    def f(p):
        plate(p, 0, 0, 0, 7.2, 2.0, T)
        p.box((0, -1.0 - 0.004, T / 2), (7.2, 0.008, T * 0.6), 'Edge')       # bevelled (weld-prep) edge
        p.box((0, 1.0 + 0.001, T / 2), (7.2, 0.002, T), 'Edge')
        for sx in (-1, 1):
            p.box((sx * 3.6 + sx * 0.001, 0, T / 2), (0.002, 2.0, T), 'Edge')
        for y in (-0.625, 0.125, 0.875):                                      # stiffener marking lines
            p.box((0, y, T + 0.0005), (6.9, 0.012, 0.001), 'Chalk')
        for x in (-2.4, 0.0, 2.4):                                            # frame lines
            p.box((x, 0, T + 0.0005), (0.012, 1.9, 0.001), 'Chalk')
        p.box((-2.9, -0.55, T + 0.0006), (0.9, 0.35, 0.001), 'Mark')          # part-number box
    body = mk('CP_Body', f)
    return KM.Piece('CutPlate', 'fixed', {None: [body]}, levels=2, lod={'CP_Body': (0.4,)},
                    sockets={'LoadSocket': (0.0, 0.0, T)})


def build_panel_stiffened():
    def f(p):
        stiffened_panel(p, 0, 0)
    body = mk('PS_Body', f)
    return KM.Piece('Panel_Stiffened', 'fixed', {None: [body]}, levels=3, lod={'PS_Body': (0.5, 0.15)},
                    sockets={'LoadSocket': (0.0, 0.0, 0.35)})


def build_panel_web():
    L, B, T = 12.0, 1.8, 0.012

    def web(w):
        plate(w, 0, 0, 0, L, B, T, 'Inner')
    holes = hole_row(-4.2, 4.2, 2.8, 0.0, T / 2, 'x')
    body = holed('PW_Web', web, holes, 'z', 1.0, 0.6)

    def f(p):
        x = -L / 2 + 0.6
        while x < L / 2 - 0.3:
            if min(abs(x - h[0]) for h in holes) > 0.7:
                flat_bar_y(p, -B / 2 + 0.05, B / 2 - 0.05, x, T)
            x += 0.6
        for x in (-L / 2 + 0.3, L / 2 - 0.3):                                # chalk end marks
            p.box((x, 0, T + 0.0005), (0.012, B * 0.9, 0.001), 'Chalk')
    stiffs = mk('PW_Stiff', f)
    return KM.Piece('Panel_Web', 'fixed', {None: [body, stiffs]}, levels=3,
                    lod={'PW_Web': (0.5, 0.2), 'PW_Stiff': (0.5, None)}, sockets={'LoadSocket': (0.0, 0.0, 0.25)})


def build_part_shell(name='Part_Shell', mat='Shell', t=0.016, h_long=0.30, web_h=0.60, up=1):
    L, B = 14.4, 6.0

    def f(p):
        for sx in (-1, 1):
            stiffened_panel(p, sx * L / 4, 0, lx=L / 2 - 0.002, ly=B, t=t, h=h_long, mat=mat)
        bead_y(p, -B / 2, B / 2, 0.0, t, w=0.03)                              # the panel butt
        for x in (-4.8, -2.4, 0.0, 2.4, 4.8):
            tee_y(p, -B / 2 + 0.1, B / 2 - 0.1, x + 0.3, t, web_h, mat=mat)
    body = mk(name + '_Body', f)
    return KM.Piece(name, 'fixed', {None: [body]}, levels=3, lod={name + '_Body': (0.4, 0.12)},
                    sockets={'LoadSocket': (0.0, 0.0, web_h + 0.03)})


def build_part_floors():
    L, B, H = 12.0, 3.6, 1.8
    ys = (-1.2, 1.2)

    def web(w):
        for y in ys:
            web_floor_x(w, -L / 2, L / 2, y, 0.0, H)
    holes = [c for y in ys for c in hole_row(-4.2, 4.2, 2.8, y, H / 2, 'x')]
    body = holed('PF_Webs', web, holes, 'y', 1.0, 0.6)

    def f(p):
        for y in ys:                                                          # flanges top and bottom (margins)
            for z in (0.0, H - 0.015):
                p.box((0, y, z + 0.0075), (L, 0.15, 0.015), 'Inner')
        for x in (-5.6, -2.8, 0.0, 2.8, 5.6):                                # stub girders tying the two floors
            p.box((x, 0, H / 2), (0.012, 2.4 - 0.02, H * 0.85), 'Inner')
        for y in (-1.6, 1.6):                                                 # temporary braces
            p.box((0, y, 1.2), (L * 0.9, 0.08, 0.08), 'Mark', rot=Euler((0, 0, 0)))
    ties = mk('PF_Ties', f)
    return KM.Piece('Part_Floors', 'fixed', {None: [body, ties]}, levels=3,
                    lod={'PF_Webs': (0.5, 0.2), 'PF_Ties': (0.5, 0.2)}, sockets={'LoadSocket': (0.0, 0.0, H)})


def build_part_girder():
    L, H = 14.4, 1.8

    def web(w):
        web_floor_x(w, -L / 2, L / 2, 0.0, 0.0, H)
    holes = hole_row(-5.4, 5.4, 3.6, 0.0, H / 2, 'x')
    body = holed('PG_Web', web, holes, 'y', 1.0, 0.6)

    def f(p):
        for z in (0.0, H - 0.015):
            p.box((0, 0, z + 0.0075), (L, 0.20, 0.015), 'Inner')
        for x in (-6.0, -3.6, -1.2, 1.2, 3.6, 6.0):                           # tripping brackets both sides
            for s in (-1, 1):
                p.box((x, s * 0.45, H * 0.5), (0.012, 0.88, H * 0.9), 'Inner')
        for x in (-L / 2 + 0.6, L / 2 - 0.6):                                 # landing feet
            for s in (-1, 1):
                p.box((x, s * 0.8, 0.05), (0.3, 0.2, 0.1), 'Wood')
    br = mk('PG_Brackets', f)
    return KM.Piece('Part_Girder', 'fixed', {None: [body, br]}, levels=3,
                    lod={'PG_Web': (0.5, 0.2), 'PG_Brackets': (0.5, 0.2)}, sockets={'LoadSocket': (0.0, 0.0, H)})


def build_part_tanktop():
    L, B, T = 14.4, 6.0, 0.013
    manholes = [(-4.8, 0.0, T / 2), (0.0, 1.5, T / 2), (4.8, -1.5, T / 2)]

    def deck(w):
        for sx in (-1, 1):
            n_pl = 3
            for i in range(n_pl):
                plate(w, sx * L / 4, -B / 2 + 2.0 * (i + 0.5), 0, L / 2 - 0.002, 2.0 - 0.002, T, 'Shell')
    body = holed('PT_Deck', deck, manholes, 'z', 0.6, 0.4)

    def f(p):
        for sx in (-1, 1):
            for i in (1, 2):
                bead_x(p, sx * L / 2, 0, -B / 2 + 2.0 * i, T, w=0.03) if sx < 0 else \
                    bead_x(p, 0, L / 2, -B / 2 + 2.0 * i, T, w=0.03)
            s = B / 8
            for k in range(8):
                y = -B / 2 + s * (k + 0.5)
                if min(abs(y - m[1]) for m in manholes) < 0.45:
                    continue
                bulb_flat_x(p, sx * L / 4 - L / 4 + 0.05, sx * L / 4 + L / 4 - 0.05, y, T, h=0.25)
        bead_y(p, -B / 2, B / 2, 0.0, T, w=0.03)
        for x, y, _ in manholes:                                              # manhole rings
            p.lathe([(T, 0.33), (T + 0.03, 0.33), (T + 0.03, 0.31), (T, 0.31)], 20, 'Edge',
                    center=(x, y, 0), axis='Z')
        for x in (-4.8, -2.4, 0.0, 2.4, 4.8):
            tee_y(p, -B / 2 + 0.1, B / 2 - 0.1, x + 1.2, T, 0.45)
    top = mk('PT_Stiff', f)
    return KM.Piece('Part_TankTop', 'fixed', {None: [body, top]}, levels=3,
                    lod={'PT_Deck': (0.5, 0.2), 'PT_Stiff': (0.4, 0.12)}, sockets={'LoadSocket': (0.0, 0.0, 0.6)})


def build_sb_bottom():
    L, B, t = 14.4, 12.0, 0.016

    def f(p):
        for sy in (-1, 1):
            for sx in (-1, 1):
                stiffened_panel(p, sx * L / 4, sy * B / 4, lx=L / 2 - 0.002, ly=B / 2 - 0.002, t=t, h=0.30)
            for x in (-4.8, -2.4, 0.0, 2.4, 4.8):
                tee_y(p, sy * 0.1, sy * (B / 2 - 0.1), x + 0.3, t, 0.6) if sy > 0 else \
                    tee_y(p, -B / 2 + 0.1, -0.1, x + 0.3, t, 0.6)
        bead_x(p, -L / 2, L / 2, 0.0, t, w=0.035)                             # keel seam
        bead_y(p, -B / 2, B / 2, 0.0, t, w=0.03)
        for x in (-5.4, 5.4):
            for y in (-3.0, 3.0):
                lug(p, x, y, t + 0.3)
    body = mk('SBB_Body', f)
    return KM.Piece('SB_Bottom', 'fixed', {None: [body]}, levels=3, lod={'SBB_Body': (0.35, 0.1)},
                    sockets={'LoadSocket': (0.0, 0.0, 0.9)})


def build_sb_structure():
    L, B, H = 14.4, 12.0, 1.8
    xs = (-5.4, -1.8, 1.8, 5.4)

    def web(w):
        for x in xs:
            web_floor_y(w, -B / 2, -0.01, x, 0.0, H)
            web_floor_y(w, 0.01, B / 2, x, 0.0, H)

    def girder(w):
        web_floor_x(w, -L / 2, L / 2, 0.0, 0.0, H)
    holes = [(x, y, H / 2) for x in xs for y in (-4.2, -1.8, 1.8, 4.2)]
    holes_g = [(x, 0.0, H / 2) for x in (-3.6, 0.0, 3.6)]
    body = K.join([holed('SBS_Floors', web, holes, 'x', 1.0, 0.6),
                   holed('SBS_Girder', girder, holes_g, 'y', 1.0, 0.6)], 'SBS_Webs')

    def f(p):
        for x in xs:
            for z in (0.0, H - 0.015):
                p.box((x, 0, z + 0.0075), (0.15, B, 0.015), 'Inner')
        for z in (0.0, H - 0.015):
            p.box((0, 0, z + 0.0075), (L, 0.20, 0.015), 'Inner')
        for x in xs:                                                          # lugs on the floors' top
            for y in (-3.0, 3.0):
                if abs(x) > 3:
                    lug(p, x, y, H)
        for y in (-B / 2 + 0.3, B / 2 - 0.3):                                 # temporary edge braces
            p.box((0, y, H - 0.3), (L * 0.95, 0.08, 0.08), 'Mark')
    flanges = mk('SBS_Flanges', f)
    return KM.Piece('SB_Structure', 'fixed', {None: [body, flanges]}, levels=3,
                    lod={'SBS_Webs': (0.4, 0.15), 'SBS_Flanges': (0.4, 0.15)}, sockets={'LoadSocket': (0.0, 0.0, H)})


def build_sb_tanktop():
    L, B, T = 14.4, 12.0, 0.013
    manholes = [(x, y, T / 2) for x in (-4.8, 0.0, 4.8) for y in (-3.0, 3.0)]

    def deck(w):
        for sx in (-1, 1):
            for i in range(6):
                plate(w, sx * L / 4, -B / 2 + 2.0 * (i + 0.5), 0, L / 2 - 0.002, 2.0 - 0.002, T, 'Shell')
    body = holed('SBT_Deck', deck, manholes, 'z', 0.6, 0.4)

    def f(p):
        for i in range(1, 6):
            bead_x(p, -L / 2, L / 2, -B / 2 + 2.0 * i, T, w=0.03)
        bead_y(p, -B / 2, B / 2, 0.0, T, w=0.03)
        for sx in (-1, 1):
            for k in range(16):
                y = -B / 2 + B / 16 * (k + 0.5)
                if min(abs(y - m[1]) for m in manholes) < 0.45:
                    continue
                bulb_flat_x(p, sx * L / 4 - L / 4 + 0.05, sx * L / 4 + L / 4 - 0.05, y, T, h=0.25)
        for x, y, _ in manholes:
            p.lathe([(T, 0.33), (T + 0.03, 0.33), (T + 0.03, 0.31), (T, 0.31)], 20, 'Edge', center=(x, y, 0), axis='Z')
        for x in (-4.8, -2.4, 0.0, 2.4, 4.8):
            tee_y(p, -B / 2 + 0.1, B / 2 - 0.1, x + 1.2, T, 0.45)
        for x in (-5.4, 5.4):
            for y in (-4.5, 4.5):
                lug(p, x, y, 0.48)
    top = mk('SBT_Stiff', f)
    return KM.Piece('SB_TankTop', 'fixed', {None: [body, top]}, levels=3,
                    lod={'SBT_Deck': (0.5, 0.2), 'SBT_Stiff': (0.35, 0.1)}, sockets={'LoadSocket': (0.0, 0.0, 0.6)})


def build_block():
    L, B, H, T = 14.4, 12.0, 1.8, 0.013
    manholes = [(x, y, H - T / 2) for x in (-4.8, 0.0, 4.8) for y in (-3.0, 3.0)]

    def shell(w):
        plate(w, 0, 0, 0, L, B, 0.016, 'Shell')                              # bottom shell
        for sx in (-1, 1):                                                    # side girders / margin plates close the ends
            w.box((sx * (L / 2 - 0.006), 0, H / 2), (0.012, B, H), 'Shell')
        for sy in (-1, 1):
            w.box((0, sy * (B / 2 - 0.006), H / 2), (L, 0.012, H), 'Shell')
        plate(w, 0, 0, H - T, L, B, T, 'Shell')                              # tank top
    body = holed('BLK_Shell', shell, manholes, 'z', 0.6, 0.4)

    def f(p):
        for i in range(1, 6):
            bead_x(p, -L / 2, L / 2, -B / 2 + 2.0 * i, H, w=0.03)
        bead_y(p, -B / 2, B / 2, 0.0, H, w=0.03)
        for x, y, _ in manholes:                                              # bolted manhole covers
            p.lathe([(H, 0.0), (H, 0.36), (H + 0.02, 0.36), (H + 0.02, 0.0)], 20, 'Mark',
                    center=(x, y, 0), axis='Z')
        for sx in (-1, 1):                                                    # sounding / air pipes
            for y in (-5.0, -1.0, 1.0, 5.0):
                p.cylinder((sx * 6.6, y, H), (sx * 6.6, y, H + 0.9), 0.045, 'Pipe', n=10)
                p.lathe([(H + 0.85, 0.0), (H + 0.85, 0.08), (H + 0.95, 0.08), (H + 0.95, 0.0)], 12, 'Pipe',
                        center=(sx * 6.6, y, 0), axis='Z')
        for y in (-0.6, 0.6):                                                 # a pipe run on supports
            p.cylinder((-6.8, y, H + 0.35), (6.8, y, H + 0.35), 0.11, 'Pipe', n=14)
            for x in (-6.0, -3.0, 0.0, 3.0, 6.0):
                p.box((x, y, H + 0.12), (0.1, 0.3, 0.24), 'Galv')
                p.lathe([(-0.02, 0.0), (-0.02, 0.17), (0.02, 0.17), (0.02, 0.0)], 14, 'Galv',
                        center=(x + 1.5, y, H + 0.35), axis='X')
        for x in (-5.4, 5.4):
            for y in (-4.2, 4.2):
                lug(p, x, y, H)
        for x in (-L / 2 + 0.2, L / 2 - 0.2):                                 # painted centre / frame marks
            p.box((x, 0, H + 0.001), (0.02, B * 0.95, 0.002), 'Chalk')
        p.box((0, 0, H + 0.001), (L * 0.95, 0.02, 0.002), 'Chalk')
        for sy in (-1, 1):                                                    # outside: longitudinal stiffening seen
            for x in (-4.8, -2.4, 0.0, 2.4, 4.8):                             # through the open lightening holes is
                p.box((x, sy * (B / 2 + 0.002), H / 2), (0.02, 0.004, H - 0.1), 'Weld')   # skipped: seams only
    top = mk('BLK_Outfit', f)
    return KM.Piece('Block_DoubleBottom', 'fixed', {None: [body, top]}, levels=3,
                    lod={'BLK_Shell': (0.5, 0.25), 'BLK_Outfit': (0.4, None)}, sockets={'LoadSocket': (0.0, 0.0, H)})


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
    return KM.Piece('Kit_Brackets', 'fixed', {None: [body]}, levels=3, lod={'KB_Body': (0.5, 0.15)},
                    sockets={'LoadSocket': (0.0, 0.0, 0.9)})


def build_kit_pipes():
    def f(p):
        for x in (-2.6, 0.0, 2.6):                                            # rack bents
            for y in (-0.6, 0.6):
                p.box((x, y, 0.55), (0.1, 0.1, 1.1), 'Frame')
            for z in (0.15, 0.6, 1.05):
                p.box((x, 0, z), (0.12, 1.3, 0.08), 'Frame')
        p.box((0, -0.6, 0.15), (5.4, 0.08, 0.08), 'Frame')
        p.box((0, 0.6, 0.15), (5.4, 0.08, 0.08), 'Frame')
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
    body = mk('KP_Body', f)
    return KM.Piece('Kit_Pipes', 'fixed', {None: [body]}, levels=3, lod={'KP_Body': (0.4, 0.12)},
                    sockets={'LoadSocket': (0.0, 0.0, 1.1)})


BUILDERS = [build_cut_plate, build_panel_stiffened, build_panel_web, build_part_shell, build_part_floors,
            build_part_girder, build_part_tanktop, build_sb_bottom, build_sb_structure, build_sb_tanktop,
            build_block, build_kit_brackets, build_kit_pipes]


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
    cam = KM.camera(scene, 'PreviewCam', (40.0, cy - 75.0, 55.0), (0.0, cy, 0.0), lens=45)
    KM.render(scene, cam, path, res=(1800, 1200), samples=48)


def export_one_by_one(pieces):
    for pc in pieces:
        root = KM.rig(pc)
        K.export_fbx(root, os.path.join(OUT_DIR, f'{pc.name}.fbx'))
        for o in root.children_recursive:
            if o.name in pc.sockets:
                o.name = f'{pc.name}_{o.name}'


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--look', action='store_true', help='render the source materials, no bake / export')
    ap.add_argument('--only', default='')
    args = ap.parse_args(argv)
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
    pieces = build_pieces(only)
    if args.look:
        preview(pieces, os.path.join(PREVIEW_DIR, 'ship_stages_look.png'))
        print(f'[ship stages] look in {time.time() - t0:.1f}s')
        return
    out = OUT_DIR if not only else os.path.join(BUILD_DIR, 'ShipStages_test')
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
        export_one_by_one(pieces)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{PREFIX}.blend'))
    print(f'[ship stages] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
