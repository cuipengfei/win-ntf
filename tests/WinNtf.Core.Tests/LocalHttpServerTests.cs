using WinNtf.Core;
using WinNtf.Core.Docking;
using WinNtf.Server;

namespace WinNtf.Core.Tests;

public static class LocalHttpServerTests
{
    public static async Task ConstructorRejectsNonLoopbackHost()
    {
        TestAssert.Throws<ArgumentException>(() => new LocalHttpServer(
            new LocalHttpServerOptions(9876, "0.0.0.0"),
            new NotificationNormalizer(),
            new CapturingSink()));
        await Task.CompletedTask;
    }

    public static async Task HealthReturnsOk()
    {
        var port = FreeTcpPort();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            new CapturingSink());
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var response = await client.GetAsync("/health");
        var body = await response.Content.ReadAsStringAsync();

        TestAssert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        TestAssert.Equal("ok", body);
    }

    public static async Task NotifyInvokesSinkWithNormalizedNotification()
    {
        var port = FreeTcpPort();
        var sink = new CapturingSink();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            sink);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var response = await client.PostAsync("/notify", Json("{\"title\":\"t\",\"text\":\"**done**\",\"variant\":\"success\"}"));

        TestAssert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        TestAssert.NotNull(sink.Last);
        TestAssert.Equal("t", sink.Last!.Title);
        TestAssert.Equal("done", sink.Last.Text);
        TestAssert.Equal("#4ADE80", sink.Last.Color);
    }

    public static async Task NotifyRejectsEmptyText()
    {
        var port = FreeTcpPort();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            new CapturingSink());
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var response = await client.PostAsync("/notify", Json("{\"text\":\"   \"}"));

        TestAssert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }


    public static async Task NotifyAcceptsLowercaseVariant()
    {
        var port = FreeTcpPort();
        var sink = new CapturingSink();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            sink);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var response = await client.PostAsync("/notify", Json("{\"title\":\"t\",\"text\":\"done\",\"variant\":\"success\"}"));

        TestAssert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        TestAssert.NotNull(sink.Last);
        TestAssert.Equal(NotificationVariant.Success, sink.Last!.Variant);
    }


    public static async Task NotifyAcceptsKebabCasePosition()
    {
        var port = FreeTcpPort();
        var sink = new CapturingSink();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            sink);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var response = await client.PostAsync("/notify", Json("{\"title\":\"t\",\"text\":\"done\",\"position\":\"bottom-right\"}"));

        TestAssert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        TestAssert.NotNull(sink.Last);
        TestAssert.Equal(NotificationPosition.BottomRight, sink.Last!.Position);
    }

    public static async Task NotifyRejectsOversizedPayload()
    {
        var port = FreeTcpPort();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            new CapturingSink());
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var largeText = new string('x', (int)LocalHttpServer.MaxRequestBodyBytes + 1024);
        var response = await client.PostAsync("/notify", Json("{\"text\":\"" + largeText + "\"}"));

        TestAssert.Equal(System.Net.HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    public static async Task NotifyRejectsShortBody()
    {
        var port = FreeTcpPort();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            new CapturingSink());
        await server.StartAsync();

        using var client = new System.Net.Sockets.TcpClient();
        await client.ConnectAsync(System.Net.IPAddress.Loopback, port);
        await using var stream = client.GetStream();
        var request = System.Text.Encoding.ASCII.GetBytes(
            "POST /notify HTTP/1.1\r\n" +
            "Host: 127.0.0.1\r\n" +
            "Content-Type: application/json\r\n" +
            "Content-Length: 64\r\n" +
            "Connection: close\r\n" +
            "\r\n" +
            "{\"text\":\"short\"}");
        await stream.WriteAsync(request);
        client.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);

        var buffer = new byte[512];
        var read = await stream.ReadAsync(buffer);
        var response = System.Text.Encoding.ASCII.GetString(buffer, 0, read);

        TestAssert.True(response.StartsWith("HTTP/1.1 400 Bad Request", StringComparison.Ordinal));
    }

    public static async Task StateForwardsCaseInsensitiveStateToSink()
    {
        var port = FreeTcpPort();
        var sink = new CapturingSink();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            sink);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var response = await client.PostAsync(
            "/state",
            Json("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"WoRkInG\",\"seq\":3,\"app\":\"omp\"}"));

        TestAssert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        TestAssert.Equal("{\"status\":\"accepted\"}", await response.Content.ReadAsStringAsync());
        TestAssert.NotNull(sink.LastState);
        TestAssert.Equal("win-ntf", sink.LastState!.Repo);
        TestAssert.Equal("s1", sink.LastState.SessionId);
        TestAssert.Equal(AgentSessionState.Working, sink.LastState.State);
        TestAssert.Equal(3, sink.LastState.Seq);
        TestAssert.Equal("omp", sink.LastState.App);
    }

    public static async Task StateAcceptsUnknownAndClosedValues()
    {
        var port = FreeTcpPort();
        var sink = new CapturingSink();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            sink);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var unknown = await client.PostAsync(
            "/state",
            Json("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"UnKnOwN\"}"));
        TestAssert.Equal(System.Net.HttpStatusCode.Accepted, unknown.StatusCode);
        TestAssert.NotNull(sink.LastState);
        TestAssert.Equal(AgentSessionState.Unknown, sink.LastState!.State);

        var closed = await client.PostAsync(
            "/state",
            Json("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"closed\"}"));
        TestAssert.Equal(System.Net.HttpStatusCode.Accepted, closed.StatusCode);
        TestAssert.NotNull(sink.LastState);
        TestAssert.Equal(AgentSessionState.Closed, sink.LastState!.State);
    }

    public static async Task StateRejectsMissingRequiredFields()
    {
        var port = FreeTcpPort();
        var sink = new CapturingSink();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            sink);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var missingRepo = await client.PostAsync("/state", Json("{\"sessionId\":\"s1\",\"state\":\"working\"}"));
        TestAssert.Equal(System.Net.HttpStatusCode.BadRequest, missingRepo.StatusCode);
        TestAssert.Equal("{\"error\":\"repo is required\"}", await missingRepo.Content.ReadAsStringAsync());

        var blankSession = await client.PostAsync("/state", Json("{\"repo\":\"win-ntf\",\"sessionId\":\"  \",\"state\":\"working\"}"));
        TestAssert.Equal(System.Net.HttpStatusCode.BadRequest, blankSession.StatusCode);

        var missingState = await client.PostAsync("/state", Json("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\"}"));
        TestAssert.Equal(System.Net.HttpStatusCode.BadRequest, missingState.StatusCode);
        TestAssert.Null(sink.LastState);
    }

    public static async Task StateRejectsInvalidStateValue()
    {
        var port = FreeTcpPort();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            new CapturingSink());
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var unknownName = await client.PostAsync("/state", Json("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"paused\"}"));
        TestAssert.Equal(System.Net.HttpStatusCode.BadRequest, unknownName.StatusCode);

        var integerEnum = await client.PostAsync("/state", Json("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":1}"));
        TestAssert.Equal(System.Net.HttpStatusCode.BadRequest, integerEnum.StatusCode);
    }

    public static async Task StateRejectsNumericAndCompoundStateValues()
    {
        var port = FreeTcpPort();
        var sink = new CapturingSink();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            sink);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var one = await client.PostAsync("/state", Json("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"1\"}"));
        TestAssert.Equal(System.Net.HttpStatusCode.BadRequest, one.StatusCode);

        var seven = await client.PostAsync("/state", Json("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"7\"}"));
        TestAssert.Equal(System.Net.HttpStatusCode.BadRequest, seven.StatusCode);

        var compound = await client.PostAsync("/state", Json("{\"repo\":\"win-ntf\",\"sessionId\":\"s1\",\"state\":\"working,blocked\"}"));
        TestAssert.Equal(System.Net.HttpStatusCode.BadRequest, compound.StatusCode);
        TestAssert.Null(sink.LastState);
    }

    public static async Task StateRejectsBadJson()
    {
        var port = FreeTcpPort();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            new CapturingSink());
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var response = await client.PostAsync("/state", Json("{\"repo\":\"win-ntf\""));

        TestAssert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        TestAssert.Equal("{\"error\":\"Invalid JSON\"}", await response.Content.ReadAsStringAsync());
    }

    public static async Task StateRejectsOversizedPayload()
    {
        var port = FreeTcpPort();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            new CapturingSink());
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var largeText = new string('x', (int)LocalHttpServer.MaxRequestBodyBytes + 1024);
        var response = await client.PostAsync("/state", Json("{\"repo\":\"r\",\"sessionId\":\"s\",\"state\":\"working\",\"pad\":\"" + largeText + "\"}"));

        TestAssert.Equal(System.Net.HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    public static async Task OversizedRequestsRespondBeforeUploadCompletes()
    {
        var port = FreeTcpPort();
        var sink = new CapturingSink();
        await using var server = new LocalHttpServer(
            new LocalHttpServerOptions(port),
            new NotificationNormalizer(),
            sink);
        await server.StartAsync();

        var body = new byte[(int)LocalHttpServer.MaxRequestBodyBytes * 8];
        foreach (var path in new[] { "/notify", "/state" })
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var client = new System.Net.Sockets.TcpClient { SendBufferSize = 4096 };
            await client.ConnectAsync(System.Net.IPAddress.Loopback, port, timeout.Token);
            await using var stream = client.GetStream();
            var headers = System.Text.Encoding.ASCII.GetBytes(
                $"POST {path} HTTP/1.1\r\n" +
                "Host: 127.0.0.1\r\n" +
                "Content-Type: application/json\r\n" +
                $"Content-Length: {body.Length}\r\n" +
                "Connection: close\r\n" +
                "\r\n");
            await stream.WriteAsync(headers, timeout.Token);

            using var reader = new StreamReader(stream, System.Text.Encoding.ASCII, leaveOpen: true);
            var response = await reader.ReadToEndAsync(timeout.Token);
            TestAssert.True(response.StartsWith("HTTP/1.1 413 Payload Too Large\r\n", StringComparison.Ordinal));

            await stream.WriteAsync(body, timeout.Token);
            client.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);
        }

        TestAssert.Null(sink.Last);
        TestAssert.Null(sink.LastState);

        using var healthTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var httpClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var health = await httpClient.GetAsync("/health", healthTimeout.Token);
        var healthBody = await health.Content.ReadAsStringAsync(healthTimeout.Token);
        TestAssert.Equal(System.Net.HttpStatusCode.OK, health.StatusCode);
        TestAssert.Equal("ok", healthBody);
    }

    private static StringContent Json(string json) => new(json, System.Text.Encoding.UTF8, "application/json");

    private static int FreeTcpPort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class CapturingSink : INotificationSink
    {
        public NormalizedNotification? Last { get; private set; }
        public StateReportRequest? LastState { get; private set; }

        public Task ShowAsync(NormalizedNotification notification, CancellationToken cancellationToken)
        {
            Last = notification;
            return Task.CompletedTask;
        }

        public Task ReportStateAsync(StateReportRequest state, CancellationToken cancellationToken)
        {
            LastState = state;
            return Task.CompletedTask;
        }
    }
}
