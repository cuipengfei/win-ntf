namespace WinNtf.Core.Positioning;

/// <summary>
/// Four-edge snapping and multi-monitor placement in Per-Monitor V2 physical pixels.
/// Coordinates may be negative (left-attached secondary monitors).
/// </summary>
public static class DockPositionCalculator
{
    public static DockOrientation OrientationFor(DockEdge edge) =>
        edge is DockEdge.Left or DockEdge.Right ? DockOrientation.Vertical : DockOrientation.Horizontal;

    public static DockAnchor AnchorFromDefaultPosition(NotificationPosition position, MonitorWorkArea monitor) =>
        position switch
        {
            NotificationPosition.BottomRight => new DockAnchor(monitor.MonitorId, DockEdge.Right, 1.0),
            NotificationPosition.Center => new DockAnchor(monitor.MonitorId, DockEdge.Right, 0.5),
            _ => new DockAnchor(monitor.MonitorId, DockEdge.Right, 0.0)
        };

    public static DockSnapResult SnapToNearestEdge(
        int windowLeft,
        int windowTop,
        int windowWidth,
        int windowHeight,
        IReadOnlyList<MonitorWorkArea> monitors,
        int marginPx = 12)
    {
        var centerX = windowLeft + windowWidth / 2;
        var centerY = windowTop + windowHeight / 2;
        var monitor = MonitorAt(monitors, centerX, centerY);
        var edge = NearestEdge(monitor, centerX, centerY);
        var ratio = edge is DockEdge.Left or DockEdge.Right
            ? RatioWithin(centerY - monitor.Top, monitor.Height)
            : RatioWithin(centerX - monitor.Left, monitor.Width);
        var anchor = new DockAnchor(monitor.MonitorId, edge, ratio);
        return new DockSnapResult(anchor, PlaceForAnchor(anchor, windowWidth, windowHeight, monitors, marginPx));
    }

    public static DockPlacement PlaceForAnchor(
        DockAnchor anchor,
        int contentWidth,
        int contentHeight,
        IReadOnlyList<MonitorWorkArea> monitors,
        int marginPx = 12,
        bool flushToEdge = false)
    {
        var monitor = ResolveMonitor(anchor.MonitorId, monitors);
        var gap = flushToEdge ? 0 : marginPx;
        // The dock never outgrows the work area.
        var width = Math.Min(contentWidth, Math.Max(1, monitor.Width - 2 * gap));
        var height = Math.Min(contentHeight, Math.Max(1, monitor.Height - 2 * gap));
        int left;
        int top;
        switch (anchor.Edge)
        {
            case DockEdge.Left:
                left = monitor.Left + gap;
                top = CenterOnSpan(monitor.Top, monitor.Height, anchor.EdgeOffsetRatio, height);
                break;
            case DockEdge.Top:
                top = monitor.Top + gap;
                left = CenterOnSpan(monitor.Left, monitor.Width, anchor.EdgeOffsetRatio, width);
                break;
            case DockEdge.Bottom:
                top = monitor.Top + monitor.Height - height - gap;
                left = CenterOnSpan(monitor.Left, monitor.Width, anchor.EdgeOffsetRatio, width);
                break;
            default:
                left = monitor.Left + monitor.Width - width - gap;
                top = CenterOnSpan(monitor.Top, monitor.Height, anchor.EdgeOffsetRatio, height);
                break;
        }

        return new DockPlacement(
            monitor.MonitorId,
            anchor.Edge,
            OrientationFor(anchor.Edge),
            ClampWithin(monitor.Left, monitor.Width, left, width, gap),
            ClampWithin(monitor.Top, monitor.Height, top, height, gap),
            width,
            height);
    }

    private static DockEdge NearestEdge(MonitorWorkArea monitor, int x, int y)
    {
        var best = (DockEdge.Left, x - monitor.Left);
        foreach (var candidate in new[]
                 {
                     (DockEdge.Right, monitor.Left + monitor.Width - x),
                     (DockEdge.Top, y - monitor.Top),
                     (DockEdge.Bottom, monitor.Top + monitor.Height - y)
                 })
        {
            if (candidate.Item2 < best.Item2)
            {
                best = candidate;
            }
        }

        return best.Item1;
    }

    private static MonitorWorkArea MonitorAt(IReadOnlyList<MonitorWorkArea> monitors, int x, int y)
    {
        RequireMonitors(monitors);
        foreach (var monitor in monitors)
        {
            if (x >= monitor.Left && x < monitor.Left + monitor.Width
                && y >= monitor.Top && y < monitor.Top + monitor.Height)
            {
                return monitor;
            }
        }

        return NearestMonitor(monitors, x, y);
    }

    private static MonitorWorkArea ResolveMonitor(string monitorId, IReadOnlyList<MonitorWorkArea> monitors)
    {
        RequireMonitors(monitors);
        foreach (var monitor in monitors)
        {
            if (string.Equals(monitor.MonitorId, monitorId, StringComparison.OrdinalIgnoreCase))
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

    private static MonitorWorkArea NearestMonitor(IReadOnlyList<MonitorWorkArea> monitors, int x, int y)
    {
        var best = monitors[0];
        long bestDistance = long.MaxValue;
        foreach (var monitor in monitors)
        {
            var dx = Math.Max(Math.Max(monitor.Left - x, 0), x - (monitor.Left + monitor.Width));
            var dy = Math.Max(Math.Max(monitor.Top - y, 0), y - (monitor.Top + monitor.Height));
            var distance = (long)dx * dx + (long)dy * dy;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = monitor;
            }
        }

        return best;
    }

    private static void RequireMonitors(IReadOnlyList<MonitorWorkArea> monitors)
    {
        if (monitors.Count == 0)
        {
            throw new ArgumentException("at least one monitor is required", nameof(monitors));
        }
    }

    private static double RatioWithin(int offset, int length) =>
        length <= 0 ? 0.0 : Math.Clamp(offset / (double)length, 0.0, 1.0);

    private static int CenterOnSpan(int start, int length, double ratio, int size) =>
        start + (int)Math.Round(ratio * length, MidpointRounding.AwayFromZero) - size / 2;

    private static int ClampWithin(int areaStart, int areaLength, int position, int size, int gap)
    {
        var min = areaStart + gap;
        var max = areaStart + areaLength - size - gap;
        return max >= min
            ? Math.Clamp(position, min, max)
            : Math.Clamp(position, areaStart, areaStart + Math.Max(0, areaLength - size));
    }
}
