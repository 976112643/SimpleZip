; 简单压缩（SimpleZip）WPF 版安装脚本（极简安装流程）
; 编译：ISCC.exe /Qp install\SimpleZip.iss
; 双击 -> UAC -> 进度 -> 完成：无许可页/目录页/开始菜单组页/选项页/欢迎页/就绪页/完成页
; 关联与原生右键扩展自动写入 HKLM 并清理 HKCU 旧覆盖，注册成功后重启资源管理器

#include "version.iss"
#include "runtime-hashes.iss"
#define MyAppName "简单压缩"
#define MyAppPublisher "SimpleZip"
#define MyAppExeName "SimpleZip.exe"
#define MyAppId "{{A9F3C2D1-5B7E-4E8A-9C62-1D4F8B7A3E21}"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\SimpleZip
DefaultGroupName={#MyAppName}
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
AllowNoIcons=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0
OutputDir=..\release
OutputBaseFilename=SimpleZip-Setup-{#MyAppVersion}
SetupIconFile=..\assets\icons\style1.ico
UninstallDisplayIcon={app}\SimpleZip.exe
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no
SetupLogging=yes
; VersionInfoVersion / VersionInfoProductVersion 必须是四段数字；
; 用户可见的 AppVersion / TextVersion / ProductTextVersion 使用 10 位 YYYYMMDDNN
VersionInfoVersion={#MyAppFileVersion}
VersionInfoTextVersion={#MyAppVersion}
VersionInfoDescription=简单压缩 {#MyAppVersion} 安装程序
VersionInfoProductName=简单压缩
VersionInfoProductVersion={#MyAppFileVersion}
VersionInfoProductTextVersion={#MyAppVersion}
; 不使用 Restart Manager 占用提示页：复制前仅静默重启 Explorer 释放 7-zip.dll；
; SimpleZip.exe / SimpleZipModernMenu.dll 不强制结束用户进程，使用 restartreplace 兜底占用情况。
CloseApplications=no
RestartApplications=no
DirExistsWarning=no
AppendDefaultDirName=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

; 7-zip.dll 与 SimpleZipModernMenu.dll 仅在内容哈希变化时才替换，并在替换前停止 Explorer，注册完成后立即恢复
[Files]
Source: "..\release\SimpleZip\*"; DestDir: "{app}"; Excludes: "7-zip.dll,SimpleZip.exe,SimpleZipModernMenu.dll,LICENSE"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\release\SimpleZip\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\release\SimpleZip\7-zip.dll"; DestDir: "{app}"; Check: ShouldCopyClassicDll; Flags: ignoreversion restartreplace
Source: "..\release\SimpleZip\SimpleZip.exe"; DestDir: "{app}"; Flags: ignoreversion restartreplace
Source: "..\release\SimpleZip\SimpleZipModernMenu.dll"; DestDir: "{app}"; Check: ShouldCopyModernDll; Flags: ignoreversion restartreplace

[Icons]
Name: "{group}\简单压缩"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\修复压缩包关联与右键菜单"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--register-assoc"; IconFilename: "{app}\icons\style1.ico"; Comment: "重新注册文件关联与资源管理器右键菜单（会请求管理员权限）"
Name: "{group}\卸载 简单压缩"; Filename: "{uninstallexe}"

[Registry]
; 默认偏好（已存在时不覆盖，保留用户设置）
Root: HKCU; Subkey: "Software\SimpleZip"; ValueType: string; ValueName: "Theme"; ValueData: "light"; Flags: createvalueifdoesntexist

[Code]
const
  ShellClsid = '{23170F69-40C1-278A-1000-000100020000}';
  ExtCount = 24;

var
  ExplorerStoppedForUpdate: Boolean;
  ExplorerRestartHandled: Boolean;
  ClassicDllNeedsUpdate: Boolean;
  ModernDllNeedsUpdate: Boolean;
  InstallTotalStart: Cardinal;

function GetTickCount: Cardinal; external 'GetTickCount@kernel32.dll stdcall';

procedure LogElapsed(const StepName: string; StartTick: Cardinal);
begin
  Log('Timing: ' + StepName + ' 耗时=' + IntToStr(GetTickCount - StartTick) + 'ms');
end;

function FileHashDiffers(const TargetPath, ExpectedHash: string): Boolean;
var
  ActualHash: string;
begin
  if not FileExists(TargetPath) then
  begin
    Result := True;
    Exit;
  end;
  try
    ActualHash := GetSHA256OfFile(TargetPath);
    Result := CompareText(ActualHash, ExpectedHash) <> 0;
  except
    Result := True;
  end;
end;

function ShouldCopyClassicDll: Boolean;
begin
  Result := ClassicDllNeedsUpdate;
end;

function ShouldCopyModernDll: Boolean;
begin
  Result := ModernDllNeedsUpdate;
end;

function IsWindows11: Boolean;
var
  Version: TWindowsVersion;
begin
  GetWindowsVersionEx(Version);
  Result := (Version.Major > 10) or ((Version.Major = 10) and (Version.Build >= 22000));
end;

function ExtAt(I: Integer): string;
begin
  case I of
    0: Result := '7z';   1: Result := 'zip';  2: Result := 'rar';  3: Result := 'tar';
    4: Result := 'gz';   5: Result := 'tgz';  6: Result := 'bz2';  7: Result := 'tbz';
    8: Result := 'tbz2'; 9: Result := 'xz';  10: Result := 'txz'; 11: Result := 'cab';
   12: Result := 'iso'; 13: Result := 'wim'; 14: Result := 'lzh'; 15: Result := 'arj';
   16: Result := 'cpio';17: Result := 'deb'; 18: Result := 'rpm'; 19: Result := 'vhd';
   20: Result := 'vhdx';21: Result := 'dmg'; 22: Result := 'msi'; 23: Result := '001';
  else Result := '';
  end;
end;

function VerbAt(I: Integer): string;
begin
  case I of
    0: Result := '*';
    1: Result := 'Directory';
    2: Result := 'Folder';
    3: Result := 'Drive';
  else Result := '';
  end;
end;

procedure CleanupAssocFallback;
var
  I: Integer;
  S: string;
  Key: string;
  AppDirLower: string;
  OwnClsid: Boolean;
begin
  AppDirLower := LowerCase(ExpandConstant('{app}'));
  for I := 0 to ExtCount - 1 do
  begin
    Key := 'Software\Classes\7-Zip.' + ExtAt(I);
    if RegQueryStringValue(HKLM64, Key + '\shell\open\command', '', S) and (Pos(AppDirLower, LowerCase(S)) > 0) then
    begin
      if RegQueryStringValue(HKLM64, 'Software\Classes\.' + ExtAt(I), '', S) and (CompareText(S, '7-Zip.' + ExtAt(I)) = 0) then
        RegDeleteValue(HKLM64, 'Software\Classes\.' + ExtAt(I), '');
      RegDeleteKeyIncludingSubkeys(HKLM64, Key);
    end;
  end;
  OwnClsid := RegQueryStringValue(HKLM64, 'Software\Classes\CLSID\' + ShellClsid + '\InprocServer32', '', S) and (Pos(AppDirLower, LowerCase(S)) > 0);
  if OwnClsid then
  begin
    RegDeleteKeyIncludingSubkeys(HKLM64, 'Software\Classes\CLSID\' + ShellClsid);
    for I := 0 to 3 do
      RegDeleteKeyIncludingSubkeys(HKLM64, 'Software\Classes\' + VerbAt(I) + '\shellex\ContextMenuHandlers\7-Zip');
    RegDeleteValue(HKLM64, 'Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved', ShellClsid);
  end;
  { 同时清理当前用户 64 位视图下的旧覆盖注册 }
  RegDeleteKeyIncludingSubkeys(HKCU64, 'Software\Classes\CLSID\' + ShellClsid);
  for I := 0 to 3 do
    RegDeleteKeyIncludingSubkeys(HKCU64, 'Software\Classes\' + VerbAt(I) + '\shellex\ContextMenuHandlers\7-Zip');
  RegDeleteValue(HKCU64, 'Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved', ShellClsid);
  for I := 0 to ExtCount - 1 do
  begin
    Key := 'Software\Classes\7-Zip.' + ExtAt(I);
    if RegQueryStringValue(HKCU64, Key + '\shell\open\command', '', S) and (Pos('simplezip.exe', LowerCase(S)) > 0) then
    begin
      if RegQueryStringValue(HKCU64, 'Software\Classes\.' + ExtAt(I), '', S) and (CompareText(S, '7-Zip.' + ExtAt(I)) = 0) then
        RegDeleteValue(HKCU64, 'Software\Classes\.' + ExtAt(I), '');
      RegDeleteKeyIncludingSubkeys(HKCU64, Key);
    end;
  end;
end;

function VerifyShellRegistration: Boolean;
var
  S: string;
  I: Integer;
  ExpectedDll: string;
begin
  Result := False;
  ExpectedDll := ExpandConstant('{app}\7-zip.dll');
  if not FileExists(ExpectedDll) then Exit;
  if not RegQueryStringValue(HKLM64, 'Software\Classes\CLSID\' + ShellClsid + '\InprocServer32', '', S) then Exit;
  if CompareText(Trim(S), ExpectedDll) <> 0 then Exit;
  if not RegQueryStringValue(HKLM64, 'Software\Classes\CLSID\' + ShellClsid + '\InprocServer32', 'ThreadingModel', S) then Exit;
  if CompareText(S, 'Apartment') <> 0 then Exit;
  for I := 0 to 3 do
  begin
    if not RegQueryStringValue(HKLM64, 'Software\Classes\' + VerbAt(I) + '\shellex\ContextMenuHandlers\7-Zip', '', S) then Exit;
    if CompareText(Trim(S), ShellClsid) <> 0 then Exit;
  end;
  if not RegQueryStringValue(HKLM64, 'Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved', ShellClsid, S) then Exit;
  { HKCU 旧覆盖必须已清除 }
  if RegQueryStringValue(HKCU64, 'Software\Classes\CLSID\' + ShellClsid + '\InprocServer32', '', S) then
    if CompareText(Trim(S), ExpectedDll) <> 0 then Exit;
  Result := True;
end;

procedure StartExplorerIfNeeded;
var
  ResultCode: Integer;
  I: Integer;
begin
  if FindWindowByClassName('Progman') <> 0 then Exit;
  if not ExecAsOriginalUser(ExpandConstant('{win}\explorer.exe'), '', ExpandConstant('{win}'), SW_SHOWNORMAL, ewNoWait, ResultCode) then
    Exec(ExpandConstant('{win}\explorer.exe'), '', ExpandConstant('{win}'), SW_SHOWNORMAL, ewNoWait, ResultCode);
  for I := 1 to 8 do
  begin
    if FindWindowByClassName('Progman') <> 0 then Break;
    Sleep(50);
  end;
end;

{ 仅在经典 7-zip.dll 或现代菜单 DLL 内容变化时静默结束资源管理器；
  不强制结束正在运行的 SimpleZip 进程，由 restartreplace / 下次重启兜底，避免中断用户任务 }
procedure StopExplorerForUpdate;
var
  ResultCode: Integer;
  T0: Cardinal;
begin
  T0 := GetTickCount;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM explorer.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if ResultCode = 0 then ExplorerStoppedForUpdate := True;
  Sleep(120);
  { 若系统已自动拉起资源管理器，再结束一次，确保复制期间 DLL 不再被加载 }
  if FindWindowByClassName('Progman') <> 0 then
  begin
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM explorer.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    if ResultCode = 0 then ExplorerStoppedForUpdate := True;
    Sleep(120);
  end;
  LogElapsed('停止 Explorer', T0);
end;

procedure RestoreExplorerIfStopped;
var
  T0: Cardinal;
begin
  if (not ExplorerStoppedForUpdate) or ExplorerRestartHandled then Exit;
  T0 := GetTickCount;
  if FindWindowByClassName('Progman') <> 0 then
    Log('Timing: Explorer 已由系统自动重启')
  else
    StartExplorerIfNeeded;
  ExplorerRestartHandled := True;
  LogElapsed('恢复 Explorer', T0);
end;

procedure DeinitializeSetup;
begin
  if ExplorerStoppedForUpdate and (not ExplorerRestartHandled) then
    RestoreExplorerIfStopped;
end;

{ 单次 PowerShell 调用处理现代菜单：Win11 执行证书信任 + 稀疏包注册；Win10 跳过注册并清理旧包/证书 }
procedure RunModernMenuInstall(Async: Boolean);
var
  PsPath, ScriptPath, Params: string;
  ResultCode: Integer;
  Ok: Boolean;
begin
  PsPath := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
  ScriptPath := ExpandConstant('{app}\modern-menu.ps1');
  if not FileExists(ScriptPath) then
  begin
    Log('SparseMenu: 未找到 modern-menu.ps1，跳过 Install');
    Exit;
  end;
  Params := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ScriptPath +
    '" -Action Install -Package "' + ExpandConstant('{app}\SimpleZipSparse.msix') +
    '" -ExternalLocation "' + ExpandConstant('{app}') +
    '" -Cert "' + ExpandConstant('{app}\SimpleZipSparse.cer') +
    '" -PackageName SimpleZip.ModernMenu';

  ResultCode := -1;
  if Async then
  begin
    Ok := Exec(PsPath, Params, ExpandConstant('{app}'), SW_HIDE, ewNoWait, ResultCode);
    if Ok then
      Log('SparseMenu Install(异步) 已启动')
    else
      Log('SparseMenu Install(异步) 启动 PowerShell 失败，错误码=' + IntToStr(ResultCode));
  end
  else
  begin
    Ok := Exec(PsPath, Params, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);
    if Ok then
      Log('SparseMenu Install(同步 Win10 清理) 退出码=' + IntToStr(ResultCode))
    else
      Log('SparseMenu Install(同步 Win10 清理) 启动 PowerShell 失败，错误码=' + IntToStr(ResultCode));
  end;
end;

procedure RunModernMenuAction(const Action: string);
var
  PsPath, ScriptPath, Params: string;
  ResultCode: Integer;
  Ok: Boolean;
begin
  PsPath := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
  ScriptPath := ExpandConstant('{app}\modern-menu.ps1');
  if not FileExists(ScriptPath) then
  begin
    Log('SparseMenu: 未找到 modern-menu.ps1，跳过 ' + Action);
    Exit;
  end;
  if Action = 'Uninstall' then
    Params := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ScriptPath + '" -Action Uninstall -Cert "' + ExpandConstant('{app}\SimpleZipSparse.cer') + '" -PackageName SimpleZip.ModernMenu'
  else if Action = 'Unregister' then
    Params := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ScriptPath + '" -Action Unregister -PackageName SimpleZip.ModernMenu'
  else if Action = 'UninstallTrust' then
    Params := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ScriptPath + '" -Action UninstallTrust -Cert "' + ExpandConstant('{app}\SimpleZipSparse.cer') + '"'
  else
    Exit;

  ResultCode := -1;
  if (Action = 'Unregister') or (Action = 'Uninstall') then
  begin
    { 稀疏包按用户注册/移除：优先使用原用户身份，失败时回退到当前管理员令牌 }
    Ok := ExecAsOriginalUser(PsPath, Params, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);
    if not Ok then
      Ok := Exec(PsPath, Params, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end
  else
    Ok := Exec(PsPath, Params, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);

  if Ok then
    Log('SparseMenu ' + Action + ' 退出码=' + IntToStr(ResultCode))
  else
    Log('SparseMenu ' + Action + ' 启动 PowerShell 失败，错误码=' + IntToStr(ResultCode));
end;

{ 后台异步 NGen：不阻塞安装完成页，安装器退出后 NGen 继续完成本机映像预编译 }
procedure StartNgenAsync(const ExePath: string);
var
  NgenPath: string;
  ResultCode: Integer;
  T0: Cardinal;
begin
  NgenPath := ExpandConstant('{win}\Microsoft.NET\Framework64\v4.0.30319\ngen.exe');
  if not FileExists(NgenPath) then
  begin
    Log('NGen: 未找到 ngen.exe，跳过');
    Exit;
  end;
  T0 := GetTickCount;
  if Exec(NgenPath, 'install "' + ExePath + '" /nologo', ExpandConstant('{app}'), SW_HIDE, ewNoWait, ResultCode) then
    LogElapsed('NGen 异步启动', T0)
  else
    Log('NGen: 启动失败');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  ExePath: string;
  Registered: Boolean;
  T0: Cardinal;
begin
  if CurStep = ssInstall then
  begin
    InstallTotalStart := GetTickCount;
    T0 := GetTickCount;
    ClassicDllNeedsUpdate := FileHashDiffers(ExpandConstant('{app}\7-zip.dll'), '{#ClassicDllSha256}');
    ModernDllNeedsUpdate := FileHashDiffers(ExpandConstant('{app}\SimpleZipModernMenu.dll'), '{#ModernDllSha256}');
    LogElapsed('检查 Shell DLL 哈希', T0);
    Log('Timing: Shell DLL 更新判断 7-zip.dll=' + IntToStr(Ord(ClassicDllNeedsUpdate)) +
      ' SimpleZipModernMenu.dll=' + IntToStr(Ord(ModernDllNeedsUpdate)));
    if ClassicDllNeedsUpdate or ModernDllNeedsUpdate then
      StopExplorerForUpdate
    else
      Log('Timing: Shell DLL 未变化，跳过停止/重启 Explorer');
  end
  else if CurStep = ssPostInstall then
  begin
    ExePath := ExpandConstant('{app}\SimpleZip.exe');
    LogElapsed('文件复制阶段(含 Shell DLL 检测)', InstallTotalStart);

    T0 := GetTickCount;
    ResultCode := 1;
    if FileExists(ExePath) then
      Exec(ExePath, '--register-assoc --no-restart', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);
    LogElapsed('经典关联注册 --register-assoc', T0);

    T0 := GetTickCount;
    Registered := (ResultCode = 0) and VerifyShellRegistration;
    LogElapsed('校验经典 Shell 注册', T0);

    { 先恢复资源管理器，保证桌面尽快可用；再启动现代菜单相关处理 }
    RestoreExplorerIfStopped;

    { 现代右键菜单：单次 PowerShell 调用；Win11 后台异步注册，Win10 同步跳过并清理旧残留；失败不影响经典菜单 }
    if FileExists(ExpandConstant('{app}\modern-menu.ps1')) then
    begin
      T0 := GetTickCount;
      if IsWindows11 then
      begin
        RunModernMenuInstall(True);
        LogElapsed('Win11 现代菜单异步注册启动', T0);
      end
      else
      begin
        Log('Timing: Win10 跳过现代菜单注册，异步清理历史稀疏包/证书信任（单次 PowerShell）');
        RunModernMenuInstall(True);
        LogElapsed('Win10 现代菜单残留清理(异步)启动', T0);
      end;
    end
    else
      Log('SparseMenu: 未找到 modern-menu.ps1，跳过现代菜单处理');

    { NGen 放后台异步，不阻塞安装完成 }
    T0 := GetTickCount;
    StartNgenAsync(ExePath);
    LogElapsed('NGen 异步启动阶段', T0);

    LogElapsed('ssPostInstall 总耗时(不含异步子进程)', InstallTotalStart);

    if Registered then
    begin
      Log('Shell 扩展注册成功');
    end
    else
    begin
      Log('Shell 扩展注册或校验失败，退出码=' + IntToStr(ResultCode));
      if not WizardSilent then
        MsgBox('资源管理器右键菜单注册未完成（退出代码 ' + IntToStr(ResultCode) + '）。' + #13#10#13#10 +
          '请先关闭正占用 7-zip.dll 的程序后重试：' + #13#10 +
          '  1. 从开始菜单运行“修复压缩包关联与右键菜单”；' + #13#10 +
          '  2. 或以管理员身份运行：' + ExePath + ' --register-assoc' + #13#10#13#10 +
          '程序文件已安装完成，关联与右键菜单修复后即可使用。',
          mbError, MB_OK);
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ExePath: string;
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    ResultCode := 1;
    ExePath := ExpandConstant('{app}\SimpleZip.exe');
    { 一次 PowerShell 调用移除稀疏包与证书信任（无论 Win10/Win11 都清理历史残留），再移除经典右键扩展 }
    RunModernMenuAction('Uninstall');
    if FileExists(ExePath) then
      Exec(ExePath, '--unregister-assoc', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);
    if ResultCode <> 0 then
      CleanupAssocFallback;
    if FileExists(ExpandConstant('{win}\Microsoft.NET\Framework64\v4.0.30319\ngen.exe')) then
      Exec(ExpandConstant('{win}\Microsoft.NET\Framework64\v4.0.30319\ngen.exe'), 'uninstall "' + ExePath + '" /nologo', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    if (not WizardSilent) and (MsgBox('是否保留您的用户偏好设置（主题、压缩与解压默认项等）？' + #13#10 + '选择“是”保留，选择“否”一并删除。', mbConfirmation, MB_YESNO) = IDNO) then
      RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\SimpleZip');
  end;
end;
