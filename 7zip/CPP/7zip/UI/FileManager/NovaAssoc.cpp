// NovaAssoc.cpp
// SimpleZip (简单压缩) archive icon style switching and Windows file association.
// Registers the native 7-Zip Explorer context-menu extension (7-zip.dll) and standard
// per-extension 7-Zip.* ProgIDs; writes HKLM when elevated, with HKCU mirror.

#include "StdAfx.h"

#include <windows.h>
#include <shlobj.h>
#include <shellapi.h>
#include <stdlib.h>
#include <wchar.h>
#pragma warning(disable: 4996)

#include "NovaAssoc.h"
#include "NovaTheme.h"
#include "SimpleZipBrand.h"

namespace NovaAssoc
{

static const wchar_t *kProgId = SZ_PROGID;                 // SimpleZip.Archive
static const wchar_t *kLegacyProgId = SZ_LEGACY_PROGID;    // NovaZip.Archive
static const wchar_t *kSettingsKey = SZ_SETTINGS_KEY;      // Software\SimpleZip
static const wchar_t *kBackupRoot = L"Software\\SimpleZip\\Backup";
static const wchar_t *kLegacyBackupRoot = L"Software\\NovaZip\\Backup";
static const wchar_t *kAppKey = SZ_APP_KEY;                // SimpleZip.exe
static const wchar_t *kLegacyAppKey = SZ_LEGACY_APP_KEY;   // NovaZip.exe

// Context-menu verb keys owned by SimpleZip. Legacy names are cleaned up during migration.
static const wchar_t *kMenuCompressVerb = L"SimpleZip.compress";
static const wchar_t *kMenuLegacyCompressVerb = L"NovaZip.compress";
static const wchar_t *kMenuLegacyCascadeVerb = L"SimpleZip";
static const wchar_t *kMenuLegacyArchiveVerb = L"NovaZip";

struct ArchiveMenuDef
{
  const wchar_t *verb;
  const wchar_t *suffix;
  const wchar_t *label;
};

// Top-level verbs per archive extension (independent entries, fully visible in Explorer
// and in Shell.Application FolderItem.Verbs()).
static const ArchiveMenuDef kArchiveDefs[] = {
  { L"SimpleZip.open",           L"open",           L"\u7528\u7B80\u5355\u538B\u7F29\u6253\u5F00\u538B\u7F29\u5305" },
  { L"SimpleZip.extract_here",   L"extract_here",   L"\u89E3\u538B\u5230\u5F53\u524D\u6587\u4EF6\u5939" },
  { L"SimpleZip.extract_to",     L"extract_to",     L"\u89E3\u538B\u5230\u540C\u540D\u6587\u4EF6\u5939" },
  { L"SimpleZip.extract_dialog", L"extract_dialog", L"\u89E3\u538B\u5230\u6307\u5B9A\u6587\u4EF6\u5939\u2026" },
  { L"SimpleZip.test",           L"test",           L"\u6D4B\u8BD5\u538B\u7F29\u5305" },
};
static const int kArchiveDefCount = (int)(sizeof(kArchiveDefs) / sizeof(kArchiveDefs[0]));

static const wchar_t *kExts[] = {
  L"7z", L"zip", L"rar", L"tar", L"gz", L"tgz", L"bz2", L"tbz", L"tbz2",
  L"xz", L"txz", L"cab", L"iso", L"wim", L"lzh", L"arj", L"cpio", L"deb",
  L"rpm", L"vhd", L"vhdx", L"dmg", L"msi", L"001"
};
static const int kExtCount = (int)(sizeof(kExts) / sizeof(kExts[0]));

static void WCopy(wchar_t *dst, size_t cap, const wchar_t *src)
{
  if (!cap)
    return;
  if (!src)
    src = L"";
  size_t i = 0;
  for (; i + 1 < cap && src[i]; i++)
    dst[i] = src[i];
  dst[i] = 0;
}

static bool GetExePath(wchar_t *out, DWORD cap)
{
  DWORD n = GetModuleFileNameW(NULL, out, cap);
  if (n == 0 || n >= cap)
  {
    if (cap)
      out[0] = 0;
    return false;
  }
  out[n] = 0;
  return true;
}

static void GetExeDir(wchar_t *out, DWORD cap)
{
  if (!GetExePath(out, cap))
    return;
  wchar_t *p = wcsrchr(out, L'\\');
  if (p)
    *p = 0;
}

static bool GetNovaIconPath(int style, wchar_t *out, DWORD cap)
{
  if (style < 1)
    style = 1;
  if (style > kIconStyleCount)
    style = kIconStyleCount;
  wchar_t dir[2048];
  dir[0] = 0;
  GetExeDir(dir, 2048);
  wsprintfW(out, L"%s\\icons\\style%d.ico", dir, style);
  (void)cap;
  return out[0] != 0;
}

static bool GetNovaCommand(wchar_t *out, DWORD cap)
{
  wchar_t exe[2048];
  if (!GetExePath(exe, 2048))
    return false;
  wsprintfW(out, L"\"%s\" \"%%1\"", exe);
  (void)cap;
  return true;
}

// ---------------- registry helpers ----------------

static bool RegSetStr(HKEY root, const wchar_t *sub, const wchar_t *name, const wchar_t *val)
{
  HKEY k;
  if (RegCreateKeyExW(root, sub, 0, NULL, 0, KEY_WRITE, NULL, &k, NULL) != ERROR_SUCCESS)
    return false;
  if (!val)
    val = L"";
  DWORD cb = (DWORD)((wcslen(val) + 1) * sizeof(wchar_t));
  LONG r = RegSetValueExW(k, name, 0, REG_SZ, (const BYTE*)val, cb);
  RegCloseKey(k);
  return r == ERROR_SUCCESS;
}

static bool RegQueryStr(HKEY root, const wchar_t *sub, const wchar_t *name, wchar_t *out, DWORD cap)
{
  if (!cap)
    return false;
  out[0] = 0;
  HKEY k;
  if (RegOpenKeyExW(root, sub, 0, KEY_READ, &k) != ERROR_SUCCESS)
    return false;
  DWORD type = 0;
  DWORD cb = cap * sizeof(wchar_t);
  LONG r = RegQueryValueExW(k, name, NULL, &type, (LPBYTE)out, &cb);
  RegCloseKey(k);
  if (r != ERROR_SUCCESS || (type != REG_SZ && type != REG_EXPAND_SZ))
  {
    out[0] = 0;
    return false;
  }
  out[cap - 1] = 0;
  return true;
}

static bool RegSetDword(HKEY root, const wchar_t *sub, const wchar_t *name, DWORD val)
{
  HKEY k;
  if (RegCreateKeyExW(root, sub, 0, NULL, 0, KEY_WRITE, NULL, &k, NULL) != ERROR_SUCCESS)
    return false;
  LONG r = RegSetValueExW(k, name, 0, REG_DWORD, (const BYTE*)&val, sizeof(val));
  RegCloseKey(k);
  return r == ERROR_SUCCESS;
}

static bool RegQueryDword(HKEY root, const wchar_t *sub, const wchar_t *name, DWORD *out)
{
  HKEY k;
  if (RegOpenKeyExW(root, sub, 0, KEY_READ, &k) != ERROR_SUCCESS)
    return false;
  DWORD type = 0;
  DWORD cb = sizeof(DWORD);
  DWORD val = 0;
  LONG r = RegQueryValueExW(k, name, NULL, &type, (LPBYTE)&val, &cb);
  RegCloseKey(k);
  if (r != ERROR_SUCCESS || type != REG_DWORD)
    return false;
  *out = val;
  return true;
}

static void RegDeleteValIfExists(HKEY root, const wchar_t *sub, const wchar_t *name)
{
  HKEY k;
  if (RegOpenKeyExW(root, sub, 0, KEY_SET_VALUE, &k) != ERROR_SUCCESS)
    return;
  RegDeleteValueW(k, name);
  RegCloseKey(k);
}

static bool RegSubKeyIsEmpty(HKEY root, const wchar_t *sub)
{
  HKEY k;
  if (RegOpenKeyExW(root, sub, 0, KEY_READ, &k) != ERROR_SUCCESS)
    return true;
  DWORD subKeys = 0, values = 0;
  LONG r = RegQueryInfoKeyW(k, NULL, NULL, NULL, &subKeys, NULL, NULL, &values, NULL, NULL, NULL, NULL);
  RegCloseKey(k);
  return r == ERROR_SUCCESS && subKeys == 0 && values == 0;
}

static void RegDeleteKeyIfEmpty(HKEY root, const wchar_t *sub)
{
  if (RegSubKeyIsEmpty(root, sub))
    RegDeleteKeyW(root, sub);
}

static void RegDeleteTreeRec(HKEY root, const wchar_t *sub)
{
  for (int guard = 0; guard < 2048; guard++)
  {
    HKEY k;
    if (RegOpenKeyExW(root, sub, 0, KEY_READ | KEY_ENUMERATE_SUB_KEYS, &k) != ERROR_SUCCESS)
      return;
    wchar_t child[512];
    DWORD cch = 512;
    LONG r = RegEnumKeyExW(k, 0, child, &cch, NULL, NULL, NULL, NULL);
    RegCloseKey(k);
    if (r != ERROR_SUCCESS)
    {
      RegDeleteKeyW(root, sub);
      return;
    }
    wchar_t full[2048];
    wsprintfW(full, L"%s\\%s", sub, child);
    RegDeleteTreeRec(root, full);
  }
}

// Deep-copy registry values/subkeys that do not exist in the destination yet.
static void RegCopyTreeMissing(HKEY root, const wchar_t *src, const wchar_t *dst)
{
  HKEY sk;
  if (RegOpenKeyExW(root, src, 0, KEY_READ, &sk) != ERROR_SUCCESS)
    return;
  for (DWORD i = 0; i < 256; i++)
  {
    wchar_t name[256];
    DWORD cch = 256;
    DWORD type = 0;
    BYTE buf[2048];
    DWORD cb = sizeof(buf);
    LONG r = RegEnumValueW(sk, i, name, &cch, NULL, &type, buf, &cb);
    if (r == ERROR_NO_MORE_ITEMS)
      break;
    if (r == ERROR_SUCCESS && (type == REG_SZ || type == REG_EXPAND_SZ || type == REG_DWORD))
    {
      wchar_t dname[256];
      DWORD dcch = 256;
      HKEY dk;
      bool exists = false;
      if (RegOpenKeyExW(root, dst, 0, KEY_READ, &dk) == ERROR_SUCCESS)
      {
        exists = (RegQueryValueExW(dk, name, NULL, NULL, NULL, NULL) == ERROR_SUCCESS);
        RegCloseKey(dk);
      }
      if (!exists)
      {
        if (RegCreateKeyExW(root, dst, 0, NULL, 0, KEY_WRITE, NULL, &dk, NULL) == ERROR_SUCCESS)
        {
          RegSetValueExW(dk, name, 0, type, buf, cb);
          RegCloseKey(dk);
        }
      }
      (void)dname;
      (void)dcch;
    }
  }
  for (DWORD i = 0; i < 256; i++)
  {
    wchar_t name[256];
    DWORD cch = 256;
    LONG r = RegEnumKeyExW(sk, i, name, &cch, NULL, NULL, NULL, NULL);
    if (r == ERROR_NO_MORE_ITEMS)
      break;
    if (r == ERROR_SUCCESS)
    {
      wchar_t s[2048], d[2048];
      wsprintfW(s, L"%s\\%s", src, name);
      wsprintfW(d, L"%s\\%s", dst, name);
      RegCopyTreeMissing(root, s, d);
    }
  }
  RegCloseKey(sk);
}

// ---------------- association helpers ----------------

static void GetUserChoicePath(const wchar_t *ext, wchar_t *out, DWORD cap)
{
  wsprintfW(out, L"Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\FileExts\\.%s\\UserChoice", ext);
  (void)cap;
}

static bool GetUserChoice(const wchar_t *ext, wchar_t *out, DWORD cap)
{
  wchar_t key[512];
  GetUserChoicePath(ext, key, 512);
  return RegQueryStr(HKEY_CURRENT_USER, key, L"ProgId", out, cap) && out[0] != 0;
}

// Third-party choices (e.g. PotPlayerMini64.RPM, Windows.VhdFile) are respected and not hijacked.
static bool IsThirdPartyChoice(const wchar_t *uc)
{
  if (_wcsicmp(uc, kProgId) == 0 || _wcsicmp(uc, kLegacyProgId) == 0)
    return false;
  if (_wcsicmp(uc, L"7-Zip.") == 0)
    return false;
  return _wcsnicmp(uc, L"7-Zip.", 6) != 0;
}

static void NotifyShellChanged()
{
  SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST | SHCNF_FLUSH, NULL, NULL);
}
// ---------------- native Explorer shell extension registration ----------------

static const wchar_t *kShellExtClsid = L"{23170F69-40C1-278A-1000-000100020000}";
static const wchar_t *kShellExtName = L"SimpleZip Shell Extension";
static const wchar_t *kShellExtHandler = L"7-Zip";
static const wchar_t *kApprovedKey = L"Software\\Microsoft\\Windows\\CurrentVersion\\Shell Extensions\\Approved";

static bool g_CanHKLM = false;

static bool ProbeHKLMClasses()
{
  HKEY k = NULL;
  if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, L"Software\\Classes", 0, KEY_WRITE, &k) != ERROR_SUCCESS)
    return false;
  RegCloseKey(k);
  return true;
}

static void SetBothStr(const wchar_t *sub, const wchar_t *name, const wchar_t *val)
{
  RegSetStr(HKEY_CURRENT_USER, sub, name, val);
  if (g_CanHKLM)
    RegSetStr(HKEY_LOCAL_MACHINE, sub, name, val);
}

static void DeleteBothTree(const wchar_t *sub)
{
  RegDeleteTreeRec(HKEY_CURRENT_USER, sub);
  if (g_CanHKLM)
    RegDeleteTreeRec(HKEY_LOCAL_MACHINE, sub);
}

static void DeleteBothValue(const wchar_t *sub, const wchar_t *name)
{
  RegDeleteValIfExists(HKEY_CURRENT_USER, sub, name);
  if (g_CanHKLM)
    RegDeleteValIfExists(HKEY_LOCAL_MACHINE, sub, name);
}

static bool QueryClassesStr(const wchar_t *sub, const wchar_t *name, wchar_t *out, DWORD cap)
{
  if (RegQueryStr(HKEY_CURRENT_USER, sub, name, out, cap) && out[0])
    return true;
  if (RegQueryStr(HKEY_LOCAL_MACHINE, sub, name, out, cap) && out[0])
    return true;
  out[0] = 0;
  return false;
}

static void BuildProgId(const wchar_t *ext, wchar_t *out, DWORD cap)
{
  wsprintfW(out, L"7-Zip.%s", ext);
  (void)cap;
}

static bool GetShellExtDllPath(wchar_t *out, DWORD cap)
{
  wchar_t dir[2048];
  dir[0] = 0;
  GetExeDir(dir, 2048);
  wsprintfW(out, L"%s\\7-zip.dll", dir);
  (void)cap;
  return out[0] != 0;
}

static bool FileExistsNoDir(const wchar_t *path)
{
  DWORD a = GetFileAttributesW(path);
  return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
}

static void CleanupOldStaticKeys()
{
  for (int i = 0; i < kExtCount; i++)
  {
    wchar_t shell[700];
    wsprintfW(shell, L"Software\\Classes\\SystemFileAssociations\\.%s\\shell", kExts[i]);
    for (int j = 0; j < kArchiveDefCount; j++)
    {
      wchar_t k[1024];
      wsprintfW(k, L"%s\\%s", shell, kArchiveDefs[j].verb);
      RegDeleteTreeRec(HKEY_CURRENT_USER, k);
      wsprintfW(k, L"%s\\NovaZip.%s", shell, kArchiveDefs[j].suffix);
      RegDeleteTreeRec(HKEY_CURRENT_USER, k);
    }
    const wchar_t *parents[2] = { kMenuLegacyCascadeVerb, kMenuLegacyArchiveVerb };
    for (int j = 0; j < 2; j++)
    {
      wchar_t k[1024];
      wsprintfW(k, L"%s\\%s", shell, parents[j]);
      RegDeleteTreeRec(HKEY_CURRENT_USER, k);
    }
  }

  const wchar_t *roots[2] = { L"*", L"Directory" };
  for (int r = 0; r < 2; r++)
  {
    const wchar_t *verbs[2] = { kMenuCompressVerb, kMenuLegacyCompressVerb };
    for (int i = 0; i < 2; i++)
    {
      wchar_t k[1024];
      wsprintfW(k, L"Software\\Classes\\%s\\shell\\%s", roots[r], verbs[i]);
      RegDeleteTreeRec(HKEY_CURRENT_USER, k);
    }
  }

  RegDeleteTreeRec(HKEY_CURRENT_USER, L"Software\\Classes\\SimpleZip.Archive");
  RegDeleteTreeRec(HKEY_CURRENT_USER, L"Software\\Classes\\NovaZip.Archive");
  RegDeleteTreeRec(HKEY_CURRENT_USER, L"Software\\Classes\\Applications\\SimpleZip.exe");
  RegDeleteTreeRec(HKEY_CURRENT_USER, L"Software\\Classes\\Applications\\NovaZip.exe");
  RegDeleteKeyIfEmpty(HKEY_CURRENT_USER, L"Software\\Classes\\Applications");
  RegDeleteTreeRec(HKEY_CURRENT_USER, L"Software\\SimpleZip\\Capabilities");
  RegDeleteTreeRec(HKEY_CURRENT_USER, L"Software\\SimpleZip\\Backup");
  RegDeleteTreeRec(HKEY_CURRENT_USER, L"Software\\NovaZip");
  RegDeleteValIfExists(HKEY_CURRENT_USER, L"Software\\RegisteredApplications", L"SimpleZip");
  RegDeleteValIfExists(HKEY_CURRENT_USER, L"Software\\RegisteredApplications", L"NovaZip");

  // Clean old per-user archive defaults written by previous static builds.
  for (int i = 0; i < kExtCount; i++)
  {
    wchar_t extKey[512], cur[256];
    wsprintfW(extKey, L"Software\\Classes\\.%s", kExts[i]);
    if (RegQueryStr(HKEY_CURRENT_USER, extKey, NULL, cur, 256) &&
        (_wcsicmp(cur, kProgId) == 0 || _wcsicmp(cur, kLegacyProgId) == 0))
    {
      RegDeleteValIfExists(HKEY_CURRENT_USER, extKey, NULL);
    }
    wchar_t owp[600];
    wsprintfW(owp, L"%s\\OpenWithProgids", extKey);
    RegDeleteValIfExists(HKEY_CURRENT_USER, owp, kProgId);
    RegDeleteValIfExists(HKEY_CURRENT_USER, owp, kLegacyProgId);
  }
  RegDeleteKeyIfEmpty(HKEY_CURRENT_USER, L"Software\\Classes\\SystemFileAssociations");
}

static void RegisterShellExtension(const wchar_t *dllPath)
{
  wchar_t sub[1200];
  wsprintfW(sub, L"Software\\Classes\\CLSID\\%s", kShellExtClsid);
  SetBothStr(sub, NULL, L"\u7B80\u5355\u538B\u7F29 Shell \u6269\u5C55");
  wchar_t inproc[1300];
  wsprintfW(inproc, L"%s\\InprocServer32", sub);
  SetBothStr(inproc, NULL, dllPath);
  SetBothStr(inproc, L"ThreadingModel", L"Apartment");

  // Mark the handler as approved for both machine and current user.
  RegSetStr(HKEY_CURRENT_USER, kApprovedKey, kShellExtClsid, L"\u7B80\u5355\u538B\u7F29 Shell \u6269\u5C55");
  if (g_CanHKLM)
    RegSetStr(HKEY_LOCAL_MACHINE, kApprovedKey, kShellExtClsid, L"\u7B80\u5355\u538B\u7F29 Shell \u6269\u5C55");

  static const wchar_t *kRoots[] = { L"*", L"Directory", L"Folder", L"Drive" };
  for (int i = 0; i < 4; i++)
  {
    wchar_t handlerKey[1200];
    wsprintfW(handlerKey, L"Software\\Classes\\%s\\shellex\\ContextMenuHandlers\\%s", kRoots[i], kShellExtHandler);
    SetBothStr(handlerKey, NULL, kShellExtClsid);
  }
}

static void UnregisterShellExtension()
{
  static const wchar_t *kRoots[] = { L"*", L"Directory", L"Folder", L"Drive" };
  for (int i = 0; i < 4; i++)
  {
    wchar_t handlerKey[1200];
    wsprintfW(handlerKey, L"Software\\Classes\\%s\\shellex\\ContextMenuHandlers\\%s", kRoots[i], kShellExtHandler);
    DeleteBothTree(handlerKey);
  }
  wchar_t sub[1200];
  wsprintfW(sub, L"Software\\Classes\\CLSID\\%s", kShellExtClsid);
  DeleteBothTree(sub);
  DeleteBothValue(kApprovedKey, kShellExtClsid);
}

static bool ShellExtRegistered(const wchar_t *dllPath)
{
  if (!FileExistsNoDir(dllPath))
    return false;
  wchar_t sub[1200], val[2048];
  wsprintfW(sub, L"Software\\Classes\\CLSID\\%s\\InprocServer32", kShellExtClsid);
  if (!QueryClassesStr(sub, NULL, val, 2048) || _wcsicmp(val, dllPath) != 0)
    return false;
  wsprintfW(sub, L"Software\\Classes\\*\\shellex\\ContextMenuHandlers\\%s", kShellExtHandler);
  if (!QueryClassesStr(sub, NULL, val, 2048) || _wcsicmp(val, kShellExtClsid) != 0)
    return false;
  return true;
}

static bool HandlerReadyForRoot(const wchar_t *root, const wchar_t *dllPath)
{
  if (!FileExistsNoDir(dllPath))
    return false;
  wchar_t sub[1200], val[2048];
  wsprintfW(sub, L"Software\\Classes\\%s\\shellex\\ContextMenuHandlers\\%s", root, kShellExtHandler);
  if (!QueryClassesStr(sub, NULL, val, 2048) || _wcsicmp(val, kShellExtClsid) != 0)
    return false;
  return true;
}

static bool ArchiveExtMenuReady(const wchar_t *ext, const wchar_t *openCmd)
{
  wchar_t dllPath[2048];
  if (!GetShellExtDllPath(dllPath, 2048) || !ShellExtRegistered(dllPath))
    return false;
  if (!HandlerReadyForRoot(L"*", dllPath))
    return false;
  wchar_t prog[128];
  BuildProgId(ext, prog, 128);
  wchar_t cmdKey[700], cmd[2048];
  wsprintfW(cmdKey, L"Software\\Classes\\%s\\shell\\open\\command", prog);
  if (!QueryClassesStr(cmdKey, NULL, cmd, 2048) || _wcsicmp(cmd, openCmd) != 0)
    return false;
  return true;
}

static bool CompressMenuReady(const wchar_t *root)
{
  wchar_t dllPath[2048];
  if (!GetShellExtDllPath(dllPath, 2048))
    return false;
  return HandlerReadyForRoot(root, dllPath);
}

// ---------------- icon style ----------------

int GetIconStyle()
{
  NovaTheme::MigrateLegacySettings();
  DWORD v = 1;
  if (!RegQueryDword(HKEY_CURRENT_USER, kSettingsKey, L"IconStyle", &v))
    v = 1;
  if (v < 1 || v > (DWORD)kIconStyleCount)
    v = 1;
  return (int)v;
}

void SetIconStyle(int style, bool notifyShell)
{
  if (style < 1)
    style = 1;
  if (style > kIconStyleCount)
    style = kIconStyleCount;
  NovaTheme::MigrateLegacySettings();
  RegSetDword(HKEY_CURRENT_USER, kSettingsKey, L"IconStyle", (DWORD)style);

  wchar_t iconPath[2048];
  iconPath[0] = 0;
  GetNovaIconPath(style, iconPath, 2048);
  wchar_t iconVal[2200];
  wsprintfW(iconVal, L"\"%s\",0", iconPath);

  // Native 7-Zip style per-extension ProgIDs carry the selected archive icon.
  for (int i = 0; i < kExtCount; i++)
  {
    wchar_t prog[128], sub[700];
    BuildProgId(kExts[i], prog, 128);
    wsprintfW(sub, L"Software\\Classes\\%s\\DefaultIcon", prog);
    SetBothStr(sub, NULL, iconVal);
  }
  if (notifyShell)
    NotifyShellChanged();
}

int AssocExtCount()
{
  return kExtCount;
}

int AssocActiveCount()
{
  int count = 0;
  wchar_t cmd[2200];
  if (!GetNovaCommand(cmd, 2200))
    return 0;
  for (int i = 0; i < kExtCount; i++)
  {
    const wchar_t *ext = kExts[i];
    wchar_t uc[256];
    wchar_t prog[256];
    bool hasUc = GetUserChoice(ext, uc, 256);
    if (hasUc && uc[0])
    {
      if (IsThirdPartyChoice(uc))
        continue;
      WCopy(prog, 256, uc);
    }
    else
    {
      wchar_t extKey[512], def[256];
      wsprintfW(extKey, L"Software\\Classes\\.%s", ext);
      if (!QueryClassesStr(extKey, NULL, def, 256))
        continue;
      wchar_t wanted[128];
      BuildProgId(ext, wanted, 128);
      if (_wcsicmp(def, wanted) != 0)
        continue;
      WCopy(prog, 256, wanted);
    }
    wchar_t cmdKey[700], actual[2048];
    wsprintfW(cmdKey, L"Software\\Classes\\%s\\shell\\open\\command", prog);
    if (QueryClassesStr(cmdKey, NULL, actual, 2048) && _wcsicmp(actual, cmd) == 0)
      count++;
  }
  return count;
}

int ContextMenuTotalCount()
{
  return kExtCount + 2;
}

int ContextMenuReadyCount()
{
  int count = 0;
  wchar_t cmd[2200];
  if (!GetNovaCommand(cmd, 2200))
    return 0;
  for (int i = 0; i < kExtCount; i++)
    if (ArchiveExtMenuReady(kExts[i], cmd))
      count++;
  if (CompressMenuReady(L"*"))
    count++;
  if (CompressMenuReady(L"Directory"))
    count++;
  return count;
}

bool RegisterAssociations()
{
  NovaTheme::MigrateLegacySettings();
  g_CanHKLM = ProbeHKLMClasses();

  wchar_t cmd[2200], iconPath[2048], iconVal[2200], dllPath[2048];
  if (!GetNovaCommand(cmd, 2200))
    return false;
  if (!GetNovaIconPath(GetIconStyle(), iconPath, 2048))
    return false;
  wsprintfW(iconVal, L"\"%s\",0", iconPath);
  if (!GetShellExtDllPath(dllPath, 2048) || !FileExistsNoDir(dllPath))
    return false;

  CleanupOldStaticKeys();

  for (int i = 0; i < kExtCount; i++)
  {
    const wchar_t *ext = kExts[i];
    wchar_t prog[128];
    BuildProgId(ext, prog, 128);

    // Drop stale UserChoice entries that point at our previous registrations so that the
    // new per-extension ProgID default is used directly. Third-party choices are respected.
    wchar_t uc[256];
    if (GetUserChoice(ext, uc, 256) && uc[0] && !IsThirdPartyChoice(uc))
    {
      wchar_t ucPath[700];
      GetUserChoicePath(ext, ucPath, 700);
      RegDeleteTreeRec(HKEY_CURRENT_USER, ucPath);
    }

    wchar_t key[700], sub[800];
    wsprintfW(key, L"Software\\Classes\\%s", prog);
    wsprintfW(sub, L"%s", key);
    wchar_t label[160];
    wsprintfW(label, L"\u7B80\u5355\u538B\u7F29\u538B\u7F29\u5305 (.%s)", ext);
    SetBothStr(sub, NULL, label);

    wsprintfW(sub, L"%s\\DefaultIcon", key);
    SetBothStr(sub, NULL, iconVal);

    wsprintfW(sub, L"%s\\shell", key);
    SetBothStr(sub, NULL, L"open");

    wsprintfW(sub, L"%s\\shell\\open", key);
    SetBothStr(sub, NULL, L"\u6253\u5F00(&O)");

    wsprintfW(sub, L"%s\\shell\\open\\command", key);
    SetBothStr(sub, NULL, cmd);

    wchar_t extKey[512], owp[600];
    wsprintfW(extKey, L"Software\\Classes\\.%s", ext);
    wsprintfW(owp, L"%s\\OpenWithProgids", extKey);
    SetBothStr(extKey, NULL, prog);
    SetBothStr(owp, prog, L"");
    DeleteBothValue(owp, kProgId);
    DeleteBothValue(owp, kLegacyProgId);
  }

  RegisterShellExtension(dllPath);
  NotifyShellChanged();
  return AssocActiveCount() == kExtCount && ContextMenuReadyCount() == ContextMenuTotalCount();
}

bool RestoreAssociations()
{
  NovaTheme::MigrateLegacySettings();
  g_CanHKLM = ProbeHKLMClasses();

  UnregisterShellExtension();

  for (int i = 0; i < kExtCount; i++)
  {
    const wchar_t *ext = kExts[i];
    wchar_t prog[128];
    BuildProgId(ext, prog, 128);

    wchar_t progKey[700];
    wsprintfW(progKey, L"Software\\Classes\\%s", prog);
    DeleteBothTree(progKey);

    wchar_t extKey[512], cur[256];
    wsprintfW(extKey, L"Software\\Classes\\.%s", ext);
    if (RegQueryStr(HKEY_CURRENT_USER, extKey, NULL, cur, 256) && _wcsicmp(cur, prog) == 0)
      RegDeleteValIfExists(HKEY_CURRENT_USER, extKey, NULL);
    if (g_CanHKLM && RegQueryStr(HKEY_LOCAL_MACHINE, extKey, NULL, cur, 256) && _wcsicmp(cur, prog) == 0)
      RegDeleteValIfExists(HKEY_LOCAL_MACHINE, extKey, NULL);
    wchar_t owp[600];
    wsprintfW(owp, L"%s\\OpenWithProgids", extKey);
    DeleteBothValue(owp, prog);
  }

  CleanupOldStaticKeys();
  NotifyShellChanged();
  return true;
}

// ---------------- context-menu command line helpers ----------------

static bool FileExistsW(const wchar_t *path)
{
  DWORD a = GetFileAttributesW(path);
  return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
}

static bool DirExistsW(const wchar_t *path)
{
  DWORD a = GetFileAttributesW(path);
  return a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_DIRECTORY);
}

static bool GetFullPathW2(const wchar_t *in, wchar_t *out, DWORD cap)
{
  DWORD n = GetFullPathNameW(in, cap, out, NULL);
  return n > 0 && n < cap;
}

static void SplitPathW(const wchar_t *full, wchar_t *dir, DWORD capDir, wchar_t *name, DWORD capName)
{
  const wchar_t *p = wcsrchr(full, L'\\');
  if (!p)
  {
    WCopy(dir, capDir, L"");
    WCopy(name, capName, full);
    return;
  }
  size_t len = (size_t)(p - full);
  if (len == 2 && full[1] == L':')
    len = 3; // keep "C:\"
  if (len >= capDir)
    len = capDir - 1;
  wmemcpy(dir, full, len);
  dir[len] = 0;
  WCopy(name, capName, p + 1);
}

static void StripLastExtension(wchar_t *name)
{
  wchar_t *dot = wcsrchr(name, L'.');
  if (dot && dot != name)
    *dot = 0;
}

static void MakeOutDirArg(const wchar_t *dir, wchar_t *out, DWORD cap)
{
  wchar_t d[2048];
  WCopy(d, 2048, dir);
  size_t len = wcslen(d);
  if (len == 3 && d[1] == L':' && d[2] == L'\\')
    wcscat(d, L"."); // "C:\" -> "C:\."
  else if (len > 3 && d[len - 1] == L'\\')
    d[len - 1] = 0;
  wsprintfW(out, L"-o\"%s\"", d);
  (void)cap;
}

static bool Get7zGPath(wchar_t *out, DWORD cap)
{
  wchar_t dir[2048];
  dir[0] = 0;
  GetExeDir(dir, 2048);
  if (!dir[0])
    return false;
  wsprintfW(out, L"%s\\7zG.exe", dir);
  (void)cap;
  return FileExistsW(out);
}

// Run 7zG.exe from the program directory. Returns 0 on success, non-zero exit code
// when wait=true, or 2 if 7zG.exe cannot be started.
static int Run7zG(const wchar_t *params, const wchar_t *cwd, bool wait)
{
  wchar_t exe[2200];
  if (!Get7zGPath(exe, 2200))
    return 2;
  wchar_t cmd[4096];
  wsprintfW(cmd, L"\"%s\" %s", exe, params);
  STARTUPINFOW si;
  ZeroMemory(&si, sizeof(si));
  si.cb = sizeof(si);
  PROCESS_INFORMATION pi;
  ZeroMemory(&pi, sizeof(pi));
  if (!CreateProcessW(exe, cmd, NULL, NULL, FALSE, 0, NULL,
      (cwd && cwd[0]) ? cwd : NULL, &si, &pi))
    return 2;
  if (!wait)
  {
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return 0;
  }
  WaitForSingleObject(pi.hProcess, INFINITE);
  DWORD ec = 1;
  GetExitCodeProcess(pi.hProcess, &ec);
  CloseHandle(pi.hThread);
  CloseHandle(pi.hProcess);
  return (ec == 0) ? 0 : 1;
}

static int CtxExtract(const wchar_t *arg, int mode)
{
  // mode 0: extract here; 1: extract to same-named folder; 2: extract dialog; 3: test
  wchar_t full[2048];
  if (!GetFullPathW2(arg, full, 2048))
    return 2;
  wchar_t dir[2048], name[1024], params[4096];
  SplitPathW(full, dir, 2048, name, 1024);

  if (mode == 3)
  {
    wsprintfW(params, L"t \"%s\"", full);
    return Run7zG(params, NULL, false) == 0 ? 0 : 2;
  }
  if (mode == 2)
  {
    wsprintfW(params, L"x -ad \"%s\"", full);
    return Run7zG(params, dir, false) == 0 ? 0 : 2;
  }
  wchar_t outDir[2048];
  if (mode == 0)
    WCopy(outDir, 2048, dir);
  else
  {
    wchar_t base[1024];
    WCopy(base, 1024, name);
    StripLastExtension(base);
    if (dir[wcslen(dir) - 1] == L'\\')
      wsprintfW(outDir, L"%s%s", dir, base);
    else
      wsprintfW(outDir, L"%s\\%s", dir, base);
    if (!DirExistsW(outDir))
      CreateDirectoryW(outDir, NULL);
  }
  wchar_t outArg[2200];
  MakeOutDirArg(outDir, outArg, 2200);
  wsprintfW(params, L"x \"%s\" %s", full, outArg);
  return Run7zG(params, NULL, false) == 0 ? 0 : 2;
}

static int CtxCompress(const wchar_t *type, const wchar_t *arg)
{
  if (!type || !type[0])
    return 2;
  wchar_t full[2048];
  if (!GetFullPathW2(arg, full, 2048))
    return 2;
  wchar_t dir[2048], name[1024], base[1024], outBase[2048], params[4096];
  SplitPathW(full, dir, 2048, name, 1024);
  WCopy(base, 1024, name);
  bool isDir = DirExistsW(full);
  if (!isDir)
    StripLastExtension(base);
  if (dir[wcslen(dir) - 1] == L'\\')
    wsprintfW(outBase, L"%s%s", dir, base);
  else
    wsprintfW(outBase, L"%s\\%s", dir, base);

  if (_wcsicmp(type, L"7z") == 0)
  {
    wsprintfW(params, L"a -t7z \"%s.7z\" \"%s\"", outBase, full);
    return Run7zG(params, NULL, false) == 0 ? 0 : 2;
  }
  if (_wcsicmp(type, L"zip") == 0)
  {
    wsprintfW(params, L"a -tzip \"%s.zip\" \"%s\"", outBase, full);
    return Run7zG(params, NULL, false) == 0 ? 0 : 2;
  }
  if (_wcsicmp(type, L"tar") == 0)
  {
    wsprintfW(params, L"a -ttar \"%s.tar\" \"%s\"", outBase, full);
    return Run7zG(params, NULL, false) == 0 ? 0 : 2;
  }
  if (_wcsicmp(type, L"targz") == 0 || _wcsicmp(type, L"xz") == 0)
  {
    bool isXz = (_wcsicmp(type, L"xz") == 0);
    if (isXz && !isDir)
    {
      wsprintfW(params, L"a -txz \"%s.xz\" \"%s\"", outBase, full);
      return Run7zG(params, NULL, false) == 0 ? 0 : 2;
    }
    // 7zG cannot build a compound tar.gz / tar.xz in one pass: create a temporary tar,
    // compress that tar, then remove the temporary file.
    wchar_t stageTar[2200], outArc[2200];
    wsprintfW(stageTar, L"%s.szstage-%lu.tar", outBase, (unsigned long)GetCurrentProcessId());
    if (isXz)
      wsprintfW(outArc, L"%s.tar.xz", outBase);
    else
      wsprintfW(outArc, L"%s.tar.gz", outBase);
    DeleteFileW(stageTar);
    wsprintfW(params, L"a -ttar \"%s\" \"%s\"", stageTar, full);
    int r = Run7zG(params, NULL, true);
    if (r != 0)
    {
      DeleteFileW(stageTar);
      return r;
    }
    wsprintfW(params, isXz ? L"a -txz \"%s\" \"%s\"" : L"a -tgzip \"%s\" \"%s\"", outArc, stageTar);
    r = Run7zG(params, NULL, true);
    DeleteFileW(stageTar);
    return r;
  }
  return 2;
}

static int CtxCompressDialog(const wchar_t *arg)
{
  wchar_t full[2048];
  if (!GetFullPathW2(arg, full, 2048))
    return 2;
  wchar_t dir[2048], name[1024], base[1024], outArc[2200], params[4096];
  SplitPathW(full, dir, 2048, name, 1024);
  WCopy(base, 1024, name);
  if (!DirExistsW(full))
    StripLastExtension(base);
  if (dir[wcslen(dir) - 1] == L'\\')
    wsprintfW(outArc, L"%s%s.7z", dir, base);
  else
    wsprintfW(outArc, L"%s\\%s.7z", dir, base);
  // -ad opens the themed Compress dialog. The first non-switch argument is the
  // archive path (prefills "压缩文件") and the second is the input item.
  wsprintfW(params, L"a -ad \"%s\" \"%s\"", outArc, full);
  return Run7zG(params, dir, false) == 0 ? 0 : 2;
}

// ---------------- UI ----------------

bool HandleCommand(unsigned cmd, HWND hwnd)
{
  if (cmd >= kCmdIconStyleBase && cmd <= kCmdIconStyleLast)
  {
    SetIconStyle((int)(cmd - kCmdIconStyleBase) + 1, true);
    return true;
  }
  if (cmd == kCmdAssocRepair)
  {
    bool ok = RegisterAssociations();
    int n = AssocActiveCount();
    int mn = ContextMenuReadyCount();
    int mt = ContextMenuTotalCount();
    wchar_t msg[640];
    if (ok)
      wsprintfW(msg, L"\u5DF2\u4FEE\u590D\u538B\u7F29\u5305\u6587\u4EF6\u5173\u8054\u548C\u53F3\u952E\u83DC\u5355\u3002\n\u5F53\u524D\u751F\u6548\uFF1A%d/%d \u79CD\u538B\u7F29\u5305\u683C\u5F0F\uFF0C\u53F3\u952E\u83DC\u5355\uFF1A%d/%d\u3002\n\u53CC\u51FB\u538B\u7F29\u5305\u5C06\u7531\u300C\u7B80\u5355\u538B\u7F29\u300D\u6253\u5F00\uFF0C\u6587\u4EF6\u56FE\u6807\u4F7F\u7528\u5F53\u524D\u56FE\u6807\u6837\u5F0F\u3002",
          n, kExtCount, mn, mt);
    else
      wsprintfW(msg, L"\u6587\u4EF6\u5173\u8054\u4E0E\u53F3\u952E\u83DC\u5355\u4FEE\u590D\u672A\u5B8C\u5168\u6210\u529F\uFF0C\u5F53\u524D\u751F\u6548\uFF1A%d/%d \u79CD\u538B\u7F29\u5305\u683C\u5F0F\u3002", n, kExtCount);
    MessageBoxW(hwnd, msg, SZ_W, MB_OK | (ok ? MB_ICONINFORMATION : MB_ICONWARNING));
    return true;
  }
  if (cmd == kCmdAssocRestore)
  {
    bool ok = RestoreAssociations();
    MessageBoxW(hwnd,
        ok ? L"\u5DF2\u79FB\u9664\u538B\u7F29\u5305\u5173\u8054\u4E0E\u53F3\u952E\u83DC\u5355\u3002"
           : L"\u79FB\u9664\u538B\u7F29\u5305\u5173\u8054\u4E0E\u53F3\u952E\u83DC\u5355\u65F6\u51FA\u73B0\u95EE\u9898\u3002",
        SZ_W, MB_OK | (ok ? MB_ICONINFORMATION : MB_ICONWARNING));
    return true;
  }
  return false;
}

static void UpdateMenuRec(HMENU hMenu)
{
  if (!hMenu)
    return;

  NovaTheme::SetMenuItemText(hMenu, 31234, L"\u4E3B\u9898\uFF1A\u77F3\u58A8\u6DF1\u8272");
  NovaTheme::SetMenuItemText(hMenu, 31235, L"\u4E3B\u9898\uFF1AWin11 \u6D45\u8272\uFF08\u9ED8\u8BA4\uFF09");

  static const wchar_t *styleLabels[kIconStyleCount] = {
    L"\u6837\u5F0F 1\uFF1A\u7ECF\u5178\u4E09\u8272\u4E66\uFF08\u7A0B\u5E8F\u56FE\u6807\uFF09",
    L"\u6837\u5F0F 2\uFF1A\u51B7\u9752\u62C9\u94FE\u538B\u7F29\u5305",
    L"\u6837\u5F0F 3\uFF1A\u7ECF\u5178 7z \u6781\u7B80",
    L"\u6837\u5F0F 4\uFF1A\u77F3\u58A8\u94F6\u4E66\u00B7\u51B7\u9752\u7ED1\u5E26"
  };
  for (int i = 0; i < kIconStyleCount; i++)
    NovaTheme::SetMenuItemText(hMenu, kCmdIconStyleBase + i, styleLabels[i]);

  NovaTheme::SetMenuItemText(hMenu, kCmdAssocRepair, L"\u4FEE\u590D\u538B\u7F29\u5305\u5173\u8054\u4E0E\u53F3\u952E\u83DC\u5355");
  NovaTheme::SetMenuItemText(hMenu, kCmdAssocRestore, L"\u79FB\u9664\u538B\u7F29\u5305\u5173\u8054\u4E0E\u53F3\u952E\u83DC\u5355");

  const int n = AssocActiveCount();
  wchar_t st[160];
  if (n == kExtCount)
    wsprintfW(st, L"\u6587\u4EF6\u5173\u8054\u72B6\u6001\uFF1A\u5DF2\u751F\u6548\uFF08%d/%d\uFF09", n, kExtCount);
  else if (n > 0)
    wsprintfW(st, L"\u6587\u4EF6\u5173\u8054\u72B6\u6001\uFF1A\u90E8\u5206\u751F\u6548\uFF08%d/%d\uFF09", n, kExtCount);
  else
    wsprintfW(st, L"\u6587\u4EF6\u5173\u8054\u72B6\u6001\uFF1A\u672A\u4FEE\u590D");
  NovaTheme::SetMenuItemText(hMenu, kCmdAssocStatus, st);
  EnableMenuItem(hMenu, kCmdAssocStatus, MF_BYCOMMAND | MF_GRAYED);

  const int mn = ContextMenuReadyCount();
  const int mt = ContextMenuTotalCount();
  wchar_t ms[160];
  if (mn == mt)
    wsprintfW(ms, L"\u53F3\u952E\u83DC\u5355\u72B6\u6001\uFF1A\u5DF2\u6CE8\u518C\uFF08%d/%d\uFF09", mn, mt);
  else if (mn > 0)
    wsprintfW(ms, L"\u53F3\u952E\u83DC\u5355\u72B6\u6001\uFF1A\u90E8\u5206\u6CE8\u518C\uFF08%d/%d\uFF09", mn, mt);
  else
    wsprintfW(ms, L"\u53F3\u952E\u83DC\u5355\u72B6\u6001\uFF1A\u672A\u6CE8\u518C");
  NovaTheme::SetMenuItemText(hMenu, kCmdContextMenuStatus, ms);
  EnableMenuItem(hMenu, kCmdContextMenuStatus, MF_BYCOMMAND | MF_GRAYED);

  if (GetMenuState(hMenu, kCmdIconStyleBase, MF_BYCOMMAND) != (UINT)-1)
  {
    int style = GetIconStyle();
    CheckMenuRadioItem(hMenu, kCmdIconStyleBase, kCmdIconStyleLast,
        kCmdIconStyleBase + (unsigned)(style - 1), MF_BYCOMMAND);
  }
  if (GetMenuState(hMenu, kCmdAssocRepair, MF_BYCOMMAND) != (UINT)-1)
  {
    bool allReady = (n == kExtCount && mn == mt);
    CheckMenuItem(hMenu, kCmdAssocRepair, MF_BYCOMMAND | (allReady ? MF_CHECKED : MF_UNCHECKED));
    CheckMenuItem(hMenu, kCmdAssocRestore, MF_BYCOMMAND | MF_UNCHECKED);
  }

  int cnt = GetMenuItemCount(hMenu);
  for (int i = 0; i < cnt; i++)
  {
    HMENU sub = GetSubMenu(hMenu, i);
    if (sub && sub != hMenu)
    {
      if (GetMenuState(sub, kCmdIconStyleBase, MF_BYCOMMAND) != (UINT)-1)
        NovaTheme::SetSubMenuTitleByItem(hMenu, kCmdIconStyleBase, L"\u538B\u7F29\u5305\u56FE\u6807\u6837\u5F0F");
      UpdateMenuRec(sub);
    }
  }
}

void UpdateMenu(HMENU hMenu)
{
  UpdateMenuRec(hMenu);
}

int ProcessCommandLine()
{
  NovaTheme::MigrateLegacySettings();
  int argc = 0;
  LPWSTR *argv = CommandLineToArgvW(GetCommandLineW(), &argc);
  if (!argv)
    return -1;
  int ret = -1;
  for (int i = 1; i < argc; i++)
  {
    const wchar_t *a = argv[i];
    if (_wcsicmp(a, L"--ctx-extract-here") == 0)
    {
      ret = (i + 1 < argc) ? CtxExtract(argv[i + 1], 0) : 2;
      break;
    }
    if (_wcsicmp(a, L"--ctx-extract-to") == 0)
    {
      ret = (i + 1 < argc) ? CtxExtract(argv[i + 1], 1) : 2;
      break;
    }
    if (_wcsicmp(a, L"--ctx-extract-dialog") == 0)
    {
      ret = (i + 1 < argc) ? CtxExtract(argv[i + 1], 2) : 2;
      break;
    }
    if (_wcsicmp(a, L"--ctx-test") == 0)
    {
      ret = (i + 1 < argc) ? CtxExtract(argv[i + 1], 3) : 2;
      break;
    }
    if (_wcsicmp(a, L"--ctx-compress-dialog") == 0)
    {
      ret = (i + 1 < argc) ? CtxCompressDialog(argv[i + 1]) : 2;
      break;
    }
    if (_wcsicmp(a, L"--ctx-compress") == 0)
    {
      ret = (i + 2 < argc) ? CtxCompress(argv[i + 1], argv[i + 2]) : 2;
      break;
    }
    if (_wcsicmp(a, L"--register-assoc") == 0)
    {
      ret = RegisterAssociations() ? 0 : 2;
      break;
    }
    if (_wcsicmp(a, L"--unregister-assoc") == 0)
    {
      ret = RestoreAssociations() ? 0 : 2;
      break;
    }
    if (_wcsicmp(a, L"--assoc-status") == 0)
    {
      ret = AssocActiveCount();
      break;
    }
    if (_wcsicmp(a, L"--icon-style") == 0)
    {
      if (i + 1 < argc)
      {
        int s = _wtoi(argv[i + 1]);
        if (s >= 1 && s <= kIconStyleCount)
        {
          SetIconStyle(s, true);
          ret = 0;
        }
        else
          ret = 2;
      }
      else
        ret = 2;
      break;
    }
    if (_wcsnicmp(a, L"--icon-style=", 13) == 0)
    {
      int s = _wtoi(a + 13);
      if (s >= 1 && s <= kIconStyleCount)
      {
        SetIconStyle(s, true);
        ret = 0;
      }
      else
        ret = 2;
      break;
    }
  }
  LocalFree(argv);
  return ret;
}

} // namespace NovaAssoc