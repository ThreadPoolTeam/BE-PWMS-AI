using System.Text.Json;
using Authentication.Domain;
using BuildingBlocks.Exceptions;
using FluentValidation;

namespace Authentication.Application.Features.RestoreSecurityRevision;

internal sealed class RestoreSecurityRevisionHandler(SettingsChanges settings, ISettingsRevisions revisions,
    IValidator<SecurityPolicy> validator) : IRestoreSecurityRevision
{
    public Task<SettingView> Execute(int revision, ReasonedChange request, OperationContext actor, CancellationToken ct) =>
        settings.Append(request.Version, request.Reason, actor, async (_, token) =>
        {
            var previous = await revisions.Find(revision, token) ?? throw Errors.NotFound();
            SecurityPolicy policy;
            try { policy = SecurityRevision.ReadPolicy(previous); }
            catch (JsonException)
            {
                throw new AppException(422, ApiCodes.ValidationFailed, "Cấu hình cũ không hợp lệ");
            }

            await validator.ValidateAndThrowAsync(policy, token);
            return policy;
        }, ct, revision);
}
