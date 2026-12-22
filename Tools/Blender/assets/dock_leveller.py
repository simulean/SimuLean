"""
SimuLean model: hinged-lip dock leveller in its pit, at a loading dock door (the building floor 1.20 m above the yard).
Generic, no brand, logo or trade name.  One piece, one material / atlas.  Its rest pose is the leveller in service at
a docked trailer: the deck raised a little at the front and the lip swung out and resting on the trailer bed, which
stands 0.07 m above the dock floor (trailer Deck 1.27 - dock height 1.20).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/dock_leveller.py -- [--look | --baked] [--quick] [--out DIR]

    --look     no bake / export: the spec check against specs/DockLeveller.json (sizes, sockets, triangles per LOD;
               exit code 1 on a miss) and one contact sheet of the LOD0 source materials in DIR/contact-sheet.jpg
               (default Tools/Blender/previews/dock_leveller, git-ignored), drawn at a dock edge: the leveller raised
               to the dock height over the yard floor, the concrete dock around its pit and the rear of a trailer bed
               under the lip (the reference).  Nothing is written under Assets/.
    --baked    after a bake: the baked textures per LOD at 5 m and 25 m (DIR/baked-sheet.jpg)
    (neither)  the bake + FBX export (station_parts.station_main): Assets/SimuLean.Unity/Art/Models/DockLeveller/
               DockLeveller.fbx and the maps (`--bake 2048 --save 1024`, `--cpu`; `--out DIR` redirects everything).

Frame (station frame, README "The model frame"): flow = out of the building onto the trailer = authored +X = Unity +X,
exported turned 180 deg (an authored point (x, y, z) lands at Unity (x, z, y)).  Origin on the dock floor at the
centre of the deck's rear hinge line (the inner edge of the deck); the pit's rear kerb is 12 mm behind it.  The scene
lays it at yaw 90 so its +X points out of the building (world -Z).  Metres.

Dimensions (specs/DockLeveller.json)
    Deck      2.50 long (along its slope) x 2.00 wide painted chequer plate, 12 mm, on two side channels, four ribs and a
              front header; hinged at the rear on a tube in six pit lugs; raised to 0.09 at its front edge.  Toe guards
              (hazard-striped plates) hang under both sides.
    Lip       0.40 (in plan) hinged on the deck's front edge (five knuckles), 16 mm, tapered to 6 mm at its leading
              edge, which rests on the trailer bed at 0.07 (LipEdge).
    Pit       2.024 x 2.51 opening (12 mm gap at each side of the deck), 0.30 deep: galvanised kerb plates on the three
              edges, a perimeter frame at the bottom, two lift cylinders, two lip keepers on the front wall.
    Bumpers   two laminated rubber dock bumpers on the dock wall's face (x 2.526) either side of the pit, 0.25 wide x
              0.23 high, 0.09 deep (to x 2.616, where a docked trailer's rear stands), 0.05-0.28 below the floor.

Nodes / sockets (Unity axes, after the 180 deg turn; authored in brackets)
    root (DockLeveller)   pivot on the floor at the centre of the rear hinge line: the pit and the bumpers.
    Deck                  (0, 0, 0): the deck, the lip and the toe guards; it hinges about its local Z (Unity) at the
                          rear (authored Y): turning it by -2.06 deg about Unity Z brings the deck flush with the floor
                          (parked, lip still out).
      LipEdge             (2.9, 0.07, 0) [(2.9, 0, 0.07)]: the lip's leading edge on the trailer bed - where a load
                          crosses from the leveller onto the trailer.
LODs: LOD0 <= 1 500 tris, LOD1 <= 600 (decimation, ratio fitted to the budget), LOD2 <= 150 (hand-made proxies of
boxes, baked from LOD0 by simulean_kit.transfer_to_proxies).  Renderers per LOD: the pit (DockLeveller) and the Deck.
"""

import os
import sys
import argparse
from math import asin, cos, sin, degrees

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
import numpy as np                          # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
import station_parts as SP                  # noqa: E402
from simulean_kit import V, Part, NB, finish, finalize_material  # noqa: E402

NAME = 'DockLeveller'

# ---- spec (specs/DockLeveller.json; the trailer's deck height from specs/SemiTrailer_DoorsOpen.json) ----------------
DECK_L, LIP_L, W, DOCK_H = (L.value(NAME, k) for k in ('deck', 'lip', 'width', 'dock_height'))
LIP_EDGE = L.from_unity(L.socket(NAME, 'LipEdge'), SP.STATION_TURN)        # authored (2.9, 0, 0.07)
BED = L.socket('SemiTrailer_DoorsOpen', 'Deck')[1] - DOCK_H                 # trailer bed above the dock floor: 0.07
TRAILER_W = L.load_spec('SemiTrailer_DoorsOpen')['size'][0]                 # width over the open doors (reference)
LIMITS = tuple(L.load_spec(NAME)['budget']['tris'])

PLATE = 0.012                               # deck plate
RISE = 0.09                                 # deck front edge (top) above the dock floor: the lip slopes down onto the bed
A = asin(RISE / DECK_L)                     # deck slope
XF = DECK_L * cos(A)                        # deck front edge (lip hinge line) in plan
LIP_T, TIP_T = 0.016, 0.006                 # lip plate and its tapered leading edge
GAP, KERB_T, KERB_H = 0.012, 0.006, 0.08    # deck side gap, kerb leg thickness and height
PIT_D = 0.30                                # pit depth (the model's lowest point)
PIT_X1 = 2.52                               # pit front wall (inner face), clear of the deck header when it swings
HW = W / 2                                  # deck half width
PW = HW + GAP                               # pit half width (inner)
DOCK_FACE = PIT_X1 + KERB_T                 # the dock wall's face (towards the yard)
BUMP = (0.20, 0.45, -0.28, -0.05, 0.09)     # dock bumpers: y from / to outboard of the pit, z bottom / top, depth

BLUE = (0.012, 0.045, 0.26)
YELLOW = (0.80, 0.52, 0.010)
MATS = {}
WEIGHTS = {NAME: 0.6, 'Deck': 1.0, NAME + '_P2': 0.25, 'Deck_P2': 0.3}
LOD_PLAN = {}
DIMS = {}


# =============================================================================
# materials
# =============================================================================

def painted_tread(name, color):
    """Painted steel chequer plate (the deck and the lip): raised bars, the paint worn off their tops."""
    mat = M._new(name)
    nb = NB(mat)
    x, y, z = nb.xyz(nb.obj)
    k = 2 * 3.14159265 / 0.032
    a = nb.m('SINE', nb.m('MULTIPLY', nb.m('ADD', x, y), k))
    b = nb.m('SINE', nb.m('MULTIPLY', nb.m('SUBTRACT', x, y), k))
    d1 = nb.m('MULTIPLY', nb.mr(a, 0.75, 0.95), nb.mr(nb.m('SINE', nb.m('MULTIPLY', nb.m('SUBTRACT', x, y), k * 0.5)),
                                                      -0.2, 0.2))
    d2 = nb.m('MULTIPLY', nb.mr(b, 0.75, 0.95), nb.mr(nb.m('SINE', nb.m('MULTIPLY', nb.m('ADD', x, y), k * 0.5)),
                                                      0.2, -0.2))
    h = nb.m('MAXIMUM', d1, d2)
    wear = nb.m('MULTIPLY', h, nb.mr(nb.noise(6), 0.35, 0.65))
    col = nb.mixc(nb.mr(nb.noise(1.5, 4, 0.5), 0.3, 0.7), color, tuple(c * 1.2 for c in color))
    col = nb.mixc(wear, col, (0.26, 0.26, 0.25))                              # bare steel on the bar tops
    traffic = nb.mr(nb.noise(0.7, 5, 0.6), 0.45, 0.7, 0.0, 0.45)             # tyre grime along the deck
    col = nb.mixc(traffic, col, (0.035, 0.035, 0.035))
    col = M.grime_into(nb, col, nb.m('MULTIPLY', nb.cavity(0.05), 0.6))
    nrm = nb.bump(h, 1.0, 0.0015)
    return finalize_material(nb, col, nb.mixf(wear, 0.55, 0.3), nb.mixf(wear, 0.0, 0.9), nrm)


def build_materials():
    MATS.clear()
    MATS.update({
        'Tread': painted_tread('Tread', BLUE),
        'Frame': M.paint('Frame', BLUE, rough=0.45, wear=0.5, dirt=0.8),
        'Hazard': M.paint('Hazard', YELLOW, rough=0.45, wear=0.4, dirt=0.7,
                          color_fn=M.hazard_fn(YELLOW, width=0.06, axis=('x', 'z'))),
        'Kerb': M.galvanised('Kerb', rough=0.5),
        'Steel': M.dark_steel('Steel'),
        'Chrome': M.chrome('Chrome'),
        'Rubber': M.rubber('Rubber'),
    })


# =============================================================================
# helpers
# =============================================================================

def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def mk(name, fn, bevel=0.003, seg=1, angle=40.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, seg, angle, 40)
    return ob


def deck_frame():
    """Deck-local (built flat, top at z = 0, rear hinge line on x = 0) -> its rest pose: raised RISE at the front."""
    return Matrix.Rotation(-A, 4, 'Y')


def on_deck(x, z):
    """A deck-local (x, z) point in the rest pose."""
    p = deck_frame() @ V((x, 0.0, z))
    return p.x, p.z


def bbox(ob):
    co = np.array([tuple(ob.matrix_world @ v.co) for v in ob.data.vertices])
    return co.min(axis=0), co.max(axis=0)


# =============================================================================
# the model
# =============================================================================

def build():
    """-> [pit (named NAME), Deck] LOD0 objects (named after their nodes)."""
    build_materials()
    parts = {}

    # --- deck: built flat in its own frame, then turned to the rest pose ---
    def plate(p):
        bx(p, 0.0, DECK_L, -HW, HW, -PLATE, 0.0, 'Tread')
    parts['Plate'] = mk('Plate', plate, 0.004, 1)

    def under(p):
        for s in (1, -1):                                                          # side channels (C, open inwards)
            bx(p, 0.04, DECK_L - 0.012, s * (HW - 0.006), s * HW, -0.15, -PLATE, 'Frame')
            bx(p, 0.04, DECK_L - 0.012, s * (HW - 0.06), s * HW, -0.15, -0.142, 'Frame')
        for y in (-0.55, -0.18, 0.18, 0.55):                                       # ribs
            bx(p, 0.06, DECK_L - 0.012, y - 0.004, y + 0.004, -0.13, -PLATE, 'Frame')
        bx(p, DECK_L - 0.012, DECK_L, -HW, HW, -0.20, -PLATE, 'Frame')            # front header (lip hinge)
        bx(p, 0.0, 0.04, -HW + 0.02, HW - 0.02, -0.07, -PLATE, 'Frame')           # rear angle over the hinge
    parts['Under'] = mk('Under', under, 0.003, 1)

    def rear_hinge(p):
        p.cylinder((0.02, -HW + 0.05, -0.045), (0.02, HW - 0.05, -0.045), 0.02, 'Steel', n=8)
    parts['RearHinge'] = mk('RearHinge', rear_hinge, 0.0, 1)

    def knuckles(p):
        n = 5
        span = (2 * HW - 0.10) / n
        for i in range(n):
            y0 = -HW + 0.05 + i * span + 0.01
            p.cylinder((DECK_L - 0.006, y0, -0.03), (DECK_L - 0.006, y0 + span - 0.02, -0.03), 0.022, 'Frame', n=8)
    parts['Knuckles'] = mk('Knuckles', knuckles, 0.0, 1)
    flat = [parts[n] for n in ('Plate', 'Under', 'RearHinge', 'Knuckles')]
    for o in flat:
        o.data.transform(deck_frame())

    # --- lip (built in place): from the deck's front edge down onto the bed, tapered leading edge ---
    xh, zh = on_deck(DECK_L, 0.0)                                                  # hinge line, top
    slope = (BED - (zh - LIP_T)) / (LIP_EDGE[0] - xh)                              # its underside reaches the bed at the tip
    x_taper = LIP_EDGE[0] - 0.06

    def lip(p):
        prof = [(xh, zh - LIP_T), (LIP_EDGE[0], BED), (LIP_EDGE[0], BED + TIP_T),
                (x_taper, zh + slope * (x_taper - xh)), (xh, zh)]
        p.extrude(prof, 'Y', -(HW - 0.005), HW - 0.005, 'Tread')
    parts['Lip'] = mk('Lip', lip, 0.003, 1)

    # --- toe guards: hazard plates hanging under both deck sides, vertical in the rest pose ---
    def toe(p):
        top = [on_deck(x, -0.15) for x in (0.10, DECK_L - 0.03)]
        prof = [top[0], top[1], (top[1][0], -PIT_D + 0.03), (0.55, -0.06)]
        for s in (1, -1):
            p.extrude(prof, 'Y', s * (HW - 0.010), s * (HW - 0.004), 'Hazard')
    parts['Toe'] = mk('Toe', toe, 0.0, 1)

    # --- pit: kerbs, bottom frame, rear lugs, lift cylinders, lip keepers ---
    def kerbs(p):                                    # the steel edge of the pit: vertical legs, the rest is concrete
        for s in (1, -1):
            bx(p, -0.012, PIT_X1 + KERB_T, s * PW, s * (PW + KERB_T), -KERB_H, 0.0, 'Kerb')  # side kerbs
        bx(p, PIT_X1, PIT_X1 + KERB_T, -PW, PW, -KERB_H, 0.0, 'Kerb')                        # front kerb
        bx(p, -0.012, 0.0, -PW, PW, -KERB_H, 0.0, 'Kerb')                                    # rear kerb
    parts['Kerbs'] = mk('Kerbs', kerbs, 0.0, 1)                   # thin plates meeting at the corners: no bevel

    def frame(p):
        for s in (1, -1):
            bx(p, 0.0, PIT_X1, s * (PW - 0.10), s * PW, -PIT_D, -PIT_D + 0.06, 'Frame')   # side members
        bx(p, 0.0, 0.10, -PW + 0.10, PW - 0.10, -PIT_D, -PIT_D + 0.06, 'Frame')          # rear member
        bx(p, PIT_X1 - 0.10, PIT_X1, -PW + 0.10, PW - 0.10, -PIT_D, -PIT_D + 0.06, 'Frame')  # front member
        bx(p, 0.55, 0.65, -PW + 0.10, PW - 0.10, -PIT_D, -PIT_D + 0.05, 'Frame')         # cylinder cross member
        for y in (-0.75, -0.45, -0.15, 0.15, 0.45, 0.75):                                # rear hinge lugs
            bx(p, 0.0, 0.05, y - 0.008, y + 0.008, -0.075, -0.015, 'Frame')
        for s in (1, -1):                                                                # lip keepers
            bx(p, PIT_X1 - 0.05, PIT_X1, s * 0.62 - 0.03, s * 0.62 + 0.03, -PIT_D + 0.06, -0.22, 'Frame')
    parts['PitFrame'] = mk('PitFrame', frame, 0.0, 1)             # in the pit, below the floor: no bevel

    def cylinders(p):
        for y in (-0.35, 0.35):
            a = V((0.60, y, -PIT_D + 0.07))
            bx_, bz = on_deck(1.55, -0.15)
            b = V((bx_, y, bz - 0.02))
            m = a.lerp(b, 0.55)
            p.cylinder(a, m, 0.04, 'Steel', n=8)                                         # barrel
            p.cylinder(m, b, 0.022, 'Chrome', n=8)                                       # rod
    parts['Cylinders'] = mk('Cylinders', cylinders, 0.0, 1)

    def bumpers(p):                                  # laminated rubber dock bumpers either side of the pit
        y0, y1, z0, z1, d = BUMP
        n, g = 7, 0.006                              # rubber sheets (vertical, stacked along y) and the gaps
        t = (y1 - y0 - 2 * 0.008 - (n - 1) * g) / n
        for s in (1, -1):
            bx(p, DOCK_FACE, DOCK_FACE + 0.01, s * (PW + y0 - 0.02), s * (PW + y1 + 0.02), z0 - 0.02, z1 + 0.02,
               'Steel')                                                                  # wall plate
            for e in (y0, y1 - 0.008):                                                   # end angles
                bx(p, DOCK_FACE + 0.01, DOCK_FACE + d - 0.012, s * (PW + e), s * (PW + e + 0.008), z0 - 0.01,
                   z1 + 0.01, 'Steel')
            for i in range(n):
                a = y0 + 0.008 + i * (t + g)
                bx(p, DOCK_FACE + 0.01, DOCK_FACE + d, s * (PW + a), s * (PW + a + t), z0, z1, 'Rubber')
    parts['Bumpers'] = mk('Bumpers', bumpers, 0.0, 1)

    report_dims(parts, xh, zh)
    print('[leveller] triangles per part: ' + ', '.join(f'{n} {K.tri_count(o)}' for n, o in parts.items()))
    deck = K.join([parts[n] for n in ('Plate', 'Under', 'RearHinge', 'Knuckles', 'Lip', 'Toe')], 'Deck')
    pit = K.join([parts[n] for n in ('Kerbs', 'PitFrame', 'Cylinders', 'Bumpers')], NAME)
    fit_lod1(pit, deck)
    return [pit, deck]


def proxies():
    """LOD2: hand-made boxes (own islands in the atlas).  -> {(node, 2): object}."""
    d = Part('Deck_P2')
    bx(d, 0.0, DECK_L, -HW, HW, -0.15, 0.0, 'Tread')
    d_ob = d.build(MATS)
    d_ob.data.transform(deck_frame())
    xh, zh = on_deck(DECK_L, 0.0)
    lp = Part('Deck_P2_lip')
    lp.extrude([(xh, zh - LIP_T), (LIP_EDGE[0], BED), (LIP_EDGE[0], BED + TIP_T), (xh, zh)], 'Y', -(HW - 0.005),
               HW - 0.005, 'Tread')
    top = [on_deck(x, -0.15) for x in (0.10, DECK_L - 0.03)]
    for s in (1, -1):                                                              # toe guards (one face each)
        lp.add([V((top[0][0], s * (HW - 0.007), top[0][1])), V((top[1][0], s * (HW - 0.007), top[1][1])),
                V((top[1][0], s * (HW - 0.007), -PIT_D + 0.03))], [(0, 1, 2) if s > 0 else (2, 1, 0)], 'Hazard')
    lp_ob = lp.build(MATS)
    deck = K.join([d_ob, lp_ob], 'Deck_P2')
    finish(deck, 0.0, 1, 40, 40)
    k = Part(NAME + '_P2')
    for s in (1, -1):
        bx(k, -0.012, PIT_X1 + KERB_T, s * PW, s * (PW + KERB_T), -KERB_H, 0.0, 'Kerb')
    bx(k, PIT_X1, PIT_X1 + KERB_T, -PW, PW, -KERB_H, 0.0, 'Kerb')
    bx(k, -0.012, 0.0, -PW, PW, -KERB_H, 0.0, 'Kerb')
    bx(k, 0.0, PIT_X1, -PW, PW, -PIT_D, -PIT_D + 0.06, 'Frame')
    y0, y1, z0, z1, d = BUMP
    for s in (1, -1):
        bx(k, DOCK_FACE, DOCK_FACE + d, s * (PW + y0), s * (PW + y1), z0, z1, 'Rubber')
    ko = k.build(MATS)
    finish(ko, 0.0, 1, 40, 40)
    return {(NAME, 2): ko, ('Deck', 2): deck}


def report_dims(parts, xh, zh):
    f = lambda v: round(float(v), 4)                                          # noqa: E731
    plo, phi = bbox(parts['Plate'])
    DIMS['deck'] = f(DECK_L)                                                  # along the slope (built flat, turned)
    DIMS['deck width'] = f(phi[1] - plo[1])
    DIMS['deck front edge (x, z)'] = (f(xh), f(zh))
    DIMS['deck slope (deg)'] = f(degrees(A))
    llo, lhi = bbox(parts['Lip'])
    DIMS['lip in plan'] = f(lhi[0] - xh)
    DIMS['lip leading edge underside z'] = f(llo[2])
    flo, fhi = bbox(parts['PitFrame'])
    DIMS['pit opening (x, y)'] = (f(PIT_X1 - 0.0), f(2 * PW))
    DIMS['pit depth'] = f(-flo[2])


def fit_lod1(pit, deck):
    """One decimation ratio for both nodes so that LOD1 stays inside the budget."""
    total = K.tri_count(pit) + K.tri_count(deck)
    r = min(1.0, LIMITS[1] / total * 0.97)
    for _ in range(12):
        cs = [K.make_lod(o, r, f'tmp_{o.name}') for o in (pit, deck)]
        n = sum(K.tri_count(c) for c in cs)
        K.remove_objects(cs)
        if n <= LIMITS[1]:
            break
        r *= 0.92
    LOD_PLAN[NAME] = (r, 'proxy')
    LOD_PLAN['Deck'] = (r, 'proxy')


NODES = {'Deck': ((0.0, 0.0, 0.0), NAME), 'LipEdge': (LIP_EDGE, 'Deck')}


# =============================================================================
# --look: the check, then the sheet at a dock edge
# =============================================================================

def dock_context(coll):
    """The concrete dock round the pit (top = dock floor, face down to the yard) and the trailer bed under the lip,
    both in the leveller's frame (dock floor z = 0).  -> (objects, reference box for contact_sheet)."""
    conc = M.concrete('DockConcrete', splash=0.4)
    p = Part('DockSlab')
    ext, back = 1.4, 1.2
    for s in (1, -1):
        bx(p, -back, PIT_X1 + KERB_T, s * (PW + KERB_T), s * (PW + ext), -DOCK_H, 0.0, 'C')
    bx(p, -back, -0.012, -PW, PW, -DOCK_H, 0.0, 'C')
    bx(p, -0.012, PIT_X1 + KERB_T, -PW, PW, -DOCK_H, -PIT_D, 'C')
    bx(p, PIT_X1 + KERB_T, PIT_X1 + KERB_T + 0.02, -PW, PW, -DOCK_H, -PIT_D, 'C')
    slab = p.build({'C': conc}, coll=coll)
    rear = DOCK_FACE + BUMP[4]                                                       # trailer against the bumpers
    wood = M.wood('BedWood', color=(0.16, 0.10, 0.05), grain='x')
    t = Part('TrailerRear')                                                          # the last 2.5 m of a trailer bed
    bx(t, rear, rear + 2.5, -1.24, 1.24, BED - 0.035, BED, 'W')
    for s in (1, -1):
        bx(t, rear, rear + 2.5, s * 1.22, s * 1.275, BED - 0.17, BED + 0.01, 'S')     # bottom rails
        bx(t, rear, rear + 0.08, s * 1.16, s * 1.275, BED, BED + 1.6, 'S')            # rear posts (cut)
    bx(t, rear - 0.07, rear - 0.05, -1.0, 1.0, BED - 0.65, BED - 0.19, 'S')           # rear underrun bar
    trailer = t.build({'W': wood, 'S': MATS['Steel']}, coll=coll)
    ref = dict(size=(1.6, 2.48, 0.25), center=(rear + 0.8, 0.0, BED - 0.25), color=(0.10, 0.07, 0.05))
    return [slab, trailer], ref, rear


def look(args):
    t0 = __import__('time').time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    everything = build()
    pmap = proxies()
    lods = SP.build_lods(everything, LOD_PLAN, pmap)
    levels = [[ls[lvl] for ls in lods.values() if len(ls) > lvl] for lvl in range(3)]
    xh = DIMS['deck front edge (x, z)'][0]
    values = {'deck': DIMS['deck'], 'lip': DIMS['lip in plan'], 'width': DIMS['deck width'],
              'dock_height': L.socket('SemiTrailer_DoorsOpen', 'Deck')[1] - BED}
    sockets = {'LipEdge': LIP_EDGE, 'Deck': NODES['Deck'][0]}
    info = [f'{k}: {v}' for k, v in DIMS.items()] + \
        [f'trailer bed {BED:.3f} above the dock floor (SemiTrailer Deck {BED + DOCK_H:.2f} - dock {DOCK_H:.2f}); '
         f'parked: Deck turned {degrees(A):.2f} deg about its hinge']
    ok = L.check(NAME, {NAME: levels}, sockets, values, turn=SP.STATION_TURN, info=info)
    if not args.no_render:
        coll = K.collection('LookDock')
        ctx, ref, _ = dock_context(coll)
        lift = Matrix.Translation((0, 0, DOCK_H))                  # the yard is the studio floor
        for o in [m for lvl in levels for m in lvl] + ctx:
            o.matrix_world = lift @ o.matrix_world
        ref['center'] = (ref['center'][0], ref['center'][1], ref['center'][2] + DOCK_H)
        bpy.context.view_layer.update()
        both = levels[0] + ctx
        h = DOCK_H
        extras = [
            dict(name='at the dock, from the yard', loc=(7.0, -4.6, h + 1.3), target=(2.2, 0.0, h - 0.3), lens=30,
                 objs=both),
            dict(name='from inside: deck, lip', loc=(-3.2, -2.4, h + 1.7), target=(1.6, 0.0, h), lens=32, objs=both),
            dict(name='lip on the trailer bed, from inside it', loc=(4.4, -0.45, h + 0.45), target=(2.6, -0.25, h + 0.04),
                 lens=35,
                 objs=both),
            dict(name='hinge, knuckles, keepers', loc=(3.6, -1.6, h - 0.15), target=(2.45, -0.4, h - 0.12), lens=40),
            dict(name='under the deck (no dock)', loc=(1.4, -2.6, h - 0.05), target=(1.3, -0.4, h - 0.12), lens=32),
        ]
        L.contact_sheet(NAME, levels[0], args.out, turn=SP.STATION_TURN, reference=ref, lods=levels[1:],
                        extras=extras, quick=args.quick)
    print(f'[{NAME}] look done in {__import__("time").time() - t0:.1f}s')
    return ok


def preview(lods):
    return dict(values={'deck': DIMS['deck'], 'lip': DIMS['lip in plan'], 'width': DIMS['deck width']},
                nodes=('LipEdge',), info=[f'{k}: {v}' for k, v in DIMS.items()])


if __name__ == '__main__':
    if '--look' in sys.argv:
        args = L.parse(L.add_args(argparse.ArgumentParser()))
        if not look(args):
            sys.exit(1)
    else:
        SP.station_main(NAME, build, LOD_PLAN, NODES, WEIGHTS, turn=SP.STATION_TURN, proxies=proxies,
                        proxy_reach={NAME: 0.05, 'Deck': 0.17}, preview=preview)
