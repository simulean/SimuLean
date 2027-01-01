"""
SimuLean asset: the stations of the Education pack's practicals that the rest of the library does not have -- a laundry
(washing machine, tumble dryer, loading and folding tables, the linen trolley), the tills of a supermarket (with a
cashier, self-service) and the cross-cut saw of a small workshop.  Simple models: each must be known from above and from
twenty metres by its outline and its colour.

    --piece WashingMachine      industrial washer-extractor, 1.10 x 1.10 x 1.55: low, white, a small steel door, blue
                                control panel and blue top with the dosing hopper
            TumbleDryer         1.25 x 1.25 x 2.45: tall, grey, a large glass door, orange band and top, lint drawer, the
                                air duct on its roof
            LinenLoadingTable   sorting table with a heap of dirty linen and, in front, the floor scale where the trolley
                                stands
            FoldingTable        white table with stacks of folded linen
            LinenTrolley        ITEM: plastic tub on four castors, full of linen; leading end on Unity +Z
            CheckoutTill        till with a cashier: belt, scanner, cashier's chair behind, bagging end, lane light
            SelfCheckout        self-service till: a kiosk with a large screen between a basket shelf and the bagging scale
            CrosscutSaw         roller table, fence and a hooded saw on a column

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/practicals_props.py -- --piece WashingMachine [--look] [--baked]
            [--quick] [--bake 2048] [--save 1024] [--cpu] [--out DIR]

Outputs
    Assets/SimuLean.Packs/Education/Art/Models/<Piece>/<Piece>.fbx   (+ 5 PNG maps)
    Tools/Blender/build/<Piece>.blend

Specs: Tools/Blender/specs/<Piece>.json (sizes and places are read from them).

Station frame (all but the trolley): authored front = -Y, flow along +X, exported turned 180 deg (station_parts
.STATION_TURN), so Unity (x, y, z) = authored (x, z, y).  Origin on the floor at the centre of the machine or table.  The
trolley is an item: authored front -Y, turn 0, so its leading end is on Unity +Z; pivot at the centre of its base.

Hierarchy (every name is a bare Transform; Body carries <name>_LOD0/1/2)
    <Piece>                     root
    |- Body                     everything (static)
    |- Place_Occupant_Stand_0   the load: the trolley in front of the machine; the shopper in front of the till; the wood
    |                           on the saw's table
    '- Place_Staff_Work_0       who works there
"""

import math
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


def build_materials():
    MATS.update({
        'White': M.paint('White', (0.74, 0.75, 0.75), rough=0.38, wear=0.1, dirt=0.25),
        'Grey': M.paint('Grey', (0.34, 0.35, 0.36), rough=0.42, wear=0.15, dirt=0.3),
        'Dark': M.paint('Dark', (0.035, 0.037, 0.04), rough=0.5, wear=0.2, dirt=0.3),
        'Blue': M.paint('Blue', (0.03, 0.16, 0.50), rough=0.35, wear=0.1, dirt=0.25),
        'Orange': M.paint('Orange', (0.85, 0.23, 0.015), rough=0.35, wear=0.1, dirt=0.25),
        'Green': M.paint('Green', (0.04, 0.36, 0.14), rough=0.35, wear=0.1, dirt=0.25),
        'Red': M.paint('Red', (0.62, 0.035, 0.03), rough=0.35, wear=0.1, dirt=0.25),
        'Steel': M.dark_steel('Steel', color=(0.58, 0.59, 0.60), rough=0.3, metal=0.9),
        'Black': M.plastic('Black'),
        'Rubber': M.rubber('Rubber'),
        'Glass': M.glass('Glass', tint=(0.05, 0.08, 0.11)),
        'Tub': M.plastic('Tub', color=(0.06, 0.38, 0.36), rough=0.5),
        'Linen': M.plastic('Linen', color=(0.80, 0.80, 0.77), rough=0.9),
        'LinenBlue': M.plastic('LinenBlue', color=(0.36, 0.54, 0.70), rough=0.9),
        'LinenGreen': M.plastic('LinenGreen', color=(0.36, 0.58, 0.45), rough=0.9),
        'LinenDirty': M.plastic('LinenDirty', color=(0.47, 0.44, 0.37), rough=0.95),
        'Wood': M.wood('Wood', color=(0.50, 0.33, 0.17), grain='x', dirt=0.4),
        'Screen': M.lens('Screen', (0.10, 0.32, 0.55)),
        'LampWhite': M.lens('LampWhite', (0.95, 0.95, 0.90)),
        'LampGreen': M.lens('LampGreen', (0.10, 0.85, 0.30)),
    })


def uz(piece, key):
    x, y, z = L.socket(piece, key)
    return (x, z, y)


def box(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((x0, y0, z0), (x1, y1, z1), mat)


def disc(p, x, z, y0, y1, r, mat, n=24):
    """A short cylinder along Y: a door, a knob, a wheel seen from the front."""
    p.cylinder((x, y0, z), (x, y1, z), r, mat, n=n)


# =============================================================================
# the laundry
# =============================================================================

def washing_machine(p):
    hx, hy, h = 0.55, 0.55, 1.42
    box(p, -hx + 0.03, hx - 0.03, -hy + 0.06, hy - 0.03, 0.0, 0.12, 'Dark')              # plinth
    box(p, -hx, hx, -hy + 0.02, hy, 0.12, h, 'White')
    box(p, -hx, hx, -hy, hy, h, h + 0.05, 'Blue')                                        # top
    box(p, -hx + 0.01, hx - 0.01, -hy, -hy + 0.02, 1.16, h, 'Blue')                      # control panel
    box(p, 0.05, 0.40, -hy - 0.006, -hy, 1.22, 1.36, 'Screen')
    for x in (-0.40, -0.26, -0.12):
        disc(p, x, 1.29, -hy - 0.025, -hy, 0.035, 'White', 12)
    # the door: a steel ring and a small round glass, hinge and handle
    disc(p, 0.0, 0.66, -hy - 0.03, -hy + 0.02, 0.36, 'Steel', 28)
    disc(p, 0.0, 0.66, -hy - 0.055, -hy - 0.03, 0.30, 'Dark', 28)
    disc(p, 0.0, 0.66, -hy - 0.065, -hy - 0.055, 0.22, 'Glass', 24)
    box(p, 0.27, 0.36, -hy - 0.075, -hy - 0.03, 0.58, 0.74, 'Black')
    box(p, -0.41, -0.33, -hy - 0.045, -hy + 0.02, 0.50, 0.82, 'Steel')
    # on the top: the dosing hopper with its lid, the water pipes
    box(p, -0.42, -0.08, 0.0, 0.40, h + 0.05, h + 0.13, 'White')
    for x in (0.20, 0.34):
        p.cylinder((x, 0.42, h + 0.04), (x, 0.42, h + 0.12), 0.03, 'Steel', n=10)


def washing_machine_far(p):
    hx, hy, h = 0.55, 0.55, 1.42
    box(p, -hx, hx, -hy, hy, 0.0, h, 'White')
    box(p, -hx, hx, -hy, hy, h, h + 0.05, 'Blue')
    disc(p, 0.0, 0.66, -hy - 0.05, -hy, 0.34, 'Dark', 12)
    box(p, -0.42, -0.08, 0.0, 0.40, h + 0.05, h + 0.13, 'White')


def tumble_dryer(p):
    hx, hy, h = 0.625, 0.60, 2.02
    box(p, -hx + 0.03, hx - 0.03, -hy + 0.06, hy - 0.03, 0.0, 0.10, 'Dark')
    box(p, -hx, hx, -hy + 0.02, hy, 0.10, h, 'Grey')
    box(p, -hx, hx, -hy, hy, h, h + 0.05, 'Orange')                                      # top
    box(p, -hx + 0.01, hx - 0.01, -hy, -hy + 0.02, 1.76, h, 'Orange')                    # control band
    box(p, -0.15, 0.20, -hy - 0.006, -hy, 1.82, 1.96, 'Screen')
    disc(p, 0.38, 1.89, -hy - 0.025, -hy, 0.045, 'White', 12)
    # the door: nearly as wide as the machine, most of it glass
    disc(p, 0.0, 1.14, -hy - 0.035, -hy + 0.02, 0.53, 'White', 32)
    disc(p, 0.0, 1.14, -hy - 0.050, -hy - 0.035, 0.44, 'Glass', 28)
    box(p, 0.40, 0.52, -hy - 0.075, -hy - 0.03, 1.02, 1.26, 'Black')
    # the lint drawer
    box(p, -hx + 0.06, hx - 0.06, -hy - 0.005, -hy + 0.02, 0.16, 0.52, 'White')
    for k in range(4):
        box(p, -hx + 0.12, hx - 0.12, -hy - 0.015, -hy - 0.005, 0.22 + 0.075 * k, 0.25 + 0.075 * k, 'Dark')
    # the air duct: up from the roof and away to the back
    p.cylinder((0.0, 0.10, h + 0.04), (0.0, 0.10, h + 0.10), 0.23, 'Steel', n=20)
    p.sweep([(0.0, 0.10, h + 0.08), (0.0, 0.10, h + 0.16), (0.0, 0.17, h + 0.235), (0.0, 0.28, h + 0.26), (0.0, hy, h + 0.26)],
            [(0.165 * math.cos(a), 0.165 * math.sin(a)) for a in [2 * math.pi * i / 16 for i in range(16)]], 'Steel',
            side=(1, 0, 0))


def tumble_dryer_far(p):
    hx, hy, h = 0.625, 0.60, 2.02
    box(p, -hx, hx, -hy, hy, 0.0, h, 'Grey')
    box(p, -hx, hx, -hy, hy, h, h + 0.05, 'Orange')
    disc(p, 0.0, 1.14, -hy - 0.045, -hy, 0.50, 'Glass', 12)
    p.cylinder((0.0, 0.0, h + 0.24), (0.0, hy, h + 0.24), 0.16, 'Steel', n=8)


def table(p, hx, hy, top, mat, shelf=True, t=0.04):
    for x in (-hx + 0.06, hx - 0.06):
        for y in (-hy + 0.06, hy - 0.06):
            box(p, x - 0.025, x + 0.025, y - 0.025, y + 0.025, 0.0, top - t, 'Steel')
    if shelf:
        box(p, -hx + 0.05, hx - 0.05, -hy + 0.05, hy - 0.05, 0.22, 0.25, 'Steel')
    box(p, -hx, hx, -hy, hy, top - t, top, mat)


HEAP = ((-0.55, 0.05, 0.24, 'LinenDirty'), (-0.22, -0.05, 0.27, 'Linen'), (0.10, 0.08, 0.25, 'LinenDirty'),
        (-0.40, 0.18, 0.20, 'LinenBlue'), (0.35, 0.0, 0.20, 'LinenBlue'), (0.58, 0.12, 0.17, 'LinenDirty'))


def linen_loading_table(p):
    hx, hy, top = 0.95, 0.42, 0.85
    table(p, hx, hy, top, 'Steel')
    for lo, hi in (((-hx, hy - 0.03), (hx, hy)), ((-hx, -hy), (-hx + 0.03, hy)), ((hx - 0.03, -hy), (hx, hy))):
        box(p, lo[0], hi[0], lo[1], hi[1], top, top + 0.22, 'Red')                       # rim on three sides
    with p.no_bevel():
        for x, y, r, mat in HEAP:
            p.sphere((x, y, top + 0.45 * r), r, mat, u=10, v=6, scale=(1.15, 0.95, 0.62))
    for x in (-0.55, 0.0, 0.55):                                                         # bags waiting below
        with p.no_bevel():
            p.sphere((x, 0.05, 0.42), 0.20, 'LinenDirty' if x else 'LinenBlue', u=10, v=6, scale=(1.1, 1.0, 0.85))
    # the floor scale in front, where the trolley stands, and its display
    sx, sy, sz = uz('LinenLoadingTable', 'Place_Occupant_Stand_0')
    box(p, sx - 0.45, sx + 0.45, sy - 0.50, sy + 0.50, 0.0, sz, 'Dark')
    box(p, sx - 0.41, sx + 0.41, sy - 0.46, sy + 0.46, sz - 0.004, sz + 0.002, 'Steel')
    x = sx + 0.52
    p.cylinder((x, sy + 0.35, 0.0), (x, sy + 0.35, 1.15), 0.025, 'Steel', n=10)
    box(p, x - 0.05, x + 0.05, sy + 0.30, sy + 0.40, 0.0, 0.02, 'Dark')
    box(p, x - 0.13, x + 0.13, sy + 0.32, sy + 0.38, 1.12, 1.30, 'Dark')
    box(p, x - 0.10, x + 0.10, sy + 0.314, sy + 0.32, 1.15, 1.27, 'LampGreen')


def linen_loading_table_far(p):
    hx, hy, top = 0.95, 0.42, 0.85
    box(p, -hx, hx, -hy, hy, top - 0.04, top, 'Steel')
    box(p, -hx, hx, hy - 0.03, hy, top, top + 0.22, 'Red')
    for x in (-hx + 0.04, hx - 0.04):
        for y in (-hy + 0.04, hy - 0.04):
            box(p, x - 0.03, x + 0.03, y - 0.03, y + 0.03, 0.0, top - 0.04, 'Steel')
    # the linen keeps its round shape (a box around it bakes the gaps between the bags as stains) and is a little larger
    # than the bags, so that every ray of the transfer starts outside them
    for x, y, r, mat in HEAP:
        p.sphere((x, y, top + 0.45 * r), 1.2 * r, mat, u=6, v=3, scale=(1.15, 0.95, 0.62))
    for x in (-0.55, 0.0, 0.55):
        p.sphere((x, 0.05, 0.42), 0.24, 'LinenDirty' if x else 'LinenBlue', u=6, v=3, scale=(1.1, 1.0, 0.85))
    sx, sy, sz = uz('LinenLoadingTable', 'Place_Occupant_Stand_0')
    box(p, sx - 0.45, sx + 0.45, sy - 0.50, sy + 0.50, 0.0, sz, 'Steel')


STACKS = ((-0.95, 0.18, 9, 'Linen'), (-0.55, 0.18, 6, 'LinenBlue'), (-0.15, 0.18, 8, 'Linen'), (0.25, 0.18, 5, 'LinenGreen'),
          (0.65, 0.18, 7, 'LinenBlue'), (1.00, 0.18, 4, 'Linen'))


def folding_table(p):
    hx, hy, top = 1.25, 0.50, 0.90
    table(p, hx, hy, top, 'White')
    box(p, -hx, hx, -hy - 0.004, -hy + 0.02, top - 0.05, top + 0.004, 'Green')           # edge band
    for x, y, n, mat in STACKS:                                                          # folded linen, sheet by sheet
        for k in range(n):
            s = 0.006 * ((k * 7) % 3 - 1)
            box(p, x - 0.16 + s, x + 0.16 + s, y - 0.21, y + 0.21, top + 0.032 * k + 0.002, top + 0.032 * (k + 1), mat)
    box(p, -0.45, 0.45, -0.42, -0.10, top, top + 0.012, 'Linen')                         # the sheet being folded
    box(p, 0.05, 0.45, -0.42, -0.10, top + 0.012, top + 0.028, 'Linen')
    for x in (-0.75, 0.0, 0.75):
        box(p, x - 0.25, x + 0.25, -0.25, 0.25, 0.25, 0.42, 'Linen' if x else 'LinenBlue')


def folding_table_far(p):
    hx, hy, top = 1.25, 0.50, 0.90
    box(p, -hx, hx, -hy, hy, top - 0.05, top, 'White')
    for x in (-hx + 0.06, hx - 0.06):
        box(p, x - 0.03, x + 0.03, -hy + 0.04, hy - 0.04, 0.0, top - 0.05, 'Steel')
    box(p, -1.0, 1.0, -0.25, 0.25, 0.25, 0.42, 'Linen')
    for x, y, n, mat in STACKS:
        box(p, x - 0.16, x + 0.16, y - 0.21, y + 0.21, top, top + 0.032 * n, mat)


LOAD = ((-0.08, -0.20, 0.20, 'Linen'), (0.09, 0.02, 0.20, 'LinenBlue'), (-0.07, 0.21, 0.19, 'Linen'), (0.10, -0.25, 0.15, 'LinenGreen'),
        (0.10, 0.27, 0.14, 'Linen'))


def linen_trolley(p):
    """Authored as a vehicle: the leading end on -Y."""
    hx, hy, z0, z1 = 0.29, 0.44, 0.22, 0.74
    p.loft([[(x * sx, y * sy, z) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            for x, y, z in ((hx - 0.05, hy - 0.05, z0), (hx, hy, z1))], 'Tub', cap0=True, cap1=False)
    p.loft([[(x * sx, y * sy, z) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            for x, y, z in ((hx, hy, z1), (hx + 0.02, hy + 0.02, z1), (hx + 0.02, hy + 0.02, z1 + 0.03),
                            (hx - 0.03, hy - 0.03, z1 + 0.03), (hx - 0.03, hy - 0.03, z1 - 0.08))], 'Tub', cap0=False, cap1=True)
    with p.no_bevel():
        for x, y, r, mat in LOAD:
            p.sphere((x, y, z1 - 0.01), r, mat, u=9, v=6, scale=(0.95, 1.0, 0.62))
    box(p, -hx + 0.03, hx - 0.03, -hy + 0.04, hy - 0.04, z0 - 0.05, z0, 'Steel')
    for x in (-hx + 0.08, hx - 0.08):
        for y in (-hy + 0.10, hy - 0.10):
            with p.no_bevel():
                p.cylinder((x - 0.02, y, 0.065), (x + 0.02, y, 0.065), 0.065, 'Rubber', n=12)
            box(p, x - 0.03, x + 0.03, y - 0.03, y + 0.03, 0.10, z0 - 0.05, 'Steel')
    for x in (-0.24, 0.24):                                                              # push handle, at the back
        p.sweep([(x, hy - 0.02, z1), (x, hy + 0.06, z1 + 0.16)], [(-0.012, -0.012), (0.012, -0.012), (0.012, 0.012), (-0.012, 0.012)], 'Steel')
    p.cylinder((-0.27, hy + 0.06, z1 + 0.16), (0.27, hy + 0.06, z1 + 0.16), 0.016, 'Black', n=8)


def linen_trolley_far(p):
    hx, hy, z0, z1 = 0.29, 0.44, 0.20, 0.77
    p.loft([[(x * sx, y * sy, z) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            for x, y, z in ((hx - 0.05, hy - 0.05, z0), (hx + 0.02, hy + 0.02, z1))], 'Tub')
    for x, y, r, mat in LOAD:
        p.sphere((x, y, 0.73), 1.12 * r, mat, u=6, v=3, scale=(0.95, 1.0, 0.62))
    for x in (-hx + 0.08, hx - 0.08):
        for y in (-hy + 0.10, hy - 0.10):
            box(p, x - 0.03, x + 0.03, y - 0.05, y + 0.05, 0.0, z0, 'Rubber')
    box(p, -0.27, 0.27, hy + 0.03, hy + 0.06, z1, z1 + 0.14, 'Steel')


# =============================================================================
# the supermarket
# =============================================================================

def lane_light(p, x, y, top, mat, lamp):
    """The post over a till with its lit box: what tells an open lane from afar."""
    p.cylinder((x, y, 0.0), (x, y, top - 0.10), 0.03, 'Steel', n=10)
    box(p, x - 0.16, x + 0.16, y - 0.10, y + 0.10, top - 0.26, top, mat)
    box(p, x - 0.13, x + 0.13, y - 0.106, y - 0.10, top - 0.23, top - 0.03, lamp)


def checkout_till(p):
    x0, x1, y0, y1, top = -1.50, 1.50, -0.42, 0.18, 0.88
    box(p, x0 + 0.04, x1 - 0.04, y0 + 0.05, y1 - 0.03, 0.0, 0.10, 'Dark')
    box(p, x0, x1, y0 + 0.02, y1, 0.10, top - 0.04, 'White')
    box(p, x0, x1, y0, y0 + 0.02, 0.52, 0.66, 'Red')                                     # band on the shopper's side
    box(p, x0, x1, y0, y1, top - 0.04, top - 0.012, 'Steel')
    box(p, x0 + 0.05, 0.20, y0 + 0.07, y1 - 0.07, top - 0.012, top, 'Rubber')            # belt
    for x in (-1.0, -0.45):
        box(p, x, x + 0.03, y0 + 0.09, y1 - 0.09, top, top + 0.035, 'Red')               # dividers between shoppers
    box(p, 0.25, 0.62, y0 + 0.10, y1 - 0.10, top - 0.012, top, 'Glass')                  # scanner
    box(p, 0.62, 0.66, y0 + 0.14, y1 - 0.14, top, top + 0.16, 'Dark')
    # bagging end: a sunk tray and its rim
    box(p, 0.72, x1 - 0.03, y0 + 0.05, y1 - 0.03, top - 0.012, top - 0.004, 'Dark')
    box(p, x1 - 0.03, x1, y0, y1, top - 0.012, top + 0.10, 'Steel')
    # the cashier's side: cash drawer, screen, card reader, chair
    box(p, 0.10, 0.75, y1, y1 + 0.38, 0.62, 0.68, 'White')
    box(p, 0.15, 0.70, y1 + 0.02, y1 + 0.30, 0.68, 0.80, 'Dark')
    p.cylinder((0.78, y1 - 0.03, top - 0.01), (0.78, y1 - 0.03, top + 0.28), 0.02, 'Steel', n=8)
    box(p, 0.58, 0.98, y1 - 0.045, y1 - 0.01, top + 0.26, top + 0.54, 'Black')
    box(p, 0.60, 0.96, y1 - 0.01, y1 - 0.004, top + 0.28, top + 0.52, 'Screen')
    box(p, 0.30, 0.40, y0 + 0.01, y0 + 0.08, top, top + 0.16, 'Black')
    cx, cy = 0.42, 0.80
    p.cylinder((cx, cy, 0.0), (cx, cy, 0.05), 0.24, 'Dark', n=12)
    p.cylinder((cx, cy, 0.05), (cx, cy, 0.56), 0.03, 'Steel', n=8)
    box(p, cx - 0.21, cx + 0.21, cy - 0.20, cy + 0.20, 0.56, 0.63, 'Blue')
    box(p, cx - 0.20, cx + 0.20, cy + 0.20, cy + 0.25, 0.68, 1.02, 'Blue')
    box(p, cx - 0.03, cx + 0.03, cy + 0.20, cy + 0.23, 0.58, 0.72, 'Steel')
    lane_light(p, 1.30, y1 + 0.10, 2.10, 'Red', 'LampWhite')


def checkout_till_far(p):
    x0, x1, y0, y1, top = -1.50, 1.50, -0.42, 0.18, 0.88
    box(p, x0, x1, y0, y1, 0.0, top - 0.01, 'White')
    box(p, x0 + 0.05, 0.20, y0 + 0.07, y1 - 0.07, top - 0.01, top, 'Rubber')
    box(p, 0.72, x1 - 0.03, y0 + 0.05, y1 - 0.03, top - 0.01, top, 'Dark')
    box(p, 0.58, 0.98, y1 - 0.045, y1 - 0.004, top + 0.10, top + 0.54, 'Black')
    box(p, 0.21, 0.63, 0.60, 1.00, 0.50, 0.63, 'Blue')
    box(p, 0.22, 0.62, 1.00, 1.05, 0.50, 1.02, 'Blue')
    box(p, 1.27, 1.33, y1 + 0.07, y1 + 0.13, 0.0, 1.90, 'Steel')
    box(p, 1.14, 1.46, y1, y1 + 0.20, 1.84, 2.10, 'Red')


def self_checkout(p):
    top = 0.80
    # basket shelf | kiosk | bagging scale
    box(p, -0.95, -0.35, -0.28, 0.26, 0.0, top - 0.10, 'White')
    box(p, -0.97, -0.33, -0.30, 0.28, top - 0.10, top - 0.06, 'Green')
    box(p, -0.33, 0.33, -0.30, 0.30, 0.0, 1.02, 'Grey')
    box(p, -0.27, 0.27, -0.33, 0.10, 1.02, 1.05, 'Glass')                                # flat scanner
    box(p, -0.33, 0.33, 0.10, 0.30, 1.02, 1.30, 'Grey')
    p.box((0.0, 0.10, 1.50), (0.52, 0.07, 0.44), 'Black', rot=None)
    box(p, -0.23, 0.23, 0.055, 0.065, 1.31, 1.69, 'Screen')
    box(p, 0.16, 0.30, -0.34, -0.30, 0.72, 0.92, 'Black')                                # card reader
    box(p, -0.26, 0.05, -0.306, -0.30, 0.60, 0.68, 'Dark')                               # change and receipt slots
    box(p, -0.26, 0.05, -0.306, -0.30, 0.76, 0.80, 'LampGreen')
    box(p, 0.35, 0.95, -0.30, 0.28, 0.0, 0.52, 'White')
    box(p, 0.35, 0.95, -0.30, 0.28, 0.52, 0.56, 'Steel')
    for x in (0.40, 0.90):                                                               # bag frame
        p.cylinder((x, 0.20, 0.56), (x, 0.20, 1.15), 0.014, 'Steel', n=8)
        p.cylinder((x, 0.20, 1.14), (x, -0.12, 1.14), 0.014, 'Steel', n=8)
    box(p, 0.46, 0.84, -0.10, 0.16, 0.56, 1.00, 'Green')                                 # the shop's bag
    # its light: green, on a thin post
    p.cylinder((0.25, 0.22, 1.30), (0.25, 0.22, 1.92), 0.02, 'Steel', n=8)
    p.cylinder((0.25, 0.22, 1.92), (0.25, 0.22, 2.10), 0.07, 'LampGreen', n=14)


def self_checkout_far(p):
    top = 0.80
    box(p, -0.95, -0.33, -0.28, 0.26, 0.0, top - 0.09, 'White')
    box(p, -0.97, -0.33, -0.30, 0.28, top - 0.09, top - 0.06, 'Green')
    box(p, -0.33, 0.33, -0.30, 0.30, 0.0, 1.05, 'Grey')
    box(p, -0.26, 0.26, 0.065, 0.30, 1.05, 1.72, 'Black')
    box(p, -0.23, 0.23, 0.055, 0.065, 1.31, 1.69, 'Screen')
    box(p, 0.33, 0.95, -0.30, 0.28, 0.0, 0.56, 'White')
    box(p, 0.46, 0.84, -0.10, 0.16, 0.56, 1.00, 'Green')
    box(p, 0.19, 0.31, 0.16, 0.28, 1.72, 2.10, 'LampGreen')


# =============================================================================
# the workshop
# =============================================================================

def crosscut_saw(p):
    hx, y0, y1, top = 1.45, -0.30, 0.30, 0.86
    for x in (-hx + 0.10, -0.42, 0.42, hx - 0.10):
        for y in (y0 + 0.03, y1 - 0.03):
            box(p, x - 0.03, x + 0.03, y - 0.03, y + 0.03, 0.0, top - 0.10, 'Green')
    for y in (y0, y1 - 0.05):
        box(p, -hx, hx, y, y + 0.05, top - 0.12, top - 0.01, 'Green')                    # side channels
    with p.no_bevel():
        for x in [s * (0.52 + 0.17 * k) for s in (-1, 1) for k in range(6)]:
            p.cylinder((x, y0 + 0.05, top - 0.035), (x, y1 - 0.05, top - 0.035), 0.035, 'Steel', n=10)
    box(p, -0.42, 0.42, y0 - 0.12, y1 + 0.25, top - 0.06, top, 'Steel')                  # saw table
    box(p, -0.015, 0.015, y0 - 0.10, y1, top - 0.002, top + 0.002, 'Black')              # the cut
    box(p, -0.40, 0.40, y0 - 0.04, y1 + 0.20, 0.10, top - 0.06, 'Green')                 # cabinet with the motor
    box(p, -0.30, 0.30, y0 - 0.05, y0 - 0.04, 0.30, 0.62, 'Dark')
    box(p, -hx, -0.10, y1 - 0.02, y1 + 0.02, top, top + 0.10, 'Wood')                    # fence
    box(p, 0.10, hx, y1 - 0.02, y1 + 0.02, top, top + 0.10, 'Wood')
    # column, arm over the table, the blade in its hood, handle
    box(p, -0.09, 0.09, y1 + 0.06, y1 + 0.24, top, 1.52, 'Green')
    box(p, -0.07, 0.07, y0 - 0.02, y1 + 0.24, 1.40, 1.52, 'Green')
    with p.no_bevel():
        p.cylinder((-0.006, 0.02, 1.08), (0.006, 0.02, 1.08), 0.215, 'Steel', n=28)      # blade
    arc = [(0.02 + 0.25 * math.cos(a), 1.09 + 0.25 * math.sin(a)) for a in [math.pi * i / 10 for i in range(11)]]
    p.extrude(arc, 'X', -0.055, 0.055, 'Orange')                                         # hood
    p.cylinder((0.055, 0.02, 1.14), (0.32, 0.02, 1.14), 0.10, 'Dark', n=16)              # motor
    p.cylinder((-0.04, y0 - 0.02, 1.36), (-0.04, y0 - 0.20, 1.28), 0.018, 'Black', n=8)
    p.sweep([(0.0, 0.20, 1.25), (0.0, 0.42, 1.62), (0.0, y1 + 0.30, 1.62), (0.0, y1 + 0.30, 0.30)],
            [(0.05 * math.cos(a), 0.05 * math.sin(a)) for a in [2 * math.pi * i / 10 for i in range(10)]], 'Dark',
            side=(1, 0, 0))                                                              # dust hose
    box(p, 0.42, 0.50, y0 - 0.12, y0 - 0.02, 0.50, 0.80, 'Dark')                         # switch box
    disc(p, 0.46, 0.72, y0 - 0.145, y0 - 0.12, 0.025, 'Red', 12)


def crosscut_saw_far(p):
    hx, y0, y1, top = 1.45, -0.30, 0.30, 0.86
    box(p, -hx, hx, y0, y1, top - 0.12, top - 0.01, 'Steel')
    for x in (-hx + 0.10, hx - 0.10):
        box(p, x - 0.03, x + 0.03, y0, y1, 0.0, top - 0.12, 'Green')
    box(p, -0.42, 0.42, y0 - 0.12, y1 + 0.25, 0.0, top, 'Green')
    box(p, -hx, hx, y1 - 0.02, y1 + 0.02, top, top + 0.10, 'Wood')
    box(p, -0.09, 0.09, y1 + 0.06, y1 + 0.24, top, 1.52, 'Green')
    box(p, -0.07, 0.07, y0 - 0.02, y1 + 0.24, 1.40, 1.52, 'Green')
    box(p, -0.055, 0.055, -0.23, 0.27, 1.02, 1.34, 'Orange')
    box(p, 0.055, 0.32, -0.08, 0.12, 1.04, 1.24, 'Dark')


# =============================================================================
# pieces and the command line
# =============================================================================

# piece: (near model, far model, decimation of LOD1, bevel)
PIECES = {
    'WashingMachine': (washing_machine, washing_machine_far, 0.45, 0.012),
    'TumbleDryer': (tumble_dryer, tumble_dryer_far, 0.45, 0.012),
    'LinenLoadingTable': (linen_loading_table, linen_loading_table_far, 0.45, 0.006),
    'FoldingTable': (folding_table, folding_table_far, 0.45, 0.005),
    'LinenTrolley': (linen_trolley, linen_trolley_far, 0.45, 0.004),
    'CheckoutTill': (checkout_till, checkout_till_far, 0.45, 0.006),
    'SelfCheckout': (self_checkout, self_checkout_far, 0.45, 0.008),
    'CrosscutSaw': (crosscut_saw, crosscut_saw_far, 0.45, 0.005),
}
ITEMS = {'LinenTrolley'}                     # the vehicle frame, no places


def mk(name, fn, bevel):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40)
    return ob


def build_piece(piece):
    build_materials()
    return [mk('Body', PIECES[piece][0], PIECES[piece][3])]


def nodes(piece):
    n = {'Body': ((0, 0, 0), piece)}
    for key in L.load_spec(piece).get('sockets', {}):
        n[key] = (uz(piece, key), piece)
    return n


def preview(piece):
    def f(lods):
        extras = []
        if piece not in ITEMS:
            lo, hi = L.bounds([ls[0] for ls in lods.values()])
            extras = [dict(name='from above, 20 m', loc=(0.0, -13.0, 16.0), target=(0.0, 0.0, float(hi[2]) / 2), lens=160)]
        return {'nodes': [k for k in nodes(piece) if k.startswith('Place_')], 'extras': extras}
    return f


if __name__ == '__main__':
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser(add_help=False)
    ap.add_argument('--piece', required=True, choices=sorted(PIECES))
    known, rest = ap.parse_known_args(argv)
    sys.argv = sys.argv[:sys.argv.index('--') + 1] + rest
    near, far, ratio, _ = PIECES[known.piece]
    SP.station_main(known.piece, lambda: build_piece(known.piece), {'Body': (ratio, 'proxy')}, nodes(known.piece),
                    {'Body': 1.0}, turn=0.0 if known.piece in ITEMS else SP.STATION_TURN,
                    proxies=lambda: {('Body', 2): mk('Body_P2', far, 0.0)}, proxy_reach=0.10, preview=preview(known.piece))
