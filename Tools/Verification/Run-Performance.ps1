param(
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-zA-Z0-9-]+$')][string]$RunName,
    [ValidateSet('Vanilla','Foundation','Ledger','Combined','Installed')][string]$PluginSet = 'Installed',
    [string[]]$UseStagedFor = @(),
    [string]$SaveFile = '',
    [switch]$OriginalBaseline,
    [string[]]$ExcludeMods = @(),
    [switch]$ProfileOnly
)
$ErrorActionPreference = 'Stop'
$modRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$gameRoot = (Resolve-Path (Join-Path $modRoot '..\..')).Path
$runtime = Join-Path $modRoot ('_AI\Scratch\FPS-20261220-Round2\' + $RunName)
if (Test-Path -LiteralPath $runtime) { throw "Runtime already exists: $runtime" }
$helper = Join-Path $modRoot '_AI\Scratch\PerformanceVerification\bin\netstandard2.1\Foundation.PerformanceVerification.dll'
if (-not (Test-Path -LiteralPath $helper)) { throw 'Build Foundation.PerformanceVerification.csproj first.' }
$selected = switch ($PluginSet) {
    'Vanilla' { @() }
    'Foundation' { @('Foundation') }
    'Ledger' { @('Foundation','GlobalLedger') }
    'Combined' { @('Foundation','GlobalLedger','BalancedContainers') }
    'Installed' { @('*') }
}
$sources = @(Get-ChildItem -LiteralPath (Join-Path $gameRoot 'BepInEx\plugins') -Filter '*.dll' -Recurse -File | Where-Object {
    ($PluginSet -eq 'Installed' -or $_.Directory.Name -in $selected) -and $_.Directory.Name -notin $ExcludeMods -and $_.BaseName -notin $ExcludeMods
})
if ($PluginSet -eq 'Combined') {
    $disabled = Join-Path $gameRoot 'BepInEx\plugins\BalancedContainers\BalancedContainers.dll.disabled'
    if (Test-Path -LiteralPath $disabled) { $sources += Get-Item -LiteralPath $disabled }
}
New-Item -ItemType Directory -Path $runtime,(Join-Path $runtime 'BepInEx\core'),(Join-Path $runtime 'BepInEx\plugins'),(Join-Path $runtime 'BepInEx\config') -Force | Out-Null
foreach ($name in @('KingdomInc.exe','UnityPlayer.dll','winhttp.dll','doorstop_config.ini','.doorstop_version')) { Copy-Item -LiteralPath (Join-Path $gameRoot $name) -Destination $runtime }
foreach ($name in @('KingdomInc_Data','MonoBleedingEdge')) { New-Item -ItemType Junction -Path (Join-Path $runtime $name) -Target (Join-Path $gameRoot $name) | Out-Null }
Get-ChildItem -LiteralPath (Join-Path $gameRoot 'BepInEx\core') -Filter '*.dll' -File | Copy-Item -Destination (Join-Path $runtime 'BepInEx\core')
Get-ChildItem -LiteralPath (Join-Path $gameRoot 'BepInEx\config') -Filter '*.cfg' -File | Copy-Item -Destination (Join-Path $runtime 'BepInEx\config')
$inputs = foreach ($source in $sources) {
    $inputPath = $source.FullName
    if ($OriginalBaseline -and $source.Directory.Name -in @('Foundation','GlobalLedger','BalancedContainers')) {
        $inputPath = Join-Path $gameRoot ('_Mods\' + $source.Directory.Name + '\_AI\Scratch\FPS-20261220\Before\Installed\' + $source.Name)
    }
    if ($source.Directory.Name -in $UseStagedFor) { $inputPath = Join-Path $gameRoot ('_Mods\' + $source.Directory.Name + '\Release\' + ($source.Name -replace '\.disabled$','')) }
    $destination = Join-Path $runtime ('BepInEx\plugins\' + ($source.Name -replace '\.disabled$',''))
    Copy-Item -LiteralPath $inputPath -Destination $destination
    [pscustomobject]@{Path=$inputPath;Hash=(Get-FileHash -LiteralPath $inputPath).Hash}
}
Copy-Item -LiteralPath $helper -Destination (Join-Path $runtime 'BepInEx\plugins')
if ($SaveFile) {
    $saveSource = (Resolve-Path -LiteralPath $SaveFile).Path
    $fixture = Join-Path $runtime 'benchmark-input.save'
    Copy-Item -LiteralPath $saveSource -Destination $fixture
    (Get-Item -LiteralPath $fixture).IsReadOnly = $true
    [pscustomobject]@{Source=$saveSource;SHA256=(Get-FileHash -LiteralPath $saveSource).Hash;Copy=$fixture} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $runtime 'save-input.json')
}
Set-Content -LiteralPath (Join-Path $runtime 'BepInEx\config\BepInEx.cfg') -Value "[Logging.Console]`nEnabled = false`n"
$inputs | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $runtime 'inputs.json')
$arguments = @('-foundation-performance','-screen-fullscreen','0','-screen-width','1600','-screen-height','900','-logFile','unity.log')
if ($ProfileOnly) { $arguments += '-profile-only' }
$process = Start-Process -FilePath (Join-Path $runtime 'KingdomInc.exe') -WorkingDirectory $runtime -WindowStyle Hidden -ArgumentList $arguments -PassThru
[pscustomobject]@{Id=$process.Id;Runtime=$runtime;Result=(Join-Path $runtime 'performance-results\results.json')} | ConvertTo-Json
