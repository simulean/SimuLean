"""
SimuLean asset: outdoor insulated storage silo (about 100 m3) -- the visual of a Continuous Tank used as bulk
storage (raw milk at reception, juice, process water).  Generic, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/process_silo.py -- [--look] [--quick] [--bake 2048] [--save 1024]

Outputs
    Assets/SimuLean.Packs/Continuous/Art/Models/ProcessSilo/ProcessSilo.fbx   (+ 5 PNG maps)
    Tools/Blender/build/ProcessSilo.blend

Real-world reference: the vertical silos outside a dairy's reception: an insulated shell with ribbed stainless
cladding standing on a skirt over a concrete plinth, a shallow conical roof with a guard rail, a caged ladder up the
front, a fill line rising up the side to the roof, the outlet leaving through the skirt.  Shell 3.8 m across, clad
from 1.8 m to 12.4 m (sizes in specs/ProcessSilo.json).

Frame (station_parts): authored flow along +X, front (ladder, gauge) on -Y, +Z up; exported turned 180 deg, so an
authored point (x, y, z) is Unity (x, z, y).  Pivot on the floor under the silo axis.

Node contract (process_parts):
    ProcessSilo          root
    |- Body              plinth, skirt, shell, roof, rail, ladder, piping (static)
    |- Level             the column in the level indicator on the front, pivot at its bottom: scale along local
    |                    Unity Y, 0 = empty .. 1 = full (modelled full)
    |- InletSocket       open face of the fill line's union, low on -X (Unity (-2.50, 0.90, 0)), facing -X
    '- OutletSocket      open face of the outlet union, +X (Unity (2.50, 0.60, 0)), facing +X
"""

import os
import sys
from math import pi, cos, sin

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_kit as K                    # noqa: E402
from mathutils import Euler                 # noqa: E402
from simulean_kit import Part, finish       # noqa: E402
import simulean_look as L                   # noqa: E402
import station_parts as SP                  # noqa: E402
import process_parts as PP                  # noqa: E402

NAME = 'ProcessSilo'
R = L.value(NAME, 'shell_diameter') / 2
Z_SKIRT, Z_TOP = L.value(NAME, 'skirt_top'), L.value(NAME, 'shell_top')
Z_GAUGE0, Z_GAUGE1 = L.value(NAME, 'gauge_bottom'), L.value(NAME, 'gauge_top')
INLET = L.from_unity(L.socket(NAME, 'InletSocket'), SP.STATION_TURN)
OUTLET = L.from_unity(L.socket(NAME, 'OutletSocket'), SP.STATION_TURN)
PLINTH_H, PLINTH_R = 0.25, R + 0.25
SKIRT_R = R - 0.10
ROOF_R, ROOF_Z = 0.35, Z_TOP + 0.55          # roof cone: from the shell edge up to a flat top
RAIL_H = 1.0
LADDER_A = -pi / 2 + 0.42                    # the ladder's place on the front, towards +X
GAUGE_A = -pi / 2 - 0.42                     # the level indicator's, towards -X
FILL_X = -(R + 0.22)                         # the fill line's riser

MATS = {}


def build_materials():
    MATS.update(PP.materials())


def mk(name, fn, bevel=0.004, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, 40, 40)
    return ob


def roof_z(r):
    return Z_TOP + (ROOF_Z - Z_TOP) * (R - r) / (R - ROOF_R)


def base(p):
    p.lathe([(0.0, PLINTH_R), (PLINTH_H, PLINTH_R)], 48, 'Concrete', center=(0, 0, 0), axis='Z')
    p.lathe([(PLINTH_H, SKIRT_R), (Z_SKIRT, SKIRT_R)], 48, 'Satin', center=(0, 0, 0), axis='Z')
    # access hatch in the skirt, at the back (+Y)
    p.box((0, SKIRT_R + 0.01, 1.0), (0.70, 0.03, 1.10), 'Satin')
    p.box((0.28, SKIRT_R + 0.035, 1.0), (0.04, 0.03, 0.18), 'Black')


def shell(p):
    n = 120
    ring = lambda z: [((R + (0.018 if i % 2 else 0.0)) * cos(2 * pi * i / n),   # noqa: E731
                       (R + (0.018 if i % 2 else 0.0)) * sin(2 * pi * i / n), z) for i in range(n)]
    p.loft([ring(Z_SKIRT), ring(Z_TOP)], 'Shell', cap0=True, cap1=False, wrap=True)
    for z in [Z_SKIRT + 0.02] + [Z_SKIRT + k * (Z_TOP - Z_SKIRT) / 5 for k in range(1, 5)] + [Z_TOP - 0.02]:
        p.lathe([(z - 0.03, R + 0.012), (z - 0.02, R + 0.03), (z + 0.02, R + 0.03), (z + 0.03, R + 0.012)], 64,
                'Satin', center=(0, 0, 0), axis='Z', cap0=False, cap1=False)
    p.lathe([(Z_TOP, R + 0.04), (Z_TOP + 0.04, R + 0.04), (ROOF_Z, ROOF_R), (ROOF_Z + 0.03, ROOF_R)], 64, 'Shell',
            center=(0, 0, 0), axis='Z', cap0=False)


def roof(p):
    # guard rail round the roof edge
    rr = R - 0.10
    z0 = roof_z(rr)
    for k in range(16):
        a = 2 * pi * k / 16
        if abs(a - (LADDER_A % (2 * pi))) < 0.12:
            continue
        p.cylinder((rr * cos(a), rr * sin(a), z0 - 0.02), (rr * cos(a), rr * sin(a), z0 + RAIL_H), 0.022, 'Bright', n=8)
    for h in (0.5, RAIL_H):
        ring = [(rr * cos(2 * pi * i / 48), rr * sin(2 * pi * i / 48), z0 + h) for i in range(48)]
        p.sweep(ring, K.circle(0.022, 8), 'Bright', closed=True)
    # top: radar level sensor, manway, breather
    p.cylinder((0, 0, ROOF_Z + 0.03), (0, 0, ROOF_Z + 0.10), 0.16, 'Bright', n=24)
    p.cylinder((0, 0, ROOF_Z + 0.10), (0, 0, ROOF_Z + 0.24), 0.07, 'Satin', n=16)
    p.box((0, 0, ROOF_Z + 0.29), (0.12, 0.12, 0.10), 'Grey')
    mx, my = 0.85, 0.55
    mz = roof_z((mx * mx + my * my) ** 0.5)
    p.cylinder((mx, my, mz - 0.10), (mx, my, mz + 0.18), 0.30, 'Shell', n=28)
    p.cylinder((mx, my, mz + 0.18), (mx, my, mz + 0.21), 0.31, 'Satin', n=28)
    vx, vy = -0.70, 0.75
    vz = roof_z((vx * vx + vy * vy) ** 0.5)
    PP.pipe(p, [(vx, vy, vz - 0.05), (vx, vy, vz + 0.45), (vx + 0.25, vy, vz + 0.45), (vx + 0.25, vy, vz + 0.25)],
            r=0.05, bend=0.10)
    p.cylinder((vx + 0.25, vy, vz + 0.25), (vx + 0.25, vy, vz + 0.18), 0.08, 'Satin', n=16)   # mesh cap


def ladder(p):
    a = LADDER_A
    out = (cos(a), sin(a))
    side = (-sin(a), cos(a))
    d = R + 0.28                                                   # ladder plane from the axis
    z0, z1 = PLINTH_H, roof_z(R - 0.10) + RAIL_H
    for s in (-0.23, 0.23):
        x, y = d * out[0] + s * side[0], d * out[1] + s * side[1]
        p.box((x, y, (z0 + z1) / 2), (0.06, 0.06, z1 - z0), 'Bright',
              rot=Euler((0, 0, a)))
    z = z0 + 0.30
    while z < Z_TOP - 0.05:
        p.cylinder((d * out[0] - 0.23 * side[0], d * out[1] - 0.23 * side[1], z),
                   (d * out[0] + 0.23 * side[0], d * out[1] + 0.23 * side[1], z), 0.014, 'Bright', n=6)
        z += 0.30
    for zb in [Z_SKIRT + 0.6 + 2.0 * i for i in range(6)]:          # brackets to the shell
        for s in (-0.23, 0.23):
            x, y = d * out[0] + s * side[0], d * out[1] + s * side[1]
            p.cylinder((x, y, zb), (x - 0.26 * out[0], y - 0.26 * out[1], zb), 0.02, 'Satin', n=8)
    # safety cage from 2.5 m: hoops and five straps
    hoop_r, cz0 = 0.38, 2.5
    cx, cy = (d + 0.36) * out[0], (d + 0.36) * out[1]
    zz = cz0
    while zz <= z1 + 0.01:
        pts = []
        for i in range(13):
            t = -pi / 2 - 0.25 + (pi + 0.5) * i / 12
            pts.append((cx + hoop_r * (sin(t) * out[0] + cos(t) * side[0]),
                        cy + hoop_r * (sin(t) * out[1] + cos(t) * side[1]), zz))
        p.sweep(pts, [(-0.025, -0.006), (0.025, -0.006), (0.025, 0.006), (-0.025, 0.006)], 'Bright', side=(0, 0, 1))
        zz += 1.0
    for t in [-pi / 2 + 0.2 + (pi - 0.4) * i / 4 for i in range(5)]:
        x = cx + hoop_r * (sin(t) * out[0] + cos(t) * side[0])
        y = cy + hoop_r * (sin(t) * out[1] + cos(t) * side[1])
        p.box((x, y, (cz0 + z1) / 2), (0.05, 0.012, z1 - cz0), 'Bright',
              rot=Euler((0, 0, a + t)))


def gauge(p):
    a = GAUGE_A
    out = (cos(a), sin(a))
    d = R + 0.10
    x, y = d * out[0], d * out[1]
    rot = Euler((0, 0, a + pi / 2))
    p.box((x, y, (Z_GAUGE0 + Z_GAUGE1) / 2), (0.16, 0.10, Z_GAUGE1 - Z_GAUGE0 + 0.16), 'Satin', rot=rot)
    gx, gy = (d + 0.05) * out[0], (d + 0.05) * out[1]
    p.box((gx, gy, (Z_GAUGE0 + Z_GAUGE1) / 2), (0.08, 0.01, Z_GAUGE1 - Z_GAUGE0), 'Dark', rot=rot)
    for k in range(9):                                             # scale marks
        z = Z_GAUGE0 + (Z_GAUGE1 - Z_GAUGE0) * k / 8
        p.box(((d + 0.052) * out[0], (d + 0.052) * out[1], z), (0.10, 0.006, 0.012), 'Bright', rot=rot)
    for zb in (Z_GAUGE0 - 0.12, Z_GAUGE1 + 0.12):
        p.cylinder((R * out[0], R * out[1], zb), (x, y, zb), 0.025, 'Satin', n=8)


def piping(p):
    # fill line: in low on -X, up the side, over the roof edge and into the roof
    face = (INLET[0], 0.0, INLET[2])
    back = PP.flange(p, face, (-1, 0, 0))
    rz = roof_z(R - 0.55)
    PP.pipe(p, [back, (FILL_X, 0, INLET[2]), (FILL_X, 0, Z_TOP + 0.45), (-(R - 0.55), 0, Z_TOP + 0.45),
                (-(R - 0.55), 0, rz - 0.05)], bend=0.25)
    PP.butterfly_valve(p, (FILL_X - 0.0, 0, INLET[2] + 0.45), (0, 0, 1), actuator=False)
    for zb in [Z_SKIRT + 1.0 + 2.2 * i for i in range(5)]:
        p.cylinder((FILL_X, 0, zb), (-R, 0, zb), 0.022, 'Satin', n=8)
        p.box((FILL_X, 0, zb), (0.10, 0.10, 0.03), 'Satin')
    # outlet: from under the silo through the skirt to +X, with a valve
    face = (OUTLET[0], 0.0, OUTLET[2])
    back = PP.flange(p, face, (1, 0, 0))
    PP.pipe(p, [(0, 0, Z_SKIRT), (0, 0, OUTLET[2]), back])
    p.cylinder((SKIRT_R - 0.02, 0, OUTLET[2]), (SKIRT_R + 0.03, 0, OUTLET[2]), 0.09, 'Satin', n=16)   # sleeve
    PP.butterfly_valve(p, ((SKIRT_R + OUTLET[0]) / 2, 0, OUTLET[2]), (1, 0, 0))


def build_body():
    def f(p):
        base(p)
        shell(p)
        roof(p)
        ladder(p)
        gauge(p)
        piping(p)
    return mk('Body', f)


def build_level():
    a = GAUGE_A
    d = R + 0.10 + 0.058
    x, y = d * cos(a), d * sin(a)
    rot = Euler((0, 0, a + pi / 2))

    def f(p):
        p.box((x, y, (Z_GAUGE0 + Z_GAUGE1) / 2), (0.05, 0.008, Z_GAUGE1 - Z_GAUGE0), 'Product', rot=rot)
    return mk('Level', f, bevel=0.0)


def build():
    build_materials()
    return [build_body(), build_level()]


_D = R + 0.10 + 0.058
LOD_PLAN = {'Body': (0.30, 0.07), 'Level': (1.0, 1.0)}
WEIGHTS = {'Body': 1.0, 'Level': 1.0}
NODES = {'Body': ((0, 0, 0), NAME),
         'Level': ((_D * cos(GAUGE_A), _D * sin(GAUGE_A), Z_GAUGE0), NAME),
         'InletSocket': ((INLET[0], 0.0, INLET[2]), NAME),
         'OutletSocket': ((OUTLET[0], 0.0, OUTLET[2]), NAME)}


def preview(lods):
    lo, hi = L.bounds(lods['Body'][:1])
    return dict(values={'shell_diameter': 2 * R, 'skirt_top': Z_SKIRT, 'shell_top': Z_TOP,
                        'gauge_bottom': Z_GAUGE0, 'gauge_top': Z_GAUGE1},
                info=[f'authored bounds {tuple(round(float(v), 3) for v in lo)} .. '
                      f'{tuple(round(float(v), 3) for v in hi)}'])


if __name__ == '__main__':
    SP.station_main(NAME, build, LOD_PLAN, NODES, WEIGHTS, turn=SP.STATION_TURN, preview=preview)
