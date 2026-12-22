"""
SimuLean model: 40 ft flat skeletal combo container chassis (tri-axle), pulled by the TruckTrailer kit's TractorUnit.
Generic design, no brands or marks.  One atlas / material (ContainerChassis.mat); the materials are the TruckTrailer
kit's (truck_trailer.build_materials), so the chassis and the tractor read as one vehicle.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/container_chassis.py --
            [--bake 2048] [--save 1024] [--quick] [--cpu] [--no-render] [--look | --baked] [--out DIR]

Outputs
    Assets/SimuLean.Unity/Art/Models/ContainerChassis/ContainerChassis.fbx + ContainerChassis_*.png
    Tools/Blender/build/ContainerChassis.blend

Frame (as the TruckTrailer kit): authored +X = Unity +X, authored +Y = Unity +Z (FORWARD), authored +Z = Unity +Y;
exported turned 180 deg by the kit rule (simulean_modular.rotate_to_export).  Unity position of (x, y, z) is
(x, z, y).  Pivot = floor centre of the frame's footprint.  Metres.  Sizes: specs/ContainerChassis.json; container
sizes from specs/Container40.json / Container20.json; the coupling height from specs/TractorUnit.json.

ContainerChassis  frame 12.40 m long, flat (combo: one 40 ft or two 20 ft boxes, no gooseneck): two I-section main
              beams, top 1.17 over the whole length (below the 1.20 load height), the upper-coupler plate at the
              front (underside 1.15 = the TractorUnit's fifth wheel), fish-belly
              bottom; cross members, bolsters at the corner castings of one 40 ft or two 20 ft boxes, eight
              twistlocks (seat, cone, handle); landing legs with sand shoes and crank; three axles 1.31 m apart on
              air suspension, singles 385/65 R22.5 (r 0.53); mudflaps, rear end beam, light bar (stop / tail,
              indicator, reverse, plate lamp), underride guard; air / electric couplings under the front beam.
    Axle_1..3     (0, 0.53, -2.30 / -3.61 / -4.92) Unity z: both wheels of an axle; spin about local X
    KingPin       (0, 1.15, 5.25): the plate underside at the pin (0.95 m behind the front); put it on a
                  TractorUnit's FifthWheel
    LoadSocket    (0, 1.20, 0): a 40 ft container's Base (bottom centre), on the twistlock seats
    LoadSocket_20A / _20B   (0, 1.20, +-3.067): the front / rear 20 ft container's Base (the two boxes 76 mm apart)
LOD2 one renderer (the wheels merged into the body).

Library variants (--variant; own spec, FBX folder and sheet each; the default is the combo above):
    combo         ContainerChassis (above).
    40            ContainerChassis40: a dedicated 40 ft GOOSENECK chassis (40 ft boxes only).  The front 3.0 m of the
                  beams rise above the twistlock seats into the box's gooseneck tunnel (ISO 1496: its length, width
                  and depth read from specs/Container40.json); the gooseneck top stays 10 mm below the tunnel roof and
                  the flanges inside the tunnel width.  Same frame length, KingPin, axles and load height as the
                  combo; sockets KingPin, LoadSocket.
    20            ContainerChassis20: a short 20 ft chassis, 6.40 m frame, flat, tandem axle (1.31 m), one 20 ft box
                  centred on LoadSocket; sockets KingPin (0.95 m behind the front), LoadSocket.

    --variant V   combo (default) | 40 | 20
    --look        no bake: LODs with the source materials, the spec check (exit code 1 on a miss) and one contact
                  sheet with a person, the reference box on LoadSocket and the TractorUnit coupled in one tile
    --baked       after a bake: the baked textures per LOD at 5 m and 25 m
    --out DIR     every output into DIR: a test bake that touches nothing in the repository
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
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import V                  # noqa: E402
import tugger_train as TT                   # noqa: E402  (Vehicle, LOD assembly, bake, export)
import truck_trailer as TTR                 # noqa: E402  (the kit's materials, the tractor for the preview)

def _variant():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    return argv[argv.index('--variant') + 1] if '--variant' in argv else 'combo'


VARIANT = _variant()
NAME = {'combo': 'ContainerChassis', '40': 'ContainerChassis40', '20': 'ContainerChassis20'}[VARIANT]
GOOSENECK = VARIANT == '40'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir(NAME)
BUILD_DIR = os.path.join(KIT, 'build')

# --- shared sizes (specs) -------------------------------------------------------------------------------------------
C40_L, C_W = L.value('Container40', 'length'), L.value('Container40', 'width')
C40_PITCH, C_PITCH_X = L.value('Container40', 'corner_pitch_z'), L.value('Container40', 'corner_pitch_x')
C20_L, C20_PITCH = L.value('Container20', 'length'), L.value('Container20', 'corner_pitch_z')
C_H = L.value('Container40', 'height')
KP_Z = L.value('TractorUnit', 'fifth_wheel_height')          # the coupling plane
WR = TTR.WR                                                    # 385/65 R22.5, as the SemiTrailer

# --- own sizes (spec values) ----------------------------------------------------------------------------------------
FL = L.value(NAME, 'frame_length')                             # light bar, guard and couplings stand outside it
Y0, Y1 = -FL / 2, FL / 2
LOAD_Z = L.value(NAME, 'load_height')                          # twistlock seat top = container base
KP_Y = Y1 - L.value(NAME, 'kingpin_setback')
KP = (0.0, KP_Y, KP_Z)
FRAME_TOP = LOAD_Z - 0.03                                      # main beams below the seats
AX_PITCH = L.value(NAME, 'axle_spacing')
AXLE_R = Y0 + L.value(NAME, 'rear_axle_to_rear')
N_AX = int(L.value(NAME, 'axles'))
AXLES = tuple(AXLE_R + k * AX_PITCH for k in reversed(range(N_AX)))   # Axle_1 (front) .. Axle_n (rear)
GN_STEP = Y1 - (2.0 if VARIANT == '20' else 3.10)              # the belly rises to the coupler plate ahead of this
BX = 0.45                                                      # beam web x
C20 = C40_L / 2 - C20_L / 2                                    # 20 ft box centres at +-C20 on the combo
BOX_L = C20_L if VARIANT == '20' else C40_L                    # the box this chassis carries (centred on LoadSocket)
if VARIANT == 'combo':
    TL_Y = (C40_PITCH / 2, C20 - C20_PITCH / 2, -(C20 - C20_PITCH / 2), -C40_PITCH / 2)   # twistlock rows
elif VARIANT == '40':
    TL_Y = (C40_PITCH / 2, -C40_PITCH / 2)
else:
    TL_Y = (C20_PITCH / 2, -C20_PITCH / 2)
if GOOSENECK:
    # the ISO gooseneck tunnel of the 40 ft box (specs/Container40.json), from its front end
    TUN_L, TUN_W, TUN_D = (L.value('Container40', k) for k in
                           ('tunnel_length', 'tunnel_width', 'tunnel_depth'))
    GN_TOP = LOAD_Z + TUN_D - 0.01                             # 10 mm under the tunnel roof
    GN_STEP = BOX_L / 2 - TUN_L + 0.12                         # the gooseneck rises only inside the tunnel
    BX = TUN_W / 2 - 0.075                                     # the flanges 15 mm inside the tunnel walls
else:
    GN_TOP = FRAME_TOP
GUARD_Z = (L.value(NAME, 'underride_ground_clearance'), 0.55)

MATS = TT.MATS
WEIGHTS = TT.WEIGHTS
bx = TTR.bx
mk = TT.mk


def wheel(p, s):
    """Light 22.5" single (14 sides), axle along X, the dished face outwards (s = +1 right)."""
    h = 0.385 / 2
    prof = [(-0.11, 0.07), (-0.11, 0.29), (-h, 0.31), (-h, 0.46), (-h * 0.8, WR - 0.004), (h * 0.8, WR - 0.004),
            (h, 0.46), (h, 0.31), (0.06, 0.29), (0.06, 0.07)]
    if s < 0:
        prof = [(-t, r) for t, r in reversed(prof)]
    mats = ['Hub', 'Hub', 'TruckTire', 'TruckTire', 'TruckTire', 'TruckTire', 'TruckTire', 'Hub', 'Hub']
    p.lathe(prof, 14, 'Hub', axis='X', mats=mats, cap0=False, cap1=False)


def build_chassis():
    def beams(p):
        # web: flat top (FRAME_TOP; the gooseneck variant rises to GN_TOP ahead of GN_STEP), fish-belly bottom
        # rising to the coupler plate
        ya, yb = AXLES[0] + 0.30, AXLES[0] + 0.70
        belly = [(Y0, 0.88), (ya, 0.88), (yb, 0.80), (GN_STEP - 0.4, 0.80), (GN_STEP + 0.3, KP_Z), (Y1, KP_Z)]
        topl = [(Y0, FRAME_TOP), (GN_STEP, FRAME_TOP), (GN_STEP + 0.25, GN_TOP), (Y1, GN_TOP)] if GOOSENECK else \
            [(Y0, FRAME_TOP), (Y1, FRAME_TOP)]
        web = belly + list(reversed(topl))
        for s in (1, -1):
            p.extrude(web, 'X', s * (BX - 0.006), s * (BX + 0.006), 'Chassis')
            # flanges (top along the step, bottom along the belly)
            for line, d in ((topl, -0.014), (belly, 0.014)):
                for (ya, za), (yb, zb) in zip(line, line[1:]):
                    strip = [(ya, za), (yb, zb), (yb, zb + d), (ya, za + d)]
                    p.extrude(strip, 'X', s * (BX - 0.06), s * (BX + 0.06), 'Chassis')

    def cross(p):
        for k in range(12):                                                         # cross members
            yy = Y0 + 0.8 + k * 1.0
            if yy > GN_STEP - 0.4:
                break
            bx(p, -BX, BX, yy - 0.04, yy + 0.04, FRAME_TOP - 0.12, FRAME_TOP - 0.01, 'Chassis')
        bx(p, -BX - 0.05, BX + 0.05, GN_STEP + 0.3, Y1 - 0.02, KP_Z, KP_Z + 0.015, 'DarkSteel')   # upper-coupler plate
        p.cylinder((0, KP_Y, KP_Z - 0.08), (0, KP_Y, KP_Z), 0.045, 'DarkSteel', n=10)
        bx(p, -1.0, 1.0, Y1 - 0.10, Y1, KP_Z - 0.17, FRAME_TOP, 'Chassis')            # front beam
        if GOOSENECK:                                                               # gooseneck cross members
            for yy in (GN_STEP + 1.0, Y1 - 0.40):
                bx(p, -BX, BX, yy - 0.04, yy + 0.04, KP_Z + 0.02, GN_TOP - 0.02, 'Chassis')
            bx(p, -BX - 0.06, BX + 0.06, Y1 - 0.10, Y1, FRAME_TOP, GN_TOP, 'Chassis')
        bx(p, -0.95, 0.95, Y0, Y0 + 0.14, 0.86, FRAME_TOP, 'Chassis')               # rear end beam

    def bolsters(p):
        for yy, z0 in ((TL_Y[0], KP_Z - 0.06), (TL_Y[-1], 0.98)):                   # front / rear
            bx(p, -1.16, 1.16, yy - 0.08, yy + 0.08, z0, FRAME_TOP, 'Chassis')
        if VARIANT == 'combo':                                                      # 20 ft middle
            bx(p, -1.16, 1.16, TL_Y[2] - 0.08, TL_Y[1] + 0.08, FRAME_TOP - 0.13, FRAME_TOP, 'Chassis')
        for yy in TL_Y:                                                             # seats + twistlocks
            for s in (1, -1):
                x = s * C_PITCH_X / 2
                bx(p, x - 0.10, x + 0.10, yy - 0.09, yy + 0.09, FRAME_TOP - 0.01, LOAD_Z, 'DarkSteel')
                p.lathe([(LOAD_Z, 0.0), (LOAD_Z, 0.045), (LOAD_Z + 0.03, 0.04), (LOAD_Z + 0.05, 0.02)], 8,
                        'Yellow', center=(x, yy, 0), axis='Z', cap0=False, cap1=True)
                bx(p, x + s * 0.10, x + s * 0.15, yy - 0.015, yy + 0.015, FRAME_TOP - 0.06, FRAME_TOP - 0.03, 'Yellow')
        for yy in (TL_Y[:2] + TL_Y[-1:] if len(TL_Y) > 2 else TL_Y):               # side marker lamps
            for s in (1, -1):
                bx(p, s * 1.16, s * 1.18, yy - 0.04, yy + 0.04, FRAME_TOP - 0.09, FRAME_TOP - 0.03, 'LensA')

    def legs(p):
        yl = GN_STEP - 0.45
        for s in (1, -1):
            bx(p, s * (BX + 0.012), s * (BX + 0.14), yl - 0.07, yl + 0.07, 0.30, 0.80, 'Chassis')   # outer tube
            bx(p, s * (BX + 0.03), s * (BX + 0.12), yl - 0.05, yl + 0.05, 0.06, 0.30, 'DarkSteel')  # inner tube
            bx(p, s * (BX - 0.04), s * (BX + 0.20), yl - 0.16, yl + 0.16, 0.0, 0.05, 'Chassis')     # sand shoe
            bx(p, s * (BX + 0.012), s * (BX + 0.05), yl - 0.07, yl + 0.55, 0.62, 0.80, 'Chassis')   # brace to beam
        bx(p, -BX, BX, yl - 0.03, yl + 0.03, 0.42, 0.48, 'Chassis')                 # cross shaft
        bx(p, BX + 0.14, BX + 0.24, yl - 0.08, yl + 0.08, 0.56, 0.74, 'Chassis')    # gearbox
        p.cylinder((BX + 0.24, yl, 0.65), (BX + 0.30, yl, 0.65), 0.015, 'DarkSteel', n=6)
        bx(p, BX + 0.29, BX + 0.31, yl - 0.02, yl + 0.02, 0.40, 0.66, 'DarkSteel')  # crank

    def suspension(p):
        for yy in AXLES:
            p.cylinder((-0.92, yy, WR), (0.92, yy, WR), 0.065, 'Chassis', n=8)
            for s in (1, -1):
                bx(p, s * (BX - 0.06), s * (BX + 0.06), yy + 0.28, yy + 0.40, 0.55, 0.88, 'Chassis')   # hanger
                bx(p, s * (BX - 0.04), s * (BX + 0.04), yy - 0.30, yy + 0.38, 0.47, 0.57, 'Chassis')   # trailing arm
                p.cylinder((s * BX, yy - 0.24, 0.57), (s * BX, yy - 0.24, 0.86), 0.11, 'Black', n=10)   # air bag
                p.cylinder((s * (BX + 0.16), yy + 0.05, 0.50), (s * (BX + 0.12), yy + 0.30, 0.82), 0.025,
                           'DarkSteel', n=6)                                                      # damper

    def rear(p):
        ya = AXLES[-1] - WR - 0.12
        for s in (1, -1):                                                           # mudflaps
            bx(p, s * BX, s * 1.24, ya - 0.04, ya, 0.86, 0.90, 'Chassis')
            bx(p, s * 0.82, s * 1.22, ya - 0.012, ya, 0.24, 0.86, 'Black')
            bx(p, s * 0.95, s * 1.08, ya - 0.016, ya - 0.012, 0.30, 0.36, 'LensR')  # reflector
        for s in (1, -1):                                                           # light bar
            bx(p, s * 0.30, s * 1.22, Y0 - 0.05, Y0, 0.76, 0.86, 'Chassis')
            bx(p, s * BX - 0.03, s * BX + 0.03, Y0 - 0.05, Y0 + 0.02, 0.86, FRAME_TOP - 0.1, 'Chassis')
            bx(p, s * 0.74, s * 1.20, Y0 - 0.07, Y0 - 0.05, 0.77, 0.85, 'Black')    # lamp housing
            for x0, x1, m in ((0.76, 0.92, 'LensR'), (0.93, 0.99, 'LensW'), (1.00, 1.18, 'LensA')):
                bx(p, s * x0, s * x1, Y0 - 0.078, Y0 - 0.07, 0.785, 0.835, m)
            bx(p, s * 0.40, s * 0.52, Y0 - 0.06, Y0 - 0.05, 0.78, 0.84, 'LensR')    # reflector
        bx(p, -0.30, 0.30, Y0 - 0.03, Y0, 0.62, 0.76, 'Chassis')                    # plate holder
        bx(p, -0.26, 0.26, Y0 - 0.04, Y0 - 0.03, 0.64, 0.75, 'Plate')
        bx(p, -0.06, 0.06, Y0 - 0.06, Y0 - 0.03, 0.75, 0.78, 'LensW')               # plate lamp
        bx(p, -1.10, 1.10, Y0 - 0.08, Y0 - 0.0, GUARD_Z[0], GUARD_Z[1], 'Chassis')   # underride guard
        bx(p, -1.0, 1.0, Y0 - 0.081, Y0 - 0.079, GUARD_Z[0] + 0.03, GUARD_Z[1] - 0.03, 'Contour')
        for s in (1, -1):
            bx(p, s * (BX - 0.05), s * (BX + 0.05), Y0 - 0.06, Y0 + 0.10, GUARD_Z[1], 0.88, 'Chassis')
        # air / electric couplings under the front beam
        for xc, m in ((-0.25, 'CoilRed'), (0.0, 'CoilYellow')):
            bx(p, xc + 0.55 - 0.05, xc + 0.55 + 0.05, Y1, Y1 + 0.05, KP_Z - 0.15, KP_Z - 0.06, m)
        p.cylinder((0.85, Y1, KP_Z - 0.105), (0.85, Y1 + 0.06, KP_Z - 0.105), 0.04, 'Black', n=8)

    parts = [mk('CC_Beams', beams, 0.0, weight=0.4), mk('CC_Cross', cross, 0.0, weight=0.4),
             mk('CC_Bolsters', bolsters, 0.0, weight=0.7), mk('CC_Legs', legs, 0.0, weight=0.6),
             mk('CC_Susp', suspension, 0.0, weight=0.5), mk('CC_Rear', rear, 0.0, weight=0.8)]
    plan = {'CC_Beams': (0.6, 0.25), 'CC_Cross': (0.5, 0.15), 'CC_Bolsters': (0.25, 0.08),
            'CC_Legs': (0.5, None), 'CC_Susp': (0.3, None), 'CC_Rear': (0.35, 0.08)}
    nodes, pivots, merge = {None: parts}, {}, []
    for i, yy in enumerate(AXLES, 1):
        n = f'Axle_{i}'
        ws = [mk(f'CC_{n}{t}', lambda p, s=sx: wheel(p, s), 0.0, weight=0.35, loc=(sx * 1.02, yy, WR))
              for t, sx in (('L', -1), ('R', 1))]
        nodes[n] = ws
        pivots[n] = (0, yy, WR)
        for w in ws:
            plan[w.name] = (0.4, 0.15)
        merge.append(n)
    sockets = {'KingPin': KP, 'LoadSocket': (0, 0, LOAD_Z)}
    if VARIANT == 'combo':
        sockets.update({'LoadSocket_20A': (0, C20, LOAD_Z), 'LoadSocket_20B': (0, -C20, LOAD_Z)})
    return TT.Vehicle(NAME, nodes, pivots, {}, sockets, plan, merge)


# =============================================================================
# --look
# =============================================================================

def look(args):
    ch = build_chassis()
    bpy.context.view_layer.update()
    info = ['LOD0 triangles per part: ' + ', '.join(f'{p.name[3:]} {K.tri_count(p)}' for p in ch.parts)]
    TT.build_lods([ch])
    bpy.context.view_layer.update()
    lv = TTR._levels(ch)
    lo, hi = L.bounds(lv[0])
    s = ch.auth_sockets
    values = {'frame_length': FL, 'overall_length': float(hi[1] - lo[1]), 'load_height': float(s['LoadSocket'][2]),
              'frame_top': FRAME_TOP, 'highest_point': float(hi[2]), 'kingpin_height': float(s['KingPin'][2]),
              'kingpin_setback': float(Y1 - s['KingPin'][1]), 'axles': N_AX,
              'axle_spacing': float(ch.piece.pivots['Axle_1'][1] - ch.piece.pivots['Axle_2'][1]),
              'rear_axle_to_rear': float(ch.piece.pivots[f'Axle_{N_AX}'][1] - Y0), 'wheel_radius': WR,
              'twistlock_pitch_x': C_PITCH_X, 'underride_ground_clearance': GUARD_Z[0]}
    if VARIANT == 'combo':
        values.update({'twistlock_pitch_40': TL_Y[0] - TL_Y[3], 'twistlock_pitch_20': (s['LoadSocket_20A'][1] - TL_Y[1]) * 2})
    elif VARIANT == '40':
        values.update({'twistlock_pitch_40': TL_Y[0] - TL_Y[1], 'gooseneck_top': GN_TOP,
                       'tunnel_roof_clearance': LOAD_Z + TUN_D - GN_TOP,
                       'tunnel_side_clearance': TUN_W / 2 - (BX + 0.06),
                       'tunnel_end_clearance': (GN_STEP + 0.25 * (LOAD_Z - FRAME_TOP) / (GN_TOP - FRAME_TOP))
                       - (BOX_L / 2 - TUN_L)})
    else:
        values.update({'twistlock_pitch_20': TL_Y[0] - TL_Y[1]})
    ok = L.check(NAME, {NAME: lv}, s, values, info=info)
    if args.no_render:
        return ok
    # the tractor coupled (its FifthWheel on the KingPin) and a 40 ft box on LoadSocket; the sheet looks at the front
    # from authored -Y, so the kit frame (front +Y) is turned round
    tu = TTR.build_tractor()
    tparts = [m for ms in tu.piece.nodes.values() for m in ms]
    R = Matrix.Rotation(pi, 4, 'Z')
    T = Matrix.Translation(V(KP) - V(tu.auth_sockets['FifthWheel']))
    for o in [m for lvl in lv for m in lvl]:
        o.matrix_world = R @ o.matrix_world
    for o in tparts:
        o.matrix_world = R @ T @ o.matrix_world
    box = tunnel_box() if GOOSENECK else [L._box('Box', (C_W, BOX_L, C_H), (0, 0, LOAD_Z), (0.55, 0.12, 0.05))]
    bpy.context.view_layer.update()
    clo, chi = L.bounds(lv[0] + tparts)
    print(f'[chassis] tractor + chassis: {chi[1] - clo[1]:.2f} m long, the box front '
          f'{BOX_L / 2 - KP[1]:+.2f} m ahead of the KingPin')
    tag = {'combo': '40 ft box', '40': '40 ft box (tunnel)', '20': '20 ft box'}[VARIANT]
    f, r = -Y1, -Y0                                                 # front / rear end after the turn
    extras = [
        dict(name='coupled + ' + tag, loc=(11.0, f - 3.0 + 1.5, 5.0), target=(0.0, f + 4.0, 1.6), lens=24,
             objs=lv[0] + tparts + box),
        dict(name='front: coupler, couplings', loc=(2.6, f - 3.4, 2.2), target=(0.0, f + 1.2, 1.1), lens=30),
        dict(name='rear: lights, guard, mudflaps', loc=(-2.4, r + 3.4, 1.4), target=(0.0, r - 0.6, 0.8), lens=30),
        dict(name='axles, air suspension', loc=(-5.6, -AXLES[-1] - 1.0, 1.0), target=(0.0, -AXLES[-1] - 1.0, 0.7),
             lens=30),
        dict(name='twistlocks', loc=(-2.4, -TL_Y[-1] - 1.4, 2.2), target=(-1.13, -TL_Y[-1], 1.2), lens=40),
        dict(name='landing legs', loc=(-3.4, -(GN_STEP - 0.45) + 1.0, 0.8), target=(0.0, -(GN_STEP - 0.45), 0.5),
             lens=30),
    ]
    if GOOSENECK:
        cut = [o for o in box if o.name.startswith('BoxCut')]
        extras[4] = dict(name='gooseneck in the tunnel (box cut away)', loc=(-2.6, f + 0.6, 1.0),
                         target=(0.0, f + 2.0, 1.25), lens=24, objs=lv[0] + cut)
    L.contact_sheet(NAME, lv[0], args.out, lods=lv[1:], extras=extras, quick=args.quick,
                    reference=dict(size=(C_W, BOX_L, C_H), center=(0, 0, LOAD_Z), color=(0.55, 0.12, 0.05)))
    return ok


def tunnel_box():
    """The 40 ft reference box with its gooseneck tunnel (for the --look tiles, turned like the chassis: the box front
    on authored -Y): the body above the tunnel roof, the two sides beside the tunnel and the solid floor behind it.
    'BoxCut*' leave out the near side, so one tile looks into the tunnel."""
    col = (0.55, 0.12, 0.05)
    h, w, l0 = C_H - TUN_D, C_W / 2 - TUN_W / 2, -BOX_L / 2
    parts = [L._box('BoxTop', (C_W, BOX_L, h), (0, 0, LOAD_Z + TUN_D), col),
             L._box('BoxFloor', (C_W, BOX_L - TUN_L, TUN_D), (0, l0 + TUN_L + (BOX_L - TUN_L) / 2, LOAD_Z), col)]
    for s in (1, -1):
        parts.append(L._box(f'BoxSide{s}', (w, TUN_L, TUN_D), (s * (C_W / 2 - w / 2), l0 + TUN_L / 2, LOAD_Z), col))
    parts.append(L._box('BoxCutTop', (C_W / 2, TUN_L + 0.6, 0.20), (C_W / 4, l0 + (TUN_L + 0.6) / 2,
                                                                     LOAD_Z + TUN_D), col))
    parts.append(L._box('BoxCutSide', (w, TUN_L, TUN_D), (C_W / 2 - w / 2, l0 + TUN_L / 2, LOAD_Z), col))
    return parts


def main():
    global OUT_DIR, BUILD_DIR
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=2048)
    ap.add_argument('--save', type=int, default=1024)
    ap.add_argument('--variant', default='combo', choices=('combo', '40', '20'))
    args = L.parse(L.add_args(ap))
    if args.baked:
        L.baked_main(NAME, args.out, BUILD_DIR, quick=args.quick)
        return
    if args.out:
        OUT_DIR = BUILD_DIR = TT.BUILD_DIR = args.out
        os.makedirs(args.out, exist_ok=True)
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    TTR.build_materials()
    if args.look:
        ok = look(args)
        print(f'[chassis] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    units = [build_chassis()]
    TT.OUT_DIR, TT.PREFIX, TT.GAP = OUT_DIR, NAME, 0.002
    os.makedirs(OUT_DIR, exist_ok=True)
    TT.bake(units, args.bake, args.save)
    TT.build_lods(units)
    pieces = [u.piece for u in units]
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    TT.export(units)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{NAME}.blend'))
    print(f'[chassis] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
