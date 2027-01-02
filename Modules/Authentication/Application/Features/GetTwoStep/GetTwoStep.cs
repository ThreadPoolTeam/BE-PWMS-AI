namespace Authentication.Application.Features.GetTwoStep;

/// <summary>How the signed-in person confirms a login. Method is null when the login needs no second step.</summary>
public sealed record TwoStepView(string? Method, int? RecoveryCodesLeft, TrustedDeviceView[] Devices);
public sealed record TrustedDeviceView(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, string? UserAgent, bool IsCurrent);

public interface IGetTwoStep
{
    Task<TwoStepView> Execute(string[] deviceTokens, OperationContext actor, CancellationToken ct);
}
