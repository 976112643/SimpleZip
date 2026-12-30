// SimpleZipModernMenu.dll
// Win11 现代右键菜单 IExplorerCommand 实现（与经典 7-zip.dll / IContextMenu 完全独立）。
// 由稀疏 MSIX 清单通过 windows.comServer 注册；动态根据选中项显示 打开/解压/压缩 命令。
#include <windows.h>
#include <shlobj.h>
#include <shobjidl_core.h>
#include <shlwapi.h>
#include <stdarg.h>
#include <string>
#include <vector>

#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "user32.lib")

namespace {

HMODULE g_hModule = nullptr;
volatile LONG g_cDllRef = 0;

const CLSID CLSID_OpenArchive    = { 0xA507CBAB, 0xAB70, 0x4535, { 0x8D, 0x4A, 0x22, 0x0C, 0x07, 0x6B, 0x7E, 0x23 } };
const CLSID CLSID_ExtractHere    = { 0x26E4E485, 0x3040, 0x4294, { 0xB9, 0xF9, 0xF5, 0xA4, 0x03, 0x26, 0x43, 0x0D } };
const CLSID CLSID_ExtractTo      = { 0xE611BDBB, 0x5B07, 0x469A, { 0xB5, 0xF6, 0xCE, 0x02, 0x55, 0x99, 0xDE, 0x95 } };
const CLSID CLSID_CompressDialog = { 0xF4A41948, 0xEC08, 0x4346, { 0xA4, 0xDD, 0x22, 0x2A, 0x64, 0x16, 0x77, 0x11 } };
const CLSID CLSID_CompressZip    = { 0x39D2443F, 0x04E9, 0x4173, { 0x9C, 0xBD, 0x99, 0xCB, 0xCA, 0x2D, 0x4A, 0x1D } };

enum CommandKind {
    CmdOpenArchive = 0,
    CmdExtractHere,
    CmdExtractTo,
    CmdCompressDialog,
    CmdCompressZip
};

const wchar_t* const kArchiveExts[] = {
    L".7z", L".zip", L".rar", L".tar", L".gz", L".tgz", L".bz2", L".tbz",
    L".tbz2", L".xz", L".txz", L".cab", L".iso", L".wim", L".lzh", L".arj",
    L".cpio", L".deb", L".rpm", L".vhd", L".vhdx", L".dmg", L".msi", L".001"
};

std::wstring ToLower(const std::wstring& s) {
    std::wstring out = s;
    if (!out.empty()) CharLowerBuffW(&out[0], (DWORD)out.size());
    return out;
}

bool EndsWithI(const std::wstring& value, const wchar_t* suffix) {
    size_t n = wcslen(suffix);
    if (value.size() < n) return false;
    return _wcsicmp(value.c_str() + value.size() - n, suffix) == 0;
}

bool IsArchivePath(const std::wstring& path) {
    if (path.empty()) return false;
    std::wstring lower = ToLower(path);
    for (const wchar_t* ext : kArchiveExts) {
        if (EndsWithI(lower, ext)) return true;
    }
    return false;
}

std::wstring QuoteArg(const std::wstring& value) {
    std::wstring out = L"\"";
    for (wchar_t c : value) {
        if (c == L'"') out += L'\\';
        out += c;
    }
    out += L"\"";
    return out;
}

std::wstring GetModuleFilePath() {
    wchar_t buf[32768] = { 0 };
    DWORD n = GetModuleFileNameW(g_hModule, buf, (DWORD)(sizeof(buf) / sizeof(buf[0])));
    if (n == 0 || n >= sizeof(buf) / sizeof(buf[0])) return L"";
    std::wstring path(buf, n);
    if (path.size() >= 4 && path.compare(0, 4, L"\\\\?\\") == 0) path = path.substr(4);
    return path;
}

std::wstring GetModuleDirectory() {
    std::wstring path = GetModuleFilePath();
    size_t pos = path.find_last_of(L"\\/");
    return pos == std::wstring::npos ? std::wstring() : path.substr(0, pos);
}

std::wstring GetLogPath() {
    wchar_t local[MAX_PATH * 2] = { 0 };
    if (FAILED(SHGetFolderPathW(nullptr, CSIDL_LOCAL_APPDATA, nullptr, SHGFP_TYPE_CURRENT, local))) return L"";
    std::wstring dir = std::wstring(local) + L"\\SimpleZip\\logs";
    SHCreateDirectoryExW(nullptr, dir.c_str(), nullptr);
    return dir + L"\\simplezip.log";
}

void LogModern(const wchar_t* fmt, ...) {
    wchar_t msg[2048];
    va_list ap;
    va_start(ap, fmt);
    _vsnwprintf_s(msg, _countof(msg), _TRUNCATE, fmt, ap);
    va_end(ap);

    SYSTEMTIME st;
    GetLocalTime(&st);
    wchar_t line[4096];
    _snwprintf_s(line, _countof(line), _TRUNCATE,
        L"%04d-%02d-%02d %02d:%02d:%02d.%03d [INFO] [ModernMenu] %s\r\n",
        st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond, st.wMilliseconds, msg);

    std::wstring logPath = GetLogPath();
    if (logPath.empty()) return;
    int bytes = WideCharToMultiByte(CP_UTF8, 0, line, -1, nullptr, 0, nullptr, nullptr);
    if (bytes <= 1) return;
    std::string utf8((size_t)bytes - 1, '\0');
    WideCharToMultiByte(CP_UTF8, 0, line, -1, &utf8[0], bytes, nullptr, nullptr);

    HANDLE h = CreateFileW(logPath.c_str(), FILE_APPEND_DATA | SYNCHRONIZE,
        FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_ALWAYS,
        FILE_ATTRIBUTE_NORMAL, nullptr);
    if (h == INVALID_HANDLE_VALUE) return;
    DWORD written = 0;
    WriteFile(h, utf8.data(), (DWORD)utf8.size(), &written, nullptr);
    CloseHandle(h);
}

struct SelectionInfo {
    DWORD count = 0;
    std::vector<std::wstring> paths;
    std::vector<bool> folders;
    bool allFilesystem = false;
    bool allArchiveFiles = false;
};

HRESULT ReadSelection(IShellItemArray* items, SelectionInfo& info) {
    info = SelectionInfo();
    if (!items) return S_FALSE;
    items->GetCount(&info.count);
    if (info.count == 0) return S_FALSE;
    info.allFilesystem = true;
    info.allArchiveFiles = true;
    for (DWORD i = 0; i < info.count; ++i) {
        IShellItem* item = nullptr;
        HRESULT hr = items->GetItemAt(i, &item);
        if (FAILED(hr) || !item) return hr;
        SFGAOF attrs = 0;
        hr = item->GetAttributes(SFGAO_FOLDER | SFGAO_FILESYSTEM, &attrs);
        if (FAILED(hr)) { item->Release(); return hr; }
        bool isFolderByShell = (attrs & SFGAO_FOLDER) != 0;
        PWSTR path = nullptr;
        hr = item->GetDisplayName(SIGDN_FILESYSPATH, &path);
        std::wstring s;
        if (SUCCEEDED(hr) && path) {
            s.assign(path);
            CoTaskMemFree(path);
        }
        item->Release();
        if (s.empty()) { info.allFilesystem = false; info.allArchiveFiles = false; continue; }
        // .zip/.7z 等压缩文件在 Shell 属性里可能带 SFGAO_FOLDER（压缩文件夹），必须用文件系统属性判定真实目录
        bool isFolder = isFolderByShell;
        DWORD fa = GetFileAttributesW(s.c_str());
        if (fa != INVALID_FILE_ATTRIBUTES) isFolder = (fa & FILE_ATTRIBUTE_DIRECTORY) != 0;
        info.paths.push_back(s);
        info.folders.push_back(isFolder);
        if (isFolder || !IsArchivePath(s)) info.allArchiveFiles = false;
    }
    info.allFilesystem = info.paths.size() == info.count;
    return S_OK;
}

std::wstring BuildArchivePath(const std::vector<std::wstring>& paths) {
    if (paths.empty()) return L"";
    std::wstring first = paths[0];
    while (first.size() > 3 && (first.back() == L'\\' || first.back() == L'/')) first.pop_back();
    bool isDir = GetFileAttributesW(first.c_str()) != INVALID_FILE_ATTRIBUTES &&
                 (GetFileAttributesW(first.c_str()) & FILE_ATTRIBUTE_DIRECTORY) != 0;
    std::wstring parent;
    std::wstring base;
    size_t slash = first.find_last_of(L"\\/");
    if (isDir) {
        parent = slash == std::wstring::npos ? L"" : first.substr(0, slash);
        base = slash == std::wstring::npos ? first : first.substr(slash + 1);
    } else {
        parent = slash == std::wstring::npos ? L"" : first.substr(0, slash);
        base = slash == std::wstring::npos ? first : first.substr(slash + 1);
        size_t dot = base.find_last_of(L'.');
        if (dot != std::wstring::npos && dot > 0) base = base.substr(0, dot);
    }
    if (paths.size() > 1) {
        parent = slash == std::wstring::npos ? L"" : first.substr(0, slash);
        size_t ps = parent.find_last_of(L"\\/");
        base = ps == std::wstring::npos ? parent : parent.substr(ps + 1);
    }
    if (base.empty()) base = L"压缩包";
    return parent.empty() ? (base + L".zip") : (parent + L"\\" + base + L".zip");
}

bool CanShow(const CommandKind kind, const SelectionInfo& info) {
    if (info.count == 0 || !info.allFilesystem) return false;
    switch (kind) {
        case CmdOpenArchive:
            return info.count == 1 && !info.folders[0] && IsArchivePath(info.paths[0]);
        case CmdExtractHere:
        case CmdExtractTo:
            return info.count == 1 && !info.folders[0] && IsArchivePath(info.paths[0]);
        case CmdCompressDialog:
        case CmdCompressZip:
            return info.paths.size() == info.count && !info.paths.empty();
    }
    return false;
}

} // namespace

class ModernCommand final : public IExplorerCommand {
public:
    explicit ModernCommand(CommandKind kind) : m_ref(1), m_kind(kind) { InterlockedIncrement(&g_cDllRef); }
    ~ModernCommand() { InterlockedDecrement(&g_cDllRef); }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IExplorerCommand)) {
            *ppv = static_cast<IExplorerCommand*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return (ULONG)InterlockedIncrement(&m_ref); }
    ULONG STDMETHODCALLTYPE Release() override {
        LONG c = InterlockedDecrement(&m_ref);
        if (c == 0) delete this;
        return (ULONG)c;
    }

    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray*, LPWSTR* ppszName) override {
        if (!ppszName) return E_POINTER;
        const wchar_t* title = L"简单压缩";
        switch (m_kind) {
            case CmdOpenArchive: title = L"用简单压缩打开"; break;
            case CmdExtractHere: title = L"解压到当前文件夹"; break;
            case CmdExtractTo: title = L"解压到…"; break;
            case CmdCompressDialog: title = L"添加到压缩包…"; break;
            case CmdCompressZip: title = L"压缩为 ZIP"; break;
        }
        return SHStrDupW(title, ppszName);
    }

    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray*, LPWSTR* ppszIcon) override {
        if (!ppszIcon) return E_POINTER;
        *ppszIcon = nullptr;
        // Explorer 在 Win11 现代菜单中不会以 DLL 目录为基准解析相对图标路径，必须返回绝对路径 + 资源 ID。
        std::wstring dllPath = GetModuleFilePath();
        if (!dllPath.empty()) {
            std::wstring icon = dllPath + L",-101";
            HRESULT hr = SHStrDupW(icon.c_str(), ppszIcon);
            if (SUCCEEDED(hr)) return hr;
        }
        std::wstring dir = GetModuleDirectory();
        if (!dir.empty()) {
            std::wstring ico = dir + L"\\icons\\style1.ico";
            if (GetFileAttributesW(ico.c_str()) != INVALID_FILE_ATTRIBUTES) {
                HRESULT hr = SHStrDupW(ico.c_str(), ppszIcon);
                if (SUCCEEDED(hr)) return hr;
            }
        }
        return SHStrDupW(L"SimpleZipModernMenu.dll,-101", ppszIcon);
    }

    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray*, LPWSTR* ppszInfotip) override {
        if (ppszInfotip) *ppszInfotip = nullptr;
        return E_NOTIMPL;
    }

    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID* pguidCommandName) override {
        if (!pguidCommandName) return E_POINTER;
        *pguidCommandName = GUID_NULL;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* pCmdState) override {
        if (!pCmdState) return E_POINTER;
        *pCmdState = ECS_HIDDEN;
        SelectionInfo info;
        if (FAILED(ReadSelection(items, info))) return S_OK;
        if (CanShow(m_kind, info)) *pCmdState = ECS_ENABLED;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray* items, IBindCtx*) override {
        SelectionInfo info;
        if (FAILED(ReadSelection(items, info)) || !CanShow(m_kind, info)) return S_OK;

        std::wstring exeDir = GetModuleDirectory();
        std::wstring exePath = exeDir + L"\\SimpleZip.exe";
        std::wstring args;
        switch (m_kind) {
            case CmdOpenArchive:
                args = QuoteArg(info.paths[0]);
                break;
            case CmdExtractHere:
                args = L"x " + QuoteArg(info.paths[0]);
                break;
            case CmdExtractTo:
                args = L"x -ad " + QuoteArg(info.paths[0]);
                break;
            case CmdCompressDialog:
            case CmdCompressZip: {
                std::wstring archive = BuildArchivePath(info.paths);
                args = (m_kind == CmdCompressZip ? L"a -tzip " : L"a -ad ") + QuoteArg(archive);
                for (const auto& p : info.paths) args += L" " + QuoteArg(p);
                break;
            }
        }

        std::wstring cmdLine = QuoteArg(exePath) + (args.empty() ? L"" : L" " + args);
        LogModern(L"Invoke kind=%d items=%lu exe=[%ls] args=[%ls]",
            (int)m_kind, info.count, exePath.c_str(), args.c_str());

        std::vector<wchar_t> mutableCmd(cmdLine.begin(), cmdLine.end());
        mutableCmd.push_back(L'\0');
        STARTUPINFOW si = { sizeof(si) };
        PROCESS_INFORMATION pi = { 0 };
        BOOL ok = CreateProcessW(exePath.c_str(), mutableCmd.data(), nullptr, nullptr, FALSE, 0, nullptr,
            exeDir.empty() ? nullptr : exeDir.c_str(), &si, &pi);
        if (ok) {
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            LogModern(L"CreateProcess OK pid=%lu", pi.dwProcessId);
        } else {
            DWORD err = GetLastError();
            LogModern(L"CreateProcess FAILED err=%lu exe=[%ls]", err, exePath.c_str());
            return HRESULT_FROM_WIN32(err);
        }
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS* pFlags) override {
        if (!pFlags) return E_POINTER;
        *pFlags = ECF_DEFAULT;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand** ppEnum) override {
        if (ppEnum) *ppEnum = nullptr;
        return E_NOTIMPL;
    }

private:
    LONG m_ref;
    CommandKind m_kind;
};

class ModernCommandFactory final : public IClassFactory {
public:
    explicit ModernCommandFactory(CommandKind kind) : m_ref(1), m_kind(kind) { InterlockedIncrement(&g_cDllRef); }
    ~ModernCommandFactory() { InterlockedDecrement(&g_cDllRef); }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory)) {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return (ULONG)InterlockedIncrement(&m_ref); }
    ULONG STDMETHODCALLTYPE Release() override {
        LONG c = InterlockedDecrement(&m_ref);
        if (c == 0) delete this;
        return (ULONG)c;
    }
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override {
        if (outer) return CLASS_E_NOAGGREGATION;
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        auto* cmd = new (std::nothrow) ModernCommand(m_kind);
        if (!cmd) return E_OUTOFMEMORY;
        HRESULT hr = cmd->QueryInterface(riid, ppv);
        cmd->Release();
        return hr;
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override {
        if (lock) InterlockedIncrement(&g_cDllRef);
        else InterlockedDecrement(&g_cDllRef);
        return S_OK;
    }

private:
    LONG m_ref;
    CommandKind m_kind;
};

static bool ResolveCommandKind(REFCLSID clsid, CommandKind& kind) {
    if (IsEqualCLSID(clsid, CLSID_OpenArchive)) { kind = CmdOpenArchive; return true; }
    if (IsEqualCLSID(clsid, CLSID_ExtractHere)) { kind = CmdExtractHere; return true; }
    if (IsEqualCLSID(clsid, CLSID_ExtractTo)) { kind = CmdExtractTo; return true; }
    if (IsEqualCLSID(clsid, CLSID_CompressDialog)) { kind = CmdCompressDialog; return true; }
    if (IsEqualCLSID(clsid, CLSID_CompressZip)) { kind = CmdCompressZip; return true; }
    return false;
}

BOOL WINAPI DllMain(HINSTANCE hinst, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_hModule = hinst;
        DisableThreadLibraryCalls(hinst);
    }
    return TRUE;
}

extern "C" HRESULT WINAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, void** ppv) {
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    CommandKind kind;
    if (!ResolveCommandKind(rclsid, kind)) return CLASS_E_CLASSNOTAVAILABLE;
    auto* factory = new (std::nothrow) ModernCommandFactory(kind);
    if (!factory) return E_OUTOFMEMORY;
    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}

extern "C" HRESULT WINAPI DllCanUnloadNow() {
    return g_cDllRef == 0 ? S_OK : S_FALSE;
}

extern "C" HRESULT WINAPI DllRegisterServer() {
    LogModern(L"DllRegisterServer (packaged manifest registration; no registry changes)");
    return S_OK;
}

extern "C" HRESULT WINAPI DllUnregisterServer() {
    return S_OK;
}