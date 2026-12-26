using Audit.Abstractions;
using Audit.Application.Features.ExportAuditEvents;
using Audit.Application.Features.GetAuditEvent;
using Audit.Application.Features.ListAuditEvents;
using Audit.Application.Features.SummarizeAuditEvents;
using Audit.Infrastructure;
using Audit.Infrastructure.Configurations;
using BuildingBlocks.Web;
using Microsoft.Extensions.DependencyInjection;
using Pwms.Persistence;

namespace Audit;

public static class AuditModule
{
    public static IServiceCollection AddAuditModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<AuditDbContext>();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<AuditQueries>();
        services.AddScoped<IListAuditEvents>(s => s.GetRequiredService<AuditQueries>());
        services.AddScoped<IGetAuditEvent>(s => s.GetRequiredService<AuditQueries>());
        services.AddScoped<ISummarizeAuditEvents>(s => s.GetRequiredService<AuditQueries>());
        services.AddScoped<IExportAuditEvents>(s => s.GetRequiredService<AuditQueries>());
        services.AddModuleValidators(typeof(AuditModule));
        return services;
    }
}
