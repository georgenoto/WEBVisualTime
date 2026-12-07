using System.IO.Compression;

public static class ExcelCondicionesDePrueba
{
    public static byte[] Crear(string hoja, string filas, int relleno = 0)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (relleno > 0)
            {
                using var datos = zip.CreateEntry("relleno", CompressionLevel.NoCompression).Open();
                datos.Write(new byte[relleno]);
            }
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
}
