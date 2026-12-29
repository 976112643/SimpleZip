# 简单压缩（SimpleZip）便携版安装脚本（主要安装方式请优先使用 SimpleZip-Setup-26.06.exe）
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

if ($Unregister) {
    $exe = Join-Path $InstallDir 'SimpleZip.exe'
    if (Test-Path -LiteralPath $exe) {
        $p = Start-Process -FilePath $exe -ArgumentList '--unregister-assoc' -PassThru -Wait
        if ($p.ExitCode -ne 0) { throw "注销关联失败 (exit $($p.ExitCode))" }
    }
    Write-Host '已移除 SimpleZip 文件关联与资源管理器右键菜单。'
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

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Get-ChildItem -LiteralPath $SourceDir -Force | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $InstallDir -Recurse -Force
}

$exe = Join-Path $InstallDir 'SimpleZip.exe'
$p = Start-Process -FilePath $exe -ArgumentList '--register-assoc' -PassThru -Wait
if ($p.ExitCode -ne 0) {
    throw "注册文件关联失败 (exit $($p.ExitCode))。请确认以管理员身份运行，并关闭占用 7-zip.dll 的程序。"
}
$p2 = Start-Process -FilePath $exe -ArgumentList '--assoc-status' -PassThru -Wait
Write-Host ("已安装到 {0}；当前生效压缩包关联：{1}/24。" -f $InstallDir, $p2.ExitCode)
Write-Host '如资源管理器右键菜单未立即刷新，请按 F5 刷新或重新打开资源管理器窗口。'