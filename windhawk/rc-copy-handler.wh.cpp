// ==WindhawkMod==
// @id              rc-copy-handler
// @name            rc as the default copy handler
// @description     Explorer's copy and move (paste, drag and drop) run in rc.exe - robocopy with a progress window
// @version         1.0
// @author          MikeLBN
// @include         explorer.exe
// @architecture    x86-64
// @compilerOptions -lole32 -lshell32 -lshlwapi -luuid
// ==/WindhawkMod==

// ==WindhawkModReadme==
/*
# rc as the default copy handler

When you paste or drag files in Explorer, the copy or move is done by
**rc.exe** (robocopy with its own progress window, queue, pause and
"files already exist" dialog) instead of Explorer's copy dialog.

Get rc.exe from its releases and set its path in the settings below.

Explorer still does everything else itself:
- pasting into the same folder (the "- Copy" duplicates)
- Recycle Bin, delete, rename, new items, properties
- zip folders, phones, libraries and other special locations
- moves on the same drive (Explorer does those instantly) - unless you turn
  on "Same-drive moves too"

Disable the mod in Windhawk to go back to Explorer's own copying at once.
*/
// ==/WindhawkModReadme==

// ==WindhawkModSettings==
/*
- rcPath: C:\Tools\rc\rc.exe
  $name: Path to rc.exe
- handleCopy: true
  $name: Copy with rc
- handleMove: true
  $name: Move with rc
- sameDriveMoves: false
  $name: Same-drive moves too
  $description: Normally left to Explorer, which only renames them (instant)
- onlyNetwork: false
  $name: Only when the destination is a network folder
  $description: e.g. \\server\share - local copies stay with Explorer
*/
// ==/WindhawkModSettings==

// How it works: Explorer does every copy/move through the shell's IFileOperation object.
// The mod creates one such object at start to find its methods, and hooks them:
//   CopyItem(s) / MoveItem(s)  -> remember the items and the destination
//   any other operation        -> mark this operation "leave it to Explorer"
//   PerformOperations          -> if it is a plain copy or move between file system
//                                 folders, start rc.exe and report success; otherwise run
//                                 Explorer's own code
// rc.exe gets the items in a temporary list file (rc-list-*.txt, deleted by rc.exe).

#include <windows.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <shlwapi.h>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>

// ------------------------------------------------------------------ settings
struct ModSettings {
    std::wstring rcPath;
    bool handleCopy = true;
    bool handleMove = true;
    bool sameDriveMoves = false;
    bool onlyNetwork = false;
};
static ModSettings g_settings;
static std::mutex g_settingsLock;          // settings can change while Explorer is copying

static void LoadSettings()
{
    ModSettings s;
    PCWSTR path = Wh_GetStringSetting(L"rcPath");
    s.rcPath = path ? path : L"";
    Wh_FreeStringSetting(path);
    while (!s.rcPath.empty() && (s.rcPath.back() == L'"' || s.rcPath.back() == L' ')) s.rcPath.pop_back();
    while (!s.rcPath.empty() && (s.rcPath.front() == L'"' || s.rcPath.front() == L' ')) s.rcPath.erase(0, 1);
    s.handleCopy = Wh_GetIntSetting(L"handleCopy") != 0;
    s.handleMove = Wh_GetIntSetting(L"handleMove") != 0;
    s.sameDriveMoves = Wh_GetIntSetting(L"sameDriveMoves") != 0;
    s.onlyNetwork = Wh_GetIntSetting(L"onlyNetwork") != 0;
    std::lock_guard<std::mutex> guard(g_settingsLock);
    g_settings = s;
}

static ModSettings CurrentSettings()
{
    std::lock_guard<std::mutex> guard(g_settingsLock);
    return g_settings;
}

// ------------------------------------------------------------------ per-operation state
enum class Kind { None, Copy, Move };

struct OpState {
    Kind kind = Kind::None;
    bool explorerOnly = false;          // something we don't handle is queued
    std::wstring dest;
    std::vector<std::wstring> items;
};

static std::mutex g_lock;
static std::unordered_map<void*, OpState> g_ops;

static void MarkExplorerOnly(void* op)
{
    std::lock_guard<std::mutex> guard(g_lock);
    g_ops[op].explorerOnly = true;
}

static bool FileSystemPath(IShellItem* item, std::wstring& out)
{
    if (!item) return false;
    PWSTR p = nullptr;
    if (FAILED(item->GetDisplayName(SIGDN_FILESYSPATH, &p)) || !p) return false;
    out = p;
    CoTaskMemFree(p);
    return !out.empty();
}

// IFileOperation::CopyItems/MoveItems take IShellItemArray, IDataObject, IEnumShellItems or IPersistIDList
static bool CollectItems(IUnknown* punk, std::vector<std::wstring>& out)
{
    if (!punk) return false;
    IShellItemArray* arr = nullptr;
    if (FAILED(punk->QueryInterface(IID_PPV_ARGS(&arr))))
    {
        IDataObject* data = nullptr;
        if (SUCCEEDED(punk->QueryInterface(IID_PPV_ARGS(&data))))
        {
            SHCreateShellItemArrayFromDataObject(data, IID_PPV_ARGS(&arr));
            data->Release();
        }
    }
    if (arr)
    {
        DWORD count = 0;
        bool ok = SUCCEEDED(arr->GetCount(&count)) && count > 0;
        for (DWORD i = 0; ok && i < count; i++)
        {
            IShellItem* item = nullptr;
            std::wstring path;
            ok = SUCCEEDED(arr->GetItemAt(i, &item)) && FileSystemPath(item, path);
            if (item) item->Release();
            if (ok) out.push_back(path);
        }
        arr->Release();
        return ok;
    }
    IEnumShellItems* en = nullptr;
    if (SUCCEEDED(punk->QueryInterface(IID_PPV_ARGS(&en))))
    {
        bool ok = true, any = false;
        IShellItem* item = nullptr;
        while (ok && en->Next(1, &item, nullptr) == S_OK)
        {
            std::wstring path;
            ok = FileSystemPath(item, path);
            item->Release();
            if (ok) { out.push_back(path); any = true; }
        }
        en->Release();
        return ok && any;
    }
    IShellItem* single = nullptr;
    if (SUCCEEDED(punk->QueryInterface(IID_PPV_ARGS(&single))))
    {
        std::wstring path;
        bool ok = FileSystemPath(single, path);
        single->Release();
        if (ok) out.push_back(path);
        return ok;
    }
    return false;
}

static void Record(void* op, Kind kind, bool ok, const std::vector<std::wstring>& items, IShellItem* dest, bool renamed)
{
    std::wstring destPath;
    bool destOk = FileSystemPath(dest, destPath);
    std::lock_guard<std::mutex> guard(g_lock);
    OpState& st = g_ops[op];
    if (!ok || !destOk || renamed || (st.kind != Kind::None && (st.kind != kind || st.dest != destPath)))
    {
        st.explorerOnly = true;
        return;
    }
    st.kind = kind;
    st.dest = destPath;
    st.items.insert(st.items.end(), items.begin(), items.end());
}

// ------------------------------------------------------------------ decision + launching rc.exe
static std::wstring ParentOf(const std::wstring& p)
{
    std::wstring t = p;
    while (t.size() > 3 && t.back() == L'\\') t.pop_back();
    size_t slash = t.find_last_of(L'\\');
    return slash == std::wstring::npos ? L"" : t.substr(0, slash);
}

static std::wstring VolumeOf(const std::wstring& p)
{
    wchar_t vol[MAX_PATH] = {};
    if (!GetVolumePathNameW(p.c_str(), vol, MAX_PATH)) return L"";
    return vol;
}

static bool IsNetwork(const std::wstring& p)
{
    if (p.rfind(L"\\\\", 0) == 0) return true;
    std::wstring root = VolumeOf(p);
    return !root.empty() && GetDriveTypeW(root.c_str()) == DRIVE_REMOTE;
}

static bool ShouldHandle(const OpState& st, const ModSettings& g)
{
    if (st.explorerOnly || st.kind == Kind::None || st.items.empty() || st.dest.empty()) return false;
    if (st.kind == Kind::Copy && !g.handleCopy) return false;
    if (st.kind == Kind::Move && !g.handleMove) return false;
    if (g.rcPath.empty() || GetFileAttributesW(g.rcPath.c_str()) == INVALID_FILE_ATTRIBUTES) return false;
    if (g.onlyNetwork && !IsNetwork(st.dest)) return false;
    for (const auto& item : st.items)
    {
        if (_wcsicmp(ParentOf(item).c_str(), ParentOf(st.dest + L"\\x").c_str()) == 0) return false;   // same folder: "- Copy" duplicate
        if (st.kind == Kind::Move && !g.sameDriveMoves && _wcsicmp(VolumeOf(item).c_str(), VolumeOf(st.dest).c_str()) == 0)
            return false;                                                                                  // instant rename - Explorer
    }
    return true;
}

static bool LaunchRc(const OpState& st, const ModSettings& g)
{
    wchar_t temp[MAX_PATH + 1] = {};
    if (!GetTempPathW(MAX_PATH, temp)) return false;
    wchar_t listFile[MAX_PATH * 2] = {};
    wsprintfW(listFile, L"%src-list-wh-%lu-%lu.txt", temp, GetCurrentThreadId(), GetTickCount());
    HANDLE h = CreateFileW(listFile, GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_TEMPORARY, nullptr);
    if (h == INVALID_HANDLE_VALUE) return false;
    DWORD written = 0;
    const WORD bom = 0xFEFF;
    WriteFile(h, &bom, sizeof(bom), &written, nullptr);
    for (const auto& item : st.items)
    {
        std::wstring line = item + L"\r\n";
        WriteFile(h, line.c_str(), (DWORD)(line.size() * sizeof(wchar_t)), &written, nullptr);
    }
    CloseHandle(h);

    std::wstring cmd = L"\"" + g.rcPath + L"\" " + (st.kind == Kind::Move ? L"-move" : L"-copy") +
                       L" \"" + st.dest + L"\" @\"" + listFile + L"\"";
    std::vector<wchar_t> buf(cmd.begin(), cmd.end());
    buf.push_back(L'\0');
    STARTUPINFOW si = {};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi = {};
    if (!CreateProcessW(g.rcPath.c_str(), buf.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi))
    {
        Wh_Log(L"Could not start rc.exe (%u) - Explorer copies instead", GetLastError());
        DeleteFileW(listFile);
        return false;
    }
    AllowSetForegroundWindow(pi.dwProcessId);
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    Wh_Log(L"rc.exe %s %u item(s) -> %s", st.kind == Kind::Move ? L"move" : L"copy", (unsigned)st.items.size(), st.dest.c_str());
    return true;
}

// ------------------------------------------------------------------ hooks (IFileOperation vtable)
typedef HRESULT (STDMETHODCALLTYPE* CopyMoveItems_t)(IFileOperation*, IUnknown*, IShellItem*);
typedef HRESULT (STDMETHODCALLTYPE* CopyMoveItem_t)(IFileOperation*, IShellItem*, IShellItem*, LPCWSTR, IFileOperationProgressSink*);
typedef HRESULT (STDMETHODCALLTYPE* Perform_t)(IFileOperation*);
typedef ULONG (STDMETHODCALLTYPE* Release_t)(IFileOperation*);
typedef HRESULT (STDMETHODCALLTYPE* OneItem_t)(IFileOperation*, IShellItem*);
typedef HRESULT (STDMETHODCALLTYPE* Items_t)(IFileOperation*, IUnknown*);
typedef HRESULT (STDMETHODCALLTYPE* RenameItem_t)(IFileOperation*, IShellItem*, LPCWSTR, IFileOperationProgressSink*);
typedef HRESULT (STDMETHODCALLTYPE* RenameItems_t)(IFileOperation*, IUnknown*, LPCWSTR);
typedef HRESULT (STDMETHODCALLTYPE* DeleteItem_t)(IFileOperation*, IShellItem*, IFileOperationProgressSink*);
typedef HRESULT (STDMETHODCALLTYPE* NewItem_t)(IFileOperation*, IShellItem*, DWORD, LPCWSTR, LPCWSTR, IFileOperationProgressSink*);

static Release_t Release_Orig;
static CopyMoveItems_t CopyItems_Orig, MoveItems_Orig;
static CopyMoveItem_t CopyItem_Orig, MoveItem_Orig;
static Perform_t Perform_Orig;
static OneItem_t ApplyItem_Orig;
static Items_t ApplyItems_Orig, DeleteItems_Orig;
static RenameItem_t RenameItem_Orig;
static RenameItems_t RenameItems_Orig;
static DeleteItem_t DeleteItem_Orig;
static NewItem_t NewItem_Orig;

static ULONG STDMETHODCALLTYPE Release_Hook(IFileOperation* self)
{
    ULONG r = Release_Orig(self);
    if (r == 0) { std::lock_guard<std::mutex> guard(g_lock); g_ops.erase(self); }
    return r;
}

static HRESULT STDMETHODCALLTYPE CopyItems_Hook(IFileOperation* self, IUnknown* items, IShellItem* dest)
{
    std::vector<std::wstring> list;
    bool ok = CollectItems(items, list);
    Record(self, Kind::Copy, ok, list, dest, false);
    return CopyItems_Orig(self, items, dest);
}

static HRESULT STDMETHODCALLTYPE MoveItems_Hook(IFileOperation* self, IUnknown* items, IShellItem* dest)
{
    std::vector<std::wstring> list;
    bool ok = CollectItems(items, list);
    Record(self, Kind::Move, ok, list, dest, false);
    return MoveItems_Orig(self, items, dest);
}

static HRESULT STDMETHODCALLTYPE CopyItem_Hook(IFileOperation* self, IShellItem* item, IShellItem* dest, LPCWSTR newName, IFileOperationProgressSink* sink)
{
    std::wstring path;
    bool ok = FileSystemPath(item, path);
    std::vector<std::wstring> list;
    if (ok) list.push_back(path);
    // a new name or a progress sink of its own means a caller that needs Explorer's behaviour
    bool special = sink != nullptr || (newName && *newName && (!ok || _wcsicmp(newName, PathFindFileNameW(path.c_str())) != 0));
    Record(self, Kind::Copy, ok, list, dest, special);
    return CopyItem_Orig(self, item, dest, newName, sink);
}

static HRESULT STDMETHODCALLTYPE MoveItem_Hook(IFileOperation* self, IShellItem* item, IShellItem* dest, LPCWSTR newName, IFileOperationProgressSink* sink)
{
    std::wstring path;
    bool ok = FileSystemPath(item, path);
    std::vector<std::wstring> list;
    if (ok) list.push_back(path);
    bool special = sink != nullptr || (newName && *newName && (!ok || _wcsicmp(newName, PathFindFileNameW(path.c_str())) != 0));
    Record(self, Kind::Move, ok, list, dest, special);
    return MoveItem_Orig(self, item, dest, newName, sink);
}

static HRESULT STDMETHODCALLTYPE ApplyItem_Hook(IFileOperation* self, IShellItem* item) { MarkExplorerOnly(self); return ApplyItem_Orig(self, item); }
static HRESULT STDMETHODCALLTYPE ApplyItems_Hook(IFileOperation* self, IUnknown* items) { MarkExplorerOnly(self); return ApplyItems_Orig(self, items); }
static HRESULT STDMETHODCALLTYPE RenameItem_Hook(IFileOperation* self, IShellItem* item, LPCWSTR name, IFileOperationProgressSink* sink) { MarkExplorerOnly(self); return RenameItem_Orig(self, item, name, sink); }
static HRESULT STDMETHODCALLTYPE RenameItems_Hook(IFileOperation* self, IUnknown* items, LPCWSTR name) { MarkExplorerOnly(self); return RenameItems_Orig(self, items, name); }
static HRESULT STDMETHODCALLTYPE DeleteItem_Hook(IFileOperation* self, IShellItem* item, IFileOperationProgressSink* sink) { MarkExplorerOnly(self); return DeleteItem_Orig(self, item, sink); }
static HRESULT STDMETHODCALLTYPE DeleteItems_Hook(IFileOperation* self, IUnknown* items) { MarkExplorerOnly(self); return DeleteItems_Orig(self, items); }
static HRESULT STDMETHODCALLTYPE NewItem_Hook(IFileOperation* self, IShellItem* folder, DWORD attrs, LPCWSTR name, LPCWSTR templ, IFileOperationProgressSink* sink) { MarkExplorerOnly(self); return NewItem_Orig(self, folder, attrs, name, templ, sink); }

static HRESULT STDMETHODCALLTYPE Perform_Hook(IFileOperation* self)
{
    OpState st;
    {
        std::lock_guard<std::mutex> guard(g_lock);
        auto it = g_ops.find(self);
        if (it != g_ops.end()) { st = it->second; g_ops.erase(it); }
    }
    ModSettings g = CurrentSettings();
    if (ShouldHandle(st, g) && LaunchRc(st, g)) return S_OK;   // rc.exe does it; Explorer's queued copy is dropped
    return Perform_Orig(self);
}

// ------------------------------------------------------------------ setup
// IFileOperation vtable slots (IUnknown 0-2, then the interface's methods in declaration order)
enum Slot {
    SlotRelease = 2,
    SlotApplyPropertiesToItem = 10, SlotApplyPropertiesToItems = 11,
    SlotRenameItem = 12, SlotRenameItems = 13,
    SlotMoveItem = 14, SlotMoveItems = 15, SlotCopyItem = 16, SlotCopyItems = 17,
    SlotDeleteItem = 18, SlotDeleteItems = 19, SlotNewItem = 20, SlotPerformOperations = 21
};

BOOL Wh_ModInit()
{
    LoadSettings();

    HRESULT hrInit = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    IFileOperation* op = nullptr;
    HRESULT hr = CoCreateInstance(CLSID_FileOperation, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&op));
    if (FAILED(hr) || !op)
    {
        Wh_Log(L"Could not create IFileOperation (0x%08X)", (unsigned)hr);
        if (SUCCEEDED(hrInit)) CoUninitialize();
        return FALSE;
    }
    void** vtbl = *reinterpret_cast<void***>(op);

    bool ok = true;
    ok &= !!Wh_SetFunctionHook(vtbl[SlotRelease], (void*)Release_Hook, (void**)&Release_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotApplyPropertiesToItem], (void*)ApplyItem_Hook, (void**)&ApplyItem_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotApplyPropertiesToItems], (void*)ApplyItems_Hook, (void**)&ApplyItems_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotRenameItem], (void*)RenameItem_Hook, (void**)&RenameItem_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotRenameItems], (void*)RenameItems_Hook, (void**)&RenameItems_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotMoveItem], (void*)MoveItem_Hook, (void**)&MoveItem_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotMoveItems], (void*)MoveItems_Hook, (void**)&MoveItems_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotCopyItem], (void*)CopyItem_Hook, (void**)&CopyItem_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotCopyItems], (void*)CopyItems_Hook, (void**)&CopyItems_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotDeleteItem], (void*)DeleteItem_Hook, (void**)&DeleteItem_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotDeleteItems], (void*)DeleteItems_Hook, (void**)&DeleteItems_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotNewItem], (void*)NewItem_Hook, (void**)&NewItem_Orig);
    ok &= !!Wh_SetFunctionHook(vtbl[SlotPerformOperations], (void*)Perform_Hook, (void**)&Perform_Orig);

    op->Release();
    if (SUCCEEDED(hrInit)) CoUninitialize();
    if (!ok) Wh_Log(L"Some hooks could not be set - Explorer will copy as usual");
    ModSettings g = CurrentSettings();
    if (g.rcPath.empty() || GetFileAttributesW(g.rcPath.c_str()) == INVALID_FILE_ATTRIBUTES)
        Wh_Log(L"rc.exe not found at '%s' - set its path in the mod settings", g.rcPath.c_str());
    return ok ? TRUE : FALSE;
}

void Wh_ModSettingsChanged()
{
    LoadSettings();
}
