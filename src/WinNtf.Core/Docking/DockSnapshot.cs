namespace WinNtf.Core.Docking;

public sealed record DockSnapshot(
    DockMode Mode,
    IReadOnlyList<AgentRowSnapshot> Rows,
    DateTimeOffset? NextTransitionAtUtc);
