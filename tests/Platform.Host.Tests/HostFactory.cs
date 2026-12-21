using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Platform.Host.Tests;

/// <summary>
/// Host for tests. It clears the <c>Ops</c> connection string, so a developer's user secret never
/// points a test at the development stack; a test that needs a database sets one from Platform.Testing.
/// </summary>
public sealed class HostFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseSetting("ConnectionStrings:Ops", string.Empty);
    }
}
