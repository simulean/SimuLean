"""
SimuLean kit: the paint hall and the turning positioner of a block shop, built from pieces that tile, so one kit makes a hall
of any number of cells for any block, and a positioner for any sub-block.  Generic design, no brands.  One FBX per piece,
one shared atlas (BlockShopKit.mat).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/block_shop_kit.py -- [--bake 4096] [--save 2048] [--quick] [--out DIR]
    ... -- --look [--quick] [--only hall,inside,turner]     previews of a whole hall and a positioner, no bake, and the spec check

Frame (authored): the segments tile along +Y over [0, SEG], +X across, +Z up (specs/BlockShopKit.json); metres.

HallWall      3 x 3 m of wall: the inner face on x 0 looking to -X, the ribbed outer one to +X; stacked upwards
HallFilter    the same with the exhaust's filters, for the lowest row
HallTop       3 m of the wall's top: edge beam, and the row of lights under it on the inner side
HallPost      3 m of a column, its centre on the origin; stacked upwards
HallFloor     3 x 3 m of coated floor with its grating, top at z 0.05
DoorLeaf      3 m of one section of a folding fabric door, 1 m high, its outer side to +X
DoorHead      3 m of the box the door folds into, from z 0 up
Duct          3 m of extraction duct on its brackets, its axis at z 0; DuctDrop 3 m of it upright, from z 0 up
FanUnit       filter unit with its fan and stack, on the ground behind a cell, its back (the duct) at x 0
WorkLift      scissor work platform, its deck at 3.5 m
TurnerBase    carriage of a positioner's tower, on its floor rails
TurnerMast    2 m of the tower; TurnerCap its top with the hoist
TurnerHub     the slide on the mast with the bearing and the drive, its axis on z 0 looking to +X
TurnerPlate   the plate that turns, its axis on the origin, looking to +X
TurnerBeam    1 m of the beam on the plate that carries the claws, along Y
TurnerClaw    the claw that holds a block's end: its lower jaw's face at z 0, reaching to +X

Blocks, supports and floor rails are the library's own pieces.
"""

import argparse
import os
import sys
import time
from math import cos, pi, sin

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_look as LK                  # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_library import library_dir    # noqa: E402
from simulean_kit import Part, circle, finish       # noqa: E402

NAME = 'BlockShopKit'
BUILD_DIR = os.path.join(KIT, 'build')
PACK = os.path.join(os.path.dirname(os.path.dirname(KIT)), 'Assets', 'SimuLean.Packs', 'Shipbuilding', 'Art', 'Models')
SEG = 3.0                       # length and height of a wall piece
LEAF = 1.0                      # height of a door section
MAST = 2.0                      # height of a tower segment
HUB = 0.95                      # from the tower's middle to the plate's face
MATS = {}


def build_materials():
    MATS.update({
        'Inner': M.paint('Inner', (0.62, 0.63, 0.62), rough=0.45, wear=0.15, dirt=0.5),
        'Outer': M.paint('Outer', (0.40, 0.43, 0.46), rough=0.45, wear=0.2, dirt=0.5),
        'Blue': M.paint('Blue', (0.05, 0.17, 0.38), rough=0.42, wear=0.4, dirt=0.5),
        'Orange': M.paint('Orange', (0.72, 0.22, 0.03), rough=0.42, wear=0.4, dirt=0.5),
        'Yellow': M.paint('Yellow', (0.80, 0.52, 0.02), rough=0.4, wear=0.5, dirt=0.6),
        'Fabric': M.vinyl('Fabric', color=(0.52, 0.54, 0.55)),
        'Steel': M.dark_steel('Steel', color=(0.36, 0.36, 0.37), rough=0.32, metal=0.95),
        'Dark': M.dark_steel('Dark'),
        'Galv': M.galvanised('Galv'),
        'Rubber': M.rubber('Rubber'),
        'Floor': M.concrete('Floor', color=(0.27, 0.28, 0.28), splash=0.0),
        'Filter': M.plastic('Filter', color=(0.42, 0.38, 0.28), rough=0.9),
        'Lamp': M.lens('Lamp', (1.0, 0.97, 0.90), emit=2.2),
    })


def mk(name, fn, bevel=0.008):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40, check=False)
    return [ob]


# =============================================================================
# the hall
# =============================================================================

def wall_body(p, inner=True):
    p.box((0.07, SEG / 2, SEG / 2), (0.14, SEG, SEG), 'Inner')
    for i in range(6):
        p.box((0.165, 0.25 + i * 0.5, SEG / 2), (0.05, 0.26, SEG), 'Outer')
    p.box((0.145, SEG / 2, SEG / 2), (0.012, SEG, SEG), 'Outer')
    if inner:
        for z in (0.02, SEG - 0.02):
            p.box((-0.008, SEG / 2, z), (0.02, SEG, 0.04), 'Galv')


def hall_wall():
    return mk('HallWall', wall_body, 0.0)


def hall_filter():
    def f(p):
        wall_body(p)
        p.box((-0.13, SEG / 2, 1.30), (0.26, SEG - 0.24, 2.44), 'Galv')
        for i in range(4):
            for j in range(3):
                y, z = 0.12 + (i + 0.5) * (SEG - 0.24) / 4, 0.12 + (j + 0.5) * 0.78
                p.box((-0.272, y, z), (0.03, 0.60, 0.69), 'Filter')
                for k in range(3):
                    p.box((-0.291, y - 0.2 + k * 0.2, z), (0.012, 0.03, 0.69), 'Dark')
    return mk('HallFilter', f, 0.0)


def hall_top():
    def f(p):
        p.box((0.07, SEG / 2, 0.15), (0.34, SEG, 0.30), 'Blue')
        p.box((0.07, SEG / 2, 0.32), (0.44, SEG, 0.05), 'Galv')
        p.box((-0.20, SEG / 2, -0.22), (0.22, SEG * 0.72, 0.10), 'Galv', rot=Matrix.Rotation(-0.6, 4, 'Y'))   # a lamp of the row, turned to the block
        p.box((-0.235, SEG / 2, -0.272), (0.17, SEG * 0.68, 0.02), 'Lamp', rot=Matrix.Rotation(-0.6, 4, 'Y'))
        for y in (0.7, SEG - 0.7):
            p.box((-0.08, y, -0.10), (0.18, 0.05, 0.05), 'Galv')
    return mk('HallTop', f, 0.0)


def hall_post():
    def f(p):
        for s in (-1, 1):
            p.box((0, s * 0.17, SEG / 2), (0.36, 0.03, SEG), 'Blue')
        p.box((0, 0, SEG / 2), (0.03, 0.33, SEG), 'Blue')
        for z in (0.03, SEG - 0.03):
            p.box((0, 0, z), (0.36, 0.37, 0.03), 'Blue')
    return mk('HallPost', f, 0.0)


def hall_floor():
    def f(p):
        p.box((0, SEG / 2, 0.02), (SEG, SEG, 0.05), 'Floor')
        p.box((0, SEG / 2, 0.046), (0.62, SEG, 0.008), 'Galv')
        for i in range(12):
            p.box((0, (i + 0.5) * SEG / 12, 0.048), (0.56, 0.12, 0.006), 'Dark')
    return mk('HallFloor', f, 0.0)


def door_leaf():
    def f(p):
        p.box((0, SEG / 2, LEAF / 2), (0.05, SEG, LEAF), 'Fabric')
        p.box((0, SEG / 2, 0.05), (0.16, SEG, 0.10), 'Galv')
        for i in range(2):
            p.box((0.030, SEG / 2, 0.36 + i * 0.32), (0.012, SEG, 0.05), 'Orange')
    return mk('DoorLeaf', f, 0.0)


def door_head():
    def f(p):
        p.box((0, SEG / 2, 0.62), (0.86, SEG, 1.20), 'Outer')
        p.box((0, SEG / 2, 1.25), (0.98, SEG, 0.06), 'Galv')
        p.box((0.445, SEG / 2, 0.30), (0.03, SEG, 0.34), 'Orange')
        p.box((0, SEG / 2, 0.03), (0.92, SEG, 0.05), 'Dark')
    return mk('DoorHead', f, 0.0)


def duct():
    def f(p):
        p.cylinder((0.75, 0, 0), (0.75, SEG, 0), 0.50, 'Galv', n=24)
        for y in (0.03, SEG / 2, SEG - 0.03):
            p.cylinder((0.75, y - 0.03, 0), (0.75, y + 0.03, 0), 0.54, 'Galv', n=24)
        for y in (0.75, SEG - 0.75):
            p.box((0.36, y, -0.56), (0.74, 0.10, 0.10), 'Dark')
            p.box((0.02, y, -0.80), (0.10, 0.10, 0.56), 'Dark')
            p.cylinder((0.05, y, -1.02), (0.66, y, -0.60), 0.03, 'Dark', n=8)
    return mk('Duct', f, 0.0)


def duct_drop():
    def f(p):
        p.cylinder((0.75, 0, 0), (0.75, 0, SEG), 0.42, 'Galv', n=24)
        for z in (0.03, SEG / 2, SEG - 0.03):
            p.cylinder((0.75, 0, z - 0.03), (0.75, 0, z + 0.03), 0.46, 'Galv', n=24)
    return mk('DuctDrop', f, 0.0)


def fan_unit():
    def f(p):
        p.box((1.55, 0, 0.09), (2.9, 3.3, 0.18), 'Floor')
        for x in (0.45, 2.65):
            for y in (-1.35, 1.35):
                p.box((x, y, 0.80), (0.14, 0.14, 1.30), 'Blue')
        p.box((1.55, 0, 2.55), (2.4, 2.9, 2.3), 'Outer')
        for i in range(4):
            y = -1.09 + i * 0.727
            p.box((2.765, y, 2.60), (0.03, 0.62, 1.9), 'Inner')                       # the cartridges' doors
            p.cylinder((2.80, y + 0.22, 2.5), (2.80, y + 0.22, 2.75), 0.025, 'Dark', n=8)
        p.box((1.55, 0, 3.74), (2.5, 3.0, 0.08), 'Galv')
        for s in (-1, 1):                                                             # the dust hoppers and their drums
            p.extrude([(0.55, 1.40), (1.37, 0.80), (1.73, 0.80), (2.55, 1.40)], 'Y', s * 0.72 - 0.6, s * 0.72 + 0.6, 'Outer')
            p.cylinder((1.55, s * 0.72, 0.18), (1.55, s * 0.72, 0.78), 0.28, 'Blue', n=20)
        p.cylinder((1.55, -0.55, 4.35), (1.55, 0.25, 4.35), 0.62, 'Blue', n=28)        # the fan, its motor and the stack
        p.box((1.55, -0.15, 3.95), (0.9, 0.9, 0.40), 'Blue')
        p.cylinder((1.55, 0.25, 4.35), (1.55, 0.95, 4.35), 0.24, 'Dark', n=18)
        p.cylinder((1.98, -0.15, 4.35), (1.98, -0.15, 7.6), 0.30, 'Galv', n=20)
        p.sweep([(1.98, -0.15, 7.6), (1.98, -0.15, 8.05)], circle(0.30, 20), 'Galv', scales=[1.0, 1.45])
    return mk('FanUnit', f, 0.010)


def bar(p, a, b):
    p.sweep([a, b], [(-0.025, -0.05), (0.025, -0.05), (0.025, 0.05), (-0.025, 0.05)], 'Dark', side=(1, 0, 0))


def work_lift():
    def f(p):
        p.box((0, 0, 0.42), (1.10, 2.30, 0.34), 'Orange')
        for x in (-0.50, 0.50):
            for y in (-0.80, 0.80):
                p.cylinder((x - 0.09, y, 0.27), (x + 0.09, y, 0.27), 0.27, 'Rubber', n=20)
        n, lo, hi = 4, 0.60, 3.30
        h = (hi - lo) / n
        for i in range(n):
            for x in (-0.36, 0.36):
                bar(p, (x, -0.95, lo + i * h), (x, 0.95, lo + (i + 1) * h))
                bar(p, (x * 0.86, 0.95, lo + i * h), (x * 0.86, -0.95, lo + (i + 1) * h))
            p.cylinder((-0.38, 0, lo + (i + 0.5) * h), (0.38, 0, lo + (i + 0.5) * h), 0.035, 'Steel', n=8)
        p.box((0, 0, 3.41), (1.10, 2.30, 0.18), 'Orange')
        p.box((0, 0, 3.505), (1.04, 2.24, 0.01), 'Galv')
        for x in (-0.52, 0.52):
            for y in (-1.12, 0, 1.12):
                p.cylinder((x, y, 3.5), (x, y, 4.6), 0.022, 'Yellow', n=8)
            for z in (4.05, 4.6):
                p.cylinder((x, -1.12, z), (x, 1.12, z), 0.022, 'Yellow', n=8)
        for y in (-1.12, 1.12):
            for z in (4.05, 4.6):
                p.cylinder((-0.52, y, z), (0.52, y, z), 0.022, 'Yellow', n=8)
        p.box((0.45, 0.9, 4.40), (0.14, 0.26, 0.26), 'Dark')
    return mk('WorkLift', f, 0.006)


# =============================================================================
# the turning positioner: a tower at each end of the block (the other one is turned)
# =============================================================================

def turner_base():
    def f(p):
        p.box((0, 0, 0.36), (1.70, 3.40, 0.36), 'Blue')
        for y in (-1.45, 1.45):
            p.box((0, y, 0.30), (2.10, 0.36, 0.36), 'Blue')
            for x in (-0.75, 0.75):
                p.cylinder((x, y - 0.09, 0.20), (x, y + 0.09, 0.20), 0.20, 'Steel', n=20)
            for x in (-1.06, 1.06):
                p.box((x, y, 0.30), (0.06, 0.40, 0.40), 'Yellow')
        p.box((-0.60, 0.95, 0.92), (0.45, 0.70, 0.80), 'Outer')                       # the drive's cabinet
        p.box((-0.838, 0.95, 1.05), (0.02, 0.40, 0.25), 'Dark')
    return mk('TurnerBase', f, 0.012)


def turner_mast():
    def f(p):
        for s in (-1, 1):
            p.box((0, s * 0.62, MAST / 2), (0.62, 0.36, MAST), 'Blue')
            p.box((0.325, s * 0.62, MAST / 2), (0.04, 0.16, MAST), 'Steel')           # the slideway
            p.box((0.0, s * 0.425, MAST / 2), (0.10, 0.04, MAST), 'Steel')            # the rack
        p.box((-0.18, 0, 0.12), (0.12, 0.90, 0.16), 'Blue')
    return mk('TurnerMast', f, 0.0)


def turner_cap():
    def f(p):
        p.box((0, 0, 0.14), (0.86, 1.80, 0.28), 'Blue')
        p.box((-0.10, 0, 0.46), (0.42, 0.46, 0.36), 'Outer')
        p.cylinder((-0.10, 0.23, 0.46), (-0.10, 0.75, 0.46), 0.15, 'Dark', n=18)
        p.cylinder((-0.10, -0.60, 0.40), (-0.10, -0.23, 0.40), 0.12, 'Steel', n=18)
        p.cylinder((0.2, -0.75, 0.28), (0.2, -0.75, 0.52), 0.05, 'Orange', n=12)
    return mk('TurnerCap', f, 0.010)


def turner_hub():
    def f(p):
        p.box((0.43, 0, 0), (0.16, 1.72, 1.50), 'Orange')                             # the slide
        for s in (-1, 1):
            for z in (-0.55, 0.55):
                p.box((0.36, s * 0.62, z), (0.10, 0.44, 0.30), 'Dark')
        p.cylinder((0.50, 0, 0), (0.74, 0, 0), 0.62, 'Orange', n=36)
        p.cylinder((0.74, 0, 0), (HUB - 0.10, 0, 0), 0.52, 'Steel', n=36)             # the slewing bearing
        p.box((0.02, 0, 0), (0.70, 0.46, 0.62), 'Orange')                             # gearbox and motor between the masts
        p.cylinder((-0.72, 0, 0.02), (-0.33, 0, 0.02), 0.20, 'Dark', n=20)
    return mk('TurnerHub', f, 0.010)


def turner_plate():
    def f(p):
        p.cylinder((-0.10, 0, 0), (0.0, 0, 0), 0.80, 'Yellow', n=40)
        p.cylinder((-0.005, 0, 0), (0.03, 0, 0), 0.30, 'Steel', n=24)
        for i in range(12):
            a = 2 * pi * i / 12
            p.cylinder((-0.01, 0.68 * cos(a), 0.68 * sin(a)), (0.03, 0.68 * cos(a), 0.68 * sin(a)), 0.035, 'Dark', n=6)
    return mk('TurnerPlate', f, 0.008)


def turner_beam():
    def f(p):
        for z in (-0.17, 0.17):
            p.box((0.16, 0.5, z), (0.32, 1.0, 0.05), 'Orange')
        p.box((0.16, 0.5, 0), (0.05, 1.0, 0.34), 'Orange')
        p.box((0.16, 0.5, 0), (0.30, 0.03, 0.32), 'Orange')
    return mk('TurnerBeam', f, 0.0)


def turner_claw():
    """Its jaw goes under the block; the upper one is the same piece upside down."""
    def f(p):
        p.box((0.44, 0, 0.10), (0.20, 0.52, 1.60), 'Yellow')                          # the slide up and down the beam
        p.box((0.85, 0, -0.17), (1.00, 0.44, 0.24), 'Yellow')
        p.box((0.98, 0, -0.025), (0.66, 0.38, 0.05), 'Rubber')
        p.extrude([(0.54, -0.68), (1.20, -0.29), (0.54, -0.29)], 'Y', -0.05, 0.05, 'Yellow')
        p.cylinder((0.62, 0, 0.05), (0.62, 0, 0.72), 0.06, 'Steel', n=14)
    return mk('TurnerClaw', f, 0.008)


BUILDERS = dict(HallWall=hall_wall, HallFilter=hall_filter, HallTop=hall_top, HallPost=hall_post, HallFloor=hall_floor,
                DoorLeaf=door_leaf, DoorHead=door_head, Duct=duct, DuctDrop=duct_drop, FanUnit=fan_unit, WorkLift=work_lift,
                TurnerBase=turner_base, TurnerMast=turner_mast, TurnerCap=turner_cap, TurnerHub=turner_hub,
                TurnerPlate=turner_plate, TurnerBeam=turner_beam, TurnerClaw=turner_claw)
LEVELS = {n: 3 for n in ('FanUnit', 'WorkLift', 'TurnerBase', 'TurnerCap', 'TurnerHub', 'TurnerPlate', 'TurnerClaw')}
FIXED = tuple(LEVELS)                                                                 # the others tile: never decimated


# =============================================================================
# a hall and a positioner from their data: the rules the Unity components follow
# =============================================================================

class Shop:
    def __init__(self, kit, coll):
        self.kit, self.coll = kit, coll

    def put(self, piece, at, turn=0.0, scale=(1, 1, 1), base=None):
        m = (base or Matrix.Identity(4)) @ Matrix.Translation(at) @ Matrix.Rotation(turn, 4, 'Z') @ Matrix.Diagonal((*scale, 1))
        for src in self.kit[piece]:
            c = src.copy()
            self.coll.objects.link(c)
            c.matrix_world = m
            c.hide_render = False

    def run(self, piece, at, length, along, flip=False, up=1.0, across=1.0, seg=SEG):
        """Along x: the piece's front (-X) looks to +Y; along y: to -X; flipped, to the other side."""
        n = max(1, round(length / seg))
        k = length / (n * seg)
        d = (1, 0) if along == 'x' else (0, 1)
        for i in range(n):
            s = (i + (1 if flip else 0)) * seg * k
            self.put(piece, (at[0] + d[0] * s, at[1] + d[1] * s, at[2]), (-pi / 2 if along == 'x' else 0) + (pi if flip else 0),
                     (across, k, up))

    def hall(self, cells, length, breadth, height, clear=3.0, open_=(1.0,)):
        cx, d, h = length + 2 * clear, breadth + 2 * clear, height + 1.4 + 1.5
        n = max(1, round(h / SEG))
        k = h / (n * SEG)
        w = cells * cx
        for c in range(cells):
            strips = max(1, round(cx / SEG))
            for j in range(strips):
                self.run('HallFloor', (c * cx + (j + 0.5) * cx / strips, -d / 2, 0), d, 'y', across=cx / strips / SEG)
            for j in range(n):
                self.run('HallFilter' if j == 0 else 'HallWall', (c * cx, d / 2, j * SEG * k), cx, 'x', flip=True, up=k)
            self.run('HallTop', (c * cx, d / 2, h), cx, 'x', flip=True)
            leaves = max(1, round(h / LEAF))
            o = open_[c % len(open_)]
            for j in range(leaves):
                z = (1 - o) * j * h / leaves + o * (h - (leaves - j) * 0.12 + 0.6)
                self.run('DoorLeaf', (c * cx + 0.3, -d / 2, z), cx - 0.6, 'x', up=(1 - o) * h / leaves + o * 0.11)
            self.run('DoorHead', (c * cx, -d / 2, h), cx, 'x')
            self.run('Duct', (c * cx, d / 2 + 0.19, h - 0.7), cx, 'x', flip=True)
            self.put('FanUnit', ((c + 0.5) * cx + 1.7, d / 2 + 0.6, 0), pi / 2)
            for j in range(n):
                self.put('DuctDrop', ((c + 0.5) * cx - 0.4, d / 2 + 0.19, j * SEG * k * 0.96), pi / 2, (1, 1, k * 0.96))
            for s in (-1, 1):
                self.put('WorkLift', ((c + 0.5) * cx + s * length * 0.28, s * (breadth / 2 + 1.2), 0.05), pi / 2)
        for c in range(cells + 1):
            for j in range(n):
                back = 0.2 if 0 < c < cells else 0.0                                  # a partition: two walls back to back
                if c < cells:
                    self.run('HallWall', (c * cx + back, -d / 2, j * SEG * k), d, 'y', flip=True, up=k)
                if c > 0:
                    self.run('HallWall', (c * cx - back, -d / 2, j * SEG * k), d, 'y', up=k)
                for y in (-d / 2, d / 2):
                    self.put('HallPost', (c * cx, y, j * SEG * k), 0, (1, 1, k))
            self.run('HallTop', (c * cx, -d / 2, h), d, 'y', flip=c == 0)

    def turner(self, length, breadth, height, angle=0.0):
        axis = (breadth ** 2 + height ** 2) ** 0.5 / 2 + 0.6
        top = axis + 0.9
        n = max(1, round((top - 0.5) / MAST))
        for s in (-1, 1):
            base = Matrix.Translation((s * (length / 2 + HUB + 0.55), 0, 0)) @ Matrix.Rotation(0 if s < 0 else pi, 4, 'Z')
            k = (top - 0.5) / (n * MAST)
            self.put('TurnerBase', (0, 0, 0), base=base)
            for j in range(n):
                self.put('TurnerMast', (0, 0, 0.5 + j * MAST * k), 0, (1, 1, k), base)
            self.put('TurnerCap', (0, 0, top), base=base)
            self.put('TurnerHub', (0, 0, axis), base=base)
            spin = base @ Matrix.Translation((HUB, 0, axis)) @ Matrix.Rotation(angle * -s, 4, 'X')
            self.put('TurnerPlate', (0, 0, 0), base=spin)
            reach = breadth * 0.6
            m = max(1, round(reach))
            for i in range(m):
                self.put('TurnerBeam', (0, -reach / 2 + i * reach / m, 0), 0, (1, reach / m, 1), spin)
            for y in (-1, 1):
                for up in (0, pi):
                    self.put('TurnerClaw', (0, 0, 0), base=spin @ Matrix.Rotation(up, 4, 'X') @ Matrix.Translation((0, y * (reach / 2 - 0.35), -height / 2)))
        return axis


def from_library(folder, piece, mat):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(PACK, folder, piece + '.fbx'))
    got = [o for o in bpy.data.objects if o not in before]
    lod = [o for o in got if o.type == 'MESH' and ('LOD' not in o.name or 'LOD0' in o.name)]
    bpy.context.view_layer.update()
    for o in lod:
        o.data = o.data.copy()
        o.data.transform(o.matrix_world)
        o.data.materials.clear()
        o.data.materials.append(mat)
        o.parent = None
        o.matrix_world = Matrix.Identity(4)
    for o in got:
        if o not in lod:
            bpy.data.objects.remove(o)
    return lod


def check(kit):
    spec = LK.load_spec(NAME)
    ok = True
    for n, obs in kit.items():
        ok &= LK.check(n, {n: [obs]}, spec=dict(spec['pieces'][n], turn=0))
    return ok


def bake(kit, args, t0):
    out = args.out or library_dir(NAME)
    os.makedirs(out, exist_ok=True)
    pieces = [KM.Piece(n, 'fixed' if n in FIXED else 'segment', {None: obs}, levels=LEVELS.get(n, 1),
                       lod={o.name: (0.5, 0.2) for o in obs} if n in LEVELS else {}) for n, obs in kit.items()]
    KM.bake_kit(pieces, out, NAME, args.bake, args.save, ao_distance=0.5)
    os.makedirs(BUILD_DIR, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(args.out or BUILD_DIR, f'{NAME}.blend'))
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        K.export_fbx(KM.rig(pc), os.path.join(out, f'{pc.name}.fbx'))
    print(f'[block_shop_kit] done in {time.time() - t0:.1f}s')


def main():
    sys.stdout.reconfigure(line_buffering=True)
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--only', default='')
    ap.add_argument('--sizes', action='store_true', help='print the pieces as a spec and stop')
    args = LK.parse(LK.add_args(ap))
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    build_materials()
    kit = {n: b() for n, b in BUILDERS.items()}
    if args.sizes:
        import json
        rows = {}
        for n, obs in kit.items():
            v = [o.matrix_world @ x.co for o in obs for x in o.data.vertices]
            lo, hi = [min(c[i] for c in v) for i in range(3)], [max(c[i] for c in v) for i in range(3)]
            tris = sum(K.tri_count(o) for o in obs)
            rows[n] = {'size': [round(hi[0] - lo[0], 3), round(hi[2] - lo[2], 3), round(hi[1] - lo[1], 3)], 'base': round(lo[2], 3),
                       'budget': {'tris': [int(tris * 1.1 / 10 + 1) * 10] + ([None, None] if n in LEVELS else []), 'renderers': [1]}}
        print('SPEC ' + json.dumps(rows))
        return
    if not check(kit) and not args.quick:
        sys.exit(1)
    if not args.look:
        if args.quick:
            args.bake, args.save = 1024, 1024
        bake(kit, args, t0)
        return
    out = args.out or os.path.join(KIT, 'previews', 'block_shop_kit')
    os.makedirs(out, exist_ok=True)
    primer = M.paint('Primer', (0.30, 0.11, 0.07), rough=0.6, wear=0.3, dirt=0.6)
    kit['Side'] = from_library('ShipBlock', 'Block_Side', primer)
    kit['DB'] = from_library('ShipStages', 'Block_DoubleBottom', primer)
    kit['Bilge'] = from_library('BerthKit', 'BilgeBlock', MATS['Dark'])
    for obs in kit.values():
        for o in obs:
            o.hide_render = True
    KM.studio(scene, k=16.0, floor=1.0)
    hall, turner = Shop(kit, K.collection('Hall')), Shop(kit, K.collection('Turner'))
    hall.hall(2, 14.4, 12.0, 7.2, open_=(1.0, 0.0))
    for x, piece in ((10.2, 'Side'), (30.6, 'DB')):
        hall.put(piece, (x, 0, 1.45))
        for a in (-5, 0, 5):
            for b in (-2, 2):
                hall.put('Bilge', (x + a, b, 0.05))
    KM.scale_figure(hall.coll, (6, -11, 0), 0.0)
    axis = turner.turner(14.4, 12.0, 1.8, 0.7)
    turner.put('DB', (0, 0, -0.9), base=Matrix.Translation((0, 0, axis)) @ Matrix.Rotation(0.7, 4, 'X'))
    KM.scale_figure(turner.coll, (-6, -8, 0), 0.0)
    res, spp = ((1100, 620), 24) if args.quick else ((1920, 1080), 64)
    shots = {
        'hall': (hall, (-14, -46, 24), (19, 0, 4), 30),
        'inside': (hall, (10, -28, 6), (10.2, 0, 4.5), 24),
        'back': (hall, (52, 40, 18), (20, 6, 4), 30),
        'turner': (turner, (-17, -21, 10), (0, 0, 4.5), 30),
    }
    only = set(s for s in args.only.split(',') if s)
    for name, (b, loc, target, lens) in shots.items():
        if only and name not in only:
            continue
        for c in (hall, turner):
            c.coll.hide_render = c is not b
        KM.render(scene, KM.camera(scene, f'Cam_{name}', loc, target, lens=lens), os.path.join(out, f'{name}.png'), res=res, samples=spp)
    print(f'[block_shop_kit] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
