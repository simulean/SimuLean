"""
Preview, spec check and baked preview shared by the asset scripts.

Every asset script gets the same three steps through this module:

    --look         build LOD0 / LOD1 / LOD2 with the SOURCE materials (no bake), print size, sockets, named
                   values and triangles / renderers per LOD against the model's spec (Tools/Blender/specs/<Name>.json;
                   exit code 1 on a miss) and render ONE contact sheet (<= 1024 px): front, rear, side, two
                   three-quarters, top, low angle, a 1.75 m person (and the reference box: the vehicle that carries
                   or docks with the model), a black-fill silhouette, the LODs side by side, and the script's own
                   close-ups.  Seconds; the tuning loop.
    --baked        after a bake (a test bake: --quick --out DIR), render the BAKED textures on LOD0 / LOD1 / LOD2 from
                   5 m and 25 m under a neutral light, each with the albedo mip level a 1080p view samples at that
                   distance, plus the albedo atlas at three mip levels, as one sheet; print the mean albedo of the
                   main material regions per LOD and per mip.  The step before any production bake (the source
                   materials can hide a dark or grey bake).
    --out DIR      every output (sheets, textures, FBX, .blend) goes to DIR - nothing under Assets/ or Tools/Blender/.
                   Default: the sheets go to the git-ignored Tools/Blender/previews/<snake_name>/.

A spec file (Tools/Blender/specs/<Name>.json) holds what other models and the check depend on:
    turn            the export turn about the vertical (0 vehicle frame, 180 station / kit frame): an authored point
                    (x, y, z) lands at Unity (-x, z, -y) turned by it - (x, z, y) for 180
    size            Unity (x, y, z) extents in metres, size_tolerance relative (default 0.03)
    base            the lowest point's Unity y (default 0: it stands on the floor)
    sockets         {name: Unity (x, y, z)}, socket_tolerance metres (default 0.002)
    budget          {"tris": [LOD0, LOD1, LOD2], "renderers": [..]} per piece
    values          {key: [value, tolerance]} named dimensions: checked when the script measures them, and read by
                    other scripts (value('AGV', 'length')) so no script repeats another model's size
"""

import json
import math
import os
import re
import sys
import argparse

import bpy
import numpy as np
from mathutils import Vector, Matrix

import simulean_kit as K
import simulean_modular as KM

V = Vector
KIT = os.path.dirname(os.path.abspath(__file__))
SPEC_DIR = os.path.join(KIT, 'specs')
PREVIEW_DIR = os.path.join(KIT, 'previews')
PERSON_H = 1.75
TILE = 256                                   # contact-sheet tile (4 columns: 1024 px wide)
BAKED_TILE = 341                             # baked sheet tile (3 columns: 1023 px)
REF_SCREEN = (1920, 60.0)                    # the view the mip levels are chosen for: pixels across, horizontal FOV


# =============================================================================
# spec files and the command line
# =============================================================================

_SPECS = {}


def load_spec(name, required=True):
    """The spec of model `name` (Tools/Blender/specs/<name>.json) as a dict, or None when there is none and it is
    not required."""
    if name not in _SPECS:
        path = os.path.join(SPEC_DIR, f'{name}.json')
        if not os.path.exists(path):
            if required:
                raise FileNotFoundError(f'[look] no spec {path}')
            return None
        with open(path, encoding='utf-8') as f:
            _SPECS[name] = json.load(f)
    return _SPECS[name]


def value(name, key):
    """A named dimension of model `name` (its spec's values[key], without the tolerance)."""
    v = load_spec(name)['values'][key]
    return v[0] if isinstance(v, list) else v


def socket(name, key):
    """A socket of model `name` in Unity coordinates."""
    return tuple(load_spec(name)['sockets'][key])


def add_args(ap):
    """Add --look, --baked, --out (and --quick, --cpu, --no-render when missing) to an ArgumentParser."""
    have = set(ap._option_string_actions)
    if '--look' not in have:
        ap.add_argument('--look', action='store_true', help='source-material contact sheet and spec check, no bake')
    if '--baked' not in have:
        ap.add_argument('--baked', action='store_true', help='sheet of the baked textures per LOD (after a bake)')
    if '--out' not in have:
        ap.add_argument('--out', default='', help='write every output into this folder')
    for flag in ('--quick', '--cpu', '--no-render'):
        if flag not in have:
            ap.add_argument(flag, action='store_true')
    return ap


def parse(ap):
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    args = ap.parse_args(argv)
    args.out = os.path.abspath(args.out) if args.out else ''
    return args


def snake(name):
    return re.sub(r'(?<=[a-z0-9])(?=[A-Z])', '_', name).lower()


def preview_dir(name, out=''):
    d = out or os.path.join(PREVIEW_DIR, snake(name))
    os.makedirs(d, exist_ok=True)
    return d


# =============================================================================
# frames and measurements
# =============================================================================

def to_unity(p, turn):
    """Authored (Blender) point -> Unity coordinates for an export turned `turn` degrees about the vertical."""
    x, y, z = Matrix.Rotation(math.radians(turn), 3, 'Z') @ V(p)
    return (-x, z, -y)


def from_unity(p, turn):
    x, y, z = p
    return tuple(Matrix.Rotation(-math.radians(turn), 3, 'Z') @ V((-x, -z, y)))


def world_coords(objs):
    pts = []
    for o in objs:
        if o.type != 'MESH' or not len(o.data.vertices):
            continue
        co = np.empty(len(o.data.vertices) * 3, np.float32)
        o.data.vertices.foreach_get('co', co)
        co = co.reshape(-1, 3)
        M = np.array(o.matrix_world, np.float64)
        pts.append(co @ M[:3, :3].T + M[:3, 3])
    return np.vstack(pts) if pts else np.zeros((1, 3))


def bounds(objs):
    """Authored world bounding box (lo, hi) of the objects' vertices."""
    co = world_coords(objs)
    return co.min(axis=0), co.max(axis=0)


def unity_bounds(objs, turn):
    lo, hi = bounds(objs)
    corners = np.array([to_unity((x, y, z), turn) for x in (lo[0], hi[0]) for y in (lo[1], hi[1])
                        for z in (lo[2], hi[2])])
    return corners.min(axis=0), corners.max(axis=0)


# =============================================================================
# the spec check
# =============================================================================

def check(name, pieces, sockets=None, values=None, spec=None, turn=None, info=()):
    """Print size, sockets, named values and triangles / renderers per LOD against the spec.
    pieces   {piece name: [[LOD0 objects], [LOD1 objects], [LOD2 objects]]} (a kit's pieces share one spec;
             the size is measured on the first); a level may be (objects, renderers) when its objects are joined
             into fewer renderers at export
    sockets  {name: AUTHORED position}; values {key: measured value}; info: extra lines to print.
    -> True when everything is within the spec (always True without a spec file)."""
    spec = spec if spec is not None else load_spec(name, required=False)
    turn = turn if turn is not None else (spec or {}).get('turn', 0)
    tag = f'[{snake(name)}]'
    ok = True
    rows = []

    def row(label, measured, expected=None, tol=None, rel=False):
        nonlocal ok
        if expected is None:
            rows.append(f'    {label:<34} {measured:8.3f}' if isinstance(measured, float) else f'    {label:<34} {measured}')
            return
        good = abs(measured - expected) <= (abs(expected) * tol if rel else tol) + 1e-9
        ok &= good
        t = f'{tol:.0%}' if rel else f'{tol:g}'
        rows.append(f'    {label:<34} {measured:8.3f}   spec {expected:.3f} +- {t:<6} {"ok" if good else "MISS"}')

    first = next(iter(pieces.values()))[0]
    lo, hi = unity_bounds(first[0] if isinstance(first, tuple) else first, turn)
    size = hi - lo
    stol = (spec or {}).get('size_tolerance', 0.03)
    for i, ax in enumerate('xyz'):
        row(f'size Unity {ax}', float(size[i]), *(((spec['size'][i], stol, True)) if spec else ()))
    row('lowest point (Unity y)', float(lo[1]), *(((spec.get('base', 0.0), 0.001)) if spec else ()))
    row('bounding-box centre (Unity x, z)', f'({(lo[0] + hi[0]) / 2:+.3f}, {(lo[2] + hi[2]) / 2:+.3f})')
    ssp = (spec or {}).get('sockets', {})
    stl = (spec or {}).get('socket_tolerance', 0.002)
    for n, p in (sockets or {}).items():
        u = to_unity(p, turn)
        if n in ssp:
            for i, ax in enumerate('xyz'):
                row(f'socket {n} {ax}', float(u[i]), ssp[n][i], stl)
        else:
            row(f'socket {n}', '(%.3f, %.3f, %.3f)' % tuple(u))
    for n in ssp:
        if n not in (sockets or {}):
            ok = False
            rows.append(f'    socket {n:<27} MISSING (in the spec, not built)')
    sv = (spec or {}).get('values', {})
    for k, m in (values or {}).items():
        if k in sv and isinstance(sv[k], list):
            row(k, float(m), sv[k][0], sv[k][1])
        else:
            row(k, m if isinstance(m, str) else f'{m:.4g}' if isinstance(m, float) else m)
    bud = (spec or {}).get('budget', {})
    for pn, levels in pieces.items():
        objs = [lv[0] if isinstance(lv, tuple) else lv for lv in levels]
        tris = [sum(K.tri_count(o) for o in lv) for lv in objs]
        rend = [lv[1] if isinstance(lv, tuple) else len(lv) for lv in levels]
        fit = all(t <= b for t, b in zip(tris, bud.get('tris', []))) and \
            all(r <= b for r, b in zip(rend, bud.get('renderers', [])))
        ok &= fit
        b = ''
        if bud:
            b = '   budget ' + ' / '.join(str(x) for x in bud.get('tris', [])) + \
                (' tris, ' + ' / '.join(str(x) for x in bud['renderers']) + ' renderers' if 'renderers' in bud else '') + \
                f': {"ok" if fit else "OVER"}'
        rows.append(f'    {pn:<20} ' + '  '.join(f'LOD{i} {t:>6} ({r})' for i, (t, r) in enumerate(zip(tris, rend))) + b)
    print(f'{tag} ---- spec check ({"specs/" + name + ".json" if spec else "no spec file: measured only"}; '
          f'Unity axes, metres) ----')
    for r in rows:
        print(r)
    for line in info:
        print(f'    {line}')
    print(f'{tag} spec check: {"ok" if ok else "FAILED"}')
    return ok


# =============================================================================
# rendering helpers
# =============================================================================

def _render(scene, cam, path, res, spp, alpha=False):
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = res
    scene.render.resolution_percentage = 100
    scene.cycles.samples = spp
    scene.cycles.use_denoising = True
    scene.render.film_transparent = alpha
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGBA'
    scene.render.filepath = path
    try:
        bpy.ops.render.render(write_still=True)
    except RuntimeError as ex:
        print(f'[look] GPU render failed ({str(ex).splitlines()[0]}); retrying on the CPU')
        scene.cycles.device = 'CPU'
        bpy.ops.render.render(write_still=True)
    img = bpy.data.images.load(path, check_existing=False)
    arr = K.image_array(img).copy()
    bpy.data.images.remove(img)
    os.remove(path)
    scene.render.film_transparent = False
    return arr


def _camera(scene, name, loc, target, lens=50.0, ortho=None):
    return KM.camera(scene, name, tuple(loc), tuple(target), lens, ortho)


def _frame(lo, hi, direction, lens=50.0, margin=1.12):
    """Camera position looking along -direction at the box (lo, hi), far enough to fit it (perspective)."""
    c = (V(lo) + V(hi)) / 2
    r = (V(hi) - V(lo)).length / 2
    half = math.atan(18.0 / lens)
    d = margin * r / math.sin(half)
    return c + V(direction).normalized() * d, c


def save_sheet(tiles, cols, path, tile=TILE):
    """Assemble (H, W, 3+) tiles row by row (top-left first) into one JPEG."""
    rows = [tiles[i:i + cols] for i in range(0, len(tiles), cols)]
    blank = np.ones((tile, tile, 3), np.float32)
    strips = [np.hstack([t[..., :3] for t in r] + [blank] * (cols - len(r))) for r in rows]
    sheet = np.vstack(strips[::-1])                     # Blender images run bottom-up
    h, w = sheet.shape[:2]
    img = bpy.data.images.new('sheet', w, h, alpha=False)
    img.pixels.foreach_set(np.dstack([sheet, np.ones((h, w, 1), np.float32)]).astype(np.float32).ravel())
    scene = bpy.context.scene
    scene.render.image_settings.file_format = 'JPEG'
    scene.render.image_settings.color_mode = 'RGB'
    scene.render.image_settings.quality = 90
    img.save_render(path, scene=scene)
    bpy.data.images.remove(img)
    return w, h


def _box(name, size, center, color, coll=None):
    """A bevelled box standing on center's z (a reference vehicle / load)."""
    p = K.Part(name)
    p.box((center[0], center[1], center[2] + size[2] / 2), size, name)
    mat = bpy.data.materials.new(name)
    K.finalize_material(K.NB(mat, period={}), color, 0.5, 0.0)
    ob = p.build({name: mat}, coll=coll)
    K.finish(ob, min(0.02, 0.2 * min(size)), 2, 40, check=False)
    return ob


# =============================================================================
# --look: the contact sheet
# =============================================================================

def contact_sheet(name, objs, out_dir, turn=None, reference=None, lods=None, extras=(), quick=False):
    """One contact sheet of the source materials (<= 1024 x 1024: 4 columns of 256 px tiles).
    objs       the LOD0 meshes (authored frame, front on -Y)
    reference  optional dict(size=(x, y, z), center=(x, y, z_bottom), color=(r, g, b)) in the authored frame: the
               vehicle that carries the model or docks with it, shown with the person
    lods       optional [[LOD1 objects], [LOD2 objects]]: shown beside LOD0 in one tile
    extras     up to 6 close-ups: dict(name, loc, target, lens=35, objs=None (default objs))
    Tiles: front, rear, side (+X), three-quarter front, three-quarter rear, top, low angle, person (+ reference),
    silhouette (black fill), LODs, extras.  -> sheet path."""
    scene = bpy.context.scene
    spec = load_spec(name, required=False)
    turn = turn if turn is not None else (spec or {}).get('turn', 0)
    out_dir = preview_dir(name, out_dir)
    lo, hi = bounds(objs)
    size = hi - lo
    c = (lo + hi) / 2
    props = KM.studio(scene, k=float(np.clip(max(size) / 2.0, 0.5, 8.0)))
    floor = [o for o in props.objects if o.type == 'MESH']
    extra_coll = K.collection('LookExtras')
    person = KM.scale_figure(extra_coll, (hi[0] + 0.55, c[1] + 0.15 * size[1], 0.0), 0.4)
    person.scale = (PERSON_H / 1.78,) * 3
    ref = []
    if reference:
        ref = [_box('Reference', reference['size'], reference['center'], reference.get('color', (0.8, 0.22, 0.03)),
                    extra_coll)]
    lod_copies = []
    if lods:
        step = max(size[0], 0.3) * 1.3
        for k, level in enumerate(lods, 1):
            for o in level:
                cp = o.copy()
                extra_coll.objects.link(cp)
                cp.location = o.location + V((step * k, 0, 0))
                lod_copies.append(cp)
    keep = set(objs) | set(floor) | {person} | set(ref) | set(lod_copies) | \
        {o for e in extras for o in (e.get('objs') or [])}
    hidden = [o for o in scene.objects if o.type == 'MESH' and o not in keep]
    for o in hidden:
        o.hide_render = True

    def show(*groups):
        on = set(floor)
        for g in groups:
            on |= set(g)
        for o in keep:
            o.hide_render = o not in on

    spp = 16 if quick else 40
    res = (TILE, TILE)
    tmp = os.path.join(out_dir, '_tile.png')
    om = 1.15
    tiles, names = [], []

    def tile(label, cam, groups, alpha=False):
        show(*groups)
        a = _render(scene, cam, tmp, res, 8 if alpha else spp, alpha)
        if alpha:
            a = np.repeat(1.0 - a[..., 3:4], 3, axis=2)
        tiles.append(a[..., :3])
        names.append(label)

    model = list(objs)
    D = float(np.linalg.norm(size)) * 3 + 2
    tile('front', _camera(scene, 'L_front', (c[0], lo[1] - D, c[2]), (c[0], 0, c[2]), ortho=om * max(size[0], size[2])),
         [model])
    tile('rear', _camera(scene, 'L_rear', (c[0], hi[1] + D, c[2]), (c[0], 0, c[2]), ortho=om * max(size[0], size[2])),
         [model])
    tile('side', _camera(scene, 'L_side', (hi[0] + D, c[1], c[2]), (0, c[1], c[2]), ortho=om * max(size[1], size[2])),
         [model])
    for label, d in (('three-quarter front', (1.0, -1.25, 0.75)), ('three-quarter rear', (-1.0, 1.25, 0.75))):
        loc, tgt = _frame(lo, hi, d)
        tile(label, _camera(scene, 'L_' + label, loc, tgt), [model])
    top = _camera(scene, 'L_top', (c[0], c[1], hi[2] + D), (c[0], c[1], 0), ortho=om * max(size[0], size[1]))
    top.rotation_euler = (0, 0, 0)
    tile('top', top, [model])
    low_lo = V(lo)
    loc, tgt = _frame(low_lo, hi, (-0.75, -1.0, 0.0), lens=35)
    loc.z = min(0.25 * size[2] + 0.05, 0.6)
    tgt.z = c[2] * 0.8
    tile('low angle', _camera(scene, 'L_low', loc, tgt, 35), [model])
    plo, phi = bounds(model + [person] + ref)
    loc, tgt = _frame(plo, phi, (1.0, -1.6, 0.55))
    tile('person 1.75 m' + (' + reference' if ref else ''), _camera(scene, 'L_person', loc, tgt), [model, [person], ref])
    loc, tgt = _frame(lo, hi, (1.0, -1.25, 0.75))
    floor_backup = list(floor)
    floor.clear()                                       # the silhouette: the model alone, black on white
    tile('silhouette', _camera(scene, 'L_sil', loc, tgt), [model], alpha=True)
    floor.extend(floor_backup)
    if lod_copies:
        llo, lhi = bounds(model + lod_copies)
        loc, tgt = _frame(llo, lhi, (0.35, -1.0, 0.45))
        tile('LOD0 | LOD1 | LOD2 (source materials)', _camera(scene, 'L_lods', loc, tgt), [model, lod_copies])
    for e in list(extras)[:6]:
        tile(e['name'], _camera(scene, 'L_' + e['name'], e['loc'], e['target'], e.get('lens', 35)),
             [e.get('objs') or model])
    for o in hidden:
        o.hide_render = False
    show(model)
    path = os.path.join(out_dir, 'contact-sheet.jpg')
    w, h = save_sheet(tiles, 4, path)
    print(f'[look] contact sheet -> {path}  ({w} x {h}; tiles left to right, top down: ' + ', '.join(names) + ')')
    return path


# =============================================================================
# --baked: the baked textures per LOD
# =============================================================================

LOD_RE = re.compile(r'_LOD(\d+)$')


def _find_meshes(name, piece=None):
    """{level: [meshes]} under the root `piece` (default `name`), or every mesh of the file."""
    root = bpy.data.objects.get(piece or name)
    pool = list(root.children_recursive) if root is not None else list(bpy.data.objects)
    levels = {}
    for o in pool:
        m = LOD_RE.search(o.name) if o.type == 'MESH' else None
        if m:
            levels.setdefault(int(m.group(1)), []).append(o)
    return dict(sorted(levels.items()))


def _albedo_node(objs):
    for o in objs:
        for s in o.material_slots:
            if s.material and s.material.node_tree:
                for n in s.material.node_tree.nodes:
                    # a .blend-relative path ('//X_Albedo.png') reads as a UNC prefix to os.path on Windows
                    if n.type == 'TEX_IMAGE' and n.image and \
                            (n.image.filepath or n.image.name).replace('\\', '/').split('/')[-1].endswith('_Albedo.png'):
                        return s.material, n
    return None, None


def _mips(arr, n=8):
    out = [arr]
    while len(out) < n and out[-1].shape[0] >= 2:
        out.append(K.downsample(out[-1], 2))
    return out


def _uv_samples(objs):
    """Per LOD object set: UV sample points (3 per triangle), their 3D-area weights, source-material ids,
    and the texel-density figures (UV area, 3D area)."""
    uvs, ws, ids = [], [], []
    uv_area = area3 = 0.0
    bary = np.array([[4, 1, 1], [1, 4, 1], [1, 1, 4]], np.float32) / 6.0
    for o in objs:
        me = o.data
        if not me.uv_layers:
            continue
        me.calc_loop_triangles()
        n = len(me.loop_triangles)
        if not n:
            continue
        uv = np.empty(len(me.loops) * 2, np.float32)
        me.uv_layers.active.data.foreach_get('uv', uv)
        uv = uv.reshape(-1, 2)
        lt = np.empty(n * 3, np.int32)
        me.loop_triangles.foreach_get('loops', lt)
        vt = np.empty(n * 3, np.int32)
        me.loop_triangles.foreach_get('vertices', vt)
        pi = np.empty(n, np.int32)
        me.loop_triangles.foreach_get('polygon_index', pi)
        co = np.empty(len(me.vertices) * 3, np.float32)
        me.vertices.foreach_get('co', co)
        S = np.array(o.matrix_world, np.float64)[:3, :3]
        p = (co.reshape(-1, 3) @ S.T)[vt.reshape(-1, 3)]
        a3 = 0.5 * np.linalg.norm(np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]), axis=1)
        t = uv[lt.reshape(-1, 3)]
        a2 = 0.5 * np.abs((t[:, 1, 0] - t[:, 0, 0]) * (t[:, 2, 1] - t[:, 0, 1]) -
                          (t[:, 1, 1] - t[:, 0, 1]) * (t[:, 2, 0] - t[:, 0, 0]))
        uv_area += float(a2.sum())
        area3 += float(a3.sum())
        attr = me.attributes.get(K.SRC_MAT_ATTR)
        fid = np.zeros(len(me.polygons), np.int32)
        if attr is not None:
            attr.data.foreach_get('value', fid)
        for b in bary:
            uvs.append(np.einsum('k,tkc->tc', b, t))
            ws.append(a3 / 3)
            ids.append(fid[pi])
    if not uvs:
        return None
    return np.vstack(uvs), np.concatenate(ws), np.concatenate(ids), uv_area, area3


def _sample(arr, uv):
    h, w = arr.shape[:2]
    x = np.clip((uv[:, 0] % 1.0 * w).astype(np.int64), 0, w - 1)
    y = np.clip((uv[:, 1] % 1.0 * h).astype(np.int64), 0, h - 1)
    return arr[y, x, :3]


def mip_for(texels_per_m, distance):
    """The mip level a REF_SCREEN view samples for a surface `distance` metres away (facing the camera)."""
    px_per_m = REF_SCREEN[0] / (2 * distance * math.tan(math.radians(REF_SCREEN[1] / 2)))
    return max(0, int(round(math.log2(max(texels_per_m / px_per_m, 1.0)))))


def baked_sheet(name, blend, out_dir, piece=None, quick=False, distances=(5.0, 25.0)):
    """Open the baked `blend`, render LOD0 / LOD1 / LOD2 with the BAKED material from each distance (one tile each,
    framed by a long lens, the albedo swapped for the mip level a 1080p view samples there), plus the albedo atlas
    at mip 0 and the two mips used; print the mean albedo per material region, LOD and mip.  -> sheet path."""
    bpy.ops.wm.open_mainfile(filepath=blend)
    scene = bpy.context.scene
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    out_dir = preview_dir(name, out_dir)
    levels = _find_meshes(name, piece)
    if not levels:
        raise RuntimeError(f'[baked] no *_LOD<n> meshes under {piece or name} in {blend}')
    every = [o for lv in levels.values() for o in lv]
    mat, node = _albedo_node(every)
    if node is None:
        raise RuntimeError(f'[baked] no baked _Albedo.png in the material of {name} (bake first)')
    full = node.image
    full.colorspace_settings.name = 'sRGB'
    mips = _mips(K.image_array(full).copy())
    mip_imgs = {}

    def use_mip(k):
        k = min(k, len(mips) - 1)
        if k not in mip_imgs:
            a = mips[k]
            img = bpy.data.images.new(f'albedo_mip{k}', a.shape[1], a.shape[0], alpha=False)
            img.pixels.foreach_set(a.astype(np.float32).ravel())
            mip_imgs[k] = img
        node.image = full if k == 0 else mip_imgs[k]
        node.interpolation = 'Closest' if k > 0 else 'Linear'

    # neutral light: grey world, one sun, a grey floor, the Standard view transform
    for o in list(scene.objects):
        if o.type in ('LIGHT', 'CAMERA') or (o.type == 'MESH' and o not in every):
            o.hide_render = True
    world = bpy.data.worlds.new('Neutral')
    world.use_nodes = True
    bg = world.node_tree.nodes['Background']
    bg.inputs['Color'].default_value = (0.5, 0.5, 0.5, 1)
    bg.inputs['Strength'].default_value = 0.8
    scene.world = world
    sd = bpy.data.lights.new('NeutralSun', 'SUN')
    sd.energy = 2.5
    sd.angle = math.radians(8)
    sun = bpy.data.objects.new('NeutralSun', sd)
    scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(50), 0, math.radians(30))
    fl = K.Part('NeutralFloor')
    fl.box((0, 0, -0.01), (max(400.0, 6.0 * max(distances)),) * 2 + (0.02,), 'NeutralFloor')
    fm = bpy.data.materials.new('NeutralFloor')
    K.finalize_material(K.NB(fm, period={}), (0.18, 0.18, 0.18), 0.8, 0.0)
    floor = fl.build({'NeutralFloor': fm})
    scene.view_settings.view_transform = 'Standard'
    scene.view_settings.look = 'None'

    lo, hi = bounds(levels[min(levels)])
    c = (lo + hi) / 2
    r = float(np.linalg.norm(hi - lo)) / 2
    direction = V((0.8, -1.0, 0.55)).normalized()
    stats = {lvl: _uv_samples(objs) for lvl, objs in levels.items()}
    S = mips[0].shape[0]
    tiles, labels, used = [], [], set()
    tmp = os.path.join(out_dir, '_tile.png')
    spp = 16 if quick else 32
    for d in distances:
        for lvl, objs in levels.items():
            st = stats[lvl]
            t = S * math.sqrt(st[3] / max(st[4], 1e-9)) if st else S
            k = mip_for(t, d)
            used.add(k)
            use_mip(k)
            for o in every:
                o.hide_render = o not in objs
            floor.hide_render = False
            lens = 18.0 / math.tan(math.atan(1.15 * r / d))
            cam = _camera(scene, f'B_{d}_{lvl}', V(c) + direction * d, V(c), lens)
            cam.data.clip_end = max(cam.data.clip_end, 2.0 * (d + r))
            tiles.append(_render(scene, cam, tmp, (BAKED_TILE, BAKED_TILE), spp)[..., :3])
            labels.append(f'LOD{lvl} at {d:g} m (mip {k}, {t:.0f} texels/m)')
    use_mip(0)
    shown = sorted({0} | used)
    for extra in (2, 4, 1, 3, 5):
        if len(shown) >= 3:
            break
        if extra < len(mips) and extra not in shown:
            shown = sorted(shown + [extra])
    for k in shown[:3]:
        a = mips[min(k, len(mips) - 1)]
        idx = (np.arange(BAKED_TILE) * a.shape[0] / BAKED_TILE).astype(np.int64)
        tiles.append(np.clip(a[idx][:, idx, :3], 0, 1))
        labels.append(f'albedo atlas, mip {k} ({a.shape[0]} px)')
    path = os.path.join(out_dir, 'baked-sheet.jpg')
    w, h = save_sheet(tiles, 3, path, BAKED_TILE)
    print(f'[baked] sheet -> {path}  ({w} x {h}; tiles: ' + ', '.join(labels) + ')')
    _print_means(name, stats, mips, distances)
    return path


def _print_means(name, stats, mips, distances):
    names = list(bpy.context.scene.get('simulean_src_mats', []))
    S = mips[0].shape[0]
    print(f'[baked] mean albedo (sRGB 0-255, area-weighted) per material region and LOD; "mip k" = what a 1080p '
          f'view samples at that distance')
    base = None
    for lvl, st in stats.items():
        if st is None:
            continue
        uv, w, ids, uva, a3 = st
        t = S * math.sqrt(uva / max(a3, 1e-9))
        ks = [mip_for(t, d) for d in distances]
        cols = [(0, _sample(mips[0], uv))] + [(k, _sample(mips[min(k, len(mips) - 1)], uv)) for k in ks]
        whole = [np.average(col, axis=0, weights=w) * 255 for _, col in cols]
        head = '   '.join(f'mip {k}: ' + ' '.join(f'{v:3.0f}' for v in m) for (k, _), m in zip(cols, whole))
        print(f'    LOD{lvl} all          {head}')
        lum = float(np.dot(whole[0], (0.2126, 0.7152, 0.0722)))
        if base is None:
            base = lum
        elif abs(lum - base) > 0.15 * base:
            print(f'    WARNING LOD{lvl}: mean luminance {lum:.0f} vs LOD0 {base:.0f} (more than 15 % apart)')
        far = float(np.dot(whole[-1], (0.2126, 0.7152, 0.0722)))
        if abs(far - lum) > 0.15 * max(lum, 1):
            print(f'    WARNING LOD{lvl}: mip {ks[-1]} mean luminance {far:.0f} vs {lum:.0f} at mip 0 (gutters?)')
        tot = w.sum()
        regions = []
        for i in np.unique(ids):
            m = ids == i
            share = w[m].sum() / tot
            if share >= 0.03:
                regions.append((share, i, m))
        for share, i, m in sorted(regions, key=lambda x: -x[0])[:8]:
            label = names[i - 1] if 0 < i <= len(names) else ('(untagged)' if i == 0 else f'#{i}')
            vals = '   '.join(f'mip {k}: ' + ' '.join(f'{v:3.0f}' for v in np.average(col[m], axis=0,
                                                                                    weights=w[m]) * 255)
                               for k, col in cols)
            print(f'      {label[:14]:<14} {share:4.0%} {vals}')


def baked_main(name, out='', build_dir=None, piece=None, quick=False, distances=(5.0, 25.0)):
    """--baked: the sheet of the bake in `out` (a test bake) or else in `build_dir` (the production .blend).
    distances: the two viewing distances (m); a model far larger than a vehicle (a quay crane, a ship) is seen from
    where its whole length fits, e.g. (60, 200)."""
    blend = os.path.join(out or build_dir or os.path.join(KIT, 'build'), f'{name}.blend')
    if not os.path.exists(blend):
        raise FileNotFoundError(f'[baked] {blend} not found: bake first (a test bake: --quick --out DIR)')
    return baked_sheet(name, blend, out, piece, quick, distances)
