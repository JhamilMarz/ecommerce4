using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Platform.Auth;

/// <summary>Fails startup with the full key of every missing or invalid <see cref="PlatformAuthOptions"/> value.</summary>
internal sealed class PlatformAuthOptionsValidator(IHostEnvironment environment) : IValidateOptions<PlatformAuthOptions>
{
    private const string AuthorityKey = PlatformAuthOptions.SectionName + ":" + nameof(PlatformAuthOptions.Authority);
    private const string AudienceKey = PlatformAuthOptions.SectionName + ":" + nameof(PlatformAuthOptions.Audience);

    private const string TtlKey = PlatformAuthOptions.SectionName + ":" + nameof(PlatformAuthOptions.PermissionCacheTtl);

    public ValidateOptionsResult Validate(string? name, PlatformAuthOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.Authority))
        {
            failures.Add($"{AuthorityKey} is required: the realm URL of the token issuer.");
        }
        else if (!Uri.TryCreate(options.Authority, UriKind.Absolute, out var authority)
            || (authority.Scheme != Uri.UriSchemeHttps && authority.Scheme != Uri.UriSchemeHttp))
        {
            failures.Add($"{AuthorityKey} must be an absolute http or https URL.");
        }
        else if (authority.Scheme != Uri.UriSchemeHttps && !environment.IsDevelopment())
        {
            failures.Add($"{AuthorityKey} must use https outside Development.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add($"{AudienceKey} is required: the audience of the access tokens.");
        }

        if (options.PermissionCacheTtl <= TimeSpan.Zero)
        {
            failures.Add($"{TtlKey} must be greater than zero.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
