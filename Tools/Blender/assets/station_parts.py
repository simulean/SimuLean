"""
Shared parts of the SimuLean station models (paint booth, inspection station, palletizer, ...).

Stack light ("beacon"): a three-segment signal tower -- green (working), amber (waiting / blocked), red
(stopped / failed).  Each lamp is its OWN node (Lamp_Green / Lamp_Amber / Lamp_Red under Beacon) so a view
(MachineStateView) can light one by the element's state with a MaterialPropertyBlock on that renderer; the
lamps are baked with their emission on, so a scene without the view shows them lit.

Materials needed in the caller's MATS: 'BeaconBody' (dark plastic), 'LensG', 'LensA', 'LensR' (simulean_materials
.lens), 'BeaconPost' (any metal / paint) -- beacon_materials() returns them.

Also the build / bake / rig / export pipeline the station scripts share (station_main): every station is a set of
objects, each named after its node, LODs by a plan, nodes as bare Transforms (<node>_LOD0/1/2 under each).
"""

import os
import sys
import time
import argparse

import bpy
import simulean_kit as K
from simulean_library import library_dir, library_roots  # noqa: E402,F401
from simulean_kit import Part, finish

KIT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
BUILD_DIR = os.path.join(KIT, 'build')

# The library's model frame (2026-11-02): front (operator side, panel, stack light, doors) on Unity -Z, flow along
# Unity +X.  The stations are authored with their front on -Y, which export_fbx maps to Unity +Z: they export turned
# by this (degrees about the vertical); so do the hospital rooms and furniture (reception desk, consultation box,
# hospital door; 2026-11-03).  The carriers, people and the hospital bed keep 0 (the vehicle frame).
STATION_TURN = 180.0

SP_H = 0.07                      # one segment (size 1)
SP_R = 0.035


def beacon_materials(M):
    """The materials the stack light uses (to merge into the caller's MATS)."""
    return {
        'BeaconBody': M.plastic('BeaconBody', color=(0.02, 0.02, 0.022), rough=0.4),
        'BeaconPost': M.dark_steel('BeaconPost'),
        'LensG': M.lens('LensG', (0.10, 0.85, 0.30)),
        'LensA': M.lens('LensA', (1.00, 0.55, 0.02)),
        'LensR': M.lens('LensR', (1.00, 0.04, 0.02)),
    }


def build_beacon(mats, base, post=0.25, prefix='BC', size=1.0):
    """Stack light standing on `base` (x, y, z) with a `post`-long mast; `size` scales the lamp head (1 = 70 mm
    diameter segments, 1.4 for a booth-sized machine).
    -> (body object, {'Lamp_Green': obj, 'Lamp_Amber': obj, 'Lamp_Red': obj}, pivot of Beacon (base))."""
    x, y, z = base
    LAMP_R, LAMP_H = SP_R * size, SP_H * size

    def body(p):
        p.cylinder((x, y, z), (x, y, z + post), 0.012, 'BeaconPost', n=10)
        p.lathe([(z + post, 0.8 * LAMP_R), (z + post + 0.03, LAMP_R)], 16, 'BeaconBody', center=(x, y, 0), axis='Z')
        top = z + post + 0.03 + 3 * LAMP_H
        p.lathe([(top, LAMP_R), (top + 0.02, LAMP_R), (top + 0.03, 0.6 * LAMP_R), (top + 0.032, 0.0)], 16, 'BeaconBody',
                center=(x, y, 0), axis='Z', cap0=False)
        p.cylinder((x, y, z), (x, y, z + 0.006), 0.04, 'BeaconBody', n=12)
    b = Part(f'{prefix}_Body')
    body(b)
    bo = b.build(mats)
    finish(bo, 0.0, 1, 40, 40)
    lamps = {}
    z0 = z + post + 0.03
    for i, (node, lens) in enumerate((('Lamp_Green', 'LensG'), ('Lamp_Amber', 'LensA'), ('Lamp_Red', 'LensR'))):
        q = Part(f'{prefix}_{node}')
        za = z0 + i * LAMP_H
        q.lathe([(za + 0.004, LAMP_R - 0.002), (za + LAMP_H - 0.004, LAMP_R - 0.002)], 16, lens, center=(x, y, 0),
                axis='Z', cap0=False, cap1=False)
        q.lathe([(za, LAMP_R), (za + 0.004, LAMP_R), (za + 0.004, LAMP_R - 0.002)], 16, 'BeaconBody',
                center=(x, y, 0), axis='Z', cap0=False, cap1=False)
        o = q.build(mats)
        finish(o, 0.0, 1, 40, 40)
        lamps[node] = o
    return bo, lamps, (x, y, z)


def build_status_panel(mats, centre, prefix='SL', r=0.022, gap=0.065):
    """Wall / fascia status indicator: a dark plate with three round lamps in a row (green, amber, red, from -X
    to +X) facing -Y, centred at `centre` (x, y, z) with its back face on y.  Same nodes as the stack light
    (Beacon > Lamp_*), so the same state view drives it; for places where a stack light looks wrong
    (hospital desks, consultation boxes).  -> (plate object, {lamp node: obj}, Beacon pivot)."""
    x, y, z = centre
    w, h, t = 2 * gap + 2 * r + 0.04, 2 * r + 0.04, 0.012
    b = Part(f'{prefix}_Body')
    b.box_minmax((x - w / 2, y - t, z - h / 2), (x + w / 2, y, z + h / 2), 'BeaconBody')
    bo = b.build(mats)
    finish(bo, 0.002, 1, 40, 40)
    lamps = {}
    for i, (node, lens) in enumerate((('Lamp_Green', 'LensG'), ('Lamp_Amber', 'LensA'), ('Lamp_Red', 'LensR'))):
        q = Part(f'{prefix}_{node}')
        cx = x + (i - 1) * gap
        q.cylinder((cx, y - t, z), (cx, y - t - 0.006, z), r, lens, n=16)
        o = q.build(mats)
        finish(o, 0.0, 1, 40, 40)
        lamps[node] = o
    return bo, lamps, (x, y, z)


def control_cabinet(p, x0, x1, y0, y1, top, panel='Panel', frame='Frame', accent='Orange'):
    """Free-standing control cabinet facing -Y (HMI, e-stop, handle) on a plinth."""
    p.box_minmax((x0, y0, 0.0), (x1, y1, 0.10), frame)                         # plinth
    p.box_minmax((x0, y0, 0.10), (x1, y1, top), panel)
    p.box_minmax((x0 + 0.02, y0 - 0.005, 0.14), (x1 - 0.02, y0, top - 0.04), panel)   # door
    hz = min(1.42, top - 0.20)
    p.box_minmax((x0 + 0.12, y0 - 0.012, hz - 0.32), (x1 - 0.12, y0 - 0.004, hz), 'Black')   # HMI
    p.box_minmax((x0 + 0.14, y0 - 0.014, hz - 0.29), (x1 - 0.14, y0 - 0.010, hz - 0.02), 'Screen')
    p.cylinder((x1 - 0.12, y0 - 0.004, hz - 0.47), (x1 - 0.12, y0 - 0.03, hz - 0.47), 0.025, accent, n=14)
    p.box_minmax((x1 - 0.06, y0 - 0.02, hz - 0.72), (x1 - 0.04, y0, hz - 0.52), 'Black')     # handle


def name_beacon(body, lamps):
    """Name the beacon objects after their nodes -> [Beacon, Lamp_Green, Lamp_Amber, Lamp_Red]."""
    body.name = body.data.name = 'Beacon'
    for node, o in lamps.items():
        o.name = o.data.name = node
    return [body] + list(lamps.values())


def beacon_nodes(base, parent):
    """The NODES entries of a beacon standing at `base` under `parent`."""
    return {'Beacon': (base, parent), 'Lamp_Green': (base, 'Beacon'), 'Lamp_Amber': (base, 'Beacon'),
            'Lamp_Red': (base, 'Beacon')}


BEACON_LODS = {'Beacon': (0.5, 0.25), 'Lamp_Green': (0.6, 0.3), 'Lamp_Amber': (0.6, 0.3),
               'Lamp_Red': (0.6, 0.3)}


def build_lods(objs, plan, proxies=None):
    """-> {node: [LOD0, LOD1, LOD2]}.  plan {node: (rule LOD1, rule LOD2)}, a rule per level: a decimation ratio,
    'proxy' (the hand-made object proxies[(node, level)], baked from LOD0 by transfer_to_proxies: decimation
    cannot take many small separate bodies below a few hundred triangles) or None (the node has no mesh from
    that level on)."""
    lods = {}
    for ob in objs:
        n = ob.name
        levels = []
        for lvl, rule in enumerate(plan[n], 1):
            if rule is None:
                break
            if rule == 'proxy':
                p = proxies[(n, lvl)]
                p.name = p.data.name = f'{n}_LOD{lvl}'
                levels.append(p)
            else:
                levels.append(K.make_lod(ob, rule, f'{n}_LOD{lvl}'))
        ob.name = ob.data.name = n + '_LOD0'
        lods[n] = [ob] + levels
    return lods


def rig(lods, root_name, nodes_plan):
    """nodes_plan: {node: (pivot (authored), parent)}; parents listed before their children."""
    nodes = {root_name: K.empty(root_name, (0, 0, 0), size=0.4, display='ARROWS')}
    for name, (pivot, _) in nodes_plan.items():
        nodes[name] = K.empty(name, pivot, size=0.12 if 'Socket' not in name else 0.2,
                              display='CUBE' if 'Socket' in name else 'PLAIN_AXES')
    bpy.context.view_layer.update()
    for name, meshes in lods.items():
        for mesh in meshes:
            K.bake_into(mesh, nodes[name])
    bpy.context.view_layer.update()
    for name, (_, parent) in nodes_plan.items():
        K.parent_keep_local(nodes[name], nodes[parent])
        bpy.context.view_layer.update()
    return nodes[root_name]


def station_main(name, build, lod_plan, nodes_plan, weights=None, turn=0.0, proxies=None, proxy_reach=0.04,
                 preview=None, uv_margin=None):
    """The command line of a station script: build() -> objects named after their nodes; bake one atlas,
    LODs, rig, export Assets/SimuLean.Unity/Art/Models/<name>/<name>.fbx (turned by `turn`, see STATION_TURN) and
    Tools/Blender/build/<name>.blend.
    proxies      optional callable -> {(node, level): object}: hand-made far LODs (lod_plan rule 'proxy'), with
                 their own islands in the atlas, baked from the node's LOD0 (transfer_to_proxies)
    proxy_reach  how far (m) the proxy bake looks inwards for the LOD0 surface: a number or {node: number}
    uv_margin    None: the atlas margin 0.003 as Blender scales it (the shipped stations).  A number: the island gap
                 in UV units (atlas_unwrap margin_method 'FRACTION'), the bake's bleed kept below half of it - a
                 long model of many small islands (a 14.5 m vehicle) gets more texels.
    preview      optional callable(lods) -> dict for --look: values={key: measured} for the spec check,
                 reference / extras for the contact sheet (simulean_look.contact_sheet), info=[lines]
    Flags: --bake, --save, --quick, --cpu, and (simulean_look) --look, --baked, --out DIR, --no-render."""
    import simulean_look as L
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=2048)
    ap.add_argument('--save', type=int, default=1024)
    args = L.parse(L.add_args(ap))
    if args.baked:
        L.baked_main(name, args.out, BUILD_DIR, quick=args.quick)
        return
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    out_dir = args.out or library_dir(name)
    build_dir = args.out or BUILD_DIR
    scene = K.reset_scene()
    K.setup_cycles_gpu(scene, backends=('CUDA', 'OPTIX', 'HIP', 'ONEAPI', 'METAL'))
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(build_dir, exist_ok=True)
    everything = build()
    pmap = proxies() if proxies else {}
    pobjs = list(pmap.values())
    if args.look:
        lods = build_lods(everything, lod_plan, pmap)
        levels = [[ls[lvl] for ls in lods.values() if len(ls) > lvl] for lvl in range(3)]
        opts = preview(lods) if preview else {}
        sockets = {n: p for n, (p, _) in nodes_plan.items() if 'Socket' in n or n in (opts.get('nodes') or ())}
        ok = L.check(name, {name: levels}, sockets, opts.get('values'), turn=turn, info=opts.get('info', ()))
        if not args.no_render:
            L.contact_sheet(name, levels[0], args.out, turn=turn, reference=opts.get('reference'), lods=levels[1:],
                            extras=opts.get('extras', ()), quick=args.quick)
        print(f'[{name}] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    os.makedirs(out_dir, exist_ok=True)
    K.atlas_unwrap(everything + pobjs, margin=uv_margin or 0.003, weights=weights or {},
                   margin_method='FRACTION' if uv_margin else 'SCALED')
    scene.world = bpy.data.worlds.new('BakeWorld')
    try:
        scene.world.light_settings.distance = 0.3
    except AttributeError:
        pass
    for o in pobjs:                                   # the proxies must not shade LOD0's occlusion
        o.hide_render = True
    bleed = {'margin': max(1, int(uv_margin * args.bake / 2))} if uv_margin else {}
    paths = K.bake_texture_set(everything, out_dir, name, args.bake, args.save, atlas=everything + pobjs, **bleed)
    for o in pobjs:
        o.hide_render = False
    if pmap:
        by_name = {o.name: o for o in everything}
        reach = lambda n: proxy_reach.get(n, 0.04) if isinstance(proxy_reach, dict) else proxy_reach  # noqa: E731
        maps = [(paths['albedo'], 'rgb', (0.30, 0.30, 0.30, 1)), (paths['emission'], 'rgb', (0, 0, 0, 1)),
                (paths['metallic'], 'rgba', (0, 0, 0, 0.3)), (paths['normal'], 'normal', (0.5, 0.5, 1.0, 1)),
                (paths['occlusion'], 'rgb', (0.6, 0.6, 0.6, 1))]
        K.transfer_to_proxies([(p, [by_name[n]], reach(n)) for (n, _), p in pmap.items()], maps,
                              margin=max(1, int((uv_margin or 0.003) * args.save / 2)), atlas=everything + pobjs)
    K.assign_single_material(everything + pobjs, K.make_runtime_material(name, paths))
    lods = build_lods(everything, lod_plan, pmap)
    print(f'[{name}] triangles per LOD (renderers):')
    for lvl in range(3):
        obs = [ls[lvl] for ls in lods.values() if len(ls) > lvl]
        print(f'    LOD{lvl}  {sum(K.tri_count(o) for o in obs):>7}  ({len(obs)})')
    root = rig(lods, name, nodes_plan)
    K.export_fbx(root, os.path.join(out_dir, name + '.fbx'), turn=turn)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build_dir, name + '.blend'))
    print(f'[{name}] done in {time.time() - t0:.1f}s')
