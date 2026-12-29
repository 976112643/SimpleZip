; 简单压缩（SimpleZip）WPF 版安装脚本
; 编译：ISCC.exe /Qp install\SimpleZip.iss
; 需要 Inno Setup 6.7+

#define MyAppName "简单压缩"
#define MyAppVersion "26.06"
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
DisableProgramGroupPage=yes
AllowNoIcons=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0
OutputDir=..\release
OutputBaseFilename=SimpleZip-Setup-26.06
SetupIconFile=..\assets\icons\style1.ico
UninstallDisplayIcon={app}\SimpleZip.exe
UninstallDisplayName={#MyAppName}
LicenseFile=..\release\SimpleZip\License.txt
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no
SetupLogging=yes
VersionInfoVersion=26.06.0.0
VersionInfoDescription=简单压缩 26.06 安装程序
VersionInfoProductName=简单压缩
VersionInfoProductVersion=26.06.0.0
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "assoc"; Description: "安装/修复压缩包关联与资源管理器右键菜单（推荐）"; GroupDescription: "系统集成："
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: unchecked

[Files]
Source: "..\release\SimpleZip\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\简单压缩"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\修复压缩包关联与右键菜单"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--register-assoc"; IconFilename: "{app}\icons\style1.ico"; Comment: "重新注册文件关联与资源管理器右键菜单（会请求管理员权限）"
Name: "{group}\卸载 简单压缩"; Filename: "{uninstallexe}"
Name: "{autodesktop}\简单压缩"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; IconFilename: "{app}\{#MyAppExeName}"

[Registry]
; 默认偏好（已存在时不覆盖，保留用户设置；卸载时可选保留）
Root: HKCU; Subkey: "Software\SimpleZip"; ValueType: dword; ValueName: "IconStyle"; ValueData: "1"; Flags: createvalueifdoesntexist
Root: HKCU; Subkey: "Software\SimpleZip"; ValueType: string; ValueName: "Theme"; ValueData: "light"; Flags: createvalueifdoesntexist

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动 简单压缩"; Flags: nowait postinstall skipifsilent

[Code]
const
  ShellClsid = '{23170F69-40C1-278A-1000-000100020000}';
  ExtCount = 24;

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
    if RegQueryStringValue(HKEY_LOCAL_MACHINE, Key + '\shell\open\command', '', S) and (Pos(AppDirLower, LowerCase(S)) > 0) then
    begin
      if RegQueryStringValue(HKEY_LOCAL_MACHINE, 'Software\Classes\.' + ExtAt(I), '', S) and (CompareText(S, '7-Zip.' + ExtAt(I)) = 0) then
        RegDeleteValue(HKEY_LOCAL_MACHINE, 'Software\Classes\.' + ExtAt(I), '');
      RegDeleteKeyIncludingSubkeys(HKEY_LOCAL_MACHINE, Key);
    end;
  end;
  OwnClsid := RegQueryStringValue(HKEY_LOCAL_MACHINE, 'Software\Classes\CLSID\' + ShellClsid + '\InprocServer32', '', S) and (Pos(AppDirLower, LowerCase(S)) > 0);
  if OwnClsid then
  begin
    RegDeleteKeyIncludingSubkeys(HKEY_LOCAL_MACHINE, 'Software\Classes\CLSID\' + ShellClsid);
    for I := 0 to 3 do
      RegDeleteKeyIncludingSubkeys(HKEY_LOCAL_MACHINE, 'Software\Classes\' + VerbAt(I) + '\shellex\ContextMenuHandlers\7-Zip');
    RegDeleteValue(HKEY_LOCAL_MACHINE, 'Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved', ShellClsid);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  ExePath: string;
begin
  if CurStep = ssPostInstall then
  begin
    if WizardIsTaskSelected('assoc') then
    begin
      ExePath := ExpandConstant('{app}\SimpleZip.exe');
      if FileExists(ExePath) then
      begin
        if (not Exec(ExePath, '--register-assoc', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode)) or (ResultCode <> 0) then
        begin
          Log('关联注册失败，退出代码=' + IntToStr(ResultCode));
          if not WizardSilent then
            MsgBox('压缩包关联与资源管理器右键菜单注册失败（退出代码 ' + IntToStr(ResultCode) + '）。' + #13#10#13#10 +
              '请关闭正在占用 7-zip.dll 的资源管理器窗口或压缩软件后重试：' + #13#10 +
              '  1. 从开始菜单运行“修复压缩包关联与右键菜单”；或' + #13#10 +
              '  2. 以管理员身份运行：' + ExePath + ' --register-assoc' + #13#10#13#10 +
              '程序文件已安装完成，关联修复后即可使用。',
              mbError, MB_OK);
        end;
      end
      else
      begin
        Log('未找到 SimpleZip.exe，无法注册文件关联');
        if not WizardSilent then
          MsgBox('未找到主程序 SimpleZip.exe，无法注册文件关联。请重新运行安装程序。', mbError, MB_OK);
      end;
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
    if FileExists(ExePath) then
      Exec(ExePath, '--unregister-assoc', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);
    if ResultCode <> 0 then
      CleanupAssocFallback;
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    if (not WizardSilent) and (MsgBox('是否保留您的用户偏好设置（主题、压缩包图标样式等）？' + #13#10 + '选择“是”保留，选择“否”一并删除。', mbConfirmation, MB_YESNO) = IDNO) then
      RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\SimpleZip');
  end;
end;
