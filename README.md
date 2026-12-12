This is a Gani animation editor and a level editor in one interface, with world, particle and script tools, written in C# on Avalonia. It is a port of [GScript.Suite](https://github.com/MorenoLand/GScript.Suite) and runs natively on Windows, Linux and macOS. Loosely based on Stefan/39sters level editor work.

<p>
  <img src="docs/screenshots/level-editor.png" alt="Level editor with a level and tileset open" width="32%">
  <img src="docs/screenshots/gani-editor.png" alt="Gani editor with an animation, its sprites and timeline" width="32%">
  <img src="docs/screenshots/particle-emulator.png" alt="Particle emulator with raw GS2 code and the live preview" width="32%">
</p>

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

Use `linux-x64`, `osx-x64` or `osx-arm64` as the runtime identifier for the other systems. The publish step produces one self-contained executable.

The projects are `Alpaxis.Forge.Core` (formats, particles and scripts, no screen needed), `Alpaxis.Forge.UI` (the toolkit and the editor, embeddable through `IForgeHost` and `IForgeStorage`), `Alpaxis.Forge.Mcp`, and the heads `Alpaxis.Forge.Desktop` and `Alpaxis.Forge.Browser`. The browser head does not start yet, see [docs/handoff.md](docs/handoff.md) for the state and known gaps.

## "Legal Stoof"

This is a fan project, not affiliated with [GraalOnline](https://www.graalonline.com) or [ToonsLab](https://www.toonslab.com). Some default images, sprites, and the favicon included here come with the official Graal client. All Graal-related assets belong to their respective owners. This project makes no money and is for educational/fan purposes only.

If you're a copyright holder and want something removed, contact [denveous@moreno.land](mailto:denveous@moreno.land) and I'll take it down.
