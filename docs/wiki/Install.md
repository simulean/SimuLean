In Spanish: [Instalar](https://github.com/simulean/SimuLean/wiki/Instalar)

SimuLean is a Unity project. You install Unity, download SimuLean, and open it with Unity. There is nothing to program.

## Before you start

- **The computer.** Windows 10 (version 21H1 or later) or Windows 11, which is what we use; macOS 13 or later; or Ubuntu 22.04 or 24.04. At least 8 GB of memory, and more for large models ([Unity's list](https://docs.unity.com/en-us/engine/6000.6/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements)).
- **The disk.** The Unity editor takes about 8 GB on Windows. Keep about 20 GB free for the editor, the project and what Unity prepares from it.
- **The connection.** You need it to download, and the first time you open the project: Unity fetches some of its own packages.

## Step by step

1. **Download SimuLean.** On the [latest release](https://github.com/simulean/SimuLean/releases/latest), under *Assets*, take *Source code (zip)*. You do not need the other files.
   Unzip it in a folder with a short path that no program synchronises, such as `C:\SimuLean`.
2. **Install the [Unity Hub](https://unity.com/download)**, the program that installs and opens Unity.
3. **Sign in and take a licence.** The Hub asks for a Unity account and then for a licence. Unity has free plans to learn and to teach: see [which one is yours](https://unity.com/products).
4. **Install the editor, version 6000.6.4f1.** It has to be this one: if the Hub offers another, skip it. If it does not list this one, get it from Unity's [download archive](https://unity.com/releases/editor/archive).
   You need none of the extra modules it offers (Android, web…).
5. **Open the project.** In the Hub, *Add project from disk*, choose the folder you unzipped, and open it.
   The first time takes several minutes, because Unity prepares every 3D model. Later it opens much faster.
6. **Open the SimuLean window**: menu *SimuLean ▸ Open SimuLean* (Ctrl+Shift+L).

![The SimuLean window as it opens: its tabs, the offer of a first tutorial and the first ones of the list](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-window.png)

## Is it right?

Yes, if these three are true:

- Unity's menu bar has a **SimuLean** menu.
- The SimuLean window has the tabs *Models*, *Build*, *Data*, *Experiments*, *Results* and *Settings*.
- *SimuLean ▸ Tutorials ▸ First Model* opens a card in the scene. You can now go on with [your first hour](https://github.com/simulean/SimuLean/wiki/Your-First-Hour).

## Content packs

SimuLean comes with all its elements and the tutorials (only *Roads from a Map* needs a pack, *Roads*). The 3D models and examples of each sector are **content packs**, downloaded only if you want them:
Airport, Automotive, Continuous, Education (practicals for a course), Healthcare, Ports, Roads, Shipbuilding and Showcases. The largest take about 100 MB. The 3D models, like the examples, are by Javier Pernas-Álvarez and Diego Crespo-Pereira.

- The easy way: in *Models ▸ Examples*, press **Install…** on the example you want. It says what it needs and how much it takes, and asks first.
- One pack at a time: *Build ▸ Library ▸ Pack content*, and **Install** beside it. For the *Showcases* it is **Choose…**: tick the ones you want.

## If something goes wrong

| What you see | What to do |
|---|---|
| The Hub says the project needs an editor that is missing, or offers to open it with another version | Install 6000.6.4f1, as above. Do not open the project with another version: Unity would convert it. |
| The Hub will not open the project, or says there is no valid licence | In the Hub's preferences, look at *Licenses* and add one. |
| Hub: the folder is not a Unity project | You chose the folder above or below. The right one has the folders `Assets`, `Packages` and `ProjectSettings` in it. |
| Unity seems stuck on a progress bar the first time | It is importing. Leave it. If nothing moves for half an hour, close it and open it again: it goes on from what it had. |
| Unity asks to enter *Safe Mode*, or there is no SimuLean menu | Some code did not compile. Check the version of the editor and that the zip was unzipped whole. Then open *Window ▸ General ▸ Console*, and send the first red message ([to the forum](https://github.com/simulean/SimuLean/wiki/Help-and-Community)). |
| Errors about packages that cannot be fetched | Unity cannot reach its server. Check the connection, or ask your IT service about the proxy. |
| Errors about paths that are too long, when unzipping or importing | Move the project to a shorter path, such as `C:\SimuLean`. |
| An example opens with parts missing | Its pack is not installed. Install it, as above. |
| A pack does not download | Download its file (`SimuLean-<Pack>-<version>.unitypackage`) from the same release as your SimuLean, and use *Pack content ▸ Install from file…* |
| The first experiment takes longer than the next ones | Only that time, SimuLean downloads the small program that runs experiments outside Unity (about 40 MB). On a Mac with an Intel processor they run inside Unity. |

It opens, but a model does not do what you expect? [What to look at](https://github.com/simulean/SimuLean/blob/main/docs/guide/troubleshooting.md).

## Next

1. [Your first hour](https://github.com/simulean/SimuLean/wiki/Your-First-Hour): a small model, a large one, and a question answered. If a word is new, look in [The words](https://github.com/simulean/SimuLean/wiki/The-Words).
2. [Ten things that confuse people](https://github.com/simulean/SimuLean/wiki/Ten-Things-That-Confuse-People), before you trust a result.
3. When you need it: [change how it looks](https://github.com/simulean/SimuLean/wiki/Change-How-It-Looks), with other 3D models or your floor plan, and [send a model to someone](https://github.com/simulean/SimuLean/wiki/Send-a-Model).

If you have an earlier SimuLean, see [Versions](https://github.com/simulean/SimuLean/wiki/Versions) to bring your models.
To prepare a computer room, see [The computer room](https://github.com/simulean/SimuLean/wiki/Computer-Room).
To connect Claude, ChatGPT or another AI, see [Connect an AI](https://github.com/simulean/SimuLean/wiki/Connect-an-AI): on a Mac it needs macOS 14. For Python or C#, see [Developers](https://github.com/simulean/SimuLean/wiki/Developers).
