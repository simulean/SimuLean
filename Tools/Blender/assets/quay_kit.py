"""
SimuLean kit: quay dressing of a container terminal -- the quay edge, a mooring bollard, a high-mast light, the crane
rail and its end stop, a lashing cage and a stack of hatch-cover rests.  Generic, no brands or signage.  One FBX per
piece in Art/Models/QuayKit/, one shared atlas / material (QuayKit.mat), as the TruckTrailer kit.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/quay_kit.py --
            [--bake 2048] [--save 1024] [--quick] [--cpu] [--no-render] [--look | --baked] [--out DIR]

Frame (kit rules): authored +X = Unity +X, authored +Y = Unity +Z, authored +Z = Unity +Y; exported turned 180 deg
(simulean_modular.rotate_to_export).  Unity position of (x, y, z) is (x, z, y).  The quay runs along Unity X, the
water is on Unity -Z (the front, the default camera's side), the apron on +Z, apron level y = 0.  Metres.
Sizes, sockets and budgets per piece: specs/QuayKit.json (`pieces`); the lashing cage's footprint from
specs/Container20.json.

QuayEdge     segment, tiles along Unity +X over [0, 20]: concrete capping beam 1.50 m deep (Unity z -0.30 .. 1.50,
             y -1.50 .. 0) projecting 0.30 m over the quay wall (face at z 0, down to y -8.0; water 4.5 m below the
             apron, a darker tidal band above it),
             a 0.25 m painted kerb with a steel edge angle; a cone fender at x 5 (black rubber cone behind a dark
             steel frontal panel 2.0 x 2.3 m with black PE pads, chains; front 1.05 m before the coping); a ladder recess at x 15 (0.8 m wide,
             rungs from the wall foot to the apron, grab handles 1.0 m above it).  Pivot: apron level at the coping
             front edge line, x 0.  The segment is open at both ends (no caps).
             BerthLine (0, 0, -1.35): the berthing line (the fender fronts at apron level), where a moored ship's
             hull side lies.  The sea-side crane rail centre is 3.0 m behind the quay face (sea_rail_setback).
Bollard      tee-head mooring bollard 0.72 m high on a 0.75 m base plate with anchor bolts; horns along Unity X.
             RopeSocket (0, 0.45, 0): the waist where a mooring line sits.
MastLight    30 m high mast: concrete plinth, flanged base, tapering 16-sided shaft (dia 0.64 -> 0.22), access door,
             a 2.8 m lamp ring with eight floodlights tilted down, a finial.  LampRing (0, 29.2, 0).
CraneRail    segment, tiles along Unity +X over [0, 6]: a crane rail (head 0.15 m) on a sole plate in a channel of the
             rail beam, clips every 0.75 m; the rail head 0.01 m above the apron.  Pivot: apron level on the rail
             centre line, x 0.  RailTop (0, 0.01, 0).
RailStop     the rail's end stop: a hazard-painted steel block on a bolted base plate over the rail end, a
             polyurethane buffer facing Unity +X (along the rail).  Pivot: apron level at the buffer face, which is
             x 0; BufferFace (0, 0.60, 0) is the buffer's centre.
LashingCage  20 ft lashing-gear cage: corner posts with ISO corner castings (so a spreader or forklift moves it), a
             tread-plate floor, mesh sides of bars, an end gate, twistlock bins and a bundle of lashing rods.  Base
             (0, 0, 0); length along Unity Z, as a container.
HatchRests   three steel trestles stacked for storage (each 2.40 x 1.10 x 0.75 m: skids, legs, a top beam with a
             rubber pad, stacking lugs); a hatch cover set down on the apron rests on them.  TopSocket on top.
AgvRack      a lifting AGV's container rack (AGV buffer at a yard block's sea end): two rows of three posts 3.5 m apart
             in the clear on base plates, hazard-banded at the foot, joined along each side by a top beam; each post
             carries a cantilever arm reaching 0.8 m in under the box's bottom side rail.  The arms' top is just under
             the AGV's raised deck (specs/ContainerAgv.json: deck_top + lift_stroke) and their underside above its
             container guides at rest: an AGV lowering its deck leaves the box on the arms and drives out under them,
             one driving in lowered lifts it off.  Length along Unity Z, as a container; pivot on the floor at the
             centre.  Place (0, arm_top, 0): where a box's bottom rests.
LOD2 one renderer each.  The segments are not decimated (their open ends must keep meeting); far LODs drop details.

    --look    no bake: LODs with the source materials, the spec check per piece (exit code 1 on a miss) and one
              contact sheet: the pieces dressed on a preview apron block, the mast in its own tiles
"""

import os
import sys
import argparse
import time
from math import pi, sin, cos, radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import V, Part, finish, fillet  # noqa: E402
import tugger_train as TT                   # noqa: E402  (Vehicle, LOD assembly, bake, export)

NAME = 'QuayKit'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir(NAME)
BUILD_DIR = os.path.join(KIT, 'build')
SPEC = L.load_spec(NAME)


def val(piece, key):
    v = SPEC['pieces'][piece]['values'][key]
    return v[0] if isinstance(v, list) else v


QE_LEN = val('QuayEdge', 'period_x')
CAP_D, COPING, KERB = val('QuayEdge', 'capping_beam_depth'), val('QuayEdge', 'coping_overhang'), \
    val('QuayEdge', 'kerb_height')
FENDER_X, LADDER_X, WALL_Z = val('QuayEdge', 'fender_x'), val('QuayEdge', 'ladder_x'), val('QuayEdge', 'wall_bottom')
FENDER_FRONT = -COPING - val('QuayEdge', 'fender_projection')
WATER = -val('QuayEdge', 'deck_above_water')               # water level (apron = 0)
RAIL_SETBACK = val('QuayEdge', 'sea_rail_setback')         # quay face -> sea-side crane rail centre
MAST_H, RING_D, MAST_D = val('MastLight', 'height'), val('MastLight', 'ring_diameter'), val('MastLight', 'base_diameter')
RAIL_LEN, RAIL_TOP, CLIP = val('CraneRail', 'period_x'), val('CraneRail', 'rail_top'), val('CraneRail', 'clip_pitch')
BUF_Z = val('RailStop', 'buffer_centre_height')
CAGE_H = val('LashingCage', 'height')
C20_L, C20_W = L.value('Container20', 'length'), L.value('Container20', 'width')
C20_PX, C20_PZ = L.value('Container20', 'corner_pitch_x'), L.value('Container20', 'corner_pitch_z')
CC = (L.value('Container20', 'corner_casting_width'), L.value('Container20', 'corner_casting_length'),
      L.value('Container20', 'corner_casting_height'))
TRESTLE_H = val('HatchRests', 'trestle_height')
ARM_TOP, ARM_BOTTOM = val('AgvRack', 'arm_top'), val('AgvRack', 'arm_bottom')
RACK_CLEAR, ARM_REACH, POST_PITCH = val('AgvRack', 'clear_width'), val('AgvRack', 'arm_reach'), val('AgvRack', 'post_pitch')

MATS = TT.MATS
WEIGHTS = TT.WEIGHTS
YELLOW = (0.80, 0.52, 0.01)


def build_materials():
    MATS.clear()
    MATS.update({
        'Concrete': M.concrete('Concrete', color=(0.36, 0.35, 0.33)),
        'Wet': M.concrete('Wet', color=(0.10, 0.11, 0.09), rough=0.6),
        'Hazard': M.paint('Hazard', YELLOW, rough=0.45, wear=1.2, color_fn=M.hazard_fn(YELLOW, width=0.30)),
        'Yellow': M.paint('Yellow', YELLOW, rough=0.42, wear=1.0),
        'Dark': M.paint('Dark', (0.03, 0.032, 0.035), rough=0.5, wear=1.2),
        'Grey': M.paint('Grey', (0.30, 0.32, 0.33), rough=0.45, wear=0.8),
        'Steel': M.galvanised('Steel'),
        'Rail': M.dark_steel('Rail', color=(0.12, 0.11, 0.10), rough=0.5),
        'Rubber': M.rubber('Rubber'),
        'PE': M.plastic('PE', color=(0.035, 0.036, 0.038), rough=0.55),           # UHMW-PE face pads, black
        'Deck': M.tread_plate('Deck'),
        'Black': M.plastic('Black', color=(0.018, 0.018, 0.02), rough=0.45),
        'LensW': M.lens('LensW', (1.0, 0.95, 0.85)),
        'Proxy': M.plastic('Proxy'),
    })


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


mk = TT.mk


def piece(name, parts, plan, sockets):
    return TT.Vehicle(name, {None: parts}, {}, {}, sockets, plan)


# =============================================================================
# pieces
# =============================================================================

def build_quay_edge():
    lx0, lx1 = LADDER_X - 0.40, LADDER_X + 0.40
    spans = ((0.0, lx0), (lx1, QE_LEN))

    def concrete(p):
        for a, b in spans:
            bx(p, a, b, 0.0, CAP_D, WALL_Z, -CAP_D, 'Concrete')                     # wall
            bx(p, a, b, -COPING, CAP_D, -CAP_D, 0.0, 'Concrete')                    # capping beam
            bx(p, a, b, -0.005, 0.0, WALL_Z, WATER + 1.2, 'Wet')                     # tidal band
            bx(p, a, b, -COPING, 0.0, 0.0, KERB, 'Hazard')                          # kerb
            bx(p, a, b, -COPING - 0.012, -COPING, -0.15, KERB, 'Steel')             # edge angle
        bx(p, lx0, lx1, 0.30, CAP_D, WALL_Z, 0.0, 'Concrete')                       # recess back
        bx(p, lx0, lx1, 0.295, 0.30, WALL_Z, WATER + 1.2, 'Wet')
        bx(p, lx0 - 0.3, lx1 + 0.3, 0.30, 0.60, 0.0, 0.004, 'Yellow')               # recess marking

    def ladder(p):
        n = int((-0.25 - WALL_Z) / 0.30)
        for s in (-1, 1):
            p.cylinder((LADDER_X + s * 0.22, 0.12, WALL_Z), (LADDER_X + s * 0.22, 0.12, -0.05), 0.03, 'Steel', n=6)
            for z in (WALL_Z + 0.4, -1.2):
                bx(p, LADDER_X + s * 0.22 - 0.02, LADDER_X + s * 0.22 + 0.02, 0.12, 0.30, z, z + 0.06, 'Steel')
            path = fillet([V((LADDER_X + s * 0.30, 0.45, 0.0)), V((LADDER_X + s * 0.30, 0.45, 1.0)),
                           V((LADDER_X + s * 0.30, 0.10, 1.0)), V((LADDER_X + s * 0.30, 0.10, 0.75))], 0.12, 3)
            p.sweep(path, K.circle(0.025, 6), 'Yellow')
        for k in range(n):
            z = WALL_Z + 0.3 + k * 0.30
            p.cylinder((LADDER_X - 0.22, 0.12, z), (LADDER_X + 0.22, 0.12, z), 0.016, 'Steel', n=5)

    def fender(p):
        zc = -1.60
        p.lathe([(-COPING, 0.62), (-COPING - 0.05, 0.62), (-COPING - 0.25, 0.48), (-COPING - 0.55, 0.40),
                 (-COPING - 0.80, 0.46), (-COPING - 0.86, 0.52)], 12, 'Rubber', center=(FENDER_X, 0, zc), axis='Y',
                cap0=False, cap1=False)
        bx(p, FENDER_X - 0.72, FENDER_X + 0.72, -COPING - 0.03, -COPING, zc - 0.72, zc + 0.72, 'Dark')    # flange
        y0 = -COPING - 0.86
        bx(p, FENDER_X - 1.0, FENDER_X + 1.0, y0 - 0.14, y0, zc - 1.15, zc + 1.15, 'Dark')                # steel panel
        for dz in (-0.75, 0.0, 0.75):                                                                     # stiffeners
            bx(p, FENDER_X - 0.95, FENDER_X + 0.95, y0 - 0.02, y0 + 0.08, zc + dz - 0.04, zc + dz + 0.04, 'Dark')
        for dx in (-0.48, 0.48):
            for dz in (-0.56, 0.56):
                bx(p, FENDER_X + dx - 0.44, FENDER_X + dx + 0.44, FENDER_FRONT, y0 - 0.14, zc + dz - 0.52,
                   zc + dz + 0.52, 'PE')
        for s in (-1, 1):                                                                                 # chains
            p.cylinder((FENDER_X + s * 0.9, y0 - 0.05, zc + 1.0), (FENDER_X + s * 1.1, -COPING, zc + 1.3), 0.03,
                       'Steel', n=6)

    parts = [mk('QE_Concrete', concrete, 0.0, weight=0.35), mk('QE_Ladder', ladder, 0.0, weight=0.6),
             mk('QE_Fender', fender, 0.0, weight=0.6)]
    plan = {'QE_Concrete': (1.0, 1.0), 'QE_Ladder': (1.0, None), 'QE_Fender': (0.6, 0.25)}
    return piece('QuayEdge', parts, plan, {'BerthLine': (0, FENDER_FRONT, 0)})


def build_bollard():
    def body(p):
        bx(p, -0.375, 0.375, -0.375, 0.375, 0.0, 0.05, 'Dark')
        for sx in (-1, 1):
            for sy in (-1, 1):
                p.cylinder((sx * 0.29, sy * 0.29, 0.05), (sx * 0.29, sy * 0.29, 0.09), 0.035, 'Steel', n=6)
        p.lathe([(0.05, 0.30), (0.12, 0.26), (0.30, 0.20), (0.48, 0.21), (0.56, 0.27), (0.64, 0.28),
                 (0.70, 0.22), (0.72, 0.0)], 16, 'Dark', axis='Z', cap0=False, cap1=False)
        p.lathe([(-0.40, 0.0), (-0.40, 0.075), (-0.34, 0.09), (0.34, 0.09), (0.40, 0.075), (0.40, 0.0)], 10, 'Dark',
                center=(0, 0, 0.56), axis='X', cap0=False, cap1=False)                                    # horns
        p.lathe([(0.30, 0.205), (0.36, 0.205)], 16, 'Yellow', axis='Z', cap0=False, cap1=False)           # band
    return piece('Bollard', [mk('BO_Body', body, 0.0, weight=0.8)], {'BO_Body': (0.4, 0.13)},
                 {'RopeSocket': (0, 0, 0.45)})


def build_mast():
    r0, r1 = MAST_D / 2, 0.11
    top = MAST_H - 1.1

    def mast(p):
        bx(p, -0.6, 0.6, -0.6, 0.6, 0.0, 0.35, 'Concrete')
        p.lathe([(0.35, 0.45), (0.40, 0.45)], 16, 'Steel', axis='Z', cap0=True, cap1=True)                # flange
        p.lathe([(0.40, r0), (top, r1), (top + 0.3, r1)], 16, 'Steel', axis='Z', cap0=False, cap1=False)
        bx(p, -0.12, 0.12, -r0 + 0.01, -r0 + 0.04, 0.9, 1.6, 'Grey')                                      # door
        p.lathe([(top + 0.3, 0.30), (top + 0.55, 0.30), (top + 0.70, 0.0)], 12, 'Grey', axis='Z',
                cap0=True, cap1=False)                                                                    # head
        p.cylinder((0, 0, top + 0.70), (0, 0, MAST_H), 0.012, 'Steel', n=5)                               # finial
        rr = RING_D / 2
        ring = [V((rr * cos(2 * pi * k / 16), rr * sin(2 * pi * k / 16), top)) for k in range(16)]
        p.sweep(ring, [(-0.05, -0.05), (0.05, -0.05), (0.05, 0.05), (-0.05, 0.05)], 'Grey', closed=True)
        for k in range(8):
            a = 2 * pi * (k + 0.5) / 8
            ca, sa = cos(a), sin(a)
            p.cylinder((r1 * ca, r1 * sa, top + 0.2), (rr * ca, rr * sa, top), 0.03, 'Grey', n=6)         # spoke
            R = Matrix.Rotation(a, 3, 'Z') @ Matrix.Rotation(radians(-30), 3, 'Y')
            c = V(((rr + 0.18) * ca, (rr + 0.18) * sa, top + 0.05))
            p.box(c, (0.50, 0.40, 0.14), 'Grey', rot=R)
            p.box(c + R @ V((0.0, 0.0, -0.075)), (0.44, 0.34, 0.012), 'LensW', rot=R)
    return piece('MastLight', [mk('ML_Mast', mast, 0.0, weight=0.5)], {'ML_Mast': (0.4, 0.12)},
                 {'LampRing': (0, 0, MAST_H - 1.1)})


def rail_profile(p, x0, x1, base_z):
    """A crane rail along X with its foot on base_z: foot 0.22 x 0.035, web 0.08, head 0.15 x 0.06."""
    h = RAIL_TOP - base_z
    prof = [(-0.11, base_z), (0.11, base_z), (0.11, base_z + 0.035), (0.04, base_z + 0.06), (0.04, RAIL_TOP - 0.07),
            (0.075, RAIL_TOP - 0.055), (0.075, RAIL_TOP - 0.01), (0.06, RAIL_TOP), (-0.06, RAIL_TOP),
            (-0.075, RAIL_TOP - 0.01), (-0.075, RAIL_TOP - 0.055), (-0.04, RAIL_TOP - 0.07), (-0.04, base_z + 0.06),
            (-0.11, base_z + 0.035)]
    assert h > 0.1
    p.extrude([(-y, z) for y, z in prof], 'X', x0, x1, 'Rail')


def build_crane_rail():
    def beam(p):
        for s in (-1, 1):
            bx(p, 0.0, RAIL_LEN, s * 0.2, s * 0.6, -0.30, 0.0, 'Concrete')
            bx(p, 0.0, RAIL_LEN, s * 0.2, s * 0.215, -0.16, 0.0, 'Steel')                     # channel edge angle
        bx(p, 0.0, RAIL_LEN, -0.2, 0.2, -0.30, -0.16, 'Concrete')
        bx(p, 0.0, RAIL_LEN, -0.18, 0.18, -0.16, -0.14, 'Steel')                                # sole plate

    def rail(p):
        rail_profile(p, 0.0, RAIL_LEN, -0.14)

    def clips(p):
        for k in range(int(round(RAIL_LEN / CLIP))):
            x = (k + 0.5) * CLIP
            for s in (-1, 1):
                bx(p, x - 0.06, x + 0.06, s * 0.10, s * 0.17, -0.14, -0.10, 'Dark')
                p.cylinder((x, s * 0.145, -0.10), (x, s * 0.145, -0.06), 0.018, 'Steel', n=6)
    parts = [mk('CR_Beam', beam, 0.0, weight=0.4), mk('CR_Rail', rail, 0.0, weight=1.2),
             mk('CR_Clips', clips, 0.0, weight=0.6)]
    return piece('CraneRail', parts, {'CR_Beam': (1.0, 1.0), 'CR_Rail': (1.0, 1.0), 'CR_Clips': (1.0, None)},
                 {'RailTop': (0, 0, RAIL_TOP)})


def build_rail_stop():
    def stop(p):
        bx(p, -1.25, 0.0, -0.50, 0.50, 0.0, 0.04, 'Dark')                                       # base plate
        for x in (-1.15, -0.55):
            for s in (-1, 1):
                p.cylinder((x, s * 0.42, 0.04), (x, s * 0.42, 0.09), 0.03, 'Steel', n=6)
        bx(p, -1.05, -0.40, -0.35, 0.35, 0.04, 1.00, 'Hazard')                                  # block
        for s in (-1, 1):                                                                       # gussets
            p.extrude([(-1.05, 0.04), (-1.25, 0.04), (-1.05, 0.70)], 'Y', s * 0.30, s * 0.30 + s * 0.03, 'Dark')
        bx(p, -0.40, -0.36, -0.30, 0.30, BUF_Z - 0.30, BUF_Z + 0.30, 'Dark')                    # buffer plate
        p.lathe([(-0.36, 0.0), (-0.36, 0.20), (-0.06, 0.20), (0.0, 0.16), (0.0, 0.0)], 14, 'Rubber',
                center=(0, 0, BUF_Z), axis='X', cap0=False, cap1=False)
        rail_profile(p, -1.25, 0.0, -0.14)
    return piece('RailStop', [mk('RS_Stop', stop, 0.0, weight=0.8)], {'RS_Stop': (0.4, 0.12)},
                 {'BufferFace': (0, 0, BUF_Z)})


def build_lashing_cage():
    hx, hy = C20_W / 2, C20_L / 2

    def frame(p):
        cw, cl, ch = CC
        for sx in (-1, 1):
            for sy in (-1, 1):
                x, y = sx * (hx - cw / 2), sy * (hy - cl / 2)
                for z0 in (0.0, CAGE_H - ch):
                    bx(p, x - cw / 2, x + cw / 2, y - cl / 2, y + cl / 2, z0, z0 + ch, 'Dark')   # castings
                bx(p, x - 0.07, x + 0.07, y - 0.07, y + 0.07, ch, CAGE_H - ch, 'Grey')         # posts
                p.cylinder((sx * C20_PX / 2, sy * C20_PZ / 2, CAGE_H),
                           (sx * C20_PX / 2, sy * C20_PZ / 2, CAGE_H - 0.02), 0.03, 'Black', n=6)   # aperture
        for sx in (-1, 1):
            bx(p, sx * hx - sx * 0.12, sx * hx, -hy + 0.18, hy - 0.18, 0.0, 0.16, 'Grey')        # bottom rails
            bx(p, sx * hx - sx * 0.08, sx * hx, -hy + 0.18, hy - 0.18, CAGE_H - 0.08, CAGE_H, 'Grey')
        for sy in (-1, 1):
            bx(p, -hx + 0.16, hx - 0.16, sy * hy - sy * 0.12, sy * hy, 0.0, 0.16, 'Grey')
            bx(p, -hx + 0.16, hx - 0.16, sy * hy - sy * 0.08, sy * hy, CAGE_H - 0.08, CAGE_H, 'Grey')
        bx(p, -hx + 0.10, hx - 0.10, -hy + 0.10, hy - 0.10, 0.12, 0.14, 'Deck')                 # floor

    def mesh(p):
        for sx in (-1, 1):
            n = 18
            for k in range(1, n):
                y = -hy + 0.18 + (C20_L - 0.36) * k / n
                bx(p, sx * (hx - 0.05), sx * (hx - 0.02), y - 0.012, y + 0.012, 0.16, CAGE_H - 0.08, 'Grey')
            bx(p, sx * (hx - 0.05), sx * (hx - 0.02), -hy + 0.18, hy - 0.18, 0.68, 0.72, 'Grey')
        for sy in (-1, 1):
            for k in range(1, 7):
                x = -hx + 0.16 + (C20_W - 0.32) * k / 7
                bx(p, x - 0.012, x + 0.012, sy * (hy - 0.05), sy * (hy - 0.02), 0.16, CAGE_H - 0.08, 'Grey')
        bx(p, -0.9, 0.9, -hy + 0.02, -hy + 0.05, 0.62, 0.68, 'Yellow')                         # gate bar

    def gear(p):
        for y in (-1.6, -0.6):                                                                  # twistlock bins
            bx(p, -0.9, 0.0, y - 0.4, y + 0.4, 0.14, 0.75, 'Yellow')
            bx(p, -0.86, -0.04, y - 0.36, y + 0.36, 0.70, 0.751, 'Dark')
        for k in range(6):                                                                      # lashing rods
            x, z = 0.35 + (k % 3) * 0.07, 0.19 + (k // 3) * 0.07
            p.cylinder((x, -2.6, z), (x, 2.6, z), 0.025, 'Steel', n=6)
        for y in (0.6, 1.8):                                                                    # turnbuckles
            bx(p, -0.80, -0.10, y - 0.35, y + 0.35, 0.14, 0.40, 'Dark')
    parts = [mk('LC_Frame', frame, 0.0, weight=0.6), mk('LC_Mesh', mesh, 0.0, weight=0.4),
             mk('LC_Gear', gear, 0.0, weight=0.5)]
    return piece('LashingCage', parts, {'LC_Frame': (0.5, 0.2), 'LC_Mesh': (0.3, None), 'LC_Gear': (0.3, None)},
                 {'Base': (0, 0, 0)})


def build_hatch_rests():
    def stack(p):
        for k in range(3):
            z = k * TRESTLE_H
            for s in (-1, 1):
                bx(p, -1.2, 1.2, s * 0.55 - 0.08, s * 0.55 + 0.08, z, z + 0.15, 'Yellow')        # skids
                for x in (-0.9, 0.9):
                    bx(p, x - 0.06, x + 0.06, s * 0.55 - 0.06, s * 0.55 + 0.06, z + 0.15, z + TRESTLE_H - 0.20,
                       'Yellow')                                                                # legs
                bx(p, -1.15, 1.15, s * 0.40 - 0.08, s * 0.40 + 0.08, z + TRESTLE_H - 0.20, z + TRESTLE_H - 0.05,
                   'Yellow')                                                                    # top beams
            bx(p, -1.15, 1.15, -0.32, 0.32, z + TRESTLE_H - 0.20, z + TRESTLE_H - 0.185, 'Yellow')
            bx(p, -1.0, 1.0, -0.50, 0.50, z + TRESTLE_H - 0.05, z + TRESTLE_H, 'Rubber')        # pad
            for x in (-0.9, 0.9):
                bx(p, x - 0.08, x + 0.08, -0.02, 0.02, z + 0.15, z + TRESTLE_H - 0.20, 'Dark')   # brace
    return piece('HatchRests', [mk('HR_Stack', stack, 0.0, weight=0.6)], {'HR_Stack': (0.35, 0.1)},
                 {'TopSocket': (0, 0, 3 * TRESTLE_H)})


def build_agv_rack():
    post, hx = 0.30, RACK_CLEAR / 2
    top = SPEC['pieces']['AgvRack']['size'][1]

    def frame(p):
        for sx in (-1, 1):
            xi, xo = sx * hx, sx * (hx + post)                                                  # inner / outer face
            for y in (-POST_PITCH, 0.0, POST_PITCH):
                bx(p, xi - sx * 0.10, xo + sx * 0.15, y - 0.40, y + 0.40, 0.0, 0.03, 'Dark')       # base plate
                bx(p, xi, xo, y - post / 2, y + post / 2, 0.03, 0.60, 'Hazard')                  # post foot band
                bx(p, xi, xo, y - post / 2, y + post / 2, 0.60, top - 0.20, 'Yellow')            # post
                bx(p, xi - sx * ARM_REACH, xi, y - 0.15, y + 0.15, ARM_BOTTOM, ARM_TOP, 'Grey')   # arm
                bx(p, xi - sx * ARM_REACH, xi - sx * (ARM_REACH - 0.30), y - 0.12, y + 0.12, ARM_TOP,
                   ARM_TOP + 0.005, 'Rubber')                                                     # pad under the rail
                bx(p, xi, xi + sx * 0.12, y - 0.13, y + 0.13, ARM_BOTTOM - 0.25, ARM_BOTTOM, 'Grey')   # gusset
            bx(p, xi, xo, -POST_PITCH - post / 2, POST_PITCH + post / 2, top - 0.20, top, 'Yellow')   # top beam
            for y0, y1 in ((-POST_PITCH, 0.0), (0.0, POST_PITCH)):                               # diagonal ties
                p.cylinder((sx * (hx + post / 2), y0 + post / 2, 0.70), (sx * (hx + post / 2), y1 - post / 2, top - 0.30),
                           0.035, 'Steel', n=6)
    return piece('AgvRack', [mk('AR_Frame', frame, 0.0, weight=0.6)], {'AR_Frame': (0.35, 0.1)},
                 {'Place': (0, 0, ARM_TOP)})


# =============================================================================
# --look
# =============================================================================

def measure(u, lv):
    lo, hi = L.bounds(lv[0])
    n = u.name
    if n == 'QuayEdge':
        return {'period_x': float(hi[0] - lo[0]), 'capping_beam_depth': CAP_D, 'coping_overhang': COPING,
                'kerb_height': KERB, 'fender_x': FENDER_X, 'fender_projection': float(-COPING - lo[1]),
                'ladder_x': LADDER_X, 'wall_bottom': float(lo[2]), 'deck_above_water': -WATER,
                'sea_rail_setback': RAIL_SETBACK}
    if n == 'Bollard':
        return {'height': float(hi[2]), 'base_plate': 0.75}
    if n == 'MastLight':
        return {'height': float(hi[2]), 'ring_diameter': RING_D, 'lamps': 8, 'base_diameter': MAST_D}
    if n == 'CraneRail':
        return {'period_x': float(hi[0] - lo[0]), 'rail_top': float(hi[2]), 'rail_head_width': 0.15,
                'clip_pitch': CLIP}
    if n == 'RailStop':
        return {'buffer_centre_height': BUF_Z}
    if n == 'LashingCage':
        return {'height': float(hi[2]), 'corner_pitch_z': C20_PZ, 'corner_pitch_x': C20_PX}
    if n == 'AgvRack':
        return {'arm_top': ARM_TOP, 'arm_bottom': ARM_BOTTOM, 'clear_width': RACK_CLEAR, 'arm_reach': ARM_REACH,
                'post_pitch': POST_PITCH}
    return {'trestle_height': TRESTLE_H, 'stack': 3}


def look(args, units):
    TT.build_lods(units)
    bpy.context.view_layer.update()
    ok = True
    levels = {}
    for u in units:
        lv = [[m[i] for m in u.piece.meshes.values() if len(m) > i] for i in range(3)]
        levels[u.name] = lv
        sp = dict(SPEC['pieces'][u.name], turn=SPEC['turn'])
        ok &= L.check(u.name, {u.name: lv}, u.auth_sockets, measure(u, lv), spec=sp)
    if args.no_render:
        return ok
    # dressing on a preview apron block (the quay wall's foot on the studio floor): the water side on authored -Y
    lift = -WALL_Z
    place = {'QuayEdge': (0, 0, lift), 'Bollard': (3.0, 0.75, lift), 'CraneRail': (6.0, RAIL_SETBACK, lift),
             'RailStop': (6.0, RAIL_SETBACK, lift), 'LashingCage': (9.0, 7.0, lift), 'HatchRests': (16.0, 7.5, lift),
             'MastLight': (2.5, 8.5, lift), 'AgvRack': (30.0, 6.0, lift)}
    moved = {}
    for n, lv in levels.items():
        for lvl in lv:
            for o in lvl:
                o.matrix_world = Matrix.Translation(place[n]) @ (Matrix.Rotation(pi / 2, 4, 'Z')
                                                                 if n == 'LashingCage' else Matrix()) @ o.matrix_world
        moved[n] = lv
    rail2 = []                                                     # a second rail segment and bollard (the tiling)
    for n, d in (('CraneRail', (RAIL_LEN, 0, 0)), ('Bollard', (12.0, 0, 0)), ('QuayEdge', (QE_LEN, 0, 0))):
        for o in moved[n][0]:
            c = o.copy()
            bpy.context.scene.collection.objects.link(c)
            c.location = c.location + V(d)
            rail2.append(c)
    apron = L._box('Apron', (QE_LEN * 2, 12.0 - CAP_D, lift), (QE_LEN, CAP_D + (12.0 - CAP_D) / 2, 0.0),
                   (0.33, 0.32, 0.30))
    mast = moved['MastLight'][0]
    main = [o for n, lv in moved.items() if n != 'MastLight' for o in lv[0]] + rail2
    scene_objs = main + [apron]
    lods = [[o for n, lv in moved.items() if n != 'MastLight' for o in lv[k]] for k in (1, 2)]
    z = lift
    extras = [
        dict(name='mast light 30 m', loc=(-26.0, -30.0, 20.0), target=(8.0, 6.0, z + 13.0), lens=28,
             objs=scene_objs + mast),
        dict(name='lamp ring', loc=(-1.5, 3.5, z + MAST_H + 1.5), target=(2.5, 8.5, z + MAST_H - 1.0), lens=30,
             objs=mast),
        dict(name='fender, coping, kerb', loc=(FENDER_X - 4.0, -5.5, z + 0.5), target=(FENDER_X, -0.8, z - 1.6),
             lens=30, objs=scene_objs),
        dict(name='ladder recess', loc=(LADDER_X - 2.0, -3.5, z + 1.6), target=(LADDER_X, 0.2, z - 0.8), lens=30,
             objs=scene_objs),
        dict(name='rail, stop, bollard', loc=(1.0, -0.5, z + 2.4), target=(5.0, 2.8, z + 0.2), lens=30, objs=scene_objs),
        dict(name='lashing cage, hatch rests', loc=(4.0, 1.0, z + 4.5), target=(12.0, 7.0, z + 0.8), lens=26,
             objs=scene_objs),
        dict(name='AGV rack', loc=(22.0, -4.0, z + 6.0), target=(30.0, 6.0, z + 1.4), lens=28, objs=scene_objs),
        dict(name='AGV rack, arm', loc=(30.0 + RACK_CLEAR / 2 - 1.6, 0.6, z + 2.6), target=(30.0 + RACK_CLEAR / 2 - 0.4, 0.0, z + 1.9),
             lens=30, objs=scene_objs),
    ]
    L.contact_sheet(NAME, main, args.out, lods=lods, extras=extras, quick=args.quick)
    return ok


def main():
    global OUT_DIR, BUILD_DIR
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=2048)
    ap.add_argument('--save', type=int, default=1024)
    args = L.parse(L.add_args(ap))
    if args.baked:
        blend = os.path.join(args.out or BUILD_DIR, f'{NAME}.blend')
        for pc in ('QuayEdge', 'MastLight', 'LashingCage'):
            d = os.path.join(args.out, L.snake(pc)) if args.out else ''
            L.baked_sheet(pc, blend, d, piece=pc, quick=args.quick)
        return
    if args.out:
        OUT_DIR = BUILD_DIR = TT.BUILD_DIR = args.out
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
    units = [build_quay_edge(), build_bollard(), build_mast(), build_crane_rail(), build_rail_stop(),
             build_lashing_cage(), build_hatch_rests(), build_agv_rack()]
    if args.look:
        ok = look(args, units)
        print(f'[quay] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    TT.OUT_DIR, TT.PREFIX, TT.GAP, TT.SPACING = OUT_DIR, NAME, 0.002, 32.0
    os.makedirs(OUT_DIR, exist_ok=True)
    TT.bake(units, args.bake, args.save)
    TT.build_lods(units)
    pieces = [u.piece for u in units]
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    TT.export(units)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{NAME}.blend'))
    print(f'[quay] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
