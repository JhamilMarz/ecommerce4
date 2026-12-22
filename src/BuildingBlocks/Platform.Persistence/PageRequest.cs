using FluentValidation;
using Platform.SharedKernel.Results;

namespace Platform.Persistence;

/// <summary>Paging of a request; implemented by list queries. Validated by <see cref="PageRequestRules"/>.</summary>
public interface IPageRequest
{
    /// <summary>Page number, from 1.</summary>
    int Page { get; }

    /// <summary>Rows per page, from 1 to <see cref="PageRequest.MaxPageSize"/>.</summary>
    int PageSize { get; }
}

/// <summary>Query parameters <c>page</c> and <c>pageSize</c>; bind with <c>[AsParameters]</c>.</summary>
public sealed record PageRequest(int Page = PageRequest.DefaultPage, int PageSize = PageRequest.DefaultPageSize)
    : IPageRequest
{
    /// <summary>Page when the request has none.</summary>
    public const int DefaultPage = 1;

    /// <summary>Page size when the request has none.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>Largest page size.</summary>
    public const int MaxPageSize = 100;
}

/// <summary>Limits of <see cref="IPageRequest"/>.</summary>
public static class PageRequestRules
{
    /// <summary>
    /// Adds the limits to the validator of a list query: <c>VALIDATION.OUT_OF_RANGE</c>, never a silent correction.
    /// Call it in the constructor: <c>this.AddPageRequestRules();</c>.
    /// </summary>
    public static void AddPageRequestRules<T>(this AbstractValidator<T> validator)
        where T : IPageRequest
    {
        ArgumentNullException.ThrowIfNull(validator);
        validator.RuleFor(request => request.Page)
            .GreaterThanOrEqualTo(PageRequest.DefaultPage)
            .WithErrorCode(ValidationErrorCodes.OutOfRange);
        validator.RuleFor(request => request.PageSize)
            .InclusiveBetween(1, PageRequest.MaxPageSize)
            .WithErrorCode(ValidationErrorCodes.OutOfRange);
    }
}
