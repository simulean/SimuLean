"""
SimuLean model: the automatic induction of a cross-belt (parcel loop) sorter.  Generic class of machine, no brands, no
marks.  The sorter itself (deck, carriers, chutes) is drawn by its scene component from its settings; this is the feed
that stands beside it.  One FBX in Art/Models/CrossBeltSorter/ with its own atlas / material (CrossBeltSorter.mat).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/cross_belt_sorter.py --
            [--bake 2048] [--save 512] [--quick] [--cpu] [--no-render] [--look | --baked] [--out DIR]

Frame (kit rules, simulean_modular): authored +X = Unity +X, authored +Y = Unity +Z, authored +Z = Unity +Y; exported
turned 180 deg (simulean_modular.rotate_to_export), so the Unity position of an authored (x, y, z) is (x, z, y).  A
station-frame piece: its flow runs along Unity +X, its left is Unity +Z, the origin is on the floor.  Sizes, sockets
and budgets: specs/CrossBeltSorter_Induction.json.  Metres.

CrossBeltSorter_Induction automatic induction for a feed parallel to the sorter, at deck height: a 0.36 m scan arch
             (aluminium frame, two top and two angled side scanner heads, a control box), a 30 deg belt curve to
             the left (centre-line radius 1.0), then a 1.82 m synchronising run at 30 deg to the sorter: a main
             belt and four narrow nose belts whose square ends step along the carrier edge (local z = 1.044); the
             frames stop short of the sorter's side cover, a nose beam on its flange carries the nose belts.
             Path_1 (0) -> Path_2 (arch exit) -> Path_3 (curve end) -> Path_4 (the carrier edge).  The machine side
             (motor, control box) is on -Z, away from the sorter.

    --look    no bake: LODs with the source materials, the spec check (exit code 1 on a miss) and a contact sheet beside
              a 1.75 m person
"""

import os
import sys
import argparse
import time
from math import sin, cos, atan2, radians, degrees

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
import simulean_look as L                   # noqa: E402
from simulean_kit import V, NB, finalize_material  # noqa: E402
import tugger_train as TT                   # noqa: E402  (mk, proxy, materials registry, export)
import warehouse_load_units as LU           # noqa: E402  (gpu_or_cpu)

NAME = 'CrossBeltSorter'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir(NAME)
BUILD_DIR = os.path.join(KIT, 'build')
GAP = 0.002
IN = f'{NAME}_Induction'


def val(piece, key):
    return L.value(piece, key)


def sock(piece, key):
    """A spec socket in the authored frame."""
    x, y, z = L.socket(piece, key)
    return (x, z, y)


# --- the sorter it feeds: what the induction must meet ---
DECK = 1.50                 # belt top
EDGE = 0.425                # half the carriers' width: Path_4 is on this edge
COVER_HW = 0.50             # side cover outer face (half width)
COVER_TOP = 1.415           # top of the cover flange

# --- induction ---
ARCH = val(IN, 'scan_arch')
IR = val(IN, 'curve_radius')
IDEG = val(IN, 'curve_deg')
IBELT = val(IN, 'belt')
BW = 0.325                  # carton-line belt half width (650 between frames, design a.1)
FW = 0.38                   # frame half width (0.76 outside)

MATS = TT.MATS
WEIGHTS = TT.WEIGHTS
mk = TT.mk


def belt_material(name):
    """Carrier belt: dark grey fabric-backed PVC, matte, a fine weave, no dust film (it is wiped by the parcels)."""
    mat = bpy.data.materials.get(name)
    if mat:
        bpy.data.materials.remove(mat)
    mat = bpy.data.materials.new(name)
    nb = NB(mat)
    weave = nb.noise(1.0, 3, 0.5, vec=nb.scaled(260.0, 260.0, 260.0))
    col = nb.mixc(nb.mr(weave, 0.3, 0.7), (0.034, 0.036, 0.039), (0.052, 0.054, 0.058))
    return finalize_material(nb, col, nb.mr(weave, 0.3, 0.7, 0.66, 0.76), 0.0, nb.bump(weave, 0.08, 0.0003))


def build_materials():
    MATS.clear()
    MATS.update({
        'Cover': M.paint('Cover', (0.56, 0.57, 0.56), rough=0.40, wear=0.5),
        'Frame': M.paint('Frame', (0.30, 0.31, 0.32), rough=0.42, wear=0.6),
        'Belt': belt_material('Belt'),
        'Alu': M.galvanised('Alu', rough=0.38),
        'Steel': M.dark_steel('Steel'),
        'Dark': M.plastic('Dark', color=(0.018, 0.018, 0.02), rough=0.45),
        'Scanner': M.plastic('Scanner', color=(0.42, 0.43, 0.44), rough=0.45),
        'Glass': M.glass('Glass'),
        'LensG': M.lens('LensG', (0.10, 0.85, 0.30)),
    })


# =============================================================================
# geometry helpers
# =============================================================================

def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def place(x, y, yaw):
    """Authored placement: translation on the floor + yaw (rad) about Z."""
    return Matrix.Translation((x, y, 0.0)) @ Matrix.Rotation(yaw, 4, 'Z')


def obox(p, Mx, lo, hi, mat):
    """A box given in a local frame (lo, hi corners), placed by the 4x4 matrix Mx (translation + yaw)."""
    lo, hi = V(lo), V(hi)
    p.box(Mx @ ((lo + hi) / 2), hi - lo, mat, rot=Mx.to_3x3())


def local(p, Mx, fn):
    """Build with fn(p) in a local frame, then move the new vertices by Mx."""
    n0 = len(p.bm.verts)
    fn(p)
    p.bm.verts.ensure_lookup_table()
    p.transform_verts(p.bm.verts[n0:], Mx)


def stadium(x0, x1, z0, z1, seg=3):
    """A belt's side profile (x, z): a slab with round ends, CCW."""
    return K.rrect(x1 - x0, z1 - z0, (z1 - z0) / 2, seg, cx=(x0 + x1) / 2, cy=(z0 + z1) / 2)


def sweep_profile(p, frames, profile, mat, cap=False):
    """Sweep a closed (across, z) profile along frames [(x, y, nx, ny)]: point + across * left normal."""
    rings = [[V((x + a * nx, y + a * ny, z)) for a, z in profile] for x, y, nx, ny in frames]
    return p.loft(rings, mat, cap0=cap, cap1=cap)


def box_profile(a0, a1, z0, z1):
    return [(a0, z0), (a1, z0), (a1, z1), (a0, z1)]


class Unit:
    """The piece: its parts, a decimation plan per part ((r1, r2), None = dropped at that level) and its sockets."""

    def __init__(self, name, parts, plan, sockets):
        self.piece = KM.Piece(name, 'fixed', {None: parts}, levels=3, pivots={}, parents={}, sockets=dict(sockets))
        self.name = name
        self.parts = list(parts)
        self.plan = plan
        self.paths = dict(sockets)
        self.nodes = {None: parts}
        self.proxies = {}


# =============================================================================
# CrossBeltSorter_Induction
# =============================================================================

S3 = ARCH + IR * radians(IDEG)
P3 = V((ARCH + IR * sin(radians(IDEG)), IR * (1 - cos(radians(IDEG))), 0.0))
PHI = radians(IDEG)
U_MAIN = 1.0                                # main sync belt end (u along the 30 deg run); the nose belts follow
STRANDS = 4


def ind_frame(s):
    """(x, y, phi) on the induction centre line at length s."""
    if s <= ARCH:
        return s, 0.0, 0.0
    if s <= S3:
        t = (s - ARCH) / IR
        return ARCH + IR * sin(t), IR * (1 - cos(t)), t
    u = s - S3
    return P3.x + u * cos(PHI), P3.y + u * sin(PHI), PHI


def ind_frames(s0, s1, n_arc=6):
    ss = [s0]
    for k in range(1, n_arc):
        s = ARCH + (S3 - ARCH) * k / n_arc
        if s0 < s < s1:
            ss.append(s)
    for s in (ARCH, S3):
        if s0 < s < s1:
            ss.append(s)
    ss = sorted(set(ss + [s1]))
    out = []
    for s in ss:
        x, y, ph = ind_frame(s)
        out.append((x, y, -sin(ph), cos(ph)))
    return out


def ind_place(s, h=0.0):
    x, y, ph = ind_frame(s)
    return place(x - h * sin(ph), y + h * cos(ph), ph)


def u_end_side(h):
    """u (along the 30 deg run) where the offset line h meets the carrier edge line (local y = Path_4's)."""
    y4 = sock(IN, 'Path_4')[1]
    return (y4 - P3.y - h * cos(PHI)) / sin(PHI)


def build_induction():
    # The frames stop where they would reach the sorter's side cover (its outer face is COVER_HW - EDGE before the
    # carrier edge); the nose belts run on over it, carried by a nose beam that rests on the cover flange.
    back = (COVER_HW - EDGE + 0.01) / sin(PHI)
    L_END = u_end_side(FW) - back                # the left frame (sorter side) reaches the edge first
    R_END = u_end_side(-BW - 0.004) - back       # the right frame: where its inner face would meet it
    M30 = Matrix.Translation(P3) @ Matrix.Rotation(PHI, 4, 'Z')
    sw = (2 * BW - (STRANDS - 1) * 0.016) / STRANDS
    strands = []
    for k in range(STRANDS):
        o = -BW + sw / 2 + k * (sw + 0.016)
        strands.append((o, u_end_side(o + sw / 2) - 0.006))

    def frames(p):
        for side, s_end in ((1, S3 + L_END), (-1, S3 + R_END)):
            prof = box_profile(min(side * BW, side * FW), max(side * BW, side * FW), 1.38, DECK + 0.02)
            sweep_profile(p, ind_frames(0.0, s_end), prof, 'Cover', cap=True)
        # nose beam under the stepped belt ends, along the carrier edge
        y4 = sock(IN, 'Path_4')[1]
        yb0, yb1 = y4 - (COVER_HW - EDGE) + 0.012, y4 - 0.03            # over the cover flange (top COVER_TOP)
        xl = (M30 @ V((u_end_side(FW) - (y4 - yb0) / sin(PHI), FW, 0))).x
        xr = (M30 @ V((u_end_side(-BW) - (y4 - yb1) / sin(PHI), -BW, 0))).x
        bx(p, xl, xr, yb0, yb1, COVER_TOP, COVER_TOP + 0.035, 'Frame')
        obox(p, M30, (U_MAIN + 0.005, -BW, 1.40), (U_MAIN + 0.045, BW, 1.445), 'Frame')

    legs = [(0.18, (1, -1)), (ARCH + IR * radians(IDEG / 2), (1, -1)), (S3 + 0.5, (1, -1)),
            (S3 + L_END - 0.12, (1, -1)), (S3 + 1.9, (-1,))]

    def posts(p):
        for s, sides in legs:
            for side in sides:
                obox(p, ind_place(s), (-0.025, side * 0.355 - 0.025, 0.012), (0.025, side * 0.355 + 0.025, 1.38),
                     'Frame')

    def leg_details(p):
        for s, sides in legs:
            Mx = ind_place(s)
            for side in sides:
                a, b = sorted((side * 0.33, side * 0.385))
                obox(p, Mx, (-0.07, a, 0.0), (0.07, b, 0.012), 'Steel')
            if len(sides) == 2:
                obox(p, Mx, (-0.02, -0.33, 0.28), (0.02, 0.33, 0.32), 'Frame')
                obox(p, Mx, (-0.025, -0.33, 1.33), (0.025, 0.33, 1.38), 'Frame')
        obox(p, M30, (0.25, -0.30, 1.24), (0.45, -0.10, 1.37), 'Dark')            # drive, machine side
        local(p, M30, lambda q: q.cylinder((0.35, -0.10, 1.30), (0.35, 0.10, 1.30), 0.06, 'Frame', n=10))

    def belts(p):
        bx_ = lambda q, x0, x1, y0, y1, z0, z1: q.extrude(stadium(x0, x1, z0, z1), 'Y', y0, y1, 'Belt')  # noqa
        bx_(p, 0.005, ARCH - 0.005, -BW, BW, DECK - 0.06, DECK)                        # under the arch
        sweep_profile(p, ind_frames(ARCH + 0.004, S3 - 0.004), box_profile(-BW, BW, DECK - 0.06, DECK), 'Belt',
                      cap=True)                                                       # belt curve
        local(p, M30, lambda q: bx_(q, 0.004, U_MAIN, -BW, BW, DECK - 0.06, DECK))     # synchronising belt
        for o, ue in strands:                                                         # nose belts
            local(p, M30, lambda q, o=o, ue=ue: bx_(q, U_MAIN + 0.05, ue, o - sw / 2, o + sw / 2, DECK - 0.04,
                                                     DECK))

    def arch(p):
        top = 2.40
        for x in (0.02, ARCH - 0.02):
            for s in (-1, 1):
                bx(p, x - 0.02, x + 0.02, s * 0.355 - 0.02, s * 0.355 + 0.02, DECK + 0.02, top - 0.04, 'Alu')
            bx(p, x - 0.02, x + 0.02, -0.375, 0.375, top - 0.04, top, 'Alu')
        for s in (-1, 1):
            bx(p, 0.0, ARCH, s * 0.355 - 0.02, s * 0.355 + 0.02, top - 0.04, top, 'Alu')
            bx(p, 0.0, ARCH, s * 0.355 - 0.02, s * 0.355 + 0.02, DECK + 0.02, DECK + 0.06, 'Alu')

    def heads(p):
        top = 2.40
        for x0, y0 in ((0.05, -0.20), (0.17, 0.04)):                                  # top heads
            bx(p, x0, x0 + 0.14, y0, y0 + 0.16, 2.20, top - 0.04, 'Scanner')
            bx(p, x0 + 0.02, x0 + 0.12, y0 + 0.02, y0 + 0.14, 2.193, 2.20, 'Glass')
        for s in (-1, 1):                                                             # side heads, angled down
            rot = Matrix.Rotation(radians(-s * 40.0), 3, 'X')
            c = V((ARCH / 2, s * 0.265, 2.25))
            p.box(c, (0.12, 0.10, 0.13), 'Scanner', rot=rot)
            p.box(c + rot @ V((0, -s * 0.052, 0.0)), (0.09, 0.006, 0.09), 'Glass', rot=rot)
        bx(p, ARCH - 0.04, ARCH + 0.02, -0.375, -0.335, 1.72, 1.92, 'Scanner')       # control box, machine side
        p.cylinder((ARCH + 0.02, -0.355, 1.88), (ARCH + 0.028, -0.355, 1.88), 0.012, 'LensG', n=8)
        for s in (-1, 1):                                                             # photo-eyes at the exit
            bx(p, ARCH + 0.03, ARCH + 0.06, s * 0.355 - 0.02, s * 0.355 + 0.02, DECK + 0.02, DECK + 0.06, 'Dark')

    parts = [mk('CI_Frame', frames, 0.003, weight=0.6), mk('CI_Posts', posts, 0.0, weight=0.5),
             mk('CI_Legs', leg_details, 0.0, weight=0.5), mk('CI_Belts', belts, 0.0, weight=0.5),
             mk('CI_Arch', arch, 0.0, weight=0.9), mk('CI_Heads', heads, 0.003, weight=1.0)]
    plan = {'CI_Frame': (0.5, 0.15), 'CI_Posts': (1.0, 0.5), 'CI_Legs': (0.5, None), 'CI_Belts': (0.6, 0.2),
            'CI_Arch': (1.0, 0.2), 'CI_Heads': (0.5, None)}
    x3, y3 = P3.x, P3.y
    u = IBELT
    paths = {'Path_1': (0.0, 0.0, DECK), 'Path_2': (ARCH, 0.0, DECK), 'Path_3': (x3, y3, DECK),
             'Path_4': (x3 + u * cos(PHI), y3 + u * sin(PHI), DECK)}
    return Unit(IN, parts, plan, paths)


# =============================================================================
# LODs, bake, export
# =============================================================================

def build_lods(unit):
    stem = f'{unit.name}__{unit.name}'
    levels = []
    for lvl in (1, 2):
        keep = []
        for p in unit.parts:
            rule = unit.plan.get(p.name, (1.0, 1.0))[lvl - 1]
            if rule is not None:
                keep.append(K.make_lod(p, rule, f'{p.name}_L{lvl}', sharp=40))
        levels.append(K.join(keep, f'{stem}_LOD{lvl}'))
    unit.piece.meshes[None] = [K.join(list(unit.parts), f'{stem}_LOD0')] + levels


def bake(unit, bake_size, save_size):
    K.atlas_unwrap(unit.parts, margin=GAP, weights=WEIGHTS)
    scene = bpy.context.scene
    scene.world = scene.world or bpy.data.worlds.new('BakeWorld')
    scene.world.light_settings.distance = 0.3
    margin = max(2, int(GAP * bake_size / 2))
    paths = LU.gpu_or_cpu(K.bake_texture_set, unit.parts, OUT_DIR, NAME, bake_size, save_size, margin=margin)
    K.assign_single_material(unit.parts, K.make_runtime_material(NAME, paths))


# =============================================================================
# --look
# =============================================================================

def levels_of(unit):
    return [[m] for m in unit.piece.meshes[None]]


def measure(unit):
    p1, p2, p3, p4 = (V(unit.paths[f'Path_{k}']) for k in range(1, 5))
    d = p4 - p3
    return {'scan_arch': p2.x - p1.x, 'curve_radius': IR, 'curve_deg': degrees(atan2(p3.y, p3.x - p2.x)) * 2,
            'belt': d.length, 'belt_angle_deg': degrees(atan2(d.y, d.x)),
            'arch_top': float(L.bounds(levels_of(unit)[0])[1][2])}


def look(args, unit):
    build_lods(unit)
    bpy.context.view_layer.update()
    lv = levels_of(unit)
    ok = L.check(unit.name, {unit.name: lv}, unit.paths, measure(unit))
    if not args.no_render:
        extras = [
            dict(name='scan arch and 30 deg curve', loc=(-1.1, -1.7, 2.5), target=(0.3, 0.05, 1.8), lens=30),
            dict(name='nose belts at the carrier edge', loc=(2.4, -0.45, 3.7), target=(2.5, 0.75, DECK), lens=35),
        ]
        L.contact_sheet(NAME, lv[0], args.out, lods=lv[1:], extras=extras, quick=args.quick)
    return ok


def main():
    global OUT_DIR, BUILD_DIR
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=2048)
    ap.add_argument('--save', type=int, default=512)
    args = L.parse(L.add_args(ap))
    if args.baked:
        blend = os.path.join(args.out or BUILD_DIR, f'{NAME}.blend')
        L.baked_sheet(IN, blend, args.out, piece=IN, quick=args.quick)
        return
    if args.out:
        OUT_DIR = BUILD_DIR = args.out
        os.makedirs(args.out, exist_ok=True)
    if args.quick:
        args.bake, args.save = 1024, 512
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    build_materials()
    unit = build_induction()
    if args.look:
        if not args.out:
            BUILD_DIR = os.path.join(KIT, 'build')
        ok = look(args, unit)
        print(f'[sorter] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    TT.OUT_DIR = OUT_DIR
    os.makedirs(OUT_DIR, exist_ok=True)
    bake(unit, args.bake, args.save)
    build_lods(unit)
    pieces = [unit.piece]
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    TT.export([unit])
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{NAME}.blend'))
    print(f'[sorter] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
