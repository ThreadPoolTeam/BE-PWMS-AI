namespace Authentication.Application.Features.UpdateAvatar;

public interface IUpdateAvatar
{
    Task Execute(Stream content, long length, OperationContext actor, CancellationToken ct);
}
