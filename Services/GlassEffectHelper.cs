using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DeskBox.Services;

/// <summary>
/// Provides Win11 native anti-aliased rounded corners (DWMWCP_ROUND),
/// DWM border suppression (no double-ring ghosting), Acrylic glass, and drag/animation degradation.
/// Gracefully falls back to anti-aliased WPF frosted glass on Win10.
/// </summary>
public static class GlassEffectHelper
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;
    private const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

    private enum AccentState
    {
        ACCENT_DISABLED = 0,
        ACCENT_ENABLE_ACRYLICBLURBEHIND = 4
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public AccentState AccentState;
        public uint AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);

    private static bool IsWindows11OrLater => Environment.OSVersion.Version.Build >= 22000;

    public static void AttachGlass(Window window, byte tintAlpha = 0x01, byte r = 0x14, byte g = 0x15, byte b = 0x1A)
    {
        if (window == null) return;

        void ApplyOnReady()
        {
            ApplyWin11CornerAndBorder(window);
            SetAcrylicAccent(window, enabled: true, tintAlpha, r, g, b);
        }

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            ApplyOnReady();
        }
        else
        {
            window.SourceInitialized += (_, _) => ApplyOnReady();
        }
    }

    public static void SetDragDegraded(Window window, bool degraded, byte tintAlpha = 0x01, byte r = 0x14, byte g = 0x15, byte b = 0x1A)
    {
        SetAcrylicAccent(window, enabled: !degraded, tintAlpha, r, g, b);
    }

    public static void SetHibernated(Window window, bool hibernated, byte tintAlpha = 0x01, byte r = 0x14, byte g = 0x15, byte b = 0x1A)
    {
        SetAcrylicAccent(window, enabled: !hibernated, tintAlpha, r, g, b);
    }

    public static void PlayPopupEnterAnimation(FrameworkElement target)
    {
        if (target == null) return;

        var scale = new ScaleTransform(0.96, 0.96);
        target.RenderTransformOrigin = new Point(0.5, 0.5);
        target.RenderTransform = scale;
        target.Opacity = 0;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(160);

        target.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1.0, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1.0, duration) { EasingFunction = ease });
    }

    private static void ApplyWin11CornerAndBorder(Window window)
    {
        if (!IsWindows11OrLater)
            return;

        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int preference = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));

            // Suppress Win11 system border so only our 1px WPF glass border renders (prevents double-ring ghosting).
            uint borderColorNone = DWMWA_COLOR_NONE;
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColorNone, sizeof(uint));
        }
        catch
        {
            // Graceful fallback
        }
    }

    private static void SetAcrylicAccent(Window window, bool enabled, byte tintAlpha, byte r, byte g, byte b)
    {
        // Only enable Win32 Acrylic on Win11 where DWM handles anti-aliased rounded clipping cleanly;
        // on Win10 fall back to crisp anti-aliased WPF frosted glass without rectangular blur bleed.
        if (!IsWindows11OrLater)
            return;

        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var state = enabled ? AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND : AccentState.ACCENT_DISABLED;
            uint abgr = ((uint)tintAlpha << 24) | ((uint)b << 16) | ((uint)g << 8) | r;

            var accent = new AccentPolicy
            {
                AccentState = state,
                AccentFlags = 0,
                GradientColor = abgr
            };

            int size = Marshal.SizeOf<AccentPolicy>();
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = 19, // WCA_ACCENT_POLICY
                    Data = ptr,
                    SizeOfData = size
                };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
        catch (Exception ex)
        {
            LogService.Warn("SetAcrylicAccent failed; falling back to WPF glass", ex);
        }
    }
}
