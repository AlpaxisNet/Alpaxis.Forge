# Alpaxis Forge

Cross-platform editor for levels, animations, particle effects, scripts and maps, written in C#.

- `src/Alpaxis.Forge.Core`: everything that needs no screen (level and animation formats, particles, scripts).
- `src/Alpaxis.Forge.UI`: the immediate-mode toolkit and the editor (`ForgeEditor`), embeddable in other programs through `IForgeHost` and `IForgeStorage`.
- `src/Alpaxis.Forge.Mcp`: the Model Context Protocol server (HTTP and stdio).
- `src/Alpaxis.Forge.Desktop`: Windows, Linux and macOS head. `src/Alpaxis.Forge.Browser`: browser head.

Build: `dotnet build Alpaxis.Forge.slnx -c Release`. One-file release: `dotnet publish src/Alpaxis.Forge.Desktop/Alpaxis.Forge.Desktop.csproj -c Release -r linux-x64 -o publish/linux-x64`.

State and known gaps: [docs/handoff.md](docs/handoff.md).
