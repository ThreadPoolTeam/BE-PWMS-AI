namespace Authentication.Application.Features.DeleteAvatar;

internal sealed class DeleteAvatarHandler(AvatarChanges avatars) : IDeleteAvatar
{
    public async Task Execute(OperationContext actor, CancellationToken ct) =>
        avatars.Cleanup(await avatars.SetKey(null, actor, ct));
}
