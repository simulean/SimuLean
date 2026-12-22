"""
SimuLean asset: pick-to-light workstation -- the visual of a Picking Station: the order tote stands on the worktop, the
stock is in a shelf of bins facing the operator, a light under each bin shows what to take and how many, the operator
picks into the tote and confirms on the screen.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/picking_station.py -- [--variant g2p|putwall] [--bake 2048] [--save 1024]
            [--quick] [--cpu]

Outputs
    Assets/SimuLean.Unity/Art/Models/PickingStation/PickingStation.fbx   (+ 5 PNG maps)
    Tools/Blender/build/PickingStation.blend

Real-world reference: pick-to-light / kitting workstations of order-picking and line-feeding areas: an aluminium-
profile frame, a 1.7 x 0.7 m worktop at 0.90 m with the order tote's place marked on it, a shelf of 3 x 4 open-fronted
bins (0.38 x 0.50 m) behind it, a pick module (display and confirm button) on the rail under every bin, a terminal on
an arm, a light bar and a stack light.  1.8 x 1.4 m overall.
Library palette: natural aluminium, grey ESD mat, blue bins, graphite pick modules, orange accents.

Model frame (2026-11-02): authored front = -Y (the operator's side), flow along +X, +Z up; exported turned 180 deg
(station_parts.STATION_TURN), so Unity (x, y, z) = authored (x, z, y): front on Unity -Z, flow along Unity +X.  Origin
on the floor at the centre of the footprint.  Coordinates below are Unity ones (x along the flow, y up, z towards
the back).

Animation hierarchy (every name is a bare Transform with <name>_LOD0/1/2 meshes under it):
    PickingStation          root, on the floor at the footprint centre
    |- Body                 frame, worktop, bin shelf, terminal, light bar (static)
    |- PickLights           the pick modules' displays and buttons (their own renderers: a view can light them;
    |                       baked lit)
    |- Beacon / Lamp_*      stack light on the left upright (station_parts)
    |- Place_Occupant_Stand_0           the order tote's place on the worktop (0, 0.90, -0.33)
    |- StockSocket_0..11    the bins' floors, the centre of each bin, row by row from the bottom, left to right
    |                       (as seen from the front): x = -0.6 + 0.4 k, y = 0.956 / 1.306 / 1.656, z = 0.40;
    |                       a bin is 0.38 wide and 0.50 deep inside its walls
    '- Place_Staff_Work_0          where the operator stands (0, 0, -1.05)

Variants (same frame, profile, materials, light modules, beacon; sizes read from their spec files):

    --variant g2p      G2PStation (specs/G2PStation.json): goods-to-person put-to-light station on six tote legs.  The
                       front row's places are the heads of the scene's leg conveyors (not part of this model); the model
                       is the front frame and padded rail between the legs' ends and an operator platform (0.18), the
                       light curtains over PICK, PUT A and PUT B (a frame just above the tote rim, emitter at the front,
                       receiver at the back), the put modules at PUT A / PUT B, a pick display at PICK, a top beam on
                       four uprights with a task light, the screen behind PICK, side guards, the beacon.
        G2PStation                      root, on the floor under the middle of the front row
        |- Body                         everything static (the beacon's body included)
        |- PutLight_0 / PutLight_1      the light bars of the put modules at PUT A / PUT B (own renderers: a
        |                               reaction or view lights one)
        |- Beacon / Lamp_*              stack light on the left end upright (Beacon is a bare node)
        |- PreBatchA, StockSocket_0 (PUT A), SourceSocket (PICK), PreSource, StockSocket_1 (PUT B), PreBatchB
        |                               the front-row places, tote base (x -2.0 ... +2.0 at 0.80, 0.85, 0)
        '- Place_Staff_Work_0                  the operator on the platform (0, 0.18, -0.65)
    --variant putwall  PutWall (specs/PutWall.json): consolidation put wall, columns x rows of open cells, both faces
                       open; cell k = row * columns + column, columns along +X, bottom row first.
        PutWall                         root, on the floor at the centre of the footprint
        |- Body                         frame, partitions, shelves, light rails and modules, end panels, top cap
        |- PutLight_k                   the put light of cell k on the front (putter) shelf edge, under the cell
        |- CompleteLight_k              the order-complete light of cell k on the back (packer) shelf edge
        |                               (each light its own renderer at LOD0 / LOD1, none at LOD2)
        '- StockSocket_k                the floor of cell k at its centre
"""

import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_materials as M              # noqa: E402
from simulean_kit import Part, finish       # noqa: E402
import station_parts as SP                  # noqa: E402

HX = 0.85                        # half length of the worktop and the shelf
Y0, Y1 = -0.70, 0.00             # worktop front, back
SY0, SY1 = 0.10, 0.70            # bin shelf front, back
TOP_Z = 0.90                     # worktop surface
UP_Z = 2.05                      # uprights top
PR = 0.0225                      # 45 mm profile half size
LEVELS = (0.95, 1.30, 1.65)      # bin floors (underside)
BIN_N, BIN_W, BIN_P, BIN_D = 4, 0.38, 0.40, 0.50   # bins per level, width, pitch, depth
BIN_T = 0.006                    # wall
BIN_Y0 = SY0 + 0.05              # bin front
TOTE = (0.0, -0.33)              # the order tote's place (x, y)
BEACON_BASE = (-HX + PR, SY1 - PR, UP_Z)

MATS = {}


def build_materials():
    MATS.update({
        'Alu': M.dark_steel('Alu', color=(0.55, 0.56, 0.57), rough=0.35, metal=0.9),
        'Mat': M.plastic('Mat', color=(0.16, 0.20, 0.21), rough=0.85, grain=0.15),
        'Edge': M.plastic('Edge', color=(0.02, 0.02, 0.022), rough=0.6),
        'Panel': M.paint('Panel', (0.62, 0.63, 0.61), rough=0.42, wear=0.25, dirt=0.6),
        'Frame': M.paint('Frame', (0.028, 0.030, 0.033), rough=0.45, wear=0.4),
        'Orange': M.paint('Orange', (0.85, 0.20, 0.01), rough=0.32, wear=0.35),
        'Yellow': M.paint('Yellow', (0.95, 0.70, 0.02), rough=0.4, wear=0.2),
        'Bin': M.plastic('Bin', color=(0.03, 0.12, 0.40), rough=0.5),
        'Light': M.lens('Light', (0.92, 0.95, 1.0)),
        'Screen': M.lens('Screen', (0.10, 0.25, 0.40)),
        'Digits': M.lens('Digits', (1.00, 0.08, 0.02)),
        'Button': M.lens('Button', (0.10, 0.85, 0.30)),
        'Black': M.plastic('Black'),
    })
    MATS.update(SP.beacon_materials(M))


def mk(name, fn, bevel=0.003, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    return ob


def profile(p, a, b, mat='Alu'):
    """45 mm aluminium profile between two points along one axis."""
    lo = tuple(min(a[i], b[i]) - (PR if a[i] == b[i] else 0.0) for i in range(3))
    hi = tuple(max(a[i], b[i]) + (PR if a[i] == b[i] else 0.0) for i in range(3))
    p.box_minmax(lo, hi, mat)


def bin_x(k):
    """Centre x of bin column k (0 = left as seen from the front, -X)."""
    return (k - (BIN_N - 1) / 2) * BIN_P


def frame(p):
    xs = (-HX + PR, HX - PR)
    for x in xs:
        for y, top in ((Y0 + PR + 0.04, TOP_Z - 0.04), (SY0 + PR, UP_Z), (SY1 - PR, UP_Z)):
            profile(p, (x, y, 0.03), (x, y, top))
            p.cylinder((x, y, 0.0), (x, y, 0.03), 0.025, 'Black', n=10)
        profile(p, (x, Y0 + PR + 0.04, 0.20), (x, SY1 - PR, 0.20))                          # side rails
        profile(p, (x, Y0 + PR + 0.04, TOP_Z - 0.06), (x, SY0 + PR, TOP_Z - 0.06))
        profile(p, (x, SY0 + PR, UP_Z - PR), (x, SY1 - PR, UP_Z - PR))
        for z in LEVELS:
            profile(p, (x, SY0 + PR, z - PR), (x, SY1 - PR, z - PR))                       # shelf side beams
    for y in (Y0 + PR + 0.04, SY0 + PR, SY1 - PR):
        profile(p, (xs[0], y, 0.20), (xs[1], y, 0.20))
    for y in (SY0 + PR, SY1 - PR):
        profile(p, (xs[0], y, UP_Z - PR), (xs[1], y, UP_Z - PR))
        for z in LEVELS:
            profile(p, (xs[0], y, z - PR), (xs[1], y, z - PR))                             # shelf beams
    p.box_minmax((xs[0] + PR, Y0 + 0.08, 0.22), (xs[1] - PR, SY1 - 0.05, 0.24), 'Panel')   # lower shelf
    # shelf decks (perforated panels in the bake: a plain panel)
    for z in LEVELS:
        p.box_minmax((xs[0] + PR, SY0 + 2 * PR, z - 0.004), (xs[1] - PR, SY1 - 2 * PR, z), 'Panel')
    # back panel of the shelf
    p.box_minmax((xs[0] + PR, SY1 - PR - 0.005, LEVELS[0]), (xs[1] - PR, SY1 - PR, UP_Z - 2 * PR), 'Panel')
    # light bar over the worktop on two arms
    for x in (-0.55, 0.55):
        profile(p, (x, SY0 + PR, UP_Z - PR), (x, Y0 + 0.25, UP_Z - PR))
    p.box_minmax((-0.62, Y0 + 0.19, UP_Z - 2 * PR - 0.04), (0.62, Y0 + 0.29, UP_Z - 2 * PR), 'Alu')
    p.box_minmax((-0.60, Y0 + 0.20, UP_Z - 2 * PR - 0.043), (0.60, Y0 + 0.28, UP_Z - 2 * PR - 0.04), 'Light')


def worktop(p):
    p.box_minmax((-HX, Y0, TOP_Z - 0.04), (HX, Y1, TOP_Z - 0.004), 'Panel')
    p.box_minmax((-HX + 0.01, Y0 + 0.01, TOP_Z - 0.004), (HX - 0.01, Y1 - 0.02, TOP_Z), 'Mat')
    p.box_minmax((-HX, Y0 - 0.006, TOP_Z - 0.04), (HX, Y0, TOP_Z), 'Edge')
    # the tote's place: yellow corner marks on the mat (600 x 400)
    tx, ty = TOTE
    hw, hd, a, w = 0.31, 0.21, 0.08, 0.012
    for sx in (-1, 1):
        for sy in (-1, 1):
            cx, cy = tx + sx * hw, ty + sy * hd
            p.box_minmax((min(cx, cx - sx * a), cy - w / 2, TOP_Z), (max(cx, cx - sx * a), cy + w / 2, TOP_Z + 0.001),
                         'Yellow')
            p.box_minmax((cx - w / 2, min(cy, cy - sy * a), TOP_Z), (cx + w / 2, max(cy, cy - sy * a), TOP_Z + 0.001),
                         'Yellow')
    # confirm push button box at the front right
    p.box_minmax((0.52, Y0 + 0.04, TOP_Z), (0.66, Y0 + 0.16, TOP_Z + 0.05), 'Frame')
    p.cylinder((0.59, Y0 + 0.10, TOP_Z + 0.05), (0.59, Y0 + 0.10, TOP_Z + 0.065), 0.035, 'Orange', n=18)


def bins(p):
    """Open-fronted bins on the shelf levels, with a label card on each front."""
    for z in LEVELS:
        for k in range(BIN_N):
            x0, x1 = bin_x(k) - BIN_W / 2, bin_x(k) + BIN_W / 2
            yf, yb = BIN_Y0, BIN_Y0 + BIN_D
            t, h = BIN_T, 0.22
            p.box_minmax((x0, yf, z), (x1, yb, z + t), 'Bin')                    # floor
            p.box_minmax((x0, yb - t, z), (x1, yb, z + h), 'Bin')                # back
            p.box_minmax((x0, yf, z), (x1, yf + t, z + 0.09), 'Bin')             # low front (open grip)
            for x in (x0, x1 - t):
                p.box_minmax((x, yf, z), (x + t, yb, z + 0.09), 'Bin')            # sides: low at the front...
                p.box_minmax((x, yf + 0.18, z + 0.09), (x + t, yb, z + h), 'Bin')   # ...full at the back
            p.box_minmax((x0 + 0.10, yf - 0.002, z + 0.025), (x1 - 0.10, yf, z + 0.07), 'Panel')   # label


def pick_rails(p):
    """The rail under each level that carries the pick modules (the modules' bodies; their lit faces are
    PickLights)."""
    for z in LEVELS:
        zr = z - 2 * PR - 0.03
        p.box_minmax((-HX + 2 * PR, SY0 - 0.01, zr), (HX - 2 * PR, SY0 + 0.01, zr + 0.05), 'Alu')
        for k in range(BIN_N):
            x = bin_x(k)
            p.box_minmax((x - 0.07, SY0 - 0.045, zr), (x + 0.07, SY0 - 0.01, zr + 0.05), 'Frame')


def terminal(p):
    x = HX - PR
    p.box_minmax((x - 0.02, Y0 + 0.30, 1.32), (x + 0.02, SY0 + PR, 1.36), 'Alu')                # arm
    p.box_minmax((x - 0.20, Y0 + 0.26, 1.20), (x + 0.10, Y0 + 0.30, 1.42), 'Black')
    p.box_minmax((x - 0.185, Y0 + 0.256, 1.215), (x + 0.085, Y0 + 0.26, 1.405), 'Screen')
    # hand scanner in a holster on the left front leg
    hx, hy = -HX + PR, Y0 + PR + 0.04
    p.box_minmax((hx - 0.05, hy - PR - 0.05, TOP_Z - 0.20), (hx + 0.05, hy - PR, TOP_Z - 0.06), 'Black')
    p.box_minmax((hx - 0.03, hy - PR - 0.04, TOP_Z - 0.16), (hx + 0.03, hy - PR - 0.01, TOP_Z - 0.02), 'Yellow')


def build_body():
    def f(p):
        frame(p)
        worktop(p)
        bins(p)
        pick_rails(p)
        terminal(p)
    return mk('Body', f)


def build_pick_lights():
    def f(p):
        for z in LEVELS:
            zr = z - 2 * PR - 0.03
            for k in range(BIN_N):
                x = bin_x(k)
                yf = SY0 - 0.045
                p.box_minmax((x - 0.060, yf - 0.003, zr + 0.012), (x - 0.005, yf, zr + 0.040), 'Digits')
                p.cylinder((x + 0.035, yf, zr + 0.025), (x + 0.035, yf - 0.008, zr + 0.025), 0.014, 'Button', n=14)
    return mk('PickLights', f, bevel=0.001)


def build_station():
    build_materials()
    objs = [build_body(), build_pick_lights()]
    bo, lamps, _ = SP.build_beacon(MATS, BEACON_BASE, post=0.10, size=1.0)
    return objs + SP.name_beacon(bo, lamps)


def stock_sockets():
    out = {}
    for lv, z in enumerate(LEVELS):
        for k in range(BIN_N):
            out[f'StockSocket_{lv * BIN_N + k}'] = ((bin_x(k), BIN_Y0 + BIN_D / 2, z + BIN_T), 'PickingStation')
    return out


LOD_PLAN = {'Body': (0.40, 0.14), 'PickLights': (0.5, 0.25), **SP.BEACON_LODS}
TEXEL_WEIGHTS = {'Body': 1.0, 'PickLights': 2.0, 'Beacon': 2.0}
NODES = {'Body': ((0, 0, 0), 'PickingStation'),
         'PickLights': ((0, SY0, LEVELS[0]), 'PickingStation'),
         **SP.beacon_nodes(BEACON_BASE, 'PickingStation'),
         'Place_Occupant_Stand_0': ((TOTE[0], TOTE[1], TOP_Z), 'PickingStation'),
         **stock_sockets(),
         'Place_Staff_Work_0': ((0.0, Y0 - 0.35, 0.0), 'PickingStation')}


def build_preview():
    return build_station()


# =============================================================================
# Variants (--variant g2p | putwall): the same station frame, profile, materials, light modules and beacon,
# parameterised from their spec files (specs/G2PStation.json, specs/PutWall.json).  Coordinates below are
# authored ones: x along the flow, y towards the back (front = -y, the operator), z up; with the station turn
# a point (x, y, z) lands at Unity (x, z, y).
# =============================================================================

import re                                   # noqa: E402
from mathutils import Vector as V           # noqa: E402
import simulean_kit as K                    # noqa: E402
import bpy                                  # noqa: E402
import simulean_look as L                   # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import join, rrect        # noqa: E402

G2P = 'G2PStation'
PUTWALL = 'PutWall'
TOTE_SPEC = 'SmallLoadCarrier_600x400x280'            # the fulfilment tote (warehouse_load_units)
G2P_PLACES = ('PreBatchA', 'StockSocket_0', 'SourceSocket', 'PreSource', 'StockSocket_1', 'PreBatchB')
PLATFORM_BEHIND = 0.45           # the platform ends this far behind the operator (design a.2, fire lane F1)


def tote_size():
    """(length, width, height) of the fulfilment tote: its spec when the tote has one, else its library name."""
    spec = L.load_spec(TOTE_SPEC, required=False)
    if spec:
        return tuple(spec['values'][k][0] for k in ('length', 'width', 'height'))
    return tuple(int(v) / 1000.0 for v in re.findall(r'\d+', TOTE_SPEC))


def variant_materials(accent):
    build_materials()
    MATS.update({
        'Tread': M.tread_plate('Tread'),
        'Hazard': M.paint('Hazard', None, rough=0.4, wear=1.2,
                          color_fn=M.hazard_fn((0.95, 0.70, 0.02), width=0.05, axis=('x', 'z'))),
        'HazardY': M.paint('HazardY', None, rough=0.4, wear=1.2,
                           color_fn=M.hazard_fn((0.95, 0.70, 0.02), width=0.05, axis=('y', 'z'))),
        'Accent': M.paint('Accent', accent, rough=0.38, wear=0.3),
        'Rubber': M.rubber('Rubber'),
        'MatRubber': M.paint('MatRubber', (0.03, 0.03, 0.032), rough=0.9, wear=0.0, dirt=0.15),
        'Red': M.paint('Red', (0.60, 0.02, 0.015), rough=0.3, wear=0.1),
        'PutLens': M.lens('PutLens', (0.15, 0.95, 0.35), emit=0.5),
        'DoneLens': M.lens('DoneLens', (0.15, 0.45, 1.00), emit=0.5),
        'Curtain': M.lens('Curtain', (1.00, 0.10, 0.04), emit=0.6),
        'Label': M.paint('Label', (0.80, 0.80, 0.76), rough=0.6, wear=0.1, dirt=0.3),
    })


def rail(p, x0, x1, y, z, w, h, r, mat):
    """Rounded bar along x (centre y, z; w deep, h high, edge radius r)."""
    p.sweep([(x0, y, z), (x1, y, z)], rrect(w, h, r, 3), mat, side=(0, 1, 0))


# -----------------------------------------------------------------------------
# G2P station: six front-row places (the legs' heads, drawn by the scene's conveyors), an operator platform,
# put lights at PUT A / PUT B, light curtains over PICK, PUT A, PUT B, a screen behind PICK, a top beam with a
# task light, the beacon.
# -----------------------------------------------------------------------------

def g2p_params():
    s = L.load_spec(G2P)
    places = [L.socket(G2P, n) for n in G2P_PLACES]
    staff = L.socket(G2P, 'Place_Staff_Work_0')
    tl, tw, th = tote_size()
    hw = s['size'][0] / 2
    lane = L.value(G2P, 'lane_width')
    g = dict(xs=[p[0] for p in places], base=places[0][1], plat=L.value(G2P, 'platform_height'),
             staff=(staff[0], staff[2], staff[1]), hw=hw, lane=lane, tote=(tl, tw, th),
             leg_end=-L.value(G2P, 'leg_end'),                    # the legs end this far in front of the places
             back=staff[2] - PLATFORM_BEHIND)                     # the platform's aisle edge
    g['fy0'], g['fy1'] = g['leg_end'] - 2 * PR, g['leg_end']     # the front frame (one profile), platform to legs
    g['rim'] = g['base'] + th
    g['top'] = s['size'][1]
    g['screen_back'] = g['back'] + s['size'][2]
    return g


def g2p_platform(p, g):
    hw, y0, y1, h = g['hw'], g['back'], g['fy0'], g['plat']
    t = 0.008
    p.box_minmax((-hw, y0, h - t), (hw, y1, h), 'Tread')                                   # chequer deck
    for ya, yb in ((y0, y0 + 0.05), (y1 - 0.05, y1)):                                      # long channels
        p.box_minmax((-hw + 0.01, ya, 0.025), (hw - 0.01, yb, h - t), 'Frame')
    for x in (-hw + 0.01, -0.8, 0.8, hw - 0.06):                                          # cross channels / ends
        p.box_minmax((x, y0 + 0.05, 0.025), (x + 0.05, y1 - 0.05, h - t), 'Frame')
    for x in (-hw + 0.08, -1.2, 0.0, 1.2, hw - 0.08):                                     # adjustable feet
        for y in (y0 + 0.08, y1 - 0.08):
            p.cylinder((x, y, 0.0), (x, y, 0.012), 0.035, 'Black', n=12)
            p.cylinder((x, y, 0.012), (x, y, 0.03), 0.012, 'Alu', n=8)
    # safety nosing on the aisle edge and both ends (the operator steps up there)
    p.box_minmax((-hw, y0 - 0.004, h - 0.05), (hw, y0 + 0.03, h + 0.0005), 'Hazard')
    for sx in (-1, 1):
        x = sx * hw
        p.box_minmax((min(x, x - sx * 0.03), y0, h - 0.05), (max(x, x - sx * 0.03), y1, h + 0.0005), 'HazardY')
    # anti-fatigue mat where the operator steps between PUT A and PUT B
    sx0 = g['xs'][1] - 0.45
    p.box_minmax((sx0, y0 + 0.07, h), (-sx0, y1 - 0.05, h + 0.001), 'MatRubber')


def g2p_front(p, g):
    """Front frame between the platform and the legs' ends: posts, fascia, the padded front rail, the e-stop."""
    hw, f0, f1 = g['hw'], g['fy0'], g['fy1']
    xs = g['xs']
    bounds = [(xs[i] + xs[i + 1]) / 2 for i in range(len(xs) - 1)]
    posts = [-hw + PR] + bounds + [hw - PR]
    yc = (f0 + f1) / 2
    for x in posts:
        profile(p, (x, yc, 0.02), (x, yc, g['base'] - 0.06))
        p.cylinder((x, yc, 0.0), (x, yc, 0.02), 0.025, 'Black', n=10)
    profile(p, (-hw + PR, yc, 0.10), (hw - PR, yc, 0.10))
    profile(p, (-hw + PR, yc, g['base'] - 0.06), (hw - PR, yc, g['base'] - 0.06))
    # fascia panels above the platform, a zone-colour band under the rail
    for a, b in zip(posts[:-1], posts[1:]):
        p.box_minmax((a + PR, f0 - 0.004, g['plat'] + 0.01), (b - PR, f0 + 0.002, g['base'] - 0.085), 'Panel')
        p.box_minmax((a + PR, f0 - 0.006, g['base'] - 0.16), (b - PR, f0 - 0.004, g['base'] - 0.12), 'Accent')
    # padded front rail: an aluminium ledge with a black bumper on its face
    zr = g['base'] - 0.01
    rail(p, -hw, hw, yc - 0.01, zr, 0.06, 0.05, 0.012, 'Alu')
    rail(p, -hw + 0.01, hw - 0.01, f0 - 0.012, zr - 0.004, 0.02, 0.03, 0.008, 'Rubber')
    # place labels on the fascia, one per front-row place
    for x in xs:
        p.box_minmax((x - 0.10, f0 - 0.007, g['base'] - 0.30), (x + 0.10, f0 - 0.004, g['base'] - 0.22), 'Label')
    # e-stop on the rail between PICK and the source pre-place
    ex = (xs[2] + xs[3]) / 2
    z1 = zr + 0.025
    p.box_minmax((ex - 0.05, f0 - 0.03, z1), (ex + 0.05, f1 - 0.01, z1 + 0.07), 'Yellow')
    p.cylinder((ex, (f0 + f1) / 2 - 0.02, z1 + 0.07), (ex, (f0 + f1) / 2 - 0.02, z1 + 0.09), 0.022, 'Red', n=16)


def light_module(p, x, y, z, w, digits=True):
    """A put-light / pick module sitting on a rail at (x, y, z) facing -y: graphite housing, digit window, the lens
    seat (the lens itself is its own node)."""
    p.box_minmax((x - w / 2, y - 0.035, z), (x + w / 2, y + 0.035, z + 0.065), 'Frame')
    p.box_minmax((x - w / 2 + 0.01, y - 0.037, z + 0.012), (x + w / 2 - 0.01, y - 0.035, z + 0.055), 'Edge')
    if digits:
        p.box_minmax((x - w / 2 + 0.02, y - 0.039, z + 0.02), (x - w / 2 + 0.09, y - 0.037, z + 0.047), 'Digits')
        p.cylinder((x + w / 2 - 0.04, y - 0.037, z + 0.034), (x + w / 2 - 0.04, y - 0.05, z + 0.034), 0.014,
                   'Button', n=14)


def g2p_lens(g, k):
    """PutLight_k: the light bar of the put module at PUT A (k 0) / PUT B (k 1): its front window and top strip."""
    x = g['xs'][1] if k == 0 else g['xs'][4]
    y = (g['fy0'] + g['fy1']) / 2 - 0.01
    z = g['base'] + 0.015
    p = Part(f'PutLight_{k}')
    p.box_minmax((x - 0.09, y - 0.040, z + 0.016), (x + 0.07, y - 0.037, z + 0.051), 'PutLens')
    p.box_minmax((x - 0.17, y - 0.025, z + 0.065), (x + 0.13, y + 0.025, z + 0.068), 'PutLens')
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    return ob, (x, y, z + 0.04)


def g2p_curtain(p, g, x):
    """Light curtain over the tote opening at place x: posts on the front rail, a frame just above the tote rim
    with an emitter bar at the front and a receiver bar at the back."""
    tl, tw, _ = g['tote']
    hx = tl / 2 + 0.06                       # frame half length
    yb = tw / 2 + 0.07                       # back bar
    yf = (g['fy0'] + g['fy1']) / 2
    z0, z1 = g['base'] + 0.02, g['rim'] + 0.04
    for sx in (-1, 1):
        p.box_minmax((x + sx * hx - 0.0125, yf - 0.0125, z0), (x + sx * hx + 0.0125, yf + 0.0125, z1 + 0.03), 'Alu')
        p.box_minmax((x + sx * hx - 0.0125, yf, z1), (x + sx * hx + 0.0125, yb, z1 + 0.025), 'Alu')       # side bar
    for y, face in ((yf, 1), (yb, -1)):
        p.box_minmax((x - hx + 0.0125, y - 0.016, z1 - 0.005), (x + hx - 0.0125, y + 0.016, z1 + 0.03), 'Black')
        yl = y + face * 0.016
        p.box_minmax((x - hx + 0.03, min(yl, yl + face * 0.002), z1 + 0.002),
                     (x + hx - 0.03, max(yl, yl + face * 0.002), z1 + 0.022), 'Curtain')
        for sx in (-1, 1):                                                   # end caps
            p.box_minmax((x + sx * (hx - 0.0125) - 0.012, y - 0.02, z1 - 0.008),
                         (x + sx * (hx - 0.0125) + 0.012, y + 0.02, z1 + 0.034), 'Frame')


def g2p_gantry(p, g):
    """End uprights and the posts beside the pre-places carry the top beam: task light, screen arm, beacon
    bracket, scanner holster."""
    hw, f0, f1, top = g['hw'], g['fy0'], g['fy1'], g['top']
    xs = g['xs']
    yc = (f0 + f1) / 2
    zb = top - 0.04                                                          # 80 mm top beam, its top = the top
    for x in (-hw + PR, (xs[0] + xs[1]) / 2, (xs[4] + xs[5]) / 2, hw - PR):
        profile(p, (x, yc, g['base'] - 0.04), (x, yc, zb - 0.04))
    for x in (-hw + PR, hw - PR):
        profile(p, (x, yc, 0.02), (x, yc, g['base'] - 0.04))
    p.box_minmax((-hw, f0, zb - 0.04), (hw, f1, zb + 0.04), 'Alu')                     # 80 x 40 beam
    p.box_minmax((-hw + 0.003, f0 - 0.001, zb - 0.012), (hw - 0.003, f1 + 0.001, zb + 0.012), 'Edge')  # slots
    for x in (-hw, hw - 0.003):
        p.box_minmax((x, f0, zb - 0.04), (x + 0.003, f1, zb + 0.04), 'Black')           # end caps
    # task light on two arms behind the beam, over the places
    for x in (-1.6, 1.6):
        p.box_minmax((x - 0.02, f1, zb - 0.02), (x + 0.02, f1 + 0.36, zb + 0.02), 'Alu')
    p.box_minmax((-2.0, f1 + 0.24, zb - 0.055), (2.0, f1 + 0.36, zb - 0.02), 'Alu')
    p.box_minmax((-1.98, f1 + 0.25, zb - 0.058), (1.98, f1 + 0.35, zb - 0.055), 'Light')
    # screen behind PICK on an arm from the beam
    sx = xs[2]
    ys = g['screen_back'] - 0.04
    p.cylinder((sx, f1, zb), (sx, ys, zb), 0.02, 'Alu', n=10)
    p.cylinder((sx, ys, zb + 0.02), (sx, ys, top - 0.36), 0.02, 'Alu', n=10)
    zs = top - 0.52                                                           # screen centre
    p.box_minmax((sx - 0.05, ys - 0.02, zs - 0.05), (sx + 0.05, ys + 0.02, top - 0.34), 'Black')       # VESA
    p.box_minmax((sx - 0.27, ys - 0.05, zs - 0.17), (sx + 0.27, ys - 0.02, zs + 0.17), 'Black')
    p.box_minmax((sx - 0.255, ys - 0.052, zs - 0.155), (sx + 0.255, ys - 0.05, zs + 0.155), 'Screen')
    # side guards at both ends, over the outer legs: a framed panel cantilevered from the end upright
    yg = g['screen_back'] - 0.03
    for sx in (-1, 1):
        xa, xb = sorted((sx * hw, sx * (hw - 0.024)))
        p.box_minmax((xa, yg - 0.025, g['base'] + 0.075), (xb, yg, 1.595), 'Alu')                  # back edge
        for z in (g['base'] + 0.05, 1.62 - 0.025):
            p.box_minmax((xa, f1, z), (xb, yg, z + 0.025), 'Alu')                                 # rails
        xa, xb = sorted((sx * (hw - 0.008), sx * (hw - 0.012)))
        p.box_minmax((xa, f1, g['base'] + 0.075), (xb, yg - 0.025, 1.595), 'Panel')
        p.box_minmax((xa - 0.001, f1 + 0.05, 1.40), (xb + 0.001, yg - 0.07, 1.44), 'Accent')
    # scanner holster on the right end upright
    hx = hw - PR
    p.box_minmax((hx - 0.05, f0 - 0.06, 1.12), (hx + 0.02, f0, 1.26), 'Black')
    p.box_minmax((hx - 0.035, f0 - 0.05, 1.16), (hx + 0.005, f0 - 0.015, 1.32), 'Yellow')
    # beacon bracket on the left end upright
    bx, by, bz = g['beacon']
    p.box_minmax((-hw + 0.005, by - 0.04, bz - 0.006), (bx + 0.04, f0, bz), 'Frame')


def build_g2p():
    g = G2P_G
    variant_materials((0.05, 0.38, 0.12))

    def body(p):
        g2p_platform(p, g)
        g2p_front(p, g)
        ym, zm = (g['fy0'] + g['fy1']) / 2 - 0.01, g['base'] + 0.015
        for x in (g['xs'][1], g['xs'][4]):
            light_module(p, x - 0.02, ym, zm, 0.34)
            p.box_minmax((x - 0.17, ym - 0.025, zm + 0.065), (x + 0.13, ym + 0.025, zm + 0.0655), 'Edge')   # lens seat
        light_module(p, g['xs'][2], (g['fy0'] + g['fy1']) / 2 - 0.01, g['base'] + 0.015, 0.22)   # pick display
        for k in (1, 2, 4):
            g2p_curtain(p, g, g['xs'][k])
        g2p_gantry(p, g)
    ob = mk('Body', body)
    bo, lamps, _ = SP.build_beacon(MATS, g['beacon'], post=0.04, size=1.0)
    ob = join([ob, bo], 'Body')
    lights = [g2p_lens(g, k) for k in (0, 1)]
    G2P_G['light_pivots'] = {f'PutLight_{k}': piv for k, (_, piv) in enumerate(lights)}
    objs = [ob] + [o for o, _ in lights]
    for node, o in lamps.items():
        o.name = o.data.name = node
    return objs + list(lamps.values())


def g2p_proxies():
    """Body LOD2: a box per main mass (decimation cannot take the many small parts below ~700 triangles)."""
    g = G2P_G
    hw, f0, f1, top, b = g['hw'], g['fy0'], g['fy1'], g['top'], g['base']
    xs = g['xs']
    p = Part('Body_Proxy2', bevel=False)
    p.box_minmax((-hw, g['back'], 0.0), (hw, f0, g['plat']), 'Tread')                       # platform
    p.box_minmax((-hw, f0, 0.0), (hw, f1, b + 0.015), 'Panel')                             # front frame + rail
    for x in (-hw + PR, (xs[0] + xs[1]) / 2, (xs[4] + xs[5]) / 2, hw - PR):
        p.box_minmax((x - PR, f0, b), (x + PR, f1, top - 0.08), 'Alu')                    # uprights
    p.box_minmax((-hw, f0, top - 0.08), (hw, f1, top), 'Alu')                              # top beam
    p.box_minmax((-2.0, f1 + 0.24, top - 0.095), (2.0, f1 + 0.36, top - 0.06), 'Light')   # task light
    ys = g['screen_back'] - 0.04
    p.box_minmax((xs[2] - 0.27, ys - 0.05, top - 0.69), (xs[2] + 0.27, ys + 0.02, top - 0.35), 'Screen')
    p.box_minmax((xs[2] - 0.02, ys - 0.02, top - 0.35), (xs[2] + 0.02, ys + 0.02, top - 0.04), 'Alu')
    hx, yb, z1 = g['tote'][0] / 2 + 0.06, g['tote'][1] / 2 + 0.07, g['rim'] + 0.04
    for k in (1, 2, 4):
        x = xs[k]
        p.box_minmax((x - hx, f0 + 0.005, z1 - 0.005), (x + hx, f1 - 0.005, z1 + 0.03), 'Black')
        p.box_minmax((x - hx, yb - 0.016, z1 - 0.005), (x + hx, yb + 0.016, z1 + 0.03), 'Black')
        for sx in (-1, 1):
            p.box_minmax((x + sx * hx - 0.0125, f1, z1), (x + sx * hx + 0.0125, yb, z1 + 0.025), 'Alu')
            p.box_minmax((x + sx * hx - 0.0125, f0 + 0.005, b + 0.015), (x + sx * hx + 0.0125, f1 - 0.005, z1),
                         'Alu')
    for sx in (-1, 1):                                                                      # side guards
        xa, xb = sorted((sx * hw, sx * (hw - 0.024)))
        p.box_minmax((xa, f1, b + 0.05), (xb, g['screen_back'] - 0.03, 1.62), 'Panel')
    bx, by, bz = g['beacon']
    p.box_minmax((bx - 0.035, by - 0.035, bz), (bx + 0.035, by + 0.035, bz + 0.07), 'BeaconBody')
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    return {('Body', 2): ob}


def g2p_nodes(g):
    nodes = {'Body': ((0, 0, 0), G2P)}
    for k in (0, 1):
        x = g['xs'][1] if k == 0 else g['xs'][4]
        nodes[f'PutLight_{k}'] = ((x, (g['fy0'] + g['fy1']) / 2 - 0.05, g['base'] + 0.055), G2P)
    nodes['Beacon'] = (g['beacon'], G2P)
    for lamp in ('Lamp_Green', 'Lamp_Amber', 'Lamp_Red'):
        nodes[lamp] = (g['beacon'], 'Beacon')
    for n, x in zip(G2P_PLACES, g['xs']):
        nodes[n] = ((x, 0.0, g['base']), G2P)
    nodes['Place_Staff_Work_0'] = (g['staff'][0], g['staff'][1], g['plat']), G2P
    return nodes


# -- --look props: totes on the six places, a figure on the platform, stubs of the six legs ----------------------

def preview_tote(name, x, y, z, mats):
    tl, tw, th = tote_size()

    def ring(w, l, r, h):
        return [V((x + a, y + b, z + h)) for a, b in rrect(l, w, r, 3)]
    p = Part(name)
    p.loft([ring(tw - 0.02, tl - 0.02, 0.02, 0.0), ring(tw - 0.004, tl - 0.004, 0.025, 0.012),
            ring(tw, tl, 0.028, th - 0.02), ring(tw + 0.004, tl + 0.004, 0.03, th - 0.018),
            ring(tw + 0.004, tl + 0.004, 0.03, th), ring(tw - 0.03, tl - 0.03, 0.02, th),
            ring(tw - 0.044, tl - 0.044, 0.016, 0.016)], 'PvTote')
    ob = p.build(mats)
    finish(ob, 0.0, 1, 40, 40)
    return ob


def preview_mats():
    return {'PvTote': M.plastic('PvTote', color=(0.20, 0.24, 0.29), rough=0.5),
            'PvConv': M.dark_steel('PvConv', color=(0.30, 0.31, 0.32), rough=0.4, metal=0.8),
            'PvRoll': M.dark_steel('PvRoll', color=(0.55, 0.56, 0.57), rough=0.3, metal=0.9),
            'PvKraft': M.paint('PvKraft', (0.42, 0.27, 0.13), rough=0.8, wear=0.0, dirt=0.3),
            'PvPiece': M.plastic('PvPiece', color=(0.60, 0.08, 0.06), rough=0.5),
            'PvPiece2': M.plastic('PvPiece2', color=(0.05, 0.25, 0.55), rough=0.5)}


def g2p_props(g):
    mats = preview_mats()
    props = []
    names = ('Pv_BatchNextA', 'Pv_BatchA', 'Pv_Source', 'Pv_SourceNext', 'Pv_BatchB', 'Pv_BatchNextB')
    for n, x in zip(names, g['xs']):
        props.append(preview_tote(n, x, 0.0, g['base'], mats))
    # pieces: in the source and in the two order totes
    pc = Part('Pv_Pieces')
    for x, k in ((g['xs'][2], 4), (g['xs'][1], 2), (g['xs'][4], 3)):
        for i in range(k):
            cx, cy = x - 0.18 + 0.12 * i, (-0.06 if i % 2 else 0.07)
            pc.box_minmax((cx - 0.05, cy - 0.06, g['base'] + 0.016), (cx + 0.05, cy + 0.06, g['base'] + 0.11),
                          'PvPiece' if i % 2 else 'PvPiece2')
    po = pc.build(mats)
    finish(po, 0.006, 2, 40, 40, check=False)
    props.append(po)
    # stubs of the six legs (the scene's roller conveyors), 1.6 m of each
    cv = Part('Pv_Legs')
    lane = g['lane']
    for x in g['xs']:
        y0, y1 = g['leg_end'], g['leg_end'] + 1.6
        for sx in (-1, 1):
            cv.box_minmax((x + sx * lane / 2 - (0.055 if sx > 0 else 0), y0, g['base'] - 0.14),
                          (x + sx * lane / 2 + (0.0 if sx > 0 else 0.055), y1, g['base'] + 0.03), 'PvConv')
            cv.box_minmax((x + sx * (lane / 2 - 0.04) - 0.02, y1 - 0.3, 0.0), (x + sx * (lane / 2 - 0.04) + 0.02,
                          y1 - 0.26, g['base'] - 0.14), 'PvConv')
            cv.box_minmax((x + sx * (lane / 2 - 0.04) - 0.02, y0 + 0.2, 0.0), (x + sx * (lane / 2 - 0.04) + 0.02,
                          y0 + 0.24, g['base'] - 0.14), 'PvConv')
        yr = y0 + 0.04
        while yr < y1:
            cv.cylinder((x - lane / 2 + 0.055, yr, g['base'] - 0.025), (x + lane / 2 - 0.055, yr, g['base'] - 0.025),
                        0.025, 'PvRoll', n=8)
            yr += 0.075
    co = cv.build(mats)
    finish(co, 0.0, 1, 40, 40, check=False)
    props.append(co)
    coll = K.collection('LookExtras')
    fig = KM.scale_figure(coll, (g['staff'][0], g['staff'][1], g['plat'] + 0.001), 0.0)
    fig.scale = (L.PERSON_H / 1.78,) * 3
    props.append(fig)
    return props


def g2p_preview(lods):
    g = G2P_G
    lod0 = [ls[0] for ls in lods.values()]
    props = g2p_props(g)
    use = lod0 + props
    body = lods['Body'][0]
    co = L.world_coords([body])
    deck = co[(co[:, 1] < g['fy0'] - 0.005) & (co[:, 1] > g['back'] - 0.01) & (abs(co[:, 0]) < g['hw'] - 0.1)
              & (co[:, 2] < 0.3)]                                    # the platform: deck, mat, nosing
    lo, hi = L.bounds(lod0)
    xs = sorted(g['xs'])
    values = {'legs': len(xs), 'leg_pitch': float(sum(b - a for a, b in zip(xs, xs[1:])) / (len(xs) - 1)),
              'platform_height': float(deck[:, 2].max()),
              'lane_width': float((hi[0] - lo[0]) - (xs[-1] - xs[0])),
              'operator_offset': float(-g['staff'][1]),
              'leg_end': float(-co[(co[:, 2] > 0.7) & (co[:, 2] < 0.8) & (abs(co[:, 0]) < 2.0)
                                    & (co[:, 1] < 0.0)][:, 1].max())}    # the front frame's back face
    dark = [o for o in lod0 if not o.name.startswith('PutLight_')] + props
    info = [f'tote rim over the floor {g["rim"]:.3f}, over the platform {g["rim"] - g["plat"]:.3f} (pack: 0.95)',
            f'light-curtain frame underside {g["rim"] + 0.04 - 0.005:.3f} (tote rim {g["rim"]:.3f}; '
            f'clearance for the swaps along x)',
            f'front frame y {g["fy0"]:.2f} .. {g["fy1"]:.2f} (legs end at {g["leg_end"]:.2f}); platform y '
            f'{g["back"]:.2f} .. {g["fy0"]:.2f}']
    return dict(values=values, info=info, nodes=G2P_PLACES, extras=[
        dict(name='in use: totes, operator, leg stubs', loc=(3.6, -4.6, 3.0), target=(0.0, 0.2, 0.9), lens=30,
             objs=use),
        dict(name='over the operator\'s shoulder', loc=(1.0, -1.7, 2.45), target=(-0.45, 0.1, 0.95), lens=24,
             objs=use),
        dict(name='PUT B: put light, light curtain', loc=(1.75, -1.15, 1.45), target=(1.2, -0.25, 1.0), lens=30,
             objs=use),
        dict(name='rear: legs, screen, curtains', loc=(-2.6, 4.2, 2.8), target=(0.0, 0.0, 1.1), lens=30, objs=use),
        dict(name='platform end, beacon, nosing', loc=(-4.0, -2.4, 1.3), target=(-2.2, -0.6, 0.9), lens=32),
        dict(name='PUT B with PutLight_1 hidden (dark module)', loc=(1.75, -1.15, 1.45), target=(1.2, -0.25, 1.0),
             lens=30, objs=dark)])


# -----------------------------------------------------------------------------
# Put wall: columns x rows of open cells, both faces open; a put light per cell on the front shelf edge (putter
# side), an order-complete light per cell on the back edge (packer side); purple zone accents.
# -----------------------------------------------------------------------------

PW_PLACES = ('SourceSocket', 'PreSource')


def putwall_params():
    v = lambda k: L.value(PUTWALL, k)             # noqa: E731
    w = dict(cols=int(v('columns')), rows=int(v('rows')), cp=v('column_pitch'), rp=v('row_pitch'),
             z0=v('bottom_cell'), top=v('top'), length=v('length'), depth=v('depth'),
             cw=v('cell_width'), ch=v('cell_height'), cd=v('cell_depth'))
    w['x0'] = -(w['cols'] - 1) * w['cp'] / 2
    return w


def cell_x(w, c):
    return w['x0'] + c * w['cp']


def cell_z(w, r):
    return w['z0'] + r * w['rp']


PW_RAIL = 0.032                  # light rail depth in front of the cells (both faces)
PW_UPRIGHT = 0.030               # face uprights' depth (just behind the rail face)
PW_MODULE = 0.016                # light module depth on the rail


def putwall_body(p, w):
    hl, hd = w['length'] / 2, w['depth'] / 2
    cd2 = w['cd'] / 2
    rf = cd2 + PW_RAIL
    sh = w['rp'] - w['ch']                                           # shelf / rail height
    zt = cell_z(w, w['rows'] - 1) + w['ch']                          # underside of the top cap
    zb = w['z0'] - sh                                                # underside of the bottom shelf
    dx = [cell_x(w, c) - w['cp'] / 2 for c in range(w['cols'] + 1)]  # divider lines
    dx[0], dx[-1] = -hl + 0.0125, hl - 0.0125
    t = w['cp'] - w['cw']                                            # divider / upright width
    with p.no_bevel():
        for x in dx[1:-1]:
            p.box_minmax((x - 0.003, -cd2, zb), (x + 0.003, cd2, zt), 'Panel')             # sheet partition
    for i, x in enumerate(dx):
        leg = i % 2 == 0
        wx = 0.0125 if i in (0, len(dx) - 1) else t / 2
        for sy in (-1, 1):
            ya, yb = sorted((sy * cd2, sy * (cd2 + PW_UPRIGHT)))
            p.box_minmax((x - wx, ya, 0.03 if leg else zb), (x + wx, yb, zt), 'Alu')       # upright
            if leg:
                yf, xf = sy * (cd2 + PW_UPRIGHT / 2), max(-hl + 0.03, min(hl - 0.03, x))
                p.cylinder((xf, yf, 0.0), (xf, yf, 0.012), 0.03, 'Black', n=10)
                p.cylinder((xf, yf, 0.012), (xf, yf, 0.035), 0.01, 'Alu', n=8)
    for sx in (-1, 1):                                                                     # end panels, zone colour
        xa, xb = sorted((sx * hl, sx * (hl - 0.006)))
        p.box_minmax((xa, -cd2, zb), (xb, cd2, zt), 'Accent')
    # shelves (cell floors) with their light rails front and back and a lip on each edge
    for r in range(w['rows']):
        z = cell_z(w, r)
        p.box_minmax((-hl + 0.025, -cd2, z - 0.018), (hl - 0.025, cd2, z), 'Panel')
        with p.no_bevel():
            p.box_minmax((-hl + 0.03, -cd2 + 0.012, z), (hl - 0.03, cd2 - 0.012, z + 0.002), 'Mat')   # liner
        for sy in (-1, 1):
            ya, yb = sorted((sy * cd2, sy * rf))
            p.box_minmax((-hl, ya, z - sh), (hl, yb, z), 'Frame')                          # light rail
            ya, yb = sorted((sy * cd2, sy * (cd2 - 0.012)))
            p.box_minmax((-hl + 0.025, ya, z), (hl - 0.025, yb, z + 0.025), 'Alu')       # lip
    # top cap and rails, base stretchers
    p.box_minmax((-hl, -rf, zt), (hl, rf, w['top']), 'Accent')
    for sy in (-1, 1):
        ya, yb = sorted((sy * cd2, sy * (cd2 + PW_UPRIGHT)))
        p.box_minmax((-hl, ya, zb - 0.06), (hl, yb, zb - 0.02), 'Alu')
        p.box_minmax((-hl + 0.0125, ya, 0.09), (hl - 0.0125, yb, 0.13), 'Alu')
    for x in dx[::2]:
        p.box_minmax((x - 0.015, -cd2, 0.09), (x + 0.015, cd2, 0.13), 'Alu')                  # cross stretchers
    # light modules: a put module per cell at the front (digits, lens seat, confirm button), a complete module at
    # the back; the lenses are the PutLight_k / CompleteLight_k nodes
    with p.no_bevel():
        for r in range(w['rows']):
            z = cell_z(w, r) - sh
            for c in range(w['cols']):
                x = cell_x(w, c)
                p.box_minmax((x - 0.13, -rf - PW_MODULE, z + 0.006), (x + 0.13, -rf, z + 0.044), 'Frame')
                p.box_minmax((x - 0.12, -rf - PW_MODULE - 0.002, z + 0.016), (x - 0.07, -rf - PW_MODULE, z + 0.036),
                             'Digits')
                p.box_minmax((x + 0.09, -rf - PW_MODULE - 0.003, z + 0.014), (x + 0.115, -rf - PW_MODULE,
                             z + 0.038), 'Button')
                p.box_minmax((x - 0.09, rf, z + 0.006), (x + 0.09, rf + PW_MODULE, z + 0.044), 'Frame')
                for sy, x0 in ((-1, x + 0.01), (1, x)):                                      # dark lens seats
                    ya, yb = sorted((sy * (rf + PW_MODULE), sy * (rf + PW_MODULE + 0.0005)))
                    p.box_minmax((x0 - 0.078, ya, z + 0.012), (x0 + 0.078, yb, z + 0.038), 'Edge')


def putwall_proxies():
    """Body LOD2: the frame as boxes, the cells left open (decimation cannot take the many small parts down)."""
    w = PW_W
    hl, cd2 = w['length'] / 2, w['cd'] / 2
    rf = cd2 + PW_RAIL
    sh = w['rp'] - w['ch']
    zt = cell_z(w, w['rows'] - 1) + w['ch']
    zb = w['z0'] - sh
    p = Part('Body_Proxy2', bevel=False)
    dx = [cell_x(w, c) - w['cp'] / 2 for c in range(w['cols'] + 1)]
    dx[0], dx[-1] = -hl + 0.0125, hl - 0.0125
    for i, x in enumerate(dx):
        wx = 0.0125 if i in (0, len(dx) - 1) else (w['cp'] - w['cw']) / 2
        p.box_minmax((x - wx, -cd2 - PW_UPRIGHT, zb if i % 2 else 0.0), (x + wx, cd2 + PW_UPRIGHT, zt),
                     'Accent' if i in (0, len(dx) - 1) else 'Alu')
    for r in range(w['rows']):
        z = cell_z(w, r)
        p.box_minmax((-hl, -rf - PW_MODULE, z - sh), (hl, rf + PW_MODULE, z), 'Frame')
    p.box_minmax((-hl, -rf, zt), (hl, rf, w['top']), 'Accent')
    for sy in (-1, 1):
        ya, yb = sorted((sy * cd2, sy * (cd2 + PW_UPRIGHT)))
        p.box_minmax((-hl, ya, 0.09), (hl, yb, 0.13), 'Alu')
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    return {('Body', 2): ob}


def putwall_lens_at(w, c, r, back):
    """(x, y, z) of the centre of a cell's lens: front put light or back complete light."""
    y = (w['cd'] / 2 + PW_RAIL + PW_MODULE + 0.0015) * (1 if back else -1)
    return cell_x(w, c) + (0.0 if back else 0.01), y, cell_z(w, r) - (w['rp'] - w['ch']) + 0.025


def putwall_light(w, c, r, back):
    x, y, z = putwall_lens_at(w, c, r, back)
    name = f'{"CompleteLight" if back else "PutLight"}_{r * w["cols"] + c}'
    p = Part(name, bevel=False)
    hx = 0.075
    p.box_minmax((x - hx, y - 0.0015, z - 0.011), (x + hx, y + 0.0015, z + 0.011), 'DoneLens' if back else 'PutLens')
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    return ob


def build_putwall():
    w = PW_W
    variant_materials((0.30, 0.06, 0.38))
    objs = [mk('Body', lambda p: putwall_body(p, w), bevel=0.002)]
    for back in (False, True):
        for r in range(w['rows']):
            for c in range(w['cols']):
                objs.append(putwall_light(w, c, r, back))
    return objs


def putwall_nodes(w):
    nodes = {'Body': ((0, 0, 0), PUTWALL)}
    for back in (False, True):
        for r in range(w['rows']):
            for c in range(w['cols']):
                nodes[f'{"CompleteLight" if back else "PutLight"}_{r * w["cols"] + c}'] = \
                    (putwall_lens_at(w, c, r, back), PUTWALL)
    for r in range(w['rows']):
        for c in range(w['cols']):
            nodes[f'StockSocket_{r * w["cols"] + c}'] = ((cell_x(w, c), 0.0, cell_z(w, r)), PUTWALL)
    for n in PW_PLACES:                                       # PICK and its pre-place on the leg, in front of the wall
        x, y, z = L.socket(PUTWALL, n)
        nodes[n] = ((x, z, y), PUTWALL)
    return nodes


def putwall_props(w):
    mats = preview_mats()
    p = Part('Pv_Orders')
    for r in range(w['rows']):
        for c in range(w['cols']):
            k = r * w['cols'] + c
            n = (k * 7 + 3) % 5                                           # 0 .. 4 pieces, a fixed pattern
            x, z = cell_x(w, c), cell_z(w, r)
            for i in range(min(n, 3)):
                a, b = 0.06 + 0.02 * ((k + i) % 3), 0.08 + 0.03 * ((k + 2 * i) % 2)
                cx, cy = x - 0.11 + 0.11 * i, -0.12 + 0.09 * ((k + i) % 3)
                p.box_minmax((cx - a, cy - b, z + 0.002), (cx + a, cy + b, z + 0.06 + 0.04 * ((k + i) % 2)),
                             'PvKraft' if (k + i) % 3 else 'PvPiece2')
    ob = p.build(mats)
    finish(ob, 0.004, 1, 40, 40, check=False)
    coll = K.collection('LookExtras')
    putter = KM.scale_figure(coll, (-1.0, -0.85, 0.0), 0.0)
    packer = KM.scale_figure(coll, (1.4, 0.85, 0.0), 0.0)
    for f in (putter, packer):
        f.scale = (L.PERSON_H / 1.78,) * 3
    return [ob, putter, packer]


def putwall_preview(lods):
    w = PW_W
    lod0 = [ls[0] for ls in lods.values()]
    use = lod0 + putwall_props(w)
    lo, hi = L.bounds(lod0)
    socks = {n: piv for n, (piv, _) in putwall_nodes(w).items() if n.startswith('StockSocket')}
    xs = sorted({round(v[0], 4) for v in socks.values()})
    zs = sorted({round(v[2], 4) for v in socks.values()})
    body = lods['Body'][0]
    inv = body.matrix_world.inverted()

    def hit(o, d):
        ok, loc, _, _ = body.ray_cast(inv @ V(o), inv.to_3x3() @ V(d))
        return body.matrix_world @ loc if ok else V((float('nan'),) * 3)
    cd2 = w['cd'] / 2
    face = (xs[0], -(cd2 + PW_UPRIGHT / 2), zs[0] + w['ch'] / 2)         # cell 0's opening, at the putter face
    left, right = hit(face, (-1, 0, 0)).x, hit(face, (1, 0, 0)).x
    floor, ceil = hit(face, (0, 0, -1)).z, hit(face, (0, 0, 1)).z
    inside = (xs[0] + w['cp'] / 2, 0.0, zs[0] + w['ch'] / 2)             # inside the partition beside it
    back, front = hit(inside, (0, 1, 0)).y, hit(inside, (0, -1, 0)).y
    values = {'columns': len(xs), 'rows': len(zs), 'column_pitch': (xs[-1] - xs[0]) / (len(xs) - 1),
              'row_pitch': (zs[-1] - zs[0]) / (len(zs) - 1), 'bottom_cell': zs[0], 'top': float(hi[2]),
              'length': float(hi[0] - lo[0]), 'depth': float(hi[1] - lo[1]),
              'cell_width': right - left, 'cell_height': ceil - floor, 'cell_depth': back - front,
              'presentation_from_face': float(-L.socket(PUTWALL, 'SourceSocket')[2] + lo[1])}
    dark = [o for o in lod0 if 'Light_' not in o.name] + use[len(lod0):]
    lights = [n for n in lods if 'Light_' in n]
    info = [f'{len(lights)} named lights (PutLight_0..{w["rows"] * w["cols"] - 1} front, CompleteLight_0..'
            f'{w["rows"] * w["cols"] - 1} back), each its own renderer at LOD0 / LOD1, none at LOD2',
            'cell opening measured at the face (uprights, the light rail above); cell depth = the partition']
    return dict(values=values, info=info, nodes=PW_PLACES, extras=[
        dict(name='in use: orders in cells, putter, packer', loc=(3.4, -6.4, 2.6), target=(0.0, 0.0, 1.1), lens=30,
             objs=use),
        dict(name='front: put lights on the shelf edges', loc=(-1.7, -1.25, 1.35), target=(-2.6, -0.3, 1.05),
             lens=30, objs=use),
        dict(name='back: complete lights, packer side', loc=(2.2, 3.6, 1.9), target=(1.0, 0.0, 1.2), lens=30,
             objs=use),
        dict(name='end frame, feet, stretchers', loc=(4.6, -1.6, 0.7), target=(3.0, 0.0, 0.55), lens=30),
        dict(name='putter\'s view of a cell row', loc=(0.0, -1.35, 1.65), target=(0.0, 0.0, 1.25), lens=24,
             objs=use),
        dict(name='front, every lens hidden (dark modules)', loc=(-1.7, -1.25, 1.35), target=(-2.6, -0.3, 1.05),
             lens=30, objs=dark)])


def _variant():
    argv = sys.argv
    if '--variant' in argv:
        i = argv.index('--variant')
        v = argv[i + 1]
        del argv[i:i + 2]
        return v
    return 'pod'


G2P_G = {}
PW_W = {}


if __name__ == '__main__':
    VARIANT = _variant()
    if VARIANT == 'g2p':
        G2P_G.update(g2p_params())
        G2P_G['beacon'] = (-G2P_G['hw'] + 0.06, G2P_G['fy0'] - 0.06, G2P_G['top'] - 0.38)
        SP.station_main(G2P, build_g2p,
                        {'Body': (0.38, 'proxy'), 'PutLight_0': (1.0, 1.0), 'PutLight_1': (1.0, 1.0),
                         'Lamp_Green': (0.6, 0.15), 'Lamp_Amber': (0.6, 0.15), 'Lamp_Red': (0.6, 0.15)},
                        g2p_nodes(G2P_G), {'Body': 1.0, 'PutLight_0': 2.0, 'PutLight_1': 2.0},
                        turn=SP.STATION_TURN, proxies=g2p_proxies, preview=g2p_preview)
    elif VARIANT == 'putwall':
        PW_W.update(putwall_params())
        n = PW_W['rows'] * PW_W['cols']
        plan = {'Body': (0.28, 'proxy')}
        plan.update({f'{kind}_{k}': (1.0, None) for kind in ('PutLight', 'CompleteLight') for k in range(n)})
        SP.station_main(PUTWALL, build_putwall, plan, putwall_nodes(PW_W), {'Body': 1.0},
                        turn=SP.STATION_TURN, proxies=putwall_proxies, preview=putwall_preview,
                        proxy_reach=0.08)   # the 50 mm uprights' sides are 22 mm from the partition sheets
    else:
        SP.station_main('PickingStation', build_station, LOD_PLAN, NODES, TEXEL_WEIGHTS, turn=SP.STATION_TURN)
