"""
SimuLean asset: shipyard workers -- fitter, welder, painter and outfitter, each in a male and a female look, built
like the operator (operator.py: MPFB 2 / MakeHuman CC0 assets, the "game_engine" rig, 1.74 m, the same bone
contract) so the same views walk and carry them and the look is a field of the member (OperatorAppearance).

    Fitter     yellow hard hat
    Welder     grey hard hat with a welding visor flipped up, leather gauntlets
    Outfitter  orange hard hat, tool belt
    Painter    white coverall, white hard hat, half-mask respirator

Fitter, welder and outfitter wear the yard's uniform: blue work clothes with long sleeves, reflective bands edged in
fluorescent yellow (arms, chest, braces, below the knees) and SimuLean on the back.  It is MakeHuman's work suit
re-coloured: the bands are painted from the distance along the limbs and the height (`work_clothes`), so their edges are
clean on a coarse mesh; the sleeves and gloves are the body's own arms, thickened and painted.  The hats, visor,
respirator, belt and back print are ours (procedural).  The hat and the respirator ride on the Helmet bone (one rigid
mesh per look: hiding the Helmet node hides the head gear); the visor on its own `Visor` bone below it, at the hat's
pivots: it is exported up, and turned back by VISOR_UP about the bone's x it covers the face (PersonAnimator does it).

Requirements as operator.py (Blender 5.x + MPFB with the makehuman_system_assets pack).  Run WITHOUT
--factory-startup:
    blender -b -P Tools/Blender/assets/shipyard_people.py -- [--bake 2048] [--save 2048] [--quick] [--cpu]
    ... -- --look [--only Fitter,Welder]     previews (front and back) in previews/shipyard_people, no bake

Outputs (one folder, one atlas: a kit -- each FBX uses the folder's material ShipyardPeople.mat)
    Assets/SimuLean.Unity/Art/Models/ShipyardPeople/{Fitter,Welder,Painter,Outfitter}.fbx            male looks
    Assets/SimuLean.Unity/Art/Models/ShipyardPeople/{Fitter,Welder,Painter,Outfitter}_Female.fbx     female looks
    Assets/SimuLean.Unity/Art/Models/ShipyardPeople/ShipyardPeople_{Albedo(RGBA),MetallicSmoothness,Normal,
                                                                     Occlusion,Emission}.png
    Tools/Blender/build/ShipyardPeople.blend

Each FBX: a skinned mesh <Stem>_LOD0/1/2 on the armature with the operator's bone names (Torso, Leg_L/R,
Shin_L/R, Arm_L/R, Forearm_L/R, CarrySocket, Helmet) and the head gear <Stem>Hat_LOD0/1 under the Helmet bone.
Frame as the operator: front = -Y (Unity +Z), origin on the floor between the feet.
"""

import os
import sys
import argparse
import time
import importlib.util

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
from simulean_kit import Part, finish       # noqa: E402

# operator.py is loaded under its own name: 'operator' is also a standard-library module
_spec = importlib.util.spec_from_file_location('simulean_operator', os.path.join(HERE, 'operator.py'))
OP = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(OP)

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
FOLDER = 'ShipyardPeople'
OUT_DIR = library_dir(FOLDER)
BUILD_DIR = os.path.join(KIT, 'build')

SUITS = {'M': 'male_worksuit01', 'F': 'male_worksuit01'}      # the work coverall fitted to both bodies
BLUE, WHITE = (0.010, 0.050, 0.205), (0.72, 0.73, 0.72)        # linear RGB
YELLOW, SILVER = (0.60, 0.80, 0.02), (0.40, 0.42, 0.44)
GREY_GLOVE, LEATHER = (0.10, 0.105, 0.11), (0.22, 0.115, 0.045)
ROLES = {
    'Fitter': dict(colour=BLUE, uniform=True, gloves=GREY_GLOVE, hat='HatYellow'),
    'Welder': dict(colour=BLUE, uniform=True, gloves=LEATHER, hat='HatGrey', visor=True),
    'Painter': dict(colour=WHITE, uniform=False, gloves=(0.05, 0.12, 0.28), hat='HatWhite', mask=True),
    'Outfitter': dict(colour=BLUE, uniform=True, gloves=GREY_GLOVE, hat='HatOrange', belt=True),
}
PEOPLE = {
    ('Fitter', 'M'): dict(gender=1.0, cupsize=0.5, age=0.55, skin='middleage_caucasian_male', brows='eyebrow002',
                          hair='short02', proxy='male1591'),
    ('Fitter', 'F'): dict(gender=0.0, cupsize=0.45, skin='young_african_female', brows='eyebrow009', hair='bob02',
                          proxy='female1605'),
    ('Welder', 'M'): dict(gender=1.0, cupsize=0.5, weight=0.6, skin='young_african_male', brows='eyebrow003',
                          hair='short01', proxy='male1591'),
    ('Welder', 'F'): dict(gender=0.0, cupsize=0.45, skin='young_caucasian_female', brows='eyebrow010',
                          hair='ponytail01', proxy='female1605'),
    ('Painter', 'M'): dict(gender=1.0, cupsize=0.5, skin='young_asian_male', brows='eyebrow001', hair='short03',
                           proxy='male1591'),
    ('Painter', 'F'): dict(gender=0.0, cupsize=0.45, age=0.6, skin='middleage_caucasian_female',
                           brows='eyebrow010', hair='bob01', proxy='female1605'),
    ('Outfitter', 'M'): dict(gender=1.0, cupsize=0.5, age=0.7, skin='old_caucasian_male', brows='eyebrow001',
                             hair='short04', proxy='male1591'),
    ('Outfitter', 'F'): dict(gender=0.0, cupsize=0.45, skin='young_asian_female', brows='eyebrow010',
                             hair='ponytail01', proxy='female1605'),
}
TEXEL = (('body', 1.5), ('hair', 1.0), ('suit', 1.0), ('print', 1.8), ('belt', 0.3), ('boots', 0.4),
         ('eyes', 0.6), ('brows', 0.5), ('Hat', 0.35), ('Visor', 0.35))

MATS = OP.MATS                    # one dict: the operator's helpers build from it


def names(role, look):
    fbx = role if look == 'M' else f'{role}_Female'
    stem = role if look == 'M' else f'{role}F'
    return fbx, stem


def build_materials():
    OP.build_materials()
    MATS.update({
        'HatWhite': M.paint('HatWhite', (0.78, 0.79, 0.78), rough=0.3, wear=0.5, dirt=0.6),
        'HatGrey': M.paint('HatGrey', (0.20, 0.21, 0.22), rough=0.35, wear=0.6, dirt=0.6),
        'HatYellow': M.paint('HatYellow', (0.80, 0.52, 0.015), rough=0.3, wear=0.5, dirt=0.5),
        'HatOrange': M.paint('HatOrange', (0.80, 0.19, 0.01), rough=0.3, wear=0.5, dirt=0.5),
        'Visor': M.plastic('Visor', color=(0.012, 0.014, 0.012), rough=0.25),
        'VisorGlass': M.glass('VisorGlass', tint=(0.02, 0.05, 0.02)),
        'Mask': M.plastic('Mask', color=(0.05, 0.05, 0.055), rough=0.5),
        'Filter': M.plastic('Filter', color=(0.55, 0.42, 0.06), rough=0.5),
        'Belt': M.plastic('Belt', color=(0.06, 0.04, 0.025), rough=0.7, grain=0.2),
        'Pouch': M.plastic('Pouch', color=(0.10, 0.07, 0.04), rough=0.8, grain=0.25),
        'Buckle': M.dark_steel('Buckle', color=(0.6, 0.6, 0.62), rough=0.25, metal=1.0),
    })
    for m in MATS.values():
        m.use_fake_user = True


def flat_dye(colour):
    """A dye(suit) for operator.build_human: the suit's base colour becomes one flat colour (no print)."""
    def dye(suit):
        for slot in suit.material_slots:
            nt = slot.material.node_tree
            bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
            inp = bsdf.inputs['Base Color']
            for link in list(inp.links):
                nt.links.remove(link)
            inp.default_value = (*colour, 1.0)
    return dye


# =============================================================================
# The uniform: bands, sleeves, gloves, the print on the back
# =============================================================================

BAND, EDGE = 0.045, 0.014            # a reflective band and its fluorescent edge on each side (m)


def set_attr(ob, name, values):
    a = ob.data.attributes.get(name) or ob.data.attributes.new(name, 'FLOAT', 'POINT')
    a.data.foreach_set('value', values)


def place_attrs(ob, rig):
    """Per vertex, in the built pose: `ws_arm` = metres along the arm from the shoulder (-0.3 off the arms), `ws_x` =
    distance from the middle, `ws_y` = in front of (-) or behind the spine, `ws_z` = height.  They interpolate over the
    faces, so a threshold in the material gives a straight edge whatever the mesh."""
    from mathutils import Vector
    mw, b = rig.matrix_world, rig.data.bones
    pel = (mw @ b['pelvis'].head_local).z
    chains = {}
    for side in 'lr':
        chains[side] = [mw @ b[f'upperarm_{side}'].head_local, mw @ b[f'lowerarm_{side}'].head_local, mw @ b[f'hand_{side}'].head_local]
    groups = {g.index: g.name for g in ob.vertex_groups}
    spine = (mw @ b['neck_01'].head_local).y
    vals = {'ws_arm': [], 'ws_x': [], 'ws_y': [], 'ws_z': []}
    for v in ob.data.vertices:
        p = ob.matrix_world @ v.co
        s = -0.3
        if sum(g.weight for g in v.groups if groups[g.group].startswith(OP.ARM_GROUPS)) > 0.5:
            sh, el, wr = chains['l' if p.x > 0 else 'r']
            up, fo = el - sh, wr - el
            t = (p - el).dot((up.normalized() + fo.normalized()).normalized())
            s = (p - sh).dot(up.normalized()) if t < 0 else up.length + max((p - el).dot(fo.normalized()), 0.0)
        for n, x in zip(vals, (s, abs(p.x), p.y - spine, p.z)):
            vals[n].append(x)
    for n, x in vals.items():
        set_attr(ob, n, x)
    sh, el, wr = chains['l']
    return dict(elbow=(el - sh).length, wrist=(el - sh).length + (wr - el).length, pelvis=pel,
                knee=(mw @ b['calf_l'].head_local).z, neck=(mw @ b['neck_01'].head_local).z, shoulder=sh.z)


class Nodes:
    """A few math nodes over a material's tree."""
    def __init__(self, mat):
        self.nt = mat.node_tree
        self.bsdf = next(n for n in self.nt.nodes if n.type == 'BSDF_PRINCIPLED')

    def attr(self, name):
        n = self.nt.nodes.new('ShaderNodeAttribute')
        n.attribute_name = name
        return n.outputs['Fac']

    def op(self, kind, a, b=0.0):
        n = self.nt.nodes.new('ShaderNodeMath')
        n.operation = kind
        for k, v in enumerate((a, b)):
            if isinstance(v, (int, float)):
                n.inputs[k].default_value = v
            else:
                self.nt.links.new(v, n.inputs[k])
        return n.outputs[0]

    def between(self, x, lo, hi):
        return self.op('MULTIPLY', self.op('GREATER_THAN', x, lo), self.op('LESS_THAN', x, hi))

    def any(self, masks):
        out = masks[0]
        for m in masks[1:]:
            out = self.op('MAXIMUM', out, m)
        return out

    def mix(self, fac, a, b):
        n = self.nt.nodes.new('ShaderNodeMix')
        n.data_type = 'RGBA'
        self.nt.links.new(fac, n.inputs['Factor'])
        for key, v in (('A', a), ('B', b)):
            if isinstance(v, tuple):
                n.inputs[key].default_value = (*v, 1.0)
            else:
                self.nt.links.new(v, n.inputs[key])
        return n.outputs['Result']

    def colour(self):
        inp = self.bsdf.inputs['Base Color']
        return inp.links[0].from_socket if inp.is_linked else tuple(inp.default_value)[:3]

    def set_colour(self, sock):
        self.nt.links.new(sock, self.bsdf.inputs['Base Color'])

    def bands(self, m):
        """(reflective, fluorescent with the reflective) masks of the uniform's bands."""
        arm, x, y, z = (self.attr(n) for n in ('ws_arm', 'ws_x', 'ws_y', 'ws_z'))
        off_arms, chest = self.op('LESS_THAN', arm, -0.05), m['chest']

        def pair(grow):
            h, b = BAND / 2 + grow, 0.036 / 2 + grow
            rings = [self.between(z, c - h, c + h) for c in (*m['legs'], chest)]
            brace = self.op('MULTIPLY', self.between(x, 0.112 - b, 0.112 + b),        # on the front only: the back has the name
                            self.op('MULTIPLY', self.op('GREATER_THAN', z, chest), self.op('LESS_THAN', y, 0.0)))
            return self.any([self.between(arm, c - h, c + h) for c in m['arms']]
                            + [self.op('MULTIPLY', off_arms, self.any(rings + [brace]))])
        return pair(0.0), pair(EDGE)


def own_materials(ob):
    for slot in ob.material_slots:              # MakeHuman's assets share materials between people
        if slot.material is not None:
            slot.material = slot.material.copy()
            yield slot.material


def work_clothes(parts, rig, spec):
    suit, body = parts['suit'], parts['body']
    m = place_attrs(suit, rig)
    m['chest'] = m['shoulder'] - 0.27
    m['arms'] = (m['elbow'] - 0.10, m['elbow'] + 0.12)
    m['legs'] = (m['knee'] - 0.08, m['knee'] - 0.21)
    if spec['uniform']:
        for mat in own_materials(suit):
            n = Nodes(mat)
            silver, yellow = n.bands(m)
            n.set_colour(n.mix(silver, n.mix(yellow, n.colour(), YELLOW), SILVER))
    # sleeves and gloves: the arms of the body, a little thicker, painted as cloth
    place_attrs(body, rig)
    wrist, cuff = m['wrist'], 0.03
    a = [d.value for d in body.data.attributes['ws_arm'].data]
    for v in body.data.vertices:
        s = a[v.index]
        if s > 0.0:
            v.co += v.normal * (0.009 * min(1.0, max(0.0, (wrist - s) / 0.04 + 0.55)) if s < wrist else 0.0025) / max(body.scale.x, 1e-6)
    for mat in own_materials(body):
        n = Nodes(mat)
        arm = n.attr('ws_arm')
        cloth = n.mix(n.op('GREATER_THAN', arm, wrist - cuff), spec['colour'], spec['gloves'])
        if spec['uniform']:
            silver, yellow = n.bands(m)
            cloth = n.mix(silver, n.mix(yellow, cloth, YELLOW), SILVER)
        n.set_colour(n.mix(n.op('GREATER_THAN', arm, 0.0), n.colour(), cloth))
    return m


def print_material():
    """SimuLean in the bands' silver on the cloth's blue, over the patch's own UV."""
    if 'BackPrint' in MATS:
        return MATS['BackPrint']
    img, aspect = K.render_text_image('SimuLean', os.path.join(BUILD_DIR, 'shipyard_back_print.png'), height_px=256, bold_offset=0.025)
    mat = bpy.data.materials.new('BackPrint')
    mat.use_nodes = True
    n = Nodes(mat)
    tex = n.nt.nodes.new('ShaderNodeTexImage')
    tex.image = img
    tex.extension = 'CLIP'
    n.set_colour(n.mix(tex.outputs['Alpha'], BLUE, SILVER))
    n.bsdf.inputs['Roughness'].default_value = 0.8
    mat['aspect'] = aspect
    mat.use_fake_user = True
    MATS['BackPrint'] = mat
    return mat


def build_print(suit, rig, m):
    """The name on the back: a patch laid on the suit between the chest band and the collar, skinned with it."""
    from mathutils import Vector
    mat = print_material()
    w = 0.28
    h = w / mat['aspect']
    zc = m['chest'] + BAND / 2 + EDGE + 0.055 + h / 2
    tree = OP.bvh_of([suit])
    nx, nz = 14, 5
    co = []
    for k in range(nz + 1):
        for i in range(nx + 1):
            x, z = w * (0.5 - i / nx), zc + h * (k / nz - 0.5)          # seen from behind, left to right
            hit = tree.ray_cast(Vector((x, 0.6, z)), Vector((0, -1, 0)), 1.2)[0]
            co.append([x, hit.y if hit is not None else 0.1, z])
    row = nx + 1
    for _ in range(3):                                   # the folds under it are ironed out, outwards only
        ys = [c[1] for c in co]
        for k in range(nz + 1):
            for i in range(nx + 1):
                near = [ys[kk * row + ii] for kk in range(max(0, k - 1), min(nz, k + 1) + 1) for ii in range(max(0, i - 1), min(nx, i + 1) + 1)]
                co[k * row + i][1] = max(ys[k * row + i], sum(near) / len(near))
    me = bpy.data.meshes.new('print')
    faces = [(k * row + i, k * row + i + 1, (k + 1) * row + i + 1, (k + 1) * row + i) for k in range(nz) for i in range(nx)]
    me.from_pydata([(x, y + 0.006, z) for x, y, z in co], [], faces)
    me.update()
    if sum(p.normal.y for p in me.polygons) < 0:
        me.flip_normals()
    uv = me.uv_layers.new(name='UVMap')
    for lp in me.loops:
        k, i = divmod(lp.vertex_index, row)
        uv.data[lp.index].uv = (i / nx, k / nz)
    me.materials.append(mat)
    ob = bpy.data.objects.new('print', me)
    bpy.context.scene.collection.objects.link(ob)
    for p in me.polygons:
        p.use_smooth = True
    OP.transfer_weights(suit, ob)
    ob.parent = rig
    ob.modifiers.new('Armature', 'ARMATURE').object = rig
    return ob


# =============================================================================
# Our own gear: tool belt (skinned), visor and respirator (rigid, with the hat)
# =============================================================================

def build_belt(suit, rig):
    """A belt round the waist with a buckle and four pouches; skinned with the suit's weights."""
    tree = OP.bvh_of([suit])
    pel = rig.matrix_world @ rig.data.bones['pelvis'].head_local
    z = pel.z + 0.05
    p = Part('Belt')
    rings = OP.torso_rings(tree, [z - 0.025, z + 0.025], off=0.012, cy=pel.y)
    p.loft(rings, 'Belt', cap0=False, cap1=False)
    ring = rings[0]
    front = min(ring, key=lambda v: v.y)
    p.box((front.x, front.y - 0.008, z), (0.06, 0.012, 0.05), 'Buckle')
    for v in sorted(ring, key=lambda v: v.y)[-12:][::3]:           # pouches round the sides and the back
        d = (v - pel).normalized()
        d.z = 0
        c = v + d.normalized() * 0.03
        p.box((c.x, c.y, z - 0.06), (0.10, 0.06, 0.12), 'Pouch')
    ob = p.build(MATS)
    OP.orient_outward(ob, pel.y)
    finish(ob, 0.003, 1, 40, 40)
    OP.transfer_weights(suit, ob)
    ob.parent = rig
    ob.modifiers.new('Armature', 'ARMATURE').object = rig
    return ob


VISOR_UP = 75.0                      # degrees from covering the face to flipped up (PersonAnimator.VisorTurn)


def visor_pivot(centre, r):
    from mathutils import Vector
    return Vector(centre) + Vector((0.0, -0.1 * r, 0.25 * r))


def visor_turn(pivot, degrees):
    """A turn about the visor's pivots: positive opens it (the face looks to -Y)."""
    import math
    from mathutils import Matrix
    return Matrix.Translation(pivot) @ Matrix.Rotation(math.radians(-degrees), 4, 'X') @ Matrix.Translation(-pivot)


def build_visor(centre, r, ys):
    """A welding visor: a curved shell with its filter window, hung from two pivots on the hat's sides; `ys` = the hat's
    stretch along the head, to clear its peak.  Modelled over the face, then flipped up."""
    import math
    from mathutils import Vector
    cx, cy, cz = centre
    piv = visor_pivot(centre, r)
    p = Part('Visor')
    rings = []
    for t in (0.0, 0.25, 0.5, 0.75, 1.0):                    # from under the hat's rim to below the chin, a little inwards
        z, k = cz + (0.0 - 1.95 * t) * r, 1.0 - 0.16 * t * t
        arc = [math.radians(-84 + 168 * i / 14) for i in range(15)]
        out = [Vector((cx + 1.46 * k * r * math.sin(a), cy - 1.72 * ys * k * r * math.cos(a), z)) for a in arc]
        inn = [Vector((cx + 1.40 * k * r * math.sin(a), cy - 1.66 * ys * k * r * math.cos(a), z)) for a in reversed(arc)]
        rings.append(out + inn)
    p.loft(rings, 'Visor', cap0=True, cap1=True)
    front = cy - 1.72 * ys * r
    p.box((cx, front - 0.01 * r, cz - 0.62 * r), (1.15 * r, 0.10 * r, 0.75 * r), 'Visor')
    p.box((cx, front - 0.06 * r, cz - 0.62 * r), (0.95 * r, 0.03 * r, 0.52 * r), 'VisorGlass')
    for sx in (-1, 1):                                       # the pivots and the arms down to the shell
        p.cylinder((cx + sx * 1.24 * r, piv.y, piv.z), (cx + sx * 1.50 * r, piv.y, piv.z), 0.17 * r, 'Visor', n=14)
        p.box((cx + sx * 1.44 * r, piv.y - 0.08 * r, cz + 0.08 * r), (0.05 * r, 0.26 * r, 0.42 * r), 'Visor')
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    ob.data.transform(visor_turn(piv, VISOR_UP))
    return ob


def visor_bone(rig, pivot):
    from mathutils import Vector
    OP.set_mode(rig, 'EDIT')
    eb = rig.data.edit_bones
    b = eb.new('Visor')
    b.head, b.tail = pivot, pivot + Vector((0, 0, 0.1))
    b.roll = eb['Helmet'].roll
    b.parent, b.use_deform = eb['Helmet'], False
    OP.set_mode(rig, 'OBJECT')


def visor_lods(visor, rig, stem):
    far = visor.copy()
    far.data = visor.data.copy()
    bpy.context.scene.collection.objects.link(far)
    OP.decimate(far, 0.4)
    for k, o in enumerate((visor, far)):
        o.name = o.data.name = f'{stem}Visor_LOD{k}'
        mw = o.matrix_world.copy()
        o.parent, o.parent_type, o.parent_bone = rig, 'BONE', 'Visor'
        o.matrix_world = mw
    return [visor, far]


def build_mask(rig, body):
    """A half-mask respirator over the nose and mouth, two filter cartridges."""
    head = rig.matrix_world @ rig.data.bones['head'].head_local
    tree = OP.bvh_of([body])
    o = head + __import__('mathutils').Vector((0, 0, -0.035))   # the mouth, below the head bone
    hit = tree.ray_cast(o + __import__('mathutils').Vector((0, -0.4, 0)), __import__('mathutils').Vector((0, 1, 0)), 0.5)[0]
    fy = hit.y if hit is not None else head.y - 0.1
    p = Part('Mask')
    p.sphere((0, fy - 0.005, o.z - 0.01), 0.05, 'Mask', u=16, v=10, scale=(1.0, 0.7, 0.9))
    for sx in (-1, 1):
        p.cylinder((sx * 0.045, fy - 0.03, o.z - 0.02), (sx * 0.065, fy - 0.045, o.z - 0.02), 0.028, 'Filter', n=14)
    p.box((0, fy + 0.02, o.z + 0.0), (0.2, 0.01, 0.012), 'Mask')          # the strap round to the back
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    return ob


# =============================================================================
# Build, bake, export
# =============================================================================

def build_person(role, look):
    cfg = dict(PEOPLE[(role, look)])
    fbx, stem = names(role, look)
    cfg.update(fbx=fbx, stem=stem)
    spec = ROLES[role]
    rig, parts = OP.build_human(cfg, stem, suit=SUITS[look], boots=OP.BOOTS, dye=flat_dye(spec['colour']))
    nape = (rig.matrix_world @ rig.data.bones['neck_01'].head_local).z
    OP.hide_covered(parts['body'], [parts['suit'], parts['boots']], zmax=nape - 0.01)      # the collar must not eat the nape
    m = work_clothes(parts, rig, spec)
    if spec['uniform']:
        parts['print'] = build_print(parts['suit'], rig, m)
        parts['print'].name = f'{stem}_print'
    if spec.get('belt'):
        parts['belt'] = build_belt(parts['suit'], rig)
        parts['belt'].name = f'{stem}_belt'
    OP.arms_down(rig, list(parts.values()))
    OP.fit_layers(parts)                          # the coverall under the belt moves with it
    # the hat over the hair (as operator.build_look), then the role's head gear joined to it
    scalp = [parts['hair'].matrix_world @ v.co for v in parts['hair'].data.vertices]
    head = rig.matrix_world @ rig.data.bones['head'].head_local
    top = [v for v in scalp if v.z > head.z + 0.03]
    xs, ys = [v.x for v in top], [v.y for v in top]
    r = max(max(abs(x) for x in xs), 0.085)
    cy = (max(ys) + min(ys)) / 2
    ry = (max(ys) - min(ys)) / 2
    centre = (0.0, cy, max(v.z for v in scalp) - 1.06 * r)
    OP.contract_bones(rig, list(parts.values()), centre)
    hat = OP.build_helmet(centre, r, (1.05, 1.05 * ry / r, 1.0))
    hat.material_slots[0].material = MATS[spec['hat']]
    gear = [hat]
    if spec.get('mask'):
        gear.append(build_mask(rig, parts['body']))
    hat = K.join(gear, f'{stem}Hat') if len(gear) > 1 else hat
    hat.name = f'{stem}Hat'
    visor = None
    if spec.get('visor'):
        visor = build_visor(centre, r, 1.05 * ry / r)
        visor.name = f'{stem}Visor'
        visor['pivot'] = visor_pivot(centre, r)
        visor_bone(rig, visor_pivot(centre, r))
    return rig, parts, hat, visor


def look(scene, n):
    import math
    out = os.path.join(KIT, 'previews', 'shipyard_people')
    os.makedirs(out, exist_ok=True)
    scene.world = bpy.data.worlds.new('Preview')
    scene.world.use_nodes = True
    scene.world.node_tree.nodes['Background'].inputs[0].default_value = (0.75, 0.8, 0.9, 1)
    sun = bpy.data.objects.new('Sun', bpy.data.lights.new('Sun', 'SUN'))
    sun.data.energy = 2.5
    scene.collection.objects.link(sun)
    cam = bpy.data.objects.new('Cam', bpy.data.cameras.new('Cam'))
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam.data.type = 'ORTHO'
    width = 0.95 * n
    cam.data.ortho_scale = max(width, 2.0)
    scene.render.resolution_x, scene.render.resolution_y = int(300 * n) if width > 2 else 700, int(300 * n * 2.0 / width) if width > 2 else 700
    scene.cycles.samples = 32
    scene.view_settings.view_transform = 'Standard'
    for name, side in (('front', -1), ('back', 1)):
        cam.location = (0.95 * (n - 1) / 2, side * 6, 0.92)
        cam.rotation_euler = (math.radians(90), 0, 0 if side < 0 else math.pi)
        sun.rotation_euler = (math.radians(50), 0, math.radians(20) if side < 0 else math.radians(200))
        scene.render.filepath = os.path.join(out, name + '.png')
        bpy.ops.render.render(write_still=True)


def main():
    sys.stdout.reconfigure(line_buffering=True)
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=2048)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--only', default='', help='build only these roles (comma list), no bake / export: a live preview')
    ap.add_argument('--look', action='store_true', help='render previews, no bake')
    args = ap.parse_args(argv)
    if args.quick:
        args.bake, args.save = 1024, 1024
    t0 = time.time()
    scene = OP.clear_scene()
    K.setup_cycles_gpu(scene)
    if args.cpu:
        from rail_shuttle import use_cpu
        use_cpu(scene)
    os.makedirs(BUILD_DIR, exist_ok=True)
    build_materials()
    keys = [k for k in PEOPLE if not args.only or k[0] in args.only.split(',')]
    built = {}
    for i, key in enumerate(keys):
        rig, parts, hat, visor = build_person(*key)
        rig.location.x += (0.95 if args.look else 2.0) * i          # side by side while baking (no shared AO)
        for o in (hat, visor):
            if o is not None:
                o.location.x += (0.95 if args.look else 2.0) * i
        built[key] = (rig, parts, hat, visor)
    bpy.context.view_layer.update()
    if args.look:
        for key, (_, _, _, visor) in built.items():
            if visor is not None and key[1] == 'F':       # one of the welders with the visor down
                from mathutils import Vector
                visor.data.transform(visor_turn(Vector(visor['pivot']), -VISOR_UP))
        look(scene, len(keys))
        print(f'[shipyard people] previews in {time.time() - t0:.1f}s')
        return
    if args.only:
        print(f'[shipyard people] preview built in {time.time() - t0:.1f}s')
        return
    people = [list(parts.values()) + [hat] + ([visor] if visor else []) for rig, parts, hat, visor in built.values()]
    meshes = [o for p in people for o in p]
    scene.world = bpy.data.worlds.new('BakeWorld')
    try:
        scene.world.light_settings.distance = 0.15
    except AttributeError:
        pass
    OP.TEXEL = TEXEL
    paths = OP.bake(meshes, args, OUT_DIR, FOLDER, own=('Hat', '_belt', 'Visor'), groups=people)
    print(f'[shipyard people] baked at {time.time() - t0:.0f}s', flush=True)
    K.assign_single_material(meshes, K.make_runtime_material(FOLDER, paths))
    for key, (rig, parts, hat, visor) in built.items():
        x = rig.location.x
        rig.location.x = 0.0
        for o in (hat, visor):
            if o is not None:
                o.location.x -= x
        bpy.context.view_layer.update()
        fbx, stem = names(*key)
        objs = OP.lods(stem, rig, parts, hat, f'{stem}Hat')
        if visor is not None:
            objs += visor_lods(visor, rig, stem)
        print(f'[shipyard people] {stem}: ' + ', '.join(f'{o.name}={K.tri_count(o)}' for o in objs))
        OP.export_skinned(rig, os.path.join(OUT_DIR, fbx + '.fbx'))
        rig.location.x = x
        bpy.context.view_layer.update()
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{FOLDER}.blend'))
    print(f'[shipyard people] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
