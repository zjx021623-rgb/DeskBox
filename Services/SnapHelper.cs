using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using DeskBox.Views;

namespace DeskBox.Services;

public readonly record struct SnapGuideLine(double X1, double Y1, double X2, double Y2);

public sealed class SnapSession
{
    private readonly BoxWindow _current;
    private readonly double _width;
    private readonly double _height;
    private readonly Rect _workArea;
    private readonly List<Rect> _allWorkAreas;
    private readonly Rect _virtualWorkArea;
    private readonly List<Rect> _otherRects = new();
    private readonly List<(double Target, SnapGuideLine Guide)> _xTargets = new();
    private readonly List<(double Target, SnapGuideLine Guide)> _yTargets = new();

    public SnapSession(BoxWindow current, IEnumerable<BoxWindow> allBoxes)
    {
        _current = current;
        var selfRect = SnapHelper.GetBoxRenderRect(current);
        _width = selfRect.Width;
        _height = selfRect.Height;
        _workArea = SnapHelper.GetWorkAreaDipForWindow(current, selfRect.Left + _width / 2, selfRect.Top + _height / 2);
        _allWorkAreas = SnapHelper.GetAllMonitorWorkAreasDip(current);

        if (_allWorkAreas.Count > 0)
        {
            double minL = double.MaxValue, minT = double.MaxValue, maxR = double.MinValue, maxB = double.MinValue;
            foreach (var wa in _allWorkAreas)
            {
                minL = Math.Min(minL, wa.Left);
                minT = Math.Min(minT, wa.Top);
                maxR = Math.Max(maxR, wa.Right);
                maxB = Math.Max(maxB, wa.Bottom);

                _xTargets.Add((wa.Left + SnapHelper.ScreenMargin, new SnapGuideLine(wa.Left + SnapHelper.ScreenMargin, wa.Top, wa.Left + SnapHelper.ScreenMargin, wa.Bottom)));
                _xTargets.Add((wa.Left + SnapHelper.ScreenLeftMargin, new SnapGuideLine(wa.Left + SnapHelper.ScreenLeftMargin, wa.Top, wa.Left + SnapHelper.ScreenLeftMargin, wa.Bottom)));
                _xTargets.Add((wa.Right - SnapHelper.ScreenMargin - _width, new SnapGuideLine(wa.Right - SnapHelper.ScreenMargin, wa.Top, wa.Right - SnapHelper.ScreenMargin, wa.Bottom)));

                _yTargets.Add((wa.Top + SnapHelper.ScreenMargin, new SnapGuideLine(wa.Left, wa.Top + SnapHelper.ScreenMargin, wa.Right, wa.Top + SnapHelper.ScreenMargin)));
                _yTargets.Add((wa.Bottom - SnapHelper.ScreenMargin - _height, new SnapGuideLine(wa.Left, wa.Bottom - SnapHelper.ScreenMargin, wa.Right, wa.Bottom - SnapHelper.ScreenMargin)));
            }
            _virtualWorkArea = new Rect(minL, minT, Math.Max(1, maxR - minL), Math.Max(1, maxB - minT));
        }
        else
        {
            _virtualWorkArea = _workArea;
            _xTargets.Add((_workArea.Left + SnapHelper.ScreenMargin, new SnapGuideLine(_workArea.Left + SnapHelper.ScreenMargin, _workArea.Top, _workArea.Left + SnapHelper.ScreenMargin, _workArea.Bottom)));
            _xTargets.Add((_workArea.Left + SnapHelper.ScreenLeftMargin, new SnapGuideLine(_workArea.Left + SnapHelper.ScreenLeftMargin, _workArea.Top, _workArea.Left + SnapHelper.ScreenLeftMargin, _workArea.Bottom)));
            _xTargets.Add((_workArea.Right - SnapHelper.ScreenMargin - _width, new SnapGuideLine(_workArea.Right - SnapHelper.ScreenMargin, _workArea.Top, _workArea.Right - SnapHelper.ScreenMargin, _workArea.Bottom)));

            _yTargets.Add((_workArea.Top + SnapHelper.ScreenMargin, new SnapGuideLine(_workArea.Left, _workArea.Top + SnapHelper.ScreenMargin, _workArea.Right, _workArea.Top + SnapHelper.ScreenMargin)));
            _yTargets.Add((_workArea.Bottom - SnapHelper.ScreenMargin - _height, new SnapGuideLine(_workArea.Left, _workArea.Bottom - SnapHelper.ScreenMargin, _workArea.Right, _workArea.Bottom - SnapHelper.ScreenMargin)));
        }

        foreach (var rect in SnapHelper.GetOtherBoxRects(current, allBoxes))
        {
            _otherRects.Add(rect);

            double oL = rect.Left;
            double oR = rect.Right;
            double oCx = rect.Left + rect.Width / 2;
            double oT = rect.Top;
            double oB = rect.Bottom;
            double oCy = rect.Top + rect.Height / 2;

            // Left-to-Left, Right-to-Right, Center-to-Center
            _xTargets.Add((oL, new SnapGuideLine(oL, Math.Min(oT, _virtualWorkArea.Top), oL, Math.Max(oB, _virtualWorkArea.Bottom))));
            _xTargets.Add((oR - _width, new SnapGuideLine(oR, Math.Min(oT, _virtualWorkArea.Top), oR, Math.Max(oB, _virtualWorkArea.Bottom))));
            _xTargets.Add((oCx - _width / 2, new SnapGuideLine(oCx, Math.Min(oT, _virtualWorkArea.Top), oCx, Math.Max(oB, _virtualWorkArea.Bottom))));

            // Bento 14px gap (right of other, left of other)
            _xTargets.Add((oR + SnapHelper.BentoGap, new SnapGuideLine(oR + SnapHelper.BentoGap, oT, oR + SnapHelper.BentoGap, oB)));
            _xTargets.Add((oL - SnapHelper.BentoGap - _width, new SnapGuideLine(oL - SnapHelper.BentoGap, oT, oL - SnapHelper.BentoGap, oB)));

            // Top-to-Top, Bottom-to-Bottom, Center-to-Center
            _yTargets.Add((oT, new SnapGuideLine(Math.Min(oL, _virtualWorkArea.Left), oT, Math.Max(oR, _virtualWorkArea.Right), oT)));
            _yTargets.Add((oB - _height, new SnapGuideLine(Math.Min(oL, _virtualWorkArea.Left), oB, Math.Max(oR, _virtualWorkArea.Right), oB)));
            _yTargets.Add((oCy - _height / 2, new SnapGuideLine(Math.Min(oL, _virtualWorkArea.Left), oCy, Math.Max(oR, _virtualWorkArea.Right), oCy)));

            // Bento 14px gap (below other, above other)
            _yTargets.Add((oB + SnapHelper.BentoGap, new SnapGuideLine(oL, oB + SnapHelper.BentoGap, oR, oB + SnapHelper.BentoGap)));
            _yTargets.Add((oT - SnapHelper.BentoGap - _height, new SnapGuideLine(oL, oT - SnapHelper.BentoGap, oR, oT - SnapHelper.BentoGap)));
        }
    }

    public Rect WorkArea => _workArea;

    public (double Left, double Top, SnapGuideLine? GuideX, SnapGuideLine? GuideY, bool IsOverlapping, Rect TargetWorkArea) Snap(
        double desiredLeft,
        double desiredTop)
    {
        var (snappedX, guideX) = FindBest(desiredLeft, _xTargets);
        var (snappedY, guideY) = FindBest(desiredTop, _yTargets);

        var targetWa = SnapHelper.GetWorkAreaDipForWindow(_current, snappedX + _width / 2, snappedY + _height / 2);

        if (_allWorkAreas.Count <= 1)
        {
            snappedX = ClampToWorkAreaX(snappedX, targetWa);
            snappedY = ClampToWorkAreaY(snappedY, targetWa);
        }
        else
        {
            // Multi-monitor: allow crossing screen seams smoothly, keep center within virtual desktop envelope
            snappedX = Math.Max(_virtualWorkArea.Left - _width / 2, Math.Min(_virtualWorkArea.Right - _width / 2, snappedX));
            snappedY = Math.Max(_virtualWorkArea.Top, Math.Min(_virtualWorkArea.Bottom - _height / 2, snappedY));
        }

        bool overlapping = IsColliding(snappedX, snappedY);
        return (snappedX, snappedY, guideX, guideY, overlapping, targetWa);
    }

    public (double Left, double Top) ResolveDropPosition(
        double dropLeft,
        double dropTop,
        double dragStartLeft,
        double dragStartTop)
    {
        var targetWa = SnapHelper.GetWorkAreaDipForWindow(_current, dropLeft + _width / 2, dropTop + _height / 2);
        double clampedDropX = ClampToWorkAreaX(dropLeft, targetWa);
        double clampedDropY = ClampToWorkAreaY(dropTop, targetWa);

        if (!IsColliding(clampedDropX, clampedDropY))
            return (Math.Round(clampedDropX), Math.Round(clampedDropY));

        var candidates = new List<(double X, double Y)>();

        // 1. Prefer Bento 14px & MinBoxGap 10px positions adjacent to other boxes
        foreach (var obs in _otherRects)
        {
            double[] xs =
            {
                clampedDropX,
                obs.Left,
                obs.Right - _width,
                obs.Left - SnapHelper.BentoGap - _width,
                obs.Right + SnapHelper.BentoGap,
                obs.Left - SnapHelper.MinBoxGap - _width,
                obs.Right + SnapHelper.MinBoxGap
            };
            double[] ys =
            {
                clampedDropY,
                obs.Top,
                obs.Bottom - _height,
                obs.Top - SnapHelper.BentoGap - _height,
                obs.Bottom + SnapHelper.BentoGap,
                obs.Top - SnapHelper.MinBoxGap - _height,
                obs.Bottom + SnapHelper.MinBoxGap
            };

            foreach (var x in xs)
            {
                foreach (var y in ys)
                {
                    candidates.Add((ClampToWorkAreaX(x, targetWa), ClampToWorkAreaY(y, targetWa)));
                }
            }
        }

        // 2. Fallback coarse grid across the target screen's WorkArea
        double maxX = Math.Max(targetWa.Left, targetWa.Right - _width);
        double maxY = Math.Max(targetWa.Top, targetWa.Bottom - _height);
        for (double y = targetWa.Top + SnapHelper.ScreenMargin; y <= maxY + 0.5; y += 24)
        {
            for (double x = targetWa.Left + SnapHelper.ScreenMargin; x <= maxX + 0.5; x += 24)
            {
                candidates.Add((ClampToWorkAreaX(x, targetWa), ClampToWorkAreaY(y, targetWa)));
            }
        }

        double bestX = clampedDropX;
        double bestY = clampedDropY;
        double bestDistSq = double.MaxValue;
        bool found = false;

        foreach (var (cx, cy) in candidates)
        {
            if (IsColliding(cx, cy))
                continue;

            double dx = cx - clampedDropX;
            double dy = cy - clampedDropY;
            double distSq = dx * dx + dy * dy;
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestX = cx;
                bestY = cy;
                found = true;
            }
        }

        if (found)
            return (Math.Round(bestX), Math.Round(bestY));

        // 3. No free space available in target WorkArea: safely revert to drag start position
        var startWa = SnapHelper.GetWorkAreaDipForWindow(_current, dragStartLeft + _width / 2, dragStartTop + _height / 2);
        return (Math.Round(ClampToWorkAreaX(dragStartLeft, startWa)), Math.Round(ClampToWorkAreaY(dragStartTop, startWa)));
    }

    private double ClampToWorkAreaX(double x, Rect workArea) =>
        Math.Max(workArea.Left, Math.Min(workArea.Right - _width, x));

    private double ClampToWorkAreaY(double y, Rect workArea) =>
        Math.Max(workArea.Top, Math.Min(workArea.Bottom - _height, y));

    private bool IsColliding(double x, double y)
    {
        const double eps = 0.5;
        foreach (var obs in _otherRects)
        {
            if (x < obs.Right + SnapHelper.MinBoxGap - eps &&
                x + _width > obs.Left - SnapHelper.MinBoxGap + eps &&
                y < obs.Bottom + SnapHelper.MinBoxGap - eps &&
                y + _height > obs.Top - SnapHelper.MinBoxGap + eps)
            {
                return true;
            }
        }
        return false;
    }

    private static (double Value, SnapGuideLine? Guide) FindBest(double desired, List<(double Target, SnapGuideLine Guide)> targets)
    {
        double best = desired;
        SnapGuideLine? bestGuide = null;
        double minDist = SnapHelper.SnapThreshold;

        foreach (var (target, guide) in targets)
        {
            double dist = Math.Abs(desired - target);
            if (dist < minDist)
            {
                minDist = dist;
                best = target;
                bestGuide = guide;
            }
        }

        return minDist < SnapHelper.SnapThreshold ? (Math.Round(best), bestGuide) : (desired, null);
    }
}

public static class SnapHelper
{
    public const double BentoGap = 14.0;
    public const double MinBoxGap = 10.0;
    public const double ScreenMargin = 28.0;
    public const double ScreenLeftMargin = 112.0;
    public const double SnapThreshold = 12.0;

    public static Rect GetBoxRenderRect(BoxWindow box)
    {
        double w = box.ActualWidth > 0 ? box.ActualWidth : box.Width;
        double h = box.Category.IsCollapsed
            ? 38.0
            : (box.ActualHeight > 0 ? box.ActualHeight : box.Height);
        return new Rect(box.Left, box.Top, Math.Max(200, w), Math.Max(38, h));
    }

    public static List<Rect> GetOtherBoxRects(BoxWindow current, IEnumerable<BoxWindow> allBoxes)
    {
        var rects = new List<Rect>();
        foreach (var other in allBoxes)
        {
            if (ReferenceEquals(other, current) || !other.IsVisible)
                continue;
            rects.Add(GetBoxRenderRect(other));
        }
        return rects;
    }

    public static double ClampResizeHorizontal(
        BoxWindow current,
        IEnumerable<BoxWindow> allBoxes,
        bool isLeftEdge,
        double fixedEdgeX,
        double desiredMovingX,
        double top,
        double bottom,
        double minWidth = 200.0)
    {
        var workArea = GetWorkAreaDipForWindow(current, (fixedEdgeX + desiredMovingX) / 2, (top + bottom) / 2);
        double clamped = isLeftEdge
            ? Math.Max(workArea.Left, Math.Min(fixedEdgeX - minWidth, desiredMovingX))
            : Math.Min(workArea.Right, Math.Max(fixedEdgeX + minWidth, desiredMovingX));

        const double eps = 0.5;
        foreach (var obs in GetOtherBoxRects(current, allBoxes))
        {
            if (top >= obs.Bottom + MinBoxGap - eps || bottom <= obs.Top - MinBoxGap + eps)
                continue;

            if (isLeftEdge && obs.Right <= fixedEdgeX - minWidth + eps)
            {
                if (current.Left >= obs.Right + MinBoxGap - eps)
                    clamped = Math.Max(clamped, obs.Right + MinBoxGap);
            }
            else if (!isLeftEdge && obs.Left >= fixedEdgeX + minWidth - eps)
            {
                if (current.Left + current.Width <= obs.Left - MinBoxGap + eps)
                    clamped = Math.Min(clamped, obs.Left - MinBoxGap);
            }
        }

        return isLeftEdge
            ? Math.Min(fixedEdgeX - minWidth, clamped)
            : Math.Max(fixedEdgeX + minWidth, clamped);
    }

    public static double ClampResizeVertical(
        BoxWindow current,
        IEnumerable<BoxWindow> allBoxes,
        bool isTopEdge,
        double fixedEdgeY,
        double desiredMovingY,
        double left,
        double right,
        double minHeight = 140.0)
    {
        var workArea = GetWorkAreaDipForWindow(current, (left + right) / 2, (fixedEdgeY + desiredMovingY) / 2);
        double clamped = isTopEdge
            ? Math.Max(workArea.Top, Math.Min(fixedEdgeY - minHeight, desiredMovingY))
            : Math.Min(workArea.Bottom, Math.Max(fixedEdgeY + minHeight, desiredMovingY));

        const double eps = 0.5;
        foreach (var obs in GetOtherBoxRects(current, allBoxes))
        {
            if (left >= obs.Right + MinBoxGap - eps || right <= obs.Left - MinBoxGap + eps)
                continue;

            if (isTopEdge && obs.Bottom <= fixedEdgeY - minHeight + eps)
            {
                if (current.Top >= obs.Bottom + MinBoxGap - eps)
                    clamped = Math.Max(clamped, obs.Bottom + MinBoxGap);
            }
            else if (!isTopEdge && obs.Top >= fixedEdgeY + minHeight - eps)
            {
                double curH = current.Category.IsCollapsed ? 38.0 : (current.ActualHeight > 0 ? current.ActualHeight : current.Height);
                if (current.Top + curH <= obs.Top - MinBoxGap + eps)
                    clamped = Math.Min(clamped, obs.Top - MinBoxGap);
            }
        }

        return isTopEdge
            ? Math.Min(fixedEdgeY - minHeight, clamped)
            : Math.Max(fixedEdgeY + minHeight, clamped);
    }

    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const uint MONITORINFOF_PRIMARY = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    public static List<Rect> GetAllMonitorWorkAreasDip(Visual visual)
    {
        var source = PresentationSource.FromVisual(visual);
        Matrix fromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;

        var areas = new List<Rect>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMonitor, ref mi))
            {
                var topLeft = fromDevice.Transform(new Point(mi.rcWork.Left, mi.rcWork.Top));
                var bottomRight = fromDevice.Transform(new Point(mi.rcWork.Right, mi.rcWork.Bottom));
                areas.Add(new Rect(topLeft, bottomRight));
            }
            return true;
        }, IntPtr.Zero);
        return areas;
    }

    public static (Rect Primary, List<Rect> Secondaries) GetPrimaryAndSecondaryWorkAreasDip(Visual? referenceVisual = null)
    {
        var rawMonitors = new List<(RECT Work, bool IsPrimary)>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
            {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(hMonitor, ref mi))
                {
                    if (mi.rcWork.Right > mi.rcWork.Left && mi.rcWork.Bottom > mi.rcWork.Top)
                        rawMonitors.Add((mi.rcWork, (mi.dwFlags & MONITORINFOF_PRIMARY) != 0));
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            LogService.Warn("GetPrimaryAndSecondaryWorkAreasDip failed; falling back to SystemParameters.WorkArea", ex);
        }

        if (rawMonitors.Count == 0)
            return (SystemParameters.WorkArea, new List<Rect>());

        double scaleX = 1.0;
        double scaleY = 1.0;
        var primaryRaw = rawMonitors.Find(m => m.IsPrimary);
        bool hasPrimary = primaryRaw.Work.Right > primaryRaw.Work.Left && primaryRaw.Work.Bottom > primaryRaw.Work.Top;

        var sysPrimaryWa = SystemParameters.WorkArea;
        if (hasPrimary && sysPrimaryWa.Width > 1.0 && sysPrimaryWa.Height > 1.0)
        {
            scaleX = (primaryRaw.Work.Right - primaryRaw.Work.Left) / sysPrimaryWa.Width;
            scaleY = (primaryRaw.Work.Bottom - primaryRaw.Work.Top) / sysPrimaryWa.Height;
        }
        else if (referenceVisual != null)
        {
            var source = PresentationSource.FromVisual(referenceVisual);
            if (source?.CompositionTarget != null)
            {
                var toDevice = source.CompositionTarget.TransformToDevice;
                if (toDevice.M11 > 0) scaleX = toDevice.M11;
                if (toDevice.M22 > 0) scaleY = toDevice.M22;
            }
            else
            {
                var dpi = VisualTreeHelper.GetDpi(referenceVisual);
                if (dpi.DpiScaleX > 0) scaleX = dpi.DpiScaleX;
                if (dpi.DpiScaleY > 0) scaleY = dpi.DpiScaleY;
            }
        }

        if (scaleX <= 0.1) scaleX = 1.0;
        if (scaleY <= 0.1) scaleY = 1.0;

        Rect? primaryDip = null;
        var secondaries = new List<Rect>();

        foreach (var (work, isPrimary) in rawMonitors)
        {
            double left = work.Left / scaleX;
            double top = work.Top / scaleY;
            double width = (work.Right - work.Left) / scaleX;
            double height = (work.Bottom - work.Top) / scaleY;
            if (width < 200 || height < 200)
                continue;

            var rect = new Rect(left, top, width, height);
            if (isPrimary && primaryDip == null)
                primaryDip = rect;
            else
                secondaries.Add(rect);
        }

        if (primaryDip == null)
            primaryDip = sysPrimaryWa;

        secondaries.Sort((a, b) =>
        {
            int areaCmp = (b.Width * b.Height).CompareTo(a.Width * a.Height);
            return areaCmp != 0 ? areaCmp : a.Left.CompareTo(b.Left);
        });

        return (primaryDip.Value, secondaries);
    }

    public static string GetDisplayLayoutSignature()
    {
        var parts = new List<string>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMonitor, ref mi))
            {
                parts.Add($"M[{mi.rcMonitor.Left},{mi.rcMonitor.Top},{mi.rcMonitor.Right},{mi.rcMonitor.Bottom}]W[{mi.rcWork.Left},{mi.rcWork.Top},{mi.rcWork.Right},{mi.rcWork.Bottom}]");
            }
            return true;
        }, IntPtr.Zero);

        parts.Sort(StringComparer.Ordinal);
        var primaryWa = SystemParameters.WorkArea;
        parts.Add($"PWA[{primaryWa.Left:F0},{primaryWa.Top:F0},{primaryWa.Width:F0},{primaryWa.Height:F0}]");
        return string.Join("|", parts);
    }

    public static Point GetCursorDipPosition(Visual visual)
    {
        if (!GetCursorPos(out var screenPt))
        {
            LogService.Warn("GetCursorPos failed in SnapHelper.GetCursorDipPosition");
            return new Point(0, 0);
        }

        var source = PresentationSource.FromVisual(visual);
        if (source?.CompositionTarget != null)
            return source.CompositionTarget.TransformFromDevice.Transform(new Point(screenPt.X, screenPt.Y));
        return new Point(screenPt.X, screenPt.Y);
    }

    public static Rect GetWorkAreaDipForWindow(Window window, double centerX, double centerY)
    {
        var source = PresentationSource.FromVisual(window);
        Matrix toDevice = source?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        Matrix fromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;

        var devicePt = toDevice.Transform(new Point(centerX, centerY));
        var hMonitor = MonitorFromPoint(
            new POINT { X = (int)Math.Round(devicePt.X), Y = (int)Math.Round(devicePt.Y) },
            MONITOR_DEFAULTTONEAREST);

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (hMonitor != IntPtr.Zero && GetMonitorInfo(hMonitor, ref mi))
        {
            var topLeft = fromDevice.Transform(new Point(mi.rcWork.Left, mi.rcWork.Top));
            var bottomRight = fromDevice.Transform(new Point(mi.rcWork.Right, mi.rcWork.Bottom));
            return new Rect(topLeft, bottomRight);
        }

        LogService.Warn("GetMonitorInfo failed in SnapHelper.GetWorkAreaDipForWindow, falling back to SystemParameters.WorkArea");
        return SystemParameters.WorkArea;
    }

    public static double SnapHorizontalEdge(BoxWindow current, IEnumerable<BoxWindow> allBoxes, double desiredX)
    {
        var workArea = GetWorkAreaDipForWindow(current, desiredX, current.Top + current.Height / 2);
        var targets = new List<double>
        {
            workArea.Left + ScreenMargin,
            workArea.Left + ScreenLeftMargin,
            workArea.Right - ScreenMargin
        };

        foreach (var other in allBoxes)
        {
            if (ReferenceEquals(other, current) || !other.IsVisible)
                continue;

            targets.Add(other.Left);
            targets.Add(other.Left + other.Width);
            targets.Add(other.Left - BentoGap);
            targets.Add(other.Left + other.Width + BentoGap);
        }

        return SnapToNearest(desiredX, targets);
    }

    public static double SnapVerticalEdge(BoxWindow current, IEnumerable<BoxWindow> allBoxes, double desiredY)
    {
        var workArea = GetWorkAreaDipForWindow(current, current.Left + current.Width / 2, desiredY);
        var targets = new List<double>
        {
            workArea.Top + ScreenMargin,
            workArea.Bottom - ScreenMargin
        };

        foreach (var other in allBoxes)
        {
            if (ReferenceEquals(other, current) || !other.IsVisible)
                continue;

            targets.Add(other.Top);
            targets.Add(other.Top + other.Height);
            targets.Add(other.Top - BentoGap);
            targets.Add(other.Top + other.Height + BentoGap);
        }

        return SnapToNearest(desiredY, targets);
    }

    private static double SnapToNearest(double value, List<double> targets)
    {
        double best = value;
        double minDist = SnapThreshold;

        foreach (var target in targets)
        {
            double dist = Math.Abs(value - target);
            if (dist < minDist)
            {
                minDist = dist;
                best = target;
            }
        }

        return minDist < SnapThreshold ? Math.Round(best) : value;
    }
}
