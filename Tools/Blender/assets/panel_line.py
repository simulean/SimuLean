"""
SimuLean kit: a shipyard's flat panel line, built from pieces that tile, so one kit makes a line of any width, any number of
stations and any number of heads.  Generic design, no brands.  One FBX per piece, one shared atlas (PanelLine.mat).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/panel_line.py -- [--bake 4096] [--save 2048] [--quick] [--out DIR]
    ... -- --look [--quick] [--only wide,small,join,mount,weld]     previews of two whole lines, no bake, and the spec check

Frame (authored): +X the flow, +Y across the line, +Z up (Unity +X, +Z, +Y; exported turned 180 deg); floor z = 0; metres.
Sizes: specs/PanelLine.json.  Seams and stiffeners lie across the flow, so
every station has the same portal (two legs and a girder across) and only its heads differ:

PortalLeg     one side of a portal: two posts on a sill (the opening lets a profile through), wheel boxes, hazard bands;
              turned 180 deg about Z for the other side
Girder        segment 2 m, tiles across the line; GirderEnd closes it over a leg
FloorRail     segment 2 m (authored along Y; laid along the flow), for the portals that travel
ClampBeam     segment 2 m across: the pressing beam over a seam and the backing beam under it (one-side butt welding)
SeamHead      plate joining: carriage with flux hopper, wire spools and two torches in line
MarkHead      marking and cutting: slim carriage with a cutting torch and a marker
PressHead     stiffener mounting: a cylinder and a gripper on the profile; one every few metres of girder
FilletHead    stiffener welding: a double torch, one on each side of a stiffener
ClampHanger   the cylinders that hold the clamping beams, at the legs, clear of the travelling head

Not modelled here, because SimuLean has them: the roller bed and the profile feed (UnityRollerConveyor, several side by side),
the web welding robot (IndustrialRobot, ceiling mount).  The previews draw stand-ins for them, and a plain desk (STAND_INS).
"""

import argparse
import os
import sys
import time
from math import cos, pi, radians, sin

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
from mathutils import Matrix, Vector        # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_look as LK                  # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_library import library_dir    # noqa: E402
from simulean_kit import Part, finish       # noqa: E402

NAME = 'PanelLine'
BUILD_DIR = os.path.join(KIT, 'build')
BED = 0.80                      # roller tops
GU, GH, GW = 3.00, 0.90, 0.70   # girder: underside, height, width
FACE = GW / 2                   # the girder's front face (towards +X), where the heads ride
LEG_X = 1.05                    # a leg's posts at +/- LEG_X along the flow
MATS = {}


def build_materials():
    MATS.update({
        'Blue': M.paint('Blue', (0.05, 0.17, 0.38), rough=0.42, wear=0.5, dirt=0.6),
        'Light': M.paint('Light', (0.62, 0.64, 0.65), rough=0.42, wear=0.4, dirt=0.6),
        'Grey': M.paint('Grey', (0.20, 0.21, 0.22), rough=0.5, wear=0.6, dirt=0.8),
        'Yellow': M.paint('Yellow', (0.80, 0.52, 0.02), rough=0.4, wear=0.5, dirt=0.6),
        'Hazard': M.paint('Hazard', (0.80, 0.52, 0.02), rough=0.4, wear=0.6,
                          color_fn=M.hazard_fn((0.80, 0.52, 0.02), width=0.10, axis=('x', 'z'))),
        'Steel': M.dark_steel('Steel', color=(0.36, 0.36, 0.37), rough=0.32, metal=0.95),
        'Dark': M.dark_steel('Dark'),
        'Rubber': M.rubber('Rubber'),
        'Copper': M.dark_steel('Copper', color=(0.55, 0.24, 0.10), rough=0.3, metal=0.95),
        'Galv': M.galvanised('Galv'),
        'Plate': M.paint('Plate', (0.30, 0.12, 0.075), rough=0.62, wear=0.4, dirt=0.7),
        'Seam': M.dark_steel('Seam', color=(0.10, 0.09, 0.085), rough=0.5, metal=0.6),
        'Chalk': M.paint('Chalk', (0.80, 0.80, 0.74), rough=0.85, wear=0.1, dirt=0.2),
        'Screen': M.paint('Screen', (0.03, 0.10, 0.16), rough=0.15, wear=0.0, dirt=0.1),
        'Red': M.paint('Red', (0.55, 0.03, 0.02), rough=0.35, wear=0.1, dirt=0.2),
    })


def mk(name, fn, bevel=0.008):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40, check=False)
    return ob


# =============================================================================
# pieces
# =============================================================================

def roller_bed():
    def f(p):
        p.box((1.0, 0, BED - 0.36), (2.0, 0.24, 0.14), 'Grey')                       # support beam along the flow
        p.box((1.0, 0, (BED - 0.43) / 2), (0.16, 0.20, BED - 0.43), 'Grey')
        p.box((1.0, 0, 0.012), (0.36, 0.40, 0.024), 'Grey')
        for x in (0.5, 1.5):
            p.cylinder((x, -0.62, BED - 0.11), (x, 0.62, BED - 0.11), 0.11, 'Steel', n=16)
            p.cylinder((x, -0.74, BED - 0.11), (x, 0.74, BED - 0.11), 0.03, 'Dark', n=8)
            for s in (-1, 1):
                p.box((x, s * 0.68, BED - 0.17), (0.20, 0.05, 0.24), 'Blue')          # bearing plates
            p.box((x, 0, BED - 0.27), (0.12, 1.42, 0.05), 'Blue')
    return [mk('RollerBed', f, 0.004)]


def portal_leg():
    """The leg at y = 0; the line is on its -Y side."""
    def f(p):
        p.box((0, 0, 0.40), (2 * LEG_X + 0.9, 0.42, 0.34), 'Blue')                   # sill
        for s in (-1, 1):
            p.box((s * (LEG_X + 0.18), 0, 0.20), (0.62, 0.34, 0.26), 'Hazard')        # wheel boxes
            for dx in (-0.16, 0.16):
                p.cylinder((s * (LEG_X + 0.18) + dx, -0.06, 0.13), (s * (LEG_X + 0.18) + dx, 0.06, 0.13), 0.12, 'Steel', n=18)
            p.box((s * (LEG_X + 0.54), 0, 0.30), (0.10, 0.20, 0.16), 'Rubber')        # bumpers
            p.box((s * LEG_X, 0, (0.57 + GU - 0.5) / 2), (0.32, 0.36, GU - 0.5 - 0.57), 'Blue')
            p.box((s * LEG_X, 0, 0.63), (0.44, 0.48, 0.12), 'Blue')
            rib = [(s * (LEG_X - 0.16), GU - 0.5), (s * (LEG_X - 0.16), GU - 1.0), (s * (LEG_X - 0.66), GU - 0.5)]
            p.extrude(rib if s > 0 else rib[::-1], 'Y', -0.10, 0.10, 'Blue')          # haunches
        p.box((0, 0, GU - 0.27), (2 * LEG_X + 0.34, 0.44, 0.46), 'Blue')              # head beam under the girder
        p.box((0, 0, GU - 0.02), (GW + 0.3, 0.60, 0.04), 'Steel')
        p.box((LEG_X, 0.38, 1.35), (0.55, 0.36, 1.30), 'Light')                       # drive cabinet
        p.box((LEG_X, 0.565, 1.55), (0.36, 0.01, 0.24), 'Screen')
        p.box((LEG_X, 0.565, 1.15), (0.44, 0.01, 0.40), 'Grey')
        for k in range(9):                                                           # ladder on the other post
            p.box((-LEG_X, 0.34, 0.85 + k * 0.28), (0.40, 0.03, 0.03), 'Yellow')
        for s in (-1, 1):
            p.box((-LEG_X + s * 0.21, 0.34, 2.05), (0.04, 0.05, 2.9), 'Yellow')
            p.box((-LEG_X + s * 0.21, 0.26, 1.2), (0.03, 0.18, 0.03), 'Yellow')
        for k, m in enumerate(('Red', 'Yellow', 'Dark')):                            # beacon
            p.cylinder((LEG_X, 0.30, GU + 0.02 + k * 0.10), (LEG_X, 0.30, GU + 0.11 + k * 0.10), 0.045, m, n=14)
        p.cylinder((LEG_X, 0.30, GU - 0.5), (LEG_X, 0.30, GU + 0.02), 0.02, 'Dark', n=8)
    return [mk('PortalLeg', f, 0.012)]


def girder():
    def f(p):
        p.box((0, 1.0, GU + GH / 2), (GW, 2.0, GH), 'Blue')
        for z in (GU + 0.16, GU + GH - 0.16):                                        # rails of the heads, front face
            p.box((FACE + 0.03, 1.0, z), (0.06, 2.0, 0.07), 'Steel')
        p.box((FACE + 0.012, 1.0, GU + GH / 2), (0.024, 2.0, 0.05), 'Dark')           # rack
        p.box((-FACE - 0.13, 1.0, GU + GH - 0.10), (0.24, 2.0, 0.03), 'Galv')         # cable tray behind
        p.box((-FACE - 0.245, 1.0, GU + GH - 0.05), (0.012, 2.0, 0.12), 'Galv')
        p.box((-FACE - 0.13, 1.0, GU + GH - 0.045), (0.15, 2.0, 0.08), 'Rubber')
        p.box((-FACE - 0.012, 1.0, GU + 0.35), (0.024, 0.08, 0.6), 'Blue')            # web stiffener
    return [mk('Girder', f, 0.0)]


def girder_end():
    def f(p):
        p.box((0, 0.20, GU + GH / 2), (GW, 0.40, GH), 'Blue')
        p.box((0, 0.42, GU + GH / 2), (GW + 0.08, 0.04, GH + 0.08), 'Hazard')
        p.box((FACE + 0.10, 0.30, GU + GH - 0.16), (0.16, 0.10, 0.14), 'Rubber')
    return [mk('GirderEnd', f)]


def floor_rail():
    def f(p):
        p.box((0, 1.0, 0.004), (0.26, 2.0, 0.008), 'Dark')
        p.box((0, 1.0, 0.012), (0.07, 2.0, 0.016), 'Steel')
        for y in (0.25, 0.75, 1.25, 1.75):
            for s in (-1, 1):
                p.box((s * 0.09, y, 0.016), (0.06, 0.08, 0.02), 'Grey')
    return [mk('FloorRail', f, 0.0)]


def clamp_beam():
    def f(p):
        p.box((-0.30, 1.0, BED + 0.42), (0.22, 2.0, 0.34), 'Yellow')                  # pressing beams, either side of the seam
        p.box((0.30, 1.0, BED + 0.42), (0.22, 2.0, 0.34), 'Yellow')
        for x in (-0.30, 0.30):
            p.box((x, 1.0, BED + 0.05), (0.10, 2.0, 0.05), 'Rubber')
            for y in (0.25, 0.75, 1.25, 1.75):
                p.cylinder((x, y, BED + 0.06), (x, y, BED + 0.26), 0.045, 'Steel', n=12)
        p.box((0, 1.0, BED - 0.40), (0.60, 2.0, 0.44), 'Grey')                        # backing beam under the seam
        p.box((0, 1.0, BED - 0.10), (0.16, 2.0, 0.14), 'Copper')
        p.box((0, 1.0, 0.10), (0.44, 0.24, 0.20), 'Grey')
    return [mk('ClampBeam', f, 0.0)]


def hanger():
    """From the girder down to the clamping beams, one near each leg."""
    def f(p):
        for x in (-0.30, 0.30):
            p.cylinder((x, 0, BED + 0.55), (x, 0, GU - 0.55), 0.05, 'Steel', n=14)
            p.cylinder((x, 0, GU - 0.95), (x, 0, GU), 0.09, 'Light', n=16)
    return [mk('ClampHanger', f)]


def carriage(p, w, mat='Light'):
    """The plate and wheels a head rides on, on the girder's front face."""
    p.box((FACE + 0.12, 0, GU + GH / 2), (0.08, w, GH - 0.02), mat)
    for y in (-w / 2 + 0.09, w / 2 - 0.09):
        for z in (GU + 0.07, GU + GH - 0.07):
            p.cylinder((FACE + 0.02, y, z), (FACE + 0.08, y, z), 0.05, 'Steel', n=12)


def spool(p, c, r=0.17):
    p.lathe([(-0.06, r), (-0.045, r), (-0.045, r * 0.8), (0.045, r * 0.8), (0.045, r), (0.06, r)], 22, 'Dark',
            center=c, axis='Y', mats=['Dark', 'Dark', 'Copper', 'Dark', 'Dark'])


def seam_head():
    def f(p):
        carriage(p, 1.10)
        x = FACE + 0.42
        p.box((x, 0, GU + 0.50), (0.52, 0.90, 0.70), 'Light')
        p.box((x + 0.265, -0.15, GU + 0.58), (0.01, 0.36, 0.26), 'Screen')
        for y in (-0.24, 0.24):
            spool(p, (x, y, GU + 1.06), 0.19)
            p.box((x, y - 0.09, GU + 0.95), (0.05, 0.03, 0.30), 'Dark')
        arm = 0.0                                                                    # back over the seam, x = 0
        p.box((x, 0, GU - 0.30), (0.16, 0.30, 0.95), 'Grey')
        p.box(((x + arm) / 2, 0, GU - 0.70), (x - arm + 0.12, 0.24, 0.16), 'Grey')
        p.box((arm, 0, GU - 0.95), (0.18, 0.70, 0.40), 'Light')
        for y in (-0.18, 0.10):
            p.cylinder((arm, y, GU - 1.15), (arm, y * 0.8, BED + 0.16), 0.035, 'Copper', n=14)
            p.cylinder((arm, y * 0.8, BED + 0.16), (arm, y * 0.78, BED + 0.03), 0.016, 'Steel', n=10)
        p.lathe([(BED + 1.36, 0.17), (BED + 0.95, 0.17), (BED + 0.72, 0.05), (BED + 0.10, 0.04)], 20, 'Yellow',
                center=(arm, 0.42, 0), axis='Z')                                      # flux hopper
        p.box((arm, 0.42, GU - 0.80), (0.20, 0.10, 0.12), 'Grey')
        p.sweep([(x, -0.45, GU + 0.4), (x - 0.05, -0.72, GU - 0.1), (arm + 0.05, -0.5, GU - 0.75), (arm, -0.25, GU - 0.85)],
                K.circle(0.035, 10), 'Rubber')
    return [mk('SeamHead', f, 0.006)]


def mark_head():
    def f(p):
        carriage(p, 0.60)
        x = FACE + 0.30
        p.box((x, 0, GU + 0.42), (0.28, 0.46, 0.66), 'Light')
        p.box((x, 0, GU - 0.55), (0.12, 0.16, 1.50), 'Steel')                         # the lift
        p.box((x + 0.02, 0, GU - 1.20), (0.20, 0.44, 0.18), 'Yellow')
        p.cylinder((x + 0.02, -0.12, GU - 1.28), (x + 0.02, -0.12, BED + 0.10), 0.05, 'Dark', n=14)
        p.cylinder((x + 0.02, -0.12, BED + 0.10), (x + 0.02, -0.12, BED + 0.04), 0.025, 'Copper', n=12)
        p.cylinder((x + 0.02, 0.13, GU - 1.28), (x + 0.02, 0.13, BED + 0.28), 0.035, 'Red', n=12)
        p.sweep([(x + 0.1, 0.1, GU + 0.7), (x + 0.32, 0.1, GU + 0.2), (x + 0.28, 0, GU - 0.7), (x + 0.05, -0.1, GU - 1.1)],
                K.circle(0.03, 10), 'Rubber')
    return [mk('MarkHead', f, 0.006)]


def press_head():
    def f(p):
        carriage(p, 0.56, 'Yellow')
        x = FACE + 0.32
        p.box((x, 0, GU + 0.35), (0.34, 0.40, 0.80), 'Yellow')
        p.cylinder((x, 0, GU + 0.72), (x, 0, GU + 1.15), 0.11, 'Light', n=18)
        p.cylinder((x, 0, GU - 0.05), (x, 0, GU - 1.05), 0.06, 'Steel', n=16)
        for y in (-0.14, 0.14):
            p.cylinder((x, y, GU), (x, y, GU - 0.95), 0.025, 'Steel', n=10)
        p.box((x, 0, GU - 1.12), (0.34, 0.44, 0.18), 'Grey')
        for s in (-1, 1):                                                             # jaws on the profile's web
            p.box((x + s * 0.085, 0, BED + 0.42), (0.05, 0.30, GU - 1.20 - BED - 0.28), 'Dark')
            p.box((x + s * 0.045, 0, BED + 0.20), (0.05, 0.26, 0.12), 'Steel')
        for s in (-1, 1):
            p.cylinder((x + s * 0.24, 0.20, GU - 1.15), (x + s * 0.10, 0.20, BED + 0.06), 0.02, 'Copper', n=10)   # tack torches
    return [mk('PressHead', f, 0.006)]


def fillet_head():
    def f(p):
        carriage(p, 0.50)
        x = FACE + 0.30
        p.box((x, 0, GU + 0.40), (0.30, 0.40, 0.62), 'Light')
        spool(p, (x, 0, GU + 0.92), 0.16)
        p.box((x, 0, GU - 0.50), (0.11, 0.14, 1.30), 'Steel')
        p.box((x, 0, GU - 1.10), (0.46, 0.24, 0.16), 'Blue')
        for s in (-1, 1):
            p.box((x + s * 0.21, 0, GU - 1.30), (0.07, 0.14, 0.36), 'Grey')
            p.cylinder((x + s * 0.21, 0, GU - 1.45), (x + s * 0.13, 0, BED + 0.20), 0.032, 'Dark', n=12)
            p.cylinder((x + s * 0.13, 0, BED + 0.20), (x + s * 0.045, 0, BED + 0.04), 0.022, 'Copper', n=12)
            p.sweep([(x + s * 0.12, 0.1, GU + 0.6), (x + s * 0.34, 0.12, GU), (x + s * 0.32, 0.06, GU - 0.9), (x + s * 0.21, 0, GU - 1.15)],
                    K.circle(0.022, 8), 'Rubber')
    return [mk('FilletHead', f, 0.006)]


def robot_head():
    def f(p):
        carriage(p, 0.90)
        x = FACE + 0.62
        p.box((FACE + 0.42, 0, GU + 0.30), (0.62, 0.60, 0.40), 'Light')
        p.cylinder((x, 0, GU + 0.10), (x, 0, GU - 0.18), 0.20, 'Grey', n=22)
        p.cylinder((x, 0, GU - 0.18), (x, 0, GU - 0.42), 0.17, 'Yellow', n=22)
        a, b, c, d = (x, 0, GU - 0.40), (x + 0.42, 0, GU - 0.95), (x + 0.10, 0, GU - 1.50), (x + 0.12, 0, GU - 1.78)
        for q, r in ((a, 0.15), (b, 0.13), (c, 0.09)):
            p.cylinder((q[0], -0.15, q[2]), (q[0], 0.15, q[2]), r, 'Grey', n=20)
        p.sweep([a, b], K.rrect(0.20, 0.18, 0.05), 'Yellow')
        p.sweep([b, c], K.rrect(0.15, 0.14, 0.04), 'Yellow')
        p.cylinder(c, d, 0.05, 'Dark', n=14)
        p.sweep([d, (x + 0.12, 0, GU - 1.86), (x + 0.22, 0, GU - 1.96)], K.circle(0.022, 10), 'Copper')
        spool(p, (FACE + 0.42, 0, GU + 0.72), 0.18)
    return [mk('RobotHead', f, 0.006)]


def profile_table():
    def f(p):
        p.box((0, 1.0, 0.45), (2.4, 0.16, 0.12), 'Blue')
        for x in (-1.05, 1.05):
            p.box((x, 1.0, 0.20), (0.12, 0.12, 0.40), 'Blue')
            p.box((x, 1.0, 0.01), (0.26, 0.26, 0.02), 'Blue')
        p.cylinder((-1.0, 1.0, 0.60), (1.0, 1.0, 0.60), 0.07, 'Steel', n=14)
        for x in (-1.15, 1.15):
            p.box((x, 1.0, 0.72), (0.06, 0.12, 0.45), 'Yellow')
    return [mk('ProfileTable', f, 0.004)]


def control_desk():
    def f(p):
        p.box((0, 0, 0.45), (0.45, 0.90, 0.90), 'Light')
        p.box((-0.06, 0, 0.99), (0.50, 0.96, 0.06), 'Grey', rot=Matrix.Rotation(radians(-14), 3, 'Y').to_euler())
        p.box((0.17, 0, 1.40), (0.05, 0.62, 0.38), 'Dark')
        p.box((0.142, 0, 1.40), (0.008, 0.56, 0.32), 'Screen')
        p.box((0.17, 0, 1.10), (0.05, 0.08, 0.30), 'Dark')
        p.cylinder((-0.14, 0.32, 1.0), (-0.14, 0.32, 1.08), 0.035, 'Red', n=14)
    return [mk('ControlDesk', f)]


def profile():
    """One metre of a bulb flat along +Y (render only: the line's profiles are items)."""
    def f(p):
        h, t = 0.28, 0.012
        prof = [(-t / 2, 0.0), (t / 2, 0.0), (t / 2, h - 0.05), (t / 2 + 0.032, h - 0.022), (t / 2 + 0.028, h), (-t / 2, h)]
        p.extrude(prof, 'Y', 0.0, 1.0, 'Plate')
    return [mk('Profile', f, 0.0)]


def unit_plate():
    return [mk('UnitPlate', lambda p: p.box((0.5, 0.5, -0.5), (1, 1, 1), 'Plate'), 0.0)]


def unit_line(name, mat):
    return [mk(name, lambda p: p.box((0.5, 0.5, 0.5), (1, 1, 1), mat), 0.0)]


BUILDERS = dict(PortalLeg=portal_leg, Girder=girder, GirderEnd=girder_end, FloorRail=floor_rail,
                ClampBeam=clamp_beam, ClampHanger=hanger, SeamHead=seam_head, MarkHead=mark_head, PressHead=press_head,
                FilletHead=fillet_head)
STAND_INS = dict(RollerBed=roller_bed, RobotHead=robot_head, ProfileTable=profile_table, ControlDesk=control_desk)


# =============================================================================
# a line from its data: the rules the Unity builder follows
# =============================================================================

class Line:
    """width: the panel's side across the line; stations: dicts with kind, length and heads."""

    def __init__(self, kit, coll, width, panel, stations, at=(0.0, 0.0)):
        self.kit, self.coll, self.width, self.panel, self.stations = kit, coll, width, panel, stations
        self.x, self.y = at
        self.span = width + 2.4

    def put(self, piece, x, y, z=0.0, rot=0.0, scale=(1, 1, 1)):
        mtx = Matrix.Translation((self.x + x, self.y + y, z)) @ Matrix.Rotation(rot, 4, 'Z') @ Matrix.Diagonal((*scale, 1))
        for src in self.kit[piece]:
            c = src.copy()
            self.coll.objects.link(c)
            c.matrix_world = mtx
            c.hide_render = False

    def tile(self, piece, x0, x1, y0, y1, along, pitch=2.0):
        """Whole pieces stretched a little to fill a run along 'x' or 'y'."""
        run = (x1 - x0) if along == 'x' else (y1 - y0)
        n = max(1, round(run / pitch))
        k = run / (n * pitch)
        for i in range(n):
            if along == 'x':
                turned = piece == 'FloorRail'
                self.put(piece, x0 + i * pitch * k, y0, rot=-pi / 2 if turned else 0.0, scale=(1, k, 1) if turned else (k, 1, 1))
            else:
                self.put(piece, x0, y0 + i * pitch * k, scale=(1, k, 1))

    def portal(self, x, heads, kind, rails=None):
        h = self.span / 2
        self.put('PortalLeg', x, h)
        self.put('PortalLeg', x, -h, rot=pi)
        self.tile('Girder', x, x, -h, h, 'y')
        self.put('GirderEnd', x, h)
        self.put('GirderEnd', x, -h, scale=(1, -1, 1))
        for y in heads:
            self.put(kind, x, y)
        if rails:
            for s in (-1, 1):
                self.tile('FloorRail', rails[0], rails[1], s * h, 0, 'x')

    def bed(self, x0, x1):
        n = max(1, round(self.width / 2.0))
        for j in range(n):
            self.tile('RollerBed', x0, x1, -self.width / 2 + (j + 0.5) * self.width / n, 0, 'x')

    def draw_panel(self, x0, seams, marks, stiff, webs, upto=None):
        w, l = self.width - 0.4, self.panel
        y0, z = -w / 2, BED + 0.014
        end = l if upto is None else upto
        self.put('UnitPlate', x0, y0, z, scale=(end, w, 0.014))
        n = max(1, round(l / 2.4))
        for i in range(1, n):
            if i * l / n < end and i <= seams:
                self.put('SeamLine', x0 + i * l / n - 0.02, y0, z, scale=(0.04, w, 0.004))
        m = round(l / 0.75)
        for i in range(m):
            x = x0 + (i + 0.5) * l / m
            if i < stiff:
                self.put('Profile', x, y0, z, scale=(1, w, 1))
            elif i < marks:
                self.put('ChalkLine', x, y0, z, scale=(0.02, w, 0.002))
        for i in range(webs):
            y = y0 + (i + 0.5) * w / 6
            self.put('UnitPlate', x0 + 0.3, y, z + 0.80, scale=(l - 0.6, 0.014, 0.80))
            self.put('UnitPlate', x0 + 0.3, y - 0.10, z + 0.814, scale=(l - 0.6, 0.20, 0.014))
        return m

    def build(self, figures=True):
        x = 0.0
        big = 10 ** 6
        for st in self.stations:
            L, kind, heads = st['length'], st['kind'], st.get('heads', 1)
            mid, h, w = x + L / 2, self.span / 2, self.width
            p0 = mid - self.panel / 2
            spread = [-w / 2 + (i + 0.5) * w / heads for i in range(heads)]
            m = round(self.panel / 0.75)
            if kind == 'join':
                self.bed(x, mid - 0.45)
                self.bed(mid + 0.45, x + L)
                self.tile('ClampBeam', mid, mid, -h + 0.45, h - 0.45, 'y')
                for y in (-h + 0.6, h - 0.6):
                    self.put('ClampHanger', mid, y)
                self.portal(mid, spread, 'SeamHead')
                n = max(1, round(self.panel / 2.4))
                pitch = self.panel / n
                w0 = w - 0.4
                for i in (-2, -1, 0, 1):                                              # plates either side of the seam in work
                    self.put('UnitPlate', mid + i * pitch + 0.004, -w0 / 2, BED + 0.014, scale=(pitch - 0.008, w0, 0.014))
                self.put('SeamLine', mid + pitch - 0.02, -w0 / 2, BED + 0.014, scale=(0.04, w0, 0.004))
            else:
                self.bed(x, x + L)
                rails = (x + 0.6, x + L - 0.6)
                if kind == 'mark':
                    self.draw_panel(p0, big, round(m * 0.6), 0, 0)
                    self.portal(p0 + (round(m * 0.6) + 0.5) * self.panel / m - FACE - 0.32, spread, 'MarkHead', rails)
                elif kind == 'mount':
                    k = round(m * 0.5)
                    self.draw_panel(p0, big, m, k, 0)
                    px = p0 + (k - 0.5) * self.panel / m - FACE - 0.32
                    self.portal(px, spread, 'PressHead', rails)
                    y0 = h + 1.2
                    self.tile('ProfileTable', px + 0.67, 0, y0, y0 + w, 'y')
                    for i in range(7):
                        self.put('Profile', px + 0.67 - 0.75 + i * 0.25, y0 + 0.2, 0.67, scale=(1, w - 0.4, 1))
                elif kind == 'weld':
                    self.draw_panel(p0, big, m, m, 0)
                    n = st.get('portals', 1)
                    for j in range(n):
                        k = round(m * (j + 0.7) / (n + 0.4))
                        self.portal(p0 + (k + 0.5) * self.panel / m - FACE - 0.30, spread, 'FilletHead', rails if j == 0 else None)
                elif kind == 'web':
                    self.draw_panel(p0, big, m, m, 6)
                    if heads:
                        self.portal(mid - 1.0, spread, 'RobotHead', rails)
            self.put('ControlDesk', x + 1.6, -h - 1.8, rot=pi / 2)
            if figures:
                KM.scale_figure(self.coll, (self.x + x + 1.6, self.y - h - 2.6, 0), 0.0)
            x += L
        self.length = x


# =============================================================================
# previews
# =============================================================================

WIDE = dict(width=14.8, panel=12.0, stations=[
    dict(kind='join', length=14.0, heads=1), dict(kind='mark', length=16.0, heads=1), dict(kind='mount', length=16.0, heads=4),
    dict(kind='weld', length=16.0, heads=4, portals=2), dict(kind='web', length=16.0, heads=3)])
SMALL = dict(width=8.0, panel=8.0, stations=[
    dict(kind='join', length=10.0, heads=1), dict(kind='mount', length=12.0, heads=2), dict(kind='weld', length=12.0, heads=2)])


SEGMENTS = ('Girder', 'FloorRail', 'ClampBeam')          # tile along authored +Y: one level, never decimated


def pieces_of(kit):
    return [KM.Piece(n, 'segment' if n in SEGMENTS else 'fixed', {None: obs}, levels=1 if n in SEGMENTS else 3,
                     lod={} if n in SEGMENTS else {o.name: (0.45, 0.15) for o in obs}) for n, obs in kit.items()]


def check(kit):
    spec = LK.load_spec(NAME)
    ok = True
    for n, obs in kit.items():
        ok &= LK.check(n, {n: [obs]}, spec=dict(spec['pieces'][n], turn=0))
    return ok


def bake(kit, args, t0):
    out = args.out or library_dir(NAME)
    os.makedirs(out, exist_ok=True)
    pieces = pieces_of(kit)
    old, KM.SLOT = KM.SLOT, 12.0
    try:
        KM.bake_kit(pieces, out, NAME, args.bake, args.save, ao_distance=0.4)
    finally:
        KM.SLOT = old
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        K.export_fbx(KM.rig(pc), os.path.join(out, f'{pc.name}.fbx'))
    os.makedirs(BUILD_DIR, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(args.out or BUILD_DIR, f'{NAME}.blend'))
    print(f'[panel_line] done in {time.time() - t0:.1f}s')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--only', default='')
    args = LK.parse(LK.add_args(ap))
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    build_materials()
    kit = {n: b() for n, b in BUILDERS.items()}
    print('[panel_line] triangles: ' + '  '.join(f'{n} {sum(K.tri_count(o) for o in obs)}' for n, obs in kit.items()))
    if not check(kit):
        sys.exit(1)
    if not args.look:
        if args.quick:
            args.bake, args.save = 1024, 1024
        bake(kit, args, t0)
        return
    out = args.out or os.path.join(KIT, 'previews', 'panel_line')
    os.makedirs(out, exist_ok=True)
    kit.update({n: b() for n, b in STAND_INS.items()})
    kit.update(Profile=profile(), UnitPlate=unit_plate(), SeamLine=unit_line('SeamLine', 'Seam'), ChalkLine=unit_line('ChalkLine', 'Chalk'))
    for obs in kit.values():
        for o in obs:
            o.hide_render = True
    KM.studio(scene, k=13.0, floor=400.0)
    wide = Line(kit, K.collection('Wide'), **WIDE, at=(-39.0, 0.0))
    wide.build()
    small = Line(kit, K.collection('Small'), **SMALL, at=(-17.0, 0.0))
    small.build()
    res, spp = ((1100, 620), 24) if args.quick else ((1920, 1080), 64)
    shots = {
        'wide': (wide, (-14.0, -66.0, 38.0), (-0.5, 1.5, 0.0), 32),
        'small': (small, (-5.0, -36.0, 21.0), (0.0, 0.5, 0.5), 38),
        'join': (wide, (-22.0, -17.0, 8.0), (-32.0, -1.0, 1.2), 32),
        'mount': (wide, (13.0, -17.0, 9.0), (-1.0, -0.5, 1.2), 32),
        'weld': (wide, (28.5, -15.0, 7.5), (15.0, -1.5, 1.4), 32),
    }
    colls = {'Wide': wide.coll, 'Small': small.coll}
    only = set(s for s in args.only.split(',') if s)
    for name, (line, loc, target, lens) in shots.items():
        if only and name not in only:
            continue
        for c in colls.values():
            c.hide_render = c is not line.coll
        KM.render(scene, KM.camera(scene, f'Cam_{name}', loc, target, lens=lens), os.path.join(out, f'{name}.png'), res=res, samples=spp)
    print(f'[panel_line] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
