using OrchardCore.ContentManagement.Handlers;

namespace SahulatGharTakCMS.CacheWebhook;

/// <summary>
/// Schedules a website cache purge when published content changes.
/// Menu entries (LinkMenuItem and the other menu types) are content items, so the same
/// events cover main-menu and page menus. Draft saves do not.
/// </summary>
public sealed class CmsCacheWebhookContentHandler : ContentHandlerBase
{
    private readonly CmsCacheWebhookDispatcher _dispatcher;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<CmsCacheWebhookContentHandler> _logger;

    public CmsCacheWebhookContentHandler(
        CmsCacheWebhookDispatcher dispatcher,
        IHttpContextAccessor httpContextAccessor,
        ILogger<CmsCacheWebhookContentHandler> logger)
    {
        _dispatcher = dispatcher;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    public override Task PublishedAsync(PublishContentContext context)
    {
        Schedule();
        return Task.CompletedTask;
    }

    public override Task UnpublishedAsync(PublishContentContext context)
    {
        Schedule();
        return Task.CompletedTask;
    }

    public override Task RemovedAsync(RemoveContentContext context)
    {
        Schedule();
        return Task.CompletedTask;
    }

    private void Schedule()
    {
        if (!_dispatcher.IsEnabled)
        {
            return;
        }

        try
        {
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext is null)
            {
                _dispatcher.NotifyContentChanged();
                return;
            }

            // The shell scope commits the content session after the pipeline returns,
            // and OnCompleted runs after that. The purge then waits out the debounce window.
            httpContext.Response.OnCompleted(static state =>
            {
                ((CmsCacheWebhookDispatcher)state!).NotifyContentChanged();
                return Task.CompletedTask;
            }, _dispatcher);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not schedule the CMS cache webhook after the request. Queuing it immediately.");
            try
            {
                _dispatcher.NotifyContentChanged();
            }
            catch (Exception notifyEx)
            {
                _logger.LogWarning(notifyEx, "Could not queue the CMS cache webhook.");
            }
        }
    }
}
