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

3. Start SimHub, then IL-2 Korea. In SimHub's Property Explorer, verify that
   `IL2KoreaPlugin.IL2Korea.IsReceiving` and
   `IL2KoreaPlugin.IL2Korea.IsTelemetryReceiving` become `true` while the game
   is running. Begin with very low transducer gain and tune one effect at a
   time.

### If automatic detection fails

The installer does not require source-file edits. Supply the installation folders directly:

```powershell
.\tools\Install-IL2KoreaSimHub.ps1 -SimHubPath 'D:\SimHub' -GamePath 'D:\Games\IL2Series'
```

If Python is unavailable, the installer completes the plugin and game setup but skips the optional ShakeIt profile. Install Python and run it again with `-SkipGameConfig` to add the profile later.

Optional: run `python tools\Sync_IL2_Triggers.py` after installation to generate the gunfire trigger formula from IL-2's `current.map`.

The installer also maps Engine Vibration intensity to the all-engine throttle
axis configured in `current.map`. If that axis runs backward in SimHub, close
SimHub and rerun `python tools\Sync_IL2_Throttle.py --invert`.

The supplied effects and values target tactile transducers. Do not treat the included motion-related mappings as safe motion-platform presets.

## Tactile and motion architecture

The installed profile targets four tactile transducers: front-left,
front-right, rear-left, and rear-right. Its effects use filtered vibration,
motion-onset, shock, and recoil properties; they do not assume that `AccZ`
contains a `+9.81 m/s²` gravity baseline.

Engine Vibration intensity follows only the configured all-engine throttle
axis. The game's documented engine shake amplitude acts as an on/off gate, so
shutdown or fuel starvation can silence the effect even if the throttle remains
open. RPM remains diagnostic because it is not populated by every aircraft.
Acceleration-derived vibration remains a separate Airframe Buffet effect, so
moving the flight stick cannot change the engine effect. If automatic throttle
detection fails, the profile falls back to engine-shake amplitude alone.

The plugin also retains the unmodified orientation, angular-rate, and
acceleration fields for future motion-platform integrations. A motion platform
must consume those properties through a controller appropriate to that rig,
including washout, tilt coordination, actuator limits, neutral return, and
emergency-stop handling. ShakeIt intensity formulas are not motion commands.

The current axis signs and tactile thresholds are provisional. For a new
aircraft, close SimHub, record each condition with
`python tools\log_telemetry.py captures\idle.csv --duration 30`, then inspect it
with `python tools\analyze_csv.py captures\idle.csv`. The full capture matrix
and confirmed packet semantics are documented in
[`docs/telemetry-contract.md`](docs/telemetry-contract.md).

## Components

### 1. IL-2 Korea UDP Plugin (`plugin/`)
A custom C# SimHub plugin that listens on UDP port `24321` and decodes both the
raw `[motiondevice]` stream and the documented `[telemetrydevice]` stream from
IL-2 Korea. It distinguishes the packet types on the shared port, rejects
malformed or non-finite samples, and calculates source-tick derivatives and
filtered signals. In addition to the motion-derived properties, it exposes
`EngineRpmAverage`, `EngineRpmMax`, `EngineShakeFrequency`, and
`EngineShakeAmplitude` under the `IL2KoreaPlugin.IL2Korea` namespace.

### 2. SimHub Profile Injector (`tools/inject_simhub.py`)
A python script that safely modifies the active SimHub `ShakeITBassShakersSettingsV2.json` to inject advanced formulas for Custom Effects.

### 3. IL-2 Trigger Sync (`tools/Sync_IL2_Triggers.py`)
Because engine vibration in WW2 aircraft is so extreme, pure kinematics cannot reliably distinguish a gun firing from normal engine noise without false positives. This script automates the creation of a "joystick gate".

It reads IL-2 Korea's `current.map` configuration and generates a JavaScript joystick gate for the configured weapon buttons. It combines the gate with a lightweight physical recoil check so a held trigger does not produce output after ammunition is exhausted.

This is an inference-based effect; tune its thresholds for your aircraft and transducer setup.
