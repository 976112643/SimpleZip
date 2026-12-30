# SimpleZip Win11 现代右键菜单稀疏包注册/清理/诊断脚本（Windows PowerShell 5.1 兼容）
# 仅 Windows 11（OS build >= 22000）注册现代菜单；Windows 10 跳过注册并清理历史残留。
param(
    [Parameter(Mandatory=$true)]
    [ValidateSet('Install','InstallTrust','UninstallTrust','Register','Unregister','Uninstall','Status')]
    [string]$Action,
    [string]$Package = '',
    [string]$ExternalLocation = '',
    [string]$Cert = '',
    [string]$PackageName = 'SimpleZip.ModernMenu',
    [string]$LogPath = ''
)

$ErrorActionPreference = 'Stop'
if (-not $LogPath) {
    $logDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'SimpleZip\logs'
    $LogPath = Join-Path $logDir 'simplezip.log'
}
$logDir = Split-Path -Parent $LogPath
try { New-Item -ItemType Directory -Force -Path $logDir | Out-Null } catch { }
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Write-SparseLog([string]$Level, [string]$Message) {
    $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff'
    $line = "$ts [$Level] [SparseMenu] $Message"
    try { [IO.File]::AppendAllText($LogPath, $line + "`r`n", $utf8) } catch { }
}

function Write-SparseTiming([string]$Step, [System.Diagnostics.Stopwatch]$Watch) {
    Write-SparseLog 'TIMING' ("{0} 耗时={1}ms" -f $Step, [int]$Watch.ElapsedMilliseconds)
}

trap {
    Write-SparseLog 'ERROR' ("Action=$Action 失败: " + $_.Exception.Message)
    Write-Error $_.Exception.Message
    exit 1
}

function Test-IsWindows11 {
    $build = [Environment]::OSVersion.Version.Build
    return ($build -ge 22000)
}

function Get-CertThumbprint([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { throw "未找到证书文件：$Path" }
    $c = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($Path)
    return $c.Thumbprint
}

function Import-SparseTrust([string]$CertPath) {
    $thumb = Get-CertThumbprint $CertPath
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CertPath)
    $location = [System.Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine
    $flagReadWrite = [System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite
    $findType = [System.Security.Cryptography.X509Certificates.X509FindType]::FindByThumbprint
    Write-SparseLog 'INFO' "导入证书信任 thumbprint=$thumb store=LocalMachine Root+TrustedPeople cert=$CertPath"
    foreach ($storeName in @('Root', 'TrustedPeople')) {
        $store = New-Object System.Security.Cryptography.X509Certificates.X509Store($storeName, $location)
        try {
            $store.Open($flagReadWrite)
            $found = $store.Certificates.Find($findType, $thumb, $false)
            if ($found.Count -eq 0) {
                $store.Add($cert)
                Write-SparseLog 'INFO' "已导入证书 store=LocalMachine\$storeName thumbprint=$thumb"
            } else {
                Write-SparseLog 'INFO' "证书已存在 store=LocalMachine\$storeName thumbprint=$thumb"
            }
        } finally {
            $store.Close()
        }
    }
    Write-SparseLog 'INFO' "证书信任导入完成 thumbprint=$thumb"
    return $thumb
}

function Remove-SparseTrust([string]$CertPath) {
    $thumb = Get-CertThumbprint $CertPath
    $location = [System.Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine
    $flagReadWrite = [System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite
    $findType = [System.Security.Cryptography.X509Certificates.X509FindType]::FindByThumbprint
    Write-SparseLog 'INFO' "移除证书信任 thumbprint=$thumb cert=$CertPath"
    foreach ($storeName in @('Root', 'TrustedPeople')) {
        $store = $null
        try {
            $store = New-Object System.Security.Cryptography.X509Certificates.X509Store($storeName, $location)
            $store.Open($flagReadWrite)
            $found = $store.Certificates.Find($findType, $thumb, $false)
            if ($found.Count -gt 0) {
                foreach ($c in $found) { $store.Remove($c) }
                Write-SparseLog 'INFO' "已移除证书 store=LocalMachine\$storeName thumbprint=$thumb count=$($found.Count)"
            }
        } catch {
            Write-SparseLog 'WARN' "移除证书失败 store=LocalMachine\$storeName err=$($_.Exception.Message)"
        } finally {
            if ($store) { try { $store.Close() } catch { } }
        }
    }
    Write-SparseLog 'INFO' "证书信任移除完成 thumbprint=$thumb"
    return $thumb
}

function Register-SparsePackage([string]$PackagePath, [string]$ExternalDir) {
    if (-not (Test-Path -LiteralPath $PackagePath)) { throw "未找到稀疏包：$PackagePath" }
    if (-not (Test-Path -LiteralPath $ExternalDir)) { throw "未找到外部安装目录：$ExternalDir" }
    $ext = (Resolve-Path -LiteralPath $ExternalDir).Path
    $pkg = (Resolve-Path -LiteralPath $PackagePath).Path
    Import-Module Appx -ErrorAction Stop
    try {
        Add-AppxPackage -Path $pkg -ExternalLocation $ext -ForceUpdateFromAnyVersion -ErrorAction Stop
    } catch {
        Write-SparseLog 'WARN' "增量注册失败，尝试移除旧包后重试: $($_.Exception.Message)"
        Get-AppxPackage -Name $PackageName | ForEach-Object {
            Remove-AppxPackage -Package $_.PackageFullName -ErrorAction SilentlyContinue
        }
        Add-AppxPackage -Path $pkg -ExternalLocation $ext -ForceUpdateFromAnyVersion -ErrorAction Stop
    }
    $installed = Get-AppxPackage -Name $PackageName | Sort-Object Version -Descending | Select-Object -First 1
    if (-not $installed) { throw "注册后未查询到包 $PackageName" }
    Write-SparseLog 'INFO' "稀疏包注册完成 Name=$($installed.Name) FullName=$($installed.PackageFullName) Status=$($installed.Status) Family=$($installed.PackageFamilyName) InstallLocation=$($installed.InstallLocation)"
    return $installed
}

function Remove-SparsePackage([switch]$Fast) {
    if ($Fast) {
        # Win10 清理常见路径：未检测到当前用户包目录时避免加载 Appx 模块（约省 1.5-2s）
        $packagesRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Packages'
        $exists = $false
        try {
            $exists = @(Get-ChildItem -LiteralPath $packagesRoot -Directory -Filter ($PackageName + '_*') -ErrorAction SilentlyContinue).Count -gt 0
        } catch { $exists = $true }
        if (-not $exists) {
            Write-SparseLog 'INFO' "未检测到 $PackageName 本地包目录，跳过 Appx 模块加载"
            return 0
        }
    }
    Import-Module Appx -ErrorAction Stop
    $list = @(Get-AppxPackage -Name $PackageName)
    $removed = 0
    foreach ($p in $list) {
        try {
            Remove-AppxPackage -Package $p.PackageFullName -ErrorAction Stop
            $removed++
            Write-SparseLog 'INFO' "已移除稀疏包 FullName=$($p.PackageFullName)"
        } catch {
            Write-SparseLog 'WARN' "移除稀疏包失败 FullName=$($p.PackageFullName) err=$($_.Exception.Message)"
        }
    }
    Write-SparseLog 'INFO' "稀疏包移除结束 found=$($list.Count) removed=$removed"
    return $removed
}

function Invoke-ShellRefresh {
    $ie = Join-Path $env:WINDIR 'System32\ie4uinit.exe'
    if (-not (Test-Path -LiteralPath $ie)) { return }
    try {
        $p = Start-Process -FilePath $ie -ArgumentList '-show' -PassThru -WindowStyle Hidden
        if ($p) { [void]$p.WaitForExit(1500) }
        Write-SparseLog 'INFO' "已通知 Explorer 刷新 Shell（ie4uinit -show）"
    } catch {
        Write-SparseLog 'WARN' "Shell 通知失败（不影响经典菜单，可下次重启 Explorer 生效）: $($_.Exception.Message)"
    }
}

$totalWatch = [System.Diagnostics.Stopwatch]::StartNew()
$build = [Environment]::OSVersion.Version.Build
$isWin11 = Test-IsWindows11

if ($Action -eq 'Install') {
    Write-SparseLog 'INFO' "Install 开始 osBuild=$build isWin11=$isWin11 package=$Package external=$ExternalLocation cert=$Cert"
    if (-not $isWin11) {
        Write-SparseLog 'INFO' "Windows 10 (build $build < 22000)：跳过现代菜单注册，清理历史稀疏包与证书信任"
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $removed = Remove-SparsePackage -Fast
        Write-SparseTiming 'Win10清理稀疏包' $sw

        $sw.Restart()
        if ($Cert -and (Test-Path -LiteralPath $Cert)) {
            [void](Remove-SparseTrust $Cert)
        } else {
            Write-SparseLog 'WARN' "Win10 清理未提供或未找到证书文件，跳过证书信任移除: $Cert"
        }
        Write-SparseTiming 'Win10清理证书信任' $sw

        Write-SparseTiming 'Install总耗时(Win10跳过注册)' $totalWatch
        Write-Output "Skipped=Win10 osBuild=$build CleanedPackage=$removed"
        exit 0
    }

    if (-not $Cert) { throw "Install 缺少 -Cert 参数" }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $thumb = Import-SparseTrust $Cert
    Write-SparseTiming '导入证书信任' $sw

    $sw.Restart()
    $installed = Register-SparsePackage $Package $ExternalLocation
    Write-SparseTiming '注册稀疏包' $sw

    $sw.Restart()
    Invoke-ShellRefresh
    Write-SparseTiming '通知Shell刷新' $sw

    Write-SparseTiming 'Install总耗时(Win11)' $totalWatch
    Write-Output "Status=$($installed.Status) PackageFullName=$($installed.PackageFullName) PackageFamilyName=$($installed.PackageFamilyName) InstallLocation=$($installed.InstallLocation) CertThumbprint=$thumb"
    exit 0
}

if ($Action -eq 'Uninstall') {
    Write-SparseLog 'INFO' "Uninstall 开始 osBuild=$build packageName=$PackageName cert=$Cert"
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $removed = Remove-SparsePackage
    Write-SparseTiming '卸载移除稀疏包' $sw

    $sw.Restart()
    if ($Cert -and (Test-Path -LiteralPath $Cert)) {
        [void](Remove-SparseTrust $Cert)
    } else {
        Write-SparseLog 'WARN' "卸载未找到证书文件，跳过证书信任移除: $Cert"
    }
    Write-SparseTiming '卸载移除证书信任' $sw
    Write-SparseTiming 'Uninstall总耗时' $totalWatch
    Write-Output "Removed=$removed"
    exit 0
}

if ($Action -eq 'InstallTrust' -or $Action -eq 'UninstallTrust') {
    if ($Action -eq 'InstallTrust') {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $thumb = Import-SparseTrust $Cert
        Write-SparseTiming '导入证书信任' $sw
        Write-Output "Trusted=$thumb"
    } else {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $thumb = Remove-SparseTrust $Cert
        Write-SparseTiming '移除证书信任' $sw
        Write-Output "Untrusted=$thumb"
    }
    exit 0
}

if ($Action -eq 'Register') {
    Write-SparseLog 'INFO' "开始注册稀疏包 name=$PackageName package=$Package external=$ExternalLocation osBuild=$build"
    if (-not $isWin11) {
        Write-SparseLog 'WARN' "Windows 10 (build $build < 22000) 不启用现代菜单，跳过稀疏包注册"
        Write-Output "Skipped=Win10 osBuild=$build"
        exit 0
    }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $installed = Register-SparsePackage $Package $ExternalLocation
    Write-SparseTiming '注册稀疏包' $sw
    Write-Output "Status=$($installed.Status) PackageFullName=$($installed.PackageFullName) PackageFamilyName=$($installed.PackageFamilyName) InstallLocation=$($installed.InstallLocation)"
    exit 0
}

if ($Action -eq 'Unregister') {
    Write-SparseLog 'INFO' "开始移除稀疏包 name=$PackageName osBuild=$build"
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $removed = Remove-SparsePackage
    Write-SparseTiming '移除稀疏包' $sw
    Write-Output "Removed=$removed"
    exit 0
}

if ($Action -eq 'Status') {
    if (-not $isWin11) {
        Write-SparseLog 'INFO' "Status: Skipped OS=Win10 osBuild=$build（仅 Windows 11 build>=22000 启用现代菜单）"
        Write-Output "Status=Skipped OS=Win10 osBuild=$build"
        exit 0
    }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Import-Module Appx -ErrorAction Stop
    $installed = Get-AppxPackage -Name $PackageName | Sort-Object Version -Descending | Select-Object -First 1
    if (-not $installed) {
        Write-SparseLog 'INFO' "稀疏包状态: NotFound name=$PackageName"
        Write-Output 'Status=NotFound'
        exit 5
    }
    Write-SparseTiming '查询稀疏包状态' $sw
    Write-SparseLog 'INFO' "稀疏包状态: Name=$($installed.Name) FullName=$($installed.PackageFullName) Status=$($installed.Status) Family=$($installed.PackageFamilyName) InstallLocation=$($installed.InstallLocation)"
    Write-Output "Status=$($installed.Status) PackageFullName=$($installed.PackageFullName) PackageFamilyName=$($installed.PackageFamilyName) InstallLocation=$($installed.InstallLocation)"
    exit 0
}