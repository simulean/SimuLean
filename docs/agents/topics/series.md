# Building in series: many alike from a table

Read this before you write the third element, reaction or track that differs from the others only in a name, a place or a
number. The operation `each` of `simulean_apply` writes them once. The result is ordinary elements and reactions, as if
made one by one: nothing of the template runs.

```json
[{"op": "each", "rows": "Bays.csv", "save": "Bays",
  "let": {"b": "${ward}${bay|00}", "at": "=10 + 6 * (bay - 1)"},
  "do": [
   {"op": "add", "type": "MultiServer", "name": "Bay ${b}", "x": "${at}", "z": "${ward == 'A' ? 0 : 12}",
    "set": {"capacity": "${beds}", "delayStrategy": "Triangular~20~30~${longest}"}},
   {"op": "add", "type": "Reaction", "name": "Full ${b}",
    "set": {"signal": "ItemEntered", "sources": "Bay ${b}", "condition": "content('Bay ${b}') >= ${beds}",
            "actions": [{"kind": "SetElementProperty", "target": "Bay ${b}", "name": "full", "value": "1"}]}},
   {"op": "connect", "from": "Triage", "to": "Bay ${b}"},
   {"op": "connect", "from": "Bay ${b}", "to": "Isolation", "when": "isolation == 1"}]}]
```

1. Write one row's operations and check them with `validateOnly=true`: the answer's `templates[].firstRow` is the first row
   written out in full. Read it.
2. Apply. One undo step takes everything back.
3. To change them all later, send an `each` with the same table and only `set` operations.

## The parts

| Part | What it is |
|---|---|
| `rows` | a CSV file beside the model (its folder, the project or `Assets`), or a list of objects. Each column is a name |
| `count` | instead of `rows`: that many rows. `i` is the row's number, 1, 2, 3… (in a table too) |
| `${…}` | a hole, in any text: a name, a key, a place, a value, inside an expression. A column (`${bay}`) or a calculation (`${bay * 2}`, `${ward == 'A' ? 0 : 12}`), in the [expression language](../../../Assets/Docs/Expressions.md) with its arithmetic and conditions only |
| <code>${bay&#124;00}</code> | a whole number with leading zeros: `07` |
| `let` | names worked out once per row: `"=…"` a calculation, else a text with holes. Each may use the ones before it |
| `let`, a joined list | one text made from several rows: `{"count": 5, "text": "content('Ring ${i}')", "join": " + "}`; with `rows` and `when`, the rows that belong to this one (a bill of materials) |
| `when` | on an operation: only the rows where it holds. No `${}` in it: `"isolation == 1"` |
| an `each` in `do` | every bay to every nurse station; three levels at most. The inner `i` hides the outer one: keep the outer in a `let` |
| `set` | on `add`, `add_team` and `set`: several fields at once. A list of objects (`actions`, `stops`, `edges`) is written whole and replaces the old one |
| `save` | keeps the template and its tables in the model's `Templates` folder; `simulean_card` lists it. A record: it is not applied again by itself |

## What to use it for

| Many… | How |
|---|---|
| stations, bays, docks, positions with their reactions | one row each; `add` with `set`, then `connect` |
| items of **one** element's list (stops of a milk run, tracks, actions, periods) | `"set": {"stops[${i - 1}]": {…}}` on the one object |
| nodes and tracks | nodes from a table of places; `connect` from a table of pairs, with `"oneWay": true` for a track one way |
| teams, shifts, lists, downtimes | `add_team`, or `add` of the tool with `set` |
| stations each with its own table | `load_table` with `"file": "Setup_${line}.csv"` |
| product families in one table | rows of `{"product", "component", "quantity"}` and a joined list with `when` |
| decoration and 3D models | `place_model` |
| a change to things that exist | only `set` (or `move`, `remove`, `rename`) operations |
| a group already built by hand | `simulean_repeat`: a member the copies' expressions read (`content('Q1')`) becomes the copy's own; a value compared (`item.type == 'Q1'`) stays, with a warning |

Not in series: choice rules, camera views, recorder shots and maps have their own commands, one at a time.

## Limits, on purpose

- Holes read the row and nothing else: no model, no time, no random numbers. Data drawn at random or worked out elsewhere
  come in as a table, which anyone can open.
- A hole that cannot be filled is an error with its row: an unknown name, an empty cell (test one that may be empty with
  `has(x)`), a text in a sum. Two rows that add the same name are an error too.
- A key an operation does not have is an error, naming the ones it takes.
- A column no hole uses, and a `when` that never holds, are warnings.
- At most 20 000 operations in a list, counted before anything is made.

**Do not write a program outside to generate the list.** It hides how the model was made. When a part cannot be expressed
here, say which.
