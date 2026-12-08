namespace WEBVisualTime.Entidades.Autenticacion;

public interface IFrontOfficeAccounts
{
    Task<FrontOfficeMember?> FindByEmailAsync(string email, CancellationToken cancellationToken);
    Task<FrontOfficeMember?> FindByIdAsync(int userId, CancellationToken cancellationToken);
}

public interface INombresFrontOffice
{
    Task<IReadOnlyDictionary<int, string>> ConsultarAsync(IReadOnlyList<int> usuarios, CancellationToken ct);
}

public sealed class FrontOfficeMember
{
    public required int UserId { get; init; }
    public required string DisplayName { get; init; }
    public int? OracleUserCode { get; init; }
    public bool IsEmployee { get; init; }
    public bool IsEligible { get; init; }
    public string? EncryptedPassword { get; init; }
}
