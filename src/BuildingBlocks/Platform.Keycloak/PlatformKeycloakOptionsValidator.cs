using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Platform.Keycloak;

/// <summary>Fails startup with the full key of every missing or invalid <see cref="PlatformKeycloakOptions"/> value.</summary>
internal sealed class PlatformKeycloakOptionsValidator(IHostEnvironment environment)
    : IValidateOptions<PlatformKeycloakOptions>
{
    private const string Prefix = PlatformKeycloakOptions.SectionName + ":";

    public ValidateOptionsResult Validate(string? name, PlatformKeycloakOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Messages name keys only: a value may be a secret, also when it is under the wrong key.
        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            failures.Add($"{Prefix}{nameof(options.BaseUrl)} is required: the URL of Keycloak.");
        }
        else if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)
            || url.UserInfo.Length > 0
            || url.Query.Length > 0
            || url.Fragment.Length > 0)
        {
            failures.Add(
                $"{Prefix}{nameof(options.BaseUrl)} must be an absolute http or https URL without user, query or fragment.");
        }
        else if (url.Scheme != Uri.UriSchemeHttps && !environment.IsDevelopment())
        {
            failures.Add($"{Prefix}{nameof(options.BaseUrl)} must use https outside Development.");
        }

        if (string.IsNullOrWhiteSpace(options.Realm))
        {
            failures.Add($"{Prefix}{nameof(options.Realm)} is required.");
        }
        else if (options.Realm is "." or ".." || options.Realm.AsSpan().ContainsAny('/', '\\'))
        {
            failures.Add($"{Prefix}{nameof(options.Realm)} must be a realm name, not a path.");
        }

        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            failures.Add($"{Prefix}{nameof(options.ClientId)} is required.");
        }

        if (string.IsNullOrWhiteSpace(options.ClientSecret))
        {
            failures.Add($"{Prefix}{nameof(options.ClientSecret)} is required.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
