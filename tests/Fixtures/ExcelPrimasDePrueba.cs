using System.IO.Compression;
using System.Xml.Linq;

public static class ExcelPrimasDePrueba
{
    public static byte[] Book(string? max=null,string male="2661.7979",string ramo="5 Salud",bool formula=false,bool date1904=false,string? date=null)
    {
     XNamespace x="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
     var headers=new[]{"Ramo","Descripción","Producto","Fecha de efecto","Módulo","Cobertura ","Tipo Asegurado","Regional","Ámbito geográfico","Sistema de atención","Capital","Moneda ","mínima","Máxima"," Masculino","Femenino","Año de póliza inicial","Año de póliza final"};
     var values=new[]{ramo,"Salud <script>","1",date??(date1904?"44196":"45658"),"10","5 Atención","2 Asegurado","2 La Paz","1 Nacional","2 -abierto cerrado","","1 Bolivianos","0",max??"",male,"2500.1234","1","1"};
     XElement Cell(int col,int row,string value,bool text)=>new(x+"c",new XAttribute("r",$"{(char)('A'+col)}{row}"),text?new XAttribute("t","inlineStr"):null,text?new XElement(x+"is",new XElement(x+"t",value)):new XElement(x+"v",value),formula&&col==14&&row==3?new XElement(x+"f","1+1"):null);
     var data=new XDocument(new XElement(x+"worksheet",new XElement(x+"sheetData",new XElement(x+"row",new XAttribute("r",2),headers.Select((v,i)=>Cell(i,2,v,true))),new XElement(x+"row",new XAttribute("r",3),values.Select((v,i)=>Cell(i,3,v,new[]{0,1,5,6,7,8,9,11}.Contains(i)))))));
     using var ms=new MemoryStream();
     using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true))
     {
      void Write(string name,string text){using var w=new StreamWriter(zip.CreateEntry(name).Open());w.Write(text);}
      Write("xl/workbook.xml",$"<workbook xmlns='{x}' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><workbookPr date1904='{(date1904?1:0)}'/><sheets><sheet name='DATOS IMPORTADOS' sheetId='1' r:id='rId1'/></sheets></workbook>");
      Write("xl/_rels/workbook.xml.rels","<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Target='worksheets/sheet1.xml'/></Relationships>");
      Write("xl/worksheets/sheet1.xml",data.ToString());
     }
     return ms.ToArray();
    }
}
