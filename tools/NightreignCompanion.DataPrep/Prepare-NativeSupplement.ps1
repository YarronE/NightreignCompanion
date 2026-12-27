param(
    [Parameter(Mandatory)][string]$RegulationDirectory,
    [Parameter(Mandatory)][string]$DefinitionsDirectory,
    [Parameter(Mandatory)][string]$ReaderDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][UInt64]$RegulationVersion
)
$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$localRoot = [IO.Path]::GetFullPath((Join-Path $repositoryRoot 'local'))
$destination = [IO.Path]::GetFullPath($OutputDirectory)
if (-not $destination.StartsWith($localRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $destination)) {
    throw 'Use a new output directory under this repository local/. Existing exports are never replaced.'
}
function Assert-NoReparse([string]$Path) {
    $current = [IO.Path]::GetFullPath($Path)
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            if (((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Reparse paths are not accepted.' }
        }
        $current = [IO.Path]::GetDirectoryName([IO.Path]::TrimEndingDirectorySeparator($current))
    }
}
Assert-NoReparse $destination
foreach ($dll in @('Andre.Core.dll','Andre.SoulsFormats.dll','Andre.Formats.dll')) {
    $assemblyPath = Join-Path $ReaderDirectory $dll
    Assert-NoReparse $assemblyPath
    [Reflection.Assembly]::LoadFrom($assemblyPath) | Out-Null
}
$names = @('ItemLotParam_enemy','ItemLotParam_map','AcrossDayCorrectParam','ChaosMatchingCorrectParam','MultiPlayCorrectionParam','ResistCorrectParam','CalcCorrectGraph','AttackElementCorrectParam')
$tables = [Collections.Generic.List[object]]::new()
[IO.Directory]::CreateDirectory($destination) | Out-Null
foreach ($name in $names) {
    $definitionName = if ($name -like 'ItemLotParam_*') { 'ItemLotParam' } else { $name }
    $source = Join-Path $RegulationDirectory ($name + '.param')
    $definition = Join-Path $DefinitionsDirectory ($definitionName + '.xml')
    Assert-NoReparse $source; Assert-NoReparse $definition
    $rawHash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()
    $definitionHash = (Get-FileHash -LiteralPath $definition -Algorithm SHA256).Hash.ToLowerInvariant()
    $param = [Andre.Formats.Param]::Read($source)
    $unfiltered = [SoulsFormats.PARAMDEF]::XmlDeserialize($definition, $true)
    $filtered = $unfiltered.GetFilteredParamdefForRegulationVersion($RegulationVersion)
    if ($param.RowSize -ne $filtered.GetRowSize($RegulationVersion)) { throw "Filtered row size mismatch: $name" }
    $param.ApplyParamdef($filtered, $RegulationVersion, '')
    $rows = [Collections.Generic.List[object]]::new()
    $ordinal = 0
    foreach ($row in $param.Rows) {
        $fields = [ordered]@{}
        foreach ($cell in $row.Cells) { $fields[$cell.Def.InternalName] = $cell.Value }
        $rows.Add([ordered]@{ id = $row.ID; ordinal = $ordinal; fields = $fields }); $ordinal++
    }
    if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() -cne $rawHash -or (Get-FileHash -LiteralPath $definition -Algorithm SHA256).Hash.ToLowerInvariant() -cne $definitionHash) { throw 'An input changed while reading.' }
    $file = Join-Path $destination ($name + '.json')
    [IO.File]::WriteAllText($file, (ConvertTo-Json -InputObject $rows.ToArray() -Depth 32 -Compress), [Text.UTF8Encoding]::new($false))
    $tables.Add([ordered]@{ table = $name; file = $file; physicalRows = $rows.Count; rowSize = $param.RowSize; filteredDefinitionSize = $filtered.GetRowSize($RegulationVersion); unfilteredDefinitionSize = $unfiltered.GetRowSize($RegulationVersion); source = $source; sourceSha256 = $rawHash; definition = $definition; definitionSha256 = $definitionHash; sha256 = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() })
}
$receipt = [ordered]@{ schemaVersion = 1; regulationVersion = [string]$RegulationVersion; reader = 'Existing Smithbox Andre libraries; version-filtered PARAMDEF'; tables = $tables.ToArray(); gaps = @('Static weights are not actual drop probabilities.', 'Correction tables do not establish all runtime application or stacking rules.') }
$receiptPath = Join-Path $destination 'receipt.json'
[IO.File]::WriteAllText($receiptPath, ($receipt | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
Write-Output $receiptPath
