param([switch]$SkipBuild)
. (Join-Path $PSScriptRoot 'Common.ps1')
if (-not $SkipBuild) { & (Join-Path $PSScriptRoot 'Build.ps1') }
foreach ($checkProject in @('Core', 'Vision', 'Data', 'Desktop')) {
    $actualManifest = Join-Path $script:CompanionRoot 'local/knowledge/offline-bundle/manifest.json'
    if ($checkProject -eq 'Data' -and (Test-Path -LiteralPath $actualManifest)) {
        Invoke-CompanionDotnet run --project "tests/NightreignCompanion.$checkProject.Checks/NightreignCompanion.$checkProject.Checks.csproj" --configuration Release -- --actual $actualManifest
    } else {
        Invoke-CompanionDotnet run --project "tests/NightreignCompanion.$checkProject.Checks/NightreignCompanion.$checkProject.Checks.csproj" --configuration Release
    }
}
$applicationPath = Join-Path $script:CompanionRoot 'src/NightreignCompanion.App/bin/Release/net10.0-windows10.0.19041.0/NightreignCompanion.App.exe'
foreach ($testMode in @('--smoke-test', '--live-ui-smoke', '--workspace-smoke', '--overlay-smoke', '--builds-smoke')) {
    $testProcess = Start-Process -FilePath $applicationPath -ArgumentList $testMode -WorkingDirectory $script:CompanionRoot -WindowStyle Hidden -PassThru -Wait
    if ($testProcess.ExitCode -ne 0) { throw "Host check $testMode failed. See local/validation/." }
    Write-Output "PASS $testMode"
}
Write-Output 'Offline software verification passed. Game, physical-controller, display and performance acceptance remain separate.'
