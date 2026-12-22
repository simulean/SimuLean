"""
Shared parts of the continuous-process models (process tank, silo, pasteuriser, filler, pipe kit): hygienic
stainless steel, the product seen through a sight glass, pipe runs with bends, flanges and clamp unions, butterfly
valves, a level gauge and a small control box.  Generic equipment of a liquid-food plant: no brand, no marks.

Frame: the station scripts' (station_parts): authored flow along +X (in on -X, out on +X), front on -Y, +Z up;
exported turned 180 deg, so an authored point (x, y, z) is Unity (x, z, y).

Node names the Continuous views find (each a bare Transform with <name>_LOD0/1/2 under it):
    InletSocket / OutletSocket   flow connection points: the open face of the inlet / outlet flange, centred
    Level                        the product column in the level gauge, pivot at its bottom: a view scales it along
                                 local Unity Y (0 = empty .. 1 = full); modelled at full scale (1)
"""

from math import pi, cos, sin, atan2, sqrt, acos, tan

import simulean_kit as K
import simulean_materials as M
from simulean_kit import NB, finalize_material

PIPE_R = 0.038                 # DN 65 hygienic line (76 mm OD), the plant's main product line
FLANGE_R = 0.065


def stainless(name, rough=(0.22, 0.32), color=((0.50, 0.50, 0.49), (0.60, 0.60, 0.59)), grain=220.0, axis='z'):
    """Brushed stainless sheet: light, metallic, a fine grain along `axis` (authored), soft dulling at the top."""
    import bpy
    mat = bpy.data.materials.get(name)
    if mat:
        bpy.data.materials.remove(mat)
    mat = bpy.data.materials.new(name)
    nb = NB(mat)
    scale = {'x': (grain, 4.0, 4.0), 'y': (4.0, grain, 4.0), 'z': (4.0, 4.0, grain)}[axis]
    brush = nb.noise(1.0, 4, 0.5, vec=nb.scaled(*scale))
    col = nb.mixc(nb.mr(brush, 0.35, 0.65), color[0], color[1])
    stain = nb.mr(nb.noise(3.0, 6, 0.6), 0.5, 0.8, 0.0, 0.18)
    col = nb.mixc(stain, col, (0.42, 0.41, 0.39))
    r = nb.mr(brush, 0.3, 0.7, rough[0], rough[1])
    nrm = nb.bump(brush, 0.05, 0.0003)
    return finalize_material(nb, col, r, 1.0, nrm)


def materials():
    """The palette of the process models (merge into the caller's MATS)."""
    return {
        'Shell': stainless('Shell'),
        'Bright': stainless('Bright', rough=(0.12, 0.18), color=((0.62, 0.62, 0.61), (0.70, 0.70, 0.69))),
        'Satin': stainless('Satin', rough=(0.30, 0.42), color=((0.44, 0.44, 0.43), (0.52, 0.52, 0.51)), grain=60.0),
        'Gasket': M.rubber('Gasket', color=(0.035, 0.035, 0.038)),
        'Blue': M.paint('Blue', (0.05, 0.16, 0.42), rough=0.35, wear=0.3, dirt=0.5),          # valve actuators, motors
        'Grey': M.paint('Grey', (0.50, 0.51, 0.50), rough=0.42, wear=0.4, dirt=0.6),          # gearmotors, frames
        'Dark': M.dark_steel('Dark', color=(0.06, 0.06, 0.065), rough=0.5, metal=0.6),
        'Black': M.plastic('Black'),
        'Glass': M.glass('Glass'),
        'Product': M.lens('Product', (0.92, 0.92, 0.86), emit=0.25),                           # milk-white column
        'Screen': M.lens('Screen', (0.10, 0.25, 0.40)),
        'Concrete': M.concrete('Concrete', color=(0.42, 0.41, 0.39)),
    }


# -- geometry ------------------------------------------------------------------

def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def _add(a, b, k=1.0):
    return (a[0] + k * b[0], a[1] + k * b[1], a[2] + k * b[2])


def _len(a):
    return sqrt(a[0] ** 2 + a[1] ** 2 + a[2] ** 2)


def _unit(a):
    n = _len(a)
    return (a[0] / n, a[1] / n, a[2] / n)


def bent_path(points, bend, steps=6):
    """The polyline `points` with each inner corner rounded by an arc of radius `bend` (a pipe bend)."""
    out = [points[0]]
    for i in range(1, len(points) - 1):
        a, b, c = points[i - 1], points[i], points[i + 1]
        u, v = _unit(_sub(b, a)), _unit(_sub(c, b))
        cosang = max(-1.0, min(1.0, -(u[0] * v[0] + u[1] * v[1] + u[2] * v[2])))
        half = (pi - acos(cosang)) / 2          # half the turn
        if half < 1e-4:
            out.append(b)
            continue
        d = min(bend * tan(half), _len(_sub(b, a)) * 0.5, _len(_sub(c, b)) * 0.5)
        p0, p1 = _add(b, u, -d), _add(b, v, d)
        for k in range(steps + 1):                                  # quadratic Bezier through the corner: a bend
            t = k / steps
            q = tuple((1 - t) ** 2 * p0[j] + 2 * (1 - t) * t * b[j] + t * t * p1[j] for j in range(3))
            out.append(q)
    out.append(points[-1])
    return out


def pipe(p, points, mat='Bright', r=PIPE_R, bend=None, n=14):
    """A pipe along `points` with rounded bends (radius 1.5 x OD by default)."""
    path = bent_path(points, bend if bend is not None else 3.0 * r, steps=6) if len(points) > 2 else points
    p.sweep(path, K.circle(r, n), mat)


def flange(p, centre, direction, r=FLANGE_R, t=0.022, mat='Bright', bolts=6):
    """A hygienic clamp union: two ferrules and the clamp band, its open face at `centre`, facing `direction`."""
    d = _unit(direction)
    a = _add(centre, d, -t)
    p.cylinder(a, centre, r, mat, n=20)
    p.cylinder(_add(a, d, -0.004), _add(centre, d, 0.004), r * 0.72, 'Gasket', n=16)
    p.cylinder(_add(a, d, t * 0.25), _add(centre, d, -t * 0.25), r * 1.12, 'Satin', n=20)     # clamp band
    # wing nut of the clamp, on the band's top
    up = (0.0, 0.0, 1.0) if abs(d[2]) < 0.9 else (1.0, 0.0, 0.0)
    w = _add(_add(centre, d, -t / 2), up, r * 1.12)
    p.cylinder(w, _add(w, up, 0.035), 0.009, 'Satin', n=8)
    return a


def butterfly_valve(p, centre, axis, r=PIPE_R, actuator=True):
    """A hygienic butterfly valve in a line along `axis`, with a blue pneumatic actuator on top."""
    d = _unit(axis)
    p.cylinder(_add(centre, d, -0.04), _add(centre, d, 0.04), r * 1.55, 'Bright', n=20)
    p.cylinder(_add(centre, d, -0.046), _add(centre, d, 0.046), r * 1.18, 'Gasket', n=18)
    top = (centre[0], centre[1], centre[2] + r * 1.55)
    p.cylinder(top, _add(top, (0, 0, 0.07)), 0.014, 'Satin', n=10)
    if actuator:
        base = _add(top, (0, 0, 0.07))
        p.cylinder(base, _add(base, (0, 0, 0.22)), 0.055, 'Satin', n=20)
        p.cylinder(_add(base, (0, 0, 0.22)), _add(base, (0, 0, 0.27)), 0.058, 'Blue', n=20)   # control head
        p.cylinder(_add(base, (0, 0, 0.27)), _add(base, (0, 0, 0.29)), 0.03, 'Black', n=12)


def level_gauge(p, x, y, z0, z1, r=0.022, mat='Bright'):
    """A sight-glass level gauge standing off the shell at (x, y): two valved stubs, the glass tube and its guard.
    -> the inner column's radius (the Level node is built apart, see level_column)."""
    for z in (z0 - 0.06, z1 + 0.06):
        p.cylinder((x, y + 0.10, z), (x, y, z), 0.016, mat, n=10)
        p.cylinder((x - 0.035, y, z), (x + 0.035, y, z), 0.026, mat, n=12)                     # valve block
        p.cylinder((x, y - 0.01, z), (x, y - 0.06, z), 0.008, 'Black', n=8)                    # handle
    p.cylinder((x, y, z0 - 0.06), (x, y, z0 - 0.02), r * 1.2, mat, n=12)
    p.cylinder((x, y, z1 + 0.02), (x, y, z1 + 0.06), r * 1.2, mat, n=12)
    p.cylinder((x, y, z0 - 0.02), (x, y, z1 + 0.02), r, 'Glass', n=14)
    for s in (-1, 1):                                                                          # guard bars
        p.cylinder((x + s * r * 1.15, y - r * 0.6, z0 - 0.02), (x + s * r * 1.15, y - r * 0.6, z1 + 0.02),
                   0.004, mat, n=6)
    return r * 0.7


def level_column(p, x, y, z0, z1, r):
    p.cylinder((x, y, z0), (x, y, z1), r, 'Product', n=10)


def control_box(p, lo, hi, front_y, screen=True):
    """A stainless control box (lo, hi: authored min / max corners) with its door on the -Y face."""
    p.box_minmax(lo, hi, 'Satin')
    x0, x1, z0, z1 = lo[0] + 0.03, hi[0] - 0.03, lo[2] + 0.03, hi[2] - 0.03
    p.box_minmax((x0, front_y - 0.006, z0), (x1, front_y, z1), 'Shell')                         # door
    p.box_minmax((x1 - 0.04, front_y - 0.03, (z0 + z1) / 2 - 0.08), (x1 - 0.025, front_y - 0.006,
                                                                         (z0 + z1) / 2 + 0.08), 'Black')  # handle
    if screen:
        sw, sh = min(0.30, (x1 - x0) * 0.6), min(0.22, (z1 - z0) * 0.4)
        cx, cz = (x0 + x1) / 2 - 0.03, z1 - 0.06 - sh / 2
        p.box((cx, front_y - 0.010, cz), (sw + 0.03, 0.008, sh + 0.03), 'Black')
        p.box((cx, front_y - 0.015, cz), (sw, 0.004, sh), 'Screen')
    # e-stop and two pilot lamps under the screen
    p.cylinder((x0 + 0.06, front_y, z0 + 0.12), (x0 + 0.06, front_y - 0.03, z0 + 0.12), 0.022, 'Black', n=14)
    for i, m in enumerate(('Blue', 'Grey')):
        p.cylinder((x0 + 0.14 + 0.06 * i, front_y, z0 + 0.12), (x0 + 0.14 + 0.06 * i, front_y - 0.02, z0 + 0.12),
                   0.014, m, n=12)


def ring_angles(n, start=pi / 4):
    return [start + 2 * pi * i / n for i in range(n)]


def polar(r, a, z=0.0, c=(0.0, 0.0)):
    return (c[0] + r * cos(a), c[1] + r * sin(a), z)


def heading(a, b):
    return atan2(b[1] - a[1], b[0] - a[0])
