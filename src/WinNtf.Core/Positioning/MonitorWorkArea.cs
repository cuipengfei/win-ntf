namespace WinNtf.Core.Positioning;

public sealed record MonitorWorkArea(
    string MonitorId,
    int Left,
    int Top,
    int Width,
    int Height,
    bool IsPrimary);
