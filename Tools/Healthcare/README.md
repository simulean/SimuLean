# Healthcare showcase tables (`listgen.py`)

`listgen.py` writes the synthetic data tables read by the two healthcare showcase models: the surgical block and the
emergency department. **Every figure is generic.** Each one is a published range from the showcase's reference pack, or
an engineering estimate (eng.) inside such a range. No table holds or is calibrated on data from a real hospital. The
seed is fixed (`SEED = 20261`), so the tables come out byte for byte the same on every run. They are committed because
the models, their reference runs and their baselines read them. **Regenerate them on purpose only**: a changed table
changes every seeded result of those models.

```powershell
python Tools/Healthcare/listgen.py
```

```powershell
python Tools/Healthcare/listgen.py --check
```

The first command writes the tables, plus a `.meta` for any new file or folder (its GUID comes from the path). The
second exits with 1 unless all of these hold:
- two runs with the seed give identical bytes;
- the committed tables are current (line endings ignored, since a Windows checkout holds CRLF);
- every parameter is inside its declared range;
- every cell is inside its column's range;
- the realised figures are inside their bands.

`StandaloneTests/run-all.ps1` runs the check (`== listgen`).

## Tables

| File | Model table | Read by | Columns |
|---|---|---|---|
| `Assets/SimuLean.Packs/Showcases/Scenes/Surgical_Block/Lists_AsBooked.csv` | *Lists* (base), *Lists_AsBooked* | `Source` *Elective List*, Schedule | `Time`, `Name`, `Q`, `theatre`, `cluster`, `seq`, `spec`, `booked`, `prev_b`, `pathway`, `dna`, `paeds`, `last`, `u`, `pstart` |
| `…/Surgical_Block/Lists_LongestFirst.csv` | *Lists_LongestFirst* | scenario `data:Lists.from` | same |
| `…/Surgical_Block/Lists_ShortestFirst.csv` | *Lists_ShortestFirst* | scenario `data:Lists.from` | same |
| `…/Surgical_Block/Set_Inventory.csv` | *Set Inventory* | `Source` *Set Inventory*, Schedule | `Time`, `Name`, `Q`, `cluster` |
| `…/Surgical_Block/Set_Inventory_x1.csv` | *Set Inventory_x1* | scenario `data:Set Inventory.from` | same |
| `Assets/SimuLean.Packs/Showcases/Scenes/Emergency_Department/WardBeds.csv` | *WardBeds* | `Source` *Ward Bed Release*, RateTable | `Start`, `Rate` (beds per minute), `Name` |

Times are model minutes from Monday 00:00 of the first week.

Each table is written twice with the same content: beside its scene (above) and in
`Assets/SimuLean.Net/Testing/Tables/<Scene>/`, the copy the reference models read, so the engine's tests need no
content pack. `listgen.py --check` compares both.

### Elective lists

These are one row per listed case, sorted by `Time`. The schedule source makes a patient at its planned admission.
- `Time`: the planned admission. The first two cases of a list are listed for 06:00, and the model calls them in at
  its `firstAdmission` property. A later case is admitted 90 min before its planned start.
- `theatre` (1–12), `cluster` (C1–C3), `spec`, `paeds` (0 / 1): the list's theatre and specialty.
- `seq`: the case's place in the list.
- `booked`: the booked duration (min).
- `prev_b`: the previous case's booked duration (0 for the first case).
- `pstart`: the planned start.
- `pathway` (`ward` / `icu` / `daycase`) and `dna` (0 / 1): the case's own draws.
- `last` (0 / 1): marks the list's last case, whose exit gives the overtime.
- `u`: a uniform draw fixed per case. It is the same in the three orderings, so a model can use it as a common
  random number.

**How a list is filled.** The list office books cases into the 420-min session until it is full. Each case takes
`booked + 10` (emergence), plus the 30-min booking gap before every case but the first. A drawn case that does not fit
is booked on another day. After 30 such misses, or 6 cases, the list is closed. The cases are drawn once, in booking
order. The three files then order the same cases three ways: as booked, longest first, shortest first. `pstart`,
`prev_b`, `seq`, `last` and the admission times follow each order.

There are 25 weekdays (5 weeks: 1 warm-up and 4 measured) × 12 theatres. That gives 1 110 cases, or 44.4 a weekday.
The realised DNA share is 2.1 % and the ICU share 5.0 %.

### Sterile sets

There is one row per cluster at time 0. The base is ×1.5 of the first design: C1 15, C2 18, C3 15, E 9. The
*fewer sets* scenario is ×1: 10, 12, 10, 6.

### Ward-bed release

Beds are offered per hour from the hour of the day. The rates are 0.3 from 00:00, 0.75 from 08:00, 2.4 from 12:00, 1.75
from 16:00 and 0.75 from 20:00, each × 1.3. That makes 32.5 beds a day. The table covers 28 days (the run is 16). The
source's `demandFactor` scales it (the *Ward beds offered* lever, 1.0–1.2).

## Parameters, their sources and declared ranges

"Pack" is the showcase's reference pack of published figures. "Design" is the models' design sheet, which takes its
values from the pack. "(eng.)" marks an engineering estimate inside a published range.

| Parameter | Value | Declared range | Source |
|---|---|---|---|
| Session | 08:00, 420 min | fixed | design: weekday sessions 08:00–15:00 |
| List fill | 100 % | 80–100 % | design: lists booked to 100 % of the session |
| Booking gap | 30 min | 20–45 | pack: turnover median ~28.5 min, range 20–45 |
| Emergence | 10 min | fixed | pack: emergence 10 min (eng.) |
| Cases a list (max) | 6 | 1–8 | eng. |
| Booking tries before closing | 30 | 1–100 | eng. |
| Shortest booked case | 10 min | 5–15 | eng. |
| First admission (list time) | 06:00 | 06:00–07:00 | design: first two cases listed for 06:00 |
| Admission lead, later cases | 90 min | 60–90 | pack: admission and pre-op holding 60–90 min before the case (eng.) |
| Did not attend | 2.8 % | 2.1–3.5 % | pack: day-of-surgery cancellation 8 % (design band 6–10 %) × patient cause 35 % (eng.) |
| Trauma list, theatre 1 | lognormal 90 / 70 | mean 60–142, CV 0.40–0.96 | pack: emergency case durations |
| Orthopaedics, theatres 2–4 | 142 / 58 | same | pack: published specialty durations |
| General surgery, theatres 5–6 | 75 / 72 | same | pack |
| Urology, theatre 7 | 72 / 38 | same | pack |
| Gynaecology, theatre 8 | 78 / 52 | same | pack |
| ENT / plastics, theatres 9–10 | 80 / 45 | same | eng. (design question Q7): CV inside the pack's band |
| Paediatric, theatres 11–12 | 60 / 35 | same | eng. (design question Q7): CV inside the pack's band |
| ICU share by specialty | 0.02–0.08 | 0–0.12 | pack: ICU after surgery ~5–10 % (eng.); the add-ons' 12 % as the top |
| Day-case share by specialty | 0–0.60 | 0–0.60 | eng. |
| Sterile sets per cluster | 6–18 | 6–18 | design (eng.): sets ×1 and ×1.5 |
| Ward beds offered | 32.5 a day | 31.2–33.8 | design: 1.3 × 24–26 admissions a day (admitted share 24–26 % of 100 arrivals) |
| Weeks of lists / days of beds | 5 / 28 | 5 / 17–56 | design: 1 + 4 weeks; 16-day run |

The realised bands are 40–50 cases a weekday (design ≈ 45), a DNA share of 1.5–4.5 % and an ICU share of 3–10 %. The
two shares allow a binomial tolerance around the parameter.

The mean band runs from the shortest estimate (60) to the pack's longest specialty (142). The CV band is the pack's
published 0.41–0.96, rounded down.
