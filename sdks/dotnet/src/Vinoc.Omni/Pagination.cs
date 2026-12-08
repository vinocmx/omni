using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Vinoc.Omni;

/// <summary>
/// Cursor pagination for every list endpoint (<c>{data, next_cursor}</c> pages with <c>?limit=&amp;cursor=</c>).
/// <c>fetch(cursor)</c> performs one page request (null cursor = first page).
/// Iteration is lazy, stops when <c>next_cursor</c> is null or empty, never loops on a repeated cursor, and honors <c>maxItems</c>.
/// </summary>
public static class Pagination
{
    /// <summary>Yields pages lazily. <paramref name="nextCursor"/> defaults to the page's <c>NextCursor</c> property.</summary>
    public static async IAsyncEnumerable<TPage> PagesAsync<TPage>(
        Func<string?, CancellationToken, Task<TPage>> fetch,
        Func<TPage, string?>? nextCursor = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (fetch == null) throw new ArgumentNullException(nameof(fetch));
        nextCursor ??= PageReflection<TPage>.NextCursor;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await fetch(cursor, cancellationToken).ConfigureAwait(false);
            yield return page;
            var next = nextCursor(page);
            if (string.IsNullOrEmpty(next) || !seen.Add(next)) yield break;
            cursor = next;
        }
    }

    /// <summary>Yields every item of every page lazily. <paramref name="items"/> defaults to the page's <c>Data</c> property.</summary>
    public static async IAsyncEnumerable<TItem> PaginateAsync<TPage, TItem>(
        Func<string?, CancellationToken, Task<TPage>> fetch,
        Func<TPage, IEnumerable<TItem>?>? items = null,
        Func<TPage, string?>? nextCursor = null,
        int? maxItems = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        items ??= PageReflection<TPage>.Items<TItem>();
        var count = 0;
        if (maxItems is <= 0) yield break;
        await foreach (var page in PagesAsync(fetch, nextCursor, cancellationToken).ConfigureAwait(false))
        {
            var data = items(page);
            if (data == null) continue;
            foreach (var item in data)
            {
                yield return item;
                if (maxItems != null && ++count >= maxItems) yield break;
            }
        }
    }

    /// <summary>Synchronous variant of <see cref="PagesAsync{TPage}"/>.</summary>
    public static IEnumerable<TPage> Pages<TPage>(Func<string?, TPage> fetch, Func<TPage, string?>? nextCursor = null)
    {
        if (fetch == null) throw new ArgumentNullException(nameof(fetch));
        nextCursor ??= PageReflection<TPage>.NextCursor;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        while (true)
        {
            var page = fetch(cursor);
            yield return page;
            var next = nextCursor(page);
            if (string.IsNullOrEmpty(next) || !seen.Add(next)) yield break;
            cursor = next;
        }
    }

    /// <summary>Synchronous variant of <see cref="PaginateAsync{TPage, TItem}"/>.</summary>
    public static IEnumerable<TItem> Paginate<TPage, TItem>(
        Func<string?, TPage> fetch,
        Func<TPage, IEnumerable<TItem>?>? items = null,
        Func<TPage, string?>? nextCursor = null,
        int? maxItems = null)
    {
        items ??= PageReflection<TPage>.Items<TItem>();
        var count = 0;
        if (maxItems is <= 0) yield break;
        foreach (var page in Pages(fetch, nextCursor))
        {
            var data = items(page);
            if (data == null) continue;
            foreach (var item in data)
            {
                yield return item;
                if (maxItems != null && ++count >= maxItems) yield break;
            }
        }
    }

    /// <summary>Reads <c>Data</c> / <c>NextCursor</c> of generated page models (<c>MessagePage</c>, <c>ObjectPage</c>, ...).</summary>
    private static class PageReflection<TPage>
    {
        private static readonly PropertyInfo? DataProp = typeof(TPage).GetProperty("Data");
        private static readonly PropertyInfo? NextProp = typeof(TPage).GetProperty("NextCursor");

        public static string? NextCursor(TPage page)
        {
            if (NextProp == null)
                throw new InvalidOperationException(typeof(TPage).Name + " has no NextCursor property: pass the nextCursor selector.");
            return (string?)NextProp.GetValue(page);
        }

        public static Func<TPage, IEnumerable<TItem>?> Items<TItem>()
        {
            if (DataProp == null)
                throw new InvalidOperationException(typeof(TPage).Name + " has no Data property: pass the items selector.");
            return page => (IEnumerable<TItem>?)DataProp.GetValue(page);
        }
    }
}
