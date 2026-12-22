"""
SimuLean asset: HTST pasteuriser skid -- the visual of a Continuous FlowStation (a continuous unit with a hold-up:
a pasteuriser, a UHT unit, a separator line).  Generic, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/pasteuriser.py -- [--look] [--quick] [--bake 2048] [--save 1024]

Outputs
    Assets/SimuLean.Packs/Continuous/Art/Models/Pasteuriser/Pasteuriser.fbx   (+ 5 PNG maps)
    Tools/Blender/build/Pasteuriser.blend

Real-world reference: the compact high-temperature short-time (HTST) skids of dairies and juice plants: a
balance tank with a float valve, a centrifugal feed pump, a gasketed plate heat exchanger between its fixed frame
plate and its support column, a holding tube coiled on a frame, a flow-diversion valve, a hot-water set and a
stainless control cabinet, all on one stainless frame with levelling feet.  Skid 4.0 x 1.6 m.

Frame (station_parts): authored flow along +X, front (cabinet, stack light) on -Y, +Z up; exported turned 180 deg,
so an authored point (x, y, z) is Unity (x, z, y).  Pivot on the floor at the skid centre.

Node contract:
    Pasteuriser          root
    |- Body              everything static
    |- PlatePack         the heat exchanger's plates (static; a node of its own for its LODs)
    |- Beacon / Lamp_*   stack light on the cabinet (station_parts; a state view lights one lamp)
    |- InletSocket       open face of the inlet union over the balance tank, -X (Unity (-2.10, 1.55, 0)), facing -X
    '- OutletSocket      open face of the product outlet union, +X (Unity (2.10, 0.55, 0)), facing +X
"""

import os
import sys
from math import cos, sin, pi

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

from simulean_kit import Part, finish       # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
import station_parts as SP                  # noqa: E402
import process_parts as PP                  # noqa: E402

NAME = 'Pasteuriser'
SL, SW = L.value(NAME, 'skid_length'), L.value(NAME, 'skid_width')
PHE_H = L.value(NAME, 'phe_height')
INLET = L.from_unity(L.socket(NAME, 'InletSocket'), SP.STATION_TURN)
OUTLET = L.from_unity(L.socket(NAME, 'OutletSocket'), SP.STATION_TURN)
X0, X1, Y0, Y1 = -SL / 2, SL / 2, -SW / 2, SW / 2
FRAME_Z = 0.18                     # frame top
BT = (-1.55, 0.15)                 # balance tank axis
BT_R, BT_Z0, BT_Z1 = 0.32, 0.85, 1.40
PUMP = (-1.16, -0.25, 0.45)        # pump volute centre
PHE_X0, PHE_X1 = -0.45, 0.80       # fixed frame plate .. support column
PACK_X0, PACK_X1 = -0.33, 0.25
PORT_X = PHE_X0 - 0.02
HT_X0, HT_X1, HT_Y = 1.05, 1.85, 0.45      # holding tube frame
CAB = (1.00, 1.90, Y0, Y0 + 0.40, 2.10)     # cabinet x0, x1, y0, y1, top
BEACON_BASE = (1.72, Y0 + 0.20, CAB[4])

MATS = {}


def build_materials():
    MATS.update(PP.materials())
    MATS['Plate'] = PP.stainless('Plate', rough=(0.18, 0.26), grain=40.0, axis='z')
    MATS['Panel'] = MATS['Satin']
    MATS['Frame'] = MATS['Satin']
    MATS['Orange'] = M.paint('Orange', (0.85, 0.20, 0.01), rough=0.32, wear=0.35)
    MATS.update(SP.beacon_materials(M))


def mk(name, fn, bevel=0.003, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    return ob


def skid(p):
    t = 0.08
    z0 = FRAME_Z - t
    for (a, b) in (((X0, Y0, z0), (X1, Y0 + t, FRAME_Z)), ((X0, Y1 - t, z0), (X1, Y1, FRAME_Z)),
                   ((X0, Y0, z0), (X0 + t, Y1, FRAME_Z)), ((X1 - t, Y0, z0), (X1, Y1, FRAME_Z))):
        p.box_minmax(a, b, 'Satin')
    for x in (-1.0, 0.0, 1.0):
        p.box_minmax((x - t / 2, Y0, z0), (x + t / 2, Y1, FRAME_Z), 'Satin')
    p.box_minmax((X0 + t, Y0 + t, z0 + 0.01), (X1 - t, Y1 - t, z0 + 0.016), 'Shell')           # drip tray
    for x in (X0 + 0.06, 0.0, X1 - 0.06):
        for y in (Y0 + 0.06, Y1 - 0.06):
            p.cylinder((x, y, 0.025), (x, y, z0), 0.016, 'Bright', n=8)
            p.cylinder((x, y, 0.0), (x, y, 0.025), 0.045, 'Black', n=14)


def balance_tank(p):
    cx, cy = BT
    p.lathe([(BT_Z0 - 0.18, 0.05), (BT_Z0, BT_R), (BT_Z1, BT_R), (BT_Z1 + 0.01, BT_R + 0.02),
             (BT_Z1 + 0.04, BT_R + 0.02), (BT_Z1 + 0.06, 0.05)], 32, 'Shell', center=(cx, cy, 0), axis='Z')
    for k in range(3):
        a = pi / 2 + 2 * pi * k / 3
        x, y = cx + (BT_R + 0.03) * cos(a), cy + (BT_R + 0.03) * sin(a)
        p.cylinder((x, y, FRAME_Z), (x, y, BT_Z0 + 0.15), 0.025, 'Bright', n=10)
        p.cylinder((x, y, BT_Z0 + 0.10), (cx + BT_R * cos(a), cy + BT_R * sin(a), BT_Z0 + 0.10), 0.02, 'Bright', n=8)
    # inlet: over the lid and down into it
    face = (INLET[0], 0.0, INLET[2])
    back = PP.flange(p, face, (-1, 0, 0))
    PP.pipe(p, [back, (cx - 0.08, 0.0, INLET[2]), (cx - 0.08, 0.0, BT_Z1 + 0.04)], bend=0.08)
    PP.butterfly_valve(p, (cx - 0.30, 0.0, INLET[2]), (1, 0, 0), actuator=False)
    p.cylinder((cx + 0.12, cy, BT_Z1 + 0.04), (cx + 0.12, cy, BT_Z1 + 0.20), 0.04, 'Satin', n=12)   # float switch
    # suction to the pump
    PP.pipe(p, [(cx, cy, BT_Z0 - 0.18), (cx, cy, PUMP[2]), (cx, PUMP[1], PUMP[2]), (PUMP[0] - 0.06, PUMP[1], PUMP[2])])


def pump(p, at, motor_len=0.40, r=0.13):
    x, y, z = at
    p.cylinder((x - 0.06, y, z), (x + 0.06, y, z), r, 'Bright', n=24)                         # volute
    p.cylinder((x + 0.06, y, z), (x + 0.10, y, z), r * 0.55, 'Bright', n=16)                  # lantern
    p.cylinder((x + 0.10, y, z), (x + 0.10 + motor_len, y, z), r * 0.92, 'Shell', n=24)       # shrouded motor
    p.cylinder((x + 0.10 + motor_len, y, z), (x + 0.13 + motor_len, y, z), r * 0.8, 'Satin', n=24)
    p.box_minmax((x - 0.08, y - r, FRAME_Z), (x + 0.12 + motor_len, y + r, z - r * 0.9), 'Satin')   # base
    p.box((x + 0.10 + motor_len * 0.5, y, z + r * 0.95), (0.10, 0.09, 0.06), 'Satin')          # terminal box


def phe(p):
    yh = 0.30
    p.box_minmax((PHE_X0, -yh, FRAME_Z), (PACK_X0, yh, PHE_H), 'Satin')                         # fixed frame plate
    p.box_minmax((PACK_X1, -yh + 0.01, FRAME_Z + 0.05), (PACK_X1 + 0.08, yh - 0.01, PHE_H - 0.08), 'Satin')   # pressure plate
    p.box_minmax((PHE_X1 - 0.10, -0.08, FRAME_Z), (PHE_X1, 0.08, PHE_H), 'Satin')               # support column
    p.box_minmax((PHE_X0, -0.04, PHE_H - 0.10), (PHE_X1, 0.04, PHE_H), 'Bright')                # carrying bar
    p.box_minmax((PHE_X0, -0.03, FRAME_Z + 0.02), (PHE_X1, 0.03, FRAME_Z + 0.08), 'Bright')     # guide bar
    for y in (-yh - 0.02, yh + 0.02):                                                           # tie bolts
        for z in (0.45, 1.10, PHE_H - 0.25):
            p.cylinder((PHE_X0 - 0.03, y, z), (PACK_X1 + 0.20, y, z), 0.016, 'Bright', n=8)
            for xn in (PHE_X0 - 0.03, PACK_X1 + 0.10):
                p.cylinder((xn - 0.02, y, z), (xn + 0.02, y, z), 0.03, 'Satin', n=6)
    for y in (-0.15, 0.15):                                                                     # ports
        for z in (0.45, 1.20, 1.65):
            p.cylinder((PHE_X0 + 0.01, y, z), (PORT_X, y, z), 0.05, 'Bright', n=14)


def plate_pack(p):
    """The plates between the frame plate and the pressure plate: a node of its own, so the far LODs decimate it
    apart from the body (folded into the body, the slabs collapse into a dark block)."""
    yh = 0.30
    n = 12
    w = (PACK_X1 - PACK_X0) / n
    for i in range(n):
        a = PACK_X0 + i * w
        p.box_minmax((a, -yh + 0.03, FRAME_Z + 0.08), (a + w * 0.88, yh - 0.03, PHE_H - 0.12), 'Plate')
        p.box_minmax((a + w * 0.88, -yh + 0.07, FRAME_Z + 0.12), (a + w, yh - 0.07, PHE_H - 0.16), 'Gasket')


def holding_tube(p):
    pts = []
    zs = [1.70 - 0.20 * k for k in range(7)]
    for k, z in enumerate(zs):
        xa, xb = (HT_X0, HT_X1) if k % 2 == 0 else (HT_X1, HT_X0)
        pts += [(xa, HT_Y, z), (xb, HT_Y, z)]
    PP.pipe(p, pts, bend=0.09)
    for x in (HT_X0 + 0.10, HT_X1 - 0.10):                                                     # frame
        p.box_minmax((x - 0.02, HT_Y + 0.06, FRAME_Z), (x + 0.02, HT_Y + 0.10, 1.85), 'Satin')
        for z in zs:
            p.box_minmax((x - 0.015, HT_Y + 0.02, z - 0.05), (x + 0.015, HT_Y + 0.06, z + 0.05), 'Satin')
    p.box_minmax((HT_X0 + 0.08, HT_Y + 0.06, 1.85), (HT_X1 - 0.08, HT_Y + 0.10, 1.89), 'Satin')
    return pts[0], pts[-1]


def hot_water_set(p):
    y = Y1 - 0.20
    p.cylinder((-0.30, y, 0.42), (0.45, y, 0.42), 0.16, 'Shell', n=24)                         # hot-water tank
    for x in (-0.20, 0.35):
        p.box_minmax((x - 0.03, y - 0.12, FRAME_Z), (x + 0.03, y + 0.12, 0.30), 'Satin')
    pump(p, (0.62, y - 0.05, 0.36), motor_len=0.22, r=0.08)
    p.cylinder((-0.10, y, 0.58), (-0.10, y, 0.80), 0.03, 'Bright', n=10)                       # steam valve
    p.box((-0.10, y, 0.86), (0.12, 0.12, 0.10), 'Blue')


def interconnect(p, ht_in, ht_out):
    # pump -> PHE (regeneration in)
    PP.pipe(p, [(PUMP[0], PUMP[1], PUMP[2] + 0.13), (PUMP[0], PUMP[1], 0.80), (-0.85, PUMP[1], 0.80),
                (-0.85, 0.15, 0.80), (-0.85, 0.15, 0.45), (PORT_X, 0.15, 0.45)])
    # PHE (heating out) -> over the top -> holding tube
    PP.pipe(p, [(PORT_X, 0.15, 1.65), (-0.62, 0.15, 1.65), (-0.62, 0.15, 2.05), (HT_X0 - 0.15, 0.15, 2.05),
                (HT_X0 - 0.15, HT_Y, 2.05), (HT_X0 - 0.15, HT_Y, ht_in[2]), ht_in])
    # holding tube -> diversion valve -> back to the PHE (cooling in)
    vx = X1 - 0.08
    PP.pipe(p, [ht_out, (vx, HT_Y, ht_out[2]), (vx, HT_Y, 1.20), (vx, Y1 - 0.06, 1.20),
                (-0.75, Y1 - 0.06, 1.20), (-0.75, -0.15, 1.20), (PORT_X, -0.15, 1.20)])
    PP.butterfly_valve(p, (vx, HT_Y, 0.95), (0, 0, 1))
    PP.pipe(p, [(vx, HT_Y, 0.85), (vx, HT_Y - 0.25, 0.85), (vx, HT_Y - 0.25, FRAME_Z + 0.05)], r=0.03)   # divert line
    # PHE (product out) -> outlet
    face = (OUTLET[0], 0.0, OUTLET[2])
    back = PP.flange(p, face, (1, 0, 0))
    PP.pipe(p, [(PORT_X, -0.15, 0.45), (-0.62, -0.15, 0.45), (-0.62, -0.40, 0.45), (0.92, -0.40, 0.45),
                (0.92, -0.40, OUTLET[2]), (0.92, 0.0, OUTLET[2]), back])
    p.cylinder((PORT_X, -0.15, 1.65), (-0.60, -0.15, 1.65), 0.038, 'Bright', n=14)            # hot-water loop stub
    PP.pipe(p, [(-0.60, -0.15, 1.65), (-0.60, Y1 - 0.20, 1.65), (-0.30, Y1 - 0.20, 1.65), (-0.30, Y1 - 0.20, 0.58)],
            r=0.03)


def build_body():
    def f(p):
        skid(p)
        balance_tank(p)
        pump(p, PUMP)
        phe(p)
        ht_in, ht_out = holding_tube(p)
        hot_water_set(p)
        interconnect(p, ht_in, ht_out)
        x0, x1, y0, y1, top = CAB
        PP.control_box(p, (x0, y0, FRAME_Z), (x1, y1, top), y0)
    return mk('Body', f)


def build():
    build_materials()
    bo, lamps, _ = SP.build_beacon(MATS, BEACON_BASE, post=0.10, size=1.1)
    return [build_body(), mk('PlatePack', plate_pack, bevel=0.002)] + SP.name_beacon(bo, lamps)


LOD_PLAN = {'Body': (0.30, 0.10), 'PlatePack': (0.5, 0.3), **SP.BEACON_LODS}
WEIGHTS = {'Body': 1.0, 'PlatePack': 1.0, 'Beacon': 2.0}
NODES = {'Body': ((0, 0, 0), NAME),
         'PlatePack': (((PACK_X0 + PACK_X1) / 2, 0.0, FRAME_Z), NAME),
         **SP.beacon_nodes(BEACON_BASE, NAME),
         'InletSocket': ((INLET[0], 0.0, INLET[2]), NAME),
         'OutletSocket': ((OUTLET[0], 0.0, OUTLET[2]), NAME)}


def preview(lods):
    lo, hi = L.bounds(lods['Body'][:1])
    return dict(values={'skid_length': SL, 'skid_width': SW, 'phe_height': PHE_H},
                info=[f'authored bounds {tuple(round(float(v), 3) for v in lo)} .. '
                      f'{tuple(round(float(v), 3) for v in hi)}'])


if __name__ == '__main__':
    SP.station_main(NAME, build, LOD_PLAN, NODES, WEIGHTS, turn=SP.STATION_TURN, preview=preview)
