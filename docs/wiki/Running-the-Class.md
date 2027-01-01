In Spanish: [Dar la clase](https://github.com/simulean/SimuLean/wiki/Dar-la-clase)

For the lecturer who has already chosen a [course plan](https://github.com/simulean/SimuLean/wiki/Teaching-with-SimuLean#course-plans).

## One version for the whole term

Everybody uses the same SimuLean and the same Unity until the term ends, even if a new version comes out. Write the version in your first statement. What changes from one to another, and how to move, is in [Versions](https://github.com/simulean/SimuLean/wiki/Versions).

## Groups

Two students at one computer work well: one builds, the other checks against the statement, and then they change places.
Two people cannot work on one model at the same time. In a project of three or four, each can build a version to compare, or they share the work: model, data, experiments, report.

## When a student is stuck

In this order:

1. *SimuLean ▸ Model Check* lists what is wrong in the model.
2. In a tutorial, **Do it for me** does the step.
3. [Ten things that confuse people](https://github.com/simulean/SimuLean/wiki/Ten-Things-That-Confuse-People).
4. A classmate, and then you.

In a tutorial, if it takes too long, **See it finished** opens the model that it ends with, and the student goes on from there. Write down where they get stuck: it will help you next year, and [us](https://github.com/simulean/SimuLean/wiki/Help-and-Community) too.

## What students hand in

- **The model**, as one file: **Export…**, in the row of the model in *Models ▸ My models*. Ask for a name that tells you whose it is, such as `Garcia_Variability.simulean`. When you open it, the model takes the name of the file.
- **The results.** They are not in that file. *Results ▸ Export ▸ Report of this view* writes one web page with the charts and tables. *Export* also gives Excel and CSV.
- **The seed**, so that you get the same numbers. For one run, *Seed Mode* = *Fixed* and the *Seed*, in `SimClock`, the Simulation Clock. For an experiment, the *Random Seed* of its *Runs* tab.
- **What they took for granted**: the model card has a place for it. It is often the best part to mark.

**To open a model**, press **Open file…** in *My models*. It comes in as a copy of yours, apart from the others, even if two students used the same name or began from the same example. Their file does not change. More in [Send a model to someone](https://github.com/simulean/SimuLean/wiki/Send-a-Model).

## Marking

Each [practical](https://github.com/simulean/SimuLean/wiki/Practicals) has its marking guide. For a project you can use the same weights, out of 10:

| Part | Points |
|---|---|
| What they assumed, and which assumption matters most | 2 |
| The check of the model | 2.5 |
| The explanation of the results | 3.5 |
| The figures, with their intervals | 1.5 |
| A clear report | 0.5 |

With many students, mark two practicals and the project, and look at the rest in class. Mark from the reports, and open a model only when a figure or an explanation is in doubt.

## AI agents in class

An AI can build a SimuLean model from a description, quickly, and the model can look right and be wrong. So the exercise is not to get the model: **the exercise is to check it.**
[Connect an AI](https://github.com/simulean/SimuLean/wiki/Connect-an-AI) has the set-up, and [Build a model with an AI](https://github.com/simulean/SimuLean/wiki/Build-a-Model-with-an-AI) the method, with an example you can use as it is.

It fits after the third week of the course, or as the third session of the short one. Try the set-up on a computer of the room first: it needs programs and an account that the room may not have.

If students use an AI, the model is no longer proof that they understood. **Assess what they asked, what they checked and what they can explain.** Ask for:

1. **The description** they gave, filled in with the template, and the first version of it.
2. **The assumptions**: which came from the AI, which they accepted, which they changed, and why.
3. **The hand calculation**, made before the run, beside the result.
4. **The checks**: which ones, and what they found. A mistake found and explained is worth more than a model "without mistakes".
5. **The model** and the settings of the run, so that you can repeat it.
6. **The answer** to the question, with its interval and what would change their mind.

Some ways to do it in class:

- **Find the mistake.** Give them a model that runs and has one error in it: the time unit, a swapped rate, a queue of 5. They have to find it without the AI, and say how they knew.
- **Two models of one system.** Two groups describe the same system to the AI separately. Why do the results differ?
- **Five minutes of talk.** Change one number in front of them and ask what will happen before you run it.

Say from the start when an AI is allowed and that they must declare it. Check too that every student can have one, and what your university says about it.
