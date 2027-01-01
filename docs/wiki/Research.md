In Spanish: [Investigar](https://github.com/simulean/SimuLean/wiki/Investigar)

What you need to use SimuLean in a study that others can check. Do [your first hour](https://github.com/simulean/SimuLean/wiki/Your-First-Hour) first.

## Results that can be repeated

- **Fix the seed**: in the Simulation Clock, *Seed Mode* = *Fixed*. The same model, seed and settings give the same numbers. Each element has its own random numbers, tied to its name: adding an element does not change the others, but renaming one changes its own.
- **Say the version**, and keep it until the study ends: another version may give other numbers for the same seed ([Versions](https://github.com/simulean/SimuLean/wiki/Versions)).
- **Compare on the same random numbers.** Experiments do it for you: replication 1 of every scenario uses the same seed, and so on.
- **Report the interval, the warm-up and the length**, not only the mean. Result sets keep these settings with the numbers ([results and data](https://github.com/simulean/SimuLean/blob/main/docs/guide/results-and-data.md#reproducing-a-result)).
- **Publish the model** as [one file](https://github.com/simulean/SimuLean/wiki/Send-a-Model), with its scene, its data and its card, and **your results beside it**: the file does not take them. In the card, write what you took for granted.

To check the engine for yourself, start with the tutorial *Simulation against Theory*, and [its figures](https://github.com/simulean/SimuLean/blob/main/docs/guide/validation.md). The [test suites](https://github.com/simulean/SimuLean/blob/main/StandaloneTests/README.md) run without Unity.

## From Python

*Experiments* tab ▸ **Export for Python…** writes the model, the module that runs it and a script that already works. From there your program gives values to the parameters and reads the results, many at a time, with SciPy, Optuna or whatever you use.
Neither Unity nor any Python package is needed to run it. See [SimuLean from Python](https://github.com/simulean/SimuLean/blob/main/Tools/Python/README.md).

## Your own methods

| You want to | Use |
|---|---|
| Search with one of the seven included algorithms, or compare them on your problem | the [Optimizer](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Headless_And_Experiments.md#optimizer), with *Compare with…* |
| Try an optimisation algorithm of your own | [Python](https://github.com/simulean/SimuLean/blob/main/Tools/Python/README.md#optimising), or a C# class [added to the Optimizer](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Headless_And_Experiments.md#adding-things) |
| Decide, during the run, which vehicle or person does what | a [planner](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Planners.md), in Python or any other language. It is compared with the usual rules on the same model |
| Change one decision of an element | an [expression](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Expressions.md), and only if it is not enough a [choice rule](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Choice_Rules.md) in C# |
| Add a new kind of element | C#, in the engine and in Unity. Start with [CONTRIBUTING](https://github.com/simulean/SimuLean/blob/main/CONTRIBUTING.md) and [the architecture](https://github.com/simulean/SimuLean/blob/main/docs/architecture.md) |
| Run models from C#, without Unity | [the engine by itself](https://github.com/simulean/SimuLean#from-c-without-unity) |
| Study how AI agents build models | [Build a model with an AI](https://github.com/simulean/SimuLean/wiki/Build-a-Model-with-an-AI), and [the agent interface](https://github.com/simulean/SimuLean/blob/main/AGENTS.md) |

Compare your method with a simple rule, not only with doing nothing. A good simple rule is often hard to beat.

## How to cite

- **The software**: the DOI [10.5281/zenodo.24460337](https://doi.org/10.5281/zenodo.24460337) stands for all versions. On Zenodo, take the DOI of the version you used. GitHub's *Cite this repository* gives the reference, from [CITATION.cff](https://github.com/simulean/SimuLean/blob/main/CITATION.cff).
- **The paper**: J. Pernas-Álvarez and D. Crespo-Pereira, *Agentic discrete-event simulation for manufacturing system design: an open 3D simulator, a benchmark and an industrial case*, [arXiv:2611.10602](https://doi.org/10.48550/arXiv.2611.10602) (2026).

SimuLean is under the [GNU GPL v3](https://github.com/simulean/SimuLean/blob/main/LICENSE). If you distribute a changed version, it has to be under the same licence.
