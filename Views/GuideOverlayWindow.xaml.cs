using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using DeskBox.Services;

namespace DeskBox.Views;

public partial class GuideOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private static readonly SolidColorBrush FigmaGuideBrush = CreateFrozenBrush();

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private readonly Line _lineX;
    private readonly Line _lineY;

    public GuideOverlayWindow()
    {
        InitializeComponent();

        _lineX = CreateGuideLine();
        _lineY = CreateGuideLine();
        GuideCanvas.Children.Add(_lineX);
        GuideCanvas.Children.Add(_lineY);
    }

    private static SolidColorBrush CreateFrozenBrush()
    {
        var b = new SolidColorBrush(System.Windows.Media.Color.FromArgb(220, 255, 59, 107));
        b.Freeze();
        return b;
    }

    private static Line CreateGuideLine() => new()
    {
        Stroke = FigmaGuideBrush,
        StrokeThickness = 1,
        StrokeDashArray = new DoubleCollection { 4, 3 },
        Visibility = Visibility.Collapsed,
        SnapsToDevicePixels = true
    };

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW);
    }

    public void BeginSession(Rect workArea)
    {
        Left = workArea.Left;
        Top = workArea.Top;
        Width = workArea.Width;
        Height = workArea.Height;
        _lineX.Visibility = Visibility.Collapsed;
        _lineY.Visibility = Visibility.Collapsed;
        Show();
    }

    public void UpdateGuides(SnapGuideLine? guideX, SnapGuideLine? guideY)
    {
        ApplyLine(_lineX, guideX);
        ApplyLine(_lineY, guideY);
    }

    private void ApplyLine(Line line, SnapGuideLine? guide)
    {
        if (guide is not { } g)
        {
            line.Visibility = Visibility.Collapsed;
            return;
        }

        line.X1 = g.X1 - Left;
        line.Y1 = g.Y1 - Top;
        line.X2 = g.X2 - Left;
        line.Y2 = g.Y2 - Top;
        line.Visibility = Visibility.Visible;
    }
}
