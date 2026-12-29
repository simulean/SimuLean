"""
SimuLean kit: the suitcases of suitcases.py standing on their wheels, for the bag a traveller stands beside or wheels
along.  A model placed as an item cannot be tipped in Unity, so the upright pose is a model of its own.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/suitcases_upright.py -- [--out DIR]

It turns the shipped FBX instead of building the bags again: a new build would pack another atlas, and these must keep
the UVs of the texture sets already shipped.  Run it again after every production run of suitcases.py.

Outputs: <Suitcases folder>/Suitcase_{Cabin,Medium,Large}_Upright.fbx (with --out, in DIR); no textures: they use
Suitcases.mat and its colour sets.  The holdall has no wheels and stays lying.

Frame: items in the vehicle frame.  Handle end up, wheels on the floor, pivot at the bottom centre of the body.  The
back (the tubes of the pull handle) looks along Unity +Z, the way of travel: a bag is wheeled behind its owner with its
back to them.  The meshes keep the names they have lying (<Piece>_LOD0/1/2 and the Tag node with its own).
"""

import os
import sys
import argparse
from math import radians

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
from simulean_library import library_dir    # noqa: E402

import bpy                                  # noqa: E402
import numpy as np                          # noqa: E402
from mathutils import Matrix                # noqa: E402
import simulean_kit as K                    # noqa: E402

PIECES = ('Suitcase_Cabin', 'Suitcase_Medium', 'Suitcase_Large')
STAND = Matrix.Rotation(radians(-90), 4, 'X')     # the leading (handle) end, authored -Y, turns up


def load(path):
    """{mesh name: (mesh object, name of its node)} and {node name: world position} of an FBX."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    bpy.context.view_layer.update()
    new = [o for o in bpy.data.objects if o not in before]
    plain = lambda o: K._DUP_SUFFIX.sub('', o.name)
    meshes = {plain(o): (o, plain(o.parent) if o.parent else None) for o in new if o.type == 'MESH'}
    return meshes, {plain(o): o.matrix_world.translation.copy() for o in new if o.type == 'EMPTY'}


def facts(ob, turn=None):
    """World positions, corner normals (both turned by `turn`) and UVs of a mesh, per corner."""
    me = ob.data
    mw = (turn or Matrix()) @ ob.matrix_world
    idx = np.empty(len(me.loops), np.int32)
    me.loops.foreach_get('vertex_index', idx)
    co = np.array([mw @ v.co for v in me.vertices])[idx]
    rot = mw.to_3x3().normalized()
    nor = np.array([rot @ n.vector for n in me.corner_normals])
    uv = np.empty(len(me.loops) * 2, np.float32)
    me.uv_layers[0].data.foreach_get('uv', uv)
    return co, nor, uv.reshape(-1, 2)


def stand(piece, out_dir):
    K.reset_scene()
    meshes, nodes = load(os.path.join(library_dir('Suitcases'), piece + '.fbx'))
    body = np.concatenate([facts(o, STAND)[0] for n, (o, _) in meshes.items() if n == f'{piece}_LOD0'])
    lo, hi = body.min(axis=0), body.max(axis=0)
    M = Matrix.Translation((-(lo[0] + hi[0]) / 2, -(lo[1] + hi[1]) / 2, -lo[2])) @ STAND
    want = {n: facts(o, M) for n, (o, _) in meshes.items()}
    root = K.empty(f'{piece}_Upright', (0, 0, 0))
    tag = K.empty('Tag_Upright', tuple(M @ nodes['Tag']))
    tag.parent = root
    bpy.context.view_layer.update()
    for name, (o, node) in meshes.items():
        world = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = M @ world
        bpy.context.view_layer.update()
        K.bake_into(o, tag if node == 'Tag' else root)
    for e in [e for e in bpy.data.objects if e.type == 'EMPTY' and e not in (root, tag)]:
        bpy.data.objects.remove(e, do_unlink=True)
    tag.name = 'Tag'
    bpy.context.view_layer.update()
    path = os.path.join(out_dir, piece + '_Upright.fbx')
    K.export_fbx(root, path)

    K.reset_scene()
    got, nodes = load(path)
    assert set(got) == set(want), (piece, sorted(got), sorted(want))
    worst = [0.0, 0.0, 0.0]
    for n, (o, _) in got.items():
        for i, (a, b) in enumerate(zip(facts(o), want[n])):
            worst[i] = max(worst[i], float(np.abs(a - b).max()))
    size = hi - lo
    print(f'[suitcases upright] {piece}_Upright: {size[0]:.3f} x {size[1]:.3f} x {size[2]:.3f} m (w x d x h), tris '
          f'{ {n: K.tri_count(o) for n, (o, _) in got.items()} }, nodes {sorted(nodes)}; against the lying model: '
          f'position {worst[0] * 1000:.3f} mm, normal {worst[1]:.4f}, uv {worst[2]:.6f}')
    if worst[0] > 1e-4 or worst[1] > 0.02 or worst[2] > 1e-5:
        sys.exit(f'[suitcases upright] {piece}: the exported mesh is not the lying one turned')


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', default=None, help='write into this folder instead of the Suitcases folder')
    args = ap.parse_args(argv)
    for piece in PIECES:
        stand(piece, args.out or library_dir('Suitcases'))


if __name__ == '__main__':
    main()
