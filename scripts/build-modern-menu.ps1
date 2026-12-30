param()
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $PSCommandPath) '..'))
$src = Join-Path $root 'src\SimpleZipModernMenu'
$outDir = Join-Path $src 'bin'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$dll = Join-Path $outDir 'SimpleZipModernMenu.dll'
$res = Join-Path $outDir 'SimpleZipModernMenu.res'

$vcvars = @(
    'C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat',
    'C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat',
    'C:\Program Files\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat',
    'C:\Program Files\Microsoft Visual Studio\2022\Professional\VC\Auxiliary\Build\vcvars64.bat',
    'C:\Program Files\Microsoft Visual Studio\2022\Enterprise\VC\Auxiliary\Build\vcvars64.bat'
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $vcvars) { throw '未找到 Visual Studio x64 本机构建环境 (vcvars64.bat)' }

$rc = Join-Path $src 'SimpleZipModernMenu.rc'
$cpp = Join-Path $src 'SimpleZipModernMenu.cpp'
$def = Join-Path $src 'SimpleZipModernMenu.def'
$cmd = 'call "' + $vcvars + '" >nul && rc /nologo /fo "' + $res + '" "' + $rc + '" && cl /nologo /utf-8 /O2 /MD /EHsc /DUNICODE /D_UNICODE /LD "' + $cpp + '" "' + $res + '" /Fe:"' + $dll + '" /link /DEF:"' + $def + '" /SUBSYSTEM:WINDOWS /MACHINE:X64'
& cmd.exe /d /s /c $cmd
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dll)) { throw "SimpleZipModernMenu.dll 编译失败 (exit $LASTEXITCODE)" }
Write-Host ("现代菜单 DLL: {0} ({1:N0} bytes)" -f $dll, (Get-Item $dll).Length)