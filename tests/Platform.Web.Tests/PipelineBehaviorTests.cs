using FluentValidation;
using FluentValidation.Results;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Results;

namespace Platform.Web.Tests;

/// <summary>Runs fixture messages through the generated mediator and the behaviors of AddPlatformWeb.</summary>
public sealed class PipelineBehaviorTests
{
    private const string Secret = "jane-doe";

    [Fact]
    public async Task Should_ReturnErrorsOfEveryValidator_When_MessageIsInvalid()
    {
        await using var app = new Pipeline(services => services
            .AddSingleton<IValidator<SaveFixture>>(Validator<SaveFixture>(v => v.RuleFor(m => m.Name).NotEmpty()))
            .AddSingleton<IValidator<SaveFixture>>(Validator<SaveFixture>(v =>
            {
                v.RuleFor(m => m.Name).NotNull().MinimumLength(3);
                v.RuleFor(m => m.Address.Street).MaximumLength(2);
            })));

        var result = await app.SendAsync(new SaveFixture(string.Empty, new FixtureAddress("long")));

        var error = Assert.IsType<ValidationError>(result.Error);
        Assert.Equal(2, error.Errors.Count);
        Assert.Equal([ValidationErrorCodes.Required, ValidationErrorCodes.Invalid], error.Errors["name"]);
        Assert.Equal([ValidationErrorCodes.MaxLength], error.Errors["address.street"]);
        Assert.Equal(0, app.Probe.Calls);
    }

    [Fact]
    public async Task Should_ReturnTypedFailure_When_MessageReturnsValue()
    {
        await using var app = new Pipeline(services => services
            .AddSingleton<IValidator<GetFixture>>(Validator<GetFixture>(v => v.RuleFor(m => m.Id).GreaterThan(0))));

        Result<int> invalid = await app.SendAsync(new GetFixture(0));
        Result<int> valid = await app.SendAsync(new GetFixture(7));

        var error = Assert.IsType<ValidationError>(invalid.Error);
        Assert.Equal([ValidationErrorCodes.OutOfRange], error.Errors["id"]);
        Assert.Equal(7, valid.Value);
        Assert.Equal(1, app.Probe.Calls);
    }

    [Fact]
    public async Task Should_RunHandler_When_MessageHasNoValidator()
    {
        await using var app = new Pipeline();

        var result = await app.SendAsync(new SaveFixture(string.Empty, new FixtureAddress(string.Empty)));

        Assert.True(result.IsSuccess);
        Assert.Equal(1, app.Probe.Calls);
        Assert.Empty(app.Logs.Entries);
    }

    [Fact]
    public async Task Should_SkipBehaviors_When_MessageDoesNotReturnResult()
    {
        await using var app = new Pipeline(services => services
            .AddSingleton<IValidator<PlainFixture>>(Validator<PlainFixture>(v => v.RuleFor(m => m.Text).Empty())));

        Assert.Equal("text", await app.SendAsync(new PlainFixture("text")));
    }

    public static TheoryData<string, string> Codes => new()
    {
        { nameof(CodeFixture.NotEmpty), ValidationErrorCodes.Required },
        { nameof(CodeFixture.NotNull), ValidationErrorCodes.Required },
        { nameof(CodeFixture.MaximumLength), ValidationErrorCodes.MaxLength },
        { nameof(CodeFixture.Email), ValidationErrorCodes.InvalidFormat },
        { nameof(CodeFixture.Matches), ValidationErrorCodes.InvalidFormat },
        { nameof(CodeFixture.GreaterThan), ValidationErrorCodes.OutOfRange },
        { nameof(CodeFixture.GreaterThanOrEqual), ValidationErrorCodes.OutOfRange },
        { nameof(CodeFixture.LessThan), ValidationErrorCodes.OutOfRange },
        { nameof(CodeFixture.LessThanOrEqual), ValidationErrorCodes.OutOfRange },
        { nameof(CodeFixture.InclusiveBetween), ValidationErrorCodes.OutOfRange },
        { nameof(CodeFixture.ExclusiveBetween), ValidationErrorCodes.OutOfRange },
        { nameof(CodeFixture.Must), ValidationErrorCodes.Invalid },
        { nameof(CodeFixture.ExplicitWithDot), "FIXTURE.TAKEN" },
        { nameof(CodeFixture.ExplicitWithoutDot), ValidationErrorCodes.Invalid },
    };

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task Should_MapToPlatformCode_When_RuleFails(string property, string code)
    {
        await using var app = new Pipeline(services => services
            .AddSingleton<IValidator<CodeFixture>, CodeFixtureValidator>());

        var result = await app.SendAsync(new CodeFixture());

        var errors = Assert.IsType<ValidationError>(result.Error).Errors;
        Assert.Equal(Codes.Count, errors.Count);
        Assert.Equal([code], errors[char.ToLowerInvariant(property[0]) + property[1..]]);
    }

    [Theory]
    [InlineData("Address.Street", "address.street")]
    [InlineData("Items[0].ProductName", "items[0].productName")]
    [InlineData("Labels[Main.Key].ID", "labels[Main.Key].id")]
    [InlineData("ID[1]", "id[1]")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public async Task Should_UseCamelCasePath_When_FieldFails(string? path, string field)
    {
        await using var app = new Pipeline(services => services
            .AddSingleton<IValidator<GetFixture>>(Validator<GetFixture>(v => v.RuleFor(m => m.Id)
                .Custom((_, context) => context.AddFailure(new ValidationFailure(path, "message"))))));

        var result = await app.SendAsync(new GetFixture(1));

        var error = Assert.Single(Assert.IsType<ValidationError>(result.Error).Errors);
        Assert.Equal(field, error.Key);
        Assert.Equal([ValidationErrorCodes.Invalid], error.Value);
    }

    [Fact]
    public async Task Should_LogCodeWithoutContent_When_HandlerFails()
    {
        await using var app = new Pipeline();
        app.Probe.OnCall = () =>
        {
            app.Time.Advance(TimeSpan.FromMilliseconds(250));
            return Error.Conflict("FIXTURE.TAKEN", $"{Secret} exists");
        };

        var result = await app.SendAsync(new SaveFixture(Secret, new FixtureAddress(Secret)));

        Assert.Equal("FIXTURE.TAKEN", result.Error.Code);
        var entry = Assert.Single(app.Logs.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("SaveFixture failed with FIXTURE.TAKEN in 250 ms", entry.Text);
        Assert.Equal("SaveFixture", entry.State["MessageType"]);
        Assert.Equal("FIXTURE.TAKEN", entry.State["ErrorCode"]);
        Assert.Equal(250L, entry.State["ElapsedMilliseconds"]);
        Assert.DoesNotContain(entry.State.Values, value => $"{value}".Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Should_LogValidationFailure_When_HandlerDoesNotRun()
    {
        await using var app = new Pipeline(services => services
            .AddSingleton<IValidator<GetFixture>>(Validator<GetFixture>(v => v.RuleFor(m => m.Id).GreaterThan(0))));

        await app.SendAsync(new GetFixture(0));

        Assert.Equal(GeneralErrorCodes.Validation, Assert.Single(app.Logs.Entries).State["ErrorCode"]);
    }

    [Fact]
    public async Task Should_PassExceptionUnchanged_When_HandlerThrows()
    {
        var thrown = new InvalidOperationException("bug");
        await using var app = new Pipeline(services => services
            .AddSingleton<IValidator<GetFixture>>(Validator<GetFixture>(v => v.RuleFor(m => m.Id).GreaterThan(0))));
        app.Probe.OnCall = () => throw thrown;

        var caught = await Assert.ThrowsAsync<InvalidOperationException>(() => app.SendAsync(new GetFixture(1)));

        Assert.Same(thrown, caught);
        Assert.Empty(app.Logs.Entries);
    }

    private static InlineValidator<T> Validator<T>(Action<InlineValidator<T>> configure)
    {
        var validator = new InlineValidator<T>();
        configure(validator);
        return validator;
    }

    private sealed class Pipeline : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;

        public Pipeline(Action<IServiceCollection>? configure = null)
        {
            var services = new ServiceCollection();
            services.AddSingleton<TimeProvider>(Time);
            services.AddPlatformWeb();
            services.AddLogging(logging => logging.ClearProviders().AddProvider(Logs));
            services.AddMediator(options => options.ServiceLifetime = ServiceLifetime.Scoped);
            services.AddSingleton(Probe);
            configure?.Invoke(services);
            _provider = services.BuildServiceProvider(validateScopes: true);
        }

        public HandlerProbe Probe { get; } = new();

        public RecordingLoggerProvider Logs { get; } = new();

        public ManualTimeProvider Time { get; } = new();

        public async Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> message)
        {
            await using var scope = _provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(message, TestContext.Current.CancellationToken);
        }

        public async Task<TResponse> SendAsync<TResponse>(ICommand<TResponse> message)
        {
            await using var scope = _provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(message, TestContext.Current.CancellationToken);
        }

        public async Task<TResponse> SendAsync<TResponse>(IQuery<TResponse> message)
        {
            await using var scope = _provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(message, TestContext.Current.CancellationToken);
        }

        public ValueTask DisposeAsync() => _provider.DisposeAsync();
    }

    private sealed record LogLine(LogLevel Level, string Text, IReadOnlyDictionary<string, object?> State);

    private sealed class RecordingLoggerProvider : ILoggerProvider, ILogger
    {
        public List<LogLine> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add(new LogLine(
                logLevel,
                formatter(state, exception),
                ((IEnumerable<KeyValuePair<string, object?>>)state!).ToDictionary(StringComparer.Ordinal)));

        public void Dispose()
        {
        }
    }
}
