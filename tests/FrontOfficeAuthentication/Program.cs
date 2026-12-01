using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using WEBVisualTime.Entidades.Autenticacion;
using WEBVisualTime.Servicios.Autenticacion;

const string testKey = "000102030405060708090A0B0C0D0E0F1011121314151617";
const string testPassword = "Fixture-2026!";
// Synthetic vectors produced by System.Web Membership on .NET Framework 4.8.
const string testCiphertext = "E6pgM85KqFMzcqcemx9ppRsvj7mWXNtXmbmzpVlyj+I=";
var verifier = new MembershipPasswordVerifier(testKey);
Check(verifier.Verify(testPassword, testCiphertext), "synthetic Membership vector");
Check(verifier.Verify("  Clave ñ á  ", "DV9/OvCPSfJimFofoSn5lvvF8M4GzAkg1riamHVcmRA="),
    "UTF-16LE and whitespace");
Check(verifier.Verify("01234567", "TaNrnTkucld0Jwiz+wH26JtwrvxugCm/xxtmb6qpueI="), "full-block padding");
Check(!verifier.Verify("fixture-2026!", testCiphertext), "case-sensitive password");
Check(!verifier.Verify(testPassword, "malformed") && !verifier.Verify("notiene", "notiene"),
    "malformed or placeholder credential");

using var attempts = new FrontOfficeLoginAttempts();
var accounts = new AccountFixture { Member = Member() };
var configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();
var auth = new FrontOfficeAuthentication(accounts, verifier, attempts, configuration, NullLogger<FrontOfficeAuthentication>.Instance);

var account = await auth.ValidateAsync("STAFF@example.test", testPassword, default);
Check(account is { UserId: 123, OracleUserCode: 456 }, "login carries the Oracle code");
accounts.Member = Member(oracleUserCode: null);
account = await auth.GetActiveAccountAsync(123, default);
Check(account is { UserId: 123, OracleUserCode: null }, "missing operational code does not block the session");

accounts.Member = Member(isEligible: false);
Check(await auth.GetActiveAccountAsync(123, default) is null, "ineligible Oracle account revokes access");
accounts.Member = Member(isEmployee: false);
Check(await auth.ValidateAsync("staff@example.test", testPassword, default) is null, "external account requires an explicit grant");
configuration["FrontOfficeAuth:Accounts:123:Access"] = "true";
Check(await auth.ValidateAsync("staff@example.test", testPassword, default) is not null, "explicit account grant");
configuration["FrontOfficeAuth:Accounts:123:Access"] = "false";
accounts.Member = Member();
Check(await auth.GetActiveAccountAsync(123, default) is null, "explicit exclusion revokes employee access");
configuration["FrontOfficeAuth:Accounts:123:Access"] = "true";

for (var i = 0; i < 3; i++)
    Check(await auth.ValidateAsync("staff@example.test", "incorrect", default) is null, "incorrect password");
Check(await auth.ValidateAsync("STAFF@example.test", testPassword, default) is null, "limit is shared across email casing");
accounts.Member = null;
Check(await auth.GetActiveAccountAsync(123, default) is null, "missing account");

Console.WriteLine("FrontOfficeAuthentication: comprobaciones de cifrado, acceso y bloqueo correctas.");

static FrontOfficeMember Member(bool isEligible = true, bool isEmployee = true, int? oracleUserCode = 456) => new()
{
    UserId = 123,
    DisplayName = "Cuenta sintética",
    EncryptedPassword = testCiphertext,
    OracleUserCode = oracleUserCode,
    IsEligible = isEligible,
    IsEmployee = isEmployee
};

static void Check(bool passed, string scenario)
{
    if (!passed)
        throw new InvalidOperationException(scenario);
}

sealed class AccountFixture : IFrontOfficeAccounts
{
    public FrontOfficeMember? Member { get; set; }

    public Task<FrontOfficeMember?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult(email.Equals("staff@example.test", StringComparison.OrdinalIgnoreCase) ? Member : null);

    public Task<FrontOfficeMember?> FindByIdAsync(int userId, CancellationToken cancellationToken) =>
        Task.FromResult(Member?.UserId == userId ? Member : null);
}
