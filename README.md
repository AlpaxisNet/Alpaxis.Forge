This is a Gani animation editor and a level editor in one interface, with world, particle and script tools, written in C# on Avalonia and running natively on Windows, Linux and macOS.

<div align="center">

[Build from source](#build-from-source) ·
[Tools](#tools) ·
[State and known gaps](docs/handoff.md) ·
[Platforms](docs/platforms.md) ·
[Porting guide](docs/porting-guide.md)

<img src="docs/screenshots/level-editor.png" width="32%" alt="Level editor with a level and tileset open">
<img src="docs/screenshots/gani-editor.png" width="32%" alt="Gani editor with an animation, its sprites and timeline">
<img src="docs/screenshots/particle-emulator.png" width="32%" alt="Particle emulator with raw GS2 code and the live preview">

</div>

## What it is

A C# port of [GScript.Suite](https://github.com/MorenoLand/GScript.Suite), loosely based on Stefan/39sters level editor work. It is one program with its own title bar and toolkit, built in layers so that the editor can be embedded in other programs:

- **`Alpaxis.Forge.Core`:** everything that needs no screen: level and animation formats, particles and scripts.
- **`Alpaxis.Forge.UI`:** the immediate-mode toolkit and the editor, embeddable through `IForgeHost` and `IForgeStorage`.
- **`Alpaxis.Forge.Mcp`:** the Model Context Protocol server, over HTTP and stdio.
- **`Alpaxis.Forge.Desktop`:** the Windows, Linux and macOS head, published as one self-contained file. `Alpaxis.Forge.Browser` is the browser head and does not start yet.

## Tools

| Tool | What it does |
| --- | --- |
| Gani editor | Edit `.gani` animations, sprites, effects, sounds and Movie Mode scenes, and export GIF or video previews |
| Level editor | Build `.nw`, `.graal` and `.zelda` levels with layers, NPC scripts, tiles and objects, and try them in play mode |
| Level generator | Paint a terrain map, then generate linked `.nw` levels and a `.gmap` |
| GMAP generator | Assemble and save connected world maps |
| ParticleEmu | Preview GS2 particle effects with raw code, visual and node graph editors |
| Setshape2 / setimgpart editor | Build tile shapes and generate GS1 or GS2 output |
| Code beautifier | Format GraalScript code |
| Theme editor | Restyle the editor with custom CSS |
| GScript reference | Look up GraalScript functions and search your own script folders |
| MCP server | Let AI agents drive the desktop app to build content and view the results; it serves HTTP and stdio (`--mcp-stdio`) |

## Build from source

Requires the .NET SDK pinned in `global.json`.

```sh
dotnet build Alpaxis.Forge.slnx -c Release
dotnet publish src/Alpaxis.Forge.Desktop/Alpaxis.Forge.Desktop.csproj -c Release -r win-x64 -o bin/win-x64
```

Use `linux-x64`, `osx-x64` or `osx-arm64` as the runtime identifier for the other systems.

## Use it inside Remote Control

`Alpaxis.Forge.Plugin` is the editor as a plugin library for Remote Control. Build it with `dotnet build src/Alpaxis.Forge.Plugin/Alpaxis.Forge.Plugin.csproj -c Release`, copy the contents of `bin/plugin` into a folder of its own under Remote Control's `extensions/` (for example `extensions/forge/`), turn on "Extensions" in the RC options and restart. A "Alpaxis Forge" item then appears in the Misc menu of the main window and opens the editor in its own window. `lib/RemoteControl.Plugins.dll` is the plugin contract the project builds against.

## "Legal Stoof"

This is a fan project, not affiliated with [GraalOnline](https://www.graalonline.com) or [ToonsLab](https://www.toonslab.com). Some default images, sprites, and the favicon included here come with the official Graal client. All Graal-related assets belong to their respective owners. This project makes no money and is for educational/fan purposes only.

If you're a copyright holder and want something removed, contact [denveous@moreno.land](mailto:denveous@moreno.land) and I'll take it down.
