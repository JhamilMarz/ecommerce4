using Microsoft.AspNetCore.Http;

namespace Platform.Web.Caching;

/// <summary>
/// Makes every response carry <c>no-store</c> in <c>Cache-Control</c>, so no proxy or browser keeps personal
/// data. The header is checked when the response starts: a value without <c>no-store</c> is replaced, one with
/// it (health checks, exception handler) is kept. It must stay before whatever writes the header, because
/// these callbacks run last-first.
/// </summary>
internal sealed class NoStoreMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(
            static state =>
            {
                var headers = ((HttpResponse)state).Headers;
                if (!headers.CacheControl.ToString().Contains("no-store", StringComparison.OrdinalIgnoreCase))
                {
                    headers.CacheControl = "no-store";
                }

                return Task.CompletedTask;
            },
            context.Response);

        return next(context);
    }
}
