"""Checks that a translated document still says what its original says: the practicals of the Education pack (X.es.md
beside X.md) and the pages of the wiki, whose translations are in a folder, with a name of their own (WIKI): it is the title of the page there.

A translation is compared block by block (a heading, a paragraph, a list, a table), so an edit of one version alone is
found where it was made:

- the same blocks in the same order: headings, tables with their rows and cells, list items, paragraphs;
- the same numbers in each block, and in each row of a table in the same order. The translation writes the decimal comma
  in its text, and the point only in code, which is what is typed in the program;
- the same text in `code` (a block marked ```text is prose: only its numbers);
- the terms of the screen, which are in *italics* and in English, in the same section (a sentence in italics is not a
  term); the names and types of the elements to build, in a table that lists them;
- each version links to the other below its title (a page of the wiki has no title in it: at its top), and the statement of a practical names no solution;
- in the wiki, the same links in each block, to the translated page where there is one, and to a heading that is there; and
  no page without its translation.

    python Tools/Docs/translations.py               # exit 1 when a pair disagrees
    python Tools/Docs/translations.py --self-test   # the comparison on its samples (every run does it too)
"""
import collections
import io
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
PRACTICALS = os.path.join(ROOT, 'Assets', 'SimuLean.Packs', 'Education')
SUFFIX = '.es.md'
WIKI_FOLDER = os.path.join(ROOT, 'docs', 'wiki')
WIKI_ES = os.path.join(WIKI_FOLDER, 'es')
WIKI_ADDRESS = 'https://github.com/simulean/SimuLean/wiki/'
# page: its translation. GitHub leaves the folder out of the address of a page, so the names must differ; without accents,
# so that an address is read as it is written. The folder has its own _Sidebar.md: each language shows only its pages.
WIKI = {
    'Home': 'Inicio', 'Install': 'Instalar', 'Your-First-Hour': 'Tu-primera-hora', 'The-Words': 'Las-palabras',
    'Ten-Things-That-Confuse-People': 'Diez-cosas-que-confunden', 'Change-How-It-Looks': 'Cambiar-el-aspecto', 'Send-a-Model': 'Enviar-un-modelo',
    'Versions': 'Versiones',
    'Connect-an-AI': 'Conectar-una-IA', 'Build-a-Model-with-an-AI': 'Hacer-un-modelo-con-una-IA', 'Teaching-with-SimuLean': 'Docencia-con-SimuLean',
    'Learning-Path': 'Ruta-de-aprendizaje', 'Practicals': 'Practicas', 'Running-the-Class': 'Dar-la-clase', 'Computer-Room': 'Aula-de-ordenadores',
    'Research': 'Investigar', 'Developers': 'Desarrolladores', 'Help-and-Community': 'Ayuda-y-comunidad',
}
# words in italics for emphasis, not names of the screen
EMPHASIS = {'inside', 'before', 'yes', 'why', 'use tools', 'add an element', 'connect', 'validate', 'run', 'compare'}
# the practicals: a translation gives each name in both languages once, and then its own
EMPHASIS |= {'Variability', 'Packing hall', 'Routing rules', 'Push against pull', 'Constant work in progress'}

FENCED_TEXT = re.compile(r'```text\n.*?```', re.S)     # a text to fill in or to paste, which is translated
MAIL = re.compile(r'\[[^\]]*\]\(mailto:[^)]*\)')           # not compared: a page may say where the address is
CODE = re.compile(r'`([^`]+)`')
LINK = re.compile(r'\]\(([^)]+)\)')
ITALIC = re.compile(r'(?<!\*)(?:\*{2})?\*([^*\s](?:[^*]*[^*\s])?)\*(?!\*(?!\*))')
NUMBER = re.compile(r'[−+]?\d+(?![\d.]*D\b)(?:\.\d+)?')     # not the 3 of 3D
VERSION = re.compile(r'\b\d+\.\d+\.\w+|\b(?:Unity|Ubuntu|or|o|la|BY) \d+\.\d+|\b10\.\d{4,}/\S+|arXiv:[\d.]+')   # their points are no decimals
TYPED = re.compile(r'[\s\d.,()−-]+')            # code that is only figures: a value to type


def blocks(text):
    """The blocks of a document: its text between blank lines."""
    return [b for b in re.split(r'\n[ \t]*\n', text.replace('\r\n', '\n').strip()) if b.strip()]


def kind(block):
    first = block.lstrip().split('\n')[0]
    heading = re.match(r'#+ ', first)
    return heading.group(0) if heading else 'a table' if first.startswith('|') else 'a list' if re.match(r'(-|\d+\.) ', first) else 'text'


def parts(block):
    """What is compared one by one: the rows of a table, the items of a list, or the whole block."""
    if kind(block) == 'a table':
        return [r for r in block.split('\n') if not re.fullmatch(r'[|\s:-]+', r)]
    if kind(block) == 'a list':
        return re.split(r'\n(?=[ \t]*(?:-|\d+\.) )', block)
    return [block]


def code(text):
    """The code of a text, but the values to type: those count as numbers."""
    return collections.Counter(c.replace(SUFFIX, '.md') for c in CODE.findall(FENCED_TEXT.sub(' ', text)) if not TYPED.fullmatch(c))


def numbers(text, comma):
    """The numbers of a text outside code and links, with those typed in code. comma: a decimal comma in the text."""
    text = MAIL.sub(' ', FENCED_TEXT.sub(lambda m: m.group(0).replace('`', ' '), text))
    prose = LINK.sub(']', CODE.sub(lambda m: ' ' if not TYPED.fullmatch(m.group(1)) else '\0' + m.group(1) + '\0', text))
    if comma:
        prose = ''.join(s if i % 2 else re.sub(r'(?<=\d),(?=\d)', '.', s) for i, s in enumerate(prose.split('\0')))
    return NUMBER.findall(prose)


def terms(text):
    """The terms in italics, without the sentences (a full stop, quotation marks, or more than five words)."""
    found = (' '.join(t.split()) for t in ITALIC.findall(CODE.sub(' ', text)))
    return {t for t in found if t[-1] not in '.?:!' and t[0] not in '"“«' and t.count(' ') < 5 and t not in EMPHASIS}


def cells(row):
    return [c.strip() for c in row.strip().strip('|').split('|')]


def compare(original, translation):
    """The differences between two versions, each as a sentence."""
    a, b = blocks(original), blocks(translation)
    for x, y in zip(a, b):
        if kind(x) != kind(y):
            return [f'"{y[:60]}" is {kind(y)} where the original has {kind(x)}: "{x[:60]}"']
    if len(a) != len(b):
        return [f'{len(b)} blocks, and the original has {len(a)}: the last ones differ']
    bad, section, wanted, there = [], a[0], set(), ''

    def close():
        for t in sorted(wanted):
            if t not in there:
                bad.append(f'"{section[:60]}": the term *{t}* is not in the translation')

    for x, y in zip(a, b):
        if kind(x) == '## ':
            close()
            section, wanted, there = x, set(), ''
        wanted |= terms(x)
        there += ' ' + ' '.join(y.split())
        p, q = parts(x), parts(y)
        if len(p) != len(q):
            bad.append(f'"{y[:60]}": {len(q)} rows or items, and the original has {len(p)}')
            continue
        table = kind(x) == 'a table'
        elements = table and cells(p[0])[:2] == ['Name', 'Element']
        for n, (m, o) in enumerate(zip(p, q)):
            if table and len(cells(m)) != len(cells(o)):
                bad.append(f'"{o[:60]}": {len(cells(o))} cells, and the original has {len(cells(m))}')
            was, now = numbers(m, False), numbers(o, True)
            if (was != now) if table else (sorted(was) != sorted(now)):
                lost, new = (list((collections.Counter(s) - collections.Counter(t)).elements()) for s, t in ((was, now), (now, was)))
                bad.append(f'"{o[:60]}": numbers of the original not here {lost}, numbers only here {new}'
                           + ('' if lost or new else ', the order differs'))
            if re.search(r'\d\.\d', VERSION.sub(' ', LINK.sub(']', CODE.sub(' ', o)))):
                bad.append(f'"{o[:60]}": a decimal point outside code')
            if code(m) != code(o):
                bad.append(f'"{o[:60]}": code {sorted((code(m) - code(o)).elements())} missing, {sorted((code(o) - code(m)).elements())} added')
            if elements and n and (cells(m)[0] != cells(o)[0] or cells(m)[1].split(',')[0] != cells(o)[1].split(',')[0]):
                bad.append(f'"{o[:60]}": the element is "{cells(m)[0]}", a {cells(m)[1]}')
    close()
    return bad


def linked(text, to):
    """Whether the text links to the other version below its title, or at its top when it has none."""
    b = blocks(text)
    first = 1 if b and kind(b[0]) == '# ' else 0
    return len(b) > first and f']({to})' in b[first]


def anchors(text):
    """The addresses of the headings of a page, as GitHub makes them."""
    titles = (re.sub(r'[*`]', '', l.lstrip('#').strip()) for l in text.split('\n') if re.match(r'#+ ', l))
    return {re.sub(r'[^\w\- ]', '', t.lower()).replace(' ', '-') for t in titles}


def wiki_links(original, translation, pages):
    """The links of a translated page that are not those of its original. pages: the text of each translated page there is."""
    bad = []
    for x, y in list(zip(blocks(original), blocks(translation)))[1:]:     # the first is the link to the other version
        wanted, there = collections.Counter(), collections.Counter()
        for link in LINK.findall(MAIL.sub(' ', x)):
            page, _, anchor = link.partition('#')
            page = page.replace(WIKI_ADDRESS, '') if page.startswith(WIKI_ADDRESS) else page
            wanted[(WIKI.get(page, page), anchor if page.startswith('http') else bool(anchor))] += 1
        for link in LINK.findall(MAIL.sub(' ', y)):
            page, _, anchor = link.partition('#')
            page = page.replace(WIKI_ADDRESS, '') if page.startswith(WIKI_ADDRESS) else page
            there[(page, anchor if page.startswith('http') else bool(anchor))] += 1
            heads = anchors(pages[page] if page else translation) if page in pages or not page else None
            if anchor and heads is not None and anchor not in heads:
                bad.append(f'"{y[:60]}": there is no heading #{anchor} in {page or "the page"}')
        if wanted != there:
            bad.append(f'"{y[:60]}": links {sorted(map(str, wanted - there))} missing, {sorted(map(str, there - wanted))} added')
    return bad


SAMPLE = ('# Title\n\n## Data\n\nWait 1.5 s, in *Max Time (s)*. *Is it so?*\n\n| Name | Element |\n|---|---|\n| Saw | Queue, 2 places |\n\n'
          '- Rate: 0.4\n- `stay_avg` of 3\n\n```text\nHOW LONG 8 h\n```\n')
SAME = ('# T\n\n## D\n\nW 1,5 s, *Max Time (s)* (t). *So?*\n\n| N | E |\n|---|---|\n| Saw | Queue, 2 p |\n\n- R: `0.4`\n- 3, `stay_avg`\n\n```text\nH L 8 h\n```\n')
SAMPLE_LINKS = (f'l\n\n[a]({WIKI_ADDRESS}Install#if-wrong), [b](https://x.org/y#z)\n', f'l\n\n[a]({WIKI_ADDRESS}Instalar#si-va-mal), [b](https://x.org/y#z)\n')
CHANGES = [('1,5', '1,6'), ('1,5', '1.5'), ('*Max Time (s)*', '*T*'), ('| Saw', '| S'), ('Queue', 'Q'), ('2 p', '3 p'), ('stay_avg', 'stay'),
           ('0.4', '0.5'), ('8 h', '9 h'), ('```text', '```'), ('- 3, ', '3, '), ('## D\n\n', ''), ('| Saw | Queue, 2 p |', '| Saw | Queue, 2 p | x |')]


def self_test():
    bad = [f'translations.py: the sample pair differs: {d}' for d in compare(SAMPLE, SAME)]
    pages = {'Instalar': '# Instalar\n\n## Si va mal\n'}
    bad += [f'translations.py: the sample links differ: {d}' for d in wiki_links(*SAMPLE_LINKS, pages)]
    for x, y in (('Instalar', 'Install'), ('si-va-mal', 'mal'), ('x.org', 'w.org'), ('#z', '#w')):
        if not wiki_links(SAMPLE_LINKS[0], SAMPLE_LINKS[1].replace(x, y, 1), pages):
            bad.append(f'translations.py: the link changed from "{x}" to "{y}" is not found')
    return bad + [f'translations.py: "{x}" changed to "{y}" is not found' for x, y in CHANGES if not compare(SAMPLE, SAME.replace(x, y, 1))]


def read(path):
    with io.open(path, encoding='utf-8') as f:
        return f.read()


def pairs():
    """Each (original, translation) in the tree."""
    for folder, _, files in sorted(os.walk(PRACTICALS)):
        for f in sorted(files):
            if f.endswith(SUFFIX):
                yield os.path.join(folder, f[:-len(SUFFIX)] + '.md'), os.path.join(folder, f)
    for page, translated in [*WIKI.items(), ('_Sidebar', '_Sidebar')]:
        yield os.path.join(WIKI_FOLDER, page + '.md'), os.path.join(WIKI_ES, translated + '.md')


def without_pair():
    """The pages of the wiki, in either language, that WIKI does not name."""
    for folder, names in ((WIKI_FOLDER, WIKI), (WIKI_ES, WIKI.values())):
        for f in sorted(os.listdir(folder)):
            if f.endswith('.md') and f != '_Sidebar.md' and f[:-3] not in names:
                yield os.path.relpath(os.path.join(folder, f), ROOT).replace('\\', '/')


def main():
    bad, count = self_test(), 0
    if '--self-test' not in sys.argv:
        pages = {t: read(os.path.join(WIKI_ES, t + '.md')) for t in WIKI.values() if os.path.exists(os.path.join(WIKI_ES, t + '.md'))}
        bad += [f'{p}: it has no translation, or no original, in WIKI' for p in without_pair()]
        for original, translation in pairs():
            count += 1
            name = os.path.relpath(translation, ROOT).replace('\\', '/')
            if not os.path.exists(original) or not os.path.exists(translation):
                bad.append(f'{name}: it is not there, or its original is not')
                continue
            a, b = read(original), read(translation)
            bad += [f'{name}: {d}' for d in compare(a, b)]
            wiki = os.path.dirname(translation) == WIKI_ES
            home = {'_Sidebar.md': 'Inicio.md'}, {'_Sidebar.md': 'Home.md'}     # a side bar links to the home page of the other
            to_b, to_a = ((WIKI_ADDRESS + h.get(os.path.basename(p), os.path.basename(p))[:-3] if wiki else os.path.basename(p))
                          for p, h in zip((translation, original), home))
            if wiki:
                bad += [f'{name}: {d}' for d in wiki_links(a, b, pages)]
            if not linked(a, to_b) or not linked(b, to_a):
                bad.append(f'{name}: the two versions do not link to each other below their titles')
            if os.path.basename(original) == 'Statement.md' and re.search('soluci|solution', b, re.I):
                bad.append(f'{name}: a statement names no solution')
    print('\n'.join(bad) or f'  {count} translated document(s) agree with their originals')
    sys.exit(1 if bad else 0)


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    main()
