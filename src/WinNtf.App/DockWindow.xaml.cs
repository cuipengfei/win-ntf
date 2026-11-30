using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Color = System.Windows.Media.Color;
using Size = System.Windows.Size;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;
using Brushes = System.Windows.Media.Brushes;
using Ellipse = System.Windows.Shapes.Ellipse;
using Microsoft.Win32;
using WinNtf.Core;
using WinNtf.Core.Docking;
using WinNtf.Core.Positioning;

namespace WinNtf.App;

/// <summary>
/// The single self-drawn Floating Dock window (zero focus, per Ticket 03 verified config B).
/// Rendering rebuilds the whole visual tree from a <see cref="DockSnapshot"/>; placement is
/// always physical-pixel <c>SetWindowPos</c> so the window never steals activation.
/// </summary>
public partial class DockWindow : Window
{
    private const double DotSize = 8;
    private const double UnknownDotSize = 4.5;
    private const double HollowDotSize = 9;
    private const double DotHollowStroke = 1.5;
    private const double ShadowMargin = 12;
    private const double ShadowExtraBottom = 2;
    private static readonly TimeSpan DragPollInterval = TimeSpan.FromMilliseconds(16);

    private IntPtr _hwnd;
    private DockSnapshot? _snapshot;
    private readonly ScrollViewer _scrollViewer = new() { Focusable = false, CanContentScroll = false };
    private DockAnchor _anchor = null!;
    private bool _darkTheme;
    private readonly DispatcherTimer _dragTimer;
    private NativeMethods.POINT _pressCursor;
    private NativeMethods.RECT _pressRect;
    private double _dragThreshold;
    private bool _isDragging;

    /// <summary>Raised for a press+release without crossing the drag threshold (collapse/restore).</summary>
    public event Action? Clicked;

    /// <summary>Raised when a drag ends; carries the final physical window rect for edge snapping.</summary>
    internal event Action<NativeMethods.RECT>? DragFinished;

    /// <summary>Raised when DPI or system theme changed and the current snapshot needs re-rendering.</summary>
    public event Action? LayoutInvalidated;

    public bool IsInteracting => _dragTimer.IsEnabled;

    /// <summary>Fullscreen yield outranks drag protection.</summary>
    public void CancelInteractionAndHide()
    {
        _dragTimer.Stop();
        _isDragging = false;
        if (IsVisible) { Hide(); }
    }

    public DockWindow()
    {
        InitializeComponent();
        // shortcut: first Show() would flash at (0,0); park off-screen until SetWindowPos places the dock.
        Left = -32000;
        Top = -32000;
        _darkTheme = IsSystemDarkTheme();
        PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        _dragTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = DragPollInterval };
        _dragTimer.Tick += OnDragTimerTick;
        _scrollViewer.PreviewMouseWheel += (_, e) =>
        {
            if (DockPositionCalculator.OrientationFor(_anchor.Edge) == DockOrientation.Horizontal)
            {
                _scrollViewer.ScrollToHorizontalOffset(_scrollViewer.HorizontalOffset - e.Delta);
                e.Handled = true;
            }
        };
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Closed += (_, _) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    public void ApplySnapshot(DockSnapshot snapshot, DockAnchor anchor)
    {
        _snapshot = snapshot;
        _anchor = anchor;

        if (!IsVisible)
        {
            // Content is (re)built before the first Show so nothing renders at the parking position.
            Show();
        }

        RebuildAndPlace();
    }

    /// <summary>Renders the current content at the window's DPI and saves it as a PNG.</summary>
    public void SaveVisualPng(string path)
    {
        VerifyAccess();
        if (Content is not UIElement content)
        {
            throw new InvalidOperationException("The window has no visual content to render.");
        }

        UpdateLayout();
        var size = content.RenderSize;
        if (size.Width <= 0 || size.Height <= 0)
        {
            throw new InvalidOperationException("The window content has no rendered size.");
        }

        var width = Math.Max(1, (int)Math.Ceiling(ActualWidth > 0 ? ActualWidth : size.Width));
        var height = Math.Max(1, (int)Math.Ceiling(ActualHeight > 0 ? ActualHeight : size.Height));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(path);
        encoder.Save(stream);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.SetToolWindowNoActivate(_hwnd);
        if (HwndSource.FromHwnd(_hwnd) is { } source)
        {
            source.AddHook(WndProc);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            // Never activate on click; the dock stays out of the foreground chain.
            handled = true;
            return (IntPtr)NativeMethods.MA_NOACTIVATE;
        }

        if (msg == NativeMethods.WM_WINDOWPOSCHANGING)
        {
            // WPF's HwndTarget.OnDpiChanged moves the window without SWP_NOACTIVATE.
            var pos = Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(lParam);
            if ((pos.Flags & NativeMethods.SWP_NOACTIVATE) == 0)
            {
                pos.Flags |= NativeMethods.SWP_NOACTIVATE;
                Marshal.StructureToPtr(pos, lParam, false);
            }

            return IntPtr.Zero;
        }

        if (msg == NativeMethods.WM_DPICHANGED)
        {
            // WPF performs its own DPI update (including the suggested-RECT move) after this message, so re-place only once that has settled.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => LayoutInvalidated?.Invoke());
        }

        return IntPtr.Zero;
    }

    private void RebuildAndPlace()
    {
        if (_snapshot is not { } snapshot || _hwnd == IntPtr.Zero)
        {
            return;
        }

        var monitors = NativeMethods.GetMonitorWorkAreas();
        if (monitors.Count == 0)
        {
            return;
        }

        var scale = NativeMethods.DpiScale(_hwnd);
        int physicalWidth;
        int physicalHeight;
        if (snapshot.Mode == DockMode.EdgeBar)
        {
            var verticalEdge = _anchor.Edge is DockEdge.Left or DockEdge.Right;
            Content = BuildEdgeBar(scale);
            physicalWidth = verticalEdge ? NativeMethods.EdgeBarThicknessPx : NativeMethods.EdgeBarLengthPx;
            physicalHeight = verticalEdge ? NativeMethods.EdgeBarLengthPx : NativeMethods.EdgeBarThicknessPx;
        }
        else
        {
            var expanded = snapshot.Mode == DockMode.Expanded;
            var vertical = DockPositionCalculator.OrientationFor(_anchor.Edge) == DockOrientation.Vertical;
            var monitorTarget = TargetMonitor(monitors);
            var availableSize = new Size(
                Math.Max(1, monitorTarget.Width / scale - (2 * ShadowMargin + 24)),
                Math.Max(1, monitorTarget.Height / scale - (2 * ShadowMargin + ShadowExtraBottom + 24)));
            var root = new Grid { Margin = new Thickness(ShadowMargin, ShadowMargin, ShadowMargin, ShadowMargin + ShadowExtraBottom) };
            root.Children.Add(BuildCapsule(snapshot, expanded, vertical, availableSize));
            root.Measure(new Size(monitorTarget.Width / scale, monitorTarget.Height / scale));
            Content = root;
            physicalWidth = (int)Math.Ceiling(root.DesiredSize.Width * scale);
            physicalHeight = (int)Math.Ceiling(root.DesiredSize.Height * scale);
        }

        var placement = DockPositionCalculator.PlaceForAnchor(
            _anchor,
            physicalWidth,
            physicalHeight,
            monitors,
            marginPx: 12,
            flushToEdge: snapshot.Mode == DockMode.EdgeBar);
        NativeMethods.MoveAndSizeWindow(_hwnd, placement.Left, placement.Top, placement.Width, placement.Height);
    }

    private MonitorWorkArea TargetMonitor(IReadOnlyList<MonitorWorkArea> monitors)
    {
        foreach (var monitor in monitors)
        {
            if (string.Equals(monitor.MonitorId, _anchor.MonitorId, StringComparison.OrdinalIgnoreCase))
            {
                return monitor;
            }
        }

        foreach (var monitor in monitors)
        {
            if (monitor.IsPrimary)
            {
                return monitor;
            }
        }

        return monitors[0];
    }

    // --- visuals ---------------------------------------------------------------

    private Border BuildCapsule(DockSnapshot snapshot, bool expanded, bool vertical, Size availableSize)
    {
        var capsule = new Border
        {
            MaxWidth = availableSize.Width,
            MaxHeight = availableSize.Height,
            Background = new SolidColorBrush(CapsuleBackground),
            BorderBrush = new SolidColorBrush(CapsuleBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(vertical ? 27 : expanded ? 20 : 19),
            Padding = vertical
                ? (expanded ? new Thickness(10, 12, 10, 12) : new Thickness(8, 8, 8, 8))
                : (expanded ? new Thickness(14, 15, 14, 12) : new Thickness(10, 10, 10, 10)),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                Opacity = _darkTheme ? 0.3 : 0.15,
                BlurRadius = 24,
                ShadowDepth = 3,
                Direction = 270
            }
        };

        var panel = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal };
        var gap = vertical ? (expanded ? 8.0 : 5.0) : (expanded ? 10.0 : 6.0);

        foreach (var row in snapshot.Rows)
        {
            panel.Children.Add(BuildRow(row, expanded, vertical));
        }

        if (snapshot.Rows.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "暂无会话",
                Foreground = new SolidColorBrush(InkColor),
                FontSize = 11
            });
        }

        for (var i = 0; i < panel.Children.Count - 1; i++)
        {
            if (panel.Children[i] is FrameworkElement child)
            {
                child.Margin = new Thickness(0, 0, vertical ? 0 : gap, vertical ? gap : 0);
            }
        }

        var scrollViewer = _scrollViewer;
        if (scrollViewer.Parent is Border previous)
        {
            previous.Child = null;
        }

        scrollViewer.Content = panel;
        scrollViewer.VerticalScrollBarVisibility = vertical ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        scrollViewer.HorizontalScrollBarVisibility = vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        capsule.Child = scrollViewer;
        return capsule;
    }

    private FrameworkElement BuildRow(AgentRowSnapshot row, bool expanded, bool vertical)
    {
        var name = new TextBlock
        {
            Text = row.DisplayName,
            FontSize = expanded ? 11 : 10,
            Foreground = new SolidColorBrush(InkColor),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = vertical ? 96 : 72,
            TextAlignment = TextAlignment.Left
        };

        var dot = BuildDot(row.State);
        dot.VerticalAlignment = VerticalAlignment.Center;
        dot.Margin = new Thickness(0, 0, 6, 0);
        var item = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        item.Children.Add(dot);
        item.Children.Add(name);

        // Same-named repos stay distinguishable via the session id in the tooltip.
        item.ToolTip = row.SessionId is { } sessionId ? $"{row.DisplayName} — {sessionId}" : row.DisplayName;
        return item;
    }

    private Ellipse BuildDot(AgentSessionState state)
    {
        var brush = new SolidColorBrush(StatusColor(state));
        if (state is AgentSessionState.Idle or AgentSessionState.Done)
        {
            // Settled sessions (idle and done) render as hollow green rings.
            return new Ellipse
            {
                Width = HollowDotSize,
                Height = HollowDotSize,
                Stroke = brush,
                StrokeThickness = DotHollowStroke,
                Fill = Brushes.Transparent
            };
        }

        var size = state == AgentSessionState.Unknown ? UnknownDotSize : DotSize;
        return new Ellipse { Width = size, Height = size, Fill = brush };
    }

    private Border BuildEdgeBar(double scale)
    {
        // 6x30 / 30x6 physical pixels; keep the 3px corner radius physical-exact across DPIs.
        return new Border
        {
            CornerRadius = new CornerRadius(3.0 / scale),
            Background = new SolidColorBrush(AccentColor) { Opacity = 0.6 }
        };
    }

    // --- zero-focus drag via polling (DragMove is forbidden for this window) ---

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        for (var node = e.OriginalSource as DependencyObject; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is System.Windows.Controls.Primitives.ScrollBar)
            {
                return;
            }
        }

        if (_hwnd == IntPtr.Zero
            || !NativeMethods.GetCursor(out _pressCursor)
            || !NativeMethods.GetRect(_hwnd, out _pressRect))
        {
            return;
        }

        var scale = NativeMethods.DpiScale(_hwnd);
        _dragThreshold = Math.Max(
            5.0,
            Math.Max(SystemParameters.MinimumHorizontalDragDistance, SystemParameters.MinimumVerticalDragDistance)) * scale;
        _isDragging = false;
        _dragTimer.Start();
    }

    private void OnDragTimerTick(object? sender, EventArgs e)
    {
        if (!NativeMethods.IsLeftButtonDown)
        {
            _dragTimer.Stop();
            if (_isDragging)
            {
                _isDragging = false;
                DragFinished?.Invoke(NativeMethods.GetRect(_hwnd, out var finalRect) && finalRect.Width > 0 ? finalRect : _pressRect);
            }
            else
            {
                Clicked?.Invoke();
            }

            return;
        }

        if (!NativeMethods.GetCursor(out var cursor))
        {
            return;
        }

        var dx = cursor.X - _pressCursor.X;
        var dy = cursor.Y - _pressCursor.Y;
        if (!_isDragging && (Math.Abs(dx) > _dragThreshold || Math.Abs(dy) > _dragThreshold))
        {
            _isDragging = true;
        }

        if (_isDragging)
        {
            NativeMethods.MoveWindow(_hwnd, _pressRect.Left + dx, _pressRect.Top + dy);
        }
    }

    // --- theme -----------------------------------------------------------------

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        var dark = IsSystemDarkTheme();
        if (dark == _darkTheme)
        {
            return;
        }

        _darkTheme = dark;
        LayoutInvalidated?.Invoke();
    }

    private static bool IsSystemDarkTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
    }

    private Color InkColor => _darkTheme ? FromHex(0xE4E9E6) : FromHex(0x252727);

    private Color AccentColor => _darkTheme ? FromHex(0xA2C4BC) : FromHex(0x356C71);

    private Color CapsuleBackground
    {
        get
        {
            var color = _darkTheme ? FromHex(0x262B34) : FromHex(0xFAFBFD);
            return Color.FromArgb(_darkTheme ? (byte)209 : (byte)194, color.R, color.G, color.B);
        }
    }

    private Color CapsuleBorder => _darkTheme
        ? Color.FromArgb(38, 255, 255, 255)
        : Color.FromArgb(204, 255, 255, 255);

    /// <summary>Dot colors from herdr v0.9.5 src/app/state.rs Palette::gruvbox/gruvbox_light.</summary>
    private Color StatusColor(AgentSessionState state) => state switch
    {
        AgentSessionState.Working => _darkTheme ? FromHex(0xFABD2F) : FromHex(0xB57614),
        AgentSessionState.Blocked or AgentSessionState.Error => _darkTheme ? FromHex(0xFB4934) : FromHex(0x9D0006),
        AgentSessionState.Idle or AgentSessionState.Done => _darkTheme ? FromHex(0xB8BB26) : FromHex(0x79740E),
        _ => _darkTheme ? FromHex(0x928374) : FromHex(0x928374)
    };

    private static Color FromHex(int rgb) =>
        Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
