"""
SimuLean asset: generic large container ship (about 14 000 TEU class) for the container-terminal showcase.  It lies
at the quay; the quay cranes lift its hatch covers off and the simulation places container items in its cell grid.
No containers are modelled on board.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/container_ship.py -- --look [--quick] [--bays N] [--out DIR]

    --look     LODs with the source materials, the spec check against specs/ContainerShip.json (exit code 1 on a
               miss) and two contact sheets plus a side silhouette against the reference photo (previews/container_ship)
    --bays N   number of 40 ft bays (default: the spec's `bays`); the hull's fore and aft bodies keep their shape and
               the parallel mid-body takes the change, so a design sheet can shorten the ship.  The spec check holds
               for the spec's bay count only.
    (neither)  the bake and the export: Assets/SimuLean.Unity/Art/Models/ContainerShip/ContainerShip.fbx + one atlas
               ContainerShip_*.png (--bake 4096 --save 2048 by default; --quick 1024) and build/ContainerShip.blend;
               --out DIR writes all of it into DIR (a test bake), --baked [--out DIR] the baked sheet.
The bake: the LOD0 body parts and the LOD0 covers are baked from their materials; the body's LOD1 / LOD2 are decimated
from them (same UVs) except the hand-made LOD1 cell guides and lashing bridges, and the covers'
LOD1 / LOD2: those are proxies with their own islands, baked from LOD0 through the finished atlas.
Renderers: LOD0 and LOD1 one for the body and one per hatch cover (70: the covers move one by one); LOD2 one, the
covers' boxes merged into the body (at that distance a lifted cover still shows in place: the trade-off for one draw).

Real-world reference (pack x4-container-terminal, section 1.2): LOA 366 m, beam 48.2 m (19 rows on deck, 17 in
the hold), draught 15 m, 23 forty-foot bays, 9 tiers below deck; forward deckhouse (about 60 % of the length from
the stern), funnel casing aft (about 25 %); raised forecastle with breakwater and mooring gear, bulbous bow, flared
bow sections, transom stern, lashing bridges between the bays, cell guides in the holds, hatch coamings, three
pontoon hatch covers across each bay.  Generic: plain dark hull, red antifouling, white deckhouse, grey funnel with
a black top; no name, operator livery or funnel mark.

Sizes come from the specs: the container (specs/Container40.json: length, width, height) sets the pitches -
bay pitch = 40 ft length + lashing gap (1.6 m), row pitch = width + row gap (0.102 m), tier pitch = height.  The
ship's own design inputs (bays, beam, draught, depth, double bottom, fore / aft lengths, gaps) are its spec values.

Frame: vehicle frame (turn 0).  Authored: bow on -Y, +Z up, starboard on -X; origin on the design waterline,
centreline, half the length overall.  Unity: bow +Z, starboard +X, keel at y = -draught.

Node contract (Unity names; every name is a bare Transform, its meshes hang under it as <name>_LOD0/1/2):
    ContainerShip              root, waterline amidships
    |- Body                    hull, decks, holds, cell guides, coamings, lashing bridges, deckhouse, funnel, gear
    |- HatchCover_<bay>_<n>    one pontoon cover; bay 1 = forward-most bay, n = 1..covers across from port (-X) to
    |   |                      starboard; pivot at the cover's centre.  Lifted straight up by the quay crane.
    |   '- LiftSocket_<bay>_<n>   top centre of the cover, where the hatch-cover hook takes it (unique names: the
    |                              export refuses two nodes with one name in a model)
    |- Bow, Stern              waterline at the stem / transom, centreline
    |- BerthSide               starboard side at the waterline amidships (the side moored to the quay)
    |- Bridge                  wheelhouse floor, centreline
    |- Cell_Origin_Hold        container pivot of bay 1, row 1, hold tier 1 (on the tank top)
    '- Cell_Origin_Deck        container pivot of bay 1, row 1, deck tier 1 (on the hatch-cover top)
Any cell: see the spec's cell_grid (formula, and the rows / tiers each bay offers where the hull narrows).
"""

import os
import sys
import argparse
import time
from math import radians, sin, cos, pi, sqrt

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
import numpy as np                          # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import V, Part, finish    # noqa: E402

NAME = 'ContainerShip'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
BUILD_DIR = os.path.join(KIT, 'build')
OUT_DIR = library_dir(NAME)
REFS = os.path.join(os.path.expanduser('~'), 'Documents', 'SimuLean-refs', 'x4-container-terminal', 'photos')
SIDE_PHOTO = os.path.join(REFS, 'ship_msc_athos_side.jpg')
SIDE_PHOTO_HULL = (210, 1165, 668)          # the photo's hull: stern x, bow x, waterline y (pixels)


def sv(key):
    return L.value(NAME, key)


# ---------------------------------------------------------------- container and pitches (from the specs)
C_L, C_W, C_H = L.value('Container40', 'length'), L.value('Container40', 'width'), L.value('Container40', 'height')
BAY_P = C_L + sv('lashing_gap')
ROW_P = C_W + sv('row_gap')
TIER_P = C_H

# ---------------------------------------------------------------- the ship's design inputs (spec values)
BEAM, T, DEPTH = sv('beam'), sv('draught'), sv('depth')
HB = BEAM / 2
FORE, AFT = sv('fore_length'), sv('aft_length')
DH_SLOT, FN_SLOT = sv('deckhouse_slot'), sv('funnel_slot')   # deckhouse / funnel-casing slot lengths
HOLD_ROWS, DECK_ROWS = int(sv('hold_rows')), int(sv('deck_rows'))
HOLD_TIERS = int(sv('hold_tiers'))
Z_MD = DEPTH - T                            # main deck at the side (9.0)
Z_TT = -T + sv('double_bottom')             # tank top = hold tier 1 (-12.6)
Z_CT = sv('coaming_top')                    # coaming top = hatch-cover underside (11.0)
Z_CV = sv('cover_top')                      # hatch-cover top = deck tier 1 (11.9)
Z_FC = Z_MD + 3.0                           # forecastle deck
Z_BR = sv('bridge_deck')                    # wheelhouse floor (sees over 9 tiers on deck)
COAM_T = 0.25                               # coaming plate + stiffener thickness
SIDE_TANK = 2.0                             # side tank inboard of the shell, beside the hold
CELL_CLEAR = 0.05                           # cell guide clearance at each end of a 40 ft cell
GUIDE = 0.16                                # cell guide angle size

# hull keyframes: (distance, keel z / T, flat-bottom half width / HB, bilge radius, half width at the bilge top,
# at the waterline, at the deck edge (all / HB)).  AFT_KEYS by distance from the transom, FORE_KEYS from the stem.
AFT_KEYS = [(0.0, -0.10, 0.37, 2.5, 0.62, 0.72, 0.89),
            (8.0, -0.24, 0.21, 3.5, 0.54, 0.77, 0.945),
            (13.5, -0.307, 0.05, 3.0, 0.33, 0.81, 0.97),
            (16.0, -0.87, 0.025, 6.0, 0.13, 0.85, 0.985),
            (28.0, -0.975, 0.04, 7.0, 0.29, 0.91, 1.0),
            (45.0, -1.0, 0.17, 6.0, 0.58, 0.97, 1.0),
            (70.0, -1.0, 0.58, 4.0, 0.91, 0.996, 1.0),
            (95.0, -1.0, 0.896, 2.5, 1.0, 1.0, 1.0)]
FORE_KEYS = [(71.0, -1.0, 0.896, 2.5, 1.0, 1.0, 1.0),
             (46.0, -1.0, 0.62, 3.5, 0.89, 0.98, 1.0),
             (26.0, -1.0, 0.29, 4.0, 0.58, 0.81, 0.98),
             (14.0, -0.93, 0.06, 4.0, 0.22, 0.48, 0.88),
             (8.0, -0.62, 0.025, 3.0, 0.09, 0.22, 0.74),
             (4.0, -0.25, 0.012, 2.0, 0.04, 0.07, 0.55),
             (1.5, 0.12, 0.006, 1.0, 0.012, 0.015, 0.30),
             (0.0, 0.45, 0.003, 0.5, 0.004, 0.005, 0.03)]      # raked stem above the bulb
Z_LEVELS = (0.0, -1.2, 5.0, 2.0, 0.0, -0.8, -4.0, -8.0, -11.5)   # side ring levels (first two: below the deck)

MATS = {}


# =============================================================================
# layout: length overall, slots, bays
# =============================================================================

class Layout:
    """The ship's plan for `bays` 40 ft bays.  s = distance from the transom (authored y = LOA / 2 - s).  Slots run
    from the bow: the cargo bays (BAY_P each), the deckhouse slot (DH_SLOT) and the funnel-casing slot (FN_SLOT)."""

    def __init__(self, bays):
        self.n = bays
        self.slots = bays + 2
        self.loa = FORE + bays * BAY_P + DH_SLOT + FN_SLOT + AFT
        self.s_fc = self.loa - FORE                             # forecastle break = forward edge of slot 1
        p = (self.loa - FORE - AFT) / self.slots                # mean slot length, to place the two blocks
        j_d = int(round((0.6 * self.loa - AFT) / p + 0.5))      # slot counted from the stern
        j_f = int(round((0.25 * self.loa - AFT) / p + 0.5))
        self.k_d = self.slots + 1 - j_d                         # slot counted from the bow
        self.k_f = self.slots + 1 - j_f
        self.deckhouse_after = self.k_d - 1
        self.funnel_after = self.k_f - 2
        self.lengths = [DH_SLOT if k == self.k_d else FN_SLOT if k == self.k_f else BAY_P
                        for k in range(1, self.slots + 1)]
        self.mid_scale = min(1.0, self.loa / (AFT_KEYS[-1][0] + FORE_KEYS[0][0] + 10.0))

    def y(self, s):
        return self.loa / 2 - s

    def slot_of_bay(self, b):
        return b + (b > self.deckhouse_after) + (b > self.funnel_after)

    def slot_s(self, k):
        """(aft s, centre s, forward s) of slot k (1 = forward-most)."""
        s1 = self.s_fc - sum(self.lengths[:k - 1])
        s0 = s1 - self.lengths[k - 1]
        return s0, (s0 + s1) / 2, s1

    def bay_s(self, b):
        return self.slot_s(self.slot_of_bay(b))

    def is_cargo(self, k):
        return k not in (self.k_d, self.k_f)

    def bay_of_slot(self, k):
        return k - (k > self.k_d) - (k > self.k_f)


# =============================================================================
# hull form
# =============================================================================

def _smooth(t):
    t = min(max(t, 0.0), 1.0)
    return t * t * (3 - 2 * t)


def _interp(keys, d):
    keys = sorted(keys, key=lambda k: k[0])
    if d <= keys[0][0]:
        return keys[0][1:]
    for a, b in zip(keys, keys[1:]):
        if d <= b[0]:
            t = _smooth((d - a[0]) / (b[0] - a[0]))
            return tuple(x + (y - x) * t for x, y in zip(a[1:], b[1:]))
    return keys[-1][1:]


class Station:
    """The hull section at s: keel z, flat-bottom half width, bilge radius, half widths (absolute), deck z."""

    def __init__(self, lay, s):
        self.s = s
        k = lay.mid_scale
        d = lay.loa - s
        if s <= AFT_KEYS[-1][0] * k:
            f = _interp(AFT_KEYS, s / k)
        elif d <= FORE_KEYS[0][0] * k:
            f = _interp(FORE_KEYS, d / k)
        else:
            f = AFT_KEYS[-1][1:]
        zb, wb, r, hl, hw, hd = f
        self.zb = zb * T
        self.wb, self.r = wb * HB, r
        self.hl, self.hw, self.hd = hl * HB, hw * HB, hd * HB
        self.zd = deck_z(lay, s)

    def hb(self, z):
        """Half breadth of the shell at height z (0 below the keel)."""
        z0 = self.zb + self.r
        if z < self.zb:
            return 0.0
        if z < z0:
            u = (z0 - z) / self.r
            return self.wb + (self.hl - self.wb) * sqrt(max(0.0, 1 - u * u))
        zs, hs = [z0], [self.hl]
        if z0 < -0.01:
            zs.append(0.0)
            hs.append(self.hw)
        zs.append(self.zd)
        hs.append(self.hd)
        return float(np.interp(z, zs, hs))

    def half_ring(self):
        """Starboard half section (authored +X... mirrored by the caller) from the deck edge down to the keel's flat
        end: a constant point count whatever the station."""
        z0 = self.zb + self.r
        levels = [self.zd + Z_LEVELS[0], self.zd + Z_LEVELS[1]] + [z for z in Z_LEVELS[2:]]
        kept = [z for z in levels if z > z0 + 0.05]
        pts = [(self.hb(z), z) for z in kept]
        nb = 3 + len(levels) - len(kept)
        for i in range(nb + 1):
            a = -pi / 2 * i / nb
            pts.append((self.wb + (self.hl - self.wb) * cos(a), z0 + self.r * sin(a)))
        return pts


def deck_z(lay, s):
    if s < lay.s_fc - 1e-6:
        return Z_MD
    d = lay.loa - s
    return Z_FC + 1.6 * _smooth((12.0 - d) / 12.0)          # sheer rising to the stem


def stations(lay):
    k = lay.mid_scale
    ss = list(np.arange(0.0, 97.0 * k, 3.0 * k))
    ss += list(np.linspace(97.0 * k, lay.loa - 73.0 * k, 4))
    ss += list(lay.loa - np.arange(72.0 * k, 0.0, -2.5 * k))
    ss += [lay.s_fc - 0.02, lay.s_fc, lay.loa - 1.0, lay.loa - 0.4, lay.loa]
    ss = sorted(set(round(float(x), 4) for x in ss if 0.0 <= x <= lay.loa))
    return [Station(lay, s) for s in ss]


# =============================================================================
# materials and small helpers
# =============================================================================

def build_materials():
    MATS.update({
        'Hull': M.paint('Hull', (0.028, 0.040, 0.060), rough=0.42, wear=0.25, dirt=0.6),
        'Antifoul': M.paint('Antifoul', (0.30, 0.035, 0.025), rough=0.6, wear=0.1, dirt=0.4),
        'Deck': M.paint('Deck', (0.10, 0.14, 0.115), rough=0.6, wear=0.4),
        'HoldPaint': M.paint('HoldPaint', (0.34, 0.35, 0.34), rough=0.55, wear=0.3),
        'Coaming': M.paint('Coaming', (0.20, 0.21, 0.22), rough=0.45, wear=0.35),
        'Cover': M.paint('Cover', (0.16, 0.17, 0.18), rough=0.45, wear=0.35),
        'Lashing': M.paint('Lashing', (0.36, 0.035, 0.025), rough=0.45, wear=0.3),
        'White': M.paint('White', (0.72, 0.72, 0.69), rough=0.38, wear=0.2),
        'Funnel': M.paint('Funnel', (0.13, 0.135, 0.14), rough=0.4, wear=0.2),
        'FunnelTop': M.paint('FunnelTop', (0.018, 0.018, 0.02), rough=0.5, wear=0.1),
        'Machinery': M.paint('Machinery', (0.10, 0.20, 0.12), rough=0.4, wear=0.5),
        'Steel': M.dark_steel('Steel', color=(0.08, 0.08, 0.085)),
        'Guide': M.dark_steel('Guide', color=(0.13, 0.13, 0.135), rough=0.5),
        'Bronze': M.dark_steel('Bronze', color=(0.55, 0.38, 0.17), rough=0.3, metal=0.95),
        'Orange': M.paint('Orange', (0.85, 0.22, 0.02), rough=0.35, wear=0.15),
        'Glass': M.glass('Glass'),
        'HoldDark': M.plastic('HoldDark', color=(0.03, 0.03, 0.03), rough=0.8),
    })


def orient(p, faces, fn):
    """Point each face's normal along fn(face centre) (open shells: recalc cannot tell inside from out)."""
    for f in faces:
        f.normal_update()
        if f.normal.dot(V(fn(f.calc_center_median()))) < 0:
            f.normal_flip()


def grid(p, rings, mat, fn, closed=False):
    """Quads between consecutive rings (open rings unless closed); normals along fn."""
    verts = [V(v) for r in rings for v in r]
    n = len(rings[0])
    faces = []
    for i in range(len(rings) - 1):
        for j in range(n if closed else n - 1):
            a, b = i * n + j, i * n + (j + 1) % n
            faces.append((a, b, b + n, a + n))
    _, fs = p.add(verts, faces, mat, recalc=False)
    orient(p, fs, fn)
    return fs


def poly(p, pts, mat, normal):
    _, fs = p.add([V(v) for v in pts], [tuple(range(len(pts)))], mat, recalc=False)
    orient(p, fs, lambda c: normal)
    return fs


def mk(p, bevel=0.0, seg=1, angle=40.0):
    ob = p.build(MATS)
    finish(ob, bevel, seg, angle, 35.0, check=False)
    return ob


def bar(p, a, b, r, mat, n=4):
    p.cylinder(V(a), V(b), r, mat, n=n)


# =============================================================================
# hull, bulb, rudder, propeller
# =============================================================================

def build_hull(lay, sts):
    p = Part('Hull', bevel=False)
    rings = []
    for st in sts:
        y = lay.y(st.s)
        half = st.half_ring()
        ring = [(x, y, z) for x, z in half] + [(0.0, y, st.zb)] + [(-x, y, z) for x, z in reversed(half)]
        rings.append(ring)

    def outward(c):
        return (c.x, 0.0, c.z + 3.0)
    fs = grid(p, rings, 'Hull', outward)
    poly(p, rings[0], 'Hull', (0, 1, 0))                       # transom (aft = +Y)
    poly(p, rings[-1], 'Hull', (0, -1, 0))
    ia = p.mi('Antifoul')
    for f in p.bm.faces:
        if f.calc_center_median().z < -0.05:
            f.material_index = ia
    return mk(p)


def build_underwater(lay):
    p = Part('Underwater')
    # bulbous bow: a teardrop on the keel line, its nose just aft of the stem at the deck
    yb = lay.y(lay.loa)
    zc = -0.55 * T
    prof = [(yb + 36.0, 0.3), (yb + 28.0, 2.6), (yb + 18.0, 3.7), (yb + 9.0, 4.0), (yb + 5.0, 3.6),
            (yb + 2.6, 2.6), (yb + 1.6, 1.4), (yb + 1.2, 0.05)]
    verts, _ = p.lathe(prof, 16, 'Antifoul', center=(0, 0, zc), axis='Y')
    p.transform_verts(verts, Matrix.Translation((0, 0, zc)) @ Matrix.Diagonal((1.0, 1.0, 1.15, 1.0)) @
                      Matrix.Translation((0, 0, -zc)))
    # rudder (semi-balanced blade under the counter)
    st = Station(lay, 7.5)
    top = st.zb + 0.3
    p.box((0, lay.y(7.5), (top - 0.82 * T) / 2), (1.3, 6.2, top + 0.82 * T), 'Antifoul')
    # propeller: hub on the shaft line, 5 blades
    zh = -0.63 * T
    p.cylinder((0, lay.y(17.5), zh), (0, lay.y(12.0), zh), 1.0, 'Bronze', n=12)
    p.sphere((0, lay.y(12.0), zh), 1.0, 'Bronze', u=10, v=6, scale=(1, 1.3, 1))
    for i in range(5):
        a = 2 * pi * i / 5
        R = Matrix.Rotation(a, 3, 'Y') @ Matrix.Rotation(radians(28), 3, 'Z')
        c = V((0, lay.y(13.0), zh)) + Matrix.Rotation(a, 3, 'Y') @ V((0, 0, 2.55))
        p.box(c, (0.18, 1.5, 3.5), 'Bronze', rot=R)
    return mk(p, 0.05)


# =============================================================================
# decks, forecastle front, bulwarks
# =============================================================================

def build_decks(lay, sts, bays):
    p = Part('Decks', bevel=False)
    up = (0, 0, 1)

    def plate(s0, s1, x_in=None, z_fn=None):
        ss = sorted({s0, s1} | {st.s for st in sts if s0 < st.s < s1})
        right, left = [], []
        for s in ss:
            st = Station(lay, s)
            z = st.zd if z_fn is None else z_fn(s)
            h, y = st.hd, lay.y(s)
            if x_in is None:
                right.append([(h, y, z), (-h, y, z)])
            else:
                xi = min(x_in, h - 0.01)
                right.append([(h, y, z), (xi, y, z)])
                left.append([(-xi, y, z), (-h, y, z)])
        grid(p, right, 'Deck', lambda c: up)
        if left:
            grid(p, left, 'Deck', lambda c: up)

    plate(0.0, AFT, z_fn=lambda s: Z_MD)
    for k in range(1, lay.slots + 1):
        s0, sc, s1 = lay.slot_s(k)
        if not lay.is_cargo(k):
            plate(s0, s1, z_fn=lambda s: Z_MD)
            continue
        b = bays[lay.bay_of_slot(k)]
        hl = b['coam_half_len']
        plate(s0, sc - hl, z_fn=lambda s: Z_MD)
        plate(sc - hl, sc + hl, x_in=b['coam_half_w'], z_fn=lambda s: Z_MD)
        plate(sc + hl, min(s1, lay.s_fc - 0.02), z_fn=lambda s: Z_MD)
    plate(lay.s_fc, lay.loa - 0.4)
    # forecastle front bulkhead
    st = Station(lay, lay.s_fc)
    y = lay.y(lay.s_fc)
    poly(p, [(st.hd, y, Z_MD), (-st.hd, y, Z_MD), (-st.hd, y, st.zd), (st.hd, y, st.zd)], 'Hull', (0, 1, 0))
    return mk(p)


def build_bulwarks(lay):
    p = Part('Bulwarks')
    # forecastle bulwark round the stem
    ss = list(np.linspace(lay.s_fc, lay.loa - 0.6, 14))
    path = [(Station(lay, s).hd - 0.08, lay.y(s), deck_z(lay, s)) for s in ss]
    tip = (0.0, lay.y(lay.loa - 0.15), deck_z(lay, lay.loa))
    path = path + [tip] + [(-x, y, z) for x, y, z in reversed(path)]
    p.sweep(path, [(0, -0.16), (1.4, -0.16), (1.4, 0.0), (0, 0.0)], 'Hull', side=(0, 0, 1))
    # aft bulwark round the transom
    ss = list(np.linspace(AFT - 0.5, 0.15, 5))
    path = [(Station(lay, s).hd - 0.08, lay.y(s), Z_MD) for s in ss]
    path = path + [(-x, y, z) for x, y, z in reversed(path)]
    p.sweep(path, [(0, 0.0), (1.2, 0.0), (1.2, 0.16), (0, 0.16)], 'Hull', side=(0, 0, 1))
    return mk(p, 0.03)


# =============================================================================
# holds, cell guides, coamings, hatch covers, pedestals
# =============================================================================

def plan_bays(lay):
    """Per bay: hold rows and tiers, deck rows, coaming size; from the hull at the bay's narrower end."""
    bays = {}
    for b in range(1, lay.n + 1):
        s0, sc, s1 = lay.bay_s(b)
        ends = [Station(lay, s0 + 0.2), Station(lay, s1 - 0.2)]
        narrow = min(ends, key=lambda st: st.hd)
        w_room = narrow.hb(Z_MD) - SIDE_TANK
        rows = HOLD_ROWS
        while rows > 3 and rows * ROW_P / 2 + 0.15 > w_room:
            rows -= 2
        w_top = rows * ROW_P / 2 + 0.15
        tiers = HOLD_TIERS
        z_tt = Z_TT
        while tiers > 2 and min(st.hb(z_tt + 0.3) for st in ends) - SIDE_TANK * 0.5 < min(w_top, 3 * ROW_P / 2 + 0.2):
            z_tt += TIER_P
            tiers -= 1
        drows = DECK_ROWS
        while drows > 3 and drows * ROW_P / 2 > min(st.hd for st in ends) + 0.05:
            drows -= 2
        bays[b] = dict(s=(s0, sc, s1), ends=ends, rows=rows, first_row=(HOLD_ROWS - rows) // 2 + 1, tiers=tiers,
                       first_tier=HOLD_TIERS - tiers + 1, z_tt=z_tt, w_top=w_top, coam_half_w=w_top + COAM_T,
                       coam_half_len=C_L / 2 + CELL_CLEAR + GUIDE + COAM_T, deck_rows=drows,
                       deck_first_row=(DECK_ROWS - drows) // 2 + 1)
    return bays


def hold_ring(st, y, w_top, z_tt):
    zs = np.linspace(Z_MD, z_tt, 6)
    half = [(max(1.0, min(w_top, st.hb(z) - SIDE_TANK)), z) for z in zs]
    return [(x, y, z) for x, z in half] + [(-x, y, z) for x, z in reversed(half)]


def build_holds(lay, bays):
    p = Part('Holds', bevel=False)
    for b, d in bays.items():
        s0, sc, s1 = d['s']
        ya, yf = lay.y(sc - d['coam_half_len'] + COAM_T), lay.y(sc + d['coam_half_len'] - COAM_T)
        ra = hold_ring(d['ends'][0], ya, d['w_top'], d['z_tt'])
        rf = hold_ring(d['ends'][1], yf, d['w_top'], d['z_tt'])
        ctr = V((0, lay.y(sc), Z_MD))
        grid(p, [ra, rf], 'HoldPaint', lambda c: ctr - c)
        poly(p, ra, 'HoldPaint', (0, -1, 0))
        poly(p, rf, 'HoldPaint', (0, 1, 0))
    return mk(p)


def build_hold_lids(lay, bays):
    """LOD2: a dark lid at deck level over each hold (seen when a cover is lifted far away)."""
    p = Part('HoldLids', bevel=False)
    for d in bays.values():
        s0, sc, s1 = d['s']
        y0, y1 = lay.y(sc - d['coam_half_len']), lay.y(sc + d['coam_half_len'])
        w = d['coam_half_w']
        poly(p, [(w, y0, Z_CT - 0.3), (-w, y0, Z_CT - 0.3), (-w, y1, Z_CT - 0.3), (w, y1, Z_CT - 0.3)],
             'HoldDark', (0, 0, 1))
    return mk(p)


def build_cell_guides(lay, bays, step=1):
    """Vertical angle guides at every row boundary at both ends of each 40 ft cell, from the lowest tier the hull
    allows to the coaming top.  step 2: every other boundary (LOD1)."""
    p = Part('CellGuides' if step == 1 else 'CellGuides_L1', bevel=False)
    g = GUIDE
    for d in bays.values():
        s0, sc, s1 = d['s']
        rows = d['rows']
        for sign, st in ((-1, d['ends'][0]), (1, d['ends'][1])):
            y = lay.y(sc + sign * (C_L / 2 + CELL_CLEAR + g / 2))   # against the end bulkhead
            for i in range(0, rows + 1, step):
                x = -rows * ROW_P / 2 + i * ROW_P
                zb = d['z_tt']
                while zb < Z_MD and st.hb(zb) - SIDE_TANK < abs(x) + 0.1:
                    zb += TIER_P
                if zb >= Z_MD:
                    continue
                p.box((x, y, (zb + Z_CT) / 2), (g, g, Z_CT - zb), 'Guide')
    return mk(p)


def build_coamings(lay, bays):
    p = Part('Coamings', bevel=False)
    h = Z_CT - Z_MD
    for d in bays.values():
        s0, sc, s1 = d['s']
        w, hl = d['coam_half_w'], d['coam_half_len']
        yc = lay.y(sc)
        for sx in (1, -1):
            p.box((sx * (w - COAM_T / 2), yc, Z_MD + h / 2), (COAM_T, 2 * hl, h), 'Coaming')
            p.box((sx * (w + 0.12), yc, Z_CT - 0.12), (0.24, 2 * hl, 0.24), 'Coaming')       # top flat bar
            n = max(2, int(2 * hl / 3.2))
            for i in range(n + 1):                                                          # stays
                yy = yc - hl + 0.4 + i * (2 * hl - 0.8) / n
                p.box((sx * (w + 0.45), yy, Z_MD + 0.75), (0.9, 0.06, 1.5), 'Coaming')
        for sy in (1, -1):
            p.box((0, yc + sy * (hl - COAM_T / 2), Z_MD + h / 2), (2 * w, COAM_T, h), 'Coaming')
    return mk(p)


def build_pedestals(lay, bays):
    """Container stools under the outer deck rows that stand beyond the hatch covers."""
    p = Part('Pedestals', bevel=False)
    for d in bays.values():
        s0, sc, s1 = d['s']
        rows = d['deck_rows']
        for i in range(rows):
            x = (-(rows - 1) / 2 + i) * ROW_P
            if abs(x) < d['coam_half_w'] + 0.05:
                continue
            for sy in (1, -1):
                y = lay.y(sc + sy * (C_L / 2 - 0.35))
                p.box((x, y, (Z_MD + Z_CV) / 2), (C_W * 0.85, 0.5, Z_CV - Z_MD), 'Coaming')
    return mk(p, 0.03)


def cover_layout(d):
    """[(x centre, width)] of the pontoon covers across a bay, and the cover length."""
    total = 2 * d['coam_half_w'] + 0.2
    n = int(sv('covers_per_bay')) if total > 30.0 else 2
    gap = 0.06
    w = (total - (n - 1) * gap) / n
    xs = [-total / 2 + w / 2 + i * (w + gap) for i in range(n)]
    return [(x, w) for x in xs], 2 * d['coam_half_len']


def build_cover(name, w, ln, centre, level):
    """One pontoon hatch cover, built at its place; level 0 / 1 / 2."""
    x, y, z = centre
    h = Z_CV - Z_CT
    p = Part(name, bevel=level < 2)
    if level == 2:
        p.box(centre, (w, ln, h), 'Cover')
        return mk(p)
    p.box((x, y, z - 0.05), (w, ln, h - 0.1), 'Cover')
    if level == 1:
        p.box((x, y, z + h / 2 - 0.05), (w - 0.5, ln - 0.5, 0.1), 'Cover')
        return mk(p)
    with p.no_bevel():
        p.box((x, y, z + h / 2 - 0.05), (w - 0.5, ln - 0.5, 0.1), 'Cover')           # raised top plate
        for sx in (1, -1):
            for sy in (1, -1):                                                         # lifting pockets
                with p.no_bevel():
                    p.box((x + sx * (w / 2 - 0.9), y + sy * (ln / 2 - 0.9), z + h / 2 + 0.06), (0.6, 0.6, 0.12),
                          'Steel')
            with p.no_bevel():
                p.box((x + sx * (w / 2 - 0.05), y, z - h / 2 + 0.15), (0.12, ln - 1.0, 0.3), 'Steel')   # seal
    return mk(p, 0.06)


# =============================================================================
# lashing bridges, breakwater, deckhouse, funnel casing, mooring gear
# =============================================================================

def build_lashing_bridges(lay, bays, detail=True):
    """A lashing bridge in each gap between two cargo bays: posts at every other row line, solid end frames at the
    ship's side, two walkway decks (one and two tiers above the covers) with kick plates and rails, X-bracing below
    the first walkway.  LOD1 (detail False): frames, posts, walkways and kick plates only."""
    p = Part('LashingBridges' if detail else 'LashingBridges_L1', bevel=False)
    z1, z2 = Z_CV + TIER_P, Z_CV + 2 * TIER_P
    top = z2 + 1.1
    for k in range(1, lay.slots):
        if not (lay.is_cargo(k) and lay.is_cargo(k + 1)):
            continue
        b0, b1 = bays[lay.bay_of_slot(k)], bays[lay.bay_of_slot(k + 1)]
        rows = min(b0['deck_rows'], b1['deck_rows'])
        y = lay.y(lay.slot_s(k)[0])
        W = rows * ROW_P / 2
        xs = [-W + i * ROW_P for i in range(0, rows + 1, 2)]
        if abs(xs[-1] - W) > 0.01:
            xs.append(W)
        xs = [max(-W + 0.15, min(W - 0.15, x)) for x in xs]        # posts inside the outer rows' line
        for x in xs[1:-1]:
            p.box((x, y, (Z_MD + top) / 2), (0.28, 0.3, top - Z_MD), 'Lashing')
        for sx in (1, -1):                                          # solid end frames over the side passage
            p.box((sx * (W - 0.65), y, (Z_MD + top) / 2), (1.2, 1.3, top - Z_MD), 'Lashing')
        for z in (z1, z2):
            p.box((0, y, z - 0.06), (2 * W - 0.1, 0.62, 0.12), 'Lashing')                 # walkway deck
            for sy in (1, -1):
                p.box((0, y + sy * 0.3, z + 0.15), (2 * W - 0.1, 0.04, 0.3), 'Lashing')  # kick plates
                if detail:
                    for h in (0.55, 1.05):
                        bar(p, (-W + 1.25, y + sy * 0.3, z + h), (W - 1.25, y + sy * 0.3, z + h), 0.03, 'Lashing')
        if detail:
            for xa, xb in zip(xs, xs[1:]):
                bar(p, (xa, y, Z_CV + 0.2), (xb, y, z1 - 0.2), 0.07, 'Lashing')
                bar(p, (xb, y, Z_CV + 0.2), (xa, y, z1 - 0.2), 0.07, 'Lashing')
    return mk(p)


def build_breakwater(lay):
    p = Part('Breakwater')
    s = lay.s_fc + 1.2
    st = Station(lay, s)
    w = st.hd - 0.6
    H = 6.0
    z = Z_FC
    path = [(w, lay.y(s), z), (w * 0.5, lay.y(s + 1.4), z), (0, lay.y(s + 2.4), z), (-w * 0.5, lay.y(s + 1.4), z),
            (-w, lay.y(s), z)]
    p.sweep(path, [(0, -0.12), (H, -0.12), (H, 0.12), (0, 0.12)], 'Hull', side=(0, 0, 1))
    for i in range(9):                                                                 # stiffening ribs aft
        t = -1 + 2 * i / 8
        x = t * w * 0.92
        yy = lay.y(s + 2.4 * (1 - abs(t)) ** 0.9) + 0.75
        p.box((x, yy, z + H * 0.42), (0.14, 1.5, H * 0.84), 'Hull')
    return mk(p, 0.03)


def build_deckhouse(lay):
    p = Part('Deckhouse')
    s0, sc, s1 = lay.slot_s(lay.k_d)
    yc = lay.y(sc)
    L_ = DH_SLOT - 1.6
    Wh = 13.0
    p.box((0, yc, (Z_MD + Z_BR) / 2), (2 * Wh, L_, Z_BR - Z_MD), 'White')
    p.box((0, yc, Z_MD + 1.5), (2 * Wh + 3.0, L_ + 1.0, 3.0), 'White')               # base / stores deck
    # window bands per deck, all four faces
    with p.no_bevel():
        for i in range(9):
            z = Z_MD + 4.8 + i * 2.8
            if z > Z_BR - 1.5:
                break
            for sy in (1, -1):
                p.box((0, yc + sy * (L_ / 2 + 0.03), z), (2 * Wh - 3.0, 0.08, 0.9), 'Glass')
            for sx in (1, -1):
                p.box((sx * (Wh + 0.03), yc, z), (0.08, L_ - 2.5, 0.9), 'Glass')
    # wheelhouse with bridge wings to the ship's side
    yw = yc - 0.6
    wd = L_ - 0.4                                                                      # wheelhouse depth
    p.box((0, yw, Z_BR + 1.75), (30.0, wd, 3.5), 'White')
    p.box((0, yw - 0.4, Z_BR - 0.25), (2 * HB - 0.2, wd + 0.6, 0.5), 'White')          # wing deck
    p.box((0, yw - wd / 2 - 0.4, Z_BR + 3.65), (31.0, 1.4, 0.3), 'White')              # visor
    for sx in (1, -1):
        p.box((sx * (HB - 0.25), yw - 0.4, Z_BR + 0.6), (0.3, wd + 0.6, 1.2), 'White')    # wing bulwarks
        p.box((sx * (15.0 + (HB - 15.0) / 2), yw - wd / 2 - 0.55, Z_BR + 0.6), (HB - 15.2, 0.3, 1.2), 'White')
        p.box((sx * (HB - 1.6), yw - wd / 2 + 1.6, Z_BR + 2.6), (2.2, 3.0, 2.2), 'White')  # wing cab
        p.box((sx * (HB - 1.6), yw - wd / 2 + 0.07, Z_BR + 2.8), (2.0, 0.06, 1.2), 'Glass')
    with p.no_bevel():
        p.box((0, yw - wd / 2 - 0.03, Z_BR + 2.3), (29.0, 0.08, 1.7), 'Glass')            # wheelhouse front
        for sx in (1, -1):
            p.box((sx * 15.03, yw, Z_BR + 2.3), (0.08, wd - 2.4, 1.5), 'Glass')
    # compass deck, mast, radar scanners, horn
    zt = Z_BR + 3.5
    bar(p, (0, yw + 2.0, zt), (0, yw + 2.0, zt + 7.0), 0.35, 'White', n=8)
    bar(p, (-3.5, yw + 2.0, zt + 5.0), (3.5, yw + 2.0, zt + 5.0), 0.15, 'White', n=6)
    for sx, h in ((1, 1.2), (-1, 2.2)):
        bar(p, (sx * 5.0, yw - 1.0, zt), (sx * 5.0, yw - 1.0, zt + h), 0.3, 'White', n=8)
        p.box((sx * 5.0, yw - 1.0, zt + h + 0.2), (5.5, 0.35, 0.28), 'Steel')
    # lifeboats on davits each side of the house
    for sx in (1, -1):
        x = sx * (Wh + 2.4)
        p.sphere((x, yc + 1.0, Z_MD + 12.0), 1.0, 'Orange', u=14, v=8, scale=(1.5, 4.2, 1.4))
        for dy in (-3.0, 3.0):
            p.box((sx * (Wh + 1.0), yc + 1.0 + dy, Z_MD + 13.2), (2.6, 0.3, 0.3), 'Steel')
    return mk(p, 0.05)


def build_funnel(lay):
    p = Part('Funnel')
    s0, sc, s1 = lay.slot_s(lay.k_f)
    yc = lay.y(sc)
    L_ = FN_SLOT - 1.6
    z_c = Z_MD + 9.0
    p.box((0, yc, (Z_MD + z_c) / 2), (20.0, L_, z_c - Z_MD), 'White')
    with p.no_bevel():
        for sx in (1, -1):                                                              # engine-room vents
            for i in range(3):
                p.box((sx * 10.04, yc - 3.0 + i * 3.0, z_c - 3.0), (0.1, 2.0, 2.4), 'Steel')
    z_top = Z_BR + 1.0
    rings = []
    for z, hx, hy, dy in ((z_c, 5.2, 3.8, 0.0), (z_top - 2.2, 4.6, 3.4, 0.9), (z_top, 4.5, 3.3, 1.1)):
        rings.append([V((x * hx, yc + dy + y * hy, z)) for x, y in K.rrect(2, 2, 0.45, 3)])
    p.loft(rings, 'Funnel', band_mats=['Funnel', 'FunnelTop'], cap_mat='FunnelTop')
    for dx in (-1.6, 0.0, 1.6):
        bar(p, (dx, yc + 1.3, z_top - 1.0), (dx, yc + 1.3, z_top + 1.4), 0.55, 'FunnelTop', n=10)
    return mk(p, 0.05)


def winch(p, x, y, z, along='X', drum=1.0, length=2.6):
    p.box((x, y, z + 0.35), (length + 1.2, 1.6, 0.7) if along == 'X' else (1.6, length + 1.2, 0.7), 'Machinery')
    d = V((1, 0, 0)) if along == 'X' else V((0, 1, 0))
    c = V((x, y, z + 0.7 + drum))
    p.cylinder(c - d * length / 2, c + d * length / 2, drum, 'Machinery', n=14)
    for s in (-1, 1):
        p.cylinder(c + d * s * (length / 2 + 0.05), c + d * s * (length / 2 + 0.2), drum + 0.25, 'Machinery', n=14)
        p.box(c + d * s * (length / 2 + 0.45) - V((0, 0, drum * 0.5)),
              (0.3, 1.4, drum * 2 + 0.6) if along == 'X' else (1.4, 0.3, drum * 2 + 0.6), 'Machinery')


def bitts(p, x, y, z):
    for dy in (-0.55, 0.55):
        p.cylinder((x, y + dy, z), (x, y + dy, z + 0.9), 0.3, 'Machinery', n=10)
        p.cylinder((x, y + dy, z + 0.9), (x, y + dy, z + 1.0), 0.4, 'Machinery', n=10)
    p.box((x, y, z + 0.05), (0.9, 2.0, 0.1), 'Machinery')


def build_mooring(lay):
    p = Part('Mooring', bevel=False)
    # forecastle: two windlasses with chain pipes and stoppers, mooring winches, bitts, fairleads, foremast
    for sx in (1, -1):
        s = lay.loa - 11.0
        z = deck_z(lay, s)
        winch(p, sx * 4.0, lay.y(s), z, 'X', drum=0.9, length=2.0)
        p.cylinder((sx * 4.0, lay.y(s - 0.2), z + 1.6), (sx * 4.0, lay.y(s + 4.5), z + 0.4), 0.18, 'Steel')  # chain
        p.box((sx * 4.0, lay.y(s + 3.0), z + 0.4), (1.0, 1.2, 0.8), 'Machinery')                    # stopper
        s2 = lay.s_fc + 5.5
        winch(p, sx * 6.5, lay.y(s2), Z_FC, 'X', drum=0.75, length=2.4)
        for s3 in (lay.s_fc + 2.0, lay.loa - 6.0, lay.loa - 15.0):
            st = Station(lay, s3)
            bitts(p, sx * (st.hd - 1.6), lay.y(s3), deck_z(lay, s3))
            p.box((sx * (st.hd - 0.12), lay.y(s3 + 1.6), deck_z(lay, s3) + 0.9), (0.4, 1.4, 0.7), 'Steel')
    sm = lay.loa - 5.0
    bar(p, (0, lay.y(sm), deck_z(lay, sm)), (0, lay.y(sm), deck_z(lay, sm) + 11.0), 0.3, 'Hull', n=8)
    bar(p, (-1.5, lay.y(sm), deck_z(lay, sm) + 9.0), (1.5, lay.y(sm), deck_z(lay, sm) + 9.0), 0.1, 'Hull', n=6)
    # anchors in their hawse pockets
    for sx in (1, -1):
        s = lay.loa - 8.0
        st = Station(lay, s)
        za = Z_MD - 1.5
        x = sx * (st.hb(za) + 0.2)
        p.box((x, lay.y(s), za), (0.6, 2.4, 2.4), 'Steel')                                  # pocket rim
        p.box((x + sx * 0.25, lay.y(s), za - 2.0), (0.5, 0.6, 3.0), 'Steel')                # shank
        p.box((x + sx * 0.3, lay.y(s), za - 3.6), (0.9, 2.8, 1.0), 'Steel')                 # flukes
    # aft mooring deck
    for sx in (1, -1):
        winch(p, sx * 6.0, lay.y(4.5), Z_MD, 'X', drum=0.75, length=2.4)
        for s in (1.6, AFT - 1.2):
            st = Station(lay, s)
            bitts(p, sx * (st.hd - 1.6), lay.y(s), Z_MD)
        p.box((sx * 2.5, lay.y(0.25), Z_MD + 0.8), (1.6, 0.5, 0.8), 'Steel')                # stern chocks
    return mk(p, 0.03)


# =============================================================================
# assembly, LODs, rig
# =============================================================================

def build_ship(bays_n):
    lay = Layout(bays_n)
    sts = stations(lay)
    bays = plan_bays(lay)
    build_materials()
    body = {
        'Hull': build_hull(lay, sts),
        'Underwater': build_underwater(lay),
        'Decks': build_decks(lay, sts, bays),
        'Bulwarks': build_bulwarks(lay),
        'Holds': build_holds(lay, bays),
        'CellGuides': build_cell_guides(lay, bays),
        'Coamings': build_coamings(lay, bays),
        'Pedestals': build_pedestals(lay, bays),
        'LashingBridges': build_lashing_bridges(lay, bays),
        'Breakwater': build_breakwater(lay),
        'Deckhouse': build_deckhouse(lay),
        'Funnel': build_funnel(lay),
        'Mooring': build_mooring(lay),
    }
    extra_l1 = {'CellGuides': build_cell_guides(lay, bays, step=4),
                'LashingBridges': build_lashing_bridges(lay, bays, detail=False)}
    lids = build_hold_lids(lay, bays)
    covers = {}
    for b, d in bays.items():
        s0, sc, s1 = d['s']
        lay_c, ln = cover_layout(d)
        zc = (Z_CT + Z_CV) / 2
        for n, (x, w) in enumerate(lay_c, 1):
            nm = f'HatchCover_{b}_{n}'
            c = (x, lay.y(sc), zc)
            covers[nm] = dict(centre=c, w=w, ln=ln,
                              lods=[build_cover(f'{nm}_LOD{lv}', w, ln, c, lv) for lv in range(3)])
    return lay, bays, body, extra_l1, lids, covers


# LOD1 / LOD2 decimation ratios of the body parts (None: left out of that level; 'own': a simpler build)
LOD_PLAN = {'Hull': (0.45, 0.13), 'Underwater': (0.4, 0.12), 'Decks': (0.5, 0.15), 'Bulwarks': (0.5, None),
            'Holds': (0.6, None), 'CellGuides': ('own', None), 'Coamings': (0.25, None), 'Pedestals': (0.5, None),
            'LashingBridges': ('own', None), 'Breakwater': (0.5, None), 'Deckhouse': (0.3, 0.04),
            'Funnel': (0.4, 0.06), 'Mooring': (0.15, None)}


def build_lods(body, extra_l1, lids, covers):
    l1, l2 = [], [lids]
    for name, ob in body.items():
        r1, r2 = LOD_PLAN[name]
        l1.append(extra_l1[name] if r1 == 'own' else K.make_lod(ob, r1, name + '_LOD1'))
        if r2:
            l2.append(K.make_lod(ob, r2, name + '_LOD2'))
    lods = {'Body': [K.join(list(body.values()), 'Body_LOD0'), K.join(l1, 'Body_LOD1'), K.join(l2, 'Body_LOD2')]}
    for nm, c in covers.items():
        lods[nm] = c['lods']
    return lods


def sockets(lay):
    """Authored positions of the model's sockets (Unity (x, y, z) = (-x, z, -y))."""
    b1 = lay.bay_s(1)[1]
    sd = lay.slot_s(lay.k_d)[1]
    return {
        'Bow': (0.0, lay.y(lay.loa), 0.0),
        'Stern': (0.0, lay.y(0.0), 0.0),
        'BerthSide': (-HB, 0.0, 0.0),
        'Bridge': (0.0, lay.y(sd), Z_BR),
        'Cell_Origin_Hold': ((HOLD_ROWS - 1) / 2 * ROW_P, lay.y(b1), Z_TT),
        'Cell_Origin_Deck': ((DECK_ROWS - 1) / 2 * ROW_P, lay.y(b1), Z_CV),
    }


def cell_authored(lay, kind, b, r, t):
    """A cell's container pivot through the spec's grid formula (Unity), converted to the authored frame."""
    o = L.socket(NAME, 'Cell_Origin_Hold' if kind == 'hold' else 'Cell_Origin_Deck')
    dz = (b - 1) * BAY_P + (b > lay.deckhouse_after) * DH_SLOT + (b > lay.funnel_after) * FN_SLOT
    u = (o[0] + (r - 1) * ROW_P, o[1] + (t - 1) * TIER_P, o[2] - dz)
    return L.from_unity(u, 0)


def rig(lods, covers, socks):
    root = K.empty(NAME, (0, 0, 0), size=10, display='ARROWS')
    body = K.empty('Body', (0, 0, 0), size=5)
    bpy.context.view_layer.update()
    for m in lods['Body']:
        K.bake_into(m, body)
    K.parent_keep_local(body, root)
    for nm, c in covers.items():
        node = K.empty(nm, c['centre'], size=2)
        bpy.context.view_layer.update()
        for m in c['lods']:
            K.bake_into(m, node)
        b, n = nm.split('_')[1:]
        top = V(c['centre']) + V((0, 0, (Z_CV - Z_CT) / 2))
        ls = K.empty(f'LiftSocket_{b}_{n}', top, size=1, display='CUBE')
        bpy.context.view_layer.update()
        K.parent_keep_local(node, root)
        K.parent_keep_local(ls, node)
    for nm, pos in socks.items():
        e = K.empty(nm, pos, size=3, display='CUBE')
        K.parent_keep_local(e, root)
    bpy.context.view_layer.update()
    return root


# =============================================================================
# --look: spec check and sheets
# =============================================================================

def _cam(scene, name, loc, target, lens=35.0, ortho=None):
    cam = L._camera(scene, name, loc, target, lens, ortho)
    cam.data.clip_start = 0.5
    cam.data.clip_end = 6000.0
    return cam


def _assemble(rows, path, width=1024):
    """rows: lists of (h, w, 3+) bottom-up arrays of equal height; padded to `width`; top row first."""
    strips = []
    for r in rows:
        h = r[0].shape[0]
        s = np.hstack([t[..., :3] for t in r])
        if s.shape[1] < width:
            s = np.hstack([s, np.ones((h, width - s.shape[1], 3), np.float32)])
        strips.append(s[:, :width])
    sheet = np.vstack(strips[::-1]).astype(np.float32)
    h, w = sheet.shape[:2]
    img = bpy.data.images.new('sheet', w, h, alpha=False)
    img.pixels.foreach_set(np.dstack([sheet, np.ones((h, w, 1), np.float32)]).ravel())
    scene = bpy.context.scene
    scene.render.image_settings.file_format = 'JPEG'
    scene.render.image_settings.color_mode = 'RGB'
    scene.render.image_settings.quality = 90
    img.save_render(path, scene=scene)
    bpy.data.images.remove(img)
    print(f'[look] sheet -> {path}  ({w} x {h})')


def _photo_strip(width, height, lay, ortho):
    """The side photo scaled so its hull length matches the model's in the side tiles, waterline at the bottom."""
    if not os.path.exists(SIDE_PHOTO):
        return None
    img = bpy.data.images.load(SIDE_PHOTO)
    W, H = img.size
    arr = np.array(img.pixels[:], np.float32).reshape(H, W, 4)[..., :3]   # bottom-up
    bpy.data.images.remove(img)
    x0, x1, wl = SIDE_PHOTO_HULL
    px_per_m_model = width / ortho
    k = (lay.loa * px_per_m_model) / (x1 - x0)                              # photo px -> sheet px
    cx = (x0 + x1) / 2
    out = np.ones((height, width, 3), np.float32)
    for j in range(width):
        sx = int(round(cx + (j - width / 2) / k))
        if not 0 <= sx < W:
            continue
        for i in range(height):
            sy = int(round((H - 1 - wl) + i / k))                           # bottom-up rows from the waterline
            if 0 <= sy < H:
                out[i, j] = arr[sy, sx]
    return out


def look_sheets(lay, bays, lods, covers, out, quick):
    scene = bpy.context.scene
    out_dir = L.preview_dir(NAME, out)
    props = KM.studio(scene, k=60.0, floor=3000.0)
    water = [o for o in props.objects if o.type == 'MESH']
    for o in props.objects:
        if o.type == 'LIGHT':
            o.hide_render = True                             # studio area lights: huge reflections at this scale
    wm = bpy.data.materials.new('PreviewWater')
    K.finalize_material(K.NB(wm, period={}), (0.03, 0.05, 0.06), 0.45, 0.0)
    for o in water:
        o.data.materials.clear()
        o.data.materials.append(wm)
    sun = bpy.data.objects.new('Sun', bpy.data.lights.new('Sun', 'SUN'))
    sun.data.energy = 4.5
    sun.data.angle = radians(2.0)
    sun.rotation_euler = (radians(50), radians(10), radians(-35))
    scene.collection.objects.link(sun)
    bg = scene.world.node_tree.nodes['Background']
    bg.inputs['Color'].default_value = (0.42, 0.48, 0.56, 1)
    bg.inputs['Strength'].default_value = 0.9
    scene.view_settings.exposure = 0.8

    lod0 = [lods['Body'][0]] + [c['lods'][0] for c in covers.values()]
    lod1 = [lods['Body'][1]] + [c['lods'][1] for c in covers.values()]
    lod2 = [lods['Body'][2]] + [c['lods'][2] for c in covers.values()]
    extra = K.collection('LookExtras')
    # scale: a person on the starboard side passage beside bay 3, 40 ft containers placed through the spec's cell grid
    s2 = lay.bay_s(3)[1]
    person = KM.scale_figure(extra, (-(HB - 0.6), lay.y(s2 + 1.5), Z_MD), radians(90))
    person.scale = (L.PERSON_H / 1.78,) * 3
    boxes = []
    for kind, b, r, t, col in (('deck', 3, 19, 1, (0.55, 0.08, 0.03)), ('deck', 3, 18, 1, (0.05, 0.18, 0.45)),
                               ('deck', 3, 18, 2, (0.75, 0.75, 0.72)), ('hold', 4, 9, 1, (0.05, 0.35, 0.12)),
                               ('hold', 4, 10, 1, (0.55, 0.08, 0.03))):
        x, y, z = cell_authored(lay, kind, b, r, t)
        boxes.append(L._box(f'Box_{kind}_{b}_{r}_{t}', (C_W, C_L, C_H), (x, y, z), col, extra))
    open_covers = [o for nm, c in covers.items() if nm.split('_')[1] in ('4', '5') for o in c['lods']]
    all_objs = set(lod0 + lod1 + lod2 + water + [person] + boxes)

    def show(objs):
        on = set(objs)
        for o in all_objs:
            o.hide_render = o not in on

    spp = 12 if quick else 32
    tmp = os.path.join(out_dir, '_tile.png')

    def render(cam, objs, res, alpha=False):
        show(objs)
        a = L._render(scene, cam, tmp, res, 6 if alpha else spp, alpha)
        if alpha:
            a = np.repeat(1.0 - a[..., 3:4], 3, axis=2)
        return a[..., :3]

    loa = lay.loa
    lo, hi = L.bounds(lod0)
    top = float(hi[2])
    W = 1024
    ortho = loa * 1.04
    sh = 200
    hz = ortho * sh / W
    side_x = -900.0                                          # starboard (authored -X), bow on the image's right
    side_up = _cam(scene, 'C_side', (side_x, 0, hz / 2 - 1.0), (0, 0, hz / 2 - 1.0), ortho=ortho)
    side_full = _cam(scene, 'C_side_full', (side_x, 0, (top - T) / 2), (0, 0, (top - T) / 2),
                     ortho=ortho)
    t_side = render(side_up, lod0 + water, (W, sh))
    t_under = render(side_full, lod0, (W, sh))
    sil_cam = _cam(scene, 'C_sil', (side_x, 0, hz / 2), (0, 0, hz / 2), ortho=ortho)
    t_sil = render(sil_cam, lod0, (W, sh), alpha=True)
    photo = _photo_strip(W, sh, lay, ortho)
    q = 256
    tiles = []
    for nm, d in (('front', (0, -1, 0.12)), ('rear', (0, 1, 0.12))):
        cam = _cam(scene, 'C_' + nm, (0, d[1] * 1500, (top - T) / 2), (0, 0, (top - T) / 2), ortho=60.0)
        tiles.append(render(cam, lod0, (q, q)))
    for nm, loc, tgt in (('tq_front', (-230.0, -300.0, 130.0), (0.0, -15.0, 0.0)),
                         ('tq_rear', (210.0, 310.0, 120.0), (0.0, 10.0, 0.0))):
        tiles.append(render(_cam(scene, 'C_' + nm, loc, tgt, 35), lod0 + water, (q, q)))
    topc = _cam(scene, 'C_top', (0, 0, 1500), (0, 0, 0), ortho=ortho)
    topc.rotation_euler = (0, 0, radians(-90))
    t_top = render(topc, lod0, (W, 128))
    _assemble([[t_side], [t_under], [photo if photo is not None else t_sil], [t_sil], tiles, [t_top]],
              os.path.join(out_dir, 'contact-sheet.jpg'))
    if photo is not None:
        _assemble([[photo], [t_sil], [t_side]], os.path.join(out_dir, 'silhouette-vs-photo.jpg'))

    # second sheet: scale, holds and cell guides, lashing bridges, bow, stern, deckhouse, low angle, LODs
    t2 = []
    ys2 = lay.y(s2)
    t2.append(render(_cam(scene, 'C_person', (-(HB + 7.0), lay.y(s2 + 12.0), Z_MD + 3.5),
                          (-(HB - 1.5), lay.y(s2 + 1.0), Z_MD + 2.2), 35), lod0 + water + [person] + boxes, (q, q)))
    s4 = lay.bay_s(4)[1]
    vis = [o for o in lod0 if o not in open_covers]
    t2.append(render(_cam(scene, 'C_hold', (-30.0, lay.y(s4) - 34.0, 48.0), (0, lay.y(s4) + 2.0, -2.0), 35),
                     vis + boxes, (q, q)))
    s7 = lay.bay_s(7)[0]
    t2.append(render(_cam(scene, 'C_lash', (-(HB + 22.0), lay.y(s7) - 24.0, 24.0), (0, lay.y(s7), 13.0), 35),
                     lod0 + water, (q, q)))
    t2.append(render(_cam(scene, 'C_bow', (-55.0, lay.y(loa) - 55.0, 30.0), (0, lay.y(loa - 22.0), 4.0), 35),
                     lod0 + water, (q, q)))
    t2.append(render(_cam(scene, 'C_stern', (-45.0, lay.y(0) + 60.0, 22.0), (0, lay.y(14.0), 2.0), 35),
                     lod0, (q, q)))
    sd = lay.slot_s(lay.k_d)[1]
    t2.append(render(_cam(scene, 'C_house', (-70.0, lay.y(sd) - 70.0, 50.0), (0, lay.y(sd), 25.0), 35),
                     lod0 + water, (q, q)))
    t2.append(render(_cam(scene, 'C_low', (-60.0, lay.y(loa) - 120.0, 3.0), (0, lay.y(loa * 0.6), 10.0), 35),
                     lod0 + water, (q, q)))
    lcam_loc, lcam_tgt = (-230.0, -300.0, 130.0), (0.0, -15.0, 0.0)
    lod_tiles = [render(_cam(scene, f'C_lod{i}', lcam_loc, lcam_tgt, 35), objs, (q // 2 * 2, q))
                 for i, objs in enumerate((lod1, lod2))]
    t2.append(np.hstack([lt[:, q // 4: q // 4 * 3] for lt in lod_tiles]))
    _assemble([t2[:4], t2[4:]], os.path.join(out_dir, 'contact-sheet-2.jpg'))
    print('[look] sheet 1: side with water, side incl. underwater, reference photo, black-fill silhouette (above '
          'water), front, rear, three-quarter front, three-quarter rear, top')
    print('[look] sheet 2: person + 40 ft containers (bay 3, deck rows 18-19) | holds 4-5 open with cell guides and hold boxes | '
          'lashing bridges | forecastle | stern | deckhouse | low angle | LOD1 | LOD2')


def look(args):
    lay, bays, body, extra_l1, lids, covers = build_ship(args.bays)
    hull = body['Hull']
    lo, hi = L.bounds([hull, body['Underwater']])
    hlo, hhi = L.bounds([hull])
    parts_tris = ', '.join(f'{n} {K.tri_count(o)}' for n, o in body.items())
    lods = build_lods(body, extra_l1, lids, covers)
    levels = [[ls[i] for ls in lods.values()] for i in range(3)]
    socks = sockets(lay)
    sd, sf = lay.slot_s(lay.k_d)[1], lay.slot_s(lay.k_f)[1]
    values = {
        'bays': lay.n, 'loa': float(hi[1] - lo[1]), 'beam': float(hhi[0] - hlo[0]),
        'draught': float(-lo[2]), 'depth': Z_MD + T, 'bay_pitch': BAY_P, 'row_pitch': ROW_P, 'tier_pitch': TIER_P,
        'tank_top': Z_TT, 'coaming_top': Z_CT, 'cover_top': Z_CV, 'hold_rows': max(d['rows'] for d in bays.values()),
        'deck_rows': max(bays[b]['deck_rows'] for b in bays),
        'hold_tiers': max(bays[b]['tiers'] for b in bays),
        'covers_per_bay': max(len(cover_layout(d)[0]) for d in bays.values()),
        'deckhouse_after_bay': lay.deckhouse_after, 'funnel_after_bay': lay.funnel_after,
        'deckhouse_slot': lay.lengths[lay.k_d - 1], 'funnel_slot': lay.lengths[lay.k_f - 1],
        'bridge_from_stern': sd / lay.loa, 'funnel_from_stern': sf / lay.loa, 'bridge_deck': Z_BR,
        'highest_point (above waterline)': float(L.bounds(levels[0])[1][2]),
        'hatch covers': len(covers),
    }
    info = [
        'LOD0 body parts (tris): ' + parts_tris,
        'cell grid per bay (bay: hold rows first-last, hold tiers first-last, deck rows first-last):',
        '  ' + '; '.join(f"{b}: {d['first_row']}-{d['first_row'] + d['rows'] - 1}, "
                         f"{d['first_tier']}-{HOLD_TIERS}, {d['deck_first_row']}-{d['deck_first_row'] + d['deck_rows'] - 1}"
                         for b, d in bays.items()),
        'json: "hold_rows_per_bay": ' + str([d['rows'] for d in bays.values()]),
        'json: "hold_first_row_per_bay": ' + str([d['first_row'] for d in bays.values()]),
        'json: "hold_tiers_per_bay": ' + str([d['tiers'] for d in bays.values()]),
        'json: "deck_rows_per_bay": ' + str([d['deck_rows'] for d in bays.values()]),
        'json: "deck_first_row_per_bay": ' + str([d['deck_first_row'] for d in bays.values()]),
    ]
    if lay.n == int(sv('bays')):                     # the spec's grid formula against the bays as built
        err = max(max(abs(a - c) for a, c in zip(cell_authored(lay, 'hold', b, d['first_row'], 1),
                                                 ((HOLD_ROWS - 1) / 2 * ROW_P - (d['first_row'] - 1) * ROW_P,
                                                  lay.y(d['s'][1]), Z_TT)))
                  for b, d in bays.items())
        info.append(f'cell-grid formula vs built bay centres: max error {err:.4f} m')
    spec = L.load_spec(NAME) if lay.n == int(sv('bays')) else {}
    ok = L.check(NAME, {NAME: [(lv, len(lv)) for lv in levels]}, socks, values, spec=spec or None, info=info)
    root = rig(lods, covers, socks)
    print(f'[container_ship] nodes: {root.name} with {len(root.children)} children; covers e.g. '
          f'{", ".join(sorted(covers)[:3])} ...')
    if not args.no_render:
        look_sheets(lay, bays, lods, covers, args.out, args.quick)
    return ok


# texel weights of the LOD0 parts (the hull's large plain sides get few, the deckhouse and the gear more); the
# proxies (hand-made far levels) get few: they are seen from afar
WEIGHTS = {'Hull': 0.6, 'Underwater': 0.15, 'Decks': 0.6, 'Bulwarks': 0.8, 'Holds': 0.35, 'CellGuides': 0.6,
           'Coamings': 0.8, 'Pedestals': 0.6, 'LashingBridges': 0.9, 'Breakwater': 1.0, 'Deckhouse': 1.6,
           'Funnel': 1.4, 'Mooring': 1.6}
COVER_WEIGHT = 0.7
PROXY_WEIGHT = 0.25
UV_MARGIN = 0.0015                          # island gap in UV units (atlas_unwrap margin_method 'FRACTION')


def bake(args, out_dir, build_dir):
    scene = bpy.context.scene
    lay, bays, body, extra_l1, lids, covers = build_ship(args.bays)
    cover0 = [c['lods'][0] for c in covers.values()]
    lod0 = list(body.values()) + cover0
    # the proxies: the hand-made LOD1 body parts, the LOD2 hold lids, the covers' LOD1 / LOD2
    jobs = [(extra_l1[n], [body[n]], 0.4) for n in extra_l1]
    for c in covers.values():
        jobs += [(c['lods'][1], [c['lods'][0]], 0.15), (c['lods'][2], [c['lods'][0]], 0.25)]
    proxies = [j[0] for j in jobs]
    weights = {body[n].name: w for n, w in WEIGHTS.items()}
    weights.update({o.name: COVER_WEIGHT for o in cover0})
    weights.update({o.name: PROXY_WEIGHT for o in proxies + [lids]})
    # the hand-made LOD1 cell guides and lashing bridges are thin members: their LOD0 weight, or they bake no texel
    weights.update({extra_l1[n].name: WEIGHTS[n] for n in extra_l1})
    weights.update({c['lods'][i].name: COVER_WEIGHT for c in covers.values() for i in (1, 2)})
    everything = lod0 + proxies + [lids]
    K.atlas_unwrap(everything, margin=UV_MARGIN, weights=weights, margin_method='FRACTION')
    scene.world = bpy.data.worlds.new('BakeWorld')
    try:
        scene.world.light_settings.distance = 3.0
    except AttributeError:
        pass
    for o in proxies + [lids]:                       # the proxies must not shade LOD0's occlusion
        o.hide_render = True
    paths = K.bake_texture_set(lod0, out_dir, NAME, args.bake, args.save, margin=max(1, int(UV_MARGIN * args.bake / 2)),
                               atlas=everything)
    for o in proxies + [lids]:
        o.hide_render = False
    kinds = [('albedo', 'rgb'), ('emission', 'rgb'), ('metallic', 'rgba'), ('normal', 'normal'), ('occlusion', 'rgb')]
    grey = {'albedo': (0.30, 0.30, 0.30, 1), 'emission': (0, 0, 0, 1), 'metallic': (0, 0, 0, 0.3),
            'normal': (0.5, 0.5, 1.0, 1), 'occlusion': (0.6, 0.6, 0.6, 1)}
    tmargin = max(1, int(UV_MARGIN * args.save / 2))
    K.transfer_to_proxies(jobs, [(paths[k], kind, grey[k]) for k, kind in kinds], margin=tmargin, extrusion=0.1)
    # the lids look down into the dark holds: what their rays miss is the hold's dark, not grey
    dark = dict(grey, albedo=(0.03, 0.03, 0.03, 1), occlusion=(0.2, 0.2, 0.2, 1))
    K.transfer_to_proxies([(lids, [body['Holds']], 0.05)], [(paths[k], kind, dark[k]) for k, kind in kinds],
                          margin=tmargin, extrusion=0.05, atlas=everything)
    K.assign_single_material(everything, K.make_runtime_material(NAME, paths))
    # LODs: the body's decimated from the baked parts (UVs kept); LOD2 takes the covers' boxes into the body
    l1, l2 = [], []
    for name, ob in body.items():
        r1, r2 = LOD_PLAN[name]
        l1.append(extra_l1[name] if r1 == 'own' else K.make_lod(ob, r1, name + '_LOD1'))
        if r2:
            l2.append(K.make_lod(ob, r2, name + '_LOD2'))
    l2 += [c['lods'][2] for c in covers.values()]
    lods = {'Body': [K.join(list(body.values()), 'Body_LOD0'), K.join(l1, 'Body_LOD1'), K.join(l2, 'Body_LOD2')]}
    for nm, c in covers.items():
        c['lods'] = c['lods'][:2]                   # the LOD2 box is in Body_LOD2 now
        lods[nm] = c['lods']
    K.remove_objects([lids])                       # the covers' boxes close the holds at LOD2: no lids shown
    print(f'[{NAME}] triangles per LOD (renderers):')
    for i in range(3):
        obs = [ls[i] for ls in lods.values() if len(ls) > i]
        print(f'    LOD{i}  {sum(K.tri_count(o) for o in obs):>7}  ({len(obs)})')
    root = rig(lods, covers, sockets(lay))
    K.export_fbx(root, os.path.join(out_dir, NAME + '.fbx'))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build_dir, NAME + '.blend'))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--bays', type=int, default=int(sv('bays')))
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    args = L.parse(L.add_args(ap))
    if args.baked:
        L.baked_main(NAME, args.out, BUILD_DIR, quick=args.quick, distances=(150.0, 500.0))
        return
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    if not args.look:
        if args.bays != int(sv('bays')):
            raise SystemExit('[container_ship] the export is the spec\'s ship: drop --bays')
        out_dir, build_dir = args.out or OUT_DIR, args.out or BUILD_DIR
        os.makedirs(out_dir, exist_ok=True)
        os.makedirs(build_dir, exist_ok=True)
        bake(args, out_dir, build_dir)
        print(f'[container_ship] done in {time.time() - t0:.1f}s')
        return
    ok = look(args)
    print(f'[container_ship] look done in {time.time() - t0:.1f}s')
    if not ok:
        sys.exit(1)


if __name__ == '__main__':
    main()
