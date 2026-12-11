using System.Net.Http.Json;
using System.Text.Json;

namespace SahulatGharTakCMS.CacheWebhook;

/// <summary>
/// Posts to the website cache-purge endpoint after content changes.
/// Bursts share one call: a new signal restarts a short quiet period, then one POST runs.
/// The HTTP call never runs on the request that saved the content.
/// </summary>
public sealed class CmsCacheWebhookDispatcher : BackgroundService
{
    public const string HttpClientName = "Sahulat.CacheWebhook";
    public const string SecretHeaderName = "X-Cms-Webhook-Secret";
    public const string PublishedEvent = "published";
    public const string UnpublishedEvent = "unpublished";
    public const string RemovedEvent = "removed";
    public const string UrlConfigurationKey = "Sahulat:CacheWebhook:Url";
    public const string SecretConfigurationKey = "Sahulat:CacheWebhook:Secret";
    public const string UrlEnvironmentVariable = "Sahulat__CacheWebhook__Url";
    public const string SecretEnvironmentVariable = "Sahulat__CacheWebhook__Secret";

    public static readonly TimeSpan DebounceWindow = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(3);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<CmsCacheWebhookDispatcher> _logger;
    private static readonly JsonSerializerOptions NoticeJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly SemaphoreSlim _signal = new(0);
    private readonly object _pendingGate = new();
    private readonly string? _url;
    private readonly string? _secret;
    private string? _pendingContentType;
    private string? _pendingContentItemId;
    private string? _pendingEvent;
    private int _pendingCount;

    public CmsCacheWebhookDispatcher(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<CmsCacheWebhookDispatcher> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        // The process environment is the deployment source of truth (systemd EnvironmentFile).
        // Host configuration still sees those variables; the explicit read matches the OpenID secret.
        _url = FirstNonEmpty(
            Environment.GetEnvironmentVariable(UrlEnvironmentVariable),
            configuration[UrlConfigurationKey]);
        _secret = FirstNonEmpty(
            Environment.GetEnvironmentVariable(SecretEnvironmentVariable),
            configuration[SecretConfigurationKey]);
        IsEnabled = _url is not null && _secret is not null;
    }

    public bool IsEnabled { get; }

    /// <summary>
    /// Queue a purge. Safe to call many times; the background loop collapses them into one POST
    /// that describes the most recent change.
    /// </summary>
    public void NotifyContentChanged(string eventName, string? contentType, string? contentItemId)
    {
        if (!IsEnabled)
        {
            return;
        }

        lock (_pendingGate)
        {
            _pendingEvent = eventName;
            _pendingContentType = contentType;
            _pendingContentItemId = contentItemId;
            _pendingCount++;
        }

        try
        {
            _signal.Release();
        }
        catch (ObjectDisposedException)
        {
            // Host is stopping. Dropping the signal cannot roll back the content save.
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!IsEnabled)
        {
            return;
        }

        if (!IsAbsoluteHttpUrl(_url))
        {
            _logger.LogWarning(
                "CMS cache webhook URL is not an absolute http or https URL. Purge calls are skipped.");
            return;
        }

        _logger.LogInformation("CMS cache webhook is enabled for {Target}.", TargetForLog());

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await _signal.WaitAsync(stoppingToken).ConfigureAwait(false);

                while (!stoppingToken.IsCancellationRequested)
                {
                    while (_signal.Wait(0))
                    {
                    }

                    await Task.Delay(DebounceWindow, stoppingToken).ConfigureAwait(false);

                    if (_signal.CurrentCount == 0)
                    {
                        break;
                    }
                }

                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                await SendAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown during the quiet period.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CMS cache webhook dispatcher stopped unexpectedly.");
        }
    }

    public override void Dispose()
    {
        _signal.Dispose();
        base.Dispose();
    }

    private async Task SendAsync(CancellationToken stoppingToken)
    {
        var target = TargetForLog();
        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, _url);
            try
            {
                if (!request.Headers.TryAddWithoutValidation(SecretHeaderName, _secret))
                {
                    _logger.LogWarning(
                        "CMS cache webhook secret was rejected as a header value. The call to {Target} was skipped.",
                        target);
                    return;
                }
            }
            catch (Exception)
            {
                // The header exception can echo the secret. Do not log it.
                _logger.LogWarning(
                    "CMS cache webhook secret was rejected as a header value. The call to {Target} was skipped.",
                    target);
                return;
            }

            var notice = TakePending();
            if (notice is null)
            {
                return;
            }

            request.Content = JsonContent.Create(notice, options: NoticeJson);
            using var response = await client.SendAsync(request, stoppingToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation(
                    "CMS cache webhook notified {Target} ({StatusCode}) for {Event} {ContentType} {ContentItemId} ({Count} changes).",
                    target,
                    (int)response.StatusCode,
                    ForLog(notice.Event),
                    ForLog(notice.ContentType),
                    ForLog(notice.ContentItemId),
                    notice.Count);
                return;
            }

            _logger.LogWarning(
                "CMS cache webhook to {Target} returned {StatusCode}.",
                target,
                (int)response.StatusCode);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is stopping.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CMS cache webhook call to {Target} failed.", target);
        }
    }

    private PurgeNotice? TakePending()
    {
        lock (_pendingGate)
        {
            if (_pendingCount == 0 || string.IsNullOrEmpty(_pendingEvent))
            {
                return null;
            }

            var notice = new PurgeNotice(_pendingContentType, _pendingContentItemId, _pendingEvent, _pendingCount);
            _pendingEvent = null;
            _pendingContentType = null;
            _pendingContentItemId = null;
            _pendingCount = 0;
            return notice;
        }
    }

    /// <summary>
    /// A field that is the webhook secret itself must not reach the log.
    /// </summary>
    private string? ForLog(string? value)
    {
        if (string.IsNullOrEmpty(value) || string.Equals(value, _secret, StringComparison.Ordinal))
        {
            return null;
        }

        return value;
    }

    private string TargetForLog()
    {
        if (!Uri.TryCreate(_url, UriKind.Absolute, out var uri))
        {
            return "the configured cache webhook URL";
        }

        var port = uri.IsDefaultPort ? string.Empty : ":" + uri.Port;
        return $"{uri.Scheme}://{uri.Host}{port}{uri.AbsolutePath}";
    }

    private static bool IsAbsoluteHttpUrl(string? url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private static string? FirstNonEmpty(string? primary, string? fallback)
    {
        var value = Normalize(primary) ?? Normalize(fallback);
        return value;
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    /// <summary>
    /// Matches <c>CmsCachePurgeNotice</c> on the website. <c>count</c> is extra;
    /// System.Text.Json there ignores properties that are not on the model.
    /// </summary>
    private sealed record PurgeNotice(string? ContentType, string? ContentItemId, string Event, int Count);
}
