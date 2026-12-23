using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Platform.Modules.Identity.Users;

/// <summary>Fails startup with the full key of every missing or invalid <see cref="PlatformIdentityOptions"/> value.</summary>
internal sealed class PlatformIdentityOptionsValidator(IHostEnvironment environment)
    : IValidateOptions<PlatformIdentityOptions>
{
    private const string Prefix = PlatformIdentityOptions.SectionName + ":";

    private static readonly TimeSpan _minLifetime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _maxLifetime = TimeSpan.FromDays(30);

    public ValidateOptionsResult Validate(string? name, PlatformIdentityOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.InvitationClientId))
        {
            failures.Add($"{Prefix}{nameof(options.InvitationClientId)} is required.");
        }

        if (string.IsNullOrWhiteSpace(options.InvitationRedirectUri))
        {
            failures.Add($"{Prefix}{nameof(options.InvitationRedirectUri)} is required.");
        }
        else if (!Uri.TryCreate(options.InvitationRedirectUri, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || uri.UserInfo.Length > 0
            || uri.Fragment.Length > 0)
        {
            failures.Add(
                $"{Prefix}{nameof(options.InvitationRedirectUri)} must be an absolute http or https URL without user or fragment.");
        }
        else if (uri.Scheme != Uri.UriSchemeHttps && !environment.IsDevelopment())
        {
            failures.Add($"{Prefix}{nameof(options.InvitationRedirectUri)} must use https outside Development.");
        }

        if (options.InvitationLifetime < _minLifetime || options.InvitationLifetime > _maxLifetime)
        {
            failures.Add($"{Prefix}{nameof(options.InvitationLifetime)} must be from 1 minute to 30 days.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
