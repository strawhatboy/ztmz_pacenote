param([string]$Compiler = (Get-Command ISCC.exe).Source)
$ErrorActionPreference = 'Stop'
$verify = Join-Path $PSScriptRoot 'verify_installer_languages.ps1'
foreach ($variant in 'Wpf', 'Avalonia') {
    & $verify -Variant $variant -Compiler $Compiler
}

# Remove a standard compiler message in a copy so this test still exercises
# the warning path when the installed Chinese translation is fully up to date.
$scratch = Join-Path (Split-Path $PSScriptRoot) ('tmp\installer-language-tests-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
function Assert-Rejected([string]$ExpectedMessage) {
    try {
        & $verify -Compiler $Compiler -ScriptDirectory $scratch
    } catch {
        if ($_.Exception.Message -notlike "*$ExpectedMessage*") { throw }
        Write-Host "PASS: rejected broken message $ExpectedMessage"
        return
    }
    throw "Language check accepted a broken message: $ExpectedMessage"
}
$default = Get-Content (Join-Path (Split-Path $Compiler) 'Default.isl') -Raw -Encoding UTF8
$setup = Get-Content (Join-Path $PSScriptRoot 'setup.iss') -Raw -Encoding UTF8
$setup.Replace('compiler:Languages\ChineseSimplified.isl', 'test.isl') |
    Set-Content (Join-Path $scratch 'setup.iss') -Encoding UTF8
Copy-Item (Join-Path $PSScriptRoot 'customMessage.*.isl') -Destination $scratch
$default -replace '(?m)^ButtonNext=.*$', '' | Set-Content (Join-Path $scratch 'test.isl') -Encoding UTF8
Assert-Rejected 'ButtonNext'
$default | Set-Content (Join-Path $scratch 'test.isl') -Encoding UTF8
$overlay = Join-Path $scratch 'customMessage.cn.isl'
$original = Get-Content $overlay -Raw -Encoding UTF8
$original.Replace('%2', '') | Set-Content $overlay -Encoding UTF8
Assert-Rejected 'RetryRuntimeDownload'
$original -replace '(?m)^ZTMZFolder=.*$', '' | Set-Content $overlay -Encoding UTF8
Assert-Rejected 'ZTMZFolder'
