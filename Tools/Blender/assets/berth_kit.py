"""
SimuLean kit: the berths of a shipyard, a slipway and a building dock, built from pieces that tile, so one kit makes a berth
of any length and width.  Generic design, no brands.  One FBX per piece, one shared atlas (BerthKit.mat).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/berth_kit.py -- [--bake 4096] [--save 2048] [--quick] [--out DIR]
    ... -- --look [--quick] [--only slipway,dock,blocks,gate]     previews of two whole berths, no bake, and the spec check

Frame (authored): the segments tile along +Y over [0, period], +X across, +Z up (specs/BerthKit.json);
metres.  Sizes: the spec.  The berth's own frame (class Berth, and BerthEquipment in Unity): the hull along +X, its stern to the sea at +X.

Slab          6 x 6 m of the berth's floor, top at z 0
WallPanel     6 m of wall, 2 m high, from z 0 down, its face on x 0 looking to -X; stacked downwards to any depth
Coping        6 m of the wall's top: kerb and handrail
KeelBlock     one docking block of the centre line; BilgeBlock one of the side rows (both 1.4 m high: KEEL)
GroundWay     6 m of launching way: timber beams on a sleeper, the greased top and its ribband
CraneRail     6 m of crane track: a rail set in its concrete beam, the top just over the ground
GatePanel     3 m of dock gate, 2 m high, from z 0 down, its ribs to -X (the dock); stacked downwards
GateCap       3 m of the gate's walkway, handrails on both sides
Staging       one bay of staging 2.4 x 1.2 m, 2 m high, its deck on top; stacked up the hull's side, outer side to +X
StagingEnd    the frame that closes the last bay of a level; StagingRail the guard rail over the top deck
Water         6 x 6 m of the sea, its surface at z 0

The ship blocks and the cranes are the library's own models.
"""

import argparse
import os
import sys
import time
from math import atan, pi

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
from simulean_kit import Part, finish       # noqa: E402

NAME = 'BerthKit'
BUILD_DIR = os.path.join(KIT, 'build')
PACK = os.path.join(os.path.dirname(os.path.dirname(KIT)), 'Assets', 'SimuLean.Packs', 'Shipbuilding', 'Art', 'Models')
KEEL = 1.40                     # (specs: keel) height of the blocks the hull stands on
SEG, HIGH = 6.0, 2.0            # segment length, height of a wall or gate panel
GATE, BAY = 3.0, 2.4            # length of a gate panel and of a staging bay
MATS = {}


def build_materials():
    MATS.update({
        'Floor': M.concrete('Floor', color=(0.30, 0.295, 0.28), splash=0.0),
        'Wall': M.concrete('Wall', color=(0.25, 0.245, 0.23), splash=0.0),
        'Kerb': M.concrete('Kerb', color=(0.37, 0.36, 0.34)),
        'Timber': M.wood('Timber', color=(0.36, 0.23, 0.12), grain='x'),
        'Beam': M.wood('Beam', color=(0.30, 0.19, 0.10), grain='y'),
        'Soft': M.wood('Soft', color=(0.55, 0.40, 0.22), grain='x'),
        'Deck': M.wood('Deck', color=(0.52, 0.40, 0.25), grain='y'),
        'Grease': M.paint('Grease', (0.16, 0.12, 0.05), rough=0.25, wear=0.2, dirt=0.8),
        'Blue': M.paint('Blue', (0.05, 0.17, 0.38), rough=0.42, wear=0.5, dirt=0.6),
        'Yellow': M.paint('Yellow', (0.80, 0.52, 0.02), rough=0.4, wear=0.5, dirt=0.6),
        'Steel': M.dark_steel('Steel', color=(0.36, 0.36, 0.37), rough=0.32, metal=0.95),
        'Dark': M.dark_steel('Dark'),
        'Galv': M.galvanised('Galv'),
        'Rubber': M.rubber('Rubber'),
        'Water': M.paint('Water', (0.015, 0.060, 0.075), rough=0.10, wear=0.0, dirt=0.0),
    })


def mk(name, fn, bevel=0.008):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40, check=False)
    return [ob]


# =============================================================================
# pieces
# =============================================================================

def slab():
    def f(p):
        p.box((0, SEG / 2, -0.20), (SEG - 0.03, SEG - 0.03, 0.40), 'Floor')
        p.box((0, SEG / 2, -0.23), (SEG, SEG, 0.34), 'Wall')                           # the joints, a little lower
    return mk('Slab', f, 0.0)


def wall_panel():
    def f(p):
        p.box((0.25, SEG / 2, -HIGH / 2), (0.50, SEG, HIGH), 'Wall')
        for y in (0.35, SEG / 2, SEG - 0.35):
            p.box((-0.03, y, -HIGH / 2), (0.10, 0.42, HIGH), 'Wall')                   # pilasters
        p.box((-0.012, SEG / 2, -HIGH + 0.02), (0.03, SEG, 0.04), 'Dark')              # the lift's joint
    return mk('WallPanel', f, 0.0)


def rail_run(p, x, y0, y1, z0, posts, mat='Yellow', h=1.1):
    for i in range(posts):
        y = y0 + (i + 0.5) * (y1 - y0) / posts
        p.cylinder((x, y, z0), (x, y, z0 + h), 0.026, mat, n=8)
        p.box((x, y, z0 + 0.01), (0.14, 0.14, 0.02), mat)
    for z in (h, h * 0.52):
        p.cylinder((x, y0, z0 + z), (x, y1, z0 + z), 0.024, mat, n=8)


def coping():
    def f(p):
        p.box((0.22, SEG / 2, -0.04), (0.72, SEG, 0.36), 'Kerb')
        p.box((-0.145, SEG / 2, 0.06), (0.012, SEG, 0.12), 'Yellow')
        rail_run(p, 0.30, 0, SEG, 0.14, 4)
    return mk('Coping', f, 0.0)


def keel_block():
    def f(p):
        p.box((0, 0, 0.35), (1.30, 0.80, 0.70), 'Kerb')
        p.box((0, 0, 0.72), (1.24, 0.74, 0.04), 'Steel')
        for i in range(2):
            p.box((0, 0, 0.86 + i * 0.25), (1.20, 0.66 - 0.03 * i, 0.235), 'Timber')
        for y in (-0.18, 0.18):
            p.box((0, y, 1.32), (1.16, 0.28, 0.16), 'Soft')
        for x in (-0.45, 0.45):
            p.box((x, 0, 0.92), (0.07, 0.72, 0.40), 'Dark')                           # the straps that hold the timber
            for s in (-1, 1):
                p.cylinder((x, s * 0.41, 0.30), (x, s * 0.41, 0.42), 0.05, 'Dark', n=8)
    return mk('KeelBlock', f, 0.012)


def bilge_block():
    def f(p):
        p.box((0, 0, 0.09), (1.10, 0.86, 0.18), 'Kerb')
        for x in (-0.36, 0.36):
            for y in (-0.26, 0.26):
                p.box((x, y, 0.55), (0.12, 0.12, 0.74), 'Blue')
        p.box((0, 0, 0.94), (0.96, 0.70, 0.06), 'Blue')
        for y in (-0.26, 0.26):
            p.cylinder((-0.33, y, 0.22), (0.33, y, 0.88), 0.03, 'Blue', n=8)
        p.cylinder((0, 0, 0.18), (0, 0, 0.92), 0.09, 'Steel', n=16)                    # the jack
        p.cylinder((0, 0, 0.18), (0, 0, 0.58), 0.13, 'Dark', n=16)
        p.box((0, 0, 1.07), (0.90, 0.60, 0.20), 'Timber')
        p.box((0, 0, 1.285), (0.84, 0.52, 0.23), 'Soft')
    return mk('BilgeBlock', f, 0.010)


def ground_way():
    def f(p):
        for i in range(5):
            p.box((0, 0.6 + i * 1.2, 0.12), (1.70, 0.30, 0.24), 'Timber')              # sleepers
        for x in (-0.36, 0.0, 0.36):
            p.box((x, SEG / 2, 0.48), (0.34, SEG, 0.48), 'Beam')
        p.box((0, SEG / 2, 0.75), (1.08, SEG, 0.06), 'Grease')
        p.box((0.62, SEG / 2, 0.68), (0.14, SEG, 0.40), 'Beam')                       # ribband: keeps the ship on the way
        for i in range(4):
            y = 0.75 + i * 1.5
            p.box((0.0, y, 0.50), (1.16, 0.05, 0.36), 'Dark')
            p.cylinder((0.66, y, 0.72), (0.82, y, 0.22), 0.05, 'Beam', n=6)
    return mk('GroundWay', f, 0.0)


def crane_rail():
    def f(p):
        p.box((0, SEG / 2, -0.14), (1.10, SEG, 0.30), 'Kerb')
        p.box((0, SEG / 2, 0.012), (0.34, SEG, 0.012), 'Dark')
        p.box((0, SEG / 2, 0.022), (0.11, SEG, 0.036), 'Steel')
        for i in range(6):
            for s in (-1, 1):
                p.box((s * 0.11, 0.5 + i, 0.024), (0.10, 0.12, 0.026), 'Dark')
    return mk('CraneRail', f, 0.0)


def gate_panel():
    def f(p):
        p.box((0.85, GATE / 2, -HIGH / 2), (0.06, GATE, HIGH), 'Blue')                 # the sea side's plating
        p.box((0.10, GATE / 2, -HIGH / 2), (0.03, GATE, HIGH), 'Blue')
        for z in (-0.12, -0.75, -1.38, -HIGH + 0.10):
            p.box((-0.02, GATE / 2, z), (0.24, GATE, 0.03), 'Blue')
            p.box((-0.13, GATE / 2, z), (0.03, GATE, 0.14), 'Blue')
        for y in (0.30, GATE / 2, GATE - 0.30):
            p.box((-0.06, y, -HIGH / 2), (0.30, 0.04, HIGH), 'Blue')
            p.box((-0.215, y, -HIGH / 2), (0.03, 0.22, HIGH), 'Blue')
    return mk('GatePanel', f, 0.0)


def gate_cap():
    def f(p):
        p.box((0.36, GATE / 2, 0.02), (1.40, GATE, 0.10), 'Blue')
        p.box((0.36, GATE / 2, 0.08), (1.24, GATE, 0.03), 'Galv')
        for x in (-0.28, 1.00):
            rail_run(p, x, 0, GATE, 0.07, 2)
        for s in (-1, 1):
            p.box((1.09, GATE / 2 + s * 0.75, -0.20), (0.16, 0.30, 0.42), 'Rubber')    # fenders
    return mk('GateCap', f, 0.0)


POST = 0.030


def staging():
    x0, x1 = -0.55, 0.55

    def f(p):
        for x in (x0, x1):
            p.cylinder((x, 0, 0), (x, 0, HIGH), POST, 'Galv', n=8)
            p.cylinder((x, 0, 1.86), (x, BAY, 1.86), 0.024, 'Galv', n=8)
        p.cylinder((x0, 0, 1.86), (x1, 0, 1.86), 0.024, 'Galv', n=8)
        p.cylinder((x0, 0, 0.18), (x1, 0, 0.18), 0.024, 'Galv', n=8)
        p.cylinder((x1, 0, 0.18), (x1, BAY, 1.80), 0.022, 'Galv', n=8)
        for z in (0.55, 1.05):
            p.cylinder((x1, 0, z), (x1, BAY, z), 0.022, 'Yellow', n=8)
        for i in range(4):
            p.box((-0.42 + i * 0.28, BAY / 2, HIGH - 0.045), (0.265, BAY - 0.02, 0.045), 'Deck')
        p.box((x1 + 0.0, BAY / 2, HIGH + 0.06), (0.025, BAY, 0.15), 'Deck')            # toe board
    return mk('Staging', f, 0.0)


def staging_rail():
    x1 = 0.55

    def f(p):
        p.cylinder((x1, 0, 0), (x1, 0, 1.12), POST, 'Galv', n=8)
        for z in (0.55, 1.05):
            p.cylinder((x1, 0, z), (x1, BAY, z), 0.022, 'Yellow', n=8)
    return mk('StagingRail', f, 0.0)


def staging_end():
    def f(p):
        for x in (-0.55, 0.55):
            p.cylinder((x, 0, 0), (x, 0, HIGH), POST, 'Galv', n=8)
        for z in (0.18, 1.86):
            p.cylinder((-0.55, 0, z), (0.55, 0, z), 0.024, 'Galv', n=8)
        for z in (0.55, 1.05):
            p.cylinder((-0.55, 0, z), (0.55, 0, z), 0.022, 'Yellow', n=8)
    return mk('StagingEnd', f, 0.0)


def water():
    return mk('Water', lambda p: p.box((0, SEG / 2, -0.02), (SEG, SEG, 0.04), 'Water'), 0.0)


BUILDERS = dict(Slab=slab, WallPanel=wall_panel, Coping=coping, KeelBlock=keel_block, BilgeBlock=bilge_block,
                GroundWay=ground_way, CraneRail=crane_rail, GatePanel=gate_panel, GateCap=gate_cap,
                Staging=staging, StagingEnd=staging_end, StagingRail=staging_rail, Water=water)
FIXED = ('KeelBlock', 'BilgeBlock', 'Staging', 'StagingEnd', 'StagingRail')        # the others tile: never decimated
LEVELS = {'Staging': 3, 'StagingEnd': 3, 'StagingRail': 3, 'KeelBlock': 3, 'BilgeBlock': 3}


# =============================================================================
# a berth from its data: the rules the Unity component follows
# =============================================================================

class Berth:
    """length, breadth: the hull's; the berth lies along +X from x = 0, the sea at its end, its axis on y = 0."""

    def __init__(self, kit, coll, length, breadth, kind='slipway', slope=1 / 20, depth=8.0, staging=3, rails=True, sea=24.0,
                 margin=5.0):
        self.kit, self.coll = kit, coll
        self.length, self.breadth, self.kind = length, breadth, kind
        self.slope = slope if kind == 'slipway' else 0.0
        self.depth = depth if kind == 'dock' else 0.0
        self.staging, self.rails, self.sea, self.margin = staging, rails, sea, margin
        self.l, self.w = length + 2 * margin, breadth + 2 * margin
        # the floor of the berth: its low end at the sea (slipway) or its floor at -depth (dock)
        rise = self.l * self.slope
        self.frame = Matrix.Translation((0, 0, rise - self.depth)) @ Matrix.Rotation(atan(self.slope), 4, 'Y')

    def put(self, piece, m):
        for src in self.kit[piece]:
            c = src.copy()
            self.coll.objects.link(c)
            c.matrix_world = m
            c.hide_render = False

    def run(self, base, piece, at, length, period, along='x', flip=False, across=1.0):
        """Whole pieces stretched a little to fill a run; `flip` turns their front to the other side."""
        n = max(1, round(length / period))
        k = length / (n * period)
        turn = {'x': -pi / 2, 'y': 0.0}[along]
        d = {'x': (1, 0), 'y': (0, 1)}[along]
        for i in range(n):
            s = (i + (1 if flip else 0)) * period * k
            m = Matrix.Translation((at[0] + d[0] * s, at[1] + d[1] * s, at[2])) @ Matrix.Rotation(turn + (pi if flip else 0), 4, 'Z')
            self.put(piece, base @ m @ Matrix.Diagonal((across, k, 1, 1)))

    def wall(self, base, at, length, height, along='x', flip=False, coping=True, piece='WallPanel', period=SEG, cap='Coping'):
        for j in range(max(1, round(height / HIGH + 0.49))):
            self.run(base, piece, (at[0], at[1], at[2] - j * HIGH), length, period, along, flip)
        if coping:
            self.run(base, cap, at, length, period, along, flip)

    def build(self):
        I = Matrix.Identity(4)
        F, L, W = self.frame, self.l, self.w
        n = max(1, round(W / SEG))
        for j in range(n):
            self.run(F, 'Slab', (0, -W / 2 + (j + 0.5) * W / n, 0), L + (self.sea * 0.3 if self.kind == 'slipway' else 0), SEG,
                     across=W / (n * SEG))
        if self.kind == 'slipway':
            high = L * self.slope
            self.wall(F, (0, W / 2, 0), L, high + 0.6, flip=False)        # authored front (-X) turned to +Y
            self.wall(F, (0, -W / 2, 0), L, high + 0.6, flip=True)
            self.wall(F, (0, -W / 2, 0), W, high + 0.6, along='y')
            for s in (-1, 1):
                self.run(F, 'GroundWay', (0.6, s * self.breadth * 0.23, 0), L - 1.2 + self.sea * 0.3, SEG)
        else:
            d = self.depth
            self.wall(I, (0, W / 2, 0), L, d, flip=True)
            self.wall(I, (0, -W / 2, 0), L, d)
            self.wall(I, (0, -W / 2, 0), W, d, along='y', flip=True)
            self.wall(I, (L, -W / 2, 0), W, d, along='y', piece='GatePanel', period=GATE, cap='GateCap')
        # the blocks under the hull
        h0, B = self.margin, self.breadth
        for i in range(max(2, round(self.length / 1.8))):
            x = h0 + (i + 0.5) * self.length / max(2, round(self.length / 1.8))
            self.put('KeelBlock', F @ Matrix.Translation((x, 0, 0)) @ Matrix.Rotation(pi / 2, 4, 'Z'))
        rows = [0.36] if self.kind == 'slipway' else [0.18, 0.36]
        for i in range(max(2, round(self.length / 3.6))):
            x = h0 + (i + 0.5) * self.length / max(2, round(self.length / 3.6))
            for r in rows:
                for s in (-1, 1):
                    self.put('BilgeBlock', F @ Matrix.Translation((x, s * r * B, 0)) @ Matrix.Rotation(pi / 2, 4, 'Z'))
        if self.staging:
            for s in (-1, 1):
                y = s * (B / 2 + 1.0)
                for j in range(self.staging):
                    self.run(F, 'Staging', (h0, y, j * HIGH), self.length, BAY, flip=s > 0)
                    self.put('StagingEnd', F @ Matrix.Translation((h0 + self.length, y, j * HIGH)) @ Matrix.Rotation(s * pi / 2, 4, 'Z'))
                self.run(F, 'StagingRail', (h0, y, self.staging * HIGH), self.length, BAY, flip=s > 0)
        if self.rails:
            for g in (0, 10.5):
                self.run(I, 'CraneRail', (0, W / 2 + 3.0 + g, 0), L, SEG)

    def hull(self, x, y=0.0, z=0.0):
        """The matrix of a place on the hull: x from its bow end, y across, z over the blocks."""
        return self.frame @ Matrix.Translation((self.margin + x, y, KEEL + z))


# =============================================================================
# previews
# =============================================================================

def from_library(coll, folder, piece, mat):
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
    for o in lod:
        o.hide_render = True
    return lod


def ground(coll, x0, x1, y0, y1, z, mat):
    me = bpy.data.meshes.new('Ground')
    me.from_pydata([(x0, y0, z), (x1, y0, z), (x1, y1, z), (x0, y1, z)], [], [(0, 1, 2, 3)])
    me.materials.append(mat)
    ob = bpy.data.objects.new('Ground', me)
    coll.objects.link(ob)


def erect(b, places):
    turn = Matrix.Rotation(pi, 4, 'Z')                       # the library's files are exported turned
    for piece, x, y, back in places:
        b.put(piece, b.hull(x, y) @ (Matrix.Identity(4) if back else turn))


def check(kit):
    spec = LK.load_spec(NAME)
    ok = True
    for n, obs in kit.items():
        ok &= LK.check(n, {n: [obs]}, spec=dict(spec['pieces'][n], turn=0))
    return ok


def pieces_of(kit):
    return [KM.Piece(n, 'fixed' if n in FIXED else 'segment', {None: obs}, levels=LEVELS.get(n, 1),
                     lod={o.name: (0.5, 0.2) for o in obs} if n in LEVELS else {}) for n, obs in kit.items()]


def bake(kit, args, t0):
    out = args.out or library_dir(NAME)
    os.makedirs(out, exist_ok=True)
    pieces = pieces_of(kit)
    KM.bake_kit(pieces, out, NAME, args.bake, args.save, ao_distance=0.5)
    os.makedirs(BUILD_DIR, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(args.out or BUILD_DIR, f'{NAME}.blend'))
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        K.export_fbx(KM.rig(pc), os.path.join(out, f'{pc.name}.fbx'))
    print(f'[berth_kit] done in {time.time() - t0:.1f}s')


def main():
    sys.stdout.reconfigure(line_buffering=True)
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--only', default='')
    args = LK.parse(LK.add_args(ap))
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    build_materials()
    kit = {n: b() for n, b in BUILDERS.items()}
    print('[berth_kit] triangles: ' + '  '.join(f'{n} {sum(K.tri_count(o) for o in obs)}' for n, obs in kit.items()))
    if not check(kit) and not args.quick:
        sys.exit(1)
    if not args.look:
        if args.quick:
            args.bake, args.save = 1024, 1024
        bake(kit, args, t0)
        return
    out = args.out or os.path.join(KIT, 'previews', 'berth_kit')
    os.makedirs(out, exist_ok=True)
    primer = M.paint('Primer', (0.30, 0.11, 0.07), rough=0.6, wear=0.3, dirt=0.6)
    crane = M.paint('Crane', (0.62, 0.40, 0.03), rough=0.4, wear=0.3, dirt=0.5)
    yard = M.concrete('Yard', color=(0.36, 0.35, 0.33))
    kit['DB'] = from_library(None, 'ShipStages', 'Block_DoubleBottom', primer)
    kit['Side'] = from_library(None, 'ShipBlock', 'Block_Side', primer)
    kit['Crane'] = from_library(None, 'LevelLuffingCrane', 'LevelLuffingCrane', crane)
    for obs in kit.values():
        for o in obs:
            o.hide_render = True
    KM.studio(scene, k=16.0, floor=1.0)                      # the lights; the ground is the berth's own
    bpy.data.objects.remove(bpy.data.objects['Floor_Studio'])
    hull = [('DB', 7.2, 0, False), ('Side', 7.2, 9, False), ('Side', 7.2, -9, True),
            ('DB', 21.6, 0, False), ('Side', 21.6, 9, False), ('DB', 36.0, 0, False)]
    slip = Berth(kit, K.collection('Slipway'), 57.6, 24.0)
    dock = Berth(kit, K.collection('Dock'), 57.6, 24.0, kind='dock')
    for b in (slip, dock):
        b.build()
        erect(b, hull)
        b.put('Crane', Matrix.Translation((44, b.w / 2 + 3 + 5.25, 0.04)) @ Matrix.Rotation(-pi / 2, 4, 'Z'))
        far, edge = 160.0, b.w / 2 + 0.4
        if b.kind == 'slipway':
            ground(b.coll, -far, b.l, -far, far, -0.01, yard)
            ground(b.coll, b.l, far * 2, -far, far, 0.10, MATS['Water'])
        else:
            for x0, x1, y0, y1 in ((-far, -0.4, -far, far), (-0.4, b.l, edge, far), (-0.4, b.l, -far, -edge)):
                ground(b.coll, x0, x1, y0, y1, -0.01, yard)
            ground(b.coll, b.l + 0.8, far * 2, -far, far, -1.5, MATS['Water'])
        KM.scale_figure(b.coll, (12, -b.w / 2 - 3, 0), 0.0)
    res, spp = ((1100, 620), 24) if args.quick else ((1920, 1080), 64)
    shots = {
        'slipway': (slip, (95, -62, 36), (32, 0, 4), 32),
        'dock': (dock, (92, -58, 44), (34, 0, -4), 32),
        'blocks': (slip, (70, -17, 5.5), (44, 0, 2.2), 32),
        'gate': (dock, (40, -14, 6), (66, 4, -4), 24),
    }
    only = set(s for s in args.only.split(',') if s)
    for name, (b, loc, target, lens) in shots.items():
        if only and name not in only:
            continue
        for c in (slip, dock):
            c.coll.hide_render = c is not b
        KM.render(scene, KM.camera(scene, f'Cam_{name}', loc, target, lens=lens), os.path.join(out, f'{name}.png'), res=res, samples=spp)
    print(f'[berth_kit] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
