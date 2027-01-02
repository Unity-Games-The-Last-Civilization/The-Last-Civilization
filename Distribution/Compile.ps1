#requires -Version 7
param([Parameter(Mandatory)][string]$Tools,[Parameter(Mandatory)][string]$Install,[switch]$Tests)
$ErrorActionPreference='Stop'
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
[void][IO.Directory]::CreateDirectory($Tools)
[void][IO.Directory]::CreateDirectory($Install)
Push-Location $PSScriptRoot
try{
    if((Get-FileHash Factory.png).Hash -ne '9D67328FA48F6E953D7152CD6E0CA4717C4087B91605816182301A71E292C6F9' -or
       (Get-FileHash City.ico).Hash -ne 'A53B0D6275D445DF863DAC0752EEB2D742F2B406169C75FA292E5E9B4AE72F25'){throw 'Artwork mismatch'}
    $flags=@('/nologo','/platform:x64','/codepage:65001','/optimize+','/r:System.Drawing.dll')
    & $csc @flags "/out:$Tools\Icons.exe" Icons.cs
    if($LASTEXITCODE){throw 'Icon tool compilation failed'}
    $flags+=@('/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/win32icon:City.ico','/resource:Factory.png,Factory.png','Launcher.cs','Updater.cs')
    & $csc /target:winexe "/out:$Install\最後的文明.exe" @flags
    if($LASTEXITCODE){throw 'Launcher compilation failed'}
    & "$Tools\Icons.exe" "$PSScriptRoot\City.ico" "$Install\最後的文明.exe"
    if($LASTEXITCODE){throw 'Launcher icon'}
    if($Tests){
        & $csc /main:Tests "/out:$Tools\Tests.exe" @flags Tests.cs
        if($LASTEXITCODE){throw 'Tests compilation failed'}
    }
}finally{Pop-Location}
