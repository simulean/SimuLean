"""
SimuLean asset: body-in-white framing station (gate framer) for a body-shop model: a portal frame over the body
position, two side tooling gates and a roof gate carrying clamps and locating pins, a skid roller bed through
the station and six robot risers with mounting plates.  No robots in the model: the scene places the existing
IndustrialRobot (welding torch from RobotTools) on the RobotMount_* nodes.  Generic, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/framing_station.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look]

Outputs  Assets/SimuLean.Unity/Art/Models/FramingStation/FramingStation.fbx (+ FramingStation_*.png)
         Tools/Blender/build/FramingStation.blend, Tools/Blender/previews/framing_*.png

Frame: the station frame of the library -- flow along Unity +X (the body enters at -X and leaves at +X), front
(operator side, control cabinet, stack light) towards Unity -Z.  Authored in the kit frame (simulean_modular):
authored +X = Unity +X, authored +Y = Unity +Z, authored +Z = Unity +Y.  Pivot on the floor at the centre of the
body position.  Below, positions are in UNITY coordinates (x, y, z).  An authored yaw Rz(t) is Unity
Euler(0, -t, 0).

Footprint 6.9 (x) x 6.6 (z) m (the hazard border), portal 6.25 x 4.0 m, 3.9 m high; control cabinet in front at
x 2.2 .. 3.0, z -3.85 .. -3.45.
Skid roller bed: 6.0 m along x over [-3, +3], the SkidConveyor kit's bed (roller top 0.50, lines at z = +-0.50,
guide rollers on +z, chain and gearmotor on -z): RollerBed_6m modules (turned 90 deg) join it at x = +-3.0.
Four pneumatic skid clamps on the +z side at x = +-1.9.

Nodes (bare Transforms; meshes hang under them as <node>_LOD0/1/2):
    FramingStation      root (static: portal, risers, bed, cabinet)
    Gate_Front          side tooling gate at z = -1.25 (4.9 m long, 0.62 .. 3.58 m high; sill clamps, locating
                        pins, belt-line clamps): translate along local Z, -0.40 to open (out of the body's way)
    Gate_Back           the same at z = +1.25: translate +0.40 to open
    RoofGate            roof tooling (pivot (0, 2.86, 0)): four down-pointing roof clamps; translate local Y
                        +0.40 to open
    Beacon > Lamp_Green / Lamp_Amber / Lamp_Red   stack light on the cabinet (MachineStateView)
    SkidSocket          (0, 0.50, 0), turned Euler(0, 90, 0): a SkidConveyor/Skid root (its run, local +Z,
                        along the flow)
    BodySocket          (0, 0.69, 0), turned Euler(0, 90, 0): a CarBody root, nose towards +X (= the skid's
                        BodySocket when the skid is on SkidSocket)
    Place_Occupant_Stand_0          (0, 0.50, 0), no turn: the roller top at the body position, where an item's bottom (its
                        skid) goes -- the station element's item position
    Way_In         (-5.20, 0.50, 0): roller height upstream of the bed, where a transfer hands a body in: a
                        4.9 m skid body there clears the one at Place_Occupant_Stand_0 by 0.3 m
    Way_Out          (+5.20, 0.50, 0): as far downstream, where a transfer takes it out
    RobotMount_1..3     front risers (-1.6 / 0 / +1.6, 0.43, -2.6), identity rotation: an IndustrialRobot root
                        here faces the body (its forward, local +Z, points to +Z)
    RobotMount_4..6     back risers (-1.6 / 0 / +1.6, 0.43, +2.6), turned Euler(0, 180, 0)
                        Mounting plates 1.0 x 1.0 m on 0.40 m risers (robot base 0.86 m square).
"""

import os
import sys
import argparse
import time
from math import pi, radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
from mathutils import Matrix, Vector        # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import Part, finish       # noqa: E402
import skid_conveyor as SC                  # noqa: E402
import station_parts as SP                  # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
NAME = 'FramingStation'
OUT_DIR = library_dir(NAME)
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
YELLOW = SC.YELLOW

COL_X, COL_Y, TOP = 3.0, 2.0, 3.9           # portal columns, beam top
RAIL_X = 2.2                                # gate rails (along Y)
GATE_Y, GATE_T = 1.25, 0.075                # side gate plane, half thickness
GATE_Z0, GATE_Z1 = 0.62, 3.35               # gate bottom / top
ROBOTS = [(-1.6, -2.6, 0.0), (0.0, -2.6, 0.0), (1.6, -2.6, 0.0),
          (-1.6, 2.6, pi), (0.0, 2.6, pi), (1.6, 2.6, pi)]
RISER = 0.40
PLATE_TOP = RISER + 0.03
BODY_Z = SC.ROLLER_TOP + SC.BODY_Z
ROOF_Z = 2.86
BED_HALF = 3.0                              # the roller bed over x in [-3, 3]
HANDOVER_X = 4.90 + 0.30                    # entry / exit: a 4.9 m skid body there clears the one at Place_Occupant_Stand_0 by 0.3 m
CAB = (2.2, 3.0, -3.85, -3.45, 2.0)         # control cabinet x0, x1, y0, y1, top

MATS = {}
WEIGHTS = {}
bx = SC.bx


def build_materials():
    MATS.clear()
    NB = K.NB
    NB.default_period = {}
    MATS.update(SC.bed_materials(chain_axis='x'))        # the bed runs along x here
    MATS.update(SP.beacon_materials(M))
    x0, x1, y0, y1, top = CAB
    MATS.update({
        'Portal': M.paint('Portal', (0.10, 0.20, 0.34), rough=0.4, wear=0.8),
        'Gate': M.paint('Gate', (0.58, 0.60, 0.58), rough=0.42, wear=0.9),
        'Tool': M.paint('Tool', (0.045, 0.047, 0.05), rough=0.45, wear=1.4),
        'Cyl': M.dark_steel('Cyl', color=(0.62, 0.63, 0.65), rough=0.3, metal=0.9),
        'Rod': M.chrome('Rod'),
        'Pin': M.galvanised('Pin', rough=0.28),
        'Pad': M.plastic('Pad', color=(0.42, 0.16, 0.04), rough=0.6),
        'Valve': M.paint('Valve', (0.03, 0.18, 0.55), rough=0.35, wear=0.3),
        'Riser': M.paint('Riser', (0.06, 0.065, 0.07), rough=0.5, wear=1.0),
        'Plate': M.dark_steel('Plate', color=(0.35, 0.35, 0.36), rough=0.3, metal=0.95),
        'Tape': M.paint('Tape', YELLOW, rough=0.55, wear=0.0, dirt=0.15),       # floor marking (2 mm: no chips)
        'Panel': M.paint('Panel', (0.55, 0.56, 0.55), rough=0.4, wear=0.4),
        'Orange': M.paint('Orange', (0.85, 0.18, 0.02), rough=0.35, wear=0.2),
        'Grey': M.plastic('Grey', color=(0.25, 0.26, 0.27), rough=0.5),
        'Screen': M.screen('Screen', (x0 + 0.14, y0 - 0.014, 1.13), (1, 0, 0), (0, 0, 1), (x1 - x0 - 0.28, 0.27)),
    })


def mk(name, fn, bevel=0.003, seg=1, weight=1.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    WEIGHTS[ob.name] = weight
    return ob


# =============================================================================
# tooling helpers
# =============================================================================

SQ = [(-0.03, -0.03), (0.03, -0.03), (0.03, 0.03), (-0.03, 0.03)]


def basis(d, up):
    d = Vector(d).normalized()
    u = Vector(up)
    u = (u - d * u.dot(d)).normalized()
    w = u.cross(d)
    return Matrix((d, w, u)).transposed()            # columns: along d, across, up


def obox(p, c, size, R, mat):
    p.box(tuple(c), size, mat, rot=R)


def arm(p, a, b, mat='Tool', side=(0, 0, 1), sec=SQ):
    p.sweep([a, b], sec, mat, side=side)


def clamp(p, tip, d, up=(0, 0, 1)):
    """Pneumatic swing clamp whose pad face is at `tip`, pressing along `d`: jaw block, urethane pad, cylinder
    with rod behind it, sensor."""
    d = Vector(d).normalized()
    R = basis(d, up)
    u = R.col[2]
    t = Vector(tip)
    obox(p, t - d * 0.008, (0.016, 0.05, 0.07), R, 'Pad')
    obox(p, t - d * 0.05, (0.07, 0.06, 0.13), R, 'Tool')
    obox(p, t - d * 0.10 + u * 0.06, (0.05, 0.05, 0.05), R, 'Tool')                   # pivot block
    a = t - d * 0.14 + u * 0.09
    p.cylinder(tuple(a), tuple(a - d * 0.20), 0.028, 'Cyl', n=12)                    # cylinder barrel
    p.cylinder(tuple(a - d * 0.20), tuple(a - d * 0.22), 0.032, 'Tool', n=12)        # end cap
    p.cylinder(tuple(a), tuple(a + d * 0.06), 0.009, 'Rod', n=8)                     # piston rod
    obox(p, t - d * 0.10 - u * 0.05 + R.col[1] * 0.04, (0.03, 0.02, 0.02), R, 'Valve')   # proximity sensor


def pin_unit(p, tip, d, up=(0, 0, 1)):
    """Locating pin on a block: the pin's point at `tip`, along `d`."""
    d = Vector(d).normalized()
    R = basis(d, up)
    t = Vector(tip)
    obox(p, t - d * 0.11, (0.07, 0.08, 0.09), R, 'Tool')
    p.sweep([tuple(t - d * 0.075), tuple(t - d * 0.02), tuple(t)], K.circle(0.013, 10), 'Pin', scales=[1, 1, 0.25])


def tool_arm(p, root, tip, d, up=(0, 0, 1), kind='clamp'):
    """A square arm from the gate (`root`) to just behind the tool, then the tool at `tip`."""
    d = Vector(d).normalized()
    back = Vector(tip) - d * (0.18 if kind == 'clamp' else 0.15)
    arm(p, root, tuple(back), side=up if abs(Vector(up).dot((Vector(back) - Vector(root)).normalized())) < 0.9
        else (1, 0, 0))
    (clamp if kind == 'clamp' else pin_unit)(p, tip, d, up)


# =============================================================================
# parts
# =============================================================================

def build_portal():
    def frame(p):
        h = 0.125
        for sx in (-1, 1):
            for sy in (-1, 1):
                x, y = sx * COL_X, sy * COL_Y
                bx(p, x - h, x + h, y - h, y + h, 0.025, TOP - 0.30, 'Portal')
                bx(p, x - 0.25, x + 0.25, y - 0.25, y + 0.25, 0.0, 0.025, 'Steel')
                for dx in (-0.19, 0.19):
                    for dy in (-0.19, 0.19):
                        p.cylinder((x + dx, y + dy, 0.025), (x + dx, y + dy, 0.05), 0.014, 'Zinc', n=6)
                # knee brace towards the middle of the long beam
                arm(p, (x, y, TOP - 1.10), (x - sx * 0.80, y, TOP - 0.30), 'Portal', side=(0, 1, 0),
                    sec=[(-0.05, -0.04), (0.05, -0.04), (0.05, 0.04), (-0.05, 0.04)])
        for sy in (-1, 1):                                                       # long beams
            bx(p, -COL_X - h, COL_X + h, sy * COL_Y - 0.10, sy * COL_Y + 0.10, TOP - 0.30, TOP, 'Portal')
        for sx in (-1, 1):                                                       # end beams
            bx(p, sx * COL_X - 0.10, sx * COL_X + 0.10, -COL_Y + 0.10, COL_Y - 0.10, TOP - 0.30, TOP, 'Portal')
        for sx in (-1, 1):                                                       # gate rails
            x = sx * RAIL_X
            bx(p, x - 0.09, x + 0.09, -COL_Y + 0.10, COL_Y - 0.10, TOP - 0.28, TOP - 0.04, 'Portal')
            bx(p, x - 0.02, x + 0.02, -COL_Y + 0.12, COL_Y - 0.12, TOP - 0.32, TOP - 0.28, 'Zinc')
            for sy in (-1, 1):                                                   # roof-gate lift cylinders
                y = sy * 0.5
                p.cylinder((x, y, TOP - 0.32), (x, y, 3.20), 0.05, 'Cyl', n=14)
                p.cylinder((x, y, 3.20), (x, y, 3.17), 0.056, 'Tool', n=14)
        for sy in (-1, 1):                                                       # cable trays + cables
            y = sy * COL_Y
            bx(p, -COL_X, COL_X, y - 0.12, y + 0.12, TOP, TOP + 0.01, 'Zinc')
            for s2 in (-1, 1):
                bx(p, -COL_X, COL_X, y + s2 * 0.12 - 0.005, y + s2 * 0.12 + 0.005, TOP, TOP + 0.08, 'Zinc')
            for k in range(3):
                p.cylinder((-COL_X, y - 0.06 + 0.06 * k, TOP + 0.035), (COL_X, y - 0.06 + 0.06 * k, TOP + 0.035),
                           0.022, 'Black', n=8)

    def risers(p):
        for x, y, _ in ROBOTS:
            bx(p, x - 0.55, x + 0.55, y - 0.55, y + 0.55, 0.0, 0.02, 'Steel')
            bx(p, x - 0.45, x + 0.45, y - 0.45, y + 0.45, 0.02, RISER, 'Riser')
            bx(p, x - 0.50, x + 0.50, y - 0.50, y + 0.50, RISER, PLATE_TOP, 'Plate')
            for dx in (-0.42, 0.0, 0.42):
                for dy in (-0.42, 0.0, 0.42):
                    if dx or dy:
                        p.cylinder((x + dx, y + dy, PLATE_TOP), (x + dx, y + dy, PLATE_TOP + 0.015), 0.018,
                                   'Zinc', n=6)
            sy = 1 if y > 0 else -1
            bx(p, x - 0.15, x + 0.15, y + sy * 0.45, y + sy * 0.55, 0.10, 0.32, 'Grey')     # junction box
            bx(p, x - 0.05, x + 0.05, y + sy * 0.45, y + sy * 0.62, 0.0, 0.10, 'Black')     # cable duct

    def floor_tape(p):
        z0, z1 = 0.002, 0.004
        for sy in (-1, 1):
            bx(p, -3.45, 3.45, sy * 3.25, sy * 3.35, z0, z1, 'Tape')
        for sx in (-1, 1):
            for sy in (-1, 1):
                bx(p, sx * 3.35, sx * 3.45, sy * 0.85, sy * 3.25, z0, z1, 'Tape')

    def cabinet(p):
        x0, x1, y0, y1, top = CAB
        SP.control_cabinet(p, x0, x1, y0, y1, top, panel='Panel', frame='Frame', accent='Orange')
        bx(p, x0 + 0.1, x1 - 0.1, y1, y1 + 0.20, top - 0.12, top - 0.02, 'Zinc')        # cable duct to tray
    return [mk('FS_Portal', frame, 0.004, weight=0.35), mk('FS_Risers', risers, 0.004, weight=0.45),
            mk('FS_Tape', floor_tape, 0.0, weight=0.12), mk('FS_Cabinet', cabinet, 0.003, weight=0.6)]


def build_bed():
    """The SkidConveyor kit's roller bed (built along y, then turned so it runs along x) + skid clamps."""
    def bed(p):
        SC.bed_rails(p, -BED_HALF, BED_HALF)
        SC.bed_frame(p, (-1.5, 1.5), (-1.5, 1.5))
        SC.bed_motor(p, -2.2)
        for y in (-1.9, 1.9):                                     # skid clamps on the guide side (-x here)
            x = -SC.LINE_X - SC.BEAM_W
            bx(p, x - 0.15, x - 0.04, y - 0.08, y + 0.08, 0.0, 0.02, 'Steel')
            bx(p, x - 0.13, x - 0.06, y - 0.06, y + 0.06, 0.02, 0.50, 'Tool')
            p.cylinder((x - 0.095, y, 0.50), (x - 0.095, y, 0.58), 0.025, 'Cyl', n=10)
            bx(p, x - 0.13, x + 0.08, y - 0.04, y + 0.04, 0.615, 0.65, 'Tool')             # jaw over the runner
        p.transform_verts(p.bm.verts, Matrix.Rotation(radians(-90), 4, 'Z'))

    def rollers(p):
        SC.bed_rollers(p, SC.roller_ys(-BED_HALF, BED_HALF))
        p.transform_verts(p.bm.verts, Matrix.Rotation(radians(-90), 4, 'Z'))
    return [mk('FS_Bed', bed, 0.002, weight=0.5), mk('FS_Rollers', rollers, 0.0, weight=0.6)]


def build_side_gate(s):
    """Tooling gate in the plane y = s * GATE_Y; tools point to the body (towards y = 0)."""
    yg = s * GATE_Y
    yi = yg - s * GATE_T                                          # inner face
    d = (0, -s, 0)
    verts = (-2.4, -0.78, 0.78, 2.4)

    def frame(p):
        bx(p, -2.475, 2.475, yg - GATE_T, yg + GATE_T, 3.15, GATE_Z1, 'Gate')
        bx(p, -2.475, 2.475, yg - GATE_T, yg + GATE_T, GATE_Z0, GATE_Z0 + 0.15, 'Gate')
        for x in verts:
            bx(p, x - GATE_T, x + GATE_T, yg - GATE_T, yg + GATE_T, GATE_Z0 + 0.15, 3.15, 'Gate')
        for x in (-RAIL_X, RAIL_X):                               # carriages on the rails
            bx(p, x - 0.13, x + 0.13, yg - 0.12, yg + 0.12, GATE_Z1, TOP - 0.32, 'Steel')
        for x in (-2.4, 2.4):                                     # corner gussets
            for zc, dz in ((3.15, -1), (GATE_Z0 + 0.15, 1)):
                sxx = -1 if x > 0 else 1
                p.sweep([(x + sxx * GATE_T, yg, zc + dz * 0.30), (x + sxx * (GATE_T + 0.30), yg, zc)],
                        [(-0.02, -0.05), (0.02, -0.05), (0.02, 0.05), (-0.02, 0.05)], 'Gate', side=(0, 1, 0))
        for x in (-1.5, 1.5):                                     # valve terminals + hose bundle
            yo = yg + s * GATE_T
            bx(p, x - 0.20, x + 0.20, yo, yo + s * 0.10, 3.17, 3.31, 'Valve')
            bx(p, x - 0.22, x + 0.22, yo, yo + s * 0.02, 3.15, 3.33, 'Tool')
        for k in range(2):
            yo = yg + s * (GATE_T + 0.03 + 0.04 * k)
            p.cylinder((-2.4, yo, 3.12), (2.4, yo, 3.12), 0.012, 'Black', n=6)

    def tools(p):
        zt = GATE_Z0 + 0.15
        for x in (-1.85, -0.40, 0.40, 1.85):                      # sill clamps on risers from the bottom rail
            bx(p, x - 0.04, x + 0.04, yg - 0.04, yg + 0.04, zt, 0.92, 'Tool')
            tool_arm(p, (x, yg, 0.95), (x, s * 0.93, 0.95), d)
        for x in (-1.2, 1.2):                                     # locating pins into the sill
            bx(p, x - 0.04, x + 0.04, yg - 0.04, yg + 0.04, zt, 1.06, 'Tool')
            tool_arm(p, (x, yg, 1.09), (x, s * 0.90, 1.09), d, kind='pin')
        for x in (-0.78, 0.78):                                   # belt-line clamps on the inner verticals
            tool_arm(p, (x, yi, 1.72), (x, s * 0.86, 1.72), d)
            tool_arm(p, (x, yi, 2.15), (x, s * 0.78, 2.15), d)    # roof-rail / cant rail
        for x in (-2.4, 2.4):                                     # corner clamps from the end verticals
            sx = 1 if x > 0 else -1
            tool_arm(p, (x, yi, 1.40), (sx * 2.02, s * 0.84, 1.40), (-sx * 0.35, -s, 0))
    return [mk(f'FS_Gate{"F" if s < 0 else "B"}', frame, 0.004, weight=0.4),
            mk(f'FS_Tools{"F" if s < 0 else "B"}', tools, 0.002, weight=1.2)]


def build_roof_gate():
    zc = ROOF_Z

    def frame(p):
        for y in (-0.5, 0.5):
            bx(p, -2.35, 2.35, y - 0.06, y + 0.06, zc - 0.06, zc + 0.06, 'Gate')
            for x in (-RAIL_X, RAIL_X):
                bx(p, x - 0.06, x + 0.06, y - 0.06, y + 0.06, zc + 0.06, 3.0, 'Gate')
                p.cylinder((x, y, 3.0), (x, y, 3.20), 0.02, 'Rod', n=8)
        for x in (-1.5, 0.0, 1.5):
            bx(p, x - 0.06, x + 0.06, -0.44, 0.44, zc - 0.05, zc + 0.05, 'Gate')
        bx(p, -0.25, 0.25, -0.18, 0.18, zc + 0.06, zc + 0.20, 'Valve')

    def tools(p):
        for x in (-0.9, 0.35):
            for y in (-0.5, 0.5):
                tool_arm(p, (x, y, zc - 0.06), (x, y * 0.95, 2.40), (0, 0, -1), up=(1, 0, 0))
    return [mk('FS_RoofFrame', frame, 0.004, weight=0.4), mk('FS_RoofTools', tools, 0.002, weight=1.2)]


def build_piece():
    build_materials()
    static = build_portal() + build_bed()
    gf, gb = build_side_gate(-1), build_side_gate(1)
    roof = build_roof_gate()
    x0, x1, y0, y1, top = CAB
    beacon_base = (x1 - 0.12, (y0 + y1) / 2, top)
    body, lamps, base = SP.build_beacon(MATS, beacon_base, post=0.20, prefix='FS_BC', size=1.3)
    for o in [body] + list(lamps.values()):
        WEIGHTS[o.name] = 0.8
    nodes = {None: static, 'Gate_Front': gf, 'Gate_Back': gb, 'RoofGate': roof, 'Beacon': [body]}
    nodes.update({k: [v] for k, v in lamps.items()})
    lod = {'FS_Portal': (0.45, 0.2), 'FS_Risers': (0.4, 0.15), 'FS_Tape': (1.0, 1.0), 'FS_Cabinet': (0.4, 0.2),
           'FS_Bed': (0.35, 0.15), 'FS_Rollers': (0.3, None),
           'FS_GateF': (0.45, 0.2), 'FS_GateB': (0.45, 0.2), 'FS_ToolsF': (0.3, 0.08), 'FS_ToolsB': (0.3, 0.08),
           'FS_RoofFrame': (0.45, 0.2), 'FS_RoofTools': (0.3, 0.08),
           body.name: (0.5, 0.25)}
    lod.update({o.name: (0.6, 0.3) for o in lamps.values()})
    sockets = {'SkidSocket': (0, 0, SC.ROLLER_TOP), 'BodySocket': (0, 0, BODY_Z), 'Place_Occupant_Stand_0': (0, 0, SC.ROLLER_TOP),
               'Way_In': (-HANDOVER_X, 0, SC.ROLLER_TOP), 'Way_Out': (HANDOVER_X, 0, SC.ROLLER_TOP)}
    for i, (x, y, _) in enumerate(ROBOTS, 1):
        sockets[f'RobotMount_{i}'] = (x, y, PLATE_TOP)
    pivots = {'Gate_Front': (0, -GATE_Y, 0), 'Gate_Back': (0, GATE_Y, 0), 'RoofGate': (0, 0, ROOF_Z),
              'Beacon': base, 'Lamp_Green': base, 'Lamp_Amber': base, 'Lamp_Red': base}
    parents = {'Lamp_Green': 'Beacon', 'Lamp_Amber': 'Beacon', 'Lamp_Red': 'Beacon'}
    return KM.Piece(NAME, 'fixed', nodes, levels=3, lod=lod, pivots=pivots, parents=parents, sockets=sockets)


# authored yaw of the sockets (Unity Euler(0, -yaw, 0)): the skid / body run along +X, the back robots face -Y
SOCKET_YAW = {'SkidSocket': -pi / 2, 'BodySocket': -pi / 2}
SOCKET_YAW.update({f'RobotMount_{i}': yaw for i, (_, _, yaw) in enumerate(ROBOTS, 1)})


def turn_sockets(root):
    for o in root.children_recursive:
        yaw = SOCKET_YAW.get(o.name)
        if yaw:
            o.rotation_euler = (0, 0, yaw)
    bpy.context.view_layer.update()


# =============================================================================
# previews
# =============================================================================

def load_meshes(blend, names):
    """Append objects by name from a build .blend -> {name: object} (render-only copies)."""
    out = {}
    if not os.path.exists(blend):
        return out
    with bpy.data.libraries.load(blend, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n in names]
    coll = K.collection('PreviewSources')
    for o in dst.objects:
        if o is not None:
            coll.objects.link(o)
            out[o.name] = o
    bpy.context.view_layer.update()
    for o in out.values():
        wm = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = wm
        o.hide_render = True
    return out


def robot_meshes():
    """The IndustrialRobot's LOD0 meshes in its zero pose, in the kit frame (forward = +Y), from its build .blend."""
    blend = os.path.join(BUILD_DIR, 'IndustrialRobot.blend')
    if not os.path.exists(blend):
        return []
    with bpy.data.libraries.load(blend, link=False) as (src, _):
        names = [n for n in src.objects if n.endswith('_LOD0')]
    obs = load_meshes(blend, names)
    R = Matrix.Rotation(pi, 4, 'Z')                       # robot authored front = -Y; the mounts face +Y
    for o in obs.values():
        o.matrix_world = R @ o.matrix_world
    return list(obs.values())


def preview_renders(pc, quick):
    scene = bpy.context.scene
    KM.hide_kit([pc])
    KM.studio(scene, k=2.5, floor=120)
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'framing_{n}.png')      # noqa: E731
    T, Rz = Matrix.Translation, lambda a: Matrix.Rotation(a, 4, 'Z')   # noqa: E731
    robots = robot_meshes()
    body = SC.load_body()
    skid = load_meshes(os.path.join(BUILD_DIR, 'SkidConveyor.blend'), ['Skid_LOD0']).get('Skid_LOD0')
    bed = load_meshes(os.path.join(BUILD_DIR, 'SkidConveyor.blend'), ['RollerBed_6m_LOD0']).get('RollerBed_6m_LOD0')
    Rinv = KM.R180.inverted()
    socks = {o.name: o.matrix_world.copy() for o in pc.root.children_recursive if o.type == 'EMPTY'}

    def at(name):
        return Rinv @ socks[name] @ KM.R180

    def cell(coll, level=0, gates_open=False):
        pose = {'Gate_Front': T((0, -0.4, 0)), 'Gate_Back': T((0, 0.4, 0)), 'RoofGate': T((0, 0, 0.4))} \
            if gates_open else None
        KM.place(pc, Matrix.Identity(4), coll, level, node_pose=pose)
        for i in range(1, 7):
            for r in robots:
                SC.put(coll, r, at(f'RobotMount_{i}') @ r.matrix_world)
        if skid is not None:
            SC.put(coll, skid, at('SkidSocket') @ Rinv @ skid.matrix_world)
        if body is not None:
            SC.put(coll, body, at('BodySocket'))
        if bed is not None:
            for x0 in (-9.0, 3.0):
                SC.put(coll, bed, T((x0, 0, 0)) @ Rz(-pi / 2) @ Rinv @ bed.matrix_world)
    coll = K.collection('PreviewCell')
    cell(coll)
    KM.scale_figure(coll, (-1.0, -4.2, 0), 0.3)
    hero = ((-8.5, -10.5, 6.5), (0.0, 0.0, 1.4), 30)
    KM.render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Top', (0, 0, 30), (0, 0, 0), 40, ortho=9.0), out('top'), res, spp)
    coll.hide_render = True
    c = K.collection('PreviewEmpty')                       # no robots, no body: the gates' tooling
    KM.place(pc, Matrix.Identity(4), c, 0)
    KM.render(scene, KM.camera(scene, 'Cam_Empty', (7.5, -9.0, 5.0), (0.0, 0.0, 1.2), 30), out('empty'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Tools', (0.6, 0.7, 1.7), (-0.4, -1.2, 1.25), 24), out('tools'), res, spp)
    c.hide_render = True
    for lvl in (1, 2):
        cl = K.collection(f'PreviewCell_LOD{lvl}')
        KM.place(pc, Matrix.Identity(4), cl, lvl)
        KM.render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 625), spp)
        cl.hide_render = True


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--no-render', action='store_true')
    ap.add_argument('--look', action='store_true')
    args = ap.parse_args(argv)
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))   # OptiX bakes black here
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(BUILD_DIR, exist_ok=True)
    pc = build_piece()
    if args.look:
        KM.studio(scene, k=2.5)
        KM.render(scene, KM.camera(scene, 'Cam_Look', (-8.5, -10.5, 6.5), (0.0, 0.0, 1.4), 30),
                  os.path.join(PREVIEW_DIR, 'framing_look.png'), (1600, 1000), 24 if args.quick else 96)
        return
    KM.bake_kit([pc], OUT_DIR, NAME, args.bake, args.save, weights=WEIGHTS, ao_distance=0.5)
    KM.build_lods(pc)
    KM.report([pc])
    KM.rotate_to_export([pc])
    root = KM.rig(pc)
    turn_sockets(root)
    K.export_fbx(root, os.path.join(OUT_DIR, f'{NAME}.fbx'))
    blend = os.path.join(BUILD_DIR, f'{NAME}.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    if not args.no_render:
        preview_renders(pc, args.quick)
        bpy.ops.wm.save_as_mainfile(filepath=blend)
    print(f'[framing] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
