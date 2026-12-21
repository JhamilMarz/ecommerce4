using System.Diagnostics;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Platform.Web.ErrorLog;
using Platform.Web.Health;
using Platform.Web.Logging;
using Platform.Web.Messaging;
using Platform.Web.Problems;

namespace Platform.Web;

/// <summary>
/// Entry points every host calls once: <see cref="AddPlatformWeb"/> for services and
/// <see cref="UsePlatformWeb"/> for the request pipeline. New cross-cutting features plug in here.
/// </summary>
public static class PlatformWebExtensions
{
    private const string RequestActivityName = "Platform.Web.Request";

    /// <summary>
    /// Registers the platform web services (logging, Problem Details, error log, <see cref="TimeProvider"/>,
    /// Mediator pipeline behaviors). The host itself calls the generated <c>AddMediator</c>, with scoped lifetime.
    /// </summary>
    public static IServiceCollection AddPlatformWeb(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddPlatformLogging();
        services.AddProblemDetails(options => options.CustomizeProblemDetails = ProblemDetailsEnricher.Enrich);
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddPlatformErrorLog();
        services.AddPlatformHealth();

        // Registration order is execution order: logging is outermost, so it also sees validation failures.
        services.TryAddEnumerable(
        [
            ServiceDescriptor.Singleton(typeof(IPipelineBehavior<,>), typeof(FailureLoggingBehavior<,>)),
            ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>)),
        ]);

        return services;
    }

    /// <summary>
    /// Says which database this host cannot work without: <c>/health/ready</c> answers 503 while the database of
    /// the connection string <paramref name="connectionStringName"/> is down or the string is missing.
    /// </summary>
    public static IServiceCollection AddRequiredDatabase(
        this IServiceCollection services,
        string connectionStringName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionStringName);

        return services.AddDatabaseCheck(
            $"database:{connectionStringName}",
            connectionStringName,
            HealthStatus.Unhealthy);
    }

    /// <summary>
    /// Adds the platform middleware to the request pipeline and maps the anonymous health endpoints
    /// <c>/health/live</c> and <c>/health/ready</c>. <paramref name="app"/> must also map endpoints, as a
    /// <see cref="WebApplication"/> does.
    /// </summary>
    public static IApplicationBuilder UsePlatformWeb(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var endpoints = app as IEndpointRouteBuilder
            ?? throw new ArgumentException("The health endpoints need an endpoint route builder.", nameof(app));

        // Guarantees a W3C activity per request, so every response can carry a traceId.
        app.Use(static async (context, next) =>
        {
            if (Activity.Current is not null)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            using var activity = new Activity(RequestActivityName);
            activity.SetIdFormat(ActivityIdFormat.W3C);
            activity.Start();
            await next(context).ConfigureAwait(false);
        });

        // Outside the exception handler: its log gets the scope and the final status is known.
        app.UseMiddleware<RequestLoggingMiddleware>();

        app.UseExceptionHandler();

        // Only runs for 4xx/5xx responses without a body, so responses already written are left alone.
        app.UseStatusCodePages(static context =>
        {
            var httpContext = context.HttpContext;
            var problem = PlatformProblems.ForStatus(httpContext.Response.StatusCode);
            return new PlatformProblemResult(problem).ExecuteAsync(httpContext);
        });

        endpoints.MapPlatformHealth();

        return app;
    }
}
