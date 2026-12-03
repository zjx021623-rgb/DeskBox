using System.Windows;
using System.Windows.Input;

namespace DeskBox.Views;

public partial class OnboardingWindow : Window
{
    public bool OrganizeImmediately { get; private set; }

    public OnboardingWindow(string rootFolder)
    {
        InitializeComponent();
        RootFolderText.Text = rootFolder;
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
