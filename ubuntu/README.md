# Taski for Ubuntu

The same small bird as on Windows: say or type what you want, and it is done. Speech and the AI model run on your PC.

Needs Ubuntu with its normal desktop, a 64-bit Intel or AMD PC, 8 GB of memory (16 is better) and 4 GB of free space. It is made and tested on Ubuntu 26.04 inside a Windows PC. Nobody has tried it yet on a PC that runs Ubuntu itself, nor on Ubuntu 24.04, where it should run too.

## Install

1. Download `tasklark_…_amd64.deb` from the [releases](https://github.com/montbaga/tasklark/releases) named "Tasklark for Ubuntu".
2. Open it and choose **Install**. Or in a terminal: `sudo apt install ./tasklark_*_amd64.deb`
3. Start **Tasklark** from the app grid.
4. Sign out of Ubuntu and in again, once. Until then GNOME does not load the part that shows the bird and works the mouse and keys.
5. On the Welcome page, download the model and the voice.

Then say "Hey Taski, open the calculator", or press Ctrl+Alt+Space and type it.

To remove it: `sudo apt remove tasklark`. Your settings and the models stay in `~/.local/share/tasklark`; delete that folder too if you want them gone.

## What is different from Windows

- **Other languages than English, Hindi and the 25 of the fast recognizer** need a graphics chip to be quick enough.
- **Text editor:** a new tab is Ctrl+T, and a note goes into Ubuntu's own Text Editor.
- **Chrome and apps made like it** (Slack, VS Code, Discord) tell what is on their pages only when they are started for it. Tasklark puts a starter for that into your own folder. Close such an app once, and start it again.
- **Other desktops** (KDE, Xfce) do not work. Taski talks to GNOME Shell.
- **Password windows** of Ubuntu are yours: Taski neither reads nor fills them.

## For developers

```
ubuntu/src/Brain     what Taski understands and decides, read from ../src/Tasklark.Core as it is
ubuntu/src/Body      hands and eyes on Ubuntu: windows, controls, keys, files, sound, switches
ubuntu/src/App       the app: start, bird, panel, settings, updates
ubuntu/shell         the part inside GNOME Shell (an extension)
ubuntu/window        the settings window (GTK 4)
ubuntu/packaging     what else is in the .deb
ubuntu/tests         the shared tests, and those for Ubuntu alone
ubuntu/tools         deb.sh makes the package, wall.sh checks the wall
```

Build with the .NET 10 SDK, on Ubuntu:

```
dotnet test ubuntu/tests
bash ubuntu/tools/deb.sh
```

### The wall

Windows and Ubuntu are two apps in one repository, and one must never break the other.

- Everything for Ubuntu is in `ubuntu/` and `.github/workflows/ubuntu.yml`.
- Ubuntu **reads** `src/Tasklark.Core`, `src/Tasklark/Host.cs`, `VoiceControl.cs`, `Updater.cs` and `tests/Tasklark.Tests`. It never changes them. Words that are different on Ubuntu are listed in the `words.txt` files and are put in while it is built.
- Windows reads nothing from `ubuntu/`.
- One pull request is for one of the two. `tools/wall.sh` is red otherwise.
- A red Ubuntu check never holds back a change of Windows.

### A release

1. Raise `<Version>` in `ubuntu/Directory.Build.props` and in the download links in `README.md` and `docs/index.html` (`wall.sh` is red when one is forgotten), and merge.
2. Tag it `ubuntu-v` and the version, such as `ubuntu-v0.1.0`.

The tag makes the package and its own release. It is never marked as "latest", because the Windows download and the updates of the Windows app ask for that one.
