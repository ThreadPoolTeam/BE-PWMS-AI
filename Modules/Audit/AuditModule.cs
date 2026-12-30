using Audit.Abstractions;
using Audit.Application;
using Audit.Application.Features.CountAuditDays;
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
        services.AddScoped<IAuditReadStore, AuditQueries>();
        services.AddScoped<IListAuditEvents, ListAuditEventsHandler>();
        services.AddScoped<IGetAuditEvent, GetAuditEventHandler>();
        services.AddScoped<ISummarizeAuditEvents, SummarizeAuditEventsHandler>();
        services.AddScoped<ICountAuditDays, CountAuditDaysHandler>();
        services.AddScoped<IExportAuditEvents, ExportAuditEventsHandler>();
        services.AddModuleValidators(typeof(AuditModule));
        return services;
    }
}
