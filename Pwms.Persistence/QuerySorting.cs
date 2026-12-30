using System.Linq.Expressions;

namespace Pwms.Persistence;

public static class QuerySorting
{
    /// <summary>Sorts Vietnamese text in alphabet order, whatever the collation of the database.</summary>
    public const string Vietnamese = "vi-x-icu";

    public static IOrderedQueryable<T> OrderBy<T, TKey>(this IQueryable<T> query, Expression<Func<T, TKey>> key,
        bool descending) => descending ? query.OrderByDescending(key) : query.OrderBy(key);
}
