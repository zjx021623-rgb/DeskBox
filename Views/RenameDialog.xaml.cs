using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using DeskBox.Models;
using DeskBox.Services;

namespace DeskBox.Views;

public partial class RenameDialog : Window
{
    public string NewName => NameTextBox.Text;

    public RenameDialog(DesktopItem item)
    {
        InitializeComponent();

        string ext = item.IsDirectory ? string.Empty : Path.GetExtension(item.FullPath);
        bool isHiddenShortcutExt = !item.IsDirectory &&
            (string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(ext, ".url", StringComparison.OrdinalIgnoreCase));

        string hint = isHiddenShortcutExt
            ? $"输入新的显示名称（将自动保留 {ext} 扩展名）"
            : "请输入新的文件或文件夹名称";

        int? selectLen = (!item.IsDirectory && !isHiddenShortcutExt && !string.IsNullOrEmpty(ext))
            ? Math.Max(0, item.Name.Length - ext.Length)
            : null;

        InitDialog("重命名项目", hint, item.Name, selectLen);
    }

    public RenameDialog(string dialogTitle, string hint, string initialName)
    {
        InitializeComponent();
        InitDialog(dialogTitle, hint, initialName, selectLength: null);
    }

    private void InitDialog(string dialogTitle, string hint, string initialName, int? selectLength)
    {
        Title = dialogTitle;
        TitleText.Text = dialogTitle;
        HintText.Text = hint;
        NameTextBox.Text = initialName;

        GlassEffectHelper.AttachGlass(this);

        Loaded += (_, _) =>
        {
            GlassEffectHelper.PlayPopupEnterAnimation(RootBorder);
            NameTextBox.Focus();
            if (selectLength.HasValue)
                NameTextBox.Select(0, selectLength.Value);
            else
                NameTextBox.SelectAll();
        };
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            DialogResult = true;
            Close();
        }
        else if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
    }
}
