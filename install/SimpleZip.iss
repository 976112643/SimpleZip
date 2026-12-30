; 简单压缩（SimpleZip）WPF 版安装脚本（极简安装流程）
; 编译：ISCC.exe /Qp install\SimpleZip.iss
; 双击 -> UAC -> 进度 -> 完成：无许可页/目录页/开始菜单组页/选项页/欢迎页/就绪页/完成页
; 关联与原生右键扩展自动写入 HKLM 并清理 HKCU 旧覆盖，注册成功后重启资源管理器

#include "version.iss"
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
VersionInfoVersion={#MyAppVersion}
VersionInfoDescription=简单压缩 {#MyAppVersion} 安装程序
VersionInfoProductName=简单压缩
VersionInfoProductVersion={#MyAppVersion}
; 不使用 Restart Manager 占用提示页：复制前仅静默重启 Explorer 释放 7-zip.dll；
; SimpleZip.exe / SimpleZipModernMenu.dll 不强制结束用户进程，使用 restartreplace 兜底占用情况。
CloseApplications=no
RestartApplications=no
DirExistsWarning=no
AppendDefaultDirName=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
Source: "..\release\SimpleZip\*"; DestDir: "{app}"; Excludes: "7-zip.dll,SimpleZip.exe,SimpleZipModernMenu.dll"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\release\SimpleZip\7-zip.dll"; DestDir: "{app}"; Flags: ignoreversion restartreplace
Source: "..\release\SimpleZip\SimpleZip.exe"; DestDir: "{app}"; Flags: ignoreversion restartreplace
Source: "..\release\SimpleZip\SimpleZipModernMenu.dll"; DestDir: "{app}"; Flags: ignoreversion restartreplace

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
begin
  if FindWindowByClassName('Progman') <> 0 then Exit;
  if not ExecAsOriginalUser(ExpandConstant('{win}\explorer.exe'), '', ExpandConstant('{win}'), SW_SHOWNORMAL, ewNoWait, ResultCode) then
    Exec(ExpandConstant('{win}\explorer.exe'), '', ExpandConstant('{win}'), SW_SHOWNORMAL, ewNoWait, ResultCode);
end;

{ 复制前仅静默结束资源管理器（卸载 7-zip.dll）；不强制结束正在运行的 SimpleZip 进程，
  其占用由 restartreplace / 下次重启兜底处理，避免中断用户正在进行的压缩任务 }
procedure StopExplorerForUpdate;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM explorer.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if ResultCode = 0 then ExplorerStoppedForUpdate := True;
  Sleep(250);
  { 若系统已自动拉起资源管理器，再结束一次，确保复制期间 DLL 不再被加载 }
  if FindWindowByClassName('Progman') <> 0 then
  begin
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM explorer.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    if ResultCode = 0 then ExplorerStoppedForUpdate := True;
    Sleep(250);
  end;
end;

procedure RestartExplorerSafe;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM explorer.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1000);
  { 若系统已自动重启资源管理器则不重复启动 }
  StartExplorerIfNeeded;
  ExplorerRestartHandled := True;
end;

procedure DeinitializeSetup;
begin
  if ExplorerStoppedForUpdate and (not ExplorerRestartHandled) then
  begin
    StartExplorerIfNeeded;
    ExplorerRestartHandled := True;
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
  if Action = 'InstallTrust' then
    Params := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ScriptPath + '" -Action InstallTrust -Cert "' + ExpandConstant('{app}\SimpleZipSparse.cer') + '"'
  else if Action = 'Register' then
    Params := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ScriptPath + '" -Action Register -Package "' + ExpandConstant('{app}\SimpleZipSparse.msix') + '" -ExternalLocation "' + ExpandConstant('{app}') + '" -PackageName SimpleZip.ModernMenu'
  else if Action = 'Unregister' then
    Params := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ScriptPath + '" -Action Unregister -PackageName SimpleZip.ModernMenu'
  else if Action = 'UninstallTrust' then
    Params := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ScriptPath + '" -Action UninstallTrust -Cert "' + ExpandConstant('{app}\SimpleZipSparse.cer') + '"'
  else
    Exit;

  ResultCode := -1;
  if (Action = 'Register') or (Action = 'Unregister') then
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

procedure PrecompileNativeImages(const ExePath: string);
var
  NgenPath: string;
  ResultCode: Integer;
begin
  NgenPath := ExpandConstant('{win}\Microsoft.NET\Framework64\v4.0.30319\ngen.exe');
  if not FileExists(NgenPath) then Exit;
  if Exec(NgenPath, 'install "' + ExePath + '" /nologo', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Log('SimpleZip NGen 退出码=' + IntToStr(ResultCode))
  else
    Log('启动 NGen 失败');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  ExePath: string;
  Registered: Boolean;
begin
  if CurStep = ssInstall then
  begin
    StopExplorerForUpdate;
  end
  else if CurStep = ssPostInstall then
  begin
    ExePath := ExpandConstant('{app}\SimpleZip.exe');
    { 预编译本机映像，避免首次启动时 JIT 造成明显延迟 }
    PrecompileNativeImages(ExePath);
    ResultCode := 1;
    if FileExists(ExePath) then
      Exec(ExePath, '--register-assoc --no-restart', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Registered := (ResultCode = 0) and VerifyShellRegistration;
    { Win11 现代右键菜单：导入自签名证书信任并注册稀疏 MSIX；失败不影响已安装的经典右键菜单 }
    if FileExists(ExpandConstant('{app}\modern-menu.ps1')) then
    begin
      RunModernMenuAction('InstallTrust');
      RunModernMenuAction('Register');
    end;
    { 无论注册结果如何都先恢复资源管理器，避免异常时桌面无响应 }
    RestartExplorerSafe;
    if Registered then
    begin
      { 注册成功后资源管理器已按新扩展重启，右键菜单立即生效 }
      Log('Shell 扩展注册成功，资源管理器已重启');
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
    { 先移除 Win11 现代菜单稀疏包与证书信任，再移除经典右键扩展 }
    RunModernMenuAction('Unregister');
    RunModernMenuAction('UninstallTrust');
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
