"""
SimuLean kit: articulated truck for an unloading dock -- a 13.6 m curtain-side semi-trailer (the
curtain of one side drawn open to the ends) and a cab-over 4x2 tractor unit.  Generic design, no
brands or marks.  One atlas / material (TruckTrailer.mat).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/truck_trailer.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look | --baked | --flatbed] [--out DIR]

Outputs
    Assets/SimuLean.Unity/Art/Models/TruckTrailer/{SemiTrailer,SemiTrailer_DoorsOpen,FlatbedTrailer,
        TractorUnit}.fbx + TruckTrailer_*.png
    Tools/Blender/build/TruckTrailer.blend, Tools/Blender/previews/truck_*.png

Frame (kit rules): authored +X = Unity +X, authored +Y = Unity +Z (FORWARD), authored +Z = Unity +Y.
Pivot = floor centre of each vehicle's footprint.  Metres.  Unity position of (x, y, z) is (x, z, y).

SemiTrailer   13.86 L x 2.55 W x 4.00 H (loading length 13.6 m, inner width 2.48 m, inner height
              2.70 m), wooden deck top 1.27 m, 3 axles (1.31 m spacing, 385/65 R22.5 singles, r 0.53),
              landing legs, side underrun guards, contour marking.  Grey-blue curtains: the +X curtain
              (right-hand side in the travel direction) is drawn open and bunched at both ends, the
              stanchions removed (side loading by forklift); the -X curtain is closed; rear doors closed.
    Axle_1..3   (0, 0.53, -3.40 / -4.71 / -6.02): both wheels of an axle; spin about local X
    Deck        (0, 1.27, 0): centre of the loading floor (13.6 x 2.48 m); pallets go on it
    KingPin     (0, 1.15, 5.33): coupling point; put it on a TractorUnit's FifthWheel
SemiTrailer_DoorsOpen   the same trailer parked at a dock: both rear doors swung 270 deg about their hinges (0.004 m
              outboard of the rear corner posts) and lying back against the sides, outer skin and locking bars towards
              the trailer (2.73 m wide over the doors), held by hinges, bar brackets and a hold-back hook, with a
              plywood lining on the leaves' inner faces.  Built after the bake from a copy of the SemiTrailer's parts
              (the doors split out of the TR_Ends copy and turned), so it shares their atlas islands; the added parts
              are pinned to existing texels (no texels of its own).  Same nodes and sockets as the SemiTrailer;
              sizes, sockets and budget: specs/SemiTrailer_DoorsOpen.json.
FlatbedTrailer   the same trailer without its body, so a crane can lift loads off it from above: chassis, wheels, king
              pin, deck and bottom rails as the SemiTrailer; no curtains, roof, top rails, rear doors or posts.  A
              1.20 m headboard (the SemiTrailer's, cut down, with a capping rail and two ribs), a low kerb rail along
              each side and a sill across each end of the frame (the rear one carries the lamps).  Built after the
              bake as SemiTrailer_DoorsOpen, sharing the SemiTrailer's islands.  Same nodes and sockets as the
              SemiTrailer; specs/FlatbedTrailer.json.
TractorUnit   5.97 L x 2.49 W (2.96 over the mirrors) x 3.90 H: generic European cab-over 4x2 with a sleeper cab
              (roof 3.31), roof deflector and side fairings; white cab, graphite valance, grille and corner
              deflectors.  Wheelbase 3.70 m, front overhang 1.43 m, 315/70 R22.5 (r 0.506): front singles, rear
              twins.  Sizes, sockets and budgets: specs/TractorUnit.json (checked by --look).
    Steer_FL / Steer_FR  (-+1.02, 0.506, 1.55): steering yaw about local Y
      '- Wheel_FL / Wheel_FR   spin about local X
    Axle_R      (0, 0.506, -2.15): rear twin wheels; spin about local X
    FifthWheel  (0, 1.15, -1.60): top centre of the fifth-wheel plate (0.55 m ahead of the rear axle); a
                SemiTrailer's KingPin goes here
LOD2 of each <= 2 k triangles, one renderer (wheels merged into the body).

    --look        no bake: LODs with the source materials, the spec check (specs/TractorUnit.json,
                  specs/SemiTrailer_DoorsOpen.json, specs/FlatbedTrailer.json; exit code 1 on a miss), one contact
                  sheet of the tractor (the trailer coupled in one tile), one of the doors-open trailer and one of
                  the flatbed (simulean_look)
    --baked       after a bake: the baked textures per LOD at 5 m and 25 m, one sheet per piece
    --flatbed     no bake: only FlatbedTrailer.fbx, from the shipped atlas (the trailer is rebuilt and takes its UVs
                  from SemiTrailer.fbx), after its spec check; renders previews/flatbed_*.png with the baked textures.
                  Writes no texture and no other FBX
    --out DIR     every output (maps, FBX, .blend, sheets) into DIR: a test bake that touches nothing in the repository
"""

import os
import sys
import argparse
import time
from math import pi, radians, sin, cos, sqrt, atan2  # noqa: F401

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
import bmesh                                # noqa: E402
from mathutils import Matrix                # noqa: E402
from mathutils.kdtree import KDTree         # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import V, Part, NB, rrect, finish, finalize_material, fillet_closed  # noqa: E402
import warehouse_load_units as LU                     # noqa: E402
import tugger_train as TT                   # noqa: E402  (Vehicle, LOD assembly, export, wheel)

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('TruckTrailer')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'TruckTrailer'

WR = 0.53                                   # wheel radius
TL, TW = 13.86, 2.55                        # trailer length / width
DECK = 1.27
ROOF = 4.0
KP = (0.0, 5.33, 1.15)
AXLES = (-3.40, -4.71, -6.02)
FW = (0.0, -1.60, 1.15)
ATLAS_GAP = 0.001                           # UV island gap of the kit atlas (see main)
MATS = TT.MATS
WEIGHTS = TT.WEIGHTS


# =============================================================================
# materials
# =============================================================================

def curtain(name, color):
    """PVC tarpaulin: vertical tension straps + buckles every 0.5 m, sag folds, grime low."""
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    pitch = 0.62
    f = nb.m('FRACT', nb.m('DIVIDE', y, pitch))
    strap = LU.band(nb, f, 0.5, 0.025 / pitch, 0.004 / pitch)
    buckle = LU.mul(nb, LU.band(nb, f, 0.5, 0.03 / pitch, 0.004 / pitch), LU.band(nb, z, 1.45, 0.05, 0.004))
    col = nb.mixc(nb.mr(nb.noise(0.8, 4), 0.3, 0.7), color, tuple(c * 1.15 for c in color))
    col = nb.mixc(strap, col, tuple(c * 0.55 for c in color))
    col = nb.mixc(buckle, col, (0.30, 0.30, 0.30))
    low = LU.mul(nb, nb.mr(z, 2.0, 1.25), nb.mr(nb.noise(3.0, 5, 0.6), 0.3, 0.8, 0.2, 0.9))
    col = nb.mixc(low, col, (0.06, 0.055, 0.05))
    streak = nb.mr(nb.noise(1.0, 5, 0.6, aniso=(1, 30, 1.2)), 0.5, 0.75, 0.0, 0.35)
    col = nb.mixc(streak, col, nb.multc(col, (0.7, 0.7, 0.7)))
    fold = nb.noise(1.0, 3, 0.5, aniso=(1, 9, 0.4))
    h = nb.m('ADD', nb.m('MULTIPLY', fold, 0.8), nb.m('MULTIPLY', strap, 0.4))
    nrm = nb.bump(h, 0.4, 0.01)
    return finalize_material(nb, col, nb.mixf(buckle, 0.5, 0.35), nb.m('MULTIPLY', buckle, 0.8), nrm)


def deck_wood(name):
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    boards = nb.m('FRACT', nb.m('DIVIDE', nb.m('ADD', x, 1.24), 0.155))
    joint = nb.mr(nb.m('MINIMUM', boards, nb.m('SUBTRACT', 1.0, boards)), 0.03, 0.01)
    grain = nb.noise(1.0, 6, 0.6, aniso=(40, 1.5, 40))
    col = nb.mixc(nb.mr(grain, 0.4, 0.7), (0.10, 0.06, 0.03), (0.17, 0.10, 0.05))
    col = nb.mixc(nb.mr(nb.noise(1.2, 5, 0.6), 0.4, 0.75, 0.0, 0.6), col, (0.07, 0.065, 0.06))
    col = nb.mixc(joint, col, (0.02, 0.015, 0.01))
    col = LU.common_dirt(nb, col, cav=0.4, dust=0.4)
    nrm = nb.bump(nb.m('SUBTRACT', nb.m('MULTIPLY', grain, 0.3), joint), 0.4, 0.002)
    return finalize_material(nb, col, 0.8, 0.0, nrm)


def contour(name):
    """Segmented retro-reflective contour marking (red / white along the sides)."""
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    seg = nb.m('LESS_THAN', nb.m('FRACT', nb.m('DIVIDE', y, 0.5)), 0.5)
    col = nb.mixc(seg, (0.70, 0.70, 0.70), (0.60, 0.02, 0.01))
    return finalize_material(nb, col, 0.25, 0.0, None)


def grille(name):
    mat = M._new(name)
    nb = NB(mat, period={})
    x, y, z = nb.xyz(nb.obj)
    bars = nb.mr(nb.m('ABSOLUTE', nb.m('SUBTRACT', nb.m('FRACT', nb.m('DIVIDE', z, 0.05)), 0.5)), 0.3, 0.2)
    col = nb.mixc(bars, (0.01, 0.01, 0.011), (0.06, 0.062, 0.065))
    nrm = nb.bump(bars, 1.0, 0.006)
    return finalize_material(nb, col, nb.mixf(bars, 0.6, 0.35), 0.0, nrm)


def build_materials():
    TT.build_materials()
    MATS.update({
        'Curtain': curtain('Curtain', (0.040, 0.065, 0.11)),
        'DeckWood': deck_wood('DeckWood'),
        'Alu': M.dark_steel('Alu', color=(0.50, 0.51, 0.52), rough=0.35, metal=0.9),
        'White': M.paint('White', (0.72, 0.72, 0.70), rough=0.3, wear=0.35),
        'Chassis': M.paint('Chassis', (0.025, 0.026, 0.028), rough=0.5, wear=0.6),
        'Contour': contour('Contour'),
        'Grille': grille('Grille'),
        'Glass': M.glass('Glass'),
        'TruckTire': M.tire('TruckTire', WR - 0.003, lugs=40, chevron=4.0),
        'TractorTire': M.tire('TractorTire', TWR - 0.003, lugs=40, chevron=4.0),
        'Mirror': M.mirror('Mirror'),
        'Chrome': M.chrome('Chrome'),
        'Plate': M.paint('Plate', (0.62, 0.62, 0.60), rough=0.4, wear=0.1),
        'CoilRed': M.plastic('CoilRed', color=(0.45, 0.025, 0.02), rough=0.4),
        'CoilYellow': M.plastic('CoilYellow', color=(0.70, 0.45, 0.02), rough=0.4),
        'AdBlue': M.plastic('AdBlue', color=(0.62, 0.63, 0.64), rough=0.5),
        'CapBlue': M.plastic('CapBlue', color=(0.02, 0.10, 0.45), rough=0.4),
    })


bx = LU.bx
mk = TT.mk
tube = TT.tube


def truck_wheel(p, w=0.385, rim='Alu'):
    """22.5" wheel at the origin, axle along X."""
    h = w / 2
    r = WR
    pts = [(-h * 0.3, 0.0), (-h * 0.3, 0.09), (-h * 0.55, 0.12), (-h * 0.6, 0.26), (-h * 0.85, 0.29),
           (-h, 0.31), (-h, 0.46), (-h * 0.85, r - 0.008), (0.0, r), (h * 0.85, r - 0.008), (h, 0.46),
           (h, 0.31), (h * 0.85, 0.29), (h * 0.6, 0.26), (h * 0.55, 0.12), (h * 0.3, 0.09), (h * 0.3, 0.0)]
    mats = [rim, rim, rim, rim, 'TruckTire', 'TruckTire', 'TruckTire', 'TruckTire', 'TruckTire', 'TruckTire',
            'TruckTire', 'TruckTire', rim, rim, rim, rim]
    p.lathe(pts, 24, rim, axis='X', mats=mats, cap0=False, cap1=False)


# =============================================================================
# semi-trailer
# =============================================================================

def build_trailer():
    y0, y1 = -TL / 2, TL / 2
    xw = TW / 2

    def chassis(p):
        side = [(y0, 0.86), (3.5, 0.86), (4.6, 1.10), (y1 - 0.2, 1.10), (y1 - 0.2, 1.15), (y0, 1.15)]
        for s in (1, -1):
            p.extrude(side, 'X', s * 0.43, s * 0.55, 'Chassis')
        for k in range(14):
            yy = y0 + 0.4 + k * 0.97
            bx(p, -1.22, 1.22, yy - 0.04, yy + 0.04, 1.12, 1.235, 'Chassis')
        bx(p, -1.0, 1.0, KP[1] - 0.6, y1 - 0.2, 1.135, 1.15, 'DarkSteel')                 # kingpin plate
        p.cylinder((0, KP[1], 1.08), (0, KP[1], 1.15), 0.045, 'DarkSteel', n=12)
        for yy in AXLES:                                                                 # axles + springs
            p.cylinder((-0.95, yy, WR), (0.95, yy, WR), 0.07, 'Chassis', n=10)
            for s in (1, -1):
                bx(p, s * 0.42, s * 0.56, yy - 0.55, yy + 0.30, 0.62, 0.86, 'Chassis')
                p.cylinder((s * 0.6, yy - 0.2, 0.62), (s * 0.6, yy - 0.2, 0.86), 0.12, 'Black', n=12)   # air bag
        for s in (1, -1):                                                                # landing legs
            bx(p, s * 0.62, s * 0.74, 4.35, 4.47, 0.12, 1.10, 'Chassis')
            bx(p, s * 0.58, s * 0.78, 4.31, 4.51, 0.0, 0.03, 'Chassis')
        bx(p, -0.74, 0.74, 4.37, 4.45, 0.75, 0.80, 'Chassis')
        for s in (1, -1):                                                                # underrun guards
            for z in (0.48, 0.70):
                bx(p, s * 1.20, s * 1.24, -2.70, 3.95, z, z + 0.06, 'Alu')
            for yy in (-2.6, 0.6, 3.8):
                bx(p, s * 1.0, s * 1.22, yy - 0.03, yy + 0.03, 0.55, 1.12, 'Chassis')
        bx(p, -1.12, 1.12, y0 - 0.06, y0 + 0.06, 0.42, 0.58, 'Chassis')                  # rear underrun bar
        for s in (1, -1):
            bx(p, s * 0.18, s * 0.30, y0 + 0.02, y0 + 0.5, 0.58, 1.12, 'Chassis')
        for s in (1, -1):                                                                # mudguards
            bx(p, s * 0.76, s * 1.26, -6.75, -2.75, 1.12, 1.15, 'Black')
            bx(p, s * 0.80, s * 1.24, -6.80, -6.76, 0.25, 1.12, 'Black')

    def deck(p):
        bx(p, -1.24, 1.24, y0 + 0.08, y1 - 0.06, 1.235, DECK, 'DeckWood')

    def rails(p):
        for s in (1, -1):
            bx(p, s * 1.22, s * xw, y0, y1, 1.10, DECK + 0.01, 'Alu')                     # bottom rail
            bx(p, s * (xw - 0.002), s * (xw + 0.002), y0 + 0.2, y1 - 0.2, 1.13, 1.18, 'Contour')
            bx(p, s * 1.22, s * xw, y0, y1, ROOF - 0.15, ROOF - 0.03, 'Alu')               # top rail
            for yy in (-5.6, -3.4, -1.2, 1.0, 3.2, 5.4):                                 # side marker lights
                bx(p, s * xw, s * (xw + 0.012), yy - 0.04, yy + 0.04, 1.14, 1.20, 'LensA')
        bx(p, -xw, xw, y0, y1, ROOF - 0.03, ROOF, 'Curtain')                             # roof tarp

    def ends(p):
        bx(p, -xw, xw, y1 - 0.06, y1, DECK, ROOF - 0.03, 'White')                         # headboard
        for s in (1, -1):
            bx(p, s * 1.16, s * xw, y0, y0 + 0.08, DECK, ROOF - 0.03, 'Alu')               # rear posts
            bx(p, s * 1.16, s * xw, y1 - 0.14, y1 - 0.06, DECK, ROOF - 0.03, 'Alu')        # front posts
        bx(p, -1.16, 1.16, y0, y0 + 0.08, ROOF - 0.32, ROOF - 0.03, 'Alu')                 # rear header
        for s in (1, -1):                                                                # rear doors
            bx(p, s * 0.004, s * 1.16, y0 - 0.002, y0 + 0.04, DECK + 0.02, ROOF - 0.32, 'White')
            for xx in (0.30, 0.86):
                tube(p, (s * xx, y0 - 0.03, DECK + 0.05), (s * xx, y0 - 0.03, ROOF - 0.35), 0.016, 'Alu', n=8)
        for s in (1, -1):                                                                # rear lights
            bx(p, s * 0.70, s * 1.15, y0 - 0.08, y0 - 0.06, 0.95, 1.07, 'LensR')
            bx(p, s * 0.95, s * 1.12, y0 - 0.081, y0 - 0.075, 0.97, 1.05, 'LensA')
        bx(p, -1.0, 1.0, y0 - 0.07, y0 - 0.06, 0.62, 1.08, 'Contour')

    # Each curtain is two sheets 6-8 mm apart, the outer one facing OUT of the trailer and the inner one facing in.
    # (They used to face each other: the occlusion bake then saw the other sheet a few mm away on every texel and
    # came out 0, and in Unity - back faces culled - the visible sheet was the inner one: the side rendered black.)
    def closed_curtain(p):
        n = 56
        ys = [y0 + 0.08 + (TL - 0.22) * i / n for i in range(n + 1)]
        xo = [-(xw - 0.01) - (0.012 if i % 2 else 0.0) for i in range(n + 1)]
        for zb, zt in ((DECK - 0.02, ROOF - 0.15),):
            outer = [[V((xo[i], ys[i], zb)) for i in range(n + 1)], [V((xo[i], ys[i], zt)) for i in range(n + 1)]]
            vs = outer[0] + outer[1]
            faces = [(n + 1 + i, n + 2 + i, i + 1, i) for i in range(n)]                # normal -X: outwards
            p.add(vs, faces, 'Curtain', recalc=False)
            inner = [V((v.x + 0.008, v.y, v.z)) for v in vs]
            p.add(inner, [tuple(reversed(f)) for f in faces], 'Curtain', recalc=False)

    def bunched(p):
        """The +X curtain drawn open: two gathered bundles, each a few deep folds."""
        for ya, yb in ((y1 - 0.70, y1 - 0.15), (y0 + 0.15, y0 + 0.65)):
            n = 9
            pts = []
            for i in range(n + 1):
                yy = ya + (yb - ya) * i / n
                pts.append((xw - 0.02 - (0.16 if i % 2 else 0.0), yy))
            ring_b = [V((x_, y_, DECK - 0.02)) for x_, y_ in pts]
            ring_t = [V((x_, y_, ROOF - 0.15)) for x_, y_ in pts]
            vs = ring_b + ring_t
            faces = [(n + 2 + i, n + 1 + i, i, i + 1) for i in range(n)]                # normal +X: outwards
            p.add(vs, faces, 'Curtain', recalc=False)
            p.add([V((v.x - 0.006, v.y, v.z)) for v in vs], [tuple(reversed(f)) for f in faces], 'Curtain',
                  recalc=False)

    parts = [mk('TR_Chassis', chassis, 0.004, 1, weight=0.4), mk('TR_Deck', deck, 0.0, weight=0.35),
             mk('TR_Rails', rails, 0.004, 1, weight=0.35), mk('TR_Ends', ends, 0.004, 1, weight=0.4),
             mk('TR_Curtain', closed_curtain, 0.0, weight=0.3),
             mk('TR_Bunched', bunched, 0.0, weight=0.4)]
    nodes = {None: parts}
    pivots, plan, merge = {}, {p.name: (0.35, 0.10) for p in parts}, []
    plan['TR_Curtain'] = (1.0, 0.5)
    plan['TR_Deck'] = (1.0, 1.0)
    for i, yy in enumerate(AXLES, 1):
        n = f'Axle_{i}'
        ws = [mk(f'TR_{n}{s}', lambda p: truck_wheel(p), 0.0, weight=0.35, loc=(sx * 1.02, yy, WR))
              for s, sx in (('L', -1), ('R', 1))]
        nodes[n] = ws
        pivots[n] = (0, yy, WR)
        for w in ws:
            plan[w.name] = (0.35, 0.08)
        merge.append(n)
    sockets = {'Deck': (0, 0, DECK), 'KingPin': KP}
    return TT.Vehicle('SemiTrailer', nodes, pivots, {}, sockets, plan, merge)


DOOR_HINGE = (TW / 2 + 0.004, -TL / 2 - 0.046)     # authored (x, y) of the +X door's hinge axis: just outboard of the
                                                 # rear corner post and behind the locking bars, so the opened door
                                                 # lies against the side with its bars touching it
HINGE_Z = (1.45, 2.10, 2.80, 3.45)               # knuckle centres
LEAF = (0.044, 0.086)                            # opened leaf: outer (bar) and inner face, x outboard of the hinge


def _islands(ob):
    """The separate pieces of a part's mesh (boxes, tubes): [(face indices, lowest corner, highest corner)]."""
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    seen, out = set(), []
    for f0 in bm.faces:
        if f0.index in seen:
            continue
        isl, stack = [], [f0]
        seen.add(f0.index)
        while stack:
            f = stack.pop()
            isl.append(f)
            for e in f.edges:
                for g in e.link_faces:
                    if g.index not in seen:
                        seen.add(g.index)
                        stack.append(g)
        cs = [v.co for f in isl for v in f.verts]
        out.append(([f.index for f in isl], [min(c[i] for c in cs) for i in range(3)],
                    [max(c[i] for c in cs) for i in range(3)]))
    bm.free()
    return out


def _door_islands(ob):
    """Face indices of the two rear-door leaves and their locking bars in a copy of TR_Ends: {+1: [...], -1: [...]}.
    The doors are islands of their own in TR_Ends (boxes and tubes that touch nothing), between the rear posts
    (|x| <= 1.16) and below the rear header."""
    y0 = -TL / 2
    out = {1: [], -1: []}
    for faces, lo, hi in _islands(ob):
        if (max(abs(lo[0]), abs(hi[0])) <= 1.161 and lo[2] >= DECK + 0.015 and hi[2] <= ROOF - 0.315
                and lo[1] >= y0 - 0.05 and hi[1] <= y0 + 0.045):
            out[1 if lo[0] + hi[0] > 0 else -1] += faces
    return out


def _keep_faces(ob, keep):
    """Delete every face of `ob` not in `keep` (and the vertices left loose)."""
    keep = set(keep)
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.index not in keep], context='FACES')
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()


def door_hardware(s):
    """What holds an opened rear door (s = +1 the +X door, -1 the left) against the side, in its opened position:
    four hinges (a knuckle on the pin, a plate from the post's rear-outer corner and a strap along the leaf), three
    brackets on each locking bar, and the hold-back hook from the bottom rail into a keeper on the leaf."""
    y0, xw = -TL / 2, TW / 2
    hx, hy = DOOR_HINGE
    xo, xi = hx + LEAF[0], hx + LEAF[1]

    def f(p):
        for z in HINGE_Z:
            tube(p, (s * hx, hy, z - 0.06), (s * hx, hy, z + 0.06), 0.022, 'Alu', n=8)     # knuckle
            bx(p, s * (xw - 0.06), s * (hx + 0.004), hy + 0.010, y0 + 0.002, z - 0.06, z - 0.005, 'Alu')  # post plate
            bx(p, s * hx, s * xo, hy - 0.016, hy + 0.016, z + 0.005, z + 0.06, 'Alu')        # strap: knuckle to leaf
            bx(p, s * (xo - 0.006), s * xo, hy, y0 + 0.45, z + 0.005, z + 0.06, 'Alu')       # strap along the leaf
        for xx in (0.30, 0.86):                                                          # locking-bar brackets
            by = hy + (hx - xx)
            for bz in (1.75, 2.45, 3.15):
                bx(p, s * (hx + 0.008), s * xo, by - 0.03, by + 0.03, bz - 0.025, bz + 0.025, 'Alu')
        # hold-back: an arm from the bottom rail, a hook rising in the gap behind the leaf and the keeper on the leaf
        bx(p, s * (xw - 0.01), s * (hx + 0.028), y0 + 1.08, y0 + 1.12, DECK - 0.025, DECK + 0.005, 'Alu')
        bx(p, s * (hx + 0.016), s * (hx + 0.028), y0 + 1.08, y0 + 1.12, DECK - 0.025, DECK + 0.12, 'Alu')
        bx(p, s * (hx + 0.028), s * xo, y0 + 1.07, y0 + 1.13, DECK + 0.06, DECK + 0.10, 'Alu')
    return f


def door_lining(s):
    """Plywood lining on the opened leaf's inner face (which faces out once the door is back against the side)."""
    y0 = -TL / 2
    xi = DOOR_HINGE[0] + LEAF[1]

    def f(p):
        bx(p, s * xi, s * (xi + 0.006), y0 + 0.11, y0 + 1.205, DECK + 0.06, ROOF - 0.36, 'DeckWood')
    return f


def _post_texel(ends):
    """Atlas UV at the middle of the +X rear post's outer face (Alu) in a baked copy of TR_Ends."""
    y0, xw = -TL / 2, TW / 2
    me = ends.data
    uv = me.uv_layers.active.data
    best = max((p for p in me.polygons if p.center.x > xw - 0.005 and y0 < p.center.y < y0 + 0.08
                and 2.0 < p.center.z < 3.0), key=lambda p: p.normal.x * p.area)
    c = sum((uv[i].uv for i in best.loop_indices), V((0.0, 0.0))) / best.loop_total
    return c


def _deck_affine(deck):
    """(x, y) on the deck's top face -> atlas UV, from three corners of that face in a baked copy of TR_Deck."""
    me = deck.data
    uv = me.uv_layers.active.data
    top = max(me.polygons, key=lambda p: p.normal.z * p.area)
    pts = [(me.vertices[me.loops[i].vertex_index].co, uv[i].uv) for i in top.loop_indices][:3]
    A = Matrix([(c.x, c.y, 1.0) for c, _ in pts])
    A.invert()
    cu = A @ V([t.x for _, t in pts])
    cv = A @ V([t.y for _, t in pts])
    return lambda x, y: (cu[0] * x + cu[1] * y + cu[2], cv[0] * x + cv[1] * y + cv[2])


def _pin_uvs(ob, uvname, fn, mat):
    """Give a part added after the bake atlas UVs (fn(vertex co) -> uv) and the runtime material."""
    me = ob.data
    lay = me.uv_layers.get(uvname) or me.uv_layers.new(name=uvname)
    me.uv_layers.active = lay
    for lp in me.loops:
        lay.data[lp.index].uv = fn(me.vertices[lp.vertex_index].co)
    me.materials.clear()
    me.materials.append(mat)
    for p in me.polygons:
        p.material_index = 0


def _copy_parts(trailer, tag, skip=()):
    """Copies of the built SemiTrailer's parts for a variant, `tag` in place of the TR of their names, without the
    parts named in `skip`: ({node: [copies]}, {name: copy}, their decimation plan)."""
    nodes, copies, plan = {}, {}, {}
    for node, parts in trailer.piece.nodes.items():
        nodes[node] = []
        for p in parts:
            if p.name in skip:
                continue
            c = p.copy()
            c.data = p.data.copy()
            for coll in p.users_collection:
                coll.objects.link(c)
            c.name = c.data.name = tag + p.name[2:]
            WEIGHTS[c.name] = WEIGHTS.get(p.name, 1.0)
            copies[c.name] = c
            nodes[node].append(c)
            if p.name in trailer.plan:
                plan[c.name] = trailer.plan[p.name]
    return nodes, copies, plan


def doors_open(trailer, baked=False):
    """SemiTrailer_DoorsOpen: a copy of the built SemiTrailer `trailer` with both rear doors swung 270 deg about
    their vertical hinges, back against the sides, plus the hinges, bar brackets and hold-back hooks that hold them
    there and a plywood lining on their inner faces.  The doors are part of TR_Ends (the SemiTrailer's parts, its
    atlas and its LODs stay as they are); the copy of TR_Ends is split into the frame and the two door leaves.
    Built after the bake (`baked`): the copies keep the SemiTrailer's atlas UVs and runtime material, and the added
    parts are pinned to existing texels - the hardware to the rear post's aluminium, the lining to the deck wood."""
    nodes, copies, plan = _copy_parts(trailer, 'TO')
    ends = copies['TO_Ends']
    body = nodes[None]
    if baked:
        uvname = ends.data.uv_layers.active.name
        mat = ends.data.materials[0]
        texel = _post_texel(ends)
        wood = _deck_affine(copies['TO_Deck'])
    islands = _door_islands(ends)
    added = []
    for s, tag in ((1, 'R'), (-1, 'L')):
        d = ends.copy()
        d.data = ends.data.copy()
        for coll in ends.users_collection:
            coll.objects.link(d)
        d.name = d.data.name = f'TO_Door{tag}'
        _keep_faces(d, islands[s])
        hinge = V((s * DOOR_HINGE[0], DOOR_HINGE[1], 0.0))
        d.data.transform(Matrix.Translation(hinge) @ Matrix.Rotation(radians(270 * s), 4, 'Z') @
                         Matrix.Translation(-hinge))
        hw = mk(f'TO_DoorHardware{tag}', door_hardware(s), 0.0, weight=0.3)
        ln = mk(f'TO_DoorLining{tag}', door_lining(s), 0.0, weight=0.3)
        if baked:
            _pin_uvs(hw, uvname, lambda co: texel, mat)
            _pin_uvs(ln, uvname, lambda co: wood(co.z - 2.485, co.y + 4.0), mat)
        for o, rule in ((d, plan['TO_Ends']), (hw, (0.5, None)), (ln, (1.0, 1.0))):
            WEIGHTS[o.name] = WEIGHTS.get('TO_Ends', 1.0)
            plan[o.name] = rule
            added.append(o)
    _keep_faces(ends, [i for i in range(len(ends.data.polygons)) if i not in set(islands[1] + islands[-1])])
    nodes[None] = body + added
    return TT.Vehicle('SemiTrailer_DoorsOpen', nodes, dict(trailer.piece.pivots), {}, dict(trailer.auth_sockets),
                      plan, trailer.merge)


HEADBOARD = 1.20                             # flatbed: headboard top above the deck
CAP = 0.05                                   # height of its capping rail


def flatbed_frame(p):
    """What the flatbed has in place of the body: the headboard's capping rail and ribs, a kerb rail along each side
    and a sill across each end of the frame; and the landing legs' inner tubes."""
    y0, y1, xw = -TL / 2, TL / 2, TW / 2
    top = DECK + HEADBOARD
    bx(p, -xw, xw, y1 - 0.14, y1, top - CAP, top, 'Alu')
    for s in (1, -1):
        bx(p, s * 0.36, s * 0.44, y1 - 0.12, y1 - 0.06, DECK, top - CAP, 'Alu')
        # outside the 2.48 m loading width, so a load as wide as the deck still stands flat between the kerbs
        bx(p, s * 1.242, s * xw, y0, y1 - 0.14, DECK + 0.01, DECK + 0.09, 'Alu')
        # the landing leg's inner tube: the SemiTrailer leaves its feet 9 cm clear of the legs
        bx(p, s * 0.645, s * 0.715, 4.375, 4.445, 0.02, 0.14, 'Alu')
    bx(p, -1.22, 1.22, y0 - 0.06, y0 + 0.08, 1.0, DECK, 'Alu')          # behind the lamps, which the doors hid
    bx(p, -1.22, 1.22, y1 - 0.06, y1, 1.10, DECK, 'Alu')


def _cut_above(ob, z):
    """Cut `ob` at height z and drop what is above; the cut faces keep their atlas UVs."""
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bmesh.ops.bisect_plane(bm, geom=list(bm.verts) + list(bm.edges) + list(bm.faces), dist=1e-5,
                           plane_co=(0.0, 0.0, z), plane_no=(0.0, 0.0, 1.0), clear_outer=True)
    bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3])
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()


def flatbed(trailer, baked=False):
    """FlatbedTrailer: a copy of the built SemiTrailer `trailer` without its body: no curtains, roof, top rails, rear
    doors, header or rear posts, and the headboard with its two corner posts cut down to HEADBOARD.
    Built after the bake (`baked`) as doors_open: the copies keep the SemiTrailer's atlas UVs and runtime material,
    and the added parts are pinned to the rear post's aluminium."""
    y1 = TL / 2
    nodes, copies, plan = _copy_parts(trailer, 'TF', skip=('TR_Curtain', 'TR_Bunched'))
    ends, rails = copies['TF_Ends'], copies['TF_Rails']
    if baked:
        uvname, mat, texel = ends.data.uv_layers.active.name, ends.data.materials[0], _post_texel(ends)
    # the marker lamps apart from the bottom rails: no curtain covers the rails here, so they must hold at LOD2, and
    # the lamps' triangles, dropped there, pay for it
    lamps = rails.copy()
    lamps.data = rails.data.copy()
    for coll in rails.users_collection:
        coll.objects.link(lamps)
    lamps.name = lamps.data.name = 'TF_Lamps'
    WEIGHTS[lamps.name] = WEIGHTS.get(rails.name, 1.0)
    low = [(faces, hi[1] - lo[1] < 0.2) for faces, lo, hi in _islands(rails) if hi[2] < DECK + 0.1]
    _keep_faces(rails, [i for faces, lamp in low if not lamp for i in faces])
    _keep_faces(lamps, [i for faces, lamp in low if lamp for i in faces])
    _keep_faces(ends, [i for faces, lo, hi in _islands(ends) if hi[2] < DECK or lo[1] > y1 - 0.2 for i in faces])
    # the cut ends where the capping rail's 4 mm bevel does, so the rail closes it all round
    _cut_above(ends, DECK + HEADBOARD - CAP + 0.004)
    whole = ends
    ends = K.make_lod(whole, 1.0, 'TF_EndsCut', sharp=40)                # normals rebuilt on the cut shape
    bpy.data.objects.remove(whole, do_unlink=True)
    ends.name = ends.data.name = 'TF_Ends'
    frame = mk('TF_Frame', flatbed_frame, 0.004, 1, weight=0.3)
    if baked:
        _pin_uvs(frame, uvname, lambda co: texel, mat)
    nodes[None] = [copies[n] for n in ('TF_Chassis', 'TF_Deck', 'TF_Rails')] + [lamps, ends, frame]
    # the headboard whole at every level: a collapse tears its large open-topped sheet
    plan['TF_Ends'], plan['TF_Frame'] = (1.0, 1.0), (0.5, 0.33)
    plan['TF_Rails'], plan['TF_Lamps'] = (0.6, 0.6), (0.3, None)
    return TT.Vehicle('FlatbedTrailer', nodes, dict(trailer.piece.pivots), {}, dict(trailer.auth_sockets), plan,
                      trailer.merge)


def shipped_atlas(trailer):
    """Give a freshly built SemiTrailer the atlas UVs of the shipped SemiTrailer.fbx and the runtime material on the
    shipped maps, as if it had just been baked: a variant that only shares its islands then needs no bake.  The
    parts are triangulated before the unwrap, so every triangle has its twin in the FBX; stops when some do not (the
    trailer's shape changed: that needs a bake)."""
    folder = library_dir('TruckTrailer')
    before = {k: set(getattr(bpy.data, k)) for k in ('objects', 'meshes', 'materials')}
    bpy.ops.import_scene.fbx(filepath=os.path.join(folder, 'SemiTrailer.fbx'))
    bpy.context.view_layer.update()
    new = [o for o in bpy.data.objects if o not in before['objects']]
    tris = []
    for o in new:
        if o.type != 'MESH' or not o.name.split('.')[0].endswith('_LOD0'):
            continue
        W = KM.R180.inverted() @ o.matrix_world                          # the export turn undone
        co = [W @ v.co for v in o.data.vertices]
        uv = o.data.uv_layers.active.data
        tris += [[(co[o.data.loops[i].vertex_index], uv[i].uv.copy()) for i in p.loop_indices]
                 for p in o.data.polygons]
    tree = KDTree(len(tris))
    for i, t in enumerate(tris):
        tree.insert(sum((c for c, _ in t), V((0, 0, 0))) / 3, i)
    tree.balance()
    lost = total = 0.0
    for p in trailer.parts:
        me = p.data
        lay = me.uv_layers.active or me.uv_layers.new(name='UVMap')
        for f in me.polygons:
            cs = [p.location + me.vertices[me.loops[i].vertex_index].co for i in f.loop_indices]
            best, err = None, 1e9
            for _, i, _ in tree.find_n(p.location + f.center, 8):
                t = tris[i]
                # a thin sheet's two sides lie millimetres apart and wind opposite ways
                n = (t[1][0] - t[0][0]).cross(t[2][0] - t[0][0])
                e = max(min((c - q).length for q, _ in t) for c in cs) + (1.0 if n.dot(f.normal) < 0 else 0.0)
                if e < err:
                    best, err = t, e
            total += f.area
            lost += f.area if err > 2e-4 else 0.0
            for i, c in zip(f.loop_indices, cs):
                lay.data[i].uv = min(best, key=lambda q: (c - q[0]).length)[1]
    print(f'[truck] shipped atlas: {len(tris)} triangles read, {lost:.5f} of {total:.1f} m2 without a twin')
    if lost > 1e-3:
        sys.exit('[truck] the rebuilt trailer is not the shipped SemiTrailer.fbx: this needs a bake')
    for kind in ('objects', 'meshes', 'materials'):
        for b in [b for b in getattr(bpy.data, kind) if b not in before[kind]]:
            getattr(bpy.data, kind).remove(b)
    maps = {'albedo': 'Albedo', 'metallic': 'MetallicSmoothness', 'normal': 'Normal', 'occlusion': 'Occlusion',
            'emission': 'Emission'}
    mat = K.make_runtime_material(PREFIX, {k: os.path.join(folder, f'{PREFIX}_{v}.png') for k, v in maps.items()})
    K.assign_single_material(trailer.parts, mat)


def check_flatbed(u):
    """The spec check of a FlatbedTrailer whose LODs are built (authored frame)."""
    lv = _levels(u)
    lo, hi = L.bounds(lv[0])
    deck = u.auth_sockets['Deck'][2]
    return L.check('FlatbedTrailer', {'FlatbedTrailer': lv}, u.auth_sockets,
                   {'deck_height': float(deck), 'headboard_above_deck': float(hi[2] - deck),
                    'length': float(hi[1] - lo[1])})


# =============================================================================
# tractor unit
# =============================================================================
# Generic European cab-over 4x2 tractor with a sleeper cab, a roof deflector and side fairings (dimensions:
# specs/TractorUnit.json).  Authored kit frame: +Y forward, +X right, +Z up; the cab is a loft of plan outlines
# (`Shell`), and the panels, glass, lamps and the grille sit on its surface (`slab`), so seams, frames and lenses
# have depth instead of being painted on.

TWR = 0.506                                  # 315/70 R22.5 on the tractor (the trailer's 385/65 R22.5: WR)
Y_FA, Y_RA = 1.55, -2.15                     # front / rear axle: wheelbase 3.70, fifth-wheel lead 0.55
X_FA, X_RO, X_RI = 1.02, 1.07, 0.72          # wheel centre lines: front, rear outer / inner twin
Y_NOSE, Y_TAIL = 2.95, -2.95                 # bumper front, chassis end
CAB_BACK = 0.55                              # cab rear wall
RAIL = (0.40, 0.48, 0.70, 0.98)              # chassis rail: x inner / outer, z bottom / top

# cab shell rows: z, half width, front y on the centre line, rear y, front corner radius, front crown
CAB_ROWS = [(1.12, 1.235, 2.86, CAB_BACK, 0.20, 0.03), (1.30, 1.245, 2.865, CAB_BACK, 0.21, 0.04),
            (1.62, 1.245, 2.875, CAB_BACK, 0.22, 0.05), (1.95, 1.245, 2.885, CAB_BACK, 0.23, 0.05),
            (2.04, 1.24, 2.84, CAB_BACK, 0.24, 0.05), (2.10, 1.235, 2.80, CAB_BACK, 0.25, 0.055),
            (2.50, 1.22, 2.70, CAB_BACK, 0.26, 0.06), (2.95, 1.195, 2.59, CAB_BACK, 0.26, 0.06),
            (3.10, 1.17, 2.53, 0.56, 0.26, 0.06), (3.20, 1.135, 2.46, 0.58, 0.25, 0.06),
            (3.27, 1.08, 2.39, 0.61, 0.24, 0.05), (3.31, 0.98, 2.30, 0.66, 0.22, 0.04)]
# bumper rows (same columns): wraps round the corners and returns 0.10 m along the sides to the step wells
BUMPER_ROWS = [(0.40, 1.20, 2.88, 2.47, 0.30, 0.03), (0.46, 1.24, 2.93, 2.47, 0.32, 0.04),
               (0.62, 1.245, 2.95, 2.47, 0.32, 0.04), (0.98, 1.245, 2.95, 2.47, 0.32, 0.04),
               (1.08, 1.24, 2.92, 2.47, 0.31, 0.04), (1.13, 1.22, 2.88, 2.47, 0.30, 0.04)]
# roof deflector sections: y, half width, top z (bottom 3.24, inside the roof)
DEFLECTOR = [(2.32, 0.86, 3.32), (2.18, 0.93, 3.42), (2.00, 1.00, 3.54), (1.70, 1.06, 3.70), (1.40, 1.10, 3.80),
             (1.10, 1.13, 3.87), (0.85, 1.14, 3.90), (0.70, 1.14, 3.90), (0.62, 1.13, 3.86)]


class Shell:
    """A closed plan outline per height (rows: z, half width, front y, rear y, front corner radius, crown), lofted
    into a body; front / side points (moved d along the surface normal) for the parts that sit on it."""
    NF, NC, NS, NR, NB = 10, 6, 5, 3, 4                 # points: front edge, front corner, side, rear corner, rear

    def __init__(self, rows, rr=0.06):
        self.rows, self.rr = rows, rr

    def at(self, z):
        rows = self.rows
        if z <= rows[0][0]:
            return rows[0][1:]
        for a, b in zip(rows, rows[1:]):
            if z <= b[0]:
                t = (z - a[0]) / (b[0] - a[0])
                return tuple(p + (q - p) * t for p, q in zip(a[1:], b[1:]))
        return rows[-1][1:]

    def corner_y(self, z):
        """y where the straight side meets the front corner."""
        hw, yf, yr, rf, c = self.at(z)
        return yf - c * ((hw - rf) / hw) ** 2 - rf

    def front(self, x, z, d=0.0):
        hw, yf, yr, rf, c = self.at(z)
        a = hw - rf
        if abs(x) <= a:
            return V((x, yf - c * (x / hw) ** 2 + d, z))
        yc = self.corner_y(z)
        dx = min(abs(x) - a, rf)
        dy = sqrt(max(rf * rf - dx * dx, 0.0))
        s = 1.0 if x > 0 else -1.0
        return V((s * (a + dx + d * dx / rf), yc + dy + d * dy / rf, z))

    def side(self, s, y, z, d=0.0):
        return V((s * (self.at(z)[0] + d), y, z))

    def ring(self, z):
        hw, yf, yr, rf, c = self.at(z)
        rr, a = self.rr, hw - rf
        yc = self.corner_y(z)
        pts = [(a - 2 * a * i / self.NF, yf - c * ((a - 2 * a * i / self.NF) / hw) ** 2) for i in range(self.NF)]
        pts += [(-a + rf * cos(pi / 2 + pi / 2 * i / self.NC), yc + rf * sin(pi / 2 + pi / 2 * i / self.NC))
                for i in range(self.NC)]
        pts += [(-hw, yc - (yc - yr - rr) * i / self.NS) for i in range(self.NS)]
        pts += [(-hw + rr + rr * cos(pi + pi / 2 * i / self.NR), yr + rr + rr * sin(pi + pi / 2 * i / self.NR))
                for i in range(self.NR)]
        pts += [(-(hw - rr) + 2 * (hw - rr) * i / self.NB, yr) for i in range(self.NB)]
        pts += [(hw - rr + rr * cos(1.5 * pi + pi / 2 * i / self.NR), yr + rr + rr * sin(1.5 * pi + pi / 2 * i / self.NR))
                for i in range(self.NR)]
        pts += [(hw, yr + rr + (yc - yr - rr) * i / self.NS) for i in range(self.NS)]
        pts += [(a + rf * cos(pi / 2 * i / self.NC), yc + rf * sin(pi / 2 * i / self.NC)) for i in range(self.NC)]
        return [V((x, y, z)) for x, y in pts]


def slab(p, fn, mat, off, thick, nu=1, nv=1):
    """A closed panel on a surface: fn(u, v, d) is the surface point at (u, v) in [0, 1]^2 moved d along the
    normal; the outer face at d = off, the inner at off - thick (a door skin, a lens, the windscreen)."""
    g = [(i / nu, j / nv) for i in range(nu + 1) for j in range(nv + 1)]
    vs = [fn(u, v, off) for u, v in g] + [fn(u, v, off - thick) for u, v in g]
    n = len(g)

    def ix(i, j):
        return i * (nv + 1) + j
    faces = []
    for i in range(nu):
        for j in range(nv):
            q = (ix(i, j), ix(i + 1, j), ix(i + 1, j + 1), ix(i, j + 1))
            faces += [q, tuple(n + k for k in reversed(q))]
    rim = [ix(i, 0) for i in range(nu)] + [ix(nu, j) for j in range(nv)] + \
          [ix(i, nv) for i in range(nu, 0, -1)] + [ix(0, j) for j in range(nv, 0, -1)]
    for k, a in enumerate(rim):
        b = rim[(k + 1) % len(rim)]
        faces.append((b, a, n + a, n + b))
    p.add(vs, faces, mat)


def on_front(sh, x0, x1, z0, z1):
    return lambda u, v, d: sh.front(x0 + (x1 - x0) * u, z0 + (z1 - z0) * v, d)


def on_side(sh, s, y0, y1, z0, z1):
    """Side patch; y0 / y1 may be functions of z (a door edge following the windscreen corner)."""
    def f(u, v, d):
        z = z0 + (z1 - z0) * v
        a = y0(z) if callable(y0) else y0
        b = y1(z) if callable(y1) else y1
        return sh.side(s, a + (b - a) * u, z, d)
    return f


def horseshoe(R=0.42, throat=0.045, horn=0.20, n=22):
    """Fifth-wheel plate outline (x, y) about its centre: a disc with the V throat opening to the rear (-y)."""
    yh = -sqrt(R * R - horn * horn)
    a0, a1 = atan2(yh, horn), atan2(yh, -horn) + 2 * pi
    pts = [(R * cos(a0 + (a1 - a0) * k / n), R * sin(a0 + (a1 - a0) * k / n)) for k in range(n + 1)]
    pts += [(throat * cos(pi - pi * k / 6), throat * sin(pi - pi * k / 6)) for k in range(7)]
    return pts


def tractor_wheel(p, s, kind):
    """315/70 R22.5 on a 22.5 x 9.00 disc wheel at the origin, axle along X, outer face towards s * X.
    kind 'front' (dished disc, hub cap), 'outer' (rear outer twin: deep dish towards the twin joint), 'inner'
    (rear inner twin, hidden: no nuts)."""
    h, r = 0.1575, TWR
    tyre = [(-0.80, 0.300), (-0.93, 0.335), (-1.0, 0.41), (-0.94, 0.474), (-0.74, r - 0.004),
            (-0.40, r), (0.40, r), (0.74, r - 0.004), (0.94, 0.474), (1.0, 0.41), (0.93, 0.335), (0.80, 0.300)]
    back = [(-0.40, 0.0), (-0.40, 0.15), (-0.62, 0.25), (-0.74, 0.282)]
    if kind == 'front':
        face = [(0.74, 0.288), (0.60, 0.272), (0.30, 0.245), (0.22, 0.225), (0.22, 0.135), (0.40, 0.125),
                (0.48, 0.095), (0.70, 0.075), (0.74, 0.0)]
    elif kind == 'outer':
        face = [(0.74, 0.288), (0.50, 0.270), (-0.20, 0.250), (-0.30, 0.225), (-0.30, 0.135), (-0.08, 0.125),
                (-0.02, 0.09), (0.05, 0.0)]
    else:
        face = [(0.74, 0.288), (0.40, 0.265), (0.10, 0.20), (0.10, 0.0)]
    prof = back + tyre + face
    mats = ['Alu'] * (len(back)) + ['TractorTire'] * (len(tyre) - 1) + ['Alu'] * len(face)
    p.lathe([(s * t * h, rr) for t, rr in prof], 20 if kind != 'inner' else 16, 'Alu', axis='X',
            mats=mats[:len(prof) - 1], cap0=False, cap1=False)
    if kind == 'inner':
        return
    disc = 0.22 if kind == 'front' else -0.30
    hub = 0.40 if kind == 'front' else -0.08
    with p.no_bevel():
        for k in range(10):                                            # nuts on the 225 mm pitch circle
            a = 2 * pi * (k + 0.5) / 10
            c = V((0, 0.1125 * cos(a), 0.1125 * sin(a)))
            p.cylinder(c + V((s * hub * h, 0, 0)), c + V((s * (hub * h + 0.022), 0, 0)), 0.016, 'Trim', n=6)
        for k in range(10):                                            # hand holes in the disc
            a = 2 * pi * k / 10
            c = V((0, 0.185 * cos(a), 0.185 * sin(a)))
            p.cylinder(c + V((s * (disc * h - 0.004), 0, 0)), c + V((s * (disc * h + 0.0015), 0, 0)), 0.026,
                       'Black', n=6)
        if kind == 'front':                                            # hub cap
            p.cylinder(V((s * 0.70 * h, 0, 0)), V((s * 0.78 * h, 0, 0)), 0.07, 'Trim', n=12)


def build_tractor():
    cab, bump = Shell(CAB_ROWS), Shell(BUMPER_ROWS, rr=0.005)
    SIDES = (1, -1)

    def door_front(z):
        return min(2.44, cab.corner_y(z) - 0.015)

    def shell(p):
        p.loft([cab.ring(r[0]) for r in CAB_ROWS], 'White')

    def panels(p):
        """Door skins, the tilting front flap and the locker hatch: proud of the shell, so the seams read."""
        slab(p, on_front(cab, -0.98, 0.98, 1.18, 2.02), 'White', 0.004, 0.014, nu=6, nv=3)
        for s in SIDES:
            slab(p, on_side(cab, s, 1.50, door_front, 1.14, 2.99), 'White', 0.004, 0.014, nu=3, nv=5)
            slab(p, on_side(cab, s, 0.72, 1.38, 1.24, 1.74), 'White', 0.004, 0.014, nu=2, nv=2)
            slab(p, on_side(cab, s, 1.62, 1.84, 1.975, 2.025), 'Black', 0.016, 0.02)       # door handle
            slab(p, on_side(cab, s, 0.98, 1.12, 1.30, 1.34), 'Black', 0.014, 0.02)         # locker handle

    def glass(p):
        slab(p, on_front(cab, -1.00, 1.00, 2.07, 2.975), 'Black', 0.006, 0.012, nu=6, nv=2)
        slab(p, on_front(cab, -0.94, 0.94, 2.12, 2.93), 'Glass', 0.010, 0.012, nu=6, nv=2)
        for s in SIDES:
            slab(p, on_side(cab, s, 1.56, lambda z: door_front(z) - 0.035, 2.16, 2.94), 'Black', 0.008, 0.008,
                 nu=1, nv=3)
            slab(p, on_side(cab, s, 1.60, lambda z: door_front(z) - 0.07, 2.20, 2.90), 'Glass', 0.012, 0.01,
                 nu=1, nv=3)
        with p.no_bevel():                                              # wipers parked on the screen base
            for x0, x1 in ((0.05, 0.86), (-0.86, -0.05)):
                slab(p, on_front(cab, x0, x1, 2.125, 2.145), 'Black', 0.026, 0.014, nu=4)

    def bumper(p):
        """Bumper (body colour above a graphite valance and a black lip) and the grille opening."""
        rings = [bump.ring(r[0]) for r in BUMPER_ROWS]
        p.loft(rings, 'White', band_mats=['Black', 'Chassis', 'White', 'White', 'White'])
        slab(p, on_front(cab, -0.88, 0.88, 1.22, 1.92), 'Black', 0.010, 0.012, nu=4)        # grille back
        for x0, x1, z0, z1 in ((-0.88, 0.88, 1.90, 1.945), (-0.88, 0.88, 1.185, 1.23),
                               (0.84, 0.885, 1.22, 1.92), (-0.885, -0.84, 1.22, 1.92)):    # grille frame
            slab(p, on_front(cab, x0, x1, z0, z1), 'Chassis', 0.040, 0.034, nu=4 if x1 - x0 > 1 else 1)
        for s in SIDES:                                     # corner air deflectors, wrapping round the cab corners
            slab(p, on_front(cab, s * 0.95, s * 1.235, 1.20, 2.00), 'Chassis', 0.022, 0.022, nu=5, nv=2)

    def lamps(p):
        """Grille slats, head / fog / indicator lamps in their housings, the plate, the lower intake."""
        for zc in (1.31, 1.41, 1.51, 1.61, 1.71, 1.81):                                   # grille slats
            slab(p, on_front(cab, -0.84, 0.84, zc - 0.024, zc + 0.024), 'Trim', 0.036, 0.026, nu=4)
        for s in SIDES:                                                                   # headlamp units
            slab(p, on_front(bump, s * 0.56, s * 1.02, 0.865, 1.065), 'Black', 0.002, 0.012, nu=2)
            for x0, x1, z0, z1 in ((0.54, 1.04, 1.065, 1.085), (0.54, 1.04, 0.845, 0.865),
                                   (0.54, 0.56, 0.865, 1.065), (1.02, 1.04, 0.865, 1.065)):
                slab(p, on_front(bump, s * x0, s * x1, z0, z1), 'Chassis', 0.030, 0.030)
            with p.no_bevel():
                for xc in (0.67, 0.81):
                    c0, c1 = bump.front(s * xc, 0.955, 0.0), bump.front(s * xc, 0.955, 0.016)
                    p.cylinder(c0, c1, 0.052, 'Chrome', n=12)
                    p.cylinder(c0, bump.front(s * xc, 0.955, 0.021), 0.040, 'LensW', n=12)
                slab(p, on_front(bump, s * 0.58, s * 0.995, 1.036, 1.054), 'LensW', 0.020, 0.016, nu=2)   # DRL
                slab(p, on_front(bump, s * 0.925, s * 1.0, 0.875, 1.025), 'LensA', 0.020, 0.016)        # indicator
                c = bump.front(s * 0.82, 0.60, 0.0)                                       # fog lamp
                ring_pts = [c + V((0.062 * cos(2 * pi * k / 10), 0.0, 0.062 * sin(2 * pi * k / 10)))
                            for k in range(10)]
                p.sweep(ring_pts, rrect(0.022, 0.028, 0.006, 1), 'Black', closed=True, side=(0, 1, 0))
                p.cylinder(c - V((0, 0.01, 0)), c + V((0, 0.008, 0)), 0.052, 'LensW', n=10)
        slab(p, on_front(bump, -0.50, 0.50, 0.66, 0.80), 'Black', 0.003, 0.012, nu=4)    # lower intake
        with p.no_bevel():
            for zc in (0.69, 0.73, 0.77):
                slab(p, on_front(bump, -0.48, 0.48, zc - 0.009, zc + 0.009), 'Chassis', 0.016, 0.016, nu=4)
            slab(p, on_front(bump, -0.28, 0.28, 0.49, 0.62), 'Black', 0.008, 0.012, nu=2)     # plate holder
            slab(p, on_front(bump, -0.26, 0.26, 0.50, 0.61), 'Plate', 0.013, 0.008, nu=2)

    def roof(p):
        visor = [cab.front(-1.0 + 2.0 * i / 10, 3.02) for i in range(11)]                 # sun visor
        sec = [(-0.03, 0.055), (0.10, 0.038), (0.19, 0.008), (0.20, -0.010), (0.16, -0.024), (-0.03, -0.012)]
        p.sweep(visor, sec, 'White', side=(0, 1, 0),
                scales=[(0.55, 0.6), (0.85, 0.85)] + [1.0] * 7 + [(0.85, 0.85), (0.55, 0.6)])
        for xc in (-0.62, -0.21, 0.21, 0.62):                                             # clearance lamps
            c = cab.front(xc, 3.02) + V((0, 0.10, 0.045))
            p.box(c, (0.08, 0.035, 0.016), 'LensA')
        rings = []
        for y, hw, zt in DEFLECTOR:
            hgt = zt - 3.24
            r = min(0.16, hgt / 2 - 0.002)
            rings.append([V((u, y, 3.24 + hgt / 2 + v)) for u, v in rrect(2 * hw, hgt, r, 3, radii=(r, r, 0.001, 0.001))])
        p.loft(rings, 'White')
        prof = fillet_closed([(0.64, 1.40), (0.64, 3.84), (0.36, 3.84), (0.22, 3.62), (0.20, 1.62), (0.30, 1.40)],
                             [0.0, 0.03, 0.10, 0.15, 0.08, 0.05])
        for s in SIDES:                                                                   # side fairings
            p.extrude(prof, 'X', s * 1.165, s * 1.198, 'White')
        p.box((1.205, 0.43, 3.30), (0.012, 0.28, 0.52), 'Black')                          # air intake, right
        for k in range(8):
            p.box((1.214, 0.43, 3.08 + k * 0.062), (0.02, 0.27, 0.026), 'Chassis')

    def arches(p):
        """Step wells, wheel-arch liners, mudguards, mudflaps, grab handles."""
        for s in SIDES:
            for y0, y1 in ((2.47, 2.50), (2.08, 2.11)):
                bx(p, s * 0.93, s * 1.235, y0, y1, 0.42, 1.12, 'Black')
            bx(p, s * 0.93, s * 0.96, 2.11, 2.47, 0.42, 1.12, 'Black')
            for z in (0.50, 0.82):
                bx(p, s * 0.96, s * 1.225, 2.11, 2.47, z, z + 0.03, 'Deck')
            for yc, a0, a1 in ((Y_FA, 0.44, pi - 0.44), (Y_RA, 0.26, pi - 0.26)):          # arch liners, mudguards
                path = [V((0, yc + 0.585 * cos(a0 + (a1 - a0) * k / 10), TWR + 0.585 * sin(a0 + (a1 - a0) * k / 10)))
                        for k in range(11)]
                xc, w = (s * 1.045, 0.40) if yc == Y_FA else (s * 0.895, 0.76)
                with p.no_bevel():
                    p.sweep([q + V((xc, 0, 0)) for q in path], rrect(w, 0.022, 0.008, 1), 'Black', side=(1, 0, 0))
                    p.sweep([V((s * (abs(xc) + w / 2 - 0.01), q.y, q.z)) + (q - V((0, yc, TWR))).normalized() * 0.02
                             for q in path], rrect(0.02, 0.07, 0.008, 1), 'Black', side=(1, 0, 0))   # rolled lip
            bx(p, s * 0.86, s * 1.20, 0.975, 0.99, 0.30, 0.78, 'Rubber')                        # front mudflap
            bx(p, s * 0.52, s * 1.26, -2.80, -2.785, 0.24, 0.80, 'Rubber')                     # rear mudflap
            for yy in (Y_RA - 0.35, Y_RA + 0.35):                                              # mudguard stays
                bx(p, s * 0.48, s * 0.62, yy - 0.02, yy + 0.02, 0.92, 1.06, 'Chassis')

    def hardware(p):
        """Thin parts that decimation would collapse into long slivers (gone at LOD2): grab handles, mirror arms,
        the side repeaters."""
        for s in SIDES:
            bx(p, s * 1.235, s * 1.242, 2.475, 2.495, 0.96, 1.06, 'LensA')                 # side repeater
            for yy, z0, z1 in ((1.44, 1.42, 2.36), (2.47, 1.30, 2.20)):                    # grab handles
                path = [cab.side(s, yy, z0, 0.0), cab.side(s, yy, z0 + 0.04, 0.045),
                        cab.side(s, yy, z1 - 0.04, 0.045), cab.side(s, yy, z1, 0.0)]
                p.sweep(K.fillet(path, 0.03, 2), K.circle(0.014, 6), 'Trim')
            root = cab.side(s, 2.30, 2.96, -0.01)                                         # mirror arms
            arm = [root, V((s * 1.30, 2.50, 3.05)), V((s * 1.38, 2.64, 3.03)), V((s * 1.39, 2.66, 2.88))]
            low = [cab.side(s, 2.30, 2.30, -0.01), V((s * 1.32, 2.58, 2.30)), V((s * 1.37, 2.66, 2.33))]
            p.sweep(K.fillet(arm, 0.05, 3), K.circle(0.017, 8), 'Black')
            p.sweep(K.fillet(low, 0.04, 3), K.circle(0.014, 8), 'Black')
        top = cab.front(0.92, 3.24, -0.02)                                              # kerb mirror arm
        p.sweep(K.fillet([top, top + V((0.05, 0.12, 0.05)), V((1.03, 2.76, 3.29))], 0.04, 3),
                K.circle(0.014, 8), 'Black')

    def mirrors(p):
        def housing(cx, y0, zc, w, hgt):
            """Mirror housing: a domed shell whose rim stands proud of the recessed glass (faces -Y)."""
            rings = [[V((cx + u * k, y0 + dy, zc + v * k)) for u, v in rrect(w, hgt, 0.04, 2)]
                     for dy, k in ((0.014, 0.88), (0.0, 1.0), (0.06, 1.0), (0.095, 0.86), (0.115, 0.55))]
            p.loft(rings, 'Chassis')
            p.box((cx, y0 + 0.010, zc), (w * 0.86, 0.006, hgt - w * 0.14), 'Mirror')

        for s in SIDES:
            housing(s * 1.39, 2.60, 2.70, 0.18, 0.40)                                     # main mirror
            housing(s * 1.39, 2.60, 2.31, 0.18, 0.21)                                     # wide-angle mirror
        housing(1.03, 2.70, 3.21, 0.16, 0.13)                                           # kerb mirror (right)

    def chassis(p):
        rail = [(2.50, RAIL[2]), (2.50, RAIL[3]), (Y_TAIL + 0.03, RAIL[3]), (Y_TAIL + 0.03, 0.86),
                (Y_TAIL + 0.25, RAIL[2])]
        for s in SIDES:
            p.extrude(rail, 'X', s * RAIL[0], s * RAIL[1], 'Chassis')
        bx(p, -0.40, 0.40, 0.70, 2.40, 0.50, 1.10, 'Chassis')                              # engine
        bx(p, -0.86, 0.86, Y_FA - 0.05, Y_FA + 0.05, 0.40, 0.50, 'Chassis')                # front axle beam
        p.cylinder((-0.95, Y_RA, TWR), (0.95, Y_RA, TWR), 0.075, 'Chassis', n=12)           # rear axle
        p.sphere((0, Y_RA + 0.06, TWR - 0.01), 0.21, 'Chassis', u=12, v=6, scale=(0.9, 1.0, 0.85))
        for s in SIDES:
            bx(p, s * 0.42, s * 0.52, Y_RA - 0.47, Y_RA + 0.70, 0.44, 0.54, 'DarkSteel')   # trailing arms
            p.cylinder((s * 0.47, Y_RA - 0.45, 0.54), (s * 0.47, Y_RA - 0.45, RAIL[2]), 0.12, 'Rubber', n=10)
        bx(p, -0.62, 0.62, -0.85, 0.50, RAIL[3], RAIL[3] + 0.03, 'Deck')                   # catwalk
        bx(p, -1.12, 1.12, Y_TAIL - 0.01, Y_TAIL + 0.05, 0.66, 0.78, 'Chassis')            # rear lamp bar

    def chassis_detail(p):
        """Cross members, driveline, springs and dampers, rear lamps, reflectors and the plate (gone at LOD2)."""
        for yy in (2.40, 1.00, -0.60, -1.30, -2.80):
            bx(p, -RAIL[0], RAIL[0], yy - 0.04, yy + 0.04, 0.74, 0.94, 'Chassis')
        bx(p, -0.24, 0.24, -0.10, 0.70, 0.58, 0.95, 'Chassis')                             # gearbox
        p.cylinder((0, -0.10, 0.70), (0, Y_RA + 0.25, 0.56), 0.055, 'DarkSteel', n=10)      # propeller shaft
        for s in SIDES:
            bx(p, s * 0.38, s * 0.48, 0.95, 2.15, 0.60, 0.68, 'DarkSteel')                 # front springs
            p.cylinder((s * 0.56, Y_FA + 0.12, 0.48), (s * 0.52, Y_FA + 0.22, 0.90), 0.03, 'DarkSteel', n=8)
            p.cylinder((s * 0.56, Y_RA + 0.18, 0.50), (s * 0.50, Y_RA + 0.30, 0.92), 0.03, 'DarkSteel', n=8)
        for s in SIDES:
            bx(p, s * 0.70, s * 1.12, Y_TAIL - 0.03, Y_TAIL - 0.01, 0.64, 0.80, 'Black')
            for x0, x1, z0, z1 in ((0.70, 1.12, 0.785, 0.80), (0.70, 1.12, 0.64, 0.655),
                                   (0.70, 0.715, 0.64, 0.80), (1.105, 1.12, 0.64, 0.80)):
                bx(p, s * x0, s * x1, Y_TAIL - 0.045, Y_TAIL - 0.03, z0, z1, 'Black')     # lamp rim
            for x0, x1, m in ((0.725, 0.88, 'LensR'), (0.89, 0.95, 'LensW'), (0.96, 1.095, 'LensA')):
                bx(p, s * x0, s * x1, Y_TAIL - 0.038, Y_TAIL - 0.03, 0.665, 0.775, m)
            bx(p, s * 1.12, s * 1.126, Y_TAIL + 0.0, Y_TAIL + 0.05, 0.68, 0.76, 'LensA')   # side marker
            bx(p, s * 0.30, s * 0.42, Y_TAIL - 0.016, Y_TAIL - 0.01, 0.56, 0.62, 'LensR')  # reflector
        bx(p, -0.64, -0.08, Y_TAIL + 0.01, Y_TAIL + 0.03, 0.47, 0.66, 'Black')              # rear plate
        bx(p, -0.62, -0.10, Y_TAIL + 0.002, Y_TAIL + 0.01, 0.49, 0.60, 'Plate')

    def coupling(p):
        """Fifth wheel: horseshoe plate (top = the coupling plane), jaw, pedestals, mounting angles, handle."""
        out = [(x, FW[1] + y) for x, y in horseshoe()]
        p.extrude(out, 'Z', FW[2] - 0.05, FW[2], 'DarkSteel')
        bx(p, -0.05, 0.05, FW[1] - 0.08, FW[1] + 0.04, FW[2] - 0.09, FW[2] - 0.05, 'DarkSteel')   # jaw
        bx(p, -0.52, 0.52, FW[1] - 0.20, FW[1] + 0.20, RAIL[3], RAIL[3] + 0.02, 'Chassis')       # mounting plate
        for s in SIDES:
            bx(p, s * 0.24, s * 0.36, FW[1] - 0.12, FW[1] + 0.12, RAIL[3] + 0.02, FW[2] - 0.05, 'Chassis')
            bx(p, s * 0.48, s * 0.52, FW[1] - 0.35, FW[1] + 0.35, 0.86, RAIL[3], 'Chassis')
            p.cylinder((s * 0.22, FW[1], FW[2] - 0.075), (s * 0.38, FW[1], FW[2] - 0.075), 0.03, 'DarkSteel', n=10)
        with p.no_bevel():
            p.sweep(K.fillet([V((-0.30, FW[1] - 0.06, FW[2] - 0.07)), V((-0.56, FW[1] - 0.06, FW[2] - 0.07)),
                              V((-0.60, FW[1] - 0.12, FW[2] - 0.10))], 0.04, 3), K.circle(0.012, 8), 'Chassis')
            p.cylinder((-0.60, FW[1] - 0.12, FW[2] - 0.10), (-0.60, FW[1] - 0.24, FW[2] - 0.10), 0.02, 'Black', n=10)

    def tanks(p):
        d_prof = fillet_closed([(-0.60, 0.52), (-1.20, 0.52), (-1.20, 1.10), (-0.60, 1.10)], [0.02, 0.20, 0.20, 0.02])
        p.extrude(d_prof, 'Y', -0.72, 0.42, 'Alu')                                       # fuel tank, left
        strap = fillet_closed([(-0.59, 0.512), (-1.208, 0.512), (-1.208, 1.108), (-0.59, 1.108)],
                              [0.02, 0.205, 0.205, 0.02])
        for yy in (-0.42, 0.12):
            p.extrude(strap, 'Y', yy - 0.025, yy + 0.025, 'Chassis')
            bx(p, -0.60, -0.48, yy - 0.03, yy + 0.03, 0.80, RAIL[3], 'Chassis')
        p.cylinder((-1.02, 0.30, 1.09), (-1.02, 0.30, 1.135), 0.05, 'Chassis', n=14)        # filler cap
        p.extrude(fillet_closed([(-0.60, 0.58), (-1.16, 0.58), (-1.16, 1.02), (-0.60, 1.02)], 0.06), 'Y',
                  -1.38, -0.86, 'AdBlue')
        p.cylinder((-1.00, -1.05, 1.01), (-1.00, -1.05, 1.06), 0.04, 'CapBlue', n=12)
        p.extrude(fillet_closed([(0.55, 0.55), (1.19, 0.55), (1.19, 1.10), (0.55, 1.10)], 0.08), 'Y',
                  -1.00, 0.32, 'DarkSteel')                                             # exhaust after-treatment
        bx(p, 1.19, 1.205, -0.92, 0.24, 0.62, 1.03, 'Alu')                                # heat shield
        p.cylinder((0.92, -1.00, 0.62), (0.92, -1.12, 0.42), 0.05, 'DarkSteel', n=12)     # tail pipe
        bx(p, 0.55, 1.12, -1.50, -1.06, 0.62, 1.02, 'Chassis')                            # battery box
        bx(p, 0.56, 1.11, -1.49, -1.07, 1.02, 1.04, 'Black')

    def coils(p):
        """Coil holder behind the cab with the air (red supply, yellow control) and electric coils."""
        p.cylinder((0, 0.42, RAIL[3]), (0, 0.42, 2.36), 0.03, 'Chassis', n=10)
        p.cylinder((0, 0.42, 2.34), (0, 0.24, 2.34), 0.022, 'Chassis', n=10)
        p.cylinder((-0.45, 0.24, 2.34), (0.42, 0.24, 2.34), 0.02, 'Chassis', n=10)
        bx(p, -0.45, 0.35, 0.52, 0.548, 1.32, 1.48, 'Chassis')                            # dummy couplings
        for xc, m, rw in ((-0.32, 'CoilRed', 0.009), (-0.06, 'CoilYellow', 0.009), (0.22, 'Black', 0.011)):
            R, z0, z1, turns, per = 0.085, 2.28, 1.42, 7, 10
            n = turns * per
            hel = [V((xc + R * cos(2 * pi * k / per), 0.24 + R * sin(2 * pi * k / per), z0 - (z0 - z1) * k / n))
                   for k in range(n + 1)]
            p.sweep(hel, K.circle(rw, 4), m)
            p.cylinder((xc, 0.24, 2.34), hel[0], rw, m, n=4)
            p.sweep([hel[-1], V((xc, 0.40, 1.40)), V((xc, 0.47, 1.40))], K.circle(rw, 4), m)
            if m == 'Black':
                p.cylinder((xc, 0.46, 1.40), (xc, 0.52, 1.40), 0.035, 'Black', n=10)
            else:
                p.box((xc, 0.49, 1.40), (0.07, 0.05, 0.09), m)

    W = {'TU_Cab': 0.7, 'TU_Panels': 0.7, 'TU_Glass': 0.6, 'TU_Bumper': 0.75, 'TU_Lamps': 1.2, 'TU_Roof': 0.65,
         'TU_Arches': 0.6, 'TU_Hardware': 1.0, 'TU_Mirrors': 1.0, 'TU_Chassis': 0.45, 'TU_Detail': 0.8,
         'TU_Coupling': 0.8, 'TU_Tanks': 0.55, 'TU_Coils': 0.9}
    builders = [('TU_Cab', shell, 0.012, 2), ('TU_Panels', panels, 0.004, 1), ('TU_Glass', glass, 0.002, 1),
                ('TU_Bumper', bumper, 0.006, 1), ('TU_Lamps', lamps, 0.003, 1), ('TU_Roof', roof, 0.008, 1),
                ('TU_Arches', arches, 0.004, 1), ('TU_Hardware', hardware, 0.0, 1), ('TU_Mirrors', mirrors, 0.004, 1),
                ('TU_Chassis', chassis, 0.005, 1), ('TU_Detail', chassis_detail, 0.003, 1),
                ('TU_Coupling', coupling, 0.006, 1), ('TU_Tanks', tanks, 0.006, 1), ('TU_Coils', coils, 0.0, 1)]
    parts = [mk(n, fn, bev, seg, weight=W[n]) for n, fn, bev, seg in builders]
    # LOD1 / LOD2 decimation per part; None drops the part.  LOD2 (one renderer, far away) keeps the volumes,
    # the glass and the mirror housings; the thin hardware (handles, arms, repeaters: decimated, they collapse into
    # slivers), the lamp detail, the seams and the coils go.
    plan = {'TU_Cab': (0.5, 0.35), 'TU_Panels': (0.4, None), 'TU_Glass': (0.5, 0.3), 'TU_Bumper': (0.4, 0.18),
            'TU_Lamps': (0.25, None), 'TU_Roof': (0.35, 0.15), 'TU_Arches': (0.25, 0.08), 'TU_Hardware': (0.4, None),
            'TU_Mirrors': (0.3, 0.25), 'TU_Chassis': (0.25, 0.06), 'TU_Detail': (0.3, None),
            'TU_Coupling': (0.3, None), 'TU_Tanks': (0.3, 0.08), 'TU_Coils': (0.15, None)}
    nodes, pivots, parents, merge = {None: parts}, {}, {}, []
    for side, sx in (('L', -1), ('R', 1)):
        n = f'Wheel_F{side}'
        nodes[n] = [mk(f'TU_{n}', lambda p, s=sx: tractor_wheel(p, s, 'front'), 0.0, weight=0.45,
                       loc=(sx * X_FA, Y_FA, TWR))]
        pivots[n] = (sx * X_FA, Y_FA, TWR)
        parents[n] = f'Steer_F{side}'
        plan[f'TU_{n}'] = (0.25, 0.05)
        merge.append(n)
    rw = []
    for tag, x, kind in (('LO', -X_RO, 'outer'), ('LI', -X_RI, 'inner'), ('RI', X_RI, 'inner'), ('RO', X_RO, 'outer')):
        rw.append(mk(f'TU_Wheel_{tag}', lambda p, s=(1 if x > 0 else -1), k=kind: tractor_wheel(p, s, k), 0.0,
                     weight=0.45 if kind == 'outer' else 0.25, loc=(x, Y_RA, TWR)))
        plan[rw[-1].name] = (0.25, 0.05) if kind == 'outer' else (0.25, None)
    nodes['Axle_R'] = rw
    pivots['Axle_R'] = (0, Y_RA, TWR)
    merge.append('Axle_R')
    sockets = {'Steer_FL': (-X_FA, Y_FA, TWR), 'Steer_FR': (X_FA, Y_FA, TWR), 'FifthWheel': FW}
    return TT.Vehicle('TractorUnit', nodes, pivots, parents, sockets, plan, merge)


# =============================================================================
# main
# =============================================================================

def preview_renders(units, quick):
    scene = bpy.context.scene
    by = {u.name: u for u in units}
    for u in units:
        for o in [u.piece.root] + list(u.piece.root.children_recursive):
            o.hide_render = True
    KM.studio(scene, k=4.0, floor=200)
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'truck_{n}.png')         # noqa: E731
    T = Matrix.Translation
    pal = TT.load_unit_mesh('PalletLoad_Cartons') if hasattr(TT, 'load_unit_mesh') else None
    R180 = Matrix.Rotation(pi, 4, 'Z')

    def rig(coll, level):
        tr = by['SemiTrailer']
        tu = by['TractorUnit']
        base_tr = Matrix.Identity(4)
        KM.place(tr.piece, base_tr, coll, level)
        kp = V(tr.auth_sockets['KingPin'])
        fw = V(tu.auth_sockets['FifthWheel'])
        KM.place(tu.piece, T(kp - fw), coll, level)
        if pal:
            for k in range(8):
                for xx in (-0.41, 0.41):
                    c = pal.copy()
                    coll.objects.link(c)
                    c.parent = None
                    c.matrix_world = T((xx, 6.0 - 1.25 - k * 1.25 + 0.6, DECK)) @ Matrix.Rotation(pi / 2, 4, 'Z') @ R180
    coll = K.collection('PreviewTruck')
    rig(coll, 0)
    KM.scale_figure(coll, (3.0, -3.0, 0), 2.0)
    hero = ((11.0, -12.0, 4.5), (0.0, -0.5, 2.0), 30)
    TT._render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    TT._render(scene, KM.camera(scene, 'Cam_Front', (-7.5, 16.0, 3.0), (0.0, 7.0, 1.8), 32), out('front'), res, spp)
    TT._render(scene, KM.camera(scene, 'Cam_Rear', (-6.0, -14.0, 2.5), (0.0, -6.0, 1.8), 32), out('rear'), res, spp)
    coll.hide_render = True
    for lvl in (1, 2):
        c = K.collection(f'PreviewTruck_LOD{lvl}')
        rig(c, lvl)
        TT._render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 625), spp)
        c.hide_render = True


def flatbed_renders(u, quick):
    """previews/flatbed_*.png: the exported FlatbedTrailer with the baked textures (authored frame, front on +Y)."""
    scene = bpy.context.scene
    for o in u.piece.root.children_recursive:
        o.hide_render = True
    KM.studio(scene, k=4.0, floor=200)
    # Unity culls back faces, Cycles does not: an open mesh shows as a hole here too
    mat = u.piece.meshes[None][0].data.materials[0]
    nt = mat.node_tree
    out_node = next(n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL')
    shaded = out_node.inputs['Surface'].links[0].from_socket
    mix, clear, geo = (nt.nodes.new(t) for t in ('ShaderNodeMixShader', 'ShaderNodeBsdfTransparent',
                                                 'ShaderNodeNewGeometry'))
    nt.links.new(geo.outputs['Backfacing'], mix.inputs[0])
    nt.links.new(shaded, mix.inputs[1])
    nt.links.new(clear.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out_node.inputs['Surface'])
    colls = []
    for lvl in range(3):
        coll = K.collection(f'PreviewFlatbed_LOD{lvl}')
        KM.place(u.piece, Matrix.Identity(4), coll, lvl)
        coll.hide_render = lvl > 0
        colls.append(coll)
    KM.scale_figure(colls[0], (2.6, -3.0, 0), 2.0)
    spp, res = (32, (1000, 625)) if quick else (96, (1600, 1000))
    hero = ((10.0, -11.5, 5.0), (0.0, 0.0, 1.0), 30)
    views = [('hero', *hero), ('side', (30.0, 0.0, 1.4), (0.0, 0.0, 1.4), 35, 15.5),
             ('top', (0.01, 0.0, 30.0), (0.0, 0.0, 0.0), 35, 15.5),
             ('headboard_back', (2.6, 2.2, 3.4), (0.0, 6.8, 1.7), 28),
             ('headboard_front', (-3.6, 11.0, 2.6), (0.0, 6.6, 1.5), 32),
             ('rear', (-3.4, -11.2, 2.4), (0.0, -6.6, 1.0), 32),
             ('underside', (3.2, 9.6, 0.25), (0.0, 5.6, 1.2), 28)]
    for name, *view in views:
        TT._render(scene, KM.camera(scene, f'Cam_{name}', *view), os.path.join(PREVIEW_DIR, f'flatbed_{name}.png'),
                   res, spp)
    for lvl in (1, 2):
        colls[lvl - 1].hide_render, colls[lvl].hide_render = True, False
        for tag, view in (('', hero), ('_front', ((-7.0, 13.5, 3.6), (0.0, 3.0, 1.0), 32))):
            TT._render(scene, KM.camera(scene, f'Cam_LOD{lvl}{tag}', *view),
                       os.path.join(PREVIEW_DIR, f'flatbed_lod{lvl}{tag}.png'), (1000, 625), spp)


def _levels(u):
    """[[LOD0 meshes], [LOD1], [LOD2]] of a unit after TT.build_lods."""
    ms = u.piece.meshes
    return [[m[lvl] for m in ms.values() if len(m) > lvl] for lvl in range(3)]


def look(args):
    """--look: LODs with the source materials, the spec check (specs/TractorUnit.json, specs/SemiTrailer_DoorsOpen.json,
    specs/FlatbedTrailer.json) and three contact sheets: the tractor unit, with the trailer coupled in one tile, the
    doors-open trailer and the flatbed; no bake."""
    tr, tu = build_trailer(), build_tractor()
    to, tf = doors_open(tr), flatbed(tr)
    bpy.context.view_layer.update()
    cab = next(p for p in tu.parts if p.name == 'TU_Cab')
    clo, chi = L.bounds([cab])
    info = ['LOD0 triangles per part: ' + ', '.join(f'{p.name[3:]} {K.tri_count(p)}' for p in tu.parts)]
    TT.build_lods([tr, tu, to, tf])
    bpy.context.view_layer.update()
    lv, lt, lo_ = _levels(tu), _levels(tr), _levels(to)
    lo, hi = L.bounds(lv[0])
    s = tu.auth_sockets
    values = {'overall_length': float(hi[1] - lo[1]), 'width_over_mirrors': float(hi[0] - lo[0]),
              'width_over_cab': float(chi[0] - clo[0]), 'highest_point': float(hi[2]),
              'wheelbase': float(s['Steer_FL'][1] - tu.piece.pivots['Axle_R'][1]),
              'fifth_wheel_height': float(s['FifthWheel'][2]),
              'fifth_wheel_lead': float(s['FifthWheel'][1] - tu.piece.pivots['Axle_R'][1]),
              'front_overhang': float(hi[1] - s['Steer_FL'][1]),
              'wheel_radius': float(s['Steer_FL'][2])}
    ok = L.check('TractorUnit', {'TractorUnit': lv}, s, values, info=info)
    L.check('SemiTrailer', {'SemiTrailer': lt}, tr.auth_sockets, turn=180)
    dlo, dhi = L.bounds(lo_[0])
    ok &= L.check('SemiTrailer_DoorsOpen', {'SemiTrailer_DoorsOpen': lo_}, to.auth_sockets,
                  {'deck_height': float(to.auth_sockets['Deck'][2]), 'width_over_doors': float(dhi[0] - dlo[0]),
                   'length': float(dhi[1] - dlo[1])})
    ok &= check_flatbed(tf)
    if args.no_render:
        return ok
    # the trailer coupled (its KingPin on the tractor's FifthWheel); the contact sheet looks at the front from
    # authored -Y, so the kit frame (front +Y) is turned round for it
    R = Matrix.Rotation(pi, 4, 'Z')
    T = Matrix.Translation(V(s['FifthWheel']) - V(tr.auth_sockets['KingPin']))
    for o in [m for lvl in lv for m in lvl]:
        o.matrix_world = R @ o.matrix_world
    for o in [m for lvl in lt for m in lvl]:
        o.matrix_world = R @ T @ o.matrix_world
    bpy.context.view_layer.update()
    extras = [
        dict(name='coupled to the trailer', loc=(10.5, -9.0, 4.2), target=(0.0, 3.5, 1.9), lens=24,
             objs=lv[0] + lt[0]),
        dict(name='front: grille, lamps, bumper', loc=(1.6, -6.2, 1.6), target=(0.0, -2.9, 1.25), lens=40),
        dict(name='rear wall, coils, fifth wheel', loc=(-1.9, 4.4, 3.4), target=(0.0, 1.0, 1.4), lens=30),
        dict(name='rear: lamps, mudguards, bar', loc=(-2.2, 5.6, 1.0), target=(0.0, 2.6, 0.9), lens=32),
        dict(name='side: steps, tank, skirt', loc=(-5.2, -1.0, 1.3), target=(-1.0, 0.2, 1.0), lens=30),
        dict(name='mirror, door, roof', loc=(-4.2, -4.6, 3.6), target=(-1.1, -1.6, 2.6), lens=32),
    ]
    L.contact_sheet('TractorUnit', lv[0], args.out, lods=lv[1:], extras=extras, quick=args.quick)
    # the doors-open trailer, turned round as the tractor (its rear, the open doors, on +Y)
    _clear_preview()
    for o in [m for lvl in lo_ for m in lvl]:
        o.matrix_world = R @ o.matrix_world
    bpy.context.view_layer.update()
    extras = [
        dict(name='rear: doors back against the sides', loc=(5.5, 15.5, 3.2), target=(0.0, 6.0, 2.2), lens=32),
        dict(name='door on the closed-curtain side', loc=(4.2, 8.4, 2.6), target=(1.3, 6.2, 2.4), lens=30),
        dict(name='door on the open side, hinge', loc=(-3.6, 8.6, 1.9), target=(-1.3, 6.4, 2.3), lens=32),
        dict(name='into the load space', loc=(0.6, 11.5, 2.4), target=(0.0, 3.0, 1.9), lens=30),
        dict(name='from above the rear corner', loc=(3.0, 8.6, 5.8), target=(1.2, 6.4, 3.0), lens=35),
    ]
    L.contact_sheet('SemiTrailer_DoorsOpen', lo_[0], os.path.join(args.out, 'semi_trailer_doors_open') if args.out
                    else '', lods=lo_[1:], extras=extras, quick=args.quick)
    _clear_preview()
    lf = _levels(tf)
    for o in [m for lvl in lf for m in lvl]:
        o.matrix_world = R @ o.matrix_world
    bpy.context.view_layer.update()
    extras = [
        dict(name='headboard, from the deck', loc=(2.6, -2.2, 3.4), target=(0.0, -6.8, 1.7), lens=28),
        dict(name='rear: sill and lamps', loc=(3.4, 11.2, 2.4), target=(0.0, 6.6, 1.0), lens=32),
    ]
    L.contact_sheet('FlatbedTrailer', lf[0], os.path.join(args.out, 'flatbed_trailer') if args.out else '',
                    lods=lf[1:], extras=extras, quick=args.quick)
    return ok


def _clear_preview():
    """Remove the studio, the person and the reference of a previous contact sheet (the next sheet builds its own)."""
    for name in ('PreviewProps', 'LookExtras'):
        coll = bpy.data.collections.get(name)
        if coll is not None:
            for o in list(coll.objects):
                bpy.data.objects.remove(o, do_unlink=True)


def export_flatbed(args):
    """--flatbed: FlatbedTrailer.fbx from the shipped atlas, no bake; False (nothing written) on a spec miss."""
    trailer = build_trailer()
    shipped_atlas(trailer)
    u = flatbed(trailer, baked=True)
    for p in trailer.parts:                          # the source of the copies: it would stand in the previews
        bpy.data.objects.remove(p, do_unlink=True)
    TT.build_lods([u])
    bpy.context.view_layer.update()
    if not check_flatbed(u):
        return False
    KM.rotate_to_export([u.piece])
    TT.OUT_DIR = OUT_DIR
    TT.export([u])
    if not args.no_render:
        os.makedirs(PREVIEW_DIR, exist_ok=True)
        flatbed_renders(u, args.quick)
    return True


def main():
    global OUT_DIR, BUILD_DIR, PREVIEW_DIR
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--flatbed', action='store_true', help='only FlatbedTrailer.fbx, from the shipped atlas: no bake')
    args = L.parse(L.add_args(ap))
    if args.baked:
        blend = os.path.join(args.out or BUILD_DIR, f'{PREFIX}.blend')
        for piece in ('TractorUnit', 'SemiTrailer', 'SemiTrailer_DoorsOpen', 'FlatbedTrailer'):
            d = os.path.join(args.out, L.snake(piece)) if args.out else ''
            L.baked_sheet(piece, blend, d, piece=piece, quick=args.quick)
        return
    if args.out:
        OUT_DIR = BUILD_DIR = PREVIEW_DIR = TT.BUILD_DIR = args.out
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
    if args.look:
        ok = look(args)
        print(f'[truck] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    if args.flatbed:
        ok = export_flatbed(args)
        print(f'[truck] flatbed done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    units = [build_trailer(), build_tractor()]
    TT.OUT_DIR, TT.PREFIX, TT.SPACING = OUT_DIR, PREFIX, 20.0
    # Island gap 0.001 (4 px at a 4096 bake, 2 px in the 2048 maps) instead of the tugger kit's 0.0025: the kit has
    # ~3 900 small islands, and the wider gap left three quarters of the atlas empty (tractor 54 -> 78 texels/m).
    TT.GAP = ATLAS_GAP
    TT.bake(units, args.bake, args.save)
    units += [doors_open(units[0], baked=True), flatbed(units[0], baked=True)]    # they share its islands
    TT.build_lods(units)
    pieces = [u.piece for u in units]
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    TT.export(units)
    blend = os.path.join(BUILD_DIR, f'{PREFIX}.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    if not args.no_render:
        preview_renders(units, args.quick)
        bpy.ops.wm.save_as_mainfile(filepath=blend)
    print(f'[truck] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
