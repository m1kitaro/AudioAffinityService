#Requires -RunAsAdministrator
# Installs AudioAffinityService as an auto-start Windows service (runs as LocalSystem).

$ErrorActionPreference = 'Stop'

$serviceName = 'AudioAffinityService'
$display     = 'Audio Affinity Service'
$exePath     = Join-Path $PSScriptRoot 'publish\AudioAffinityService.exe'

if (-not (Test-Path $exePath)) {
    Write-Error "Executable not found: $exePath`nBuild first:  dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish"
}

# Remove an existing instance if present
if (Get-Service $serviceName -ErrorAction SilentlyContinue) {
    Write-Host "Removing existing service..."
    Stop-Service $serviceName -ErrorAction SilentlyContinue
    sc.exe delete $serviceName | Out-Null
    Start-Sleep -Seconds 1
}

Write-Host "Creating service..."
# NOTE: a space is required after each "key=" in sc.exe syntax.
sc.exe create $serviceName binPath= "`"$exePath`"" start= auto DisplayName= "$display" | Out-Null
sc.exe description $serviceName "Pins audiodg.exe and voice-changer processes to fixed CPU cores and priority." | Out-Null

# Auto-restart on failure (5s delay), reset failure count daily
sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/5000/restart/5000 | Out-Null

Write-Host "Starting service..."
Start-Service $serviceName
Get-Service $serviceName | Format-List Name, Status, StartType

Write-Host "`nDone. Logs appear in Event Viewer -> Windows Logs -> Application (source: AudioAffinityService)."
