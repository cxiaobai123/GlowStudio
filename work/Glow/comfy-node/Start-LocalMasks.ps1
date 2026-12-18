param(
    [string]$ComfyRoot = $(if ($env:GLOW_COMFY_HOME) { $env:GLOW_COMFY_HOME } else { Join-Path $HOME ComfyUI }),
    [string]$MaskRoot = (Join-Path $PSScriptRoot '..\..\mask-comfy')
)
$ErrorActionPreference = 'Stop'
$probe = $null
try { $probe = Invoke-RestMethod 'http://127.0.0.1:8191/object_info' -TimeoutSec 2 } catch {}
if ($probe -and $probe.GlowMaskRefinement -and $probe.GlowFaceMask) { return }
$base = [IO.Directory]::CreateDirectory($MaskRoot).FullName
$moduleFolder = [IO.Directory]::CreateDirectory((Join-Path $base 'custom_nodes\glowmask')).FullName
foreach ($model in @('background_removal\birefnet.safetensors', 'vitmatte\model.safetensors', 'sam2\model.safetensors')) {
    if (!(Test-Path -LiteralPath (Join-Path $base "models\$model") -PathType Leaf)) {
        throw "缺少本地蒙版模型 $model"
    }
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '__init__.py') -Destination (Join-Path $moduleFolder '__init__.py')
# A service started by this script with the older node set is stopped before upgrading it.
$pidFile = Join-Path $base 'pid.txt'
if (Test-Path -LiteralPath $pidFile) {
    $oldPid = 0
    if ([int]::TryParse((Get-Content -LiteralPath $pidFile -Raw).Trim(), [ref]$oldPid) -and $oldPid -gt 0) {
        $old = Get-CimInstance Win32_Process -Filter "ProcessId=$oldPid" -ErrorAction SilentlyContinue
        if ($old -and $old.Name -match '^python' -and $old.CommandLine -match 'main\.py' -and $old.CommandLine -match '8191') {
            Stop-Process -Id $oldPid -Force -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 800
        }
    }
}
$stillRunning = $false
try { $stillRunning = [bool](Invoke-RestMethod 'http://127.0.0.1:8191/object_info' -TimeoutSec 1) } catch {}
if ($stillRunning) { throw '8191 端口上仍有旧版蒙版服务在运行，无法自动更新节点。请先关闭该服务，再重新运行本脚本。' }
$arguments = 'main.py --base-directory "{0}" --listen 127.0.0.1 --port 8191 --offline --disable-all-custom-nodes --whitelist-custom-nodes glowmask' -f $base
$child = Start-Process -FilePath (Join-Path $ComfyRoot '.venv\Scripts\python.exe') -WorkingDirectory $ComfyRoot -ArgumentList $arguments -WindowStyle Hidden -RedirectStandardOutput (Join-Path $base 'stdout.log') -RedirectStandardError (Join-Path $base 'stderr.log') -PassThru
$child.Id | Set-Content -LiteralPath (Join-Path $base 'pid.txt')
