namespace Authentication.Application.Features.GetPasswordPolicy;

internal sealed class GetPasswordPolicyHandler(IIdentityAccounts queries) : IGetPasswordPolicy
{
    public async Task<PasswordPolicyResponse> Execute(CancellationToken ct) => new((await queries.Policy(ct)).PasswordMinLength);
}
