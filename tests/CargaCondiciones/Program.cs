using System.IO.Compression;
using Microsoft.Extensions.FileProviders;
using WEBVisualTime.Web.Infrastructure;
using WEBVisualTime.Entidades.CondicionesParticulares;
using WEBVisualTime.Servicios.CondicionesParticulares;

var lector = new CondicionesExcelReader();
var filas = lector.Leer(Excel("BASE", Fila(2, 10, "No") + Fila(3, 20, "SI") + Fila(4, 30, "0") +
    Fila(5, 40, " O&apos;Brien &quot;test&quot; ")), "muestra.xlsx");
Verificar(filas.Select(f => f.Valor).SequenceEqual(["2", "1", "0", " O'Brien \"test\" "]), "normalización y texto literal");
Verificar(filas[0] == new FilaCondicion(2, 1, 10, 301, "No", "2"), "columnas y fila original");
Rechaza(() => lector.Leer(Excel("SQL", Fila(2, 10, "SI")), "muestra.xlsx"), "hoja BASE");
Rechaza(() => lector.Leer(Excel("BASE", Fila(2, 10, "SI") + Fila(3, 10, "NO")), "muestra.xlsx"), "fila 2");
Rechaza(() => lector.Leer(Excel("BASE", Fila(2, 10, " ")), "muestra.xlsx"), "Fila 2");
Rechaza(() => lector.Leer(Excel("BASE", Fila(2, 10, "NO").Replace("<is><t>NO</t></is>", "<f>1+1</f><v>2</v>")), "muestra.xlsx"), "fórmulas");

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

if (args.Length > 0)
{
    var reales = lector.Leer(File.ReadAllBytes(args[0]), args[0]);
    Verificar(reales.Length == 138 && reales.All(f => f.Producto != 610), "se usan solo las 138 filas de BASE");
    Verificar(reales.Where(f => f.Fila is 13 or 14).Select(f => f.Valor).SequenceEqual(["70", "70"]), "valores de BASE");
    Console.WriteLine("Excel original verificado.");
}
var raiz = Path.Combine(Path.GetTempPath(), "carga-condiciones-" + Guid.NewGuid().ToString("N"));
try
{
    var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["CargaCondiciones:Habilitada"] = "true",
        ["CargaCondiciones:Directorio"] = raiz
    }).Build();
    var env = new Entorno { WebRootPath = Path.Combine(raiz, "publico") };
    var archivos = new CargaCondicionesArchivos(config, env);
    var lote = new LoteCondiciones(Guid.NewGuid(), 123, "muestra.xlsx", "huella", DateTimeOffset.UtcNow,
        new(fecha, [Revisar(anterior)]));
    await archivos.CrearAsync(lote, [1, 2], CancellationToken.None);
    Verificar(!archivos.Identificadores(pendientes: true).Any(), "revisión sin publicación en cola");
    using (var bloqueo = archivos.IntentarBloquear(lote.Id))
    {
        Verificar(bloqueo is not null, "bloqueo de lote");
        using var bloqueoDuplicado = archivos.IntentarBloquear(lote.Id);
        Verificar(bloqueoDuplicado is null, "un solo procesador por lote");
        await archivos.EncolarAsync(lote with { Estado = EstadoCargaCondiciones.EnCola, ConfirmadoPor = 123 }, CancellationToken.None);
    }
    var recuperados = new CargaCondicionesArchivos(config, env);
    var recuperado = await recuperados.LeerAsync(lote.Id, CancellationToken.None);
    Verificar(recuperados.Identificadores(pendientes: true).Single() == lote.Id &&
        recuperado?.Estado == EstadoCargaCondiciones.EnCola && recuperado.ConfirmadoPor == 123 &&
        recuperado.Revision.Cambios.SequenceEqual(lote.Revision.Cambios), "cola y revisión recuperables");
    archivos.QuitarDeCola(lote.Id);
    Verificar(!recuperados.Identificadores(pendientes: true).Any() && recuperados.Identificadores().Single() == lote.Id,
        "historial después de salir de la cola");
}
finally
{
    if (Directory.Exists(raiz))
    {
        foreach (var archivo in Directory.EnumerateFiles(raiz))
            File.Delete(archivo);
        Directory.Delete(raiz);
    }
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

static byte[] Excel(string hoja, string filas)
{
    using var buffer = new MemoryStream();
    using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
    {
        void Agregar(string entrada, string contenido)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entrada).Open());
            writer.Write(contenido);
        }
        Agregar("xl/workbook.xml", $"""
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets><sheet name="{hoja}" r:id="base"/></sheets>
            </workbook>
            """);
        Agregar("xl/_rels/workbook.xml.rels", """<Relationships><Relationship Id="base" Target="worksheets/base.xml"/></Relationships>""");
        Agregar("xl/worksheets/base.xml", $"""
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
              <row r="1">
                <c r="A1" t="inlineStr"><is><t>Producto</t></is></c>
                <c r="C1" t="inlineStr"><is><t>Módulo</t></is></c>
                <c r="G1" t="inlineStr"><is><t>Condición &#10;particular</t></is></c>
                <c r="L1" t="inlineStr"><is><t>Valor a configurar</t></is></c>
              </row>
              {filas}
            </sheetData></worksheet>
            """);
    }
    return buffer.ToArray();
}

sealed class Entorno : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "";
    public string EnvironmentName { get; set; } = "";
    public string WebRootPath { get; set; } = "";
    public string ContentRootPath { get; set; } = "";
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
