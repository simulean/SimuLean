"""
SimuLean asset: cage pusher -- the operator (operator.py) as the member that pushes a roll cage on the floor ahead of
him.  A derive, not a new person: the same baked looks, meshes, atlas and rig as Operator.fbx / Operator_Female.fbx,
read from the operator's production build (Tools/Blender/build/Operator.blend), plus one bone, `PushSocket`: where
the pushed cage's centre stands on the floor.  The rig (bone names, rest pose) and the people animations stay the
operator's, so People.controller plays on it unchanged; the pushing pose is the `PushWalk` clip
(people_animations.push_walk).  No bake: the meshes keep the operator's atlas UVs and material (Operator.mat).

Run (headless; the build file needs no MPFB):
    blender -b --factory-startup -P Tools/Blender/assets/cage_pusher.py -- [--look] [--quick] [--no-render] [--out DIR]

    --look     no export: the spec check against specs/CagePusher.json (size in the rest pose, sockets, the socket's
               yaw, triangles per LOD; exit code 1 on a miss or when the hands reach into the cage), the PushWalk
               hands' furthest reach over the whole cycle against the cage's closed face, the socket's forward axis
               and the placed cage's open side in Unity axes, and one contact sheet of the pusher at that furthest
               reach with a RollCage (load_units.py) placed on PushSocket with identity rotation (simulean_look) in
               DIR/contact-sheet.jpg (default Tools/Blender/previews/cage_pusher, git-ignored).
    (none)     export Assets/SimuLean.Unity/Art/Models/Operator/CagePusher.fbx (male look) and
               CagePusher_Female.fbx: kit pieces of the Operator folder, so the postprocessor gives them
               Operator.mat; `--out DIR` writes them into DIR instead.

Frame (vehicle frame, as the operator): front = walking direction = authored -Y = Unity +Z, origin on the floor
between the feet.  Nodes (Unity names; positions in Unity axes): every bone of the operator (Torso, Leg_L/R, Shin_L/R,
Arm_L/R, Forearm_L/R, Helmet, CarrySocket (0, 1.05, 0.40)) plus
    PushSocket   (0, 0, PUSH) on the floor ahead of the origin, turned 180 deg about the vertical (its local +Z points
                 back at the pusher): a RollCage placed on it with identity rotation shows its closed side to the
                 pusher and leads with its open side (the cage's -Z).  PUSH (specs/CagePusher.json) = the PushWalk
                 hands' furthest reach over the cycle + a few mm of grip clearance + half the cage's outer depth
                 (specs/RollCage.json): the hands come up to the closed face, never into it.
Meshes (as the operator): Operator_LOD0/1/2 (skinned) + Helmet_LOD0/1 (rigid, under the Helmet bone); the female
look's OperatorF_LOD0/1/2 + HelmetF_LOD0/1.  Armature objects `Operator` / `OperatorF`, as in the operator's FBXs.
"""

import os
import sys
import importlib.util

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
import argparse                             # noqa: E402
import time                                 # noqa: E402
from math import atan2, degrees             # noqa: E402
from mathutils import Matrix, Vector        # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_look as L                   # noqa: E402

NAME = 'CagePusher'
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
OUT_DIR = library_dir('Operator')
BUILD_DIR = os.path.join(KIT, 'build')
OPERATOR_BLEND = os.path.join(BUILD_DIR, 'Operator.blend')
LOOKS = {'M': dict(rig='Operator', stem='Operator', hat='Helmet', fbx='CagePusher'),
         'F': dict(rig='OperatorF', stem='OperatorF', hat='HelmetF', fbx='CagePusher_Female')}
PUSH = L.from_unity(L.socket(NAME, 'PushSocket'), 0)          # authored (0, -PUSH, 0)
CAGE = 'RollCage'                                              # the pushed unit (load_units.py)
CAGE_HALF = L.load_spec(CAGE)['size'][2] / 2                   # half its outer depth (Unity z)
CYCLE = 60                                                     # PushWalk phases sampled for the reach


def _module(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(HERE, file))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def load_look(look):
    """Open the operator's production build and keep one look: -> (rig, [[LOD0], [LOD1], [LOD2]])."""
    if not os.path.exists(OPERATOR_BLEND):
        raise FileNotFoundError(f'[pusher] {OPERATOR_BLEND} missing: run operator.py (production bake) first')
    bpy.ops.wm.open_mainfile(filepath=OPERATOR_BLEND)
    cfg = LOOKS[look]
    rig = bpy.data.objects[cfg['rig']]
    keep = {rig} | set(rig.children_recursive)
    for o in list(bpy.data.objects):
        if o not in keep:
            bpy.data.objects.remove(o, do_unlink=True)
    rig.location = (0.0, 0.0, 0.0)                 # the build file leaves the male look parked at x = 2.5
    bpy.context.view_layer.update()
    ob = bpy.data.objects
    levels = [[ob[f'{cfg["stem"]}_LOD0'], ob[f'{cfg["hat"]}_LOD0']],
              [ob[f'{cfg["stem"]}_LOD1'], ob[f'{cfg["hat"]}_LOD1']],
              [ob[f'{cfg["stem"]}_LOD2']]]
    return rig, levels


def add_push_socket(rig):
    """PushSocket: a non-deforming bone under Root at the floor point PUSH (as the operator's CarrySocket), its
    local Z turned back towards the pusher (authored +Y = Unity -Z): yaw 180."""
    op = _module('sl_operator', 'operator.py')
    op.set_mode(rig, 'EDIT')
    eb = rig.data.edit_bones
    b = eb.get('PushSocket') or eb.new('PushSocket')
    b.head, b.tail = Vector(PUSH), Vector(PUSH) + Vector((0, 0, 0.1))
    b.align_roll(Vector((0, 1, 0)))
    b.parent, b.use_deform = eb['Root'], False
    op.set_mode(rig, 'OBJECT')
    return op


def unity_frame(rig, name):
    """The bone's node axes in Unity (columns X, Y, Z), as the FBX export (primary bone axis Y, secondary X) and
    Unity's import (x mirrored) give them: a proper rotation in Unity's coordinates."""
    m = (rig.matrix_world @ rig.data.bones[name].matrix_local).to_3x3()
    ax = [Vector(L.to_unity(tuple(m.col[i]), 0)) for i in range(3)]
    return Matrix((-ax[0], ax[1], ax[2])).transposed()


def hand_reach(rig, pa, body):
    """Furthest forward point of the posed body mesh (LOD0, deformed: the fingertips) over the PushWalk cycle, and
    of the hand bones alone (wrist to knuckles).  -> (mesh reach, phase t, height there, hand-bone reach)."""
    import numpy as np
    best, bone_best = (-1.0, 0.0, 0.0), -1.0
    dg = bpy.context.evaluated_depsgraph_get()
    for k in range(CYCLE):
        t = k / CYCLE
        pa.pose(rig, *pa.push_walk(t))
        bpy.context.view_layer.update()
        ev = body.evaluated_get(dg)
        me = ev.to_mesh()
        co = np.empty(len(me.vertices) * 3, np.float32)
        me.vertices.foreach_get('co', co)
        ev.to_mesh_clear()
        co = co.reshape(-1, 3) @ np.array(body.matrix_world.to_3x3()).T + np.array(body.matrix_world.translation)
        i = int(np.argmin(co[:, 1]))
        if -co[i, 1] > best[0]:
            best = (float(-co[i, 1]), t, float(co[i, 2]))
        for side in ('hand_l', 'hand_r'):
            pb = rig.pose.bones[side]
            bone_best = max(bone_best, -(rig.matrix_world @ pb.tail).y)
    return best + (bone_best,)


def bone_head(rig, name):
    return rig.matrix_world @ rig.data.bones[name].head_local


def look(args):
    rig, levels = load_look('M')
    add_push_socket(rig)
    scene = bpy.context.scene
    K.setup_cycles_gpu(scene)
    sockets = {'PushSocket': tuple(bone_head(rig, 'PushSocket')), 'CarrySocket': tuple(bone_head(rig, 'CarrySocket'))}
    lo, hi = L.bounds(levels[0])
    frame = unity_frame(rig, 'PushSocket')
    fwd = frame.col[2]
    yaw = degrees(atan2(fwd.x, fwd.z)) % 360.0
    values = {'push_offset': -sockets['PushSocket'][1], 'push_socket_yaw': yaw}

    # the hands' reach over the PushWalk cycle; the sheet shows the phase of the furthest reach
    pa = _module('sl_people_animations', 'people_animations.py')
    pa.measure_legs(rig)                            # the walk's gait is solved on this rig's legs
    reach, t_max, z_max, wrist = hand_reach(rig, pa, levels[0][0])
    pa.pose(rig, *pa.push_walk(t_max))
    bpy.context.view_layer.update()

    # the cage placed on PushSocket with identity rotation: its kit frame -> its Unity frame -> the socket's frame ->
    # the pusher's authored frame
    lu = _module('sl_load_units', 'load_units.py')
    lu.build_materials()
    cage = lu.build_rollcage()
    kit_to_unity = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))      # turn 180: (x, z, y)
    unity_to_auth = Matrix(((-1, 0, 0, 0), (0, 0, -1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))    # (-x, -z, y)
    place = unity_to_auth @ Matrix.Translation(L.to_unity(PUSH, 0)) @ frame.to_4x4() @ kit_to_unity
    for o in cage.parts:
        o.data.transform(place)
    bpy.context.view_layer.update()
    clo, chi = L.bounds(cage.parts)
    face = float(-chi[1])                                  # the cage's closed face, ahead of the origin
    open_dir = frame @ Vector((0, 0, -1))                  # the cage's open side (its -Z) in the pusher's Unity frame
    info = [f'rest pose: depth {hi[1] - lo[1]:.3f} (front {-lo[1]:.3f} ahead of the origin), width {hi[0] - lo[0]:.3f}',
            f'PushSocket forward (local +Z) in Unity axes ({fwd.x:+.0f}, {fwd.y:+.0f}, {fwd.z:+.0f}), yaw {yaw:.0f} deg; '
            f'a cage placed on it with identity rotation opens towards ({open_dir.x:+.0f}, {open_dir.y:+.0f}, '
            f'{open_dir.z:+.0f}) (the pusher walks +Z)',
            f'cage on PushSocket: {face:.3f} .. {-clo[1]:.3f} ahead, top {chi[2]:.3f}; closed face {face:.3f} ahead '
            f'(PushSocket - half its outer depth {CAGE_HALF:.3f})',
            f'PushWalk reach, max over {CYCLE} phases: fingertips (posed mesh) {reach:.3f} ahead (t {t_max:.2f}, '
            f'{z_max:.3f} high); hand bones {wrist:.3f}',
            f'grip clearance to the closed face: {face - reach:+.3f} m (+ = the hands stop short of the cage)']
    ok = L.check(NAME, {NAME: levels}, sockets, values, info=info)
    if face - reach < 0.0:
        print(f'[cage_pusher] the hands reach {reach - face:.3f} m into the cage: raise PushSocket')
        ok = False
    if not args.no_render:
        both = levels[0] + cage.parts
        extras = [
            dict(name='pushing a RollCage (PushWalk)', loc=(2.6, -3.6, 1.9), target=(0.0, -0.75, 0.85), lens=35,
                 objs=both),
            dict(name='side: hands at the closed face', loc=(3.6, -0.65, 1.05), target=(0.0, -0.65, 0.95), lens=40,
                 objs=both),
            dict(name='from behind', loc=(-1.2, 2.8, 1.9), target=(0.0, -0.5, 0.9), lens=35, objs=both),
            dict(name='open side leading', loc=(-1.8, -3.6, 1.6), target=(0.0, -0.8, 0.9), lens=35, objs=both),
            dict(name='head, vest, hat', loc=(0.55, -1.0, 1.75), target=(0.0, 0.0, 1.5), lens=45),
        ]
        L.contact_sheet(NAME, levels[0], args.out, turn=0, lods=levels[1:], extras=extras, quick=args.quick)
    return ok


def export(args):
    out = args.out or OUT_DIR
    os.makedirs(out, exist_ok=True)
    for look_ in ('M', 'F'):
        rig, levels = load_look(look_)
        op = add_push_socket(rig)
        print(f'[pusher] {look_}: ' + ', '.join(f'{o.name}={K.tri_count(o)}' for lv in levels for o in lv))
        op.export_skinned(rig, os.path.join(out, LOOKS[look_]['fbx'] + '.fbx'))


def main():
    ap = argparse.ArgumentParser()
    args = L.parse(L.add_args(ap))
    t0 = time.time()
    if args.look:
        ok = look(args)
        print(f'[pusher] look done in {time.time() - t0:.1f}s')
        if not ok:
            sys.exit(1)
        return
    export(args)
    print(f'[pusher] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
