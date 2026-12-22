using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Results;
using Platform.Web.ErrorLog;
using Platform.Web.Problems;

namespace Platform.MultiTenancy;

/// <summary>
/// Provisions the schema of the tenant of the request before the endpoint runs. Requests without tenant pass
/// unchanged. A failure gives 500 Problem Details and an error log entry; nothing is marked ready.
/// </summary>
internal sealed partial class TenantSchemaMiddleware<TContext>(
    RequestDelegate next,
    TenantSchemaProvisioner<TContext> provisioner,
    IErrorLog errorLog,
    ILogger<TenantSchemaMiddleware<TContext>> logger)
    where TContext : DbContext
{
    public async Task InvokeAsync(HttpContext httpContext, ITenantContext tenantContext)
    {
        var tenant = tenantContext.Tenant;
        if (tenant is null)
        {
            await next(httpContext).ConfigureAwait(false);
            return;
        }

        try
        {
            await provisioner.EnsureAsync(tenant, httpContext.RequestAborted).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (httpContext.RequestAborted.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            LogFailed(logger, exception, tenant.Id, tenant.Schema);
            errorLog.Record(new UnexpectedError(GeneralErrorCodes.Unexpected, exception)
            {
                TenantId = tenant.Id,
                Method = httpContext.Request.Method,
                Path = (httpContext.Request.PathBase + httpContext.Request.Path).Value,
            });
            await UnexpectedProblem.WriteAsync(httpContext).ConfigureAwait(false);
            return;
        }

        await next(httpContext).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Provisioning schema {Schema} of tenant {TenantId} failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid tenantId, string schema);
}
