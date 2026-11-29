param([Parameter(Mandatory = $true)][string]$BuildDirectory,
    [ValidateSet('x64', 'x86')][string]$Architecture = 'x64',
    [string]$CMakePath = $env:ZTMZ_CMAKE_PATH)
$ErrorActionPreference = 'Stop'
try {
$source = Join-Path $PSScriptRoot '../src/ZTMZ.PacenoteTool.NativeDashboard'
$BuildDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BuildDirectory)
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio 2022 C++ tools and CMake are required to build the native dashboard.' }
$installation = & $vswhere -latest -products '*' -version '[17.0,18.0)' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$installation) { throw 'Install Visual Studio 2022 Desktop development with C++ (including Windows SDK and CMake).' }
$cmake = $CMakePath
if ($cmake) {
    if (!(Test-Path -LiteralPath $cmake -PathType Leaf)) { throw "CMake executable does not exist: $cmake" }
} else {
    $onPath = Get-Command cmake.exe -CommandType Application -ErrorAction SilentlyContinue
    $candidates = @(
        (Join-Path $installation 'Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe')
        $(if ($onPath) { $onPath.Source })
        (Join-Path $env:ProgramFiles 'CMake/bin/cmake.exe')
        (Join-Path $PSScriptRoot 'native-dashboard/tools/cmake/bin/cmake.exe')
    )
    $cmake = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
    if (!$cmake) {
        throw 'CMake 3.24+ was not found. Install Visual Studio C++ CMake tools, add CMake to PATH, or set ZTMZ_CMAKE_PATH to cmake.exe. A portable copy can also be placed at build/native-dashboard/tools/cmake/bin/cmake.exe.'
    }
}
$cmakeVersion = & $cmake --version
if ($LASTEXITCODE -ne 0 -or ($cmakeVersion -join ' ') -notmatch 'cmake version (\d+\.\d+\.\d+)') {
    throw "Cannot read CMake version from $cmake."
}
if ([version]$Matches[1] -lt [version]'3.24.0') { throw "CMake 3.24+ is required; found $($Matches[1]) at $cmake." }
Write-Host "Using CMake: $cmake"
# Both hosts share this incremental build tree; never run competing CMake builds.
$sha = [Security.Cryptography.SHA256]::Create()
try { $key = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($BuildDirectory.ToLowerInvariant()))).Replace('-', '') }
finally { $sha.Dispose() }
$mutex = New-Object Threading.Mutex($false, "Local\ZtmzNativeDashboard-$key")
$held = $false
try {
    try { $held = $mutex.WaitOne([TimeSpan]::FromMinutes(10)) }
    catch [Threading.AbandonedMutexException] { $held = $true }
    if (!$held) { throw 'Timed out waiting for the other native dashboard build.' }
    # Release /MT also for Debug hosts: no debug CRT or separately installed VC runtime.
    # The x64 viewer also supplies the NativeAOT standalone overlay window.
    Write-Host "Building native dashboard $Architecture (auto: DX9, DX10, DX11, DX12, Vulkan; incremental Release)..."
    $cmakeArchitecture = if ($Architecture -eq 'x86') { 'Win32' } else { 'x64' }
    & $cmake -S $source -B $BuildDirectory -C (Join-Path $source 'cmake/DesktopBackends.cmake') -G 'Visual Studio 17 2022' -A $cmakeArchitecture "-DCMAKE_GENERATOR_INSTANCE=$installation" '-DBUILD_TESTING=OFF' '-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded'
    if ($LASTEXITCODE -ne 0) { throw 'Native dashboard CMake configuration failed.' }
    $targets = @('ztmz_dashboard_overlay')
    if ($Architecture -eq 'x64') { $targets += 'ztmz_dashboard_viewer' }
    & $cmake --build $BuildDirectory --config Release --target $targets --parallel 4
    if ($LASTEXITCODE -ne 0) { throw 'Native dashboard compilation failed.' }
    $dll = Join-Path $BuildDirectory 'Release/ztmz_dashboard_overlay.dll'
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($dll)
    if ($version.FileVersion -ne '1.0.0.0' -or $version.ProductName -ne 'ZTMZ Native Dashboard') {
        throw 'The native build did not produce the expected production overlay DLL.'
    }
} finally {
    if ($held) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
} catch {
    # MSBuild's terminal logger otherwise often shows only MSB3073 / exit code 1.
    Write-Host "error : Native dashboard build failed: $($_.Exception.Message)"
    exit 1
}
