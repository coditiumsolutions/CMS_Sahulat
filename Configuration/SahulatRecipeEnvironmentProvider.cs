using OrchardCore.Recipes.Services;

namespace SahulatGharTakCMS.Configuration;

/// <summary>
/// Exposes <see cref="ConfigurationKey"/> to recipes as <c>parameters('OpenIdClientSecret')</c>.
/// The value is read from configuration (environment variable <c>Sahulat__OpenIdClientSecret</c>
/// or user secrets). It is never written into a recipe file.
/// </summary>
public sealed class SahulatRecipeEnvironmentProvider : IRecipeEnvironmentProvider
{
    public const string ParameterName = "OpenIdClientSecret";
    public const string ConfigurationKey = "Sahulat:OpenIdClientSecret";

    private readonly IConfiguration _configuration;

    public SahulatRecipeEnvironmentProvider(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public int Order => 100;

    public Task PopulateEnvironmentAsync(IDictionary<string, object> environment)
    {
        var secret = ResolveSecret(_configuration);
        if (!string.IsNullOrWhiteSpace(secret))
        {
            environment[ParameterName] = secret;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Host environment variables are not always visible on the tenant
    /// <see cref="IConfiguration"/> used while a recipe runs. Read the process
    /// environment first so AutoSetup and the admin recipe runner see the same value.
    /// </summary>
    public static string? ResolveSecret(IConfiguration configuration)
    {
        var secret = Environment.GetEnvironmentVariable("Sahulat__OpenIdClientSecret");
        if (string.IsNullOrWhiteSpace(secret))
        {
            secret = configuration[ConfigurationKey];
        }

        secret = secret?.Trim();
        return string.IsNullOrEmpty(secret) ? null : secret;
    }
}
