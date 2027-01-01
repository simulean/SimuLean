In Spanish: [Enviar un modelo](https://github.com/simulean/SimuLean/wiki/Enviar-un-modelo)

SimuLean writes a model as **one file**, to send by e-mail or to hand in. The other person opens it in their SimuLean.

## Send it

1. In *Models ▸ My models*, press **Export…** in the row of the model. For the model that is open, *SimuLean ▸ Export Model…* does the same.
2. If it has changes that are not saved, press *Save and export*.
3. Choose where to keep it. You get one file with the name of your model: `Workshop.simulean`.

The file is a copy. Your model stays where it is, and what you change afterwards is not in the file: export it again.

**It takes** the model with its card, layouts and experiments, its data files, its choice rules, and the 3D models of your own that it uses.
**It does not take** your saved results, nor the content of the packs. Some things more stay out, and SimuLean names them when you export: data files outside the project, tables read from the project's database, C# code of yours outside the folder of the model that is not a choice rule, and programs, such as a planner that you registered.

You both need version 1.6.1 or later. Tell the other person which one you have, and which packs the model uses.

## Open one that you get

A double click on the file does not open it: SimuLean is not a program of its own, it works inside Unity. So:

1. Open your SimuLean project in Unity. If you have none, [install SimuLean](https://github.com/simulean/SimuLean/wiki/Install) first.
2. In *Models ▸ My models*, press **Open file…**, or choose *SimuLean ▸ Open Model File…*, and look for the `.simulean` file.

It comes into *My models* as a copy of your own. Neither the file nor the other person's model changes, and it never replaces a model of yours: if you have one with that name, the new one is `Workshop_2`. If the file was given another name, the model takes it. To send it back, export it.

SimuLean may ask something before it opens it:

| It says | What to do |
|---|---|
| The model needs a pack that you do not have | Let SimuLean install it. Without it the model opens, and some objects are not drawn. |
| It was made with a later version than yours | Update SimuLean first. In your version it may give other results, or not work. |
| It brings code that another person wrote | Code can do on your computer anything that you can do. Open it only if you trust who sent it. Code that does not work in your project is refused. |
| It does more than a simulation | The model has no code, but it would start your planner, call a method, read from another computer or open a database outside your project. SimuLean lists what. Open it only if you know why, and trust who sent it. |

A file that holds a program is refused. If the model says which program makes its videos (*Ffmpeg Path* of a recorder), that is taken out and SimuLean tells you.

Before you delete a model, read the question: when two models came with the same script, the second uses the one of the first, and SimuLean names it.

## Show it to someone without SimuLean

They cannot open the model, but they can see it:

- **The results**: *Results ▸ Export ▸ Report of this view* writes one page with the charts and tables. It opens in any browser.
- **How it works**: *SimuLean ▸ Model Map*, and then *Export*, writes a diagram with the decisions in sentences, for the browser too.
- **The model running**: a video. SimuLean has a [recorder](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Optional_Runtime_Tools.md#speed-profile-and-recorder) that follows the camera views you choose; the recorder of your own computer serves too.
- **To calculate with it, without Unity**: *Experiments ▸ Export for Python…* writes the model for [a Python program](https://github.com/simulean/SimuLean/blob/main/Tools/Python/README.md). It runs, but there is nothing to see.
