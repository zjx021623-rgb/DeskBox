using System;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using DeskBox.Services;

namespace DeskBox.Views;

public partial class UpdateWindow : Window
{
    private readonly UpdateCheckResult _release;
    private readonly Action _shutdownAction;
    private CancellationTokenSource? _downloadCts;
    private bool _isDownloading;

    public UpdateWindow(UpdateCheckResult release, Action shutdownAction)
    {
        InitializeComponent();
        _release = release;
        _shutdownAction = shutdownAction;

        VersionSummaryText.Text = $"发现新版本 {release.LatestVersion}";
        CurrentVersionText.Text = $"当前版本：{release.CurrentVersion}  →  最新版本：{release.LatestVersion}";
        ReleaseNotesText.Text = release.ReleaseNotes;

        if (string.IsNullOrWhiteSpace(release.DownloadUrl))
        {
            UpdateNowBtn.IsEnabled = false;
            UpdateNowBtn.Content = "暂无安装包资源";
        }

        GlassEffectHelper.AttachGlass(this);
        Loaded += (_, _) => GlassEffectHelper.PlayPopupEnterAnimation(RootBorder);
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
            CancelAndClose();
            e.Handled = true;
        }
    }

    private void LaterButton_Click(object sender, RoutedEventArgs e) => CancelAndClose();

    private void CancelAndClose()
    {
        _downloadCts?.Cancel();
        Close();
    }

    private async void UpdateNowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isDownloading) return;
        _isDownloading = true;
        _downloadCts = new CancellationTokenSource();

        UpdateNowBtn.IsEnabled = false;
        UpdateNowBtn.Content = "正在更新...";
        LaterBtn.Content = "取消下载";
        ProgressPanel.Visibility = Visibility.Visible;
        StatusText.Text = $"正在下载 {_release.AssetName}...";
        PercentText.Text = "0%";
        DownloadProgressBar.Value = 0;

        try
        {
            var progress = new Progress<double>(pct =>
            {
                DownloadProgressBar.Value = pct;
                PercentText.Text = $"{pct:F0}%";
            });

            string? newExePath = await UpdateService.DownloadUpdateAsync(_release, progress, _downloadCts.Token);
            if (!string.IsNullOrEmpty(newExePath))
            {
                StatusText.Text = "下载完成，正在重启并应用更新...";
                UpdateService.LaunchApplyScriptAndExit(newExePath, _shutdownAction);
            }
        }
        catch (OperationCanceledException)
        {
            LogService.Info("Update download cancelled by user.");
        }
        catch (Exception ex)
        {
            LogService.Error("Update download or apply failed", ex);
            _isDownloading = false;
            UpdateNowBtn.IsEnabled = true;
            UpdateNowBtn.Content = "重试更新";
            LaterBtn.Content = "稍后再说";
            StatusText.Text = $"更新失败：{ex.Message}";
        }
        finally
        {
            _downloadCts?.Dispose();
            _downloadCts = null;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _downloadCts?.Cancel();
        base.OnClosed(e);
    }
}
