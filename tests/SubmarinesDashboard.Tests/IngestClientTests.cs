using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Xunit;

namespace SubmarinesDashboard.Tests;

public sealed class IngestClientTests
{
    private static IngestSendRequest Request(string token = "super-secret-token", string baseUrl = "https://backend.test/base") =>
        new(
            baseUrl,
            token,
            new IngestPayload
            {
                BatchId = "batch-1",
                CapturedAt = DateTimeOffset.UnixEpoch,
                Fc = new IngestFreeCompany { Name = "Crimson Fleet", World = "Ragnarok", Character = "Aether Sailor" },
                Submarines =
                [
                    new IngestSubmarine
                    {
                        Slot = 1,
                        Name = "Nautilus",
                        Rank = 10,
                        CeruleumTanks = 1,
                        RepairKits = 2,
                    },
                ],
            },
            TimeSpan.FromSeconds(5));

    [Fact]
    public async Task Posts_to_the_v1_ingest_endpoint_with_a_bearer_token()
    {
        Uri? seenUri = null;
        AuthenticationHeaderValue? seenAuth = null;
        var handler = new StubHandler(request =>
        {
            seenUri = request.RequestUri;
            seenAuth = request.Headers.Authorization;
            return Json(HttpStatusCode.OK, """{"data":{"createdFc":true,"accepted":2,"skipped":1}}""");
        });

        using var client = new IngestClient(new HttpClient(handler), TimeSpan.Zero);
        var result = await client.SendAsync(Request(), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(new Uri("https://backend.test/base/api/v1/ingest"), seenUri);
        Assert.Equal("Bearer", seenAuth?.Scheme);
        Assert.Equal("super-secret-token", seenAuth?.Parameter);
        Assert.True(result.CreatedFc);
        Assert.Equal(2, result.Accepted);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(1, result.Attempts);
    }

    [Fact]
    public async Task Retries_server_errors_up_to_three_attempts()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        using var client = new IngestClient(new HttpClient(handler), TimeSpan.Zero);
        var result = await client.SendAsync(Request(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(3, handler.Calls);
        Assert.Equal(3, result.Attempts);
        Assert.Equal(500, result.StatusCode);
    }

    [Fact]
    public async Task Does_not_retry_unauthorized_requests()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));

        using var client = new IngestClient(new HttpClient(handler), TimeSpan.Zero);
        var result = await client.SendAsync(Request(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(401, result.StatusCode);
    }

    [Fact]
    public async Task Empty_token_makes_no_request()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, """{"data":{"createdFc":false,"accepted":1,"skipped":0}}"""));

        using var client = new IngestClient(new HttpClient(handler), TimeSpan.Zero);
        var result = await client.SendAsync(Request(token: "  "), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Invalid_base_url_makes_no_request()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

        using var client = new IngestClient(new HttpClient(handler), TimeSpan.Zero);
        var result = await client.SendAsync(Request(baseUrl: "ftp://backend.test"), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Malformed_success_body_is_reported_as_failure()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, "not json"));

        using var client = new IngestClient(new HttpClient(handler), TimeSpan.Zero);
        var result = await client.SendAsync(Request(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("JSON", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Token_never_appears_in_logs()
    {
        var logs = new List<string>();
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        using var client = new IngestClient(new HttpClient(handler), TimeSpan.Zero, logs.Add);
        await client.SendAsync(Request(), CancellationToken.None);

        Assert.NotEmpty(logs);
        Assert.All(logs, entry => Assert.DoesNotContain("super-secret-token", entry, StringComparison.Ordinal));
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_responder(request));
        }
    }
}
