using WinNtf.Core;
using WinNtf.Core.Positioning;

namespace WinNtf.Core.Tests;

public static class DockPositionCalculatorTests
{
    private static readonly MonitorWorkArea Primary = new("primary", 0, 0, 1920, 1040, IsPrimary: true);
    private static readonly MonitorWorkArea LeftMonitor = new("left", -2560, 0, 2560, 1040, IsPrimary: false);

    public static void OrientationForMatchesEdge()
    {
        TestAssert.Equal(DockOrientation.Vertical, DockPositionCalculator.OrientationFor(DockEdge.Left));
        TestAssert.Equal(DockOrientation.Vertical, DockPositionCalculator.OrientationFor(DockEdge.Right));
        TestAssert.Equal(DockOrientation.Horizontal, DockPositionCalculator.OrientationFor(DockEdge.Top));
        TestAssert.Equal(DockOrientation.Horizontal, DockPositionCalculator.OrientationFor(DockEdge.Bottom));
    }

    public static void AnchorFromDefaultPositionMapsCorners()
    {
        TestAssert.Equal(
            new DockAnchor("primary", DockEdge.Right, 0.0),
            DockPositionCalculator.AnchorFromDefaultPosition(NotificationPosition.TopRight, Primary));
        TestAssert.Equal(
            new DockAnchor("primary", DockEdge.Right, 1.0),
            DockPositionCalculator.AnchorFromDefaultPosition(NotificationPosition.BottomRight, Primary));
        TestAssert.Equal(
            new DockAnchor("primary", DockEdge.Right, 0.5),
            DockPositionCalculator.AnchorFromDefaultPosition(NotificationPosition.Center, Primary));
    }

    public static void SnapToRightEdge()
    {
        var result = DockPositionCalculator.SnapToNearestEdge(1850, 370, 60, 300, new[] { Primary });

        TestAssert.Equal("primary", result.Anchor.MonitorId);
        TestAssert.Equal(DockEdge.Right, result.Anchor.Edge);
        TestAssert.Equal(0.5, result.Anchor.EdgeOffsetRatio);
        TestAssert.Equal(DockOrientation.Vertical, result.Placement.Orientation);
        TestAssert.Equal(1848, result.Placement.Left);
        TestAssert.Equal(370, result.Placement.Top);
    }

    public static void SnapToNegativeCoordinateLeftEdge()
    {
        var result = DockPositionCalculator.SnapToNearestEdge(-2560, 370, 60, 300, new[] { LeftMonitor, Primary });

        TestAssert.Equal("left", result.Anchor.MonitorId);
        TestAssert.Equal(DockEdge.Left, result.Anchor.Edge);
        TestAssert.Equal(0.5, result.Anchor.EdgeOffsetRatio);
        TestAssert.Equal(-2548, result.Placement.Left);
        TestAssert.Equal(370, result.Placement.Top);
    }

    public static void SnapToTopEdge()
    {
        var result = DockPositionCalculator.SnapToNearestEdge(810, 20, 300, 60, new[] { Primary });

        TestAssert.Equal(DockEdge.Top, result.Anchor.Edge);
        TestAssert.Equal(0.5, result.Anchor.EdgeOffsetRatio);
        TestAssert.Equal(DockOrientation.Horizontal, result.Placement.Orientation);
        TestAssert.Equal(12, result.Placement.Top);
        TestAssert.Equal(810, result.Placement.Left);
    }

    public static void SnapClampsRatioToOne()
    {
        // The window center is beyond the monitor's right and bottom edges.
        var result = DockPositionCalculator.SnapToNearestEdge(3000, 3000, 60, 300, new[] { Primary });

        TestAssert.Equal(DockEdge.Bottom, result.Anchor.Edge);
        TestAssert.Equal(1.0, result.Anchor.EdgeOffsetRatio);
        TestAssert.Equal(728, result.Placement.Top);
        TestAssert.Equal(1848, result.Placement.Left);
    }

    public static void SnapRejectsEmptyMonitors()
    {
        TestAssert.Throws<ArgumentException>(() =>
            DockPositionCalculator.SnapToNearestEdge(0, 0, 10, 10, Array.Empty<MonitorWorkArea>()));
    }

    public static void PlaceForAnchorResolvesMonitorByIdAndFallsBack()
    {
        var monitors = new[] { Primary, LeftMonitor };

        var placed = DockPositionCalculator.PlaceForAnchor(
            new DockAnchor("left", DockEdge.Left, 0.5), 60, 300, monitors);
        TestAssert.Equal("left", placed.MonitorId);
        TestAssert.Equal(-2548, placed.Left);
        TestAssert.Equal(370, placed.Top);

        var fallback = DockPositionCalculator.PlaceForAnchor(
            new DockAnchor("gone", DockEdge.Right, 0.5), 60, 300, monitors);
        TestAssert.Equal("primary", fallback.MonitorId);
        TestAssert.Equal(1848, fallback.Left);
    }

    public static void PlaceForAnchorFlushToEdge()
    {
        var anchor = new DockAnchor("primary", DockEdge.Right, 0.5);

        var flush = DockPositionCalculator.PlaceForAnchor(anchor, 6, 30, new[] { Primary }, flushToEdge: true);
        TestAssert.Equal(1914, flush.Left);
        TestAssert.Equal(505, flush.Top);

        var gapped = DockPositionCalculator.PlaceForAnchor(anchor, 6, 30, new[] { Primary }, flushToEdge: false);
        TestAssert.Equal(1902, gapped.Left);
    }

    public static void PlaceForAnchorClampsInsideWorkArea()
    {
        var clamped = DockPositionCalculator.PlaceForAnchor(
            new DockAnchor("primary", DockEdge.Right, 0.98), 60, 300, new[] { Primary });
        TestAssert.Equal(728, clamped.Top);
        TestAssert.Equal(1848, clamped.Left);
        AssertInsideWorkArea(clamped, Primary);

        var oversized = DockPositionCalculator.PlaceForAnchor(
            new DockAnchor("primary", DockEdge.Right, 0.5), 60, 1100, new[] { Primary });
        TestAssert.Equal(1016, oversized.Height);
        AssertInsideWorkArea(oversized, Primary);

        var tiny = new MonitorWorkArea("tiny", 0, 0, 16, 10, IsPrimary: false);
        var squeezed = DockPositionCalculator.PlaceForAnchor(
            new DockAnchor("tiny", DockEdge.Bottom, 0.5), 300, 60, new[] { tiny });
        AssertInsideWorkArea(squeezed, tiny);
        TestAssert.True(squeezed.Width >= 1 && squeezed.Height >= 1);
    }

    private static void AssertInsideWorkArea(DockPlacement placement, MonitorWorkArea monitor)
    {
        TestAssert.True(placement.Left >= monitor.Left);
        TestAssert.True(placement.Top >= monitor.Top);
        TestAssert.True(placement.Left + placement.Width <= monitor.Left + monitor.Width);
        TestAssert.True(placement.Top + placement.Height <= monitor.Top + monitor.Height);
    }

    public static void PlaceForAnchorBottomEdgeHorizontal()
    {
        var placed = DockPositionCalculator.PlaceForAnchor(
            new DockAnchor("primary", DockEdge.Bottom, 0.5), 300, 6, new[] { Primary }, flushToEdge: true);

        TestAssert.Equal(DockOrientation.Horizontal, placed.Orientation);
        TestAssert.Equal(1034, placed.Top);
        TestAssert.Equal(810, placed.Left);
    }
}
