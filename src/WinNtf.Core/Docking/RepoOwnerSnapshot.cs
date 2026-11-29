namespace WinNtf.Core.Docking;

public sealed record RepoOwnerSnapshot(
    string RepoKey,
    string DisplayName,
    AgentSessionState EffectiveState,
    int BadgeCount,
    int ActiveSessionCount,
    DateTimeOffset LastActiveUtc,
    IReadOnlyList<AgentSessionState>? RootSessionStates = null);
