"""
SimuLean asset: operating theatre -- the surgical block's theatre kit: the room shell, the operating table with the
team sockets, two ceiling light domes, the anaesthesia machine and pendant at the head end, the equipment pendant,
the instrument trolley with the set place, the scrub trough, wall storage and panels, the laminar-flow canopy, three
sliding doors and the drape shown over a patient while a case runs.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/theatre.py -- [--look] [--quick] [--out DIR]
            [--bake 2048] [--save 1024] [--cpu]

Outputs
    Assets/SimuLean.Unity/Art/Models/Theatre/Theatre.fbx   (+ 5 PNG maps)
    Tools/Blender/build/Theatre.blend

Real-world reference: a general operating theatre of 55 m2 (UK HBN 26: approx. square, ceiling >= 3.0 m, 1.6 m
clear bed doors), entered from an anaesthetic room and left by an exit bay on the patient side, sets brought in from
a clean core on the other side.  Sizes and sockets: specs/Theatre.json.  Team and bed places follow the
hand-over moves: anteroom -> table (the bed side-on, on the anteroom door axis), lay-up -> the set place on the
instrument trolley (through the core door), table -> bed: the exit bed comes in on the exit-bay door axis, steps
sideways to the transfer place beside the table, takes the patient, steps back and leaves head first (pulled).  Hospital palette
(hospital_parts), no marks, no text.

Frame as the rooms: exported turned 180 deg (station_parts.STATION_TURN), so an authored point (x, y, z) lands at
Unity (x, z, y): the coordinates below are Unity's.  Origin on the floor at the operating-table centre.  The table
head is towards Unity +Z: the front zone (anteroom door at x +1.3, exit-bay door at x -2.2) is the +Z wall, the clean
core the -Z wall (the core door on the instrument-trolley side, +X).  A north-row theatre is placed with yaw 0, a
south-row one with yaw 180 (design sheet d).  The walls are 0.10 thick inside the 7.4 x 7.4 footprint and cut away
at 1.60 like the HospitalWall kit; the canopy, the ceiling mounts and the hanging equipment go to the 3.0 m ceiling
line, hanging from slim service beams spanning wall to wall at the ceiling line (drawn when the canopy is hidden).
_L / _R are the table's -X / +X sides.  At LOD2 every static node folds into Body: three renderers (Body, Drape,
Roof); the status lamps are dropped there.

Animation hierarchy (Unity names; every name is a bare Transform with <name>_LOD0/1/2 meshes under it):
    Theatre                 root, on the floor at the table centre
    |- Body                 floor, walls, door jambs, service beams, wall storage, scrub trough, wall panels, pendants,
    |                       Mayo stand,
    |                       stool, kick bucket, diathermy cart, bins (static)
    |- OperatingTable       base, column, sectioned top (frame top 0.85, pads to 0.95), side rails (static)
    |  |- Drape             the drape over a lying patient and the anaesthetic screen: shown while a case runs
    |  '- Place_Occupant_Lie_0     on the pads (0, 0.95, 0): a lying patient, head towards +Z
    |- SurgicalLight        mount under its service beam, extension and spring arms (static)
    |  |- Dome_1            light head (0.15, 1.995, 0.30), light face at 1.90: may tilt about its pivot
    |  '- Dome_2            light head (-0.40, 1.995, -0.45)
    |- AnaesthesiaMachine   workstation at the head end, front towards +X, centre (-0.95, 0, 1.75)
    |- InstrumentTrolley    back table 1.2 x 0.6 x 0.9, centre (2.30, 0, -1.30)
    |  '- SetSocket         on its top (2.30, 0.90, -1.30): the laid-up procedure set
    |- Roof                 laminar-flow canopy over the table (a camera looking in hides it: hiddenParts)
    |- Door_In              sliding leaf of the anteroom door on the room face, pivot (1.30, 0, 3.5475): opens
    |                       along local -X 0 .. 1.65 (clear of the exit door's leaf)
    |- Door_Out             sliding leaf of the exit-bay door on the exit-bay face, pivot (-2.20, 0, 3.7525): opens
    |                       along local +X 0 .. 1.65 (the two leaves run on different faces: never in each other's way)
    |- Door_Core            sliding leaf of the core door on the room face, pivot (2.30, 0, -3.5475): opens along
    |                       local -X 0 .. 1.25
    |- Beacon / Lamp_*      status indicator on the corridor face of the +Z wall, beside the anteroom door
    |- Place_Staff_Work_0/R    (-0.75 / +0.75, 0, 0) beside the table
    |- Place_Staff_Work_2          (0.75, 0, -0.80), beside the instrument trolley and the Mayo stand
    |- Place_Staff_Sit_3   (0, 0, 1.40) at the head end
    |- Place_Staff_Stand_4     (-1.55, 0, -2.75) the circulating nurse, clear of the pendant monitor
    |- Place_Carrier_1         (1.30, 0, 0) a bed side-on to the table on the anteroom door axis (bed axis Z), the
    |                       patient slid across = the carrier take-off
    |- Place_Carrier_2   (-1.30, 0, 0) the exit bed side-on to the table (bed axis Z, head end at z <= 1.12, clear
    |                       of the anaesthesia machine): the patient slid across from the table
    |- Place_Carrier_3        (-2.20, 0, 0) the exit bed on the exit-bay door axis: it steps sideways from / to the
    |                       transfer place and leaves through the +Z door head first
    '- Place_Carrier_0        (2.95, 0, 1.20) an in-room park for a carrier along the +X wall (bed axis Z), clear of
                            the anteroom door axis
"""

import os
import sys
from math import pi, radians, cos, sin, atan2

from mathutils import Euler, Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import station_parts as SP                  # noqa: E402
import hospital_parts as HP                 # noqa: E402
import simulean_look as L                   # noqa: E402

V = Vector
NAME = 'Theatre'

# ---- room (authored x = Unity x, authored y = Unity z, authored z = up) -------------------------------------------------
ROOM = L.value(NAME, 'room')                 # outside of the walls, square
HR = ROOM / 2
WALL_T = 0.10
WALL_H = 1.60                                # cut-away height (the HospitalWall kit's)
CEIL = L.value(NAME, 'ceiling')
BEAM_Z = CEIL - 0.12                         # underside of the service beams
CLAD, JOINT, PANEL, SKIRT = 0.012, 0.006, 1.2, 0.15
DOOR_W = L.value(NAME, 'door_clear')
CORE_W = L.value(NAME, 'core_door_clear')


def sock(key):
    """A socket of the spec in authored coordinates (Unity (x, y, z) -> authored (x, z, y))."""
    x, y, z = L.socket(NAME, key)
    return (x, z, y)


IN_X = sock('Place_Carrier_1')[0]               # anteroom door axis
OUT_X = sock('Place_Carrier_3')[0]             # exit-bay door axis
SET = sock('SetSocket')
TX, TY = SET[0], SET[1]                      # instrument trolley centre (the set place on its top)
CORE_X = TX                                  # the core door on the trolley side, on its axis

# ---- operating table ---------------------------------------------------------------------------------------------------
TOP_L = L.value(NAME, 'table_top_length')
TOP_W = L.value(NAME, 'table_top_width')
TOP_Z = L.value(NAME, 'table_top_height')
PAD_T = L.value(NAME, 'table_pad_top') - TOP_Z
BASE_W = L.value(NAME, 'table_base_width')
BASE_L = L.value(NAME, 'table_base_length')
Y_FOOT, Y_HEAD = -TOP_L / 2, TOP_L / 2
SECTIONS = ((Y_FOOT, -0.42, 'legs'), (-0.405, 0.10, 'seat'), (0.115, 0.70, 'back'), (0.715, Y_HEAD, 'head'))
HEAD_W = 0.30
SCREEN_Y = 0.52                              # anaesthetic screen across the upper chest

# ---- lights, machines, trolley -----------------------------------------------------------------------------------------
DOME_D = L.value(NAME, 'light_dome_diameter')
DOME_R = DOME_D / 2
DOME_Z = L.value(NAME, 'light_face_height')  # the light face
DOMES = ((0.15, 0.30), (-0.40, -0.45))       # dome centres (x, y)
ELBOWS = ((0.85, 0.55), (-1.05, -0.72))      # where the spring arms leave the extension arms
HUB = (0.0, -0.05)                           # ceiling mount of the lights
AM_C = (-0.95, 1.75)                         # anaesthesia machine centre; front +X
AM_W = L.value(NAME, 'anaesthesia_width')    # along y
AM_D = L.value(NAME, 'anaesthesia_depth')    # along x
AM_H = L.value(NAME, 'anaesthesia_height')
TR_L = L.value(NAME, 'trolley_length')
TR_W = L.value(NAME, 'trolley_width')
TR_H = L.value(NAME, 'trolley_height')
PEND_A = ((-1.20, 2.70), (-0.30, 2.70))      # anaesthesia pendant: ceiling mount, service head
PEND_S = ((-2.20, -2.85), (-2.20, -1.90))    # equipment pendant
BEAM_Y = (HUB[1], PEND_A[0][1], PEND_S[0][1])  # service beams (along X) under each ceiling mount
STATUS = (2.62, HR, 1.42)
LEAF_T, LEAF_GAP = 0.045, 0.03

MATS = {}
MEAS = {}


def build_materials():
    MATS.update(HP.materials(M))
    MATS.update(SP.beacon_materials(M))
    MATS['WallPanel'] = M.paint('WallPanel', (0.50, 0.56, 0.54), rough=0.30, wear=0.05, dirt=0.2)
    MATS['Display'] = M.lens('Display', (0.02, 0.045, 0.06))
    # sheet-vinyl floor in the palette's blue-grey vinyl hue, darker and without the plastics' up-facing dust (a
    # 7.4 m dusty plane washes out to white under the room's light)
    MATS['FloorVinyl'] = M.vinyl('FloorVinyl', color=(0.045, 0.11, 0.15))
    MATS['WallCore'] = M.plastic('WallCore', color=(0.16, 0.17, 0.17), rough=0.7)
    MATS['Stainless'] = M.dark_steel('Stainless', color=(0.56, 0.57, 0.58), rough=0.30, metal=1.0)
    MATS['Pad'] = M.vinyl('Pad', color=(0.025, 0.027, 0.032))
    MATS['Drape'] = M.plastic('Drape', color=(0.06, 0.26, 0.34), rough=0.95, grain=0.35)
    MATS['Iodine'] = M.plastic('Iodine', color=(0.34, 0.12, 0.04), rough=0.6, grain=0.1)
    MATS['Glass'] = M.glass('Glass')
    MATS['LED'] = M.lens('LED', (1.0, 0.97, 0.90))
    MATS['Diffuser'] = M.lens('Diffuser', (0.80, 0.84, 0.86), emit=0.55)
    MATS['Bag'] = M.plastic('Bag', color=(0.10, 0.42, 0.30), rough=0.5, grain=0.05)
    MATS['Gold'] = M.paint('Gold', (0.55, 0.40, 0.06), rough=0.35, wear=0.1, dirt=0.2)


def mk(name, fn, bevel=0.003):
    return HP.mk(MATS, name, fn, bevel)


# =============================================================================
# small builders
# =============================================================================

def slab(p, x0, x1, y0, y1, z0, z1, r, mat, seg=3):
    """A box with rounded vertical edges (plan corners of radius r)."""
    p.extrude(K.rrect(x1 - x0, y1 - y0, r, seg, (x0 + x1) / 2, (y0 + y1) / 2), 'Z', z0, z1, mat)


def bar_x(p, x0, x1, y0, y1, z0, z1, r, mat):
    """A box along X with rounded long edges (profile in y, z)."""
    p.extrude(K.rrect(y1 - y0, z1 - z0, r, 2, (y0 + y1) / 2, (z0 + z1) / 2), 'X', x0, x1, mat)


def bar_y(p, x0, x1, y0, y1, z0, z1, r, mat):
    """A box along Y with rounded long edges (profile in x, z)."""
    p.extrude(K.rrect(x1 - x0, z1 - z0, r, 2, (x0 + x1) / 2, (z0 + z1) / 2), 'Y', y0, y1, mat)


def pad(p, x0, x1, y0, y1, z0, t, mat, r=0.03, s=0.012):
    """An upholstered pad on z0, t thick: rounded long edges and crowned ends."""
    cx, w = (x0 + x1) / 2, x1 - x0
    rings = []
    for y, k in ((y0, s), (y0 + s, 0.0), (y1 - s, 0.0), (y1, s)):
        prof = K.rrect(w - 2 * k, t - k, r, 3, cx, z0 + (t - k) / 2)
        rings.append([V((x, y, z)) for x, z in prof])
    p.loft(rings, mat)


def tube(p, pts, r, mat, n=12):
    p.sweep([V(q) for q in pts], K.circle(r, n), mat)


def screen_box(p, c, w, h, d, yaw, mat_case='Black', bezel=0.015, traces=True):
    """A flat display centred at c (x, y, z), w wide, h tall, d deep, its screen facing the direction yaw (radians
    from +X towards +Y): a rounded housing with a back bulge, a dark screen and three lit traces on it."""
    fx, fy = cos(yaw), sin(yaw)
    rot = Euler((0, 0, yaw))
    if abs(fy) < 1e-6 or abs(fx) < 1e-6:                                    # axis-aligned: rounded housing
        ax, i, j = ('X', 0, 1) if abs(fy) < 1e-6 else ('Y', 1, 0)
        f = fx if ax == 'X' else fy
        p.extrude(K.rrect(w, h, 0.018, 3, c[j], c[2]), ax, c[i] - d / 2, c[i] + d / 2, mat_case)
        b0, b1 = sorted((c[i] - f * d / 2, c[i] - f * (d / 2 + 0.03)))
        p.extrude(K.rrect(0.55 * w, 0.55 * h, 0.03, 3, c[j], c[2]), ax, b0, b1, mat_case)
    else:
        p.box(c, (d, w, h), mat_case, rot=rot)
    o = d / 2 + 0.001
    p.box((c[0] + fx * o, c[1] + fy * o, c[2]), (0.003, w - 2 * bezel, h - 2 * bezel), 'Display', rot=rot)
    if traces:
        tx, ty = -fy, fx
        for k, (dz, mat) in enumerate(((0.22, 'LensG'), (0.02, 'LensA'), (-0.18, 'LensG'))):
            L_ = 0.62 * (w - 2 * bezel)
            off = -0.08 * (w - 2 * bezel)
            q = (c[0] + fx * (o + 0.002) + tx * off, c[1] + fy * (o + 0.002) + ty * off, c[2] + dz * h)
            p.box(q, (0.002, L_, 0.006), mat, rot=rot)
        q = (c[0] + fx * (o + 0.002) + tx * 0.33 * w, c[1] + fy * (o + 0.002) + ty * 0.33 * w, c[2] + 0.15 * h)
        p.box(q, (0.002, 0.14 * w, 0.16 * h), 'LensR' if w > 0.3 else 'LensG', rot=rot)


# =============================================================================
# room shell
# =============================================================================

def wall_run(p, axis, c, a0, a1, inner):
    """A wall along `axis` ('X' or 'Y') from a0 to a1 with its centre line at c (the other coordinate); `inner` is
    the sign of the room side.  Clad panels on both faces with open joints, a coved teal skirting, a cap rail."""
    def B(u0, u1, v0, v1, z0, z1, mat):
        if axis == 'X':
            p.box_minmax((u0, v0, z0), (u1, v1, z1), mat)
        else:
            p.box_minmax((v0, u0, z0), (v1, u1, z1), mat)
    t = WALL_T / 2
    lo, hi = c - t, c + t
    B(a0, a1, lo + CLAD, hi - CLAD, 0.0, WALL_H - 0.02, 'WallCore')
    n = max(1, round((a1 - a0) / PANEL))
    w = (a1 - a0) / n
    for s in (1, -1):
        face = c + s * t
        f0, f1 = sorted((face - s * CLAD, face))
        for i in range(n):
            u0 = a0 + i * w + (JOINT / 2 if i else 0.0)
            u1 = a0 + (i + 1) * w - (JOINT / 2 if i < n - 1 else 0.0)
            B(u0, u1, f0, f1, SKIRT, WALL_H - 0.02, 'WallPanel')
        if s != inner:                                                                        # outer face
            B(a0, a1, f0, f1, 0.0, SKIRT, 'Teal')
            continue
        B(a0, a1, *sorted((face - s * CLAD, face + s * 0.003)), 0.0, SKIRT, 'Teal')          # skirting band
        prof = [(face + s * 0.003, 0.0), (face + s * 0.05, 0.0)]                              # floor cove
        for k in range(1, 6):
            th = radians(-90 - 18 * k)
            prof.append((face + s * (0.05 + 0.047 * cos(th)), 0.05 + 0.047 * sin(th)))
        prof.append((face + s * 0.003, 0.05))
        p.extrude(prof, axis, a0, a1, 'Teal')
    B(a0, a1, lo - 0.006, hi + 0.006, WALL_H - 0.02, WALL_H, 'White')                       # cap rail


def jamb(p, axis, c, u, sgn):
    """A stainless door jamb at run position u, its return towards the opening (sgn), across the wall at c."""
    t = WALL_T / 2 + 0.015
    if axis == 'X':
        p.box_minmax((min(u, u + sgn * 0.05), c - t, 0.0), (max(u, u + sgn * 0.05), c + t, WALL_H), 'Stainless')
    else:
        p.box_minmax((c - t, min(u, u + sgn * 0.05), 0.0), (c + t, max(u, u + sgn * 0.05), WALL_H), 'Stainless')


def service_beams(p):
    """Slim service beams wall to wall at the ceiling line, one under each ceiling-hung item (the lights, the two
    pendants): what the hanging kit hangs from when the canopy (Roof) is hidden."""
    for y in BEAM_Y:
        bar_x(p, -HR + WALL_T, HR - WALL_T, y - 0.05, y + 0.05, BEAM_Z, CEIL, 0.008, 'White')
        for s in (1, -1):                                                                   # wall brackets
            x0, x1 = sorted((s * (HR - WALL_T), s * (HR - WALL_T - 0.012)))
            p.box_minmax((x0, y - 0.08, BEAM_Z - 0.03), (x1, y + 0.08, CEIL), 'Grey')


C_N, C_S = HR - WALL_T / 2, -HR + WALL_T / 2
NORTH = [(-HR, OUT_X - DOOR_W / 2), (OUT_X + DOOR_W / 2, IN_X - DOOR_W / 2), (IN_X + DOOR_W / 2, HR)]
SOUTH = [(-HR, CORE_X - CORE_W / 2), (CORE_X + CORE_W / 2, HR)]


def floor(p):
    """The floor and the door thresholds (in Body)."""
    p.box_minmax((-HR, -HR, 0.0), (HR, HR, 0.004), 'FloorVinyl')
    for x, w, c in ((OUT_X, DOOR_W, C_N), (IN_X, DOOR_W, C_N), (CORE_X, CORE_W, C_S)):
        p.box_minmax((x - w / 2, c - WALL_T / 2 - 0.04, 0.0), (x + w / 2, c + WALL_T / 2 + 0.04, 0.007), 'Stainless')


def shell(p):
    """The clad walls and the door jambs (in Shell)."""
    cN, cS, north, south = C_N, C_S, NORTH, SOUTH
    for a0, a1 in north:
        wall_run(p, 'X', cN, a0, a1, -1)
    for a0, a1 in south:
        wall_run(p, 'X', cS, a0, a1, 1)
    for c, s in ((HR - WALL_T / 2, -1), (-HR + WALL_T / 2, 1)):
        wall_run(p, 'Y', c, -HR + WALL_T, HR - WALL_T, s)
    for x, w, c in ((OUT_X, DOOR_W, cN), (IN_X, DOOR_W, cN), (CORE_X, CORE_W, cS)):
        jamb(p, 'X', c, x - w / 2, -1)
        jamb(p, 'X', c, x + w / 2, 1)
    MEAS['door_clear'] = north[1][0] - north[0][1]
    MEAS['core_door_clear'] = south[1][0] - south[0][1]


def wall_storage(p):
    """Recessed-look storage along the +X wall: base units with drawers and a stainless worktop, glazed wall units."""
    xw = HR - WALL_T
    y0, y1 = -3.30, -0.35
    p.box_minmax((xw - 0.43, y0 + 0.02, 0.0), (xw, y1 - 0.02, 0.10), 'Teal')                     # plinth
    p.box_minmax((xw - 0.45, y0, 0.10), (xw, y1, 0.85), 'White')
    n = 5
    w = (y1 - y0) / n
    for i in range(n):
        ya, yb = y0 + i * w + 0.004, y0 + (i + 1) * w - 0.004
        rows = ((0.13, 0.36), (0.38, 0.60), (0.62, 0.82)) if i % 2 == 0 else ((0.13, 0.82),)
        for za, zb in rows:
            p.box_minmax((xw - 0.462, ya, za), (xw - 0.45, yb, zb), 'Shroud')
            p.box_minmax((xw - 0.475, (ya + yb) / 2 - 0.09, zb - 0.06), (xw - 0.462, (ya + yb) / 2 + 0.09, zb - 0.04),
                         'Stainless')
    bar_y(p, xw - 0.48, xw, y0 - 0.02, y1 + 0.02, 0.85, 0.885, 0.006, 'Stainless')              # worktop
    p.box_minmax((xw - 0.01, y0, 0.885), (xw, y1, 1.02), 'Stainless')                          # upstand
    for i in range(n):                                                                          # glazed wall units
        ya, yb = y0 + i * w + 0.004, y0 + (i + 1) * w - 0.004
        p.box_minmax((xw - 0.30, ya, 1.04), (xw, yb, 1.56), 'White')
        p.box_minmax((xw - 0.312, ya + 0.03, 1.07), (xw - 0.30, yb - 0.03, 1.53), 'Glass')
        p.box_minmax((xw - 0.322, yb - 0.08, 1.20), (xw - 0.312, yb - 0.06, 1.38), 'Stainless')


def scrub_trough(p):
    """Two-place scrub trough on the -Z wall (west of the core door): stainless trough on a white plinth unit,
    knee-operated panel, sensor goose-neck taps, splashback and dispensers."""
    yw = -HR + WALL_T
    x0, x1 = -2.85, -1.05
    yf = yw + 0.58
    p.box_minmax((x0 + 0.05, yw, 0.0), (x1 - 0.05, yf - 0.06, 0.10), 'Teal')
    p.box_minmax((x0 + 0.04, yw, 0.10), (x1 - 0.04, yf - 0.04, 0.62), 'White')
    for xa, xb in ((x0 + 0.10, (x0 + x1) / 2 - 0.02), ((x0 + x1) / 2 + 0.02, x1 - 0.10)):           # knee panels
        p.box_minmax((xa, yf - 0.052, 0.40), (xb, yf - 0.04, 0.58), 'Stainless')
    # hollow trough: bottom, front lip, back, ends
    p.box_minmax((x0, yw, 0.62), (x1, yf, 0.68), 'Stainless')
    p.box_minmax((x0, yf - 0.05, 0.68), (x1, yf, 0.93), 'Stainless')
    p.box_minmax((x0, yw, 0.68), (x1, yw + 0.04, 0.95), 'Stainless')
    for xa, xb in ((x0, x0 + 0.04), (x1 - 0.04, x1)):
        p.box_minmax((xa, yw, 0.68), (xb, yf, 0.93), 'Stainless')
    bar_x(p, x0, x1, yf - 0.06, yf + 0.005, 0.915, 0.935, 0.008, 'Stainless')                    # rolled lip
    p.box_minmax((x0, yw, 0.95), (x1, yw + 0.012, 1.56), 'Stainless')                             # splashback
    for k in range(2):
        xc = x0 + (k + 0.5) * (x1 - x0) / 2
        p.box_minmax((xc - 0.012, yw + 0.69 - 0.62, 0.68), (xc + 0.012, yw + 0.69 - 0.60, 0.685), 'Black')  # drain
        p.cylinder((xc, yw + 0.05, 0.68), (xc, yw + 0.05, 0.69), 0.03, 'Black', n=12)
        tube(p, [(xc, yw + 0.04, 0.98), (xc, yw + 0.06, 1.22), (xc, yw + 0.14, 1.30), (xc, yw + 0.25, 1.28),
                 (xc, yw + 0.30, 1.18)], 0.011, 'Chrome')                                         # goose neck
        p.box_minmax((xc - 0.04, yw + 0.012, 0.96), (xc + 0.04, yw + 0.05, 1.04), 'Shroud')        # sensor box
        for dx in (-0.30, 0.30):                                                                  # dispensers
            p.box_minmax((xc + dx - 0.05, yw + 0.012, 1.22), (xc + dx + 0.05, yw + 0.10, 1.46), 'White')
            p.box_minmax((xc + dx - 0.03, yw + 0.10, 1.24), (xc + dx + 0.03, yw + 0.11, 1.28), 'Grey')


def wall_panels(p):
    """The -X wall: the theatre control panel (buttons, display, a clock face) and a wall display."""
    xw = -HR + WALL_T
    y0, y1 = -0.75, 0.25
    p.box_minmax((xw, y0, 1.02), (xw + 0.035, y1, 1.52), 'White')
    p.box_minmax((xw + 0.035, y0 + 0.04, 1.30), (xw + 0.038, y0 + 0.40, 1.48), 'Display')
    for i in range(4):
        for j in range(3):
            mat = 'Teal' if (i + j) % 3 == 0 else 'Grey'
            yc, zc = y0 + 0.07 + i * 0.09, 1.08 + j * 0.065
            p.cylinder((xw + 0.035, yc, zc), (xw + 0.046, yc, zc), 0.022, mat, n=12)
    cy, cz = y1 - 0.25, 1.30                                                                     # clock face
    p.cylinder((xw + 0.035, cy, cz), (xw + 0.06, cy, cz), 0.17, 'White', n=32)
    p.cylinder((xw + 0.06, cy, cz), (xw + 0.062, cy, cz), 0.155, 'Shroud', n=32)
    for k in range(12):
        a = 2 * pi * k / 12
        L_ = 0.035 if k % 3 == 0 else 0.018
        p.box((xw + 0.064, cy + 0.13 * cos(a), cz + 0.13 * sin(a)), (0.004, 0.008, L_), 'Black',
              rot=Euler((a + pi / 2, 0, 0)))
    p.box((xw + 0.066, cy + 0.03, cz + 0.04), (0.004, 0.008, 0.11), 'Black', rot=Euler((radians(-40), 0, 0)))
    p.box((xw + 0.068, cy - 0.04, cz + 0.005), (0.004, 0.006, 0.09), 'Black', rot=Euler((radians(95), 0, 0)))
    screen_box(p, (xw + 0.03, 1.45, 1.25), 1.10, 0.58, 0.05, 0.0)                                # wall display


def pendant(p, mount, head, z_low, shelves, accent='Teal'):
    """A ceiling supply pendant: ceiling plate, drop tube, extension arm, a service head from z_low to 1.90 with gas
    outlets, sockets and shelves.  shelves: [(z, (dx, dy) towards the user)]."""
    (mx, my), (hx, hy) = mount, head
    p.cylinder((mx, my, BEAM_Z - 0.04), (mx, my, BEAM_Z), 0.20, 'White', n=24)                 # on its beam
    p.cylinder((mx, my, 2.62), (mx, my, BEAM_Z - 0.04), 0.075, 'White', n=16)
    p.cylinder((mx, my, 2.58), (mx, my, 2.64), 0.095, 'Grey', n=16)
    d = V((hx - mx, hy - my, 0))
    p.sweep([V((mx, my, 2.52)), V((hx, hy, 2.52))], K.rrect(0.16, 0.12, 0.035, 3), 'White', side=(0, 0, 1))
    p.cylinder((hx, hy, 2.40), (hx, hy, 2.58), 0.085, 'White', n=16)
    p.cylinder((hx, hy, 2.36), (hx, hy, 2.42), 0.095, 'Grey', n=16)
    p.cylinder((hx, hy, 1.90), (hx, hy, 2.36), 0.06, 'White', n=14)
    slab(p, hx - 0.18, hx + 0.18, hy - 0.15, hy + 0.15, z_low, 1.90, 0.05, 'White', seg=4)
    p.lathe([(z_low - 0.04, 0.0), (z_low - 0.035, 0.10), (z_low, 0.14)], 16, 'White', center=(hx, hy, 0), axis='Z')
    for s in (1, -1):                                                                     # accent strips
        p.box_minmax((hx + s * 0.18 - 0.006, hy - 0.10, z_low + 0.05), (hx + s * 0.18 + 0.006, hy + 0.10, 1.85), accent)
    for k, mat in enumerate(('White', 'Black', 'Gold', 'Grey')):                          # gas outlets on +-X faces
        for s in (1, -1):
            zc = 1.70 - k * 0.07
            p.cylinder((hx + s * 0.18, hy, zc), (hx + s * 0.21, hy, zc), 0.024, 'Chrome', n=12)
            p.cylinder((hx + s * 0.21, hy, zc), (hx + s * 0.215, hy, zc), 0.018, mat, n=12)
    for k in range(3):                                                                    # power sockets on +-Y
        for s in (1, -1):
            xc = hx - 0.08 + k * 0.08
            p.box_minmax((xc - 0.03, hy + s * 0.15 - 0.004, 1.52), (xc + 0.03, hy + s * 0.15 + 0.004, 1.58), 'Grey')
    for z, (dx, dy) in shelves:                                                           # shelves with rails
        sx, sy = hx + dx * 0.18, hy + dy * 0.18
        w = 0.50
        if dx:
            x0, x1 = sorted((hx, sx + dx * 0.40))
            y0, y1 = hy - w / 2, hy + w / 2
        else:
            x0, x1 = hx - w / 2, hx + w / 2
            y0, y1 = sorted((hy, sy + dy * 0.40))
        slab(p, x0, x1, y0, y1, z - 0.025, z, 0.02, 'Shroud')
        p.box_minmax((x0, y0, z - 0.06), (x1, y1, z - 0.025), 'Grey')
    return d


def anaesthesia_pendant(p):
    (mx, my), (hx, hy) = PEND_A
    pendant(p, PEND_A[0], PEND_A[1], 0.80, [(1.05, (0, -1)), (1.40, (0, -1))])
    for k in range(2):                                                                     # infusion pumps
        xc = hx - 0.10 + k * 0.20
        slab(p, xc - 0.08, xc + 0.08, hy - 0.52, hy - 0.30, 1.05, 1.17, 0.015, 'Shroud')
        p.box_minmax((xc - 0.05, hy - 0.525, 1.09), (xc + 0.05, hy - 0.52, 1.14), 'Display')
    slab(p, hx - 0.17, hx + 0.17, hy - 0.42, hy - 0.30, 1.40, 1.44, 0.01, 'Black')         # patient monitor
    screen_box(p, (hx, hy - 0.40, 1.60), 0.36, 0.28, 0.06, -pi / 2)
    tube(p, [(hx + 0.12, hy, 1.90), (hx + 0.12, hy, 2.16)], 0.012, 'Chrome')               # IV bar with hooks
    for s in (1, -1):
        tube(p, [(hx + 0.12, hy, 2.14), (hx + 0.12 + s * 0.12, hy, 2.14), (hx + 0.12 + s * 0.14, hy, 2.18)], 0.006,
             'Chrome', n=8)


def equipment_pendant(p):
    (hx, hy) = PEND_S[1]
    pendant(p, PEND_S[0], PEND_S[1], 0.75, [(0.98, (1, 0)), (1.26, (1, 0)), (1.54, (1, 0))])
    for z, h, mat in ((0.98, 0.16, 'Black'), (1.26, 0.14, 'Shroud'), (1.54, 0.12, 'Black')):      # endoscopy stack
        slab(p, hx + 0.22, hx + 0.55, hy - 0.21, hy + 0.21, z, z + h, 0.012, mat)
        p.box_minmax((hx + 0.55, hy - 0.17, z + 0.03), (hx + 0.553, hy + 0.02, z + h - 0.03), 'Display')
        for k in range(3):
            p.cylinder((hx + 0.55, hy + 0.08 + k * 0.04, z + h / 2), (hx + 0.565, hy + 0.08 + k * 0.04, z + h / 2),
                       0.012, 'Grey', n=10)
    # monitor on a spring arm, turned towards the table
    mx, my = hx + 0.75, hy + 0.55
    tube(p, [(hx, hy + 0.15, 1.86), (hx + 0.35, hy + 0.35, 1.86), (mx - 0.06, my - 0.04, 1.80)], 0.03, 'White')
    p.cylinder((hx, hy + 0.10, 1.82), (hx, hy + 0.10, 1.90), 0.045, 'Grey', n=12)
    yaw = atan2(-my, -mx)
    screen_box(p, (mx, my, 1.72), 0.62, 0.38, 0.06, yaw)


def mayo_stand(p, x, y):
    """Mayo instrument stand: U-base on castors at (x, y), post, tray cantilevered over the table's foot (-X)."""
    for dy in (-0.21, 0.21):
        p.box_minmax((x - 0.02, y + dy - 0.015, 0.10), (x + 0.30, y + dy + 0.015, 0.125), 'Stainless')
        HP.caster(p, x + 0.28, y + dy, 0.04, top=0.10)
    p.box_minmax((x - 0.03, y - 0.23, 0.10), (x + 0.02, y + 0.23, 0.13), 'Stainless')
    for dy in (-0.21, 0.21):
        HP.caster(p, x - 0.005, y + dy, 0.04, top=0.10)
    p.cylinder((x, y, 0.13), (x, y, 0.80), 0.022, 'Stainless', n=12)
    p.cylinder((x, y, 0.78), (x, y, 1.08), 0.016, 'Chrome', n=12)
    p.box_minmax((x - 0.50, y - 0.015, 1.06), (x + 0.01, y + 0.015, 1.09), 'Stainless')
    slab(p, x - 0.56, x - 0.06, y - 0.18, y + 0.18, 1.09, 1.11, 0.02, 'Stainless')
    slab(p, x - 0.55, x - 0.07, y - 0.17, y + 0.17, 1.11, 1.115, 0.015, 'Drape')


def stool(p, x, y):
    for k in range(5):
        a = 2 * pi * k / 5
        ex, ey = x + 0.24 * cos(a), y + 0.24 * sin(a)
        p.sweep([V((x, y, 0.09)), V((ex, ey, 0.07))], [(-0.016, -0.01), (0.016, -0.01), (0.016, 0.01), (-0.016, 0.01)],
                'Stainless', side=(0, 0, 1))
        p.cylinder((ex - 0.01, ey, 0.028), (ex + 0.01, ey, 0.028), 0.028, 'Black', n=10)
    p.cylinder((x, y, 0.08), (x, y, 0.52), 0.022, 'Chrome', n=12)
    p.lathe([(0.50, 0.0), (0.50, 0.17), (0.53, 0.19), (0.58, 0.18), (0.60, 0.0)], 20, 'Pad', center=(x, y, 0), axis='Z')
    p.lathe([(0.30, 0.0), (0.30, 0.13), (0.31, 0.13), (0.31, 0.0)], 16, 'Stainless', center=(x, y, 0), axis='Z')


def kick_bucket(p, x, y):
    p.lathe([(0.03, 0.0), (0.03, 0.20), (0.06, 0.21)], 18, 'Stainless', center=(x, y, 0), axis='Z')
    for k in range(4):
        a = 2 * pi * k / 4 + pi / 4
        HP.caster(p, x + 0.16 * cos(a), y + 0.16 * sin(a), 0.03, top=0.04)
    p.lathe([(0.06, 0.13), (0.34, 0.17), (0.345, 0.175), (0.345, 0.168), (0.07, 0.125)], 20, 'Stainless',
            center=(x, y, 0), axis='Z', cap1=False)


def diathermy_cart(p, x, y):
    w, d = 0.46, 0.42
    for sx in (-1, 1):
        for sy in (-1, 1):
            p.box_minmax((x + sx * w / 2 - 0.03 * (sx > 0), y + sy * d / 2 - 0.03 * (sy > 0), 0.10),
                         (x + sx * w / 2 + 0.03 * (sx < 0), y + sy * d / 2 + 0.03 * (sy < 0), 0.80), 'Shroud')
            HP.caster(p, x + sx * (w / 2 - 0.05), y + sy * (d / 2 - 0.05), 0.045, top=0.10)
    for z in (0.12, 0.45, 0.78):
        slab(p, x - w / 2, x + w / 2, y - d / 2, y + d / 2, z - 0.02, z, 0.015, 'White')
    slab(p, x - 0.20, x + 0.20, y - 0.18, y + 0.18, 0.78, 0.93, 0.015, 'Shroud')               # generator
    p.box_minmax((x - 0.16, y + 0.18, 0.84), (x + 0.02, y + 0.183, 0.90), 'Display')
    for k, mat in enumerate(('Teal', 'Grey', 'Gold')):
        p.cylinder((x + 0.06 + k * 0.045, y + 0.18, 0.86), (x + 0.06 + k * 0.045, y + 0.195, 0.86), 0.014, mat, n=10)
    p.box_minmax((x - 0.12, y - 0.10, 0.45), (x + 0.12, y + 0.10, 0.55), 'Grey')                # foot switch


def bins(p):
    for y, mat in ((-2.40, 'Gold'), (-1.95, 'Grey')):
        x = -HR + WALL_T + 0.22
        p.lathe([(0.0, 0.16), (0.55, 0.18), (0.58, 0.185)], 18, mat, center=(x, y, 0), axis='Z', cap0=True)
        p.lathe([(0.58, 0.19), (0.62, 0.19), (0.63, 0.0)], 18, 'Grey', center=(x, y, 0), axis='Z')


def build_shell():
    """The walls and the service beams: their own object only to get a plain-box LOD2 (shell_proxy) - collapse
    decimation bridges the two faces of a 0.10 m clad wall and folds the slim beams into slivers. Joined into Body
    at every level (build_lods), so it is not a node."""
    def f(p):
        shell(p)
        service_beams(p)
    ob = mk('Shell', f)
    for v in ob.data.vertices:                     # the cove's bevel dips a hair below the floor
        v.co.z = max(v.co.z, 0.0)
    return ob


def shell_proxy():
    """LOD2 of the shell: each wall run, jamb and service beam as a plain box, baked from the shell's LOD0."""
    t = WALL_T / 2 + 0.006
    boxes = [((a0, c - t, 0.0), (a1, c + t, WALL_H)) for runs, c in ((NORTH, C_N), (SOUTH, C_S)) for a0, a1 in runs]
    boxes += [((c - t, -HR + WALL_T, 0.0), (c + t, HR - WALL_T, WALL_H)) for c in (HR - WALL_T / 2, -HR + WALL_T / 2)]
    for x, w, c in ((OUT_X, DOOR_W, C_N), (IN_X, DOOR_W, C_N), (CORE_X, CORE_W, C_S)):
        for u, s in ((x - w / 2, -1), (x + w / 2, 1)):
            boxes.append(((min(u, u + s * 0.05), c - t - 0.01, 0.0), (max(u, u + s * 0.05), c + t + 0.01, WALL_H)))
    boxes += [((-HR + WALL_T, y - 0.05, BEAM_Z), (HR - WALL_T, y + 0.05, CEIL)) for y in BEAM_Y]
    p = K.Part('Shell_P2')
    for lo, hi in boxes:
        p.box_minmax(lo, hi, 'WallPanel')
    ob = p.build(MATS)
    K.finish(ob, 0.0, 1, 40, 40)
    return {('Shell', 2): ob}


def build_body():
    def f(p):
        floor(p)
        wall_storage(p)
        scrub_trough(p)
        wall_panels(p)
        anaesthesia_pendant(p)
        equipment_pendant(p)
        mayo_stand(p, 0.80, -1.50)
        stool(p, 0.42, 2.00)
        kick_bucket(p, -0.70, -1.45)
        diathermy_cart(p, -0.95, -2.40)
        bins(p)
    return mk('Body', f)


# =============================================================================
# operating table and drape
# =============================================================================

def build_table():
    pads = K.Part('TablePads')
    for y0, y1, kind in SECTIONS:
        if kind == 'legs':
            for x0, x1 in ((-TOP_W / 2, -0.008), (0.008, TOP_W / 2)):
                pad(pads, x0, x1, y0, y1, TOP_Z, PAD_T, 'Pad')
        else:
            w = HEAD_W if kind == 'head' else TOP_W
            pad(pads, -w / 2, w / 2, y0, y1, TOP_Z, PAD_T, 'Pad')
    po = pads.build(MATS)
    K.finish(po, 0.003, 1, 40, 40)
    lo, hi = L.bounds([po])
    MEAS.update(table_top_length=hi[1] - lo[1], table_top_width=hi[0] - lo[0], table_top_height=lo[2],
                table_pad_top=hi[2])

    def base(p):
        p.loft([[V((x, y, 0.012)) for x, y in K.rrect(BASE_W, BASE_L, 0.08, 4)],
                [V((x, y, 0.075)) for x, y in K.rrect(BASE_W, BASE_L, 0.08, 4)],
                [V((x, y, 0.115)) for x, y in K.rrect(BASE_W - 0.06, BASE_L - 0.06, 0.05, 4)]], 'Stainless')
        p.extrude(K.rrect(BASE_W - 0.02, BASE_L - 0.02, 0.07, 4), 'Z', 0.0, 0.012, 'Rubber')
        for x in (-0.09, 0.09):                                                                   # foot pedals
            p.box_minmax((x - 0.06, -BASE_L / 2 + 0.035, 0.075), (x + 0.06, -BASE_L / 2 + 0.10, 0.11), 'Grey')
    bp = K.Part('TableBase')
    base(bp)
    bo = bp.build(MATS)
    K.finish(bo, 0.003, 1, 40, 40)
    lo, hi = L.bounds([bo])
    MEAS.update(table_base_width=hi[0] - lo[0], table_base_length=hi[1] - lo[1])

    def frame(p):
        slab(p, -0.15, 0.15, -0.20, 0.20, 0.115, 0.52, 0.03, 'Stainless', seg=4)              # telescopic column
        slab(p, -0.14, 0.14, -0.19, 0.19, 0.52, 0.735, 0.025, 'Stainless', seg=4)
        p.box_minmax((-0.142, -0.192, 0.515), (0.142, 0.192, 0.522), 'Grey')                  # seam
        slab(p, -0.17, 0.17, -0.26, 0.26, 0.735, 0.79, 0.02, 'Grey')                           # tilt head
        for s in (1, -1):
            p.cylinder((s * 0.17, 0.0, 0.762), (s * 0.19, 0.0, 0.762), 0.035, 'Chrome', n=16)
        for y0, y1, kind in SECTIONS:                                                          # section frames
            w = HEAD_W if kind == 'head' else TOP_W - 0.02
            for s in (1, -1):
                bar_y(p, s * w / 2 - 0.028 * (s > 0), s * w / 2 + 0.028 * (s < 0), y0, y1, 0.79, TOP_Z, 0.006,
                      'Stainless')
            p.box_minmax((-w / 2, y0 + 0.02, 0.80), (w / 2, y1 - 0.02, TOP_Z - 0.005), 'Grey')
            if kind != 'head':                                                                 # accessory rails
                for s in (1, -1):
                    xr = s * (TOP_W / 2 + 0.025)
                    bar_y(p, xr - 0.005, xr + 0.005, y0 + 0.04, y1 - 0.04, 0.80, 0.83, 0.002, 'Chrome')
                    for yy in (y0 + 0.07, y1 - 0.07):
                        p.box_minmax((min(s * (w / 2), xr), yy - 0.015, 0.805), (max(s * (w / 2), xr), yy + 0.015,
                                                                                 0.825), 'Chrome')
        for (_, ya, _), (yb, _, _) in zip(SECTIONS[:-1], SECTIONS[1:]):                        # hinge discs
            y = (ya + yb) / 2
            for s in (1, -1):
                x0 = s * (TOP_W / 2 - 0.01) if y < 0.70 else s * (HEAD_W / 2)
                p.cylinder((x0, y, 0.815), (x0 + s * 0.022, y, 0.815), 0.035, 'Chrome', n=18)
        for x in (-0.12, 0.12):                                                                # leg release levers
            p.box_minmax((x - 0.01, -0.50, 0.70), (x + 0.01, -0.46, 0.79), 'Grey')
            p.cylinder((x, -0.50, 0.70), (x, -0.62, 0.70), 0.01, 'Black', n=8)
    fp = K.Part('TableFrame')
    frame(fp)
    fo = fp.build(MATS)
    K.finish(fo, 0.002, 1, 40, 40)
    return K.join([bo, fo, po], 'OperatingTable')


def build_drape():
    """A drape over a lying patient (hips at the socket, head +Z): a soft mass over the body hanging past the pads
    to 0.50, the operative site, and the anaesthetic screen across the upper chest (the head stays uncovered)."""
    top = ((Y_FOOT - 0.04, 1.10), (-0.55, 1.12), (-0.10, 1.16), (0.25, 1.20), (SCREEN_Y, 1.21))

    def crown(y):
        for (ya, ta), (yb, tb) in zip(top[:-1], top[1:]):
            if y <= yb:
                return ta + (tb - ta) * (y - ya) / (yb - ya)
        return top[-1][1]

    def ring(y, drop=0.0):
        """The section at y: the sheet over the pad edges, the body under it, the sides hanging in folds (out of
        phase left and right) to an undulating hem.  drop (0 .. 1) folds the section down: the flap at the foot."""
        T = crown(y)
        pts = []
        for side in (1, -1):
            fold = 0.014 * sin(2 * pi * (y / 0.23 + (0.0 if side > 0 else 0.4)))
            hem = 0.55 + 0.025 * (1 + sin(2 * pi * (y / 0.31 + (0.15 if side > 0 else 0.6))))
            q = [(0.32 + fold, hem), (0.315 + 0.6 * fold, 0.80), (0.30, 0.945), (0.285, 0.99), (0.255, 1.035),
                 (0.20, T - 0.06), (0.13, T - 0.018), (0.06, T - 0.004)]
            pts.append([(side * x, z) for x, z in q])
        prof = pts[0] + [(0.0, T)] + list(reversed(pts[1]))
        wave = 0.022 * drop                                          # the flap falls in folds across the foot
        return [V((x, y - wave * (1 + sin(2 * pi * x / 0.16)), z - drop * (z - 0.58))) for x, z in prof]

    def f(p):
        n = 26
        y0, y1 = top[0][0], top[-1][0]
        rings = [ring(y0 - 0.035, 0.92), ring(y0 - 0.02, 0.45)] +             [ring(y0 + (y1 - y0) * i / n) for i in range(n + 1)]
        p.loft(rings, 'Drape')
        p.box_minmax((-0.11, 0.02, 1.185), (0.11, 0.22, 1.192), 'Iodine')                      # operative site
        p.box_minmax((-0.42, SCREEN_Y, 1.00), (0.42, SCREEN_Y + 0.012, 1.44), 'Drape')          # screen sheet
        tube(p, [(-0.31, SCREEN_Y + 0.02, 0.81), (-0.31, SCREEN_Y + 0.02, 1.43), (-0.25, SCREEN_Y + 0.02, 1.47),
                 (0.25, SCREEN_Y + 0.02, 1.47), (0.31, SCREEN_Y + 0.02, 1.43), (0.31, SCREEN_Y + 0.02, 0.81)], 0.009,
             'Chrome', n=8)
        for s in (1, -1):
            p.box_minmax((s * 0.31 - 0.02, SCREEN_Y, 0.80), (s * 0.31 + 0.02, SCREEN_Y + 0.04, 0.84), 'Grey')
    return mk('Drape', f, bevel=0.0)


# =============================================================================
# lights, canopy
# =============================================================================

def build_light_arms():
    def f(p):
        hx, hy = HUB
        p.cylinder((hx, hy, BEAM_Z - 0.04), (hx, hy, BEAM_Z), 0.18, 'White', n=24)             # on its beam
        p.cylinder((hx, hy, 2.62), (hx, hy, BEAM_Z - 0.04), 0.05, 'White', n=16)
        for k, ((ex, ey), (dx, dy)) in enumerate(zip(ELBOWS, DOMES)):
            z = 2.66 + 0.07 * k
            p.cylinder((hx, hy, z - 0.035), (hx, hy, z + 0.035), 0.075, 'Grey', n=16)          # hub bearing
            p.sweep([V((hx, hy, z)), V((ex, ey, z))], K.rrect(0.06, 0.05, 0.02, 2), 'White', side=(0, 0, 1))
            p.cylinder((ex, ey, z - 0.06), (ex, ey, z + 0.035), 0.045, 'Grey', n=14)           # elbow joint
            pz = DOME_Z + 0.42
            p.sweep([V((ex, ey, z - 0.06)), V((dx, dy, pz))], K.rrect(0.07, 0.05, 0.02, 2), 'White')  # spring arm
            p.sphere((dx, dy, pz), 0.035, 'Grey', u=12, v=8)
            p.cylinder((dx, dy, DOME_Z + 0.21), (dx, dy, pz), 0.018, 'White', n=10)
    return mk('SurgicalLight', f)


def build_dome(name, cx, cy):
    def f(p):
        R = DOME_R
        p.lathe([(DOME_Z + 0.004, R - 0.004), (DOME_Z + 0.03, R), (DOME_Z + 0.065, R - 0.014),
                 (DOME_Z + 0.125, 0.70 * R), (DOME_Z + 0.17, 0.38 * R), (DOME_Z + 0.185, 0.15 * R),
                 (DOME_Z + 0.19, 0.0)], 36, 'White', center=(cx, cy, 0), axis='Z', cap1=False)
        p.cylinder((cx, cy, DOME_Z + 0.002), (cx, cy, DOME_Z + 0.006), R - 0.02, 'Grey', n=36)     # face plate
        for ring_r, n in ((0.135, 6), (0.255, 9)):                                                   # LED clusters
            for k in range(n):
                a = 2 * pi * k / n + (pi / n if n == 9 else 0.0)
                x, y = cx + ring_r * cos(a), cy + ring_r * sin(a)
                p.cylinder((x, y, DOME_Z - 0.002), (x, y, DOME_Z + 0.002), 0.052, 'Black', n=6)
                p.cylinder((x, y, DOME_Z - 0.003), (x, y, DOME_Z - 0.002), 0.045, 'LED', n=6)
        p.cylinder((cx, cy, DOME_Z + 0.19), (cx, cy, DOME_Z + 0.22), 0.04, 'Grey', n=14)            # top boss
    shell_part = K.Part(name)
    f(shell_part)
    ob = shell_part.build(MATS)
    K.finish(ob, 0.002, 1, 40, 40)
    lo, hi = L.bounds([ob])
    MEAS.setdefault('light_dome_diameter', hi[0] - lo[0])
    MEAS.setdefault('light_face_height', lo[2] + 0.003)                                            # LED faces

    def handle(p):
        p.cylinder((cx, cy, DOME_Z - 0.11), (cx, cy, DOME_Z), 0.026, 'Shroud', n=14)
        p.sphere((cx, cy, DOME_Z - 0.115), 0.033, 'Shroud', u=14, v=8)
    hp = K.Part(name + '_Handle')
    handle(hp)
    ho = hp.build(MATS)
    K.finish(ho, 0.0, 1, 40, 40)
    return K.join([ob, ho], name)


def build_roof():
    """Laminar-flow canopy: a 3.2 m square plenum at the ceiling line, nine diffuser panels underneath and a glazed
    air-curtain skirt round its edge."""
    def f(p):
        a, z0 = 1.60, CEIL - 0.13
        slab(p, -a, a, -a, a, z0, CEIL, 0.02, 'White')
        n = 3
        w = (2 * a - 0.12) / n
        for i in range(n):
            for j in range(n):
                x0, y0 = -a + 0.06 + i * w + 0.02, -a + 0.06 + j * w + 0.02
                p.box_minmax((x0, y0, z0 - 0.008), (x0 + w - 0.04, y0 + w - 0.04, z0), 'Diffuser')
        for s in (1, -1):
            p.box_minmax((-a, s * a - 0.006, z0 - 0.22), (a, s * a + 0.006, z0), 'Glass')
            p.box_minmax((s * a - 0.006, -a, z0 - 0.22), (s * a + 0.006, a, z0), 'Glass')
            p.box_minmax((-a, s * a - 0.012, z0 - 0.235), (a, s * a + 0.012, z0 - 0.22), 'Stainless')
            p.box_minmax((s * a - 0.012, -a, z0 - 0.235), (s * a + 0.012, a, z0 - 0.22), 'Stainless')
    return mk('Roof', f, bevel=0.0)


# =============================================================================
# anaesthesia machine, instrument trolley
# =============================================================================

def build_anaesthesia():
    cx, cy = AM_C
    hd, hw = AM_D / 2, AM_W / 2

    def P(x, y, z):
        return (cx + x, cy + y, z)

    def bx(lo, hi, mat):
        p_.box_minmax(P(*lo), P(*hi), mat)

    p_ = K.Part('AnaesthesiaMachine')
    p = p_
    # base on four castors, bumper
    for sx in (1, -1):
        for sy in (1, -1):
            HP.caster(p, cx + sx * (hd - 0.09), cy + sy * (hw - 0.10), 0.06, top=0.15)
    slab(p, cx - hd + 0.03, cx + hd - 0.03, cy - hw + 0.04, cy + hw - 0.04, 0.15, 0.20, 0.06, 'Shroud')
    slab(p, cx - hd + 0.02, cx + hd - 0.02, cy - hw + 0.03, cy + hw - 0.03, 0.17, 0.19, 0.065, 'Rubber')
    # cabinet: drawers and the vaporiser bay on the front (+X)
    slab(p, cx - 0.30, cx + 0.23, cy - 0.31, cy + 0.31, 0.20, 0.92, 0.05, 'White', seg=4)
    for s in (1, -1):                                                                           # front frame
        bx((0.20, s * 0.31 - 0.03 * (s > 0), 0.20), (0.262, s * 0.31 + 0.03 * (s < 0), 0.92), 'White')
    for za, zb in ((0.20, 0.215), (0.383, 0.397), (0.565, 0.58)):
        bx((0.20, -0.28, za), (0.262, 0.28, zb), 'White')
    for za, zb in ((0.218, 0.38), (0.40, 0.562)):                                               # recessed drawers
        p.extrude(K.rrect(0.555, zb - za, 0.015, 3, cy, (za + zb) / 2), 'X', cx + 0.225, cx + 0.252, 'Shroud')
        bx((0.252, -0.11, zb - 0.035), (0.2535, 0.11, zb - 0.02), 'Grey')                       # finger pull
    bx((0.23, -0.28, 0.58), (0.24, 0.28, 0.92), 'Grey')                                         # vaporiser bay
    for k, mat in enumerate(('Teal', 'Gold')):                                                  # vaporisers
        y = -0.22 + k * 0.13
        p.extrude(K.rrect(0.10, 0.22, 0.02, 3, cy + y, 0.73), 'X', cx + 0.24, cx + 0.35, 'Shroud')
        bx((0.35, y - 0.012, 0.66), (0.352, y + 0.012, 0.80), mat)
        p.cylinder(P(0.30, y, 0.84), P(0.30, y, 0.87), 0.03, 'Grey', n=12)
    p.cylinder(P(0.24, 0.18, 0.80), P(0.29, 0.18, 0.80), 0.035, 'Teal', n=16)                   # flow knob
    bx((0.24, 0.10, 0.62), (0.248, 0.27, 0.74), 'Display')
    # worktop, side rails
    slab(p, cx - hd, cx + hd, cy - hw + 0.035, cy + hw - 0.035, 0.92, 0.96, 0.05, 'Shroud')
    for s in (1, -1):
        tube(p, [P(-0.28, s * (hw - 0.035), 0.94), P(-0.28, s * (hw - 0.012), 0.94), P(0.28, s * (hw - 0.012), 0.94),
                 P(0.28, s * (hw - 0.035), 0.94)], 0.014, 'Shroud', n=10)
    # breathing system on the -Y side: absorber, bellows, bag, hoses
    p.cylinder(P(0.18, -0.24, 0.96), P(0.18, -0.24, 1.10), 0.07, 'Glass', n=16)
    p.cylinder(P(0.18, -0.24, 1.10), P(0.18, -0.24, 1.13), 0.075, 'Shroud', n=16)
    p.cylinder(P(0.05, -0.24, 0.96), P(0.05, -0.24, 1.06), 0.05, 'Teal', n=14)
    p.sphere(P(0.30, -0.33, 0.78), 0.06, 'Bag', u=14, v=10, scale=(1.0, 0.8, 1.6))
    tube(p, [P(0.30, -0.33, 0.88), P(0.30, -0.33, 0.97), P(0.22, -0.30, 1.04)], 0.012, 'Shroud', n=8)
    tube(p, [P(0.22, -0.18, 1.06), P(0.32, -0.10, 1.10), P(0.36, 0.0, 1.02), P(0.34, 0.10, 0.97)], 0.016, 'Linen',
         n=10)
    # monitor column and two displays facing +X
    p.cylinder(P(-0.25, 0.0, 0.96), P(-0.25, 0.0, 1.13), 0.035, 'Shroud', n=12)
    bx((-0.30, -0.33, 1.10), (-0.18, 0.37, 1.13), 'Shroud')
    screen_box(p, P(-0.21, -0.10, 1.29), 0.44, 0.32, 0.06, 0.0, mat_case='Shroud')
    screen_box(p, P(-0.21, 0.24, 1.24), 0.24, 0.21, 0.06, 0.0, mat_case='Shroud')
    # rear: gas inlets and a reserve cylinder
    for k, mat in enumerate(('White', 'Black', 'Gold')):
        p.cylinder(P(-0.30, -0.18 + k * 0.08, 0.70), P(-0.33, -0.18 + k * 0.08, 0.70), 0.018, mat, n=10)
    p.cylinder(P(-0.335, 0.20, 0.22), P(-0.335, 0.20, 0.78), 0.04, 'Grey', n=14)
    p.cylinder(P(-0.335, 0.20, 0.78), P(-0.335, 0.20, 0.84), 0.018, 'Chrome', n=10)
    ob = p.build(MATS)
    K.finish(ob, 0.003, 1, 40, 40)
    lo, hi = L.bounds([ob])
    MEAS.update(anaesthesia_width=hi[1] - lo[1], anaesthesia_depth=hi[0] - lo[0], anaesthesia_height=hi[2])
    return ob


def build_trolley():
    def f(p):
        x0, x1, y0, y1 = TX - TR_W / 2, TX + TR_W / 2, TY - TR_L / 2, TY + TR_L / 2
        slab(p, x0, x1, y0, y1, TR_H - 0.025, TR_H, 0.025, 'Stainless')
        for s in (1, -1):                                                                      # apron
            p.box_minmax((x0 + 0.03, (y0 + y1) / 2 + s * (TR_L / 2 - 0.04) - 0.01, TR_H - 0.09),
                         (x1 - 0.03, (y0 + y1) / 2 + s * (TR_L / 2 - 0.04) + 0.01, TR_H - 0.025), 'Stainless')
            p.box_minmax((TX + s * (TR_W / 2 - 0.04) - 0.01, y0 + 0.03, TR_H - 0.09),
                         (TX + s * (TR_W / 2 - 0.04) + 0.01, y1 - 0.03, TR_H - 0.025), 'Stainless')
        for sx in (1, -1):
            for sy in (1, -1):
                lx, ly = TX + sx * (TR_W / 2 - 0.06), TY + sy * (TR_L / 2 - 0.07)
                p.cylinder((lx, ly, 0.12), (lx, ly, TR_H - 0.025), 0.016, 'Stainless', n=12)
                HP.caster(p, lx, ly, 0.05, top=0.12)
        slab(p, x0 + 0.02, x1 - 0.02, y0 + 0.02, y1 - 0.02, 0.24, 0.26, 0.015, 'Stainless')    # lower shelf
        slab(p, TX - 0.20, TX + 0.20, TY - 0.15, TY + 0.15, 0.26, 0.33, 0.02, 'Drape')          # wrapped drapes
        slab(p, TX - 0.18, TX + 0.18, TY + 0.20, TY + 0.46, 0.26, 0.31, 0.02, 'Linen')          # gowns
    ob = mk('InstrumentTrolley', f)
    lo, hi = L.bounds([ob])
    MEAS.update(trolley_length=hi[1] - lo[1], trolley_width=hi[0] - lo[0], trolley_height=hi[2])
    return ob


# =============================================================================
# doors, status indicator
# =============================================================================

def build_leaf(name, xc, w, yface, inward):
    """A sliding hermetic leaf beside a wall face at yface, on its `inward` side (-1 / +1 in y); the pull handle on
    that side."""
    y0, y1 = sorted((yface + inward * LEAF_GAP, yface + inward * (LEAF_GAP + LEAF_T)))
    x0, x1 = xc - w / 2 - 0.05, xc + w / 2 + 0.05
    yr = y1 if inward > 0 else y0                                                              # the room side

    def f(p):
        p.box_minmax((x0, y0, 0.012), (x1, y1, WALL_H - 0.03), 'WallPanel')
        for xa, xb in ((x0, x0 + 0.04), (x1 - 0.04, x1)):                                        # stiles
            p.box_minmax((xa, y0 - 0.002, 0.012), (xb, y1 + 0.002, WALL_H - 0.03), 'Stainless')
        for ys in (y0 - 0.003, y1 + 0.003):
            yA, yB = sorted((ys, ys - 0.002 if ys < y0 else ys + 0.002))
            p.box_minmax((x0 + 0.04, yA, 0.012), (x1 - 0.04, yB, 0.32), 'Stainless')            # kick plates
            vx = xc - 0.20 if name != 'Door_Core' else xc
            p.box_minmax((vx - 0.24, yA, 1.10), (vx + 0.24, yB, 1.42), 'Stainless')              # vision frame
            p.box_minmax((vx - 0.21, min(yA, yB) - 0.001, 1.13), (vx + 0.21, max(yA, yB) + 0.001, 1.39), 'Glass')
        p.box_minmax((x0, (y0 + y1) / 2 - 0.006, 0.0), (x1, (y0 + y1) / 2 + 0.006, 0.012), 'Rubber')   # floor seal
        hx = x0 + 0.10 if name != 'Door_Core' else x1 - 0.10                                     # pull handle
        tube(p, [(hx, yr, 0.85), (hx, yr + inward * 0.06, 0.88), (hx, yr + inward * 0.06, 1.32), (hx, yr, 1.35)],
             0.014, 'Chrome', n=10)
    return mk(name, f, bevel=0.002)


def build_status():
    bo, lamps, _ = SP.build_status_panel(MATS, STATUS)
    c = V(STATUS)
    R = Matrix.Translation(c) @ Matrix.Rotation(pi, 4, 'Z') @ Matrix.Translation(-c)
    for o in [bo] + list(lamps.values()):                                                      # face the corridor
        o.data.transform(R)
    return SP.name_beacon(bo, lamps)


# =============================================================================
# assembly
# =============================================================================

def build_theatre():
    build_materials()
    MEAS.clear()
    objs = [build_body(), build_shell(), build_table(), build_drape(), build_light_arms(),
            build_dome('Dome_1', *DOMES[0]), build_dome('Dome_2', *DOMES[1]), build_anaesthesia(), build_trolley(),
            build_roof(),
            build_leaf('Door_In', IN_X, DOOR_W, HR - WALL_T, -1),
            build_leaf('Door_Out', OUT_X, DOOR_W, HR, 1),
            build_leaf('Door_Core', CORE_X, CORE_W, -HR + WALL_T, 1)]
    return objs + build_status()


LEAF_Y = HR - WALL_T - LEAF_GAP - LEAF_T / 2
LOD_PLAN = {'Body': (0.35, 0.10), 'Shell': (0.6, 'proxy'), 'OperatingTable': (0.40, 0.12), 'Drape': (0.5, 0.2),
            'SurgicalLight': (0.45, 0.15), 'Dome_1': (0.40, 0.12), 'Dome_2': (0.40, 0.12),
            'AnaesthesiaMachine': (0.40, 0.12), 'InstrumentTrolley': (0.40, 0.12), 'Roof': (0.5, 0.25),
            'Door_In': (0.5, 0.25), 'Door_Out': (0.5, 0.25), 'Door_Core': (0.5, 0.25), 'Beacon': (0.5, 0.25),
            'Lamp_Green': (0.6, None), 'Lamp_Amber': (0.6, None), 'Lamp_Red': (0.6, None)}
TEXEL_WEIGHTS = {'Body': 0.55, 'Shell': 0.55, 'Shell_P2': 0.55, 'OperatingTable': 1.4, 'Drape': 0.8, 'SurgicalLight': 1.2, 'Dome_1': 1.4,
                 'Dome_2': 1.4, 'AnaesthesiaMachine': 1.5, 'InstrumentTrolley': 1.2, 'Roof': 0.35, 'Door_In': 0.6,
                 'Door_Out': 0.6, 'Door_Core': 0.6, 'Beacon': 1.5}
NODES = {'Body': ((0, 0, 0), NAME),
         'OperatingTable': ((0, 0, 0), NAME),
         'Drape': ((0, 0, TOP_Z + PAD_T), 'OperatingTable'),
         'Place_Occupant_Lie_0': (sock('Place_Occupant_Lie_0'), 'OperatingTable'),
         'SurgicalLight': ((HUB[0], HUB[1], BEAM_Z), NAME),
         'Dome_1': ((DOMES[0][0], DOMES[0][1], DOME_Z + 0.095), 'SurgicalLight'),
         'Dome_2': ((DOMES[1][0], DOMES[1][1], DOME_Z + 0.095), 'SurgicalLight'),
         'AnaesthesiaMachine': ((AM_C[0], AM_C[1], 0), NAME),
         'InstrumentTrolley': ((TX, TY, 0), NAME),
         'SetSocket': (SET, 'InstrumentTrolley'),
         'Roof': ((0, 0, CEIL), NAME),
         'Door_In': ((IN_X, LEAF_Y, 0), NAME),
         'Door_Out': ((OUT_X, HR + LEAF_GAP + LEAF_T / 2, 0), NAME),
         'Door_Core': ((CORE_X, -LEAF_Y, 0), NAME),
         **SP.beacon_nodes(STATUS, NAME),
         **{k: (sock(k), NAME) for k in ('Place_Staff_Work_0', 'Place_Staff_Work_1', 'Place_Staff_Work_2', 'Place_Staff_Sit_3',
                                         'Place_Staff_Stand_4', 'Place_Carrier_1', 'Place_Carrier_2', 'Place_Carrier_3',
                                         'Place_Carrier_0')}}

# LOD2: the static nodes fold into Body (13 theatres in one scene); Drape and Roof stay for their views
LOD2_KEEP = ('Body', 'Drape', 'Roof')
_STATION_LODS = SP.build_lods


def build_lods(objs, plan, proxies=None):
    """station_parts.build_lods; Shell joined into Body at every level, then every LOD2 mesh but LOD2_KEEP's
    joined into Body_LOD2."""
    lods = _STATION_LODS(objs, plan, proxies)
    shell_lods = lods.pop('Shell')
    lods['Body'] = [K.join([b, s], f'Body_LOD{i}') for i, (b, s) in enumerate(zip(lods['Body'], shell_lods))]
    fold = [ls.pop(2) for n, ls in lods.items() if n not in LOD2_KEEP and len(ls) > 2]
    lods['Body'][2] = K.join([lods['Body'][2]] + fold, 'Body_LOD2')
    return lods


# =============================================================================
# --look: measured values, the bed that docks, socket plan, close-ups
# =============================================================================

def _markers():
    """Socket markers for the plan tile: discs where people stand, a plate for the set."""
    import bpy
    cols = {'Surgeon': (0.05, 0.45, 0.15), 'Scrub': (0.05, 0.25, 0.65), 'Anaesthetist': (0.55, 0.05, 0.45),
            'Circulator': (0.75, 0.55, 0.05), 'Set': (0.85, 0.15, 0.05)}
    mats = {}
    for k, c in cols.items():
        m = bpy.data.materials.new('Mark' + k)
        K.finalize_material(K.NB(m, period={}), c, 0.5, 0.0)
        mats['Mark' + k] = m
    p = K.Part('SocketMarkers')
    for key, mk_ in (('Place_Staff_Work_0', 'Surgeon'), ('Place_Staff_Work_1', 'Surgeon'), ('Place_Staff_Work_2', 'Scrub'),
                     ('Place_Staff_Sit_3', 'Anaesthetist'), ('Place_Staff_Stand_4', 'Circulator')):
        x, y, _ = sock(key)
        p.cylinder((x, y, 0.005), (x, y, 1.75), 0.20, 'Mark' + mk_, n=20)
    x, y, z = SET
    p.box((x, y, z + 0.08), (0.30, 0.55, 0.16), 'MarkSet')
    ob = p.build(mats)
    return ob


def preview(lods):
    import bpy
    import hospital_bed as HB
    level0 = [ls[0] for ls in lods.values()]
    by = {n: ls[0] for n, ls in lods.items()}
    bed = HB.build_bed()
    blo, bhi = L.bounds(bed)
    beds = []
    for key in ('Place_Carrier_1', 'Place_Carrier_2', 'Place_Carrier_3', 'Place_Carrier_0'):
        x, y, _ = sock(key)
        for o in bed:
            cp = o.copy()
            bpy.context.scene.collection.objects.link(cp)
            cp.location = (x, y, 0)
            beds.append((key, cp))
    for o in bed:
        bpy.data.objects.remove(o)
    bpy.context.view_layer.update()
    bed_w, bed_l = bhi[0] - blo[0], bhi[1] - blo[1]
    in_objs = [o for k, o in beds if k == 'Place_Carrier_1']
    out_objs = [o for k, o in beds if k == 'Place_Carrier_3']
    tr_objs = [o for k, o in beds if k == 'Place_Carrier_2']
    park_objs = [o for k, o in beds if k == 'Place_Carrier_0']
    am_lo, am_hi = L.bounds([by['AnaesthesiaMachine']])
    tr_lo, tr_hi = L.bounds([by['InstrumentTrolley']])
    an = sock('Place_Staff_Sit_3')
    info = [f'bed (HospitalBed, measured) {bed_w:.3f} x {bed_l:.3f}; door clear {DOOR_W:.2f}: '
            f'{(DOOR_W - bed_w) / 2:.3f} each side on the door axes',
            f'Place_Carrier_1 bed edge to the table pads {IN_X - bed_w / 2 - TOP_W / 2:.3f} (the slide transfer); '
            f'its head end at z {bed_l / 2:.3f}, the anaesthetist at z {an[1]:.2f}, '
            f'{IN_X - bed_w / 2 - an[0]:.3f} to the side',
            f'Place_Carrier_2 bed edge to the pads {-sock("Place_Carrier_2")[0] - bed_w / 2 - TOP_W / 2:.3f}; '
            f'its head end at z {bed_l / 2:.3f}, the anaesthesia machine from z {am_lo[1]:.3f}: '
            f'{am_lo[1] - bed_l / 2:.3f} clear (machine x {am_lo[0]:.3f} .. {am_hi[0]:.3f})',
            f'Place_Carrier_3: sidestep {sock("Place_Carrier_2")[0] - OUT_X:.2f} from the transfer place; bed edge to the '
            f'machine {am_lo[0] - (OUT_X + bed_w / 2):.3f} in x; out of the +Z door head first',
            f'Place_Carrier_0 bed edge to the anteroom-door lane {sock("Place_Carrier_0")[0] - bed_w / 2 - (IN_X + bed_w / 2):.3f};'
            f' to the +X wall {HR - WALL_T - (sock("Place_Carrier_0")[0] + bed_w / 2):.3f}',
            f'instrument trolley x {tr_lo[0]:.3f} .. {tr_hi[0]:.3f}, z {tr_lo[1]:.3f} .. {tr_hi[1]:.3f}; core door x '
            f'{CORE_X - CORE_W / 2:.2f} .. {CORE_X + CORE_W / 2:.2f}']
    inside = [o for o in level0 if o.name.split('_LOD')[0] != 'Roof']
    no_roof = [o for o in level0 if o.name.split('_LOD')[0] not in ('Roof', 'SurgicalLight', 'Dome_1', 'Dome_2')]
    no_drape = [by['OperatingTable']]
    marks = _markers()
    extras = [
        dict(name='plan: sockets, beds In / Transfer / Out / park', loc=(0.0, -0.3, 13.0), target=(0.0, 0.0, 0.0),
             lens=42, objs=no_roof + in_objs + tr_objs + out_objs + park_objs + [marks]),
        dict(name='table, drape off (pads 0.95)', loc=(1.9, -2.3, 1.7), target=(0.0, 0.0, 0.62), lens=32,
             objs=no_drape),
        dict(name='case set-up from the foot', loc=(1.5, -2.3, 1.85), target=(-0.1, 0.3, 1.0), lens=24,
             objs=inside),
        dict(name='head end: anaesthesia machine, pendant', loc=(-0.15, 0.75, 1.75), target=(-1.0, 2.1, 0.95), lens=28,
             objs=inside),
        dict(name='core side: trolley, scrub trough, pendant', loc=(1.2, 1.2, 1.55), target=(-0.2, -3.0, 0.85),
             lens=20, objs=inside),
        dict(name='beds In and Transfer from the front zone, canopy hidden', loc=(-0.6, 8.2, 4.6), target=(-0.3, 0.6, 0.5),
             lens=30, objs=inside + in_objs + tr_objs),
    ]
    ref = dict(size=(bed_w, bed_l, bhi[2] - blo[2]), center=(IN_X, 0.0, 0.0), color=(0.8, 0.22, 0.03))
    rlo, rhi = L.bounds([by['Body']])
    _, top = L.bounds(level0)
    return dict(values=dict(MEAS, room=float(rhi[0] - rlo[0]), ceiling=float(top[2])), reference=ref, extras=extras,
                info=info)


if __name__ == '__main__':
    SP.build_lods = build_lods
    SP.station_main(NAME, build_theatre, LOD_PLAN, NODES, TEXEL_WEIGHTS, turn=SP.STATION_TURN, proxies=shell_proxy,
                    proxy_reach=0.08, preview=preview)
