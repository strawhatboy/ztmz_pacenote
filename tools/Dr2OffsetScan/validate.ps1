# Validates candidate physics offsets against live UDP by comparing values and units.
# Read-only. Requires the game running on track with UDP streaming.

param(
    [int] $GamePid = 0,
    [int] $Seconds = 20,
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

# Candidate offsets discovered by Dr2OffsetScan, plus neighbours for disambiguation.
$candidates = [ordered]@{
    speed_2508      = 0x2508
    speed_00a4      = 0x00a4
    rpm_13d8        = 0x13d8
    gear_1448       = 0x1448
    throttle_1344   = 0x1344
    brake_134c      = 0x134c
    clutch_0398     = 0x0398
    clutch_039c     = 0x039c
    clutch_0454     = 0x0454
    steer_0380      = 0x0380
    steer_03a0      = 0x03a0
    posX_02d0       = 0x02d0
    posY_02d4       = 0x02d4
    posZ_02d8       = 0x02d8
    lapDist_2c98    = 0x2c98
    lapDist_2c9c    = 0x2c9c
    lapDist_2ca4    = 0x2ca4
    wheel_1dc4      = 0x1dc4
    wheel_20c8      = 0x20c8
    wheel_21e4      = 0x21e4
    wheel_24e8      = 0x24e8
    wheel_1584      = 0x1584
    wheel_1888      = 0x1888
    wheel_19a4      = 0x19a4
    wheel_1ca8      = 0x1ca8
    gLong_19e4      = 0x19e4
    gLat_19e8       = 0x19e8
}

$client = New-Object System.Net.Sockets.UdpClient($UdpPort)
$client.Client.ReceiveTimeout = 1000
$ep = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)

$physics = [UInt64]0
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$rows = New-Object System.Collections.ArrayList

Write-Host "listening on UDP $UdpPort ..."
while ($sw.Elapsed.TotalSeconds -lt $Seconds) {
    try { $packet = $client.Receive([ref]$ep) } catch { continue }
    if ($packet.Length -lt 264) { continue }

    if ($physics -eq 0) {
        $physics = Find-Physics
        if ($physics -eq 0) { continue }
    }

    try { $window = Read-Bytes ([IntPtr]$physics) 0x3000 } catch { $physics = 0; continue }

    $row = @{
        udpSpeed  = [BitConverter]::ToSingle($packet, 28) * 3.6
        udpGear   = [BitConverter]::ToSingle($packet, 33 * 4)
        udpRpm    = [BitConverter]::ToSingle($packet, 37 * 4) * 10
        udpLap    = [BitConverter]::ToSingle($packet, 8)
        udpPosX   = [BitConverter]::ToSingle($packet, 16)
        udpPosY   = [BitConverter]::ToSingle($packet, 20)
        udpPosZ   = [BitConverter]::ToSingle($packet, 24)
        udpThr    = [BitConverter]::ToSingle($packet, 29 * 4)
        udpBrk    = [BitConverter]::ToSingle($packet, 31 * 4)
    }
    foreach ($k in $candidates.Keys) {
        $row[$k] = [BitConverter]::ToSingle($window, $candidates[$k])
    }
    [void]$rows.Add([pscustomobject]$row)
}

$client.Close()
[void][Dr2Mem]::CloseHandle($handle)

Write-Host "samples: $($rows.Count)"
if ($rows.Count -eq 0) { throw "no samples" }
Write-Host ""

# Compare each candidate against the UDP value it should equal.
function Show([string]$label, [string]$udpField, [string[]]$cands, [double]$scale = 1.0) {
    $udpVals = $rows | ForEach-Object { $_.$udpField }
    $udpMean = ($udpVals | Measure-Object -Average).Average
    Write-Host ("{0}  (UDP mean {1:N3})" -f $label, $udpMean)
    foreach ($c in $cands) {
        $vals = $rows | ForEach-Object { $_.$c * $scale }
        $mean = ($vals | Measure-Object -Average).Average
        $maxDiff = 0.0
        for ($i = 0; $i -lt $rows.Count; $i++) {
            $d = [math]::Abs($vals[$i] - $udpVals[$i])
            if ($d -gt $maxDiff) { $maxDiff = $d }
        }
        Write-Host ("   {0,-16} mean {1,12:N3}   max|diff| {2,12:N3}" -f $c, $mean, $maxDiff)
    }
    Write-Host ""
}

Show "SPEED (km/h)" "udpSpeed" @('speed_2508','speed_00a4')
Show "SPEED as m/s" "udpSpeed" @('speed_2508','speed_00a4') 0.2777778
Show "RPM" "udpRpm" @('rpm_13d8')
Show "GEAR" "udpGear" @('gear_1448')
Show "THROTTLE" "udpThr" @('throttle_1344')
Show "BRAKE" "udpBrk" @('brake_134c')
Show "LAPDIST" "udpLap" @('lapDist_2c98','lapDist_2c9c','lapDist_2ca4')
Show "POSX" "udpPosX" @('posX_02d0')
Show "POSY" "udpPosY" @('posY_02d4')
Show "POSZ" "udpPosZ" @('posZ_02d8')

Write-Host "WHEEL SPEED clusters (values should differ slightly per corner):"
foreach ($c in @('wheel_1dc4','wheel_20c8','wheel_21e4','wheel_24e8','wheel_1584','wheel_1888','wheel_19a4','wheel_1ca8')) {
    $vals = $rows | ForEach-Object { $_.$c }
    $mean = ($vals | Measure-Object -Average).Average
    $distinct = ($vals | ForEach-Object { [math]::Round($_, 2) } | Sort-Object -Unique).Count
    Write-Host ("   {0,-16} mean {1,10:N3}  distinct {2}" -f $c, $mean, $distinct)
}
