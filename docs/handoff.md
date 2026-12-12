# Handoff

State of the port of the editor, and what to do next. Update before stopping.

## Done
- Solution, shared build settings (`Directory.Build.props`, same as the client: C# 14, nullable, warnings are errors, doc comments required), `.editorconfig`.
- `Alpaxis.Forge.Core`: storage interface and folder storage; theme (`Rgba`, `Palette`, `Metrics`, `Themes`, `ColorScheme`, `ColorRemap`, `Css`).
- `Alpaxis.Forge.UI`: `ForgeView` (empty surface), `ForgeApp`. `Alpaxis.Forge.Desktop`: window.

## Order of work
1. Level formats: nw, gmap, gmap editing. 2. Animation core (gani, effects, export). 3. Level model (tile types, objects, terrain, render, tile objects).
4. Particle parse and model. 5. Script tools (highlight, format, search, css). 6. UI toolkit (draw, input, text, widgets, tooltips). 7. Editors and tools.
8. Android and browser heads. 9. Remote-control embedding check.

## Rules
Builds run in `client/scripts/capped.sh` of the suite. Nothing has been run on screen yet; nothing is tested beyond compiling.
