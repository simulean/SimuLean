"""Writes the synthetic data tables of the healthcare showcase models: the surgical block's elective lists (three
orderings of the same cases) and sterile-set inventories, and the emergency department's ward-bed release table.

Every figure is generic: a published range or an engineering estimate inside one (the PARAMETERS table below names the
source and the declared range of each). Nothing here comes from a real hospital. A fixed seed makes the tables
reproducible, byte for byte; they are committed because the models, their reference runs and baselines read them.
Each table is written twice: beside its showcase scene (the Showcases pack), which reads it, and under
Assets/SimuLean.Net/Testing/Tables/ (the core), which the reference models read, so the core needs no pack.

    python Tools/Healthcare/listgen.py           # writes the tables (and a .meta for a new one)
    python Tools/Healthcare/listgen.py --check   # exit 1 unless two runs are byte-identical, the committed tables are
                                                 # current and every value is inside its declared range
"""
import hashlib
import io
import math
import os
import random
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
SURGICAL = 'Assets/SimuLean.Packs/Showcases/Scenes/Surgical_Block'
EMERGENCY = 'Assets/SimuLean.Packs/Showcases/Scenes/Emergency_Department'
# the reference models' own copy (the core runs and checks its baselines without the Showcases pack)
REFERENCE = 'Assets/SimuLean.Net/Testing/Tables'
SCENES = 'Assets/SimuLean.Packs/Showcases/Scenes'

SEED = 20261

# ── parameters: name -> (value, low, high, source). The check refuses a value outside [low, high].
PARAMETERS = {
    # booking rule of the elective lists
    'session_start': (480, 480, 480, 'design: weekday sessions 08:00-15:00'),
    'session_length': (420, 420, 420, 'design: 420 min sessions'),
    'fill': (1.0, 0.8, 1.0, 'design: lists booked to 100 % of the session (fill 0.8-1.0 explored)'),
    'gap': (30, 20, 45, 'pack: turnover median ~28.5 min, range 20-45; design booking gap 30'),
    'emergence': (10, 10, 10, 'design: theatre time = surgery + 10 min emergence'),
    'max_cases': (6, 1, 8, 'eng.: at most 6 cases a list'),
    'booking_tries': (30, 1, 100, 'eng.: draws the list office tries before a list is closed'),
    'min_booked': (10, 5, 15, 'eng.: shortest booked case'),
    'first_admission': (360, 360, 420, 'design: first two cases listed for 06:00 (called in by the model at 06:30)'),
    'admission_lead': (90, 60, 90, 'pack: admission / pre-op holding 60-90 min before the case (eng.)'),
    'dna': (0.028, 0.021, 0.035, 'pack: day-of-surgery cancellation 8 % (design band 6-10 %) x patient cause 35 %'),
    # weeks of lists (1 warm-up + 4 measured) and days of ward-bed release (16-day run + margin)
    'weeks': (5, 5, 5, 'design: 1 warm-up week + 20 measured weekdays'),
    'ed_days': (28, 17, 56, 'design: 16-day run; the table covers 4 weeks'),
    # ward-bed release: 25 admissions a day (admitted 24-26 % of 100 arrivals) x 1.3 offered
    'ward_offer_factor': (1.3, 1.3, 1.3, 'design: beds offered = 1.3 x admissions'),
    'ward_beds_per_day': (32.5, 31.2, 33.8, 'design: 32.5 beds/day = 1.3 x 24-26 admissions/day'),
}

# specialty -> (mean, sd of the booked duration, lognormal, min; ICU share; day-case share; source)
SPECIALTIES = {
    'trauma':      (90, 70, 0.08, 0.00, 'pack: emergency case lognormal 90 / 70'),
    'ortho':       (142, 58, 0.05, 0.05, 'pack: orthopaedics lognormal 142 / 58'),
    'general':     (75, 72, 0.08, 0.35, 'pack: general surgery lognormal 75 / 72'),
    'urology':     (72, 38, 0.05, 0.45, 'pack: urology lognormal 72 / 38'),
    'gynaecology': (78, 52, 0.05, 0.45, 'pack: gynaecology lognormal 78 / 52'),
    'ent':         (80, 45, 0.03, 0.55, 'eng. (design Q7): ENT / plastics 80 / 45, CV inside the pack band'),
    'paeds':       (60, 35, 0.02, 0.60, 'eng. (design Q7): paediatric 60 / 35, CV inside the pack band'),
}
# declared bands for the specialty figures: mean between the shortest estimate and the pack's longest specialty; CV
# inside the pack's published band (0.41-0.96, rounded); ICU share up to the add-ons' 12 %; day-case share up to 60 % (eng.)
SPECIALTY_BANDS = {'mean': (60, 142), 'cv': (0.40, 0.96), 'icu': (0.0, 0.12), 'daycase': (0.0, 0.60)}

# theatre -> (cluster, specialty, paediatric list)
THEATRES = {
    1: ('C1', 'trauma', 0), 2: ('C1', 'ortho', 0), 3: ('C1', 'ortho', 0), 4: ('C1', 'ortho', 0),
    5: ('C2', 'general', 0), 6: ('C2', 'general', 0), 7: ('C2', 'urology', 0), 8: ('C2', 'gynaecology', 0),
    9: ('C3', 'ent', 0), 10: ('C3', 'ent', 0), 11: ('C3', 'paeds', 1), 12: ('C3', 'paeds', 1),
}

# sterile sets per cluster: the base (x1.5) and the "fewer sets" scenario (x1)
SETS = {
    'Set_Inventory': {'C1': 15, 'C2': 18, 'C3': 15, 'E': 9},
    'Set_Inventory_x1': {'C1': 10, 'C2': 12, 'C3': 10, 'E': 6},
}
SETS_BAND = (6, 18)   # eng. (design: sets x1 and x1.5)

# ward beds released per hour, from the hour of the day (before the offer factor)
WARD_PROFILE = [(0, 0.3), (8, 0.75), (12, 2.4), (16, 1.75), (20, 0.75)]

# realised figures of the generated lists (design: ~45 cases a weekday; DNA as the parameter; pack: ICU after surgery
# ~5-10 % (eng.); both shares with a binomial tolerance)
REALISED_BANDS = {'cases_per_weekday': (40, 50), 'dna_share': (0.015, 0.045), 'icu_share': (0.03, 0.10)}

ORDERINGS = [('Lists_AsBooked', 'booked'), ('Lists_LongestFirst', 'longest'), ('Lists_ShortestFirst', 'shortest')]
LIST_COLUMNS = ['Time', 'Name', 'Q', 'theatre', 'cluster', 'seq', 'spec', 'booked', 'prev_b', 'pathway', 'dna', 'paeds',
                'last', 'u', 'pstart']


def P(name):
    return PARAMETERS[name][0]


def lognormal_params(mean, sd):
    s2 = math.log(1 + (sd / mean) ** 2)
    return math.log(mean) - s2 / 2, math.sqrt(s2)


def normal(rng):
    """A standard normal draw (Box-Muller on two uniforms of the generator: the same on every Python)."""
    u1 = 1.0 - rng.random()
    u2 = rng.random()
    return math.sqrt(-2.0 * math.log(u1)) * math.cos(2.0 * math.pi * u2)


def draw_cases(seed):
    """The cases of every theatre-day, in booking order: [(day, theatre, [case dicts])]. One draw per case, so the three
    orderings hold the same cases."""
    rng = random.Random(seed)
    book_to = P('fill') * P('session_length')
    lists = []
    for d in range(P('weeks') * 7):
        if d % 7 >= 5:
            continue
        for t, (cluster, spec, paeds) in THEATRES.items():
            mean, sd, icu, daycase, _ = SPECIALTIES[spec]
            mu, s = lognormal_params(mean, sd)
            booked, used, tries = [], 0, 0
            # the list office fills the list; a case that does not fit is booked on another day
            while tries < P('booking_tries') and len(booked) < P('max_cases'):
                b = max(P('min_booked'), round(math.exp(mu + s * normal(rng))))
                need = b + P('emergence') + (P('gap') if booked else 0)
                if used + need > book_to:
                    tries += 1
                    continue
                booked.append(b)
                used += need
            cases = []
            for b in booked:
                u = rng.random()
                pathway = 'icu' if u < icu else 'daycase' if u < icu + daycase else 'ward'
                cases.append({'booked': b, 'pathway': pathway})
            for c in cases:
                c['dna'] = 1 if rng.random() < P('dna') else 0
            for c in cases:
                c['u'] = rng.random()
            lists.append((d, t, cases))
    return lists


def list_rows(lists, order):
    rows = []
    for d, t, cases in lists:
        cluster, spec, paeds = THEATRES[t]
        idx = list(range(len(cases)))
        if order == 'longest':
            idx.sort(key=lambda i: -cases[i]['booked'])
        elif order == 'shortest':
            idx.sort(key=lambda i: cases[i]['booked'])
        start, prev = P('session_start'), 0
        for k, i in enumerate(idx):
            c = cases[i]
            admission = P('first_admission') if k < 2 else start - P('admission_lead')
            rows.append({'Time': d * 1440 + admission, 'Name': 'Patient', 'Q': 1, 'theatre': t, 'cluster': cluster,
                         'seq': k + 1, 'spec': spec, 'booked': c['booked'], 'prev_b': prev, 'pathway': c['pathway'],
                         'dna': c['dna'], 'paeds': paeds, 'last': 1 if k == len(idx) - 1 else 0,
                         'u': f"{c['u']:.6f}", 'pstart': start})
            start += c['booked'] + P('emergence') + P('gap')
            prev = c['booked']
    rows.sort(key=lambda r: (r['Time'], r['seq'], r['theatre']))
    return rows


def csv_text(columns, rows):
    out = io.StringIO()
    out.write(','.join(columns) + '\n')
    for r in rows:
        out.write(','.join(str(r[c]) for c in columns) + '\n')
    return out.getvalue()


def ward_rows():
    factor = P('ward_offer_factor')
    rows = []
    for d in range(P('ed_days')):
        for hour, per_hour in WARD_PROFILE:
            rows.append({'Start': d * 1440 + hour * 60, 'Rate': f'{per_hour * factor / 60.0:.8f}', 'Name': 'Ward Bed'})
    return rows


def generate(seed=SEED):
    """Every table: {relative path: text}."""
    files = {}
    lists = draw_cases(seed)
    for table, order in ORDERINGS:
        files[f'{SURGICAL}/{table}.csv'] = csv_text(LIST_COLUMNS, list_rows(lists, order))
    for table, counts in SETS.items():
        rows = [{'Time': 0, 'Name': 'Set', 'Q': n, 'cluster': cl} for cl, n in counts.items()]
        files[f'{SURGICAL}/{table}.csv'] = csv_text(['Time', 'Name', 'Q', 'cluster'], rows)
    files[f'{EMERGENCY}/WardBeds.csv'] = csv_text(['Start', 'Rate', 'Name'], ward_rows())
    for rel in list(files):
        files[REFERENCE + rel[len(SCENES):]] = files[rel]
    return files


# ── checks

def check_parameters():
    errors = []
    for name, (value, lo, hi, _) in PARAMETERS.items():
        if not lo <= value <= hi:
            errors.append(f'parameter {name} = {value} outside [{lo}, {hi}]')
    for spec, (mean, sd, icu, daycase, _) in SPECIALTIES.items():
        for key, v in (('mean', mean), ('cv', sd / mean), ('icu', icu), ('daycase', daycase)):
            lo, hi = SPECIALTY_BANDS[key]
            if not lo <= v <= hi:
                errors.append(f'specialty {spec}: {key} = {v:.3f} outside [{lo}, {hi}]')
    for table, counts in SETS.items():
        for cl, n in counts.items():
            if not SETS_BAND[0] <= n <= SETS_BAND[1]:
                errors.append(f'{table} {cl} = {n} outside {SETS_BAND}')
    per_day = sum(rate * P('ward_offer_factor') * ((WARD_PROFILE[i + 1][0] if i + 1 < len(WARD_PROFILE) else 24) - h)
                  for i, (h, rate) in enumerate(WARD_PROFILE))
    if abs(per_day - P('ward_beds_per_day')) > 1e-9:
        errors.append(f'ward-bed profile gives {per_day:.3f} beds/day, not {P("ward_beds_per_day")}')
    return errors


def read_table(text):
    lines = text.replace('\r\n', '\n').strip('\n').split('\n')
    header = lines[0].split(',')
    return header, [dict(zip(header, line.split(','))) for line in lines[1:]]


def check_tables(files):
    """Every cell inside its column's range, and the realised figures inside their bands."""
    errors = []
    horizon = P('weeks') * 7 * 1440
    session_end = P('session_start') + P('fill') * P('session_length')
    cases_by_ordering = {}
    for table, _ in ORDERINGS:
        header, rows = read_table(files[f'{SURGICAL}/{table}.csv'])
        if header != LIST_COLUMNS:
            errors.append(f'{table}: columns {header}')
            continue
        last_time = -1
        for n, r in enumerate(rows, 2):
            def bad(what):
                errors.append(f'{table} line {n}: {what}')
            t, seq, booked, pstart = int(r['Time']), int(r['seq']), int(r['booked']), int(r['pstart'])
            spec = r['spec']
            if t < last_time: bad('Time decreases')
            last_time = t
            if not 0 <= t < horizon: bad(f'Time {t} outside the run')
            if (t // 1440) % 7 >= 5: bad('a list on a weekend')
            if int(r['theatre']) not in THEATRES: bad(f'theatre {r["theatre"]}')
            cl, sp, pa = THEATRES[int(r['theatre'])]
            if (r['cluster'], spec, int(r['paeds'])) != (cl, sp, pa): bad('cluster / spec / paeds do not match the theatre')
            if not 1 <= seq <= P('max_cases'): bad(f'seq {seq}')
            if not P('min_booked') <= booked <= P('session_length') - P('emergence'): bad(f'booked {booked}')
            if r['pathway'] not in ('ward', 'icu', 'daycase'): bad(f'pathway {r["pathway"]}')
            if r['dna'] not in ('0', '1') or r['last'] not in ('0', '1'): bad('dna / last not 0 / 1')
            if not 0.0 <= float(r['u']) < 1.0: bad(f'u {r["u"]}')
            if not P('session_start') <= pstart: bad(f'pstart {pstart} before the session')
            if pstart + booked + P('emergence') > session_end: bad(f'planned end {pstart + booked + 10} after the session')
            if seq == 1 and (pstart != P('session_start') or int(r['prev_b']) != 0): bad('first case not at the start')
            day_time = t % 1440
            if seq <= 2 and day_time != P('first_admission'): bad('first cases not admitted at the first admission')
            if seq > 2 and day_time != pstart - P('admission_lead'): bad('admission not lead minutes before the start')
            if r['pathway'] == 'icu' and SPECIALTIES[spec][2] == 0: bad('ICU case in a specialty without ICU share')
            if r['pathway'] == 'daycase' and SPECIALTIES[spec][3] == 0: bad('day case in a specialty without day cases')
        cases_by_ordering[table] = sorted((int(r['Time']) // 1440, r['theatre'], r['booked'], r['pathway'], r['dna'], r['u'])
                                          for r in rows)
        weekdays = P('weeks') * 5
        per_day = len(rows) / weekdays
        lo, hi = REALISED_BANDS['cases_per_weekday']
        if not lo <= per_day <= hi: errors.append(f'{table}: {per_day:.1f} cases a weekday outside [{lo}, {hi}]')
        share = sum(r['dna'] == '1' for r in rows) / len(rows)
        lo, hi = REALISED_BANDS['dna_share']
        if not lo <= share <= hi: errors.append(f'{table}: DNA share {share:.3f} outside [{lo}, {hi}]')
        share = sum(r['pathway'] == 'icu' for r in rows) / len(rows)
        lo, hi = REALISED_BANDS['icu_share']
        if not lo <= share <= hi: errors.append(f'{table}: ICU share {share:.3f} outside [{lo}, {hi}]')
    if len({tuple(v) for v in cases_by_ordering.values()}) > 1:
        errors.append('the three orderings do not hold the same cases')
    for table, counts in SETS.items():
        _, rows = read_table(files[f'{SURGICAL}/{table}.csv'])
        if {r['cluster']: int(r['Q']) for r in rows} != counts: errors.append(f'{table}: counts differ from SETS')
    _, rows = read_table(files[f'{EMERGENCY}/WardBeds.csv'])
    starts = [int(r['Start']) for r in rows]
    if starts != sorted(set(starts)) or starts[0] != 0: errors.append('WardBeds: starts not strictly increasing from 0')
    day = sum(float(r['Rate']) * ((starts[i + 1] if i + 1 < len(rows) else 1440) - starts[i]) for i, r in enumerate(rows[:5]))
    if abs(day - P('ward_beds_per_day')) > 1e-3: errors.append(f'WardBeds: {day:.4f} beds on day 1')
    return errors


def meta_text(path, folder):
    """A Unity .meta with a GUID derived from the path (stable across runs and machines)."""
    guid = hashlib.md5(('simulean-healthcare:' + path).encode('utf-8')).hexdigest()
    if folder:
        return (f'fileFormatVersion: 2\nguid: {guid}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {{}}\n'
                '  userData: \n  assetBundleName: \n  assetBundleVariant: \n')
    return (f'fileFormatVersion: 2\nguid: {guid}\nTextScriptImporter:\n  externalObjects: {{}}\n  userData: \n'
            '  assetBundleName: \n  assetBundleVariant: \n')


def write(files):
    for rel, text in files.items():
        full = os.path.join(ROOT, rel)
        folder = os.path.dirname(full)
        if not os.path.isdir(folder):
            os.makedirs(folder)
        folder_meta = folder + '.meta'
        if not os.path.exists(folder_meta):
            with open(folder_meta, 'w', encoding='utf-8', newline='\n') as f:
                f.write(meta_text(os.path.dirname(rel), True))
        with open(full, 'w', encoding='utf-8', newline='\n') as f:
            f.write(text)
        if not os.path.exists(full + '.meta'):
            with open(full + '.meta', 'w', encoding='utf-8', newline='\n') as f:
                f.write(meta_text(rel, False))
        print(f'wrote {rel}')


PACKS = 'Assets/SimuLean.Packs/'


def check():
    first, second = generate(), generate()
    errors = []
    if first != second:
        errors.append('two runs with the same seed differ')
    for rel, text in first.items():
        full = os.path.join(ROOT, rel)
        if not os.path.exists(full):
            # the showcase scenes' copy comes with their content pack: a tree without the packs has only the reference
            # models' own
            if rel.replace('\\', '/').startswith(PACKS) and not os.path.isdir(os.path.join(ROOT, PACKS)):
                continue
            errors.append(f'{rel} missing: run python Tools/Healthcare/listgen.py')
            continue
        with open(full, 'r', encoding='utf-8', newline='') as f:
            on_disk = f.read().replace('\r\n', '\n')   # a Windows checkout may hold CRLF
        if on_disk != text:
            errors.append(f'{rel} is not current: run python Tools/Healthcare/listgen.py')
    errors += check_parameters()
    errors += check_tables(first)
    for e in errors:
        print('listgen: ' + e)
    if not errors:
        print(f'listgen: {len(first) // 2} tables current in the showcase scenes and in the reference models\' copy, '
              f'reproducible and inside their ranges (seed {SEED})')
    return 1 if errors else 0


def main(argv):
    if '--check' in argv:
        return check()
    errors = check_parameters()
    files = generate()
    errors += check_tables(files)
    if errors:
        for e in errors:
            print('listgen: ' + e)
        return 1
    write(files)
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
