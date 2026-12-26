using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pwms.Persistence.Outbox;

namespace Pwms.Persistence;

/// <summary>Lets <see cref="UnitOfWork"/> find every module's DbContext.</summary>
public sealed record ModuleDbContextRegistration(Type ContextType);

public static class PersistenceExtensions
{
    public const string ConnectionStringName = "pwms";

    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"Missing connection string 'ConnectionStrings:{ConnectionStringName}'. See README.md.");
        }

        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddScoped<DbSession>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IOutbox, OutboxWriter>();
        services.AddModuleDbContext<InfraDbContext>();
        services.AddHealthChecks().AddCheck<DatabaseReadyCheck>("database", tags: ["ready"]);
        return services;
    }

    /// <summary>Registers a module's DbContext on the shared connection, so module writes can share one transaction.</summary>
    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        services.AddDbContext<TContext>((provider, options) => options
            .UseNpgsql(provider.GetRequiredService<DbSession>().Connection)
            .UseSnakeCaseNamingConvention()
            // Route errors can contain server-supplied messages. The API and workers log sanitized diagnostics.
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.SaveChangesFailed, CoreEventId.QueryIterationFailed,
                RelationalEventId.CommandError, RelationalEventId.ConnectionError, RelationalEventId.TransactionError)));
        services.AddSingleton(new ModuleDbContextRegistration(typeof(TContext)));
        return services;
    }
}
