"""
SimuLean asset: patient transport stretcher (emergency / transfer trolley) -- moves a lying patient between
the emergency department, imaging and the wards.  A second variant is the ambulance stretcher (below).

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/stretcher.py -- [--variant transport|ambulance]
            [--bake 2048] [--save 1024] [--quick] [--cpu] [--look] [--out DIR]

Outputs
    Assets/SimuLean.Unity/Art/Models/Stretcher/Stretcher.fbx   (+ 5 PNG maps)
    Tools/Blender/build/Stretcher.blend

Real-world reference: hydraulic emergency stretchers -- platform 1.95 x 0.68 m on a single central column,
deck 0.60 .. 0.90 m, 200 mm castors, folding side rails, push handles and an IV pole at the head end, an oxygen
cylinder holder under the deck.  Hospital palette (hospital_parts), no marks.

Variant `--variant ambulance` (model AmbulanceStretcher, specs/AmbulanceStretcher.json): the same script with other
numbers and an undercarriage of four telescoping leg posts instead of the central column -- a power-load ambulance
cot: 0.56 m wide, deck top 0.88 m (RiderSocket 0.89), lift -0.20 .. 0 (deck down to 0.68 m, the vehicle's 0.70 m
sill), 200 mm castors on a 1.40 m wheelbase, a crossed X-frame under four telescoping posts, a green pad,
load wheels at the foot end, a telescoping push bar and straps; no oxygen cylinder or IV pole.  The vehicle's
tail-lift platform is level at the sill height, so the cot rolls on and off without a breakover (`--look` prints the
sill and the deck clearance to it).  Same node names and axes; the root is `AmbulanceStretcher`.

Frame as the vehicles: authored front = -Y (Unity +Z = the travel direction: the foot end goes first), +Z up
(Unity +Y), origin on the floor at the stretcher centre.

Animation hierarchy (Unity names; every name is a bare Transform with <name>_LOD0/1/2 meshes under it):
    Stretcher               root, on the floor at the centre
    |- Body                 base, castors, column shroud, oxygen holder (static)
    |- Lift                 platform, pad, rails, handles, IV pole, pivot (0, DECK_Z, 0): translate along local Y
    |   |                   (-0.20 .. +0.10; ambulance -0.20 .. 0)
    |   |- Backrest         head section, hinge (0, HINGE_Y, DECK_Z): rotate about local X (0 .. +70 deg raises it)
    |   '- RiderSocket    on the pad, hips (0, DECK_Z + PAD_T + 0.01, -0.05): 0.89 m in both variants
    '- DriverSocket         where the pushing porter / crew stands, behind the head end (0, 0, -DRIVER_Y)
"""

import os
import sys
from math import radians

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import station_parts as SP                  # noqa: E402
import hospital_parts as HP                 # noqa: E402

VARIANTS = {
    'transport': dict(NAME='Stretcher', AMB=False, DECK_Z=0.80, PAD_T=0.08, HALF_W=0.34, Y_FOOT=-0.98, Y_HEAD=0.98,
                      HINGE_Y=0.25, WHEELBASE=0.80, DRIVER_Y=1.30),
    'ambulance': dict(NAME='AmbulanceStretcher', AMB=True, DECK_Z=0.82, PAD_T=0.06, HALF_W=0.28, Y_FOOT=-0.97,
                      Y_HEAD=0.97, HINGE_Y=0.20, WHEELBASE=0.70, DRIVER_Y=1.30),
}
NAME = 'Stretcher'
AMB = False
DECK_Z = 0.80
PAD_T = 0.08
HALF_W = 0.34
Y_FOOT, Y_HEAD = -0.98, 0.98
HINGE_Y = 0.25
WHEELBASE = 0.80                 # castor centres at y = +-WHEELBASE
DRIVER_Y = 1.30
CASTER_R = 0.10
LIFT_MIN = -0.20                 # lowest deck, both variants
BELLY_Z = 0.22                   # ambulance chassis underside above the floor


def sill_height():
    """The ambulance's loading sill (tail-lift platform height): specs/Ambulance.json, sockets.UnloadSocket[1]."""
    import simulean_look as L
    return float(L.socket('Ambulance', 'UnloadSocket')[1])


MATS = {}


def set_variant(v):
    """Rebind the module's dimensions to variant `v` (the builders read them as globals)."""
    globals().update(VARIANTS[v])


def build_materials():
    MATS.update(HP.materials(M))
    MATS['PadGreen'] = M.plastic('PadGreen', color=(0.07, 0.30, 0.20), rough=0.55, grain=0.12)


def mk(name, fn, bevel=0.003):
    return HP.mk(MATS, name, fn, bevel)


def build_body_ambulance():
    """Chassis with four telescoping leg posts (outer tubes here, inner tubes on the Lift)."""
    def f(p):
        x = 0.235
        for y in (-WHEELBASE, WHEELBASE):                                    # castors + cross tubes
            for sx in (1, -1):
                HP.caster(p, sx * x, y, CASTER_R, top=0.27)
            p.box_minmax((-x, y - 0.025, BELLY_Z), (x, y + 0.025, BELLY_Z + 0.05), 'Grey')
        for sx in (1, -1):                                                   # long chassis tubes, outer leg tubes
            p.box_minmax((sx * x - 0.02, -WHEELBASE, BELLY_Z), (sx * x + 0.02, WHEELBASE, BELLY_Z + 0.05), 'Grey')
            for y in (-0.52, 0.52):                                          # sleeves for the telescoping posts
                p.box_minmax((sx * x - 0.035, y - 0.035, 0.34), (sx * x + 0.035, y + 0.035, 0.50), 'Shroud')
                p.box_minmax((sx * x - 0.038, y - 0.038, 0.46), (sx * x + 0.038, y + 0.038, 0.50), 'Teal')  # collar
            # crossed X-frame legs between the chassis and the sleeves, a pivot bolt where they cross
            p.cylinder((sx * x, -0.52, 0.255), (sx * x, 0.52, 0.40), 0.014, 'Chrome', n=10)
            p.cylinder((sx * x, 0.52, 0.255), (sx * x, -0.52, 0.40), 0.014, 'Chrome', n=10)
            p.cylinder((sx * x - 0.02, 0.0, 0.3275), (sx * x + 0.02, 0.0, 0.3275), 0.022, 'Grey', n=12)
            p.box_minmax((sx * 0.30 - 0.03, WHEELBASE - 0.08, 0.30), (sx * 0.30 + 0.03, WHEELBASE + 0.02, 0.32),
                         'Teal')                                             # brake pedals at the head castors
    return mk('Body', f)


def build_body():
    if AMB:
        return build_body_ambulance()

    def f(p):
        p.extrude(K.rrect(0.62, 0.08, 0.035, 4, 0.0, 0.31), 'Y', -0.85, 0.85, 'Shroud')    # base shroud
        for y in (-0.80, 0.80):
            for sx in (1, -1):
                HP.caster(p, sx * 0.25, y, CASTER_R, top=0.27)
        p.box_minmax((-0.13, -0.16, 0.35), (0.13, 0.16, DECK_Z - 0.30), 'Shroud')          # column bellows
        for k in range(6):
            z = 0.38 + k * (DECK_Z - 0.71) / 5
            p.box_minmax((-0.135, -0.165, z), (0.135, 0.165, z + 0.012), 'Grey')
        for sx in (1, -1):                                                                  # pedals
            p.box_minmax((sx * 0.31 - 0.03, -0.10, 0.30), (sx * 0.31 + 0.03, 0.10, 0.32), 'Teal')
        # oxygen cylinder in its holder, lying under the deck on the base
        p.cylinder((0.18, -0.60, 0.48), (0.18, 0.20, 0.48), 0.07, 'Teal', n=18)
        p.cylinder((0.18, 0.20, 0.48), (0.18, 0.27, 0.48), 0.03, 'Chrome', n=12)
        for y in (-0.45, 0.05):
            p.box_minmax((0.10, y - 0.015, 0.39), (0.26, y + 0.015, 0.42), 'Grey')
    return mk('Body', f)


def side_rail(p, y0, y1, sx, z0):
    """Folding tube rail (raised)."""
    x = sx * (HALF_W + 0.03)
    for z in (z0 + 0.12, z0 + 0.26):
        p.cylinder((x, y0, z), (x, y1, z), 0.012, 'Chrome', n=10)
    for y in (y0 + 0.05, (y0 + y1) / 2, y1 - 0.05):
        p.cylinder((x, y, z0 - 0.02), (x, y, z0 + 0.27), 0.010, 'Chrome', n=8)


def build_lift_ambulance():
    z = DECK_Z

    def f(p):
        x = 0.235
        for sx in (1, -1):                                                   # inner leg tubes + side frame
            for y in (-0.52, 0.52):
                p.box_minmax((sx * x - 0.026, y - 0.026, z - 0.40), (sx * x + 0.026, y + 0.026, z - 0.08), 'Chrome')
            p.box_minmax((sx * x - 0.03, Y_FOOT, z - 0.10), (sx * x + 0.03, Y_HEAD, z - 0.04), 'White')
        for y in (-0.52, 0.52):                                              # cross tubes
            p.box_minmax((-x, y - 0.02, z - 0.09), (x, y + 0.02, z - 0.05), 'Grey')
        p.extrude(K.rrect(2 * HALF_W, PAD_T, 0.03, 4, 0.0, z + PAD_T / 2), 'Y', Y_FOOT + 0.02, HINGE_Y - 0.005,
                  'PadGreen')
        p.box_minmax((-HALF_W + 0.03, Y_FOOT + 0.04, z - 0.04), (HALF_W - 0.03, HINGE_Y - 0.01, z), 'White')
        for sx in (1, -1):
            side_rail(p, Y_FOOT + 0.25, Y_HEAD - 0.25, sx, z)               # fold-down side rails
            p.cylinder((sx * (x + 0.05), Y_FOOT + 0.06, z - 0.07), (sx * (x + 0.095), Y_FOOT + 0.06, z - 0.07),
                       0.05, 'Rubber', n=16)                                 # load wheels at the foot end
            p.cylinder((sx * (x + 0.04), Y_FOOT + 0.06, z - 0.07), (sx * (x + 0.10), Y_FOOT + 0.06, z - 0.07),
                       0.02, 'Chrome', n=10)
            HP.tube_path(p, [(sx * 0.20, Y_HEAD - 0.05, z - 0.05), (sx * 0.20, Y_HEAD + 0.10, z - 0.05),
                             (sx * 0.20, Y_HEAD + 0.10, z + 0.14)], 0.016, 'Chrome')    # push bar posts
        p.cylinder((-0.20, Y_HEAD + 0.10, z + 0.14), (0.20, Y_HEAD + 0.10, z + 0.14), 0.016, 'Chrome', n=10)
        p.cylinder((-0.17, Y_HEAD + 0.10, z + 0.14), (-0.05, Y_HEAD + 0.10, z + 0.14), 0.021, 'Black', n=12)
        p.cylinder((0.05, Y_HEAD + 0.10, z + 0.14), (0.17, Y_HEAD + 0.10, z + 0.14), 0.021, 'Black', n=12)
        for y in (0.00, -0.30, -0.62):                                       # chest, hip, knee straps + buckles
            p.box_minmax((-HALF_W - 0.004, y - 0.025, z + PAD_T - 0.015), (HALF_W + 0.004, y + 0.025,
                                                                          z + PAD_T - 0.005), 'Grey')
            p.box_minmax((-0.025, y - 0.03, z + PAD_T - 0.005), (0.025, y + 0.03, z + PAD_T + 0.006), 'Chrome')
        p.box_minmax((-0.18, Y_FOOT - 0.006, z - 0.09), (0.18, Y_FOOT, z - 0.04), 'Teal')      # foot label strip
    return mk('Lift', f)


def build_lift():
    if AMB:
        return build_lift_ambulance()
    z = DECK_Z

    def f(p):
        p.box_minmax((-0.10, -0.13, DECK_Z - 0.45), (0.10, 0.13, z - 0.08), 'Chrome')       # inner column
        p.extrude(K.rrect(2 * HALF_W + 0.04, 0.10, 0.03, 3, 0.0, z - 0.06), 'Y', Y_FOOT, Y_HEAD, 'White')  # frame
        p.extrude(K.rrect(2 * HALF_W, PAD_T, 0.035, 4, 0.0, z + PAD_T / 2), 'Y', Y_FOOT + 0.02, HINGE_Y - 0.005,
                  'Vinyl')
        for sx in (1, -1):
            side_rail(p, Y_FOOT + 0.20, Y_HEAD - 0.20, sx, z)
        # push handles at the head end, bumpers at the corners
        for sx in (1, -1):
            HP.tube_path(p, [(sx * 0.28, Y_HEAD - 0.02, z - 0.04), (sx * 0.28, Y_HEAD + 0.12, z - 0.04),
                             (sx * 0.28, Y_HEAD + 0.12, z + 0.22)], 0.016, 'Chrome')
            p.cylinder((sx * 0.28, Y_HEAD + 0.12, z + 0.08), (sx * 0.28, Y_HEAD + 0.12, z + 0.20), 0.020, 'Black',
                       n=12)                                                                  # grips
            for y in (Y_FOOT, Y_HEAD):
                p.cylinder((sx * (HALF_W + 0.02), y, z - 0.10), (sx * (HALF_W + 0.02), y, z - 0.02), 0.035,
                           'Grey', n=14)
        # IV pole (head, right) with a two-hook top
        x, y = HALF_W + 0.02, Y_HEAD - 0.03
        p.cylinder((x, y, z - 0.02), (x, y, z + 1.00), 0.012, 'Chrome', n=10)
        HP.tube_path(p, [(x - 0.10, y, z + 0.94), (x - 0.10, y, z + 1.00), (x + 0.10, y, z + 1.00),
                         (x + 0.10, y, z + 0.94)], 0.006, 'Chrome', n=8)
        p.box_minmax((-0.18, Y_FOOT - 0.006, z - 0.08), (0.18, Y_FOOT, z - 0.03), 'Teal')     # foot label strip
    return mk('Lift', f)


def build_backrest():
    z = DECK_Z

    def f(p):
        p.extrude(K.rrect(2 * HALF_W, PAD_T, 0.035, 4, 0.0, z + PAD_T / 2), 'Y', HINGE_Y + 0.005, Y_HEAD - 0.02,
                  'PadGreen' if AMB else 'Vinyl')
        p.box_minmax((-HALF_W + 0.02, HINGE_Y + 0.01, z - 0.015), (HALF_W - 0.02, Y_HEAD - 0.03, z), 'Grey')
        p.extrude(K.rrect(0.38 if AMB else 0.45, 0.08, 0.035, 4, 0.0, z + PAD_T + 0.04), 'Y', Y_HEAD - 0.36,
                  Y_HEAD - 0.08, 'Linen')                                                    # pillow
    return mk('Backrest', f)


def build_stretcher():
    build_materials()
    return [build_body(), build_lift(), build_backrest()]


LOD_PLAN = {'Body': (0.45, 0.15), 'Lift': (0.45, 0.15), 'Backrest': (0.45, 0.15)}
TEXEL_WEIGHTS = {'Body': 0.9, 'Lift': 1.0, 'Backrest': 1.0}


def nodes():
    return {'Body': ((0, 0, 0), NAME),
            'Lift': ((0, 0, DECK_Z), NAME),
            'Backrest': ((0, HINGE_Y, DECK_Z), 'Lift'),
            'RiderSocket': ((0, -0.05, DECK_Z + PAD_T + 0.01), 'Lift'),
            'DriverSocket': ((0, DRIVER_Y, 0), NAME)}


def build_preview():
    objs = build_stretcher()
    import bpy
    from mathutils import Matrix
    for o in objs:
        if o.name == 'Backrest':
            piv = Matrix.Translation((0, HINGE_Y, DECK_Z))
            o.matrix_world = piv @ Matrix.Rotation(radians(30), 4, 'X') @ piv.inverted() @ o.matrix_world
    bpy.context.view_layer.update()
    return objs


def sill_check(lods):
    """--look figures for the ambulance variant: the tail-lift platform is level at the sill, so the cot rolls on and
    off with no breakover; its lowest deck must sit at the sill (a hand-over without lifting)."""
    sill = sill_height()
    lo_deck = DECK_Z + PAD_T + LIFT_MIN
    belly = 9.0
    for name, ls in lods.items():
        if name != 'Body':
            continue
        ob = ls[0]
        for v in ob.data.vertices:
            w = ob.matrix_world @ v.co
            if abs(w.y) < WHEELBASE - 0.12 and w.z > 0.15:
                belly = min(belly, w.z)
    info = [f'sill (tail-lift platform, level) {sill:.2f} m; castor radius {CASTER_R:.2f} m, wheelbase {2 * WHEELBASE:.2f} m',
            f'deck top: rest {DECK_Z + PAD_T:.2f}, lowest {lo_deck:.2f} m; lowest minus sill {lo_deck - sill:+.3f} m',
            f'chassis clearance between the wheels      {belly:.3f} m']
    return info, lo_deck - sill


def preview(lods):
    info, d = sill_check(lods)
    return dict(info=info, values={'deck_top': DECK_Z + PAD_T, 'deck_low_minus_sill': d})


def _variant():
    argv = sys.argv
    if '--variant' in argv:
        i = argv.index('--variant')
        v = argv[i + 1]
        del argv[i:i + 2]
        return v
    return 'transport'


if __name__ == '__main__':
    set_variant(_variant())
    SP.station_main(NAME, build_stretcher, LOD_PLAN, nodes(), TEXEL_WEIGHTS, preview=preview if AMB else None)
