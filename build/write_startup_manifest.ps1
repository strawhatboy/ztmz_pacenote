param([Parameter(Mandatory = $true)][string]$DestinationRoot, [switch]$Avalonia, [switch]$NativeAot)
$ErrorActionPreference = 'Stop'
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DestinationRoot)
$appName = if ($Avalonia) { 'com.ztmz.PacenoteTool' } else { 'ZTMZ.PacenoteTool.WpfGUI' }
$files = @(
    "$appName.exe", 'fonts/WRCCleanRoman.ttf', 'fonts/WRCCleanBold.ttf',
    'Assets/PacenoteIcons/v1/manifest.json', 'Assets/Monaco/index.html'
)
if ($Avalonia) {
    # Avalonia seeds new data folders from resources and supplies its own WebView integration.
    $files += 'resources/data.zdb'
    $native = if ($NativeAot -or (Test-Path -LiteralPath (Join-Path $root 'libSkiaSharp.dll'))) { '' } else { 'runtimes/win-x64/native/' }
    foreach ($dll in @('libSkiaSharp.dll','libHarfBuzzSharp.dll','e_sqlite3.dll','portaudio.dll')) {
        $files += "$native$dll"
    }
} else {
    $files += $(if (Test-Path -LiteralPath (Join-Path $root 'WebView2Loader.dll')) { 'WebView2Loader.dll' } else { 'runtimes/win-x64/native/WebView2Loader.dll' })
}
if (!$NativeAot) {
    $files += @("$appName.dll", "$appName.deps.json", "$appName.runtimeconfig.json")
    $deps = Get-Content -LiteralPath (Join-Path $root "$appName.deps.json") -Raw | ConvertFrom-Json
    $target = $deps.targets.PSObject.Properties[$deps.runtimeTarget.name].Value
    foreach ($library in $target.PSObject.Properties) {
        foreach ($kind in @('runtime', 'native')) {
            if ($null -eq $library.Value.$kind) { continue }
            foreach ($asset in $library.Value.$kind.PSObject.Properties) {
                if ($asset.Name.EndsWith('/_._')) { continue }
                $files += [IO.Path]::GetFileName($asset.Name)
            }
        }
        # Satellite resources are intentionally excluded, as in the installer.
    }
}
foreach ($provider in @('Codemasters', 'RBR', 'BeamNG', 'AC', 'KT')) {
    $files += "games/ZTMZ.PacenoteTool.$provider.dll"
}
$manifest = [ordered]@{
    schemaVersion = 1
    applicationFiles = @($files | Sort-Object -Unique)
    dataFiles = @('data.zdb')
}
if ($Avalonia) {
    $manifest.application = 'Avalonia'
    $manifest.nativeAot = [bool]$NativeAot
    $manifest.dataFiles = @()
}
[IO.File]::WriteAllText((Join-Path $root 'ZTMZ.startup.json'), ($manifest | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))
