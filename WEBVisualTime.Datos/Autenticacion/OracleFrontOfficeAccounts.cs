using Microsoft.Extensions.Configuration;
using Oracle.ManagedDataAccess.Client;
using WEBVisualTime.Entidades.Autenticacion;

namespace WEBVisualTime.Datos.Autenticacion;

public sealed class OracleFrontOfficeAccounts(IConfiguration configuration) : IFrontOfficeAccounts
{
    private const string AccountColumns = """
        USERID, EMAIL, COALESCE(FULLNAME, REALUSERNAME, USERNAME, EMAIL) AS DISPLAYNAME,
        USERCODE, ISEMPLOYEE, ISAPPROVED, ISLOCKEDOUT, ISINACTIVE, ISANONYMOUS
        """;

    public Task<FrontOfficeMember?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        ReadAsync($"""
            SELECT {AccountColumns}, USERPWD
            FROM FRONTOFFICE.USERMEMBER
            WHERE EMAILLOW = LOWER(:value) AND ROWNUM <= 2
            """, OracleDbType.Varchar2, email, includesPassword: true, cancellationToken);

    public Task<FrontOfficeMember?> FindByIdAsync(int userId, CancellationToken cancellationToken) =>
        ReadAsync($"""
            SELECT {AccountColumns}
            FROM FRONTOFFICE.USERMEMBER
            WHERE USERID = :value
            """, OracleDbType.Int32, userId, includesPassword: false, cancellationToken);

    private async Task<FrontOfficeMember?> ReadAsync(string sql, OracleDbType type, object value,
        bool includesPassword, CancellationToken cancellationToken)
    {
        var connectionString = configuration.GetConnectionString("FrontOffice")
            ?? configuration.GetConnectionString("DefaultConnection");
        using var connection = new OracleConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.BindByName = true;
        command.CommandTimeout = 8;
        command.CommandText = sql;
        command.Parameters.Add("value", type).Value = value;

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || reader.IsDBNull(1))
            return null;

        var member = new FrontOfficeMember
        {
            UserId = reader.GetInt32(0),
            DisplayName = reader.GetString(2),
            OracleUserCode = reader.IsDBNull(3) ? null : reader.GetInt32(3),
            IsEmployee = !reader.IsDBNull(4) && reader.GetInt32(4) == 1,
            IsEligible = !reader.IsDBNull(5) && reader.GetInt32(5) == 1 &&
                !reader.IsDBNull(6) && reader.GetInt32(6) == 0 &&
                (reader.IsDBNull(7) || reader.GetInt32(7) == 0) &&
                (reader.IsDBNull(8) || reader.GetInt32(8) == 0),
            EncryptedPassword = includesPassword && !reader.IsDBNull(9) ? reader.GetString(9) : null
        };

        return await reader.ReadAsync(cancellationToken) ? null : member;
    }
}
