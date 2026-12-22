using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using WEBVisualTime.Entidades.CondicionesParticulares;

namespace WEBVisualTime.Servicios.CondicionesParticulares;

public sealed class CondicionesExcelReader
{
    public const int MaxBytes = 10 * 1024 * 1024;
    public const int MaxFilas = 2000;
    private static readonly XNamespace X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly string[] Columnas = ["A", "C", "G", "L"];
    private static readonly string[] Encabezados = ["PRODUCTO", "MODULO", "CONDICION PARTICULAR", "VALOR A CONFIGURAR"];

    public FilaCondicion[] Leer(byte[] bytes, string nombre)
    {
        if (bytes.Length is 0 or > MaxBytes || !string.Equals(Path.GetExtension(nombre), ".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Seleccione un archivo .xlsx de hasta 10 MB.");
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        if (zip.Entries.Sum(e => e.Length) > 80L * 1024 * 1024)
            throw new ArgumentException("El contenido descomprimido del libro supera 80 MB.");
        var libro = LeerXml(zip, "xl/workbook.xml");
        var baseId = libro.Descendants(X + "sheet").FirstOrDefault(e => (string?)e.Attribute("name") == "BASE")?.Attribute(R + "id")?.Value
            ?? throw new ArgumentException("El Excel debe incluir una hoja BASE.");
        var destino = LeerXml(zip, "xl/_rels/workbook.xml.rels").Root!.Elements()
            .FirstOrDefault(e => (string?)e.Attribute("Id") == baseId && (string?)e.Attribute("TargetMode") != "External")?.Attribute("Target")?.Value
            ?? throw new ArgumentException("La hoja BASE no se puede abrir.");
        var ruta = new Uri(new Uri("https://xlsx.invalid/xl/workbook.xml"), destino);
        if (ruta.Host != "xlsx.invalid" || !ruta.AbsolutePath.StartsWith("/xl/", StringComparison.Ordinal))
            throw new ArgumentException("La referencia de la hoja BASE no es válida.");
        var baseXml = LeerXml(zip, Uri.UnescapeDataString(ruta.AbsolutePath.TrimStart('/')));
        var textos = zip.GetEntry("xl/sharedStrings.xml") is null ? [] : LeerXml(zip, "xl/sharedStrings.xml")
            .Root!.Elements(X + "si").Select(Texto).ToArray();
        var filas = new List<FilaCondicion>();
        var errores = new List<string>();
        var claves = new Dictionary<(int, int, int), int>();
        foreach (var row in baseXml.Descendants(X + "sheetData").Elements(X + "row"))
        {
            var numero = (int?)row.Attribute("r") ?? throw new ArgumentException("No se pudo identificar una fila de BASE.");
            var celdas = row.Elements(X + "c").ToDictionary(
                c => ((string?)c.Attribute("r") ?? "").TrimEnd("0123456789".ToCharArray()), StringComparer.Ordinal);
            try
            {
                var valores = Columnas.Select(c => Valor(celdas.GetValueOrDefault(c), textos)).ToArray();
                if (numero == 1)
                {
                    if (!valores.Select(NormalizarEncabezado).SequenceEqual(Encabezados))
                        throw new ArgumentException("Los encabezados de BASE en A, C, G y L no coinciden con la plantilla.");
                    continue;
                }
                if (valores.All(string.IsNullOrWhiteSpace))
                    continue;
                var producto = Codigo(valores[0], "Producto");
                var modulo = Codigo(valores[2], "Módulo");
                var condicion = Codigo(valores[6], "Condición particular");
                var original = valores[11];
                if (string.IsNullOrWhiteSpace(original) || original.Contains('\0'))
                    throw new ArgumentException("Ingrese un valor a configurar.");
                if (claves.TryGetValue((producto, modulo, condicion), out var anterior))
                    throw new ArgumentException($"La misma combinación ya aparece en la fila {anterior}.");
                claves.Add((producto, modulo, condicion), numero);
                var valor = original.Equals("SI", StringComparison.OrdinalIgnoreCase) ? "1"
                    : original.Equals("NO", StringComparison.OrdinalIgnoreCase) ? "2" : original;
                filas.Add(new(numero, producto, modulo, condicion, original, valor));
            }
            catch (ArgumentException ex) when (numero > 1)
            {
                errores.Add($"Fila {numero}: {ex.Message}");
                if (errores.Count == 50)
                    break;
            }
            if (filas.Count > MaxFilas)
                throw new ArgumentException($"El archivo supera {MaxFilas:N0} filas de carga. Divida el lote.");
        }
        if (errores.Count != 0)
            throw new ArgumentException(string.Join("\n", errores));
        if (!baseXml.Descendants(X + "row").Any(r => (string?)r.Attribute("r") == "1") || filas.Count == 0)
            throw new ArgumentException("La hoja BASE debe incluir encabezados y al menos una fila de datos.");
        return filas.ToArray();
    }

    private static int Codigo(string valor, string campo)
    {
        if (!int.TryParse(valor.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var codigo))
            throw new ArgumentException($"{campo} debe ser un código entero no negativo.");
        return codigo;
    }

    private static string Valor(XElement? celda, string[] compartidos)
    {
        if (celda is null)
            return "";
        var tipo = (string?)celda.Attribute("t");
        if (celda.Element(X + "f") is not null || tipo is "e" or "b")
            throw new ArgumentException("Las columnas A, C, G y L requieren valores y no admiten fórmulas ni errores de Excel.");
        var valor = (string?)celda.Element(X + "v") ?? "";
        return tipo switch
        {
            "s" when int.TryParse(valor, out var indice) && indice >= 0 && indice < compartidos.Length => compartidos[indice],
            "s" => throw new ArgumentException("Hay una referencia de texto de Excel inválida."),
            "inlineStr" => Texto(celda.Element(X + "is")),
            _ => valor
        };
    }

    private static string Texto(XElement? texto) => texto is null ? "" :
        string.Concat(texto.Elements(X + "t").Concat(texto.Elements(X + "r").Elements(X + "t")).Select(t => t.Value));

    private static string NormalizarEncabezado(string texto) => string.Join(' ',
        string.Concat(texto.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            .ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static XDocument LeerXml(ZipArchive zip, string ruta)
    {
        using var stream = (zip.GetEntry(ruta) ?? throw new ArgumentException("El archivo no tiene la estructura de un libro Excel compatible.")).Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 32_000_000
        });
        return XDocument.Load(reader);
    }
}
