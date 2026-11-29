"""
SimuLean kit: pretreatment / e-coat dip station for car bodies on skids (paint shop).  One FBX per piece, one shared
texture set DipTank_*.png and material DipTank.mat.  Generic, no marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/dip_tank.py --
            [--bake 4096] [--save 2048] [--quick] [--cpu] [--no-render] [--look]

Outputs  Assets/SimuLean.Unity/Art/Models/DipTank/<Piece>.fbx (+ DipTank_*.png)
         Tools/Blender/build/DipTank.blend, Tools/Blender/previews/diptank_*.png

Real-world reference: the dip tanks of a car paint shop (pretreatment and cathodic e-coat): a long steel tank about
2.8 m deep that the body dives into along an inclined run and climbs out of at the far end, walkways with gratings
and guard rails along both sides, circulation piping, a hood with extraction over the conveyor.  Here the tank is
sunk into a pit with its rim 0.45 m above the floor, so the bath surface (0.30 m) sits above a scene's floor plane
and a body on the incoming skid line (roller top 0.50 m) slides straight down into it.  The rotational dip seen in
some plants (the body rolled over, roof first) is the view's choice: the model only gives the path.

Frame (kit rules): authored +X = Unity +X, authored +Y = Unity +Z (the run), authored +Z = Unity +Y.  Metres.
Every piece has its pivot on the floor at the tank centre line.  The coordinates below are Unity's (x, y up, z run).

Node contract (what a view or a visual reaction finds by name; flow along local +Z, the kit frame):
    EntrySocket / ExitSocket   on the entry / exit cap: where the skid line meets the run (roller top)
    Path_1 .. Path_n           per piece, in order along the run; the run's path is the pieces' Path_* joined in
                               piece order (entry, modules, exit): level, dive, bath floor, climb, level (a
                               Delay's pathFromSockets sorts them along its entry -> exit line: the same here)
    Roof                       the hood's roof, a part of its own on every piece (hiddenParts "Roof")

Section: tank inside 2.90 m wide (x +-1.45), steel walls 0.08, rim flange to x +-1.70 at y 0.45, inner bottom
y -2.35 (2.80 deep); bath surface y 0.30 (its own material area: dark grey-blue e-coat); walkways 0.90 m wide
(x +-1.70 .. +-2.60) with a grating deck at 0.45 and guard rails (1.10 m) on both edges; hood over the tank:
eaves at 2.62, roof at 3.60, LED light lines under it, an extraction duct (d 0.56) on the roof; a circulation
header (d 0.20) beside the +X walkway with a branch and valve into the tank every module, a smaller header and a
cable tray on the -X side.  The skid seat under the bath is DIP_Y = -1.70 (a 1.63 m body on a skid then has its
roof 0.12 m under the surface).

DipTank_Module  tiling SEGMENT along local +Z over [0, 6] m: the straight tank.  Nodes DipSocket (0, -1.70, 3.0):
                a Skid root at the middle of the module, under the bath, and Path_1 at the same point (the bath
                floor's point of the run's path).  LOD1 drops the submerged walls and
                rails, LOD2 also the guard rails, piping, lights and conveyor tracks (tiling: no decimation).
DipTank_Entry   CAP over [-6, 0]: the sloped end of the tank (bottom at 30 deg), end wall, three steps down from
                each walkway, an exhaust fan with a stack at the end of the duct, and the inclined run: a pair of
                skid rails (top = the skid root's path) level at 0.50 from the outer end, then diving at 30 deg.
                Nodes (the skid root's path, joint at z = 0):
                    EntrySocket (0, 0.50, -6.00)   roller top at the outer end (a RollerBed_6m ends here)
                    Path_1      (0, 0.50, -4.80)   the dive starts (skid still level)
                    Path_2      (0, -1.70, -0.99)  the dive ends under the bath; level from here on
DipTank_Exit    CAP over [0, +6] (put it at the end of the run, unturned): the mirror of the entry, climbing out.
                    Path_1      (0, -1.70, 0.99)   the climb starts
                    Path_2      (0, 0.50, 4.80)    the climb ends (skid level again)
                    ExitSocket  (0, 0.50, 6.00)    roller top at the outer end
                On the incline the skid pitches 30 deg (nose down into the entry, nose up out of the exit).

A run of length L (tank, without the caps): Entry at z = 0, n = L / 6 modules from z = 0, Exit at z = L.

Every piece has a child node Roof (Roof_LOD0/1/2): the hood's roof slab, the extraction duct and cable tray on it,
the LED light lines hung under it and, on the caps, the exhaust fan and stack.  Switch it off (the GameObject) to look into the hood from above, the
simulation camera's open-roof convention; the hood sides, posts and cross beams stay.  The bath stays opaque: a
dipped body is under it, as in the plant.
"""

import os
import sys
import argparse
import time
from math import pi, sqrt, tan, radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
from simulean_kit import Part, NB, finish   # noqa: E402
import skid_conveyor as SC                  # noqa: E402
import paint_shop_parts as PS               # noqa: E402
from paint_shop_parts import bx             # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = os.path.join(REPO, 'Assets', 'SimuLean.Unity', 'Art', 'Models', 'DipTank')
BUILD_DIR = os.path.join(KIT, 'build')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PREFIX = 'DipTank'

SEG = 6.0                     # module length
CAP_L = 6.0                   # entry / exit length
RIM = 0.45                    # tank rim (flange top) = walkway deck
IW, TW = 1.45, 0.08           # inside half width, wall
OW = IW + TW                  # outside half width
FL = 1.70                     # flange outer edge = walkway inner edge
ZB = RIM - 2.80               # inner bottom
LIQ = 0.30                    # bath surface
DIP = -1.70                   # skid root under the bath
TOP = PS.ROLLER_TOP           # skid root on the incoming / outgoing line
WX1 = 2.60                    # walkway outer edge
EAVE, HR = 2.62, 3.60         # hood eaves (panel bottom) and roof
DX, DR = -0.55, 0.28          # roof duct centre x, radius
DZ = HR + 0.06 + DR + 0.08    # roof duct centre height
SLOPE = radians(30.0)
DIVE0 = CAP_L - 1.2           # distance from the joint where the dive starts (level before)
DIVE1 = DIVE0 - (TOP - DIP) / tan(SLOPE)      # ... and ends (0.99)
BOT1 = CAP_L - 0.30           # the tank's inner end
BOT0 = BOT1 - (0.15 - ZB) / tan(SLOPE)        # where the sloped bottom leaves the flat bottom
DECK_END = CAP_L - 0.90       # walkway deck end on the caps (three steps down after it)
GAP = 0.0025

MATS = {}
WEIGHTS = {}
LODS = {}


# =============================================================================
# materials
# =============================================================================

def build_materials():
    MATS.clear()
    NB.default_period = {'y': SEG}
    MATS.update(PS.common_materials())
    MATS.update({
        'Tank': M.paint('Tank', (0.38, 0.41, 0.42), rough=0.4, wear=0.5, dirt=0.8),
        'TankIn': M.dark_steel('TankIn', color=(0.10, 0.11, 0.115), rough=0.5, metal=0.6),
        'Frame': M.paint('Frame', (0.045, 0.05, 0.055), rough=0.45, wear=0.6),
        'Hood': M.paint('Hood', (0.62, 0.63, 0.62), rough=0.4, wear=0.15, dirt=0.5),
        'Bath': PS.bath('Bath'),
        'Pipe': M.paint('Pipe', (0.05, 0.11, 0.21), rough=0.35, wear=0.4),
        'Valve': M.paint('Valve', (0.45, 0.03, 0.02), rough=0.35, wear=0.6),
        'Motor': M.paint('Motor', (0.17, 0.20, 0.22), rough=0.45, wear=0.5),
        'Light': M.lens('Light', (0.97, 0.96, 0.92)),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.45),
        'Chain': SC.chain_mat('Chain', 'y'),
        'Roller': M.plastic('Roller', color=(0.30, 0.30, 0.285), rough=0.55),
    })
    NB.default_period = {}


def mk(name, fn, bevel=0.0, weight=1.0, lod=None):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40)
    WEIGHTS[ob.name] = weight
    if lod is not None:
        LODS[ob.name] = lod
    return ob


# =============================================================================
# geometry along the run.  s = +1 / -1: the run direction from the joint (y = s * u), u >= 0
# =============================================================================

def Y(s, u):
    return s * u


def shell(p, s, u0, u1, tank1, deck1, hood1, duct1, pipe1):
    """The continuous parts of the section between u0 and the given ends (walls above the floor, flange, tracks,
    walkway decks, hood sides, headers); the hood's roof is roof()."""
    for k in (-1, 1):
        bx(p, k * IW, k * OW, Y(s, u0), Y(s, tank1), -0.20, RIM - 0.025, 'Tank')               # wall
        bx(p, k * (IW - 0.03), k * FL, Y(s, u0), Y(s, tank1), RIM - 0.025, RIM, 'Tank')         # flange
        bx(p, k * OW, k * (OW + 0.05), Y(s, u0), Y(s, tank1), 0.10, 0.18, 'Tank')             # stiffener band
        t1 = min(tank1, BOT1)                                                                 # conveyor track
        bx(p, k * 1.28, k * 1.45, Y(s, u0), Y(s, t1), 0.40, 0.42, 'Frame')
        bx(p, k * 1.43, k * 1.45, Y(s, u0), Y(s, t1), 0.42, 0.56, 'Frame')
        bx(p, k * 1.28, k * 1.45, Y(s, u0), Y(s, t1), 0.56, 0.58, 'Frame')
        bx(p, k * 1.33, k * 1.37, Y(s, u0), Y(s, t1), 0.445, 0.47, 'Chain')
        bx(p, k * FL, k * WX1, Y(s, u0), Y(s, deck1), RIM - 0.03, RIM, 'Grating')             # walkway deck
        for xa, xb in ((FL, FL + 0.06), (WX1 - 0.06, WX1)):                                  # stringers
            bx(p, k * xa, k * xb, Y(s, u0), Y(s, deck1), 0.26, RIM - 0.03, 'Frame')
        bx(p, k * 1.55, k * 1.67, Y(s, u0), Y(s, hood1), EAVE, EAVE + 0.13, 'Frame')        # eaves beam
        bx(p, k * 1.63, k * 1.67, Y(s, u0), Y(s, hood1), EAVE + 0.13, HR, 'Hood')           # upper side panel
    p.cylinder((2.85, Y(s, u0), 0.22), (2.85, Y(s, pipe1), 0.22), 0.10, 'Pipe', n=14, cap=False)   # headers
    p.cylinder((-2.80, Y(s, u0), 0.18), (-2.80, Y(s, pipe1), 0.18), 0.07, 'Pipe', n=12, cap=False)


def roof(p, s, u0, hood1, duct1):
    """The hood's roof, continuous along the run (unbevelled, so it tiles): slab and edges, the extraction duct, the
    cable tray, the light housings under it.  With roof_detail, the lights and (caps) cap_roof it is the piece's Roof
    node, which a scene switches off to look into the hood from above; the hood posts' cross beams stay."""
    bx(p, -1.75, 1.75, Y(s, u0), Y(s, hood1), HR, HR + 0.06, 'Hood')                          # roof
    for k in (-1, 1):
        bx(p, k * 1.71, k * 1.75, Y(s, u0), Y(s, hood1), HR - 0.10, HR, 'Hood')            # roof edge
        bx(p, k * 1.10, k * 1.30, Y(s, u0), Y(s, hood1), 3.40, 3.44, 'Frame')               # light housing
    p.cylinder((DX, Y(s, u0), DZ), (DX, Y(s, duct1), DZ), DR, 'Galv', n=20, cap=False)        # roof duct
    bx(p, 0.95, 1.35, Y(s, u0), Y(s, hood1 - 0.3), HR + 0.10, HR + 0.11, 'Galv')                # cable tray
    for xa in (0.95, 1.34):
        bx(p, xa, xa + 0.01, Y(s, u0), Y(s, hood1 - 0.3), HR + 0.10, HR + 0.18, 'Galv')
    bx(p, 1.00, 1.30, Y(s, u0), Y(s, hood1 - 0.3), HR + 0.11, HR + 0.14, 'Black')


def roof_detail(p, s, saddles, light_hangers):
    """The roof's small parts (bevelled; gone at LOD2): duct saddles and bands, tray legs, the light hangers."""
    for u in light_hangers:
        for k in (-1, 1):
            bx(p, k * 1.19, k * 1.21, Y(s, u - 0.01), Y(s, u + 0.01), 3.44, HR, 'Galv')
    for u in saddles:
        bx(p, DX - 0.22, DX + 0.22, Y(s, u - 0.05), Y(s, u + 0.05), HR + 0.06, DZ - DR + 0.02, 'Frame')
        p.lathe([(Y(s, u) - 0.04, DR + 0.012), (Y(s, u) + 0.04, DR + 0.012)], 20, 'Frame',
                center=(DX, 0, DZ), axis='Y', cap0=False, cap1=False)                       # duct band
        bx(p, 1.13, 1.17, Y(s, u - 0.02), Y(s, u + 0.02), HR + 0.06, HR + 0.10, 'Galv')    # tray legs
        bx(p, 0.93, 1.37, Y(s, u - 0.02), Y(s, u + 0.02), HR + 0.06, HR + 0.10, 'Galv')


def rails(p, pp, s, u0, u1, posts_out, posts_in, cap=False):
    """Guard rails on both walkways: outer edge (with toe board) and tank side (posts on the flange)."""
    for k in (-1, 1):
        PS.handrail(p, k * (WX1 - 0.03), Y(s, u0), Y(s, u1), RIM, [Y(s, u) for u in posts_out], pp=pp, cap=cap)
        PS.handrail(p, k * 1.61, Y(s, u0), Y(s, u1), RIM, [Y(s, u) for u in posts_in], toe=False, pp=pp, cap=cap)


def lights(p, s, u0, u1):
    for k in (-1, 1):
        bx(p, k * 1.12, k * 1.28, Y(s, u0), Y(s, u1), 3.385, 3.40, 'Light')


def frame(p, s, hood_posts, walk_posts, bearers):
    """Hood posts (on the flange) with the roof beams over them; walkway posts and bearers."""
    for u in hood_posts:
        ya, yb = Y(s, u), Y(s, u + 0.14)
        for k in (-1, 1):
            bx(p, k * 1.55, k * 1.67, ya, yb, RIM, EAVE + 0.13, 'Frame')
        bx(p, -1.67, 1.67, ya, yb, HR - 0.22, HR, 'Frame')
    for u in walk_posts:
        for k in (-1, 1):
            for x in (FL + 0.03, WX1 - 0.03):
                bx(p, k * (x - 0.04), k * (x + 0.04), Y(s, u - 0.04), Y(s, u + 0.04), 0.0, 0.26, 'Frame')
                bx(p, k * (x - 0.07), k * (x + 0.07), Y(s, u - 0.07), Y(s, u + 0.07), 0.0, 0.012, 'DarkSteel')
    for u in bearers:
        for k in (-1, 1):
            bx(p, k * (FL + 0.06), k * (WX1 - 0.06), Y(s, u - 0.03), Y(s, u + 0.03), 0.34, RIM - 0.03, 'Frame')


def details(p, s, ribs, saddles, branches):
    """Wall ribs, pipe stands (at the duct saddles' stations), the branch + valve into the tank."""
    for u in ribs:
        for k in (-1, 1):
            bx(p, k * OW, k * (OW + 0.06), Y(s, u - 0.008), Y(s, u + 0.008), 0.0, RIM - 0.025, 'Tank')
    for u in saddles:
        for x, r, z in ((2.85, 0.10, 0.22), (-2.80, 0.07, 0.18)):                         # pipe stands
            bx(p, x - 0.05, x + 0.05, Y(s, u - 0.05), Y(s, u + 0.05), 0.0, z - r, 'Frame')
            bx(p, x - 0.12, x + 0.12, Y(s, u - 0.06), Y(s, u + 0.06), 0.0, 0.012, 'DarkSteel')
    for u in branches:
        y = Y(s, u)
        p.cylinder((2.85, y, 0.22), (OW, y, 0.22), 0.06, 'Pipe', n=12)                    # branch into the tank
        p.cylinder((2.25, y, 0.22), (2.29, y, 0.22), 0.10, 'Pipe', n=12)                  # flanges
        p.cylinder((1.95, y, 0.22), (1.99, y, 0.22), 0.10, 'Pipe', n=12)
        bx(p, 2.70, 3.00, y - 0.13, y + 0.13, 0.08, 0.36, 'Pipe')                           # valve body
        p.cylinder((2.85, y, 0.36), (2.85, y, 0.70), 0.025, 'Galv', n=8)                  # stem
        p.lathe([(0.0, 0.0), (0.0, 0.16)], 16, 'Valve', center=(2.85, y, 0.70), axis='Z', cap0=False, cap1=False)
        p.lathe([(-0.02, 0.15), (-0.02, 0.17), (0.02, 0.17), (0.02, 0.15)], 16, 'Valve', center=(2.85, y, 0.70),
                axis='Z')


def submerged(p, s, u0, u1, posts):
    """Below the floor: the walls and bottom of the straight tank, the skid rails under the bath."""
    for k in (-1, 1):
        bx(p, k * IW, k * OW, Y(s, u0), Y(s, u1), ZB - 0.08, -0.20, 'TankIn')
        bx(p, k * (PS.GAUGE / 2 - 0.04), k * (PS.GAUGE / 2 + 0.04), Y(s, u0), Y(s, u1), DIP - 0.16, DIP, 'Frame')
    bx(p, -OW, OW, Y(s, u0), Y(s, u1), ZB - 0.08, ZB, 'TankIn')
    for u in posts:
        for k in (-1, 1):
            bx(p, k * (PS.GAUGE / 2 - 0.04), k * (PS.GAUGE / 2 + 0.04), Y(s, u - 0.04), Y(s, u + 0.04), ZB,
               DIP - 0.16, 'Frame')
        bx(p, -PS.GAUGE / 2, PS.GAUGE / 2, Y(s, u - 0.04), Y(s, u + 0.04), DIP - 0.30, DIP - 0.22, 'Frame')


def bath_quad(p, s, u0, u1):
    ya, yb = sorted((Y(s, u0), Y(s, u1)))
    p.add([(-IW, ya, LIQ), (IW, ya, LIQ), (IW, yb, LIQ), (-IW, yb, LIQ)], [(0, 1, 2, 3)], 'Bath')


# =============================================================================
# pieces
# =============================================================================

def build_module():
    s = 1
    parts = [
        mk('DT_Shell', lambda p: shell(p, s, 0, SEG, SEG, SEG, SEG, SEG, SEG), 0.0, 0.5),
        mk('DT_Bath', lambda p: bath_quad(p, s, 0, SEG), 0.0, 0.25),
        mk('DT_Low', lambda p: submerged(p, s, 0, SEG, (1.5, 4.5)), 0.0, 0.03, (None, None)),
        mk('DT_Rails', lambda p: rails(p, p, s, 0, SEG, (0.75, 2.25, 3.75, 5.25), (1.5, 3.0, 4.5)), 0.0, 0.9,
           (1.0, None)),
        mk('DT_Frame', lambda p: frame(p, s, (0.02,), (1.5, 4.5), (0.75, 2.25, 3.75, 5.25)), 0.003, 0.7),
        mk('DT_Detail', lambda p: details(p, s, (0.75, 2.25, 3.75, 5.25), (1.5, 4.5), (3.0,)),
           0.003, 0.8, (1.0, None)),
    ]
    top = [mk('DT_Roof', lambda p: roof(p, s, 0, SEG, SEG), 0.0, 0.5),
           mk('DT_RoofDetail', lambda p: roof_detail(p, s, (1.5, 4.5), (1.0, 2.5, 4.0, 5.5)), 0.003, 0.8, (1.0, None)),
           mk('DT_Light', lambda p: lights(p, s, 0, SEG), 0.0, 0.4, (1.0, None))]
    for ob in parts + top:
        if ob.name != 'DT_Bath':
            K.cull_open_ends(ob, 'y', 0.0, SEG)
    return KM.Piece('DipTank_Module', 'segment', {None: parts, 'Roof': top}, levels=3, lod=dict(LODS),
                    ghosts=[('DipTank_Module', (0, SEG, 0)), ('DipTank_Module', (0, -SEG, 0))],
                    sockets={'DipSocket': (0, SEG / 2, DIP), 'Path_1': (0, SEG / 2, DIP)})


def path_points():
    """The skid root's path in (u, z) from the outer end to the joint."""
    return [(CAP_L, TOP), (DIVE0, TOP), (DIVE1, DIP), (0.0, DIP)]


def run_rails(p, s):
    """The inclined run: two skid rails whose top is the skid root's path, rollers on them above the bath, the
    supports down to the sloped bottom and onto the floor outside the end wall."""
    pts = path_points()
    for k in (-1, 1):
        x0, x1 = k * PS.GAUGE / 2 - 0.04, k * PS.GAUGE / 2 + 0.04
        for (ua, za), (ub, zb) in zip(pts, pts[1:]):
            prof = [(Y(s, ua), za), (Y(s, ub), zb), (Y(s, ub), zb - 0.16), (Y(s, ua), za - 0.16)]
            p.extrude(prof, 'X', min(x0, x1), max(x0, x1), 'Frame')


def run_details(p, s):
    pts = path_points()
    xs = (-PS.GAUGE / 2, PS.GAUGE / 2)
    # rollers every 0.6 m along the path while above the bath
    seglens = [sqrt((ub - ua) ** 2 + (zb - za) ** 2) for (ua, za), (ub, zb) in zip(pts, pts[1:])]
    d = 0.3
    total = sum(seglens)
    while d < total:
        acc = 0.0
        for ((ua, za), (ub, zb)), ln in zip(zip(pts, pts[1:]), seglens):
            if d <= acc + ln:
                t = (d - acc) / ln
                u, z = ua + (ub - ua) * t, za + (zb - za) * t
                du, dz = (ub - ua) / ln, (zb - za) / ln
                nu, nz = -dz, du
                if nz < 0:
                    nu, nz = -nu, -nz
                break
            acc += ln
        if z < LIQ + 0.05:
            break
        for x in xs:
            p.cylinder((x - 0.035, Y(s, u - nu * 0.055), z - nz * 0.055 + 0.0),
                       (x + 0.035, Y(s, u - nu * 0.055), z - nz * 0.055), 0.055, 'Roller', n=10)
        d += 0.6
    for x in xs:                                     # floor posts under the level part, outside the end wall
        for u in (CAP_L - 0.12,):
            bx(p, x - 0.04, x + 0.04, Y(s, u - 0.04), Y(s, u + 0.04), 0.0, TOP - 0.16, 'Frame')
            bx(p, x - 0.08, x + 0.08, Y(s, u - 0.08), Y(s, u + 0.08), 0.0, 0.012, 'DarkSteel')
    for u in (1.6, 2.6, 3.6):                         # supports from the sloped bottom
        z_rail = DIP + (u - DIVE1) * tan(SLOPE) if u > DIVE1 else DIP
        z_bot = ZB + max(0.0, u - BOT0) * tan(SLOPE)
        for x in xs:
            bx(p, x - 0.04, x + 0.04, Y(s, u - 0.04), Y(s, u + 0.04), z_bot, z_rail - 0.16, 'Frame')
        bx(p, xs[0], xs[1], Y(s, u - 0.04), Y(s, u + 0.04), z_rail - 0.30, z_rail - 0.22, 'Frame')


def cap_low(p, s):
    """The sloped bottom and the side walls below the floor."""
    bot = [(0.0, ZB), (BOT0, ZB), (BOT1, 0.15), (BOT1 + 0.08, 0.15), (BOT1 + 0.08, 0.07),
           (BOT0 + 0.02, ZB - 0.08), (0.0, ZB - 0.08)]
    quads = [[bot[0], bot[1], bot[5], bot[6]], [bot[1], bot[2], bot[3], bot[4], bot[5]]]
    for q in quads:
        p.extrude([(Y(s, u), z) for u, z in q], 'X', -OW, OW, 'TankIn')
    wall = [[(0.0, -0.20), (BOT0 + 0.02, -0.20), (BOT0 + 0.02, ZB - 0.08), (0.0, ZB - 0.08)],
            [(BOT0 + 0.02, -0.20), (BOT1 + 0.08, -0.20), (BOT1 + 0.08, 0.07), (BOT0 + 0.02, ZB - 0.08)]]
    for k in (-1, 1):
        for q in wall:
            p.extrude([(Y(s, u), z) for u, z in q], 'X', min(k * IW, k * OW), max(k * IW, k * OW), 'TankIn')


def cap_extra(p, s):
    """End wall, end flange, steps, hood end panel, header elbows into the floor."""
    bx(p, -OW, OW, Y(s, BOT1), Y(s, BOT1 + 0.08), 0.07, RIM - 0.025, 'Tank')
    bx(p, -FL, FL, Y(s, BOT1 - 0.03), Y(s, BOT1 + 0.08), RIM - 0.025, RIM, 'Tank')
    for k in (-1, 1):
        PS.stair(p, min(k * FL, k * WX1), max(k * FL, k * WX1), Y(s, DECK_END), RIM, s, tread=0.30, rise=0.15)
    bx(p, -1.67, 1.67, Y(s, CAP_L - 0.04), Y(s, CAP_L), EAVE, HR, 'Hood')                  # hood end panel
    bx(p, -1.67, 1.67, Y(s, CAP_L - 0.06), Y(s, CAP_L), EAVE - 0.02, EAVE + 0.13, 'Frame')
    for x, r, z in ((2.85, 0.10, 0.22), (-2.80, 0.07, 0.18)):                               # header elbows down
        ue = CAP_L - 0.60
        p.sphere((x, Y(s, ue), z), r, 'Pipe', u=12, v=8)
        p.cylinder((x, Y(s, ue), z), (x, Y(s, ue), -0.05), r, 'Pipe', n=12, cap=False)


def cap_roof(p, s):
    """The cap's roof plant (part of its Roof node): the exhaust fan at the end of the duct and its stack."""
    u0, u1 = CAP_L - 1.75, CAP_L - 0.55                                                     # exhaust fan unit
    bx(p, DX - 0.55, DX + 0.55, Y(s, u0), Y(s, u1), HR + 0.06, HR + 1.00, 'Motor')
    bx(p, DX - 0.58, DX + 0.58, Y(s, u0 - 0.03), Y(s, u1 + 0.03), HR + 1.00, HR + 1.04, 'Frame')
    p.cylinder((DX + 0.55, Y(s, (u0 + u1) / 2), HR + 0.50), (DX + 0.75, Y(s, (u0 + u1) / 2), HR + 0.50), 0.16,
               'Motor', n=14)                                                                # fan motor
    p.cylinder((DX + 0.75, Y(s, (u0 + u1) / 2), HR + 0.50), (DX + 0.79, Y(s, (u0 + u1) / 2), HR + 0.50), 0.15,
               'Black', n=14)
    yc = Y(s, (u0 + u1) / 2)
    p.lathe([(HR + 1.04, 0.30), (HR + 2.40, 0.30)], 20, 'Galv', center=(DX, yc, 0), axis='Z', cap0=False)   # stack
    p.lathe([(HR + 2.52, 0.0), (HR + 2.52, 0.44), (HR + 2.60, 0.34), (HR + 2.66, 0.0)], 20, 'Galv',
            center=(DX, yc, 0), axis='Z', cap0=False, cap1=False)
    for dx, dy in ((0.22, 0.0), (-0.22, 0.0), (0.0, 0.22), (0.0, -0.22)):
        p.box((DX + dx, yc + dy, HR + 2.46), (0.025, 0.025, 0.14), 'Galv')


def build_cap(name, s, prefix):
    LODS.clear()
    hood_posts = (2.93, CAP_L - 0.16) if s < 0 else (0.02, 2.93, CAP_L - 0.16)
    parts = [
        mk(f'{prefix}_Shell', lambda p: shell(p, s, 0, CAP_L, BOT1 + 0.08, DECK_END, CAP_L, CAP_L - 1.75,
                                                 CAP_L - 0.60), 0.0, 0.5),
        mk(f'{prefix}_Bath', lambda p: bath_quad(p, s, 0, BOT1), 0.0, 0.25),
        mk(f'{prefix}_Low', lambda p: cap_low(p, s), 0.0, 0.03, (None, None)),
        mk(f'{prefix}_Run', lambda p: run_rails(p, s), 0.0, 0.7),
        mk(f'{prefix}_Rails', lambda p: rails(p, p, s, 0, DECK_END, (0.75, 2.25, 3.75, DECK_END - 0.02),
                                              (1.5, DECK_END - 0.02), cap=True), 0.0, 0.9, (1.0, None)),
        mk(f'{prefix}_Frame', lambda p: (frame(p, s, hood_posts, (1.5, 4.5), (0.75, 2.25, 3.75)), cap_extra(p, s)),
           0.003, 0.7),
        mk(f'{prefix}_Detail', lambda p: (details(p, s, (0.75, 2.25, 3.75), (1.5, 3.5), ()), run_details(p, s)),
           0.003, 0.8, (1.0, None)),
    ]
    top = [mk(f'{prefix}_Roof', lambda p: roof(p, s, 0, CAP_L, CAP_L - 1.75), 0.0, 0.5),
           mk(f'{prefix}_RoofPlant', lambda p: cap_roof(p, s), 0.003, 0.7),
           mk(f'{prefix}_RoofDetail', lambda p: roof_detail(p, s, (1.5, 3.5), (1.0, 2.5, 4.0, 5.5)), 0.003, 0.8,
              (1.0, None)),
           mk(f'{prefix}_Light', lambda p: lights(p, s, 0, CAP_L - 0.1), 0.0, 0.4, (1.0, None))]
    for ob in parts + top:
        if not ob.name.endswith('_Bath'):
            K.cull_open_ends(ob, 'y', 0.0, 0.0)
    return {None: parts, 'Roof': top}


def build_entry():
    parts = build_cap('DipTank_Entry', -1, 'DE')
    sk = {'EntrySocket': (0, -CAP_L, TOP), 'Path_1': (0, -DIVE0, TOP), 'Path_2': (0, -DIVE1, DIP)}
    return KM.Piece('DipTank_Entry', 'cap', parts, levels=3, lod=dict(LODS), sockets=sk,
                    ghosts=[('DipTank_Module', (0, 0, 0))])


def build_exit():
    parts = build_cap('DipTank_Exit', 1, 'DX')
    # Path_1 / Path_2 again: names are per model (a Delay sorts a piece's Path_<n> along its entry -> exit line);
    # the export drops the '.001' Blender gives the second pair in the file
    sk = {'Path_1': (0, DIVE1, DIP), 'Path_2': (0, DIVE0, TOP), 'ExitSocket': (0, CAP_L, TOP)}
    return KM.Piece('DipTank_Exit', 'cap', parts, levels=3, lod=dict(LODS), sockets=sk,
                    ghosts=[('DipTank_Module', (0, -SEG, 0))])


def build_kit():
    build_materials()
    LODS.clear()
    mod = build_module()
    return [mod, build_entry(), build_exit()]


# =============================================================================
# previews
# =============================================================================

def preview_renders(pieces, quick):
    scene = bpy.context.scene
    pcs = {pc.name: pc for pc in pieces}
    KM.hide_kit(pieces)
    KM.studio(scene, k=3.0, floor=160)
    skid, bed = PS.load_skid(), PS.load_bed()
    biw = PS.load_body('BodyInWhite')
    primer = PS.load_body('Primer')
    spp = 32 if quick else 128
    res = (1000, 625) if quick else (1800, 1100)
    out = lambda n: os.path.join(PREVIEW_DIR, f'diptank_{n}.png')        # noqa: E731
    T = Matrix.Translation
    Rx = lambda a: Matrix.Rotation(a, 4, 'X')                            # noqa: E731
    n_mod = 3
    end = n_mod * SEG

    def run(coll, level=0):
        KM.place(pcs['DipTank_Entry'], Matrix.Identity(4), coll, level)
        for k in range(n_mod):
            KM.place(pcs['DipTank_Module'], T((0, k * SEG, 0)), coll, level)
        KM.place(pcs['DipTank_Exit'], T((0, end, 0)), coll, level)
        if bed:
            PS.put(coll, bed, T((0, -CAP_L - 6.0, 0)))
            PS.put(coll, bed, T((0, end + CAP_L, 0)))
        # one waiting on the infeed, one at the entry socket, one diving, one under the bath, one climbing, one out
        PS.carried_body(coll, skid, biw, T((0, -CAP_L - 3.0, TOP)))
        PS.carried_body(coll, skid, biw, T((0, -CAP_L + 0.6, TOP)))
        u = (DIVE0 + DIVE1) / 2 + 0.6
        z = DIP + (u - DIVE1) * tan(SLOPE)
        PS.carried_body(coll, skid, biw, T((0, -u, z)) @ Rx(-SLOPE))
        PS.carried_body(coll, skid, primer, T((0, end + u, z)) @ Rx(SLOPE))
        PS.carried_body(coll, skid, primer, T((0, end + CAP_L + 2.5, TOP)))
    coll = K.collection('PreviewRun')
    run(coll)
    KM.scale_figure(coll, (2.15, 4.0, RIM), 0.3)
    KM.scale_figure(coll, (3.4, -CAP_L - 1.0, 0.0), 2.4)
    hero = ((13.0, -16.0, 9.0), (0.0, 1.0, 0.0), 30)
    KM.render(scene, KM.camera(scene, 'Cam_Hero', *hero), out('hero'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Dive', (5.0, -9.5, 3.4), (0.0, -2.5, 0.3), 28), out('dive'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Walk', (2.25, -3.0, 2.1), (0.4, 8.0, 0.8), 24), out('walkway'), res, spp)
    KM.render(scene, KM.camera(scene, 'Cam_Exit', (-8.0, end + 12.0, 5.0), (0.0, end + 2.0, 0.4), 30), out('exit'),
              res, spp)
    coll.hide_render = True
    for lvl in (1, 2):
        cl = K.collection(f'PreviewRun_LOD{lvl}')
        run(cl, lvl)
        KM.render(scene, KM.camera(scene, f'Cam_LOD{lvl}', *hero), out(f'lod{lvl}'), (1000, 625), spp)
        cl.hide_render = True


def look(pieces, quick):
    scene = bpy.context.scene
    KM.studio(scene, k=3.0)
    for i, pc in enumerate(pieces):
        for o in pc.parts:
            o.location.x += i * 8.0
    KM.render(scene, KM.camera(scene, 'Cam_Look', (14.0, -16.0, 10.0), (8.0, 0.0, 0.0), 30),
              os.path.join(PREVIEW_DIR, 'diptank_look.png'), (1600, 900), 24 if quick else 96)
    for pc in pieces:                                  # the open-roof view: each piece's Roof node switched off
        for o in pc.nodes.get('Roof', ()):
            o.hide_render = True
    KM.render(scene, KM.camera(scene, 'Cam_LookOpen', (14.0, -16.0, 14.0), (8.0, 0.0, 0.0), 30),
              os.path.join(PREVIEW_DIR, 'diptank_look_open.png'), (1600, 900), 24 if quick else 96)


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--no-render', action='store_true')
    ap.add_argument('--look', action='store_true')
    args = ap.parse_args(argv)
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))   # OptiX bakes black here
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(BUILD_DIR, exist_ok=True)
    os.makedirs(OUT_DIR, exist_ok=True)
    pieces = build_kit()
    if args.look:
        look(pieces, args.quick)
        return
    KM.bake_kit(pieces, OUT_DIR, PREFIX, args.bake, args.save, weights=WEIGHTS, ao_distance=0.5)
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        KM.rig(pc)
    KM.export_kit(pieces, OUT_DIR)
    blend = os.path.join(BUILD_DIR, f'{PREFIX}.blend')
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    if not args.no_render:
        preview_renders(pieces, args.quick)
        bpy.ops.wm.save_as_mainfile(filepath=blend)
    print(f'[{PREFIX}] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
