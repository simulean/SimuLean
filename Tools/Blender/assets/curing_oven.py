"""
SimuLean kit: curing oven for car bodies on skids (paint shop: e-coat, sealer, primer and top-coat ovens).  One FBX
per piece, one shared texture set CuringOven_*.png and material CuringOven.mat.  Generic, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/curing_oven.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look]

--look builds the kit with the source materials (no bake, nothing written under Assets), renders one sheet closed and
one with every Roof switched off (previews/curingoven_look*.png), and prints the triangles per LOD.

Outputs  Assets/SimuLean.Unity/Art/Models/CuringOven/<Piece>.fbx (+ CuringOven_*.png)
         Tools/Blender/build/CuringOven.blend, Tools/Blender/previews/curingoven_*.png

Real-world reference: the long convection ovens of a car paint shop (100 m and more, 140-180 C): an insulated tunnel
of sandwich panels on a steel frame, a skid roller conveyor through it, heater boxes (burner + circulation fan) on
the roof feeding supply ducts that blow through nozzle ducts low on the inner walls, a return duct, access doors
along one side, and air-seal vestibules at both ends whose openings follow the body's silhouette to keep the heat in.

Frame (kit rules): authored +X = Unity +X, authored +Y = Unity +Z (the run), authored +Z = Unity +Y.  Metres.
Every piece has its pivot on the floor at the tunnel centre line.  Coordinates below are Unity's (x, y up, z run).

Section: inside 3.50 m wide (x +-1.75) x 4.30 m high; 0.20 m insulated panel walls (outside x +-1.95) and roof
(top 4.50); steel columns outside every 6 m (z 0.02-0.22) with a roof beam over them; a galvanised inner lining and
floor sheet; supply nozzle ducts along the lower inner walls (0.05-0.55), a return duct under the ceiling; the
skid roller bed of skid_conveyor (roller top 0.50, runner lines x +-0.50; no drive inside).  On the roof: the
supply duct (0.9 x 0.6, at x -1.40), the return duct (d 0.56, at x +1.40) and, on every module, a heater box
(1.7 x 2.4 x 1.45) with its burner and circulation fan; a yellow gas main along the +X wall under the eaves with
a riser to each burner.

Node contract (what a view or a visual reaction finds by name; flow along local +Z, the kit frame):
    Way_In / Way_Out   on Oven_Entry / Oven_Exit: where the skid line meets the oven (roller top)
    Path_1 .. Path_n           per piece, in order along its run; joined in piece order (entry, modules, a turn,
                               modules ..., exit) they follow a U-turn (a Delay's pathFromSockets sorts them along
                               its entry -> exit line instead: right for a straight oven only)
    Table                      the turn's turntable deck (pivot at its centre, turns about local Y)
    Place_Occupant_Stand_0                 the turn's deck centre at roller top, under Table
    Roof                       the roof and its plant, a part of its own on every piece (hiddenParts "Roof")

Oven_Module_6m       tiling SEGMENT along local +Z over [0, 6] m.  Nodes SkidSocket and Path_1 (0, 0.50, 3.0): a
                     Skid root at the middle of the module, the module's point of the oven's path.  LOD1 drops the panel seams, rollers, nozzles and burner details,
                     LOD2 also the bed frame (tiling: no decimation).
Oven_Module_6m_Door  the same with an insulated access door (0.9 x 2.0 m, hinged, lever latch) in the -X wall at
                     z 2.55-3.45 and a temperature panel beside it; use it every second module or so.
Oven_Module_6m_Window
                     the same with an inspection window in both walls (u 0.60-5.40, z 0.95-2.75: a body on its skid
                     shows whole), framed, with three mullions, and a lamp strip under the ceiling inside each wall so
                     the bodies passing are lit; open (no pane: the kit's one baked material cannot be transparent).
                     One or two in a long oven, where the camera passes.
Oven_Entry           CAP over [-3, 0]: the air-seal vestibule.  End wall with a body-shaped opening (2.16 m wide
                     up to 1.75 m, closing to 1.50 m at 2.50 m: a 1.80 m body on a skid passes with ~0.1 m to
                     spare), an air-knife frame round it inside, the air-seal fan unit and an exhaust stack on the
                     roof, the roller bed through it.  Node Way_In (0, 0.50, -3.0): roller top at the outer
                     end (a RollerBed_6m outside ends here).
Oven_Exit            CAP over [0, +3] (at the end of the run, unturned): the same vestibule mirrored.  Node
                     Way_Out (0, 0.50, 3.0).
Oven_Turn            FIXED: a turning chamber, 6.20 x 6.20 m outside (x -3.10 .. +3.10, z 0 .. 6.20), that turns the
                     run 90 deg to the right: the run comes in along +Z through the opening in its -Z wall (the
                     joint with a module's end at z = 0) and leaves along +X through the opening in its +X wall
                     (centred at z = 3.10); the -X and +Z walls are closed.  Inside, a skid turntable: the floor-
                     fixed base and support rail, and the node Table (pivot (0, 0, 3.10)): the 5.4 m roller deck,
                     rest pose with its rails along local Z (in line with the incoming run), turned 90 deg about
                     local Y to send the skid out along +X.  Nodes Path_1 (0, 0.50, 3.10) under the root (the
                     corner of the oven's path) and Place_Occupant_Stand_0 (0, 0.50, 3.10) under Table.  Roof: the roof, the
                     roof ducts carried on from the incoming module (with end caps) and a heater box.
                     A U-turn is two turns: the second one 6.20 m along +X from the first, turned Euler(0, 90, 0)
                     (its local +Z along the first one's +X), at (3.10, 0, 3.10) from the first one's origin; the
                     return run leaves the second turn along -Z, 6.20 m from the outgoing one (the rows' walls
                     2.30 m apart).  A left turn is the piece run backwards (in at the +X opening, out at -Z; its
                     Path_1 is the same corner).

A run of length L: Entry at z = 0, n = L / 6 modules from z = 0, Exit at z = L (100 m: 17 modules = 102 m).

Every piece has a child node Roof (Roof_LOD0/1/2): the roof panel and ceiling lining, the return duct and its grilles
under the ceiling, the supply and return ducts on the roof and, per piece, its roof plant (the module's heater box with
burner, gas riser and duct supports; the vestibule's air-seal fan unit, exhaust stack and duct end caps) and the window
module's lamp strips.  Switch it off (a station's hiddenParts "Roof") to look into the tunnel from above, the
simulation camera's open-roof convention; the walls with their coping, the columns and their roof beams, the gas main
and the air-knife frame stay.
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
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import Part, NB, finish   # noqa: E402
import skid_conveyor as SC                  # noqa: E402
import paint_shop_parts as PS               # noqa: E402
from paint_shop_parts import bx             # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('CuringOven')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'CuringOven'

SEG = 6.0
VL = 3.0                         # vestibule length
IW, T = 1.75, 0.20               # inside half width, panel thickness
OW = IW + T
IH = 4.30                        # inside height
ROOF = IH + T                    # roof top 4.50
TOP = PS.ROLLER_TOP
SUP = (-1.85, -0.95, ROOF + 0.05, ROOF + 0.65)        # supply duct x0, x1, z0, z1
RET_X, RET_R = 1.40, 0.28                              # return duct
RET_Z = ROOF + 0.05 + RET_R + 0.05
HEAT = (-0.75, 0.95, 1.8, 4.2, ROOF + 0.05, ROOF + 1.50)   # heater box x0, x1, y0, y1, z0, z1
GAS_X, GAS_Z = OW + 0.34, 4.20
DOOR = (2.55, 3.45, 2.00)        # access door y0, y1, height
WIN = (0.60, 5.40, 0.95, 2.75)   # inspection window u0, u1, z0, z1 (both walls)
# the vestibule opening: half width at heights (x, z), bottom to top, symmetric about x = 0
OPENING = [(1.00, 0.0), (1.08, 1.10), (1.08, 1.75), (0.95, 2.05), (0.75, 2.50)]
GAP = 0.0025
TC = 3.10                        # the turn's outer half width (inside half width TC - T: the deck turns clear)
TCI = TC - T
TT_HALF = 2.70                   # the turn's deck: half its length

MATS = {}
WEIGHTS = {}
LODS = {}


def build_materials():
    MATS.clear()
    NB.default_period = {'y': SEG}
    MATS.update(SC.bed_materials())                    # Frame (bed blue), Roller, Hub, Steel, Zinc, Chain, Guard...
    MATS.update(PS.common_materials())
    MATS.update({
        'Panel': M.paint('Panel', (0.60, 0.61, 0.59), rough=0.42, wear=0.12, dirt=0.55),
        'Seam': M.paint('Seam', (0.30, 0.31, 0.31), rough=0.45, wear=0.3),
        'Inner': M.galvanised('Inner', rough=0.5),
        'Steelwork': M.paint('Steelwork', (0.045, 0.05, 0.056), rough=0.45, wear=0.6),
        'Clad': M.galvanised('Clad', rough=0.55),
        'Heater': M.paint('Heater', (0.42, 0.44, 0.45), rough=0.4, wear=0.3),
        'Burner': M.paint('Burner', (0.50, 0.06, 0.03), rough=0.35, wear=0.4),
        'Gas': M.paint('Gas', (0.80, 0.55, 0.02), rough=0.35, wear=0.4),
        'Door': M.paint('Door', (0.55, 0.56, 0.54), rough=0.4, wear=0.25),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.45),
        'Nozzle': M.dark_steel('Nozzle', color=(0.03, 0.03, 0.032), rough=0.6, metal=0.4),
        'Screen': M.lens('Screen', (0.15, 0.55, 0.30)),
        'Lamp': M.lens('Lamp', (1.0, 0.92, 0.78), emit=1.6),
        # the turn's turntable (as skid_conveyor's)
        'Yellow': M.paint('Yellow', SC.YELLOW, rough=0.55, wear=0.0, dirt=0.15),
        'Rail': M.dark_steel('Rail', color=(0.09, 0.09, 0.09), rough=0.35, metal=0.9),
        'Plinth': M.paint('Plinth', (0.13, 0.14, 0.15), rough=0.5, wear=0.8),
        'Rubber': M.rubber('Rubber'),
    })
    NB.default_period = {}


def mk(name, fn, bevel=0.0, weight=1.0, lod=None):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40)
    WEIGHTS[ob.name] = weight
    if lod is not None:
        LODS[ob.name] = lod
    return ob


def Y(s, u):
    return s * u


# =============================================================================
# geometry along the run (s = +-1, y = s * u)
# =============================================================================

def wall(p, k, ya, yb, x0, x1, z0, z1, mat, window):
    """One wall layer between x0 and x1; with a window, built round the opening WIN."""
    if not window:
        bx(p, k * x0, k * x1, ya, yb, z0, z1, mat)
        return
    wu0, wu1, wz0, wz1 = WIN
    bx(p, k * x0, k * x1, ya, yb, z0, wz0, mat)
    bx(p, k * x0, k * x1, ya, yb, wz1, z1, mat)
    bx(p, k * x0, k * x1, ya, wu0, wz0, wz1, mat)
    bx(p, k * x0, k * x1, wu1, yb, wz0, wz1, mat)


def shell(p, s, u0, u1, window=False):
    """Walls (panel + inner lining), inner floor sheet, base channel and coping, the inner nozzle ducts and the gas
    main; the roof and what hangs under or stands on it is roof()."""
    ya, yb = Y(s, u0), Y(s, u1)
    for k in (-1, 1):
        wall(p, k, ya, yb, IW + 0.01, OW, 0.0, ROOF, 'Panel', window)              # wall
        wall(p, k, ya, yb, IW, IW + 0.01, 0.02, IH, 'Inner', window)               # lining
        bx(p, k * OW, k * (OW + 0.04), ya, yb, 0.0, 0.15, 'Seam')                  # base channel
        bx(p, k * (OW - 0.02), k * (OW + 0.05), ya, yb, ROOF - 0.08, ROOF + 0.04, 'Seam')   # coping
        bx(p, k * (IW - 0.32), k * IW, ya, yb, 0.05, 0.55, 'Inner')                 # supply nozzle duct
    p.cylinder((GAS_X, ya, GAS_Z), (GAS_X, yb, GAS_Z), 0.05, 'Gas', n=10, cap=False)  # gas main (+X)
    bx(p, -IW, IW, ya, yb, 0.008, 0.02, 'Inner')                                     # floor sheet


def roof(p, s, u0, u1):
    """The roof, continuous along the run (unbevelled, so it tiles): roof panel, ceiling lining, the return duct
    under the ceiling, the supply and return ducts on the roof.  With the piece's roof plant it is the Roof node."""
    ya, yb = Y(s, u0), Y(s, u1)
    bx(p, -OW, OW, ya, yb, IH, ROOF, 'Panel')                                        # roof panel
    bx(p, -IW, IW, ya, yb, IH - 0.01, IH, 'Inner')                                   # ceiling lining
    bx(p, -0.60, 0.60, ya, yb, IH - 0.32, IH - 0.01, 'Inner')                       # return duct (inside)
    bx(p, SUP[0], SUP[1], ya, yb, SUP[2], SUP[3], 'Clad')                            # supply duct
    p.cylinder((RET_X, ya, RET_Z), (RET_X, yb, RET_Z), RET_R, 'Clad', n=20, cap=False)   # return duct


def seams(p, s, us):
    """Panel joints: vertical cover strips on the outer walls."""
    for u in us:
        for k in (-1, 1):
            bx(p, k * OW, k * (OW + 0.012), Y(s, u - 0.03), Y(s, u + 0.03), 0.15, ROOF - 0.12, 'Seam')


def steel(p, s, us):
    """Columns outside the walls and the roof beam over them (z span 0.20 from u)."""
    for u in us:
        ya, yb = Y(s, u), Y(s, u + 0.20)
        for k in (-1, 1):
            bx(p, k * (OW + 0.04), k * (OW + 0.24), ya, yb, 0.0, ROOF + 0.25, 'Steelwork')
            bx(p, k * (OW + 0.00), k * (OW + 0.30), Y(s, u - 0.05), Y(s, u + 0.25), 0.0, 0.015, 'DarkSteel')
        bx(p, -(OW + 0.24), OW + 0.24, ya, yb, ROOF + 0.04, ROOF + 0.25, 'Steelwork')


def nozzles(p, s, us):
    """Slot nozzles on the supply ducts' inner faces."""
    for u in us:
        for k in (-1, 1):
            x = k * (IW - 0.32)
            bx(p, x - k * 0.006, x, Y(s, u - 0.12), Y(s, u + 0.12), 0.22, 0.42, 'Nozzle')


def grilles(p, s, us):
    """Grilles on the return duct under the ceiling (part of the Roof)."""
    for u in us:
        bx(p, -0.45, 0.45, Y(s, u - 0.15), Y(s, u + 0.15), IH - 0.326, IH - 0.32, 'Nozzle')


def heater(p, s):
    """Heater box on the roof: casing, fan motor, connections to the supply and return ducts, duct supports."""
    x0, x1, y0, y1, z0, z1 = HEAT
    bx(p, x0, x1, Y(s, y0), Y(s, y1), z0, z1, 'Heater')
    bx(p, x0 - 0.03, x1 + 0.03, Y(s, y0 - 0.03), Y(s, y1 + 0.03), z1, z1 + 0.05, 'Steelwork')
    bx(p, x0 - 0.03, x1 + 0.03, Y(s, y0 - 0.03), Y(s, y1 + 0.03), z0, z0 + 0.10, 'Steelwork')
    yc = Y(s, (y0 + y1) / 2)
    p.cylinder((0.10, yc, z1 + 0.05), (0.10, yc, z1 + 0.30), 0.42, 'Heater', n=24)          # fan bearing housing
    p.cylinder((0.10, yc, z1 + 0.30), (0.10, yc, z1 + 0.80), 0.24, 'Black', n=20)           # motor
    p.cylinder((0.10, yc, z1 + 0.80), (0.10, yc, z1 + 0.86), 0.22, 'Black', n=20)
    bx(p, SUP[1], x0, yc - 0.45, yc + 0.45, SUP[2] + 0.05, SUP[3] - 0.05, 'Clad')            # supply connection
    bx(p, x1, RET_X - RET_R + 0.05, yc - 0.35, yc + 0.35, RET_Z - 0.25, RET_Z + 0.20, 'Clad')    # return connection
    for yy in (y0 + 0.6, y1 - 0.6):                                                           # access panels
        bx(p, x0 - 0.008, x0, Y(s, yy - 0.40), Y(s, yy + 0.40), z0 + 0.25, z1 - 0.20, 'Seam')


def heater_detail(p, s):
    """Burner on the heater's near face, gas riser from the main, duct supports (part of the Roof)."""
    x0, x1, y0, y1, z0, z1 = HEAT
    bx_ = Y(s, y0)
    p.cylinder((0.40, bx_, z0 + 0.70), (0.40, Y(s, y0 - 0.45), z0 + 0.70), 0.20, 'Burner', n=16)   # burner
    bx(p, 0.18, 0.62, Y(s, y0 - 0.45), Y(s, y0 - 0.70), z0 + 0.48, z0 + 0.92, 'Burner')          # blower
    yr = Y(s, y0 - 0.60)
    pts = [(GAS_X, Y(s, 1.2), GAS_Z), (GAS_X, Y(s, 1.2), ROOF + 0.85), (0.40, Y(s, 1.2), ROOF + 0.85),
           (0.40, yr, z0 + 0.92)]
    for a, b in zip(pts, pts[1:]):
        p.cylinder(a, b, 0.032, 'Gas', n=8)
    for a in pts[1:-1]:
        p.sphere(a, 0.034, 'Gas', u=8, v=6)
    p.cylinder((GAS_X - 0.06, Y(s, 1.2), GAS_Z + 0.40), (GAS_X + 0.06, Y(s, 1.2), GAS_Z + 0.40), 0.05, 'Burner',
               n=10)                                                                          # shut-off valve
    for u in (1.0, 5.0):                                                                     # duct supports
        bx(p, SUP[0] - 0.05, SUP[1] + 0.05, Y(s, u - 0.04), Y(s, u + 0.04), ROOF, SUP[2], 'Steelwork')
        bx(p, RET_X - 0.22, RET_X + 0.22, Y(s, u - 0.04), Y(s, u + 0.04), ROOF, RET_Z - RET_R + 0.02, 'Steelwork')


def gas_brackets(p, s, us):
    """Brackets holding the gas main to the +X wall."""
    for u in us:
        bx(p, OW, GAS_X + 0.03, Y(s, u - 0.02), Y(s, u + 0.02), GAS_Z - 0.07, GAS_Z - 0.04, 'Steelwork')


def door(p, s):
    """Insulated access door in the -X wall, with frame, hinges, lever latch and a temperature panel."""
    y0, y1, h = DOOR
    x = -OW
    bx(p, x - 0.05, x, Y(s, y0 - 0.06), Y(s, y0), 0.0, h + 0.06, 'Steelwork')
    bx(p, x - 0.05, x, Y(s, y1), Y(s, y1 + 0.06), 0.0, h + 0.06, 'Steelwork')
    bx(p, x - 0.05, x, Y(s, y0 - 0.06), Y(s, y1 + 0.06), h, h + 0.06, 'Steelwork')
    bx(p, x - 0.09, x - 0.005, Y(s, y0 + 0.005), Y(s, y1 - 0.005), 0.01, h - 0.005, 'Door')     # leaf
    for z in (0.35, h - 0.35):                                                                 # hinges
        p.cylinder((x - 0.10, Y(s, y0 + 0.02), z - 0.08), (x - 0.10, Y(s, y0 + 0.02), z + 0.08), 0.025, 'Steelwork',
                   n=8)
    yl = Y(s, y1 - 0.12)
    bx(p, x - 0.13, x - 0.09, yl - 0.03, yl + 0.03, 0.95, 1.20, 'Black')                       # latch
    bx(p, x - 0.16, x - 0.13, yl - 0.18, yl + 0.02, 1.05, 1.09, 'Black')                      # lever
    bx(p, x - 0.22, x, Y(s, y1 + 0.35), Y(s, y1 + 0.85), 1.25, 1.85, 'Heater')                # temperature panel
    bx(p, x - 0.225, x - 0.22, Y(s, y1 + 0.45), Y(s, y1 + 0.75), 1.55, 1.75, 'Screen')
    p.cylinder((x - 0.10, Y(s, y1 + 0.60), 1.25), (x - 0.10, Y(s, y1 + 0.60), 0.15), 0.02, 'Steelwork', n=6)


def window(p):
    """The inspection windows' frames (reveal, sill, mullions, transom) in both walls; the lamp strips are lamps()."""
    wu0, wu1, wz0, wz1 = WIN
    for k in (-1, 1):
        x0, x1 = k * (IW - 0.02), k * (OW + 0.04)
        bx(p, x0, x1, wu0 - 0.08, wu0, wz0 - 0.08, wz1 + 0.08, 'Steelwork')            # jambs
        bx(p, x0, x1, wu1, wu1 + 0.08, wz0 - 0.08, wz1 + 0.08, 'Steelwork')
        bx(p, x0, x1, wu0, wu1, wz1, wz1 + 0.08, 'Steelwork')                           # head
        bx(p, x0, k * (OW + 0.12), wu0 - 0.08, wu1 + 0.08, wz0 - 0.08, wz0, 'Steelwork')   # sill
        for i in (1, 2, 3):                                                             # mullions
            u = wu0 + (wu1 - wu0) * i / 4
            bx(p, k * (IW + 0.04), k * (OW - 0.02), u - 0.04, u + 0.04, wz0, wz1, 'Steelwork')
        bx(p, k * (IW + 0.04), k * (OW - 0.02), wu0, wu1, (wz0 + wz1) / 2 - 0.03, (wz0 + wz1) / 2 + 0.03,
           'Steelwork')                                                                 # transom


def lamps(p):
    """The lamp strips under the ceiling inside each wall of the window module (part of the Roof)."""
    wu0, wu1 = WIN[0], WIN[1]
    for k in (-1, 1):
        xl = k * (IW - 0.30)
        bx(p, xl - 0.10, xl + 0.10, wu0, wu1, IH - 0.40, IH - 0.32, 'Steelwork')
        bx(p, xl - 0.07, xl + 0.07, wu0 + 0.05, wu1 - 0.05, IH - 0.42, IH - 0.40, 'Lamp')


def bed(p_rails, s, u0, u1):
    ya, yb = sorted((Y(s, u0), Y(s, u1)))
    SC.bed_rails(p_rails, ya, yb)


def bed_rollers(p, s, u0, u1):
    ya, yb = sorted((Y(s, u0), Y(s, u1)))
    SC.bed_rollers(p, SC.roller_ys(ya, yb))


# ---- vestibule end wall ------------------------------------------------------

def end_wall(p, s, u):
    """The vestibule's end wall at u .. u + T with the body-shaped opening, built in horizontal bands."""
    ya, yb = Y(s, u), Y(s, u + T)
    pts = OPENING
    for (w0, z0), (w1, z1) in zip(pts, pts[1:]):
        for k in (-1, 1):
            prof = [(k * w0, z0), (k * OW, z0), (k * OW, z1), (k * w1, z1)]
            p.extrude(prof, 'Y', min(ya, yb), max(ya, yb), 'Panel')
    bx(p, -OW, OW, ya, yb, pts[-1][1], ROOF, 'Panel')


def air_knife(p, s, u):
    """Air-knife frame round the opening on the inner face of the end wall."""
    y = Y(s, u - 0.06)
    half = [(w + 0.08, max(z, 0.60)) for w, z in OPENING]          # from above the roller bed
    path = [(-w, y, z) for w, z in half][::-1] + [(w, y, z) for w, z in half]
    p.sweep(path, [(-0.06, -0.06), (0.06, -0.06), (0.06, 0.06), (-0.06, 0.06)], 'Inner', side=(0, 1, 0))
    for x0 in (-1, 1):                                                 # feed boxes from the roof unit
        bx(p, x0 * 1.10, x0 * 1.40, y - 0.08, y + 0.08, 2.40, IH, 'Inner')


def vestibule_roof(p, s):
    """Air-seal fan unit, exhaust stack and the roof ducts' end caps on the vestibule roof (part of its Roof)."""
    u0, u1 = 0.5, 2.2
    bx(p, -1.30, 0.50, Y(s, u0), Y(s, u1), ROOF + 0.05, ROOF + 1.10, 'Heater')
    bx(p, -1.33, 0.53, Y(s, u0 - 0.03), Y(s, u1 + 0.03), ROOF + 1.10, ROOF + 1.15, 'Steelwork')
    yc = Y(s, (u0 + u1) / 2)
    p.cylinder((0.50, yc, ROOF + 0.60), (0.80, yc, ROOF + 0.60), 0.20, 'Black', n=16)           # fan motor
    p.cylinder((-0.40, yc, ROOF + 1.15), (-0.40, yc, ROOF + 1.45), 0.30, 'Clad', n=18)          # intake hood
    p.lathe([(ROOF + 1.45, 0.0), (ROOF + 1.45, 0.40), (ROOF + 1.53, 0.30), (ROOF + 1.58, 0.0)], 18, 'Clad',
            center=(-0.40, yc, 0), axis='Z', cap0=False, cap1=False)
    ys, sx = Y(s, 2.45), 0.80
    p.lathe([(ROOF, 0.26), (ROOF + 3.20, 0.26)], 20, 'Clad', center=(sx, ys, 0), axis='Z', cap0=False)  # stack
    p.lathe([(ROOF + 3.30, 0.0), (ROOF + 3.30, 0.40), (ROOF + 3.38, 0.30), (ROOF + 3.44, 0.0)], 20, 'Clad',
            center=(sx, ys, 0), axis='Z', cap0=False, cap1=False)
    for dx, dy in ((0.2, 0.0), (-0.2, 0.0), (0.0, 0.2), (0.0, -0.2)):
        p.box((sx + dx, ys + dy, ROOF + 3.25), (0.025, 0.025, 0.12), 'Clad')
    p.cylinder((RET_X, Y(s, VL - T), RET_Z), (RET_X, Y(s, VL - T - 0.03), RET_Z), RET_R + 0.015, 'Clad', n=20)   # duct end caps
    bx(p, SUP[0], SUP[1], Y(s, VL - T - 0.03), Y(s, VL - T), SUP[2] - 0.015, SUP[3] + 0.015, 'Clad')


def gas_drop(p, s):
    """The gas main's elbow down the vestibule's +X wall to the floor."""
    p.cylinder((GAS_X, Y(s, VL - T - 0.08), GAS_Z), (GAS_X, Y(s, VL - T - 0.08), 0.0), 0.05, 'Gas', n=10, cap=False)
    p.sphere((GAS_X, Y(s, VL - T - 0.08), GAS_Z), 0.05, 'Gas', u=10, v=6)


# =============================================================================
# pieces
# =============================================================================

def module_parts(prefix, with_door, with_window=False):
    s = 1
    parts = [
        mk(f'{prefix}_Shell', lambda p: shell(p, s, 0, SEG, window=with_window), 0.0, 0.35),
        mk(f'{prefix}_Bed', lambda p: bed(p, s, 0, SEG), 0.0, 0.6),
        mk(f'{prefix}_Rollers', lambda p: bed_rollers(p, s, 0, SEG), 0.0, 0.8, (1.0, None)),
        mk(f'{prefix}_BedFrame', lambda p: SC.bed_frame(p, (1.5, 4.5), (1.5, 4.5)), 0.003, 0.4, (1.0, None)),
        mk(f'{prefix}_Seams', lambda p: seams(p, s, [0.5 + i for i in range(6)]), 0.0, 0.4, (None, None)),
        mk(f'{prefix}_Steel', lambda p: steel(p, s, (0.02,)), 0.004, 0.5),
        mk(f'{prefix}_GasBrackets', lambda p: gas_brackets(p, s, (1.5, 4.5)), 0.003, 0.9, (1.0, None)),
        mk(f'{prefix}_Nozzles', lambda p: nozzles(p, s, [0.5 + i for i in range(6)]), 0.0, 0.15, (None, None)),
    ]
    if with_door:
        parts.append(mk(f'{prefix}_Door', lambda p: door(p, s), 0.003, 0.8, (1.0, None)))
    if with_window:
        parts.append(mk(f'{prefix}_Window', window, 0.003, 0.6))
    top = [
        mk(f'{prefix}_Roof', lambda p: roof(p, s, 0, SEG), 0.0, 0.35),
        mk(f'{prefix}_Heater', lambda p: heater(p, s), 0.004, 0.45),
        mk(f'{prefix}_HeaterDetail', lambda p: heater_detail(p, s), 0.003, 0.9, (1.0, None)),
        mk(f'{prefix}_Grilles', lambda p: grilles(p, s, [0.5 + i for i in range(6)]), 0.0, 0.15, (None, None)),
    ]
    if with_window:
        top.append(mk(f'{prefix}_Lamps', lamps, 0.003, 0.6))
    for ob in parts + top:
        K.cull_open_ends(ob, 'y', 0.0, SEG)
    return {None: parts, 'Roof': top}


def build_module(name, prefix, with_door, with_window=False):
    LODS.clear()
    nodes = module_parts(prefix, with_door, with_window)
    return KM.Piece(name, 'segment', nodes, levels=3, lod=dict(LODS),
                    ghosts=[('Oven_Module_6m', (0, SEG, 0)), ('Oven_Module_6m', (0, -SEG, 0))],
                    sockets={'SkidSocket': (0, SEG / 2, TOP), 'Path_1': (0, SEG / 2, TOP)})


def build_vestibule(name, s, prefix, socket):
    LODS.clear()
    parts = [
        mk(f'{prefix}_Shell', lambda p: (shell(p, s, 0, VL - T), end_wall(p, s, VL - T), gas_drop(p, s)), 0.0, 0.35),
        mk(f'{prefix}_Bed', lambda p: bed(p, s, 0, VL), 0.0, 0.6),
        mk(f'{prefix}_Rollers', lambda p: bed_rollers(p, s, 0, VL), 0.0, 0.8, (1.0, None)),
        mk(f'{prefix}_BedFrame', lambda p: SC.bed_frame(p, (Y(s, 1.5),), (Y(s, 1.5),)), 0.003, 0.4, (1.0, None)),
        mk(f'{prefix}_Seams', lambda p: seams(p, s, (0.5, 1.5, 2.5)), 0.0, 0.4, (None, None)),
        mk(f'{prefix}_Steel', lambda p: steel(p, s, (VL - 0.20,) if s < 0 else (0.02, VL - 0.20)), 0.004, 0.5),
        mk(f'{prefix}_Knife', lambda p: air_knife(p, s, VL - T), 0.0, 0.4, (1.0, None)),
    ]
    top = [
        mk(f'{prefix}_Roof', lambda p: roof(p, s, 0, VL - T), 0.0, 0.35),
        mk(f'{prefix}_RoofPlant', lambda p: vestibule_roof(p, s), 0.004, 0.5),
    ]
    for ob in parts + top:
        K.cull_open_ends(ob, 'y', 0.0, 0.0)
    return KM.Piece(name, 'cap', {None: parts, 'Roof': top}, levels=3, lod=dict(LODS), sockets={socket: (0, Y(s, VL), TOP)},
                    ghosts=[('Oven_Module_6m', (0, 0, 0) if s < 0 else (0, -SEG, 0))])


# ---- turning chamber ---------------------------------------------------------

def turn_walls(p):
    """The turn's walls (panel + inner lining, base channel, coping), open on the -Y side (x within +-IW, where the
    incoming module joins) and on the +X side (y within TC +- IW, where the run leaves), and its floor sheet."""
    c, ci, w = TC, TCI, 2 * TC
    # closed back wall (+Y) and side wall (-X): panel, then the 10 mm inner lining
    bx(p, -c, c, w - T + 0.01, w, 0.0, ROOF, 'Panel')
    bx(p, -ci, ci, w - T, w - T + 0.01, 0.02, IH, 'Inner')
    bx(p, -c, -ci - 0.01, 0.0, w, 0.0, ROOF, 'Panel')
    bx(p, -ci - 0.01, -ci, T, w - T, 0.02, IH, 'Inner')
    # entry wall (-Y) on both sides of the opening
    for x0, x1 in ((-c, -IW), (IW, c)):
        bx(p, x0, x1, 0.0, T - 0.01, 0.0, ROOF, 'Panel')
        bx(p, max(x0, -ci), min(x1, ci), T - 0.01, T, 0.02, IH, 'Inner')
    # exit wall (+X) on both sides of the opening
    for y0, y1 in ((0.0, c - IW), (c + IW, w)):
        bx(p, ci + 0.01, c, y0, y1, 0.0, ROOF, 'Panel')
        bx(p, ci, ci + 0.01, max(y0, T), min(y1, w - T), 0.02, IH, 'Inner')
    # base channel and coping on the outer faces
    strips = [('y', w, -c, c, 1), ('x', -c, 0.0, w, -1),
              ('y', 0.0, -c, -OW, -1), ('y', 0.0, OW, c, -1),
              ('x', c, 0.0, c - OW, 1), ('x', c, c + OW, w, 1)]
    for axis, k, a0, a1, s in strips:
        for z0, z1, d0, d1 in ((0.0, 0.15, 0.0, 0.04), (ROOF - 0.08, ROOF + 0.04, -0.02, 0.05)):
            if axis == 'y':
                bx(p, a0, a1, k + s * d0, k + s * d1, z0, z1, 'Seam')
            else:
                bx(p, k + s * d0, k + s * d1, a0, a1, z0, z1, 'Seam')
    bx(p, -ci, ci, T, w - T, 0.008, 0.02, 'Inner')                                   # floor sheet


def turn_seams(p):
    """Panel joints on the closed outer walls."""
    for i in range(6):
        u = 0.55 + i * 1.02
        bx(p, -TC + u - 0.03, -TC + u + 0.03, 2 * TC, 2 * TC + 0.012, 0.15, ROOF - 0.12, 'Seam')   # back
        bx(p, -TC - 0.012, -TC, u - 0.03, u + 0.03, 0.15, ROOF - 0.12, 'Seam')                     # side


def turn_steel(p):
    """Columns at the four outer corners and the roof beams over the entry and back walls."""
    c, w = TC, 2 * TC
    for x, y in ((-c, 0.0), (c, 0.0), (-c, w), (c, w)):
        sx, sy = (1 if x > 0 else -1), (1 if y > 0 else -1)
        bx(p, x + sx * 0.04, x + sx * 0.24, y + sy * 0.04, y + sy * 0.24, 0.0, ROOF + 0.25, 'Steelwork')
        bx(p, x - sx * 0.02, x + sx * 0.30, y - sy * 0.02, y + sy * 0.30, 0.0, 0.015, 'DarkSteel')
    for y in (0.02, w - 0.22):
        bx(p, -c - 0.24, c + 0.24, y, y + 0.20, ROOF + 0.04, ROOF + 0.25, 'Steelwork')


def turn_roof(p):
    """The turn's roof: roof panel, ceiling lining, the incoming module's supply and return ducts carried on over it
    to the heater box, with end caps."""
    c, w = TC, 2 * TC
    bx(p, -c, c, 0.0, w, IH, ROOF, 'Panel')
    bx(p, -TCI, TCI, T, w - T, IH - 0.01, IH, 'Inner')
    y1 = 4.60
    bx(p, SUP[0], SUP[1], 0.0, y1, SUP[2], SUP[3], 'Clad')                           # supply duct
    bx(p, SUP[0], SUP[1], y1, y1 + 0.03, SUP[2] - 0.015, SUP[3] + 0.015, 'Clad')
    p.cylinder((RET_X, 0.0, RET_Z), (RET_X, y1, RET_Z), RET_R, 'Clad', n=20, cap=False)   # return duct
    p.cylinder((RET_X, y1, RET_Z), (RET_X, y1 + 0.03, RET_Z), RET_R + 0.015, 'Clad', n=20)
    for u in (1.0, 4.3):                                                             # duct supports
        bx(p, SUP[0] - 0.05, SUP[1] + 0.05, u - 0.04, u + 0.04, ROOF, SUP[2], 'Steelwork')
        bx(p, RET_X - 0.22, RET_X + 0.22, u - 0.04, u + 0.04, ROOF, RET_Z - RET_R + 0.02, 'Steelwork')


def build_turn():
    LODS.clear()
    at = Matrix.Translation((0, TC, 0))

    def moved(fn):
        def f(p):
            fn(p)
            p.transform_verts(list(p.bm.verts), at)
        return f

    parts = [
        mk('OT_Shell', turn_walls, 0.0, 0.35),
        mk('OT_Seams', turn_seams, 0.0, 0.4, (None, None)),
        mk('OT_Steel', turn_steel, 0.004, 0.5),
        mk('OT_TTBase', moved(SC.tt_base), 0.003, 0.5, (0.45, 0.2)),
        mk('OT_TTRail', moved(SC.tt_rail), 0.0, 0.35, (0.5, 0.25)),
        mk('OT_TTRing', moved(lambda p: SC.tt_floor_ring(p, r=TCI - 0.12)), 0.0, 0.2, (0.5, 0.25)),
    ]
    table = [
        mk('OT_TTFrame', moved(lambda p: SC.tt_table_frame(p, TT_HALF)), 0.002, 0.5, (0.4, 0.15)),
        mk('OT_TTRollers', moved(lambda p: SC.tt_table_rollers(p, TT_HALF)), 0.0, 0.8, (0.35, None)),
        mk('OT_TTDrive', moved(SC.tt_table_drive), 0.003, 0.6, (0.4, None)),
    ]
    top = [
        mk('OT_Roof', turn_roof, 0.0, 0.35),
        mk('OT_Heater', lambda p: heater(p, 1), 0.004, 0.45, (0.6, 0.3)),
    ]
    return KM.Piece('Oven_Turn', 'fixed', {None: parts, 'Table': table, 'Roof': top}, levels=3, lod=dict(LODS),
                    pivots={'Table': (0, TC, 0)}, parents={'Place_Occupant_Stand_0': 'Table'},
                    sockets={'Path_1': (0, TC, TOP), 'Place_Occupant_Stand_0': (0, TC, TOP)},
                    ghosts=[('Oven_Module_6m', (0, -SEG, 0))])


def build_kit():
    build_materials()
    return [build_module('Oven_Module_6m', 'OM', False), build_module('Oven_Module_6m_Door', 'OD', True),
            build_module('Oven_Module_6m_Window', 'OW', False, True),
            build_vestibule('Oven_Entry', -1, 'OE', 'Way_In'), build_vestibule('Oven_Exit', 1, 'OX', 'Way_Out'),
            build_turn()]


# =============================================================================
# previews
# =============================================================================

def preview_renders(pieces, quick):
    scene = bpy.context.scene
    pcs = {pc.name: pc for pc in pieces}
    KM.hide_kit(pieces)
    KM.studio(scene, k=3.0, floor=180)
    skid, bed_ob = PS.load_skid(), PS.load_bed()
    primer = PS.load_body('Primer')
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'curingoven_{n}.png')        # noqa: E731
    T_ = Matrix.Translation
    n_mod = 5
    end = n_mod * SEG

    def run(coll, level=0):
        KM.place(pcs['Oven_Entry'], Matrix.Identity(4), coll, level)
        for k in range(n_mod):
            name = 'Oven_Module_6m_Window' if k == 2 else 'Oven_Module_6m_Door' if k % 2 else 'Oven_Module_6m'
            KM.place(pcs[name], T_((0, k * SEG, 0)), coll, level)
        KM.place(pcs['Oven_Exit'], T_((0, end, 0)), coll, level)
        if bed_ob:
            for y0 in (-VL - 6.0, -VL - 12.0, end + VL, end + VL + 6.0):
                PS.put(coll, bed_ob, T_((0, y0, 0)))
        for y in (-VL - 9.0, -VL - 2.4, 6.0, 15.0, 24.0, end + VL + 4.0):
            PS.carried_body(coll, skid, primer, T_((0, y, TOP)))
    coll = K.collection('PreviewRun')
    run(coll)
    KM.scale_figure(coll, (-2.6, 9.6, 0.0), -0.4)
    KM.scale_figure(coll, (2.4, -VL - 1.5, 0.0), 2.6)
    hero = ((16.0, -17.0, 12.0), (0.0, 6.0, 1.5), 30)
    KM.render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Entry', (4.5, -VL - 10.0, 2.6), (0.0, -VL, 1.4), 30), out('entry'), res,
              spp)
    KM.render(scene, KM.camera(scene, 'Cam_Door', (-9.0, 4.0, 3.0), (-1.9, 10.5, 1.6), 30), out('door'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Window', (-11.0, 9.0, 3.2), (0.0, 15.0, 1.5), 30), out('window'), res,
              spp)
    KM.render(scene, KM.camera(scene, 'Cam_Roof', (7.0, 1.0, 9.5), (0.0, 8.0, 4.8), 30), out('roof'), res, spp)
    inside = K.collection('PreviewInside')
    for y in (4.0, 10.0, 16.0, 22.0):
        PS.interior_light(inside, (0.0, y, IH - 0.40), power=900, size=1.5)
    KM.render(scene, KM.camera(scene, 'Cam_Inside', (1.25, 0.6, 2.9), (0.0, 12.0, 1.0), 20), out('inside'), res, spp)
    inside.hide_render = True
    coll.hide_render = True
    for lvl in (1, 2):
        cl = K.collection(f'PreviewRun_LOD{lvl}')
        run(cl, lvl)
        KM.render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 625), spp)
        cl.hide_render = True
    preview_turn(scene, pcs, skid, primer, out, res, spp)


def preview_turn(scene, pcs, skid, primer, out, res, spp):
    """A U-turn of two Oven_Turn pieces between an outgoing and a return module, the first deck turned half-way
    with a body on it; closed and with the roofs off."""
    T_, Rz = Matrix.Translation, (lambda a: Matrix.Rotation(a, 4, 'Z'))
    coll = K.collection('PreviewTurn')
    KM.place(pcs['Oven_Module_6m'], T_((0, -SEG, 0)), coll)
    KM.place(pcs['Oven_Turn'], Matrix.Identity(4), coll, node_pose={'Table': Rz(pi / 4)})   # about its pivot
    KM.place(pcs['Oven_Turn'], T_((TC, TC, 0)) @ Rz(-pi / 2), coll)
    KM.place(pcs['Oven_Module_6m_Window'], T_((2 * TC, 0, 0)) @ Rz(pi), coll)
    PS.carried_body(coll, skid, primer, T_((0, TC, TOP)) @ Rz(pi / 4))
    PS.carried_body(coll, skid, primer, T_((2 * TC, -3.0, TOP)) @ Rz(pi))
    view = ((-9.0, -13.0, 15.0), (TC, 1.5, 1.0), 30)
    KM.render(scene, KM.camera(scene, 'Cam_Turn', *view), out('turn'), res, spp)
    for o in coll.objects:
        if o.name.startswith('Roof'):
            o.hide_render = True
    KM.render(scene, KM.camera(scene, 'Cam_TurnOpen', *view), out('turn_open'), res, spp)
    coll.hide_render = True


def look(pieces, quick):
    """No bake: the kit side by side with its source materials, closed and with every Roof switched off (the open-roof
    view), then the triangles per LOD (nothing is written under Assets)."""
    scene = bpy.context.scene
    KM.studio(scene, k=3.0, floor=120)
    for i, pc in enumerate(pieces):
        for o in pc.parts:
            o.location.x += i * 6.0
    spp = 24 if quick else 96
    KM.render(scene, KM.camera(scene, 'Cam_Look', (22.0, -17.0, 13.0), (12.0, 3.0, 2.0), 30),
              os.path.join(PREVIEW_DIR, 'curingoven_look.png'), (1600, 900), spp)
    for pc in pieces:
        for o in pc.nodes.get('Roof', ()):
            o.hide_render = True
    KM.render(scene, KM.camera(scene, 'Cam_LookOpen', (18.0, -12.0, 20.0), (12.0, 3.0, 0.5), 30),
              os.path.join(PREVIEW_DIR, 'curingoven_look_open.png'), (1600, 900), spp)
    for pc in pieces:
        for o in pc.parts:
            o.hide_render = False
        KM.build_lods(pc)
        print(f'[{PREFIX}] {pc.name}: nodes {[n or pc.name for n in pc.meshes]}')
    KM.report(pieces)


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
    pieces = build_kit()
    if args.look:
        look(pieces, args.quick)
        print(f'[{PREFIX}] look done in {time.time() - t0:.1f}s')
        return
    os.makedirs(OUT_DIR, exist_ok=True)
    KM.bake_kit(pieces, OUT_DIR, PREFIX, args.bake, args.save, weights=WEIGHTS, ao_distance=0.5)
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        KM.rig(pc)
    KM.export_kit(pieces, OUT_DIR)
    blend = os.path.join(BUILD_DIR, f'{PREFIX}.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    if not args.no_render:
        preview_renders(pieces, args.quick)
        bpy.ops.wm.save_as_mainfile(filepath=blend)
    print(f'[{PREFIX}] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
