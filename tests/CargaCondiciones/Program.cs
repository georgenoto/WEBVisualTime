using static ExcelCondicionesDePrueba;
using System.Text.Json;
using WEBVisualTime.Web.Infrastructure;
using WEBVisualTime.Entidades.CondicionesParticulares;
using WEBVisualTime.Servicios.CondicionesParticulares;

var lector = new CondicionesExcelReader();
var filas = lector.Leer(Crear("BASE", Fila(2, 10, "No") + Fila(3, 20, "SI") + Fila(4, 30, "0") +
    Fila(5, 40, " O&apos;Brien &quot;test&quot; ")), "muestra.xlsx");
Verificar(filas.Select(f => f.Valor).SequenceEqual(["2", "1", "0", " O'Brien \"test\" "]), "normalización y texto literal");
Verificar(filas[0] == new FilaCondicion(2, 1, 10, 301, "No", "2"), "columnas y fila original");
Rechaza(() => lector.Leer(Crear("SQL", Fila(2, 10, "SI")), "muestra.xlsx"), "hoja BASE");
Rechaza(() => lector.Leer(Crear("BASE", Fila(2, 10, "SI") + Fila(3, 10, "NO")), "muestra.xlsx"), "fila 2");
Rechaza(() => lector.Leer(Crear("BASE", Fila(2, 10, " ")), "muestra.xlsx"), "Fila 2");
Rechaza(() => lector.Leer(Crear("BASE", Fila(2, 10, "NO").Replace("<is><t>NO</t></is>", "<f>1+1</f><v>2</v>")), "muestra.xlsx"), "fórmulas");

var fecha = new DateTime(2026, 12, 4);
var anterior = new VigenciaCondicion(fecha.AddDays(-5), null, "1", 2, "1", "2", 1, null);
var cerrada = anterior with { Cierre = fecha.AddDays(-2) };
var hoy = anterior with { Efecto = fecha, Valor = "2" };
CambioCondicion Revisar(params VigenciaCondicion[] vigencias) => VigenciasCondiciones.Revisar(filas[0], fecha, vigencias);
Verificar(Revisar().Accion == "Insertar", "alta nueva");
Verificar(Revisar(cerrada).Cerrar is null, "histórico cerrado");
Verificar(Revisar(anterior).Cerrar == anterior, "cierre de vigencia anterior");
Verificar(Revisar(hoy).Accion == "Sin cambio", "repetición");
Verificar(Revisar(hoy with { Valor = "1" }).Accion == "Actualizar", "cambio el mismo día");
Verificar(Revisar(hoy with { Cierre = fecha }).Accion == "Actualizar", "reapertura del día");
Verificar(Revisar(anterior, hoy).Conflicto is not null, "vigencias traslapadas");
Verificar(Revisar(hoy with { Efecto = fecha.AddDays(1) }).Conflicto is not null, "vigencia futura");

var conHora = hoy with { Efecto = fecha.AddHours(15) };
Verificar(Revisar(conHora).Accion == "Sin cambio", "misma fecha con hora");
Verificar(Revisar(conHora with { Valor = "1" }).Accion == "Actualizar", "actualiza sin duplicar por hora");
Verificar(Revisar(hoy, conHora).Conflicto is not null, "dos registros del mismo día");
Verificar(Revisar(anterior with { Cierre = fecha.AddHours(9) }, conHora).Accion == "Sin cambio", "cierre por día");

if (args is ["--producto-1", var archivo])
{
    var reales = lector.Leer(File.ReadAllBytes(archivo), archivo);
    var esperadas = (from condicion in new[] { 301, 302, 306, 303, 304, 305 }
                     from modulo in new[] { 10, 20, 30, 40, 60, 70, 80 }
                     let especial = modulo is 60 or 70
                     let valor = condicion switch
                     {
                         301 when especial => "1",
                         301 or 304 or 305 => "2",
                         302 when especial => "70",
                         _ => "0"
                     }
                     select (1, modulo, condicion, valor)).ToArray();
    Verificar(reales.Select(f => (f.Producto, f.Modulo, f.Condicion, f.Valor)).SequenceEqual(esperadas),
        "las 42 combinaciones y valores del producto 1");
    Console.WriteLine("Producto 1 verificado, 42 filas.");
}
else if (args.Length > 0)
{
    var reales = lector.Leer(File.ReadAllBytes(args[0]), args[0]);
    Verificar(reales.Length == 138 && reales.All(f => f.Producto != 610), "se usan solo las 138 filas de BASE");
    Verificar(reales.Where(f => f.Fila is 13 or 14).Select(f => f.Valor).SequenceEqual(["70", "70"]), "valores de BASE");
    Console.WriteLine("Excel original verificado.");
}

var carpeta = Directory.CreateTempSubdirectory("carga-condiciones-");
var id = Guid.NewGuid();
var ruta = Path.Combine(carpeta.FullName, $"{id:N}.json");
try
{
    var loteAnterior = new LoteCondiciones(id, 123, "muestra.xlsx", new string('A', 64), DateTimeOffset.UtcNow,
        new(fecha, [Revisar(anterior)]), EstadoCargaCondiciones.Publicando, ConfirmadoPor: 123);
    await File.WriteAllTextAsync(ruta, JsonSerializer.Serialize(loteAnterior));
    var destino = new DestinoMigracion();
    await MigracionLotesCondiciones.ImportarAsync(carpeta.FullName, destino, CancellationToken.None);
    var migrado = destino.Lote;
    Verificar(migrado is { Estado: EstadoCargaCondiciones.EnCola, ConfirmadoPor: 123 } &&
        migrado.Id == id && migrado.Revision.Cambios.SequenceEqual(loteAnterior.Revision.Cambios),
        "el historial vuelve a la cola con su revisión y su autor, sin el archivo original");
}
finally
{
    File.Delete(ruta);
    carpeta.Delete();
}
Console.WriteLine("CargaCondiciones: verificaciones correctas.");

static void Verificar(bool ok, string caso)
{
    if (!ok) throw new Exception(caso);
}

static void Rechaza(Action accion, string mensaje)
{
    try { accion(); }
    catch (ArgumentException ex) when (ex.Message.Contains(mensaje, StringComparison.Ordinal)) { return; }
    throw new Exception($"Se esperaba un rechazo que mencionara {mensaje}.");
}

static string Fila(int n, int modulo, string valor) =>
    $"""<row r="{n}"><c r="A{n}"><v>1</v></c><c r="C{n}"><v>{modulo}</v></c><c r="G{n}"><v>301</v></c><c r="L{n}" t="inlineStr"><is><t>{valor}</t></is></c></row>""";

sealed class DestinoMigracion : ICargaCondicionesStore
{
    public LoteCondiciones? Lote { get; private set; }

    public Task CrearAsync(LoteCondiciones lote, CancellationToken ct)
    {
        Lote = lote;
        return Task.CompletedTask;
    }

    public Task<RevisionCondiciones> RevisarAsync(IReadOnlyList<FilaCondicion> filas, DateTime fecha, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<ResumenLoteCondiciones>> RecientesAsync(int usuario, CancellationToken ct) => throw new NotSupportedException();
    public Task<LoteCondiciones?> LeerAsync(Guid id, int usuario, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> ActualizarRevisionAsync(Guid id, int usuario, DateTime anterior, RevisionCondiciones revision, CancellationToken ct) => throw new NotSupportedException();
    public Task ConfirmarAsync(Guid id, int usuario, DateTime efecto, CancellationToken ct) => throw new NotSupportedException();
    public Task ProcesarPendientesAsync(CancellationToken ct) => throw new NotSupportedException();
}
