using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Authentication.Application;
using Authentication.Domain;
using BuildingBlocks.Exceptions;
using Microsoft.Extensions.Logging;
using Pwms.Persistence;

namespace Authentication.Infrastructure;

/// <summary>Whether Cloudflare can be reached, judged only from this server's own calls and never from what a browser says.</summary>
internal sealed class TurnstileHealth(TimeProvider clock)
{
    private const int FailuresBeforeFallback = 3;
    private static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(1);
    private readonly Lock _gate = new();
    private int _failures;
    private DateTimeOffset _nextTry;

    public bool IsDown { get { lock (_gate) return _failures >= FailuresBeforeFallback; } }

    /// <summary>True for every request while up, and for one request per minute while down.</summary>
    public bool ShouldCall()
    {
        lock (_gate)
        {
            if (_failures < FailuresBeforeFallback) return true;
            var now = clock.GetUtcNow();
            if (now < _nextTry) return false;
            _nextTry = now + RetryEvery;
            return true;
        }
    }

    /// <summary>Returns true when this result started or ended the fallback.</summary>
    public bool Report(bool answered)
    {
        lock (_gate)
        {
            var wasDown = _failures >= FailuresBeforeFallback;
            _failures = answered ? 0 : Math.Min(_failures + 1, FailuresBeforeFallback);
            var isDown = _failures >= FailuresBeforeFallback;
            if (isDown && !wasDown) _nextTry = clock.GetUtcNow() + RetryEvery;
            return isDown != wasDown;
        }
    }
}

internal sealed class Turnstile(IHttpClientFactory clients, TurnstileHealth health, SignInProtection protection,
    ISecurityAlerts alerts, IUnitOfWork unit, ILogger<Turnstile> logger) : IHumanCheck
{
    public const string ClientName = "turnstile";

    public bool IsSkipped(SecurityPolicy policy) => protection.TurnstileSecret is not null && (policy.SkipTurnstile || health.IsDown);

    public async Task Verify(string? token, string? ip, SecurityPolicy policy, CancellationToken ct)
    {
        if (protection.TurnstileSecret is not { } secret || policy.SkipTurnstile || !health.ShouldCall()) return;

        // A missing token is sent too: when Cloudflare is down browsers cannot get one, and only a call can tell that apart.
        var accepted = await Ask(secret, string.IsNullOrWhiteSpace(token) ? "missing" : token.Trim(), ip, ct);
        if (health.Report(accepted is not null))
            await unit.ExecuteAsync(async transaction =>
            {
                await alerts.Raise(SecurityAlert.Turnstile, health.IsDown
                    ? $"Không kết nối được Cloudflare Turnstile. Đăng nhập tạm bỏ qua bước này, mỗi địa chỉ IP chỉ còn được sai {policy.IpFailedLoginLimitWithoutTurnstile} lần trong 1 giờ."
                    : "Cloudflare Turnstile hoạt động trở lại. Đăng nhập đã kiểm tra bước này như bình thường.", policy, transaction);
                return true;
            }, ct);

        if (accepted == true || health.IsDown) return;
        throw accepted is null
            ? new AppException(503, ApiCodes.ServiceUnavailable, "Chưa kiểm tra được bước chống robot. Vui lòng thử lại")
            : Errors.TurnstileFailed();
    }

    /// <summary>Null when Cloudflare gave no usable answer.</summary>
    private async Task<bool?> Ask(string secret, string token, string? ip, CancellationToken ct)
    {
        try
        {
            using var client = clients.CreateClient(ClientName);
            var form = new Dictionary<string, string> { ["secret"] = secret, ["response"] = token };
            if (ip is not null) form["remoteip"] = ip;
            using var response = await client.PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify",
                new FormUrlEncodedContent(form), ct);
            var answer = (int)response.StatusCode >= 500 ? null : await response.Content.ReadFromJsonAsync<Answer>(ct);
            if (answer is null) return null;
            if (answer.Success) return true;

            // These are faults of the server or its setup. Refusing people for them would lock everyone out.
            if (answer.Errors?.FirstOrDefault(e => e is "internal-error" or "missing-input-secret" or "invalid-input-secret") is not { } fault)
                return false;
            logger.LogError("Turnstile could not check a login ({Reason}).", fault);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException ||
            ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Turnstile did not answer ({ErrorType}).", ex.GetType().Name);
            return null;
        }
    }

    private sealed record Answer(bool Success, [property: JsonPropertyName("error-codes")] string[]? Errors);
}
