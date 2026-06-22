#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'

$serviceName = 'AudioAffinityService'

if (Get-Service $serviceName -ErrorAction SilentlyContinue) {
    Stop-Service $serviceName -ErrorAction SilentlyContinue
    sc.exe delete $serviceName | Out-Null
    Write-Host "Removed $serviceName."
} else {
    Write-Host "$serviceName is not installed."
}
