using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Color = System.Windows.Media.Color;
using Size = System.Windows.Size;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;
using Brushes = System.Windows.Media.Brushes;
using Path = System.Windows.Shapes.Path;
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
    private const double GlyphStroke = 1.7;
    private const double ShadowMargin = 12;
    private const double ShadowExtraBottom = 2;
    private const double RingInset = 4;
    private const double RingMinOpacity = 0.25;
    private const double RingMaxOpacity = 0.7;
    private const double SolidRingOpacity = 0.95;
    private const int BadgeOverflowLimit = 99;
    private static readonly TimeSpan BreathingPeriod = TimeSpan.FromSeconds(2.2);
    private static readonly TimeSpan DragPollInterval = TimeSpan.FromMilliseconds(16);

    private IntPtr _hwnd;
    private DockSnapshot? _snapshot;
    private DockAnchor _anchor = null!;
    private RepoVisualResolver? _resolver;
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

    /// <summary>Fullscreen yield and Hidden outrank drag protection.</summary>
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
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Closed += (_, _) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    public void ApplySnapshot(DockSnapshot snapshot, DockAnchor anchor, RepoVisualResolver resolver)
    {
        _snapshot = snapshot;
        _anchor = anchor;
        _resolver = resolver;

        if (snapshot.Mode == DockMode.Hidden)
        {
            if (IsVisible)
            {
                Hide();
            }

            return;
        }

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
        if (_snapshot is not { } snapshot || _resolver is not { } resolver || _hwnd == IntPtr.Zero)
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
            var root = new Grid { Margin = new Thickness(ShadowMargin, ShadowMargin, ShadowMargin, ShadowMargin + ShadowExtraBottom) };
            root.Children.Add(BuildCapsule(snapshot, resolver, expanded, vertical));
            var monitorTarget = TargetMonitor(monitors);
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

    private Border BuildCapsule(DockSnapshot snapshot, RepoVisualResolver resolver, bool expanded, bool vertical)
    {
        var capsule = new Border
        {
            Background = new SolidColorBrush(CapsuleBackground),
            BorderBrush = new SolidColorBrush(CapsuleBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(vertical ? 27 : expanded ? 20 : 19),
            Padding = vertical
                ? new Thickness(10, 12, 10, 12)
                : expanded ? new Thickness(14, 15, 14, 12) : new Thickness(12, 11, 12, 11),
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
        var gap = vertical ? (expanded ? 12.0 : 13.0) : 13.0;
        var iconSize = expanded ? (vertical ? 38.0 : 44.0) : 27.0;
        var iconRadius = expanded ? (vertical ? 19.0 : 13.0) : 13.5;
        var glyphSize = expanded ? 23.0 : 17.0;
        var badgeHeight = expanded ? (vertical ? 19.0 : 20.0) : 16.0;
        var badgeMinWidth = badgeHeight;
        var badgeFont = expanded ? (vertical ? 10.0 : 11.0) : 9.0;
        var badgePadX = expanded ? (vertical ? 4.0 : 5.0) : 3.0;
        var badgeBorder = expanded ? 2.0 : 1.5;

        foreach (var repo in snapshot.Repos)
        {
            var item = expanded ? BuildExpandedRepoItem(repo, resolver, vertical, iconSize, iconRadius, glyphSize, badgeHeight, badgeMinWidth, badgeFont, badgePadX, badgeBorder)
                : BuildIconBlock(repo, resolver, iconSize, iconRadius, glyphSize, badgeHeight, badgeMinWidth, badgeFont, badgePadX, badgeBorder);
            panel.Children.Add(item);
        }

        if (snapshot.OverflowCount > 0)
        {
            panel.Children.Add(BuildOverflowCapsule(snapshot.OverflowCount, iconSize, iconRadius, vertical && expanded));
        }

        for (var i = 0; i < panel.Children.Count - 1; i++)
        {
            if (panel.Children[i] is FrameworkElement child)
            {
                child.Margin = new Thickness(0, 0, vertical ? 0 : gap, vertical ? gap : 0);
            }
        }

        capsule.Child = panel;
        return capsule;
    }

    private FrameworkElement BuildExpandedRepoItem(
        RepoOwnerSnapshot repo,
        RepoVisualResolver resolver,
        bool vertical,
        double iconSize,
        double iconRadius,
        double glyphSize,
        double badgeHeight,
        double badgeMinWidth,
        double badgeFont,
        double badgePadX,
        double badgeBorder)
    {
        var icon = BuildIconBlock(repo, resolver, iconSize, iconRadius, glyphSize, badgeHeight, badgeMinWidth, badgeFont, badgePadX, badgeBorder);
        var name = new TextBlock
        {
            Text = repo.DisplayName,
            FontSize = vertical ? 11 : 10,
            Foreground = new SolidColorBrush(InkColor),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = vertical ? 90 : 83,
            TextAlignment = vertical ? TextAlignment.Left : TextAlignment.Center
        };

        if (!vertical)
        {
            name.Margin = new Thickness(0, 8, 0, 0);
            name.HorizontalAlignment = HorizontalAlignment.Center;
        }

        var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        meta.Children.Add(name);
        if (repo.ActiveSessionCount > 1)
        {
            meta.Children.Add(new TextBlock
            {
                Text = $"{repo.ActiveSessionCount} 个会话",
                FontSize = 9,
                Foreground = new SolidColorBrush(MutedColor)
            });
        }

        if (!vertical)
        {
            meta.HorizontalAlignment = HorizontalAlignment.Center;
            return BuildColumnItem(icon, meta);
        }

        icon.Margin = new Thickness(0, 0, 10, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(meta);
        return row;
    }

    private static StackPanel BuildColumnItem(FrameworkElement icon, StackPanel meta)
    {
        var column = new StackPanel();
        column.Children.Add(icon);
        column.Children.Add(meta);
        return column;
    }

    private Grid BuildIconBlock(
        RepoOwnerSnapshot repo,
        RepoVisualResolver resolver,
        double iconSize,
        double iconRadius,
        double glyphSize,
        double badgeHeight,
        double badgeMinWidth,
        double badgeFont,
        double badgePadX,
        double badgeBorder)
    {
        var visual = resolver.Resolve(repo.RepoKey);
        var foreground = ParseColor(visual.ColorOverride)
            ?? (_darkTheme ? ParseColor(visual.Palette.DarkForeground) : ParseColor(visual.Palette.LightForeground))
            ?? Colors.Black;
        var iconKind = visual.IconNameOverride is { } name && Enum.TryParse<RepoIconKind>(name, ignoreCase: true, out var overrideKind)
            ? overrideKind
            : visual.Icon;

        var icon = new Border
        {
            Width = iconSize,
            Height = iconSize,
            CornerRadius = new CornerRadius(iconRadius),
            Background = new SolidColorBrush(Color.FromArgb(18, foreground.R, foreground.G, foreground.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, foreground.R, foreground.G, foreground.B)),
            BorderThickness = new Thickness(1),
            Child = new Path
            {
                Data = RepoIconGeometry.For(iconKind),
                Stretch = Stretch.Uniform,
                Width = glyphSize,
                Height = glyphSize,
                Stroke = new SolidColorBrush(foreground),
                StrokeThickness = GlyphStroke,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var grid = new Grid { Width = iconSize, Height = iconSize };
        if (RingStateFor(repo) is { } ringState)
        {
            var ring = new Border
            {
                Width = iconSize + RingInset * 2,
                Height = iconSize + RingInset * 2,
                Margin = new Thickness(-RingInset),
                CornerRadius = new CornerRadius(iconRadius + RingInset),
                BorderBrush = new SolidColorBrush(StatusColor(ringState)),
                BorderThickness = new Thickness(1)
            };
            if (ringState == AgentSessionState.Error)
            {
                ring.Opacity = SolidRingOpacity;
            }
            else
            {
                ring.BeginAnimation(
                    OpacityProperty,
                    new DoubleAnimation(RingMinOpacity, RingMaxOpacity, new Duration(BreathingPeriod))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = new SineEase()
                    });
            }

            grid.Children.Add(ring);
        }

        grid.Children.Add(icon);

        if (repo.RootSessionStates is { Count: >= 2 })
        {
            grid.Children.Add(BuildStateDots(repo.RootSessionStates));
        }

        if (repo.BadgeCount > 0)
        {
            grid.Children.Add(BuildBadge(repo.BadgeCount, badgeHeight, badgeMinWidth, badgeFont, badgePadX, badgeBorder));
        }

        return grid;
    }

    // A Done aggregate can hide a live Working root, so per-root states keep the ring honest.
    private static AgentSessionState? RingStateFor(RepoOwnerSnapshot repo)
    {
        if (repo.RootSessionStates is { Count: > 0 } states)
        {
            if (states.Contains(AgentSessionState.Error)) return AgentSessionState.Error;
            if (states.Contains(AgentSessionState.Blocked)) return AgentSessionState.Blocked;
            if (states.Contains(AgentSessionState.Working)) return AgentSessionState.Working;
            return null;
        }

        return repo.EffectiveState is AgentSessionState.Working or AgentSessionState.Blocked or AgentSessionState.Error
            ? repo.EffectiveState : null;
    }

    private StackPanel BuildStateDots(IReadOnlyList<AgentSessionState> states)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 1)
        };
        var seen = new HashSet<AgentSessionState>();
        foreach (var state in states)
        {
            if (!seen.Add(state)) continue;
            panel.Children.Add(new Ellipse
            {
                Width = 4,
                Height = 4,
                Fill = new SolidColorBrush(StatusColor(state)),
                Margin = new Thickness(panel.Children.Count == 0 ? 0 : 1, 0, 0, 0)
            });
            if (seen.Count == 4) break;
        }

        return panel;
    }

    private Border BuildBadge(int count, double height, double minWidth, double font, double padX, double border)
    {
        return new Border
        {
            Height = height,
            MinWidth = minWidth,
            CornerRadius = new CornerRadius(height / 2),
            Background = new SolidColorBrush(BadgeColor),
            BorderBrush = new SolidColorBrush(CapsuleBackground),
            BorderThickness = new Thickness(border),
            Padding = new Thickness(padX, 0, padX, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -5, -6, 0),
            Child = new TextBlock
            {
                Text = count > BadgeOverflowLimit ? $"{BadgeOverflowLimit}+" : count.ToString(),
                FontSize = font,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    private Border BuildOverflowCapsule(int count, double iconSize, double iconRadius, bool alignLeftInVerticalExpanded = false)
    {
        var muted = MutedColor;
        return new Border
        {
            Width = iconSize,
            Height = iconSize,
            HorizontalAlignment = alignLeftInVerticalExpanded ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            CornerRadius = new CornerRadius(iconRadius),
            Background = new SolidColorBrush(Color.FromArgb(18, muted.R, muted.G, muted.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, muted.R, muted.G, muted.B)),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = $"+{count}",
                FontSize = iconSize <= 28 ? 9 : 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(muted),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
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

    private Color MutedColor => _darkTheme ? FromHex(0x929D98) : FromHex(0x767B7B);

    private Color AccentColor => _darkTheme ? FromHex(0xA2C4BC) : FromHex(0x356C71);

    private static Color BadgeColor => FromHex(0xEE454F);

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

    private Color StatusColor(AgentSessionState state) => state switch
    {
        AgentSessionState.Working => _darkTheme ? FromHex(0xA0D0BC) : FromHex(0x468B77),
        AgentSessionState.Blocked => _darkTheme ? FromHex(0xD9B27A) : FromHex(0xBA812E),
        AgentSessionState.Done => _darkTheme ? FromHex(0x9DCCB7) : FromHex(0x42866D),
        AgentSessionState.Error => _darkTheme ? FromHex(0xEFA3A8) : FromHex(0xD9515A),
        _ => Colors.Transparent
    };

    private static Color FromHex(int rgb) =>
        Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static Color? ParseColor(string? hex)
    {
        if (hex is null || hex.Length != 7 || hex[0] != '#' ||
            !int.TryParse(hex.Substring(1), System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture, out var rgb))
        {
            return null;
        }

        return FromHex(rgb);
    }
}
