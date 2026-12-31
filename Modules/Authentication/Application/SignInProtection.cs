using Microsoft.Extensions.Configuration;

namespace Authentication.Application;

/// <summary>Protections that only a development machine may run without.</summary>
internal sealed record SignInProtection(bool TwoStep, string? TurnstileSecret)
{
    public const string KeysPathSetting = "Security:DataProtectionKeysPath";

    public static SignInProtection Read(IConfiguration config, bool isDevelopment)
    {
        var twoStep = config.GetValue("Security:TwoStepLogin", true);
        var secret = RequestRules.Optional(config["Security:TurnstileSecretKey"]);
        if (isDevelopment) return new SignInProtection(twoStep, secret);

        if (!twoStep)
            throw new InvalidOperationException("Security:TwoStepLogin can only be turned off in Development.");
        if (secret is null)
            throw new InvalidOperationException("Missing Security:TurnstileSecretKey. See README.md.");
        // Without a fixed place for the keys, replacing the server would lock out every administrator.
        if (string.IsNullOrWhiteSpace(config[KeysPathSetting]))
            throw new InvalidOperationException($"Missing {KeysPathSetting}. See README.md.");
        return new SignInProtection(twoStep, secret);
    }
}
