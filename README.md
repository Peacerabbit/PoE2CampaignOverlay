# PoE2 Campaign Overlay

Standalone, lightweight **Path of Exile 2 (Act 1–6)** campaign helper overlay for Windows — **no AutoHotkey, no .NET installation, no admin rights required**.

## Features

- **Full Act 1–6 Progression Guide (127 zone steps):** Clean numbered checklist based on the [poe2source.com](https://poe2source.com/poe2/1) campaign route, with color-coded `Quest`, `Kill`, `Boss`, `Waypoint`, `Pick up`, `Trial`, and `Optional` badges, permanent rewards, and toggleable boss tips.
- **Automatic `Client.txt` / `LatestClient.txt` Tracking (ToS-safe):**
  - Auto-detects your Path of Exile 2 installation and follows zone transitions in real time.
  - **Sub-zone auto-completion:** Entering & exiting sub-zones referenced inside a step (e.g. *Mausoleum of the Praetor*, *Tomb of the Consort*, *Mud Burrow*) highlights the active step and automatically checks it off when you leave.
  - **Forward-scanning auto-advance:** Skipping optional town visits never stalls tracking — entering the next campaign zone jumps right to it.
  - **Smart Sync (`F5`):** Uses your `Client.txt` visited zone history to land on the exact right step even for towns visited multiple times.
  - **PoE2 XP Efficiency & Act Timer:** Real-time character level, XP efficiency, and act timer.
- **One-Click Step Completion:** Click any numbered bullet (`1.` → `✓`) to hide completed steps (saved automatically to `config.json`).
- **Dark-Fantasy PoE2 Overlay UI:** Translucent obsidian glass panel with antique bronze borders, click-through mode (`F6`), system tray icon, and auto-hide when PoE2 is not focused.
- **Built-in Auto-Updater:** Checks GitHub Releases automatically and shows an in-overlay update banner with 1-click self-updating.

## Installation

1. Download **`PoE2CampaignOverlay_Setup.exe`** from the [Latest Release](https://github.com/Peacerabbit/PoE2CampaignOverlay/releases/latest).
2. Double-click **`PoE2CampaignOverlay_Setup.exe`** and click **Telepítés**.
3. Launch from the Desktop / Start Menu shortcut (or let the installer launch it automatically).

## Hotkeys

| Hotkey | Action |
|---|---|
| `F2` | Hide / Show overlay |
| `F3` | Previous step |
| `F4` | Next step |
| `F5` | Smart Sync to current zone |
| `F6` | Toggle click-through lock |

## Building from Source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/) on Windows:

```powershell
dotnet publish PoE2CampaignOverlay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```
