# Live side-by-side validator: reads telemetry from MEMORY ONLY and diffs it against
# UDP ground truth in real time. This is the proof that UDP can be dropped.
#
# Read-only. Requires the game on track with UDP streaming (used only as the reference).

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

# Verified offsets (value-matched, cross-validated across four captures).
$OFF = @{
    Speed = 0x2508; Rpm = 0x13d8; Gear = 0x1448; Throttle = 0x0388
    Brake = 0x134c; Clutch = 0x0398; Steering = 0x0380; Pos = 0x02d0
    WheelFL = 0x1888; WheelFR = 0x1ca8; WheelRL = 0x20c8; WheelRR = 0x24e8
}

function Read-Bytes([IntPtr]$addr, [int]$count) {
    $buf = New-Object byte[] $count
    $read = [IntPtr]::Zero
    if (-not [Dr2Mem]::ReadProcessMemory($handle, $addr, $buf, [IntPtr]$count, [ref]$read)) { throw "read failed" }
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

# Accumulators for max absolute error per field.
$err = @{}
$n = 0

Write-Host "comparing MEMORY vs UDP for $Seconds s ..."
Write-Host ""

while ($sw.Elapsed.TotalSeconds -lt $Seconds) {
    try { $packet = $client.Receive([ref]$ep) } catch { continue }
    if ($packet.Length -lt 264) { continue }

    if ($physics -eq 0) {
        $physics = Find-Physics
        if ($physics -eq 0) { continue }
    }

    try { $win = Read-Bytes ([IntPtr]$physics) 0x2600 } catch { $physics = 0; continue }

    # --- memory-derived values ---
    $mSpeed = [BitConverter]::ToSingle($win, $OFF.Speed) * 3.6
    $mRpm = [BitConverter]::ToSingle($win, $OFF.Rpm) * 10
    $mGear = [BitConverter]::ToInt32($win, $OFF.Gear)
    $mThr = [BitConverter]::ToSingle($win, $OFF.Throttle)
    $mBrk = [BitConverter]::ToSingle($win, $OFF.Brake)
    $mClu = [BitConverter]::ToSingle($win, $OFF.Clutch)
    $mSteer = [BitConverter]::ToSingle($win, $OFF.Steering)
    $mPosX = [BitConverter]::ToSingle($win, $OFF.Pos)
    $mPosY = [BitConverter]::ToSingle($win, $OFF.Pos + 4)
    $mPosZ = [BitConverter]::ToSingle($win, $OFF.Pos + 8)
    $mFL = [BitConverter]::ToSingle($win, $OFF.WheelFL) * 3.6
    $mFR = [BitConverter]::ToSingle($win, $OFF.WheelFR) * 3.6
    $mRL = [BitConverter]::ToSingle($win, $OFF.WheelRL) * 3.6
    $mRR = [BitConverter]::ToSingle($win, $OFF.WheelRR) * 3.6

    # --- UDP reference ---
    $uSpeed = [BitConverter]::ToSingle($packet, 28) * 3.6
    $uRpm = [BitConverter]::ToSingle($packet, 37 * 4) * 10
    $uGear = [BitConverter]::ToSingle($packet, 33 * 4)
    $uThr = [BitConverter]::ToSingle($packet, 29 * 4)
    $uBrk = [BitConverter]::ToSingle($packet, 31 * 4)
    $uClu = [BitConverter]::ToSingle($packet, 32 * 4)
    $uSteer = [BitConverter]::ToSingle($packet, 30 * 4)
    $uPosX = [BitConverter]::ToSingle($packet, 16)
    $uPosY = [BitConverter]::ToSingle($packet, 20)
    $uPosZ = [BitConverter]::ToSingle($packet, 24)
    $uFL = [BitConverter]::ToSingle($packet, 27 * 4) * 3.6
    $uFR = [BitConverter]::ToSingle($packet, 28 * 4) * 3.6
    $uRL = [BitConverter]::ToSingle($packet, 25 * 4) * 3.6
    $uRR = [BitConverter]::ToSingle($packet, 26 * 4) * 3.6

    $pairs = @{
        speed = @($mSpeed, $uSpeed); rpm = @($mRpm, $uRpm); gear = @($mGear, $uGear)
        throttle = @($mThr, $uThr); brake = @($mBrk, $uBrk); clutch = @($mClu, $uClu)
        steering = @($mSteer, $uSteer)
        posX = @($mPosX, $uPosX); posY = @($mPosY, $uPosY); posZ = @($mPosZ, $uPosZ)
        wheelFL = @($mFL, $uFL); wheelFR = @($mFR, $uFR)
        wheelRL = @($mRL, $uRL); wheelRR = @($mRR, $uRR)
    }

    foreach ($k in $pairs.Keys) {
        $d = [math]::Abs($pairs[$k][0] - $pairs[$k][1])
        if (-not $err.ContainsKey($k)) { $err[$k] = @{ max = 0.0; sum = 0.0 } }
        if ($d -gt $err[$k].max) { $err[$k].max = $d }
        $err[$k].sum += $d
    }
    $n++
}

$client.Close()
[void][Dr2Mem]::CloseHandle($handle)

Write-Host "samples compared: $n"
Write-Host ""
if ($n -eq 0) { throw "no samples - is the game on track with UDP enabled?" }

Write-Host ("{0,-10} {1,12} {2,12}" -f 'field', 'max |diff|', 'mean |diff|')
Write-Host ("{0,-10} {1,12} {2,12}" -f '-----', '----------', '-----------')
foreach ($k in ($err.Keys | Sort-Object)) {
    Write-Host ("{0,-10} {1,12:N4} {2,12:N4}" -f $k, $err[$k].max, ($err[$k].sum / $n))
}
Write-Host ""
Write-Host "A memory-only reader is viable when every field's max |diff| is ~0."
