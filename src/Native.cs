// rc.exe - Windows API calls: folder picker, pause/resume, links, taskbar progress.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Rc
{
    public static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr processHandle);
        [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr processHandle);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern byte CreateSymbolicLinkW(string link, string target, int flags);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateHardLinkW(string link, string existing, IntPtr security);
        [DllImport("shell32.dll")] public static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeout(IntPtr hwnd, int msg, UIntPtr wParam, string lParam, int flags, int timeout, out UIntPtr result);

        public static void Suspend(System.Diagnostics.Process p, bool on)
        {
            try
            {
                if (p == null || p.HasExited) return;
                if (on) NtSuspendProcess(p.Handle); else NtResumeProcess(p.Handle);
            }
            catch { }
        }

        /// <summary>0 = ok, otherwise the Win32 error (1314 = needs admin or Developer Mode).</summary>
        public static int Symlink(string link, string target, bool directory)
        {
            int flags = (directory ? 1 : 0) | 2;                 // 2 = allow unprivileged (Developer Mode)
            if (CreateSymbolicLinkW(link, target, flags) != 0) return 0;
            int err = Marshal.GetLastWin32Error();
            if (err == 87)                                       // older Windows doesn't know flag 2
            {
                if (CreateSymbolicLinkW(link, target, directory ? 1 : 0) != 0) return 0;
                err = Marshal.GetLastWin32Error();
            }
            return err;
        }

        public static int Hardlink(string link, string existing)
        {
            return CreateHardLinkW(link, existing, IntPtr.Zero) ? 0 : Marshal.GetLastWin32Error();
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern int GetFileAttributesW(string path);

        /// <summary>True only when Windows says for certain that nothing has this name (not on a network or access error).</summary>
        public static bool SurelyMissing(string path)
        {
            return GetFileAttributesW(path) == -1 && Marshal.GetLastWin32Error() == 2;   // ERROR_FILE_NOT_FOUND
        }

        public static string ErrorText(int code) { return new System.ComponentModel.Win32Exception(code).Message; }
    }

    // ---------------------------------------------------------------- folder picker (modern IFileOpenDialog)
    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogRCW { }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(IShellItem psi, int fdap);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr pFilter);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    public static class FolderPicker
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItem ppv);

        /// <summary>Returns the chosen folder or null. Remembers the last folder per key.</summary>
        public static string Pick(string title, string okLabel, string key)
        {
            string last = Settings.Get("last." + key, "");
            string picked = null;
            try
            {
                var d = (IFileDialog)new FileOpenDialogRCW();
                uint opts; d.GetOptions(out opts);
                d.SetOptions(opts | 0x20 | 0x40 | 0x800 | 0x8);   // PICKFOLDERS | FORCEFILESYSTEM | PATHMUSTEXIST | NOCHANGEDIR
                d.SetTitle(title);
                d.SetOkButtonLabel(okLabel);
                if (last.Length > 0)
                {
                    try
                    {
                        Guid g = typeof(IShellItem).GUID; IShellItem item;
                        SHCreateItemFromParsingName(last, IntPtr.Zero, ref g, out item);
                        d.SetFolder(item);
                    }
                    catch { }
                }
                if (d.Show(IntPtr.Zero) != 0) return null;
                IShellItem res; d.GetResult(out res);
                res.GetDisplayName(0x80058000, out picked);    // SIGDN_FILESYSPATH
            }
            catch
            {
                // modern dialog unavailable - classic folder browser
                using (var fb = new FolderBrowserDialog { Description = title, ShowNewFolderButton = true })
                {
                    if (Directory.Exists(last)) fb.SelectedPath = last;
                    if (fb.ShowDialog() != DialogResult.OK) return null;
                    picked = fb.SelectedPath;
                }
            }
            if (!string.IsNullOrEmpty(picked)) Settings.Set("last." + key, picked);
            return picked;
        }
    }

    // ---------------------------------------------------------------- taskbar progress
    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eee84"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        void SetProgressState(IntPtr hwnd, int flags);
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")] class TaskbarListRCW { }

    public enum TaskbarState { None = 0, Indeterminate = 1, Normal = 2, Error = 4, Paused = 8 }

    public class TaskbarProgress
    {
        ITaskbarList3 tb;
        bool tried;
        /// <summary>Connects to the taskbar on first use, so opening the window doesn't wait for it.</summary>
        bool Ready()
        {
            if (!tried)
            {
                tried = true;
                try { tb = (ITaskbarList3)new TaskbarListRCW(); tb.HrInit(); } catch { tb = null; }
            }
            return tb != null;
        }
        public void State(IntPtr hwnd, TaskbarState s) { try { if (Ready()) tb.SetProgressState(hwnd, (int)s); } catch { } }
        public void Value(IntPtr hwnd, double pct)
        {
            try { if (Ready()) tb.SetProgressValue(hwnd, (ulong)Math.Max(0, Math.Min(1000, pct * 10)), 1000); } catch { }
        }
    }
}
