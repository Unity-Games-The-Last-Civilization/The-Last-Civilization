#requires -Version 7
param([Parameter(Mandatory)][string]$Commit,[string]$Assets,[switch]$Publish)
$ErrorActionPreference='Stop'
$repo='Unity-Games-The-Last-Civilization/The-Last-Civilization'
$api="https://api.github.com/repos/$repo"
$headers=@{Accept='application/vnd.github+json'}
if($env:GITHUB_TOKEN){$headers.Authorization="Bearer $env:GITHUB_TOKEN"}
function Get-DistributionVersion {
    $head=Invoke-RestMethod "$api/commits/main" -Headers $headers
    if($head.sha -cne $Commit -or $Commit -cnotmatch '^[a-f0-9]{40}$'){throw 'Stale or invalid main commit'}
    $page=1
    $highest=$null
    do{
        $batch=Invoke-RestMethod "$api/releases?per_page=100&page=$page" -Headers $headers
        foreach($item in $batch){
            if(!$item.draft -and !$item.prerelease -and $item.tag_name -cmatch '^v(\d+\.\d+\.\d+)$'){
                $number=[version]$Matches[1]
                if(!$highest -or $number -gt $highest){$highest=$number}
            }
        }
        $page++
    }while($batch.Count -eq 100)
    $version=if($highest){"$($highest.Major).$($highest.Minor).$($highest.Build+1)"}else{'1.0.0'}
    $refs=Invoke-RestMethod "$api/git/matching-refs/tags/v$version" -Headers $headers
    if($refs.ref -contains "refs/tags/v$version"){throw 'Tag already exists'}
    return $version
}
$version=Get-DistributionVersion
if(!$Assets){
    if($Publish){throw 'Missing assets'}
    return $version
}
$m=Get-Content "$Assets/manifest.json" -Raw|ConvertFrom-Json
$files=@('Windows-x64.zip','最後的文明.exe','manifest.json','SHA256SUMS.txt')
$base="https://github.com/$repo/releases/download/v$version"
if($m.version -cne $version -or $m.commit -cne $Commit -or $m.platform -cne 'Windows-x64' -or
   $m.url -cne "$base/Windows-x64.zip" -or $m.launcherUrl -cne "$base/$([uri]::EscapeDataString($files[1]))" -or
   $m.size -ne (Get-Item "$Assets/Windows-x64.zip").Length -or $m.size -ge 2GB){throw 'Unexpected manifest'}
$sums=@{}
$checks=Get-Content "$Assets/SHA256SUMS.txt"
foreach($file in $files){
    $sums[$file]=(Get-FileHash -LiteralPath "$Assets/$file").Hash.ToLowerInvariant()
    if($file -ne 'SHA256SUMS.txt' -and $checks -cnotcontains "$($sums[$file])  $file"){throw "Mismatch $file"}
}
if($m.sha256 -cne $sums[$files[0]] -or $m.launcherSha256 -cne $sums[$files[1]]){throw 'Digest mismatch'}
if(!$Publish){return "DRY RUN v$version $Commit $($m.size) bytes"}
if($env:GITHUB_ACTIONS -cne 'true' -or $env:GITHUB_REF -cne 'refs/heads/main' -or $env:GITHUB_SHA -cne $Commit -or
   $env:GITHUB_REPOSITORY -cne $repo -or $env:TLC_RELEASE_ENABLED -cne 'true' -or !$env:GITHUB_TOKEN){throw 'Publishing disabled'}
$body=@{tag_name="v$version";target_commitish=$Commit;draft=$true;prerelease=$false;name="最後的文明 v$version";
    body="Windows x64 · $Commit — 請將「最後的文明.exe」放入獨立可寫入資料夾後執行。手動安裝時，請將 Windows-x64.zip 解壓至同層 Game 資料夾。"}|ConvertTo-Json
$draft=Invoke-RestMethod "$api/releases" -Headers $headers -Method Post -ContentType 'application/json; charset=utf-8' -Body $body
if(!$draft.draft -or $draft.tag_name -cne "v$version"){throw 'Unexpected draft'}
foreach($file in $files){
    $url="https://uploads.github.com/repos/$repo/releases/$($draft.id)/assets?name=$([uri]::EscapeDataString($file))"
    $asset=Invoke-RestMethod $url -Headers $headers -Method Post -ContentType 'application/octet-stream' -InFile "$Assets/$file"
    if($asset.name -cne $file -or $asset.state -ne 'uploaded' -or $asset.digest -cne "sha256:$($sums[$file])"){throw "Check draft asset $file"}
}
$check=Invoke-RestMethod "$api/releases/$($draft.id)" -Headers $headers
if(!$check.draft -or $check.target_commitish -cne $Commit -or $check.tag_name -cne "v$version" -or
    $check.assets.Count -ne $files.Count -or (Get-DistributionVersion) -cne $version){throw 'Review draft and current main'}
foreach($file in $files){
    $asset=@($check.assets|Where-Object name -CEQ $file)
    if($asset.Count -ne 1 -or $asset[0].digest -cne "sha256:$($sums[$file])"){throw "Draft changed $file"}
}
$published=Invoke-RestMethod "$api/releases/$($draft.id)" -Headers $headers -Method Patch -ContentType 'application/json' -Body '{"draft":false,"prerelease":false,"make_latest":"true"}'
if($published.draft -or $published.prerelease -or $published.tag_name -cne "v$version"){throw 'Review published state'}
$published.html_url
