# Dumps the DR2 wheel sub-struct and compares against UDP suspension / brake-temp fields.
#
# Chain discovered by decompiling sub_140731220 (IDA Hex-Rays):
#   wheelPtr[i] = *(QWORD*)(*(vehicle+8) + 0x1530 + i*0x420)     i = 0..3
#   getters read floats at wheelPtr + 0x00,0x04,0x08,0x0C,0x10,0x14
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
} else {
    $proc = Get-Process -Id $GamePid -ErrorAction Stop
}

$imageBase = [IntPtr]$proc.Modules[0].BaseAddress
$handle = [Dr2Mem]::OpenProcess(0x0410, $false, $GamePid)
if ($handle -eq [IntPtr]::Zero) { throw "OpenProcess failed" }

function Read-Bytes([IntPtr]$addr, [int]$count) {
    $buf = New-Object byte[] $count
    $read = [IntPtr]::Zero
    if (-not [Dr2Mem]::ReadProcessMemory($handle, $addr, $buf, [IntPtr]$count, [ref]$read)) { throw "read failed at 0x$('{0:x}' -f $addr.ToInt64())" }
    return $buf
}
function Read-Ptr([IntPtr]$addr) { [BitConverter]::ToUInt64((Read-Bytes $addr 8), 0) }

function Find-Physics {
    $count = [BitConverter]::ToInt32((Read-Bytes ([IntPtr]($imageBase.ToInt64() + 0x201b930)) 4), 0)
    if ($count -lt 1 -or $count -gt 32) { return 0 }
    $entries = Read-Bytes ([IntPtr]($imageBase.ToInt64() + 0x201b7b0)) ($count * 8)
    $vtable = [UInt64]($imageBase.ToInt64() + 0x1400c30)
    $vehicle = [UInt64]0
    for ($i = 0; $i -lt $count; $i++) {
        $c = [BitConverter]::ToUInt64($entries, $i * 8)
        if ($c -lt 0x10000) { continue }
        if ((Read-Ptr ([IntPtr]$c)) -ne $vtable) { continue }
        if ([BitConverter]::ToInt32((Read-Bytes ([IntPtr]($c + 0xd48)) 4), 0) -ne 0) { continue }
        if ($vehicle -ne 0) { return 0 }
        $vehicle = $c
    }
    if ($vehicle -eq 0) { return 0 }
    return [UInt64](Read-Ptr ([IntPtr]($vehicle + 8)))
}

$client = New-Object System.Net.Sockets.UdpClient($UdpPort)
$client.Client.ReceiveTimeout = 1000
$ep = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)

$physics = [UInt64]0
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$rows = New-Object System.Collections.ArrayList

Write-Host "capturing wheel struct + UDP for $Seconds s ..."

while ($sw.Elapsed.TotalSeconds -lt $Seconds) {
    try { $packet = $client.Receive([ref]$ep) } catch { continue }
    if ($packet.Length -lt 264) { continue }

    if ($physics -eq 0) { $physics = Find-Physics; if ($physics -eq 0) { continue } }

    # Resolve the four wheel pointers each sample (they can move on stage reload).
    $wheelPtrs = @()
    $ok = $true
    for ($i = 0; $i -lt 4; $i++) {
        $slot = [IntPtr]($physics + 0x1530 + $i * 0x420)
        try { $p = Read-Ptr $slot } catch { $ok = $false; break }
        if ($p -lt 0x10000 -or $p -gt 0x7fffffffffff) { $ok = $false; break }
        $wheelPtrs += $p
    }
    if (-not $ok) { $physics = 0; continue }

    $row = @{
        udpSuspFL = [BitConverter]::ToSingle($packet, 19 * 4)
        udpSuspFR = [BitConverter]::ToSingle($packet, 20 * 4)
        udpSuspRL = [BitConverter]::ToSingle($packet, 17 * 4)
        udpSuspRR = [BitConverter]::ToSingle($packet, 18 * 4)
        udpSuspSpFL = [BitConverter]::ToSingle($packet, 23 * 4)
        udpSuspSpFR = [BitConverter]::ToSingle($packet, 24 * 4)
        udpSuspSpRL = [BitConverter]::ToSingle($packet, 21 * 4)
        udpSuspSpRR = [BitConverter]::ToSingle($packet, 22 * 4)
        udpTempFL = [BitConverter]::ToSingle($packet, 53 * 4)
        udpTempFR = [BitConverter]::ToSingle($packet, 54 * 4)
        udpTempRL = [BitConverter]::ToSingle($packet, 51 * 4)
        udpTempRR = [BitConverter]::ToSingle($packet, 52 * 4)
        udpSpeedFL = [BitConverter]::ToSingle($packet, 27 * 4) * 3.6
        udpSpeedFR = [BitConverter]::ToSingle($packet, 28 * 4) * 3.6
        udpSpeedRL = [BitConverter]::ToSingle($packet, 25 * 4) * 3.6
        udpSpeedRR = [BitConverter]::ToSingle($packet, 26 * 4) * 3.6
    }

    for ($i = 0; $i -lt 4; $i++) {
        try { $w = Read-Bytes ([IntPtr]$wheelPtrs[$i]) 0x20 } catch { continue }
        for ($f = 0; $f -lt 8; $f++) {
            $row["w${i}_f$f"] = [BitConverter]::ToSingle($w, $f * 4)
        }
    }

    [void]$rows.Add([pscustomobject]$row)
}

$client.Close()
[void][Dr2Mem]::CloseHandle($handle)

Write-Host "samples: $($rows.Count)"
if ($rows.Count -eq 0) { throw "no samples" }
Write-Host ""

# For each UDP target, find which wheel-field correlates best.
$targets = @('udpSuspFL','udpSuspFR','udpSuspRL','udpSuspRR',
             'udpSuspSpFL','udpSuspSpFR','udpSuspSpRL','udpSuspSpRR',
             'udpTempFL','udpTempFR','udpTempRL','udpTempRR',
             'udpSpeedFL','udpSpeedFR','udpSpeedRL','udpSpeedRR')

function Corr($a, $b) {
    $n = $a.Count
    $ma = ($a | Measure-Object -Average).Average
    $mb = ($b | Measure-Object -Average).Average
    $num = 0.0; $da = 0.0; $db = 0.0
    for ($i = 0; $i -lt $n; $i++) {
        $x = $a[$i] - $ma; $y = $b[$i] - $mb
        $num += $x * $y; $da += $x * $x; $db += $y * $y
    }
    if ($da -le 0 -or $db -le 0) { return 0 }
    return $num / [math]::Sqrt($da * $db)
}

$fields = @()
for ($i = 0; $i -lt 4; $i++) { for ($f = 0; $f -lt 8; $f++) { $fields += "w${i}_f$f" } }

foreach ($t in $targets) {
    $tv = $rows | ForEach-Object { $_.$t }
    if (($tv | Sort-Object -Unique).Count -lt 3) {
        Write-Host ("{0,-12} (constant {1:N2})" -f $t, ($tv | Select-Object -First 1))
        continue
    }
    $best = @()
    foreach ($f in $fields) {
        $fv = $rows | ForEach-Object { $_.$f }
        $c = Corr $tv $fv
        $best += [pscustomobject]@{ field = $f; corr = $c }
    }
    $top = $best | Sort-Object { [math]::Abs($_.corr) } -Descending | Select-Object -First 2
    Write-Host ("{0,-12} -> {1}" -f $t, (($top | ForEach-Object { "{0} r={1:N3}" -f $_.field, $_.corr }) -join '   '))
}
