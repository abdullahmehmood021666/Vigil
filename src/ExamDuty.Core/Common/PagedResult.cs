namespace ExamDuty.Core.Common;

/// <summary>A page of results and the information needed to navigate the list.</summary>
/// <typeparam name="T">The type of each row.</typeparam>
/// <param name="Items">Rows on the requested page.</param>
/// <param name="Page">The one-based page number.</param>
/// <param name="PageSize">The maximum rows on each page.</param>
/// <param name="TotalCount">The number of matching rows across all pages.</param>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int PageCount => (int)Math.Ceiling((double)TotalCount / PageSize);
}
