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
    private readonly double _width;
    private readonly double _height;
    private readonly Rect _workArea;
    private readonly List<Rect> _otherRects = new();
    private readonly List<(double Target, SnapGuideLine Guide)> _xTargets = new();
    private readonly List<(double Target, SnapGuideLine Guide)> _yTargets = new();

    public SnapSession(BoxWindow current, IEnumerable<BoxWindow> allBoxes)
    {
        var selfRect = SnapHelper.GetBoxRenderRect(current);
        _width = selfRect.Width;
        _height = selfRect.Height;
        _workArea = SnapHelper.GetWorkAreaDipForWindow(current, selfRect.Left + _width / 2, selfRect.Top + _height / 2);

        _xTargets.Add((_workArea.Left + SnapHelper.ScreenMargin, new SnapGuideLine(_workArea.Left + SnapHelper.ScreenMargin, _workArea.Top, _workArea.Left + SnapHelper.ScreenMargin, _workArea.Bottom)));
        _xTargets.Add((_workArea.Left + SnapHelper.ScreenLeftMargin, new SnapGuideLine(_workArea.Left + SnapHelper.ScreenLeftMargin, _workArea.Top, _workArea.Left + SnapHelper.ScreenLeftMargin, _workArea.Bottom)));
        _xTargets.Add((_workArea.Right - SnapHelper.ScreenMargin - _width, new SnapGuideLine(_workArea.Right - SnapHelper.ScreenMargin, _workArea.Top, _workArea.Right - SnapHelper.ScreenMargin, _workArea.Bottom)));

        _yTargets.Add((_workArea.Top + SnapHelper.ScreenMargin, new SnapGuideLine(_workArea.Left, _workArea.Top + SnapHelper.ScreenMargin, _workArea.Right, _workArea.Top + SnapHelper.ScreenMargin)));
        _yTargets.Add((_workArea.Bottom - SnapHelper.ScreenMargin - _height, new SnapGuideLine(_workArea.Left, _workArea.Bottom - SnapHelper.ScreenMargin, _workArea.Right, _workArea.Bottom - SnapHelper.ScreenMargin)));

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
            _xTargets.Add((oL, new SnapGuideLine(oL, Math.Min(oT, _workArea.Top), oL, Math.Max(oB, _workArea.Bottom))));
            _xTargets.Add((oR - _width, new SnapGuideLine(oR, Math.Min(oT, _workArea.Top), oR, Math.Max(oB, _workArea.Bottom))));
            _xTargets.Add((oCx - _width / 2, new SnapGuideLine(oCx, Math.Min(oT, _workArea.Top), oCx, Math.Max(oB, _workArea.Bottom))));

            // Bento 14px gap (right of other, left of other)
            _xTargets.Add((oR + SnapHelper.BentoGap, new SnapGuideLine(oR + SnapHelper.BentoGap, oT, oR + SnapHelper.BentoGap, oB)));
            _xTargets.Add((oL - SnapHelper.BentoGap - _width, new SnapGuideLine(oL - SnapHelper.BentoGap, oT, oL - SnapHelper.BentoGap, oB)));

            // Top-to-Top, Bottom-to-Bottom, Center-to-Center
            _yTargets.Add((oT, new SnapGuideLine(Math.Min(oL, _workArea.Left), oT, Math.Max(oR, _workArea.Right), oT)));
            _yTargets.Add((oB - _height, new SnapGuideLine(Math.Min(oL, _workArea.Left), oB, Math.Max(oR, _workArea.Right), oB)));
            _yTargets.Add((oCy - _height / 2, new SnapGuideLine(Math.Min(oL, _workArea.Left), oCy, Math.Max(oR, _workArea.Right), oCy)));

            // Bento 14px gap (below other, above other)
            _yTargets.Add((oB + SnapHelper.BentoGap, new SnapGuideLine(oL, oB + SnapHelper.BentoGap, oR, oB + SnapHelper.BentoGap)));
            _yTargets.Add((oT - SnapHelper.BentoGap - _height, new SnapGuideLine(oL, oT - SnapHelper.BentoGap, oR, oT - SnapHelper.BentoGap)));
        }
    }

    public Rect WorkArea => _workArea;

    public (double Left, double Top, SnapGuideLine? GuideX, SnapGuideLine? GuideY) Snap(
        double desiredLeft,
        double desiredTop,
        double currentLeft,
        double currentTop)
    {
        var (snappedX, guideX) = FindBest(desiredLeft, _xTargets);
        var (snappedY, guideY) = FindBest(desiredTop, _yTargets);

        snappedX = ClampToWorkAreaX(snappedX);
        snappedY = ClampToWorkAreaY(snappedY);

        var activeObstacles = new List<Rect>();
        var preOverlapping = new List<(Rect Obstacle, double CurrentArea)>();
        var currentInflated = new Rect(
            currentLeft - SnapHelper.MinBoxGap,
            currentTop - SnapHelper.MinBoxGap,
            _width + SnapHelper.MinBoxGap * 2,
            _height + SnapHelper.MinBoxGap * 2);

        foreach (var obs in _otherRects)
        {
            double area = GetIntersectionArea(currentInflated, obs);
            if (area > 0.5)
                preOverlapping.Add((obs, area));
            else
                activeObstacles.Add(obs);
        }

        double finalX = snappedX;
        double finalY = snappedY;

        if (!IsValidPosition(finalX, finalY, activeObstacles, preOverlapping))
        {
            // Strategy 1: Clamp X along currentTop, then clamp Y along new X
            double x1 = ClampAxisX(currentLeft, snappedX, currentTop, activeObstacles, preOverlapping);
            double y1 = ClampAxisY(currentTop, snappedY, x1, activeObstacles, preOverlapping);

            // Strategy 2: Clamp Y along currentLeft, then clamp X along new Y
            double y2 = ClampAxisY(currentTop, snappedY, currentLeft, activeObstacles, preOverlapping);
            double x2 = ClampAxisX(currentLeft, snappedX, y2, activeObstacles, preOverlapping);

            bool ok1 = IsValidPosition(x1, y1, activeObstacles, preOverlapping);
            bool ok2 = IsValidPosition(x2, y2, activeObstacles, preOverlapping);

            if (ok1 && ok2)
            {
                double dist1 = (x1 - snappedX) * (x1 - snappedX) + (y1 - snappedY) * (y1 - snappedY);
                double dist2 = (x2 - snappedX) * (x2 - snappedX) + (y2 - snappedY) * (y2 - snappedY);
                if (dist1 <= dist2)
                {
                    finalX = x1;
                    finalY = y1;
                }
                else
                {
                    finalX = x2;
                    finalY = y2;
                }
            }
            else if (ok1)
            {
                finalX = x1;
                finalY = y1;
            }
            else if (ok2)
            {
                finalX = x2;
                finalY = y2;
            }
            else
            {
                finalX = currentLeft;
                finalY = currentTop;
            }
        }

        if (Math.Abs(finalX - snappedX) > 0.5) guideX = null;
        if (Math.Abs(finalY - snappedY) > 0.5) guideY = null;

        return (finalX, finalY, guideX, guideY);
    }

    private double ClampToWorkAreaX(double x) =>
        Math.Max(_workArea.Left, Math.Min(_workArea.Right - _width, x));

    private double ClampToWorkAreaY(double y) =>
        Math.Max(_workArea.Top, Math.Min(_workArea.Bottom - _height, y));

    private double ClampAxisX(
        double startX,
        double targetX,
        double fixedY,
        List<Rect> activeObstacles,
        List<(Rect Obstacle, double CurrentArea)> preOverlapping)
    {
        if (Math.Abs(targetX - startX) < 0.1)
            return startX;

        double clamped = ClampToWorkAreaX(targetX);
        const double eps = 0.5;

        foreach (var obs in activeObstacles)
        {
            if (fixedY >= obs.Bottom + SnapHelper.MinBoxGap - eps ||
                fixedY + _height <= obs.Top - SnapHelper.MinBoxGap + eps)
                continue;

            if (targetX > startX && startX + _width <= obs.Left - SnapHelper.MinBoxGap + eps)
            {
                clamped = Math.Min(clamped, obs.Left - SnapHelper.MinBoxGap - _width);
            }
            else if (targetX < startX && startX >= obs.Right + SnapHelper.MinBoxGap - eps)
            {
                clamped = Math.Max(clamped, obs.Right + SnapHelper.MinBoxGap);
            }
        }

        if (!IsValidPosition(clamped, fixedY, activeObstacles, preOverlapping))
            return startX;

        return clamped;
    }

    private double ClampAxisY(
        double startY,
        double targetY,
        double fixedX,
        List<Rect> activeObstacles,
        List<(Rect Obstacle, double CurrentArea)> preOverlapping)
    {
        if (Math.Abs(targetY - startY) < 0.1)
            return startY;

        double clamped = ClampToWorkAreaY(targetY);
        const double eps = 0.5;

        foreach (var obs in activeObstacles)
        {
            if (fixedX >= obs.Right + SnapHelper.MinBoxGap - eps ||
                fixedX + _width <= obs.Left - SnapHelper.MinBoxGap + eps)
                continue;

            if (targetY > startY && startY + _height <= obs.Top - SnapHelper.MinBoxGap + eps)
            {
                clamped = Math.Min(clamped, obs.Top - SnapHelper.MinBoxGap - _height);
            }
            else if (targetY < startY && startY >= obs.Bottom + SnapHelper.MinBoxGap - eps)
            {
                clamped = Math.Max(clamped, obs.Bottom + SnapHelper.MinBoxGap);
            }
        }

        if (!IsValidPosition(fixedX, clamped, activeObstacles, preOverlapping))
            return startY;

        return clamped;
    }

    private bool IsValidPosition(
        double x,
        double y,
        List<Rect> activeObstacles,
        List<(Rect Obstacle, double CurrentArea)> preOverlapping)
    {
        const double eps = 0.5;
        foreach (var obs in activeObstacles)
        {
            if (x < obs.Right + SnapHelper.MinBoxGap - eps &&
                x + _width > obs.Left - SnapHelper.MinBoxGap + eps &&
                y < obs.Bottom + SnapHelper.MinBoxGap - eps &&
                y + _height > obs.Top - SnapHelper.MinBoxGap + eps)
            {
                return false;
            }
        }

        if (preOverlapping.Count > 0)
        {
            var candidateInflated = new Rect(
                x - SnapHelper.MinBoxGap,
                y - SnapHelper.MinBoxGap,
                _width + SnapHelper.MinBoxGap * 2,
                _height + SnapHelper.MinBoxGap * 2);
            foreach (var (obs, curArea) in preOverlapping)
            {
                if (GetIntersectionArea(candidateInflated, obs) > curArea + 1.0)
                    return false;
            }
        }

        return true;
    }

    private static double GetIntersectionArea(Rect a, Rect b)
    {
        var inter = Rect.Intersect(a, b);
        return inter.IsEmpty ? 0 : inter.Width * inter.Height;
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
            ? 40.0
            : (box.ActualHeight > 0 ? box.ActualHeight : box.Height);
        return new Rect(box.Left, box.Top, Math.Max(200, w), Math.Max(40, h));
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
                double curH = current.Category.IsCollapsed ? 40.0 : (current.ActualHeight > 0 ? current.ActualHeight : current.Height);
                if (current.Top + curH <= obs.Top - MinBoxGap + eps)
                    clamped = Math.Min(clamped, obs.Top - MinBoxGap);
            }
        }

        return isTopEdge
            ? Math.Min(fixedEdgeY - minHeight, clamped)
            : Math.Max(fixedEdgeY + minHeight, clamped);
    }

    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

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
