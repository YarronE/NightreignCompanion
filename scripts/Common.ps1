$ErrorActionPreference = 'Stop'
$script:CompanionRoot = Split-Path -Parent $PSScriptRoot
$script:CompanionDotnet = Join-Path $script:CompanionRoot 'local/tooling/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $script:CompanionDotnet)) {
    $dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCommand) { throw 'Install the official .NET 10 SDK before building this prototype.' }
    $script:CompanionDotnet = $dotnetCommand.Source
}
$env:DOTNET_CLI_HOME = Join-Path $script:CompanionRoot 'local/dotnet-home'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:NUGET_PACKAGES = Join-Path $script:CompanionRoot 'local/nuget-packages'
if ($script:CompanionDotnet -like '*local*tooling*') {
    $env:DOTNET_ROOT = Split-Path -Parent $script:CompanionDotnet
}
function Invoke-CompanionDotnet {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    Push-Location $script:CompanionRoot
    try {
        & $script:CompanionDotnet @Arguments
        if ($LASTEXITCODE -ne 0) { throw "dotnet exited with code $LASTEXITCODE" }
    }
    finally { Pop-Location }
}
