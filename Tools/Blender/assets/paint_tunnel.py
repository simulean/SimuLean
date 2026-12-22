"""
SimuLean asset: car-scale paint tunnel -- a drive-through spray booth / curing-oven enclosure for a car body on a skid
(the visual of a paint-shop processing station: the body enters through the roll-up shutter on one end, rides the
skid roller section through the lit cabin and leaves through the other end).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/paint_tunnel.py -- [--bake 4096] [--save 2048]
            [--quick] [--cpu] [--no-render]

Outputs
    Assets/SimuLean.Unity/Art/Models/PaintTunnel/PaintTunnel.fbx   (+ PaintTunnel_*.png, 5 maps)
    Tools/Blender/build/PaintTunnel.blend, Tools/Blender/previews/painttunnel_*.png

Real-world reference: automotive spray booths and oven enclosures of a paint shop (insulated sandwich panels on a
steel frame, a filter ceiling under the supply-air plenum, light boxes along the upper side walls behind glass,
observation windows, shutters at both ends, a skid roller conveyor through the cabin, supply-air unit and exhaust
stacks on the roof).  Generic: no marks.  Library palette: light-grey panels, white cabin, graphite frame, orange
door frames, stack light (station_parts) on the control cabinet.

Size: inside 6.0 m long x 3.5 m wide x 3.2 m high (a 4.3 m compact SUV body on a 5.0 m skid fits with 0.5 m to
spare at each end); outside 6.2 x 3.7 m, 4.6 m to the top of the stacks.  End openings 2.9 m wide x 2.6 m high.
Skid roller section: two tracks of flanged rollers at +-0.56 m (under the AssemblySkid's runners), roller top
R_TOP = 0.45 m, 7.4 m long (0.6 m out of each end).

Frame as the other stations: authored front = -Y (the operator side: personnel door, control cabinet, stack light),
exported turned 180 deg (station_parts.STATION_TURN) to the library's model frame -- flow along Unity +X (in at -X,
out at +X), front on Unity -Z --, +Z up (Unity +Y), origin on the floor at the cabin centre.  The coordinates below
are Unity's (x = flow, y = up, z: -front / +back).

Animation hierarchy (every name is a bare Transform with <name>_LOD0/1/2 meshes under it, identity rotations):
    PaintTunnel             root, on the floor at the cabin centre
    |- Body                 walls with their openings, frame (corner posts and the roof-edge beams), cabin floor
    |                       grating and light-box frames, skid roller section, cabinet (static)
    |- Roof                 roof slab, filter ceiling with its grid, supply plenum, air supply unit, exhaust stacks,
    |                       plenum guard rail: hide it (StationModel hiddenParts "Roof") to look into the cabin from
    |                       above -- the simulation camera's open-roof convention; the frame's roof edge stays
    |- Lights               the cabin's light boxes (baked lit; a view may dim / flash them); LOD2 merged away
    |- Glazing              the window and light-box panes: give it a transparent material, or hide it to see in
    |                       (with the folder's opaque material it reads as dark tinted glass); hiddenParts
    |                       "Roof", "Glazing" opens the tunnel from above and through the window bands
    |- Door_In              entry shutter, pivot at the top of the opening (-3.16, 2.60, 0): scale local Y
    |                       1 (closed) -> 0.05 (rolled up into the drum)
    |- Door_Out             exit shutter, pivot (+3.16, 2.60, 0): as Door_In
    |- Beacon               stack light on the control cabinet (base (-2.35, 1.80, -2.13))
    |   |- Lamp_Green       working
    |   |- Lamp_Amber       waiting / blocked
    |   '- Lamp_Red         stopped / failed
    |- Place_Occupant_Stand_0           (0, 0.45, 0): the roller top at the cabin centre -- an AssemblySkid's root (runner
    |                       bottom) goes here turned so its length runs along x (Unity yaw 90 deg); the body is
    |                       then on the skid's BodySocket
    |- Way_In          (-5.20, 0.45, 0): where a transfer hands a body in, at roller height in front of the
    |                       entry: a 4.9 m skid body there clears one at Place_Occupant_Stand_0 by 0.3 m
    '- Way_Out           (+5.20, 0.45, 0): where a transfer takes it out, as far beyond the exit
LOD0 / LOD1 / LOD2: the modelled tunnel / decimated (Body, Roof, doors) / a hand-built low body (shell, two roller
beams; no cabin detail), a low roof (slab, ceiling, plants) and plain shutter plates, baked into the same atlas.
--look builds the LODs with the source materials (no bake, nothing written under Assets), prints the nodes and the
triangles per LOD and renders the previews (the open views with Roof / Glazing hidden) at preview quality.
"""

import os
import sys
import time
import argparse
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
from simulean_kit import Part, finish       # noqa: E402
import station_parts as SP                  # noqa: E402

NAME = 'PaintTunnel'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir(NAME)
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')

IX, IY, IH = 3.0, 1.75, 3.2      # inside: half length (flow), half width, height
T = 0.10                         # sandwich panel thickness
OX, OY = IX + T, IY + T          # outside half length / width
ROOF = IH + T                    # roof top
OPEN_Y, OPEN_Z = 1.45, 2.60      # end openings: half width, height
FLOOR = 0.04                     # cabin grating top
DOOR_X = OX + 0.06               # shutter plane (outside the end wall)
WIN_Z = (1.00, 2.20)             # window band
WINDOWS = {-1: [(-2.55, -1.05), (-0.75, 0.75)],                       # front (-Y): the personnel door on the right
           1: [(-2.55, -1.05), (-0.75, 0.75), (1.05, 2.55)]}           # back
PDOOR = (1.35, 2.30, 2.15)       # personnel door on the front wall: x0, x1, height
LIGHT_X = (-2.25, -0.75, 0.75, 2.25)
LIGHT_Z = (2.32, 3.02)           # light boxes on the upper side walls, inside
R_TOP, TRACK_Y, ROLL_R = 0.45, 0.56, 0.075
ROLL_X0, ROLL_PITCH, ROLL_N = -3.60, 0.60, 13
HANDOVER_X = 4.90 + 0.30          # entry / exit: a 4.9 m skid body there clears one at Place_Occupant_Stand_0 by 0.3 m
CAB = (-2.70, -2.00, -OY - 0.50, -OY - 0.08, 1.80)   # control cabinet x0, x1, y0, y1, top (outside the front wall)
BEACON_BASE = (-2.35, -OY - 0.28, CAB[4])
MATS = {}
WEIGHTS = {}


def build_materials():
    MATS.update({
        'Panel': M.paint('Panel', (0.66, 0.67, 0.66), rough=0.42, wear=0.15, dirt=0.45),
        'Inner': M.paint('Inner', (0.80, 0.80, 0.78), rough=0.30, wear=0.05, dirt=0.25),
        'Frame': M.paint('Frame', (0.028, 0.030, 0.033), rough=0.45, wear=0.4),
        'Orange': M.paint('Orange', (0.85, 0.20, 0.01), rough=0.32, wear=0.35),
        'Shutter': M.paint('Shutter', (0.45, 0.46, 0.46), rough=0.38, wear=0.3),
        'Motor': M.paint('Motor', (0.10, 0.17, 0.26), rough=0.4, wear=0.3),
        'Glass': M.glass('Glass'),
        'Filter': M.plastic('Filter', color=(0.74, 0.74, 0.71), rough=0.95, grain=0.35),
        'Grate': M.dark_steel('Grate', color=(0.07, 0.07, 0.075), rough=0.6),
        'Roller': M.dark_steel('Roller', color=(0.30, 0.30, 0.31), rough=0.3, metal=0.9),
        'Duct': M.galvanised('Duct'),
        'Light': M.lens('Light', (0.97, 0.96, 0.92)),
        'Screen': M.lens('Screen', (0.10, 0.25, 0.40)),
        'Black': M.plastic('Black'),
    })
    MATS.update(SP.beacon_materials(M))


def mk(name, fn, bevel=0.004, seg=1, weight=1.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    WEIGHTS[ob.name] = weight
    return ob


# =============================================================================
# enclosure
# =============================================================================

def side_wall(p, sy, low=False):
    """Side wall at y = sy * IY .. sy * OY: lower and upper panel rows, a window band with posts; white inside."""
    ya, yb = sorted((sy * IY, sy * OY))
    yi = sorted((sy * IY, sy * (IY + 0.01)))
    wins = WINDOWS[sy]
    p.box_minmax((-OX, ya, 0.0), (OX, yb, WIN_Z[0]), 'Panel')
    p.box_minmax((-OX, ya, WIN_Z[1]), (OX, yb, IH), 'Panel')
    edges = [-OX] + [v for w in wins for v in w] + [OX]
    if sy < 0:
        edges = [-OX] + [v for w in wins for v in w] + [PDOOR[0], PDOOR[1], OX]
    for xa, xb in zip(edges[0::2], edges[1::2]):
        p.box_minmax((xa, ya, WIN_Z[0]), (xb, yb, WIN_Z[1]), 'Panel')
    if sy < 0:                                                     # personnel door opening in the front wall
        p.box_minmax((PDOOR[0], ya, PDOOR[2]), (PDOOR[1], yb, WIN_Z[1]), 'Panel')
    if low:
        return
    # white cabin lining (a thin skin so the inside reads white while the outside stays grey)
    p.box_minmax((-IX, yi[0], FLOOR), (IX, yi[1], WIN_Z[0]), 'Inner')
    p.box_minmax((-IX, yi[0], WIN_Z[1]), (IX, yi[1], IH), 'Inner')
    for xa, xb in zip(edges[0::2], edges[1::2]):
        p.box_minmax((max(xa, -IX), yi[0], WIN_Z[0]), (min(xb, IX), yi[1], WIN_Z[1]), 'Inner')
    yo = sy * (OY + 0.015)
    for xa, xb in wins:                                            # window frames (outside) and sills
        for x0, x1, z0, z1 in ((xa - 0.05, xb + 0.05, WIN_Z[0] - 0.05, WIN_Z[0]),
                               (xa - 0.05, xb + 0.05, WIN_Z[1], WIN_Z[1] + 0.05),
                               (xa - 0.05, xa, WIN_Z[0], WIN_Z[1]), (xb, xb + 0.05, WIN_Z[0], WIN_Z[1])):
            p.box_minmax((x0, min(sy * OY, yo), z0), (x1, max(sy * OY, yo), z1), 'Frame')
        p.box_minmax((xa - 0.05, min(sy * OY, sy * (OY + 0.06)), WIN_Z[0] - 0.07),
                     (xb + 0.05, max(sy * OY, sy * (OY + 0.06)), WIN_Z[0] - 0.05), 'Frame')
    gaps = wins + ([(PDOOR[0] - 0.05, PDOOR[1] + 0.05)] if sy < 0 else [])
    for x in (-1.5, 0.0, 1.5):                                     # panel joints (outside)
        if not any(xa - 0.06 < x < xb + 0.06 for xa, xb in gaps):
            p.box_minmax((x - 0.015, min(sy * OY, yo), 0.0), (x + 0.015, max(sy * OY, yo), IH), 'Frame')
    z = WIN_Z[0] - 0.4                                             # horizontal joint, interrupted by the door
    runs = [(-OX, PDOOR[0] - 0.05), (PDOOR[1] + 0.05, OX)] if sy < 0 else [(-OX, OX)]
    for xa, xb in runs:
        p.box_minmax((xa, min(sy * OY, yo), z - 0.01), (xb, max(sy * OY, yo), z + 0.01), 'Frame')


def end_wall(p, sx, low=False):
    """End wall at x = sx * IX .. sx * OX with the skid opening, orange guide rails and the shutter drum."""
    x0, x1 = sorted((sx * IX, sx * OX))
    for y0, y1 in ((-OY, -OPEN_Y), (OPEN_Y, OY)):
        p.box_minmax((x0, y0, 0.0), (x1, y1, IH), 'Panel')
    p.box_minmax((x0, -OPEN_Y, OPEN_Z), (x1, OPEN_Y, IH), 'Panel')
    xo = sx * OX
    xa, xb = sorted((xo, xo + sx * 0.10))
    for sy in (1, -1):                                             # guide rails
        p.box_minmax((xa, sy * OPEN_Y - 0.07, 0.0), (xb, sy * OPEN_Y + 0.07, OPEN_Z), 'Orange')
    xa, xb = sorted((xo, xo + sx * 0.34))
    p.box_minmax((xa, -OPEN_Y - 0.10, OPEN_Z), (xb, OPEN_Y + 0.10, OPEN_Z + 0.40), 'Orange')     # drum housing
    if low:
        return
    p.box_minmax((xa, -OPEN_Y - 0.10, OPEN_Z + 0.40), (xb, OPEN_Y + 0.10, OPEN_Z + 0.42), 'Frame')
    xi = sorted((sx * IX, sx * (IX - 0.01)))
    for y0, y1 in ((-IY, -OPEN_Y), (OPEN_Y, IY)):                  # white lining
        p.box_minmax((xi[0], y0, FLOOR), (xi[1], y1, IH), 'Inner')
    p.box_minmax((xi[0], -OPEN_Y, OPEN_Z), (xi[1], OPEN_Y, IH), 'Inner')
    p.cylinder((xo + sx * 0.17, OPEN_Y + 0.10, OPEN_Z + 0.20), (xo + sx * 0.17, OPEN_Y + 0.28, OPEN_Z + 0.20), 0.09,
               'Motor', n=14)                                      # the shutter's drive motor on the drum


def frame_posts(p):
    """Graphite corner posts, roof edge and base channel."""
    for sx in (1, -1):
        for sy in (1, -1):
            p.box_minmax((sx * OX - 0.06, sy * OY - 0.06, 0.0), (sx * OX + 0.06, sy * OY + 0.06, ROOF + 0.06),
                         'Frame')
    for sy in (1, -1):
        p.box_minmax((-OX - 0.06, sy * OY - 0.06, ROOF - 0.06), (OX + 0.06, sy * OY + 0.06, ROOF + 0.06), 'Frame')
        ya, yb = sorted((sy * OY, sy * (OY + 0.03)))
        p.box_minmax((-OX, ya, 0.0), (OX, yb, 0.12), 'Frame')         # base channel
    for sx in (1, -1):
        p.box_minmax((sx * OX - 0.06, -OY, ROOF - 0.06), (sx * OX + 0.06, OY, ROOF + 0.06), 'Frame')


def personnel_door(p):
    """Hinged personnel door in the front wall (leaf with a vision panel, handle, frame)."""
    x0, x1, h = PDOOR
    y = -OY
    p.box_minmax((x0 - 0.05, y - 0.03, 0.0), (x0, y + 0.0, h + 0.05), 'Frame')
    p.box_minmax((x1, y - 0.03, 0.0), (x1 + 0.05, y + 0.0, h + 0.05), 'Frame')
    p.box_minmax((x0 - 0.05, y - 0.03, h), (x1 + 0.05, y + 0.0, h + 0.05), 'Frame')
    p.box_minmax((x0 + 0.005, y + 0.01, 0.01), (x1 - 0.005, y + 0.05, h - 0.005), 'Panel')
    p.box_minmax((x0 + 0.25, y - 0.0, 1.35), (x1 - 0.25, y + 0.012, 1.85), 'Frame')         # vision panel frame
    p.box_minmax((x1 - 0.14, y - 0.05, 1.02), (x1 - 0.06, y + 0.01, 1.05), 'Black')          # lever handle
    p.box_minmax((x1 - 0.12, y - 0.015, 0.95), (x1 - 0.08, y + 0.01, 1.10), 'Black')


def roof(p, low=False):
    """Roof slab, filter ceiling, supply-air plenum, the air supply unit with its duct, two exhaust stacks with rain
    caps: the Roof part, hidden as one piece to open the cabin from above."""
    p.box_minmax((-OX, -OY, IH), (OX, OY, ROOF), 'Panel')
    p.box_minmax((-IX, -IY, IH - 0.03), (IX, IY, IH - 0.001), 'Filter')              # filter ceiling
    if not low:
        for k in range(7):                                                          # its grid
            x = -IX + k * IX / 3
            p.box_minmax((x - 0.02, -IY, IH - 0.05), (x + 0.02, IY, IH - 0.03), 'Inner')
        for y in (-1.15, -0.4, 0.4, 1.15):
            p.box_minmax((-IX, y - 0.02, IH - 0.05), (IX, y + 0.02, IH - 0.03), 'Inner')
    p.box_minmax((-2.85, -1.55, ROOF), (2.85, 1.55, ROOF + 0.55), 'Panel')         # supply plenum
    p.box_minmax((-2.88, -1.58, ROOF + 0.55), (2.88, 1.58, ROOF + 0.59), 'Frame')
    # air supply unit at the back of the plenum, duct into it
    p.box_minmax((-2.40, 0.30, ROOF + 0.59), (-0.40, 1.45, ROOF + 1.45), 'Duct')
    p.box_minmax((-0.40, 0.65, ROOF + 0.80), (0.60, 1.15, ROOF + 1.20), 'Duct')
    for xc in (1.40, 2.30):                                                         # exhaust stacks
        p.lathe([(ROOF + 0.59, 0.24), (ROOF + 1.60, 0.24)], 20 if not low else 8, 'Duct', center=(xc, 0.95, 0),
                axis='Z', cap0=False)
        if not low:
            p.lathe([(ROOF + 1.70, 0.0), (ROOF + 1.70, 0.36), (ROOF + 1.78, 0.27), (ROOF + 1.84, 0.0)], 20, 'Duct',
                    center=(xc, 0.95, 0), axis='Z', cap0=False, cap1=False)
            for dx, dy in ((0.16, 0.0), (-0.16, 0.0), (0.0, 0.16), (0.0, -0.16)):
                p.box((xc + dx, 0.95 + dy, ROOF + 1.65), (0.02, 0.02, 0.10), 'Duct')
            p.cylinder((xc, 0.95, ROOF + 0.59), (xc, 0.95, ROOF + 0.75), 0.30, 'Motor', n=20)   # fan housing
    if low:
        return
    for k in range(9):                                                              # ASU louvres (front face)
        x = -2.30 + k * 0.22
        p.box_minmax((x, 0.295, ROOF + 0.70), (x + 0.12, 0.30, ROOF + 1.35), 'Frame')
    # guard rail along the plenum front edge
    for x in (-2.8, -1.4, 0.0, 1.4, 2.8):
        p.box((x, -1.68, ROOF + 0.55), (0.04, 0.04, 1.10), 'Orange')
    p.box((0.0, -1.68, ROOF + 1.08), (5.64, 0.04, 0.04), 'Orange')
    p.box((0.0, -1.68, ROOF + 0.60), (5.64, 0.03, 0.03), 'Orange')


def cabin(p):
    """Cabin: grating floor, light-box housings (frames) on the upper walls (the filter ceiling is the Roof's)."""
    p.box_minmax((-IX, -IY, 0.0), (IX, IY, FLOOR - 0.012), 'Grate')
    n = 40
    for i in range(n):                                                              # grating bars
        x = -IX + 0.06 + i * (2 * IX - 0.12) / (n - 1)
        p.box_minmax((x - 0.012, -IY + 0.02, FLOOR - 0.012), (x + 0.012, IY - 0.02, FLOOR), 'Grate')
    for sy in (1, -1):                                                              # light-box frames
        y = sy * IY
        for xc in LIGHT_X:
            p.box_minmax((xc - 0.68, min(y, y - sy * 0.16), LIGHT_Z[0]), (xc + 0.68, max(y, y - sy * 0.16),
                                                                          LIGHT_Z[0] + 0.04), 'Frame')
            p.box_minmax((xc - 0.68, min(y, y - sy * 0.16), LIGHT_Z[1] - 0.04), (xc + 0.68, max(y, y - sy * 0.16),
                                                                                  LIGHT_Z[1]), 'Frame')
            for xe in (xc - 0.68, xc + 0.64):
                p.box_minmax((xe, min(y, y - sy * 0.16), LIGHT_Z[0]), (xe + 0.04, max(y, y - sy * 0.16), LIGHT_Z[1]),
                             'Frame')


def rollers(p, low=False):
    """Skid roller section: per track a side beam on legs, flanged rollers under the runner, one gear motor."""
    x0, x1 = ROLL_X0 - 0.10, -ROLL_X0 + 0.10
    zc = R_TOP - ROLL_R
    for sy in (1, -1):
        yb = sy * (TRACK_Y + 0.13)                                   # beam outside the roller
        p.box_minmax((x0, yb - 0.05, zc - 0.17), (x1, yb + 0.05, zc + 0.03), 'Frame')
        if low:
            p.box_minmax((x0, sy * TRACK_Y - 0.06, zc - 0.05), (x1, sy * TRACK_Y + 0.06, R_TOP - 0.005), 'Roller')
            continue
        p.box_minmax((x0, sy * (TRACK_Y - 0.12) - 0.03, zc - 0.17), (x1, sy * (TRACK_Y - 0.12) + 0.03, zc - 0.03),
                     'Frame')                                        # inner rail
        for k in range(6):                                           # legs
            x = x0 + 0.1 + k * (x1 - x0 - 0.2) / 5
            p.box_minmax((x - 0.04, yb - 0.04, 0.0), (x + 0.04, yb + 0.04, zc - 0.17), 'Frame')
            p.box_minmax((x - 0.08, yb - 0.08, 0.0), (x + 0.08, yb + 0.08, 0.012), 'Frame')
        for i in range(ROLL_N):
            x = ROLL_X0 + i * ROLL_PITCH
            ya, yc = sy * (TRACK_Y - 0.07), sy * (TRACK_Y + 0.07)
            p.cylinder((x, ya, zc), (x, yc, zc), ROLL_R, 'Roller', n=16)
            p.cylinder((x, yc, zc), (x, yc + sy * 0.015, zc), ROLL_R + 0.025, 'Roller', n=16)     # guide flange
            p.cylinder((x, yc + sy * 0.015, zc), (x, yb - sy * 0.05, zc), 0.02, 'Frame', n=8)      # axle
        # gear motor at the middle of the track, outside
        p.box_minmax((-0.20, yb + sy * 0.05 if sy > 0 else yb - 0.25, zc - 0.20),
                     (0.20, yb + 0.25 if sy > 0 else yb - 0.05, zc + 0.05), 'Motor')
        p.cylinder((0.0, yb + sy * 0.25, zc - 0.07), (0.0, yb + sy * 0.45, zc - 0.07), 0.08, 'Motor', n=14)


def cabinet(p):
    SP.control_cabinet(p, *CAB)
    xc = CAB[1] - 0.12                                             # cable duct from the cabinet top into the wall
    p.box_minmax((xc - 0.06, CAB[3] - 0.10, CAB[4]), (xc + 0.06, CAB[3] - 0.02, CAB[4] + 0.30), 'Frame')
    p.box_minmax((xc - 0.06, CAB[3] - 0.10, CAB[4] + 0.22), (xc + 0.06, -OY, CAB[4] + 0.30), 'Frame')


def build_body():
    def f(p):
        for sy in (1, -1):
            side_wall(p, sy)
        for sx in (1, -1):
            end_wall(p, sx)
        frame_posts(p)
        personnel_door(p)
        cabin(p)
        rollers(p)
        cabinet(p)
    return mk('Body', f, weight=1.0)


def build_roof():
    return mk('Roof', roof, weight=1.0)


def _low(name, f, weight):
    p = Part(name)
    f(p)
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    WEIGHTS[ob.name] = weight
    return ob


def build_body_low():
    """The LOD2 body: outer shell with its openings, the two roller beams; no cabin detail."""
    def f(p):
        for sy in (1, -1):
            side_wall(p, sy, low=True)
        for sx in (1, -1):
            end_wall(p, sx, low=True)
        p.box_minmax((-IX, -IY, 0.0), (IX, IY, FLOOR), 'Grate')
        rollers(p, low=True)
        p.box_minmax(CAB[0:1] + CAB[2:3] + (0.0,), CAB[1:2] + CAB[3:4] + (CAB[4],), 'Panel')
    return _low('Body_Low', f, 0.25)


def build_roof_low():
    """The LOD2 roof: slab, plain filter ceiling, plenum and plants (no louvres, rail or caps)."""
    return _low('Roof_Low', lambda p: roof(p, low=True), 0.2)


def build_lights():
    def f(p):
        for sy in (1, -1):
            y = sy * IY
            for xc in LIGHT_X:
                p.box_minmax((xc - 0.64, min(y, y - sy * 0.012), LIGHT_Z[0] + 0.04),
                             (xc + 0.64, max(y, y - sy * 0.012), LIGHT_Z[1] - 0.04), 'Light')
    return mk('Lights', f, 0.0, weight=0.5)


def build_glazing():
    def f(p):
        for sy in (1, -1):
            y = sy * (IY + T / 2)
            for xa, xb in WINDOWS[sy]:
                p.box_minmax((xa, y - 0.006, WIN_Z[0]), (xb, y + 0.006, WIN_Z[1]), 'Glass')
            y = sy * (IY - 0.15)
            for xc in LIGHT_X:                                     # light-box covers
                p.box_minmax((xc - 0.64, min(y, y - sy * 0.006), LIGHT_Z[0] + 0.04),
                             (xc + 0.64, max(y, y - sy * 0.006), LIGHT_Z[1] - 0.04), 'Glass')
        x0, x1, h = PDOOR
        p.box_minmax((x0 + 0.27, -OY - 0.004, 1.37), (x1 - 0.27, -OY + 0.004, 1.83), 'Glass')
    return mk('Glazing', f, 0.0, weight=0.15)


def build_door_low(name, sx):
    """The LOD2 shutter: one curtain plate and the bottom bar."""
    p = Part(name + '_Low')
    p.box_minmax((sx * DOOR_X - 0.015, -OPEN_Y - 0.03, 0.06), (sx * DOOR_X + 0.015, OPEN_Y + 0.03, OPEN_Z), 'Shutter')
    p.box_minmax((sx * DOOR_X - 0.025, -OPEN_Y - 0.03, 0.0), (sx * DOOR_X + 0.025, OPEN_Y + 0.03, 0.06), 'Orange')
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    WEIGHTS[ob.name] = 0.2
    return ob


def build_door(name, sx):
    def f(p):
        n = 26
        hs = OPEN_Z / n
        for i in range(n):                                         # slats
            z = i * hs
            p.box_minmax((sx * DOOR_X - 0.015, -OPEN_Y - 0.03, z + 0.004),
                         (sx * DOOR_X + 0.015, OPEN_Y + 0.03, z + hs), 'Shutter')
        p.box_minmax((sx * DOOR_X - 0.025, -OPEN_Y - 0.03, 0.0), (sx * DOOR_X + 0.025, OPEN_Y + 0.03, 0.06),
                     'Orange')                                     # bottom bar
        for yc in (-0.75, 0.75):                                   # vision strips
            p.box_minmax((sx * (DOOR_X + 0.016), yc - 0.45, 1.30), (sx * (DOOR_X + 0.017), yc + 0.45, 1.55), 'Glass')
    return mk(name, f, bevel=0.002, weight=0.7)


def build_tunnel():
    build_materials()
    body, roof_ = build_body(), build_roof()
    low = {'Body': build_body_low(), 'Roof': build_roof_low(), 'Door_In': build_door_low('Door_In', -1),
           'Door_Out': build_door_low('Door_Out', 1)}
    lights, glazing = build_lights(), build_glazing()
    doors = [build_door('Door_In', -1), build_door('Door_Out', 1)]
    bo, lamps, _ = SP.build_beacon(MATS, BEACON_BASE, post=0.30, size=1.5)
    for o in SP.name_beacon(bo, lamps):
        WEIGHTS[o.name] = 2.0
    return [body, roof_, lights, glazing] + doors + SP.name_beacon(bo, lamps), low


# LOD plan: (LOD1 ratio, LOD2 ratio); LOD2 None = merged into nothing (dropped); 'low' = the hand-built <node>_Low.
LOD_PLAN = {'Body': (0.45, 'low'), 'Roof': (0.45, 'low'), 'Lights': (1.0, None), 'Glazing': (1.0, None),
            'Door_In': (0.5, 'low'), 'Door_Out': (0.5, 'low'), **SP.BEACON_LODS}
NODES = {'Body': ((0, 0, 0), NAME), 'Roof': ((0, 0, 0), NAME), 'Lights': ((0, 0, 0), NAME),
         'Glazing': ((0, 0, 0), NAME),
         'Door_In': ((-DOOR_X, 0, OPEN_Z), NAME), 'Door_Out': ((DOOR_X, 0, OPEN_Z), NAME),
         **SP.beacon_nodes(BEACON_BASE, NAME),
         'Place_Occupant_Stand_0': ((0, 0, R_TOP), NAME),
         'Way_In': ((-HANDOVER_X, 0, R_TOP), NAME), 'Way_Out': ((HANDOVER_X, 0, R_TOP), NAME)}


def build_lods(objs, low):
    lods = {}
    for ob in objs:
        n = ob.name
        r1, r2 = LOD_PLAN[n]
        l1 = K.make_lod(ob, r1, n + '_LOD1') if r1 < 1.0 else _copy(ob, n + '_LOD1')
        ls = [ob, l1]
        if r2 == 'low':
            low[n].name = low[n].data.name = n + '_LOD2'
            ls.append(low[n])
        elif r2 is not None:
            ls.append(K.make_lod(ob, r2, n + '_LOD2'))
        ob.name = ob.data.name = n + '_LOD0'
        lods[n] = ls
    return lods


def _copy(ob, name):
    c = ob.copy()
    c.data = ob.data.copy()
    c.name = c.data.name = name
    for coll in ob.users_collection:
        coll.objects.link(c)
    return c


# =============================================================================
# previews
# =============================================================================

def _append(blend, names):
    if not os.path.exists(blend):
        return {}
    with bpy.data.libraries.load(blend, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n in names]
    return {o.name: o for o in dst.objects if o is not None}


def preview_renders(lods, quick):
    """The tunnel (authored frame) with a skid stand-in and a primed CarBody on the rollers (when
    build/CarBody.blend and the CarBody_Primer set exist), then the LOD1 / LOD2 levels."""
    scene = bpy.context.scene
    KM.studio(scene, k=3.0, floor=160)
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'painttunnel_{n}.png')       # noqa: E731
    props = K.collection('PreviewLoad')
    car = _append(os.path.join(BUILD_DIR, 'CarBody.blend'), ['CarBody_LOD0'])
    primer = os.path.join(library_dir('CarBody'), 'CarBody_Primer_Albedo.png')
    if 'CarBody_LOD0' in car:
        c = car['CarBody_LOD0']
        props.objects.link(c)
        c.parent = None
        c.hide_render = False
        # the .blend holds the car turned for export (nose on authored -Y): lay it along +X, the flow
        c.matrix_world = Matrix.Translation((0, 0, R_TOP + 0.21)) @ Matrix.Rotation(pi / 2, 4, 'Z')
        if os.path.exists(primer) and c.data.materials:
            c.data = c.data.copy()
            m = c.data.materials[0].copy()
            for n in m.node_tree.nodes:
                if n.type == 'TEX_IMAGE' and n.image and n.image.name.endswith('_Albedo.png'):
                    n.image = bpy.data.images.load(primer, check_existing=True)
            c.data.materials[0] = m
    sk = Part('PreviewSkid')                      # a plain skid stand-in: runners, frame, deck, four towers
    for sy in (1, -1):
        sk.box_minmax((-2.5, sy * TRACK_Y - 0.06, R_TOP), (2.5, sy * TRACK_Y + 0.06, R_TOP + 0.02), 'Frame')
        sk.box_minmax((-2.5, sy * 1.10 - 0.05, R_TOP + 0.02), (2.5, sy * 1.10 + 0.05, R_TOP + 0.14), 'Frame')
    sk.box_minmax((-2.45, -1.05, R_TOP + 0.12), (2.45, 1.05, R_TOP + 0.13), 'Grate')
    for sx in (1, -1):
        for sy in (1, -1):
            sk.box_minmax((sx * 0.75 - 0.05, sy * 0.70 - 0.05, R_TOP + 0.13),
                          (sx * 0.75 + 0.05, sy * 0.70 + 0.05, R_TOP + 0.40), 'Orange')
    props.objects.link(sk.build(MATS))
    for ls in lods.values():                      # LOD0 only (the levels overlap)
        for i, o in enumerate(ls):
            o.hide_render = i != 0
    cams = {'hero': ((9.5, -11.0, 5.2), (0.0, 0.0, 1.6), 30),
            'front': ((-2.0, -9.5, 1.8), (0.3, 0.0, 1.5), 30),
            'end': ((-10.0, -2.5, 1.8), (0.0, 0.0, 1.3), 30),
            'back': ((-8.5, 10.0, 6.0), (0.0, 0.0, 1.8), 30)}
    for key, (loc, tgt, lens) in cams.items():
        KM.render(scene, KM.camera(scene, f'Cam_{key}', loc, tgt, lens), out(key), res, spp)
    # seen in: the panes and the entry shutter hidden (as a scene that gives Glazing a transparent material)
    for n in ('Glazing', 'Door_In'):
        lods[n][0].hide_render = True
    for key, loc, tgt in (('open', (-7.5, -6.5, 2.4), (0.0, 0.0, 1.2)), ('open_side', (1.5, -7.0, 1.7), (0.0, 0.0, 1.4))):
        KM.render(scene, KM.camera(scene, f'Cam_{key}', loc, tgt, 30), out(key), res, spp)
    # the simulation camera's view: the Roof hidden as well (hiddenParts "Roof", "Glazing"), the body seen from above
    lods['Roof'][0].hide_render = True
    for key, loc, tgt in (('top', (6.0, -9.0, 14.0), (0.0, 0.0, 0.8)), ('top_lod', (6.0, -9.0, 14.0), (0.0, 0.0, 0.8))):
        if key == 'top_lod':                       # the far level with the roof hidden: the cabin still reads
            for ls in lods.values():
                for i, o in enumerate(ls):
                    o.hide_render = i != 2 or ls is lods['Roof'] or ls is lods['Door_In']
        KM.render(scene, KM.camera(scene, f'Cam_{key}', loc, tgt, 30), out(key), res, spp)
    for n in ('Glazing', 'Door_In', 'Roof'):
        lods[n][0].hide_render = False
    for lvl in (1, 2):
        for ls in lods.values():
            for i, o in enumerate(ls):
                o.hide_render = i != lvl
        loc, tgt, lens = cams['hero']
        KM.render(scene, KM.camera(scene, f'Cam_LOD{lvl}', loc, tgt, lens), out(f'lod{lvl}'), (1000, 625), spp)
    for ls in lods.values():
        for i, o in enumerate(ls):
            o.hide_render = i != 0


# =============================================================================
# main
# =============================================================================

def _print_lods(lods):
    print(f'[{NAME}] nodes with meshes (LOD0 / LOD1 / LOD2 triangles):')
    for n, ls in lods.items():
        print(f'    {n:<12} ' + ' / '.join(str(K.tri_count(o)) for o in ls))
    print(f'[{NAME}] triangles per LOD (renderers):')
    for lvl in range(3):
        obs = [ls[lvl] for ls in lods.values() if len(ls) > lvl]
        print(f'    LOD{lvl}  {sum(K.tri_count(o) for o in obs):>7}  ({len(obs)})')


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
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(BUILD_DIR, exist_ok=True)
    everything, low = build_tunnel()
    lows = list(low.values())
    if args.look:
        lods = build_lods(everything, low)
        _print_lods(lods)
        if not args.no_render:
            os.makedirs(PREVIEW_DIR, exist_ok=True)
            preview_renders(lods, True)
        print(f'[{NAME}] look done in {time.time() - t0:.1f}s')
        return
    K.atlas_unwrap(everything + lows, margin=0.003, weights=WEIGHTS)
    scene.world = bpy.data.worlds.new('BakeWorld')
    scene.world.light_settings.distance = 0.3
    for o in lows:
        o.location = (0, 0, -40)                   # baked apart, so they do not occlude the LOD0 parts' AO
    paths = K.bake_texture_set(everything + lows, OUT_DIR, NAME, args.bake, args.save,
                               margin=max(2, int(0.003 * args.bake / 2)))
    for o in lows:
        o.location = (0, 0, 0)
    K.assign_single_material(everything + lows, K.make_runtime_material(NAME, paths))
    lods = build_lods(everything, low)
    _print_lods(lods)
    root = SP.rig(lods, NAME, NODES)
    K.export_fbx(root, os.path.join(OUT_DIR, NAME + '.fbx'), turn=SP.STATION_TURN)
    blend = os.path.join(BUILD_DIR, NAME + '.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    if not args.no_render:
        preview_renders(lods, args.quick)
        bpy.ops.wm.save_as_mainfile(filepath=blend)
    print(f'[{NAME}] done in {time.time() - t0:.1f}s')


def build_preview():
    return build_tunnel()


if __name__ == '__main__':
    main()
