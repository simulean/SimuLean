"""
SimuLean asset: airport check-in desk with its weigh belt and injector -- one module of a check-in row.  A passenger puts a
bag on the weigh belt, an agent behind the counter weighs and tags it, the injector lifts it onto the collector behind.
Generic: no marks, no text.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/checkin_desk.py -- [--look] [--baked] [--quick]
            [--bake 2048] [--save 1024] [--cpu] [--out DIR]

Outputs
    Assets/SimuLean.Unity/Art/Models/CheckInDesk/CheckInDesk.fbx   (+ 5 PNG maps)
    Tools/Blender/build/CheckInDesk.blend

Spec: Tools/Blender/specs/CheckInDesk.json (every size and socket is read from it).

Frame: a station with its front (the passengers) on Unity -Z.  Authored front = -Y, exported turned 180 deg
(station_parts.STATION_TURN), so Unity (x, y, z) = authored (x, z, y); coordinates below are Unity ones.  Origin on the
floor at the centre of the 2.0 x 3.1 footprint.  The bag travels along +Z, to the collector that runs along X behind the
+Z edge.

Tiling: exactly 2.0 wide, nothing reaches past x = -1.0 / +1.0, so modules at a 2.0 pitch along X touch: the counter
fills x -1.0 .. 0.1, the belt unit x 0.1 .. 1.0 (0.75 clear between two 75 mm guards).  A second row stands turned
180 deg about the vertical on the other side of the collector.

Depth: the injector is 1.6 m along its slope; rising from 0.35 to 0.80 that is 16.3 deg and 1.535 m in plan, which leaves
1.565 m of the 3.1 m for the weigh belt: 1.500 m of belt between its front casing and the gap before the injector.

Hierarchy (every name is a bare Transform; Body and Sign carry <name>_LOD0/1/2 meshes)
    CheckInDesk                 root
    |- Body                     counter, worktop, chair, belts, guards, sign post (static)
    |- Sign                     the lit face of the overhead sign, blank and near white, a renderer of its own: a view
    |                           sets its colour or picture; it faces -Z
    |- Path_1                   (0.55, 0.35, -0.750) where the bag is put down, centre of the weigh belt
    |- Path_2                   (0.55, 0.35, 0.015) weigh belt -> injector
    |- Path_3                   (0.55, 0.80, 1.55) end of the injector, over the edge of the footprint
    |- Place_Occupant_Stand_0   the passenger, 0.6 in front of the ledge, looking at the counter (+Z)
    '- Place_Staff_Sit_0        the agent, at the hips (seat height 0.50), looking at the passenger (-Z)
Nothing moves: a view moves the bag along the path; the belts have no moving node.

People look along a place's own -Z in the library (place_turns.py), so the passenger's place is turned 180 deg and the
agent's is not.
"""

import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import simulean_look as L                   # noqa: E402
import station_parts as SP                  # noqa: E402
from simulean_kit import Part, V, fillet, fillet_closed  # noqa: E402

NAME = 'CheckInDesk'

HX, HY = L.value(NAME, 'width') / 2, L.value(NAME, 'depth') / 2
TOP = L.load_spec(NAME)['size'][1]


def _at(key):
    x, y, z = L.socket(NAME, key)            # Unity -> authored for a station
    return (x, z, y)


PATH = [_at(f'Path_{i}') for i in (1, 2, 3)]
PASSENGER, AGENT = _at('Place_Occupant_Stand_0'), _at('Place_Staff_Sit_0')

# counter
CX0, CX1 = -HX, -HX + L.value(NAME, 'counter_width')
CXM = (CX0 + CX1) / 2
LEDGE_Z, WORK_Z = L.value(NAME, 'ledge_height'), L.value(NAME, 'worktop_height')
LEDGE_Y = (-HY, -HY + 0.34)
SHELL_Y = -HY + 0.055                        # front of the panels, under the ledge's overhang
WORK_Y = (LEDGE_Y[1] - 0.02, -HY + 0.86)
SIDE = 0.015                                 # the counter's sides stand back from the module's edge

# belt unit
BX = PATH[0][0]                              # its centre line
CLEAR = L.value(NAME, 'belt_clear_width')
BELT_Z, END_Z = PATH[0][2], PATH[2][2]
JOINT = PATH[1][1]
GAP = 0.015                                  # half the gap between the weigh belt and the injector
WEIGH_Y = (-HY + 0.050, JOINT - GAP)
RUN, RISE = HY - JOINT, END_Z - BELT_Z
SLOPE = math.atan2(RISE, RUN)
NOSE = 0.028                                 # radius of the belts' ends (roller and belt)

SIGN = dict(z=(2.05, 2.41), hw=0.47, y=-HY + 0.39)
POST = dict(x=CX0 + 0.088, y=SIGN['y'] + 0.070, hx=0.040, hy=0.030)      # offset: clear of the agent's view

MATS = {}


def stainless(name):
    """Brushed stainless sheet: even and light, a fine horizontal grain (the shared steel's stains read as rust on large panels)."""
    nb = K.NB(M._new(name))
    grain = nb.noise(1.0, 3, 0.6, aniso=(260, 6, 260))
    tone = nb.mr(nb.noise(2.2, 3), 0.3, 0.7, 0.95, 1.04)
    rough = nb.mr(grain, 0.3, 0.7, 0.27, 0.37)
    return K.finalize_material(nb, nb.multc((0.60, 0.605, 0.61), nb.vec(tone, tone, tone)), rough, 0.95,
                               nb.bump(grain, 0.04, 0.0004))


def belt_cover(name):
    """Black rubber belt with a raised diamond grip, 40 x 60 mm, evenly worn."""
    nb = K.NB(M._new(name))
    x, y, z = nb.xyz(nb.obj)

    def line(sign):
        t = nb.m('FRACT', nb.m('ADD', nb.m('DIVIDE', x, 0.04), nb.m('MULTIPLY', nb.m('DIVIDE', y, 0.06), sign)))
        return nb.mr(nb.m('ABSOLUTE', nb.m('SUBTRACT', t, 0.5)), 0.42, 0.47)
    d = nb.m('MAXIMUM', line(1.0), line(-1.0))
    tone = nb.mr(nb.noise(3.0, 5, 0.6), 0.3, 0.7, 0.85, 1.2)
    col = nb.multc(nb.mixc(d, (0.022, 0.022, 0.023), (0.040, 0.040, 0.041)), nb.vec(tone, tone, tone))
    return K.finalize_material(nb, col, nb.mixf(d, 0.75, 0.6), 0.0, nb.bump(d, 0.6, 0.0015))


def build_materials():
    MATS.update({
        'Panel': M.paint('Panel', (0.60, 0.61, 0.60), rough=0.38, wear=0.12, dirt=0.4),
        'Frame': M.paint('Frame', (0.040, 0.046, 0.054), rough=0.42, wear=0.12, dirt=0.4),
        'Oak': M.wood('Oak', (0.42, 0.27, 0.145), grain='x', rough=0.42, dirt=0.15),
        # upright grain: the panel turns the corner, where a grain along x would show as end grain
        'Veneer': M.wood('Veneer', (0.42, 0.27, 0.145), grain='z', rough=0.42, dirt=0.0),
        'Work': M.plastic('Work', color=(0.36, 0.37, 0.37), rough=0.5),
        'Inox': stainless('Inox'),
        'Belt': belt_cover('Belt'),
        'Roller': M.dark_steel('Roller', color=(0.62, 0.63, 0.64), rough=0.25, metal=0.95),
        'Black': M.plastic('Black'),
        'Rubber': M.rubber('Rubber'),
        'Seat': M.plastic('Seat', color=(0.045, 0.075, 0.115), rough=0.9, grain=0.2),
        'Screen': M.lens('Screen', (0.10, 0.25, 0.40)),
        'Digits': M.lens('Digits', (1.0, 0.16, 0.03)),
        'SignFace': M.lens('SignFace', (0.74, 0.86, 0.97)),
        'Paper': M.plastic('Paper', color=(0.80, 0.80, 0.78), rough=0.6, grain=0.02),
        'Red': M.lens('Red', (1.0, 0.05, 0.02), emit=0.25),
        'Yellow': M.paint('Yellow', (0.95, 0.70, 0.02), rough=0.4, wear=0.2),
    })


def mk(name, fn, bevel=0.003, seg=1):
    p = Part(name)
    fn(p)
    ob = p.build(MATS)
    K.finish(ob, bevel, seg, 40, 40)
    return ob


# =============================================================================
# the counter
# =============================================================================

def wrap(p, inset, z0, z1, y_back, mat, r=0.11, t=0.022):
    """A panel wrapped round the counter's front: a U in plan with rounded corners, t thick."""
    x0, x1, yf = CX0 + SIDE + inset, CX1 - SIDE - inset, SHELL_Y + inset
    out = fillet([(x0, y_back, 0), (x0, yf, 0), (x1, yf, 0), (x1, y_back, 0)], r, 4)
    inn = fillet([(x0 + t, y_back, 0), (x0 + t, yf + t, 0), (x1 - t, yf + t, 0), (x1 - t, y_back, 0)], r - t, 4)
    prof = [(q.x, q.y) for q in out] + [(q.x, q.y) for q in reversed(inn)]
    p.extrude(prof, 'Z', z0, z1, mat)


def counter(p):
    yb = LEDGE_Y[1] - 0.02
    # recessed stainless plinth, a dark core, three panels wrapped round it with shadow gaps between them
    p.box_minmax((CX0 + 0.05, SHELL_Y + 0.045, 0.0), (CX1 - 0.05, yb - 0.01, 0.11), 'Inox')
    p.box_minmax((CX0 + 0.045, SHELL_Y + 0.03, 0.11), (CX1 - 0.045, yb - 0.01, LEDGE_Z - 0.04), 'Frame')
    zs = [0.10, 0.405, 0.71, LEDGE_Z - 0.055]
    for i in range(3):
        wrap(p, 0.0, zs[i] + (0.014 if i else 0.0), zs[i + 1], yb, 'Veneer' if i == 2 else 'Panel')
    # a rubber bumper where trolleys and bags knock
    with p.no_bevel():
        path = fillet([(CX0 + SIDE, yb - 0.02, 0.30), (CX0 + SIDE, SHELL_Y - 0.002, 0.30),
                       (CX1 - SIDE, SHELL_Y - 0.002, 0.30), (CX1 - SIDE, yb - 0.02, 0.30)], 0.11, 4)
        p.sweep(path, [(-0.013, -0.028), (0.007, -0.028), (0.013, -0.016), (0.013, 0.016), (0.007, 0.028), (-0.013, 0.028)],
                'Rubber')
    # transaction ledge, its corners rounded, with a steel edge under it
    r = 0.06
    for z0, z1, d, mat in ((LEDGE_Z - 0.040, LEDGE_Z - 0.028, 0.012, 'Inox'), (LEDGE_Z - 0.028, LEDGE_Z, 0.0, 'Oak')):
        prof = fillet_closed([(CX0 + d, LEDGE_Y[1]), (CX0 + d, LEDGE_Y[0] + d), (CX1 - d, LEDGE_Y[0] + d), (CX1 - d, LEDGE_Y[1])],
                             [0, r, r, 0], 3)
        p.extrude(prof, 'Z', z0, z1, mat)
    # the sides step down to the worktop behind
    yw = WORK_Y[1]
    for x in (CX0 + SIDE, CX1 - SIDE - 0.028):
        prof = fillet_closed([(yb - 0.02, 0.0), (yw - 0.03, 0.0), (yw - 0.03, WORK_Z - 0.03), (yb + 0.11, WORK_Z - 0.03),
                              (yb + 0.11, WORK_Z + 0.10), (yb + 0.04, LEDGE_Z - 0.04), (yb - 0.02, LEDGE_Z - 0.04)],
                             [0, 0, 0, 0, 0.03, 0.05, 0], 2)
        p.extrude(prof, 'X', x, x + 0.028, 'Panel')
    p.box_minmax((CX0 + SIDE, WORK_Y[0], WORK_Z - 0.03), (CX1 - SIDE, WORK_Y[1], WORK_Z), 'Work')
    p.box_minmax((CX0 + SIDE, yw - 0.004, WORK_Z - 0.032), (CX1 - SIDE, yw + 0.004, WORK_Z + 0.002), 'Black')      # edge strip
    # drawers under the worktop, on the side away from the belt
    dx0, dx1, dy1 = CX0 + 0.05, CX0 + 0.36, yw - 0.05
    p.box_minmax((dx0, yb, 0.05), (dx1, dy1, WORK_Z - 0.05), 'Panel')
    for z0, z1 in ((0.07, 0.36), (0.37, 0.52), (0.53, 0.68)):
        p.box_minmax((dx0 + 0.008, dy1, z0), (dx1 - 0.008, dy1 + 0.014, z1), 'Panel')
        p.box_minmax((dx0 + 0.09, dy1 + 0.014, z1 - 0.035), (dx1 - 0.09, dy1 + 0.026, z1 - 0.022), 'Inox')
    p.box_minmax((CX0 + 0.40, yb - 0.008, 0.30), (CX1 - 0.06, yb + 0.004, WORK_Z - 0.05), 'Black')        # cable tray cover


def agent_side(p):
    """What the agent works with: screen, keyboard, tag printer, boarding-pass printer, scanner; they sit on the +Y side."""
    x, z, y = AGENT[0], WORK_Z, WORK_Y[0]
    # screen on its foot, tilted a little back, facing the agent
    p.box_minmax((x - 0.11, y + 0.05, z), (x + 0.11, y + 0.21, z + 0.012), 'Black')
    p.box_minmax((x - 0.022, y + 0.085, z), (x + 0.022, y + 0.105, z + 0.22), 'Black')
    tilt = K.Matrix.Rotation(math.radians(8), 4, 'X')
    p.box((x, y + 0.125, z + 0.285), (0.52, 0.030, 0.31), 'Black', rot=tilt)
    c = V((x, y + 0.125, z + 0.285)) + tilt @ V((0, 0.0165, 0.004))
    with p.no_bevel():
        p.box(c, (0.495, 0.004, 0.280), 'Screen', rot=tilt)
    p.box_minmax((x - 0.21, y + 0.335, z), (x + 0.21, y + 0.465, z + 0.018), 'Black')
    with p.no_bevel():                       # key rows
        for k in range(3):
            p.box_minmax((x - 0.195, y + 0.350 + 0.037 * k, z + 0.018), (x + 0.195, y + 0.379 + 0.037 * k, z + 0.024), 'Frame')
    p.box_minmax((x + 0.25, y + 0.36, z), (x + 0.31, y + 0.46, z + 0.028), 'Black')                       # mouse
    # bag-tag printer beside the belt: body, sloped lid, a tag coming out
    tx = CX1 - 0.125
    prof = [(y + 0.05, z), (y + 0.27, z), (y + 0.27, z + 0.10), (y + 0.20, z + 0.19), (y + 0.05, z + 0.19)]
    p.extrude(prof, 'X', tx - 0.075, tx + 0.075, 'Panel')
    p.box_minmax((tx - 0.055, y + 0.262, z + 0.055), (tx + 0.055, y + 0.274, z + 0.085), 'Black')
    with p.no_bevel():
        p.sweep([(tx, y + 0.262, z + 0.070), (tx, y + 0.310, z + 0.068), (tx, y + 0.350, z + 0.040), (tx, y + 0.370, z + 0.004)],
                [(-0.027, -0.001), (0.027, -0.001), (0.027, 0.001), (-0.027, 0.001)], 'Paper', side=(1, 0, 0))
    # boarding-pass printer on the other side
    bx = CX0 + 0.235                         # clear of the sign's post
    p.box_minmax((bx - 0.10, y + 0.06, z), (bx + 0.10, y + 0.30, z + 0.13), 'Black')
    p.box_minmax((bx - 0.075, y + 0.296, z + 0.075), (bx + 0.075, y + 0.306, z + 0.095), 'Work')


def chair(p):
    """Swivel chair; the agent looks towards -Y."""
    x, y, sz = AGENT
    with p.no_bevel():
        for k in range(5):
            a = 2 * math.pi * k / 5 + math.pi / 2
            ex, ey = x + 0.29 * math.cos(a), y + 0.29 * math.sin(a)
            p.sweep([(x, y, 0.105), (ex, ey, 0.072)], [(-0.02, -0.014), (0.02, -0.014), (0.012, 0.014), (-0.012, 0.014)], 'Black')
            p.cylinder((ex - 0.02, ey, 0.03), (ex + 0.02, ey, 0.03), 0.03, 'Rubber', n=8)
        p.cylinder((x, y, 0.08), (x, y, sz - 0.09), 0.028, 'Inox', n=10)
        p.box_minmax((x - 0.10, y - 0.10, sz - 0.10), (x + 0.10, y + 0.10, sz - 0.072), 'Black')
        # cushions: rounded lofts
        rings = [[V((x + u, y - 0.01 + v, z)) for u, v in K.rrect(0.48 - 2 * i, 0.47 - 2 * i, 0.10, 3)]
                 for i, z in ((0.03, sz - 0.075), (0.0, sz - 0.050), (0.0, sz - 0.022), (0.035, sz))]
        p.loft(rings, 'Seat')
        for z0, z1 in ((sz - 0.09, sz + 0.24),):
            p.sweep([(x, y + 0.08, z0), (x, y + 0.27, z0 + 0.01), (x, y + 0.285, z1)],
                    [(-0.025, -0.008), (0.025, -0.008), (0.025, 0.008), (-0.025, 0.008)], 'Black', side=(1, 0, 0))
        rings = [[V((x + u, y + yy + 0.10 * (v / 0.48) ** 2, sz + 0.36 + v)) for u, v in K.rrect(0.44 - 2 * i, 0.44 - 2 * i, 0.09, 3)]
                 for i, yy in ((0.03, 0.205), (0.0, 0.220), (0.0, 0.245), (0.03, 0.262))]
        p.loft(rings, 'Seat')


ZERO = ((0, 0, 1, 0), (0, 2, 1, 2), (0, 0, 0, 1), (0, 1, 0, 2), (1, 0, 1, 1), (1, 1, 1, 2))      # a 0 in seven segments


def weight_display(p, x, y, z, w=0.17, h=0.075):
    """Weight display on the counter's front, towards the passenger: a dark case and three lit zeros."""
    p.box_minmax((x - w / 2, y - 0.026, z - h / 2), (x + w / 2, y + 0.02, z + h / 2), 'Black')
    dw, dh, t = 0.022, 0.021, 0.0045
    with p.no_bevel():
        for i in range(3):
            ox, oz = x + (i - 1) * 0.042 - dw / 2, z - dh
            for (a, b, c, d) in ZERO:
                x0, x1 = ox + a * dw - t / 2, ox + c * dw + t / 2
                z0, z1 = oz + b * dh - t / 2, oz + d * dh + t / 2
                yy = y - 0.0275
                p.add([(x0, yy, z0), (x1, yy, z0), (x1, yy, z1), (x0, yy, z1)], [(0, 1, 2, 3)], 'Digits', recalc=False)


# =============================================================================
# the belts
# =============================================================================

def belt_loop(p, y0, y1, line, a):
    """A belt round two end rollers, reaching from y0 to y1 in plan, its carrying side on the line z = line(y) that rises
    at the angle a.  A round nose falls a few millimetres below the line at its very tip."""
    hw, r = CLEAR / 2, NOSE
    pts = []
    for cy, a0 in ((y1 - r, 90), (y0 + r, 270)):
        cz = line(cy - r * math.sin(a)) - r * math.cos(a)
        for k in range(5):
            t = math.radians(a0 - 45 * k) + a
            pts.append((cy + r * math.cos(t), cz + r * math.sin(t)))
    p.extrude(pts, 'X', BX - hw + 0.004, BX + hw - 0.004, 'Belt')


def slope_z(y):
    return BELT_Z + max(0.0, y - JOINT) * RISE / RUN


def guard(p, prof, side, radii):
    """One side guard: a hollow steel section 75 mm wide, extruded from its side view, from the belt to the module's edge."""
    x0 = BX + side * CLEAR / 2
    x1 = BX + side * (HX - BX)
    x0, x1 = sorted((x0, x1))
    p.extrude(fillet_closed(prof, radii, 3), 'X', x0, x1, 'Inox')


def belts(p):
    hw = CLEAR / 2
    out = HX - BX
    y0, y1 = -HY, HY
    seam = 0.006
    with p.no_bevel():
        belt_loop(p, *WEIGH_Y, lambda y: BELT_Z, 0.0)
        belt_loop(p, JOINT + GAP, HY, slope_z, SLOPE)
    # front casing: the plate a bag slides over, rounded, and a kick plate standing back under it
    prof = fillet_closed([(y0, 0.075), (WEIGH_Y[0] - 0.006, 0.075), (WEIGH_Y[0] - 0.006, BELT_Z - 0.004),
                          (y0, BELT_Z - 0.004)], [0, 0, 0.004, 0.025], 3)
    p.extrude(prof, 'X', BX - hw + 0.001, BX + hw - 0.001, 'Inox')      # clear of the guards: shared corners bevel badly
    p.box_minmax((BX - out + 0.02, y0 + 0.05, 0.0), (BX + out - 0.02, JOINT - 0.05, 0.08), 'Frame')
    # guards: low at the front so that a bag is lifted in, then up along the injector
    for s in (-1, 1):
        guard(p, [(y0, 0.07), (JOINT - seam / 2, 0.07), (JOINT - seam / 2, 0.60), (y0 + 0.42, 0.60), (y0 + 0.10, 0.415), (y0, 0.415)], s,
              [0.0, 0, 0, 0.10, 0.06, 0.045])
        dz = RISE / RUN
        a, b = JOINT + seam / 2, y1
        guard(p, [(a, 0.07), (a + 0.42, 0.07), (b, END_Z - 0.32), (b, END_Z + 0.25), (a, 0.60)], s, [0, 0.12, 0, 0.05, 0])
        # rubbing strip along the inside
        x0, x1 = sorted((BX + s * (hw - 0.005), BX + s * (hw + 0.004)))
        p.box_minmax((x0, y0 + 0.16, BELT_Z + 0.075), (x1, JOINT - 0.02, BELT_Z + 0.105), 'Black')
        prof = [(a + 0.02, slope_z(a) + 0.080), (b - 0.02, END_Z + 0.075), (b - 0.02, END_Z + 0.105), (a + 0.02, slope_z(a) + 0.110)]
        p.extrude(prof, 'X', x0, x1, 'Black')
        # the leg under the injector's end
        x0, x1 = sorted((BX + s * (out - 0.012), BX + s * (hw + 0.012)))
        p.box_minmax((x0, y1 - 0.20, 0.012), (x1, y1 - 0.14, END_Z - 0.30), 'Frame')
        p.box_minmax((x0 - 0.0, y1 - 0.23, 0.0), (x1 + 0.0, y1 - 0.11, 0.012), 'Frame')
        # photo cells: at the weigh belt's end and at the injector's end, on the inside of the guards
        for py, pz in ((JOINT - 0.09, BELT_Z + 0.16), (y1 - 0.12, END_Z + 0.16 - 0.12 * dz)):
            with p.no_bevel():
                p.cylinder((BX + s * (hw + 0.002), py, pz), (BX + s * (hw - 0.006), py, pz), 0.013, 'Black', n=10)
    # injector bed under the belt, the drive and its cross member between the legs
    n0, n1 = JOINT + 0.10, y1 - 0.08
    prof = [(n0, slope_z(n0) - 0.080), (n1, slope_z(n1) - 0.080), (n1, slope_z(n1) - 0.115), (n0, slope_z(n0) - 0.115)]
    p.extrude(prof, 'X', BX - hw, BX + hw, 'Frame')
    p.box_minmax((BX - hw - 0.01, y1 - 0.19, 0.25), (BX + hw + 0.01, y1 - 0.15, 0.30), 'Frame')
    with p.no_bevel():
        yd, zd = 0.98, slope_z(0.98) - 0.20
        p.cylinder((BX - 0.10, yd, zd), (BX + 0.26, yd, zd), 0.065, 'Frame', n=14)
        p.cylinder((BX - hw, yd, zd), (BX - 0.10, yd, zd), 0.035, 'Roller', n=10)
    p.box_minmax((BX - 0.13, yd - 0.075, zd - 0.075), (BX - 0.02, yd + 0.075, zd + 0.09), 'Frame')
    # the agent's belt control on the counter-side guard: start, stop, emergency stop
    gx, gy, gz = BX - (HX - BX) + 0.0375, -0.62, 0.60
    p.box_minmax((gx - 0.030, gy - 0.09, gz - 0.004), (gx + 0.030, gy + 0.09, gz + 0.045), 'Black')
    with p.no_bevel():
        for dy, mat, r in ((-0.055, 'Red', 0.018), (0.0, 'Panel', 0.012), (0.05, 'Yellow', 0.012)):
            p.cylinder((gx, gy + dy, gz + 0.045), (gx, gy + dy, gz + (0.068 if mat == 'Red' else 0.052)), r, mat, n=10)


# =============================================================================
# the sign
# =============================================================================

def sign_post(p):
    """One flat post at the counter's outer corner, off the agent's line of sight; the sign's case is held in front of it
    like a flag, over the counter only."""
    x, yp, hx, hy = POST['x'], POST['y'], POST['hx'], POST['hy']
    y, (z0, z1) = SIGN['y'], SIGN['z']
    p.extrude(K.rrect(2 * hx, 2 * hy, 0.012, 2, x, yp), 'Z', WORK_Z, TOP, 'Frame')
    p.box_minmax((x - hx - 0.004, yp - hy - 0.025, WORK_Z), (x + hx + 0.025, yp + hy + 0.025, WORK_Z + 0.012), 'Inox')
    for z in (z0 + 0.07, z1 - 0.07):         # the two arms behind the case
        p.box_minmax((x + hx - 0.005, y + 0.038, z - 0.02), (CXM + 0.30, y + 0.062, z + 0.02), 'Inox')
    hw = SIGN['hw']
    prof = K.rrect(2 * hw, z1 - z0, 0.022, 3, CXM, (z0 + z1) / 2)
    p.extrude(prof, 'Y', y - 0.040, y + 0.040, 'Frame')
    # the back: a service cover with louvres, the same care as the front
    p.box_minmax((CXM - 0.27, y + 0.038, z0 + 0.10), (CXM + 0.33, y + 0.048, z1 - 0.10), 'Frame')
    with p.no_bevel():
        for k in range(4):
            z = z0 + 0.115 + 0.036 * k
            p.box_minmax((CXM - 0.22, y + 0.048, z), (CXM + 0.02, y + 0.054, z + 0.014), 'Black')


def sign_face(p):
    y = SIGN['y'] - 0.040
    z0, z1 = SIGN['z']
    p.box_minmax((CXM - SIGN['hw'] + 0.022, y - 0.004, z0 + 0.022), (CXM + SIGN['hw'] - 0.022, y + 0.002, z1 - 0.022), 'SignFace')


# =============================================================================
# assembly, far level, checks
# =============================================================================

def body(p):
    counter(p)
    agent_side(p)
    chair(p)
    weight_display(p, CX1 - 0.19, SHELL_Y, 0.93)
    belts(p)
    sign_post(p)


def build_desk():
    build_materials()
    return [mk('Body', body, 0.004), mk('Sign', sign_face, 0.0)]


def far_body(p):
    """LOD2: a box or a plain section per mass."""
    b = p.box_minmax
    yb = LEDGE_Y[1] - 0.02
    s = SIDE
    b((CX0 + 0.05, SHELL_Y + 0.04, 0.0), (CX1 - 0.05, yb - 0.01, 0.11), 'Inox')
    b((CX0 + s, SHELL_Y, 0.10), (CX1 - s, yb, 0.71), 'Panel')
    b((CX0 + s, SHELL_Y, 0.71), (CX1 - s, yb, LEDGE_Z - 0.04), 'Veneer')
    b((CX0, LEDGE_Y[0], LEDGE_Z - 0.04), (CX1, LEDGE_Y[1], LEDGE_Z), 'Oak')
    b((CX0 + s, yb, WORK_Z - 0.03), (CX1 - s, WORK_Y[1], WORK_Z), 'Work')
    for x in (CX0 + s, CX1 - s - 0.028):
        b((x, yb, 0.0), (x + 0.028, WORK_Y[1] - 0.03, WORK_Z - 0.03), 'Panel')
    b((CX0 + 0.05, yb, 0.05), (CX0 + 0.36, WORK_Y[1] - 0.05, WORK_Z - 0.03), 'Panel')
    x, y, z = AGENT
    b((x - 0.26, WORK_Y[0] + 0.11, WORK_Z + 0.12), (x + 0.26, WORK_Y[0] + 0.14, WORK_Z + 0.44), 'Black')
    b((CX1 - 0.20, WORK_Y[0] + 0.05, WORK_Z), (CX1 - 0.05, WORK_Y[0] + 0.27, WORK_Z + 0.17), 'Panel')
    b((CX0 + 0.135, WORK_Y[0] + 0.06, WORK_Z), (CX0 + 0.335, WORK_Y[0] + 0.30, WORK_Z + 0.13), 'Black')
    b((x - 0.24, y - 0.24, z - 0.07), (x + 0.24, y + 0.22, z), 'Seat')
    b((x - 0.21, y + 0.22, z + 0.14), (x + 0.21, y + 0.27, z + 0.58), 'Seat')
    b((x - 0.03, y - 0.03, 0.06), (x + 0.03, y + 0.03, z - 0.07), 'Black')
    b((x - 0.22, y - 0.22, 0.0), (x + 0.22, y + 0.22, 0.06), 'Black')
    hw, out = CLEAR / 2, HX - BX
    b((BX - hw, -HY, 0.03), (BX + hw, JOINT, BELT_Z - 0.004), 'Inox')
    b((BX - hw, WEIGH_Y[0], BELT_Z - 0.03), (BX + hw, JOINT, BELT_Z), 'Belt')
    p.extrude([(JOINT, BELT_Z - 0.08), (HY, END_Z - 0.08), (HY, END_Z), (JOINT, BELT_Z)], 'X', BX - hw, BX + hw, 'Belt')
    for sd in (-1, 1):
        x0, x1 = sorted((BX + sd * hw, BX + sd * out))
        p.extrude([(-HY, 0.0), (JOINT, 0.0), (JOINT + 0.42, 0.07), (HY, END_Z - 0.32), (HY, END_Z + 0.25), (JOINT, 0.60),
                   (-HY + 0.42, 0.60), (-HY + 0.10, 0.415), (-HY, 0.415)], 'X', x0, x1, 'Inox')
        b((x0 + 0.01, HY - 0.20, 0.0), (x1 - 0.01, HY - 0.14, END_Z - 0.28), 'Frame')
    y = SIGN['y']
    b((POST['x'] - POST['hx'], POST['y'] - POST['hy'], WORK_Z), (POST['x'] + POST['hx'], POST['y'] + POST['hy'], TOP), 'Frame')
    b((CXM - SIGN['hw'], y - 0.040, SIGN['z'][0]), (CXM + SIGN['hw'], y + 0.040, SIGN['z'][1]), 'Frame')


def proxies():
    return {('Body', 2): mk('Body_far', far_body, 0.0)}


LOD_PLAN = {'Body': (0.27, 'proxy'), 'Sign': (1.0, 1.0)}
TEXEL_WEIGHTS = {'Body': 1.0, 'Sign': 0.4, 'Body_far': 0.35}
NODES = {'Body': ((0, 0, 0), NAME),
         'Sign': ((CXM, SIGN['y'] - 0.044, sum(SIGN['z']) / 2), NAME),
         'Path_1': (PATH[0], NAME), 'Path_2': (PATH[1], NAME), 'Path_3': (PATH[2], NAME),
         'Place_Occupant_Stand_0': (PASSENGER, NAME),
         'Place_Staff_Sit_0': (AGENT, NAME)}


def measure(ob):
    """The named dimensions, read from the built mesh."""
    me = ob.data
    co = [v.co for v in me.vertices]
    mats = [m.name for m in me.materials]

    def pts(mat):
        i = mats.index(mat)
        return [co[k] for f in me.polygons if f.material_index == i for k in f.vertices]
    belt, oak, work = pts('Belt'), pts('Oak'), pts('Work')
    weigh = [q for q in belt if q.y < JOINT]
    inj = [q for q in belt if q.y > JOINT]
    # the injector's carrying side: the long upper edge between its two noses, read as a line up to the footprint's edge
    hi, lo = (min(((q.z - slope_z(q.y)) ** 2, q.y, q.z) for q in inj if side(q.y)) for side in
              (lambda y: y > HY - 0.1, lambda y: y < JOINT + 0.15))
    grade = (hi[2] - lo[2]) / (hi[1] - lo[1])
    end_z = hi[2] + grade * (HY - hi[1])
    start_y = lo[1] - (lo[2] - max(q.z for q in weigh)) / grade
    guards = [q for q in pts('Inox') if q.x > CX1 + 0.01 and q.y > -HY + 0.2 and 0.3 < q.z < 0.62]
    gl = max(q.x for q in guards if q.x < BX)
    gr = min(q.x for q in guards if q.x > BX)
    ledge = [q for q in oak if q.z > LEDGE_Z - 0.02]
    return {'width': max(q.x for q in co) - min(q.x for q in co), 'depth': max(q.y for q in co) - min(q.y for q in co),
            'counter_width': max(q.x for q in ledge) - min(q.x for q in ledge), 'ledge_height': max(q.z for q in ledge),
            'worktop_height': max(q.z for q in work if abs(q.x - AGENT[0]) > 0.45 and q.z < WORK_Z + 0.01),
            'weigh_belt_top': max(q.z for q in weigh), 'belt_clear_width': gr - gl,
            'weigh_belt_length': max(q.y for q in weigh) - min(q.y for q in weigh),
            'injector_length': math.hypot(HY - start_y, end_z - max(q.z for q in weigh)), 'injector_top': end_z,
            'injector_angle': math.degrees(math.atan(grade)),
            'passenger_distance': min(q.y for q in ledge) - PASSENGER[1]}


LOOK = {}


def preview(lods):
    import bpy
    from mathutils import Matrix
    import simulean_modular as KM
    import suitcases as SC
    lod0 = [ls[0] for ls in lods.values()]
    coll = K.collection('LookRow')
    T = Matrix.Translation

    def copies(objs, Mx):
        out = []
        for o in objs:
            c = o.copy()
            coll.objects.link(c)
            c.matrix_world = Mx @ o.matrix_world
            out.append(c)
        return out
    SC.build_materials()
    bags = [SC.build_bag(n) for n in SC.PIECES[:3]]
    turned = Matrix.Rotation(math.pi, 4, 'Z')      # a bag leads with authored -Y: turned, it travels along +Y
    lying = copies(bags[1].levels[0], T(PATH[0]) @ turned)
    mid = [(a + b) / 2 for a, b in zip(PATH[1], PATH[2])]
    lying += copies(bags[2].levels[0], T(mid) @ Matrix.Rotation(SLOPE, 4, 'X') @ turned)
    for b in bags:
        for o in b.meshes:
            bpy.data.objects.remove(o)
    man = KM.scale_figure(coll, PASSENGER, 0.0)
    man.scale = (L.PERSON_H / 1.78,) * 3
    row = lod0 + copies(lod0, T((-2 * HX, 0, 0))) + copies(lod0, T((2 * HX, 0, 0)))
    # two rows back to back, the 1.0 m collector between them
    back = Matrix.Rotation(math.pi, 4, 'Z')
    yc = HY + 0.5
    island = list(row)
    for k in (-1, 0, 1):
        island += copies(lod0, T((k * 2 * HX, 2 * yc, 0)) @ back)
    strip = Part('Collector')
    strip.box_minmax((-3 * HX, HY + 0.01, END_Z - 0.10), (3 * HX, 2 * yc - HY - 0.01, END_Z - 0.01), 'Belt')
    island.append(strip.build(MATS, coll=coll))
    used = lod0 + lying + [man]
    extras = [dict(name='with bags and a passenger', loc=(2.9, -4.4, 2.3), target=(0.0, -0.3, 0.75), lens=38, objs=used),
              dict(name='three modules', loc=(4.4, -7.2, 2.9), target=(0, 0, 0.8), lens=42, objs=row),
              dict(name='two rows and the collector', loc=(6.5, -5.2, 6.0), target=(0, yc, 0.5), lens=38, objs=island),
              dict(name="the agent's place", loc=(-1.7, 1.5, 1.95), target=(-0.40, -0.95, 0.75), lens=32),
              dict(name='injector end', loc=(2.1, 3.1, 1.5), target=(0.5, 0.7, 0.45), lens=32),
              dict(name='ledge and weight display', loc=(0.75, -2.9, 1.45), target=(-0.15, -1.4, 0.80), lens=38)]
    info = [f'injector: {RUN:.3f} m in plan, slope {math.degrees(SLOPE):.1f} deg; depth left for the weigh belt '
            f'{2 * HY - RUN:.3f} m, of it {WEIGH_Y[1] - WEIGH_Y[0]:.3f} m of belt']
    LOOK.update(objs=used, island=island)
    return {'values': measure(lods['Body'][0]), 'extras': extras, 'info': info,
            'nodes': [n for n in NODES if n.startswith(('Path_', 'Place_'))]}


def pictures():
    """Two larger pictures beside the contact sheet, whose tiles are too small to judge the details by."""
    import bpy
    import simulean_modular as KM
    scene, out = bpy.context.scene, sys.argv[sys.argv.index('--out') + 1] if '--out' in sys.argv else ''
    for file, objs, loc, target, lens in (('desk.png', LOOK['objs'], (2.7, -4.3, 2.3), (-0.05, -0.35, 0.95), 36),
                                          ('agent.png', LOOK['objs'], (-2.3, 2.3, 2.2), (0.0, -0.4, 0.75), 36),
                                          ('island.png', LOOK['island'], (6.0, -5.6, 4.6), (0.2, 1.2, 0.5), 38)):
        for o in scene.objects:
            if o.type == 'MESH' and o.name != 'Floor_Studio':
                o.hide_render = o not in objs
        KM.render(scene, KM.camera(scene, 'Cam_' + file, loc, target, lens), os.path.join(L.preview_dir(NAME, out), file),
                  (1200, 800), 32)


if __name__ == '__main__':
    SP.station_main(NAME, build_desk, LOD_PLAN, NODES, TEXEL_WEIGHTS, turn=SP.STATION_TURN, proxies=proxies,
                    proxy_reach=0.10, preview=preview)
    if '--look' in sys.argv and '--no-render' not in sys.argv:
        pictures()
