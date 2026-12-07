namespace Combustible.Api.Common.Paging;

public record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);