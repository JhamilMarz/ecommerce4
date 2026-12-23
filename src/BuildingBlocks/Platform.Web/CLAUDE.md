# Platform.Web

HTTP and host plumbing shared by every service: Problem Details, exception handling, request logging, error log, health, module composition, Mediator pipeline behaviors. Rules: [docs/errors.md](../../../docs/errors.md), [ADR-0006](../../../docs/adr/0006-error-handling.md), [ADR-0007](../../../docs/adr/0007-logging-tracing.md).

## Public API
Host (`Program.cs`), in this order:
```csharp
builder.Services.AddPlatformWeb();                    // logging, Problem Details, error log, health, TimeProvider, behaviors
builder.Services.AddPlatformAuth();                   // Platform.Auth, after AddPlatformWeb
builder.Services.AddRequiredDatabase("Platform");     // /health/ready = 503 without this database
builder.Services.AddModules(builder.Configuration, modules);
builder.Services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped); // generated; the host calls it
var app = builder.Build();
app.UsePlatformWeb();                                 // middleware, no-store on all responses, /health/live, /health/ready
app.UsePlatformAuth();                                // Platform.Auth: authentication + authorization
app.MapModules();
```

- `IModule`: `Name`, `AddServices(services, configuration)`, `MapEndpoints(endpoints)`. Names are unique, ignoring case. `AddModules` (once per host) and `MapModules`.
- `ResultProblemExtensions.ToProblem(this Result)`: failed result → Problem Details with the status of its `ErrorType`. Endpoints always return `ToProblem()`, never their own `TypedResults.Problem`: `instance` and `traceId` would be missing.
- Exceptions: `UsePlatformWeb` handles every one (500 + error log; after the response started: error log + connection abort). An `IExceptionHandler` of the host never runs. Other blocks' middleware that catch a failure itself call `UnexpectedProblem.WriteAsync(httpContext)` (same 500 `GENERAL.UNEXPECTED` body as the handler) and record the error log themselves.
- Internal extension point `IRequestIdentitySource` (visible to `Platform.Auth`): `RequestIdentityMiddleware` puts `TenantId`/`UserId` in the log scope; without a source, none. A log written outside it (slow request warning) opens `logger.BeginRequestIdentityScope(context)`.
- `IErrorLog.Record(new UnexpectedError(code, exception) { TenantId = ... })`: queues an unexpected error; never blocks, never throws. Use it outside requests too.
- `PlatformService`: `Name`, `BeginLogScope(logger)` for background work. Options: `Platform:ErrorLog`, `Platform:RequestLogging`, `Platform:ServiceName`.

```csharp
// endpoint: expected failures are results, not exceptions
var result = await mediator.Send(command, ct);      // command: CreateTenantCommand
return result.IsFailure ? result.ToProblem() : TypedResults.Ok(result.Value);
```

Automatic in the Mediator pipeline (registered by `AddPlatformWeb`, nothing to add): `ValidationBehavior` runs the module's FluentValidation `IValidator<T>` before the handler and returns a `ValidationError`; `FailureLoggingBehavior` logs the error code of failed results, never their content.

## Not here
- Module error codes (module `Domain/`), database access (`Platform.Persistence`), authentication (`Platform.Auth`), permission manifests ([ADR-0011](../../../docs/adr/0011-module-manifest.md), later epic).
- Personal data in logs: no message content; routes, not paths; exception logs carry type + stack, never the message (don't pass the exception to `ILogger`). The error log keeps paths and the full exception (access-controlled, see docs/errors.md). `PathFreeLoggerFactory` drops every `Microsoft.AspNetCore.*` entry with a `Path`, `QueryString` or `SourceValue` value (and Kestrel's bad request text), at every level: there is no "Request starting/finished" line.
- `RequestContextMiddleware` stays first in `UsePlatformWeb`: W3C activity + `Service` log scope for all later logs.

## Test
`dotnet test tests/Platform.Web.Tests` (needs Docker).
