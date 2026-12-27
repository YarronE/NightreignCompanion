param(
    [Parameter(Mandatory = $true)][string]$SessionPath,
    [Parameter(Mandatory = $true)][string]$EvidencePath,
    [ValidateRange(1, 100)][double]$PlanningBonus = 10,
    [Nullable[int]]$LowHealingThreshold = $null,
    [string]$OutputPath
)
$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$privateRoot = [IO.Path]::GetFullPath((Join-Path $repositoryRoot 'local'))
if (-not $OutputPath) { $OutputPath = Join-Path $privateRoot 'knowledge/session-with-guides.json' }
$destination = [IO.Path]::GetFullPath($OutputPath)
if (-not $destination.StartsWith($privateRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Guide-enriched sessions must be written under this repository local/ directory.'
}
if (Test-Path -LiteralPath $destination) { throw 'Output exists. Choose a new output path; existing sessions are never overwritten.' }
if ($null -ne $LowHealingThreshold -and ($LowHealingThreshold -lt 0 -or $LowHealingThreshold -gt 100)) {
    throw 'LowHealingThreshold must be an explicitly chosen value from 0 to 100, or omitted.'
}
$sessionText = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $SessionPath).Path)
$catalogText = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $EvidencePath).Path)
if ($sessionText.Length -gt 1MB -or $catalogText.Length -gt 1MB) { throw 'Input JSON exceeds the 1 MiB boundary.' }
$session = $sessionText | ConvertFrom-Json -AsHashtable
$catalog = $catalogText | ConvertFrom-Json -AsHashtable
if ($session.schemaVersion -ne 1 -or $session.sourceMode -cne 'manual') {
    throw 'Use an explicitly manual schemaVersion 1 session. Synthetic samples cannot be relabeled or mixed with guide evidence.'
}
if ($catalog.schemaVersion -ne 1 -or $catalog.catalogKind -cne 'private_evidence_catalog') { throw 'Unsupported evidence catalog.' }
if ($session.sources -isnot [System.Collections.IDictionary]) { throw 'The session sources dictionary is missing.' }
foreach ($entry in $session.sources.GetEnumerator()) {
    if ($entry.Key.StartsWith('guide-', [StringComparison]::Ordinal)) {
        throw 'Reserved guide- source IDs are already present. Start from the original manual session; existing guide identities cannot be reused.'
    }
    if ($entry.Value.kind -ceq 'synthetic' -or $entry.Value.confirmationStatus -ceq 'synthetic') {
        throw 'A manual session cannot contain synthetic source kinds or confirmation states.'
    }
}
$rules = [Collections.Generic.List[object]]::new()
foreach ($existing in $session.guidanceRules) { $rules.Add($existing) }
$catalogSources = @{}
foreach ($source in $catalog.sources) {
    if (-not $source.id -or $catalogSources.ContainsKey($source.id)) { throw 'Empty or duplicate evidence source ID.' }
    $catalogSources[$source.id] = $source
}
$seenRules = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$addedRules = 0
foreach ($rule in $catalog.rules) {
    if (-not $rule.id -or -not $seenRules.Add($rule.id)) { throw 'Empty or duplicate evidence rule ID.' }
    $kind = $null
    $matchTag = $null
    $threshold = $null
    $bonus = $PlanningBonus
    switch -CaseSensitive ($rule.machineKey) {
        'low_healing_church' {
            if ($null -ne $LowHealingThreshold) { $kind = 'LowHealingStop'; $matchTag = 'church'; $threshold = $LowHealingThreshold }
        }
        'missing_target_counter' {
            if ($session.intent.targetTag) { $kind = 'MissingCounter'; $matchTag = $session.intent.targetTag }
        }
        'avoid_expert_branch' { $kind = 'EncounterAvoidance'; $matchTag = 'expert_detour'; $bonus = 0 }
        'avoid_early_red' { $kind = 'EncounterAvoidance'; $matchTag = 'early_red'; $bonus = 0 }
    }
    if (-not $kind) { continue }
    $newId = 'guide-' + $rule.id
    if (@($rules | Where-Object { $_.id -ceq $newId }).Count -gt 0) { throw "Guidance rule already exists: $newId" }
    $sourceIds = @()
    foreach ($sourceId in $rule.sourceIds) {
        if (-not $catalogSources.ContainsKey($sourceId)) { throw "Missing evidence source: $sourceId" }
        $source = $catalogSources[$sourceId]
        $mergedId = 'guide-' + $sourceId
        if (-not $session.sources.Contains($mergedId)) {
            $locators = @($source.lineLocators | ForEach-Object { [string]$_.startLine + '-' + [string]$_.endLine + ' ' + [string]$_.topic })
            $relatedConflicts = @($catalog.conflicts | Where-Object { $_.sourceIds -ccontains $sourceId } | ForEach-Object { [string]$_.id + ': ' + [string]$_.disposition })
            $sourceLimits = 'Community guidance for normal novice expeditions; original transcript reviewed locally; patch and live outcome unverified.'
            if ($relatedConflicts.Count -gt 0) {
                $sourceLimits += ' Other claims in this source have isolated catalog conflicts and are not activated by these qualitative rules. ' + ($relatedConflicts -join ' ')
            }
            $session.sources[$mergedId] = [ordered]@{
                title = $source.title
                kind = 'guide'
                location = $source.relativeVaultPath
                locator = $locators -join '; '
                buildVersion = $null
                observedAt = $null
                confidence = 'low'
                confirmationStatus = 'reviewed'
                noviceApplicability = $sourceLimits
                conflictsWith = @()
            }
        }
        $sourceIds += $mergedId
    }
    if ($sourceIds.Count -eq 0) { throw "Missing sources for rule: $newId" }
    $explanation = $rule.recommendation + ' 条件 ' + $rule.condition + ' 适用范围 ' + ($rule.applicability -join '、')
    if ($rule.gaps.Count -gt 0) { $explanation += ' 待核 ' + ($rule.gaps -join ' ') }
    if ($kind -ne 'EncounterAvoidance') { $explanation += ' 额外分值是本次规划权重，尚未经过新手试玩校准。' }
    $rules.Add([ordered]@{
        id = $newId; kind = $kind; matchTag = $matchTag; characterId = ''
        threshold = $threshold; utilityBonus = $bonus; explanation = $explanation; sourceIds = $sourceIds
    })
    $addedRules++
}
$session.guidanceRules = @($rules.ToArray())
$json = $session | ConvertTo-Json -Depth 48
if ($json.Length -gt 1MB) { throw 'Merged JSON exceeds the core import size limit.' }
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
$stream = [IO.File]::Open($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
try {
    $bytes = [Text.UTF8Encoding]::new($false).GetBytes($json)
    $stream.Write($bytes, 0, $bytes.Length)
}
finally { $stream.Dispose() }
Write-Output "Created private manual session: $destination"
Write-Output "Added $addedRules supported guidance rules. Version/threshold/weight gaps remain visible; unsupported rule text was not executed."
Write-Output 'Import this file in the companion to run the strict core validation before activating it.'
