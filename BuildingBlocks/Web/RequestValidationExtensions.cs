using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Web;

public static class RequestValidationExtensions
{
    public static IMvcBuilder AddRequestValidation(this IMvcBuilder builder)
    {
        ValidatorOptions.Global.LanguageManager = new VietnameseValidationMessages();
        builder.Services.AddScoped<RequestValidator>();
        builder.Services.AddModuleValidators(typeof(RequestValidationExtensions));
        builder.AddMvcOptions(options =>
        {
            options.ReturnHttpNotAcceptable = true;
            options.RespectBrowserAcceptHeader = true;
            options.Filters.Add<JsonAcceptCompatibilityFilter>();
            options.Filters.Add<RequestValidationFilter>(order: -3100);
        });
        builder.ConfigureApiBehaviorOptions(options =>
        {
            options.SuppressModelStateInvalidFilter = true;
            options.SuppressMapClientErrors = true;
        });
        return builder;
    }

    public static IServiceCollection AddModuleValidators(this IServiceCollection services, Type marker)
    {
        // FluentValidation's scanner includes internal types but the MVC filter also supports multiple validators.
        return services.AddValidatorsFromAssembly(marker.Assembly, includeInternalTypes: true);
    }
}
