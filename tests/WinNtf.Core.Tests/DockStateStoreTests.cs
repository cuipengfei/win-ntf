using WinNtf.Core;
using WinNtf.Core.Docking;

namespace WinNtf.Core.Tests;

public static class DockStateStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static void FreshStoreRestsAsAutoEdgeBar()
    {
        var store = new DockStateStore(new AppConfig(), new FakeClock { UtcNow = T0 });

        var snapshot = store.GetSnapshot();
        TestAssert.Equal(DockMode.EdgeBar, snapshot.Mode);
        TestAssert.Equal(0, snapshot.Rows.Count);
    }

    public static void NotifyAddsTempRowAndExpands()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        var snapshot = store.RecordNotification(Notification("repo-a"));

        TestAssert.Equal(DockMode.Expanded, snapshot.Mode);
        TestAssert.Equal(1, snapshot.Rows.Count);
        TestAssert.Equal("repo-a", snapshot.Rows[0].RepoKey);
        TestAssert.Equal("repo-a", snapshot.Rows[0].DisplayName);
        TestAssert.Null(snapshot.Rows[0].SessionId);
        TestAssert.Equal(AgentSessionState.Unknown, snapshot.Rows[0].State);
        TestAssert.Equal(T0, snapshot.Rows[0].LastActiveUtc);
        TestAssert.Equal(T0.AddSeconds(8), snapshot.NextTransitionAtUtc);
    }

    public static void TempRowCollapsesAndEdgeBarsPerTimer()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-a"));

        clock.UtcNow = T0.AddSeconds(8);
        var compact = store.Tick();
        TestAssert.Equal(DockMode.Compact, compact.Mode);
        TestAssert.Equal(1, compact.Rows.Count);

        // 默认 8 秒 Compact + 30 秒 EdgeBar；到点后只剩常驻边条，绝不彻底隐藏。
        clock.UtcNow = T0.AddSeconds(38);
        var bar = store.Tick();
        TestAssert.Equal(DockMode.EdgeBar, bar.Mode);
        TestAssert.Equal(0, bar.Rows.Count);
    }

    public static void SecondNotifyKeepsOneRowUntilItsOwnExpiry()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-a"));

        clock.UtcNow = T0.AddSeconds(10);
        store.RecordNotification(Notification("repo-a"));

        clock.UtcNow = T0.AddSeconds(38);
        TestAssert.Equal(1, store.Tick().Rows.Count);

        // The notify recorded at T0 expired; the one at T0+10 keeps its own lifetime.
        clock.UtcNow = T0.AddSeconds(48);
        var gone = store.Tick();
        TestAssert.Equal(0, gone.Rows.Count);
        TestAssert.Equal(DockMode.EdgeBar, gone.Mode);
    }

    public static void NewSessionRowRegistersAndWakes()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        var snapshot = store.RecordState(Report("repo-a", "s1", AgentSessionState.Idle));

        TestAssert.Equal(DockMode.Expanded, snapshot.Mode);
        TestAssert.Equal(1, snapshot.Rows.Count);
        TestAssert.Equal("s1", snapshot.Rows[0].SessionId);
        TestAssert.Equal(AgentSessionState.Idle, snapshot.Rows[0].State);
        TestAssert.Equal(T0, snapshot.Rows[0].LastActiveUtc);
    }

    public static void SameRepoRootRowsKeepIndependentStates()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));

        clock.UtcNow = T0.AddSeconds(1);
        var snapshot = store.RecordState(Report("repo-a", "s2", AgentSessionState.Blocked));

        TestAssert.Equal(2, snapshot.Rows.Count);
        // Blocked is urgent and sorts first; both rows share the repo name.
        TestAssert.Equal("repo-a", snapshot.Rows[0].RepoKey);
        TestAssert.Equal("s2", snapshot.Rows[0].SessionId);
        TestAssert.Equal(AgentSessionState.Blocked, snapshot.Rows[0].State);
        TestAssert.Equal("s1", snapshot.Rows[1].SessionId);
        TestAssert.Equal(AgentSessionState.Working, snapshot.Rows[1].State);

        clock.UtcNow = T0.AddSeconds(2);
        var afterClose = store.RecordState(Report("repo-a", "s2", AgentSessionState.Closed));
        // Closing one root session leaves the other untouched.
        TestAssert.Equal(1, afterClose.Rows.Count);
        TestAssert.Equal("s1", afterClose.Rows[0].SessionId);
        TestAssert.Equal(AgentSessionState.Working, afterClose.Rows[0].State);

        var lastClosed = store.RecordState(Report("repo-a", "s1", AgentSessionState.Closed));
        TestAssert.Equal(0, lastClosed.Rows.Count);
        TestAssert.Equal(DockMode.EdgeBar, lastClosed.Mode);
    }

    public static void HeartbeatRenewsLivenessWithoutReordering()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));

        clock.UtcNow = T0.AddSeconds(2);
        var snapshot = store.RecordState(Report("repo-b", "s1", AgentSessionState.Working));
        TestAssert.Equal("repo-b", snapshot.Rows[0].RepoKey);

        clock.UtcNow = T0.AddSeconds(5);
        var heartbeat = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));
        // A same-state heartbeat renews liveness but must not reorder rows.
        TestAssert.Equal("repo-b", heartbeat.Rows[0].RepoKey);
        TestAssert.Equal(T0.AddSeconds(5), heartbeat.Rows.First(r => r.RepoKey == "repo-a").LastActiveUtc);

        // repo-b never heartbeats again: it goes stale 120s after its own last report.
        clock.UtcNow = T0.AddSeconds(123);
        var pruned = store.Tick();
        TestAssert.Equal(1, pruned.Rows.Count);
        TestAssert.Equal("repo-a", pruned.Rows[0].RepoKey);
    }

    public static void HeartbeatDoesNotRestartShrinkTimer()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));

        clock.UtcNow = T0.AddSeconds(7);
        var heartbeat = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));
        TestAssert.Equal(DockMode.Expanded, heartbeat.Mode);
        TestAssert.Equal(T0.AddSeconds(8), heartbeat.NextTransitionAtUtc);

        clock.UtcNow = T0.AddSeconds(9);
        TestAssert.Equal(DockMode.Compact, store.Tick().Mode);
    }

    public static void WorkingKeepsCompactUntilClosed()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));

        clock.UtcNow = T0.AddSeconds(8);
        TestAssert.Equal(DockMode.Compact, store.Tick().Mode);

        // A working session blocks the final auto EdgeBar.
        clock.UtcNow = T0.AddSeconds(38);
        TestAssert.Equal(DockMode.Compact, store.Tick().Mode);

        clock.UtcNow = T0.AddSeconds(90);
        var closed = store.RecordState(Report("repo-a", "s1", AgentSessionState.Closed));
        TestAssert.Equal(0, closed.Rows.Count);
        TestAssert.Equal(DockMode.EdgeBar, closed.Mode);
    }

    public static void IdleRowSurvivesUntilStaleOrClosed()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Idle));

        clock.UtcNow = T0.AddSeconds(8);
        TestAssert.Equal(DockMode.Compact, store.Tick().Mode);

        clock.UtcNow = T0.AddSeconds(38);
        var bar = store.Tick();
        // An idle row stays alive via heartbeats but cannot stop the auto EdgeBar.
        TestAssert.Equal(DockMode.EdgeBar, bar.Mode);
        TestAssert.Equal(1, bar.Rows.Count);

        clock.UtcNow = T0.AddSeconds(119);
        TestAssert.Equal(1, store.Tick().Rows.Count);

        // No heartbeat arrived: the row is removed at the stale deadline.
        clock.UtcNow = T0.AddSeconds(120);
        var stale = store.Tick();
        TestAssert.Equal(0, stale.Rows.Count);
        TestAssert.Equal(DockMode.EdgeBar, stale.Mode);
    }

    public static void SettledStatesHeartbeatWithoutKeepingDockExpanded()
    {
        foreach (var state in new[] { AgentSessionState.Idle, AgentSessionState.Done, AgentSessionState.Error, AgentSessionState.Unknown })
        {
            var clock = new FakeClock { UtcNow = T0 };
            var store = new DockStateStore(new AppConfig(), clock);
            store.RecordState(Report("repo-a", "s1", state));

            clock.UtcNow = T0.AddSeconds(8);
            TestAssert.Equal(DockMode.Compact, store.Tick().Mode);

            clock.UtcNow = T0.AddSeconds(30);
            store.RecordState(Report("repo-a", "s1", state));

            clock.UtcNow = T0.AddSeconds(38);
            var bar = store.Tick();
            TestAssert.Equal(DockMode.EdgeBar, bar.Mode);
            TestAssert.Equal(1, bar.Rows.Count);

            clock.UtcNow = T0.AddSeconds(149);
            TestAssert.Equal(1, store.Tick().Rows.Count);

            clock.UtcNow = T0.AddSeconds(150);
            var stale = store.Tick();
            TestAssert.Equal(0, stale.Rows.Count);
            TestAssert.Equal(DockMode.EdgeBar, stale.Mode);
        }
    }

    public static void StateChangeWakesAutoEdgeBar()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Done));

        clock.UtcNow = T0.AddSeconds(8);
        TestAssert.Equal(DockMode.Compact, store.Tick().Mode);
        clock.UtcNow = T0.AddSeconds(38);
        TestAssert.Equal(DockMode.EdgeBar, store.Tick().Mode);

        // A same-state heartbeat does not wake the bar.
        clock.UtcNow = T0.AddSeconds(40);
        var heartbeat = store.RecordState(Report("repo-a", "s1", AgentSessionState.Done));
        TestAssert.Equal(DockMode.EdgeBar, heartbeat.Mode);

        // New activity (a state change) wakes the auto EdgeBar.
        clock.UtcNow = T0.AddSeconds(50);
        var woken = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));
        TestAssert.Equal(DockMode.Expanded, woken.Mode);
        TestAssert.Equal(AgentSessionState.Working, woken.Rows[0].State);
        TestAssert.Equal(T0.AddSeconds(58), woken.NextTransitionAtUtc);
    }

    public static void ManualEdgeBarStaysUntilUserRestores()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Done));

        clock.UtcNow = T0.AddSeconds(2);
        TestAssert.Equal(DockMode.EdgeBar, store.CollapseToEdgeBar().Mode);

        // Neither a state change nor a legacy notify may wake a manual EdgeBar.
        clock.UtcNow = T0.AddSeconds(5);
        var changed = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));
        TestAssert.Equal(DockMode.EdgeBar, changed.Mode);

        clock.UtcNow = T0.AddSeconds(7);
        var notified = store.RecordNotification(Notification("repo-b"));
        TestAssert.Equal(DockMode.EdgeBar, notified.Mode);
        TestAssert.Equal(2, notified.Rows.Count);

        clock.UtcNow = T0.AddSeconds(8);
        var expanded = store.ExpandFromEdgeBar();
        TestAssert.Equal(DockMode.Expanded, expanded.Mode);
        TestAssert.Equal(2, expanded.Rows.Count);

        clock.UtcNow = T0.AddSeconds(16);
        TestAssert.Equal(DockMode.Compact, store.Tick().Mode);
    }

    public static void EmptyExpandCollapsesPerTimer()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        // 无会话时点击边条可以展开空列表，之后仍按计时收起。
        var expanded = store.ExpandFromEdgeBar();
        TestAssert.Equal(DockMode.Expanded, expanded.Mode);
        TestAssert.Equal(0, expanded.Rows.Count);
        TestAssert.Equal(T0.AddSeconds(8), expanded.NextTransitionAtUtc);

        clock.UtcNow = T0.AddSeconds(8);
        TestAssert.Equal(DockMode.EdgeBar, store.Tick().Mode);
    }

    public static void NotifyWakesExistingRowsWithoutAddingRow()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));

        clock.UtcNow = T0.AddSeconds(8);
        TestAssert.Equal(DockMode.Compact, store.Tick().Mode);

        clock.UtcNow = T0.AddSeconds(10);
        var snapshot = store.RecordNotification(Notification("repo-a"));

        TestAssert.Equal(1, snapshot.Rows.Count);
        TestAssert.Equal("s1", snapshot.Rows[0].SessionId);
        TestAssert.Equal(DockMode.Expanded, snapshot.Mode);
        TestAssert.Equal(T0.AddSeconds(18), snapshot.NextTransitionAtUtc);
    }

    public static void SessionRowReplacesPendingTempRow()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-a"));

        clock.UtcNow = T0.AddSeconds(1);
        var snapshot = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));

        TestAssert.Equal(1, snapshot.Rows.Count);
        TestAssert.Equal("s1", snapshot.Rows[0].SessionId);
    }

    public static void LateSeqCannotReviveClosedSession()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 1));

        clock.UtcNow = T0.AddSeconds(10);
        var closed = store.RecordState(Report("repo-a", "s1", AgentSessionState.Closed, Seq: 5));
        TestAssert.Equal(0, closed.Rows.Count);

        // 旧状态不能复活已关闭的 session：seq 高水位在移除后保留。
        clock.UtcNow = T0.AddSeconds(11);
        var late = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 3));
        TestAssert.Equal(0, late.Rows.Count);

        var revived = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 6));
        TestAssert.Equal(1, revived.Rows.Count);
        TestAssert.Equal(AgentSessionState.Working, revived.Rows[0].State);
    }

    public static void DismissAllClearsRowsAndWatermarks()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-a"));
        store.RecordState(Report("repo-b", "s1", AgentSessionState.Done, Seq: 5));

        var dismissed = store.DismissAll();
        TestAssert.Equal(DockMode.EdgeBar, dismissed.Mode);
        TestAssert.Equal(0, dismissed.Rows.Count);

        clock.UtcNow = T0.AddSeconds(1);
        var working = store.RecordState(Report("repo-b", "s1", AgentSessionState.Working, Seq: 3));
        TestAssert.Equal(1, working.Rows.Count);
        TestAssert.Equal(AgentSessionState.Working, working.Rows[0].State);
    }

    public static void RecordStateRejectsBlankRepoAndSession()
    {
        var store = new DockStateStore(new AppConfig(), new FakeClock { UtcNow = T0 });

        TestAssert.Throws<NotificationValidationException>(() =>
            store.RecordState(Report("", "s1", AgentSessionState.Working)));
        TestAssert.Throws<NotificationValidationException>(() =>
            store.RecordState(Report("repo-a", "   ", AgentSessionState.Working)));
    }

    public static void UrgentRowsSortBeforeWorkingByRecency()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-w", "s1", AgentSessionState.Working));

        clock.UtcNow = T0.AddSeconds(1);
        store.RecordState(Report("repo-b", "s1", AgentSessionState.Blocked));

        clock.UtcNow = T0.AddSeconds(2);
        store.RecordState(Report("repo-e", "s1", AgentSessionState.Error));

        clock.UtcNow = T0.AddSeconds(3);
        var snapshot = store.RecordState(Report("repo-x", "s1", AgentSessionState.Working));

        TestAssert.Equal(4, snapshot.Rows.Count);
        TestAssert.Equal("repo-e", snapshot.Rows[0].RepoKey);
        TestAssert.Equal("repo-b", snapshot.Rows[1].RepoKey);
        // Same urgency group orders by most recent state change.
        TestAssert.Equal("repo-x", snapshot.Rows[2].RepoKey);
        TestAssert.Equal("repo-w", snapshot.Rows[3].RepoKey);
    }

    public static void AllSameRepoSessionsRemainVisible()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        for (var i = 0; i < 16; i++)
        {
            var state = i % 2 == 0 ? AgentSessionState.Working : AgentSessionState.Blocked;
            store.RecordState(Report("repo-a", $"session-{i}", state));
        }

        var snapshot = store.GetSnapshot();
        TestAssert.Equal(16, snapshot.Rows.Count);
        for (var i = 0; i < 16; i++)
        {
            var sessionId = $"session-{i}";
            var row = snapshot.Rows.Single(r => r.SessionId == sessionId);
            TestAssert.Equal("repo-a", row.RepoKey);
            TestAssert.Equal(i % 2 == 0 ? AgentSessionState.Working : AgentSessionState.Blocked, row.State);
        }

        var afterClose = store.RecordState(Report("repo-a", "session-15", AgentSessionState.Closed));
        TestAssert.Equal(15, afterClose.Rows.Count);
        TestAssert.Equal(AgentSessionState.Working, afterClose.Rows.Single(r => r.SessionId == "session-14").State);
    }

    public static void NextTransitionAtUtcIsEarliestDeadline()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-a"));
        store.RecordState(Report("repo-b", "s1", AgentSessionState.Working));

        // Shrink deadline (T0+8) comes before the event expiry (T0+38) and the stale window (T0+120).
        TestAssert.Equal(T0.AddSeconds(8), store.Tick().NextTransitionAtUtc);

        clock.UtcNow = T0.AddSeconds(8);
        var compact = store.Tick();
        // working keeps Compact, so the next deadline is the temp row's expiry.
        TestAssert.Equal(T0.AddSeconds(38), compact.NextTransitionAtUtc);
    }

    public static void ChildSessionReportsAreIgnored()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        var snapshot = store.RecordState(Report("repo-a", "s2", AgentSessionState.Blocked, ParentSessionId: "s1"));

        // 子会话不单独显示，也不唤醒。
        TestAssert.Equal(DockMode.EdgeBar, snapshot.Mode);
        TestAssert.Equal(0, snapshot.Rows.Count);
    }

    public static void UnknownStateRegistersRow()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        var snapshot = store.RecordState(Report("repo-a", "s1", AgentSessionState.Unknown));

        TestAssert.Equal(1, snapshot.Rows.Count);
        TestAssert.Equal(AgentSessionState.Unknown, snapshot.Rows[0].State);
    }

    public static void ClosedForUnknownSessionDropsLateSeq()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        var closed = store.RecordState(Report("repo-a", "s1", AgentSessionState.Closed, Seq: 5));
        TestAssert.Equal(0, closed.Rows.Count);

        clock.UtcNow = T0.AddSeconds(1);
        var late = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 3));
        TestAssert.Equal(0, late.Rows.Count);
    }

    public static void UpdateConfigChangesStaleDeadline()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Idle));

        store.UpdateConfig(new AppConfig(StaleSessionSeconds: 5));
        clock.UtcNow = T0.AddSeconds(6);
        var stale = store.Tick();
        TestAssert.Equal(0, stale.Rows.Count);
        TestAssert.Equal(DockMode.EdgeBar, stale.Mode);
    }

    public static void NotifyFallsBackToWinNtfRepo()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        var snapshot = store.RecordNotification(Notification(""));

        TestAssert.Equal(1, snapshot.Rows.Count);
        TestAssert.Equal("win-ntf", snapshot.Rows[0].RepoKey);
        TestAssert.Equal("win-ntf", snapshot.Rows[0].DisplayName);
    }

    public static void EventLifetimeDoesNotOverflowWithMaxConfig()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(ShrinkSeconds: int.MaxValue, RetentionSeconds: 30), clock);
        var snapshot = store.RecordNotification(Notification("repo-a"));
        TestAssert.Equal(1, snapshot.Rows.Count);
        TestAssert.Equal(true, snapshot.NextTransitionAtUtc > T0);

        clock.UtcNow = T0.AddSeconds(1);
        var tick = store.Tick();
        TestAssert.Equal(1, tick.Rows.Count);
    }

    private static NormalizedNotification Notification(string repo) =>
        new("t", "text", NotificationVariant.Info, "#60A5FA", 10_000, NotificationPosition.TopRight, Persistent: false, Repo: repo);

    private static StateReportRequest Report(
        string repo,
        string sessionId,
        AgentSessionState state,
        long? Seq = null,
        string? ParentSessionId = null) =>
        new(repo, sessionId, state, Seq, App: null, ParentSessionId);

    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; }
    }
}
