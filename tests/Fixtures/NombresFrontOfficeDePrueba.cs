using WEBVisualTime.Entidades.Autenticacion;

sealed class NombresFrontOfficeDePrueba : INombresFrontOffice
{
    private static readonly IReadOnlyDictionary<int, string> Nombres = new Dictionary<int, string>
    {
        [101] = "Ana de Prueba",
        [123] = "jprueba"
    };

    public Task<IReadOnlyDictionary<int, string>> ConsultarAsync(IReadOnlyList<int> usuarios, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<int, string>>(Nombres.Where(usuario => usuarios.Contains(usuario.Key))
            .ToDictionary(usuario => usuario.Key, usuario => usuario.Value));
}
