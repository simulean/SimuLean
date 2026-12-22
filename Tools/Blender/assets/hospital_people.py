"""
SimuLean asset: hospital people -- doctor, nurse and patient, each in a male and a female look, built like the
operator (operator.py: MPFB 2 / MakeHuman CC0 assets, the "game_engine" rig, 1.74 m, the same bone contract), so
the same views walk, carry and seat them and the role / look is a field of the member (OperatorAppearance).

    Doctor    navy scrubs, a long-sleeved white coat (ours, fitted to the body like the operator's vest),
              a stethoscope round the neck
    Nurse     teal scrubs
    Patient   pale-blue hospital pyjamas

    Paramedic        dark-green uniform, lime hi-vis vest with silver bands, silver arm bands (no print)
    ScrubsGreen / ScrubsBlue / ScrubsMaroon
                     theatre scrubs in the role colour and a skull cap of the same colour (hair under it removed)
    Cleaner          grey tunic and trousers, a dark tabard

The extra looks (VARIANTS) are texture variants on the Nurse / Patient bodies: they reuse the base person's body,
eyes, eyebrows, boots (and hair, when no cap) UV islands in the atlas and add only their own suit, vest / tabard,
bands and cap islands.  Each is an FBX like the others (<Name>.fbx, <Name>_Female.fbx).

The scrubs / pyjamas are MakeHuman's T-shirt-and-trousers suits re-coloured to a flat colour: the print on the
shirt (a mark) disappears, the folds stay in the normal map.

Requirements as operator.py (Blender 5.x + MPFB with the makehuman_system_assets pack).  Run WITHOUT
--factory-startup:
    blender -b -P Tools/Blender/assets/hospital_people.py -- [--bake 2048] [--save 2048] [--quick] [--cpu]

Outputs (one folder, one atlas: a kit -- each FBX uses the folder's material HospitalPeople.mat)
    Assets/SimuLean.Unity/Art/Models/HospitalPeople/{Doctor,Nurse,Patient}.fbx            male looks
    Assets/SimuLean.Unity/Art/Models/HospitalPeople/{Doctor,Nurse,Patient}_Female.fbx     female looks
    Assets/SimuLean.Unity/Art/Models/HospitalPeople/HospitalPeople_{Albedo(RGBA),MetallicSmoothness,Normal,
                                                                     Occlusion,Emission}.png
    Tools/Blender/build/HospitalPeople.blend

Each FBX: a skinned mesh <Stem>_LOD0/1/2 on the armature, the operator's bone names (Torso, Leg_L/R, Shin_L/R,
Arm_L/R, Forearm_L/R, CarrySocket; a Helmet bone with no hat under it).  Frame as the operator: front = -Y (Unity
+Z), origin on the floor between the feet.
"""

import os
import sys
import argparse
import time
import importlib.util
from math import pi, cos, sin

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)
from simulean_library import library_dir, library_roots  # noqa: E402,F401

import bpy                                  # noqa: E402
from mathutils import Vector                # noqa: E402
import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
from simulean_kit import Part, finish       # noqa: E402

# operator.py is loaded under its own name: 'operator' is also a standard-library module
_spec = importlib.util.spec_from_file_location('simulean_operator', os.path.join(HERE, 'operator.py'))
OP = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(OP)

REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
FOLDER = 'HospitalPeople'
OUT_DIR = library_dir(FOLDER)
BUILD_DIR = os.path.join(KIT, 'build')

SUITS = {'M': 'male_casualsuit06', 'F': 'female_casualsuit01'}   # T-shirt + trousers
SHOES = 'shoes02'
ROLES = {
    'Doctor': dict(colour=(0.025, 0.045, 0.11), coat=True),
    'Nurse': dict(colour=(0.05, 0.26, 0.27), coat=False),
    'Patient': dict(colour=(0.36, 0.52, 0.68), coat=False),
}
PEOPLE = {
    # role, look: MakeHuman look (as operator.LOOKS)
    ('Doctor', 'M'): dict(gender=1.0, cupsize=0.5, age=0.62, skin='middleage_caucasian_male', brows='eyebrow002',
                          hair='short04', proxy='male1591'),
    ('Doctor', 'F'): dict(gender=0.0, cupsize=0.45, skin='young_asian_female', brows='eyebrow010', hair='bob01',
                          proxy='female1605'),
    ('Nurse', 'M'): dict(gender=1.0, cupsize=0.5, skin='young_african_male', brows='eyebrow003', hair='short01',
                         proxy='male1591'),
    ('Nurse', 'F'): dict(gender=0.0, cupsize=0.45, skin='young_caucasian_female', brows='eyebrow010',
                         hair='ponytail01', proxy='female1605'),
    ('Patient', 'M'): dict(gender=1.0, cupsize=0.5, age=0.80, weight=0.6, skin='old_caucasian_male',
                           brows='eyebrow001', hair='short03', proxy='male1591'),
    ('Patient', 'F'): dict(gender=0.0, cupsize=0.45, age=0.62, skin='middleage_african_female',
                           brows='eyebrow009', hair='bob02', proxy='female1605'),
}
CAP_RIM = 0.108      # m below the crown: the cap's front edge (just above the eyebrows)
CAP_NAPE = 0.085     # m the cap's back edge hangs lower than the front
TEXEL = (('body', 1.5), ('hair', 1.0), ('suit', 1.0), ('coat', 0.5), ('steth', 0.2), ('boots', 0.4),
         ('eyes', 0.6), ('brows', 0.5), ('vest', 0.3), ('bands', 0.2), ('cap', 0.3), ('tab', 0.3))

# Extra looks: texture variants on an existing person's body.  base: the (role, look) person whose body / eyes /
# eyebrows / boots (and hair, when there is no cap) islands they share; no Doctor (its coat changes the body's
# topology, so its UVs cannot be shared).
VARIANTS = {
    'Paramedic': dict(colour=(0.018, 0.075, 0.035), vest=True, bands=True,
                      base={'M': ('Nurse', 'M'), 'F': ('Nurse', 'F')}),
    'ScrubsGreen': dict(colour=(0.035, 0.30, 0.14), cap=(0.045, 0.34, 0.16),
                        base={'M': ('Nurse', 'M'), 'F': ('Nurse', 'F')}),
    'ScrubsBlue': dict(colour=(0.05, 0.22, 0.60), cap=(0.06, 0.25, 0.66),
                       base={'M': ('Nurse', 'M'), 'F': ('Nurse', 'F')}),
    'ScrubsMaroon': dict(colour=(0.17, 0.012, 0.04), cap=(0.20, 0.015, 0.05),
                         base={'M': ('Nurse', 'M'), 'F': ('Nurse', 'F')}),
    'Cleaner': dict(colour=(0.20, 0.21, 0.22), tabard=True,
                    base={'M': ('Patient', 'M'), 'F': ('Patient', 'F')}),
}
# the variants' flat-coloured suits keep only their folds: fewer texels than the base people's (later keys win)
SUIT_WEIGHT = 0.6
TEXEL += tuple((f'{n}{g}_suit', SUIT_WEIGHT) for n in VARIANTS for g in ('', 'F'))
SHARED = ('body', 'eyes', 'brows', 'boots', 'hair')     # parts a variant takes from its base person

MATS = OP.MATS                    # one dict: the operator's helpers build from it


def PEOPLE_BASE(name, look):
    return VARIANTS[name]['base'][look]


def names(role, look):
    fbx = role if look == 'M' else f'{role}_Female'
    stem = role if look == 'M' else f'{role}F'
    return fbx, stem


def build_materials():
    MATS.update({
        'Coat': M.plastic('Coat', color=(0.80, 0.81, 0.80), rough=0.85, grain=0.15),
        'CoatTrim': M.plastic('CoatTrim', color=(0.62, 0.63, 0.63), rough=0.8, grain=0.1),
        'Steth': M.plastic('Steth', color=(0.03, 0.03, 0.035), rough=0.35),
        'StethMetal': M.dark_steel('StethMetal', color=(0.70, 0.71, 0.72), rough=0.15, metal=1.0),
        'VestHV': M.paint('VestHV', (0.50, 0.62, 0.015), rough=0.65, wear=0.3, dirt=0.6),
        'BandHV': M.paint('BandHV', (0.72, 0.73, 0.75), rough=0.25, wear=0.15, dirt=0.3),
        'Tabard': M.plastic('Tabard', color=(0.17, 0.10, 0.28), rough=0.8, grain=0.1),
    })
    for v in VARIANTS.values():
        if 'cap' in v:
            v['cap_mat'] = M.plastic('Cap_' + '%02d%02d%02d' % tuple(int(c * 99) for c in v['cap']),
                                     color=v['cap'], rough=0.88, grain=0.15)
            MATS[v['cap_mat'].name] = v['cap_mat']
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
# White coat + stethoscope (doctor)
# =============================================================================

def envelope_rings(tree, z_list, cy, n=24, off=0.015, flare=0.0):
    """Rings round both legs (a skirt): rays cast INWARDS from outside; the first surface hit sets the radius.
    A ray that misses (between the legs) takes its neighbours' radius."""
    rings = []
    for i, z in enumerate(z_list):
        o = Vector((0.0, cy, z))
        rs = []
        for k in range(n):
            d = Vector((cos(2 * pi * k / n), sin(2 * pi * k / n), 0.0))
            hit = tree.ray_cast(o + d * 0.6, -d, 0.6)[0]
            rs.append((hit - o).length if hit is not None else None)
        for k in range(n):
            if rs[k] is None:
                near = [rs[(k + j) % n] for j in range(-3, 4) if rs[(k + j) % n] is not None]
                rs[k] = max(near) if near else 0.15
        smo = [(rs[k - 1] + 2 * rs[k] + rs[(k + 1) % n]) / 4 for k in range(n)]
        f = off + flare * i / max(1, len(z_list) - 1)
        rings.append([o + Vector((cos(2 * pi * k / n), sin(2 * pi * k / n), 0.0)) * (smo[k] + f)
                      for k in range(n)])
    return rings


def limb_rings(tree, pts, n=12, off=0.014, reach=0.12):
    """Rings round a limb along the polyline pts (shoulder, elbow, wrist): rays from the bone line outwards."""
    rings = []
    for i, c in enumerate(pts):
        t = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        u = t.cross(Vector((0, 1, 0)))
        if u.length < 1e-3:
            u = t.cross(Vector((1, 0, 0)))
        u.normalize()
        v = t.cross(u).normalized()
        ring = []
        for k in range(n):
            a = 2 * pi * k / n
            d = u * cos(a) + v * sin(a)
            hit = tree.ray_cast(c, d, reach)[0]
            r = (hit - c).length if hit is not None else 0.05
            ring.append(c + d * (r + off))
        rings.append(ring)
    return rings


def chain(rig, side):
    """Shoulder -> elbow -> wrist points of one arm (world), subdivided."""
    b1, b2 = rig.data.bones[f'upperarm_{side}'], rig.data.bones[f'lowerarm_{side}']
    mw = rig.matrix_world
    sh, el, wr = mw @ b1.head_local, mw @ b2.head_local, mw @ b2.tail_local
    wr = el + (wr - el) * 0.93                          # the cuff stops short of the wrist
    inner = sh + (sh - el).normalized() * 0.05             # overlap the yoke: no gap at the shoulder
    pts = [inner] + [sh + (el - sh) * t for t in (0.0, 0.25, 0.5, 0.75)] + \
        [el + (wr - el) * t for t in (0.0, 0.33, 0.66, 1.0)]
    return pts


def yoke_rings(tree, shoulder, neck, cy, steps=(0.2, 0.4, 0.6, 0.8, 0.92), off=0.022):
    """Rings between the top torso ring (`shoulder`) and the neck: each point slides from the shoulder ring
    towards the neck axis and drops onto the clothed surface from above (the shoulders' slope)."""
    rings = []
    axis = Vector((0.0, cy, 0.0))
    for t in steps:
        ring = []
        for q in shoulder:
            h = Vector((q.x, q.y, 0.0))
            h = axis + (h - axis) * (1.0 - t * 0.62)            # towards a neck radius (~38 % of the shoulders)
            top = Vector((h.x, h.y, neck.z + 0.06))
            hit = tree.ray_cast(top, Vector((0, 0, -1)), 0.40)[0]
            z = hit.z if hit is not None else q.z
            cap = neck.z + 0.03 if h.y > cy else neck.z - 0.03 - 0.05 * t   # a V-neck at the front
            ring.append(Vector((h.x, h.y, min(max(z, q.z), cap) + off)))
        rings.append(ring)
    return rings


def build_coat(rig, suit, body):
    """Long-sleeved knee-length white coat: torso rings (from inside, over the scrubs), a yoke over the
    shoulders (from above), skirt rings (from outside, round both legs), sleeves round the arms; skinned with
    the body's weights.  Closed front with buttons."""
    tree = OP.bvh_of([suit, body])
    mw = rig.matrix_world
    pel = mw @ rig.data.bones['pelvis'].head_local
    neck = mw @ rig.data.bones['neck_01'].head_local
    knee = mw @ rig.data.bones['calf_l'].head_local
    cy = pel.y
    z_hip = pel.z + 0.04                                 # above the crotch: rays from the axis stay in the torso
    z_top = neck.z - 0.12                                # below the shoulder tops: the yoke continues
    torso_z = [z_hip + (z_top - z_hip) * t for t in (0.0, 0.25, 0.5, 0.75, 1.0)]
    skirt_z = [z_hip - (z_hip - (knee.z + 0.08)) * t for t in (1.0, 0.75, 0.5, 0.25, 0.08)]
    torso = OP.torso_rings(tree, torso_z, off=0.02, cy=cy, reach=0.22)
    yoke = yoke_rings(tree, torso[-1], neck, cy)
    skirt = envelope_rings(tree, skirt_z, cy, off=0.026, flare=-0.006)
    rings = skirt + torso + yoke                         # bottom -> top
    p = Part('Coat')
    p.loft(rings, 'Coat', cap0=False, cap1=False)
    p.loft([skirt[0], [v + Vector((0, 0, 0.012)) for v in skirt[0]]], 'CoatTrim', cap0=False, cap1=False)  # hem
    top = rings[-1]                                      # collar: a band rising at the back only
    r_top = max((Vector((v.x, v.y - cy, 0)).length for v in top))
    p.loft([top, [Vector((v.x * 0.97, cy + (v.y - cy) * 0.97, v.z + 0.035 * max(0.0, (v.y - cy) / r_top)))
                  for v in top]], 'Coat', cap0=False, cap1=False)
    k_front = 18                                         # the ring vertex at -90 deg faces -Y
    for t in (0.2, 0.4, 0.6, 0.8):
        q = OP.torso_rings(tree, [z_hip + (z_top - z_hip) * t], off=0.023, cy=cy, reach=0.22)[0][k_front]
        p.box((q.x, q.y - 0.002, q.z), (0.014, 0.004, 0.014), 'CoatTrim')
    for side in ('l', 'r'):                              # sleeves
        p.loft(limb_rings(tree, chain(rig, side), off=0.018), 'Coat', cap0=False, cap1=False)
    ob = p.build(MATS)
    slit_front(ob, cy, skirt_z[-1] + 0.005)
    finish(ob, 0.0, 1, 40, 40)
    OP.transfer_weights(body, ob)
    skirt_weights(ob, rig, cy, z_hip, skirt_z[0])
    ob.parent = rig
    ob.modifiers.new('Armature', 'ARMATURE').object = rig
    return ob, top


def hide_under_coat(suit, coat, rig, gap=0.05):
    """Delete the scrubs' faces near the coat's body and sleeves (from the waist up), except in the V of the front:
    nothing of them shows there, and the coat's rings are coarser than the clothes' curves — the scrubs showed
    through at the back of the waist, the shoulders and, with the arms swinging, under the arms."""
    import bmesh
    mw = rig.matrix_world
    neck = mw @ rig.data.bones['neck_01'].head_local
    cy = (mw @ rig.data.bones['pelvis'].head_local).y
    tree = OP.bvh_of([coat])
    bm = bmesh.new()
    bm.from_mesh(suit.data)
    m = suit.matrix_world
    dead = []
    for f in bm.faces:
        c = m @ f.calc_center_median()
        hip = (mw @ rig.data.bones['pelvis'].head_local).z
        if c.z < hip - 0.02 or c.z > neck.z + 0.02 or (c.y < cy - 0.04 and c.z > neck.z - 0.13):
            continue
        if tree.find_nearest(c, gap)[0] is not None:
            dead.append(f)
    bmesh.ops.delete(bm, geom=dead, context='FACES')
    bm.to_mesh(suit.data)
    bm.free()


def slit_front(ob, cy, z_top):
    """Open the coat's front below `z_top` (under the lowest button), as a coat's skirt is: closed, its front would
    tie the legs together and tear between them at every step."""
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    seam = [e for e in bm.edges
            if all(abs(v.co.x) < 1e-4 and v.co.y < cy and v.co.z < z_top for v in e.verts)
            and abs(e.verts[0].co.z - e.verts[1].co.z) > 1e-3]
    bmesh.ops.split_edges(bm, edges=seam)
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()


def skirt_weights(ob, rig, cy, z_hip, z_hem):
    """The skirt (below the hip) on the pelvis and the thigh of its side: the pelvis at the waist, the thighs taking
    over towards the hem, the share by side (each half of the slit on its own leg, the back panel between both).
    Nearest-vertex weights from the body tore it between the legs."""
    left = 'thigh_l' if rig.data.bones['thigh_l'].head_local.x > 0 else 'thigh_r'
    right = 'thigh_r' if left == 'thigh_l' else 'thigh_l'
    groups = {n: ob.vertex_groups.get(n) or ob.vertex_groups.new(name=n) for n in ('pelvis', left, right)}
    me = ob.data
    side_x = [0.0] * len(me.vertices)                  # the side of a vertex on the slit: its faces' side
    for poly in me.polygons:
        cx = poly.center.x
        for i in poly.vertices:
            if abs(me.vertices[i].co.x) < 1e-4:
                side_x[i] += cx
    for v in me.vertices:
        z = v.co.z
        if z >= z_hip:
            continue
        s = min(1.0, (z_hip - z) / max(0.5 * (z_hip - z_hem), 1e-3))
        leg = s * s * (3 - 2 * s)
        x = v.co.x if abs(v.co.x) >= 1e-4 else (0.0 if v.co.y > cy else side_x[v.index])
        u = max(0.0, min(1.0, (x + 0.07) / 0.14))
        lw = u * u * (3 - 2 * u)
        for g in list(v.groups):
            ob.vertex_groups[g.group].remove([v.index])
        for n, w in (('pelvis', 1.0 - leg), (left, leg * lw), (right, leg * (1.0 - lw))):
            if w > 1e-4:
                groups[n].add([v.index], w, 'REPLACE')


def build_stethoscope(collar, coat, body, rig):
    """Tube lying on the coat round the back of the collar, both ends hanging on the chest; a chest piece on
    the right end.  collar: the coat's top ring (24 points, index 18 faces -Y)."""
    c = sum(collar, Vector()) / len(collar)
    def lift(v):
        d = Vector((v.x - c.x, v.y - c.y, 0.0)).normalized()
        return v + d * 0.012 + Vector((0, 0, 0.004))
    idx = list(range(16, -1, -1)) + list(range(23, 19, -1))        # front-left, round the back, front-right
    path = [lift(collar[k]) for k in idx]
    left, right = path[0], path[-1]
    tree = OP.bvh_of([coat])

    def on_front(x, z):
        """The point on the coat's front at (x, z), 9 mm proud of it."""
        hit = tree.ray_cast(Vector((x, c.y - 0.6, z)), Vector((0, 1, 0)), 1.0)[0]
        return Vector((x, (hit.y if hit is not None else c.y - 0.14) - 0.009, z))
    tail_l = [on_front(left.x * 0.9, left.z - 0.10), on_front(left.x * 0.8, left.z - 0.22)]
    tail_r = [on_front(right.x * 0.9, right.z - 0.12), on_front(right.x * 0.8, right.z - 0.28)]
    p = Part('Steth')
    p.sweep(list(reversed(tail_l)) + path + tail_r, K.circle(0.0045, 6), 'Steth')
    end = tail_r[-1]
    p.cylinder(end, end + Vector((0, -0.012, -0.012)), 0.02, 'StethMetal', n=12)
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    OP.transfer_weights(body, ob)
    ob.parent = rig
    ob.modifiers.new('Armature', 'ARMATURE').object = rig
    return ob


# =============================================================================
# Build, bake, export
# =============================================================================

def build_person(role, look):
    cfg = dict(PEOPLE[(role, look)])
    fbx, stem = names(role, look)
    cfg.update(fbx=fbx, stem=stem)
    tag = f'{stem}'
    rig, parts = OP.build_human(cfg, tag, suit=SUITS[look], boots=SHOES, dye=flat_dye(ROLES[role]['colour']))
    if ROLES[role]['coat']:                             # built first: it takes the whole body's weights
        parts['coat'], collar = build_coat(rig, parts['suit'], parts['body'])
        parts['steth'] = build_stethoscope(collar, parts['coat'], parts['body'], rig)
        parts['coat'].name, parts['steth'].name = f'{tag}_coat', f'{tag}_steth'
    OP.hide_covered(parts['body'], [parts['suit'], parts['boots']])
    if ROLES[role]['coat']:
        neck = rig.matrix_world @ rig.data.bones['neck_01'].head_local
        OP.hide_covered(parts['body'], [parts['coat']], zmax=neck.z - 0.04)
        OP.hide_covered(parts['suit'], [parts['coat']], gap=0.02)
        hide_under_coat(parts['suit'], parts['coat'], rig)
    OP.arms_down(rig, list(parts.values()))
    if ROLES[role]['coat']:
        # what stays under the coat above the hip moves with it (the scrubs at the collar, the wrists in the cuffs)
        mw = rig.matrix_world
        z_hip = (mw @ rig.data.bones['pelvis'].head_local).z + 0.04
        z_neck = (mw @ rig.data.bones['neck_01'].head_local).z
        OP.match_under(parts['suit'], parts['coat'], zmin=z_hip)
        OP.match_under(parts['body'], parts['coat'], gap=0.03, blend=0.02, zmin=z_hip, zmax=z_neck - 0.04)
    head = rig.matrix_world @ rig.data.bones['head'].head_local
    OP.contract_bones(rig, list(parts.values()), (0.0, head.y, head.z + 0.08))
    return rig, parts


# =============================================================================
# Extra looks: skull cap, reflective bands, variants on an existing body
# =============================================================================

def build_cap(rig, body, mat):
    """Theatre skull cap fitted to the scalp: rings from rays outwards from the head axis (the same helper as the
    vest), closed at the crown, the rim just above the eyebrows in front and lowered over the nape at the back
    (a bouffant); skinned with the body's weights."""
    mw = body.matrix_world
    pts = [mw @ v.co for v in body.data.vertices]
    top = max(q.z for q in pts)
    skull = [q for q in pts if q.z > top - 0.12]
    cy = (max(q.y for q in skull) + min(q.y for q in skull)) / 2
    ry = (max(q.y for q in skull) - min(q.y for q in skull)) / 2
    tree = OP.bvh_of([body])
    z_rim = top - CAP_RIM
    zs = [z_rim + (top - z_rim) * t for t in (0.0, 0.2, 0.4, 0.6, 0.8, 0.93)]
    rings = OP.torso_rings(tree, zs, n=24, off=0.011, cy=cy, reach=0.20)
    axis = Vector((0.0, cy, 0.0))

    def nape(ring, drop, tuck):
        out = []
        for q in ring:
            w = max(0.0, (q.y - cy) / ry)               # 0 at the sides and front, 1 at the back
            w = w * w * (3 - 2 * min(w, 1.0)) if w < 1.0 else 1.0
            h = Vector((q.x, q.y, 0.0))
            h = axis + (h - axis) * (1.0 - tuck * w)
            out.append(Vector((h.x, h.y, q.z - drop * w)))
        return out
    rings = [nape(rings[0], CAP_NAPE, 0.10), nape(rings[0], CAP_NAPE * 0.5, 0.03)] + rings
    p = Part('Cap')
    p.loft(rings, mat, cap0=False, cap1=True)
    ob = p.build(MATS)
    OP.orient_outward(ob, cy, max_up=0.9)
    finish(ob, 0.0, 1, 40, 40)
    OP.transfer_weights(body, ob)
    ob.parent = rig
    ob.modifiers.new('Armature', 'ARMATURE').object = rig
    return ob


def build_bands(rig, suit, body):
    """Reflective bands round both upper arms and both shins (silver, no print); skinned with the body's weights."""
    tree = OP.bvh_of([suit, body])
    mw = rig.matrix_world
    p = Part('Bands')
    for side in ('l', 'r'):
        pts = chain(rig, side)
        p.loft(limb_rings(tree, [pts[3], pts[4]], off=0.020, reach=0.12), 'BandHV', cap0=False, cap1=False)
        c = rig.data.bones[f'calf_{side}']
        a, b = mw @ c.head_local, mw @ c.tail_local
        shin = [a + (b - a) * t for t in (0.50, 0.62)]
        p.loft(limb_rings(tree, shin, off=0.020, reach=0.12), 'BandHV', cap0=False, cap1=False)
    ob = p.build(MATS)
    finish(ob, 0.0, 1, 40, 40)
    OP.transfer_weights(body, ob)
    ob.parent = rig
    ob.modifiers.new('Armature', 'ARMATURE').object = rig
    return ob


def build_variant(name, look):
    """An extra look on the body of VARIANTS[name]['base'][look]: the same MakeHuman person (so the same body,
    eyes, eyebrows, boots, hair topology and UVs), its own suit colour, vest / tabard / bands / cap."""
    spec = VARIANTS[name]
    base = PEOPLE[spec['base'][look]]
    fbx, stem = names(name, look)
    cfg = dict(base)
    cfg.update(fbx=fbx, stem=stem)
    rig, parts = OP.build_human(cfg, stem, suit=SUITS[look], boots=SHOES, dye=flat_dye(spec['colour']))
    OP.hide_covered(parts['body'], [parts['suit'], parts['boots']])
    if spec.get('vest'):
        parts['vest'] = OP.build_vest(parts['suit'], rig, mat='VestHV', band='BandHV')
    if spec.get('tabard'):
        parts['tab'] = OP.build_vest(parts['suit'], rig, mat='Tabard', bands=False)
    if spec.get('bands'):
        parts['bands'] = build_bands(rig, parts['suit'], parts['body'])
    if spec.get('cap'):
        bpy.data.objects.remove(parts.pop('hair'), do_unlink=True)      # the cap covers it all
        parts['cap'] = build_cap(rig, parts['body'], spec['cap_mat'].name)
    for role in ('vest', 'tab', 'bands', 'cap'):
        if role in parts:
            parts[role].name = f'{stem}_{role}'
    OP.arms_down(rig, list(parts.values()))
    OP.fit_layers(parts)                          # the suit under the vest / tabard / bands moves with it
    head = rig.matrix_world @ rig.data.bones['head'].head_local
    OP.contract_bones(rig, list(parts.values()), (0.0, head.y, head.z + 0.08))
    return rig, parts


def variant_keys():
    return [(n, lk) for n in VARIANTS for lk in ('M', 'F')]


def copy_atlas_uv(src, dst):
    """The shared part's atlas UVs: dst is the same part of the same person as src (equal loops)."""
    a, b = src.data.uv_layers['Atlas'].data, None
    assert len(src.data.loops) == len(dst.data.loops), (src.name, dst.name, 'topology differs')
    for uv in list(dst.data.uv_layers):
        dst.data.uv_layers.remove(uv)
    b = dst.data.uv_layers.new(name='Atlas')
    import numpy as np
    co = np.empty(len(a) * 2, np.float32)
    a.foreach_get('uv', co)
    b.data.foreach_set('uv', co)
    dst.data.uv_layers.active = b


def build_preview(role='Doctor', look='M'):
    """Live preview in an open Blender: a base role or the name of a VARIANTS look."""
    OP.clear_scene()
    OP.build_materials()
    build_materials()
    rig, parts = build_variant(role, look) if role in VARIANTS else build_person(role, look)
    return [rig] + list(parts.values())


def uv_density(ob, size):
    """Texels per metre of an object's atlas UVs at `size` px (UV area over world area, per polygon)."""
    import numpy as np
    me = ob.data
    uv = me.uv_layers['Atlas'].data
    mw = ob.matrix_world
    a3 = a2 = 0.0
    for poly in me.polygons:
        idx = list(poly.loop_indices)
        vs = [mw @ me.vertices[me.loops[i].vertex_index].co for i in idx]
        us = [uv[i].uv for i in idx]
        for k in range(1, len(vs) - 1):
            a3 += ((vs[k] - vs[0]).cross(vs[k + 1] - vs[0])).length / 2
            a2 += abs((us[k].x - us[0].x) * (us[k + 1].y - us[0].y)
                      - (us[k + 1].x - us[0].x) * (us[k].y - us[0].y)) / 2
    return (float(np.sqrt(a2 / a3)) * size if a3 > 0 else 0.0), a2


OWN = ('_coat', '_steth', '_vest', '_tab', '_bands', '_cap')   # parts projected (not MakeHuman's own UVs)


def build_all(with_variants=True):
    built = {}
    for i, key in enumerate(PEOPLE):
        rig, parts = build_person(*key)
        rig.location.x += 2.0 * i                       # side by side while baking (no shared AO)
        built[key] = (rig, parts)
    shared = {}
    if with_variants:
        for j, (name, look) in enumerate(variant_keys()):
            rig, parts = build_variant(name, look)
            rig.location.x += 2.0 * (len(PEOPLE) + j)
            built[(name, look)] = (rig, parts)
            shared[(name, look)] = [k for k in SHARED if k in parts]
    bpy.context.view_layer.update()
    return built, shared


def bake_set(built, shared):
    """What is baked: every base part, and of a variant only the parts it does not share with its base."""
    out = []
    for key, (rig, parts) in built.items():
        out += [o for k, o in parts.items() if k not in shared.get(key, ())]
    return out


def unwrap_only(meshes):
    """The atlas packing of `OP.bake` without the bake (its first steps): for measuring the layout."""
    for o in meshes:
        o.data.uv_layers.active = o.data.uv_layers.new(name='Atlas')
    K.atlas_unwrap([o for o in meshes if any(m in o.name for m in OWN)], margin=0.003)
    K.atlas_unwrap(meshes, margin=0.003, project=False,
                   weights={o.name: w for o in meshes for k, w in TEXEL if k in o.name})


def measure(args):
    """Pack the atlas (no bake) with or without the extra looks and print texel densities and coverage."""
    OP.clear_scene()
    OP.build_materials()
    build_materials()
    built, shared = build_all(not args.no_new)
    meshes = bake_set(built, shared)
    unwrap_only(meshes)
    n_shared = 0
    for (name, look), kinds in shared.items():          # the shared parts must have the base person's topology
        for k in kinds:
            copy_atlas_uv(built[PEOPLE_BASE(name, look)][1][k], built[(name, look)][1][k])
            n_shared += 1
    print(f'[people-measure] shared parts with their base person UVs (topology equal): {n_shared}')
    size = 2048
    print(f'[people-measure] variants={not args.no_new} baked parts={len(meshes)}')
    cover = 0.0
    rows = {}
    for o in meshes:
        d, a2 = uv_density(o, size)
        cover += a2
        rows.setdefault(o.name.split('_')[-1], []).append(d)
        if o.name in ('NurseF_body', 'Nurse_body', 'Nurse_suit', 'Doctor_coat', 'Patient_suit'):
            print(f'[people-measure]   {o.name}: {d:.0f} px/m at {size}')
    print(f'[people-measure] island area {cover:.3f} of the unit square')
    for k, v in sorted(rows.items()):
        print(f'[people-measure]   {k:6s} n={len(v):2d}  mean {sum(v) / len(v):6.0f} px/m')


def look_sheet(args):
    """Unbaked contact sheet of every look (source materials): rows male front, female front, male back, female
    back; columns the three base roles and the extra looks."""
    from math import radians
    OP.clear_scene()
    OP.build_materials()
    build_materials()
    cols = [(n, 'base') for n in ('Doctor', 'Nurse', 'Patient')] + [(n, 'var') for n in VARIANTS]
    scene = bpy.context.scene
    cell_w, cell_h = 1.05, 2.15
    figs = []
    for ci, (name, kind) in enumerate(cols):
        for look in ('M', 'F'):
            rig, parts = build_person(name, look) if kind == 'base' else build_variant(name, look)
            figs.append((name, look, ci, rig))
    bpy.context.view_layer.update()
    row = {'M': 0, 'F': 1}
    backs = []
    for name, look, ci, rig in figs:
        x = (ci - (len(cols) - 1) / 2) * cell_w
        kids = list(rig.children_recursive)
        rig.location = (x, 0.0, -row[look] * cell_h)
        rig.rotation_euler.z = radians(15)
        new_rig = rig.copy()
        new_rig.data = rig.data.copy()
        scene.collection.objects.link(new_rig)
        for c in kids:
            nc = c.copy()
            if c.type == 'MESH':
                nc.data = c.data.copy()
            scene.collection.objects.link(nc)
            nc.parent = new_rig
            nc.matrix_parent_inverse = c.matrix_parent_inverse.copy()
            for md in nc.modifiers:
                if md.type == 'ARMATURE':
                    md.object = new_rig
        new_rig.location = (x, 0.0, -(row[look] + 2) * cell_h)
        new_rig.rotation_euler.z = radians(180 + 15)
    bpy.context.view_layer.update()
    mat = bpy.data.materials.new('Label')
    mat.diffuse_color = (0.02, 0.02, 0.02, 1)
    for name, look, ci, rig in figs:
        if look != 'M':
            continue
        cu = bpy.data.curves.new('lbl', 'FONT')
        cu.body, cu.size, cu.align_x = name, 0.11, 'CENTER'
        ob = bpy.data.objects.new('lbl', cu)
        ob.data.materials.append(mat)
        scene.collection.objects.link(ob)
        ob.location = ((ci - (len(cols) - 1) / 2) * cell_w, -1.0, 1.84)
        ob.rotation_euler.x = radians(90)
    cam_d = bpy.data.cameras.new('cam')
    cam_d.type = 'ORTHO'
    cam_d.ortho_scale = max(len(cols) * cell_w, 4 * cell_h)
    cam = bpy.data.objects.new('cam', cam_d)
    scene.collection.objects.link(cam)
    cam.location = (0.0, -14.0, 1.9 - (4 * cell_h - 0.45) / 2)
    cam.rotation_euler = (radians(90), 0, 0)
    scene.camera = cam
    for loc, rot, en in (((-3, -5, 6), (radians(50), 0, radians(-25)), 3.0),
                         ((4, -5, 3), (radians(70), 0, radians(35)), 1.2)):
        ld = bpy.data.lights.new('sun', 'SUN')
        ld.energy = en
        lo = bpy.data.objects.new('sun', ld)
        lo.location, lo.rotation_euler = loc, rot
        scene.collection.objects.link(lo)
    w = bpy.data.worlds.new('W')
    w.use_nodes = True
    w.node_tree.nodes['Background'].inputs[0].default_value = (0.80, 0.82, 0.84, 1)
    w.node_tree.nodes['Background'].inputs[1].default_value = 0.8
    scene.world = w
    scene.view_settings.view_transform = 'Standard'
    px = 190
    scene.render.resolution_x = int(cam_d.ortho_scale * px)
    scene.render.resolution_y = int(4 * cell_h * px)
    scene.render.image_settings.file_format = 'PNG'
    try:
        scene.render.engine = 'BLENDER_EEVEE'
    except TypeError:
        scene.render.engine = 'BLENDER_EEVEE_NEXT'
    out = args.out or os.path.join(BUILD_DIR, 'preview')
    os.makedirs(out, exist_ok=True)
    scene.render.filepath = os.path.join(out, 'looks_sheet.png')
    bpy.ops.render.render(write_still=True)
    print(f'[people] sheet {scene.render.filepath}')


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument('--bake', type=int, default=2048)
    ap.add_argument('--save', type=int, default=2048)
    ap.add_argument('--quick', action='store_true')
    ap.add_argument('--cpu', action='store_true')
    ap.add_argument('--look', action='store_true', help='no bake: the contact sheet of every look')
    ap.add_argument('--measure', action='store_true', help='no bake: pack the atlas and print texel densities')
    ap.add_argument('--no-new', action='store_true', help='with --measure: the six base people only')
    ap.add_argument('--out', default=None, help='output folder (sheet default Tools/Blender/build/preview; bake default the HospitalPeople folder)')
    args = ap.parse_args(argv)
    if args.look:
        return look_sheet(args)
    if args.measure:
        return measure(args)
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
    OP.build_materials()                                # the operator's helpers expect its materials too
    out_dir = args.out or OUT_DIR
    os.makedirs(out_dir, exist_ok=True)
    built, shared = build_all()
    meshes = bake_set(built, shared)
    scene.world = bpy.data.worlds.new('BakeWorld')
    try:
        scene.world.light_settings.distance = 0.15
    except AttributeError:
        pass
    OP.TEXEL = TEXEL
    paths = OP.bake(meshes, args, out_dir, FOLDER, own=OWN)
    for (name, look), kinds in shared.items():          # a variant's shared parts take their base person's UVs
        base_parts = built[PEOPLE_BASE(name, look)][1]
        for k in kinds:
            copy_atlas_uv(base_parts[k], built[(name, look)][1][k])
    everything = [o for rig, parts in built.values() for o in parts.values()]
    K.assign_single_material(everything, K.make_runtime_material(FOLDER, paths))
    for key, (rig, parts) in built.items():
        x = rig.location.x
        rig.location.x = 0.0
        bpy.context.view_layer.update()
        fbx, stem = names(*key)
        objs = OP.lods(stem, rig, parts)
        print(f'[people] {stem}: ' + ', '.join(f'{o.name}={K.tri_count(o)}' for o in objs))
        OP.export_skinned(rig, os.path.join(out_dir, fbx + '.fbx'))
        rig.location.x = x
        bpy.context.view_layer.update()
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BUILD_DIR, f'{FOLDER}.blend'))
    print(f'[people] done in {time.time() - t0:.1f}s')


if __name__ == '__main__':
    main()
