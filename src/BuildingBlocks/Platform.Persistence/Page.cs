using System.Text.Json.Serialization;

namespace Platform.Persistence;

/// <summary>One page of a list endpoint: JSON <c>items</c>, <c>page</c>, <c>pageSize</c>, <c>total</c>.</summary>
/// <param name="Items">Rows of this page; empty past the last page.</param>
/// <param name="Number">Page number, from 1 (JSON <c>page</c>).</param>
/// <param name="PageSize">Requested page size.</param>
/// <param name="Total">Rows in all pages.</param>
public sealed record Page<T>(
    IReadOnlyList<T> Items,
    [property: JsonPropertyName("page")] int Number,
    int PageSize,
    int Total);
