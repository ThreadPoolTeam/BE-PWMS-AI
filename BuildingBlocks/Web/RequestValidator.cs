using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Web;

public sealed class RequestValidator(IServiceProvider services)
{
    public async Task<IReadOnlyList<ValidationFailure>> ValidateAsync(object value, CancellationToken ct)
    {
        var failures = new List<ValidationFailure>();
        var validatorType = typeof(IValidator<>).MakeGenericType(value.GetType());
        foreach (var validator in services.GetServices(validatorType).Cast<IValidator>())
        {
            var validation = await validator.ValidateAsync(new ValidationContext<object>(value), ct);
            failures.AddRange(validation.Errors);
        }
        return failures;
    }
}
