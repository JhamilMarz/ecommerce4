using Platform.Modules.Identity.Users;

namespace Platform.Modules.Identity.Features;

/// <summary>A user of the tenant, as the API returns it. Holds personal data: never log it.</summary>
/// <param name="Id">User id.</param>
/// <param name="Email">Email, or null.</param>
/// <param name="FirstName">First name, or null.</param>
/// <param name="LastName">Last name, or null.</param>
/// <param name="Locale">Language, or null.</param>
/// <param name="TimeZone">Time zone as stored, not validated; or null.</param>
/// <param name="Enabled">Whether the user can sign in.</param>
/// <param name="Pending">Whether the user still has to set a credential.</param>
/// <param name="CreatedAt">Creation time, UTC.</param>
internal sealed record UserResponse(
    Guid Id,
    string? Email,
    string? FirstName,
    string? LastName,
    string? Locale,
    string? TimeZone,
    bool Enabled,
    bool Pending,
    DateTimeOffset CreatedAt)
{
    public static UserResponse From(TenantUser user) => new(
        user.Id,
        user.Email,
        user.FirstName,
        user.LastName,
        user.Locale,
        user.TimeZone,
        user.Enabled,
        user.Pending,
        user.CreatedAt);
}
