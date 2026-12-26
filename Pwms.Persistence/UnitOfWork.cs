using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Pwms.Persistence;

public interface IUnitOfWork
{
    /// <summary>
    /// Runs work in one Read Committed transaction covering every module's DbContext.
    /// Any exception rolls everything back. A nested call joins the outer transaction.
    /// </summary>
    Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

internal sealed class UnitOfWork(DbSession session, IServiceProvider services, IEnumerable<ModuleDbContextRegistration> registrations) : IUnitOfWork
{
    private bool _active;

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        if (_active) return await work(cancellationToken);

        var contexts = registrations.Select(r => (DbContext)services.GetRequiredService(r.ContextType)).ToList();
        var openedHere = session.Connection.State == ConnectionState.Closed;
        if (openedHere) await session.Connection.OpenAsync(cancellationToken);

        _active = true;
        try
        {
            // Disposing an uncommitted transaction rolls it back.
            await using var transaction = await session.Connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            foreach (var context in contexts) await context.Database.UseTransactionAsync(transaction, cancellationToken);

            var result = await work(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        finally
        {
            _active = false;
            foreach (var context in contexts) await context.Database.UseTransactionAsync(null, CancellationToken.None);
            if (openedHere) await session.Connection.CloseAsync();
        }
    }
}
