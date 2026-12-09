param(
    [ValidateSet('all','first-five','first-twenty','first-fifty','next-thirty','first-hundred','next-fifty','last-sixty-seven','expanded')][string]$Scope='all',
    [Alias('Function')][ValidateRange(0,65525)][int]$FunctionNumber=0,
    [string]$GuideDirectory=''
)
$ErrorActionPreference='Stop'
$repoRoot=Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'unit-report/Verification.ps1')
. (Join-Path $PSScriptRoot 'unit-report/MarkdownGuide.ps1')
if(-not $GuideDirectory){$GuideDirectory=Join-Path (Split-Path -Parent $repoRoot) 'outputs/unittest_function_guide'}
$scopeLabel=if($FunctionNumber){'Function'+$FunctionNumber}else{$Scope}
$artifactRoot=Join-Path $repoRoot 'artifacts/unit-test-report'
$runId=[DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6)
$runDir=Join-Path $artifactRoot $runId
[System.IO.Directory]::CreateDirectory($runDir) | Out-Null
$summary=[ordered]@{schemaVersion=2;runId=$runId;scope=$scopeLabel;status='ERROR';eligibleForReport=$false;message='Run did not complete.'}
$exitCode=3
try {
    $casePath=Join-Path $repoRoot 'backend/FinMate.Tests/Fixtures/UnitReport/report-cases.json'
    $caseCatalog=Read-ReportJson $casePath
    $functionCatalog=Read-ReportJson (Join-Path $repoRoot 'docs/unit-test-report/functions.json')
    $allSupport=@(Read-ReportJson (Join-Path $repoRoot 'docs/unit-test-report/supporting-tests.json'))
    $lock=Read-ReportJson (Join-Path $repoRoot 'docs/unit-test-report/traceability-lock.json')
    Assert-ReportLock $repoRoot $lock
    $allFunctions=@($functionCatalog.functions)
    $limit=if($Scope -eq 'first-five'){5}elseif($Scope -eq 'first-twenty'){20}elseif($Scope -in @('first-fifty','next-thirty')){50}elseif($Scope -in @('first-hundred','next-fifty')){100}elseif($Scope -eq 'last-sixty-seven'){167}else{($allFunctions | Measure-Object number -Maximum).Maximum}
    $minimum=if($Scope -eq 'next-thirty'){21}elseif($Scope -eq 'next-fifty'){51}elseif($Scope -eq 'last-sixty-seven'){101}elseif($Scope -eq 'expanded'){168}else{1}
    $selected=@($allFunctions | Where-Object {if($FunctionNumber){$_.number -eq $FunctionNumber}else{$_.number -ge $minimum -and $_.number -le $limit}})
    $selectedIds=@($selected | ForEach-Object {$_.id})
    $support=@($allSupport | Where-Object {$_.functionId -in $selectedIds})
    $cases=@($caseCatalog.cases | Where-Object {$_.functionId -in $selectedIds})
    if($cases.Count -eq 0){throw 'No registered report cases in this scope.'}
    if(@($cases | Group-Object id | Where-Object {$_.Count -ne 1}).Count){throw 'Duplicate report case IDs.'}
    if(@($cases | Group-Object testName | Where-Object {$_.Count -ne 1}).Count){throw 'A test result is mapped to more than one report case.'}
    if(@($cases | Where-Object {$_.type -notin @('N','A','B')}).Count){throw 'Invalid N/A/B classification.'}
    Assert-ReportCaseCatalog $repoRoot $cases
    Assert-ReportDefectCatalog $repoRoot $cases
    $hash=Get-ReportHash $casePath
    Copy-Item -LiteralPath $casePath -Destination (Join-Path $runDir 'executed-case-catalog.json')
    $defectPath=Join-Path $repoRoot 'docs/unit-test-report/defects.json'
    if(Test-Path -LiteralPath $defectPath){Copy-Item -LiteralPath $defectPath -Destination (Join-Path $runDir 'defects.json')}
    $lock | ConvertTo-Json -Depth 8 | ForEach-Object {Write-ReportText (Join-Path $runDir 'source-lock.json') $_}
    Push-Location $repoRoot
    try {
        $commit=(& git rev-parse HEAD).Trim()
        $branch=(& git branch --show-current).Trim()
        $gitStatus=@(& git status --short)
        $environment=@(& dotnet --info)
        Write-ReportText (Join-Path $runDir 'environment.txt') (($environment -join "`r`n")+"`r`n")
        $dotnetCases=@($cases | Where-Object {(Get-ReportFramework $_) -eq 'dotnet'})
        $methods=@($dotnetCases | ForEach-Object {$_.testClass+'.'+$_.testMethod})+@($support | ForEach-Object {$_.testName})
        $filters=New-Object System.Collections.Generic.List[string]
        $currentFilter=''
        foreach($method in @($methods | Sort-Object -Unique)){
            $term='FullyQualifiedName='+$method
            if($currentFilter.Length+$term.Length+1 -gt 8000){$filters.Add($currentFilter);$currentFilter=''}
            $currentFilter=if($currentFilter){$currentFilter+'|'+$term}else{$term}
        }
        if($currentFilter){$filters.Add($currentFilter)}
        $log=Join-Path $runDir 'dotnet-test.log'
        $testExit=0;$batchPaths=New-Object System.Collections.Generic.List[string]
        for($i=0;$i -lt $filters.Count;$i++){
            $fileName='batch-'+($i+1).ToString('000')+'.trx'
            Write-Output ('Native test batch '+($i+1)+'/'+$filters.Count)
            $testArguments=@('test','backend/FinMate.Tests/FinMate.Tests.csproj','--filter',$filters[$i],'--logger',('trx;LogFileName='+$fileName),'--results-directory',$runDir,'--verbosity','minimal')
            if($i -gt 0){$testArguments+=@('--no-build','--no-restore')}
            # xUnit writes real failures to stderr. Keep those diagnostics; decide
            # test status from the exit code and TRX rather than a shell exception.
            try {
                $ErrorActionPreference='Continue'
                & dotnet @testArguments 2>&1 | ForEach-Object {$line=$_.ToString();Write-Output $line;Add-Content -LiteralPath $log -Value $line -Encoding utf8}
            } finally {$ErrorActionPreference='Stop'}
            if($LASTEXITCODE -ne 0){$testExit=1}
            $batchPath=Join-Path $runDir $fileName
            if(-not (Test-Path -LiteralPath $batchPath)){throw ('No native TRX for batch '+($i+1)+'. Build or test discovery failed.')}
            $batchPaths.Add($batchPath)
        }
        if($batchPaths.Count){Merge-ReportTrx $batchPaths.ToArray() (Join-Path $runDir 'results.trx')}
        $nativeCases=@($cases | Where-Object {(Get-ReportFramework $_) -ne 'dotnet'})
        Write-ReportText (Join-Path $runDir 'selected-functions.json') (ConvertTo-Json -InputObject @($selectedIds))
        if($nativeCases.Count){
            $python=Join-Path $repoRoot '.venv-unit-report/Scripts/python.exe'
            if(-not (Test-Path -LiteralPath $python)){throw 'Missing report Python environment; see docs/unit-test-report/README.txt.'}
            try {
                $ErrorActionPreference='Continue'
                & $python (Join-Path $PSScriptRoot 'unit-report/native_tests.py') --repo $repoRoot --run $runDir 2>&1 | ForEach-Object {Write-Output $_.ToString()}
            } finally {$ErrorActionPreference='Stop'}
            if($LASTEXITCODE -ne 0){$testExit=1}
            if(-not (Test-Path -LiteralPath (Join-Path $runDir 'native-results.json'))){throw 'No verified native Python/Dart evidence was produced.'}
        }
    } finally {Pop-Location}
    $trx=Join-Path $runDir 'results.trx'
    if($dotnetCases.Count -and -not (Test-Path -LiteralPath $trx)){throw 'No TRX result was produced. Build or test discovery failed.'}
    $assets=Join-Path $repoRoot 'backend/FinMate.Tests/obj/project.assets.json'
    if(Test-Path -LiteralPath $assets){Copy-Item -LiteralPath $assets -Destination (Join-Path $runDir 'resolved-dependencies.json')}
    $results=@(Read-AllReportResults $runDir)
    Assert-ReportLock $repoRoot $lock
    Assert-ReportEvidence $cases $results $hash @($support | ForEach-Object {$_.testName})
    $ledger=@()
    foreach($case in $cases) {
        $result=@($results | Where-Object {$_.Name -ceq $case.testName})[0]
        $ledger+=[PSCustomObject][ordered]@{Function=$case.functionId;UTCID=$case.utcId;Type=$case.type;Scenario=$case.scenario;Preconditions=($case.preconditions -join ' ');Input=($case.input | ConvertTo-Json -Compress -Depth 12);Expected=($case.expected | ConvertTo-Json -Compress -Depth 12);Result=$(if($result.Outcome -eq 'Passed'){'P'}else{'F'});DefectID=$(if($result.Outcome -eq 'Failed'){Get-ReportDefectId $case}else{''});ExecutedAt=$result.EndTime;TestName=$case.testName;TestSource=$case.sourceFile;SourceSHA256=Get-ReportHash (Join-Path $repoRoot $case.sourceFile);FixtureSHA256=$hash;TRX=$(if((Get-ReportFramework $case) -eq 'dotnet'){'results.trx'}else{'native-results.json'});Framework=Get-ReportFramework $case;Error=$result.Error}
    }
    $ledger | Export-Csv -LiteralPath (Join-Path $runDir 'cases.csv') -NoTypeInformation -Encoding UTF8
    Write-ReportText (Join-Path $runDir 'cases.json') ($ledger | ConvertTo-Json -Depth 12)
    $functionRows=@()
    foreach($function in $allFunctions) {
        $items=@($ledger | Where-Object {$_.Function -eq $function.id})
        $state=if($items.Count -eq 0){'PENDING'}elseif(@($items|Where-Object {$_.Result -eq 'F'}).Count){'FAILED'}else{'PASSED'}
        $functionRows+=[PSCustomObject]@{Function=$function.id;Requirement=$function.requirement;Status=$state;Passed=@($items|Where-Object {$_.Result -eq 'P'}).Count;Failed=@($items|Where-Object {$_.Result -eq 'F'}).Count;Cases=$items.Count;N=@($items|Where-Object {$_.Type -eq 'N'}).Count;A=@($items|Where-Object {$_.Type -eq 'A'}).Count;B=@($items|Where-Object {$_.Type -eq 'B'}).Count}
        if($items.Count) {
            $functionCases=@($cases | Where-Object {$_.functionId -eq $function.id})
            $functionResults=@($functionCases | ForEach-Object {$name=$_.testName;@($results|Where-Object {$_.Name -ceq $name})[0]})
            Write-FunctionGuide (Join-Path $runDir 'guides') $function $functionCases $functionResults
            Write-FunctionMarkdown $repoRoot (Join-Path $runDir 'markdown') $function $functionCases $functionResults $runDir
        }
    }
    # New report guides must reconcile independently with native evidence and
    # the reviewed code anchors before any guide is published or sent to Excel.
    & (Join-Path $repoRoot '.venv-unit-report/Scripts/python.exe') (Join-Path $PSScriptRoot 'unit-report/verify_guides.py') --repo $repoRoot --run $runDir
    if($LASTEXITCODE -ne 0){throw 'Markdown verification failed; guides are not eligible for Excel transfer.'}
    $functionRows | Export-Csv -LiteralPath (Join-Path $runDir 'functions.csv') -NoTypeInformation -Encoding UTF8
    $pending=@($selected | Where-Object {$id=$_.id;@($cases|Where-Object {$_.functionId -eq $id}).Count -eq 0}).Count
    $failed=@($results | Where-Object {$_.Outcome -ne 'Passed'}).Count
    $state=if($failed -or $testExit -ne 0){'FAILED'}elseif($pending){'INCOMPLETE'}else{'PASSED'}
    $summary=[ordered]@{schemaVersion=2;runId=$runId;scope=$scopeLabel;status=$state;eligibleForReport=$true;gitBranch=$branch;gitCommit=$commit;gitStatus=$gitStatus;fixtureSha256=$hash;selectedFunctions=$selected.Count;verifiedFunctions=@($functionRows|Where-Object {$_.Cases -gt 0}).Count;pendingSelectedFunctions=$pending;catalogFunctions=$allFunctions.Count;pendingCatalogFunctions=@($functionRows|Where-Object {$_.Cases -eq 0}).Count;executedTests=$results.Count;reportCases=$ledger.Count;supportingTests=($results.Count-$ledger.Count);passed=@($ledger|Where-Object {$_.Result -eq 'P'}).Count;failed=@($ledger|Where-Object {$_.Result -eq 'F'}).Count;guideDirectory=$GuideDirectory;message='P/F values come from this run. Registered cases are verified; pending functions have no report result.'}
    [System.IO.Directory]::CreateDirectory($GuideDirectory) | Out-Null
    foreach($guide in @(Get-ChildItem -LiteralPath (Join-Path $runDir 'markdown') -Filter 'Function*.md' -File)){
        Copy-Item -LiteralPath $guide.FullName -Destination (Join-Path $GuideDirectory $guide.Name)
    }
    Write-GuideIndex $GuideDirectory $allFunctions $functionRows $runDir
    $functionRows | Where-Object {$_.Cases -gt 0} | Format-Table Function,Status,Passed,Failed,Cases,N,A,B -AutoSize
    Write-Output ("Scope: {0}; report functions: {1}/{2}; pending in full catalog: {3}" -f $scopeLabel,$summary.verifiedFunctions,$summary.selectedFunctions,$summary.pendingCatalogFunctions)
    $exitCode=if($state -eq 'FAILED'){1}elseif($state -eq 'INCOMPLETE'){2}else{0}
} catch {
    $summary.status='ERROR';$summary.eligibleForReport=$false;$summary.message=$_.Exception.Message
    Write-Output ('Verification error: '+$_.Exception.Message)
    $exitCode=3
} finally {
    Write-ReportText (Join-Path $runDir 'summary.json') ($summary | ConvertTo-Json -Depth 12)
    Write-ReportText (Join-Path $artifactRoot 'latest.json') ([ordered]@{runId=$runId;folder=$runDir;scope=$scopeLabel;status=$summary.status;eligibleForReport=$summary.eligibleForReport;summary='summary.json'} | ConvertTo-Json)
    $fileManifest=@(Get-ChildItem -LiteralPath $runDir -Recurse -File | ForEach-Object {[PSCustomObject]@{path=$_.FullName.Substring($runDir.Length+1).Replace('\','/');sha256=Get-ReportHash $_.FullName}})
    Write-ReportText (Join-Path $runDir 'artifact-sha256.json') ($fileManifest | ConvertTo-Json -Depth 6)
    Write-Output ('Result: '+$summary.status)
    Write-Output ('Evidence: '+$runDir)
}
exit $exitCode
