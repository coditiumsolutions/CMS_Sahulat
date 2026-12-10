using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using OrchardCore.ContentManagement.Handlers;
using OrchardCore.Logging;
using OrchardCore.Recipes;
using OrchardCore.Recipes.Services;
using SahulatGharTakCMS.CacheWebhook;
using SahulatGharTakCMS.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseNLogHost();

// Default when neither ASPNETCORE_URLS nor Kestrel endpoints are configured.
// systemd and launchSettings set ASPNETCORE_URLS=http://127.0.0.1:5081 and that value wins.
var configuredUrls = builder.Configuration["ASPNETCORE_URLS"] ?? builder.Configuration["urls"];
var hasKestrelEndpoints = builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Any();
if (string.IsNullOrWhiteSpace(configuredUrls) && !hasKestrelEndpoints)
{
    builder.WebHost.UseUrls("http://127.0.0.1:5081");
}

// nginx on this machine terminates TLS and forwards the public host and scheme.
// The app itself listens on HTTP localhost only (see Kestrel / ASPNETCORE_URLS).
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto |
        ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    options.KnownProxies.Add(IPAddress.Loopback);
    options.KnownProxies.Add(IPAddress.IPv6Loopback);
    options.ForwardLimit = 1;
});

builder.Services
    .AddOrchardCms()
    .AddSetupFeatures("OrchardCore.AutoSetup")
    .ConfigureServices(services =>
    {
        services.AddRecipeExecutionStep<SahulatOpenIdClientStep>();
        services.AddScoped<IRecipeEnvironmentProvider, SahulatRecipeEnvironmentProvider>();
        services.AddScoped<IContentHandler, CmsCacheWebhookContentHandler>();
        // Page menus link to in-page headings (/about#story). Keep id and class.
        services.ConfigureHtmlSanitizer(sanitizer =>
        {
            sanitizer.AllowedAttributes.Add("id");
            sanitizer.AllowedAttributes.Add("class");
        });
    });

builder.Services.AddHttpContextAccessor();
builder.Services
    .AddHttpClient(CmsCacheWebhookDispatcher.HttpClientName, client =>
    {
        client.Timeout = CmsCacheWebhookDispatcher.RequestTimeout;
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = CmsCacheWebhookDispatcher.RequestTimeout,
    })
    .RedactLoggedHeaders(new[] { CmsCacheWebhookDispatcher.SecretHeaderName });
builder.Services.AddSingleton<CmsCacheWebhookDispatcher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<CmsCacheWebhookDispatcher>());

var app = builder.Build();

app.UseForwardedHeaders();
app.UseOrchardCore();

app.Run();

public partial class Program
{
}
