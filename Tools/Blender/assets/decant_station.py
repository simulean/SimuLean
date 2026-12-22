"""
SimuLean asset: decant station -- the fulfilment centre's goods-in workplace (a Combiner): the decanter takes a case
from the pallet on the lift table behind him, opens it on the case bed and fills the empty tote waiting at the fill
place; the full tote leaves on its leg, the next empty one moves up from the pre-place.  Derived from
unpacking_station.py (same profile, roller bed, waste cage, light bar, terminal and stack light; its worktop and
empties chute give way to the tote places, which are the scene's conveyors).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/decant_station.py -- [--look] [--quick] [--bake 2048]
            [--save 1024] [--out DIR]

Outputs
    Assets/SimuLean.Unity/Art/Models/DecantStation/DecantStation.fbx   (+ 5 PNG maps)
    Tools/Blender/build/DecantStation.blend

Spec: Tools/Blender/specs/DecantStation.json (2.7 x 1.4 x 1.6; the sockets the hand-overs use).
Real-world reference: decanting stations of e-commerce goods-in areas: a roller case bed at about 0.75 m where the
case is cut open, the store tote on its conveyor at 0.85 m beside it (put display above it), a terminal with a hand
scanner, a mesh cage for the cardboard, an LED light bar, a stack light.  Library palette: graphite frames, natural
aluminium, galvanised mesh, orange accents.

Model frame: authored front = -Y (the operator's side), flow along +X, +Z up; exported turned 180 deg
(station_parts.STATION_TURN), so Unity (x, y, z) = authored (x, z, y): front on Unity -Z, flow along Unity +X.  Origin
on the floor at the centre of the footprint.  Coordinates below are Unity ones (x along the flow, y up, z to the back).

The front row (z -0.25) holds the case bed (x -1.15 .. -0.25) and the two tote places of the scene's legs: the fill
place (x 0.40) and the pre-place (x 1.20), each leg a conveyor 0.76 wide running from z -0.63 towards +z.  Nothing of
the model stands in those corridors below 1.40 m: the rear frame stands at x -1.35 / -0.08, the light bar and the
put display reach over them, the pre-place guard stands in front of them (z -0.68).

Animation hierarchy (every name is a bare Transform with <name>_LOD0/1/2 meshes under it):
    DecantStation           root, on the floor at the footprint centre
    |- Body                 case bed, rear frame, light bar, put display, terminal, waste cage, guard (static)
    |- Beacon / Lamp_*      stack light on the pre-place guard's right post (station_parts)
    |- Place_Occupant_Stand_0           the case bed's roller top, where the case is opened (-0.70, 0.75, -0.25)
    |- ToteSocket           the fill place: the tote's base on its leg (0.40, 0.85, -0.25)
    |- PreTote              the pre-place: the next empty tote (1.20, 0.85, -0.25)
    '- Place_Staff_Work_0          where the decanter stands, between the bed and the tote (-0.15, 0, -0.85)
"""

import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import Part, finish       # noqa: E402
import station_parts as SP                  # noqa: E402

NAME = 'DecantStation'


def _uz(key):
    """A socket of this model in the authored frame (x, y = Unity z, z = Unity y)."""
    x, y, z = L.socket(NAME, key)
    return (x, z, y)


WORK = _uz('Place_Occupant_Stand_0')
TOTE = _uz('ToteSocket')
PRE = _uz('PreTote')
STAFF = _uz('Place_Staff_Work_0')
HX = L.value(NAME, 'length') / 2              # half the footprint along the flow
HY = L.value(NAME, 'depth') / 2               # half the footprint depth
UP_Z = L.load_spec(NAME)['size'][1]           # rear uprights / light bar top
LEG_PITCH = L.value(NAME, 'leg_pitch')

FY = WORK[1]                                  # the front row (authored y)
PR = 0.0225                                   # 45 mm aluminium profile half size
BED_X0, BED_X1 = -1.15, -0.25                 # case bed along the flow
BED_Y0, BED_Y1 = FY - 0.35, FY + 0.35         # case bed across (0.70 deep, centred on the front row)
BED_Z = WORK[2]                               # roller top
RR = 0.024                                    # roller radius
RPITCH = 0.075
LANE_HALF = 0.38                              # half a leg conveyor's width (the scene's 650 mm lane, 0.76 frames)
LANE_FRONT = FY - LANE_HALF                   # the legs' front ends
CLEAR_Z = 1.40                                # nothing of the model below this over the legs
REAR_Y = HY - 0.08                            # rear uprights' centre line
UPR_X = (-HX + PR, TOTE[0] - LANE_HALF - 0.10)            # rear uprights (left end; right of the bed, off the leg)
GUARD_Y = LANE_FRONT - 0.05                   # pre-place guard, in front of the leg
GUARD_X = (PRE[0] - LANE_HALF + PR + 0.005, HX - PR)
GUARD_TOP = 1.10
CAGE = (-1.27, -0.42, BED_Y1 + 0.08, REAR_Y - PR - 0.02, 0.95)   # waste cage x0, x1, y0, y1, height
BAR_Y = FY - 0.15                             # light bar line (over the front of the bed and the tote)
BAR_X = (-1.25, TOTE[0] + 0.30)
DISPLAY = (TOTE[0], FY - 0.17)                # put display over the fill place's front edge
BEACON_BASE = (GUARD_X[1], GUARD_Y, GUARD_TOP)

MATS = {}


def build_materials():
    MATS.update({
        'Frame': M.paint('Frame', (0.028, 0.030, 0.033), rough=0.45, wear=0.4),
        'Alu': M.dark_steel('Alu', color=(0.55, 0.56, 0.57), rough=0.35, metal=0.9),
        'Roller': M.dark_steel('Roller', color=(0.62, 0.63, 0.64), rough=0.25, metal=0.95),
        'Panel': M.paint('Panel', (0.62, 0.63, 0.61), rough=0.42, wear=0.25, dirt=0.6),
        'Edge': M.plastic('Edge', color=(0.02, 0.02, 0.022), rough=0.6),
        'Orange': M.paint('Orange', (0.85, 0.20, 0.01), rough=0.32, wear=0.35),
        'Mesh': M.galvanised('Mesh'),
        'Light': M.lens('Light', (0.92, 0.95, 1.0)),
        'Screen': M.lens('Screen', (0.10, 0.25, 0.40)),
        'Digits': M.lens('Digits', (1.0, 0.25, 0.05)),
        'Confirm': M.lens('Confirm', (0.10, 0.85, 0.30)),
        'Black': M.plastic('Black'),
        'Yellow': M.paint('Yellow', (0.95, 0.70, 0.02), rough=0.4, wear=0.3),
        'Cardboard': M.paint('Cardboard', (0.45, 0.30, 0.16), rough=0.8, wear=0.0, dirt=0.4),
    })
    MATS.update(SP.beacon_materials(M))


def mk(name, fn, bevel=0.003, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    return ob


def profile(p, a, b, mat='Alu'):
    """45 mm profile between two points along one axis."""
    lo = tuple(min(a[i], b[i]) - (PR if a[i] == b[i] else 0.0) for i in range(3))
    hi = tuple(max(a[i], b[i]) + (PR if a[i] == b[i] else 0.0) for i in range(3))
    p.box_minmax(lo, hi, mat)


def foot(p, x, y, r=0.025):
    p.cylinder((x, y, 0.0), (x, y, 0.012), r + 0.008, 'Black', n=10)
    p.cylinder((x, y, 0.012), (x, y, 0.04), 0.008, 'Alu', n=6)


def case_bed(p):
    """Roller case bed at 0.75: side channels along the flow, rollers across it, a stop lip at the -X end, a low back
    guide, legs with levelling feet, a shelf of flattened cartons below, the scanner holster on the front channel."""
    for ya, yb in ((BED_Y0, BED_Y0 + 0.03), (BED_Y1 - 0.03, BED_Y1)):
        p.box_minmax((BED_X0, ya, BED_Z - 0.10), (BED_X1, yb, BED_Z + 0.008), 'Frame')       # side channel
        for x in (BED_X0 + 0.06, BED_X1 - 0.06):
            p.box_minmax((x - 0.025, ya, 0.04), (x + 0.025, yb, BED_Z - 0.10), 'Frame')       # leg
            foot(p, x, (ya + yb) / 2)
    for x in (BED_X0 + 0.06, BED_X1 - 0.06):
        p.box_minmax((x - 0.02, BED_Y0 + 0.03, 0.18), (x + 0.02, BED_Y1 - 0.03, 0.22), 'Frame')   # cross brace
    p.box_minmax((BED_X0 + 0.09, BED_Y0 + 0.03, 0.22), (BED_X1 - 0.09, BED_Y1 - 0.03, 0.24), 'Panel')  # shelf
    p.box_minmax((BED_X0 + 0.14, BED_Y0 + 0.08, 0.24), (BED_X1 - 0.20, BED_Y1 - 0.08, 0.29), 'Cardboard')
    p.box_minmax((BED_X0 + 0.18, BED_Y0 + 0.10, 0.29), (BED_X1 - 0.30, BED_Y1 - 0.12, 0.31), 'Cardboard')
    n = int((BED_X1 - BED_X0 - 0.06) / RPITCH) + 1
    with p.no_bevel():
        for i in range(n):
            x = BED_X0 + 0.04 + i * RPITCH
            p.cylinder((x, BED_Y0 + 0.03, BED_Z - RR), (x, BED_Y1 - 0.03, BED_Z - RR), RR, 'Roller', n=10)
    # stop lip at the -X end and a low back guide (the case is pushed against them)
    p.box_minmax((BED_X0 - 0.012, BED_Y0, BED_Z - 0.10), (BED_X0, BED_Y1, BED_Z + 0.07), 'Orange')
    for x in (BED_X0 + 0.20, BED_X1 - 0.20):
        p.box_minmax((x - 0.01, BED_Y1 - 0.02, BED_Z + 0.008), (x + 0.01, BED_Y1, BED_Z + 0.09), 'Alu')
    p.box_minmax((BED_X0 + 0.05, BED_Y1 - 0.025, BED_Z + 0.06), (BED_X1 - 0.05, BED_Y1, BED_Z + 0.09), 'Yellow')
    # kick plate under the front channel
    p.box_minmax((BED_X0 + 0.04, BED_Y0 - 0.004, 0.05), (BED_X1 - 0.04, BED_Y0, 0.22), 'Panel')
    # hand-scanner holster on the front channel, near the operator, scanner in it
    hx = BED_X1 - 0.12
    p.box_minmax((hx - 0.05, BED_Y0 - 0.026, BED_Z - 0.17), (hx + 0.05, BED_Y0, BED_Z - 0.03), 'Black')
    p.box_minmax((hx - 0.03, BED_Y0 - 0.04, BED_Z - 0.13), (hx + 0.03, BED_Y0 - 0.006, BED_Z + 0.01), 'Yellow')
    p.box_minmax((hx - 0.035, BED_Y0 - 0.075, BED_Z + 0.01), (hx + 0.035, BED_Y0 - 0.005, BED_Z + 0.06), 'Yellow')
    p.box_minmax((hx - 0.03, BED_Y0 - 0.077, BED_Z + 0.02), (hx + 0.03, BED_Y0 - 0.075, BED_Z + 0.05), 'Black')
    # tool tray on the front channel's left: safety knife and tape gun
    tx = BED_X0 + 0.22
    p.box_minmax((tx - 0.12, BED_Y0 - 0.09, BED_Z - 0.05), (tx + 0.12, BED_Y0, BED_Z - 0.04), 'Alu')
    p.box_minmax((tx - 0.12, BED_Y0 - 0.09, BED_Z - 0.05), (tx + 0.12, BED_Y0 - 0.084, BED_Z - 0.01), 'Alu')
    p.box_minmax((tx - 0.09, BED_Y0 - 0.06, BED_Z - 0.04), (tx - 0.01, BED_Y0 - 0.035, BED_Z - 0.025), 'Orange')
    p.box_minmax((tx + 0.02, BED_Y0 - 0.075, BED_Z - 0.04), (tx + 0.10, BED_Y0 - 0.015, BED_Z + 0.02), 'Black')
    p.cylinder((tx + 0.06, BED_Y0 - 0.045, BED_Z + 0.04), (tx + 0.06, BED_Y0 - 0.045, BED_Z + 0.06), 0.035,
               'Panel', n=14)


def rear_frame(p):
    """Two rear uprights with a top crossbar, two arms to the light bar, a knee brace in the top plane towards the
    bar's free end, and the terminal on the right arm."""
    x0, x1 = UPR_X
    for x in (x0, x1):
        profile(p, (x, REAR_Y, 0.04), (x, REAR_Y, UP_Z - 0.004))
        p.box_minmax((x - 0.05, REAR_Y - 0.05, 0.0), (x + 0.05, REAR_Y + 0.05, 0.012), 'Alu')   # base plate
        p.box_minmax((x - PR - 0.002, REAR_Y - PR - 0.002, UP_Z - 0.004), (x + PR + 0.002, REAR_Y + PR + 0.002,
                     UP_Z), 'Edge')                                                         # end cap
        profile(p, (x, REAR_Y, 0.25), (x, BED_Y1 + PR, 0.25))                              # foot rail to the bed
    zt = UP_Z - 0.06
    profile(p, (x0, REAR_Y, zt), (x1, REAR_Y, zt))                                        # top crossbar
    profile(p, (x0, REAR_Y, 0.25), (x1, REAR_Y, 0.25))                                    # bottom crossbar
    for x in (x0 + 0.05, x1):
        profile(p, (x, REAR_Y - PR, zt), (x, BAR_Y - 0.02, zt))                           # arm
    # knee brace in the top plane, from the right upright to the bar's free end
    p.sweep([(x1 + PR, REAR_Y - 0.10, zt), (BAR_X[1] - 0.10, BAR_Y + 0.06, zt)], [(-0.012, -0.02), (0.012, -0.02),
            (0.012, 0.02), (-0.012, 0.02)], 'Alu', side=(0, 0, 1))
    # light bar along the flow, hanging from the arms and the brace
    zb = zt - PR
    p.box_minmax((BAR_X[0], BAR_Y - 0.05, zb - 0.045), (BAR_X[1], BAR_Y + 0.05, zb), 'Alu')
    p.box_minmax((BAR_X[0] + 0.02, BAR_Y - 0.04, zb - 0.048), (BAR_X[1] - 0.02, BAR_Y + 0.04, zb - 0.045), 'Light')
    for x in (BAR_X[0], BAR_X[1]):
        p.box_minmax((x - 0.004, BAR_Y - 0.052, zb - 0.05), (x, BAR_Y + 0.052, zb + 0.002), 'Edge')
    # cable duct down the right upright
    p.box_minmax((x1 + PR, REAR_Y - 0.015, 0.30), (x1 + PR + 0.02, REAR_Y + 0.015, zt - PR), 'Edge')
    # terminal: a screen on a drop from the right arm, facing the decanter, offset left off the fill leg
    ty = BED_Y1 - 0.08
    p.box_minmax((x1 - 0.015, ty - 0.015, 1.42), (x1 + 0.015, ty + 0.015, zt - PR), 'Alu')
    p.box_minmax((x1 - 0.06, ty + 0.02, 1.40), (x1 + 0.015, ty + 0.035, 1.44), 'Alu')                # bracket
    tx = x1 - 0.165
    p.box_minmax((tx - 0.15, ty - 0.03, 1.22), (tx + 0.15, ty + 0.02, 1.45), 'Black')
    p.box_minmax((tx - 0.135, ty - 0.034, 1.235), (tx + 0.135, ty - 0.03, 1.435), 'Screen')
    p.box_minmax((tx - 0.02, ty - 0.034, 1.224), (tx + 0.02, ty - 0.031, 1.232), 'Confirm')    # power led


def put_display(p):
    """Put display over the fill place's front edge: a digit window (quantity to put) and a confirm button, on a
    drop from the light bar."""
    x, y = DISPLAY
    zb = UP_Z - 0.06 - PR - 0.045
    p.box_minmax((x - 0.012, y - 0.012, CLEAR_Z + 0.12), (x + 0.012, y + 0.012, zb), 'Alu')
    p.box_minmax((x - 0.16, y - 0.04, CLEAR_Z + 0.005), (x + 0.16, y + 0.03, CLEAR_Z + 0.125), 'Black')
    p.box_minmax((x - 0.14, y - 0.044, CLEAR_Z + 0.03), (x + 0.04, y - 0.04, CLEAR_Z + 0.10), 'Digits')
    p.cylinder((x + 0.095, y - 0.04, CLEAR_Z + 0.065), (x + 0.095, y - 0.058, CLEAR_Z + 0.065), 0.03, 'Confirm',
               n=16)
    p.cylinder((x + 0.095, y - 0.04, CLEAR_Z + 0.065), (x + 0.095, y - 0.046, CLEAR_Z + 0.065), 0.037, 'Black',
               n=16)


def guard(p):
    """Guard in front of the pre-place (the tote moves from it to the fill place): two posts, a frame with a
    welded-mesh infill, a yellow top rail; the stack light stands on the right post."""
    xa, xb = GUARD_X
    for x in (xa, xb):
        profile(p, (x, GUARD_Y, 0.012), (x, GUARD_Y, GUARD_TOP - 0.004), 'Alu')
        p.box_minmax((x - 0.05, GUARD_Y - 0.05, 0.0), (x + 0.05, GUARD_Y + PR + 0.004, 0.012), 'Alu')   # off the leg
        p.box_minmax((x - PR - 0.002, GUARD_Y - PR - 0.002, GUARD_TOP - 0.004), (x + PR + 0.002, GUARD_Y + PR + 0.002,
                     GUARD_TOP), 'Edge')
    for z in (0.30, GUARD_TOP - 0.10):
        profile(p, (xa + PR, GUARD_Y, z), (xb - PR, GUARD_Y, z), 'Alu')
    # welded-mesh infill (galvanised wires at 50 mm) in the frame: one sees the tote through it
    za, zb = 0.30 + PR, GUARD_TOP - 0.10 - PR
    with p.no_bevel():
        nx = int(round((xb - xa - 2 * PR) / 0.05))
        for k in range(1, nx):
            x = xa + PR + k * (xb - xa - 2 * PR) / nx
            p.box_minmax((x - 0.002, GUARD_Y - 0.002, za), (x + 0.002, GUARD_Y + 0.002, zb), 'Mesh')
        nz = int(round((zb - za) / 0.05))
        for k in range(1, nz):
            z = za + k * (zb - za) / nz
            p.box_minmax((xa + PR, GUARD_Y - 0.004, z - 0.002), (xb - PR, GUARD_Y, z + 0.002), 'Mesh')
    p.box_minmax((xa - PR, GUARD_Y - PR - 0.004, GUARD_TOP - 0.10 + PR), (xb + PR, GUARD_Y + PR + 0.004,
                 GUARD_TOP - 0.10 + PR + 0.02), 'Yellow')


def waste_cage(p):
    """Mesh cage for the cut cardboard behind the bed: corner posts, top and bottom rails, wires, open top."""
    cx0, cx1, cy0, cy1, h = CAGE
    for x in (cx0, cx1):
        for y in (cy0, cy1):
            p.box_minmax((x - 0.015, y - 0.015, 0.0), (x + 0.015, y + 0.015, h), 'Mesh')
    sides = (((cx0, cy0), (cx1, cy0)), ((cx0, cy1), (cx1, cy1)), ((cx0, cy0), (cx0, cy1)), ((cx1, cy0), (cx1, cy1)))
    for z in (0.05, h):
        for (a, b) in sides:
            p.box_minmax((min(a[0], b[0]) - 0.008, min(a[1], b[1]) - 0.008, z - 0.008),
                         (max(a[0], b[0]) + 0.008, max(a[1], b[1]) + 0.008, z + 0.008), 'Mesh')
    p.box_minmax((cx0, cy0, 0.0), (cx1, cy1, 0.02), 'Mesh')
    k = 6
    for i in range(1, k):
        x = cx0 + (cx1 - cx0) * i / k
        for y in (cy0, cy1):
            p.cylinder((x, y, 0.05), (x, y, h), 0.003, 'Mesh', n=4)
    for i in range(1, 4):
        y = cy0 + (cy1 - cy0) * i / 4
        for x in (cx0, cx1):
            p.cylinder((x, y, 0.05), (x, y, h), 0.003, 'Mesh', n=4)
    for z in (0.35, 0.65):
        for (a, b) in sides:
            p.cylinder((a[0], a[1], z), (b[0], b[1], z), 0.003, 'Mesh', n=4)
    # some cut cardboard in it
    p.box(((cx0 + cx1) / 2 - 0.10, (cy0 + cy1) / 2, 0.17), (0.40, 0.26, 0.30), 'Cardboard')
    p.box(((cx0 + cx1) / 2 + 0.15, (cy0 + cy1) / 2 + 0.02, 0.40), (0.30, 0.02, 0.32), 'Cardboard')


def build_body():
    def f(p):
        case_bed(p)
        rear_frame(p)
        put_display(p)
        guard(p)
        waste_cage(p)
    return mk('Body', f)


def build_station():
    build_materials()
    objs = [build_body()]
    bo, lamps, _ = SP.build_beacon(MATS, BEACON_BASE, post=0.10, size=1.0)
    return objs + SP.name_beacon(bo, lamps)


def body_proxy():
    """LOD2 of the body (decimation cannot take its many separate parts below a few hundred triangles): bed, rear
    frame, light bar, terminal, put display, guard and cage as plain boxes."""
    x0, x1 = UPR_X
    zt = UP_Z - 0.06
    zb = zt - PR
    xa, xb = GUARD_X
    cx0, cx1, cy0, cy1, h = CAGE
    dx, dy = DISPLAY
    t = 0.01
    boxes = [((BED_X0, BED_Y0, BED_Z - 0.10), (BED_X1, BED_Y1, BED_Z), 'Roller'),
             ((BED_X0 + 0.035, BED_Y0, 0.0), (BED_X0 + 0.085, BED_Y1, BED_Z - 0.10), 'Frame'),
             ((BED_X1 - 0.085, BED_Y0, 0.0), (BED_X1 - 0.035, BED_Y1, BED_Z - 0.10), 'Frame'),
             ((BED_X0 + 0.09, BED_Y0 + 0.03, 0.22), (BED_X1 - 0.09, BED_Y1 - 0.03, 0.30), 'Cardboard'),
             ((BED_X0 - 0.012, BED_Y0, BED_Z - 0.10), (BED_X0, BED_Y1, BED_Z + 0.07), 'Orange'),
             ((BED_X0 + 0.05, BED_Y1 - 0.025, BED_Z), (BED_X1 - 0.05, BED_Y1, BED_Z + 0.09), 'Yellow'),
             ((x0 - PR, REAR_Y - PR, 0.0), (x0 + PR, REAR_Y + PR, UP_Z), 'Alu'),
             ((x1 - PR, REAR_Y - PR, 0.0), (x1 + PR, REAR_Y + PR, UP_Z), 'Alu'),
             ((x0, REAR_Y - PR, zt - PR), (x1, REAR_Y + PR, zt + PR), 'Alu'),
             ((x0 + 0.05 - PR, BAR_Y, zt - PR), (x0 + 0.05 + PR, REAR_Y, zt + PR), 'Alu'),
             ((x1 - PR, BAR_Y, zt - PR), (x1 + PR, REAR_Y, zt + PR), 'Alu'),
             ((BAR_X[0], BAR_Y - 0.05, zb - 0.048), (BAR_X[1], BAR_Y + 0.05, zb), 'Light'),
             ((x1 - 0.315, BED_Y1 - 0.11, 1.22), (x1 - 0.015, BED_Y1 - 0.06, 1.45), 'Screen'),
             ((dx - 0.16, dy - 0.04, CLEAR_Z + 0.005), (dx + 0.16, dy + 0.03, CLEAR_Z + 0.125), 'Digits'),
             ((xa - PR, GUARD_Y - PR, 0.0), (xa + PR, GUARD_Y + PR, GUARD_TOP), 'Alu'),
             ((xb - PR, GUARD_Y - PR, 0.0), (xb + PR, GUARD_Y + PR, GUARD_TOP), 'Alu'),
             ((xa - PR, GUARD_Y - PR, GUARD_TOP - 0.10), (xb + PR, GUARD_Y + PR, GUARD_TOP - 0.06), 'Yellow'),
             ((cx0, cy0, 0.0), (cx1, cy0 + t, h), 'Mesh'), ((cx0, cy1 - t, 0.0), (cx1, cy1, h), 'Mesh'),
             ((cx0, cy0, 0.0), (cx0 + t, cy1, h), 'Mesh'), ((cx1 - t, cy0, 0.0), (cx1, cy1, h), 'Mesh'),
             ((cx0 + t, cy0 + t, 0.0), (cx1 - t, cy1 - t, 0.35), 'Cardboard')]
    p = Part('Body_P2')
    for lo, hi, mat in boxes:
        p.box_minmax(lo, hi, mat)
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    return {('Body', 2): ob}


LOD_PLAN = {'Body': (0.38, 'proxy'), 'Beacon': (0.5, 0.2), 'Lamp_Green': (0.6, 0.25), 'Lamp_Amber': (0.6, 0.25),
            'Lamp_Red': (0.6, 0.25)}
TEXEL_WEIGHTS = {'Body': 1.0, 'Beacon': 2.0}
NODES = {'Body': ((0, 0, 0), NAME),
         **SP.beacon_nodes(BEACON_BASE, NAME),
         'Place_Occupant_Stand_0': (WORK, NAME),
         'ToteSocket': (TOTE, NAME),
         'PreTote': (PRE, NAME),
         'Place_Staff_Work_0': (STAFF, NAME)}


def corridor_check(objs):
    """Lowest point of the model over each leg corridor (must be above CLEAR_Z): the scene's conveyors run there."""
    import numpy as np
    co = L.world_coords([o for o in objs])
    out = []
    for name, cx in (('fill leg', TOTE[0]), ('pre-place leg', PRE[0])):
        m = (np.abs(co[:, 0] - cx) < LANE_HALF) & (co[:, 1] > LANE_FRONT)
        out.append((name, float(co[m, 2].min()) if m.any() else float('inf')))
    return out


def preview(lods):
    """--look: the corridor check, and close-ups; the lift table (fulfilment_props) at its place in front of the
    station with a pallet, a case, the totes and the decanter, as in the layout."""
    import bpy
    import numpy as np
    import simulean_kit as K
    import simulean_modular as KM
    import fulfilment_props as FP
    import warehouse_load_units as WLU
    lod0 = [ls[0] for ls in lods.values()]
    info = []
    for n, z in corridor_check(lod0):
        info.append(f'over the {n}: lowest model point {z:.3f} m (>= {CLEAR_Z:.2f}: '
                    f'{"ok" if z >= CLEAR_Z - 1e-6 else "IN THE WAY"})')
    coll = K.collection('DecantContext')
    ctx = []
    for m in bpy.data.materials:           # the props' materials reuse these names (simulean_materials replaces
        m.name = 'DS_' + m.name            # a material of the same name): keep the station's
    # the lift table where the layout puts it (door - 0.70, its centre 2.8 m in front of the station's)
    table = FP.build_piece('PalletLiftTable', coll=coll)
    tl = (-0.70, -2.80)
    for o in table:
        o.location = (tl[0], tl[1], 0.0)
    ctx += table
    tl_, tw, th = (WLU.KLT_SIZES[3][0] / 1000, WLU.KLT_SIZES[3][1] / 1000, WLU.KLT_SIZES[3][2] / 1000)
    cl, cw, ch = (c / 1000 for c in WLU.CARTON_SIZES[1])

    def box(name, lo, hi, color):
        p = Part(name)
        p.box_minmax(lo, hi, name)
        mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
        K.finalize_material(K.NB(mat, period={}), color, 0.6, 0.0)
        ob = p.build({name: mat}, coll=coll)
        finish(ob, 0.01, 1, 40, check=False)
        return ob
    blue, brown, wood = (0.03, 0.10, 0.35), (0.45, 0.30, 0.16), (0.50, 0.36, 0.20)
    for x in (TOTE[0], PRE[0]):                       # the totes, long side along the flow, and their lanes
        ctx.append(box('CtxTote', (x - tl_ / 2, FY - tw / 2, TOTE[2]), (x + tl_ / 2, FY + tw / 2, TOTE[2] + th), blue))
        ctx.append(box('CtxLane', (x - LANE_HALF, LANE_FRONT, TOTE[2] - 0.12), (x + LANE_HALF, HY + 0.6, TOTE[2]),
                       (0.25, 0.26, 0.27)))
    ctx.append(box('CtxCase', (WORK[0] - cl / 2, FY - cw / 2, WORK[2]), (WORK[0] + cl / 2, FY + cw / 2,
                   WORK[2] + ch), brown))
    ph = WLU.PH
    ctx.append(box('CtxPallet', (tl[0] - 0.4, tl[1] - 0.6, 0.0), (tl[0] + 0.4, tl[1] + 0.6, ph), wood))
    for i in range(2):
        for j in range(2):
            ctx.append(box('CtxCase', (tl[0] - 0.4 + i * 0.4, tl[1] - 0.6 + j * 0.6, ph),
                           (tl[0] - 0.4 + (i + 1) * 0.4 - 0.01, tl[1] - 0.6 + (j + 1) * 0.6 - 0.01, ph + ch), brown))
    person = KM.scale_figure(coll, (STAFF[0], STAFF[1], 0.0), 0.0)
    person.scale = (L.PERSON_H / 1.78,) * 3
    ctx.append(person)
    scene_objs = lod0 + ctx
    return {
        'nodes': ['PreTote'],
        'info': info,
        'extras': [
            dict(name='with lift table, totes, decanter', loc=(3.6, -6.4, 3.6), target=(0.0, -1.3, 0.6), lens=30,
                 objs=scene_objs),
            dict(name='lift table', loc=(tl[0] + 1.9, tl[1] - 1.9, 1.3), target=(tl[0], tl[1], 0.2), lens=35,
                 objs=table),
            dict(name='bed, display, tote (operator view)', loc=(STAFF[0] + 0.9, STAFF[1] - 1.0, 1.85),
                 target=(-0.1, FY, 1.0), lens=30, objs=scene_objs),
            dict(name='rear: cage, frame, legs', loc=(-1.6, 3.2, 2.2), target=(-0.3, 0.0, 0.8), lens=30,
                 objs=scene_objs),
        ],
    }


if __name__ == '__main__':
    SP.station_main(NAME, build_station, LOD_PLAN, NODES, TEXEL_WEIGHTS, turn=SP.STATION_TURN, proxies=body_proxy,
                    proxy_reach=0.08, preview=preview)
