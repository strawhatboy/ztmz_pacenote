$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'release_signing_helpers.ps1')
$artifacts = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts'
$stage = Join-Path $artifacts ('installer-stage-' + [guid]::NewGuid().ToString('N'))
$compiler = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
if (!$compiler) { $compiler = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Inno Setup 6\ISCC.exe' }
if (!(Test-Path -LiteralPath $compiler)) { throw 'Install Inno Setup 6 or add ISCC.exe to PATH.' }
& "$PSScriptRoot\verify_installer_languages.ps1" -Variant Avalonia -Compiler $compiler
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $policy = Get-ReleaseSigningPolicy
    & "$PSScriptRoot\publish-avalonia-nativeaot.bat" "$stage\app"
    if ($LASTEXITCODE) { throw 'Windows NativeAOT publish failed.' }
    $appExe = Join-Path $stage 'app\com.ztmz.PacenoteTool.exe'
    & "$PSScriptRoot\sign_local.bat" $appExe
    if ($LASTEXITCODE) { throw 'Avalonia executable signing failed.' }
    & "$PSScriptRoot\sign_local.bat" (Join-Path $stage 'app\ZTMZ.Launcher.exe')
    if ($LASTEXITCODE) { throw 'Launcher signing failed.' }
    & "$PSScriptRoot\stage_release_resources.ps1" -DestinationRoot "$stage\data"
    $signCommand = '/Smssign=$q' + (Join-Path $PSScriptRoot 'sign_local.bat') + '$q $f'
    & $compiler "/DStage=$stage" "/O$stage\output" $signCommand "$PSScriptRoot\setup_avalonia_nativeaot.iss"
    if ($LASTEXITCODE) { throw 'Inno Setup compilation failed.' }
    $installer = @(Get-ChildItem -LiteralPath "$stage\output" -Filter '*.exe' -File)
    if ($installer.Count -ne 1) { throw 'Expected exactly one freshly built Avalonia installer.' }
    Assert-ReleaseFileSignature $installer[0].FullName $policy
    Move-Item -LiteralPath $installer[0].FullName -Destination (Join-Path $artifacts $installer[0].Name) -Force
    $testingFolder = Join-Path $artifacts 'avalonia-nativeaot'
    & robocopy.exe "$stage\app" $testingFolder /E /R:1 /W:1 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw "Could not refresh the local test build in $testingFolder. Close any running copy and retry." }
} finally {
    $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
    if ((Split-Path -Parent $resolvedStage) -eq (Resolve-Path -LiteralPath $artifacts).Path) {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}
