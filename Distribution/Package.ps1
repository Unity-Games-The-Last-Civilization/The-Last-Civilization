#requires -Version 7
param([Parameter(Mandatory)][string]$ProjectCopy,[Parameter(Mandatory)][string]$OutputRoot,
      [Parameter(Mandatory)][string]$Tools,[Parameter(Mandatory)][string]$Commit,
      [Parameter(Mandatory)][ValidatePattern('^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$')][string]$Version)
$ErrorActionPreference='Stop'
if((Get-Content "$ProjectCopy\source.txt") -cne $Commit -or $Commit -cnotmatch '^[a-f0-9]{40}$'){throw 'Commit mismatch'}
$install="$OutputRoot\最後的文明"
$release="$OutputRoot\Release"
$game="$install\Game"
if((Test-Path $install) -or (Test-Path $release)){throw 'Use an empty destination'}
& "$PSScriptRoot\Compile.ps1" -Tools $Tools -Install $install
[void][IO.Directory]::CreateDirectory($release)
$src="$ProjectCopy\Builds\Game"
[void][IO.Directory]::CreateDirectory($game)
Get-ChildItem $src -Force | Where-Object Name -NotMatch '^(BUILD_INFO\.txt|SDG_BUILD_VERSION\.txt)$|_BurstDebugInformation_DoNotShip|_BackUpThisFolder_ButDontShipItWithYourGame' | Copy-Item -Destination $game -Recurse
$player="$game\最後的文明.exe"
$data="$game\最後的文明_Data"
if((Get-Content "$data\app.info") -join '/' -cne 'DefaultCompany/My project'){throw 'Unexpected persistence identity'}
foreach($file in 'level0','level1','level2','level3','level4','Managed\Assembly-CSharp.dll','globalgamemanagers'){
    if(!(Test-Path "$data\$file" -PathType Leaf)){throw "Missing $file"}
}
& "$Tools\Icons.exe" "$PSScriptRoot\City.ico" $player embed
if($LASTEXITCODE){throw 'Player PE check failed'}
function Get-DistributionHash($file){(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant()}
$info=[ordered]@{
    version=$Version
    commit=$Commit
    platform='Windows-x64'
    builtUtc=((Get-Content "$src\BUILD_INFO.txt" | Where-Object {$_ -match '^UTC: '}) -replace '^UTC: ','').Replace(' ','T')
    playerSha256=Get-DistributionHash $player
    unitySha256=Get-DistributionHash "$game\UnityPlayer.dll"
    dataSha256=Get-DistributionHash "$data\globalgamemanagers"
}
$info|ConvertTo-Json|Set-Content -Encoding utf8NoBOM "$game\version.json"
$zip="$release\Windows-x64.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($game,$zip,[IO.Compression.CompressionLevel]::Optimal,$false,[Text.Encoding]::UTF8)
$info.size=(Get-Item $zip).Length
if($info.size -ge 2GB){throw 'Release asset exceeds limit'}
$base="https://github.com/Unity-Games-The-Last-Civilization/The-Last-Civilization/releases/download/v$Version"
$info.url="$base/Windows-x64.zip"
$info.sha256=Get-DistributionHash $zip
Copy-Item "$install\最後的文明.exe" $release
$info.launcherUrl="$base/$([uri]::EscapeDataString('最後的文明.exe'))"
$info.launcherSha256=Get-DistributionHash "$release\最後的文明.exe"
$info|ConvertTo-Json|Set-Content -Encoding utf8NoBOM "$release\manifest.json"
foreach($name in 'Windows-x64.zip','最後的文明.exe','manifest.json'){
    "$(Get-DistributionHash "$release\$name")  $name"|Add-Content -Encoding utf8NoBOM "$release\SHA256SUMS.txt"
}
Get-Content "$release\manifest.json"
