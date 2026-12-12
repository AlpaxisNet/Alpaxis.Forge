# Handoff

State of the port of the editor, and what to do next. Update before stopping.

## Where things are
- `src/Alpaxis.Forge.Core`: everything that needs no screen. `Levels` (level model, NW and legacy codecs, sign text, GMAP terrain), `Gani` (animation model, rendering to pictures, effects, GIF export), `Editing` (the level document, tile objects, character and NPC art, terrain tile drawing, collision), `Particles` (script parser, expressions, simulation, presets), `Scripts` (highlight, format, search), `Theme`, `Imaging`, `Assets`, `Storage`, `Text`, `Geometry`.
- `src/Alpaxis.Forge.Assets`: the original's data files embedded (`data/`), read through `EmbeddedAssets`.
- `src/Alpaxis.Forge.UI`: the immediate-mode toolkit (`Toolkit/`): painter over Avalonia, pointer routing, buttons, sliders, tabs, menus, scrollbars, text drawing; `ForgeSurface` runs a screen each frame. Bundled pixel fonts under `Assets/Fonts`.
- `src/Alpaxis.Forge.Desktop`: Windows, Linux, macOS head.

## Checked by running
Level codecs against the 14 bundled levels; a level and animations rendered to pictures; GIF export validated with an independent LZW decoder; particle presets simulated; the toolkit rendered headless to a picture (buttons, tabs, menu, slider, the four fonts, a level).
Not checked: nothing runs on a real window yet; pointer input through the router is untested; macOS, Android and the browser were not built.

## Known differences from the original
- Text is drawn by Avalonia's text engine, not Gio's glyph paths: sizes and line heights can differ by a pixel.
- The Arial/Helvetica/sans-serif aliases use the system font (the original used Go fonts, which are not bundled).
- Quirk kept on purpose: the legacy binary level writer puts an extra zero byte after the header, so a level written in that format is not read back identically by the reader (the original does the same).
- GIF files are valid and show the same pictures, but the compressed bytes differ from the original's encoder.
- Particle simulation uses the platform random generator; runs are not repeatable (the original's are not either).
- Math functions (power, logarithm) come from the platform, which may differ in the last digit from the original's; terrain heights are rounded, so files only differ if a value sits on a rounding edge.
- Pictures decode with PNG, JPEG, GIF, BMP; WebP is not supported.

## Scratch harness
Pictures are checked with a throwaway console project that references `Alpaxis.Forge.UI` and `Alpaxis.Forge.Assets` plus `Avalonia.Headless` and `Avalonia.Skia` (12.2.1): `AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseForgeFonts().SetupWithoutStarting()`, show a `Window` with a `ForgeSurface`, send input with `window.MouseDown/KeyTextInput/KeyPress`, then `window.CaptureRenderedFrame().Save("x.png")`. Keep it outside the repository.

## Order of work
1. (done: text field, code editor, keyboard.) Remaining toolkit needs come up while porting the app files: the sign text editor, clipboard of tiles, drag and drop.
2. App shell: title bar, tabs, settings, dialogs, session, updater, file pickers.
3. Gani editor UI. 4. Level editor UI. 5. Level and map generators. 6. Particle emulator UI. 7. Script reference, lint, assist, setshape. 8. MCP server. 9. Audio and video export. 10. Android and browser heads. 11. Remote-control embedding check.

## Rules
Builds run in `client/scripts/capped.sh` of the suite. Style: `.editorconfig` and `Directory.Build.props` as in the suite; doc comments on everything public.
