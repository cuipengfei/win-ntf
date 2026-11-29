namespace WinNtf.Core.Docking;

public sealed record DockSnapshot(
    DockMode Mode,
    IReadOnlyList<RepoOwnerSnapshot> Repos,
    int OverflowCount,
    DateTimeOffset? NextTransitionAtUtc);
