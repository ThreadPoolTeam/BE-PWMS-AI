using Authentication.Domain;
using BuildingBlocks.Exceptions;

namespace Authentication.Application.Features.UpdateAvatar;

internal sealed class UpdateAvatarHandler(IFileStorage storage, AvatarChanges avatars) : IUpdateAvatar
{
    public async Task Execute(Stream content, long length, OperationContext actor, CancellationToken ct)
    {
        if (length > AvatarFormat.MaxBytes) throw new AppException(413, ApiCodes.TooLarge, "Ảnh vượt quá 2 MB");
        if (length <= 0) throw InvalidAvatar();
        var data = new byte[length];
        await content.ReadExactlyAsync(data, ct);
        if (content.ReadByte() != -1) throw InvalidAvatar();
        var ext = AvatarFormat.Extension(data) ?? throw InvalidAvatar();
        var key = Guid.NewGuid().ToString("N") + ext;

        string? replaced;
        try
        {
            await storage.Write(key, data, ct);
            replaced = await avatars.SetKey(key, actor, ct);
        }
        catch
        {
            avatars.Cleanup(key);
            throw;
        }
        avatars.Cleanup(replaced);
    }

    private static AppException InvalidAvatar() => new(422, IdentityCodes.InvalidAvatar, "Ảnh phải là PNG, JPEG hoặc WebP");
}
