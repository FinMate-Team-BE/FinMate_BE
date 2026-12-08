Set-StrictMode -Version 2.0

function Read-ReportJson([string]$Path) {
    return Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json
}

function Write-ReportText([string]$Path,[string]$Text) {
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path)) | Out-Null
    [System.IO.File]::WriteAllText($Path,$Text,(New-Object System.Text.UTF8Encoding($false)))
}

function Get-ReportHash([string]$Path) {
    $algorithm=[System.Security.Cryptography.SHA256]::Create()
    $stream=[System.IO.File]::OpenRead($Path)
    try {return [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace('-','').ToLowerInvariant()}
    finally {$stream.Dispose();$algorithm.Dispose()}
}

function Assert-ReportLock([string]$Root,[object]$Lock) {
    foreach($item in $Lock.files) {
        $path=Join-Path $Root $item.path
        if(-not (Test-Path -LiteralPath $path)){throw "Missing reviewed source: $($item.path)"}
        if((Get-ReportHash $path) -ne $item.sha256){throw "Reviewed source changed: $($item.path). Review the case mapping and refresh its lock before using report results."}
    }
}

function Read-ReportTrx([string]$Path) {
    [xml]$document=Get-Content -LiteralPath $Path -Raw -Encoding utf8
    $ns=New-Object System.Xml.XmlNamespaceManager($document.NameTable)
    $ns.AddNamespace('t','http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
    foreach($node in $document.SelectNodes('//t:UnitTestResult',$ns)) {
        $output=$node.SelectSingleNode('t:Output/t:StdOut',$ns)
        $error=$node.SelectSingleNode('t:Output/t:ErrorInfo/t:Message',$ns)
        [PSCustomObject]@{Name=[string]$node.testName;Outcome=[string]$node.outcome;EndTime=[string]$node.endTime;Output=$(if($output){$output.InnerText}else{''});Error=$(if($error){$error.InnerText}else{''})}
    }
}

function Merge-ReportTrx([string[]]$Paths,[string]$OutputPath) {
    if($Paths.Count -eq 1){Copy-Item -LiteralPath $Paths[0] -Destination $OutputPath;return}
    $documents=@($Paths | ForEach-Object {[xml](Get-Content -LiteralPath $_ -Raw -Encoding utf8)})
    [xml]$merged=$documents[0].CloneNode($true)
    $namespace='http://microsoft.com/schemas/VisualStudio/TeamTest/2010'
    $ns=New-Object System.Xml.XmlNamespaceManager($merged.NameTable);$ns.AddNamespace('t',$namespace)
    foreach($section in @('Results','TestDefinitions','TestEntries')){
        $destination=$merged.SelectSingleNode('/t:TestRun/t:'+$section,$ns)
        $destination.RemoveAll()
        foreach($document in $documents){
            $sourceNs=New-Object System.Xml.XmlNamespaceManager($document.NameTable);$sourceNs.AddNamespace('t',$namespace)
            foreach($node in $document.SelectSingleNode('/t:TestRun/t:'+$section,$sourceNs).ChildNodes){
                $null=$destination.AppendChild($merged.ImportNode($node,$true))
            }
        }
    }
    $counters=$merged.SelectSingleNode('/t:TestRun/t:ResultSummary/t:Counters',$ns)
    foreach($attribute in @($counters.Attributes)){
        $sum=0L
        foreach($document in $documents){$sourceNs=New-Object System.Xml.XmlNamespaceManager($document.NameTable);$sourceNs.AddNamespace('t',$namespace);$sum+=[long]$document.SelectSingleNode('/t:TestRun/t:ResultSummary/t:Counters',$sourceNs).GetAttribute($attribute.Name)}
        $counters.SetAttribute($attribute.Name,[string]$sum)
    }
    $summary=$merged.SelectSingleNode('/t:TestRun/t:ResultSummary',$ns)
    $summary.SetAttribute('outcome',$(if([long]$counters.GetAttribute('failed') -gt 0){'Failed'}else{'Completed'}))
    $times=$merged.SelectSingleNode('/t:TestRun/t:Times',$ns)
    $lastNs=New-Object System.Xml.XmlNamespaceManager($documents[-1].NameTable);$lastNs.AddNamespace('t',$namespace)
    $times.SetAttribute('finish',$documents[-1].SelectSingleNode('/t:TestRun/t:Times',$lastNs).GetAttribute('finish'))
    $merged.Save($OutputPath)
}

function Assert-ReportEvidence([object[]]$Cases,[object[]]$Results,[string]$FixtureHash,[string[]]$SupportingNames) {
    $allowed=@($Cases | ForEach-Object {$_.testName})+@($SupportingNames)
    foreach($result in $Results) {
        if($result.Name -notin $allowed){throw "Unmapped executed test: $($result.Name)"}
    }
    foreach($case in $Cases) {
        $matches=@($Results | Where-Object {$_.Name -ceq $case.testName})
        if($matches.Count -ne 1){throw "Expected exactly one result for $($case.id); found $($matches.Count)."}
        if($matches[0].Outcome -notin @('Passed','Failed')){throw "Skipped or unexecuted report case: $($case.id)"}
        if($case.sourceMode -eq 'executable-fixture') {
            $traces=@()
            foreach($line in ($matches[0].Output -split '\r?\n')) {
                if($line.StartsWith('REPORT_CASE ')){$traces+=($line.Substring(12) | ConvertFrom-Json)}
            }
            if($traces.Count -ne 1 -or $traces[0].caseId -cne $case.id -or $traces[0].fixtureSha256 -cne $FixtureHash){throw "Fixture identity or SHA-256 mismatch for $($case.id)."}
        }
    }
    foreach($name in $SupportingNames){
        $matches=@($Results | Where-Object {$_.Name -ceq $name})
        if($matches.Count -ne 1 -or $matches[0].Outcome -notin @('Passed','Failed')){throw "Missing, duplicate or unexecuted supporting test: $name"}
    }
}

function Get-ReportFramework([object]$Case) {
    if($Case.PSObject.Properties.Name -contains 'framework'){return [string]$Case.framework}
    return 'dotnet'
}

function Get-ReportConditionInputProperties([object]$Case) {
    $setupFields=@()
    if($Case.PSObject.Properties.Name -contains 'preconditionFields'){$setupFields=@($Case.preconditionFields)}
    $Case.input.PSObject.Properties | Where-Object {$_.Name -notin $setupFields}
}

function Read-AllReportResults([string]$Folder) {
    $trx=Join-Path $Folder 'results.trx'
    if(Test-Path -LiteralPath $trx){Read-ReportTrx $trx}
    $native=Join-Path $Folder 'native-results.json'
    if(Test-Path -LiteralPath $native){$nativeRows=Read-ReportJson $native;foreach($row in $nativeRows){Write-Output $row}}
}

function Assert-ReportCaseCatalog([string]$Root,[object[]]$Cases) {
    foreach($case in $Cases){
        if($case.sourceMode -notin @('reviewed-linked-test','executable-fixture')){throw "Invalid source mode: $($case.id)"}
        if(-not $case.coverageKey){throw "Missing reviewed coverage purpose: $($case.id)"}
        if($case.PSObject.Properties.Name -contains 'preconditionFields'){
            foreach($field in $case.preconditionFields){
                if($field -notin @($case.input.PSObject.Properties.Name)){throw "Missing precondition input field: $($case.id).$field"}
            }
        }
        if((Get-ReportFramework $case) -notin @('dotnet','pytest','dart','flutter','typescript','kotlin')){throw ('Invalid framework: '+$case.id)}
        $validPlacement=if((Get-ReportFramework $case) -eq 'pytest'){$case.sourceFile -match '^(ai-service/tests/unit/|ocr-service/tests/|stt-service/tests/unit/)'}else{$case.sourceFile.StartsWith('backend/FinMate.Tests/Unit/')}
        if(-not $validPlacement){throw "Invalid unit-test placement: $($case.sourceFile)"}
        $source=Join-Path $Root $case.sourceFile
        if(-not (Test-Path -LiteralPath $source)){throw "Missing test code: $($case.sourceFile)"}
        $text=Get-Content -LiteralPath $source -Raw -Encoding utf8
        if($text -notmatch ('\b'+[regex]::Escape($case.testMethod)+'\s*\(')){throw "Missing test method: $($case.testMethod)"}
        if(@($case.expected.confirmations).Count -eq 0){throw "Missing reviewed confirmations: $($case.id)"}
    }
    $purposes=@($Cases | Group-Object -Property functionId,coverageKey | Where-Object {$_.Count -gt 1})
    if($purposes.Count){throw "Duplicate reviewed case purpose: $($purposes[0].Name)"}
    $signatures=@($Cases | ForEach-Object {[PSCustomObject]@{id=$_.id;key=($_.functionId+'|'+($_.input|ConvertTo-Json -Compress -Depth 15)+'|'+($_.expected.confirmations|ConvertTo-Json -Compress -Depth 15))}})
    $duplicates=@($signatures | Group-Object key -CaseSensitive | Where-Object {$_.Count -gt 1})
    if($duplicates.Count){throw "Duplicate case inputs and confirmations: $($duplicates[0].Group.id -join ', ')"}
}

function Format-ReportValue($Value) {
    if($null -eq $Value){return 'null'}
    if($Value -is [bool]){return $Value.ToString().ToLowerInvariant()}
    $text=[string]$Value
    if($text.Length -eq 0){return '[empty string]'}
    if($text -match '^ +$'){return ('['+$text.Length+' spaces]')}
    if($text -match '^a+@example\.com$' -and $text.Length -gt 100){return ('Email'+$text.Length+': '+($text.Length-12)+' letters a followed by @example.com')}
    if($text -match '^A+$' -and $text.Length -ge 100){return ('Name'+$text.Length+': '+$text.Length+' letters A')}
    if($text -match '^x+$' -and $text.Length -ge 100){return ('Text'+$text.Length+': '+$text.Length+' letters x')}
    return $text.Replace([string][char]0,'\u0000').Replace("`t",'\t').Replace("`r",'\r').Replace("`n",'\n')
}

function Get-ReportDefectId([object]$Case) {
    if($Case.expected.PSObject.Properties.Name -contains 'defectId'){return [string]$Case.expected.defectId}
    return ''
}

function Assert-ReportDefectCatalog([string]$Root,[object[]]$Cases) {
    $linked=@($Cases | Where-Object {Get-ReportDefectId $_})
    if(-not $linked.Count){return}
    $path=Join-Path $Root 'docs/unit-test-report/defects.json'
    if(-not (Test-Path -LiteralPath $path)){throw 'Missing defect register.'}
    $defects=@((Read-ReportJson $path).defects)
    if(@($defects | Group-Object id | Where-Object {$_.Count -ne 1}).Count){throw 'Duplicate defect ID.'}
    foreach($case in $linked){
        $matched=@($defects | Where-Object {$_.id -ceq $case.expected.defectId})
        if($matched.Count -ne 1 -or $matched[0].caseId -cne $case.id -or $matched[0].testName -cne $case.testName -or $matched[0].sourceFile -cne $case.sourceFile){throw ('Defect mapping mismatch: '+$case.id)}
    }
}

function Get-ReportChecks([object]$Case) {
    $checks=@()
    $outcome=[string]$Case.expected.outcome
    foreach($check in $Case.expected.checks) {
        $text=[string]$check
        if($Case.expected.PSObject.Properties.Name -contains 'validationField'){$text=$text.Replace('the specified field',[string]$Case.expected.validationField)}
        if($Case.expected.PSObject.Properties.Name -contains 'errorCode'){$text=$text.Replace('the specified error code',[string]$Case.expected.errorCode)}
        if($Case.expected.PSObject.Properties.Name -contains 'passwordHash'){
            $text=$text.Replace('the expected password hash','password hash '+$Case.expected.passwordHash).Replace('the hashed new password','password hash '+$Case.expected.passwordHash)
        }
        if($Case.expected.PSObject.Properties.Name -contains 'accessToken'){
            $text=$text.Replace('the expected access token and raw refresh token',('access token '+$Case.expected.accessToken+' and raw refresh token '+$Case.expected.refreshToken))
            $text=$text.Replace('the expected refresh-token hash','refresh-token hash '+$Case.expected.refreshTokenHash)
        }
        if($Case.functionId -eq 'Function5' -and $outcome -eq 'Success') {
            if($text -eq 'Preserve an existing email-verification timestamp.'){$text=if($Case.input.alreadyVerified){'Preserve the existing EmailVerifiedAt timestamp.'}else{'Set EmailVerifiedAt to a timestamp within this execution.'}}
            if($text.StartsWith('Revoke all refresh tokens and,')){$text=if($Case.input.optionalServices){'Revoke all refresh tokens and all access tokens.'}else{'Revoke all refresh tokens.'}}
            if($text.StartsWith('Record Auth.PasswordReset before')){$text=if($Case.input.optionalServices){'Record Auth.PasswordReset before attempting profile-cache invalidation.'}else{'Record Auth.PasswordReset once; the profile-cache service is not configured.'}}
        }
        $checks+=$text
    }
    if($outcome -eq 'Success'){
        if(($checks -join ' ') -notmatch 'completes without an exception'){$checks=@('Function completes without an exception.')+$checks}
    }
    elseif($outcome -eq 'CompletionOrRequestCancellation'){$checks=@('Completion or OperationCanceledException is allowed after commit; security effects must still complete.')+$checks}
    elseif(($checks -join ' ').IndexOf($outcome,[StringComparison]::Ordinal) -lt 0){$checks=@('Throw '+$outcome+'.')+$checks}
    return @($checks | Select-Object -Unique)
}

function New-ReportMatrix([object[]]$Cases) {
    $rows=New-Object System.Collections.Generic.List[object]
    foreach($precondition in @($Cases | ForEach-Object {$_.preconditions} | Select-Object -Unique)){
        $rows.Add(@('Condition','Precondition',$precondition)+@($Cases|ForEach-Object {if($precondition -cin $_.preconditions){'O'}else{''}}))
    }
    $keys=New-Object System.Collections.Generic.List[string]
    foreach($case in $Cases){foreach($p in @(Get-ReportConditionInputProperties $case)){if(-not $keys.Contains($p.Name)){$keys.Add($p.Name)}}}
    foreach($key in $keys) {
        $values=@($Cases | ForEach-Object {if($_.input.PSObject.Properties.Name -contains $key){Format-ReportValue $_.input.$key}else{'[not configured in this case]'}} | Select-Object -Unique)
        foreach($value in $values) {
            $row=@('Condition',$key,$value)
            foreach($case in $Cases){$current=if($case.input.PSObject.Properties.Name -contains $key){Format-ReportValue $case.input.$key}else{'[not configured in this case]'};$row+= $(if($current -ceq $value){'O'}else{''})}
            $rows.Add($row)
        }
    }
    $checks=@($Cases | ForEach-Object {Get-ReportChecks $_} | Select-Object -Unique)
    foreach($check in $checks) {
        $row=@('Confirm','Expected result',$check)
        foreach($case in $Cases){$row+=$(if($check -cin @(Get-ReportChecks $case)){'O'}else{''})}
        $rows.Add($row)
    }
    return $rows.ToArray()
}

function Write-FunctionGuide([string]$Folder,[object]$Function,[object[]]$Cases,[object[]]$Evidence) {
    $id=$Function.id
    $headers=@('Section','Parameter','Value')+@($Cases | ForEach-Object {$_.utcId})
    $matrix=@(New-ReportMatrix $Cases)
    $lines=@(($headers -join "`t"))+@($matrix | ForEach-Object {$_ -join "`t"})
    $typeRow=@('Result','Type','')+@($Cases | ForEach-Object {$_.type})
    $outcomeRow=@('Result','Passed/Failed','')+@($Evidence | ForEach-Object {if($_.Outcome -eq 'Passed'){'P'}else{'F'}})
    $dateRow=@('Result','Executed Date','')+@($Evidence | ForEach-Object {[DateTimeOffset]::Parse($_.EndTime).ToOffset([TimeSpan]::FromHours(7)).ToString('dd/MM/yyyy')})
    $lines+=($typeRow -join "`t");$lines+=($outcomeRow -join "`t");$lines+=($dateRow -join "`t")
    $defectRow=@('Result','Defect ID','')+@(for($i=0;$i -lt $Cases.Count;$i++){if($Evidence[$i].Outcome -eq 'Failed'){Get-ReportDefectId $Cases[$i]}else{''}})
    $lines+=($defectRow -join "`t")
    Write-ReportText (Join-Path $Folder ($id+'-matrix.tsv')) (($lines -join "`r`n")+"`r`n")
    $passed=@($Evidence | Where-Object {$_.Outcome -eq 'Passed'}).Count
    $failed=@($Evidence | Where-Object {$_.Outcome -eq 'Failed'}).Count
    $text=@("$id - $($Function.requirement)",'',"Function Code: $id",("Function Name: "+$Function.className+'.'+$Function.functionName),"Lines of code: $($Function.physicalLoc) (physical lines, including declaration, braces, comments and blank lines)","Source: $($Function.productionSource):$($Function.startLine)-$($Function.endLine)","Test requirement: $($Function.description)","Created By: [your name]","Executed By: [the person who runs the command]",'',"Passed: $passed; Failed: $failed; Untested: 0; Total: $($Cases.Count)","N: $(@($Cases|Where-Object {$_.type -eq 'N'}).Count); A: $(@($Cases|Where-Object {$_.type -eq 'A'}).Count); B: $(@($Cases|Where-Object {$_.type -eq 'B'}).Count)",'',"Use $id-matrix.tsv to place the O markers in the template.",'The Parameter and Value columns become the row labels; UTCID columns become test columns.','Add rows or test columns when necessary. Keep one function per worksheet.','Input values include mock configuration. [not configured in this case] means the test did not arrange that field.','Long-string labels are exact definitions; full values are available in cases.csv and the source fixture.','Keep the template count formulas and extend their ranges when adding test columns.','Normal/Boundary/Abnormal types follow the supplied guideline: valid limit values are Boundary; values beyond a limit are Abnormal.','')
    for($i=0;$i -lt $Cases.Count;$i++) {
        $case=$Cases[$i];$result=$Evidence[$i]
        $inputs=@($case.input.PSObject.Properties | ForEach-Object {$_.Name+' = '+(Format-ReportValue $_.Value)}) -join '; '
        $text+=@("$($case.utcId) - $($case.scenario)","Type: $($case.type); Result: $($result.Outcome)","Preconditions: $($case.preconditions -join ' ')","Inputs: $inputs",("Confirmation: "+((Get-ReportChecks $case) -join ' ')),"Code: $($case.sourceFile) -> $($case.testMethod)","Executed test: $($case.testName)",'')
    }
    Write-ReportText (Join-Path $Folder ($id+'-guide.txt')) (($text -join "`r`n")+"`r`n")
}
