namespace Authentication.Application.Features.ResendLoginCode;

public interface IResendLoginCode
{
    Task Execute(string? challenge, OperationContext actor, CancellationToken ct);
}
