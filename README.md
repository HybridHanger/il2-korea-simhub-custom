# IL-2 Korea SimHub Integration

This repository contains tools and a custom UDP plugin to integrate IL-2 Sturmovik: Korea telemetry with SimHub for tactile transducers (bass shakers).

> [!WARNING]
> Use this project at your own risk. It has been tested only with tactile transducers, not motion platforms. Motion-platform output can move a rig unexpectedly or beyond safe limits if telemetry, axis direction, scaling, or limits are configured incorrectly. If you choose to use it with a motion platform, begin with the platform disabled or physically secured, use conservative limits and gains, verify every axis at low output, and keep an accessible emergency stop.

## Installation

The installer handles the plugin build, SimHub installation, game telemetry configuration, and ShakeIt bass-shaker profile. It automatically creates backups before changing configuration files.

1. Install SimHub, the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), and Python 3. Download or clone this repository.

2. Close SimHub and IL-2 Korea. Open PowerShell **as Administrator**, change to this repository's folder, then run:

   ```powershell
   Set-ExecutionPolicy -Scope Process Bypass
   .\tools\Install-IL2KoreaSimHub.ps1
   ```

   The script finds SimHub in its normal installation locations, builds and installs the plugin, backs up and updates IL-2 Korea's `startup.cfg`, then applies the ShakeIt profile to your active SimHub profile.

3. Start SimHub, then IL-2 Korea. In SimHub's Property Explorer, verify that `IL2KoreaPlugin.IL2Korea.IsReceiving` becomes `true` while the game is running. Begin with very low transducer gain and tune one effect at a time.

### If automatic detection fails

The installer does not require source-file edits. Supply the installation folders directly:

```powershell
.\tools\Install-IL2KoreaSimHub.ps1 -SimHubPath 'D:\SimHub' -GamePath 'D:\Games\IL2Series'
```

If Python is unavailable, the installer completes the plugin and game setup but skips the optional ShakeIt profile. Install Python and run it again with `-SkipGameConfig` to add the profile later.

Optional: run `python tools\Sync_IL2_Triggers.py` after installation to generate the gunfire trigger formula from IL-2's `current.map`.

The supplied effects and values target tactile transducers. Do not treat the included motion-related mappings as safe motion-platform presets.

## Components

### 1. IL-2 Korea UDP Plugin (`plugin/`)
A custom C# SimHub plugin that listens on UDP port `24321` to read the raw `[motiondevice]` telemetry stream from IL-2 Korea. It calculates physics derivatives (like Jerk) and exposes them to SimHub's NCalc/Javascript engine as `IL2KoreaPlugin.IL2Korea.AccX` and `IL2KoreaPlugin.IL2Korea.JerkX`.

### 2. SimHub Profile Injector (`tools/inject_simhub.py`)
A python script that safely modifies the active SimHub `ShakeITBassShakersSettingsV2.json` to inject advanced formulas for Custom Effects.

### 3. IL-2 Trigger Sync (`tools/Sync_IL2_Triggers.py`)
Because engine vibration in WW2 aircraft is so extreme, pure kinematics cannot reliably distinguish a gun firing from normal engine noise without false positives. This script automates the creation of a "joystick gate".

It reads IL-2 Korea's `current.map` configuration and generates a JavaScript joystick gate for the configured weapon buttons. It combines the gate with a lightweight physical recoil check so a held trigger does not produce output after ammunition is exhausted.

This is an inference-based effect; tune its thresholds for your aircraft and transducer setup.
