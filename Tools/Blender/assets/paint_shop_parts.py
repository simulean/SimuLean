"""
Shared pieces of the paint-shop process kits (dip_tank.py, curing_oven.py, body_store.py): the skid-conveyor
dimensions they connect to, floor grating / handrail / stair builders, the e-coat bath material, and the preview
loaders (a Skid from build/SkidConveyor.blend, a CarBody from build/CarBody.blend in one of its texture sets).

Kit frame as simulean_modular: authored +X = Unity +X, authored +Y = Unity +Z (the run), authored +Z = up.
"""

import os

import bpy
from math import pi
from mathutils import Matrix

import simulean_kit as K
from simulean_library import library_dir, library_roots  # noqa: E402,F401
import simulean_materials as M
from simulean_kit import NB, finalize_material

KIT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPO = os.path.abspath(os.path.join(KIT, '..', '..'))
BUILD_DIR = os.path.join(KIT, 'build')
CARBODY_DIR = library_dir('CarBody')

# the skid conveyor these kits connect to (skid_conveyor.py)
ROLLER_TOP = 0.50          # roller top above the floor = a skid root on a bed
GAUGE = 1.00               # skid runner centres at x = +-0.50
SKID_L, SKID_W, SKID_H = 4.90, 1.56, 0.38
BODY_Z = 0.19              # CarBody root above the skid root
BODY_L, BODY_W, BODY_H = 4.30, 1.80, 1.63
LOAD_TOP = BODY_Z + BODY_H  # top of a body above the skid root (1.82)

R180 = Matrix.Rotation(pi, 4, 'Z')


def bx(p, x0, x1, y0, y1, z0, z1, mat):
    """Box between two corners given per axis in any order."""
    p.box_minmax((min(x0, x1), min(y0, y1), min(z0, z1)), (max(x0, x1), max(y0, y1), max(z0, z1)), mat)


# =============================================================================
# materials
# =============================================================================

def grating(name, color=(0.36, 0.37, 0.37), pitch=0.034, cross=0.10, axis='x'):
    """Pressed / welded floor grating seen from above: bearing bars along `axis` every `pitch`, cross bars every
    `cross`, dark open cells between them (colour and normal).  The pitches divide 6 m and 5.4 m, so it tiles."""
    mat = M._new(name)
    nb = NB(mat)
    x, y, _ = nb.xyz(nb.obj)
    a, b = (y, x) if axis == 'x' else (x, y)       # a: across the bearing bars, b: along them
    fa = nb.m('ABSOLUTE', nb.m('SUBTRACT', nb.m('FRACT', nb.m('DIVIDE', a, pitch)), 0.5))
    fb = nb.m('ABSOLUTE', nb.m('SUBTRACT', nb.m('FRACT', nb.m('DIVIDE', b, cross)), 0.5))
    bar = nb.mr(fa, 0.36, 0.42)                    # 1 on a bearing bar
    xbar = nb.mr(fb, 0.44, 0.47)                   # 1 on a cross bar
    solid = nb.m('MAXIMUM', bar, xbar)
    tone = nb.mr(nb.noise(2.0, 4, 0.5), 0.3, 0.7, 0.85, 1.08)
    col = nb.multc(color, nb.vec(tone, tone, tone))
    col = nb.mixc(nb.mr(nb.noise(4.0, 6, 0.6), 0.5, 0.8, 0.0, 0.45), col, M.GRIME)
    col = nb.mixc(nb.m('SUBTRACT', 1.0, solid), (0.012, 0.012, 0.012), col)
    return finalize_material(nb, col, nb.mixf(solid, 0.9, 0.5), nb.m('MULTIPLY', solid, 0.8),
                             nb.bump(solid, 0.9, 0.012))


def bath(name, color=(0.016, 0.022, 0.034), foam=(0.10, 0.11, 0.12)):
    """Opaque liquid surface of a dip bath (e-coat: near-black blue-grey): ripples in the normal, a soft gloss — a
    mirror-smooth surface reflects the bright hall and reads as grey sheet metal, not liquid — slow lighter swirls
    where the circulation stirs it, and a faint scum line at the tank walls (cavity)."""
    mat = M._new(name)
    nb = NB(mat)
    rip = nb.noise(1.6, 3, 0.45, aniso=(1.0, 0.4, 1.0))
    fine = nb.noise(6.0, 2, 0.5, aniso=(1.0, 0.5, 1.0))
    swirl = nb.mr(nb.noise(0.5, 3, 0.55), 0.45, 0.75, 0.0, 0.5)
    col = nb.mixc(swirl, color, tuple(c * 2.2 for c in color))
    col = nb.mixc(nb.m('MULTIPLY', nb.cavity(0.25, 16), 0.9), col, foam)
    h = nb.m('ADD', rip, nb.m('MULTIPLY', fine, 0.35))
    return finalize_material(nb, col, nb.mr(rip, 0.3, 0.7, 0.16, 0.26), 0.0, nb.bump(h, 0.45, 0.012))


def common_materials():
    """Hand rail yellow, grating, kick plates: shared by the kits."""
    return {
        'Grating': grating('Grating'),
        'RailYellow': M.paint('RailYellow', (0.80, 0.50, 0.02), rough=0.4, wear=0.6, dirt=0.4),
        'Galv': M.galvanised('Galv'),
        'DarkSteel': M.dark_steel('DarkSteel'),
    }


# =============================================================================
# builders
# =============================================================================

def handrail(p, x, y0, y1, z, posts, h=1.10, mat='RailYellow', toe=True, pp=None, cap=False):
    """Guard rail along y at x on a deck at height z: posts at the y values in `posts` (40 mm square tubes, into
    part `pp`, default p), top rail at h, knee rail at h/2, a 100 mm toe board.  The rails run [y0, y1], open
    at the ends unless `cap` (open ends tile)."""
    for y in posts:
        bx(pp or p, x - 0.02, x + 0.02, y - 0.02, y + 0.02, z, z + h, mat)
    p.cylinder((x, y0, z + h), (x, y1, z + h), 0.022, mat, n=8, cap=cap)
    p.cylinder((x, y0, z + h * 0.5), (x, y1, z + h * 0.5), 0.017, mat, n=8, cap=cap)
    if toe:
        bx(p, x - 0.004, x + 0.004, y0, y1, z, z + 0.10, mat)


def handrail_x(p, y, x0, x1, z, posts, h=1.10, mat='RailYellow', toe=True, pp=None):
    """Guard rail along x (end rails)."""
    for x in posts:
        bx(pp or p, x - 0.02, x + 0.02, y - 0.02, y + 0.02, z, z + h, mat)
    p.cylinder((x0, y, z + h), (x1, y, z + h), 0.022, mat, n=8)
    p.cylinder((x0, y, z + h * 0.5), (x1, y, z + h * 0.5), 0.017, mat, n=8)
    if toe:
        bx(p, x0, x1, y - 0.004, y + 0.004, z, z + 0.10, mat)


def stair(p, x0, x1, y_top, height, run_dir, tread=0.28, rise=None, mat='Grating', frame='Frame'):
    """Steps from a deck at `height` down to the floor, leaving the deck edge y_top in direction run_dir (+-1
    along y): grating treads between two stringers."""
    n = max(2, round(height / (rise or 0.18)))
    r = height / n
    for i in range(1, n):
        z = height - i * r
        y = y_top + run_dir * (i - 1) * tread
        bx(p, x0 + 0.04, x1 - 0.04, y, y + run_dir * tread, z - 0.03, z, mat)
    yb = y_top + run_dir * (n - 1) * tread
    for x in (x0, x1 - 0.04):
        prof = [(y_top, height), (y_top, height - 0.18), (yb, 0.0), (yb + run_dir * 0.18, 0.0)]
        p.extrude([(a, b) for a, b in prof], 'X', x, x + 0.04, frame)


# =============================================================================
# preview props
# =============================================================================

def append(blend, names):
    if not os.path.exists(blend):
        return {}
    with bpy.data.libraries.load(blend, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n in names]
        asked = list(dst.objects)
    # keyed by the name asked for: a second append of the same object comes in as '<name>.001'
    return {n: o for n, o in zip(asked, dst.objects) if o is not None}


def _detach(ob, M_):
    ob.parent = None
    ob.data = ob.data.copy()
    ob.data.transform(M_)
    ob.matrix_world = Matrix.Identity(4)
    ob.hide_render = True
    return ob


def load_kit_mesh(kit, mesh):
    """A baked kit piece's mesh (e.g. 'SkidConveyor', 'Skid_LOD0') from build/<kit>.blend, back in the authored
    frame (render only; None when the kit was not built)."""
    got = append(os.path.join(BUILD_DIR, f'{kit}.blend'), [mesh])
    ob = got.get(mesh)
    return _detach(ob, R180.inverted()) if ob else None


def load_skid():
    """The Skid's LOD0 from build/SkidConveyor.blend (build skid_conveyor.py first)."""
    return load_kit_mesh('SkidConveyor', 'Skid_LOD0')


def load_bed():
    """The RollerBed_6m's LOD0 from build/SkidConveyor.blend: spans authored y [0, 6]."""
    return load_kit_mesh('SkidConveyor', 'RollerBed_6m_LOD0')


def load_body(texture_set=None):
    """The CarBody's LOD0 from build/CarBody.blend, nose along authored +Y, in a texture set ('Primer',
    'BodyInWhite', 'Red', ...; None = white).  Render only."""
    got = append(os.path.join(BUILD_DIR, 'CarBody.blend'), ['CarBody_LOD0'])
    ob = got.get('CarBody_LOD0')
    if ob is None:
        return None
    _detach(ob, R180)                        # the .blend holds the car turned for export (nose on -Y)
    if texture_set and ob.data.materials:
        m = ob.data.materials[0].copy()
        for n in m.node_tree.nodes:
            if n.type != 'TEX_IMAGE' or not n.image:
                continue
            for key in ('_Albedo.png', '_MetallicSmoothness.png', '_Emission.png'):
                if n.image.name.endswith(key) or (n.image.filepath and n.image.filepath.endswith(key)):
                    f = os.path.join(CARBODY_DIR, f'CarBody_{texture_set}{key}')
                    if os.path.exists(f):
                        img = bpy.data.images.load(f, check_existing=True)
                        img.colorspace_settings.name = n.image.colorspace_settings.name
                        img.alpha_mode = n.image.alpha_mode
                        n.image = img
        ob.data.materials[0] = m
    return ob


def put(coll, src, M_):
    if src is None:
        return None
    c = src.copy()
    coll.objects.link(c)
    c.hide_render = False
    c.matrix_world = M_
    return c


def carried_body(coll, skid, body, M_):
    """A skid (root at M_) with a body on its BodySocket."""
    put(coll, skid, M_)
    put(coll, body, M_ @ Matrix.Translation((0, 0, BODY_Z)))


def interior_light(coll, loc, power=600, size=2.0, color=(1.0, 0.93, 0.82)):
    ld = bpy.data.lights.new('Inside', 'AREA')
    ld.size = size
    ld.energy = power
    ld.color = color
    ob = bpy.data.objects.new('Inside', ld)
    coll.objects.link(ob)
    ob.location = loc
    return ob
