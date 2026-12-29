// NovaAssoc.h
// SimpleZip (简单压缩) archive icon style switching, Windows file-association repair
// and Explorer context-menu registration.

#ifndef ZIP7_INC_NOVA_ASSOC_H
#define ZIP7_INC_NOVA_ASSOC_H

#include <windows.h>

namespace NovaAssoc
{
  const unsigned kCmdIconStyleBase     = 31240; // 31240..31243 => style 1..4
  const unsigned kCmdIconStyleLast     = 31243;
  const unsigned kCmdAssocRepair       = 31250;
  const unsigned kCmdAssocRestore      = 31251;
  const unsigned kCmdAssocStatus       = 31252;
  const unsigned kCmdContextMenuStatus = 31253;
  const int kIconStyleCount = 4;

  int  GetIconStyle();
  void SetIconStyle(int style, bool notifyShell);
  int  AssocActiveCount();
  int  AssocExtCount();
  int  ContextMenuReadyCount();
  int  ContextMenuTotalCount();
  bool RegisterAssociations();
  bool RestoreAssociations();

  bool HandleCommand(unsigned cmd, HWND hwnd);
  void UpdateMenu(HMENU hMenu);
  int  ProcessCommandLine(); // returns -1 if no CLI switch handled, otherwise process exit code
}

#endif