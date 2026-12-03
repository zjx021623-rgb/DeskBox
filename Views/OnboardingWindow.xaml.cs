using System.Windows;
using System.Windows.Input;
using DeskBox.Services;

namespace DeskBox.Views;

public partial class OnboardingWindow : Window
{
    public bool OrganizeImmediately { get; private set; }

    public OnboardingWindow(string rootFolder)
    {
        InitializeComponent();
        RootFolderText.Text = rootFolder;
        GlassEffectHelper.AttachGlass(this);
        Loaded += (_, _) => GlassEffectHelper.PlayPopupEnterAnimation(RootBorder);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void OrganizeNowButton_Click(object sender, RoutedEventArgs e)
    {
        OrganizeImmediately = true;
        Close();
    }

    private void SkipButton_Click(object sender, RoutedEventArgs e)
    {
        OrganizeImmediately = false;
        Close();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            OrganizeImmediately = false;
            Close();
        }
    }
}
