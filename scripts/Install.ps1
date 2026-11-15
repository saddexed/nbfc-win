#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Builds and installs nbfc-win (service + fanctl + tray) and takes over from NBFC.

.DESCRIPTION
    - Publishes the service, CLI and tray app to -InstallDir (framework-dependent, needs the .NET 10 runtime).
    - Stops NBFC's service and sets it to Disabled (undo with Uninstall.ps1), unless -KeepNbfc.
    - Registers the "nbfc-win" Windows service (LocalSystem, automatic start, restart on failure).
    - On first start the service imports NBFC's selected config, fan speeds and read-only flag.
    - Starts the tray app (non-elevated) and registers it to start with Windows.
#>
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'nbfc-win'),
    [switch]$KeepNbfc
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$serviceName = 'nbfc-win'

$msiInstall = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
    Where-Object { $_.DisplayName -eq 'nbfc-win' -and $_.WindowsInstaller -eq 1 }
if ($msiInstall) {
    throw 'nbfc-win is installed with the MSI installer. Uninstall it from Settings > Apps first, or upgrade with a newer MSI.'
}

if (-not (Test-Path (Join-Path $env:ProgramFiles 'PawnIO\PawnIOLib.dll'))) {
    throw 'PawnIO is not installed. Install it from https://pawnio.eu/ first.'
}

# Stop our own components so files can be replaced.
if (Get-Service $serviceName -ErrorAction SilentlyContinue) {
    Stop-Service $serviceName -ErrorAction SilentlyContinue
}
Get-Process NbfcWinTray -ErrorAction SilentlyContinue | Stop-Process -Force

Write-Host "Publishing to $InstallDir ..."
foreach ($project in 'FanControl.Service', 'FanControl.Cli', 'FanControl.Tray') {
    dotnet publish (Join-Path $repo "src\$project") -c Release -o $InstallDir --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $project" }
}

if (-not $KeepNbfc) {
    $nbfc = Get-Service NbfcService -ErrorAction SilentlyContinue
    if ($nbfc) {
        Write-Host 'Stopping and disabling NBFC service (Uninstall.ps1 re-enables it) ...'
        Stop-Service NbfcService -ErrorAction SilentlyContinue
        Set-Service NbfcService -StartupType Disabled
    }
    Get-Process NoteBookFanControl -ErrorAction SilentlyContinue | Stop-Process -Force
}

function Invoke-Sc {
    $output = & sc.exe @args
    if ($LASTEXITCODE -ne 0) { throw "sc.exe $($args -join ' ') failed ($LASTEXITCODE): $output" }
}

$exe = Join-Path $InstallDir 'NbfcWinService.exe'
$binPath = "`"$exe`""
if (-not (Get-Service $serviceName -ErrorAction SilentlyContinue)) {
    Write-Host 'Registering nbfc-win service ...'
    New-Service -Name $serviceName -BinaryPathName $binPath -DisplayName 'nbfc-win' `
        -Description 'Notebook fan control (NBFC-compatible configs, PawnIO EC access).' -StartupType Automatic | Out-Null
}
else {
    # Re-run (possibly with a different -InstallDir): point the existing service at this build.
    Invoke-Sc config $serviceName binPath= $binPath start= auto
}
# Restart after 5 s on the first two failures, 30 s afterwards; also on non-zero exit codes, not only crashes.
Invoke-Sc failure $serviceName reset= 86400 actions= restart/5000/restart/5000/restart/30000
Invoke-Sc failureflag $serviceName 1

Start-Service $serviceName
Write-Host 'Service started.'

# Tray: autostart for the current user, and launch it non-elevated via Explorer.
$tray = Join-Path $InstallDir 'NbfcWinTray.exe'
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'NbfcWinTray' -Value "`"$tray`" --tray"
Start-Process explorer.exe $tray

Start-Sleep -Seconds 3
& (Join-Path $InstallDir 'fanctl.exe') status

Write-Host ''
Write-Host "Installed. CLI: `"$InstallDir\fanctl.exe`" (add $InstallDir to PATH for convenience)."
if (-not $KeepNbfc) {
    Write-Host 'NBFC is disabled. If its tray app autostarts, remove it from Task Manager > Startup apps.'
}
