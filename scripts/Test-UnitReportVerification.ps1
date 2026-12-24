$ErrorActionPreference='Stop'
$repoRoot=Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'unit-report/Verification.ps1')
$latest=Read-ReportJson (Join-Path $repoRoot 'artifacts/unit-test-report/latest.json')
if($latest.status -notin @('PASSED','FAILED','INCOMPLETE') -or -not $latest.eligibleForReport){throw 'Run runtest and produce complete mapped evidence before these checks.'}
$catalog=Read-ReportJson (Join-Path $latest.folder 'executed-case-catalog.json')
$summary=Read-ReportJson (Join-Path $latest.folder 'summary.json')
$ledger=@(Read-ReportJson (Join-Path $latest.folder 'cases.json'))
$selectedIds=@($ledger | ForEach-Object {$_.Function} | Sort-Object -Unique)
$cases=@($catalog.cases | Where-Object {$_.functionId -in $selectedIds})
$results=@(Read-AllReportResults $latest.folder)
$dotnetResults=@()
if(Test-Path -LiteralPath (Join-Path $latest.folder 'results.trx')){$dotnetResults=@(Read-ReportTrx (Join-Path $latest.folder 'results.trx'))}
$support=@(Read-ReportJson (Join-Path $repoRoot 'docs/unit-test-report/supporting-tests.json'))
$names=@($support | Where-Object {$_.functionId -in $selectedIds} | ForEach-Object {$_.testName})
Assert-ReportEvidence $cases $results $summary.fixtureSha256 $names
$checks=New-Object System.Collections.Generic.List[string]
$batches=@(Get-ChildItem -LiteralPath $latest.folder -Filter 'batch-*.trx' -File)
if($batches.Count){
    $native=@($batches | ForEach-Object {Read-ReportTrx $_.FullName})
    if($native.Count -ne $dotnetResults.Count){throw 'Combined TRX lost or duplicated a native result.'}
    foreach($result in $dotnetResults){
        $matched=@($native | Where-Object {$_.Name -ceq $result.Name})
        if($matched.Count -ne 1 -or $matched[0].Outcome -cne $result.Outcome -or $matched[0].Output -cne $result.Output -or $matched[0].EndTime -cne $result.EndTime){throw ('Combined TRX differs from native evidence: '+$result.Name)}
    }
    $checks.Add('Combined TRX preserves every native batch name, outcome, runtime trace and execution timestamp exactly once')
}
if(Test-Path -LiteralPath (Join-Path $latest.folder 'native-results.json')){
    & (Join-Path $repoRoot '.venv-unit-report/Scripts/python.exe') (Join-Path $PSScriptRoot 'unit-report/native_tests.py') --repo $repoRoot --run $latest.folder --verify
    if($LASTEXITCODE -ne 0){throw 'Native evidence reconciliation failed.'}
    $checks.Add('Python phase events and JUnit, and original Dart, Flutter, TypeScript and Kotlin events, match the combined native results')
}
function Assert-Rejected([string]$Name,[scriptblock]$Action,[string]$MessagePattern) {
    $rejected=$false
    try {& $Action} catch {if($_.Exception.Message -notmatch $MessagePattern){throw};$rejected=$true}
    if(-not $rejected){throw "Invalid evidence was accepted: $Name"}
    $checks.Add($Name)
}
Assert-ReportCaseCatalog $repoRoot $cases
Assert-ReportDefectCatalog $repoRoot $cases
if(@($cases | Where-Object {Get-ReportDefectId $_}).Count){
    $badDefect=($cases | Where-Object {Get-ReportDefectId $_} | Select-Object -First 1) | ConvertTo-Json -Depth 20 | ConvertFrom-Json
    $badDefect.expected.defectId='NONEXISTENT-DEFECT'
    Assert-Rejected 'Unregistered defect ID' {Assert-ReportDefectCatalog $repoRoot @($badDefect)} 'Defect mapping mismatch'
}
$checks.Add('Reviewed catalog accepts distinct uppercase/lowercase password rules')
$extra=$cases[0] | ConvertTo-Json -Depth 20 | ConvertFrom-Json
$extra.id='Function1.UTCID999'
Assert-Rejected 'Duplicate case purpose' {Assert-ReportCaseCatalog $repoRoot (@($cases)+@($extra))} 'Duplicate reviewed case purpose'
$extra.coverageKey='Synthetic different label for the same inputs and assertions'
Assert-Rejected 'Duplicate case data despite a different label' {Assert-ReportCaseCatalog $repoRoot (@($cases)+@($extra))} 'Duplicate case inputs and confirmations'
$badPlacement=$cases[0] | ConvertTo-Json -Depth 20 | ConvertFrom-Json
$badPlacement.sourceFile='backend/FinMate.Tests/Integration/Invalid.cs'
Assert-Rejected 'Unit case outside the unit directory' {Assert-ReportCaseCatalog $repoRoot @($badPlacement)} 'Invalid unit-test placement'
$badMethod=$cases[0] | ConvertTo-Json -Depth 20 | ConvertFrom-Json
$badMethod.testMethod='NonexistentTestMethod'
Assert-Rejected 'Missing referenced test method' {Assert-ReportCaseCatalog $repoRoot @($badMethod)} 'Missing test method'
$badSetupField=$cases[0] | ConvertTo-Json -Depth 20 | ConvertFrom-Json
$badSetupField | Add-Member -MemberType NoteProperty -Name preconditionFields -Value @('NonexistentSetupInput') -Force
Assert-Rejected 'Precondition references a missing input field' {Assert-ReportCaseCatalog $repoRoot @($badSetupField)} 'Missing precondition input field'
$multiline=$results | ConvertTo-Json -Depth 8 | ConvertFrom-Json
foreach($result in $multiline){if($result.Output.StartsWith('REPORT_CASE ')){$result.Output="Additional diagnostic`n"+$result.Output+"`n"}}
Assert-ReportEvidence $cases $multiline $summary.fixtureSha256 $names
$checks.Add('Runtime fixture identity is read from multi-line diagnostic output')
$firstName=$cases[0].testName
$missing=@($results | Where-Object {$_.Name -cne $firstName})
Assert-Rejected 'Missing result' {Assert-ReportEvidence $cases $missing $summary.fixtureSha256 $names} 'exactly one result'
$duplicate=@($results)+@($results | Where-Object {$_.Name -ceq $firstName})
Assert-Rejected 'Duplicate result' {Assert-ReportEvidence $cases $duplicate $summary.fixtureSha256 $names} 'exactly one result'
if(@($cases | Where-Object {$_.sourceMode -eq 'executable-fixture'}).Count){Assert-Rejected 'Stale fixture hash' {Assert-ReportEvidence $cases $results ('0'*64) $names} 'SHA-256 mismatch'}
$skipped=$results | ConvertTo-Json -Depth 8 | ConvertFrom-Json
($skipped | Where-Object {$_.Name -ceq $firstName}).Outcome='NotExecuted'
Assert-Rejected 'Skipped report case' {Assert-ReportEvidence $cases $skipped $summary.fixtureSha256 $names} 'Skipped or unexecuted'
$unexpected=[PSCustomObject]@{Name='Unexpected.Unmapped.Test';Outcome='Passed';EndTime=$results[0].EndTime;Output='';Error=''}
Assert-Rejected 'Unmapped test result' {Assert-ReportEvidence $cases (@($results)+@($unexpected)) $summary.fixtureSha256 $names} 'Unmapped executed test'
$badLock=Read-ReportJson (Join-Path $repoRoot 'docs/unit-test-report/traceability-lock.json')
$badLock.files[0].sha256='0'*64
Assert-Rejected 'Changed reviewed source' {Assert-ReportLock $repoRoot $badLock} 'Reviewed source changed'
$failed=$results | ConvertTo-Json -Depth 8 | ConvertFrom-Json
($failed | Where-Object {$_.Name -ceq $firstName}).Outcome='Failed'
Assert-ReportEvidence $cases $failed $summary.fixtureSha256 $names
$checks.Add('A real Failed outcome remains valid evidence and is not relabeled Passed')
Write-ReportText (Join-Path $latest.folder 'verification-self-checks.json') ([ordered]@{passed=$checks.Count;checks=$checks.ToArray()} | ConvertTo-Json -Depth 5)
$manifest=@(Get-ChildItem -LiteralPath $latest.folder -Recurse -File | Where-Object {$_.Name -ne 'artifact-sha256.json'} | ForEach-Object {[PSCustomObject]@{path=$_.FullName.Substring($latest.folder.Length+1).Replace('\','/');sha256=Get-ReportHash $_.FullName}})
Write-ReportText (Join-Path $latest.folder 'artifact-sha256.json') ($manifest | ConvertTo-Json -Depth 6)
Write-Output ('Verification checks passed: '+$checks.Count)
$checks | ForEach-Object {Write-Output ('  '+$_)}
