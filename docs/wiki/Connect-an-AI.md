In Spanish: [Conectar una IA](https://github.com/simulean/SimuLean/wiki/Conectar-una-IA)

Connected to SimuLean, an AI builds the model that you describe, runs it and tells you the result. You see the model grow in Unity.
This page is the set-up, once. Then go on with [Build a model with an AI](https://github.com/simulean/SimuLean/wiki/Build-a-Model-with-an-AI), which matters more.

**On this page:** [What you need](#what-you-need) · [Step A: Unity](#step-a-connect-unity-for-any-agent) · [Step B: Claude](#step-b-with-claude), or [ChatGPT](#step-b-with-chatgpt-codex) · [Step C: is it connected?](#step-c-is-it-connected) · [What to accept](#what-to-accept) · [If it does not work](#if-it-does-not-work) · [Other agents](#other-agents-and-connecting-by-hand)

## What you need

| | Why |
|---|---|
| SimuLean, [installed](https://github.com/simulean/SimuLean/wiki/Install) and **open in Unity** | The AI works in the Unity you have open. If it is closed, it can do nothing. |
| An **AI agent**: a program on your computer | A chat in a web page can only talk. An agent can also *use tools*: here, SimuLean's. Take **Claude Code** or **Codex**, the agent of ChatGPT. |
| An **account** with that company | You sign in to the agent with it. See its page for what it includes. |
| **Unity's command-line tool** | It is the cable between the agent and Unity. On a Mac it needs macOS 14 or later. |

**Your data.** What you write, and what the agent reads in the project, goes to that company: with data of a company or a hospital, ask first, or change the names and figures.

Some steps are commands for a **terminal**, a window where you write orders: *PowerShell* in the Start menu of Windows, *Terminal* on a Mac. Paste one line at a time and press Enter.
Change `C:\SimuLean` for your project's folder, the one with `Assets` in it. Keep the quotation marks.

## Step A. Connect Unity (for any agent)

1. Install Unity's tool. On Windows:

   ```
   winget install Unity.CLI
   ```

   On macOS or Linux: `curl -fsSL https://unity.com/install.sh | bash`. More in [Unity's instructions](https://docs.unity.com/en-us/unity-cli/use-unity-cli).
2. **Close the terminal and open a new one**, and check it: `unity --version` answers with a number.
3. With SimuLean open in Unity, type `unity status`. You should see a line with your project's folder and the word **ready**.

| What you see | What to do |
|---|---|
| `winget` is not recognised, or is blocked | Use the command for PowerShell in Unity's instructions, or ask your IT service. |
| `unity` is not recognised, or not found | Open a new terminal. If it goes on, restart the computer. |
| Your project is not in the list | Open it in Unity and wait until it has finished loading. |
| It is there, but not *ready* | Look at Unity: it is busy, or a window waits for an answer. |

Now take one of the two: Claude or ChatGPT.

## Step B, with Claude

SimuLean's folder brings the connection. You open the folder and accept it.

**In the desktop app** (the easier one):

1. Install [the Claude app](https://claude.com/download) and sign in. The part you need is the **Code** tab, not the chat.
   If the app was already open during Step A, quit it completely and open it again: on Windows, look for its icon beside the clock.
2. There, choose **Local** and your SimuLean folder, not one above or below.
3. Say yes if it asks whether you trust the folder, or about the server `unity-editor-mcp`.
4. Under the message box, choose the mode **Manual**. Go to [Step C](#step-c-is-it-connected).

**In the terminal** (Claude Code):

1. Install it. In PowerShell: `irm https://claude.ai/install.ps1 | iex`. On macOS or Linux: `curl -fsSL https://claude.ai/install.sh | bash`. Then open a new terminal.
2. Go to the folder and start it: `cd "C:\SimuLean"`, and then `claude`. The first time it opens the browser to sign in.
3. Say yes to the folder and to the server `unity-editor-mcp`. Then type `/mcp`: it should be *connected*.
4. Press Shift+Tab until the mode is **Manual**. Go to [Step C](#step-c-is-it-connected).

Anthropic's own guides: [desktop app](https://code.claude.com/docs/en/desktop-quickstart), [terminal](https://code.claude.com/docs/en/quickstart).

## Step B, with ChatGPT (Codex)

ChatGPT in the browser cannot reach your Unity. Codex can: it is in ChatGPT's desktop app, and in a version for the terminal. One set-up serves both.

1. Install the desktop app and sign in ([OpenAI's guide](https://learn.chatgpt.com/docs/quickstart)). For the terminal, see [Codex CLI](https://learn.chatgpt.com/docs/codex/cli).
2. In the terminal:

   ```
   unity mcp configure codex --project-path "C:\SimuLean"
   ```

   It also changes a setting of Codex, so that it may talk to Unity inside your computer.
3. Quit the app completely and open it again.
4. Choose **Codex**, not *ChatGPT*, and open your SimuLean folder. In the terminal version: `cd "C:\SimuLean"`, and then `codex`.
5. Type `/mcp`. A server called `unity` should be there.

## Step C. Is it connected?

Paste this:

> Use the SimuLean commands of the Unity server to make a new model called Hello, with a Source connected to a Sink. Do not write any code. If you cannot reach Unity, say so and stop.

**Look at Unity, not at the answer.** If the two objects appear in the scene, it is connected. An agent that is not connected can still talk about SimuLean very well.

### What to accept

Let the agent ask before it acts. In Claude that is the mode *Manual*. In *Auto* it does not ask, and a new conversation may start in it: look first.

- **Claude** names one command in each question. Say yes to those that begin with `simulean_`, but read it first when it says *delete*, *discard* or *remove*.
- **Codex and the others** may name a group, such as `global_6`. Look inside it for the command. Accept once, not *always*: the same groups have commands that delete files or close Unity.
- Say no to `eval` and `run_script`, which run any code. `recompile` is only for a rule in C#.

### If it does not work

| What happens | What to do |
|---|---|
| It says it has no Unity tools | Check that Unity is open and that you opened the right folder. Then quit the agent completely and open it again. If the Claude app still has none, [connect it by hand](#other-agents-and-connecting-by-hand). |
| It says there is no Unity, or no project | Type `unity status`. The folder it shows has to be the one of Step B. If it is another, do Step B again with the right one. |
| It worked, and has stopped answering | The same: look at Unity, and then ask again. |
| It starts writing C# or Python files | Tell it: *"Build it with the SimuLean commands, in the open Unity. Do not write code."* |

## Other agents, and connecting by hand

After Step A, type `unity mcp configure <name> --project-path "C:\SimuLean"`, open the agent again, and do Step C. `unity mcp configure --list` shows the names: `cursor`, `vscode` (from inside the SimuLean folder)…

For the Claude app, only if Step B did not work, the name is `claude`. If it still has no tools, look in *Settings ▸ Developer ▸ Edit Config*: without `unity` there, the command wrote to another file. Use the terminal version.

## Next

[Build a model with an AI](https://github.com/simulean/SimuLean/wiki/Build-a-Model-with-an-AI): how to describe your system, and how to check what it builds. To give an agent all of Unity's tools and the code, see [Developers](https://github.com/simulean/SimuLean/wiki/Developers#an-ai-with-a-free-hand).
