"""
SimuLean kit: the equipment of a ship block shop -- the dressing that makes a hull-steel workshop read as one.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/shipyard_shop.py -- [--quick] [--cpu] [--look] [--only A,B]

Outputs (a kit: one FBX per piece, one shared texture set / material ShipyardShop.mat)
    Assets/SimuLean.Packs/Shipbuilding/Art/Models/ShipyardShop/<Piece>.fbx, ShipyardShop_*.png; Tools/Blender/build/ShipyardShop.blend

| piece                | what (L x B x H, m)                                                                       |
|----------------------|-------------------------------------------------------------------------------------------|
| PlasmaCuttingTable   | CNC plasma cutting table 9.6 x 3.4: water bed with slats, two rails, a portal with two   |
|                      | torch carriages and a cable chain, operator desk at the front (-Z); bed top 0.70 m        |
| PlateStack           | a stack of 12 plates 7.5 x 2.2 on dunnage (plate stockyard), top 0.42 m                   |
| ProfileRack          | a cantilever rack 6.0 x 1.6 x 2.4 with bulb flats on three arms                           |
| WeldingMachine       | an inverter welding power source on a trolley with a wire feeder, gas bottle and cables   |
| GasRack              | a caged rack of 8 gas cylinders (argon / CO2 mix, oxygen) 1.6 x 0.6 x 1.9                |
| WeldingScreen        | a 2.0 m welding curtain on a frame with feet (orange transparent look baked opaque)       |
| Workbench            | a steel workbench 2.0 x 0.8 with a vice, a grinder and a toolbox                          |
| FumeExtractor        | a mobile fume extractor with a 3 m articulated arm and hood                               |
| SteelFloorGrid       | a 1 m segment of an embedded steel assembly floor (rails every 0.5 m), tiles along Z      |

Frame (kit rules, simulean_modular): authored +X = Unity +X, authored +Y = Unity +Z, authored +Z = Unity +Y.  Each root is
on the floor at the centre of the footprint; the operator side of the table faces Unity -Z (authored -Y).
Nodes: PlasmaCuttingTable `Portal` (move along local X), `PlatePoint` (bed top, centre).  Generic design, no marks.
"""

import os
import sys
import argparse
import time

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
from mathutils import Euler                 # noqa: E402
from simulean_library import library_dir    # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import Part, finish       # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('ShipyardShop')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'ShipyardShop'
MATS = {}


def build_materials():
    MATS.update({
        'Yellow': M.paint('Yellow', (0.80, 0.55, 0.02), rough=0.4, wear=0.8, dirt=0.9),
        'Blue': M.paint('Blue', (0.04, 0.13, 0.30), rough=0.45, wear=0.7, dirt=0.8),
        'Grey': M.paint('Grey', (0.32, 0.33, 0.34), rough=0.5, wear=0.6, dirt=0.8),
        'Dark': M.dark_steel('Dark'),
        'Steel': M.dark_steel('Steel', color=(0.30, 0.30, 0.31), rough=0.35, metal=0.95),
        'Rust': M.paint('Rust', (0.26, 0.10, 0.05), rough=0.75, wear=0.3, dirt=1.2),
        'Plate': M.paint('Plate', (0.30, 0.12, 0.07), rough=0.6, wear=0.4, dirt=0.8),
        'Water': M.paint('Water', (0.03, 0.035, 0.03), rough=0.12, wear=0.0, dirt=0.2),
        'Wood': M.wood('Wood', color=(0.36, 0.25, 0.14), grain='x', dirt=1.4),
        'Rubber': M.rubber('Rubber'),
        'Orange': M.paint('Orange', (0.85, 0.28, 0.02), rough=0.6, wear=0.2, dirt=0.4),
        'Green': M.paint('Green', (0.05, 0.25, 0.08), rough=0.4, wear=0.5, dirt=0.5),
        'Red': M.paint('Red', (0.55, 0.04, 0.03), rough=0.4, wear=0.5, dirt=0.5),
        'White': M.paint('White', (0.75, 0.75, 0.72), rough=0.4, wear=0.4, dirt=0.5),
        'Screen': M.screen('Screen', (0, -0.5, 1.3), (1, 0, 0), (0, 0, 1), (0.5, 0.35)),
    })


def mk(name, fn, bevel=0.004):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40)
    return ob


# =============================================================================
# pieces
# =============================================================================

def build_cutting_table():
    L, B, H = 9.6, 3.4, 0.70

    def bed(p):
        p.box((0, 0, 0.30), (L, B - 0.6, 0.6), 'Grey')                     # water tank
        p.box((0, 0, 0.55), (L - 0.1, B - 0.7, 0.02), 'Water')
        x = -L / 2 + 0.15
        while x < L / 2:                                                    # slats
            p.box((x, 0, H - 0.05), (0.012, B - 0.7, 0.10), 'Rust')
            x += 0.15
        for s in (-1, 1):                                                   # rails on beams
            p.box((0, s * (B / 2 - 0.15), 0.40), (L + 1.0, 0.25, 0.8), 'Yellow')
            p.box((0, s * (B / 2 - 0.15), 0.82), (L + 1.0, 0.06, 0.04), 'Steel')
            p.box((0, s * (B / 2 - 0.05), 0.70), (L + 1.0, 0.05, 0.12), 'Dark')     # rack
        p.box((-L / 2 + 0.5, -B / 2 - 0.6, 0.55), (0.9, 0.6, 1.1), 'Grey')         # operator desk
        p.box((-L / 2 + 0.5, -B / 2 - 0.62, 1.2), (0.7, 0.05, 0.45), 'Screen', rot=Euler((0.2, 0, 0)))
        p.box((-L / 2 + 0.5, -B / 2 - 0.85, 1.1), (0.8, 0.3, 0.04), 'Dark')
        for x in (-L / 2 + 1.5, L / 2 - 1.0):                               # extraction duct
            p.box((x, B / 2 + 0.25, 0.3), (0.4, 0.4, 0.6), 'Grey')
        p.cylinder((-L / 2 + 1.5, B / 2 + 0.25, 0.6), (-L / 2 + 1.5, B / 2 + 0.25, 3.0), 0.18, 'Grey', n=14)
        # a plate on the bed, part-cut
        p.box((0.8, 0, H + 0.008), (7.2, 2.0, 0.016), 'Plate')
        p.box((0.8, -0.3, H + 0.0165), (6.6, 0.006, 0.001), 'Dark')
        p.box((-1.2, 0.4, H + 0.0165), (0.006, 1.0, 0.001), 'Dark')

    def portal(p):
        for s in (-1, 1):
            p.box((0, s * (B / 2 - 0.15), 1.2), (0.6, 0.3, 0.7), 'Yellow')
        p.box((0, 0, 1.55), (0.45, B + 0.1, 0.4), 'Yellow')
        p.box((0, -B / 2 + 0.2, 1.85), (0.5, 0.8, 0.25), 'Grey')                    # drive / cabinet
        for y in (-0.7, 0.6):                                                       # torch carriages
            p.box((-0.33, y, 1.45), (0.22, 0.35, 0.5), 'Grey')
            p.cylinder((-0.36, y, 1.2), (-0.36, y, H + 0.12), 0.04, 'Steel', n=12)
            p.cylinder((-0.36, y, H + 0.12), (-0.36, y, H + 0.05), 0.02, 'Dark', n=10)
        p.box((0, B / 2 + 0.1, 1.95), (0.3, 0.15, 0.15), 'Dark')                     # cable chain
    b = mk('PCT_Bed', bed)
    g = mk('PCT_Portal', portal)
    return KM.Piece('PlasmaCuttingTable', 'fixed', {None: [b], 'Portal': [g]}, levels=3,
                    lod={'PCT_Bed': (0.5, 0.2), 'PCT_Portal': (0.5, 0.2)}, pivots={'Portal': (0.0, 0.0, 0.0)},
                    sockets={'PlatePoint': (0.0, 0.0, H)})


def build_plate_stack():
    def f(p):
        for x in (-2.8, 0.0, 2.8):
            p.box((x, 0, 0.075), (0.2, 2.4, 0.15), 'Wood')
        z = 0.15
        for i in range(12):
            dx, dy = ((i * 37) % 7 - 3) * 0.02, ((i * 53) % 5 - 2) * 0.02
            p.box((dx, dy, z + 0.011), (7.5, 2.2, 0.022), 'Plate' if i % 4 else 'Rust')
            z += 0.0225
        p.box((-3.0, -1.105, z - 0.06), (0.6, 0.004, 0.08), 'White')              # heat-number tag
    body = mk('PS_Body', f, bevel=0.0)
    return KM.Piece('PlateStack', 'fixed', {None: [body]}, levels=3, lod={'PS_Body': (0.5, 0.2)},
                    sockets={'LoadSocket': (0.0, 0.0, 0.42)})


def build_profile_rack():
    def f(p):
        for x in (-2.5, 0.0, 2.5):
            p.box((x, 0.6, 1.2), (0.2, 0.2, 2.4), 'Blue')
            p.box((x, 0.2, 0.05), (0.25, 1.4, 0.1), 'Blue')
            for z in (0.5, 1.2, 1.9):
                p.box((x, 0.0, z), (0.12, 1.2, 0.1), 'Blue')
        for z in (0.55, 1.25, 1.95):
            for k in range(6):
                y = -0.45 + k * 0.17
                p.box((0, y, z + 0.08), (6.0, 0.012, 0.12), 'Plate')
                p.box((0, y + 0.012, z + 0.14), (6.0, 0.025, 0.025), 'Plate')
    body = mk('PR_Body', f)
    return KM.Piece('ProfileRack', 'fixed', {None: [body]}, levels=3, lod={'PR_Body': (0.5, 0.2)})


def build_welding_machine():
    def f(p):
        p.box((0, 0, 0.25), (0.8, 0.5, 0.06), 'Dark')                             # trolley
        for x in (-0.3, 0.3):
            for y in (-0.2, 0.2):
                p.cylinder((x, y - 0.03, 0.1), (x, y + 0.03, 0.1), 0.1, 'Rubber', n=14)
        p.box((0.0, 0.0, 0.55), (0.6, 0.35, 0.55), 'Blue')                       # power source
        p.box((0.0, -0.176, 0.65), (0.3, 0.004, 0.15), 'Screen')
        p.box((0.05, 0.0, 1.0), (0.5, 0.28, 0.32), 'Blue')                        # wire feeder
        p.cylinder((0.05, -0.15, 1.0), (0.05, 0.15, 1.0), 0.13, 'Dark', n=16)
        p.cylinder((0.42, 0.05, 0.28), (0.42, 0.05, 1.45), 0.11, 'Green', n=14)  # gas bottle
        p.sphere((0.42, 0.05, 1.45), 0.11, 'Green')
        p.box((-0.35, 0.0, 1.0), (0.04, 0.3, 0.6), 'Dark')                        # handle
        path = [(-0.1, 0.17, 1.0), (-0.3, 0.6, 0.6), (-0.2, 1.0, 0.05), (0.4, 1.3, 0.03), (1.0, 1.0, 0.03)]
        p.sweep(path, K.circle(0.018, 8), 'Rubber')
        path = [(0.0, -0.17, 0.4), (-0.2, -0.6, 0.05), (0.5, -0.9, 0.03)]
        p.sweep(path, K.circle(0.015, 8), 'Red')
    body = mk('WM_Body', f, bevel=0.003)
    return KM.Piece('WeldingMachine', 'fixed', {None: [body]}, levels=3, lod={'WM_Body': (0.4, 0.12)})


def build_gas_rack():
    def f(p):
        for x in (-0.75, 0.75):
            for y in (-0.28, 0.28):
                p.box((x, y, 0.95), (0.05, 0.05, 1.9), 'Yellow')
        for z in (0.05, 1.0, 1.85):
            p.box((0, -0.28, z), (1.55, 0.04, 0.04), 'Yellow')
            p.box((0, 0.28, z), (1.55, 0.04, 0.04), 'Yellow')
        p.box((0, 0, 0.03), (1.55, 0.6, 0.04), 'Dark')
        for k in range(8):
            x = -0.62 + k * 0.177
            col = 'Green' if k < 5 else ('Blue' if k < 7 else 'White')
            p.cylinder((x, 0.0, 0.05), (x, 0.0, 1.45), 0.11, col, n=14)
            p.sphere((x, 0.0, 1.45), 0.11, col)
            p.cylinder((x, 0.0, 1.55), (x, 0.0, 1.65), 0.03, 'Steel', n=8)
        p.box((0, -0.3, 1.3), (1.5, 0.01, 0.02), 'Dark')                          # chain
    body = mk('GR_Body', f, bevel=0.003)
    return KM.Piece('GasRack', 'fixed', {None: [body]}, levels=3, lod={'GR_Body': (0.4, 0.12)})


def build_welding_screen():
    def f(p):
        for x in (-1.0, 1.0):
            p.box((x, 0, 1.0), (0.04, 0.04, 2.0), 'Grey')
            p.box((x, 0, 0.02), (0.06, 0.7, 0.04), 'Grey')
        p.box((0, 0, 1.98), (2.04, 0.04, 0.04), 'Grey')
        p.box((0, 0, 1.08), (1.96, 0.006, 1.75), 'Orange')
        for x in (-0.65, -0.3, 0.05, 0.4, 0.75):                                  # curtain folds
            p.box((x, 0.004, 1.08), (0.02, 0.004, 1.75), 'Orange')
    body = mk('WS_Body', f, bevel=0.002)
    return KM.Piece('WeldingScreen', 'fixed', {None: [body]}, levels=3, lod={'WS_Body': (0.5, 0.3)})


def build_workbench():
    def f(p):
        p.box((0, 0, 0.88), (2.0, 0.8, 0.04), 'Steel')
        for x in (-0.95, 0.95):
            for y in (-0.35, 0.35):
                p.box((x, y, 0.43), (0.06, 0.06, 0.86), 'Blue')
        p.box((0, 0, 0.15), (1.9, 0.7, 0.03), 'Blue')
        p.box((-0.6, 0.05, 0.55), (0.6, 0.6, 0.6), 'Red')                         # tool chest
        p.box((0.8, -0.3, 0.98), (0.2, 0.15, 0.16), 'Blue')                       # vice
        p.box((0.8, -0.42, 0.98), (0.2, 0.1, 0.1), 'Steel')
        p.box((-0.3, 0.1, 0.95), (0.35, 0.1, 0.1), 'Green')                       # grinder
        p.cylinder((-0.08, 0.05, 0.95), (-0.08, 0.15, 0.95), 0.06, 'Dark', n=12)
        p.box((0.2, 0.25, 0.95), (0.5, 0.25, 0.1), 'Red')                         # toolbox
    body = mk('WB_Body', f)
    return KM.Piece('Workbench', 'fixed', {None: [body]}, levels=3, lod={'WB_Body': (0.4, 0.15)})


def build_fume_extractor():
    def f(p):
        p.box((0, 0, 0.5), (0.7, 0.6, 0.8), 'Yellow')
        for x in (-0.25, 0.25):
            for y in (-0.22, 0.22):
                p.cylinder((x, y - 0.025, 0.06), (x, y + 0.025, 0.06), 0.06, 'Rubber', n=10)
        arm = [(0, 0, 0.9), (0.0, 0.0, 1.9), (0.9, -0.3, 2.3), (2.0, -0.6, 1.8), (2.4, -0.7, 1.3)]
        p.sweep(arm, K.circle(0.08, 12), 'Grey')
        p.lathe([(0.0, 0.08), (-0.25, 0.25)], 16, 'Yellow', center=(2.4, -0.7, 1.3), axis='Z', cap0=False, cap1=False)
        p.box((0, -0.302, 0.6), (0.3, 0.004, 0.2), 'Dark')
    body = mk('FE_Body', f, bevel=0.003)
    return KM.Piece('FumeExtractor', 'fixed', {None: [body]}, levels=3, lod={'FE_Body': (0.4, 0.15)})


def build_floor_grid():
    def f(p):
        for x in range(-6, 7):
            p.box((x * 0.5, 0.5, 0.0), (0.06, 1.0, 0.012), 'Steel')
        for xx in (-3.2, 3.2):
            p.box((xx, 0.5, 0.0), (0.12, 1.0, 0.012), 'Yellow')
    body = mk('FG_Body', f, bevel=0.0)
    return KM.Piece('SteelFloorGrid', 'segment', {None: [body]}, levels=1)


BUILDERS = [build_cutting_table, build_plate_stack, build_profile_rack, build_welding_machine, build_gas_rack,
            build_welding_screen, build_workbench, build_fume_extractor, build_floor_grid]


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


def preview(pieces, path, cols=3, pitch=(12.0, 7.0)):
    scene = bpy.context.scene
    for i, pc in enumerate(pieces):
        r, c = divmod(i, cols)
        for o in pc.parts:
            o.location.x += (c - (cols - 1) / 2) * pitch[0]
            o.location.y += -r * pitch[1]
    rows = (len(pieces) + cols - 1) // cols
    KM.studio(scene, k=5.0, floor=120.0)
    cy = -(rows - 1) * pitch[1] / 2
    cam = KM.camera(scene, 'PreviewCam', (14.0, cy - 30.0, 18.0), (0.0, cy, 0.5), lens=40)
    KM.render(scene, cam, path, res=(1800, 1200), samples=48)


def export_one_by_one(pieces):
    for pc in pieces:
        root = KM.rig(pc)
        K.export_fbx(root, os.path.join(OUT_DIR, f'{pc.name}.fbx'))
        for o in root.children_recursive:
            if o.name in pc.sockets or o.name in pc.pivots:
                o.name = f'{pc.name}_{o.name}'


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--look', action='store_true')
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
        preview(pieces, os.path.join(PREVIEW_DIR, 'shipyard_shop_look.png'))
        print(f'[shipyard shop] look in {time.time() - t0:.1f}s')
        return
    out = OUT_DIR if not only else os.path.join(BUILD_DIR, 'ShipyardShop_test')
    old_slot, KM.SLOT = KM.SLOT, 12.0
    try:
        KM.bake_kit(pieces, out, PREFIX, args.bake, args.save, ao_distance=0.3)
    finally:
        KM.SLOT = old_slot
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    if not only:
        export_one_by_one(pieces)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{PREFIX}.blend'))
    print(f'[shipyard shop] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
