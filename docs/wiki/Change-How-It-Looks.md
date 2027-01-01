In Spanish: [Cambiar el aspecto](https://github.com/simulean/SimuLean/wiki/Cambiar-el-aspecto)

A machine in SimuLean is two things: what it does, and the 3D model that you see. You can change the model as often as you like.

**The look does not change the results**, with one exception. A team that walks (*Travel* = *Straight* or *Grid*) goes to the place where a person stands at the machine, and that place belongs to the model.
If the walk counts in your study, choose the looks before you run the experiments.

**On this page:** [Another model](#give-a-machine-another-model) · [Your own model](#use-a-model-of-your-own) · [Hide a piece](#hide-a-piece-or-draw-nothing) · [The parts](#the-parts) · [People and vehicles](#people-and-vehicles) · [Your floor plan](#put-your-floor-plan-underneath) · [Ask an AI](#ask-an-ai) · [Where to find models](#where-to-find-models)

## Is it in the Library already?

Look first. In *Build ▸ Library*, the arrow ▾ of the Multi-Server opens machines with their look on: *CNC Machine*, *Paint Booth*, *Inspection Station*, *Weld Positioner*.
They are the same Multi-Server, with another model and another typical time: check the time.

## Give a machine another model

1. Select the machine and, in the Inspector, open **Visual**.
2. In *3D model*, press the small circle ⊙ and type a name, such as `CncMachine`. Double-click the one you want.

The new model takes the place of the old one at once. With several machines selected, all of them change.
To go back, press **Ctrl+Z**, or choose *None*: the machine is again as it came from the Library. *None* does not make it disappear; for that, see *Hide a piece, or draw nothing* below.

![The same machine twice: with the look it comes with, and as a CNC machine](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-look-before-after.png)

SimuLean's own models, by Javier Pernas-Álvarez and Diego Crespo-Pereira, are in the *Project* window, in `Assets/SimuLean.Unity/Art/Models`. You can also drag one from there to *3D model*.

![The Visual section of the machine: its 3D model, its turn, the parts hidden and what it shows](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-look-inspector.png)

*3D model* says which model you see; empty, with a note below, it is the plain shape that comes with the element. Some machines of the Library bring more than one: choose it by its name in *Look*, just below.

## Use a model of your own

**The file.** Save it as **FBX** if you can. Unity also reads OBJ, DAE and DXF. A `.blend` file works only if Blender is installed on that computer.
It does not read STL, STEP or glTF: open those in another program, such as Blender (free), and save them as FBX.

**Into the project.** Drag the file from its folder to the *Project* window, inside `Assets`; make a folder of your own there. An OBJ comes with an `.mtl` file, and perhaps pictures: bring them all together, or it arrives without colours.
Then drag it to *3D model*, as above.

**The size.** Unity counts in metres. If the machine is enormous, the file was in millimetres, and a notice under *3D model* tells you its size: select the file in the *Project* window and, in the Inspector, in *Model*, set *Scale Factor* to `0.001` and press **Apply**. If it is a hundred times too big, `0.01`.

**The direction.** Parts go through a machine along its red arrow (X), and its front, where the person stands, looks the opposite way to the blue arrow (Z).
If yours looks elsewhere, set *Turn* to 90, 180 or 270.

**The place.** If it stands beside its place, or half under the floor, open the machine in the *Hierarchy* with its little arrow, select **Model**, and move it. If you turn it or choose another model later, this is lost: set *Turn* first.

**Where the part sits.** By itself, on top of the largest piece of the model. To choose the place:

1. Right-click the machine in the *Hierarchy* ▸ *Create Empty*, and move the new object to where the part should be.
2. Select the machine again and, in *Visual*, drag that object to *Item position*.

SimuLean's models know this already: some carry marked places for the parts and for the people.

## Hide a piece, or draw nothing

Both are in *Visual*, under *3D model*: open **More of the look**.

- **A piece of the model**, such as a cover that hides the part: press *Hidden parts* and choose it by its name. Choose it again to see it. With an OBJ or FBX of your own, the pieces must be separate in the file.
- **The whole machine**: *Shows* = *Nothing*. *A mark on the floor* draws only a mark, for a step that is done elsewhere. *Its model* brings the machine back.
- **A Source, a Queue or a Sink** takes a *3D model* too. The model keeps its size even if you stretch the element. The arch of the Source or of the Sink goes away; the pad of the Queue stays, because its parts stand on it: untick *Show pad* to hide it.

## The parts

Select the **Source** and, in *Visual*, put a model in *Item prefab*: one from `Assets/SimuLean.Unity/Prefabs/Items` (a tote, a pallet, a roll cage), or your own file.
The parts also take their size from it. That matters only where a size is counted, such as a storage with measures or a load that is stacked; if you do not want it, untick *Size from model*.

They can change on the way:

- **After a machine**: put the new model in *Output look*, in the *Visual* of that machine. The parts have it from the moment the work starts.
- **Another colour, size or model at a given moment**: in *Reactions* of the machine press **+ Reaction**, and choose the action *Set Item Look* (colour and size) or *Set Item Model*.
  With *Only if* you can do it for some parts only. [All the actions](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Signals_And_Reactions.md).

## People and vehicles

Select the team and put another model in *Member Prefab*. Those of SimuLean are in `Assets/SimuLean.Unity/Prefabs/ResourceMembers`: operator, nurse, doctor, forklift, AGV, robots.
A model of your own works too, but it slides: only those of SimuLean walk or lift. The speed does not change with the look.

## Put your floor plan underneath

It helps to place the machines where they are, and people recognise their plant. It is only a drawing: it does not change any result.

![Three machines standing on their places of a floor plan](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-floor-plan.jpg)

**From the drawing itself** (DXF). SimuLean draws the lines of the layers that you choose, at their size.

1. In your CAD program, save the drawing as **DXF**. If yours is a DWG, open it there and save it as DXF.
2. In SimuLean, open *SimuLean ▸ Floor Plan from a Drawing…* and press **Choose…**.
3. If the plant looks tiny, something lies far from it, such as the title block: drag a rectangle round the plant. *Whole Drawing* goes back.
4. Measure something that you know, such as a door, because the unit that a drawing says is often wrong. Press **Set by a Distance…** and click on its two sides. If the distance is not the real one, write the real one in metres and press **Set**: the whole plan takes that scale. A long wall is better than a door, if you know how long it is.
5. Leave ticked only the layers that help: walls, columns, doors. Pass the mouse over a layer to see its lines on the plan. *None* takes all the ticks away, and then you tick two or three.
6. Press **Place It**.

The middle of the plan is now at the centre of the scene; move or turn the object to put it elsewhere. When the drawing changes, bring it again in the same way: it takes the place of the plan that there was, where you had put it. **Ctrl+Z** goes back.
Texts, dimensions and hatches are not drawn, and of a filled shape you see its outline. The window says how many things it leaves out. If it speaks of objects of an architecture program, the walls may be among them: explode them in your CAD program, or export the drawing with plain lines.

![The window: a door measured on the plan, the size in metres and the layers](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-floor-plan-window.png)

**From a picture of the plan**, when you do not have the drawing.

1. In your CAD program, save the plan as a PNG picture and cut it exactly at the outer walls, without the frame or the title. Write down how many metres that is, in width and in depth.
2. Drag the picture to the *Project* window, inside `Assets`.
3. In the SimuLean window, *Settings*, press **Add** beside *Floor Plan Underlay*. It is now selected.
4. In the Inspector, drag the picture to **Texture** and tick **Picture**. In **Drawing Rect** write the metres: *W* is the width and *H* the depth.
5. Tick **Show In Editor**, or you will see it only in Play.

The left bottom corner of the picture is at the centre of the scene.

**In both cases**, *Opacity* in the Inspector makes the plan fainter, and in Play the key **P** hides it.
To check the scale, put a machine on its place: they should be about the same size. If a large picture looks blurred, select the picture in the *Project* window, choose a larger *Max Size* and press **Apply**.

The plan of a real plant is usually confidential, and it goes with the model when you send it: ask first.

## Ask an AI

With an AI [connected to Unity](https://github.com/simulean/SimuLean/wiki/Connect-an-AI), say it as you would to a person:

> Show Machine 1 with the CNC machine of the library, and turn it so that its front faces the aisle.

> I have put `Assets/My models/Press.fbx` in the project. Use it for the element Press, check its size in metres, and put the part on its table.

> Make the parts red when they leave Inspection with `item.ok == 0`. Do not change anything else in the model.

Then look at the scene. The AI reads sizes and names well, but you see at once whether a machine is back to front.

## Where to find models

**Make your own, with an AI and Blender.** It is how the models of SimuLean's library are made: the AI writes a small program, and [Blender](https://www.blender.org), which is free, builds the model with it.

1. Install Blender (version 5), and open your AI in the SimuLean folder ([connect an AI](https://github.com/simulean/SimuLean/wiki/Connect-an-AI)).
2. Give it the measures and, if you have one, a photo:
   > Make a 3D model of a drilling machine, 1.2 m wide, 0.9 m deep and 2.1 m high, as Tools/Blender/README.md says. Take the script of the CNC machine as the pattern. First show me the quick preview.
3. Look at the pictures that it makes, and say what to change. Go on until you like it.
4. Ask for the final model, and choose it in *3D model*, as above.

[How the library's models are made](https://github.com/simulean/SimuLean/blob/main/Tools/Blender/README.md#adding-an-asset) is long: it is for the AI to read, more than for you.

**Take one that exists.** [Quaternius](https://quaternius.com) gives most of its kits in the public domain (CC0): you may use them for anything, also in class or in a paper. Read the licence inside each kit.

Anywhere else, read the licence before you download. *Free* often means free to look at, or only if you name the author, or not to be shared again; and a model that you publish inside your project is shared again.
The 3D drawing of a real machine usually belongs to its maker.
