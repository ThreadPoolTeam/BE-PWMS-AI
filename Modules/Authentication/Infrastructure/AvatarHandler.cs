using Authentication.Application;
using Authentication.Application.Features.DeleteAvatar;
using Authentication.Application.Features.GetAvatar;
using Authentication.Application.Features.UpdateAvatar;
using Authentication.Domain;
using Authentication.Infrastructure.Configurations;
using BuildingBlocks.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

internal sealed class AvatarHandler(IdentityDbContext db, IdentityQueries queries, IUnitOfWork unit,
    IdentityAudit audit, IFileStorage storage, TimeProvider clock, ILogger<AvatarHandler> logger)
    : IGetAvatar, IUpdateAvatar, IDeleteAvatar
{
    public async Task<AvatarFile> Execute(Guid userId, CancellationToken ct)
    {
        var key = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => u.AvatarKey).SingleOrDefaultAsync(ct);
        if (key is null || AvatarFormat.ContentType(key) is not { } contentType || storage.Read(key) is not { } stream)
            throw Errors.NotFound();
        return new AvatarFile(stream, contentType);
    }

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
            replaced = await UpdateKey(key, actor, ct);
        }
        catch
        {
            Cleanup(key);
            throw;
        }
        Cleanup(replaced);
    }

    public async Task Execute(OperationContext actor, CancellationToken ct) =>
        Cleanup(await UpdateKey(null, actor, ct));

    private Task<string?> UpdateKey(string? newKey, OperationContext actor, CancellationToken ct) =>
        unit.ExecuteAsync(async token =>
        {
            var now = clock.GetUtcNow();
            var user = await queries.RequireActor(actor, now, token);
            var previous = user.AvatarKey;
            if (previous is null && newKey is null) return null;

            user.AvatarKey = newKey;
            user.Touch(now);
            await db.SaveChangesAsync(token);
            await audit.Write(actor, newKey is null ? "AVATAR_DELETED" : "AVATAR_CHANGED", "USER", user.Id, token,
                new { hasAvatar = previous is not null }, new { hasAvatar = newKey is not null });
            return previous;
        }, ct);

    private void Cleanup(string? key)
    {
        if (key is null) return;
        try { storage.Delete(key); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not remove an unreferenced avatar file ({ErrorType}).", ex.GetType().Name);
        }
    }

    private static AppException InvalidAvatar() => new(422, IdentityCodes.InvalidAvatar, "Ảnh phải là PNG, JPEG hoặc WebP");
}
