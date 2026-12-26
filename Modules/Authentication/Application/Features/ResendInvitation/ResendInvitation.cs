namespace Authentication.Application.Features.ResendInvitation;

public interface IResendInvitation
{
    Task Execute(Guid id, ReasonedChange request, OperationContext actor, CancellationToken ct);
}
