"""Where a folder of the 3D library lives in the project (pure Python, no Blender).

The library has several roots: the core's `Assets/SimuLean.Unity/Art/Models/` and one per content pack,
`Assets/SimuLean.Packs/<Pack>/Art/Models/`. A script names a folder (`CarBody`), never its root:

    library_dir('CarBody')      the folder where it lies; a folder that does not exist yet goes to the pack the
                                classification gives it (Assets/SimuLean.Unity/Core/PackContents.json, seeded for a new
                                folder in Tools/Packs/pack-overrides.json), else to the core
    library_roots()             every root present, the core's first
"""
import json
import os

REPO = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
CORE = os.path.join(REPO, 'Assets', 'SimuLean.Unity', 'Art', 'Models')
PACKS = os.path.join(REPO, 'Assets', 'SimuLean.Packs')


def pack_root(pack):
    return os.path.join(PACKS, pack, 'Art', 'Models')


def library_roots():
    roots = [CORE]
    if os.path.isdir(PACKS):
        roots += [pack_root(p) for p in sorted(os.listdir(PACKS)) if os.path.isdir(pack_root(p))]
    return roots


def _classified(folder):
    for path, key in ((os.path.join(REPO, 'Tools', 'Packs', 'pack-overrides.json'), None),
                      (os.path.join(REPO, 'Assets', 'SimuLean.Unity', 'Core', 'PackContents.json'), 'folder')):
        if not os.path.exists(path):
            continue
        with open(path, encoding='utf-8') as fh:
            folders = json.load(fh).get('folders', {})
        if key is None:
            if folder in folders:
                return folders[folder]
        else:
            for f in folders:
                if f.get(key) == folder:
                    return f.get('pack')
    return None


def library_dir(folder):
    for root in library_roots():
        if os.path.isdir(os.path.join(root, folder)):
            return os.path.join(root, folder)
    pack = _classified(folder)
    return os.path.join(pack_root(pack) if pack and pack != 'Core' else CORE, folder)
