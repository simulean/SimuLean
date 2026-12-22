"""Give every SimuLean script the SimuLean logo as its icon (or its element's own icon).

Re-runnable. Creates Assets/SimuLean.Unity/Editor/Icons/SimuLean.png from the brand icon when it is
missing, then edits only the `icon:` of the MonoImporter metas: an empty icon gets the logo; a script
whose attribute names a .png icon (`Icon = "....png"` / `[Icon("....png")]`) gets that png's guid, so
its own icon shows everywhere. Minimal metas (guid only) get the standard MonoImporter block.
Run from the repository root: python Tools/Icons/apply_script_icons.py
"""
import pathlib, re, sys, uuid

ROOTS = ["Assets/SimuLean.Net", "Assets/SimuLean.Unity", "Assets/SimuLean.Optimization",
         "Assets/SimuLean.Experimentation", "Assets/SimuLean.UserLogic", "Assets/SimuLean.Continuous"]
BRAND = "Assets/SimuLean.Unity/Resources/SimuLean/Hud/Brand/simulean-icon.png"
LOGO = "Assets/SimuLean.Unity/Editor/Icons/SimuLean.png"
TEMPLATE_META = "Assets/SimuLean.Unity/Editor/Icons/Delay.png.meta"
ICON_RE = re.compile(r'(?:Icon\s*=\s*|\[Icon\(\s*)"([^"]+\.png)"')
EMPTY = "icon: {instanceID: 0}"


def make_logo():
    if pathlib.Path(LOGO).exists():
        return
    from PIL import Image
    im = Image.open(BRAND).convert("RGBA")
    im = im.crop(im.getchannel("A").getbbox())
    w, h = im.size
    s = max(w, h)
    sq = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    sq.paste(im, ((s - w) // 2, (s - h) // 2))
    sq.resize((32, 32), Image.LANCZOS).save(LOGO)
    meta = pathlib.Path(TEMPLATE_META).read_text(encoding="utf-8")
    meta = re.sub(r"^guid: [0-9a-f]{32}", "guid: " + uuid.uuid4().hex, meta, count=1, flags=re.M)
    pathlib.Path(LOGO + ".meta").write_bytes(meta.encode("utf-8"))


def guid_of(path):
    text = pathlib.Path(path + ".meta").read_text(encoding="utf-8")
    return re.search(r"^guid: ([0-9a-f]{32})", text, re.M).group(1)


def ref(guid):
    return "icon: {fileID: 2800000, guid: %s, type: 3}" % guid


def block(icon):
    return ("MonoImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  defaultReferences: []\n"
            "  executionOrder: 0\n  %s\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n" % icon)


def main():
    make_logo()
    logo = guid_of(LOGO)
    changed, own = 0, []
    for root in ROOTS:
        for cs in sorted(pathlib.Path(root).rglob("*.cs")):
            meta = pathlib.Path(str(cs) + ".meta")
            if not meta.exists():
                continue
            text = meta.read_text(encoding="utf-8")
            m = ICON_RE.search(cs.read_text(encoding="utf-8", errors="ignore"))
            target = None
            if m and pathlib.Path(m.group(1)).exists():
                target = ref(guid_of(m.group(1)))
                own.append(cs.name)
            if "MonoImporter:" not in text:
                new = text.rstrip("\n") + "\n" + block(target or ref(logo))
            else:
                cur = re.search(r"^  icon: .*$", text, re.M)
                if cur is None:
                    continue
                if target is None:
                    if cur.group(0).strip() != EMPTY:
                        continue
                    target = ref(logo)
                new = text[:cur.start()] + "  " + target + text[cur.end():]
            if new != text:
                meta.write_bytes(new.encode("utf-8"))
                changed += 1
    print("changed %d metas; own icons: %s" % (changed, ", ".join(own) or "none"))


if __name__ == "__main__":
    sys.exit(main())
