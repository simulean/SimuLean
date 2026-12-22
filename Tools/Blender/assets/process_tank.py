"""
SimuLean asset: vertical stainless process tank (about 8 m3) -- the visual of a Continuous Tank (a buffer, a
storage or an ageing tank of a liquid-food line).  Generic, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/process_tank.py -- [--look] [--quick] [--bake 2048] [--save 1024]

Outputs
    Assets/SimuLean.Packs/Continuous/Art/Models/ProcessTank/ProcessTank.fbx   (+ 5 PNG maps)
    Tools/Blender/build/ProcessTank.blend

Real-world reference: hygienic single-wall process tanks of dairies and breweries: a brushed stainless shell on
four tubular legs with ball feet, a 2:1 dished top carrying a top-mounted agitator, a manway and a CIP line, a
conical bottom draining through a butterfly valve, a sight-glass level gauge on the front.  Shell 2.0 m across,
2.6 m straight side from 0.95 m to 3.55 m (sizes in specs/ProcessTank.json).

Frame (station_parts): authored flow along +X, front (gauge, manway) on -Y, +Z up; exported turned 180 deg, so an
authored point (x, y, z) is Unity (x, z, y).  Pivot on the floor under the tank axis.

Node contract (process_parts):
    ProcessTank          root
    |- Body              shell, legs, agitator, piping, valve, gauge glass (static)
    |- Level             the product column in the gauge glass, pivot at its bottom (Unity (0, 1.00, -1.10)):
    |                    scale along local Unity Y, 0 = empty .. 1 = full (modelled full)
    |- InletSocket       open face of the inlet union, top -X side (Unity (-1.24, 3.95, 0)), facing -X
    '- OutletSocket      open face of the outlet union under the cone, +X side (Unity (1.24, 0.30, 0)), facing +X
"""

import os
import sys
from math import pi, cos, sin, sqrt, asin

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

from simulean_kit import Part, finish       # noqa: E402
import simulean_look as L                   # noqa: E402
import station_parts as SP                  # noqa: E402
import process_parts as PP                  # noqa: E402

NAME = 'ProcessTank'
R = L.value(NAME, 'shell_diameter') / 2
Z_SHELL0, Z_SHELL1 = L.value(NAME, 'shell_bottom'), L.value(NAME, 'shell_top')
Z_GAUGE0, Z_GAUGE1 = L.value(NAME, 'gauge_bottom'), L.value(NAME, 'gauge_top')
INLET = L.from_unity(L.socket(NAME, 'InletSocket'), SP.STATION_TURN)
OUTLET = L.from_unity(L.socket(NAME, 'OutletSocket'), SP.STATION_TURN)
CROWN = 0.30                       # dished head height (2:1 semi-ellipsoidal: 0.25 x diameter, a little rounded up)
Z_APEX = 0.55                      # cone bottom (drain)
GAUGE_Y = -R - 0.10                # gauge axis, stood off the front
LEG_R = R + 0.07                   # leg axis radius
LEGS = PP.ring_angles(4, pi / 4)

MATS = {}


def build_materials():
    MATS.update(PP.materials())


def mk(name, fn, bevel=0.003, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    return ob


def head_z(r):
    """Height of the dished top at radius r."""
    return Z_SHELL1 + CROWN * sqrt(max(0.0, 1 - (r / R) ** 2))


def vessel(p):
    prof = [(Z_APEX, 0.07), (Z_APEX + 0.04, 0.09)]
    prof += [(Z_APEX + 0.04 + (Z_SHELL0 - Z_APEX - 0.04) * k / 6, 0.09 + (R - 0.09) * k / 6) for k in range(1, 7)]
    prof += [(Z_SHELL1, R)]
    for k in range(1, 10):                                           # the dished top
        phi = (pi / 2) * k / 10
        prof.append((Z_SHELL1 + CROWN * sin(phi), R * cos(phi)))
    prof.append((head_z(0.14), 0.14))
    p.lathe(prof, 56, 'Shell', center=(0, 0, 0), axis='Z')
    for z in (Z_SHELL0 + 0.02, (Z_SHELL0 + Z_SHELL1) / 2, Z_SHELL1 - 0.02):    # weld seams and stiffening bands
        p.lathe([(z - 0.012, R), (z - 0.006, R + 0.006), (z + 0.006, R + 0.006), (z + 0.012, R)], 56, 'Satin',
                center=(0, 0, 0), axis='Z', cap0=False, cap1=False)
    p.cylinder((0, 0, Z_APEX - 0.05), (0, 0, Z_APEX + 0.01), 0.055, 'Bright', n=16)         # drain stub


def legs(p):
    for a in LEGS:
        x, y = LEG_R * cos(a), LEG_R * sin(a)
        p.cylinder((x, y, 0.06), (x, y, Z_SHELL0 + 0.45), 0.05, 'Bright', n=16)
        p.lathe([(0.0, 0.075), (0.02, 0.075), (0.06, 0.03)], 16, 'Satin', center=(x, y, 0), axis='Z')   # ball foot
        p.sphere((x, y, Z_SHELL0 + 0.45), 0.05, 'Bright', u=12, v=6)
        px, py = (R - 0.01) * cos(a), (R - 0.01) * sin(a)                                    # pad on the shell
        p.cylinder((px, py, Z_SHELL0 + 0.18), (x, y, Z_SHELL0 + 0.18), 0.045, 'Bright', n=12)
        p.cylinder((px, py, Z_SHELL0 + 0.40), (x, y, Z_SHELL0 + 0.40), 0.035, 'Bright', n=12)
        p.box((R * cos(a), R * sin(a), Z_SHELL0 + 0.29), (0.012, 0.012, 0.36), 'Satin')       # pad plate (edge)


def agitator(p):
    z = head_z(0.0)
    p.cylinder((0, 0, z - 0.02), (0, 0, z + 0.03), 0.20, 'Bright', n=28)                    # mounting flange
    p.cylinder((0, 0, z + 0.03), (0, 0, z + 0.15), 0.11, 'Satin', n=20)                     # lantern
    p.box((0, 0, z + 0.235), (0.30, 0.26, 0.17), 'Grey')                                     # gearbox
    p.cylinder((0, 0, z + 0.32), (0, 0, z + 0.50), 0.115, 'Grey', n=24)                     # motor
    p.cylinder((0, 0, z + 0.50), (0, 0, z + 0.55), 0.105, 'Dark', n=24)                     # fan cowl
    p.box((0.14, 0, z + 0.40), (0.07, 0.10, 0.08), 'Grey')                                   # terminal box


def top_fittings(p):
    # manway hatch on the +X / +Y quarter of the top
    mx, my = 0.45, 0.42
    mz = head_z(sqrt(mx * mx + my * my))
    p.cylinder((mx, my, mz - 0.05), (mx, my, mz + 0.12), 0.24, 'Shell', n=32)
    p.cylinder((mx, my, mz + 0.12), (mx, my, mz + 0.15), 0.25, 'Satin', n=32)
    p.cylinder((mx + 0.24, my, mz + 0.135), (mx + 0.29, my, mz + 0.135), 0.02, 'Satin', n=10)   # hinge
    p.cylinder((mx - 0.25, my, mz + 0.14), (mx - 0.32, my, mz + 0.14), 0.012, 'Satin', n=8)    # clamp
    # CIP supply to the spray ball, going down the back (+Y) of the tank
    cx, cy = -0.20, 0.55
    cz = head_z(sqrt(cx * cx + cy * cy))
    PP.pipe(p, [(cx, cy, cz - 0.02), (cx, cy, cz + 0.20), (cx, R + 0.16, cz + 0.20), (cx, R + 0.16, Z_SHELL0 + 0.6)],
            r=0.026)
    PP.flange(p, (cx, R + 0.16, Z_SHELL0 + 0.6), (0, 0, -1), r=0.045)
    # vent / breather on the -Y side
    vx, vy = 0.10, -0.55
    vz = head_z(sqrt(vx * vx + vy * vy))
    PP.pipe(p, [(vx, vy, vz - 0.02), (vx, vy, vz + 0.18), (vx, vy - 0.14, vz + 0.18), (vx, vy - 0.14, vz + 0.08)],
            r=0.022, bend=0.05)


def inlet(p):
    x0 = INLET[0] + 0.69                                             # where the inlet leaves the top
    z0 = head_z(abs(x0))
    face = (INLET[0], 0.0, INLET[2])
    back = PP.flange(p, face, (-1, 0, 0))
    PP.pipe(p, [(x0, 0, z0 - 0.02), (x0, 0, INLET[2]), back])


def outlet(p):
    face = (OUTLET[0], 0.0, OUTLET[2])
    back = PP.flange(p, face, (1, 0, 0))
    PP.pipe(p, [(0, 0, Z_APEX - 0.05), (0, 0, OUTLET[2]), back])
    PP.butterfly_valve(p, (0.72, 0, OUTLET[2]), (1, 0, 0))


def front(p):
    # manway door low on the front, -X side
    a = -pi / 2 - 0.55
    mx, my, mz = R * cos(a), R * sin(a), Z_SHELL0 + 0.55
    out = (cos(a), sin(a), 0.0)
    p.cylinder((mx - 0.06 * out[0], my - 0.06 * out[1], mz), (mx + 0.12 * out[0], my + 0.12 * out[1], mz), 0.21,
               'Shell', n=32)
    p.cylinder((mx + 0.12 * out[0], my + 0.12 * out[1], mz), (mx + 0.145 * out[0], my + 0.145 * out[1], mz), 0.225,
               'Bright', n=32)
    hx, hy = mx + 0.16 * out[0], my + 0.16 * out[1]
    p.cylinder((hx - 0.12 * out[1], hy + 0.12 * out[0], mz), (hx + 0.12 * out[1], hy - 0.12 * out[0], mz), 0.012,
               'Satin', n=8)                                                                  # handle bar
    # level gauge on the front
    PP.level_gauge(p, 0.0, GAUGE_Y, Z_GAUGE0, Z_GAUGE1)
    # name plate (blank) and a temperature sensor
    p.box((0.42, -sqrt(R * R - 0.42 * 0.42) - 0.004, Z_SHELL0 + 0.95), (0.20, 0.004, 0.12), 'Bright')
    tx = -0.30
    ty = -sqrt(R * R - tx * tx)
    p.cylinder((tx, ty + 0.01, Z_SHELL0 + 0.30), (tx, ty - 0.10, Z_SHELL0 + 0.30), 0.018, 'Bright', n=10)
    p.cylinder((tx, ty - 0.10, Z_SHELL0 + 0.30), (tx, ty - 0.15, Z_SHELL0 + 0.30), 0.032, 'Satin', n=14)


def build_body():
    def f(p):
        vessel(p)
        legs(p)
        agitator(p)
        top_fittings(p)
        inlet(p)
        outlet(p)
        front(p)
    return mk('Body', f)


def build_level():
    r = 0.022 * 0.7
    return mk('Level', lambda p: PP.level_column(p, 0.0, GAUGE_Y, Z_GAUGE0, Z_GAUGE1, r), bevel=0.0005)


def build():
    build_materials()
    return [build_body(), build_level()]


LOD_PLAN = {'Body': (0.30, 0.075), 'Level': (0.6, 0.4)}
WEIGHTS = {'Body': 1.0, 'Level': 1.5}
NODES = {'Body': ((0, 0, 0), NAME),
         'Level': ((0.0, GAUGE_Y, Z_GAUGE0), NAME),
         'InletSocket': ((INLET[0], 0.0, INLET[2]), NAME),
         'OutletSocket': ((OUTLET[0], 0.0, OUTLET[2]), NAME)}


def preview(lods):
    import simulean_look as LK
    lo, hi = LK.bounds(lods['Body'][:1])
    return dict(
        values={'shell_diameter': 2 * R, 'shell_bottom': Z_SHELL0, 'shell_top': Z_SHELL1,
                'gauge_bottom': Z_GAUGE0, 'gauge_top': Z_GAUGE1},
        info=[f'authored bounds {tuple(round(float(v), 3) for v in lo)} .. {tuple(round(float(v), 3) for v in hi)}'])


if __name__ == '__main__':
    SP.station_main(NAME, build, LOD_PLAN, NODES, WEIGHTS, turn=SP.STATION_TURN, preview=preview)
