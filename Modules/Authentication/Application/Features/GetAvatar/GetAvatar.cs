namespace Authentication.Application.Features.GetAvatar;

public sealed record AvatarFile(Stream Content, string ContentType);

public interface IGetAvatar
{
    Task<AvatarFile> Execute(Guid userId, CancellationToken ct);
}
