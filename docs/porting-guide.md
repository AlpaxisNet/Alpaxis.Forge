# Porting guide

How the Go sources in the original program map to this code, so that the next file is ported the same way.

## Layout
| Original | Here |
|---|---|
| `levelfmt`, `level` (logic), `gani`, `particle`, `script`, `theme`, `assets` | `Alpaxis.Forge.Core` (done) |
| `ui` | `Alpaxis.Forge.UI/Toolkit` (done except what the app files still need) |
| `app/*.go` | `Alpaxis.Forge.UI/App`: one partial class `ForgeApp`, one file per Go file, named `App.<Go name>.cs` |
| `mcp/*.go`, `app/mcp*.go` | a project `Alpaxis.Forge.Mcp` (not started) |
| `audio`, `app/*webm*`, ffmpeg export | the desktop head (not started) |

## Mapping rules
- Go `a.field` is `_field`; Go method `a.fooBar` is `FooBar` (private unless another assembly needs it). Types: `image.Rectangle` is `RectI`, `image.Point` is `PointI`, `color.NRGBA` is `Rgba`, `ui.Context` is `UiContext`, `[]T` is `List<T>`, `map[K]V` is `Dictionary<K, V>`, `*T` that may be nil is `T?`.
- Value semantics matter: Go structs are copied on assignment. `LevelObject`, `Piece`, `Sound`, `Frame`, `ParticleTemplate`, `GMapCell` are classes here and have `Clone()`; copy where the Go code copies.
- `unit.Dp(x)` converted with `c.Gtx.Metric.Dp` is `c.Dp(x)`; `c.Gtx.Metric.Sp` is `c.Sp`.
- Pointer areas: `info, register := area.Update(gtx, r, cursor); ...; register()` is `var info = area.Update(c.Frame, r, cursor);` (registration is done by `Update`; there is no `register`).
- `defer clip.Rect(r).Push(ops).Pop()` around drawing is `c.WithClip(r, () => ...)`; `op.Offset` is `c.WithOffset`.
- Key events: `c.Frame.Keys.TakeKeys(tag)` for the part that has the focus (`c.Frame.Focus(tag)`); names in `KeyNames`.
- Anything that reads or writes files goes through `IForgeStorage` (async). Dialogs that pick files use the host interface (to be written in `App.Host.cs`).
- Randomness, time and the clock come from the frame (`c.Frame.Now`).

## Rules kept from the suite
Tabs, `_camelCase` private fields, doc comments on every member, file-scoped namespaces, no `TODO`, no stubs in the final state, build with 0 warnings (`client/scripts/capped.sh dotnet build ...` of the suite), commit after each compiling step. Commits and code never name the original program.

## How to check a port
Render with `Avalonia.Headless` (see the scratch harness described in `docs/handoff.md`), look at the picture, send input with `KeyTextInput` / `MouseDown`.
