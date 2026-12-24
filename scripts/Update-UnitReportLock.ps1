param([switch]$Reviewed)
$ErrorActionPreference='Stop'
if(-not $Reviewed){throw 'Review the fixture values, assertions and case-to-test mapping first; then pass -Reviewed.'}
$repoRoot=Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'unit-report/Verification.ps1')
$caseFile='backend/FinMate.Tests/Fixtures/UnitReport/report-cases.json'
$catalog=Read-ReportJson (Join-Path $repoRoot $caseFile)
$paths=@($catalog.cases | ForEach-Object {$_.sourceFile})+@($caseFile,'backend/FinMate.Tests/Fixtures/UnitReport/UnitReportCaseData.cs','backend/FinMate.Tests/FinMate.Tests.csproj','docs/unit-test-report/functions.json','docs/unit-test-report/supporting-tests.json','scripts/runtest.ps1','scripts/unit-report/Verification.ps1','scripts/unit-report/MarkdownGuide.ps1')
$paths+=@(Get-ChildItem -LiteralPath (Join-Path $repoRoot 'backend/FinMate.Tests/Fixtures') -Filter '*.cs' -Recurse -File |
    Where-Object {$_.FullName -notmatch '[/\\](bin|obj)[/\\]'} |
    ForEach-Object {$_.FullName.Substring($repoRoot.Length+1).Replace([char]92,[char]47)})
foreach($area in @('FinMate.Application','FinMate.Domain')){
    $paths+=@(Get-ChildItem -LiteralPath (Join-Path $repoRoot ('backend/'+$area)) -Filter '*.cs' -Recurse -File |
        Where-Object {$_.FullName -notmatch '[/\\](bin|obj)[/\\]'} |
        ForEach-Object {$_.FullName.Substring($repoRoot.Length+1).Replace([char]92,[char]47)})
}
$paths+=@('backend/FinMate.Infrastructure/Caching/InMemoryCacheService.cs','backend/FinMate.Infrastructure/Caching/AccessTokenRevocationStore.cs','backend/FinMate.Infrastructure/ExternalServices/BCryptPasswordHasher.cs')
$paths+=@('scripts/unit-report/native_tests.py','scripts/unit-report/kotlin-report.init.gradle','../FinMate_FE_Mobile/lib/features/qr_transfers/domain/vietqr_payload.dart')
$paths+=@('scripts/unit-report/verify_guides.py')
$functionCatalog=Read-ReportJson (Join-Path $repoRoot 'docs/unit-test-report/functions.json')
$paths+=@($functionCatalog.functions | Where-Object {$_.productionSource} | ForEach-Object {$_.productionSource})
if(Test-Path -LiteralPath (Join-Path $repoRoot 'docs/unit-test-report/active-report.json')){$paths+=@('docs/unit-test-report/active-report.json')}
if(Test-Path -LiteralPath (Join-Path $repoRoot 'docs/unit-test-report/reviews')){
    $paths+=@(Get-ChildItem -LiteralPath (Join-Path $repoRoot 'docs/unit-test-report/reviews') -Filter '*.json' -File | ForEach-Object {$_.FullName.Substring($repoRoot.Length+1).Replace([char]92,[char]47)})
}
foreach($service in @('ai-service','ocr-service','stt-service')){
    $paths+=@(Get-ChildItem -LiteralPath (Join-Path $repoRoot $service) -Recurse -File |
        Where-Object {$_.FullName -notmatch '[/\\](__pycache__|.venv[^/\\]*|artifacts|storage|.pytest_cache)[/\\]' -and ($_.Extension -eq '.py' -or $_.Name -in @('requirements.txt','pyproject.toml','pytest.ini','conftest.py'))} |
        ForEach-Object {$_.FullName.Substring($repoRoot.Length+1).Replace([char]92,[char]47)})
}
$paths+=@(Get-ChildItem -LiteralPath (Join-Path $repoRoot 'ai-service/app/data') -Recurse -File -Filter '*.json' | ForEach-Object {$_.FullName.Substring($repoRoot.Length+1).Replace([char]92,[char]47)})
$defectFile='docs/unit-test-report/defects.json'
if(Test-Path -LiteralPath (Join-Path $repoRoot $defectFile)){$paths+=@($defectFile)}
$files=@($paths | Sort-Object -Unique | ForEach-Object {[PSCustomObject]@{path=$_;sha256=Get-ReportHash (Join-Path $repoRoot $_)}})
$lock=[ordered]@{schemaVersion=2;reviewedAtUtc=[DateTimeOffset]::UtcNow.ToString('o');reviewBasis='Case inputs, asserted outcomes, duplicate purposes and selectors reviewed against test code. Fixture cases emit their identity at runtime. Application/domain source hashes pin build dependencies; they do not claim every dependency received a semantic code review.';files=$files}
Write-ReportText (Join-Path $repoRoot 'docs/unit-test-report/traceability-lock.json') ($lock | ConvertTo-Json -Depth 8)
Write-Output ('Locked '+$files.Count+' reviewed files.')
