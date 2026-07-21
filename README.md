# IL-2 Korea SimHub Integration

This repository contains tools and a custom UDP plugin to integrate IL-2 Sturmovik: Korea telemetry with SimHub for tactile transducers (bass shakers).

> [!WARNING]
> Use this project at your own risk. It has been tested only with tactile transducers, not motion platforms. Motion-platform output can move a rig unexpectedly or beyond safe limits if telemetry, axis direction, scaling, or limits are configured incorrectly. If you choose to use it with a motion platform, begin with the platform disabled or physically secured, use conservative limits and gains, verify every axis at low output, and keep an accessible emergency stop.

## Installation

These steps install the custom UDP plugin and a ShakeIt bass-shaker profile. Back up any file before replacing it, and close SimHub before running any of the profile tools.

1. Install SimHub and the .NET Framework 4.8 SDK. The plugin project expects SimHub at `C:\Program Files (x86)\SimHub`; if yours is elsewhere, update the assembly paths in [`plugin/IL2KoreaUdpPlugin.csproj`](plugin/IL2KoreaUdpPlugin.csproj).

2. Build the plugin from the repository root:

   ```powershell
   dotnet build plugin\IL2KoreaUdpPlugin.csproj -c Release
   ```

3. Copy `plugin\bin\Release\net48\IL2KoreaUdpPlugin.dll` into your SimHub installation directory (next to `SimHub.Plugins.dll`). Restart SimHub and confirm that **IL-2: Korea Custom UDP** appears in SimHub's plugin list.

4. Configure IL-2 Korea telemetry. With the game closed, back up `<IL-2 Korea>\data\startup.cfg`, then append the contents of [`game-config/startup.cfg.snippet`](game-config/startup.cfg.snippet). The default configuration sends motion telemetry to `127.0.0.1:24321`, which must remain available for this plugin.

5. In SimHub, select or create the ShakeIt bass-shaker profile you want to modify. Run:

   ```powershell
   python tools\inject_simhub.py
   ```

   The injector updates the active SimHub profile and creates a `.bak` backup next to `ShakeITBassShakersSettingsV2.json`. Start with low gain and tune each effect before normal use.

6. Optional: run `python tools\Sync_IL2_Triggers.py` to generate the gunfire trigger formula from IL-2's `current.map`. It updates the active profile and also creates a backup. Check the generated joystick property in SimHub if your controller numbering differs between IL-2 and SimHub.

7. Start SimHub before IL-2 Korea. In SimHub's Property Explorer, verify that `IL2KoreaPlugin.IL2Korea.IsReceiving` becomes `true` while the game is running. If it does not, check that UDP port `24321` is not already in use and that the game configuration was saved correctly.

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
