-- Migracion historica para instalaciones anteriores al traslado a TIMETMP.
-- Aplicable solo a instalaciones que aun usan las tablas TEMP_VT_ dentro de INSUDB.
-- Ejecutar como INSUDB en una sesion dedicada y con VisualTime detenido.
-- Para bases donde ya existen las tablas de beneficios y primas.
-- Oracle confirma cada DDL por separado. Si falla un paso, corrija el
-- problema y vuelva a ejecutar el bloque para continuar.
DECLARE
    TYPE table_suffixes IS TABLE OF VARCHAR2(30);
    suffixes CONSTANT table_suffixes := table_suffixes(
        'BEN_REPLICA',
        'BEN_EVENTO',
        'BEN_DESTINO',
        'BEN_SNAPSHOT',
        'BEN_STAGE',
        'PRIMA_IMPORT',
        'PRIMA_STAGE'
    );
    TYPE pending_renames IS TABLE OF BOOLEAN INDEX BY PLS_INTEGER;
    pending pending_renames;
    old_name VARCHAR2(30);
    new_name VARCHAR2(30);
    old_table_count PLS_INTEGER;
    new_table_count PLS_INTEGER;
    conflict_count PLS_INTEGER;
BEGIN
    IF SYS_CONTEXT('USERENV', 'SESSION_USER') <> 'INSUDB' THEN
        RAISE_APPLICATION_ERROR(-20001, 'Ejecute la migracion como INSUDB.');
    END IF;

    -- Validar las siete parejas antes de ejecutar el primer DDL.
    FOR i IN 1 .. suffixes.COUNT LOOP
        old_name := 'TEMP_VT_' || suffixes(i);
        new_name := 'NSB_TEMP_' || suffixes(i);

        SELECT COUNT(*) INTO old_table_count
          FROM USER_TABLES
         WHERE TABLE_NAME = old_name;

        SELECT COUNT(CASE WHEN OBJECT_TYPE = 'TABLE' THEN 1 END),
               COUNT(CASE WHEN OBJECT_TYPE <> 'TABLE' THEN 1 END)
          INTO new_table_count, conflict_count
          FROM USER_OBJECTS
         WHERE OBJECT_NAME = new_name
           AND OBJECT_TYPE IN (
               'TABLE', 'VIEW', 'SEQUENCE', 'SYNONYM', 'PROCEDURE',
               'FUNCTION', 'PACKAGE', 'MATERIALIZED VIEW', 'TYPE'
           );

        IF conflict_count > 0 OR old_table_count + new_table_count <> 1 THEN
            RAISE_APPLICATION_ERROR(
                -20002,
                'Estado ambiguo o tabla ausente: ' || old_name || ' -> ' || new_name
            );
        END IF;

        pending(i) := old_table_count = 1;
    END LOOP;

    FOR i IN 1 .. suffixes.COUNT LOOP
        IF pending(i) THEN
            EXECUTE IMMEDIATE 'ALTER TABLE INSUDB.TEMP_VT_' || suffixes(i)
                           || ' RENAME TO NSB_TEMP_' || suffixes(i);
        END IF;
    END LOOP;
END;
/
