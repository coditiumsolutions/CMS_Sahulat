using OrchardCore.ContentManagement;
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
        Schedule(CmsCacheWebhookDispatcher.PublishedEvent, context.ContentItem);
        return Task.CompletedTask;
    }

    public override Task UnpublishedAsync(PublishContentContext context)
    {
        Schedule(CmsCacheWebhookDispatcher.UnpublishedEvent, context.ContentItem);
        return Task.CompletedTask;
    }

    public override Task RemovedAsync(RemoveContentContext context)
    {
        Schedule(CmsCacheWebhookDispatcher.RemovedEvent, context.ContentItem);
        return Task.CompletedTask;
    }

    private void Schedule(string eventName, ContentItem? contentItem)
    {
        if (!_dispatcher.IsEnabled)
        {
            return;
        }

        var contentType = contentItem?.ContentType;
        var contentItemId = contentItem?.ContentItemId;
        try
        {
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext is null)
            {
                _dispatcher.NotifyContentChanged(eventName, contentType, contentItemId);
                return;
            }

            // The shell scope commits the content session after the pipeline returns,
            // and OnCompleted runs after that. The purge then waits out the debounce window.
            // Several items in one request each queue a notice; the dispatcher keeps the last one.
            httpContext.Response.OnCompleted(static state =>
            {
                var scheduled = (ScheduledNotice)state!;
                scheduled.Dispatcher.NotifyContentChanged(scheduled.EventName, scheduled.ContentType, scheduled.ContentItemId);
                return Task.CompletedTask;
            }, new ScheduledNotice(_dispatcher, eventName, contentType, contentItemId));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not schedule the CMS cache webhook after the request. Queuing it immediately.");
            try
            {
                _dispatcher.NotifyContentChanged(eventName, contentType, contentItemId);
            }
            catch (Exception notifyEx)
            {
                _logger.LogWarning(notifyEx, "Could not queue the CMS cache webhook.");
            }
        }
    }

    private sealed record ScheduledNotice(
        CmsCacheWebhookDispatcher Dispatcher,
        string EventName,
        string? ContentType,
        string? ContentItemId);
}
