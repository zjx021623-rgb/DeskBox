using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskBox.Services;

/// <summary>
/// Lightweight fullscreen / game mode monitor powered by SHQueryUserNotificationState.
/// Polls every 3 seconds without enumerating windows, notifying subscribers when entering
/// or exiting fullscreen/D3D/presentation states so DeskBox can hibernate cleanly.
/// </summary>
public sealed class GameModeMonitor : IDisposable
{
    private const int PollIntervalMs = 3000;

    private enum QUERY_USER_NOTIFICATION_STATE
    {
        QUNS_NOT_PRESENT = 1,
        QUNS_BUSY = 2,
        QUNS_RUNNING_D3D_FULL_SCREEN = 3,
        QUNS_PRESENTATION_MODE = 4,
        QUNS_ACCEPTS_NOTIFICATIONS = 5,
        QUNS_QUIET_TIME = 6,
        QUNS_APP = 7
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE pquns);

    private readonly Timer _pollTimer;
    private readonly object _stateLock = new();
    private volatile bool _isHibernating;
    private volatile bool _disposed;

    public bool IsHibernating => _isHibernating;

    public event Action<bool>? HibernationChanged;

    public GameModeMonitor()
    {
        _pollTimer = new Timer(PollCallback, null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        if (_disposed) return;
        _pollTimer.Change(PollIntervalMs, PollIntervalMs);
    }

    public void Stop()
    {
        if (_disposed) return;
        _pollTimer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    private void PollCallback(object? state)
    {
        if (_disposed) return;

        bool shouldHibernate;
        try
        {
            int hr = SHQueryUserNotificationState(out var quns);
            if (hr != 0)
                return;

            shouldHibernate = quns is QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY
                or QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                or QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;
        }
        catch (Exception ex)
        {
            LogService.Warn("GameModeMonitor SHQueryUserNotificationState failed", ex);
            return;
        }

        bool changed = false;
        lock (_stateLock)
        {
            if (_disposed) return;
            if (shouldHibernate != _isHibernating)
            {
                _isHibernating = shouldHibernate;
                changed = true;
            }
        }

        if (changed)
        {
            LogService.Info(shouldHibernate
                ? "GameModeMonitor: entered fullscreen/game hibernation mode."
                : "GameModeMonitor: exited fullscreen/game hibernation mode.");

            try
            {
                HibernationChanged?.Invoke(shouldHibernate);
            }
            catch (Exception ex)
            {
                LogService.Warn("GameModeMonitor HibernationChanged subscriber failed", ex);
            }
        }
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _pollTimer.Change(Timeout.Infinite, Timeout.Infinite);
        _pollTimer.Dispose();
    }
}
