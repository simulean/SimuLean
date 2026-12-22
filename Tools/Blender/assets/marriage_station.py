"""
SimuLean asset: marriage station (decking) of a car assembly line -- the place where the painted, trimmed body,
hanging in an overhead conveyor hanger, is joined to its powertrain: a powertrain carrier (a pallet with fixture
towers holding the drivetrain) rides on a four-column lift table under the hanger and is raised until the
front and rear axle modules and the battery meet the body.  Generic design, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/marriage_station.py -- [--bake 4096] [--save 2048]
            [--quick] [--cpu] [--no-render] [--look]

Outputs (Assets/SimuLean.Unity/Art/Models/MarriageStation/, one texture set MarriageStation_*.png)
    MarriageStation.fbx   the station (frame: station, turned 180 deg at export)
    Powertrain.fbx        the drivetrain alone, as an item (kit piece: the folder material; vehicle frame)
    Tools/Blender/build/MarriageStation.blend, Tools/Blender/previews/marriage_*.png

Frame of MarriageStation (the library's station frame): flow along Unity +X (the body arrives in its hanger from
-X and leaves on +X), front (control cabinet, stack light, operator side) on Unity -Z, +Y up, origin on the floor
at the centre of the lift.  Authored with the front on -Y and exported turned 180 deg (station_parts.STATION_TURN);
the positions below are Unity's (x = authored x, y = authored z, z = authored y).  Footprint 6.4 x 4.9 m (portal of
the overhead conveyor), 5.2 m high.

Sizes match CarBody (4.30 m long, wheelbase 2.65 m: axles 1.30 m ahead of / 1.35 m behind its centre, hub
height 0.345 m above its pivot, track 1.56 m, sills / jacking points at +-0.75 m): the drivetrain modules sit
exactly where that body expects them when the lift is up.

Animation hierarchy (Unity names; every name is a bare Transform with <name>_LOD0/1/2 meshes under it):
    MarriageStation         root, floor centre
    |- Body                 base frame, four lift columns with their drives, the conveyor portal and its
    |                       overhead rail, floor marking, control cabinet (static)
    |- Hanger               overhead-conveyor body hanger (two trolleys on the rail, load bar, two U-frames
    |   |                   with rubber pads under the sills), pivot (0, 4.62, 0) = rail underside.  Static
    |   |                   in the model: hide it, or move it along local X with the body, if the scene's own
    |   |                   conveyor carries the bodies.
    |   '- BodySocket       (0, 1.40, 0), yaw 90 deg (Unity Euler(0, 90, 0)): a CarBody root here, identity
    |                       local pose, hangs with its sills on the pads and its nose towards +X (the flow)
    |- Lift                 lift platform with its roller bed and the powertrain carrier pallet, pivot
    |   |                   (0, 0.40, 0) = roller top.  Translate local Y 0 (down, carrier changes) .. +0.88
    |   |                   (married: the drivetrain is in the body)
    |   |- PowertrainSocket (0, 0.52, 0) under Lift (the pallet's fixture plane), yaw 90 deg as BodySocket:
    |   |                   a Powertrain item here sits exactly as the built-in Powertrain node; at the top of
    |   |                   the stroke it coincides with BodySocket (the body's pivot plane)
    |   '- Powertrain       the drivetrain on the carrier (front axle module with the drive unit -- the engine
    |                       / e-motor block -- McPherson struts, discs; rear axle module with a second drive
    |                       unit, springs and dampers; traction battery between them; HV cables), pivot =
    |                       PowertrainSocket.  Hide it (or swap it for a Powertrain item) when the body has
    |                       taken it or when no carrier is in the station.
    |- Place_Staff_Work_0          (0, 0, -1.85): the operator's place, in front of the lift
    '- Beacon               stack light on the control cabinet, (2.36, 1.90, -2.55) > Lamp_Green / _Amber / _Red

Powertrain.fbx (kit piece, vehicle frame: Unity +Z = the car's nose, +X its right): pivot = the fixture plane =
the car body's pivot plane once married; hubs at (+-0.74, 0.345, +1.30 / -1.35).  So a Powertrain parented to a
CarBody root with an identity local pose sits where the body expects its drivetrain.
"""

import os
import sys
import argparse
import time
from math import pi, radians, cos, sin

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
import station_parts as SP                  # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
NAME = 'MarriageStation'
OUT_DIR = library_dir(NAME)
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')

BODY_Z = 1.40                    # BodySocket height: the hanging body's pivot plane (its "ground")
PLAT_Z = 0.40                    # lift roller top, lower position
PAL_T = 0.12                     # carrier pallet height
PT_Z = PLAT_Z + PAL_T            # fixture plane = Powertrain pivot (lower position)
STROKE = BODY_Z - PT_Z           # 0.88: married when the fixture plane reaches the body's pivot plane
RAIL_Z = 4.62                    # underside of the overhead rail
AX_F, AX_R = 1.30, -1.35         # axle positions along the car (CarBody)
HUB_H = 0.345                    # hub height above the pivot plane (CarBody)
HUB_Y = 0.74                     # hub face (disc centre) across the car
COL_X, COL_Y = 1.95, 1.42        # lift column centres
POST_X, POST_Y = 3.05, 2.30      # conveyor portal posts
PAD_X = 0.62                     # hanger U-frames along the car
PAD_Y = 0.75                     # jacking points across the car (CarBody sills)
STEEL_BLUE = (0.045, 0.11, 0.22)
ORANGE = (0.85, 0.20, 0.01)
YELLOW = (0.80, 0.50, 0.02)
BODY_YAW = -pi / 2               # authored yaw of the sockets (Unity Euler(0, 90, 0): the car's nose on +X)

MATS = {}


def build_materials():
    MATS.clear()
    MATS.update({
        'Frame': M.paint('Frame', STEEL_BLUE, rough=0.42, wear=0.5),
        'Orange': M.paint('Orange', ORANGE, rough=0.34, wear=0.6),
        'Yellow': M.paint('Yellow', YELLOW, rough=0.38, wear=0.8),
        'Hazard': M.paint('Hazard', None, rough=0.4, wear=1.0,
                          color_fn=M.hazard_fn(YELLOW, width=0.06, axis=('x', 'y'))),
        'HazardV': M.paint('HazardV', None, rough=0.4, wear=1.0,
                           color_fn=M.hazard_fn(YELLOW, width=0.05, axis=('x', 'z'))),
        'Graphite': M.paint('Graphite', (0.030, 0.032, 0.036), rough=0.45, wear=0.7),
        'Zinc': M.galvanised('Zinc'),
        'DarkSteel': M.dark_steel('DarkSteel'),
        'Guide': M.dark_steel('Guide', color=(0.42, 0.42, 0.43), rough=0.25, metal=0.95),
        'Cast': M.dark_steel('Cast', color=(0.50, 0.51, 0.52), rough=0.55, metal=0.85),
        'CastDark': M.dark_steel('CastDark', color=(0.20, 0.205, 0.21), rough=0.5, metal=0.8),
        'Subframe': M.paint('Subframe', (0.018, 0.018, 0.02), rough=0.5, wear=0.15, dirt=0.4),
        'Battery': M.paint('Battery', (0.085, 0.09, 0.095), rough=0.55, wear=0.1, dirt=0.4),
        'HV': M.plastic('HV', color=(0.90, 0.22, 0.01), rough=0.45),
        'Disc': M.dark_steel('Disc', color=(0.38, 0.38, 0.39), rough=0.3, metal=0.95),
        'Spring': M.paint('Spring', (0.32, 0.03, 0.03), rough=0.4, wear=0.2, dirt=0.3),
        'Rubber': M.rubber('Rubber'),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.45),
        'Panel': M.paint('Panel', (0.50, 0.51, 0.52), rough=0.4, wear=0.3),
        'Screen': M.screen('Screen', (2.04, -2.764, 1.13), (1, 0, 0), (0, 0, 1), (0.32, 0.27)),
        'EStop': M.plastic('EStop', color=(0.55, 0.02, 0.015), rough=0.3),
        'Floor': M.paint('Floor', (0.22, 0.22, 0.21), rough=0.7, wear=0.2),
    })
    MATS.update(SP.beacon_materials(M))


def mk(name, fn, bevel=0.004, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    return ob


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def ibeam(p, axis, a0, a1, c1, c2, h, w, tw, tf, mat):
    """I-section along `axis` ('x' or 'y'), centred at (c1 = the other horizontal coordinate, c2 = bottom z)."""
    if axis == 'x':
        bx(p, a0, a1, c1 - w / 2, c1 + w / 2, c2, c2 + tf, mat)
        bx(p, a0, a1, c1 - w / 2, c1 + w / 2, c2 + h - tf, c2 + h, mat)
        bx(p, a0, a1, c1 - tw / 2, c1 + tw / 2, c2 + tf, c2 + h - tf, mat)
    else:
        bx(p, c1 - w / 2, c1 + w / 2, a0, a1, c2, c2 + tf, mat)
        bx(p, c1 - w / 2, c1 + w / 2, a0, a1, c2 + h - tf, c2 + h, mat)
        bx(p, c1 - tw / 2, c1 + tw / 2, a0, a1, c2 + tf, c2 + h - tf, mat)


def column_i(p, x, y, z0, z1, s, mat):
    """Vertical I-column (flanges facing +-X)."""
    bx(p, x - s / 2, x - s / 2 + 0.018, y - s / 2, y + s / 2, z0, z1, mat)
    bx(p, x + s / 2 - 0.018, x + s / 2, y - s / 2, y + s / 2, z0, z1, mat)
    bx(p, x - s / 2, x + s / 2, y - 0.006, y + 0.006, z0, z1, mat)


# =============================================================================
# static body: base, lift columns, conveyor portal, cabinet
# =============================================================================

def build_body():
    def f(p):
        # base frame around the lift (the lift stands in a shallow frame on the floor)
        for sy in (1, -1):
            bx(p, -COL_X - 0.20, COL_X + 0.20, sy * (COL_Y - 0.12), sy * (COL_Y + 0.12), 0.0, 0.10, 'Frame')
        for sx in (1, -1):
            bx(p, sx * (COL_X - 0.12), sx * (COL_X + 0.20), -COL_Y + 0.12, COL_Y - 0.12, 0.0, 0.10, 'Frame')
        bx(p, -COL_X + 0.12, COL_X - 0.12, -COL_Y + 0.12, COL_Y - 0.12, 0.0, 0.012, 'Floor')
        # hazard border round the lift area
        for sy in (1, -1):
            bx(p, -COL_X - 0.20, COL_X + 0.20, sy * (COL_Y + 0.12), sy * (COL_Y + 0.22), 0.0, 0.004, 'Hazard')
        for sx in (1, -1):
            bx(p, sx * (COL_X + 0.20), sx * (COL_X + 0.30), -COL_Y - 0.22, COL_Y + 0.22, 0.0, 0.004, 'Hazard')
        # four lift columns with guide rails, top drives and bellows
        for sx in (1, -1):
            for sy in (1, -1):
                x, y = sx * COL_X, sy * COL_Y
                bx(p, x - 0.15, x + 0.15, y - 0.15, y + 0.15, 0.10, 0.13, 'Frame')            # foot plate
                bx(p, x - 0.10, x + 0.10, y - 0.10, y + 0.10, 0.13, 2.30, 'Frame')            # column
                bx(p, x - 0.04, x + 0.04, y - sy * 0.10, y - sy * 0.115, 0.20, 2.25, 'Guide')  # guide rail
                bx(p, x - 0.13, x + 0.13, y - 0.13, y + 0.13, 2.30, 2.34, 'Frame')            # cap
                bx(p, x - 0.09, x + 0.09, y - 0.09, y + 0.09, 2.34, 2.52, 'CastDark')         # gearbox
                p.cylinder((x, y, 2.43), (x + sx * 0.30, y, 2.43), 0.075, 'Cast', n=16)       # motor
                p.cylinder((x + sx * 0.30, y, 2.43), (x + sx * 0.33, y, 2.43), 0.06, 'Black', n=16)
                bx(p, x - 0.035, x + 0.035, y - sy * 0.10, y - sy * 0.16, 1.92, 2.04, 'Black')  # top limit switch
        # synchronising cross shaft guards over the columns (front / back pairs)
        for sy in (1, -1):
            bx(p, -COL_X + 0.10, COL_X - 0.10, sy * COL_Y - 0.06, sy * COL_Y + 0.06, 2.36, 2.46, 'Yellow')
        # overhead conveyor portal: four posts, two cross girders, the rail and its bus bar
        for sx in (1, -1):
            for sy in (1, -1):
                column_i(p, sx * POST_X, sy * POST_Y, 0.02, 5.00, 0.24, 'Frame')
                bx(p, sx * POST_X - 0.18, sx * POST_X + 0.18, sy * POST_Y - 0.18, sy * POST_Y + 0.18, 0.0, 0.02,
                   'Frame')
            ibeam(p, 'y', -POST_Y - 0.15, POST_Y + 0.15, sx * POST_X, 5.00, 0.30, 0.18, 0.012, 0.018, 'Frame')
        # the rail (I-beam along X) hung under the girders, a little longer than the portal
        for sx in (1, -1):
            bx(p, sx * POST_X - 0.05, sx * POST_X + 0.05, -0.05, 0.05, RAIL_Z + 0.18, 5.00, 'Frame')
        ibeam(p, 'x', -3.20, 3.20, 0.0, RAIL_Z, 0.18, 0.12, 0.010, 0.014, 'DarkSteel')
        bx(p, -3.20, 3.20, 0.115, 0.14, RAIL_Z + 0.05, RAIL_Z + 0.13, 'Yellow')                # bus-bar duct
        for xx in (-2.4, -0.8, 0.8, 2.4):
            bx(p, xx - 0.02, xx + 0.02, 0.0, 0.14, RAIL_Z + 0.166, RAIL_Z + 0.176, 'Yellow')
        # control cabinet (front, downstream end) with HMI and e-stop
        SP.control_cabinet(p, 1.90, 2.50, -2.75, -2.35, 1.90, panel='Panel', frame='Frame', accent='EStop')
        # light-curtain posts at the front corners of the lift
        for sx in (1, -1):
            bx(p, sx * (COL_X + 0.30) - 0.03, sx * (COL_X + 0.30) + 0.03, -COL_Y - 0.33, -COL_Y - 0.27, 0.0, 1.70,
               'Yellow')
            bx(p, sx * (COL_X + 0.30) - 0.02, sx * (COL_X + 0.30) + 0.02, -COL_Y - 0.27, -COL_Y - 0.25, 0.10, 1.60,
               'Black')
    return mk('Body', f, 0.004)


# =============================================================================
# lift platform + carrier pallet
# =============================================================================

def build_lift():
    z = PLAT_Z

    def f(p):
        # main beams (hazard-striped outer faces) and cross members
        for sy in (1, -1):
            bx(p, -1.85, 1.85, sy * 0.92, sy * 1.06, z - 0.26, z - 0.04, 'HazardV')
        for xx in (-1.72, -0.60, 0.60, 1.72):
            bx(p, xx - 0.07, xx + 0.07, -0.92, 0.92, z - 0.24, z - 0.08, 'Orange')
        # guide carriages riding the column rails
        for sx in (1, -1):
            for sy in (1, -1):
                x, y = sx * COL_X, sy * COL_Y
                bx(p, x - 0.13, x + 0.13, y - sy * 0.115, y - sy * 0.20, z - 0.40, z + 0.02, 'Orange')
                bx(p, x - 0.07, x + 0.07, y - sy * 0.20, sy * 1.06, z - 0.22, z - 0.06, 'Orange')
                for zz in (z - 0.34, z - 0.04):
                    p.cylinder((x - 0.05, y - sy * 0.13, zz), (x + 0.05, y - sy * 0.13, zz), 0.03, 'Black', n=12)
        # two roller tracks (axes across, the carrier travels along X), side guides
        for sy in (1, -1):
            yc = sy * 0.62
            for sz in (1, -1):
                bx(p, -1.80, 1.80, yc + sz * 0.12, yc + sz * 0.14, z - 0.10, z + 0.03, 'Orange')
            n = 15
            for i in range(n):
                xx = -1.70 + 3.40 * i / (n - 1)
                p.cylinder((xx, yc - 0.12, z - 0.04), (xx, yc + 0.12, z - 0.04), 0.04, 'Zinc', n=12)
            bx(p, -1.80, 1.80, yc + sy * 0.15, yc + sy * 0.17, z - 0.06, z + 0.10, 'Yellow')    # side guide
        # end stops (pop-up) at the downstream end
        for sy in (1, -1):
            bx(p, 1.74, 1.80, sy * 0.62 - 0.08, sy * 0.62 + 0.08, z - 0.04, z + 0.12, 'Black')
        # cable chain bracket
        bx(p, -1.80, -1.50, 1.06, 1.12, z - 0.30, z - 0.02, 'Black')

    def carrier(p):
        # carrier pallet: perimeter frame on two runners, deck strips, fixture towers, locating pins
        for sy in (1, -1):
            bx(p, -1.75, 1.75, sy * 0.52, sy * 0.72, z, z + 0.05, 'DarkSteel')                  # runner
            bx(p, -1.75, 1.75, sy * 0.70, sy * 0.78, z + 0.05, PT_Z, 'Graphite')                # side member
        for xx in (-1.71, -1.00, 0.0, 1.00, 1.71):
            bx(p, xx - 0.04, xx + 0.04, -0.70, 0.70, z + 0.05, PT_Z, 'Graphite')
        for sx in (1, -1):                                                                     # ID plate / bumpers
            bx(p, sx * 1.75, sx * 1.79, -0.30, 0.30, z + 0.02, PT_Z - 0.01, 'Rubber')
        bx(p, -0.20, 0.20, -0.785, -0.78, z + 0.06, PT_Z - 0.02, 'Yellow')
        # fixture towers: subframe supports (front, rear), battery pads
        for ax in (AX_F, AX_R):
            for dx in (-0.22, 0.22):
                for sy in (1, -1):
                    x, y = ax + dx, sy * 0.42
                    bx(p, x - 0.05, x + 0.05, y - 0.05, y + 0.05, PT_Z, PT_Z + 0.15, 'Yellow')
                    p.cylinder((x, y, PT_Z + 0.15), (x, y, PT_Z + 0.20), 0.012, 'Guide', n=8)
        for xx in (-0.70, 0.0, 0.70):
            for sy in (1, -1):
                bx(p, xx - 0.06, xx + 0.06, sy * 0.40 - 0.06, sy * 0.40 + 0.06, PT_Z, PT_Z + 0.16, 'Yellow')
                bx(p, xx - 0.06, xx + 0.06, sy * 0.40 - 0.06, sy * 0.40 + 0.06, PT_Z + 0.16, PT_Z + 0.17,
                   'Rubber')
    return mk('Lift', lambda p: (f(p), carrier(p)), 0.004)


# =============================================================================
# the drivetrain (built at the carrier's lower position; authored car forward = +X)
# =============================================================================

def build_powertrain():
    z0 = PT_Z

    def P(u, y, h):
        return (u, y, z0 + h)

    def axle_module(p, ax, front):
        sgn = 1 if front else -1
        # subframe: two side rails, two cross members, mounting bushes
        for sy in (1, -1):
            bx(p, ax - 0.30, ax + 0.30, sy * 0.36, sy * 0.48, z0 + 0.20, z0 + 0.28, 'Subframe')
            for dx in (-0.22, 0.22):
                p.cylinder(P(ax + dx, sy * 0.42, 0.28), P(ax + dx, sy * 0.42, 0.33), 0.045, 'Rubber', n=12)
        for dx in (-0.24, 0.24):
            bx(p, ax + dx - 0.05, ax + dx + 0.05, -0.36, 0.36, z0 + 0.20, z0 + 0.27, 'Subframe')
        # drive unit: motor cylinder across, gearbox, inverter on top (the front one is the bigger block)
        r = 0.16 if front else 0.13
        uc = ax - sgn * 0.08
        p.cylinder(P(uc, -0.36, 0.40), P(uc, 0.06, 0.40), r, 'Cast', n=16)
        p.cylinder(P(uc, -0.38, 0.40), P(uc, -0.36, 0.40), r * 0.8, 'CastDark', n=16)
        bx(p, ax - 0.16, ax + 0.16, 0.06, 0.30, z0 + 0.24, z0 + 0.56 if front else z0 + 0.50, 'Cast')   # gearbox
        p.cylinder(P(ax, 0.30, HUB_H), P(ax, 0.34, HUB_H), 0.07, 'CastDark', n=14)
        p.cylinder(P(ax, -0.36, HUB_H), P(ax, -0.40, HUB_H), 0.07, 'CastDark', n=14)
        if front:                                                                   # inverter + cooling pipes
            bx(p, uc - 0.17, uc + 0.17, -0.34, 0.04, z0 + 0.56, z0 + 0.66, 'CastDark')
            for k in range(4):
                bx(p, uc - 0.16 + 0.09 * k, uc - 0.12 + 0.09 * k, -0.33, 0.03, z0 + 0.66, z0 + 0.68, 'CastDark')
            p.sweep([P(uc - 0.2, -0.10, 0.60), P(uc - 0.30, -0.10, 0.62), P(uc - 0.40, -0.05, 0.45)],
                    K.circle(0.018, 8), 'Black', side=(0, 1, 0))
        # half shafts, hubs / knuckles, discs, calipers
        for sy in (1, -1):
            y_in = 0.34 if sy > 0 else -0.40
            p.cylinder(P(ax, y_in, HUB_H), P(ax, sy * 0.66, HUB_H), 0.024, 'DarkSteel', n=10)
            p.cylinder(P(ax, sy * 0.58, HUB_H), P(ax, sy * 0.64, HUB_H), 0.045, 'Rubber', n=12)  # CV boot
            p.lathe([(sy * 0.66, 0.0), (sy * 0.66, 0.08), (sy * 0.70, 0.085)], 12, 'Cast',
                    center=(ax, 0, z0 + HUB_H), axis='Y', cap0=False, cap1=False)
            p.cylinder(P(ax, sy * 0.715, HUB_H), P(ax, sy * 0.745, HUB_H), 0.155, 'Disc', n=18)
            p.cylinder(P(ax, sy * 0.745, HUB_H), P(ax, sy * 0.775, HUB_H), 0.065, 'Disc', n=14)
            bx(p, ax - sgn * 0.02 - 0.06, ax - sgn * 0.02 + 0.06, sy * 0.70, sy * 0.76, z0 + HUB_H + 0.08,
               z0 + HUB_H + 0.17, 'Spring')                                                 # caliper
            # lower control arm (wishbone) from the subframe to the knuckle
            p.sweep([P(ax - 0.20, sy * 0.46, 0.24), P(ax, sy * 0.66, HUB_H - 0.08), P(ax + 0.20, sy * 0.46, 0.24)],
                    K.rrect(0.05, 0.03, 0.008, 1), 'Subframe', side=(0, 0, 1))
            if front:                                                                    # McPherson strut
                top = P(ax, sy * 0.58, 0.86)
                p.cylinder(P(ax, sy * 0.66, HUB_H + 0.06), top, 0.028, 'DarkSteel', n=12)
                p.cylinder(P(ax, sy * 0.64, 0.52), P(ax, sy * 0.60, 0.76), 0.042, 'Black', n=12)
                p.lathe([(z0 + 0.55 + 0.026 * k, 0.078 if k % 2 == 0 else 0.052) for k in range(9)], 10, 'Spring',
                        center=(ax, sy * 0.615, 0), axis='Z')
                p.cylinder(P(ax, sy * 0.58, 0.83), top, 0.085, 'CastDark', n=16)              # top mount
            else:                                                                        # coil spring + damper
                p.lathe([(z0 + 0.30 + 0.03 * k, 0.072 if k % 2 == 0 else 0.048) for k in range(9)], 10, 'Spring',
                        center=(ax + 0.10, sy * 0.52, 0), axis='Z')
                p.cylinder(P(ax - 0.14, sy * 0.60, HUB_H - 0.04), P(ax - 0.16, sy * 0.56, 0.74), 0.03, 'Black', n=12)
                p.cylinder(P(ax - 0.16, sy * 0.56, 0.74), P(ax - 0.16, sy * 0.56, 0.78), 0.05, 'CastDark', n=12)

    def battery(p):
        u0, u1, w, h0, h1 = -0.92, 0.88, 0.64, 0.17, 0.31
        pts = K.rrect(u1 - u0, 2 * w, 0.08, 3, cx=(u0 + u1) / 2)
        p.extrude(pts, 'Z', z0 + h0, z0 + h1 - 0.02, 'Battery')
        bx(p, u0 - 0.03, u1 + 0.03, -w - 0.03, w + 0.03, z0 + h1 - 0.03, z0 + h1 - 0.015, 'Battery')  # flange
        bx(p, u0 + 0.04, u1 - 0.04, -w + 0.04, w - 0.04, z0 + h1 - 0.02, z0 + h1, 'Battery')            # lid
        for k in range(1, 6):                                                    # stiffening ribs underneath
            u = u0 + (u1 - u0) * k / 6
            bx(p, u - 0.012, u + 0.012, -w + 0.03, w - 0.03, z0 + h0 - 0.012, z0 + h0, 'Battery')
        bx(p, u1, u1 + 0.10, -0.22, 0.10, z0 + 0.20, z0 + 0.29, 'CastDark')       # HV connector box
        for yy in (-0.16, -0.06):                                                # HV cables to the front unit
            p.sweep([P(u1 + 0.10, yy, 0.25), P(u1 + 0.18, yy, 0.27), P(AX_F - 0.30, yy, 0.40),
                     P(AX_F - 0.20, yy, 0.58)], K.circle(0.016, 8), 'HV', side=(0, 1, 0))
        for yy in (0.10, 0.18):                                                  # and to the rear unit
            p.sweep([P(u0, yy, 0.24), P(u0 - 0.10, yy, 0.26), P(AX_R + 0.15, yy, 0.40)],
                    K.circle(0.014, 8), 'HV', side=(0, 1, 0))
    return mk('Powertrain', lambda p: (axle_module(p, AX_F, True), axle_module(p, AX_R, False), battery(p)), 0.002)


# =============================================================================
# overhead-conveyor body hanger
# =============================================================================

def build_hanger():
    zp = BODY_Z + 0.19                       # pad top = the sill underside

    def f(p):
        for sx in (1, -1):                                              # trolleys on the rail
            x = sx * 1.25
            for sy in (1, -1):
                bx(p, x - 0.22, x + 0.22, sy * 0.068, sy * 0.088, RAIL_Z - 0.10, RAIL_Z + 0.15, 'Yellow')  # side plate
                for dx in (-0.14, 0.14):
                    p.cylinder((x + dx, sy * 0.014, RAIL_Z + 0.06), (x + dx, sy * 0.055, RAIL_Z + 0.06), 0.045,
                               'Black', n=14)
                    p.cylinder((x + dx, sy * 0.055, RAIL_Z + 0.06), (x + dx, sy * 0.068, RAIL_Z + 0.06), 0.012,
                               'DarkSteel', n=8)
            bx(p, x - 0.22, x + 0.22, -0.088, 0.088, RAIL_Z - 0.14, RAIL_Z - 0.10, 'Yellow')     # yoke
            bx(p, x - 0.05, x + 0.05, -0.04, 0.04, RAIL_Z - 0.32, RAIL_Z - 0.14, 'Yellow')     # suspension link
        p.cylinder((1.25, -0.088, RAIL_Z + 0.06), (1.25, -0.20, RAIL_Z + 0.06), 0.07, 'Cast', n=16)   # drive
        bx(p, 1.10, 1.40, 0.088, 0.11, RAIL_Z + 0.06, RAIL_Z + 0.12, 'Black')              # current collector
        bx(p, -1.55, 1.55, -0.08, 0.08, RAIL_Z - 0.46, RAIL_Z - 0.32, 'Yellow')            # load bar
        for sx in (1, -1):
            x = sx * PAD_X
            bx(p, x - 0.07, x + 0.07, -1.24, 1.24, RAIL_Z - 0.58, RAIL_Z - 0.46, 'Yellow')  # cross bar
            for sy in (1, -1):
                y = sy * 1.17
                bx(p, x - 0.06, x + 0.06, y - 0.05, y + 0.05, zp - 0.13, RAIL_Z - 0.46, 'Yellow')   # post
                bx(p, x - 0.06, x + 0.06, sy * 0.68, y + sy * 0.05, zp - 0.13, zp - 0.04, 'Yellow')  # arm
                bx(p, x - 0.07, x + 0.07, sy * (PAD_Y - 0.06), sy * (PAD_Y + 0.06), zp - 0.04, zp, 'Rubber')  # pad
                bx(p, x - 0.05, x + 0.05, sy * 0.68, sy * 0.70, zp - 0.04, zp + 0.05, 'Yellow')     # side stop
                # corner gusset between post and cross bar
                p.sweep([(x, y - sy * 0.04, RAIL_Z - 0.70), (x, y - sy * 0.25, RAIL_Z - 0.56)],
                        K.rrect(0.05, 0.05, 0.006, 1), 'Yellow', side=(1, 0, 0))
    return mk('Hanger', f, 0.004)


# =============================================================================
# assembly, bake, LODs, rig, export
# =============================================================================

LOD_PLAN = {'Body': (0.40, 0.12), 'Lift': (0.40, 0.12), 'Powertrain': (0.35, 0.08), 'Hanger': (0.45, 0.15)}
LOD_PLAN.update(SP.BEACON_LODS)
TEXEL_WEIGHTS = {'Body': 0.45, 'Lift': 0.8, 'Powertrain': 1.5, 'Hanger': 0.7, 'Beacon': 1.2,
                 'Lamp_Green': 1.2, 'Lamp_Amber': 1.2, 'Lamp_Red': 1.2}
BEACON_BASE = (2.36, -2.55, 1.90)
NODES = {'Body': ((0, 0, 0), NAME), 'Hanger': ((0, 0, RAIL_Z), NAME), 'BodySocket': ((0, 0, BODY_Z), 'Hanger'),
         'Lift': ((0, 0, PLAT_Z), NAME), 'PowertrainSocket': ((0, 0, PT_Z), 'Lift'),
         'Powertrain': ((0, 0, PT_Z), 'Lift'), 'Place_Staff_Work_0': ((0, -1.85, 0), NAME)}
NODES.update(SP.beacon_nodes(BEACON_BASE, NAME))
YAWED = ('BodySocket', 'PowertrainSocket')


def build_station():
    build_materials()
    objs = [build_body(), build_lift(), build_powertrain(), build_hanger()]
    bo, lamps, _ = SP.build_beacon(MATS, BEACON_BASE, post=0.20)
    objs += SP.name_beacon(bo, lamps)
    return objs


def lod_report(lods, label):
    print(f'[{label}] triangles per LOD (renderers):')
    for lvl in range(3):
        obs = [ls[lvl] for ls in lods.values() if len(ls) > lvl]
        print(f'    LOD{lvl}  {sum(K.tri_count(o) for o in obs):>7}  ({len(obs)})')


def export_station(lods):
    root = SP.rig(lods, NAME, NODES)
    for n in YAWED:
        bpy.data.objects[n].rotation_euler.z = BODY_YAW
    bpy.context.view_layer.update()
    K.export_fbx(root, os.path.join(OUT_DIR, NAME + '.fbx'), turn=SP.STATION_TURN)
    return root


def export_powertrain(lods):
    """The drivetrain as an item (kit piece, vehicle frame): copies of the Powertrain LOD meshes moved to the
    fixture plane and turned so the car's nose (authored +X) is the kit's +Y (Unity +Z)."""
    T = Matrix.Rotation(pi / 2, 4, 'Z') @ Matrix.Translation((0, 0, -PT_Z))
    meshes = []
    for i, src in enumerate(lods['Powertrain']):
        c = src.copy()
        c.data = src.data.copy()
        bpy.context.scene.collection.objects.link(c)
        c.parent = None
        c.matrix_world = src.matrix_world.copy()
        c.data.transform(c.matrix_world)
        c.matrix_world = Matrix.Identity(4)
        c.data.transform(T)
        meshes.append(c)
    pc = KM.Piece('Powertrain', 'fixed', {None: meshes}, levels=3)
    pc.meshes[None] = meshes
    print(f'[{NAME}] Powertrain piece: ' + ' / '.join(str(K.tri_count(m)) for m in meshes) + ' tris (1 renderer)')
    for o in bpy.data.objects:                       # free the exported names for the piece
        if o.name.startswith('Powertrain') and o not in meshes:
            o.name = o.name + '_Station'
    for i, m in enumerate(meshes):
        m.name = m.data.name = f'Powertrain_LOD{i}'
    KM.rotate_to_export([pc])
    root = KM.rig(pc)
    root.name = 'Powertrain'
    K.export_fbx(root, os.path.join(OUT_DIR, 'Powertrain.fbx'))
    root.name = 'Powertrain_Piece'
    return pc


# =============================================================================
# previews (render-only copies of the station's LOD meshes, posed)
# =============================================================================

def car_body_proxy(coll):
    """A CarBody from build/CarBody.blend, hung on the BodySocket (previews only); None when not built."""
    blend = os.path.join(BUILD_DIR, 'CarBody.blend')
    if not os.path.exists(blend):
        return None
    with bpy.data.libraries.load(blend, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n == 'CarBody_LOD0']
    if not dst.objects:
        return None
    ob = dst.objects[0]
    coll.objects.link(ob)
    ob.parent = None
    # CarBody.blend holds the meshes after its export turn (authored kit frame turned 180 deg): undo it, then
    # turn the nose (kit +Y) to the flow (+X) and hang it at the body socket.
    ob.matrix_world = (Matrix.Translation((0, 0, BODY_Z)) @ Matrix.Rotation(-pi / 2, 4, 'Z') @
                       Matrix.Rotation(pi, 4, 'Z'))
    ob.hide_render = False
    return ob


def pose_copy(lods, level, lift, coll, hide=()):
    out = []
    for node, meshes in lods.items():
        if node in hide:
            continue
        m = meshes[min(level, len(meshes) - 1)]
        c = m.copy()
        coll.objects.link(c)
        c.parent = None
        W = m.matrix_world.copy()
        if node in ('Lift', 'Powertrain'):
            W = Matrix.Translation((0, 0, lift)) @ W
        c.matrix_world = W
        c.hide_render = False
        out.append(c)
    return out


def preview_renders(lods, quick, look=False):
    scene = bpy.context.scene
    for o in list(scene.objects):
        o.hide_render = True
    KM.studio(scene, k=2.4, floor=60)
    spp = 32 if quick else 128
    res = (1100, 760) if quick else (1800, 1240)
    out = lambda n: os.path.join(PREVIEW_DIR, f'marriage_{n}.png')        # noqa: E731
    c0 = K.collection('Prev_Down')
    pose_copy(lods, 0, 0.0, c0)
    car = car_body_proxy(c0)
    KM.scale_figure(c0, (0.6, -1.75, 0.0), 0.0)
    hero = ((7.2, -8.4, 4.6), (0.0, 0.0, 1.7), 30)
    KM.render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Under', (3.4, -4.2, 0.9), (0.4, 0.0, 1.0), 28), out('under'), res, spp)
    if look:
        return
    c0.hide_render = True
    c1 = K.collection('Prev_Up')
    pose_copy(lods, 0, STROKE, c1)
    if car:
        c = car.copy()
        c1.objects.link(c)
        c.hide_render = False
    KM.render(scene, KM.camera(scene, 'Cam_Married', (-6.5, -7.0, 2.6), (0.0, 0.0, 1.6), 32), out('married'), res,
              spp)
    c1.hide_render = True
    c2 = K.collection('Prev_Empty')
    pose_copy(lods, 0, 0.0, c2)
    KM.render(scene, KM.camera(scene, 'Cam_Empty', (5.5, -6.0, 3.2), (0.0, 0.0, 1.2), 30), out('empty'), res, spp)
    c2.hide_render = True
    for lvl in (1, 2):
        c = K.collection(f'Prev_LOD{lvl}')
        pose_copy(lods, lvl, 0.0, c)
        KM.render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 690), spp)
        c.hide_render = True


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--no-render', action='store_true')
    ap.add_argument('--look', action='store_true', help='render the source materials, no bake / export')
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
    objs = build_station()
    if args.look:
        preview_renders({o.name: [o] for o in objs}, True, look=True)
        return
    K.atlas_unwrap(objs, margin=0.003, weights=TEXEL_WEIGHTS)
    scene.world = bpy.data.worlds.new('BakeWorld')
    scene.world.light_settings.distance = 0.4
    paths = K.bake_texture_set(objs, OUT_DIR, NAME, args.bake, args.save)
    K.assign_single_material(objs, K.make_runtime_material(NAME, paths))
    lods = SP.build_lods(objs, LOD_PLAN)
    lod_report(lods, NAME)
    export_station(lods)
    export_powertrain(lods)
    blend = os.path.join(BUILD_DIR, NAME + '.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend, copy=True)
    if not args.no_render:
        preview_renders(lods, args.quick)
    print(f'[{NAME}] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
