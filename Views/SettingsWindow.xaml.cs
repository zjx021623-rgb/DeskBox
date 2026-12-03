using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskBox.Models;
using DeskBox.Services;

namespace DeskBox.Views;

public sealed class CategoryEditItem : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private string _accentColor = "#60A5FA";

    public string Id { get; init; } = string.Empty;
    public bool IsNew { get; init; }
    public string FolderName { get; init; } = string.Empty;
    public bool IsFallback { get; init; }
    public bool IsFolderCategory { get; init; }
    public List<string> Extensions { get; set; } = new();
    public List<string> Keywords { get; set; } = new();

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
    public List<string> IgnoredNames { get; init; } = new();
    public List<CategoryEditItem> Categories { get; init; } = new();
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

    private readonly ObservableCollection<string> _ignoredNames = new();
    private readonly ObservableCollection<CategoryEditItem> _categories = new();
    private readonly Action<SettingsSavePayload> _onSave;
    private readonly Action _onOpenRoot;
    private readonly Action _onOpenConfig;
    private bool _isUpdatingEditor;

    public SettingsWindow(
        AppConfig snapshotConfig,
        bool startupEnabled,
        Action<SettingsSavePayload> onSave,
        Action onOpenRoot,
        Action onOpenConfig)
    {
        InitializeComponent();
        _onSave = onSave;
        _onOpenRoot = onOpenRoot;
        _onOpenConfig = onOpenConfig;

        RootFolderBox.Text = snapshotConfig.RootFolder;
        AutoWatchCheck.IsChecked = snapshotConfig.AutoWatch;
        MoveFoldersCheck.IsChecked = snapshotConfig.MoveFolders;
        LockLayoutCheck.IsChecked = snapshotConfig.LockLayout;
        StartupCheck.IsChecked = startupEnabled;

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
                Keywords = new List<string>(cat.Keywords)
            });
        }

        CategoryListBox.ItemsSource = _categories;
        if (_categories.Count > 0)
            CategoryListBox.SelectedIndex = 0;
    }

    public static Brush ParseBrushOrDefault(string? hex)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) &&
                ColorConverter.ConvertFromString(hex) is Color color)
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
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void OpenRootBtn_Click(object sender, RoutedEventArgs e) => _onOpenRoot();

    private void OpenConfigBtn_Click(object sender, RoutedEventArgs e) => _onOpenConfig();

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

            RefreshSwatches(selected.AccentColor);
        }
        finally
        {
            _isUpdatingEditor = false;
        }
    }

    private void RefreshSwatches(string activeHex)
    {
        var ringSelected = Brushes.White;
        var ringNormal = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        ringNormal.Freeze();

        var swatches = SwatchColors.Select(hex => new ColorSwatchItem
        {
            Hex = hex,
            Brush = ParseBrushOrDefault(hex),
            RingBrush = string.Equals(hex, activeHex, StringComparison.OrdinalIgnoreCase) ? ringSelected : ringNormal
        }).ToList();

        ColorSwatchesControl.ItemsSource = swatches;
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (CategoryListBox.SelectedItem is not CategoryEditItem selected)
            return;
        if (sender is Button btn && btn.Tag is string hex)
        {
            selected.AccentColor = hex;
            RefreshSwatches(hex);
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

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        // Flush active textbox edits for the currently selected category
        if (CategoryListBox.SelectedItem is CategoryEditItem current && !current.IsFallback && !current.IsFolderCategory)
        {
            current.Extensions = ConfigService.ParseExtensions(CatExtensionsBox.Text);
            current.Keywords = ConfigService.ParseKeywords(CatKeywordsBox.Text);
        }

        foreach (var cat in _categories)
        {
            cat.Name = cat.Name.Trim();
            if (string.IsNullOrWhiteSpace(cat.Name))
            {
                MainTabControl.SelectedIndex = 1;
                CategoryListBox.SelectedItem = cat;
                MessageBox.Show("分类显示名称不能为空，请补充后再保存。", "DeskBox", MessageBoxButton.OK, MessageBoxImage.Warning);
                CatNameBox.Focus();
                return;
            }
        }

        var payload = new SettingsSavePayload
        {
            AutoWatch = AutoWatchCheck.IsChecked == true,
            MoveFolders = MoveFoldersCheck.IsChecked == true,
            LockLayout = LockLayoutCheck.IsChecked == true,
            StartupEnabled = StartupCheck.IsChecked == true,
            IgnoredNames = _ignoredNames.ToList(),
            Categories = _categories.ToList()
        };

        _onSave(payload);
        Close();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e) => Close();
}
