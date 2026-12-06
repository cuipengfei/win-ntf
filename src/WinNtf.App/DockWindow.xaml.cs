using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WinNtf.Core;
using WinNtf.Core.Docking;
using WinNtf.Core.Positioning;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Ellipse = System.Windows.Shapes.Ellipse;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using ScrollBar = System.Windows.Controls.Primitives.ScrollBar;
using Size = System.Windows.Size;
using ToolTip = System.Windows.Controls.ToolTip;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace WinNtf.App;

/// <summary>
/// The single self-drawn Floating Dock window (zero focus, per Ticket 03 verified config B).
/// Placement is always physical-pixel <c>SetWindowPos</c> so the window never steals activation.
/// </summary>
public partial class DockWindow : Window
{
    private const double DotSize = 8;
    private const double DotSlotSize = 9;
    private const double WorkingHaloSize = 14;
    private const double UnknownDotSize = 4.5;
    private const double HollowDotSize = 9;
    private const double DotHollowStroke = 1.5;
    private const double ShadowMargin = 16;
    private const double ShadowExtraBottom = 6;
    private const double WorkingDotCycleMs = 2200.0;
    private const double SnapDurationMs = 200.0;
    private static readonly TimeSpan DragPollInterval = TimeSpan.FromMilliseconds(16);
    private static readonly FontFamily DockFontFamily = new("Segoe UI Variable Text, Segoe UI");

    private static readonly Color[] RainbowDark =
    [
        FromHex(0xF7A8C4),
        FromHex(0xFBD38D),
        FromHex(0x9AE6B4),
        FromHex(0x90CDF4),
        FromHex(0xC4B5FD)
    ];

    private static readonly Color[] RainbowLight =
    [
        FromHex(0xC84B7A),
        FromHex(0xC97A16),
        FromHex(0x2E8B57),
        FromHex(0x2B74B9),
        FromHex(0x7654B8)
    ];

    private readonly record struct WorkingDotTarget(Ellipse Core, Ellipse Halo, ScaleTransform HaloScale);

    private readonly record struct WaveCharTarget(
        SolidColorBrush Brush,
        ScaleTransform Scale,
        TranslateTransform Translate,
        int Index,
        int Count);

    private IntPtr _hwnd;
    private DockSnapshot? _snapshot;
    private DockMode? _lastRenderedMode;
    private readonly ScrollViewer _scrollViewer = new() { Focusable = false, CanContentScroll = false };
    private DockAnchor _anchor = null!;
    private bool _darkTheme;
    private readonly DispatcherTimer _dragTimer;
    private readonly DispatcherTimer _snapTimer;
    private bool _renderingHooked;
    private readonly Stopwatch _motionClock = Stopwatch.StartNew();
    private readonly List<WorkingDotTarget> _workingDots = [];
    private readonly List<WaveCharTarget> _waveChars = [];
    private Border? _workingEdgeBar;
    private bool _edgeBarHovered;
    private NativeMethods.POINT _pressCursor;
    private NativeMethods.RECT _pressRect;
    private double _dragThreshold;
    private bool _isDragging;
    private bool _animateNextPlacement;
    private NativeMethods.RECT _snapFromRect;
    private DockPlacement? _snapToPlacement;
    private double _snapStartMs;

    /// <summary>Raised for a press+release without crossing the drag threshold (collapse/restore).</summary>
    public event Action? Clicked;

    /// <summary>Raised when a drag ends; carries the final physical window rect for edge snapping.</summary>
    internal event Action<NativeMethods.RECT>? DragFinished;

    /// <summary>Raised when DPI or system theme changed and the current snapshot needs re-rendering.</summary>
    public event Action? LayoutInvalidated;

    public bool IsInteracting => _dragTimer.IsEnabled;

    public void AnimateNextPlacement() => _animateNextPlacement = true;

    /// <summary>Fullscreen yield outranks drag protection.</summary>
    public void CancelInteractionAndHide()
    {
        _dragTimer.Stop();
        _snapTimer.Stop();
        SetRenderingHook(false);
        _isDragging = false;
        _animateNextPlacement = false;
        if (IsVisible) { Hide(); }
    }

    public DockWindow()
    {
        InitializeComponent();
        // shortcut: first Show() would flash at (0,0); park off-screen until SetWindowPos places the dock.
        Left = -32000;
        Top = -32000;
        _darkTheme = IsSystemDarkTheme();
        UpdateThemeResources();

        if (Resources["MacScrollBarStyle"] is Style scrollBarStyle)
        {
            _scrollViewer.Resources[typeof(ScrollBar)] = scrollBarStyle;
        }

        PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        _dragTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = DragPollInterval };
        _dragTimer.Tick += OnDragTimerTick;

        _snapTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = DragPollInterval };
        _snapTimer.Tick += OnSnapTimerTick;

        _scrollViewer.PreviewMouseWheel += (_, e) =>
        {
            if (DockPositionCalculator.OrientationFor(_anchor.Edge) == DockOrientation.Horizontal)
            {
                _scrollViewer.ScrollToHorizontalOffset(_scrollViewer.HorizontalOffset - e.Delta);
                e.Handled = true;
            }
        };

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Closed += (_, _) =>
        {
            _dragTimer.Stop();
            _snapTimer.Stop();
            SetRenderingHook(false);
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        };
    }

    public void ApplySnapshot(DockSnapshot snapshot, DockAnchor anchor)
    {
        _snapshot = snapshot;
        _anchor = anchor;

        var wasVisible = IsVisible;
        if (!wasVisible)
        {
            // Content is (re)built before the first Show so nothing renders at the parking position.
            Show();
        }

        RebuildAndPlace(animateModeChange: wasVisible);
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

    private void RebuildAndPlace(bool animateModeChange)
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

        _workingDots.Clear();
        _waveChars.Clear();
        _workingEdgeBar = null;
        _edgeBarHovered = false;

        var scale = NativeMethods.DpiScale(_hwnd);
        var modeChanged = animateModeChange && _lastRenderedMode is { } previousMode && previousMode != snapshot.Mode;
        _lastRenderedMode = snapshot.Mode;

        int physicalWidth;
        int physicalHeight;
        UIElement newContent;

        if (snapshot.Mode == DockMode.EdgeBar)
        {
            var verticalEdge = _anchor.Edge is DockEdge.Left or DockEdge.Right;
            newContent = BuildEdgeBar(scale, snapshot);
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
            newContent = root;
            physicalWidth = (int)Math.Ceiling(root.DesiredSize.Width * scale);
            physicalHeight = (int)Math.Ceiling(root.DesiredSize.Height * scale);
        }

        Content = newContent;
        if (modeChanged)
        {
            ApplyModeTransition(newContent);
        }

        SyncMotionTimer();

        var placement = DockPositionCalculator.PlaceForAnchor(
            _anchor,
            physicalWidth,
            physicalHeight,
            monitors,
            marginPx: 12,
            flushToEdge: snapshot.Mode == DockMode.EdgeBar);

        if (_animateNextPlacement && NativeMethods.GetRect(_hwnd, out var currentRect) && currentRect.Width > 0)
        {
            _animateNextPlacement = false;
            StartSnapAnimation(currentRect, placement);
        }
        else
        {
            _animateNextPlacement = false;
            _snapTimer.Stop();
            NativeMethods.MoveAndSizeWindow(_hwnd, placement.Left, placement.Top, placement.Width, placement.Height);
        }
    }

    private void ApplyModeTransition(UIElement element)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(160));

        element.RenderTransformOrigin = new Point(0.5, 0.5);
        var scaleTransform = new ScaleTransform(0.94, 0.94);
        element.RenderTransform = scaleTransform;

        var fadeIn = new DoubleAnimation(0.25, 1.0, duration) { EasingFunction = ease };
        var scaleIn = new DoubleAnimation(0.94, 1.0, duration) { EasingFunction = ease };

        element.BeginAnimation(OpacityProperty, fadeIn);
        scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleIn);
        scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleIn);
    }

    private void StartSnapAnimation(NativeMethods.RECT fromRect, DockPlacement target)
    {
        _snapFromRect = fromRect;
        _snapToPlacement = target;
        _snapStartMs = _motionClock.Elapsed.TotalMilliseconds;
        _snapTimer.Start();
    }

    private void OnSnapTimerTick(object? sender, EventArgs e)
    {
        if (_hwnd == IntPtr.Zero || _snapToPlacement is not { } target)
        {
            _snapTimer.Stop();
            return;
        }

        var progress = (_motionClock.Elapsed.TotalMilliseconds - _snapStartMs) / SnapDurationMs;
        if (progress >= 1.0)
        {
            _snapTimer.Stop();
            NativeMethods.MoveAndSizeWindow(_hwnd, target.Left, target.Top, target.Width, target.Height);
            return;
        }

        var left = DockVisualModel.InterpolatePosition(_snapFromRect.Left, target.Left, progress);
        var top = DockVisualModel.InterpolatePosition(_snapFromRect.Top, target.Top, progress);
        NativeMethods.MoveAndSizeWindow(_hwnd, left, top, target.Width, target.Height);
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

    private FrameworkElement BuildCapsule(DockSnapshot snapshot, bool expanded, bool vertical, Size availableSize)
    {
        var cornerRadius = DockVisualModel.CapsuleCornerRadius(vertical, expanded, snapshot.Rows.Count);
        var innerRadius = Math.Max(0, cornerRadius - 1);

        // Keep DropShadowEffect on a sibling backdrop so per-frame dot/text animations
        // never trigger full-capsule shadow re-rasterization.
        var shadowBackdrop = new Border
        {
            Background = new SolidColorBrush(CapsuleBackground),
            CornerRadius = new CornerRadius(cornerRadius),
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                Opacity = _darkTheme ? 0.40 : 0.17,
                BlurRadius = _darkTheme ? 28 : 24,
                ShadowDepth = _darkTheme ? 6 : 5,
                Direction = 270
            }
        };

        // Outer glass border: 1px low-alpha dark outline for wallpaper separation.
        var outerShell = new Border
        {
            MaxWidth = availableSize.Width,
            MaxHeight = availableSize.Height,
            Background = new SolidColorBrush(CapsuleBackground),
            BorderBrush = new SolidColorBrush(CapsuleOuterBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(cornerRadius)
        };

        // Inner highlight rim + top specular sheen for macOS glass depth.
        var innerHighlight = new Border
        {
            CornerRadius = new CornerRadius(innerRadius),
            BorderThickness = new Thickness(1),
            BorderBrush = BuildInnerHighlightBorderBrush(),
            Background = BuildTopSheenBrush(),
            Padding = vertical
                ? (expanded ? new Thickness(10, 9, 10, 9) : new Thickness(8, 6, 8, 6))
                : (expanded ? new Thickness(13, 8, 13, 8) : new Thickness(10, 6, 10, 6))
        };

        var panel = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal };
        var gap = vertical ? (expanded ? 3.0 : 2.0) : (expanded ? 8.0 : 5.0);

        foreach (var row in snapshot.Rows)
        {
            panel.Children.Add(BuildRow(row, expanded, vertical));
        }

        if (snapshot.Rows.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "暂无会话",
                FontFamily = DockFontFamily,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(InkColor),
                Opacity = 0.72,
                FontSize = expanded ? 12 : 11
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
        innerHighlight.Child = scrollViewer;
        outerShell.Child = innerHighlight;

        var layered = new Grid
        {
            MaxWidth = availableSize.Width,
            MaxHeight = availableSize.Height
        };
        layered.Children.Add(shadowBackdrop);
        layered.Children.Add(outerShell);
        return layered;
    }

    private FrameworkElement BuildRow(AgentRowSnapshot row, bool expanded, bool vertical)
    {
        var dot = BuildDot(row.State);
        dot.VerticalAlignment = VerticalAlignment.Center;
        dot.Margin = new Thickness(0, 0, 7, 0);

        var label = row.State == AgentSessionState.Working
            ? BuildWorkingWaveLabel(row.DisplayName, expanded, vertical)
            : BuildStaticLabel(row.DisplayName, row.State, expanded, vertical);

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        content.Children.Add(dot);
        content.Children.Add(label);

        var rowBackground = new SolidColorBrush(Colors.Transparent);
        var container = new Border
        {
            Background = rowBackground,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 3, 6, 3),
            Margin = new Thickness(-3, 0, -3, 0),
            Child = content
        };

        var hoverColor = RowHoverColor;
        container.MouseEnter += (_, _) => rowBackground.Color = hoverColor;
        container.MouseLeave += (_, _) => rowBackground.Color = Colors.Transparent;

        // Same-named repos stay distinguishable via the session id in the tooltip.
        var tipText = row.SessionId is { } sessionId ? $"{row.DisplayName} — {sessionId}" : row.DisplayName;
        container.ToolTip = BuildGlassToolTip(tipText);
        return container;
    }

    private TextBlock BuildStaticLabel(string displayName, AgentSessionState state, bool expanded, bool vertical)
    {
        return new TextBlock
        {
            Text = displayName,
            FontFamily = DockFontFamily,
            FontWeight = FontWeights.Medium,
            FontSize = expanded ? 12 : 11,
            Foreground = new SolidColorBrush(InkColor),
            Opacity = DockVisualModel.RowTextOpacity(state),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = vertical ? 108 : 80,
            TextAlignment = TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private FrameworkElement BuildWorkingWaveLabel(string displayName, bool expanded, bool vertical)
    {
        var maxChars = vertical ? 14 : 10;
        var visibleText = displayName.Length > maxChars
            ? string.Concat(displayName.AsSpan(0, maxChars - 1), "…")
            : displayName;

        var panel = new WaveLabelPanel(displayName)
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = vertical ? 108 : 80,
            UseLayoutRounding = false,
            SnapsToDevicePixels = false
        };
        TextOptions.SetTextFormattingMode(panel, TextFormattingMode.Ideal);
        TextOptions.SetTextHintingMode(panel, TextHintingMode.Animated);

        var fontSize = expanded ? 12 : 11;
        var count = visibleText.Length;
        for (var i = 0; i < count; i++)
        {
            var brush = new SolidColorBrush(InkColor);
            var scale = new ScaleTransform(1.0, 1.0);
            var translate = new TranslateTransform(0.0, 0.0);
            var transformGroup = new TransformGroup();
            transformGroup.Children.Add(scale);
            transformGroup.Children.Add(translate);

            var ch = new TextBlock
            {
                Text = visibleText[i].ToString(),
                FontFamily = DockFontFamily,
                FontWeight = FontWeights.Medium,
                FontSize = fontSize,
                Foreground = brush,
                UseLayoutRounding = false,
                SnapsToDevicePixels = false,
                RenderTransformOrigin = new Point(0.5, 0.75),
                RenderTransform = transformGroup
            };
            TextOptions.SetTextFormattingMode(ch, TextFormattingMode.Ideal);
            TextOptions.SetTextHintingMode(ch, TextHintingMode.Animated);

            panel.Children.Add(ch);
            _waveChars.Add(new WaveCharTarget(brush, scale, translate, i, count));
        }

        return panel;
    }

    private FrameworkElement BuildDot(AgentSessionState state)
    {
        var color = StatusColor(state);
        var brush = new SolidColorBrush(color);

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

        if (state == AgentSessionState.Working)
        {
            var slot = new Grid
            {
                Width = DotSlotSize,
                Height = DotSlotSize,
                ClipToBounds = false,
                UseLayoutRounding = false,
                SnapsToDevicePixels = false
            };

            var haloBrush = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.5, 0.5),
                Center = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            haloBrush.GradientStops.Add(new GradientStop(Color.FromArgb(173, color.R, color.G, color.B), 0.0));
            haloBrush.GradientStops.Add(new GradientStop(Color.FromArgb(61, color.R, color.G, color.B), 0.50));
            haloBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 0.78));

            var haloScale = new ScaleTransform(1.0, 1.0);
            var halo = new Ellipse
            {
                Width = WorkingHaloSize,
                Height = WorkingHaloSize,
                Fill = haloBrush,
                Margin = new Thickness((DotSlotSize - WorkingHaloSize) / 2.0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = haloScale,
                IsHitTestVisible = false
            };

            var core = new Ellipse
            {
                Width = DotSize,
                Height = DotSize,
                Fill = brush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            slot.Children.Add(halo);
            slot.Children.Add(core);
            _workingDots.Add(new WorkingDotTarget(core, halo, haloScale));
            return slot;
        }

        var size = state == AgentSessionState.Unknown ? UnknownDotSize : DotSize;
        return new Ellipse { Width = size, Height = size, Fill = brush };
    }

    private Border BuildEdgeBar(double scale, DockSnapshot snapshot)
    {
        var status = DockVisualModel.ResolveEdgeBarStatus(snapshot.Rows);
        var barColor = status switch
        {
            EdgeBarStatus.Alert => StatusColor(AgentSessionState.Error),
            EdgeBarStatus.Working => StatusColor(AgentSessionState.Working),
            _ => AccentColor
        };

        var baseOpacity = status == EdgeBarStatus.Alert ? 0.90 : 0.65;

        // 6x30 / 30x6 physical pixels; keep the 3px corner radius physical-exact across DPIs.
        var bar = new Border
        {
            CornerRadius = new CornerRadius(3.0 / scale),
            Background = new SolidColorBrush(barColor),
            Opacity = baseOpacity
        };

        bar.MouseEnter += (_, _) =>
        {
            _edgeBarHovered = true;
            bar.Opacity = 0.96;
        };
        bar.MouseLeave += (_, _) =>
        {
            _edgeBarHovered = false;
            if (status != EdgeBarStatus.Working)
            {
                bar.Opacity = baseOpacity;
            }
        };

        if (status == EdgeBarStatus.Working)
        {
            _workingEdgeBar = bar;
        }

        return bar;
    }

    private ToolTip BuildGlassToolTip(string text)
    {
        var bubble = new Border
        {
            Background = new SolidColorBrush(CapsuleBackground),
            BorderBrush = new SolidColorBrush(CapsuleOuterBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 5, 9, 5),
            Child = new TextBlock
            {
                Text = text,
                FontFamily = DockFontFamily,
                FontWeight = FontWeights.Medium,
                FontSize = 11,
                Foreground = new SolidColorBrush(InkColor)
            },
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                Opacity = _darkTheme ? 0.36 : 0.16,
                BlurRadius = 14,
                ShadowDepth = 3,
                Direction = 270
            }
        };

        return new ToolTip
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HasDropShadow = false,
            Content = bubble
        };
    }

    // --- continuous clock animations (working dot + rainbow wave + edge bar) ---

    private void SyncMotionTimer()
    {
        var hasAnimatedTargets = _workingDots.Count > 0 || _waveChars.Count > 0 || _workingEdgeBar is not null;
        if (IsVisible && hasAnimatedTargets)
        {
            UpdateMotionFrame();
            SetRenderingHook(true);
        }
        else
        {
            SetRenderingHook(false);
        }
    }

    private void SetRenderingHook(bool enabled)
    {
        if (enabled == _renderingHooked)
        {
            return;
        }

        _renderingHooked = enabled;
        if (enabled)
        {
            CompositionTarget.Rendering += OnCompositionRendering;
        }
        else
        {
            CompositionTarget.Rendering -= OnCompositionRendering;
        }
    }

    private void OnCompositionRendering(object? sender, EventArgs e) => UpdateMotionFrame();

    private void UpdateMotionFrame()
    {
        var nowMs = _motionClock.Elapsed.TotalMilliseconds;

        // 2.2s smooth sine wave for tight working dot glow and working edge-bar breath.
        var dotWave = 0.5 - 0.5 * Math.Cos((nowMs % WorkingDotCycleMs) / WorkingDotCycleMs * 2.0 * Math.PI);
        if (_workingDots.Count > 0)
        {
            var coreOpacity = 0.74 + 0.26 * dotWave;
            var haloScale = 0.76 + 0.36 * dotWave;
            var haloOpacity = 0.20 + 0.60 * dotWave;

            for (var i = 0; i < _workingDots.Count; i++)
            {
                var target = _workingDots[i];
                target.Core.Opacity = coreOpacity;
                target.Halo.Opacity = haloOpacity;
                target.HaloScale.ScaleX = haloScale;
                target.HaloScale.ScaleY = haloScale;
            }
        }

        if (_workingEdgeBar is not null && !_edgeBarHovered)
        {
            _workingEdgeBar.Opacity = 0.52 + 0.43 * dotWave;
        }

        if (_waveChars.Count > 0)
        {
            var baseColor = InkColor;
            var baseAlpha = _darkTheme ? 0.80 : 0.82;
            var palette = _darkTheme ? RainbowDark : RainbowLight;

            for (var i = 0; i < _waveChars.Count; i++)
            {
                var target = _waveChars[i];
                var sample = DockVisualModel.SampleWorkingTextWave(nowMs, target.Index, target.Count);
                target.Scale.ScaleX = sample.Scale;
                target.Scale.ScaleY = sample.Scale;
                target.Translate.Y = sample.OffsetY;

                var rainbow = SamplePalette(palette, sample.RainbowPosition);
                var r = (byte)Math.Round(baseColor.R + (rainbow.R - baseColor.R) * sample.Weight);
                var g = (byte)Math.Round(baseColor.G + (rainbow.G - baseColor.G) * sample.Weight);
                var b = (byte)Math.Round(baseColor.B + (rainbow.B - baseColor.B) * sample.Weight);
                var a = (byte)Math.Round(255.0 * (baseAlpha + (1.0 - baseAlpha) * sample.Weight));
                target.Brush.Color = Color.FromArgb(a, r, g, b);
            }
        }
    }

    private static Color SamplePalette(Color[] palette, double t)
    {
        var clamped = Math.Clamp(t, 0.0, 1.0);
        var scaled = clamped * (palette.Length - 1);
        var index = Math.Min(palette.Length - 2, (int)Math.Floor(scaled));
        var frac = scaled - index;
        var a = palette[index];
        var b = palette[index + 1];
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * frac),
            (byte)Math.Round(a.G + (b.G - a.G) * frac),
            (byte)Math.Round(a.B + (b.B - a.B) * frac));
    }

    // --- zero-focus drag via polling (DragMove is forbidden for this window) ---

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        for (var node = e.OriginalSource as DependencyObject; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is ScrollBar)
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

        _snapTimer.Stop();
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
        UpdateThemeResources();
        LayoutInvalidated?.Invoke();
    }

    private void UpdateThemeResources()
    {
        Resources["DockScrollThumbBrush"] = new SolidColorBrush(
            _darkTheme ? Color.FromArgb(82, 255, 255, 255) : Color.FromArgb(66, 15, 23, 42));
    }

    private LinearGradientBrush BuildTopSheenBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        if (_darkTheme)
        {
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(28, 255, 255, 255), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(6, 255, 255, 255), 0.38));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
        }
        else
        {
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(184, 255, 255, 255), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(46, 255, 255, 255), 0.40));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
        }

        return brush;
    }

    private LinearGradientBrush BuildInnerHighlightBorderBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        if (_darkTheme)
        {
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(61, 255, 255, 255), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(24, 255, 255, 255), 0.45));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(12, 255, 255, 255), 1.0));
        }
        else
        {
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(245, 255, 255, 255), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(140, 255, 255, 255), 0.50));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(90, 255, 255, 255), 1.0));
        }

        return brush;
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
            var color = _darkTheme ? FromHex(0x222730) : FromHex(0xF8FAFD);
            return Color.FromArgb(_darkTheme ? (byte)204 : (byte)204, color.R, color.G, color.B);
        }
    }

    private Color CapsuleOuterBorder => _darkTheme
        ? Color.FromArgb(133, 0, 0, 0)
        : Color.FromArgb(28, 15, 23, 42);

    private Color RowHoverColor => _darkTheme
        ? Color.FromArgb(20, 255, 255, 255)
        : Color.FromArgb(14, 15, 23, 42);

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

    /// <summary>
    /// Exposes the animated character stack as a single UI Automation Text element with the
    /// full display name, hiding per-character TextBlocks from UIA traversal.
    /// </summary>
    private sealed class WaveLabelPanel(string accessibleName) : StackPanel
    {
        protected override AutomationPeer OnCreateAutomationPeer() =>
            new WaveLabelAutomationPeer(this, accessibleName);
    }

    private sealed class WaveLabelAutomationPeer(WaveLabelPanel owner, string accessibleName)
        : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Text;

        protected override string GetNameCore() => accessibleName;

        protected override List<AutomationPeer> GetChildrenCore() => [];
    }
}
