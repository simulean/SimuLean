"""
SimuLean asset: ship-to-shore (STS) container crane for the container-terminal library — the classic A-frame,
raised-boom type: a portal on four legs travelling on two quay rails, a hinged boom over the ship and a fixed back-reach
girder on the land side, both twin box girders carrying the main rope trolley; the operator cab hangs under the trolley,
the head block and a telescopic spreader (shown at 40 ft) hang on the hoist ropes.  A lashing platform between the legs
holds 6 container places; the portal trolley (a dual-trolley crane's second trolley) runs on two portal beams over the
platform and lifts the boxes between the platform and the vehicles below it; the machinery house sits at the back end
of the back-reach girder.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/sts_crane.py -- --look --quick [--out DIR]
    blender -b --factory-startup -P Tools/Blender/assets/sts_crane.py -- --quick --out DIR     (test bake)
    blender -b --factory-startup -P Tools/Blender/assets/sts_crane.py -- --baked [--out DIR]   (baked sheet)
    blender -b --factory-startup -P Tools/Blender/assets/sts_crane.py                          (production bake)
The bake: one atlas for the three levels.  LOD0 is baked from the procedural materials; LOD1 and LOD2 are built
simpler (fewer members, no railings), so they are proxies with their own islands, baked from the LOD0 mesh of the
same node through the finished atlas (transfer_to_proxies).

Real-world reference: Tools/Blender reference pack x4-container-terminal (STS rows, side silhouettes): outreach 62 m
from the sea-side rail, back-reach 16 m from the land-side rail, rail gauge 30.5 m, lift height 46 m above the rail,
portal clear height 16 m, boom-down height 70 m, boom-up (80 deg) about 110-115 m, gantry width 27 m along the quay
(cranes 30 m apart clear each other), 8 wheels per corner.  Generic design, no marks.  Every size is in
specs/StsCrane.json; the container sizes come from specs/Container40.json.

Frame (authored): X across the quay with the SEA on -X, Y along the quay, Z up; the origin on the ground midway between
the rail centres.  Export turn 0 (vehicle frame): Unity = (-x, z, -y), so Unity +X points to the sea, Unity Z runs
along the quay (gantry travel), Unity Y up.

Animation hierarchy (Unity names).  Every name is a bare Transform with identity rotation at rest; its meshes hang
under it as <name>_LOD0/_LOD1/_LOD2.  Rest pose: boom down, trolley at the gauge centre, spreader fully hoisted.
    StsCrane                 root, on the ground midway between the rails
    |- Rail_Sea / Rail_Land  rail stubs under the bogies, the gantry's width (stretch along local Z)
    |- RailSea / RailLand    sockets: rail centres at ground, Unity (+-15.25, 0, 0)
    '- Bridge                gantry travel along the quay (Unity local Z)
        |- Portal            legs, bogies, rail beams, portal ties, portal-trolley beams, lashing platform, stairs, cable reel
        |- BackGirder        back-reach girder, A-frame (front posts, backstays, apex), machinery house
        |- BackreachSlot_1..6  container places on the platform deck (Unity y 17.0), 1 = most landward
        |- BackreachEnd      the trolley's landward limit at the lift height, Unity (-31.25, 46, 0)
        |- PortalTrolley     the portal trolley on the portal beams (rail top Unity y 26.5), travels along Unity local X
        |   |                over the platform: x from -12.4 to +12.4 (the outer places); at rest over the gauge centre
        |   |- PortalRopes   its rope falls, pivot at its sheaves (Unity y 26.4), modelled 2.0 m long
        |   |                (scale along Y = (2.0 + drop) / 2.0)
        |   '- PortalHead    its head block and 40 ft spreader, pivot at the head's top (Unity y 24.4): moves down by `drop`
        |       '- PortalHookSocket  the spreader's underside centre, Unity y 23.0 at rest (a box hanging there clears the
        |                    boxes on the platform, tops at 19.6); lowest 4.0 (a box on a vehicle deck below)
        |- Boom              pivot on the hinge pin, Unity (16.75, 51.3, 0); raising = local Euler z +theta, 0..80 deg
        |   |- OutreachEnd   the trolley's seaward limit at the lift height, Unity (77.25, 46, 0) at rest
        |   |- ForestayLower lower outer forestay links, pivot on the outer boom pin; local Euler z = phi_l(theta)
        |   '- ForestayInnerLower  the same for the inner (mid-boom) pair; phi_l(theta, 'Inner')
        |- ForestayUpper     upper outer forestay links, pivot on the apex pin; local Euler z = phi_u(theta)
        |- ForestayInnerUpper  upper inner forestay links, pivot on the apex pin; phi_u(theta, 'Inner')
        '- Trolley           travels along the girders, Unity local X (+X to the sea); HookSocket plan x from
            |                -31.25 (back-reach end) to +77.25 (outreach end); park it landward of x = -20 before
            |                raising the boom
            |- Cab           operator cab under the girders, on the trolley's sea side
            |- Ropes         hoist rope falls, pivot at the trolley sheaves (Unity y 53.4), modelled 5.0 m long
            |                (scale along Y = (5.0 + drop) / 5.0)
            '- Head          head block, pivot at its top (Unity y 48.4): moves down by `drop`
                |- Spreader  telescopic spreader main frame
                |   |- SpreaderEnd_A / _B  end beams (twistlocks, flippers) at Unity z +-5.896; telescope along
                |   |                local Z: 0 at 40 ft, 3.067 m inward each (-/+ for A / B) for 20 ft
                |   '- HookSocket_20A / _20B  twin-20 lift points, Unity z +-3.067 (the AGV / chassis LoadSocket_20A/_20B)
                '- HookSocket  spreader underside centre, where a container's SpreaderSocket attaches;
                               Unity y 46.0 at rest (the lift height), lowest -20.0 (hoist range 66 m)

Forestays: the boom hangs on two folding forestay links (apex -> knee -> boom pin).  For a boom angle theta the knee K
is the intersection of the circles |A K| = L1 (apex A) and |K B| = L2 (boom pin B(theta)) on the landward / upper side;
forestay_angles(theta) returns (phi_u, phi_l) in degrees, Unity local Euler z of ForestayUpper and ForestayLower (the
latter relative to the Boom); --look prints them every 10 degrees (theta 20: +44.6 / -30.6; 40: +76.4 / -44.1;
60: +108.8 / -51.0; 80: +143.2 / -50.0).
"""

import os
import sys
import math
import time
import argparse

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
from mathutils import Vector, Matrix        # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import V, Part, finish    # noqa: E402

NAME = 'StsCrane'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
BUILD_DIR = os.path.join(KIT, 'build')
OUT_DIR = library_dir(NAME)

# ---- sizes: the spec (named values) and the container's spec ----------------------------------------------------------
GAUGE = L.value(NAME, 'rail_gauge')
OUTREACH = L.value(NAME, 'outreach')
BACKREACH = L.value(NAME, 'backreach')
LIFT = L.value(NAME, 'lift_height')
BELOW = L.value(NAME, 'hoist_below_rail')
CLEAR = L.value(NAME, 'portal_clear_height')
H_DOWN = L.value(NAME, 'boom_down_height')
RAISE = L.value(NAME, 'boom_raise_deg')
WIDTH = L.value(NAME, 'gantry_width')
DECK = L.value(NAME, 'platform_deck_height')
C_LEN = L.value('Container40', 'length')
C_WID = L.value('Container40', 'width')
C_HGT = L.value('Container40', 'height')
C_PX = L.value('Container40', 'corner_pitch_x')
C_PZ = L.value('Container40', 'corner_pitch_z')

XS, XL = -GAUGE / 2, GAUGE / 2             # sea-side / land-side rail centres (authored x)
RAIL_TOP = 0.15
WHEEL_R = 0.45
LEG_Y = 9.75                                # leg centres along the quay (17.3 m clear between a rail's two legs)
BOGIE_Y = LEG_Y + 3.2                       # bogie set centres: each set runs outward from its leg's inner face
LEG_W = 2.2                                 # leg section at the foot (tapers to 2.0 at the top)
LEG_FOOT = 2.6                              # the legs stand on the main equalisers
# Nothing joins the two legs of a rail below the portal clear height: the lifting AGVs (deck 1.6 m + a 2.9 m box)
# cross the rail between them.  The rail beam joining them is at the side ties' level, braced to the legs above 10 m.
KNEE_Z = 10.0                               # the lowest point of the rail beam's knee braces
TIE_Z = (CLEAR, CLEAR + 2.4)                # portal side ties (along X at y = +-LEG_Y)
HEAD_Z = (47.1, 49.6)                       # portal heads / upper side beams
G_Y, G_W, G_BOT, G_TOP = 2.3, 1.6, 49.6, 53.0   # twin box girders: centres y = +-G_Y, width, underside, top
RAIL_T = G_TOP + 0.15                       # trolley rail top
HINGE = V((XS - 1.5, 0.0, (G_BOT + G_TOP) / 2))
X_TIP = XS - OUTREACH - 3.5                 # boom tip (outreach end + 3.5 m)
X_BACK = XL + BACKREACH + 15.25             # back end of the back-reach girder (machinery house behind the trolley)
APEX = V((-12.5, 0.0, H_DOWN - 2.35))       # apex pin (the apex platform railing reaches H_DOWN)
FS_Y = 4.2                                  # forestay planes y = +-FS_Y (outside the trolley)
FS_PIN = V((XS - 1.5 - 41.0, 0.0, G_TOP + 0.4))   # outer forestay pin on the boom
FS_PIN_IN = V((XS - 1.5 - 21.0, 0.0, G_TOP + 0.4))  # inner forestay pin (mid-boom)
FS_Y_IN = FS_Y + 0.7                        # inner forestay planes, outside the outer ones
TELESCOPE = (L.value('Container40', 'length') - L.value('Container20', 'length')) / 2   # end-beam travel 40 -> 20 ft
SOCKET_Z = LIFT                             # HookSocket at rest
HEAD_TOP = SOCKET_Z + 2.4                   # head-block top (Head pivot)
ROPES_TOP = 53.4                            # trolley sheaves (Ropes pivot)
TROLLEY_Z = G_TOP
SLOTS_X = [12.4, 8.8, 5.2, -5.2, -8.8, -12.4]   # authored x of BackreachSlot_1..6 (1 = most landward)
# portal trolley: rails on two portal beams inside the side frames, over the platform
PT_Y = 8.6                                  # its rails along X at y = +-PT_Y
PT_RAIL = L.value(NAME, 'portal_trolley_rail')   # rail top
PT_BEAM = (PT_RAIL - 1.5, PT_RAIL - 0.2)    # portal beam (under the rail)
PT_ROPES = PT_RAIL - 0.1                    # its sheaves (PortalRopes pivot)
PT_HEAD_TOP = PT_ROPES - 2.0                # head-block top (PortalHead pivot)
PT_SOCKET = L.value(NAME, 'portal_trolley_lift')   # PortalHookSocket at rest

MATS = {}
LVL = [0]                                   # the level being built (0 full detail, 1 mid, 2 far)


def build_materials():
    blue = (0.10, 0.24, 0.40)
    MATS.update({
        'Paint': M.paint('Paint', blue, rough=0.38, wear=0.5),
        'White': M.paint('White', (0.62, 0.63, 0.62), rough=0.4, wear=0.4),
        'Yellow': M.paint('Yellow', (0.80, 0.52, 0.02), rough=0.36, wear=0.8),
        'Hazard': M.paint('Hazard', (0.80, 0.52, 0.02), rough=0.36, wear=0.7,
                          color_fn=M.hazard_fn((0.80, 0.52, 0.02), width=0.3, axis=('x', 'z'))),
        'Stripe': M.paint('Stripe', (0.62, 0.05, 0.03), rough=0.36, wear=0.4,
                          color_fn=M.hazard_fn((0.62, 0.05, 0.03), black=(0.62, 0.63, 0.62), width=1.0, axis=('x', 'z'))),
        'Bogie': M.paint('Bogie', (0.45, 0.06, 0.04), rough=0.4, wear=0.8),
        'DarkSteel': M.dark_steel('DarkSteel'),
        'Frame': M.dark_steel('Frame', color=(0.07, 0.07, 0.075), rough=0.5),
        'Galv': M.galvanised('Galv'),
        'Rail': M.dark_steel('Rail', color=(0.30, 0.30, 0.31), rough=0.3, metal=0.95),
        'Rope': M.dark_steel('Rope', color=(0.12, 0.12, 0.12), rough=0.4, metal=0.8),
        'Rubber': M.rubber('Rubber'),
        'Glass': M.glass('Glass'),
        'LensA': M.lens('LensA', (1.0, 0.45, 0.02)),
        'LensR': M.lens('LensR', (1.0, 0.04, 0.02)),
        'LensW': M.lens('LensW', (1.0, 0.93, 0.80)),
    })


def mk(name, fn):
    lvl = LVL[0]
    p = Part(f'{name}_LOD{lvl}')
    fn(p)
    ob = p.build(MATS)
    finish(ob, 0.04 if lvl == 0 else 0.0, 1, 40.0, 40.0, check=False)
    return ob


# =============================================================================
# geometry helpers
# =============================================================================

def member(p, a, b, w, h, mat, up=(0, 0, 1)):
    """A box member from a to b, section w (side) x h (up)."""
    a, b = V(a), V(b)
    d = (b - a)
    n = d.length
    d.normalize()
    u = V(up)
    if abs(d.dot(u)) > 0.98:
        u = V((1, 0, 0))
    s = u.cross(d).normalized()
    u2 = d.cross(s).normalized()
    R = Matrix((d, s, u2)).transposed()
    p.box((a + b) / 2, (n, w, h), mat, rot=R)


def railing(p, x0, x1, y, z, posts=2.0, axis='x'):
    """A handrail along X (axis 'x', at y) or Y (axis 'y', at x = y arg) at deck height z."""
    if LVL[0] >= 2:
        return
    Ln = abs(x1 - x0)
    c = (x0 + x1) / 2

    def at(u, sx, sz):
        return ((u, y, z + sz), (sx, 0.05, 0.05)) if axis == 'x' else ((y, u, z + sz), (0.05, sx, 0.05))
    with p.no_bevel():
        for sz in ((1.1, 0.55) if LVL[0] == 0 else (1.1,)):
            pos, size = at(c, Ln, sz)
            p.box(pos, size, 'Galv')
        if LVL[0] == 0:
            pos, size = at(c, Ln, 0.08)
            p.box(pos, (size[0], size[1], 0.15) if axis == 'x' else (size[0], size[1], 0.15), 'Galv')
        n = max(1, int(Ln / (posts if LVL[0] == 0 else posts * 3)))
        for k in range(n + 1):
            u = min(x0, x1) + k * Ln / n
            p.box((u, y, z + 0.55) if axis == 'x' else (y, u, z + 0.55), (0.05, 0.05, 1.1), 'Galv')


def ladder(p, x, y, z0, z1, side):
    """A caged ladder along Z at (x, y); the cage on the `side` (+-1 along X)."""
    if LVL[0] >= 1:
        if LVL[0] == 1:
            p.box((x, y, (z0 + z1) / 2), (0.08, 0.5, z1 - z0), 'Galv')
        return
    with p.no_bevel():
        for dy in (-0.22, 0.22):
            p.box((x, y + dy, (z0 + z1) / 2), (0.06, 0.05, z1 - z0), 'Galv')
        for k in range(1, int((z1 - z0) / 0.3)):
            p.box((x, y, z0 + k * 0.3), (0.03, 0.44, 0.03), 'Galv')
        for k in range(int((z1 - z0 - 2.5) / 1.5) + 1):
            z = z0 + 2.5 + k * 1.5
            p.box((x + side * 0.75, y, z), (0.04, 0.8, 0.05), 'Galv')
            for dy in (-0.4, 0.4):
                p.box((x + side * 0.375, y + dy, z), (0.75, 0.04, 0.05), 'Galv')
        for dy in (-0.3, 0.3):
            p.box((x + side * 0.75, y + dy, (z0 + 2.5 + z1) / 2), (0.03, 0.03, z1 - z0 - 2.5), 'Galv')


def stair_flight(p, x, y0, y1, z0, z1, w=1.0):
    """A straight stair along Y from (y0, z0) to (y1, z1), width w centred on x, with stringers and handrails."""
    run = y1 - y0
    rise = z1 - z0
    n = max(2, int(round(rise / 0.2)))
    with p.no_bevel():
        for sx in (-1, 1):
            member(p, (x + sx * w / 2, y0, z0 - 0.1), (x + sx * w / 2, y1, z1 - 0.1), 0.06, 0.3, 'Galv', up=(0, 0, 1))
            if LVL[0] == 0:
                member(p, (x + sx * w / 2, y0, z0 + 1.0), (x + sx * w / 2, y1, z1 + 1.0), 0.05, 0.05, 'Galv')
                for f in (0.0, 0.5, 1.0):
                    yy, zz = y0 + run * f, z0 + rise * f
                    p.box((x + sx * w / 2, yy, zz + 0.5), (0.05, 0.05, 1.0), 'Galv')
        if LVL[0] == 0:
            for k in range(n):
                f = (k + 0.5) / n
                p.box((x, y0 + run * f, z0 + rise * f), (w, abs(run) / n + 0.03, 0.04), 'Galv')


# =============================================================================
# fixed: rail stubs
# =============================================================================

def build_rail(name, x):
    def f(p):
        Ln = WIDTH
        p.box((x, 0, RAIL_TOP - 0.02), (0.15, Ln, 0.04), 'Rail')            # head
        p.box((x, 0, RAIL_TOP / 2 - 0.02), (0.05, Ln, RAIL_TOP - 0.06), 'Rail')   # web
        p.box((x, 0, 0.015), (0.32, Ln, 0.03), 'Rail')                       # foot
    return mk(name, f)


# =============================================================================
# Portal: legs, bogies, rail beams, ties, platform, stairs, cable reel
# =============================================================================

def bogie_set(p, x, yc, out):
    """One corner: 8 wheels in 4 two-wheel bogies, 2 equalisers, the main equaliser under the leg foot, a buffer."""
    lvl = LVL[0]
    wz = RAIL_TOP + WHEEL_R
    if lvl == 2:
        p.box((x, yc, 1.4), (1.2, 8.0, 2.4), 'Bogie')
        return
    for k in range(4):
        by = yc - 3.0 + 2.0 * k
        p.box((x, by, wz + 0.15), (1.1, 1.9, 0.75), 'Bogie')                 # bogie frame
        for dy in (-0.5, 0.5):
            if lvl == 0:
                p.lathe([(-0.16, WHEEL_R - 0.03), (-0.11, WHEEL_R + 0.05), (0.13, WHEEL_R + 0.05),
                         (0.16, WHEEL_R - 0.03)], 14, 'DarkSteel', center=(x, by + dy, wz), axis='X')
            else:
                p.lathe([(-0.15, WHEEL_R), (0.15, WHEEL_R)], 10, 'DarkSteel', center=(x, by + dy, wz), axis='X')
        if lvl == 0:
            p.box((x + 0.62, by + 0.4, wz + 0.1), (0.25, 0.6, 0.5), 'Frame')         # drive motor / gearbox
    for k in range(2):
        p.box((x, yc - 2.0 + 4.0 * k, 1.55), (1.2, 3.8, 0.5), 'Bogie')          # equalisers
    p.box((x, yc, 2.1), (1.4, 7.6, 0.6), 'Bogie')                             # main equaliser
    # buffer at the outer end, storm-pin housing at the inner end
    p.box((x, yc + out * 4.15, 1.5), (0.9, 0.3, 0.9), 'Hazard')
    p.cylinder((x, yc + out * 4.3, 1.5), (x, yc + out * 4.5, 1.5), 0.35, 'Rubber', n=12 if lvl == 0 else 8)
    if lvl == 0:
        p.box((x, yc - out * 4.1, 1.2), (0.6, 0.4, 1.4), 'Frame')
        p.cylinder((x + 0.62, yc - out * 4.1, 1.9), (x + 0.62, yc - out * 4.1, 2.2), 0.08, 'LensA', n=8)


def build_portal():
    lvl = LVL[0]
    def f(p):
        for x in (XS, XL):
            for sy in (-1, 1):
                bogie_set(p, x, sy * BOGIE_Y, sy)
            # rail beam joining the two legs on this rail at the portal clear height, knee braces down the legs
            p.box((x, 0, sum(TIE_Z) / 2), (1.8, 2 * LEG_Y + 2.2, TIE_Z[1] - TIE_Z[0]), 'Paint')
            if lvl < 2:
                for sy in (-1, 1):
                    member(p, (x, sy * (LEG_Y - 4.5), TIE_Z[0]), (x, sy * (LEG_Y - 1.0), KNEE_Z), 0.6, 0.6, 'Paint',
                           up=(1, 0, 0))
            for sy in (-1, 1):
                y = sy * LEG_Y
                # leg: tapered box column from its foot to the portal head, diaphragm bands
                h0, h1 = LEG_W / 2, 1.0
                p.loft([[V((x - h0, y - h0, LEG_FOOT)), V((x + h0, y - h0, LEG_FOOT)), V((x + h0, y + h0, LEG_FOOT)),
                         V((x - h0, y + h0, LEG_FOOT))],
                        [V((x - h1, y - h1, HEAD_Z[0])), V((x + h1, y - h1, HEAD_Z[0])), V((x + h1, y + h1, HEAD_Z[0])),
                         V((x - h1, y + h1, HEAD_Z[0]))]], 'Paint')
                if lvl == 0:
                    for z in (26.0, 36.0):
                        h = h0 + (h1 - h0) * (z - LEG_FOOT) / (HEAD_Z[0] - LEG_FOOT) + 0.05
                        p.box((x, y, z), (2 * h, 2 * h, 0.2), 'Paint')
                    # leg number plate and a floodlight on the leg
                    p.cylinder((x - 0.6 * (1 if x < 0 else -1), y, 22.0), (x - 1.4 * (1 if x < 0 else -1), y, 21.6),
                               0.18, 'LensW', n=10)
            # portal head along the quay over the legs
            p.box((x, 0, sum(HEAD_Z) / 2), (2.2, 2 * LEG_Y + 2.2, HEAD_Z[1] - HEAD_Z[0]), 'Paint')
        for sy in (-1, 1):
            y = sy * LEG_Y
            # side tie at the portal clear height, upper side beam, X bracing between them
            p.box((0, y, sum(TIE_Z) / 2), (GAUGE - 1.8, 1.6, TIE_Z[1] - TIE_Z[0]), 'Paint')
            p.box((0, y, sum(HEAD_Z) / 2), (GAUGE - 1.8, 1.8, HEAD_Z[1] - HEAD_Z[0]), 'Paint')
            a0, a1 = (XS + 1.0, y, TIE_Z[1]), (XL - 1.0, y, HEAD_Z[0])
            b0, b1 = (XL - 1.0, y, TIE_Z[1]), (XS + 1.0, y, HEAD_Z[0])
            member(p, a0, a1, 0.9, 1.0, 'Paint', up=(0, 1, 0))
            member(p, b0, b1, 0.9, 1.0, 'Paint', up=(0, 1, 0))
            # knee braces tie -> leg ABOVE the tie (nothing below the portal clear height inside the gauge)
            if lvl < 2:
                for x, s in ((XS, 1), (XL, -1)):
                    member(p, (x + s * 4.0, y, TIE_Z[1]), (x + s * 1.0, y, TIE_Z[1] + 5.0), 0.6, 0.6, 'Paint',
                           up=(0, 1, 0))
        # ---- portal-trolley beams inside the side frames, leg to leg, their rails on top
        xb = XL - 1.05
        for sy in (-1, 1):
            p.box((0, sy * PT_Y, sum(PT_BEAM) / 2), (2 * xb, 0.8, PT_BEAM[1] - PT_BEAM[0]), 'Paint')
            p.box((0, sy * PT_Y, PT_RAIL - 0.1), (2 * xb, 0.18, 0.2), 'DarkSteel')
            if lvl < 2:
                for x in (-xb + 0.2, xb - 0.2):                                    # end stops
                    p.box((x, sy * PT_Y, PT_RAIL + 0.35), (0.4, 0.6, 0.7), 'Hazard')
        # ---- lashing platform: cross beams, two deck fields (opening between them for the vehicles below), railings
        xin = XL - 1.2
        for sx in (-1, 1):
            x0, x1 = sx * 3.6, sx * xin
            xc, xw = (x0 + x1) / 2, abs(x1 - x0)
            if lvl < 2:
                for k in range(5):
                    xx = x0 + (x1 - x0) * k / 4
                    p.box((xx, 0, CLEAR + 0.4), (0.5, 2 * LEG_Y - 1.6, 0.8), 'Paint')    # cross beams
            p.box((xc, 0, DECK - 0.1), (xw, 2 * LEG_Y - 1.6, 0.2), 'Galv' if lvl < 2 else 'Paint')
            railing(p, -(LEG_Y - 0.8), LEG_Y - 0.8, x0, DECK, axis='y')
            if lvl == 0:
                for xs in SLOTS_X:
                    if xs * sx > 0:                                       # lashing-place marks (painted, raised)
                        with p.no_bevel():
                            for yy in (-C_LEN / 2 - 0.1, C_LEN / 2 + 0.1):
                                p.box((xs, yy, DECK + 0.01), (C_WID + 0.3, 0.12, 0.02), 'Yellow')
                            for xx in (xs - C_WID / 2 - 0.1, xs + C_WID / 2 + 0.1):
                                p.box((xx, 0, DECK + 0.01), (0.12, C_LEN + 0.3, 0.02), 'Yellow')
                # lashing-gear bins on the deck by the legs
                for sy in (-1, 1):
                    p.box((sx * (xin - 0.6), sy * (LEG_Y - 2.2), DECK + 0.45), (0.9, 1.4, 0.9), 'Yellow')
        # ---- stair tower on the landward face of the land leg (+y side): ground -> platform deck, over the leg's bogies
        # (outward of the legs' inner faces), clear of the AGVs' crossing between the legs
        if lvl < 2:
            xs0 = XL + LEG_W / 2 + 0.7
            ya, yb = LEG_Y + 5.0, LEG_Y + 5.0 - 5.1
            zs = [0.3, 3.6, 6.9, 10.3, 13.6, DECK]
            for k in range(5):
                xk = xs0 + (k % 2) * 1.05
                y0, y1 = (ya, yb) if k % 2 == 0 else (yb, ya)
                stair_flight(p, xk, y0, y1, zs[k], zs[k + 1])
                yl = y1 + (-0.7 if k % 2 == 0 else 0.7)
                p.box((xs0 + 0.525, yl, zs[k + 1] - 0.05), (2.1, 1.4, 0.1), 'Galv')      # landing
            for yy in (ya + 0.8, yb - 0.8):                                    # tower posts
                for xx in (xs0 - 0.5, xs0 + 1.55):
                    p.box((xx, yy, DECK / 2), (0.2, 0.2, DECK), 'Paint')
            p.box((XL + 1.5, LEG_Y - 0.5, DECK - 0.05), (3.0, 1.6, 0.1), 'Galv')       # bridge to the deck
            # caged ladder up the land leg from the platform to the girder walkway, rest platforms
            ladder(p, XL - 1.3, -LEG_Y + 0.0, DECK, G_BOT + 1.4, -1)
            if lvl == 0:
                for z in (27.0, 37.0):
                    p.box((XL - 1.9, -LEG_Y, z), (1.4, 1.6, 0.08), 'Galv')
                    railing(p, -LEG_Y - 0.8, -LEG_Y + 0.8, XL - 2.6, z, axis='y')
            # walkway across the portal head (land side) under the girders
            p.box((XL, 0, HEAD_Z[1] + 0.05), (2.6, 2 * LEG_Y, 0.1), 'Galv')
        # ---- cable reel on the land leg's landward face (−y leg, above the bogies), the cable into the quay trench
        cx, cy, cz = XL + 2.4, -(LEG_Y + 2.0), 7.0   # the drum (radius 3) outward of the leg's inner face
        nseg = 32 if lvl == 0 else (16 if lvl == 1 else 8)
        p.lathe([(-0.75, 3.0), (-0.6, 3.0), (-0.6, 1.0), (0.6, 1.0), (0.6, 3.0), (0.75, 3.0)], nseg, 'Paint',
                center=(cx, cy, cz), axis='X', mats=['Paint', 'Paint', 'Rope', 'Paint', 'Paint'])
        if lvl < 2:
            p.lathe([(-0.6, 2.3), (0.6, 2.3)], nseg, 'Rope', center=(cx, cy, cz), axis='X', cap0=False, cap1=False)
            p.box((cx - 1.3, cy, cz), (1.6, 1.2, 1.2), 'Frame')                     # bracket to the leg
            p.box((cx + 0.95, cy, cz), (0.6, 1.0, 1.0), 'Frame')                    # reel drive
            p.cylinder((cx, cy, cz - 2.3), (cx, cy, 0.0), 0.06, 'Rope', n=8)        # cable down to the trench
            p.box((cx, cy, 0.3), (0.6, 0.8, 0.6), 'Frame')                          # cable guide
        # electrical room under the sea-side rail beam (seaward of the rail, high above the quay)
        ez = TIE_Z[0] - 1.4
        if lvl < 2:
            p.box((XS - 2.4, 0, ez), (2.6, 6.0, 2.6), 'White')
            p.box((XS - 1.1, 0, TIE_Z[0] - 0.05), (0.6, 4.0, 0.1), 'Frame')       # hanger
            if lvl == 0:
                p.box((XS - 3.71, 1.5, ez - 0.2), (0.04, 1.0, 2.0), 'Frame')
                for k in range(4):
                    p.box((XS - 3.71, -2.2 + k * 0.6, ez + 0.3), (0.04, 0.4, 1.2), 'DarkSteel')
    return mk('Portal', f)


# =============================================================================
# BackGirder (with the A-frame and the machinery house) and the Boom
# =============================================================================

def twin_girder(p, x0, x1, tip_taper=0.0, walk=True, sea_end=False):
    """Twin box girders between x0 < x1 at y = +-G_Y, the trolley rails, side walkways with railings, stiffeners.
    tip_taper: over that length at x0 the girder underside rises (a tapered boom tip)."""
    lvl = LVL[0]
    Ln = x1 - x0
    for sy in (-1, 1):
        y = sy * G_Y
        if tip_taper > 0:
            def ring(x, bot):
                return [V((x, y - G_W / 2, bot)), V((x, y + G_W / 2, bot)), V((x, y + G_W / 2, G_TOP)),
                        V((x, y - G_W / 2, G_TOP))]
            p.loft([ring(x0, G_BOT + 1.4), ring(x0 + tip_taper, G_BOT), ring(x1, G_BOT)], 'Paint')
        else:
            p.box(((x0 + x1) / 2, y, (G_BOT + G_TOP) / 2), (Ln, G_W, G_TOP - G_BOT), 'Paint')
        p.box(((x0 + x1) / 2, y, G_TOP + 0.075), (Ln - 0.4, 0.16, 0.15), 'Rail')
        if lvl == 0:
            for k in range(int(Ln / 4.0) + 1):                                    # outer-web stiffeners
                p.box((x0 + 0.3 + k * (Ln - 0.6) / int(Ln / 4.0), y + sy * (G_W / 2 + 0.03), G_BOT + 1.9),
                      (0.12, 0.06, 2.4 if tip_taper == 0 else 1.6), 'Paint')
        if walk and lvl < 2:
            o = y + sy * (G_W / 2 + 0.55)
            wz = G_BOT + 1.0
            p.box(((x0 + x1) / 2, o, wz), (Ln - 0.6, 1.1, 0.06), 'Galv')
            if lvl == 0:
                for k in range(int(Ln / 3.0) + 1):
                    p.box((x0 + 0.4 + k * (Ln - 0.8) / int(Ln / 3.0), o, wz - 0.25), (0.1, 1.0, 0.45), 'Frame')
            railing(p, x0 + 0.4, x1 - 0.4, o + sy * 0.52, wz)


def build_back_girder():
    lvl = LVL[0]
    x0 = HINGE.x + 0.15
    def f(p):
        twin_girder(p, x0, X_BACK)
        for x in (X_BACK - 0.5, XS + 0.5, XL):                                    # end / portal diaphragms
            p.box((x, 0, G_BOT + 0.6), (0.8, 2 * G_Y, 1.2), 'Paint')
        # hinge lugs at the sea end
        for sy in (-1, 1):
            p.box((x0 + 0.6, sy * G_Y, G_BOT - 0.5), (1.6, G_W + 0.2, 1.2), 'Paint')
        # ---- A-frame: front posts from the sea-leg tops, backstays from the land-leg tops, the apex head
        ay = FS_Y + 0.4
        for sy in (-1, 1):
            top = V((APEX.x, sy * (ay - 0.6), APEX.z - 1.0))
            member(p, (XS, sy * LEG_Y, HEAD_Z[1] - 0.2), top, 1.7, 1.7, 'Paint', up=(1, 0, 0))
            member(p, (XL, sy * LEG_Y, HEAD_Z[1] - 0.2), (APEX.x + 0.8, sy * (ay - 0.6), APEX.z - 0.6), 1.3, 1.3,
                   'Paint', up=(0, 1, 0))
            if lvl < 2:
                # strut between the post and the backstay, a tie across the A at mid height
                pa = V((XS, sy * LEG_Y, HEAD_Z[1])).lerp(top, 0.45)
                pb = V((XL, sy * LEG_Y, HEAD_Z[1])).lerp(V((APEX.x + 0.8, sy * (ay - 0.6), APEX.z - 0.6)), 0.45)
                member(p, pa, pb, 0.6, 0.6, 'Paint', up=(0, 1, 0))
        if lvl < 2:
            pz = HEAD_Z[1] + (APEX.z - HEAD_Z[1]) * 0.45
            member(p, (APEX.x - 1.0, -6.4, pz), (APEX.x - 1.0, 6.4, pz), 0.6, 0.6, 'Paint')
        p.box((APEX.x, 0, APEX.z - 0.2), (2.6, 2 * ay + 0.6, 2.4), 'Paint')       # apex head (top at H_DOWN)
        if lvl == 0:
            for sy in (-1, 1):
                p.lathe([(-0.25, 0.9), (0.25, 0.9)], 20, 'DarkSteel', center=(APEX.x - 1.3, sy * 1.5, APEX.z + 0.2),
                        axis='Y')                                                   # boom-hoist sheaves
                p.box((APEX.x - 1.5, sy * FS_Y, APEX.z - 0.4), (1.2, 0.5, 1.2), 'Paint')    # forestay lugs
            p.cylinder((APEX.x + 0.7, 2.0, APEX.z + 1.0), (APEX.x + 0.7, 2.0, APEX.z + 1.4), 0.15, 'LensR', n=10)   # aviation lamp
            p.box((APEX.x, 0, APEX.z + 1.0), (1.8, 2 * ay - 0.4, 0.06), 'Galv')     # apex platform
            railing(p, APEX.x - 0.9, APEX.x + 0.9, ay - 0.3, APEX.z + 1.0)
            railing(p, APEX.x - 0.9, APEX.x + 0.9, -ay + 0.3, APEX.z + 1.0)
            ladder(p, APEX.x + 1.6, 0.0, G_TOP + 0.6, APEX.z + 1.0, 1)              # ladder up to the apex
        # ---- machinery house at the back end, its platform and the hoist ropes' way
        hx0, hx1 = XL + BACKREACH + 4.6, X_BACK - 0.2
        hc, hl = (hx0 + hx1) / 2, hx1 - hx0
        hw, hh, hz = 11.0, 5.4, G_TOP + 0.3
        p.box((hc, 0, hz - 0.15), (hl + 1.4, hw + 2.0, 0.3), 'Galv' if lvl < 2 else 'Paint')    # platform
        p.box((hc, 0, hz + hh / 2), (hl, hw, hh), 'White')
        p.box((hc, 0, hz + hh + 0.15), (hl + 0.3, hw + 0.3, 0.3), 'Frame')                    # roof edge
        if lvl < 2:
            p.box((hc + 1.5, 2.0, hz + hh + 0.8), (3.0, 2.4, 1.0), 'Galv')                     # roof units
            p.box((hc - 2.5, -2.5, hz + hh + 0.6), (2.0, 1.6, 0.6), 'Galv')
            railing(p, hx0 - 0.6, hx1 + 0.6, -(hw / 2 + 0.9), hz)
            railing(p, hx0 - 0.6, hx1 + 0.6, hw / 2 + 0.9, hz)
            railing(p, -(hw / 2 + 0.9), hw / 2 + 0.9, hx1 + 0.6, hz, axis='y')
        if lvl == 0:
            for sy in (-1, 1):
                p.box((hx0 + 1.5, sy * (hw / 2 + 0.01), hz + 1.1), (1.0, 0.04, 2.2), 'Frame')     # doors
                for k in range(5):                                                               # louvres
                    p.box((hx0 + 3.5 + k * 1.2, sy * (hw / 2 + 0.01), hz + 3.2), (0.8, 0.04, 1.6), 'DarkSteel')
            p.box((hx0 - 0.01, 0, hz + 3.0), (0.04, 3.0, 1.2), 'Glass')                         # sea-side window
            p.box((hx1 + 0.01, 0, hz + 2.6), (0.04, 6.0, 2.6), 'DarkSteel')                      # rear louvre panel
            p.cylinder((hx1, 4.5, hz + hh + 0.3), (hx1, 4.5, hz + hh + 0.7), 0.15, 'LensA', n=10)
            p.cylinder((hx1, -4.5, hz + hh + 0.3), (hx1, -4.5, hz + hh + 0.7), 0.15, 'LensA', n=10)
            # end buffers for the trolley at the back-reach end
            for sy in (-1, 1):
                p.box((hx0 - 1.0, sy * G_Y, G_TOP + 0.5), (0.5, 0.6, 0.7), 'Hazard')
    return mk('BackGirder', f)


def build_boom():
    lvl = LVL[0]
    x1 = HINGE.x - 0.15
    def f(p):
        twin_girder(p, X_TIP, x1, tip_taper=12.0, sea_end=True)
        # hinge: lugs and pins
        for sy in (-1, 1):
            p.box((x1 - 0.8, sy * G_Y, HINGE.z - 0.6), (1.6, G_W + 0.2, 2.4), 'Paint')
            if lvl < 2:
                p.lathe([(-1.1, 0.45), (1.1, 0.45)], 16 if lvl == 0 else 8, 'DarkSteel',
                        center=(HINGE.x, sy * G_Y, HINGE.z), axis='Y')
        # cross ties at the tip and the hinge end (outside the trolley's travel), tip platform with buffers
        p.box((X_TIP + 0.6, 0, G_TOP - 0.6), (1.2, 2 * G_Y + G_W, 1.2), 'Stripe')
        p.box((x1 - 0.4, 0, G_BOT + 0.6), (0.8, 2 * G_Y, 1.2), 'Paint')
        if lvl < 2:
            p.box((X_TIP - 0.9, 0, G_TOP - 1.6), (1.8, 2 * G_Y + 3.4, 0.08), 'Galv')
            railing(p, -(G_Y + 1.7), G_Y + 1.7, X_TIP - 1.75, G_TOP - 1.6, axis='y')
        for sy in (-1, 1):
            p.box((X_TIP + 1.4, sy * G_Y, G_TOP + 0.4), (0.5, 0.6, 0.7), 'Hazard')     # trolley end stops
            # red / white stripes over the last 10 m of the boom (outer webs)
            p.box((X_TIP + 5.0, sy * (G_Y + G_W / 2 + 0.02), G_TOP - 1.0), (10.0, 0.04, 1.8), 'Stripe')
            # forestay pin brackets outside the walkway (outer and inner stays)
            p.box((FS_PIN.x, sy * (G_Y + G_W / 2 + 0.6), G_TOP + 0.1), (1.6, 1.4, 1.0), 'Paint')
            p.box((FS_PIN_IN.x, sy * (G_Y + G_W / 2 + 0.95), G_TOP + 0.1), (1.6, 2.1, 1.0), 'Paint')
        if lvl == 0:
            for sy in (-1, 1):
                p.cylinder((X_TIP + 0.2, sy * 1.0, G_TOP), (X_TIP + 0.2, sy * 1.0, G_TOP + 0.4), 0.15, 'LensR', n=10)
            # boom-hoist rope sheaves at the tip, the boom latch hook on top at the hinge end
            for sy in (-1, 1):
                p.lathe([(-0.2, 0.7), (0.2, 0.7)], 16, 'DarkSteel', center=(X_TIP + 3.0, sy * 0.9, G_TOP + 0.6),
                        axis='Y')
    return mk('Boom', f)


# ---- forestays: two folding links ---------------------------------------------------------------------------------------

def _rot_y(v, theta_deg, about):
    """Rotate authored point v about the Y axis through `about` by theta (raising the boom: -X turns to +Z)."""
    t = math.radians(theta_deg)
    d = V(v) - V(about)
    return V(about) + V((d.x * math.cos(t) + d.z * math.sin(t), d.y, -d.x * math.sin(t) + d.z * math.cos(t)))


def _alpha(v):
    return math.degrees(math.atan2(v.x, v.z))


STAYS = {'': (FS_PIN, FS_Y), 'Inner': (FS_PIN_IN, FS_Y_IN)}   # tag -> (boom pin, plane y)


def _stay(tag):
    pin = STAYS[tag][0]
    k0 = (APEX + pin) / 2
    return pin, k0, (k0 - APEX).length, (pin - k0).length


def forestay_knee(theta, tag=''):
    pin, k0, L1, L2 = _stay(tag)
    B = _rot_y(pin, theta, HINGE)
    A = APEX
    d = (B - A).length
    if d >= L1 + L2 - 1e-6:
        return B, A.lerp(B, L1 / (L1 + L2))
    a = (L1 * L1 - L2 * L2 + d * d) / (2 * d)
    h = math.sqrt(max(0.0, L1 * L1 - a * a))
    u = (B - A) / d
    n = V((u.z, 0, -u.x))                         # perpendicular in the XZ plane
    return B, A + u * a + n * h                   # the knee folds up / landward (one side throughout)


def forestay_angles(theta, tag=''):
    """(phi_u, phi_l) in degrees: the Unity local Euler z of Forestay<tag>Upper and of Forestay<tag>Lower (relative to
    Boom); tag '' = the outer stays, 'Inner' = the inner stays."""
    pin, k0, _, _ = _stay(tag)
    B, Kn = forestay_knee(theta, tag)
    phi_u = _alpha(Kn - APEX) - _alpha(k0 - APEX)
    phi_l = _alpha(Kn - B) - _alpha(k0 - pin) - theta
    return phi_u, phi_l


def build_forestay(name, a, b, y):
    def f(p):
        for sy in (-1, 1):
            member(p, (a.x, sy * y, a.z), (b.x, sy * y, b.z), 0.5, 0.9, 'Paint', up=(0, 1, 0))
            if LVL[0] < 2:
                for c in (a, b):
                    p.lathe([(-0.4, 0.35), (0.4, 0.35)], 12 if LVL[0] == 0 else 6, 'DarkSteel',
                            center=(c.x, sy * y, c.z), axis='Y')
    return mk(name, f)


# =============================================================================
# Trolley, cab, ropes, head, spreader
# =============================================================================

def build_trolley():
    lvl = LVL[0]
    tz = RAIL_T
    def f(p):
        for sx in (-3.0, 3.0):
            for sy in (-1, 1):
                p.box((sx, sy * G_Y, tz + 0.45), (1.5, 0.8, 0.7), 'Frame')
                if lvl < 2:
                    for dx in (-0.4, 0.4):
                        p.lathe([(-0.1, 0.32), (0.1, 0.32)], 14 if lvl == 0 else 8, 'DarkSteel',
                                center=(sx + dx, sy * G_Y, tz + 0.32), axis='Y')
        p.box((0, 0, tz + 1.1), (8.0, 6.8, 0.7), 'Paint')                       # frame
        if lvl < 2:
            for sx in (-1.6, 1.6):                                              # rope sheave housings
                p.box((sx, 0, tz + 1.8), (1.4, 3.0, 0.8), 'Yellow')
            p.box((0, 0, tz + 0.55), (2.4, 2.4, 0.4), 'DarkSteel')              # sheave block over the gap
            railing(p, -3.9, 3.9, -3.35, tz + 1.45, posts=1.6)
            railing(p, -3.9, 3.9, 3.35, tz + 1.45, posts=1.6)
        if lvl == 0:
            p.box((2.8, 1.8, tz + 2.1), (1.6, 1.8, 1.3), 'White')               # electrical box
            for sx in (-4.0, 4.0):                                              # rubber buffers
                for sy in (-1, 1):
                    p.cylinder((sx, sy * G_Y, tz + 0.45), (sx + (0.35 if sx > 0 else -0.35), sy * G_Y, tz + 0.45),
                               0.25, 'Rubber', n=10)
            p.cylinder((0.0, 2.8, tz + 1.45), (0.0, 2.8, tz + 1.9), 0.15, 'LensA', n=10)
            for sy in (-1, 1):                                                  # floodlights under the frame
                p.box((-3.6, sy * 2.6, tz + 0.6), (0.4, 0.5, 0.3), 'Frame')
                p.box((-3.6, sy * 2.6, tz + 0.44), (0.32, 0.42, 0.02), 'LensW')
    return mk('Trolley', f)


CAB_X = (-5.8, -3.0)                         # cab on the trolley's sea side (authored x, relative to the trolley)
CAB_Z = (46.6, G_BOT - 0.2)


def build_cab():
    lvl = LVL[0]
    x0, x1 = CAB_X
    z0, z1 = CAB_Z
    xc, w = (x0 + x1) / 2, 3.0
    def f(p):
        # hangers from the trolley frame down through the girder gap
        for sx in (x0 + 0.4, x1 - 0.4):
            p.box((sx, 0, (z1 + RAIL_T + 0.8) / 2), (0.4, 1.2, RAIL_T + 0.8 - z1), 'Frame')
        p.box((xc, 0, z1 - 0.15), (x1 - x0 + 0.2, w + 0.2, 0.3), 'Frame')        # roof
        p.box((xc + 0.4, 0, (z0 + z1) / 2), (x1 - x0 - 0.8, w, z1 - z0 - 0.3), 'White')   # rear (landward) body
        if lvl < 2:
            # glazed front (sea side) and floor window: the driver looks down at the spreader
            p.box((x0 + 0.35, 0, (z0 + z1) / 2 - 0.1), (0.7, w - 0.1, z1 - z0 - 0.5), 'Glass')
            p.box((xc - 0.2, 0, z0 + 0.03), (x1 - x0 - 1.2, w - 0.6, 0.06), 'Glass')
            for sy in (-1, 1):
                p.box((x0 + 0.35, sy * (w / 2 - 0.05), (z0 + z1) / 2), (0.7, 0.1, z1 - z0 - 0.3), 'Frame')
        else:
            p.box((x0 + 0.4, 0, (z0 + z1) / 2), (0.8, w, z1 - z0 - 0.3), 'Glass')
        if lvl == 0:
            p.box((xc - 0.6, -w / 2 - 0.01, (z0 + z1) / 2 - 0.2), (1.0, 0.04, 1.2), 'Glass')     # side windows
            p.box((xc + 0.6, w / 2 + 0.01, z0 + 1.05), (0.8, 0.04, 2.0), 'Frame')               # door
            p.box((xc, 0, z0 - 0.1), (x1 - x0, w, 0.2), 'Frame')                                # floor frame
            p.cylinder((x0 - 0.1, 1.2, z1 - 0.5), (x0 - 0.5, 1.2, z1 - 0.7), 0.12, 'LensW', n=8)  # work lamps
            p.cylinder((x0 - 0.1, -1.2, z1 - 0.5), (x0 - 0.5, -1.2, z1 - 0.7), 0.12, 'LensW', n=8)
    return mk('Cab', f)


def build_ropes():
    def f(p):
        pts = [(sx, sy) for sx in (-0.9, 0.9) for sy in (-0.9, 0.9)]
        for sx, sy in pts:
            if LVL[0] < 2:
                for d in ((-0.08, 0.0), (0.08, 0.0)) if LVL[0] == 0 else ((0.0, 0.0),):
                    p.cylinder((sx + d[0], sy, ROPES_TOP), (sx + d[0], sy, HEAD_TOP), 0.03, 'Rope', n=6)
            else:
                p.box((sx, sy, (ROPES_TOP + HEAD_TOP) / 2), (0.1, 0.06, ROPES_TOP - HEAD_TOP), 'Rope')
    return mk('Ropes', f)


def build_head():
    lvl = LVL[0]
    def f(p):
        p.box((0, 0, HEAD_TOP - 0.5), (2.4, 2.6, 1.0), 'Yellow')                   # head block
        if lvl < 2:
            for sx in (-0.9, 0.9):
                p.lathe([(-1.0, 0.5), (1.0, 0.5)], 16 if lvl == 0 else 8, 'DarkSteel',
                        center=(sx, 0, HEAD_TOP - 0.25), axis='Y')
            for sx in (-0.7, 0.7):                                                 # links down to the spreader
                for sy in (-0.9, 0.9):
                    p.box((sx, sy, HEAD_TOP - 1.25), (0.2, 0.2, 0.7), 'DarkSteel')
    return mk('Head', f)


def build_spreader():
    lvl = LVL[0]
    z0 = SOCKET_Z
    hl = C_LEN / 2
    def f(p):
        p.box((0, 0, z0 + 0.75), (2.0, 5.6, 0.9), 'Yellow')                          # main frame
        for sx in (-0.55, 0.55):                                                      # telescope housings
            p.box((sx, 0, z0 + 0.6), (0.45, 2 * hl - 0.8 - 2 * TELESCOPE, 0.55), 'Yellow')
        if lvl < 2:
            p.box((0.0, 1.6, z0 + 1.35), (1.2, 1.4, 0.4), 'DarkSteel')                   # hydraulic power pack
        if lvl == 0:
            p.box((0.0, -1.8, z0 + 1.3), (0.8, 0.9, 0.3), 'Frame')                       # junction box
            for sy in (-1, 1):
                p.cylinder((0.9, sy * 1.2, z0 + 1.25), (0.9, sy * 1.5, z0 + 1.25), 0.06, 'LensA', n=8)
    return mk('Spreader', f)


def build_spreader_end(name, sy):
    """One telescopic end beam (sy -1: SpreaderEnd_A, Unity +Z; +1: SpreaderEnd_B) with its twistlocks, flippers and
    the beam stub that slides in the main frame; at rest extended to 40 ft."""
    lvl = LVL[0]
    z0 = SOCKET_Z
    hl = C_LEN / 2
    def f(p):
        p.box((0, sy * (hl - 0.2), z0 + 0.4), (C_WID, 0.4, 0.8), 'Yellow')
        for sx in (-0.55, 0.55):                                                    # the sliding beam
            p.box((sx, sy * (hl - 0.4 - TELESCOPE / 2 - 0.4), z0 + 0.6), (0.38, TELESCOPE + 0.8, 0.48), 'Yellow')
        if lvl < 2:
            for sx in (-1, 1):
                cx, cy = sx * C_PX / 2, sy * C_PZ / 2
                p.cylinder((cx, cy, z0 + 0.02), (cx, cy, z0 - 0.12), 0.07, 'DarkSteel', n=8)   # twistlocks
                p.box((sx * (C_WID / 2 + 0.06), sy * (hl - 0.1), z0 + 1.05), (0.12, 0.5, 0.9), 'Hazard')   # flippers
    return mk(name, f)


# =============================================================================
# Portal trolley (the second trolley over the platform), its ropes and head with the spreader
# =============================================================================

def build_portal_trolley():
    lvl = LVL[0]
    tz = PT_RAIL
    def f(p):
        for sy in (-1, 1):                                                     # end carriages on the rails
            p.box((0, sy * PT_Y, tz + 0.4), (3.6, 0.7, 0.8), 'Frame')
            if lvl < 2:
                for sx in (-1.2, 1.2):
                    p.lathe([(-0.1, 0.3), (0.1, 0.3)], 14 if lvl == 0 else 8, 'DarkSteel',
                            center=(sx, sy * PT_Y, tz + 0.3), axis='Y')
        for sx in (-1.3, 1.3):                                                 # cross girders over the platform
            p.box((sx, 0, tz + 1.0), (0.7, 2 * PT_Y + 0.4, 0.9), 'Paint')
        p.box((0, 0, tz + 0.2), (1.8, 1.8, 0.6), 'DarkSteel')                  # sheave block between them
        if lvl < 2:
            p.box((0, 2.2, tz + 1.8), (2.2, 2.6, 1.2), 'White')                # hoist drive house
            for sx in (-1, 1):
                p.box((sx * 0.7, -1.8, tz + 1.65), (0.9, 1.2, 0.5), 'Yellow')  # sheave housings
        if lvl == 0:
            for sx in (-1.8, 1.8):                                             # rubber buffers
                for sy in (-1, 1):
                    p.cylinder((sx, sy * PT_Y, tz + 0.4), (sx + (0.3 if sx > 0 else -0.3), sy * PT_Y, tz + 0.4),
                               0.22, 'Rubber', n=10)
            p.cylinder((0.0, -PT_Y + 0.8, tz + 1.45), (0.0, -PT_Y + 0.8, tz + 1.85), 0.14, 'LensA', n=10)
    return mk('PortalTrolley', f)


def build_portal_ropes():
    def f(p):
        for sx in (-0.7, 0.7):
            for sy in (-0.7, 0.7):
                if LVL[0] < 2:
                    p.cylinder((sx, sy, PT_ROPES), (sx, sy, PT_HEAD_TOP), 0.03, 'Rope', n=6)
                else:
                    p.box((sx, sy, (PT_ROPES + PT_HEAD_TOP) / 2), (0.1, 0.06, PT_ROPES - PT_HEAD_TOP), 'Rope')
    return mk('PortalRopes', f)


def build_portal_head():
    lvl = LVL[0]
    z0 = PT_SOCKET
    hl = C_LEN / 2
    def f(p):
        p.box((0, 0, PT_HEAD_TOP - 0.4), (1.9, 2.0, 0.8), 'Yellow')               # head block
        if lvl < 2:
            for sx in (-0.6, 0.6):                                                 # links down to the spreader
                p.box((sx, 0, (PT_HEAD_TOP - 0.8 + z0 + 0.9) / 2), (0.2, 0.2, PT_HEAD_TOP - 0.8 - z0 - 0.9), 'DarkSteel')
        p.box((0, 0, z0 + 0.6), (1.8, 4.4, 0.6), 'Yellow')                         # spreader main frame
        for sx in (-0.5, 0.5):                                                     # its beams to the end beams
            p.box((sx, 0, z0 + 0.45), (0.38, 2 * hl - 0.8, 0.45), 'Yellow')
        for sy in (-1, 1):                                                         # end beams at 40 ft
            p.box((0, sy * (hl - 0.2), z0 + 0.4), (C_WID, 0.4, 0.8), 'Yellow')
            if lvl < 2:
                for sx in (-1, 1):
                    cx, cy = sx * C_PX / 2, sy * C_PZ / 2
                    p.cylinder((cx, cy, z0 + 0.02), (cx, cy, z0 - 0.12), 0.07, 'DarkSteel', n=8)   # twistlocks
                    if lvl == 0:
                        p.box((sx * (C_WID / 2 + 0.06), sy * (hl - 0.1), z0 + 1.05), (0.12, 0.5, 0.9), 'Hazard')   # flippers
    return mk('PortalHead', f)


# =============================================================================
# assembly, rig, look
# =============================================================================

PIVOTS = {
    'Rail_Sea': ((XS, 0, 0), None), 'Rail_Land': ((XL, 0, 0), None), 'Bridge': ((0, 0, 0), None),
    'Portal': ((0, 0, 0), 'Bridge'), 'BackGirder': ((0, 0, G_BOT), 'Bridge'),
    'Boom': (tuple(HINGE), 'Bridge'), 'ForestayUpper': (tuple(APEX), 'Bridge'),
    'ForestayLower': (tuple(FS_PIN), 'Boom'), 'ForestayInnerUpper': (tuple(APEX), 'Bridge'),
    'ForestayInnerLower': (tuple(FS_PIN_IN), 'Boom'),
    'Trolley': ((0, 0, TROLLEY_Z), 'Bridge'), 'Cab': ((sum(CAB_X) / 2, 0, CAB_Z[1]), 'Trolley'),
    'Ropes': ((0, 0, ROPES_TOP), 'Trolley'), 'Head': ((0, 0, HEAD_TOP), 'Trolley'),
    'Spreader': ((0, 0, SOCKET_Z + 1.2), 'Head'),
    'SpreaderEnd_A': ((0, -(C_LEN / 2 - 0.2), SOCKET_Z + 0.4), 'Spreader'),
    'SpreaderEnd_B': ((0, C_LEN / 2 - 0.2, SOCKET_Z + 0.4), 'Spreader'),
    'PortalTrolley': ((0, 0, PT_RAIL), 'Bridge'), 'PortalRopes': ((0, 0, PT_ROPES), 'PortalTrolley'),
    'PortalHead': ((0, 0, PT_HEAD_TOP), 'PortalTrolley'),
}


def sockets():
    s = {'RailSea': (XS, 0, 0), 'RailLand': (XL, 0, 0), 'HookSocket': (0, 0, SOCKET_Z),
         'HookSocket_20A': (0, -TELESCOPE, SOCKET_Z), 'HookSocket_20B': (0, TELESCOPE, SOCKET_Z),
         'OutreachEnd': (XS - OUTREACH, 0, SOCKET_Z), 'BackreachEnd': (XL + BACKREACH, 0, SOCKET_Z)}
    for i, x in enumerate(SLOTS_X, 1):
        s[f'BackreachSlot_{i}'] = (x, 0, DECK)
    s['PortalHookSocket'] = (0, 0, PT_SOCKET)
    return s


SOCKET_PARENT = {'RailSea': None, 'RailLand': None, 'HookSocket': 'Head', 'HookSocket_20A': 'Spreader',
                 'HookSocket_20B': 'Spreader', 'OutreachEnd': 'Boom',
                 'BackreachEnd': 'Bridge', 'PortalHookSocket': 'PortalHead'}


def build_level(lvl):
    LVL[0] = lvl
    return {
        'Rail_Sea': build_rail('Rail_Sea', XS), 'Rail_Land': build_rail('Rail_Land', XL),
        'Portal': build_portal(), 'BackGirder': build_back_girder(), 'Boom': build_boom(),
        'ForestayUpper': build_forestay('ForestayUpper', APEX, _stay('')[1], FS_Y),
        'ForestayLower': build_forestay('ForestayLower', _stay('')[1], FS_PIN, FS_Y),
        'ForestayInnerUpper': build_forestay('ForestayInnerUpper', APEX, _stay('Inner')[1], FS_Y_IN),
        'ForestayInnerLower': build_forestay('ForestayInnerLower', _stay('Inner')[1], FS_PIN_IN, FS_Y_IN),
        'Trolley': build_trolley(), 'Cab': build_cab(), 'Ropes': build_ropes(), 'Head': build_head(),
        'Spreader': build_spreader(), 'SpreaderEnd_A': build_spreader_end('SpreaderEnd_A', -1),
        'SpreaderEnd_B': build_spreader_end('SpreaderEnd_B', 1),
        'PortalTrolley': build_portal_trolley(), 'PortalRopes': build_portal_ropes(), 'PortalHead': build_portal_head(),
    }


def rig(levels):
    root = K.empty(NAME, (0, 0, 0), size=4.0, display='ARROWS')
    nodes = {n: K.empty(n, pv, size=1.0) for n, (pv, _) in PIVOTS.items()}
    socks = {n: K.empty(n, p, size=0.6, display='CUBE') for n, p in sockets().items()}
    bpy.context.view_layer.update()
    for lv in levels:
        for n, ob in lv.items():
            K.bake_into(ob, nodes[n])
    bpy.context.view_layer.update()
    for n, (_, parent) in PIVOTS.items():
        K.parent_keep_local(nodes[n], nodes[parent] if parent else root)
    for n, s in socks.items():
        par = SOCKET_PARENT.get(n, 'Bridge')
        K.parent_keep_local(s, nodes[par] if par else root)
    bpy.context.view_layer.update()
    return root, nodes, socks


def pose(nodes, theta=0.0, trolley_x=0.0, drop=0.0):
    """Preview pose: boom angle (deg), trolley authored x offset, hoist drop (m)."""
    nodes['Boom'].rotation_euler = (0, math.radians(theta), 0)
    for tag in STAYS:
        pu, pl = forestay_angles(theta, tag)
        nodes[f'Forestay{tag}Upper'].rotation_euler = (0, math.radians(pu), 0)
        nodes[f'Forestay{tag}Lower'].rotation_euler = (0, math.radians(pl), 0)
    nodes['Trolley'].location = V((trolley_x, 0, TROLLEY_Z))
    nodes['Head'].location = V((0, 0, HEAD_TOP - TROLLEY_Z - drop))
    rl = ROPES_TOP - HEAD_TOP
    nodes['Ropes'].scale = (1, 1, (rl + drop) / rl)
    bpy.context.view_layer.update()


def max_z(objs):
    return float(L.bounds(objs)[1][2])


def side_silhouettes(objs, nodes, out_dir, quick):
    """Side view (along the quay) in black fill: boom down (working) and boom up, as one image beside the reference."""
    scene = bpy.context.scene
    keep = set(objs)
    saved = {o: o.hide_render for o in scene.objects if o.type == 'MESH'}
    for o in saved:
        o.hide_render = o not in keep
    tiles = []
    d = os.path.join(L.preview_dir(NAME, out_dir), '_sil.png')
    for theta, tx in ((0.0, 0.0), (RAISE, XL + BACKREACH)):
        pose(nodes, theta, tx)
        cam = L._camera(scene, f'Sil_{int(theta)}', (-12, -400, 58), (-12, 0, 58), ortho=140.0)
        a = L._render(scene, cam, d, (512, 512), 4, alpha=True)
        import numpy as np
        tiles.append(np.repeat(1.0 - a[..., 3:4], 3, axis=2))
    pose(nodes)
    for o, h in saved.items():
        o.hide_render = h
    path = os.path.join(L.preview_dir(NAME, out_dir), 'silhouette-side.jpg')
    L.save_sheet(tiles, 2, path, tile=512)
    print(f'[look] side silhouettes (boom down | boom up {RAISE:.0f} deg) -> {path}')
    return path


def look(args):
    build_materials()
    levels = [build_level(l) for l in range(3)]
    root, nodes, socks = rig(levels)
    lod_objs = [list(lv.values()) for lv in levels]
    model = lod_objs[0]

    # measurements on the built geometry (authored frame)
    portal = levels[0]['Portal']
    import numpy as np
    co = L.world_coords([portal])
    inner = co[(np.abs(co[:, 0]) < XL - 1.6) & (np.abs(co[:, 1]) < LEG_Y - 0.5) & (co[:, 2] > 6.0)]
    clear = float(inner[:, 2].min())
    low = co[co[:, 2] < 2.5]
    width = float(low[:, 1].max() - low[:, 1].min())
    # the legs' feet (their columns' lowest vertices: the clear width along the quay where the vehicles pass)
    legs = co[(np.abs(co[:, 2] - LEG_FOOT) < 0.05) & (np.abs(co[:, 0] - XS) < 1.2)]
    leg_clear = float(2 * np.abs(legs[:, 1]).min())
    h_down = max_z(model)
    pose(nodes, RAISE, XL + BACKREACH)
    h_up = max_z(model)
    pose(nodes)
    wpos = {n: tuple(s.matrix_world.translation) for n, s in socks.items()}
    U = {n: L.to_unity(p, 0) for n, p in wpos.items()}
    values = {
        'rail_gauge': U['RailSea'][0] - U['RailLand'][0],
        'outreach': U['OutreachEnd'][0] - U['RailSea'][0],
        'backreach': U['RailLand'][0] - U['BackreachEnd'][0],
        'lift_height': U['HookSocket'][1],
        'hoist_below_rail': BELOW,
        'portal_clear_height': clear,
        'boom_down_height': h_down,
        'boom_up_height': h_up,
        'boom_raise_deg': RAISE,
        'gantry_width': width,
        'crane_spacing': L.value(NAME, 'crane_spacing'),
        'leg_clear_along_quay': leg_clear,
        'platform_deck_height': U['BackreachSlot_1'][1],
        'platform_places': len(SLOTS_X),
        'trolley_travel_sea': U['OutreachEnd'][0],
        'trolley_travel_land': U['BackreachEnd'][0],
        'spreader_telescope': TELESCOPE,
        'forestays_per_side': len(STAYS),
        'portal_trolley_rail': PT_RAIL,
        'portal_trolley_lift': U['PortalHookSocket'][1],
    }
    info = ['forestay angles (theta: phi_u, phi_l, Unity local Euler z in deg):'] + [
        '  %2d: outer %+7.2f %+7.2f   inner %+7.2f %+7.2f' % ((t,) + forestay_angles(t) + forestay_angles(t, 'Inner')) for t in range(0, int(RAISE) + 1, 10)]
    info += ['nodes (Unity local position of each pivot in its parent):']
    for n, ob in nodes.items():
        info.append(f'  {n:<14} parent {ob.parent.name:<10} ' + '(%.3f, %.3f, %.3f)' % L.to_unity(ob.location, 0))
    info += ['triangles per node (LOD0 / LOD1 / LOD2):'] + [
        f'  {n:<14} ' + ' / '.join(str(K.tri_count(lv[n])) for lv in levels) for n in levels[0]]
    ok = L.check(NAME, {NAME: lod_objs}, wpos, values, info=info)
    if args.no_render:
        return ok

    # scale props for the close-ups: a 1.75 m person and 40 ft containers (sizes from Container40.json)
    coll = K.collection('ScaleProps')
    person = KM.scale_figure(coll, (XS + 2.6, -(LEG_Y + 5.4), 0.0), 0.4)
    person.scale = (L.PERSON_H / 1.78,) * 3
    person2 = KM.scale_figure(coll, (SLOTS_X[2] + 2.0, 3.0, DECK), 1.2)
    person2.scale = (L.PERSON_H / 1.78,) * 3
    boxes = [L._box('Container40_ground', (C_WID, C_LEN, C_HGT), (-6.0, 0.0, 0.0), (0.55, 0.16, 0.08), coll),
             L._box('Container40_hook', (C_WID, C_LEN, C_HGT), (0.0, 0.0, SOCKET_Z - C_HGT), (0.10, 0.32, 0.55), coll)]
    for i, x in enumerate(SLOTS_X):
        if i in (0, 1, 4):
            boxes.append(L._box(f'Container40_slot{i + 1}', (C_WID, C_LEN, C_HGT), (x, 0.0, DECK),
                                ((0.40, 0.07, 0.04), (0.05, 0.14, 0.32), (0.06, 0.24, 0.10))[i % 3], coll))
    props = [person, person2] + boxes
    allm = model + props
    extras = [
        dict(name='bogie, person, 40 ft', loc=(XS + 11, -27, 3.5), target=(XS, -12, 2.5), lens=35, objs=allm),
        dict(name='trolley, cab, spreader + 40 ft', loc=(7, -7, 36), target=(-2, 0, 47), lens=24, objs=allm),
        dict(name='lashing platform, 6 places, portal trolley', loc=(9, -26, 30), target=(0, 0, 20), lens=35, objs=allm),
        dict(name='A-frame apex, forestays', loc=(-40, -38, 80), target=(-16, 0, 62), lens=35, objs=allm),
        dict(name='machinery house, back-reach', loc=(62, -32, 66), target=(40, 0, 55), lens=35, objs=allm),
        dict(name='boom tip', loc=(-98, -22, 60), target=(-78, 0, 52), lens=35, objs=allm),
    ]
    # a 130 m model: the studio's area lights are sized for <= 16 m, so add a sun; cameras need a farther clip
    sun = bpy.data.objects.new('LookSun', bpy.data.lights.new('LookSun', 'SUN'))
    sun.data.energy = 3.5
    sun.data.angle = math.radians(2.0)
    sun.rotation_euler = (math.radians(50), 0, math.radians(-35))
    bpy.context.scene.collection.objects.link(sun)
    cam0 = KM.camera

    def far_camera(*a, **k):
        c = cam0(*a, **k)
        c.data.clip_end = 3000.0
        return c
    KM.camera = far_camera
    L.contact_sheet(NAME, model, args.out, lods=lod_objs[1:], extras=extras, quick=args.quick)
    side_silhouettes(model, nodes, args.out, args.quick)
    return ok


# texel weights: LOD0 parts by how much they are seen; the proxy levels get few texels (they are seen from afar)
WEIGHTS = {'Rail_Sea': 0.5, 'Rail_Land': 0.5, 'Ropes': 0.15, 'Cab': 2.0, 'Head': 1.6, 'Spreader': 1.6,
           'SpreaderEnd_A': 1.6, 'SpreaderEnd_B': 1.6, 'Trolley': 1.4, 'PortalTrolley': 1.4, 'PortalHead': 1.6,
           'PortalRopes': 0.15}
UV_MARGIN = 0.002                            # island gap in UV units (atlas_unwrap margin_method 'FRACTION')
LEVEL_WEIGHT = (1.0, 0.5, 0.4)
# thin proxies (rails, rope falls, forestay links, spreader ends) keep LOD0's weight or more: narrower than a texel
# they would not bake at all (the fallback grey)
THIN = {'Rail_Sea': 3.0, 'Rail_Land': 3.0, 'Ropes': 4.0, 'PortalRopes': 4.0, 'ForestayUpper': 1.6, 'ForestayLower': 1.6,
        'ForestayInnerUpper': 1.6, 'ForestayInnerLower': 1.6, 'Head': 1.2, 'SpreaderEnd_A': 1.4, 'SpreaderEnd_B': 1.4}
PROXY_REACH = (0.6, 1.2)                     # how far (m) LOD1 / LOD2 surfaces look inwards for the LOD0 surface


def bake(args, out_dir, build_dir):
    scene = bpy.context.scene
    build_materials()
    levels = [build_level(l) for l in range(3)]
    lod0 = list(levels[0].values())
    proxies = [ob for lv in levels[1:] for ob in lv.values()]
    weights = {}
    for l, lv in enumerate(levels):
        for n, ob in lv.items():
            weights[ob.name] = THIN[n] if l and n in THIN else WEIGHTS.get(n, 1.0) * LEVEL_WEIGHT[l]
    K.atlas_unwrap(lod0 + proxies, margin=UV_MARGIN, weights=weights, margin_method='FRACTION')
    scene.world = bpy.data.worlds.new('BakeWorld')
    try:
        scene.world.light_settings.distance = 2.0
    except AttributeError:
        pass
    for o in proxies:                                # the proxies must not shade LOD0's occlusion
        o.hide_render = True
    # the bake's bleed stays below half the island gap: each object's margin would paint over its neighbours
    paths = K.bake_texture_set(lod0, out_dir, NAME, args.bake, args.save, margin=max(1, int(UV_MARGIN * args.bake / 2)),
                               atlas=lod0 + proxies)
    for o in proxies:
        o.hide_render = False
    maps = [(paths['albedo'], 'rgb', (0.30, 0.30, 0.30, 1)), (paths['emission'], 'rgb', (0, 0, 0, 1)),
            (paths['metallic'], 'rgba', (0, 0, 0, 0.3)), (paths['normal'], 'normal', (0.5, 0.5, 1.0, 1)),
            (paths['occlusion'], 'rgb', (0.6, 0.6, 0.6, 1))]
    jobs = [(lv[n], [levels[0][n]], PROXY_REACH[l - 1]) for l, lv in enumerate(levels) if l for n in lv]
    K.transfer_to_proxies(jobs, maps, margin=max(1, int(UV_MARGIN * args.save / 2)), extrusion=0.25,
                          atlas=lod0 + proxies)
    K.assign_single_material(lod0 + proxies, K.make_runtime_material(NAME, paths))
    print(f'[{NAME}] triangles per LOD (renderers):')
    for l, lv in enumerate(levels):
        print(f'    LOD{l}  {sum(K.tri_count(o) for o in lv.values()):>7}  ({len(lv)})')
    root, nodes, socks = rig(levels)
    K.export_fbx(root, os.path.join(out_dir, NAME + '.fbx'))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build_dir, NAME + '.blend'))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    args = L.parse(L.add_args(ap))
    if args.baked:
        L.baked_main(NAME, args.out, BUILD_DIR, quick=args.quick, distances=(60.0, 200.0))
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
        out_dir = args.out or OUT_DIR
        build_dir = args.out or BUILD_DIR
        os.makedirs(out_dir, exist_ok=True)
        os.makedirs(build_dir, exist_ok=True)
        bake(args, out_dir, build_dir)
        print(f'[sts_crane] done in {time.time() - t0:.1f}s')
        return
    ok = look(args)
    print(f'[sts_crane] look done in {time.time() - t0:.1f}s')
    if not ok:
        sys.exit(1)


if __name__ == '__main__':
    main()
