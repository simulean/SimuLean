"""
SimuLean model: floor charger for low shelf-lifting robots (the AGV, 1.05 x 0.80 x 0.36 m).  Generic, no brand,
logo or trade name.  The robot docks nose-first: it drives up to the charger until its nose contact meets the
sprung contact shoe.  One piece, one material / atlas.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/robot_charger.py -- [--look | --baked] [--quick] [--out DIR]

    --look     no bake / export: the spec check against specs/RobotCharger.json (sizes, sockets, triangles per
               LOD; exit code 1 on a miss) and one contact sheet of the LOD0 source materials with the docked
               robot and a person (simulean_look) in DIR/contact-sheet.jpg.  DIR defaults to
               Tools/Blender/previews/robot_charger (git-ignored).  Nothing is written under Assets/.
    --baked    after a bake: the baked textures per LOD at 5 m and 25 m (DIR/baked-sheet.jpg)
    --quick    fewer samples (iteration); with the bake: 1024 px
    (neither)  the bake + FBX export (station_parts.station_main): Assets/SimuLean.Unity/Art/Models/RobotCharger/
               RobotCharger.fbx and the maps (`--bake 2048 --save 1024`, `--cpu`; `--out DIR` redirects everything,
               e.g. a test bake).

Frame (station frame, README "The model frame"): authored front on -Y, exported turned 180 deg about the vertical
so the front is Unity -Z; an authored point (x, y, z) lands at Unity (x, z, y).  Metres.  Pivot = floor centre of
the cabinet.

Dimensions (the spec; LOD0 parts)
    Cabinet        0.45 W (X) x 0.30 D (Y) x 0.60 H (Z), rounded edges, on a base plate 0.60 x 0.50 x 0.008 with
                   four anchor bolts (washer + hex head).  The cabinet stands on the plate (z 0.008 .. 0.608).
    Front (-Y)     sprung contact shoe: mount plate, two guide rods with coil springs, black housing and two copper
                   rails; its front-most point is 0.08 m from the cabinet face, its centre 0.15 m high.  Louvres
                   with depth (slats in a pocket over a black backing), a blue panel with a reset button, a status
                   lamp bar near the top (own node and renderer `Lamp`, emissive white so a view can tint it), a
                   hazard-striped kerb along the lower edge.
    Back (+Y)      service door with two quarter-turn latches, exhaust louvres, a cable gland plate, and a conduit
                   (clamped to the wall, base flange with gussets, a coupling) rising to 1.20 m into a small
                   junction box (lid screws, outlet gland).
    Bollards       two yellow bollards 0.40 m high, dia 0.09 m, with a black band and a bolted flange, at x = +-0.52,
                   0.10 m in front of the cabinet face (y = -0.25).

Nodes / sockets (Unity axes, after the 180 deg turn; authored in brackets)
    root (RobotCharger)   pivot at the floor centre of the cabinet.
    Lamp                  the status lamp bar (pivot at its front-face centre, Unity (0, 0.572, -0.15)): tint its
                          renderer (MaterialPropertyBlock).
    DockSocket            (0, 0, -0.76) Unity = where the robot's centre stops, nose towards the charger (its
                          half length 0.525 m puts the nose at the shoe tip; authored (0, -0.76, 0)).
LODs: LOD0 <= 2 000 tris, LOD1 <= 700 (decimation, ratio fitted to the budget), LOD2 <= 150 (hand-made proxy of
boxes and prisms, baked from LOD0 by simulean_kit.transfer_to_proxies: the many separate small bodies of LOD0
cannot be decimated below ~400 triangles).  Renderers per LOD: the body (cabinet, plate, shoe, conduit, bollards)
and the `Lamp`.
"""

import os
import sys
from math import pi, radians, cos, sin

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
from simulean_kit import V, Part, NB, rrect, circle, finish, finalize_material  # noqa: E402

NAME = 'RobotCharger'

# ---- spec (specs/RobotCharger.json; the robot's size from specs/AGV.json) -----------------------------------------
CW, CD, CH = (L.value(NAME, k) for k in ('cabinet_width', 'cabinet_depth', 'cabinet_height'))   # cabinet
PW, PD, PT = 0.60, 0.50, 0.008              # base plate
Z0 = PT                                     # cabinet bottom (on the plate)
Z1 = PT + CH
FY = -CD / 2                                # front face of the cabinet (authored -Y)
BY = CD / 2                                 # back face
SHOE_PROTRUSION, SHOE_Z = L.value(NAME, 'shoe_protrusion'), L.value(NAME, 'shoe_centre_height')
BOLLARD_H, BOLLARD_X = L.value(NAME, 'bollard_height'), L.value(NAME, 'bollard_x')
BOLLARD_D, BOLLARD_AHEAD, BOLLARD_FLANGE = 0.09, 0.10, 0.07
CONDUIT_TOP = L.value(NAME, 'conduit_top')
DOCK = L.from_unity(L.socket(NAME, 'DockSocket'), SP.STATION_TURN)   # authored (0, -0.76, 0): nose at the shoe tip
ROBOT = (L.value('AGV', 'length'), L.value('AGV', 'width'), L.value('AGV', 'turntable_top'))   # L, W, H of the AGV
LAMP_Z = L.socket(NAME, 'Lamp')[1]
CX = 0.18                                   # conduit x (rear corner, clear of the door)
CY = BY + 0.04                              # conduit y (axis)
LIMITS = tuple(L.load_spec(NAME)['budget']['tris'])   # triangles per LOD

YELLOW = (0.80, 0.52, 0.010)
MATS = {}
WEIGHTS = {NAME: 1.0, 'Lamp': 0.35, NAME + '_P2': 0.25, 'Lamp_P2': 0.2}
LOD_PLAN = {}                               # object name -> (ratio LOD1, ratio LOD2); filled by build()
DIMS = {}                                   # printed measurements


# =============================================================================
# materials
# =============================================================================

def copper(name):
    """Bare copper contact rails: brushed, a little cavity grime."""
    mat = M._new(name)
    nb = NB(mat)
    streak = nb.noise(1.0, 6, 0.6, vec=nb.scaled(90, 2, 2))
    col = nb.mixc(nb.m('MULTIPLY', streak, 0.4), (0.74, 0.29, 0.15), (0.55, 0.21, 0.10))
    col = M.grime_into(nb, col, nb.m('MULTIPLY', nb.cavity(0.05), 0.5))
    r = nb.mr(streak, 0.3, 0.7, 0.20, 0.36)
    return finalize_material(nb, col, r, 1.0)


def build_materials():
    MATS.clear()
    MATS.update({
        'Cabinet': M.paint('Cabinet', (0.40, 0.43, 0.445), rough=0.42, wear=0.15, dirt=0.6),
        'Panel': M.paint('Panel', (0.012, 0.10, 0.42), rough=0.38, wear=0.2, dirt=0.5),
        'Yellow': M.paint('Yellow', YELLOW, rough=0.40, wear=0.6, dirt=0.8),
        'Hazard': M.paint('Hazard', YELLOW, rough=0.42, wear=0.5, dirt=0.8,
                          color_fn=M.hazard_fn(YELLOW, width=0.02, axis=('x', 'z'))),
        'Copper': copper('Copper'),
        'Black': M.plastic('Black', color=(0.016, 0.016, 0.018), rough=0.45),
        'Vent': M.plastic('Vent', color=(0.006, 0.006, 0.007), rough=0.8),
        'Steel': M.galvanised('Steel'),
        'Plate': M.galvanised('Plate', rough=0.55),
        'Lamp': M.lens('Lamp', (0.05, 1.0, 0.25)),
    })
    for nd in MATS['Lamp'].node_tree.nodes:                                  # strong enough to read as a light
        if nd.type == 'BSDF_PRINCIPLED':
            nd.inputs['Emission Strength'].default_value = 8.0


# =============================================================================
# part helpers
# =============================================================================

def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def mk(name, fn, bevel=0.003, seg=1, cutters=None, angle=40.0):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    if cutters:
        cs = []
        for i, c in enumerate(cutters):
            cp = Part(f'{name}_cut{i}')
            c(cp)
            cs.append(cp.build({'Black': MATS['Black']}))
        K.boolean(ob, cs)
    finish(ob, bevel, seg, angle, 40)
    return ob


def bbox(ob):
    co = np.array([tuple(v.co) for v in ob.data.vertices])
    return co.min(axis=0), co.max(axis=0)


def hexbolt(p, x, y, z, r=0.007, h=0.008, mat='Steel', n=6):
    p.cylinder((x, y, z), (x, y, z + h), r, mat, n=n)


def helix(p, cx, cz, y0, y1, radius, wire, turns, per, mat):
    """Coil spring along Y."""
    n = int(turns * per) + 1
    path = []
    for i in range(n):
        t = 2 * pi * i / per
        path.append(V((cx + radius * cos(t), y0 + (y1 - y0) * i / (n - 1), cz + radius * sin(t))))
    p.sweep(path, circle(wire, 3), mat)


def louvres(p, x_half, y_face, z_lo, z_hi, n, angle_deg, outward, chord=0.026):
    """Slats across a pocket in the wall at y_face.  `outward` = -1 (front) or +1 (back): the outer edge of a slat
    is the lower one (it sheds water and hides the inside)."""
    pitch = (z_hi - z_lo) / n
    R = Matrix.Rotation(radians(angle_deg) * (1 if outward < 0 else -1), 3, 'X')
    for i in range(n):
        p.box((0, y_face - outward * 0.0125, z_lo + pitch * (i + 0.5)), (2 * x_half, chord, 0.0035), 'Cabinet', rot=R)


# =============================================================================
# the model
# =============================================================================

def build():
    """-> [body, Lamp] LOD0 objects (named after their nodes)."""
    build_materials()
    parts = {}

    # --- base plate and anchor bolts ---
    parts['Plate'] = mk('Plate', lambda p: p.extrude(rrect(PW, PD, 0.02, 2), 'Z', 0.0, PT, 'Plate'), 0.0, 1)

    def anchors(p):
        for sx in (1, -1):
            for sy in (1, -1):
                x, y = sx * (PW / 2 - 0.035), sy * (PD / 2 - 0.035)
                p.cylinder((x, y, PT), (x, y, PT + 0.0155), 0.0135, 'Steel', n=6)   # flanged hex head
    parts['Anchors'] = mk('Anchors', anchors, 0.0, 1)

    # --- cabinet: rounded shell with the louvre / lamp / exhaust pockets cut in ---
    def cabinet(p):
        p.extrude(rrect(CW, CD, 0.03, 2), 'Z', Z0, Z1, 'Cabinet')

    def pockets_front(p):
        bx(p, -0.13, 0.13, FY - 0.02, FY + 0.022, 0.25, 0.40, 'Black')                 # louvre pocket
        p.extrude(rrect(0.21, 0.030, 0.0125, 2, 0.0, LAMP_Z), 'Y', FY - 0.02, FY + 0.012, 'Black')   # lamp pocket

    def pockets_back(p):
        bx(p, -0.17, 0.17, BY - 0.016, BY + 0.02, 0.525, 0.59, 'Black')                # exhaust pocket
    def pockets_side(p):
        for sx in (1, -1):
            bx(p, sx * (CW / 2 - 0.016), sx * (CW / 2 + 0.02), -0.10, 0.10, 0.20, 0.30, 'Black')   # side louvre pocket
    parts['Cabinet'] = mk('Cabinet', cabinet, 0.005, 1, cutters=[pockets_front, pockets_back, pockets_side])

    # --- front: louvre slats and backing, blue panel, lamp, hazard kerb ---
    parts['LouvreF'] = mk('LouvreF', lambda p: louvres(p, 0.125, FY, 0.262, 0.388, 5, 35, -1), 0.0, 1)
    def louvre_side(p):
        for sx in (1, -1):
            R = Matrix.Rotation(radians(35) * sx, 3, 'Y')
            for i in range(2):
                p.box((sx * (CW / 2 - 0.0125), 0.0, 0.225 + 0.05 * i), (0.024, 0.19, 0.0035), 'Cabinet', rot=R)
    parts['LouvreS'] = mk('LouvreS', louvre_side, 0.0, 1)
    parts['LouvreB'] = mk('LouvreB', lambda p: louvres(p, 0.165, BY, 0.535, 0.58, 3, 35, +1, chord=0.022), 0.0, 1)

    def vent(p):
        bx(p, -0.128, 0.128, FY + 0.0205, FY + 0.0222, 0.252, 0.398, 'Vent')
        bx(p, -0.168, 0.168, BY - 0.0162, BY - 0.0145, 0.527, 0.588, 'Vent')
        for sx in (1, -1):
            bx(p, sx * (CW / 2 - 0.0162), sx * (CW / 2 - 0.0145), -0.098, 0.098, 0.202, 0.298, 'Vent')
    parts['Vent'] = mk('Vent', vent, 0.0, 1)

    parts['Panel'] = mk('Panel', lambda p: p.extrude(rrect(0.34, 0.10, 0.012, 2, 0.0, 0.48), 'Y', FY - 0.003, FY + 0.003,
                                                   'Panel'), 0.0, 1)
    parts['Kerb'] = mk('Kerb', lambda p: bx(p, -0.215, 0.215, FY - 0.022, FY + 0.01, Z0, 0.062, 'Hazard'), 0.007, 1)
    parts['Lamp'] = mk('Lamp', lambda p: p.extrude(rrect(0.184, 0.0165, 0.0075, 2, 0.0, LAMP_Z), 'Y', FY + 0.005,
                                                 FY + 0.0105, 'Lamp'), 0.0, 1)

    # --- the sprung contact shoe: mount plate, housing, guide rods, coil springs, two copper rails ---
    mount_y1 = FY - 0.008
    house_y0 = FY - (SHOE_PROTRUSION - 0.008)
    house_y1 = house_y0 + 0.032

    def shoe(p):
        bx(p, -0.10, 0.10, mount_y1, FY + 0.002, 0.08, 0.22, 'Black')                      # mount plate
        bx(p, -0.045, 0.045, house_y1, mount_y1, 0.11, 0.19, 'Black')                      # narrow neck
    parts['Shoe'] = mk('Shoe', shoe, 0.004, 1)
    # head with 45 degree lead-in chamfers all round its front face (the robot's nose guides onto it)
    parts['ShoeHead'] = mk('ShoeHead', lambda p: bx(p, -0.11, 0.11, house_y0, house_y1, 0.09, 0.21, 'Black'), 0.012, 1)

    def springs(p):
        for sx in (1, -1):
            helix(p, sx * 0.07, SHOE_Z, mount_y1, house_y1, 0.013, 0.0019, 2.0, 3, 'Steel')
    parts['Springs'] = mk('Springs', springs, 0.0, 1)

    def rails(p):
        for zc in (SHOE_Z - 0.03, SHOE_Z + 0.03):
            p.extrude(rrect(0.17, 0.022, 0.005, 2, 0.0, zc), 'Y', house_y0 - 0.008, house_y0 + 0.004, 'Copper')
    parts['Rails'] = mk('Rails', rails, 0.0, 1)

    # --- back: service door, the conduit and its junction box ---
    parts['Door'] = mk('Door', lambda p: bx(p, -0.19, 0.05, BY - 0.001, BY + 0.0045, 0.06, 0.50, 'Cabinet'), 0.0, 1)

    def conduit(p):
        prof = [(PT + 0.0065, 0.021), (0.60, 0.021), (0.60, 0.026), (0.625, 0.026), (0.625, 0.021), (1.10, 0.021)]
        p.lathe(prof, 8, 'Steel', center=(CX, CY, 0.0), axis='Z')
        bx(p, CX - 0.04, CX + 0.04, CY - 0.045, CY + 0.045, PT, PT + 0.0065, 'Steel')     # base flange
        for sx in (1, -1):                                                                 # gussets
            p.extrude([(CY + 0.02, PT + 0.0065), (CY + 0.055, PT + 0.0065), (CY + 0.02, 0.08)], 'X',
                      CX + sx * 0.0235 - 0.003, CX + sx * 0.0235 + 0.003, 'Steel')
    parts['Conduit'] = mk('Conduit', conduit, 0.0, 1)

    zj = CONDUIT_TOP - 0.05
    parts['Junction'] = mk('Junction', lambda p: bx(p, CX - 0.06, CX + 0.06, CY - 0.0375, CY + 0.0375, zj - 0.05,
                                                  zj + 0.05, 'Cabinet'), 0.004, 1)

    # --- small hardware (no bevel): button, latches, guide rods, gland plate + stub, clamps, lid + screws ---
    def fittings(p):
        p.cylinder((0.11, FY - 0.003, 0.48), (0.11, FY - 0.011, 0.48), 0.014, 'Black', n=8)    # reset button
        for sx in (1, -1):                                                                  # guide rods
            p.cylinder((sx * 0.07, mount_y1 + 0.001, SHOE_Z), (sx * 0.07, house_y1 - 0.004, SHOE_Z), 0.0055, 'Steel', n=4)
        for zc in (0.455, 0.105):                                                           # quarter-turn latches
            p.cylinder((-0.15, BY + 0.0045, zc), (-0.15, BY + 0.0085, zc), 0.013, 'Black', n=6)
            bx(p, -0.168, -0.132, BY + 0.0085, BY + 0.0125, zc - 0.004, zc + 0.004, 'Black')
        bx(p, CX - 0.03, CX + 0.03, BY - 0.001, BY + 0.003, 0.24, 0.36, 'Steel')            # gland plate
        p.cylinder((CX, CY, 0.30), (CX, BY + 0.003, 0.30), 0.011, 'Steel', n=6)             # conduit stub
        p.cylinder((CX, BY + 0.003, 0.30), (CX, BY + 0.014, 0.30), 0.0165, 'Steel', n=6)    # gland nut
        for zc in (0.14, 0.50):                                                             # pipe clamps
            bx(p, CX - 0.016, CX + 0.016, BY - 0.001, CY, zc - 0.007, zc + 0.007, 'Steel')
        bx(p, -CW / 2 - 0.0025, -CW / 2, -0.035, 0.035, 0.43, 0.475, 'Steel')              # side data plate
        for z0_, z1_ in ((LAMP_Z + 0.0095, LAMP_Z + 0.0135), (LAMP_Z - 0.0135, LAMP_Z - 0.0095)):   # lamp bezel
            bx(p, -0.103, 0.103, FY - 0.0005, FY + 0.0115, z0_, z1_, 'Black')
        for sx in (1, -1):
            bx(p, sx * 0.095, sx * 0.103, FY - 0.0005, FY + 0.0115, LAMP_Z - 0.0135, LAMP_Z + 0.0135, 'Black')
        bx(p, -0.193, 0.053, BY - 0.001, BY + 0.0015, 0.057, 0.503, 'Vent')                  # 3 mm door gap
        p.cylinder((CX, CY + 0.0405, zj), (CX, CY + 0.0465, zj), 0.02, 'Black', n=8)        # isolator handle: base
        bx(p, CX - 0.026, CX + 0.026, CY + 0.0465, CY + 0.0585, zj - 0.007, zj + 0.007, 'Yellow')   # lever
        bx(p, CX - 0.052, CX + 0.052, CY + 0.0375, CY + 0.0405, zj - 0.045, zj + 0.045, 'Cabinet')   # junction lid
        for sx in (1, -1):                                                                  # lid screws (top pair)
            hexbolt(p, CX + sx * 0.043, CY + 0.0405, zj + 0.038, 0.0042, 0.004, n=4)
        p.cylinder((CX + 0.06, CY, zj), (CX + 0.075, CY, zj), 0.012, 'Steel', n=6)         # outlet gland
        p.cylinder((CX + 0.075, CY, zj), (CX + 0.0875, CY, zj), 0.0145, 'Steel', n=6)
    parts['Fittings'] = mk('Fittings', fittings, 0.0, 1)

    # --- bollards ---
    yb = FY - BOLLARD_AHEAD

    def bollards(p):
        r = BOLLARD_D / 2
        prof = [(0.0, BOLLARD_FLANGE), (0.007, BOLLARD_FLANGE), (0.007, r), (0.285, r), (0.335, r), (0.385, r),
                (0.395, 0.03), (BOLLARD_H, 0.0)]
        mats = ['Yellow', 'Yellow', 'Yellow', 'Black', 'Yellow', 'Yellow', 'Yellow']
        for sx in (1, -1):
            p.lathe(prof, 8, 'Yellow', center=(sx * BOLLARD_X, yb, 0.0), axis='Z', mats=mats)
    parts['Bollards'] = mk('Bollards', bollards, 0.0, 1)

    # ---- measurements (before the parts are merged) ----
    report_dims(parts)
    print('[charger] triangles per part: ' + ', '.join(f'{n} {K.tri_count(o)}' for n, o in parts.items()))

    body = K.join([o for n, o in parts.items() if n != 'Lamp'], NAME)
    fit_lod1(body, K.tri_count(parts['Lamp']))
    return [body, parts['Lamp']]


def proxies():
    """LOD2: hand-made proxies (boxes and prisms), own islands in the atlas.  -> {(node, 2): object}."""
    b = Part(NAME + '_P2')
    bx(b, -CW / 2, CW / 2, -CD / 2, CD / 2, Z0, Z1, 'Cabinet')
    bx(b, -PW / 2, PW / 2, -PD / 2, PD / 2, 0.0, PT, 'Plate')
    bx(b, -0.11, 0.11, FY - SHOE_PROTRUSION, FY, 0.09, 0.21, 'Black')
    bx(b, -0.215, 0.215, FY - 0.022, FY, Z0, 0.062, 'Hazard')
    bx(b, CX - 0.06, CX + 0.06, CY - 0.0375, CY + 0.0375, CONDUIT_TOP - 0.1, CONDUIT_TOP, 'Cabinet')
    b.lathe([(PT, 0.023), (CONDUIT_TOP - 0.1, 0.023)], 5, 'Steel', center=(CX, CY, 0.0), axis='Z')
    for sx in (1, -1):
        b.lathe([(0.0, BOLLARD_D / 2), (0.37, BOLLARD_D / 2), (BOLLARD_H, 0.0)], 5, 'Yellow',
                center=(sx * BOLLARD_X, FY - BOLLARD_AHEAD, 0.0), axis='Z')
    bo = b.build(MATS)
    finish(bo, 0.0, 1, 40, 40)
    lp = Part('Lamp_P2')
    bx(lp, -0.093, 0.093, FY - 0.0035, FY + 0.004, LAMP_Z - 0.0085, LAMP_Z + 0.0085, 'Lamp')
    lo = lp.build(MATS)
    finish(lo, 0.0, 1, 40, 40)
    return {(NAME, 2): bo, ('Lamp', 2): lo}


def report_dims(parts):
    f = lambda v: round(float(v), 4)                                          # noqa: E731
    lo, hi = bbox(parts['Cabinet'])
    DIMS['Cabinet W x D x H'] = tuple(f(v) for v in hi - lo)
    pl, ph = bbox(parts['Plate'])
    DIMS['Base plate W x D x T'] = tuple(f(v) for v in ph - pl)
    front = min(bbox(parts[n])[0][1] for n in ('Shoe', 'Rails'))
    DIMS['Shoe protrusion from cabinet face'] = f(lo[1] - front)
    sl, sh = bbox(parts['Shoe'])
    DIMS['Shoe centre height'] = f((sl[2] + sh[2]) / 2)
    rl, rh = bbox(parts['Rails'])
    DIMS['Copper rails z (centres)'] = (f(rl[2] + 0.011), f(rh[2] - 0.011))
    bl, bh = bbox(parts['Bollards'])
    DIMS['Bollard height'] = f(bh[2] - bl[2])
    DIMS['Bollard diameter (shaft, by construction)'] = BOLLARD_D
    DIMS['Bollard x (+-, outer edge minus flange radius)'] = f(bh[0] - BOLLARD_FLANGE)
    DIMS['Bollard y (distance in front of the face)'] = f(lo[1] - (bl[1] + bh[1]) / 2)
    DIMS['Overall height (conduit top)'] = f(max(bbox(parts[n])[1][2] for n in parts))
    DIMS['Lamp node z'] = LAMP_Z


def fit_lod1(body, lamp_tris):
    """Decimation ratio for LOD1 so that body + Lamp stay inside the budget."""
    room = LIMITS[1] - lamp_tris
    r = min(1.0, room / K.tri_count(body) * 0.97)
    for _ in range(12):
        c = K.make_lod(body, r, 'tmp_body')
        n = K.tri_count(c)
        K.remove_objects([c])
        if n <= room:
            break
        r *= 0.92
    LOD_PLAN[NAME] = (r, 'proxy')
    LOD_PLAN['Lamp'] = (1.0, 'proxy')


NODES = {'Lamp': ((0.0, FY, LAMP_Z), NAME), 'DockSocket': (DOCK, NAME)}


# =============================================================================
# --look extras, main
# =============================================================================

def preview(lods):
    """--look: the measured values, the docked robot as the reference, and the sizes printed as text."""
    dims = [f'{k}: {v}' for k, v in DIMS.items()]
    nose = DOCK[1] + ROBOT[0] / 2
    dims.append(f'robot nose at y = {nose:.3f}; shoe tip at y = {FY - SHOE_PROTRUSION:.3f}; plate front edge at '
                f'y = {-PD / 2:.3f} (authored)')
    cab = DIMS['Cabinet W x D x H']
    return dict(
        values={'cabinet_width': cab[0], 'cabinet_depth': cab[1], 'cabinet_height': cab[2],
                'shoe_protrusion': DIMS['Shoe protrusion from cabinet face'],
                'shoe_centre_height': DIMS['Shoe centre height'], 'bollard_height': DIMS['Bollard height'],
                'bollard_x': DIMS['Bollard x (+-, outer edge minus flange radius)'],
                'conduit_top': DIMS['Overall height (conduit top)'],
                'dock_nose_gap': (FY - SHOE_PROTRUSION) - nose},
        nodes=('Lamp',), info=dims,
        reference=dict(size=(ROBOT[1], ROBOT[0], ROBOT[2]), center=DOCK, color=(0.80, 0.22, 0.03)))


if __name__ == '__main__':
    SP.station_main(NAME, build, LOD_PLAN, NODES, WEIGHTS, turn=SP.STATION_TURN, proxies=proxies,
                    proxy_reach={NAME: 0.04, 'Lamp': 0.02}, preview=preview)
