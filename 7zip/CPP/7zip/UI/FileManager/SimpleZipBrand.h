// SimpleZipBrand.h
// Product identity shared by the SimpleZip (简单压缩) UI modules.

#ifndef ZIP7_INC_SIMPLEZIP_BRAND_H
#define ZIP7_INC_SIMPLEZIP_BRAND_H

// Display name used in UI, version resources and ProgID descriptions.
#define SZ_W L"\u7B80\u5355\u538B\u7F29"   // 简单压缩
// Executable / file names.
#define SZ_EXE_NAME L"SimpleZip.exe"
#define SZ_7ZG_NAME L"7zG.exe"
// Per-user settings root (ASCII for registry safety).
#define SZ_SETTINGS_KEY L"Software\\SimpleZip"
#define SZ_LEGACY_SETTINGS_KEY L"Software\\NovaZip"
// Owned ProgID / Applications key / RegisteredApplications value.
#define SZ_PROGID L"SimpleZip.Archive"
#define SZ_LEGACY_PROGID L"NovaZip.Archive"
#define SZ_APP_KEY L"SimpleZip.exe"
#define SZ_LEGACY_APP_KEY L"NovaZip.exe"

#endif