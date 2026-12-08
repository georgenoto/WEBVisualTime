using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using WEBVisualTime.Entidades.ImportacionPrimas;
using WEBVisualTime.Entidades.Seguridad;

namespace WEBVisualTime.Datos.ImportacionPrimas;

public sealed class OraclePrimaImportacionStore(AppDbContext db, ISeguridadStore seguridad,
    ILogger<OraclePrimaImportacionStore> logger) : IPrimaImportacionStore
{
    const string Jobs = "TIMETMP.NSB_TEMP_PRIMA_IMPORT";
    const string Stage = "TIMETMP.NSB_TEMP_PRIMA_STAGE";
    public const string Columns = PrimaPublicacionSql.Columns;
    public static readonly string[] Keys = PrimaPublicacionSql.Keys;
    async Task<OracleConnection> Open(CancellationToken ct)
    {
        var c = new OracleConnection(db.Database.GetConnectionString());
        try { await c.OpenAsync(ct); return c; } catch { await c.DisposeAsync(); throw; }
    }
    static OracleCommand Command(OracleConnection c, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = c.CreateCommand(); cmd.BindByName = true; cmd.CommandText = sql; cmd.CommandTimeout = 120;
        foreach (var (name, value) in args)
        {
            var p = cmd.Parameters.Add(name, value is string s && s.Length > 3500 ? OracleDbType.Clob : value switch
            { string => OracleDbType.Varchar2, byte[] => OracleDbType.Blob, DateTime => OracleDbType.Date, decimal => OracleDbType.Decimal, int or long => OracleDbType.Int64, _ => OracleDbType.Varchar2 });
            p.Value = value ?? DBNull.Value;
        }
        return cmd;
    }
    static async Task<int> Execute(OracleConnection c, string sql, CancellationToken ct, params (string, object?)[] args)
    { using var cmd = Command(c, sql, args); return await cmd.ExecuteNonQueryAsync(ct); }
    static async Task<long> Count(OracleConnection c, string sql, CancellationToken ct, params (string, object?)[] args)
    { using var cmd = Command(c, sql, args); return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)); }
    static void Id(string id) { if (!Guid.TryParseExact(id, "N", out _)) throw new ArgumentException("Identificador de importación inválido."); }
    public async Task<string> CrearAsync(PrimaDocumento documento, byte[] original, int autor, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N"); using var c = await Open(ct);
        await Execute(c, $"INSERT INTO {Jobs}(ID,ARCHIVO,HUELLA,ESTADO,DOCUMENTO,ORIGINAL,AUTOR,CREADO,TOTAL,PREPARADOS,INSERTADOS,EXISTENTES) VALUES(:id,:archivo,:hash,'BORRADOR',:doc,:original,:autor,SYSDATE,0,0,0,0)", ct,
            ("id", id), ("archivo", documento.Archivo), ("hash", documento.Huella),
            ("doc", JsonSerializer.Serialize(documento)), ("original", original), ("autor", autor));
        return id;
    }
    async Task<string?> Json(string id, string column, CancellationToken ct)
    {
        Id(id); using var c = await Open(ct); using var cmd = Command(c, $"SELECT {column} FROM {Jobs} WHERE ID=:id", ("id", id));
        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) throw new KeyNotFoundException("Importación no encontrada.");
        return reader.IsDBNull(0) ? null : reader.GetString(0);
    }
    public async Task<PrimaDocumento> DocumentoAsync(string id, CancellationToken ct) => JsonSerializer.Deserialize<PrimaDocumento>((await Json(id, "DOCUMENTO", ct))!)!;
    public async Task<PrimaPlan?> PlanAsync(string id, CancellationToken ct) => await Json(id, "PLAN", ct) is { } json ? JsonSerializer.Deserialize<PrimaPlan>(json) : null;
    public async Task<PrimaCatalogos> CatalogosAsync(CancellationToken ct)
    {
        using var c = await Open(ct);
        async Task<List<PrimaOpcion>> Read(string table, string key)
        {
            using var cmd = Command(c, $"SELECT {key},MAX(TRIM(SDESCRIPT)) FROM INSUDB.{table} GROUP BY {key} ORDER BY {key}");
            using var r = await cmd.ExecuteReaderAsync(ct); var list = new List<PrimaOpcion>();
            while (await r.ReadAsync(ct)) list.Add(new(Convert.ToInt32(r.GetValue(0)), r.IsDBNull(1) ? "" : r.GetString(1)));
            return list;
        }
        return new(await Read("TABLE12", "NROLE"), await Read("TABLE9", "NOFFICE"));
    }
    public async Task ConfigurarAsync(string id, PrimaPlan plan, CancellationToken ct)
    {
        Id(id); using var c = await Open(ct);
        await VerificarEsquema(c,plan,ct);
        var catalogs = await CatalogosAsync(ct);
        if (plan.Roles.Any(x => !catalogs.Roles.Any(r => r.Codigo == x)) || plan.Regionales.Any(x => !catalogs.Regionales.Any(r => r.Codigo == x))) throw new ArgumentException("La selección contiene códigos que no existen en los catálogos.");
        if (plan.RegionalesAEliminar.Any(x => !catalogs.Regionales.Any(r => r.Codigo == x))) throw new ArgumentException("La selección de regionales a eliminar contiene códigos que no existen en los catálogos.");
        if (await Count(c, "SELECT COUNT(*) FROM INSUDB.USERS WHERE NUSERCODE=:u", ct, ("u", plan.Usuario)) != 1) throw new ArgumentException("El usuario Oracle declarado no existe en USERS.");
        var json = JsonSerializer.Serialize(plan);
        var updated = await Execute(c, $"UPDATE {Jobs} SET PLAN=:plan,PLAN_HASH=:hash,TOTAL=:total,ESTADO='REVISADO',ERROR=NULL WHERE ID=:id AND ESTADO IN ('BORRADOR','REVISADO')", ct,
            ("id", id), ("plan", json), ("hash", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))) , ("total", plan.Total));
        if (updated != 1) throw new ArgumentException("La importación ya está congelada; cree otra para modificar selecciones.");
    }
    static async Task VerificarEsquema(OracleConnection c,PrimaPlan plan,CancellationToken ct)
    {
        var constraints = new Dictionary<string,List<string>>();
        using(var cmd=Command(c,"SELECT c.CONSTRAINT_NAME,k.COLUMN_NAME FROM ALL_CONSTRAINTS c JOIN ALL_CONS_COLUMNS k ON k.OWNER=c.OWNER AND k.CONSTRAINT_NAME=c.CONSTRAINT_NAME WHERE c.OWNER='INSUDB' AND c.TABLE_NAME='TAR_HEALT_PREM' AND c.CONSTRAINT_TYPE IN ('P','U') AND c.STATUS='ENABLED' AND c.VALIDATED='VALIDATED'"))
        using(var r=await cmd.ExecuteReaderAsync(ct))
            while(await r.ReadAsync(ct)) { var name=r.GetString(0); if(!constraints.ContainsKey(name))constraints[name]=[]; constraints[name].Add(r.GetString(1)); }
        if(!constraints.Values.Any(cols=>cols.Count==Keys.Length && cols.ToHashSet().SetEquals(Keys)))
            throw new ArgumentException("La clave única validada de TAR_HEALT_PREM no coincide con los 16 campos esperados. El DBA debe verificarla antes de habilitar la carga.");
        var numeric=new Dictionary<string,(int? Precision,int? Scale)>();
        using(var cmd=Command(c,"SELECT COLUMN_NAME,DATA_PRECISION,DATA_SCALE FROM ALL_TAB_COLUMNS WHERE OWNER='INSUDB' AND TABLE_NAME='TAR_HEALT_PREM' AND DATA_TYPE='NUMBER'"))
        using(var r=await cmd.ExecuteReaderAsync(ct))
            while(await r.ReadAsync(ct))numeric[r.GetString(0)]=(r.IsDBNull(1)?null:Convert.ToInt32(r.GetValue(1)),r.IsDBNull(2)?null:Convert.ToInt32(r.GetValue(2)));
        foreach(var f in plan.Documento.Filas)
        {
            var values=new Dictionary<string,decimal?> { ["NCAPITAL_INIT"]=f.Capital,["NCAPITAL_END"]=9999999,["NAMOUNTF"]=f.Femenino,["NAMOUNTM"]=f.Masculino };
            foreach(var (name,value) in values)
            {
                if(!numeric.TryGetValue(name,out var meta))throw new ArgumentException($"El tipo Oracle de {name} no es NUMBER; revise el esquema.");
                if(value is not decimal v)continue;
                var scale=meta.Scale;
                if(scale is >=0 and <28 && decimal.Round(v,scale.Value)!=v || scale is <0 && (scale<=-28 ? v!=0 : v% (decimal)Math.Pow(10,-scale.Value)!=0))
                    throw new ArgumentException($"Fila {f.Fila}: {name} perdería decimales con la escala real de Oracle ({scale}).");
                if(meta.Precision is int precision && scale is int s && precision-s<28 && v>=(decimal)Math.Pow(10,precision-s))
                    throw new ArgumentException($"Fila {f.Fila}: {name} excede la precisión real de Oracle.");
            }
        }
    }
    public async Task EncolarAsync(string id, string revision, int confirmadoPor, CancellationToken ct)
    {
        Id(id); using var c = await Open(ct);
        // Frozen plan and status transition are committed together by this single statement.
        var changed = await Execute(c, $"UPDATE {Jobs} SET ESTADO='EN_COLA',ERROR=NULL,CONFIRMADO_POR=:actor WHERE ID=:id AND ESTADO='REVISADO' AND PLAN_HASH=:hash", ct, ("id", id), ("hash",revision), ("actor", confirmadoPor));
        if (changed == 0 && await Count(c,$"SELECT COUNT(*) FROM {Jobs} WHERE ID=:id AND PLAN_HASH=:hash AND ESTADO IN ('EN_COLA','PREPARANDO','COMPLETADO')",ct,("id",id),("hash",revision))==0)
            throw new ArgumentException("La revisión cambió. Vuelva a revisar antes de confirmar.");
    }
    public async Task ReanudarAsync(string id, string revision, int confirmadoPor, CancellationToken ct)
    {
        Id(id); using var c = await Open(ct);
        var sql = $"UPDATE {Jobs} SET ESTADO='EN_COLA',ERROR=NULL,CONFIRMADO_POR=:actor WHERE ID=:id AND ESTADO IN ('ERROR','PAUSADO') AND PLAN_HASH=:hash";
        if (await Execute(c, sql, ct, ("id", id), ("hash", revision), ("actor", confirmadoPor)) == 0)
            throw new ArgumentException("La operación o su revisión cambió. Recargue antes de reanudar.");
    }
    public async Task PausarAsync(string id,CancellationToken ct)
    {
        Id(id);using var c=await Open(ct);
        await Execute(c,$"UPDATE {Jobs} SET ESTADO='PAUSADO' WHERE ID=:id AND ESTADO IN ('EN_COLA','PREPARANDO')",ct,("id",id));
    }
    public async Task EditarAsync(string id,CancellationToken ct)
    {
        Id(id);using var c=await Open(ct);using var tx=c.BeginTransaction();
        using(var cmd=Command(c,$"SELECT ESTADO FROM {Jobs} WHERE ID=:id FOR UPDATE NOWAIT",("id",id)))
        {
            var state=(await cmd.ExecuteScalarAsync(ct))?.ToString();
            if(state is not ("ERROR" or "PAUSADO"))throw new ArgumentException("Solo puede cambiar una importación con error o pausada. Las importaciones completadas no se modifican.");
        }
        await Execute(c,$"DELETE FROM {Stage} WHERE IMPORT_ID=:id",ct,("id",id));
        await Execute(c,$"UPDATE {Jobs} SET ESTADO='BORRADOR',PLAN_HASH=NULL,CONFIRMADO_POR=NULL,PREPARADOS=0,TOTAL=0,INSERTADOS=0,EXISTENTES=0,ERROR=NULL WHERE ID=:id",ct,("id",id));
        tx.Commit();
    }
    static PrimaEstado ReadEstado(System.Data.Common.DbDataReader r) => new(r.GetString(0),r.GetString(1),r.GetString(2),Convert.ToInt64(r.GetValue(3)),Convert.ToInt64(r.GetValue(4)),Convert.ToInt64(r.GetValue(5)),Convert.ToInt64(r.GetValue(6)),r.IsDBNull(7)?null:r.GetString(7),r.GetDateTime(8),
        r.IsDBNull(9) ? null : r.GetInt32(9), r.IsDBNull(10) ? null : r.GetInt32(10));
    const string StatusColumns = "ID,ARCHIVO,ESTADO,TOTAL,PREPARADOS,INSERTADOS,EXISTENTES,ERROR,CREADO,AUTOR,CONFIRMADO_POR";
    public async Task<PrimaEstado> EstadoAsync(string id, CancellationToken ct)
    {
        Id(id); using var c = await Open(ct); using var cmd = Command(c, $"SELECT {StatusColumns} FROM {Jobs} WHERE ID=:id", ("id",id));
        using var r = await cmd.ExecuteReaderAsync(ct); if (!await r.ReadAsync(ct)) throw new KeyNotFoundException("Importación no encontrada."); return ReadEstado(r);
    }
    public async Task<List<PrimaEstado>> RecientesAsync(CancellationToken ct)
    {
        using var c = await Open(ct); using var cmd = Command(c, $"SELECT {StatusColumns} FROM {Jobs} ORDER BY CREADO DESC FETCH FIRST 30 ROWS ONLY");
        using var r = await cmd.ExecuteReaderAsync(ct); var list = new List<PrimaEstado>(); while (await r.ReadAsync(ct)) list.Add(ReadEstado(r)); return list;
    }
    public async Task<bool> ProcesarSiguienteAsync(CancellationToken ct)
    {
        using var c = await Open(ct); var ids = new List<string>();
        using (var cmd = Command(c, $"SELECT ID FROM {Jobs} WHERE ESTADO IN ('EN_COLA','PREPARANDO') AND CONFIRMADO_POR IS NOT NULL ORDER BY CREADO,ID"))
        using (var r = await cmd.ExecuteReaderAsync(ct)) { while (await r.ReadAsync(ct)) ids.Add(r.GetString(0)); }
        foreach (var id in ids)
        {
            using var tx = c.BeginTransaction();
            var consultandoPermisos = false;
            try
            {
                PrimaPlan plan; long start; int actor;
                using (var cmd = Command(c, $"SELECT PLAN,PREPARADOS,CONFIRMADO_POR FROM {Jobs} WHERE ID=:id AND ESTADO IN ('EN_COLA','PREPARANDO') AND CONFIRMADO_POR IS NOT NULL FOR UPDATE NOWAIT", ("id", id)))
                using (var r = await cmd.ExecuteReaderAsync(ct))
                {
                    if (!await r.ReadAsync(ct)) { tx.Rollback(); continue; }
                    plan = JsonSerializer.Deserialize<PrimaPlan>(r.GetString(0))!; start = Convert.ToInt64(r.GetValue(1)); actor = r.GetInt32(2);
                }
                consultandoPermisos = true;
                var permisos = await seguridad.PermisosAsync(actor, ct);
                consultandoPermisos = false;
                if (!permisos.Contains(new("CARGAR_PRIMAS", "VER")) ||
                    !permisos.Contains(new("CARGAR_PRIMAS", "EJECUTAR")) ||
                    plan.EliminarPrimasPrevias && !permisos.Contains(new("CARGAR_PRIMAS", "ELIMINAR_PRIMAS_VIGENTES")))
                {
                    tx.Rollback();
                    continue;
                }
                if (start < plan.Total)
                {
                    var count = (int)Math.Min(1000, plan.Total - start);
                    await StageBatch(c, id, plan, start, count, ct);
                    await Execute(c, $"UPDATE {Jobs} SET PREPARADOS=:n,ESTADO='PREPARANDO' WHERE ID=:id", ct, ("id",id),("n",start+count));
                }
                else await Publish(c, id, plan, actor, ct);
                tx.Commit(); return true;
            }
            catch (OracleException ex) when (!consultandoPermisos && ex.Number == 54) { tx.Rollback(); /* Another worker/publication owns the lock. */ }
            catch (OperationCanceledException) { tx.Rollback(); throw; }
            catch (Exception ex) when (!consultandoPermisos)
            {
                logger.LogError(ex,"Error de importación de primas {ImportacionId}",id);
                tx.Rollback();
                // Do not overwrite COMPLETADO if commit succeeded but its acknowledgement was lost.
                var error = ex is ArgumentException ? ex.Message : ex is OracleException oe ? $"Error Oracle ORA-{oe.Number:D5}. Revise restricciones, tipos y disponibilidad con soporte. No se confirmó este segmento/publicación." : "Error al preparar o publicar. Consulte el registro de soporte.";
                await Execute(c, $"UPDATE {Jobs} SET ESTADO='ERROR',ERROR=:error WHERE ID=:id AND ESTADO IN ('EN_COLA','PREPARANDO')", ct,("id",id),("error",error[..Math.Min(error.Length,1900)]));
                return true;
            }
        }
        return false;
    }
    static async Task StageBatch(OracleConnection c,string id,PrimaPlan plan,long start,int count,CancellationToken ct)
    {
        using var cmd = Command(c, $"INSERT INTO {Stage}(IMPORT_ID,ITEM_NO,SOURCE_ROW,{Columns}) VALUES(:job,:item,:source,{string.Join(',', Columns.Split(',').Select((_,i)=>":p"+i))})");
        cmd.ArrayBindCount=count;
        var items=Enumerable.Range(0,count).Select(i=>plan.Item(start+i)).ToArray();
        void Add(string name,OracleDbType type,object[] values) { var p=cmd.Parameters.Add(name,type); p.Value=values; }
        Add("job",OracleDbType.Varchar2,items.Select(_=>(object)id).ToArray());
        Add("item",OracleDbType.Int64,Enumerable.Range(0,count).Select(i=>(object)(start+i)).ToArray());
        Add("source",OracleDbType.Int32,items.Select(x=>(object)x.Fila.Fila).ToArray());
        object[] Values((PrimaFila Fila,int Rol,int Regional) x)
        {
            var f=x.Fila;
            return [f.Ramo,f.Producto,f.Efecto,x.Rol,f.Modulo,f.Cobertura,f.Ambito,f.Atencion,x.Regional,f.Capital,9999999m,f.AnioDesde,f.AnioHasta,f.Moneda,f.EdadDesde,f.EdadHasta,(object?)f.Femenino??DBNull.Value,(object?)f.Masculino??DBNull.Value,DBNull.Value,DateTime.Now,plan.Usuario];
        }
        var matrix=items.Select(Values).ToArray();
        for(var col=0;col<21;col++) Add("p"+col,col is 2 or 18 or 19?OracleDbType.Date:OracleDbType.Decimal,matrix.Select(v=>v[col]).ToArray());
        try { await cmd.ExecuteNonQueryAsync(ct); }
        catch(OracleException ex) when(ex.Number==24381)
        {
            var index=ex.Errors.Count>0?ex.Errors[0].ArrayBindIndex:0;
            var source=index>=0&&index<items.Length?items[index].Fila.Fila:0;
            throw new ArgumentException($"No se pudo preparar el segmento {start/1000+1}, fila Excel {source}. Revise el tipo, precisión y restricciones de Oracle. Ningún registro de este segmento fue confirmado.",ex);
        }
    }
    static async Task Publish(OracleConnection c,string id,PrimaPlan plan,int actor,CancellationToken ct)
    {
        // Serializes against other imports AND external target writers during compare/insert.
        await Execute(c,"LOCK TABLE INSUDB.TAR_HEALT_PREM IN EXCLUSIVE MODE NOWAIT",ct);
        if(await Count(c,$"SELECT COUNT(*) FROM {Stage} s WHERE s.IMPORT_ID=:id AND (NOT EXISTS(SELECT 1 FROM INSUDB.PRODMASTER p WHERE p.NBRANCH=s.NBRANCH AND p.NPRODUCT=s.NPRODUCT) OR NOT EXISTS(SELECT 1 FROM INSUDB.TAB_MODUL m WHERE m.NBRANCH=s.NBRANCH AND m.NPRODUCT=s.NPRODUCT AND m.NMODULEC=s.NMODULEC AND m.DEFFECDATE<=s.DEFFECDATE AND (m.DNULLDATE IS NULL OR m.DNULLDATE>s.DEFFECDATE)) OR NOT EXISTS(SELECT 1 FROM INSUDB.TABLE12 r WHERE r.NROLE=s.NROLE) OR NOT EXISTS(SELECT 1 FROM INSUDB.TABLE9 o WHERE o.NOFFICE=s.NOFFICE) OR NOT EXISTS(SELECT 1 FROM INSUDB.TABLE9214 a WHERE a.NGEOGRAPHAREA=s.NGEOGRAPHAREA) OR NOT EXISTS(SELECT 1 FROM INSUDB.TABLE9215 a WHERE a.NATTENSYSTEM=s.NATTENSYSTEM) OR NOT EXISTS(SELECT 1 FROM INSUDB.USERS u WHERE u.NUSERCODE=s.NUSERCODE))",ct,("id",id))>0)
            throw new ArgumentException("Existen códigos de producto, módulo vigente, rol, regional, ámbito, atención o usuario que no coinciden con los catálogos. Corrija la entrada y cree otra importación.");
        var closed=0;
        if(plan.FechaEfecto is DateTime fecha)
        {
            if(await Count(c,$"SELECT COUNT(*) FROM {Stage} WHERE IMPORT_ID=:id AND DEFFECDATE<>:fecha",ct,("id",id),("fecha",fecha.Date))>0)
                throw new ArgumentException("Las fechas preparadas no coinciden con la revisión. Cambie fecha/selección para volver a preparar los segmentos.");
            closed=await Execute(c,PrimaPublicacionSql.Close(Stage),ct,("id",id),("fecha",fecha.Date));
        }
        // Optional purge, same transaction as the insert: if publication fails,
        // nothing is deleted. All versions of the loaded product per selected office.
        var deleted=0L;
        if(plan.EliminarPrimasPrevias)
        {
            var offices=plan.EliminarTodasLasRegionales?Array.Empty<int>():plan.RegionalesAEliminar;
            foreach(var (ramo,producto) in plan.Documento.Filas.Select(f=>(f.Ramo,f.Producto)).Distinct())
            {
                var args=new (string,object?)[2+offices.Length];
                args[0]=("b",ramo);args[1]=("p",producto);
                for(var i=0;i<offices.Length;i++)args[2+i]=($"r{i}",offices[i]);
                deleted+=await Execute(c,PrimaPublicacionSql.DeleteProduct(offices.Length),ct,args);
            }
        }
        var existing=await Count(c,PrimaPublicacionSql.Existing(Stage),ct,("id",id));
        await Execute(c,PrimaPublicacionSql.MarkExisting(Stage),ct,("id",id));
        var inserted=await Execute(c,PrimaPublicacionSql.Insert(Stage),ct,("id",id));
        var total=await Count(c,$"SELECT TOTAL FROM {Jobs} WHERE ID=:id",ct,("id",id));
        if(inserted+existing!=total) throw new ArgumentException("La conciliación no coincide con el total esperado; publicación revertida.");
        await Execute(c,$"UPDATE {Stage} SET RESULTADO='INSERTADO' WHERE IMPORT_ID=:id AND RESULTADO='PREPARADO'",ct,("id",id));
        var result=plan with{TarifasAnterioresCerradas=closed,PrimasEliminadas=plan.EliminarPrimasPrevias?(long?)deleted:null};
        await Execute(c,$"UPDATE {Jobs} SET ESTADO='COMPLETADO',INSERTADOS=:n,EXISTENTES=:e,PLAN=:plan,ERROR=NULL WHERE ID=:id",ct,("id",id),("n",inserted),("e",existing),("plan",JsonSerializer.Serialize(result)));
        await Execute(c, """
            INSERT INTO TIMETMP.NSB_SEG_AUDITORIA (ACTOR_USERID, EJECUTOR_BD, EVENTO, OBJETO, CLAVE_OBJETO)
            VALUES (:actor, SYS_CONTEXT('USERENV','SESSION_USER'), 'CARGA_PRIMAS_PRODUCTO', 'TAR_HEALT_PREM', :id)
            """, ct, ("actor", actor), ("id", id));
    }
}
