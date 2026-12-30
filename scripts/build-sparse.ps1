param()
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $PSCommandPath) '..'))
$sparseDir = Join-Path $root 'install\sparse'
$outDir = Join-Path $root 'release\SimpleZip'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$manifest = Join-Path $sparseDir 'AppxManifest.xml'
$pfx = Join-Path $root 'install\SimpleZipSparse.pfx'
$cer = Join-Path $root 'install\SimpleZipSparse.cer'
if (-not (Test-Path -LiteralPath $manifest)) { throw "缺少稀疏包清单：$manifest" }
if (-not (Test-Path -LiteralPath $pfx)) { throw "缺少签名证书：$pfx" }
if (-not (Test-Path -LiteralPath $cer)) { throw "缺少公开证书：$cer" }

$sdkBin = @(
    'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64',
    'C:\Program Files (x86)\Windows Kits\10\bin\x64'
) | Where-Object { Test-Path $_ } | Select-Object -First 1
function Find-SdkTool([string]$name) {
    $c = Get-Command $name -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
    if ($sdkBin) {
        $p = Join-Path $sdkBin $name
        if (Test-Path $p) { return $p }
    }
    $hit = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter $name -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
    if ($hit) { return $hit.FullName }
    throw "未找到 Windows SDK 工具 $name"
}
$makeappx = Find-SdkTool 'makeappx.exe'
$signtool = Find-SdkTool 'signtool.exe'
$msix = Join-Path $outDir 'SimpleZipSparse.msix'
if (Test-Path -LiteralPath $msix) { Remove-Item -Force -LiteralPath $msix }

& $makeappx pack /o /d $sparseDir /nv /p $msix
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $msix)) { throw "MakeAppx 打包稀疏 MSIX 失败 (exit $LASTEXITCODE)" }

& $signtool sign /fd SHA256 /f $pfx /p 'SimpleZipSparse!2026' $msix
if ($LASTEXITCODE -ne 0) { throw "Signtool 签名稀疏 MSIX 失败 (exit $LASTEXITCODE)" }

Copy-Item -LiteralPath $cer -Destination (Join-Path $outDir 'SimpleZipSparse.cer') -Force
Write-Host ("稀疏 MSIX: {0} ({1:N0} bytes)" -f $msix, (Get-Item $msix).Length)