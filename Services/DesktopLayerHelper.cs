using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DeskBox.Services;

/// <summary>
/// Keeps a desktop widget window anchored at the bottom of the Z-order without activating
/// or covering normal applications and fullscreen/borderless games, while still allowing
/// explicit text input (e.g. box search) when requested.
/// </summary>
public sealed class DesktopLayerHelper : IDisposable
{
    private const int GWL_EXSTYLE = -20;
    private const int GWLP_HWNDPARENT = -8;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const int WM_ACTIVATE = 0x0006;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_WINDOWPOSCHANGING = 0x0046;

    private static readonly int WmTaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    private const int WA_INACTIVE = 0;
    private static readonly IntPtr MA_ACTIVATE = new(1);
    private static readonly IntPtr MA_NOACTIVATE = new(3);
    private static readonly IntPtr HWND_BOTTOM = new(1);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        => IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : SetWindowLong32(hWnd, nIndex, dwNewLong);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    public static bool IsCursorOverElement(FrameworkElement element)
    {
        if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
            return false;

        if (!GetCursorPos(out var screenPt))
            return false;

        try
        {
            var localPt = element.PointFromScreen(new Point(screenPt.X, screenPt.Y));
            return localPt.X >= 0 && localPt.Y >= 0 &&
                   localPt.X <= element.ActualWidth && localPt.Y <= element.ActualHeight;
        }
        catch
        {
            return false;
        }
    }

    private readonly Func<bool>? _shouldAllowMouseActivation;
    private IntPtr _hwnd;
    private IntPtr _desktopOwnerHwnd;
    private HwndSource? _hwndSource;
    private bool _allowTextInputActivation;
    private bool _disposed;

    public DesktopLayerHelper(Func<bool>? shouldAllowMouseActivation = null)
    {
        _shouldAllowMouseActivation = shouldAllowMouseActivation;
    }

    public void Attach(Window window)
    {
        if (_disposed) return;

        _hwnd = new WindowInteropHelper(window).Handle;
        if (_hwnd == IntPtr.Zero) return;

        ApplyNoActivateStyle(noActivate: true);
        BindToDesktopOwner();
        SendToBottom();

        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
    }

    public void RebindDesktopOwner()
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        BindToDesktopOwner();
        SendToBottom();
    }

    public void SendToBottom()
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        if (_desktopOwnerHwnd != IntPtr.Zero && !IsWindow(_desktopOwnerHwnd))
            BindToDesktopOwner();
        SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private void BindToDesktopOwner()
    {
        if (_hwnd == IntPtr.Zero) return;
        try
        {
            IntPtr owner = FindDesktopOwnerWindow();
            if (owner == IntPtr.Zero || owner == _hwnd)
                return;

            if (owner == _desktopOwnerHwnd && IsWindow(_desktopOwnerHwnd))
                return;

            // Use Win32 owner (GWLP_HWNDPARENT) rather than SetParent so Win+D keeps boxes visible
            // without breaking WPF transparency, DWM Acrylic, or multi-monitor coordinates.
            SetWindowLongPtr(_hwnd, GWLP_HWNDPARENT, owner);
            _desktopOwnerHwnd = owner;
        }
        catch (Exception ex)
        {
            LogService.Warn("DesktopLayerHelper.BindToDesktopOwner failed", ex);
        }
    }

    private static IntPtr FindDesktopOwnerWindow()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero &&
            FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
        {
            return progman;
        }

        IntPtr workerW = IntPtr.Zero;
        while ((workerW = FindWindowEx(IntPtr.Zero, workerW, "WorkerW", null)) != IntPtr.Zero)
        {
            if (FindWindowEx(workerW, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                return workerW;
        }

        return progman;
    }

    public bool MoveWindowBottom(int deviceX, int deviceY)
    {
        if (_disposed || _hwnd == IntPtr.Zero) return false;
        return SetWindowPos(_hwnd, HWND_BOTTOM, deviceX, deviceY, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void BeginTextInputActivation()
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        _allowTextInputActivation = true;
        ApplyNoActivateStyle(noActivate: false);
        SetForegroundWindow(_hwnd);
        SendToBottom();
    }

    public void EndTextInputActivation()
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        _allowTextInputActivation = false;
        ApplyNoActivateStyle(noActivate: true);
        SendToBottom();
    }

    private void ApplyNoActivateStyle(bool noActivate)
    {
        if (_hwnd == IntPtr.Zero) return;
        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        int updated = noActivate
            ? (exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)
            : ((exStyle | WS_EX_TOOLWINDOW) & ~WS_EX_NOACTIVATE);
        if (updated != exStyle)
            SetWindowLong(_hwnd, GWL_EXSTYLE, updated);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (WmTaskbarCreated != 0 && msg == WmTaskbarCreated)
        {
            _desktopOwnerHwnd = IntPtr.Zero;
            RebindDesktopOwner();
            return IntPtr.Zero;
        }

        switch (msg)
        {
            case WM_WINDOWPOSCHANGING when lParam != IntPtr.Zero:
            {
                var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                bool modified = false;

                if ((pos.flags & SWP_SHOWWINDOW) != 0)
                {
                    pos.flags &= ~SWP_NOZORDER;
                    pos.hwndInsertAfter = HWND_BOTTOM;
                    modified = true;
                }
                else if ((pos.flags & SWP_NOZORDER) == 0 && pos.hwndInsertAfter != HWND_BOTTOM)
                {
                    pos.hwndInsertAfter = HWND_BOTTOM;
                    modified = true;
                }

                if (!_allowTextInputActivation && (pos.flags & SWP_NOACTIVATE) == 0)
                {
                    pos.flags |= SWP_NOACTIVATE;
                    modified = true;
                }

                if (modified)
                    Marshal.StructureToPtr(pos, lParam, false);
                break;
            }

            case WM_MOUSEACTIVATE:
            {
                if (_shouldAllowMouseActivation?.Invoke() == true)
                {
                    _allowTextInputActivation = true;
                    ApplyNoActivateStyle(noActivate: false);
                    handled = true;
                    return MA_ACTIVATE;
                }

                handled = true;
                return MA_NOACTIVATE;
            }

            case WM_ACTIVATE:
            {
                int state = (int)(wParam.ToInt64() & 0xFFFF);
                if (state == WA_INACTIVE)
                {
                    if (_allowTextInputActivation)
                        EndTextInputActivation();
                }
                else
                {
                    SendToBottom();
                }
                break;
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        _desktopOwnerHwnd = IntPtr.Zero;
        _hwnd = IntPtr.Zero;
    }
}
