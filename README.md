Alpaxis Forge is the content editor for Alpaxis: a Gani animation editor and a level editor in one interface, with world, particle and script tools, written in C# on Avalonia and running natively on Windows, Linux and macOS.

<div align="center">

[Build from source](#build-from-source) · [Tools](#tools)


</div>

## What it is

One program with its own title bar and toolkit, built in layers so that the editor can be embedded in other programs:

- **`Alpaxis.Forge.Core`:** everything that needs no screen: level and animation formats, particles and scripts.
- **`Alpaxis.Forge.UI`:** the immediate-mode toolkit and the editor, embeddable through `IForgeHost` and `IForgeStorage`.
- **`Alpaxis.Forge.Protocol`:** the connections to the list server and to a game server, for its staff: files, scripts, players and chat.
- **`Alpaxis.Forge.Remote`:** a game server's files as a storage of the editor, limited to the account's folder rights.
- **`Alpaxis.Forge.Mcp`:** the Model Context Protocol server, over HTTP and stdio.
- **`Alpaxis.Forge.Desktop`:** the Windows, Linux and macOS head, published as one self-contained file. `Alpaxis.Forge.Browser` is the browser head and does not start yet.

## Tools

| Tool | What it does |
| --- | --- |
| Explorer | Browse the working folder and, once signed in, a server's files, weapons, classes, NPCs and players; double-click to open one, drop files on a folder to upload them, drag them between folders, right-click to rename, copy, move or delete them or use the keys (arrows, Enter, F2, Delete, F5, Ctrl+C, Ctrl+X, Ctrl+V; typing searches), rest on a picture to see it, or choose Show Thumbnails on a folder to see all of its pictures; drag its tab to put it at the other side of the window |
| Live files | A level, map, animation, script or picture that another program changes is loaded again in its open tab, in place; a tab with unsaved changes asks first. With Auto Save on, files on your computer are saved 3 seconds after the last change; new files and those of a server are not |
| Servers | Stay connected to several servers at once, or to one with several accounts (right click it in the server list); each has a tab with its own files, scripts, players, chat and script help, your working folder has the tab My Files beside them, and files are copied between servers by dragging them over a tab |
| Server connection | Edit levels, animations, scripts, text files, options, flags and the folder config of a server in the same tabs as local ones, with staff and NPC server chat in the Output and a tab for each chat channel; saving asks first when someone else changed the file or script; files that scripts name but the server misses can be found and uploaded |
| Gani editor | Edit `.apa` and `.gani` animations, sprites, effects, sounds and Movie Mode scenes, and export GIF or video previews |
| Level editor | Build `.apx`, `.nw` and binary levels with layers, NPC scripts, tiles and objects, and try them in play mode |
| Tileset definitions | Draw on a tileset picture what each tile does, and save it as an `.apt`: own tile types with their speed, moving tiles, and things that break or can be lifted |
| Update packages | Make an `.apu`, the list of files a server gives its players: add files or folders, choose which ones players can open, give them a license, raise the version, and check for missing files and what clients refuse; older `.gupd` packages open in it too |
| Level generator | Paint a terrain map, then generate linked `.nw` levels and a `.gmap` |
| Format converter | Turn `.nw`, `.gani`, `.gmap` and `.gupd` files into the Alpaxis formats `.apx`, `.apa`, `.apm` and `.apu`, one file or a whole folder at a time, in a tab that goes on while you work; [FORMATS.md](FORMATS.md) describes them |
| Map Gen | Makes connected levels (`.apx`) and their map (`.apm`), with terrain when wanted |
| ParticleEmu | Preview GS2 particle effects with raw code, visual and node graph editors |
| Setshape2 / setimgpart editor | Build tile shapes and generate GS1 or GS2 output |
| Output | Click a web address, a found file or the line of a script error to open it; commands and players are suggested after `/`, `/find` answers in a tab of its own, and `/rchelp` lists the commands of the program itself |
| Script help | Completion, call help, error marks, go to definition (F12) and uses (Shift+F12) across the scripts of the connected server |
| Script editing | Find and replace (Ctrl+F, Ctrl+H, F3) with whole words and regular expressions, go to line (Ctrl+G), text size with Ctrl and the wheel (also in the chats), move, copy, delete, indent and comment lines, several carets (Ctrl+D, Ctrl+Shift+L, Alt+click), names of parameters in calls, folding, a minimap with the mistakes, the keys of VS Code, JetBrains, Sublime Text or Neovim (with its modes, registers, macros and `:` commands) or your own ones |
| Debug information | The menu of a server tab shows its connection, the session and the program as text to copy; it holds no password |
| Extensions | Programs in a folder of their own add buttons above or below the script editor and write to a tab of the output (Settings > Script; see [EXTENSIONS.md](EXTENSIONS.md)) |
| External editor | Open a script or text of a server in another program; what is saved there is saved on the server, and what is saved in the studio is written to its file |
| Backup, sync and git | Copy all files of a server once, or keep the scripts, files and settings of a server in a folder, down only or both ways, with a list of conflicts; its images, tilesets, animations and sounds are used like those of the working folder, also offline; the folder can be a git repository that commits, pulls and pushes |
| Code beautifier | Format GameScript code |
| Tray icon | While a server is connected, an icon beside the clock shows its players, blinks for unread messages and opens the latest one; its menu changes and ends connections |
| Global hotkey | A key combination shows and hides the window from any program (Settings > Server); not on Wayland or macOS |
| Compact window | A small window with only the server, its chat and open scripts; the button is in the output |
| Theme editor | Restyle the editor and the colors of scripts with custom CSS |
| GameScript reference | Look up GameScript functions and search your own script folders |
| MCP server | Let AI agents drive the desktop app to build content and view the results; it serves HTTP and stdio (`--mcp-stdio`). On the connected server agents read and, where allowed, write scripts, files, players and settings; each change is asked about first and the old version is kept |

A server is optional: without one the editor works on the working folder alone. Accounts, their encrypted passwords and list servers are shared with Remote Control; a password is saved only when "Remember password" is on.

Levels that name no tileset are drawn with the default one, `tiles1.png`, which the settings can change along with the one for terrain maps.

## Build from source

Requires the .NET SDK pinned in `global.json`.

```sh
dotnet build Alpaxis.Forge.slnx -c Release
dotnet publish src/Alpaxis.Forge.Desktop/Alpaxis.Forge.Desktop.csproj -c Release -r win-x64 -o bin/win-x64
```

Use `linux-x64`, `osx-x64` or `osx-arm64` as the runtime identifier for the other systems.

The browser build can carry a folder of tilesets and other files, which it resolves by name like a working directory:

```sh
dotnet publish src/Alpaxis.Forge.Browser -c Release -p:ForgeBundle=path/to/folder
```

## Releases and updates

Pushing a tag `v<version>` (or running the "Release Forge" workflow with a version) builds `AlpaxisForge.exe` for Windows and `AlpaxisForge` for Linux, each one file, and publishes them with `update.json`. The version must match `ForgeVersion` in `Directory.Build.props` and the newest entry of `changelog.json`. `update.json` lists each build's size, SHA-256 and an ECDSA P-256 signature made with the repository secret `FORGE_UPDATER_PRIVATE_KEY`; `packaging/update-manifest.py` writes it and checks it against the public key in `src/Alpaxis.Forge.Desktop/Updater.cs`. The editor's "Check for Updates" reads the latest release's `update.json`, downloads the build for its system, checks it and replaces itself.

## Use it inside Remote Control

`Alpaxis.Forge.Plugin` is the editor as a plugin library for Remote Control. Build it with `dotnet build src/Alpaxis.Forge.Plugin/Alpaxis.Forge.Plugin.csproj -c Release`, copy the contents of `bin/plugin` into a folder of its own under Remote Control's `extensions/` (for example `extensions/forge/`), turn on "Extensions" in the RC options and restart. A "Alpaxis Forge" item then appears in the Misc menu of the main window and opens the editor in its own window. `lib/RemoteControl.Plugins.dll` is the plugin contract the project builds against.

## Credits

Parts of the code are ported from work by [MorenoLand](https://github.com/MorenoLand), used under the MIT License.
