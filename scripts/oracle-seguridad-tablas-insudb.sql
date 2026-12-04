-- Ejecutar como INSUDB despues de aplicar los permisos sobre TIMETMP y de ejecutar oracle-seguridad-admin.sql, en una sesion dedicada.
-- Registra el alcance de lectura del catalogo y el rol. Las asignaciones se administran en Seguridad.
WHENEVER OSERROR EXIT FAILURE ROLLBACK
WHENEVER SQLERROR EXIT SQL.SQLCODE ROLLBACK
SET DEFINE OFF
SET SERVEROUTPUT ON
SET AUTOCOMMIT OFF

DECLARE
    v_bloqueo RAW(16);
    v_rol_id RAW(16);
    v_vista_id RAW(16);
    v_accion_id RAW(16);
    v_permiso_id RAW(16);
    v_instalado NUMBER;
BEGIN
    SELECT ID
      INTO v_bloqueo
      FROM TIMETMP.NSB_SEG_ROL
     WHERE CODIGO = 'ADMINISTRADOR'
       FOR UPDATE WAIT 3;

    SELECT COUNT(*)
      INTO v_instalado
      FROM TIMETMP.NSB_SEG_AUDITORIA
     WHERE EVENTO = 'ALTA_ROL_TABLAS_INSUDB';

    IF v_instalado = 0 THEN
        SELECT ID INTO v_accion_id FROM TIMETMP.NSB_SEG_ACCION WHERE CODIGO = 'VER' AND ACTIVO = 1;

        INSERT INTO TIMETMP.NSB_SEG_ROL (CODIGO, NOMBRE, DESCRIPCION)
        SELECT 'TABLAS_INSUDB', 'Tablas_Insudb', 'Consulta de todos los catalogos INSUDB de WEBVisualTime.'
          FROM DUAL
         WHERE NOT EXISTS (SELECT 1 FROM TIMETMP.NSB_SEG_ROL WHERE CODIGO = 'TABLAS_INSUDB');

        INSERT INTO TIMETMP.NSB_SEG_VISTA (CODIGO, NOMBRE)
        SELECT 'TABLAS_INSUDB', UNISTR('Cat\00E1logo INSUDB (todas las tablas)')
          FROM DUAL
         WHERE NOT EXISTS (SELECT 1 FROM TIMETMP.NSB_SEG_VISTA WHERE CODIGO = 'TABLAS_INSUDB');

        SELECT ID INTO v_rol_id FROM TIMETMP.NSB_SEG_ROL WHERE CODIGO = 'TABLAS_INSUDB';
        SELECT ID INTO v_vista_id FROM TIMETMP.NSB_SEG_VISTA WHERE CODIGO = 'TABLAS_INSUDB';

        INSERT INTO TIMETMP.NSB_SEG_VISTA_ACCION (VISTA_ID, ACCION_ID)
        SELECT v_vista_id, v_accion_id
          FROM DUAL
         WHERE NOT EXISTS (
             SELECT 1 FROM TIMETMP.NSB_SEG_VISTA_ACCION WHERE VISTA_ID = v_vista_id AND ACCION_ID = v_accion_id
         );

        SELECT ID INTO v_permiso_id
          FROM TIMETMP.NSB_SEG_VISTA_ACCION
         WHERE VISTA_ID = v_vista_id AND ACCION_ID = v_accion_id;

        INSERT INTO TIMETMP.NSB_SEG_ROL_PERMISO (ROL_ID, VISTA_ACCION_ID)
        SELECT v_rol_id, v_permiso_id
          FROM DUAL
         WHERE NOT EXISTS (
             SELECT 1 FROM TIMETMP.NSB_SEG_ROL_PERMISO WHERE ROL_ID = v_rol_id AND VISTA_ACCION_ID = v_permiso_id
         );

        INSERT INTO TIMETMP.NSB_SEG_AUDITORIA (EJECUTOR_BD, EVENTO, OBJETO, CLAVE_OBJETO, VALOR_NUEVO)
        VALUES (SYS_CONTEXT('USERENV','SESSION_USER'), 'ALTA_ROL_TABLAS_INSUDB', 'ROL',
                RAWTOHEX(v_rol_id), '{"rol":"TABLAS_INSUDB","permisos":["TABLAS_INSUDB:VER"]}');

        DBMS_OUTPUT.PUT_LINE('Rol Tablas_Insudb registrado con permiso de consulta.');
    ELSE
        DBMS_OUTPUT.PUT_LINE('El rol inicial ya fue registrado. Se conservaron las concesiones actuales.');
    END IF;
END;
/
COMMIT;
SET DEFINE ON
