"""
SimuLean asset: treatment bay kit -- the visual of one slot of a bay pool: emergency-department majors / resus
cubicle (EdTreatmentBay), pre-op holding bay (PreOpBay), recovery bay (PacuBay) and the anteroom's trolley wall
(AnteroomTrolleyWall).  One script, one width parameter (--variant): a bed-head service panel, low capped side
screens, a curtain on a ceiling-height track carried by slim posts, the bay's own carrier parked when the slot is
empty, an IV pole; in the majors bay also a medication cart, a crash cart (resus) and a visitor chair.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/ed_treatment_bay.py -- --variant majors --look --quick
    blender -b --factory-startup -P Tools/Blender/assets/ed_treatment_bay.py -- --variant majors [--bake 2048]
            [--save 1024] [--quick]
    --variant majors | preop | pacu | anteroom   (default majors; the majors --look sheet also shows the others)

Outputs (per variant)
    Assets/SimuLean.Unity/Art/Models/<Name>/<Name>.fbx   (+ 5 PNG maps)     Name: EdTreatmentBay, PreOpBay, PacuBay,
    Tools/Blender/build/<Name>.blend                                                  AnteroomTrolleyWall

Real-world reference: emergency-department majors cubicles 3.6 x 3.3 m (12 m2) with a 3.0 m curtained front;
pre-op holding bays 2.5 x 3.0 m and recovery bays 2.8 x 3.0 m; a horizontal bed-head unit 1.6 m high, 0.2 m narrower
than the bay (medical gases, power, nurse call, light, monitor on a wall arm, suction); a curtain track at 2.60 m
carrying a 2.0 m curtain with a 0.5 m open mesh band; IV stand, procedure / medication cart, resuscitation (crash)
cart with defibrillator, oxygen and back board.  Hospital palette (hospital_parts), no marks.  Specs:
specs/<Name>.json.

Cut-away convention: the side screens stop at 1.60 m with a capped top (the walls' cut height), the track rides on
two slim posts instead of a header, and the closed curtain covers only the half of the opening on +X, so a
closed bay still shows its patient to a camera in front; the open curtain is a separate bunched mesh.

Frame as the stations: authored front = -Y (the corridor side, the curtain), exported turned 180 deg
(station_parts.STATION_TURN) to the library's model frame -- front on Unity -Z, head-wall on Unity +Z; Unity (x, y, z)
= authored (x, z, y) --, origin on the floor at the bay centre.  A bay whose curtain faces -Z stands at yaw 0, one
facing +Z at 180.

The bay's own carrier is built by its own script's builders and joined into one node, so the parked one and the
carrier the patient rides look the same: the hospital stretcher (stretcher.py, deck 0.89) in the majors bay, the
HospitalBed (hospital_bed.py, deck 0.66) in the others; it stands at Place_Carrier_0 head to the head-wall.  Sockets
are empties with identity rotation, so a carrier placed on Place_Carrier_0 takes the bay's yaw + 180 deg (its travel /
foot end, local +Z, points out of the bay).

Animation hierarchy (Unity names; every name is a bare Transform with <name>_LOD0/1/2 meshes under it; the nodes a
variant lacks are listed with it):
    <Name>                  root, on the floor at the bay centre
    |- Body                 wall lining, head-wall panel (gases, sockets, light, monitor arm, suction), IV pole with
    |                       pump and bag; majors: medication cart, visitor chair, waste bins (static)
    |- Trolley              the bay's own carrier, parked: shown while the slot is empty, hidden while a patient's
    |                       carrier stands on Place_Carrier_0; pivot = Place_Carrier_0
    |- CrashCart            majors only: resuscitation cart (resus variant shown, majors bay hidden), pivot its floor
    |                       centre (1.45, 0, -1.07)
    |- Enclosure            not in the anteroom: side screens, front returns, posts, track, dispensers (a resus bay
    |   |                   in a walled room hides it and everything under it)
    |   |- Curtain          the closed state: the +X half of the opening drawn (2.0 m + 0.5 m mesh band)
    |   |- Curtain_Open      the open state: bunched at the +X post; the view shows one of the two
    |   |- Sign             the "bed being prepared" card hung from the track (shown while boarding; its text is a
    |   |                   decal at bake time), pivot its centre
    |   '- Beacon / Lamp_*  status indicator on the -X post (free / busy / turnaround)
    |- Place_Carrier_0        bay centre on the floor (0, 0, 0): the carrier's origin; the patient lies on the
    |                       carrier's own RiderSocket (0.89 on the stretcher, 0.66 on the bed)
    |- Place_Staff_Work_0          the nurse at the bedside, staff side (+X), between carrier and screen / carts
    |- Place_Companion_Sit_0        not in the anteroom: the visitor chair / parent's place (-X), facing +X
    '- Way_In          not in the anteroom: on the corridor 0.30 m outside the curtain line, where a carrier
                            turns in (head first, pulled) or out (foot first, pushed)
"""

import os
import sys
from math import pi, radians, sin

from mathutils import Euler, Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import station_parts as SP                  # noqa: E402
import hospital_parts as HP                 # noqa: E402

# variant -> (model name, width, depth, front return per side, carrier, majors furniture, enclosure)
VARIANTS = {
    'majors': ('EdTreatmentBay', 3.6, 3.3, 0.30, 'stretcher', True, True),
    'preop': ('PreOpBay', 2.5, 3.0, 0.15, 'bed', False, True),
    'pacu': ('PacuBay', 2.8, 3.0, 0.15, 'bed', False, True),
    'anteroom': ('AnteroomTrolleyWall', 2.6, 3.2, 0.0, 'bed', False, False),
}

# shared by every variant
SCREEN_T, SCREEN_H = 0.03, 1.60  # side screens (each bay's half of a 0.06 partition), cut-away height, capped
LINING_T, LINING_H = 0.02, 2.45
POST = 0.04                      # slim track posts
TRACK_Z = 2.60                   # curtain track (rail underside): spec 2600
POST_TOP = 2.66
CURTAIN_TOP = 2.585              # glider bottom
MESH_H, FABRIC_H = 0.50, 2.00    # spec 500 + 2000
HW_H, HW_Z0 = 1.60, 0.80         # head-wall panel height 1.6, bottom at 0.80
HW_D = 0.10                      # panel depth
IV_R = 0.25                      # IV stand base radius

MATS = {}


def configure(variant):
    """Set the module's dimensions for one variant (the builders read them)."""
    name, w, d, ret, carrier, furniture, enclosure = VARIANTS[variant]
    g = globals()
    g.update(VARIANT=variant, NAME=name, HX=w / 2, HY=d / 2, OPEN_HX=w / 2 - ret, CARRIER=carrier,
             FURNITURE=furniture, ENCLOSURE=enclosure, HW_W=w - 0.2)
    g.update(TRACK_Y=-HY + 0.07, HW_FACE=HY - LINING_T)
    g.update(STATUS=(-OPEN_HX, TRACK_Y - POST / 2, 2.30), SIGN=(-OPEN_HX / 2, TRACK_Y - 0.03, 2.48),
             TROLLEY=(0.0, 0.0), STAFF=(0.85, 0.05) if furniture else (0.80, 0.05),
             VISITOR=(-min(1.15, HX - 0.40), -0.25), ENTRY=(0.0, -HY - 0.30),
             CRASH=(1.45, -1.07), MEDCART=(1.50, 0.85), IVPOLE=(0.95, 1.20))


configure('majors')


def arg_variant():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    return argv[argv.index('--variant') + 1] if '--variant' in argv else 'majors'


def build_materials():
    MATS.update(HP.materials(M))
    MATS.update(SP.beacon_materials(M))
    MATS['Curtain'] = M.plastic('Curtain', color=(0.16, 0.36, 0.42), rough=0.95, grain=0.3)
    MATS['CurtainMesh'] = M.plastic('CurtainMesh', color=(0.62, 0.64, 0.63), rough=0.9, grain=0.6)
    MATS['Aluminium'] = M.dark_steel('Aluminium', color=(0.62, 0.63, 0.64), rough=0.35, metal=0.9)
    MATS['CrashRed'] = M.paint('CrashRed', (0.42, 0.035, 0.03), rough=0.35, wear=0.25, dirt=0.4)
    MATS['Yellow'] = M.plastic('Yellow', color=(0.75, 0.55, 0.03), rough=0.45)
    MATS['Bag'] = M.plastic('Bag', color=(0.70, 0.76, 0.80), rough=0.12, grain=0.02)
    MATS['Light'] = M.lens('Light', (1.00, 0.93, 0.80), emit=0.8)
    MATS['Paper'] = M.plastic('Paper', color=(0.85, 0.86, 0.84), rough=0.95, grain=0.1)


def mk(name, fn, bevel=0.003):
    return HP.mk(MATS, name, fn, bevel)


# =============================================================================
# shared pieces
# =============================================================================

def rbox(p, lo, hi, mat, r=0.015, axis='Z'):
    """Box with rounded edges along `axis` (an extruded rounded rectangle): panels with an edge radius."""
    (x0, y0, z0), (x1, y1, z1) = lo, hi
    if axis == 'Z':
        p.extrude(K.rrect(x1 - x0, y1 - y0, r, 2, (x0 + x1) / 2, (y0 + y1) / 2), 'Z', z0, z1, mat)
    elif axis == 'Y':
        p.extrude(K.rrect(x1 - x0, z1 - z0, r, 2, (x0 + x1) / 2, (z0 + z1) / 2), 'Y', y0, y1, mat)
    else:
        p.extrude(K.rrect(y1 - y0, z1 - z0, r, 2, (y0 + y1) / 2, (z0 + z1) / 2), 'X', x0, x1, mat)


def caster(p, x, y, r, top, fork='Chrome'):
    """A light swivel castor for the bay's carts and stand (fewer segments than hospital_parts.caster: there are
    thirteen in a bay)."""
    with p.no_bevel():
        _caster(p, x, y, r, top, fork)


def _caster(p, x, y, r, top, fork):
    w = 0.35 * r
    p.cylinder((x - w, y, r), (x + w, y, r), r, 'Rubber', n=10)
    p.cylinder((x - w - 0.002, y, r), (x + w + 0.002, y, r), 0.45 * r, 'Grey', n=6)
    for sx in (1, -1):
        p.box_minmax((x + sx * (w + 0.004) - 0.003, y - 0.010, r), (x + sx * (w + 0.004) + 0.003, y + 0.010,
                     top - 0.01), fork)
    p.box_minmax((x - w - 0.008, y - 0.013, top - 0.012), (x + w + 0.008, y + 0.02, top), fork)
    p.cylinder((x, y + 0.01, top), (x, y + 0.01, top + 0.02), 0.010, fork, n=6)


def cart(p, cx, cy, w, d, h, body, drawers, top='Grey', handle_side=1):
    """Hospital cart on four castors, its drawer front facing -X (towards the bed): centre (cx, cy) on the floor,
    width w along Y, depth d along X, height h to the worktop.  drawers: list of drawer heights, bottom up.
    -> (x of the front face, z of the worktop)."""
    cr = 0.05
    z0 = 2.6 * cr + 0.03
    xf, xb = cx - d / 2, cx + d / 2
    for sx in (xf + 0.06, xb - 0.06):
        for sy in (cy - w / 2 + 0.06, cy + w / 2 - 0.06):
            caster(p, sx, sy, cr, top=z0)
    rbox(p, (xf + 0.01, cy - w / 2, z0), (xb, cy + w / 2, h - 0.04), body, r=0.025)          # cabinet
    rbox(p, (xf - 0.005, cy - w / 2 - 0.02, z0 - 0.025), (xb + 0.02, cy + w / 2 + 0.02, z0 + 0.01), 'Grey',
         r=0.03)                                                                                # bumper base
    for sy in (cy - w / 2 - 0.012, cy + w / 2 + 0.012):                                         # corner bumpers
        for sx in (xf + 0.01, xb - 0.005):
            p.cylinder((sx, sy, z0 + 0.02), (sx, sy, h - 0.06), 0.018, 'Grey', n=10)
    z = z0 + 0.04
    gap = 0.008
    for dh in drawers:                                                                          # drawers + pulls
        rbox(p, (xf - 0.012, cy - w / 2 + 0.03, z + gap), (xf + 0.02, cy + w / 2 - 0.03, z + dh - gap), body,
             r=0.008, axis='X')
        p.box_minmax((xf - 0.03, cy - w / 4, z + dh - 0.05), (xf - 0.012, cy + w / 4, z + dh - 0.03), 'Grey')
        p.box_minmax((xf - 0.016, cy - w / 6, z + dh * 0.45 - 0.025), (xf - 0.010, cy + w / 6,
                     z + dh * 0.45 + 0.025), 'Paper')                                         # label slot
        z += dh
    rbox(p, (xf - 0.03, cy - w / 2 - 0.03, h - 0.045), (xb + 0.03, cy + w / 2 + 0.03, h), top, r=0.04)  # worktop
    for sy in (cy - w / 2 - 0.02, cy + w / 2 + 0.02):                                           # raised rim
        p.box_minmax((xf - 0.02, sy - 0.008, h), (xb + 0.02, sy + 0.008, h + 0.035), top)
    p.box_minmax((xb + 0.012, cy - w / 2 - 0.02, h), (xb + 0.028, cy + w / 2 + 0.02, h + 0.035), top)
    hy = cy + handle_side * (w / 2 + 0.06)                                                      # push handle
    HP.tube_path(p, [(xf + 0.08, cy + handle_side * (w / 2 + 0.01), h - 0.10), (xf + 0.08, hy, h - 0.10),
                     (xb - 0.08, hy, h - 0.10), (xb - 0.08, cy + handle_side * (w / 2 + 0.01), h - 0.10)],
                 0.013, 'Chrome', n=8)
    return xf, h


# =============================================================================
# Body: lining, head-wall panel, IV pole, medication cart, visitor chair, bins
# =============================================================================

def seams(p, x_face, sx, y0, y1, z1, step=1.0):
    """Panel joints on a vertical face at x = x_face (facing sx): proud cover strips about `step` apart."""
    n = max(1, int(round((y1 - y0) / step)))
    for i in range(1, n):
        y = y0 + (y1 - y0) * i / n
        p.box_minmax((min(x_face, x_face + sx * 0.004), y - 0.012, 0.10), (max(x_face, x_face + sx * 0.004),
                     y + 0.012, z1 - 0.005), 'Grey')


def lining(p):
    x0, x1 = (-HX + SCREEN_T, HX - SCREEN_T) if ENCLOSURE else (-HX, HX)
    rbox(p, (x0, HW_FACE, 0.0), (x1, HY, LINING_H), 'White', r=0.006, axis='X')
    p.box_minmax((x0, HW_FACE - 0.012, 0.0), (x1, HW_FACE, 0.10), 'Grey')                       # coved skirting
    p.box_minmax((x0, HY, 0.0), (x1, HY + 0.003, 0.10), 'Grey')                                 # rear skirting
    rbox(p, (x0, HW_FACE - 0.025, 0.42), (x1, HW_FACE, 0.52), 'Teal', r=0.012, axis='X')        # bed bumper rail
    rbox(p, (x0 - 0.004, HW_FACE - 0.01, LINING_H - 0.03), (x1 + 0.004, HY + 0.006, LINING_H + 0.012), 'Grey',
         r=0.008, axis='X')                                                                    # top cap
    n = max(1, int(round((x1 - x0) / 1.2)))                                                    # rear panel joints
    for i in range(1, n):
        x = x0 + (x1 - x0) * i / n
        p.box_minmax((x - 0.012, HY, 0.10), (x + 0.012, HY + 0.004, LINING_H - 0.03), 'Grey')


def headwall(p):
    """Horizontal bed-head unit: lower trunk (power), recessed service band (gases), upper trunk (light, rail)."""
    x0, x1 = -HW_W / 2, HW_W / 2
    yb, yf = HW_FACE, HW_FACE - HW_D
    z0, z3 = HW_Z0, HW_Z0 + HW_H                       # 0.80 .. 2.40
    z1, z2 = 1.30, 1.72                                # the service band
    p.extrude(K.rrect(HW_D, z1 - z0, 0.03, 3, (yb + yf) / 2, (z0 + z1) / 2, radii=(0.004, 0.03, 0.03, 0.004)),
              'X', x0, x1, 'White')                                                       # lower trunk (rounded front)
    p.extrude(K.rrect(HW_D - 0.03, z2 - z1, 0.01, 2, (yb + yf + 0.03) / 2, (z1 + z2) / 2), 'X', x0 + 0.02,
              x1 - 0.02, 'Shroud')                                                        # service band, recessed
    p.extrude(K.rrect(HW_D, z3 - z2, 0.03, 3, (yb + yf) / 2, (z2 + z3) / 2, radii=(0.004, 0.03, 0.03, 0.004)),
              'X', x0, x1, 'White')                                                       # upper trunk
    for x in (x0, x1):                                                                     # end caps
        sx = 1 if x > 0 else -1
        rbox(p, (min(x, x + sx * 0.02), yf - 0.004, z0 - 0.004), (max(x, x + sx * 0.02), yb, z3 + 0.004), 'Teal',
             r=0.01)
    p.box_minmax((x0 + 0.05, yf - 0.003, z1 - 0.022), (x1 - 0.05, yf + 0.002, z1 - 0.012), 'Teal')   # accent line
    p.box_minmax((x0 + 0.10, yf + 0.01, z3 - 0.002), (x1 - 0.10, yb - 0.02, z3 + 0.006), 'Light')    # up-light
    p.box_minmax((-0.60, yf - 0.004, z2 + 0.06), (0.60, yf + 0.002, z2 + 0.09), 'Light')             # reading light
    with p.no_bevel():                                 # the small fittings: no edge bevel (triangles)
        headwall_fittings(p, x0, x1, yf)


def headwall_fittings(p, x0, x1, yf):
    # gas outlets in the service band: bezel, coloured collar, socket hole (O2 x2, air, vacuum x2)
    yo = yf + 0.03
    zg = 1.52
    for x, col in [(-0.95, 'White'), (-0.80, 'Yellow'), (-0.65, 'Black'), (0.65, 'White'), (0.80, 'Yellow'),
                   (0.95, 'Teal')]:
        p.cylinder((x, yo, zg), (x, yo - 0.012, zg), 0.040, 'Chrome', n=8)
        p.cylinder((x, yo - 0.012, zg), (x, yo - 0.022, zg), 0.028, col, n=12)
        p.cylinder((x, yo - 0.0225, zg), (x, yo - 0.016, zg), 0.010, 'Black', n=8)
    # electrical sockets on the lower trunk, both sides; isolators
    xe = HW_W / 2 - 0.25
    for x in (-xe, -xe + 0.15, -xe + 0.30, xe - 0.30, xe - 0.15, xe):
        p.box_minmax((x - 0.045, yf - 0.006, 1.08), (x + 0.045, yf + 0.002, 1.17), 'White')
        p.box_minmax((x - 0.025, yf - 0.008, 1.11), (x + 0.025, yf - 0.006, 1.14), 'Grey')
    for x in (-xe, xe):
        p.box_minmax((x - 0.04, yf - 0.006, 0.93), (x + 0.04, yf + 0.002, 1.00), 'Teal')
    # suction regulator with its canister on the vacuum outlet (left), O2 flowmeter (right)
    rx = -0.80
    p.cylinder((rx, yo - 0.02, zg), (rx, yo - 0.07, zg), 0.012, 'Chrome', n=8)
    p.box_minmax((rx - 0.035, yo - 0.13, zg - 0.05), (rx + 0.035, yo - 0.07, zg + 0.06), 'Grey')
    p.cylinder((rx, yo - 0.131, zg + 0.01), (rx, yo - 0.135, zg + 0.01), 0.026, 'Screen', n=12)  # gauge
    cy = yo - 0.11
    p.box_minmax((rx - 0.10, cy - 0.04, zg - 0.30), (rx + 0.10, cy + 0.06, zg - 0.27), 'Chrome')  # bracket
    p.lathe([(zg - 0.48, 0.0), (zg - 0.48, 0.065), (zg - 0.30, 0.068), (zg - 0.285, 0.072), (zg - 0.27, 0.072),
             (zg - 0.265, 0.0)], 14, 'Bag', center=(rx, cy, 0), axis='Z', cap0=False, cap1=False)   # canister
    p.cylinder((rx, cy, zg - 0.27), (rx, cy, zg - 0.255), 0.074, 'Teal', n=14)                  # lid
    HP.tube_path(p, [(rx + 0.03, cy, zg - 0.255), (rx + 0.05, cy - 0.02, zg - 0.20), (rx + 0.10, cy - 0.05, zg - 0.40),
                     (rx + 0.15, cy - 0.05, zg - 0.42)], 0.005, 'Bag', n=6)
    fx = 0.65
    p.cylinder((fx, yo - 0.02, zg), (fx, yo - 0.06, zg), 0.012, 'Chrome', n=8)
    p.cylinder((fx, yo - 0.07, zg - 0.04), (fx, yo - 0.07, zg + 0.12), 0.020, 'Bag', n=8)       # flow tube
    p.cylinder((fx, yo - 0.07, zg + 0.12), (fx, yo - 0.07, zg + 0.15), 0.024, 'Chrome', n=10)
    p.cylinder((fx, yo - 0.07, zg - 0.04), (fx, yo - 0.07, zg - 0.08), 0.024, 'Chrome', n=10)
    # nurse-call handset hanging on its cord from the lower trunk, right of the head
    nx = 0.45
    p.box_minmax((nx - 0.04, yf - 0.006, 1.18), (nx + 0.04, yf + 0.002, 1.26), 'Grey')
    HP.tube_path(p, [(nx, yf - 0.004, 1.20), (nx, yf - 0.03, 1.10), (nx + 0.03, yf - 0.05, 0.95)], 0.004,
                 'Grey', n=6)
    p.cylinder((nx + 0.03, yf - 0.05, 0.95), (nx + 0.03, yf - 0.05, 0.80), 0.018, 'Grey', n=8)
    p.cylinder((nx + 0.03, yf - 0.068, 0.92), (nx + 0.03, yf - 0.069, 0.92), 0.010, 'LensR', n=8)
    # equipment rail across the upper trunk and the monitor on its articulated arm (staff side)
    p.box_minmax((x0 + 0.15, yf - 0.012, 1.86), (x1 - 0.15, yf, 1.90), 'Aluminium')
    mx = min(0.95, HW_W / 2 - 0.20)
    p.box_minmax((mx - 0.05, yf - 0.03, 1.80), (mx + 0.05, yf, 1.96), 'Grey')                  # wall mount
    HP.tube_path(p, [(mx, yf - 0.03, 1.92), (mx - 0.05, yf - 0.20, 1.94), (mx - 0.15, yf - 0.36, 1.96)], 0.022,
                 'Shroud', n=8)                                                          # arm, two links
    for pt in ((mx - 0.05, yf - 0.20, 1.94), (mx - 0.15, yf - 0.36, 1.96)):
        p.cylinder((pt[0], pt[1], pt[2] - 0.035), (pt[0], pt[1], pt[2] + 0.035), 0.03, 'Grey', n=10)   # joints
    cxm, cym, czm = mx - 0.20, yf - 0.43, 1.98
    rot = Euler((radians(-12), 0, radians(18)))
    p.box((cxm, cym, czm), (0.36, 0.07, 0.29), 'Shroud', rot=rot)                               # monitor housing
    scr = Matrix.Rotation(radians(18), 3, 'Z') @ Matrix.Rotation(radians(-12), 3, 'X')
    off = scr @ K.V((0, -0.036, 0.01))
    p.box((cxm + off.x, cym + off.y, czm + off.z), (0.30, 0.004, 0.21), 'Screen', rot=rot)       # screen
    off = scr @ K.V((0.15, -0.036, -0.11))
    p.box((cxm + off.x, cym + off.y, czm + off.z), (0.02, 0.006, 0.012), 'LensG', rot=rot)       # power lamp
    # sphygmomanometer basket and glove box on the left of the rail
    bx = -HW_W / 2 + 0.40
    p.box_minmax((bx - 0.125, yf - 0.10, 1.70), (bx + 0.125, yf - 0.012, 1.84), 'Grey')
    p.box_minmax((bx - 0.105, yf - 0.098, 1.82), (bx + 0.105, yf - 0.014, 1.86), 'Teal')


def iv_pole(p, x, y):
    """IV stand: five-leg base on castors, telescopic pole, four-hook crown, an infusion pump and a bag."""
    with p.no_bevel():
        _iv_pole(p, x, y)


def _iv_pole(p, x, y):
    from math import cos as _c, sin as _s
    for k in range(5):
        a = 2 * pi * k / 5 + pi / 10
        ex, ey = x + IV_R * _c(a), y + IV_R * _s(a)
        p.sweep([(x, y, 0.105), (ex, ey, 0.085)], [(-0.016, -0.010), (0.016, -0.010), (0.016, 0.010),
                                                    (-0.016, 0.010)], 'Chrome', side=(0, 0, 1))
        caster(p, ex, ey, 0.03, top=0.075, fork='Grey')
    p.lathe([(0.08, 0.0), (0.08, 0.05), (0.12, 0.045), (0.14, 0.02), (0.15, 0.0)], 16, 'Grey', center=(x, y, 0),
            axis='Z', cap0=False)                                                          # hub
    p.cylinder((x, y, 0.12), (x, y, 1.30), 0.0145, 'Chrome', n=12)                        # lower tube
    p.cylinder((x, y, 1.28), (x, y, 1.33), 0.022, 'Grey', n=12)                           # clamp collar
    p.cylinder((x, y, 1.30), (x, y, 2.05), 0.0105, 'Chrome', n=12)                        # upper tube
    for k in range(4):                                                                     # hooks
        a = pi / 4 + k * pi / 2
        hx, hy = _c(a) * 0.10, _s(a) * 0.10
        HP.tube_path(p, [(x, y, 2.04), (x + hx, y + hy, 2.04), (x + hx * 1.15, y + hy * 1.15, 2.08)], 0.005,
                     'Chrome', n=8)
    p.sphere((x, y, 2.07), 0.016, 'Grey', u=10, v=6)
    # infusion pump clamped on the pole, screen towards the bed (-X)
    p.box_minmax((x - 0.012, y - 0.03, 1.12), (x + 0.03, y + 0.03, 1.18), 'Grey')         # clamp
    rbox(p, (x - 0.13, y - 0.10, 1.05), (x - 0.012, y + 0.10, 1.25), 'Shroud', r=0.02)
    p.box_minmax((x - 0.132, y - 0.07, 1.16), (x - 0.128, y + 0.07, 1.23), 'Screen')
    for k in range(3):
        p.box_minmax((x - 0.133, y - 0.07 + k * 0.05, 1.08), (x - 0.128, y - 0.04 + k * 0.05, 1.11), 'Teal')
    # bag (a softened lens of fluid), drip chamber and line into the pump
    bx, by = x + 0.07, y + 0.07
    p.sphere((bx, by, 1.86), 0.06, 'Bag', u=12, v=8, scale=(1.0, 0.45, 1.9))
    p.box_minmax((bx - 0.025, by - 0.004, 1.97), (bx + 0.025, by + 0.004, 2.02), 'Bag')   # hanger tab
    p.cylinder((bx, by, 1.73), (bx, by, 1.64), 0.011, 'Bag', n=8)                         # drip chamber
    HP.tube_path(p, [(bx, by, 1.64), (bx - 0.02, by - 0.02, 1.45), (x - 0.06, y + 0.05, 1.30),
                     (x - 0.08, y + 0.06, 1.25)], 0.003, 'Bag', n=6)
    HP.tube_path(p, [(x - 0.08, y - 0.06, 1.05), (x - 0.20, y - 0.20, 0.95), (x - 0.40, y - 0.30, 0.92)], 0.003,
                 'Bag', n=6)


def visitor_chair(p, x, y):
    """Upholstered visitor chair with arms on a chrome sled frame, the sitter facing +X."""
    s = 0.46
    for sy in (-1, 1):                                                                   # sled side frames
        yy = y + sy * 0.24
        HP.tube_path(p, [(x - 0.24, yy, 0.012), (x + 0.24, yy, 0.012), (x + 0.24, yy, s - 0.03),
                         (x + 0.20, yy, s + 0.20), (x - 0.10, yy, s + 0.20)], 0.012, 'Chrome', n=8)
        HP.tube_path(p, [(x - 0.24, yy, 0.012), (x - 0.24, yy, s + 0.42)], 0.012, 'Chrome', n=8)
        rbox(p, (x - 0.12, yy - 0.03, s + 0.20), (x + 0.24, yy + 0.03, s + 0.23), 'Black', r=0.012)   # arm pad
    rbox(p, (x - 0.22, y - 0.22, s - 0.06), (x + 0.22, y + 0.22, s), 'Vinyl', r=0.04)         # seat
    rbox(p, (x - 0.26, y - 0.22, s + 0.06), (x - 0.21, y + 0.22, s + 0.46), 'Vinyl', r=0.02, axis='X')  # back
    p.box_minmax((x - 0.20, y - 0.22, s - 0.08), (x + 0.20, y + 0.22, s - 0.06), 'Black')


def bins(p):
    for i, mat in enumerate(('Grey', 'Yellow')):
        x, y = -(HX - 0.28) + i * 0.36, HW_FACE - 0.22
        p.lathe([(0.0, 0.0), (0.0, 0.135), (0.46, 0.15), (0.48, 0.152), (0.48, 0.0)], 18, mat, center=(x, y, 0),
                axis='Z', cap0=False, cap1=True)
        p.lathe([(0.48, 0.0), (0.48, 0.156), (0.50, 0.15), (0.505, 0.0)], 18, 'Black' if i == 0 else 'Yellow',
                center=(x, y, 0), axis='Z', cap0=False)                                  # lid
        p.box_minmax((x - 0.05, y - 0.19, 0.01), (x + 0.05, y - 0.13, 0.03), 'Black')     # pedal


def medication_cart(p):
    cx, cy = MEDCART
    xf, h = cart(p, cx, cy, 0.60, 0.47, 1.00, 'White', [0.10, 0.10, 0.12, 0.15, 0.22], top='Teal', handle_side=-1)
    # sharps container and glove boxes on the worktop
    rbox(p, (cx - 0.05, cy + 0.12, h), (cx + 0.12, cy + 0.27, h + 0.22), 'Yellow', r=0.02)
    p.box_minmax((cx - 0.04, cy + 0.13, h + 0.22), (cx + 0.11, cy + 0.26, h + 0.25), 'Grey')
    for k in range(2):
        p.box_minmax((cx - 0.16 + k * 0.13, cy - 0.27, h), (cx - 0.05 + k * 0.13, cy - 0.04, h + 0.08),
                     'Paper' if k == 0 else 'Teal')
    p.box_minmax((xf - 0.02, cy - 0.20, h - 0.015), (xf + 0.06, cy - 0.05, h + 0.01), 'Grey')    # pull-out shelf


def build_body():
    def f(p):
        lining(p)
        headwall(p)
        iv_pole(p, *IVPOLE)
        if FURNITURE:
            medication_cart(p)
        if ENCLOSURE:
            visitor_chair(p, *VISITOR)
            bins(p)
    return mk('Body', f)


# =============================================================================
# the crash cart (resus variant)
# =============================================================================

def build_crash_cart():
    def f(p):
        cx, cy = CRASH
        xf, h = cart(p, cx, cy, 0.75, 0.50, 1.02, 'CrashRed', [0.09, 0.09, 0.09, 0.12, 0.14, 0.26], top='Grey',
                     handle_side=1)
        # tamper seal across the drawers
        p.box_minmax((xf - 0.02, cy - 0.30, h - 0.32), (xf - 0.013, cy - 0.29, h - 0.06), 'Yellow')
        # defibrillator on the worktop: housing, screen, handle, paddles in their wells, cable
        dx, dy = cx + 0.02, cy - 0.08
        rbox(p, (dx - 0.15, dy - 0.17, h + 0.035), (dx + 0.15, dy + 0.17, h + 0.25), 'Shroud', r=0.03)
        p.box_minmax((dx - 0.155, dy - 0.14, h + 0.11), (dx - 0.15, dy + 0.02, h + 0.23), 'Screen')
        for k, mat in enumerate(('LensG', 'LensA', 'LensR')):
            p.cylinder((dx - 0.15, dy + 0.06 + k * 0.03, h + 0.15), (dx - 0.157, dy + 0.06 + k * 0.03, h + 0.15),
                       0.010, mat, n=10)
        HP.tube_path(p, [(dx - 0.08, dy - 0.10, h + 0.25), (dx - 0.08, dy - 0.10, h + 0.29), (dx + 0.08, dy - 0.10,
                         h + 0.29), (dx + 0.08, dy - 0.10, h + 0.25)], 0.012, 'Grey', n=8)   # carry handle
        for sy in (dy + 0.07, dy + 0.13):
            rbox(p, (dx - 0.06, sy - 0.025, h + 0.25), (dx + 0.10, sy + 0.025, h + 0.30), 'Yellow', r=0.012)
        HP.tube_path(p, [(dx + 0.15, dy + 0.10, h + 0.12), (dx + 0.22, dy + 0.12, h + 0.05), (dx + 0.22, dy + 0.20,
                         h - 0.25), (dx + 0.20, dy + 0.30, h - 0.40)], 0.006, 'Black', n=6)
        # oxygen cylinder in a bracket on the +Y end, with valve and regulator
        ox, oy = cx + 0.08, cy + 0.375 + 0.075
        p.box_minmax((ox - 0.09, oy - 0.08, 0.40), (ox + 0.09, oy - 0.06, 0.44), 'Chrome')
        p.box_minmax((ox - 0.09, oy - 0.08, 0.85), (ox + 0.09, oy - 0.06, 0.89), 'Chrome')
        p.lathe([(0.32, 0.0), (0.32, 0.065), (0.92, 0.065), (0.98, 0.04), (1.00, 0.02), (1.00, 0.0)], 18, 'White',
                center=(ox, oy, 0), axis='Z', cap0=False)
        p.cylinder((ox, oy, 0.62), (ox, oy, 0.92), 0.066, 'Teal', n=18)                     # shoulder band
        p.cylinder((ox, oy, 1.00), (ox, oy, 1.06), 0.018, 'Chrome', n=8)
        p.box_minmax((ox - 0.03, oy - 0.03, 1.05), (ox + 0.03, oy + 0.03, 1.10), 'Chrome')   # regulator
        p.cylinder((ox - 0.03, oy, 1.075), (ox - 0.035, oy, 1.075), 0.022, 'Screen', n=12)
        # back board strapped to the rear (+X)
        xb = cx + 0.25
        rbox(p, (xb + 0.02, cy - 0.30, 0.30), (xb + 0.05, cy + 0.30, 0.95), 'Yellow', r=0.03, axis='X')
        for z in (0.45, 0.80):
            p.box_minmax((xb + 0.01, cy - 0.31, z), (xb + 0.055, cy + 0.31, z + 0.03), 'Black')
        # suction unit on the drop shelf on the -Y end
        sy = cy - 0.375 - 0.10
        p.box_minmax((cx - 0.20, sy - 0.10, 0.70), (cx + 0.20, sy + 0.10, 0.72), 'Chrome')
        p.lathe([(0.72, 0.0), (0.72, 0.06), (0.92, 0.062), (0.93, 0.0)], 16, 'Bag', center=(cx - 0.08, sy, 0), axis='Z',
                cap0=False)
        p.cylinder((cx - 0.08, sy, 0.93), (cx - 0.08, sy, 0.95), 0.065, 'Teal', n=16)
        rbox(p, (cx + 0.02, sy - 0.08, 0.72), (cx + 0.18, sy + 0.08, 0.88), 'Shroud', r=0.02)
    return mk('CrashCart', f)




# =============================================================================
# Enclosure: side screens, returns, posts, track, dispensers; Curtain, Curtain_Open; Sign
# =============================================================================

def screen(p, lo, hi, axis, sx):
    """A capped screen panel 1.60 high between lo and hi (x, y on the floor), its bay side facing sx along the
    other axis; skirting on both faces, joints every metre, a rounded cap rail on top."""
    (x0, y0), (x1, y1) = lo, hi
    rbox(p, (x0, y0, 0.0), (x1, y1, SCREEN_H - 0.02), 'White', r=0.004, axis=axis)
    if axis == 'Y':                                                                   # runs along Y
        for xf, s in ((x0, -1), (x1, 1)):
            p.box_minmax((min(xf, xf + s * 0.004), y0, 0.0), (max(xf, xf + s * 0.004), y1, 0.10), 'Grey')
            seams(p, xf, s, y0, y1, SCREEN_H - 0.02)
        rbox(p, (x0 - (0.008 if sx < 0 else 0), y0 - 0.008, SCREEN_H - 0.025), (x1 + (0.008 if sx > 0 else 0),
             y1 + 0.008, SCREEN_H + 0.01), 'Grey', r=0.012, axis='Y')                  # flush on the outer face
    else:                                                                             # runs along X
        for yf, s in ((y0, -1), (y1, 1)):
            p.box_minmax((x0, min(yf, yf + s * 0.004), 0.0), (x1, max(yf, yf + s * 0.004), 0.10), 'Grey')
        rbox(p, (x0, y0 - 0.008, SCREEN_H - 0.025), (x1, y1 + 0.008, SCREEN_H + 0.01), 'Grey', r=0.012,
             axis='X')


def build_enclosure():
    def f(p):
        y0 = -HY
        for sx in (1, -1):
            xa, xb = sorted((sx * HX, sx * (HX - SCREEN_T)))
            screen(p, (xa, y0), (xb, HW_FACE), 'Y', -sx)                               # side screen
            xi = xa if sx > 0 else xb
            rbox(p, (min(xi, xi - sx * 0.025), y0 + 0.08, 0.42), (max(xi, xi - sx * 0.025), HW_FACE - 0.02, 0.52),
                 'Teal', r=0.012, axis='Y')                                           # bed bumper rail
            if HX - OPEN_HX > SCREEN_T + 0.01:                                         # front return
                xr0, xr1 = sorted((sx * (HX - SCREEN_T), sx * (OPEN_HX + POST / 2)))
                screen(p, (xr0, y0), (xr1, y0 + 0.06), 'X', 1)
            # slim post carrying the track, its foot and cap
            px = sx * OPEN_HX
            rbox(p, (px - POST / 2, TRACK_Y - POST / 2, 0.0), (px + POST / 2, TRACK_Y + POST / 2, POST_TOP),
                 'Aluminium', r=0.008)
            rbox(p, (px - 0.05, TRACK_Y - 0.05, 0.0), (px + 0.05, TRACK_Y + 0.05, 0.012), 'Grey', r=0.02)
            p.cylinder((px, TRACK_Y, POST_TOP), (px, TRACK_Y, POST_TOP + 0.006), 0.026, 'Grey', n=10)
            p.box_minmax((px - 0.03, TRACK_Y - 0.025, TRACK_Z + 0.006), (px + 0.03, TRACK_Y + 0.025, TRACK_Z + 0.05),
                         'Grey')                                                      # track bracket
        # the track: a C-rail with lips, end stops at the posts
        p.box_minmax((-OPEN_HX, TRACK_Y - 0.018, TRACK_Z + 0.024), (OPEN_HX, TRACK_Y + 0.018, TRACK_Z + 0.03),
                     'Aluminium')
        for s in (1, -1):
            p.box_minmax((-OPEN_HX, TRACK_Y + s * 0.018 - 0.003, TRACK_Z), (OPEN_HX, TRACK_Y + s * 0.018 + 0.003,
                         TRACK_Z + 0.03), 'Aluminium')
        if FURNITURE:                       # alcohol rub and glove dispensers on the staff-side screen, by the cart
            xi = HX - SCREEN_T
            rbox(p, (xi - 0.09, 0.30, 1.25), (xi, 0.42, 1.50), 'White', r=0.015)
            p.box_minmax((xi - 0.095, 0.33, 1.21), (xi - 0.06, 0.39, 1.25), 'Grey')
            rbox(p, (xi - 0.11, 0.48, 1.33), (xi, 0.76, 1.48), 'Chrome', r=0.01)
            for k in range(2):
                p.box_minmax((xi - 0.105, 0.50 + k * 0.13, 1.35), (xi - 0.01, 0.62 + k * 0.13, 1.46),
                             'Teal' if k else 'Paper')
    return mk('Enclosure', f)


def pleat_rings(x0, x1, y, zs, amp, pitch, t=0.004):
    """Rings of a pleated curtain (a smooth zig-zag in plan, `t` thick) at the heights `zs`."""
    n = max(1, int(round((x1 - x0) / pitch))) * 4
    pts = [(x0 + (x1 - x0) * i / n, y + amp * sin(2 * pi * i / 4)) for i in range(n + 1)]
    loop = [(x, yy - t / 2) for x, yy in pts] + [(x, yy + t / 2) for x, yy in reversed(pts)]
    return [[K.V((x, yy, z)) for x, yy in loop] for z in zs], n // 4


def curtain(p, x0, x1, amp, pitch):
    """Curtain from x0 to x1 under the track: fabric, hem, the mesh band's open weave (threads modelled), gliders."""
    z0 = CURTAIN_TOP - MESH_H - FABRIC_H
    zm = CURTAIN_TOP - MESH_H
    rings, n = pleat_rings(x0, x1, TRACK_Y, (z0, zm, CURTAIN_TOP - 0.02, CURTAIN_TOP), amp, pitch)
    p.loft(rings, 'Curtain', band_mats=['Curtain', 'CurtainMesh', 'Curtain'])
    for i in range(n):                                                    # weave: vertical threads at the pleat flanks
        for k in (1, 3):
            x = x0 + (x1 - x0) * (i * 4 + k) / (n * 4)
            p.box_minmax((x - 0.003, TRACK_Y - amp - 0.008, zm), (x + 0.003, TRACK_Y + amp + 0.008,
                         CURTAIN_TOP - 0.02), 'Curtain')
    for z in (zm + 0.16, zm + 0.32):                                      # and horizontal ones
        p.box_minmax((x0, TRACK_Y - amp - 0.006, z - 0.004), (x1, TRACK_Y + amp + 0.006, z + 0.004), 'Curtain')
    for i in range(n + 1):                                                # gliders, one per pleat
        x = x0 + (x1 - x0) * i / n
        p.box_minmax((x - 0.010, TRACK_Y - 0.010, CURTAIN_TOP - 0.01), (x + 0.010, TRACK_Y + 0.010, TRACK_Z),
                     'Grey')


def build_curtain():
    def f(p):                                                             # closed: the +X half of the opening
        curtain(p, 0.0, OPEN_HX - POST / 2 - 0.01, 0.045, 0.22)
    return mk('Curtain', f, bevel=0.0)


def build_curtain_open():
    def f(p):                                                             # open: bunched at the +X post
        x1 = OPEN_HX - POST / 2 - 0.01
        curtain(p, x1 - 0.30, x1, 0.07, 0.075)
    return mk('Curtain_Open', f, bevel=0.0)


def build_sign():
    def f(p):
        x, y, z = SIGN
        rbox(p, (x - 0.28, y - 0.010, z - 0.06), (x + 0.28, y, z + 0.06), 'Teal', r=0.01, axis='Y')
        p.box_minmax((x - 0.25, y - 0.012, z - 0.04), (x + 0.25, y - 0.010, z + 0.04), 'Paper')
        for sx in (-0.22, 0.22):                                          # hangers to the track
            p.cylinder((x + sx, y - 0.005, z + 0.06), (x + sx, TRACK_Y, TRACK_Z), 0.003, 'Chrome', n=6)
    return mk('Sign', f)


# =============================================================================
# the bay's own carrier: the stretcher or the bed, by its own builders
# =============================================================================

def build_trolley():
    import bpy
    if CARRIER == 'stretcher':
        import stretcher as C
    else:
        import hospital_bed as C
    C.MATS = MATS
    tr = K.join([C.build_body(), C.build_lift(), C.build_backrest()], 'Trolley')
    tr.location = (TROLLEY[0], TROLLEY[1], 0.0)        # head (authored +Y) to the head-wall
    bpy.context.view_layer.update()
    return tr


def carrier_deck():
    import stretcher as S
    import hospital_bed as HB
    return float((S if CARRIER == 'stretcher' else HB).NODES['RiderSocket'][0][2])


def build_bay(materials=True):
    if materials:
        build_materials()
    objs = [build_trolley()]                           # first: its parts are named Body / Lift / Backrest
    objs.append(build_body())
    if FURNITURE:
        objs.append(build_crash_cart())
    if ENCLOSURE:
        objs += [build_enclosure(), build_curtain(), build_curtain_open(), build_sign()]
        bo, lamps, _ = SP.build_status_panel(MATS, STATUS)
        objs += SP.name_beacon(bo, lamps)
    return objs


def lod_plan():
    return {'Body': (0.40, 0.12), 'Trolley': (0.40, 0.12), 'CrashCart': (0.40, 0.12), 'Enclosure': (0.5, 0.25),
            'Curtain': (0.45, 0.15), 'Curtain_Open': (0.45, None), 'Sign': (0.6, None), 'Beacon': (0.5, None),
            'Lamp_Green': (0.6, None), 'Lamp_Amber': (0.6, None), 'Lamp_Red': (0.6, None)}


TEXEL_WEIGHTS = {'Body': 1.0, 'Trolley': 1.0, 'CrashCart': 1.2, 'Enclosure': 0.5, 'Curtain': 0.6,
                 'Curtain_Open': 0.6, 'Sign': 1.5, 'Beacon': 1.5}


def nodes():
    n = {'Body': ((0, 0, 0), NAME), 'Trolley': ((TROLLEY[0], TROLLEY[1], 0), NAME)}
    if FURNITURE:
        n['CrashCart'] = ((CRASH[0], CRASH[1], 0), NAME)
    if ENCLOSURE:
        n.update({'Enclosure': ((0, 0, 0), NAME),
                  'Curtain': ((OPEN_HX, TRACK_Y, TRACK_Z), 'Enclosure'),
                  'Curtain_Open': ((OPEN_HX, TRACK_Y, TRACK_Z), 'Enclosure'),
                  'Sign': (SIGN, 'Enclosure'),
                  **SP.beacon_nodes(STATUS, 'Enclosure')})
    n['Place_Carrier_0'] = ((TROLLEY[0], TROLLEY[1], 0), NAME)
    n['Place_Staff_Work_0'] = ((STAFF[0], STAFF[1], 0), NAME)
    if ENCLOSURE:
        n['Place_Companion_Sit_0'] = ((VISITOR[0], VISITOR[1], 0), NAME)
        n['Way_In'] = ((ENTRY[0], ENTRY[1], 0), NAME)
    return n


# =============================================================================
# --look
# =============================================================================

def measured(lod0):
    """The spec values measured on the built meshes of the current variant."""
    import simulean_look as L
    lo_a, hi_a = L.bounds(list(lod0.values()))
    v = {'bay_width': float(hi_a[0] - lo_a[0]),
         'headwall_width': HW_W, 'headwall_height': HW_H, 'carrier_deck': carrier_deck()}
    if ENCLOSURE:
        lo_c, hi_c = L.bounds([lod0['Curtain']])
        lo_o, hi_o = L.bounds([lod0['Curtain_Open']])
        v.update({'bay_depth': float(hi_a[1] - lo_a[1]), 'curtain_opening': 2 * OPEN_HX, 'track_height': TRACK_Z,
                  'curtain_drop': float(hi_c[2] - lo_c[2]), 'curtain_mesh_band': MESH_H,
                  'curtain_floor_gap': float(lo_c[2]), 'curtain_closed_width': float(hi_c[0] - lo_c[0]),
                  'curtain_open_width': float(hi_o[0] - lo_o[0]), 'screen_height': SCREEN_H + 0.01})
    return v


def preview(lods):
    """Spec values; close-ups: the curtain open, the resus variant, the four variants side by side, a row of
    three bays at a tour distance, the head-wall, the carts."""
    import bpy
    import simulean_look as L
    lod0 = {n: ls[0] for n, ls in lods.items()}
    values = measured(lod0)
    tlo, thi = L.bounds([lod0['Trolley']])
    info = [f'{VARIANT}: carrier {CARRIER} {thi[0] - tlo[0]:.2f} x {thi[1] - tlo[1]:.2f} m, head end {thi[1]:.2f}'
            f' -> head-wall face {HW_FACE - HW_D:.2f} (clear {HW_FACE - HW_D - thi[1]:.2f} m); IV pole base x '
            f'{IVPOLE[0] - IV_R:.2f} .. {IVPOLE[0] + IV_R:.2f} (carrier side {thi[0]:.2f})',
            f'curtain: fabric {FABRIC_H:.2f} + mesh {MESH_H:.2f}, top {CURTAIN_TOP:.3f}, track {TRACK_Z:.2f}',
            'Unity: x = authored x, y = authored z, z = authored y (turned 180)',
            'LOD0 tris per node: ' + ', '.join(f'{n} {K.tri_count(o)}' for n, o in lod0.items())]
    if VARIANT != 'majors':
        return {'values': values, 'info': info}
    coll = K.collection('BayContext')
    hide = lambda *ns: [o for n, o in lod0.items() if n not in ns]                      # noqa: E731
    closed = hide('Curtain_Open', 'CrashCart')
    opened = hide('Curtain', 'CrashCart')
    resus = [lod0[n] for n in ('Body', 'Trolley', 'CrashCart')]
    row = []                                                                             # three majors bays
    for k in (-1, 0, 1):
        for o in (closed if k != 0 else hide('Curtain_Open', 'CrashCart', 'Trolley')):
            cp = o.copy() if k else o
            if k:
                coll.objects.link(cp)
                cp.location = o.location + K.V((k * 2 * HX, 0, 0))
            row.append(cp)
    # the other variants, built beside it (preview only)
    others, x = [], HX
    for var in ('preop', 'pacu', 'anteroom'):
        configure(var)
        objs = [o for o in build_bay(materials=False) if not o.name.startswith(('Curtain_Open', 'Beacon', 'Lamp'))]
        x += 0.6 + HX
        for o in objs:
            o.location = o.location + K.V((x, 0, 0))
        others += objs
        x += HX
    configure('majors')
    bpy.context.view_layer.update()
    allv = closed + others
    return {
        'values': values,
        'info': info,
        'extras': [
            dict(name='closed = half-drawn, from the corridor', loc=(1.2, -6.5, 3.4), target=(0.0, 0.3, 0.9), lens=30,
                 objs=closed),
            dict(name='open (Curtain_Open) / resus (no enclosure)', loc=(2.8, -5.0, 3.2), target=(0.2, 0.2, 0.9),
                 lens=26, objs=opened),
            dict(name='3.6 majors | 2.5 pre-op | 2.8 PACU | anteroom', loc=(6.5, -12.5, 7.5), target=(5.6, 0.0, 0.6),
                 lens=30, objs=allv),
            dict(name='row of 3 at 3.6 m, 15 m away', loc=(5.0, -13.0, 7.0), target=(0.0, 0.0, 0.8), lens=35,
                 objs=row),
            dict(name='resus variant', loc=(3.0, -4.6, 3.0), target=(0.2, 0.3, 0.8), lens=28, objs=resus),
            dict(name='head-wall, IV pole, carts', loc=(-0.4, -1.4, 1.9), target=(0.6, 1.0, 1.2), lens=24,
                 objs=closed + [lod0['CrashCart']]),
        ],
    }


if __name__ == '__main__':
    configure(arg_variant())
    sys.argv = [a for a in sys.argv if a != '--variant' and a not in VARIANTS]
    SP.station_main(NAME, build_bay, lod_plan(), nodes(), TEXEL_WEIGHTS, turn=SP.STATION_TURN, preview=preview)
