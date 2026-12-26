namespace Authentication.Application.Features.SendEmailVerification;

public interface ISendEmailVerification
{
    Task Execute(OperationContext actor, CancellationToken ct);
}
