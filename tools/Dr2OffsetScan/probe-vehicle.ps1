# Scans the VEHICLE object (not just physics) for suspension and brake-temperature
# fields, following every pointer it finds one level deep.
#
# Rationale: physics-relative scans and all nine documented sub-structs failed, and
# the UDP packet builder turned out to be a generic descriptor-driven serializer
# (sub_140CA1E60) with no per-field assignments to read. So the fields may hang off
# the vehicle wrapper rather than the physics object.
#
# Read-only.

param(
    [int] $GamePid = 0,
    [int] $Seconds = 40,
    [int] $UdpPort = 59996,
    [int] $VehicleWindow = 0x2000,   # bytes read from the vehicle object
    [int] $SubWindow = 0x200         # bytes read from each pointer found inside it
)

$ErrorActionPreference = 'Stop'

if (-not ('Dr2Mem' -as [type])) {
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Dr2Mem {
    [DllImport("kernel32.dll", SetLastError=true)]
    public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError=true)]
    public static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr size, out IntPtr read);
    [DllImport("kernel32.dll", SetLastError=true)]
    public static extern bool CloseHandle(IntPtr h);
}
'@
}

if ($GamePid -le 0) {
    $proc = Get-Process -Name "dirtrally2" -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $proc) { throw "DR2 not running - start it and get on track" }
    $GamePid = $proc.Id
} else { $proc = Get-Process -Id $GamePid -ErrorAction Stop }

$imageBase = [IntPtr]$proc.Modules[0].BaseAddress
$handle = [Dr2Mem]::OpenProcess(0x0410, $false, $GamePid)
if ($handle -eq [IntPtr]::Zero) { throw "OpenProcess failed" }

function Read-Bytes([IntPtr]$a, [int]$n) {
    $b = New-Object byte[] $n; $r = [IntPtr]::Zero
    if (-not [Dr2Mem]::ReadProcessMemory($handle, $a, $b, [IntPtr]$n, [ref]$r)) { throw "read fail" }
    return $b
}
function Read-Ptr([IntPtr]$a) { [BitConverter]::ToUInt64((Read-Bytes $a 8), 0) }

function Find-Vehicle {
    $count = [BitConverter]::ToInt32((Read-Bytes ([IntPtr]($imageBase.ToInt64() + 0x201b930)) 4), 0)
    if ($count -lt 1 -or $count -gt 32) { return 0 }
    $entries = Read-Bytes ([IntPtr]($imageBase.ToInt64() + 0x201b7b0)) ($count * 8)
    $vt = [UInt64]($imageBase.ToInt64() + 0x1400c30)
    $veh = [UInt64]0
    for ($i = 0; $i -lt $count; $i++) {
        $c = [BitConverter]::ToUInt64($entries, $i * 8)
        if ($c -lt 0x10000) { continue }
        if ((Read-Ptr ([IntPtr]$c)) -ne $vt) { continue }
        if ([BitConverter]::ToInt32((Read-Bytes ([IntPtr]($c + 0xd48)) 4), 0) -ne 0) { continue }
        if ($veh -ne 0) { return 0 }
        $veh = $c
    }
    return $veh
}

$client = New-Object System.Net.Sockets.UdpClient($UdpPort)
$client.Client.ReceiveTimeout = 1000
$ep = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)

$vehicle = [UInt64]0
$physics = [UInt64]0
$subPtrs = @()      # resolved once per session; vehicle object is stable
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$rows = New-Object System.Collections.ArrayList

Write-Host "scanning vehicle object for $Seconds s ..."

while ($sw.Elapsed.TotalSeconds -lt $Seconds) {
    try { $packet = $client.Receive([ref]$ep) } catch { continue }
    if ($packet.Length -lt 264) { continue }

    if ($vehicle -eq 0) {
        $vehicle = Find-Vehicle
        if ($vehicle -eq 0) { continue }
        $physics = [UInt64](Read-Ptr ([IntPtr]($vehicle + 8)))
        Write-Host ("  vehicle=0x{0:x}  physics=0x{1:x}" -f $vehicle, $physics)

        # Discover pointer-like values inside the vehicle object, one level deep.
        $vbuf = Read-Bytes ([IntPtr]$vehicle) $VehicleWindow
        $found = @()
        for ($o = 0; $o + 8 -le $vbuf.Length; $o += 8) {
            $pv = [BitConverter]::ToUInt64($vbuf, $o)
            if ($pv -lt 0x10000 -or $pv -gt 0x7fffffffffff) { continue }
            if ($pv % 8 -ne 0) { continue }
            try { $null = Read-Bytes ([IntPtr]$pv) 8 } catch { continue }
            $found += [pscustomobject]@{ offset = $o; ptr = $pv }
        }
        $subPtrs = $found | Select-Object -First 12
        Write-Host ("  pointer candidates: {0} (probing {1})" -f $found.Count, $subPtrs.Count)
    }

    $row = @{
        uSuspFL = [BitConverter]::ToSingle($packet, 19 * 4)
        uSuspFR = [BitConverter]::ToSingle($packet, 20 * 4)
        uSuspRL = [BitConverter]::ToSingle($packet, 17 * 4)
        uSuspRR = [BitConverter]::ToSingle($packet, 18 * 4)
        uTmpFL  = [BitConverter]::ToSingle($packet, 53 * 4)
        uTmpFR  = [BitConverter]::ToSingle($packet, 54 * 4)
        uTmpRL  = [BitConverter]::ToSingle($packet, 51 * 4)
        uTmpRR  = [BitConverter]::ToSingle($packet, 52 * 4)
    }

    # (a) the vehicle object itself
    try {
        $vbuf = Read-Bytes ([IntPtr]$vehicle) $VehicleWindow
        for ($f = 0; $f -lt ($VehicleWindow / 4); $f++) {
            $row["v_f$f"] = [BitConverter]::ToSingle($vbuf, $f * 4)
        }
    } catch { }

    # (b) one level of indirection from the vehicle object
    $i = 0
    foreach ($sp in $subPtrs) {
        try { $sbuf = Read-Bytes ([IntPtr]$sp.ptr) $SubWindow } catch { $i++; continue }
        $n = $SubWindow / 4
        for ($f = 0; $f -lt $n; $f++) {
            $row["p${i}_f$f"] = [BitConverter]::ToSingle($sbuf, $f * 4)
        }
        $i++
    }

    [void]$rows.Add([pscustomobject]$row)
}

$client.Close()
[void][Dr2Mem]::CloseHandle($handle)

Write-Host "samples: $($rows.Count)"
if ($rows.Count -eq 0) { throw "no samples" }
Write-Host ""

$targets = @('uSuspFL','uSuspFR','uSuspRL','uSuspRR','uTmpFL','uTmpFR','uTmpRL','uTmpRR')

function Corr($a, $b) {
    $n = $a.Count
    $ma = ($a | Measure-Object -Average).Average; $mb = ($b | Measure-Object -Average).Average
    $num = 0.0; $da = 0.0; $db = 0.0
    for ($i = 0; $i -lt $n; $i++) {
        $x = $a[$i] - $ma; $y = $b[$i] - $mb
        $num += $x * $y; $da += $x * $x; $db += $y * $y
    }
    if ($da -le 0 -or $db -le 0) { return 0 }
    return $num / [math]::Sqrt($da * $db)
}

$fields = $rows[0].PSObject.Properties.Name | Where-Object { $_ -match '^(v_|p\d+_)f' }
Write-Host "candidate floats: $($fields.Count)"
Write-Host ""

foreach ($t in $targets) {
    $tv = $rows | ForEach-Object { $_.$t }
    if (($tv | Sort-Object -Unique).Count -lt 3) { Write-Host ("{0,-8} (constant)" -f $t); continue }
    $best = @()
    foreach ($f in $fields) {
        $fv = $rows | ForEach-Object { $_.$f }
        $c = Corr $tv $fv
        if ([math]::Abs($c) -gt 0.7) { $best += [pscustomobject]@{ field=$f; corr=$c } }
    }
    $top = $best | Sort-Object { [math]::Abs($_.corr) } -Descending | Select-Object -First 3
    if ($top) {
        Write-Host ("{0,-8} -> {1}" -f $t, (($top | ForEach-Object { "{0} r={1:N3}" -f $_.field, $_.corr }) -join '  '))
    } else {
        Write-Host ("{0,-8} -> (nothing above |r|>0.7)" -f $t)
    }
}

