"""
Re-export pieces of a built kit from its Tools/Blender/build/<Kit>.blend without rebuilding or re-baking: for a fix in
the export itself (simulean_kit.export_fbx), e.g. node names.  The .blend must be the one saved by the kit's last
production run (the shipped FBX and textures came from it): compare the printed nodes and triangles, and the new
FBX's size, with the shipped one before keeping the result.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/reexport_kit.py -- --blend <path to Kit.blend>
            --folder <Models folder name> --pieces A,B,C [--turn 180]
            [--socket Piece:Name:x,y,z[:Parent]] ... [--rename Piece:Old:New] ... [--pivot Piece:Node:x,y,z] ...

Each piece is the root empty of that name in the .blend (the kit's rig); it is written to
Assets/SimuLean.Unity/Art/Models/<folder>/<piece>.fbx with the script's export turn: 0 for the simulean_modular kits
(their meshes are already in the export frame, rotate_to_export) -- the default --, 180 for the station scripts
(station_parts.STATION_TURN: PaintTunnel, PaintBooth and the other station_main models).  The .blend is not saved.

A node added to the asset script's contract (an empty: a socket or a path point) or a renamed one needs no bake
either: --socket adds an empty Name under Parent (default the piece's root) at x, y, z in the .blend's frame (the
frame the printed nodes are in: a kit's meshes are already turned for the export, so a Unity point (x, y, z) is
(-x, -z, y) there; a station's .blend is in its authored frame), and --rename renames a node of the piece.  --pivot
moves a node's pivot to x, y, z (the same frame) and leaves its meshes and the nodes under it where they are (a
translating part's pivot put at its carry point).  Make the same change in the asset script, so its next production
run writes the same nodes.
"""

import argparse
import os
import sys

KIT = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, KIT)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
import simulean_kit as K                    # noqa: E402
from mathutils import Matrix                # noqa: E402

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--blend', required=True)
    ap.add_argument('--folder', required=True)
    ap.add_argument('--pieces', required=True)
    ap.add_argument('--turn', type=float, default=0.0, help='the export turn the asset script uses (0 kits, 180 '
                                                            'station scripts)')
    ap.add_argument('--socket', action='append', default=[], help='Piece:Name:x,y,z[:Parent] -- add an empty')
    ap.add_argument('--rename', action='append', default=[], help='Piece:Old:New -- rename a node')
    ap.add_argument('--pivot', action='append', default=[], help='Piece:Node:x,y,z -- move a node\'s pivot, its '
                                                                 'meshes and children staying where they are')
    args = ap.parse_args(argv)
    bpy.ops.wm.open_mainfile(filepath=args.blend)
    out = library_dir(args.folder)
    pieces = args.pieces.split(',')
    for spec in args.socket + args.rename + args.pivot:
        if spec.split(':')[0] not in pieces:
            sys.exit(f'[reexport] {spec!r} names no piece of --pieces')
    for name in pieces:
        root = bpy.data.objects.get(name)
        if root is None or root.parent is not None:
            sys.exit(f'[reexport] no root empty {name!r} in {args.blend}')
        edit_nodes(root, args)
        nodes = sorted(K._DUP_SUFFIX.sub('', o.name) for o in root.children_recursive)
        tris = sum(K.tri_count(o) for o in root.children_recursive if o.type == 'MESH')
        print(f'[reexport] {name}: {tris} tris; nodes {", ".join(nodes)}')
        K.export_fbx(root, os.path.join(out, name + '.fbx'), turn=args.turn)


def node(root, name):
    """The node of the piece whose name without Blender's duplicate suffix is `name`."""
    found = [o for o in [root] + list(root.children_recursive) if K._DUP_SUFFIX.sub('', o.name) == name]
    if len(found) != 1:
        sys.exit(f'[reexport] {root.name}: {len(found)} nodes named {name!r}')
    return found[0]


def edit_nodes(root, args):
    """Apply the --rename, --pivot and --socket edits that name this piece."""
    for spec in args.rename:
        piece, old, new = spec.split(':')
        if piece == root.name:
            node(root, old).name = new
    for spec in args.pivot:
        piece, name, xyz = spec.split(':')
        if piece != root.name:
            continue
        n = node(root, name)
        kept = [(c, c.matrix_world.copy()) for c in n.children]
        n.matrix_world = Matrix.Translation(tuple(float(v) for v in xyz.split(','))) @ n.matrix_world.to_3x3().to_4x4()
        bpy.context.view_layer.update()
        for c, world in kept:
            c.matrix_world = world
        bpy.context.view_layer.update()
    for spec in args.socket:
        piece, name, xyz, *parent = spec.split(':')
        if piece != root.name:
            continue
        par = node(root, parent[0]) if parent else root
        e = bpy.data.objects.new(name, None)
        e.empty_display_size = 0.2
        for c in root.users_collection:
            c.objects.link(e)
        e.parent = par
        e.matrix_world = Matrix.Translation(tuple(float(v) for v in xyz.split(',')))


if __name__ == '__main__':
    main()
