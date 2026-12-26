using Authentication.Domain;

namespace Authentication.Application.Features.GetAvatar;

internal sealed class GetAvatarHandler(IIdentityAccounts accounts, IFileStorage storage) : IGetAvatar
{
    public async Task<AvatarFile> Execute(Guid userId, CancellationToken ct)
    {
        var key = await accounts.AvatarKey(userId, ct);
        if (key is null || AvatarFormat.ContentType(key) is not { } contentType || storage.Read(key) is not { } stream)
            throw Errors.NotFound();
        return new AvatarFile(stream, contentType);
    }
}
