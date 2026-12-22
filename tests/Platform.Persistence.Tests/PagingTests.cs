using System.Collections.Concurrent;
using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Platform.SharedKernel.Results;
using Platform.Testing;

namespace Platform.Persistence.Tests;

public sealed class PagingTests(PostgresFixture postgres)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1, new[] { 1, 2 })]
    [InlineData(2, new[] { 3, 4 })]
    [InlineData(3, new[] { 5 })]
    [InlineData(4, new int[0])]
    [InlineData(int.MaxValue, new int[0])]
    public async Task ToPageAsync_Page_ReturnsItsItemsAndTheTotal(int number, int[] expected)
    {
        await using var context = await CreateContextAsync([]);

        var page = await context.Items
            .OrderBy(item => item.Id)
            .ToPageAsync(new PageRequest(number, 2), item => item.Id, Cancellation);

        Assert.Equal(expected, page.Items);
        Assert.Equal((number, 2, 5), (page.Number, page.PageSize, page.Total));
    }

    [Fact]
    public async Task ToPageAsync_RunsOneCountAndOnePageQuery()
    {
        var commands = new ConcurrentQueue<string>();
        await using var context = await CreateContextAsync(commands);
        commands.Clear();

        await context.Items
            .OrderBy(item => item.Id)
            .ToPageAsync(new PageRequest(2, 2), item => item.Name, Cancellation);

        Assert.Collection(
            commands,
            count => Assert.Contains("count(*)", count, StringComparison.Ordinal),
            page =>
            {
                Assert.Contains("ORDER BY", page, StringComparison.Ordinal);
                Assert.Contains("LIMIT", page, StringComparison.Ordinal);
                Assert.Contains("OFFSET", page, StringComparison.Ordinal);
            });
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task ToPageAsync_UnvalidatedRequest_Throws(int number, int pageSize)
    {
        await using var context = await CreateContextAsync([]);
        var query = context.Items.OrderBy(item => item.Id);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => query.ToPageAsync(new PageRequest(number, pageSize), item => item.Id, Cancellation));
    }

    [Theory]
    [InlineData(0, 20, nameof(IPageRequest.Page))]
    [InlineData(1, 0, nameof(IPageRequest.PageSize))]
    [InlineData(1, 101, nameof(IPageRequest.PageSize))]
    public void PageRequestRules_OutOfRange_FailsWithTheCode(int number, int pageSize, string property)
    {
        var result = new ListItemsValidator().Validate(new ListItems(number, pageSize));

        var failure = Assert.Single(result.Errors);
        Assert.Equal(property, failure.PropertyName);
        Assert.Equal(ValidationErrorCodes.OutOfRange, failure.ErrorCode);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(int.MaxValue, 100)]
    public void PageRequestRules_Limits_AreValid(int number, int pageSize) =>
        Assert.True(new ListItemsValidator().Validate(new ListItems(number, pageSize)).IsValid);

    [Fact]
    public void Page_SerializesToCamelCaseWithFourFields()
    {
        var json = JsonSerializer.Serialize(new Page<int>([7], 2, 1, 3), JsonSerializerOptions.Web);

        Assert.Equal("""{"items":[7],"page":2,"pageSize":1,"total":3}""", json);
    }

    [Theory]
    [InlineData("/items", "1/20")]
    [InlineData("/items?page=3", "3/20")]
    [InlineData("/items?pageSize=0&page=0", "0/0")]
    public async Task PageRequest_BindsQueryParametersWithDefaults(string url, string expected)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();
        app.MapGet("/items", ([AsParameters] PageRequest request) => $"{request.Page}/{request.PageSize}");
        await app.StartAsync(Cancellation);
        using var client = app.GetTestClient();

        Assert.Equal(expected, await client.GetStringAsync(new Uri(url, UriKind.Relative), Cancellation));
    }

    private async Task<AlphaDbContext> CreateContextAsync(ConcurrentQueue<string> commands)
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        var options = new DbContextOptionsBuilder<AlphaDbContext>()
            .UseNpgsql(connectionString)
            .LogTo(
                (eventId, _) => eventId == RelationalEventId.CommandExecuted,
                data => commands.Enqueue(((CommandExecutedEventData)data).Command.CommandText))
            .Options;
        var context = new AlphaDbContext(options);
        await context.Database.EnsureCreatedAsync(Cancellation);
        context.Items.AddRange(Enumerable.Range(1, 5).Select(id => new Item { Id = id, Name = $"item {id}" }));
        await context.SaveChangesAsync(Cancellation);
        return context;
    }

    private sealed record ListItems(int Page, int PageSize) : IPageRequest;

    private sealed class ListItemsValidator : AbstractValidator<ListItems>
    {
        public ListItemsValidator() => this.AddPageRequestRules();
    }
}
