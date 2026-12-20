using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskBox.Models;
using DeskBox.Services;
using DeskBox.Views;
using Microsoft.Win32;

namespace DeskBox;

public partial class App : System.Windows.Application
{
    private const string StartupRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "DeskBox";
    private const string AppVersion = "v0.10.0";
    private const int HotkeyId = 0x4442; // 'DB'
    private const int WM_HOTKEY = 0x0312;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    private sealed class SettingsBaselineSnapshot
    {
        public bool BoxesVisible { get; init; }
        public string BoxBackgroundColor { get; init; } = "#14151A";
        public double BoxOpacity { get; init; } = 0.78;
        public Dictionary<string, (string? BgColor, double? Opacity, double Left, double Top, double Width, double Height, bool IsCollapsed)> Categories { get; } = new(StringComparer.Ordinal);
    }

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private ConfigService _configService = null!;
    private AppConfig _config = null!;
    private OrganizerService _organizer = null!;
    private readonly List<BoxWindow> _boxWindows = new();

    private HwndSource? _hotkeySource;
    private bool _isHotkeyRegistered;
    private uint _registeredMods;
    private uint _registeredKey;
    private bool _isCapturingHotkey;

    private string _lastDisplaySignature = string.Empty;
    private DispatcherTimer? _displayChangeDebounceTimer;
    private bool _pendingDisplayClampAfterWake;
    private GameModeMonitor? _gameModeMonitor;

    private TrayIconService? _trayIcon;
    private SettingsWindow? _settingsWindow;
    private SettingsBaselineSnapshot? _settingsBaseline;
    private UpdateWindow? _updateWindow;
    private bool _isCheckingUpdate;
    private int _globalVisibilityVersion;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        RegisterGlobalExceptionHandlers();
        LogService.Info($"DeskBox {AppVersion} starting...");

        _singleInstanceMutex = new Mutex(true, "DeskBox_SingleInstance_Mutex_v1", out bool createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            LogService.Info("Another DeskBox instance is already running.");
            System.Windows.MessageBox.Show(
                "DeskBox 已经在后台运行，请查看右下角系统托盘图标。",
                "DeskBox",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _configService = new ConfigService();
        _config = _configService.Load();
        _organizer = new OrganizerService(_configService, _config);
        _organizer.CategoriesUpdated += OnCategoriesUpdated;

        CreateTrayIcon();
        CreateBoxWindows();
        RegisterGlobalHotkey();
        SyncStartupPathIfEnabled();

        _lastDisplaySignature = SnapHelper.GetDisplayLayoutSignature();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        if (!_config.HasCompletedOnboarding)
        {
            var onboarding = new OnboardingWindow(_config.RootFolder);
            onboarding.ShowDialog();

            _config.HasCompletedOnboarding = true;
            SaveConfig();

            if (onboarding.OrganizeImmediately)
            {
                OrganizeAndNotify();
            }
            else
            {
                SetBoxesVisibility(true);
            }
            _organizer.StartWatching();
        }
        else
        {
            if (_config.AutoWatch)
                OrganizeAndNotify();
            _organizer.StartWatching();
        }

        _gameModeMonitor = new GameModeMonitor();
        _gameModeMonitor.HibernationChanged += OnGameModeHibernationChanged;
        _gameModeMonitor.Start();

        _ = TrimMemoryAfterStartupAsync();
    }

    private static async Task TrimMemoryAfterStartupAsync()
    {
        await Task.Delay(2500);
        TrimWorkingSetMemory();
    }

    private static void TrimWorkingSetMemory()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch (Exception ex)
        {
            LogService.Warn("TrimWorkingSetMemory failed", ex);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_displayChangeDebounceTimer == null)
            {
                _displayChangeDebounceTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(500)
                };
                _displayChangeDebounceTimer.Tick += DisplayChangeDebounceTimer_Tick;
            }
            _displayChangeDebounceTimer.Stop();
            _displayChangeDebounceTimer.Start();
        });
    }

    private void DisplayChangeDebounceTimer_Tick(object? sender, EventArgs e)
    {
        _displayChangeDebounceTimer?.Stop();

        if (_gameModeMonitor?.IsHibernating == true)
        {
            _pendingDisplayClampAfterWake = true;
            LogService.Info("Display change deferred while in fullscreen/game hibernation mode.");
            return;
        }

        HandleDisplayLayoutChanged();
    }

    private void HandleDisplayLayoutChanged()
    {
        string newSignature = SnapHelper.GetDisplayLayoutSignature();
        if (string.Equals(newSignature, _lastDisplaySignature, StringComparison.Ordinal))
            return;

        _lastDisplaySignature = newSignature;
        int clamped = ClampBoxesToVisibleWorkAreas();
        LogService.Info($"Display layout changed ({newSignature}); clamped {clamped} out-of-bounds box(es).");

        if (clamped > 0)
        {
            SaveConfig();
            _settingsBaseline = CaptureSettingsBaseline();
        }
    }

    private int ClampBoxesToVisibleWorkAreas()
    {
        if (_boxWindows.Count == 0)
            return 0;

        var workAreas = GetVisibleWorkAreasDip();
        if (workAreas.Count == 0)
            return 0;

        int clampedCount = 0;
        foreach (var win in _boxWindows)
        {
            var cat = win.Category;
            double width = Math.Max(200, cat.Width);
            double expandedHeight = Math.Max(140, cat.Height);
            double effectiveHeight = cat.IsCollapsed ? 38.0 : expandedHeight;
            var boxRect = new Rect(cat.Left, cat.Top, width, effectiveHeight);

            bool alreadyInside = workAreas.Any(wa =>
                boxRect.Left >= wa.Left - 1.0 &&
                boxRect.Top >= wa.Top - 1.0 &&
                boxRect.Right <= wa.Right + 1.0 &&
                boxRect.Bottom <= wa.Bottom + 1.0);
            if (alreadyInside)
                continue;

            Rect targetWa = PickNearestWorkArea(boxRect, workAreas);
            double maxW = Math.Max(200, targetWa.Width - 16);
            double maxH = Math.Max(140, targetWa.Height - 16);
            double clampedW = Math.Max(200, Math.Min(width, maxW));
            double clampedExpandedH = Math.Max(140, Math.Min(expandedHeight, maxH));
            double clampedEffH = cat.IsCollapsed ? 38.0 : clampedExpandedH;

            double clampedLeft = Math.Clamp(cat.Left, targetWa.Left, Math.Max(targetWa.Left, targetWa.Right - clampedW));
            double clampedTop = Math.Clamp(cat.Top, targetWa.Top, Math.Max(targetWa.Top, targetWa.Bottom - clampedEffH));

            if (Math.Abs(clampedLeft - cat.Left) >= 1.0 ||
                Math.Abs(clampedTop - cat.Top) >= 1.0 ||
                Math.Abs(clampedW - cat.Width) >= 1.0 ||
                Math.Abs(clampedExpandedH - cat.Height) >= 1.0)
            {
                cat.Left = clampedLeft;
                cat.Top = clampedTop;
                cat.Width = clampedW;
                cat.Height = clampedExpandedH;
                win.ApplyLayoutFromConfig();
                clampedCount++;
            }
        }

        return clampedCount;
    }

    private List<Rect> GetVisibleWorkAreasDip()
    {
        double dpiX = 1.0;
        double dpiY = 1.0;
        if (_boxWindows.Count > 0)
        {
            var dpi = VisualTreeHelper.GetDpi(_boxWindows[0]);
            if (dpi.DpiScaleX > 0) dpiX = dpi.DpiScaleX;
            if (dpi.DpiScaleY > 0) dpiY = dpi.DpiScaleY;
        }

        var result = new List<Rect>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(hMonitor, ref info))
                {
                    double left = info.rcWork.Left / dpiX;
                    double top = info.rcWork.Top / dpiY;
                    double width = (info.rcWork.Right - info.rcWork.Left) / dpiX;
                    double height = (info.rcWork.Bottom - info.rcWork.Top) / dpiY;
                    if (width > 0 && height > 0)
                        result.Add(new Rect(left, top, width, height));
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            LogService.Warn("GetVisibleWorkAreasDip failed; falling back to primary WorkArea", ex);
        }

        if (result.Count == 0)
            result.Add(SystemParameters.WorkArea);

        return result;
    }

    private static Rect PickNearestWorkArea(Rect boxRect, List<Rect> workAreas)
    {
        Rect bestArea = workAreas[0];
        double bestIntersection = -1;

        foreach (var wa in workAreas)
        {
            var inter = Rect.Intersect(boxRect, wa);
            if (!inter.IsEmpty)
            {
                double area = inter.Width * inter.Height;
                if (area > bestIntersection)
                {
                    bestIntersection = area;
                    bestArea = wa;
                }
            }
        }

        if (bestIntersection > 0)
            return bestArea;

        double boxCx = boxRect.Left + boxRect.Width / 2.0;
        double boxCy = boxRect.Top + boxRect.Height / 2.0;
        double minDistSq = double.MaxValue;

        foreach (var wa in workAreas)
        {
            double nearestX = Math.Clamp(boxCx, wa.Left, wa.Right);
            double nearestY = Math.Clamp(boxCy, wa.Top, wa.Bottom);
            double dx = boxCx - nearestX;
            double dy = boxCy - nearestY;
            double distSq = dx * dx + dy * dy;
            if (distSq < minDistSq)
            {
                minDistSq = distSq;
                bestArea = wa;
            }
        }

        return bestArea;
    }

    private void OnGameModeHibernationChanged(bool hibernating)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (hibernating)
            {
                _organizer?.SetHibernating(true);
                foreach (var win in _boxWindows)
                    win.SetHibernating(true);
                IconHelper.TrimForHibernation();
                TrimWorkingSetMemory();
                return;
            }

            foreach (var win in _boxWindows)
                win.SetHibernating(false);
            _organizer?.SetHibernating(false);

            if (_pendingDisplayClampAfterWake)
            {
                _pendingDisplayClampAfterWake = false;
                HandleDisplayLayoutChanged();
            }
        });
    }

    private void OrganizeAndNotify()
    {
        int moved = _organizer.OrganizeDesktopNow();
        if (moved > 0)
        {
            _trayIcon?.ShowBalloonTip(
                2500,
                "DeskBox 已整理桌面",
                $"已自动分类 {moved} 个桌面文件，可在托盘随时撤回。");
        }
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            LogService.Error("Unhandled UI Dispatcher exception", args.Exception);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            LogService.Error(
                $"Unhandled AppDomain exception (IsTerminating={args.IsTerminating})",
                args.ExceptionObject as Exception);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogService.Error("Unobserved task exception", args.Exception);
        };
    }

    private void RegisterGlobalHotkey()
    {
        try
        {
            var parameters = new HwndSourceParameters("DeskBoxHotkeySink")
            {
                Width = 0,
                Height = 0,
                WindowStyle = unchecked((int)0x80000000) // WS_POPUP
            };
            _hotkeySource = new HwndSource(parameters);
            _hotkeySource.AddHook(HotkeyWndProc);

            if (_config.EnableHotkey)
            {
                uint mods = _config.HotkeyModifiers != 0 ? _config.HotkeyModifiers : HotkeyHelper.DefaultModifiers;
                uint vk = _config.HotkeyKey != 0 ? _config.HotkeyKey : HotkeyHelper.DefaultKey;
                if (TryRegisterWin32Hotkey(mods, vk))
                {
                    _registeredMods = mods;
                    _registeredKey = vk;
                }
                else
                {
                    LogService.Warn($"RegisterHotKey({HotkeyHelper.FormatHotkey(mods, vk)}) failed on startup, Win32Error={Marshal.GetLastWin32Error()}");
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Warn("RegisterGlobalHotkey failed", ex);
        }
    }

    private bool TryRegisterWin32Hotkey(uint mods, uint vk)
    {
        if (_hotkeySource == null || mods == 0 || vk == 0)
            return false;

        if (RegisterHotKey(_hotkeySource.Handle, HotkeyId, mods | HotkeyHelper.MOD_NOREPEAT, vk) ||
            RegisterHotKey(_hotkeySource.Handle, HotkeyId, mods, vk))
        {
            _isHotkeyRegistered = true;
            return true;
        }
        return false;
    }

    private void UnregisterCurrentHotkey()
    {
        if (_hotkeySource != null && _isHotkeyRegistered)
        {
            UnregisterHotKey(_hotkeySource.Handle, HotkeyId);
            _isHotkeyRegistered = false;
        }
    }

    private bool TryUpdateHotkey(bool enable, uint newMods, uint newVk, out bool reverted)
    {
        reverted = false;
        bool wasEnabled = _isHotkeyRegistered;
        uint prevMods = _registeredMods;
        uint prevVk = _registeredKey;

        UnregisterCurrentHotkey();

        if (!enable)
        {
            _config.EnableHotkey = false;
            return true;
        }

        if (TryRegisterWin32Hotkey(newMods, newVk))
        {
            _registeredMods = newMods;
            _registeredKey = newVk;
            _config.EnableHotkey = true;
            _config.HotkeyModifiers = newMods;
            _config.HotkeyKey = newVk;
            return true;
        }

        // Conflict: notify user and restore previous valid hotkey
        reverted = true;
        string requestedStr = HotkeyHelper.FormatHotkey(newMods, newVk);
        if (wasEnabled && TryRegisterWin32Hotkey(prevMods, prevVk))
        {
            _config.EnableHotkey = true;
            _config.HotkeyModifiers = prevMods;
            _config.HotkeyKey = prevVk;
            System.Windows.MessageBox.Show(
                $"快捷键 {requestedStr} 已被系统或其他软件占用，已自动保留原有效快捷键 {HotkeyHelper.FormatHotkey(prevMods, prevVk)}。",
                "DeskBox 快捷键冲突",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        else
        {
            _config.EnableHotkey = false;
            System.Windows.MessageBox.Show(
                $"快捷键 {requestedStr} 已被系统或其他软件占用，注册失败。",
                "DeskBox 快捷键冲突",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        return false;
    }

    private IntPtr HotkeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            if (!_isCapturingHotkey)
                ToggleBoxesVisibility();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void CreateBoxWindows()
    {
        foreach (var win in _boxWindows)
            win.Close();
        _boxWindows.Clear();

        foreach (var cat in _config.Categories)
        {
            var win = new BoxWindow(
                cat,
                _organizer,
                _boxWindows,
                () => _config.LockLayout,
                SaveConfig,
                OpenSettingsWindow,
                () => (_config.BoxBackgroundColor, _config.BoxOpacity));
            _boxWindows.Add(win);
            if (_config.BoxesVisible)
                win.Show();
        }
    }

    private void OnCategoriesUpdated()
    {
        Dispatcher.BeginInvoke(() =>
        {
            foreach (var win in _boxWindows)
                win.RefreshItems();
        });
    }

    private void SaveConfig()
    {
        try
        {
            _configService.Save(_config);
        }
        catch (Exception ex)
        {
            LogService.Error("SaveConfig failed", ex);
        }
    }

    private string GetHotkeySuffix()
    {
        if (!_config.EnableHotkey || _config.HotkeyModifiers == 0 || _config.HotkeyKey == 0)
            return string.Empty;
        return $" ({HotkeyHelper.FormatHotkey(_config.HotkeyModifiers, _config.HotkeyKey)})";
    }

    private void CreateTrayIcon()
    {
        _trayIcon = new TrayIconService(
            $"DeskBox {AppVersion} - 极简桌面收纳{GetHotkeySuffix()}",
            ToggleBoxesVisibility,
            BuildTrayMenuItems);
    }

    private IReadOnlyList<TrayMenuItem> BuildTrayMenuItems()
    {
        return new List<TrayMenuItem>
        {
            new() { Text = $"DeskBox {AppVersion}", Enabled = false },
            new()
            {
                Text = "立即整理桌面",
                OnClick = () =>
                {
                    int count = _organizer.OrganizeDesktopNow();
                    _trayIcon?.ShowBalloonTip(
                        2000,
                        "DeskBox",
                        count > 0 ? $"本次共整理了 {count} 个文件。" : "桌面已经很干净啦！");
                }
            },
            new()
            {
                Text = _config.BoxesVisible ? $"隐藏所有收纳框{GetHotkeySuffix()}" : $"显示所有收纳框{GetHotkeySuffix()}",
                OnClick = ToggleBoxesVisibility
            },
            new()
            {
                Text = "锁定布局",
                Checked = _config.LockLayout,
                OnClick = () =>
                {
                    _config.LockLayout = !_config.LockLayout;
                    SaveConfig();
                }
            },
            TrayMenuItem.Separator(),
            new()
            {
                Text = "设置与分类规则...",
                OnClick = OpenSettingsWindow
            },
            new()
            {
                Text = "更多工具",
                SubItems = new List<TrayMenuItem>
                {
                    new()
                    {
                        Text = "自动实时整理",
                        Checked = _config.AutoWatch,
                        OnClick = () =>
                        {
                            _config.AutoWatch = !_config.AutoWatch;
                            SaveConfig();
                            _organizer.StartWatching();
                            if (!_config.AutoWatch && _organizer.CountOrganizedItems() > 0)
                            {
                                _trayIcon?.ShowBalloonTip(
                                    3000,
                                    "已暂停自动整理",
                                    "如需把已收纳文件全部放回桌面，可点击托盘「更多工具 → 停用整理并还原桌面...」。");
                            }
                        }
                    },
                    new()
                    {
                        Text = "自动整理桌面文件夹",
                        Checked = _config.MoveFolders,
                        OnClick = () =>
                        {
                            _config.MoveFolders = !_config.MoveFolders;
                            SaveConfig();
                            if (_config.MoveFolders)
                                _organizer.OrganizeDesktopNow();
                        }
                    },
                    TrayMenuItem.Separator(),
                    new()
                    {
                        Text = "切换布局模板",
                        SubItems = LayoutTemplateService.Templates
                            .Select(t => new TrayMenuItem
                            {
                                Text = t.MenuLabel,
                                OnClick = () => ApplyLayoutTemplateAndSave(t.Id)
                            })
                            .ToList()
                    },
                    new()
                    {
                        Text = "按分区定位自动校准",
                        OnClick = () =>
                        {
                            _configService.ApplyDefaultLayout(_config);
                            SaveConfig();
                            foreach (var win in _boxWindows)
                                win.ApplyLayoutFromConfig();
                            SetBoxesVisibility(true);
                        }
                    },
                    new()
                    {
                        Text = "撤回最近一次整理",
                        OnClick = HandleUndoLastBatch
                    },
                    new()
                    {
                        Text = "停用整理并还原桌面...",
                        OnClick = HandleRestoreAllToDesktop
                    },
                    TrayMenuItem.Separator(),
                    new()
                    {
                        Text = DesktopIconService.AreSystemIconsHidden() ? "恢复桌面系统图标" : "隐藏桌面系统图标",
                        OnClick = HandleToggleSystemIcons
                    },
                    new()
                    {
                        Text = "刷新图标缓存",
                        OnClick = HandleRefreshAllIcons
                    },
                    new()
                    {
                        Text = "打开整理根目录",
                        OnClick = () => OpenPathSafe(_config.RootFolder, createDir: true)
                    },
                    new()
                    {
                        Text = "重新加载配置",
                        OnClick = ReloadConfiguration
                    },
                    TrayMenuItem.Separator(),
                    new()
                    {
                        Text = "检查更新...",
                        OnClick = () => _ = CheckForUpdatesAsync()
                    }
                }
            },
            new()
            {
                Text = "开机自启",
                Checked = IsStartupEnabled(),
                OnClick = () => SetStartupEnabled(!IsStartupEnabled())
            },
            TrayMenuItem.Separator(),
            new()
            {
                Text = "退出 DeskBox",
                OnClick = () => Shutdown()
            }
        };
    }

    private SettingsBaselineSnapshot CaptureSettingsBaseline()
    {
        var snap = new SettingsBaselineSnapshot
        {
            BoxesVisible = _config.BoxesVisible,
            BoxBackgroundColor = _config.BoxBackgroundColor,
            BoxOpacity = _config.BoxOpacity
        };

        foreach (var cat in _config.Categories)
        {
            snap.Categories[cat.Id] = (
                cat.BackgroundColor,
                cat.BackgroundOpacity,
                cat.Left,
                cat.Top,
                cat.Width,
                cat.Height,
                cat.IsCollapsed);
        }

        return snap;
    }

    private void EnsurePreviewBoxesVisible()
    {
        if (_config.BoxesVisible)
            return;

        _globalVisibilityVersion++;
        _config.BoxesVisible = true;
        foreach (var win in _boxWindows)
            win.AnimateShow();
    }

    private void PreviewSettingsAppearance(
        string globalBg,
        double globalOpacity,
        Dictionary<string, (string? BgColor, double? Opacity)> perCatOverrides)
    {
        EnsurePreviewBoxesVisible();
        _config.BoxBackgroundColor = globalBg;
        _config.BoxOpacity = globalOpacity;

        foreach (var cat in _config.Categories)
        {
            if (perCatOverrides.TryGetValue(cat.Id, out var ov))
            {
                cat.BackgroundColor = ov.BgColor;
                cat.BackgroundOpacity = ov.Opacity;
            }
        }

        foreach (var win in _boxWindows)
            win.ApplyAppearance();
    }

    private void PreviewSettingsRelayout()
    {
        EnsurePreviewBoxesVisible();
        _configService.ApplyDefaultLayout(_config);
        foreach (var win in _boxWindows)
            win.ApplyLayoutFromConfig();
    }

    private void PreviewSettingsLayoutTemplate(string templateId)
    {
        EnsurePreviewBoxesVisible();
        if (!LayoutTemplateService.ApplyTemplate(_config, templateId, GetCategoryItemCount, GetReferenceVisualForLayout()))
            return;
        foreach (var win in _boxWindows)
            win.ApplyLayoutFromConfig();
    }

    private void ApplyLayoutTemplateAndSave(string templateId)
    {
        if (!LayoutTemplateService.ApplyTemplate(_config, templateId, GetCategoryItemCount, GetReferenceVisualForLayout()))
            return;

        SaveConfig();
        foreach (var win in _boxWindows)
            win.ApplyLayoutFromConfig();
        SetBoxesVisibility(true);

        if (_settingsWindow != null)
            _settingsBaseline = CaptureSettingsBaseline();

        var info = LayoutTemplateService.GetTemplateById(templateId);
        if (info != null)
        {
            _trayIcon?.ShowBalloonTip(
                2000,
                "DeskBox 已切换布局",
                $"已应用「{info.Name}」布局模板。");
        }
    }

    private int GetCategoryItemCount(CategoryConfig cat)
    {
        try
        {
            string dir = Path.Combine(_config.RootFolder, cat.FolderName);
            if (!Directory.Exists(dir))
                return 0;

            int count = 0;
            foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
            {
                if (string.Equals(Path.GetFileName(entry), "desktop.ini", StringComparison.OrdinalIgnoreCase))
                    continue;
                count++;
            }
            return count;
        }
        catch (Exception ex)
        {
            LogService.Warn($"GetCategoryItemCount failed for '{cat.FolderName}'", ex);
            return 0;
        }
    }

    private Visual? GetReferenceVisualForLayout()
    {
        foreach (var win in _boxWindows)
        {
            if (PresentationSource.FromVisual(win) != null)
                return win;
        }
        return _settingsWindow != null && PresentationSource.FromVisual(_settingsWindow) != null
            ? _settingsWindow
            : _boxWindows.FirstOrDefault();
    }

    private void RevertSettingsPreview()
    {
        if (_settingsBaseline == null)
            return;

        _config.BoxBackgroundColor = _settingsBaseline.BoxBackgroundColor;
        _config.BoxOpacity = _settingsBaseline.BoxOpacity;

        foreach (var cat in _config.Categories)
        {
            if (_settingsBaseline.Categories.TryGetValue(cat.Id, out var orig))
            {
                cat.BackgroundColor = orig.BgColor;
                cat.BackgroundOpacity = orig.Opacity;
                cat.Left = orig.Left;
                cat.Top = orig.Top;
                cat.Width = orig.Width;
                cat.Height = orig.Height;
                cat.IsCollapsed = orig.IsCollapsed;
            }
        }

        if (!_settingsBaseline.BoxesVisible)
        {
            int ver = ++_globalVisibilityVersion;
            _config.BoxesVisible = false;
            HideBoxesWithMemoryTrim(ver);
        }

        foreach (var win in _boxWindows)
        {
            win.ApplyAppearance();
            win.ApplyLayoutFromConfig();
        }
    }

    private void OpenSettingsWindow()
    {
        if (_settingsWindow != null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            _settingsWindow.Focus();
            return;
        }

        _settingsBaseline = CaptureSettingsBaseline();
        _settingsWindow = new SettingsWindow(
            _config,
            IsStartupEnabled(),
            ApplySettingsAndReload,
            PreviewSettingsAppearance,
            PreviewSettingsRelayout,
            PreviewSettingsLayoutTemplate,
            RevertSettingsPreview,
            capturing => _isCapturingHotkey = capturing,
            () => OpenPathSafe(_config.RootFolder, createDir: true),
            () => OpenPathSafe(_configService.ConfigPath, createDir: false),
            HandleRestoreAllToDesktop,
            HandleRefreshAllIcons);
        _settingsWindow.Closed += (_, _) =>
        {
            _isCapturingHotkey = false;
            _settingsWindow = null;
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_isCheckingUpdate)
        {
            _trayIcon?.ShowBalloonTip(2000, "DeskBox", "正在检查更新，请稍候...");
            return;
        }

        if (_updateWindow != null)
        {
            ShowUpdateWindow(null);
            return;
        }

        _isCheckingUpdate = true;
        try
        {
            var result = await UpdateService.CheckForUpdateAsync(AppVersion);

            if (!result.Success)
            {
                Dispatcher.Invoke(() =>
                    System.Windows.MessageBox.Show(
                        result.ErrorMessage ?? "检查更新失败，请稍后重试。",
                        "DeskBox 检查更新",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information));
                return;
            }

            if (result.HasUpdate)
            {
                Dispatcher.Invoke(() => ShowUpdateWindow(result));
            }
            else
            {
                Dispatcher.Invoke(() =>
                    System.Windows.MessageBox.Show(
                        $"当前已是最新版本（{AppVersion}）。",
                        "DeskBox 检查更新",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information));
            }
        }
        finally
        {
            _isCheckingUpdate = false;
        }
    }

    private void ShowUpdateWindow(UpdateCheckResult? result)
    {
        if (_updateWindow != null)
        {
            if (_updateWindow.WindowState == WindowState.Minimized)
                _updateWindow.WindowState = WindowState.Normal;
            _updateWindow.Activate();
            _updateWindow.Focus();
            return;
        }

        if (result == null) return;

        _updateWindow = new UpdateWindow(result, () => Shutdown());
        _updateWindow.Closed += (_, _) => _updateWindow = null;
        _updateWindow.Show();
        _updateWindow.Activate();
    }

    private SettingsApplyResult ApplySettingsAndReload(SettingsSavePayload payload)
    {
        TryUpdateHotkey(payload.EnableHotkey, payload.HotkeyModifiers, payload.HotkeyKey, out bool hotkeyReverted);

        _config.AutoWatch = payload.AutoWatch;
        _config.MoveFolders = payload.MoveFolders;
        _config.LockLayout = payload.LockLayout;
        _config.BoxBackgroundColor = payload.BoxBackgroundColor;
        _config.BoxOpacity = payload.BoxOpacity;
        _config.IgnoredNames = new List<string>(payload.IgnoredNames);

        var existingById = _config.Categories.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var updatedCategories = new List<CategoryConfig>();

        foreach (var edit in payload.Categories)
        {
            if (existingById.TryGetValue(edit.Id, out var existing))
            {
                // Preserve layout, SortMode, FolderName, IsFallback, IsFolderCategory
                existing.Name = edit.Name;
                existing.AccentColor = edit.AccentColor;
                existing.BackgroundColor = edit.BackgroundColor;
                existing.BackgroundOpacity = edit.BackgroundOpacity;
                existing.Extensions = new List<string>(edit.Extensions);
                existing.Keywords = new List<string>(edit.Keywords);
                updatedCategories.Add(existing);
            }
            else
            {
                string folderName = ConfigService.GenerateUniqueFolderName(
                    edit.Name,
                    updatedCategories.Concat(_config.Categories),
                    _config.RootFolder);

                var created = new CategoryConfig
                {
                    Id = edit.Id,
                    Name = edit.Name,
                    FolderName = folderName,
                    AccentColor = edit.AccentColor,
                    BackgroundColor = edit.BackgroundColor,
                    BackgroundOpacity = edit.BackgroundOpacity,
                    Extensions = new List<string>(edit.Extensions),
                    Keywords = new List<string>(edit.Keywords)
                };
                ConfigService.AssignNewCategoryPosition(created, updatedCategories);
                Directory.CreateDirectory(Path.Combine(_config.RootFolder, folderName));
                updatedCategories.Add(created);
            }
        }

        _config.Categories = updatedCategories;
        SetStartupEnabled(payload.StartupEnabled);
        SaveConfig();
        ReloadConfiguration();
        _settingsBaseline = CaptureSettingsBaseline();

        if (payload.OrganizeAfterSave)
            OrganizeAndNotify();

        LogService.Info("Settings saved and configuration reloaded.");

        return new SettingsApplyResult
        {
            HotkeyReverted = hotkeyReverted,
            EffectiveEnableHotkey = _config.EnableHotkey,
            EffectiveModifiers = _config.HotkeyModifiers,
            EffectiveKey = _config.HotkeyKey,
            CategoryFolders = _config.Categories.ToDictionary(c => c.Id, c => c.FolderName, StringComparer.Ordinal)
        };
    }

    private void HandleRefreshAllIcons()
    {
        IconHelper.ClearCache();
        foreach (var win in _boxWindows)
            win.RefreshItems();
        DesktopIconService.RefreshDesktopShell();
        _trayIcon?.ShowBalloonTip(2000, "DeskBox", "已刷新收纳框与桌面图标缓存。");
    }

    private void HandleRestoreAllToDesktop()
    {
        int itemCount = _organizer.CountOrganizedItems();
        var dialog = new RestoreConfirmDialog(
            itemCount,
            DesktopIconService.AreSystemIconsHidden(),
            IsStartupEnabled());

        if (dialog.ShowDialog() != true)
            return;

        // Stop watching BEFORE moving files back to desktop to prevent re-organizing!
        _config.AutoWatch = false;
        SaveConfig();
        _organizer.StopWatching();

        int restored = _organizer.RestoreAllToDesktop(out int skippedCount);

        if (dialog.RestoreSystemIcons)
            DesktopIconService.SetSystemIconsHidden(false);

        if (dialog.DisableStartup)
            SetStartupEnabled(false);

        SetBoxesVisibility(false);

        string summary = skippedCount > 0
            ? $"已将 {restored} 个文件还原至桌面，另有 {skippedCount} 个文件因正在被占用而跳过。"
            : $"已停用自动整理，并将 {restored} 个文件全部还原至桌面。";

        if (dialog.ExitAfterRestore)
        {
            System.Windows.MessageBox.Show(summary, "DeskBox 还原完成", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
        }
        else if (skippedCount > 0)
        {
            System.Windows.MessageBox.Show(summary, "DeskBox 还原完成", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else
        {
            _trayIcon?.ShowBalloonTip(3000, "DeskBox 还原完成", summary);
        }
    }

    private static void SyncStartupPathIfEnabled()
    {
        try
        {
            if (!IsStartupEnabled())
                return;

            var exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
                return;

            string expectedValue = $"\"{exePath}\"";
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegistryKey, true);
            if (key == null) return;

            var currentVal = key.GetValue(AppName) as string;
            if (!string.Equals(currentVal, expectedValue, StringComparison.OrdinalIgnoreCase))
            {
                key.SetValue(AppName, expectedValue);
                LogService.Info($"Updated startup registry path to '{expectedValue}'.");
            }
        }
        catch (Exception ex)
        {
            LogService.Warn("SyncStartupPathIfEnabled failed", ex);
        }
    }

    private void HandleToggleSystemIcons()
    {
        if (DesktopIconService.ToggleSystemIcons(out bool nowHidden))
        {
            _trayIcon?.ShowBalloonTip(
                2000,
                "DeskBox",
                nowHidden ? "已隐藏桌面系统图标（此电脑/回收站等）。" : "已恢复显示桌面系统图标。");
        }
        else
        {
            _trayIcon?.ShowBalloonTip(
                2500,
                "DeskBox",
                "切换桌面系统图标失败，请查看诊断日志。");
        }
    }

    private void HandleUndoLastBatch()
    {
        bool wasAutoWatch = _config.AutoWatch;
        if (wasAutoWatch)
        {
            _config.AutoWatch = false;
            SaveConfig();
            _organizer.StopWatching();
        }

        int restored = _organizer.UndoLastBatch();

        if (wasAutoWatch)
            _organizer.StartWatching();

        if (restored > 0 && wasAutoWatch)
        {
            _trayIcon?.ShowBalloonTip(
                3000,
                "DeskBox 已撤回",
                $"已恢复 {restored} 个文件到原位置（已暂停自动整理以免重复移动）。");
        }
        else
        {
            _trayIcon?.ShowBalloonTip(
                2000,
                "DeskBox",
                restored > 0 ? $"已恢复 {restored} 个文件。" : "没有可撤回的整理记录。");
        }
    }

    private void ReloadConfiguration()
    {
        _organizer.CategoriesUpdated -= OnCategoriesUpdated;
        _organizer.Dispose();

        _config = _configService.Load();
        _organizer = new OrganizerService(_configService, _config);
        _organizer.CategoriesUpdated += OnCategoriesUpdated;
        _organizer.StartWatching();

        CreateBoxWindows();

        if (_gameModeMonitor?.IsHibernating == true)
        {
            _organizer.SetHibernating(true);
            foreach (var win in _boxWindows)
                win.SetHibernating(true);
        }
    }

    private static void OpenPathSafe(string path, bool createDir)
    {
        try
        {
            if (createDir)
                Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            LogService.Warn($"OpenPathSafe failed for '{path}'", ex);
            System.Windows.MessageBox.Show($"无法打开 \"{path}\"：{ex.Message}", "DeskBox", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ToggleBoxesVisibility()
    {
        SetBoxesVisibility(!_config.BoxesVisible);
    }

    private void SetBoxesVisibility(bool visible)
    {
        int ver = ++_globalVisibilityVersion;
        _config.BoxesVisible = visible;
        SaveConfig();

        if (visible)
        {
            foreach (var win in _boxWindows)
                win.AnimateShow();
            return;
        }

        HideBoxesWithMemoryTrim(ver);
    }

    private void HideBoxesWithMemoryTrim(int visibilityVersion)
    {
        if (_boxWindows.Count == 0)
            return;

        int remaining = _boxWindows.Count;
        foreach (var win in _boxWindows)
        {
            win.AnimateHide(() =>
            {
                if (visibilityVersion != _globalVisibilityVersion)
                    return;
                if (Interlocked.Decrement(ref remaining) == 0)
                {
                    IconHelper.ClearCache();
                    _ = Task.Delay(300).ContinueWith(_ => TrimWorkingSetMemory(), TaskScheduler.Default);
                }
            });
        }
    }

    private static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegistryKey, false);
            return key?.GetValue(AppName) != null;
        }
        catch (Exception ex)
        {
            LogService.Warn("IsStartupEnabled registry read failed", ex);
            return false;
        }
    }

    private static void SetStartupEnabled(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegistryKey, true);
            if (key == null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath))
                    key.SetValue(AppName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(AppName, false);
            }
        }
        catch (Exception ex)
        {
            LogService.Warn($"SetStartupEnabled({enable}) failed", ex);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LogService.Info("DeskBox exiting...");
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _displayChangeDebounceTimer?.Stop();

        if (_gameModeMonitor != null)
        {
            _gameModeMonitor.HibernationChanged -= OnGameModeHibernationChanged;
            _gameModeMonitor.Dispose();
            _gameModeMonitor = null;
        }

        if (_hotkeySource != null)
        {
            UnregisterCurrentHotkey();
            _hotkeySource.Dispose();
        }
        _settingsWindow?.Close();
        _updateWindow?.Close();
        _organizer?.Dispose();
        _trayIcon?.Dispose();
        if (_ownsMutex)
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
