# IL-2 Korea SimHub Integration

This repository contains tools and a custom UDP plugin to integrate IL-2 Sturmovik: Korea telemetry with SimHub for tactile transducers (bass shakers).

> [!IMPORTANT]
> This is an unofficial compatibility project. It exists only because SimHub
> did not provide official IL-2 Sturmovik: Korea support when the project was
> created. Before installing it, check SimHub's current
> [supported-game list](https://www.simhubdash.com/supported-games/) and release
> notes. If SimHub now includes official support for IL-2 Korea, we recommend
> using the official integration instead of this project.

> [!WARNING]
> Use this project at your own risk. It has been tested only with tactile transducers, not motion platforms. Motion-platform output can move a rig unexpectedly or beyond safe limits if telemetry, axis direction, scaling, or limits are configured incorrectly. If you choose to use it with a motion platform, begin with the platform disabled or physically secured, use conservative limits and gains, verify every axis at low output, and keep an accessible emergency stop.

## Installation

The guided Windows installer handles the SimHub plugin, IL-2 telemetry configuration, four-transducer ShakeIt profile, and throttle binding. It is one self-contained executable: users do not need Python, PowerShell, the .NET runtime, or the source repository. It creates timestamped backups before changing existing configuration files.

1. Install SimHub and obtain `HH-SimHub-IL2Korea-Setup.exe` from a project release (or
   build it using the maintainer instructions linked below).

2. Close SimHub and IL-2 Korea, then double-click `HH-SimHub-IL2Korea-Setup.exe`. Accept the Windows administrator prompt and follow the detected-path and confirmation prompts.

3. Start SimHub, then IL-2 Korea. In SimHub's Property Explorer, verify that
   `IL2KoreaPlugin.IL2Korea.IsReceiving` and
   `IL2KoreaPlugin.IL2Korea.IsTelemetryReceiving` become `true` while the game
   is running. Begin with very low transducer gain and tune one effect at a
   time.

### If automatic detection fails

Enter the requested SimHub or IL-2 installation folder in the setup window. Advanced users can also supply the paths at a terminal:

```text
HH-SimHub-IL2Korea-Setup.exe --simhub "D:\SimHub" --game "D:\Games\IL2Series"
```

The installer also maps Engine Vibration intensity to the all-engine throttle
axis configured in `current.map`. See
[`docs/windows-installer.md`](docs/windows-installer.md) for command-line
options, backup behavior, and maintainer build instructions.

The supplied effects and values target tactile transducers. Do not treat the included motion-related mappings as safe motion-platform presets.

## Tactile and motion architecture

The installed profile targets four tactile transducers: front-left,
front-right, rear-left, and rear-right. Its effects use filtered vibration,
motion-onset, shock, and recoil properties; they do not assume that `AccZ`
contains a `+9.81 m/s²` gravity baseline.

Engine Vibration intensity follows only the configured all-engine throttle
axis. When the current aircraft produces valid RPM, the formula remembers that
capability at any scale and tracks its observed RPM peak. A square-root RPM
envelope then lets fuel cutoff fade the effect naturally as the engine spools
down to zero. Aircraft that never populate RPM retain the engine-shake gate.
Acceleration-derived vibration remains a separate Airframe Buffet effect, so
moving the flight stick cannot change the engine effect. If automatic throttle
detection fails, the profile falls back to engine-shake amplitude alone.

Gun Recoil consumes the plugin's `GunFired` signal directly. This signal is
raised by the documented `GUN_FIRE` telemetry event, with the existing strong
recoil detector retained only as a plugin-level fallback. The cumulative
`GunFireEvents` diagnostic makes short events easy to verify in Property
Explorer.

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
`EngineShakeAmplitude`, plus `GunFired` and `GunFireEvents`, under the
`IL2KoreaPlugin.IL2Korea` namespace.

### 2. SimHub Profile Injector (`tools/inject_simhub.py`)
A legacy developer utility that modifies the active SimHub
`ShakeITBassShakersSettingsV2.json`. Normal installation uses the standalone
Windows setup executable instead.
