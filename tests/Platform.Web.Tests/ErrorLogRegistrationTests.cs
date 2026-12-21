using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Platform.Web.ErrorLog;

namespace Platform.Web.Tests;

public sealed class ErrorLogRegistrationTests
{
    [Theory]
    [InlineData("Capacity", "0")]
    [InlineData("BatchSize", "0")]
    [InlineData("BatchSize", "5000")]
    [InlineData("FlushInterval", "00:00:00")]
    public async Task Startup_InvalidOptions_Fails(string key, string value)
    {
        await Assert.ThrowsAsync<OptionsValidationException>(() => TestApp.StartAsync(
            _ => { },
            configure: builder => builder.Configuration[$"Platform:ErrorLog:{key}"] = value));
    }

    [Fact]
    public async Task Host_BackgroundJobRecords_EntryStoredOnShutdown()
    {
        var store = new FakeErrorLogStore();
        await using var app = await TestApp.StartAsync(
            _ => { },
            configure: builder =>
            {
                builder.Configuration["Platform:ErrorLog:BatchSize"] = "50";
                builder.Configuration["Platform:ServiceName"] = "billing";
                builder.Services.AddSingleton<IErrorLogStore>(store);
            });
        var options = app.Services.GetRequiredService<IOptions<ErrorLogOptions>>().Value;

        app.Services.GetRequiredService<IErrorLog>().Record(new UnexpectedError("JOBS.FAILED", new TimeoutException("slow")));
        await app.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(50, options.BatchSize);
        var entry = Assert.Single(await store.NextAttemptAsync());
        Assert.Equal("billing", entry.Service);
        Assert.Equal("JOBS.FAILED", entry.Code);
    }
}
