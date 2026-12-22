"""
SimuLean model: automatic opportunity-charging station for the container-container AGV (container_agv.py).  Generic,
no brand, logo or trade name.  Derived from the pattern of robot_charger.py (station frame, one piece, the docked
vehicle as the reference, sizes read from the vehicle's spec).  One material / atlas.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/container_agv_charger.py -- [--look | --baked] [--quick] [--out DIR]

    --look     no bake / export: the spec check against specs/ContainerAgvCharger.json and one contact sheet with the
               AGV docked (built by container_agv.py), a person and close-ups (previews/container_agv_charger/).
    (neither)  the bake + FBX export (station_main): Assets/SimuLean.Unity/Art/Models/ContainerAgvCharger/...

How it charges: the AGV drives along the charging lane past the station (the station's flow, Unity +X), left side
towards the cabinet, and stops at DockSocket; the telescopic side arm runs out 0.65 m (Unity -Z) until its sprung
contact head presses on the AGV's side contact plate (specs/ContainerAgv.json ChargeSocket: left side, mid-length,
0.90 m high).  Rest pose = arm retracted.

Frame (station frame, README "The model frame"): authored front (the lane) on -Y, exported turned 180 deg so the
front is Unity -Z; an authored point (x, y, z) lands at Unity (x, z, y).  Pivot = floor centre of the cabinet.

Dimensions (specs/ContainerAgvCharger.json)
    Island      kerbed concrete island 2.6 x 1.70 x 0.15 with hazard-striped kerb edges on the lane side and ends.
    Cabinet     1.20 W x 0.60 D x 1.80 H on the island (z 0.15 .. 1.95), rain cap, two front doors with louvres,
                an HMI window and a status lamp bar; side louvres; a cable duct at the back into the island.
    Arm         a fixed guide housing on the cabinet front at the AGV's contact height, the telescopic beam and the
                contact head (two copper shoes on springs in a rubber lead-in frame) - node `Arm`.
    Bollards    two yellow steel bollards 1.20 m high (dia 0.16) at x = +-0.95 on the island's lane edge, so the
                docked AGV's side passes 0.34 m from them and 0.39 m from the island kerb.
Nodes / sockets (Unity axes)
    root (ContainerAgvCharger)  floor centre of the cabinet
    Arm         pivot at the contact head's face centre (0, 0.90, -0.62); moves along local -Z by 0 .. 0.65
                (arm_stroke); at full stroke the head face meets the AGV's ChargeSocket (dock_gap 0).
    Lamp        status lamp bar on the cabinet front (0, 1.78, -0.31): tint its renderer.
    DockSocket  where the AGV's centre stops, COMPUTED from specs/ContainerAgv.json (ChargeSocket) and the arm:
                (0, 0, -2.74) with the shipped numbers; the AGV heads along the station's +X, its left side
                (Unity -X of the AGV) towards the cabinet.
LODs: LOD0 <= 3 000 tris (body, Arm, Lamp), LOD1 <= 1 000 (decimated), LOD2 <= 200 (body proxy).
"""

import os
import sys
from math import radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
import numpy as np                          # noqa: E402
from mathutils import Matrix, Vector        # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
import station_parts as SP                  # noqa: E402
from simulean_kit import Part, rrect, finish  # noqa: E402

NAME = 'ContainerAgvCharger'
AGV = 'ContainerAgv'

# ---- spec (sizes of the AGV from specs/ContainerAgv.json) ------------------------------------------------------
CW, CD, CH = (L.value(NAME, k) for k in ('cabinet_width', 'cabinet_depth', 'cabinet_height'))
ISL_H = L.value(NAME, 'island_height')
STROKE = L.value(NAME, 'arm_stroke')
BOLLARD_H, BOLLARD_X = L.value(NAME, 'bollard_height'), L.value(NAME, 'bollard_x')
LAMP_Z = L.socket(NAME, 'Lamp')[1]
AGV_CHG = L.socket(AGV, 'ChargeSocket')     # Unity, AGV frame: (-1.47, 0.90, 0) = left side
AGV_W, AGV_L = L.value(AGV, 'width'), L.value(AGV, 'length')
ARM_Z = AGV_CHG[1]                          # the head meets the plate at its height
LIMITS = tuple(L.load_spec(NAME)['budget']['tris'])

FY, BY = -CD / 2, CD / 2                    # cabinet front / back face
Z0, Z1 = ISL_H, ISL_H + CH
ISL = (-1.30, 1.30, -0.90, 0.80)            # island x0, x1, y0, y1
BOLLARD_Y, BOLLARD_R = -0.75, 0.08
HOUSING_Y = FY - 0.20                       # front of the fixed arm housing
HEAD_Y = FY - 0.32                          # head face, arm retracted (rest)
# the AGV heads along +X; its left side (+X authored in the AGV's frame) turns to +Y here: its plate face lands at
# dock_y - AGV_CHG.x, so the dock puts that face on the extended head
DOCK = (-AGV_CHG[2], HEAD_Y - STROKE + AGV_CHG[0], 0.0)

YELLOW = (0.80, 0.52, 0.010)
MATS = {}
LOD_PLAN = {}
DIMS = {}
WEIGHTS = {NAME: 1.0, 'Arm': 0.8, 'Lamp': 0.35, NAME + '_P2': 0.25}


def build_materials():
    import container_agv as TA
    MATS.clear()
    MATS.update({
        'Cabinet': M.paint('Cabinet', (0.40, 0.43, 0.445), rough=0.42, wear=0.15, dirt=0.6),
        'Door': M.paint('Door', (0.36, 0.39, 0.40), rough=0.42, wear=0.2, dirt=0.6),
        'Panel': M.paint('Panel', (0.012, 0.10, 0.42), rough=0.38, wear=0.2, dirt=0.5),
        'Yellow': M.paint('Yellow', YELLOW, rough=0.40, wear=0.6, dirt=0.8),
        'Hazard': M.paint('Hazard', YELLOW, rough=0.42, wear=0.5, dirt=0.9,
                          color_fn=M.hazard_fn(YELLOW, width=0.10, axis=('x', 'y'))),
        'Concrete': M.concrete('Concrete'),
        'Copper': TA.copper('Copper'),
        'Black': M.plastic('Black', color=(0.016, 0.016, 0.018), rough=0.45),
        'Rubber': M.rubber('Rubber'),
        'Vent': M.plastic('Vent', color=(0.006, 0.006, 0.007), rough=0.8),
        'Steel': M.galvanised('Steel'),
        'Screen': M.lens('Screen', (0.10, 0.25, 0.35), emit=0.6),
        'Lamp': M.lens('Lamp', (0.05, 1.0, 0.25)),
    })
    for nd in MATS['Lamp'].node_tree.nodes:
        if nd.type == 'BSDF_PRINCIPLED':
            nd.inputs['Emission Strength'].default_value = 8.0


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def mk(name, fn, bevel=0.0, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40.0, 40.0)
    return ob


def bbox(ob):
    co = np.array([tuple(v.co) for v in ob.data.vertices])
    return co.min(axis=0), co.max(axis=0)


# =============================================================================
# the model
# =============================================================================

def island(p):
    x0, x1, y0, y1 = ISL
    bx(p, x0 + 0.12, x1 - 0.12, y0 + 0.12, y1, 0.0, ISL_H, 'Concrete')
    bx(p, x0, x1, y0, y0 + 0.12, 0.0, ISL_H, 'Hazard')                                  # lane-side kerb
    for x, s in ((x0, 1), (x1, -1)):
        bx(p, x, x + s * 0.12, y0 + 0.12, y1, 0.0, ISL_H, 'Hazard')                     # end kerbs


def cabinet(p):
    p.extrude(rrect(CW, CD, 0.03, 2), 'Z', Z0, Z1, 'Cabinet')


def cap(p):
    p.extrude(rrect(CW + 0.08, CD + 0.10, 0.03, 2, 0.0, -0.01), 'Z', Z1, Z1 + 0.05, 'Cabinet')   # rain cap
    bx(p, -CW / 2 + 0.02, CW / 2 - 0.02, -CD / 2 + 0.02, CD / 2 - 0.02, Z0 - 0.01, Z0 + 0.003, 'Black')  # plinth seal


def front(p):
    """Two door leaves (gap between), louvres low, HMI window, lamp bezel, side louvres, back duct."""
    for x0, x1 in ((-CW / 2 + 0.03, -0.01), (0.01, CW / 2 - 0.03)):
        bx(p, x0, x1, FY - 0.006, FY, Z0 + 0.12, Z1 - 0.20, 'Door')
        for k in range(5):                                                                 # louvres (slats)
            z = Z0 + 0.25 + k * 0.05
            bx(p, x0 + 0.08, x1 - 0.08, FY - 0.02, FY - 0.006, z - 0.012, z + 0.012, 'Door')
        bx(p, x0 + 0.07, x1 - 0.07, FY - 0.009, FY - 0.006, Z0 + 0.21, Z0 + 0.50, 'Vent')
        bx(p, x0 + 0.02 if x0 > 0 else x1 - 0.05, x0 + 0.05 if x0 > 0 else x1 - 0.02, FY - 0.03, FY - 0.006,
           Z0 + 0.95, Z0 + 1.15, 'Black')                                                  # handles at the gap
    bx(p, -0.45, -0.15, FY - 0.012, FY - 0.006, Z0 + 1.30, Z0 + 1.48, 'Black')            # HMI bezel
    bx(p, -0.43, -0.17, FY - 0.016, FY - 0.012, Z0 + 1.32, Z0 + 1.46, 'Screen')
    p.cylinder((0.30, FY - 0.006, Z0 + 1.39), (0.30, FY - 0.035, Z0 + 1.39), 0.035, 'Black', n=10)   # e-stop base
    p.cylinder((0.30, FY - 0.035, Z0 + 1.39), (0.30, FY - 0.06, Z0 + 1.39), 0.03, 'Hazard', n=10)
    bx(p, -0.13, 0.13, FY - 0.012, FY - 0.006, LAMP_Z - 0.03, LAMP_Z + 0.03, 'Black')     # lamp bezel
    for sx in (1, -1):                                                                     # side louvres
        for k in range(6):
            z = Z0 + 1.10 + k * 0.06
            bx(p, sx * CW / 2, sx * (CW / 2 + 0.015), -0.18, 0.18, z - 0.012, z + 0.012, 'Cabinet')
        bx(p, sx * CW / 2, sx * (CW / 2 + 0.004), -0.19, 0.19, Z0 + 1.07, Z0 + 1.43, 'Vent')
    for x0, x1 in ((-0.50, -0.01), (0.01, 0.50)):                                          # rear service doors
        bx(p, x0, x1, BY, BY + 0.006, Z0 + 0.12, Z1 - 0.20, 'Door')
        for k in range(4):
            z = Z1 - 0.40 - k * 0.05
            bx(p, x0 + 0.08, x1 - 0.08, BY + 0.006, BY + 0.02, z - 0.012, z + 0.012, 'Door')
        bx(p, x0 + 0.07, x1 - 0.07, BY + 0.006, BY + 0.009, Z1 - 0.58, Z1 - 0.33, 'Vent')
        hx = x1 - 0.05 if x0 < 0 else x0 + 0.02
        bx(p, hx, hx + 0.03, BY + 0.006, BY + 0.03, Z0 + 0.95, Z0 + 1.15, 'Black')        # handle
        ex = x0 + 0.01 if x0 < 0 else x1 - 0.03
        for z in (Z0 + 0.3, Z1 - 0.45):                                                    # hinges
            p.cylinder((ex + 0.01, BY + 0.012, z - 0.05), (ex + 0.01, BY + 0.012, z + 0.05), 0.012, 'Steel', n=6)
    bx(p, 0.25, 0.45, BY, BY + 0.12, 0.0, Z0 + 0.70, 'Steel')                              # cable duct


def arm_housing(p):
    """The fixed guide housing of the telescopic arm, with a rubber bellows ring at its mouth."""
    bx(p, -0.18, 0.18, HOUSING_Y, FY, ARM_Z - 0.16, ARM_Z + 0.16, 'Cabinet')
    bx(p, -0.15, 0.15, HOUSING_Y - 0.03, HOUSING_Y, ARM_Z - 0.13, ARM_Z + 0.13, 'Rubber')
    bx(p, -0.20, 0.20, FY - 0.01, FY, ARM_Z - 0.18, ARM_Z + 0.18, 'Steel')                 # mounting flange


def bollards(p):
    r = BOLLARD_R
    prof = [(ISL_H, 0.12), (ISL_H + 0.01, 0.12), (ISL_H + 0.01, r), (ISL_H + BOLLARD_H - 0.25, r),
            (ISL_H + BOLLARD_H - 0.15, r), (ISL_H + BOLLARD_H - 0.02, r), (ISL_H + BOLLARD_H, 0.0)]
    mats = ['Yellow', 'Yellow', 'Yellow', 'Black', 'Yellow', 'Yellow']
    for sx in (1, -1):
        p.lathe(prof, 12, 'Yellow', center=(sx * BOLLARD_X, BOLLARD_Y, 0.0), axis='Z', mats=mats)


def arm(p):
    """Telescopic beam (mostly inside the housing at rest) and the contact head: a black carrier, two copper shoes
    on springs (guide pins), a rubber lead-in frame.  Head face (copper) at HEAD_Y."""
    bx(p, -0.11, 0.11, HEAD_Y + 0.06, FY + 0.55, ARM_Z - 0.10, ARM_Z + 0.10, 'Steel')   # runs back into the cabinet
    bx(p, -0.30, 0.30, HEAD_Y + 0.03, HEAD_Y + 0.07, ARM_Z - 0.21, ARM_Z + 0.21, 'Black')   # carrier
    for dz in (-0.08, 0.08):
        p.extrude(rrect(0.50, 0.05, 0.01, 1, 0.0, ARM_Z + dz), 'Y', HEAD_Y, HEAD_Y + 0.02, 'Copper')
        for sx in (-0.18, 0.18):                                                          # spring pins
            p.cylinder((sx, HEAD_Y + 0.02, ARM_Z + dz), (sx, HEAD_Y + 0.03, ARM_Z + dz), 0.02, 'Steel', n=6)
    for dz in (-0.19, 0.19):                                                              # lead-in frame
        bx(p, -0.30, 0.30, HEAD_Y + 0.008, HEAD_Y + 0.03, ARM_Z + dz - 0.02, ARM_Z + dz + 0.02, 'Rubber')


def build():
    build_materials()
    parts = {
        'Island': mk('Island', island, 0.01),
        'Cabinet': mk('Cabinet', cabinet, 0.006),
        'Cap': mk('Cap', cap, 0.006),
        'Front': mk('Front', front, 0.0),
        'Housing': mk('Housing', arm_housing, 0.008),
        'Bollards': mk('Bollards', bollards, 0.0),
    }
    armo = mk('Arm', arm, 0.0)
    lamp = mk('Lamp', lambda p: bx(p, -0.12, 0.12, FY - 0.016, FY - 0.012, LAMP_Z - 0.02, LAMP_Z + 0.02, 'Lamp'))
    report_dims(parts, armo)
    print('[container_agv_charger] triangles per part: ' +
          ', '.join(f'{n} {K.tri_count(o)}' for n, o in list(parts.items()) + [('Arm', armo), ('Lamp', lamp)]))
    body = K.join(list(parts.values()), NAME)
    fit_lod1(body, K.tri_count(armo) // 2 + K.tri_count(lamp))
    LOD_PLAN['Arm'] = (0.5, 0.3)
    LOD_PLAN['Lamp'] = (1.0, 1.0)
    return [body, armo, lamp]


def proxies():
    b = Part(NAME + '_P2')
    x0, x1, y0, y1 = ISL
    bx(b, x0, x1, y0, y1, 0.0, ISL_H, 'Hazard')
    bx(b, -CW / 2, CW / 2, FY, BY, Z0, Z1 + 0.05, 'Cabinet')
    bx(b, -0.18, 0.18, HOUSING_Y, FY, ARM_Z - 0.16, ARM_Z + 0.16, 'Cabinet')
    for sx in (1, -1):
        b.lathe([(ISL_H, BOLLARD_R), (ISL_H + BOLLARD_H, BOLLARD_R)], 5, 'Yellow',
                center=(sx * BOLLARD_X, BOLLARD_Y, 0.0), axis='Z')
    bo = b.build(MATS)
    finish(bo, 0.0, 1, 40, 40)
    return {(NAME, 2): bo}


def fit_lod1(body, others):
    room = LIMITS[1] - others
    r = min(1.0, room / K.tri_count(body) * 0.97)
    for _ in range(12):
        c = K.make_lod(body, r, 'tmp_body')
        n = K.tri_count(c)
        K.remove_objects([c])
        if n <= room:
            break
        r *= 0.92
    LOD_PLAN[NAME] = (r, 'proxy')


def report_dims(parts, armo):
    lo, hi = bbox(parts['Cabinet'])
    DIMS['cabinet'] = tuple(float(v) for v in hi - lo)
    il, ih = bbox(parts['Island'])
    DIMS['island_height'] = float(ih[2])
    bl, bh = bbox(parts['Bollards'])
    DIMS['bollard_height'] = float(bh[2] - ISL_H)
    DIMS['bollard_x'] = float(bh[0] - 0.12)
    DIMS['bollard_front'] = float(bl[1] + (0.12 - BOLLARD_R))
    al, ah = bbox(armo)
    DIMS['head_face'] = float(al[1])


NODES = {'Arm': ((0.0, HEAD_Y, ARM_Z), NAME), 'Lamp': ((0.0, FY - 0.01, LAMP_Z), NAME), 'DockSocket': (DOCK, NAME)}


def place_agv(objs, dock):
    """Move the AGV's objects (built in its own frame) to the dock: heading along +X (turned +90 deg about Z)."""
    T = Matrix.Translation(Vector(dock)) @ Matrix.Rotation(radians(90), 4, 'Z')
    for o in objs:
        o.matrix_world = T @ o.matrix_world


def preview(lods):
    import container_agv as TA
    plate_y = DOCK[1] - AGV_CHG[0]                       # the AGV's plate face, docked
    side_y = DOCK[1] + AGV_W / 2                         # the AGV's widest point on the charger side
    for m in MATS.values():                              # the AGV's materials reuse some names: keep ours
        m.name = 'Charger_' + m.name
    agv = TA.build()
    place_agv(agv, DOCK)
    arm0 = lods['Arm'][0]
    ext = arm0.copy()
    ext.data = arm0.data.copy()
    bpy.context.scene.collection.objects.link(ext)
    ext.location = arm0.location + Vector((0, -STROKE, 0))
    body0 = [ls[0] for n, ls in lods.items() if n != 'Arm']
    info = [f'DockSocket (Unity) = {L.to_unity(DOCK, SP.STATION_TURN)} from {AGV} ChargeSocket {AGV_CHG}',
            f'head face rest y {DIMS["head_face"]:.3f}, extended {DIMS["head_face"] - STROKE:.3f}; AGV plate face '
            f'y {plate_y:.3f}; AGV side y {side_y:.3f}, bollard front y {DIMS["bollard_front"]:.3f}, island front y {ISL[2]:.3f}; '
            f'arm centre z {ARM_Z:.3f} = AGV contact height']
    cab = DIMS['cabinet']
    return dict(
        values={'cabinet_width': cab[0], 'cabinet_depth': cab[1], 'cabinet_height': cab[2],
                'island_height': DIMS['island_height'], 'arm_stroke': STROKE,
                'bollard_height': DIMS['bollard_height'], 'bollard_x': DIMS['bollard_x'],
                'dock_gap': (DIMS['head_face'] - STROKE) - plate_y,
                'agv_side_clearance': min(DIMS['bollard_front'], ISL[2]) - side_y},
        nodes=('Lamp', 'Arm'), info=info,
        extras=[
            dict(name='AGV docked, arm extended', loc=(7.5, 3.5, 5.0), target=(0.0, -1.6, 0.9), lens=30,
                 objs=body0 + [ext] + agv),
            dict(name='contact: head on the plate', loc=(1.7, -0.35, 1.7), target=(0.0, -1.0, 0.9), lens=35,
                 objs=body0 + [ext] + agv),
            dict(name='AGV docked, top', loc=(0.0, -1.2, 14.0), target=(0.0, -1.2, 0.0), lens=35,
                 objs=body0 + [ext] + agv),
            dict(name='front: arm retracted', loc=(1.6, -3.4, 1.6), target=(0.0, -0.4, 1.0), lens=35),
            dict(name='kerb and bollard', loc=(1.9, -1.9, 0.8), target=(0.95, -0.8, 0.3), lens=35),
        ])


if __name__ == '__main__':
    SP.station_main(NAME, build, LOD_PLAN, NODES, WEIGHTS, turn=SP.STATION_TURN, proxies=proxies,
                    proxy_reach={NAME: 0.05}, preview=preview)
