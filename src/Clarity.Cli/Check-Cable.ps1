# Read-only pairing and signature preflight. Run locally in Windows PowerShell.
param(
    [Parameter(Mandatory)][string]$RenderId,
    [Parameter(Mandatory)][string]$CaptureId
)
$ErrorActionPreference = 'Stop'
function Get-AudioParent([string]$Endpoint) {
    $node = Get-PnpDevice -PresentOnly -InstanceId ("SWD\MMDEVAPI\" + $Endpoint)
    if ($node.Status -ne 'OK') { throw 'Endpoint is unavailable' }
    (Get-PnpDeviceProperty -InstanceId $node.InstanceId -KeyName DEVPKEY_Device_Parent).Data
}
$parent = Get-AudioParent $RenderId
if (!$parent -or $RenderId -eq $CaptureId -or $parent -ne (Get-AudioParent $CaptureId)) {
    throw 'Select the distinct render and recording endpoints of the same cable'
}
$driver = @(Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceID -eq $parent })
if ($driver.Count -ne 1 -or !$driver[0].IsSigned -or !$driver[0].Signer -or
    $driver[0].DriverProviderName -notmatch 'VB.Audio') {
    throw 'Cannot verify a signed VB-Audio driver. Stop here.'
}
$driver | Select-Object DeviceName, DriverProviderName, DriverVersion, IsSigned, Signer
