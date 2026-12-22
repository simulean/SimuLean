"""
SimuLean kit: shuttle AS/RS for totes -- double-deep tote racking with one level-bound shuttle per level, a
double-load tote lift and a level buffer per level and side at the aisle front, the lift-zone fence and the top
service walkway.  The tote variant of asrs.py (its upright frame and bracing, parameterised); the pallet kit's
output is unchanged.  Generic, no brands or marks.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/tote_shuttle_asrs.py --
            [--bake 2048] [--save 1024] [--quick] [--cpu] [--no-render] [--look | --baked] [--out DIR]

Outputs (a kit: one FBX per piece, one shared texture set / material ToteShuttleAsrs.mat)
    Assets/SimuLean.Unity/Art/Models/ToteShuttleAsrs/<Piece>.fbx, Tools/Blender/build/ToteShuttleAsrs.blend

Frame (kit rules, simulean_modular): authored +X = Unity +X, authored +Y = Unity +Z, authored +Z = Unity +Y;
exported turned 180 deg (rotate_to_export): the Unity position of an authored (x, y, z) is (x, z, y).  The aisle runs
along Unity Z.  Sizes, sockets, budgets: specs/ToteRack_Bay.json, ToteShuttle.json, ToteLift.json, LevelBuffer.json
(the X5 design's spec blocks) and specs/ToteShuttleAsrs.json (`pieces`: the other pieces).  The tote's size is read
from specs/SmallLoadCarrier_600x400x280.json (the reused tote, X5's Tote_SmallLoadCarrier_600x400x280) when it
exists, else from warehouse_load_units.py; no other model's size is typed here.

Pieces (Unity coordinates, metres; L = the level heights 0.80 + 0.45 (n - 1), n = 1..12, = tote base = shuttle deck)
    Rack_Bay      segment, 2.0 m along Unity Z: ONE side of a double-deep bay -- 4 tote positions at 0.50 (the tote's
                  short side to the aisle), 12 levels, depth 1.30 on Unity +X of the aisle edge (front / rear tote
                  centres 0.31 / 0.93 from it = 0.76 / 1.38 from the aisle centre with a 0.90 aisle).  Upright frame
                  at z 0 (blue, 50 mm along the aisle, so a shuttle arm passes between it and a tote), galvanised
                  level beams front and rear with their top at L, two angle supports under each tote's long edges,
                  top ties at 7.2 (LOD1 keeps a box per support).  Origin on the floor at the aisle edge and bay
                  start; the row on the other side of
                  the aisle is turned 180 deg about Y.  CellOrigin (0.31, 0.80, 0.25) = tote base centre of level 1,
                  position 1, front; the other cells by the pitches (0.50 along Z, 0.62 deep, 0.45 up).
    Rack_End      cap: the upright frame (and bracing) that closes a rack row where no lift zone follows.
    LiftZone_Bay  both rack sides of one aisle from the rack end to the lift carriage (Unity z 0 .. 1.75), origin
                  on the floor at the aisle centre and the rack end.  Upright frames at both ends (the lift end is an
                  open portal: no bracing, so totes roll through); per level and side a front beam with its top at L
                  (it carries Aisle_Rails, as the rack beams do), a transfer plate at L from the aisle edge to the
                  buffer (0.45 .. 0.72 from the aisle centre), 40 mm cross beams whose top is L - 0.12 at both ends,
                  so a LevelBuffer (centre line 1.10 from the aisle centre, z 0 .. 1.6) sits on them with its roller
                  top at L, and a two-roller bridge from 1.6 to 1.75 that closes the gap to the carriage.  The
                  ToteLift stands 2.2 m beyond the rack end (carriage 1.75 .. 2.65).
    Aisle_Rails   segment, 2.0 m along Unity Z, origin on the floor at the aisle centre: the shuttles' running rails
                  of all 12 levels on both rack faces (x +-0.405 .. +-0.45, flange top L - 0.088) and a busbar on -X.
                  Run it over the storage length plus the lift zone, 1.75 (the shuttles reach the buffers).
    Top_Walkway   segment, 2.0 m along Unity Z, origin on the floor at the aisle centre: grating over the aisle at
                  6.20 (one level pitch above level 12) on two stringers, toe boards, posts and rails up to 7.30
                  (1.1 over the grating).  Run it over the lift zone to Top_Walkway_End.
    Top_Walkway_End  fixed, origin on the floor at the aisle centre where the walkway run ends (rack end + 1.75): a
                  0.60 landing on two posts, end rail with a self-closing gate, a caged ladder to the floor, all within
                  +-0.45 between the two lifts and short of the fence (rack end + 3.10 < 3.20).
    ZoneFence_Panel / ZoneFence_End / ZoneFence_Door   the lift-zone fence in the AS/RS colour (safety_fence.py's
                  posts and mesh): a 2.0 m segment (posts at 0 and 1.0), the end post, a 1.0 m door whose leaf is
                  `Door` (hinge at z 0.042: rotate about local Y).
    ToteShuttle   vehicle frame (travels along Unity Z, either way), origin = LoadSocket on the deck top, which runs
                  level with the beam tops; body 0.12 under it (two end blocks with flanged wheels on the rails,
                  chassis, drive), arms and fingers up to 0.10 over it.  Telescopic arms on both sides of the tote:
                  Arms (middle stage) > ArmTip (top stage), both pivoted at the origin.  For a tote-centre travel s
                  along Unity X (+ or -, up to arm_reach 1.45: front cell 0.76, rear 1.38, buffer 1.10) set
                  Arms.localPosition.x = s / 2 and ArmTip.localPosition.x = s / 2.  Finger_1 .. Finger_4 (children
                  of ArmTip, pivots on their hinges at the tote's ends, +-0.33): paddles standing up = folded out (at
                  rest, while the arms pass a tote); folded in they reach 40 mm into the tote's envelope to push or
                  pull it: localEulerAngles.x = +90 for Finger_1 / 2 (Unity -Z arm), -90 for Finger_3 / 4 (+Z arm).
    ToteLift      station frame (flow Unity +X; in-lift yaw 90, out-lift yaw -90), origin on the floor at the mast
                  centre: two masts 0.9 apart (Unity z +-0.45) with belts, head drive at 7.4, a roller carriage for
                  two totes.  Carriage pivot at the roller top: localPosition.y = the stop height, 0.85 (I/O, rest)
                  and 0.80 .. 5.75 (levels 1 .. 12).  Place_1 (-0.225, 0.85, 0) / Place_2 (0.225, 0.85, 0) under it.
    LevelBuffer   roller conveyor for two totes, flow Unity +X (in-buffers yaw 90, out-buffers yaw -90), origin at
                  the downstream place on the roller top (frame and rollers all below it, 0.12 deep); Place_1
                  (-0.75, 0, 0), Place_2 (0, 0, 0).  One renderer: the rollers do not turn (the totes move).

    --look    no bake: LODs with the source materials, the spec check per piece (exit code 1 on a miss) and one
              contact sheet: one bay stack each side of the aisle with shuttles, the lift zone with its buffers, two
              lifts (one with two totes), the walkway and the fence, a 1.75 m person.
"""

import os
import sys
import argparse
import time
from math import pi

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
from mathutils import Matrix, Vector        # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_modular as KM               # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import Part, finish       # noqa: E402
import asrs as A                            # noqa: E402  (upright frame, bracing)
import safety_fence as SF                   # noqa: E402  (fence posts, panels, mesh)
import warehouse_load_units as WLU          # noqa: E402  (the reused tote)
from paint_shop_parts import grating        # noqa: E402

V = Vector
NAME = 'ToteShuttleAsrs'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir(NAME)
BUILD_DIR = os.path.join(KIT, 'build')
KIT_SPEC = L.load_spec(NAME)

RB, SH, LF, LB = 'ToteRack_Bay', 'ToteShuttle', 'ToteLift', 'LevelBuffer'
TOTE_MODEL = 'SmallLoadCarrier_600x400x280'          # the reused tote (warehouse_load_units.py; X5: Tote_...)


def tote_size():
    """(length, width, height, envelope width) of the reused tote: its spec when there is one, else
    warehouse_load_units.py's nominal size."""
    for name in (TOTE_MODEL, 'Tote_' + TOTE_MODEL):
        sp = L.load_spec(name, required=False)
        if sp:
            return L.value(name, 'length'), L.value(name, 'width'), L.value(name, 'height'), sp['size'][0]
    for s in WLU.KLT_SIZES:
        if WLU.klt_name(*s) == TOTE_MODEL:
            return tuple(v / 1000.0 for v in s) + (s[1] / 1000.0,)
    raise KeyError(TOTE_MODEL)


TOTE_L, TOTE_W, TOTE_H, TOTE_ENV_W = tote_size()

# rack (ToteRack_Bay)
POS_N, POS_P = int(L.value(RB, 'positions')), L.value(RB, 'position_pitch')
BAY = POS_N * POS_P                                  # 2.0 along the aisle
LEVEL_N, LEVEL_P, LEVEL_1 = int(L.value(RB, 'levels')), L.value(RB, 'level_pitch'), L.value(RB, 'level_1')
LEVELS = [LEVEL_1 + LEVEL_P * i for i in range(LEVEL_N)]
DEPTH, DEPTH_P, AISLE = L.value(RB, 'depth'), L.value(RB, 'depth_pitch'), L.value(RB, 'aisle')
RACK_H = L.load_spec(RB)['size'][1]
FRONT = L.value(RB, 'front_centre_from_aisle_centre') - AISLE / 2     # tote centres from the aisle edge
REAR = FRONT + DEPTH_P
UP_W, UP_D = 0.05, 0.07                              # upright: along the aisle, across
BEAM_H, BEAM_T = 0.08, 0.05
WALK = LEVELS[-1] + LEVEL_P                          # walkway grating top (a 13th level)
RAIL_TOP = WALK + 1.10                               # walkway handrail top
WE_LANDING = 0.60                                    # walkway end: landing length to the ladder

# shuttle (ToteShuttle)
SH_W, SH_TOP, SH_L = L.load_spec(SH)['size'][0], L.load_spec(SH)['size'][1] + L.load_spec(SH)['base'], \
    L.load_spec(SH)['size'][2]
BELOW = L.value(SH, 'below_deck')
REACH = L.value(SH, 'arm_reach')
RAIL_IN = SH_W / 2 - 0.02                            # rail flange inner edge = the wheels' inner face
FLANGE_TOP = -0.088                                  # rail flange top under the deck (wheel tread)
WHEEL_R = 0.035
STAGE = (0.400, 0.390, 0.380)                        # arm stages' half-lengths: base (fixed), Arms, ArmTip
STAGE_Y = ((0.2235, 0.248), (0.2130, 0.2225), (0.2035, 0.2120))  # their faces from the shuttle centre line
MIN_OVERLAP = 0.045                                  # a telescopic stage keeps this much in its guide at full reach
FINGER_IN = 0.040                                    # a folded-in finger reaches this far into the tote's envelope
FINGER_Z = SH_TOP - (STAGE_Y[2][0] - (TOTE_ENV_W / 2 - FINGER_IN))   # hinge height: paddle length = reach inward
FINGER_X = (-(TOTE_L / 2 + 0.03), TOTE_L / 2 + 0.03)  # at the tote's two ends

# lift (ToteLift) and buffer (LevelBuffer)
MAST = L.value(LF, 'mast')
PLACE_P, IO = L.value(LF, 'place_pitch'), L.value(LF, 'io_height')
CAR_MIN, CAR_MAX = L.value(LF, 'carriage_min'), L.value(LF, 'carriage_max')
LIFT_H = L.load_spec(LF)['size'][1]
LIFT_DX, LIFT_FROM_RACK = L.value(LF, 'offset_from_aisle'), L.value(LF, 'z_from_rack_end')
BUF_L, BUF_P = L.value(LB, 'length'), L.value(LB, 'place_pitch')
BUF_W, BUF_D = L.load_spec(LB)['size'][2], -L.load_spec(LB)['base']
BUF_X1 = (BUF_L - BUF_P) / 2                         # downstream end past Place_2
BUF_X0 = BUF_X1 - BUF_L
BUF_CX = LIFT_DX - AISLE / 2                         # buffer centre line from the aisle edge (0.65)
LZ_L = LIFT_FROM_RACK - MAST / 2                     # lift zone: rack end to the lift carriage (1.75)
XB_D = 0.04                                          # lift-zone cross beams: clear of a tote on the level below

FENCE_P = 2.0                                        # zone fence segment (two safety-fence pitches)
MATS = {}
MEASURED = {}
BLUE = (0.035, 0.11, 0.26)                           # AS/RS zone colour (the asrs kit's uprights)
YELLOW = (0.80, 0.42, 0.015)                         # library yellow (the asrs kit's crane)


def build_materials():
    K.NB.default_period = {'y': BAY}
    MATS.clear()
    MATS.update({
        'Upright': M.paint('TA_Upright', BLUE, rough=0.4, wear=0.25),
        'Beam': M.galvanised('TA_Beam'),
        'Galv': M.galvanised('TA_Galv', rough=0.36),
        'Rail': M.dark_steel('TA_Rail', color=(0.30, 0.30, 0.31), rough=0.3, metal=0.95),
        'Body': M.paint('TA_Body', YELLOW, rough=0.38, wear=0.35),
        'Mast': M.paint('TA_Mast', YELLOW, rough=0.40, wear=0.4),
        'Hazard': M.paint('TA_Hazard', YELLOW, rough=0.45, wear=0.8, color_fn=M.hazard_fn(YELLOW, width=0.05)),
        'Frame': M.paint('TA_Frame', (0.28, 0.29, 0.30), rough=0.45, wear=0.3),
        'Motor': M.paint('TA_Motor', (0.45, 0.46, 0.47), rough=0.45, wear=0.2),
        'Dark': M.dark_steel('TA_Dark'),
        'Black': M.plastic('TA_Black', color=(0.02, 0.02, 0.022), rough=0.5),
        'Belt': M.rubber('TA_Belt'),
        'Rubber': M.rubber('TA_Rubber'),
        'Wheel': M.plastic('TA_Wheel', color=(0.30, 0.31, 0.32), rough=0.6),
        'Roller': M.galvanised('TA_Roller', rough=0.3),
        'Grating': grating('TA_Grating', axis='y'),
        'Yellow': M.paint('TA_Rail_Yellow', (0.80, 0.52, 0.01), rough=0.42, wear=0.6),
        'Red': M.plastic('TA_Red', color=(0.55, 0.02, 0.015), rough=0.3),
        'LensG': M.lens('TA_LensG', (0.10, 0.85, 0.30)),
        'LensA': M.lens('TA_LensA', (1.0, 0.45, 0.02)),
        # safety_fence.py's material names (its geometry functions use them)
        'Post': M.paint('TA_Post', BLUE, rough=0.38, wear=0.4),
        'Foot': M.dark_steel('TA_Foot'),
        'Wire': M.paint('TA_Wire', (0.03, 0.03, 0.032), rough=0.5, wear=0.1),
        'Switch': M.plastic('TA_Switch', color=YELLOW, rough=0.35),
    })
    MATS['FenceFrame'] = M.paint('TA_FenceFrame', (0.022, 0.022, 0.024), rough=0.45, wear=0.25)


def mk(name, fn, bevel=0.002):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    finish(ob, bevel, 1, 40, 40)
    return ob


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


def piece(name, kind, nodes, plan, ghosts=(), pivots=None, parents=None, sockets=None):
    """A kit piece with three LODs; plan {part name: (LOD0, LOD1, LOD2)}: 1.0 keep, < 1 decimate, None drop."""
    return KM.Piece(name, kind, nodes, levels=3, lod=plan, ghosts=ghosts, pivots=pivots, parents=parents,
                    sockets=sockets)


def build_lods(pc):
    """simulean_modular.build_lods with a LOD0 entry per part, so a far LOD can use its own proxy part."""
    tiling = pc.kind in ('segment', 'cap')
    for node, parts in pc.nodes.items():
        stem = node or pc.name
        rule = {p.name: pc.lod.get(p.name, (1.0,) * pc.levels) for p in parts}
        meshes = []
        for lvl in range(1, pc.levels):
            keep = []
            for p in parts:
                r = rule[p.name][lvl]
                if r is None:
                    continue
                if tiling and r != 1.0:
                    raise ValueError(f'{pc.name}: tiling pieces cannot be decimated ({p.name})')
                keep.append(K.make_lod(p, r, f'{p.name}_L{lvl}'))
            meshes.append(K.join(keep, f'{stem}_LOD{lvl}') if keep else None)
        lod0 = [p for p in parts if rule[p.name][0] is not None]
        K.remove_objects([p for p in parts if rule[p.name][0] is None])
        levels = [K.join(lod0, f'{stem}_LOD0')] + meshes
        while levels and levels[-1] is None:
            levels.pop()
        assert None not in levels, f'{pc.name}/{stem}: a LOD gap'
        pc.meshes[node] = levels


# =============================================================================
# racking
# =============================================================================

def frame_at(p, y):
    A.upright_frame(p, y, depth=DEPTH, height=RACK_H, up_w=UP_W, up_d=UP_D, plate=(0.0, UP_W / 2 + 0.01))


def brace_at(p, y):
    A.bracing(p, y, depth=DEPTH, height=RACK_H, up_d=UP_D, step=1.2, half=0.012, r=0.011)


def top_ties(p, y0, y1):
    for x0 in (0.0, DEPTH - BEAM_T):
        bx(p, x0, x0 + BEAM_T, y0, y1, RACK_H - 0.10, RACK_H - 0.02, 'Upright')


def frame_low(p, ys):
    for y in ys:
        for x0 in (0.0, DEPTH - UP_D):
            bx(p, x0, x0 + UP_D, y - UP_W / 2, y + UP_W / 2, 0.0, RACK_H, 'Upright')


def level_tops(ob):
    """Level heights read off an unbevelled beam part: the tops of the front beams (aisle face), top ties left out."""
    zs = sorted({round(v.co.z, 4) for v in ob.data.vertices if v.co.x < BEAM_T + 1e-5 and v.co.z < RACK_H - 0.3})
    return zs[1::2]


def support_centres(ob, h):
    """Tote-position centres along the aisle read off the supports' flange tops at level h (four edges a position)."""
    ys = sorted({round(v.co.y, 4) for v in ob.data.vertices if abs(v.co.z - h) < 1e-4})
    return [sum(ys[i:i + 4]) / 4 for i in range(0, len(ys), 4)]


def build_rack_bay():
    y0, y1 = UP_W / 2, BAY - UP_W / 2

    def beams(p):
        for h in LEVELS:
            for x0 in (0.0, DEPTH - BEAM_T):
                bx(p, x0, x0 + BEAM_T, y0, y1, h - BEAM_H, h, 'Beam')
        top_ties(p, y0, y1)

    def edges():
        for h in LEVELS:
            for k in range(POS_N):
                yc = POS_P * (k + 0.5)
                for s in (-1, 1):
                    yield h, yc + s * 0.150, yc + s * 0.185, yc + s * 0.182

    def supports(p):
        """Two angles under each tote's long edges, beam to beam (flange top = the level)."""
        for h, a, b, w in edges():
            prof = [(a, h), (b, h), (b, h - 0.035), (w, h - 0.035), (w, h - 0.003), (a, h - 0.003)]
            p.extrude(prof, 'X', BEAM_T, DEPTH - BEAM_T, 'Galv')

    def supports_low(p):
        for h, a, b, w in edges():
            bx(p, BEAM_T, DEPTH - BEAM_T, min(a, b), max(a, b), h - 0.035, h, 'Galv')

    beams_low = mk('RB_BeamsLow', beams, bevel=0.0)
    sup = mk('RB_Supports', supports, bevel=0.0)
    tops = level_tops(beams_low)
    cs = support_centres(sup, tops[0])
    MEASURED[RB] = {'levels': len(tops), 'level_1': tops[0], 'level_pitch': (tops[-1] - tops[0]) / (len(tops) - 1),
                    'positions': len(cs), 'position_pitch': (cs[-1] - cs[0]) / (len(cs) - 1)}
    parts = [mk('RB_Frame', lambda p: frame_at(p, 0.0)),
             mk('RB_Brace', lambda p: brace_at(p, 0.0), bevel=0.0), mk('RB_Beams', beams), beams_low, sup,
             mk('RB_SupportsLow', supports_low, bevel=0.0), mk('RB_FrameLow', lambda p: frame_low(p, (0.0,)), bevel=0.0)]
    plan = {'RB_Frame': (1.0, 1.0, None), 'RB_Brace': (1.0, 1.0, None), 'RB_Beams': (1.0, None, None),
            'RB_BeamsLow': (None, 1.0, 1.0), 'RB_Supports': (1.0, None, None), 'RB_SupportsLow': (None, 1.0, None),
            'RB_FrameLow': (None, None, 1.0)}
    return piece(RB, 'segment', parts, plan,
                 ghosts=[(RB, (0, BAY, 0)), (RB, (0, -BAY, 0))],
                 sockets={'CellOrigin': (FRONT, POS_P / 2, LEVEL_1)})


def build_rack_end():
    parts = [mk('RE_Frame', lambda p: frame_at(p, 0.0)), mk('RE_Brace', lambda p: brace_at(p, 0.0), bevel=0.0),
             mk('RE_Low', lambda p: frame_low(p, (0.0,)), bevel=0.0)]
    plan = {'RE_Frame': (1.0, 1.0, None), 'RE_Brace': (1.0, None, None), 'RE_Low': (None, None, 1.0)}
    return piece('ToteRack_End', 'cap', parts, plan, ghosts=[(RB, (0, -BAY, 0))])


def sides(p, fn):
    """Build fn(p) (rack-local: x from the aisle edge) for both rack sides of an aisle-centred piece: +X as built,
    -X mirrored (normals made outward again)."""
    import bmesh
    for sgn in (1, -1):
        n0 = len(p.bm.verts)
        fn(p)
        p.bm.verts.ensure_lookup_table()
        M_ = Matrix.Translation((sgn * AISLE / 2, 0, 0)) @ Matrix.Diagonal(V((sgn, 1.0, 1.0, 1.0)))
        p.transform_verts(p.bm.verts[n0:], M_)
    bmesh.ops.recalc_face_normals(p.bm, faces=p.bm.faces)


def build_lift_zone():
    y0, y1 = UP_W / 2, LZ_L - UP_W / 2
    zt = [h - BUF_D for h in LEVELS]                 # buffer underside = cross-beam top
    xb0, xb1 = BUF_CX - BUF_W / 2, BUF_CX + BUF_W / 2  # buffer footprint across (from the aisle edge)
    ri = BUF_W / 2 - 0.05                            # roller half-length (the LevelBuffer's channel inner face)

    def frames(p):
        frame_at(p, 0.0)
        frame_at(p, LZ_L)
        top_ties(p, y0, y1)

    def braces(p):
        brace_at(p, 0.0)                             # the lift end stays an open portal: totes roll through it

    def beams(p, low=False):
        for h, z in zip(LEVELS, zt):
            for ya, yb in ((y0, y0 + 0.06), (y1 - 0.06, y1)):                    # cross beams (XB_D deep)
                bx(p, UP_D, DEPTH - UP_D, ya, yb, z - XB_D, z, 'Beam')
            bx(p, 0.0, BEAM_T, y0, y1, h - BEAM_H, h, 'Beam')                     # front beam, top at L (rails on it)
            bx(p, DEPTH - BEAM_T, DEPTH, y0, y1, z - XB_D, z, 'Beam')             # rear tie
            if low:
                bx(p, BEAM_T, xb0, y0, BUF_L, h - 0.03, h, 'Galv')
                bx(p, xb0, xb1, BUF_L, LZ_L - 0.005, h - BUF_D, h, 'Roller')
                continue
            prof = [(BEAM_T, h), (xb0, h), (xb0, h - 0.03), (xb0 - 0.003, h - 0.03), (xb0 - 0.003, h - 0.003),
                    (BEAM_T, h - 0.003)]
            p.extrude(prof, 'Y', y0, BUF_L, 'Galv')                               # transfer plate, edge turned down
            for yy in (y0 + 0.03, BUF_L - 0.03):                                  # its brackets on the cross beams
                bx(p, xb0 - 0.023, xb0 - 0.003, yy - 0.01, yy + 0.01, z, h - 0.03, 'Galv')

    def bridge(p):
        """The roller section from the buffer's end to the lift (the buffer's channels, roller top at L)."""
        for h in LEVELS:
            for sx, xi, xo in ((-1, xb0 + 0.05, xb0), (1, xb1 - 0.05, xb1)):
                w = xi + sx * 0.006
                prof = [(xi, h), (xo, h), (xo, h - 0.006), (w, h - 0.006), (w, h - BUF_D + 0.006),
                        (xo, h - BUF_D + 0.006), (xo, h - BUF_D), (xi, h - BUF_D)]
                p.extrude(prof, 'Y', BUF_L, LZ_L - 0.005, 'Frame')
            for k in range(2):
                y = BUF_L + (LZ_L - 0.005 - BUF_L) * (k + 0.5) / 2
                p.cylinder((BUF_CX - ri, y, h - 0.024), (BUF_CX + ri, y, h - 0.024), 0.024, 'Roller', n=8)

    def low2(p):
        frame_low(p, (0.0, LZ_L))
        for h in LEVELS:
            bx(p, 0.0, BEAM_T, y0, y1, h - BEAM_H, h, 'Beam')

    def both(name, fn, bevel=0.0):
        return mk(name, lambda p: sides(p, fn), bevel=bevel)
    br = both('LZ_Bridge', bridge)
    xs = [v.co.x for v in br.data.vertices if v.co.x > 0]
    MEASURED['buffer_centre'] = (min(xs) + max(xs)) / 2           # the roller bridge's centre line, +X side
    parts = [both('LZ_Frames', frames, 0.002), both('LZ_Braces', braces), both('LZ_Beams', beams), br,
             both('LZ_BeamsLow', lambda p: beams(p, low=True)), both('LZ_Low', low2)]
    plan = {'LZ_Frames': (1.0, 1.0, None), 'LZ_Braces': (1.0, None, None), 'LZ_Beams': (1.0, None, None),
            'LZ_Bridge': (1.0, None, None), 'LZ_BeamsLow': (None, 1.0, None), 'LZ_Low': (None, None, 1.0)}
    return piece('LiftZone_Bay', 'fixed', parts, plan)


def build_aisle_rails():
    a = AISLE / 2

    def rails(p):
        for h in LEVELS:
            z0, zf, zw = h + FLANGE_TOP - 0.012, h + FLANGE_TOP, h - 0.02
            for s in (-1, 1):
                prof = [(s * RAIL_IN, z0), (s * a, z0), (s * a, zw), (s * (a - 0.006), zw), (s * (a - 0.006), zf),
                        (s * RAIL_IN, zf)]
                p.extrude(prof, 'Y', 0.0, BAY, 'Rail')
            bx(p, -(a - 0.006), -(a - 0.020), 0.0, BAY, h - 0.052, h - 0.034, 'Black')        # busbar
            for y in (0.5, 1.5):                                                                # busbar hangers
                bx(p, -(a - 0.006), -(a - 0.022), y - 0.015, y + 0.015, h - 0.056, h - 0.030, 'Dark')

    def low(p):
        for h in LEVELS:
            for s in (-1, 1):
                bx(p, s * RAIL_IN, s * a, 0.0, BAY, h + FLANGE_TOP - 0.012, h - 0.02, 'Rail')
    parts = [mk('AR_Rails', rails, bevel=0.0), mk('AR_Low', low, bevel=0.0)]
    plan = {'AR_Rails': (1.0, None, None), 'AR_Low': (None, 1.0, 1.0)}
    return piece('Aisle_Rails', 'segment', parts, plan,
                 ghosts=[('Aisle_Rails', (0, BAY, 0)), ('Aisle_Rails', (0, -BAY, 0))])


def build_walkway():
    a = AISLE / 2
    g = a - 0.06                                     # grating half-width (between the stringers)

    def deck(p):
        bx(p, -(a - 0.018), a - 0.018, 0.0, BAY, WALK - 0.03, WALK, 'Grating')
        for k in range(4):                                                              # bearers
            y = 0.25 + 0.5 * k
            bx(p, -g, g, y - 0.015, y + 0.015, WALK - 0.08, WALK - 0.03, 'Galv')
        for s in (-1, 1):
            prof = [(s * g, WALK - 0.13), (s * a, WALK - 0.13), (s * a, WALK - 0.122), (s * (g + 0.006), WALK - 0.122),
                    (s * (g + 0.006), WALK - 0.038), (s * a, WALK - 0.038), (s * a, WALK - 0.03), (s * g, WALK - 0.03)]
            p.extrude(prof, 'Y', 0.0, BAY, 'Galv')                                      # C stringer
            bx(p, s * (a - 0.018), s * (a - 0.010), 0.0, BAY, WALK - 0.03, WALK + 0.12, 'Yellow')   # toe board


    def guard(p):
        for s in (-1, 1):
            bx(p, s * (a - 0.045), s * (a - 0.005), -0.02, 0.02, WALK - 0.03, RAIL_TOP, 'Yellow')   # post
            for z in (WALK + 0.49, RAIL_TOP - 0.02):
                p.cylinder((s * (a - 0.025), 0.0, z), (s * (a - 0.025), BAY, z), 0.02, 'Yellow', n=8)

    def low(p):
        bx(p, -a, a, 0.0, BAY, WALK - 0.13, WALK, 'Grating')
        for s in (-1, 1):
            bx(p, s * (a - 0.045), s * (a - 0.005), 0.0, BAY, RAIL_TOP - 0.04, RAIL_TOP, 'Yellow')
    parts = [mk('TW_Deck', deck, bevel=0.0), mk('TW_Guard', guard), mk('TW_Low', low, bevel=0.0)]
    plan = {'TW_Deck': (1.0, 1.0, None), 'TW_Guard': (1.0, 1.0, None), 'TW_Low': (None, None, 1.0)}
    return piece('Top_Walkway', 'segment', parts, plan,
                 ghosts=[('Top_Walkway', (0, BAY, 0)), ('Top_Walkway', (0, -BAY, 0))])


def build_walkway_end():
    """The walkway's end at the aisle mouth: a landing on two posts, its end rail with a self-closing gate and a caged
    ladder down to the floor, all within +-0.45 (the lifts stand at +-0.65 .. 1.55)."""
    a = AISLE / 2
    g = a - 0.06
    ly = WE_LANDING                                  # landing length = the ladder's plane
    cy = ly + 0.02                                   # rung line
    cr = 0.35                                        # cage half-width; it reaches 2 cr behind the rungs

    def deck(p):
        bx(p, -(a - 0.018), a - 0.018, 0.0, ly, WALK - 0.03, WALK, 'Grating')
        for s in (-1, 1):
            prof = [(s * g, WALK - 0.13), (s * a, WALK - 0.13), (s * a, WALK - 0.122), (s * (g + 0.006), WALK - 0.122),
                    (s * (g + 0.006), WALK - 0.038), (s * a, WALK - 0.038), (s * a, WALK - 0.03), (s * g, WALK - 0.03)]
            p.extrude(prof, 'Y', 0.0, ly, 'Galv')                                       # stringers
            bx(p, s * (a - 0.018), s * (a - 0.010), 0.0, ly, WALK - 0.03, WALK + 0.12, 'Yellow')   # toe boards
            bx(p, s * (a - 0.06), s * (a - 0.01), ly - 0.05, ly, 0.0, WALK - 0.13, 'Upright')    # landing posts
            bx(p, s * (a - 0.08), s * a, ly - 0.07, ly + 0.02, 0.0, 0.01, 'Galv')                 # base plates
        bx(p, -g, g, ly - 0.05, ly, WALK - 0.13, WALK - 0.03, 'Galv')                         # end bearer

    def guard(p):
        for s in (-1, 1):
            x = s * (a - 0.025)
            bx(p, s * (a - 0.045), s * (a - 0.005), ly - 0.04, ly, WALK - 0.03, RAIL_TOP, 'Yellow')   # corner posts
            for z in (WALK + 0.49, RAIL_TOP - 0.02):
                p.cylinder((x, 0.0, z), (x, ly - 0.02, z), 0.02, 'Yellow', n=8)                    # side rails
                p.cylinder((x, ly - 0.02, z), (s * 0.27, ly - 0.02, z), 0.02, 'Yellow', n=8)       # end rail
            bx(p, s * 0.27, s * 0.29, ly - 0.04, ly, WALK - 0.03, RAIL_TOP, 'Yellow')            # gate posts
        for z in (WALK + 0.49, RAIL_TOP - 0.04):                                                    # self-closing gate
            p.cylinder((-0.26, ly - 0.10, z), (0.26, ly - 0.10, z), 0.016, 'Yellow', n=8)
        for x in (-0.26, 0.26):
            p.cylinder((x, ly - 0.10, WALK + 0.45), (x, ly - 0.10, RAIL_TOP - 0.02), 0.016, 'Yellow', n=8)

    def ladder(p):
        for x in (-0.22, 0.22):
            bx(p, x - 0.03, x + 0.03, cy - 0.01, cy + 0.01, 0.0, RAIL_TOP, 'Yellow')              # stiles
        z = 0.28
        while z < WALK - 0.05:
            p.cylinder((-0.19, cy, z), (0.19, cy, z), 0.0125, 'Galv', n=6)                        # rungs
            z += 0.28
        hoop = [V((-cr, cy, 0)), V((-cr, cy + cr, 0)), V((-cr * 0.7, cy + 2 * cr - 0.03, 0)), V((0, cy + 2 * cr, 0)),
                V((cr * 0.7, cy + 2 * cr - 0.03, 0)), V((cr, cy + cr, 0)), V((cr, cy, 0))]
        z = 2.5
        while z < RAIL_TOP:
            p.sweep([q + V((0, 0, z)) for q in hoop], [(-0.004, -0.025), (0.004, -0.025), (0.004, 0.025), (-0.004, 0.025)],
                    'Yellow', side=(0, 0, 1))                                                      # hoops
            z += 0.75
        for q in hoop[1:-1]:
            bx(p, q.x - 0.012, q.x + 0.012, q.y - 0.004, q.y + 0.004, 2.5, RAIL_TOP - 0.05, 'Yellow')  # cage bars

    def low(p):
        bx(p, -a, a, 0.0, ly, WALK - 0.13, WALK, 'Grating')
        bx(p, -0.25, 0.25, cy - 0.01, cy + 0.01, 0.0, RAIL_TOP, 'Yellow')
        bx(p, -cr, cr, cy, cy + 2 * cr, 2.5, RAIL_TOP, 'Yellow')
        for s in (-1, 1):
            bx(p, s * (a - 0.06), s * (a - 0.01), ly - 0.05, ly, 0.0, WALK - 0.13, 'Upright')
    parts = [mk('WE_Deck', deck, bevel=0.0), mk('WE_Guard', guard), mk('WE_Ladder', ladder, bevel=0.0),
             mk('WE_Low', low, bevel=0.0)]
    plan = {'WE_Deck': (1.0, 1.0, None), 'WE_Guard': (1.0, 0.5, None), 'WE_Ladder': (1.0, 0.3, None),
            'WE_Low': (None, None, 1.0)}
    return piece('Top_Walkway_End', 'fixed', parts, plan, ghosts=[('Top_Walkway', (0, -BAY, 0))])


# =============================================================================
# lift-zone fence (safety_fence.py geometry, AS/RS colour)
# =============================================================================

def _fence_build(name, fn, bevel=0.002):
    p = Part(name)
    fn(p)
    mats = dict(MATS)
    mats['Frame'] = MATS['FenceFrame']
    ob = p.build(mats)
    finish(ob, bevel, 1, 40, 40)
    return ob


def build_fence_panel():
    half = SF.PERIOD

    def body(p):
        for y in (0.0, half):
            SF.post(p, y)
            SF.panel(p, y + SF.POST / 2 + SF.GAP, y + half - SF.POST / 2 - SF.GAP)
            SF.clamps(p, y, 1)
            SF.clamps(p, y + half, -1)

    def wire(p):
        for y in (0.0, half):
            SF.mesh(p, y + SF.POST / 2 + SF.GAP, y + half - SF.POST / 2 - SF.GAP)
    def low(p):
        for y in (0.0, half):
            bx(p, -SF.POST / 2, SF.POST / 2, y - SF.POST / 2, y + SF.POST / 2, 0.0, SF.POST_H, 'Post')
            bx(p, -0.01, 0.01, y + SF.POST / 2, y + half - SF.POST / 2, SF.PANEL_Z0, SF.PANEL_Z1, 'Wire')
    parts = [_fence_build('ZF_Body', body), _fence_build('ZF_Mesh', wire, bevel=0.0),
             _fence_build('ZF_Low', low, bevel=0.0)]
    plan = {'ZF_Body': (1.0, 1.0, None), 'ZF_Mesh': (1.0, None, None), 'ZF_Low': (None, None, 1.0)}
    return piece('ZoneFence_Panel', 'segment', parts, plan,
                 ghosts=[('ZoneFence_Panel', (0, FENCE_P, 0)), ('ZoneFence_Panel', (0, -FENCE_P, 0))])


def build_fence_end():
    parts = [_fence_build('ZE_Post', lambda p: SF.post(p, 0.0))]
    return piece('ZoneFence_End', 'cap', parts, {'ZE_Post': (1.0, 1.0, 1.0)},
                 ghosts=[('ZoneFence_Panel', (0, -FENCE_P, 0))])


def build_fence_door():
    per, hinge_y = SF.PERIOD, SF.POST / 2 + SF.GAP
    y1 = per - SF.POST / 2 - SF.GAP

    def frame(p):
        SF.post(p, 0.0)
        for z in (0.35, 1.95):                                                          # hinges
            p.cylinder((0.0, hinge_y - 0.004, z - 0.04), (0.0, hinge_y - 0.004, z + 0.04), 0.012, 'Dark', n=10)
        p.box((0.045, per - SF.POST / 2 - 0.02, 1.10), (0.05, 0.04, 0.12), 'Switch')     # interlock on the next post
        p.box((0.071, per - SF.POST / 2 - 0.02, 1.13), (0.004, 0.02, 0.02), 'Red')

    def leaf(p):
        SF.panel(p, hinge_y, y1, frame='Post')
        p.box((0.04, y1 - 0.05, 1.05), (0.03, 0.02, 0.18), 'Dark')                       # handle
        p.box((0.035, y1 - 0.02, 1.10), (0.02, 0.03, 0.06), 'Switch')                    # actuator

    def post_low(p):
        bx(p, -SF.POST / 2, SF.POST / 2, -SF.POST / 2, SF.POST / 2, 0.0, SF.POST_H, 'Post')

    def leaf_low(p):
        bx(p, -0.01, 0.01, hinge_y, y1, SF.PANEL_Z0, SF.PANEL_Z1, 'Wire')
    parts = {None: [_fence_build('ZD_Frame', frame), _fence_build('ZD_FrameLow', post_low, bevel=0.0)],
             'Door': [_fence_build('ZD_Leaf', leaf), _fence_build('ZD_Mesh', lambda p: SF.mesh(p, hinge_y, y1), bevel=0.0),
                      _fence_build('ZD_LeafLow', leaf_low, bevel=0.0)]}
    plan = {'ZD_Frame': (1.0, 1.0, None), 'ZD_FrameLow': (None, None, 1.0), 'ZD_Leaf': (1.0, 1.0, None),
            'ZD_Mesh': (1.0, None, None), 'ZD_LeafLow': (None, None, 1.0)}
    return piece('ZoneFence_Door', 'fixed', parts, plan, pivots={'Door': (0.0, hinge_y, 0.0)},
                 ghosts=[('ZoneFence_Panel', (0, per, 0)), ('ZoneFence_Panel', (0, -FENCE_P, 0))])


# =============================================================================
# shuttle
# =============================================================================

def build_shuttle():
    hx = SH_W / 2 - 0.035                            # end blocks / chassis half-width (wheels outside)
    eb0, eb1 = SH_L / 2 - 0.10, SH_L / 2 - 0.01      # end block, then the bumper to SH_L / 2
    wy = (eb0 + eb1) / 2                             # wheel axle line
    wz = FLANGE_TOP + WHEEL_R

    def body(p):
        for s in (-1, 1):
            prof = K.rrect(eb1 - eb0, BELOW + SH_TOP - 0.02, 0.025, 3, cx=s * wy, cy=(SH_TOP - 0.02 - BELOW) / 2)
            p.extrude(prof, 'X', -hx, hx, 'Body')                                       # end block
            bx(p, -0.30, 0.30, s * eb1, s * SH_L / 2, -BELOW + 0.03, 0.03, 'Rubber')    # bumper
            for sx in (-1, 1):
                p.box((sx * 0.32, s * (eb1 + 0.002), 0.045), (0.05, 0.006, 0.02), 'LensG' if sx > 0 else 'LensA')
                xf, x0, x1 = sx * (hx + 0.002), sx * (hx + 0.009), sx * (SH_W / 2)
                p.cylinder((x0, s * wy, wz), (x1, s * wy, wz), WHEEL_R, 'Wheel', n=16)  # tread on the rail
                p.cylinder((xf, s * wy, wz), (x0, s * wy, wz), WHEEL_R + 0.010, 'Wheel', n=16)  # flange inboard
                p.cylinder((sx * hx, s * wy, wz), (xf, s * wy, wz), 0.012, 'Dark', n=8)  # axle stub
            bx(p, -STAGE[0], STAGE[0], s * STAGE_Y[0][0], s * STAGE_Y[0][1], -0.005, 0.07, 'Galv')   # arm housing
        bx(p, -hx, hx, -eb0, eb0, -0.014, -0.004, 'Dark')                               # deck plate
        for y in (-0.10, 0.10):
            bx(p, -hx, hx, y - 0.02, y + 0.02, -0.004, 0.0, 'Galv')                    # slide strips (deck top)
        for sx in (-1, 1):
            bx(p, sx * (hx - 0.02), sx * hx, -eb0, eb0, -0.10, -0.014, 'Body')         # side members
        bx(p, -0.20, 0.20, -0.12, 0.12, -BELOW, -0.014, 'Dark')                         # drive unit
        for sx in (-1, 1):
            p.cylinder((sx * 0.12, 0.12, -0.06), (sx * 0.12, 0.20, -0.06), 0.04, 'Motor', n=12)  # drive motors
        bx(p, 0.22, 0.36, -0.18, 0.18, -0.11, -0.014, 'Motor')                          # energy store
        bx(p, -(SH_W / 2), -(hx - 0.01), -0.03, 0.03, -0.052, -0.032, 'Black')          # collector shoe

    def stage(i):
        def f(p):
            y0, y1 = STAGE_Y[i]
            z0, z1 = (0.005, 0.065) if i == 1 else (0.010, 0.060)
            for s in (-1, 1):
                bx(p, -STAGE[i], STAGE[i], s * y0, s * y1, z0, z1, 'Galv' if i == 1 else 'Rail')
                if i == 2:
                    for xf in FINGER_X:                                                  # finger actuators
                        bx(p, xf - 0.024, xf + 0.024, s * (y0 + 0.002), s * y1, z1 - 0.012, z1, 'Dark')
        return f

    def finger(xf, s):
        """A paddle standing up from the hinge (folded out); folded in it lies across the deck, FINGER_IN into
        the tote's envelope."""
        def f(p):
            y0 = STAGE_Y[2][0]
            bx(p, xf - 0.015, xf + 0.015, s * y0, s * (y0 + 0.008), FINGER_Z, SH_TOP, 'Body')     # paddle
            p.cylinder((xf - 0.019, s * (y0 + 0.004), FINGER_Z), (xf + 0.019, s * (y0 + 0.004), FINGER_Z), 0.005,
                       'Dark', n=6)                                                             # hinge pin
        return f

    def low(p):
        for s in (-1, 1):
            bx(p, -hx, hx, s * eb0, s * SH_L / 2, -BELOW, SH_TOP - 0.02, 'Body')
        bx(p, -hx, hx, -eb0, eb0, -0.10, 0.0, 'Dark')
    nodes = {None: [mk('SH_Body', body), mk('SH_Low', low, bevel=0.0)],
             'Arms': [mk('SH_ArmMid', stage(1), bevel=0.001)],
             'ArmTip': [mk('SH_ArmTip', stage(2), bevel=0.001)]}
    plan = {'SH_Body': (1.0, 0.3, None), 'SH_Low': (None, None, 1.0), 'SH_ArmMid': (1.0, 1.0, None),
            'SH_ArmTip': (1.0, 1.0, None)}
    pivots, parents = {'Arms': (0, 0, 0), 'ArmTip': (0, 0, 0)}, {'ArmTip': 'Arms'}
    for n, (xf, s) in enumerate([(xf, s) for s in (-1, 1) for xf in FINGER_X], 1):
        nodes[f'Finger_{n}'] = [mk(f'SH_Finger_{n}', finger(xf, s), bevel=0.0)]
        plan[f'SH_Finger_{n}'] = (1.0, None, None)
        pivots[f'Finger_{n}'] = (xf, s * STAGE_Y[2][0], FINGER_Z)
        parents[f'Finger_{n}'] = 'ArmTip'
    return piece('ToteShuttle', 'fixed', nodes, plan, pivots=pivots, parents=parents,
                 sockets={'LoadSocket': (0.0, 0.0, 0.0)})


# =============================================================================
# lift
# =============================================================================

def build_lift():
    hy = MAST / 2
    mi = hy - 0.09                                   # mast inner face
    hx = 0.09                                        # mast half-depth along the flow
    head = LIFT_H - 0.20
    cw = TOTE_L / 2 + 0.01                           # carriage roller half-length (across the flow)

    def mast(p):
        for s in (-1, 1):
            bx(p, -hx, hx, s * mi, s * hy, 0.012, 0.60, 'Hazard')
            bx(p, -hx, hx, s * mi, s * hy, 0.59, head + 0.05, 'Mast')                        # into the head beam
            bx(p, -0.20, 0.20, s * (mi - 0.03), s * hy, 0.0, 0.012, 'Galv')               # foot plate
            for x in (-0.16, 0.16):
                p.cylinder((x, s * (mi + 0.03), 0.012), (x, s * (mi + 0.03), 0.04), 0.012, 'Dark', n=6)
            bx(p, -0.03, 0.03, s * (mi - 0.005), s * mi, 0.15, head - 0.05, 'Belt')         # belt
            for x in (-0.07, 0.07):
                bx(p, x - 0.01, x + 0.01, s * (mi - 0.008), s * mi, 0.15, head - 0.05, 'Galv')  # guide rails
            for z in (0.15, head - 0.17):
                bx(p, -0.06, 0.06, s * (mi - 0.03), s * mi, z, z + 0.12, 'Dark')            # pulley housings
        bx(p, -0.06, 0.06, -mi, mi, 0.0, 0.12, 'Mast')                                       # floor tie
        bx(p, -hx, hx, -hy, hy, head, head + 0.10, 'Mast')                                   # head beam
        p.cylinder((0.0, -0.16, head + 0.15), (0.0, 0.16, head + 0.15), 0.05, 'Motor', n=16)    # drive motor
        bx(p, -0.08, 0.08, 0.16, 0.30, head + 0.10, LIFT_H, 'Motor')                         # gearbox
        p.cylinder((0.0, -0.18, head + 0.15), (0.0, -0.16, head + 0.15), 0.04, 'Dark', n=12)
        bx(p, hx, hx + 0.06, mi + 0.01, hy - 0.01, 1.00, 1.35, 'Motor')                       # local control box
        p.cylinder((hx + 0.06, mi + 0.045, 1.28), (hx + 0.08, mi + 0.045, 1.28), 0.02, 'Red', n=10)   # E-stop

    def carriage(p):
        z = IO
        n = int(round(MAST / 0.075))
        for k in range(n):
            x = -MAST / 2 + 0.075 * (k + 0.5)
            p.cylinder((x, -cw, z - 0.024), (x, cw, z - 0.024), 0.024, 'Roller', n=8)
        for s in (-1, 1):
            prof = [(s * cw, z - 0.005), (s * (cw + 0.03), z - 0.005), (s * (cw + 0.03), z - 0.10),
                    (s * cw, z - 0.10), (s * cw, z - 0.094), (s * (cw + 0.024), z - 0.094),
                    (s * (cw + 0.024), z - 0.011), (s * cw, z - 0.011)]
            p.extrude(prof, 'X', -MAST / 2, MAST / 2, 'Frame')                              # side channel
            bx(p, -MAST / 2 + 0.01, MAST / 2 - 0.01, s * (cw + 0.005), s * (cw + 0.012), z + 0.02, z + 0.07, 'Galv')  # tote guide
            for x in (-0.35, 0.35):
                bx(p, x - 0.015, x + 0.015, s * (cw + 0.005), s * (cw + 0.03), z - 0.005, z + 0.07, 'Galv')
            bx(p, -0.14, 0.14, s * (cw + 0.03), s * (mi - 0.012), z - 0.32, z + 0.10, 'Mast')  # guide plate
            for zz in (z - 0.28, z + 0.06):
                for x in (-0.07, 0.07):
                    p.cylinder((x, s * (mi - 0.012), zz), (x, s * (mi - 0.009), zz), 0.025, 'Dark', n=10)
            bx(p, -0.03, 0.03, s * (mi - 0.02), s * (mi - 0.012), z - 0.06, z + 0.06, 'Dark')   # belt clamp
            for x in (-MAST / 2 + 0.03, MAST / 2 - 0.03):
                bx(p, x - 0.012, x + 0.012, s * (cw + 0.012), s * (cw + 0.03), z + 0.02, z + 0.05, 'Black')  # photo eye
                p.box((x, s * (cw + 0.011), z + 0.035), (0.012, 0.002, 0.012), 'LensA')
        for x in (-0.40, 0.0, 0.40):
            bx(p, x - 0.025, x + 0.025, -(cw + 0.03), cw + 0.03, z - 0.16, z - 0.10, 'Frame')  # cross beams
        bx(p, -0.15, 0.15, -0.10, 0.10, z - 0.15, z - 0.06, 'Dark')                           # roller drive

    def mast_low(p):
        for s in (-1, 1):
            bx(p, -hx, hx, s * mi, s * hy, 0.0, head, 'Mast')
        bx(p, -hx, hx, -hy, hy, head, LIFT_H, 'Mast')

    def car_low(p):
        bx(p, -MAST / 2, MAST / 2, -(cw + 0.03), cw + 0.03, IO - 0.10, IO, 'Roller')
        for s in (-1, 1):
            bx(p, -0.14, 0.14, s * (cw + 0.03), s * (mi - 0.012), IO - 0.32, IO + 0.10, 'Mast')
    nodes = {None: [mk('LF_Mast', mast), mk('LF_MastLow', mast_low, bevel=0.0)],
             'Carriage': [mk('LF_Carriage', carriage, bevel=0.0015), mk('LF_CarLow', car_low, bevel=0.0)]}
    plan = {'LF_Mast': (1.0, 0.5, None), 'LF_MastLow': (None, None, 1.0), 'LF_Carriage': (1.0, 0.35, None),
            'LF_CarLow': (None, None, 1.0)}
    return piece('ToteLift', 'fixed', nodes, plan, pivots={'Carriage': (0.0, 0.0, IO)},
                 parents={'Place_1': 'Carriage', 'Place_2': 'Carriage'},
                 sockets={'Place_1': (-PLACE_P / 2, 0.0, IO), 'Place_2': (PLACE_P / 2, 0.0, IO)})


# =============================================================================
# level buffer
# =============================================================================

def build_buffer():
    hw = BUF_W / 2
    ri = hw - 0.05                                   # roller half-length = channel inner face
    pitch = 0.08
    n = int(round(BUF_L / pitch))

    def frame(p):
        for s in (-1, 1):
            prof = [(s * ri, 0.0), (s * hw, 0.0), (s * hw, -0.006), (s * (ri + 0.006), -0.006),
                    (s * (ri + 0.006), -BUF_D + 0.006), (s * hw, -BUF_D + 0.006), (s * hw, -BUF_D), (s * ri, -BUF_D)]
            p.extrude(prof, 'X', BUF_X0, BUF_X1, 'Frame')                              # C channel
        for x in (BUF_X0 + 0.10, (BUF_X0 + BUF_X1) / 2, BUF_X1 - 0.10):
            bx(p, x - 0.02, x + 0.02, -ri, ri, -BUF_D, -BUF_D + 0.03, 'Frame')            # cross ties
        for xp in (-BUF_P, 0.0):
            x = xp + TOTE_W / 2 + 0.03                                                   # just ahead of the place
            bx(p, x - 0.012, x + 0.012, ri + 0.006, ri + 0.03, -0.05, -0.02, 'Black')     # photo eye
            bx(p, x - 0.012, x + 0.012, -(ri + 0.03), -(ri + 0.006), -0.05, -0.02, 'LensA')   # reflector
            bx(p, xp - 0.06, xp + 0.06, -(ri + 0.006), -(ri + 0.03), -0.10, -0.06, 'Dark')    # roller drive card

    def rollers(p):
        for k in range(n):
            x = BUF_X0 + pitch * (k + 0.5)
            p.cylinder((x, -ri, -0.024), (x, ri, -0.024), 0.024, 'Roller', n=8)

    def rollers_mid(p):
        for k in range(0, n, 2):
            x = BUF_X0 + pitch * (k + 0.5)
            bx(p, x - 0.024, x + 0.024, -ri, ri, -0.048, 0.0, 'Roller')

    def low(p):
        bx(p, BUF_X0, BUF_X1, -ri, ri, -0.04, 0.0, 'Roller')
        for s in (-1, 1):
            bx(p, BUF_X0, BUF_X1, s * ri, s * hw, -BUF_D, 0.0, 'Frame')
    parts = [mk('LB_Frame', frame, bevel=0.0), mk('LB_Rollers', rollers, bevel=0.0),
             mk('LB_RollersMid', rollers_mid, bevel=0.0), mk('LB_Low', low, bevel=0.0)]
    plan = {'LB_Frame': (1.0, 1.0, None), 'LB_Rollers': (1.0, None, None), 'LB_RollersMid': (None, 1.0, None),
            'LB_Low': (None, None, 1.0)}
    return piece('LevelBuffer', 'fixed', parts, plan,
                 sockets={'Place_1': (-BUF_P, 0.0, 0.0), 'Place_2': (0.0, 0.0, 0.0)})


def build_kit():
    build_materials()
    return [build_rack_bay(), build_rack_end(), build_lift_zone(), build_aisle_rails(), build_walkway(),
            build_walkway_end(), build_fence_panel(), build_fence_end(), build_fence_door(), build_shuttle(), build_lift(), build_buffer()]


# =============================================================================
# --look
# =============================================================================

def levels_of(pc):
    n = max(len(m) for m in pc.meshes.values())
    return [[m[i] for m in pc.meshes.values() if len(m) > i] for i in range(n)]


def node_bounds(pc, node, level=0):
    return L.bounds([pc.meshes[node][level]])


def half_x(pc, node):
    lo, hi = node_bounds(pc, node)
    return float(hi[0] - lo[0]) / 2


def measure(pc, lv):
    lo, hi = L.bounds(lv[0])
    n = pc.name
    places = sum(1 for k in (pc.sockets or {}) if k.startswith('Place_'))
    if n == RB:
        cell = pc.sockets['CellOrigin']
        m = MEASURED[RB]
        return {'positions': m['positions'], 'position_pitch': m['position_pitch'], 'levels': m['levels'],
                'level_pitch': m['level_pitch'], 'level_1': m['level_1'], 'depth': float(hi[0] - lo[0]),
                'depth_pitch': REAR - FRONT, 'aisle': MEASURED['aisle'],
                'front_centre_from_aisle_centre': cell[0] + MEASURED['aisle'] / 2,
                'rear_centre_from_aisle_centre': cell[0] + DEPTH_P + MEASURED['aisle'] / 2,
                'module': 2 * float(hi[0] - lo[0]) + MEASURED['aisle']}
    if n == 'ToteShuttle':
        below = float(-lo[2])
        mid, tip = half_x(pc, 'Arms'), half_x(pc, 'ArmTip')
        reach = min(2 * (STAGE[0] + mid - MIN_OVERLAP), 2 * (mid + tip - MIN_OVERLAP))   # each stage keeps its overlap
        return {'below_deck': below, 'clearance_below': MEASURED[RB]['level_pitch'] - TOTE_H - below,
                'arm_reach': reach, 'travel_front': MEASURED['cell_x'] + MEASURED['aisle'] / 2,
                'travel_buffer': MEASURED['buffer_centre']}
    if n == 'ToteLift':
        mast = [o for o in lv[0] if o.name.startswith('ToteLift')]
        mlo, mhi = L.bounds(mast)
        p1, p2 = pc.sockets['Place_1'], pc.sockets['Place_2']
        return {'mast': float(mhi[1] - mlo[1]), 'places': places, 'place_pitch': p2[0] - p1[0], 'io_height': p1[2]}
    if n == 'LevelBuffer':
        p1, p2 = pc.sockets['Place_1'], pc.sockets['Place_2']
        return {'length': float(hi[0] - lo[0]), 'places': places, 'place_pitch': p2[0] - p1[0]}
    if n == 'LiftZone_Bay':
        return {'length': float(hi[1] + lo[1]),        # frame centre to frame centre (the two frames alike)
                'buffer_centre_from_aisle_centre': MEASURED['buffer_centre']}
    if n == 'Top_Walkway':
        return {'deck_top': WALK, 'rail_top': float(hi[2])}
    if n == 'Top_Walkway_End':
        return {'rail_top': float(hi[2]), 'half_width': float(max(-lo[0], hi[0])), 'length': float(hi[1] - lo[1])}
    if n == 'ZoneFence_Panel':
        return {'period': FENCE_P}
    if n == 'Aisle_Rails':
        return {'aisle': float(hi[0] - lo[0]), 'flange_below_level': -FLANGE_TOP}
    return {}


def info(pc, lv):
    """Clearances the hand-overs rely on, printed with the check."""
    if pc.name == 'ToteShuttle':
        s = REACH
        mid0, mid1 = s / 2 - STAGE[1], s / 2 + STAGE[1]
        tip0, tip1 = s - STAGE[2], s + STAGE[2]
        gap = POS_P / 2 - UP_W / 2 - STAGE_Y[1][1]
        return [f'at full reach {s:.2f}: base / Arms overlap {STAGE[0] - mid0:.3f}, Arms / ArmTip overlap '
                f'{mid1 - tip0:.3f}; tip end {tip1:.3f} from the aisle centre (rack back {AISLE / 2 + DEPTH:.3f})',
                f'arm stages to an upright face: {gap * 1000:.1f} mm; ArmTip to a tote side (rim): '
                f'{(STAGE_Y[2][0] - TOTE_ENV_W / 2) * 1000:.1f} mm; fingers at the tote ends +-{TOTE_L / 2 + 0.03:.2f}',
                f'clearance under the body to a tote on the level below: {LEVEL_P - TOTE_H - BELOW:.3f} m '
                f'(level pitch {LEVEL_P}, tote {TOTE_H}, body {BELOW})']
    if pc.name == 'ToteLift':
        clo, chi = node_bounds(pc, 'Carriage')
        lo_stop, hi_stop = IO - float(clo[2]), (LIFT_H - 0.20) - (float(chi[2]) - IO)
        return [f'carriage stops the geometry allows: {lo_stop:.2f} (lowest part on the floor) .. {hi_stop:.2f} '
                f'(top under the head beam); the levels need {LEVELS[0]:.2f} .. {LEVELS[-1]:.2f}: '
                f'{"ok" if lo_stop <= LEVELS[0] and hi_stop >= LEVELS[-1] else "MISS"}']
    if pc.name == 'LiftZone_Bay':
        return [f'roller bridge from the buffer end {BUF_L:.2f} to the carriage edge {LZ_L:.2f} (gap 0.005); '
                f'cross beams {XB_D:.2f} deep, underside {BUF_D + XB_D:.2f} under a level, over a tote '
                f'({LEVEL_P - TOTE_H:.2f} under the level above); transfer plate from the aisle edge to '
                f'{AISLE / 2 + BUF_CX - BUF_W / 2:.2f} from the aisle centre']
    if pc.name == 'Top_Walkway_End':
        return [f'ladder and cage within +-0.45 (lift masts from +-0.65); ends {LZ_L + float(L.bounds(lv[0])[1][1]):.2f} '
                f'beyond the rack end (fence at {LIFT_FROM_RACK + 1.0:.2f})']
    if pc.name == 'Top_Walkway':
        return [f'grating underside {WALK - 0.08:.2f} m over a loaded level-12 shuttle (tote top {LEVELS[-1] + TOTE_H:.2f})']
    return []


def tote_mesh():
    """A plain tote for the preview only (the scene draws the reused SmallLoadCarrier): long side along X."""
    l, w, h, t = TOTE_L, TOTE_W, TOTE_H, 0.012
    p = Part('PV_Tote')
    bx(p, -l / 2 + 0.008, l / 2 - 0.008, -w / 2 + 0.008, w / 2 - 0.008, 0.0, 0.014, 'Tote')
    for s in (-1, 1):
        bx(p, s * (l / 2 - t), s * l / 2, -w / 2, w / 2, 0.008, h, 'Tote')
        bx(p, -l / 2, l / 2, s * (w / 2 - t), s * w / 2, 0.008, h, 'Tote')
        bx(p, -0.06, 0.06, s * (w / 2 + 0.001), s * (w / 2 + 0.003), h - 0.10, h - 0.04, 'Label')
    mat = M.plastic('PV_ToteGrey', color=WLU.GREY, rough=0.5)
    lab = M.plastic('PV_Label', color=(0.75, 0.75, 0.72), rough=0.6)
    ob = p.build({'Tote': mat, 'Label': lab})
    finish(ob, 0.003, 1, 40, check=False)
    ob.hide_render = True
    return ob


def look(args, pieces):
    for pc in pieces:
        build_lods(pc)
    bpy.context.view_layer.update()
    ok = True
    by = {pc.name: pc for pc in pieces}
    rlo, rhi = L.bounds(levels_of(by['Aisle_Rails'])[0])
    MEASURED['aisle'] = float(rhi[0] - rlo[0])                    # rack face to rack face (the rails' outer faces)
    MEASURED['cell_x'] = by[RB].sockets['CellOrigin'][0]
    for pc in pieces:
        lv = levels_of(pc)
        if pc.name in (RB, SH, LF, LB):
            sp = L.load_spec(pc.name)
        elif pc.name in KIT_SPEC['pieces']:
            sp = dict(KIT_SPEC['pieces'][pc.name], turn=KIT_SPEC['turn'])
        else:
            sp = None
        ok &= L.check(pc.name, {pc.name: lv}, pc.sockets, measure(pc, lv), spec=sp, turn=KIT_SPEC['turn'],
                      info=info(pc, lv))
    if args.no_render:
        return ok

    coll = K.collection('TotePreview')
    tote = tote_mesh()

    def place(name, Mx, level=0, pose=None):
        out = []
        for node, meshes in by[name].meshes.items():
            if len(meshes) <= level:
                continue
            c = meshes[level].copy()
            coll.objects.link(c)
            W = meshes[level].matrix_world.copy()
            if pose and node in pose:
                W = pose[node] @ W
            c.matrix_world = Mx @ W
            c.hide_render = False
            out.append(c)
        return out

    def put_tote(Mx):
        c = tote.copy()
        coll.objects.link(c)
        c.matrix_world = Mx
        c.hide_render = False
        return c

    T, Rz = Matrix.Translation, (lambda a: Matrix.Rotation(a, 4, 'Z'))
    S_lz = Matrix.Diagonal(V((1.0, LZ_L / BAY, 1.0, 1.0)))
    sh = by['ToteShuttle']
    fingers = [k for k in sh.meshes if k and k.startswith('Finger_')]

    def arm_pose(sx, fold=False):
        """Arms out to a tote-centre travel sx; fingers ride on ArmTip, folded in (about their hinge) or out."""
        pose = {'Arms': T((sx / 2, 0, 0)), 'ArmTip': T((sx, 0, 0))}
        for k in fingers:
            pv = V(sh.pivots[k])
            a = (-pi / 2 if pv.y < 0 else pi / 2) if fold else 0.0
            pose[k] = T((sx, 0, 0)) @ T(pv) @ Matrix.Rotation(a, 4, 'X') @ T(-pv)
        return pose
    y_lift = BAY + LIFT_FROM_RACK
    y_fence = y_lift + 1.0
    s_arm = REAR + AISLE / 2
    shA = (5, POS_P * 2.5)                            # level index, y of the shuttle reaching the east rear cell
    shB = (9, POS_P * 1.5)                            # level index, y of the shuttle carrying a tote

    def assembly(level, totes=True):
        objs = []
        east, west = T((AISLE / 2, 0, 0)), T((-AISLE / 2, BAY, 0)) @ Rz(pi)
        objs += place(RB, east, level) + place(RB, west, level)
        objs += place('LiftZone_Bay', T((0, BAY, 0)), level)
        for nm in ('Aisle_Rails', 'Top_Walkway'):
            objs += place(nm, T((0, 0, 0)), level) + place(nm, T((0, BAY, 0)) @ S_lz, level)
        objs += place('Top_Walkway_End', T((0, BAY + LZ_L, 0)), level)
        objs += place('ToteShuttle', T((0, shA[1], LEVELS[shA[0]])), level, arm_pose(s_arm))
        objs += place('ToteShuttle', T((0, shB[1], LEVELS[shB[0]])), level)
        for i, h in enumerate(LEVELS):
            objs += place('LevelBuffer', T((-LIFT_DX, BAY + BUF_X1, h)) @ Rz(-pi / 2), level)       # in: world -Y
            objs += place('LevelBuffer', T((LIFT_DX, BAY - BUF_X0, h)) @ Rz(pi / 2), level)         # out: world +Y
        car_in = LEVELS[3]
        objs += place('ToteLift', T((-LIFT_DX, y_lift, 0)) @ Rz(-pi / 2), level, {'Carriage': T((0, 0, car_in - IO))})
        objs += place('ToteLift', T((LIFT_DX, y_lift, 0)) @ Rz(pi / 2), level)
        fr = Rz(-pi / 2)                                                                            # fence along +X
        objs += place('ZoneFence_Panel', T((-2.5, y_fence, 0)) @ fr, level)
        objs += place('ZoneFence_Door', T((-0.5, y_fence, 0)) @ fr, level)
        objs += place('ZoneFence_Panel', T((0.5, y_fence, 0)) @ fr, level)
        objs += place('ZoneFence_End', T((2.5, y_fence, 0)) @ fr, level)
        if not totes:
            return objs
        for side in (-1, 1):
            for i, h in enumerate(LEVELS):
                for k in range(POS_N):
                    y = POS_P * (k + 0.5)
                    for d in (FRONT, REAR):
                        if (i * 7 + k * 3 + (d > FRONT) * 5 + (side > 0) * 2) % 9 == 0:
                            continue                                                   # a few empty cells
                        if side > 0 and i == shA[0] and k == 2 and d == FRONT:
                            continue                                                   # the arms pass here
                        if side > 0 and i == shB[0] and k == 1 and d == FRONT:
                            continue                                                   # its tote is on the shuttle
                        objs.append(put_tote(T((side * (AISLE / 2 + d), y, h))))
        objs.append(put_tote(T((s_arm, shA[1], LEVELS[shA[0]]))))
        objs.append(put_tote(T((0, shB[1], LEVELS[shB[0]]))))
        for i, xs in ((2, (BUF_X1, BUF_X1 + BUF_P)), (6, (BUF_X1,))):                    # in-buffer totes
            for yy in xs:
                objs.append(put_tote(T((-LIFT_DX, BAY + yy, LEVELS[i]))))
        objs.append(put_tote(T((LIFT_DX, BAY - BUF_X0 - BUF_P, LEVELS[8]))))              # out-buffer Place_1
        for dx in (-PLACE_P / 2, PLACE_P / 2):                                             # two totes on the in-lift
            objs.append(put_tote(T((-LIFT_DX, y_lift - dx, car_in))))
        return objs

    main = assembly(0)
    lods = [assembly(1, totes=False), assembly(2, totes=False)]
    # stand-alone shuttle off stage for its close-up: arms out to a front cell with the tote on the fingers
    xs = 7.0
    solo = place('ToteShuttle', T((xs, 0, 0.6)), 0, arm_pose(0.76, fold=True))    # pulling: fingers in
    solo.append(put_tote(T((xs + 0.76, 0, 0.6))))
    solo2 = place('ToteShuttle', T((xs, 1.4, 0.6)), 0)
    solo2.append(put_tote(T((xs, 1.4, 0.6))))
    h6, h4, h3 = LEVELS[shA[0]], LEVELS[3], LEVELS[2]
    extras = [
        dict(name='shuttle arms at a rear cell (level 6)', loc=(-0.25, -1.3, h6 + 0.55), target=(0.95, shA[1], h6),
             lens=24, objs=main),
        dict(name='shuttle, stand-alone', loc=(xs + 1.1, -1.5, 1.35), target=(xs + 0.3, 0.6, 0.6), lens=35,
             objs=solo + solo2),
        dict(name='in-lift carriage, two totes', loc=(-3.3, y_lift + 2.3, h4 + 1.1), target=(-LIFT_DX, y_lift, h4),
             lens=34, objs=main),
        dict(name='aisle edge, buffers, bridge to the lift', loc=(-3.3, BAY + 0.5, h3 + 0.9),
             target=(-0.6, BAY + 1.0, h3 - 0.05), lens=26, objs=main),
        dict(name='walkway end, caged ladder', loc=(-1.9, BAY + LZ_L + 3.4, WALK + 0.9),
             target=(0.0, BAY + LZ_L + 0.6, WALK - 1.3), lens=26, objs=main),
        dict(name='lift-zone fence and door', loc=(2.6, y_fence + 3.2, 2.2), target=(0.0, y_fence, 1.3), lens=30,
             objs=main),
    ]
    for o in solo + solo2:
        o.hide_render = True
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
        for pc in (RB, SH, LF):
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
    pieces = build_kit()
    if args.look:
        ok = look(args, pieces)
        print(f'[tote-asrs] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    os.makedirs(OUT_DIR, exist_ok=True)
    os.makedirs(BUILD_DIR, exist_ok=True)
    KM.bake_kit(pieces, OUT_DIR, NAME, args.bake, args.save, ao_distance=0.3)
    for pc in pieces:
        build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        KM.rig(pc)
    KM.export_kit(pieces, OUT_DIR)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{NAME}.blend'))
    print(f'[tote-asrs] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
