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
        TestAssert.Equal(1, snapshot.Rows.Count);
        TestAssert.Equal(AgentSessionState.Working, snapshot.Rows[0].State);

        var unknown = await dock.PostState("{\"repo\":\"win-ntf\",\"sessionId\":\"s2\",\"state\":\"unknown\"}");
        TestAssert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
        TestAssert.Equal(2, dock.Snapshot().Rows.Count);

        // closed removes the row and never renders as one.
        var closed = await dock.PostState("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"closed\"}");
        TestAssert.Equal(HttpStatusCode.Accepted, closed.StatusCode);
        var afterClose = dock.Snapshot();
        TestAssert.Equal(1, afterClose.Rows.Count);
        TestAssert.Equal("s2", afterClose.Rows[0].SessionId);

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

    public static async Task RepoNamesMergeIntoSessionRow()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostNotify("{\"title\":\"oc: win-ntf\",\"text\":\"a\"}");
        await dock.PostNotify("{\"title\":\"🤖 cc: win-ntf\",\"text\":\"b\"}");
        var merged = dock.Snapshot();
        TestAssert.Equal(1, merged.Rows.Count);
        TestAssert.Equal("win-ntf", merged.Rows[0].RepoKey);

        await dock.PostState("{\"repo\":\"WIN-NTF\",\"sessionId\":\"s1\",\"state\":\"working\"}");
        // The session row replaces the pending legacy temp row for the same repo.
        var snapshot = dock.Snapshot();
        TestAssert.Equal(1, snapshot.Rows.Count);
        TestAssert.Equal("s1", snapshot.Rows[0].SessionId);
        TestAssert.Equal("win-ntf", snapshot.Rows[0].RepoKey);
    }

    public static async Task LegacyNotifyTimerLifecycle()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        var legacy = await dock.PostNotify("{\"title\":\"t\",\"text\":\"done\",\"position\":\"bottom-right\",\"persistent\":true,\"durationMs\":90000}");
        TestAssert.Equal(HttpStatusCode.Accepted, legacy.StatusCode);
        var expanded = dock.Snapshot();
        TestAssert.Equal(DockMode.Expanded, expanded.Mode);
        TestAssert.Equal(1, expanded.Rows.Count);
        TestAssert.Null(expanded.Rows[0].SessionId);

        dock.Clock.UtcNow = T0.AddSeconds(8);
        TestAssert.Equal(DockMode.Compact, dock.Snapshot().Mode);

        // durationMs is ignored; the global 8s Compact + 30s EdgeBar window applies.
        dock.Clock.UtcNow = T0.AddSeconds(38);
        var bar = dock.Snapshot();
        TestAssert.Equal(DockMode.EdgeBar, bar.Mode);
        TestAssert.Equal(0, bar.Rows.Count);
    }

    public static async Task SameRepoTwoRootSessionsAndCloseOne()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"working\"}");
        dock.Clock.UtcNow = T0.AddSeconds(1);
        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s2\",\"state\":\"blocked\"}");
        var merged = dock.Snapshot();
        TestAssert.Equal(2, merged.Rows.Count);
        TestAssert.Equal("s2", merged.Rows[0].SessionId);
        TestAssert.Equal(AgentSessionState.Blocked, merged.Rows[0].State);
        TestAssert.Equal("s1", merged.Rows[1].SessionId);
        TestAssert.Equal(AgentSessionState.Working, merged.Rows[1].State);

        dock.Clock.UtcNow = T0.AddSeconds(2);
        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s2\",\"state\":\"closed\"}");
        var afterClose = dock.Snapshot();
        TestAssert.Equal(1, afterClose.Rows.Count);
        TestAssert.Equal("s1", afterClose.Rows[0].SessionId);
        TestAssert.Equal(AgentSessionState.Working, afterClose.Rows[0].State);
    }

    public static async Task HeartbeatKeepsRowAliveAndChangeWakesEdgeBar()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"done\"}");
        dock.Clock.UtcNow = T0.AddSeconds(8);
        TestAssert.Equal(DockMode.Compact, dock.Snapshot().Mode);

        dock.Clock.UtcNow = T0.AddSeconds(38);
        var bar = dock.Snapshot();
        // The done row survives via heartbeats while the dock rests as an auto EdgeBar.
        TestAssert.Equal(DockMode.EdgeBar, bar.Mode);
        TestAssert.Equal(1, bar.Rows.Count);

        dock.Clock.UtcNow = T0.AddSeconds(40);
        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"done\"}");
        TestAssert.Equal(DockMode.EdgeBar, dock.Snapshot().Mode);

        dock.Clock.UtcNow = T0.AddSeconds(50);
        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"working\"}");
        var woken = dock.Snapshot();
        TestAssert.Equal(DockMode.Expanded, woken.Mode);
        TestAssert.Equal(AgentSessionState.Working, woken.Rows[0].State);
    }

    public static async Task ClosedRemovesRowAndLateSeqIgnored()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"working\",\"seq\":1}");
        dock.Clock.UtcNow = T0.AddSeconds(10);
        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"closed\",\"seq\":5}");
        TestAssert.Equal(0, dock.Snapshot().Rows.Count);

        dock.Clock.UtcNow = T0.AddSeconds(11);
        var late = await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"working\",\"seq\":3}");
        TestAssert.Equal(HttpStatusCode.Accepted, late.StatusCode);
        TestAssert.Equal(0, dock.Snapshot().Rows.Count);

        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"working\",\"seq\":7}");
        var revived = dock.Snapshot();
        TestAssert.Equal(1, revived.Rows.Count);
        TestAssert.Equal(AgentSessionState.Working, revived.Rows[0].State);
    }

    public static async Task ManualEdgeBarStaysAcrossActivity()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"done\"}");
        dock.Clock.UtcNow = T0.AddSeconds(2);
        TestAssert.Equal(DockMode.EdgeBar, dock.Store.CollapseToEdgeBar().Mode);

        dock.Clock.UtcNow = T0.AddSeconds(5);
        await dock.PostState("{\"repo\":\"repo-a\",\"sessionId\":\"s1\",\"state\":\"working\"}");
        TestAssert.Equal(DockMode.EdgeBar, dock.Snapshot().Mode);

        dock.Clock.UtcNow = T0.AddSeconds(7);
        await dock.PostNotify("{\"title\":\"t\",\"text\":\"b\",\"repo\":\"repo-b\"}");
        var notified = dock.Snapshot();
        TestAssert.Equal(DockMode.EdgeBar, notified.Mode);
        TestAssert.Equal(2, notified.Rows.Count);

        dock.Clock.UtcNow = T0.AddSeconds(8);
        var expanded = dock.Store.ExpandFromEdgeBar();
        TestAssert.Equal(DockMode.Expanded, expanded.Mode);
    }

    public static async Task DismissAllClearsToEdgeBar()
    {
        await using var dock = await Dock.StartAsync(new AppConfig());

        await dock.PostNotify("{\"title\":\"t\",\"text\":\"a\",\"repo\":\"repo-a\"}");
        await dock.PostState("{\"repo\":\"repo-b\",\"sessionId\":\"s1\",\"state\":\"blocked\"}");
        TestAssert.Equal(2, dock.Snapshot().Rows.Count);

        var dismissed = dock.Store.DismissAll();
        TestAssert.Equal(DockMode.EdgeBar, dismissed.Mode);
        TestAssert.Equal(0, dock.Snapshot().Rows.Count);

        dock.Clock.UtcNow = T0.AddSeconds(1);
        await dock.PostState("{\"repo\":\"repo-b\",\"sessionId\":\"s1\",\"state\":\"blocked\"}");
        var revived = dock.Snapshot();
        TestAssert.Equal(1, revived.Rows.Count);
        TestAssert.Equal(AgentSessionState.Blocked, revived.Rows[0].State);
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
