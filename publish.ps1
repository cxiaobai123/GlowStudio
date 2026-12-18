param([switch]$PackageOnly,[switch]$PublicEdition)
$publicBuild = $PublicEdition -or $PackageOnly -or (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'public-edition.flag'))
if ($publicBuild) { $PackageOnly=$true }
$ErrorActionPreference = 'Stop'
$sdk = Join-Path $PSScriptRoot 'work\toolchain\dotnet\dotnet.exe'
if (!(Test-Path -LiteralPath $sdk)) { $sdk = 'dotnet' }
$project = Join-Path $PSScriptRoot 'work\Glow\Glow.csproj'
$output = Join-Path $PSScriptRoot 'outputs'
if ($publicBuild) { $output=Join-Path $output 'public' }
[void][IO.Directory]::CreateDirectory($output)
$name = 'CaptureOneGlowV41.exe'
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
if (!(Test-Path -LiteralPath $desktop -PathType Container)) { throw '无法确定桌面路径。' }
$target = Join-Path $desktop $name
$lama = Join-Path $PSScriptRoot 'work\mask-comfy\models\lama_fp32.onnx'
$lamaHash = '1faef5301d78db7dda502fe59966957ec4b79dd64e16f03ed96913c7a4eb68d6'
if (!(Test-Path -LiteralPath $lama -PathType Leaf)) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($lama))
    Invoke-WebRequest -Uri 'https://huggingface.co/Carve/LaMa-ONNX/resolve/c3c0c9e468934d62e79c329e35d82dd09ff8c444/lama_fp32.onnx' -OutFile "$lama.part" -TimeoutSec 600
    if ((Get-FileHash -LiteralPath "$lama.part").Hash -ne $lamaHash) { throw '清场模型下载不完整。' }
    Move-Item -LiteralPath "$lama.part" -Destination $lama
}
if ((Get-FileHash -LiteralPath $lama).Hash -ne $lamaHash) { throw '清场模型与发布版本不符。' }
if (!$publicBuild) {
$model = Join-Path $PSScriptRoot 'work\mask-comfy\models\segformer-clothes.onnx'
$segformerHash = '12aee5578c95cd43706062d9a37e7359b320c147c92c437681c730a580716ef4'
if (!(Test-Path -LiteralPath $model -PathType Leaf)) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($model))
    $uri = 'https://huggingface.co/Xenova/segformer_b2_clothes/resolve/cb6ac44e641faa309f29561c1afe08d87ef52631/onnx/model.onnx'
    Invoke-WebRequest -Uri $uri -OutFile "$model.part" -TimeoutSec 300
    if ((Get-FileHash -LiteralPath "$model.part").Hash -ne $segformerHash) {
        throw '分区模型下载不完整，已停止发布。'
    }
    Move-Item -LiteralPath "$model.part" -Destination $model
}
if ((Get-FileHash -LiteralPath $model).Hash -ne $segformerHash) { throw '分区模型与发布版本不符。' }
}
$depth = Join-Path $PSScriptRoot 'work\mask-comfy\models\depth-small.onnx'
$depthHash = 'afb6a5c28f3b6bf1618c6e43f02073ef9dfdc70e937502d51603e57b0a1df10c'
if (!(Test-Path -LiteralPath $depth -PathType Leaf)) {
    Invoke-WebRequest -Uri 'https://huggingface.co/onnx-community/depth-anything-v2-small/resolve/4472b7362082ad9968fee890ca0f1e5aca36b93d/onnx/model.onnx' -OutFile "$depth.part" -TimeoutSec 600
    if ((Get-FileHash -LiteralPath "$depth.part").Hash -ne $depthHash) { throw '深度模型下载不完整。' }
    Move-Item -LiteralPath "$depth.part" -Destination $depth
}
if ((Get-FileHash -LiteralPath $depth).Hash -ne $depthHash) { throw '深度模型与发布版本不符。' }
if (!$publicBuild) {
$people = Join-Path $PSScriptRoot 'work\mask-comfy\models\people.onnx'
$peopleHash = '16030216bafd9538549732e4d4684012e32daf377a0faefe3da248f04a4377e1'
if (!(Test-Path -LiteralPath $people -PathType Leaf)) {
    $uri = 'https://huggingface.co/mobilint/YOLOv8s-seg/resolve/2d370c106c5e05fbac564c6a6f6402c1aec01a09/yolov8s-seg.onnx'
    Invoke-WebRequest -Uri $uri -OutFile "$people.part" -TimeoutSec 300
    if ((Get-FileHash -LiteralPath "$people.part").Hash -ne $peopleHash) {
        throw '多人分割模型下载不完整，已停止发布。'
    }
    Move-Item -LiteralPath "$people.part" -Destination $people
}
if ((Get-FileHash -LiteralPath $people).Hash -ne $peopleHash) { throw '多人分割模型与发布版本不符。' }
}
$staging = Join-Path $PSScriptRoot ('work\publish-staging-' + [guid]::NewGuid().ToString('N'))
try {
    [void][IO.Directory]::CreateDirectory($staging)
    & $sdk publish $project "-p:PublicEdition=$($publicBuild.ToString().ToLowerInvariant())" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $staging
    if ($LASTEXITCODE -ne 0) { throw '发布失败，未更新 outputs 和桌面程序。' }
    $source = Join-Path $staging $name
    $version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
    if (((Get-Item -LiteralPath $source).VersionInfo.ProductVersion -split '\+')[0] -ne $version) {
        throw '发布文件版本不符，未更新 outputs 和桌面程序。'
    }
    $outputTarget = Join-Path $output $name
    $outputTemp = Join-Path $output ('.glow-' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [IO.File]::Copy($source, $outputTemp, $false)
        if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $outputTemp).Hash) {
            throw '发布复制校验失败，未更新 outputs 和桌面程序。'
        }
        [IO.File]::Move($outputTemp, $outputTarget, $true)
        # The staging directory is removed below; copy to the desktop from outputs.
        $source = $outputTarget
    } finally {
        if (Test-Path -LiteralPath $outputTemp) { Remove-Item -LiteralPath $outputTemp }
    }
} finally {
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
}
if ($PackageOnly) { Write-Output $outputTarget; return }
$temporary = Join-Path $desktop ('.glow-' + [guid]::NewGuid().ToString('N') + '.tmp')
try {
    [IO.File]::Copy($source, $temporary, $false)
    if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $temporary).Hash) {
        throw '复制校验失败，未更新桌面程序。'
    }
    if (Test-Path -LiteralPath $target) {
        if ((Get-Item -LiteralPath $target).VersionInfo.ProductName -notmatch '^(Capture One (Glow|光效工作台)|(光效工作台|幻构) · Cos 场照后期)$') {
            throw '同名文件不是光效工作台，已停止更新。'
        }
        $active = Get-Process -Name 'CaptureOneGlowV41' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $target }
        if ($active) {
            # Keep the mapped image alive until the user closes the previous session.
            $cache = Join-Path $desktop '.glow-retired'
            $folder = [IO.Directory]::CreateDirectory($cache)
            if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw '更新临时目录不能是链接。' }
            $folder.Attributes = $folder.Attributes -bor [IO.FileAttributes]::Hidden
            $retired = Join-Path $cache ([guid]::NewGuid().ToString('N') + '.tmp')
            [IO.File]::Move($target, $retired)
            try { [IO.File]::Move($temporary, $target) }
            catch {
                [IO.File]::Move($retired, $target)
                throw
            }
            try { [IO.File]::Delete($retired) } catch { Write-Output '旧进程占用的临时文件会在下次启动时清理。' }
            Write-Output '旧窗口保持运行，退出后下次启动使用新版。'
        } else {
            [IO.File]::Replace($temporary, $target, [System.Management.Automation.Language.NullString]::Value)
        }
    } else {
        [IO.File]::Move($temporary, $target)
    }
    Write-Output "已更新 $target ($version)"
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
}
