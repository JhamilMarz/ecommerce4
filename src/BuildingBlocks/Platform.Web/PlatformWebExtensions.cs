using System.Diagnostics;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Web.ErrorLog;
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

        // Registration order is execution order: logging is outermost, so it also sees validation failures.
        services.TryAddEnumerable(
        [
            ServiceDescriptor.Singleton(typeof(IPipelineBehavior<,>), typeof(FailureLoggingBehavior<,>)),
            ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>)),
        ]);

        return services;
    }

    /// <summary>Adds the platform middleware to the request pipeline.</summary>
    public static IApplicationBuilder UsePlatformWeb(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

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

        return app;
    }
}
