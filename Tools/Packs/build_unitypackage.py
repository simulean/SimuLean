"""Builds the release's content-pack archives, without a Unity editor.

    python Tools/Packs/build_unitypackage.py <tree> <out folder> --version X.Y.Z [--table <file>] [--check <file>]

``<tree>`` is a project tree holding ``Assets/SimuLean.Packs/`` (the packs as exported:
``Tools/Release/export_public.py --packs`` / ``--pack-tree``). Every folder there with a ``pack.json`` becomes
``SimuLean-<Pack>-<version>.unitypackage`` in the out folder: a gzipped tar with one folder per asset GUID holding
``asset`` (a file's bytes; a folder has none), ``asset.meta`` and ``pathname`` — the pack's folder with everything
below it, and the ``.meta`` of ``Assets/SimuLean.Packs`` so that a project without any pack gets that folder with the
GUID every other project has. The ``pack.json`` inside carries the release's ``version`` and the pack's ``content``:
a hash of its assets as the tree has them (paths, bytes and ``.meta``), the same in every release that leaves the
pack untouched, so the editor asks for a new download only when the pack itself changed.

An archive depends only on the tree and the version: entries in GUID order, no times, owners or file names of this
machine in the tar or the gzip header, so building twice gives the same bytes (and the same hash).

Beside the archives it writes ``SimuLean-packs-<version>.json`` (each pack's name, file, size, SHA-256 and content). ``--table``
writes the same table to a file (the core's ``Assets/SimuLean.Unity/Core/PackArchives.json``, which the editor checks a
download against); ``--check`` compares it with a file instead and exits 1 when they differ.
"""
import gzip
import hashlib
import io
import json
import os
import re
import sys
import tarfile

PACKS = 'Assets/SimuLean.Packs'
GUID = re.compile(r'^guid: ([0-9a-f]{32})\s*$', re.M)
FIXTURES = re.compile(r'/Scenes/Tests(/|$)')          # never in a pack's archive
NAME = re.compile(r'^[A-Za-z0-9]+$')
VERSION = re.compile(r'^\d+\.\d+\.\d+$')


def fail(why):
    print('build_unitypackage: ' + why)
    sys.exit(1)


def archive_name(pack, version):
    return f'SimuLean-{pack}-{version}.unitypackage'


def guid_of(meta_path):
    with io.open(meta_path, encoding='utf-8', errors='replace') as f:
        m = GUID.search(f.read())
    if not m:
        fail(f'{meta_path} has no guid')
    return m.group(1)


def assets_of(tree, pack):
    """[(guid, project path, file on disk or None for a folder, its .meta on disk)] of a pack: the packs' folder, the
    pack's folder and everything below it. Fails on an asset without a .meta and on a .meta without its asset."""
    out = []

    def add(path):                                   # a project path, '/' separated
        disk = os.path.join(tree, *path.split('/'))
        meta = disk + '.meta'
        if not os.path.isfile(meta):
            fail(f'{path} has no .meta')
        if FIXTURES.search(path):
            fail(f'{path} is a fixture scene of tests: it stays in the development tree (public-exclude.txt)')
        out.append((guid_of(meta), path, None if os.path.isdir(disk) else disk, meta))

    add(PACKS)
    home = PACKS + '/' + pack
    add(home)
    for folder, dirs, files in os.walk(os.path.join(tree, *home.split('/'))):
        dirs.sort()
        rel = os.path.relpath(folder, tree).replace(os.sep, '/')
        names = set(dirs) | {f for f in files if not f.endswith('.meta')}
        for f in files:
            if f.endswith('.meta') and f[:-len('.meta')] not in names:
                fail(f'{rel}/{f} has no asset')
        for n in sorted(names):
            add(rel + '/' + n)
    seen = {}
    for guid, path, _, _ in out:
        if guid in seen:
            fail(f'{path} and {seen[guid]} share the guid {guid}')
        seen[guid] = path
    return sorted(out)


def content_of(assets):
    """What identifies a pack's content whatever the release: a hash over its assets' paths, bytes and .meta."""
    h = hashlib.sha256()

    def digest(path):
        with open(path, 'rb') as f:
            return hashlib.sha256(f.read()).hexdigest()

    for _, path, disk, meta in sorted(assets, key=lambda a: a[1]):
        h.update(f'{path}\0{digest(disk) if disk is not None else "-"}\0{digest(meta)}\n'.encode('utf-8'))
    return h.hexdigest()


def stamped(manifest_path, pack, version, content):
    """The pack's manifest as the archive carries it: with the release's version and the content's hash after its
    name."""
    with io.open(manifest_path, encoding='utf-8-sig') as f:
        m = json.load(f)
    if m.get('name') != pack:
        fail(f'{manifest_path} names the pack "{m.get("name")}", its folder is {pack}')
    stamped_m = {'name': pack, 'version': version, 'content': content}
    stamped_m.update((k, v) for k, v in m.items() if k not in ('name', 'version', 'content'))
    return (json.dumps(stamped_m, indent=2, ensure_ascii=False) + '\n').encode('utf-8')


def build(tree, pack, version, target):
    """Writes the pack's archive to target; returns its row of the table."""
    home = PACKS + '/' + pack
    assets = assets_of(tree, pack)
    content = content_of(assets)
    raw = io.BytesIO()
    # no file name and no time in the gzip header; one fixed compression level
    with gzip.GzipFile(filename='', mode='wb', fileobj=raw, compresslevel=6, mtime=0) as gz:
        with tarfile.open(fileobj=gz, mode='w', format=tarfile.USTAR_FORMAT) as tar:
            def put(name, data):
                info = tarfile.TarInfo(name)
                info.size = len(data)
                info.mode = 0o644
                info.mtime = 0
                info.uid = info.gid = 0
                info.uname = info.gname = ''
                tar.addfile(info, io.BytesIO(data))

            for guid, path, disk, meta in assets:
                if disk is not None:
                    if path == home + '/pack.json':
                        data = stamped(disk, pack, version, content)
                    else:
                        with open(disk, 'rb') as f:
                            data = f.read()
                    put(guid + '/asset', data)
                with open(meta, 'rb') as f:
                    put(guid + '/asset.meta', f.read())
                put(guid + '/pathname', path.encode('utf-8'))
    data = raw.getvalue()
    name = archive_name(pack, version)
    with open(os.path.join(target, name), 'wb') as f:
        f.write(data)
    return {'name': pack, 'file': name, 'size': len(data), 'sha256': hashlib.sha256(data).hexdigest(), 'content': content}


def table_text(version, rows):
    return json.dumps({'version': version, 'packs': rows}, indent=2) + '\n'


def main():
    argv = sys.argv[1:]

    def option(name):
        if name not in argv:
            return None
        i = argv.index(name)
        if i + 1 >= len(argv):
            fail(f'{name} needs a value')
        value = argv[i + 1]
        del argv[i:i + 2]
        return value

    version, table, check = option('--version'), option('--table'), option('--check')
    if len(argv) != 2 or not version:
        print(__doc__)
        sys.exit(2)
    tree, target = argv
    if not VERSION.match(version):
        fail(f'--version must be x.y.z (got "{version}")')
    root = os.path.join(tree, *PACKS.split('/'))
    if not os.path.isdir(root):
        fail(f'{tree} holds no {PACKS}')
    packs = sorted(n for n in os.listdir(root) if os.path.isfile(os.path.join(root, n, 'pack.json')))
    if not packs:
        fail(f'{root} holds no pack (a folder with a pack.json)')
    for pack in packs:
        if not NAME.match(pack):
            fail(f'"{pack}" is not a pack name (letters and digits)')
    os.makedirs(target, exist_ok=True)
    rows = []
    for pack in packs:
        row = build(tree, pack, version, target)
        rows.append(row)
        print(f'  {row["file"]}  {row["size"] / 1048576:.1f} MB  sha256 {row["sha256"][:16]}…')
    text = table_text(version, rows)
    with io.open(os.path.join(target, f'SimuLean-packs-{version}.json'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(text)
    if table:
        with io.open(table, 'w', encoding='utf-8', newline='\n') as f:
            f.write(text)
    if check:
        with io.open(check, encoding='utf-8-sig') as f:
            try:
                found = json.load(f)
            except ValueError:
                found = None
        if found != json.loads(text):
            fail(f'{check} is not the table of these archives: the core would refuse them (release.ps1 sets it)')
        print(f'  {check}: the table of these archives')


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    main()
