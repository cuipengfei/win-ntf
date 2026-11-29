namespace WinNtf.Core.Docking;

public sealed record StateReportRequest(
    string Repo,
    string SessionId,
    AgentSessionState State,
    long? Seq = null,
    string? App = null,
    string? ParentSessionId = null);
