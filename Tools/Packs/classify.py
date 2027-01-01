"""Classify the library's content into packs and write Assets/SimuLean.Unity/Core/PackContents.json.

Runs on the tree, without Unity (Python 3). Design: docs/content-packs-design.md (§2, §4).

Where content lies: the core's model folders under Assets/SimuLean.Unity/Art/Models/, a pack's under
Assets/SimuLean.Packs/<Pack>/Art/Models/, with its prefabs (Prefabs/) and scenes (Scenes/) beside them. The rules below
say where each file belongs from who uses it; --check fails when a file lies somewhere else (move it with its .meta).

Who uses what:
  - code: the ids (model folders) named in the C# of a sector's code (Editor/Automotive, Editor/Healthcare,
    Editor/Naval and Naval, Editor/Ports, Editor/Airport) or of a module's (Assets/SimuLean.Continuous) count for that pack; a statement that carries `Pack = SimuLeanPacks.X` or a
    `[SimuLeanDecor(SimuLeanPacks.X, …)]` counts for X; all other code (Intralogistics and Manufacturing included) is the
    core's. Tests are left out (a test that needs a pack is marked so).
  - assets: every scene, prefab, material, controller and asset file references others by GUID.

Rules, applied until nothing changes:
  1. A model folder named only by one sector's code (or seeded by Tools/Packs/pack-overrides.json) is that sector's.
  2. A scene is its folder's: the Showcases pack (the heavy examples and, under Scenes/Tests/, the fixture scenes of
     tests) may use every pack; a sector pack's scene only its own models; a scene under Assets/Scenes/ is the core's.
     A fixture scene never decides a folder's pack, and no table lists it: it stays in the development tree.
  3. A prefab outside the library that lies in a pack's folder (its Prefabs/, a scene's own folder) is that pack's; one
     in the core goes to the one pack whose folders it references (core when none or several).
  4. Whatever the core uses (by code or by reference) is the core's; whatever two packs use is the core's; a pack's
     asset referenced by another pack is hoisted to the core.
  5. A scene lists the other packs its content comes from (`requires`: what it references, and what that does), so the
     editor can offer them before it opens the scene.

    python Tools/Packs/classify.py            # report: each pack's folders, assets and size; nothing written
    python Tools/Packs/classify.py --write    # also rewrite PackContents.json and each pack's pack.json
    python Tools/Packs/classify.py --check    # exit 1 when PackContents.json is not what the tree gives, or a file
                                              # lies outside the folder of its pack
"""
import argparse
import json
import os
import re
import sys
from collections import defaultdict

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
ASSETS = os.path.join(ROOT, 'Assets')
LIB = 'Assets/SimuLean.Unity/Art/Models/'
OUT = os.path.join(ROOT, 'Assets', 'SimuLean.Unity', 'Core', 'PackContents.json')
OVERRIDES = os.path.join(ROOT, 'Tools', 'Packs', 'pack-overrides.json')
CORE, SHOWCASES = 'Core', 'Showcases'
PACKS_ROOT = 'Assets/SimuLean.Packs/'
MODELS = '/Art/Models/'
TESTS = PACKS_ROOT + 'Showcases/Scenes/Tests/'
SECTOR_DIRS = {
    'Assets/SimuLean.Unity/Editor/Automotive/': 'Automotive',
    'Assets/SimuLean.Unity/Editor/Healthcare/': 'Healthcare',
    'Assets/SimuLean.Unity/Editor/Naval/': 'Shipbuilding',
    'Assets/SimuLean.Unity/Naval/': 'Shipbuilding',
    'Assets/SimuLean.Unity/Editor/Ports/': 'Ports',
    'Assets/SimuLean.Unity/Editor/Airport/': 'Airport',
    'Assets/SimuLean.Gis/': 'Roads',
    'Assets/SimuLean.Continuous/': 'Continuous',        # a module pack: its code is the module's own folder
}
# the packs with content of their own: the sectors, the Continuous module and the practicals of Education (Manufacturing and Intralogistics stay in
# the core)
PACKS = ('Automotive', 'Shipbuilding', 'Ports', 'Healthcare', 'Roads', 'Airport', 'Continuous', 'Education')
# code that names every sector's content (registries, developer tools): it decides no folder's pack
NEUTRAL_FILES = {'Assets/SimuLean.Unity/Editor/Tools/LibraryIconRenderer.cs',
                 'Assets/SimuLean.Unity/Editor/Tools/PeopleAnimationBuilder.cs',
                 'Assets/SimuLean.Unity/Editor/Tools/HandMadeModelFrame.cs',
                 'Assets/SimuLean.Unity/Editor/Pipeline/PeopleViewCheck.cs'}   # wall kits by path; a missing pack is skipped
NEUTRAL_STMT = re.compile(r'^\s*K\(')                   # LibraryPresets' member kinds: every sector's people
YAML_EXT = ('.unity', '.prefab', '.mat', '.controller', '.overrideController', '.asset', '.anim', '.mask')
SHOWCASE_BYTES = 10_000_000
SOFT = set()           # core files whose references to packs are allowed: registries that tolerate a missing entry
# the sector an example scene shows: the models only it uses go to that sector's pack (Intralogistics is the core's)
SCENE_SECTOR = {'Automotive_Plant': 'Automotive', 'Container_Terminal': 'Ports', 'Shipyard_Block_Workshop': 'Shipbuilding',
                'Walk_In_Clinic': 'Healthcare', 'Emergency_Department': 'Healthcare', 'Surgical_Block': 'Healthcare',
                'Dairy_Line': 'Continuous', 'Road_Map': 'Roads',
                'Europe_Stores': 'Roads', 'Shop_Rounds': 'Roads'}
GUID = re.compile(rb'guid: ([0-9a-f]{32})')
STRING = re.compile(r'"((?:[^"\\]|\\.)*)"')
PACK_ATTR = re.compile(r'SimuLeanPacks\.(\w+)')


def rel(p):
    return os.path.relpath(p, ROOT).replace('\\', '/')


def user_models_folder():
    """The folder where the Models tab keeps the user's own models (SimuLeanSettings.modelsFolder): their scenes use
    any pack's models, but they are the user's, not the library's, and decide nothing here."""
    folder = 'Assets/SimuLeanModels'
    try:
        with open(os.path.join(ROOT, 'ProjectSettings', 'SimuLeanSettings.json'), encoding='utf-8') as fh:
            folder = (json.load(fh).get('modelsFolder') or '').strip() or folder
    except (OSError, ValueError):
        pass
    return os.path.normcase(os.path.normpath(os.path.join(ROOT, folder.replace('\\', '/').rstrip('/'))))


USER_MODELS = user_models_folder()


def walk(top):
    for d, dirs, files in os.walk(top):
        dirs[:] = [x for x in dirs if not x.startswith('.')
                   and os.path.normcase(os.path.normpath(os.path.join(d, x))) != USER_MODELS]
        for f in files:
            if os.path.normcase(os.path.normpath(os.path.join(d, f))) == USER_MODELS + '.meta':
                continue
            yield os.path.join(d, f)


def library_roots():
    """Each library root present, with the pack it is the root of: the core's, then every pack's."""
    roots = [(LIB, CORE)]
    top = os.path.join(ROOT, PACKS_ROOT)
    if os.path.isdir(top):
        for p in sorted(os.listdir(top)):
            if os.path.isdir(os.path.join(top, p, 'Art', 'Models')):
                roots.append((PACKS_ROOT + p + MODELS, p))
    return roots


FOLDER_PATH = {}        # library folder -> its path in the tree ('Assets/…/Art/Models/Folder'); filled by library_folders


def library_folders():
    FOLDER_PATH.clear()
    twice = []
    for root, _ in library_roots():
        full = os.path.join(ROOT, root)
        for d in sorted(os.listdir(full)):
            if os.path.isdir(os.path.join(full, d)):
                if d in FOLDER_PATH:
                    twice.append(d)
                FOLDER_PATH[d] = root + d
    if twice:
        sys.exit('library folders under two roots: ' + ', '.join(twice))
    return sorted(FOLDER_PATH)


def root_of(path):
    if path.startswith(LIB):
        return LIB
    if path.startswith(PACKS_ROOT):
        i = path.find(MODELS, len(PACKS_ROOT))
        if i > 0 and '/' not in path[len(PACKS_ROOT):i]:
            return path[:i + len(MODELS)]
    return None


def folder_of(path):
    root = root_of(path)
    return path[len(root):].split('/', 1)[0] if root else None


def location(path):
    """The pack whose folder a file lies in (the core's when under no pack)."""
    if path.startswith(PACKS_ROOT):
        return path[len(PACKS_ROOT):].split('/', 1)[0]
    return CORE


def size_of(path):
    full = os.path.join(ROOT, path)
    if os.path.isdir(full):
        return sum(os.path.getsize(f) for f in walk(full))
    return os.path.getsize(full) if os.path.exists(full) else 0


def scan():
    guid_path, refs = {}, {}
    files = [rel(f) for f in walk(ASSETS)]
    for f in files:
        if f.endswith('.meta'):
            with open(os.path.join(ROOT, f), 'rb') as fh:
                m = GUID.search(fh.read(400))
            if m:
                guid_path[m.group(1).decode()] = f[:-5]
    for f in files:
        if f.endswith(YAML_EXT):
            with open(os.path.join(ROOT, f), 'rb') as fh:
                guids = set(g.decode() for g in GUID.findall(fh.read()))
            refs[f] = sorted({guid_path[g] for g in guids if g in guid_path and guid_path[g] != f})
    return files, refs


def code_uses(files, folders, where=None):
    """folder or prefab path -> set of users ('Core' or a sector) from the C# sources."""
    names = set(folders)
    prefabs = defaultdict(list)
    for f in files:
        if f.endswith('.prefab') and folder_of(f) is None:
            prefabs[os.path.basename(f)].append(f)
    uses = defaultdict(set)
    for f in files:
        if not f.endswith('.cs') or '/Tests/' in f or f in NEUTRAL_FILES:
            continue
        owner = next((p for d, p in SECTOR_DIRS.items() if f.startswith(d)), CORE)
        with open(os.path.join(ROOT, f), encoding='utf-8', errors='replace') as fh:
            text = ''.join(l for l in fh.readlines() if not NEUTRAL_STMT.match(l))
        # statements (attributes included) end at ';' or ']'; a pack named in one counts for its strings
        for stmt in re.split(r'(?<=[;\]])', text):
            packs = [p for p in PACK_ATTR.findall(stmt) if p in PACKS]
            user = packs[0] if len(set(packs)) == 1 else owner
            for s in STRING.findall(stmt):
                s = s[len(root_of(s)):] if root_of(s) else s
                head = s.split('/', 1)[0]
                keys = [head] if head in names and (s == head or '/' in s) else []
                if s.endswith('.prefab'):
                    keys += prefabs.get(os.path.basename(s), [])
                for k in keys:
                    uses[k].add(user)
                    if where is not None:
                        where[k].add((user, f))
    return uses


def classify():
    folders = library_folders()
    files, refs = scan()
    overrides, soft = {}, set()
    if os.path.exists(OVERRIDES):
        with open(OVERRIDES, encoding='utf-8') as fh:
            o = json.load(fh)
        overrides, soft = o.get('folders', {}), set(o.get('softReferences', []))
    SOFT.clear(); SOFT.update(soft)
    code = code_uses(files, folders)

    pack = {}                                           # library folder or non-library asset -> pack
    for f in folders:
        users = code.get(f, set())
        if f in overrides:
            pack[f] = overrides[f]
        elif users and CORE not in users and len(users) == 1:
            pack[f] = next(iter(users))
        else:
            pack[f] = CORE

    def owner(path):                                    # the pack a file belongs to
        lf = folder_of(path)
        if lf is not None:
            return pack.get(lf, CORE)
        # a pack's scene outside its Scenes/ (a solution of Education) is in no table, but it uses the pack's files as its own
        return pack.get(path, location(path))

    def ref_packs(path):
        return {owner(r) for r in refs.get(path, ())} - {CORE}

    scenes = [f for f in refs if f.endswith('.unity')
              and (f.startswith('Assets/Scenes/') or (f.startswith(PACKS_ROOT) and '/Scenes/' in f))]
    prefabs = [f for f in refs if f.endswith('.prefab') and folder_of(f) is None]
    for p in prefabs:                                   # a prefab named only by one sector's code is that sector's
        users = code.get(p, set())
        if location(p) != CORE:                         # in a pack's folder (its Prefabs/, a scene's own): that pack's
            pack[p] = location(p)
        elif users and CORE not in users and len(users) == 1:
            pack[p] = next(iter(users))

    def sector(path):                                   # the sector a user of a folder stands for
        if path.startswith(TESTS):
            return None                                 # a test scene uses what it tests, whatever pack it is in
        if path.endswith('.unity'):
            return SCENE_SECTOR.get(os.path.basename(path)[:-6], CORE)
        return owner(path)

    for f in folders:                                   # a folder no code names: the one sector its users show
        if code.get(f) or f in overrides:
            continue
        users = {sector(k) for k, rs in refs.items() if folder_of(k) != f and any(folder_of(r) == f for r in rs)} - {None}
        if len(users) == 1 and next(iter(users)) in PACKS:
            pack[f] = next(iter(users))
    for _ in range(50):
        before = dict(pack)
        for s in scenes:
            if location(s) != CORE:
                pack[s] = location(s)
        for p in prefabs:
            users = code.get(p, set())
            if location(p) != CORE:                     # stays its folder's unless a core file hoists it (below)
                continue
            if CORE in users:
                pack[p] = CORE
                continue
            ps = (ref_packs(p) | users) - {SHOWCASES}
            pack[p] = next(iter(ps)) if len(ps) == 1 else CORE
        # hoisting: a core file, or another pack's file, that references a pack's file makes that file the core's
        for f, rs in refs.items():
            mine = owner(f)
            if mine == SHOWCASES or f in soft:
                continue
            for r in rs:
                theirs = owner(r)
                if theirs not in (CORE, mine, SHOWCASES):
                    lf = folder_of(r)
                    pack[lf if lf is not None else r] = CORE
        for f in folders:                               # core code wins
            if CORE in code.get(f, set()) and f not in overrides:
                pack[f] = CORE
        if pack == before:
            break
    for s in scenes:                                    # an example of 10 MB or more is a showcase
        if location(s) not in (CORE, SHOWCASES) and size_of(s) + size_of(s[:-6]) >= SHOWCASE_BYTES:
            pack[s] = SHOWCASES
    return folders, refs, pack, owner


def misplaced(folders, pack):
    """Files that lie outside the folder of the pack their users give them: (path, where it lies, where it belongs)."""
    out = []
    for f in folders:
        if location(FOLDER_PATH[f]) != pack[f]:
            out.append((FOLDER_PATH[f], location(FOLDER_PATH[f]), pack[f]))
    for k, v in sorted(pack.items()):
        if k not in FOLDER_PATH and location(k) != v:
            out.append((k, location(k), v))
    return out


def requires(scene, refs, pack, owner):
    """The other packs a scene's content comes from: what it references, and what a pack's file it uses does. A core
    file is not followed: the registries that name every pack's looks tolerate the missing ones."""
    seen, todo, out = {scene}, [scene], set()
    while todo:
        for r in refs.get(todo.pop(), ()):
            if r not in seen:
                seen.add(r)
                if owner(r) != CORE:
                    todo.append(r)
                out.add(owner(r))
    return sorted(out - {CORE, pack[scene]})


def table(folders, pack, refs, owner):
    out = {'folders': [{'folder': f, 'pack': pack[f]} for f in folders if pack[f] != CORE]}
    assets = sorted((k, v) for k, v in pack.items() if k not in folders and v != CORE and not k.startswith(TESTS))
    out['assets'] = [{'path': k, 'pack': v} for k, v in assets]
    for a in out['assets']:
        needs = requires(a['path'], refs, pack, owner) if a['path'].endswith('.unity') else []
        if needs:
            a['requires'] = needs
    out['softReferences'] = sorted(SOFT)
    return out


def manifests(folders, pack):
    """Each pack's manifest {path: text}: Assets/SimuLean.Packs/<Pack>/pack.json — what the pack holds, by paths below
    its folder. The release adds the version, the core range and the archive's hash when it builds the archive."""
    out = {}
    top = os.path.join(ROOT, PACKS_ROOT)
    for p in sorted(os.listdir(top)) if os.path.isdir(top) else []:
        if not os.path.isdir(os.path.join(top, p)):
            continue
        home = PACKS_ROOT + p + '/'
        mine = sorted(k for k, v in pack.items() if v == p and k not in FOLDER_PATH and k.startswith(home) and not k.startswith(TESTS))
        m = {'name': p,
             'folders': [f for f in folders if pack[f] == p],
             'prefabs': [k[len(home):] for k in mine if k.endswith('.prefab')],
             'scenes': [k[len(home):] for k in mine if k.endswith('.unity')]}
        out[home + 'pack.json'] = json.dumps(m, indent=2, ensure_ascii=False) + '\n'
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--write', action='store_true')
    ap.add_argument('--check', action='store_true')
    ap.add_argument('--why', default='', help='comma-separated folders: who uses them')
    args = ap.parse_args()
    if args.check and os.path.exists(OUT):
        # a tree without a pack's folder (the core as released, or a project with some packs installed) cannot be
        # classified again: its table is the release's
        listed = json.load(open(OUT, encoding='utf-8'))
        named = {e['pack'] for e in listed.get('folders', []) + listed.get('assets', [])} - {CORE}
        absent = sorted(p for p in named if not os.path.isdir(os.path.join(ROOT, PACKS_ROOT + p)))
        if absent:
            print(f'pack contents not checked: this tree has no {", ".join(absent)} pack folder ({rel(OUT)} is the release\'s)')
            return
    folders, refs, pack, owner = classify()
    if args.why:
        where = defaultdict(set)
        code_uses([rel(f) for f in walk(ASSETS)], folders, where)
        for f in args.why.split(','):
            users = sorted({(owner(k), k) for k, rs in refs.items() for r in rs
                            if (folder_of(r) == f or r == f) and folder_of(k) != f})
            print(f'{f}: pack {pack.get(f)}' + (f', in {FOLDER_PATH[f]}' if f in FOLDER_PATH else ''))
            for o, k in sorted(where.get(f, ()))[:12]:
                print(f'    code {o:<8}{k}')
            for o, k in users[:12]:
                print(f'    {o:<13}{k}')
        return
    t = table(folders, pack, refs, owner)
    text = json.dumps(t, indent=2, ensure_ascii=False) + '\n'
    wrong = misplaced(folders, pack)
    for path, lies, belongs in wrong:
        print(f'{path} lies in {lies} but its users make it {belongs}: move it there with its .meta '
              f'(python Tools/Packs/classify.py --why <folder> says who uses it)')
    if args.check:
        current = open(OUT, encoding='utf-8').read() if os.path.exists(OUT) else ''
        if current.replace('\r\n', '\n') != text:
            print(f'{rel(OUT)} is not what the tree gives: run python Tools/Packs/classify.py --write and review it')
            sys.exit(1)
        stale = [p for p, want in manifests(folders, pack).items()
                 if not os.path.exists(os.path.join(ROOT, p))
                 or open(os.path.join(ROOT, p), encoding='utf-8').read().replace('\r\n', '\n') != want]
        for p in stale:
            print(f'{p} is not what the tree gives: run python Tools/Packs/classify.py --write')
        if wrong or stale:
            sys.exit(1)
        print('pack contents up to date, every file in the folder of its pack')
        return
    sizes = defaultdict(int)
    for f in folders:
        sizes[pack[f]] += size_of(FOLDER_PATH[f])
    for a in t['assets']:
        sizes[a['pack']] += size_of(a['path']) + (size_of(a['path'][:-6]) if a['path'].endswith('.unity') else 0)
    total = size_of('Assets')
    for p in (CORE,) + PACKS + (SHOWCASES,):
        fs = [f for f in folders if pack[f] == p]
        extra = [a['path'] for a in t['assets'] if a['pack'] == p]
        mb = (total - sum(v for k, v in sizes.items() if k != CORE)) if p == CORE else sizes[p]
        print(f'{p:<13}{mb / 1e6:8.1f} MB  {len(fs):3d} folders  {len(extra):3d} other assets')
        if p != CORE:
            print('             ' + ', '.join(fs + [os.path.basename(e) for e in extra]))
    if args.write:
        with open(OUT, 'w', encoding='utf-8', newline='\n') as fh:
            fh.write(text)
        print(f'written {rel(OUT)}')
        for p, want in manifests(folders, pack).items():
            with open(os.path.join(ROOT, p), 'w', encoding='utf-8', newline='\n') as fh:
                fh.write(want)
            print(f'written {p}')


if __name__ == '__main__':
    main()
