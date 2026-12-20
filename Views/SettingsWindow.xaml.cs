using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DeskBox.Models;
using DeskBox.Services;

namespace DeskBox.Views;

public sealed class CategoryEditItem : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private string _accentColor = "#60A5FA";
    private bool _isNew;
    private string _folderName = string.Empty;

    public string Id { get; init; } = string.Empty;
    public bool IsFallback { get; init; }
    public bool IsFolderCategory { get; init; }
    public List<string> Extensions { get; set; } = new();
    public List<string> Keywords { get; set; } = new();
    public string? BackgroundColor { get; set; }
    public double? BackgroundOpacity { get; set; }

    public bool IsNew
    {
        get => _isNew;
        set
        {
            if (_isNew != value)
            {
                _isNew = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNew)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RoleBadge)));
            }
        }
    }

    public string FolderName
    {
        get => _folderName;
        set
        {
            if (_folderName != value)
            {
                _folderName = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FolderName)));
            }
        }
    }

    public string Name
    {
        get => _name;
        set
        {
            if (_name != value)
            {
                _name = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            }
        }
    }

    public string AccentColor
    {
        get => _accentColor;
        set
        {
            if (_accentColor != value)
            {
                _accentColor = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AccentColor)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AccentBrush)));
            }
        }
    }

    public Brush AccentBrush => SettingsWindow.ParseBrushOrDefault(AccentColor);

    public string RoleBadge => IsFolderCategory ? "文件夹" : (IsFallback ? "兜底" : (IsNew ? "新建" : string.Empty));

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class SettingsSavePayload
{
    public bool AutoWatch { get; init; }
    public bool MoveFolders { get; init; }
    public bool LockLayout { get; init; }
    public bool StartupEnabled { get; init; }
    public string BoxBackgroundColor { get; init; } = "#14151A";
    public double BoxOpacity { get; init; } = 0.78;
    public bool EnableHotkey { get; init; } = true;
    public uint HotkeyModifiers { get; init; } = HotkeyHelper.DefaultModifiers;
    public uint HotkeyKey { get; init; } = HotkeyHelper.DefaultKey;
    public bool OrganizeAfterSave { get; init; }
    public bool RelayoutPreviewed { get; init; }
    public List<string> IgnoredNames { get; init; } = new();
    public List<CategoryEditItem> Categories { get; init; } = new();
}

public sealed class SettingsApplyResult
{
    public bool HotkeyReverted { get; init; }
    public bool EffectiveEnableHotkey { get; init; }
    public uint EffectiveModifiers { get; init; }
    public uint EffectiveKey { get; init; }
    public Dictionary<string, string> CategoryFolders { get; init; } = new(StringComparer.Ordinal);
}

public sealed class ColorSwatchItem
{
    public string Hex { get; init; } = string.Empty;
    public Brush Brush { get; init; } = Brushes.Gray;
    public Brush RingBrush { get; init; } = Brushes.Transparent;
}

public partial class SettingsWindow : Window
{
    private static readonly string[] SwatchColors =
    {
        "#60A5FA", "#FB7185", "#34D399", "#FBBF24", "#A78BFA",
        "#F472B6", "#38BDF8", "#FB923C", "#4ADE80", "#94A3B8"
    };

    private static readonly string[] BgSwatchColors =
    {
        "#14151A", "#0F172A", "#1E1E24", "#18221D", "#231B18",
        "#2A2438", "#F4F4F5", "#F5F0E6"
    };

    private static readonly Brush TemplateActiveBgBrush = CreateFrozenBrush(0x1C, 0x4C, 0xC2, 0xFF);
    private static readonly Brush TemplateActiveBorderBrush = CreateFrozenBrush(0x88, 0x4C, 0xC2, 0xFF);

    private readonly ObservableCollection<string> _ignoredNames = new();
    private readonly ObservableCollection<CategoryEditItem> _categories = new();
    private readonly Func<SettingsSavePayload, SettingsApplyResult> _onApply;
    private readonly Action<string, double, Dictionary<string, (string? BgColor, double? Opacity)>> _onPreviewAppearance;
    private readonly Action _onPreviewRelayout;
    private readonly Action<string> _onPreviewLayoutTemplate;
    private readonly Action _onRevertPreview;
    private readonly Action<bool> _onHotkeyCaptureStateChanged;
    private readonly Action _onOpenRoot;
    private readonly Action _onOpenConfig;
    private readonly Action _onRestoreAll;
    private readonly Action _onRefreshIcons;

    private string _globalBgColor;
    private double _globalOpacity;
    private uint _hotkeyModifiers;
    private uint _hotkeyKey;
    private bool _relayoutPreviewed;
    private bool _isUpdatingEditor;
    private bool _hasPendingPreview;
    private bool _closingConfirmed;

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    public SettingsWindow(
        AppConfig snapshotConfig,
        bool startupEnabled,
        Func<SettingsSavePayload, SettingsApplyResult> onApply,
        Action<string, double, Dictionary<string, (string? BgColor, double? Opacity)>> onPreviewAppearance,
        Action onPreviewRelayout,
        Action<string> onPreviewLayoutTemplate,
        Action onRevertPreview,
        Action<bool> onHotkeyCaptureStateChanged,
        Action onOpenRoot,
        Action onOpenConfig,
        Action onRestoreAll,
        Action onRefreshIcons)
    {
        InitializeComponent();
        _onApply = onApply;
        _onPreviewAppearance = onPreviewAppearance;
        _onPreviewRelayout = onPreviewRelayout;
        _onPreviewLayoutTemplate = onPreviewLayoutTemplate;
        _onRevertPreview = onRevertPreview;
        _onHotkeyCaptureStateChanged = onHotkeyCaptureStateChanged;
        _onOpenRoot = onOpenRoot;
        _onOpenConfig = onOpenConfig;
        _onRestoreAll = onRestoreAll;
        _onRefreshIcons = onRefreshIcons;

        RootFolderBox.Text = snapshotConfig.RootFolder;
        AutoWatchCheck.IsChecked = snapshotConfig.AutoWatch;
        MoveFoldersCheck.IsChecked = snapshotConfig.MoveFolders;
        LockLayoutCheck.IsChecked = snapshotConfig.LockLayout;
        StartupCheck.IsChecked = startupEnabled;

        _globalBgColor = ConfigService.NormalizeHexColor(snapshotConfig.BoxBackgroundColor, "#14151A") ?? "#14151A";
        _globalOpacity = ConfigService.ClampBoxOpacity(snapshotConfig.BoxOpacity);
        _hotkeyModifiers = snapshotConfig.HotkeyModifiers != 0 ? snapshotConfig.HotkeyModifiers : HotkeyHelper.DefaultModifiers;
        _hotkeyKey = snapshotConfig.HotkeyKey != 0 ? snapshotConfig.HotkeyKey : HotkeyHelper.DefaultKey;

        _isUpdatingEditor = true;
        GlobalBgHexBox.Text = _globalBgColor;
        GlobalOpacitySlider.Value = _globalOpacity;
        GlobalOpacityText.Text = $"{Math.Round(_globalOpacity * 100)}%";
        RefreshSwatchList(GlobalBgSwatchesControl, BgSwatchColors, _globalBgColor);

        EnableHotkeyCheck.IsChecked = snapshotConfig.EnableHotkey;
        UpdateHotkeyUiState();
        _isUpdatingEditor = false;

        foreach (var name in snapshotConfig.IgnoredNames)
            _ignoredNames.Add(name);
        IgnoredListBox.ItemsSource = _ignoredNames;

        foreach (var cat in snapshotConfig.Categories)
        {
            _categories.Add(new CategoryEditItem
            {
                Id = cat.Id,
                IsNew = false,
                Name = cat.Name,
                FolderName = cat.FolderName,
                IsFallback = cat.IsFallback,
                IsFolderCategory = cat.IsFolderCategory,
                AccentColor = string.IsNullOrWhiteSpace(cat.AccentColor) ? "#60A5FA" : cat.AccentColor,
                Extensions = new List<string>(cat.Extensions),
                Keywords = new List<string>(cat.Keywords),
                BackgroundColor = cat.BackgroundColor,
                BackgroundOpacity = cat.BackgroundOpacity
            });
        }

        CategoryListBox.ItemsSource = _categories;
        AppearanceCategoryCombo.ItemsSource = _categories;
        if (_categories.Count > 0)
        {
            CategoryListBox.SelectedIndex = 0;
            AppearanceCategoryCombo.SelectedIndex = 0;
        }

        GlassEffectHelper.AttachGlass(this);
        Loaded += (_, _) => GlassEffectHelper.PlayPopupEnterAnimation(RootBorder);
    }

    private void SidebarNav_Checked(object sender, RoutedEventArgs e)
    {
        if (Page0 == null || sender is not RadioButton rb || rb.Tag is not string tagStr)
            return;
        if (int.TryParse(tagStr, out int index))
            SwitchPage(index);
    }

    private void SwitchPage(int index)
    {
        Page0.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        Page1.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        Page2.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        Page3.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;

        PageHeaderTitle.Text = index switch
        {
            0 => "常规与忽略",
            1 => "分类与规则",
            2 => "外观与排版",
            3 => "快捷键",
            _ => "设置"
        };

        var nav = index switch
        {
            0 => NavGeneral,
            1 => NavCategories,
            2 => NavAppearance,
            3 => NavHotkey,
            _ => NavGeneral
        };
        if (nav.IsChecked != true)
            nav.IsChecked = true;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(160);
        PagesHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1.0, duration) { EasingFunction = ease });
        PageSlideTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(12, 0, duration) { EasingFunction = ease });
    }

    public static Brush ParseBrushOrDefault(string? hex)
    {
        try
        {
            var normalized = ConfigService.NormalizeHexColor(hex, null);
            if (!string.IsNullOrWhiteSpace(normalized) &&
                ColorConverter.ConvertFromString(normalized) is Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
        catch
        {
            // Ignore invalid color string
        }
        return Brushes.CornflowerBlue;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (HotkeyRecorderBox.IsFocused)
            return;

        if (e.Key == Key.Escape)
        {
            CancelAndClose();
            e.Handled = true;
        }
    }

    private void OpenRootBtn_Click(object sender, RoutedEventArgs e) => _onOpenRoot();

    private void OpenConfigBtn_Click(object sender, RoutedEventArgs e) => _onOpenConfig();

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void RestoreAllBtn_Click(object sender, RoutedEventArgs e) => _onRestoreAll();

    private void RefreshIconsBtn_Click(object sender, RoutedEventArgs e) => _onRefreshIcons();

    private void GlobalPresetBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag)
            return;
        var parts = tag.Split('|');
        if (parts.Length != 2 || !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double presetOpacity))
            return;

        string presetHex = parts[0];
        double clampedOpacity = ConfigService.ClampBoxOpacity(presetOpacity);

        _globalBgColor = presetHex;
        _globalOpacity = clampedOpacity;

        _isUpdatingEditor = true;
        GlobalBgHexBox.Text = presetHex;
        GlobalOpacitySlider.Value = clampedOpacity;
        GlobalOpacityText.Text = $"{Math.Round(clampedOpacity * 100)}%";
        RefreshSwatchList(GlobalBgSwatchesControl, BgSwatchColors, presetHex);
        _isUpdatingEditor = false;

        TriggerLiveAppearancePreview();
    }

    private void TriggerLiveAppearancePreview()
    {
        _hasPendingPreview = true;
        var overrides = _categories.ToDictionary(
            c => c.Id,
            c => (c.BackgroundColor, c.BackgroundOpacity),
            StringComparer.Ordinal);
        _onPreviewAppearance(_globalBgColor, _globalOpacity, overrides);
    }

    private void GlobalBgSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            _globalBgColor = hex;
            _isUpdatingEditor = true;
            GlobalBgHexBox.Text = hex;
            RefreshSwatchList(GlobalBgSwatchesControl, BgSwatchColors, hex);
            _isUpdatingEditor = false;
            TriggerLiveAppearancePreview();
        }
    }

    private void GlobalBgHexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingEditor) return;
        var normalized = ConfigService.NormalizeHexColor(GlobalBgHexBox.Text, null);
        if (normalized != null)
        {
            _globalBgColor = normalized;
            RefreshSwatchList(GlobalBgSwatchesControl, BgSwatchColors, normalized);
            TriggerLiveAppearancePreview();
        }
    }

    private void GlobalOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingEditor || GlobalOpacityText == null) return;
        _globalOpacity = ConfigService.ClampBoxOpacity(e.NewValue);
        GlobalOpacityText.Text = $"{Math.Round(_globalOpacity * 100)}%";
        TriggerLiveAppearancePreview();
    }

    private void PreviewRelayoutBtn_Click(object sender, RoutedEventArgs e)
    {
        _hasPendingPreview = true;
        _relayoutPreviewed = true;
        UpdateActiveTemplateButton(null);
        _onPreviewRelayout();
    }

    private void LayoutTemplateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string templateId)
            return;

        _hasPendingPreview = true;
        _relayoutPreviewed = true;
        UpdateActiveTemplateButton(templateId);
        _onPreviewLayoutTemplate(templateId);
    }

    private void UpdateActiveTemplateButton(string? activeTemplateId)
    {
        Button[] buttons = { TplDualSplitBtn, TplFrameCenterBtn, TplLeftWingBtn, TplDualPanoramaBtn };
        foreach (var btn in buttons)
        {
            if (btn == null) continue;
            bool isActive = activeTemplateId != null &&
                            string.Equals(btn.Tag as string, activeTemplateId, StringComparison.OrdinalIgnoreCase);
            if (isActive)
            {
                btn.Background = TemplateActiveBgBrush;
                btn.BorderBrush = TemplateActiveBorderBrush;
            }
            else
            {
                btn.ClearValue(BackgroundProperty);
                btn.ClearValue(BorderBrushProperty);
            }
        }
    }

    private void AppearanceCategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        LoadSelectedCategoryAppearance();
    }

    private void LoadSelectedCategoryAppearance()
    {
        var selected = AppearanceCategoryCombo.SelectedItem as CategoryEditItem;
        _isUpdatingEditor = true;
        try
        {
            if (selected == null)
            {
                CatFollowGlobalCheck.IsEnabled = false;
                CatAppearancePanel.IsEnabled = false;
                CatAppearanceNewHint.Visibility = Visibility.Collapsed;
                return;
            }

            CatAppearanceNewHint.Visibility = selected.IsNew ? Visibility.Visible : Visibility.Collapsed;
            CatFollowGlobalCheck.IsEnabled = true;
            bool followGlobal = string.IsNullOrWhiteSpace(selected.BackgroundColor) && !selected.BackgroundOpacity.HasValue;
            CatFollowGlobalCheck.IsChecked = followGlobal;
            CatAppearancePanel.IsEnabled = !followGlobal;

            string catBg = ConfigService.NormalizeHexColor(selected.BackgroundColor, null) ?? _globalBgColor;
            double catOpacity = ConfigService.ClampBoxOpacity(selected.BackgroundOpacity ?? _globalOpacity);
            CatBgHexBox.Text = catBg;
            CatOpacitySlider.Value = catOpacity;
            CatOpacityText.Text = $"{Math.Round(catOpacity * 100)}%";
            RefreshSwatchList(CatBgSwatchesControl, BgSwatchColors, catBg);
        }
        finally
        {
            _isUpdatingEditor = false;
        }
    }

    private void CatFollowGlobalCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingEditor) return;
        if (AppearanceCategoryCombo.SelectedItem is not CategoryEditItem selected)
            return;

        bool followGlobal = CatFollowGlobalCheck.IsChecked == true;
        CatAppearancePanel.IsEnabled = !followGlobal;

        if (followGlobal)
        {
            selected.BackgroundColor = null;
            selected.BackgroundOpacity = null;
        }
        else
        {
            selected.BackgroundColor = ConfigService.NormalizeHexColor(CatBgHexBox.Text, _globalBgColor) ?? _globalBgColor;
            selected.BackgroundOpacity = ConfigService.ClampBoxOpacity(CatOpacitySlider.Value);
        }

        TriggerLiveAppearancePreview();
    }

    private void CatBgSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (AppearanceCategoryCombo.SelectedItem is not CategoryEditItem selected || CatFollowGlobalCheck.IsChecked == true)
            return;
        if (sender is Button btn && btn.Tag is string hex)
        {
            selected.BackgroundColor = hex;
            if (!selected.BackgroundOpacity.HasValue)
                selected.BackgroundOpacity = ConfigService.ClampBoxOpacity(CatOpacitySlider.Value);

            _isUpdatingEditor = true;
            CatBgHexBox.Text = hex;
            RefreshSwatchList(CatBgSwatchesControl, BgSwatchColors, hex);
            _isUpdatingEditor = false;
            TriggerLiveAppearancePreview();
        }
    }

    private void CatBgHexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingEditor) return;
        if (AppearanceCategoryCombo.SelectedItem is not CategoryEditItem selected || CatFollowGlobalCheck.IsChecked == true)
            return;

        var normalized = ConfigService.NormalizeHexColor(CatBgHexBox.Text, null);
        if (normalized != null)
        {
            selected.BackgroundColor = normalized;
            RefreshSwatchList(CatBgSwatchesControl, BgSwatchColors, normalized);
            TriggerLiveAppearancePreview();
        }
    }

    private void CatOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingEditor || CatOpacityText == null) return;
        double clamped = ConfigService.ClampBoxOpacity(e.NewValue);
        CatOpacityText.Text = $"{Math.Round(clamped * 100)}%";

        if (AppearanceCategoryCombo.SelectedItem is CategoryEditItem selected && CatFollowGlobalCheck.IsChecked != true)
        {
            selected.BackgroundOpacity = clamped;
            if (string.IsNullOrWhiteSpace(selected.BackgroundColor))
                selected.BackgroundColor = ConfigService.NormalizeHexColor(CatBgHexBox.Text, _globalBgColor) ?? _globalBgColor;
            TriggerLiveAppearancePreview();
        }
    }

    private void EnableHotkeyCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingEditor) return;
        UpdateHotkeyUiState();
    }

    private void UpdateHotkeyUiState()
    {
        bool enabled = EnableHotkeyCheck.IsChecked == true;
        HotkeyRecorderBox.IsEnabled = enabled;
        ResetHotkeyBtn.IsEnabled = enabled;
        HotkeyRecorderBox.Text = HotkeyHelper.FormatHotkey(_hotkeyModifiers, _hotkeyKey);
    }

    private void HotkeyRecorderBox_GotFocus(object sender, RoutedEventArgs e)
    {
        _onHotkeyCaptureStateChanged(true);
        HotkeyRecorderBox.Text = "请按下组合键...";
        HotkeyHintText.Foreground = Brushes.LightSkyBlue;
        HotkeyHintText.Text = "等待按键输入：需包含 Ctrl / Alt / Shift / Win 至少一个修饰键 + 主键。";
    }

    private void HotkeyRecorderBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _onHotkeyCaptureStateChanged(false);
        HotkeyRecorderBox.Text = HotkeyHelper.FormatHotkey(_hotkeyModifiers, _hotkeyKey);
    }

    private void HotkeyRecorderBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        e.Handled = true;
        if (HotkeyHelper.TryCaptureHotkey(e.Key, e.SystemKey, Keyboard.Modifiers, out uint mods, out uint vk, out string? error))
        {
            _hotkeyModifiers = mods;
            _hotkeyKey = vk;
            HotkeyRecorderBox.Text = HotkeyHelper.FormatHotkey(mods, vk);
            HotkeyHintText.Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
            HotkeyHintText.Text = $"已录制：{HotkeyRecorderBox.Text}（点击「应用」或「确定」后生效）。";
        }
        else if (!string.IsNullOrEmpty(error))
        {
            HotkeyHintText.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0x71, 0x85));
            HotkeyHintText.Text = error;
        }
    }

    private void ResetHotkeyBtn_Click(object sender, RoutedEventArgs e)
    {
        _hotkeyModifiers = HotkeyHelper.DefaultModifiers;
        _hotkeyKey = HotkeyHelper.DefaultKey;
        HotkeyRecorderBox.Text = HotkeyHelper.FormatHotkey(_hotkeyModifiers, _hotkeyKey);
        HotkeyHintText.Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA));
        HotkeyHintText.Text = "已恢复为默认 Alt + Space（点击「应用」或「确定」后生效）。";
    }

    private void AddIgnoredBtn_Click(object sender, RoutedEventArgs e)
    {
        var parsed = ConfigService.ParseIgnoredNames(NewIgnoredBox.Text);
        if (parsed.Count == 0)
            return;

        foreach (var item in parsed)
        {
            if (!_ignoredNames.Any(x => string.Equals(x, item, StringComparison.OrdinalIgnoreCase)))
                _ignoredNames.Add(item);
        }
        NewIgnoredBox.Text = string.Empty;
    }

    private void RemoveIgnoredBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IgnoredListBox.SelectedItem is string selected)
            _ignoredNames.Remove(selected);
    }

    private void ResetIgnoredBtn_Click(object sender, RoutedEventArgs e)
    {
        _ignoredNames.Clear();
        foreach (var item in ConfigService.GetDefaultIgnoredNames())
            _ignoredNames.Add(item);
    }

    private void CategoryListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        LoadSelectedCategoryIntoEditor();
    }

    private void LoadSelectedCategoryIntoEditor()
    {
        var selected = CategoryListBox.SelectedItem as CategoryEditItem;
        _isUpdatingEditor = true;
        try
        {
            if (selected == null)
            {
                CategoryEditorPanel.IsEnabled = false;
                DeleteCategoryBtn.IsEnabled = false;
                CatNameBox.Text = string.Empty;
                CatFolderBox.Text = string.Empty;
                CatAccentHexBox.Text = string.Empty;
                CatExtensionsBox.Text = string.Empty;
                CatKeywordsBox.Text = string.Empty;
                SpecialCategoryHint.Text = string.Empty;
                ColorSwatchesControl.ItemsSource = null;
                return;
            }

            CategoryEditorPanel.IsEnabled = true;
            DeleteCategoryBtn.IsEnabled = !selected.IsFallback && !selected.IsFolderCategory;

            CatNameBox.Text = selected.Name;
            CatFolderBox.Text = selected.IsNew ? "（保存时自动生成）" : selected.FolderName;
            CatAccentHexBox.Text = selected.AccentColor;
            CatExtensionsBox.Text = string.Join(", ", selected.Extensions);
            CatKeywordsBox.Text = string.Join(", ", selected.Keywords);

            bool isRuleEditable = !selected.IsFallback && !selected.IsFolderCategory;
            CatExtensionsBox.IsReadOnly = !isRuleEditable;
            CatKeywordsBox.IsReadOnly = !isRuleEditable;

            SpecialCategoryHint.Text = selected.IsFolderCategory
                ? "此分类专门用于收纳桌面文件夹（受「自动整理桌面文件夹」开关控制），不可删除。"
                : selected.IsFallback
                    ? "此分类为兜底分类，自动接收未匹配到其他规则的桌面文件，不可删除。"
                    : "提示：优先级越靠上的分类越先匹配；修改分类名称不会更改磁盘已有目录名。";

            RefreshSwatchList(ColorSwatchesControl, SwatchColors, selected.AccentColor);
        }
        finally
        {
            _isUpdatingEditor = false;
        }
    }

    private static void RefreshSwatchList(ItemsControl control, string[] palette, string activeHex)
    {
        var ringSelected = Brushes.White;
        var ringNormal = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        ringNormal.Freeze();

        control.ItemsSource = palette.Select(hex => new ColorSwatchItem
        {
            Hex = hex,
            Brush = ParseBrushOrDefault(hex),
            RingBrush = string.Equals(hex, activeHex, StringComparison.OrdinalIgnoreCase) ? ringSelected : ringNormal
        }).ToList();
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (CategoryListBox.SelectedItem is not CategoryEditItem selected)
            return;
        if (sender is Button btn && btn.Tag is string hex)
        {
            selected.AccentColor = hex;
            _isUpdatingEditor = true;
            CatAccentHexBox.Text = hex;
            RefreshSwatchList(ColorSwatchesControl, SwatchColors, hex);
            _isUpdatingEditor = false;
        }
    }

    private void CatAccentHexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingEditor) return;
        if (CategoryListBox.SelectedItem is not CategoryEditItem selected)
            return;
        var normalized = ConfigService.NormalizeHexColor(CatAccentHexBox.Text, null);
        if (normalized != null)
        {
            selected.AccentColor = normalized;
            RefreshSwatchList(ColorSwatchesControl, SwatchColors, normalized);
        }
    }

    private void CatNameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingEditor) return;
        if (CategoryListBox.SelectedItem is CategoryEditItem selected)
            selected.Name = CatNameBox.Text;
    }

    private void CatExtensionsBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingEditor) return;
        if (CategoryListBox.SelectedItem is CategoryEditItem selected && !selected.IsFallback && !selected.IsFolderCategory)
        {
            selected.Extensions = ConfigService.ParseExtensions(CatExtensionsBox.Text);
            _isUpdatingEditor = true;
            CatExtensionsBox.Text = string.Join(", ", selected.Extensions);
            _isUpdatingEditor = false;
        }
    }

    private void CatKeywordsBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingEditor) return;
        if (CategoryListBox.SelectedItem is CategoryEditItem selected && !selected.IsFallback && !selected.IsFolderCategory)
        {
            selected.Keywords = ConfigService.ParseKeywords(CatKeywordsBox.Text);
            _isUpdatingEditor = true;
            CatKeywordsBox.Text = string.Join(", ", selected.Keywords);
            _isUpdatingEditor = false;
        }
    }

    private void AddCategoryBtn_Click(object sender, RoutedEventArgs e)
    {
        var item = new CategoryEditItem
        {
            Id = $"custom_{Guid.NewGuid():N}",
            IsNew = true,
            Name = "新分类",
            AccentColor = "#38BDF8"
        };

        int insertIndex = _categories.Count;
        for (int i = 0; i < _categories.Count; i++)
        {
            if (_categories[i].IsFallback || _categories[i].IsFolderCategory)
            {
                insertIndex = i;
                break;
            }
        }

        _categories.Insert(insertIndex, item);
        CategoryListBox.SelectedItem = item;
        CatNameBox.Focus();
        CatNameBox.SelectAll();
    }

    private void MoveUpCategoryBtn_Click(object sender, RoutedEventArgs e)
    {
        int idx = CategoryListBox.SelectedIndex;
        if (idx <= 0) return;
        _categories.Move(idx, idx - 1);
        CategoryListBox.SelectedIndex = idx - 1;
    }

    private void MoveDownCategoryBtn_Click(object sender, RoutedEventArgs e)
    {
        int idx = CategoryListBox.SelectedIndex;
        if (idx < 0 || idx >= _categories.Count - 1) return;
        _categories.Move(idx, idx + 1);
        CategoryListBox.SelectedIndex = idx + 1;
    }

    private void DeleteCategoryBtn_Click(object sender, RoutedEventArgs e)
    {
        if (CategoryListBox.SelectedItem is not CategoryEditItem selected)
            return;
        if (selected.IsFallback || selected.IsFolderCategory)
            return;

        int idx = CategoryListBox.SelectedIndex;
        _categories.Remove(selected);
        if (_categories.Count > 0)
            CategoryListBox.SelectedIndex = Math.Min(idx, _categories.Count - 1);
    }

    private bool TryCommitSettings()
    {
        var validGlobalBg = ConfigService.NormalizeHexColor(GlobalBgHexBox.Text, null);
        if (validGlobalBg == null)
        {
            SwitchPage(2);
            MessageBox.Show("全局区块底色 Hex 格式无效，请输入类似 #14151A 的 6 位十六进制颜色。", "DeskBox", MessageBoxButton.OK, MessageBoxImage.Warning);
            GlobalBgHexBox.Focus();
            return false;
        }
        _globalBgColor = validGlobalBg;

        if (CategoryListBox.SelectedItem is CategoryEditItem current)
        {
            if (!current.IsFallback && !current.IsFolderCategory)
            {
                current.Extensions = ConfigService.ParseExtensions(CatExtensionsBox.Text);
                current.Keywords = ConfigService.ParseKeywords(CatKeywordsBox.Text);
            }

            current.AccentColor = ConfigService.NormalizeHexColor(CatAccentHexBox.Text, "#60A5FA") ?? "#60A5FA";
        }

        if (AppearanceCategoryCombo.SelectedItem is CategoryEditItem activeAppearanceCat &&
            CatFollowGlobalCheck.IsChecked != true)
        {
            var validCatBg = ConfigService.NormalizeHexColor(CatBgHexBox.Text, null);
            if (validCatBg == null)
            {
                SwitchPage(2);
                MessageBox.Show("当前分类的独立区块底色 Hex 格式无效，请输入类似 #14151A 的颜色值。", "DeskBox", MessageBoxButton.OK, MessageBoxImage.Warning);
                CatBgHexBox.Focus();
                return false;
            }
            activeAppearanceCat.BackgroundColor = validCatBg;
            activeAppearanceCat.BackgroundOpacity = ConfigService.ClampBoxOpacity(CatOpacitySlider.Value);
        }

        foreach (var cat in _categories)
        {
            cat.Name = cat.Name.Trim();
            if (string.IsNullOrWhiteSpace(cat.Name))
            {
                SwitchPage(1);
                CategoryListBox.SelectedItem = cat;
                MessageBox.Show("分类显示名称不能为空，请补充后再保存。", "DeskBox", MessageBoxButton.OK, MessageBoxImage.Warning);
                CatNameBox.Focus();
                return false;
            }
        }

        var payload = new SettingsSavePayload
        {
            AutoWatch = AutoWatchCheck.IsChecked == true,
            MoveFolders = MoveFoldersCheck.IsChecked == true,
            LockLayout = LockLayoutCheck.IsChecked == true,
            StartupEnabled = StartupCheck.IsChecked == true,
            BoxBackgroundColor = _globalBgColor,
            BoxOpacity = ConfigService.ClampBoxOpacity(_globalOpacity),
            EnableHotkey = EnableHotkeyCheck.IsChecked == true,
            HotkeyModifiers = _hotkeyModifiers,
            HotkeyKey = _hotkeyKey,
            OrganizeAfterSave = OrganizeAfterSaveCheck.IsChecked == true,
            RelayoutPreviewed = _relayoutPreviewed,
            IgnoredNames = _ignoredNames.ToList(),
            Categories = _categories.ToList()
        };

        var result = _onApply(payload);

        // Reset preview flags after applying so subsequent Cancel only reverts post-Apply changes
        _hasPendingPreview = false;
        _relayoutPreviewed = false;

        foreach (var cat in _categories)
        {
            if (result.CategoryFolders.TryGetValue(cat.Id, out var appliedFolder))
            {
                cat.IsNew = false;
                cat.FolderName = appliedFolder;
            }
        }

        if (CategoryListBox.SelectedItem is CategoryEditItem selectedRuleCat)
            CatFolderBox.Text = selectedRuleCat.IsNew ? "（保存时自动生成）" : selectedRuleCat.FolderName;

        if (AppearanceCategoryCombo.SelectedItem is CategoryEditItem selectedAppCat)
            CatAppearanceNewHint.Visibility = selectedAppCat.IsNew ? Visibility.Visible : Visibility.Collapsed;

        if (result.HotkeyReverted)
        {
            _hotkeyModifiers = result.EffectiveModifiers;
            _hotkeyKey = result.EffectiveKey;
            _isUpdatingEditor = true;
            EnableHotkeyCheck.IsChecked = result.EffectiveEnableHotkey;
            UpdateHotkeyUiState();
            _isUpdatingEditor = false;
        }

        return true;
    }

    private void ApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        TryCommitSettings();
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!TryCommitSettings())
            return;
        _closingConfirmed = true;
        Close();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e) => CancelAndClose();

    private void CancelAndClose()
    {
        _closingConfirmed = false;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _onHotkeyCaptureStateChanged(false);
        if (!_closingConfirmed && _hasPendingPreview)
            _onRevertPreview();
        base.OnClosed(e);
    }
}
