using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace DeskBox.Services;

public sealed class TrayMenuItem
{
    public string Text { get; set; } = string.Empty;
    public bool IsSeparator { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Checked { get; set; }
    public Action? OnClick { get; set; }
    public IReadOnlyList<TrayMenuItem>? SubItems { get; set; }

    public static TrayMenuItem Separator() => new() { IsSeparator = true };
}

/// <summary>
/// Native Win32 system tray icon and popup menu without System.Windows.Forms.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const int WM_NULL = 0x0000;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_CONTEXTMENU = 0x007B;
    private const int WM_TRAYICON = 0x8000 + 1; // WM_APP + 1

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;

    private const uint NIIF_INFO = 0x00000001;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_GRAYED = 0x00000001;
    private const uint MF_CHECKED = 0x00000008;
    private const uint MF_POPUP = 0x00000010;
    private const uint MF_SEPARATOR = 0x00000800;

    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_NONOTIFY = 0x0080;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint ExtractIconExW(
        string lpszFile,
        int nIconIndex,
        out IntPtr phiconLarge,
        out IntPtr phiconSmall,
        uint nIcons);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint TrackPopupMenuEx(
        IntPtr hMenu,
        uint uFlags,
        int x,
        int y,
        IntPtr hwnd,
        IntPtr lptpm);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    private readonly HwndSource _hwndSource;
    private readonly uint _taskbarCreatedMsg;
    private readonly string _tooltip;
    private readonly Func<IReadOnlyList<TrayMenuItem>> _menuBuilder;
    private readonly Action _onLeftClick;
    private IntPtr _hIcon;
    private bool _ownsIcon;
    private bool _disposed;

    public TrayIconService(
        string tooltip,
        Action onLeftClick,
        Func<IReadOnlyList<TrayMenuItem>> menuBuilder)
    {
        _tooltip = Truncate(tooltip, 127);
        _onLeftClick = onLeftClick;
        _menuBuilder = menuBuilder;

        var parameters = new HwndSourceParameters("DeskBoxTraySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = unchecked((int)0x80000000) // WS_POPUP
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
        _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");

        LoadAppIcon();
        AddTrayIcon();
    }

    private void LoadAppIcon()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                uint count = ExtractIconExW(exePath, 0, out IntPtr hLarge, out IntPtr hSmall, 1);
                if (count > 0)
                {
                    if (hSmall != IntPtr.Zero)
                    {
                        _hIcon = hSmall;
                        _ownsIcon = true;
                        if (hLarge != IntPtr.Zero) DestroyIcon(hLarge);
                        return;
                    }
                    if (hLarge != IntPtr.Zero)
                    {
                        _hIcon = hLarge;
                        _ownsIcon = true;
                        return;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Warn("ExtractIconExW failed for tray icon", ex);
        }

        // Fallback to standard IDI_APPLICATION (shared system icon; must not be destroyed).
        _hIcon = LoadIconW(IntPtr.Zero, new IntPtr(32512));
        _ownsIcon = false;
    }

    private NOTIFYICONDATAW CreateBaseData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwndSource.Handle,
        uID = 1,
        szTip = _tooltip,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };

    private void AddTrayIcon()
    {
        var data = CreateBaseData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        data.uCallbackMessage = WM_TRAYICON;
        data.hIcon = _hIcon;

        if (!Shell_NotifyIconW(NIM_ADD, ref data))
        {
            LogService.Warn($"Shell_NotifyIconW(NIM_ADD) failed, Win32Error={Marshal.GetLastWin32Error()}");
        }
    }

    public void ShowBalloonTip(int timeoutMs, string title, string text)
    {
        if (_disposed) return;

        var data = CreateBaseData();
        data.uFlags = NIF_INFO;
        data.szInfoTitle = Truncate(title, 63);
        data.szInfo = Truncate(text, 255);
        data.dwInfoFlags = NIIF_INFO;
        data.uTimeoutOrVersion = (uint)Math.Max(1000, timeoutMs);

        if (!Shell_NotifyIconW(NIM_MODIFY, ref data))
        {
            LogService.Warn($"Shell_NotifyIconW(NIM_MODIFY balloon) failed, Win32Error={Marshal.GetLastWin32Error()}");
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            AddTrayIcon();
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WM_TRAYICON)
        {
            int mouseMsg = unchecked((int)(lParam.ToInt64() & 0xFFFF));
            if (mouseMsg == WM_LBUTTONUP)
            {
                _onLeftClick();
                handled = true;
            }
            else if (mouseMsg == WM_RBUTTONUP || mouseMsg == WM_CONTEXTMENU)
            {
                ShowContextMenu();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        IReadOnlyList<TrayMenuItem> items;
        try
        {
            items = _menuBuilder();
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to build tray context menu", ex);
            return;
        }

        IntPtr hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero)
        {
            LogService.Warn($"CreatePopupMenu failed, Win32Error={Marshal.GetLastWin32Error()}");
            return;
        }

        try
        {
            var commandMap = new Dictionary<uint, Action>();
            uint nextId = 1000;
            PopulateMenu(hMenu, items, commandMap, ref nextId);

            SetForegroundWindow(_hwndSource.Handle);
            if (!GetCursorPos(out var pt))
                return;

            uint selected = TrackPopupMenuEx(
                hMenu,
                TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY,
                pt.X,
                pt.Y,
                _hwndSource.Handle,
                IntPtr.Zero);

            PostMessageW(_hwndSource.Handle, WM_NULL, IntPtr.Zero, IntPtr.Zero);

            if (selected != 0 && commandMap.TryGetValue(selected, out var action))
            {
                action();
            }
        }
        catch (Exception ex)
        {
            LogService.Error("Tray context menu execution failed", ex);
        }
        finally
        {
            // DestroyMenu recursively destroys all attached MF_POPUP submenus.
            DestroyMenu(hMenu);
        }
    }

    private static void PopulateMenu(
        IntPtr hMenu,
        IReadOnlyList<TrayMenuItem> items,
        Dictionary<uint, Action> commandMap,
        ref uint nextId)
    {
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                AppendMenuW(hMenu, MF_SEPARATOR, UIntPtr.Zero, null);
                continue;
            }

            if (item.SubItems is { Count: > 0 })
            {
                IntPtr hSub = CreatePopupMenu();
                if (hSub == IntPtr.Zero)
                {
                    LogService.Warn($"CreatePopupMenu (submenu) failed, Win32Error={Marshal.GetLastWin32Error()}");
                    continue;
                }

                bool attached = false;
                try
                {
                    PopulateMenu(hSub, item.SubItems, commandMap, ref nextId);
                    uint popupFlags = MF_POPUP;
                    if (!item.Enabled) popupFlags |= MF_GRAYED;

                    attached = AppendMenuW(hMenu, popupFlags, unchecked((UIntPtr)(ulong)hSub.ToInt64()), item.Text);
                    if (!attached)
                        LogService.Warn($"AppendMenuW (submenu '{item.Text}') failed, Win32Error={Marshal.GetLastWin32Error()}");
                }
                finally
                {
                    if (!attached)
                        DestroyMenu(hSub);
                }
                continue;
            }

            uint flags = MF_STRING;
            if (!item.Enabled) flags |= MF_GRAYED;
            if (item.Checked) flags |= MF_CHECKED;

            uint cmdId = nextId++;
            if (item.OnClick != null)
                commandMap[cmdId] = item.OnClick;

            AppendMenuW(hMenu, flags, new UIntPtr(cmdId), item.Text);
        }
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            var data = CreateBaseData();
            Shell_NotifyIconW(NIM_DELETE, ref data);
        }
        catch
        {
            // Ignore cleanup errors on exit.
        }

        if (_ownsIcon && _hIcon != IntPtr.Zero)
        {
            DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }

        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }
}
