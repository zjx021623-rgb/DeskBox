using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DeskBox.Services;

/// <summary>
/// Toggles Windows desktop system icons (This PC, Recycle Bin, etc.) via HKCU registry
/// and notifies Explorer to refresh immediately.
/// </summary>
public static class DesktopIconService
{
    private const string HideIconsSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";

    private const string ClsidThisPc = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
    private const string ClsidRecycleBin = "{645FF040-5081-101B-9F08-00AA002F954E}";
    private const string ClsidUserFiles = "{59031a47-3f72-44a7-89c5-5595fe6b30ee}";
    private const string ClsidControlPanel = "{5399E694-6CE5-4D6C-8FCE-1D8870FDFA75}";
    private const string ClsidNetwork = "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}";

    private static readonly string[] CoreIconClsids =
    {
        ClsidThisPc,
        ClsidRecycleBin
    };

    private static readonly string[] AllManagedIconClsids =
    {
        ClsidThisPc,
        ClsidRecycleBin,
        ClsidUserFiles,
        ClsidControlPanel,
        ClsidNetwork
    };

    private const uint SHCNE_CREATE = 0x00000002;
    private const uint SHCNE_DELETE = 0x00000004;
    private const uint SHCNE_MKDIR = 0x00000008;
    private const uint SHCNE_RMDIR = 0x00000010;
    private const uint SHCNE_UPDATEDIR = 0x00001000;
    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const uint SHCNF_PATHW = 0x0005;
    private const uint WM_COMMAND = 0x0111;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private static readonly IntPtr CmdRefreshDesktop = new(0x7103);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, string? dwItem1, string? dwItem2);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowExW(IntPtr hWndParent, IntPtr hWndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        IntPtr lParam,
        uint fuFlags,
        uint uTimeout,
        out IntPtr lpdwResult);

    public static bool AreSystemIconsHidden()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(HideIconsSubKey, false);
            if (key == null) return false;

            foreach (var clsid in CoreIconClsids)
            {
                var val = key.GetValue(clsid);
                if (val is not int intVal || intVal != 1)
                    return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            LogService.Warn("Failed to read HideDesktopIcons registry state", ex);
            return false;
        }
    }

    public static bool ToggleSystemIcons(out bool nowHidden)
    {
        bool targetHide = !AreSystemIconsHidden();
        nowHidden = targetHide;
        return SetSystemIconsHidden(targetHide);
    }

    public static bool SetSystemIconsHidden(bool hide)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(HideIconsSubKey, writable: true);
            if (key == null)
            {
                LogService.Warn("Failed to open/create HideDesktopIcons registry key");
                return false;
            }

            int regVal = hide ? 1 : 0;
            foreach (var clsid in AllManagedIconClsids)
            {
                key.SetValue(clsid, regVal, RegistryValueKind.DWord);
            }

            RefreshDesktopShell();
            LogService.Info($"Desktop system icons set: hidden={hide}");
            return true;
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to update desktop system icons", ex);
            return false;
        }
    }

    public static void NotifyShellItemMoved(string? oldPath, string? newPath, bool isDirectory)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(oldPath))
            {
                SHChangeNotify(isDirectory ? SHCNE_RMDIR : SHCNE_DELETE, SHCNF_PATHW, oldPath, null);
                var oldParent = System.IO.Path.GetDirectoryName(oldPath);
                if (!string.IsNullOrWhiteSpace(oldParent))
                    SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW, oldParent, null);
            }

            if (!string.IsNullOrWhiteSpace(newPath))
            {
                SHChangeNotify(isDirectory ? SHCNE_MKDIR : SHCNE_CREATE, SHCNF_PATHW, newPath, null);
                var newParent = System.IO.Path.GetDirectoryName(newPath);
                if (!string.IsNullOrWhiteSpace(newParent))
                    SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW, newParent, null);
            }
        }
        catch (Exception ex)
        {
            LogService.Warn("NotifyShellItemMoved failed", ex);
        }
    }

    public static void RefreshDesktopShell()
    {
        try
        {
            IntPtr defView = FindDesktopShellView();
            if (defView != IntPtr.Zero)
            {
                SendMessageTimeoutW(defView, WM_COMMAND, CmdRefreshDesktop, IntPtr.Zero, SMTO_ABORTIFHUNG, 500, out _);
            }
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            LogService.Warn("RefreshDesktopShell failed", ex);
        }
    }

    private static IntPtr FindDesktopShellView()
    {
        IntPtr progman = FindWindowW("Progman", null);
        if (progman != IntPtr.Zero)
        {
            IntPtr view = FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view != IntPtr.Zero) return view;
        }

        IntPtr worker = IntPtr.Zero;
        while ((worker = FindWindowExW(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
        {
            IntPtr view = FindWindowExW(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view != IntPtr.Zero) return view;
        }

        return IntPtr.Zero;
    }
}
