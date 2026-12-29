"""
SimuLean kit: shipyard block workspace - a bay of the
block-assembly workshop where a hull block (assets/ship_block.py) rests on
steel stools while it is welded and outfitted.  Lifting in and out of the bay
uses the existing OverheadCrane kit.

Two kits, one atlas each: Art/Models/FlatBlockBays/ has the two bays, Art/Models/BlockWorkspace/ the scaffold.  A bay is a
floor pad with a yellow border, hazard corners, a white dashed outline of the footprint and adjustable steel stools; its node
BlockSocket is the stools' top at the centre, where a block's root goes.

    BlockWorkspace_Panel      the bay of panels, webs and parts (footprint 14.4 x 6 m): five
                    cross-trestles, so a narrow web, a 7.2 m panel or a pair of floors all
                    rest on something, top at the same 1.20 m
    BlockWorkspace_FlatBlock  the bay of the blocks and their sub-blocks (14.4 x 12 m): 12
                    stools under the centre girder and two longitudinals, on the open frames
                    and the inner floors
    BlockScaffold   one free-standing scaffold bay (2.5 x 0.75 m, deck at 2.0 m,
                    guard rails, toe boards, base jacks) to line the sides of a
                    block; place / repeat it along its local X.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/block_workspace.py -- [--kit K] [--look] [--quick] [--out DIR]
The sizes of the two flat-block bays: Tools/Blender/specs/<piece>.json; what they carry: specs/ShipStages.json.

Frame (Blender, before export): length along X, breadth along Y, up +Z, pivot
at the floor centre (z = 0 is the shop floor; the pad is 20 mm thick).
"""

import os
import sys
from math import pi, cos, sin

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
for d in (HERE, KIT):
    if d not in sys.path:
        sys.path.insert(0, d)

import bpy                                   # noqa: E402
import simulean_kit as K                     # noqa: E402
from simulean_library import library_dir, library_roots  # noqa: E402,F401
import simulean_look as LK                   # noqa: E402
import simulean_materials as M               # noqa: E402
from simulean_kit import V, Part             # noqa: E402

PREFIX = 'BlockWorkspace'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
# each kit: its folder and texture prefix -> the pieces it holds
KITS = {'BlockWorkspace': ('BlockScaffold',),
        'FlatBlockBays': ('BlockWorkspace_Panel', 'BlockWorkspace_FlatBlock')}
BUILD_DIR = os.path.join(KIT, 'build')

# ---------------------------------------------------------------- colours (linear RGB)
YELLOW = (0.80, 0.42, 0.015)
WHITE = (0.70, 0.70, 0.67)
STOOL_GREY = (0.085, 0.095, 0.105)
KEEL_RED = (0.20, 0.032, 0.020)

PAD_T = 0.02             # floor pad thickness
MARK_Z = PAD_T + 0.003   # painted lines sit 3 mm above the pad
LINE_W = 0.20


# =============================================================================
# Workspace (floor pad + stools)
# =============================================================================

def stool_layout(block_length=12.0, block_breadth=16.0, nx=4, ny=2):
    """Stools under the block's frame stations: nx along X, ny rows along Y."""
    xs = [-block_length * 0.40 + i * (block_length * 0.80) / (nx - 1) for i in range(nx)]
    ys = [-block_breadth * 0.28 + j * (block_breadth * 0.56) / (ny - 1) for j in range(ny)]
    return [(x, y) for x in xs for y in ys]


def stool(p, x, y, top):
    """Adjustable block stool standing on the pad, keel block top at `top`."""
    z0 = PAD_T
    head = top - 0.20                         # head plate top (keel block 0.20 high)
    tube_top = z0 + (head - z0) * 0.58
    p.box_minmax((x - 0.35, y - 0.35, z0), (x + 0.35, y + 0.35, z0 + 0.03), 'stool')
    for sx, sy in ((1, 0), (-1, 0), (0, 1), (0, -1)):                  # gussets
        prof = [(0.125, z0 + 0.03), (0.32, z0 + 0.03), (0.125, z0 + 0.30)]
        if sx:
            p.extrude([(x + sx * a, b) for a, b in prof], 'Y', y - 0.008, y + 0.008, 'stool')
        else:
            p.extrude([(y + sy * a, b) for a, b in prof], 'X', x - 0.008, x + 0.008, 'stool')
    p.box_minmax((x - 0.125, y - 0.125, z0 + 0.03), (x + 0.125, y + 0.125, tube_top), 'stool')
    p.box_minmax((x - 0.16, y - 0.16, tube_top), (x + 0.16, y + 0.16, tube_top + 0.06), 'collar')
    p.cylinder((x - 0.30, y, tube_top + 0.12), (x + 0.30, y, tube_top + 0.12), 0.022, 'collar', n=8)
    p.box_minmax((x - 0.095, y - 0.095, tube_top + 0.06), (x + 0.095, y + 0.095, head - 0.03), 'stool')
    p.box_minmax((x - 0.26, y - 0.26, head - 0.03), (x + 0.26, y + 0.26, head), 'stool')
    p.box_minmax((x - 0.24, y - 0.16, head), (x + 0.24, y + 0.16, top), 'keel')


def line(p, a, b, mat, w=LINE_W):
    """Painted floor line from a to b (x, y)."""
    (x0, y0), (x1, y1) = a, b
    dx, dy = x1 - x0, y1 - y0
    n = (dx * dx + dy * dy) ** 0.5
    ox, oy = -dy / n * w / 2, dx / n * w / 2
    z = MARK_Z
    p.add([V((x0 + ox, y0 + oy, z)), V((x0 - ox, y0 - oy, z)),
           V((x1 - ox, y1 - oy, z)), V((x1 + ox, y1 + oy, z))], [(0, 1, 2, 3)], mat)


def rect_lines(p, x0, y0, x1, y1, mat, w=LINE_W, dash=None):
    edges = [((x0, y0), (x1, y0)), ((x1, y0), (x1, y1)), ((x1, y1), (x0, y1)), ((x0, y1), (x0, y0))]
    for a, b in edges:
        if not dash:
            # extend by w/2 so the corners close
            ax, ay = a
            bx, by = b
            ux, uy = (bx - ax), (by - ay)
            L = (ux * ux + uy * uy) ** 0.5
            ux, uy = ux / L * w / 2, uy / L * w / 2
            line(p, (ax - ux, ay - uy), (bx + ux, by + uy), mat, w)
            continue
        on, off = dash
        ax, ay = a
        bx, by = b
        L = ((bx - ax) ** 2 + (by - ay) ** 2) ** 0.5
        k = max(1, round((L + off) / (on + off)))
        step = L / k
        for i in range(k):
            s0 = (i * step + off / 2) / L
            s1 = ((i + 1) * step - off / 2) / L
            line(p, (ax + (bx - ax) * s0, ay + (by - ay) * s0),
                 (ax + (bx - ax) * s1, ay + (by - ay) * s1), mat, w)


def trestle(p, x, breadth, top):
    """A cross-trestle: a beam with a timber on it across the bay, on two posts, so a piece of any breadth rests on it."""
    z0, zb = PAD_T, top - 0.10                                          # beam top (timber 0.10 high)
    hb, ht = breadth / 2, 0.015
    p.box_minmax((x - 0.11, -hb, zb - 0.22), (x + 0.11, hb, zb - 0.22 + ht), 'stool')       # H beam
    p.box_minmax((x - 0.11, -hb, zb - ht), (x + 0.11, hb, zb), 'stool')
    p.box_minmax((x - 0.006, -hb, zb - 0.22 + ht), (x + 0.006, hb, zb - ht), 'stool')
    p.box_minmax((x - 0.09, -hb + 0.05, zb), (x + 0.09, hb - 0.05, top), 'keel')
    for s in (-1, 1):
        y = s * (hb - 0.65)
        p.box_minmax((x - 0.30, y - 0.25, z0), (x + 0.30, y + 0.25, z0 + 0.025), 'stool')
        p.box_minmax((x - 0.09, y - 0.09, z0 + 0.025), (x + 0.09, y + 0.09, zb - 0.22), 'stool')
        p.box_minmax((x - 0.115, y - 0.115, z0 + 0.42), (x + 0.115, y + 0.115, z0 + 0.48), 'collar')
        for sx in (-1, 1):                                              # gussets
            p.extrude([(x + sx * a, b) for a, b in ((0.09, z0 + 0.025), (0.27, z0 + 0.025), (0.09, z0 + 0.27))],
                      'Y', y - 0.008, y + 0.008, 'stool')
    p.box_minmax((x - 0.03, -hb + 0.65, z0 + 0.32), (x + 0.03, hb - 0.65, z0 + 0.38), 'stool')      # tie


def build_workspace(length=16.0, breadth=20.0, stool_height=1.20, block_length=12.0,
                    block_breadth=16.0, coll=None, mats=None, prefix='WS', stools_at=None, trestles_at=None):
    """The pad, its markings and the supports: stools in the usual layout, or at `stools_at` [(x, y)], or trestles
    across the footprint at `trestles_at` [x]."""
    hx, hy = length / 2, breadth / 2
    pad = Part(f'{prefix}_Pad')
    pad.box_minmax((-hx, -hy, 0.0), (hx, hy, PAD_T), 'floor')
    marks = Part(f'{prefix}_Marks')
    inset = 0.30
    rect_lines(marks, -hx + inset, -hy + inset, hx - inset, hy - inset, 'yellow')
    # hazard corners: L-shaped striped patches inside the border
    c = 1.2
    for sx in (1, -1):
        for sy in (1, -1):
            x0 = sx * (hx - inset - LINE_W / 2)
            y0 = sy * (hy - inset - LINE_W / 2)
            line(marks, (x0, y0 - sy * 0.25), (x0 - sx * c, y0 - sy * 0.25), 'hazard', 0.5)
            line(marks, (x0 - sx * 0.25, y0 - sy * 0.5), (x0 - sx * 0.25, y0 - sy * c), 'hazard', 0.5)
    rect_lines(marks, -block_length / 2, -block_breadth / 2, block_length / 2, block_breadth / 2,
               'white', 0.10, dash=(0.6, 0.4))
    stools = Part(f'{prefix}_Stools')
    for x in trestles_at or ():
        trestle(stools, x, block_breadth, stool_height)
    for x, y in () if trestles_at else stools_at or stool_layout(block_length, block_breadth):
        stool(stools, x, y, stool_height)
        rect_lines(marks, x - 0.55, y - 0.55, x + 0.55, y + 0.55, 'yellow', 0.08)
    obs = []
    for part, bevel in ((pad, 0.01), (marks, 0.0), (stools, 0.004)):
        ob = part.build(mats, coll)
        K.finish(ob, bevel=bevel, segments=1, sharp=35.0)
        obs.append(ob)
    return obs, V((0, 0, stool_height))


def build_panel_workspace(**kw):
    """Trestles under both halves of a 14.4 m piece, a 12 m web and a 7.2 m panel in the middle alike."""
    v = lambda key: LK.value('BlockWorkspace_Panel', key)                       # noqa: E731
    p = v('trestle_pitch')
    return build_workspace(v('pad_length'), v('pad_breadth'), v('support_top'), v('footprint_length'), v('footprint_breadth'),
                           prefix='WP', trestles_at=[k * p for k in (-2, -1, 0, 1, 2)], **kw)


def build_flat_block_workspace(**kw):
    """Stools under the block's strong points: the centre girder and a longitudinal each side, at the open frames and the
    inner floors."""
    v = lambda key: LK.value('BlockWorkspace_FlatBlock', key)                   # noqa: E731
    f, y = LK.value('ShipStages', 'floor_pitch'), v('stool_row')
    return build_workspace(v('pad_length'), v('pad_breadth'), v('support_top'), v('footprint_length'), v('footprint_breadth'),
                           prefix='WF', stools_at=[(k * f, r) for k in (-2.5, -0.5, 0.5, 2.5) for r in (-y, 0.0, y)], **kw)


# =============================================================================
# Scaffold bay
# =============================================================================

def build_scaffold(length=2.5, width=0.75, deck=2.0, coll=None, mats=None):
    """One scaffold bay standing on the floor, along X from 0 to `length`,
    across Y from 0 to `width`; the guard rails are on the y = 0 side, the open
    y = width side faces the block."""
    r = 0.024
    top = deck + 1.0
    tubes = Part('SC_Tubes')
    for x in (0.0, length):
        for y in (0.0, width):
            tubes.cylinder((x, y, 0.12), (x, y, top), r, 'galv', n=8)          # standards
            tubes.cylinder((x, y, 0.0), (x, y, 0.12), 0.016, 'galv', n=8)      # base jack
        for z in (0.20, deck):                                                  # transoms
            tubes.cylinder((x, -0.05, z), (x, width + 0.05, z), r, 'galv', n=8)
    for y in (0.0, width):                                                      # ledgers
        for z in (0.20, deck):
            tubes.cylinder((-0.05, y, z), (length + 0.05, y, z), r, 'galv', n=8)
    for z in (deck + 0.5, deck + 1.0):                                          # guard rails
        tubes.cylinder((-0.05, 0.0, z), (length + 0.05, 0.0, z), r, 'galv', n=8)
        for x in (0.0, length):
            tubes.cylinder((x, -0.05, z), (x, width + 0.05, z), r, 'galv', n=8)
    tubes.cylinder((0.0, 0.0, 0.20), (length, 0.0, deck), r, 'galv', n=8)       # face brace
    plates = Part('SC_Deck')
    for x in (0.0, length):
        for y in (0.0, width):
            plates.box_minmax((x - 0.075, y - 0.075, 0.0), (x + 0.075, y + 0.075, 0.008), 'galv')
    nb = 2
    pw = (width - 0.04) / nb
    for i in range(nb):                                                         # steel planks
        y0 = 0.02 + i * pw
        plates.box_minmax((0.03, y0 + 0.005, deck + r), (length - 0.03, y0 + pw - 0.005, deck + r + 0.045),
                          'plank')
    for y in (0.0, width):                                                      # toe boards
        yy = y + (0.03 if y == 0.0 else -0.03)
        plates.box_minmax((0.03, yy - 0.012, deck + r), (length - 0.03, yy + 0.012, deck + r + 0.15),
                          'toe')
    plates.box_minmax((0.0 - 0.03, 0.03, deck + r), (0.0 + 0.03, width - 0.03, deck + r + 0.15), 'toe')
    obs = []
    for part, bevel in ((tubes, 0.0), (plates, 0.004)):
        ob = part.build(mats, coll)
        K.finish(ob, bevel=bevel, segments=1, sharp=40.0)
        obs.append(ob)
    return obs


# =============================================================================
# Materials / scene
# =============================================================================

def make_materials():
    return {
        'floor': M.concrete('BW_Pad', color=(0.20, 0.197, 0.188), pores=0.6),
        'yellow': M.paint('BW_LineYellow', YELLOW, rough=0.55, wear=0.1, dirt=0.4),
        'white': M.paint('BW_LineWhite', WHITE, rough=0.55, wear=0.1, dirt=0.4),
        'hazard': M.paint('BW_Hazard', YELLOW, rough=0.55, wear=0.1, dirt=0.4,
                          color_fn=M.hazard_fn(YELLOW, width=0.12, axis=('x', 'y'))),
        'stool': M.paint('BW_Stool', STOOL_GREY, rough=0.5, wear=0.8, dirt=0.8),
        'collar': M.paint('BW_Collar', YELLOW, rough=0.42, wear=0.9, dirt=0.6),
        'keel': M.paint('BW_Keel', KEEL_RED, rough=0.72, wear=0.3, dirt=0.9),
        'galv': M.galvanised('BW_Galv'),
        'plank': M.paint('BW_Plank', (0.30, 0.31, 0.30), rough=0.5, wear=1.0, dirt=0.8, flake=0.4),
        'toe': M.paint('BW_Toe', YELLOW, rough=0.5, wear=0.8, dirt=0.7),
    }


def _clear(names):
    for ob in [o for o in bpy.data.objects if o.name.startswith(names)]:
        bpy.data.objects.remove(ob, do_unlink=True)



# =============================================================================
# Export (one FBX per piece, one atlas per kit)
# =============================================================================

# the pad is 320 m2 of plain concrete: give the stools and the scaffold the texels
TEXEL_WEIGHTS = {'WP_Pad': 0.22, 'WP_Marks': 0.7, 'WP_Stools': 1.5,
                 'WF_Pad': 0.22, 'WF_Marks': 0.7, 'WF_Stools': 1.8, 'SC_Tubes': 1.4, 'SC_Deck': 1.3}


def build_pieces():
    import simulean_modular as KM
    _clear(('BlockWorkspace', 'BlockScaffold', 'WP_', 'WF_', 'SC_'))
    coll = K.collection(PREFIX)
    mats = make_materials()
    pieces = []
    for name, pre, build in (('BlockWorkspace_Panel', 'WP', build_panel_workspace),
                             ('BlockWorkspace_FlatBlock', 'WF', build_flat_block_workspace)):
        obs, socket = build(coll=coll, mats=mats)
        pieces.append(KM.Piece(name, 'fixed', obs, levels=3,
                               lod={f'{pre}_Pad': (1.0, 1.0), f'{pre}_Marks': (1.0, 1.0), f'{pre}_Stools': (0.5, 0.22)},
                               sockets={'BlockSocket': tuple(socket)}))
    sc = build_scaffold(coll=coll, mats=mats)
    return pieces + [
        KM.Piece('BlockScaffold', 'fixed', sc, levels=3,
                 lod={'SC_Tubes': (0.5, 0.25), 'SC_Deck': (1.0, 0.6)}),
    ]


def look(out='', quick=False):
    """The two flat-block bays with their source materials: checked against their specs, one contact sheet each, with
    the steel they carry in the close-ups."""
    import ship_stages
    import simulean_modular as KM
    pieces = {pc.name: pc for pc in build_pieces()}
    ship_stages.build_materials()
    top = LK.value('BlockWorkspace_Panel', 'support_top')

    def steel(fn, at=(0, 0, 0)):
        obs = fn().parts
        for o in obs:
            o.location = V(at) + V((0, 0, top))
        return obs
    S = ship_stages
    loads = {'BlockWorkspace_Panel': [('a web', steel(S.build_panel_web)), ('two floors', steel(S.build_part_floors)),
                                      ('a panel', steel(S.build_panel_stiffened)), ('a girder', steel(S.build_part_girder))],
             'BlockWorkspace_FlatBlock': [('structure', steel(S.build_sb_structure)), ('block', steel(S.build_block_bare))]}
    ok = True
    for name, cases in loads.items():
        pc = pieces[name]
        obs = pc.parts
        levels = [obs] + [[K.make_lod(o, pc.lod[o.name][k], f'{o.name}_look{k}') for o in obs] for k in (0, 1)]
        ok &= LK.check(name, {name: [(lv, 1) for lv in levels]}, sockets=pc.sockets)
        far = (11.0, -13.0, 6.5)
        LK.contact_sheet(name, obs, out and os.path.join(out, LK.snake(name)), quick=quick,
                         extras=[dict(name=n, loc=far, target=(0, 0, 1.0), lens=35, objs=obs + st) for n, st in cases])
        for o in bpy.data.collections['PreviewProps'].objects[:]:
            bpy.data.objects.remove(o)
    return ok


def export(kit, bake=4096, save=2048, out=''):
    """Rebuild a kit's pieces at the origin, bake its atlas, build LODs, rig and write one FBX each to
    Art/Models/<kit>/ (or `out`/<kit>)."""
    import simulean_modular as KM
    out_dir = os.path.join(out, kit) if out else library_dir(kit)
    pieces = []
    for pc in build_pieces():
        if pc.name in KITS[kit]:
            pieces.append(pc)
        else:
            K.remove_objects(pc.parts)
    old_slot, KM.SLOT = KM.SLOT, 40.0                     # a pad is 16 x 15 m
    try:
        K.setup_cycles_gpu(bpy.context.scene, backends=('CUDA', 'HIP', 'ONEAPI', 'METAL'))  # OptiX bakes black
        KM.bake_kit(pieces, out_dir, kit, bake, save, weights=TEXEL_WEIGHTS)
    finally:
        KM.SLOT = old_slot
    for pc in pieces:
        KM.build_lods(pc)
    KM.report(pieces)
    KM.rotate_to_export(pieces)
    for pc in pieces:
        KM.rig(pc)
    KM.export_kit(pieces, out_dir)
    return pieces


def main():
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--kit', choices=sorted(KITS), help='only this kit (default: both)')
    args = LK.parse(LK.add_args(ap))
    if args.quick:
        args.bake, args.save = 1024, 1024
    kits = [args.kit] if args.kit else list(KITS)
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'HIP', 'ONEAPI', 'METAL'))
    if args.baked:
        for kit in kits:
            blend = os.path.join(args.out or BUILD_DIR, f'{kit}.blend')
            for name in KITS[kit]:
                LK.baked_sheet(name, blend, args.out and os.path.join(args.out, LK.snake(name)), piece=name, quick=args.quick)
        return
    if args.look:
        sys.exit(0 if look(args.out, args.quick) else 1)
    os.makedirs(args.out or BUILD_DIR, exist_ok=True)
    for kit in kits:
        K.reset_scene()
        export(kit, args.bake, args.save, args.out)
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(args.out or BUILD_DIR, f'{kit}.blend'))


if __name__ == '__main__':
    main()
