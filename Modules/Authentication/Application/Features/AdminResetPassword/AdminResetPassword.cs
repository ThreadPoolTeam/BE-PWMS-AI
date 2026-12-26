namespace Authentication.Application.Features.AdminResetPassword;

public interface IAdminResetPassword
{
    Task<TemporaryPasswordResponse> Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct);
}
