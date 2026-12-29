// NovaTheme.h
// NovaZip UI theme engine (graphite + cyan dark theme / clean white light theme)
// Shared by 7zFM (main window) and 7zG (dialogs / progress).

#ifndef ZIP7_INC_NOVA_THEME_H
#define ZIP7_INC_NOVA_THEME_H

#include <windows.h>
#include <commctrl.h>

extern "C" {
  // Hooks used by CPP/Windows/Control/Dialog.cpp and CPP/Windows/Menu.h (under Z7_NOVA_THEME)
  void   NovaTheme_DialogInit(HWND hwnd);
  BOOL   NovaTheme_DialogProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam, LRESULT *result);
  int    NovaTheme_TrackPopupMenu(HMENU hMenu, UINT flags, int x, int y, HWND hwnd);
}

namespace NovaTheme
{
  struct Palette
  {
    COLORREF bg;          // dialog / window background
    COLORREF surface;     // inputs, list background
    COLORREF panel;       // main window panels
    COLORREF header;      // column headers / toolbar strip
    COLORREF border;
    COLORREF borderLight;
    COLORREF text;
    COLORREF dim;
    COLORREF disabled;
    COLORREF accent;
    COLORREF accentLo;
    COLORREF accentHi;
    COLORREF accentText;
    COLORREF selBg;
    COLORREF selText;
    COLORREF hoverBg;
    COLORREF btnFace;
    COLORREF btnHover;
    COLORREF btnPress;
    COLORREF btnBorder;
    COLORREF progressBg;
    COLORREF progressBorder;
    COLORREF menuBg;
    COLORREF menuHover;
    COLORREF menuBorder;
    COLORREF scrollTrack;
    COLORREF scrollThumb;
  };

  // Copies Theme / IconStyle / Lang from the legacy NovaZip / 7-Zip keys into
  // HKCU\Software\SimpleZip once per process (old backup data is migrated by NovaAssoc).
  void MigrateLegacySettings();

  bool IsDark();
  void SetDark(bool dark);     // persists to HKCU\Software\SimpleZip
  void Toggle();               // flips + persists
  const Palette& Pal();

  // Menu command id for "theme" toggle in 7zFM (handled in FM.cpp)
  const unsigned kCmdToggleTheme = 0x7A01;
  const unsigned kCmdThemeDark   = 0x7A02;
  const unsigned kCmdThemeLight  = 0x7A03;

  // ---- Main window (7zFM) ----
  void OnMainCreated(HWND hwnd);
  bool MainProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam, LRESULT *result);
  void OnMenuChanged(HWND hwnd);              // call after menu (re)built (MyLoadMenu)
  bool HandleThemeCommand(unsigned cmd);      // returns true if cmd was a theme command
  void UpdateThemeMenu(HMENU hMenu);          // sync radio check marks
  void SetMenuItemText(HMENU hMenu, UINT id, const wchar_t *text); // updates ownerdraw/native text
  void SetSubMenuTitleByItem(HMENU hMenu, UINT childId, const wchar_t *text); // updates a popup caption by one of its item ids
  void MenuBeforeActivate(HMENU hMenu);       // restore native items before 7-Zip touches them
  void MenuAfterActivate(HMENU hMenu);        // convert items to ownerdraw
  void RefreshAfterToggle(HWND mainHwnd);     // repaint everything after theme switch

  // ---- Panel (7zFM CPanel child window) ----
  void OnPanelCreated(HWND panel, HWND listView, HWND statusBar);
  bool PanelProc(HWND panel, UINT msg, WPARAM wParam, LPARAM lParam, LRESULT *result);

  // ---- ListView helpers ----
  bool ListCustomDraw(HWND lv, LPNMLVCUSTOMDRAW cd, LRESULT *result);
  int  ListHotIndex(HWND lv);
  void ListMouseMsg(HWND lv, UINT msg, WPARAM wParam, LPARAM lParam);

  // ---- Toolbar bitmaps / theme resources ----
  UINT ToolbarBitmapRes(UINT darkResID);      // maps dark bitmap resource -> light variant

  // ---- Icons ----
  HICON GetAppIcon(int size);                 // loads themed app icon (small/big)
}

#endif
