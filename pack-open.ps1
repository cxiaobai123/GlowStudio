param([string]$OutputDirectory,[switch]$BinaryOnly)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$out=if($OutputDirectory){$OutputDirectory}else{Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) '光效工作台-开源候选版'}
[void][IO.Directory]::CreateDirectory($out)
$nuget=if($env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{"$HOME/.nuget/packages"}
foreach($kind in '免安装-Windows-x64','源码'){
    if($BinaryOnly -and $kind -eq '源码'){continue}
    $file=Join-Path $out "光效工作台-$kind.zip"
    $zip=[IO.Compression.ZipFile]::Open("$file.tmp",'Create')
    function Add-GlowEntry($path,$name){
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Resolve-Path -LiteralPath $path).Path,$name,[IO.Compression.CompressionLevel]::Fastest)
    }
    try{
        Add-GlowEntry 'LICENSE' 'LICENSE'
        Add-GlowEntry 'NOTICE.md' 'NOTICE.md'
        $helpRoot=if($kind -eq '源码'){'docs'}else{'帮助中心'}
        Add-GlowEntry 'docs/index.html' "$helpRoot/index.html"
        foreach($shot in Get-ChildItem -LiteralPath 'docs/steps' -File){
            if($shot.Extension -in '.png','.webp'){ Add-GlowEntry $shot.FullName "$helpRoot/steps/$($shot.Name)" }
        }
        foreach($photo in 'journey','light','seasons','embers'){
            Add-GlowEntry "docs/media/$photo.webp" "$helpRoot/media/$photo.webp"
        }
        Add-GlowEntry 'OPEN-EDITION.md' 'README.md'
        Add-GlowEntry 'Apache-2.0-models.txt' 'Apache-2.0-models.txt'
        Add-GlowEntry 'MODEL-NOTICES.md' 'MODEL-NOTICES.md'
        if($kind -eq '源码'){
            [void]$zip.CreateEntry('public-edition.flag')
            if(Test-Path -LiteralPath 'public-edition.flag'){
                $paths=@('publish.ps1','pack-open.ps1','OPEN-EDITION.md','GUIDE.md','.gitignore')
                $paths+=Get-ChildItem work/Glow,work/CaptureOneBridge -File -Recurse | Where-Object { $_.FullName -notmatch '[\\/](bin|obj|__pycache__)[\\/]' -and $_.Extension -in '.cs','.csproj','.ps1','.py','.xaml','.md','.ico','.json','.png','.jpg' } | ForEach-Object { [IO.Path]::GetRelativePath($PSScriptRoot,$_.FullName).Replace('\','/') }
            }else{
                $paths=git -c core.quotepath=false ls-files -- work/Glow work/CaptureOneBridge publish.ps1 pack-open.ps1 OPEN-EDITION.md .gitignore
            }
            foreach($p in $paths){
                Add-GlowEntry $p $p
            }
        }else{
            Add-GlowEntry 'outputs/public/CaptureOneGlowV41.exe' 'CaptureOneGlowV41.exe'
            Add-GlowEntry 'GUIDE.md' '开始使用.txt'
            Add-GlowEntry 'work/Glow/PhotoLibrary/Sources.md' '素材出处.md'
        }
        foreach($pkg in 'magick.net-q16-x64/15.1.1','magick.net.core/15.1.1','microsoft.ml.onnxruntime/1.23.2','microsoft.netcore.app.runtime.win-x64/10.0.15','microsoft.windowsdesktop.app.runtime.win-x64/10.0.15'){
            Get-ChildItem "$nuget/$pkg" -File -ErrorAction SilentlyContinue|Where-Object Name -Match 'license|notice'|ForEach-Object{Add-GlowEntry $_.FullName "notices/$pkg/$($_.Name)"}
        }
    }finally{$zip.Dispose()}
    [IO.File]::Move("$file.tmp",$file,$true)
    Get-Item $file|Select-Object FullName,Length
}
