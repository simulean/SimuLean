In Spanish: [Versiones](https://github.com/simulean/SimuLean/wiki/Versiones)

Use the latest version, from the [releases page](https://github.com/simulean/SimuLean/releases/latest). But if you are in the middle of a course or a study, stay with the one you have until it ends.

Write down which one it is, and cite it: each release has [its own DOI](https://github.com/simulean/SimuLean/wiki/Research#how-to-cite). From 1.6.1 on, the card of a model says which version last saved it.

## What the numbers mean

| It goes from | What to expect |
|---|---|
| 1.6.1 to 1.6.2 | Fixes and additions. Your models go on working, and with a seed they give the same results, unless a wrong figure is corrected. The notes say which. To close a security hole, something may be refused that was not before: the notes say what to do instead. |
| 1.6 to 1.7 | Results with a seed may change. The notes say so at the top. |
| 1 to 2 | Something may be gone. |

The notes are on the page of each release and in the [changelog](https://github.com/simulean/SimuLean/blob/main/CHANGELOG.md).

## Move to a new version

A new version is a whole new folder. It goes beside the old one, never on top of it: the old folder is your way back.

1. Read the notes, *Breaking* first.
2. Download the new version and open it, as in [Install](https://github.com/simulean/SimuLean/wiki/Install#step-by-step). Look at which Unity it asks for.
3. Install [your packs](https://github.com/simulean/SimuLean/wiki/Install#content-packs) again.
4. Bring your models:
   - **One or a few**, from 1.6.1 on: *Export…* in the old version and *Open file…* in the new one ([how](https://github.com/simulean/SimuLean/wiki/Send-a-Model)).
   - **All of them**: close Unity, and copy from the old folder to the new one what you have of this list.
5. Open each model and run *SimuLean ▸ Model Check*.
6. Run it, and compare with the old version: the averages with their intervals, not one run.

| What to copy | What it is |
|---|---|
| `Assets/SimuLeanModels`, and `SimuLeanModels.meta` beside it | Your models |
| Your files in `Assets/SimuLean.UserLogic`, each with its `.meta` | Your choice rules |
| `Assets/SimuLeanCharts`, and its `.meta` | The charts you saved |
| `SimuLeanData` | The database of the project |
| `SimuLeanResults` | The results you exported |
| `ProjectSettings/SimuLeanSettings.json` | SimuLean's settings, if you changed them |
| Your own 3D models and pictures, with their `.meta` | The look of your models |

The `.meta` files matter: Unity finds things by them.

## Go back

Open the old folder: your models are there as you left them. A model saved in a newer version may not work in an older one, so do not bring it back.

## What not to mix

The packs, the runner and the Python files belong to one version. Take them from the same release as your SimuLean, and export a model for Python again after you move.

## Models of 1.5

Most of them open and run. With a seed they give other numbers, because 1.6 draws its random numbers in another way: compare averages. Three things are different:

- **A milk run on demand.** That mode is gone. The model opens, but it does not run until you choose: a team with a capacity and rounds, or fixed tours, which give other results. SimuLean 1.5.1 still runs it as it was.
- **The old cross-belt sorter.** Its pieces are not drawn. The results do not change.
- **The old pieces of *Shipbuilding*.** They are kept, but the Library no longer offers them.

We test models from 1.5 on. With an older one, follow the same steps and compare its results.

## If something goes wrong

Go on in the old version, and [tell us](https://github.com/simulean/SimuLean/wiki/Help-and-Community): both versions, what *Model Check* says and, if you can, the model.
