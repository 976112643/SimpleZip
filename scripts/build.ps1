# 简单压缩（SimpleZip）WPF 版构建与打包脚本
# 用法：
#   pwsh -File scripts\build.ps1                 # 构建 WPF 程序 + 便携 zip + 安装器 + SHA256
#   pwsh -File scripts\build.ps1 -NoInstaller    # 不编译安装器
#   pwsh -File scripts\build.ps1 -SkipBuild      # 使用已有 Release 输出打包
param(
    [switch]$NoInstaller,
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $PSCommandPath) '..'))
$proj = Join-Path $root 'src\SimpleZip\SimpleZip.csproj'
$bin  = Join-Path $root 'src\SimpleZip\bin\Release\net462'
$rel  = Join-Path $root 'release'
$stage = Join-Path $rel 'SimpleZip'

if (-not $SkipBuild) {
    Push-Location $root
    try {
        & dotnet restore $proj --configfile (Join-Path $root 'NuGet.config')
        if ($LASTEXITCODE -ne 0) { throw 'dotnet restore 失败' }
        & dotnet build $proj -c Release --no-restore --configfile (Join-Path $root 'NuGet.config')
        if ($LASTEXITCODE -ne 0) { throw 'dotnet build 失败' }
    } finally { Pop-Location }
}

if (-not (Test-Path (Join-Path $bin 'SimpleZip.exe'))) { throw "未找到构建输出：$bin\SimpleZip.exe" }

# ---- 整理 release\SimpleZip ----
New-Item -ItemType Directory -Force -Path $rel | Out-Null
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

$copies = @(
    @{ Src = Join-Path $bin 'SimpleZip.exe'; Dest = 'SimpleZip.exe' },
    @{ Src = Join-Path $bin 'SimpleZip.exe.config'; Dest = 'SimpleZip.exe.config' },
    @{ Src = Join-Path $bin 'Wpf.Ui.dll'; Dest = 'Wpf.Ui.dll' },
    @{ Src = Join-Path $bin 'Wpf.Ui.Abstractions.dll'; Dest = 'Wpf.Ui.Abstractions.dll' },
    @{ Src = Join-Path $bin 'System.Buffers.dll'; Dest = 'System.Buffers.dll' },
    @{ Src = Join-Path $bin 'System.Memory.dll'; Dest = 'System.Memory.dll' },
    @{ Src = Join-Path $bin 'System.Numerics.Vectors.dll'; Dest = 'System.Numerics.Vectors.dll' },
    @{ Src = Join-Path $bin 'System.Runtime.CompilerServices.Unsafe.dll'; Dest = 'System.Runtime.CompilerServices.Unsafe.dll' },
    @{ Src = Join-Path $bin 'System.ValueTuple.dll'; Dest = 'System.ValueTuple.dll' },
    @{ Src = Join-Path $root 'engine\7z.dll'; Dest = '7z.dll' },
    @{ Src = Join-Path $root 'engine\7z.exe'; Dest = '7z.exe' },
    @{ Src = Join-Path $root 'engine\7-zip.dll'; Dest = '7-zip.dll' },
    @{ Src = Join-Path $root 'assets\License.txt'; Dest = 'License.txt' },
    @{ Src = Join-Path $root 'assets\WPF-UI-LICENSE.txt'; Dest = 'WPF-UI-LICENSE.txt' },
    @{ Src = Join-Path $root 'assets\WPF-UI-ThirdPartyNotices.txt'; Dest = 'WPF-UI-ThirdPartyNotices.txt' },
    @{ Src = Join-Path $root 'docs\Release-README.txt'; Dest = 'README.txt' }
)
foreach ($c in $copies) {
    if (-not (Test-Path $c.Src)) { throw "缺少素材：$($c.Src)" }
    Copy-Item -LiteralPath $c.Src -Destination (Join-Path $stage $c.Dest) -Force
}
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'Lang'), (Join-Path $stage 'icons') | Out-Null
Copy-Item (Join-Path $root 'assets\lang\zh-cn.txt') (Join-Path $stage 'Lang\zh-cn.txt') -Force
foreach ($i in 1..4) {
    Copy-Item (Join-Path $root "assets\icons\style$i.ico") (Join-Path $stage "icons\style$i.ico") -Force
}

# ---- 便携 zip ----
$zipPath = Join-Path $rel 'SimpleZip-26.06-win64.zip'
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
Compress-Archive -Path $stage -DestinationPath $zipPath -CompressionLevel Optimal

# ---- 安装器 ----
$setupPath = Join-Path $rel 'SimpleZip-Setup-26.06.exe'
if (-not $NoInstaller) {
    $iscc = @(
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe',
        'E:\Tools\InnoSetup\ISCC.exe'
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) {
        $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
        if ($cmd) { $iscc = $cmd.Source }
    }
    if (-not $iscc) {
        Write-Warning '未找到 Inno Setup 的 ISCC.exe，跳过安装器编译（仍在 PATH 或 Program Files 安装后重试）。'
    } else {
        & $iscc /Qp (Join-Path $root 'install\SimpleZip.iss')
        if ($LASTEXITCODE -ne 0) { throw "ISCC 编译安装器失败 (exit $LASTEXITCODE)" }
        if (-not (Test-Path $setupPath)) { throw "安装器未生成：$setupPath" }
    }
}

# ---- SHA256SUMS ----
$sums = @()
foreach ($f in (Get-ChildItem $stage -File -Recurse | Sort-Object FullName)) {
    $relPath = $f.FullName.Substring($stage.Length + 1).Replace('\', '/')
    $sums += "$((Get-FileHash -Algorithm SHA256 -LiteralPath $f.FullName).Hash.ToLower())  $relPath"
}
foreach ($extra in @($zipPath, $setupPath)) {
    if (Test-Path $extra) {
        $sums += "$((Get-FileHash -Algorithm SHA256 -LiteralPath $extra).Hash.ToLower())  $(Split-Path $extra -Leaf)"
    }
}
$sums | Set-Content (Join-Path $rel 'SHA256SUMS.txt') -Encoding ascii

$zipSize = [math]::Round((Get-Item $zipPath).Length / 1MB, 2)
Write-Host "便携包: $zipPath ($zipSize MB)"
if (Test-Path $setupPath) {
    Write-Host ("安装器: {0} ({1} MB)" -f $setupPath, [math]::Round((Get-Item $setupPath).Length / 1MB, 2))
}
Write-Host 'SHA256:'
$sums | ForEach-Object { Write-Host "  $_" }