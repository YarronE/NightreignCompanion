param(
    [Parameter(Mandatory)][string]$GameDirectory,
    [Parameter(Mandatory)][string]$RegulationDirectory,
    [Parameter(Mandatory)][string]$DefinitionsDirectory,
    [Parameter(Mandatory)][string]$ReaderDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ExpectedRegulationHash,
    [Parameter(Mandatory)][string]$Build,
    [UInt64]$RegulationVersion=10350000
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$destination=[IO.Path]::GetFullPath($OutputDirectory)
$allowed=[IO.Path]::GetFullPath((Join-Path $root 'local'))+[IO.Path]::DirectorySeparatorChar
if(-not $destination.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $destination)){throw 'Use a new repository-local output directory.'}
$ancestor=Split-Path -Parent $destination
while($ancestor){
    if(Test-Path -LiteralPath $ancestor){
        if(((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Output ancestry must not contain a reparse point.'}
    }
    $next=Split-Path -Parent $ancestor
    if($next -eq $ancestor){break};$ancestor=$next
}
if([string]::IsNullOrWhiteSpace($Build) -or $Build.Length -gt 160){throw 'Declare a bounded build identity.'}
function Hash([string]$path){(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}
$regulation=Join-Path $GameDirectory 'regulation.bin'
if((Hash $regulation) -cne $ExpectedRegulationHash){throw 'Installed regulation differs from the declared source snapshot.'}
foreach($dll in @('CommunityToolkit.HighPerformance.dll','DotNext.dll','DotNext.Unsafe.dll','DotNext.IO.dll','BouncyCastle.Cryptography.dll','Andre.Core.dll','Andre.SoulsFormats.dll','Andre.Formats.dll','Andre.IO.dll')){
    [Reflection.Assembly]::LoadFrom((Join-Path $ReaderDirectory $dll)) | Out-Null
}
[Environment]::CurrentDirectory=[IO.Path]::GetFullPath($ReaderDirectory)
$sources=[Collections.Generic.List[object]]::new()
$labels=@{}
$conflicts=[Collections.Generic.List[object]]::new()
$vfs=[Andre.IO.VFS.ArchiveBinderVirtualFileSystem]::FromGameFolder($GameDirectory,[Andre.Core.Game]::NR)
try {
    foreach($language in @('zhocn','engus')){
        $relative='msg/'+$language+'/item_dlc01.msgbnd.dcx'
        $bytes=$vfs.GetFile($relative).GetData().ToArray()
        $sources.Add(@{path=$relative;sha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()})
        $binder=[SoulsFormats.BND4]::Read($bytes)
        foreach($kind in @('AntiqueName','GoodsName')){
            $map=@{}
            foreach($suffix in @('','_dlc01')){
                $memberName=if($suffix -eq ''){$kind+'.fmg'}else{$kind+'_dlc01.fmg'}
                $members=@($binder.Files|Where-Object {[IO.Path]::GetFileName($_.Name) -ceq $memberName})
                if($members.Count -ne 1){throw "Expected unique $memberName"}
                $fmg=[SoulsFormats.FMG]::Read($members[0].Bytes); $row=0
                foreach($entry in $fmg.Entries){
                    if(-not [string]::IsNullOrWhiteSpace($entry.Text)){
                        $key=[string]$entry.ID
                        if($map.ContainsKey($key) -and $map[$key].text -cne $entry.Text){$conflicts.Add(@{language=$language;kind=$kind;id=$key;disposition='withheld'});$map[$key]=@{text=$null};$row++;continue}
                        $map[$key]=@{text=$entry.Text;member=$memberName;physicalRow=$row;textId=$entry.ID}
                    }; $row++
                }
            }; $labels[$language+'-'+$kind]=$map
        }
    }
} finally {$vfs.Dispose()}
$rowsByTable=@{}
foreach($table in @('EquipParamAntique','AntiqueStandParam')){
    $source=Join-Path $RegulationDirectory ($table+'.param'); $definition=Join-Path $DefinitionsDirectory ($table+'.xml')
    $sourceHash=Hash $source; $definitionHash=Hash $definition
    $param=[Andre.Formats.Param]::Read($source)
    $def=[SoulsFormats.PARAMDEF]::XmlDeserialize($definition,$true).GetFilteredParamdefForRegulationVersion($RegulationVersion)
    if($param.RowSize -ne $def.GetRowSize($RegulationVersion)){throw 'Definition row size mismatch'}
    $param.ApplyParamdef($def,$RegulationVersion,''); $rows=[Collections.Generic.List[object]]::new(); $ordinal=0
    foreach($row in $param.Rows){$fields=@{}; foreach($cell in $row.Cells){$fields[$cell.Def.InternalName]=$cell.Value}; $rows.Add(@{id=[string]$row.ID;physicalRow=$ordinal;fields=$fields}); $ordinal++}
    if((Hash $source) -ne $sourceHash -or (Hash $definition) -ne $definitionHash){throw 'Source changed during read'}
    $sources.Add(@{path=$source;sha256=$sourceHash;definition=$definition;definitionSha256=$definitionHash;rows=$ordinal})
    $rowsByTable[$table]=$rows
}
function Names([string]$kind,[string]$id){
    $list=[Collections.Generic.List[string]]::new()
    foreach($lang in @('zhocn','engus')) { $m=$labels[$lang+'-'+$kind]; if($m.ContainsKey($id) -and -not [string]::IsNullOrWhiteSpace($m[$id].text)){$list.Add($m[$id].text)} }
    return ,$list.ToArray()
}
$relics=@(foreach($row in $rowsByTable.EquipParamAntique){
    $names=Names 'AntiqueName' $row.id; if($names.Count -eq 0){continue}
    $f=$row.fields
    @{id=$row.id;aliases=$names;color=[int]$f.relicColor;deep=([int]$f.isDeepRelic -ne 0);effectCount=@(1..3|Where-Object {[int]$f['attachEffectTableId_'+$_] -ge 0}).Count;physicalRow=$row.physicalRow;label=$labels['zhocn-AntiqueName'][$row.id]}
})
$vessels=@(foreach($row in $rowsByTable.AntiqueStandParam){
    $f=$row.fields; $names=Names 'GoodsName' ([string]$f.goodsId); if($names.Count -eq 0){continue}
    @{id=$row.id;aliases=$names;hero=[int]$f.heroType;slots=@([int]$f.relicSlot1,[int]$f.relicSlot2,[int]$f.relicSlot3);physicalRow=$row.physicalRow;label=$labels['zhocn-GoodsName'][[string]$f.goodsId]}
})
[IO.Directory]::CreateDirectory($destination)|Out-Null
$receipt=@{schemaVersion=1;build=$Build;regulationVersion=[string]$RegulationVersion;regulationSha256=$ExpectedRegulationHash;sources=$sources.ToArray();conflicts=$conflicts.ToArray();note='Static identity, color and effect-count metadata only; rolled effects and ownership require the actual screen.'}
$receiptJson=ConvertTo-Json $receipt -Depth 12
$receiptBytes=[Text.Encoding]::UTF8.GetBytes($receiptJson)
$fingerprint=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($receiptBytes)).ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $destination 'sources.json'),$receiptJson)
$catalog=@{schemaVersion=1;build=$Build;sourceFingerprint=$fingerprint;relics=$relics;vessels=$vessels}
[IO.File]::WriteAllText((Join-Path $destination 'catalog.json'),(ConvertTo-Json $catalog -Depth 12))
Write-Output "Prepared $($relics.Count) relic identities and $($vessels.Count) vessels at $destination"
