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

## App layer (`Alpaxis.Forge.UI/App`, class `ForgeEditor`)
Ported: shell and documents (`App.cs`, `Doc`), title bar, utility buttons, document tabs (`App.Chrome.cs`), main toolbar (`App.Toolbar.cs`), level shortcuts (`App.LevelKeys.cs`), level screen layout, level toolbar, saved objects library (`App.LevelScreen.cs`), dropdowns (`App.Dropdown.cs`), tileset bookkeeping, right panel tabs, tileset panel (`App.Tilesets.cs`, `App.RightPanel.cs`), palette (`App.Palette.cs`). Seen rendering headless: title bar, toolbars, tabs, library, tileset panel.
Pending members: every Go function not yet ported is declared as a `partial void` in `App.Pending.cs` so that the rest compiles; porting one means deleting its line there and writing the real method (same name, same signature, not partial). `McpButtons()` returns an empty list until the MCP server exists. Also ported: object helpers and placement (`App.Objects.cs`), selection, clipboard, floating tiles (`App.Selection.cs`), the level canvas with controls and status bar (`App.Canvas.cs`), built-in objects and layers panels (`App.Panels.cs`), the settings state with defaults (`App.SettingsState.cs`); in `Drawing/`: `LevelRenderer`, `GaniDrawer`, `RenderOptions`. Seen rendering headless: a real level in the canvas with all panels. Next in levelui.go: saving (`saveActive` and friends, line ~2511), tile objects panel (tileobjects.go), NPC export; then dialogs.go, then the Gani editor.
Dialogs, settings and session ported (branch `port/dialogs`): about with changelog, settings (general, canvas, keybinds), new file, open default, confirm, popup menus, colour picker, custom CSS dialog, tileset order and tile definitions, map generator dialog (values only; `ChooseGmapTemplate` and `GenerateGmap` are `partial void` hooks for the generator), link, sign, chest and baddy dialog, NPC and animation script dialog (no lint, no assist yet: `LintScript` is a `partial void` hook), link helper, player settings, updater dialog; `settings.json` and `session.json` through `Host.ReadStore/WriteStore` (`App.Settings.cs`, `App.Session.cs`; the first frame loads them from `DrawOverlays`, in `App.Dialogs.cs`). Not ported: the Go open and save-as dialogs (replaced by host pickers), the gani sprite import and image picker dialogs (they need the animation editor's view state) and the unreachable `exportAnim` menu case. Seen rendering headless: every dialog above.
Host interface (`IForgeHost`): window actions, `ReadStore/WriteStore` (settings-like values), `PickFileAsync`; the desktop head implements it.

Also ported on `main`: play mode, level saving and file flows, tile objects, terrain editing, the animation editor (`App.Gani*.cs`, `GaniExporter.cs`; keys through `HandleGaniKey`, reload through `ResetGani`), screenshot export (`App.Screenshot.cs`, drawn offscreen by `Toolkit/Offscreen.cs`), window-edge resizing (`App.Resize.cs`, host `CanResize`/`ResizeWindow`), the tab drag preview (`App.TabPreview.cs`), the debug overlay (`App.Perf.cs`, Ctrl+Shift+[). Sounds: bundled WAV files play through `PlaySoundNamed`; the desktop head hands the bytes to the system player (`paplay`, `aplay`, `ffplay`, `afplay` or PowerShell). Video export runs `ffmpeg` through `EncodeVideoAsync`.
Also on `main`: the generators, setshape and beautify (`App.Tools*.cs`, `App.LevelGen*.cs`, `App.GmapGen.cs`, `App.Setshape.cs`, `App.Beautify.cs`), the script editor and reference (`App.Script*.cs`, Core `Scripts/ScriptLinter`, `ScriptReference`), the particle emulator (`App.Particle*.cs`, `Drawing/ParticleRenderer*.cs`), and the MCP server: `src/Alpaxis.Forge.Mcp` (protocol, server, registry, upstream bridge, remote control; no UI references) plus the editor side (`App.Mcp*.cs`: button, dialog, document ids, and every tool, 121 in all, registered through `McpToolSets()`). `--mcp-stdio` is handled by the desktop head. Checked live: the desktop binary on a virtual display answered `tools/list` and `tools/call` over HTTP.
Every Go function now has a C# counterpart; `App.Shared.cs` holds the few members that are not tied to one feature. No worktrees or side branches are left.
Not done / known gaps: the browser head does not start without the `wasm-tools` workload (below); no Android head (no toolchain here); WebP pictures are not decoded; JPEG output of oversized MCP pictures is replaced by a scaled PNG; browser versions of the WebM and fetch paths are only described (hosts implement `EncodeVideoAsync` and `FetchAsync`); the game-folder file names and the original's session files are not read (settings and session are written as `settings.json`, `session.json` in the host's folder); keyboard rebinding, the confirm dialog and several mouse paths of the dialogs were only rendered, not clicked through.

Release builds (the build output of the desktop head is `bin/Release/net11.0/linux-x64/`): `dotnet publish src/Alpaxis.Forge.Desktop/Alpaxis.Forge.Desktop.csproj -c Release -r <rid> -o publish/<rid>` gives one self-contained file (`AlpaxisForge`), no symbol or documentation files. A browser head exists (`src/Alpaxis.Forge.Browser`: host, page and script in `wwwroot/`, publishes to a folder you can serve statically). It does not start on this machine: Skia needs its native part linked, which needs the `wasm-tools` workload (`dotnet workload install wasm-tools`, a system change, so not done); with it installed, publish with `-p:WasmBuildNative=true` and try it in a browser; the Android head is not started (no workload on this machine).

## Scratch harness
Pictures are checked with a throwaway console project that references `Alpaxis.Forge.UI` and `Alpaxis.Forge.Assets` plus `Avalonia.Headless` and `Avalonia.Skia` (12.2.1): `AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseForgeFonts().SetupWithoutStarting()`, show a `Window` with a `ForgeSurface`, send input with `window.MouseDown/KeyTextInput/KeyPress`, then `window.CaptureRenderedFrame().Save("x.png")`. Keep it outside the repository.

## Order of work
1. (done: text field, code editor, keyboard.) Remaining toolkit needs come up while porting the app files: the sign text editor, clipboard of tiles, drag and drop.
2. App shell: title bar, tabs, settings, dialogs, session, updater, file pickers.
3. Gani editor UI. 4. Level editor UI. 5. Level and map generators. 6. Particle emulator UI. 7. Script reference, lint, assist, setshape. 8. MCP server. 9. Audio and video export. 10. Android and browser heads. 11. Remote-control embedding check.

## Rules
Builds run in `client/scripts/capped.sh` of the suite. Style: `.editorconfig` and `Directory.Build.props` as in the suite; doc comments on everything public.
