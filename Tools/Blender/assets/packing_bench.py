"""
SimuLean asset: packing bench -- the fulfilment centre's packing place (a MultiServer slot or a single-line
PickingStation).  Derived from assembly_bench.py (the profile bench: worktop 0.90, rear uprights, light bar, monitor,
scanner) as the post-frame benches of parcel packing areas: a light laminate worktop with a flush scale, an upper
shelf at 1.70, a screen, a label printer, a hand scanner, a tape dispenser.

    --variant multi    (default) PackingBench: multi-line orders.  Carton stock under the top (flat blanks of three
                       sizes), a void-fill dispenser on the shelf, a waste bin, and the push-off plate on the back edge:
                       a gravity roller plate falling from the worktop to the carton line behind the bench, over which
                       the packer slides the packed carton (Path_Push_1..3) -- he never walks round the bench.
    --variant single   PackingBenchSingle: single-line orders.  A roll of mailer bags under the shelf, a bin of bags
                       under the top, no push-off (the operator carries the bag to the line behind him).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/packing_bench.py -- [--variant multi|single] [--look]
            [--quick] [--bake 2048] [--save 1024] [--out DIR]

Outputs
    Assets/SimuLean.Unity/Art/Models/<PackingBench|PackingBenchSingle>/<name>.fbx   (+ 5 PNG maps)
    Tools/Blender/build/<name>.blend

Specs: Tools/Blender/specs/PackingBench.json (1.8 x 0.9, worktop 0.90, shelf 1.70, the push-off sockets) and
PackingBenchSingle.json (no plate: 0.9 deep; the work place by the bag roll, x -0.45).  The carton line behind it is
0.76 wide (650 between frames, 55 mm frames: the carton lanes Unity generates).
Real-world reference: packing benches of parcel / e-commerce packing areas (pack photos 31, 32): round-tube post
frames with perforated gusset plates, a light wooden worktop, an upper shelf with the screen and the printer, the
take-away roller conveyor right behind the bench.  Library palette: light-grey posts, birch laminate, graphite
accents, orange details.

Model frame: authored front = -Y (the packer's side), flow along +X, +Z up; exported turned 180 deg
(station_parts.STATION_TURN), so Unity (x, y, z) = authored (x, z, y): front on Unity -Z, flow along Unity +X.  Origin
on the floor at the bench centre.  Coordinates below are Unity ones (x along the bench, y up, z to the back).

Hierarchy (every name is a bare Transform with <name>_LOD0/1/2 meshes under it):
    PackingBench            root, on the floor at the bench centre
    |- Body                 frame, worktop, scale, shelf, screen, printer, consumables, push-off plate (static)
    |- Place_Occupant_Stand_0           on the scale, where the order is packed (0, 0.90, 0); single: by the bag (-0.45, 0.90, 0)
    |- Place_Staff_Work_0          where the packer stands (0, 0, -0.75); single: (-0.80, 0, -0.75)
    '- Path_Push_1..3       (multi) the push: Place_Occupant_Stand_0 -> the worktop's back edge (0, 0.90, 0.45) -> over the plate
                            to the carton line's centre (0, 0.85, 1.10); the plate ends at the line's near frame (0.72)
"""

import os
import sys
import math
import argparse

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import Part, finish       # noqa: E402
import station_parts as SP                  # noqa: E402

SPEC = 'PackingBench'
NAMES = {'multi': 'PackingBench', 'single': 'PackingBenchSingle'}


def _uz(key, spec=SPEC):
    x, y, z = L.socket(spec, key)
    return (x, z, y)


WORKS = {v: _uz('Place_Occupant_Stand_0', n) for v, n in NAMES.items()}     # per variant: the multi bench's spec, the single's
STAFFS = {v: _uz('Place_Staff_Work_0', n) for v, n in NAMES.items()}
WORK, STAFF = WORKS['multi'], STAFFS['multi']
PUSH = [_uz(f'Path_Push_{i}') for i in (1, 2, 3)]
LINE_W = 0.76                                                   # the carton line behind the bench (650 between frames)
HX = L.value(SPEC, 'length') / 2
HY = L.value(SPEC, 'depth') / 2
TOP_Z = L.value(SPEC, 'worktop')
SHELF_Z = L.value(SPEC, 'shelf')
FRAME_Z = L.load_spec(SPEC)['size'][1]       # post tops
PLATE_L = L.value(SPEC, 'plate_length')
Y0, Y1 = -HY, HY

TR = 0.03                                    # post tube radius
POST_X = HX - 0.07
POST_Y = (Y0 + 0.07, Y1 - 0.06)
SCALE = 0.25                                 # half the scale plate
PLATE_HW = 0.30                              # half the push-off plate's width
PLATE_Y = (PUSH[1][1], PUSH[1][1] + PLATE_L)
SHELF_Y = (Y1 - 0.40, Y1 - 0.01)

MATS = {}


def build_materials():
    MATS.update({
        'Post': M.paint('Post', (0.42, 0.43, 0.44), rough=0.38, wear=0.3, dirt=0.5),
        'Top': M.paint('Top', (0.62, 0.48, 0.31), rough=0.55, wear=0.15, dirt=0.5),
        'Ply': M.paint('Ply', (0.46, 0.33, 0.18), rough=0.7, wear=0.1, dirt=0.4),
        'Steel': M.dark_steel('Steel', color=(0.58, 0.59, 0.60), rough=0.3, metal=0.9),
        'Roller': M.dark_steel('Roller', color=(0.62, 0.63, 0.64), rough=0.25, metal=0.95),
        'Frame': M.paint('Frame', (0.028, 0.030, 0.033), rough=0.45, wear=0.4),
        'Panel': M.paint('Panel', (0.62, 0.63, 0.61), rough=0.42, wear=0.25, dirt=0.6),
        'Orange': M.paint('Orange', (0.85, 0.20, 0.01), rough=0.32, wear=0.35),
        'Yellow': M.paint('Yellow', (0.95, 0.70, 0.02), rough=0.4, wear=0.3),
        'Black': M.plastic('Black'),
        'Edge': M.plastic('Edge', color=(0.02, 0.02, 0.022), rough=0.6),
        'Bin': M.plastic('Bin', color=(0.20, 0.21, 0.22), rough=0.6),
        'Light': M.lens('Light', (0.92, 0.95, 1.0)),
        'Screen': M.lens('Screen', (0.10, 0.25, 0.40)),
        'Digits': M.lens('Digits', (0.30, 0.95, 0.35)),
        'Label': M.paint('Label', (0.80, 0.80, 0.78), rough=0.6, wear=0.0, dirt=0.3),
        'Cardboard': M.paint('Cardboard', (0.45, 0.30, 0.16), rough=0.8, wear=0.0, dirt=0.4),
        'Paper': M.paint('Paper', (0.55, 0.42, 0.26), rough=0.85, wear=0.0, dirt=0.2),
        'Bag': M.plastic('Bag', color=(0.55, 0.56, 0.58), rough=0.35),
        'Tape': M.plastic('Tape', color=(0.55, 0.42, 0.22), rough=0.3),
    })


def tube(p, a, b, r=TR, mat='Post', n=12):
    p.cylinder(a, b, r, mat, n=n)


def gusset(p, x, y, z, sx, sy, face='x'):
    """Perforated gusset plate (the post frame's bracket): a flat plate with two through-hole marks."""
    t = 0.006
    if face == 'x':                      # plate in the YZ plane beside a post, reaching sy along y
        y0, y1 = sorted((y, y + sy * 0.16))
        p.box_minmax((x - t / 2, y0, z - 0.12), (x + t / 2, y1, z), 'Post')
        for k, dz in ((0.05, -0.04), (0.10, -0.08)):
            yc = y + sy * k
            with p.no_bevel():
                p.cylinder((x - t / 2 - 0.001, yc, z + dz), (x + t / 2 + 0.001, yc, z + dz), 0.016, 'Edge', n=10)
    else:                                # plate in the XZ plane, reaching sx along x
        x0, x1 = sorted((x, x + sx * 0.16))
        p.box_minmax((x0, y - t / 2, z - 0.12), (x1, y + t / 2, z), 'Post')
        for k, dz in ((0.05, -0.04), (0.10, -0.08)):
            xc = x + sx * k
            with p.no_bevel():
                p.cylinder((xc, y - t / 2 - 0.001, z + dz), (xc, y + t / 2 + 0.001, z + dz), 0.016, 'Edge', n=10)


def frame(p):
    """Round-tube post frame: rear posts to the top, front legs to the worktop, side and long rails, the lower
    shelf, levelling feet, gussets under the worktop and the upper shelf, the top crossbar."""
    for sx in (-1, 1):
        x = sx * POST_X
        tube(p, (x, POST_Y[1], 0.03), (x, POST_Y[1], FRAME_Z - 0.01))                            # rear post
        p.cylinder((x, POST_Y[1], FRAME_Z - 0.01), (x, POST_Y[1], FRAME_Z), TR + 0.002, 'Edge', n=12)   # cap
        tube(p, (x, POST_Y[0], 0.03), (x, POST_Y[0], TOP_Z - 0.06))                              # front leg
        for y in POST_Y:
            with p.no_bevel():
                p.cylinder((x, y, 0.0), (x, y, 0.03), TR + 0.012, 'Black', n=10)                 # foot
        tube(p, (x, POST_Y[0], 0.16), (x, POST_Y[1], 0.16), 0.02)                                # side rails
        p.box_minmax((x - 0.025, POST_Y[0] - 0.03, TOP_Z - 0.09), (x + 0.025, POST_Y[1] + 0.03, TOP_Z - 0.03),
                     'Post')                                                                    # top side rail
        gusset(p, x - sx * 0.035, POST_Y[1] - 0.02, SHELF_Z - 0.025, 0, -1)                     # shelf bracket
        gusset(p, x - sx * 0.035, POST_Y[0] + 0.02, TOP_Z - 0.09, 0, 1)
    for y in POST_Y:                                                                            # long rails
        p.box_minmax((-POST_X, y - 0.025, TOP_Z - 0.09), (POST_X, y + 0.025, TOP_Z - 0.03), 'Post')
    tube(p, (-POST_X, POST_Y[1], 0.16), (POST_X, POST_Y[1], 0.16), 0.02)
    tube(p, (-POST_X, POST_Y[1], FRAME_Z - 0.06), (POST_X, POST_Y[1], FRAME_Z - 0.06), 0.022)    # top crossbar
    p.box_minmax((-POST_X + TR, POST_Y[0] + 0.02, 0.14), (POST_X - TR, POST_Y[1] - 0.02, 0.16), 'Ply')   # lower shelf


def worktop(p, variant):
    """Laminate worktop with a flush scale plate at the work place, ply edges, the scale's display on the front
    edge, a hand-scanner holster and (multi) a tape dispenser."""
    z0, z1 = TOP_Z - 0.03, TOP_Z
    wx, wy = WORKS[variant][0], WORKS[variant][1]
    g = 0.008                                                     # gap round the scale plate
    s = SCALE + g
    for lo, hi in (((-HX, Y0), (HX, wy - s)), ((-HX, wy + s), (HX, Y1)), ((-HX, wy - s), (wx - s, wy + s)),
                   ((wx + s, wy - s), (HX, wy + s))):
        p.box_minmax((lo[0], lo[1], z0 + 0.003), (hi[0], hi[1], z1), 'Top')
    p.box_minmax((-HX + 0.002, Y0 + 0.002, z0), (HX - 0.002, Y1 - 0.002, z0 + 0.003), 'Ply')     # ply edge band
    p.box_minmax((wx - s, wy - s, z0 - 0.04), (wx + s, wy + s, z0 + 0.003), 'Frame')            # scale body
    p.box_minmax((wx - SCALE, wy - SCALE, z1 - 0.006), (wx + SCALE, wy + SCALE, z1), 'Steel')   # weighing plate
    # scale display set in under the worktop's front overhang (the bench keeps its 0.9 depth)
    dx = 0.42 if variant == 'multi' else wx + 0.33
    p.box_minmax((dx - 0.09, Y0 + 0.004, z0 - 0.065), (dx + 0.09, Y0 + 0.04, z0), 'Black')
    p.box_minmax((dx - 0.075, Y0 + 0.001, z0 - 0.05), (dx + 0.03, Y0 + 0.004, z0 - 0.015), 'Digits')
    p.cylinder((dx + 0.055, Y0 + 0.004, z0 - 0.032), (dx + 0.055, Y0 - 0.0, z0 - 0.032), 0.009, 'Orange', n=10)
    # hand scanner in a cradle standing on the worktop, front right
    hx, hy = 0.74, Y0 + 0.12
    p.box_minmax((hx - 0.05, hy - 0.06, z1), (hx + 0.05, hy + 0.06, z1 + 0.02), 'Black')
    p.box_minmax((hx - 0.02, hy + 0.02, z1 + 0.02), (hx + 0.02, hy + 0.05, z1 + 0.09), 'Black')
    p.box_minmax((hx - 0.03, hy - 0.04, z1 + 0.02), (hx + 0.03, hy + 0.02, z1 + 0.15), 'Yellow')    # grip
    p.box_minmax((hx - 0.035, hy - 0.10, z1 + 0.13), (hx + 0.035, hy + 0.03, z1 + 0.18), 'Yellow')   # head
    p.box_minmax((hx - 0.03, hy - 0.102, z1 + 0.14), (hx + 0.03, hy - 0.10, z1 + 0.17), 'Black')     # window
    if variant != 'multi':                       # self-sealing bags: no tape
        return
    # tape dispenser on the worktop, left front
    tx, ty = -0.62, Y0 + 0.20
    p.box_minmax((tx - 0.07, ty - 0.14, z1), (tx + 0.07, ty + 0.10, z1 + 0.05), 'Frame')
    p.box_minmax((tx - 0.06, ty - 0.16, z1 + 0.03), (tx + 0.06, ty - 0.13, z1 + 0.09), 'Steel')  # blade
    p.cylinder((tx - 0.03, ty, z1 + 0.11), (tx + 0.03, ty, z1 + 0.11), 0.06, 'Tape', n=16)
    p.cylinder((tx - 0.032, ty, z1 + 0.11), (tx + 0.032, ty, z1 + 0.11), 0.035, 'Frame', n=12)


def shelf_and_tools(p):
    """Upper shelf with a front lip and the light bar under it; the screen on an arm from the right post, the label
    printer on the worktop's right rear."""
    p.box_minmax((-HX + 0.02, SHELF_Y[0], SHELF_Z - 0.025), (HX - 0.02, SHELF_Y[1], SHELF_Z), 'Top')
    p.box_minmax((-HX + 0.02, SHELF_Y[0] - 0.004, SHELF_Z - 0.025), (HX - 0.02, SHELF_Y[0], SHELF_Z + 0.01), 'Ply')
    p.box_minmax((-0.70, SHELF_Y[0] + 0.01, SHELF_Z - 0.06), (0.70, SHELF_Y[0] + 0.07, SHELF_Z - 0.025), 'Panel')
    p.box_minmax((-0.68, SHELF_Y[0] + 0.02, SHELF_Z - 0.063), (0.68, SHELF_Y[0] + 0.06, SHELF_Z - 0.06), 'Light')
    # screen: arm from the right rear post, the monitor facing the packer, right of the push lane
    x = POST_X
    sy, sz = SHELF_Y[0] - 0.02, 1.36
    p.box_minmax((0.56, POST_Y[1] - 0.02, sz - 0.02), (x - TR, POST_Y[1] + 0.02, sz + 0.02), 'Post')     # arm
    p.box_minmax((0.54, sy + 0.03, sz - 0.02), (0.58, POST_Y[1] - 0.02, sz + 0.02), 'Post')
    p.box_minmax((0.36, sy - 0.01, sz - 0.14), (0.76, sy + 0.03, sz + 0.13), 'Black')
    p.box_minmax((0.375, sy - 0.014, sz - 0.125), (0.745, sy - 0.01, sz + 0.115), 'Screen')
    # label printer on the worktop, right rear, a label coming out of its front
    px0, px1, py0, py1 = 0.50, 0.76, SHELF_Y[0] + 0.02, Y1 - 0.06
    p.box_minmax((px0, py0, TOP_Z), (px1, py1, TOP_Z + 0.19), 'Panel')
    p.box_minmax((px0 - 0.004, py0 - 0.004, TOP_Z + 0.15), (px1 + 0.004, py1 + 0.004, TOP_Z + 0.21), 'Frame')
    p.box_minmax((px0 + 0.03, py0 - 0.006, TOP_Z + 0.08), (px1 - 0.03, py0, TOP_Z + 0.10), 'Black')    # slot
    with p.no_bevel():
        p.box_minmax((px0 + 0.06, py0 - 0.07, TOP_Z + 0.085), (px1 - 0.06, py0 - 0.006, TOP_Z + 0.088), 'Label')
    p.box_minmax((px0 + 0.02, py0 - 0.006, TOP_Z + 0.12), (px0 + 0.06, py0, TOP_Z + 0.14), 'Digits')   # status


def multi_consumables(p):
    """Carton stock under the top (flat blanks of three sizes on edge between dividers), a waste bin, and the
    void-fill dispenser on the shelf with its paper chute."""
    z = 0.16
    for (x0, x1, h, w) in ((-0.80, -0.68, 0.62, 0.62), (-0.64, -0.55, 0.52, 0.52), (-0.51, -0.44, 0.42, 0.44)):
        with p.no_bevel():
            for k in range(3):
                xa = x0 + k * (x1 - x0) / 3
                p.box_minmax((xa + 0.004, -w / 2 + 0.02 * k, z), (xa + (x1 - x0) / 3, w / 2, z + h - 0.01 * k),
                             'Cardboard')
        p.box_minmax((x1 + 0.005, -0.30, z), (x1 + 0.015, 0.30, z + 0.25), 'Panel')             # divider
    # waste bin under the right of the top
    bx0, bx1, by0, by1 = 0.30, 0.68, -0.22, 0.20
    t = 0.01
    for lo, hi in (((bx0, by0), (bx1, by0 + t)), ((bx0, by1 - t), (bx1, by1)), ((bx0, by0), (bx0 + t, by1)),
                   ((bx1 - t, by0), (bx1, by1))):
        p.box_minmax((lo[0], lo[1], z), (hi[0], hi[1], z + 0.50), 'Bin')
    p.box_minmax((bx0 + t, by0 + t, z), (bx1 - t, by1 - t, z + 0.03), 'Bin')
    p.box_minmax((bx0 - 0.004, by0 - 0.004, z + 0.47), (bx1 + 0.004, by1 + 0.004, z + 0.50), 'Edge')    # bag rim
    with p.no_bevel():
        p.box_minmax((bx0 + 0.05, by0 + 0.05, z + 0.03), (bx1 - 0.08, by1 - 0.06, z + 0.22), 'Cardboard')
    # void-fill dispenser on the shelf (left): housing, paper roll behind, chute down to the worktop
    vx0, vx1 = -0.80, -0.46
    vy0, vy1 = SHELF_Y[0] + 0.02, SHELF_Y[1] - 0.02
    p.box_minmax((vx0, vy0, SHELF_Z), (vx1, vy1, SHELF_Z + 0.20), 'Panel')
    p.box_minmax((vx0 - 0.004, vy0 - 0.004, SHELF_Z + 0.17), (vx1 + 0.004, vy1 + 0.004, SHELF_Z + 0.21), 'Orange')
    p.box_minmax((vx0 + 0.03, vy0 - 0.006, SHELF_Z + 0.06), (vx0 + 0.09, vy0, SHELF_Z + 0.12), 'Black')   # buttons
    cx = (vx0 + vx1) / 2
    path = [(cx, vy0 + 0.04, SHELF_Z - 0.01), (cx, vy0 - 0.06, SHELF_Z - 0.12), (cx, vy0 - 0.12, SHELF_Z - 0.32)]
    p.sweep(path, [(-0.07, -0.025), (0.07, -0.025), (0.07, 0.025), (-0.07, 0.025)], 'Frame')
    with p.no_bevel():
        p.sweep([(cx, vy0 - 0.12, SHELF_Z - 0.32), (cx, vy0 - 0.15, SHELF_Z - 0.45), (cx + 0.02, vy0 - 0.14,
                 SHELF_Z - 0.55)], [(-0.05, -0.012), (0.05, -0.012), (0.05, 0.012), (-0.05, 0.012)], 'Paper')
        p.box_minmax((cx - 0.10, -0.05, TOP_Z), (cx + 0.12, 0.12, TOP_Z + 0.06), 'Paper')   # cushions ready


def single_consumables(p):
    """A roll of mailer bags under the shelf (left) with the next bag hanging from it, a stack of flat bags on the
    worktop, a bin of bags on the lower shelf."""
    rx0, rx1 = -0.80, -0.36
    ry, rz, rr = SHELF_Y[0] + 0.16, SHELF_Z - 0.20, 0.10
    for x in (rx0 - 0.02, rx1 + 0.02):
        p.box_minmax((x - 0.008, ry - 0.05, rz - 0.02), (x + 0.008, ry + 0.05, SHELF_Z - 0.025), 'Post')     # hanger
    p.cylinder((rx0 - 0.03, ry, rz), (rx1 + 0.03, ry, rz), 0.012, 'Steel', n=8)                          # spindle
    p.cylinder((rx0, ry, rz), (rx1, ry, rz), rr, 'Bag', n=20)
    with p.no_bevel():
        p.box_minmax((rx0 + 0.02, ry - rr - 0.003, rz - 0.34), (rx1 - 0.02, ry - rr, rz), 'Bag')           # bag
        p.box_minmax((rx0 + 0.02, ry - rr - 0.005, rz - 0.10), (rx1 - 0.02, ry - rr - 0.003, rz - 0.085), 'Edge')
        for k in range(6):                                                                              # flat bags
            p.box_minmax((-0.05 + k * 0.004, 0.02 + k * 0.003, TOP_Z + k * 0.004), (0.31 + k * 0.004,
                         0.32 + k * 0.003, TOP_Z + (k + 1) * 0.004 - 0.0005), 'Bag')
    # bag bin on the lower shelf
    z = 0.16
    bx0, bx1, by0, by1 = -0.78, -0.18, -0.25, 0.25
    t = 0.01
    for lo, hi in (((bx0, by0), (bx1, by0 + t)), ((bx0, by1 - t), (bx1, by1)), ((bx0, by0), (bx0 + t, by1)),
                   ((bx1 - t, by0), (bx1, by1))):
        p.box_minmax((lo[0], lo[1], z), (hi[0], hi[1], z + 0.30), 'Bin')
    with p.no_bevel():
        p.box_minmax((bx0 + t, by0 + t, z), (bx1 - t, by1 - t, z + 0.24), 'Bag')
    # waste bin under the right of the top
    bx0, bx1 = 0.30, 0.68
    for lo, hi in (((bx0, by0), (bx1, by0 + t)), ((bx0, by1 - t), (bx1, by1)), ((bx0, by0), (bx0 + t, by1)),
                   ((bx1 - t, by0), (bx1, by1))):
        p.box_minmax((lo[0], lo[1], z), (hi[0], hi[1], z + 0.50), 'Bin')
    p.box_minmax((bx0 - 0.004, by0 - 0.004, z + 0.47), (bx1 + 0.004, by1 + 0.004, z + 0.50), 'Edge')


def push_off(p):
    """Gravity roller plate on the back edge: a stainless transition lip from the worktop, rollers whose tops follow
    the push path down towards the line, side channels with low guides, two cantilever brackets from the rear
    long rail."""
    (_, ya, za), (_, yc, zc) = PUSH[1], PUSH[2]
    slope = (zc - za) / (yc - ya)

    def top(y):
        return za + slope * (y - ya)
    y0, y1 = PLATE_Y
    rr, pitch = 0.022, 0.053
    hw = PLATE_HW
    sec = [(-0.012, -0.06), (0.012, -0.06), (0.012, 0.012), (-0.012, 0.012)]
    for sx in (-1, 1):
        x = sx * (hw + 0.012)
        p.sweep([(x, y0 + 0.01, top(y0 + 0.01) - 0.012), (x, y1 - 0.008, top(y1 - 0.008) - 0.012)], sec, 'Frame', side=(1, 0, 0))
        p.sweep([(x + sx * 0.004, y0 + 0.03, top(y0 + 0.03) + 0.03), (x + sx * 0.004, y1 - 0.01,
                 top(y1 - 0.01) + 0.03)], [(-0.006, -0.012), (0.006, -0.012), (0.006, 0.012), (-0.006, 0.012)],
                'Alu' if 'Alu' in MATS else 'Steel', side=(1, 0, 0))                          # guide rail
        p.box_minmax((x - 0.006, y0 + 0.04, top(y0 + 0.04)), (x + 0.006, y0 + 0.06, top(y0 + 0.04) + 0.03),
                     'Steel')                                                                 # guide post
        p.box_minmax((x - 0.006, y1 - 0.04, top(y1 - 0.04)), (x + 0.006, y1 - 0.02, top(y1 - 0.04) + 0.03),
                     'Steel')
        # bracket from under the worktop's rear rail
        p.sweep([(x, POST_Y[1] - 0.02, TOP_Z - 0.09), (x, y1 - 0.03, top(y1 - 0.03) - 0.07)],
                [(-0.01, -0.02), (0.01, -0.02), (0.01, 0.02), (-0.01, 0.02)], 'Post', side=(1, 0, 0))
    p.box_minmax((-hw, y0 - 0.004, top(y0) - 0.012), (hw, y0 + 0.02, TOP_Z - 0.0005), 'Steel')        # lip
    n = int((y1 - y0 - 0.03) / pitch) + 1
    with p.no_bevel():
        for i in range(n):
            y = y0 + 0.03 + i * pitch
            if y + rr > y1 - 0.002:
                break
            p.cylinder((-hw, y, top(y) - rr), (hw, y, top(y) - rr), rr, 'Roller', n=10)


def build_body(variant):
    def f(p):
        frame(p)
        worktop(p, variant)
        shelf_and_tools(p)
        if variant == 'multi':
            multi_consumables(p)
            push_off(p)
        else:
            single_consumables(p)
    return mk('Body', f)


def mk(name, fn, bevel=0.003, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    return ob


def build_bench(variant='multi'):
    build_materials()
    return [build_body(variant)]


def body_proxy(variant):
    """LOD2 (decimation cannot take the many separate parts below a few hundred triangles): posts, worktop, shelf,
    screen, printer, consumables, plate as plain boxes."""
    def f():
        boxes = []
        for sx in (-1, 1):
            x = sx * POST_X
            boxes += [((x - TR, POST_Y[1] - TR, 0.0), (x + TR, POST_Y[1] + TR, FRAME_Z), 'Post'),
                      ((x - TR, POST_Y[0] - TR, 0.0), (x + TR, POST_Y[0] + TR, TOP_Z - 0.03), 'Post')]
        boxes += [((-HX, Y0, TOP_Z - 0.03), (HX, Y1, TOP_Z), 'Top'),
                  ((WORKS[variant][0] - SCALE, WORKS[variant][1] - SCALE, TOP_Z),
                   (WORKS[variant][0] + SCALE, WORKS[variant][1] + SCALE, TOP_Z + 0.002), 'Steel'),
                  ((-POST_X, POST_Y[0], 0.13), (POST_X, POST_Y[1], 0.16), 'Ply'),
                  ((-POST_X, POST_Y[1] - 0.02, FRAME_Z - 0.08), (POST_X, POST_Y[1] + 0.02, FRAME_Z - 0.04), 'Post'),
                  ((-HX + 0.02, SHELF_Y[0], SHELF_Z - 0.03), (HX - 0.02, SHELF_Y[1], SHELF_Z), 'Top'),
                  ((-0.70, SHELF_Y[0] + 0.01, SHELF_Z - 0.065), (0.70, SHELF_Y[0] + 0.07, SHELF_Z - 0.03), 'Light'),
                  ((0.36, SHELF_Y[0] - 0.03, 1.22), (0.76, SHELF_Y[0] + 0.01, 1.49), 'Screen'),
                  ((0.50, SHELF_Y[0] + 0.02, TOP_Z), (0.76, Y1 - 0.06, TOP_Z + 0.21), 'Panel'),
                  ((0.30, -0.22, 0.16), (0.68, 0.20, 0.66), 'Bin')]
        if variant == 'multi':
            (_, ya, za), (_, yc, zc) = PUSH[1], PUSH[2]
            z1 = za + (zc - za) * PLATE_L / (yc - ya)
            boxes += [((-0.80, -0.31, 0.16), (-0.44, 0.31, 0.76), 'Cardboard'),
                      ((-0.80, SHELF_Y[0] + 0.02, SHELF_Z), (-0.46, SHELF_Y[1] - 0.02, SHELF_Z + 0.21), 'Panel'),
                      ((-PLATE_HW - 0.024, PLATE_Y[0], z1 - 0.06), (PLATE_HW + 0.024, PLATE_Y[1], TOP_Z), 'Roller')]
        else:
            boxes += [((-0.80, SHELF_Y[0] + 0.06, SHELF_Z - 0.30), (-0.36, SHELF_Y[0] + 0.26, SHELF_Z - 0.10), 'Bag'),
                      ((-0.78, -0.25, 0.16), (-0.18, 0.25, 0.46), 'Bin')]
        p = Part('Body_P2')
        for lo, hi, mat in boxes:
            p.box_minmax(lo, hi, mat)
        ob = p.build(MATS)
        finish(ob, 0.0, 1, 40, 40)
        return {('Body', 2): ob}
    return f


def nodes(variant, name):
    n = {'Body': ((0, 0, 0), name), 'Place_Occupant_Stand_0': (WORKS[variant], name), 'Place_Staff_Work_0': (STAFFS[variant], name)}
    if variant == 'multi':
        n.update({f'Path_Push_{i + 1}': (PUSH[i], name) for i in range(3)})
    return n


def preview_for(variant):
    def preview(lods):
        import numpy as np
        lod0 = [ls[0] for ls in lods.values()]
        lo, hi = L.bounds(lod0)
        vals = {'length': float(hi[0] - lo[0]), 'depth': 2 * HY,
                'worktop': TOP_Z, 'shelf': SHELF_Z}
        info = [f'bounding box authored x {lo[0]:+.3f} .. {hi[0]:+.3f}, y {lo[1]:+.3f} .. {hi[1]:+.3f}, '
                f'z {lo[2]:+.3f} .. {hi[2]:+.3f}']
        if variant == 'multi':
            vals['push_off'] = PUSH[2][1] - PUSH[1][1]
            co = L.world_coords(lod0)
            m = co[:, 1] > HY + 0.01
            vals['plate_length'] = float(co[m, 1].max() - HY)
            # what the carton slides on along the push: the highest surface under the path, sampled
            info.append(f'plate rollers: tops on the push line from {PUSH[1][2]:.3f} (back edge) to '
                        f'{PUSH[1][2] + (PUSH[2][2] - PUSH[1][2]) * PLATE_L / (PUSH[2][1] - PUSH[1][1]):.3f} '
                        f'(plate end); the line at {PUSH[2][2]:.3f}')
            near = PUSH[2][1] - LINE_W / 2
            vals['plate_gap'] = near - (HY + vals['plate_length'])
            info.append(f'carton line width {LINE_W:.3f}: its near frame at {near:.3f} '
                        f'(Path_Push_3 - width / 2), the plate ends at {HY + vals["plate_length"]:.3f}; spec: '
                        f'depth / 2 + plate_length = {HY + PLATE_L:.3f} '
                        f'({"ok" if abs(near - (HY + PLATE_L)) <= 0.002 else "MISMATCH"})')
        if variant != 'multi':
            out = {'values': vals, 'info': info,
                   'extras': [dict(name='bag roll, scale, bin', loc=(-1.9, -1.8, 1.7), target=(-0.5, 0.0, 1.1),
                                   lens=35)]}
            return out
        # no push corridor obstruction: nothing of the body between the work place and the back edge above the top
        co = L.world_coords(lod0)
        m = (np.abs(co[:, 0]) < PLATE_HW) & (co[:, 1] > WORK[1]) & (co[:, 1] < HY + 0.005) & \
            (co[:, 2] > TOP_Z + 0.001) & (co[:, 2] < TOP_Z + 0.50)
        info.append(f'push corridor (|x| < {PLATE_HW}, worktop to 0.5 above it, work place to the back edge): '
                    f'{"free" if not m.any() else "%d vertices IN THE WAY" % int(m.sum())}')
        out = {'values': vals, 'info': info, 'nodes': [k for k in nodes(variant, '') if k.startswith('Path_')]}
        out['extras'] = _context_extras(lod0)
        return out
    return preview


def _context_extras(lod0):
    """The multi bench in its row (layout: bench A2, the carton erector 3.85 m along, the carton line 1.10 behind),
    the single variant beside it, the packer at the Place_Staff_Work_0."""
    import bpy
    import simulean_kit as K
    import simulean_modular as KM
    import fulfilment_props as FP
    for m in bpy.data.materials:            # the other builds reuse these material names (simulean_materials
        m.name = 'PB_' + m.name             # replaces a material of the same name): keep this bench's
    coll = K.collection('BenchContext')
    single = build_bench('single')
    for o in single:
        o.location = (3.0, 0.0, 0.0)
        for c in list(o.users_collection):
            c.objects.unlink(o)
        coll.objects.link(o)
    for m in bpy.data.materials:
        if not m.name.startswith('PB_'):
            m.name = 'PBS_' + m.name
    erector = FP.build_piece('CartonErector', coll=coll)
    for o in erector:
        o.location = (-3.85, 0.10, 0.0)
    line = Part('CtxLine')
    (_, yc, zc) = PUSH[2]
    line.box_minmax((-5.2, yc - LINE_W / 2, zc - 0.15), (4.2, yc + LINE_W / 2, zc), 'CtxLine')
    mat = bpy.data.materials.new('CtxLine')
    K.finalize_material(K.NB(mat, period={}), (0.22, 0.23, 0.24), 0.5, 0.0)
    lo = line.build({'CtxLine': mat}, coll=coll)
    carton = Part('CtxCarton')
    carton.box_minmax((-0.18, -0.13, TOP_Z), (0.18, 0.13, TOP_Z + 0.22), 'CtxCarton')
    cm = bpy.data.materials.new('CtxCarton')
    K.finalize_material(K.NB(cm, period={}), (0.45, 0.30, 0.16), 0.7, 0.0)
    co = carton.build({'CtxCarton': cm}, coll=coll)
    person = KM.scale_figure(coll, (STAFF[0], STAFF[1], 0.0), 0.0)
    person.scale = (L.PERSON_H / 1.78,) * 3
    person2 = KM.scale_figure(coll, (3.0 + STAFFS['single'][0], STAFFS['single'][1], 0.0), 0.0)
    person2.scale = person.scale
    objs = lod0 + single + erector + [lo, co, person, person2]
    return [dict(name='row: erector | multi | single, line behind', loc=(0.6, -7.8, 4.6), target=(-0.5, 0.2, 0.8),
                 lens=30, objs=objs),
            dict(name='push-off plate to the line', loc=(1.5, 2.4, 1.6), target=(0.0, 0.55, 0.85), lens=35,
                 objs=lod0 + [lo, co]),
            dict(name='packer view', loc=(0.9, -1.7, 1.75), target=(0.0, 0.1, 1.05), lens=30, objs=lod0 + [co]),
            dict(name='single variant', loc=(3.0 + 1.6, -2.2, 1.9), target=(3.0, 0.0, 1.0), lens=35, objs=single)]


if __name__ == '__main__':
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser(add_help=False)
    ap.add_argument('--variant', default='multi', choices=sorted(NAMES))
    known, rest = ap.parse_known_args(argv)
    if '--' in sys.argv:
        sys.argv = sys.argv[:sys.argv.index('--') + 1] + rest
    variant = known.variant
    name = NAMES[variant]
    SP.station_main(name, lambda: build_bench(variant), {'Body': (0.40, 'proxy')}, nodes(variant, name),
                    {'Body': 1.0}, turn=SP.STATION_TURN, proxies=body_proxy(variant), proxy_reach=0.08,
                    preview=preview_for(variant))
