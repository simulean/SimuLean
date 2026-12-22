"""
SimuLean asset: hospital imaging -- the visuals of the CT and X-ray service places of an emergency department: a CT
scanner (gantry and sliding patient table) and a general X-ray room set (ceiling tube stand, floating table, wall
bucky).  A patient arrives lying on a trolley, which parks beside the table; staff slide the patient across, the
scan or exposure runs, and the patient slides back.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/imaging.py -- [--variant xray] [--bake 2048] [--save 1024]
            [--quick] [--cpu] [--look] [--out DIR]

Outputs
    Assets/SimuLean.Unity/Art/Models/CTGantry/CTGantry.fbx     (+ 5 PNG maps)   default
    Assets/SimuLean.Unity/Art/Models/XRayRoom/XRayRoom.fbx     (+ 5 PNG maps)   --variant xray
    Tools/Blender/build/<Name>.blend

Real-world reference: wide-bore CT scanners -- a gantry about 2.0 m wide, 1.0 m deep and 1.9 m tall with a 0.80 m
bore whose axis is about 1.05 m above the floor, a patient table 2.5 m long whose cradle slides through the bore;
general radiography rooms -- a ceiling-mounted tube on longitudinal rails and a bridge, a telescopic column, a
floating table 2.2 x 0.8 m at 0.85 m with a bucky tray, a wall-mounted vertical detector (chest stand).
Hospital palette (hospital_parts), no marks, no text; each model carries the status indicator of the hospital
service places (station_parts.build_status_panel), so the state view shows free / busy / stopped.

Model frame (the stations' frame): authored front = -Y, exported turned 180 deg (station_parts.STATION_TURN), so
Unity (x, y, z) = authored (x, z, y): front on Unity -Z.  Both tables lie along Unity Z with the patient's head
towards +Z (the lying convention of the theatre table): the CT's gantry and the X-ray's wall bucky are at the
+Z end, the table's foot end at the front.  Origin on the floor at the centre of the footprint.  Coordinates below
are Unity ones.

Hand-over (an imaging trip: to the table and back): the trolley (the ED bay trolley or the stretcher, deck 0.89) parks
at Place_Carrier_0, parallel to the table on its +X side, 0.16 m from the table edge, its centre level with the
Place_Occupant_Lie_0, HEAD END TO +Z -- a carrier's front (local +Z) is its foot end, so a parked trolley's yaw is 180 deg
relative to this model --; the patient slides across sideways (carrier take-off), the radiographer pulling from
Place_Staff_Work_0 on the -X side, the porter pushing from Place_Staff_Stand_1 beyond the trolley.  The approach is a
straight run along the model's Z from the front (pulled head first) or, in a room that turns
the model, the scene's own path to the socket.

CTGantry (specs/CTGantry.json), 2.0 x 1.9 x 3.5 m (gantry 2.0 x 1.0 x 1.9 plus the table 2.5 m in front of it)
    CTGantry                root, on the floor at the footprint centre
    |- Body                 gantry (shell, bore, front panels, side grilles, plinth), table base and housing,
    |                       foot switches (static)
    |- Table                the cradle and its pad, pivot (0, 0.80, -0.55): translate along local +Z,
    |   |                   0 (rest, loading) .. +1.20 (scan: the chest at the scan plane z +1.25)
    |   '- Place_Occupant_Lie_0    on the pad, hips (0, 0.85, -0.55): a lying patient, head towards +Z (into the bore)
    |- Beacon / Lamp_*      status indicator on the gantry front, upper right (0.62, 1.62, 0.795)
    |- Place_Carrier_0        the parked trolley's centre, on the floor (0.80, 0, -0.55)
    |- Place_Staff_Work_0   standing at the table's -X side (-0.60, 0, -0.55), facing +X
    '- Place_Staff_Stand_1         standing beyond the trolley (1.44, 0, -0.55), facing -X
    Gantry: x -1.0 .. +1.0, z +0.75 .. +1.75, bore Oe 0.80 on the axis (x 0, y 1.05), the scan plane z +1.25.
    Table: z -1.75 .. +0.75 (2.5); top of the pad 0.85; the cradle reaches the gantry's back face when slid in.

XRayRoom (specs/XRayRoom.json; --variant xray), 4.90 x 2.95 x 3.62 m -- the equipment of a room, not its walls
(HospitalWall kit): lay the bucky's back plate (Unity z +1.80) against a wall.  The ceiling-hung kit hangs from slim
service beams spanning the room wall to wall at ceiling height (top 2.92), which stay drawn when a camera hides the
roof
    XRayRoom                root, on the floor at the footprint centre
    |- Body                 table (pedestal, skirt, 70 mm top with a pad, bucky tray, rails, foot switch), wall
    |                       bucky (column, detector carriage, grab handles), ceiling rails and hanger clamps (static)
    |- ServiceBeams         three beams across the room (Unity x -2.45 .. +2.45, the design's 5.0 m room) with
    |                       bearing plates on the walls, pivot (0, 2.80, 0): scale local X to fit another room
    |- TubeStand            bridge, carriage, telescopic column, tube, collimator, hoses, pivot (0, 2.72, -0.70)
    |                       over the table centre: translate along local Z (-1.0 .. +1.5) on the rails
    |- Beacon / Lamp_*      status indicator on the table pedestal's foot face (0, 0.40, -1.25)
    |- Place_Occupant_Lie_0        on the table top, hips (0, 0.85, -0.70): a lying patient, head towards +Z
    |- Place_Carrier_0        the parked trolley's centre, on the floor (0.90, 0, -0.70)
    |- Place_Staff_Work_0   standing at the table's -X side (-0.70, 0, -0.70), facing +X
    |- Place_Staff_Stand_1         standing beyond the trolley (1.54, 0, -0.70), facing -X
    '- Place_Occupant_Stand_1          a standing patient at the wall bucky (0, 0, 1.15), facing +Z (walk-in chest views)
    Table top x -0.40 .. +0.40, z -1.80 .. +0.40 at 0.85; tube focus 1.90 (SID 1.05 to the top); wall-bucky
    detector centre 1.40, its face at z +1.42.
"""

import os
import sys
from math import atan2, cos, sin, pi, radians, hypot

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import station_parts as SP                  # noqa: E402
import hospital_parts as HP                 # noqa: E402
import stretcher as ST                      # noqa: E402  (the trolley's envelope: no size typed here)
from mathutils import Vector as V           # noqa: E402

CT, XR = 'CTGantry', 'XRayRoom'

# the trolley that docks with both tables (the stretcher: half width, length, deck)
TROLLEY_HALF_W = ST.HALF_W
TROLLEY_LEN = ST.Y_HEAD - ST.Y_FOOT
TROLLEY_DECK = ST.NODES['RiderSocket'][0][2]
TRANSFER_GAP = 0.16                      # table edge -> trolley edge, a slide board's reach
STAFF_OFF = 0.30                         # a standing person's centre from the edge they work at

# --- CT (authored: x, y = Unity z, z up) ---------------------------------------------------------------------------
G_W, G_H = 2.00, 1.90                    # gantry width, height
G_Y0, G_Y1 = 0.75, 1.75                  # gantry front (fascia) / back face
SHELL_Y0 = 0.80                          # the shell's front face (the fascia stands proud of it)
BORE_R, BORE_Z = 0.40, 1.05              # bore radius, axis height
SCAN_Y = (G_Y0 + G_Y1) / 2               # the scan plane
TAB_Y0, TAB_Y1 = -1.75, 0.75             # table (2.5 m: cradle foot .. gantry face)
CRADLE_Y1 = 0.55                         # the cradle's head end at rest
TABLE_TOP = 0.85
TRAVEL = 1.20
CT_PAT_Y = -0.55                         # the patient's hips at rest
CT_HALF = 0.30                           # the table housing's half width (the widest part next to the trolley)
CT_STATUS = (0.62, SHELL_Y0 - 0.005, 1.62)      # on the crowned front face

# --- X-ray ---------------------------------------------------------------------------------------------------------
XT_HALF, XT_Y0, XT_Y1 = 0.40, -1.80, 0.40      # table top half width, foot / head end
XR_PAT_Y = (XT_Y0 + XT_Y1) / 2                 # -0.70
RAIL_Z = (2.72, 2.80)                          # longitudinal rails (under the ceiling plates, top 2.82)
RAIL_X = 0.55
RAIL_Y = (-1.80, 1.55)
BEAM_Y = (-1.55, -0.20, 1.15)                  # service beams across the room (along X), over the rails
BEAM_Z = (RAIL_Z[1], RAIL_Z[1] + 0.12)         # the beams' underside carries the rails; their top is the ceiling
BEAM_SPAN = 4.90                               # wall to wall: the design's X-ray room, 5.0 between wall centrelines
FOCUS_Z = 1.90                                 # the tube's focal spot
BUCKY_Y = 1.80                                 # the wall bucky's back plate (on the wall)
BUCKY_FACE = 1.42                              # the detector cover's front
BUCKY_C = 1.40                                 # detector centre height
XR_STATUS = (0.0, -1.25, 0.40)

MATS = {}


def build_materials():
    MATS.update(HP.materials(M))
    MATS.update(SP.beacon_materials(M))
    MATS['Light'] = M.lens('Light', (0.95, 0.85, 0.55), emit=0.6)


def mk(name, fn, bevel=0.003):
    return HP.mk(MATS, name, fn, bevel)


# =============================================================================
# geometry helpers
# =============================================================================

def radial(pt, c, d):
    """Move the 2D point `pt` towards (d > 0) or away from (d < 0) the centre `c` by d."""
    dx, dz = pt[0] - c[0], pt[1] - c[1]
    r = hypot(dx, dz)
    k = (r - d) / r
    return (c[0] + dx * k, c[1] + dz * k)


def ring_shell(p, outer, inner_r, centre, stations_out, stations_in, mat, crown=()):
    """A closed solid ring along authored Y: an outer outline `outer` [(x, z)] (convex, around `centre`) and a
    circular hole of radius inner_r on `centre`.  stations_out [(y, inset)] front to back along the outer wall,
    stations_in [(y, outset)] back to front along the hole: chamfered edges come from the insets.  crown
    [(t, dy)]: rings across the back and front faces (t 0 at the hole .. 1 at the outline) standing dy proud of
    them, so the faces bulge a little instead of being flat."""
    n = len(outer)
    angs = [atan2(z - centre[1], x - centre[0]) for x, z in outer]

    def out_ring(y, d):
        return [V((x, y, z)) for x, z in (radial(q, centre, d) for q in outer)]

    def in_ring(y, d):
        r = inner_r + d
        return [V((centre[0] + r * cos(a), y, centre[1] + r * sin(a))) for a in angs]

    def across(a, b, t, y):
        return [V((pa.x + (pb.x - pa.x) * t, y, pa.z + (pb.z - pa.z) * t)) for pa, pb in zip(a, b)]

    rings = [out_ring(y, d) for y, d in stations_out]
    yb, yf = stations_out[-1][0], stations_out[0][0]
    ob, ib = rings[-1], in_ring(*stations_in[0])
    rings += [across(ib, ob, t, yb + dy) for t, dy in sorted(crown, reverse=True)]
    rings += [in_ring(y, d) for y, d in stations_in]
    of, inf = rings[0], rings[-1]
    rings += [across(inf, of, t, yf - dy) for t, dy in sorted(crown)]
    assert all(len(r) == n for r in rings)
    p.loft(rings, mat, wrap=True)


def revolve(p, profile, mat, centre, n=48):
    """A closed (y, r) profile revolved about the authored Y axis through centre (x, z): a solid ring."""
    rings = []
    for y, r in profile:
        rings.append([V((centre[0] + r * cos(2 * pi * k / n), y, centre[1] + r * sin(2 * pi * k / n)))
                      for k in range(n)])
    p.loft(rings, mat, wrap=True)


def slab_y(p, w, h, r, cx, cz, y0, y1, mat, seg=3):
    """A rounded-edge bar along Y: rounded rectangle w x h (radius r) in x-z centred on (cx, cz), y0 .. y1."""
    p.extrude(K.rrect(w, h, r, seg, cx, cz), 'Y', y0, y1, mat)


def block_z(p, w0, d0, w1, d1, cx, cy, z0, z1, r, mat, seg=3):
    """A rounded block standing on z0, tapering from w0 x d0 to w1 x d1 at z1 (corner radius r)."""
    rings = [[V((x, y, z)) for x, y in K.rrect(w, d, r, seg, cx, cy)] for w, d, z in ((w0, d0, z0), (w1, d1, z1))]
    p.loft(rings, mat)


def grab_bar(p, x, y0, y1, z, standoff, mat='Chrome', r=0.014):
    """A handle bar along Y at height z from y0 to y1, on two standoffs reaching towards -X by `standoff` from x."""
    p.cylinder((x - standoff, y0, z), (x - standoff, y1, z), r, mat, n=10)
    for y in (y0, y1):
        p.cylinder((x, y, z), (x - standoff, y, z), r * 0.9, mat, n=8)


# =============================================================================
# CT
# =============================================================================

def ct_gantry(p):
    cz = G_H / 2 + 0.05                                     # outline centre (the shell stands on the plinth at 0.10)
    outer = K.rrect(G_W, G_H - 0.10, 0.2, 11, 0.0, cz, radii=(0.58, 0.58, 0.22, 0.22))
    c = (0.0, BORE_Z)
    e = 0.025                                               # edge chamfer
    hole = 0.47                                             # the shell's hole (the bore liner sits in it)
    ring_shell(p, outer, hole, c,
               [(SHELL_Y0, e), (SHELL_Y0 + e, 0.0), (G_Y1 - e, 0.0), (G_Y1, e)],
               [(G_Y1, e), (G_Y1 - e, 0.0), (SHELL_Y0 + e, 0.0), (SHELL_Y0, e)], 'Shroud',
               crown=((0.25, 0.004), (0.55, 0.006), (0.85, 0.003)))
    # a darker band round the shell, set in a little (the cover joint)
    band = [radial(q, (0.0, cz), -0.004) for q in outer]
    ring_shell(p, band, hole + 0.02, c, [(1.22, 0.004), (1.24, 0.0), (1.30, 0.0), (1.32, 0.004)],
               [(1.32, 0.0), (1.22, 0.0)], 'Grey')
    # bore liner: front flare (the fascia ring), the tunnel, a small rear flare
    revolve(p, [(SHELL_Y0 + 0.002, 0.66), (G_Y0 + 0.012, 0.66), (G_Y0, 0.645), (G_Y0, 0.57), (0.84, 0.43),
                (0.89, BORE_R), (G_Y1 - 0.06, BORE_R), (G_Y1 - 0.002, 0.45), (G_Y1 - 0.002, 0.50),
                (G_Y1 - 0.03, 0.50), (G_Y1 - 0.03, hole + 0.01), (SHELL_Y0 + 0.03, hole + 0.01)], 'White', c)
    revolve(p, [(SHELL_Y0 - 0.004, 0.70), (G_Y0 + 0.016, 0.70), (G_Y0 + 0.012, 0.665), (SHELL_Y0 - 0.004, 0.665)],
            'Teal', c)                                       # the accent ring round the fascia
    # front: two control panels beside the bore, a laser-marker window above it, a display strip
    for sx in (1, -1):
        x = sx * 0.84
        p.box_minmax((x - 0.12, SHELL_Y0 - 0.05, 0.90), (x + 0.12, SHELL_Y0, 1.16), 'Shroud')
        p.box_minmax((x - 0.10, SHELL_Y0 - 0.052, 0.93), (x + 0.10, SHELL_Y0 - 0.05, 1.13), 'Grey')
        for k in range(4):
            bx = x - 0.06 + (k % 2) * 0.12
            bz = 0.98 + (k // 2) * 0.09
            p.cylinder((bx, SHELL_Y0 - 0.052, bz), (bx, SHELL_Y0 - 0.062, bz), 0.018,
                       'Teal' if k == 0 else 'Black', n=12)
    p.box_minmax((-0.16, SHELL_Y0 - 0.006, BORE_Z + 0.72), (0.16, SHELL_Y0, BORE_Z + 0.745), 'Black')  # laser
    p.box_minmax((-0.80, SHELL_Y0 - 0.017, 1.56), (-0.50, SHELL_Y0, 1.68), 'Black')    # display (upper left)
    p.box_minmax((-0.785, SHELL_Y0 - 0.019, 1.572), (-0.515, SHELL_Y0 - 0.017, 1.668), 'Screen')
    # side grilles (cooling) on both side walls, slats proud of the shell
    for sx in (1, -1):
        x0 = sx * (G_W / 2)
        for k in range(9):
            z = 0.45 + k * 0.09
            p.box_minmax((min(x0, x0 + sx * 0.008), 1.05, z), (max(x0, x0 + sx * 0.008), 1.50, z + 0.035), 'Grey')
    # back: the rear bore funnel, the service panels' seams, two handle recesses, the cable entry at the floor
    revolve(p, [(G_Y1 - 0.004, 0.64), (G_Y1 + 0.006, 0.64), (G_Y1 + 0.009, 0.62), (G_Y1 + 0.009, 0.55),
                (G_Y1 - 0.03, 0.44), (G_Y1 - 0.05, BORE_R + 0.004), (G_Y1 - 0.05, 0.47),
                (G_Y1 - 0.004, 0.47)], 'Shroud', c)
    revolve(p, [(G_Y1 + 0.004, 0.68), (G_Y1 + 0.007, 0.68), (G_Y1 + 0.007, 0.645), (G_Y1 + 0.004, 0.645)],
            'Teal', c)
    yb = G_Y1 + 0.004                                       # proud of the crowned back face
    for x0, x1, z0, z1 in ((-0.92, -0.72, 0.36, 1.30), (0.72, 0.92, 0.36, 1.30), (-0.60, 0.60, 0.16, 0.34)):
        for xa, xb, za, zb in ((x0, x1, z0, z0), (x0, x1, z1, z1), (x0, x0, z0, z1), (x1, x1, z0, z1)):
            p.box_minmax((xa - 0.004, G_Y1 - 0.01, za - 0.004), (xb + 0.004, yb + 0.002, zb + 0.004), 'Black')
    for sx in (1, -1):
        p.box_minmax((sx * 0.82 - 0.05, yb, 0.78), (sx * 0.82 + 0.05, yb + 0.006, 0.82), 'Grey')   # handle recesses
    p.box_minmax((0.66, G_Y1 - 0.12, 0.0), (0.92, G_Y1 + 0.006, 0.22), 'Grey')           # cable entry box
    p.box_minmax((0.69, G_Y1 + 0.006, 0.03), (0.89, G_Y1 + 0.009, 0.19), 'Black')         # its grommet plate
    for k in range(3):
        cx = 0.73 + k * 0.06
        p.cylinder((cx, G_Y1 + 0.009, 0.11), (cx, G_Y1 + 0.013, 0.11), 0.020, 'Rubber', n=12)
    # plinth, set back from the shell
    p.box_minmax((-0.80, G_Y0 + 0.12, 0.0), (0.80, G_Y1 - 0.10, 0.11), 'Grey')


def ct_table_base(p):
    yc = -0.60
    block_z(p, 0.70, 1.40, 0.70, 1.40, 0.0, yc, 0.0, 0.05, 0.08, 'Grey')                  # footplate
    block_z(p, 0.52, 0.95, 0.44, 0.80, 0.0, yc, 0.05, 0.68, 0.06, 'Shroud')               # lift column shroud
    slab_y(p, 2 * CT_HALF, 0.10, 0.035, 0.0, 0.73, -1.55, 0.70, 'Shroud')                  # upper housing
    slab_y(p, 2 * CT_HALF + 0.01, 0.02, 0.008, 0.0, 0.70, -1.56, 0.71, 'Teal')              # accent line
    # head support where the housing meets the gantry
    block_z(p, 0.46, 0.20, 0.40, 0.16, 0.0, 0.60, 0.05, 0.68, 0.05, 'Shroud')
    # foot switches on both sides of the base
    for sx in (1, -1):
        x = sx * 0.50
        p.box_minmax((x - 0.10, -0.85, 0.0), (x + 0.10, -0.60, 0.05), 'Grey')
        p.box_minmax((x - 0.08, -0.83, 0.05), (x + 0.08, -0.66, 0.065), 'Rubber')
        p.cylinder((sx * 0.35, -0.72, 0.02), (x - sx * 0.10, -0.72, 0.02), 0.008, 'Black', n=6)   # cable


def ct_cradle(p):
    foot = TAB_Y0 + 0.09                                    # the board's foot end (its handle reaches TAB_Y0)
    slab_y(p, 0.52, 0.035, 0.012, 0.0, 0.7985, foot, CRADLE_Y1, 'Shroud')                  # cradle board
    slab_y(p, 0.46, 0.034, 0.014, 0.0, TABLE_TOP - 0.017, foot + 0.04, 0.28, 'Vinyl')      # pad
    # head holder at the head end: a shallow cup
    p.box_minmax((-0.13, 0.30, 0.816), (0.13, CRADLE_Y1 - 0.02, 0.83), 'Shroud')
    for sx in (1, -1):
        p.box_minmax((sx * 0.13 - 0.02, 0.30, 0.816), (sx * 0.13 + 0.02, CRADLE_Y1 - 0.02, 0.89), 'Shroud')
    p.box_minmax((-0.11, 0.32, 0.83), (0.11, CRADLE_Y1 - 0.04, 0.845), 'Vinyl')
    # the foot-end handle (a loop on the end cap) and the strap slots along the sides
    p.box_minmax((-0.24, foot - 0.02, 0.78), (0.24, foot, 0.84), 'Grey')                  # end cap
    HP.tube_path(p, [(-0.14, foot - 0.01, 0.83), (-0.14, TAB_Y0 + 0.014, 0.86), (0.14, TAB_Y0 + 0.014, 0.86),
                     (0.14, foot - 0.01, 0.83)], 0.014, 'Grey')
    for y in (-1.20, -0.30):
        for sx in (1, -1):
            p.box_minmax((sx * 0.262 - 0.004, y, 0.79), (sx * 0.262 + 0.004, y + 0.06, 0.81), 'Black')


def build_ct():
    build_materials()

    def body(p):
        ct_gantry(p)
        ct_table_base(p)
    b = mk('Body', body, bevel=0.004)
    t = mk('Table', ct_cradle)
    bo, lamps, _ = SP.build_status_panel(MATS, CT_STATUS)
    return [b, t] + SP.name_beacon(bo, lamps)


def ct_trolley_x():
    return CT_HALF + TRANSFER_GAP + TROLLEY_HALF_W


CT_LODS = {'Body': (0.45, 0.15), 'Table': (0.5, 0.2), **SP.BEACON_LODS}
CT_WEIGHTS = {'Body': 1.0, 'Table': 1.0, 'Beacon': 1.5}
CT_NODES = {'Body': ((0, 0, 0), CT),
            'Table': ((0, CT_PAT_Y, 0.80), CT),
            'Place_Occupant_Lie_0': ((0, CT_PAT_Y, TABLE_TOP), 'Table'),
            **SP.beacon_nodes(CT_STATUS, CT),
            'Place_Carrier_0': ((ct_trolley_x(), CT_PAT_Y, 0), CT),
            'Place_Staff_Work_0': ((-(CT_HALF + STAFF_OFF), CT_PAT_Y, 0), CT),
            'Place_Staff_Stand_1': ((ct_trolley_x() + TROLLEY_HALF_W + STAFF_OFF, CT_PAT_Y, 0), CT)}


# =============================================================================
# X-ray room
# =============================================================================

def xr_table(p):
    yc = (XT_Y0 + XT_Y1) / 2
    slab_y(p, 0.60, 0.60, 0.03, 0.0, 0.30, -1.25, -0.15, 'Grey')                         # pedestal
    p.box_minmax((-0.31, -1.26, 0.0), (0.31, -0.14, 0.06), 'Black')                     # kick plinth
    slab_y(p, 0.70, 0.14, 0.03, 0.0, 0.67, -1.30, -0.10, 'Shroud')                      # skirt
    for k in range(3):                                                                  # table-side buttons (-X)
        p.cylinder((-0.35, -1.05 + k * 0.08, 0.67), (-0.358, -1.05 + k * 0.08, 0.67), 0.016,
                   'Teal' if k == 0 else 'Black', n=10)
    slab_y(p, 0.71, 0.02, 0.008, 0.0, 0.71, -1.31, -0.09, 'Teal')                       # accent line on the skirt
    # floating top: a 50 mm board with radiused edges and a 20 mm pad (70 mm, its top at TABLE_TOP)
    board = (TABLE_TOP - 0.07, TABLE_TOP - 0.02)
    slab_y(p, 2 * XT_HALF, board[1] - board[0], 0.022, 0.0, sum(board) / 2, XT_Y0, XT_Y1, 'White')
    slab_y(p, 2 * XT_HALF - 0.06, 0.024, 0.010, 0.0, TABLE_TOP - 0.012, XT_Y0 + 0.05, XT_Y1 - 0.05, 'Vinyl')
    tray = (0.745, board[0])
    p.box_minmax((-0.33, yc - 0.25, tray[0]), (0.33, yc + 0.25, tray[1]), 'Grey')         # bucky tray
    p.box_minmax((-0.336, yc - 0.24, tray[0] + 0.005), (-0.33, yc + 0.24, tray[1] - 0.005), 'Teal')  # its front
    grab_bar(p, -0.336, yc - 0.12, yc + 0.12, sum(tray) / 2, 0.035, r=0.010)            # handle, radiographer side
    for sx in (1, -1):                                                                   # accessory rails
        x = sx * (XT_HALF + 0.018)
        zr = sum(board) / 2
        p.box_minmax((x - 0.006, XT_Y0 + 0.20, zr - 0.012), (x + 0.006, XT_Y1 - 0.20, zr + 0.012), 'Chrome')
        for y in (XT_Y0 + 0.25, yc, XT_Y1 - 0.25):
            p.box_minmax((min(x, sx * XT_HALF) - 0.006, y - 0.015, zr - 0.008), (max(x, sx * XT_HALF) + 0.002,
                                                                              y + 0.015, zr + 0.008), 'Chrome')
    p.box_minmax((-0.46, -1.20, 0.0), (-0.36, -0.30, 0.05), 'Grey')                      # foot switch bar (-X)
    p.box_minmax((-0.45, -0.95, 0.05), (-0.37, -0.75, 0.062), 'Teal')


def xr_bucky(p):
    p.box_minmax((-0.25, BUCKY_Y - 0.35, 0.0), (0.25, BUCKY_Y, 0.03), 'Grey')            # floor plate
    p.box_minmax((-0.18, BUCKY_Y - 0.03, 0.05), (0.18, BUCKY_Y, 2.10), 'Grey')           # wall plate
    block_z(p, 0.20, 0.15, 0.20, 0.15, 0.0, BUCKY_Y - 0.105, 0.03, 2.08, 0.03, 'Shroud')  # column
    p.box_minmax((-0.06, BUCKY_Y - 0.185, 0.20), (0.06, BUCKY_Y - 0.178, 1.95), 'Grey')   # carriage slot
    # detector carriage: a rounded housing facing -Y, the detector cover a lighter inset with centring lines
    p.extrude(K.rrect(0.60, 0.64, 0.05, 4, 0.0, BUCKY_C), 'Y', BUCKY_FACE, BUCKY_Y - 0.18, 'Shroud')
    p.extrude(K.rrect(0.61, 0.65, 0.054, 4, 0.0, BUCKY_C), 'Y', BUCKY_FACE + 0.02, BUCKY_FACE + 0.04, 'Teal')
    p.box_minmax((-0.101, BUCKY_Y - 0.15, 0.30), (0.101, BUCKY_Y - 0.12, 0.33), 'Teal')    # band on the column
    p.box_minmax((-0.25, BUCKY_FACE - 0.004, BUCKY_C - 0.26), (0.25, BUCKY_FACE, BUCKY_C + 0.26), 'Linen')
    p.box_minmax((-0.25, BUCKY_FACE - 0.006, BUCKY_C - 0.003), (0.25, BUCKY_FACE - 0.004, BUCKY_C + 0.003), 'Grey')
    p.box_minmax((-0.003, BUCKY_FACE - 0.006, BUCKY_C - 0.26), (0.003, BUCKY_FACE - 0.004, BUCKY_C + 0.26), 'Grey')
    for k in range(3):                                                                   # chamber marks (AEC)
        p.box_minmax((-0.12 + k * 0.12 - 0.02, BUCKY_FACE - 0.006, BUCKY_C + 0.08),
                     (-0.12 + k * 0.12 + 0.02, BUCKY_FACE - 0.004, BUCKY_C + 0.12), 'Teal')
    for sx in (1, -1):                                                                   # vertical grab handles
        x = sx * 0.37
        p.cylinder((x, BUCKY_FACE + 0.05, BUCKY_C - 0.22), (x, BUCKY_FACE + 0.05, BUCKY_C + 0.22), 0.014, 'Chrome',
                   n=10)
        for zz in (BUCKY_C - 0.22, BUCKY_C + 0.22):
            p.cylinder((x, BUCKY_FACE + 0.05, zz), (sx * 0.30, BUCKY_FACE + 0.05, zz), 0.012, 'Chrome', n=8)
    p.cylinder((-0.30, BUCKY_FACE - 0.02, BUCKY_C + 0.40), (0.30, BUCKY_FACE - 0.02, BUCKY_C + 0.40), 0.014,
               'Chrome', n=10)                                                           # arms-up bar
    for sx in (1, -1):
        p.cylinder((sx * 0.28, BUCKY_FACE - 0.02, BUCKY_C + 0.40), (sx * 0.28, BUCKY_FACE + 0.02,
                                                                     BUCKY_C + 0.30), 0.012, 'Chrome', n=8)


def xr_ceiling(p):
    for sx in (1, -1):
        x = sx * RAIL_X
        p.box_minmax((x - 0.05, RAIL_Y[0], RAIL_Z[0] + 0.02), (x + 0.05, RAIL_Y[1], RAIL_Z[1]), 'Grey')   # rail
        p.box_minmax((x - 0.035, RAIL_Y[0], RAIL_Z[0]), (x + 0.035, RAIL_Y[1], RAIL_Z[0] + 0.02), 'Shroud')
        for y in (RAIL_Y[0], RAIL_Y[1]):                                                 # end stops
            p.box_minmax((x - 0.055, y - 0.02, RAIL_Z[0] - 0.01), (x + 0.055, y + 0.02, RAIL_Z[1]), 'Black')
        for y in BEAM_Y:                                                                 # hanger clamps
            p.box_minmax((x - 0.07, y - 0.06, RAIL_Z[1]), (x + 0.07, y + 0.06, RAIL_Z[1] + 0.012), 'Grey')


def xr_beams(p):
    """Slim service beams across the room at ceiling height, wall to wall, with a bearing plate on each wall: the
    ceiling-hung kit hangs from them, so they stay drawn when a camera hides the roof."""
    h = BEAM_SPAN / 2
    for y in BEAM_Y:
        p.extrude(K.rrect(0.10, BEAM_Z[1] - BEAM_Z[0], 0.01, 2, y, sum(BEAM_Z) / 2), 'X', -h + 0.012, h - 0.012,
                  'White')
        p.box_minmax((-h + 0.012, y - 0.051, BEAM_Z[0] + 0.03), (h - 0.012, y + 0.051, BEAM_Z[0] + 0.045), 'Grey')
        for sx in (1, -1):
            xa, xb = sorted((sx * h, sx * (h - 0.012)))
            p.box_minmax((xa, y - 0.10, BEAM_Z[0] - 0.05), (xb, y + 0.10, BEAM_Z[1] + 0.03), 'Grey')


def xr_tube_stand(p):
    yt = XR_PAT_Y
    for dy in (-0.18, 0.18):                                                             # bridge beams
        p.box_minmax((-0.70, yt + dy - 0.04, 2.62), (0.70, yt + dy + 0.04, 2.70), 'Shroud')
    for sx in (1, -1):                                                                   # end trucks on the rails
        p.box_minmax((sx * RAIL_X - 0.07, yt - 0.26, 2.66), (sx * RAIL_X + 0.07, yt + 0.26, RAIL_Z[0]), 'Grey')
        p.box_minmax((sx * 0.70 - 0.01, yt - 0.24, 2.60), (sx * 0.70 + 0.01, yt + 0.24, 2.70), 'Grey')
    block_z(p, 0.50, 0.44, 0.50, 0.44, 0.0, yt, 2.44, 2.62, 0.05, 'Shroud')               # carriage
    p.box_minmax((-0.252, yt - 0.222, 2.50), (0.252, yt + 0.222, 2.52), 'Teal')
    # telescopic column, three sections
    for (h, z0, z1) in ((0.10, 2.22, 2.44), (0.085, 2.07, 2.23), (0.07, 1.99, 2.08)):
        block_z(p, 2 * h, 2 * h, 2 * h, 2 * h, 0.0, yt, z0, z1, 0.015, 'Shroud')
    p.box_minmax((-0.07, yt - 0.07, 1.98), (0.07, yt + 0.07, 2.02), 'Grey')               # collar on the tube
    # tube housing along X, end caps, the collimator under it with its light window, handles and a display
    p.cylinder((-0.24, yt, FOCUS_Z), (0.24, yt, FOCUS_Z), 0.11, 'Shroud', n=24)
    for sx in (1, -1):
        p.cylinder((sx * 0.24, yt, FOCUS_Z), (sx * 0.27, yt, FOCUS_Z), 0.085, 'Grey', n=20)
        p.cylinder((sx * 0.17, yt, FOCUS_Z), (sx * 0.19, yt, FOCUS_Z), 0.113, 'Teal', n=24)
    block_z(p, 0.24, 0.26, 0.22, 0.24, 0.0, yt, FOCUS_Z - 0.28, FOCUS_Z - 0.09, 0.02, 'Shroud')
    p.box_minmax((-0.08, yt - 0.08, FOCUS_Z - 0.284), (0.08, yt + 0.08, FOCUS_Z - 0.278), 'Light')
    block_z(p, 0.245, 0.265, 0.245, 0.265, 0.0, yt, FOCUS_Z - 0.27, FOCUS_Z - 0.25, 0.02, 'Teal')
    p.box_minmax((-0.10, yt - 0.132, FOCUS_Z - 0.24), (0.10, yt - 0.12, FOCUS_Z - 0.12), 'Black')   # display (-Y)
    p.box_minmax((-0.09, yt - 0.134, FOCUS_Z - 0.23), (0.09, yt - 0.132, FOCUS_Z - 0.13), 'Screen')
    for sx in (1, -1):                                                                   # collimator handles
        HP.tube_path(p, [(sx * 0.11, yt - 0.06, FOCUS_Z - 0.14), (sx * 0.17, yt - 0.06, FOCUS_Z - 0.16),
                         (sx * 0.17, yt + 0.06, FOCUS_Z - 0.16), (sx * 0.11, yt + 0.06, FOCUS_Z - 0.14)],
                     0.012, 'Grey')
    # the two high-voltage hoses looping from the carriage to the tube's ends
    for sx in (1, -1):
        pts = [(sx * 0.20, yt + 0.10, 2.46), (sx * 0.34, yt + 0.12, 2.36), (sx * 0.42, yt + 0.10, 2.18),
               (sx * 0.42, yt + 0.06, 2.00), (sx * 0.36, yt + 0.02, 1.90), (sx * 0.27, yt, FOCUS_Z)]
        HP.tube_path(p, pts, 0.022, 'Grey', n=10)


def build_xr():
    build_materials()

    def body(p):
        xr_table(p)
        xr_bucky(p)
        xr_ceiling(p)
    b = mk('Body', body, bevel=0.004)
    t = mk('TubeStand', xr_tube_stand)
    s = mk('ServiceBeams', xr_beams)
    bo, lamps, _ = SP.build_status_panel(MATS, XR_STATUS)
    return [b, t, s] + SP.name_beacon(bo, lamps)


def xr_trolley_x():
    return XT_HALF + TRANSFER_GAP + TROLLEY_HALF_W


XR_LODS = {'Body': (0.45, 0.15), 'TubeStand': (0.5, 0.2), 'ServiceBeams': (0.6, 0.3), **SP.BEACON_LODS}
XR_WEIGHTS = {'Body': 1.0, 'TubeStand': 1.2, 'ServiceBeams': 0.4, 'Beacon': 1.5}
XR_NODES = {'Body': ((0, 0, 0), XR),
            'ServiceBeams': ((0, 0, BEAM_Z[0]), XR),
            'TubeStand': ((0, XR_PAT_Y, RAIL_Z[0]), XR),
            **SP.beacon_nodes(XR_STATUS, XR),
            'Place_Occupant_Lie_0': ((0, XR_PAT_Y, TABLE_TOP), XR),
            'Place_Carrier_0': ((xr_trolley_x(), XR_PAT_Y, 0), XR),
            'Place_Staff_Work_0': ((-(XT_HALF + STAFF_OFF), XR_PAT_Y, 0), XR),
            'Place_Staff_Stand_1': ((xr_trolley_x() + TROLLEY_HALF_W + STAFF_OFF, XR_PAT_Y, 0), XR),
            'Place_Occupant_Stand_1': ((0, 1.15, 0), XR)}


# =============================================================================
# --look: measured values, the trolley as the reference box, close-ups
# =============================================================================

def _verts(ob):
    return [ob.matrix_world @ v.co for v in ob.data.vertices]


def _trolley_ref(x, y):
    return dict(size=(2 * TROLLEY_HALF_W, TROLLEY_LEN, TROLLEY_DECK), center=(x, y, 0.0), color=(0.10, 0.45, 0.42))


def ct_preview(lods):
    body, table = lods['Body'][0], lods['Table'][0]
    g = [v for v in _verts(body) if v.y >= G_Y0 - 1e-4]
    tv = _verts(table)
    bore = min(hypot(v.x, v.z - BORE_Z) for v in _verts(body) if G_Y0 + 0.1 < v.y < G_Y1 - 0.05)
    values = {'gantry_width': max(v.x for v in g) - min(v.x for v in g),
              'gantry_depth': max(v.y for v in g) - min(v.y for v in g),
              'gantry_height': max(v.z for v in g),
              'table_length': G_Y0 - min(v.y for v in tv),
              'table_top': max(v.z for v in tv if TAB_Y0 + 0.1 < v.y < 0.28),
              'bore_diameter': 2 * bore,
              'bore_centre': BORE_Z,
              'table_travel': TRAVEL}
    # the table slid in, for one close-up
    import bpy
    slid = table.copy()
    slid.data = table.data
    bpy.context.scene.collection.objects.link(slid)
    slid.location = table.location + V((0, TRAVEL, 0))
    rest = [o for ls in lods.values() for o in ls[:1] if o is not table]
    head = max(v.y for v in tv) + TRAVEL
    info = [f'table slid in: cradle head end y {head:.3f} (gantry back {G_Y1:.2f}); hips at '
            f'{CT_PAT_Y + TRAVEL:+.3f}, scan plane {SCAN_Y:+.3f}',
            f'trolley at Place_Carrier_0: inner edge {ct_trolley_x() - TROLLEY_HALF_W:.3f} (housing edge '
            f'{CT_HALF:.2f}), deck {TROLLEY_DECK:.2f} vs table top {TABLE_TOP:.2f}; parked yaw 180 (head end +Z)']
    return dict(values=values, info=info, reference=_trolley_ref(ct_trolley_x(), CT_PAT_Y), extras=[
        dict(name='bore and front panel', loc=(0.9, -0.9, 1.35), target=(0.0, G_Y0, 1.05), lens=30),
        dict(name='table slid in 1.2 m', loc=(2.6, -2.4, 1.9), target=(0.0, 0.6, 0.9), lens=30,
             objs=rest + [slid]),
        dict(name='cradle foot end', loc=(0.7, -2.6, 1.15), target=(0.0, -1.6, 0.8), lens=40),
        dict(name='side grille, rear', loc=(2.2, 2.9, 1.3), target=(0.6, 1.3, 0.9), lens=30)])


def xr_preview(lods):
    body, tube = lods['Body'][0], lods['TubeStand'][0]
    bv = _verts(body)
    top = [v for v in bv if TABLE_TOP - 0.07 - 1e-4 <= v.z <= TABLE_TOP + 1e-4 and abs(v.x) <= XT_HALF + 1e-3
           and XT_Y0 - 1e-3 <= v.y <= XT_Y1 + 1e-3]
    focus = FOCUS_Z
    values = {'table_length': max(v.y for v in top) - min(v.y for v in top),
              'table_width': max(v.x for v in top) - min(v.x for v in top),
              'table_top': max(v.z for v in bv if abs(v.x) <= XT_HALF + 1e-3 and XT_Y0 <= v.y <= XT_Y1 and
                               v.z < 1.0),
              'focus_height': focus,
              'sid_table': focus - TABLE_TOP,
              'bucky_centre': BUCKY_C,
              'rail_height': RAIL_Z[0],
              'top_thickness': TABLE_TOP - min(v.z for v in top),
              'beam_span': max(v.x for v in _verts(lods['ServiceBeams'][0])) * 2,
              'tube_low': min(v.z for v in _verts(tube))}
    info = [f'trolley at Place_Carrier_0: inner edge {xr_trolley_x() - TROLLEY_HALF_W:.3f} (table edge '
            f'{XT_HALF:.2f}), deck {TROLLEY_DECK:.2f} vs table top {TABLE_TOP:.2f}; parked yaw 180 (head end +Z)',
            f'clear height under the collimator over the table: {values["tube_low"] - TABLE_TOP:.3f}']
    return dict(values=values, info=info, reference=_trolley_ref(xr_trolley_x(), XR_PAT_Y), extras=[
        dict(name='tube head and collimator', loc=(0.9, -2.0, 2.0), target=(0.0, XR_PAT_Y, 1.75), lens=40),
        dict(name='wall bucky', loc=(0.9, -0.4, 1.5), target=(0.0, BUCKY_Y, 1.35), lens=30),
        dict(name='table, bucky tray (-X side)', loc=(-1.7, -1.9, 1.1), target=(0.0, XR_PAT_Y, 0.6), lens=30),
        dict(name='ceiling rails and bridge', loc=(1.6, -2.6, 1.6), target=(0.0, -0.3, 2.6), lens=28)])


def _variant():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    if '--variant' in argv:
        i = argv.index('--variant')
        v = argv[i + 1]
        del sys.argv[sys.argv.index('--') + 1 + i:sys.argv.index('--') + 3 + i]
        if v not in ('ct', 'xray'):
            raise SystemExit(f'--variant {v}: ct or xray')
        return v
    return 'ct'


if __name__ == '__main__':
    if _variant() == 'xray':
        SP.station_main(XR, build_xr, XR_LODS, XR_NODES, XR_WEIGHTS, turn=SP.STATION_TURN, preview=xr_preview)
    else:
        SP.station_main(CT, build_ct, CT_LODS, CT_NODES, CT_WEIGHTS, turn=SP.STATION_TURN, preview=ct_preview)
