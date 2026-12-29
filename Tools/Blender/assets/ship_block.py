"""
SimuLean kit: the side block of the reference merchant ship -- the bottom shell turning into the side shell through the
bilge, the double bottom, the hopper and the double side.  It goes on either side of the double-bottom block of
ship_stages.py and is made of the same steel: the same length, floors, open frames, longitudinals and double-bottom height
(specs/ShipStages.json), so the three make a stretch of hull 24 m wide.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/ship_block.py -- [--quick] [--bake 4096] [--save 2048] [--look] [--out DIR]

Outputs (one FBX, its texture set and material ShipBlock.mat)
    Assets/SimuLean.Packs/Shipbuilding/Art/Models/ShipBlock/Block_Side.fbx, ShipBlock_*.png; Tools/Blender/build/ShipBlock.blend

| piece      | what (L x B x H, m)                                                                                    |
|------------|--------------------------------------------------------------------------------------------------------|
| Block_Side | 14.4 x 6.0 x 7.2, side shell at +Y, the deck beside the hatches on top: open at the butts and inboard  |

Frame as in ship_stages.py: the root on the floor at the centre of the footprint.  Turned half a turn it is the other side.
Nodes: LoadSocket, Lug_1..4 (the holes: 1 and 2 on the tank top, 3 and 4 on top of the double side).
"""

import os
import sys
import argparse
import time
from math import pi, sin, cos, sqrt

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
from mathutils import Vector                # noqa: E402
from simulean_library import library_dir    # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as LK                  # noqa: E402
import ship_stages as S                     # noqa: E402

PREFIX = 'ShipBlock'
OUT_DIR = library_dir(PREFIX)

_v = lambda key: LK.value('Block_Side', key)                                 # noqa: E731
L, H, T = S.L, S.H, S.T_SHELL
B, D = _v('breadth'), _v('depth')
SIDE, BILGE, HOPPER = _v('double_side'), _v('bilge_radius'), _v('hopper')
STRINGER = _v('stringer')
Y_IN, Y_OUT = -B / 2, B / 2                                                  # the edge at the bottom block, the side shell
Y_WALL = Y_OUT - SIDE                                                        # the hold's wall
Y_FOOT = Y_WALL - HOPPER                                                     # where the hopper meets the tank top


# =============================================================================
# sections: open (y, z) polylines thickened towards their left
# =============================================================================

def _seg_normal(a, b):
    dy, dz = b[0] - a[0], b[1] - a[1]
    n = sqrt(dy * dy + dz * dz)
    return (-dz / n, dy / n)          # left normal


def offset_polyline(pts, t):
    """Offset an open polyline by t along its left normal (mitred joints)."""
    out = []
    for i, p in enumerate(pts):
        if i == 0:
            n = _seg_normal(pts[0], pts[1])
            k = 1.0
        elif i == len(pts) - 1:
            n = _seg_normal(pts[-2], pts[-1])
            k = 1.0
        else:
            n0, n1 = _seg_normal(pts[i - 1], p), _seg_normal(p, pts[i + 1])
            ny, nz = n0[0] + n1[0], n0[1] + n1[1]
            ln = sqrt(ny * ny + nz * nz)
            n = (ny / ln, nz / ln)
            k = 1.0 / max(0.3, n[0] * n0[0] + n[1] * n0[1])
        out.append((p[0] + n[0] * t * k, p[1] + n[1] * t * k))
    return out


def arc(cy, cz, r, a0, a1, n):
    return [(cy + r * cos(a0 + (a1 - a0) * i / n), cz + r * sin(a0 + (a1 - a0) * i / n))
            for i in range(n + 1)]


def plate_strip(p, pts, t, x0, x1, mat_out, mat_in):
    """A plate of thickness t following the open (y, z) polyline `pts`,
    thickened towards its left normal, running x0..x1.  mat_out on the
    polyline's face, mat_in on the offset face and the cut edges."""
    a = pts
    b = offset_polyline(pts, t)
    n = len(a)
    verts = ([Vector((x0, y, z)) for y, z in a] + [Vector((x1, y, z)) for y, z in a] +
             [Vector((x0, y, z)) for y, z in b] + [Vector((x1, y, z)) for y, z in b])
    A0, A1, B0, B1 = 0, n, 2 * n, 3 * n
    faces, mats = [], []
    for i in range(n - 1):
        faces += [(A0 + i, A0 + i + 1, A1 + i + 1, A1 + i),
                  (B0 + i, B1 + i, B1 + i + 1, B0 + i + 1),
                  (A0 + i, B0 + i, B0 + i + 1, A0 + i + 1),
                  (A1 + i, A1 + i + 1, B1 + i + 1, B1 + i)]
        mats += [mat_out, mat_in, mat_in, mat_in]
    faces += [(A0, A1, B1, B0), (A0 + n - 1, B0 + n - 1, B1 + n - 1, A1 + n - 1)]
    mats += [mat_in, mat_in]
    p.add(verts, faces, mats)


SHELL = [(Y_IN, 0.0)] + arc(Y_OUT - BILGE, BILGE, BILGE, -pi / 2, 0.0, 10) + [(Y_OUT, D)]
INNER = [(Y_WALL, D), (Y_WALL, H + HOPPER), (Y_FOOT, H), (Y_IN, H)]          # hold side: wall, hopper, tank top
SHELL_IN, INNER_IN = offset_polyline(SHELL, T), offset_polyline(INNER, S.T_TOP)


def bulb(p, y, z, ny, nz, h, t=0.012):
    """A bulb flat along x, standing at (y, z) on a plate whose inner normal is (ny, nz)."""
    prof = [(-t / 2, 0.0), (t / 2, 0.0), (t / 2, h - 0.05), (t / 2 + 0.032, h - 0.022), (t / 2 + 0.028, h), (-t / 2, h)]
    p.extrude([(y + nz * a + ny * b, z - ny * a + nz * b) for a, b in prof], 'X', -L / 2, L / 2, 'Shell')


def plates(p):
    plate_strip(p, SHELL, T, -L / 2, L / 2, 'Shell', 'Shell')
    plate_strip(p, INNER, S.T_TOP, -L / 2, L / 2, 'Shell', 'Shell')
    p.box_minmax((-L / 2, Y_IN, D - S.T_TOP), (L / 2, Y_OUT, D), 'Shell')        # the deck, over the hold as far as the hatch
    for z in (2.7, 4.7, 6.7):                                                 # the plates' seams on the side shell
        p.add([Vector((x, Y_OUT + 0.002, z + d)) for x, d in ((-L / 2, -.015), (-L / 2, .015), (L / 2, .015), (L / 2, -.015))],
              [(0, 1, 2, 3)], 'Weld', recalc=False)
    S.quad_x(p, -L / 2, L / 2, Y_IN + S.PLATE_W, H + 0.002)
    S.quad_y(p, Y_IN, Y_FOOT, 0.0, H + 0.003)


def longitudinals(p):
    for y in S.long_ys(B):
        if y < Y_OUT - BILGE - 0.1:
            bulb(p, y, T, 0, 1, S.LONG_H)
        if y < Y_FOOT - 0.1:
            bulb(p, y, H - S.T_TOP, 0, -1, S.TOP_H)
    for a in (-pi / 3, -pi / 6):                                              # round the bilge
        bulb(p, Y_OUT - BILGE + (BILGE - T) * cos(a), BILGE + (BILGE - T) * sin(a), -cos(a), -sin(a), S.LONG_H)
    z = BILGE + S.LONG_S / 2
    while z < D - 0.2:
        bulb(p, Y_OUT - T, z, -1, 0, S.LONG_H)
        if z > H + HOPPER + 0.2:
            bulb(p, Y_WALL + S.T_TOP, z, 1, 0, S.TOP_H)
        z += S.LONG_S


def frames(p):
    p.box_minmax((-L / 2, Y_WALL + S.T_TOP, STRINGER - 0.006), (L / 2, Y_OUT - T, STRINGER + 0.006), 'Inner')
    p.box_minmax((-L / 2, Y_FOOT - 0.006, T), (L / 2, Y_FOOT + 0.006, H - S.T_TOP), 'Inner')      # girder at the hopper's foot
    for x in S.FLOORS + S.FRAMES:                                             # the deck's beams, bracketed to the hold's wall
        p.extrude([(Y_IN, D - S.T_TOP), (Y_IN, D - 0.35), (Y_WALL - 1.2, D - 0.45), (Y_WALL, D - 1.6), (Y_WALL, D - S.T_TOP)],
                  'X', x - 0.006, x + 0.006, 'Inner')
    p.box_minmax((-L / 2, Y_IN, D - 0.5), (L / 2, Y_IN + 0.02, D), 'Inner')   # the girder along the hatch
    for x in S.FRAMES:                                                        # open frames near the butts, a face bar on each
        for line, deep in ((SHELL_IN, 0.55), (INNER_IN, 0.45)):
            face = offset_polyline(line, deep)
            p.extrude(line + face[::-1], 'X', x - 0.006, x + 0.006, 'Inner')
            plate_strip(p, face, 0.015, x - 0.075, x + 0.075, 'Inner', 'Inner')


HOLES = ((-2.2, 0.9, 0.40, 0.28), (-0.8, 0.9, 0.40, 0.28), (1.2, 1.5, 0.45, 0.45), (2.25, 3.6, 0.30, 0.45), (2.25, 5.3, 0.30, 0.45),
         (2.25, 6.4, 0.30, 0.40))                                             # lightening holes: y, z, half axes


def webs():
    """The plate webs, one over each floor of the bottom block: floor, hopper and side in one plate."""
    p = K.Part('BSD_webs')
    for x in S.FLOORS:
        p.extrude(SHELL_IN + INNER_IN, 'X', x - 0.006, x + 0.006, 'Inner')
    ob, cut = p.build(S.MATS), K.Part('BSD_cut')
    for y, z, a, b in HOLES:
        cut.extrude([(y + a * c[0], z + b * c[1]) for c in K.circle(1.0, 20)], 'X', -L, L, 'Weld')
    K.boolean(ob, cut.build(S.MATS))
    K.finish(ob, 0.0, 1, 40, 40)
    return ob


LUG_Y = (Y_IN + 0.75, (Y_WALL + Y_OUT) / 2)


def build_side():
    ends = (S.FLOORS[0], S.FLOORS[-1])

    def low(p):
        for x in ends:
            S.lug(p, x, LUG_Y[0], H)
    pc = S.piece('Block_Side', [([S.mk('BSD_plates', plates), S.mk('BSD_longs', longitudinals), S.mk('BSD_frames', frames)], S.PLATES),
                                ([webs()], S.WEBS),
                                ([S.mk('BSD_low', low), S.web_lugs(ends, LUG_Y[1:], D)], S.FITTINGS)], D)
    pc.sockets.update({f'Lug_{i}': (x, y, z + S.LUG_HOLE) for i, (x, y, z) in enumerate(
        [(x, LUG_Y[0], H) for x in ends] + [(x, LUG_Y[1], D) for x in ends], 1)})
    return pc


def preview(path):
    """The stretch of hull the two blocks make, and the side block alone."""
    scene = bpy.context.scene
    for y, turn in ((9.0, 0.0), (-9.0, pi)):
        for o in build_side().parts:
            S.moved(o, at=(0, y, 0), rot=(0, 0, turn))
    S.build_block()
    for o in build_side().parts:
        S.moved(o, at=(24, 0, 0))
    KM.studio(scene, k=10.0, floor=200.0)
    KM.render(scene, KM.camera(scene, 'PreviewCam', (-32, -27, 21), (4, 0, 2.0), lens=40), path, res=(1500, 900), samples=32)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    args = LK.parse(LK.add_args(ap))
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    K.setup_cycles_gpu(K.reset_scene(), backends=('CUDA', 'HIP', 'ONEAPI', 'METAL'))   # OptiX bakes black
    S.build_materials()
    os.makedirs(S.BUILD_DIR, exist_ok=True)
    if args.look:
        pc = build_side()
        ok = LK.check('Block_Side', {pc.name: [pc.parts]})
        K.remove_objects(pc.parts)
        preview(os.path.join(args.out or S.PREVIEW_DIR, 'ship_block_look.png'))
        sys.exit(0 if ok else 1)
    out = args.out or OUT_DIR
    pc = build_side()
    old_slot, KM.SLOT = KM.SLOT, 18.0
    try:
        KM.bake_kit([pc], out, PREFIX, args.bake, args.save, ao_distance=0.4)
    finally:
        KM.SLOT = old_slot
    KM.build_lods(pc)
    KM.report([pc])
    KM.rotate_to_export([pc])
    S.export_one_by_one([pc], out)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(S.BUILD_DIR, f'{PREFIX}.blend'))
    print(f'[ship block] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
