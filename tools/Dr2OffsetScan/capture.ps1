# Read-only capture of the DR2 physics struct while the game streams UDP.
#
# Runs in-process because child processes are denied process enumeration and
# PROCESS_QUERY_INFORMATION in this environment.
#
# Usage:
#   .\capture.ps1 -Seconds 90 -Out C:\Users\Andy\lab\dr2-scan.ndjson

param(
    [int] $Seconds = 60,
    [string] $Out = "C:\Users\Andy\lab\dr2-scan.ndjson",
    [int] $GamePid = 0,
    [int] $WindowSize = 0x3000,
    [int] $UdpPort = 59996,
    [switch] $CompareStageDistance
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Core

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
    $proc = Get-Process -Id $GamePid -ErrorAction SilentlyContinue
    if (-not $proc) { throw "pid $GamePid not found" }
}

$module = $proc.MainModule
if ($CompareStageDistance) {
    $exeHash = (Get-FileHash -LiteralPath $module.FileName -Algorithm SHA256).Hash
    if ($exeHash -ne 'C119F509FC315D8168AA7AAA5D0A1EE8E3570C7220BD6CBB2D337D6725D73442') {
        throw 'Unsupported DR2 build for the stage-distance comparison.'
    }
}
$imageBase = [IntPtr]$module.BaseAddress
$handle = [Dr2Mem]::OpenProcess(0x0410, $false, $GamePid)
if ($handle -eq [IntPtr]::Zero) { throw "OpenProcess failed: $([Runtime.InteropServices.Marshal]::GetLastWin32Error())" }

Write-Host "pid        : $GamePid"
Write-Host "imageBase  : 0x$('{0:x}' -f $imageBase.ToInt64())"
Write-Host "window     : 0x$('{0:x}' -f $WindowSize) bytes"
Write-Host "duration   : $Seconds s"
Write-Host "output     : $Out"
Write-Host ""

function Read-Bytes([IntPtr]$addr, [int]$count) {
    $buf = New-Object byte[] $count
    $read = [IntPtr]::Zero
    if (-not [Dr2Mem]::ReadProcessMemory($handle, $addr, $buf, [IntPtr]$count, [ref]$read)) {
        throw "read failed at 0x$('{0:x}' -f $addr.ToInt64())"
    }
    if ($read.ToInt64() -ne $count) { throw "short read" }
    return $buf
}

function Read-Ptr([IntPtr]$addr) { [BitConverter]::ToUInt64((Read-Bytes $addr 8), 0) }

# --- Locate the local vehicle exactly as Dr2VehicleMemory.Read does ---
function Find-Vehicle {
    # Vehicle wrapper array + count are at fixed RVAs from the supported build.
    $countAddr  = [IntPtr]($imageBase.ToInt64() + 0x201b930)
    $arrayAddr  = [IntPtr]($imageBase.ToInt64() + 0x201b7b0)
    $vtableAddr = [UInt64]($imageBase.ToInt64() + 0x1400c30)

    $count = [BitConverter]::ToInt32((Read-Bytes $countAddr 4), 0)
    if ($count -lt 1 -or $count -gt 32) { return $null }

    $entries = Read-Bytes $arrayAddr ($count * 8)
    $vehicle = [UInt64]0
    for ($i = 0; $i -lt $count; $i++) {
        $candidate = [BitConverter]::ToUInt64($entries, $i * 8)
        if ($candidate -lt 0x10000) { continue }
        $vt = Read-Ptr ([IntPtr]$candidate)
        if ($vt -ne $vtableAddr) { continue }
        # mode 0 = local player; 1 includes ghost/prediction vehicles
        $mode = [BitConverter]::ToInt32((Read-Bytes ([IntPtr]($candidate + 0xd48)) 4), 0)
        if ($mode -ne 0) { continue }
        if ($vehicle -ne 0) { return $null }   # ambiguous
        $vehicle = $candidate
    }
    if ($vehicle -eq 0) { return $null }

    return $vehicle
}

# The UDP exporter matches the descriptor to the same vehicle pointer.
function Read-StageDistance([UInt64]$vehicle) {
    $track = Read-Ptr ([IntPtr]($imageBase.ToInt64() + 0x1588800))
    if ($track -eq 0) { return $null }
    $begin = Read-Ptr ([IntPtr]($track + 656))
    $end = Read-Ptr ([IntPtr]($track + 664))
    if ($begin -eq 0 -or $end -lt $begin -or ($end - $begin) % 8 -ne 0 -or $end - $begin -gt 4096) {
        return $null
    }
    $distance = $null
    for ($address = $begin; $address -lt $end; $address += 8) {
        $entry = Read-Ptr ([IntPtr]$address)
        if ($entry -eq 0) { continue }
        $owner = Read-Ptr ([IntPtr]($entry + 288))
        if ($owner -eq 0 -or (Read-Ptr ([IntPtr]($owner + 48))) -ne $vehicle) { continue }
        $reference = Read-Ptr ([IntPtr]($entry + 24))
        if ($reference -eq 0) { continue }
        $current = Read-Bytes ([IntPtr]($entry + 124)) 12
        $origin = Read-Bytes ([IntPtr]($reference + 128)) 12
        $length = [BitConverter]::ToSingle($current, 0)
        $position = [BitConverter]::ToSingle($current, 8)
        $start = [BitConverter]::ToSingle($origin, 8)
        if ([single]::IsNaN($length) -or [single]::IsInfinity($length) -or $length -le 0 -or
            [single]::IsNaN($position) -or [single]::IsInfinity($position) -or
            [single]::IsNaN($start) -or [single]::IsInfinity($start) -or
            $length -ne [BitConverter]::ToSingle($origin, 0) -or
            $current[4] -ne $origin[4] -or $current[5] -ne $origin[5] -or $current[6] -ne $origin[6]) {
            continue
        }
        $delta = [single]($position - $start)
        if ($current[5] -eq 0) { $delta = -$delta }
        if ($current[4] -eq 0) {
            $distance = [Math]::Max([Math]::Min($delta, $length), -$length)
        } else {
            $distance = $delta % $length
            if ($distance -lt 0) { $distance += $length }
            if ($distance -eq 0 -and $delta -gt 0) { $distance = $length }
        }
    }
    if ((Read-Ptr ([IntPtr]($imageBase.ToInt64() + 0x1588800))) -ne $track) { return $null }
    return $distance
}

# --- Listen for UDP ground truth ---
$client = New-Object System.Net.Sockets.UdpClient($UdpPort)
$client.Client.ReceiveTimeout = 1000
$endpoint = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)

Write-Host "listening on UDP $UdpPort ..."
$writer = New-Object System.IO.StreamWriter($Out, $false)
$writer.AutoFlush = $true

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$physics = [UInt64]0
$vehicle = [UInt64]0
$samples = 0
$lastPhysicsCheck = 0
$idleMaxSeen = @()

try {
    while ($sw.Elapsed.TotalSeconds -lt $Seconds) {
        try {
            $packet = $client.Receive([ref]$endpoint)
        } catch {
            continue
        }
        if ($packet.Length -lt 264) { continue }

        # Refresh physics pointer periodically (changes on stage reload).
        if ($physics -eq 0 -or ($sw.Elapsed.TotalMilliseconds - $lastPhysicsCheck) -gt 2000) {
            $lastPhysicsCheck = $sw.Elapsed.TotalMilliseconds
            $physics = 0
            try {
                $vehicle = Find-Vehicle
                if ($vehicle) { $physics = Read-Ptr ([IntPtr]($vehicle + 8)) }
            } catch {
                continue
            }
        }
        if ($physics -eq 0) { continue }

        try {
            $dump = Read-Bytes ([IntPtr]$physics) $WindowSize
        } catch {
            $physics = 0
            continue
        }

        # DR2 extra-data-3 packet: 66 floats, 264 bytes. Offsets per Codies format.
        $f = New-Object single[] 66
        [Buffer]::BlockCopy($packet, 0, $f, 0, 264)

        # Field offsets copied from DirtGameDataReader.ParsePacket so the ground truth
        # matches what the app actually consumes. (float index << 2 = byte offset)
        $row = [ordered]@{
            t = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
            physics = $physics
            udp = [ordered]@{
                speed            = [BitConverter]::ToSingle($packet, 28) * 3.6      # m/s -> km/h
                rpm              = [BitConverter]::ToSingle($packet, 37 * 4) * 10
                gear             = [BitConverter]::ToSingle($packet, 33 * 4)
                throttle         = [BitConverter]::ToSingle($packet, 29 * 4)
                brake            = [BitConverter]::ToSingle($packet, 31 * 4)
                clutch           = [BitConverter]::ToSingle($packet, 32 * 4)
                steering         = [BitConverter]::ToSingle($packet, 30 * 4)
                gLong            = [BitConverter]::ToSingle($packet, 35 * 4)
                gLat             = [BitConverter]::ToSingle($packet, 34 * 4)
                speedFrontLeft   = [BitConverter]::ToSingle($packet, 27 * 4) * 3.6
                speedFrontRight  = [BitConverter]::ToSingle($packet, 28 * 4) * 3.6
                speedRearLeft    = [BitConverter]::ToSingle($packet, 25 * 4) * 3.6
                speedRearRight   = [BitConverter]::ToSingle($packet, 26 * 4) * 3.6
                posX             = [BitConverter]::ToSingle($packet, 16)
                posY             = [BitConverter]::ToSingle($packet, 20)
                posZ             = [BitConverter]::ToSingle($packet, 24)
                lapDistance      = [BitConverter]::ToSingle($packet, 8)
                completionRate   = [BitConverter]::ToSingle($packet, 12)
                suspRearLeft     = [BitConverter]::ToSingle($packet, 17 * 4)
                suspRearRight    = [BitConverter]::ToSingle($packet, 18 * 4)
                suspFrontLeft    = [BitConverter]::ToSingle($packet, 19 * 4)
                suspFrontRight   = [BitConverter]::ToSingle($packet, 20 * 4)
                suspSpeedRearLeft  = [BitConverter]::ToSingle($packet, 21 * 4)
                suspSpeedRearRight = [BitConverter]::ToSingle($packet, 22 * 4)
                suspSpeedFrontLeft = [BitConverter]::ToSingle($packet, 23 * 4)
                suspSpeedFrontRight= [BitConverter]::ToSingle($packet, 24 * 4)
                brakeTempRearLeft  = [BitConverter]::ToSingle($packet, 51 * 4)
                brakeTempRearRight = [BitConverter]::ToSingle($packet, 52 * 4)
                brakeTempFrontLeft = [BitConverter]::ToSingle($packet, 53 * 4)
                brakeTempFrontRight= [BitConverter]::ToSingle($packet, 54 * 4)
            }
            mem = [Convert]::ToBase64String($dump)
        }
        if ($CompareStageDistance) {
            $row.udp['stageTime'] = $f[1]
            $row.udp['trackLength'] = $f[61]
            $row['stageDistanceMemory'] = $null
            try {
                $row['stageDistanceMemory'] = Read-StageDistance $vehicle
            } catch {
                # A disappearing stage can invalidate the descriptor mid-sample.
            }
        }

        $writer.WriteLine(($row | ConvertTo-Json -Compress -Depth 5))
        $samples++

        if ($samples % 100 -eq 0) {
            Write-Host ("  {0} samples  physics=0x{1:x}  {2:N0}s" -f $samples, $physics, $sw.Elapsed.TotalSeconds)
        }
    }
}
finally {
    $writer.Close()
    $client.Close()
    [void][Dr2Mem]::CloseHandle($handle)
}

Write-Host ""
if ($samples -eq 0) {
    Write-Host "No samples. Is the game on track and UDP reaching port $UdpPort?" -ForegroundColor Yellow
} else {
    Write-Host ("Captured {0} samples in {1:N0}s -> {2}" -f $samples, $sw.Elapsed.TotalSeconds, $Out) -ForegroundColor Green
}


