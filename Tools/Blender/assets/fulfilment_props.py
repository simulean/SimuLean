"""
SimuLean assets: fulfilment-centre props -- static models no element drives, placed by the scene beside the stations
that use them.

    CartonErector     semi-automatic carton erector shared by the multi-line packing benches: flat blanks stand on
                      edge in the magazine (-X), the guarded body erects and bottom-tapes them, the open carton waits
                      on the out-table (+X) for a packer.  2.4 x 1.1 m, guard top 1.75, stack light.
    PalletLiftTable   the decant pallet place: a scissor lift table in a pit, its 0.8 x 1.2 top flush with the floor
                      when lowered, so a pallet truck drives onto it and sets the pallet down; pit edge, hazard band,
                      two guide bollards at the entry, a control post at
                      the middle of its -X side (nothing at the rear: the decanters' walkway).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/fulfilment_props.py -- --piece CartonErector|PalletLiftTable
            [--look] [--quick] [--bake 2048] [--save 1024] [--out DIR]

Outputs
    Assets/SimuLean.Unity/Art/Models/<Piece>/<Piece>.fbx   (+ 5 PNG maps)
    Tools/Blender/build/<Piece>.blend

Specs: Tools/Blender/specs/CartonErector.json, PalletLiftTable.json.
Library palette: graphite frames, light-grey panels, natural aluminium, galvanised steel, safety yellow, orange accents.

Model frame (both): authored front = -Y, flow along +X, +Z up; exported turned 180 deg (station_parts.STATION_TURN), so
Unity (x, y, z) = authored (x, z, y): front on Unity -Z, flow along Unity +X.  Coordinates below are Unity ones.
The lift table's front is the pallet truck's entry side (it drives in forks first along +z); its long side runs along z.

Hierarchy (every name is a bare Transform with <name>_LOD0/1/2 meshes under it):
    CartonErector           root, on the floor at the footprint centre
    |- Body                 magazine, guarded body, out-table, HMI (static)
    |- Beacon / Lamp_*      stack light on the top cover (station_parts)
    '- Way_Out           the out-table's roller top, where the erected carton waits (0.90, 0.80, 0)
    PalletLiftTable         root, on the floor at the table centre
    |- Body                 table top, pit, folded scissor, bollards, control post (static)
    '- LoadSocket           the pallet's pivot on the table top (0, 0, 0)
"""

import os
import sys
import argparse

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import Part, finish       # noqa: E402
import station_parts as SP                  # noqa: E402

MATS = {}
YELLOW = (0.95, 0.70, 0.02)


def build_materials():
    MATS.update({
        'Frame': M.paint('Frame', (0.028, 0.030, 0.033), rough=0.45, wear=0.4),
        'Panel': M.paint('Panel', (0.62, 0.63, 0.61), rough=0.42, wear=0.25, dirt=0.6),
        'Alu': M.dark_steel('Alu', color=(0.55, 0.56, 0.57), rough=0.35, metal=0.9),
        'Roller': M.dark_steel('Roller', color=(0.62, 0.63, 0.64), rough=0.25, metal=0.95),
        'Steel': M.dark_steel('Steel', color=(0.30, 0.31, 0.32), rough=0.4, metal=0.85),
        'Galv': M.galvanised('Galv'),
        'Deck': M.paint('Deck', (0.16, 0.17, 0.18), rough=0.6, wear=0.7, dirt=0.8),
        'Orange': M.paint('Orange', (0.85, 0.20, 0.01), rough=0.32, wear=0.35),
        'Yellow': M.paint('Yellow', YELLOW, rough=0.4, wear=0.5),
        'Hazard': M.paint('Hazard', YELLOW, rough=0.5, wear=0.6, color_fn=M.hazard_fn(YELLOW, width=0.06,
                                                                                     axis=('x', 'y'))),
        'HazardV': M.paint('HazardV', YELLOW, rough=0.4, wear=0.4, color_fn=M.hazard_fn(YELLOW, width=0.05,
                                                                                       axis=('x', 'z'))),
        'Guard': M.glass('Guard', tint=(0.09, 0.105, 0.115)),
        'Screen': M.lens('Screen', (0.10, 0.25, 0.40)),
        'Red': M.lens('Red', (1.0, 0.05, 0.02), emit=0.3),
        'Green': M.lens('Green', (0.10, 0.85, 0.30)),
        'Black': M.plastic('Black'),
        'Edge': M.plastic('Edge', color=(0.02, 0.02, 0.022), rough=0.6),
        'Cardboard': M.paint('Cardboard', (0.45, 0.30, 0.16), rough=0.8, wear=0.0, dirt=0.4),
        'Tape': M.plastic('Tape', color=(0.55, 0.42, 0.22), rough=0.3),
    })
    MATS.update(SP.beacon_materials(M))


def mk(name, fn, coll=None, bevel=0.003, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS, coll=coll)
    finish(ob, bevel, seg, 40, 40)
    return ob


def foot(p, x, y, r=0.03):
    """Levelling foot: a rubber pad under the leg (the stem is hidden by the leg)."""
    with p.no_bevel():
        p.cylinder((x, y, 0.0), (x, y, 0.05), r + 0.008, 'Black', n=8)


def proxy(name, boxes, coll=None):
    """A hand-made far LOD: plain boxes (lo, hi, material) -- decimation cannot take many separate small bodies
    below a few hundred triangles."""
    p = Part(name)
    for lo, hi, mat in boxes:
        p.box_minmax(lo, hi, mat)
    ob = p.build(MATS, coll=coll)
    finish(ob, 0.0, 1, 40, 40)
    return ob


def _uz(name, key):
    x, y, z = L.socket(name, key)
    return (x, z, y)


# =============================================================================
# CartonErector
# =============================================================================

CE = 'CartonErector'
CE_HX = L.value(CE, 'length') / 2
CE_HY = L.value(CE, 'depth') / 2
CE_EXIT = _uz(CE, 'Way_Out')
CE_OUT_Z = L.value(CE, 'out_table')
MAG_X = (-CE_HX + 0.03, -0.42)               # magazine along the flow
BODY_X = (-0.42, 0.60)                       # guarded body
BODY_HY = CE_HY - 0.08                       # its half depth: the HMI and the air unit stay inside the footprint
OUT_X = (0.60, CE_HX - 0.02)                 # out-table
MAG_Z = 0.55                                 # magazine bed (the blanks stand on it)
BLANK = (0.68, 0.50)                         # the largest blank on edge: width (y), height (z)
GUARD_Z = (0.78, 1.70)                       # polycarbonate guard band
TOP_Z = 1.75
CE_BEACON = (BODY_X[1] - 0.10, -BODY_HY + 0.06, TOP_Z)


def erector_magazine(p):
    x0, x1 = MAG_X
    w = 0.025
    for x in (x0, x1 - 0.06):
        for y in (-CE_HY + 0.10, CE_HY - 0.10):
            p.box_minmax((x - w, y - w, 0.05), (x + w, y + w, MAG_Z - 0.03), 'Frame')          # leg
            foot(p, x, y)
        p.box_minmax((x - w, -CE_HY + 0.10, MAG_Z - 0.10), (x + w, CE_HY - 0.10, MAG_Z - 0.05), 'Frame')
        p.box_minmax((x - w, -CE_HY + 0.10, 0.16), (x + w, CE_HY - 0.10, 0.20), 'Frame')
    for y in (-0.25, 0.25):                                                                    # bed rails
        p.box_minmax((x0 - w, y - 0.02, MAG_Z - 0.05), (x1, y + 0.02, MAG_Z), 'Alu')
    for y in (-CE_HY + 0.10, CE_HY - 0.10):
        p.box_minmax((x0 - w, y - w, MAG_Z - 0.10), (x1, y + w, MAG_Z - 0.05), 'Frame')
    # side guides: two rods each side, on posts
    gy = BLANK[0] / 2 + 0.015
    for sy in (-1, 1):
        for x in (x0 + 0.04, x1 - 0.10):
            p.box_minmax((x - 0.012, sy * gy - 0.012, MAG_Z - 0.05), (x + 0.012, sy * gy + 0.012, MAG_Z + 0.42),
                         'Alu')
        for z in (MAG_Z + 0.12, MAG_Z + 0.38):
            p.cylinder((x0 + 0.02, sy * gy, z), (x1, sy * gy, z), 0.008, 'Alu', n=8)
    # the blanks, on edge, leaning slightly forward, and the pusher behind them
    with p.no_bevel():
        n = 14
        for i in range(n):
            x = x1 - 0.04 - i * 0.034
            p.box_minmax((x - 0.006, -BLANK[0] / 2, MAG_Z), (x, BLANK[0] / 2, MAG_Z + BLANK[1] - (i % 3) * 0.003),
                         'Cardboard')
    xp = x1 - 0.04 - n * 0.034 - 0.02
    p.box_minmax((xp - 0.012, -0.22, MAG_Z + 0.04), (xp, 0.22, MAG_Z + 0.36), 'Orange')            # pusher paddle
    p.cylinder((xp - 0.012, 0.0, MAG_Z + 0.20), (x0 + 0.02, 0.0, MAG_Z + 0.20), 0.012, 'Roller', n=10)
    p.box_minmax((x0 - 0.01, -0.06, MAG_Z - 0.05), (x0 + 0.03, 0.06, MAG_Z + 0.26), 'Frame')          # rod bracket
    p.cylinder((x0 + 0.03, 0.0, MAG_Z + 0.20), (x0 + 0.08, 0.0, MAG_Z + 0.20), 0.03, 'Steel', n=12)   # cylinder


def erector_body(p):
    x0, x1 = BODY_X
    y0, y1 = -BODY_HY, BODY_HY
    w = 0.03
    p.box_minmax((x0, y0 + 0.02, 0.05), (x1, y1 - 0.02, 0.12), 'Frame')                         # base frame
    for x in (x0 + 0.06, x1 - 0.06):
        for y in (y0 + 0.08, y1 - 0.08):
            foot(p, x, y)
    for x in (x0, x1 - 2 * w):                                                                  # corner columns
        for y in (y0, y1 - 2 * w):
            p.box_minmax((x, y, 0.12), (x + 2 * w, y + 2 * w, TOP_Z - 0.05), 'Frame')
    # lower cabinet panels (front, back, ends) up to the guard band
    p.box_minmax((x0 + 2 * w, y0 + 0.005, 0.12), (x1 - 2 * w, y1 - 0.005, GUARD_Z[0] - 0.02), 'Panel')
    for ya, yb in ((y0, y0 + 2 * w), (y1 - 2 * w, y1)):
        p.box_minmax((x0, ya, GUARD_Z[0] - 0.03), (x1, yb, GUARD_Z[0]), 'Frame')                    # rails
        p.box_minmax((x0, ya, GUARD_Z[1]), (x1, yb, GUARD_Z[1] + 0.03), 'Frame')
    # top cover
    p.box_minmax((x0 - 0.01, y0 - 0.01, TOP_Z - 0.05), (x1 + 0.01, y1 + 0.01, TOP_Z), 'Frame')
    # front: guard door (framed polycarbonate, hinges on the left, handle on the right) and the control column
    dx0, dx1 = x0 + 2 * w, 0.18
    yf = y0 - 0.006
    p.box_minmax((dx0 + 0.03, yf + 0.002, GUARD_Z[0] + 0.03), (dx1 - 0.03, yf + 0.006, GUARD_Z[1] - 0.03), 'Guard')
    for (a, b) in (((dx0, GUARD_Z[0]), (dx1, GUARD_Z[0] + 0.03)), ((dx0, GUARD_Z[1] - 0.03), (dx1, GUARD_Z[1])),
                   ((dx0, GUARD_Z[0]), (dx0 + 0.03, GUARD_Z[1])), ((dx1 - 0.03, GUARD_Z[0]), (dx1, GUARD_Z[1]))):
        p.box_minmax((a[0], yf, a[1]), (b[0], yf + 0.006, b[1]), 'Frame')
    for z in (GUARD_Z[0] + 0.15, GUARD_Z[1] - 0.15):
        p.cylinder((dx0 - 0.004, yf - 0.004, z - 0.05), (dx0 - 0.004, yf - 0.004, z + 0.05), 0.010, 'Steel', n=8)
    p.box_minmax((dx1 - 0.08, yf - 0.03, 1.12), (dx1 - 0.06, yf, 1.32), 'Black')                   # handle
    p.box_minmax((dx1 - 0.10, yf - 0.012, 1.14), (dx1 - 0.04, yf, 1.16), 'Black')
    p.box_minmax((dx1 - 0.10, yf - 0.012, 1.28), (dx1 - 0.04, yf, 1.30), 'Black')
    p.box_minmax((dx1 - 0.07, yf - 0.008, 1.00), (dx1 - 0.03, yf, 1.06), 'Yellow')                 # interlock
    # control column: HMI, start / stop, e-stop
    cx0, cx1 = 0.20, x1 - 2 * w
    p.box_minmax((cx0, yf, GUARD_Z[0]), (cx1, yf + 0.03, GUARD_Z[1]), 'Panel')
    p.box_minmax((cx0 + 0.04, yf - 0.03, 1.18), (cx1 - 0.04, yf, 1.46), 'Black')
    p.box_minmax((cx0 + 0.055, yf - 0.034, 1.20), (cx1 - 0.055, yf - 0.03, 1.44), 'Screen')
    p.box_minmax((cx0 + 0.04, yf - 0.03, 0.94), (cx1 - 0.04, yf, 1.12), 'Black')                   # button box
    for i, mat in enumerate(('Green', 'Black', 'Yellow')):
        bx = cx0 + 0.09 + i * 0.09
        p.cylinder((bx, yf - 0.03, 1.07), (bx, yf - 0.045, 1.07), 0.018, mat, n=12)
    p.cylinder(((cx0 + cx1) / 2, yf - 0.03, 0.99), ((cx0 + cx1) / 2, yf - 0.05, 0.99), 0.02, 'Black', n=12)
    p.cylinder(((cx0 + cx1) / 2, yf - 0.05, 0.99), ((cx0 + cx1) / 2, yf - 0.075, 0.99), 0.034, 'Red', n=12)
    # back (the carton line's side): two fixed guard panels, nothing standing out
    yb = y1 + 0.006
    for (a, b) in ((x0 + 2 * w, -0.0), (0.0, x1 - 2 * w)):
        p.box_minmax((a + 0.03, yb - 0.006, GUARD_Z[0] + 0.03), (b - 0.03, yb - 0.002, GUARD_Z[1] - 0.03), 'Guard')
        for (u, v) in (((a, GUARD_Z[0]), (a + 0.03, GUARD_Z[1])), ((b - 0.03, GUARD_Z[0]), (b, GUARD_Z[1]))):
            p.box_minmax((u[0], yb - 0.006, u[1]), (v[0], yb, v[1]), 'Frame')
    # the air service unit on the front's lower panel, under the door (off the line side behind the machine)
    ax = x0 + 0.22
    p.box_minmax((ax - 0.10, y0 - 0.02, 0.40), (ax + 0.10, y0 + 0.005, 0.62), 'Alu')
    p.cylinder((ax - 0.04, y0 - 0.05, 0.42), (ax - 0.04, y0 - 0.05, 0.55), 0.025, 'Guard', n=12)      # bowl
    p.box_minmax((ax - 0.07, y0 - 0.08, 0.55), (ax - 0.01, y0 - 0.02, 0.60), 'Black')               # regulator
    p.cylinder((ax + 0.05, y0 - 0.02, 0.56), (ax + 0.05, y0 - 0.04, 0.56), 0.025, 'Panel', n=10)       # gauge
    # ends: open windows for the blank (-X) and the carton (+X), the rest guarded
    for x, s in ((x0, -1), (x1, 1)):
        xe = x + s * 0.006
        lo = (min(x, xe), y0 + 2 * w, GUARD_Z[0])
        hi = (max(x, xe), y1 - 2 * w, GUARD_Z[1])
        hole_z = (MAG_Z, MAG_Z + BLANK[1] + 0.06) if s < 0 else (CE_OUT_Z, CE_OUT_Z + 0.45)
        if hole_z[1] < hi[2]:
            p.box_minmax((lo[0], lo[1], hole_z[1]), (hi[0], hi[1], hi[2]), 'Guard')
        p.box_minmax((lo[0], lo[1], 0.12), (hi[0], hi[1], hole_z[0]), 'Panel')
        for y in (-BLANK[0] / 2 - 0.04, BLANK[0] / 2 + 0.01):
            p.box_minmax((lo[0] - 0.004, y, hole_z[0]), (hi[0] + 0.004, y + 0.03, hole_z[1]), 'HazardV')
    with p.no_bevel():
        # inside, seen through the windows: the folding arm column and the tape head over the outfeed
        p.box_minmax((0.02, -0.05, 0.12), (0.12, 0.05, 1.60), 'Steel')
        p.box_minmax((-0.20, -0.30, 1.45), (0.40, 0.30, 1.52), 'Steel')
        p.box_minmax((0.40, -0.10, CE_OUT_Z - 0.12), (0.56, 0.10, CE_OUT_Z - 0.02), 'Black')
        p.cylinder((0.48, -0.06, CE_OUT_Z - 0.20), (0.48, 0.06, CE_OUT_Z - 0.20), 0.07, 'Tape', n=12)


def erector_out_table(p):
    x0, x1 = OUT_X
    hw = 0.32
    rr, pitch = 0.024, 0.08
    for sy in (-1, 1):
        ya, yb = sorted((sy * hw, sy * (hw + 0.03)))
        p.box_minmax((x0, ya, CE_OUT_Z - 0.09), (x1, yb, CE_OUT_Z + 0.008), 'Frame')
        p.box_minmax((x0 + 0.02, ya, CE_OUT_Z + 0.03), (x1 - 0.02, yb, CE_OUT_Z + 0.06), 'Alu')          # guide
        for x in (x0 + 0.06, x1 - 0.06):
            p.box_minmax((x - 0.025, ya, 0.05), (x + 0.025, yb, CE_OUT_Z - 0.09), 'Frame')
            foot(p, x, (ya + yb) / 2, 0.025)
            p.box_minmax((x - 0.01, ya, CE_OUT_Z + 0.008), (x + 0.01, yb, CE_OUT_Z + 0.06), 'Alu')
    p.box_minmax((x0 + 0.04, -hw, 0.20), (x1 - 0.04, hw, 0.24), 'Frame')
    n = int((x1 - x0 - 0.04) / pitch) + 1
    with p.no_bevel():
        for i in range(n):
            x = x0 + 0.03 + i * pitch
            p.cylinder((x, -hw, CE_OUT_Z - rr), (x, hw, CE_OUT_Z - rr), rr, 'Roller', n=8)
    p.box_minmax((x1, -hw - 0.03, CE_OUT_Z - 0.09), (x1 + 0.015, hw + 0.03, CE_OUT_Z + 0.08), 'Orange')   # end stop
    with p.no_bevel():
        # the erected carton waiting at the exit: open top, flaps up and out, taped bottom
        cx, cy, cz = CE_EXIT
        l, w, h, t = 0.40, 0.30, 0.25, 0.004
        p.box_minmax((cx - l / 2, cy - w / 2, cz), (cx + l / 2, cy + w / 2, cz + t), 'Cardboard')
        for s in (-1, 1):
            p.box_minmax((cx - l / 2, cy + s * w / 2 - (t if s > 0 else 0), cz), (cx + l / 2, cy + s * w / 2 +
                         (0 if s > 0 else t), cz + h), 'Cardboard')
            p.box_minmax((cx + s * l / 2 - (t if s > 0 else 0), cy - w / 2, cz), (cx + s * l / 2 + (0 if s > 0 else t),
                         cy + w / 2, cz + h), 'Cardboard')
        import math
        from mathutils import Euler
        for s in (-1, 1):      # long flaps (along x) open outwards, tilted 30 deg past vertical
            a = math.radians(30) * s
            p.box((cx, cy + s * (w / 2 + 0.075 * math.sin(abs(a))), cz + h + 0.075 * math.cos(a)), (l - 0.01, t, 0.15),
                  'Cardboard', rot=Euler((-a, 0, 0)))
            p.box((cx + s * (l / 2 + 0.07 * math.sin(abs(a))), cy, cz + h + 0.07 * math.cos(a)), (t, w - 0.01, 0.14),
                  'Cardboard', rot=Euler((0, a, 0)))


def build_erector(coll=None):
    def f(p):
        erector_magazine(p)
        erector_body(p)
        erector_out_table(p)
    objs = [mk('Body', f, coll)]
    bo, lamps, _ = SP.build_beacon(MATS, CE_BEACON, post=0.06, size=1.0)
    if coll is not None:
        for o in [bo] + list(lamps.values()):
            for c in list(o.users_collection):
                c.objects.unlink(o)
            coll.objects.link(o)
    return objs + SP.name_beacon(bo, lamps)


# =============================================================================
# PalletLiftTable
# =============================================================================

LT = 'PalletLiftTable'
LT_HX = L.value(LT, 'table_width') / 2
LT_HY = L.value(LT, 'table_length') / 2
LT_TOP = L.value(LT, 'table_top')
LT_PIT = -L.load_spec(LT)['base']            # pit depth
GAP = 0.010                                  # table to pit edge
ANGLE = 0.035                                # pit edge angle (flush with the floor)
BAND = 0.10                                  # painted hazard band: the entry (-Z) and both sides, none at the rear
# The rear (+Z) is the decanters' walkway (W-decant starts 0.65 behind the table centre): nothing of the table reaches
# past its pit edge there.
BOLLARD = (LT_HX + GAP + ANGLE + BAND / 2, -(LT_HY + GAP + ANGLE + BAND / 2), 0.055, 0.80)   # x, y, r, height
POST = (-(LT_HX + GAP + ANGLE + BAND + 0.06), 0.0, 1.05)       # x, y, height: mid -X side, beside the band


def ring(p, hx0, hy0, hx1, hy1, z0, z1, mat):
    """Rectangular ring between the inner (hx0, hy0) and outer (hx1, hy1) half sizes."""
    p.box_minmax((-hx1, -hy1, z0), (hx1, -hy0, z1), mat)
    p.box_minmax((-hx1, hy0, z0), (hx1, hy1, z1), mat)
    p.box_minmax((-hx1, -hy0, z0), (-hx0, hy0, z1), mat)
    p.box_minmax((hx0, -hy0, z0), (hx1, hy0, z1), mat)


def lift_table(p):
    t = LT_TOP
    # table: painted steel deck, a yellow-black safety edge (the toe guard) round it, the frame under it
    p.box_minmax((-LT_HX + 0.04, -LT_HY + 0.04, t - 0.012), (LT_HX - 0.04, LT_HY - 0.04, t), 'Deck')
    ring(p, LT_HX - 0.04, LT_HY - 0.04, LT_HX, LT_HY, t - 0.06, t, 'Hazard')
    p.box_minmax((-LT_HX + 0.04, -LT_HY + 0.04, t - 0.09), (LT_HX - 0.04, LT_HY - 0.04, t - 0.012), 'Frame')
    # pit: galvanised edge angle flush with the floor, liner walls and floor
    ia, ib = LT_HX + GAP, LT_HY + GAP
    ring(p, ia, ib, ia + ANGLE, ib + ANGLE, -0.006, 0.0, 'Galv')
    with p.no_bevel():
        ring(p, ia, ib, ia + 0.006, ib + 0.006, -LT_PIT, -0.006, 'Galv')
        p.box_minmax((-ia, -ib, -LT_PIT), (ia, ib, -LT_PIT + 0.01), 'Steel')
        # painted hazard band on the floor round the pit
        for lo, hi, mat in _band_boxes(ia, ib):
            p.box_minmax(lo, hi, mat)
        # folded scissor: base frame, two arm pairs crossing flat, the lift cylinder
        zb = -LT_PIT + 0.01
        for sx in (-1, 1):
            x = sx * (LT_HX - 0.12)
            p.box_minmax((x - 0.03, -LT_HY + 0.06, zb), (x + 0.03, LT_HY - 0.06, zb + 0.05), 'Frame')       # base rail
            for a, b in (((-LT_HY + 0.10, zb + 0.06), (LT_HY - 0.12, t - 0.10)), ((-LT_HY + 0.10, t - 0.10),
                                                                                   (LT_HY - 0.12, zb + 0.06))):
                p.sweep([(x + sx * 0.035, a[0], a[1]), (x + sx * 0.035, b[0], b[1])], [(-0.012, -0.035), (0.012, -0.035),
                        (0.012, 0.035), (-0.012, 0.035)], 'Yellow', side=(1, 0, 0))
            p.cylinder((x + sx * 0.02, 0.0, (zb + t) / 2 - 0.02), (x + sx * 0.06, 0.0, (zb + t) / 2 - 0.02), 0.025,
                       'Steel', n=10)                                                                 # centre pin
        p.cylinder((0.0, -LT_HY + 0.20, zb + 0.05), (0.0, LT_HY - 0.30, t - 0.12), 0.04, 'Steel', n=12)    # cylinder
        p.cylinder((0.0, 0.05, (zb + t) / 2), (0.0, LT_HY - 0.30, t - 0.12), 0.022, 'Roller', n=10)       # rod
    # guide bollards at the entry corners: yellow tubes with black bands, base plates
    bx, by, br, bh = BOLLARD
    for sx in (-1, 1):
        x = sx * bx
        p.box_minmax((x - 0.08, by - 0.08, 0.0), (x + 0.08, by + 0.08, 0.012), 'Steel')
        p.lathe([(0.012, br), (bh - 0.03, br), (bh - 0.01, br * 0.8), (bh, 0.0)], 12, 'Yellow', center=(x, by, 0),
                axis='Z', cap0=True, cap1=False)
        for z in (bh - 0.22, bh - 0.12):
            p.lathe([(z, br + 0.002), (z + 0.05, br + 0.002)], 12, 'Edge', center=(x, by, 0), axis='Z', cap0=False,
                    cap1=False)
    # control post at the middle of the -X side: yellow square post, push-button box facing the entry, e-stop on top
    px, py, ph = POST
    p.box_minmax((px - 0.09, py - 0.09, 0.0), (px + 0.09, py + 0.09, 0.012), 'Steel')
    p.box_minmax((px - 0.04, py - 0.04, 0.012), (px + 0.04, py + 0.04, ph - 0.20), 'Yellow')
    p.box_minmax((px - 0.07, py - 0.06, ph - 0.22), (px + 0.07, py + 0.05, ph), 'Panel')
    p.box_minmax((px - 0.072, py - 0.062, ph - 0.224), (px + 0.072, py + 0.052, ph - 0.214), 'Edge')
    for i, (z, mat) in enumerate(((ph - 0.07, 'Black'), (ph - 0.14, 'Black'))):
        p.cylinder((px, py - 0.06, z), (px, py - 0.072, z), 0.018, mat, n=12)
        p.box_minmax((px - 0.008, py - 0.073, z - (0.004 if i else -0.002)), (px + 0.008, py - 0.072,
                     z + (0.002 if i else 0.006)), 'Panel')                                         # arrow
    p.cylinder((px, py, ph), (px, py, ph + 0.015), 0.03, 'Yellow', n=12)
    p.cylinder((px, py, ph + 0.015), (px, py, ph + 0.04), 0.035, 'Red', n=16)
    # its cable down the post and along the floor to the pit edge
    cx = px + 0.045
    with p.no_bevel():
        p.sweep([(cx, py, 0.15), (cx, py, 0.008), (-(ia + ANGLE) + 0.01, py, 0.008)],
                [(-0.008, -0.006), (0.008, -0.006), (0.008, 0.006), (-0.008, 0.006)], 'Edge')


def build_lift_table(coll=None):
    return [mk('Body', lift_table, coll, bevel=0.002)]


def _band_boxes(ia, ib):
    """The painted hazard band: across the entry and along both sides, ending at the pit's rear edge."""
    a, b = ia + ANGLE, ib + ANGLE
    return [((-a - BAND, -b - BAND, 0.0), (a + BAND, -b, 0.002), 'Hazard'),
            ((-a - BAND, -b, 0.0), (-a, b, 0.002), 'Hazard'), ((a, -b, 0.0), (a + BAND, b, 0.002), 'Hazard')]


def lift_table_envelope():
    """Unity x / z ranges of the pit edge, the band, the post and the bollards (x across, z along the truck's
    entry, +z = the walkway side)."""
    ia, ib = LT_HX + GAP, LT_HY + GAP
    bx, by, br, _ = BOLLARD
    px, py, _ = POST
    rows = [('pit edge', -(ia + ANGLE), ia + ANGLE, -(ib + ANGLE), ib + ANGLE),
            ('hazard band', -(ia + ANGLE + BAND), ia + ANGLE + BAND, -(ib + ANGLE + BAND), ib + ANGLE),
            ('control post (base plate)', px - 0.09, px + 0.09, py - 0.09, py + 0.09),
            ('bollards (base plates)', -bx - 0.08, bx + 0.08, by - 0.08, by + 0.08)]
    return [f'{n:<26} x {a:+.3f} .. {b:+.3f}   z {c:+.3f} .. {d:+.3f}' for n, a, b, c, d in rows]


def _ring_boxes(hx0, hy0, hx1, hy1, z0, z1, mat):
    return [((-hx1, -hy1, z0), (hx1, -hy0, z1), mat), ((-hx1, hy0, z0), (hx1, hy1, z1), mat),
            ((-hx1, -hy0, z0), (-hx0, hy0, z1), mat), ((hx0, -hy0, z0), (hx1, hy0, z1), mat)]


def lift_table_proxies():
    """LOD2 of the lift table: the top, the safety edge, the pit edge and band, the bollards, the post."""
    ia, ib = LT_HX + GAP, LT_HY + GAP
    bx, by, br, bh = BOLLARD
    px, py, ph = POST
    boxes = [((-LT_HX + 0.04, -LT_HY + 0.04, LT_TOP - 0.03), (LT_HX - 0.04, LT_HY - 0.04, LT_TOP), 'Deck')]
    boxes += _ring_boxes(LT_HX - 0.04, LT_HY - 0.04, LT_HX, LT_HY, LT_TOP - 0.03, LT_TOP, 'Hazard')
    boxes += _ring_boxes(ia, ib, ia + ANGLE, ib + ANGLE, -0.006, 0.0, 'Galv')
    boxes += _band_boxes(ia, ib)
    boxes += [((sx * bx - br, by - br, 0.0), (sx * bx + br, by + br, bh), 'Yellow') for sx in (-1, 1)]
    boxes += [((px - 0.04, py - 0.04, 0.0), (px + 0.04, py + 0.04, ph - 0.20), 'Yellow'),
              ((px - 0.07, py - 0.06, ph - 0.22), (px + 0.07, py + 0.05, ph), 'Panel')]
    return {('Body', 2): proxy('Body_P2', boxes)}


def erector_proxies():
    """LOD2 of the erector's body: magazine frame and blanks, cabinet, guard band, top cover, control column,
    out-table and the waiting carton."""
    x0, x1 = MAG_X
    bx0, bx1 = BODY_X
    ox0, ox1 = OUT_X
    cx, cy, cz = CE_EXIT
    hy = CE_HY - 0.075
    boxes = [((x0 - 0.025, -hy, MAG_Z - 0.10), (x1, hy, MAG_Z), 'Frame'),
             ((x0 - 0.025, -hy, 0.0), (x0 + 0.025, hy, MAG_Z - 0.10), 'Frame'),
             ((x1 - 0.085, -hy, 0.0), (x1 - 0.035, hy, MAG_Z - 0.10), 'Frame'),
             ((x1 - 0.04 - 14 * 0.034, -BLANK[0] / 2, MAG_Z), (x1 - 0.04, BLANK[0] / 2, MAG_Z + BLANK[1]), 'Cardboard'),
             ((bx0, -BODY_HY, 0.0), (bx1, BODY_HY, GUARD_Z[0]), 'Panel'),
             ((bx0, -BODY_HY - 0.006, GUARD_Z[0]), (bx1, BODY_HY + 0.006, GUARD_Z[1]), 'Guard'),
             ((bx0 - 0.01, -BODY_HY - 0.01, GUARD_Z[1]), (bx1 + 0.01, BODY_HY + 0.01, TOP_Z), 'Frame'),
             ((0.20, -BODY_HY - 0.04, 0.94), (bx1 - 0.06, -BODY_HY, 1.46), 'Black'),
             ((ox0, -0.35, CE_OUT_Z - 0.09), (ox1, 0.35, CE_OUT_Z), 'Roller'),
             ((ox0 + 0.035, -0.35, 0.0), (ox0 + 0.085, 0.35, CE_OUT_Z - 0.09), 'Frame'),
             ((ox1 - 0.085, -0.35, 0.0), (ox1 - 0.035, 0.35, CE_OUT_Z - 0.09), 'Frame'),
             ((ox1, -0.35, CE_OUT_Z - 0.09), (ox1 + 0.015, 0.35, CE_OUT_Z + 0.08), 'Orange'),
             ((cx - 0.20, cy - 0.15, cz), (cx + 0.20, cy + 0.15, cz + 0.25), 'Cardboard')]
    return {('Body', 2): proxy('Body_P2', boxes)}


# =============================================================================
# pieces and the command line
# =============================================================================

PIECES = {
    CE: dict(build=build_erector,
             proxies=erector_proxies,
             lods={'Body': (0.38, 'proxy'), 'Beacon': (0.5, 0.2), 'Lamp_Green': (0.6, 0.25),
                   'Lamp_Amber': (0.6, 0.25), 'Lamp_Red': (0.6, 0.25)},
             weights={'Body': 1.0, 'Beacon': 2.0},
             nodes=lambda: {'Body': ((0, 0, 0), CE), **SP.beacon_nodes(CE_BEACON, CE),
                            'Way_Out': (CE_EXIT, CE)}),
    LT: dict(build=build_lift_table,
             proxies=lift_table_proxies,
             lods={'Body': (0.30, 'proxy')},
             weights={'Body': 1.0},
             nodes=lambda: {'Body': ((0, 0, 0), LT), 'LoadSocket': (_uz(LT, 'LoadSocket'), LT)}),
}


def build_piece(name, coll=None):
    """Build one prop's objects (named after their nodes) -- also used by other scripts' previews."""
    build_materials()
    return PIECES[name]['build'](coll)


def _measure_values(name):
    def preview(lods):
        lod0 = [ls[0] for ls in lods.values()]
        lo, hi = L.bounds(lod0)
        info = [f'bounding box authored x {lo[0]:+.3f} .. {hi[0]:+.3f}, y {lo[1]:+.3f} .. {hi[1]:+.3f}, '
                f'z {lo[2]:+.3f} .. {hi[2]:+.3f}']
        if name == LT:
            vals = {'table_width': 2 * LT_HX, 'table_length': 2 * LT_HY, 'table_top': LT_TOP}
            info += lift_table_envelope()
            extras = [dict(name='entry (truck view)', loc=(0.0, -3.2, 1.2), target=(0.0, 0.0, 0.0), lens=35),
                      dict(name='control post', loc=(POST[0] - 1.2, POST[1] - 0.9, 1.4),
                           target=(POST[0], POST[1], 0.9), lens=40),
                      dict(name='pit from below the floor', loc=(1.6, -1.8, -0.9), target=(0.0, 0.0, -0.12),
                           lens=35)]
        else:
            vals = {'length': 2 * CE_HX, 'depth': 2 * CE_HY, 'out_table': CE_OUT_Z}
            extras = [dict(name='magazine', loc=(-2.4, -1.6, 1.6), target=(-0.8, 0.0, 0.8), lens=35),
                      dict(name='control column', loc=(0.9, -1.6, 1.5), target=(0.4, -0.55, 1.15), lens=35),
                      dict(name='out-table, carton', loc=(2.2, -1.2, 1.5), target=(0.9, 0.0, 0.9), lens=35),
                      dict(name='air unit, front lower panel', loc=(-0.6, -1.6, 0.9), target=(-0.2, -0.5, 0.5),
                           lens=35)]
        return {'values': vals, 'info': info, 'extras': extras}
    return preview


if __name__ == '__main__':
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser(add_help=False)
    ap.add_argument('--piece', required=True, choices=sorted(PIECES))
    known, rest = ap.parse_known_args(argv)
    sys.argv = sys.argv[:sys.argv.index('--') + 1] + rest if '--' in sys.argv else sys.argv
    piece = PIECES[known.piece]
    SP.station_main(known.piece, lambda: build_piece(known.piece), piece['lods'], piece['nodes'](), piece['weights'],
                    turn=SP.STATION_TURN, proxies=piece['proxies'], proxy_reach=0.08,
                    preview=_measure_values(known.piece))
