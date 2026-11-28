# Probes every physics-relative sub-struct pointer found by decompilation and
# correlates the floats inside each against suspension / brake-temp UDP fields.
#
# Sub-struct getters identified in IDA (return *(physics) + N):
#   +0x0100 +0x0190 +0x03c0 +0x04d0 +0x05a0 +0x11a0 +0x1330 +0x1360 +0x2bd0
#
# Read-only.

param(
    [int] $GamePid = 0,
    [int] $Seconds = 30,
    [int] $UdpPort = 59996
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
    if (-not $proc) { throw "DR2 not running" }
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

function Find-Physics {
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
    if ($veh -eq 0) { return 0 }
    return [UInt64](Read-Ptr ([IntPtr]($veh + 8)))
}

# Sub-struct getters: value is *(physics + offset) -- a POINTER
$subOffsets = @(0x0100, 0x0190, 0x03c0, 0x04d0, 0x05a0, 0x11a0, 0x1330, 0x1360, 0x2bd0)
$WINDOW = 0x200   # bytes read from each sub-struct

$client = New-Object System.Net.Sockets.UdpClient($UdpPort)
$client.Client.ReceiveTimeout = 1000
$ep = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)

$physics = [UInt64]0
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$rows = New-Object System.Collections.ArrayList

Write-Host "probing $($subOffsets.Count) sub-structs for $Seconds s ..."

while ($sw.Elapsed.TotalSeconds -lt $Seconds) {
    try { $packet = $client.Receive([ref]$ep) } catch { continue }
    if ($packet.Length -lt 264) { continue }
    if ($physics -eq 0) { $physics = Find-Physics; if ($physics -eq 0) { continue } }

    $row = @{
        uSuspFL = [BitConverter]::ToSingle($packet, 19 * 4)
        uSuspFR = [BitConverter]::ToSingle($packet, 20 * 4)
        uSuspRL = [BitConverter]::ToSingle($packet, 17 * 4)
        uSuspRR = [BitConverter]::ToSingle($packet, 18 * 4)
        uSpdFL  = [BitConverter]::ToSingle($packet, 23 * 4)
        uSpdFR  = [BitConverter]::ToSingle($packet, 24 * 4)
        uSpdRL  = [BitConverter]::ToSingle($packet, 21 * 4)
        uSpdRR  = [BitConverter]::ToSingle($packet, 22 * 4)
        uTmpFL  = [BitConverter]::ToSingle($packet, 53 * 4)
        uTmpFR  = [BitConverter]::ToSingle($packet, 54 * 4)
        uTmpRL  = [BitConverter]::ToSingle($packet, 51 * 4)
        uTmpRR  = [BitConverter]::ToSingle($packet, 52 * 4)
    }

    foreach ($so in $subOffsets) {
        try {
            $ptr = Read-Ptr ([IntPtr]($physics + $so))
            if ($ptr -lt 0x10000 -or $ptr -gt 0x7fffffffffff) { continue }
            $buf = Read-Bytes ([IntPtr]$ptr) $WINDOW
        } catch { continue }
        # sample 32 floats per sub-struct
        for ($f = 0; $f -lt 32; $f++) {
            $row["s{0:x4}_f{1}" -f $so, $f] = [BitConverter]::ToSingle($buf, $f * 4)
        }
    }
    [void]$rows.Add([pscustomobject]$row)
}

$client.Close()
[void][Dr2Mem]::CloseHandle($handle)

Write-Host "samples: $($rows.Count)"
if ($rows.Count -eq 0) { throw "no samples" }
Write-Host ""

$targets = @('uSuspFL','uSuspFR','uSuspRL','uSuspRR','uSpdFL','uSpdFR','uSpdRL','uSpdRR',
             'uTmpFL','uTmpFR','uTmpRL','uTmpRR')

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

$fields = $rows[0].PSObject.Properties.Name | Where-Object { $_ -like 's*_f*' }

foreach ($t in $targets) {
    $tv = $rows | ForEach-Object { $_.$t }
    if (($tv | Sort-Object -Unique).Count -lt 3) { Write-Host ("{0,-8} (constant)" -f $t); continue }
    $best = @()
    foreach ($f in $fields) {
        $fv = $rows | ForEach-Object { $_.$f }
        $c = Corr $tv $fv
        if ([math]::Abs($c) -gt 0.6) { $best += [pscustomobject]@{ field=$f; corr=$c } }
    }
    $top = $best | Sort-Object { [math]::Abs($_.corr) } -Descending | Select-Object -First 3
    if ($top) {
        Write-Host ("{0,-8} -> {1}" -f $t, (($top | ForEach-Object { "{0} r={1:N3}" -f $_.field, $_.corr }) -join '  '))
    } else {
        Write-Host ("{0,-8} -> (no |r|>0.6)" -f $t)
    }
}
