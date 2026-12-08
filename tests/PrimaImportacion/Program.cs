using System.Globalization;
using static ExcelPrimasDePrueba;
using WEBVisualTime.Servicios.ImportacionPrimas;
using WEBVisualTime.Entidades.ImportacionPrimas;

var checks=0;
void Check(bool condition,string message){if(!condition)throw new Exception(message);checks++;}
void Reject(Action action,string message){try{action();}catch(ArgumentException){checks++;return;}throw new Exception("Expected rejection: "+message);}
var reader=new PrimaExcelReader();
var doc=reader.Leer(Book(),"test.xlsx");var f=doc.Filas.Single();
Check(f.Efecto==new DateTime(2025,1,1),"Excel date");
Check(f.EdadDesde==0&&f.EdadHasta==0,"Maximum defaults to minimum including zero");
Check(f.Masculino==2661.7979m&&f.Femenino==2500.1234m,"Sex-specific decimals preserved");
Check(f.Ramo==5&&f.Cobertura==5&&f.RegionalOriginal==2&&f.Atencion==2,"Code cleaning");
Check(reader.Leer(Book(date1904:true),"test.xlsm").Filas[0].Efecto==f.Efecto,"1904 date system");
foreach(var culture in new[]{"es-BO","es-ES","en-US"}){CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo(culture);Check(reader.Leer(Book(),"test.xlsx").Filas[0].Masculino==f.Masculino,"Locale independent decimals");}
Reject(()=>reader.Leer(Book(ramo:"Salud 5"),"test.xlsx"),"Bad code");
Reject(()=>reader.Leer(Book(male:"2.661,79"),"test.xlsx"),"Ambiguous separators");
Reject(()=>reader.Leer(Book(male:"-1"),"test.xlsx"),"Negative premium");
Reject(()=>reader.Leer(Book(formula:true),"test.xlsx"),"Formula");
Reject(()=>reader.Leer(Book(),"test.xls"),"Legacy file");
Reject(()=>reader.Leer(Book(date:"0"),"test.xlsx"),"Invalid date range");
var plan=new PrimaPlan(doc,[2,21],[1,3],7);PrimaExcelReader.ValidarPlan(plan);
Check(plan.Total==4,"Cartesian volume");
Check(plan.Item(0).Rol==2&&plan.Item(1).Rol==21&&plan.Item(2).Regional==3,"Stable ordering and role replacement");
var renewal=plan with{FechaEfecto=new DateTime(2026,1,2)};PrimaExcelReader.ValidarPlan(renewal);
Check(renewal.Item(0).Fila.Efecto==new DateTime(2026,1,2)&&renewal.Item(3).Fila.Efecto==new DateTime(2026,1,2),"Uniform effective date across all selected combinations");
Check(renewal.Documento.Filas[0].Efecto==new DateTime(2025,1,1),"Original Excel date preserved");
Reject(()=>PrimaExcelReader.ValidarPlan(renewal with{FechaEfecto=new DateTime(2026,1,2,12,0,0)}),"Effective date cannot include time");
Reject(()=>PrimaExcelReader.ValidarPlan(renewal with{FechaEfecto=new DateTime(1800,1,1)}),"Effective date bounded");
Reject(()=>PrimaExcelReader.ValidarPlan(renewal with{Documento=doc with{Filas=[f,f with{Fila=4,Efecto=new DateTime(2024,1,1)}]}}),"Date override must detect formerly different source keys");
var roundtrip=System.Text.Json.JsonSerializer.Deserialize<PrimaPlan>(System.Text.Json.JsonSerializer.Serialize(renewal));
Check(roundtrip?.FechaEfecto==renewal.FechaEfecto&&roundtrip.Item(0).Fila.Efecto==renewal.FechaEfecto,"Effective date survives durable JSON plan serialization");
var legacy=System.Text.Json.JsonSerializer.Deserialize<PrimaPlan>("{\"Documento\":"+System.Text.Json.JsonSerializer.Serialize(doc)+",\"Roles\":[2],\"Regionales\":[1],\"Usuario\":7}");
Check(legacy is not null&&legacy.FechaEfecto==null&&legacy.Item(0).Fila.Efecto==f.Efecto,"Previously frozen plans do not silently enable renewal");
Check(legacy is not null&&!legacy.EliminarPrimasPrevias&&legacy.RegionalesAEliminar.Length==0,"Previously frozen plans do not silently enable purge");
Check(!renewal.EliminarPrimasPrevias&&renewal.RegionalesAEliminar.Length==0,"Purge is opt-in and defaults to off");
var oficina=renewal with{RegionalesAEliminar=[1,3]};
var oficinaRound=System.Text.Json.JsonSerializer.Deserialize<PrimaPlan>(System.Text.Json.JsonSerializer.Serialize(oficina));
Check(oficinaRound?.EliminarPrimasPrevias==true&&oficinaRound.RegionalesAEliminar.SequenceEqual([1,3])&&!oficinaRound.EliminarTodasLasRegionales,"Selected purge offices survive durable JSON plan serialization");
var todasRound=System.Text.Json.JsonSerializer.Deserialize<PrimaPlan>(System.Text.Json.JsonSerializer.Serialize(renewal with{EliminarTodasLasRegionales=true}));
Check(todasRound?.EliminarPrimasPrevias==true&&todasRound.EliminarTodasLasRegionales&&todasRound.RegionalesAEliminar.Length==0,"All-regionales purge survives durable JSON plan serialization");
Reject(()=>PrimaExcelReader.ValidarPlan(plan with{RegionalesAEliminar=[1,1]}),"Duplicate purge offices");
Reject(()=>PrimaExcelReader.ValidarPlan(plan with{Roles=[]}),"Empty roles");
Reject(()=>PrimaExcelReader.ValidarPlan(plan with{Regionales=[]}),"Empty offices");
Reject(()=>PrimaExcelReader.ValidarPlan(plan with{Roles=[2,2]}),"Duplicate catalog codes");
Reject(()=>PrimaExcelReader.ValidarPlan(plan with{Documento=doc with{Filas=[f,f with{Fila=4,RolOriginal=21,RegionalOriginal=1}]}}),"Duplicate after role/office replacement");
Reject(()=>PrimaExcelReader.ValidarPlan(plan with{Documento=doc with{Filas=[f,f with{Fila=4,EdadHasta=5}]}}),"Overlapping ranges");
var large=doc with{Filas=Enumerable.Range(0,50_001).Select(i=>f with{Fila=i+3,EdadDesde=i,EdadHasta=i}).ToList()};
var largePlan=new PrimaPlan(large,[2,21],[1],7);PrimaExcelReader.ValidarPlan(largePlan);
Check(largePlan.Total==100_002&&largePlan.Item(100_001).Fila.Fila==50_003,"More than 50,000 final records");
Reject(()=>PrimaExcelReader.ValidarPlan(largePlan with{Roles=Enumerable.Range(1,101).ToArray()}),"Expansion bound");
if(args.Length>0)
{
 var actual=reader.Leer(File.ReadAllBytes(args[0]),Path.GetFileName(args[0]));var actualPlan=new PrimaPlan(actual,[2,21],[1],1);PrimaExcelReader.ValidarPlan(actualPlan);
 Check(actual.Filas.Count==9&&actualPlan.Total==18,"Original template counts");
 Check(actual.Filas[6].Masculino==1718.6403m&&actual.Filas[6].Femenino==1834.5591m,"Original template sex-specific premiums");
 Check(actualPlan.Item(1).Regional==1&&actualPlan.Item(1).Rol==21,"Original template expansion");
}
Console.WriteLine($"PrimaImportacion: {checks} comprobaciones correctas.");
