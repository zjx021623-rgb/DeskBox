using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DeskBox.Models;
using DeskBox.Services;

namespace DeskBox.Views;

public partial class BoxWindow : Window
{
    private static readonly SolidColorBrush NormalBorderBrush = CreateFrozenBrush(0x12, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush DropHighlightBrush = CreateFrozenBrush(0xCC, 0x4C, 0xC2, 0xFF);
    private static readonly SolidColorBrush OverlapWarningBrush = CreateFrozenBrush(0xCC, 0xFB, 0x92, 0x3C);

    private static readonly SolidColorBrush LightItemHoverBrush = CreateFrozenBrush(0x12, 0x00, 0x00, 0x00);
    private static readonly SolidColorBrush LightItemHoverBorderBrush = CreateFrozenBrush(0x14, 0x00, 0x00, 0x00);
    private static readonly SolidColorBrush LightHeaderButtonHoverBrush = CreateFrozenBrush(0x14, 0x00, 0x00, 0x00);
    private static readonly SolidColorBrush DarkItemHoverBorderBrush = CreateFrozenBrush(0x14, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush DarkHeaderButtonHoverBrush = CreateFrozenBrush(0x16, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush LightScrollThumbBrush = CreateFrozenBrush(0x38, 0x00, 0x00, 0x00);
    private static readonly SolidColorBrush LightScrollThumbHoverBrush = CreateFrozenBrush(0x66, 0x00, 0x00, 0x00);

    private static readonly SolidColorBrush DarkItemHoverBrush = CreateFrozenBrush(0x1F, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush DarkScrollThumbBrush = CreateFrozenBrush(0x48, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush DarkScrollThumbHoverBrush = CreateFrozenBrush(0x88, 0xFF, 0xFF, 0xFF);

    private readonly CategoryConfig _category;
    private readonly OrganizerService _organizer;
    private readonly Action _saveConfigCallback;
    private readonly Action? _openSettingsCallback;
    private readonly Func<(string BgColor, double Opacity)>? _getGlobalAppearance;
    private readonly IReadOnlyList<BoxWindow> _allBoxes;
    private readonly Func<bool> _isLayoutLocked;
    private DesktopLayerHelper? _desktopLayer;
    private SolidColorBrush _normalBorderBrush = NormalBorderBrush;
    private List<DesktopItem> _allItems = new();
    private readonly ObservableCollection<DesktopItem> _items = new();
    private bool _isInitializing = true;
    private double _expandedHeight;
    private int _refreshVersion;
    private int _visibilityAnimVersion;
    private int _collapseAnimVersion;
    private int _headerActionsAnimVersion;
    private bool _isHiding;
    private bool _isHibernated;
    private bool _isClosed;
    private System.Windows.Media.Color _currentTintRgb = System.Windows.Media.Color.FromRgb(0x14, 0x15, 0x1A);

    private bool _isDraggingHeader;
    private System.Windows.Point _dragStartScreen;
    private double _dragStartLeft;
    private double _dragStartTop;
    private SnapSession? _snapSession;
    private GuideOverlayWindow? _guideOverlay;
    private Rect _activeGuideWorkArea;

    private System.Windows.Point _resizeStartCursor;
    private double _resizeStartLeft;
    private double _resizeStartTop;
    private double _resizeStartWidth;
    private double _resizeStartHeight;

    private System.Windows.Point? _itemDragStartPoint;
    private DesktopItem? _itemDragCandidate;

    public CategoryConfig Category => _category;

    public BoxWindow(
        CategoryConfig category,
        OrganizerService organizer,
        IReadOnlyList<BoxWindow> allBoxes,
        Func<bool> isLayoutLocked,
        Action saveConfigCallback,
        Action? openSettingsCallback = null,
        Func<(string BgColor, double Opacity)>? getGlobalAppearance = null)
    {
        InitializeComponent();
        _category = category;
        _organizer = organizer;
        _allBoxes = allBoxes;
        _isLayoutLocked = isLayoutLocked;
        _saveConfigCallback = saveConfigCallback;
        _openSettingsCallback = openSettingsCallback;
        _getGlobalAppearance = getGlobalAppearance;

        ItemsList.ItemsSource = _items;
        TitleText.Text = _category.Name;
        ApplyAccentColor();
        ApplyAppearance();

        Left = _category.Left;
        Top = _category.Top;
        Width = Math.Max(200, _category.Width);
        _expandedHeight = Math.Max(140, _category.Height);

        ApplyCollapsedState(_category.IsCollapsed, save: false, animate: false);
        GlassEffectHelper.AttachGlass(this, tintAlpha: 0x01, _currentTintRgb.R, _currentTintRgb.G, _currentTintRgb.B);
        IsVisibleChanged += Window_IsVisibleChanged;
        _isInitializing = false;
    }

    public void AnimateShow()
    {
        int ver = ++_visibilityAnimVersion;
        _isHiding = false;
        RootBorder.BeginAnimation(OpacityProperty, null);
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        bool wasVisible = IsVisible;
        if (!wasVisible)
            Show();
        SendToBottom();
        GlassEffectHelper.SetDragDegraded(this, true);

        if (wasVisible && !_category.IsCollapsed && _items.Count == 0)
            RefreshItems();

        var duration = TimeSpan.FromMilliseconds(150);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var opAnim = new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease };
        var sxAnim = new DoubleAnimation(0.97, 1.0, duration) { EasingFunction = ease };
        var syAnim = new DoubleAnimation(0.97, 1.0, duration) { EasingFunction = ease };

        opAnim.Completed += (_, _) =>
        {
            if (ver != _visibilityAnimVersion) return;
            RootBorder.BeginAnimation(OpacityProperty, null);
            RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            RootBorder.Opacity = 1.0;
            RootScale.ScaleX = 1.0;
            RootScale.ScaleY = 1.0;
            if (!_isDraggingHeader && !_isHibernated)
                GlassEffectHelper.SetDragDegraded(this, false, tintAlpha: 0x01, _currentTintRgb.R, _currentTintRgb.G, _currentTintRgb.B);
            SendToBottom();
        };

        RootBorder.BeginAnimation(OpacityProperty, opAnim);
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);
    }

    public void AnimateHide(Action? onHiddenCompleted = null)
    {
        int ver = ++_visibilityAnimVersion;
        _isHiding = true;
        if (!IsVisible)
        {
            _isHiding = false;
            ReleaseItemsForHiddenState();
            onHiddenCompleted?.Invoke();
            return;
        }

        GlassEffectHelper.SetDragDegraded(this, true);

        var duration = TimeSpan.FromMilliseconds(130);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        var opAnim = new DoubleAnimation(RootBorder.Opacity, 0.0, duration) { EasingFunction = ease };
        var sxAnim = new DoubleAnimation(RootScale.ScaleX, 0.97, duration) { EasingFunction = ease };
        var syAnim = new DoubleAnimation(RootScale.ScaleY, 0.97, duration) { EasingFunction = ease };

        opAnim.Completed += (_, _) =>
        {
            if (ver != _visibilityAnimVersion) return;
            _isHiding = false;
            Hide();
            ReleaseItemsForHiddenState();
            RootBorder.BeginAnimation(OpacityProperty, null);
            RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            RootBorder.Opacity = 1.0;
            RootScale.ScaleX = 1.0;
            RootScale.ScaleY = 1.0;
            if (!_isHibernated)
                GlassEffectHelper.SetDragDegraded(this, false, tintAlpha: 0x01, _currentTintRgb.R, _currentTintRgb.G, _currentTintRgb.B);
            onHiddenCompleted?.Invoke();
        };

        RootBorder.BeginAnimation(OpacityProperty, opAnim);
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);
    }

    private void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            if (!_isHiding)
                RefreshItems();
        }
        else
        {
            ReleaseItemsForHiddenState();
        }
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    public void ApplyAccentColor()
    {
        try
        {
            if (System.Windows.Media.ColorConverter.ConvertFromString(_category.AccentColor) is System.Windows.Media.Color accent)
                _ = accent; // 标题区不再使用彩色圆点，保留配置兼容
        }
        catch (Exception ex)
        {
            LogService.Warn($"Invalid accent color '{_category.AccentColor}' for category '{_category.Id}'", ex);
        }
    }

    public void ApplyAppearance()
    {
        try
        {
            var (globalBg, globalOpacity) = _getGlobalAppearance?.Invoke() ?? ("#14151A", 0.78);
            string hex = ConfigService.NormalizeHexColor(_category.BackgroundColor, null)
                         ?? ConfigService.NormalizeHexColor(globalBg, "#14151A")
                         ?? "#14151A";
            double opacity = ConfigService.ClampBoxOpacity(_category.BackgroundOpacity ?? globalOpacity);

            if (System.Windows.Media.ColorConverter.ConvertFromString(hex) is not System.Windows.Media.Color rgb)
                rgb = System.Windows.Media.Color.FromRgb(0x14, 0x15, 0x1A);

            byte alpha = (byte)Math.Round(opacity * 255.0);
            _currentTintRgb = rgb;
            RootBorder.Background = CreateFrozenBrush(alpha, rgb.R, rgb.G, rgb.B);
            if (!_isDraggingHeader && !_isHibernated)
                GlassEffectHelper.SetDragDegraded(this, false, tintAlpha: 0x01, rgb.R, rgb.G, rgb.B);

            double luma = (0.2126 * rgb.R + 0.7152 * rgb.G + 0.0722 * rgb.B) / 255.0;
            bool useDarkForeground = luma > 0.62 && opacity >= 0.55;
            if (useDarkForeground)
            {
                var primaryFg = CreateFrozenBrush(0xFF, 0x18, 0x18, 0x1B);
                var secondaryFg = CreateFrozenBrush(0xFF, 0x52, 0x52, 0x5B);
                var mutedFg = CreateFrozenBrush(0xAA, 0x3F, 0x3F, 0x46);

                TitleText.Foreground = primaryFg;
                ItemsList.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, primaryFg);
                CountText.Foreground = secondaryFg;
                SearchBtn.Foreground = secondaryFg;
                OpenFolderBtn.Foreground = secondaryFg;
                CollapseBtn.Foreground = secondaryFg;
                EmptyHintText.Foreground = mutedFg;
                SearchBox.Foreground = primaryFg;
                SearchPlaceholder.Foreground = mutedFg;
                SearchBar.Background = CreateFrozenBrush(0x14, 0x00, 0x00, 0x00);
                SearchBar.BorderBrush = CreateFrozenBrush(0x28, 0x00, 0x00, 0x00);
                _normalBorderBrush = CreateFrozenBrush(0x18, 0x00, 0x00, 0x00);

                Resources["ItemHoverBrush"] = LightItemHoverBrush;
                Resources["ItemHoverBorderBrush"] = LightItemHoverBorderBrush;
                Resources["HeaderButtonHoverBrush"] = LightHeaderButtonHoverBrush;
                Resources["ScrollThumbBrush"] = LightScrollThumbBrush;
                Resources["ScrollThumbHoverBrush"] = LightScrollThumbHoverBrush;
            }
            else
            {
                var primaryFg = CreateFrozenBrush(0xFF, 0xF4, 0xF4, 0xF5);
                var itemFg = CreateFrozenBrush(0xFF, 0xE4, 0xE4, 0xE7);
                var secondaryFg = CreateFrozenBrush(0xFF, 0xA1, 0xA1, 0xAA);
                var mutedFg = CreateFrozenBrush(0x66, 0xFF, 0xFF, 0xFF);

                TitleText.Foreground = primaryFg;
                ItemsList.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, itemFg);
                CountText.Foreground = secondaryFg;
                SearchBtn.Foreground = secondaryFg;
                OpenFolderBtn.Foreground = secondaryFg;
                CollapseBtn.Foreground = secondaryFg;
                EmptyHintText.Foreground = CreateFrozenBrush(0x55, 0xFF, 0xFF, 0xFF);
                SearchBox.Foreground = primaryFg;
                SearchPlaceholder.Foreground = mutedFg;
                SearchBar.Background = CreateFrozenBrush(0x18, 0xFF, 0xFF, 0xFF);
                SearchBar.BorderBrush = CreateFrozenBrush(0x24, 0xFF, 0xFF, 0xFF);
                _normalBorderBrush = NormalBorderBrush;

                Resources["ItemHoverBrush"] = DarkItemHoverBrush;
                Resources["ItemHoverBorderBrush"] = DarkItemHoverBorderBrush;
                Resources["HeaderButtonHoverBrush"] = DarkHeaderButtonHoverBrush;
                Resources["ScrollThumbBrush"] = DarkScrollThumbBrush;
                Resources["ScrollThumbHoverBrush"] = DarkScrollThumbHoverBrush;
            }

            RootBorder.BorderBrush = _normalBorderBrush;
        }
        catch (Exception ex)
        {
            LogService.Warn($"ApplyAppearance failed for category '{_category.Id}'", ex);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        _desktopLayer?.Dispose();
        _desktopLayer = null;
        _guideOverlay?.Close();
        _guideOverlay = null;
        base.OnClosed(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _desktopLayer?.Dispose();
        _desktopLayer = new DesktopLayerHelper(() =>
            SearchBar.Visibility == Visibility.Visible && DesktopLayerHelper.IsCursorOverElement(SearchBox));
        _desktopLayer.Attach(this);
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
            SendToBottom();
        }
    }

    public void SendToBottom()
    {
        _desktopLayer?.SendToBottom();
    }

    public void SetHibernating(bool hibernating)
    {
        if (_isClosed) return;
        _isHibernated = hibernating;

        if (hibernating)
        {
            GlassEffectHelper.SetHibernated(this, true);
            return;
        }

        if (IsVisible && !_isDraggingHeader && !_isHiding)
            GlassEffectHelper.SetHibernated(this, false, tintAlpha: 0x01, _currentTintRgb.R, _currentTintRgb.G, _currentTintRgb.B);

        _desktopLayer?.RebindDesktopOwner();
        _desktopLayer?.SendToBottom();
    }

    public void ApplyLayoutFromConfig()
    {
        _isInitializing = true;
        Left = _category.Left;
        Top = _category.Top;
        Width = Math.Max(200, _category.Width);
        _expandedHeight = Math.Max(140, _category.Height);
        ApplyCollapsedState(_category.IsCollapsed, save: false);
        _isInitializing = false;

        if (!_category.IsCollapsed && IsVisible && !_isHiding)
            RefreshItems();
    }

    public async void RefreshItems()
    {
        try
        {
            if (_isClosed) return;
            int version = ++_refreshVersion;
            if (_category.IsCollapsed || !IsVisible)
            {
                int count = await Task.Run(() => _organizer.CountItemsForCategory(_category));
                if (_isClosed || version != _refreshVersion)
                    return;

                _allItems = new List<DesktopItem>();
                _items.Clear();
                CountText.Text = count.ToString();
                return;
            }

            var newItems = await Task.Run(() => _organizer.GetItemsForCategory(_category));
            if (_isClosed || version != _refreshVersion)
                return;

            _allItems = newItems;
            ApplySearchFilter();
        }
        catch (Exception ex)
        {
            LogService.Warn($"RefreshItems failed for category '{_category.Id}'", ex);
        }
    }

    public void ReleaseItemsForHiddenState()
    {
        _refreshVersion++;
        _allItems = new List<DesktopItem>();
        _items.Clear();
    }

    private void ApplySearchFilter()
    {
        string keyword = SearchBox.Text.Trim();
        List<DesktopItem> filtered;

        if (string.IsNullOrEmpty(keyword))
        {
            filtered = _allItems;
            CountText.Text = _allItems.Count.ToString();
        }
        else
        {
            filtered = _allItems.FindAll(item =>
                item.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(item.FullPath).Contains(keyword, StringComparison.OrdinalIgnoreCase));
            CountText.Text = $"{filtered.Count}/{_allItems.Count}";
        }

        SyncItemsCollection(filtered);

        if (_allItems.Count == 0)
        {
            EmptyHintText.Text = "暂无文件，可直接拖入此处";
            EmptyHintText.Visibility = Visibility.Visible;
        }
        else if (_items.Count == 0)
        {
            EmptyHintText.Text = "未找到匹配的文件";
            EmptyHintText.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyHintText.Visibility = Visibility.Collapsed;
        }
    }

    private void SyncItemsCollection(List<DesktopItem> target)
    {
        bool identical = _items.Count == target.Count;
        if (identical)
        {
            for (int i = 0; i < target.Count; i++)
            {
                if (!_items[i].Equals(target[i]))
                {
                    identical = false;
                    break;
                }
            }
        }

        if (identical) return;

        _items.Clear();
        foreach (var item in target)
            _items.Add(item);
    }

    private void ApplyCollapsedState(bool collapsed, bool save, bool animate = false)
    {
        int ver = ++_collapseAnimVersion;
        BeginAnimation(HeightProperty, null);

        _category.IsCollapsed = collapsed;
        if (save && !_isInitializing)
            _saveConfigCallback();
        UpdateHeaderActions(RootBorder.IsMouseOver);

        if (animate)
        {
            var arrowAnim = new DoubleAnimation(collapsed ? -90 : 0, TimeSpan.FromMilliseconds(150))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            CollapseArrowRotate.BeginAnimation(RotateTransform.AngleProperty, arrowAnim);
        }
        else
        {
            CollapseArrowRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            CollapseArrowRotate.Angle = collapsed ? -90 : 0;
        }

        if (!animate)
        {
            if (collapsed)
            {
                ContentGrid.Visibility = Visibility.Collapsed;
                Height = 34;
                HeaderBorder.CornerRadius = new CornerRadius(8);
                ResizeThumb.Visibility = Visibility.Collapsed;
                ReleaseItemsForHiddenState();
            }
            else
            {
                ContentGrid.Visibility = Visibility.Visible;
                Height = _expandedHeight;
                HeaderBorder.CornerRadius = new CornerRadius(8, 8, 0, 0);
                ResizeThumb.Visibility = Visibility.Visible;
                if (!_isInitializing && IsVisible)
                    RefreshItems();
            }
            return;
        }

        double fromHeight = ActualHeight > 0 ? ActualHeight : Height;
        if (collapsed)
        {
            var anim = new DoubleAnimation(fromHeight, 34.0, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            anim.Completed += (_, _) =>
            {
                if (ver != _collapseAnimVersion) return;
                BeginAnimation(HeightProperty, null);
                Height = 34;
                ContentGrid.Visibility = Visibility.Collapsed;
                HeaderBorder.CornerRadius = new CornerRadius(8);
                ResizeThumb.Visibility = Visibility.Collapsed;
                ReleaseItemsForHiddenState();
            };
            BeginAnimation(HeightProperty, anim);
        }
        else
        {
            HeaderBorder.CornerRadius = new CornerRadius(8, 8, 0, 0);
            ResizeThumb.Visibility = Visibility.Visible;
            ContentGrid.Visibility = Visibility.Visible;
            if (!_isInitializing && IsVisible)
                RefreshItems();

            var anim = new DoubleAnimation(fromHeight, _expandedHeight, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            anim.Completed += (_, _) =>
            {
                if (ver != _collapseAnimVersion) return;
                BeginAnimation(HeightProperty, null);
                Height = _expandedHeight;
            };
            BeginAnimation(HeightProperty, anim);
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ApplyCollapsedState(!_category.IsCollapsed, save: true, animate: true);
            return;
        }

        if (_isLayoutLocked())
            return;

        if (e.ButtonState == MouseButtonState.Pressed && sender is IInputElement el)
        {
            _isDraggingHeader = true;
            GlassEffectHelper.SetDragDegraded(this, true);
            _dragStartScreen = GetCursorDipPosition();
            _dragStartLeft = Left;
            _dragStartTop = Top;
            _snapSession = new SnapSession(this, _allBoxes);
            _activeGuideWorkArea = _snapSession.WorkArea;
            _guideOverlay ??= new GuideOverlayWindow();
            _guideOverlay.BeginSession(_activeGuideWorkArea);
            el.CaptureMouse();
        }
    }

    private void Header_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingHeader || _snapSession == null) return;

        var current = GetCursorDipPosition();
        double desiredLeft = _dragStartLeft + (current.X - _dragStartScreen.X);
        double desiredTop = _dragStartTop + (current.Y - _dragStartScreen.Y);

        var (snappedLeft, snappedTop, guideX, guideY, isOverlapping, targetWorkArea) = _snapSession.Snap(desiredLeft, desiredTop);
        if (_guideOverlay != null && targetWorkArea != _activeGuideWorkArea)
        {
            _activeGuideWorkArea = targetWorkArea;
            _guideOverlay.BeginSession(targetWorkArea);
        }
        _guideOverlay?.UpdateGuides(guideX, guideY);
        RootBorder.BorderBrush = isOverlapping ? OverlapWarningBrush : _normalBorderBrush;

        if (Math.Abs(snappedLeft - Left) < 0.5 && Math.Abs(snappedTop - Top) < 0.5)
            return;

        MoveWindowPosition(snappedLeft, snappedTop);
    }

    private void MoveWindowPosition(double left, double top)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null && _desktopLayer != null)
        {
            var devPt = source.CompositionTarget.TransformToDevice.Transform(new System.Windows.Point(left, top));
            if (_desktopLayer.MoveWindowBottom((int)Math.Round(devPt.X), (int)Math.Round(devPt.Y)))
                return;
        }

        Left = left;
        Top = top;
    }

    private void Header_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        EndHeaderDrag(sender as IInputElement);
    }

    private void Header_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        EndHeaderDrag(null);
    }

    private void EndHeaderDrag(IInputElement? el)
    {
        if (!_isDraggingHeader) return;
        _isDraggingHeader = false;
        var session = _snapSession;
        _snapSession = null;
        _guideOverlay?.Hide();
        RootBorder.BorderBrush = _normalBorderBrush;
        el?.ReleaseMouseCapture();

        if (session != null)
        {
            var (finalLeft, finalTop) = session.ResolveDropPosition(Left, Top, _dragStartLeft, _dragStartTop);
            if (Math.Abs(finalLeft - Left) >= 0.5 || Math.Abs(finalTop - Top) >= 0.5)
                MoveWindowPosition(finalLeft, finalTop);
        }

        _category.Left = Left;
        _category.Top = Top;
        _saveConfigCallback();
        if (!_isHibernated)
            GlassEffectHelper.SetDragDegraded(this, false, tintAlpha: 0x01, _currentTintRgb.R, _currentTintRgb.G, _currentTintRgb.B);
    }

    private System.Windows.Point GetCursorDipPosition() => SnapHelper.GetCursorDipPosition(this);

    private void Window_LocationChanged(object? sender, EventArgs e)
    {
        if (_isInitializing) return;
        _category.Left = Left;
        _category.Top = Top;
    }

    private void ItemsScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        ScrollEdgeLine.Visibility = e.VerticalOffset > 1.0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RootBorder_MouseEnter(object sender, MouseEventArgs e) => UpdateHeaderActions(true);

    private void RootBorder_MouseLeave(object sender, MouseEventArgs e) => UpdateHeaderActions(false);

    private void UpdateHeaderActions(bool hover)
    {
        if (_isClosed) return;
        int ver = ++_headerActionsAnimVersion;
        bool pinned = _category.IsCollapsed || SearchBar.Visibility == Visibility.Visible;
        double target = hover ? 1.0 : (pinned ? 0.55 : 0.0);
        HeaderActions.IsHitTestVisible = target > 0.0;
        var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        anim.Completed += (_, _) =>
        {
            if (ver != _headerActionsAnimVersion || _isClosed) return;
            HeaderActions.BeginAnimation(OpacityProperty, null);
            HeaderActions.Opacity = target;
        };
        HeaderActions.BeginAnimation(OpacityProperty, anim);
    }

    private void CollapseBtn_Click(object sender, RoutedEventArgs e)
    {
        ApplyCollapsedState(!_category.IsCollapsed, save: true, animate: true);
    }

    private void OpenFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = _organizer.GetCategoryFolder(_category);
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            LogService.Warn($"OpenFolderBtn_Click failed for category '{_category.Id}'", ex);
            System.Windows.MessageBox.Show($"无法打开文件夹：{ex.Message}", "DeskBox", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void EdgeThumb_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (_isLayoutLocked()) return;
        ++_collapseAnimVersion;
        BeginAnimation(HeightProperty, null);
        Height = _category.IsCollapsed ? 34.0 : _expandedHeight;

        GlassEffectHelper.SetDragDegraded(this, true);
        _resizeStartCursor = GetCursorDipPosition();
        _resizeStartLeft = Left;
        _resizeStartTop = Top;
        _resizeStartWidth = Width;
        _resizeStartHeight = Height;
    }

    private void EdgeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_isLayoutLocked()) return;
        if (sender is not Thumb thumb || thumb.Tag is not string dir) return;

        var current = GetCursorDipPosition();
        double dx = current.X - _resizeStartCursor.X;
        double dy = current.Y - _resizeStartCursor.Y;

        double currentH = _category.IsCollapsed ? 34.0 : Height;
        double curTop = Top;
        double curBottom = curTop + currentH;

        if (dir.Contains('L'))
        {
            double rightEdge = _resizeStartLeft + _resizeStartWidth;
            double desiredLeft = Math.Min(_resizeStartLeft + dx, rightEdge - 200);
            double snappedLeft = SnapHelper.SnapHorizontalEdge(this, _allBoxes, desiredLeft);
            double clampedLeft = SnapHelper.ClampResizeHorizontal(
                this, _allBoxes, isLeftEdge: true, rightEdge, snappedLeft, curTop, curBottom, 200);
            Left = clampedLeft;
            Width = rightEdge - clampedLeft;
        }
        else if (dir.Contains('R'))
        {
            double desiredRight = Math.Max(_resizeStartLeft + 200, _resizeStartLeft + _resizeStartWidth + dx);
            double snappedRight = SnapHelper.SnapHorizontalEdge(this, _allBoxes, desiredRight);
            double clampedRight = SnapHelper.ClampResizeHorizontal(
                this, _allBoxes, isLeftEdge: false, _resizeStartLeft, snappedRight, curTop, curBottom, 200);
            Width = clampedRight - _resizeStartLeft;
        }

        if (_category.IsCollapsed)
            return;

        double curLeft = Left;
        double curRight = curLeft + Width;

        if (dir.Contains('T'))
        {
            double bottomEdge = _resizeStartTop + _resizeStartHeight;
            double desiredTop = Math.Min(_resizeStartTop + dy, bottomEdge - 140);
            double snappedTop = SnapHelper.SnapVerticalEdge(this, _allBoxes, desiredTop);
            double clampedTop = SnapHelper.ClampResizeVertical(
                this, _allBoxes, isTopEdge: true, bottomEdge, snappedTop, curLeft, curRight, 140);
            Top = clampedTop;
            Height = bottomEdge - clampedTop;
            _expandedHeight = Height;
        }
        else if (dir.Contains('B'))
        {
            double desiredBottom = Math.Max(_resizeStartTop + 140, _resizeStartTop + _resizeStartHeight + dy);
            double snappedBottom = SnapHelper.SnapVerticalEdge(this, _allBoxes, desiredBottom);
            double clampedBottom = SnapHelper.ClampResizeVertical(
                this, _allBoxes, isTopEdge: false, _resizeStartTop, snappedBottom, curLeft, curRight, 140);
            Height = clampedBottom - _resizeStartTop;
            _expandedHeight = Height;
        }
    }

    private void EdgeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_isLayoutLocked()) return;
        _category.Left = Left;
        _category.Top = Top;
        _category.Width = Width;
        _category.Height = _expandedHeight;
        _saveConfigCallback();
        if (!_isHibernated)
            GlassEffectHelper.SetDragDegraded(this, false, tintAlpha: 0x01, _currentTintRgb.R, _currentTintRgb.G, _currentTintRgb.B);
    }

    private void Item_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && sender is FrameworkElement fe && fe.DataContext is DesktopItem item)
        {
            _itemDragStartPoint = null;
            _itemDragCandidate = null;
            OpenItem(item);
            return;
        }

        if (sender is FrameworkElement elem && elem.DataContext is DesktopItem candidate)
        {
            _itemDragStartPoint = e.GetPosition(this);
            _itemDragCandidate = candidate;
        }
    }

    private void Item_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _itemDragStartPoint == null || _itemDragCandidate == null)
            return;

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _itemDragStartPoint.Value.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(pos.Y - _itemDragStartPoint.Value.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            var item = _itemDragCandidate;
            _itemDragStartPoint = null;
            _itemDragCandidate = null;

            if (File.Exists(item.FullPath) || Directory.Exists(item.FullPath))
            {
                var data = new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, new[] { item.FullPath });
                DragDrop.DoDragDrop(this, data, System.Windows.DragDropEffects.Move | System.Windows.DragDropEffects.Copy);
            }
        }
    }

    private void Item_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _itemDragStartPoint = null;
        _itemDragCandidate = null;
    }

    private static void OpenItem(DesktopItem item)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = item.FullPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            LogService.Warn($"OpenItem failed for '{item.FullPath}'", ex);
            System.Windows.MessageBox.Show(
                $"无法打开 \"{item.Name}\"：{ex.Message}",
                "DeskBox",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private DesktopItem? GetItemFromMenuSender(object sender)
    {
        if (sender is MenuItem mi &&
            mi.Parent is ContextMenu cm &&
            cm.PlacementTarget is FrameworkElement fe &&
            fe.DataContext is DesktopItem item)
        {
            return item;
        }
        return null;
    }

    private void MenuOpen_Click(object sender, RoutedEventArgs e)
    {
        var item = GetItemFromMenuSender(sender);
        if (item != null) OpenItem(item);
    }

    private void MenuReveal_Click(object sender, RoutedEventArgs e)
    {
        var item = GetItemFromMenuSender(sender);
        if (item == null) return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{item.FullPath}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            LogService.Warn($"MenuReveal_Click failed for '{item.FullPath}'", ex);
        }
    }

    private void MenuRename_Click(object sender, RoutedEventArgs e)
    {
        var item = GetItemFromMenuSender(sender);
        if (item == null) return;

        var dialog = new RenameDialog(item) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        if (!_organizer.RenameItem(item, dialog.NewName, out var errorMessage))
        {
            System.Windows.MessageBox.Show(
                $"无法重命名 \"{item.Name}\"：{errorMessage}",
                "DeskBox",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            OpenSearchBar();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && (SearchBar.Visibility == Visibility.Visible || !string.IsNullOrEmpty(SearchBox.Text)))
        {
            CloseAndClearSearch();
            e.Handled = true;
        }
    }

    private void SearchBtn_Click(object sender, RoutedEventArgs e)
    {
        if (SearchBar.Visibility == Visibility.Visible)
        {
            if (string.IsNullOrEmpty(SearchBox.Text))
                CloseAndClearSearch();
            else
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            }
        }
        else
        {
            OpenSearchBar();
        }
    }

    private void OpenSearchBar()
    {
        if (_category.IsCollapsed)
            ApplyCollapsedState(false, save: true, animate: true);

        SearchBar.Visibility = Visibility.Visible;
        UpdateHeaderActions(RootBorder.IsMouseOver);
        SearchBar.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        _desktopLayer?.BeginTextInputActivation();
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void CloseAndClearSearch()
    {
        if (!string.IsNullOrEmpty(SearchBox.Text))
            SearchBox.Text = string.Empty;
        SearchBar.Visibility = Visibility.Collapsed;
        UpdateHeaderActions(RootBorder.IsMouseOver);
        ApplySearchFilter();
        _desktopLayer?.EndTextInputActivation();
    }

    private void SearchBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _desktopLayer?.EndTextInputActivation();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        ApplySearchFilter();
    }

    private void ClearSearchBtn_Click(object sender, RoutedEventArgs e)
    {
        CloseAndClearSearch();
    }

    private void BoxContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || menu.Items.Count == 0)
            return;

        if (menu.Items[0] is MenuItem sortRoot)
        {
            string currentSort = string.IsNullOrEmpty(_category.SortMode) ? "name_asc" : _category.SortMode;
            foreach (var obj in sortRoot.Items)
            {
                if (obj is MenuItem sub && sub.Tag is string mode)
                    sub.IsChecked = string.Equals(mode, currentSort, StringComparison.Ordinal);
            }
        }
    }

    private void SortMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem sub && sub.Tag is string mode)
        {
            _category.SortMode = mode;
            _saveConfigCallback();
            RefreshItems();
        }
    }

    private void MenuOpenSettings_Click(object sender, RoutedEventArgs e)
    {
        _openSettingsCallback?.Invoke();
    }

    private void MenuRenameBox_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new RenameDialog(
            "重命名此板块",
            "请输入新的收纳框显示名称（不改变磁盘目录名）",
            _category.Name)
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true)
            return;

        string trimmed = dialog.NewName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            System.Windows.MessageBox.Show("板块名称不能为空。", "DeskBox", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _category.Name = trimmed;
        TitleText.Text = trimmed;
        _saveConfigCallback();
    }

    private void MenuRefreshIcons_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _allItems)
            IconHelper.Invalidate(item.FullPath);
        RefreshItems();
    }

    private void MenuCopyPath_Click(object sender, RoutedEventArgs e)
    {
        var item = GetItemFromMenuSender(sender);
        if (item != null)
        {
            try { System.Windows.Clipboard.SetText(item.FullPath); }
            catch (Exception ex) { LogService.Warn($"Clipboard.SetText failed for '{item.FullPath}'", ex); }
        }
    }

    private void MenuReturnToDesktop_Click(object sender, RoutedEventArgs e)
    {
        var item = GetItemFromMenuSender(sender);
        if (item != null)
            _organizer.ReturnItemToDesktop(item);
    }

    private void MenuDelete_Click(object sender, RoutedEventArgs e)
    {
        var item = GetItemFromMenuSender(sender);
        if (item != null)
            _organizer.DeleteToRecycleBin(item);
    }

    private void Window_DragEnter(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Move;
            RootBorder.BorderBrush = DropHighlightBrush;
            RootBorder.BorderThickness = new Thickness(1.5);
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, System.Windows.DragEventArgs e)
    {
        RootBorder.BorderBrush = _normalBorderBrush;
        RootBorder.BorderThickness = new Thickness(1);
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        RootBorder.BorderBrush = _normalBorderBrush;
        RootBorder.BorderThickness = new Thickness(1);

        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            _organizer.MovePathsToCategory(files, _category);
        }
    }
}
