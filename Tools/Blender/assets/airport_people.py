"""
SimuLean asset: airport people -- three travellers and the terminal's staff, each in a male and a female look, built
like the operator (operator.py: MPFB 2 / MakeHuman CC0 assets, the "game_engine" rig, 1.74 m, the same bone contract),
so the same views and clips walk, carry and seat them and the look is a field of the member (OperatorAppearance).

    TravellerCasual    M: open coat over a striped shirt, jeans        F: burgundy jumper, jeans
    TravellerBusiness  M: charcoal suit and tie                          F: striped blouse, pencil skirt
    TravellerSummer    M: mustard T-shirt, beige bermudas                F: turquoise T-shirt, white shorts
    CheckInAgent       royal-blue suit, coral tie (M) or neck scarf (F)
    SecurityOfficer    pale-blue shirt, dark trousers, epaulettes, blue search gloves

The baggage handler is the operator without its hard hat (overalls, hi-vis vest), not a look of this family.

The clothes are MakeHuman's; every printed top is re-coloured, so no print or mark is left.  The scarf and epaulettes
are ours.  No look wears a hat: the Helmet bone is there (the contract) with nothing on it.

Requirements as operator.py (Blender 5.x + MPFB with the makehuman_system_assets pack).  Run WITHOUT --factory-startup:
    blender -b -P Tools/Blender/assets/airport_people.py -- [--bake 4096] [--save 2048] [--quick] [--cpu] [--out DIR]
    ... -- --look [--only TravellerCasual,...]    no bake: sheets of the looks, standing and walking
    ... -- --check                                compare the written FBX with the operator's (bones, height, triangles)

Outputs (one folder, one atlas: a kit -- each FBX uses the folder's material AirportPeople.mat)
    <Airport pack>/Art/Models/AirportPeople/<Look>.fbx, <Look>_Female.fbx
    <Airport pack>/Art/Models/AirportPeople/AirportPeople_{Albedo(RGBA),MetallicSmoothness,Normal,Occlusion,Emission}.png
    Tools/Blender/build/AirportPeople.blend and the preview sheets in Tools/Blender/build/preview (with --out, all in DIR)

Each FBX: a skinned mesh <Stem>_LOD0/1/2 on the armature with the operator's bone names.  Frame as the operator:
front = -Y (Unity +Z), origin on the floor between the feet.
"""

import os
import sys
import argparse
import time
from math import pi, radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import bpy                                  # noqa: E402
import bmesh                                # noqa: E402
from mathutils import Vector                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
from simulean_kit import Part, finish       # noqa: E402
from simulean_library import library_dir, pack_root  # noqa: E402
import hospital_people as HP                # noqa: E402
import people_animations as PA              # noqa: E402

OP = HP.OP                                  # the operator module, shared so there is one MATS and one TEXEL
MATS = OP.MATS
FOLDER = 'AirportPeople'
BUILD_DIR = os.path.join(KIT, 'build')

# Clothes: the region of each connected piece of the suit, most faces first
PIECES = {
    'male_elegantsuit01': ('top', 'legs'),
    'female_elegantsuit01': ('top', 'legs'),
    'male_casualsuit01': ('top',),
    'male_casualsuit02': ('top', 'legs'),
    'male_casualsuit05': ('top', 'legs', 'shirt', 'top'),
    'male_casualsuit06': ('top', 'legs'),
    'female_casualsuit02': ('legs', 'top', 'legs'),
}
# ... and the regions told apart only by where they lie in the suit's own UVs: (u0, v0, u1, v1), region
UV_REGIONS = {
    'male_elegantsuit01': (((0.350, 0.81, 0.42, 1.0), 'collar'), ((0.42, 0.885, 0.445, 1.0), 'collar'),
                           ((0.445, 0.90, 0.50, 1.0), 'collar'), ((0.315, 0.53, 0.355, 0.90), 'cuffs'),
                           ((0.355, 0.53, 0.386, 0.80), 'cuffs')),
    'male_casualsuit01': (((0.355, 0.0, 0.715, 1.0), 'legs'),),
}
# LOD0 triangles kept of the heavy pieces, so that no look costs more than the hospital people
RATIO = {'male_elegantsuit01': 0.29, 'male_casualsuit01': 0.25, 'male_casualsuit05': 0.55, 'female_elegantsuit01': 0.8,
         'male_casualsuit02': 0.75, 'male_casualsuit06': 0.5, 'female_casualsuit02': 0.6}

ROYAL, CORAL = (0.016, 0.050, 0.19), (0.62, 0.075, 0.045)
WHITE = (0.70, 0.71, 0.71)
NIGHT, PALE = (0.012, 0.016, 0.030), (0.40, 0.55, 0.74)
AGENT = {'top': ('tint', ROYAL), 'legs': ('tint', ROYAL), 'collar': ('tie', CORAL), 'cuffs': ('flat', WHITE)}
OFFICER = {'top': ('flat', PALE), 'legs': ('flat', NIGHT)}

PEOPLE = {
    # human: as operator.LOOKS; suit, dye: per region (absent = the asset's own texture); shoes, shoe: their dye;
    # socks=False removes them and leaves the legs bare; hair: its dye; hem: height (m) the trousers are cut at
    ('TravellerCasual', 'M'): dict(
        human=dict(gender=1.0, cupsize=0.5, skin='young_caucasian_male2', brows='eyebrow002', hair='short01',
                   proxy='male1591'),
        hair=('tint', (0.12, 0.060, 0.028)), suit='male_casualsuit05', dye={'top': ('tint', (0.045, 0.085, 0.050))}, shoes='shoes01'),
    ('TravellerCasual', 'F'): dict(
        human=dict(gender=0.0, cupsize=0.45, skin='young_caucasian_female2', brows='eyebrow010', hair='long01',
                   proxy='female1605'),
        suit='male_casualsuit02', dye={'top': ('flat', (0.26, 0.018, 0.045))}, shoes='shoes02',
        shoe=('tint', (0.62, 0.61, 0.58))),
    ('TravellerBusiness', 'M'): dict(
        human=dict(gender=1.0, cupsize=0.5, age=0.6, skin='middleage_african_male', brows='eyebrow003', hair='short01',
                   proxy='male1591'),
        suit='male_elegantsuit01', dye={}, shoes='shoes04'),
    ('TravellerBusiness', 'F'): dict(
        human=dict(gender=0.0, cupsize=0.45, age=0.6, skin='middleage_caucasian_female', brows='eyebrow009',
                   hair='bob02', proxy='female1605'),
        hair=('tint', (0.36, 0.20, 0.085)), suit='female_elegantsuit01', dye={}, shoes='shoes04', socks=False),
    ('TravellerSummer', 'M'): dict(
        human=dict(gender=1.0, cupsize=0.5, age=0.62, weight=0.62, skin='middleage_caucasian_male', brows='eyebrow001',
                   hair='short01', proxy='male1591'),
        hair=('tint', (0.20, 0.115, 0.050)), suit='male_casualsuit06', dye={'top': ('flat', (0.72, 0.36, 0.035)), 'legs': ('tint', (0.42, 0.33, 0.21))},
        hem=0.50, shoes='shoes02', shoe=('tint', (0.035, 0.06, 0.13)), socks=False),
    ('TravellerSummer', 'F'): dict(
        human=dict(gender=0.0, cupsize=0.45, skin='young_african_female', brows='eyebrow009', hair='braid01',
                   proxy='female1605'),
        suit='female_casualsuit02', dye={'top': ('flat', (0.03, 0.42, 0.42)), 'legs': ('tint', (0.68, 0.66, 0.60))},
        shoes='shoes02', shoe=('tint', (0.62, 0.61, 0.58)), socks=False),
    ('CheckInAgent', 'M'): dict(
        human=dict(gender=1.0, cupsize=0.5, skin='young_asian_male', brows='eyebrow001', hair='short01',
                   proxy='male1591'),
        hair=('tint', (0.012, 0.010, 0.010)), suit='male_elegantsuit01', dye=AGENT, shoes='shoes04'),
    ('CheckInAgent', 'F'): dict(
        human=dict(gender=0.0, cupsize=0.45, skin='young_caucasian_female', brows='eyebrow010', hair='ponytail01',
                   proxy='female1605'),
        suit='male_elegantsuit01', dye={**AGENT, 'collar': ('tie', WHITE)}, shoes='shoes04', scarf=True),
    ('SecurityOfficer', 'M'): dict(
        human=dict(gender=1.0, cupsize=0.5, skin='young_african_male', brows='eyebrow003', hair='short01',
                   proxy='male1591'),
        suit='male_casualsuit01', dye=OFFICER, shoes='shoes03', officer=True),
    ('SecurityOfficer', 'F'): dict(
        human=dict(gender=0.0, cupsize=0.45, skin='middleage_asian_female', brows='eyebrow010', hair='ponytail01',
                   proxy='female1605'),
        hair=('tint', (0.018, 0.013, 0.011)), suit='male_casualsuit01', dye=OFFICER, shoes='shoes03', officer=True),
}
SHORT_SLEEVES = ('male_casualsuit06', 'female_casualsuit02')
SOCK_FACES = 126          # each sock is a piece of this many faces in MakeHuman's shoes
SOCK_TOP = 0.15           # m: a full sock comes through the calf of the trousers at every step
BROW_PROUD = 0.002        # m the eyebrows stand before the skin
BROW_ALPHA = 0.35         # the eyebrow's drawing kept: mean alpha of a face
BROW_UV = 'brow_drawing'
HEM_KEEP = 0.07           # m of leg kept inside an open hem: without it the hem shows a hollow leg
TEXEL = (('body', 1.5), ('hair', 1.0), ('suit', 1.0), ('boots', 0.4), ('eyes', 0.6), ('brows', 0.5), ('scarf', 0.4),
         ('gear', 0.3))
OWN = ('_scarf', '_gear')


def build_materials():
    OP.build_materials()
    MATS.update({
        'Scarf': M.plastic('Scarf', color=CORAL, rough=0.55, grain=0.1),
        'Epaulette': M.plastic('Epaulette', color=NIGHT, rough=0.8, grain=0.15),
        'EpauletteBar': M.plastic('EpauletteBar', color=(0.62, 0.63, 0.65), rough=0.5),
        'Glove': M.plastic('Glove', color=(0.045, 0.20, 0.52), rough=0.45),
    })
    for m in MATS.values():
        m.use_fake_user = True


# =============================================================================
# Clothes: dyes per region, hems, socks
# =============================================================================

def dye_material(mat, how, colour):
    """Re-colour an imported material.  flat: one colour (a print disappears, the folds stay in the normal map);
    tint: the colour times the texture's shading, so seams and wear stay; tie: the bluish texels of a white collar, the dark
    ones round it going to the suit's blue."""
    nt = mat.node_tree
    inp = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED').inputs['Base Color']
    src = inp.links[0].from_socket if inp.is_linked else None
    if how == 'flat' or src is None:
        for link in list(inp.links):
            nt.links.remove(link)
        inp.default_value = (*colour, 1.0)
        return
    image = next(n.image for n in nt.nodes if n.type == 'TEX_IMAGE' and n.image is not None)
    lum = nt.nodes.new('ShaderNodeRGBToBW')
    nt.links.new(src, lum.inputs[0])
    ramp = nt.nodes.new('ShaderNodeMapRange')
    nt.links.new(lum.outputs[0], ramp.inputs['Value'])
    mix = nt.nodes.new('ShaderNodeMix')
    mix.data_type = 'RGBA'
    nt.links.new(ramp.outputs[0], mix.inputs['Factor'])
    if how == 'tie':
        ramp.inputs['From Min'].default_value, ramp.inputs['From Max'].default_value = 0.03, 0.25
        mix.inputs['A'].default_value, mix.inputs['B'].default_value = (*ROYAL, 1.0), (*WHITE, 1.0)
        sep = nt.nodes.new('ShaderNodeSeparateColor')
        nt.links.new(src, sep.inputs[0])
        blue = nt.nodes.new('ShaderNodeMath')
        blue.operation = 'SUBTRACT'
        nt.links.new(sep.outputs[2], blue.inputs[0])
        nt.links.new(sep.outputs[0], blue.inputs[1])
        is_tie = nt.nodes.new('ShaderNodeMapRange')
        is_tie.inputs['From Min'].default_value, is_tie.inputs['From Max'].default_value = 0.008, 0.022
        nt.links.new(blue.outputs[0], is_tie.inputs['Value'])
        tie = nt.nodes.new('ShaderNodeMix')
        tie.data_type = 'RGBA'
        nt.links.new(is_tie.outputs[0], tie.inputs['Factor'])
        nt.links.new(mix.outputs['Result'], tie.inputs['A'])
        tie.inputs['B'].default_value = (*colour, 1.0)
        mix = tie
    else:
        mean = mean_luminance(image)
        ramp.inputs['From Min'].default_value, ramp.inputs['From Max'].default_value = 0.3 * mean, 2.0 * mean
        mix.inputs['A'].default_value = (*(c * 0.6 for c in colour), 1.0)
        mix.inputs['B'].default_value = (*(min(0.85, c * 1.5) for c in colour), 1.0)
    nt.links.new(mix.outputs['Result'], inp)


def mean_luminance(image):
    """Mean linear luminance of a texture's texels that are neither background black nor white."""
    import numpy as np
    px = np.empty(len(image.pixels), np.float32)
    image.pixels.foreach_get(px)
    px = px.reshape(-1, image.channels)[::97, :3]
    lum = (px ** 2.2) @ np.array([0.2126, 0.7152, 0.0722], np.float32)
    live = lum[(lum > 0.004) & (lum < 0.55)]
    return float(live.mean()) if len(live) else 0.2


def pieces(ob):
    """The connected pieces of a mesh as lists of face indices, most faces first."""
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    seen, out = set(), []
    for f in bm.faces:
        if f.index in seen:
            continue
        seen.add(f.index)
        todo, piece = [f], []
        while todo:
            g = todo.pop()
            piece.append(g.index)
            for v in g.verts:
                for h in v.link_faces:
                    if h.index not in seen:
                        seen.add(h.index)
                        todo.append(h)
        out.append(piece)
    bm.free()
    return sorted(out, key=len, reverse=True)


def regions_of(suit, name):
    """Region name per face of a suit (PIECES, then UV_REGIONS)."""
    me = suit.data
    out = ['top'] * len(me.polygons)
    for faces, region in zip(pieces(suit), PIECES[name]):
        for i in faces:
            out[i] = region
    uv = me.uv_layers.active.data
    for (u0, v0, u1, v1), region in UV_REGIONS.get(name, ()):
        for p in me.polygons:
            c = sum((uv[i].uv for i in p.loop_indices), Vector((0, 0))) / p.loop_total
            if u0 <= c.x <= u1 and v0 <= c.y <= v1:
                out[p.index] = region
    return out


def dress(name, dyes):
    """A dye(suit) for operator.build_human: one material per region, each with its own colour."""
    def dye(suit):
        regions = regions_of(suit, name)
        source = suit.material_slots[0].material
        slots = {}
        suit.data.materials.clear()
        for region in sorted(set(regions)):
            m = source.copy()
            m.name = f'{suit.name}_{region}'
            if region in dyes:
                dye_material(m, *dyes[region])
            slots[region] = len(suit.data.materials)
            suit.data.materials.append(m)
        for p in suit.data.polygons:
            p.material_index = slots[regions[p.index]]
    return dye


def delete_faces(ob, dead):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    mw = ob.matrix_world
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if dead(f.index, mw @ f.calc_center_median())], context='FACES')
    bm.to_mesh(ob.data)
    bm.free()


def cut_hem(suit, z):
    """Cut the clothes level at height z (long trousers become bermudas)."""
    bm = bmesh.new()
    bm.from_mesh(suit.data)
    inv = suit.matrix_world.inverted()
    co = inv @ Vector((0, 0, z))
    no = (suit.matrix_world.to_3x3().transposed() @ Vector((0, 0, 1))).normalized()
    bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=co, plane_no=no, clear_inner=True)
    bm.to_mesh(suit.data)
    bm.free()


def hide_body(rig, body, suit, boots, spec):
    """operator.hide_covered up to the chest, then what a collar needs: the neck stays unless clothes stand before it
    (deleting all that is near a collar left a hole round the throat).  Limbs the clothes cover whole go whatever the
    gap, so nothing shows through an armhole or a sole; bare legs stay a little way up inside an open hem."""
    bare_legs = not spec.get('socks', True)
    mw = body.matrix_world
    neck = rig.matrix_world @ rig.data.bones['neck_01'].head_local
    collar = neck.z - 0.20                          # below the deepest open neck
    cover = suit
    if bare_legs:
        cover = suit.copy()
        cover.data = suit.data.copy()
        bpy.context.scene.collection.objects.link(cover)
        hem = min((suit.matrix_world @ v.co).z for v in suit.data.vertices) + HEM_KEEP
        delete_faces(cover, lambda i, c: c.z < hem)
    OP.hide_covered(body, [cover, boots], zmax=collar)
    if bare_legs:
        bpy.data.objects.remove(cover, do_unlink=True)

    tree = OP.bvh_of([suit])
    gone = ['pelvis', 'spine_01', 'spine_02']
    gone += [] if spec['suit'] in SHORT_SLEEVES else ['upperarm_l', 'upperarm_r']
    gone += [] if bare_legs else ['thigh_l', 'thigh_r', 'calf_l', 'calf_r']
    gone = {body.vertex_groups[n].index for n in gone if n in body.vertex_groups}
    main = [max(v.groups, key=lambda g: g.weight).group if v.groups else -1 for v in body.data.vertices]
    sole = 0.055 if bare_legs else 0.25
    dead = set()
    for p in body.data.polygons:
        vs = [mw @ body.data.vertices[i].co for i in p.vertices]
        c = sum(vs, Vector()) / len(vs)
        n = (mw.to_3x3() @ p.normal).normalized()
        if c.z < sole:
            dead.add(p.index)
        elif c.z < collar:
            if all(main[i] in gone for i in p.vertices):
                dead.add(p.index)
        else:
            behind = all(tree.ray_cast(c.lerp(v, 0.9) - n * 0.002, n, 0.08)[0] is not None for v in vs)
            far = (Vector((c.x, c.y - neck.y))).length > 0.10 and tree.find_nearest(c, 0.025)[0] is not None
            if behind or (far and c.z < neck.z + 0.03):
                dead.add(p.index)
    delete_faces(body, lambda i, c: i in dead)


def keep_brow_drawing(brows):
    """Remember where each corner of the eyebrows lies on their own drawing (the atlas replaces those UVs)."""
    image = next(n.image for s in brows.material_slots for n in s.material.node_tree.nodes
                 if n.type == 'TEX_IMAGE' and n.image is not None and n.image.channels == 4)
    uv = brows.data.uv_layers.active.data
    drawn = brows.data.attributes.new(BROW_UV, 'FLOAT_VECTOR', 'CORNER').data
    for a, b in zip(drawn, uv):
        a.vector = (b.uv.x, b.uv.y, 0.0)
    return pixels_of(image)


def pixels_of(image):
    import numpy as np
    px = np.empty(len(image.pixels), np.float32)
    image.pixels.foreach_get(px)
    return px.reshape(image.size[1], image.size[0], image.channels)


def alpha_at(px, u, v):
    h, w = px.shape[:2]
    return float(px[min(h - 1, max(0, int(v * h))), min(w - 1, max(0, int(u * w))), 3])


def shape_brows(brows, drawing, body, hair, albedo):
    """Eyebrows as cut-out geometry in the hair's colour, a little proud of the skin.  An atlas shared by ten people
    leaves an eyebrow some fifteen texels: cut out by their alpha only specks of it stayed."""
    colour = hair_texel(hair, albedo)
    bm = bmesh.new()
    bm.from_mesh(brows.data)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=1, use_grid_fill=True)
    at, uv = bm.loops.layers.float_vector[BROW_UV], bm.loops.layers.uv.active
    bare = []
    for f in bm.faces:
        c = sum((l[at] for l in f.loops), Vector()) / len(f.loops)
        points = [c] + [c.lerp(l[at], 0.6) for l in f.loops]
        if sum(alpha_at(drawing, p.x, p.y) for p in points) / len(points) < BROW_ALPHA:
            bare.append(f)
        for l in f.loops:
            l[uv].uv = colour
    bmesh.ops.delete(bm, geom=bare, context='FACES')
    tree = OP.bvh_of([body])
    mw = brows.matrix_world
    inv = mw.inverted()
    for v in bm.verts:
        p = mw @ v.co
        skin = tree.ray_cast(Vector((p.x, p.y - 0.2, p.z)), Vector((0, 1, 0)), 0.4)[0]
        if skin is not None and p.y > skin.y - BROW_PROUD:
            v.co = inv @ Vector((p.x, skin.y - BROW_PROUD, p.z))
    left = len(bm.faces)
    bm.to_mesh(brows.data)
    bm.free()
    if not left:
        raise RuntimeError(f'{brows.name}: nothing left of the eyebrows')


def hair_texel(hair, albedo):
    """The atlas point of a hair texel of middling brightness, opaque with all round it."""
    size, r = albedo.shape[0], 3
    found = []
    for p in hair.data.polygons:
        c = sum((hair.data.uv_layers['Atlas'].data[i].uv for i in p.loop_indices), Vector((0, 0))) / p.loop_total
        x, y = int(c.x * size), int(c.y * size)
        near = albedo[max(0, y - r):y + r + 1, max(0, x - r):x + r + 1]
        if near.size and near[..., 3].min() > 0.95:
            found.append((float(near[..., :3].mean()), (c.x, c.y)))
    if not found:
        raise RuntimeError(f'{hair.name}: no opaque texel for the eyebrows')
    return sorted(found)[len(found) // 2][1]


# =============================================================================
# Our own pieces: neck scarf, epaulettes, gloves
# =============================================================================

def skinned(p, body, rig, name):
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    OP.transfer_weights(body, ob)
    ob.parent = rig
    ob.modifiers.new('Armature', 'ARMATURE').object = rig
    ob.name = name
    return ob


def on_front(tree, x, z, cy, off):
    """The point of the clothes' front at (x, z), `off` proud of it."""
    hit = tree.ray_cast(Vector((x, cy - 0.6, z)), Vector((0, 1, 0)), 1.0)[0]
    return Vector((x, (hit.y if hit is not None else cy - 0.10) - off, z))


def ribbon(p, tree, cy, rows, mat, off=0.004, thick=0.004):
    """A flat strip lying on the clothes' front: rows of (x centre, z, half width), top to bottom."""
    rings = []
    for x, z, w in rows:
        a, c, b = (on_front(tree, x + s * w, z, cy, off) for s in (-1, 0, 1))
        y = min(a.y, b.y, c.y)                          # the strip bridges the hollows, it does not sink in them
        a.y, b.y, c.y = (a.y + y) / 2, (b.y + y) / 2, y
        rings.append([a, c - Vector((0, thick, 0)), b, c + Vector((0, thick, 0))])
    p.loft(rings, mat, cap0=True, cap1=True)


def build_scarf(suit, body, rig):
    """A short uniform scarf: a rolled band round the neck, a knot at the front and two tails on the chest."""
    tree = OP.bvh_of([suit, body])
    mw = rig.matrix_world
    neck = mw @ rig.data.bones['neck_01'].head_local
    head = mw @ rig.data.bones['head'].head_local
    axis = [neck.lerp(head, t) for t in (0.0, 0.18, 0.38)]
    rings = HP.limb_rings(tree, axis, n=16, off=0.012, reach=0.14)
    middle = sum(rings[1], Vector()) / 16
    rings[1] = [v + (v - middle).normalized() * 0.006 for v in rings[1]]     # a roll, not a tube
    front = min(rings[0], key=lambda v: v.y)
    p = Part('Scarf')
    p.loft(rings, 'Scarf', cap0=False, cap1=False)
    p.sphere((front.x, front.y - 0.006, front.z + 0.004), 0.020, 'Scarf', u=10, v=6, scale=(1.1, 0.7, 0.9))
    for s, drop in ((-1, 0.15), (1, 0.12)):
        z = front.z - 0.004
        ribbon(p, tree, neck.y, [(s * 0.008, z, 0.008), (s * 0.022, z - drop * 0.5, 0.020),
                                 (s * 0.034, z - drop, 0.026)], 'Scarf', off=0.007)
    return skinned(p, body, rig, 'scarf')


def build_gear(suit, body, rig):
    """The officer's epaulettes (a dark slide with one plain bar on each shoulder)."""
    tree = OP.bvh_of([suit])
    mw = rig.matrix_world
    neck = mw @ rig.data.bones['neck_01'].head_local
    p = Part('Gear')
    for side in ('l', 'r'):
        sh = mw @ rig.data.bones[f'upperarm_{side}'].head_local
        s = 1.0 if sh.x > 0 else -1.0

        def height(x, y):
            hit = tree.ray_cast(Vector((x, y, neck.z + 0.25)), Vector((0, 0, -1)), 0.5)[0]
            return hit.z if hit is not None else sh.z + 0.04

        def strip(t0, t1, half, off, mat):
            rings = []
            for i in range(5):
                x = s * (0.075 + (abs(sh.x) - 0.075) * (t0 + (t1 - t0) * i / 4))
                # the highest fold under each edge: the strip lies on the folds instead of sinking between them
                near = [max(height(x + dx, sh.y + y) for dx in (-0.012, 0, 0.012) for y in ys)
                        for ys in ((-half, -half / 2, 0), (0, half / 2, half))]
                rings.append([Vector((x, sh.y - half, near[0] - 0.008)), Vector((x, sh.y - half, near[0] + off)),
                              Vector((x, sh.y + half, near[1] + off)), Vector((x, sh.y + half, near[1] - 0.008))])
            p.loft(rings, mat, cap0=True, cap1=True)
        strip(0.10, 0.95, 0.024, 0.006, 'Epaulette')
        strip(0.66, 0.78, 0.0245, 0.0085, 'EpauletteBar')
    return skinned(p, body, rig, 'gear')


def put_on_gloves(body):
    """The hands in search gloves: their faces take the glove's material, a millimetre proud of the skin."""
    hands = {g.index for g in body.vertex_groups
             if g.name.startswith(('hand_', 'thumb_', 'index_', 'middle_', 'ring_', 'pinky_'))}
    me = body.data
    inside = [sum(g.weight for g in v.groups if g.group in hands) > 0.5 for v in me.vertices]
    me.materials.append(MATS['Glove'])
    slot = len(me.materials) - 1
    for p in me.polygons:
        if all(inside[i] for i in p.vertices):
            p.material_index = slot
    k = 0.0015 / body.matrix_world.to_scale().x
    shift = [v.normal * k if inside[v.index] else None for v in me.vertices]
    for v, d in zip(me.vertices, shift):
        if d is not None:
            v.co += d


# =============================================================================
# Build
# =============================================================================

DRAWINGS = {}             # the eyebrows' own drawing by look (pixels)


def build_person(role, look):
    spec = PEOPLE[(role, look)]
    fbx, stem = HP.names(role, look)
    cfg = dict(spec['human'], fbx=fbx, stem=stem)
    rig, parts = OP.build_human(cfg, stem, suit=spec['suit'], boots=spec['shoes'],
                                dye=dress(spec['suit'], spec['dye']))
    DRAWINGS[(role, look)] = keep_brow_drawing(parts['brows'])
    if 'shoe' in spec:
        for s in parts['boots'].material_slots:
            dye_material(s.material, *spec['shoe'])
    if 'hair' in spec:
        for m in parts['hair'].material_slots:
            dye_material(m.material, *spec['hair'])
    socks = {i for piece in pieces(parts['boots']) if len(piece) == SOCK_FACES for i in piece}
    top = SOCK_TOP if spec.get('socks', True) else 0.0
    delete_faces(parts['boots'], lambda i, c: i in socks and c.z > top)
    if 'hem' in spec:
        cut_hem(parts['suit'], spec['hem'])
    if spec.get('scarf'):                               # built first: they take the whole body's weights
        parts['scarf'] = build_scarf(parts['suit'], parts['body'], rig)
    if spec.get('officer'):
        parts['gear'] = build_gear(parts['suit'], parts['suit'], rig)
        put_on_gloves(parts['body'])
    hide_body(rig, parts['body'], parts['suit'], parts['boots'], spec)
    for k in ('scarf', 'gear'):
        if k in parts:
            parts[k].name = f'{stem}_{k}'
    OP.arms_down(rig, list(parts.values()))
    head = rig.matrix_world @ rig.data.bones['head'].head_local
    OP.contract_bones(rig, list(parts.values()), (0.0, head.y, head.z + 0.08))
    return rig, parts


# =============================================================================
# Sheets and checks
# =============================================================================

def copy_figure(rig):
    new = rig.copy()
    new.data = rig.data.copy()
    bpy.context.scene.collection.objects.link(new)
    for c in [c for c in rig.children_recursive if c.type == 'MESH' and not c.hide_render]:
        n = c.copy()
        bpy.context.scene.collection.objects.link(n)
        n.parent, n.matrix_parent_inverse = new, c.matrix_parent_inverse.copy()
        for md in n.modifiers:
            if md.type == 'ARMATURE':
                md.object = new
    return new


STAND = (('front', None, 0), ('side', None, 90), ('back', None, 180))
WALK = (('walk front', 0.04, 20), ('walk side', 0.04, 90), ('walk back', 0.54, 200))


def sheet(figs, path, views=STAND, px=330, cell=(1.0, 2.0)):
    """Render figs [(label, rig)] as columns and `views` (name, walk phase or None, turn in degrees) as rows."""
    scene = bpy.context.scene
    before = set(bpy.data.objects)
    hidden = [(o, o.hide_render) for o in bpy.data.objects]
    w, h = cell
    copies = []
    for c, (label, rig) in enumerate(figs):
        for r, (_, phase, turn) in enumerate(views):
            fig = copy_figure(rig)
            fig.location = ((c - (len(figs) - 1) / 2) * w, 0.0, -r * h)
            fig.rotation_euler.z = radians(turn)
            if phase is not None:
                bpy.context.view_layer.update()
                PA.measure_legs(fig)
                PA.pose(fig, *PA.walk(phase))
            copies.append(fig)
        cu = bpy.data.curves.new('label', 'FONT')
        cu.body, cu.size, cu.align_x = label, 0.075, 'CENTER'
        ob = bpy.data.objects.new('label', cu)
        ink = bpy.data.materials.get('SheetInk') or bpy.data.materials.new('SheetInk')
        ink.diffuse_color = (0.02, 0.02, 0.02, 1)
        ink.use_nodes = True
        ink.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (0.02, 0.02, 0.02, 1)
        cu.materials.append(ink)
        scene.collection.objects.link(ob)
        ob.location, ob.rotation_euler.x = ((c - (len(figs) - 1) / 2) * w, -0.6, 1.83), radians(90)
    for o, _ in hidden:
        o.hide_render = True
    cam_d = bpy.data.cameras.new('sheet')
    cam_d.type = 'ORTHO'
    width, height = len(figs) * w, len(views) * h
    cam_d.ortho_scale = max(width, height)
    cam = bpy.data.objects.new('sheet', cam_d)
    scene.collection.objects.link(cam)
    cam.location, cam.rotation_euler = (0.0, -14.0, 1.94 - height / 2), (radians(90), 0, 0)
    scene.camera = cam
    for rot, energy in (((50, 0, -25), 1.9), ((70, 0, 40), 0.9)):
        ld = bpy.data.lights.new('sun', 'SUN')
        ld.energy = energy
        lo = bpy.data.objects.new('sun', ld)
        lo.rotation_euler = [radians(a) for a in rot]
        scene.collection.objects.link(lo)
    world = bpy.data.worlds.new('Sheet')
    world.use_nodes = True
    bg = world.node_tree.nodes['Background']
    bg.inputs[0].default_value, bg.inputs[1].default_value = (0.80, 0.82, 0.84, 1), 0.65
    old_world, scene.world = scene.world, world
    scene.view_settings.view_transform = 'Standard'
    scene.render.engine = 'BLENDER_EEVEE'
    scene.render.resolution_x, scene.render.resolution_y = int(width * px), int(height * px)
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    scene.world = old_world
    for o in set(bpy.data.objects) - before:
        bpy.data.objects.remove(o, do_unlink=True)
    for o, hide in hidden:
        o.hide_render = hide
    print(f'[airport people] sheet {path}')


def show_cutout(mat):
    """Show a runtime material as Unity's Cutout does: without it the hair and eyebrow cards render as solid patches."""
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    albedo = bsdf.inputs['Base Color'].links[0].from_node
    clip = nt.nodes.new('ShaderNodeMath')
    clip.operation = 'GREATER_THAN'
    clip.inputs[1].default_value = 0.5
    nt.links.new(albedo.outputs['Alpha'], clip.inputs[0])
    nt.links.new(clip.outputs[0], bsdf.inputs['Alpha'])


def write_sheets(figs, out, prefix=''):
    """The contact sheet of every look, then stand and walk sheets of a few looks each, large enough to inspect."""
    os.makedirs(out, exist_ok=True)
    sheet(figs, os.path.join(out, prefix + 'preview.png'), px=240)
    for i in range(0, len(figs), 4):
        part = figs[i:i + 4]
        sheet(part, os.path.join(out, f'{prefix}stand_{i // 4}.png'), px=420)
        sheet(part, os.path.join(out, f'{prefix}walk_{i // 4}.png'), WALK, px=420)


def fbx_facts(path):
    """(armature bones with their parent, rest head and rest rotation, height, {mesh: triangles}) of an FBX."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    new = [o for o in bpy.data.objects if o not in before]
    rig = next(o for o in new if o.type == 'ARMATURE')
    bpy.context.view_layer.update()
    bones = {b.name: (b.parent.name if b.parent else None, rig.matrix_world @ b.head_local,
                      (rig.matrix_world @ b.matrix_local).to_quaternion()) for b in rig.data.bones}
    tris = {o.name.split('.')[0]: K.tri_count(o) for o in new if o.type == 'MESH'}
    lod0 = next(o for o in new if o.type == 'MESH' and o.name.split('.')[0].endswith('_LOD0') and 'Helmet' not in o.name)
    zs = [(lod0.matrix_world @ v.co).z for v in lod0.data.vertices]
    weightless = sum(1 for v in lod0.data.vertices if sum(g.weight for g in v.groups) < 0.5)
    groups = {g.name for g in lod0.vertex_groups}
    for o in new:
        bpy.data.objects.remove(o, do_unlink=True)
    return bones, (min(zs), max(zs)), tris, weightless, groups


def check(out_dir):
    """Compare every written FBX with the operator of its gender; exit code 1 when the bone contract is broken."""
    bad = 0
    base = {lk: fbx_facts(os.path.join(library_dir('Operator'), OP.LOOKS[lk]['fbx'] + '.fbx')) for lk in ('M', 'F')}
    for lk, (bones, (z0, z1), tris, _, _) in base.items():
        print(f'[check] operator {lk}: {len(bones)} bones, z {z0:.3f}..{z1:.3f}, {tris}')
    for role, lk in PEOPLE:
        bones, (z0, z1), tris, weightless, groups = fbx_facts(os.path.join(out_dir, HP.names(role, lk)[0] + '.fbx'))
        ref = base[lk][0]
        # the root carries the look's own name (the operator's is Operator / OperatorF)
        same = set(bones) == set(ref) and all(bones[n][0] == ref[n][0] for n in ref)
        shared = [n for n in ref if n in bones]
        move = max((bones[n][1] - ref[n][1]).length for n in shared if n != 'Helmet')
        turn = max(min(a, 2 * pi - a) for a in (bones[n][2].rotation_difference(ref[n][2]).angle for n in shared))
        stray = groups - set(bones)
        ok = same and weightless == 0 and not stray
        bad += not ok
        print(f'[check] {HP.names(role, lk)[0]}: bones {"same" if same else "DIFFER"} ({len(bones)}), furthest joint '
              f'{move * 100:.1f} cm, most turned {turn * 180 / pi:.1f} deg, z {z0:.3f}..{z1:.3f}, weightless '
              f'{weightless}, stray groups {sorted(stray)}, tris {list(tris.values())}')
    return bad


# =============================================================================
# Bake, export
# =============================================================================

def finish_lods(key, rig, parts):
    """LODs with the triangle share of this look's own clothes and shoes."""
    ratio = {'suit': RATIO[PEOPLE[key]['suit']], 'boots': 0.35, 'hair': HAIR_RATIO.get(PEOPLE[key]['human']['hair'], 0.6)}
    OP.LOD0_RATIO = ratio
    return OP.lods(HP.names(*key)[1], rig, parts)


HAIR_RATIO = {'bob01': 0.35, 'braid01': 0.5, 'ponytail01': 0.5}


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=4096)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--look', action='store_true', help='no bake: sheets of the looks with the source materials')
    ap.add_argument('--check', action='store_true', help='no build: compare the written FBX with the operator')
    ap.add_argument('--only', default='', help='with --look: only these roles (comma list)')
    ap.add_argument('--out', default=None, help='every output into this folder')
    args = ap.parse_args(argv)
    out_dir = args.out or os.path.join(pack_root('Airport'), FOLDER)
    build_dir = args.out or BUILD_DIR
    sheets = args.out or os.path.join(BUILD_DIR, 'preview')
    if args.check:
        OP.clear_scene()
        sys.exit(1 if check(out_dir) else 0)
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = OP.clear_scene()
    build_materials()
    keys = [k for k in PEOPLE if not args.only or k[0] in args.only.split(',')]
    built = {}
    for i, key in enumerate(keys):
        rig, parts = build_person(*key)
        rig.location.x += 2.0 * i                       # side by side while baking (no shared AO)
        built[key] = (rig, parts)
    bpy.context.view_layer.update()
    label = {k: HP.names(*k)[0].replace('_', ' ') for k in built}
    if args.look:
        write_sheets([(label[k], rig) for k, (rig, _) in built.items()], sheets, 'look_')
        print(f'[airport people] looks in {time.time() - t0:.1f}s')
        return
    K.setup_cycles_gpu(scene)
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    for d in (out_dir, build_dir):
        os.makedirs(d, exist_ok=True)
    meshes = [o for _, parts in built.values() for o in parts.values()]
    scene.world = bpy.data.worlds.new('BakeWorld')
    try:
        scene.world.light_settings.distance = 0.15
    except AttributeError:
        pass
    OP.TEXEL = TEXEL
    paths = OP.bake(meshes, args, out_dir, FOLDER, own=OWN)
    runtime = K.make_runtime_material(FOLDER, paths)
    K.assign_single_material(meshes, runtime)
    albedo = pixels_of(bpy.data.images.load(paths['albedo'], check_existing=True))
    for key, (rig, parts) in built.items():
        x = rig.location.x
        rig.location.x = 0.0
        bpy.context.view_layer.update()
        shape_brows(parts['brows'], DRAWINGS[key], parts['body'], parts['hair'], albedo)
        objs = finish_lods(key, rig, parts)
        print(f'[airport people] {label[key]}: ' + ', '.join(f'{o.name}={K.tri_count(o)}' for o in objs))
        OP.export_skinned(rig, os.path.join(out_dir, HP.names(*key)[0] + '.fbx'))
        for o in objs[1:]:
            o.hide_render = True
        rig.location.x = x
        bpy.context.view_layer.update()
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(build_dir, f'{FOLDER}.blend'))
    show_cutout(runtime)
    write_sheets([(label[k], rig) for k, (rig, _) in built.items()], sheets)
    print(f'[airport people] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
