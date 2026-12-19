// Fixture messages for PipelineBehaviorTests. Not nested: the generated mediator must be able to name them.
using FluentValidation;
using Mediator;
using Platform.SharedKernel.Results;

namespace Platform.Web.Tests;

/// <summary>Counts handler runs and decides their outcome.</summary>
internal sealed class HandlerProbe
{
    public int Calls { get; private set; }

    /// <summary>Returns the error of the handler, or <c>null</c> for a success.</summary>
    public Func<Error?>? OnCall { get; set; }

    public Error? Call()
    {
        Calls++;
        return OnCall?.Invoke();
    }
}

internal sealed record FixtureAddress(string Street);

internal sealed record SaveFixture(string Name, FixtureAddress Address) : ICommand<Result>;

internal sealed class SaveFixtureHandler(HandlerProbe probe) : ICommandHandler<SaveFixture, Result>
{
    public ValueTask<Result> Handle(SaveFixture command, CancellationToken cancellationToken) =>
        ValueTask.FromResult(probe.Call() is { } error ? Result.Failure(error) : Result.Success());
}

internal sealed record GetFixture(int Id) : IQuery<Result<int>>;

internal sealed class GetFixtureHandler(HandlerProbe probe) : IQueryHandler<GetFixture, Result<int>>
{
    public ValueTask<Result<int>> Handle(GetFixture query, CancellationToken cancellationToken) =>
        ValueTask.FromResult(probe.Call() is { } error ? Result.Failure<int>(error) : Result.Success(query.Id));
}

internal sealed record PlainFixture(string Text) : IRequest<string>;

internal sealed class PlainFixtureHandler : IRequestHandler<PlainFixture, string>
{
    public ValueTask<string> Handle(PlainFixture request, CancellationToken cancellationToken) =>
        ValueTask.FromResult(request.Text);
}

/// <summary>One property per built-in rule; every default value is invalid.</summary>
internal sealed record CodeFixture : ICommand<Result>
{
    public string NotEmpty { get; init; } = string.Empty;

    public string? NotNull { get; init; }

    public string MaximumLength { get; init; } = "long";

    public string Email { get; init; } = "no-email";

    public string Matches { get; init; } = "abc";

    public int GreaterThan { get; init; }

    public int GreaterThanOrEqual { get; init; }

    public int LessThan { get; init; }

    public int LessThanOrEqual { get; init; }

    public int InclusiveBetween { get; init; }

    public int ExclusiveBetween { get; init; }

    public int Must { get; init; }

    public string ExplicitWithDot { get; init; } = string.Empty;

    public int ExplicitWithoutDot { get; init; }
}

internal sealed class CodeFixtureHandler : ICommandHandler<CodeFixture, Result>
{
    public ValueTask<Result> Handle(CodeFixture command, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Result.Success());
}

internal sealed class CodeFixtureValidator : AbstractValidator<CodeFixture>
{
    public CodeFixtureValidator()
    {
        RuleFor(m => m.NotEmpty).NotEmpty();
        RuleFor(m => m.NotNull).NotNull();
        RuleFor(m => m.MaximumLength).MaximumLength(2);
        RuleFor(m => m.Email).EmailAddress();
        RuleFor(m => m.Matches).Matches("^[0-9]+$");
        RuleFor(m => m.GreaterThan).GreaterThan(0);
        RuleFor(m => m.GreaterThanOrEqual).GreaterThanOrEqualTo(1);
        RuleFor(m => m.LessThan).LessThan(0);
        RuleFor(m => m.LessThanOrEqual).LessThanOrEqualTo(-1);
        RuleFor(m => m.InclusiveBetween).InclusiveBetween(1, 2);
        RuleFor(m => m.ExclusiveBetween).ExclusiveBetween(0, 2);
        RuleFor(m => m.Must).Must(value => value > 0);
        RuleFor(m => m.ExplicitWithDot).NotEmpty().WithErrorCode("FIXTURE.TAKEN");
        RuleFor(m => m.ExplicitWithoutDot).GreaterThan(0).WithErrorCode("TAKEN");
    }
}
