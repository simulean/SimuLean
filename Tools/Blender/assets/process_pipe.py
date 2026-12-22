"""
SimuLean kit: hygienic process piping -- the pieces a Continuous flow connection is drawn with between the
inlet / outlet sockets of the process models (process tank, silo, pasteuriser, filler): straight pipe, a 90 deg
bend, a tee for splits and merges, an inline valve and a floor support.  DN 65 stainless (76 mm OD), the main
product line of process_parts.  Generic, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/process_pipe.py -- [--look] [--quick] [--bake 2048] [--save 1024]

Outputs (a kit: one FBX per piece, one shared texture set / material ProcessPipe.mat)
    Assets/SimuLean.Packs/Continuous/Art/Models/ProcessPipe/PPipe_Straight.fbx  segment, 1.0 m along the run, a weld bead at
                                                                     its start
    Assets/SimuLean.Packs/Continuous/Art/Models/ProcessPipe/PPipe_Elbow.fbx     90 deg bend (1.5 D), in along the run, out to +X
    Assets/SimuLean.Packs/Continuous/Art/Models/ProcessPipe/PPipe_Tee.fbx       0.30 m of run with a branch to +X at its middle
    Assets/SimuLean.Packs/Continuous/Art/Models/ProcessPipe/PPipe_Valve.fbx     0.30 m of run with a butterfly valve and its
                                                                     pneumatic actuator (up)
    Assets/SimuLean.Packs/Continuous/Art/Models/ProcessPipe/PPipe_Support.fbx   floor stand: base plate, post, saddle clamp
    Tools/Blender/build/ProcessPipe.blend

Frame (kit rules, simulean_modular): authored +X = Unity +X, authored +Y = Unity +Z (the run), authored +Z = Unity +Y.
Every piece but the support has its pivot on the pipe axis where the run comes in; the support's on the floor.

Node contract (Unity coordinates, metres):
    PPipe_Straight   Way_In (0, 0, 0), Way_Out (0, 0, 1.0): tiles along +Z, scale Z to a length
    PPipe_Elbow      Way_In (0, 0, 0) heading +Z, Way_Out (0.15, 0, 0.15) heading +X
    PPipe_Tee        Way_In (0, 0, 0), Way_Out (0, 0, 0.30), BranchSocket (0.15, 0, 0.15) heading +X
    PPipe_Valve      Way_In (0, 0, 0), Way_Out (0, 0, 0.30)
    PPipe_Support    Post  the column, pivot on the floor, 1.0 m tall: scale local Y to the pipe's height;
                     Clamp the saddle, pivot on the pipe axis (0, 1.0, 0): move it up to the pipe's height
"""

import os
import sys
import argparse
import time
from math import pi, cos, sin

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import Part, finish       # noqa: E402
import process_parts as PP                  # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('ProcessPipe')
BUILD_DIR = os.path.join(KIT, 'build')
PREFIX = 'ProcessPipe'

PERIOD = 1.0
R = PP.PIPE_R
BEND = 0.15                       # elbow / tee leg length (centre line), bend radius 1.5 D
SHORT = 0.30                      # tee and valve length
SUPPORT_H = 1.0

MATS = {}


def build_materials():
    MATS.update(PP.materials())


def mk(name, fn, bevel=0.002):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40)
    return ob


def bead(p, y):
    p.cylinder((0, y - 0.004, 0), (0, y + 0.004, 0), R * 1.04, 'Satin', n=20)


def build_straight():
    def f(p):
        p.cylinder((0, 0, 0), (0, PERIOD, 0), R, 'Bright', n=20)
        bead(p, 0.004)
    body = mk('PS_Body', f)
    return KM.Piece('PPipe_Straight', 'segment', [body], levels=2, lod={'PS_Body': (1.0,)},
                    ghosts=[('PPipe_Straight', (0, PERIOD, 0)), ('PPipe_Straight', (0, -PERIOD, 0))],
                    sockets={'Way_In': (0, 0, 0), 'Way_Out': (0, PERIOD, 0)})


def build_elbow():
    def f(p):
        PP.pipe(p, [(0, 0, 0), (0, BEND, 0), (BEND, BEND, 0)], bend=BEND - 0.02, n=20)
        bead(p, 0.004)
        p.cylinder((BEND - 0.008, BEND, 0), (BEND, BEND, 0), R * 1.04, 'Satin', n=20)
    body = mk('PE_Body', f)
    return KM.Piece('PPipe_Elbow', 'fixed', [body], levels=2, lod={'PE_Body': (0.6,)},
                    sockets={'Way_In': (0, 0, 0), 'Way_Out': (BEND, BEND, 0)})


def build_tee():
    def f(p):
        p.cylinder((0, 0, 0), (0, SHORT, 0), R, 'Bright', n=20)
        p.cylinder((0, SHORT / 2, 0), (BEND, SHORT / 2, 0), R, 'Bright', n=20)
        p.sphere((0, SHORT / 2, 0), R * 1.02, 'Bright', u=16, v=8)
        for y in (0.004, SHORT - 0.004):
            bead(p, y)
        p.cylinder((BEND - 0.008, SHORT / 2, 0), (BEND, SHORT / 2, 0), R * 1.04, 'Satin', n=20)
    body = mk('PT_Body', f)
    return KM.Piece('PPipe_Tee', 'fixed', [body], levels=2, lod={'PT_Body': (0.6,)},
                    sockets={'Way_In': (0, 0, 0), 'Way_Out': (0, SHORT, 0),
                             'BranchSocket': (BEND, SHORT / 2, 0)})


def build_valve():
    def f(p):
        p.cylinder((0, 0, 0), (0, SHORT, 0), R, 'Bright', n=20)
        PP.butterfly_valve(p, (0, SHORT / 2, 0), (0, 1, 0))
        for y in (0.004, SHORT - 0.004):
            bead(p, y)
    body = mk('PV_Body', f)
    return KM.Piece('PPipe_Valve', 'fixed', [body], levels=2, lod={'PV_Body': (0.5,)},
                    sockets={'Way_In': (0, 0, 0), 'Way_Out': (0, SHORT, 0)})


def build_support():
    def post(p):
        p.box((0, 0, 0.006), (0.22, 0.22, 0.012), 'Satin')                                   # base plate
        for x in (-0.08, 0.08):
            for y in (-0.08, 0.08):
                p.cylinder((x, y, 0.012), (x, y, 0.026), 0.010, 'Satin', n=6)               # anchor bolts
        p.cylinder((0, 0, 0.012), (0, 0, SUPPORT_H - R - 0.03), 0.030, 'Bright', n=14)

    def clamp(p):
        z = SUPPORT_H
        p.box((0, 0, z - R - 0.02), (0.06, 0.12, 0.02), 'Satin')                               # saddle
        arc = [(0.0, (R + 0.004) * cos(t), z + (R + 0.004) * sin(t)) for t in [pi + pi * k / 10 for k in range(11)]]
        p.sweep(arc, [(-0.015, -0.002), (0.015, -0.002), (0.015, 0.002), (-0.015, 0.002)], 'Satin', side=(1, 0, 0))
        p.sweep([(0.0, a[1], 2 * z - a[2]) for a in arc], [(-0.015, -0.002), (0.015, -0.002), (0.015, 0.002),
                                                          (-0.015, 0.002)], 'Satin', side=(1, 0, 0))
        for y in (-(R + 0.02), R + 0.02):
            p.cylinder((0, y, z - 0.01), (0, y, z + 0.01), 0.006, 'Satin', n=6)
    po = mk('PU_Post', post)
    cl = mk('PU_Clamp', clamp, bevel=0.001)
    return KM.Piece('PPipe_Support', 'fixed', {'Post': [po], 'Clamp': [cl]}, levels=2,
                    lod={'PU_Post': (0.6,), 'PU_Clamp': (0.5,)},
                    pivots={'Post': (0, 0, 0), 'Clamp': (0, 0, SUPPORT_H)})


def build_kit():
    build_materials()
    return [build_straight(), build_elbow(), build_tee(), build_valve(), build_support()]


def look(args):
    """--look: a short run assembled from the pieces (support, straight, valve, tee, elbow), one contact sheet,
    triangles per piece."""
    import simulean_look as L
    pieces = build_kit()
    at = {'PPipe_Straight': (0, 0.0), 'PPipe_Valve': (0, PERIOD), 'PPipe_Tee': (0, PERIOD + SHORT),
          'PPipe_Elbow': (0, PERIOD + 2 * SHORT), 'PPipe_Support': (0, PERIOD / 2)}
    objs = []
    for pc in pieces:
        dx, dy = at[pc.name]
        for o in pc.parts:
            o.location.x += dx
            o.location.y += dy
            if pc.name != 'PPipe_Support':
                o.location.z += SUPPORT_H
            objs.append(o)
    for pc in pieces:
        print(f'    {pc.name:<16} LOD0 {sum(K.tri_count(o) for o in pc.parts):>6} tris ({len(pc.parts)} parts)')
    L.contact_sheet(PREFIX, objs, args.out, turn=180.0, quick=args.quick)


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=2048)
    ap.add_argument('--save', type=int, default=1024)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--look', action='store_true')
    ap.add_argument('--out', default='')
    ap.add_argument('--no-render', action='store_true')
    args = ap.parse_args(argv)
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene)
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    if args.look:
        look(args)
        return
    out_dir = args.out or OUT_DIR
    build_dir = args.out or BUILD_DIR
    os.makedirs(build_dir, exist_ok=True)
    os.makedirs(out_dir, exist_ok=True)
    pieces = build_kit()
    KM.bake_kit(pieces, out_dir, PREFIX, args.bake, args.save, ao_distance=0.15)
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        KM.rig(pc)
    KM.export_kit(pieces, out_dir)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build_dir, f'{PREFIX}.blend'))
    print(f'[process pipe] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
