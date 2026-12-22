"""
SimuLean asset: rotary filler inside a glazed guard -- the visual of a Continuous FlowSink (the filling demand of a
line) and, later, of the filler that turns the flow into items (bottles, cartons).  Generic, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/rotary_filler.py -- [--look] [--quick] [--bake 2048] [--save 1024]

Outputs
    Assets/SimuLean.Packs/Continuous/Art/Models/RotaryFiller/RotaryFiller.fbx   (+ 5 PNG maps)
    Tools/Blender/build/RotaryFiller.blend

Real-world reference: compact rotary gravity / volumetric fillers of dairies and juice plants: a stainless base
cabinet, a carousel of filling valves hanging under a ring-shaped product bowl fed through a rotary joint on the
roof, containers led in and out by star wheels from a chain conveyor running past the front, a guard of stainless
posts and clear panels with doors, an HMI on a swing arm, a stack light.  Carousel of 16 valves on a 0.48 m radius.

Frame (station_parts): authored flow along +X, front (doors, HMI, conveyor) on -Y, +Z up; exported turned 180 deg,
so an authored point (x, y, z) is Unity (x, z, y).  Pivot on the floor at the carousel axis.

Node contract:
    RotaryFiller         root
    |- Body              cabinet, guard, conveyor, star wheels, rotary joint, piping, HMI (static)
    |- Carousel          the turret: table, valves, product bowl; pivot on the axis at the table (Unity (0, 0.98, 0)):
    |                    rotate about local Unity Y (endless, either way: the view picks the sense of travel)
    |- Beacon / Lamp_*   stack light on the roof (station_parts)
    |- InletSocket       open face of the product inlet union, -X over the roof (Unity (-1.30, 2.45, 0)), facing -X
    |- Way_In       where containers come in on the conveyor, -X end (Unity (-1.90, 1.00, -0.48))
    '- Way_Out        where they leave, +X end (Unity (1.90, 1.00, -0.48))
"""

import os
import sys
from math import pi, cos, sin

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

from simulean_kit import Part, finish       # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
import station_parts as SP                  # noqa: E402
import process_parts as PP                  # noqa: E402

NAME = 'RotaryFiller'
N_VALVES = int(L.value(NAME, 'valves'))
RC = L.value(NAME, 'carousel_radius')
CONV_Z = L.value(NAME, 'conveyor_top')
GUARD_Z = L.value(NAME, 'guard_top')
INLET = L.from_unity(L.socket(NAME, 'InletSocket'), SP.STATION_TURN)
ENTRY = L.from_unity(L.socket(NAME, 'Way_In'), SP.STATION_TURN)
EXIT = L.from_unity(L.socket(NAME, 'Way_Out'), SP.STATION_TURN)
CONV_Y = ENTRY[1]
TABLE_Z = 0.98                     # cabinet top / carousel table
CX0, CX1, CY0, CY1 = -0.85, 0.85, -0.65, 0.75       # cabinet
GX0, GX1, GY0, GY1 = -0.95, 0.95, -0.75, 0.85       # guard posts
BOWL_Z0, BOWL_Z1 = 1.62, 1.80
BEACON_BASE = (0.75, 0.70, GUARD_Z + 0.04)

MATS = {}


def build_materials():
    MATS.update(PP.materials())
    MATS['Orange'] = M.paint('Orange', (0.85, 0.20, 0.01), rough=0.32, wear=0.35)
    MATS['Chain'] = M.plastic('Chain', color=(0.06, 0.07, 0.08), rough=0.45)
    MATS['Wear'] = M.plastic('Wear', color=(0.75, 0.76, 0.74), rough=0.5)              # UHMW guides, star wheels
    MATS.update(SP.beacon_materials(M))


def mk(name, fn, bevel=0.003, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    return ob


def cabinet(p):
    p.box_minmax((CX0, CY0, 0.10), (CX1, CY1, TABLE_Z - 0.03), 'Satin')
    p.box_minmax((CX0 - 0.03, CY0 - 0.03, TABLE_Z - 0.03), (CX1 + 0.03, CY1 + 0.03, TABLE_Z), 'Shell')   # table top
    for i, (a, b) in enumerate(((CX0 + 0.04, -0.01), (0.01, CX1 - 0.04))):                      # doors
        p.box_minmax((a, CY0 - 0.008, 0.16), (b, CY0, TABLE_Z - 0.08), 'Shell')
        hx = b - 0.06 if i == 0 else a + 0.04
        p.box_minmax((hx, CY0 - 0.03, 0.50), (hx + 0.02, CY0 - 0.008, 0.66), 'Black')
    for x in (CX0 + 0.08, CX1 - 0.08):
        for y in (CY0 + 0.08, CY1 - 0.08):
            p.cylinder((x, y, 0.025), (x, y, 0.10), 0.02, 'Bright', n=8)
            p.cylinder((x, y, 0.0), (x, y, 0.025), 0.05, 'Black', n=14)


def conveyor(p):
    x0, x1 = ENTRY[0], EXIT[0]
    y = CONV_Y
    p.box_minmax((x0, y - 0.07, CONV_Z - 0.12), (x1, y + 0.07, CONV_Z - 0.02), 'Satin')         # frame
    p.box_minmax((x0, y - 0.05, CONV_Z - 0.02), (x1, y + 0.05, CONV_Z), 'Chain')                  # slat chain
    for s in (-1, 1):                                                                            # side guides
        for z in (CONV_Z + 0.05, CONV_Z + 0.11):
            p.box_minmax((x0, y + s * 0.065 - 0.006, z - 0.012), (x1, y + s * 0.065 + 0.006, z + 0.012), 'Wear')
        for x in [x0 + 0.15 + 0.45 * k for k in range(int((x1 - x0) / 0.45))]:
            p.cylinder((x, y + s * 0.09, CONV_Z - 0.02), (x, y + s * 0.09, CONV_Z + 0.12), 0.007, 'Bright', n=6)
            p.cylinder((x, y + s * 0.09, CONV_Z + 0.08), (x, y + s * 0.072, CONV_Z + 0.08), 0.006, 'Bright', n=6)
    for x in (x0 + 0.12, x1 - 0.12):                                                             # legs outside
        p.cylinder((x, y, 0.06), (x, y, CONV_Z - 0.12), 0.025, 'Bright', n=10)
        p.cylinder((x, y, 0.0), (x, y, 0.06), 0.045, 'Black', n=14)
    for x in (x0, x1):                                                                           # end drives
        p.cylinder((x, y - 0.09, CONV_Z - 0.07), (x, y + 0.09, CONV_Z - 0.07), 0.05, 'Satin', n=16)
    p.cylinder((x1 - 0.05, y + 0.09, CONV_Z - 0.07), (x1 - 0.05, y + 0.25, CONV_Z - 0.07), 0.06, 'Grey', n=16)


def star_wheels(p):
    for sx in (-1, 1):
        cx, cy = sx * 0.62, CONV_Y + 0.14
        p.cylinder((cx, cy, TABLE_Z), (cx, cy, CONV_Z + 0.02), 0.03, 'Bright', n=10)
        for z in (CONV_Z + 0.03, CONV_Z + 0.09):
            ring = []
            n = 48
            for i in range(n):
                a = 2 * pi * i / n
                r = 0.20 - (0.045 if (i % 8) in (3, 4, 5) else 0.0)                              # six pockets
                ring.append((r * cos(a), r * sin(a)))
            p.extrude([(cx + u, cy + v) for u, v in ring], 'Z', z, z + 0.02, 'Wear')
        p.cylinder((cx, cy, CONV_Z + 0.11), (cx, cy, CONV_Z + 0.14), 0.04, 'Satin', n=12)


def guard(p):
    posts = [(GX0, GY0), (0.0, GY0), (GX1, GY0), (GX0, GY1), (GX1, GY1), (GX0, 0.05), (GX1, 0.05)]
    for (x, y) in posts:
        p.box_minmax((x - 0.025, y - 0.025, TABLE_Z), (x + 0.025, y + 0.025, GUARD_Z), 'Satin')
    t = 0.008
    p.box_minmax((GX0, GY1 - t, TABLE_Z + 0.05), (GX1, GY1, GUARD_Z - 0.05), 'Glass')              # back panel
    # sides and front doors: open frames (the carousel shows through, as on the library's other guarded machines)
    for x in (GX0, GX1):
        for z in (CONV_Z + 0.25, (CONV_Z + GUARD_Z) / 2 + 0.15, GUARD_Z - 0.03):
            p.box_minmax((x - 0.015, GY0, z - 0.015), (x + 0.015, GY1, z + 0.015), 'Satin')
    for (a, b) in ((GX0 + 0.03, -0.03), (0.03, GX1 - 0.03)):                                    # front doors
        for (u, v) in (((a, TABLE_Z + 0.05), (b, TABLE_Z + 0.09)), ((a, GUARD_Z - 0.09), (b, GUARD_Z - 0.05)),
                       ((a, 1.52), (b, 1.55)),
                       ((a, TABLE_Z + 0.05), (a + 0.04, GUARD_Z - 0.05)), ((b - 0.04, TABLE_Z + 0.05), (b, GUARD_Z - 0.05))):
            p.box_minmax((u[0], GY0 - 0.02, u[1]), (v[0], GY0, v[1]), 'Satin')                  # door frames
        hx = b - 0.10 if a < 0 else a + 0.08
        p.cylinder((hx, GY0 - 0.06, 1.25), (hx, GY0 - 0.06, 1.45), 0.012, 'Orange', n=10)
        for z in (1.25, 1.45):
            p.cylinder((hx, GY0 - 0.06, z), (hx, GY0 - 0.02, z), 0.009, 'Satin', n=8)
    for z in (TABLE_Z + 0.02, GUARD_Z - 0.02):                                                   # rails
        p.box_minmax((GX0, GY1 - 0.03, z - 0.02), (GX1, GY1, z + 0.02), 'Satin')
    # roof: a perimeter frame and the beam carrying the rotary joint (open from above)
    zr0, zr1 = GUARD_Z, GUARD_Z + 0.04
    for (a, b) in (((GX0 - 0.03, GY0 - 0.03), (GX1 + 0.03, GY0 + 0.03)), ((GX0 - 0.03, GY1 - 0.03), (GX1 + 0.03, GY1 + 0.03)),
                   ((GX0 - 0.03, GY0 - 0.03), (GX0 + 0.03, GY1 + 0.03)), ((GX1 - 0.03, GY0 - 0.03), (GX1 + 0.03, GY1 + 0.03)),
                   ((GX0, -0.05), (GX1, 0.05))):
        p.box_minmax((a[0], a[1], zr0), (b[0], b[1], zr1), 'Satin')


def product_feed(p):
    # rotary joint on the roof and the product line from -X
    p.cylinder((0, 0, GUARD_Z + 0.04), (0, 0, GUARD_Z + 0.16), 0.09, 'Bright', n=20)
    p.cylinder((0, 0, GUARD_Z + 0.16), (0, 0, GUARD_Z + 0.20), 0.07, 'Satin', n=20)
    p.cylinder((0, 0, BOWL_Z1 + 0.04), (0, 0, GUARD_Z), 0.045, 'Bright', n=14)                  # drop to the bowl
    face = (INLET[0], 0.0, INLET[2])
    back = PP.flange(p, face, (-1, 0, 0))
    PP.pipe(p, [back, (0.0, 0.0, INLET[2]), (0.0, 0.0, GUARD_Z + 0.20)], bend=0.12)
    PP.butterfly_valve(p, (INLET[0] + 0.40, 0.0, INLET[2]), (1, 0, 0), actuator=False)
    p.cylinder((INLET[0] + 0.12, 0, GUARD_Z + 0.04), (INLET[0] + 0.12, 0, INLET[2] - 0.04), 0.02, 'Satin', n=8)


def hmi(p):
    ax, ay = GX1, GY0                                                                            # swing arm from the corner post
    z = 1.62
    p.cylinder((ax, ay, z), (ax + 0.30, ay - 0.20, z), 0.025, 'Satin', n=10)
    p.cylinder((ax + 0.30, ay - 0.20, z), (ax + 0.30, ay - 0.20, z - 0.10), 0.025, 'Satin', n=10)
    bx, by = ax + 0.30, ay - 0.26
    p.box_minmax((bx - 0.22, by - 0.06, z - 0.42), (bx + 0.22, by + 0.02, z - 0.10), 'Satin')
    p.box_minmax((bx - 0.18, by - 0.068, z - 0.36), (bx + 0.18, by - 0.06, z - 0.14), 'Black')
    p.box_minmax((bx - 0.16, by - 0.072, z - 0.34), (bx + 0.16, by - 0.068, z - 0.16), 'Screen')
    p.cylinder((bx + 0.17, by - 0.06, z - 0.40), (bx + 0.17, by - 0.09, z - 0.40), 0.018, 'Orange', n=12)


def build_body():
    def f(p):
        cabinet(p)
        conveyor(p)
        star_wheels(p)
        guard(p)
        product_feed(p)
        hmi(p)
    return mk('Body', f)


def build_carousel():
    def f(p):
        p.lathe([(TABLE_Z, 0.12), (TABLE_Z + 0.04, 0.12)], 24, 'Satin', center=(0, 0, 0), axis='Z')       # hub
        p.lathe([(CONV_Z + 0.01, RC + 0.10), (CONV_Z + 0.04, RC + 0.10)], 48, 'Shell', center=(0, 0, 0),
                axis='Z')                                                                         # table
        p.cylinder((0, 0, TABLE_Z), (0, 0, BOWL_Z0), 0.08, 'Bright', n=16)                       # column
        p.lathe([(BOWL_Z0, 0.10), (BOWL_Z0 + 0.03, RC + 0.10), (BOWL_Z1 - 0.02, RC + 0.10), (BOWL_Z1, RC + 0.08),
                 (BOWL_Z1 + 0.04, 0.06)], 48, 'Shell', center=(0, 0, 0), axis='Z')                # product bowl
        for k in range(6):                                                                       # bowl arms
            a = 2 * pi * k / 6
            p.cylinder((0.07 * cos(a), 0.07 * sin(a), BOWL_Z0 - 0.10), (RC * cos(a), RC * sin(a), BOWL_Z0), 0.015,
                       'Bright', n=8)
        for k in range(N_VALVES):
            a = 2 * pi * (k + 0.5) / N_VALVES
            x, y = RC * cos(a), RC * sin(a)
            p.cylinder((x, y, BOWL_Z0 - 0.26), (x, y, BOWL_Z0), 0.032, 'Bright', n=12)           # valve body
            p.cylinder((x, y, BOWL_Z0 - 0.34), (x, y, BOWL_Z0 - 0.26), 0.012, 'Bright', n=8)      # nozzle
            p.cylinder((x, y, BOWL_Z0 - 0.20), (x * 1.18, y * 1.18, BOWL_Z0 - 0.20), 0.010, 'Satin', n=6)
            p.cylinder((x * 1.18, y * 1.18, BOWL_Z0 - 0.16), (x * 1.18, y * 1.18, BOWL_Z0 - 0.26), 0.016, 'Blue', n=8)
            p.cylinder((x, y, CONV_Z + 0.04), (x, y, CONV_Z + 0.05), 0.045, 'Wear', n=12)        # container pad
    return mk('Carousel', f)


def build():
    build_materials()
    bo, lamps, _ = SP.build_beacon(MATS, BEACON_BASE, post=0.10, size=1.1)
    return [build_body(), build_carousel()] + SP.name_beacon(bo, lamps)


LOD_PLAN = {'Body': (0.30, 0.08), 'Carousel': (0.30, 0.08), **SP.BEACON_LODS}
WEIGHTS = {'Body': 1.0, 'Carousel': 1.3, 'Beacon': 2.0}
NODES = {'Body': ((0, 0, 0), NAME),
         'Carousel': ((0.0, 0.0, TABLE_Z), NAME),
         **SP.beacon_nodes(BEACON_BASE, NAME),
         'InletSocket': ((INLET[0], 0.0, INLET[2]), NAME),
         'Way_In': (ENTRY, NAME),
         'Way_Out': (EXIT, NAME)}


def preview(lods):
    lo, hi = L.bounds(lods['Body'][:1])
    return dict(values={'valves': N_VALVES, 'carousel_radius': RC, 'conveyor_top': CONV_Z, 'guard_top': GUARD_Z},
                info=[f'authored bounds {tuple(round(float(v), 3) for v in lo)} .. '
                      f'{tuple(round(float(v), 3) for v in hi)}'])


if __name__ == '__main__':
    SP.station_main(NAME, build, LOD_PLAN, NODES, WEIGHTS, turn=SP.STATION_TURN, preview=preview)
