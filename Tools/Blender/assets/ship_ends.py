"""
SimuLean kit: the rest of the reference merchant ship round its middle body (ship_stages.py's double bottom and ship_block.py's
sides): the bow and the stern, each in two halves, a hatch between two sides, the accommodation, the bridge, the funnel, and the
propeller with its rudder.  With them a hull of five or more blocks is a whole ship, 24 m wide and 7.2 m deep.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/ship_ends.py -- [--quick] [--bake 4096] [--save 2048] [--look] [--out DIR]

Outputs (one FBX per piece, one shared texture set / material ShipEnds.mat)
    Assets/SimuLean.Packs/Shipbuilding/Art/Models/ShipEnds/<Piece>.fbx, ShipEnds_*.png; Tools/Blender/build/ShipEnds.blend

| piece                        | what (L x B x H, m)                                                                  |
|------------------------------|--------------------------------------------------------------------------------------|
| Bow_Port, Bow_Starboard      | half of the fore body, 14.4 x 12.0: raked stem at -X, bulb, sheer, bulwark, windlass  |
| Stern_Port, Stern_Starboard  | half of the aft body, 14.4 x 12.0: rising run, transom at +X, half of the skeg        |
| Hatch                        | the deck between two sides, 14.4 x 12.0: girders under it, coaming, folding covers    |
| Accommodation                | three decks of cabins, 9.6 x 12.0 x 7.2: windows, walkways with rails, stairs         |
| Bridge                       | the wheelhouse with its wings and the radar mast                                      |
| Funnel                       | the casing with its louvres and exhausts                                              |
| SternGear                    | propeller and rudder                                                                  |

Frame as in ship_stages.py: length on X with the bow to -X, port at +Y, the root on the floor at the centre of the footprint.
The butts of the halves have the section of the middle body.  The hull is in red-brown primer, what is painted white later in
grey primer; propeller and rudder have their own colours.
Nodes: LoadSocket, Lug_1..4 (where a crane's slings hold the piece).
"""

import os
import sys
import argparse
import time
from math import pi, sin, cos

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
from mathutils import Vector                # noqa: E402
from simulean_library import library_dir    # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as LK                  # noqa: E402
import ship_stages as S                     # noqa: E402

PREFIX = 'ShipEnds'
OUT_DIR = library_dir(PREFIX)

_v = lambda key: LK.value(PREFIX, key)                                       # noqa: E731
L, HALF, D = S.L, _v('half_breadth'), LK.value('Block_Side', 'depth')
BILGE = LK.value('Block_Side', 'bilge_radius')
SHEER, BULWARK, FOOT = _v('sheer'), _v('bulwark'), _v('stem_foot')
RISE, DECK_Z = _v('stern_rise'), _v('hatch_deck')
SHAFT_Z, PROP_R = _v('shaft_height'), _v('propeller_radius')
TIER = _v('tier')

HULL = (0.6, 0.3)
DETAIL = (0.5, 0.2)
FLAT = (1.0, 1.0)


def build_materials():
    S.build_materials()
    S.MATS.update({
        'Grey': M.paint('Grey', (0.24, 0.25, 0.24), rough=0.55, wear=0.2, dirt=0.4),
        'Glass': M.dark_steel('Glass', color=(0.012, 0.016, 0.02), rough=0.12, metal=0.0),
        'Black': M.paint('Black', (0.015, 0.015, 0.016), rough=0.5, wear=0.2, dirt=0.3),
        'Bronze': M.dark_steel('Bronze', color=(0.55, 0.33, 0.10), rough=0.3, metal=0.9),
        'Blue': M.paint('Blue', (0.03, 0.13, 0.30), rough=0.45, wear=0.2, dirt=0.3),
    })


# =============================================================================
# the hull: closed solids lofted over sections; d = distance from the butt, y = from the centre line (0..HALF)
# =============================================================================

BILGE_N, SIDE_N = 6, 6


def side_levels(top):
    """The middle body's half section from the bottom's edge up to `top`: (z, y)."""
    out = [(BILGE - BILGE * cos(a), HALF - BILGE + BILGE * sin(a)) for a in (pi / 2 * i / BILGE_N for i in range(BILGE_N + 1))]
    return out + [(BILGE + (top - BILGE) * i / SIDE_N, HALF) for i in range(1, SIDE_N + 1)]


def bow_top(v):
    return D + SHEER * v * v


def bow_stem(z):
    """How far forward the stem is at a height: a straight rake."""
    return FOOT + (L - FOOT) * z / (D + SHEER)


def bow_point(v, z, y_full):
    fill = 1.7 + 1.9 * min(1.0, z / D) ** 1.4                                # fine below, full at the deck: the flare
    return v * bow_stem(z), y_full * (1.0 - v ** fill), z


def bow_section(v):
    pts = [(v * bow_stem(0.0), 0.0, 0.0)] + [bow_point(v, z, y) for z, y in side_levels(bow_top(v))]
    return pts + [(v * bow_stem(bow_top(v)), 0.0, bow_top(v) + 0.10 * (1 - v))]


def stern_keel(v):
    s = max(0.0, (v - 0.08) / 0.92)
    return RISE * s ** 0.85 * min(1.0, s / 0.12)


def stern_section(v):
    k = stern_keel(v)
    out = [(v * L, 0.0, k)]
    for z, y in side_levels(D):
        h = z / D
        end = (HALF - 0.9 * v * v) * (0.42 + 0.58 * min(1.0, h * 1.25) ** 0.6)   # towards the transom's section
        wide = y + (min(y, end) - y) * min(1.0, 1.6 * v * min(1.0, 8.0 * v))
        wide *= 1.0 - 0.55 * sin(pi * min(1.0, v * 1.05)) ** 1.5 * (1.0 - h) ** 1.4   # the run: hollow low down
        out.append((v * L, wide, k + (D - k) * h))
    return out + [(v * L, 0.0, D + 0.10)]


def solid(name, section, stations, place):
    """The half hull with a pocket in its butt: the frames of the open end stand in it."""
    p = K.Part(name)
    p.loft([[Vector(place(*q)) for q in section(v)] for v in stations], 'Shell')
    ob, cut = p.build(S.MATS), K.Part(name + '_cut')
    ring = [(q[1], q[2]) for q in section(0.0)]
    cy, cz = sum(a for a, _ in ring) / len(ring), D / 2
    inner = [(cy + (a - cy) * 0.93, cz + (b - cz) * 0.94) for a, b in ring]
    cut.loft([[Vector(place(d, a, b)) for a, b in inner] for d in (-0.3, 0.24)], 'Inner')
    K.boolean(ob, cut.build(S.MATS))
    K.finish(ob, 0.0, 1, 40, 40)

    def bars(q):
        for y in (1.5, 3.0, 4.5, 6.0, 7.5, 9.0, 10.2):
            a, b = Vector(place(0.10, y, 0.35)), Vector(place(0.24, y, D - 0.35))
            q.box((a + b) / 2, (abs(b.x - a.x), 0.05, b.z - a.z), 'Inner')
        for z in (1.8, 4.5):
            a, b = Vector(place(0.04, 0.4, z)), Vector(place(0.24, HALF - 0.6, z + 0.04))
            q.box((a + b) / 2, (abs(b.x - a.x), abs(b.y - a.y), b.z - a.z), 'Inner')
    return [ob, S.mk(name + '_bars', bars)]


def seams(p, section, place, vs, js, side):
    """Weld seams drawn on the shell: across it at the stations `vs`, along it at the section's points `js`."""
    def out(q):
        x, y, z = q
        return Vector(place(x, y + 0.012, z))
    for v in vs:
        a, b = section(v - 0.001), section(v + 0.001)
        for j in range(2, len(a) - 2):
            f = (0, 1, 2, 3)
            p.add([out(a[j]), out(b[j]), out(b[j + 1]), out(a[j + 1])], [f if side > 0 else f[::-1]], 'Weld', recalc=False)


def rail(p, pts, h=1.0, mat='Grey', every=1.6, closed=False):
    """A guard rail along a polyline of (x, y, z): posts and two bars."""
    pts = [Vector(q) for q in pts]
    legs = list(zip(pts, pts[1:] + pts[:1])) if closed else list(zip(pts, pts[1:]))
    for a, b in legs:
        n = max(1, round((b - a).length / every))
        for i in range(n + 1):
            c = a.lerp(b, i / n)
            p.box((c.x, c.y, c.z + h / 2), (0.05, 0.05, h), mat)
        for k in (0.55, 1.0):
            m, size = (a + b) / 2, b - a
            p.box((m.x, m.y, m.z + h * k), (abs(size.x) + 0.05, abs(size.y) + 0.05, 0.05), mat)


def bollards(p, x, y, z):
    for dx in (-0.35, 0.35):
        p.cylinder((x + dx, y, z), (x + dx, y, z + 0.55), 0.14, 'Black', n=10)
    p.box((x, y, z + 0.04), (1.2, 0.45, 0.08), 'Black')


def wall_strip(p, line, h, t, place):
    """A bulwark along the deck's edge: `line` of (d, y, z)."""
    rings = [[Vector(place(d, max(0.0, y - o), z + u)) for o, u in ((0.0, -0.05), (0.0, hh), (t, hh), (t, -0.05))]
             for (d, y, z), hh in zip(line, h)]
    p.loft(rings, 'Shell')


def crane_lugs(name, at):
    """Lugs at (x, y, z), and the piece's Lug_1..4 at their holes."""
    def f(p):
        for x, y, z in at:
            S.lug(p, x, y, z)
    return S.mk(name, f), {f'Lug_{i}': (x, y, z + S.LUG_HOLE) for i, (x, y, z) in enumerate(at, 1)}


def make(name, parts, top, sockets):
    pc = S.piece(name, parts, top)
    pc.sockets.update(sockets)
    return pc


def build_bow(name, side):
    def place(d, y, z):
        return (L / 2 - d, side * (y - HALF / 2), z)
    vs = [i / 14 for i in range(14)] + [0.965, 0.995]
    hull = solid(name + '_hull', bow_section, vs, place)

    def edge(v):
        d, y, z = bow_point(v, bow_top(v), HALF)
        return d, y, z
    line = [0.18 + (1.0 - 0.18) * i / 12 for i in range(13)]

    def fit(p):
        wall_strip(p, [edge(v) for v in line], [min(BULWARK, 0.15 + BULWARK * i / 2) for i in range(13)], 0.10, place)
        rings = []                                                           # half of the bulb
        for i in range(9):
            a = pi * i / 8
            c, r = 11.5 - 2.7 * cos(a), max(0.02, sin(a))
            rings.append([Vector(place(c, 1.15 * r * sin(b), 1.75 + 1.45 * r * cos(b))) for b in (pi * j / 8 for j in range(9))])
        p.loft(rings, 'Shell')
        seams(p, bow_section, place, (0.33, 0.66), (), side)

    def deck(p):
        def top(d):
            return bow_top(d / L) + 0.02
        x, y, z = place(7.0, 2.2, top(7.0))                                  # half of the windlass
        p.box((x, y, z + 0.25), (1.6, 1.9, 0.5), 'Black')
        p.cylinder((x, y - 0.95, z + 0.75), (x, y + 0.95, z + 0.75), 0.42, 'Black', n=14)
        for e in (-0.95, 0.95):
            p.cylinder((x, y + e - 0.06, z + 0.75), (x, y + e + 0.06, z + 0.75), 0.62, 'Black', n=16)
        p.box((x + 1.2, y, z + 0.45), (0.5, 0.7, 0.9), 'Black')
        for d, yy in ((3.4, 9.6), (8.6, 7.2), (11.2, 3.2)):
            q = place(d, yy, top(d) - 0.02)
            bollards(p, *q)
        x, y, z = place(2.6, 4.0, top(2.6))
        p.box((x, y, z + 0.22), (1.4, 1.4, 0.44), 'Shell')                    # a hatchway
        p.box((x, y, z + 0.47), (1.5, 1.5, 0.06), 'Shell')
    at = [place(d, y, bow_top(d / L)) for d, y in ((9.6, 1.2), (1.2, 1.2), (9.6, 5.2), (1.2, 10.6))]
    lugs, sockets = crane_lugs(name + '_lugs', at)
    return make(name, [(hull, HULL), ([S.mk(name + '_fit', fit)], HULL), ([S.mk(name + '_deck', deck, 0.01), lugs], DETAIL)], D, sockets)


def build_stern(name, side):
    def place(d, y, z):
        return (-L / 2 + d, side * (y - HALF / 2), z)
    hull = solid(name + '_hull', stern_section, [i / 16 for i in range(17)], place)

    def fit(p):
        # half of the skeg: from the keel down to the base line, and the boss the shaft comes out of
        rings = []
        for v, t in ((0.10, 0.02), (0.25, 0.38), (0.45, 0.42), (0.58, 0.32), (0.66, 0.18)):
            k = stern_keel(v) + 0.5
            rings.append([Vector(place(v * L, y, z)) for y, z in ((0.0, 0.0), (t, 0.0), (t, k), (0.0, k))])
        p.loft(rings, 'Shell')
        ring = [(0.50 * sin(a), 0.50 * cos(a)) for a in (pi * i / 8 for i in range(9))]
        p.loft([[Vector(place(d, y * k, SHAFT_Z + z * k)) for y, z in ring] for d, k in ((7.2, 0.6), (8.4, 1.0), (9.9, 0.9), (10.05, 0.75))],
               'Shell')
        seams(p, stern_section, place, (0.33, 0.66), (), side)
        line = [(d, stern_section(d / L)[-2][1], D) for d in (9.0, 10.5, 12.0, 13.4, 14.35)]
        wall_strip(p, line, [0.3, 1.0, 1.0, 1.0, 1.0], 0.10, place)
        end = line[-1][1]
        a, b = Vector(place(L - 0.15, 0.0, D - 0.02)), Vector(place(L - 0.05, end, D + 1.0))
        p.box((a + b) / 2, (abs(b.x - a.x), abs(b.y - a.y), b.z - a.z), 'Shell')

    def deck(p):
        for d, y in ((1.2, 10.8), (11.8, 8.4), (13.2, 3.0)):
            bollards(p, *place(d, y, D + 0.02))
        x, y, z = place(12.4, 5.6, D)                                        # mooring winch
        p.box((x, y, z + 0.2), (1.2, 1.7, 0.4), 'Black')
        p.cylinder((x, y - 0.8, z + 0.65), (x, y + 0.8, z + 0.65), 0.36, 'Black', n=14)
    at = [place(d, y, D) for d, y in ((1.2, 1.2), (9.6, 1.2), (1.2, 9.6), (9.6, 9.6))]
    lugs, sockets = crane_lugs(name + '_lugs', at)
    return make(name, [(hull, HULL), ([S.mk(name + '_fit', fit)], HULL), ([S.mk(name + '_deck', deck, 0.01), lugs], DETAIL)], D, sockets)


def build_hatch():
    z = DECK_Z
    cl, cb, ch = L - 1.8, HALF - 1.4, 1.15                                    # the coaming

    def f(p):
        t = 0.02
        for s in (-1, 1):                                                     # the deck round the opening, its girders
            p.box((0, s * (HALF + cb) / 4, z - t / 2), (L, (HALF - cb) / 2, t), 'Shell')
            p.box((s * (L + cl) / 4, 0, z - t / 2), ((L - cl) / 2, cb, t), 'Shell')
            p.box((0, s * cb / 2, z / 2), (L, 0.02, z), 'Inner')
            p.box((s * cl / 2, 0, z / 2), (0.02, HALF, z), 'Inner')
            p.box((0, s * cb / 2, z + ch / 2), (cl, 0.05, ch), 'Shell')
            p.box((s * cl / 2, 0, z + ch / 2), (0.05, cb, ch), 'Shell')
            for i in range(9):                                                # its brackets
                x = -cl / 2 + cl * (i + 0.5) / 9
                y = s * (cb / 2 + 0.02)
                p.extrude([(y, z), (y + s * 0.42, z), (y + s * 0.10, z + ch - 0.1), (y, z + ch - 0.1)], 'X', x - 0.01, x + 0.01, 'Shell')

    def g(p):
        n = 4                                                                 # folding covers
        w = (cl + 0.3) / n
        for i in range(n):
            x = -(cl + 0.3) / 2 + w * (i + 0.5)
            p.box((x, 0, z + ch + 0.26), (w - 0.06, cb + 0.3, 0.46), 'Shell')
            for y in (-3.6, -1.2, 1.2, 3.6):
                p.box((x, y, z + ch + 0.51), (w - 0.5, 0.12, 0.05), 'Shell')
            for s in (-1, 1):
                p.cylinder((x + 0.7 * w / 2, s * (cb / 2 + 0.17), z + ch + 0.12), (x + 0.7 * w / 2, s * (cb / 2 + 0.30), z + ch + 0.12), 0.14, 'Black', n=12)
    x, y, top = 4.6, 3.0, z + ch + 0.49
    lugs, sockets = crane_lugs('HT_lugs', [(-x, -y, top), (x, -y, top), (-x, y, top), (x, y, top)])
    return make('Hatch', [([S.mk('HT', f)], FLAT), ([S.mk('HT_covers', g, 0.02), lugs], DETAIL)], top, sockets)


def window(p, at, along, w=0.75, h=0.85, mat='Glass'):
    """A window with its frame on an upright wall: `along` 'x' or 'y' is the wall's direction; at = its middle on the wall."""
    x, y, z = at
    if along == 'x':
        p.box((x, y, z), (w + 0.14, 0.05, h + 0.14), 'Grey')
        p.box((x, y, z), (w, 0.08, h), mat)
    else:
        p.box((x, y, z), (0.05, w + 0.14, h + 0.14), 'Grey')
        p.box((x, y, z), (0.08, w, h), mat)


def build_accommodation():
    LA, BA = _v('house_length'), _v('house_breadth')
    bl, bb = LA - 1.6, BA - 1.6
    x0 = -LA / 2 + 0.1 + bl / 2                                               # flush forward, a walkway aft and at the sides

    def f(p):
        p.box((x0, 0, 1.5 * TIER), (bl, bb, 3 * TIER), 'Grey')
        for k in (1, 2, 3):
            p.box((0, 0, k * TIER - 0.06), (LA, BA, 0.12), 'Grey')

    def g(p):
        for k in range(3):
            z = k * TIER + 1.45
            for i in range(6):
                window(p, (x0 - bl / 2, -bb / 2 + bb * (i + 0.5) / 6, z), 'y')
            for s in (-1, 1):
                for i in range(5):
                    if k == 0 and i == 4:
                        p.box((x0 - bl / 2 + bl * 0.9, s * bb / 2, 1.05), (0.9, 0.10, 2.0), 'Black')      # a door
                        continue
                    window(p, (x0 - bl / 2 + bl * (i + 0.5) / 5, s * bb / 2, z), 'x')
            for i in (1, 4):
                window(p, (x0 + bl / 2, -bb / 2 + bb * (i + 0.5) / 6, z), 'y')
            p.box((x0 + bl / 2, 0, k * TIER + 1.05), (0.10, 0.9, 2.0), 'Black')
        for k in (1, 2, 3):
            X, Y = LA / 2 - 0.06, BA / 2 - 0.06
            rail(p, [(-X, -Y, k * TIER), (X, -Y, k * TIER), (X, Y, k * TIER), (-X, Y, k * TIER)], closed=k == 3)
        for k in range(3):                                                    # stairs aft, one flight a deck
            s = 1 if k % 2 else -1
            for i in range(9):
                p.box((LA / 2 - 0.45, s * (3.6 - i * 0.28), k * TIER + 0.25 + i * 0.25), (0.75, 0.28, 0.05), 'Grey')
    x, y, top = 3.4, 4.2, 3 * TIER
    lugs, sockets = crane_lugs('AC_lugs', [(-x, -y, top), (x, -y, top), (-x, y, top), (x, y, top)])
    return make('Accommodation', [([S.mk('AC', f, 0.02)], FLAT), ([S.mk('AC_fit', g), lugs], (0.6, 0.2))], top, sockets)


def build_bridge():
    BA = _v('house_breadth')
    wl, wb, h = 5.4, 7.6, 2.7

    def f(p):
        lean = 0.35                                                           # the front windows lean out
        p.loft([[Vector((x, y, z)) for x, y in ((-wl / 2 - o, -wb / 2 - o), (wl / 2, -wb / 2 - o), (wl / 2, wb / 2 + o), (-wl / 2 - o, wb / 2 + o))]
                for z, o in ((0.0, 0.0), (1.1, 0.0), (2.1, lean), (h, lean))], 'Grey', band_mats=['Grey', 'Glass', 'Grey'])
        p.box((-0.1, 0, h + 0.06), (wl + 1.2, wb + 1.4, 0.12), 'Grey')
        for s in (-1, 1):                                                     # the wings
            y = s * (BA / 2 + wb / 2) / 2
            p.box((-1.2, y, 0.06), (2.6, BA / 2 - wb / 2, 0.12), 'Grey')
            p.box((-2.45, y, 0.6), (0.08, BA / 2 - wb / 2, 1.1), 'Grey')
            p.box((0.05, y, 0.6), (0.08, BA / 2 - wb / 2, 1.1), 'Grey')
            p.box((-1.2, s * (BA / 2 - 0.04), 0.6), (2.6, 0.08, 1.1), 'Grey')
        for i in range(-3, 4):                                                # mullions
            p.box((-wl / 2 - 0.19, i * 1.12, 1.6), (0.10, 0.10, 1.06), 'Grey', rot=None)

    def g(p):
        z = h + 0.12
        X, Y = wl / 2 + 0.4, wb / 2 + 0.6
        rail(p, [(-X, -Y, z), (X, -Y, z), (X, Y, z), (-X, Y, z)], closed=True)
        p.loft([[Vector((0.9 + x * k, y * k, zz)) for x, y in ((-0.45, -0.45), (0.45, -0.45), (0.45, 0.45), (-0.45, 0.45))]
                for zz, k in ((z, 1.0), (z + 2.6, 0.45))], 'Grey')           # the mast
        p.box((0.9, 0, z + 1.7), (0.3, 3.2, 0.12), 'Grey')
        p.box((0.4, 0, z + 2.15), (1.2, 0.5, 0.08), 'Grey')
        p.box((0.2, 0, z + 2.42), (0.25, 2.3, 0.18), 'Black')                 # the radar's scanner
        p.box((0.2, 0, z + 2.27), (0.3, 0.3, 0.2), 'Grey')
        p.cylinder((0.9, 0, z + 2.6), (0.9, 0, z + 3.1), 0.05, 'Black', n=8)
        for y in (-2.4, 2.4):
            p.cylinder((1.6, y, z), (1.6, y, z + 0.5), 0.10, 'Grey', n=10)
            p.sphere((1.6, y, z + 0.8), 0.42, 'Grey', u=12, v=8)
    x, y, top = 1.8, 2.8, h + 0.12
    lugs, sockets = crane_lugs('BR_lugs', [(-x, -y, top), (x, -y, top), (-x, y, top), (x, y, top)])
    return make('Bridge', [([S.mk('BR', f)], FLAT), ([S.mk('BR_fit', g), lugs], (0.6, 0.25))], top, sockets)


def build_funnel():
    fl, fb, h = _v('funnel_length'), _v('funnel_breadth'), 5.0

    def ring(z, k, dx=0.0):
        return [Vector((x * k + dx, y * k, z)) for x, y in K.rrect(fl, fb, 0.8, seg=4)]

    def f(p):
        p.loft([ring(0.0, 1.0), ring(3.9, 0.90, 0.1), ring(h, 0.86, 0.15)], 'Grey', band_mats=['Grey', 'Black'])
        for s in (-1, 1):
            for i in range(5):
                p.box((0.05, s * (fb / 2 * 0.955), 0.9 + i * 0.28), (1.7, 0.10, 0.16), 'Black')

    def g(p):
        for x, y, r, up in ((-0.45, 0.0, 0.34, 1.1), (0.75, 0.7, 0.20, 0.8), (0.75, -0.7, 0.20, 0.8)):
            p.cylinder((x, y, h - 0.1), (x, y, h + up), r, 'Black', n=14)
        for i in range(12):
            p.box((fl / 2 * 0.965 + 0.12 - i * 0.012, 0, 0.4 + i * 0.36), (0.05, 0.5, 0.04), 'Black')
    x, y = 0.9, 1.2
    lugs, sockets = crane_lugs('FN_lugs', [(-x, -y, h), (x, -y, h), (-x, y, h), (x, y, h)])
    return make('Funnel', [([S.mk('FN', f)], (0.7, 0.4)), ([S.mk('FN_fit', g), lugs], (0.6, 0.2))], h, sockets)


def build_gear():
    """Propeller at -X, rudder at +X; the shaft's axis a propeller's radius over the floor."""
    x0, z0 = -1.45, PROP_R + 0.05

    def f(p):
        p.lathe([(-0.35, 0.0), (-0.35, 0.36), (0.15, 0.32), (0.55, 0.12), (0.60, 0.0)], 18, 'Bronze', center=(x0, 0, z0), axis='X')
        for i in range(4):                                                    # blades: twisted plates
            a = pi / 2 * i + 0.4
            rad, tan = Vector((0, cos(a), sin(a))), Vector((0, -sin(a), cos(a)))
            rings = []
            for r, w, tw in ((0.25, 0.30, 1.05), (0.6, 0.55, 0.85), (1.0, 0.68, 0.62), (1.3, 0.55, 0.5), (PROP_R, 0.12, 0.45)):
                chord = Vector((1, 0, 0)) * sin(tw) + tan * cos(tw)
                n = chord.cross(rad).normalized() * 0.04
                c = Vector((x0, 0, z0)) + rad * r
                rings.append([c - chord * w, c + n, c + chord * w, c - n])
            p.loft(rings, 'Bronze')

    def g(p):
        prof = [(-0.75, 0.0), (-0.55, 0.16), (-0.1, 0.20), (0.95, 0.03), (0.95, -0.03), (-0.1, -0.20), (-0.55, -0.16)]
        p.extrude([(0.75 + x, y) for x, y in prof], 'Z', 0.15, 3.7, 'Blue')
        p.cylinder((0.6, 0, 3.7), (0.6, 0, 4.3), 0.17, 'Edge', n=12)
    lugs, sockets = {}, {f'Lug_{i}': (x, y, 3.9) for i, (x, y) in enumerate(((-0.9, -0.2), (0.9, -0.2), (-0.9, 0.2), (0.9, 0.2)), 1)}
    return make('SternGear', [([S.mk('SG_prop', f)], (0.6, 0.35)), ([S.mk('SG_rudder', g)], (0.7, 0.5))], 4.3, sockets)


BUILDERS = [lambda: build_bow('Bow_Port', 1), lambda: build_bow('Bow_Starboard', -1), lambda: build_stern('Stern_Port', 1),
            lambda: build_stern('Stern_Starboard', -1), build_hatch, build_accommodation, build_bridge, build_funnel, build_gear]


def preview(pieces, out):
    """The whole ship, seen from its two ends, with the middle body between them."""
    import ship_block as SB
    by = {pc.name: pc for pc in pieces}
    n = 4
    aft = L * (n + 1)

    def put(parts, at, turn=0.0):
        for o in parts:
            S.moved(o, at=at, rot=(0, 0, turn))
    put(by['Bow_Port'].parts, (0, 6, 0))
    put(by['Bow_Starboard'].parts, (0, -6, 0))
    put(by['Stern_Port'].parts, (aft, 6, 0))
    put(by['Stern_Starboard'].parts, (aft, -6, 0))
    put(by['Accommodation'].parts, (aft - 2.0, 0, D))
    put(by['Bridge'].parts, (aft - 3.3, 0, D + 3 * TIER))
    put(by['Funnel'].parts, (aft + 5.0, 0, D))
    put(by['SternGear'].parts, (aft + 4.6, 0, SHAFT_Z - PROP_R - 0.05))
    put(by['Hatch'].parts, (L, 0, D - DECK_Z))
    for i in range(1, n + 1):
        if i > 1:
            put(build_hatch().parts, (L * i, 0, D - DECK_Z))
        for y, turn in ((9.0, 0.0), (-9.0, pi)):
            put(SB.build_side().parts, (L * i, y, 0), turn)
        put(S.build_block_bare().parts, (L * i, 0, 0))
    scene = bpy.context.scene
    KM.studio(scene, k=16.0, floor=400.0)
    for name, at, to in (('bow', (-46, 38, 24), (24, 0, 4)), ('stern', (aft + 44, 34, 14), (aft - 16, 0, 5)), ('top', (30, 80, 70), (36, 0, 4))):
        KM.render(scene, KM.camera(scene, 'Cam_' + name, at, to, lens=38), os.path.join(out, f'ship_ends_{name}.png'), res=(1500, 850), samples=12)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    args = LK.parse(LK.add_args(ap))
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    K.setup_cycles_gpu(K.reset_scene(), backends=('CUDA', 'HIP', 'ONEAPI', 'METAL'))   # OptiX bakes black
    build_materials()
    os.makedirs(S.BUILD_DIR, exist_ok=True)
    pieces = [b() for b in BUILDERS]
    if args.look:
        sizes = {}
        for pc in pieces:
            lo, hi = LK.bounds(pc.parts)
            sizes.update({f'{pc.name}_{k}': float(hi[i] - lo[i]) for i, k in enumerate(('length', 'breadth', 'height'))})
            print(f'    {pc.name:<18}', [round(float(v), 2) for v in (*lo, *hi)], sum(K.tri_count(o) for o in pc.parts))
        ok = LK.check(PREFIX, {pc.name: [pc.parts] for pc in pieces}, values=sizes)
        preview(pieces, args.out or S.PREVIEW_DIR)
        print(f'[ship ends] look in {time.time() - t0:.1f}s')
        sys.exit(0 if ok else 1)
    out = args.out or OUT_DIR
    old_slot, KM.SLOT = KM.SLOT, 18.0
    try:
        KM.bake_kit(pieces, out, PREFIX, args.bake, args.save, ao_distance=0.4, joined=True)
    finally:
        KM.SLOT = old_slot
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    S.export_one_by_one(pieces, out)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(S.BUILD_DIR, f'{PREFIX}.blend'))
    print(f'[ship ends] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
