namespace WinNtf.Core.Positioning;

public sealed record DockPlacement(
    string MonitorId,
    DockEdge Edge,
    DockOrientation Orientation,
    int Left,
    int Top,
    int Width,
    int Height);
