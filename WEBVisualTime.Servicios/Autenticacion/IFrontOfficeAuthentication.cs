namespace WEBVisualTime.Servicios.Autenticacion;

public interface IFrontOfficeAuthentication
{
    Task<FrontOfficeAccount?> ValidateAsync(string email, string password, CancellationToken cancellationToken);
    Task<FrontOfficeAccount?> GetActiveAccountAsync(int userId, CancellationToken cancellationToken);
}

public sealed record FrontOfficeAccount(int UserId, string DisplayName, int? OracleUserCode);

public sealed class FrontOfficeUnavailableException()
    : Exception("El servicio de autenticación de FrontOffice no está disponible.");
