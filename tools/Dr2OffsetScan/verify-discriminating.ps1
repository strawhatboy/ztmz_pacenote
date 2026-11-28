# Targeted verification: does a candidate float distinguish the four brake temps?
#
# A genuine brake-temperature field must track ONE wheel. If a float correlates
# equally with FL, FR, RL and RR, it is a shared monotonic quantity (session time,
# ambient temperature, etc.) and the correlation is spurious.
#
# Read-only.

param(
    [int] $GamePid = 0,
    [int] $Seconds = 60,
    [int] $UdpPort = 59996,
    [int] $VehicleWindow = 0x2000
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

$count = [BitConverter]::ToInt32((Read-Bytes ([IntPtr]($imageBase.ToInt64() + 0x201b930)) 4), 0)
if ($count -lt 1 -or $count -gt 32) { throw "no vehicle array" }
$entries = Read-Bytes ([IntPtr]($imageBase.ToInt64() + 0x201b7b0)) ($count * 8)
$vt = [UInt64]($imageBase.ToInt64() + 0x1400c30)
$vehicle = [UInt64]0
for ($i = 0; $i -lt $count; $i++) {
    $c = [BitConverter]::ToUInt64($entries, $i * 8)
    if ($c -lt 0x10000) { continue }
    if ((Read-Ptr ([IntPtr]$c)) -ne $vt) { continue }
    if ([BitConverter]::ToInt32((Read-Bytes ([IntPtr]($c + 0xd48)) 4), 0) -ne 0) { continue }
    if ($vehicle -ne 0) { throw "ambiguous vehicle" }
    $vehicle = $c
}
if ($vehicle -eq 0) { throw "no vehicle" }

$client = New-Object System.Net.Sockets.UdpClient($UdpPort)
$client.Client.ReceiveTimeout = 1000
$ep = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)

$rows = New-Object System.Collections.ArrayList
$sw = [System.Diagnostics.Stopwatch]::StartNew()
Write-Host "vehicle=0x$('{0:x}' -f $vehicle)  capturing $Seconds s ..."

while ($sw.Elapsed.TotalSeconds -lt $Seconds) {
    try { $packet = $client.Receive([ref]$ep) } catch { continue }
    if ($packet.Length -lt 264) { continue }

    $row = @{
        t = $sw.Elapsed.TotalSeconds
        fl = [BitConverter]::ToSingle($packet, 53 * 4)
        fr = [BitConverter]::ToSingle($packet, 54 * 4)
        rl = [BitConverter]::ToSingle($packet, 51 * 4)
        rr = [BitConverter]::ToSingle($packet, 52 * 4)
    }
    try {
        $vbuf = Read-Bytes ([IntPtr]$vehicle) $VehicleWindow
        for ($f = 0; $f -lt ($VehicleWindow / 4); $f++) {
            $row["v$f"] = [BitConverter]::ToSingle($vbuf, $f * 4)
        }
    } catch { continue }
    [void]$rows.Add([pscustomobject]$row)
}

$client.Close()
[void][Dr2Mem]::CloseHandle($handle)

Write-Host "samples: $($rows.Count)"
if ($rows.Count -lt 100) { throw "too few samples ($($rows.Count)) - needs >=100 for trustworthy correlation" }
Write-Host ""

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

$temps = @{
    FL = ($rows | ForEach-Object { $_.fl })
    FR = ($rows | ForEach-Object { $_.fr })
    RL = ($rows | ForEach-Object { $_.rl })
    RR = ($rows | ForEach-Object { $_.rr })
}

Write-Host "=== discriminating test ==="
Write-Host "A real per-wheel temp must correlate strongly with ONE wheel only."
Write-Host ""

$cands = $rows[0].PSObject.Properties.Name | Where-Object { $_ -match '^v\d+$' }
$results = @()
foreach ($c in $cands) {
    $cv = $rows | ForEach-Object { $_.$c }
    if (($cv | Sort-Object -Unique).Count -lt 10) { continue }
    $cFL = Corr $temps.FL $cv
    $cFR = Corr $temps.FR $cv
    $cRL = Corr $temps.RL $cv
    $cRR = Corr $temps.RR $cv
    $best = [math]::Max([math]::Max([math]::Abs($cFL), [math]::Abs($cFR)), [math]::Max([math]::Abs($cRL), [math]::Abs($cRR)))
    $worst = [math]::Min([math]::Min([math]::Abs($cFL), [math]::Abs($cFR)), [math]::Min([math]::Abs($cRL), [math]::Abs($cRR)))
    # A genuine per-wheel field has high best and LOW worst (it discriminates).
    if ($best -gt 0.85) {
        $results += [pscustomobject]@{
            field = $c
            FL = [math]::Round($cFL,3); FR = [math]::Round($cFR,3)
            RL = [math]::Round($cRL,3); RR = [math]::Round($cRR,3)
            spread = [math]::Round($best - $worst, 3)
        }
    }
}

if ($results.Count -eq 0) {
    Write-Host "No float in the vehicle object correlates >0.85 with any brake temp."
    Write-Host "Brake temperatures are NOT in the vehicle object's first $VehicleWindow bytes."
} else {
    $results | Sort-Object spread -Descending | Select-Object -First 12 | Format-Table -AutoSize
    Write-Host ""
    Write-Host "spread = best-correlation minus worst. A discriminating per-wheel field has spread > 0.3."
    $disc = $results | Where-Object { $_.spread -gt 0.3 }
    if ($disc) {
        Write-Host "DISCRIMINATING CANDIDATES:" -ForegroundColor Green
        $disc | Sort-Object spread -Descending | Format-Table -AutoSize
    } else {
        Write-Host "None discriminate - all are shared monotonic quantities, not per-wheel temps." -ForegroundColor Yellow
    }
}
