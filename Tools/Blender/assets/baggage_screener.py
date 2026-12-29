"""
SimuLean model: in-line hold-baggage screening machine (computed-tomography type).  Bags ride one belt through a
lead-shielded entry tunnel, a round scanner ring and an exit tunnel.  Generic: no maker, brand, logo or text.
One piece, one material / atlas.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/baggage_screener.py -- [--look | --baked] [--quick] [--out DIR]

    --look     no bake / export: the spec check against specs/BaggageScreener.json (exit code 1 on a miss) and one
               contact sheet of the source materials (simulean_look)
    --baked    after a bake: the baked textures per LOD
    (neither)  the bake and the FBX (station_parts.station_main; --bake 4096 --save 2048 for production)

Frame (station frame, README "The model frame"): authored front on -Y, exported turned 180 deg, so an authored point
(x, y, z) lands at Unity (x, z, y): the bags run along Unity +X, the service and operator side is Unity -Z.  Metres.
Origin on the floor at the centre of the footprint.  Coordinates below are Unity ones.

Dimensions (the spec)
    Overall        5.50 (x) x 2.40 (z) x 2.20 (y)
    Belt           1.00 wide, top 0.80, from x -2.75 to +2.75 exactly: conveyors of the same section butt onto it
    Tunnels        opening 1.05 wide x 0.85 high above the belt (y 0.80 .. 1.65), hoods 1.48 wide, top 1.82
    Scanner ring   dia 1.96 about the axis (y 1.20, z 0), x -0.80 .. +0.80; round bore dia 1.44 inside
    Side cabinets  z +-1.17 (1.20 over the door furniture), x -0.66 .. +0.66, top 1.32

Nodes / sockets
    BaggageScreener       root
    |- Body               everything that does not move
    |- Curtain_In         lead-rubber strips at the entry mouth, pivot on their top edge (-2.48, 1.65, 0).  Local Z runs
    |                     across the belt: a POSITIVE turn about local Z swings the strips' lower ends along the flow
    |                     (+X).  0 = hanging, about +49 deg = lying on a bag 0.30 high; useful range 0 .. +80
    |- Curtain_Out        the same at the exit mouth, pivot (2.48, 1.65, 0): it swings out over the next conveyor
    |- Lamp_Clear         green segment of the stack light on the exit hood, pivot (2.20, 1.918, 0)
    |- Lamp_Alarm         red segment above it, pivot (2.20, 2.028, 0).  Both are baked lit: a view dims or tints one with
    |                     a MaterialPropertyBlock on its renderer
    |- Path_1 / Path_2    the belt's ends (-2.75, 0.80, 0) and (+2.75, 0.80, 0): a bag's underside follows this line
    |- Way_In / Way_Out   the same two points
    '- Place_Staff_Work_0 a technician at the control screen, on the floor (0.33, 0, -1.65), turned to face the machine
                          (its yaw is in place_turns.py)

LODs: LOD0 <= 16 000 triangles in 5 renderers; LOD1 <= 4 500 (decimated, ratio fitted to the budget); LOD2 <= 1 000, a
hand-made proxy baked from LOD0, with the curtains drawn as still sheets of the body (3 renderers).
"""

import os
import sys
from math import pi, radians, cos, sin, atan2, hypot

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
from simulean_kit import V, Part, rrect, circle, fillet_closed, finish  # noqa: E402

NAME = 'BaggageScreener'
LIMITS = tuple(L.load_spec(NAME)['budget']['tris'])

# ---- sizes (authored axes: x flow, y across with the front on -Y, z up) --------------------------------------------
XE = L.value(NAME, 'length') / 2            # belt end
BZ = L.value(NAME, 'belt_top')
BW = L.value(NAME, 'belt_width') / 2
OW = L.value(NAME, 'opening_width') / 2     # tunnel opening, half width
OT = BZ + L.value(NAME, 'opening_height')   # lintel
OB = 0.66                                   # tunnel floor, under the belt bed
BELT_R = 0.05                               # end drums
XH = 2.70                                   # hood end face (the belt's nose stands proud of it)
HX0 = 0.70                                  # hood's inner end, inside the ring housing
HW, HZ0, HZ1 = 0.74, 0.56, 1.82             # hood outside: half width, bottom, top
RR, RZ, RX = L.value(NAME, 'ring_diameter') / 2, 1.20, 0.80   # ring: radius, axis height, half length
RB = L.value(NAME, 'bore_diameter') / 2
PX, PY0, PY1 = 0.66, 0.70, 1.17             # side cabinets: half length, inner and outer face
PZ0, PZ1 = 0.13, 1.32
CURT = {n: L.from_unity(L.socket(NAME, n), SP.STATION_TURN) for n in ('Curtain_In', 'Curtain_Out')}
LAMP = {n: L.from_unity(L.socket(NAME, n), SP.STATION_TURN) for n in ('Lamp_Clear', 'Lamp_Alarm')}
LAMP_H, LAMP_R = 0.11, 0.048
SHOULDER = ((1.17, 1.00), (1.05, 1.32))     # sloping face of the cabinets (y, z): carries the screen
SCREEN = (0.33, 0.40, 0.23)                 # centre x, width, height on the slope

MATS = {}
WEIGHTS = {'Body': 1.0, 'Curtain_In': 0.8, 'Curtain_Out': 0.8, 'Lamp_Clear': 1.2, 'Lamp_Alarm': 1.2,
           'Body_P2': 0.6, 'Lamp_Clear_P2': 2.0, 'Lamp_Alarm_P2': 2.0}
LOD_PLAN = {}
MEASURED = {}


# =============================================================================
# materials
# =============================================================================

def slope_frame(cx, side=-1):
    """(origin, u, v, n) of the cabinet's sloping face at x = cx on the front (side -1) or rear (+1)."""
    (y0, z0), (y1, z1) = SHOULDER
    ln = hypot(y1 - y0, z1 - z0)
    v = V((0, side * (y1 - y0) / ln, (z1 - z0) / ln))
    n = V((0, side * (z1 - z0) / ln, (y0 - y1) / ln))
    return V((cx, side * (y0 + y1) / 2, (z0 + z1) / 2)), V((-side, 0, 0)), v, n


def belt_rubber(name):
    """Belt band: dark ribless rubber with a fine fabric grain and faint tracks along the run, no lying dust (the band
    is wiped by every bag)."""
    mat = M._new(name)
    nb = K.NB(mat)
    track = nb.noise(1.0, 5, 0.6, vec=nb.scaled(0.6, 26, 1))
    col = nb.mixc(nb.mr(track, 0.42, 0.72), (0.020, 0.021, 0.023), (0.046, 0.046, 0.046))
    return K.finalize_material(nb, col, nb.mr(track, 0.3, 0.7, 0.78, 0.64), 0.0, nb.bump(nb.noise(700, 2), 0.10, 0.0005))


def build_materials():
    MATS.clear()
    o, u, v, n = slope_frame(SCREEN[0])
    w, h = SCREEN[1] - 0.05, SCREEN[2] - 0.05
    MATS.update({
        'Shell': M.paint('Shell', (0.29, 0.315, 0.325), rough=0.40, wear=0.08, dirt=0.35),
        'Door': M.paint('Door', (0.40, 0.425, 0.43), rough=0.38, wear=0.10, dirt=0.35),
        'Graphite': M.paint('Graphite', (0.040, 0.046, 0.054), rough=0.42, wear=0.10, dirt=0.12),
        'Accent': M.paint('Accent', (0.012, 0.15, 0.27), rough=0.34, wear=0.12, dirt=0.35),
        'Frame': M.paint('Frame', (0.075, 0.082, 0.092), rough=0.48, wear=0.35, dirt=0.7),
        'Gap': M.plastic('Gap', color=(0.008, 0.008, 0.009), rough=0.8),
        'Vent': M.plastic('Vent', color=(0.13, 0.14, 0.145), rough=0.7),         # louvre backs: a far LOD keeps them grey
        'Seam': M.plastic('Seam', color=(0.085, 0.09, 0.095), rough=0.8),       # door gaps: 6 mm fill a far LOD's texel
        'Black': M.plastic('Black', color=(0.020, 0.020, 0.022), rough=0.45),
        'Trim': M.rubber('Trim', color=(0.024, 0.025, 0.027), rough=0.7),
        'Lining': M.paint('Lining', (0.30, 0.31, 0.31), rough=0.5, wear=0.25, dirt=0.2),
        'Bore': M.plastic('Bore', color=(0.42, 0.44, 0.45), rough=0.45, grain=0.03),
        'Window': M.glass('Window', tint=(0.010, 0.016, 0.022)),
        'Steel': M.dark_steel('Steel', color=(0.46, 0.47, 0.48), rough=0.34, metal=0.95),
        'Belt': belt_rubber('Belt'),
        'Lead': M.rubber('Lead', color=(0.075, 0.080, 0.090), rough=0.52),
        'Yellow': M.paint('Yellow', (0.80, 0.50, 0.010), rough=0.40, wear=0.15, dirt=0.4),
        'Red': M.plastic('Red', color=(0.60, 0.012, 0.008), rough=0.35, grain=0.02),
        'Light': M.lens('Light', (0.85, 0.93, 1.0)),
        'Screen': M.screen('Screen', o - u * (w / 2) - v * (h / 2) + n * 0.02, u, v, (w, h)),
        'Clear': M.lens('Clear', (0.03, 0.85, 0.16)),
        'Alarm': M.lens('Alarm', (1.00, 0.025, 0.012)),
    })


# =============================================================================
# part helpers
# =============================================================================

def mk(name, fn, bevel=0.0, seg=1, texel=None, cull=None):
    p = Part(name, texel=texel)
    fn(p)
    ob = p.build(MATS)
    if cull:
        K.cull_faces(ob, cull)
    finish(ob, bevel, seg, 40, 38)
    return ob


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def frame_of(face, at):
    """Placement (u, v, n) -> point for a fitting on a face: 'front' / 'rear' (y = -+at, u along x, v up), 'top'
    (z = at, u along x, v along y), 'in' / 'out' (x = -+at, u along y, v up)."""
    return {'front': lambda u, v, n: V((u, -at - n, v)), 'rear': lambda u, v, n: V((u, at + n, v)),
            'top': lambda u, v, n: V((u, v, at + n)), 'in': lambda u, v, n: V((-at - n, u, v)),
            'out': lambda u, v, n: V((at + n, u, v))}[face]


def flat(p, P, pts, n, mat):
    """One face lying n above a face, turned outwards (a lone face has no inside for the kit to find)."""
    v = [P(a, b, n) for a, b in pts]
    nrm = sum(((v[i] - v[0]).cross(v[i + 1] - v[0]) for i in range(1, len(v) - 1)), V((0, 0, 0)))
    if nrm.dot(P(0, 0, 1) - P(0, 0, 0)) < 0:
        v.reverse()
    p.add(v, [tuple(range(len(v)))], mat, recalc=False)


def slab(p, P, cu, cv, w, h, t, mat, r=0.02, edge=0.006, crown=0.0, n0=0.0, seg=2):
    """A moulded plate on a face: rounded corners, a turned-over edge and, with `crown`, a slightly bulging middle."""
    def ring(inset, n):
        return [P(u, v, n) for u, v in rrect(w - 2 * inset, h - 2 * inset, max(r - inset, 0.002), seg, cu, cv)]
    if t < 0.004:                                                       # a thin plate: no edge worth modelling
        flat(p, P, rrect(w, h, r, seg, cu, cv), n0 + t, mat)
        return
    rings = [ring(0, n0), ring(0, n0 + t - edge), ring(edge, n0 + t)]
    if crown and edge >= 0.006:
        rings.insert(2, ring(0.3 * edge, n0 + t - 0.3 * edge))
    if crown:
        rings.append(ring(edge + 0.22 * min(w, h), n0 + t + crown))
    p.loft(rings, mat, cap0=False)


def door(p, face, at, u0, u1, v0, v1, mat='Door', hinge=None, handle=True, r=0.03, crown=0.004):
    """Service door: a dark gap line, a crowned leaf, barrel hinges at u = `hinge` side ('lo' | 'hi') and a recessed
    swing handle at the other."""
    P = frame_of(face, at)
    cu, cv, w, h = (u0 + u1) / 2, (v0 + v1) / 2, u1 - u0, v1 - v0
    slab(p, P, cu, cv, w + 0.012, h + 0.012, 0.0015, 'Seam', r=r + 0.006, edge=0.0005, n0=-0.001)
    slab(p, P, cu, cv, w, h, 0.012, mat, r=r, crown=crown)
    if hinge:
        uh = u0 - 0.004 if hinge == 'lo' else u1 + 0.004
        for vh in (v0 + 0.14 * h + 0.02, v1 - 0.14 * h - 0.02):
            p.cylinder(P(uh, vh - 0.035, 0.010), P(uh, vh + 0.035, 0.010), 0.010, 'Steel', n=6)
    if handle:
        ul = (u1 - 0.055) if hinge != 'hi' else (u0 + 0.055)
        swing_handle(p, P, ul, cv, 0.012)


def swing_handle(p, P, u, v, n):
    slab(p, P, u, v, 0.044, 0.17, 0.0035, 'Black', r=0.018, n0=n)
    slab(p, P, u, v + 0.012, 0.022, 0.115, 0.010, 'Steel', r=0.010, edge=0.004, n0=n + 0.003, seg=1)
    p.cylinder(P(u, v - 0.062, n + 0.003), P(u, v - 0.062, n + 0.009), 0.010, 'Steel', n=6)


def grille(p, P, cu, cv, w, h, rows, n0):
    """Louvred opening: a frame, a dark back and sloping blades with air between them."""
    slab(p, P, cu, cv, w, h, 0.003, 'Vent', r=0.012, edge=0.001, n0=n0)
    pitch = (h - 0.03) / rows
    for i in range(rows):
        v = cv - h / 2 + 0.015 + pitch * (i + 0.5)
        s = [(v - 0.30 * pitch, 0.012), (v - 0.18 * pitch, 0.012), (v + 0.34 * pitch, 0.003), (v + 0.20 * pitch, 0.003)]
        p.loft([[P(cu + sx * (w / 2 - 0.012), vv, n0 + nn) for vv, nn in s] for sx in (-1, 1)], 'Shell')


def estop(p, P, u, v, n=0.0):
    slab(p, P, u, v, 0.085, 0.085, 0.022, 'Yellow', r=0.012, edge=0.005, n0=n)
    prof = [(0.022, 0.017), (0.030, 0.017), (0.030, 0.029), (0.038, 0.029), (0.042, 0.022)]
    c = [[P(u + r * cos(a), v + r * sin(a), n + t) for a in [2 * pi * i / 12 for i in range(12)]] for t, r in prof]
    p.loft(c, 'Red', cap0=False)


def radiation_sign(p, P, u, v, s, n=0.0):
    """The standard ionising-radiation sign: yellow plate, black trefoil."""
    slab(p, P, u, v, s, s, 0.003, 'Yellow', r=0.10 * s, edge=0.001, n0=n)

    def solid(pts):
        flat(p, P, [(u + a, v + b) for a, b in pts], n + 0.0045, 'Black')
    solid(circle(0.075 * s, 6))
    for k in range(3):
        a0 = radians(-120 + 120 * k)
        out = [(0.38 * s * cos(a0 + radians(d)), 0.38 * s * sin(a0 + radians(d))) for d in (0, 20, 40, 60)]
        inn = [(0.13 * s * cos(a0 + radians(d)), 0.13 * s * sin(a0 + radians(d))) for d in (60, 0)]
        solid(out + inn)


ANG = 44                                    # points round the bore
ANG_RING = 60                               # and round the housing, whose outline shows


def angles(ANG):
    """Directions round the ring axis, the tunnel opening's corners among them so a square ring keeps its corners."""
    a = [2 * pi * i / ANG for i in range(ANG)]
    for y, z in ((OW, OT - RZ), (-OW, OT - RZ), (-OW, OB - RZ), (OW, OB - RZ)):
        t = atan2(z, y) % (2 * pi)
        i = min(range(ANG), key=lambda k: abs((a[k] - t + pi) % (2 * pi) - pi))
        a[i] = t
    return a


def ring_c(x, r, n=ANG):
    return [V((x, r * cos(a), RZ + r * sin(a))) for a in angles(n)]


def ring_q(x, hw=OW, z0=OB, z1=OT, n=ANG):
    """The tunnel's rectangle sampled in the ring's directions."""
    out = []
    for a in angles(n):
        c, s = cos(a), sin(a)
        t = min(hw / abs(c) if abs(c) > 1e-6 else 1e9, ((z1 - RZ) if s > 0 else (RZ - z0)) / max(abs(s), 1e-6))
        out.append(V((x, t * c, RZ + t * s)))
    return out


# =============================================================================
# the scanner ring and its bore
# =============================================================================

def ring_housing(p):
    """The round housing: rounded shoulders, a recessed ventilated band round the middle, a dark disc on each end."""
    # (x, radius, material of the band that leads on to the next station), from the end face to the middle
    half = [(RX - 0.035, 0.845, 'Accent'), (RX - 0.012, 0.850, 'Accent'), (RX - 0.004, 0.868, 'Shell'),
            (RX, 0.878, 'Shell'), (RX - 0.012, 0.912, 'Shell'), (RX - 0.045, 0.948, 'Shell'), (RX - 0.10, 0.970, 'Shell'),
            (RX - 0.17, RR, 'Shell'), (0.42, RR, 'Gap'), (0.412, RR - 0.008, 'Graphite'), (0.21, RR - 0.008, 'Graphite'),
            (0.20, RR - 0.026, 'Graphite')]
    n = ANG_RING
    rings = [ring_q(-RX + 0.035, 0.62, 0.62, 1.74, n)] + [ring_c(-x, r, n) for x, r, _ in half] + \
        [ring_c(x, r, n) for x, r, _ in reversed(half)] + [ring_q(RX - 0.035, 0.62, 0.62, 1.74, n)]
    m = [h[2] for h in half]
    bands = ['Graphite'] + m + m[:-1][::-1] + ['Graphite']
    p.loft(rings, 'Shell', band_mats=bands, cap0=False, cap1=False)


def ring_fins(p):
    """Cooling fins across the recessed band, on the part of the ring that shows above the cabinets."""
    for i in range(25):
        a = radians(12 + 156 * i / 24)
        R = Matrix.Rotation(a, 3, 'X')
        r = RR - 0.017
        p.box((0, r * cos(a), RZ + r * sin(a)), (0.36, 0.020, 0.030), 'Graphite', rot=R)


def bore(p):
    """The round bore between the two tunnels with the scan window, and two service light lines."""
    e = 0.60
    rings = [ring_q(-e)] + [ring_c(x, RB) for x in (-e, -0.17, -0.14, -0.05, 0.05, 0.14, 0.17, e)] + [ring_q(e)]
    mats = ['Lining', 'Bore', 'Light', 'Black', 'Window', 'Black', 'Light', 'Bore', 'Lining']
    p.loft(rings, 'Bore', band_mats=mats, cap0=False, cap1=False)


def inward(ob):
    """Turn an open tube's faces towards its axis (the bag's camera sees the inside only)."""
    me = ob.data
    s = 0.0
    for f in me.polygons:
        c = f.center
        s += f.area * (f.normal.y * -c.y + f.normal.z * (RZ - c.z))
    if s < 0:
        me.flip_normals()


def outward(ob):
    me = ob.data
    s = sum(f.area * (f.normal.y * f.center.y + f.normal.z * (f.center.z - RZ)) for f in me.polygons)
    if s < 0:
        me.flip_normals()


# =============================================================================
# tunnels
# =============================================================================

def hood_ring(x, inset=0.0):
    r = 0.22 - 0.5 * inset
    return [V((x, y, z)) for y, z in rrect(2 * (HW - inset), HZ1 - HZ0 - 2 * inset, r, 4, 0, (HZ0 + HZ1) / 2,
                                           (r, r, 0.07, 0.07))]


def open_ring(x, grow=0.0):
    r = 0.012 + grow
    return [V((x, y, z)) for y, z in rrect(2 * (OW + grow), OT - OB + 2 * grow, r, 4, 0, (OT + OB) / 2, (r, r, r, r))]


def hood(s):
    """One shielded tunnel: two moulded shells with a joint between them, steel-lined, with a rubber mouth frame."""
    def f(p):
        st = [(HX0, 0, 'Shell'), (0.905, 0, 'Accent'), (0.935, 0, 'Shell'), (1.572, 0, 'Shell'), (1.582, 0.010, 'Gap'),
              (1.598, 0.010, 'Shell'), (1.608, 0, 'Shell'), (XH - 0.055, 0, 'Shell'), (XH - 0.016, 0.014, 'Shell'),
              (XH, 0.050, 'Shell')]
        rings = [hood_ring(s * x, i) for x, i, _ in st] + [open_ring(s * XH), open_ring(s * HX0 * 0.86)]
        p.loft(rings, 'Shell', band_mats=[m for _, _, m in st] + ['Lining', 'Shell'], wrap=True)
    return f


def mouth(s):
    def f(p):
        a = [(XH - 0.004, 0.058), (XH + 0.016, 0.058), (XH + 0.026, 0.048), (XH + 0.026, 0.010), (XH + 0.018, 0.0),
             (XH - 0.004, 0.0)]
        p.loft([open_ring(s * x, g) for x, g in a], 'Trim', wrap=True)
    return f


def hood_doors(s):
    def f(p):
        for face, sy in (('front', -1), ('rear', 1)):
            for x0, x1, hg in ((1.02, 1.53, 'lo'), (1.65, 2.40, 'hi')):
                u0, u1 = sorted((s * x0, s * x1))
                h = hg if s > 0 else {'lo': 'hi', 'hi': 'lo'}[hg]
                door(p, face, HW, u0, u1, 0.70, 1.54, hinge=h)
            P = frame_of(face, HW)
            if s < 0:                                                   # the way the bags run
                for i in range(3):
                    x, z, a = -1.36 + 0.065 * i, 1.42, 0.035
                    flat(p, P, [(x, z - a), (x + 0.028, z - a), (x + 0.028 + a, z), (x + 0.028, z + a), (x, z + a),
                                (x + a, z)], 0.0185, 'Accent')
            estop(p, P, s * 2.52, 1.30)
            radiation_sign(p, P, s * 2.52, 1.08, 0.13)
            bx(p, s * 2.485, s * 2.555, sy * HW, sy * (HW + 0.028), 0.86, 0.95, 'Black')      # photocell housing
        P = frame_of('top', HZ1)                                                                 # lift-up lids
        for x0, x1 in ((1.02, 1.53), (1.65, 2.02)):
            u0, u1 = sorted((s * x0, s * x1))
            door(p, 'top', HZ1, u0, u1, -0.42, 0.42, handle=False)
            for u in (u0 + 0.12, u1 - 0.12):
                p.cylinder(P(u - 0.04, 0.43, 0.010), P(u + 0.04, 0.43, 0.010), 0.011, 'Steel', n=8)
                slab(p, P, u, -0.40, 0.05, 0.075, 0.009, 'Black', r=0.010, edge=0.003, n0=0.012)
        P = frame_of('out' if s > 0 else 'in', XH)
        radiation_sign(p, P, 0.0, 1.737, 0.052 * 1.25)
    return f


def curtain_parts(s):
    """Fixed part of a curtain: the clamp bar under the lintel."""
    def f(p):
        x = s * 2.48
        bx(p, x - 0.020, x + 0.020, -OW + 0.004, OW - 0.004, OT - 0.022, OT + 0.006, 'Steel')
        for y in (-0.42, -0.14, 0.14, 0.42):
            p.cylinder((x - 0.024, y, OT - 0.012), (x + 0.024, y, OT - 0.012), 0.007, 'Black', n=6)
    return f


def curtain(name, s):
    """Two overlapping rows of lead-rubber strips; each hangs a little differently, as used curtains do."""
    x0, _, z0 = CURT[name]

    def f(p):
        n = 9
        w = (2 * OW - 0.03) / n
        for row in (0, 1):
            for i in range(n - row):
                yc = -OW + 0.015 + w * (i + 0.5 + 0.5 * row)
                k = i * 7 + row * 3 + (4 if s > 0 else 0)
                lean, curl = 0.010 * sin(1.7 * k), 0.010 * cos(2.3 * k)
                bottom = BZ + 0.008 + 0.006 * (k % 3)
                xr = x0 + (0.008 if row else -0.008)
                rings = []
                for t in (0.0, 0.35, 0.7, 1.0):
                    z = z0 - 0.004 + (bottom - z0 + 0.004) * t
                    x = xr + lean * t + curl * sin(pi * t)
                    tw = 0.0025 * t * (1 if k % 2 else -1)
                    y0, y1 = yc - w / 2 + 0.002, yc + w / 2 - 0.002
                    rings.append([V((x - 0.0025 - tw, y0, z)), V((x - 0.0025 + tw, y1, z)),
                                  V((x + 0.0025 + tw, y1, z)), V((x + 0.0025 - tw, y0, z))])
                p.loft(rings, 'Lead')
    ob = mk(name, f)
    return ob


# =============================================================================
# belt, base, cabinets
# =============================================================================

def belt(p):
    """The band as one closed loop round its end drums, on a slider bed between low steel side plates."""
    n = 10
    zc = BZ - BELT_R
    pts = [(XE - BELT_R + BELT_R * cos(-pi / 2 + pi * i / n), zc + BELT_R * sin(-pi / 2 + pi * i / n)) for i in range(n + 1)]
    pts += [(-x, z) for x, z in reversed(pts)]
    p.extrude(pts, 'Y', -BW, BW, 'Belt')


def belt_bed(p):
    for sy in (-1, 1):
        y0, y1 = sorted((sy * (BW + 0.002), sy * (OW - 0.001)))
        bx(p, -XE, XE, y0, y1, 0.685, 0.822, 'Steel')
        for sx in (-1, 1):                                              # drum shaft ends
            yb = sy * (OW - 0.001)
            p.cylinder((sx * (XE - BELT_R), yb, BZ - BELT_R), (sx * (XE - BELT_R), yb + sy * 0.004, BZ - BELT_R), 0.018, 'Black', n=8)


def foot(p, x, y, z_top, r=0.045):
    p.lathe([(0.0, r), (0.010, r), (0.020, 0.55 * r), (0.028, 0.016), (z_top, 0.016)], 8, 'Steel', center=(x, y, 0),
            axis='Z', mats=['Trim', 'Trim', 'Steel', 'Steel'], cap1=False)


def tube(p, x0, x1, y0, y1, z0, z1):
    bx(p, x0, x1, y0, y1, z0, z1, 'Frame')


def base_frame(p):
    """Welded tube frame under each tunnel."""
    for s in (-1, 1):
        for y in (-0.62, 0.62):
            tube(p, s * 0.72, s * 2.62, y - 0.027, y + 0.027, 0.20, 0.28)
            for x in (1.12, 2.55):
                tube(p, s * (x - 0.035), s * (x + 0.035), y - 0.035, y + 0.035, 0.08, 0.565)
        for x in (1.12, 2.55):
            tube(p, s * (x - 0.03), s * (x + 0.03), -0.60, 0.60, 0.215, 0.265)
            tube(p, s * (x - 0.03), s * (x + 0.03), -0.60, 0.60, 0.51, 0.565)
    tube(p, -0.62, 0.62, -0.72, 0.72, 0.09, 0.30)                       # sub-frame that carries the ring
    for sx in (-1, 1):
        for sy in (-1, 1):                                              # cradle blocks under the ring's ends
            tube(p, sx * 0.61, sx * 0.76, sy * 0.40, sy * 0.71, 0.19, 0.42)


def feet(p):
    for s in (-1, 1):
        for sy in (-1, 1):
            for x in (1.12, 2.55):
                foot(p, s * x, sy * 0.62, 0.085)
            foot(p, s * 0.56, sy * 1.08, PZ0 + 0.01, r=0.055)


def drive(p):
    """Belt drive under the exit tunnel: gearbox, finned motor, guarded chain up to the drum."""
    bx(p, 1.78, 2.00, -0.16, 0.10, 0.36, 0.56, 'Accent')
    p.cylinder((1.89, 0.10, 0.45), (1.89, 0.46, 0.45), 0.085, 'Accent', n=14)
    for i in range(6):
        y = 0.15 + 0.05 * i
        p.cylinder((1.89, y, 0.45), (1.89, y + 0.012, 0.45), 0.10, 'Accent', n=14)
    p.cylinder((1.89, 0.46, 0.45), (1.89, 0.52, 0.45), 0.095, 'Black', n=14)
    bx(p, 1.84, 2.60, -0.22, -0.16, 0.44, 0.60, 'Black')


def cabinet(sy):
    """One side cabinet: an upright body with a sloping shoulder, end faces rounded over, on a dark plinth."""
    (ya, za), (yb, zb) = SHOULDER

    def ring(x, d):
        q = [(PY0, PZ0 + 0.05 + d), (PY1 - d, PZ0 + 0.05 + d), (ya - d, za - 0.3 * d), (yb - 0.7 * d, zb - d), (PY0, zb - d)]
        return [V((x, sy * y, z)) for y, z in fillet_closed(q, [0, 0.03, 0.10, 0.06, 0], 3)]

    def f(p):
        p.loft([ring(-PX, 0.03), ring(-PX + 0.009, 0.009), ring(-PX + 0.03, 0), ring(PX - 0.03, 0),
                ring(PX - 0.009, 0.009), ring(PX, 0.03)], 'Shell')
        bx(p, -PX + 0.05, PX - 0.05, sy * PY0, sy * (PY1 - 0.05), PZ0 - 0.045, PZ0 + 0.055, 'Graphite')
    return f


def cabinet_fittings(p):
    for face, sy in (('front', -1), ('rear', 1)):
        P = frame_of(face, PY1)
        door(p, face, PY1, -0.605, -0.012, 0.22, 0.93, hinge='lo', crown=0.003)
        door(p, face, PY1, 0.012, 0.605, 0.22, 0.93, hinge='hi', crown=0.003)
        grille(p, P, -0.34, 0.40, 0.40, 0.24, 7, 0.0145)
        grille(p, P, 0.34, 0.40, 0.40, 0.24, 7, 0.0145)
        radiation_sign(p, P, 0.34, 0.78, 0.13, n=0.0145)
        slab(p, P, -0.34, 0.80, 0.15, 0.07, 0.003, 'Steel', r=0.006, edge=0.001, n0=0.0145)       # data plate


def console(p):
    """Control screen and keys on the front shoulder; on the rear one a blanked service socket plate."""
    o, u, v, n = slope_frame(SCREEN[0])
    P = lambda a, b, c: o + u * a + v * b + n * c                       # noqa: E731
    slab(p, P, 0, 0, SCREEN[1], SCREEN[2], 0.019, 'Black', r=0.018, edge=0.007, n0=-0.002)
    slab(p, P, 0, 0, SCREEN[1] - 0.05, SCREEN[2] - 0.05, 0.0035, 'Screen', r=0.004, edge=0.001, n0=0.016)
    slab(p, P, -0.42, 0, 0.30, 0.20, 0.008, 'Graphite', r=0.018, edge=0.003, n0=-0.001)
    for i, m in enumerate(('Clear', 'Yellow', 'Black')):
        c = -0.50 + 0.065 * i
        p.cylinder(P(c, 0.045, 0.006), P(c, 0.045, 0.018), 0.017, m, n=12)
    p.cylinder(P(-0.50, -0.045, 0.006), P(-0.50, -0.045, 0.016), 0.019, 'Steel', n=12)            # key switch
    slab(p, P, -0.50, -0.045, 0.006, 0.030, 0.014, 'Steel', r=0.002, edge=0.001, n0=0.016)
    q = lambda a, b, c: P(-0.36 + a, -0.03 + b, c)                      # noqa: E731
    estop(p, q, 0, 0, 0.006)
    o2, u2, v2, n2 = slope_frame(0.0, 1)
    Q = lambda a, b, c: o2 + u2 * a + v2 * b + n2 * c                   # noqa: E731
    slab(p, Q, 0, 0, 0.62, 0.20, 0.008, 'Graphite', r=0.018, edge=0.003, n0=-0.001)
    for a in (-0.22, -0.11, 0.0):
        slab(p, Q, a, 0, 0.075, 0.095, 0.014, 'Black', r=0.010, edge=0.004, n0=0.006)
    estop(p, lambda a, b, c: Q(0.2 + a, b, c), 0, 0, 0.006)


def cables(p):
    """Cable entry, at the rear under the entry tunnel: a gland box fed from a floor duct, hoses into the cabinet."""
    bx(p, -1.62, -1.24, 0.66, 0.86, 0.30, 0.54, 'Shell')
    slab(p, frame_of('rear', 0.86), -1.43, 0.42, 0.33, 0.19, 0.008, 'Door', r=0.012, edge=0.003)
    for x in (-1.56, -1.30):
        for z in (0.35, 0.49):
            p.cylinder((x, 0.868, z), (x, 0.873, z), 0.008, 'Steel', n=6)
    bx(p, -1.62, -1.24, 0.68, 0.86, 0.0, 0.035, 'Steel')                # floor duct plate
    for i, x in enumerate((-1.55, -1.43, -1.31)):
        p.cylinder((x, 0.77, 0.03), (x, 0.77, 0.30), 0.026, 'Black', n=8)
        p.cylinder((x, 0.77, 0.27), (x, 0.77, 0.30), 0.036, 'Steel', n=6)
    for i, z in enumerate((0.36, 0.47)):
        y1 = 0.90 + 0.09 * i
        path = K.fillet([(-1.24, 0.78, z), (-1.02, 0.78, z), (-0.90, y1, z - 0.02), (-0.62, y1, z - 0.02)], 0.09, 3)
        p.sweep(path, circle(0.024, 6), 'Black')
        p.cylinder((-1.24, 0.78, z), (-1.205, 0.78, z), 0.034, 'Steel', n=6)
        p.cylinder((-PX - 0.03, y1, z - 0.02), (-PX + 0.03, y1, z - 0.02), 0.034, 'Steel', n=6)


# =============================================================================
# stack light
# =============================================================================

def stack_body(p):
    x, y, _ = LAMP['Lamp_Clear']
    z = HZ1
    top = LAMP['Lamp_Alarm'][2] + LAMP_H
    p.lathe([(z - 0.002, 0.065), (z + 0.010, 0.065), (z + 0.018, 0.022), (z + 0.066, 0.022), (z + 0.074, LAMP_R + 0.003),
             (z + 0.099, LAMP_R + 0.003), (z + 0.099, 0.012)], 18, 'Black', center=(x, y, 0), axis='Z', cap1=False)
    p.lathe([(top - 0.004, 0.02), (top - 0.004, LAMP_R + 0.003), (top + 0.034, LAMP_R + 0.003), (top + 0.054, 0.034),
             (2.20, 0.012)], 18, 'Black', center=(x, y, 0), axis='Z', cap0=False)


def lamp(name, mat):
    x, y, z = LAMP[name]

    def f(p):
        r = LAMP_R
        p.lathe([(z, r), (z + LAMP_H - 0.010, r), (z + LAMP_H - 0.010, r + 0.003), (z + LAMP_H - 0.004, r + 0.003)], 18, mat,
                center=(x, y, 0), axis='Z', mats=[mat, 'Black', 'Black'], cap0=False, cap1=False)
    ob = mk(name, f)
    return ob


# =============================================================================
# assembly
# =============================================================================

def build():
    build_materials()
    parts = {}

    def add(name, fn, bevel=0.0, **k):
        parts[name] = mk('P_' + name, fn, bevel, **k)
    # the ring's flank between the cabinets, and its underside over the sub-frame, are never seen
    add('Ring', ring_housing, cull=lambda c, n: abs(c.x) < 0.6 and c.z < 1.24)
    outward(parts['Ring'])
    add('Fins', ring_fins)
    add('Bore', bore)
    inward(parts['Bore'])
    for s, n in ((-1, 'In'), (1, 'Out')):
        add('Hood' + n, hood(s))
        add('Mouth' + n, mouth(s))
        add('HoodDoors' + n, hood_doors(s), texel=1.4)
        add('Clamp' + n, curtain_parts(s))
    add('Belt', belt)
    add('Bed', belt_bed)
    add('Frame', base_frame)
    add('Feet', feet)
    add('Drive', drive, texel=0.6)
    add('CabF', cabinet(-1))
    add('CabR', cabinet(1))
    add('CabFit', cabinet_fittings, texel=1.6)
    add('Console', console, texel=2.2)
    add('Cables', cables)
    add('Stack', stack_body, texel=1.6)
    print('[screener] triangles per part: ' + ', '.join(f'{n} {K.tri_count(o)}' for n, o in parts.items()))
    measure(parts)
    out = [curtain('Curtain_In', -1), curtain('Curtain_Out', 1), lamp('Lamp_Clear', 'Clear'), lamp('Lamp_Alarm', 'Alarm')]
    body = K.join(list(parts.values()), 'Body')
    fit_lod1(body, out)
    return [body] + out


def measure(parts):
    lo, hi = L.bounds([parts['Belt']])
    MEASURED.update(length=hi[0] - lo[0], belt_top=hi[2], belt_width=hi[1] - lo[1], belt_end_in=lo[0], belt_end_out=hi[0])
    inner = [v.co for v in parts['HoodIn'].data.vertices if abs(v.co.x + XH) < 1e-4 and abs(v.co.y) < OW + 0.01
             and v.co.z < OT + 0.01]
    MEASURED.update(opening_width=max(c.y for c in inner) - min(c.y for c in inner),
                    opening_height=max(c.z for c in inner) - hi[2])
    MEASURED['ring_diameter'] = 2 * (max(v.co.z for v in parts['Ring'].data.vertices) - RZ)
    co = [v.co for v in parts['Bore'].data.vertices if abs(abs(v.co.x) - 0.05) < 1e-4]
    MEASURED['bore_diameter'] = 2 * max(hypot(c.y, c.z - RZ) for c in co)


def fit_lod1(body, others):
    """Decimation ratio of the body so that LOD1 stays inside the budget with the other nodes' LOD1."""
    ratios = {'Curtain_In': 0.45, 'Curtain_Out': 0.45, 'Lamp_Clear': 0.6, 'Lamp_Alarm': 0.6}
    room = LIMITS[1] - sum(int(K.tri_count(o) * ratios[o.name]) + 4 for o in others)
    r = min(1.0, room / K.tri_count(body))
    for _ in range(12):
        c = K.make_lod(body, r, 'tmp_body')
        n = K.tri_count(c)
        K.remove_objects([c])
        if n <= room:
            break
        r *= 0.96
    LOD_PLAN['Body'] = (r, 'proxy')
    for n, q in ratios.items():
        LOD_PLAN[n] = (q, None if n.startswith('Curtain') else 'proxy')


def proxies():
    """LOD2: the same outline from a few solids, with own islands in the atlas, baked from LOD0.  The transfer's rays
    start 20 mm outside a proxy face, so each face lies far enough out for them to start clear of the emergency stops,
    handles, screen and mouth frame in front of it; from inside a fitting they would bake dark.  The still curtain
    sheets have no LOD0 body behind them and take the transfer's fallback, a dark grey like the lead rubber's."""
    side, top, end = HW + 0.024, HZ1 + 0.010, XH + 0.010
    n = 24
    k = 1 / cos(pi / n)                                                 # the facets lie outside the true circle

    def ring(x, r):
        return ring_c(x, r * k, n)

    def disc(x):                                                        # inner edge of the end faces, inside the hoods
        return ring_q(x, 0.65, 0.60, 1.74, n)
    p = Part('Ring_P2')
    p.loft([disc(-RX), ring(-RX, 0.838), ring(-RX, 0.878), ring(-RX + 0.035, 0.955), ring(-RX + 0.16, RR), ring(-0.41, RR), ring(0.41, RR),
            ring(RX - 0.16, RR), ring(RX - 0.035, 0.955), ring(RX, 0.878),
            ring(RX, 0.838), disc(RX)], 'Shell',
           band_mats=['Graphite'] + ['Shell'] * 4 + ['Graphite'] + ['Shell'] * 4 + ['Graphite'],
           cap0=False, cap1=False)
    ro = p.build(MATS)
    K.cull_faces(ro, lambda c, _: abs(c.x) < 0.6 and c.z < 1.24)         # between the cabinets, as on LOD0
    finish(ro, 0.0, 1, 40, 40)
    outward(ro)
    p = Part('Body_P2')
    for s in (-1, 1):
        def sec(x, w, z0, z1, r):
            return [V((s * x, y, z)) for y, z in rrect(2 * w, z1 - z0, r, 1, 0, (z0 + z1) / 2, (r, r, 0.03, 0.03))]
        p.loft([sec(0.76, side, HZ0, top, 0.18), sec(XH - 0.03, side, HZ0, top, 0.18),
                sec(end, HW - 0.03, HZ0 + 0.03, HZ1 - 0.03, 0.17), sec(end, OW, BZ, OT, 0.01),
                sec(2.49, OW, BZ, OT, 0.01)], 'Shell', band_mats=['Shell', 'Shell', 'Shell', 'Lining'], cap0=False, cap_mat='Lead')
        for y in (-0.62, 0.62):
            for x in (1.12, 2.55):
                bx(p, s * (x - 0.035), s * (x + 0.035), y - 0.035, y + 0.035, 0.0, HZ0, 'Frame')
            bx(p, s * 0.72, s * 2.62, y - 0.03, y + 0.03, 0.20, 0.28, 'Frame')
        bx(p, s * 2.49, s * XE, -OW, OW, 0.70, BZ, 'Belt')
        (ya, za), (yb, zb) = SHOULDER
        p.extrude([(s * y, z) for y, z in ((PY0, 0.09), (PY1, 0.09), (PY1 + 0.012, 0.22), (PY1 + 0.012, 0.93),
                                           (ya + 0.028, za + 0.01), (yb + 0.028, zb + 0.01), (PY0, zb + 0.01))], 'X', -PX, PX, 'Shell')
    bx(p, 1.78, 2.00, -0.16, 0.50, 0.35, 0.56, 'Accent')
    bx(p, -1.62, -1.24, 0.66, 0.86, 0.0, 0.54, 'Shell')
    bo = p.build(MATS)
    finish(bo, 0.0, 1, 40, 40)
    x, y, _ = LAMP['Lamp_Clear']
    p = Part('Stack_P2', texel=3.0)
    p.lathe([(HZ1, 0.03), (LAMP['Lamp_Clear'][2], 0.03)], 6, 'Black', center=(x, y, 0), axis='Z')
    p.lathe([(LAMP['Lamp_Alarm'][2] + LAMP_H, LAMP_R), (2.20, 0.03)], 8, 'Black', center=(x, y, 0), axis='Z')
    so = p.build(MATS)
    finish(so, 0.0, 1, 40, 40)
    bo = K.join([bo, ro, so], 'Body_P2')
    out = {('Body', 2): bo}
    for nme, mat in (('Lamp_Clear', 'Clear'), ('Lamp_Alarm', 'Alarm')):
        q = Part(nme + '_P2')
        z = LAMP[nme][2]
        q.lathe([(z, LAMP_R), (z + LAMP_H, LAMP_R)], 8, mat, center=(x, y, 0), axis='Z', cap0=False, cap1=False)
        o = q.build(MATS)
        finish(o, 0.0, 1, 40, 40)
        out[(nme, 2)] = o
    return out


def _at(name):
    return L.from_unity(L.socket(NAME, name), SP.STATION_TURN)


NODES = {'Body': ((0, 0, 0), NAME), 'Curtain_In': (CURT['Curtain_In'], NAME), 'Curtain_Out': (CURT['Curtain_Out'], NAME),
         'Lamp_Clear': (LAMP['Lamp_Clear'], NAME), 'Lamp_Alarm': (LAMP['Lamp_Alarm'], NAME),
         **{n: (_at(n), NAME) for n in ('Path_1', 'Path_2', 'Way_In', 'Way_Out', 'Place_Staff_Work_0')}}


# =============================================================================
# --look: close-ups with a suitcase-sized box
# =============================================================================

def preview(lods):
    lod0 = [ls[0] for ls in lods.values()]
    by = {o.name: o for o in lod0}

    def bag(x):
        b = L._box(f'Bag{x}', (0.72, 0.50, 0.30), (x, 0.0, BZ), (0.42, 0.035, 0.03))
        return b
    # the tunnel is closed at both ends: two small lamps, in this preview only, stand in for a scene's ambient light
    # and one before the entry mouth shows its curtain
    for at, watts in (((-1.3, 0, OT - 0.16), 14.0), ((1.3, 0, OT - 0.16), 14.0), ((-3.7, -0.5, 1.45), 22.0)):
        ld = bpy.data.lights.new('Inside', 'POINT')
        ld.energy, ld.shadow_soft_size = watts, 0.12
        lo = bpy.data.objects.new('Inside', ld)
        lo.location = at
        bpy.context.scene.collection.objects.link(lo)
    b_in, b_mid = bag(-2.30), bag(-0.15)
    px, _, pz = CURT['Curtain_In']
    lifted = by['Curtain_In_LOD0'].copy()                       # the entry curtain lying on the bag that passes under it
    bpy.context.scene.collection.objects.link(lifted)
    c = V((px, 0, pz))
    lifted.matrix_world = Matrix.Translation(c) @ Matrix.Rotation(-radians(47), 4, 'Y') @ Matrix.Translation(-c)
    passing = [o for o in lod0 if o is not by['Curtain_In_LOD0']] + [lifted, b_in]
    return dict(
        values=MEASURED, nodes=tuple(NODES),
        extras=[
            dict(name='entry mouth, bag 0.72 x 0.50 x 0.30 passing the curtain', loc=(-4.8, -1.15, 1.55),
                 target=(-2.45, 0.05, 1.20), lens=42, objs=passing),
            dict(name='inside, bag at the ring', loc=(-1.95, -0.22, 1.42), target=(0.0, 0.03, 1.10), lens=22,
                 objs=lod0 + [b_mid]),
            dict(name='control screen and doors', loc=(1.15, -3.0, 1.75), target=(0.05, -1.05, 0.85), lens=38),
            dict(name='rear: cable entry, doors', loc=(-2.3, 3.0, 1.35), target=(-0.75, 0.8, 0.72), lens=35),
            dict(name='stack light and ring', loc=(3.9, -2.2, 2.7), target=(1.3, -0.1, 1.65), lens=38),
            dict(name='exit mouth and drive', loc=(4.3, 2.0, 0.75), target=(2.2, 0.1, 0.85), lens=32),
        ])


if __name__ == '__main__':
    SP.station_main(NAME, build, LOD_PLAN, NODES, WEIGHTS, turn=SP.STATION_TURN, proxies=proxies,
                    proxy_reach={'Body': 0.08, 'Lamp_Clear': 0.04, 'Lamp_Alarm': 0.04}, preview=preview, uv_margin=0.002)
