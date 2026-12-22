"""
SimuLean items: ISO 668 dry-box containers for the container-terminal models -- Container20 (1CC, with forklift
pockets), Container40 (1AA) and Container40HC (1AAA high-cube), both 40 ft without forklift pockets.  Generic: no
operator marks, codes or logos.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/iso_containers.py -- --look [--quick] [--only Container20]
    blender -b --factory-startup -P Tools/Blender/assets/iso_containers.py -- --quick --out DIR   (test bake)
    blender -b --factory-startup -P Tools/Blender/assets/iso_containers.py -- --baked [--out DIR]  (baked sheets)
    blender -b --factory-startup -P Tools/Blender/assets/iso_containers.py                         (production)

    --look     no bake: LOD0 / LOD1 / LOD2 with the source materials, the spec check against
               specs/<Name>.json (exit code 1 on a miss) and one contact sheet per container in
               Tools/Blender/previews/container20/, container40/, container40_hc/
    --only     comma-separated container names (default: all three)
    (neither)  the bake and the export, per container: Assets/SimuLean.Unity/Art/Models/<Name>/<Name>.fbx with one
               atlas <Name>_*.png (LOD0's parts baked from their materials and joined into one renderer; LOD1 and
               LOD2 are proxies baked from LOD0 through the finished atlas) and one extra texture set per colour,
               <Name>_<Colour>_*.png on the same UVs: its albedo baked with that paint, the other maps copies of the
               base set's (identical files, stored once by git); Tools/Blender/build/<Name>.blend.  With --out DIR
               each container goes to DIR/<Name>/.

Sizes come from the specs (L.value): length, width, height, the corner casting (ISO 1161: 178 L x 162 W x 118 H)
and the aperture pitch (2.259 m across; 11.985 / 5.853 m along).  Other models (cranes, AGV, chassis, ship) read
the same files: never type a container size into another script.

Frame: an item in the vehicle frame (turn 0).  Authored front = -Y = Unity +Z: the blind (front) end leads, the
door end trails on Unity -Z; +X authored = Unity -X; +Z up.  Pivot = bottom centre (the castings' underside).
Nodes (bare Transforms; nothing moves):
    Base                    (0, 0, 0): where the box sits on a carrier, a chassis, the ground or the box below
    SpreaderSocket          (0, H, 0): top centre, where a spreader locks on (= TopSocket, where the next box stacks)
    TopCorner_FL/FR/RL/RR   the top aperture centres of the four top corner castings (F = front end, L = Unity -X)

Construction (LOD0, one renderer, about 1.4 k triangles for a 40 ft):
    side walls       trapezoidal corrugation, pitch ~278 mm (outer flat 72, inner 70, slopes 68), 36 mm deep,
                     between the top side rail (square tube) and the bottom side rail
    front end        vertical trapezoidal corrugation (~410 mm pitch, 45 mm deep) in a header / sill / posts frame
    roof             flat sheet 12 mm below the casting tops; its shallow ribs (~230 mm) are in the material
    door end         two leaves on four hinges each, four-panel door sheet (three pressed horizontal grooves), leaf
                     stiles and rails, four galvanised locking bars with cam keepers top and bottom, a guide and a
                     handle with its retainer on each bar, rubber seals (centre seam, top, bottom), hinge blades 30 mm proud,
                     a blank data plate
    corner castings  8 (178 x 162 x 118 mm), painted the box colour; top, side and end apertures
                     recessed 30 mm (dark, closing to a point); bottom apertures and underside faces not built
    Container20      two forklift pockets per side (355 x 115 mm, 2.05 m centres) through reinforcing plates
    underside        black bitumen plate (cross members in the bake); the 40 ft boxes have the gooseneck tunnel
                     under the front end (tunnel_length / _width / _depth from the spec)
LOD1 (~200 tris): a box in the frame of rails, posts and castings with the locking bars; LOD2: one 12-triangle box.
Colour sets (COLOURS): RustRed (base), Blue, Green, Grey, White, Orange -- the same mesh and UVs, one texture set
each (<Name>_<Colour>_*.png), as CarBody's colours.
"""

import os
import sys
import argparse
import shutil
import time
from math import pi

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
import numpy as np                          # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
from simulean_kit import V, Part           # noqa: E402

NAMES = ('Container20', 'Container40', 'Container40HC')
# linear RGB of flat dry-box paints, weathered mildly by M.paint
COLOURS = {'RustRed': (0.20, 0.032, 0.018), 'Blue': (0.018, 0.060, 0.20), 'Green': (0.025, 0.10, 0.045),
           'Grey': (0.22, 0.23, 0.23), 'White': (0.66, 0.66, 0.63), 'Orange': (0.62, 0.16, 0.02)}
BASE_COLOUR = 'RustRed'

# ---------------------------------------------------------------- construction dimensions (metres)
SIDE_PITCH, SIDE_OUT, SIDE_IN, SIDE_DEPTH = 0.278, 0.072, 0.070, 0.036
FRONT_PITCH, FRONT_DEPTH = 0.41, 0.045
ROOF_PITCH = 0.23
SHEET_X = 0.012            # side sheet outer flats inside the casting faces
TOP_RAIL = (0.070, 0.006, 0.110, 0.008)       # inset of inner / outer face, bottom / top below H
BOT_RAIL_TOP, RAIL_Z0 = 0.170, 0.0125          # bottom side rail top; underside of rails / sills
FRONT_POST, REAR_POST = 0.150, 0.165          # post depth from the end
POST_IN = 0.150                               # post width from the side face
REAR_FACE = 0.060                             # rear header / sill face inside the end
DOOR_FACE, DOOR_T = 0.075, 0.030              # door leaf face inside the end, leaf thickness
DOOR_Z0, DOOR_TOP = 0.205, 0.170              # door bottom; door top below H
DOOR_EDGE, SEAM = 0.065, 0.006                # leaf outer edge inside the side face; half the centre seam
BAR_R, BAR_Y = 0.0165, 0.048                  # locking bar radius; its axis inside the end
BAR_FROM_SEAM = (0.12, 0.58)                  # bars per leaf, from the seam
HANDLE_Z = 0.95
HINGES_Z = (0.42, 1.0, 1.6)                   # + one under the top of the leaf
TOP_HOLE, SIDE_HOLE, END_HOLE = (0.064, 0.124), (0.124, 0.052), (0.064, 0.052)
HOLE_DEPTH = 0.030
POCKET = (0.355, 0.115, 2.05)                 # forklift pocket opening (along, high) and centre distance


def spec_dims(name):
    v = lambda k: L.value(name, k)              # noqa: E731
    return dict(L=v('length'), W=v('width'), H=v('height'), CL=v('corner_casting_length'),
                CW=v('corner_casting_width'), CH=v('corner_casting_height'), PX=v('corner_pitch_x'),
                PY=v('corner_pitch_z'), pockets=bool(v('forklift_pockets')),
                tunnel=tuple(v(k) for k in ('tunnel_length', 'tunnel_width', 'tunnel_depth'))
                if 'tunnel_length' in L.load_spec(name)['values'] else None)


# =============================================================================
# geometry helpers: faces with an explicit outward direction (only the faces that can be seen are built)
# =============================================================================

def face(p, pts, normal, mat):
    pts = [V(q) for q in pts]
    n = V((0, 0, 0))
    for i, a in enumerate(pts):
        b = pts[(i + 1) % len(pts)]
        n += V(((a.y - b.y) * (a.z + b.z), (a.z - b.z) * (a.x + b.x), (a.x - b.x) * (a.y + b.y)))
    if n.dot(V(normal)) < 0:
        pts.reverse()
    p.add(pts, [tuple(range(len(pts)))], mat, recalc=False)


def box(p, lo, hi, mat, skip=''):
    """Axis box from lo to hi; skip: the faces left out ('+x -y ...': hidden against another part)."""
    (x0, y0, z0), (x1, y1, z1) = lo, hi
    faces = {'+x': ([(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)], (1, 0, 0)),
             '-x': ([(x0, y0, z0), (x0, y1, z0), (x0, y1, z1), (x0, y0, z1)], (-1, 0, 0)),
             '+y': ([(x0, y1, z0), (x1, y1, z0), (x1, y1, z1), (x0, y1, z1)], (0, 1, 0)),
             '-y': ([(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)], (0, -1, 0)),
             '+z': ([(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], (0, 0, 1)),
             '-z': ([(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0)], (0, 0, -1))}
    for k, (pts, n) in faces.items():
        if k not in skip.split():
            face(p, pts, n, mat)


def frame(axis, sign, at):
    """(u, v, w) -> 3D on the face of normal sign*axis at coordinate `at` (w along the normal)."""
    def P(u, v, w=0.0):
        c = at + sign * w
        return {'x': (c, u, v), 'y': (u, c, v), 'z': (u, v, c)}[axis]
    n = {'x': (sign, 0, 0), 'y': (0, sign, 0), 'z': (0, 0, sign)}[axis]
    return P, n


def holed_face(p, axis, sign, at, rect, hole, depth, mat, hole_mat):
    """A face (rect = u0, v0, u1, v1) with a rectangular aperture (hole = cu, cv, du, dv) `depth` deep."""
    P, n = frame(axis, sign, at)
    u0, v0, u1, v1 = rect
    cu, cv, du, dv = hole
    o = [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]
    h = [(cu - du / 2, cv - dv / 2), (cu + du / 2, cv - dv / 2), (cu + du / 2, cv + dv / 2), (cu - du / 2, cv + dv / 2)]
    for i in range(4):
        j = (i + 1) % 4
        face(p, [P(*o[i]), P(*o[j]), P(*h[j]), P(*h[i])], n, mat)
        mid = ((h[i][0] + h[j][0]) / 2, (h[i][1] + h[j][1]) / 2)
        inward = V(P(cu, cv)) - V(P(*mid))
        face(p, [P(*h[i]), P(*h[j]), P(*h[j], -depth), P(*h[i], -depth)], inward, hole_mat)
    face(p, [P(*q, -depth) for q in h], n, hole_mat)


def pit(p, axis, sign, at, rect, hole, depth, mat, hole_mat):
    """A face (rect) with a recessed aperture (hole = cu, cv, du, dv) whose walls close to a point `depth` deep:
    12 triangles; the casting's side and end apertures."""
    P, n = frame(axis, sign, at)
    u0, v0, u1, v1 = rect
    cu, cv, du, dv = hole
    o = [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]
    h = [(cu - du / 2, cv - dv / 2), (cu + du / 2, cv - dv / 2), (cu + du / 2, cv + dv / 2), (cu - du / 2, cv + dv / 2)]
    apex = P(cu, cv, -depth)
    for i in range(4):
        j = (i + 1) % 4
        face(p, [P(*o[i]), P(*o[j]), P(*h[j]), P(*h[i])], n, mat)
        face(p, [P(*h[i]), P(*h[j]), apex], n, hole_mat)


def recess(p, axis, sign, at, hole, mat, lift=0.0006):
    """A dark aperture drawn on a face (a quad just proud of it): the forklift pockets of LOD1."""
    P, n = frame(axis, sign, at)
    cu, cv, du, dv = hole
    face(p, [P(cu - du / 2, cv - dv / 2, lift), P(cu + du / 2, cv - dv / 2, lift), P(cu + du / 2, cv + dv / 2, lift),
             P(cu - du / 2, cv + dv / 2, lift)], n, mat)


def corrugation(a0, a1, pitch, flats):
    """[(t, d)] along a0..a1: whole trapezoid periods (outer flat, slope, inner flat, slope; d 0 outer / 1 inner),
    the pitch stretched to fit; starts and ends on an outer flat."""
    n = max(1, round((a1 - a0) / pitch))
    k = (a1 - a0) / n / pitch
    fo, fi = flats
    s = (pitch - fo - fi) / 2
    pts = [(a0, 0)]
    for i in range(n):
        t = a0 + i * pitch * k
        pts += [(t + fo * k, 0), (t + (fo + s) * k, 1), (t + (fo + s + fi) * k, 1), (t + pitch * k, 0)]
    return pts[:-1] + [(a1, 0)], n


def sheet(p, pts, place, v0, v1, normal, mat):
    """A corrugated strip: place(t, d, v) -> 3D for profile points pts = [(t, d)], from v0 to v1."""
    for (t0, d0), (t1, d1) in zip(pts, pts[1:]):
        face(p, [place(t0, d0, v0), place(t1, d1, v0), place(t1, d1, v1), place(t0, d0, v1)], normal, mat)


# =============================================================================
# materials
# =============================================================================

def wave_bump(mat, axis, period, strength=0.6, distance=0.02):
    """Shallow sine ribs across `axis` (the roof's pressed ribs) added to the material's normal."""
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    tc = nt.nodes.new('ShaderNodeTexCoord')
    wave = nt.nodes.new('ShaderNodeTexWave')
    wave.wave_type = 'BANDS'
    wave.bands_direction = axis.upper()
    wave.inputs['Scale'].default_value = 2 * pi / (20.0 * period)
    wave.inputs['Distortion'].default_value = 0.0
    nt.links.new(tc.outputs['Object'], wave.inputs['Vector'])
    bump = nt.nodes.new('ShaderNodeBump')
    bump.inputs['Strength'].default_value = strength
    bump.inputs['Distance'].default_value = distance
    nt.links.new(wave.outputs['Fac'], bump.inputs['Height'])
    old = bsdf.inputs['Normal'].links
    if old:
        nt.links.new(old[0].from_socket, bump.inputs['Normal'])
    nt.links.new(bump.outputs['Normal'], bsdf.inputs['Normal'])
    return mat


def paint_set(colour):
    rgb = COLOURS[colour]
    suffix = '' if colour == BASE_COLOUR else '_' + colour
    return {'Paint' + suffix: M.paint('Paint' + suffix, rgb, rough=0.55, wear=0.3, dirt=0.7),
            'Roof' + suffix: wave_bump(M.paint('Roof' + suffix, rgb, rough=0.58, wear=0.2, dirt=0.6), 'y', ROOF_PITCH,
                                          strength=1.0, distance=0.03)}


def materials():
    hole = bpy.data.materials.new('Hole')                     # plain dark: no edge wear on the small recesses
    K.finalize_material(K.NB(hole, period={}), (0.012, 0.011, 0.010), 0.85, 0.0)
    mats = {'Hole': hole,
            'Gear': M.galvanised('Gear'),
            'Seal': M.rubber('Seal'),
            'Under': M.paint('Under', (0.014, 0.014, 0.014), rough=0.75, wear=0.15, dirt=0.6)}
    mats.update(paint_set(BASE_COLOUR))
    return mats


# =============================================================================
# LOD0
# =============================================================================

def build_lod0(name, d, mats, coll):
    W2, Lh, H = d['W'] / 2, d['L'] / 2, d['H']
    CL, CW, CH = d['CL'], d['CW'], d['CH']
    ti, to, tb, tt = TOP_RAIL
    body, cast, door, gear = Part(f'{name}_Body'), Part(f'{name}_Castings'), Part(f'{name}_Doors'), \
        Part(f'{name}_Gear')
    pocket_ys = (-POCKET[2] / 2, POCKET[2] / 2) if d['pockets'] else ()
    ys0, ys1 = -Lh + FRONT_POST, Lh - REAR_POST            # side sheets between the posts

    # ---- side walls, rails, posts
    side_pts, n_side = corrugation(ys0, ys1, SIDE_PITCH, (SIDE_OUT, SIDE_IN))
    for s in (1, -1):
        sheet(body, side_pts, lambda t, dd, z, s=s: (s * (W2 - SHEET_X - dd * SIDE_DEPTH), t, z),
              BOT_RAIL_TOP, H - tb, (s, 0, 0), 'Paint')
        lo, hi = sorted((s * (W2 - ti), s * (W2 - to)))
        box(body, (lo, -Lh + CL, H - tb), (hi, Lh - CL, H - tt), 'Paint', skip=f'{"-x" if s > 0 else "+x"} +y -y')
        # bottom side rail: its outer face is split round the pocket plates
        xo = s * (W2 - 0.008)
        lo, hi = sorted((s * (W2 - 0.060), xo))
        box(body, (lo, -Lh + CL, RAIL_Z0), (hi, Lh - CL, BOT_RAIL_TOP), 'Paint', skip='+x -x +y -y -z')
        edges = [-Lh + CL] + [e for yc in pocket_ys for e in (yc - 0.30, yc + 0.30)] + [Lh - CL]
        spans = list(zip(edges[0::2], edges[1::2]))
        for y0, y1 in spans:
            face(body, [(xo, y0, RAIL_Z0), (xo, y1, RAIL_Z0), (xo, y1, BOT_RAIL_TOP), (xo, y0, BOT_RAIL_TOP)],
                 (s, 0, 0), 'Paint')
        for yc in pocket_ys:                     # reinforcing plate with the pocket through it
            xp = s * (W2 - 0.004)
            lo, hi = sorted((xo, xp))
            box(body, (lo, yc - 0.30, RAIL_Z0), (hi, yc + 0.30, BOT_RAIL_TOP + 0.02), 'Paint', skip='+x -x -z')
            holed_face(body, 'x', s, xp, (yc - 0.30, RAIL_Z0, yc + 0.30, BOT_RAIL_TOP + 0.02),
                       (yc, RAIL_Z0 + POCKET[1] / 2 + 0.004, POCKET[0], POCKET[1]), 0.30, 'Paint', 'Hole')
        # posts (front: a pressed channel; rear: a closed section and the strip the hinges are on)
        lo, hi = sorted((s * (W2 - POST_IN), s * (W2 - 0.004)))
        box(body, (lo, -Lh + 0.006, CH), (hi, -Lh + FRONT_POST, H - CH), 'Paint', skip='+z -z')
        box(body, (lo, Lh - REAR_POST, CH), (hi, Lh - 0.108, H - CH), 'Paint', skip='+z -z +y ' + ('-x' if s > 0 else '+x'))
        lo, hi = sorted((s * (W2 - DOOR_EDGE + 0.002), s * (W2 - 0.004)))
        box(body, (lo, Lh - 0.108, CH), (hi, Lh - REAR_FACE, H - CH), 'Paint', skip='+z -z -y')

    # ---- roof and underside
    face(body, [(-(W2 - ti), ys0, H - 0.012), (W2 - ti, ys0, H - 0.012), (W2 - ti, ys1, H - 0.012),
                (-(W2 - ti), ys1, H - 0.012)], (0, 0, 1), 'Roof')
    zu, xu = RAIL_Z0 + 0.002, W2 - 0.06
    if d['tunnel']:
        # gooseneck tunnel under the front end: the plate round it, two walls, the roof and its rear end
        tl, tw, tdp = d['tunnel']
        yt, xt = -Lh + tl, tw / 2
        for x0, x1, y0 in ((-xu, -xt, -Lh + CL), (xt, xu, -Lh + CL), (-xt, xt, yt)):
            face(body, [(x0, y0, zu), (x1, y0, zu), (x1, yt, zu), (x0, yt, zu)], (0, 0, -1), 'Under')
        face(body, [(-xu, yt, zu), (xu, yt, zu), (xu, Lh - CL, zu), (-xu, Lh - CL, zu)], (0, 0, -1), 'Under')
        for s in (1, -1):
            face(body, [(s * xt, -Lh + 0.008, zu), (s * xt, yt, zu), (s * xt, yt, tdp), (s * xt, -Lh + 0.008, tdp)],
                 (-s, 0, 0), 'Under')
        face(body, [(-xt, -Lh + 0.008, tdp), (xt, -Lh + 0.008, tdp), (xt, yt, tdp), (-xt, yt, tdp)], (0, 0, -1),
             'Under')
        face(body, [(-xt, yt, zu), (xt, yt, zu), (xt, yt, tdp), (-xt, yt, tdp)], (0, -1, 0), 'Under')
    else:
        face(body, [(-xu, -Lh + CL, zu), (xu, -Lh + CL, zu), (xu, Lh - CL, zu), (-xu, Lh - CL, zu)], (0, 0, -1),
             'Under')

    # ---- front end: header, sill, corrugated wall
    xi = W2 - CW
    box(body, (-xi, -Lh + 0.006, H - tb), (xi, -Lh + FRONT_POST, H - tt), 'Paint', skip='+x -x +y -z')
    if d['tunnel']:                                           # the sill is cut by the tunnel mouth
        xt, tdp = d['tunnel'][1] / 2, d['tunnel'][2]
        for s in (1, -1):
            lo, hi = sorted((s * xi, s * xt))
            box(body, (lo, -Lh + 0.008, RAIL_Z0), (hi, -Lh + FRONT_POST, BOT_RAIL_TOP), 'Paint',
                skip=f'{"+x" if s > 0 else "-x"} +y -z')
        box(body, (-xt, -Lh + 0.008, tdp), (xt, -Lh + FRONT_POST, BOT_RAIL_TOP), 'Paint', skip='+x -x +y -z')
    else:
        box(body, (-xi, -Lh + 0.008, RAIL_Z0), (xi, -Lh + FRONT_POST, BOT_RAIL_TOP), 'Paint', skip='+x -x +y -z')
    front_pts, n_front = corrugation(-(W2 - POST_IN), W2 - POST_IN, FRONT_PITCH, (0.11, 0.11))
    sheet(body, front_pts, lambda t, dd, z: (t, -Lh + 0.012 + dd * FRONT_DEPTH, z), BOT_RAIL_TOP, H - tb,
          (0, -1, 0), 'Paint')

    # ---- door end: header, sill, leaves, seals, locking gear, hinges
    yf = Lh - REAR_FACE
    box(body, (-xi, Lh - REAR_POST, H - DOOR_TOP + 0.005), (xi, yf, H - tt), 'Paint', skip='+x -x -y -z')
    box(body, (-xi, Lh - REAR_POST, RAIL_Z0), (xi, yf, DOOR_Z0 - 0.005), 'Paint', skip='+x -x -y +z -z')
    yd, yb = Lh - DOOR_FACE, Lh - DOOR_FACE - DOOR_T
    zt = H - DOOR_TOP
    for s in (1, -1):
        xa, xb = s * SEAM, s * (W2 - DOOR_EDGE)
        lo, hi = sorted((xa, xb))
        st = 0.05                                 # leaf stiles and rails
        for x0, x1 in ((lo, lo + st), (hi - st, hi)):
            box(door, (x0, yb, DOOR_Z0), (x1, yd, zt), 'Paint', skip='-y +z -z')
        for z0, z1 in ((DOOR_Z0, DOOR_Z0 + 0.07), (zt - 0.07, zt)):
            box(door, (lo + st, yb, z0), (hi - st, yd, z1), 'Paint', skip='-y +x -x')
        # door sheet: four panels between three pressed grooves
        z0, z1 = DOOR_Z0 + 0.07, zt - 0.07
        pts, edges = [(z0, 0)], np.linspace(z0, z1, 5)[1:-1]
        for g in edges:
            pts += [(g - 0.05, 0), (g - 0.03, 1), (g + 0.03, 1), (g + 0.05, 0)]
        pts.append((z1, 0))
        sheet(door, pts, lambda t, dd, x: (x, yd - 0.006 - dd * 0.020, t), lo + st, hi - st, (0, 1, 0), 'Paint')
        # seals: top and bottom (the centre seam below)
        for z0, z1 in ((zt, zt + 0.005), (DOOR_Z0 - 0.005, DOOR_Z0)):
            face(door, [(lo, yd - 0.012, z0), (hi, yd - 0.012, z0), (hi, yd - 0.012, z1), (lo, yd - 0.012, z1)],
                 (0, 1, 0), 'Seal')
        # hinges on the hinge-side stile and the post strip
        for hz in HINGES_Z + (zt - 0.30,):
            lo2, hi2 = sorted((s * (W2 - DOOR_EDGE - 0.16), s * (W2 - 0.012)))
            box(gear, (lo2, yd, hz - 0.04), (hi2, yd + 0.030, hz + 0.04), 'Paint', skip='-y')   # blade, 30 mm proud
        # locking bars: cam keepers top and bottom, a guide and a handle with its retainer
        for k, dx in enumerate(BAR_FROM_SEAM):
            xb_ = s * (SEAM + dx)
            gear.cylinder((xb_, Lh - BAR_Y, DOOR_Z0 - 0.07), (xb_, Lh - BAR_Y, zt + 0.07), BAR_R, 'Gear', n=6,
                          cap=False)
            for z0, z1, hid in ((DOOR_Z0 - 0.09, DOOR_Z0 + 0.02, '-z'), (zt - 0.02, zt + 0.09, '+z')):
                box(gear, (xb_ - 0.045, yd, z0), (xb_ + 0.045, Lh - 0.024, z1), 'Gear', skip='-y ' + hid)
            box(gear, (xb_ - 0.034, yd, 1.75 - 0.025), (xb_ + 0.034, Lh - 0.028, 1.75 + 0.025), 'Gear', skip='-y')
            out = s * 0.34                                         # handle points to the hinge side
            lo3, hi3 = sorted((xb_, xb_ + out))
            box(gear, (lo3, Lh - 0.034, HANDLE_Z - 0.018), (hi3, Lh - 0.016, HANDLE_Z + 0.018), 'Gear', skip='-y')
            xr = xb_ + out - s * 0.03
            box(gear, (xr - 0.028, yd, HANDLE_Z - 0.06), (xr + 0.028, Lh - 0.030, HANDLE_Z + 0.03), 'Gear', skip='-y')
    face(door, [(-SEAM, yb, DOOR_Z0), (SEAM, yb, DOOR_Z0), (SEAM, yb, zt), (-SEAM, yb, zt)], (0, 1, 0), 'Seal')
    box(gear, (-0.80, yd, 1.38), (-0.52, yd + 0.004, 1.56), 'Gear', skip='-y')       # blank data plate (left leaf)

    # ---- corner castings
    holes = []
    for sx in (1, -1):
        for sy in (1, -1):
            x0, x1 = sorted((sx * (W2 - CW), sx * W2))
            y0, y1 = sorted((sy * (Lh - CL), sy * Lh))
            ox, oy = ('+x' if sx > 0 else '-x'), ('+y' if sy > 0 else '-y')
            ix, iy = ('-x' if sx > 0 else '+x'), ('-y' if sy > 0 else '+y')
            ax, ay = sx * d['PX'] / 2, sy * d['PY'] / 2                # top aperture centre (ISO 1161 pitch)
            for top in (True, False):
                z0, z1 = (H - CH, H) if top else (0.0, CH)
                zc = (z0 + z1) / 2
                # the outer faces are rebuilt with their apertures; a bottom casting's inner faces are hidden
                box(cast, (x0, y0, z0), (x1, y1, z1), 'Paint',
                    skip=f'-z +z {ox} {oy}' if top else f'+z {ox} {oy} {ix} {iy}')
                if top:
                    pit(cast, 'z', 1, H, (x0, y0, x1, y1), (ax, ay, *TOP_HOLE), HOLE_DEPTH, 'Paint', 'Hole')
                    holes.append((ax, ay))
                pit(cast, 'x', sx, sx * W2, (y0, z0, y1, z1), (ay, zc, *SIDE_HOLE), HOLE_DEPTH, 'Paint', 'Hole')
                pit(cast, 'y', sy, sy * Lh, (x0, z0, x1, z1), (ax, zc, *END_HOLE), HOLE_DEPTH, 'Paint', 'Hole')

    objs = [p.build(mats, coll=coll) for p in (body, cast, door, gear)]
    for o in objs:
        K.finish(o, bevel=0, check=False)
    return objs, dict(n_side=n_side, n_front=n_front, holes=holes)


# =============================================================================
# LOD1 / LOD2 proxies (their maps come from LOD0 in the bake)
# =============================================================================

def build_lod1(name, d, mats, coll):
    W2, Lh, H = d['W'] / 2, d['L'] / 2, d['H']
    CL, CW, CH = d['CL'], d['CW'], d['CH']
    p = Part(f'{name}_LOD1')
    box(p, (-(W2 - 0.03), -Lh + 0.03, RAIL_Z0), (W2 - 0.03, Lh - DOOR_FACE, H - 0.012), 'Paint')
    ti, to, tb, tt = TOP_RAIL
    for s in (1, -1):
        lo, hi = sorted((s * (W2 - ti), s * (W2 - to)))
        box(p, (lo, -Lh + CL, H - tb), (hi, Lh - CL, H - tt), 'Paint', skip=f'{"-x" if s > 0 else "+x"} +y -y -z')
        lo, hi = sorted((s * (W2 - 0.060), s * (W2 - 0.008)))
        box(p, (lo, -Lh + CL, RAIL_Z0), (hi, Lh - CL, BOT_RAIL_TOP), 'Paint', skip=f'{"-x" if s > 0 else "+x"} +y -y')
        for y0, y1 in ((-Lh + 0.006, -Lh + FRONT_POST), (Lh - REAR_POST, Lh - 0.040)):
            lo, hi = sorted((s * (W2 - POST_IN), s * (W2 - 0.004)))
            box(p, (lo, y0, CH), (hi, y1, H - CH), 'Paint', skip='+z -z ' + ('-x' if s > 0 else '+x'))
        for dx in BAR_FROM_SEAM:
            xb = s * (SEAM + dx)
            box(p, (xb - BAR_R, Lh - DOOR_FACE, DOOR_Z0 - 0.07), (xb + BAR_R, Lh - BAR_Y + BAR_R, H - DOOR_TOP + 0.07),
                'Gear', skip='-y +z -z')
        if d['pockets']:
            for yc in (-POCKET[2] / 2, POCKET[2] / 2):
                recess(p, 'x', s, W2 - 0.008, (yc, RAIL_Z0 + POCKET[1] / 2 + 0.004, POCKET[0], POCKET[1]), 'Hole',
                       lift=0.001)
    xi = W2 - CW
    box(p, (-xi, Lh - REAR_POST, H - DOOR_TOP), (xi, Lh - REAR_FACE, H - tt), 'Paint', skip='+x -x -y -z')
    box(p, (-xi, Lh - REAR_POST, RAIL_Z0), (xi, Lh - REAR_FACE, DOOR_Z0), 'Paint', skip='+x -x -y +z')
    for sx in (1, -1):
        for sy in (1, -1):
            x0, x1 = sorted((sx * (W2 - CW), sx * W2))
            y0, y1 = sorted((sy * (Lh - CL), sy * Lh))
            for z0, z1 in ((0.0, CH), (H - CH, H)):
                box(p, (x0, y0, z0), (x1, y1, z1), 'Paint', skip=('-x' if sx > 0 else '+x') + (' -y' if sy > 0 else ' +y'))
    ob = p.build(mats, coll=coll)
    K.finish(ob, bevel=0, check=False)
    return ob


def build_lod2(name, d, mats, coll):
    W2, Lh, H = d['W'] / 2, d['L'] / 2, d['H']
    p = Part(f'{name}_LOD2')
    box(p, (-W2, -Lh, 0.0), (W2, Lh, H), 'Paint')
    ob = p.build(mats, coll=coll)
    K.finish(ob, bevel=0, check=False)
    return ob


# =============================================================================
# check and look
# =============================================================================

def sockets(name, d):
    W2, Lh, H = d['W'] / 2, d['L'] / 2, d['H']
    out = {'Base': (0, 0, 0), 'SpreaderSocket': (0, 0, H), 'TopSocket': (0, 0, H)}
    for sx, side in ((1, 'L'), (-1, 'R')):                   # authored +X = Unity -X = the left
        for sy, end in ((-1, 'F'), (1, 'R')):                # authored -Y = Unity +Z = the front
            out[f'TopCorner_{end}{side}'] = (sx * d['PX'] / 2, sy * d['PY'] / 2, H)
    return out


def report(name, d, lods, info):
    lod0 = lods[0]
    lo, hi = L.bounds(lod0)
    cast = next(o for o in lod0 if o.name.endswith('_Castings'))
    co = L.world_coords([cast])
    one = co[(co[:, 0] > 0) & (co[:, 1] > 0) & (co[:, 2] > d['H'] / 2)]
    hx = sorted({round(abs(a), 4) for a, _ in info['holes']})[0]
    hy = sorted({round(abs(b), 4) for _, b in info['holes']})[0]
    values = {'length': float(hi[1] - lo[1]), 'width': float(hi[0] - lo[0]), 'height': float(hi[2] - lo[2]),
              'corner_casting_length': float(np.ptp(one[:, 1])), 'corner_casting_width': float(np.ptp(one[:, 0])),
              'corner_casting_height': float(np.ptp(one[:, 2])), 'corner_pitch_x': 2 * hx, 'corner_pitch_z': 2 * hy,
              'forklift_pockets': 1.0 if d['pockets'] else 0.0}
    if d['tunnel']:                                           # measured on the tunnel roof's vertices
        body = next(o for o in lod0 if o.name.endswith('_Body'))
        bc = L.world_coords([body])
        roof = bc[np.isclose(bc[:, 2], d['tunnel'][2], atol=1e-4) & (np.abs(bc[:, 0]) < d['tunnel'][1] / 2 + 1e-4)]
        values.update(tunnel_length=float(roof[:, 1].max() + d['L'] / 2), tunnel_width=float(np.ptp(roof[:, 0])),
                      tunnel_depth=float(roof[:, 2].max()))
    lines = [f'side corrugation {info["n_side"]} periods per side (pitch '
             f'{(d["L"] - FRONT_POST - REAR_POST) / info["n_side"] * 1000:.0f} mm, {SIDE_DEPTH * 1000:.0f} mm deep); '
             f'front end {info["n_front"]} periods',
             'LOD0 parts: ' + ', '.join(f'{o.name.split("_", 1)[1]} {K.tri_count(o)}' for o in lod0)]
    pieces = {name: [(lod0, 1), (lods[1], 1), (lods[2], 1)]}
    return L.check(name, pieces, sockets(name, d), values, info=lines)


def colour_copies(objs, coll, x0, step):
    """LOD0 copies in every colour set, side by side from x0: the colour tile of the sheet."""
    out = []
    for k, c in enumerate(COLOURS):
        mats = paint_set(c) if c != BASE_COLOUR else None
        for o in objs:
            cp = o.copy()
            cp.data = o.data.copy()
            coll.objects.link(cp)
            cp.location.x += x0 + k * step
            if mats:
                for i, m in enumerate(cp.data.materials):
                    if m and m.name in ('Paint', 'Roof'):
                        cp.data.materials[i] = mats[f'{m.name}_{c}']
            out.append(cp)
    return out


def look(name, d, lods, out, quick):
    W2, Lh, H = d['W'] / 2, d['L'] / 2, d['H']
    coll = K.collection('LookColours')
    step = d['W'] + 0.7
    x0 = 9.0
    cols = colour_copies(lods[0], coll, x0, step)
    span = step * len(COLOURS)
    cx = x0 + span / 2 - step / 2
    extras = [
        dict(name='door end', loc=(1.6, Lh + 3.6, 1.9), target=(0, Lh, 1.25), lens=32),
        dict(name='front end', loc=(-2.4, -Lh - 4.2, 2.2), target=(0, -Lh, 1.3), lens=32),
        dict(name='top corner casting', loc=(W2 + 0.55, Lh + 0.65, H + 0.75), target=(W2 - 0.09, Lh - 0.10, H - 0.05),
             lens=40),
        dict(name='bottom corner / side rail', loc=(W2 + 1.3, Lh + 1.2, 0.35), target=(W2 - 0.1, Lh - 0.6, 0.15),
             lens=35),
        dict(name='colour sets', loc=(cx + 0.35 * span, -Lh - 0.9 * span - 4, 0.45 * span + 3), target=(cx, 0, 1.2),
             lens=40, objs=cols)]
    # six close-ups at most: the 20 ft shows its forklift pockets in place of the roof
    extras.insert(4, dict(name='forklift pockets', loc=(W2 + 3.2, -0.6, 0.6), target=(W2, 0.0, 0.18), lens=32)
                  if d['pockets'] else
                  dict(name='roof ribs', loc=(W2 + 1.2, Lh - 3.0, H + 1.4), target=(0, Lh - 1.0, H), lens=35))
    L.contact_sheet(name, lods[0], out, lods=[lods[1], lods[2]], extras=extras[:6], quick=quick)


# =============================================================================
# main
# =============================================================================

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
BUILD_DIR = os.path.join(KIT, 'build')
UV_MARGIN = 0.003                           # island gap in UV units (atlas_unwrap margin_method 'FRACTION')
PROXY_WEIGHT = (0.35, 0.25)                 # texel weights of the LOD1 / LOD2 proxies (seen from afar)
MAP_SUFFIX = {'albedo': 'Albedo', 'emission': 'Emission', 'metallic': 'MetallicSmoothness', 'normal': 'Normal',
              'occlusion': 'Occlusion'}


def bake_colour(lod0, colour, all_objs, bake_size, save_size, margin):
    """The albedo of colour set `colour` on the same UVs: the paint materials swapped for that colour's, baked, the
    gutters filled.  Returns the albedo array (save size)."""
    mats = paint_set(colour)
    saved = {o.name: list(o.data.materials) for o in lod0}
    for o in lod0:
        for i, m in enumerate(o.data.materials):
            if m and m.name in ('Paint', 'Roof'):
                o.data.materials[i] = mats[f'{m.name}_{colour}']
    used = sorted({sl.material for o in lod0 for sl in o.material_slots if sl.material}, key=lambda q: q.name)
    img = K.new_image(f'bake_{colour}', bake_size)
    K.bake_channel(lod0, used, 'albedo', img, samples=48, margin=margin)
    arr = {'albedo': K.downsample(K.image_array(img), bake_size // save_size)}
    bpy.data.images.remove(img)
    for o in lod0:
        for i, m in enumerate(saved[o.name]):
            o.data.materials[i] = m
    K.fill_gutters(arr, K.atlas_cover(all_objs, save_size, arr['albedo'], label=f' ({colour})'))
    return arr['albedo']


def bake_container(name, args, out_dir, build_dir):
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    d = spec_dims(name)
    mats = materials()
    coll = K.collection(name)
    lod0, _ = build_lod0(name, d, mats, coll)
    l1, l2 = build_lod1(name, d, mats, coll), build_lod2(name, d, mats, coll)
    proxies = [l1, l2]
    everything = lod0 + proxies
    K.atlas_unwrap(everything, margin=UV_MARGIN, weights={l1.name: PROXY_WEIGHT[0], l2.name: PROXY_WEIGHT[1]},
                   margin_method='FRACTION')
    scene.world = bpy.data.worlds.new('BakeWorld')
    try:
        scene.world.light_settings.distance = 0.3
    except AttributeError:
        pass
    bleed = max(1, int(UV_MARGIN * args.bake / 2))
    for o in proxies:                               # the proxies must not shade LOD0's occlusion
        o.hide_render = True
    os.makedirs(out_dir, exist_ok=True)
    paths = K.bake_texture_set(lod0, out_dir, name, args.bake, args.save, margin=bleed, atlas=everything)
    colours = {c: bake_colour(lod0, c, everything, args.bake, args.save, bleed) for c in COLOURS if c != BASE_COLOUR}
    for o in proxies:
        o.hide_render = False
    fallback = {'albedo': (0.30, 0.30, 0.30, 1), 'emission': (0, 0, 0, 1), 'metallic': (0, 0, 0, 0.3),
                'normal': (0.5, 0.5, 1.0, 1), 'occlusion': (0.6, 0.6, 0.6, 1)}
    kinds = {'albedo': 'rgb', 'emission': 'rgb', 'metallic': 'rgba', 'normal': 'normal', 'occlusion': 'rgb'}
    jobs = [(l1, lod0, 0.12), (l2, lod0, 0.12)]
    tmargin = max(1, int(UV_MARGIN * args.save / 2))
    K.transfer_to_proxies(jobs, [(paths[k], kinds[k], fallback[k]) for k in MAP_SUFFIX], margin=tmargin,
                          extrusion=0.05, atlas=everything)
    for c, arr in colours.items():                  # each colour's albedo, then its proxies from the same UVs
        cp = os.path.join(out_dir, f'{name}_{c}_Albedo.png')
        K.write_png(cp, arr, 3)
        K.transfer_to_proxies(jobs, [(cp, 'rgb', fallback['albedo'])], margin=tmargin, extrusion=0.05,
                              atlas=everything)
        for k, suffix in MAP_SUFFIX.items():        # the other maps: the base set's
            if k != 'albedo':
                shutil.copyfile(paths[k], os.path.join(out_dir, f'{name}_{c}_{suffix}.png'))
    K.assign_single_material(everything, K.make_runtime_material(name, paths))
    body = K.join(lod0, f'{name}_LOD0')
    for o, lvl in ((l1, 1), (l2, 2)):
        o.name = o.data.name = f'{name}_LOD{lvl}'
    levels = [body, l1, l2]
    print(f'[{name}] triangles per LOD: ' + ' / '.join(str(K.tri_count(o)) for o in levels) + ' (1 renderer each)')
    root = K.empty(name, (0, 0, 0), size=1.0, display='ARROWS')
    bpy.context.view_layer.update()
    for o in levels:
        K.bake_into(o, root)
    for n, pos in sockets(name, d).items():
        e = K.empty(n, pos, size=0.3, display='CUBE')
        K.parent_keep_local(e, root)
    bpy.context.view_layer.update()
    K.export_fbx(root, os.path.join(out_dir, name + '.fbx'))
    os.makedirs(build_dir, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build_dir, name + '.blend'))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--only', default='', help='comma-separated container names (default: all)')
    ap.add_argument('--bake', type=int, default=2048)
    ap.add_argument('--save', type=int, default=1024)
    args = L.parse(L.add_args(ap))
    names = [n for n in args.only.split(',') if n] or list(NAMES)
    bad = [n for n in names if n not in NAMES]
    if bad:
        raise SystemExit(f'--only: unknown {bad}; choose from {list(NAMES)}')
    sub = (lambda n: os.path.join(args.out, n)) if args.out else (lambda n: '')   # noqa: E731
    if args.baked:
        for name in names:
            L.baked_main(name, sub(name), BUILD_DIR, quick=args.quick)
        return
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    if not args.look:
        for name in names:
            bake_container(name, args, sub(name) or library_dir(name), sub(name) or BUILD_DIR)
        print(f'[containers] done in {time.time() - t0:.1f}s')
        return
    ok = True
    for name in names:
        scene = K.reset_scene()
        K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
        if args.cpu:
            from rail_shuttle import use_cpu
            use_cpu(scene)
        d = spec_dims(name)
        mats = materials()
        coll = K.collection(name)
        lod0, info = build_lod0(name, d, mats, coll)
        lods = [lod0, [build_lod1(name, d, mats, coll)], [build_lod2(name, d, mats, coll)]]
        ok &= report(name, d, lods, info)
        if not args.no_render:
            look(name, d, lods, args.out, args.quick)
    print(f'[containers] look done in {time.time() - t0:.1f}s')
    if not ok:
        sys.exit(1)


if __name__ == '__main__':
    main()
