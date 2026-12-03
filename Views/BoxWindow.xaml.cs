using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DeskBox.Models;
using DeskBox.Services;

namespace DeskBox.Views;

public partial class BoxWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private static readonly IntPtr HWND_BOTTOM = new(1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    private static readonly SolidColorBrush NormalBorderBrush = CreateFrozenBrush(0x24, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush DropHighlightBrush = CreateFrozenBrush(0xFF, 96, 165, 250);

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

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private readonly CategoryConfig _category;
    private readonly OrganizerService _organizer;
    private readonly Action _saveConfigCallback;
    private readonly Action? _openSettingsCallback;
    private readonly Func<(string BgColor, double Opacity)>? _getGlobalAppearance;
    private readonly IReadOnlyList<BoxWindow> _allBoxes;
    private readonly Func<bool> _isLayoutLocked;
    private SolidColorBrush _normalBorderBrush = NormalBorderBrush;
    private List<DesktopItem> _allItems = new();
    private readonly ObservableCollection<DesktopItem> _items = new();
    private bool _isInitializing = true;
    private double _expandedHeight;
    private int _refreshVersion;

    private bool _isDraggingHeader;
    private System.Windows.Point _dragStartScreen;
    private double _dragStartLeft;
    private double _dragStartTop;
    private SnapSession? _snapSession;
    private GuideOverlayWindow? _guideOverlay;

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

        ApplyCollapsedState(_category.IsCollapsed, save: false);
        RefreshItems();
        _isInitializing = false;
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private void ApplyAccentColor()
    {
        try
        {
            if (System.Windows.Media.ColorConverter.ConvertFromString(_category.AccentColor) is System.Windows.Media.Color accent)
                AccentDot.Fill = new SolidColorBrush(accent);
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
            RootBorder.Background = CreateFrozenBrush(alpha, rgb.R, rgb.G, rgb.B);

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

                HeaderBorder.Background = CreateFrozenBrush(0x12, 0x00, 0x00, 0x00);
                HeaderBorder.BorderBrush = CreateFrozenBrush(0x1C, 0x00, 0x00, 0x00);
                CountBadgeBorder.Background = CreateFrozenBrush(0x16, 0x00, 0x00, 0x00);
                SearchBar.Background = CreateFrozenBrush(0x14, 0x00, 0x00, 0x00);
                SearchBar.BorderBrush = CreateFrozenBrush(0x28, 0x00, 0x00, 0x00);
                _normalBorderBrush = CreateFrozenBrush(0x2A, 0x00, 0x00, 0x00);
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

                HeaderBorder.Background = CreateFrozenBrush(0x0B, 0xFF, 0xFF, 0xFF);
                HeaderBorder.BorderBrush = CreateFrozenBrush(0x12, 0xFF, 0xFF, 0xFF);
                CountBadgeBorder.Background = CreateFrozenBrush(0x18, 0xFF, 0xFF, 0xFF);
                SearchBar.Background = CreateFrozenBrush(0x18, 0xFF, 0xFF, 0xFF);
                SearchBar.BorderBrush = CreateFrozenBrush(0x24, 0xFF, 0xFF, 0xFF);
                _normalBorderBrush = NormalBorderBrush;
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
        _guideOverlay?.Close();
        _guideOverlay = null;
        base.OnClosed(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & SWP_NOZORDER) == 0 && pos.hwndInsertAfter != HWND_BOTTOM)
            {
                pos.hwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        return IntPtr.Zero;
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
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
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
    }

    public async void RefreshItems()
    {
        int version = ++_refreshVersion;
        var newItems = await Task.Run(() => _organizer.GetItemsForCategory(_category));
        if (version != _refreshVersion)
            return;

        _allItems = newItems;
        ApplySearchFilter();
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

    private void ApplyCollapsedState(bool collapsed, bool save)
    {
        _category.IsCollapsed = collapsed;
        if (collapsed)
        {
            ContentGrid.Visibility = Visibility.Collapsed;
            Height = 40;
            CollapseIcon.Text = "▸";
        }
        else
        {
            ContentGrid.Visibility = Visibility.Visible;
            Height = _expandedHeight;
            CollapseIcon.Text = "▾";
        }

        if (save && !_isInitializing)
            _saveConfigCallback();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ApplyCollapsedState(!_category.IsCollapsed, save: true);
            return;
        }

        if (_isLayoutLocked())
            return;

        if (e.ButtonState == MouseButtonState.Pressed && sender is IInputElement el)
        {
            _isDraggingHeader = true;
            _dragStartScreen = GetCursorDipPosition();
            _dragStartLeft = Left;
            _dragStartTop = Top;
            _snapSession = new SnapSession(this, _allBoxes);
            _guideOverlay ??= new GuideOverlayWindow();
            _guideOverlay.BeginSession(_snapSession.WorkArea);
            el.CaptureMouse();
        }
    }

    private void Header_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingHeader || _snapSession == null) return;

        var current = GetCursorDipPosition();
        double desiredLeft = _dragStartLeft + (current.X - _dragStartScreen.X);
        double desiredTop = _dragStartTop + (current.Y - _dragStartScreen.Y);

        var (snappedLeft, snappedTop, guideX, guideY) = _snapSession.Snap(desiredLeft, desiredTop, Left, Top);
        _guideOverlay?.UpdateGuides(guideX, guideY);

        if (Math.Abs(snappedLeft - Left) < 0.5 && Math.Abs(snappedTop - Top) < 0.5)
            return;

        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            var devPt = source.CompositionTarget.TransformToDevice.Transform(new System.Windows.Point(snappedLeft, snappedTop));
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(devPt.X), (int)Math.Round(devPt.Y), 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOZORDER);
                return;
            }
        }

        Left = snappedLeft;
        Top = snappedTop;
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
        _snapSession = null;
        _guideOverlay?.Hide();
        el?.ReleaseMouseCapture();

        _category.Left = Left;
        _category.Top = Top;
        _saveConfigCallback();
    }

    private System.Windows.Point GetCursorDipPosition() => SnapHelper.GetCursorDipPosition(this);

    private void Window_LocationChanged(object? sender, EventArgs e)
    {
        if (_isInitializing) return;
        _category.Left = Left;
        _category.Top = Top;
    }

    private void CollapseBtn_Click(object sender, RoutedEventArgs e)
    {
        ApplyCollapsedState(!_category.IsCollapsed, save: true);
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

        double currentH = _category.IsCollapsed ? 40.0 : Height;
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
            ApplyCollapsedState(false, save: true);

        SearchBar.Visibility = Visibility.Visible;
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void CloseAndClearSearch()
    {
        if (!string.IsNullOrEmpty(SearchBox.Text))
            SearchBox.Text = string.Empty;
        SearchBar.Visibility = Visibility.Collapsed;
        ApplySearchFilter();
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
