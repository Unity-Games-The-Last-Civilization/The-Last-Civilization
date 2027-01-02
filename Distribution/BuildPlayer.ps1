#requires -Version 7
param(
 [Parameter(Mandatory)][string]$ProjectCopy,
 [Parameter(Mandatory)][string]$Commit,
 [string]$Editor='C:\Program Files\Unity\Hub\Editor\2023.1.22f1\Editor\Unity.exe'
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
Set-Location -LiteralPath $root
if ($Commit -cnotmatch '^[a-f0-9]{40}$' -or (git rev-parse HEAD) -cne $Commit) {throw 'Source mismatch'}
if (!(Test-Path $Editor) -or !(Test-Path "$(Split-Path $Editor)\Data\PlaybackEngines\WindowsStandaloneSupport\Variations\win64_player_nondevelopment_mono")) {throw 'Missing Windows Build Support'}
if (!(Select-String -Path ProjectSettings/ProjectVersion.txt -Pattern '^m_EditorVersion: 2023\.1\.22f1$')) {throw 'Unity version'}
if (![IO.Path]::IsPathFullyQualified($ProjectCopy) -or (Test-Path $ProjectCopy) -or $ProjectCopy.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)) {throw 'Supply a fresh external project path'}
git diff --quiet HEAD -- Assets Packages ProjectSettings
if ($LASTEXITCODE) {throw 'Dirty game sources'}
$lfs=git lfs ls-files -l
if ($LASTEXITCODE -or !$lfs) {throw 'LFS inventory unavailable'}
foreach($row in $lfs){
 if($row -cnotmatch '^([a-f0-9]{64}) \* (.+)$' -or (Get-FileHash -LiteralPath $Matches[2]).Hash -ne $Matches[1]) {throw "LFS mismatch $row"}
 Write-Output $row
}
$dependencies=(Get-Content Packages/manifest.json -Raw|ConvertFrom-Json -AsHashtable).dependencies
$lock=(Get-Content Packages/packages-lock.json -Raw|ConvertFrom-Json -AsHashtable).dependencies
foreach($key in $dependencies.Keys){ if ($lock[$key].version -ne $dependencies[$key]) {throw "Package mismatch $key"} }
$files=git -c core.quotePath=false ls-files -- Assets Packages ProjectSettings
if($LASTEXITCODE -or !$files){throw 'Unable to read index'}
foreach($f in $files){
 $src=Join-Path $root $f
 $dst=Join-Path $ProjectCopy $f
 [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dst))
 if (([IO.FileInfo]$src).Length -lt 1024 -and [IO.File]::ReadAllText($src).StartsWith('version https://git-lfs.github.com/spec/')) {throw "Pointer $f"}
 [IO.File]::Copy($src,$dst)
}
# Use the existing menu + four-level release builder. Only the disposable Editor copy changes.
$builder="$ProjectCopy\Assets\_Modules_\00_Frontend\SDG_Menu_20261109\Scripts\Editor\SDGOneClickWindowsBuild.cs"
$src=[IO.File]::ReadAllText($builder)
if (!$src.Contains('SDG_Adventure_Recycle.exe') -or !$src.Contains('SDG_Adventure_Recycle_Data')){throw 'Review changed build entry point'}
[IO.File]::WriteAllText($builder,$src.Replace('SDG_Adventure_Recycle','最後的文明'))
$env:SDG_EXE_STAGE_DIR="$ProjectCopy\Builds\Game"
$log="$ProjectCopy\WindowsBuild.log"
$process=Start-Process $Editor -WindowStyle Hidden -PassThru -Wait -ArgumentList "-batchmode -nographics -quit -projectPath `"$ProjectCopy`" -buildTarget Win64 -executeMethod SDGAdventure.FrontEnd.Editor.SDGOneClickWindowsBuild.Run -logFile `"$log`""
if($process.ExitCode -ne 0 -or !(Select-String -Path $log -Pattern 'SDG_EXE_BUILD_SUCCESS')){throw "Unity failed ($($process.ExitCode)), inspect $log"}
foreach($f in 'Packages/manifest.json','Packages/packages-lock.json'){
 if((Get-FileHash $f).Hash -ne (Get-FileHash "$ProjectCopy\$f").Hash){throw "Package drift $f"}
}
$info=Get-Content "$env:SDG_EXE_STAGE_DIR\BUILD_INFO.txt"
if($info -notcontains 'Unity: 2023.1.22f1' -or !($info -match '^0: .+/SDG_StartAndMainMenu.unity$')){throw 'Build identity'}
foreach($i in 1..4){if(!($info -match "^$i`: .+/Level0$i/")){throw "Scene order $i"}}
$info
Set-Content "$ProjectCopy\source.txt" $Commit
