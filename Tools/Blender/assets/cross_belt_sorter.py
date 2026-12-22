"""
SimuLean kit: cross-belt sorter (parcel loop sorter) -- a straight module, a filler module, a 180 deg curve, an
automatic induction with a scan arch and a gravity chute.  Generic class of machine: a horizontal loop of small belt carriers on a light steel
frame, side covers, a mesh fence round the curves, stainless chutes into roll cages.  No brands, no marks.  One FBX per
piece in Art/Models/CrossBeltSorter/, one shared atlas / material (CrossBeltSorter.mat).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/cross_belt_sorter.py --
            [--bake 2048] [--save 1024] [--quick] [--cpu] [--no-render] [--look | --baked] [--out DIR]

Frame (kit rules, simulean_modular): authored +X = Unity +X, authored +Y = Unity +Z, authored +Z = Unity +Y; exported
turned 180 deg (simulean_modular.rotate_to_export), so the Unity position of an authored (x, y, z) is (x, z, y).  Every
piece is a station-frame piece: its flow runs along Unity +X, its left is Unity +Z, the origin is on the floor.  Sizes,
sockets and budgets: specs/CrossBeltSorter_<Piece>.json.  Metres.

Carriers (Straight, Filler and Curve): belt 0.85 across the travel x 0.44 along it, belt top = the deck (1.50), one
carrier per pitch (0.70), its first centre half a pitch from the piece's start.  Each carrier has a leading and a
trailing end wall 0.05 m above the belt and two floor plates bridging to its neighbours (the leading one laps over the
next carrier's trailing one, so they overlap without z-fighting on the inside of the curve).

The loop tiles in whole pitches, so one chain phase drives every piece:  a straight run is 7 Straight modules (2.10,
3 carriers) + 1 Filler (1.40, 2 carriers) = 16.10 m; a Curve's centre line is 12.6 / pi = 4.0107 m, so its half
circle is 12.60 m = 18 pitches; the loop is 2 x 16.10 + 2 x 12.60 = 57.40 m = 82 carriers.

The chain is the pack reaction's moving part:
    Carriers                  the chain: one renderer, the carrier bodies and belts of the piece
      '- Carrier_1..n         empties at the carrier centres on the deck, in travel order (identity rotation)
  Contract.  One ring phase  phi = (v t + phi0) mod pitch  (v = 1.5 m/s, pitch 0.70), the same on every piece:
    Straight / Filler:  move Carriers along local +X by phi (pivot (0, 1.50, 0)).  The last carrier then runs up to
                        phi past the piece's end, onto the place of the next piece's first carrier at phi = 0.
    Curve:              turn Carriers about local Y by -phi / R radians (pivot on the curve centre (0, 1.50, R),
                        anticlockwise seen from above, the travel direction).
  At phi = 0 every carrier centre is at 0.35 + 0.70 k from its piece's start (every piece is a whole number of
  pitches, so these points are evenly spaced all round the loop).  phi0 puts a carrier centre at Induction Path_4 at
  t = 0:  phi0 = (s4 - 0.35) mod 0.70, s4 = Path_4's distance along the straight it meets from that straight's start
  (the layout's 1.17 m gives phi0 = 0.12).  A carrier's sideways belt motion is not animated: a parcel's discharge
  is drawn by its chute path.  On the curve carrier k faces the tangent at -90 deg + (0.35 + 0.70 (k - 1)) / R rad.

CrossBeltSorter_Straight  2.10 m module, 3 carriers; tiles along +X (open ends).  Frame: formed side fairings (light
             grey: a bottom hem, a swage line, a radiused top bend under the yellow flange), a bottom pan, two
             longitudinal beams, one H-stand at mid-module, a linear-motor stator under the deck and a power / data
             rail along it, pull cords along both sides.  Path_1 (0, 1.50, 0) -> Path_2 (2.10, 1.50, 0) on the centre
             line at deck height.
CrossBeltSorter_Filler    the same as a 1.40 m module, 2 carriers, one cover panel per side: the straight run's
             fill-in to a whole number of pitches.  Path_1 (0, 1.50, 0) -> Path_2 (1.40, 1.50, 0).
CrossBeltSorter_Curve     180 deg left curve, centre-line radius 4.0107 (enters along +X at the origin, turns towards
             +Z, leaves along -X at (0, 1.50, 2 R)); the same fairings swept round it on three radial stands; a 2.2 m
             mesh fence on the outside, its posts 0.40 m outside the carrier edge (15 deg panels, yellow posts).
             Path_1..9 every 22.5 deg on the centre line at the deck.
CrossBeltSorter_Induction automatic induction for a feed parallel to the sorter, at deck height: a 0.36 m scan arch
             (aluminium frame, two top and two angled side scanner heads, a control box), a 30 deg belt curve to
             the left (centre-line radius 1.0), then a 1.82 m synchronising run at 30 deg to the sorter: a main
             belt and four narrow nose belts whose square ends step along the carrier edge (local z = 1.044); the
             frames stop short of the sorter's side cover, a nose beam on its flange carries the nose belts.
             Path_1 (0) -> Path_2 (arch exit) -> Path_3 (curve end) -> Path_4 (the carrier edge).  The machine side
             (motor, control box) is on -Z, away from the sorter.
CrossBeltSorter_Chute     stainless gravity chute: origin on the floor under the carrier centre line; the slide runs
             from the carrier edge (0.425, deck 1.50) at 15.4 deg to the lip (2.425, 0.95); painted side walls
             rising from 0.05 m at the carrier to 0.30 m at the lip; two leg pairs; a status lamp on the -Z wall at
             the lip and a blank number plate on its outside (for a decal), a full-sensor photo-eye; width 0.90 at the carrier.  Path_1 carrier centre -> Path_2 carrier
             edge -> Path_3 lip -> Path_4 over the roll-cage centre (2.825, 0.95): from there the parcel drops into
             the cage standing at the lip (open side towards the chute).

    --look    no bake: LODs with the source materials, the spec check per piece (exit code 1 on a miss) and one
              contact sheet: three straights and the filler, the curve, a return straight, the induction and two chutes with roll
              cages, beside a 1.75 m person
"""

import os
import sys
import argparse
import time
from math import pi, sin, cos, atan, atan2, radians, degrees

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
from simulean_kit import V, NB, finalize_material  # noqa: E402
import tugger_train as TT                   # noqa: E402  (mk, proxy, materials registry, export)
import warehouse_load_units as LU           # noqa: E402  (gpu_or_cpu)

NAME = 'CrossBeltSorter'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir(NAME)
BUILD_DIR = os.path.join(KIT, 'build')
GAP = 0.002
SPACING = 12.0

ST, FI, CU, IN, CH = (f'{NAME}_{p}' for p in ('Straight', 'Filler', 'Curve', 'Induction', 'Chute'))


def val(piece, key):
    return L.value(piece, key)


def sock(piece, key):
    """A spec socket in the authored frame."""
    x, y, z = L.socket(piece, key)
    return (x, z, y)


# --- the carriers and the loop (specs/CrossBeltSorter_Straight.json) ---
PITCH = val(ST, 'carrier_pitch')
ACROSS = val(ST, 'carrier_across')
ALONG = val(ST, 'carrier_along')
DECK = val(ST, 'deck')
LOOP_STRAIGHT = val(ST, 'straight')
MODULE = sock(ST, 'Path_2')[0]
FILLER = sock(FI, 'Path_2')[0]
N_ST = int(round(MODULE / PITCH))
N_FI = int(round(FILLER / PITCH))
N_MOD = int(round((LOOP_STRAIGHT - FILLER) / MODULE))     # Straight modules per straight run (+ one Filler)
N_CU = int(val(CU, 'carriers_per_piece'))
R = N_CU * PITCH / pi       # the half circle is a whole number of pitches; the spec's radius is this, rounded
ARC = pi * R
EDGE = ACROSS / 2
FENCE_R = R + EDGE + val(CU, 'fence_gap')

# --- frame (engineering choices, not hand-over values) ---
COVER_HW = 0.50             # side cover outer face (half width)
FOOT_HW = 0.55              # the straight's stand feet (half width)
COVER_TOP = 1.415           # top of the cover flange, under the carrier floor plates
COVER_BOT = 1.08
LIP_TOP = DECK + 0.05       # carrier end walls
FENCE_H = 2.2

# --- induction ---
ARCH = val(IN, 'scan_arch')
IR = val(IN, 'curve_radius')
IDEG = val(IN, 'curve_deg')
IBELT = val(IN, 'belt')
BW = 0.325                  # carton-line belt half width (650 between frames, design a.1)
FW = 0.38                   # frame half width (0.76 outside)

# --- chute ---
CH_RUN = val(CH, 'horizontal')
CH_LIP = val(CH, 'lip')
CH_W = val(CH, 'width')
CH_TAN = (DECK - CH_LIP) / CH_RUN

MATS = TT.MATS
WEIGHTS = TT.WEIGHTS
YELLOW = (0.80, 0.52, 0.01)
mk = TT.mk


def stainless(name):
    """Brushed stainless sheet: light, metallic, fine grain along authored X (the slide's fall line)."""
    mat = bpy.data.materials.get(name)
    if mat:
        bpy.data.materials.remove(mat)
    mat = bpy.data.materials.new(name)
    nb = NB(mat)
    brush = nb.noise(1.0, 4, 0.5, vec=nb.scaled(4.0, 220.0, 4.0))
    col = nb.mixc(nb.mr(brush, 0.35, 0.65), (0.50, 0.50, 0.49), (0.58, 0.58, 0.57))
    col = nb.mixc(nb.m('MULTIPLY', nb.up_mask(0.6, 0.95), nb.mr(nb.noise(5.0, 6, 0.6), 0.45, 0.8, 0.0, 0.25)),
                  col, (0.40, 0.39, 0.37))
    r = nb.mr(brush, 0.3, 0.7, 0.24, 0.32)
    nrm = nb.bump(brush, 0.06, 0.0003)
    return finalize_material(nb, col, r, 1.0, nrm)


def belt_material(name):
    """Carrier belt: dark grey fabric-backed PVC, matte, a fine weave, no dust film (it is wiped by the parcels)."""
    mat = bpy.data.materials.get(name)
    if mat:
        bpy.data.materials.remove(mat)
    mat = bpy.data.materials.new(name)
    nb = NB(mat)
    weave = nb.noise(1.0, 3, 0.5, vec=nb.scaled(260.0, 260.0, 260.0))
    col = nb.mixc(nb.mr(weave, 0.3, 0.7), (0.034, 0.036, 0.039), (0.052, 0.054, 0.058))
    return finalize_material(nb, col, nb.mr(weave, 0.3, 0.7, 0.66, 0.76), 0.0, nb.bump(weave, 0.08, 0.0003))


def build_materials():
    K.NB.default_period = {'x': PITCH}            # seamless noise where any two straight pieces meet
    MATS.clear()
    MATS.update({
        'Cover': M.paint('Cover', (0.56, 0.57, 0.56), rough=0.40, wear=0.5),
        'Frame': M.paint('Frame', (0.30, 0.31, 0.32), rough=0.42, wear=0.6),
        'Yellow': M.paint('Yellow', YELLOW, rough=0.40, wear=0.6),
        'Belt': belt_material('Belt'),
        'Rubber': M.rubber('Rubber'),
        'CarrierEnd': M.plastic('CarrierEnd', color=(0.10, 0.105, 0.11), rough=0.45),
        'Alu': M.galvanised('Alu', rough=0.38),
        'Steel': M.dark_steel('Steel'),
        'Dark': M.plastic('Dark', color=(0.018, 0.018, 0.02), rough=0.45),
        'Wire': M.paint('Wire', (0.03, 0.03, 0.032), rough=0.5, wear=0.1),
        'Stainless': stainless('Stainless'),
        'ChuteSide': M.paint('ChuteSide', (0.62, 0.63, 0.63), rough=0.38, wear=0.5),
        'Scanner': M.plastic('Scanner', color=(0.42, 0.43, 0.44), rough=0.45),
        'Glass': M.glass('Glass'),
        'LensA': M.lens('LensA', (1.00, 0.55, 0.02)),
        'LensG': M.lens('LensG', (0.10, 0.85, 0.30)),
        'LensR': M.lens('LensR', (1.00, 0.04, 0.02)),
        'Plate': M.paint('Plate', (0.84, 0.84, 0.82), rough=0.5, wear=0.2),
        'Proxy': M.plastic('Proxy'),
    })


# =============================================================================
# geometry helpers
# =============================================================================

def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def place(x, y, yaw):
    """Authored placement: translation on the floor + yaw (rad) about Z."""
    return Matrix.Translation((x, y, 0.0)) @ Matrix.Rotation(yaw, 4, 'Z')


def obox(p, Mx, lo, hi, mat):
    """A box given in a local frame (lo, hi corners), placed by the 4x4 matrix Mx (translation + yaw)."""
    lo, hi = V(lo), V(hi)
    p.box(Mx @ ((lo + hi) / 2), hi - lo, mat, rot=Mx.to_3x3())


def local(p, Mx, fn):
    """Build with fn(p) in a local frame, then move the new vertices by Mx."""
    n0 = len(p.bm.verts)
    fn(p)
    p.bm.verts.ensure_lookup_table()
    p.transform_verts(p.bm.verts[n0:], Mx)


def stadium(x0, x1, z0, z1, seg=3):
    """A belt's side profile (x, z): a slab with round ends, CCW."""
    return K.rrect(x1 - x0, z1 - z0, (z1 - z0) / 2, seg, cx=(x0 + x1) / 2, cy=(z0 + z1) / 2)


def sweep_profile(p, frames, profile, mat, cap=False):
    """Sweep a closed (across, z) profile along frames [(x, y, nx, ny)]: point + across * left normal."""
    rings = [[V((x + a * nx, y + a * ny, z)) for a, z in profile] for x, y, nx, ny in frames]
    return p.loft(rings, mat, cap0=cap, cap1=cap)


def box_profile(a0, a1, z0, z1):
    return [(a0, z0), (a1, z0), (a1, z1), (a0, z1)]


def straight_frames(x0, x1, n=1):
    return [(x0 + (x1 - x0) * i / n, 0.0, 0.0, 1.0) for i in range(n + 1)]


def curve_frames(n, a0=-90.0, a1=90.0, radius=None, centre=None):
    """Frames along the curve's arc (centre (0, R)), the left normal pointing at the centre."""
    rr = R if radius is None else radius
    cx, cy = centre or (0.0, R)
    out = []
    for i in range(n + 1):
        a = radians(a0 + (a1 - a0) * i / n)
        out.append((cx + rr * cos(a), cy + rr * sin(a), -cos(a), -sin(a)))
    return out


def tangent_frame(a_deg, radius=None):
    """Placement on the curve at angle a (deg): local +X along the travel, +Y towards the centre."""
    a = radians(a_deg)
    rr = R if radius is None else radius
    return place(rr * cos(a), R + rr * sin(a), a + pi / 2)


# =============================================================================
# the carriers
# =============================================================================

def carrier_body(p, Mx):
    """One carrier's chain parts in its local frame (centre on the deck centre line)."""
    h = ALONG / 2
    with p.no_bevel():                                    # floor plates: the leading one laps over the next carrier's
        obox(p, Mx, (0.0, -0.40, 1.422), (PITCH / 2 + 0.03, 0.40, 1.430), 'CarrierEnd')     # trailing one (curves)
        obox(p, Mx, (-PITCH / 2 + 0.03, -0.40, 1.412), (0.0, 0.40, 1.420), 'CarrierEnd')
    for s in (-1, 1):                  # end walls: 10 mm, the top edge rounded (a lighter mesh than a bevelled box)
        xs = s * (h + 0.002)
        prof = [(xs - 0.005, 1.405), (xs + 0.005, 1.405), (xs + 0.005, LIP_TOP - 0.003), (xs + 0.002, LIP_TOP),
                (xs - 0.002, LIP_TOP), (xs - 0.005, LIP_TOP - 0.003)]
        with p.no_bevel():
            local(p, Mx, lambda q, prof=prof: q.extrude(prof, 'Y', -EDGE, EDGE, 'CarrierEnd'))


def carrier_belt(p, Mx):
    """The belt round its two rollers: a stadium across the travel (local Y), 0.07 thick, top on the deck."""
    prof = K.rrect(ACROSS, 0.07, 0.035, 3, cx=0.0, cy=DECK - 0.035)
    rings = [[Mx @ V((x, u, v)) for u, v in prof] for x in (-ALONG / 2, ALONG / 2)]
    p.loft(rings, 'Belt')


def proxy_carrier(p, Mx, level):
    if level == 1:
        obox(p, Mx, (-ALONG / 2, -EDGE, DECK - 0.07), (ALONG / 2, EDGE, DECK), 'Belt')
        obox(p, Mx, (-PITCH / 2 + 0.05, -0.40, 1.405), (PITCH / 2 - 0.05, 0.40, DECK - 0.07), 'CarrierEnd')
    else:
        obox(p, Mx, (-PITCH / 2 + 0.01, -EDGE, 1.41), (PITCH / 2 - 0.01, EDGE, DECK), 'Belt')


class Unit:
    """A rigged kit piece: nodes {node or None: [parts]}, a decimation plan per part ((r1, r2), None = dropped at
    that level), hand-made proxies {(node, level): object} and extra empties {name: authored position}."""

    def __init__(self, name, nodes, plan, sockets, pivots=None, parents=None, proxies=None, empties=None,
                 skip0=()):
        socks = dict(sockets)
        socks.update(empties or {})
        self.piece = KM.Piece(name, 'fixed', nodes, levels=3, pivots=pivots or {}, parents=parents or {},
                              sockets=socks)
        self.name = name
        self.nodes = nodes
        self.parts = [p for ps in nodes.values() for p in ps]
        self.plan = plan
        self.proxies = proxies or {}
        self.paths = dict(sockets)
        self.skip0 = set(skip0)                 # parts for the LOD1 / LOD2 meshes only


def chain_unit(name, tag, frames_of_carriers, body_parts, plan, sockets, carriers_pivot, band=None, skip0=()):
    """Body + the carrier chain (bodies and belts in one renderer) + an empty per carrier.
    frames_of_carriers: [placement matrix per carrier]."""
    def chain_fn(p):
        for Mx in frames_of_carriers:
            carrier_body(p, Mx)
            with p.no_bevel():
                carrier_belt(p, Mx)
    chain = mk(f'{tag}_Chain', chain_fn, 0.003, weight=1.0)
    nodes = {None: body_parts, 'Carriers': [chain]}
    pivots = {'Carriers': carriers_pivot}
    parents = {}
    empties = {}
    for k, Mx in enumerate(frames_of_carriers, 1):
        parents[f'Carrier_{k}'] = 'Carriers'
        empties[f'Carrier_{k}'] = tuple(Mx @ V((0, 0, DECK)))
    proxies = {
        ('Carriers', 1): TT.proxy(f'{tag}_ChainL1', lambda p: [proxy_carrier(p, Mx, 1) for Mx in frames_of_carriers],
                                  0.4),
        ('Carriers', 2): TT.proxy(f'{tag}_ChainL2', band or (lambda p: [proxy_carrier(p, Mx, 2)
                                                                        for Mx in frames_of_carriers]), 0.3),
    }
    return Unit(name, nodes, plan, sockets, pivots, parents, proxies, empties, skip0)


# =============================================================================
# CrossBeltSorter_Straight
# =============================================================================

# Formed side fairing (across, z), 3 mm sheet: a 15 mm hem turned in at the bottom, a 4 mm edge round, one swage
# bead along the run (stiffens the long panel), a 20 mm radius bend at the top into a return under the yellow flange.
SH = 0.003
SWAGE = 1.25
COVER_FACE = [(COVER_HW - 0.015, COVER_BOT), (COVER_HW - 0.004, COVER_BOT), (COVER_HW, COVER_BOT + 0.004),
              (COVER_HW, SWAGE - 0.010), (COVER_HW + 0.004, SWAGE - 0.004), (COVER_HW + 0.004, SWAGE + 0.004),
              (COVER_HW, SWAGE + 0.010), (COVER_HW, COVER_TOP - 0.035), (COVER_HW - 0.006, COVER_TOP - 0.019),
              (COVER_HW - 0.020, COVER_TOP - 0.012), (0.45, COVER_TOP - 0.012), (0.45, COVER_TOP - 0.012 - SH),
              (COVER_HW - 0.021, COVER_TOP - 0.012 - SH), (COVER_HW - SH - 0.005, COVER_TOP - 0.021),
              (COVER_HW - SH, COVER_TOP - 0.035), (COVER_HW - SH, COVER_BOT + 0.015),
              (COVER_HW - 0.015, COVER_BOT + 0.015)]
COVER_FLANGE = [(0.44, COVER_TOP - 0.012), (COVER_HW + 0.004, COVER_TOP - 0.012), (COVER_HW + 0.004, COVER_TOP),
                (0.44, COVER_TOP)]


COVER_FLAT = [(COVER_HW - 0.01, COVER_BOT), (COVER_HW, COVER_BOT), (COVER_HW, COVER_TOP - 0.012),
              (COVER_HW - 0.01, COVER_TOP - 0.012)]           # the far LODs' cover


def mirror(profile):
    return [(-a, z) for a, z in reversed(profile)]


def frame_sweeps(p, frames, panels=None, face=COVER_FACE):
    """Side covers and the bottom pan along frames; panels: [(first, last frame index)] cover panels with a seam
    between them (default one panel)."""
    with p.no_bevel():                                    # the profile carries its own edge rounds
        for i0, i1 in panels or [(0, len(frames) - 1)]:
            for prof in (face, mirror(face)):
                sweep_profile(p, frames[i0:i1 + 1], prof, 'Cover')
        sweep_profile(p, frames, box_profile(-COVER_HW + 0.01, COVER_HW - 0.01, 1.06, COVER_BOT), 'Frame')   # pan


def knee_braces(p, Mx, hw_post=0.40, reach=0.42, z0=0.66, z1=0.94):
    """Flat-bar knee braces from a stand's posts up to the longitudinal beams, both ways along the travel."""
    for s in (-1, 1):
        for d in (-1, 1):
            a, b = V((d * 0.035, s * hw_post, z0)), V((d * reach, s * hw_post, z1))
            c, ln = (a + b) / 2, (b - a).length
            rot = Matrix.Rotation(atan2(-(z1 - z0), d * (reach - 0.035)), 3, 'Y')      # long axis along a -> b
            with p.no_bevel():
                p.box(Mx @ c, (ln, 0.012, 0.05), 'Frame', rot=Mx.to_3x3() @ rot)


def flange_sweeps(p, frames):
    for prof in (COVER_FLANGE, mirror(COVER_FLANGE)):
        sweep_profile(p, frames, prof, 'Yellow')


def stand(p, Mx, hw_post=0.40, foot=FOOT_HW, top=1.06):
    """An H-stand across the sorter in a local frame (x along the travel)."""
    for s in (-1, 1):
        obox(p, Mx, (-0.035, s * hw_post - 0.035, 0.04), (0.035, s * hw_post + 0.035, top - 0.06), 'Frame')
    obox(p, Mx, (-0.035, -hw_post - 0.035, top - 0.12), (0.035, hw_post + 0.035, top - 0.06), 'Frame')
    with p.no_bevel():
        for s in (-1, 1):
            obox(p, Mx, (-0.09, min(s * (hw_post - 0.07), s * foot), 0.0), (0.09, max(s * (hw_post - 0.07), s * foot),
                                                                              0.012), 'Steel')
            obox(p, Mx, (-0.03, s * hw_post - 0.03, 0.012), (0.03, s * hw_post + 0.03, 0.04), 'Dark')
        obox(p, Mx, (-0.02, -hw_post, 0.28), (0.02, hw_post, 0.32), 'Frame')


def drive(p, length):
    """Under the deck, on the pan between the beams: a linear-motor stator at mid-piece (the carriers' reaction
    plates pass 40 mm over it) and the power / data rail the carriers' collectors run on, on brackets along +Y."""
    xm = length / 2
    bx(p, xm - 0.20, xm + 0.20, -0.33, 0.20, COVER_BOT, COVER_BOT + 0.03, 'Frame')            # stator bed
    bx(p, xm - 0.16, xm + 0.16, -0.10, 0.10, COVER_BOT + 0.03, 1.25, 'Dark')                # stator
    with p.no_bevel():
        for k in range(5):                                                                  # cooling ribs
            y = -0.08 + 0.04 * k
            bx(p, xm - 0.15, xm + 0.15, y - 0.004, y + 0.004, 1.25, 1.335, 'Steel')
    bx(p, xm - 0.24, xm - 0.16, -0.30, -0.20, COVER_BOT + 0.03, 1.21, 'Steel')              # terminal box
    p.cylinder((xm - 0.20, -0.25, 1.21), (xm - 0.20, -0.25, 1.24), 0.012, 'Dark', n=6)     # gland
    for x in (0.18, length - 0.18):                                                         # rail brackets
        bx(p, x - 0.015, x + 0.015, 0.28, 0.32, COVER_BOT, 1.30, 'Steel')
    bx(p, 0.0, length, 0.275, 0.325, 1.30, 1.335, 'Dark')                                    # insulated rail
    with p.no_bevel():
        for k, y in enumerate((0.283, 0.300, 0.317)):                                        # conductor strips
            bx(p, 0.0, length, y - 0.003, y + 0.003, 1.335, 1.339, 'Steel' if k != 1 else 'Yellow')


def build_straight(piece=ST, tag='CS'):
    length = sock(piece, 'Path_2')[0]
    n = int(round(length / PITCH))
    fr = straight_frames(0.0, length)
    if n > 2:                                                   # two cover panels per side, a seam at mid-module
        seam = length / 2
        panels = straight_frames(0.002, seam - 0.002) + straight_frames(seam + 0.002, length - 0.002)
        pan = [(0, 1), (2, 3)]
    else:
        panels, pan = straight_frames(0.002, length - 0.002), [(0, 1)]

    def body(p):
        frame_sweeps(p, panels, panels=pan)
        for s in (-1, 1):                                                       # longitudinal beams
            bx(p, 0.0, length, s * 0.40 - 0.03, s * 0.40 + 0.03, 0.94, 1.06, 'Frame')
        stand(p, place(length / 2, 0, 0))
        knee_braces(p, place(length / 2, 0, 0))

    def trim(p):
        flange_sweeps(p, fr)
        for s in (-1, 1):                                                       # pull cords, both sides
            p.cylinder((0.0, s * (COVER_HW + 0.016), 1.30), (length, s * (COVER_HW + 0.016), 1.30), 0.004, 'Yellow',
                       n=4, cap=False)
            for x in (0.25, length - 0.25):
                bx(p, x - 0.01, x + 0.01, s * (COVER_HW + 0.022), s * COVER_HW, 1.29, 1.31, 'Steel')

    def body_far(p):
        """LOD2 body built simple instead of decimated (a 0.25 collapse of the formed fairings and the stand
        crumpled them into slivers that baked dark): flat covers, the pan, the beams and a plain H-stand."""
        frame_sweeps(p, fr, face=COVER_FLAT)
        for s in (-1, 1):
            bx(p, 0.0, length, s * 0.40 - 0.03, s * 0.40 + 0.03, 0.94, 1.06, 'Frame')
            obox(p, place(length / 2, 0, 0), (-0.035, s * 0.40 - 0.035, 0.0), (0.035, s * 0.40 + 0.035, 1.0),
                 'Frame')
        obox(p, place(length / 2, 0, 0), (-0.035, -0.435, 0.94), (0.035, 0.435, 1.0), 'Frame')

    parts = [mk(f'{tag}_Body', body, 0.004, weight=0.5), mk(f'{tag}_Trim', trim, 0.0, weight=0.8),
             mk(f'{tag}_Drive', lambda p: drive(p, length), 0.002, weight=0.3),
             mk(f'{tag}_BodyFar', body_far, 0.0, weight=0.15)]
    plan = {f'{tag}_Body': (0.6, None), f'{tag}_Trim': (1.0, None), f'{tag}_Drive': (0.5, None),
            f'{tag}_BodyFar': (None, 1.0)}
    frames = [place(PITCH / 2 + k * PITCH, 0, 0) for k in range(n)]
    paths = {'Path_1': sock(piece, 'Path_1'), 'Path_2': sock(piece, 'Path_2')}
    return chain_unit(piece, tag, frames, parts, plan, paths, (0.0, 0.0, DECK), skip0=(f'{tag}_BodyFar',))


# =============================================================================
# CrossBeltSorter_Curve
# =============================================================================

def build_curve():
    n = 16
    fr = curve_frames(n)
    stand_angles = (-60.0, 0.0, 60.0)

    def body(p):
        frame_sweeps(p, fr)

    def body_far(p):
        frame_sweeps(p, fr, face=COVER_FLAT)

    def body_far2(p):
        """LOD2's body: flat covers on half the frames, built at its LOD instead of decimated (a 0.3 collapse of
        body_far crumpled the outer cover into a sliver)."""
        frame_sweeps(p, curve_frames(8), face=COVER_FLAT)

    def stands(p):
        for a in stand_angles:
            stand(p, tangent_frame(a), foot=0.50)
            knee_braces(p, tangent_frame(a), reach=0.30)

    def trim(p):
        flange_sweeps(p, fr)

    angles = [-90.0 + 15.0 * i for i in range(13)]

    def post_pt(a, rr=FENCE_R):
        return V((rr * cos(radians(a)), R + rr * sin(radians(a)), 0.0))

    def posts(p):
        for a in angles:
            c = post_pt(a)
            p.cylinder(c + V((0, 0, 0.01)), c + V((0, 0, FENCE_H)), 0.042, 'Yellow', n=4, cap=True)

    def feet(p):
        for a in angles:
            obox(p, tangent_frame(a, FENCE_R), (-0.06, -0.06, 0.0), (0.06, 0.06, 0.01), 'Steel')

    def rails(p):
        for a0, a1 in zip(angles, angles[1:]):
            P0, P1 = post_pt(a0), post_pt(a1)
            d = (P1 - P0).normalized()
            for z in (0.15, 1.15, 2.15):
                p.cylinder(P0 + d * 0.035 + V((0, 0, z)), P1 - d * 0.035 + V((0, 0, z)), 0.014, 'Wire', n=4,
                           cap=False)

    def pickets(p):
        for a0, a1 in zip(angles, angles[1:]):
            P0, P1 = post_pt(a0), post_pt(a1)
            m = 9
            for k in range(1, m + 1):
                c = P0 + (P1 - P0) * (k / (m + 1))
                p.cylinder(c + V((0, 0, 0.15)), c + V((0, 0, 2.15)), 0.005, 'Wire', n=3, cap=False)

    parts = [mk('CC_Body', body, 0.0, weight=0.45), mk('CC_BodyFar', body_far, 0.0, weight=0.15),
             mk('CC_BodyFar2', body_far2, 0.0, weight=0.1),
             mk('CC_Stands', stands, 0.004, weight=0.5),
             mk('CC_Trim', trim, 0.0, weight=0.8), mk('CC_Posts', posts, 0.0, weight=0.5),
             mk('CC_Feet', feet, 0.0, weight=0.4), mk('CC_Rails', rails, 0.0, weight=0.6),
             mk('CC_Pickets', pickets, 0.0, weight=0.3)]
    plan = {'CC_Body': (None, None), 'CC_BodyFar': (1.0, None), 'CC_BodyFar2': (None, 1.0), 'CC_Stands': (0.5, None), 'CC_Trim': (1.0, None), 'CC_Posts': (1.0, 1.0),
            'CC_Feet': (1.0, None), 'CC_Rails': (1.0, None), 'CC_Pickets': (None, None)}
    frames = [tangent_frame(-90.0 + degrees((PITCH / 2 + k * PITCH) / R)) for k in range(N_CU)]

    def band(p):                                                                 # LOD2: the carrier ring
        sweep_profile(p, curve_frames(12), box_profile(-EDGE, EDGE, 1.41, DECK), 'Belt', cap=True)

    paths = {f'Path_{k}': sock(CU, f'Path_{k}') for k in range(1, 10)}
    return chain_unit(CU, 'CC', frames, parts, plan, paths, (0.0, R, DECK), band=band,
                      skip0=('CC_BodyFar', 'CC_BodyFar2'))


# =============================================================================
# CrossBeltSorter_Induction
# =============================================================================

S3 = ARCH + IR * radians(IDEG)
P3 = V((ARCH + IR * sin(radians(IDEG)), IR * (1 - cos(radians(IDEG))), 0.0))
PHI = radians(IDEG)
U_MAIN = 1.0                                # main sync belt end (u along the 30 deg run); the nose belts follow
STRANDS = 4


def ind_frame(s):
    """(x, y, phi) on the induction centre line at length s."""
    if s <= ARCH:
        return s, 0.0, 0.0
    if s <= S3:
        t = (s - ARCH) / IR
        return ARCH + IR * sin(t), IR * (1 - cos(t)), t
    u = s - S3
    return P3.x + u * cos(PHI), P3.y + u * sin(PHI), PHI


def ind_frames(s0, s1, n_arc=6):
    ss = [s0]
    for k in range(1, n_arc):
        s = ARCH + (S3 - ARCH) * k / n_arc
        if s0 < s < s1:
            ss.append(s)
    for s in (ARCH, S3):
        if s0 < s < s1:
            ss.append(s)
    ss = sorted(set(ss + [s1]))
    out = []
    for s in ss:
        x, y, ph = ind_frame(s)
        out.append((x, y, -sin(ph), cos(ph)))
    return out


def ind_place(s, h=0.0):
    x, y, ph = ind_frame(s)
    return place(x - h * sin(ph), y + h * cos(ph), ph)


def u_end_side(h):
    """u (along the 30 deg run) where the offset line h meets the carrier edge line (local y = Path_4's)."""
    y4 = sock(IN, 'Path_4')[1]
    return (y4 - P3.y - h * cos(PHI)) / sin(PHI)


def build_induction():
    # The frames stop where they would reach the sorter's side cover (its outer face is COVER_HW - EDGE before the
    # carrier edge); the nose belts run on over it, carried by a nose beam that rests on the cover flange.
    back = (COVER_HW - EDGE + 0.01) / sin(PHI)
    L_END = u_end_side(FW) - back                # the left frame (sorter side) reaches the edge first
    R_END = u_end_side(-BW - 0.004) - back       # the right frame: where its inner face would meet it
    M30 = Matrix.Translation(P3) @ Matrix.Rotation(PHI, 4, 'Z')
    sw = (2 * BW - (STRANDS - 1) * 0.016) / STRANDS
    strands = []
    for k in range(STRANDS):
        o = -BW + sw / 2 + k * (sw + 0.016)
        strands.append((o, u_end_side(o + sw / 2) - 0.006))

    def frames(p):
        for side, s_end in ((1, S3 + L_END), (-1, S3 + R_END)):
            prof = box_profile(min(side * BW, side * FW), max(side * BW, side * FW), 1.38, DECK + 0.02)
            sweep_profile(p, ind_frames(0.0, s_end), prof, 'Cover', cap=True)
        # nose beam under the stepped belt ends, along the carrier edge
        y4 = sock(IN, 'Path_4')[1]
        yb0, yb1 = y4 - (COVER_HW - EDGE) + 0.012, y4 - 0.03            # over the cover flange (top COVER_TOP)
        xl = (M30 @ V((u_end_side(FW) - (y4 - yb0) / sin(PHI), FW, 0))).x
        xr = (M30 @ V((u_end_side(-BW) - (y4 - yb1) / sin(PHI), -BW, 0))).x
        bx(p, xl, xr, yb0, yb1, COVER_TOP, COVER_TOP + 0.035, 'Frame')
        obox(p, M30, (U_MAIN + 0.005, -BW, 1.40), (U_MAIN + 0.045, BW, 1.445), 'Frame')

    legs = [(0.18, (1, -1)), (ARCH + IR * radians(IDEG / 2), (1, -1)), (S3 + 0.5, (1, -1)),
            (S3 + L_END - 0.12, (1, -1)), (S3 + 1.9, (-1,))]

    def posts(p):
        for s, sides in legs:
            for side in sides:
                obox(p, ind_place(s), (-0.025, side * 0.355 - 0.025, 0.012), (0.025, side * 0.355 + 0.025, 1.38),
                     'Frame')

    def leg_details(p):
        for s, sides in legs:
            Mx = ind_place(s)
            for side in sides:
                a, b = sorted((side * 0.33, side * 0.385))
                obox(p, Mx, (-0.07, a, 0.0), (0.07, b, 0.012), 'Steel')
            if len(sides) == 2:
                obox(p, Mx, (-0.02, -0.33, 0.28), (0.02, 0.33, 0.32), 'Frame')
                obox(p, Mx, (-0.025, -0.33, 1.33), (0.025, 0.33, 1.38), 'Frame')
        obox(p, M30, (0.25, -0.30, 1.24), (0.45, -0.10, 1.37), 'Dark')            # drive, machine side
        local(p, M30, lambda q: q.cylinder((0.35, -0.10, 1.30), (0.35, 0.10, 1.30), 0.06, 'Frame', n=10))

    def belts(p):
        bx_ = lambda q, x0, x1, y0, y1, z0, z1: q.extrude(stadium(x0, x1, z0, z1), 'Y', y0, y1, 'Belt')  # noqa
        bx_(p, 0.005, ARCH - 0.005, -BW, BW, DECK - 0.06, DECK)                        # under the arch
        sweep_profile(p, ind_frames(ARCH + 0.004, S3 - 0.004), box_profile(-BW, BW, DECK - 0.06, DECK), 'Belt',
                      cap=True)                                                       # belt curve
        local(p, M30, lambda q: bx_(q, 0.004, U_MAIN, -BW, BW, DECK - 0.06, DECK))     # synchronising belt
        for o, ue in strands:                                                         # nose belts
            local(p, M30, lambda q, o=o, ue=ue: bx_(q, U_MAIN + 0.05, ue, o - sw / 2, o + sw / 2, DECK - 0.04,
                                                     DECK))

    def arch(p):
        top = 2.40
        for x in (0.02, ARCH - 0.02):
            for s in (-1, 1):
                bx(p, x - 0.02, x + 0.02, s * 0.355 - 0.02, s * 0.355 + 0.02, DECK + 0.02, top - 0.04, 'Alu')
            bx(p, x - 0.02, x + 0.02, -0.375, 0.375, top - 0.04, top, 'Alu')
        for s in (-1, 1):
            bx(p, 0.0, ARCH, s * 0.355 - 0.02, s * 0.355 + 0.02, top - 0.04, top, 'Alu')
            bx(p, 0.0, ARCH, s * 0.355 - 0.02, s * 0.355 + 0.02, DECK + 0.02, DECK + 0.06, 'Alu')

    def heads(p):
        top = 2.40
        for x0, y0 in ((0.05, -0.20), (0.17, 0.04)):                                  # top heads
            bx(p, x0, x0 + 0.14, y0, y0 + 0.16, 2.20, top - 0.04, 'Scanner')
            bx(p, x0 + 0.02, x0 + 0.12, y0 + 0.02, y0 + 0.14, 2.193, 2.20, 'Glass')
        for s in (-1, 1):                                                             # side heads, angled down
            rot = Matrix.Rotation(radians(-s * 40.0), 3, 'X')
            c = V((ARCH / 2, s * 0.265, 2.25))
            p.box(c, (0.12, 0.10, 0.13), 'Scanner', rot=rot)
            p.box(c + rot @ V((0, -s * 0.052, 0.0)), (0.09, 0.006, 0.09), 'Glass', rot=rot)
        bx(p, ARCH - 0.04, ARCH + 0.02, -0.375, -0.335, 1.72, 1.92, 'Scanner')       # control box, machine side
        p.cylinder((ARCH + 0.02, -0.355, 1.88), (ARCH + 0.028, -0.355, 1.88), 0.012, 'LensG', n=8)
        for s in (-1, 1):                                                             # photo-eyes at the exit
            bx(p, ARCH + 0.03, ARCH + 0.06, s * 0.355 - 0.02, s * 0.355 + 0.02, DECK + 0.02, DECK + 0.06, 'Dark')

    parts = [mk('CI_Frame', frames, 0.003, weight=0.6), mk('CI_Posts', posts, 0.0, weight=0.5),
             mk('CI_Legs', leg_details, 0.0, weight=0.5), mk('CI_Belts', belts, 0.0, weight=0.5),
             mk('CI_Arch', arch, 0.0, weight=0.9), mk('CI_Heads', heads, 0.003, weight=1.0)]
    plan = {'CI_Frame': (0.5, 0.15), 'CI_Posts': (1.0, 0.5), 'CI_Legs': (0.5, None), 'CI_Belts': (0.6, 0.2),
            'CI_Arch': (1.0, 0.2), 'CI_Heads': (0.5, None)}
    x3, y3 = P3.x, P3.y
    u = IBELT
    paths = {'Path_1': (0.0, 0.0, DECK), 'Path_2': (ARCH, 0.0, DECK), 'Path_3': (x3, y3, DECK),
             'Path_4': (x3 + u * cos(PHI), y3 + u * sin(PHI), DECK)}
    return Unit(IN, {None: parts}, plan, paths)


# =============================================================================
# CrossBeltSorter_Chute
# =============================================================================

def zs(x):
    """Top of the slide at x (the parcel path: carrier edge at the deck -> the lip)."""
    return DECK - (x - EDGE) * CH_TAN


def build_chute():
    X0, X1 = EDGE + 0.005, EDGE + CH_RUN
    t = 0.004
    hw = CH_W / 2
    a = atan(CH_TAN)

    def sheet(p):
        top = [(X0, zs(X0) - 0.035), (X0, zs(X0) - 0.003), (X0 + 0.006, zs(X0 + 0.006)),
               (X1 - 0.010, zs(X1 - 0.010)), (X1 - 0.002, CH_LIP - 0.004), (X1, CH_LIP - 0.014),
               (X1, CH_LIP - 0.045)]
        bot = [(X1 - t, CH_LIP - 0.045), (X1 - t, CH_LIP - 0.016), (X1 - 0.010, zs(X1 - 0.010) - t),
               (X0 + 0.006 + t, zs(X0 + 0.006) - t), (X0 + t, zs(X0) - 0.035)]
        p.extrude(list(reversed(top + bot)), 'Y', -hw + 0.006, hw - 0.006, 'Stainless')

    def braces(p):
        for s in (-1, 1):                                                         # stiffeners along the fall
            c = V(((0.62 + 2.30) / 2, s * 0.25, zs((0.62 + 2.30) / 2) - t - 0.03))
            p.box(c, (2.30 - 0.62, 0.04, 0.06), 'Frame', rot=Matrix.Rotation(a, 3, 'Y'))
        for x in (0.75, 2.25):                                                    # cross members
            bx(p, x - 0.025, x + 0.025, -hw + 0.006, hw - 0.006, zs(x) - t - 0.11, zs(x) - t - 0.06, 'Frame')

    def walls(p):
        top0, top1 = 1.542, 1.242
        prof = [(X0, 1.445), (X1, CH_LIP - 0.10), (X1, top1), (X0, top0)]
        for s in (-1, 1):
            y0, y1 = (hw - 0.006, hw) if s > 0 else (-hw, -hw + 0.006)
            p.extrude(prof, 'Y', y0, y1, 'ChuteSide')
        bx(p, 1.55, 1.85, -hw - 0.003, -hw, 1.14, 1.30, 'Plate')                 # blank number plate (a decal later)

    def rims(p):
        for s in (-1, 1):
            p.cylinder((X0, s * (hw - 0.008), 1.542), (X1, s * (hw - 0.008), 1.242), 0.008, 'ChuteSide', n=6)

    def posts(p):
        for x in (0.75, 2.25):
            for s in (-1, 1):
                bx(p, x - 0.025, x + 0.025, s * 0.40 - 0.025, s * 0.40 + 0.025, 0.012, zs(x) - t - 0.11, 'Frame')

    def legs(p):
        for x in (0.75, 2.25):
            for s in (-1, 1):
                bx(p, x - 0.06, x + 0.06, s * 0.40 - 0.045, s * 0.40 + 0.045, 0.0, 0.012, 'Steel')
            bx(p, x - 0.02, x + 0.02, -0.375, 0.375, 0.26, 0.30, 'Frame')
        for s in (-1, 1):
            bx(p, 0.775, 2.225, s * 0.40 - 0.02, s * 0.40 + 0.02, 0.26, 0.30, 'Frame')

    def fittings(p):
        x = 2.30
        zt = 1.542 - (x - X0) * (0.30 / (X1 - X0))                              # wall top at x
        bx(p, x - 0.03, x + 0.03, -hw, -hw + 0.04, zt - 0.01, zt + 0.012, 'Dark')       # lamp on the -Z wall
        p.cylinder((x, -hw + 0.022, zt + 0.012), (x, -hw + 0.022, zt + 0.06), 0.010, 'Dark', n=6)
        p.cylinder((x, -hw + 0.022, zt + 0.06), (x, -hw + 0.022, zt + 0.12), 0.021, 'LensA', n=10)
        p.cylinder((x, -hw + 0.022, zt + 0.12), (x, -hw + 0.022, zt + 0.13), 0.023, 'Dark', n=10)
        for s in (-1, 1):                                                         # hangers on the sorter flange
            bx(p, X0 + 0.01, X0 + 0.06, s * (hw - 0.07) - 0.02, s * (hw - 0.07) + 0.02, COVER_TOP, zs(X0 + 0.06) - t,
               'Frame')
        p.cylinder((X1 - 0.004, -hw + 0.008, CH_LIP - 0.03), (X1 - 0.004, hw - 0.008, CH_LIP - 0.03), 0.012,
                   'Rubber', n=6)                                                  # rubber edge under the lip
        zp = zs(2.0) + 0.16                                                        # full sensor + reflector
        bx(p, 1.98, 2.04, hw - 0.03, hw - 0.006, zp - 0.03, zp + 0.03, 'Dark')
        bx(p, 1.99, 2.03, -hw + 0.006, -hw + 0.014, zp - 0.02, zp + 0.02, 'LensR')

    parts = [mk('CH_Sheet', sheet, 0.0, weight=0.8), mk('CH_Braces', braces, 0.0, weight=0.5),
             mk('CH_Walls', walls, 0.0, weight=0.6), mk('CH_Rims', rims, 0.0, weight=0.8),
             mk('CH_Posts', posts, 0.003, weight=0.6), mk('CH_Legs', legs, 0.0, weight=0.5),
             mk('CH_Fittings', fittings, 0.002, weight=1.2)]
    plan = {'CH_Sheet': (1.0, 1.0), 'CH_Braces': (1.0, None), 'CH_Walls': (1.0, 1.0), 'CH_Rims': (1.0, None),
            'CH_Posts': (1.0, 0.3), 'CH_Legs': (1.0, None), 'CH_Fittings': (0.3, None)}
    paths = {f'Path_{k}': sock(CH, f'Path_{k}') for k in range(1, 5)}
    return Unit(CH, {None: parts}, plan, paths)


# =============================================================================
# LODs, bake, export
# =============================================================================

def flatten(o):
    if o.location.length > 0:
        o.data.transform(Matrix.Translation(o.location))
        o.location = (0, 0, 0)


def build_lods(units):
    for u in units:
        pc = u.piece
        far = [p for p in u.parts if p.name in u.skip0]
        for node, parts in pc.nodes.items():
            stem = f'{u.name}__{node or u.name}'
            levels = []
            for lvl in (1, 2):
                prx = u.proxies.get((node, lvl))
                if prx is not None:
                    prx.name = prx.data.name = f'{stem}_LOD{lvl}'
                    levels.append(prx)
                    continue
                keep = []
                for p in parts:
                    rule = u.plan.get(p.name, (1.0, 1.0))[lvl - 1]
                    if rule is not None:
                        keep.append(K.make_lod(p, rule, f'{p.name}_L{lvl}', sharp=40))
                if not keep:
                    break
                levels.append(K.join(keep, f'{stem}_LOD{lvl}'))
            pc.meshes[node] = [K.join([p for p in parts if p.name not in u.skip0], f'{stem}_LOD0')] + levels
        K.remove_objects(far)
        for meshes in pc.meshes.values():
            for m in meshes:
                flatten(m)


def bake(units, bake_size, save_size):
    """One atlas for every part and proxy of the kit; the proxies' texels come from their node's LOD0 parts."""
    parts = [p for u in units for p in u.parts]
    proxies = [p for u in units for p in u.proxies.values()]
    K.atlas_unwrap(parts + proxies, margin=GAP, weights=WEIGHTS)
    offs = []
    for i, u in enumerate(units):
        d = V(((i % 2) * SPACING, (i // 2) * SPACING, 0))
        for o in u.parts + list(u.proxies.values()):
            o.location = o.location + d
        offs.append(d)
    ghosts = []
    for u in units:                                                # the tiling modules' neighbours
        if u.name in (ST, FI):
            ln = MODULE if u.name == ST else FILLER
            for p in u.parts:
                if p.name.startswith(('CS_', 'CF_')):
                    ghosts += K.add_ghosts(p, [V((ln, 0, 0)), V((-ln, 0, 0))])
    scene = bpy.context.scene
    scene.world = scene.world or bpy.data.worlds.new('BakeWorld')
    scene.world.light_settings.distance = 0.3
    for p in proxies:
        p.hide_render = True
    margin = max(2, int(GAP * bake_size / 2))
    paths = LU.gpu_or_cpu(K.bake_texture_set, parts, OUT_DIR, NAME, bake_size, save_size, margin=margin)
    K.remove_objects(ghosts)
    for p in proxies:
        p.hide_render = False
    jobs = []
    for u in units:
        for (node, _), prx in u.proxies.items():
            srcs = list(u.nodes[node])
            jobs.append((prx, srcs, 0.08))
    maps = [(paths['albedo'], 'rgb', (0.04, 0.042, 0.045, 1.0)), (paths['metallic'], 'rgba', (0, 0, 0, 0.3)),
            (paths['normal'], 'normal', (0.5, 0.5, 1.0, 1)), (paths['occlusion'], 'rgb', (0.6, 0.6, 0.6, 1))]
    if jobs:
        LU.gpu_or_cpu(K.transfer_to_proxies, jobs, maps, margin=max(1, int(GAP * save_size / 2)),
                      atlas=parts + proxies)
    for d, u in zip(offs, units):
        for o in u.parts + list(u.proxies.values()):
            o.location = o.location - d
    mat = K.make_runtime_material(NAME, paths)
    K.assign_single_material(parts + proxies, mat)
    return paths


# =============================================================================
# --look
# =============================================================================

def levels_of(u):
    return [[m[i] for m in u.piece.meshes.values() if len(m) > i] for i in range(3)]


def carriers_of(u):
    return [V(u.piece.sockets[f'Carrier_{k}']) for k in range(1, 1000) if f'Carrier_{k}' in u.piece.sockets]


def first_belt(u):
    """(lo, hi) of carrier 1's belt: the chain's LOD0 faces in the Belt material round Carrier_1."""
    me = u.piece.meshes['Carriers'][0].data
    bi = [i for i, m in enumerate(me.materials) if m and m.name.startswith('Belt')]
    c = carriers_of(u)[0]
    pts = np.array([me.vertices[v].co[:] for f in me.polygons if f.material_index in bi for v in f.vertices])
    pts = pts[np.hypot(pts[:, 0] - c.x, pts[:, 1] - c.y) < 0.5]
    return pts.min(axis=0), pts.max(axis=0)


def measure(u, ring):
    if u.name in (ST, FI, CU):
        cs = carriers_of(u)
        pitch = (cs[1] - cs[0]).length
        if u.name in (ST, FI):
            lo, hi = first_belt(u)
            out = {'carrier_pitch': pitch, 'carrier_across': float(hi[1] - lo[1]),
                   'carrier_along': float(hi[0] - lo[0]), 'deck': float(hi[2]), 'carriers_per_piece': len(cs)}
            if u.name == ST:
                out.update(ring)
            return out
        centre = V((0, R, DECK))
        radii = [(c - centre).length for c in cs]
        fence = u.pre['post_x'] - 0.06 - (R + EDGE)                     # the outer foot plate's centre - the edge
        return {'radius': sum(radii) / len(radii), 'fence_gap': fence, 'carriers_per_piece': len(cs),
                'chord_pitch': pitch}
    if u.name == IN:
        lv = levels_of(u)[0]
        p1, p2, p3, p4 = (V(u.paths[f'Path_{k}']) for k in range(1, 5))
        d = p4 - p3
        return {'scan_arch': p2.x - p1.x, 'curve_radius': IR, 'curve_deg': degrees(atan2(p3.y, p3.x - p2.x)) * 2,
                'belt': d.length, 'belt_angle_deg': degrees(atan2(d.y, d.x)),
                'arch_top': float(L.bounds(lv)[1][2])}
    lv = levels_of(u)[0]
    lo, hi = L.bounds(lv)
    p2, p3 = V(u.paths['Path_2']), V(u.paths['Path_3'])
    return {'horizontal': float(hi[0] - lo[0]), 'slope_deg': degrees(atan2(p2.z - p3.z, p3.x - p2.x)),
            'lip': zs(EDGE + CH_RUN), 'width': float(hi[1] - lo[1])}


def roll_cage():
    """The library's RollCage LOD0 (build/LoadUnits.blend) for the preview, or None.  -> (object, open side y sign)."""
    blend = os.path.join(BUILD_DIR, 'LoadUnits.blend')
    if not os.path.exists(blend):
        return None
    with bpy.data.libraries.load(blend, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n == 'RollCage_LOD0']
    if not dst.objects:
        return None
    ob = dst.objects[0]
    bpy.context.scene.collection.objects.link(ob)
    ob.parent = None
    ob.data.materials.clear()
    ob.data.materials.append(MATS['Alu'])
    co = np.array([v.co[:] for v in ob.data.vertices])
    back = 1.0 if (co[:, 1] > 0.3).sum() > (co[:, 1] < -0.3).sum() else -1.0
    return ob, -back


def look(args, units):
    for u in units:                                                        # measured on the parts, before the join
        u.pre = {'post_x': float(L.bounds([o for o in u.parts if o.name == 'CC_Feet'])[1][0])} if u.name == CU else {}
        big = sorted(((K.tri_count(o), o.name) for o in u.parts), reverse=True)[:6]
        print(f'[sorter] {u.name} parts (tris): ' + ', '.join(f'{n} {t}' for t, n in big))
    build_lods(units)
    bpy.context.view_layer.update()
    by = {u.name: u for u in units}
    n = {k: len(carriers_of(by[k])) for k in (ST, FI, CU)}
    run = N_MOD * MODULE + FILLER                                          # a straight run of whole pieces
    ring = {'straight': run, 'radius': R, 'carriers': 2 * (N_MOD * n[ST] + n[FI]) + 2 * n[CU]}
    print(f'[sorter] loop: 2 x ({N_MOD} x {n[ST]} + {n[FI]}) + 2 x {n[CU]} = {ring["carriers"]} carriers; '
          f'2 x {run:.3f} + 2 pi {R:.4f} = {2 * run + 2 * pi * R:.4f} m = {(2 * run + 2 * pi * R) / PITCH:.4f} pitches')
    ok = True
    for u in units:
        lv = levels_of(u)
        ok &= L.check(u.name, {u.name: lv}, u.paths, measure(u, ring))
    if args.no_render:
        return ok
    scene_objs, lods = [], [[], []]

    def put(u, Mx, primary):
        lv = levels_of(u)
        out = []
        for i, level in enumerate(lv):
            for o in level:
                if primary:
                    o.matrix_world = Mx @ o.matrix_world
                    if i == 0:
                        out.append(o)
                    else:
                        lods[i - 1].append(o)
                elif i == 0:
                    c = o.copy()
                    bpy.context.scene.collection.objects.link(c)
                    c.matrix_world = Mx @ o.matrix_world
                    out.append(c)
        scene_objs.extend(out)
        return out

    yi = -EDGE - sock(IN, 'Path_4')[1]                                     # induction on the right (-Z) side
    chutes = (-MODULE + 0.5, -MODULE + 1.7)
    put(by[ST], place(-2 * MODULE, 0, 0), False)                           # copies first (from the origin)
    put(by[ST], place(-3 * MODULE, 0, 0), False)
    put(by[ST], place(0, 2 * R, pi), False)                               # the return straight
    put(by[CH], place(chutes[1], 0, -pi / 2), False)
    put(by[CU], Matrix(), True)                                           # three straights into the curve
    put(by[ST], place(-MODULE, 0, 0), True)
    put(by[FI], place(-3 * MODULE - FILLER, 0, 0), True)
    put(by[IN], place(-3 * MODULE, yi, 0), True)
    put(by[CH], place(chutes[0], 0, -pi / 2), True)
    cage = roll_cage()
    cages = []
    for k, xc in enumerate(chutes):
        cx = sock(CH, 'Path_4')[0]
        if cage:
            ob, open_y = cage
            if k == 0:
                side = '+' if open_y > 0 else '-'
                print(f'[sorter] preview roll cage: open side on its {side}Y, turned to the chute')
            c = ob if k == 0 else ob.copy()
            if k:
                bpy.context.scene.collection.objects.link(c)
            # open side towards the chute (+Y in the world here)
            c.matrix_world = place(xc, -cx, 0.0 if open_y > 0 else pi)
            cages.append(c)
        else:
            cages.append(L._box(f'Cage{k}', (0.72, 0.80, 1.80), (xc, -cx, 0.0), (0.55, 0.56, 0.57)))
    main = scene_objs + cages
    z = DECK
    extras = [
        dict(name='carriers, end walls, covers', loc=(-1.7, 1.7, 2.35), target=(-2.7, 0.0, 1.45), lens=30),
        dict(name='chutes, lamp, roll cages', loc=(1.1, -4.4, 2.4), target=(-0.7, -1.9, 1.1), lens=28),
        dict(name='scan arch and 30 deg curve', loc=(-7.4, -3.1, 2.5), target=(-6.0, -1.4, 1.8), lens=30),
        dict(name='nose belts at the carrier edge', loc=(-3.9, -1.9, 3.7), target=(-3.8, -0.7, z), lens=35),
        dict(name='curve, fence', loc=(9.0, 1.5, 3.4), target=(2.6, 4.0, 1.1), lens=28),
        dict(name='under the frame, stands', loc=(-4.6, 2.0, 0.6), target=(-5.3, 0.0, 0.95), lens=26),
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
        for pc in (ST, FI, CU, IN, CH):
            d = os.path.join(args.out, L.snake(pc)) if args.out else ''
            L.baked_sheet(pc, blend, d, piece=pc, quick=args.quick)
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
    units = [build_straight(), build_straight(FI, 'CF'), build_curve(), build_induction(), build_chute()]
    if args.look:
        if not args.out:
            BUILD_DIR = os.path.join(KIT, 'build')
        ok = look(args, units)
        print(f'[sorter] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    TT.OUT_DIR = OUT_DIR
    os.makedirs(OUT_DIR, exist_ok=True)
    bake(units, args.bake, args.save)
    build_lods(units)
    pieces = [u.piece for u in units]
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    TT.export(units)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{NAME}.blend'))
    print(f'[sorter] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
