[CmdletBinding()]
param(
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot 'build\setup'
}

$simHubCandidates = @(
    $env:SIMHUB_INSTALL_DIR,
    'C:\Program Files (x86)\SimHub',
    'C:\Program Files\SimHub'
) | Where-Object { $_ }
$simHub = $simHubCandidates | Where-Object {
    Test-Path -LiteralPath (Join-Path $_ 'SimHub.Plugins.dll')
} | Select-Object -First 1
if (-not $simHub) {
    throw 'SimHub was not found. Set SIMHUB_INSTALL_DIR before building the setup executable.'
}

Write-Host 'Building embedded SimHub plugin...'
dotnet build (Join-Path $repoRoot 'plugin\IL2KoreaUdpPlugin.csproj') `
    -c Release "-p:SimHubInstallDir=$simHub"
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed.' }

Write-Host 'Publishing standalone Windows setup executable...'
dotnet publish (Join-Path $repoRoot 'installer\IL2KoreaSetup.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $OutputDirectory
if ($LASTEXITCODE -ne 0) { throw 'Setup executable publish failed.' }

$executable = Join-Path $OutputDirectory 'HH-SimHub-IL2Korea-Setup.exe'
$hash = Get-FileHash -LiteralPath $executable -Algorithm SHA256
Write-Host "Created: $executable" -ForegroundColor Green
Write-Host "SHA256:  $($hash.Hash)"
