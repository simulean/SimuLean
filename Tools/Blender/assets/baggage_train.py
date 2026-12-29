"""
SimuLean kit: airport baggage train -- a seated-driver electric baggage tractor and a covered baggage cart that
fills up, sharing ONE atlas / material (BaggageTrain.mat).  Generic design, no lettering, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/baggage_train.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look | --baked] [--out DIR]

Outputs
    <library>/BaggageTrain/{BaggageTractor,BaggageCart}.fbx + BaggageTrain_*.png
    Tools/Blender/build/BaggageTrain.blend
    --look: previews/{baggage_tractor,baggage_cart}/contact-sheet.jpg and previews/baggage_train/train-sheet.jpg

Frame (kit rules, as the tugger train): authored +X = Unity +X, authored +Y = Unity +Z (FORWARD, the travel
direction), authored +Z = Unity +Y; Unity position of (x, y, z) is (x, z, y).  Pivot = floor centre of the body.
Metres.  Every named node is a bare Transform; meshes hang under it as <Node>_LOD0/1/2 at identity.  Positions below
are Unity's.  Sizes, sockets and budgets: specs/BaggageTractor.json, specs/BaggageCart.json (checked by --look).

Coupling: every hitch is 0.36 m above the floor.  Put a cart so that its Hitch_Front coincides with the Hitch_Rear of
the unit in front.  In a straight train that gives 4.05 from the tractor's centre to the first cart's and 4.30 from
cart to cart: 0.60 between bodies, 16.1 m for a tractor and three carts.  The rear pins lie under the bodies' ends, so
the drawbar is 1.30 m long although only 0.60 m of it shows.  The 0.60 m keeps the corners of 1.70 m wide bodies apart
(0.07 m at the closest) while the train follows a 90 deg bend of 3.45 m radius at the tractor's rear axle; at 0.50 m
they meet, and a 180 deg turn on that radius still makes the last carts touch.

BaggageTractor    3.20 L (bumper to hitch jaw) x 1.40 W x 1.94 H over the beacon (roof 1.86); cab sides and
                  windscreen frame open (no pane: the kit has one opaque material and the driver must be seen).
    Steer_FL / Steer_FR  (-+0.55, 0.27, 0.45): steering yaw about local Y (+-30 deg)
      '- Wheel_FL / Wheel_FR   spin about local X (r 0.27)
    Wheel_RL / Wheel_RR  (-+0.59, 0.35, -1.10): spin about local X (r 0.35)
    DriverSocket  (-0.30, 0.82, 0.28): the seated driver's hips on the left-hand seat, facing +Z; the feet rest on the
                  cab floor (0.40)
    Hitch_Rear    (0, 0.36, -1.55): tow pin centre
    Beacon        (0.42, 1.86, -0.04): amber beacon (emissive) -- toggle / pulse its renderer (LOD0, LOD1)
BaggageCart       body 3.70 L x 1.70 W x 2.05 H, deck 0.60 m, both long sides open (0.60 .. 1.93 m) for loading.
    Drawbar       (0, 0.36, 1.20): the steered front axle on its turntable, with the tow bar; yaw about local Y,
                  +-60 deg clear of the frame
      |- Wheel_FL / Wheel_FR   (-+0.66, 0.21, 1.20): spin about local X (r 0.21)
      '- Hitch_Front           (0, 0.36, 2.50): drawbar eye centre
    Wheel_RL / Wheel_RR  (-+0.66, 0.21, -1.25): spin about local X
    Hitch_Rear    (0, 0.36, -1.80): rear pin centre, under the body's end
    LoadSocket    (0, 0.60, 0): centre of the deck
    Fill_1 / Fill_2 / Fill_3   (0, 0.60, 0): 17 + 17 + 16 bags, a layer each, resting on one another: activate them in
                  that order as the cart fills (none = empty).  Their LODs switch with the cart's.
Far LODs: a cart at LOD1 is the body and the steered Drawbar (wheels merged into them), at LOD2 one mesh; the tractor
keeps its front wheels and its beacon at LOD1 and is one mesh at LOD2.  LOD2 (and the bags' LOD1) are hand-made
proxies whose maps are transferred from LOD0; the other LOD1 meshes are decimated and share LOD0's islands.
"""

import os
import sys
import argparse
import random
import time
from math import pi, cos, sin, radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir    # noqa: E402

import bpy                                  # noqa: E402
from mathutils import Matrix                # noqa: E402
from mathutils.bvhtree import BVHTree       # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import V, Part, NB, rrect, fillet, fillet_closed, finalize_material  # noqa: E402
import warehouse_load_units as LU           # noqa: E402
import tugger_train as TT                   # noqa: E402  (part builder, atlas bake, export)
from suitcases import COLOURS as SUITCASE_COLOURS     # noqa: E402

PREFIX = 'BaggageTrain'
TRACTOR, CART = 'BaggageTractor', 'BaggageCart'
OUT_DIR = library_dir(PREFIX)
BUILD_DIR = os.path.join(KIT, 'build')
SIDES = (1, -1)


def at(name, key):
    """A socket of the spec in the authored frame."""
    x, y, z = L.socket(name, key)
    return V((x, z, y))


HZ = L.value(TRACTOR, 'hitch_height')
RF, RR = L.value(TRACTOR, 'front_wheel_radius'), L.value(TRACTOR, 'rear_wheel_radius')
XF, YF, _ = at(TRACTOR, 'Steer_FR')
YR = YF - L.value(TRACTOR, 'wheelbase')
XR = 0.59
FLOOR = L.value(TRACTOR, 'cab_floor')
SEAT = at(TRACTOR, 'DriverSocket')
CUSHION = SEAT.z - 0.02
THY = at(TRACTOR, 'Hitch_Rear').y

CL, CW = L.value(CART, 'body_length') / 2, L.value(CART, 'body_width') / 2
DECK, OPEN = L.value(CART, 'deck_height'), L.value(CART, 'opening_height')
EAVE = DECK + OPEN                          # underside of the roof
CR = L.value(CART, 'wheel_radius')
CXW = 0.66
CYF = at(CART, 'Hitch_Front').y - L.value(CART, 'drawbar_length')
CYR = CYF - L.value(CART, 'wheelbase')
CHF, CHR = at(CART, 'Hitch_Front').y, at(CART, 'Hitch_Rear').y

MATS = TT.MATS
WEIGHTS = TT.WEIGHTS
bx, mk, tube, proxy = LU.bx, TT.mk, TT.tube, TT.proxy
BAG_COLORS = {f'Bag{n}': c for n, c in SUITCASE_COLOURS.items()}      # the load wears the suitcase kit's colours
UV_GAP = 0.001                              # island gap of the atlas in UV units: 4 px of a 4096 bake, 2 of the 2048 maps
RAY = 0.035                                 # the transfer's rays start this far outside a proxy: beyond grips, ribs, lamp bars
NOT_ON_FAR = 'BT_LampBars'                  # left out of the far maps: a texel there is wider than a bar and cuts the lamp up
STEER = 30                                  # steering range (+-deg), checked clear of the body by --look


# =============================================================================
# materials
# =============================================================================

def cloth(name, color):
    """Coated curtain fabric: matt, a fine weave, slightly darker towards the hem."""
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    col = nb.mixc(nb.mr(nb.noise(2.0, 4), 0.3, 0.7), color, tuple(c * 1.15 for c in color))
    col = nb.mixc(nb.mr(z, 0.95, 0.65, 0.0, 0.5), col, tuple(c * 0.6 for c in color))
    return finalize_material(nb, col, 0.82, 0.0, nb.bump(nb.noise(420, 2), 0.2, 0.0006))


def deck_board(name):
    """Dark film-faced plywood, scuffed along the loading direction (across the cart)."""
    mat = M._new(name)
    nb = NB(mat, period={})
    scuff = nb.mr(nb.noise(1.0, 6, 0.65, aniso=(2.0, 24, 2.0)), 0.52, 0.72, 0.0, 0.7)
    col = nb.mixc(nb.mr(nb.noise(1.5, 4), 0.3, 0.7), (0.040, 0.034, 0.030), (0.055, 0.047, 0.041))
    col = nb.mixc(scuff, col, (0.12, 0.108, 0.095))
    return finalize_material(nb, col, nb.mixf(scuff, 0.45, 0.75), 0.0, nb.bump(nb.noise(300, 2), 0.2, 0.0005))


def build_materials():
    MATS.clear()
    MATS.update({
        'White': M.paint('White', (0.68, 0.69, 0.68), rough=0.34, wear=0.55),
        'Yellow': M.paint('Yellow', (0.80, 0.42, 0.015), rough=0.38, wear=0.8),
        'Hazard': M.paint('Hazard', None, rough=0.4, wear=0.8,
                          color_fn=M.hazard_fn((0.80, 0.42, 0.015), width=0.05, axis=('x', 'z'))),
        'Graphite': M.paint('Graphite', (0.032, 0.034, 0.038), rough=0.5, wear=0.4),
        'CartPaint': M.paint('CartPaint', (0.165, 0.215, 0.262), rough=0.42, wear=0.22),
        'CartRoof': M.paint('CartRoof', (0.38, 0.42, 0.455), rough=0.45, wear=0.25),
        'Curtain': cloth('Curtain', (0.24, 0.225, 0.20)),
        'DeckBoard': deck_board('DeckBoard'),
        'Tread': M.tread_plate('Tread'),
        'Zinc': M.galvanised('Zinc'),
        'DarkSteel': M.dark_steel('DarkSteel'),
        'Tire': M.rubber('Tire', color=(0.022, 0.022, 0.023), rough=0.82),
        'Rim': M.paint('Rim', (0.42, 0.43, 0.43), rough=0.4, wear=0.6, edge=0.004),
        'Rubber': M.rubber('Rubber'),
        'Mat': M.rubber('Mat', ribs=('y', 0.02)),
        'Vinyl': M.vinyl('Vinyl'),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.5),
        'LensW': M.lens('LensW', (1.0, 0.95, 0.85)),
        'LensR': M.lens('LensR', (1.0, 0.04, 0.02), emit=0.6),
        'LensA': M.lens('LensA', (1.0, 0.42, 0.02), emit=0.8),
        'Red': M.paint('Red', (0.55, 0.02, 0.015), rough=0.3, wear=0.2),
        'Tag': M.plastic('Tag', color=(0.80, 0.80, 0.78), rough=0.6, grain=0.02),
        'Card': M.plastic('Card', color=(0.55, 0.55, 0.52), rough=0.6),
        'Proxy': M.plastic('Proxy'),
        **{n: M.plastic(n, color=c, rough=0.6) for n, c in BAG_COLORS.items()},
    })


# =============================================================================
# shared shapes
# =============================================================================

def road_wheel(p, r, w, side, seg, bolts=0):
    """Pneumatic wheel at the origin, axle along X, its dished outer face towards `side` (+-1)."""
    h = w / 2
    pts = [(-h * 0.8, 0.0), (-h * 0.8, r * 0.55), (-h, r * 0.64), (-h, r * 0.90), (-h * 0.68, r), (h * 0.68, r),
           (h, r * 0.90), (h, r * 0.64), (h * 0.80, r * 0.56), (h * 0.35, r * 0.50), (h * 0.35, r * 0.24),
           (h * 0.88, r * 0.19), (h * 0.88, 0.0)]
    mats = ['Rim', 'Tire', 'Tire', 'Tire', 'Tire', 'Tire', 'Tire', 'Tire', 'Rim', 'Rim', 'Rim', 'Rim']
    p.lathe([(side * t, q) for t, q in pts], seg, 'Rim', axis='X', mats=mats, cap0=False, cap1=False)
    for k in range(bolts):
        a = 2 * pi * k / bolts
        c = V((0, r * 0.37 * cos(a), r * 0.37 * sin(a)))
        p.cylinder(c + V((side * h * 0.34, 0, 0)), c + V((side * h * 0.52, 0, 0)), 0.013, 'DarkSteel', n=6)


def far_wheel(p, c, r, w, n=8):
    h = w / 2
    p.lathe([(-h, r * 0.62), (-h, r), (h, r), (h, r * 0.62)], n, 'Rim', center=c, axis='X', mats=['Tire'] * 3, a0=pi / n)


def panel(p, x0, x1, y, z0, z1, mat, y1=None):
    """One loose quad facing along Y, for a proxy's detailed face (`y1`: its Y at the top edge).  The transfer's
    rays follow the vertex normals: on a box they lean at every corner and draw small parts thicker or shifted;
    on a loose quad they stay square to the face."""
    y1 = y if y1 is None else y1
    a, b = (x1, x0) if y > 0 else (x0, x1)
    p.add([V((a, y, z0)), V((b, y, z0)), V((b, y1, z1)), V((a, y1, z1))], [(0, 1, 2, 3)], mat, recalc=False)


def topped_box(p, x0, x1, y0, y1, z0, z1, mat, top):
    """A box whose top face is another material: a proxy's deck without a hidden face under it."""
    for f in p.box_minmax((x0, y0, z0), (x1, y1, z1), mat):
        if min(v.co.z for v in f.verts) > z1 - 1e-4:
            f.material_index = p.mi(top)


def slab(p, quad, t, mat, lift=0.0):
    """A plate of thickness t on a planar quad (corners in order), its back `lift` in front of the quad."""
    q = [V(c) for c in quad]
    n = (q[1] - q[0]).cross(q[3] - q[0]).normalized()
    p.loft([[c + n * lift for c in q], [c + n * (lift + t) for c in q]], mat)


def bar(p, a, b, w, h, mat, side=(1, 0, 0)):
    p.sweep([a, b], rrect(w, h, 0.004, 1), mat, side=side)


def jaw(p, y_pin, y_front, z_top):
    """Tow jaw around the pin at (0, y_pin, HZ), open to the rear and the sides so that the bar can swing."""
    for z0, z1 in ((HZ - 0.045, HZ - 0.027), (HZ + 0.027, HZ + 0.045)):
        p.extrude([(-0.09, y_front), (-0.05, y_pin - 0.05), (0.05, y_pin - 0.05), (0.09, y_front)], 'Z', z0, z1,
                  'DarkSteel')
    bx(p, -0.09, 0.09, y_front - 0.012, y_front + 0.012, HZ - 0.045, z_top, 'DarkSteel')
    with p.no_bevel():
        p.cylinder((0, y_pin, HZ - 0.07), (0, y_pin, HZ + 0.07), 0.013, 'Zinc', n=8)
        p.cylinder((0, y_pin, HZ + 0.07), (0, y_pin, HZ + 0.09), 0.028, 'Yellow', n=10)


class BakeGroup(TT.Item):
    """What one atlas transfer works on: LOD0 parts and the proxies whose maps come from them."""

    def __init__(self, name, parts, proxies, reach):
        self.name, self.parts, self.proxies, self.reach = name, parts, proxies, reach


class Unit:
    """nodes {node or None: [LOD0 parts]}; plan {part: LOD1 decimation ratio, None = dropped}; into {node: the node its
    LOD1 is merged into}; far = the LOD2 proxy of everything but the fills; fills {node: (LOD1, LOD2 proxies)}."""

    def __init__(self, name, nodes, pivots, parents, sockets, plan, into, far, fills=None):
        self.name = name
        self.piece = KM.Piece(name, 'fixed', nodes, levels=3, pivots=pivots, parents=parents, sockets=sockets)
        self.plan, self.into, self.far, self.fills = plan, into, far, fills or {}
        self.sockets = {k: V(v) for k, v in sockets.items()}

    def bake_groups(self):
        shell = [p for n, ps in self.piece.nodes.items() if n not in self.fills for p in ps]
        return [BakeGroup(self.name, shell, [self.far], (0.20,))] + \
            [BakeGroup(f'{self.name}_{n}', self.piece.nodes[n], list(px), (0.05, 0.35)) for n, px in self.fills.items()]

    def build_lods(self):
        pc, stem = self.piece, lambda node: f'{self.name}__{node or self.name}'     # noqa: E731
        near = {}
        for node, parts in pc.nodes.items():
            if node in self.fills:
                continue
            for p in parts:
                ratio = self.plan.get(p.name, 0.4)
                if ratio is not None:
                    near.setdefault(self.into.get(node, node), []).append(K.make_lod(p, ratio, f'{p.name}_L1', sharp=40))
        for node, parts in pc.nodes.items():
            levels = [K.join(parts, f'{stem(node)}_LOD0')]
            if node in self.fills:
                levels += list(self.fills[node])
            else:
                if node in near:
                    levels.append(K.join(near[node], f'{stem(node)}_LOD1'))
                if node is None:
                    levels.append(self.far)
            for i, o in enumerate(levels):
                o.name = o.data.name = f'{stem(node)}_LOD{i}'
                TT.flatten(o)
            pc.meshes[node] = levels

    def level(self, i, fill=0):
        """The meshes shown at LOD i with the first `fill` thirds of the load."""
        on = [f'Fill_{k}' for k in range(1, fill + 1)]
        return [ms[i] for n, ms in self.piece.meshes.items() if len(ms) > i and (n not in self.fills or n in on)]

    def fill_level(self, i):
        return [self.piece.meshes[n][i] for n in self.fills]


# =============================================================================
# tractor
# =============================================================================

NOSE = ((0.24, 1.53), (0.30, 1.575), (0.56, 1.575), (0.98, 1.535), (1.03, 1.50))     # (z, front face y)
SCREEN = ((1.505, 1.035), (1.315, 1.785))                                             # windscreen foot / head (y, z)


def nose_y(z):
    for (z0, y0), (z1, y1) in zip(NOSE, NOSE[1:]):
        if z <= z1:
            return y0 + (y1 - y0) * (z - z0) / (z1 - z0)
    return NOSE[-1][1]


def screen_quad(x0, x1, t0, t1):
    (y0, z0), (y1, z1) = SCREEN
    P = lambda x, t: (x, y0 + (y1 - y0) * t, z0 + (z1 - z0) * t)                      # noqa: E731
    return [P(x1, t0), P(x0, t0), P(x0, t1), P(x1, t1)]


def roof_rings(k=0.0):
    out = []
    for z, sx, sy in ((1.785, 0.975, 0.975), (1.795, 1.0, 1.0), (1.825, 1.0, 1.0), (1.838, 0.965, 0.965),
                      (1.858, 0.45, 0.45)):
        out.append([V((u, v + 0.63, z)) for u, v in rrect(1.40 * sx, 1.60 * sy, 0.05 * sx, 2)])
    return out


def steering_clear(body, wheels):
    """The largest steering yaw (whole degrees, both ways) at which no front wheel meets a body part (the axle, which
    carries the wheels, left out)."""
    bpy.context.view_layer.update()

    def tree(o, M_):
        return BVHTree.FromPolygons([M_ @ v.co for v in o.data.vertices], [tuple(q.vertices) for q in o.data.polygons])
    around = [tree(o, o.matrix_world) for o in body]
    for a in range(0, 61):
        for w in wheels:
            for s in SIDES:
                t = tree(w, w.matrix_world @ Matrix.Rotation(radians(s * a), 4, 'Z'))
                if any(t.overlap(b) for b in around):
                    return a - 1
    return 60


def build_tractor():
    def arch(s, y, r, x0):
        return lambda p: p.cylinder((s * x0, y, r), (s * 0.80, y, r), r + 0.055, 'Cut', n=24)
    front_arch = [arch(s, YF, RF, 0.30) for s in SIDES]
    rear_arch = [arch(s, YR, RR, 0.45) for s in SIDES]

    def nose(p):
        rings = []
        for z, yf in NOSE:
            y0 = 1.42
            rings.append([V((u, v, z)) for u, v in rrect(1.39, yf - y0, 0.07, 3, cy=(yf + y0) / 2,
                                                        radii=(0.07, 0.07, 0.01, 0.01))])
        p.loft(rings, 'White')

    def nose_fittings(p):
        bx(p, -0.57, 0.57, 1.56, 1.60, 0.27, 0.49, 'Rubber')                           # push bumper
        bx(p, -0.60, 0.60, 1.56, 1.583, 0.495, 0.525, 'Yellow')
        for s in SIDES:
            bx(p, s * 0.39, s * 0.58, 1.52, 1.588, 0.56, 0.75, 'Black')                # headlamp housing
            y = nose_y(0.83)
            bx(p, s * 0.42, s * 0.57, y - 0.02, y + 0.018, 0.80, 0.85, 'LensA')
        for z in (0.62, 0.665, 0.71):                                                # heater intake
            bx(p, -0.24, 0.24, nose_y(z) - 0.02, nose_y(z) + 0.008, z - 0.012, z + 0.012, 'Black')
        with p.no_bevel():
            for s in SIDES:
                p.cylinder((s * 0.485, 1.57, 0.655), (s * 0.485, 1.594, 0.655), 0.070, 'LensW', n=16)
            for x in (-0.48, -0.16, 0.16, 0.48):
                p.cylinder((x, 1.595, 0.38), (x, 1.5995, 0.38), 0.016, 'Zinc', n=8)

    def lamp_bars(p):
        for s in SIDES:
            for z in (0.625, 0.685):
                tube(p, (s * 0.39, 1.594, z), (s * 0.58, 1.594, z), 0.005, 'Black', n=5)

    def screen(p):
        for x0, x1, t0, t1 in ((-0.645, 0.645, 0.0, 0.05), (-0.645, 0.645, 0.94, 1.0), (-0.645, -0.605, 0.05, 0.94),
                               (0.605, 0.645, 0.05, 0.94)):
            slab(p, screen_quad(x0, x1, t0, t1), 0.020, 'Black', lift=-0.012)

    def screen_bar(p):
        tube(p, (-0.66, 1.545, 1.045), (0.66, 1.545, 1.045), 0.016, 'Black', n=8)
        for s in SIDES:
            tube(p, (s * 0.62, 1.50, 1.02), (s * 0.62, 1.545, 1.045), 0.012, 'Black', n=6)
        bx(p, -0.18, -0.06, 1.485, 1.535, 1.03, 1.075, 'Black')                         # wiper motor and spindle
        p.cylinder((-0.12, 1.52, 1.06), (-0.12, 1.55, 1.075), 0.012, 'Zinc', n=8)

    def cab(p):
        for s in SIDES:
            p.sweep([(s * 0.665, SCREEN[0][0] - 0.02, 1.00), (s * 0.665, SCREEN[1][0] - 0.02, 1.79)],
                    rrect(0.055, 0.07, 0.012, 1), 'White', side=(1, 0, 0))                # A pillar
            prof = [(-0.13, 0.62), (0.10, 0.62), (0.10, 1.38), (0.125, 1.53), (0.20, 1.66), (0.32, 1.745), (0.46, 1.79),
                    (-0.13, 1.79)]
            p.extrude(prof, 'X', s * 0.635, s * 0.69, 'White')                         # B panel with the roof brace
        bx(p, -0.64, 0.64, -0.13, -0.08, 0.60, 1.18, 'White')                           # rear cab wall
        bx(p, -0.64, 0.64, -0.13, -0.08, 1.72, 1.79, 'White')

    def cab_fittings(p):
        for k in range(9):                                                            # rear guard bars
            x = -0.56 + 0.14 * k
            tube(p, (x, -0.105, 1.17), (x, -0.105, 1.73), 0.007, 'Graphite', n=6)
        tube(p, (-0.635, -0.105, 1.45), (0.635, -0.105, 1.45), 0.007, 'Graphite', n=6)
        for s in SIDES:                                                               # entry handles
            pts = fillet([V((s * 0.685, 0.02, 1.02)), V((s * 0.70, 0.045, 1.02)), V((s * 0.70, 0.045, 1.36)),
                          V((s * 0.685, 0.02, 1.36))], 0.01, 2)
            p.sweep(pts, K.circle(0.010, 6), 'Yellow')

    def roof(p):
        p.loft(roof_rings(), 'White')

    def interior(p):
        bx(p, -0.66, 0.66, 0.74, 1.45, FLOOR - 0.04, FLOOR, 'Mat')
        prof = fillet_closed([(1.44, 0.84), (1.44, 1.03), (1.30, 1.06), (1.17, 1.00), (1.20, 0.86)],
                             [0.01, 0.01, 0.04, 0.04, 0.02], 2)
        p.extrude(prof, 'X', -0.63, 0.63, 'Graphite')                                  # dashboard
        p.box((SEAT.x, 1.205, 1.055), (0.26, 0.10, 0.07), 'Black', rot=Matrix.Rotation(radians(-25), 3, 'X'))
        bx(p, -0.30, 0.30, -0.08, 0.60, 0.34, 0.68, 'Graphite')                         # seat box
        bx(p, -0.60, 0.60, -0.08, 0.60, 0.64, 0.70, 'Graphite')
        for x, y in ((SEAT.x - 0.06, 1.02), (SEAT.x + 0.10, 1.02)):                    # pedals
            p.box((x, y, FLOOR + 0.06), (0.07, 0.10, 0.015), 'Rubber', rot=Matrix.Rotation(radians(40), 3, 'X'))

    def seats(p):
        for x in (SEAT.x, -SEAT.x):
            p.loft([[V((x + u, 0.33 + v, z)) for u, v in rrect(0.46 * k, 0.48 * k, 0.07, 2)] for z, k in
                    ((0.70, 0.94), (0.72, 1.0), (CUSHION - 0.015, 1.0), (CUSHION, 0.90))], 'Vinyl')
            R = Matrix.Rotation(radians(8), 3, 'X')
            p.loft([[V((x, 0.10, CUSHION)) + R @ V((u, d, v + 0.25)) for u, v in rrect(0.44 * k, 0.50 * k, 0.08, 2)]
                    for d, k in ((-0.09, 0.90), (-0.07, 1.0), (-0.01, 1.0), (0.005, 0.88))], 'Vinyl')

    def steering(p):
        c = V((SEAT.x, 0.84, 1.07))
        d = V((0, -0.55, 0.60)).normalized()
        u = V((1, 0, 0))
        w = d.cross(u)
        p.cylinder(V((SEAT.x, 1.22, 0.86)), c - d * 0.02, 0.026, 'Black', n=8)
        p.sweep([c + (u * cos(2 * pi * i / 18) + w * sin(2 * pi * i / 18)) * 0.175 for i in range(18)],
                K.circle(0.014, 6), 'Black', closed=True)
        p.cylinder(c - d * 0.025, c + d * 0.012, 0.042, 'Black', n=10)
        for a in (0, pi, -pi / 2):
            p.cylinder(c, c + (u * cos(a) + w * sin(a)) * 0.172, 0.010, 'Black', n=5)

    def chassis(p):
        bx(p, -0.30, 0.30, -1.44, 1.45, 0.25, 0.37, 'Graphite')
        jaw(p, THY, -1.47, 0.46)

    def axles(p):
        bx(p, -0.46, 0.46, YR - 0.07, YR + 0.07, RR - 0.06, RR + 0.06, 'DarkSteel')      # drive axle
        bx(p, -0.44, 0.44, YF - 0.05, YF + 0.05, RF - 0.03, RF + 0.05, 'DarkSteel')      # steer axle

    def body(p):
        p.extrude(fillet_closed([(-1.45, 0.34), (-0.10, 0.34), (-0.10, 1.02), (-1.45, 1.02)], [0, 0, 0, 0.06], 3),
                  'X', -0.56, 0.56, 'White')                                          # battery compartment

    def pod(s):
        prof = fillet_closed([(-1.47, 0.32), (-1.47, 0.74), (-1.35, 0.84), (-0.84, 0.84), (-0.62, 0.64), (0.79, 0.64),
                              (0.87, 0.40), (0.87, 0.26), (-0.55, 0.26)],
                             [0.01, 0.03, 0.05, 0.05, 0.05, 0.04, 0.02, 0.01, 0.02], 2)
        return lambda p: p.extrude(prof, 'X', min(s * 0.54, s * 0.69), max(s * 0.54, s * 0.69), 'White')

    def sills(p):
        for s in SIDES:
            bx(p, s * 0.50, s * 0.69, 0.86, 1.44, 0.26, FLOOR - 0.005, 'White')          # entry step
            bx(p, s * 0.60, s * 0.70, 0.88, 1.43, FLOOR - 0.03, FLOOR + 0.004, 'Yellow')
            bx(p, s * 0.67, s * 0.70, -0.60, 0.08, 0.585, 0.625, 'Yellow')                # band along the side
            bx(p, s * 0.67, s * 0.694, -0.58, 0.06, 0.31, 0.56, 'Graphite')                # battery-bay grille
            for k in range(5):
                p.box((s * 0.694, -0.26, 0.345 + 0.045 * k), (0.010, 0.56, 0.018), 'Black',
                      rot=Matrix.Rotation(radians(s * 25), 3, 'Y'))

    def deck(p):
        bx(p, -0.53, 0.53, -1.41, -0.15, 1.015, 1.03, 'Tread')
        for s in SIDES:                                                               # compartment lid latches
            bx(p, s * 0.555, s * 0.572, -0.55, -0.45, 0.90, 0.97, 'Black')
            bx(p, s * 0.555, s * 0.572, -1.15, -1.05, 0.90, 0.97, 'Black')
            bx(p, s * 0.555, s * 0.563, -1.40, -0.16, 0.865, 0.873, 'Graphite')           # lid joint

    def rails(p):
        pts = [V((0.50, -0.42, 1.025)), V((0.50, -0.46, 1.17)), V((0.50, -1.38, 1.17)), V((-0.50, -1.38, 1.17)),
               V((-0.50, -0.46, 1.17)), V((-0.50, -0.42, 1.025))]
        p.sweep(fillet(pts, 0.07, 3), K.circle(0.015, 7), 'Zinc')
        for x, y in ((0.50, -0.95), (-0.50, -0.95), (0.22, -1.38), (-0.22, -1.38)):
            tube(p, (x, y, 1.02), (x, y, 1.17), 0.012, 'Zinc', n=6)
        p.lathe([(1.03, 0.0), (1.03, 0.062), (1.34, 0.062), (1.385, 0.03), (1.41, 0.024), (1.41, 0.0)], 12, 'Red',
                center=(0.36, -0.23, 0), axis='Z', mats=['Red', 'Red', 'Red', 'Black', 'Black'])       # extinguisher
        bar(p, (0.36, -0.23, 1.425), (0.36, -0.34, 1.445), 0.02, 0.02, 'Black')

    def rear(p):
        for s in SIDES:
            bx(p, s * 0.13, s * 0.69, -1.505, -1.46, 0.29, 0.43, 'Hazard')
            bx(p, s * 0.565, s * 0.67, -1.485, -1.46, 0.50, 0.71, 'Black')
            bx(p, s * 0.58, s * 0.655, -1.495, -1.48, 0.61, 0.695, 'LensR')
            bx(p, s * 0.58, s * 0.655, -1.495, -1.48, 0.515, 0.595, 'LensA')
        bx(p, -0.36, 0.36, -1.462, -1.445, 0.56, 0.90, 'White')                         # charger hatch
        bx(p, -0.05, 0.05, -1.475, -1.46, 0.83, 0.855, 'Black')

    def beacon(p):
        p.lathe([(1.835, 0.0), (1.835, 0.052), (1.862, 0.050), (1.864, 0.040), (1.918, 0.036), (1.94, 0.018), (1.94, 0.0)],
                12, 'LensA', center=(0.42, -0.04, 0), axis='Z', mats=['Black', 'Black', 'Black', 'LensA', 'LensA', 'LensA'])

    T = 'BT_'
    parts = [mk(T + 'Nose', nose, 0.008, 1, weight=0.8), mk(T + 'NoseFittings', nose_fittings, 0.004, 1, weight=1.0),
             mk(NOT_ON_FAR, lamp_bars, 0.0, weight=1.0),
             mk(T + 'Screen', screen, 0.003, 1, weight=0.6), mk(T + 'ScreenBar', screen_bar, 0.0, weight=0.7),
             mk(T + 'Cab', cab, 0.008, 1, weight=0.7), mk(T + 'CabFittings', cab_fittings, 0.0, weight=0.6),
             mk(T + 'Roof', roof, 0.0, weight=0.6), mk(T + 'Interior', interior, 0.005, 1, weight=0.6),
             mk(T + 'Seats', seats, 0.0, weight=0.7), mk(T + 'Steering', steering, 0.0, weight=0.7),
             mk(T + 'Chassis', chassis, 0.004, 1, weight=0.5), mk(T + 'Axles', axles, 0.004, 1, weight=0.4),
             mk(T + 'Body', body, 0.010, 2, weight=0.7, cutters=rear_arch),
             mk(T + 'PodR', pod(1), 0.008, 2, weight=0.8, cutters=[front_arch[0], rear_arch[0]]),
             mk(T + 'PodL', pod(-1), 0.008, 2, weight=0.8, cutters=[front_arch[1], rear_arch[1]]),
             mk(T + 'Sills', sills, 0.004, 1, weight=0.8), mk(T + 'Deck', deck, 0.003, 1, weight=0.7),
             mk(T + 'Rails', rails, 0.0, weight=0.7), mk(T + 'Rear', rear, 0.004, 1, weight=0.9)]
    plan = {T + 'Nose': 0.5, T + 'NoseFittings': 0.28, T + 'Screen': 0.5, T + 'ScreenBar': 0.4, T + 'Cab': 0.4,
            T + 'CabFittings': 0.45, T + 'Roof': 0.5, T + 'Interior': 0.22, T + 'Seats': 0.3, T + 'Steering': 0.3,
            T + 'Chassis': 0.16, T + 'Axles': 0.27, T + 'Body': 0.35, T + 'PodR': 0.35, T + 'PodL': 0.35, T + 'Sills': 0.18,
            T + 'Deck': 0.12, T + 'Rails': 0.4, T + 'Rear': 0.2}
    nodes = {None: parts, 'Beacon': [mk(T + 'Beacon', beacon, 0.0, weight=0.6)]}
    plan[T + 'Beacon'] = 0.6
    pivots = {'Beacon': (0.42, -0.04, 1.86)}
    for n, x, y, r, w in (('Wheel_FL', -XF, YF, RF, 0.16), ('Wheel_FR', XF, YF, RF, 0.16),
                          ('Wheel_RL', -XR, YR, RR, 0.20), ('Wheel_RR', XR, YR, RR, 0.20)):
        s = 1 if x > 0 else -1
        nodes[n] = [mk(T + n, lambda p, a=(r, w, s): road_wheel(p, *a, seg=24, bolts=5), 0.0, weight=0.7, loc=(x, y, r))]
        pivots[n] = (x, y, r)
        plan[T + n] = 0.36
    sockets = {'Steer_FL': (-XF, YF, RF), 'Steer_FR': (XF, YF, RF), 'DriverSocket': tuple(SEAT),
               'Hitch_Rear': (0, THY, HZ)}

    def far(p):
        rings = [[V((u, v, z)) for u, v in rrect(1.39, yf - 1.42, 0.07, 2, cy=(yf + 1.42) / 2, radii=(0.07, 0.07, 0.01, 0.01))]
                 for z, yf in NOSE]                    # every level of LOD0: a flatter front would send the rays inside
        p.loft(rings, 'White')
        bx(p, -0.57, 0.57, 1.56, 1.60, 0.27, 0.49, 'Rubber')
        bx(p, -0.60, 0.60, 1.56, 1.583, 0.495, 0.525, 'Yellow')
        panel(p, -0.26, 0.26, nose_y(0.60) + 0.009, 0.60, 0.73, 'White', nose_y(0.73) + 0.009)          # intake
        for x in SIDES:
            x0, x1 = min(x * 0.39, x * 0.58), max(x * 0.39, x * 0.58)
            bx(p, x0, x1, 1.56, 1.592, 0.56, 0.75, 'Black')
            panel(p, x0, x1, 1.596, 0.56, 0.75, 'LensW')
        for s in SIDES:
            slab(p, [(s * 0.69, SCREEN[0][0] - 0.05, 1.0), (s * 0.69, SCREEN[0][0] + 0.02, 1.0),
                     (s * 0.69, SCREEN[1][0] + 0.02, 1.79), (s * 0.69, SCREEN[1][0] - 0.05, 1.79)], -s * 0.05, 'White')
            p.extrude([(-0.13, 0.62), (0.10, 0.62), (0.10, 1.40), (0.20, 1.66), (0.46, 1.79), (-0.13, 1.79)], 'X',
                      min(s * 0.635, s * 0.69), max(s * 0.635, s * 0.69), 'White')
            x0, x1 = min(s * 0.54, s * 0.69), max(s * 0.54, s * 0.69)
            p.extrude([(-1.47, 0.46), (-1.47, 0.74), (-1.35, 0.84), (-0.84, 0.84), (-0.62, 0.64), (-0.62, 0.46),
                       (-0.76, 0.56), (-0.90, 0.72), (-1.30, 0.72), (-1.42, 0.56)], 'X', x0, x1, 'White')      # rear arch
            p.extrude([(-0.62, 0.26), (-0.62, 0.64), (0.79, 0.64), (0.87, 0.40), (0.87, 0.26), (0.77, 0.30),
                       (0.68, 0.52), (0.58, 0.58), (0.32, 0.58), (0.22, 0.52), (0.13, 0.30), (0.13, 0.26)], 'X', x0, x1,
                      'White')                                                        # side and front arch
            bx(p, s * 0.68, s * 0.70, -0.58, 0.06, 0.31, 0.56, 'Graphite')
            bx(p, s * 0.68, s * 0.70, -0.60, 0.08, 0.585, 0.625, 'Yellow')
            bx(p, s * 0.50, s * 0.69, 0.86, 1.44, 0.26, FLOOR - 0.03, 'White')
            bx(p, s * 0.58, s * 0.70, 0.86, 1.44, FLOOR - 0.03, FLOOR + 0.004, 'Yellow')
            bx(p, s * 0.13, s * 0.69, -1.505, -1.45, 0.29, 0.43, 'Hazard')
            bx(p, s * 0.58, s * 0.655, -1.495, -1.46, 0.51, 0.695, 'LensR')
        slab(p, screen_quad(-0.645, 0.645, 0.0, 0.05), 0.020, 'Black', lift=-0.010)
        slab(p, screen_quad(-0.645, 0.645, 0.94, 1.0), 0.020, 'Black', lift=-0.010)
        rr = roof_rings()
        p.loft([[q for i, q in enumerate(rr[k]) if i % 3 != 1] for k in (0, 2, 4)], 'White')
        bx(p, -0.64, 0.64, -0.13, -0.08, 0.60, 1.18, 'White')
        topped_box(p, -0.56, 0.56, -1.45, -0.10, 0.34, 1.03, 'White', 'Tread')
        bx(p, -0.60, 0.60, -0.08, 0.60, 0.34, 0.70, 'Graphite')
        bx(p, -0.63, 0.63, 1.20, 1.44, 0.86, 1.04, 'Graphite')
        bx(p, -0.60, 0.60, 0.60, 1.45, FLOOR - 0.10, FLOOR, 'Graphite')
        for x in (SEAT.x, -SEAT.x):
            bx(p, x - 0.23, x + 0.23, 0.09, 0.57, 0.70, CUSHION, 'Vinyl')
            bx(p, x - 0.22, x + 0.22, 0.00, 0.09, CUSHION, CUSHION + 0.50, 'Vinyl')
        for x in SIDES:
            bx(p, x * 0.485, x * 0.515, -1.395, -0.45, 1.155, 1.185, 'Zinc')
        bx(p, -0.485, 0.485, -1.395, -1.365, 1.155, 1.185, 'Zinc')
        bx(p, -0.06, 0.06, THY - 0.05, -1.44, HZ - 0.04, HZ + 0.04, 'DarkSteel')
        p.lathe([(1.835, 0.045), (1.94, 0.030)], 6, 'LensA', center=(0.42, -0.04, 0), axis='Z')
        for x, y, r, w in ((-XF, YF, RF, 0.16), (XF, YF, RF, 0.16), (-XR, YR, RR, 0.20), (XR, YR, RR, 0.20)):
            far_wheel(p, (x, y, r), r, w, 10)
    clear = steering_clear([q for q in parts if q.name != T + 'Axles'], nodes['Wheel_FL'] + nodes['Wheel_FR'])
    unit = Unit(TRACTOR, nodes, pivots, {'Wheel_FL': 'Steer_FL', 'Wheel_FR': 'Steer_FR'}, sockets, plan,
                {'Wheel_RL': None, 'Wheel_RR': None}, proxy(T + 'Far', far, 0.55))
    unit.steer_clear = clear
    return unit


# =============================================================================
# cart
# =============================================================================

def roof_profile(dz=0.0, w=CW - 0.005):
    """Cross-section (x, z) of the cart roof: a gutter edge and a shallow crown."""
    top = [(w, 1.985), (w * 0.93, 2.012), (w * 0.5, 2.034), (0.0, 2.042), (-w * 0.5, 2.034), (-w * 0.93, 2.012),
           (-w, 1.985)]
    return [(-w, EAVE), (w, EAVE)] + [(x, z + dz) for x, z in top]


def bag_layout():
    """[(Fill index, kind, centre x, y, base z, size (x, y, z), yaw, colour)]: 50 bags in three layers of two rows, each
    bag resting on the highest one under it.  Fixed seed: the load is part of the model, not of a run."""
    rnd = random.Random(23)
    share = ['BagGraphite'] * 4 + ['BagNavy'] * 4 + ['BagSage'] * 2 + ['BagSand'] * 2 + ['BagBurgundy'] * 2 + ['BagOchre']
    assert set(share) == set(BAG_COLORS)
    gap, out = 0.012, []
    for layer, counts in enumerate(((9, 8), (8, 9), (8, 8))):
        for row, n in enumerate(counts):
            side, last, y = (-1, 1)[row], None, -1.72
            soft = set(rnd.sample(range(n), 2))                                       # two holdalls a row: 12 in all
            wide = [rnd.uniform(0.36, 0.43) if k in soft else rnd.uniform(0.25, 0.38) for k in range(n)]
            f = (3.44 - gap * (n - 1)) / sum(wide)
            for k in range(n):
                w = wide[k] * f
                h = rnd.uniform(0.29, 0.34) if k in soft else rnd.uniform(0.35, 0.44)
                lx = rnd.uniform(0.54, 0.68) if k in soft else rnd.uniform(0.56, 0.73)
                x = side * (rnd.uniform(0.735, 0.76) - lx / 2)                        # outer ends roughly in line
                yc = y + w / 2
                under = [b for b in out if b[0] < layer and abs(b[2] - x) < (b[5][0] + lx) / 2 - 0.02
                         and abs(b[3] - yc) < (b[5][1] + w) / 2 - 0.02]
                z = max([b[4] + b[5][2] for b in under], default=DECK)
                last = rnd.choice([c for c in share if c != last])                    # no two neighbours alike
                out.append((layer, 'soft' if k in soft else 'case', x, yc, z, (lx, w, h), radians(rnd.uniform(-2.0, 2.0)),
                            last))
                y += w + gap
    return out


HOLDALL = ((-0.34, 0.0), (0.34, 0.0), (0.48, 0.16), (0.50, 0.45), (0.42, 0.76), (0.22, 0.96), (-0.22, 0.96), (-0.42, 0.76),
           (-0.50, 0.45), (-0.48, 0.16))


def bag_shape(p, bag, tagged, near):
    """One bag, its outer end (the grip, the seam, perhaps a white tag) towards the open side it is loaded from.  In its
    own frame the outer end is +u; the turn about the vertical puts it on the bag's side of the cart."""
    _, kind, x, y, z, (lx, w, h), a, col = bag
    n0 = len(p.bm.verts)
    e = lx / 2
    if kind == 'case':
        c = 0.034
        ring = [(-w / 2 + c, 0.0), (w / 2 - c, 0.0), (w / 2, c), (w / 2, h - c), (w / 2 - c, h), (-w / 2 + c, h),
                (-w / 2, h - c), (-w / 2, c)]
        crown = h
    else:
        ring = [(u * w, v * h) for u, v in (HOLDALL if near else [HOLDALL[i] for i in (0, 1, 3, 4, 5, 6, 7, 8)])]
        crown = 0.96 * h
    mid = lambda k: [V((e, v * k, h / 2 + (t - h / 2) * k)) for v, t in ring]                      # noqa: E731
    if near:                                                                     # the outer end is rounded off
        c = 0.026 if kind == 'case' else 0.060
        p.loft([[V((-e, v, t)) for v, t in ring], [V((e - c, v, t)) for v, t in ring],
                mid(1 - 2 * c / h if kind == 'case' else 0.74)], col)
    elif kind == 'case':
        p.box((0, 0, h / 2), (lx, w, h), col)
    else:
        p.loft([[V((s * e, v, t)) for v, t in ring] for s in (-1, 1)], col)

    def plate(v0, v1, t0, t1, out, mat):
        p.add([V((e + out, v0, t0)), V((e + out, v1, t0)), V((e + out, v1, t1)), V((e + out, v0, t1))], [(0, 1, 2, 3)], mat,
              recalc=False)
    M_ = Matrix.Translation((x, y, z)) @ Matrix.Rotation(a + (0.0 if x > 0 else pi), 4, 'Z')
    if not near:                                                                 # the maps carry the rest
        p.bm.verts.ensure_lookup_table()
        p.transform_verts(p.bm.verts[n0:], M_)
        return
    if kind == 'case':                                                           # the closing seam, over the end
        plate(-0.007, 0.007, 0.03, h - 0.03, 0.002, 'Black')
        p.add([V((e - 0.028, -0.007, crown + 0.002)), V((e + 0.002, -0.007, h - 0.03)), V((e + 0.002, 0.007, h - 0.03)),
               V((e - 0.028, 0.007, crown + 0.002))], [(0, 1, 2, 3)], 'Black', recalc=False)
    else:                                                                        # the end pocket's zip
        plate(-0.30 * w, 0.30 * w, 0.70 * h, 0.70 * h + 0.012, 0.002, 'Black')
    hw, out = min(0.065, 0.27 * w), 0.024                                        # the grip
    g0 = h * (0.50 if kind == 'case' else 0.46)
    p.add([V((e + o, v, t)) for t in (g0, g0 + 0.030) for o, v in ((0, -hw), (out, -hw * 0.85), (out, hw * 0.85), (0, hw))],
          [(1, 2, 6, 5), (4, 5, 6, 7), (3, 2, 1, 0)], 'Black', recalc=False)
    if tagged:                                                                   # hangs from the grip
        v = 0.018
        plate(v, v + 0.048, h * 0.48 - 0.135, h * 0.48, 0.026, 'Tag')
    p.bm.verts.ensure_lookup_table()
    p.transform_verts(p.bm.verts[n0:], M_)


def bag_parts():
    """LOD0 parts and LOD1 / LOD2 proxies of the three fills, and the bag count."""
    bags = bag_layout()
    parts, fills = {}, {}
    for k in range(3):
        mine = [b for b in bags if b[0] == k]

        def near(p, mine=mine, k=k):
            for i, b in enumerate(mine):
                bag_shape(p, b, i % 3 == k, True)

        def mid(p, mine=mine, k=k):
            for i, b in enumerate(mine):
                bag_shape(p, b, i % 3 == k, False)

        def far(p, mine=mine):
            rows = [sorted((b for b in mine if (b[2] > 0) == right), key=lambda b: b[3]) for right in (False, True)]
            for r, cuts in zip(rows, (3, 2)):
                for j in range(cuts):
                    g = r[len(r) * j // cuts: len(r) * (j + 1) // cuts]
                    zs = sum(b[4] for b in g) / len(g)
                    zt = sum(b[4] + b[5][2] for b in g) / len(g)
                    bx(p, min(b[2] - b[5][0] / 2 for b in g), max(b[2] + b[5][0] / 2 for b in g),
                       g[0][3] - g[0][5][1] / 2, g[-1][3] + g[-1][5][1] / 2, max(DECK, zs), zt, g[len(g) // 2][7])
        node = f'Fill_{k + 1}'
        parts[node] = [mk(f'BC_{node}', near, 0.0, weight=0.6, sharp=50.0)]
        fills[node] = (proxy(f'BC_{node}_P1', mid, 0.35), proxy(f'BC_{node}_P2', far, 0.25))
    return parts, fills, len(bags)


def build_cart():
    def frame(p):
        for s in SIDES:
            bx(p, s * 0.765, s * 0.835, -1.81, 1.81, 0.46, 0.585, 'CartPaint')           # side rails
            bx(p, -0.765, 0.765, s * 1.74, s * 1.82, 0.46, 0.585, 'CartPaint')
            bx(p, s * 0.80, s * 0.845, -1.74, 1.74, 0.575, DECK, 'Zinc')                  # worn loading sill
            bx(p, s * 0.28, s * 0.34, -1.74, 1.74, 0.49, 0.575, 'Graphite')               # stringers
        for y in (-0.65, 0.10):
            bx(p, -0.765, 0.765, y - 0.03, y + 0.03, 0.47, 0.56, 'Graphite')
        bx(p, -0.26, 0.26, CYF - 0.26, CYF + 0.26, 0.445, 0.49, 'Graphite')              # turntable plate
        for s in SIDES:                                                               # rear axle on its springs
            bx(p, s * 0.42, s * 0.48, CYR - 0.30, CYR + 0.30, 0.285, 0.31, 'DarkSteel')
            for e in SIDES:
                bx(p, s * 0.42, s * 0.48, CYR + e * 0.26, CYR + e * 0.30, 0.30, 0.47, 'DarkSteel')
        bx(p, -0.58, 0.58, CYR - 0.035, CYR + 0.035, CR - 0.03, CR + 0.075, 'DarkSteel')
        jaw(p, CHR, -1.72, 0.47)

    def deck(p):
        bx(p, -0.80, 0.80, -1.79, 1.79, 0.575, DECK, 'DeckBoard')

    def walls(p):
        for s in SIDES:
            bx(p, -0.79, 0.79, s * 1.785, s * 1.805, 0.585, EAVE + 0.01, 'CartPaint')
            for z in (0.80, 1.06, 1.32, 1.58):                                         # pressed ribs
                p.sweep([(-0.77, s * 1.803, z), (0.77, s * 1.803, z)], [(-0.032, -0.004), (0.032, -0.004), (0.016, 0.020),
                                                                       (-0.016, 0.020)], 'CartPaint', side=(0, 0, -s))
            for x in SIDES:
                bx(p, x * 0.785, x * 0.845, s * 1.765, s * 1.825, 0.585, EAVE + 0.02, 'CartPaint')      # corner posts

    def fittings(p):
        for s in SIDES:
            for x in SIDES:
                for z0, z1 in ((0.47, 0.60), (1.90, 2.00)):                            # corner buffers
                    bx(p, x * 0.76, x * CW, s * 1.775, s * CL, z0, z1, 'Rubber')
                bx(p, x * 0.60, x * 0.72, s * 1.80, s * 1.832, 0.655, 0.715, 'LensA' if s > 0 else 'LensR')
            bx(p, 0.28, 0.58, s * 1.80, s * 1.828, 1.12, 1.27, 'Black')                    # blank card holder
            bx(p, 0.295, 0.565, s * 1.82, s * 1.832, 1.135, 1.255, 'Card')
        with p.no_bevel():
            for s in SIDES:
                for x in (-0.45, 0.45):                                               # push handles
                    pts = [V((x - 0.09, s * 1.80, 0.93)), V((x - 0.09, s * 1.838, 0.93)), V((x + 0.09, s * 1.838, 0.93)),
                           V((x + 0.09, s * 1.80, 0.93))]
                    p.sweep(pts, K.circle(0.010, 5), 'Zinc')
                tube(p, (s * 0.80, -1.77, EAVE - 0.025), (s * 0.80, 1.77, EAVE - 0.025), 0.011, 'Zinc', n=5)  # curtain rail

    def roof(p):
        p.extrude(roof_profile(), 'Y', -1.83, 1.83, 'CartRoof')

    def roof_ribs(p):
        for y in (-1.10, -0.37, 0.37, 1.10):
            p.extrude(roof_profile(0.008, CW - 0.004), 'Y', y - 0.03, y + 0.03, 'CartRoof')

    def curtains(p):
        """Four curtains, each drawn to its corner post and strapped: a pleated bunch with a waist."""
        n = 14
        for sx in SIDES:
            for sy in SIDES:
                rings = []
                for z, k, push in ((0.66, 1.0, 0.0), (0.92, 0.86, 0.01), (1.14, 0.52, 0.035), (1.20, 0.52, 0.035),
                                   (1.48, 0.88, 0.01), (EAVE - 0.012, 1.0, 0.0)):
                    rings.append([V((sx * (0.795 + 0.036 * (1.0 if i % 2 else 0.45) * k * cos(2 * pi * i / n)),
                                     sy * (1.76 - 0.115 * k - 0.0 + push * 0.5 + 0.115 * k * sin(2 * pi * i / n)
                                           * (1.0 if i % 2 else 0.86)), z)) for i in range(n)])
                p.loft(rings, 'Curtain')
                bx(p, sx * 0.768, sx * 0.822, sy * 1.635, sy * 1.775, 1.145, 1.19, 'Black')      # strap

    def drawbar(p):
        with p.no_bevel():
            p.cylinder((0, CYF, 0.395), (0, CYF, 0.443), 0.22, 'DarkSteel', n=18)            # turntable ring
        bx(p, -0.58, 0.58, CYF - 0.035, CYF + 0.035, CR - 0.03, CR + 0.035, 'DarkSteel')        # axle
        for s in SIDES:
            bx(p, s * 0.16, s * 0.24, CYF - 0.12, CYF + 0.12, CR + 0.03, 0.40, 'DarkSteel')     # bolsters
            bar(p, (s * 0.20, CYF + 0.08, 0.29), (s * 0.03, 1.80, HZ), 0.045, 0.05, 'Yellow')
        bar(p, (0, 1.76, HZ), (0, CHF - 0.045, HZ), 0.06, 0.05, 'Yellow')
        with p.no_bevel():
            ring = [(-0.02, 0.022), (-0.02, 0.05), (0.02, 0.05), (0.02, 0.022)]
            p.lathe(ring + ring[:1], 14, 'DarkSteel', center=(0, CHF, HZ), axis='Z', cap0=False, cap1=False)
            pts = [V((0, 1.90, HZ + 0.02)), V((0, 1.92, HZ + 0.075)), V((0, 2.06, HZ + 0.075)), V((0, 2.08, HZ + 0.02))]
            p.sweep(pts, K.circle(0.009, 5), 'Yellow')                                      # hand loop

    T = 'BC_'
    nodes = {None: [mk(T + 'Frame', frame, 0.004, 1, weight=0.5), mk(T + 'Deck', deck, 0.0, weight=0.5),
                    mk(T + 'Walls', walls, 0.004, 1, weight=0.6), mk(T + 'Fittings', fittings, 0.006, 1, weight=0.8),
                    mk(T + 'Roof', roof, 0.008, 1, weight=0.5), mk(T + 'RoofRibs', roof_ribs, 0.0, weight=0.4),
                    mk(T + 'Curtains', curtains, 0.0, weight=0.7)],
             'Drawbar': [mk(T + 'Drawbar', drawbar, 0.004, 1, weight=0.7)]}
    pivots = {'Drawbar': (0, CYF, HZ)}
    plan = {T + 'Frame': 0.22, T + 'Deck': 1.0, T + 'Walls': 0.36, T + 'Fittings': 0.36, T + 'Roof': 0.6, T + 'RoofRibs': None,
            T + 'Curtains': 0.42, T + 'Drawbar': 0.35}
    for n, x, y in (('Wheel_FL', -CXW, CYF), ('Wheel_FR', CXW, CYF), ('Wheel_RL', -CXW, CYR), ('Wheel_RR', CXW, CYR)):
        s = 1 if x > 0 else -1
        nodes[n] = [mk(T + n, lambda p, s=s: road_wheel(p, CR, 0.11, s, 16), 0.0, weight=0.6, loc=(x, y, CR))]
        pivots[n] = (x, y, CR)
        plan[T + n] = 0.34
    parts, fills, count = bag_parts()
    nodes.update(parts)
    pivots.update({n: (0, 0, DECK) for n in parts})
    sockets = {'Hitch_Front': (0, CHF, HZ), 'Hitch_Rear': (0, CHR, HZ), 'LoadSocket': (0, 0, DECK)}

    def far(p):
        topped_box(p, -0.845, 0.845, -1.82, 1.82, 0.46, DECK, 'CartPaint', 'DeckBoard')
        p.extrude(roof_profile(0.009), 'Y', -1.84, 1.84, 'CartRoof')                  # the whole crown, over the ribs
        for s in SIDES:
            bx(p, -0.845, 0.845, s * 1.785, s * 1.823, DECK, EAVE, 'CartPaint')
            panel(p, -0.845, 0.845, s * 1.827, DECK, EAVE, 'CartPaint')
            for x in SIDES:
                bx(p, x * 0.765, x * 0.83, s * 1.56, s * 1.785, 0.66, EAVE, 'Curtain')
        bx(p, -0.03, 0.03, CYF, CHF + 0.03, HZ - 0.03, HZ + 0.025, 'Yellow')
        for y in (CYF, CYR):
            bx(p, -0.60, 0.60, y - 0.04, y + 0.04, CR - 0.03, CR + 0.10, 'DarkSteel')
            for s in SIDES:
                far_wheel(p, (s * CXW, y, CR), CR, 0.11, 8)
    u = Unit(CART, nodes, pivots, {'Wheel_FL': 'Drawbar', 'Wheel_FR': 'Drawbar', 'Hitch_Front': 'Drawbar'}, sockets, plan,
             {'Wheel_FL': 'Drawbar', 'Wheel_FR': 'Drawbar', 'Wheel_RL': None, 'Wheel_RR': None},
             proxy(T + 'Far', far, 0.55), fills)
    u.bags = count
    return u


# =============================================================================
# --look: spec check, contact sheets, the coupled train
# =============================================================================

def seated_driver(coll, hips, rot=0.0):
    """Clay figure of a 1.74 m person sitting with the hips at the origin of its frame, facing authored +Y."""
    mat = bpy.data.materials.get('DriverClay') or bpy.data.materials.new('DriverClay')
    K.finalize_material(NB(mat, period={}), (0.55, 0.62, 0.10), 0.6, 0.0)
    p = Part('SeatedDriver')
    p.box((0, -0.02, 0.30), (0.38, 0.22, 0.60), 'DriverClay')
    p.box((0, 0.0, 0.76), (0.17, 0.20, 0.23), 'DriverClay')
    for s in SIDES:
        p.box((s * 0.10, 0.22, 0.05), (0.14, 0.50, 0.14), 'DriverClay')
        p.box((s * 0.10, 0.46, -0.20), (0.11, 0.12, 0.42), 'DriverClay')
        p.box((s * 0.10, 0.52, -0.385), (0.10, 0.26, 0.07), 'DriverClay')
        p.sweep([(s * 0.22, 0.0, 0.52), (s * 0.24, 0.16, 0.26), (s * 0.15, 0.46, 0.30)], rrect(0.08, 0.08, 0.02, 1), 'DriverClay')
    ob = p.build({'DriverClay': mat}, coll=coll)
    K.finish(ob, 0.02, 2, 40, check=False)
    ob.matrix_world = Matrix.Rotation(rot, 4, 'Z') @ Matrix.Translation(hips)
    return ob


def put(objs, M_, coll):
    out = []
    for o in objs:
        c = o.copy()
        coll.objects.link(c)
        c.matrix_world = M_ @ o.matrix_world
        c.hide_render = False
        out.append(c)
    return out


def train(tractor, cart, coll, level, fills, bends=None):
    """The coupled train, tractor at the origin; bends: (drawbar yaw, body yaw) of each cart in radians."""
    out = put(tractor.level(level), Matrix.Identity(4), coll)
    pin = tractor.sockets['Hitch_Rear']
    bodies = []
    for i, f in enumerate(fills):
        bar_yaw, body_yaw = bends[i] if bends else (0.0, 0.0)
        B = Matrix.Rotation(bar_yaw, 4, 'Z')
        R = Matrix.Rotation(body_yaw, 4, 'Z')
        axle = V((0, CYF, 0))
        pivot = V((pin.x, pin.y, 0)) + B @ V((0, CYF - CHF, 0))                       # the turntable, behind the pin
        M_ = Matrix.Translation(pivot) @ R @ Matrix.Translation(-axle)
        D = Matrix.Translation(pivot) @ B @ Matrix.Translation(-axle)
        steer = [cart.piece.meshes[n][level] for n in ('Drawbar', 'Wheel_FL', 'Wheel_FR')
                 if len(cart.piece.meshes[n]) > level]
        out += put([o for o in cart.level(level, f) if o not in steer], M_, coll) + put(steer, D, coll)
        pin = M_ @ cart.sockets['Hitch_Rear']
        bodies.append(M_)
    return out, bodies


def clear_preview():
    for name in ('PreviewProps', 'LookExtras'):
        coll = bpy.data.collections.get(name)
        if coll is not None:
            for o in list(coll.objects):
                bpy.data.objects.remove(o, do_unlink=True)


def extent(objs):
    lo, hi = L.bounds(objs)
    return [float(v) for v in lo], [float(v) for v in hi]


def spec_check(tractor, cart):
    lv = [tractor.level(i) for i in range(3)]
    lo, hi = extent(lv[0])
    rlo, rhi = extent([o for o in lv[0] if 'Beacon' not in o.name])
    s, c = tractor.sockets, cart.sockets
    cart_1 = s['Hitch_Rear'].y - c['Hitch_Front'].y
    ok = L.check(TRACTOR, {TRACTOR: lv}, s, {
        'length': hi[1] - lo[1], 'width': hi[0] - lo[0], 'roof_height': rhi[2],
        'wheelbase': s['Steer_FL'].y - tractor.piece.pivots['Wheel_RL'][1], 'front_wheel_radius': s['Steer_FL'].z,
        'rear_wheel_radius': tractor.piece.pivots['Wheel_RL'][2], 'hitch_height': s['Hitch_Rear'].z,
        'cab_floor': FLOOR, 'cart_1_centre': cart_1})
    print(f'    front wheels clear the body up to +-{tractor.steer_clear} deg, stated range +-{STEER}: '
          f'{"ok" if tractor.steer_clear >= STEER else "MISS"}')
    ok &= tractor.steer_clear >= STEER
    lv = [cart.level(i) for i in range(3)]
    body = [o for o in lv[0] if 'Drawbar' not in o.name and 'Wheel' not in o.name]
    blo, bhi = extent(body)
    pitch = c['Hitch_Front'].y - c['Hitch_Rear'].y
    ok &= L.check(CART, {CART: lv}, c, {
        'body_length': bhi[1] - blo[1], 'body_width': bhi[0] - blo[0], 'deck_height': c['LoadSocket'].z,
        'opening_height': EAVE - c['LoadSocket'].z, 'wheel_radius': cart.piece.pivots['Wheel_FL'][2],
        'wheelbase': cart.piece.pivots['Wheel_FL'][1] - cart.piece.pivots['Wheel_RL'][1],
        'drawbar_length': c['Hitch_Front'].y - cart.piece.pivots['Drawbar'][1], 'pitch': pitch,
        'body_gap': pitch - (bhi[1] - blo[1]), 'train_3_carts': hi[1] - (cart_1 - 2 * pitch + blo[1]), 'bags': cart.bags})
    load = [cart.fill_level(i) for i in range(3)]
    ok &= L.check(CART, {'Fill_1..3': load}, spec={**L.load_spec(CART)['load']}, turn=180)
    top = extent(load[0])[1][2]
    print(f'    load top {top:.3f}, roof underside {EAVE:.3f}: {"clear" if top < EAVE else "THROUGH THE ROOF"}')
    return ok and top < EAVE


def look(args, tractor, cart):
    ok = spec_check(tractor, cart)
    if args.no_render:
        return ok
    bpy.context.scene.view_settings.exposure = 0.6  # the studio's lights are thin for a dark apron vehicle
    R = Matrix.Rotation(pi, 4, 'Z')                 # the contact sheet looks at the front from authored -Y
    every = [m for u in (tractor, cart) for ms in u.piece.meshes.values() for m in ms]
    sub = lambda n: os.path.join(args.out, L.snake(n)) if args.out else ''            # noqa: E731
    for o in every:
        o.matrix_world = R @ o.matrix_world
    bpy.context.view_layer.update()

    lv = [tractor.level(i) for i in range(3)]
    driver = seated_driver(bpy.context.scene.collection, SEAT, pi)
    extras = [
        dict(name='driver seated on DriverSocket', loc=(4.6, -2.2, 1.7), target=(0.2, -0.6, 1.0), lens=45, objs=lv[0] + [driver]),
        dict(name='nose, lamps, bumper', loc=(1.3, -4.2, 1.3), target=(0.1, -1.4, 0.8), lens=42),
        dict(name='cab inside', loc=(2.5, -1.7, 1.75), target=(0.1, -0.55, 0.85), lens=36),
        dict(name='rear, hitch, lamps', loc=(1.5, 4.0, 1.5), target=(0.0, 1.3, 0.65), lens=42),
        dict(name='rear deck and rails', loc=(2.2, 3.0, 2.5), target=(0.0, 0.8, 0.95), lens=38),
        dict(name='side pod and wheels', loc=(3.8, 0.3, 0.8), target=(0.6, 0.3, 0.5), lens=38)]
    L.contact_sheet(TRACTOR, lv[0], sub(TRACTOR), lods=lv[1:], extras=extras, quick=args.quick)
    clear_preview()
    bpy.data.objects.remove(driver, do_unlink=True)

    lv = [cart.level(i) for i in range(3)]
    view = dict(loc=(6.4, -5.2, 2.6), target=(0.0, -0.1, 1.05), lens=40)
    extras = [dict(name=f'filled to {k} of 3', objs=cart.level(0, k), **view) for k in (1, 2, 3)]
    extras += [
        dict(name='curtain, post, load', loc=(2.6, -3.1, 1.9), target=(0.7, -1.4, 1.3), lens=38, objs=cart.level(0, 2)),
        dict(name='drawbar and steered axle', loc=(1.6, -3.9, 0.75), target=(0.1, -1.6, 0.35), lens=36),
        dict(name='rear hitch and lamps', loc=(1.4, 4.2, 0.9), target=(0.1, 1.7, 0.6), lens=40)]
    L.contact_sheet(CART, lv[0], sub(CART), lods=[cart.level(1, 3), cart.level(2, 3)], extras=extras, quick=args.quick)
    clear_preview()

    for o in every:
        o.matrix_world = R @ o.matrix_world
        o.hide_render = True
    bpy.context.view_layer.update()
    train_sheet(args, tractor, cart)
    return ok


def train_sheet(args, tractor, cart):
    """Tractor and three carts filled to 3, 2 and 0 thirds: side, front three-quarter, rear three-quarter in a bend, and
    LOD1 / LOD2 of the same train."""
    scene = bpy.context.scene
    out = L.preview_dir(PREFIX, args.out)
    props = KM.studio(scene, k=4.0, floor=200)
    coll = K.collection('TrainPreview')
    fills = (3, 2, 0)
    straight, _ = train(tractor, cart, coll, 0, fills)
    lo, hi = extent(straight)
    print(f'[baggage_train] coupled train: {hi[1] - lo[1]:.3f} m long, {hi[0] - lo[0]:.3f} wide, {hi[2]:.3f} high')
    deg = [(radians(a), radians(b)) for a, b in ((16, 7), (23, 15), (31, 23))]
    bent, _ = train(tractor, cart, coll, 0, fills, deg)
    lods = [train(tractor, cart, coll, i, fills)[0] for i in (1, 2)]
    driver = seated_driver(coll, SEAT)
    person = KM.scale_figure(coll, (-0.95, 2.25, 0.0), 0.3)
    person.scale = (L.PERSON_H / 1.78,) * 3
    groups = [straight, bent, lods[0], lods[1], [driver], [person]]
    tmp = os.path.join(out, '_tile.png')
    spp = 24 if args.quick else 64
    W = 1024
    c = (0.0, (lo[1] + hi[1]) / 2, 1.0)
    side = KM.camera(scene, 'T_side', (30, c[1] + 0.35, 1.0), (0, c[1] + 0.35, 1.0), ortho=18.0)
    front = KM.camera(scene, 'T_front', (9.8, 8.4, 4.6), (0.0, -4.7, 0.7), 34)
    rear = KM.camera(scene, 'T_rear', (13.5, -15.5, 5.6), (1.2, -6.7, 0.5), 38)
    tiles = []
    for cam, h, show in ((side, 190, [straight, [driver], [person]]), (front, 400, [straight, [driver], [person]]),
                         (rear, 400, [bent, [driver]]), (front, 300, [lods[0]]), (front, 300, [lods[1]])):
        for g in groups:
            for o in g:
                o.hide_render = g not in show
        tiles.append(L._render(scene, cam, tmp, (W, h), spp)[..., :3])
    path = os.path.join(out, 'train-sheet.jpg')
    L.save_sheet(tiles, 1, path)
    print(f'[look] train sheet -> {path}  (top down: side; front three-quarter; rear three-quarter in a bend; LOD1; LOD2)')
    for g in groups:
        for o in g:
            o.hide_render = True
    portraits(scene, tractor, cart, out, coll, driver, spp)
    return props


def portraits(scene, tractor, cart, out, coll, driver, spp):
    """Two larger pictures: the full cart from its loading side and the tractor's front with a driver."""
    full = put(cart.level(0, 3), Matrix.Identity(4), coll)
    lone = put(tractor.level(0), Matrix.Identity(4), coll)
    for name, show, hide, loc, target, lens in (
            ('cart-load', full, lone, (5.6, 1.5, 1.75), (0.0, 0.05, 1.12), 42),
            ('tractor-front', lone + [driver], full, (1.7, 5.6, 1.65), (0.0, 0.2, 0.92), 50)):
        for o in show + hide:
            o.hide_render = o not in show
        driver.hide_render = driver not in show
        KM.render(scene, KM.camera(scene, name, loc, target, lens), os.path.join(out, name + '.png'), (1400, 850), 2 * spp)


# =============================================================================
# main
# =============================================================================

def main():
    global OUT_DIR, BUILD_DIR
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    args = L.parse(L.add_args(ap))
    if args.baked:
        blend = os.path.join(args.out or BUILD_DIR, f'{PREFIX}.blend')
        for name in (TRACTOR, CART):
            L.baked_sheet(name, blend, os.path.join(args.out, L.snake(name)) if args.out else '', piece=name,
                          quick=args.quick)
        return
    if args.out:
        OUT_DIR = BUILD_DIR = args.out
        os.makedirs(args.out, exist_ok=True)
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    build_materials()
    units = [build_tractor(), build_cart()]
    if args.look:
        for u in units:
            u.build_lods()
        bpy.context.view_layer.update()
        ok = look(args, *units)
        print(f'[baggage_train] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    TT.OUT_DIR, TT.PREFIX, TT.SPACING, TT.GAP = OUT_DIR, PREFIX, 6.0, UV_GAP
    # what TT.bake does not pass on: the rays' start, the gap in UV units, and a bleed that stays inside the gap
    transfer, unwrap, bake_set = K.transfer_to_proxies, K.atlas_unwrap, K.bake_texture_set
    K.bake_texture_set = lambda *a, **kw: bake_set(*a, **{**kw, 'margin': max(1, int(UV_GAP * args.bake / 2))})
    K.transfer_to_proxies = lambda jobs, maps, **kw: transfer(
        [(px, [q for q in src if q.name != NOT_ON_FAR], reach) for px, src, reach in jobs], maps, extrusion=RAY, **kw)
    K.atlas_unwrap = lambda objs, **kw: unwrap(objs, margin_method='FRACTION', **kw)
    TT.bake([g for u in units for g in u.bake_groups()], args.bake, args.save, whole_atlas=True)
    for u in units:
        u.build_lods()
    pieces = [u.piece for u in units]
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    TT.export(units)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{PREFIX}.blend'))
    print(f'[baggage_train] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
