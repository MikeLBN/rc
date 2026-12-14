// rc-shell.dll - Explorer right-drag handler: adds "RoboCopy here" and "RoboMove here".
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

// {487C69CC-7126-45CA-B540-D7145AEB9607}
static const CLSID CLSID_RcDrag = { 0x487c69cc, 0x7126, 0x45ca, { 0xb5, 0x40, 0xd7, 0x14, 0x5a, 0xeb, 0x96, 0x07 } };

static HINSTANCE g_module = nullptr;
static LONG g_objects = 0;
static LONG g_locks = 0;

static std::wstring ModuleDir()
{
    std::vector<wchar_t> buf(32768);
    DWORD n = GetModuleFileNameW(g_module, buf.data(), (DWORD)buf.size());
    std::wstring path(buf.data(), n);
    size_t slash = path.find_last_of(L'\\');
    return slash == std::wstring::npos ? L"" : path.substr(0, slash + 1);
}

class RcDrag : public IShellExtInit, public IContextMenu
{
    LONG m_ref = 1;
    std::wstring m_target;
    std::vector<std::wstring> m_items;

public:
    RcDrag() { InterlockedIncrement(&g_objects); }
    virtual ~RcDrag() { InterlockedDecrement(&g_objects); }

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
    STDMETHODIMP QueryContextMenu(HMENU menu, UINT index, UINT idFirst, UINT idLast, UINT flags) override
    {
        if ((flags & CMF_DEFAULTONLY) || idFirst + 1 > idLast) return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, 0);
        InsertMenuW(menu, index, MF_BYPOSITION | MF_STRING, idFirst + 0, L"RoboCopy here");
        InsertMenuW(menu, index + 1, MF_BYPOSITION | MF_STRING, idFirst + 1, L"RoboMove here");
        return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, 2);
    }

    STDMETHODIMP InvokeCommand(LPCMINVOKECOMMANDINFO info) override
    {
        if (!info || HIWORD(info->lpVerb) != 0) return E_INVALIDARG;     // only our own menu ids
        UINT id = LOWORD(info->lpVerb);
        if (id > 1) return E_INVALIDARG;
        return Launch(id == 0 ? L"-copy" : L"-move");
    }

    STDMETHODIMP GetCommandString(UINT_PTR id, UINT type, UINT*, LPSTR name, UINT cch) override
    {
        if (id > 1 || !name || cch == 0) return E_INVALIDARG;
        const wchar_t* text = nullptr;
        if (type == GCS_HELPTEXTW) text = id == 0 ? L"Copy with robocopy (rc.exe)" : L"Move with robocopy (rc.exe)";
        else if (type == GCS_VERBW) text = id == 0 ? L"rccopy" : L"rcmove";
        if (!text) return E_NOTIMPL;
        lstrcpynW((LPWSTR)name, text, (int)cch);
        return S_OK;
    }

private:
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
