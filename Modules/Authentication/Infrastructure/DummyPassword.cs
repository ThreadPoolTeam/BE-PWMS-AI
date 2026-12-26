using Authentication.Application;
using Authentication.Domain;
using Microsoft.AspNetCore.Identity;

namespace Authentication.Infrastructure;

internal sealed class DummyPassword(IPasswordHasher<User> hasher)
{
    public User User { get; } = new()
    {
        EmployeeCode = string.Empty, NormalizedEmployeeCode = string.Empty, FullName = string.Empty, Department = string.Empty
    };

    private string? _hash;
    public string Hash => LazyInitializer.EnsureInitialized(ref _hash, () => hasher.HashPassword(User, Secrets.Token()));
}
