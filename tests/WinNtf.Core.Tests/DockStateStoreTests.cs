using WinNtf.Core;
using WinNtf.Core.Docking;

namespace WinNtf.Core.Tests;

public static class DockStateStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static void RecordNotificationAddsBadgeAndExpands()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        var snapshot = store.RecordNotification(Notification("repo-a"));

        TestAssert.Equal(DockMode.Expanded, snapshot.Mode);
        TestAssert.Equal(1, snapshot.Repos.Count);
        TestAssert.Equal("repo-a", snapshot.Repos[0].RepoKey);
        TestAssert.Equal(1, snapshot.Repos[0].BadgeCount);
        TestAssert.Equal(T0.AddSeconds(8), snapshot.NextTransitionAtUtc);
    }

    public static void NotificationEventsExpireIndependently()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-a"));

        clock.UtcNow = T0.AddSeconds(10);
        store.RecordNotification(Notification("repo-a"));

        clock.UtcNow = T0.AddSeconds(37);
        TestAssert.Equal(2, store.Tick().Repos[0].BadgeCount);

        // The event recorded at T0 expired; the one at T0+10 keeps its own lifetime.
        clock.UtcNow = T0.AddSeconds(38);
        var afterFirst = store.Tick();
        TestAssert.Equal(1, afterFirst.Repos[0].BadgeCount);

        clock.UtcNow = T0.AddSeconds(48);
        var afterSecond = store.Tick();
        TestAssert.Equal(0, afterSecond.Repos.Count);
        TestAssert.Equal(DockMode.Hidden, afterSecond.Mode);
    }

    public static void ExpandedShrinksToCompactAndReexpandsOnNewEvent()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-a"));

        clock.UtcNow = T0.AddSeconds(7);
        TestAssert.Equal(DockMode.Expanded, store.Tick().Mode);

        clock.UtcNow = T0.AddSeconds(8);
        var compact = store.Tick();
        TestAssert.Equal(DockMode.Compact, compact.Mode);
        TestAssert.Equal(T0.AddSeconds(38), compact.NextTransitionAtUtc);

        clock.UtcNow = T0.AddSeconds(9);
        var reexpanded = store.RecordNotification(Notification("repo-a"));
        TestAssert.Equal(DockMode.Expanded, reexpanded.Mode);
        TestAssert.Equal(T0.AddSeconds(17), reexpanded.NextTransitionAtUtc);
    }

    public static void EdgeBarKeepsTickingAndHidesWhenEmpty()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-a"));

        clock.UtcNow = T0.AddSeconds(2);
        TestAssert.Equal(DockMode.EdgeBar, store.CollapseToEdgeBar().Mode);

        clock.UtcNow = T0.AddSeconds(5);
        var stillBar = store.RecordNotification(Notification("repo-a"));
        TestAssert.Equal(DockMode.EdgeBar, stillBar.Mode);
        TestAssert.Equal(2, stillBar.Repos[0].BadgeCount);

        clock.UtcNow = T0.AddSeconds(43);
        var hidden = store.Tick();
        TestAssert.Equal(DockMode.Hidden, hidden.Mode);
        TestAssert.Equal(0, hidden.Repos.Count);
    }

    public static void BlockedAddsBadgeAndHeartbeatsDoNotDoubleCount()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        var first = store.RecordState(Report("repo-a", "s1", AgentSessionState.Blocked));
        TestAssert.Equal(DockMode.Expanded, first.Mode);
        TestAssert.Equal(1, first.Repos[0].BadgeCount);
        TestAssert.Equal(AgentSessionState.Blocked, first.Repos[0].EffectiveState);

        clock.UtcNow = T0.AddSeconds(30);
        var heartbeat = store.RecordState(Report("repo-a", "s1", AgentSessionState.Blocked));
        TestAssert.Equal(1, heartbeat.Repos[0].BadgeCount);

        clock.UtcNow = T0.AddSeconds(38);
        var badgeGone = store.Tick();
        // Blocked ring keeps the Repo Owner visible after the red dot expires.
        TestAssert.Equal(1, badgeGone.Repos.Count);
        TestAssert.Equal(0, badgeGone.Repos[0].BadgeCount);
        TestAssert.Equal(1, badgeGone.Repos[0].ActiveSessionCount);

        clock.UtcNow = T0.AddSeconds(150);
        var stale = store.Tick();
        TestAssert.Equal(0, stale.Repos.Count);
        TestAssert.Equal(DockMode.Hidden, stale.Mode);
    }

    public static void DoneAddsBadgeThenHidesAfterRetention()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));

        clock.UtcNow = T0.AddSeconds(5);
        var done = store.RecordState(Report("repo-a", "s1", AgentSessionState.Done));
        TestAssert.Equal(1, done.Repos[0].BadgeCount);
        TestAssert.Equal(AgentSessionState.Done, done.Repos[0].EffectiveState);

        clock.UtcNow = T0.AddSeconds(43);
        var hidden = store.Tick();
        TestAssert.Equal(0, hidden.Repos.Count);
        TestAssert.Equal(DockMode.Hidden, hidden.Mode);
    }

    public static void WorkingKeepsVisibleWithoutBadgeUntilStale()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        var working = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));
        TestAssert.Equal(DockMode.Expanded, working.Mode);
        TestAssert.Equal(0, working.Repos[0].BadgeCount);
        TestAssert.Equal(1, working.Repos[0].ActiveSessionCount);

        clock.UtcNow = T0.AddSeconds(8);
        var compact = store.Tick();
        TestAssert.Equal(DockMode.Compact, compact.Mode);
        TestAssert.Equal(1, compact.Repos.Count);
        TestAssert.Equal(0, compact.Repos[0].BadgeCount);

        clock.UtcNow = T0.AddSeconds(120);
        var stale = store.Tick();
        TestAssert.Equal(0, stale.Repos.Count);
        TestAssert.Equal(DockMode.Hidden, stale.Mode);
    }

    public static void StaleSeqReportsAreDropped()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 1));

        clock.UtcNow = T0.AddSeconds(10);
        var done = store.RecordState(Report("repo-a", "s1", AgentSessionState.Done, Seq: 5));
        TestAssert.Equal(1, done.Repos[0].BadgeCount);
        TestAssert.Equal(AgentSessionState.Done, done.Repos[0].EffectiveState);

        clock.UtcNow = T0.AddSeconds(11);
        var late = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 3));
        TestAssert.Equal(AgentSessionState.Done, late.Repos[0].EffectiveState);
        TestAssert.Equal(1, late.Repos[0].BadgeCount);

        var replay = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 5));
        TestAssert.Equal(AgentSessionState.Done, replay.Repos[0].EffectiveState);
    }

    public static void LateWorkingAfterIdleRemainsHidden()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 1));

        clock.UtcNow = T0.AddSeconds(10);
        var idle = store.RecordState(Report("repo-a", "s1", AgentSessionState.Idle, Seq: 5));
        TestAssert.Equal(DockMode.Hidden, idle.Mode);
        TestAssert.Equal(0, idle.Repos.Count);

        clock.UtcNow = T0.AddSeconds(11);
        var late = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 3));
        TestAssert.Equal(DockMode.Hidden, late.Mode);
        TestAssert.Equal(0, late.Repos.Count);
    }

    public static void LateWorkingAfterDoneBadgeExpiryIsDropped()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 1));

        clock.UtcNow = T0.AddSeconds(5);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Done, Seq: 5));
        clock.UtcNow = T0.AddSeconds(45);
        var expired = store.Tick();
        TestAssert.Equal(DockMode.Hidden, expired.Mode);
        TestAssert.Equal(0, expired.Repos.Count);

        // The seq high-water mark must survive the prune.
        clock.UtcNow = T0.AddSeconds(46);
        var late = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 3));
        TestAssert.Equal(DockMode.Hidden, late.Mode);
        TestAssert.Equal(0, late.Repos.Count);
    }

    public static void DismissAllClearsSeqHighWaterMarks()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Done, Seq: 5));
        store.DismissAll();

        clock.UtcNow = T0.AddSeconds(1);
        var working = store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 3));
        TestAssert.Equal(AgentSessionState.Working, working.Repos[0].EffectiveState);
    }

    public static void EventLifetimeDoesNotOverflowWithMaxConfig()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(ShrinkSeconds: int.MaxValue, RetentionSeconds: 30), clock);
        var snapshot = store.RecordNotification(Notification("repo-a"));
        TestAssert.Equal(1, snapshot.Repos[0].BadgeCount);
        TestAssert.Equal(true, snapshot.NextTransitionAtUtc > T0);

        clock.UtcNow = T0.AddSeconds(1);
        var tick = store.Tick();
        TestAssert.Equal(1, tick.Repos.Count);
        TestAssert.Equal(1, tick.Repos[0].BadgeCount);
    }

    public static void RootSessionStatesListNonIdleRootsByPriority()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working, Seq: 1));

        clock.UtcNow = T0.AddSeconds(1);
        var snapshot = store.RecordState(Report("repo-a", "s2", AgentSessionState.Done, Seq: 2));
        TestAssert.Equal(AgentSessionState.Done, snapshot.Repos[0].EffectiveState);
        TestAssert.Equal(2, snapshot.Repos[0].RootSessionStates!.Count);
        TestAssert.Equal(AgentSessionState.Done, snapshot.Repos[0].RootSessionStates![0]);
        TestAssert.Equal(AgentSessionState.Working, snapshot.Repos[0].RootSessionStates![1]);

        clock.UtcNow = T0.AddSeconds(2);
        store.RecordState(Report("repo-a", "s3", AgentSessionState.Idle, Seq: 3));
        store.RecordState(Report("repo-a", "s4", AgentSessionState.Working, Seq: 4, ParentSessionId: "s1"));
        var tick = store.Tick();
        TestAssert.Equal(2, tick.Repos[0].RootSessionStates!.Count);
        TestAssert.Equal(AgentSessionState.Done, tick.Repos[0].RootSessionStates![0]);
        TestAssert.Equal(AgentSessionState.Working, tick.Repos[0].RootSessionStates![1]);
    }

    public static void ChildSessionDoesNotAddBadge()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));

        clock.UtcNow = T0.AddSeconds(5);
        var child = store.RecordState(Report("repo-a", "s2", AgentSessionState.Blocked, ParentSessionId: "s1"));
        TestAssert.Equal(0, child.Repos[0].BadgeCount);
        TestAssert.Equal(AgentSessionState.Working, child.Repos[0].EffectiveState);
        TestAssert.Equal(2, child.Repos[0].ActiveSessionCount);
    }

    public static void RootIdleCascadesToChildren()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-a", "s1", AgentSessionState.Working));
        store.RecordState(Report("repo-a", "s2", AgentSessionState.Working, ParentSessionId: "s1"));

        clock.UtcNow = T0.AddSeconds(10);
        var idle = store.RecordState(Report("repo-a", "s1", AgentSessionState.Idle));
        // The owner is prunable because the cascade leaves no Working child to keep it listed.
        TestAssert.Equal(0, idle.Repos.Count);
        TestAssert.Equal(DockMode.Hidden, idle.Mode);

        var hidden = store.Tick();
        TestAssert.Equal(0, hidden.Repos.Count);
        TestAssert.Equal(DockMode.Hidden, hidden.Mode);
    }

    public static void RecordStateRejectsBlankRepoAndSession()
    {
        var store = new DockStateStore(new AppConfig(), new FakeClock { UtcNow = T0 });

        TestAssert.Throws<NotificationValidationException>(() =>
            store.RecordState(Report("", "s1", AgentSessionState.Working)));
        TestAssert.Throws<NotificationValidationException>(() =>
            store.RecordState(Report("repo-a", "   ", AgentSessionState.Working)));
    }

    public static void UrgentReposSortBeforeWorking()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordState(Report("repo-w", "s1", AgentSessionState.Working));

        clock.UtcNow = T0.AddSeconds(1);
        store.RecordState(Report("repo-b", "s1", AgentSessionState.Blocked));

        clock.UtcNow = T0.AddSeconds(2);
        var snapshot = store.RecordState(Report("repo-e", "s1", AgentSessionState.Error));

        TestAssert.Equal(3, snapshot.Repos.Count);
        TestAssert.Equal("repo-e", snapshot.Repos[0].RepoKey);
        TestAssert.Equal(AgentSessionState.Error, snapshot.Repos[0].EffectiveState);
        TestAssert.Equal("repo-b", snapshot.Repos[1].RepoKey);
        TestAssert.Equal(AgentSessionState.Blocked, snapshot.Repos[1].EffectiveState);
        TestAssert.Equal("repo-w", snapshot.Repos[2].RepoKey);
        TestAssert.Equal(AgentSessionState.Working, snapshot.Repos[2].EffectiveState);
    }

    public static void SameGroupSortsByLastActiveDescThenRepoKey()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-b"));
        store.RecordNotification(Notification("repo-a"));

        clock.UtcNow = T0.AddSeconds(1);
        var snapshot = store.RecordNotification(Notification("repo-c"));

        TestAssert.Equal("repo-c", snapshot.Repos[0].RepoKey);
        TestAssert.Equal("repo-a", snapshot.Repos[1].RepoKey);
        TestAssert.Equal("repo-b", snapshot.Repos[2].RepoKey);
    }

    public static void MaxVisibleCapsAndPromotesAfterExpiry()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(MaxVisible: 2), clock);
        store.RecordNotification(Notification("repo-a"));

        clock.UtcNow = T0.AddSeconds(1);
        store.RecordNotification(Notification("repo-b"));

        clock.UtcNow = T0.AddSeconds(2);
        var capped = store.RecordNotification(Notification("repo-c"));
        TestAssert.Equal(2, capped.Repos.Count);
        TestAssert.Equal(1, capped.OverflowCount);
        TestAssert.Equal("repo-c", capped.Repos[0].RepoKey);
        TestAssert.Equal("repo-b", capped.Repos[1].RepoKey);

        clock.UtcNow = T0.AddSeconds(38);
        var promoted = store.Tick();
        TestAssert.Equal(2, promoted.Repos.Count);
        TestAssert.Equal(0, promoted.OverflowCount);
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
        TestAssert.Equal(T0.AddSeconds(38), compact.NextTransitionAtUtc);
    }

    public static void DismissAllClearsAndHides()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-a"));
        store.RecordState(Report("repo-b", "s1", AgentSessionState.Blocked));

        var dismissed = store.DismissAll();
        TestAssert.Equal(DockMode.Hidden, dismissed.Mode);
        TestAssert.Equal(0, dismissed.Repos.Count);

        clock.UtcNow = T0.AddSeconds(1);
        var reappeared = store.RecordState(Report("repo-b", "s1", AgentSessionState.Blocked));
        TestAssert.Equal(1, reappeared.Repos.Count);
        TestAssert.Equal(1, reappeared.Repos[0].BadgeCount);
    }

    public static void CollapseWithNoActiveStaysHidden()
    {
        var store = new DockStateStore(new AppConfig(), new FakeClock { UtcNow = T0 });

        TestAssert.Equal(DockMode.Hidden, store.CollapseToEdgeBar().Mode);
        TestAssert.Equal(DockMode.Hidden, store.ToggleEdgeBar().Mode);
        TestAssert.Equal(DockMode.Hidden, store.ExpandFromEdgeBar().Mode);
    }

    public static void UpdateConfigChangesMaxVisible()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);
        store.RecordNotification(Notification("repo-a"));
        store.RecordNotification(Notification("repo-b"));
        store.RecordNotification(Notification("repo-c"));
        TestAssert.Equal(0, store.Tick().OverflowCount);

        store.UpdateConfig(new AppConfig(MaxVisible: 1));
        var capped = store.Tick();
        TestAssert.Equal(1, capped.Repos.Count);
        TestAssert.Equal(2, capped.OverflowCount);
    }

    public static void RecordNotificationFallsBackToWinNtfRepo()
    {
        var clock = new FakeClock { UtcNow = T0 };
        var store = new DockStateStore(new AppConfig(), clock);

        var snapshot = store.RecordNotification(Notification(""));

        TestAssert.Equal(1, snapshot.Repos.Count);
        TestAssert.Equal("win-ntf", snapshot.Repos[0].RepoKey);
        TestAssert.Equal("win-ntf", snapshot.Repos[0].DisplayName);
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
