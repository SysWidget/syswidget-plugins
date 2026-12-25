# SysWidget plugins

Plugins for [SysWidget](https://syswidget.github.io/), the free system monitor widget for Windows.
A plugin can add its own stats to the widget (shown like CPU or RAM, in the panel, the mini row and column and
their cards), items to the right-click menu, keyboard shortcuts and options.

## Installing a plugin

In SysWidget (1.7.0 or newer): **Settings → Plugins**. The list there comes from this repository's
[index.json](index.json); pick one and press **Install**. You can turn a plugin off, change its options and
shortcuts, update or remove it in the same place.

SysWidget downloads the list only when you open that tab, and checks every download against the SHA-256 listed here.

> Plugins run their own code on your PC with the same rights as SysWidget. Every plugin listed here is reviewed
> before it's added, but only install plugins you trust.

## Plugins

| Plugin | What it does | Kind |
|---|---|---|
| [Uptime](samples/uptime) | How long Windows has been running | DLL (C#) |
| [World clock](samples/world-clock) | The time in another city | Program (C#) |
| [Wireless Battery](samples/wireless-battery) | Battery of wireless mice, keyboards and headsets, read from their USB dongles or Bluetooth | Program (C#) |

These are also the examples for making your own.

## Making a plugin

A plugin is a zip with a `plugin.json` and either:

- a **.NET DLL** that SysWidget loads: a class that implements `SysWidget.Plugins.IPlugin`, or
- a **program in any language**: SysWidget starts it and the two talk in JSON lines over its standard input and output.

Both get the same features. Read **[Making a plugin](docs/making-plugins.md)**, start from one of the samples,
test it with **Install from file…** in Settings → Plugins, and when it's ready, open a pull request that adds
`plugins/<id>.json`.

## This repository

| Path | |
|---|---|
| `plugins/<id>.json` | One catalog entry per plugin: its plugin.json plus where to download the zip and its SHA-256 |
| `index.json` | All entries in one file, built from `plugins/` after every merge (don't edit it) |
| `samples/` | The sample plugins, released from here with a tag `<sample>-v<version>` |
| `sdk/` | `SysWidget.Plugins.cs`, the API for compiling DLL plugins without SysWidget installed |
| `tools/` | `build-index.ps1` checks the entries and builds index.json; `pack.ps1` builds and zips a sample |
| `docs/` | How to make and publish a plugin |

## License

MIT, see [LICENSE](LICENSE). Each plugin has its own license, listed in its entry.
