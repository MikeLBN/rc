// rc-shell.dll - Explorer right-drag handler: adds "RC Copy", "RC Move", "RC Link" and "RC Archive".
// Which entries appear (and whether they sit in an "rc" submenu) is set in rc.exe -settings (HKCU\Software\rc).
//
// Deliberately tiny: it only reads the dropped items and the target folder, writes them to a
// list file and starts rc.exe (which must sit next to this DLL). All work happens in rc.exe,
// so nothing heavy ever runs inside Explorer.
//
// Registered per user by  rc.exe -register  (HKCU\Software\Classes\{Directory,Drive}\shellex\DragDropHandlers\rc).

#define WIN32_LEAN_AND_MEAN
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#include <windows.h>
#include <shlobj.h>
#include <shellapi.h>
#include <string>
#include <vector>
#include <new>
#include <cmath>

// {487C69CC-7126-45CA-B540-D7145AEB9607}
static const CLSID CLSID_RcDrag = { 0x487c69cc, 0x7126, 0x45ca, { 0xb5, 0x40, 0xd7, 0x14, 0x5a, 0xeb, 0x96, 0x07 } };

static HINSTANCE g_module = nullptr;
static LONG g_objects = 0;
static LONG g_locks = 0;

struct Entry { const wchar_t* flat; const wchar_t* sub; const wchar_t* mode; const wchar_t* setting; const wchar_t* help; const wchar_t* verb; };
static const Entry kEntries[] = {
    { L"RC Copy",   L"Copy here",    L"-copy",   L"MenuCopy",   L"Copy here with rc.exe (robocopy)",            L"rccopy" },
    { L"RC Move",   L"Move here",    L"-move",   L"MenuMove",   L"Move here with rc.exe (robocopy)",            L"rcmove" },
    { L"RC Link",   L"Link here",    L"-link",   L"MenuLink",   L"Create links here with rc.exe",               L"rclink" },
    { L"RC Archive", L"Archive here", L"-archive", L"MenuBackup", L"7-Zip the items into one archive in this folder with rc.exe", L"rcbackup" },
};
static const UINT kCount = sizeof(kEntries) / sizeof(kEntries[0]);

static bool Setting(const wchar_t* name, bool def)
{
    DWORD v = 0, size = sizeof(v);
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\rc", name, RRF_RT_REG_DWORD, nullptr, &v, &size) != ERROR_SUCCESS) return def;
    return v != 0;
}

static std::wstring ModuleDir()
{
    std::vector<wchar_t> buf(32768);
    DWORD n = GetModuleFileNameW(g_module, buf.data(), (DWORD)buf.size());
    std::wstring path(buf.data(), n);
    size_t slash = path.find_last_of(L'\\');
    return slash == std::wstring::npos ? L"" : path.substr(0, slash + 1);
}

// ---- menu icons: line drawings on a 16 x 16 grid, drawn at the size and in the theme of the menu

struct Pt { float x, y; };
typedef std::vector<Pt> Line;

static void Arc(Line& l, float cx, float cy, float r, float from, float to)
{
    for (int i = 0; i <= 12; i++)
    {
        float a = (from + (to - from) * i / 12) * 3.14159265f / 180;
        l.push_back({ cx + r * cosf(a), cy + r * sinf(a) });
    }
}

static std::vector<Line> Drawing(UINT entry)
{
    switch (entry)
    {
    case 0: return { { {6.5f,6.5f}, {13.5f,6.5f}, {13.5f,13.5f}, {6.5f,13.5f}, {6.5f,6.5f} }, { {10.5f,6.5f}, {10.5f,2.5f}, {2.5f,2.5f}, {2.5f,10.5f}, {6.5f,10.5f} } };
    case 1: return { { {2.5f,8}, {13,8} }, { {9.5f,4.5f}, {13,8}, {9.5f,11.5f} } };
    case 2:
    {
        Line a = { {7,4.5f} }, b = { {9,11.5f} };
        Arc(a, 10.55f, 5.45f, 3.2f, -135, 45); a.push_back({ 11.5f, 9 });
        Arc(b, 5.45f, 10.55f, 3.2f, 45, 225); b.push_back({ 4.5f, 7 });
        return { a, b, { {6.5f,9.5f}, {9.5f,6.5f} } };
    }
    default: return { { {2.5f,2.5f}, {13.5f,2.5f}, {13.5f,5.5f}, {2.5f,5.5f}, {2.5f,2.5f} }, { {3.5f,5.5f}, {3.5f,13.5f}, {12.5f,13.5f}, {12.5f,5.5f} }, { {6.5f,8.5f}, {9.5f,8.5f} } };
    }
}

// the colors rc.exe uses for each action, for a light and a dark menu
static const COLORREF kLight[] = { RGB(0x00,0x67,0xC0), RGB(0xC2,0x5E,0x00), RGB(0x4F,0x5B,0xD5), RGB(0x0F,0x7B,0x6C) };
static const COLORREF kDark[]  = { RGB(0x4C,0xC2,0xFF), RGB(0xFF,0x9F,0x52), RGB(0x9C,0xA6,0xFF), RGB(0x4C,0xC9,0xB0) };

static bool DarkApps()
{
    DWORD v = 1, size = sizeof(v);
    RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", L"AppsUseLightTheme", RRF_RT_REG_DWORD, nullptr, &v, &size);
    return v == 0;
}

static float Distance(float x, float y, Pt a, Pt b)
{
    float dx = b.x - a.x, dy = b.y - a.y, len = dx * dx + dy * dy;
    float t = len > 0 ? ((x - a.x) * dx + (y - a.y) * dy) / len : 0;
    t = t < 0 ? 0 : t > 1 ? 1 : t;
    return hypotf(x - a.x - t * dx, y - a.y - t * dy);
}

// 32-bit bitmap with alpha, as menus want it (premultiplied). The caller deletes it.
static HBITMAP Icon(UINT entry, int size, COLORREF color)
{
    BITMAPINFO bi = {};
    bi.bmiHeader.biSize = sizeof(bi.bmiHeader);
    bi.bmiHeader.biWidth = size;
    bi.bmiHeader.biHeight = -size;
    bi.bmiHeader.biPlanes = 1;
    bi.bmiHeader.biBitCount = 32;
    DWORD* px = nullptr;
    HBITMAP bmp = CreateDIBSection(nullptr, &bi, DIB_RGB_COLORS, (void**)&px, nullptr, 0);
    if (!bmp || !px) return bmp;
    const std::vector<Line> lines = Drawing(entry);
    const float k = size / 16.0f, half = k * 1.2f / 2;
    for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = 1000;
            for (const Line& l : lines)
                for (size_t i = 1; i < l.size(); i++)
                {
                    float e = Distance(x + 0.5f, y + 0.5f, { l[i - 1].x * k, l[i - 1].y * k }, { l[i].x * k, l[i].y * k });
                    if (e < d) d = e;
                }
            float a = half + 0.5f - d;                  // coverage of this pixel, 0..1
            a = a < 0 ? 0 : a > 1 ? 1 : a;
            px[y * size + x] = ((DWORD)(a * 255 + 0.5f) << 24) | ((DWORD)(a * GetRValue(color) + 0.5f) << 16) | ((DWORD)(a * GetGValue(color) + 0.5f) << 8) | (DWORD)(a * GetBValue(color) + 0.5f);
        }
    return bmp;
}

// rc's own icon, taken from rc.exe, for the "rc" submenu
static HBITMAP AppIcon(int size)
{
    HICON icon = nullptr;
    UINT id = 0;
    std::wstring exe = ModuleDir() + L"rc.exe";
    if (exe.size() >= MAX_PATH || PrivateExtractIconsW(exe.c_str(), 0, size, size, &icon, &id, 1, 0) != 1 || !icon) return nullptr;
    BITMAPINFO bi = {};
    bi.bmiHeader.biSize = sizeof(bi.bmiHeader);
    bi.bmiHeader.biWidth = size;
    bi.bmiHeader.biHeight = -size;
    bi.bmiHeader.biPlanes = 1;
    bi.bmiHeader.biBitCount = 32;
    void* px = nullptr;
    HBITMAP bmp = CreateDIBSection(nullptr, &bi, DIB_RGB_COLORS, &px, nullptr, 0);
    HDC dc = bmp ? CreateCompatibleDC(nullptr) : nullptr;
    if (dc)
    {
        HGDIOBJ old = SelectObject(dc, bmp);
        DrawIconEx(dc, 0, 0, icon, size, size, 0, nullptr, DI_NORMAL);
        SelectObject(dc, old);
        DeleteDC(dc);
    }
    DestroyIcon(icon);
    return bmp;
}

static int IconSize()
{
    POINT p = {};
    GetCursorPos(&p);
    HWND w = WindowFromPoint(p);
    UINT dpi = w ? GetDpiForWindow(w) : 0;
    int size = GetSystemMetricsForDpi(SM_CXSMICON, dpi ? dpi : GetDpiForSystem());
    return size < 16 ? 16 : size > 64 ? 64 : size;
}

class RcDrag : public IShellExtInit, public IContextMenu
{
    LONG m_ref = 1;
    std::wstring m_target;
    std::vector<std::wstring> m_items;
    HBITMAP m_icons[kCount + 1] = {};        // the menu only borrows them

public:
    RcDrag() { InterlockedIncrement(&g_objects); }
    virtual ~RcDrag() { for (HBITMAP b : m_icons) if (b) DeleteObject(b); InterlockedDecrement(&g_objects); }

    // IUnknown
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IShellExtInit)) *ppv = static_cast<IShellExtInit*>(this);
        else if (IsEqualIID(riid, IID_IContextMenu)) *ppv = static_cast<IContextMenu*>(this);
        else { *ppv = nullptr; return E_NOINTERFACE; }
        AddRef();
        return S_OK;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return (ULONG)InterlockedIncrement(&m_ref); }
    STDMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&m_ref);
        if (r == 0) delete this;
        return (ULONG)r;
    }

    // IShellExtInit: pidlFolder = drop target folder, pdtobj = dragged items
    STDMETHODIMP Initialize(PCIDLIST_ABSOLUTE pidlFolder, IDataObject* pdtobj, HKEY) override
    {
        m_items.clear();
        m_target.clear();
        if (!pidlFolder || !pdtobj) return E_INVALIDARG;

        std::vector<wchar_t> path(32768);
        if (!SHGetPathFromIDListEx(pidlFolder, path.data(), (DWORD)path.size(), GPFIDL_DEFAULT)) return E_FAIL;
        m_target = path.data();

        FORMATETC fe = { CF_HDROP, nullptr, DVASPECT_CONTENT, -1, TYMED_HGLOBAL };
        STGMEDIUM stg = {};
        if (FAILED(pdtobj->GetData(&fe, &stg))) return E_FAIL;
        HDROP drop = (HDROP)GlobalLock(stg.hGlobal);
        if (drop)
        {
            UINT count = DragQueryFileW(drop, 0xFFFFFFFF, nullptr, 0);
            for (UINT i = 0; i < count; i++)
            {
                UINT len = DragQueryFileW(drop, i, nullptr, 0);
                std::wstring item(len + 1, L'\0');
                DragQueryFileW(drop, i, &item[0], len + 1);
                item.resize(len);
                if (!item.empty()) m_items.push_back(item);
            }
            GlobalUnlock(stg.hGlobal);
        }
        ReleaseStgMedium(&stg);
        return m_items.empty() ? E_FAIL : S_OK;
    }

    // IContextMenu
    // menu ids: idFirst + 0..3 = the entries, idFirst + 4 = the "rc" submenu itself
    STDMETHODIMP QueryContextMenu(HMENU menu, UINT index, UINT idFirst, UINT idLast, UINT flags) override
    {
        if ((flags & CMF_DEFAULTONLY) || idFirst + kCount > idLast) return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, 0);
        bool on[kCount];
        UINT shown = 0;
        for (UINT i = 0; i < kCount; i++) { on[i] = Setting(kEntries[i].setting, true); if (on[i]) shown++; }
        if (shown == 0) return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, 0);

        if (Setting(L"MenuSubmenu", false))
        {
            HMENU sub = CreatePopupMenu();
            if (!sub) return E_OUTOFMEMORY;
            for (UINT i = 0; i < kCount; i++)
                if (on[i]) { AppendMenuW(sub, MF_STRING, idFirst + i, kEntries[i].sub); SetIcon(sub, idFirst + i, i); }
            MENUITEMINFOW mii = {};
            mii.cbSize = sizeof(mii);
            mii.fMask = MIIM_SUBMENU | MIIM_STRING | MIIM_ID;
            mii.wID = idFirst + kCount;
            mii.hSubMenu = sub;
            mii.dwTypeData = const_cast<LPWSTR>(L"rc");
            InsertMenuItemW(menu, index, TRUE, &mii);
            SetIcon(menu, idFirst + kCount, kCount);
            return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, kCount + 1);
        }
        UINT pos = index;
        for (UINT i = 0; i < kCount; i++)
            if (on[i]) { InsertMenuW(menu, pos++, MF_BYPOSITION | MF_STRING, idFirst + i, kEntries[i].flat); SetIcon(menu, idFirst + i, i); }
        return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, kCount);
    }

    STDMETHODIMP InvokeCommand(LPCMINVOKECOMMANDINFO info) override
    {
        if (!info || HIWORD(info->lpVerb) != 0) return E_INVALIDARG;     // only our own menu ids
        UINT id = LOWORD(info->lpVerb);
        if (id >= kCount) return E_INVALIDARG;
        return Launch(kEntries[id].mode);
    }

    STDMETHODIMP GetCommandString(UINT_PTR id, UINT type, UINT*, LPSTR name, UINT cch) override
    {
        if (id >= kCount || !name || cch == 0) return E_INVALIDARG;
        const wchar_t* text = nullptr;
        if (type == GCS_HELPTEXTW) text = kEntries[id].help;
        else if (type == GCS_VERBW) text = kEntries[id].verb;
        if (!text) return E_NOTIMPL;
        lstrcpynW((LPWSTR)name, text, (int)cch);
        return S_OK;
    }

private:
    void SetIcon(HMENU menu, UINT id, UINT entry)
    {
        if (!m_icons[entry]) m_icons[entry] = entry == kCount ? AppIcon(IconSize()) : Icon(entry, IconSize(), (DarkApps() ? kDark : kLight)[entry]);
        if (!m_icons[entry]) return;
        MENUITEMINFOW mii = {};
        mii.cbSize = sizeof(mii);
        mii.fMask = MIIM_BITMAP;
        mii.hbmpItem = m_icons[entry];
        SetMenuItemInfoW(menu, id, FALSE, &mii);
    }

    HRESULT Launch(const wchar_t* mode)
    {
        // the item list goes into a UTF-16 file - command lines are limited to 32K characters
        wchar_t temp[MAX_PATH + 1] = {};
        if (!GetTempPathW(MAX_PATH, temp)) return E_FAIL;
        wchar_t listFile[MAX_PATH * 2] = {};
        wsprintfW(listFile, L"%src-list-%lu-%lu.txt", temp, GetCurrentProcessId(), GetTickCount());

        HANDLE h = CreateFileW(listFile, GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_TEMPORARY, nullptr);
        if (h == INVALID_HANDLE_VALUE) return E_FAIL;
        DWORD written = 0;
        const WORD bom = 0xFEFF;
        WriteFile(h, &bom, sizeof(bom), &written, nullptr);
        for (const auto& item : m_items)
        {
            std::wstring line = item + L"\r\n";
            WriteFile(h, line.c_str(), (DWORD)(line.size() * sizeof(wchar_t)), &written, nullptr);
        }
        CloseHandle(h);

        // rc.exe treats backslashes literally, so "D:\" and "\\server\share\" are passed as they are
        std::wstring exe = ModuleDir() + L"rc.exe";
        std::wstring cmd = L"\"" + exe + L"\" " + mode + L" \"" + m_target + L"\" @\"" + listFile + L"\"";

        STARTUPINFOW si = {};
        si.cb = sizeof(si);
        PROCESS_INFORMATION pi = {};
        std::vector<wchar_t> buf(cmd.begin(), cmd.end());
        buf.push_back(L'\0');
        if (!CreateProcessW(exe.c_str(), buf.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi))
        {
            DeleteFileW(listFile);
            MessageBoxW(nullptr, (L"Could not start\n" + exe).c_str(), L"rc", MB_OK | MB_ICONERROR);
            return HRESULT_FROM_WIN32(GetLastError());
        }
        AllowSetForegroundWindow(pi.dwProcessId);
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return S_OK;
    }
};

class RcFactory : public IClassFactory
{
    LONG m_ref = 1;
public:
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory)) { *ppv = static_cast<IClassFactory*>(this); AddRef(); return S_OK; }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return (ULONG)InterlockedIncrement(&m_ref); }
    STDMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&m_ref);
        if (r == 0) delete this;
        return (ULONG)r;
    }
    STDMETHODIMP CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        RcDrag* obj = new (std::nothrow) RcDrag();
        if (!obj) return E_OUTOFMEMORY;
        HRESULT hr = obj->QueryInterface(riid, ppv);
        obj->Release();
        return hr;
    }
    STDMETHODIMP LockServer(BOOL lock) override
    {
        if (lock) InterlockedIncrement(&g_locks); else InterlockedDecrement(&g_locks);
        return S_OK;
    }
};

STDAPI DllGetClassObject(REFCLSID clsid, REFIID riid, LPVOID* ppv)
{
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (!IsEqualCLSID(clsid, CLSID_RcDrag)) return CLASS_E_CLASSNOTAVAILABLE;
    RcFactory* f = new (std::nothrow) RcFactory();
    if (!f) return E_OUTOFMEMORY;
    HRESULT hr = f->QueryInterface(riid, ppv);
    f->Release();
    return hr;
}

STDAPI DllCanUnloadNow()
{
    return (g_objects == 0 && g_locks == 0) ? S_OK : S_FALSE;
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = module;
        DisableThreadLibraryCalls(module);
    }
    return TRUE;
}
