param([Parameter(Mandatory=$true)][ValidatePattern('^[a-zA-Z0-9-]+$')][string]$RunName)
$ErrorActionPreference = 'Stop'
$modRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$gameRoot = (Resolve-Path (Join-Path $modRoot '..\..')).Path
$runtime = Join-Path $modRoot ('_AI\Scratch\FPS-20261220-Round2\' + $RunName)
if (Test-Path -LiteralPath $runtime) { throw "Runtime already exists: $runtime" }
$example = Join-Path $modRoot 'Examples\ExampleTechNodes\bin\Release\netstandard2.1\ExampleTechNodes.dll'
if (-not (Test-Path -LiteralPath $example)) { throw 'Build the ExampleTechNodes SDK example first.' }
New-Item -ItemType Directory -Path $runtime,(Join-Path $runtime 'BepInEx\core'),(Join-Path $runtime 'BepInEx\plugins'),(Join-Path $runtime 'BepInEx\config') -Force | Out-Null
foreach ($name in @('KingdomInc.exe','UnityPlayer.dll','winhttp.dll','doorstop_config.ini','.doorstop_version')) { Copy-Item -LiteralPath (Join-Path $gameRoot $name) -Destination $runtime }
foreach ($name in @('KingdomInc_Data','MonoBleedingEdge')) { New-Item -ItemType Junction -Path (Join-Path $runtime $name) -Target (Join-Path $gameRoot $name) | Out-Null }
Get-ChildItem -LiteralPath (Join-Path $gameRoot 'BepInEx\core') -Filter '*.dll' -File | Copy-Item -Destination (Join-Path $runtime 'BepInEx\core')
Copy-Item -LiteralPath $example,(Join-Path $modRoot 'Release\Foundation.dll') -Destination (Join-Path $runtime 'BepInEx\plugins')
Set-Content -LiteralPath (Join-Path $runtime 'BepInEx\config\BepInEx.cfg') -Value "[Logging.Console]`nEnabled = false`n"
$process = Start-Process -FilePath (Join-Path $runtime 'KingdomInc.exe') -WorkingDirectory $runtime -WindowStyle Hidden -ArgumentList @('-foundation-smoke','-screen-fullscreen','0','-screen-width','1600','-screen-height','900','-logFile','unity.log') -PassThru
[pscustomobject]@{Id=$process.Id;Runtime=$runtime;Result=(Join-Path $runtime '_Mods\Foundation\Verification\runtime-tests.json')} | ConvertTo-Json
