using System.Windows;
using System.Windows.Input;
using DeskBox.Services;

namespace DeskBox.Views;

public partial class RestoreConfirmDialog : Window
{
    public bool RestoreSystemIcons => RestoreIconsCheck.IsChecked == true;
    public bool DisableStartup => DisableStartupCheck.IsChecked == true;
    public bool ExitAfterRestore => ExitAfterCheck.IsChecked == true;

    public RestoreConfirmDialog(int itemCount, bool systemIconsHidden, bool startupEnabled)
    {
        InitializeComponent();
        SummaryText.Text = itemCount > 0
            ? $"当前共收纳了 {itemCount} 个文件/文件夹。确认后将先停用自动实时整理，并将它们全部移回桌面（不会删除磁盘空目录）。"
            : "当前分类目录中没有可还原的条目。确认后将停用自动实时整理并隐藏收纳框。";

        RestoreIconsCheck.IsChecked = systemIconsHidden;
        DisableStartupCheck.IsChecked = startupEnabled;
        ExitAfterCheck.IsChecked = false;

        GlassEffectHelper.AttachGlass(this);
        Loaded += (_, _) => GlassEffectHelper.PlayPopupEnterAnimation(RootBorder);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void ConfirmBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
    }
}
