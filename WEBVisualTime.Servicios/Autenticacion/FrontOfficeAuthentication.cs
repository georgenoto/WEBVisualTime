using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using WEBVisualTime.Entidades.Autenticacion;

namespace WEBVisualTime.Servicios.Autenticacion;

public sealed class FrontOfficeAuthentication(
    IFrontOfficeAccounts accounts,
    MembershipPasswordVerifier verifier,
    FrontOfficeLoginAttempts attempts,
    IConfiguration configuration,
    ILogger<FrontOfficeAuthentication> logger) : IFrontOfficeAuthentication
{
    public async Task<FrontOfficeAccount?> ValidateAsync(string email, string password, CancellationToken cancellationToken)
    {
        if (!verifier.IsConfigured)
        {
            logger.LogWarning("La clave de compatibilidad de Membership no está configurada.");
            throw new FrontOfficeUnavailableException();
        }

        var member = await ReadAsync(() => accounts.FindByEmailAsync(email, cancellationToken), cancellationToken);
        var account = ToAccount(member);
        return account is not null && attempts.Validate(account.UserId, verifier, password, member!.EncryptedPassword)
            ? account
            : null;
    }

    public async Task<FrontOfficeAccount?> GetActiveAccountAsync(int userId, CancellationToken cancellationToken)
        => ToAccount(await ReadAsync(() => accounts.FindByIdAsync(userId, cancellationToken), cancellationToken));

    private FrontOfficeAccount? ToAccount(FrontOfficeMember? member)
    {
        if (member is not { IsEligible: true, UserId: > 0 })
            return null;

        var accountSettings = configuration.GetSection("FrontOfficeAuth:Accounts")
            .GetSection(member.UserId.ToString(CultureInfo.InvariantCulture));
        var explicitAccess = accountSettings["Access"];
        if (explicitAccess is null ? !member.IsEmployee : !IsEnabled(explicitAccess))
            return null;

        return new FrontOfficeAccount(member.UserId, member.DisplayName,
            member.OracleUserCode is > 0 ? member.OracleUserCode : null);
    }

    private static bool IsEnabled(string? value) => bool.TryParse(value, out var enabled) && enabled;

    private async Task<FrontOfficeMember?> ReadAsync(Func<Task<FrontOfficeMember?>> read, CancellationToken cancellationToken)
    {
        try
        {
            return await read();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            ex is DbException or TimeoutException or OperationCanceledException)
        {
            logger.LogWarning("No se pudo consultar FRONTOFFICE.USERMEMBER ({ErrorType}).", ex.GetType().Name);
            throw new FrontOfficeUnavailableException();
        }
    }
}

public sealed class FrontOfficeLoginAttempts : IDisposable
{
    private readonly object gate = new();
    private readonly MemoryCache failures = new(new MemoryCacheOptions());

    public bool Validate(int userId, MembershipPasswordVerifier verifier, string password, string? encryptedPassword)
    {
        lock (gate)
        {
            var now = DateTimeOffset.UtcNow;
            var attempt = failures.TryGetValue<Attempt>(userId, out var current) && current!.Expires > now
                ? current
                : new Attempt(0, now.AddMinutes(10));
            if (attempt.Count >= 3)
                return false;

            if (verifier.Verify(password, encryptedPassword))
            {
                failures.Remove(userId);
                return true;
            }

            failures.Set(userId, attempt with { Count = attempt.Count + 1 }, attempt.Expires);
            return false;
        }
    }

    public void Dispose() => failures.Dispose();

    private sealed record Attempt(int Count, DateTimeOffset Expires);
}
