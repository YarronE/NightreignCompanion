. (Join-Path $PSScriptRoot 'Common.ps1')
Invoke-CompanionDotnet build 'src/NightreignCompanion.App/NightreignCompanion.App.csproj' --configuration Release --nologo
