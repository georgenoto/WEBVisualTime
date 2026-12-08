-- Ejecutar como TIMETMP antes de desplegar la aplicacion sobre tablas existentes.
-- Los registros historicos sin un USERID comprobado conservan el valor NULL.
WHENEVER OSERROR EXIT FAILURE ROLLBACK
WHENEVER SQLERROR EXIT SQL.SQLCODE ROLLBACK

DECLARE
    PROCEDURE agregar_columna(p_tabla VARCHAR2, p_columna VARCHAR2) IS
        v_existe NUMBER;
    BEGIN
        SELECT COUNT(*) INTO v_existe FROM USER_TAB_COLUMNS
        WHERE TABLE_NAME = p_tabla AND COLUMN_NAME = p_columna;
        IF v_existe = 0 THEN
            EXECUTE IMMEDIATE 'ALTER TABLE TIMETMP.' || p_tabla || ' ADD (' || p_columna || ' NUMBER(9))';
        END IF;
    END;
BEGIN
    IF SYS_CONTEXT('USERENV', 'SESSION_USER') <> 'TIMETMP' THEN
        RAISE_APPLICATION_ERROR(-20001, 'Ejecute la migracion como TIMETMP.');
    END IF;

    agregar_columna('NSB_TEMP_PRIMA_IMPORT', 'AUTOR');
    agregar_columna('NSB_TEMP_BEN_REPLICA', 'CONFIRMADO_POR');
    agregar_columna('NSB_TEMP_BEN_EVENTO', 'ACTOR_USERID');
END;
/
