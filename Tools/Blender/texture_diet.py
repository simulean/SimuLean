"""Shrink the texture maps of the model library without changing what Unity samples.

Runs outside Blender (Python 3 with Pillow and numpy).  For every library folder under
Assets/SimuLean.Unity/Art/Models/ (a folder holding <Folder>_Albedo.png, as for the import postprocessor):

  *_Occlusion.png           8-bit grey, taken from the green channel (the one URP samples).
  *_MetallicSmoothness.png  RGBA with R (metallic) and A (smoothness) kept, G and B set to 0: URP reads only R
                            and A, and constant channels compress to almost nothing (on disk and in the block
                            compression of the imported texture).
  every other map           re-encoded losslessly (zlib 9, adaptive filters).

A file is rewritten only when the new PNG is smaller, and only after the channels Unity reads were decoded
back from the new bytes and compared with the original: without --downscale nothing Unity samples changes.
The bake (simulean_kit.write_png) writes the two maps the same way, so a re-baked model stays lean; running this
after a bake only re-encodes the files more tightly.

--downscale N also halves (Lanczos) occlusion and metallic-smoothness maps larger than N: occlusion is low
frequency and shows no difference; metallic / smoothness loses fine wear detail seen only in close-ups.
Albedo, normal and emission keep their size.  Unity reimports the PNGs on focus; their .meta and GUIDs stay.

    python Tools/Blender/texture_diet.py                 # dry run: sizes before / after, per map kind
    python Tools/Blender/texture_diet.py --apply
    python Tools/Blender/texture_diet.py --apply --downscale 1024 --only Operator,Agv
"""
import argparse
import io
import os
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np
from PIL import Image

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from simulean_library import library_dir, library_roots  # noqa: E402,F401
KINDS = ('_Albedo', '_MetallicSmoothness', '_Normal', '_Occlusion', '_Emission')


def kind_of(name):
    stem = os.path.splitext(name)[0]
    return next((k for k in KINDS if stem.endswith(k)), None)


def library_maps(only=None):
    """(path, kind) of every map in a library folder, sorted."""
    out = []
    for dirpath, _, files in (w for root in library_roots() for w in os.walk(root)):
        folder = os.path.basename(dirpath)
        if f'{folder}_Albedo.png' not in files or (only and folder not in only):
            continue
        for f in sorted(files):
            k = kind_of(f) if f.endswith('.png') else None
            if k:
                out.append((os.path.join(dirpath, f), k))
    return sorted(out)


def encode(img):
    b = io.BytesIO()
    img.save(b, 'PNG', optimize=True)
    return b.getvalue()


def lean(path, kind, downscale):
    """-> (path, kind, old bytes, new PNG bytes or None when not smaller, note)."""
    old = os.path.getsize(path)
    src = Image.open(path)
    src.load()
    a = np.asarray(src)
    if kind == '_Occlusion':
        g = a if a.ndim == 2 else a[..., 1]
        if a.ndim == 3 and int(np.abs(a[..., 0].astype(int) - a[..., 1]).max()) > 1:
            return path, kind, old, None, 'skipped: R and G differ (not a baked grey map)'
        img, used = Image.fromarray(np.ascontiguousarray(g), 'L'), lambda x: x if x.ndim == 2 else x[..., 1]
        ref = g
    elif kind == '_MetallicSmoothness':
        rgba = np.asarray(src.convert('RGBA')).copy()
        rgba[..., 1] = 0
        rgba[..., 2] = 0
        img, used = Image.fromarray(rgba, 'RGBA'), lambda x: np.asarray(Image.fromarray(x).convert('RGBA'))[..., [0, 3]]
        ref = rgba[..., [0, 3]]
    else:
        img, used, ref = src, (lambda x: x), a
    note = ''
    if downscale and kind in ('_Occlusion', '_MetallicSmoothness') and max(img.size) > downscale:
        f = max(img.size) // downscale
        img = img.resize((img.width // f, img.height // f), Image.LANCZOS)
        note = f'{src.width}->{img.width}'
    data = encode(img)
    if not note:                                            # lossless: what Unity samples must come back exact
        back = np.asarray(Image.open(io.BytesIO(data)))
        if back.shape[:2] != ref.shape[:2] or not np.array_equal(used(back), ref):
            raise RuntimeError(f'{path}: the re-encoded map differs in a channel Unity reads')
    return path, kind, old, (data if len(data) < old else None), note


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--apply', action='store_true', help='write the files (default: report only)')
    ap.add_argument('--downscale', type=int, default=0, help='largest side of occlusion / metallic maps')
    ap.add_argument('--only', default='', help='comma-separated library folders')
    ap.add_argument('--jobs', type=int, default=os.cpu_count())
    args = ap.parse_args()
    only = set(filter(None, args.only.split(',')))
    maps = library_maps(only)
    if not maps:
        sys.exit('no library maps under ' + ', '.join(library_roots()))
    per = {k: [0, 0, 0] for k in KINDS}                     # old bytes, new bytes, files rewritten
    with ProcessPoolExecutor(args.jobs) as ex:
        for path, kind, old, data, note in ex.map(lean, *zip(*maps), [args.downscale] * len(maps)):
            new = len(data) if data else old
            per[kind][0] += old
            per[kind][1] += new
            if note.startswith('skipped'):
                print(f'  {os.path.relpath(path, ROOT)}: {note}')
            if data:
                per[kind][2] += 1
                if args.apply:
                    with open(path, 'wb') as f:
                        f.write(data)
    mb = lambda v: f'{v / 1e6:8.1f} MB'
    print(f"{'map':<20}{'before':>11}{'after':>11}{'saved':>8}{'files':>7}")
    for k, (o, n, c) in per.items():
        print(f"{k[1:]:<20}{mb(o)}{mb(n)}{100 * (1 - n / max(o, 1)):7.0f}%{c:7d}")
    o, n = sum(v[0] for v in per.values()), sum(v[1] for v in per.values())
    print(f"{'total':<20}{mb(o)}{mb(n)}{100 * (1 - n / max(o, 1)):7.0f}%"
          f"{sum(v[2] for v in per.values()):7d}  ({len(maps)} maps)")
    print('written' if args.apply else 'dry run: nothing written (--apply to write)')


if __name__ == '__main__':
    main()
