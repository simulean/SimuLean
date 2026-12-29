"""
SimuLean kit: the lifting gear between a hall crane's hook and a long, wide load (a stiffened panel, a sub-block, a
machine base).  A hook cannot hold such a load by itself: a spreader beam keeps its slings near the vertical.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/crane_load_gear.py -- [--quick] [--cpu] [--look] [--baked] [--out DIR]

Outputs (a kit: one FBX per piece, one shared texture set / material CraneLoadGear.mat)
    Assets/SimuLean.Packs/Shipbuilding/Art/Models/CraneLoadGear/<Piece>.fbx, CraneLoadGear_*.png; Tools/Blender/build/CraneLoadGear.blend

| piece        | what                                                                                                |
|--------------|-----------------------------------------------------------------------------------------------------|
| SpreaderBeam | master link, two bridle legs, box beam 8.6 m along X with a 5.3 m cross-head at each end, 4 slings  |

Frame (kit rules, simulean_modular): authored +X = Unity +X (the beam), authored +Y = Unity +Z, authored +Z = Unity +Y.
The pivot is the hook point: everything hangs below it.  Nodes: `Sling_1..4` (upper end of each sling; its mesh is 1 m
long, so localScale.y = its length), `Clamp_1..4` (pivot at the lug it holds, turned along its sling, whose rope ends CLAMP
before it), `LoadSocket` (a load's top with
slings of the nominal length).  Generic design, no marks and no capacity: it goes under cranes of any size.
"""

import os
import sys
import argparse
import time
from math import cos, pi, sin

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
import simulean_look as LK                  # noqa: E402
from simulean_library import library_dir    # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import Part, finish       # noqa: E402

OUT_DIR = library_dir('CraneLoadGear')
BUILD_DIR = os.path.join(KIT, 'build')
PREFIX = 'CraneLoadGear'
MATS = {}

YELLOW = (0.80, 0.42, 0.015)                 # the crane kit's
BEAM_TOP, BEAM_H, BEAM_W = -1.62, 0.40, 0.24
HEAD_X, HEAD_Y = 4.2, 2.6                    # where the slings hang
SLING_TOP = -2.10
SLING = 2.2                                  # nominal length
BRIDLE_X = 1.35
CLAMP = 0.34                                 # a clamp's length: its sling's rope ends this far before the lug


def build_materials():
    MATS.update({
        'Yellow': M.paint('Yellow', YELLOW, rough=0.4, wear=0.8, dirt=0.8),
        'Hazard': M.paint('Hazard', None, rough=0.42, wear=1.0,
                          color_fn=M.hazard_fn(YELLOW, width=0.10, axis=('x', 'z'))),
        'HazardY': M.paint('HazardY', None, rough=0.42, wear=1.0,
                           color_fn=M.hazard_fn(YELLOW, width=0.10, axis=('y', 'z'))),
        'Dark': M.dark_steel('Dark'),
        'Rope': M.dark_steel('Rope', color=(0.16, 0.16, 0.155), rough=0.45, metal=0.9),
        'Red': M.paint('Red', (0.50, 0.05, 0.03), rough=0.45, wear=0.9, dirt=0.6),
    })


def mk(name, fn, bevel=0.004):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40.0)
    return ob


def ring(p, c, rx, rz, r, mat, side='XZ', n=12):
    """A closed link (oval bar) in the XZ or YZ plane."""
    pts = []
    for i in range(n + 1):
        a = 2 * pi * i / n
        u, w = rx * cos(a), rz * sin(a)
        pts.append((c[0] + u, c[1], c[2] + w) if side == 'XZ' else (c[0], c[1] + u, c[2] + w))
    p.sweep(pts, [(r * cos(t), r * sin(t)) for t in (2 * pi * j / 6 for j in range(6))], mat,
            side=(0, 1, 0) if side == 'XZ' else (1, 0, 0))


def shackle(p, c, s=1.0, mat='Dark'):
    """A bow shackle hanging at c: bow, two cheeks and the pin."""
    ring(p, c, 0.055 * s, 0.075 * s, 0.014 * s, mat)
    p.cylinder((c[0], c[1] - 0.05 * s, c[2] - 0.06 * s), (c[0], c[1] + 0.05 * s, c[2] - 0.06 * s), 0.017 * s, mat, n=10)


def build_spreader():
    zt, zb = BEAM_TOP, BEAM_TOP - BEAM_H
    slings = [(-HEAD_X, -HEAD_Y), (HEAD_X, -HEAD_Y), (-HEAD_X, HEAD_Y), (HEAD_X, HEAD_Y)]

    def beam(p):
        lx = HEAD_X - 0.30
        p.box((0, 0, (zt + zb) / 2), (2 * lx, BEAM_W - 0.06, BEAM_H - 0.04), 'Yellow')            # webs
        for z in (zt - 0.01, zb + 0.01):                                                       # flanges
            p.box((0, 0, z), (2 * lx, BEAM_W + 0.04, 0.02), 'Yellow')
        for x in (-3.0, -BRIDLE_X, 0.0, BRIDLE_X, 3.0):                                        # stiffeners
            for s in (-1, 1):
                p.box((x, s * (BEAM_W / 2 - 0.012), (zt + zb) / 2), (0.014, 0.045, BEAM_H - 0.04), 'Yellow')
        for s in (-1, 1):                                                                      # pad-eyes of the bridle
            p.box((s * BRIDLE_X, 0, zt + 0.02), (0.36, 0.16, 0.02), 'Yellow')
            p.box((s * BRIDLE_X, 0, zt + 0.10), (0.22, 0.04, 0.18), 'Yellow')
        for s in (-1, 1):                                                                      # ends striped
            p.box((s * (lx - 0.22), 0, (zt + zb) / 2), (0.44, BEAM_W - 0.04, BEAM_H - 0.05), 'Hazard')

    def heads(p):
        for s in (-1, 1):
            x = s * HEAD_X
            p.box((s * (HEAD_X - 0.20), 0, (zt + zb) / 2), (0.24, 0.30, BEAM_H + 0.06), 'Yellow')     # connection
            p.box((x, 0, zb + 0.17), (0.20, 2 * HEAD_Y + 0.14, 0.24), 'Yellow')
            for y in (-1, 1):
                p.box((x, y * (HEAD_Y - 0.10), zb + 0.17), (0.212, 0.36, 0.252), 'HazardY')
                p.box((x, y * HEAD_Y, zb + 0.0), (0.035, 0.16, 0.16), 'Dark')                  # sling lug
                p.box((x, y * (HEAD_Y + 0.08), zb + 0.17), (0.22, 0.02, 0.27), 'Dark')
                shackle(p, (x, y * HEAD_Y, SLING_TOP + 0.045), 1.0)

    def bridle(p):
        ring(p, (0, 0, -0.13), 0.11, 0.16, 0.024, 'Dark')                                       # master link on the hook
        for s in (-1, 1):
            a, b = (s * 0.05, 0, -0.30), (s * BRIDLE_X, 0, zt + 0.22)
            p.cylinder(a, b, 0.022, 'Rope', n=8)
            for t0, t1 in ((0.0, 0.14), (0.86, 1.0)):                                          # ferrules
                q0 = [a[i] + (b[i] - a[i]) * t0 for i in range(3)]
                q1 = [a[i] + (b[i] - a[i]) * t1 for i in range(3)]
                p.cylinder(q0, q1, 0.034, 'Dark', n=10)
            shackle(p, (s * BRIDLE_X, 0, zt + 0.18), 1.4)

    parts = {None: [mk('SB_Beam', beam, 0.006), mk('SB_Heads', heads, 0.006), mk('SB_Bridle', bridle, 0.0)]}
    pivots, lod = {}, {'SB_Beam': (0.7, 0.4), 'SB_Heads': (0.6, 0.35), 'SB_Bridle': (0.4, 0.2)}
    for i, (x, y) in enumerate(slings, 1):
        parts[f'Sling_{i}'] = [mk(f'SL_{i}', lambda p: p.cylinder((x, y, SLING_TOP), (x, y, SLING_TOP - 1.0), 0.016, 'Rope',
                                                                 n=8, cap=False), 0.0)]
        pivots[f'Sling_{i}'] = (x, y, SLING_TOP)
        z = SLING_TOP - SLING

        def clamp(p):
            p.cylinder((x, y, z + CLAMP), (x, y, z + 0.16), 0.027, 'Dark', n=10)                # ferrule
            shackle(p, (x, y, z + 0.13), 0.95)
            p.box((x, y, z + 0.03), (0.13, 0.075, 0.11), 'Red')                                # plate clamp: body, cam, jaw
            p.cylinder((x, y - 0.05, z + 0.03), (x, y + 0.05, z + 0.03), 0.028, 'Dark', n=12)
            for s in (-1, 1):
                p.box((x + s * 0.042, y, z - 0.035), (0.036, 0.065, 0.05), 'Red')
        parts[f'Clamp_{i}'] = [mk(f'CL_{i}', clamp, 0.003)]
        pivots[f'Clamp_{i}'] = (x, y, z)
        lod[f'SL_{i}'] = (1.0, None)
        lod[f'CL_{i}'] = (0.5, None)
    return KM.Piece('SpreaderBeam', 'fixed', parts, levels=3, lod=lod, pivots=pivots,
                    sockets={'LoadSocket': (0.0, 0.0, SLING_TOP - SLING)})


def build_pieces():
    build_materials()
    return [build_spreader()]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=1024)
    args = LK.parse(LK.add_args(ap))
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    build = args.out or BUILD_DIR
    os.makedirs(build, exist_ok=True)
    if args.baked:
        LK.baked_sheet('SpreaderBeam', os.path.join(build, f'{PREFIX}.blend'), args.out, piece='SpreaderBeam', quick=args.quick)
        return
    pieces = build_pieces()
    if args.look:
        pc = pieces[0]
        ok = LK.check(PREFIX, {pc.name: [pc.parts]}, sockets=dict(pc.sockets, **pc.pivots))
        sys.exit(0 if ok else 1)
    out = args.out or OUT_DIR
    old_slot, KM.SLOT = KM.SLOT, 10.0
    try:
        KM.bake_kit(pieces, out, PREFIX, args.bake, args.save, ao_distance=0.3)
    finally:
        KM.SLOT = old_slot
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        KM.rig(pc)
    KM.export_kit(pieces, out)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build, f'{PREFIX}.blend'))
    print(f'[crane load gear] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
