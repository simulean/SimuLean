"""
SimuLean asset: a plain 1 L bottle (round, milk-style: white HDPE body, a pale blue label band, a screw cap),
Ø 85 x 225 mm, the item a filler fills and a packer puts into a tote (12 = 4 x 3 in the library small load carrier
400 x 300, interior about 370 x 270).  Generic: no brand, print or signature shape.  Built on the WarehouseLoadUnits
kit's helpers (parts, proxies, the bake and the LOD assembly) as the SmallCarton is, with its own small texture set.

Run (Blender 5.x, no add-ons):
    blender -b --factory-startup -P Tools/Blender/assets/bottle.py -- [--bake 2048] [--save 512] [--quick]
            [--cpu] [--no-render] [--look] [--out DIR]

    --look     no bake: the spec check (specs/Bottle.json; exit code 1 on a miss) and a render of the source materials
    --out DIR  every output (maps, FBX, .blend) into DIR: a test bake that touches nothing in the repository

Outputs
    Assets/SimuLean.Packs/Continuous/Art/Models/Bottle/Bottle.fbx
    Assets/SimuLean.Packs/Continuous/Art/Models/Bottle/Bottle_{Albedo,MetallicSmoothness,Normal,Occlusion,Emission}.png
    Tools/Blender/build/Bottle.blend, Tools/Blender/previews/bottle.png

Frame: the WarehouseLoadUnits kit's (round, so no front; pivot = bottom centre, up = Unity +Y, metres).
TopSocket (0, 0.225, 0): the top of the cap.
LODs: LOD0 the lathed parts (24 sides), LOD1 an 8-sided and LOD2 a 6-sided proxy around them, their maps baked
from LOD0 (WarehouseLoadUnits.transfer_to_proxies through `bake`).
"""

import os
import sys
import argparse
import time
from math import cos, pi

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
import simulean_look as SL                  # noqa: E402
import warehouse_load_units as WL           # noqa: E402

NAME = 'Bottle'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir(NAME)

H = SL.value(NAME, 'height')                # 0.225: base to the top of the cap
R = SL.value(NAME, 'diameter') / 2          # 0.0425: the body
SIDES = 24

# the body's profile (height, radius) from the base up: a pushed-up base, the straight wall, a round shoulder, the
# neck with its finish (the cap covers it)
BODY = [(0.000, 0.030), (0.002, 0.038), (0.007, R - 0.0005), (0.012, R), (0.150, R), (0.163, R - 0.002),
        (0.178, 0.034), (0.192, 0.025), (0.200, 0.019), (0.204, 0.018), (0.212, 0.018)]
LABEL = (0.055, 0.140)                      # the label band (height range), 0.6 mm proud of the wall
CAP = [(0.203, 0.0205), (0.222, 0.0205), (H, 0.0185)]   # ribbed skirt to a domed top


def build():
    WL.MATS.clear()
    WL.WEIGHTS.clear()
    WL.MATS['BottleBody'] = M.plastic('BottleBody', color=(0.80, 0.80, 0.78), rough=0.32, grain=0.04)
    WL.MATS['BottleLabel'] = M.plastic('BottleLabel', color=(0.62, 0.70, 0.78), rough=0.6, grain=0.02)
    WL.MATS['BottleCap'] = M.plastic('BottleCap', color=(0.02, 0.10, 0.36), rough=0.45, grain=0.12)
    WL.MATS['Lid'] = M.plastic('Lid', color=(0.12, 0.125, 0.13), rough=0.55, grain=0.1)   # the proxies' stand-in

    body = WL.mk('BottleBody', lambda p: p.lathe(BODY, SIDES, 'BottleBody', axis='Z', cap1=True), 0.0015, 1, weight=1.0)
    label = WL.mk('BottleLabel', lambda p: p.lathe([(LABEL[0], R + 0.0006), (LABEL[1], R + 0.0006)], SIDES, 'BottleLabel',
                                                   axis='Z', cap0=False, cap1=False), 0.0, 1, weight=1.2)
    cap = WL.mk('BottleCap', lambda p: p.lathe(CAP, SIDES, 'BottleCap', axis='Z'), 0.001, 1, weight=1.6)

    # the proxies stand just outside the round parts (their faces at the radius), so the rays meet the body inwards
    def around(n, profile):
        k = 1 / cos(pi / n)
        return lambda p: p.lathe([(t, r * k + 0.001) for t, r in profile], n, 'Lid', axis='Z')
    l1 = WL.proxy(f'{NAME}_P1', around(8, [(0.0, R), (0.152, R), (0.180, 0.033), (0.203, 0.021), (H, 0.020)]), WL.W1)
    l2 = WL.proxy(f'{NAME}_P2', around(6, [(0.0, R), (0.160, R), (H, 0.021)]), WL.W2)
    # reach: the transfer starts its rays 0.02 m out along the normal (simulean_kit.transfer_to_proxies), then the gap
    unit = WL.Unit(NAME, [body, label, cap], l1, l2, (0.04, 0.045), {'TopSocket': (0, 0, H)})
    return unit


def preview(unit, quick, path):
    """Twelve bottles as the tote's 4 x 3 layer, and one on its own."""
    scene = bpy.context.scene
    for o in [unit.piece.root] + list(unit.piece.root.children_recursive):
        o.hide_render = True                # the exported piece (every LOD at the origin)
    KM.studio(scene, k=1.4, floor=40)
    coll = K.collection('Preview')
    for i in range(4):
        for j in range(3):
            KM.place(unit.piece, Matrix.Translation((-0.135 + 0.09 * i, -0.09 + 0.09 * j, 0)), coll)
    KM.place(unit.piece, Matrix.Translation((0.40, 0.0, 0)), coll)
    KM.render(scene, KM.camera(scene, 'Cam_Bottle', (0.75, -1.0, 0.75), (0.12, 0.0, 0.10), 40),
              path, (900, 600) if quick else (1400, 900), 32 if quick else 128)


def look(unit, quick, path):
    """--look: the spec check (LOD0 = the source parts, joined into one renderer at export) and the source materials."""
    ok = SL.check(NAME, {NAME: [(list(unit.parts), 1)] + [[p] for p in unit.proxies]}, dict(unit.piece.sockets))
    scene = bpy.context.scene
    KM.studio(scene, k=1.0)
    for i, p in enumerate(unit.proxies, 1):
        p.location.x += 0.15 * i            # the proxies beside LOD0
    KM.render(scene, KM.camera(scene, 'Cam_Look', (0.35, -0.75, 0.35), (0.15, 0.0, 0.11), 40),
              path, (1200, 700) if quick else (1600, 900), 24 if quick else 96)
    return ok


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=2048)
    ap.add_argument('--save', type=int, default=512)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--no-render', action='store_true')
    ap.add_argument('--look', action='store_true')
    ap.add_argument('--out', default='')
    args = ap.parse_args(argv)
    if args.quick:
        args.bake, args.save = 1024, 512
    out_dir = os.path.abspath(args.out) if args.out else OUT_DIR
    build_dir = os.path.abspath(args.out) if args.out else WL.BUILD_DIR
    preview_dir = os.path.abspath(args.out) if args.out else WL.PREVIEW_DIR
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    for d in (out_dir, build_dir, preview_dir):
        os.makedirs(d, exist_ok=True)
    unit = build()
    if args.look:
        ok = look(unit, args.quick, os.path.join(preview_dir, 'bottle_look.png')) if not args.no_render else \
            SL.check(NAME, {NAME: [(list(unit.parts), 1)] + [[p] for p in unit.proxies]}, dict(unit.piece.sockets))
        print(f'[bottle] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    WL.PREFIX = NAME                        # the texture set's name (WL.bake writes <PREFIX>_*.png)
    WL.bake([unit], out_dir, args.bake, args.save, variant=False)
    WL.assemble_lods([unit])
    KM.report([unit.piece])
    KM.rotate_to_export([unit.piece])
    root = KM.rig(unit.piece)
    K.export_fbx(root, os.path.join(out_dir, f'{NAME}.fbx'))
    for o in root.children_recursive:
        if o.type == 'EMPTY':
            o.name = f'{o.name}_{NAME}'
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build_dir, f'{NAME}.blend'))
    if not args.no_render:
        preview(unit, args.quick, os.path.join(preview_dir, 'bottle.png'))
    print(f'[bottle] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
