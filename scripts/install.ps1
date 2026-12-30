# 简单压缩（SimpleZip）便携版安装脚本（主要安装方式请优先使用 SimpleZip-Setup-YYYY.MM.DD.N.exe）
# 用法（管理员 PowerShell）：
#   pwsh -File scripts\install.ps1
#   pwsh -File scripts\install.ps1 -InstallDir "D:\Tools\SimpleZip"
#   pwsh -File scripts\install.ps1 -Unregister
param(
    [string]$InstallDir = 'C:\Program Files\SimpleZip',
    [string]$SourceDir = '',
    [switch]$Unregister
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $PSCommandPath) '..'))

function Invoke-SparseMenuScript([string]$ScriptPath, [string[]]$ScriptArgs) {
    if (-not (Test-Path -LiteralPath $ScriptPath)) { return $false }
    & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $ScriptPath @ScriptArgs
    return ($LASTEXITCODE -eq 0)
}

if ($Unregister) {
    $sparseScript = Join-Path $InstallDir 'modern-menu.ps1'
    if (-not (Test-Path -LiteralPath $sparseScript)) { $sparseScript = Join-Path $root 'scripts\modern-menu.ps1' }
    if (Test-Path -LiteralPath $sparseScript) {
        $cer = Join-Path $InstallDir 'SimpleZipSparse.cer'
        [void](Invoke-SparseMenuScript $sparseScript @('-Action', 'Uninstall', '-PackageName', 'SimpleZip.ModernMenu', '-Cert', $cer))
    }
    $exe = Join-Path $InstallDir 'SimpleZip.exe'
    if (Test-Path -LiteralPath $exe) {
        $p = Start-Process -FilePath $exe -ArgumentList '--unregister-assoc' -PassThru -Wait
        if ($p.ExitCode -ne 0) { throw "注销关联失败 (exit $($p.ExitCode))" }
    }
    Write-Host '已移除 SimpleZip 文件关联、经典右键菜单、Win11 现代菜单稀疏包与证书信任。'
    exit 0
}

if (-not $SourceDir) { $SourceDir = Join-Path $root 'release\SimpleZip' }
if (-not (Test-Path (Join-Path $SourceDir 'SimpleZip.exe'))) {
    throw "未找到发布目录：$SourceDir，请先运行 scripts\build.ps1。"
}

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Warning '当前不是管理员权限：复制到 Program Files 或注册 HKLM 关联可能失败。请以管理员身份重新运行。'
}

# 不强制结束用户正在运行的实例；检测到占用时提前给出明确提示。
$running = @(Get-Process -Name 'SimpleZip' -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    throw '检测到 SimpleZip.exe 正在运行。为避免强制关闭您的窗口导致未保存任务丢失，请先手动关闭简单压缩后重新运行安装脚本。'
}

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Get-ChildItem -LiteralPath $SourceDir -Force | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $InstallDir -Recurse -Force
}

$exe = Join-Path $InstallDir 'SimpleZip.exe'
$p = Start-Process -FilePath $exe -ArgumentList '--register-assoc' -PassThru -Wait
if ($p.ExitCode -ne 0) {
    throw "注册文件关联失败 (exit $($p.ExitCode))。请确认以管理员身份运行，并关闭占用 7-zip.dll 的程序。"
}

# Win11 现代右键菜单：仅 Windows 11（build >= 22000）注册；合并为一次 PowerShell 调用（证书信任 + 稀疏包），
# Win10 上脚本会直接跳过注册并清理历史残留包/证书信任，不影响经典右键菜单。
$sparseScript = Join-Path $InstallDir 'modern-menu.ps1'
$sparseMsix = Join-Path $InstallDir 'SimpleZipSparse.msix'
$sparseCer = Join-Path $InstallDir 'SimpleZipSparse.cer'
$isWin11 = ([Environment]::OSVersion.Version.Build -ge 22000)
if ((Test-Path -LiteralPath $sparseScript) -and (Test-Path -LiteralPath $sparseMsix) -and (Test-Path -LiteralPath $sparseCer)) {
    try {
        if (-not (Invoke-SparseMenuScript $sparseScript @('-Action', 'Install', '-Package', $sparseMsix, '-ExternalLocation', $InstallDir, '-Cert', $sparseCer, '-PackageName', 'SimpleZip.ModernMenu'))) {
            if ($isWin11) {
                Write-Warning 'Win11 现代右键菜单注册失败；经典右键菜单不受影响。'
            } else {
                Write-Warning 'Win10 清理历史现代菜单稀疏包/证书信任失败；经典右键菜单不受影响。'
            }
        }
    } catch {
        Write-Warning ("现代菜单处理异常（经典右键菜单不受影响）：" + $_.Exception.Message)
    }
} elseif ($isWin11) {
    Write-Warning '发布目录缺少现代菜单稀疏包文件，已跳过 Win11 现代菜单注册；经典右键菜单不受影响。'
}

$p2 = Start-Process -FilePath $exe -ArgumentList '--assoc-status' -PassThru -Wait
Write-Host ("已安装到 {0}；当前生效压缩包关联：{1}/24。" -f $InstallDir, $p2.ExitCode)
Write-Host '如资源管理器右键菜单未立即刷新，请按 F5 刷新或重新打开资源管理器窗口。'
Write-Host 'Win10 仅使用经典右键菜单（不注册现代菜单稀疏包）；Win11 一级“简单压缩”现代菜单依赖已注册的稀疏包与受信任证书（详见 README）。'