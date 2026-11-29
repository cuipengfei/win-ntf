using System.Net;
using System.Net.Sockets;
using System.Text;
using WinNtf.Core;
using WinNtf.Core.Docking;
using WinNtf.Server;

namespace WinNtf.Core.Tests;

/// <summary>
/// Seam 1 end-to-end: real LocalHttpServer on a loopback port, real HttpClient,
/// DockStateStore driven by an injectable clock behind a thin INotificationSink.
/// </summary>
public static class DockEndToEndTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static async Task StateEndpointValidatesAndAccepts()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        var accepted = await dock.PostState("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"WoRkInG\"}");
        TestAssert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var snapshot = dock.Snapshot();
        TestAssert.Equal(1, snapshot.Repos.Count);
        TestAssert.Equal(AgentSessionState.Working, snapshot.Repos[0].EffectiveState);

        TestAssert.Equal(HttpStatusCode.BadRequest, (await dock.PostState("{\"repo\":\"\",\"sessionId\":\"s1\",\"state\":\"working\"}")).StatusCode);
        TestAssert.Equal(HttpStatusCode.BadRequest, (await dock.PostState("{\"repo\":\"win-ntf\",\"sessionId\":\" \",\"state\":\"working\"}")).StatusCode);
        TestAssert.Equal(HttpStatusCode.BadRequest, (await dock.PostState("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\"}")).StatusCode);
        TestAssert.Equal(HttpStatusCode.BadRequest, (await dock.PostState("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"paused\"}")).StatusCode);
        TestAssert.Equal(HttpStatusCode.BadRequest, (await dock.PostState("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":1}")).StatusCode);
        TestAssert.Equal(HttpStatusCode.BadRequest, (await dock.PostState("{\"repo\":\"win-ntf")).StatusCode);

        var oversized = new string('x', (int)LocalHttpServer.MaxRequestBodyBytes + 1024);
        var tooLarge = await dock.PostState("{\"repo\":\"r\",\"sessionId\":\"s\",\"state\":\"working\",\"pad\":\"" + oversized + "\"}");
        TestAssert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
    }

    public static async Task RepoMergingAcrossNotifyAndState()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostNotify("{\"title\":\"oc: win-ntf\",\"text\":\"a\"}");
        await dock.PostNotify("{\"title\":\"🤖 cc: win-ntf\",\"text\":\"b\"}");
        await dock.PostNotify("{\"title\":\"t\",\"text\":\"c\",\"repo\":\"WIN-NTF\"}");
        var state = await dock.PostState("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"working\"}");
        TestAssert.Equal(HttpStatusCode.Accepted, state.StatusCode);

        var snapshot = dock.Snapshot();
        TestAssert.Equal(1, snapshot.Repos.Count);
        TestAssert.Equal("win-ntf", snapshot.Repos[0].RepoKey);
        TestAssert.Equal(3, snapshot.Repos[0].BadgeCount);
        TestAssert.Equal(1, snapshot.Repos[0].ActiveSessionCount);
    }

    public static async Task BadgeDecaysOneByOneWithoutExtending()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostNotify("{\"title\":\"t\",\"text\":\"a\",\"repo\":\"repo-a\"}");
        dock.Clock.UtcNow = T0.AddSeconds(10);
        await dock.PostNotify("{\"title\":\"t\",\"text\":\"b\",\"repo\":\"repo-a\"}");
        dock.Clock.UtcNow = T0.AddSeconds(37);
        TestAssert.Equal(2, dock.Snapshot().Repos[0].BadgeCount);

        dock.Clock.UtcNow = T0.AddSeconds(38);
        TestAssert.Equal(1, dock.Snapshot().Repos[0].BadgeCount);

        // A newer notification must not extend the remaining event's own lifetime.
        dock.Clock.UtcNow = T0.AddSeconds(40);
        await dock.PostNotify("{\"title\":\"t\",\"text\":\"c\",\"repo\":\"repo-a\"}");
        dock.Clock.UtcNow = T0.AddSeconds(47);
        TestAssert.Equal(2, dock.Snapshot().Repos[0].BadgeCount);
        dock.Clock.UtcNow = T0.AddSeconds(48);
        TestAssert.Equal(1, dock.Snapshot().Repos[0].BadgeCount);

        dock.Clock.UtcNow = T0.AddSeconds(78);
        var hidden = dock.Snapshot();
        TestAssert.Equal(0, hidden.Repos.Count);
        TestAssert.Equal(DockMode.Hidden, hidden.Mode);
    }

    public static async Task ExpandedCompactHiddenLifecycle()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostNotify("{\"title\":\"t\",\"text\":\"a\",\"repo\":\"repo-a\"}");
        TestAssert.Equal(DockMode.Expanded, dock.Snapshot().Mode);

        dock.Clock.UtcNow = T0.AddSeconds(8);
        TestAssert.Equal(DockMode.Compact, dock.Snapshot().Mode);

        dock.Clock.UtcNow = T0.AddSeconds(38);
        var hidden = dock.Snapshot();
        TestAssert.Equal(DockMode.Hidden, hidden.Mode);
        TestAssert.Equal(0, hidden.Repos.Count);
    }

    public static async Task EdgeBarKeepsExpiringUntilHidden()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostNotify("{\"title\":\"t\",\"text\":\"a\",\"repo\":\"repo-a\"}");
        dock.Clock.UtcNow = T0.AddSeconds(2);
        TestAssert.Equal(DockMode.EdgeBar, dock.Store.CollapseToEdgeBar().Mode);

        dock.Clock.UtcNow = T0.AddSeconds(5);
        await dock.PostNotify("{\"title\":\"t\",\"text\":\"b\",\"repo\":\"repo-a\"}");
        var bar = dock.Snapshot();
        TestAssert.Equal(DockMode.EdgeBar, bar.Mode);
        TestAssert.Equal(2, bar.Repos[0].BadgeCount);

        dock.Clock.UtcNow = T0.AddSeconds(43);
        var hidden = dock.Snapshot();
        TestAssert.Equal(DockMode.Hidden, hidden.Mode);
        TestAssert.Equal(0, hidden.Repos.Count);
    }

    public static async Task BlockedRetainsIconAndRecyclesWhenStale()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        var accepted = await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"BLOCKED\"}");
        TestAssert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        TestAssert.Equal(1, dock.Snapshot().Repos[0].BadgeCount);

        dock.Clock.UtcNow = T0.AddSeconds(38);
        var badgeZero = dock.Snapshot();
        // Blocked keeps the Repo Owner icon after the red dot expires.
        TestAssert.Equal(1, badgeZero.Repos.Count);
        TestAssert.Equal(0, badgeZero.Repos[0].BadgeCount);
        TestAssert.Equal(1, badgeZero.Repos[0].ActiveSessionCount);

        dock.Clock.UtcNow = T0.AddSeconds(150);
        var stale = dock.Snapshot();
        TestAssert.Equal(0, stale.Repos.Count);
        TestAssert.Equal(DockMode.Hidden, stale.Mode);
    }

    public static async Task DoneErrorIdleRemovedWhenBadgeZero()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"done\"}");
        TestAssert.Equal(1, dock.Snapshot().Repos[0].BadgeCount);

        dock.Clock.UtcNow = T0.AddSeconds(38);
        TestAssert.Equal(0, dock.Snapshot().Repos.Count);

        await dock.PostState("{\"repo\":\"repo-b\",\"sessionId\":\"s1\",\"state\":\"error\"}");
        TestAssert.Equal(1, dock.Snapshot().Repos.Count);
        dock.Clock.UtcNow = T0.AddSeconds(76);
        TestAssert.Equal(0, dock.Snapshot().Repos.Count);

        // idle never adds a badge and leaves nothing to keep visible.
        await dock.PostState("{\"repo\":\"repo-c\",\"sessionId\":\"s1\",\"state\":\"idle\"}");
        TestAssert.Equal(0, dock.Snapshot().Repos.Count);
    }

    public static async Task SeqKeepsDoneOrderAgainstLateWorking()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"working\",\"seq\":1}");
        dock.Clock.UtcNow = T0.AddSeconds(10);
        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"done\",\"seq\":5}");

        dock.Clock.UtcNow = T0.AddSeconds(11);
        var late = await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"working\",\"seq\":3}");
        TestAssert.Equal(HttpStatusCode.Accepted, late.StatusCode);

        var snapshot = dock.Snapshot();
        TestAssert.Equal(AgentSessionState.Done, snapshot.Repos[0].EffectiveState);
        TestAssert.Equal(1, snapshot.Repos[0].BadgeCount);
    }

    public static async Task MultiSessionMergeAndChildAddsNoBadge()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"working\"}");
        dock.Clock.UtcNow = T0.AddSeconds(5);
        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s2\",\"state\":\"blocked\"}");
        var merged = dock.Snapshot();
        TestAssert.Equal(AgentSessionState.Blocked, merged.Repos[0].EffectiveState);
        TestAssert.Equal(1, merged.Repos[0].BadgeCount);
        TestAssert.Equal(2, merged.Repos[0].ActiveSessionCount);

        dock.Clock.UtcNow = T0.AddSeconds(6);
        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s3\",\"state\":\"blocked\",\"parentSessionId\":\"s1\"}");
        var child = dock.Snapshot();
        TestAssert.Equal(1, child.Repos[0].BadgeCount);
        TestAssert.Equal(3, child.Repos[0].ActiveSessionCount);
    }

    public static async Task DismissAllClearsEverything()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostNotify("{\"title\":\"t\",\"text\":\"a\",\"repo\":\"repo-a\"}");
        await dock.PostState("{\"repo\":\"repo-b\",\"sessionId\":\"s1\",\"state\":\"blocked\"}");
        TestAssert.Equal(2, dock.Snapshot().Repos.Count);

        var dismissed = dock.Store.DismissAll();
        TestAssert.Equal(DockMode.Hidden, dismissed.Mode);
        TestAssert.Equal(0, dock.Snapshot().Repos.Count);

        dock.Clock.UtcNow = T0.AddSeconds(1);
        await dock.PostState("{\"repo\":\"repo-b\",\"sessionId\":\"s1\",\"state\":\"blocked\"}");
        var revived = dock.Snapshot();
        TestAssert.Equal(1, revived.Repos.Count);
        TestAssert.Equal(1, revived.Repos[0].BadgeCount);
    }

    public static async Task UrgentReposSortBeforeWorkingByRecency()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostState("{\"repo\":\"repo-w\",\"sessionId\":\"s1\",\"state\":\"working\"}");
        dock.Clock.UtcNow = T0.AddSeconds(1);
        await dock.PostState("{\"repo\":\"repo-b\",\"sessionId\":\"s1\",\"state\":\"blocked\"}");
        dock.Clock.UtcNow = T0.AddSeconds(2);
        await dock.PostState("{\"repo\":\"repo-e\",\"sessionId\":\"s1\",\"state\":\"error\"}");
        dock.Clock.UtcNow = T0.AddSeconds(3);
        await dock.PostState("{\"repo\":\"repo-x\",\"sessionId\":\"s1\",\"state\":\"working\"}");

        var snapshot = dock.Snapshot();
        TestAssert.Equal(4, snapshot.Repos.Count);
        TestAssert.Equal("repo-e", snapshot.Repos[0].RepoKey);
        TestAssert.Equal("repo-b", snapshot.Repos[1].RepoKey);
        // Same urgency group orders by most recent activity first.
        TestAssert.Equal("repo-x", snapshot.Repos[2].RepoKey);
        TestAssert.Equal("repo-w", snapshot.Repos[3].RepoKey);
    }

    public static async Task OverflowPromotesAfterExpiry()
    {
        await using var dock = await Dock.StartAsync(new AppConfig(MaxVisible: 2));

        await dock.PostNotify("{\"title\":\"t\",\"text\":\"a\",\"repo\":\"repo-a\"}");
        dock.Clock.UtcNow = T0.AddSeconds(1);
        await dock.PostNotify("{\"title\":\"t\",\"text\":\"b\",\"repo\":\"repo-b\"}");
        dock.Clock.UtcNow = T0.AddSeconds(2);
        await dock.PostNotify("{\"title\":\"t\",\"text\":\"c\",\"repo\":\"repo-c\"}");

        var capped = dock.Snapshot();
        TestAssert.Equal(2, capped.Repos.Count);
        TestAssert.Equal(1, capped.OverflowCount);
        TestAssert.Equal("repo-c", capped.Repos[0].RepoKey);
        TestAssert.Equal("repo-b", capped.Repos[1].RepoKey);

        dock.Clock.UtcNow = T0.AddSeconds(38);
        var promoted = dock.Snapshot();
        TestAssert.Equal(2, promoted.Repos.Count);
        TestAssert.Equal(0, promoted.OverflowCount);
    }

    public static async Task BlockedHeartbeatAddsBadgeOnce()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"blocked\"}");
        TestAssert.Equal(1, dock.Snapshot().Repos[0].BadgeCount);

        dock.Clock.UtcNow = T0.AddSeconds(30);
        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"blocked\"}");
        TestAssert.Equal(1, dock.Snapshot().Repos[0].BadgeCount);
    }

    public static async Task LegacyNotifyFieldsUseGlobalExpiry()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        var legacy = await dock.PostNotify(
            "{\"title\":\"t\",\"text\":\"done\",\"position\":\"bottom-right\",\"persistent\":true,\"durationMs\":90000}");
        TestAssert.Equal(HttpStatusCode.Accepted, legacy.StatusCode);
        TestAssert.Equal(1, dock.Snapshot().Repos.Count);

        // durationMs is ignored; the global shrink+retention window still applies.
        dock.Clock.UtcNow = T0.AddSeconds(38);
        var hidden = dock.Snapshot();
        TestAssert.Equal(0, hidden.Repos.Count);
        TestAssert.Equal(DockMode.Hidden, hidden.Mode);
    }

    private sealed class Dock : IAsyncDisposable
    {
        private readonly LocalHttpServer _server;
        private readonly HttpClient _client;

        private Dock(DockStateStore store, FakeClock clock, LocalHttpServer server, HttpClient client)
        {
            Store = store;
            Clock = clock;
            _server = server;
            _client = client;
        }

        public DockStateStore Store { get; }

        public FakeClock Clock { get; }

        public static async Task<Dock> StartAsync(AppConfig config)
        {
            var clock = new FakeClock { UtcNow = T0 };
            var store = new DockStateStore(config, clock);
            var port = FreeTcpPort();
            var server = new LocalHttpServer(
                new LocalHttpServerOptions(port),
                new NotificationNormalizer(),
                new DockStateStoreSink(store));
            await server.StartAsync();
            var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            return new Dock(store, clock, server, client);
        }

        public Task<HttpResponseMessage> PostState(string json) => _client.PostAsync("/state", Json(json));

        public Task<HttpResponseMessage> PostNotify(string json) => _client.PostAsync("/notify", Json(json));

        public DockSnapshot Snapshot() => Store.GetSnapshot();

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _server.DisposeAsync();
        }
    }

    private sealed class DockStateStoreSink : INotificationSink
    {
        private readonly DockStateStore _store;

        public DockStateStoreSink(DockStateStore store) => _store = store;

        public Task ShowAsync(NormalizedNotification notification, CancellationToken cancellationToken)
        {
            _store.RecordNotification(notification);
            return Task.CompletedTask;
        }

        public Task ReportStateAsync(StateReportRequest state, CancellationToken cancellationToken)
        {
            _store.RecordState(state);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; }
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static int FreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
