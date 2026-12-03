using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using DeskBox.Models;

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

        HintText.Text = isHiddenShortcutExt
            ? $"输入新的显示名称（将自动保留 {ext} 扩展名）"
            : "请输入新的文件或文件夹名称";

        NameTextBox.Text = item.Name;

        Loaded += (_, _) =>
        {
            NameTextBox.Focus();
            if (!item.IsDirectory && !isHiddenShortcutExt && !string.IsNullOrEmpty(ext))
            {
                int stemLen = Math.Max(0, item.Name.Length - ext.Length);
                NameTextBox.Select(0, stemLen);
            }
            else
            {
                NameTextBox.SelectAll();
            }
        };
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
