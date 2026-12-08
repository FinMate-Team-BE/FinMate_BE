function ConvertTo-GuideCell([object]$Value) {
    if($null -eq $Value){return ''}
    return ([string]$Value).Replace('|','\|').Replace("`r",' ').Replace("`n",' ')
}

function Add-GuideTable($Lines,[object[]]$Headers,[object[]]$Rows) {
    $Lines.Add('| '+(($Headers | ForEach-Object {ConvertTo-GuideCell $_}) -join ' | ')+' |')
    $Lines.Add('| '+(($Headers | ForEach-Object {'---'}) -join ' | ')+' |')
    foreach($row in $Rows){
        if(@($row).Count -ne $Headers.Count){throw ('Markdown table width mismatch: '+($Headers -join ', '))}
        $Lines.Add('| '+(($row | ForEach-Object {ConvertTo-GuideCell $_}) -join ' | ')+' |')
    }
    $Lines.Add('')
}

function Resolve-GuideCheck([string]$Text,[object]$Case) {
    $properties=@($Case.expected.PSObject.Properties.Name)
    if('validationField' -in $properties){$Text=$Text.Replace('the specified field',[string]$Case.expected.validationField)}
    if('errorCode' -in $properties){$Text=$Text.Replace('the specified error code',[string]$Case.expected.errorCode)}
    if('passwordHash' -in $properties){$Text=$Text.Replace('the expected password hash','password hash '+$Case.expected.passwordHash).Replace('the hashed new password','password hash '+$Case.expected.passwordHash)}
    if('accessToken' -in $properties){
        $Text=$Text.Replace('the expected access token and raw refresh token',('access token '+$Case.expected.accessToken+' and raw refresh token '+$Case.expected.refreshToken))
        $Text=$Text.Replace('the expected refresh-token hash','refresh-token hash '+$Case.expected.refreshTokenHash)
    }
    if($Case.functionId -eq 'Function5' -and $Case.expected.outcome -eq 'Success'){
        if($Text -eq 'Preserve an existing email-verification timestamp.'){$Text=if($Case.input.alreadyVerified){'Preserve the existing EmailVerifiedAt timestamp.'}else{'Set EmailVerifiedAt during this execution.'}}
        if($Text.StartsWith('Revoke all refresh tokens and,')){$Text=if($Case.input.optionalServices){'Revoke all refresh and access tokens.'}else{'Revoke all refresh tokens.'}}
        if($Text.StartsWith('Record Auth.PasswordReset before')){$Text=if($Case.input.optionalServices){'Record Auth.PasswordReset before profile-cache invalidation.'}else{'Record Auth.PasswordReset once; no profile-cache service is configured.'}}
    }
    return $Text
}

function Get-GuideColumns([object[]]$Cases,[string]$Section) {
    $columns=New-Object System.Collections.Generic.List[object]
    $seen=New-Object 'System.Collections.Generic.Dictionary[string,object]' -ArgumentList ([StringComparer]::Ordinal)
    foreach($case in $Cases){
        $items=@()
        if($Section -eq 'Condition'){
            $items+=@($case.preconditions | ForEach-Object {[PSCustomObject]@{field='Precondition';value=[string]$_}})
            $items+=@(Get-ReportConditionInputProperties $case | Where-Object {-not ($case.functionId -eq 'Function1' -and $_.Name -eq 'termsVersion')} | ForEach-Object {[PSCustomObject]@{field=$_.Name;value=$(if(($case.PSObject.Properties.Name -contains 'valueLabels') -and (@($case.valueLabels.PSObject.Properties | ForEach-Object {$_.Name}) -contains $_.Name)){[string]$case.valueLabels.($_.Name)+': '+(Format-ReportValue $_.Value)}else{Format-ReportValue $_.Value})}})
        }else{
            $items+=@($case.expected.confirmations | ForEach-Object {[PSCustomObject]@{field=$_.field;value=Resolve-GuideCheck $_.value $case}})
        }
        foreach($item in $items){
            $key=$item.field+[char]31+$item.value
            if(-not $seen.ContainsKey($key)){
                $column=[PSCustomObject]@{field=$item.field;value=$item.value;caseIds=(New-Object System.Collections.Generic.List[string])}
                $columns.Add($column);$seen[$key]=$column
            }
            if(-not $seen[$key].caseIds.Contains($case.id)){$seen[$key].caseIds.Add($case.id)}
        }
    }
    return $columns.ToArray()
}

function Get-GuideValueLabel([string]$Value) {
    if($Value -eq '[empty string]'){return '""'}
    if($Value -match '^(Email\d+|Name\d+|Text\d+|QR[A-Za-z0-9]+|StateIssued|HandoffIssued|NamePadded|ColorPadded): (.+)$'){return $Matches[1]}
    if($Value -match '^\[(\d+) spaces\]$'){return 'Spaces'+$Matches[1]}
    return $Value
}

function Format-GuideInlineValue([string]$Value) {
    if($Value.Contains('`')){return '`` '+$Value+' ``'}
    if($Value -cne $Value.Trim() -or $Value.Contains('  ')){return '`'+($Value | ConvertTo-Json -Compress)+'`'}
    if($Value -eq '""' -or $Value -match '[<>]' -or $Value.Contains('\u0000') -or $Value.Contains('\t') -or $Value.Contains('\r') -or $Value.Contains('\n')){return '`'+$Value+'`'}
    return $Value
}

function Add-GuideValueLabels($Lines,[object[]]$Columns) {
    $rows=New-Object System.Collections.Generic.List[object]
    $seen=New-Object 'System.Collections.Generic.HashSet[string]' -ArgumentList ([StringComparer]::Ordinal)
    foreach($column in $Columns){
        $value=[string]$column.value;$label=Get-GuideValueLabel $value
        if($label -ceq $value -or -not $seen.Add($label)){continue}
        $meaning=if($value -eq '[empty string]'){'Empty string.'}
            elseif($value -match '^\[(\d+) spaces\]$'){$Matches[1]+' space characters.'}
            else{$value.Substring($value.IndexOf(': ')+2)}
        $rows.Add(@((Format-GuideInlineValue $label),(Format-GuideInlineValue $meaning)))
    }
    if($rows.Count){Add-GuideTable $Lines @('Value label','Meaning') $rows.ToArray()}
}

function Add-GuideSection($Lines,[string]$Name,[object[]]$Columns,[object[]]$Cases) {
    $Lines.Add('## '+$Name);$Lines.Add('')
    $fields=New-Object System.Collections.Generic.List[string]
    foreach($column in $Columns){if(-not $fields.Contains($column.field)){$fields.Add($column.field)}}
    $inventory=New-Object System.Collections.Generic.List[object]
    foreach($field in $fields){
        $values=@($Columns | Where-Object {$_.field -ceq $field} | ForEach-Object {Format-GuideInlineValue (Get-GuideValueLabel $_.value)})
        $inventory.Add(@(('**'+$field+'**'),($values -join '; ')))
    }
    $Columns=@(foreach($field in $fields){$Columns | Where-Object {$_.field -ceq $field}})
    Add-GuideTable $Lines @('Field','Values') $inventory.ToArray()
    Add-GuideValueLabels $Lines $Columns
    for($start=0;$start -lt $Columns.Count;$start+=7){
        $end=[Math]::Min($start+6,$Columns.Count-1)
        $part=@($Columns[$start..$end])
        $Lines.Add('### '+$Name+' O matrix '+(1+[int][Math]::Floor($start/7)));$Lines.Add('')
        $headers=@('UTCID')+@($part | ForEach-Object {'`'+$_.field+' = '+(Get-GuideValueLabel $_.value)+'`'})
        $rows=New-Object System.Collections.Generic.List[object]
        foreach($case in $Cases){$rows.Add(@($case.utcId)+@($part | ForEach-Object {if($_.caseIds.Contains($case.id)){'O'}else{''}}))}
        Add-GuideTable $Lines $headers $rows.ToArray()
    }
}

function Add-GuideResults($Lines,[object[]]$Cases,[object[]]$Evidence) {
    $Lines.Add('## Result');$Lines.Add('')
    $rows=New-Object System.Collections.Generic.List[object]
    for($i=0;$i -lt $Cases.Count;$i++){
        $result=$Evidence[$i]
        $defect=if($result.Outcome -eq 'Failed'){Get-ReportDefectId $Cases[$i]}else{''}
        $rows.Add(@($Cases[$i].utcId,$Cases[$i].type,$(if($result.Outcome -eq 'Passed'){'P'}else{'F'}),$defect))
    }
    Add-GuideTable $Lines @('UTCID','Type (N/A/B)','Passed/Failed','Defect ID') $rows.ToArray()
}

function Write-FunctionMarkdown([string]$RepoRoot,[string]$Folder,[object]$Function,[object[]]$Cases,[object[]]$Evidence,[string]$RunDirectory) {
    $lines=New-Object System.Collections.Generic.List[string]
    $lines.Add('# '+$Function.id+': '+$Function.className+'.'+$Function.functionName);$lines.Add('')
    Add-GuideSection $lines 'Condition' @(Get-GuideColumns $Cases 'Condition') $Cases
    Add-GuideSection $lines 'Confirm' @(Get-GuideColumns $Cases 'Confirm') $Cases
    Add-GuideResults $lines $Cases $Evidence
    $lines.Add('## Test code location');$lines.Add('')
    foreach($source in @($Cases.sourceFile | Sort-Object -Unique)){
        $path=(Join-Path $RepoRoot $source).Replace([char]92,[char]47)
        $lines.Add('- ['+$path+']('+ $path +')')
    }
    $lines.Add('')
    Write-ReportText (Join-Path $Folder ($Function.id+'.md')) (($lines -join "`r`n")+"`r`n")
}

function Write-GuideIndex([string]$Folder,[object[]]$Functions,[object[]]$Results,[string]$RunDirectory) {
    $lines=New-Object System.Collections.Generic.List[string]
    $lines.Add('# Unit test function guides');$lines.Add('')
    $rows=New-Object System.Collections.Generic.List[object]
    foreach($function in $Functions){
        $result=@($Results | Where-Object {$_.Function -eq $function.id})[0]
        $label=if($result.Cases -or (Test-Path -LiteralPath (Join-Path $Folder ($function.id+'.md')))){'['+$function.id+']('+$function.id+'.md)'}else{$function.id}
        $rows.Add(@($label,($function.className+'.'+$function.functionName)))
    }
    Add-GuideTable $lines @('Guide','Function') $rows.ToArray()
    Write-ReportText (Join-Path $Folder 'README.md') (($lines -join "`r`n")+"`r`n")
}
