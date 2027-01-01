In Spanish: [Tu primera hora](https://github.com/simulean/SimuLean/wiki/Tu-primera-hora)

Three things, in this order: build a small model, open a large one, and change one thing in it.
You need SimuLean [installed](https://github.com/simulean/SimuLean/wiki/Install) and its window open (*SimuLean ▸ Open SimuLean*).

## 1. Build a small model (about 10 minutes)

*SimuLean ▸ Tutorials ▸ First Model*. A card in the scene says what to do, and ticks each part when it is done.

![The Scene view with four elements and the card of the fifth step, The way they go](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-first-model-card.png)

You make a line where parts arrive, wait, are worked on and leave. You watch it, read its results, and answer a question with an experiment: is a second server worth it?

- **Do it for me** does a step for you. **Skip** goes past it. **Leave** closes the card and keeps your place.
- It works in a model of its own, so you cannot break anything.

**What to notice.** The machine takes 4 seconds and a part comes every 5 on average. It is fast enough, and still a queue forms, because the parts do not come evenly. That is why we simulate.

![The finished model: a source, a queue, a machine and an exit, joined by arrows](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-first-model.png)

## 2. Open a large example (about 15 minutes)

1. In the *Models* tab, choose **Examples** and go down to **Showcases**.
2. Find **AMR goods-to-person warehouse** (it reads *AMR Warehouse* until it is installed) and press **Install…**. It is the lightest of the large ones to download: 8 MB. When it is in place, SimuLean opens it.
3. Press Unity's **Play** button ▶. Robots bring shelves to six picking stations.

In Play:

- The bar at the top has pause (Space), the speed (+ and −) and the camera views.
- Drag to move over the floor, drag with the right button to turn, use the wheel to come closer.
- Click a robot or a station to see what it is doing.
- The panel *Stations* ranks them by how busy they are.

Press **Play** again to stop. What you opened is [your own copy](https://github.com/simulean/SimuLean/wiki/Ten-Things-That-Confuse-People#3-an-example-opens-as-your-copy): the example itself is never changed.

## 3. Change one thing (about 20 minutes)

The warehouse has 36 robots. **Does it need them all?** Write down your guess first.

1. In the *Experiments* tab press **Create Experimenter**, and then **Set up…**. The Experiments window opens.
2. *Parameters*: **+ Parameter**. The first list of the new row has no name and says *Element*: choose *Team* there. Now there is a field *Team*: choose *Fleet* and, in *What*, *Members*.
3. *Scenarios*: three rows, with 12, 24 and 36 members. Give each row a name that you will know in the results. Below the table, set *Runs of each scenario* to 10.
4. *Metrics*: the *output* of the element *Pick 1* (orders it finished), and the *utilization* of the team *Fleet* (how busy the robots are). Here too, the list without a name says whether it is of an *Element* or a *Team*.
   Give each one a name that you will know in the results, such as *Orders at Pick 1* and *Robots busy*. (A formula, later on, writes them with _ instead of spaces: `Orders_at_Pick_1`.)
5. **Run All**. Then open the *Results* tab.

![The Scenarios tab of the Experiments window, with three rows: 12, 24 and 36 robots, 10 replications each](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-scenarios.png)

You should find something close to this:

| Robots | Orders finished at Pick 1 | Robots busy |
|---|---|---|
| 12 | 680 ± 10 | 85 % |
| 24 | 774 ± 6 | 76 % |
| 36 | 775 ± 6 | 53 % |

![The Results tab: a bar for each scenario, with its interval; 24 and 36 robots finish the same orders](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-results.png)

With 24 robots the station finishes the same orders as with 36: the robots are not what limits it. With 12 they are.
Now ask your own question. What if there are more orders? What if each pick takes longer?

## Next

- The [learning path](https://github.com/simulean/SimuLean/wiki/Learning-Path): the other tutorials, from easy to hard.
- A model of your own: *SimuLean ▸ New Model…*, with the [modelling guide](https://github.com/simulean/SimuLean/blob/main/docs/guide/README.md#building) beside you.
- The same, with an AI that builds while you describe: [Build a model with an AI](https://github.com/simulean/SimuLean/wiki/Build-a-Model-with-an-AI).
- Another 3D model for a machine, or your own: [Change how it looks](https://github.com/simulean/SimuLean/wiki/Change-How-It-Looks).
- Before you trust a result, read [Ten things that confuse people](https://github.com/simulean/SimuLean/wiki/Ten-Things-That-Confuse-People).
