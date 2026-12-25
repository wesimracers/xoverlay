# Throw-away: what does one busy thread of ordinary priority do to a heavy game?
param([string]$Meter)
$ErrorActionPreference = 'Stop'
$Meter = Resolve-Path $Meter
"separation in the registry: $((Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\PriorityControl').Win32PrioritySeparation)"
foreach ($quantum in 'as it is', '38') {
    if ($quantum -ne 'as it is') {
        Set-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\PriorityControl' Win32PrioritySeparation 38
        & "$Meter/Meter.exe" quantum 38
    }
    foreach ($round in 1..2) {
        foreach ($load in @(@(4, 13), @(4, 15), @(8, 7))) {
            foreach ($how in 'nobody', 'normal', 'normal-noboost-eco', 'normal-noboost-eco-yields', 'lowest-eco', 'below-noboost-eco') {
                $hog = $null
                if ($how -ne 'nobody') { $hog = Start-Process "$Meter/Meter.exe" -ArgumentList 'hog', $how, '30' -PassThru -WindowStyle Hidden; Start-Sleep -Milliseconds 700 }
                & "$Meter/Meter.exe" game $load[0] $load[1] 16 "$how/$quantum" $(if ($hog) { $hog.Id } else { 0 }) | Select-Object -First 1
                if ($hog) { $hog.Kill() }
            }
        }
    }
}
