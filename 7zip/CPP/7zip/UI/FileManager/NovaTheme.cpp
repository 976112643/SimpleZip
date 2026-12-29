// NovaTheme.cpp
// NovaZip visual theme engine for 7zFM / 7zG (Win32 GDI, no external dependencies).
//
// Design:
//   - Two palettes: dark "graphite + cool cyan" (default) and light "clean white + cyan".
//   - Preference persisted at HKCU\Software\NovaZip : Theme = "dark" | "light".
//   - Every 7-Zip dialog (CDialog / CModalDialog) is hooked through DialogProcedure()
//     (see CPP/Windows/Control/Dialog.cpp, Z7_NOVA_THEME). Controls are re-painted by
//     window subclasses or by WM_CTLCOLOR* / WM_DRAWITEM replies from this module.
//   - The 7zFM main window, panels, menu bar / popup menus, toolbar, list view, header
//     and status bar are hooked from FM.cpp, MyLoadMenu.cpp, Panel.cpp, PanelListNotify.cpp.

#include "StdAfx.h"

#include <windows.h>
#include <commctrl.h>
#include <stdio.h>
#include <string.h>

#include "NovaTheme.h"
#include "SimpleZipBrand.h"
#pragma warning(disable: 4996)


using namespace NovaTheme;

// ---------------------------------------------------------------------------
// Palettes & persistent state
// ---------------------------------------------------------------------------

static const Palette kDark =
{
  /* bg            */ RGB(0x20, 0x20, 0x20),
  /* surface       */ RGB(0x2B, 0x2B, 0x2B),
  /* panel         */ RGB(0x2B, 0x2B, 0x2B),
  /* header        */ RGB(0x32, 0x32, 0x32),
  /* border        */ RGB(0x3D, 0x3D, 0x3D),
  /* borderLight   */ RGB(0x4A, 0x4A, 0x4A),
  /* text          */ RGB(0xF2, 0xF2, 0xF2),
  /* dim           */ RGB(0xB0, 0xB0, 0xB0),
  /* disabled      */ RGB(0x78, 0x78, 0x78),
  /* accent        */ RGB(0x0E, 0xA5, 0xE9),
  /* accentLo      */ RGB(0x08, 0x91, 0xB2),
  /* accentHi      */ RGB(0x38, 0xBD, 0xF8),
  /* accentText    */ RGB(0xFF, 0xFF, 0xFF),
  /* selBg         */ RGB(0x0C, 0x4A, 0x6E),
  /* selText       */ RGB(0xF0, 0xF9, 0xFF),
  /* hoverBg       */ RGB(0x38, 0x38, 0x38),
  /* btnFace       */ RGB(0x32, 0x32, 0x32),
  /* btnHover      */ RGB(0x3D, 0x3D, 0x3D),
  /* btnPress      */ RGB(0x2A, 0x2A, 0x2A),
  /* btnBorder     */ RGB(0x4D, 0x4D, 0x4D),
  /* progressBg    */ RGB(0x3A, 0x3A, 0x3A),
  /* progressBorder*/ RGB(0x45, 0x45, 0x45),
  /* menuBg        */ RGB(0x2B, 0x2B, 0x2B),
  /* menuHover     */ RGB(0x3A, 0x3A, 0x3A),
  /* menuBorder    */ RGB(0x45, 0x45, 0x45),
  /* scrollTrack   */ RGB(0x2B, 0x2B, 0x2B),
  /* scrollThumb   */ RGB(0x6A, 0x6A, 0x6A),
};

static const Palette kLight =
{
  /* bg            */ RGB(0xF3, 0xF3, 0xF3),
  /* surface       */ RGB(0xFF, 0xFF, 0xFF),
  /* panel         */ RGB(0xFF, 0xFF, 0xFF),
  /* header        */ RGB(0xFA, 0xFA, 0xFA),
  /* border        */ RGB(0xE5, 0xE5, 0xE5),
  /* borderLight   */ RGB(0xE0, 0xE0, 0xE0),
  /* text          */ RGB(0x1F, 0x1F, 0x1F),
  /* dim           */ RGB(0x60, 0x60, 0x60),
  /* disabled      */ RGB(0xA6, 0xA6, 0xA6),
  /* accent        */ RGB(0x08, 0x91, 0xB2),
  /* accentLo      */ RGB(0x0E, 0x74, 0x90),
  /* accentHi      */ RGB(0x0E, 0xA5, 0xE9),
  /* accentText    */ RGB(0xFF, 0xFF, 0xFF),
  /* selBg         */ RGB(0xE0, 0xF2, 0xFE),
  /* selText       */ RGB(0x07, 0x59, 0x85),
  /* hoverBg       */ RGB(0xF5, 0xF5, 0xF5),
  /* btnFace       */ RGB(0xFF, 0xFF, 0xFF),
  /* btnHover      */ RGB(0xF5, 0xF5, 0xF5),
  /* btnPress      */ RGB(0xEB, 0xEB, 0xEB),
  /* btnBorder     */ RGB(0xD4, 0xD4, 0xD4),
  /* progressBg    */ RGB(0xE5, 0xE5, 0xE5),
  /* progressBorder*/ RGB(0xDD, 0xDD, 0xDD),
  /* menuBg        */ RGB(0xFF, 0xFF, 0xFF),
  /* menuHover     */ RGB(0xF2, 0xF2, 0xF2),
  /* menuBorder    */ RGB(0xE0, 0xE0, 0xE0),
  /* scrollTrack   */ RGB(0xF3, 0xF3, 0xF3),
  /* scrollThumb   */ RGB(0xC6, 0xC6, 0xC6),
};

static bool g_Dark = false;  // NovaZip: default theme is Clean Light
static bool g_Loaded = false;

static HBRUSH g_brBg = NULL;
static HBRUSH g_brSurface = NULL;
static HBRUSH g_brPanel = NULL;
static HBRUSH g_brBtnFace = NULL;
static HBRUSH g_brAccent = NULL;

static void RebuildBrushes()
{
  const Palette &P = Pal();
  HBRUSH *all[5] = { &g_brBg, &g_brSurface, &g_brPanel, &g_brBtnFace, &g_brAccent };
  COLORREF cols[5] = { P.bg, P.surface, P.panel, P.btnFace, P.accent };
  for (int i = 0; i < 5; i++)
  {
    if (*all[i])
      DeleteObject(*all[i]);
    *all[i] = CreateSolidBrush(cols[i]);
  }
}

static bool g_Migrated = false;

static bool RegValueExistsRaw(const wchar_t *sub, const wchar_t *name)
{
  HKEY k;
  if (RegOpenKeyExW(HKEY_CURRENT_USER, sub, 0, KEY_READ, &k) != ERROR_SUCCESS)
    return false;
  LONG r = RegQueryValueExW(k, name, NULL, NULL, NULL, NULL);
  RegCloseKey(k);
  return r == ERROR_SUCCESS;
}

// Copies a registry value (REG_SZ / REG_DWORD) if the destination value is missing.
static bool CopyValueIfMissing(const wchar_t *srcSub, const wchar_t *srcName,
    const wchar_t *dstSub, const wchar_t *dstName)
{
  if (RegValueExistsRaw(dstSub, dstName))
    return false;
  HKEY sk;
  if (RegOpenKeyExW(HKEY_CURRENT_USER, srcSub, 0, KEY_READ, &sk) != ERROR_SUCCESS)
    return false;
  BYTE buf[2048];
  DWORD type = 0;
  DWORD cb = sizeof(buf);
  LONG r = RegQueryValueExW(sk, srcName, NULL, &type, buf, &cb);
  RegCloseKey(sk);
  if (r != ERROR_SUCCESS || (type != REG_SZ && type != REG_DWORD))
    return false;
  HKEY dk;
  if (RegCreateKeyExW(HKEY_CURRENT_USER, dstSub, 0, NULL, 0, KEY_WRITE, NULL, &dk, NULL) != ERROR_SUCCESS)
    return false;
  r = RegSetValueExW(dk, dstName, 0, type, buf, cb);
  RegCloseKey(dk);
  return r == ERROR_SUCCESS;
}

namespace NovaTheme
{
  void MigrateLegacySettings()
  {
    if (g_Migrated)
      return;
    g_Migrated = true;

    // Theme / IconStyle / Lang from the legacy NovaZip settings root.
    CopyValueIfMissing(SZ_LEGACY_SETTINGS_KEY, L"Theme", SZ_SETTINGS_KEY, L"Theme");
    CopyValueIfMissing(SZ_LEGACY_SETTINGS_KEY, L"IconStyle", SZ_SETTINGS_KEY, L"IconStyle");
    CopyValueIfMissing(SZ_LEGACY_SETTINGS_KEY, L"Lang", SZ_SETTINGS_KEY, L"Lang");

    // Also accept the stock 7-Zip per-user language value (previously used for zh-cn).
    if (!RegValueExistsRaw(SZ_SETTINGS_KEY, L"Lang"))
    {
      if (CopyValueIfMissing(L"Software\\7-Zip", L"Lang", SZ_SETTINGS_KEY, L"Lang"))
      {
        HKEY k;
        if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\7-Zip", 0, KEY_READ, &k) == ERROR_SUCCESS)
        {
          wchar_t v[32];
          DWORD cb = sizeof(v);
          DWORD type = 0;
          if (RegQueryValueExW(k, L"Lang", NULL, &type, (LPBYTE)v, &cb) == ERROR_SUCCESS
              && type == REG_SZ && _wcsicmp(v, L"zh-cn") == 0)
          {
            RegCloseKey(k);
            if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\7-Zip", 0, KEY_SET_VALUE, &k) == ERROR_SUCCESS)
            {
              RegDeleteValueW(k, L"Lang");
              RegCloseKey(k);
            }
          }
          else
            RegCloseKey(k);
        }
      }
    }
  }
}

static void LoadTheme()
{
  if (g_Loaded)
    return;
  g_Loaded = true;
  NovaTheme::MigrateLegacySettings();
  HKEY key;
  if (RegOpenKeyExW(HKEY_CURRENT_USER, SZ_SETTINGS_KEY, 0, KEY_READ, &key) == ERROR_SUCCESS)
  {
    wchar_t buf[32];
    DWORD sz = sizeof(buf);
    DWORD type = 0;
    if (RegQueryValueExW(key, L"Theme", NULL, &type, (LPBYTE)buf, &sz) == ERROR_SUCCESS && type == REG_SZ)
    {
      buf[31] = 0;
      if (_wcsicmp(buf, L"light") == 0)
        g_Dark = false;
      else if (_wcsicmp(buf, L"dark") == 0)
        g_Dark = true;
    }
    RegCloseKey(key);
  }
  RebuildBrushes();
}

namespace NovaTheme
{
  bool IsDark()
  {
    LoadTheme();
    return g_Dark;
  }

  const Palette& Pal()
  {
    LoadTheme();
    return g_Dark ? kDark : kLight;
  }

  void SetDark(bool dark)
  {
    LoadTheme();
    if (g_Dark == dark)
      return;
    g_Dark = dark;
    RebuildBrushes();
    HKEY key;
    if (RegCreateKeyExW(HKEY_CURRENT_USER, SZ_SETTINGS_KEY, 0, NULL, 0, KEY_WRITE, NULL, &key, NULL) == ERROR_SUCCESS)
    {
      const wchar_t *s = g_Dark ? L"dark" : L"light";
      RegSetValueExW(key, L"Theme", 0, REG_SZ, (const BYTE*)s, (DWORD)((wcslen(s) + 1) * sizeof(wchar_t)));
      RegCloseKey(key);
    }
  }

  void Toggle()
  {
    SetDark(!IsDark());
  }
}

// ---------------------------------------------------------------------------
// Small helpers
// ---------------------------------------------------------------------------

static int GetDpi(HWND hwnd)
{
  typedef UINT (WINAPI *FnGetDpiForWindow)(HWND);
  static FnGetDpiForWindow fn = (FnGetDpiForWindow)0;
  static bool tried = false;
  if (!tried)
  {
    tried = true;
    HMODULE mod = GetModuleHandleW(L"user32.dll");
    if (mod)
      fn = Z7_GET_PROC_ADDRESS(FnGetDpiForWindow, mod, "GetDpiForWindow");
  }
  int dpi = 0;
  if (fn && hwnd)
    dpi = (int)fn(hwnd);
  if (dpi <= 0)
  {
    HDC dc = GetDC(NULL);
    if (dc)
    {
      dpi = GetDeviceCaps(dc, LOGPIXELSX);
      ReleaseDC(NULL, dc);
    }
  }
  if (dpi <= 0)
    dpi = 96;
  return dpi;
}

static inline int SX(HWND hwnd, int v)
{
  return MulDiv(v, GetDpi(hwnd), 96);
}

static inline COLORREF Blend(COLORREF a, COLORREF b, int t) // t in 0..255
{
  int r = GetRValue(a) + ((GetRValue(b) - (int)GetRValue(a)) * t) / 255;
  int g = GetGValue(a) + ((GetGValue(b) - (int)GetGValue(a)) * t) / 255;
  int bl = GetBValue(a) + ((GetBValue(b) - (int)GetBValue(a)) * t) / 255;
  if (r < 0) r = 0; if (r > 255) r = 255;
  if (g < 0) g = 0; if (g > 255) g = 255;
  if (bl < 0) bl = 0; if (bl > 255) bl = 255;
  return RGB((BYTE)r, (BYTE)g, (BYTE)bl);
}

static bool GetClassNameIs(HWND hwnd, const wchar_t *name)
{
  wchar_t buf[64];
  buf[0] = 0;
  GetClassNameW(hwnd, buf, 64);
  return _wcsicmp(buf, name) == 0;
}

// Fill a rectangle with a solid color (uses DC_BRUSH so no GDI object churn).
static void FillSolid(HDC dc, const RECT *rc, COLORREF c)
{
  HGDIOBJ old = SelectObject(dc, GetStockObject(DC_BRUSH));
  SetDCBrushColor(dc, c);
  HGDIOBJ oldPen = SelectObject(dc, GetStockObject(NULL_PEN));
  Rectangle(dc, rc->left, rc->top, rc->right, rc->bottom);
  SelectObject(dc, oldPen);
  SelectObject(dc, old);
}

// Rounded-rect vertical gradient fill.
static void FillRoundGradient(HDC dc, const RECT &rc, int radius, COLORREF top, COLORREF bottom)
{
  if (rc.right <= rc.left || rc.bottom <= rc.top)
    return;
  int w = rc.right - rc.left;
  int h = rc.bottom - rc.top;
  HRGN rgn = CreateRoundRectRgn(rc.left, rc.top, rc.right + 1, rc.bottom + 1, radius * 2, radius * 2);
  int saved = SaveDC(dc);
  if (rgn)
    ExtSelectClipRgn(dc, rgn, RGN_AND);
  if (h <= 1 || top == bottom)
  {
    HBRUSH br = CreateSolidBrush(top);
    FillRect(dc, &rc, br);
    DeleteObject(br);
  }
  else
  {
    for (int i = 0; i < h; i++)
    {
      COLORREF c = Blend(top, bottom, i * 255 / (h - 1));
      HBRUSH br = CreateSolidBrush(c);
      RECT line;
      line.left = rc.left; line.top = rc.top + i; line.right = rc.right; line.bottom = rc.top + i + 1;
      FillRect(dc, &line, br);
      DeleteObject(br);
    }
  }
  RestoreDC(dc, saved);
  if (rgn)
    DeleteObject(rgn);
  (void)w;
}

static void StrokeRoundRect(HDC dc, const RECT &rc, int radius, COLORREF border, int width)
{
  HPEN pen = CreatePen(PS_SOLID, width, border);
  HGDIOBJ oldPen = SelectObject(dc, pen);
  HGDIOBJ old = SelectObject(dc, GetStockObject(NULL_BRUSH));
  RoundRect(dc, rc.left, rc.top, rc.right, rc.bottom, radius * 2, radius * 2);
  SelectObject(dc, old);
  SelectObject(dc, oldPen);
  DeleteObject(pen);
}

static void FillRound(HDC dc, const RECT &rc, int radius, COLORREF c)
{
  FillRoundGradient(dc, rc, radius, c, c);
}

static HFONT GetCtrlFont(HWND hwnd)
{
  HFONT f = (HFONT)SendMessageW(hwnd, WM_GETFONT, 0, 0);
  if (!f)
    f = (HFONT)GetStockObject(DEFAULT_GUI_FONT);
  return f;
}

// Draw text with given color (no GDI leaks).
static void DrawTextColor(HDC dc, const wchar_t *text, const RECT &rc, COLORREF color, UINT flags)
{
  SetTextColor(dc, color);
  SetBkMode(dc, TRANSPARENT);
  DrawTextW(dc, text, -1, (LPRECT)&rc, flags);
}

// Copies control caption into buf with '&' accelerators stripped.
static void GetCaptionNoAmp(HWND hwnd, wchar_t *buf, int cap)
{
  buf[0] = 0;
  GetWindowTextW(hwnd, buf, cap);
  wchar_t *d = buf;
  for (const wchar_t *s = buf; *s && d < buf + cap - 1; s++)
  {
    if (*s == L'&')
    {
      if (s[1] == L'&')
      {
        *d++ = L'&';
        s++;
      }
      continue;
    }
    *d++ = *s;
  }
  *d = 0;
}

// ---------------------------------------------------------------------------
// Owner-draw menu data & drawing
// ---------------------------------------------------------------------------

struct NovaMenuData
{
  bool top;
  bool submenu;
  wchar_t *text;
};

static NovaMenuData* NewMenuData(const wchar_t *s, bool top, bool submenu)
{
  NovaMenuData *d = (NovaMenuData*)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, sizeof(NovaMenuData));
  if (!d)
    return NULL;
  d->top = top;
  d->submenu = submenu;
  size_t n = wcslen(s);
  d->text = (wchar_t*)HeapAlloc(GetProcessHeap(), 0, (n + 1) * sizeof(wchar_t));
  if (d->text)
    memcpy(d->text, s, (n + 1) * sizeof(wchar_t));
  return d;
}

static void MenuToNative(HMENU hMenu)
{
  int n = GetMenuItemCount(hMenu);
  for (int i = 0; i < n; i++)
  {
    MENUITEMINFOW mii;
    ZeroMemory(&mii, sizeof(mii));
    mii.cbSize = sizeof(mii);
    mii.fMask = MIIM_FTYPE | MIIM_DATA | MIIM_STATE | MIIM_ID;
    if (!GetMenuItemInfoW(hMenu, i, TRUE, &mii))
      continue;
    if (!(mii.fType & MFT_OWNERDRAW) || !mii.dwItemData)
      continue;
    NovaMenuData *d = (NovaMenuData*)mii.dwItemData;
    MENUITEMINFOW ni;
    ZeroMemory(&ni, sizeof(ni));
    ni.cbSize = sizeof(ni);
    ni.fMask = MIIM_FTYPE | MIIM_STRING | MIIM_STATE | MIIM_ID;
    ni.fType = MFT_STRING;
    ni.fState = mii.fState;
    ni.wID = mii.wID;
    ni.dwTypeData = d->text;
    ni.cch = d->text ? (UINT)wcslen(d->text) : 0;
    SetMenuItemInfoW(hMenu, i, TRUE, &ni);
  }
}

static void MenuToOwnerDraw(HMENU hMenu, bool top)
{
  int n = GetMenuItemCount(hMenu);
  for (int i = 0; i < n; i++)
  {
    wchar_t buf[512];
    buf[0] = 0;
    MENUITEMINFOW mii;
    ZeroMemory(&mii, sizeof(mii));
    mii.cbSize = sizeof(mii);
    mii.fMask = MIIM_FTYPE | MIIM_STRING | MIIM_SUBMENU | MIIM_STATE | MIIM_ID;
    mii.dwTypeData = buf;
    mii.cch = 511;
    if (!GetMenuItemInfoW(hMenu, i, TRUE, &mii))
      continue;
    if (mii.fType & MFT_SEPARATOR)
      continue;
    if (mii.fType & MFT_OWNERDRAW)
      continue;
    NovaMenuData *d = NewMenuData(buf, top, mii.hSubMenu != NULL);
    if (!d)
      continue;
    MENUITEMINFOW si;
    ZeroMemory(&si, sizeof(si));
    si.cbSize = sizeof(si);
    si.fMask = MIIM_FTYPE | MIIM_DATA;
    si.fType = MFT_OWNERDRAW;
    si.dwItemData = (ULONG_PTR)d;
    SetMenuItemInfoW(hMenu, i, TRUE, &si);
  }
}

static void ConvertMenuRecursive(HMENU hMenu, bool top)
{
  if (!hMenu)
    return;
  MenuToOwnerDraw(hMenu, top);
  int n = GetMenuItemCount(hMenu);
  for (int i = 0; i < n; i++)
  {
    HMENU sub = GetSubMenu(hMenu, i);
    if (sub)
      ConvertMenuRecursive(sub, false);
  }
}

static HFONT g_MenuFont = NULL;

static HFONT GetMenuFont()
{
  if (g_MenuFont)
    return g_MenuFont;
  NONCLIENTMETRICSW ncm;
  ZeroMemory(&ncm, sizeof(ncm));
  ncm.cbSize = sizeof(ncm);
  LOGFONTW lf;
  ZeroMemory(&lf, sizeof(lf));
  if (SystemParametersInfoW(SPI_GETNONCLIENTMETRICS, sizeof(ncm), &ncm, 0))
    lf = ncm.lfMenuFont;
  else
  {
    lf.lfHeight = -MulDiv(9, GetDpi(NULL), 72);
    lf.lfWeight = FW_NORMAL;
  }
  lf.lfQuality = CLEARTYPE_QUALITY;
  lf.lfHeight = -MulDiv(9, GetDpi(NULL), 72);
  wcscpy(lf.lfFaceName, L"Microsoft YaHei UI");
  g_MenuFont = CreateFontIndirectW(&lf);
  return g_MenuFont;
}

// returns: 0 = not ours, 1 = drawn popup item, 2 = drawn top-level menu bar item
static int DrawMenuData(HDC dc, const RECT &rc, UINT state, NovaMenuData *d)
{
  if (!d)
    return 0;
  const Palette &P = Pal();
  int dpi = GetDpi(NULL);
  auto sx = [dpi](int v) -> int { return MulDiv(v, dpi, 96); };
  bool disabled = (state & ODS_DISABLED) != 0;
  bool selected = (state & (ODS_SELECTED | ODS_HOTLIGHT)) != 0;
  bool checked = (state & ODS_CHECKED) != 0;
  RECT r = rc;

  HFONT font = GetMenuFont();
  HGDIOBJ oldFont = SelectObject(dc, font);

  if (d->top)
  {
    // Windows 11 menu bar: clean white strip, rounded pill hover, cyan text.
    FillSolid(dc, &r, P.panel);
    if (selected && !disabled)
    {
      RECT pill = r;
      InflateRect(&pill, -sx(2), -sx(4));
      FillRound(dc, pill, sx(6), P.menuHover);
    }
    COLORREF tc = disabled ? P.disabled : (selected ? P.accent : P.text);
    if (d->text)
    {
      wchar_t buf2[512];
      wcsncpy(buf2, d->text, 511);
      buf2[511] = 0;
      for (wchar_t *s = buf2; *s; s++)
        if (*s == L'&')
          memmove(s, s + 1, (wcslen(s)) * sizeof(wchar_t));
      RECT tr = r;
      DrawTextColor(dc, buf2, tr, tc, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
    }
    SelectObject(dc, oldFont);
    return 2;
  }

  // popup item: Fluent rounded hover rows with subtle cyan accent text.
  FillSolid(dc, &r, P.menuBg);
  if (selected && !disabled)
  {
    RECT pill = r;
    InflateRect(&pill, -sx(3), -sx(1));
    FillRound(dc, pill, sx(6), P.menuHover);
  }
  int leftPad = sx(26);
  if (checked)
  {
    // small cyan check mark
    HPEN pen = CreatePen(PS_SOLID, sx(2), disabled ? P.disabled : P.accent);
    HGDIOBJ op = SelectObject(dc, pen);
    int cx = sx(13);
    int cy = (r.top + r.bottom) / 2;
    POINT p[3];
    p[0].x = cx - sx(4); p[0].y = cy;
    p[1].x = cx - sx(1); p[1].y = cy + sx(3);
    p[2].x = cx + sx(5); p[2].y = cy - sx(4);
    Polyline(dc, p, 3);
    SelectObject(dc, op);
    DeleteObject(pen);
  }
  if (d->text)
  {
    const wchar_t *text = d->text;
    const wchar_t *tab = wcschr(text, L'\t');
    wchar_t label[512];
    size_t len = tab ? (size_t)(tab - text) : wcslen(text);
    if (len > 511) len = 511;
    memcpy(label, text, len * sizeof(wchar_t));
    label[len] = 0;
    // strip '&'
    wchar_t *w = label;
    for (const wchar_t *s = label; *s; s++)
    {
      if (*s == L'&')
      {
        if (s[1] == L'&') { *w++ = L'&'; s++; }
        continue;
      }
      *w++ = *s;
    }
    *w = 0;
    COLORREF tc = disabled ? P.disabled : P.text;
    RECT tr = r;
    tr.left = r.left + leftPad;
    if (tab)
      tr.right -= sx(56);
    DrawTextColor(dc, label, tr, tc, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
    if (tab)
    {
      RECT sr = r;
      sr.right -= sx(14);
      DrawTextColor(dc, tab + 1, sr, disabled ? P.disabled : P.dim, DT_RIGHT | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
    }
  }
  if (d->submenu)
  {
    // right chevron for submenu entries
    HPEN pen = CreatePen(PS_SOLID, sx(2), disabled ? P.disabled : P.dim);
    HGDIOBJ op = SelectObject(dc, pen);
    int ax = r.right - sx(16);
    int ay = (r.top + r.bottom) / 2;
    POINT p[3];
    p[0].x = ax - sx(2); p[0].y = ay - sx(5);
    p[1].x = ax + sx(3); p[1].y = ay;
    p[2].x = ax - sx(2); p[2].y = ay + sx(5);
    Polyline(dc, p, 3);
    SelectObject(dc, op);
    DeleteObject(pen);
  }
  SelectObject(dc, oldFont);
  return 1;
}

static bool ThemeMeasureItem(MEASUREITEMSTRUCT *mis, LRESULT *result)
{
  if (!mis)
    return false;
  if (mis->CtlType == ODT_MENU)
  {
    NovaMenuData *d = (NovaMenuData*)mis->itemData;
    if (!d)
      return false;
    int dpi = GetDpi(NULL);
    auto sx = [dpi](int v) -> int { return MulDiv(v, dpi, 96); };
    HDC dc = GetDC(NULL);
    HFONT font = GetMenuFont();
    HGDIOBJ oldFont = SelectObject(dc, font);
    TEXTMETRICW tm;
    GetTextMetricsW(dc, &tm);
    int textW = 0;
    if (d->text)
    {
      wchar_t tmp[512];
      wcsncpy(tmp, d->text, 511);
      tmp[511] = 0;
      wchar_t *tab = wcschr(tmp, L'\t');
      if (tab) *tab = 0;
      SIZE sz;
      if (GetTextExtentPoint32W(dc, tmp, (int)wcslen(tmp), &sz))
        textW = sz.cx;
    }
    SelectObject(dc, oldFont);
    ReleaseDC(NULL, dc);
    if (d->top)
    {
      mis->itemWidth = (UINT)(textW + sx(24));
      mis->itemHeight = (UINT)(tm.tmHeight + sx(12));
    }
    else
    {
      mis->itemWidth = (UINT)(sx(26) + textW + sx(56));
      mis->itemHeight = (UINT)(tm.tmHeight + sx(10));
    }
    *result = TRUE;
    return true;
  }
  return false;
}

static bool ThemeDrawItem(DRAWITEMSTRUCT *dis, LRESULT *result)
{
  if (!dis)
    return false;
  if (dis->CtlType == ODT_MENU)
  {
    NovaMenuData *d = (NovaMenuData*)dis->itemData;
    if (!d)
      return false;
    DrawMenuData(dis->hDC, dis->rcItem, dis->itemState, d);
    *result = TRUE;
    return true;
  }
  if (dis->CtlType == ODT_COMBOBOX)
  {
    // ownerdraw combo item (list + closed field)
    HWND combo = dis->hwndItem;
    if (!combo)
      return false;
    const Palette &P = Pal();
    HDC dc = dis->hDC;
    RECT r = dis->rcItem;
    bool disabled = (dis->itemState & ODS_DISABLED) != 0;
    bool selected = (dis->itemState & ODS_SELECTED) != 0;
    bool comboEdit = (dis->itemState & ODS_COMBOBOXEDIT) != 0;
    COLORREF bg = P.surface;
    COLORREF tc = disabled ? P.disabled : P.text;
    if (selected && !comboEdit)
    {
      bg = P.selBg;
      tc = disabled ? P.disabled : P.selText;
    }
    else if (selected && comboEdit)
    {
      bg = P.surface;
      tc = disabled ? P.disabled : P.text;
    }
    FillSolid(dc, &r, bg);
    wchar_t buf[512];
    buf[0] = 0;
    LRESULT len = SendMessageW(combo, CB_GETLBTEXTLEN, (WPARAM)dis->itemID, 0);
    if (len > 0 && len < 500)
    {
      LRESULT got = SendMessageW(combo, CB_GETLBTEXT, (WPARAM)dis->itemID, (LPARAM)buf);
      if (got == CB_ERR)
        buf[0] = 0;
    }
    if (buf[0])
    {
      HFONT font = GetCtrlFont(combo);
      HGDIOBJ oldFont = SelectObject(dc, font);
      RECT tr = r;
      tr.left += SX(combo, 6);
      tr.right -= SX(combo, 4);
      DrawTextColor(dc, buf, tr, tc, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS | DT_NOPREFIX);
      SelectObject(dc, oldFont);
    }
    *result = TRUE;
    return true;
  }
  return false;
}

// menu command posted to the window that tracks popup menu, to restore text before 7-Zip reads items
namespace NovaTheme
{
  void MenuBeforeActivate(HMENU hMenu) { MenuToNative(hMenu); }
  void MenuAfterActivate(HMENU hMenu) { MenuToOwnerDraw(hMenu, false); }

  void OnMenuChanged(HWND hwnd)
  {
    HMENU m = GetMenu(hwnd);
    if (!m)
      return;
    MenuToOwnerDraw(m, true);
    UpdateThemeMenu(m);
  }
  bool HandleThemeCommand(unsigned cmd)
  {
    if (cmd == kCmdThemeDark)
    {
      SetDark(true);
      return true;
    }
    if (cmd == kCmdThemeLight)
    {
      SetDark(false);
      return true;
    }
    if (cmd == kCmdToggleTheme)
    {
      Toggle();
      return true;
    }
    return false;
  }

  void UpdateThemeMenu(HMENU hMenu)
  {
    if (!hMenu)
      return;
    const UINT id = IsDark() ? kCmdThemeDark : kCmdThemeLight;
    if (GetMenuState(hMenu, kCmdThemeDark, MF_BYCOMMAND) == (UINT)-1)
      return;
    if (GetMenuState(hMenu, kCmdThemeLight, MF_BYCOMMAND) == (UINT)-1)
      return;
    CheckMenuRadioItem(hMenu, kCmdThemeDark, kCmdThemeLight, id, MF_BYCOMMAND);
  }

  // Updates the caption of the popup item in hMenu whose submenu contains childId.
  void SetSubMenuTitleByItem(HMENU hMenu, UINT childId, const wchar_t *text)
  {
    if (!hMenu || !text)
      return;
    int n = GetMenuItemCount(hMenu);
    for (int i = 0; i < n; i++)
    {
      HMENU sub = GetSubMenu(hMenu, i);
      if (!sub)
        continue;
      if (GetMenuState(sub, childId, MF_BYCOMMAND) == (UINT)-1)
        continue;
      MENUITEMINFOW mii;
      ZeroMemory(&mii, sizeof(mii));
      mii.cbSize = sizeof(mii);
      wchar_t buf[512];
      buf[0] = 0;
      mii.fMask = MIIM_FTYPE | MIIM_DATA | MIIM_STRING;
      mii.dwTypeData = buf;
      mii.cch = 511;
      if (!GetMenuItemInfoW(hMenu, i, TRUE, &mii))
        continue;
      const size_t len = wcslen(text);
      if ((mii.fType & MFT_OWNERDRAW) && mii.dwItemData)
      {
        NovaMenuData *d = (NovaMenuData*)mii.dwItemData;
        wchar_t *nt = (wchar_t*)HeapAlloc(GetProcessHeap(), 0, (len + 1) * sizeof(wchar_t));
        if (nt)
        {
          memcpy(nt, text, (len + 1) * sizeof(wchar_t));
          if (d->text)
            HeapFree(GetProcessHeap(), 0, d->text);
          d->text = nt;
        }
      }
      MENUITEMINFOW si;
      ZeroMemory(&si, sizeof(si));
      si.cbSize = sizeof(si);
      si.fMask = MIIM_STRING;
      si.dwTypeData = (LPWSTR)text;
      si.cch = (UINT)len;
      SetMenuItemInfoW(hMenu, i, TRUE, &si);
    }
  }

  // Updates the cached ownerdraw text (or the native menu string), used for status lines
  void SetMenuItemText(HMENU hMenu, UINT id, const wchar_t *text)
  {
    if (!hMenu || !text)
      return;
    int n = GetMenuItemCount(hMenu);
    int pos = -1;
    for (int i = 0; i < n; i++)
    {
      MENUITEMINFOW q;
      ZeroMemory(&q, sizeof(q));
      q.cbSize = sizeof(q);
      q.fMask = MIIM_ID;
      if (GetMenuItemInfoW(hMenu, i, TRUE, &q) && q.wID == id)
      {
        pos = i;
        break;
      }
    }
    if (pos < 0)
      return;
    MENUITEMINFOW mii;
    ZeroMemory(&mii, sizeof(mii));
    mii.cbSize = sizeof(mii);
    wchar_t buf[512];
    buf[0] = 0;
    mii.fMask = MIIM_FTYPE | MIIM_DATA | MIIM_STRING;
    mii.dwTypeData = buf;
    mii.cch = 511;
    if (!GetMenuItemInfoW(hMenu, pos, TRUE, &mii))
      return;
    const size_t len = wcslen(text);
    if ((mii.fType & MFT_OWNERDRAW) && mii.dwItemData)
    {
      NovaMenuData *d = (NovaMenuData*)mii.dwItemData;
      wchar_t *nt = (wchar_t*)HeapAlloc(GetProcessHeap(), 0, (len + 1) * sizeof(wchar_t));
      if (nt)
      {
        memcpy(nt, text, (len + 1) * sizeof(wchar_t));
        if (d->text)
          HeapFree(GetProcessHeap(), 0, d->text);
        d->text = nt;
      }
    }
    // Keep the native menu string in sync as well (used by MenuToNative / accessibility / inspection).
    {
      MENUITEMINFOW si;
      ZeroMemory(&si, sizeof(si));
      si.cbSize = sizeof(si);
      si.fMask = MIIM_STRING;
      si.dwTypeData = (LPWSTR)text;
      si.cch = (UINT)len;
      SetMenuItemInfoW(hMenu, pos, TRUE, &si);
    }
  }
}

extern "C" int NovaTheme_TrackPopupMenu(HMENU hMenu, UINT flags, int x, int y, HWND hwnd)
{
  if (!hMenu)
    return 0;
  if (IsDark() || true)
    ConvertMenuRecursive(hMenu, false);
  return (int)::TrackPopupMenuEx(hMenu, flags, x, y, hwnd, NULL);
}

// ---------------------------------------------------------------------------
// Control subclasses: buttons
// ---------------------------------------------------------------------------

static const wchar_t *kPropHot = L"NovaHot";
static const wchar_t *kPropTrack = L"NovaTrack";
static const wchar_t *kPropHoverIdx = L"NovaHoverIdx";

static bool IsHot(HWND h)
{
  return GetPropW(h, kPropHot) != NULL;
}
static void SetHot(HWND h, bool hot)
{
  SetPropW(h, kPropHot, hot ? (HANDLE)1 : NULL);
}

static void PaintPushButton(HWND hwnd, HDC dc, const RECT &rc, bool primary)
{
  const Palette &P = Pal();
  int dpi = GetDpi(hwnd);
  auto sx = [dpi](int v) -> int { return MulDiv(v, dpi, 96); };
  bool enabled = IsWindowEnabled(hwnd) != FALSE;
  bool pushed = (SendMessageW(hwnd, BM_GETSTATE, 0, 0) & BST_PUSHED) != 0;
  bool focused = GetFocus() == hwnd;
  bool hot = IsHot(hwnd) && enabled;
  RECT r = rc;
  InflateRect(&r, -sx(1), -sx(1));
  int radius = sx(8);
  COLORREF fill, border, tc;
  if (primary && enabled)
  {
    // Windows 11 accent button: solid cool cyan, subtle hover lighten.
    if (pushed)
      fill = P.accentLo;
    else if (hot)
      fill = Blend(P.accent, P.accentHi, 55);
    else
      fill = P.accent;
    border = fill;
    tc = P.accentText;
  }
  else
  {
    if (!enabled)
    {
      fill = P.bg;
      border = P.border;
      tc = P.disabled;
    }
    else if (pushed)
    {
      fill = P.btnPress;
      border = P.btnBorder;
      tc = P.text;
    }
    else if (hot)
    {
      fill = P.btnHover;
      border = Blend(P.accent, P.btnBorder, 35);
      tc = P.text;
    }
    else
    {
      fill = P.btnFace;
      border = P.btnBorder;
      tc = P.text;
    }
  }
  FillRound(dc, r, radius, fill);
  StrokeRoundRect(dc, r, radius, border, 1);
  wchar_t text[256];
  GetCaptionNoAmp(hwnd, text, 256);
  HFONT font = GetCtrlFont(hwnd);
  HGDIOBJ oldFont = SelectObject(dc, font);
  RECT tr = r;
  if (pushed)
    OffsetRect(&tr, 0, sx(1));
  DrawTextColor(dc, text, tr, tc, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS | DT_NOPREFIX);
  if (focused && !primary)
  {
    RECT fr = r;
    InflateRect(&fr, -sx(2), -sx(2));
    StrokeRoundRect(dc, fr, radius > sx(2) ? radius - sx(2) : 2, P.accent, 1);
  }
  SelectObject(dc, oldFont);
}

static void PaintCheckOrRadio(HWND hwnd, HDC dc, const RECT &rc, bool isRadio)
{
  const Palette &P = Pal();
  int dpi = GetDpi(hwnd);
  auto sx = [dpi](int v) -> int { return MulDiv(v, dpi, 96); };
  bool enabled = IsWindowEnabled(hwnd) != FALSE;
  bool hot = IsHot(hwnd) && enabled;
  bool checked = (SendMessageW(hwnd, BM_GETCHECK, 0, 0) & BST_CHECKED) != 0;
  FillSolid(dc, (RECT*)&rc, P.bg);
  int box = sx(15);
  RECT br;
  br.left = rc.left + sx(1);
  br.top = (rc.top + rc.bottom - box) / 2;
  br.right = br.left + box;
  br.bottom = br.top + box;
  COLORREF border = checked ? P.accent : (hot ? P.accentHi : P.borderLight);
  if (!enabled)
  {
    border = P.border;
  }
  wchar_t text[256];
  GetCaptionNoAmp(hwnd, text, 256);
  COLORREF tc = enabled ? P.text : P.disabled;
  HFONT font = GetCtrlFont(hwnd);
  HGDIOBJ oldFont = SelectObject(dc, font);

  if (!isRadio)
  {
    FillRound(dc, br, sx(4), checked ? P.accent : P.surface);
    StrokeRoundRect(dc, br, sx(4), checked ? P.accent : border, 1);
    if (checked)
    {
      HPEN pen = CreatePen(PS_SOLID, sx(2), P.accentText);
      HGDIOBJ op = SelectObject(dc, pen);
      POINT p[3];
      int cx = (br.left + br.right) / 2;
      int cy = (br.top + br.bottom) / 2;
      p[0].x = cx - sx(4); p[0].y = cy;
      p[1].x = cx - sx(1); p[1].y = cy + sx(3);
      p[2].x = cx + sx(4); p[2].y = cy - sx(3);
      Polyline(dc, p, 3);
      SelectObject(dc, op);
      DeleteObject(pen);
    }
  }
  else
  {
    HBRUSH fill = CreateSolidBrush(checked ? P.accent : P.surface);
    HBRUSH frame = CreateSolidBrush(border);
    // handle odd/even: ellipse fills [left, top, right, bottom) to right-1
    HGDIOBJ oldBrush = SelectObject(dc, fill);
    HGDIOBJ oldPen = SelectObject(dc, GetStockObject(NULL_PEN));
    // outer ring
    int ring = sx(6);
    HBRUSH ringBrush = CreateSolidBrush(border);
    SelectObject(dc, ringBrush);
    Ellipse(dc, br.left, br.top, br.right, br.bottom);
    SelectObject(dc, fill);
    RECT in = br;
    InflateRect(&in, -sx(2), -sx(2));
    Ellipse(dc, in.left, in.top, in.right, in.bottom);
    if (checked)
    {
      SelectObject(dc, frame);
      RECT dot = br;
      InflateRect(&dot, -sx(4), -sx(4));
      Ellipse(dc, dot.left, dot.top, dot.right, dot.bottom);
    }
    SelectObject(dc, oldPen);
    SelectObject(dc, oldBrush);
    DeleteObject(fill);
    DeleteObject(frame);
    DeleteObject(ringBrush);
    (void)ring;
  }

  // caption
  RECT tr;
  tr.left = br.right + sx(7);
  tr.right = rc.right;
  tr.top = rc.top;
  tr.bottom = rc.bottom;
  if (text[0])
    DrawTextColor(dc, text, tr, tc, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS | DT_NOPREFIX);
  SelectObject(dc, oldFont);
}

static void PaintGroupBox(HWND hwnd, HDC dc, const RECT &rc)
{
  const Palette &P = Pal();
  int dpi = GetDpi(hwnd);
  auto sx = [dpi](int v) -> int { return MulDiv(v, dpi, 96); };
  FillSolid(dc, (RECT*)&rc, P.bg);
  wchar_t text[256];
  GetCaptionNoAmp(hwnd, text, 256);
  HFONT font = GetCtrlFont(hwnd);
  HGDIOBJ oldFont = SelectObject(dc, font);
  HGDIOBJ oldBrush = SelectObject(dc, GetStockObject(NULL_BRUSH));
  HPEN pen = CreatePen(PS_SOLID, 1, P.border);
  HGDIOBJ oldPen = SelectObject(dc, pen);
  int topOff = sx(8);
  if (text[0])
  {
    SIZE sz;
    GetTextExtentPoint32W(dc, text, (int)wcslen(text), &sz);
    topOff = sz.cy / 2;
  }
  RECT fr;
  fr.left = rc.left + 1;
  fr.top = rc.top + topOff;
  fr.right = rc.right - 1;
  fr.bottom = rc.bottom - 1;
  RoundRect(dc, fr.left, fr.top, fr.right, fr.bottom, sx(8), sx(8));
  SelectObject(dc, oldPen);
  SelectObject(dc, oldBrush);
  DeleteObject(pen);
  if (text[0])
  {
    RECT tr = rc;
    tr.left += sx(10);
    tr.top += 1;
    tr.bottom = rc.top + topOff * 2 + 2;
    SIZE sz;
    GetTextExtentPoint32W(dc, text, (int)wcslen(text), &sz);
    RECT bgRect = tr;
    bgRect.right = tr.left + sz.cx + sx(8);
    FillSolid(dc, &bgRect, P.bg);
    DrawTextColor(dc, text, tr, P.text, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
  }
  SelectObject(dc, oldFont);
}

static void PaintButtonControl(HWND hwnd, HDC dc)
{
  RECT rc;
  GetClientRect(hwnd, &rc);
  FillSolid(dc, &rc, Pal().bg);
  DWORD style = (DWORD)GetWindowLongPtrW(hwnd, GWL_STYLE);
  DWORD type = style & BS_TYPEMASK;
  switch (type)
  {
    case BS_GROUPBOX:
      PaintGroupBox(hwnd, dc, rc);
      break;
    case BS_CHECKBOX:
    case BS_AUTOCHECKBOX:
    case BS_3STATE:
    case BS_AUTO3STATE:
      PaintCheckOrRadio(hwnd, dc, rc, false);
      break;
    case BS_RADIOBUTTON:
    case BS_AUTORADIOBUTTON:
      PaintCheckOrRadio(hwnd, dc, rc, true);
      break;
    default:
    {
      int id = GetDlgCtrlID(hwnd);
      bool primary = (id == IDOK);
      PaintPushButton(hwnd, dc, rc, primary);
      break;
    }
  }
}

static LRESULT CALLBACK ButtonSubProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR)
{
  switch (msg)
  {
    case WM_NCDESTROY:
      RemoveWindowSubclass(hwnd, ButtonSubProc, 100);
      break;
    case WM_ERASEBKGND:
      return 1;
    case WM_MOUSEMOVE:
      if (!IsHot(hwnd))
      {
        TRACKMOUSEEVENT tme;
        tme.cbSize = sizeof(tme);
        tme.dwFlags = TME_LEAVE;
        tme.hwndTrack = hwnd;
        tme.dwHoverTime = 0;
        TrackMouseEvent(&tme);
        SetHot(hwnd, true);
        InvalidateRect(hwnd, NULL, FALSE);
      }
      return 0;
    case WM_MOUSELEAVE:
      if (IsHot(hwnd))
      {
        SetHot(hwnd, false);
        InvalidateRect(hwnd, NULL, FALSE);
      }
      return 0;
    case WM_PAINT:
    {
      PAINTSTRUCT ps;
      HDC dc = BeginPaint(hwnd, &ps);
      PaintButtonControl(hwnd, dc);
      EndPaint(hwnd, &ps);
      return 0;
    }
    case WM_SETFOCUS:
    case WM_KILLFOCUS:
      InvalidateRect(hwnd, NULL, FALSE);
      break;
    case BM_SETCHECK:
    case BM_SETSTATE:
    {
      LRESULT r = DefSubclassProc(hwnd, msg, wp, lp);
      InvalidateRect(hwnd, NULL, FALSE);
      return r;
    }
  }
  return DefSubclassProc(hwnd, msg, wp, lp);
}

// ---------------------------------------------------------------------------
// Edit subclass: flat 1px border (accent when focused)
// ---------------------------------------------------------------------------

static void PaintEditBorder(HWND hwnd)
{
  const Palette &P = Pal();
  HDC dc = GetWindowDC(hwnd);
  if (!dc)
    return;
  RECT wr;
  GetWindowRect(hwnd, &wr);
  POINT pt;
  pt.x = 0; pt.y = 0;
  ClientToScreen(hwnd, &pt);
  RECT cr;
  GetClientRect(hwnd, &cr);
  int l = pt.x - wr.left;
  int t = pt.y - wr.top;
  int r = l + cr.right;
  int b = t + cr.bottom;
  int w = wr.right - wr.left;
  int h = wr.bottom - wr.top;
  if (l <= 0 && t <= 0 && r >= w && b >= h)
  {
    ReleaseDC(hwnd, dc);
    return;
  }
  bool focused = GetFocus() == hwnd;
  COLORREF border = focused ? P.accent : (IsWindowEnabled(hwnd) ? P.border : P.borderLight);
  // fill full window with border color first (client area will be repainted by control)
  RECT full;
  full.left = 0; full.top = 0; full.right = w; full.bottom = h;
  FillSolid(dc, &full, border);
  // clear frame interior to bg? not needed: client repaints. Fill strips on all sides of the client region.
  RECT strip;
  if (l > 0) { strip.left = 0; strip.top = 0; strip.right = l; strip.bottom = h; FillSolid(dc, &strip, border); }
  if (t > 0) { strip.left = 0; strip.top = 0; strip.right = w; strip.bottom = t; FillSolid(dc, &strip, border); }
  if (r < w) { strip.left = r; strip.top = 0; strip.right = w; strip.bottom = h; FillSolid(dc, &strip, border); }
  if (b < h) { strip.left = 0; strip.top = b; strip.right = w; strip.bottom = h; FillSolid(dc, &strip, border); }
  ReleaseDC(hwnd, dc);
}

static LRESULT CALLBACK EditSubProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR)
{
  switch (msg)
  {
    case WM_NCDESTROY:
      RemoveWindowSubclass(hwnd, EditSubProc, 101);
      break;
    case WM_NCPAINT:
      PaintEditBorder(hwnd);
      return 0;
    case WM_SETFOCUS:
    case WM_KILLFOCUS:
    {
      LRESULT r = DefSubclassProc(hwnd, msg, wp, lp);
      RedrawWindow(hwnd, NULL, NULL, RDW_FRAME | RDW_INVALIDATE);
      return r;
    }
  }
  return DefSubclassProc(hwnd, msg, wp, lp);
}

// ---------------------------------------------------------------------------
// ComboBox subclass: dark border + arrow, colors forwarded for edit child
// ---------------------------------------------------------------------------

static void PaintComboBorder(HWND hwnd)
{
  const Palette &P = Pal();
  HDC dc = GetWindowDC(hwnd);
  if (!dc)
    return;
  RECT wr;
  GetWindowRect(hwnd, &wr);
  int w = wr.right - wr.left;
  int h = wr.bottom - wr.top;
  POINT pt;
  pt.x = 0; pt.y = 0;
  ClientToScreen(hwnd, &pt);
  RECT cr;
  GetClientRect(hwnd, &cr);
  int l = pt.x - wr.left;
  int t = pt.y - wr.top;
  int cw = cr.right - cr.left;
  int ch = cr.bottom - cr.top;
  int arrowW = w - cw - l - l;
  if (arrowW < 0) arrowW = 0;
  if (arrowW > w / 2) arrowW = 0;
  RECT full;
  full.left = 0; full.top = 0; full.right = w; full.bottom = h;
  FillSolid(dc, &full, P.border);
  bool focused = false;
  // draw arrow box
  if (arrowW > 0)
  {
    int ax0 = l + cw;
    RECT ar;
    ar.left = ax0; ar.top = t; ar.right = w - l; ar.bottom = t + ch;
    // keep 1px border frame
    ar.left += 0; ar.top += 0; ar.right -= 0; ar.bottom -= 0;
    FillSolid(dc, &ar, P.btnFace);
    // chevron
    int cx = (ar.left + ar.right) / 2;
    int cy = (ar.top + ar.bottom) / 2;
    int d = MulDiv(4, GetDpi(hwnd), 96);
    HPEN pen = CreatePen(PS_SOLID, MulDiv(2, GetDpi(hwnd), 96), P.accent);
    HGDIOBJ op = SelectObject(dc, pen);
    POINT pts[3];
    pts[0].x = cx - d; pts[0].y = cy - d / 2;
    pts[1].x = cx;     pts[1].y = cy + d / 2;
    pts[2].x = cx + d; pts[2].y = cy - d / 2;
    Polyline(dc, pts, 3);
    SelectObject(dc, op);
    DeleteObject(pen);
  }
  ReleaseDC(hwnd, dc);
  (void)focused;
}

static LRESULT CALLBACK ComboSubProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR)
{
  const Palette &P = Pal();
  switch (msg)
  {
    case WM_NCDESTROY:
      RemoveWindowSubclass(hwnd, ComboSubProc, 102);
      break;
    case WM_NCPAINT:
      PaintComboBorder(hwnd);
      return 0;
    case WM_CTLCOLOREDIT:
    {
      HDC dc = (HDC)wp;
      SetTextColor(dc, P.text);
      SetBkColor(dc, P.surface);
      return (LRESULT)g_brSurface;
    }
    case WM_CTLCOLORSTATIC:
    {
      HDC dc = (HDC)wp;
      HWND ctl = (HWND)lp;
      SetTextColor(dc, IsWindowEnabled(ctl) ? P.text : P.disabled);
      SetBkColor(dc, P.surface);
      return (LRESULT)g_brSurface;
    }
    case WM_CTLCOLORLISTBOX:
    {
      HDC dc = (HDC)wp;
      SetTextColor(dc, P.text);
      SetBkColor(dc, P.surface);
      return (LRESULT)g_brSurface;
    }
    case WM_ERASEBKGND:
    {
      DWORD style = (DWORD)GetWindowLongPtrW(hwnd, GWL_STYLE);
      const DWORD type = style & 0xF;
      const bool hasEdit = FindWindowExW(hwnd, NULL, L"Edit", NULL) != NULL;
      const bool exInner = GetPropW(hwnd, L"NovaComboExInner") != NULL;
      if (GetClassNameIs(hwnd, L"ComboBoxEx32") || exInner ||
          (GetClassNameIs(hwnd, L"ComboBox") &&
           (type == CBS_DROPDOWN || type == CBS_SIMPLE || hasEdit) &&
           (!(style & CBS_OWNERDRAWFIXED) || hasEdit)))
      {
        HDC dc = (HDC)wp;
        RECT rc;
        GetClientRect(hwnd, &rc);
        FillSolid(dc, &rc, P.surface);
        return 1;
      }
      break;
    }
    case WM_PAINT:
    {
      DWORD style = (DWORD)GetWindowLongPtrW(hwnd, GWL_STYLE);
      const DWORD type = style & 0xF;
      const bool hasEdit = FindWindowExW(hwnd, NULL, L"Edit", NULL) != NULL;
      const bool exInner = GetPropW(hwnd, L"NovaComboExInner") != NULL;
      if (GetClassNameIs(hwnd, L"ComboBox") && !exInner && !hasEdit && type == CBS_DROPDOWNLIST)
      {
        PAINTSTRUCT ps;
        HDC dc = BeginPaint(hwnd, &ps);
        if (dc)
        {
          int dpi = GetDpi(hwnd);
          auto sx = [dpi](int v) -> int { return MulDiv(v, dpi, 96); };
          RECT rc;
          GetClientRect(hwnd, &rc);
          FillSolid(dc, &rc, P.surface);
          // drop-down button area on the right
          int bw = sx(20);
          RECT ar = rc;
          ar.left = rc.right - bw;
          FillSolid(dc, &ar, P.btnFace);
          RECT sep = ar;
          sep.right = ar.left + 1;
          FillSolid(dc, &sep, P.border);
          int cx = (ar.left + ar.right) / 2;
          int cy = (ar.top + ar.bottom) / 2;
          int d = sx(4);
          HPEN pen = CreatePen(PS_SOLID, sx(2), P.accent);
          HGDIOBJ op = SelectObject(dc, pen);
          POINT pts[3];
          pts[0].x = cx - d; pts[0].y = cy - d / 2;
          pts[1].x = cx;     pts[1].y = cy + d / 2;
          pts[2].x = cx + d; pts[2].y = cy - d / 2;
          Polyline(dc, pts, 3);
          SelectObject(dc, op);
          DeleteObject(pen);
          // selected text
          wchar_t buf[512];
          buf[0] = 0;
          LRESULT sel = SendMessageW(hwnd, CB_GETCURSEL, 0, 0);
          if (sel != CB_ERR)
            SendMessageW(hwnd, CB_GETLBTEXT, (WPARAM)sel, (LPARAM)buf);
          HFONT f = GetCtrlFont(hwnd);
          HGDIOBJ of = SelectObject(dc, f);
          RECT tr = rc;
          tr.left += sx(6);
          tr.right = ar.left - sx(4);
          DrawTextColor(dc, buf, tr, IsWindowEnabled(hwnd) ? P.text : P.disabled,
              DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS | DT_NOPREFIX);
          SelectObject(dc, of);
        }
        EndPaint(hwnd, &ps);
        return 0;
      }
      if (GetClassNameIs(hwnd, L"ComboBoxEx32") || exInner ||
          (GetClassNameIs(hwnd, L"ComboBox") &&
           (type == CBS_DROPDOWN || type == CBS_SIMPLE || hasEdit) &&
           (!(style & CBS_OWNERDRAWFIXED) || hasEdit)))
      {
        PAINTSTRUCT ps;
        HDC dc = BeginPaint(hwnd, &ps);
        if (dc)
        {
          RECT rc;
          GetClientRect(hwnd, &rc);
          FillSolid(dc, &rc, P.surface);
        }
        EndPaint(hwnd, &ps);
        return 0;
      }
      break;
    }
  }
  return DefSubclassProc(hwnd, msg, wp, lp);
}

// ---------------------------------------------------------------------------
// Progress bar subclass: gradient fill + bold percentage text
// ---------------------------------------------------------------------------

static HFONT CreatePxFont(int px, int weight, const wchar_t *face)
{
  LOGFONTW lf;
  ZeroMemory(&lf, sizeof(lf));
  lf.lfHeight = -px;
  lf.lfWeight = weight;
  lf.lfCharSet = DEFAULT_CHARSET;
  lf.lfQuality = CLEARTYPE_QUALITY;
  wcsncpy(lf.lfFaceName, face, 31);
  return CreateFontIndirectW(&lf);
}

static LRESULT CALLBACK ProgressSubProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR)
{
  switch (msg)
  {
    case WM_NCDESTROY:
      RemoveWindowSubclass(hwnd, ProgressSubProc, 103);
      break;
    case WM_ERASEBKGND:
      return 1;
    case WM_PAINT:
    {
      PAINTSTRUCT ps;
      HDC dc = BeginPaint(hwnd, &ps);
      RECT rc;
      GetClientRect(hwnd, &rc);
      const Palette &P = Pal();
      int dpi = GetDpi(hwnd);
      auto sx = [dpi](int v) -> int { return MulDiv(v, dpi, 96); };
      PBRANGE range;
      range.iLow = 0; range.iHigh = 100;
      SendMessageW(hwnd, PBM_GETRANGE, 0, (LPARAM)&range);
      int pos = (int)SendMessageW(hwnd, PBM_GETPOS, 0, 0);
      int span = range.iHigh - range.iLow;
      int percent = 0;
      if (span > 0)
        percent = (pos - range.iLow) * 100 / span;
      if (percent < 0) percent = 0;
      if (percent > 100) percent = 100;
      int pad = sx(1);
      RECT track = rc;
      InflateRect(&track, -pad, -pad);
      int radius = sx(5);
      FillRound(dc, track, radius, P.progressBg);
      int tw = track.right - track.left;
      int fillW = tw * percent / 100;
      if (fillW > 0)
      {
        RECT fill = track;
        fill.right = track.left + fillW;
        if (fill.right > track.right) fill.right = track.right;
        int r2 = radius;
        if (fill.right - fill.left < radius * 2)
          r2 = (fill.right - fill.left) / 2;
        FillRound(dc, fill, r2, P.accent);
        // Fluent solid cool-cyan fill
      }
      StrokeRoundRect(dc, track, radius, P.progressBorder, 1);
      // percent text
      wchar_t ptxt[16];
      wsprintfW(ptxt, L"%d%%", percent);
      int fh = rc.bottom - rc.top - sx(8);
      if (fh < sx(10)) fh = sx(10);
      if (fh > sx(20)) fh = sx(20);
      HFONT font = CreatePxFont(fh, FW_SEMIBOLD, L"Microsoft YaHei UI");
      HGDIOBJ oldFont = SelectObject(dc, font);
      RECT tr = rc;
      SetBkMode(dc, TRANSPARENT);
      COLORREF pctColor = (fillW > tw / 2) ? RGB(255, 255, 255) : P.text;
      DrawTextColor(dc, ptxt, tr, pctColor, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
      SelectObject(dc, oldFont);
      DeleteObject(font);
      EndPaint(hwnd, &ps);
      return 0;
    }
  }
  return DefSubclassProc(hwnd, msg, wp, lp);
}

// ---------------------------------------------------------------------------
// Status bar subclass (7zFM panels)
// ---------------------------------------------------------------------------

static bool GetStatusBarPartText(HWND hwnd, int idx, wchar_t *buf, int cap)
{
  buf[0] = 0;
  LRESULT lenW = SendMessageW(hwnd, SB_GETTEXTLENGTHW, (WPARAM)idx, 0);
  if (lenW > 0)
  {
    SendMessageW(hwnd, SB_GETTEXTW, (WPARAM)idx, (LPARAM)buf);
    return true;
  }
  // ANSI fallback
  char abuf[512];
  abuf[0] = 0;
  LRESULT lenA = SendMessageA(hwnd, SB_GETTEXTLENGTHA, (WPARAM)idx, 0);
  if (lenA > 0)
  {
    SendMessageA(hwnd, SB_GETTEXTA, (WPARAM)idx, (LPARAM)abuf);
    MultiByteToWideChar(CP_ACP, 0, abuf, -1, buf, cap);
    return true;
  }
  return false;
}

static LRESULT CALLBACK StatusSubProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR)
{
  switch (msg)
  {
    case WM_NCDESTROY:
      RemoveWindowSubclass(hwnd, StatusSubProc, 104);
      break;
    case WM_ERASEBKGND:
      return 1;
    case WM_PAINT:
    {
      PAINTSTRUCT ps;
      HDC dc = BeginPaint(hwnd, &ps);
      RECT rc;
      GetClientRect(hwnd, &rc);
      const Palette &P = Pal();
      FillSolid(dc, &rc, P.panel);
      // top border line
      RECT line;
      line.left = rc.left; line.right = rc.right; line.top = rc.top; line.bottom = rc.top + 1;
      FillSolid(dc, &line, P.border);
      int parts[32];
      LRESULT n = SendMessageW(hwnd, SB_GETPARTS, 32, (LPARAM)parts);
      if (n > 32) n = 32;
      HFONT font = GetCtrlFont(hwnd);
      HGDIOBJ oldFont = SelectObject(dc, font);
      for (int i = 0; i < (int)n; i++)
      {
        RECT pr;
        if (!SendMessageW(hwnd, SB_GETRECT, (WPARAM)i, (LPARAM)&pr))
          continue;
        wchar_t buf[512];
        if (!GetStatusBarPartText(hwnd, i, buf, 512) || !buf[0])
          continue;
        // separator between parts
        if (i > 0)
        {
          RECT sep;
          sep.left = pr.left; sep.right = pr.left + 1; sep.top = pr.top + 4; sep.bottom = pr.bottom - 4;
          FillSolid(dc, &sep, P.border);
        }
        RECT tr = pr;
        tr.left += 7;
        tr.right -= 5;
        COLORREF tc = (i == 0) ? P.text : P.dim;
        DrawTextColor(dc, buf, tr, tc, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS | DT_NOPREFIX);
      }
      SelectObject(dc, oldFont);
      EndPaint(hwnd, &ps);
      return 0;
    }
  }
  return DefSubclassProc(hwnd, msg, wp, lp);
}

// ---------------------------------------------------------------------------
// ScrollBar subclass: dark track/thumb, native hit-test geometry preserved
// ---------------------------------------------------------------------------

static LRESULT CALLBACK ScrollSubProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR)
{
  switch (msg)
  {
    case WM_NCDESTROY:
      RemoveWindowSubclass(hwnd, ScrollSubProc, 105);
      break;
    case WM_ERASEBKGND:
      return 1;
    case WM_PAINT:
    {
      PAINTSTRUCT ps;
      HDC dc = BeginPaint(hwnd, &ps);
      RECT rc;
      GetClientRect(hwnd, &rc);
      const Palette &P = Pal();
      DWORD style = (DWORD)GetWindowLongPtrW(hwnd, GWL_STYLE);
      bool vertical = (style & SBS_VERT) != 0;
      int arrowW = GetSystemMetrics(vertical ? SM_CXVSCROLL : SM_CYVSCROLL);
      if (arrowW <= 0) arrowW = 16;
      // full track
      FillSolid(dc, &rc, P.scrollTrack);
      SCROLLINFO si;
      ZeroMemory(&si, sizeof(si));
      si.cbSize = sizeof(si);
      si.fMask = SIF_RANGE | SIF_PAGE | SIF_POS;
      GetScrollInfo(hwnd, SB_CTL, &si);
      int total = si.nMax - si.nMin + 1;
      int page = (int)si.nPage;
      if (page <= 0) page = 1;
      RECT track = rc;
      if (vertical) { track.top += arrowW; track.bottom -= arrowW; }
      else { track.left += arrowW; track.right -= arrowW; }
      int trackLen = vertical ? (track.bottom - track.top) : (track.right - track.left);
      if (trackLen > 4 && total > 0)
      {
        int thumbLen;
        if (page >= total)
          thumbLen = trackLen;
        else
        {
          thumbLen = (int)((LONGLONG)trackLen * page / total);
          int minThumb = arrowW - 4;
          if (minThumb < 8) minThumb = 8;
          if (thumbLen < minThumb) thumbLen = minThumb;
          if (thumbLen > trackLen) thumbLen = trackLen;
        }
        int maxPos = total - page;
        if (maxPos < 1) maxPos = 1;
        int pos = si.nPos - si.nMin;
        if (pos < 0) pos = 0;
        if (pos > maxPos) pos = maxPos;
        int thumbPos = (int)((LONGLONG)(trackLen - thumbLen) * pos / maxPos);
        // Windows 11 thin rounded scrollbar thumb, centered in the gutter.
        int dpi = GetDpi(hwnd);
        int thick = MulDiv(6, dpi, 96);
        if (thick < 4) thick = 4;
        RECT th = track;
        if (vertical)
        {
          th.top = track.top + thumbPos;
          th.bottom = th.top + thumbLen;
          int center = (track.left + track.right) / 2;
          th.left = center - thick / 2;
          th.right = th.left + thick;
        }
        else
        {
          th.left = track.left + thumbPos;
          th.right = th.left + thumbLen;
          int center = (track.top + track.bottom) / 2;
          th.top = center - thick / 2;
          th.bottom = th.top + thick;
        }
        int rad = thick / 2;
        FillRound(dc, th, rad, P.scrollThumb);
      }
      EndPaint(hwnd, &ps);
      return 0;
    }
  }
  return DefSubclassProc(hwnd, msg, wp, lp);
}

// ---------------------------------------------------------------------------
// ListView: hover tracking + custom draw
// ---------------------------------------------------------------------------

static void ListSetHot(HWND lv, int index)
{
  int old = (int)(INT_PTR)GetPropW(lv, kPropHoverIdx) - 1;
  if (old == index)
    return;
  SetPropW(lv, kPropHoverIdx, (HANDLE)(INT_PTR)(index + 1));
  InvalidateRect(lv, NULL, FALSE);
}

static void ListTrackLeave(HWND lv)
{
  TRACKMOUSEEVENT tme;
  tme.cbSize = sizeof(tme);
  tme.dwFlags = TME_LEAVE;
  tme.hwndTrack = lv;
  tme.dwHoverTime = 0;
  TrackMouseEvent(&tme);
}

namespace NovaTheme
{
  int ListHotIndex(HWND lv)
  {
    return (int)(INT_PTR)GetPropW(lv, kPropHoverIdx) - 1;
  }

  void ListMouseMsg(HWND lv, UINT msg, WPARAM wParam, LPARAM lParam)
  {
    (void)wParam;
    if (msg == WM_MOUSEMOVE)
    {
      LVHITTESTINFO hti;
      ZeroMemory(&hti, sizeof(hti));
      hti.pt.x = (short)LOWORD(lParam);
      hti.pt.y = (short)HIWORD(lParam);
      int idx = (int)SendMessageW(lv, LVM_SUBITEMHITTEST, 0, (LPARAM)&hti);
      if (idx < 0)
        idx = (int)SendMessageW(lv, LVM_HITTEST, 0, (LPARAM)&hti);
      if (idx < 0)
        idx = -1;
      ListSetHot(lv, idx);
      ListTrackLeave(lv);
    }
    else if (msg == WM_MOUSELEAVE)
    {
      ListSetHot(lv, -1);
    }
  }

  bool ListCustomDraw(HWND lv, LPNMLVCUSTOMDRAW cd, LRESULT *result)
  {
    const Palette &P = Pal();
    DWORD stage = cd->nmcd.dwDrawStage;
    if (stage == CDDS_PREPAINT)
    {
      *result = CDRF_NOTIFYITEMDRAW;
      return true;
    }
    if (stage == CDDS_ITEMPREPAINT)
    {
      int idx = (int)cd->nmcd.dwItemSpec;
      bool sel = (cd->nmcd.uItemState & CDIS_SELECTED) != 0;
      bool hot = (idx == ListHotIndex(lv));
      if (sel)
      {
        cd->clrText = P.selText;
        cd->clrTextBk = P.selBg;
      }
      else if (hot)
      {
        cd->clrText = P.text;
        cd->clrTextBk = P.hoverBg;
      }
      else
      {
        cd->clrText = P.text;
        cd->clrTextBk = P.surface;
      }
      *result = CDRF_NOTIFYSUBITEMDRAW;
      return true;
    }
    if (stage == (CDDS_ITEMPREPAINT | CDDS_SUBITEM))
    {
      int idx = (int)cd->nmcd.dwItemSpec;
      bool sel = (cd->nmcd.uItemState & CDIS_SELECTED) != 0;
      bool hot = (idx == ListHotIndex(lv));
      if (sel)
      {
        cd->clrText = P.selText;
        cd->clrTextBk = P.selBg;
      }
      else if (hot)
      {
        cd->clrText = P.text;
        cd->clrTextBk = P.hoverBg;
      }
      else
      {
        cd->clrText = P.text;
        cd->clrTextBk = P.surface;
      }
      *result = CDRF_NEWFONT;
      return true;
    }
    return false;
  }
}

static bool HeaderCustomDraw(NMCUSTOMDRAW *cd, LRESULT *result);

static LRESULT CALLBACK ListSubProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR)
{
  switch (msg)
  {
    case WM_NCDESTROY:
      RemoveWindowSubclass(hwnd, ListSubProc, 106);
      break;
    case WM_MOUSEMOVE:
    case WM_MOUSELEAVE:
      ListMouseMsg(hwnd, msg, wp, lp);
      break;
    case WM_DRAWITEM:
    {
      LRESULT r = 0;
      if (ThemeDrawItem((DRAWITEMSTRUCT*)lp, &r))
        return r;
      break;
    }
    case WM_MEASUREITEM:
    {
      LRESULT r = 0;
      if (ThemeMeasureItem((MEASUREITEMSTRUCT*)lp, &r))
        return r;
      break;
    }
    case WM_NOTIFY:
    {
      NMHDR *h = (NMHDR*)lp;

      if (h && h->code == NM_CUSTOMDRAW && GetClassNameIs(h->hwndFrom, L"SysHeader32"))
      {
        LRESULT r = 0;
        if (HeaderCustomDraw((NMCUSTOMDRAW*)lp, &r))
          return r;
      }
      break;
    }
  }
  return DefSubclassProc(hwnd, msg, wp, lp);
}

static void ApplyListViewColors(HWND lv)
{
  if (!lv)
    return;
  const Palette &P = Pal();
  ListView_SetBkColor(lv, P.surface);
  ListView_SetTextBkColor(lv, P.surface);
  ListView_SetTextColor(lv, P.text);
  InvalidateRect(lv, NULL, TRUE);
}

// header custom draw (SysHeader32): full self-drawn columns so theme colors persist
static bool HeaderCustomDraw(NMCUSTOMDRAW *cd, LRESULT *result)
{
  const Palette &P = Pal();
  HWND hdr = cd->hdr.hwndFrom;
  switch (cd->dwDrawStage)
  {
    case CDDS_PREPAINT:
    {
      RECT rc;
      GetClientRect(hdr, &rc);
      FillSolid(cd->hdc, &rc, P.header);
      *result = CDRF_NOTIFYITEMDRAW | CDRF_NOTIFYPOSTPAINT;
      return true;
    }
    case CDDS_POSTPAINT:
    {
      RECT cr;
      GetClientRect(hdr, &cr);
      int cnt = Header_GetItemCount(hdr);
      int x0 = cr.left;
      if (cnt > 0)
      {
        RECT ir;
        if (Header_GetItemRect(hdr, cnt - 1, &ir))
          x0 = ir.right;
      }
      if (x0 < cr.right)
      {
        RECT fill;
        fill.left = x0; fill.top = cr.top; fill.right = cr.right; fill.bottom = cr.bottom;
        FillSolid(cd->hdc, &fill, P.header);
        // 1px bottom border under the trailing area
        RECT line = fill;
        line.top = cr.bottom - 1;
        FillSolid(cd->hdc, &line, P.border);
      }
      *result = CDRF_DODEFAULT;
      return true;
    }
    case CDDS_ITEMPREPAINT:
    {
      int col = (int)cd->dwItemSpec;
      RECT rc = cd->rc;
      FillSolid(cd->hdc, &rc, P.header);
      {
        HPEN pen = CreatePen(PS_SOLID, 1, P.border);
        HGDIOBJ oldPen = SelectObject(cd->hdc, pen);
        MoveToEx(cd->hdc, rc.right - 1, rc.top + 4, NULL);
        LineTo(cd->hdc, rc.right - 1, rc.bottom - 4);
        SelectObject(cd->hdc, oldPen);
        DeleteObject(pen);
      }
      HDITEMW hi;
      ZeroMemory(&hi, sizeof(hi));
      hi.mask = HDI_TEXT | HDI_FORMAT;
      wchar_t buf[256];
      buf[0] = 0;
      hi.pszText = buf;
      hi.cchTextMax = 255;
      if (SendMessageW(hdr, HDM_GETITEMW, (WPARAM)col, (LPARAM)&hi))
      {
        HFONT hf = (HFONT)SendMessageW(hdr, WM_GETFONT, 0, 0);
        HGDIOBJ of = NULL;
        if (hf)
          of = SelectObject(cd->hdc, hf);
        RECT tr = rc;
        tr.left += SX(hdr, 6);
        tr.right -= SX(hdr, 6);
        UINT fmt = DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS | DT_NOPREFIX;
        if (hi.fmt & HDF_RIGHT)
          fmt |= DT_RIGHT;
        else if (hi.fmt & HDF_CENTER)
          fmt |= DT_CENTER;
        bool arrow = false;
        bool up = false;
#ifdef HDF_SORTUP
        if (hi.fmt & HDF_SORTUP) { arrow = true; up = true; }
#endif
#ifdef HDF_SORTDOWN
        if (hi.fmt & HDF_SORTDOWN) { arrow = true; up = false; }
#endif
        if (arrow)
          tr.right -= SX(hdr, 12);
        COLORREF tc = (cd->uItemState & (CDIS_DISABLED | CDIS_GRAYED)) ? P.disabled : P.text;
        DrawTextColor(cd->hdc, buf, tr, tc, fmt);
        if (arrow)
        {
          int ax = rc.right - SX(hdr, 16);
          int ay = (rc.top + rc.bottom) / 2;
          POINT pts[3];
          if (up)
          {
            pts[0].x = ax; pts[0].y = ay + SX(hdr, 3);
            pts[1].x = ax + SX(hdr, 7); pts[1].y = ay + SX(hdr, 3);
            pts[2].x = ax + SX(hdr, 3) + 1; pts[2].y = ay - SX(hdr, 3) + 1;
          }
          else
          {
            pts[0].x = ax; pts[0].y = ay - SX(hdr, 3);
            pts[1].x = ax + SX(hdr, 7); pts[1].y = ay - SX(hdr, 3);
            pts[2].x = ax + SX(hdr, 3) + 1; pts[2].y = ay + SX(hdr, 3) - 1;
          }
          HBRUSH br = CreateSolidBrush(P.accent);
          HGDIOBJ ob = SelectObject(cd->hdc, br);
          HGDIOBJ opn = SelectObject(cd->hdc, GetStockObject(NULL_PEN));
          Polygon(cd->hdc, pts, 3);
          SelectObject(cd->hdc, opn);
          SelectObject(cd->hdc, ob);
          DeleteObject(br);
        }
        if (of)
          SelectObject(cd->hdc, of);
      }
      *result = CDRF_SKIPDEFAULT;
      return true;
    }
  }
  return false;
}
// ---------------------------------------------------------------------------
// Dialog theming: attach child subclasses, handle messages
// ---------------------------------------------------------------------------

static void AttachCombo(HWND h, bool isComboEx)
{
  DWORD style = (DWORD)GetWindowLongPtrW(h, GWL_STYLE);
  if (!isComboEx && !(style & CBS_OWNERDRAWFIXED))
  {
    // remember original item heights to keep layout intact
    int hSel = (int)SendMessageW(h, CB_GETITEMHEIGHT, (WPARAM)-1, 0);
    int hItem = (int)SendMessageW(h, CB_GETITEMHEIGHT, 0, 0);
    style &= ~(DWORD)CBS_OWNERDRAWVARIABLE;
    style |= CBS_OWNERDRAWFIXED | CBS_HASSTRINGS;
    SetWindowLongPtrW(h, GWL_STYLE, (LONG_PTR)style);
    if (hSel <= 0)
      hSel = SX(h, 18);
    if (hItem <= 0)
      hItem = hSel;
    SendMessageW(h, CB_SETITEMHEIGHT, (WPARAM)-1, hSel);
    SendMessageW(h, CB_SETITEMHEIGHT, 0, hItem);
  }
  SetWindowSubclass(h, ComboSubProc, 102, 0);
  if (isComboEx)
  {
    HWND inner = FindWindowExW(h, NULL, L"ComboBox", NULL);
    if (inner)
    {
      SetPropW(inner, L"NovaComboExInner", (HANDLE)1);
      SetWindowSubclass(inner, ComboSubProc, 102, 0);
      HWND ed = FindWindowExW(inner, NULL, L"Edit", NULL);
      if (ed)
        SetWindowSubclass(ed, EditSubProc, 101, 0);
    }
  }
}

static void DetailAttachChild(HWND parent, HWND child)
{
  (void)parent;
  wchar_t cls[64];
  cls[0] = 0;
  GetClassNameW(child, cls, 64);
  if (_wcsicmp(cls, L"Button") == 0)
  {
    DWORD style = (DWORD)GetWindowLongPtrW(child, GWL_STYLE);
    DWORD type = style & BS_TYPEMASK;
    if (type != BS_OWNERDRAW && type != BS_DEFPUSHBUTTON && type != BS_PUSHBUTTON)
      SetWindowSubclass(child, ButtonSubProc, 100, 0);
    else if (type == BS_PUSHBUTTON || type == BS_DEFPUSHBUTTON)
      SetWindowSubclass(child, ButtonSubProc, 100, 0);
  }
  else if (_wcsicmp(cls, L"Edit") == 0)
  {
    SetWindowSubclass(child, EditSubProc, 101, 0);
  }
  else if (_wcsicmp(cls, L"ComboBox") == 0)
  {
    AttachCombo(child, false);
  }
  else if (_wcsicmp(cls, L"ComboBoxEx32") == 0)
  {
    AttachCombo(child, true);
  }
  else if (_wcsicmp(cls, L"SysListView32") == 0)
  {
    ApplyListViewColors(child);
    SetWindowSubclass(child, ListSubProc, 106, 0);
  }
  else if (_wcsicmp(cls, L"msctls_progress32") == 0)
  {
    SetWindowSubclass(child, ProgressSubProc, 103, 0);
  }
  else if (_wcsicmp(cls, L"msctls_statusbar32") == 0)
  {
    SetWindowSubclass(child, StatusSubProc, 104, 0);
  }
  else if (_wcsicmp(cls, L"ScrollBar") == 0)
  {
    SetWindowSubclass(child, ScrollSubProc, 105, 0);
  }
}

static void SetDarkTitleBar(HWND hwnd)
{
  typedef HRESULT (WINAPI *FnDwmSet)(HWND, DWORD, LPCVOID, DWORD);
  static FnDwmSet fn = (FnDwmSet)0;
  static bool tried = false;
  if (!tried)
  {
    tried = true;
    HMODULE mod = LoadLibraryW(L"dwmapi.dll");
    if (mod)
      fn = Z7_GET_PROC_ADDRESS(FnDwmSet, mod, "DwmSetWindowAttribute");
  }
  if (!fn)
    return;
  const bool dark = IsDark();
  BOOL v = dark ? TRUE : FALSE;
  // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+), 19 = older builds
  if (FAILED(fn(hwnd, 20, &v, sizeof(v))))
    fn(hwnd, 19, &v, sizeof(v));

  // Attributes 33..36 only exist on Windows 11 22H2+; guard by build number so
  // Windows 10 keeps its standard light caption instead of misinterpreting them.
  typedef LONG (WINAPI *FnRtlGetVersion)(PRTL_OSVERSIONINFOW);
  static FnRtlGetVersion rtlGet = (FnRtlGetVersion)0;
  static bool rtlTried = false;
  static bool win11 = false;
  if (!rtlTried)
  {
    rtlTried = true;
    HMODULE nt = GetModuleHandleW(L"ntdll.dll");
    if (nt)
    {
      rtlGet = Z7_GET_PROC_ADDRESS(FnRtlGetVersion, nt, "RtlGetVersion");
      if (rtlGet)
      {
        RTL_OSVERSIONINFOW ro;
        ZeroMemory(&ro, sizeof(ro));
        ro.dwOSVersionInfoSize = sizeof(ro);
        if (rtlGet(&ro) == 0 && ro.dwBuildNumber >= 22000)
          win11 = true;
      }
    }
  }
  if (win11)
  {
    DWORD corner = 2; // DWMWCP_ROUND
    fn(hwnd, 33, &corner, sizeof(corner));
    COLORREF caption = dark ? RGB(0x20, 0x20, 0x20) : RGB(0xFA, 0xFA, 0xFA);
    fn(hwnd, 35, &caption, sizeof(caption)); // DWMWA_CAPTION_COLOR
    COLORREF textColor = dark ? RGB(0xF2, 0xF2, 0xF2) : RGB(0x1F, 0x1F, 0x1F);
    fn(hwnd, 36, &textColor, sizeof(textColor)); // DWMWA_TEXT_COLOR
    COLORREF borderColor = dark ? RGB(0x3D, 0x3D, 0x3D) : RGB(0xE0, 0xE0, 0xE0);
    fn(hwnd, 34, &borderColor, sizeof(borderColor)); // DWMWA_BORDER_COLOR
  }
}

static BOOL CALLBACK EnumChildAttachProc(HWND child, LPARAM)
{
  DetailAttachChild(NULL, child);
  return TRUE;
}

static void ApplyDialogToChildren(HWND hwnd)
{
  EnumChildWindows(hwnd, EnumChildAttachProc, 0);
}

namespace NovaTheme
{
  void OnDialogThemeChanged(HWND hwnd);
}

extern "C" void NovaTheme_DialogInit(HWND hwnd)
{
  SetDarkTitleBar(hwnd);
  ApplyDialogToChildren(hwnd);
  InvalidateRect(hwnd, NULL, TRUE);
}

namespace NovaTheme
{
  void OnDialogThemeChanged(HWND hwnd)
  {
    SetDarkTitleBar(hwnd);
    ApplyDialogToChildren(hwnd);
    InvalidateRect(hwnd, NULL, TRUE);
    RedrawWindow(hwnd, NULL, NULL, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN);
  }
}

extern "C" BOOL NovaTheme_DialogProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam, LRESULT *result)
{
  const Palette &P = Pal();
  switch (msg)
  {
    case WM_CTLCOLORDLG:
    case WM_CTLCOLORBTN:
    {
      HDC dc = (HDC)wParam;
      SetBkColor(dc, P.bg);
      *result = (LRESULT)g_brBg;
      return TRUE;
    }
    case WM_CTLCOLORSTATIC:
    {
      HDC dc = (HDC)wParam;
      HWND ctl = (HWND)lParam;
      bool enabled = IsWindowEnabled(ctl) != FALSE;
      SetTextColor(dc, enabled ? P.text : P.disabled);
      SetBkColor(dc, P.bg);
      *result = (LRESULT)g_brBg;
      return TRUE;
    }
    case WM_CTLCOLOREDIT:
    {
      HDC dc = (HDC)wParam;
      HWND ctl = (HWND)lParam;
      bool enabled = IsWindowEnabled(ctl) != FALSE;
      SetTextColor(dc, enabled ? P.text : P.disabled);
      SetBkColor(dc, P.surface);
      *result = (LRESULT)g_brSurface;
      return TRUE;
    }
    case WM_CTLCOLORLISTBOX:
    {
      HDC dc = (HDC)wParam;
      SetTextColor(dc, P.text);
      SetBkColor(dc, P.surface);
      *result = (LRESULT)g_brSurface;
      return TRUE;
    }
    case WM_CTLCOLORSCROLLBAR:
    {
      HDC dc = (HDC)wParam;
      SetBkColor(dc, P.scrollTrack);
      *result = (LRESULT)g_brPanel;
      return TRUE;
    }
    case WM_ERASEBKGND:
    {
      HDC dc = (HDC)wParam;
      RECT rc;
      GetClientRect(hwnd, &rc);
      FillSolid(dc, &rc, P.bg);
      *result = 1;
      return TRUE;
    }
    case WM_DRAWITEM:
      if (ThemeDrawItem((DRAWITEMSTRUCT*)lParam, result))
        return TRUE;
      return FALSE;
    case WM_MEASUREITEM:
      if (ThemeMeasureItem((MEASUREITEMSTRUCT*)lParam, result))
        return TRUE;
      return FALSE;
    case WM_NOTIFY:
    {
      NMHDR *h = (NMHDR*)lParam;
      if (h && h->code == NM_CUSTOMDRAW)
      {
        HWND from = h->hwndFrom;
        if (GetClassNameIs(from, L"SysListView32"))
        {
          if (ListCustomDraw(from, (LPNMLVCUSTOMDRAW)lParam, result))
            return TRUE;
        }
        else if (GetClassNameIs(from, L"SysHeader32"))
        {
          if (HeaderCustomDraw((NMCUSTOMDRAW*)lParam, result))
            return TRUE;
        }
      }
      return FALSE;
    }
    case WM_KEYDOWN:
    {
      if (wParam == 'T' && (GetKeyState(VK_CONTROL) & 0x8000) && (GetKeyState(VK_SHIFT) & 0x8000))
      {
        Toggle();
        OnDialogThemeChanged(hwnd);
        return TRUE; // swallow
      }
      return FALSE;
    }
  }
  return FALSE;
}

// ---------------------------------------------------------------------------
// 7zFM main window
// ---------------------------------------------------------------------------

static void ApplyToolbarColors(HWND tb)
{
  InvalidateRect(tb, NULL, TRUE);
}


static LRESULT CALLBACK RebarSubProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR)
{
  switch (msg)
  {
    case WM_NCDESTROY:
      RemoveWindowSubclass(hwnd, RebarSubProc, 107);
      break;
    case WM_ERASEBKGND:
    {
      HDC dc = (HDC)wp;
      RECT rc;
      GetClientRect(hwnd, &rc);
      FillSolid(dc, &rc, Pal().panel);
      return 1;
    }
    case WM_PAINT:
    {
      PAINTSTRUCT ps;
      HDC dc = BeginPaint(hwnd, &ps);
      if (dc) { RECT rc; GetClientRect(hwnd, &rc); FillSolid(dc, &rc, Pal().panel); }
      EndPaint(hwnd, &ps);
      return 0;
    }
    case WM_NOTIFY:
    {
      NMHDR *h = (NMHDR*)lp;
      if (h && h->code == NM_CUSTOMDRAW && GetClassNameIs(h->hwndFrom, L"ToolbarWindow32"))
      {
        NMTBCUSTOMDRAW *tb = (NMTBCUSTOMDRAW*)lp;
        const Palette &P = Pal();
        if (tb->nmcd.dwDrawStage == CDDS_PREPAINT)
        {
          RECT rc;
          GetClientRect(tb->nmcd.hdr.hwndFrom, &rc);
          FillSolid(tb->nmcd.hdc, &rc, P.panel);
          return CDRF_NOTIFYITEMDRAW;
        }
        if (tb->nmcd.dwDrawStage == CDDS_ITEMPREPAINT)
        {
          RECT rc = tb->nmcd.rc;
          FillSolid(tb->nmcd.hdc, &rc, P.panel);
          UINT st = tb->nmcd.uItemState;
          int dpi = GetDpi(tb->nmcd.hdr.hwndFrom);
          if ((st & (CDIS_SELECTED | CDIS_HOT | CDIS_CHECKED)) != 0)
          {
            RECT pill = rc;
            InflateRect(&pill, -MulDiv(2, dpi, 96), -MulDiv(1, dpi, 96));
            FillRound(tb->nmcd.hdc, pill, MulDiv(6, dpi, 96),
                (st & CDIS_SELECTED) ? P.btnPress : P.menuHover);
          }
          tb->clrText = P.text;
          tb->clrTextHighlight = P.text;
          tb->clrBtnFace = P.panel;
          tb->clrBtnHighlight = P.btnFace;
          tb->clrHighlightHotTrack = P.menuHover;
          tb->nStringBkMode = TRANSPARENT;
          return CDRF_NEWFONT | 0x00800000;
        }
      }
      break;
    }
  }
  return DefSubclassProc(hwnd, msg, wp, lp);
}

static void AttachPanelChild(HWND ch)
{
  if (GetClassNameIs(ch, L"ReBarWindow32"))
    SetWindowSubclass(ch, RebarSubProc, 107, 0);
  else if (GetClassNameIs(ch, L"ToolbarWindow32"))
    ApplyToolbarColors(ch);
  else if (GetClassNameIs(ch, L"ComboBoxEx32"))
  {
    AttachCombo(ch, true);
    return;
  }
  else if (GetClassNameIs(ch, L"ComboBox"))
  {
    AttachCombo(ch, false);
    return;
  }
  else if (GetClassNameIs(ch, L"Edit"))
    SetWindowSubclass(ch, EditSubProc, 101, 0);
  else if (GetClassNameIs(ch, L"ScrollBar"))
    SetWindowSubclass(ch, ScrollSubProc, 105, 0);
  HWND sub = GetWindow(ch, GW_CHILD);
  while (sub)
  {
    AttachPanelChild(sub);
    sub = GetWindow(sub, GW_HWNDNEXT);
  }
}

namespace NovaTheme
{
  void OnPanelCreated(HWND panel, HWND listView, HWND statusBar)
  {
    SetDarkTitleBar(panel);
    if (listView)
    {
      ApplyListViewColors(listView);
      SetWindowSubclass(listView, ListSubProc, 106, 0);
    }
    if (statusBar)
      SetWindowSubclass(statusBar, StatusSubProc, 104, 0);
    HWND ch = GetWindow(panel, GW_CHILD);
    while (ch)
    {
      AttachPanelChild(ch);
      ch = GetWindow(ch, GW_HWNDNEXT);
    }
  }

  bool PanelProc(HWND panel, UINT msg, WPARAM wParam, LPARAM lParam, LRESULT *result)
  {
    const Palette &P = Pal();
    switch (msg)
    {
      case WM_ERASEBKGND:
      {
        HDC dc = (HDC)wParam;
        RECT rc;
        GetClientRect(panel, &rc);
        FillSolid(dc, &rc, P.panel);
        *result = 1;
        return true;
      }
      case WM_CTLCOLOREDIT:
      {
        HDC dc = (HDC)wParam;
        SetTextColor(dc, P.text);
        SetBkColor(dc, P.surface);
        *result = (LRESULT)g_brSurface;
        return true;
      }
      case WM_CTLCOLORSTATIC:
      {
        HDC dc = (HDC)wParam;
        SetTextColor(dc, P.text);
        SetBkColor(dc, P.surface);
        *result = (LRESULT)g_brSurface;
        return true;
      }
      case WM_DRAWITEM:
        if (ThemeDrawItem((DRAWITEMSTRUCT*)lParam, result))
          return true;
        return false;
      case WM_MEASUREITEM:
        if (ThemeMeasureItem((MEASUREITEMSTRUCT*)lParam, result))
          return true;
        return false;
      case WM_NOTIFY:
      {
        NMHDR *h = (NMHDR*)lParam;
        if (h && h->code == NM_CUSTOMDRAW)
        {
          if (GetClassNameIs(h->hwndFrom, L"SysHeader32"))
          {
            if (HeaderCustomDraw((NMCUSTOMDRAW*)lParam, result))
              return true;
          }
        }
        return false;
      }
    }
    return false;
  }
}

// toolbars in main window send NM_CUSTOMDRAW to the main window
static bool ToolbarCustomDraw(NMTBCUSTOMDRAW *tb, LRESULT *result)
{
  const Palette &P = Pal();
  if (tb->nmcd.dwDrawStage == CDDS_PREPAINT)
  {
    RECT rc;
    GetClientRect(tb->nmcd.hdr.hwndFrom, &rc);
    FillSolid(tb->nmcd.hdc, &rc, P.panel);
    RECT line = rc;
    line.top = rc.bottom - 1;
    FillSolid(tb->nmcd.hdc, &line, P.border);
    *result = CDRF_NOTIFYITEMDRAW;
    return true;
  }
  if (tb->nmcd.dwDrawStage == CDDS_ITEMPREPAINT)
  {
    UINT st = tb->nmcd.uItemState;
    RECT rc = tb->nmcd.rc;
    FillSolid(tb->nmcd.hdc, &rc, P.panel);
    int dpi = GetDpi(tb->nmcd.hdr.hwndFrom);
    RECT pill = rc;
    InflateRect(&pill, -MulDiv(2, dpi, 96), -MulDiv(1, dpi, 96));
    COLORREF bg = P.panel;
    if (st & CDIS_SELECTED)
      bg = P.btnPress;
    else if (st & (CDIS_HOT | CDIS_CHECKED))
      bg = P.menuHover;
    if ((st & (CDIS_SELECTED | CDIS_HOT | CDIS_CHECKED)) != 0)
      FillRound(tb->nmcd.hdc, pill, MulDiv(6, dpi, 96), bg);
    tb->clrText = P.text;
    tb->clrTextHighlight = P.text;
    tb->clrBtnFace = bg;
    tb->clrBtnHighlight = P.btnFace;
    tb->clrHighlightHotTrack = P.menuHover;
    tb->nStringBkMode = TRANSPARENT;
    *result = CDRF_NEWFONT | 0x00800000; /* TBCDRF_USECDCOLORS */
    return true;
  }
  return false;
}

static void PaintMainMenuBar(HWND hwnd)
{
  HMENU hMenu = GetMenu(hwnd);
  if (!hMenu)
    return;
  int n = GetMenuItemCount(hMenu);
  if (n <= 0)
    return;
  RECT wr;
  GetWindowRect(hwnd, &wr);
  RECT bar = { 0, 0, 0, 0 };
  bool any = false;
  for (int i = 0; i < n; i++)
  {
    RECT r;
    if (GetMenuItemRect(hwnd, hMenu, i, &r))
    {
      if (!any) { bar = r; any = true; }
      else
      {
        if (r.left < bar.left) bar.left = r.left;
        if (r.top < bar.top) bar.top = r.top;
        if (r.right > bar.right) bar.right = r.right;
        if (r.bottom > bar.bottom) bar.bottom = r.bottom;
      }
    }
  }
  if (!any)
    return;
  bar.left = wr.left;
  bar.right = wr.right;
  bar.bottom += MulDiv(3, GetDpi(hwnd), 96);
  OffsetRect(&bar, -wr.left, -wr.top);
  HDC dc = GetWindowDC(hwnd);
  if (!dc)
    return;
  const Palette &P = Pal();
  FillSolid(dc, &bar, P.panel);
  for (int i = 0; i < n; i++)
  {
    RECT r;
    if (!GetMenuItemRect(hwnd, hMenu, i, &r))
      continue;
    OffsetRect(&r, -wr.left, -wr.top);
    MENUITEMINFOW mii;
    ZeroMemory(&mii, sizeof(mii));
    mii.cbSize = sizeof(mii);
    mii.fMask = MIIM_DATA | MIIM_STATE;
    if (!GetMenuItemInfoW(hMenu, i, TRUE, &mii))
      continue;
    if (!mii.dwItemData)
      continue;
    UINT st = (mii.fState & MFS_HILITE) ? ODS_SELECTED : 0;
    // also draw a subtle hover state when the mouse is over the menu bar item
    DrawMenuData(dc, r, st, (NovaMenuData*)mii.dwItemData);
  }
  ReleaseDC(hwnd, dc);
}

namespace NovaTheme
{
  void OnMainCreated(HWND hwnd)
  {
    SetDarkTitleBar(hwnd);
    OnMenuChanged(hwnd);
    DrawMenuBar(hwnd);
  }

  bool MainProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam, LRESULT *result)
  {
    const Palette &P = Pal();
    switch (msg)
    {
      case WM_NCPAINT:
      {
        LRESULT r = DefWindowProcW(hwnd, msg, wParam, lParam);
        PaintMainMenuBar(hwnd);
        *result = r;
        return true;
      }
      case WM_ERASEBKGND:
      {
        HDC dc = (HDC)wParam;
        RECT rc;
        GetClientRect(hwnd, &rc);
        FillSolid(dc, &rc, P.panel);
        *result = 1;
        return true;
      }
      case WM_DRAWITEM:
        if (ThemeDrawItem((DRAWITEMSTRUCT*)lParam, result))
          return true;
        return false;
      case WM_MEASUREITEM:
        if (ThemeMeasureItem((MEASUREITEMSTRUCT*)lParam, result))
          return true;
        return false;
      case WM_NOTIFY:
      {
        NMHDR *h = (NMHDR*)lParam;
        if (h && h->code == NM_CUSTOMDRAW)
        {
          if (GetClassNameIs(h->hwndFrom, L"ToolbarWindow32"))
          {
            if (ToolbarCustomDraw((NMTBCUSTOMDRAW*)lParam, result))
              return true;
          }
        }
        return false;
      }
    }
    return false;
  }

  void RefreshAfterToggle(HWND mainHwnd)
  {
    SetDarkTitleBar(mainHwnd);
    InvalidateRect(mainHwnd, NULL, TRUE);
    HWND ch = GetWindow(mainHwnd, GW_CHILD);
    while (ch)
    {
      if (GetClassNameIs(ch, L"7-Zip::Panel"))
      {
        // re-apply panel children colors
        HWND gc = GetWindow(ch, GW_CHILD);
        while (gc)
        {
          if (GetClassNameIs(gc, L"SysListView32"))
          {
            ApplyListViewColors(gc);
            HWND sc = GetWindow(gc, GW_CHILD);
            while (sc)
            {
              if (GetClassNameIs(sc, L"ScrollBar"))
                InvalidateRect(sc, NULL, TRUE);
              sc = GetWindow(sc, GW_HWNDNEXT);
            }
          }
          InvalidateRect(gc, NULL, TRUE);
          gc = GetWindow(gc, GW_HWNDNEXT);
        }
        InvalidateRect(ch, NULL, TRUE);
      }
      else
        InvalidateRect(ch, NULL, TRUE);
      ch = GetWindow(ch, GW_HWNDNEXT);
    }
    DrawMenuBar(mainHwnd);
    RedrawWindow(mainHwnd, NULL, NULL, RDW_INVALIDATE | RDW_ERASE | RDW_FRAME | RDW_ALLCHILDREN);
  }
}

// ---------------------------------------------------------------------------
// Icons / toolbar bitmaps (placeholders resolved by resource layer)
// ---------------------------------------------------------------------------

namespace NovaTheme
{
  HICON GetAppIcon(int size)
  {
    (void)size;
    return NULL;
  }

  UINT ToolbarBitmapRes(UINT darkResID)
  {
    if (IsDark())
      return darkResID;
    if (darkResID >= 100 && darkResID <= 106)
      return darkResID + 29900;
    if (darkResID >= 150 && darkResID <= 156)
      return darkResID + 29860;
    return darkResID;
  }
}