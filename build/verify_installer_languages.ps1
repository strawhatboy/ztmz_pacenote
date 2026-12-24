param(
    [ValidateSet('Wpf', 'Avalonia')][string]$Variant = 'Wpf',
    [string]$Compiler = 'ISCC.exe',
    [string]$ScriptDirectory = $PSScriptRoot
)
$ErrorActionPreference = 'Stop'
$file = if ($Variant -eq 'Avalonia') { 'setup_avalonia_nativeaot.iss' } else { 'setup.iss' }
$source = Get-Content -LiteralPath (Join-Path $ScriptDirectory $file) -Raw -Encoding UTF8
$section = [regex]::Match($source, '(?ims)^\[Languages\]\s*(.*?)(?=^\[|\z)').Groups[1].Value
$languages = [regex]::Matches($section, '(?im)^\s*Name:\s*"([^"]+)";\s*MessagesFile:\s*"([^"]+)"')
$names = @($languages | ForEach-Object { $_.Groups[1].Value })
foreach ($required in 'english', 'chinesesimplified') {
    if ($required -notin $names) { throw "Missing $required language in $file." }
}

# Inno silently falls back to English for some app-specific messages.
function Get-CustomMessageParameters([string]$Language) {
    $entry = $languages | Where-Object { $_.Groups[1].Value -eq $Language }
    $messages = @{}
    foreach ($overlay in ($entry.Groups[2].Value.Split(',') | Select-Object -Skip 1)) {
        $path = Join-Path $ScriptDirectory $overlay.Trim()
        $inCustom = $false
        foreach ($line in Get-Content -LiteralPath $path -Encoding UTF8) {
            if ($line -match '^\s*\[(.+)\]') { $inCustom = $Matches[1] -eq 'CustomMessages' }
            if ($inCustom -and $line -match '^\s*([^;=\s]+)\s*=(.*)$') {
                $key, $value = $Matches[1], $Matches[2]
                if (!$value.Trim()) { throw "Empty $Language message: $key" }
                $messages[$key] = ([regex]::Matches($value, '%\d+') | ForEach-Object Value | Sort-Object) -join ','
            }
        }
    }
    return $messages
}
$english = Get-CustomMessageParameters 'english'
$chinese = Get-CustomMessageParameters 'chinesesimplified'
foreach ($key in @($english.Keys) + @($chinese.Keys)) {
    if (!$english.ContainsKey($key) -or !$chinese.ContainsKey($key) -or $english[$key] -ne $chinese[$key]) {
        throw "Missing or mismatched installer message: $key in $file."
    }
}

# Ask the installed compiler to resolve its own Default.isl and each language
# overlay. A missing translation prints a warning but still returns exit code 0.
$lines = foreach ($language in $languages) {
    'Name: "{0}"; MessagesFile: "{1}"' -f $language.Groups[1].Value, $language.Groups[2].Value
}
$fixture = @'
[Setup]
AppName=ZTMZ language check
AppVersion=1
DefaultDirName={tmp}\ZTMZ
PrivilegesRequired=lowest
[Languages]
'@
Push-Location -LiteralPath $ScriptDirectory
try {
    $output = @((@($fixture) + $lines) -join "`r`n" | & $Compiler /O- -)
    if ($LASTEXITCODE) { throw "Inno language check failed for $file.`n$($output -join [Environment]::NewLine)" }
    $warnings = @($output | Where-Object { $_ -match '^\s*Warning:' })
    if ($warnings.Count) { throw "Inno language warnings in $file.`n$($warnings -join [Environment]::NewLine)" }
} finally {
    Pop-Location
}
Write-Host "Verified installer languages for $file with no compiler warnings."
