namespace WinNtf.Core.Docking;

/// <summary>
/// One dock row. SessionId is null only for the temporary repo row a legacy
/// /notify creates while the repo has no root sessions.
/// </summary>
public sealed record AgentRowSnapshot(
    string RepoKey,
    string DisplayName,
    string? SessionId,
    AgentSessionState State,
    DateTimeOffset LastActiveUtc);
