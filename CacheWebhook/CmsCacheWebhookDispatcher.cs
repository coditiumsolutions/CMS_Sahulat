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
    public const string UrlConfigurationKey = "Sahulat:CacheWebhook:Url";
    public const string SecretConfigurationKey = "Sahulat:CacheWebhook:Secret";
    public const string UrlEnvironmentVariable = "Sahulat__CacheWebhook__Url";
    public const string SecretEnvironmentVariable = "Sahulat__CacheWebhook__Secret";

    public static readonly TimeSpan DebounceWindow = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(3);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<CmsCacheWebhookDispatcher> _logger;
    private readonly SemaphoreSlim _signal = new(0);
    private readonly string? _url;
    private readonly string? _secret;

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
    /// Queue a purge. Safe to call many times; the background loop collapses them into one POST.
    /// </summary>
    public void NotifyContentChanged()
    {
        if (!IsEnabled)
        {
            return;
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

            using var response = await client.SendAsync(request, stoppingToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation(
                    "CMS cache webhook notified {Target} ({StatusCode}).",
                    target,
                    (int)response.StatusCode);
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
}
