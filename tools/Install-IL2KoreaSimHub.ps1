[CmdletBinding()]
param(
    [string]$SimHubPath,
    [string]$GamePath,
    [switch]$SkipGameConfig,
    [switch]$SkipShakeItProfile
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

function Find-SimHub {
    param([string]$RequestedPath)

    $candidates = @(
        $RequestedPath,
        $env:SIMHUB_INSTALL_DIR,
        'C:\Program Files (x86)\SimHub',
        'C:\Program Files\SimHub'
    ) | Where-Object { $_ }

    foreach ($candidate in $candidates) {
        if (Test-Path (Join-Path $candidate 'SimHub.Plugins.dll')) {
            return (Resolve-Path $candidate).Path
        }
    }

    throw 'SimHub was not found. Install SimHub first, then rerun with -SimHubPath "C:\path\to\SimHub".'
}

function Find-GameConfig {
    param([string]$RequestedPath)

    $candidates = @(
        $RequestedPath,
        $env:IL2_KOREA_PATH,
        'C:\Program Files\IL2Series'
    ) | Where-Object { $_ }

    foreach ($candidate in $candidates) {
        foreach ($relativeConfigPath in @('data\startup.cfg', 'game\data\startup.cfg')) {
            $configPath = Join-Path $candidate $relativeConfigPath
            if (Test-Path $configPath) {
                return (Resolve-Path $configPath).Path
            }
        }
    }

    return $null
}

function Add-GameTelemetryConfig {
    param([string]$StartupConfig)

    $content = Get-Content -LiteralPath $StartupConfig -Raw
    if ($content -match '(?im)^\s*\[KEY\s*=\s*motiondevice\]') {
        Write-Host 'IL-2 motion telemetry is already configured; leaving startup.cfg unchanged.'
        return
    }

    $backupPath = "$StartupConfig.$(Get-Date -Format 'yyyyMMdd-HHmmss').bak"
    Copy-Item -LiteralPath $StartupConfig -Destination $backupPath
    Add-Content -LiteralPath $StartupConfig -Value (Get-Content -LiteralPath (Join-Path $repoRoot 'game-config\startup.cfg.snippet') -Raw)
    Write-Host "Added telemetry configuration. Backup: $backupPath"
}

Write-Host 'IL-2 Korea SimHub Custom installer' -ForegroundColor Cyan
Write-Host 'Close SimHub and IL-2 Korea before continuing.' -ForegroundColor Yellow

$simHub = Find-SimHub $SimHubPath
Write-Host "SimHub: $simHub"

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    throw 'The .NET SDK is required to build the plugin. Install the .NET 8 SDK, then rerun this installer.'
}

Write-Host 'Building plugin...'
& $dotnet.Source build (Join-Path $repoRoot 'plugin\IL2KoreaUdpPlugin.csproj') -c Release "-p:SimHubInstallDir=$simHub"
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed.' }

$pluginDll = Join-Path $repoRoot 'plugin\bin\Release\net48\IL2KoreaUdpPlugin.dll'
Copy-Item -LiteralPath $pluginDll -Destination (Join-Path $simHub 'IL2KoreaUdpPlugin.dll') -Force
Write-Host 'Installed IL2KoreaUdpPlugin.dll into SimHub.' -ForegroundColor Green

if (-not $SkipGameConfig) {
    $startupConfig = Find-GameConfig $GamePath
    if ($startupConfig) {
        Add-GameTelemetryConfig $startupConfig
    }
    else {
        Write-Warning 'IL-2 Korea startup.cfg was not found. Rerun with -GamePath "C:\path\to\IL-2 Korea", or add game-config\startup.cfg.snippet manually.'
    }
}

if (-not $SkipShakeItProfile) {
    $python = Get-Command python -ErrorAction SilentlyContinue
    if ($python) {
        $env:SIMHUB_INSTALL_DIR = $simHub
        Write-Host 'Installing the ShakeIt bass-shaker profile...'
        & $python.Source (Join-Path $repoRoot 'tools\inject_simhub.py')
        if ($LASTEXITCODE -ne 0) { throw 'ShakeIt profile installation failed.' }

        if ($startupConfig) {
            $gameDirectory = Split-Path -Parent (Split-Path -Parent $startupConfig)
            $env:IL2_KOREA_INPUT_MAP = Join-Path $gameDirectory 'data\Input\current.map'
            Write-Host 'Synchronizing engine vibration with the configured throttle axis...'
            & $python.Source (Join-Path $repoRoot 'tools\Sync_IL2_Throttle.py')
            if ($LASTEXITCODE -ne 0) {
                Write-Warning 'Throttle synchronization failed; Engine Vibration will use its constant fallback.'
            }

            Write-Host 'Generating the trigger-gated gunfire effect...'
            & $python.Source (Join-Path $repoRoot 'tools\Sync_IL2_Triggers.py')
            if ($LASTEXITCODE -ne 0) { throw 'Gunfire trigger synchronization failed.' }
        }
    }
    else {
        Write-Warning 'Python was not found, so the optional ShakeIt profile was skipped. Install Python and rerun with -SkipGameConfig to add it later.'
    }
}

Write-Host 'Installation complete. Start SimHub, then IL-2 Korea, and verify IL2KoreaPlugin.IL2Korea.IsReceiving is true.' -ForegroundColor Green
