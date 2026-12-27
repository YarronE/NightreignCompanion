# Optional local-only preparation. This script reads the private offline bundle,
# the label catalog and a pinned RapidOCR wheel. It never opens the game.
[CmdletBinding()]
param(
    [switch]$InstallTextReader,
    [switch]$PrepareArmory,
    [string]$WheelPath
)
. (Join-Path $PSScriptRoot 'Common.ps1')
if (-not ($InstallTextReader -or $PrepareArmory)) { throw 'Select -InstallTextReader or -PrepareArmory, or both.' }
if ($InstallTextReader) {
    $wheelHash = '971D7D5F223A7A808662229DF1EF69893809D8457D834E6373D3854BC1782CBF'
    $modelHash = '48FC40F24F6D2A207A2B1091D3437EB3CC3EB6B676DC3EF9C37384005483683B'
    if (-not $WheelPath) { $WheelPath = Join-Path $script:CompanionRoot 'local/tooling/ocr-wheel.zip' }
    if ((Get-FileHash -LiteralPath $WheelPath -Algorithm SHA256).Hash -ne $wheelHash) {
        throw 'Unexpected RapidOCR wheel digest.'
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $WheelPath).Path)
    $model = [IO.MemoryStream]::new()
    try {
        $entry = $archive.GetEntry('rapidocr_onnxruntime/models/ch_PP-OCRv4_rec_infer.onnx')
        if (-not $entry -or $entry.Length -ne 10857958) { throw 'Missing or unexpected model.' }
        $part = $entry.Open()
        try { $part.CopyTo($model) } finally { $part.Dispose() }
        $model.Position = 0
        if ((Get-FileHash -InputStream $model -Algorithm SHA256).Hash -ne $modelHash) { throw 'Unexpected model digest.' }
        $directory = Join-Path $script:CompanionRoot 'local/knowledge/text-reader'
        [IO.Directory]::CreateDirectory($directory) | Out-Null
        $destination = Join-Path $directory 'ch_PP-OCRv4_rec_infer.onnx'
        if (Test-Path -LiteralPath $destination) {
            if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $modelHash) {
                throw 'A different model exists at the destination. Its contents have been left untouched.'
            }
        } else {
            $outStream = [IO.File]::Open($destination,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
            try { $model.WriteTo($outStream) } finally { $outStream.Dispose() }
        }
        Write-Output 'Verified local PP-OCRv4 recognition model under local/knowledge/text-reader.'
    } finally { $archive.Dispose(); $model.Dispose() }
}
if ($PrepareArmory) {
    & (Join-Path $PSScriptRoot 'Build.ps1')
    $applicationPath=Join-Path $script:CompanionRoot 'src/NightreignCompanion.App/bin/Release/net10.0-windows10.0.19041.0/NightreignCompanion.App.exe'
    $projector=Start-Process -FilePath $applicationPath -ArgumentList '--prepare-route-armory' -WorkingDirectory $script:CompanionRoot -WindowStyle Hidden -PassThru -Wait
    if ($projector.ExitCode -ne 0) { throw 'Armory preparation failed. See local/validation/armory.txt.' }
    Get-Content -LiteralPath (Join-Path $script:CompanionRoot 'local/validation/armory.txt') -Encoding UTF8
}
