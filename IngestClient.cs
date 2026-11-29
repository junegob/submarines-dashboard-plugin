using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SubmarinesDashboard;

public sealed record IngestSendRequest(
    string BaseUrl,
    string Token,
    IngestPayload Payload,
    TimeSpan Timeout);

public sealed record IngestSendResult(
    bool Success,
    int Attempts,
    int? StatusCode,
    bool CreatedFc,
    int Accepted,
    int Skipped,
    string? Error)
{
    public static IngestSendResult Failed(int attempts, int? statusCode, string error) =>
        new(false, attempts, statusCode, false, 0, 0, error);
}

/// <summary>Transport seam so reporting can be tested without network access.</summary>
public interface IIngestTransport
{
    Task<IngestSendResult> SendAsync(IngestSendRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Posts v1 payloads to <c>{baseUrl}/api/v1/ingest</c> with a bearer token.
/// At most three attempts with exponential backoff. The token is never logged.
/// </summary>
public sealed class IngestClient : IIngestTransport, IDisposable
{
    public const int MaxAttempts = 3;
    private static readonly TimeSpan DefaultRetryBaseDelay = TimeSpan.FromMilliseconds(500);

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly TimeSpan _retryBaseDelay;
    private readonly Action<string>? _log;

    public IngestClient(HttpClient? httpClient = null, TimeSpan? retryBaseDelay = null, Action<string>? log = null)
    {
        _httpClient = httpClient ?? new HttpClient();
        _ownsHttpClient = httpClient is null;
        _retryBaseDelay = retryBaseDelay ?? DefaultRetryBaseDelay;
        _log = log;
    }

    public async Task<IngestSendResult> SendAsync(IngestSendRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return IngestSendResult.Failed(0, null, "ingest token is not configured");
        }

        if (!TryBuildEndpoint(request.BaseUrl, out var endpoint))
        {
            return IngestSendResult.Failed(0, null, "base URL is not a valid absolute http(s) URL");
        }

        var json = JsonSerializer.Serialize(request.Payload, IngestJson.Options);
        var lastError = "request failed";
        var attemptsMade = 0;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            attemptsMade = attempt;
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.Token);
                message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(request.Timeout);

                using var response = await _httpClient
                    .SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);

                var status = (int)response.StatusCode;

                if (response.StatusCode == HttpStatusCode.OK)
                {
                    var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                    return ParseSuccess(body, attempt, status);
                }

                lastError = $"HTTP {status}";

                if (!IsRetryable(response.StatusCode) || attempt == MaxAttempts)
                {
                    _log?.Invoke($"Ingest attempt {attempt} failed: {lastError}");
                    return IngestSendResult.Failed(attempt, status, lastError);
                }

                _log?.Invoke($"Ingest attempt {attempt} failed: {lastError}; retrying");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastError = "request timed out";
                _log?.Invoke($"Ingest attempt {attempt} timed out");
            }
            catch (HttpRequestException ex)
            {
                lastError = "network error: " + ex.Message;
                _log?.Invoke($"Ingest attempt {attempt} network error ({ex.GetType().Name})");
            }

            if (attempt < MaxAttempts)
            {
                try
                {
                    await Task.Delay(GetBackoff(attempt), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        return IngestSendResult.Failed(attemptsMade, null, lastError);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private TimeSpan GetBackoff(int attempt)
    {
        var factor = Math.Pow(2, attempt - 1);
        return TimeSpan.FromMilliseconds(_retryBaseDelay.TotalMilliseconds * factor);
    }

    private static bool IsRetryable(HttpStatusCode status) =>
        (int)status >= 500 || status == HttpStatusCode.RequestTimeout || status == HttpStatusCode.TooManyRequests;

    private static bool TryBuildEndpoint(string baseUrl, out Uri endpoint)
    {
        endpoint = null!;
        if (!Uri.TryCreate(baseUrl?.Trim(), UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        if (!Uri.TryCreate(parsed.AbsoluteUri.TrimEnd('/') + "/api/v1/ingest", UriKind.Absolute, out var built))
        {
            return false;
        }

        endpoint = built;
        return true;
    }

    private static IngestSendResult ParseSuccess(string body, int attempt, int status)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<IngestResponseEnvelope>(body, IngestJson.Options);
            if (envelope?.Data is null)
            {
                return IngestSendResult.Failed(attempt, status, "response was missing the data object");
            }

            return new IngestSendResult(
                true,
                attempt,
                status,
                envelope.Data.CreatedFc,
                envelope.Data.Accepted,
                envelope.Data.Skipped,
                null);
        }
        catch (JsonException)
        {
            return IngestSendResult.Failed(attempt, status, "response body was not valid JSON");
        }
    }

    private sealed class IngestResponseEnvelope
    {
        [JsonPropertyName("data")]
        public IngestResponseData? Data { get; init; }
    }

    private sealed class IngestResponseData
    {
        [JsonPropertyName("createdFc")]
        public bool CreatedFc { get; init; }

        [JsonPropertyName("accepted")]
        public int Accepted { get; init; }

        [JsonPropertyName("skipped")]
        public int Skipped { get; init; }
    }
}
