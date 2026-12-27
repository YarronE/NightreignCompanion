. (Join-Path $PSScriptRoot 'Common.ps1')
Invoke-CompanionDotnet run --project 'tests/NightreignCompanion.Core.Checks/NightreignCompanion.Core.Checks.csproj' --configuration Release
Invoke-CompanionDotnet run --project 'tests/NightreignCompanion.Vision.Checks/NightreignCompanion.Vision.Checks.csproj' --configuration Release
