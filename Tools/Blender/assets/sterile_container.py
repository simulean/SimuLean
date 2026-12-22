"""
SimuLean asset: rigid sterilisation container (a surgical instrument set in its reusable aluminium box) -- the item
that travels from the central sterile store to a theatre's lay-up trolley and back to decontamination.

Run (headless):
    blender -b --factory-startup -P Tools/Blender/assets/sterile_container.py -- [--bake 2048] [--save 512] [--quick]
            [--cpu] [--look] [--out DIR]

Outputs
    Assets/SimuLean.Unity/Art/Models/SterileContainer/SterileContainer.fbx   (+ 5 PNG maps)
    Tools/Blender/build/SterileContainer.blend

Real-world reference: rigid reusable sterilisation containers, 600 x 300 x 150 mm (a 1/1 half-size instrument tray
set): an anodised-aluminium tray with recessed end grips, a lid with a perforated filter field (two retention plates
with a spoke ring) and a rim gasket, two side latches, a tamper-proof indicator tag on the front latch.  Generic, no
marks.

Frame as the items (the way the views move it): length along Unity +Z (authored Y), width along Unity X, +Z up
(Unity +Y), origin at the bottom centre.

Hierarchy (Unity names; every name is a bare Transform with <name>_LOD0/1/2 meshes under it):
    SterileContainer        root, on the shelf / trolley at the bottom centre
    |- Body                 tray, grips, latches and the tag
    |- Lid                  lid with filter field and gasket, pivot (0, 0, 0.125)
    '- BodySocket           on the lid, centre (0, 0.150, 0): where a carrier, shelf or trolley holds it
"""

import os
import sys
from math import cos, sin, pi

from mathutils import Euler

HERE = os.path.dirname(os.path.abspath(__file__))
KIT = os.path.dirname(HERE)
sys.path.insert(0, KIT)
sys.path.insert(0, HERE)

import simulean_kit as K                    # noqa: E402
import simulean_materials as M              # noqa: E402
import station_parts as SP                  # noqa: E402
import hospital_parts as HP                 # noqa: E402

NAME = 'SterileContainer'
L, W, H = 0.60, 0.30, 0.15                  # overall (m)
TRAY_H = 0.125                              # the lid sits from here to H
TRAY_L, TRAY_W = 0.575, 0.292               # the tray: the lid overhangs it; the grips fill the length to L
WALL = 0.006

MATS = {}


def build_materials():
    MATS.update(HP.materials(M))
    MATS['Alu'] = M.dark_steel('Alu', color=(0.66, 0.68, 0.70), rough=0.34, metal=1.0)               # brushed aluminium
    MATS['AluDark'] = M.dark_steel('AluDark', color=(0.30, 0.33, 0.36), rough=0.4, metal=0.9)      # anodised accents
    MATS['Gasket'] = M.rubber('Gasket', color=(0.06, 0.08, 0.10), rough=0.6)
    MATS['Tag'] = M.plastic('Tag', color=(0.75, 0.12, 0.08), rough=0.5, grain=0.05)               # indicator tag


def build_body():
    def f(p):
        hl, hw = TRAY_L / 2, TRAY_W / 2
        # tray shell: floor and four walls, with a rolled top rim
        p.extrude(K.rrect(TRAY_W, TRAY_H, 0.012, 3, 0.0, TRAY_H / 2), 'Y', -hl, hl, 'Alu')
        p.box_minmax((-hw + 0.0005, -hl, TRAY_H - 0.009), (hw - 0.0005, hl, TRAY_H), 'AluDark')    # top rim band
        # corner feet (stacking): four low pads under the floor are inside the shell -- stacking recess on top
        # end grips: a recessed pocket with a bar, the bar reaching the 0.60 m overall length
        for sy in (1, -1):
            p.box_minmax((-0.065, sy * hl - 0.002, 0.050), (0.065, sy * hl + 0.002, 0.100), 'Black')   # pocket
            for sx in (1, -1):
                p.box_minmax((sx * 0.055 - 0.006, sy * hl, 0.052), (sx * 0.055 + 0.006, sy * (hl + 0.0055), 0.098),
                             'Chrome')                                                                 # grip arms
            p.cylinder((-0.055, sy * (hl + 0.0055), 0.075), (0.055, sy * (hl + 0.0055), 0.075), 0.0065, 'Chrome',
                       n=10)                                                                           # grip bar
        # side latches (two each side, flush in the envelope) and the tag on the front one
        for sx in (1, -1):
            for yy in (-0.16, 0.16):
                p.box_minmax((sx * hw - 0.0005 if sx > 0 else sx * hw - 0.0035,
                              yy - 0.025, 0.070), (sx * hw + 0.0035 if sx > 0 else sx * hw + 0.0005, yy + 0.025,
                                                   TRAY_H + 0.012), 'AluDark')                         # latch body
                p.box_minmax((sx * hw - 0.0005 if sx > 0 else sx * hw - 0.0045,
                              yy - 0.014, 0.100), (sx * hw + 0.0045 if sx > 0 else sx * hw + 0.0005, yy + 0.014,
                                                   0.112), 'Chrome')                                  # thumb catch
        p.box_minmax((TRAY_W / 2 + 0.0004, -0.12, 0.060), (TRAY_W / 2 + 0.0040, -0.082, 0.071), 'Tag')  # tag
        # lower label holder on the long side
        p.box_minmax((-hw - 0.0035, -0.07, 0.025), (-hw, 0.07, 0.060), 'Grey')
    return HP.mk(MATS, 'Body', f, bevel=0.0025)


def build_lid():
    def f(p):
        z0, z1 = TRAY_H, H - 0.004                     # the filter plates and ribs top out at H
        p.extrude(K.rrect(W, z1 - z0, 0.006, 3, 0.0, (z0 + z1) / 2), 'Y', -L / 2, L / 2, 'Teal')      # lid shell (palette teal)
        p.box_minmax((-TRAY_W / 2 + 0.004, -TRAY_L / 2 + 0.004, z0 - 0.003),
                     (TRAY_W / 2 - 0.004, TRAY_L / 2 - 0.004, z0), 'Gasket')                           # gasket
        # filter field: two round retention plates with a spoke ring and a perforated look (dark slots)
        for yc in (-0.14, 0.14):
            p.cylinder((0, yc, z1 - 0.001), (0, yc, z1 + 0.0025), 0.095, 'AluDark', n=40)
            p.cylinder((0, yc, z1 + 0.0025), (0, yc, z1 + 0.004), 0.012, 'Chrome', n=14)              # centre knob
            for k in range(12):
                a = 2 * pi * k / 12
                p.box((0.055 * cos(a), yc + 0.055 * sin(a), z1 + 0.0028), (0.034, 0.008, 0.0012), 'Black',
                      rot=Euler((0, 0, a)))
        # raised ribs for stacking along the lid
        for sx in (1, -1):
            p.box_minmax((sx * 0.125 - 0.005, -0.285, z1 - 0.001), (sx * 0.125 + 0.005, 0.285, z1 + 0.004),
                         'Alu')
        # latch keepers on the lid edge
        for sx in (1, -1):
            for yy in (-0.16, 0.16):
                p.box_minmax((sx * W / 2 - 0.003 if sx > 0 else sx * W / 2, yy - 0.020, z0 + 0.004),
                             (sx * W / 2 if sx > 0 else sx * W / 2 + 0.003, yy + 0.020, z1 - 0.002), 'Chrome')
    return HP.mk(MATS, 'Lid', f, bevel=0.002)


def build_container():
    build_materials()
    return [build_body(), build_lid()]


LOD_PLAN = {'Body': (0.4, 'proxy'), 'Lid': (0.45, 'proxy')}
TEXEL_WEIGHTS = {'Body': 1.0, 'Lid': 1.2}


def proxies():
    """LOD2: a box per mass -- decimation turns a thin shell into a spike."""
    hl, hw = TRAY_L / 2, TRAY_W / 2
    out = {}
    pb = K.Part('Body_Proxy2', bevel=False)
    pb.box_minmax((-hw, -hl, 0.0), (hw, hl, TRAY_H), 'Alu')
    for sy in (1, -1):
        pb.box_minmax((-0.06, sy * hl, 0.05), (0.06, sy * (hl + 0.0055), 0.10), 'Chrome')
    out[('Body', 2)] = pb.build(MATS)
    K.finish(out[('Body', 2)], 0.0, 1, 40, 40)
    pl = K.Part('Lid_Proxy2', bevel=False)
    pl.box_minmax((-W / 2, -L / 2, TRAY_H), (W / 2, L / 2, H - 0.004), 'Teal')
    for yc in (-0.14, 0.14):
        pl.box_minmax((-0.09, yc - 0.09, H - 0.004), (0.09, yc + 0.09, H - 0.0015), 'AluDark')
    out[('Lid', 2)] = pl.build(MATS)
    K.finish(out[('Lid', 2)], 0.0, 1, 40, 40)
    return out


def nodes():
    return {'Body': ((0, 0, 0), NAME),
            'Lid': ((0, 0, TRAY_H), NAME),
            'BodySocket': ((0, 0, H), NAME)}


def preview(lods):
    return dict(values={'length': L, 'width': W, 'height': H},
                extras=[dict(name='end grip and latches', loc=(0.45, -0.55, 0.30), target=(0.12, -0.25, 0.08),
                             lens=50),
                        dict(name='lid filter field', loc=(0.25, -0.30, 0.45), target=(0.0, -0.05, 0.15), lens=50)])


if __name__ == '__main__':
    SP.station_main(NAME, build_container, LOD_PLAN, nodes(), TEXEL_WEIGHTS, turn=0.0, proxies=proxies, preview=preview)
