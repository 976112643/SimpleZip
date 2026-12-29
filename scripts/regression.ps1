#requires -Version 5.1
param(
    [string]$AppDir = "",
    [string]$WorkRoot = "",
    [switch]$KeepTemp,
    [switch]$SkipProgress
)

# 交付前必跑的真实端到端回归：右键 Shell 扩展、解压确认、冲突/错误弹窗、
# 日志、定位选中目标、进度条、命令行密码脱敏与确认逻辑。
# 用法：
#   pwsh -NoProfile -File scripts\regression.ps1
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\regression.ps1
if ($PSVersionTable.PSEdition -eq 'Core') {
    $reArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath)
    if ($AppDir) { $reArgs += @('-AppDir', $AppDir) }
    if ($WorkRoot) { $reArgs += @('-WorkRoot', $WorkRoot) }
    if ($KeepTemp) { $reArgs += '-KeepTemp' }
    if ($SkipProgress) { $reArgs += '-SkipProgress' }
    & powershell.exe @reArgs
    exit $LASTEXITCODE
}

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName WindowsBase

Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class SimpleZipRegressionWin32
{
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, StringBuilder lParam);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    private static string TextOf(IntPtr h)
    {
        var sb = new StringBuilder(4096);
        SendMessage(h, 0x000D, new IntPtr(4096), sb);
        return sb.ToString();
    }
    private static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(256);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }
    public static IntPtr FindDialogByPid(uint pid, string titlePart)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            if (!IsWindowVisible(h)) return true;
            uint wpid; GetWindowThreadProcessId(h, out wpid);
            if (wpid != pid) return true;
            if (ClassOf(h) != "#32770") return true;
            var sb = new StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            string t = sb.ToString();
            if (titlePart == null || t.IndexOf(titlePart, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                found = h; return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static string[] GetTopTitles(uint pid)
    {
        var list = new List<string>();
        EnumWindows((h, l) =>
        {
            if (!IsWindowVisible(h)) return true;
            uint wpid; GetWindowThreadProcessId(h, out wpid);
            if (wpid != pid) return true;
            var sb = new StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            if (sb.Length > 0) list.Add(sb.ToString());
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
    public static string GetDialogText(IntPtr dlg)
    {
        var sb = new StringBuilder();
        EnumChildWindows(dlg, (h, l) =>
        {
            if (ClassOf(h) == "Static")
            {
                string t = TextOf(h);
                if (!string.IsNullOrEmpty(t)) sb.AppendLine(t);
            }
            return true;
        }, IntPtr.Zero);
        return sb.ToString();
    }
    public static bool ClickButtonByPrefix(IntPtr dlg, string[] prefixes)
    {
        bool clicked = false;
        EnumChildWindows(dlg, (h, l) =>
        {
            if (ClassOf(h) != "Button") return true;
            string t = TextOf(h);
            foreach (string p in prefixes)
            {
                if (!string.IsNullOrEmpty(t) && t.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                {
                    SendMessage(h, 0x00F5, IntPtr.Zero, IntPtr.Zero); // BM_CLICK
                    clicked = true; return false;
                }
            }
            return true;
        }, IntPtr.Zero);
        return clicked;
    }
    public static bool IsDesktopResponsive()
    {
        IntPtr h = FindWindow("Progman", null);
        if (h == IntPtr.Zero) h = FindWindow("Shell_TrayWnd", null);
        if (h == IntPtr.Zero) return false;
        IntPtr res;
        IntPtr ok = SendMessageTimeout(h, 0x0000, IntPtr.Zero, IntPtr.Zero, 0x0002, 800, out res);
        return ok != IntPtr.Zero;
    }
}
"@

Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Reflection;

public static class SimpleZipLogicProbe
{
    private static object Eval(MethodInfo m, bool current, string[] names, string target, int files, long size, long packed)
    {
        return m.Invoke(null, new object[] { current, names, target, files, size, packed });
    }
    private static string F(object o, string prop)
    {
        return Convert.ToString(o.GetType().GetProperty(prop).GetValue(o, null));
    }
    public static string Run(string exePath, string target)
    {
        Assembly asm = Assembly.Load(File.ReadAllBytes(exePath));
        Type t = asm.GetType("SimpleZip.Services.ShellCli");
        MethodInfo m = t.GetMethod("EvaluateOneClickExtract");
        object r1 = Eval(m, true, new[] { "a", "b", "c", "d", "e" }, target, 5, 100, 50);
        object r2 = Eval(m, true, new[] { "a", "b", "c", "d", "e", "f" }, target, 6, 100, 50);
        object r3 = Eval(m, true, new[] { "已存在1.txt", "已存在2.txt", "a", "b", "c", "d", "e" }, target, 7, 100, 50);
        object r4 = Eval(m, true, new[] { "文件夹" }, target, 40, 100, 50);
        object r5 = Eval(m, false, new[] { "a", "b", "c", "d", "e", "f", "g" }, target, 7, 100, 50);
        object r6 = Eval(m, false, new[] { "a" }, target, 1, 5368709120L, 10485760L);
        object r7 = Eval(m, false, new[] { "a" }, target, 1, 22548578304L, 1073741824L);
        object r8 = Eval(m, false, new[] { "a" }, target, 1, 4294967296L, 1048576L);
        return string.Join(";", new[] {
            "r1=" + F(r1, "NewTopLevelCount") + "/" + F(r1, "NeedConfirm"),
            "r2=" + F(r2, "NewTopLevelCount") + "/" + F(r2, "ManyNewTopLevel") + "/" + F(r2, "NeedConfirm"),
            "r3=" + F(r3, "NewTopLevelCount") + "/" + F(r3, "NeedConfirm"),
            "r4=" + F(r4, "NewTopLevelCount") + "/" + F(r4, "NeedConfirm"),
            "r5=" + F(r5, "ManyNewTopLevel") + "/" + F(r5, "NeedConfirm"),
            "r6=" + F(r6, "HighRatio") + "/" + F(r6, "Bomb") + "/" + F(r6, "NeedConfirm"),
            "r7=" + F(r7, "Huge") + "/" + F(r7, "Bomb") + "/" + F(r7, "NeedConfirm"),
            "r8=" + F(r8, "HighRatio") + "/" + F(r8, "Huge")
        });
    }
}
'@
$script:Failures = 0
$script:Passes = 0
function Check([bool]$Condition, [string]$Message) {
    if ($Condition) { $script:Passes++; Write-Host "  [OK] $Message" }
    else { $script:Failures++; Write-Host "  [FAIL] $Message" }
}
function CaseStart([string]$Name) { Write-Host "`n=== $Name ===" }
function FailCase([string]$Name, [string]$Reason) { $script:Failures++; Write-Host "  [FAIL] $Name 异常: $Reason" }

# ---------- 路径与工具 ----------
$repo = Split-Path $PSScriptRoot -Parent
if (-not $AppDir) { $AppDir = Join-Path $repo 'release\SimpleZip' }
$AppDir = (Resolve-Path -LiteralPath $AppDir).Path
$AppExe = Join-Path $AppDir 'SimpleZip.exe'
$Dll = Join-Path $AppDir '7-zip.dll'
$SevenZipExe = Join-Path $AppDir '7z.exe'
if (-not (Test-Path -LiteralPath $AppExe)) { throw "找不到 $AppExe" }
if (-not (Test-Path -LiteralPath $Dll)) { throw "找不到 $Dll" }
if (-not (Test-Path -LiteralPath $SevenZipExe)) { throw "找不到 $SevenZipExe" }

if (-not $WorkRoot) {
    if (Test-Path 'E:\') { $WorkRoot = 'E:\Temp\SimpleZipRegression' }
    else { $WorkRoot = Join-Path $env:TEMP 'SimpleZipRegression' }
}
$WorkRoot = [IO.Path]::GetFullPath($WorkRoot)
$DesktopDir = [Environment]::GetFolderPath('DesktopDirectory')
if (-not $DesktopDir) { $DesktopDir = [Environment]::GetFolderPath('Desktop') }
$DesktopRoot = Join-Path $DesktopDir ('SimpleZip回归临时_' + (Get-Date -Format 'MMdd_HHmmss'))
$ToolDir = Join-Path $WorkRoot 'tools'
$ToolExe = Join-Path $ToolDir 'ShellExtTest.exe'
$LogPath = Join-Path $env:LOCALAPPDATA 'SimpleZip\logs\simplezip.log'
$script:LogStart = 0
if (Test-Path -LiteralPath $LogPath) { try { $script:LogStart = (Get-Item -LiteralPath $LogPath).Length } catch { $script:LogStart = 0 } }
$script:GuardRoots = @($DesktopRoot, $WorkRoot)

function Get-TestProcesses {
    $list = @()
    try {
        foreach ($p in @(Get-Process -Name SimpleZip -ErrorAction SilentlyContinue)) {
            try { if ($p.Path -and ($p.Path -ieq $AppExe)) { $list += $p } } catch { }
        }
    } catch { }
    return $list
}
function Stop-TestProcesses {
    foreach ($p in @(Get-TestProcesses)) { try { $p.Kill() } catch { } }
    Start-Sleep -Milliseconds 200
}
function Get-UiaWindowNames([int]$ProcessId) {
    $names = @()
    try {
        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId)
        $wins = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
        foreach ($w in $wins) { try { $n = $w.Current.Name; if ($n) { $names += $n } } catch { } }
    } catch { }
    return $names
}
function Find-UiaWindow([int]$ProcessId, [string]$TitlePart, [int]$TimeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        try {
            $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId)
            $wins = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
            foreach ($w in $wins) {
                try { if ($w.Current.Name -and $w.Current.Name.Contains($TitlePart)) { return $w } } catch { }
            }
        } catch { }
        Start-Sleep -Milliseconds 100
    }
    return $null
}
function Get-UiaTexts($Win) {
    $texts = @()
    try {
        $all = $Win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($el in $all) {
            try {
                if ($el.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text) {
                    $n = $el.Current.Name
                    if ($n) { $texts += $n }
                }
            } catch { }
        }
    } catch { }
    return $texts
}
function Click-UiaButton($Win, [string]$Name, [int]$TimeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        try {
            $btns = $Win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
            foreach ($b in $btns) {
                try {
                    if ($b.Current.Name -eq $Name) {
                        if (-not $b.Current.IsEnabled) { continue }
                        $inv = $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
                        $inv.Invoke()
                        return $true
                    }
                } catch { }
            }
        } catch { }
        Start-Sleep -Milliseconds 120
    }
    return $false
}
function Wait-UiaDialogReady([int]$ProcessId, [string]$TitlePart, [string]$ButtonName, [int]$TimeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $lastWin = $null
    $diag = '未找到窗口'
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $w = Find-UiaWindow $ProcessId $TitlePart 200
        if ($null -ne $w) {
            $lastWin = $w
            try {
                $btns = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                    (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
                $names = @()
                $foundDisabled = $false
                foreach ($b in $btns) {
                    try {
                        $n = $b.Current.Name
                        $names += $n
                        if ($n -eq $ButtonName) {
                            if ($b.Current.IsEnabled) { return @{ Ready = $true; Window = $w; Diag = '' } }
                            $foundDisabled = $true
                            $diag = "按钮 '$ButtonName' 未启用"
                        }
                    } catch { }
                }
                if (-not $foundDisabled) { $diag = "未找到按钮 '$ButtonName'，现有按钮: $($names -join ',')" }
            } catch { $diag = "读取窗口内容失败: $($_.Exception.Message)" }
        }
        Start-Sleep -Milliseconds 100
    }
    return @{ Ready = $false; Window = $lastWin; Diag = $diag }
}
function Wait-ProcExit($Proc, [int]$TimeoutMs = 12000) {
    if ($null -eq $Proc) { return $false }
    try { return $Proc.WaitForExit($TimeoutMs) } catch { return $false }
}
function Wait-NewTestProcess([int[]]$BeforeIds, [int]$TimeoutMs = 6000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        foreach ($p in @(Get-TestProcesses)) {
            if ($BeforeIds -notcontains $p.Id) { return $p }
        }
        Start-Sleep -Milliseconds 80
    }
    return $null
}
function Wait-FastComplete([scriptblock]$Condition, [int]$TimeoutMs = 15000, [string[]]$Forbid = @('确认解压', '操作失败', '参数名')) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $titles = @{}
    $forbiddenSeen = @()
    $sawProc = $false
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $procs = @(Get-TestProcesses)
        if ($procs.Count -gt 0) { $sawProc = $true }
        foreach ($p in $procs) {
            $procId = $p.Id
            foreach ($t in @(Get-UiaWindowNames $procId)) {
                $titles[$t] = 1
                foreach ($f in $Forbid) { if ($t -like "*$f*") { $forbiddenSeen += $t } }
            }
            foreach ($t in @([SimpleZipRegressionWin32]::GetTopTitles([uint32]$procId))) {
                $titles[$t] = 1
                foreach ($f in $Forbid) { if ($t -like "*$f*") { $forbiddenSeen += $t } }
            }
        }
        $done = $false
        try { $done = [bool](& $Condition) } catch { $done = $false }
        if ($done -and (@(Get-TestProcesses).Count -eq 0) -and ($sawProc -or $sw.ElapsedMilliseconds -gt 800)) {
            Start-Sleep -Milliseconds 180
            if (@(Get-TestProcesses).Count -eq 0) {
                try { if ([bool](& $Condition)) { return @{ Ok = $true; Titles = @($titles.Keys); Forbidden = @($forbiddenSeen | Select-Object -Unique) } } } catch { }
            }
        }
        Start-Sleep -Milliseconds 80
    }
    return @{ Ok = $false; Titles = @($titles.Keys); Forbidden = @($forbiddenSeen | Select-Object -Unique) }
}

function Get-LogFrom([long]$Offset) {
    if (-not (Test-Path -LiteralPath $LogPath)) { return '' }
    try {
        $fs = [IO.File]::Open($LogPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        try {
            if ($Offset -lt 0 -or $Offset -gt $fs.Length) { $Offset = 0 }
            [void]$fs.Seek($Offset, [IO.SeekOrigin]::Begin)
            $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8, $true)
            return $sr.ReadToEnd()
        } finally { $fs.Close() }
    } catch { return '' }
}
function Snapshot-LogLen { if (Test-Path -LiteralPath $LogPath) { try { return [long](Get-Item -LiteralPath $LogPath).Length } catch { } }; return [long]0 }
function Get-LogDelta([long]$Offset) { return Get-LogFrom $Offset }

function Close-TestExplorerWindows {
    try {
        $shell = New-Object -ComObject Shell.Application
        foreach ($w in @($shell.Windows())) {
            try {
                $loc = $w.LocationURL
                if (-not $loc) { continue }
                $path = ([Uri]$loc).LocalPath
                if (-not $path) { continue }
                $match = $false
                foreach ($root in $script:GuardRoots) {
                    if ($root -and ($path.TrimEnd('\') -ieq $root.TrimEnd('\') -or $path.StartsWith($root.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase))) { $match = $true; break }
                }
                if ($match) { try { $w.Quit() } catch { } }
            } catch { }
        }
    } catch { }
}
function Close-TestDialog([IntPtr]$Dlg, [string[]]$ButtonPrefixes) {
    if ($Dlg.ToInt64() -eq 0) { return $false }
    return [SimpleZipRegressionWin32]::ClickButtonByPrefix($Dlg, $ButtonPrefixes)
}
function Get-TestExplorerStates {
    $list = @()
    try {
        $shell = New-Object -ComObject Shell.Application
        foreach ($w in @($shell.Windows())) {
            try {
                $loc = $w.LocationURL
                if (-not $loc) { continue }
                $path = ([Uri]$loc).LocalPath
                if (-not $path) { continue }
                $match = $false
                foreach ($root in $script:GuardRoots) {
                    if ($root -and ($path.TrimEnd('\') -ieq $root.TrimEnd('\') -or $path.StartsWith($root.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase))) { $match = $true; break }
                }
                if (-not $match) { continue }
                $sel = @()
                try { $sel = @($w.Document.SelectedItems() | ForEach-Object { $_.Name }) } catch { }
                $list += [pscustomobject]@{ Path = $path; Selected = @($sel) }
            } catch { }
        }
    } catch { }
    return $list
}
function Wait-ExplorerSelection([string]$Folder, [string]$Leaf, [int]$TimeoutMs = 3500) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        foreach ($st in @(Get-TestExplorerStates)) {
            if ([string]::Equals($st.Path.TrimEnd('\'), $Folder.TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) {
                foreach ($n in @($st.Selected)) {
                    if ([string]::Equals([string]$n, $Leaf, [StringComparison]::OrdinalIgnoreCase)) { return $true }
                }
            }
        }
        Start-Sleep -Milliseconds 150
    }
    return $false
}
function Find-OwnedUiaWindow($MainWindow, [string]$TitlePart, [int]$TimeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $winCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        try {
            $wins = $MainWindow.FindAll([System.Windows.Automation.TreeScope]::Descendants, $winCond)
            foreach ($w in $wins) {
                try { if ($w.Current.Name -and $w.Current.Name.Contains($TitlePart)) { return $w } } catch { }
            }
        } catch { }
        Start-Sleep -Milliseconds 120
    }
    return $null
}
function Wait-UiaMainWindowButton([int]$ProcessId, [string]$TitlePart, [string]$AutomationId, [int]$TimeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $last = $null
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $AutomationId)
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $w = Find-UiaWindow $ProcessId $TitlePart 250
        if ($null -ne $w) {
            $last = $w
            try {
                $el = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
                if ($null -ne $el -and $el.Current.IsEnabled) { return @{ Window = $w; Button = $el } }
            } catch { }
        }
        Start-Sleep -Milliseconds 120
    }
    return @{ Window = $last; Button = $null }
}
function Wait-UiaByIdEnabled($Root, [string]$AutomationId, [int]$TimeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $AutomationId)
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        try {
            $el = $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
            if ($null -ne $el -and $el.Current.IsEnabled) { return $el }
        } catch { }
        Start-Sleep -Milliseconds 120
    }
    return $null
}
function Invoke-UiaElement($El) {
    if ($null -eq $El) { return $false }
    try { $El.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); return $true } catch { return $false }
}
function Get-UiaSelectedRowNames($MainWindow) {
    $names = @()
    try {
        $lvCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'FileListView')
        $lv = $MainWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $lvCond)
        if ($null -eq $lv) { return @() }
        $sp = $lv.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
        $textCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
        foreach ($item in @($sp.Current.GetSelection())) {
            $rowTexts = @()
            try {
                foreach ($t in $item.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCond)) {
                    try { if ($t.Current.Name) { $rowTexts += $t.Current.Name } } catch { }
                }
            } catch { }
            if ($rowTexts.Count -gt 0) { $names += $rowTexts[0] } else { $names += $item.Current.Name }
        }
    } catch { }
    return @($names)
}
function Get-UiaValueById($Root, [string]$AutomationId) {
    try {
        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $AutomationId)
        $el = $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
        if ($null -eq $el) { return '' }
        $vp = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        return [string]$vp.Current.Value
    } catch { return '' }
}
function Close-UiaWindow($Win) {
    try { $Win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); return $true } catch { return $false }
}
function Find-Win32Dialog([int]$ProcessId, [string]$TitlePart, [int]$TimeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $h = [SimpleZipRegressionWin32]::FindDialogByPid([uint32]$ProcessId, $TitlePart)
        if ($h.ToInt64() -ne 0) { return $h }
        Start-Sleep -Milliseconds 100
    }
    return [IntPtr]::Zero
}

function Invoke-ShellExt([string]$Action, [string[]]$Paths) {
    $before = @()
    foreach ($p in @(Get-TestProcesses)) { $before += [int]$p.Id }
    $output = (& $ToolExe $Dll invoke $Action @Paths 2>&1 | Out-String)
    $code = $LASTEXITCODE
    Check ($code -eq 0) "ShellExtTest invoke $Action 退出码=$code"
    $m = [regex]::Match($output, 'INVOKED\s+action=(\S+)\s+id=(\d+)\s+hr=0x([0-9A-Fa-f]+)\s+elapsed_ms=(\d+)\s+text=\[(.*?)\]')
    if ($m.Success) {
        $hr = $m.Groups[3].Value
        $elapsed = [int]$m.Groups[4].Value
        $text = $m.Groups[5].Value
        Check ($hr -match '^0+$') "InvokeCommand 成功 hr=0x$hr ($Action)"
        Check ($elapsed -lt 1500) "InvokeCommand 快速返回 elapsed=${elapsed}ms ($Action)"
        Write-Host "  menu_item=[$text]"
    } else {
        Check $false "无法解析 ShellExtTest 输出: $output"
    }
    return ,$before
}

function New-TestArchive([string]$ArchivePath, [string]$FormatSwitch, [string[]]$Items, [string]$WorkDir) {
    if (Test-Path -LiteralPath $ArchivePath) { Remove-Item -LiteralPath $ArchivePath -Force }
    $old = Get-Location
    try {
        Set-Location -LiteralPath $WorkDir
        $out = (& $SevenZipExe a $FormatSwitch -y -- $ArchivePath @Items 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0) { throw "创建测试压缩包失败 $ArchivePath : $out" }
    } finally { Set-Location $old }
}
function Write-TestFile([string]$Path, [string]$Content) {
    $dir = Split-Path $Path -Parent
    if (-not (Test-Path -LiteralPath $dir)) { [void](New-Item -ItemType Directory -Path $dir -Force) }
    [IO.File]::WriteAllText($Path, $Content, (New-Object Text.UTF8Encoding($false)))
}
function Invoke-Case([string]$Name, [scriptblock]$Body) {
    CaseStart $Name
    try { & $Body }
    catch { FailCase $Name $_.Exception.Message }
    finally {
        Stop-TestProcesses
        Close-TestExplorerWindows
        Start-Sleep -Milliseconds 150
    }
}

function Get-RepoVsDevCmd {
    $candidates = @(
        'C:\Program Files\Microsoft Visual Studio\18\Community\Common7\Tools\VsDevCmd.bat',
        'C:\Program Files\Microsoft Visual Studio\2022\Community\Common7\Tools\VsDevCmd.bat',
        'C:\Program Files\Microsoft Visual Studio\2022\Professional\Common7\Tools\VsDevCmd.bat',
        'C:\Program Files\Microsoft Visual Studio\2022\Enterprise\Common7\Tools\VsDevCmd.bat'
    )
    foreach ($c in $candidates) { if (Test-Path -LiteralPath $c) { return $c } }
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $inst = (& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath 2>$null | Select-Object -First 1)
        if ($inst) {
            $c = Join-Path $inst.Trim() 'Common7\Tools\VsDevCmd.bat'
            if (Test-Path -LiteralPath $c) { return $c }
        }
    }
    return $null
}

# ---------- 准备环境 ----------
Write-Host "SimpleZip 回归测试"
Write-Host "AppDir=$AppDir"
Write-Host "DesktopRoot=$DesktopRoot"
Write-Host "WorkRoot=$WorkRoot"
Write-Host "LogPath=$LogPath"
if (Test-Path -LiteralPath $WorkRoot) { Remove-Item -LiteralPath $WorkRoot -Recurse -Force -ErrorAction SilentlyContinue }
if (Test-Path -LiteralPath $DesktopRoot) { Remove-Item -LiteralPath $DesktopRoot -Recurse -Force -ErrorAction SilentlyContinue }
[void](New-Item -ItemType Directory -Path $WorkRoot -Force)
[void](New-Item -ItemType Directory -Path $DesktopRoot -Force)
[void](New-Item -ItemType Directory -Path $ToolDir -Force)

$vsdev = Get-RepoVsDevCmd
if (-not $vsdev) { throw '找不到 Visual Studio VsDevCmd.bat（需要 VC 工具链编译 ShellExtTest.cpp）' }
$srcCpp = Join-Path $PSScriptRoot 'tools\ShellExtTest.cpp'
if (-not (Test-Path -LiteralPath $srcCpp)) { throw "找不到 $srcCpp" }
Write-Host "编译 ShellExtTest..."
$oldCwd = Get-Location
Set-Location -LiteralPath $WorkRoot
$compileCmd = 'call "' + $vsdev + '" -arch=x64 -host_arch=x64 >nul && cl /nologo /utf-8 /EHsc /O2 /Fe:"' + $ToolExe + '" "' + $srcCpp + '" /link shell32.lib ole32.lib shlwapi.lib user32.lib'
$compileOut = (& cmd /c $compileCmd 2>&1 | Out-String)
Set-Location $oldCwd
if (-not (Test-Path -LiteralPath $ToolExe)) { throw "ShellExtTest 编译失败: $compileOut" }

Push-Location $WorkRoot
try {
    # ---------- 1. 确认逻辑单元测试 ----------
    Invoke-Case '确认规则逻辑（ShellCli.EvaluateOneClickExtract）' {
        $target = Join-Path $WorkRoot 'logic'
        [void](New-Item -ItemType Directory -Path $target -Force)
        Write-TestFile (Join-Path $target '已存在1.txt') 'x'
        Write-TestFile (Join-Path $target '已存在2.txt') 'x'
        $probe = [SimpleZipLogicProbe]::Run($AppExe, $target)
        Write-Host "  probe=$probe"
        Check ($probe -match '(^|;)r1=5/False(;|$)') '当前文件夹新增 5 个顶层条目：不确认'
        Check ($probe -match '(^|;)r2=6/True/True(;|$)') '当前文件夹新增 6 个顶层条目：需要确认'
        Check ($probe -match '(^|;)r3=5/False(;|$)') '已有同名顶层项扣除后不确认'
        Check ($probe -match '(^|;)r4=1/False(;|$)') '单个根文件夹算 1 项'
        Check ($probe -match '(^|;)r5=False/False(;|$)') '非当前文件夹（包名文件夹/指定文件夹）不按条目数确认'
        Check ($probe -match '(^|;)r6=True/True/True(;|$)') '压缩包炸弹：>4GB 且压缩比 >100:1 需确认'
        Check ($probe -match '(^|;)r7=True/True/True(;|$)') '压缩包炸弹：>20GB 需确认'
        Check ($probe -match '(^|;)r8=False/False(;|$)') '边界：恰好 4GB 不触发压缩比炸弹'
    }

    # ---------- 2. 右键菜单项显示规则 ----------
    Invoke-Case '右键菜单项显示与隐藏规则' {
        $mroot = Join-Path $WorkRoot 'menus'
        $arcDir = Join-Path $mroot 'arc'; [void](New-Item -ItemType Directory -Path $arcDir -Force)
        Write-TestFile (Join-Path $arcDir 'a.txt') 'alpha'
        Write-TestFile (Join-Path $arcDir 'b.txt') 'beta'
        $zip1 = Join-Path $mroot '单包 测试.zip'
        $zip2 = Join-Path $mroot '第二包.zip'
        New-TestArchive $zip1 '-tzip' @('a.txt', 'b.txt') $arcDir
        New-TestArchive $zip2 '-tzip' @('a.txt') $arcDir
        $txt = Join-Path $mroot '普通文件.txt'; Write-TestFile $txt 'hello'
        $folder = Join-Path $mroot '普通文件夹'; [void](New-Item -ItemType Directory -Path $folder -Force)

        function Dump-Menu([string[]]$MenuPaths) {
            $out = (& $ToolExe $Dll dump @MenuPaths 2>&1 | Out-String)
            Check ($LASTEXITCODE -eq 0) ("dump 退出码=0: " + (($MenuPaths | ForEach-Object { Split-Path $_ -Leaf }) -join ' + '))
            return $out
        }
        $dArc = Dump-Menu @($zip1)
        Check ($dArc -match 'LEAF=\[解压到当前文件夹\]') '单压缩包：显示“解压到当前文件夹”'
        Check ($dArc -match 'LEAF=\[解压到指定文件夹\.\.\.\]') '单压缩包：显示“解压到指定文件夹...”'
        Check ($dArc -match 'LEAF=\[测试压缩包\]') '单压缩包：显示“测试压缩包”'
        Check ($dArc -match 'LEAF=\[添加到压缩包\.\.\.\]') '单压缩包：显示“添加到压缩包...”'
        $dTxt = Dump-Menu @($txt)
        Check (-not ($dTxt -match 'LEAF=\[解压到当前文件夹\]')) '普通文件：不显示解压项'
        Check (-not ($dTxt -match 'LEAF=\[测试压缩包\]')) '普通文件：不显示“测试压缩包”项'
        Check ($dTxt -match 'LEAF=\[添加到压缩包\.\.\.\]') '普通文件：显示压缩项'
        Check ($dTxt -match 'LEAF=\[SHA-256\]') '普通文件：显示 CRC SHA 子菜单'
        $dFolder = Dump-Menu @($folder)
        Check (-not ($dFolder -match 'LEAF=\[解压到当前文件夹\]')) '文件夹：不显示解压项'
        Check ($dFolder -match 'LEAF=\[添加到压缩包\.\.\.\]') '文件夹：显示压缩项'
        $dMulti = Dump-Menu @($zip1, $txt)
        Check (-not ($dMulti -match 'LEAF=\[解压到当前文件夹\]')) '混合多选：不显示解压项'
        Check (-not ($dMulti -match 'LEAF=\[测试压缩包\]')) '混合多选：不显示测试压缩包项'
        Check ($dMulti -match 'LEAF=\[添加到压缩包\.\.\.\]') '混合多选：仍显示压缩项'
        $dTwoArc = Dump-Menu @($zip1, $zip2)
        Check (-not ($dTwoArc -match 'LEAF=\[解压到当前文件夹\]')) '多压缩包：不显示解压项'
        Check (-not ($dTwoArc -match 'LEAF=\[测试压缩包\]')) '多压缩包：不显示测试压缩包项'
        $dDrive = Dump-Menu @('C:\')
        Check ($dDrive -match 'REALCOUNT=0') '驱动器根目录：不显示右键扩展菜单'
    }

    # ---------- 3. 右键解压：到包名文件夹（不确认）----------
    Invoke-Case '右键 解压到包名文件夹（多顶层条目不确认）' {
        $dir = Join-Path $DesktopRoot '解压到包名 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $src = Join-Path $WorkRoot 'src_extractto'
        [void](New-Item -ItemType Directory -Path $src -Force)
        for ($i = 1; $i -le 7; $i++) { Write-TestFile (Join-Path $src ("散文件 $i.txt")) "数据 $i" }
        $arc = Join-Path $dir '多根 资料包.zip'
        New-TestArchive $arc '-tzip' @('散文件 1.txt', '散文件 2.txt', '散文件 3.txt', '散文件 4.txt', '散文件 5.txt', '散文件 6.txt', '散文件 7.txt') $src
        $off = Snapshot-LogLen
        [void](Invoke-ShellExt 'extractto' @($arc))
        $outDir = Join-Path $dir '多根 资料包'
        $res = Wait-FastComplete { (Test-Path -LiteralPath (Join-Path $outDir '散文件 7.txt')) } 15000
        Check $res.Ok '后台解压完成且进程自动退出'
        Check (@($res.Forbidden).Count -eq 0) '未出现确认框/错误弹窗'
        for ($i = 1; $i -le 7; $i++) { Check (Test-Path -LiteralPath (Join-Path $outDir ("散文件 $i.txt"))) "已解压 散文件 $i.txt" }
        $delta = Get-LogDelta $off
        Check ($delta -match 'isCurrentFolder=False') '日志：解压到包名文件夹不按顶层条目确认'
        Check ($delta -match 'event=\[' -and $delta -match 'eventSet=True') '日志：共享内存命名事件已信号'
        Check ($delta -match '定位并选中: \[') '日志：完成后自动定位选中目标'
        Check ($delta -match '7z 步骤 1/1 结束: exitCode=0') '日志：7z 退出码 0'
        Check ($delta -match '7z 任务结束: success=True') '日志：7z 任务成功'
        Check (Wait-ExplorerSelection $dir '多根 资料包') '资源管理器窗口打开并选中解压出的“多根 资料包”文件夹'
    }

    # ---------- 4. 右键解压：当前文件夹单根文件夹（不确认）----------
    Invoke-Case '右键 解压到当前文件夹（单根文件夹不确认）' {
        $dir = Join-Path $DesktopRoot '单根文件夹 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $src = Join-Path $WorkRoot 'src_single'
        $rootFolder = Join-Path $src '资料 文件夹'
        [void](New-Item -ItemType Directory -Path $rootFolder -Force)
        for ($i = 1; $i -le 36; $i++) { Write-TestFile (Join-Path $rootFolder ("文件_$i.txt")) "内容 $i" }
        $arc = Join-Path $dir '单根 资料.7z'
        New-TestArchive $arc '-t7z' @('资料 文件夹') $src
        $off = Snapshot-LogLen
        [void](Invoke-ShellExt 'extracthere' @($arc))
        $outFolder = Join-Path $dir '资料 文件夹'
        $res = Wait-FastComplete { (Test-Path -LiteralPath (Join-Path $outFolder '文件_36.txt')) } 15000
        Check $res.Ok '解压完成且进程自动退出'
        Check (@($res.Forbidden).Count -eq 0) '单根文件夹未弹出确认/错误框'
        Check ((Test-Path -LiteralPath (Join-Path $outFolder '文件_1.txt')) -and (Test-Path -LiteralPath (Join-Path $outFolder '文件_36.txt'))) '单根文件夹内容正确'
        $delta = Get-LogDelta $off
        Check ($delta -match 'isCurrentFolder=True' -and $delta -match 'newTopLevel=1' -and $delta -match 'needConfirm=False') '日志：单根文件夹算 1 项无需确认'
        Check ($delta -match ('定位并选中: \[' + [regex]::Escape($outFolder) + '\]')) '日志：定位并选中解压出的单个根文件夹'
        Check (Wait-ExplorerSelection $dir '资料 文件夹') '资源管理器窗口打开并选中单个根文件夹'
    }

    # ---------- 5. 右键解压：当前文件夹多根条目 -> 确认框 -> 取消 ----------
    Invoke-Case '右键 解压到当前文件夹（7 个根条目确认框-取消）' {
        $dir = Join-Path $DesktopRoot '确认框 取消场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $src = Join-Path $WorkRoot 'src_many'
        [void](New-Item -ItemType Directory -Path $src -Force)
        $names = @()
        for ($i = 1; $i -le 7; $i++) { $n = "根条目 $i.txt"; $names += $n; Write-TestFile (Join-Path $src $n) "值 $i" }
        $arc = Join-Path $dir '多根 散文件.7z'
        New-TestArchive $arc '-t7z' $names $src
        $off = Snapshot-LogLen
        [void](Invoke-ShellExt 'extracthere' @($arc))
        $none = @()
        $proc = Wait-NewTestProcess $none 8000
        if (@(Get-TestProcesses).Count -gt 0 -and $null -eq $proc) { $proc = @(Get-TestProcesses)[0] }
        Check ($null -ne $proc) '确认阶段进程保持运行'
        if ($null -ne $proc) {
            $rd = Wait-UiaDialogReady $proc.Id '确认解压' '取消' 8000
            Check $rd.Ready "弹出“确认解压”对话框$($rd.Diag)"
            $win = $rd.Window
            if ($rd.Ready) {
                $texts = @(Get-UiaTexts $win) -join ' '
                Check ($texts -match '新增\s*7\s*个项目') "确认文案：新增 7 个项目 (实际: $texts)"
                $responsive = $true
                for ($k = 0; $k -lt 3; $k++) { if (-not [SimpleZipRegressionWin32]::IsDesktopResponsive()) { $responsive = $false }; Start-Sleep -Milliseconds 150 }
                Check $responsive '确认框显示期间桌面保持可操作（Progman 响应 WM_NULL）'
                Check (Click-UiaButton $win '取消') '点击“取消”'
            }
            Check (Wait-ProcExit $proc 8000) '取消后进程自动退出'
        }
        for ($i = 1; $i -le 7; $i++) { Check (-not (Test-Path -LiteralPath (Join-Path $dir ("根条目 $i.txt")))) "取消后未解压 根条目 $i.txt" }
        $delta = Get-LogDelta $off
        Check ($delta -match '一键解压确认: 弹出确认框' -and $delta -match 'manyNewTopLevel=True') '日志：确认框触发原因'
        Check ($delta -match '一键解压确认: 用户选择=取消') '日志：用户选择取消'
        Check ($delta -notmatch '操作失败') '日志：无操作失败'
    }

    # ---------- 6. 右键解压：当前文件夹多根条目 -> 确认框 -> 继续 ----------
    Invoke-Case '右键 解压到当前文件夹（7 个根条目确认框-继续）' {
        $dir = Join-Path $DesktopRoot '确认框 继续场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $src = Join-Path $WorkRoot 'src_many2'
        [void](New-Item -ItemType Directory -Path $src -Force)
        $names = @()
        for ($i = 1; $i -le 7; $i++) { $n = "条目 $i.txt"; $names += $n; Write-TestFile (Join-Path $src $n) "内容 $i" }
        $arc = Join-Path $dir '继续 包.7z'
        New-TestArchive $arc '-t7z' $names $src
        $off = Snapshot-LogLen
        [void](Invoke-ShellExt 'extracthere' @($arc))
        $bad = $false
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $proc = $null
        while ($sw.ElapsedMilliseconds -lt 8000 -and $null -eq $proc) { $ps = @(Get-TestProcesses); if ($ps.Count -gt 0) { $proc = $ps[0] }; if ($null -eq $proc) { Start-Sleep -Milliseconds 100 } }
        for ($i = 1; $i -le 7; $i++) { if (Test-Path -LiteralPath (Join-Path $dir ("条目 $i.txt"))) { $bad = $true } }
        Check (-not $bad) '确认前未提前解压文件'
        Check ($null -ne $proc) '确认阶段进程保持运行'
        if ($null -ne $proc) {
            $rd = Wait-UiaDialogReady $proc.Id '确认解压' '继续解压' 8000
            Check $rd.Ready "弹出“确认解压”对话框$($rd.Diag)"
            $win = $rd.Window
            if ($rd.Ready) {
                $texts = @(Get-UiaTexts $win) -join ' '
                Check ($texts -match '新增\s*7\s*个项目') '确认文案：新增 7 个项目'
                Check ([SimpleZipRegressionWin32]::IsDesktopResponsive()) '确认框显示期间桌面保持可操作'
                Check (Click-UiaButton $win '继续解压') '点击“继续解压”'
            }
            Check (Wait-ProcExit $proc 15000) '确认后进程自动退出'
        }
        for ($i = 1; $i -le 7; $i++) { Check (Test-Path -LiteralPath (Join-Path $dir ("条目 $i.txt"))) "已解压 条目 $i.txt" }
        $delta = Get-LogDelta $off
        Check ($delta -match '一键解压确认: 用户选择=继续解压') '日志：用户选择继续解压'
        Check ($delta -match '7z 任务结束: success=True') '日志：解压任务成功'
        $mm = [regex]::Match($delta, '定位并选中: \[(.*?)\]')
        $mmPath = if ($mm.Success) { $mm.Groups[1].Value } else { '' }
        Check ($mmPath -ne '' -and (Split-Path $mmPath -Parent) -ieq $dir) '日志：多根条目解压后定位到首个根条目'
        if ($mmPath) { Check (Wait-ExplorerSelection $dir (Split-Path $mmPath -Leaf)) "资源管理器窗口打开并选中首个根条目 $((Split-Path $mmPath -Leaf))" }
    }

    # ---------- 7. 右键 解压到指定文件夹...（对话框，不弹确认）----------
    Invoke-Case '右键 解压到指定文件夹...（对话框确认后解压）' {
        $dir = Join-Path $DesktopRoot '指定文件夹 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $src = Join-Path $WorkRoot 'src_dialog'
        [void](New-Item -ItemType Directory -Path $src -Force)
        $names = @()
        for ($i = 1; $i -le 7; $i++) { $n = "对话框 条目 $i.txt"; $names += $n; Write-TestFile (Join-Path $src $n) "对话框数据 $i" }
        $arc = Join-Path $dir '对话框 压缩包.zip'
        New-TestArchive $arc '-tzip' $names $src
        $off = Snapshot-LogLen
        $before = Invoke-ShellExt 'extractdialog' @($arc)
        $proc = Wait-NewTestProcess $before 8000
        Check ($null -ne $proc) '打开解压设置对话框'
        if ($null -ne $proc) {
            $rd = Wait-UiaDialogReady $proc.Id '解压到指定文件夹' '确定' 8000
            Check $rd.Ready "显示“解压到指定文件夹”窗口$($rd.Diag)"
            if ($rd.Ready) {
                Check (Click-UiaButton $rd.Window '确定') '点击“确定”'
            }
            $titles = @{}
            $deadline = [Diagnostics.Stopwatch]::StartNew()
            while (-not $proc.HasExited -and $deadline.ElapsedMilliseconds -lt 15000) {
                foreach ($t in @(Get-UiaWindowNames $proc.Id)) { $titles[$t] = 1 }
                foreach ($t in @([SimpleZipRegressionWin32]::GetTopTitles([uint32]$proc.Id))) { $titles[$t] = 1 }
                Start-Sleep -Milliseconds 80
            }
            Check $proc.HasExited '解压完成后进程自动退出'
            $badTitles = @($titles.Keys | Where-Object { $_ -like '*确认解压*' -or $_ -like '*操作失败*' })
            Check ($badTitles.Count -eq 0) '对话框解压流程未出现确认框/错误弹窗'
        }
        $outDir = Join-Path $dir '对话框 压缩包'
        for ($i = 1; $i -le 7; $i++) { Check (Test-Path -LiteralPath (Join-Path $outDir ("对话框 条目 $i.txt"))) "已解压 对话框 压缩包\对话框 条目 $i.txt" }
        $delta = Get-LogDelta $off
        Check ($delta -match '解压设置对话框已确认') '日志：解压设置对话框已确认'
        Check ($delta -match '7z 任务结束: success=True') '日志：解压任务成功'
        Check ($delta -match ('定位并选中: \[' + [regex]::Escape($outDir) + '\]')) '日志：完成后定位选中目标文件夹'
        Check (Wait-ExplorerSelection $dir '对话框 压缩包') '资源管理器窗口打开并选中目标文件夹'
    }

    # ---------- 8. 右键 测试压缩包 ----------
    Invoke-Case '右键 测试压缩包' {
        $dir = Join-Path $DesktopRoot '测试压缩包 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $src = Join-Path $WorkRoot 'src_test'
        [void](New-Item -ItemType Directory -Path $src -Force)
        Write-TestFile (Join-Path $src '校验 文件.txt') 'test archive content'
        $arc = Join-Path $dir '测试包 中文 空格.zip'
        New-TestArchive $arc '-tzip' @('校验 文件.txt') $src
        $off = Snapshot-LogLen
        [void](Invoke-ShellExt 'test' @($arc))
        $res = Wait-FastComplete { $true } 12000
        Check $res.Ok '测试完成后进程自动退出'
        Check (@($res.Forbidden).Count -eq 0) '测试流程未出现确认/错误弹窗'
        $delta = Get-LogDelta $off
        Check ($delta -match 'ShellCli.RunTest 结束: exitCode=0') '日志：测试任务 exitCode=0'
        Check ($delta -match '7z 任务结束: success=True') '日志：测试任务成功'
    }

    # ---------- 9. 右键 CRC SHA -> SHA-256 ----------
    Invoke-Case '右键 CRC SHA -> SHA-256' {
        $dir = Join-Path $DesktopRoot 'CRC校验 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $file = Join-Path $dir '校验 文件.txt'
        Write-TestFile $file 'hash content 123'
        $off = Snapshot-LogLen
        $before = Invoke-ShellExt 'sha256' @($file)
        $proc = Wait-NewTestProcess $before 8000
        Check ($null -ne $proc) '哈希计算进程已启动'
        if ($null -ne $proc) {
            $dlg = Find-Win32Dialog $proc.Id '校验值' 10000
            Check ($dlg.ToInt64() -ne 0) '弹出“校验值”结果框'
            if ($dlg.ToInt64() -ne 0) {
                $text = [SimpleZipRegressionWin32]::GetDialogText($dlg)
                Check ($text -notmatch '操作失败' -and $text -notmatch '参数名') '哈希结果框无错误'
                Check ($text -match '[0-9A-Fa-f]{64}') '哈希结果包含 64 位 SHA-256 值'
                Check (Close-TestDialog $dlg @('确定', 'OK')) '关闭校验值结果框'
            }
            Check (Wait-ProcExit $proc 8000) '关闭结果框后进程自动退出'
        }
        $delta = Get-LogDelta $off
        Check ($delta -match 'ShellCli.RunHash: scrc=SHA256') '日志：哈希算法 SHA256'
        Check ($delta -match '7z RunCapture 结束: exitCode=0') '日志：哈希 7z 退出码 0'
    }

    # ---------- 10. 右键 添加到 "xxx.7z" ----------
    Invoke-Case '右键 添加到 xxx.7z（压缩进度与自动关闭）' {
        $dir = Join-Path $DesktopRoot '右键压缩 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $file = Join-Path $dir '普通 文档.txt'
        Write-TestFile $file 'compress me 内容'
        $off = Snapshot-LogLen
        [void](Invoke-ShellExt 'add7z' @($file))
        $arc = Join-Path $dir '普通 文档.7z'
        $res = Wait-FastComplete { Test-Path -LiteralPath $arc } 15000
        Check $res.Ok '压缩完成且进程自动退出'
        Check (@($res.Forbidden).Count -eq 0) '压缩流程未出现确认/错误弹窗'
        Check (Test-Path -LiteralPath $arc) '生成 普通 文档.7z'
        if (Test-Path -LiteralPath $arc) {
            $out = (& $SevenZipExe t -y -- $arc 2>&1 | Out-String)
            Check ($LASTEXITCODE -eq 0) '生成的 7z 压缩包校验通过'
        }
        $delta = Get-LogDelta $off
        Check ($delta -match '压缩任务 结束: success=True') '日志：压缩任务成功'
        Check ($delta -match ('定位并选中: \[' + [regex]::Escape($arc) + '\]')) '日志：完成后定位并选中生成的压缩包'
        Check (Wait-ExplorerSelection $dir '普通 文档.7z') '资源管理器窗口打开并选中生成的压缩包'
    }

    # ---------- 11. 右键 添加到压缩包...（压缩对话框）----------
    Invoke-Case '右键 添加到压缩包...（压缩对话框）' {
        $dir = Join-Path $DesktopRoot '压缩对话框 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $file = Join-Path $dir '对话框 文档.txt'
        Write-TestFile $file 'dialog compress 内容'
        $off = Snapshot-LogLen
        $before = Invoke-ShellExt 'adddialog' @($file)
        $proc = Wait-NewTestProcess $before 8000
        Check ($null -ne $proc) '打开压缩设置对话框'
        if ($null -ne $proc) {
            $rd = Wait-UiaDialogReady $proc.Id '添加到压缩文件' '确定' 8000
            Check $rd.Ready "显示“添加到压缩文件”窗口$($rd.Diag)"
            if ($rd.Ready) { Check (Click-UiaButton $rd.Window '确定') '点击“确定”' }
            $exited = $false
            $sw = [Diagnostics.Stopwatch]::StartNew()
            while ($sw.ElapsedMilliseconds -lt 15000) {
                try { if ($proc.HasExited) { $exited = $true; break } } catch { }
                Start-Sleep -Milliseconds 100
            }
            Check $exited '压缩完成后进程自动退出'
        }
        $newArc = @(Get-ChildItem -LiteralPath $dir -File | Where-Object { $_.Extension -in @('.7z', '.zip', '.tar', '.gz', '.xz', '.bz2') })
        Check ($newArc.Count -ge 1) '压缩对话框生成压缩包'
        $delta = Get-LogDelta $off
        Check ($delta -match '压缩设置对话框已确认') '日志：压缩设置对话框已确认'
        Check ($delta -match '压缩任务 结束: success=True') '日志：压缩任务成功'
        $mmA = [regex]::Match($delta, '定位并选中: \[(.*?)\]')
        if ($mmA.Success) {
            $selArc = $mmA.Groups[1].Value
            Check (Wait-ExplorerSelection (Split-Path $selArc -Parent) (Split-Path $selArc -Leaf)) '资源管理器窗口打开并选中压缩生成的压缩包'
        } else { Check $false '日志：压缩对话框完成后定位并选中生成压缩包' }
    }

    # ---------- 12. 右键解压：同名覆盖询问框（覆盖全部）----------
    Invoke-Case '右键解压 同名文件覆盖询问框-是（原 window 空参数回归）' {
        $dir = Join-Path $DesktopRoot '冲突覆盖 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $src = Join-Path $WorkRoot 'src_conflict'
        [void](New-Item -ItemType Directory -Path $src -Force)
        Write-TestFile (Join-Path $src '已有文件.txt') 'NEW-CONTENT'
        Write-TestFile (Join-Path $src '新文件.txt') 'BRAND-NEW'
        $arc = Join-Path $dir '冲突 包.7z'
        New-TestArchive $arc '-t7z' @('已有文件.txt', '新文件.txt') $src
        Write-TestFile (Join-Path $dir '已有文件.txt') 'OLD-CONTENT'
        $off = Snapshot-LogLen
        [void](Invoke-ShellExt 'extracthere' @($arc))
        $none = @()
        $proc = Wait-NewTestProcess $none 8000
        if ($null -eq $proc -and @(Get-TestProcesses).Count -gt 0) { $proc = @(Get-TestProcesses)[0] }
        Check ($null -ne $proc) '冲突询问阶段进程保持运行'
        if ($null -ne $proc) {
            $dlg = Find-Win32Dialog $proc.Id '解压 - 文件已存在' 8000
            Check ($dlg.ToInt64() -ne 0) '弹出“解压 - 文件已存在”询问框（无 owner 不再抛异常）'
            if ($dlg.ToInt64() -ne 0) {
                $text = [SimpleZipRegressionWin32]::GetDialogText($dlg)
                Check ($text -notmatch '参数名' -and $text -notmatch '值是 null' -and $text -notmatch '操作失败') '询问框不再出现“值不能为 null。参数名: window”'
                Check ($text -match '同名文件或文件夹') '询问框文案正常'
                Check (Close-TestDialog $dlg @('是', 'Yes')) '点击“是（覆盖全部）”'
            }
            Check (Wait-ProcExit $proc 15000) '选择后进程自动退出'
        }
        if (Test-Path -LiteralPath (Join-Path $dir '已有文件.txt')) { Check (([IO.File]::ReadAllText((Join-Path $dir '已有文件.txt'))) -eq 'NEW-CONTENT') '已有文件被覆盖为压缩包内容' } else { Check $false '已有文件存在' }
        Check (Test-Path -LiteralPath (Join-Path $dir '新文件.txt')) '新文件已解压'
        $delta = Get-LogDelta $off
        Check ($delta -match '目标文件夹存在同名冲突: count=1') '日志：检测到同名冲突'
        Check ($delta -match '用户冲突选择: Yes') '日志：用户选择覆盖'
        Check ($delta -match '7z 任务结束: success=True') '日志：解压任务成功'
    }

    # ---------- 13. 右键解压：同名冲突取消 ----------
    Invoke-Case '右键解压 同名文件覆盖询问框-取消' {
        $dir = Join-Path $DesktopRoot '冲突取消 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $src = Join-Path $WorkRoot 'src_conflict2'
        [void](New-Item -ItemType Directory -Path $src -Force)
        Write-TestFile (Join-Path $src '已有文件.txt') 'NEW-CONTENT'
        Write-TestFile (Join-Path $src '新文件.txt') 'BRAND-NEW'
        $arc = Join-Path $dir '冲突 取消包.7z'
        New-TestArchive $arc '-t7z' @('已有文件.txt', '新文件.txt') $src
        Write-TestFile (Join-Path $dir '已有文件.txt') 'OLD-CONTENT'
        $off = Snapshot-LogLen
        [void](Invoke-ShellExt 'extracthere' @($arc))
        $proc = $null
        $sw = [Diagnostics.Stopwatch]::StartNew()
        while ($sw.ElapsedMilliseconds -lt 8000 -and $null -eq $proc) { $ps = @(Get-TestProcesses); if ($ps.Count -gt 0) { $proc = $ps[0] } else { Start-Sleep -Milliseconds 100 } }
        Check ($null -ne $proc) '冲突询问阶段进程保持运行'
        if ($null -ne $proc) {
            $dlg = Find-Win32Dialog $proc.Id '解压 - 文件已存在' 8000
            Check ($dlg.ToInt64() -ne 0) '弹出同名冲突询问框'
            if ($dlg.ToInt64() -ne 0) { Check (Close-TestDialog $dlg @('取消', 'Cancel')) '点击“取消”' }
            Check (Wait-ProcExit $proc 8000) '取消后进程自动退出'
        }
        Check (([IO.File]::ReadAllText((Join-Path $dir '已有文件.txt'))) -eq 'OLD-CONTENT') '取消后已有文件保持原内容'
        Check (-not (Test-Path -LiteralPath (Join-Path $dir '新文件.txt'))) '取消后未解压新文件'
        $delta = Get-LogDelta $off
        Check ($delta -match '用户冲突选择: Cancel') '日志：用户选择取消冲突'
    }

    # ---------- 14. 错误路径（目标文件夹无法创建，未处理 owner 弹窗回归）----------
    Invoke-Case '命令行错误路径：目标文件夹无法创建（不再报 window 空参数）' {
        $dir = Join-Path $WorkRoot 'error_case'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $src = Join-Path $WorkRoot 'src_error'
        [void](New-Item -ItemType Directory -Path $src -Force)
        Write-TestFile (Join-Path $src 'a.txt') 'error test'
        $arc = Join-Path $dir '错误测试.zip'
        New-TestArchive $arc '-tzip' @('a.txt') $src
        $off = Snapshot-LogLen
        $badOut = 'Q:\SimpleZipNoSuchDrive777\out\'
        $argLine = 'x -o"' + $badOut + '" -- "' + $arc + '"'
        $p = Start-Process -FilePath $AppExe -ArgumentList $argLine -PassThru
        $dlg = Find-Win32Dialog $p.Id '解压' 8000
        Check ($dlg.ToInt64() -ne 0) '弹出“无法创建目标文件夹”提示框'
        if ($dlg.ToInt64() -ne 0) {
            $text = [SimpleZipRegressionWin32]::GetDialogText($dlg)
            Check ($text -notmatch '参数名' -and $text -notmatch '值是 null') '提示框不再出现“值不能为 null。参数名: window”'
            Check ($text -match '无法创建目标文件夹') '提示框文案为无法创建目标文件夹'
            Check (Close-TestDialog $dlg @('确定', 'OK')) '点击“确定”'
        }
        Check (Wait-ProcExit $p 8000) '关闭提示框后进程自动退出'
        $delta = Get-LogDelta $off
        Check ($delta -match '\[ERROR\].*创建目标文件夹失败') '日志：ERROR 记录创建目标文件夹失败'
        Check ($delta -match 'System\.IO\.DirectoryNotFoundException' -and $delta -match '在 SimpleZip\.Services\.JobRunner\.RunExtract') '日志：包含完整异常堆栈'
        Check ($delta -notmatch '参数名: window') '日志：无 window 空参数二次异常'
    }

    # ---------- 15. 命令行 --self-test ----------
    Invoke-Case '应用自检 --self-test（窗口/对话框构造）' {
        $off = Snapshot-LogLen
        $p = Start-Process -FilePath $AppExe -ArgumentList '--self-test' -PassThru
        Check (Wait-ProcExit $p 15000) '自检进程完成'
        if ($p.HasExited) { Check ($p.ExitCode -eq 0) "自检退出码=0 (实际 $($p.ExitCode))" }
        $delta = Get-LogDelta $off
        Check ($delta -match '自检完成') '日志：自检完成'
    }

    # ---------- 16. 密码日志脱敏 ----------
    Invoke-Case '日志密码脱敏（-p 不落盘明文）' {
        $dir = Join-Path $WorkRoot 'pwd_case'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $file = Join-Path $dir 'secret.txt'
        Write-TestFile $file 'top secret'
        $arc = Join-Path $dir 'secret.7z'
        $off = Snapshot-LogLen
        $oldHeadless = $env:SIMPLEZIP_HEADLESS
        $env:SIMPLEZIP_HEADLESS = '1'
        try {
            $argLine = 'a -t7z -pSecret123 -- "' + $arc + '" "' + $file + '"'
            $p = Start-Process -FilePath $AppExe -ArgumentList $argLine -PassThru
            Check (Wait-ProcExit $p 15000) '带密码压缩进程完成'
            if ($p.HasExited) { Check ($p.ExitCode -eq 0) "带密码压缩退出码=0 (实际 $($p.ExitCode))" }
        } finally {
            if ($null -eq $oldHeadless) { Remove-Item Env:SIMPLEZIP_HEADLESS -ErrorAction SilentlyContinue } else { $env:SIMPLEZIP_HEADLESS = $oldHeadless }
        }
        Check (Test-Path -LiteralPath $arc) '生成加密压缩包'
        $delta = Get-LogDelta $off
        Check ($delta -notmatch 'Secret123') '日志不包含明文密码'
        Check ($delta -match '-p\*\*\*') '日志中密码开关已脱敏为 -p***'
        Check ($delta -match 'password=已设置') '日志记录密码已设置'
    }

    # ---------- 17. 进度条真实递增（压缩 + 较大文件解压）----------
    if (-not $SkipProgress) {
        Invoke-Case '真实进度条：压缩与较大文件解压（UI 进度条递增）' {
            $dir = Join-Path $WorkRoot 'progress'
            [void](New-Item -ItemType Directory -Path $dir -Force)
            $big = Join-Path $dir 'bigdata.bin'
            $fs = [IO.File]::Create($big)
            try { $fs.SetLength(480MB) } finally { $fs.Close() }
            $arc = Join-Path $dir 'bigdata.7z'

            function Run-ProgressProbe([string]$ArgLine, [string]$WaitPath, [int]$TimeoutSec = 40) {
                $proc = Start-Process -FilePath $AppExe -ArgumentList $ArgLine -PassThru
                $seenVals = New-Object System.Collections.ArrayList
                $seenTexts = New-Object System.Collections.ArrayList
                $seenTextSet = @{}
                $seenValSet = @{}
                $barEl = $null
                $pctEl = $null
                $sw = [Diagnostics.Stopwatch]::StartNew()
                while (-not $proc.HasExited -and $sw.Elapsed.TotalSeconds -lt $TimeoutSec) {
                    if ($null -eq $barEl -or $null -eq $pctEl) {
                        try {
                            $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
                            foreach ($w in [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
                                try {
                                    $wname = $w.Current.Name
                                    if ($wname -notlike '*简单压缩*' -and $wname -notlike '*正在*' -and $wname -notlike '*已完成*') { continue }
                                    if ($null -eq $barEl -or $null -eq $pctEl) {
                                        $all = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
                                        foreach ($el in $all) {
                                            try {
                                                $aid = $el.Current.AutomationId
                                                if ($null -eq $barEl -and $aid -eq 'MainProgressBar') { $barEl = $el }
                                                elseif ($null -eq $pctEl -and $aid -eq 'PercentText') { $pctEl = $el }
                                            } catch { }
                                        }
                                    }
                                } catch { }
                            }
                        } catch { }
                    }
                    if ($null -ne $barEl) {
                        try {
                            $rv = $barEl.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
                            $v = [int][Math]::Round($rv.Current.Value)
                            if (-not $seenValSet.ContainsKey("v$v")) { $seenValSet["v$v"] = 1; [void]$seenVals.Add($v) }
                        } catch { $barEl = $null }
                    }
                    if ($null -ne $pctEl) {
                        try {
                            $t = $pctEl.Current.Name
                            if ($t -match '^(100|[1-9]?[0-9])%$') {
                                $tv = [int]$t.TrimEnd('%')
                                if (-not $seenTextSet.ContainsKey("t$tv")) { $seenTextSet["t$tv"] = 1; [void]$seenTexts.Add($tv) }
                            }
                        } catch { $pctEl = $null }
                    }
                    Start-Sleep -Milliseconds 10
                }
                $exited = $false
                try { $exited = $proc.HasExited } catch { }
                if (-not $exited) { try { $proc.Kill() } catch { } }
                return @{ Exited = $exited; ExitCode = $(if ($exited) { $proc.ExitCode } else { -1 }); Values = @($seenVals); Texts = @($seenTexts); Exists = (Test-Path -LiteralPath $WaitPath) }
            }
            function Get-UiaWindowsForPid([int]$ProcessId) {
                $list = @()
                try {
                    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId)
                    foreach ($w in [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) { $list += $w }
                } catch { }
                return $list
            }

            $off = Snapshot-LogLen
            $argA = 'a -t7z -mx=9 -- "' + $arc + '" "' + $big + '"'
            $ra = Run-ProgressProbe $argA $arc 50
            Check $ra.Exited '压缩进度窗口自动关闭并退出'
            Check ($ra.ExitCode -eq 0) "压缩退出码 0 (实际 $($ra.ExitCode))"
            Check ($ra.Exists) '压缩生成 bigdata.7z'
            $midA = @($ra.Values | Where-Object { $_ -gt 0 -and $_ -lt 100 })
            Check ($midA.Count -ge 2) ("压缩进度条出现多个真实中间百分比: " + ($ra.Values -join ','))
            Check (@($ra.Values) -contains 100) ("压缩进度条到达 100: " + ($ra.Values -join ','))
            Check (@($ra.Texts) -contains 100) ("压缩百分比文字到达 100: " + ($ra.Texts -join ','))
            Close-TestExplorerWindows
            Start-Sleep -Milliseconds 150

            $storeArc = Join-Path $dir 'store.7z'
            $storeOut = Join-Path $dir 'out_store'
            & $SevenZipExe a -t7z -mx=0 -bsp0 -y -- $storeArc $big | Out-Null
            $offX = Snapshot-LogLen
            $argX = 'x -o"' + $storeOut + '" -- "' + $storeArc + '"'
            $rx = Run-ProgressProbe $argX (Join-Path $storeOut 'bigdata.bin') 40
            Check $rx.Exited '解压进度窗口自动关闭并退出'
            Check ($rx.ExitCode -eq 0) "解压退出码 0 (实际 $($rx.ExitCode))"
            Check ($rx.Exists) '解压输出 bigdata.bin'
            $midX = @($rx.Values | Where-Object { $_ -gt 0 -and $_ -lt 100 })
            Check ($midX.Count -ge 1) ("解压进度条出现真实中间百分比: " + ($rx.Values -join ','))
            Check (@($rx.Values) -contains 100) ("解压进度条到达 100: " + ($rx.Values -join ','))
            $deltaX = Get-LogDelta $offX
            $rawX = @()
            foreach ($m in [regex]::Matches($deltaX, '7z 进度: step=1/1 raw=(\d+)%(?: mapped=(\d+)%)?')) {
                $rv = [int]$m.Groups[1].Value
                if ($rawX -notcontains $rv) { $rawX += $rv }
            }
            $rawMidX = @($rawX | Where-Object { $_ -gt 0 -and $_ -lt 100 })
            Check ($rawMidX.Count -ge 1) ("解压 7z 输出真实中间百分比: " + ($rawX -join ','))
            $delta = Get-LogDelta $off
            $progressLogs = [regex]::Matches($delta, '7z 进度: step=1/1 raw=\d+% mapped=\d+%')
            Check ($progressLogs.Count -ge 3) ("日志记录多次真实进度更新 (次数=$($progressLogs.Count))")
            # 删除大文件，避免占用临时空间
            try { Remove-Item -LiteralPath $big -Force -ErrorAction SilentlyContinue } catch { }
            try { Remove-Item -LiteralPath $storeArc -Force -ErrorAction SilentlyContinue } catch { }
            try { Remove-Item -LiteralPath $storeOut -Recurse -Force -ErrorAction SilentlyContinue } catch { }
        }
    }

    # ---------- 17b. 主窗口内解压：刷新并选中目标 ----------
    Invoke-Case '主窗口内解压完成后刷新并选中目标文件夹/根条目' {
        $dir = Join-Path $DesktopRoot '主窗口 解压 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        $src = Join-Path $WorkRoot 'src_main_extract'
        $rootFolder = Join-Path $src '主窗口 文件夹'
        [void](New-Item -ItemType Directory -Path $rootFolder -Force)
        Write-TestFile (Join-Path $rootFolder '文件 1.txt') 'main 1'
        Write-TestFile (Join-Path $rootFolder '文件 2.txt') 'main 2'
        Write-TestFile (Join-Path $rootFolder '文件 3.txt') 'main 3'
        $arc = Join-Path $dir '主窗口 单根包.7z'
        New-TestArchive $arc '-t7z' @('主窗口 文件夹') $src
        $outDir = Join-Path $dir '主窗口 单根包'
        $off = Snapshot-LogLen
        $proc = Start-Process -FilePath $AppExe -ArgumentList ('"' + $arc + '"') -PassThru
        $main = Find-UiaWindow $proc.Id '简单压缩' 10000
        Check ($null -ne $main) '主窗口已打开压缩包'
        if ($null -ne $main) {
            $mr = Wait-UiaMainWindowButton $proc.Id '简单压缩' 'ExtractButton' 8000
            $main = $mr.Window
            $extractBtn = $mr.Button
            Check ($null -ne $extractBtn) '工具栏“解压到”按钮可用'
            if ($null -ne $extractBtn) {
                Check (Invoke-UiaElement $extractBtn) '点击“解压到”'
                $dlg = Find-OwnedUiaWindow $main '解压到指定文件夹' 8000
                Check ($null -ne $dlg) '主窗口弹出所属的“解压到指定文件夹”对话框'
                if ($null -ne $dlg) {
                    $okBtn = Wait-UiaByIdEnabled $dlg 'OkButton' 8000
                    Check ($null -ne $okBtn) '解压对话框“确定”按钮可用'
                    if ($null -ne $okBtn) { Check (Invoke-UiaElement $okBtn) '点击“确定”开始解压' }
                }
            }
            $done = $false
            $sw = [Diagnostics.Stopwatch]::StartNew()
            while ($sw.ElapsedMilliseconds -lt 15000) {
                $deltaNow = Get-LogDelta $off
                if ($deltaNow -match '主窗口解压完成定位' -and (Test-Path -LiteralPath (Join-Path $outDir '主窗口 文件夹\文件 3.txt'))) { $done = $true; break }
                Start-Sleep -Milliseconds 150
            }
            Check $done '主窗口内解压完成'
            Check (-not $proc.HasExited) '解压完成后主窗口保持打开'
            for ($i = 1; $i -le 3; $i++) { Check (Test-Path -LiteralPath (Join-Path $outDir ("主窗口 文件夹\文件 $i.txt"))) "主窗口解压出 文件 $i.txt" }
            $delta = Get-LogDelta $off
            $mMain = [regex]::Match($delta, '主窗口解压完成定位: folder=\[(.*?)\] selection=\[(.*?)\]')
            Check $mMain.Success '日志：主窗口解压完成后定位目标'
            if ($mMain.Success) {
                Check ($mMain.Groups[1].Value.TrimEnd('\') -ieq $outDir.TrimEnd('\')) '日志：定位到解压目标目录'
                Check ($mMain.Groups[2].Value -ieq (Join-Path $outDir '主窗口 文件夹')) '日志：选中解压出的根文件夹'
            }
            $selRows = @(Get-UiaSelectedRowNames $main)
            Write-Host "  主窗口选中项: $($selRows -join ' | ')"
            Check ($selRows -contains '主窗口 文件夹') '主窗口文件列表已选中“主窗口 文件夹”'
            $addr = Get-UiaValueById $main 'AddressBox'
            Check ($addr -and ($addr -ieq $outDir -or $addr -ieq ($outDir + '\'))) "主窗口地址栏已切换到目标目录 (实际: $addr)"
            [void](Close-UiaWindow $main)
            Check (Wait-ProcExit $proc 8000) '关闭主窗口后进程退出'
        } else { Stop-TestProcesses }
    }

    # ---------- 17c. 主窗口内压缩：刷新并选中压缩包 ----------
    Invoke-Case '主窗口内压缩完成后刷新并选中生成的压缩包' {
        $dir = Join-Path $DesktopRoot '主窗口 压缩 场景'
        [void](New-Item -ItemType Directory -Path $dir -Force)
        Write-TestFile (Join-Path $dir '甲.txt') 'main compress 1'
        Write-TestFile (Join-Path $dir '乙 文件.txt') 'main compress 2'
        Write-TestFile (Join-Path $dir '丙.txt') 'main compress 3'
        $off = Snapshot-LogLen
        $proc = Start-Process -FilePath $AppExe -ArgumentList ('"' + $dir + '"') -PassThru
        $main = Find-UiaWindow $proc.Id '简单压缩' 10000
        Check ($null -ne $main) '主窗口已打开测试文件夹'
        if ($null -ne $main) {
            $mr = Wait-UiaMainWindowButton $proc.Id '简单压缩' 'AddButton' 8000
            $main = $mr.Window
            $addBtn = $mr.Button
            Check ($null -ne $addBtn) '工具栏“添加”按钮可用'
            if ($null -ne $addBtn) {
                Check (Invoke-UiaElement $addBtn) '点击“添加”'
                $dlg = Find-OwnedUiaWindow $main '添加到压缩文件' 8000
                Check ($null -ne $dlg) '主窗口弹出所属的“添加到压缩文件”对话框'
                if ($null -ne $dlg) {
                    $okBtn = Wait-UiaByIdEnabled $dlg 'OkButton' 8000
                    Check ($null -ne $okBtn) '压缩对话框“确定”按钮可用'
                    if ($null -ne $okBtn) { Check (Invoke-UiaElement $okBtn) '点击“确定”开始压缩' }
                }
            }
            $done = $false
            $sw2 = [Diagnostics.Stopwatch]::StartNew()
            while ($sw2.ElapsedMilliseconds -lt 20000) {
                $deltaNow = Get-LogDelta $off
                if ($deltaNow -match '主窗口压缩完成选中') { $done = $true; break }
                Start-Sleep -Milliseconds 150
            }
            Check $done '主窗口内压缩完成'
            $delta = Get-LogDelta $off
            $mC = [regex]::Match($delta, '主窗口压缩完成选中: archive=\[(.*?)\]')
            Check $mC.Success '日志：主窗口压缩完成后选中压缩包'
            if ($mC.Success) {
                $selArc = $mC.Groups[1].Value
                Check (Test-Path -LiteralPath $selArc) "生成的压缩包存在: $selArc"
                Check ((Split-Path $selArc -Parent) -ieq $dir) '压缩包生成在当前目录'
                $selRows = @(Get-UiaSelectedRowNames $main)
                Write-Host "  主窗口选中项: $($selRows -join ' | ')"
                Check ($selRows -contains (Split-Path $selArc -Leaf)) '主窗口文件列表已选中新生成的压缩包'
            }
            Check (-not $proc.HasExited) '压缩完成后主窗口保持打开'
            [void](Close-UiaWindow $main)
            Check (Wait-ProcExit $proc 8000) '关闭主窗口后进程退出'
        } else { Stop-TestProcesses }
    }

    # ---------- 18. 日志完整性与文件检查 ----------
    Invoke-Case '日志文件完整性与关键记录检查' {
        Check (Test-Path -LiteralPath $LogPath) "日志文件存在: $LogPath"
        if (Test-Path -LiteralPath $LogPath) {
            $len = (Get-Item -LiteralPath $LogPath).Length
            Check ($len -gt 0 -and $len -le (2MB * 3 + 4096)) "日志体积受控: $len 字节（单文件上限 2MB，当前+2 份备份）"
            $text = Get-LogFrom 0
            Check ($text -match '==================== SimpleZip 启动') '日志包含启动记录'
            Check ($text -match '原始命令行\(脱敏\)=') '日志包含完整命令行'
            Check ($text -match '共享内存读取.*event=\[.*eventSet=True') '日志包含共享内存解析与事件信号'
            Check ($text -match '一键解压确认: 弹出确认框' -and $text -match '用户选择=') '日志包含确认框触发原因与用户选择'
            Check ($text -match '7z 步骤 .*开始:.* -bsp1') '日志包含 7z 参数与 -bsp1'
            Check ($text -match '7z 步骤 .*结束: exitCode=') '日志包含 7z 退出码与耗时'
            Check ($text -match '7z 任务结束: success=') '日志包含 7z 任务汇总'
            Check ($text -match 'System\.IO\.DirectoryNotFoundException' -and $text -match '在 SimpleZip\.Services\.JobRunner\.RunExtract') '日志包含捕获异常的完整堆栈'
            $runDelta = Get-LogFrom $script:LogStart
            Check ($runDelta -notmatch 'Secret123') '本轮回归日志中无测试密码明文'
            Check ($runDelta -notmatch '参数名: window') '本轮回归日志中无 window 空参数错误'
            $runDelta = $null
            $backups = @(Get-ChildItem -LiteralPath (Split-Path $LogPath -Parent) -Filter 'simplezip.log.*' -ErrorAction SilentlyContinue)
            Check ($backups.Count -le 2) "日志备份数量不超过 2 份（实际 $($backups.Count)）"
        }
    }
}
finally {
    Stop-TestProcesses
    Close-TestExplorerWindows
    Start-Sleep -Milliseconds 300
    Pop-Location
    if (-not $KeepTemp) {
        try { if (Test-Path -LiteralPath $DesktopRoot) { Remove-Item -LiteralPath $DesktopRoot -Recurse -Force -ErrorAction SilentlyContinue } } catch { }
        try { if (Test-Path -LiteralPath $WorkRoot) { Remove-Item -LiteralPath $WorkRoot -Recurse -Force -ErrorAction SilentlyContinue } } catch { }
    } else {
        Write-Host "保留临时目录: DesktopRoot=$DesktopRoot WorkRoot=$WorkRoot"
    }
}

Write-Host "`n========== 回归结果 =========="
Write-Host "通过检查: $script:Passes"
Write-Host "失败检查: $script:Failures"
Write-Host "日志文件: $LogPath"
if ($script:Failures -gt 0) { exit 1 }
exit 0