namespace Authentication.Application.Features.UpdateUser;

internal sealed class UpdateUserHandler(UserAccountChanges changes, IIdentityAccounts queries, IUserDirectory directory,
    IIdentityPasswords passwords, IIdentitySessions sessions, IAccountInvitations invitations, IIdentityOtp codes,
    IEmailChangeNotice notice, ITwoStepStore twoStep) : IUpdateUser
{
    public Task<UserView> Execute(Guid id, UpdateUserRequest request, OperationContext actor, CancellationToken ct) =>
        changes.Execute(id, request.Version, actor, "USER_UPDATED", RequestRules.Optional(request.Reason), async (user, _, now, token) =>
        {
            var priorEmail = user.Email;
            var priorPhone = user.PhoneNumber;
            var fieldChanges = new List<string>();
            if (priorEmail != request.Email.Trim()) fieldChanges.Add("email");
            if (priorPhone != RequestRules.StoredPhone(request.PhoneNumber)) fieldChanges.Add("phoneNumber");
            if (user.EmployeeCode != request.EmployeeCode.Trim()) fieldChanges.Add("employeeCode");
            if (user.FullName != RequestRules.CleanText(request.FullName)) fieldChanges.Add("fullName");
            if (user.Department != RequestRules.CleanText(request.Department)) fieldChanges.Add("department");
            var normalizedEmail = queries.NormalizeEmail(request.Email);
            var emailChanged = user.NormalizedEmail != normalizedEmail;
            if (emailChanged && RequestRules.Optional(request.Reason) is null) throw Errors.EmailChangeReason();
            user.Email = request.Email.Trim();
            user.NormalizedEmail = normalizedEmail;
            user.EmployeeCode = request.EmployeeCode.Trim();
            user.NormalizedEmployeeCode = queries.NormalizeName(request.EmployeeCode);
            user.FullName = RequestRules.CleanText(request.FullName);
            user.Department = RequestRules.CleanText(request.Department);
            user.PhoneNumber = RequestRules.StoredPhone(request.PhoneNumber);
            await directory.CheckDuplicateIdentifiers(user, token);
            var contactChanges = new
            {
                fields = fieldChanges,
                before = new { email = MaskEmail(priorEmail), phoneNumber = MaskPhone(priorPhone) },
                after = new { email = MaskEmail(user.Email), phoneNumber = MaskPhone(user.PhoneNumber) },
            };
            if (!emailChanged) return contactChanges;

            // An address nobody verified may belong to a stranger, so only a verified one is told.
            if (user.EmailConfirmed && priorEmail is not null) await notice.Enqueue(user.Id, priorEmail, actor, token);
            user.EmailConfirmed = false;
            await passwords.InvalidateResetTokens(user.Id, now, token);
            await codes.Invalidate(user.Id, now, token);
            await twoStep.Forget(user.Id, now, token);
            await sessions.Revoke(user.Id, now, "EMAIL_CHANGED", token);
            if (user is { IsActive: true, IsActivated: false }) await invitations.Enqueue(user, null, actor, token);
            return contactChanges;
        }, ct);

    private static string? MaskEmail(string? email) =>
        email is { Length: > 0 } ? $"{email[0]}***@{email[(email.LastIndexOf('@') + 1)..]}" : null;

    private static string? MaskPhone(string? phone) =>
        phone is { Length: > 4 } ? "***" + phone[^4..] : phone is null ? null : "***";
}
