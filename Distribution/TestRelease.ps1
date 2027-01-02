#requires -Version 7
# In-memory GitHub API fixture. The only network command used by Release.ps1 is shadowed below.
param([Parameter(Mandatory)][string]$Assets)
$ErrorActionPreference='Stop'
$fixture=Get-Content "$Assets/manifest.json" -Raw|ConvertFrom-Json
$state=@{}
function Invoke-RestMethod {
    param($Uri,$Method='Get',$Headers,$ContentType,$Body,$InFile)
    if($Uri -like '*/commits/main'){
        $state.headChecks++
        $bad=$state.mode -eq 'stale' -or ($state.mode -eq 'race' -and $state.headChecks -gt 1)
        return @{sha=if($bad){'stale'}else{$fixture.commit}}
    }
    if($Uri -like '*releases?per_page=*'){
        if($state.mode -eq 'newer'){return @(@{tag_name='v9999.1.1'})}
        $number=[version]$fixture.version
        if($number.Build -gt 0){return @(@{tag_name="v$($number.Major).$($number.Minor).$($number.Build-1)"})}
        return @(@{tag_name='v0.2.0-rebuild'})
    }
    if($Uri -like '*/matching-refs/tags/*'){
        if($state.mode -eq 'duplicate'){return @(@{ref="refs/tags/v$($fixture.version)"})}
        return @()
    }
    if($Uri -like '*/releases' -and $Method -eq 'Post'){
        $state.draft=$Body|ConvertFrom-Json -AsHashtable
        if(!$state.draft.draft -or $state.draft.target_commitish -ne $fixture.commit){throw 'Bad draft'}
        $state.draft.id=1
        $state.draft.assets=@()
        return $state.draft
    }
    if($Uri -like '*/releases/1/assets?name=*'){
        $name=Split-Path $InFile -Leaf
        $hash=(Get-FileHash $InFile).Hash.ToLowerInvariant()
        if($state.mode -eq 'corrupt'){$hash='bad'}
        $asset=@{name=$name;digest="sha256:$hash";state='uploaded'}
        $state.draft.assets+=@($asset)
        return $asset
    }
    if($Uri -like '*/releases/1'){
        if($Method -eq 'Get'){return $state.draft}
        if($Method -eq 'Patch' -and $state.draft.assets.Count -eq 4){
            $state.published=$true
            return @{draft=$false;prerelease=$false;tag_name=$state.draft.tag_name;html_url='fixture'}
        }
    }
    throw "Unexpected fixture call $Method $Uri"
}
$vars=@{GITHUB_TOKEN='fixture';GITHUB_ACTIONS='true';GITHUB_REF='refs/heads/main';GITHUB_SHA=$fixture.commit;
 GITHUB_REPOSITORY='Unity-Games-The-Last-Civilization/The-Last-Civilization';TLC_RELEASE_ENABLED='true'}
$prior=@{}
try {
    foreach($key in $vars.Keys){$prior[$key]=[Environment]::GetEnvironmentVariable($key);[Environment]::SetEnvironmentVariable($key,$vars[$key])}
    $cases=[ordered]@{stale='Stale or invalid main commit';duplicate='Tag already exists';newer='Unexpected manifest';
        corrupt='Check draft asset Windows-x64.zip';race='Stale or invalid main commit';disabled='Publishing disabled';valid=''}
    foreach($mode in $cases.Keys){
        $state=@{mode=$mode;headChecks=0;published=$false}
        $env:TLC_RELEASE_ENABLED=if($mode -eq 'disabled'){'false'}else{'true'}
        $reason=''
        try{& "$PSScriptRoot/Release.ps1" -Assets $Assets -Commit $fixture.commit -Publish|Out-Null}
        catch{$reason=$_.Exception.Message}
        if($reason -cne $cases[$mode] -or $state.published -ne ($mode -eq 'valid')){throw "FAIL $mode $reason"}
        "PASS mock $mode publish=$($state.published) $reason"
    }
}finally{foreach($key in $prior.Keys){[Environment]::SetEnvironmentVariable($key,$prior[$key])}}
