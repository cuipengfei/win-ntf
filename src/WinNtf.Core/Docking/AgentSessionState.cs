namespace WinNtf.Core.Docking;

public enum AgentSessionState
{
    Idle,
    Working,
    Blocked,
    Done,
    Error,
    Unknown,
    // Lifecycle-only request: removes a session, never renders as a row.
    Closed
}
