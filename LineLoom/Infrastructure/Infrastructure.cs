using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Infrastructure;

/// <summary>G-03: every list uses page sizes 10/20/50/All and shows "1 to N of total". PageSize 0 = All.</summary>
public class PagedResult<T>
{
    public List<T> Items { get; init; } = new();
    public int Total { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    private int Size => PageSize > 0 ? PageSize : Math.Max(1, Total);
    public int From => Total == 0 ? 0 : (Page - 1) * Size + 1;
    public int To => Math.Min(Page * Size, Total);
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)Size));
}

public static class PagingExtensions
{
    /// <summary>Page sizes offered; <see cref="All"/> (0) shows every row on one page.</summary>
    public static readonly int[] PageSizes = { 10, 20, 50, All };
    public const int All = 0;

    public static int Size(int pageSize) => PageSizes.Contains(pageSize) ? pageSize : 20;

    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> q, int page, int pageSize)
    {
        pageSize = Size(pageSize);
        var total = await q.CountAsync();
        if (pageSize == All) return new PagedResult<T> { Items = await q.ToListAsync(), Total = total, Page = 1, PageSize = All };
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        page = Math.Clamp(page, 1, pages);
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new PagedResult<T> { Items = items, Total = total, Page = page, PageSize = pageSize };
    }

    /// <summary>Same paging for rows already in memory.</summary>
    public static PagedResult<T> ToPaged<T>(this IReadOnlyList<T> rows, int page, int pageSize)
    {
        pageSize = Size(pageSize);
        if (pageSize == All) return new PagedResult<T> { Items = rows.ToList(), Total = rows.Count, Page = 1, PageSize = All };
        var pages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)pageSize));
        page = Math.Clamp(page, 1, pages);
        return new PagedResult<T> { Items = rows.Skip((page - 1) * pageSize).Take(pageSize).ToList(), Total = rows.Count, Page = page, PageSize = pageSize };
    }
}

/// <summary>G-08: the server enforces permissions, the menu only hides links. Hidden screens return 403 (US-003).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public class RequirePermissionAttribute : Attribute, IAuthorizationFilter
{
    private readonly string _permission;
    public RequirePermissionAttribute(string permission) => _permission = permission;
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.RequestServices.GetRequiredService<ICurrentUser>();
        if (!user.IsAuthenticated) return;   // the fallback policy redirects to login
        if (!user.Has(_permission)) context.Result = new ForbidResult();
    }
}

public static class ControllerExtensions
{
    /// <summary>G-07: success and failure show as toasts.</summary>
    public static void Success(this Controller c, string message) => c.TempData["toast_ok"] = message;
    public static void Fail(this Controller c, string message) => c.TempData["toast_err"] = message;
    /// <summary>For actions that return a view directly (no redirect): the toast shows now, not on the next page.</summary>
    public static void SuccessNow(this Controller c, string message) => c.ViewData["toast_ok"] = message;
    public static void FailNow(this Controller c, string message) => c.ViewData["toast_err"] = message;
}
