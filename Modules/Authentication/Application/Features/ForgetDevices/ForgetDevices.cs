namespace Authentication.Application.Features.ForgetDevices;

public interface IForgetDevices
{
    /// <summary>Forgets one remembered device of the signed-in person, or all of them when no id is given.</summary>
    Task Execute(Guid? id, OperationContext actor, CancellationToken ct);
}
