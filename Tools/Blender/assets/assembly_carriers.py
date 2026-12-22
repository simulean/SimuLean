"""
SimuLean kit: what car bodies ride on in final (trim) assembly and the operators' handling aid -- a
height-adjustable skillet (the raised platform the body sits on and the operators stand on, the skillets
end to end forming a continuous moving floor), an overhead-conveyor scissor hanger with its monorail, and a
floor-mounted lift-assist manipulator for seats.  One FBX per piece, one shared texture set
AssemblyCarriers_*.png and material AssemblyCarriers.mat.  Generic design, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/assembly_carriers.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look]

Outputs  Assets/SimuLean.Unity/Art/Models/AssemblyCarriers/<Piece>.fbx (+ AssemblyCarriers_*.png)
         Tools/Blender/build/AssemblyCarriers.blend, Tools/Blender/previews/carriers_*.png

Frame (kit rules, simulean_modular): authored +X = Unity +X, authored +Y = Unity +Z, authored +Z = Unity +Y.
Metres.  The carriers are the vehicle frame of the CarBody they carry: the body's nose = the carrier's local +Z
(Unity), its right-hand side = +X.  Positions below are Unity (x, y, z).  Every named node is a bare Transform;
meshes hang under it as <Node>_LOD0/1/2 at identity.

The carriers are made for ItemCarrier (a carrier mounted as a child of the body's visual): a standing carrier
is put with its top at the body's bottom, centred under it, so the Skillet's highest point is its pads; a
hanging carrier is put with its HangSocket at the top-centre of the body's bounds.  Both also carry a
BodySocket: where a CarBody root goes so its sills (0.19 m above its pivot) rest on the pads.

Skillet         6.00 L x 3.20 W x 0.46 H.  Steel frame on two wear runners, a softwood plank deck (top 0.20 m:
                the floor the operators stand on) with hazard-striped ends (where skillets meet), yellow side
                edges and hazard side fascias; in its middle a 1.52 x 1.90 m opening (hazard border) with a
                scissor lifting table whose four outrigger arms carry rubber pads at the body's jacking points
                (+-0.72, z +-0.75): the pads (top 0.46 m) are the highest point.  The deck stays 0.26 m below
                the pads and the lift table inside the wheelhouse tubs' footprint, so the body's tubs clear it.
                Pivot = the runners' underside at the centre.  BodySocket (0, 0.27, 0).
OverheadHanger  scissor hanger of an electric overhead monorail, 2.62 W x 2.52 L x 4.65 H (galvanised scissor,
                safety-yellow frames): two trolleys (front one driven, current collector on +X) running on the
                rail's lower flange, a load bar, a scissor section (belt hoist on the upper frame), a top frame
                over the roof and two U-frames (front / rear) whose posts pass outside the body (x +-1.25,
                clear of the mirrors at +-1.10) and whose arms turn in under the sills to rubber pads at the
                jacking points (+-0.72, z +-0.75).  Pivot = the pads' top plane (= the sill underside).
                HangSocket (0, 1.44, 0): the body's roof centre (CarBody: roof 1.63, sills 0.19 above its
                pivot).  BodySocket (0, -0.19, 0).  The trolley wheels' tread is 4.37 m above the pivot, so
                the trolleys ride in a HangerRail_6m standing on the floor when the sills are at 1.85 m
                (body pivot 1.66 m) -- the underbody working height: an operator stands under the body.
HangerRail_6m   tiling SEGMENT along local +Z over [0, 6]: the monorail I-beam (top 6.50 m, lower flange tread
                6.22 m, 0.18 m flanges), a bus-bar duct on +X on brackets, and two hanger brackets (z 1.5 /
                4.5) of rods and a roof-steel stub up to 7.85 m.  Pivot on the floor under the rail.  Repeat it
                end to end (ModularKit.Strip, period 6).
LiftAssist      floor-standing articulated lift-assist manipulator for seats, ~3.0 m reach: base plate and
                column (graphite), a two-link arm (yellow) with a hose, a vertical telescopic lift tube and a
                seat gripper (C-frame open towards -X with two tines under the seat rails, operator handlebar
                with control box behind it).  Pivot on the floor at the column axis; 0.9 x 0.9 m base, 2.80 m
                high.  At rest the arm reaches straight along +Z.  Positions are the rest pose, in the root:
    Arm         (0, 2.45, 0): link 1 (1.60 m), yaw about local Y
      '- Forearm  (0, 2.45, 1.60): link 2 and the lift tube, yaw about local Y (fold the arm with it)
           '- Gripper  (0, 2.15, 3.00): the gripper, yaw about local Y
                '- LoadSocket (0, 0.95, 3.00): a FrontSeat (JisSeats) root here, identity local pose: its rails
                               sit on the tines, the seat facing the gripper's +Z
"""

import os
import sys
import argparse
import time
from math import pi, atan2, acos, cos, sin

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
from simulean_kit import Part, NB, finish   # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('AssemblyCarriers')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'AssemblyCarriers'

# CarBody (car_body.py): sills 0.19 above its pivot, roof 1.63, jacking points x +-0.72 / along +-0.75
SILL = 0.19
ROOF = 1.63
JACK_X, JACK_Y = 0.72, 0.75

# skillet
SK_L, SK_W = 6.0, 3.2
DECK_Z = 0.20
PAD_TOP = 0.46
OPEN_X, OPEN_Y = 0.76, 0.95                 # deck opening of the lift table (half sizes)

# hanger / rail
HANG = ROOF - SILL                          # HangSocket above the pad plane (1.44)
TREAD = 4.37                                # trolley wheel tread above the pad plane
RAIL_TREAD = 6.22                           # the rail's lower-flange top above the floor
HANG_PAD_Z = RAIL_TREAD - TREAD             # 1.85: sill height when the hanger rides in a floor-standing rail
RAIL_BOT, RAIL_TOP, RAIL_W = 6.20, 6.50, 0.18
SEG = 6.0

# lift assist
ARM_Z = 2.45
REACH = 3.00
L1 = 1.60                                   # elbow along the arm
GRIP_Z = 2.15
LOAD_Z = 0.95

YELLOW = (0.80, 0.50, 0.02)
STEEL_BLUE = (0.045, 0.11, 0.22)

MATS = {}
WEIGHTS = {}


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def bar(p, a, b, w, h, mat):
    """Box-section bar from a to b (both in a plane containing the up axis or horizontal); w across, h normal."""
    a, b = Vector(a), Vector(b)
    d = b - a
    ln = d.length
    up = Vector((0, 0, 1)) if abs(d.normalized().z) < 0.95 else Vector((1, 0, 0))
    y = d.normalized()
    x = y.cross(up).normalized()
    z = x.cross(y)
    R = Matrix((x, y, z)).transposed()
    p.box((a + b) / 2, (w, ln, h), mat, rot=R)


# =============================================================================
# materials
# =============================================================================

def build_materials():
    MATS.clear()
    MATS.update({
        'Wood': M.wood('Wood', color=(0.46, 0.31, 0.17), grain='x', rough=0.8, dirt=1.2),
        'Frame': M.paint('Frame', (0.030, 0.032, 0.036), rough=0.45, wear=0.8),
        'Lift': M.paint('Lift', STEEL_BLUE, rough=0.42, wear=0.6),
        'Yellow': M.paint('Yellow', YELLOW, rough=0.40, wear=0.7),
        'HazardH': M.paint('HazardH', None, rough=0.5, wear=1.2,
                           color_fn=M.hazard_fn(YELLOW, width=0.06, axis=('x', 'y'))),
        'HazardS': M.paint('HazardS', None, rough=0.45, wear=1.0,
                           color_fn=M.hazard_fn(YELLOW, width=0.05, axis=('y', 'z'))),
        'HazardE': M.paint('HazardE', None, rough=0.45, wear=1.0,
                           color_fn=M.hazard_fn(YELLOW, width=0.05, axis=('x', 'z'))),
        'Steel': M.dark_steel('Steel'),
        'Zinc': M.galvanised('Zinc'),
        'Rubber': M.rubber('Rubber'),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.45),
        'Cast': M.dark_steel('Cast', color=(0.42, 0.43, 0.44), rough=0.5, metal=0.85),
        'Graphite': M.paint('Graphite', (0.07, 0.075, 0.08), rough=0.42, wear=0.6),
        'Belt': M.rubber('Belt', color=(0.03, 0.03, 0.032)),
        'Panel': M.paint('Panel', (0.50, 0.51, 0.52), rough=0.4, wear=0.3),
        'Button': M.plastic('Button', color=(0.02, 0.30, 0.04), rough=0.35),
        'EStop': M.plastic('EStop', color=(0.55, 0.02, 0.015), rough=0.3),
    })
    NB.default_period = {'y': SEG}          # the rail tiles along y: its noise must repeat every 6 m
    MATS.update({
        'RailSteel': M.dark_steel('RailSteel', color=(0.10, 0.10, 0.105), rough=0.4, metal=0.85),
        'RailPaint': M.paint('RailPaint', (0.30, 0.31, 0.32), rough=0.45, wear=0.4),
        'BusBar': M.paint('BusBar', (0.20, 0.21, 0.22), rough=0.45, wear=0.2, dirt=0.4, edge=0.002),
        'RailZinc': M.galvanised('RailZinc'),
    })
    NB.default_period = {}


def mk(name, fn, bevel=0.003, seg=1, weight=1.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    WEIGHTS[ob.name] = weight
    return ob


# =============================================================================
# Skillet
# =============================================================================

def build_skillet():
    L2, W2 = SK_L / 2, SK_W / 2
    fz0, fz1 = 0.04, 0.16                      # frame members
    ex = W2 - 0.12                             # inner face of the side members

    def frame(p):
        for s in (-1, 1):                                                         # wear runners
            bx(p, s * 0.95 - 0.05, s * 0.95 + 0.05, -L2 + 0.04, L2 - 0.04, 0.0, fz0, 'Steel')
        for s in (-1, 1):                                                         # side members
            bx(p, s * ex, s * (W2 - 0.02), -L2, L2, fz0 - 0.01, fz1, 'Frame')
        for s in (-1, 1):                                                         # end members
            bx(p, -ex, ex, s * (L2 - 0.12), s * (L2 - 0.02), fz0 - 0.01, fz1, 'Frame')
        for y in (-2.25, -1.55, 1.55, 2.25):                                      # cross members
            bx(p, -ex, ex, y - 0.04, y + 0.04, fz0, fz1, 'Frame')
        for s in (-1, 1):                                                         # opening trimmers
            bx(p, -ex, ex, s * OPEN_Y, s * (OPEN_Y + 0.08), fz0, fz1, 'Frame')
            bx(p, s * OPEN_X, s * (OPEN_X + 0.08), -OPEN_Y, OPEN_Y, fz0, fz1, 'Frame')
            bx(p, s * (OPEN_X + 0.08), s * ex, -0.04, 0.04, fz0, fz1, 'Frame')
        for x in (-1.15, -0.40, 0.40, 1.15):                                      # stringers under the planks
            for s in (-1, 1):
                if abs(x) < OPEN_X + 0.1:
                    y0, y1 = s * (OPEN_Y + 0.08), s * (L2 - 0.12)
                else:
                    y0, y1 = 0.0 if s > 0 else -L2 + 0.12, L2 - 0.12 if s > 0 else 0.0
                bx(p, x - 0.03, x + 0.03, y0, y1, fz1 - 0.06, fz1, 'Frame')
        bx(p, -OPEN_X, OPEN_X, -OPEN_Y, OPEN_Y, 0.03, 0.04, 'Steel')                 # pit floor of the table
        for s in (-1, 1):                                                         # tow / buffer blocks
            bx(p, -0.25, 0.25, s * (L2 - 0.02), s * (L2 - 0.005), 0.05, 0.14, 'Rubber')

    def deck(p):
        y0, y1 = -L2 + 0.12, L2 - 0.12
        n = 38
        pitch = (y1 - y0) / n
        for i in range(n):
            a, b = y0 + i * pitch + 0.003, y0 + (i + 1) * pitch - 0.003
            if b > -OPEN_Y - 0.06 and a < OPEN_Y + 0.06:
                for s in (-1, 1):
                    bx(p, s * (OPEN_X + 0.06), s * ex, a, b, fz1, DECK_Z, 'Wood')
            else:
                bx(p, -ex, ex, a, b, fz1, DECK_Z, 'Wood')

    def edges(p):
        ez = DECK_Z + 0.003
        for s in (-1, 1):
            bx(p, -W2, W2, s * (L2 - 0.12), s * L2, fz1, ez, 'HazardH')               # end edge plates
            bx(p, s * ex, s * W2, -L2 + 0.12, L2 - 0.12, fz1, ez, 'Yellow')            # side edge plates
            bx(p, s * (W2 - 0.02), s * W2, -L2 + 0.12, L2 - 0.12, 0.03, fz1, 'HazardS')  # side fascia
            bx(p, -W2 + 0.02, W2 - 0.02, s * (L2 - 0.02), s * (L2 - 0.0), 0.03, fz1, 'HazardE')  # end fascia
        for s in (-1, 1):                                                         # opening border
            bx(p, -OPEN_X - 0.06, OPEN_X + 0.06, s * OPEN_Y, s * (OPEN_Y + 0.06), fz1, ez, 'HazardH')
            bx(p, s * OPEN_X, s * (OPEN_X + 0.06), -OPEN_Y, OPEN_Y, fz1, ez, 'HazardH')

    def table(p):
        tz0, tz1 = 0.34, 0.42                                                     # table frame
        for s in (-1, 1):                                                         # base frame in the pit
            bx(p, s * 0.50, s * 0.58, -0.74, 0.74, 0.04, 0.09, 'Lift')
        for s in (-1, 1):
            bx(p, -0.58, 0.58, s * 0.70, s * 0.76, 0.04, 0.09, 'Lift')
        for s in (-1, 1):                                                         # scissor pairs
            x = s * 0.45
            for k in (-1, 1):
                bar(p, (x + k * 0.03, -0.68, 0.10), (x + k * 0.03, 0.68, 0.33), 0.03, 0.06, 'Lift')
                bar(p, (x - k * 0.03, 0.68, 0.10), (x - k * 0.03, -0.68, 0.33), 0.03, 0.06, 'Lift')
        p.cylinder((-0.52, 0, 0.215), (0.52, 0, 0.215), 0.022, 'Zinc', n=10)        # centre pin shaft
        for y in (-0.68, 0.68):
            p.cylinder((-0.52, y, 0.10), (0.52, y, 0.10), 0.02, 'Zinc', n=8)
            p.cylinder((-0.52, y, 0.33), (0.52, y, 0.33), 0.02, 'Zinc', n=8)
        p.cylinder((0, -0.55, 0.08), (0, 0.20, 0.30), 0.045, 'Cast', n=12)           # lift cylinder
        p.cylinder((0, 0.20, 0.30), (0, 0.42, 0.335), 0.02, 'Zinc', n=8)
        for s in (-1, 1):                                                         # table frame
            bx(p, s * 0.50, s * 0.60, -0.82, 0.82, tz0, tz1, 'Lift')
            bx(p, -0.50, 0.50, s * 0.74, s * 0.82, tz0, tz1, 'Lift')
        bx(p, -0.50, 0.50, -0.05, 0.05, tz0 + 0.02, tz1, 'Lift')
        for sx in (-1, 1):                                                        # outrigger arms to the pads
            for sy in (-1, 1):
                x, y = sx * JACK_X, sy * JACK_Y
                bx(p, sx * 0.60, x + sx * 0.06, y - 0.05, y + 0.05, tz0 + 0.02, tz1, 'Yellow')
                bx(p, x - 0.05, x + 0.05, y - 0.05, y + 0.05, tz1, PAD_TOP - 0.02, 'Yellow')

    def pads(p):
        for sx in (-1, 1):
            for sy in (-1, 1):
                x, y = sx * JACK_X, sy * JACK_Y
                bx(p, x - 0.06, x + 0.06, y - 0.07, y + 0.07, PAD_TOP - 0.02, PAD_TOP, 'Rubber')

    parts = [mk('SL_Frame', frame, 0.004, weight=0.35), mk('SL_Deck', deck, 0.004, weight=0.55),
             mk('SL_Edges', edges, 0.002, weight=0.9), mk('SL_Table', table, 0.003, weight=0.9),
             mk('SL_Pads', pads, 0.004, weight=0.8)]
    K.cull_faces(parts[0], lambda c, n: n[2] < -0.99 and c[2] > 0.02)         # unseen undersides of the frame
    return KM.Piece('Skillet', 'fixed', {None: parts}, levels=3,
                    lod={'SL_Frame': (0.5, 0.25), 'SL_Deck': (1.0, 0.35), 'SL_Edges': (1.0, 0.6),
                         'SL_Table': (0.4, 0.15), 'SL_Pads': (1.0, 1.0)},
                    sockets={'BodySocket': (0, 0, PAD_TOP - SILL)})


# =============================================================================
# OverheadHanger (pivot = pad plane)
# =============================================================================

POST_X = 1.25
TF_Z = HANG + 0.30                          # underside of the U-frames' cross beams (0.30 over the roof)
SC_Z0, SC_Z1 = TF_Z + 0.24, 3.75            # scissor section
WHEEL_R = 0.05


def build_hanger():
    def frames(p):
        for sy in (-1, 1):
            y = sy * JACK_Y
            bx(p, -POST_X - 0.06, POST_X + 0.06, y - 0.06, y + 0.06, TF_Z, TF_Z + 0.12, 'Yellow')   # cross beam
            for sx in (-1, 1):
                x = sx * POST_X
                bx(p, x - 0.05, x + 0.05, y - 0.06, y + 0.06, -0.16, TF_Z, 'Yellow')                # post
                bx(p, sx * (JACK_X - 0.08), x + sx * 0.05, y - 0.05, y + 0.05, -0.16, -0.04, 'Yellow')  # arm
                bar(p, (x - sx * 0.03, y, TF_Z - 0.28), (x - sx * 0.30, y, TF_Z + 0.01), 0.08, 0.05, 'Yellow')
                bar(p, (x - sx * 0.02, y, 0.06), (x - sx * 0.22, y, -0.10), 0.08, 0.05, 'Yellow')   # arm knee
                bx(p, x - 0.065, x + 0.065, y - 0.075, y + 0.075, TF_Z - 0.02, TF_Z + 0.14, 'Yellow')  # joint plate
        for sx in (-1, 1):                                                        # top frame longitudinals
            bx(p, sx * 0.40, sx * 0.50, -JACK_Y - 0.10, JACK_Y + 0.10, TF_Z + 0.12, TF_Z + 0.24, 'Yellow')
        bx(p, -0.40, 0.40, -0.04, 0.04, TF_Z + 0.14, TF_Z + 0.22, 'Yellow')
        # upper frame (scissor top) and load bar
        for sx in (-1, 1):
            bx(p, sx * 0.40, sx * 0.50, -1.05, 1.05, SC_Z1, SC_Z1 + 0.12, 'Yellow')
        for y in (-1.0, 1.0):
            bx(p, -0.50, 0.50, y - 0.05, y + 0.05, SC_Z1, SC_Z1 + 0.12, 'Yellow')
        bx(p, -0.07, 0.07, -1.25, 1.25, SC_Z1 + 0.12, SC_Z1 + 0.24, 'Yellow')
        for sy in (-1, 1):                                                        # load bar end caps
            bx(p, -0.075, 0.075, sy * 1.25, sy * 1.26, SC_Z1 + 0.115, SC_Z1 + 0.245, 'Yellow')

    def scissor(p):
        for sx in (-1, 1):
            for k, x in enumerate((sx * 0.36, sx * 0.54)):
                a, b = (x, -0.80, SC_Z0 + 0.05), (x, 0.80, SC_Z1 - 0.05)
                if k:
                    a, b = (x, 0.80, SC_Z0 + 0.05), (x, -0.80, SC_Z1 - 0.05)
                bar(p, a, b, 0.035, 0.09, 'Zinc')
            zc = (SC_Z0 + SC_Z1) / 2
            p.cylinder((sx * 0.32, 0, zc), (sx * 0.58, 0, zc), 0.035, 'Zinc', n=12)     # centre pivot
            for y, z in ((-0.80, SC_Z0 + 0.05), (0.80, SC_Z0 + 0.05), (-0.80, SC_Z1 - 0.05), (0.80, SC_Z1 - 0.05)):
                p.cylinder((sx * 0.32, y, z), (sx * 0.58, y, z), 0.028, 'Zinc', n=10)
        for sy in (-1, 1):                                                        # guide blocks / brackets
            for z in (SC_Z0 + 0.05, SC_Z1 - 0.05):
                bx(p, -0.58, 0.58, sy * 0.80 - 0.03, sy * 0.80 + 0.03, z - 0.02, z + 0.02, 'Zinc')
        for sx in (-1, 1):                                                        # lugs (top / bottom)
            for sy in (-1, 1):
                bx(p, sx * 0.32, sx * 0.58, sy * 0.80 - 0.05, sy * 0.80 + 0.05, TF_Z + 0.24, SC_Z0 + 0.07, 'Zinc')
                bx(p, sx * 0.32, sx * 0.58, sy * 0.80 - 0.05, sy * 0.80 + 0.05, SC_Z1 - 0.07, SC_Z1, 'Zinc')

    def hoist(p):
        bx(p, -0.30, 0.30, -0.35, 0.10, SC_Z1 - 0.26, SC_Z1, 'Graphite')                 # hoist gearbox
        p.cylinder((0.30, -0.12, SC_Z1 - 0.13), (0.52, -0.12, SC_Z1 - 0.13), 0.08, 'Cast', n=16)   # motor
        p.cylinder((0.52, -0.12, SC_Z1 - 0.13), (0.55, -0.12, SC_Z1 - 0.13), 0.07, 'Black', n=16)
        p.cylinder((-0.36, -0.12, SC_Z1 - 0.13), (0.30, -0.12, SC_Z1 - 0.13), 0.06, 'Steel', n=14)   # drums
        for sx in (-1, 1):                                                        # lifting belts
            bx(p, sx * 0.20 - 0.03, sx * 0.20 + 0.03, -0.185, -0.175, TF_Z + 0.24, SC_Z1 - 0.13, 'Belt')
        bx(p, -0.30, -0.10, 0.10, 0.20, SC_Z1 - 0.22, SC_Z1, 'Panel')                    # control box
        bx(p, -0.25, -0.15, 0.20, 0.205, SC_Z1 - 0.10, SC_Z1 - 0.06, 'Button')

    def trolleys(p):
        zb = SC_Z1 + 0.24
        zw = TREAD + WHEEL_R                                                       # wheel centres
        rb = TREAD - 0.02                                                          # rail flange underside
        for sy in (-1, 1):
            y = sy * 1.0
            bx(p, -0.04, 0.04, y - 0.05, y + 0.05, zb, rb - 0.10, 'Zinc')             # suspension link
            p.cylinder((-0.06, y, rb - 0.13), (0.06, y, rb - 0.13), 0.03, 'Steel', n=10)
            bx(p, -0.14, 0.14, y - 0.20, y + 0.20, rb - 0.10, rb - 0.04, 'Graphite')   # yoke
            for sx in (-1, 1):
                bx(p, sx * 0.11, sx * 0.13, y - 0.20, y + 0.20, rb - 0.10, zw + 0.07, 'Graphite')  # side plate
                for dy in (-0.12, 0.12):
                    p.cylinder((sx * 0.035, y + dy, zw), (sx * 0.085, y + dy, zw), WHEEL_R, 'Black', n=14)
                    p.cylinder((sx * 0.085, y + dy, zw), (sx * 0.14, y + dy, zw), 0.012, 'Steel', n=8)
                    p.cylinder((sx * 0.13, y + dy, zw), (sx * 0.15, y + dy, zw), 0.025, 'Steel', n=8)
                p.cylinder((sx * 0.10, y + 0.0, rb - 0.03), (sx * 0.10, y, rb - 0.01), 0.025, 'Black', n=10)  # guide
        # drive unit on the front trolley (-X), current collector on +X
        p.cylinder((-0.13, 1.0, zw - 0.02), (-0.36, 1.0, zw - 0.02), 0.075, 'Cast', n=16)
        p.cylinder((-0.36, 1.0, zw - 0.02), (-0.39, 1.0, zw - 0.02), 0.065, 'Black', n=16)
        bx(p, -0.30, -0.18, 0.88, 0.96, zw - 0.06, zw + 0.06, 'Panel')
        bx(p, 0.13, 0.17, 0.92, 1.08, zw - 0.04, zw + 0.0, 'Graphite')                   # collector arm
        bx(p, 0.17, 0.198, 0.94, 1.06, zw - 0.04, zw + 0.0, 'Black')                     # collector shoes

    def pads(p):
        for sx in (-1, 1):
            for sy in (-1, 1):
                x, y = sx * JACK_X, sy * JACK_Y
                bx(p, x - 0.07, x + 0.07, y - 0.065, y + 0.065, -0.04, 0.0, 'Rubber')
                bx(p, sx * (POST_X - 0.10), sx * (POST_X - 0.06), y - 0.04, y + 0.04, -0.04, 0.10, 'Rubber')  # side stop

    parts = [mk('HG_Frames', frames, 0.004, weight=0.7), mk('HG_Scissor', scissor, 0.003, weight=0.7),
             mk('HG_Hoist', hoist, 0.003, weight=0.9), mk('HG_Trolleys', trolleys, 0.002, weight=1.0),
             mk('HG_Pads', pads, 0.004, weight=0.8)]
    return KM.Piece('OverheadHanger', 'fixed', {None: parts}, levels=3,
                    lod={'HG_Frames': (0.5, 0.25), 'HG_Scissor': (0.5, 0.3), 'HG_Hoist': (0.4, None),
                         'HG_Trolleys': (0.35, 0.12), 'HG_Pads': (1.0, None)},
                    sockets={'HangSocket': (0, 0, HANG), 'BodySocket': (0, 0, -SILL)})


# =============================================================================
# HangerRail_6m (segment, pivot on the floor)
# =============================================================================

def build_rail():
    tf = 0.02

    def beam(p):
        w, tw = RAIL_W / 2, 0.009
        prof = [(-w, RAIL_BOT), (w, RAIL_BOT), (w, RAIL_BOT + tf), (tw, RAIL_BOT + tf), (tw, RAIL_TOP - tf),
                (w, RAIL_TOP - tf), (w, RAIL_TOP), (-w, RAIL_TOP), (-w, RAIL_TOP - tf), (-tw, RAIL_TOP - tf),
                (-tw, RAIL_BOT + tf), (-w, RAIL_BOT + tf)]
        p.extrude(prof, 'Y', 0.0, SEG, 'RailSteel')

    def busbar(p):
        bx(p, 0.205, 0.25, 0.0, SEG, 6.27, 6.37, 'BusBar')                         # duct
        bx(p, 0.20, 0.205, 0.0, SEG, 6.29, 6.35, 'Black')                          # slot (collector side)

    def brackets(p):
        for y in (0.75, 2.25, 3.75, 5.25):                                         # bus-bar brackets
            bx(p, 0.009, 0.27, y - 0.02, y + 0.02, 6.40, 6.43, 'RailZinc')
            bx(p, 0.25, 0.27, y - 0.02, y + 0.02, 6.27, 6.40, 'RailZinc')
        for y in (1.5, 4.5):                                                       # hangers to the roof steel
            bx(p, -0.13, 0.13, y - 0.08, y + 0.08, RAIL_TOP, RAIL_TOP + 0.02, 'RailPaint')    # clamp plate
            for s in (-1, 1):
                bx(p, s * 0.13 - 0.02, s * 0.13, y - 0.08, y + 0.08, RAIL_TOP - 0.03, RAIL_TOP + 0.02, 'RailPaint')
                p.cylinder((s * 0.09, y, RAIL_TOP + 0.02), (s * 0.09, y, 7.62), 0.016, 'RailZinc', n=8)
                p.cylinder((s * 0.09, y, RAIL_TOP + 0.02), (s * 0.09, y, RAIL_TOP + 0.05), 0.026, 'RailZinc', n=6)
                p.cylinder((s * 0.09, y, 7.59), (s * 0.09, y, 7.62), 0.026, 'RailZinc', n=6)
            bx(p, -0.16, 0.16, y - 0.10, y + 0.10, 7.62, 7.64, 'RailPaint')                   # top plate
            for lo, hi in ((7.64, 7.66), (7.83, 7.85)):                                     # roof steel stub
                bx(p, -0.6, 0.6, y - 0.075, y + 0.075, lo, hi, 'RailPaint')
            bx(p, -0.6, 0.6, y - 0.005, y + 0.005, 7.66, 7.83, 'RailPaint')

    a = mk('HR_Beam', beam, 0.0, weight=1.2)
    b = mk('HR_BusBar', busbar, 0.0, weight=0.8)
    c = mk('HR_Brackets', brackets, 0.003, weight=0.8)
    K.cull_open_ends(a, 'y', 0.0, SEG)
    K.cull_open_ends(b, 'y', 0.0, SEG)
    return KM.Piece('HangerRail_6m', 'segment', [a, b, c], levels=3,
                    lod={'HR_Brackets': (1.0, None)},
                    ghosts=[('HangerRail_6m', (0, SEG, 0)), ('HangerRail_6m', (0, -SEG, 0))])


# =============================================================================
# LiftAssist
# =============================================================================

def build_lift_assist():
    def base(p):
        bx(p, -0.45, 0.45, -0.45, 0.45, 0.0, 0.03, 'Graphite')                      # floor plate
        for sx in (-1, 1):
            for sy in (-1, 1):
                p.cylinder((sx * 0.38, sy * 0.38, 0.03), (sx * 0.38, sy * 0.38, 0.06), 0.02, 'Zinc', n=6)
        p.cylinder((0, 0, 0.03), (0, 0, 0.05), 0.20, 'Graphite', n=24)                # flange
        p.cylinder((0, 0, 0.05), (0, 0, ARM_Z - 0.03), 0.115, 'Graphite', n=24)       # column
        p.cylinder((0, 0, ARM_Z - 0.06), (0, 0, ARM_Z), 0.15, 'Graphite', n=24)      # head flange
        for a in range(4):                                                         # gussets
            ang = pi / 4 + a * pi / 2
            c, s = cos(ang), sin(ang)
            p.sweep([(0.11 * c, 0.11 * s, 0.05), (0.11 * c, 0.11 * s, 0.30)], [(0, -0.008), (0.17, -0.008),
                    (0.17, 0.008), (0, 0.008)], 'Graphite', side=(c, s, 0), scales=[1.0, 0.25])
        bx(p, 0.115, 0.30, -0.12, 0.12, 1.05, 1.40, 'Panel')                          # air service unit
        p.cylinder((0.20, 0.0, 0.90), (0.20, 0.0, 1.05), 0.035, 'Zinc', n=10)
        bx(p, -0.30, -0.115, -0.10, 0.10, 1.20, 1.45, 'Yellow')                       # control valve box
        p.sweep([(0.22, 0.0, 1.40), (0.22, 0.0, 1.80), (0.12, 0.0, 2.20), (0.10, 0.0, ARM_Z - 0.08)],
                K.circle(0.012, 8), 'Black')                                       # air hose up the column

    def arm(p):
        z = ARM_Z
        p.cylinder((0, 0, z), (0, 0, z + 0.20), 0.17, 'Cast', n=24)                  # slewing joint
        l1 = L1
        bx(p, -0.08, 0.08, 0.0, l1, z + 0.05, z + 0.23, 'Yellow')                  # link 1 (box beam)
        bx(p, -0.06, 0.06, -0.38, 0.0, z + 0.07, z + 0.21, 'Yellow')               # tail
        bx(p, -0.14, 0.14, -0.55, -0.38, z + 0.03, z + 0.25, 'Graphite')           # counterweight
        p.cylinder((0, l1, z + 0.02), (0, l1, z + 0.26), 0.13, 'Cast', n=20)       # elbow joint
        p.sweep([(0.0, -0.10, z + 0.30), (0.0, 0.8, z + 0.36), (0.0, l1 - 0.05, z + 0.32), (0.0, l1, z + 0.40)],
                K.circle(0.014, 8), 'Black')                                       # hose
        for y in (0.4, 1.2):
            bx(p, -0.02, 0.02, y - 0.015, y + 0.015, z + 0.21, z + 0.34, 'Black')      # hose clips

    def forearm(p):
        z = ARM_Z
        p.cylinder((0, L1, z + 0.26), (0, L1, z + 0.30), 0.09, 'Cast', n=20)       # elbow cap
        bx(p, -0.07, 0.07, L1 + 0.10, REACH, z + 0.07, z + 0.21, 'Yellow')         # link 2
        bx(p, -0.09, 0.09, L1 - 0.04, L1 + 0.14, z + 0.27, z + 0.31, 'Yellow')     # elbow strap (over the joint)
        p.cylinder((0, REACH, z + 0.04), (0, REACH, z + 0.24), 0.11, 'Cast', n=20)  # wrist joint
        p.cylinder((0, REACH, GRIP_Z + 0.06), (0, REACH, z + 0.04), 0.07, 'Yellow', n=18)   # lift tube (outer)
        p.cylinder((0, REACH, GRIP_Z + 0.01), (0, REACH, GRIP_Z + 0.06), 0.055, 'Zinc', n=16)  # inner tube
        p.sweep([(0.0, L1, z + 0.40), (0.0, 2.3, z + 0.34), (0.0, REACH - 0.10, z + 0.30), (0.10, REACH, z + 0.16)],
                K.circle(0.014, 8), 'Black')                                       # hose
        for y in (2.0, 2.6):
            bx(p, -0.02, 0.02, y - 0.015, y + 0.015, z + 0.21, z + 0.34, 'Black')      # hose clips

    def gripper(p):
        z = GRIP_Z
        p.cylinder((0, REACH, z - 0.06), (0, REACH, z + 0.01), 0.08, 'Cast', n=18)   # rotary joint
        bx(p, -0.45, 0.45, REACH - 0.06, REACH + 0.06, z - 0.14, z - 0.06, 'Yellow')    # top beam (along X)
        x = 0.42
        bx(p, x - 0.04, x + 0.04, REACH - 0.06, REACH + 0.06, LOAD_Z - 0.06, z - 0.06, 'Yellow')  # side post
        bx(p, x - 0.04, x + 0.04, REACH - 0.32, REACH + 0.32, LOAD_Z - 0.08, LOAD_Z - 0.02, 'Yellow')  # foot
        for dy in (-0.25, 0.25):                                                   # tines under the seat rails
            bx(p, -0.33, x, REACH + dy - 0.03, REACH + dy + 0.03, LOAD_Z - 0.05, LOAD_Z, 'Zinc')
            bx(p, -0.38, -0.33, REACH + dy - 0.03, REACH + dy + 0.03, LOAD_Z - 0.05, LOAD_Z, 'Rubber')  # tine tip
        # operator handlebar behind the gripper (-Z) with the control box
        hy = REACH - 0.48
        for sx in (-1, 1):
            bx(p, sx * 0.25 - 0.02, sx * 0.25 + 0.02, hy, REACH - 0.06, z - 0.12, z - 0.08, 'Yellow')
        p.cylinder((-0.32, hy, z - 0.10), (0.32, hy, z - 0.10), 0.018, 'Steel', n=10)
        for sx in (-1, 1):
            p.cylinder((sx * 0.18, hy, z - 0.10), (sx * 0.32, hy, z - 0.10), 0.024, 'Black', n=12)
        bx(p, -0.09, 0.09, hy - 0.04, hy + 0.06, z - 0.06, z + 0.02, 'Panel')
        p.cylinder((-0.04, hy - 0.04, z - 0.02), (-0.04, hy - 0.05, z - 0.02), 0.015, 'Button', n=10)
        p.cylinder((0.04, hy - 0.04, z - 0.02), (0.04, hy - 0.05, z - 0.02), 0.018, 'EStop', n=10)

    b = mk('LA_Base', base, 0.004, weight=0.8)
    a = mk('LA_Arm', arm, 0.004, weight=0.9)
    f = mk('LA_Forearm', forearm, 0.004, weight=0.9)
    g = mk('LA_Gripper', gripper, 0.003, weight=1.0)
    return KM.Piece('LiftAssist', 'fixed', {None: [b], 'Arm': [a], 'Forearm': [f], 'Gripper': [g]}, levels=3,
                    lod={'LA_Base': (0.4, 0.15), 'LA_Arm': (0.4, 0.15), 'LA_Forearm': (0.4, 0.15),
                         'LA_Gripper': (0.4, 0.15)},
                    pivots={'Arm': (0, 0, ARM_Z), 'Forearm': (0, L1, ARM_Z), 'Gripper': (0, REACH, GRIP_Z)},
                    parents={'Forearm': 'Arm', 'Gripper': 'Forearm', 'LoadSocket': 'Gripper'},
                    sockets={'LoadSocket': (0, REACH, LOAD_Z)})


def build_kit():
    build_materials()
    return [build_skillet(), build_hanger(), build_rail(), build_lift_assist()]


# =============================================================================
# previews
# =============================================================================

def append_lod0(blend_name, obj_name):
    """A LOD0 mesh from a built kit's .blend (render only).  Kit .blends hold the meshes after their export turn:
    the caller undoes it (Rz(pi)).  None when that .blend is not built."""
    blend = os.path.join(BUILD_DIR, blend_name)
    if not os.path.exists(blend):
        return None
    with bpy.data.libraries.load(blend, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n == obj_name]
    if not dst.objects or dst.objects[0] is None:
        return None
    ob = dst.objects[0]
    bpy.context.scene.collection.objects.link(ob)
    ob.parent = None
    ob.matrix_world = Matrix.Identity(4)
    ob.hide_render = True
    return ob


def put(coll, src, M_):
    if src is None:
        return None
    c = src.copy()
    coll.objects.link(c)
    c.hide_render = False
    c.matrix_world = M_ @ Matrix.Rotation(pi, 4, 'Z')
    return c


def lift_assist_pose(column, target, elbow=1):
    """Authored placement of a LiftAssist with its column at `column` (x, y) and the node poses (KM.place
    node_pose) that bring the gripper axis to `target` (x, y), the seat facing +Y.  Returns (placement,
    poses, the gripper's full matrix in the piece frame)."""
    T, Rz = Matrix.Translation, lambda a: Matrix.Rotation(a, 4, 'Z')     # noqa: E731
    C, G = Vector((*column, 0)), Vector((*target, 0))
    a, b = L1, REACH - L1
    d = min((G - C).length, a + b - 1e-3)
    alpha = elbow * acos((a * a + d * d - b * b) / (2 * a * d))
    phi = atan2(G.y - C.y, G.x - C.x) + alpha                           # heading of the arm
    E = C + Vector((cos(phi), sin(phi), 0)) * a
    psi = atan2(G.y - E.y, G.x - E.x)                                   # heading of the forearm
    a1, a2 = phi - pi / 2, psi - phi
    about = lambda p, ang: T(p) @ Rz(ang) @ T(-Vector(p))               # noqa: E731
    MA = Rz(a1)
    MF = MA @ about((0, L1, 0), a2)
    MG = MF @ about((0, REACH, 0), -(a1 + a2))
    rel = lambda Mn, piv: T(-Vector(piv)) @ Mn @ T(piv)                 # noqa: E731
    poses = {'Arm': rel(MA, (0, 0, ARM_Z)), 'Forearm': rel(MF, (0, L1, ARM_Z)),
             'Gripper': rel(MG, (0, REACH, GRIP_Z))}
    return T(C), poses, MG


def preview_renders(pieces, quick):
    scene = bpy.context.scene
    pcs = {pc.name: pc for pc in pieces}
    KM.hide_kit(pieces)
    KM.studio(scene, k=3.0, floor=150)
    body = append_lod0('CarBody.blend', 'CarBody_LOD0')
    seat = append_lod0('JisSeats.blend', 'FrontSeat__FrontSeat_LOD0')
    spp = 32 if quick else 128
    res = (1100, 700) if quick else (1800, 1150)
    out = lambda n: os.path.join(PREVIEW_DIR, f'carriers_{n}.png')        # noqa: E731
    T, Rz = Matrix.Translation, lambda a: Matrix.Rotation(a, 4, 'Z')     # noqa: E731

    def skillet_line(coll, level=0, x=0.0):
        for k in range(3):
            M_ = T((x, -6.0 + 6.0 * k, 0))
            KM.place(pcs['Skillet'], M_, coll, level)
            put(coll, body, M_ @ T((0, 0, PAD_TOP - SILL)))
        if level == 0:
            KM.scale_figure(coll, (x - 1.2, 0.8, DECK_Z), -pi / 2)
            KM.scale_figure(coll, (x - 1.2, -5.2, DECK_Z), -pi / 2)

    def hanger_line(coll, level=0, x=0.0):
        KM.strip(coll, 18.0, pcs['HangerRail_6m'], seg_len=SEG, level=level, base=T((x, -9.0, 0)))
        for k in range(3):
            M_ = T((x, -6.0 + 6.0 * k, HANG_PAD_Z))
            KM.place(pcs['OverheadHanger'], M_, coll, level)
            put(coll, body, M_ @ T((0, 0, -SILL)))
        if level == 0:
            KM.scale_figure(coll, (x + 0.1, 0.1, 0), 0.4)

    # 1. skillets end to end, bodies on them, people on the deck; a lift assist beside, a seat in its gripper
    c = K.collection('Prev_Skillet')
    skillet_line(c)
    la, poses, grip = lift_assist_pose((3.5, -0.4), (1.62, 0.35))
    KM.place(pcs['LiftAssist'], la, c, 0, node_pose=poses)
    put(c, seat, la @ grip @ T((0, REACH, LOAD_Z)))
    KM.render(scene, KM.camera(scene, 'Cam_Skillet', (8.5, -11.0, 5.2), (0.6, -1.0, 0.6), 30), out('skillet'),
              res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_SkClose', (3.4, -4.6, 1.3), (0.4, -2.6, 0.45), 30),
              out('skillet_close'), res, spp)
    KM.scale_figure(c, (1.55, -0.55, DECK_Z), 0.0)
    KM.render(scene, KM.camera(scene, 'Cam_Assist', (6.8, -4.2, 3.2), (1.9, 0.0, 1.4), 30), out('liftassist'),
              res, spp)
    c.hide_render = True
    # 2. the overhead conveyor: rail, hangers with bodies at the underbody working height
    c = K.collection('Prev_Hanger')
    hanger_line(c)
    KM.render(scene, KM.camera(scene, 'Cam_Hanger', (8.0, -10.5, 4.6), (0.0, -1.0, 3.2), 30), out('hanger'),
              res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_HgSide', (5.6, -1.3, 2.2), (0.0, 0.0, 3.0), 30), out('hanger_side'),
              res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_HgTop', (2.6, -3.2, 6.6), (0.0, 0.6, 6.0), 30), out('trolley'),
              res, spp)
    c.hide_render = True
    # 3. LODs: every piece side by side, without bodies
    for lvl in (0, 1, 2):
        cl = K.collection(f'Prev_LOD{lvl}')
        KM.place(pcs['Skillet'], T((-4.5, 0, 0)), cl, lvl)
        KM.place(pcs['OverheadHanger'], T((0, 0, HANG_PAD_Z)), cl, lvl)
        KM.strip(cl, 6.0, pcs['HangerRail_6m'], seg_len=SEG, level=lvl, base=T((0, -3.0, 0)))
        KM.place(pcs['LiftAssist'], T((3.2, -1.5, 0)), cl, lvl)
        KM.render(scene, KM.camera(scene, f'Cam_LOD{lvl}', (7.0, -15.0, 6.5), (-0.5, 0.0, 2.6), 32),
                  out(f'lod{lvl}'), (1000, 640), spp)
        cl.hide_render = True


def look(pieces, quick):
    scene = bpy.context.scene
    KM.studio(scene, k=2.0)
    x = 0.0
    for pc in pieces:
        for o in pc.parts:
            o.location.x += x
        x += 5.0
    KM.render(scene, KM.camera(scene, 'Cam_Look', (x / 2 - 2.5, -16.0, 6.0), (x / 2 - 2.5, 2.0, 2.5), 35),
              os.path.join(PREVIEW_DIR, 'carriers_look.png'), (1800, 900), 24 if quick else 96)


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
    os.makedirs(OUT_DIR, exist_ok=True)
    pieces = build_kit()
    if args.look:
        look(pieces, args.quick)
        return
    KM.bake_kit(pieces, OUT_DIR, PREFIX, args.bake, args.save, weights=WEIGHTS, ao_distance=0.4)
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
    print(f'[carriers] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
