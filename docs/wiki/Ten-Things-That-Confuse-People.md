In Spanish: [Diez cosas que confunden](https://github.com/simulean/SimuLean/wiki/Diez-cosas-que-confunden)

## 1. Unity's windows and SimuLean's

Unity is a general editor, and most of its windows and menus are not for you. You need five places:

- the **SimuLean window**: the library, your models, experiments and results;
- the **Scene** view, where you build, with the SimuLean bar along the bottom;
- the **Inspector**, with the settings of what you have selected;
- the **Hierarchy**, the list of everything in the model;
- the **Game** view, where you watch it in Play.

*SimuLean ▸ Modelling Layout* arranges them for you.

## 2. Clicking connects instead of selecting

**Connect** is still on. It stays on until you leave it: press *Connect* again, or *Esc*.

![The Scene view with Connect on: its button is blue, in the bar at the bottom, and a message at the top says how to leave](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-connect.png)

## 3. An example opens as your copy

You cannot spoil an example. **Open** makes a copy, which you find in *Models ▸ My models*. The next time it asks: *Open my copy*, with your changes, or *New copy*, to start clean.

## 4. What I changed during Play is gone

That is how Unity works: what you change in the scene while it plays goes back when you stop. Stop first, then change, then save with Ctrl+S. If you only want to try values, use an experiment.

## 5. The unit of time

A new model counts in **seconds**. If you think in minutes, a machine of "4" takes 4 seconds and your day of "480" ends in 8 minutes.
The unit is in `SimClock`, the Simulation Clock: *Seconds per Time Unit*, where 60 means minutes. Set it before you type any time, because the times you have typed are not converted.
People and vehicles are the exception: with *Units* = *Physical*, a team is always in metres and seconds.

## 6. Play, or Run Headless?

**Play** is to watch: does it do what I meant? **Run Headless**, in the Simulation Clock, is to know: the whole run without the picture, much faster. It is the same model, and the same seed gives the same numbers.
To compare alternatives use neither: use an experiment, which runs each one several times.

## 7. Every run gives other numbers

It should: by default each run draws other random numbers, like another day. To repeat one, set *Seed Mode* to *Fixed* in the Simulation Clock.
For the same reason, do not decide with one run. Compare means with their intervals.

## 8. My source makes fewer items than I asked for

If the next element is full, a source with random arrivals **waits** with one item in hand and makes no more until it can pass it on. Nobody is lost, but nobody else comes.
Put a Queue with plenty of room after the source to keep every arrival, or [send those who do not fit elsewhere](https://github.com/simulean/SimuLean/blob/main/docs/guide/recipes.md#arrivals-and-demand) to count them.

## 9. The queue is short, but the parts wait

A Multi-Server has **no queue of its own**: put a Queue in front of it. And it takes the part first, and then calls the operator. If operators are scarce, the part waits *inside* the machine.
Look at the machine's time in *WAITING_FOR_RESOURCE*, not only at the queue.

## 10. Where did my results go?

The *Results* tab shows the last run. It is **not kept** unless you press *Save* there, or export it. A new run takes its place, and closing Unity loses it.

---

More of these, with the reasons: the points marked ⚠ in [how a model runs](https://github.com/simulean/SimuLean/blob/main/docs/guide/mechanics.md) and in the [element reference](https://github.com/simulean/SimuLean/blob/main/docs/guide/elements.md).
The model stops, or the figures look strange? [What to look at](https://github.com/simulean/SimuLean/blob/main/docs/guide/troubleshooting.md).
Is yours missing? [Tell us](https://github.com/simulean/SimuLean/wiki/Help-and-Community).
