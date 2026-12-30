# 简单压缩（SimpleZip）WPF 版构建与打包脚本
# 版本号格式：YYYYMMDDNN（10 位数字，当天第一版 NN=01，同日再次打包递增；计数保存在 release\version-state.json）
# 用户可见版本、文件名、tag 使用 YYYYMMDDNN；程序集 FileVersion/AssemblyVersion、Inno VersionInfoVersion、
# 稀疏 MSIX Identity Version 等必须四段数字的位置使用派生的 YYYY.MM.DD.N（N 不补零）。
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
$utf8 = New-Object Text.UTF8Encoding($false)

New-Item -ItemType Directory -Force -Path $rel | Out-Null

# ---- 日期 + 当日版数 ----
$statePath = Join-Path $rel 'version-state.json'
$today = (Get-Date).ToString('yyyy-MM-dd')
$buildNo = 1
$history = @()
$prevState = $null
if (Test-Path -LiteralPath $statePath) {
    try {
        $prevState = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
    } catch {
        throw "无法解析版本状态文件 $statePath：$($_.Exception.Message)"
    }
    if ($prevState.date -eq $today) {
        $prevBuild = 0
        if ($prevState.PSObject.Properties.Name -contains 'build') { $prevBuild = [int]$prevState.build }
        $prevVersion = ''
        if ($prevState.PSObject.Properties.Name -contains 'version') { $prevVersion = [string]$prevState.version }
        # 旧格式 YYYY.MM.DD.N 迁移到 YYYYMMDDNN 时，沿用同一当日序号（不跳号）；
        # 状态文件写成新格式后，下一次打包会正常 +1。
        if ($prevVersion -match '^\d{4}\.\d{2}\.\d{2}\.\d+$') {
            $buildNo = if ($prevBuild -gt 0) { $prevBuild } else { 1 }
        } else {
            $buildNo = $prevBuild + 1
        }
    }
    if (($prevState.PSObject.Properties.Name -contains 'history') -and $prevState.history) {
        $history = @($prevState.history)
    }
}
$todayCompact = $today -replace '-', ''
$version = '{0}{1}' -f $todayCompact, $buildNo.ToString('00')
if ($version -notmatch '^\d{10}$') { throw "生成的版本号无效：$version（应为 10 位 YYYYMMDDNN）" }
$fourPartVersion = ($today -replace '-', '.') + '.' + $buildNo
if ($fourPartVersion -notmatch '^\d{4}\.\d{2}\.\d{2}\.\d+$') { throw "派生的四段版本号无效：$fourPartVersion" }
Write-Host "当前构建版本: $version（内部四段版本 $fourPartVersion）"

# ---- 写入共享版本文件（WPF / Inno / Release README） ----
$versionPropsPath = Join-Path $root 'src\SimpleZip\Version.props'
$versionProps = @"
<Project>
  <PropertyGroup>
    <SimpleZipVersion>$version</SimpleZipVersion>
    <SimpleZipFileVersion>$fourPartVersion</SimpleZipFileVersion>
  </PropertyGroup>
</Project>
"@
[IO.File]::WriteAllText($versionPropsPath, $versionProps, $utf8)

$versionIssPath = Join-Path $root 'install\version.iss'
$versionIss = '#define MyAppVersion "' + $version + '"' + "`r`n" +
              '#define MyAppFileVersion "' + $fourPartVersion + '"' + "`r`n"
[IO.File]::WriteAllText($versionIssPath, $versionIss, $utf8)

$readmeTemplate = Join-Path $root 'docs\Release-README.template.txt'
$readmeOut = Join-Path $root 'docs\Release-README.txt'
if (Test-Path -LiteralPath $readmeTemplate) {
    $rendered = [IO.File]::ReadAllText($readmeTemplate).Replace('{{APP_VERSION}}', $version)
    [IO.File]::WriteAllText($readmeOut, $rendered, $utf8)
}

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

# ---- Win11 现代右键菜单原生 COM DLL ----
& pwsh -NoProfile -File (Join-Path $root 'scripts\build-modern-menu.ps1')
if ($LASTEXITCODE -ne 0) { throw 'SimpleZipModernMenu.dll 编译失败' }
$modernDll = Join-Path $root 'src\SimpleZipModernMenu\bin\SimpleZipModernMenu.dll'
if (-not (Test-Path -LiteralPath $modernDll)) { throw "未找到现代菜单 DLL：$modernDll" }

# ---- 整理 release\SimpleZip ----
if (Test-Path $stage) {
    try { Remove-Item -Recurse -Force $stage -ErrorAction Stop }
    catch {
        # 若有旧实例以该目录为工作目录，目录本身无法删除，但可清空其中文件后复用
        Get-ChildItem -LiteralPath $stage -Force | Remove-Item -Recurse -Force -ErrorAction Stop
    }
}
New-Item -ItemType Directory -Force -Path $stage | Out-Null

$copies = @(
    @{ Src = Join-Path $bin 'SimpleZip.exe'; Dest = 'SimpleZip.exe' },
    @{ Src = Join-Path $bin 'SimpleZip.exe.config'; Dest = 'SimpleZip.exe.config' },
    @{ Src = Join-Path $root 'engine\7z.dll'; Dest = '7z.dll' },
    @{ Src = Join-Path $root 'engine\7z.exe'; Dest = '7z.exe' },
    @{ Src = Join-Path $root 'engine\7-zip.dll'; Dest = '7-zip.dll' },
    @{ Src = Join-Path $root 'assets\License.txt'; Dest = 'License.txt' },
    @{ Src = Join-Path $root 'LICENSE'; Dest = 'LICENSE' },
    @{ Src = $readmeOut; Dest = 'README.txt' }
)
foreach ($c in $copies) {
    if (-not (Test-Path $c.Src)) { throw "缺少素材：$($c.Src)" }
    Copy-Item -LiteralPath $c.Src -Destination (Join-Path $stage $c.Dest) -Force
}
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'Lang'), (Join-Path $stage 'icons') | Out-Null
Copy-Item (Join-Path $root 'assets\lang\zh-cn.txt') (Join-Path $stage 'Lang\zh-cn.txt') -Force
Copy-Item (Join-Path $root 'assets\icons\style1.ico') (Join-Path $stage 'icons\style1.ico') -Force
Copy-Item -LiteralPath $modernDll -Destination (Join-Path $stage 'SimpleZipModernMenu.dll') -Force
Copy-Item -LiteralPath (Join-Path $root 'scripts\modern-menu.ps1') -Destination (Join-Path $stage 'modern-menu.ps1') -Force

# ---- 安装器 Shell DLL 哈希（仅内容变化时替换并短暂重启 Explorer） ----
$classicHash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $stage '7-zip.dll')).Hash.ToLower()
$modernHash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $stage 'SimpleZipModernMenu.dll')).Hash.ToLower()
$runtimeHashes = '#define ClassicDllSha256 "' + $classicHash + '"' + "`r`n" +
                 '#define ModernDllSha256 "' + $modernHash + '"' + "`r`n"
[IO.File]::WriteAllText((Join-Path $root 'install\runtime-hashes.iss'), $runtimeHashes, $utf8)

# ---- 稀疏 MSIX（Win11 现代右键菜单，Identity Version 使用派生四段版本号） ----
& pwsh -NoProfile -File (Join-Path $root 'scripts\build-sparse.ps1') -Version $fourPartVersion
if ($LASTEXITCODE -ne 0) { throw '稀疏 MSIX 打包/签名失败' }
if (-not (Test-Path (Join-Path $stage 'SimpleZipSparse.msix'))) { throw '未生成 SimpleZipSparse.msix' }
if (-not (Test-Path (Join-Path $stage 'SimpleZipSparse.cer'))) { throw '未生成 SimpleZipSparse.cer' }

# ---- 便携 zip ----
$zipPath = Join-Path $rel ("SimpleZip-$version-win64.zip")
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
Compress-Archive -Path $stage -DestinationPath $zipPath -CompressionLevel Optimal

# ---- 安装器 ----
$setupPath = Join-Path $rel ("SimpleZip-Setup-$version.exe")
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

# ---- 写回版本状态（仅打包成功后递增并记录历史） ----
$setupLeaf = $null
if (Test-Path $setupPath) { $setupLeaf = Split-Path $setupPath -Leaf }
$entry = [ordered]@{
    version = $version
    date = $today
    builtAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
    portable = (Split-Path $zipPath -Leaf)
    setup = $setupLeaf
}
$newHistory = [object[]]($history + @($entry))
$newState = [ordered]@{
    date = $today
    build = $buildNo
    version = $version
    history = $newHistory
}
[IO.File]::WriteAllText($statePath, ($newState | ConvertTo-Json -Depth 6) + "`r`n", $utf8)

$zipSize = [math]::Round((Get-Item $zipPath).Length / 1MB, 2)
Write-Host "便携包: $zipPath ($zipSize MB)"
if (Test-Path $setupPath) {
    Write-Host ("安装器: {0} ({1} MB)" -f $setupPath, [math]::Round((Get-Item $setupPath).Length / 1MB, 2))
}
Write-Host 'SHA256:'
$sums | ForEach-Object { Write-Host "  $_" }