// 真实 Shell 扩展测试工具：加载 7-zip.dll，通过 IShellExtInit / IContextMenu
// 枚举右键菜单或调用 IContextMenu::InvokeCommand（与资源管理器右键调用路径一致）。
// 用法:
//   ShellExtTest.exe <7-zip.dll> dump <path1> [path2 ...]
//   ShellExtTest.exe <7-zip.dll> invoke <extracthere|extractto|extractdialog|test|sha256|add7z|adddialog> <path1> [...]
#define UNICODE
#define _UNICODE
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <stdio.h>
#include <string>
#include <vector>
#include <algorithm>

#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "shlwapi.lib")

static const CLSID CLSID_ZipShellExt =
    { 0x23170F69, 0x40C1, 0x278A, { 0x10, 0x00, 0x00, 0x01, 0x00, 0x02, 0x00, 0x00 } };

static void ToLower(std::wstring &s) { for (auto &c : s) if (c >= L'A' && c <= L'Z') c = (wchar_t)(c - L'A' + L'a'); }

static std::wstring GetItemText(HMENU hMenu, int pos)
{
    wchar_t buf[1024] = { 0 };
    MENUITEMINFOW mii = { 0 };
    mii.cbSize = sizeof(mii);
    mii.fMask = MIIM_STRING | MIIM_ID | MIIM_SUBMENU | MIIM_FTYPE;
    mii.dwTypeData = buf;
    mii.cch = 1023;
    if (!GetMenuItemInfoW(hMenu, pos, TRUE, &mii)) return L"";
    std::wstring s = buf;
    std::wstring out;
    for (wchar_t c : s) if (c != L'&') out += c;
    return out;
}

static bool MatchAction(const std::wstring &t, const std::wstring &action)
{
    std::wstring lower = t;
    ToLower(lower);
    if (action == L"extracthere")
        return lower.find(L"extract here") != std::wstring::npos || t.find(L"解压到当前文件夹") != std::wstring::npos;
    if (action == L"extractto")
        return (t.find(L"解压到 \"") != std::wstring::npos || t.find(L"解压到 “") != std::wstring::npos ||
                t.find(L"解压到 ") == 0) &&
               t.find(L"当前文件夹") == std::wstring::npos && t.find(L"指定文件夹") == std::wstring::npos &&
               lower.find(L"extract here") == std::wstring::npos && lower.find(L"extract files") == std::wstring::npos;
    if (action == L"extractdialog")
        return lower.find(L"extract files") != std::wstring::npos || t.find(L"解压到指定文件夹") != std::wstring::npos;
    if (action == L"test")
        return lower.find(L"test archive") != std::wstring::npos || t.find(L"测试压缩包") != std::wstring::npos;
    if (action == L"adddialog")
        return (lower.find(L"add to archive") != std::wstring::npos || t.find(L"添加到压缩包") != std::wstring::npos) &&
               lower.find(L"e-mail") == std::wstring::npos && t.find(L"E-mail") == std::wstring::npos && t.find(L"邮件") == std::wstring::npos;
    if (action == L"add7z")
        return (t.find(L"添加到 \"") != std::wstring::npos || t.find(L"添加到 “") != std::wstring::npos ||
                lower.find(L"add to \"") != std::wstring::npos) &&
               lower.find(L".7z") != std::wstring::npos &&
               lower.find(L"e-mail") == std::wstring::npos && t.find(L"邮件") == std::wstring::npos;
    return false;
}

static UINT FindActionRecursive(HMENU hMenu, const std::wstring &action, std::wstring *outText, int depth = 0)
{
    int count = GetMenuItemCount(hMenu);
    for (int i = 0; i < count; i++)
    {
        MENUITEMINFOW mii = { 0 };
        mii.cbSize = sizeof(mii);
        mii.fMask = MIIM_FTYPE | MIIM_SUBMENU | MIIM_ID;
        if (!GetMenuItemInfoW(hMenu, i, TRUE, &mii)) continue;
        if (mii.fType & MFT_SEPARATOR) continue;
        if (mii.wID == 0) continue;
        std::wstring t = GetItemText(hMenu, i);
        if (t.empty()) continue;
        if (mii.hSubMenu != NULL)
        {
            // 进入“简单压缩”级联菜单（不进入 CRC SHA 等子菜单）
            if (depth < 2 && t != L"CRC SHA" && t.find(L"CRC") != 0)
            {
                UINT id = FindActionRecursive(mii.hSubMenu, action, outText, depth + 1);
                if (id != 0) return id;
            }
            continue;
        }
        if (MatchAction(t, action))
        {
            if (outText) *outText = t;
            return mii.wID;
        }
    }
    return 0;
}

static int FindCrcShaSubItem(HMENU hMenu, UINT *outId, std::wstring *outText)
{
    int count = GetMenuItemCount(hMenu);
    for (int i = 0; i < count; i++)
    {
        MENUITEMINFOW mii = { 0 };
        mii.cbSize = sizeof(mii);
        mii.fMask = MIIM_FTYPE | MIIM_SUBMENU;
        if (!GetMenuItemInfoW(hMenu, i, TRUE, &mii)) continue;
        if (mii.fType & MFT_SEPARATOR) continue;
        std::wstring t = GetItemText(hMenu, i);
        if (mii.hSubMenu)
        {
            HMENU sub = mii.hSubMenu;
            if (t == L"CRC SHA" || t.find(L"CRC") == 0)
            {
                int n = GetMenuItemCount(sub);
                for (int j = 0; j < n; j++)
                {
                    MENUITEMINFOW cmi = { 0 };
                    cmi.cbSize = sizeof(cmi);
                    cmi.fMask = MIIM_FTYPE | MIIM_ID;
                    if (!GetMenuItemInfoW(sub, j, TRUE, &cmi)) continue;
                    if (cmi.fType & MFT_SEPARATOR) continue;
                    std::wstring st = GetItemText(sub, j);
                    std::wstring sl = st;
                    ToLower(sl);
                    if (sl == L"sha-256")
                    {
                        *outId = cmi.wID;
                        if (outText) *outText = st;
                        return j;
                    }
                }
            }
            else
            {
                int r = FindCrcShaSubItem(sub, outId, outText);
                if (r >= 0) return r;
            }
        }
    }
    return -1;
}

static int DumpMenuRecursive(HMENU hMenu)
{
    int leaves = 0;
    int count = GetMenuItemCount(hMenu);
    for (int i = 0; i < count; i++)
    {
        MENUITEMINFOW mii = { 0 };
        mii.cbSize = sizeof(mii);
        mii.fMask = MIIM_FTYPE | MIIM_SUBMENU | MIIM_ID;
        if (!GetMenuItemInfoW(hMenu, i, TRUE, &mii)) continue;
        if (mii.fType & MFT_SEPARATOR) continue;
        std::wstring t = GetItemText(hMenu, i);
        if (t.empty()) continue;
        int len = WideCharToMultiByte(CP_UTF8, 0, t.c_str(), (int)t.size(), NULL, 0, NULL, NULL);
        std::string u8(len, '\0');
        WideCharToMultiByte(CP_UTF8, 0, t.c_str(), (int)t.size(), &u8[0], len, NULL, NULL);
        if (mii.hSubMenu)
        {
            printf("MENU=[%s]\n", u8.c_str());
            leaves += DumpMenuRecursive(mii.hSubMenu);
        }
        else
        {
            printf("LEAF=[%s]\n", u8.c_str());
            leaves++;
        }
    }
    return leaves;
}

static HGLOBAL MakeDrop(std::vector<std::wstring> paths)
{
    size_t chars = 1;
    for (auto &p : paths) chars += p.size() + 1;
    size_t bytes = sizeof(DROPFILES) + chars * sizeof(wchar_t);
    HGLOBAL h = GlobalAlloc(GHND, bytes);
    if (!h) return NULL;
    DROPFILES *df = (DROPFILES*)GlobalLock(h);
    df->pFiles = sizeof(DROPFILES);
    df->fWide = TRUE;
    wchar_t *p = (wchar_t*)((BYTE*)df + sizeof(DROPFILES));
    for (auto &s : paths)
    {
        memcpy(p, s.c_str(), (s.size() + 1) * sizeof(wchar_t));
        p += s.size() + 1;
    }
    *p = 0;
    GlobalUnlock(h);
    return h;
}

// 最小 IDataObject：仅提供 CF_HDROP，供 IShellExtInit::Initialize 使用。
class DropDataObject : public IDataObject
{
    LONG _ref;
    HGLOBAL _hDrop;
public:
    DropDataObject(HGLOBAL hDrop) : _ref(1), _hDrop(hDrop) {}
    ~DropDataObject() { if (_hDrop) GlobalFree(_hDrop); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void **ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IDataObject) { *ppv = this; AddRef(); return S_OK; }
        *ppv = NULL;
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&_ref); }
    ULONG STDMETHODCALLTYPE Release() override
    {
        LONG r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return r;
    }
    HRESULT STDMETHODCALLTYPE GetData(FORMATETC *p, STGMEDIUM *s) override
    {
        if (!p || !s) return E_POINTER;
        if (p->cfFormat != CF_HDROP || !(p->tymed & TYMED_HGLOBAL)) return DV_E_FORMATETC;
        SIZE_T sz = GlobalSize(_hDrop);
        HGLOBAL copy = GlobalAlloc(GHND, sz);
        if (!copy) return E_OUTOFMEMORY;
        void *src = GlobalLock(_hDrop), *dst = GlobalLock(copy);
        if (!src || !dst) { if (src) GlobalUnlock(_hDrop); if (dst) GlobalUnlock(copy); GlobalFree(copy); return E_OUTOFMEMORY; }
        memcpy(dst, src, sz);
        GlobalUnlock(_hDrop); GlobalUnlock(copy);
        s->tymed = TYMED_HGLOBAL;
        s->hGlobal = copy;
        s->pUnkForRelease = NULL;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetDataHere(FORMATETC*, STGMEDIUM*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE QueryGetData(FORMATETC *p) override
    {
        if (p && p->cfFormat == CF_HDROP && (p->tymed & TYMED_HGLOBAL)) return S_OK;
        return DV_E_FORMATETC;
    }
    HRESULT STDMETHODCALLTYPE GetCanonicalFormatEtc(FORMATETC*, FORMATETC*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE SetData(FORMATETC*, STGMEDIUM*, BOOL) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE EnumFormatEtc(DWORD, IEnumFORMATETC**) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE DAdvise(FORMATETC*, DWORD, IAdviseSink*, DWORD*) override { return OLE_E_ADVISENOTSUPPORTED; }
    HRESULT STDMETHODCALLTYPE DUnadvise(DWORD) override { return OLE_E_ADVISENOTSUPPORTED; }
    HRESULT STDMETHODCALLTYPE EnumDAdvise(IEnumSTATDATA**) override { return OLE_E_ADVISENOTSUPPORTED; }
};

int wmain(int argc, wchar_t **argv)
{
    if (argc < 4)
    {
        fwprintf(stderr, L"usage: ShellExtTest <7-zip.dll> dump|invoke <action> <paths...>\n");
        return 2;
    }
    OleInitialize(NULL);
    int exitCode = 0;
    HMODULE mod = LoadLibraryW(argv[1]);
    if (!mod) { fwprintf(stderr, L"LOAD_FAIL %lu\n", GetLastError()); return 4; }
    typedef HRESULT (STDAPICALLTYPE *DllGetClassObjectFn)(REFCLSID, REFIID, LPVOID*);
    DllGetClassObjectFn getCls = (DllGetClassObjectFn)GetProcAddress(mod, "DllGetClassObject");
    if (!getCls) { fwprintf(stderr, L"NO_DLLGETCLASSOBJECT\n"); return 4; }
    IClassFactory *factory = NULL;
    HRESULT hr = getCls(CLSID_ZipShellExt, IID_IClassFactory, (void**)&factory);
    if (FAILED(hr) || !factory) { fwprintf(stderr, L"GET_CLASS_FAIL 0x%08lX\n", (unsigned long)hr); return 4; }
    IContextMenu *cm = NULL;
    hr = factory->CreateInstance(NULL, IID_IContextMenu, (void**)&cm);
    factory->Release();
    if (FAILED(hr) || !cm) { fwprintf(stderr, L"CREATE_INSTANCE_FAIL 0x%08lX\n", (unsigned long)hr); return 4; }
    IShellExtInit *sei = NULL;
    hr = cm->QueryInterface(IID_IShellExtInit, (void**)&sei);
    if (FAILED(hr) || !sei) { fwprintf(stderr, L"QI_INIT_FAIL 0x%08lX\n", (unsigned long)hr); cm->Release(); return 4; }

    bool isInvoke = _wcsicmp(argv[2], L"invoke") == 0;
    std::vector<std::wstring> paths;
    int pathStart = isInvoke ? 4 : 3;
    for (int i = pathStart; i < argc; i++) paths.push_back(argv[i]);
    HGLOBAL drop = MakeDrop(paths);
    DropDataObject *dataObj = new DropDataObject(drop);
    hr = sei->Initialize(NULL, dataObj, NULL);
    sei->Release();
    dataObj->Release();
    if (FAILED(hr)) { fwprintf(stderr, L"INIT_FAIL 0x%08lX\n", (unsigned long)hr); cm->Release(); return 4; }

    const UINT idCmdFirst = 1;
    const UINT idCmdLast = 0x7FFF;
    HMENU hMenu = CreatePopupMenu();
    hr = cm->QueryContextMenu(hMenu, 0, idCmdFirst, idCmdLast, CMF_NORMAL);
    if (FAILED(hr)) { fwprintf(stderr, L"QUERY_MENU_FAIL 0x%08lX\n", (unsigned long)hr); cm->Release(); return 4; }

    if (_wcsicmp(argv[2], L"dump") == 0 && !paths.empty())
    {
        printf("COUNT=%d\n", GetMenuItemCount(hMenu));
        int leaves = DumpMenuRecursive(hMenu);
        printf("REALCOUNT=%d\n", leaves);
    }
    else if (_wcsicmp(argv[2], L"invoke") == 0 && argc >= 5)
    {
        std::wstring action = argv[3];
        UINT cmdId = 0;
        std::wstring text;
        if (action == L"sha256")
        {
            if (FindCrcShaSubItem(hMenu, &cmdId, &text) < 0)
            {
                fwprintf(stderr, L"ITEM_NOT_FOUND action=sha256\n");
                exitCode = 5;
            }
        }
        else
        {
            cmdId = FindActionRecursive(hMenu, action, &text);
            if (cmdId == 0)
            {
                fwprintf(stderr, L"ITEM_NOT_FOUND action=%s\n", action.c_str());
                exitCode = 5;
            }
        }
        if (exitCode == 0)
        {
            if (cmdId < idCmdFirst) { fwprintf(stderr, L"BAD_CMD_ID %u\n", cmdId); exitCode = 6; }
            else
            {
                CMINVOKECOMMANDINFOEX ci = { 0 };
                ci.cbSize = sizeof(ci);
                ci.fMask = CMIC_MASK_UNICODE;
                ci.hwnd = NULL;
                ci.lpVerb = MAKEINTRESOURCEA(cmdId - idCmdFirst);
                ci.lpVerbW = MAKEINTRESOURCEW(cmdId - idCmdFirst);
                ci.nShow = SW_SHOWNORMAL;
                ci.lpDirectoryW = NULL;
                ULONGLONG t0 = GetTickCount64();
                hr = cm->InvokeCommand((LPCMINVOKECOMMANDINFO)&ci);
                ULONGLONG elapsed = GetTickCount64() - t0;
                std::wstring lower = text;
                ToLower(lower);
                int len = WideCharToMultiByte(CP_UTF8, 0, text.c_str(), (int)text.size(), NULL, 0, NULL, NULL);
                std::string u8(len, '\0');
                WideCharToMultiByte(CP_UTF8, 0, text.c_str(), (int)text.size(), &u8[0], len, NULL, NULL);
                printf("INVOKED action=%ls id=%u hr=0x%08lX elapsed_ms=%llu text=[%s]\n",
                       action.c_str(), cmdId - idCmdFirst, (unsigned long)hr, (unsigned long long)elapsed, u8.c_str());
                if (FAILED(hr)) exitCode = 7;
            }
        }
    }
    else
    {
        fwprintf(stderr, L"BAD_ARGS\n");
        exitCode = 2;
    }
    DestroyMenu(hMenu);
    cm->Release();
    return exitCode;
}
