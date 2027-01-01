In Spanish: [Desarrolladores](https://github.com/simulean/SimuLean/wiki/Desarrolladores)

SimuLean is open: you may read how it works, drive it from a program of yours, change it, and make a version of your own. This page says where each of those begins.

**On this page:** [An AI with SimuLean's commands](#an-ai-with-simuleans-commands) · [An AI with a free hand](#an-ai-with-a-free-hand) · [The commands without an AI](#the-commands-without-an-ai) · [Your own program](#your-own-program) · [A new element or pack](#a-new-element-or-pack) · [A version of your own](#a-version-of-your-own) · [Contributing](#contributing)

## An AI with SimuLean's commands

This is what [Connect an AI](https://github.com/simulean/SimuLean/wiki/Connect-an-AI) sets up, and it is enough to build models, run them, study them and present them.
The agent talks to Unity through **MCP**, a common way for agents to use other programs, and gets commands that speak of the model: *add an element*, *connect*, *validate*, *run*, *compare*. Their names begin with `simulean_`.

It is the exact way to work. Each command checks what it is given and says what is wrong; and a change in the model can be undone. What works with files cannot: deleting a model, a layout or a set of results, importing and exporting.

- What the agent should read first: [AGENTS.md](https://github.com/simulean/SimuLean/blob/main/AGENTS.md), and [its workflow](https://github.com/simulean/SimuLean/blob/main/docs/agents/workflow.md).
- Every command with its arguments: [the reference](https://github.com/simulean/SimuLean/blob/main/docs/agents/commands.md).

## An AI with a free hand

If you want to change SimuLean itself (a new element, another behaviour of the engine, a tool that you miss), you can open everything to the agent: Unity's own tools and the code. The licence allows it, and it is a good way to learn how a simulator is made.

**Prepare a place where it can break things.**

1. Get SimuLean with git, not from the zip: `git clone https://github.com/simulean/SimuLean.git`. With git you see each change, and you can go back.
2. Make a branch for your work: `git switch -c my-version`.
3. Turn the tests on, once. They then run before each commit: `git config core.hooksPath .githooks`. What they need is in [CONTRIBUTING](https://github.com/simulean/SimuLean/blob/main/CONTRIBUTING.md#set-up).
4. Keep your models in another copy of SimuLean.

**Give it all of Unity's tools.**

- *Claude Code.* In a terminal, in the folder of the project, with your own path:

  ```
  claude mcp add --scope local --transport stdio unity-editor-mcp unity mcp -- --tool-groups --project-path "C:\SimuLean"
  ```

  It is only for you and for that folder, and it takes the place of the short list that the project brings. Claude notes that there are two entries with that name: it is right. To go back: `claude mcp remove unity-editor-mcp -s local`.
- *Codex and the others.* `unity mcp configure`, the command of [Connect an AI](https://github.com/simulean/SimuLean/wiki/Connect-an-AI), gives them everything already.

**Tell it what it is there for.** By default it reads the instructions for building models. Begin with:

> We are going to change SimuLean itself, not to build a model. Read CLAUDE.md and the parts of docs/architecture.md that you will touch. Tell me your plan before you edit, and write a test for what you add.

**What to watch.**

- Now it also has tools that run any code, delete files of the project and close Unity. Let it ask before it acts, and read what it asks. If you let it go on by itself, commit your work first.
- Read the change before you keep it: `git diff`. Tests that pass say that the old things still work, not that the new one is right.
- With Claude Code, the tests can also run after each edit. The few lines to turn that on are in [CONTRIBUTING](https://github.com/simulean/SimuLean/blob/main/CONTRIBUTING.md#tests).
- A model that you give to somebody else opens well only if they have your version too.

## The commands without an AI

The same commands can be typed in a terminal, or called from a script. You need [Unity's command-line tool](https://github.com/simulean/SimuLean/wiki/Connect-an-AI#step-a-connect-unity-for-any-agent) and SimuLean open in Unity. In the folder of the project:

```
unity command --query simulean
unity command simulean_types
```

The first lists the commands, and the second runs one. Write an argument with `=`, as in `unity command simulean_run_status --wait=50`: with a space, Unity's tool may take it for itself. Any program that speaks MCP can use them too.

## Your own program

| You want to | Use |
|---|---|
| Give values to a model and read its results, from Python | *Experiments* tab ▸ **Export for Python…**, and [SimuLean from Python](https://github.com/simulean/SimuLean/blob/main/Tools/Python/README.md) |
| Decide, during the run, which vehicle or person does what | a [planner](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Planners.md), in Python or any other language |
| Use the engine in C#, without Unity | [the engine by itself](https://github.com/simulean/SimuLean#from-c-without-unity) |
| Run many models with no window open | [the runner](https://github.com/simulean/SimuLean/blob/main/Tools/Runner/README.md) |

For a study, see also [Research](https://github.com/simulean/SimuLean/wiki/Research#your-own-methods).

## A new element or pack

Look first for a way without code. Many needs are met by an [expression](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Expressions.md), a [reaction](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Signals_And_Reactions.md) or a [choice rule](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Choice_Rules.md), which is one decision in C# and does not change SimuLean.

- **An element** has two halves: one in the engine (`Assets/SimuLean.Net`), which knows nothing of Unity, and one in Unity (`Assets/SimuLean.Unity`), which draws it and lets you set it. [The architecture](https://github.com/simulean/SimuLean/blob/main/docs/architecture.md) explains both, and which tests a new one has to pass.
- **A pack** is a folder in `Assets/SimuLean.Packs` with the 3D models, the ready-made objects and the examples of one sector. Take an existing one as a pattern.

## A version of your own

You may change SimuLean and use it as you like, for yourself or within your company, and you have to show it to nobody.
If you give your version to others, or a program that contains SimuLean, the [GNU GPL v3](https://github.com/simulean/SimuLean/blob/main/LICENSE) says how: under the same licence, with the source code. Say what you changed and keep the names of the authors. And please [cite us](https://github.com/simulean/SimuLean/wiki/Research#how-to-cite).

The easiest way to keep up with new versions is a *fork* on GitHub, with your changes in a branch.

## Contributing

If your change would be useful to others, we would like to have it. Tell us in the [forum](https://github.com/simulean/SimuLean/discussions) before you begin something large, and then read [CONTRIBUTING](https://github.com/simulean/SimuLean/blob/main/CONTRIBUTING.md): the tests, the rules of the code, and how to send it.
You need the repository cloned with git: the zip of a release cannot send changes back.
