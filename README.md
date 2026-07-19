# IL-2 Korea SimHub Integration

This repository contains tools and a custom UDP plugin to integrate IL-2 Sturmovik: Korea telemetry with SimHub for tactile transducers (bass shakers).

## Components

### 1. IL-2 Korea UDP Plugin (`plugin/`)
A custom C# SimHub plugin that listens on UDP port `24321` to read the raw `[motiondevice]` telemetry stream from IL-2 Korea. It calculates physics derivatives (like Jerk) and exposes them to SimHub's NCalc/Javascript engine as `IL2KoreaPlugin.IL2Korea.AccX` and `IL2KoreaPlugin.IL2Korea.JerkX`.

### 2. SimHub Profile Injector (`tools/inject_simhub.py`)
A python script that safely modifies the active SimHub `ShakeITBassShakersSettingsV2.json` to inject advanced formulas for Custom Effects.

### 3. IL-2 Trigger Sync (`tools/Sync_IL2_Triggers.py`)
Because engine vibration in WW2 aircraft is so extreme, pure kinematics cannot reliably distinguish a gun firing from normal engine noise without false positives. This script automates the creation of a "joystick gate".

It reads your IL-2 Korea `current.map` configuration to find exactly which joystick buttons you map to your weapons. It then queries SimHub's internal joystick registry and builds a massive, exhaustive Javascript array that perfectly links your real-life trigger pulls to the SimHub effect, while simultaneously running a "15-second state history" algorithm to completely ignore toggle switches.

Combined with a lightweight physical recoil check (`AccX < -0.05`), it produces flawless transducer gunfire that stops the moment you run out of ammo!
