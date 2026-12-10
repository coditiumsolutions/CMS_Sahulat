using System.Text.Json.Nodes;
using OpenIddict.Abstractions;
using OrchardCore.OpenId.Abstractions.Descriptors;
using OrchardCore.OpenId.Abstractions.Managers;
using OrchardCore.Recipes.Models;
using OrchardCore.Recipes.Services;

namespace SahulatGharTakCMS.Configuration;

/// <summary>
/// Creates or updates the confidential client the MVC site uses
/// (<c>grant_type=client_credentials</c>, no scope parameter).
/// A missing secret skips the step so setup can finish; set the secret afterwards
/// in the admin UI or re-run the Sahulat OpenID Client recipe.
/// </summary>
public sealed class SahulatOpenIdClientStep : NamedRecipeStepHandler
{
    public const string RecipeStepName = "SahulatOpenIdClient";
    public const string DefaultClientId = "sahulat-mvc-headless";
    public const string DefaultRole = "HeadlessClient";

    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SahulatOpenIdClientStep> _logger;

    public SahulatOpenIdClientStep(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<SahulatOpenIdClientStep> logger)
        : base(RecipeStepName)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task HandleAsync(RecipeExecutionContext context)
    {
        var clientId = ReadString(context.Step, "ClientId") ?? DefaultClientId;
        var displayName = ReadString(context.Step, "DisplayName") ?? "Sahulat MVC headless client";
        var role = ReadString(context.Step, "Role") ?? DefaultRole;
        // Setup passes only its own properties into recipe parameters, so the
        // [js: parameters('OpenIdClientSecret')] expression is empty on first install
        // unless a later admin recipe run populated it. Fall back to the process environment.
        var secret = ReadString(context.Step, "ClientSecret")
            ?? SahulatRecipeEnvironmentProvider.ResolveSecret(_configuration);

        var applicationManager = _serviceProvider.GetService<IOpenIdApplicationManager>();
        if (applicationManager is null)
        {
            throw new InvalidOperationException(
                "The OpenID application manager is not registered. Enable OrchardCore.OpenId.Management before the SahulatOpenIdClient step.");
        }

        var existing = await applicationManager.FindByClientIdAsync(clientId);
        if (string.IsNullOrEmpty(secret))
        {
            if (existing is null)
            {
                _logger.LogWarning(
                    "OpenID client {ClientId} was not created because no client secret was supplied. Set Sahulat:OpenIdClientSecret (environment variable Sahulat__OpenIdClientSecret) and run the Sahulat OpenID Client recipe, or create the confidential client in the admin UI (Security > OpenID Connect > Management > Applications). Do not commit the secret.",
                    clientId);
            }
            else
            {
                _logger.LogInformation(
                    "OpenID client {ClientId} already exists and no new secret was supplied, so it was left unchanged.",
                    clientId);
            }

            return;
        }

        if (existing is null)
        {
            var descriptor = BuildDescriptor(clientId, displayName, role, secret);
            await applicationManager.CreateAsync(descriptor);
            _logger.LogInformation("Created OpenID client {ClientId} for the client credentials flow.", clientId);
            return;
        }

        var merged = new OpenIdApplicationDescriptor();
        await applicationManager.PopulateAsync(merged, existing);
        ApplySettings(merged, clientId, displayName, role, secret);
        await applicationManager.UpdateAsync(existing, merged);
        _logger.LogInformation("Updated OpenID client {ClientId}.", clientId);
    }

    private static OpenIdApplicationDescriptor BuildDescriptor(string clientId, string displayName, string role, string secret)
    {
        var descriptor = new OpenIdApplicationDescriptor();
        ApplySettings(descriptor, clientId, displayName, role, secret);
        return descriptor;
    }

    private static void ApplySettings(OpenIdApplicationDescriptor descriptor, string clientId, string displayName, string role, string secret)
    {
        descriptor.ClientId = clientId;
        descriptor.DisplayName = displayName;
        descriptor.ClientType = OpenIddictConstants.ClientTypes.Confidential;
        descriptor.ConsentType = OpenIddictConstants.ConsentTypes.Implicit;
        descriptor.ClientSecret = secret;
        descriptor.Permissions.Add(OpenIddictConstants.Permissions.Endpoints.Token);
        descriptor.Permissions.Add(OpenIddictConstants.Permissions.GrantTypes.ClientCredentials);
        descriptor.Roles.Add(role);
    }

    private static string? ReadString(JsonObject step, string name)
    {
        if (step[name] is not JsonValue value)
        {
            return null;
        }

        if (!value.TryGetValue<string>(out var text))
        {
            return null;
        }

        text = text.Trim();
        return text.Length == 0 ? null : text;
    }
}
