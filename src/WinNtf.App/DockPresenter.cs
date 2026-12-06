using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using WinNtf.Core;
using WinNtf.Core.Docking;
using WinNtf.Core.Positioning;
using WinNtf.Server;

namespace WinNtf.App;

/// <summary>
/// Owns the Floating Dock lifecycle: the <see cref="DockStateStore"/>, the single
/// <see cref="DockWindow"/>, transition timing, edge-snap persistence and fullscreen yielding.
/// Receives server traffic from any thread and marshals rendering onto the WPF dispatcher.
/// </summary>
public sealed class DockPresenter : INotificationSink, IDisposable
{
    private readonly DockStateStore _store;
    private readonly AppConfigStore _configStore;
    private readonly DockWindow _window;
    private readonly DispatcherTimer _transitionTimer;
    private readonly DispatcherTimer _fullscreenTimer;
    private readonly Dispatcher _dispatcher;
    private AppConfig _config;
    private DockAnchor _anchor;
    private bool _fullscreenSuppressed;
    private int _renderScheduled;
    private bool _disposed;

    public DockPresenter(AppConfig config, AppConfigStore configStore)
    {
        _config = config;
        _configStore = configStore;
        _dispatcher = System.Windows.Application.Current.Dispatcher;
        _store = new DockStateStore(config, new SystemClock());
        _anchor = config.DockAnchor ?? InitialAnchorFromDefaultPosition(config);

        _window = new DockWindow();
        _window.Clicked += OnWindowClicked;
        _window.DragFinished += OnWindowDragFinished;
        _window.LayoutInvalidated += ApplyCurrentSnapshot;

        _transitionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _transitionTimer.Tick += (_, _) =>
        {
            _store.Tick();
            ApplyCurrentSnapshot();
        };

        _fullscreenTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _fullscreenTimer.Tick += (_, _) => PollFullscreen();
        _fullscreenTimer.Start();
        PollFullscreen();
        ApplyCurrentSnapshot();

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public Task ShowAsync(NormalizedNotification notification, CancellationToken cancellationToken)
    {
        _store.RecordNotification(notification);
        ScheduleApplySnapshot();
        return Task.CompletedTask;
    }

    public Task ReportStateAsync(StateReportRequest state, CancellationToken cancellationToken)
    {
        try
        {
            _store.RecordState(state);
        }
        catch (NotificationValidationException)
        {
            // The server validates /state before dispatch; nothing to show for invalid input.
        }

        ScheduleApplySnapshot();
        return Task.CompletedTask;
    }

    /// <summary>Tray action: clears every tracked session and row; the dock falls back to the EdgeBar.</summary>
    public void DismissAll()
    {
        _store.DismissAll();
        ScheduleApplySnapshot();
    }

    private void OnWindowClicked()
    {
        _store.ToggleEdgeBar();
        ApplyCurrentSnapshot();
    }

    private void OnWindowDragFinished(NativeMethods.RECT rect)
    {
        var monitors = NativeMethods.GetMonitorWorkAreas();
        if (monitors.Count > 0)
        {
            var snap = DockPositionCalculator.SnapToNearestEdge(rect.Left, rect.Top, rect.Width, rect.Height, monitors);
            _anchor = snap.Anchor;
            // `with` keeps every other configured field (port, repoOverrides, timings) untouched.
            _config = _config with { DockAnchor = snap.Anchor };
            try
            {
                _configStore.Save(_config);
            }
            catch (Exception)
            {
                // A failed config write must not take the dock down; the in-memory anchor still applies.
            }

            _store.UpdateConfig(_config);
            _window.AnimateNextPlacement();
        }

        ApplyCurrentSnapshot();
    }

    private void ApplyCurrentSnapshot()
    {
        if (_disposed)
        {
            return;
        }

        var snapshot = _store.GetSnapshot();
        ScheduleTransition(snapshot.NextTransitionAtUtc);
        if (_fullscreenSuppressed)
        {
            _window.CancelInteractionAndHide();
            return;
        }

        if (_window.IsInteracting)
        {
            // A drag owns the window position; the final apply happens when it ends.
            return;
        }

        _window.ApplySnapshot(snapshot, _anchor);

        try
        {
            var dumpDir = Environment.GetEnvironmentVariable("WIN_NTF_DUMP_VISUAL_DIR");
            if (!string.IsNullOrWhiteSpace(dumpDir) && Directory.Exists(dumpDir))
            {
                _window.SaveVisualPng(Path.Combine(dumpDir, $"dock-{snapshot.Mode.ToString().ToLowerInvariant()}.png"));
            }
        }
        catch (Exception)
        {
            // Visual dumps are optional and must not interfere with normal operation.
        }
    }

    private void ScheduleTransition(DateTimeOffset? nextTransitionUtc)
    {
        if (nextTransitionUtc is null)
        {
            _transitionTimer.Stop();
            return;
        }

        var delay = nextTransitionUtc.Value - DateTimeOffset.UtcNow;
        _transitionTimer.Interval = delay <= TimeSpan.Zero
            ? TimeSpan.FromMilliseconds(15)
            : delay + TimeSpan.FromMilliseconds(50);
        if (!_transitionTimer.IsEnabled)
        {
            _transitionTimer.Start();
        }
    }

    private void PollFullscreen()
    {
        var suppressed = NativeMethods.IsFullscreenBusy();
        if (suppressed == _fullscreenSuppressed)
        {
            return;
        }

        _fullscreenSuppressed = suppressed;
        ApplyCurrentSnapshot();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => ScheduleApplySnapshot();

    private void ScheduleApplySnapshot()
    {
        if (_disposed)
        {
            return;
        }

        if (Interlocked.Exchange(ref _renderScheduled, 1) == 0)
        {
            _dispatcher.BeginInvoke(DrainScheduledApplySnapshot);
        }
    }

    private void DrainScheduledApplySnapshot()
    {
        Interlocked.Exchange(ref _renderScheduled, 0);
        ApplyCurrentSnapshot();
    }

    private static DockAnchor InitialAnchorFromDefaultPosition(AppConfig config)
    {
        var monitors = NativeMethods.GetMonitorWorkAreas();
        var primary = monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors.FirstOrDefault()
            ?? new MonitorWorkArea("primary", 0, 0, 1920, 1040, true);
        return DockPositionCalculator.AnchorFromDefaultPosition(config.DefaultPosition, primary);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _transitionTimer.Stop();
        _fullscreenTimer.Stop();
        _window.Close();
    }
}
