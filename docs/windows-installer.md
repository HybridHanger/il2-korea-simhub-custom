# Windows installer

`HH-SimHub-IL2Korea-Setup.exe` is the normal installation path. It contains the compiled
SimHub plugin and four-transducer tactile profile, so the destination computer
does not need Python, PowerShell, the .NET runtime, or a copy of this repository.

## Guided setup

1. Close SimHub and IL-2 Korea.
2. Run `HH-SimHub-IL2Korea-Setup.exe` and accept the administrator prompt.
3. Confirm the detected SimHub and IL-2 locations, or enter their installation
   folders when prompted.
4. Review the summary and approve the installation.
5. Start SimHub and IL-2 Korea, then verify
   `IL2KoreaPlugin.IL2Korea.IsReceiving` and
   `IL2KoreaPlugin.IL2Korea.IsTelemetryReceiving` in Property Explorer.

Setup installs `IL2KoreaUdpPlugin.dll`, adds any missing `motiondevice` and
`telemetrydevice` sections to `startup.cfg`, installs the 10-effect tactile
profile, and binds Engine Vibration to the all-engine throttle axis in
`current.map`. Existing effect container IDs are preserved where possible so
SimHub output assignments remain intact.

Before replacing an existing plugin or configuration file, setup creates a
timestamped `.bak` file beside it. It never deletes those backups. Locally
built executables are unsigned and may show a Microsoft Defender SmartScreen
warning; release artifacts should be code-signed before broad distribution.

## Command-line options

```text
HH-SimHub-IL2Korea-Setup.exe [options]
  --simhub PATH          SimHub installation directory
  --game PATH            IL-2 Korea installation directory
  --skip-game-config     Do not edit startup.cfg
  --skip-profile         Do not install the tactile profile
  --yes                  Accept detected paths and confirmation
  --dry-run              Validate and report without writing files
  --verbose              Show full errors
  --help                 Show command-line help
```

The executable requests elevation even for command-line operations because its
normal destination is under `Program Files`.

## Building from source

Maintainers need the .NET 8 SDK and a local SimHub installation containing
`SimHub.Plugins.dll`. From the repository root, run:

```powershell
.\tools\Build-SetupExe.ps1
```

If SimHub is installed elsewhere, set `SIMHUB_INSTALL_DIR` first. The script
builds the plugin, publishes a self-contained Windows x64 single-file
executable to `build\setup\HH-SimHub-IL2Korea-Setup.exe`, and prints its
SHA-256 hash.

Run the installer integration checks with:

```powershell
dotnet run --project tests\IL2KoreaSetup.Tests\IL2KoreaSetup.Tests.csproj
```
