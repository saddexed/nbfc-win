#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Removes the nbfc-win service and tray autostart, and re-enables NBFC.

.DESCRIPTION
    Stopping the service hands the fans back to the BIOS. Settings in
    %ProgramData%\nbfc-win are kept unless -RemoveData is given.
#>
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'nbfc-win'),
    [switch]$RemoveFiles,
    [switch]$RemoveData,
    [switch]$KeepNbfcDisabled
)

$ErrorActionPreference = 'Stop'
$serviceName = 'nbfc-win'

$msiInstall = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
    Where-Object { $_.DisplayName -eq 'nbfc-win' -and $_.WindowsInstaller -eq 1 }
if ($msiInstall) {
    throw 'nbfc-win was installed with the MSI installer. Uninstall it from Settings > Apps instead.'
}

if (Get-Service $serviceName -ErrorAction SilentlyContinue) {
    Write-Host 'Stopping and removing nbfc-win service ...'
    Stop-Service $serviceName -ErrorAction SilentlyContinue
    sc.exe delete $serviceName | Out-Null
}

Get-Process NbfcWinTray -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'NbfcWinTray' -ErrorAction SilentlyContinue

if ($RemoveFiles -and (Test-Path $InstallDir)) {
    Remove-Item $InstallDir -Recurse -Force
}
if ($RemoveData) {
    Remove-Item (Join-Path $env:ProgramData 'nbfc-win') -Recurse -Force -ErrorAction SilentlyContinue
}

if (-not $KeepNbfcDisabled -and (Get-Service NbfcService -ErrorAction SilentlyContinue)) {
    Write-Host 'Re-enabling NBFC service ...'
    Set-Service NbfcService -StartupType Automatic
    Start-Service NbfcService
}

Write-Host 'Done.'
