# SimpleZip Win11 现代右键菜单稀疏包注册/诊断脚本（Windows PowerShell 5.1 兼容）
param(
    [Parameter(Mandatory=$true)]
    [ValidateSet('InstallTrust','UninstallTrust','Register','Unregister','Status')]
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

trap {
    Write-SparseLog 'ERROR' ("Action=$Action 失败: " + $_.Exception.Message)
    Write-Error $_.Exception.Message
    exit 1
}

function Get-CertThumbprint([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { throw "未找到证书文件：$Path" }
    $c = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($Path)
    return $c.Thumbprint
}

if ($Action -eq 'InstallTrust' -or $Action -eq 'UninstallTrust') {
    $thumb = Get-CertThumbprint $Cert
    $stores = @('Cert:\LocalMachine\Root', 'Cert:\LocalMachine\TrustedPeople')
    if ($Action -eq 'InstallTrust') {
        Write-SparseLog 'INFO' "导入证书信任 thumbprint=$thumb store=LocalMachine Root+TrustedPeople cert=$Cert"
        foreach ($store in $stores) {
            if (-not (Test-Path (Join-Path $store $thumb))) {
                Import-Certificate -FilePath $Cert -CertStoreLocation $store | Out-Null
            }
        }
        Write-SparseLog 'INFO' "证书信任导入完成 thumbprint=$thumb"
        Write-Output "Trusted=$thumb"
    } else {
        Write-SparseLog 'INFO' "移除证书信任 thumbprint=$thumb"
        foreach ($store in $stores) {
            try {
                $item = Get-ChildItem (Join-Path $store $thumb) -ErrorAction SilentlyContinue
                if ($item) { $item | Remove-Item -Force -ErrorAction Stop }
            } catch {
                Write-SparseLog 'WARN' "移除证书失败 store=$store err=$($_.Exception.Message)"
            }
        }
        Write-SparseLog 'INFO' "证书信任移除完成 thumbprint=$thumb"
        Write-Output "Untrusted=$thumb"
    }
    exit 0
}

if ($Action -eq 'Register') {
    $build = [Environment]::OSVersion.Version.Build
    Write-SparseLog 'INFO' "开始注册稀疏包 name=$PackageName package=$Package external=$ExternalLocation osBuild=$build"
    if ($build -lt 19041) {
        Write-SparseLog 'WARN' "系统版本 $build 低于 10.0.19041，不支持 AllowExternalContent 稀疏包，跳过注册"
        exit 0
    }
    if (-not (Test-Path -LiteralPath $Package)) { throw "未找到稀疏包：$Package" }
    if (-not (Test-Path -LiteralPath $ExternalLocation)) { throw "未找到外部安装目录：$ExternalLocation" }
    $ext = (Resolve-Path -LiteralPath $ExternalLocation).Path
    $pkg = (Resolve-Path -LiteralPath $Package).Path
    Import-Module Appx -ErrorAction Stop
    try {
        Add-AppxPackage -Path $pkg -ExternalLocation $ext -ForceUpdateFromAnyVersion -ErrorAction Stop
    } catch {
        Write-SparseLog 'WARN' "增量注册失败，尝试移除旧包后重试: $($_.Exception.Message)"
        Get-AppxPackage -Name $PackageName | ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName -ErrorAction SilentlyContinue }
        Add-AppxPackage -Path $pkg -ExternalLocation $ext -ForceUpdateFromAnyVersion -ErrorAction Stop
    }
    $installed = Get-AppxPackage -Name $PackageName | Sort-Object Version -Descending | Select-Object -First 1
    if (-not $installed) { throw "注册后未查询到包 $PackageName" }
    Write-SparseLog 'INFO' "稀疏包注册完成 Name=$($installed.Name) FullName=$($installed.PackageFullName) Status=$($installed.Status) Family=$($installed.PackageFamilyName) InstallLocation=$($installed.InstallLocation)"
    Write-Output "Status=$($installed.Status) PackageFullName=$($installed.PackageFullName) PackageFamilyName=$($installed.PackageFamilyName) InstallLocation=$($installed.InstallLocation)"
    exit 0
}

if ($Action -eq 'Unregister') {
    Write-SparseLog 'INFO' "开始移除稀疏包 name=$PackageName"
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
    Write-Output "Removed=$removed"
    exit 0
}

if ($Action -eq 'Status') {
    Import-Module Appx -ErrorAction Stop
    $installed = Get-AppxPackage -Name $PackageName | Sort-Object Version -Descending | Select-Object -First 1
    if (-not $installed) {
        Write-SparseLog 'INFO' "稀疏包状态: NotFound name=$PackageName"
        Write-Output 'Status=NotFound'
        exit 5
    }
    Write-SparseLog 'INFO' "稀疏包状态: Name=$($installed.Name) FullName=$($installed.PackageFullName) Status=$($installed.Status) Family=$($installed.PackageFamilyName) InstallLocation=$($installed.InstallLocation)"
    Write-Output "Status=$($installed.Status) PackageFullName=$($installed.PackageFullName) PackageFamilyName=$($installed.PackageFamilyName) InstallLocation=$($installed.InstallLocation)"
    exit 0
}