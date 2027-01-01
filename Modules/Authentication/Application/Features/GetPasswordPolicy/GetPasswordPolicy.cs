namespace Authentication.Application.Features.GetPasswordPolicy;

/// <summary>What a person has to know before choosing a password. Anyone can read it.</summary>
public sealed record PasswordPolicyResponse(int MinLength);

public interface IGetPasswordPolicy
{
    Task<PasswordPolicyResponse> Execute(CancellationToken ct);
}
