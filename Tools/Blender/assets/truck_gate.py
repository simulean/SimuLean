"""
SimuLean model: one lane module of an automated container-terminal truck gate.  The scene repeats it N times side by
side at the lane pitch (4.80 m, Unity Z); the canopy deck and its cross beams run from edge to edge of the module so
neighbouring modules join into one canopy.  Generic: no brand, logo or signage text.  One piece, one material / atlas.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/truck_gate.py -- [--look | --baked] [--quick] [--out DIR]
    (neither)  the bake + FBX export (station_parts.station_main): Assets/SimuLean.Unity/Art/Models/TruckGate/

Frame (station frame, README "The model frame"): flow along Unity +X, front on Unity -Z; authored front on -Y,
exported turned 180 deg, so an authored point (x, y, z) lands at Unity (x, z, y).  Pivot = floor centre of the
module.  Sizes: specs/TruckGate.json; the truck's front overhang from specs/TractorUnit.json.

Layout (Unity x along the flow, z across; the module spans x -10 .. 10, z -2.40 .. 2.40)
    Lane        z -2.40 .. 0.90 (3.30 m), asphalt with a stop line before the barrier; the lane's -Z edge meets the
                next module's island.
    Island      z 0.90 .. 2.40 (1.50 m), x -9.5 .. 9.5, 0.15 m kerbs, bull-nosed ends, impact posts at the noses,
                the booth and the kiosk.  It is the driver's side (left in the travel direction).
    Booth       x -2.40 .. -0.20: glazed operator booth with a flat overhanging roof and an AC unit.
    Kiosk       x 2.20, at the kerb: pedestal with screen (centre 2.25 m, cab-over driver's eye), intercom grille,
                call button and card reader, under a hood.
    Barrier     cabinet at x 4.40; the arm (3.30 m, red / white) spans the lane at 1.00 m.
    Light       traffic light at x 4.90 facing the arriving truck (red over green).
    Portal      OCR / camera portal at x -7.00: a post on the island (body) and a truss beam cantilevered over the
                lane (node Portal, underside 5.80 m), three camera heads with illuminators under it, side cameras on
                the post.  Portal2 (node): the two-lane option -- one truss over this lane and the next module's
                (-Z) to a second post on the island two modules over; show it on every second module and hide Portal
                on that module and the one it spans (one portal per two lanes).
    EndIsland   (node) the island that closes the first lane's open -Z side, with its own canopy edge, columns, side
                fascia and drip edge; show it on the first module only.
    Canopy      x -4.50 .. 8.00, underside 5.60 m, on two columns on the island (x -3.50 and 7.00); off-white /
                light grey, 0.90 m deep end fascias with a top return and a drip edge, soffit and standing seams
                every 1.25 m.

Nodes / sockets (Unity axes after the turn; authored in brackets)
    TruckGate (root)  pivot at the floor centre.
    Roof        the canopy deck, beams, fascia and downlights (a camera looking in hides it: hiddenParts); the
                columns stay in the body.
    Barrier     the arm, pivot on its hinge (4.40, 1.00, 1.00); closed it points to Unity -Z across the lane.  It
                raises by turning about local X: localEulerAngles.x from 0 (closed) to +85 (open).
    Light       the two traffic-light lenses (one renderer: tint it red / green with a MaterialPropertyBlock), pivot
                at the housing face (4.765, 2.725, 1.25).
    LaneEntry   (-10, 0, -0.75): where the lane starts (the lane centre line is z -0.75)
    LaneStop    (2.00, 0, -0.75): where a truck's FRONT AXLE stops (the cab door at the kiosk, the bumper 1.0 m short
                of the closed arm)
    LaneExit    (10, 0, -0.75)
"""

import os
import sys
from math import pi, radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
import station_parts as SP                  # noqa: E402
from simulean_kit import Part, rrect, finish  # noqa: E402

NAME = 'TruckGate'
P = L.value(NAME, 'pitch_z')
LEN = L.value(NAME, 'module_length')
LW, IW = L.value(NAME, 'lane_width'), L.value(NAME, 'island_width')
KERB = L.value(NAME, 'kerb_height')
Y_EDGE = -P / 2                             # lane's open edge (authored y = Unity z)
Y_ISL = Y_EDGE + LW                         # island kerb
Y_LANE = (Y_EDGE + Y_ISL) / 2               # lane centre line
Y_IC = Y_ISL + IW / 2                       # island centre
STOP_X = L.socket(NAME, 'LaneStop')[0]
BAR_X = STOP_X + L.value(NAME, 'stop_to_barrier')
HINGE = (BAR_X, Y_ISL + 0.10, L.value(NAME, 'barrier_hinge_height'))
ARM = L.value(NAME, 'barrier_arm_length')
CANOPY_Z = L.value(NAME, 'canopy_clearance')
PORTAL_Z = L.value(NAME, 'portal_clearance')
SCREEN_Z = L.value(NAME, 'kiosk_screen_centre_height')
KIOSK_X = STOP_X + 0.20
LIGHT_X = BAR_X + 0.50
LIGHT = (LIGHT_X - 0.135, Y_IC - 0.40, 2.725)
PORTAL_X = -7.0
CAN_X = (-4.5, 8.0)
COL_X = (-3.5, 7.0)
TRUCK_OVERHANG = L.value('TractorUnit', 'front_overhang')

MATS = {}
WEIGHTS = {NAME: 0.6, 'Roof': 0.4, 'Barrier': 1.2, 'Light': 1.0, 'Portal': 0.6, 'Portal2': 0.5, 'EndIsland': 0.4}
LOD_PLAN = {NAME: (0.45, 0.10), 'Roof': (0.5, 0.15), 'Barrier': (0.5, 0.25), 'Light': (0.6, None),
            'Portal': (0.4, 0.08), 'Portal2': (0.4, 0.08), 'EndIsland': (0.5, 0.12)}
NODES = {
    'Roof': ((0, 0, CANOPY_Z), NAME),
    'Barrier': (HINGE, NAME),
    'Light': (LIGHT, NAME),
    'Portal': ((PORTAL_X, Y_IC, 0), NAME),
    'Portal2': ((PORTAL_X, Y_IC, 0), NAME),
    'EndIsland': ((0, Y_EDGE - IW / 2, 0), NAME),
    'LaneEntry': ((-LEN / 2, Y_LANE, 0), NAME),
    'LaneStop': ((STOP_X, Y_LANE, 0), NAME),
    'LaneExit': ((LEN / 2, Y_LANE, 0), NAME),
}
YELLOW = (0.80, 0.52, 0.01)


def build_materials():
    MATS.clear()
    MATS.update({
        'Asphalt': M.concrete('Asphalt', color=(0.045, 0.045, 0.047), rough=0.9, pores=0.6),
        'Concrete': M.concrete('Concrete', color=(0.36, 0.35, 0.33), splash=0.15),
        'Marking': M.paint('Marking', (0.80, 0.80, 0.78), rough=0.6, wear=1.4, dirt=1.2),
        'Hazard': M.paint('Hazard', YELLOW, rough=0.45, wear=0.8, color_fn=M.hazard_fn(YELLOW, width=0.08)),
        'Yellow': M.paint('Yellow', YELLOW, rough=0.4, wear=0.8),
        'Steel': M.galvanised('Steel'),
        'Frame': M.paint('Frame', (0.30, 0.32, 0.34), rough=0.42, wear=0.5),
        'Booth': M.paint('Booth', (0.62, 0.64, 0.64), rough=0.4, wear=0.3),
        'Kiosk': M.paint('Kiosk', (0.05, 0.16, 0.30), rough=0.38, wear=0.4),
        'Canopy': M.paint('Canopy', (0.52, 0.53, 0.52), rough=0.45, wear=0.2),              # off-white / light grey
        'Seam': M.paint('Seam', (0.16, 0.17, 0.17), rough=0.5, wear=0.2),
        'Arm': M.paint('Arm', (0.60, 0.03, 0.02), rough=0.35, wear=0.4,
                       color_fn=M.hazard_fn((0.62, 0.03, 0.02), black=(0.78, 0.78, 0.76), width=0.8,
                                            axis=('y', 'y'))),
        'Glass': M.glass('Glass'),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.45),
        'Rubber': M.rubber('Rubber'),
        'LensR': M.lens('LensR', (1.0, 0.04, 0.02)),
        'LensG': M.lens('LensG', (0.05, 1.0, 0.25)),
        'LensW': M.lens('LensW', (1.0, 0.95, 0.85)),
        'Screen': M.lens('Screen', (0.25, 0.55, 1.0), emit=0.6),
    })


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def mk(name, fn, bevel=0.0, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    return ob


def post(p, x, y, h=1.1, r=0.10):
    p.cylinder((x, y, KERB), (x, y, KERB + h), r, 'Yellow', n=10)
    p.cylinder((x, y, KERB + h - 0.25), (x, y, KERB + h - 0.15), r + 0.004, 'Black', n=10)


def build():
    build_materials()
    parts = []

    def ground(p):
        bx(p, -LEN / 2, LEN / 2, Y_EDGE, Y_ISL, -0.05, 0.0, 'Asphalt')
        bx(p, BAR_X - 0.55, BAR_X - 0.25, Y_EDGE + 0.15, Y_ISL - 0.15, 0.0, 0.004, 'Marking')       # stop line
        for k in range(4):                                                                          # lane-edge dashes
            x = -LEN / 2 + 1.0 + k * 5.0
            bx(p, x, x + 3.0, Y_EDGE + 0.06, Y_EDGE + 0.18, 0.0, 0.004, 'Marking')
    parts.append(mk('Ground', ground))

    def island(p):
        p.extrude(rrect(LEN - 1.0, IW, IW / 2 - 0.01, 4, 0.0, Y_IC), 'Z', -0.05, KERB, 'Concrete')
        for s in (1, -1):                                                                           # painted noses
            p.extrude(rrect(1.2, IW, IW / 2 - 0.01, 4, s * (LEN / 2 - 1.0), Y_IC,
                            radii=(0.74, 0.0, 0.0, 0.74) if s > 0 else (0.0, 0.74, 0.74, 0.0)), 'Z', 0.0,
                      KERB + 0.003, 'Hazard')
            post(p, s * (LEN / 2 - 1.1), Y_IC)
        for x in (-2.75, KIOSK_X - 0.55, BAR_X - 0.45):                                            # impact posts
            post(p, x, Y_ISL + 0.25, h=1.0, r=0.085)
    parts.append(mk('Island', island))

    def booth(p):
        x0, x1, y0, y1 = -2.40, -0.20, Y_ISL + 0.15, Y_ISL + IW - 0.15
        bx(p, x0, x1, y0, y1, KERB, KERB + 0.9, 'Booth')                                            # base wall
        for (xa, xb) in ((x0, x0 + 0.08), (x1 - 0.08, x1), (-1.34, -1.26)):                        # posts
            bx(p, xa, xb, y0, y1, KERB + 0.9, 2.75, 'Booth')
        bx(p, x0, x1, y1 - 0.08, y1, KERB + 0.9, 2.75, 'Booth')                                     # back wall
        bx(p, x0, x1, y0, y1, 2.45, 2.75, 'Booth')                                                  # header
        bx(p, x0 + 0.05, x1 - 0.05, y0 + 0.02, y1 - 0.06, KERB + 0.9, 2.45, 'Glass')                # glazing
        bx(p, x0 - 0.02, x1 + 0.02, y0 - 0.12, y0, KERB + 0.86, KERB + 0.92, 'Frame')               # sill / counter
        bx(p, x0 - 0.15, x1 + 0.15, y0 - 0.15, y1 + 0.12, 2.75, 2.90, 'Frame')                      # roof
        bx(p, x0 + 0.4, x0 + 1.2, y0 + 0.3, y1 - 0.2, 2.90, 3.25, 'Booth')                          # AC unit
        bx(p, x0 + 0.45, x0 + 1.15, y0 + 0.28, y0 + 0.30, 2.95, 3.20, 'Black')                      # AC grille
        bx(p, x1, x1 + 0.03, y0 + 0.15, y0 + 0.95, KERB + 0.02, 2.30, 'Frame')                      # door (+X end)
        bx(p, x1 + 0.03, x1 + 0.06, y0 + 0.80, y0 + 0.86, 1.05, 1.15, 'Steel')                      # handle
    parts.append(mk('Booth', booth, 0.01, 1))

    def kiosk(p):
        x, y = KIOSK_X, Y_ISL + 0.22
        bx(p, x - 0.35, x + 0.35, y - 0.20, y + 0.30, KERB, KERB + 0.05, 'Steel')                   # base plate
        bx(p, x - 0.15, x + 0.15, y - 0.10, y + 0.15, KERB + 0.05, SCREEN_Z - 0.55, 'Kiosk')        # pedestal
        bx(p, x - 0.30, x + 0.30, y - 0.14, y + 0.18, SCREEN_Z - 0.55, SCREEN_Z + 0.40, 'Kiosk')    # head
        bx(p, x - 0.36, x + 0.36, y - 0.30, y + 0.20, SCREEN_Z + 0.40, SCREEN_Z + 0.46, 'Kiosk')    # hood
        bx(p, x - 0.22, x + 0.22, y - 0.145, y - 0.14, SCREEN_Z - 0.15, SCREEN_Z + 0.15, 'Screen')
        bx(p, x - 0.20, x - 0.02, y - 0.15, y - 0.14, SCREEN_Z - 0.40, SCREEN_Z - 0.22, 'Black')    # intercom
        p.cylinder((x + 0.10, y - 0.14, SCREEN_Z - 0.30), (x + 0.10, y - 0.17, SCREEN_Z - 0.30), 0.03, 'LensG', n=10)
        bx(p, x - 0.20, x + 0.20, y - 0.18, y - 0.14, SCREEN_Z - 0.18, SCREEN_Z - 0.10, 'Black')    # card reader
        bx(p, x - 0.06, x + 0.06, y - 0.15, y - 0.14, SCREEN_Z + 0.30, SCREEN_Z + 0.36, 'Black')    # camera
    parts.append(mk('Kiosk', kiosk, 0.006, 1))

    def barrier_cabinet(p):
        y = HINGE[1]
        bx(p, BAR_X - 0.20, BAR_X + 0.20, y + 0.02, y + 0.42, KERB, 1.15, 'Yellow')
        bx(p, BAR_X - 0.22, BAR_X + 0.22, y, y + 0.44, 1.15, 1.19, 'Black')
        p.cylinder((BAR_X, y + 0.02, HINGE[2]), (BAR_X, y - 0.04, HINGE[2]), 0.09, 'Steel', n=12)  # hub
        rx, ry = BAR_X, Y_EDGE + 0.30                                                              # arm rest
        bx(p, rx - 0.20, rx + 0.20, ry - 0.20, ry + 0.20, 0.0, 0.02, 'Steel')
        bx(p, rx - 0.04, rx + 0.04, ry - 0.04, ry + 0.04, 0.02, HINGE[2] - 0.08, 'Yellow')
        bx(p, rx - 0.08, rx + 0.08, ry - 0.06, ry + 0.06, HINGE[2] - 0.08, HINGE[2] - 0.06, 'Rubber')
        bx(p, LIGHT_X - 0.07, LIGHT_X + 0.07, LIGHT[1] - 0.07, LIGHT[1] + 0.07, KERB, 2.35, 'Frame')   # light pole
        bx(p, LIGHT_X - 0.13, LIGHT_X + 0.13, LIGHT[1] - 0.16, LIGHT[1] + 0.16, 2.35, 3.10, 'Black')  # housing
        for z in (2.86, 2.59):
            p.cylinder((LIGHT_X - 0.13, LIGHT[1], z + 0.11), (LIGHT_X - 0.30, LIGHT[1], z + 0.11), 0.115, 'Black',
                       n=10, cap=False)                                                                # visor
    parts.append(mk('Cabinet', barrier_cabinet, 0.005, 1))

    def portal_post(p, y):
        x = PORTAL_X
        bx(p, x - 0.45, x + 0.45, y - 0.45, y + 0.45, KERB, KERB + 0.25, 'Concrete')                # plinth
        bx(p, x - 0.18, x + 0.18, y - 0.18, y + 0.18, KERB + 0.25, PORTAL_Z + 0.60, 'Frame')        # post

    def truss(p, y0, y1, lanes):
        x = PORTAL_X
        for z in (PORTAL_Z, PORTAL_Z + 0.48):                                                        # chords
            for s in (1, -1):
                bx(p, x + s * 0.20 - 0.05, x + s * 0.20 + 0.05, y0, y1, z, z + 0.10, 'Frame')
        n = max(2, int(round((y1 - y0) / 0.75)))
        for k in range(n + 1):
            yy = y0 + (y1 - y0) * k / n
            for s in (1, -1):
                bx(p, x + s * 0.20 - 0.03, x + s * 0.20 + 0.03, yy - 0.03, yy + 0.03, PORTAL_Z + 0.10,
                   PORTAL_Z + 0.48, 'Frame')
                if k < n:
                    y2 = y0 + (y1 - y0) * (k + 1) / n
                    za, zb = (PORTAL_Z + 0.10, PORTAL_Z + 0.48) if k % 2 else (PORTAL_Z + 0.48, PORTAL_Z + 0.10)
                    p.cylinder((x + s * 0.20, yy, za), (x + s * 0.20, y2, zb), 0.022, 'Frame', n=6)
            bx(p, x - 0.20, x + 0.20, yy - 0.025, yy + 0.025, PORTAL_Z + 0.02, PORTAL_Z + 0.08, 'Frame')
        for yy in [yl + d for yl in lanes for d in (-1.1, 0.0, 1.1)]:                               # camera heads
            bx(p, x - 0.03, x + 0.03, yy - 0.03, yy + 0.03, PORTAL_Z - 0.25, PORTAL_Z, 'Frame')
            bx(p, x - 0.32, x + 0.06, yy - 0.08, yy + 0.08, PORTAL_Z - 0.42, PORTAL_Z - 0.25, 'Booth')
            bx(p, x - 0.35, x + 0.09, yy - 0.10, yy + 0.10, PORTAL_Z - 0.25, PORTAL_Z - 0.22, 'Booth')   # sun hood
            p.cylinder((x - 0.32, yy, PORTAL_Z - 0.335), (x - 0.35, yy, PORTAL_Z - 0.335), 0.05, 'Black', n=8)
            bx(p, x - 0.10, x + 0.10, yy + 0.10, yy + 0.24, PORTAL_Z - 0.38, PORTAL_Z - 0.26, 'Black')   # illuminator
            bx(p, x - 0.08, x + 0.08, yy + 0.115, yy + 0.225, PORTAL_Z - 0.385, PORTAL_Z - 0.38, 'LensW')

    def side_cameras(p, y, s=-1):
        x = PORTAL_X
        for z in (1.4, 3.2, 4.6):                                                                    # side cameras
            bx(p, x - 0.08, x + 0.08, y + s * 0.50, y + s * 0.18, z, z + 0.16, 'Booth')
            p.cylinder((x, y + s * 0.50, z + 0.08), (x, y + s * 0.53, z + 0.08), 0.05, 'Black', n=8)

    def portal_body(p):
        portal_post(p, Y_IC)
        side_cameras(p, Y_IC)
        bx(p, PORTAL_X + 0.18, PORTAL_X + 0.50, Y_IC - 0.25, Y_IC + 0.25, 1.0, 1.8, 'Frame')        # control box
    parts.append(mk('PortalPost', portal_body))

    # Portal: the single-lane cantilever (default).  Portal2: one portal over two lanes (this module's lane and the
    # next module's, -Z), its far post on the island two modules over; show it on every second module and hide
    # Portal there and on the module it spans.
    portal_ob = mk('Portal', lambda p: truss(p, Y_EDGE + 0.15, Y_IC + 0.18, [Y_LANE]))
    y_far = Y_IC - 2 * P

    def portal2(p):
        truss(p, y_far - 0.18, Y_IC + 0.18, [Y_LANE, Y_LANE - P])
        portal_post(p, y_far)
        side_cameras(p, y_far, s=1)
    portal2_ob = mk('Portal2', portal2)

    def end_island(p):
        yc = Y_EDGE - IW / 2
        p.extrude(rrect(LEN - 1.0, IW, IW / 2 - 0.01, 4, 0.0, yc), 'Z', -0.05, KERB, 'Concrete')
        for s in (1, -1):
            p.extrude(rrect(1.2, IW, IW / 2 - 0.01, 4, s * (LEN / 2 - 1.0), yc,
                            radii=(0.74, 0.0, 0.0, 0.74) if s > 0 else (0.0, 0.74, 0.74, 0.0)), 'Z', 0.0,
                      KERB + 0.003, 'Hazard')
            post(p, s * (LEN / 2 - 1.1), yc)
        for x in COL_X:                                                                              # canopy columns
            bx(p, x - 0.15, x + 0.15, yc - 0.15, yc + 0.15, KERB, CANOPY_Z, 'Canopy')
            bx(p, x - 0.15, x + 0.15, yc - 0.10, Y_EDGE, CANOPY_Z, CANOPY_Z + 0.40, 'Canopy')
        bx(p, CAN_X[0], CAN_X[1], yc - 0.10, Y_EDGE, CANOPY_Z + 0.40, CANOPY_Z + 0.55, 'Canopy')     # deck
        bx(p, CAN_X[0], CAN_X[1], yc - 0.26, yc - 0.10, CANOPY_Z - 0.10, CANOPY_Z + 0.80, 'Canopy')  # side fascia
        bx(p, CAN_X[0], CAN_X[1], yc - 0.31, yc - 0.24, CANOPY_Z - 0.13, CANOPY_Z - 0.10, 'Seam')    # drip edge
    end_ob = mk('EndIsland', end_island)

    def columns(p):
        for x in COL_X:
            bx(p, x - 0.40, x + 0.40, Y_IC - 0.40, Y_IC + 0.40, KERB, KERB + 0.30, 'Concrete')
            bx(p, x - 0.15, x + 0.15, Y_IC - 0.15, Y_IC + 0.15, KERB + 0.30, CANOPY_Z, 'Canopy')
            bx(p, x - 0.17, x + 0.17, Y_IC - 0.17, Y_IC + 0.17, KERB + 0.30, KERB + 1.30, 'Hazard')
    parts.append(mk('Columns', columns))

    body = K.join(parts, NAME)

    def roof(p):
        x0, x1 = CAN_X
        bx(p, x0, x1, -P / 2, P / 2, CANOPY_Z + 0.40, CANOPY_Z + 0.55, 'Canopy')                     # deck
        for x in COL_X:                                                                              # cross beams
            bx(p, x - 0.15, x + 0.15, -P / 2, P / 2, CANOPY_Z, CANOPY_Z + 0.40, 'Canopy')
        for x, s in ((x0, -1), (x1, 1)):                                                             # fascia
            xb = x - s * 0.16
            bx(p, x, xb, -P / 2, P / 2, CANOPY_Z - 0.10, CANOPY_Z + 0.80, 'Canopy')                  # 0.90 deep
            bx(p, x, x - s * 0.45, -P / 2, P / 2, CANOPY_Z + 0.70, CANOPY_Z + 0.80, 'Canopy')        # top return
            bx(p, x + s * 0.05, x - s * 0.02, -P / 2, P / 2, CANOPY_Z - 0.13, CANOPY_Z - 0.10, 'Seam')   # drip edge
            bx(p, x + s * 0.005, x, -P / 2, P / 2, CANOPY_Z + 0.36, CANOPY_Z + 0.40, 'Seam')         # fascia joint
        for k in range(1, int((x1 - x0) / 1.25)):                                                    # panel seams
            x = x0 + k * 1.25
            bx(p, x - 0.012, x + 0.012, -P / 2, P / 2, CANOPY_Z + 0.395, CANOPY_Z + 0.40, 'Seam')     # soffit
            bx(p, x - 0.015, x + 0.015, -P / 2, P / 2, CANOPY_Z + 0.55, CANOPY_Z + 0.57, 'Canopy')   # standing
        for s in (1, -1):                                                                            # purlins
            bx(p, x0, x1, s * 1.2 - 0.05, s * 1.2 + 0.05, CANOPY_Z + 0.25, CANOPY_Z + 0.40, 'Canopy')
        for x in (-1.0, 2.2, 5.2):                                                                   # downlights
            bx(p, x - 0.30, x + 0.30, Y_LANE - 0.30, Y_LANE + 0.30, CANOPY_Z + 0.33, CANOPY_Z + 0.40, 'Frame')
            bx(p, x - 0.26, x + 0.26, Y_LANE - 0.26, Y_LANE + 0.26, CANOPY_Z + 0.325, CANOPY_Z + 0.33, 'LensW')
    roof_ob = mk('Roof', roof)

    def arm(p):
        x, y, z = HINGE
        p.extrude(rrect(0.10, 0.12, 0.04, 2, x, z), 'Y', y - ARM, y - 0.05, 'Arm')
        bx(p, x - 0.06, x + 0.06, y - 0.10, y + 0.0, z - 0.08, z + 0.08, 'Steel')                   # clamp
        bx(p, x - 0.05, x + 0.05, y + 0.0, y + 0.75, z - 0.05, z + 0.05, 'Steel')                   # counter arm
        bx(p, x - 0.08, x + 0.08, y + 0.50, y + 0.75, z - 0.10, z + 0.10, 'Frame')                  # counterweight
        p.cylinder((x, y - ARM, z), (x, y - ARM - 0.02, z), 0.05, 'Rubber', n=8)                    # tip cap
    arm_ob = mk('Barrier', arm, 0.006, 1)

    def lenses(p):
        for z, m in ((2.97, 'LensR'), (2.70, 'LensG')):
            p.cylinder((LIGHT_X - 0.13, LIGHT[1], z), (LIGHT_X - 0.145, LIGHT[1], z), 0.10, m, n=12)
    light_ob = mk('Light', lenses)
    return [body, roof_ob, arm_ob, light_ob, portal_ob, portal2_ob, end_ob]


def preview(lods):
    body = lods[NAME][0]
    lo, hi = L.bounds([o[0] for o in lods.values()])
    arm = lods['Barrier'][0]
    alo, ahi = L.bounds([arm])
    # the truck on LaneStop: tractor + chassis combination (bounding box), front axle on LaneStop
    truck_len = 16.1
    nose = STOP_X + TRUCK_OVERHANG
    ref = dict(size=(truck_len, 2.55, 4.0), center=(nose - truck_len / 2, Y_LANE, 0.0), color=(0.55, 0.12, 0.05))
    rlo, rhi = L.bounds([lods['Roof'][0]])
    values = {'pitch_z': float(rhi[1] - rlo[1]), 'module_length': float(hi[0] - lo[0]),
              'lane_width': LW, 'island_width': IW, 'kerb_height': KERB,
              'canopy_clearance': CANOPY_Z, 'portal_clearance': PORTAL_Z,
              'stop_to_barrier': BAR_X - STOP_X, 'barrier_hinge_height': HINGE[2],
              'barrier_arm_length': float(HINGE[1] - alo[1]), 'barrier_raise_deg': 85.0,
              'kiosk_screen_centre_height': SCREEN_Z}
    info = [f'truck nose at x {nose:.2f}, arm at {BAR_X:.2f}: {BAR_X - nose:.2f} m short of the arm; '
            f'body {K.tri_count(body)} tris']
    # an open-barrier copy for one tile
    op = arm.copy()
    bpy.context.scene.collection.objects.link(op)
    op.matrix_world = Matrix.Translation(HINGE) @ Matrix.Rotation(radians(-85), 4, 'X') @ \
        Matrix.Translation([-c for c in HINGE]) @ arm.matrix_world
    others = [o[0] for n, o in lods.items() if n not in ('Roof', 'Barrier', 'Portal2', 'EndIsland')]
    two = []
    one = [ls[0] for n, ls in lods.items() if n not in ('Portal', 'EndIsland')]
    for n, ls in lods.items():                                      # modules 2, 3 beside it: Portal2 over 1 + 2,
        if n in ('Portal', 'Portal2'):                              # module 3 keeps its Portal, the end island
            continue
        for k in (1, 2):
            if n == 'EndIsland' and k == 1:
                continue
            c = ls[0].copy()
            bpy.context.scene.collection.objects.link(c)
            c.location = c.location + K.V((0, -P * k, 0))
            two.append(c)
    c = lods['Portal'][0].copy()
    bpy.context.scene.collection.objects.link(c)
    c.location = c.location + K.V((0, -2 * P, 0))
    two.append(c)
    extras = [
        dict(name='3 lanes: 2-lane portal, end island', loc=(-24.0, -24.0, 15.0), target=(0.0, -4.5, 2.5), lens=30,
             objs=one + two),
        dict(name='booth, kiosk, barrier', loc=(1.0, -6.5, 3.2), target=(1.0, 1.4, 1.6), lens=24),
        dict(name='kiosk (driver view)', loc=(KIOSK_X - 0.2, Y_LANE + 0.6, 2.4), target=(KIOSK_X, Y_ISL + 0.1, 2.2),
             lens=28),
        dict(name='barrier open, light', loc=(BAR_X - 4.5, Y_LANE - 1.0, 2.0), target=(BAR_X, Y_ISL, 2.0), lens=24,
             objs=others + [lods['Roof'][0], op]),
        dict(name='OCR portal, canopy fascia', loc=(PORTAL_X - 9.0, Y_LANE - 3.0, 3.0), target=(PORTAL_X + 2, Y_LANE, 5.0),
             lens=24, objs=others + [lods['Roof'][0]]),
        dict(name='under the canopy', loc=(-9.0, Y_LANE, 2.0), target=(4.0, Y_LANE + 0.5, 3.0), lens=20,
             objs=others + [lods['Roof'][0]]),
    ]
    return dict(values=values, info=info, reference=ref, extras=extras,
                nodes=('Barrier', 'Light', 'Roof', 'Portal', 'Portal2', 'EndIsland', 'LaneEntry', 'LaneStop',
                       'LaneExit'))


if __name__ == '__main__':
    SP.station_main(NAME, build, LOD_PLAN, NODES, WEIGHTS, turn=SP.STATION_TURN, preview=preview, uv_margin=0.002)
