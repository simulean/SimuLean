"""
SimuLean asset: generic car body in the trim-assembly state (a two-box compact hatchback in the style of the
mid / late 1970s: no brand, no copy of any real model), for
an assembly-line model where dozens to a hundred bodies are on screen.  One folder, one atlas:

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/car_body.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look]
            [--only Set,Set]   bake just those sets; the base set and the FBX stay untouched

Outputs  (Assets/SimuLean.Unity/Art/Models/CarBody/)
    CarBody.fbx      the painted body: doors on, no glass fitted (windscreen, rear and side windows open: the
                     cabin is a hollow painted shell you can see into), dashboard, lights, black wrap-around bumpers (no
                     mirrors: fitted later in trim, and at plant scale two small blocks at the windscreen read as
                     debris on the bonnet); NO wheels (empty arches) -- CarWheel is an option piece
    CarWheel.fbx     one wheel (a tall-sidewall 185 R15 tyre on a silver pressed-steel wheel with ventilation
                     slots and a small chrome hubcap), pivot = hub centre, axle along local X, the outer face
                     towards +X
    CarBody_{Albedo,MetallicSmoothness,Normal,Occlusion,Emission}.png   white paint (CarBody.mat)
    CarBody_<Set>_*.png   the other texture sets (same UVs; the postprocessor makes CarBody_<Set>.mat):
                     paints Red, Blue, Black, Silver (metallic), Green, Yellow; body states BodyInWhite (bare
                     galvanised steel) and Primer (flat grey e-coat) -- see PAINTS / FINISHES.  The two states
                     have nothing fitted: their albedo is RGBA with alpha 0 on the texels of the parts fitted
                     after paint (bumpers, lamp units and lenses, grille, wiper, exhaust tip -- the part FITTED),
                     which makes their materials alpha-clipped, so the same mesh shows the empty lamp
                     apertures and no bumpers
    Tools/Blender/build/CarBody.blend, Tools/Blender/previews/carbody_*.png

Frame (kit rules): authored +X = Unity +X (right-hand side), authored +Y = Unity +Z (FORWARD, the
nose), authored +Z = Unity +Y.  Pivot = the ground under the body centre as if it stood on its wheels
(ground clearance 0.19 m).  Metres.  An authored yaw Rz(t) is Unity Euler(0, -t, 0).

CarBody  3.86 L (bumper to bumper; the shell 3.78) x 1.72 W over the body side (1.77 over the arch lips, which
         cover the tyres, 1.81 over the bumper ends) x 1.40 H; overhangs 0.64 front / 0.57 rear; wheelbase 2.65 m (axles
         at z = +1.30 / -1.35), track 1.56 m, sills at 0.19-0.31 m (jacking points y = +-0.75: where an
         AssemblySkid's pads carry it), cabin floor 0.40 m, shoulder line 0.87 m, belt 0.92 m, bonnet 0.75-0.95 m,
         windscreen about 38 deg and hatch about 25 deg from vertical.  Left-hand drive.
    Sockets (bare Transforms):
    ConsoleSocket   (0, 0.40, 0.00): cabin floor between the front seats; a CentralConsole goes here
                    with identity rotation (its long side along the car)
    SteeringSocket  (-0.37, 0.97, 0.30): steering-wheel hub (driver side, left); the socket is tilted
                    25 deg so a SteeringWheel (axis along local Z) sits with its face towards the driver
    SeatSocket      (0, 0.40, -0.05): cabin floor at the centre of the front row; a JisSeats/SeatSet (both front
                    seats and the rear bench as fitted, one model) goes here with identity rotation
    SeatSocket_FL / SeatSocket_FR  (-+0.37, 0.40, -0.05): cabin floor under the driver's (left) / passenger's
                    seat, behind the steering wheel and the dash; identity rotation (a seat there faces +Z)
    SeatSocket_R    (0, 0.40, -0.70): cabin floor under the centre of the rear bench.  The library FrontSeat
                    (1.09 m) is taller than this cabin (roof lining 1.30-1.32 m): at full size on SeatSocket_FL
                    / FR its headrest pierces the roof; SeatSet scales its seats to fit
    DoorSocket_L / DoorSocket_R  (-+0.875, 0.72, 0.30): outer skin at the front-door centre, local +Z
                    pointing OUT of the car (yaw +-90 deg): where a door-line worker / tool stands
    Wheel_FL / FR / RL / RR  (+-0.78, 0.345, +1.30 / -1.35): hub centres for the CarWheel option piece;
                    the left sockets are turned 180 deg about Y so CarWheel's outer face points out
LOD0 / LOD1 / LOD2 = the modelled body (<= 12 k: smooth sections and rings for clean highlights, rolled arch
lips, rounded openings, modelled lamps) / hand-made proxies baked from it (<= 2 k / <= 300), one renderer each.
"""

import os
import sys
import shutil
import argparse
import time
from math import pi, radians

import numpy as np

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
from simulean_kit import V, Part, NB, finish, finalize_material  # noqa: E402
import warehouse_load_units as LU           # noqa: E402  (shader helpers, Unit, bake / render retries)

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('CarBody')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'CarBody'
GAP = 0.0025

PAINTS = {'White': (0.78, 0.78, 0.76), 'Red': (0.42, 0.012, 0.010), 'Blue': (0.012, 0.055, 0.22),
          'Black': (0.006, 0.006, 0.007), 'Silver': (0.42, 0.43, 0.44), 'Green': (0.018, 0.085, 0.030),
          'Yellow': (0.80, 0.50, 0.015),
          'BodyInWhite': (0.50, 0.51, 0.52), 'Primer': (0.095, 0.10, 0.105)}
# The finish of each texture set ('paint' = clear-coated solid colour, the default).  A set with another finish
# bakes its own metal / smoothness and emission (no lamps lit) instead of sharing White's:
#   metallic  clear coat over metallic flake (silver)
#   raw       body in white: bare galvanised steel, nothing fitted or masked (no trim, lights or glass)
#   ecoat     the primer state: flat grey cathodic dip coat over the whole body, inside and out
FINISHES = {'Silver': 'metallic', 'BodyInWhite': 'raw', 'Primer': 'ecoat'}
BARE = ('raw', 'ecoat')     # the states before trim: nothing fitted yet
AXF, AXR, WR = 1.30, -1.35, 0.345
FITTED = 'CB_Fitted'        # the part fitted after paint: the bare states' albedo cuts its texels out (alpha 0)
MATS = {}
WEIGHTS = {}

# body stations, tail to nose: (y, sill z, belt z, edge z, half width, roof half width, crown).  belt is the
# shoulder line; edge z is the roof edge (a glasshouse station) or equal to belt (a deck: bonnet, tail), whose
# top is then 2 cm above it; crown is how much the middle of the roof / deck stands above its edge.  A two-box
# hatchback: a short low nose and a short tail, both rounded in plan, a bonnet sloping about 10 deg to the nose,
# a windscreen about 39 deg from vertical, a flat crowned roof and a hatch about 25 deg from vertical.
STATIONS = [(-1.880, 0.31, 0.900, 0.900, 0.790, 0.700, 0.010),    # tail face (the end cap)
            (-1.870, 0.29, 0.925, 0.925, 0.835, 0.740, 0.012),
            (-1.850, 0.27, 0.940, 0.940, 0.855, 0.760, 0.014),    # foot of the hatch
            (-1.675, 0.22, 0.920, 1.330, 0.862, 0.680, 0.020),    # roof rear edge, top of the hatch
            (-1.615, 0.21, 0.920, 1.355, 0.862, 0.685, 0.022),
            (-1.535, 0.20, 0.920, 1.362, 0.862, 0.690, 0.024),    # the roof falls a little to the rear
            (-1.000, 0.19, 0.920, 1.370, 0.862, 0.698, 0.025),
            (0.000, 0.19, 0.920, 1.375, 0.862, 0.700, 0.025),
            (0.440, 0.19, 0.920, 1.372, 0.862, 0.700, 0.024),
            (0.520, 0.19, 0.920, 1.352, 0.862, 0.703, 0.022),     # windscreen header: a tight roll into the screen
            (0.840, 0.19, 0.930, 0.930, 0.862, 0.780, 0.018),     # cowl: windscreen base
            (0.880, 0.195, 0.925, 0.925, 0.862, 0.780, 0.018),    # bonnet rear edge
            (1.300, 0.21, 0.860, 0.860, 0.862, 0.780, 0.020),
            (1.680, 0.24, 0.800, 0.800, 0.862, 0.780, 0.020),
            (1.800, 0.27, 0.775, 0.775, 0.858, 0.770, 0.018),
            (1.860, 0.29, 0.760, 0.760, 0.845, 0.750, 0.016),
            (1.885, 0.30, 0.745, 0.745, 0.820, 0.720, 0.014),
            (1.895, 0.31, 0.725, 0.725, 0.780, 0.680, 0.012)]     # nose face (the end cap)
NOSE_Y, TAIL_Y = STATIONS[-1][0], STATIONS[0][0]
# the cabin: the shell hollowed from inside.  Round the windscreen it follows the outer skin closely, so the
# opening's edge is a thin flange (header and A-pillars are one sheet-metal form, not a slab)
CABIN = [(TAIL_Y + 0.065, 0.40, 0.920, 0.920, 0.79, 0.70, 0.010), (TAIL_Y + 0.265, 0.40, 0.900, 1.290, 0.80, 0.62, 0.020),
         (0.420, 0.40, 0.900, 1.320, 0.80, 0.655, 0.020)]
# the seats (sockets only: nothing modelled): the front row on the seat-rail pads, its backrests by the B-pillar and
# 0.25 m of knee room to the dash (rear face y 0.42); lateral offset = the steering column's, so the driver sits behind
# the wheel; the rear bench clear of the front backrests, between the rear wheelhouses.  jis_seats.SEAT_SET_* matches
CABIN_FLOOR = 0.40
SEAT_X, SEAT_Y, BENCH_Y = 0.37, -0.05, -0.70
LAMP_X, LAMP_Z, LAMP_R = 0.60, 0.655, 0.072        # round headlamps in the grille band
# side windows (y, z): front door, rear door.  The rear one is the shorter and its rear edge leans forward with
# the hatch: the glasshouse ends well ahead of the tail and the broad C-pillar behind it is the hatchback's
# signature (with the long wheelbase a longer rear window reads as an estate car)
WINDOWS = [[(-0.09, 0.955), (0.785, 0.955), (0.484, 1.305), (-0.09, 1.305)],
           [(-0.15, 0.955), (-0.98, 0.955), (-0.83, 1.305), (-0.15, 1.305)]]
# the frame around them, set 6 mm into the glasshouse side
RECESS = [[(-0.076, 0.94), (0.814, 0.94), (0.491, 1.316), (-0.076, 1.316)],
          [(-0.136, 0.94), (-1.003, 0.94), (-0.842, 1.316), (-0.136, 1.316)]]
BPILLAR_Y, REAR_DOOR_Y = -0.12, -1.05              # shut lines: front / rear door, rear door / quarter panel
# windscreen and rear-window openings: (y, z) of the foot and the head of the opening on the panel, half widths
SCREEN = ((0.812, 0.992), (0.566, 1.318), 0.675, 0.60)        # the A-pillars keep one width, foot to head
REAR_SCREEN = ((TAIL_Y + 0.0607, 1.04), (TAIL_Y + 0.1724, 1.28), 0.54, 0.50)


def chaikin(pts):
    """One corner-cutting pass (ends kept): every corner becomes a short arc, straight runs stay straight."""
    out = [pts[0]]
    for a, b in zip(pts, pts[1:]):
        out += [(0.75 * a[0] + 0.25 * b[0], 0.75 * a[1] + 0.25 * b[1]),
                (0.25 * a[0] + 0.75 * b[0], 0.25 * a[1] + 0.75 * b[1])]
    return out + [pts[-1]]


def outline(zb, belt, te, w, wr, crown=0.02, mode='full'):
    """The right-hand half (x, z) of one body ring, sill to roof centre.  The side bellies out slightly to a shoulder line 5 cm under the belt, rolls over a rounded
    shoulder into a glasshouse leaning in to the roof (tumblehome), a generous roof-edge radius and a crowned roof;
    a deck station (te == belt) rolls the shoulder into a crowned bonnet / tail deck instead, and a station in
    between blends the two (the windscreen and the hatch).  The full ring is a control polygon smoothed by one
    corner-cutting pass, so every transition is a radius and the shoulder line stays crisp without a hard edge.
    mode 'mid' / 'low': the LOD1 / LOD2 outlines."""
    h = max(te - belt, 0.0)
    f = min(1.0, h / 0.25)
    lerp = lambda a, b: (a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f)     # noqa: E731
    zs = belt - 0.05
    deck = [(w - 0.045, belt + 0.012), (w - 0.055, belt + 0.016), (w - 0.068, belt + 0.019),
            (w - 0.085, belt + 0.021), (w - 0.11, belt + 0.023)]
    glass = [(w - 0.045, belt + 0.012), ((w - 0.045 + wr) / 2 + 0.003, (belt + 0.012 + te - 0.055) / 2),
             (wr, te - 0.055), (wr - 0.016, te - 0.016), (wr - 0.055, te)]
    xt, zt = lerp(deck[-1], glass[-1])
    if mode == 'full':
        right = [(w - 0.07, zb), (w - 0.03, zb + 0.006), (w - 0.008, zb + 0.04)]
        for t in (0.3, 0.6, 0.85):
            right.append((w - 0.022 * (1 - t) ** 2, zb + 0.04 + t * (zs - zb - 0.04)))
        right += [(w + 0.002, zs), (w - 0.003, zs + 0.022), (w - 0.016, belt - 0.004), (w - 0.032, belt + 0.006)]
        right += [lerp(d, g) for d, g in zip(deck, glass)]
        right += [(xt * 0.6, zt + crown * 0.64), (xt * 0.22, zt + crown * 0.95)]
        right = chaikin(right)
    elif mode == 'mid':
        right = [(w - 0.05, zb), (w - 0.008, zb + 0.04), (w - 0.004, (zb + zs) / 2), (w, zs), (w - 0.03, belt + 0.004),
                 lerp(deck[0], glass[0]), lerp(deck[2], glass[2]), (xt, zt), (xt * 0.5, zt + crown * 0.75)]
    else:
        right = [(w - 0.04, zb), (w, zb + 0.06), (w, zs), lerp(deck[0], glass[2]), (xt * 0.4, zt + crown * 0.84)]
    return right


def section(y, zb, belt, te, w, wr, crown=0.02, mode='full'):
    """One body ring at station y (see outline)."""
    right = outline(zb, belt, te, w, wr, crown, mode)
    left = [(-x, z) for x, z in reversed(right)]
    return [V((x, y, z)) for x, z in right + left]


def smooth_stations(keys, roll=0.0):
    """Resample key stations along the car with monotone cubic (Fritsch-Carlson) curves through every parameter:
    the profile, plan and roof lines flow without kinks or overshoot, with more rings where they change.
    roll: add a ring that far beyond each end, slightly inset, so the end faces meet the body in a radius."""
    ys = np.array([k[0] for k in keys])
    vals = np.array([k[1:] for k in keys])
    d = np.diff(vals, axis=0) / np.diff(ys)[:, None]
    m = np.zeros_like(vals)
    m[0], m[-1] = d[0], d[-1]
    for i in range(1, len(keys) - 1):
        a, b = d[i - 1], d[i]
        hm = np.where(a * b > 0, 2 * a * b / np.where(a + b == 0, 1, a + b), 0.0)
        m[i] = hm
    out = []
    for i in range(len(keys) - 1):
        dy = ys[i + 1] - ys[i]
        n = 1 if np.abs(vals[i + 1] - vals[i]).max() < 0.01 else min(5, int(np.ceil(dy / 0.10)))
        for j in range(n):
            t = j / n
            h00, h10, h01, h11 = 2 * t ** 3 - 3 * t ** 2 + 1, t ** 3 - 2 * t ** 2 + t, -2 * t ** 3 + 3 * t ** 2, t ** 3 - t ** 2
            v = h00 * vals[i] + h10 * dy * m[i] + h01 * vals[i + 1] + h11 * dy * m[i + 1]
            out.append((ys[i] + t * dy, *v))
    out.append(tuple(keys[-1]))
    if roll:
        def inset(k, dy):
            y, zb, belt, te, w, wr, cr = k
            return (y + dy, zb + 0.015, belt - 0.012, te - 0.012, w - 0.018, wr - 0.015, cr * 0.8)
        out = [inset(out[0], -roll)] + out + [inset(out[-1], roll)]
    return out


def glass_x(z):
    """The glasshouse side (x) at height z, between its base at the belt and the roof edge."""
    w, wr, belt, te = 0.862, 0.700, 0.920, 1.375
    z0, z1 = belt + 0.012, te - 0.055
    return (w - 0.045) + (wr - (w - 0.045)) * (z - z0) / (z1 - z0)


_RINGS = []


def body_x(y, z):
    """Half width of the body skin at (y, z) on the side below the belt: what a part laid on the wing follows."""
    if not _RINGS:
        _RINGS.extend(smooth_stations(STATIONS))
    i = next((j for j in range(len(_RINGS) - 1) if _RINGS[j + 1][0] >= y), len(_RINGS) - 2)
    a, b = _RINGS[i], _RINGS[i + 1]
    t = min(1.0, max(0.0, (y - a[0]) / (b[0] - a[0])))
    pts = outline(*[a[j] + (b[j] - a[j]) * t for j in range(1, 7)])
    for (x0, z0), (x1, z1) in zip(pts, pts[1:]):
        if z1 > z0 and z0 <= z <= z1:
            return x0 + (x1 - x0) * (z - z0) / (z1 - z0)
    return pts[0][0]


def cabin_stations():
    """The cabin cutter's sections: CABIN, then the outer rings of the windscreen set in by the sheet thickness."""
    out = list(CABIN)
    rings = [k for k in smooth_stations(STATIONS) if 0.50 < k[0] < 0.80]
    cowl = next(k for k in STATIONS if k[0] == 0.840)
    for y, zb, belt, te, w, wr, cr in rings + [(0.82,) + tuple(cowl[1:])]:
        out.append((y, 0.40 + 0.02 * (y - 0.5) / 0.32, 0.90, max(te - 0.034, 0.90), 0.80 - 0.02 * (y - 0.5) / 0.32,
                    wr - 0.045, cr * 0.8))
    return out


def screen_frame(spec):
    """An inclined opening's frame: its foot (a point), the unit vectors up the panel and out of the car, and
    the length foot to head."""
    (yb, zb), (yt, zt), _, _ = spec
    d = V((0, yt - yb, zt - zb))
    length = d.length
    d.normalize()
    n = V((0, d.z, -d.y))
    if n.y * yb < 0:
        n = -n
    return V((0, yb, zb)), d, n, length


def plane_prism(p, spec, k0, k1, radius=0.0):
    """A cutter through an inclined opening (SCREEN / REAR_SCREEN): its outline, corners rounded to `radius`,
    pushed from k0 to k1 along the panel normal (out of the car)."""
    b, d, n, length = screen_frame(spec)
    wb, wt = spec[2], spec[3]
    poly = [(-wb, 0.0), (wb, 0.0), (wt, length), (-wt, length)]
    if radius:
        poly = K.fillet_closed(poly, radius, 3)
    p.loft([[b + V((x, 0, 0)) + d * u + n * k for x, u in poly] for k in (k0, k1)], 'Cut')


def bumper(p, y0, r):
    """A moulded wrap-around bumper: a rounded bar section swept across the nose / tail face (y0) and round its
    corners (radius r) back along the sides, its ends tapering to soft rounded tips short of the wheel arches."""
    s = 1.0 if y0 > 0 else -1.0
    prof = [(-0.03, 0.358), (0.012, 0.356), (0.026, 0.362), (0.034, 0.375), (0.038, 0.395), (0.038, 0.425),
            (0.034, 0.445), (0.026, 0.458), (0.012, 0.464), (-0.03, 0.462)]
    cx, cy = 0.865 - r, s * (abs(y0) + 0.005 - r)
    path = []
    for i in range(9):
        a = radians(90 * i / 8)
        path.append((cx + r * np.cos(a), cy + s * r * np.sin(a), np.cos(a), s * np.sin(a), 1.0))
    end = path[0]
    tips = [(end[0], end[1] - s * dl, 1.0, 0.0, k) for dl, k in ((0.012, 0.78), (0.020, 0.45))]
    side = list(reversed(tips)) + path
    path = [(-px, py, -nx, ny, k) for px, py, nx, ny, k in side] + list(reversed(side))
    rings = []
    for px, py, nx, ny, k in path:
        ring = []
        for dn, z in prof:
            dn, z = 0.004 + (dn - 0.004) * k, 0.41 + (z - 0.41) * k
            ring.append(V((px + nx * dn, py + ny * dn, z)))
        rings.append(ring)
    p.loft(rings, 'Black')


def head_lamp(p, side):
    """A round headlamp unit seated in the grille band: a domed lens over its reflector, in a bright bezel that
    stands proud of the nose face round a recessed hole."""
    y0 = NOSE_Y + 0.006
    prof = [(y0 + 0.006, 0.004), (y0 + 0.004, 0.035), (y0 - 0.002, 0.062), (y0 - 0.007, 0.069),
            (y0 - 0.004, 0.071), (y0 + 0.005, 0.078), (y0 + 0.002, 0.088), (y0 - 0.016, 0.089)]
    p.lathe(prof, 16, 'Paint', center=(side * LAMP_X, 0, LAMP_Z), axis='Y')


TAIL_LAMP_Z = (0.640, 0.805)


def tail_lamp(p, side):
    """A tail-lamp cluster seated in the pocket of the tail corner: it stands proud of the tail face and wraps
    round the corner."""
    t = TAIL_Y
    pts = [(0.655, t - 0.006), (0.72, t - 0.006), (0.772, t - 0.005), (0.80, t + 0.002), (0.83, t + 0.011),
           (0.849, t + 0.024), (0.857, t + 0.039)]
    z0, z1 = TAIL_LAMP_Z
    prof = [(-0.032, z0), (0.004, z0), (0.009, z0 + 0.005), (0.011, z0 + 0.02), (0.011, z1 - 0.02),
            (0.009, z1 - 0.005), (0.004, z1), (-0.032, z1)]
    rings = []
    for i, (px, py) in enumerate(pts):
        a, b = pts[max(i - 1, 0)], pts[min(i + 1, len(pts) - 1)]
        tg = V((b[0] - a[0], b[1] - a[1], 0)).normalized()
        n = V((tg.y, -tg.x, 0))
        rings.append([V((side * (px + n.x * dn), py + n.y * dn, z)) for dn, z in prof])
    p.loft(rings, 'Paint')


def arch_lip(p, ya, side):
    """The rolled lip of a wheel arch: one section -- a flange turned in at the opening, a rounded bead and an
    ogee back into the skin -- swept round the arch at a constant offset from the wing, whatever the wing does
    there (belly, shoulder, the sill turning under), so the roll is even all the way.  It sinks smoothly into
    the skin towards the sill and, earlier, towards the bumper end."""
    fwd = 1.0 if ya > 0 else -1.0                      # the way to the bumper
    prof = [(0.396, -0.030), (0.396, 0.011), (0.3995, 0.017), (0.406, 0.0205), (0.415, 0.0205), (0.425, 0.017),
            (0.436, 0.0105), (0.448, 0.004), (0.461, -0.004)]
    to_sill, to_bumper, n = 110.0, 92.0, 24
    rings = []
    for i in range(n + 1):
        a = -to_sill + (to_sill + to_bumper) * i / n
        k = min(1.0, max(0.0, ((to_bumper - a) if a > 0 else (to_sill + a)) / 38.0))
        k = k * k * (3 - 2 * k)
        ar = radians(a) * fwd
        ring = []
        for r, off in prof:
            y, z = ya + r * np.sin(ar), 0.36 + r * np.cos(ar)
            if off > 0:
                off = off * k - (1 - k) * 0.004
            ring.append(V((side * (body_x(y, z) + off), y, z)))
        rings.append(ring)
    p.loft(rings, 'Paint')


# =============================================================================
# materials
# =============================================================================

def opening_mask(nb, pos, spec, grow, radius):
    """1 on whatever lies within `grow` of an inclined opening's outline (SCREEN / REAR_SCREEN, corners rounded
    to `radius`) and close to its panel: the rubber seal on the skin round it, and the walls of the opening."""
    x, y, z = pos
    b, d, n, length = screen_frame(spec)
    wb, wt = spec[2], spec[3]
    dy, dz = nb.m('SUBTRACT', y, b.y), nb.m('SUBTRACT', z, b.z)
    u = nb.m('ADD', nb.m('MULTIPLY', dy, d.y), nb.m('MULTIPLY', dz, d.z))
    dn = nb.m('ADD', nb.m('MULTIPLY', dy, n.y), nb.m('MULTIPLY', dz, n.z))
    half = nb.m('ADD', wb, nb.m('MULTIPLY', u, (wt - wb) / length))
    qx = nb.m('ADD', nb.m('SUBTRACT', nb.m('ABSOLUTE', x), half), radius)
    qu = nb.m('ADD', nb.m('SUBTRACT', nb.m('ABSOLUTE', nb.m('SUBTRACT', u, length / 2)), length / 2), radius)
    sd = nb.m('ADD', nb.vm('LENGTH', nb.vec(nb.m('MAXIMUM', qx, 0.0), nb.m('MAXIMUM', qu, 0.0), 0.0)),
              nb.m('MINIMUM', nb.m('MAXIMUM', qx, qu), 0.0))
    return LU.mul(nb, nb.mr(sd, radius + grow + 0.0015, radius + grow), nb.mr(dn, -0.075, -0.065),
                  nb.mr(dn, 0.075, 0.065))


def body_paint(name, color, finish='paint'):
    """Clear-coated paint with every non-paint zone of the shell as a mask: tinted windscreen and
    rear window, black cladding / bumper lowers / B-pillar / window surrounds, panel gaps, lights,
    grille, door handles; the cabin inside is painted body colour, its floor dark sealer.
    finish (FINISHES): 'metallic' adds flake and metalness to the painted zones; 'raw' (body in white) and
    'ecoat' (primer) keep only the panel gaps, door-handle pressings and cavities: the whole shell is one
    surface, bare steel or grey dip coat."""
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    nx, ny, nz = nb.xyz(nb.geo.outputs['Normal'])
    ax = nb.m('ABSOLUTE', x)
    band, rect, mul = LU.band, LU.rect, LU.mul
    tone = nb.mr(nb.noise(1.5, 3), 0.3, 0.7, 0.97, 1.02)
    col = nb.multc(color, nb.vec(tone, tone, tone))
    rough = 0.12
    metal = 0.0
    black = (0.012, 0.012, 0.013)
    outer = nb.mr(ax, 0.66, 0.70)                                    # the outer side skin
    clad = mul(nb, outer, nb.mr(z, 0.235, 0.22))                      # dark sill seam
    arch = None
    for ya in (AXF, AXR):
        d = nb.vm('LENGTH', nb.vec(nb.m('SUBTRACT', y, ya), nb.m('SUBTRACT', z, 0.36), 0.0))
        a = mul(nb, nb.mr(d, 0.406, 0.402), nb.mr(ax, 0.54, 0.58))  # arch walls and the inside of the lip
        arch = a if arch is None else nb.m('MAXIMUM', arch, a)
    # window frames: a black B-pillar and a rubber seal along the foot of the openings
    bpil = mul(nb, nb.mr(z, 0.915, 0.93), nb.mr(z, 1.325, 1.315), band(nb, y, BPILLAR_Y, 0.044, 0.003), outer)
    seal = mul(nb, outer, band(nb, z, 0.946, 0.009, 0.002), nb.mr(y, 0.81, 0.79),
               nb.mr(y, RECESS[1][1][0] - 0.02, RECESS[1][1][0]))
    # the cabin air extractor on the C-pillar: a small black louvred grille
    vent = mul(nb, outer, band(nb, y, -1.37, 0.07, 0.002), band(nb, z, 1.115, 0.03, 0.002))
    louvre = mul(nb, vent, nb.mr(nb.m('ABSOLUTE', nb.m('SUBTRACT', nb.m('FRACT', nb.m('DIVIDE', z, 0.015)), 0.5)), 0.2, 0.3))
    trim = nb.m('MAXIMUM', nb.m('MAXIMUM', clad, arch), nb.m('MAXIMUM', nb.m('MAXIMUM', bpil, seal), vent))
    # the rubber seals of the windscreen and the rear window (the glass is not fitted): a black band on the skin
    # round each opening and over its walls, so the header, the pillars and the frame read as one form
    glass = nb.m('MAXIMUM', opening_mask(nb, (x, y, z), SCREEN, 0.016, 0.05),
                 opening_mask(nb, (x, y, z), REAR_SCREEN, 0.014, 0.04))
    # nose: the recessed black grille band (its slats are modelled), round headlamp units (a domed lens with
    # fresnel rings in a bright bezel) at its ends; amber indicator lenses with a black surround in the bumper
    nose = nb.mr(y, NOSE_Y - 0.004, NOSE_Y + 0.001)
    lamp = nb.vm('LENGTH', nb.vec(nb.m('SUBTRACT', ax, LAMP_X), nb.m('SUBTRACT', z, LAMP_Z), 0.0))
    front = nb.mr(y, NOSE_Y - 0.02, NOSE_Y - 0.015)
    head = mul(nb, front, nb.mr(lamp, LAMP_R - 0.001, LAMP_R - 0.003))
    bezel = mul(nb, front, nb.mr(lamp, LAMP_R - 0.003, LAMP_R - 0.001), nb.mr(lamp, LAMP_R + 0.02, LAMP_R + 0.018))
    grille = mul(nb, front, band(nb, z, LAMP_Z, 0.08, 0.002), nb.mr(ax, 0.765, 0.755))
    slats = nb.mr(nb.m('ABSOLUTE', nb.m('SUBTRACT', nb.m('FRACT', nb.m('DIVIDE', lamp, 0.011)), 0.5)), 0.32, 0.18)
    fresnel = mul(nb, head, slats)
    lens_in = mul(nb, band(nb, z, 0.385, 0.011, 0.001), band(nb, ax, 0.66, 0.056, 0.001))
    indbox = mul(nb, nb.mr(y, NOSE_Y + 0.031, NOSE_Y + 0.033), band(nb, z, 0.385, 0.016, 0.001),
                 band(nb, ax, 0.66, 0.062, 0.001))
    ind = mul(nb, indbox, lens_in)
    reflbox = mul(nb, nb.mr(y, TAIL_Y - 0.033, TAIL_Y - 0.035), band(nb, z, 0.385, 0.016, 0.001),
                  band(nb, ax, 0.66, 0.062, 0.001))
    refl = mul(nb, reflbox, lens_in)
    # tail: lamp clusters proud of the tail face and wrapping round its corners, a black surround and the lens
    # in sections -- amber indicator on top, red tail / stop, then white reverse (inboard) and a red reflector
    rear = nb.mr(y, TAIL_Y + 0.004, TAIL_Y - 0.001)
    cluster = mul(nb, nb.mr(y, TAIL_Y + 0.047, TAIL_Y + 0.041), nb.mr(ax, 0.645, 0.651), band(nb, z, 0.7225, 0.084, 0.001))
    lens = mul(nb, cluster, nb.mr(y, TAIL_Y + 0.037, TAIL_Y + 0.031), nb.mr(ax, 0.664, 0.670),
               band(nb, z, 0.7225, 0.075, 0.001))
    split = nb.m('MAXIMUM', nb.m('MAXIMUM', band(nb, z, 0.762, 0.0018, 0.0006), band(nb, z, 0.694, 0.0018, 0.0006)),
                 mul(nb, band(nb, ax, 0.735, 0.0018, 0.0006), nb.mr(z, 0.696, 0.692)))
    lens = mul(nb, lens, nb.m('SUBTRACT', 1.0, split))
    amber = mul(nb, lens, nb.mr(z, 0.761, 0.763))
    lower = mul(nb, lens, nb.mr(z, 0.695, 0.693))
    white = mul(nb, lower, nb.mr(ax, 0.736, 0.734))
    tail = lens
    # hatch: a chrome finisher strip on the step under the glass, a black handle / lock above the plate, and the
    # blank number plate in its pressed recess: a light-grey face inside a thin dark border (it has to read on
    # white paint as well as on black), the recess round it lined black
    finisher = mul(nb, rear, band(nb, z, 0.912, 0.005, 0.001), nb.mr(ax, 0.60, 0.595))
    hhandle = mul(nb, rear, band(nb, z, 0.80, 0.011, 0.001), nb.mr(ax, 0.065, 0.06))
    floor_y = band(nb, y, TAIL_Y + 0.004, 0.0012, 0.0004)
    plate = mul(nb, floor_y, nb.mr(ax, 0.2400, 0.2385), band(nb, z, 0.72, 0.0475, 0.001))
    plate_rim = nb.m('SUBTRACT', mul(nb, plate, nb.mr(ax, 0.2365, 0.2355), band(nb, z, 0.72, 0.044, 0.0006)),
                     mul(nb, plate, nb.mr(ax, 0.2335, 0.2325), band(nb, z, 0.72, 0.041, 0.0006)))
    plate_frame = mul(nb, band(nb, y, TAIL_Y + 0.0015, 0.0040, 0.0004), nb.mr(ax, 0.262, 0.258), band(nb, z, 0.72, 0.066, 0.001))
    # panel gaps: door shut lines, the bonnet and the hatch all round, the fuel filler flap, a rain gutter
    gl = lambda v, c: band(nb, v, c, 0.0015, 0.0012)                 # noqa: E731
    gap_y = nb.m('MAXIMUM', nb.m('MAXIMUM', gl(y, 0.83), gl(y, BPILLAR_Y)), gl(y, REAR_DOOR_Y))
    gaps = mul(nb, gap_y, outer, nb.mr(z, 0.29, 0.31), nb.mr(z, 0.925, 0.91))
    gaps = nb.m('MAXIMUM', gaps, mul(nb, outer, gl(z, 0.30), nb.mr(y, 0.83, 0.81), nb.mr(y, -0.92, -0.90)))
    up = nb.mr(nz, 0.5, 0.8)
    fwd = nb.mr(ny, 0.3, 0.5)
    back = nb.mr(ny, -0.3, -0.5)
    hood = mul(nb, up, gl(y, 0.872), nb.mr(ax, 0.80, 0.79))
    hood = nb.m('MAXIMUM', hood, mul(nb, up, gl(ax, 0.79), nb.mr(y, 0.875, 0.885), nb.mr(z, 0.70, 0.72)))
    hood = nb.m('MAXIMUM', hood, mul(nb, fwd, gl(z, 0.738), nb.mr(y, NOSE_Y - 0.055, NOSE_Y - 0.035), nb.mr(ax, 0.80, 0.79)))
    hatch = mul(nb, back, gl(ax, 0.645), nb.mr(z, 0.615, 0.625), nb.mr(y, TAIL_Y + 0.265, TAIL_Y + 0.245))
    hatch = nb.m('MAXIMUM', hatch, mul(nb, back, gl(z, 0.62), nb.mr(ax, 0.65, 0.64)))
    hatch = nb.m('MAXIMUM', hatch, mul(nb, up, gl(y, TAIL_Y + 0.25), nb.mr(ax, 0.65, 0.64)))
    flap = mul(nb, outer, nb.mr(x, 0.5, 0.6),
               gl(nb.vm('LENGTH', nb.vec(nb.m('SUBTRACT', y, -1.58), nb.m('SUBTRACT', z, 0.83), 0.0)), 0.055))
    gutter = mul(nb, outer, gl(z, 1.362), nb.mr(y, 0.47, 0.45), nb.mr(y, TAIL_Y + 0.285, TAIL_Y + 0.305))
    gaps = nb.m('MAXIMUM', nb.m('MAXIMUM', gaps, nb.m('MAXIMUM', hood, hatch)), nb.m('MAXIMUM', flap, gutter))
    handles = None
    for yh in (BPILLAR_Y + 0.105, REAR_DOOR_Y + 0.105):
        hd = mul(nb, outer, band(nb, y, yh, 0.05, 0.003), band(nb, z, 0.83, 0.011, 0.003))
        handles = hd if handles is None else nb.m('MAXIMUM', handles, hd)
    # inside of the cabin (faces whose normal points inwards) and its floor
    inside = nb.mr(nb.m('ADD', nb.m('MULTIPLY', nx, x), nb.m('MULTIPLY', ny, nb.m('SUBTRACT', y, -0.6))), -0.05, -0.15)
    floor = mul(nb, nb.mr(nz, 0.7, 0.9), nb.mr(z, 0.45, 0.42), nb.mr(ax, 0.78, 0.76))
    if finish in ('raw', 'ecoat'):
        # the apertures the fitted parts leave: the headlamp holes and the grille opening in the nose, the lamp
        # pockets in the tail corners, the bumper bracket slots
        hole = mul(nb, fwd, nb.mr(y, NOSE_Y - 0.008, NOSE_Y - 0.012), nb.mr(y, NOSE_Y - 0.06, NOSE_Y - 0.04),
                   band(nb, z, LAMP_Z, 0.08, 0.002), nb.mr(ax, 0.765, 0.755))
        pocket = mul(nb, back, nb.mr(y, TAIL_Y + 0.010, TAIL_Y + 0.014), nb.mr(y, TAIL_Y + 0.035, TAIL_Y + 0.025),
                     nb.mr(ax, 0.655, 0.665), band(nb, z, sum(TAIL_LAMP_Z) / 2, 0.08, 0.002))
        slot = mul(nb, nb.m('MAXIMUM', mul(nb, fwd, nb.mr(y, NOSE_Y - 0.03, NOSE_Y - 0.02)),
                            mul(nb, back, nb.mr(y, TAIL_Y + 0.03, TAIL_Y + 0.02))),
                   band(nb, z, 0.41, 0.013, 0.001), band(nb, ax, 0.50, 0.03, 0.001))
        holes = nb.m('MAXIMUM', nb.m('MAXIMUM', hole, pocket), slot)
        return bare_shell(nb, color, finish, gaps, handles, inside, holes)
    col = nb.mixc(nb.m('MULTIPLY', inside, 0.25), col, nb.multc(col, (0.8, 0.8, 0.8)))
    col = nb.mixc(floor, col, (0.035, 0.036, 0.04))
    col = nb.mixc(trim, col, black)
    col = nb.mixc(glass, col, (0.010, 0.012, 0.015))
    col = nb.mixc(grille, col, (0.006, 0.006, 0.007))
    col = nb.mixc(bezel, col, (0.62, 0.62, 0.63))                      # bright chrome lamp bezels
    lensc = nb.mixc(nb.mr(lamp, 0.015, 0.06), (0.92, 0.93, 0.95), (0.66, 0.68, 0.71))
    col = nb.mixc(head, col, nb.mixc(fresnel, lensc, nb.multc(lensc, (0.8, 0.8, 0.82))))
    col = nb.mixc(nb.m('MAXIMUM', indbox, reflbox), col, black)
    col = nb.mixc(ind, col, (0.75, 0.30, 0.02))
    col = nb.mixc(refl, col, (0.30, 0.01, 0.008))
    col = nb.mixc(cluster, col, black)
    col = nb.mixc(tail, col, (0.38, 0.012, 0.008))
    col = nb.mixc(amber, col, (0.72, 0.27, 0.01))
    col = nb.mixc(white, col, (0.78, 0.78, 0.76))
    col = nb.mixc(mul(nb, lower, nb.m('SUBTRACT', 1.0, white)), col, (0.22, 0.006, 0.006))
    col = nb.mixc(finisher, col, (0.60, 0.60, 0.61))
    col = nb.mixc(hhandle, col, black)
    col = nb.mixc(plate_frame, col, (0.012, 0.012, 0.013))
    ptone = nb.mr(nb.noise(40, 3, 0.6), 0.3, 0.7, 0.95, 1.03)
    col = nb.mixc(plate, col, nb.multc((0.56, 0.57, 0.56), nb.vec(ptone, ptone, ptone)))
    col = nb.mixc(plate_rim, col, (0.02, 0.02, 0.022))
    col = nb.mixc(handles, col, nb.multc(color, (0.9, 0.9, 0.9)))
    col = nb.mixc(nb.m('MULTIPLY', gaps, 0.95), col, (0.004, 0.004, 0.004))
    col = nb.mixc(nb.m('MULTIPLY', nb.cavity(0.06), 0.35), col, (0.02, 0.02, 0.02))
    rough = nb.mixf(trim, 0.12, 0.6)
    rough = nb.mixf(floor, rough, 0.8)
    rough = nb.mixf(glass, rough, 0.04)
    lenses = nb.m('MAXIMUM', nb.m('MAXIMUM', head, tail), nb.m('MAXIMUM', ind, refl))
    rough = nb.mixf(nb.m('MAXIMUM', grille, plate_frame), rough, 0.55)
    rough = nb.mixf(lenses, rough, 0.06)
    rough = nb.mixf(nb.m('MAXIMUM', bezel, finisher), rough, 0.08)
    emit = nb.mixc(head, (0, 0, 0), (0.45, 0.46, 0.48))
    emit = nb.mixc(mul(nb, tail, nb.m('SUBTRACT', 1.0, nb.m('MAXIMUM', amber, lower))), emit, (0.20, 0.004, 0.002))
    h = nb.m('SUBTRACT', nb.m('MULTIPLY', nb.noise(300, 3, 0.5), 0.05), nb.m('MULTIPLY', gaps, 1.0))
    h = nb.m('ADD', h, nb.m('MULTIPLY', nb.m('MULTIPLY', trim, nb.noise(400, 2)), 0.2))
    h = nb.m('ADD', h, nb.m('MULTIPLY', louvre, 0.8))
    h = nb.m('SUBTRACT', h, nb.m('MULTIPLY', fresnel, 0.3))
    h = nb.m('ADD', h, nb.m('MULTIPLY', handles, 0.6))
    h = nb.m('ADD', h, nb.m('MULTIPLY', plate_rim, 0.4))               # the plate's embossed border
    nrm = nb.bump(h, 0.5, 0.0015)
    if finish == 'metallic':
        # flake: a fine sparkle in the colour, metalness and a slightly softer clear coat on the painted zones only
        bare = nb.m('MAXIMUM', nb.m('MAXIMUM', nb.m('MAXIMUM', trim, glass), nb.m('MAXIMUM', grille, bezel)),
                    nb.m('MAXIMUM', nb.m('MAXIMUM', head, tail), nb.m('MAXIMUM', floor, gaps)))
        bare = nb.m('MAXIMUM', bare, nb.m('MAXIMUM', plate, plate_frame))
        flake = nb.mr(nb.noise(900, 1, 0.5), 0.3, 0.7, 0.93, 1.07)
        col = nb.mixc(bare, nb.multc(col, nb.vec(flake, flake, flake)), col)
        metal = nb.mixf(bare, 0.65, 0.0)
        rough = nb.mixf(bare, 0.22, rough)
    return finalize_material(nb, col, rough, metal, nrm, emit=emit)


def bare_shell(nb, color, finish, gaps, handles, inside, holes):
    """The shell before trim: one surface inside and out, the panel gaps, the handle pressings and cavities.
    raw: galvanised sheet (zinc spangle, handling smudges, metal 1); ecoat: flat grey dip coat (orange peel,
    a faint drip mottling, metal 0).  No lamps, glass or cladding: those are fitted after paint, and `holes`
    (the apertures they leave) are dark openings into the body."""
    if finish == 'raw':
        spangle = nb.noise(70, 2, 0.5)
        col = nb.mixc(nb.mr(spangle, 0.35, 0.65), nb.multc(color, (0.86, 0.86, 0.86)), nb.multc(color, (1.08, 1.08, 1.08)))
        smudge = nb.mr(nb.noise(2.5, 5, 0.6), 0.58, 0.85, 0.0, 0.22)
        col = nb.mixc(smudge, col, nb.multc(color, (0.70, 0.69, 0.66)))
        rough = nb.m('ADD', 0.32, nb.mr(spangle, 0.3, 0.7, -0.07, 0.07))
        rough = nb.m('ADD', rough, nb.m('MULTIPLY', smudge, 0.25))
        metal = 1.0
        h = nb.m('MULTIPLY', nb.noise(250, 2, 0.5), 0.02)
    else:
        tone = nb.mr(nb.noise(1.2, 4, 0.6), 0.3, 0.7, 0.94, 1.05)
        col = nb.multc(color, nb.vec(tone, tone, tone))
        rough = nb.mr(nb.noise(6, 3), 0.3, 0.7, 0.50, 0.62)
        metal = 0.0
        h = nb.m('MULTIPLY', nb.noise(260, 3, 0.55), 0.09)
    col = nb.mixc(nb.m('MULTIPLY', inside, 0.25), col, nb.multc(col, (0.85, 0.85, 0.85)))
    col = nb.mixc(nb.m('MULTIPLY', handles, 0.35), col, nb.multc(col, (0.6, 0.6, 0.6)))
    col = nb.mixc(nb.m('MULTIPLY', gaps, 0.95), col, (0.006, 0.006, 0.006))
    col = nb.mixc(nb.m('MULTIPLY', nb.cavity(0.06), 0.35), col, (0.02, 0.02, 0.02))
    col = nb.mixc(nb.m('MULTIPLY', holes, 0.93), col, (0.008, 0.008, 0.009))
    rough = nb.mixf(nb.m('MAXIMUM', gaps, holes), rough, 0.8)
    if finish == 'raw':
        metal = nb.mixf(holes, 1.0, 0.0)
    h = nb.m('SUBTRACT', h, gaps)
    h = nb.m('ADD', h, nb.m('MULTIPLY', handles, 0.6))
    return finalize_material(nb, col, rough, metal, nb.bump(h, 0.5, 0.0015))


def parts_material(name, finish):
    """The fitted parts (dashboard, seat rails, wheelhouse tubs) in a bare state: they are part of the
    welded shell's set of surfaces there, so they take its finish."""
    if finish == 'raw':
        return M.galvanised(name, rough=0.36)
    return M.plastic(name, color=PAINTS['Primer'], rough=0.58, grain=0.05)


def steel_wheel(name):
    """A painted pressed-steel wheel (axle = local X, outer face +X): silver paint, a ring of ventilation slots
    round the dished centre, a little brake dust in the well."""
    mat = M._new(name)
    nb = NB(mat)
    x, y, z = nb.xyz(nb.obj)
    rr = nb.vm('LENGTH', nb.vec(y, z, 0.0))
    theta = nb.m('ARCTAN2', z, y)
    cell = nb.m('ABSOLUTE', nb.m('SUBTRACT', nb.m('FRACT', nb.m('MULTIPLY', theta, 12 / (2 * pi))), 0.5))
    arc = nb.m('MULTIPLY', nb.m('MULTIPLY', cell, 2 * pi / 12), rr)          # distance along the slot circle
    slot = LU.mul(nb, nb.mr(arc, 0.019, 0.017), LU.band(nb, rr, 0.142, 0.009, 0.0015), nb.mr(x, 0.0, 0.01))
    col = nb.mixc(nb.mr(nb.noise(30, 3), 0.3, 0.7, 0.0, 0.25), (0.50, 0.51, 0.52), (0.42, 0.43, 0.44))
    col = nb.mixc(nb.m('MULTIPLY', nb.cavity(0.05), 0.5), col, (0.05, 0.045, 0.04))
    col = nb.mixc(slot, col, (0.006, 0.006, 0.007))
    rough = nb.mixf(slot, 0.34, 0.8)
    metal = nb.mixf(slot, 0.55, 0.0)
    return finalize_material(nb, col, rough, metal, nb.bump(nb.m('MULTIPLY', slot, -1.0), 0.6, 0.002))


def mask_material(name, value):
    """A flat emitter: what the bake of a mask (which texels belong to the fitted parts) reads."""
    mat = M._new(name)
    return finalize_material(NB(mat), (0, 0, 0), 1.0, 0.0, emit=(value, value, value))


def build_materials():
    MATS.clear()
    MATS.update({
        'Paint': body_paint('Paint', PAINTS['White']),
        'Black': M.plastic('Black', color=(0.014, 0.014, 0.015), rough=0.5),
        'Dash': M.plastic('Dash', color=(0.025, 0.025, 0.027), rough=0.6, grain=0.12),
        'Tyre': M.tire('Tyre', WR - 0.003, lugs=64, chevron=3.0),
        'Rim': steel_wheel('Rim'),
        'Chrome': M.chrome('Chrome'),
        'Disc': M.dark_steel('Disc', color=(0.30, 0.30, 0.30), rough=0.45, metal=0.9),
        'Proxy': M.plastic('Proxy'),
        'ProxyFit': M.plastic('ProxyFit'),
        'MaskFit': mask_material('MaskFit', 1.0),
        'MaskBody': mask_material('MaskBody', 0.0),
    })


def mk(name, fn, bevel=0.004, seg=1, weight=1.0, cutters=None, sharp=35, weighted=True):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    if cutters:
        cs = []
        for c in cutters:
            # a cutter's faces become the walls of its hole; (fn, material) gives them that material instead of
            # the default dark one (a pressed recess is painted like the panel round it)
            c, wall = c if isinstance(c, tuple) else (c, 'Proxy')
            cp = Part(name + '_cut')
            c(cp)
            cs.append(cp.build({'Cut': MATS[wall]}))
        K.boolean(ob, cs)
    finish(ob, bevel, seg, 35, sharp, weighted=weighted)
    WEIGHTS[ob.name] = weight
    return ob


def proxy(name, fn, weight):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, 0, 1, 40, 35)
    WEIGHTS[ob.name] = weight
    return ob


# =============================================================================
# body
# =============================================================================

def build_body():
    def shell(p):
        p.loft([section(*s) for s in smooth_stations(STATIONS, 0.006)], 'Paint')

    def cabin(p):
        p.loft([section(*s) for s in cabin_stations()], 'Cut')

    def arches(p):
        for ya in (AXF, AXR):
            for s in (1, -1):
                p.cylinder((s * 0.56, ya, 0.36), (s * 1.0, ya, 0.36), 0.40, 'Cut', n=28)

    def windows(p):
        for poly in WINDOWS:
            for s in (1, -1):
                p.extrude(K.fillet_closed(poly, 0.03, 2), 'X', s * 0.55, s * 1.05, 'Cut')

    def screens(p):
        # trim state: windscreen and rear window not fitted yet (open, so the cabin is lit and visible)
        plane_prism(p, SCREEN, -0.25, 0.30, 0.05)
        plane_prism(p, REAR_SCREEN, -0.18, 0.30, 0.04)
        LU.bx(p, -0.25, 0.25, TAIL_Y - 0.10, TAIL_Y + 0.005, 0.665, 0.775, 'Cut')    # number-plate recess

    def pressings(p):
        # the hatch's lower panel set 5 mm in under a step below the glass (the plate is pressed into it), the
        # pockets of the tail corners the lamp clusters sit in, the headlamp holes and the recessed grille band;
        # separate from the cutters they overlap
        LU.bx(p, -0.62, 0.62, TAIL_Y - 0.10, TAIL_Y - 0.0005, 0.64, 0.905, 'Cut')
        for s in (1, -1):
            LU.bx(p, s * 0.662, s * 0.95, TAIL_Y - 0.10, TAIL_Y + 0.016, TAIL_LAMP_Z[0] + 0.008, TAIL_LAMP_Z[1] - 0.008,
                  'Cut')
        for s in (1, -1):
            p.cylinder((s * LAMP_X, NOSE_Y - 0.03, LAMP_Z), (s * LAMP_X, NOSE_Y + 0.1, LAMP_Z), LAMP_R - 0.0015, 'Cut',
                       n=16)
        LU.bx(p, -0.50, 0.50, NOSE_Y - 0.015, NOSE_Y + 0.1, 0.588, 0.722, 'Cut')

    def recess(p):
        # the frames: openings set inboard of the side.  Overlapping cutters go in separate objects: an exact
        # boolean needs each cutter free of self-intersections
        for poly in RECESS:
            for s in (1, -1):
                poly = K.fillet_closed(poly, 0.04, 2)
                rin = [V((s * (glass_x(z) - 0.006), y, z)) for y, z in poly]
                rout = [V((s * 1.1, y, z)) for y, z in poly]
                p.loft([rin, rout], 'Cut')

    def parts(p):
        bx = LU.bx
        # dashboard: its top just under the window line and inside the door openings, so it reads as the
        # dashboard through the windscreen opening and not as a shelf across it
        bx(p, -0.765, 0.765, 0.42, 0.74, 0.62, 0.95, 'Dash')
        bx(p, -0.55, -0.20, 0.40, 0.46, 0.90, 1.00, 'Dash')                       # instrument hood
        p.cylinder((-0.37, 0.44, 0.88), (-0.37, 0.36, 0.95), 0.03, 'Dash', n=10)   # column stub
        bx(p, -0.12, 0.12, 0.40, 0.72, 0.40, 0.62, 'Dash')                       # centre stack
        for s in (1, -1):                                                         # seat rails
            bx(p, s * 0.25, s * 0.55, -0.45, 0.25, 0.40, 0.43, 'Black')
        for ya in (AXF, AXR):                                                     # wheelhouse tubs
            for s in (1, -1):
                p.cylinder((s * 0.50, ya, 0.36), (s * 0.80, ya, 0.36), 0.42, 'Black', n=14)

    # no bevel: the edges are modelled radii; only cut edges (openings) stay sharp, and plain smooth normals
    # let the highlights run along the body without the banding area-weighted normals give long thin faces
    body = mk('CB_Shell', shell, 0.0, 1, weight=1.0, cutters=[cabin, arches, recess, windows, (screens, 'Paint'), (pressings, 'Paint')],
              sharp=50,
              weighted=False)
    # the exact boolean leaves an opening uncut when its cutter grazes the cabin's edges (it depends on the
    # SCREEN / REAR_SCREEN sizes): a closed screen must not get baked as a body with a black panel
    dg = bpy.context.evaluated_depsgraph_get()
    for spec in (SCREEN, REAR_SCREEN):
        b, d, n, length = screen_frame(spec)
        if body.ray_cast(b + d * (length / 2) + n * 0.2, -n, distance=0.26, depsgraph=dg)[0]:
            raise RuntimeError(f'car body: the opening {spec} was not cut; nudge its half widths')
    extra = mk('CB_Parts', parts, 0.005, 1, weight=0.6)

    def lips(p):
        for ya in (AXF, AXR):
            for s in (1, -1):
                arch_lip(p, ya, s)

    def fitted(p):
        bumper(p, NOSE_Y, 0.10)
        bumper(p, TAIL_Y, 0.07)
        for s in (1, -1):
            head_lamp(p, s)
            tail_lamp(p, s)
            LU.bx(p, s * 0.598, s * 0.722, NOSE_Y + 0.037, NOSE_Y + 0.049, 0.369, 0.401, 'Paint')     # indicators
            LU.bx(p, s * 0.598, s * 0.722, TAIL_Y - 0.049, TAIL_Y - 0.037, 0.369, 0.401, 'Paint')     # reflectors
        for k in range(5):                                                        # grille slats
            zc = 0.604 + 0.026 * k
            LU.bx(p, -0.50, 0.50, NOSE_Y - 0.013, NOSE_Y - 0.002, zc - 0.006, zc + 0.006, 'Black')
        LU.bx(p, -0.68, 0.68, NOSE_Y + 0.040, NOSE_Y + 0.0455, 0.431, 0.438, 'Disc')    # bright bumper strip
        p.cylinder((-0.48, TAIL_Y + 0.105, 0.27), (-0.48, TAIL_Y - 0.07, 0.27), 0.025, 'Disc', n=10)   # exhaust tip
        p.cylinder((0.0, TAIL_Y + 0.054, 1.03), (0.0, TAIL_Y + 0.031, 1.03), 0.014, 'Black', n=8)     # rear wiper
        p.cylinder((0.0, TAIL_Y + 0.039, 1.028), (0.40, TAIL_Y + 0.039, 1.028), 0.0065, 'Black', n=6)
    # the arch lips are part of the pressed wings; everything bolted or clipped on after paint (bumpers, lamp
    # units and lenses, grille, wiper, exhaust tip) is its own part, which the bare states cut out (FITTED).
    # Both are modelled round, so no bevel, smooth normals across their sections
    rolled = mk('CB_Lips', lips, 0.0, 1, weight=0.6, sharp=60, weighted=False)
    fit = mk(FITTED, fitted, 0.0, 1, weight=0.5, sharp=60, weighted=False)

    def bars(p):
        LU.bx(p, -0.88, 0.88, NOSE_Y - 0.02, NOSE_Y + 0.045, 0.355, 0.465, 'ProxyFit')
        LU.bx(p, -0.88, 0.88, TAIL_Y - 0.045, TAIL_Y + 0.02, 0.355, 0.465, 'ProxyFit')

    def lod1(p):
        p.loft([section(*s, mode='mid') for s in STATIONS], 'Proxy')
        bars(p)

    def lod2(p):
        st = [STATIONS[i] for i in (0, 2, 3, 5, 9, 10, 13, 15, 17)]
        p.loft([section(*s, mode='low') for s in st], 'Proxy')
        bars(p)
    l1 = proxy('CB_P1', lod1, 0.45)
    l2 = proxy('CB_P2', lod2, 0.25)
    x = 0.875
    sockets = {'ConsoleSocket': (0, 0.0, 0.40), 'SteeringSocket': (-0.37, 0.30, 0.97),
               'SeatSocket': (0, SEAT_Y, CABIN_FLOOR), 'SeatSocket_FL': (-SEAT_X, SEAT_Y, CABIN_FLOOR),
               'SeatSocket_FR': (SEAT_X, SEAT_Y, CABIN_FLOOR), 'SeatSocket_R': (0, BENCH_Y, CABIN_FLOOR),
               'DoorSocket_L': (-x, 0.30, 0.72), 'DoorSocket_R': (x, 0.30, 0.72),
               'Wheel_FL': (-0.78, AXF, WR), 'Wheel_FR': (0.78, AXF, WR),
               'Wheel_RL': (-0.78, AXR, WR), 'Wheel_RR': (0.78, AXR, WR)}
    u = LU.Unit('CarBody', [body, extra, rolled, fit], l1, l2, (0.15, 0.30), sockets)
    u.rot = {'SteeringSocket': (radians(-25), 0, 0), 'DoorSocket_L': (0, 0, pi / 2),
             'DoorSocket_R': (0, 0, -pi / 2), 'Wheel_FL': (0, 0, pi), 'Wheel_RL': (0, 0, pi)}
    return u


WHEEL_H = 0.0925                                    # half the tyre's section width


def build_wheel():
    def wheel(p):
        # a tall-sidewall 185 R15 tyre on a pressed-steel wheel: rolled rim flange, a well, a dished centre with
        # ventilation slots (in the material) and a small chrome hubcap over the nuts
        r, h = WR, WHEEL_H
        pts = [(-0.020, 0.0), (-0.020, 0.172), (-0.074, 0.186), (-0.084, 0.196), (-0.082, 0.206),       # back
               (-h, 0.262), (-h * 0.97, 0.300), (-h * 0.80, 0.331), (-h * 0.52, r - 0.003), (0.0, r),
               (h * 0.52, r - 0.003), (h * 0.80, 0.331), (h * 0.97, 0.300), (h, 0.262),                # tyre
               (0.082, 0.206), (0.084, 0.196), (0.074, 0.186), (0.052, 0.176), (0.046, 0.160),          # flange, well
               (0.058, 0.124), (0.066, 0.096), (0.066, 0.074),                                            # dish
               (0.073, 0.072), (0.088, 0.060), (0.097, 0.036), (0.100, 0.0)]                              # hubcap
        mats = ['Disc'] * 4 + ['Tyre'] * 10 + ['Rim'] * 7 + ['Chrome'] * 4
        p.lathe(pts, 28, 'Rim', axis='X', mats=mats, cap0=False, cap1=False)
    parts = [mk('CarWheel', wheel, 0.0, weight=0.8, sharp=50)]

    def lod1(p):
        p.lathe([(-WHEEL_H, 0.20), (-WHEEL_H, 0.30), (-0.06, WR), (0.06, WR), (WHEEL_H, 0.30), (WHEEL_H, 0.20)], 14,
                'Proxy', axis='X')

    def lod2(p):
        p.lathe([(-WHEEL_H, WR * 0.95), (WHEEL_H, WR * 0.95)], 8, 'Proxy', axis='X')
    l1 = proxy('CW_P1', lod1, 0.35)
    l2 = proxy('CW_P2', lod2, 0.2)
    return LU.Unit('CarWheel', parts, l1, l2, (0.25, 0.25), {})


# =============================================================================
# bake, LODs, export
# =============================================================================

MAP_FILES = {'albedo': 'Albedo', 'metallic': 'MetallicSmoothness', 'normal': 'Normal', 'occlusion': 'Occlusion',
             'emission': 'Emission'}


def map_path(key, cname=None):
    """The PNG of map `key` (MAP_FILES) of texture set `cname` (None / 'White' = the base set CarBody_*)."""
    tag = '' if cname in (None, 'White') else f'_{cname}'
    return os.path.join(OUT_DIR, f'{PREFIX}{tag}_{MAP_FILES[key]}.png')


def bake_variant(parts, originals, cname, bake_size, save_size, margin):
    """Bake the texture set of paint / state `cname` on the same UVs; returns the paths it wrote (albedo, plus
    metallic and emission for a FINISHES set; the other maps are White's, copied after the proxy transfer)."""
    rgb, fin = PAINTS[cname], FINISHES.get(cname, 'paint')
    paint = body_paint(f'Paint_{cname}', rgb, fin)
    bare = parts_material(f'Parts_{cname}', fin) if fin in ('raw', 'ecoat') else None
    for o in parts:
        for i, mm in enumerate(originals[o.name]):
            if mm and mm.name.startswith('Paint'):
                o.data.materials[i] = paint
            elif bare is not None and mm and mm.name in ('Black', 'Dash'):
                o.data.materials[i] = bare
            else:
                o.data.materials[i] = mm
    mats = sorted({s.material for o in parts for s in o.material_slots if s.material}, key=lambda q: q.name)
    f = bake_size // save_size
    out = {}
    channels = ('albedo',) if fin == 'paint' else ('albedo', 'rough', 'metal', 'emit')
    arr = {}
    for ch in channels:
        img = K.new_image(f'{PREFIX}_bake_{cname}_{ch}', bake_size, ch in ('rough', 'metal'))
        LU.gpu_or_cpu(K.bake_channel, parts, mats, ch, img, samples=4 if ch == 'emit' else 48, margin=margin)
        arr[ch] = K.downsample(K.image_array(img), f)
        bpy.data.images.remove(img)
    out['albedo'] = map_path('albedo', cname)
    K.write_png(out['albedo'], arr['albedo'], 3)
    if fin != 'paint':
        ms = np.zeros_like(arr['metal'])
        ms[..., 0] = ms[..., 1] = ms[..., 2] = arr['metal'][..., 0]
        ms[..., 3] = 1.0 - arr['rough'][..., 0]
        out['metallic'] = map_path('metallic', cname)
        K.write_png(out['metallic'], ms, 4)
        out['emission'] = map_path('emission', cname)
        K.write_png(out['emission'], arr['emit'], 3)
    return out


def fitted_mask(parts, proxies, bake_size, save_size, margin):
    """Which atlas texels belong to the parts fitted after paint (FITTED on LOD0, the bumper bars of the
    proxies), margins included: (H, W) bool at save size."""
    objs = parts + proxies
    keep = {o.name: list(o.data.materials) for o in objs}
    for o in objs:
        for i, mm in enumerate(keep[o.name]):
            fit = o.name == FITTED or (mm is not None and mm.name == 'ProxyFit')
            o.data.materials[i] = MATS['MaskFit' if fit else 'MaskBody']
    img = K.new_image(f'{PREFIX}_bake_fitted', bake_size, True)
    LU.gpu_or_cpu(K.bake_channel, objs, [MATS['MaskFit'], MATS['MaskBody']], 'emit', img, samples=1, margin=margin)
    mask = K.downsample(K.image_array(img), bake_size // save_size)[..., 0] > 0.5
    bpy.data.images.remove(img)
    for o in objs:
        for i, mm in enumerate(keep[o.name]):
            o.data.materials[i] = mm
    return mask


def cut_out(path, mask):
    """Rewrite an albedo PNG as RGBA with alpha 0 on `mask`: the library's importer makes a material whose
    albedo has an alpha channel alpha-clipped, so those texels' faces are not drawn."""
    img = bpy.data.images.load(path, check_existing=False)
    img.colorspace_settings.name = 'Non-Color'
    img.alpha_mode = 'CHANNEL_PACKED'
    arr = K.image_array(img).copy()
    bpy.data.images.remove(img)
    arr[..., 3] = np.where(mask, 0.0, 1.0)
    K.write_png(path, arr, 4)


def bake(units, bake_size, save_size, only=None):
    """Bake White's full set and every other PAINTS set, then the proxies of each.  only: bake just those sets
    (names in PAINTS, never White) and leave every other file -- the base set and the FBX -- untouched; it relies
    on atlas_unwrap being deterministic, so the new sets fit the exported meshes' UVs."""
    parts = [p for u in units for p in u.parts]
    proxies = [p for u in units for p in u.proxies]
    K.atlas_unwrap(parts + proxies, margin=GAP, weights=WEIGHTS)
    offs = []
    for i, u in enumerate(units):
        d = V((i * 6.0, 0, 0))
        for o in u.parts + u.proxies:
            o.location = o.location + d
        offs.append(d)
    scene = bpy.context.scene
    scene.world = scene.world or bpy.data.worlds.new('BakeWorld')
    scene.world.light_settings.distance = 0.4
    for p in proxies:
        p.hide_render = True
    margin = max(2, int(GAP * bake_size / 2))
    for p in proxies:
        p.hide_render = False
    fitted = fitted_mask(parts, proxies, bake_size, save_size, margin)
    for p in proxies:
        p.hide_render = True
    originals = {o.name: list(o.data.materials) for o in parts}
    if only:
        paths = {k: map_path(k) for k in MAP_FILES}
    else:
        paths = LU.gpu_or_cpu(K.bake_texture_set, parts, OUT_DIR, PREFIX, bake_size, save_size, margin=margin)
    names = only or [c for c in PAINTS if c != 'White']
    variants = {c: bake_variant(parts, originals, c, bake_size, save_size, margin) for c in names}
    for o in parts:
        for i, mm in enumerate(originals[o.name]):
            o.data.materials[i] = mm
    for p in proxies:
        p.hide_render = False
    jobs = [(prx, u.parts, reach) for u in units for prx, reach in zip(u.proxies, u.reach)]
    dim = (0.012, 0.013, 0.016, 1.0)                     # unseen cabin through an open window
    maps = [] if only else [(paths['albedo'], 'rgb', dim)]
    for v in variants.values():
        maps.append((v['albedo'], 'rgb', dim))
        if 'metallic' in v:
            maps += [(v['metallic'], 'rgba', (0, 0, 0, 0.5)), (v['emission'], 'rgb', (0, 0, 0, 1))]
    if not only:
        maps += [(paths['metallic'], 'rgba', (0, 0, 0, 0.9)), (paths['normal'], 'normal', (0.5, 0.5, 1.0, 1)),
                 (paths['occlusion'], 'rgb', (0.4, 0.4, 0.4, 1)), (paths['emission'], 'rgb', (0, 0, 0, 1))]
    LU.gpu_or_cpu(K.transfer_to_proxies, jobs, maps, margin=max(1, int(GAP * save_size / 2)))
    for cname, v in variants.items():
        for key in ('metallic', 'normal', 'occlusion', 'emission'):
            if key not in v:
                shutil.copyfile(paths[key], map_path(key, cname))
                v[key] = map_path(key, cname)
        if FINISHES.get(cname) in BARE:                  # after the proxy transfer, which rewrites it as RGB
            cut_out(v['albedo'], fitted)
    for d, u in zip(offs, units):
        for o in u.parts + u.proxies:
            o.location = o.location - d
    mat = K.make_runtime_material(PREFIX, paths)
    K.assign_single_material(parts + proxies, mat)
    return paths, variants


def assemble(units):
    for u in units:
        lod0 = K.join(u.parts, f'{u.name}_LOD0')
        for i, p in enumerate(u.proxies, 1):
            p.name = p.data.name = f'{u.name}_LOD{i}'
        u.piece.meshes[None] = [lod0] + u.proxies


def export(units, write=True):
    for u in units:
        root = KM.rig(u.piece)
        for name, e in getattr(u, 'rot', {}).items():
            next(o for o in root.children_recursive if o.name == name).rotation_euler = e
        bpy.context.view_layer.update()
        if write:
            K.export_fbx(root, os.path.join(OUT_DIR, f'{u.name}.fbx'))
        for o in root.children_recursive:
            if o.type == 'EMPTY':
                o.name = f'{o.name}_{u.name}'


# =============================================================================
# previews
# =============================================================================

def preview_renders(units, paths, variants, quick, only=None):
    scene = bpy.context.scene
    by = {u.name: u for u in units}
    for u in units:
        for o in [u.piece.root] + list(u.piece.root.children_recursive):
            o.hide_render = True
    KM.studio(scene, k=2.0, floor=150)
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'carbody_{n}.png')       # noqa: E731
    T, Rz = Matrix.Translation, lambda a: Matrix.Rotation(a, 4, 'Z')   # noqa: E731
    mats = {'White': None}
    for cname, v in variants.items():
        pp = dict(paths)
        pp.update(v)
        mats[cname] = mat = K.make_runtime_material(f'CarBody_{cname}_Preview', pp)
        if FINISHES.get(cname) in BARE:                  # alpha-clipped, as the importer makes it in Unity
            nodes = mat.node_tree.nodes
            tex = next(n for n in nodes if n.type == 'TEX_IMAGE' and n.image and
                       os.path.normcase(bpy.path.abspath(n.image.filepath)) == os.path.normcase(pp['albedo']))
            tex.image.reload()
            tex.image.alpha_mode = 'STRAIGHT'
            clip = nodes.new('ShaderNodeMath')
            clip.operation = 'GREATER_THAN'
            clip.inputs[1].default_value = 0.5
            mat.node_tree.links.new(tex.outputs['Alpha'], clip.inputs[0])
            mat.node_tree.links.new(clip.outputs[0], next(n for n in nodes if n.type == 'BSDF_PRINCIPLED').inputs['Alpha'])
    tt = os.path.join(BUILD_DIR, 'TuggerTrain.blend')
    extras = {}
    if os.path.exists(tt):
        with bpy.data.libraries.load(tt, link=False) as (src, dst):
            dst.objects = [n for n in src.objects if n in ('CentralConsole__CentralConsole_LOD0',
                                                             'SteeringWheel__SteeringWheel_LOD0')]
        for o in dst.objects:
            extras[o.name.split('__')[0]] = o
    R180 = Matrix.Rotation(pi, 4, 'Z')
    cb = by['CarBody']
    socket = lambda n: V(cb.piece.sockets_auth[n])                     # noqa: E731

    def car(coll, M_, level=0, colour='White', wheels=False, fitted=True):
        obs = KM.place(cb.piece, M_, coll, level)
        if mats[colour]:
            for o in obs:
                o.data = o.data.copy()
                o.data.materials[0] = mats[colour]
        if wheels:
            for n in ('Wheel_FL', 'Wheel_FR', 'Wheel_RL', 'Wheel_RR'):
                rz = pi if n.endswith('L') else 0.0
                KM.place(by['CarWheel'].piece, M_ @ T(socket(n)) @ Rz(rz), coll, level)
        if fitted and level == 0:
            for key, sock, rot in (('CentralConsole', 'ConsoleSocket', Matrix.Identity(4)),
                                   ('SteeringWheel', 'SteeringSocket', Matrix.Rotation(radians(-25), 4, 'X'))):
                if key in extras:
                    c = extras[key].copy()
                    coll.objects.link(c)
                    c.parent = None
                    c.hide_render = False
                    c.matrix_world = M_ @ T(socket(sock)) @ rot @ R180
    if set(variants) - {'Red', 'Blue'}:                                 # every set side by side
        line = K.collection('PreviewLineup')
        names = ['BodyInWhite', 'Primer', 'White'] + [c for c in PAINTS if c not in ('White', 'BodyInWhite', 'Primer')]
        names = [c for c in names if c in mats]
        for i, c in enumerate(names):
            car(line, T(((i - (len(names) - 1) / 2) * 2.3, -0.4 * i, 0)), colour=c, wheels=c not in ('BodyInWhite', 'Primer'),
                fitted=False)
        w = len(names) * 2.3
        LU._render(scene, KM.camera(scene, 'Cam_Lineup', (w * 0.30, 6.0 + w * 0.80, 5.0), (0.0, -1.4, 0.6), 35),
                   out('states'), res, spp)
        x0 = -(len(names) - 1) / 2 * 2.3                                # the two bare states, close
        LU._render(scene, KM.camera(scene, 'Cam_LineupBare', (x0 + 6.5, 6.5, 2.4), (x0 + 1.1, -0.2, 0.7), 35),
                   out('states_bare'), res, spp)
        line.hide_render = True
    if only:
        return
    coll = K.collection('PreviewCars')
    car(coll, T((0, 0, 0)) @ Rz(0.5), colour='White', fitted=True)
    car(coll, T((3.0, 2.5, 0)) @ Rz(0.5), colour='Red', wheels=True)
    car(coll, T((-3.0, -2.2, 0)) @ Rz(0.5), colour='Blue')
    KM.scale_figure(coll, (2.6, -1.0, 0), 2.4)
    hero = ((5.5, 8.5, 3.2), (0.0, 0.3, 0.7), 32)
    LU._render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    LU._render(scene, KM.camera(scene, 'Cam_Inside', (-0.6, 3.1, 2.1), (-0.2, 0.0, 0.6), 35), out('inside'), res, spp)
    LU._render(scene, KM.camera(scene, 'Cam_Front', (-2.0, 6.0, 1.4), (0.0, 0.5, 0.7), 35), out('front'), res, spp)
    LU._render(scene, KM.camera(scene, 'Cam_Rear', (3.4, -6.0, 1.7), (0.2, -0.6, 0.7), 35), out('rear'), res, spp)
    for name, eye, at in (('rear34_r', (4.0, -1.9, 1.5), (0.5, -1.0, 0.65)),
                          ('rear34_l', (-0.6, -4.4, 1.5), (0.5, -1.0, 0.65)),
                          ('front34', (0.6, 4.4, 1.3), (-0.5, 1.0, 0.6))):
        LU._render(scene, KM.camera(scene, f'Cam_{name}', eye, at, 35), out(name), res, spp)
    LU._render(scene, KM.camera(scene, 'Cam_Side', (9.6, 6.1, 1.0), (3.0, 2.5, 0.7), 30), out('side'), res, spp)
    coll.hide_render = True
    for lvl in (1, 2):
        c = K.collection(f'PreviewCars_LOD{lvl}')
        car(c, T((0, 0, 0)) @ Rz(0.5), lvl, 'White')
        car(c, T((3.0, 2.5, 0)) @ Rz(0.5), lvl, 'Red', wheels=True)
        car(c, T((-3.0, -2.2, 0)) @ Rz(0.5), lvl, 'Blue')
        LU._render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 625), spp)
        c.hide_render = True


def look(units, quick):
    """Fast check of the modelled shapes with the procedural materials (no bake): the car with its wheels on."""
    scene = bpy.context.scene
    KM.studio(scene, k=2.0)
    for u in units:
        for p in u.proxies:
            p.hide_render = True
    wheel = units[1].parts[0]
    for x, y in ((0.78, AXF), (0.78, AXR)):
        w = wheel.copy()
        scene.collection.objects.link(w)
        w.location = (x, y, WR)
    wheel.location = (2.0, 1.0, WR)
    spp = 24 if quick else 96
    out = PREVIEW_DIR
    for name, eye, at, lens in (('', (5.5, -6.0, 2.6), (0.3, 0.0, 0.8), 32), ('_front', (-4.5, 5.5, 2.0), (0.0, 0.3, 0.8), 32),
                                ('_side', (14.0, 0.0, 0.9), (0.0, 0.0, 0.7), 85),
                                ('_screen', (-1.7, 3.2, 1.75), (-0.1, 0.6, 1.1), 50),
                                ('_arch', (2.6, 2.6, 0.9), (0.8, 1.3, 0.45), 50),
                                ('_rear', (1.6, -4.0, 1.3), (0.2, -1.8, 0.7), 45)):
        KM.render(scene, KM.camera(scene, f'Cam_Look{name}', eye, at, lens), os.path.join(out, f'carbody_look{name}.png'),
                  (1400, 875), spp)


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--no-render', action='store_true')
    ap.add_argument('--look', action='store_true')
    ap.add_argument('--only', default='', help='comma-separated PAINTS sets to (re)bake alone: no base set, no FBX')
    args = ap.parse_args(argv)
    only = [c for c in args.only.split(',') if c]
    bad = [c for c in only if c not in PAINTS or c == 'White']
    if bad:
        raise SystemExit(f'--only: unknown or base set {bad}; choose from {[c for c in PAINTS if c != "White"]}')
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    build_materials()
    units = [build_body(), build_wheel()]
    if args.look:
        look(units, args.quick)
        return
    paths, variants = bake(units, args.bake, args.save, only)
    assemble(units)
    for u in units:
        u.piece.sockets_auth = dict(u.piece.sockets)
    pieces = [u.piece for u in units]
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    export(units, write=not only)
    blend = os.path.join(BUILD_DIR, f'{PREFIX}.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    if not args.no_render:
        preview_renders(units, paths, variants, args.quick, only)
        bpy.ops.wm.save_as_mainfile(filepath=blend)
    print(f'[carbody] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
