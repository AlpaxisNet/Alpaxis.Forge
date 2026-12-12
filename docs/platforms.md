# Platforms

Alpaxis Forge targets Windows, Linux, macOS, Android and the browser (WebAssembly) from one code base.

| Project | Holds | Platform code |
|---|---|---|
| `Alpaxis.Forge.Core` | file formats, animation, level, particle and script logic | none: no drawing, no file dialogs, no native libraries |
| `Alpaxis.Forge.UI` | the interface, drawn with Avalonia's own drawing context | none |
| `Alpaxis.Forge.Desktop` | start-up for Windows, Linux and macOS | window and process start only |

The Android and browser heads are added next to the desktop one and take the same `Alpaxis.Forge.UI` library. Files are reached only through a storage interface in Core, which each head implements (paths on desktop, the system picker on Android, browser storage on the web). macOS is the same desktop head: it is not compiled or run here, so it is unverified.

## Embedding

The editor is a control, `ForgeView`, that takes an `IForgeStorage` and nothing else from its host, so a program that already has a window (a remote-control client, for example) places it in its own layout and supplies a storage that reads and writes through its own connection. Core and UI keep no static state, so several editors can run in one process.
