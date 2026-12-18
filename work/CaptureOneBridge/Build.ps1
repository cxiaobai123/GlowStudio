param(
    [string] $CaptureOneDirectory = 'C:\Program Files\Capture One\Capture One',
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'build')
)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$contract = Join-Path $CaptureOneDirectory 'PluginHost\PhaseOne.Plugin.dll'
$presentation = Join-Path $framework 'WPF\PresentationCore.dll'
foreach ($file in @($compiler, $contract, $presentation)) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "缺少 Capture One 插件构建依赖 $file" }
}
$build = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$library = Join-Path $build 'CaptureOneGlowBridge.dll'
& $compiler '/nologo' '/codepage:65001' '/target:library' '/optimize+' "/out:$library" "/reference:$contract" "/reference:$presentation" '/reference:System.ServiceModel.dll' (Join-Path $PSScriptRoot 'GlowRoundTripPlugin.cs')
if ($LASTEXITCODE -ne 0) { throw '无法编译 Capture One 回传模块。' }

$package = Join-Path $build 'CaptureOneGlowBridge.coplugin'
$staged = Join-Path $build ('bridge-' + [guid]::NewGuid().ToString('N') + '.zip')
try {
    Compress-Archive -LiteralPath $library,(Join-Path $PSScriptRoot 'manifest.xml') -DestinationPath $staged -CompressionLevel Optimal
    [IO.File]::Move($staged, $package, $true)
}
finally {
    if ([IO.File]::Exists($staged)) { [IO.File]::Delete($staged) }
}
Get-Item -LiteralPath $package
