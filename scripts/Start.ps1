param([switch]$GameOverlay, [switch]$RouteLab, [switch]$BuildGuide, [switch]$Practice, [switch]$Ironeye)
. (Join-Path $PSScriptRoot 'Common.ps1')
$applicationPath = Join-Path $script:CompanionRoot 'src/NightreignCompanion.App/bin/Release/net10.0-windows10.0.19041.0/NightreignCompanion.App.exe'
if (-not (Test-Path -LiteralPath $applicationPath)) {
    & (Join-Path $PSScriptRoot 'Build.ps1')
}
Push-Location $script:CompanionRoot
try {
    if ($BuildGuide) { & $applicationPath --builds }
    elseif ($Ironeye) { & $applicationPath --ironeye-practice }
    elseif ($Practice) { & $applicationPath --dodge-practice }
    elseif ($RouteLab) { & $applicationPath --route-lab }
    elseif ($GameOverlay) { & $applicationPath --game-overlay }
    else { & $applicationPath }
}
finally { Pop-Location }
