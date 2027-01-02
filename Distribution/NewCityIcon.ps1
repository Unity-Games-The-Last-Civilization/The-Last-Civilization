#requires -Version 7
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
if((Get-FileHash -LiteralPath $Source).Hash -ne '62f907470c88bd389e981b02c545fe4f8c6ff2222e47f02092ded77f2732df82'){
    throw 'Expected the approved City_Transparent.png'
}
if([IO.Path]::GetExtension($Output) -ne '.ico'){throw 'Use a new .ico destination'}
Add-Type -AssemblyName System.Drawing
$src=[Drawing.Image]::FromFile((Resolve-Path -LiteralPath $Source).Path)
try {
    if($src.Width -ne 768 -or $src.Height -ne 768 -or $src.PixelFormat -ne 'Format32bppArgb'){throw 'Expected 768x768 RGBA'}
    $sizes=16,32,48,64,128,256
    $stream=[IO.MemoryStream]::new()
    $writer=[IO.BinaryWriter]::new($stream)
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    $frames=foreach($n in $sizes){
        $frame=[Drawing.Bitmap]::new($n,$n,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g=[Drawing.Graphics]::FromImage($frame)
        $png=[IO.MemoryStream]::new()
        try{
            $g.CompositingMode='SourceCopy'
            $g.InterpolationMode='HighQualityBicubic'
            $g.PixelOffsetMode='HighQuality'
            $g.DrawImage($src,[Drawing.Rectangle]::new(0,0,$n,$n),0,0,768,768,[Drawing.GraphicsUnit]::Pixel)
            if($frame.GetPixel(0,0).A -ne 0 -or $frame.GetPixel($n/2,$n/2).A -lt 240){throw "Alpha check failed $n"}
            $frame.Save($png,[Drawing.Imaging.ImageFormat]::Png)
            $writer.Write([byte]($n%256))
            $writer.Write([byte]($n%256))
            $writer.Write([uint16]0)
            $writer.Write([uint16]1)
            $writer.Write([uint16]32)
            $writer.Write([int]$png.Length)
            $writer.Write([int]$offset)
            $offset+=$png.Length
            ,$png.ToArray()
        }finally{$g.Dispose();$png.Dispose();$frame.Dispose()}
    }
    foreach($bytes in $frames){$writer.Write([byte[]]$bytes)}
    $writer.Flush()
    $dest=[IO.File]::Open($Output,[IO.FileMode]::CreateNew)
    try{$stream.Position=0;$stream.CopyTo($dest)}finally{$dest.Dispose();$writer.Dispose()}
}finally{$src.Dispose()}
