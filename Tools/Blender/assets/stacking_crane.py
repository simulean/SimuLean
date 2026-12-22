"""
SimuLean asset: automated rail-mounted stacking crane (ASC) for a container yard block.  Derived from the Goliath
crane (goliath_crane.py: the same node hierarchy and helpers), so the travelling-gantry views drive it: the bridge
with its legs travels along the block's two ground rails, the trolley across the rows on the twin girders, the
telescopic spreader hangs on four ropes.  Two identical cranes share one block's rails and never pass each other.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/stacking_crane.py -- --look [--quick] [--out DIR]
            (bake: [--bake 4096] [--save 2048] [--quick] [--cpu] [--out DIR]; --baked after a bake)

Outputs
    Assets/SimuLean.Unity/Art/Models/StackingCrane/StackingCrane.fbx  (+ 5 PNG maps; production bake only)
    Tools/Blender/build/StackingCrane.blend, Tools/Blender/previews/stacking_crane/contact-sheet.jpg

Real-world reference: automated stacking cranes of end-loaded yard blocks (portal of A-frame legs on rail bogies,
twin box girders with walkways, a housed hoist trolley, a telescopic 20/40 ft spreader with twistlocks, no cab;
anti-collision laser scanners at the sill ends, camera masts, amber beacons, a motor-driven cable reel on one side).
Generic design in the library palette, no third-party marks.

Sizes (specs/StackingCrane.json; the container from specs/Container40.json - never typed here):
    span 27 m between rail centres: 9 rows of containers (row gap 0.30 m) from the RailA side, then a clearance strip;
    lift height (spreader underside, rest pose) = 5 tiers x high-cube height + 0.60 m (1 over 4); girder underside
    19.0 m; gantry length 16.0 m buffer face to buffer face along the rails (the closest the twin cranes' centres come).

Frame: +Z up (Unity +Y), the rails along Y (Unity Z), the span along X (Unity -X); origin on the floor at the centre.
Export turn 0 (vehicle frame): authored (x, y, z) -> Unity (-x, z, -y).

Animation hierarchy (Unity names; meshes hang under each node as <name>_LOD0/_LOD1/_LOD2 at identity).
    StackingCrane         root
    |- RailA / RailB      sockets: rail centres at ground, Unity x = -/+ span/2
    '- Bridge             travels along the rails (Unity local Z)
        |- Leg_W / Leg_E  sill, bogies, buffers, A-frame legs (Unity x = +/- span/2; Leg_W carries the cable reel and
        |                 the electrical house, Leg_E the ladder)
        |- Girder         twin box girders with walkways, pivot at the girder underside (stretched along X by a rig)
        '- Trolley        travels along the girders (Unity local X); rest at x = 0
            |- Ropes      four hoist ropes, pivot at the top sheaves, modelled at the rest length (scaled along Y)
            '- Head       headblock + spreader main frame: moves down; pivot at the head top
                |- SpreaderEnd_A / _B  telescopic ends (end beam, twistlocks) at the 40 ft position, pivot at the
                |                 twistlock plane, Unity z = +/- 5.9925; each moves 3.066 m towards the centre
                |                 (Unity local Z) for 20 ft
                |- HookSocket     spreader underside at the twistlock plane = a container's SpreaderSocket
                '- HookSocket_20A / _20B  the same plane at Unity z = +/- 3.066 (twin-20 box centres)
"""

import os
import sys
import argparse
import math
import time

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
import simulean_modular as KM               # noqa: E402
import goliath_crane as G                   # noqa: E402  (shared helpers: column, ladder, railing, lerp)
from simulean_kit import Part, finish       # noqa: E402
from mathutils import Euler                 # noqa: E402

NAME = 'StackingCrane'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
BUILD_DIR = os.path.join(KIT, 'build')
OUT_DIR = library_dir(NAME)

# ---- sizes: the container's from its spec, the crane's design inputs from this model's spec -----------------------
CW = L.value('Container40', 'width')
CH = L.value('Container40', 'height')
HCH = L.value('Container40HC', 'height')       # the lift is sized for high-cubes
CPZ20 = L.value('Container20', 'corner_pitch_z')
CL = L.value('Container40', 'length')
CPX = L.value('Container40', 'corner_pitch_x')
CPZ = L.value('Container40', 'corner_pitch_z')
TRAVEL = (CPZ - CPZ20) / 2                         # each end beam's telescope stroke, 40 ft -> 20 ft

SPAN = L.value(NAME, 'span')
HS = SPAN / 2
ROWS = int(L.value(NAME, 'rows'))
ROW_GAP = L.value(NAME, 'row_gap')
TIERS = int(L.value(NAME, 'tiers'))
LIFT = TIERS * HCH + L.value(NAME, 'lift_clearance')      # spreader underside at the top of the hoist
GZ = L.value(NAME, 'girder_underside')
GLEN = L.value(NAME, 'gantry_length')

LEG_X = 0.9                    # leg / sill width across the span (centred on the rail)
GH, GW, GAP = 2.2, 1.0, 2.8    # girder depth, width, gap between the twin girders
GY = (GAP + GW) / 2            # girder centre line, +-y
OH = 0.6                       # girder overhang beyond the rail centres
SILL_HALF = GLEN / 2 - 1.2     # sill end (the buffers fill the rest to the gantry length)
SILL_Z0, SILL_Z1 = 1.10, 2.10
WR = 0.36                      # wheel radius (rail head flush with the pavement)
BOGIE_Y = SILL_HALF - 1.3
ROPES_TOP = GZ + 0.6

# rows from the RailA side (Unity -X = authored +X): Unity x of each row centre
INNER = HS - LEG_X / 2
PITCH = CW + ROW_GAP
ROW_X = [-INNER + ROW_GAP + CW / 2 + i * PITCH for i in range(ROWS)]
LANE = INNER - (ROW_X[-1] + CW / 2)          # what is left between the last row and the RailB leg

SPREADER_H = 0.85              # spreader frame: underside (twistlock plane) to top of the main beam
HEAD_TOP = LIFT + 1.75

MATS = {}


def build_materials():
    blue = (0.035, 0.16, 0.40)
    MATS.update({
        'Paint': M.paint('Paint', blue, rough=0.38, wear=0.5),
        'White': M.paint('White', (0.66, 0.67, 0.66), rough=0.40, wear=0.4),
        'Grey': M.paint('Grey', (0.30, 0.31, 0.31), rough=0.42, wear=0.5),
        'Spreader': M.paint('Spreader', (0.85, 0.55, 0.03), rough=0.38, wear=0.8),
        'Hazard': M.paint('Hazard', (0.85, 0.55, 0.03), rough=0.36, wear=0.7,
                          color_fn=M.hazard_fn((0.85, 0.55, 0.03), width=0.12, axis=('x', 'z'))),
        'DarkSteel': M.dark_steel('DarkSteel'),
        'Frame': M.dark_steel('Frame', color=(0.07, 0.07, 0.075), rough=0.5),
        'Galv': M.galvanised('Galv'),
        'Rope': M.dark_steel('Rope', color=(0.12, 0.12, 0.12), rough=0.4, metal=0.8),
        'Cable': M.rubber('Cable'),
        'Rubber': M.rubber('Rubber'),
        'Glass': M.glass('Glass'),
        'Chrome': M.chrome('Chrome'),
        'LensA': M.lens('LensA', (1.0, 0.45, 0.02)),
        'LensR': M.lens('LensR', (1.0, 0.04, 0.02)),
        'LensG': M.lens('LensG', (0.05, 1.0, 0.12)),
    })


def mk(name, fn, bevel=0.03):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40.0, 40.0, check=False)
    return ob


def ladder(p, x, y, z0, z1, side):
    """A fixed ladder along Z with a light back cage (fewer pieces than the Goliath's)."""
    with p.no_bevel():
        for dy in (-0.22, 0.22):
            p.box((x, y + dy, (z0 + z1) / 2), (0.06, 0.05, z1 - z0), 'Galv')
        n = int((z1 - z0) / 0.5)
        for k in range(1, n):
            p.box((x, y, z0 + k * (z1 - z0) / n), (0.03, 0.44, 0.03), 'Galv')
        for k in range(int((z1 - z0 - 2.5) / 1.5) + 1):
            z = z0 + 2.5 + k * 1.5
            p.box((x + side * 0.75, y, z), (0.04, 0.8, 0.05), 'Galv')
            for dy in (-0.4, 0.4):
                p.box((x + side * 0.375, y + dy, z), (0.75, 0.04, 0.05), 'Galv')
        for dy in (-0.3, 0.3):
            p.box((x + side * 0.75, y + dy, (z0 + 2.5 + z1) / 2), (0.03, 0.03, z1 - z0 - 2.5), 'Galv')


def railing_y(p, x, y0, y1, z, posts=2.0):
    """A handrail along Y at (x, z)."""
    Ly = y1 - y0
    with p.no_bevel():
        for dz, h in ((1.1, 0.05), (0.55, 0.04)):
            p.box((x, (y0 + y1) / 2, z + dz), (h, Ly, h), 'Galv')
        p.box((x, (y0 + y1) / 2, z + 0.08), (0.02, Ly, 0.15), 'Galv')
        n = max(1, int(Ly / posts))
        for k in range(n + 1):
            p.box((x, y0 + k * Ly / n, z + 0.55), (0.05, 0.05, 1.1), 'Galv')


def railing_x(p, x0, x1, y, z, posts=2.5):
    with p.no_bevel():
        G.railing(p, x0, x1, y, z, posts)


def beacon(p, c, mat='LensA'):
    p.cylinder((c[0], c[1], c[2]), (c[0], c[1], c[2] + 0.08), 0.14, 'Frame', n=10)
    p.cylinder((c[0], c[1], c[2] + 0.08), (c[0], c[1], c[2] + 0.36), 0.12, mat, n=10)


def scanner(p, c, facing):
    """Anti-collision laser scanner: black housing, glass window towards `facing` (+1 / -1 along Y)."""
    p.box(c, (0.32, 0.26, 0.30), 'Frame')
    with p.no_bevel():
        p.box((c[0], c[1] + facing * 0.135, c[2] + 0.02), (0.24, 0.02, 0.12), 'Glass')


# =============================================================================
# Bridge: legs (sill, bogies, buffers, A-frames), girder, trolley, ropes, head
# =============================================================================

def build_leg(name, x, side):
    """side = -1 for authored -X (Leg_W: cable reel, electrical house), +1 for +X (Leg_E: ladder)."""
    def f(p):
        # bogies: two per sill end, flanged wheels on the flush rail, drive motor beside each bogie
        for sy in (-1, 1):
            yb = sy * BOGIE_Y
            p.box((x, yb, WR + 0.12), (0.7, 2.4, 0.62), 'Frame')
            p.box((x, yb, SILL_Z0 - 0.12), (0.8, 1.0, 0.24), 'Frame')                    # pin block
            for dy in (-0.75, 0.75):
                p.lathe([(-0.12, WR + 0.03), (-0.08, WR + 0.03), (-0.08, WR), (0.11, WR)], 12,
                        'DarkSteel', center=(x, yb + dy, WR + 0.03), axis='X')       # flange 30 mm below the rail head
            mx = x - side * 0.55
            p.cylinder((mx, yb + 0.45, WR + 0.2), (mx, yb - 0.25, WR + 0.2), 0.2, 'Paint', n=12)   # motor
            p.box((mx, yb + 0.75, WR + 0.2), (0.32, 0.35, 0.38), 'Frame')                    # gearbox
            # rail sweepers / cleaners ahead of the outer wheel, buffers at the sill end
            p.box((x, sy * (BOGIE_Y + 1.25), 0.22), (0.5, 0.1, 0.36), 'Hazard')
            ys = sy * (SILL_HALF + 0.25)
            p.box((x, ys, SILL_Z0 + 0.15), (0.75, 0.5, 0.75), 'Hazard')                     # buffer housing
            p.cylinder((x, ys + sy * 0.25, SILL_Z0 + 0.15), (x, ys + sy * 0.75, SILL_Z0 + 0.15), 0.18,
                       'Chrome', n=12)
            p.cylinder((x, sy * (GLEN / 2 - 0.2), SILL_Z0 + 0.15), (x, sy * GLEN / 2, SILL_Z0 + 0.15), 0.32,
                       'Rubber', n=14)
            scanner(p, (x, sy * (SILL_HALF + 0.2), SILL_Z0 + 0.75), sy)
            beacon(p, (x + side * 0.2, sy * (SILL_HALF - 0.3), SILL_Z1))
        p.box((x, 0, (SILL_Z0 + SILL_Z1) / 2), (LEG_X, 2 * SILL_HALF, SILL_Z1 - SILL_Z0), 'Paint')    # sill beam
        # A-frame: two tapered columns from the sill to the girder ends, a tie and a diagonal between them
        legs = []
        for sy in (-1, 1):
            a = (x, sy * (SILL_HALF - 1.6), SILL_Z1)
            b = (x, sy * (GY + 0.1), GZ)
            G.column(p, a, b, LEG_X, LEG_X * 1.05, 'Paint')
            legs.append((a, b))
        for fr in (0.5,):
            ca, cb = G.lerp(*legs[0], fr), G.lerp(*legs[1], fr)
            p.box((x, 0, ca[2]), (LEG_X * 0.6, cb[1] - ca[1], 0.6), 'Paint')
        G.column(p, G.lerp(*legs[0], 0.05), G.lerp(*legs[1], 0.48), 0.4, 0.4, 'Paint')
        # the leg head: the end beam carrying both girders
        p.box((x, 0, GZ + GH / 2), (LEG_X + 0.3, 2 * GY + GW + 0.5, GH), 'Paint')
        hz = GZ + GH
        # camera mast on the leg head, looking down at the block (positioning / stack profiling)
        cy = -(GY + GW / 2 + 0.1)
        p.cylinder((x, cy, hz), (x, cy, hz + 2.2), 0.08, 'Galv', n=8)
        p.box((x - side * 0.2, cy, hz + 2.2), (0.45, 0.22, 0.22), 'White')
        with p.no_bevel():
            p.box((x - side * 0.44, cy, hz + 2.2), (0.02, 0.16, 0.14), 'Glass')
        beacon(p, (x, GY + GW / 2 + 0.05, hz))
        if side < 0:
            # cable reel outboard, its cable down to the guide pit along the rail; bracket from the sill
            rx, rc = x - 1.35, (x - 1.35, 3.2, 2.45)
            p.lathe([(-0.32, 2.2), (-0.22, 2.2), (-0.22, 0.75), (0.22, 0.75), (0.22, 2.2), (0.32, 2.2)], 16, 'Paint',
                    center=rc, axis='X', mats=['Paint', 'Paint', 'Cable', 'Paint', 'Paint'])
            for k in range(6):                                                           # outer spokes
                a = k * math.pi / 3
                with p.no_bevel():
                    p.box((rx - 0.34, rc[1] + 1.05 * math.cos(a), rc[2] + 1.05 * math.sin(a)), (0.06, 0.14, 1.4),
                          'Paint', rot=Euler((a - math.pi / 2, 0, 0)))
            p.cylinder((rx - 0.45, rc[1], rc[2]), (x - LEG_X / 2, rc[1], rc[2]), 0.25, 'DarkSteel', n=12)   # shaft
            p.box((x - 0.75, rc[1], 1.4), (0.7, 1.0, 1.4), 'Frame')                       # motor / slip-ring box
            p.cylinder((rx, rc[1] - 0.8, rc[2] - 1.95), (rx, rc[1] - 0.8, 0.02), 0.06, 'Cable', n=8)
            # electrical house on top of the leg head
            ex, ez = x - 0.6, hz + 1.5
            p.box((ex, 0, ez), (3.0, 5.2, 3.0), 'White')
            p.box((ex, 0, ez + 1.53), (3.2, 5.4, 0.08), 'Frame')
            with p.no_bevel():
                p.box((ex + 1.51, -1.2, ez - 0.3), (0.04, 1.0, 2.2), 'Frame')             # door
                for k in range(5):                                                       # louvres
                    p.box((ex - 1.51, -1.6 + k * 0.8, ez + 0.3), (0.04, 0.5, 1.2), 'DarkSteel')
            p.box((ex, 1.6, ez + 1.9), (1.6, 1.2, 0.7), 'Galv')                           # cooling unit
            railing_y(p, ex + 1.75, -2.6, 2.6, hz - 0.05, posts=2.6)
        else:
            # access ladder up the leg, rest platform at the tie
            lx = x + LEG_X / 2 + 0.25
            ladder(p, lx, 0.0, SILL_Z1, hz, 1)
            pz = G.lerp(*legs[0], 0.5)[2] + 0.3
            p.box((lx + 0.5, 0, pz), (1.2, 2.2, 0.06), 'Galv')
            railing_y(p, lx + 1.1, -1.1, 1.1, pz, posts=1.1)
            p.box((x + LEG_X / 2 + 0.6, 0, hz - 0.05), (1.4, 2 * GY + GW, 0.06), 'Galv')  # landing at the girders
            railing_y(p, x + LEG_X / 2 + 1.3, -GY - GW / 2, GY + GW / 2, hz - 0.05, posts=2.4)
    return mk(name, f)


def build_girder():
    Lg = SPAN + 2 * OH
    def f(p):
        for sy in (-1, 1):
            y = sy * GY
            p.box((0, y, GZ + GH / 2), (Lg, GW, GH), 'Grey')
            p.box((0, y, GZ + 0.04), (Lg, GW + 0.16, 0.08), 'Grey')                              # bottom flange
            p.box((0, y, GZ + GH - 0.04), (Lg, GW + 0.16, 0.08), 'Grey')                         # top flange
            with p.no_bevel():
                p.box((0, y, GZ + GH + 0.06), (Lg - 0.4, 0.12, 0.12), 'DarkSteel')              # trolley rail
                n = int(Lg / 2.4)
                for k in range(n + 1):                                                           # web stiffeners
                    for w in (sy,):                                                      # outer web
                        p.box((-Lg / 2 + 0.3 + k * (Lg - 0.6) / n, y + w * (GW / 2 + 0.04), GZ + GH / 2),
                              (0.14, 0.08, GH - 0.16), 'Grey')
            o = y + sy * (GW / 2 + 0.5)                                                         # walkway outboard
            p.box((0, o, GZ + GH - 0.05), (Lg - 1.4, 1.0, 0.06), 'Galv')
            with p.no_bevel():
                for k in range(int((Lg - 1.4) / 4.0) + 1):                                      # brackets
                    p.box((-Lg / 2 + 0.7 + k * (Lg - 1.4) / int((Lg - 1.4) / 4.0), o, GZ + GH - 0.3), (0.1, 0.9, 0.45),
                          'Frame')
            railing_x(p, -Lg / 2 + 0.7, Lg / 2 - 0.7, o + sy * 0.48, GZ + GH - 0.02, posts=4.0)
            for sx in (-1, 1):
                p.box((sx * (Lg / 2 - 0.3), y, GZ + GH + 0.35), (0.35, 0.5, 0.5), 'Hazard')     # end stops
        # festoon cable track for the trolley's power on the -y walkway side
        with p.no_bevel():
            p.box((0, -(GY + GW / 2 + 0.08), GZ + 0.3), (Lg - 1.0, 0.08, 0.12), 'Galv')
            for k in range(6):
                p.box((-Lg / 2 + 1.5 + k * 0.35, -(GY + GW / 2 + 0.08), GZ - 0.2), (0.06, 0.04, 0.9), 'Cable')
        for k in range(int(Lg // 7) + 1):                                                       # cross ties
            with p.no_bevel():
                p.box((-Lg / 2 + 1 + k * (Lg - 2) / int(Lg // 7), 0, GZ + 0.3), (0.3, GAP, 0.35), 'Frame')
    return mk('Girder', f, bevel=0.06)


def build_trolley():
    top = GZ + GH + 0.12
    W = 2 * GY + GW + 0.6
    def f(p):
        for sx in (-1, 1):
            for sy in (-1, 1):
                p.box((sx * 2.0, sy * GY, top + 0.35), (1.1, 0.8, 0.6), 'Paint')               # end carriages
                p.lathe([(-0.1, 0.3), (0.1, 0.3)], 12, 'DarkSteel', center=(sx * 2.0, sy * GY, top + 0.3), axis='Y')
        p.box((0, 0, top + 0.85), (5.2, W, 0.45), 'Paint')                                      # frame
        # sheave frame hanging between the girders (the ropes leave it)
        p.box((0, 0, (ROPES_TOP + top + 0.6) / 2), (2.2, GAP - 0.6, top + 0.6 - ROPES_TOP), 'Paint')
        for x in (-0.7, 0.7):
            p.lathe([(-0.55, 0.42), (0.55, 0.42)], 12, 'DarkSteel', center=(x, 0, ROPES_TOP + 0.25), axis='Y')
        # machinery house (hoist, trolley drives), louvres, door, roof unit
        hz = top + 1.07 + 1.2
        p.box((0, 0, hz), (4.6, W - 0.4, 2.4), 'White')
        p.box((0, 0, hz + 1.24), (4.8, W - 0.2, 0.08), 'Frame')
        with p.no_bevel():
            for k in range(4):
                p.box((-2.31, -1.5 + k * 1.0, hz + 0.2), (0.04, 0.6, 1.2), 'DarkSteel')
            p.box((2.31, 1.0, hz - 0.15), (0.04, 0.9, 2.0), 'Frame')
        p.box((-0.8, 0.8, hz + 1.53), (1.8, 1.4, 0.5), 'Galv')
        # sensors: down-looking laser / camera units at both trolley ends (spreader and stack profiling)
        for sx in (-1, 1):
            c = (sx * 2.7, -1.0, top + 0.55)
            p.box(c, (0.35, 0.35, 0.4), 'Frame')
            with p.no_bevel():
                p.box((c[0], c[1], c[2] - 0.21), (0.24, 0.24, 0.02), 'Glass')
        beacon(p, (1.6, -1.6, hz + 1.28))
        beacon(p, (1.6, 1.6, hz + 1.28), 'LensG')
        # festoon arm to the girder's cable track
        p.box((0, -(GY + GW / 2 + 0.1), top + 0.2), (0.3, 0.3, 0.5), 'Frame')
    return mk('Trolley', f)


def build_ropes():
    def f(p):
        for x in (-0.7, 0.7):
            for y in (-0.4, 0.4):
                p.cylinder((x, y, ROPES_TOP + 0.25), (x, y, HEAD_TOP - 0.05), 0.035, 'Rope', n=8)
    return mk('Ropes', f, bevel=0.0)


def build_head():
    """Headblock and the spreader's main frame (the part that stays with the ropes)."""
    z = LIFT                     # spreader underside = twistlock plane
    def f(p):
        p.box((0, 0, z + 1.25), (2.2, 2.0, 0.6), 'Spreader')                                   # headblock
        for x in (-0.7, 0.7):
            p.lathe([(-0.5, 0.25), (0.5, 0.25)], 12, 'DarkSteel', center=(x, 0, HEAD_TOP - 0.25), axis='Y')
        p.box((0, 0, z + 0.95), (0.8, 0.8, 0.2), 'DarkSteel')                                   # pin plate
        # main frame: shorter than the 20 ft corner pitch so the end beams retract beside it
        p.box((0, 0, z + SPREADER_H - 0.3), (1.6, CPZ20 - 0.6, 0.6), 'Spreader')
        p.cylinder((1.1, 0.6, z + 1.25), (1.1, 0.6, z + 0.85), 0.05, 'Cable', n=8)             # power cable
    return mk('Head', f, bevel=0.02)


def build_spreader_end(name, sy):
    """One telescopic end: two telescope beams (they slide into the main frame), the end beam, two corner housings
    with twistlocks and lock lamps, a beacon.  Modelled at the 40 ft position; the node moves TRAVEL inwards for 20 ft."""
    z = LIFT
    def f(p):
        for sx in (-0.5, 0.5):
            p.box((sx, sy * (CPZ / 2 - 1.4), z + SPREADER_H - 0.32), (0.32, 3.2, 0.4), 'Spreader')
        ye = sy * CPZ / 2
        p.box((0, ye, z + 0.45), (CPX + 0.3, 0.42, 0.5), 'Spreader')                           # end beam
        for sx in (-1, 1):
            xc = sx * CPX / 2
            p.box((xc, ye, z + 0.3), (0.42, 0.46, 0.6), 'Spreader')                           # corner housing
            with p.no_bevel():
                p.box((xc, ye, z + 0.08), (0.44, 0.48, 0.16), 'DarkSteel')
                p.cylinder((xc, ye, z), (xc, ye, z - 0.12), 0.055, 'DarkSteel', n=8)          # twistlock
                p.box((xc + sx * 0.23, ye, z + 0.4), (0.03, 0.12, 0.1), 'LensG')            # lock indicator
        beacon(p, (0.9, ye, z + 0.7))
    return mk(name, f, bevel=0.02)


# =============================================================================
# LODs, rig, look
# =============================================================================

LOD_CULL = {'Leg_W': (0.25, 1.5), 'Leg_E': (0.25, 1.5), 'Girder': (0.25, 2.0), 'Trolley': (0.25, 1.2),
            'Ropes': (0.0, 0.0), 'Head': (0.2, 1.0), 'SpreaderEnd_A': (0.2, 0.6), 'SpreaderEnd_B': (0.2, 0.6)}
LOD_RATIO = {'Leg_W': (0.33, 0.05), 'Leg_E': (0.33, 0.05), 'Girder': (0.33, 0.06), 'Trolley': (0.35, 0.06),
             'Ropes': (1.0, 0.5), 'Head': (0.35, 0.1), 'SpreaderEnd_A': (0.35, 0.1),
             'SpreaderEnd_B': (0.35, 0.1)}


def culled_lod(ob, ratio, name, min_size):
    """A decimated LOD without the loose pieces smaller than `min_size` (bounding diagonal, m): rails, rungs and
    lamps vanish before the frame is decimated.  UVs are kept, so the LOD maps onto the LOD0 atlas."""
    import bmesh
    tmp = ob.copy()
    tmp.data = ob.data.copy()
    bpy.context.scene.collection.objects.link(tmp)
    bm = bmesh.new()
    bm.from_mesh(tmp.data)
    seen, drop = set(), []
    for f0 in bm.faces:
        if f0 in seen:
            continue
        isl, stack = [], [f0]
        seen.add(f0)
        while stack:
            f = stack.pop()
            isl.append(f)
            for e in f.edges:
                for g in e.link_faces:
                    if g not in seen:
                        seen.add(g)
                        stack.append(g)
        co = [v.co for f in isl for v in f.verts]
        lo = [min(c[i] for c in co) for i in range(3)]
        hi = [max(c[i] for c in co) for i in range(3)]
        if sum((hi[i] - lo[i]) ** 2 for i in range(3)) ** 0.5 < min_size:
            drop.extend(isl)
    bmesh.ops.delete(bm, geom=list(set(drop)), context='FACES')
    bm.to_mesh(tmp.data)
    bm.free()
    lod = K.make_lod(tmp, ratio, name)
    bpy.data.objects.remove(tmp)
    return lod


def build_lods(objs):
    lods = {}
    for o in objs:
        n = o.name
        r1, r2 = LOD_RATIO[n]
        c1, c2 = LOD_CULL[n]
        lods[n] = [o, culled_lod(o, r1, n + '_LOD1', c1), culled_lod(o, r2, n + '_LOD2', c2)]
        o.name = o.data.name = n + '_LOD0'
    return lods


# authored y = -Unity z: the A end and its 20 ft socket are on Unity +Z
SOCKETS = {'HookSocket': (0, 0, LIFT), 'HookSocket_20A': (0, -TRAVEL, LIFT), 'HookSocket_20B': (0, TRAVEL, LIFT),
           'RailA': (HS, 0, 0), 'RailB': (-HS, 0, 0)}


def rig(lods):
    pivots = {'Bridge': ((0, 0, 0), None), 'Leg_W': ((-HS, 0, 0), 'Bridge'), 'Leg_E': ((HS, 0, 0), 'Bridge'),
              'Girder': ((0, 0, GZ), 'Bridge'), 'Trolley': ((0, 0, GZ + GH), 'Bridge'),
              'Ropes': ((0, 0, ROPES_TOP + 0.25), 'Trolley'), 'Head': ((0, 0, HEAD_TOP), 'Trolley'),
              'SpreaderEnd_A': ((0, -CPZ / 2, LIFT), 'Head'), 'SpreaderEnd_B': ((0, CPZ / 2, LIFT), 'Head')}
    root = K.empty(NAME, (0, 0, 0), size=2.0, display='ARROWS')
    nodes = {n: K.empty(n, pv, size=0.5) for n, (pv, _) in pivots.items()}
    for n, pos in SOCKETS.items():
        nodes[n] = K.empty(n, pos, size=0.4, display='CUBE')
    bpy.context.view_layer.update()
    for name, meshes in lods.items():
        for mesh in meshes:
            K.bake_into(mesh, nodes[name])
    bpy.context.view_layer.update()
    for n, (_, parent) in pivots.items():
        K.parent_keep_local(nodes[n], nodes[parent] if parent else root)
    for n in ('RailA', 'RailB'):
        K.parent_keep_local(nodes[n], root)
    for n in ('HookSocket', 'HookSocket_20A', 'HookSocket_20B'):
        K.parent_keep_local(nodes[n], nodes['Head'])
    bpy.context.view_layer.update()
    return root


def build_all():
    build_materials()
    return [build_leg('Leg_W', -HS, -1), build_leg('Leg_E', HS, 1), build_girder(), build_trolley(), build_ropes(),
            build_head(), build_spreader_end('SpreaderEnd_A', -1), build_spreader_end('SpreaderEnd_B', 1)]


def look(args):
    objs = build_all()
    legs = [objs[0], objs[1]]
    llo, lhi = L.bounds(legs)
    lods = build_lods(objs)
    levels = [[ls[k] for ls in lods.values()] for k in range(3)]
    hi = L.bounds(levels[0])[1]
    values = {'span': SPAN, 'rows': ROWS, 'row_pitch': PITCH, 'lane_width': LANE, 'tiers': TIERS,
              'lift_height': LIFT, 'girder_underside': GZ, 'gantry_length': float(lhi[1] - llo[1]),
              'trolley_x_min': ROW_X[0], 'trolley_x_max': ROW_X[-1], 'trolley_range': ROW_X[-1] - ROW_X[0],
              'spreader_corner_pitch_z': CPZ, 'spreader_corner_pitch_z_20': CPZ20, 'telescope_travel': TRAVEL,
              'highest_point': float(hi[2])}
    info = [f'rows (Unity x centres): ' + ', '.join(f'{x:+.3f}' for x in ROW_X),
            f'high-cube stack 5 x {HCH:.3f} = {TIERS * HCH:.3f} m; carried HC underside {LIFT - HCH:.3f} m over a '
            f'4-high HC stack top {4 * HCH:.3f} m',
            f'telescope: SpreaderEnd_A / _B move {TRAVEL:.4f} m along Unity local Z towards the centre for 20 ft']
    ok = L.check(NAME, {NAME: levels}, SOCKETS, values, info=info)
    if not args.no_render:
        ref = dict(size=(CW, CL, HCH), center=(0, 0, LIFT - HCH), color=(0.55, 0.14, 0.06))
        X = -HS
        man = KM.scale_figure(K.collection('LookExtras'), (X + 2.2, -9.0, 0.0), 0.5)
        man.scale = (L.PERSON_H / 1.78,) * 3
        box = L._box('Ground40', (CW, CL, CH), (-ROW_X[0], -2.0, 0.0), (0.10, 0.22, 0.36))
        model = levels[0]
        extras = [
            dict(name='bogie, buffer, scanner + 1.75 m person', loc=(X + 6.0, -14.5, 2.4), target=(X, -6.4, 1.3),
                 lens=30, objs=model + [man]),
            dict(name='row 1 container under the crane', loc=(X + 10.0, -22.0, 9.0), target=(-ROW_X[0], -2.0, 4.0),
                 lens=30, objs=model + [box, man]),
            dict(name='spreader 40 ft + headblock', loc=(6.5, -11.0, LIFT + 5.0), target=(0, -1.5, LIFT + 0.6), lens=30),
            dict(name='trolley on the girders', loc=(9.0, -10.0, GZ + GH + 7.0), target=(0, 0, GZ + GH + 1.2), lens=35),
            dict(name='cable reel, E-house side', loc=(X - 12.0, 8.0, 8.0), target=(X - 1.0, 2.0, 6.0), lens=30),
            dict(name='leg head, camera mast, ladder', loc=(HS + 7.0, -8.0, GZ + 5.0), target=(HS, 0, GZ + 1.5), lens=35),
        ]
        L.contact_sheet(NAME, levels[0], args.out, reference=ref, lods=levels[1:], extras=extras, quick=args.quick)
    return ok


UV_MARGIN = 0.002                       # island gap in UV units (FRACTION): the bake's bleed stays below half of it


def main():
    global OUT_DIR, BUILD_DIR
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    args = L.parse(L.add_args(ap))
    if args.baked:
        L.baked_main(NAME, args.out, BUILD_DIR, quick=args.quick)
        return
    if args.out:
        OUT_DIR = BUILD_DIR = args.out
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene)
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(BUILD_DIR, exist_ok=True)
    if args.look:
        ok = look(args)
        print(f'[{NAME}] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return

    objs = build_all()
    weights = {'Leg_W': 1.2, 'Leg_E': 1.2, 'Girder': 1.0, 'Trolley': 1.2, 'Ropes': 0.2, 'Head': 1.2,
               'SpreaderEnd_A': 1.2, 'SpreaderEnd_B': 1.2}
    K.atlas_unwrap(objs, margin=UV_MARGIN, weights=weights, margin_method='FRACTION')
    scene.world = bpy.data.worlds.new('BakeWorld')
    try:
        scene.world.light_settings.distance = 2.0
    except AttributeError:
        pass
    # the bake's bleed stays below half the island gap: each object's margin would paint over its neighbours
    paths = K.bake_texture_set(objs, OUT_DIR, NAME, args.bake, args.save,
                               margin=max(1, int(UV_MARGIN * args.bake / 2)))
    K.assign_single_material(objs, K.make_runtime_material(NAME, paths))
    lods = build_lods(objs)
    root = rig(lods)
    K.export_fbx(root, os.path.join(OUT_DIR, NAME + '.fbx'))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, NAME + '.blend'))
    print(f'[{NAME}] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
