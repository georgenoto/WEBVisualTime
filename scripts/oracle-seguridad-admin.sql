-- Ejecutar con SQL*Plus como INSUDB, en una sesion dedicada, despues de crear el esquema y aplicar oracle-nsb-permisos-insudb.sql.
-- Valida la identidad configurada antes de asignar el rol inicial.
WHENEVER OSERROR EXIT FAILURE ROLLBACK
WHENEVER SQLERROR EXIT SQL.SQLCODE ROLLBACK
SET DEFINE OFF
SET SERVEROUTPUT ON
SET AUTOCOMMIT OFF

DECLARE
    c_userid CONSTANT NUMBER(9) := 58793;
    c_email CONSTANT VARCHAR2(255) := 'gnoto@nacionalseguros.com.bo';
    c_username CONSTANT VARCHAR2(255) := 'e_gnoto';
    v_bootstraps NUMBER;
    v_admin_anterior NUMBER;
    v_cuenta_valida NUMBER;
    v_rol_id RAW(16);
    v_asignacion_id RAW(16);
    v_grupo_id RAW(16);
BEGIN
    LOCK TABLE TIMETMP.NSB_SEG_ROL IN SHARE ROW EXCLUSIVE MODE NOWAIT;

    SELECT COUNT(*), MAX(USUARIO_AFECTADO)
      INTO v_bootstraps, v_admin_anterior
      FROM TIMETMP.NSB_SEG_AUDITORIA
     WHERE EVENTO = 'ALTA_ADMIN_INICIAL';

    IF v_bootstraps > 0 THEN
        IF v_bootstraps <> 1 OR v_admin_anterior IS NULL OR v_admin_anterior <> c_userid THEN
            RAISE_APPLICATION_ERROR(-20002, 'El administrador inicial ya se registro. Use la administracion de seguridad para otras asignaciones.');
        END IF;

        DBMS_OUTPUT.PUT_LINE('El administrador inicial ya se registro. Se conservaron las asignaciones actuales.');
    ELSE
        SELECT COUNT(*)
          INTO v_cuenta_valida
          FROM FRONTOFFICE.USERMEMBER u
         WHERE u.USERID = c_userid
           AND LOWER(u.EMAIL) = c_email
           AND u.EMAILLOW = c_email
           AND LOWER(u.USERNAME) = c_username
           AND u.ISAPPROVED = 1
           AND u.ISLOCKEDOUT = 0
           AND NVL(u.ISINACTIVE, 0) = 0
           AND NVL(u.ISANONYMOUS, 0) = 0
           AND u.ISEMPLOYEE = 1
           AND u.USERPWD IS NOT NULL
           AND (SELECT COUNT(*) FROM FRONTOFFICE.USERMEMBER m WHERE m.EMAILLOW = u.EMAILLOW) = 1;

        IF v_cuenta_valida <> 1 THEN
            RAISE_APPLICATION_ERROR(-20003, 'El USERID, correo y nombre de usuario deben coincidir con una cuenta de empleado habilitada y de correo unico en FrontOffice.');
        END IF;

        INSERT INTO TIMETMP.NSB_SEG_ACCION (CODIGO, NOMBRE)
        SELECT 'VER', 'Ver' FROM DUAL UNION ALL
        SELECT 'EDITAR', 'Editar' FROM DUAL UNION ALL
        SELECT 'ACTUALIZAR', 'Actualizar' FROM DUAL UNION ALL
        SELECT 'ELIMINAR', 'Eliminar' FROM DUAL UNION ALL
        SELECT 'REPORTE', 'Reporte' FROM DUAL UNION ALL
        SELECT 'PREPARAR', 'Preparar' FROM DUAL UNION ALL
        SELECT 'EJECUTAR', 'Ejecutar' FROM DUAL UNION ALL
        SELECT 'ELIMINAR_PRIMAS_VIGENTES', 'Eliminar primas vigentes' FROM DUAL UNION ALL
        SELECT 'ADMINISTRAR', 'Administrar seguridad' FROM DUAL;

        INSERT INTO TIMETMP.NSB_SEG_VISTA (CODIGO, NOMBRE)
        SELECT 'SEGURIDAD', 'Seguridad' FROM DUAL UNION ALL
        SELECT 'CARGAR_PRIMAS', 'Cargar Primas' FROM DUAL UNION ALL
        SELECT 'REPLICAR_BENEFICIOS', 'Replicar Tabla de Beneficios' FROM DUAL UNION ALL
        SELECT 'VER_PRIMAS', 'Ver Primas' FROM DUAL;

        INSERT INTO TIMETMP.NSB_SEG_VISTA_ACCION (VISTA_ID, ACCION_ID)
        SELECT v.ID, a.ID
          FROM (
              SELECT 'SEGURIDAD' VISTA, 'VER' ACCION FROM DUAL UNION ALL
              SELECT 'SEGURIDAD', 'ADMINISTRAR' FROM DUAL UNION ALL
              SELECT 'CARGAR_PRIMAS', 'VER' FROM DUAL UNION ALL
              SELECT 'CARGAR_PRIMAS', 'PREPARAR' FROM DUAL UNION ALL
              SELECT 'CARGAR_PRIMAS', 'EJECUTAR' FROM DUAL UNION ALL
              SELECT 'CARGAR_PRIMAS', 'REPORTE' FROM DUAL UNION ALL
              SELECT 'CARGAR_PRIMAS', 'ELIMINAR_PRIMAS_VIGENTES' FROM DUAL UNION ALL
              SELECT 'REPLICAR_BENEFICIOS', 'VER' FROM DUAL UNION ALL
              SELECT 'REPLICAR_BENEFICIOS', 'PREPARAR' FROM DUAL UNION ALL
              SELECT 'REPLICAR_BENEFICIOS', 'EJECUTAR' FROM DUAL UNION ALL
              SELECT 'REPLICAR_BENEFICIOS', 'REPORTE' FROM DUAL UNION ALL
              SELECT 'VER_PRIMAS', 'VER' FROM DUAL
          ) semilla
          JOIN TIMETMP.NSB_SEG_VISTA v ON v.CODIGO = semilla.VISTA
          JOIN TIMETMP.NSB_SEG_ACCION a ON a.CODIGO = semilla.ACCION;

        INSERT INTO TIMETMP.NSB_SEG_MENU_ITEM (CODIGO, TITULO, ORDEN)
        VALUES ('GRUPO_DISENADOR', UNISTR('Dise\00F1ador'), 10)
        RETURNING ID INTO v_grupo_id;

        INSERT INTO TIMETMP.NSB_SEG_MENU_ITEM (CODIGO, PADRE_ID, VISTA_ID, TITULO, ORDEN)
        SELECT semilla.CODIGO, v_grupo_id, v.ID, v.NOMBRE, semilla.ORDEN
          FROM (
              SELECT 'MENU_CARGAR_PRIMAS' CODIGO, 'CARGAR_PRIMAS' VISTA, 10 ORDEN FROM DUAL UNION ALL
              SELECT 'MENU_REPL_BENEFICIOS', 'REPLICAR_BENEFICIOS', 20 FROM DUAL UNION ALL
              SELECT 'MENU_VER_PRIMAS', 'VER_PRIMAS', 30 FROM DUAL
          ) semilla
          JOIN TIMETMP.NSB_SEG_VISTA v ON v.CODIGO = semilla.VISTA;

        INSERT INTO TIMETMP.NSB_SEG_MENU_ITEM (CODIGO, VISTA_ID, TITULO, ORDEN)
        SELECT 'MENU_SEGURIDAD', ID, NOMBRE, 20
          FROM TIMETMP.NSB_SEG_VISTA
         WHERE CODIGO = 'SEGURIDAD';

        INSERT INTO TIMETMP.NSB_SEG_ROL (CODIGO, NOMBRE, DESCRIPCION)
        VALUES ('ADMINISTRADOR', 'Administrador', 'Gestion de roles, permisos, usuarios y menu.')
        RETURNING ID INTO v_rol_id;

        INSERT INTO TIMETMP.NSB_SEG_ROL_PERMISO (ROL_ID, VISTA_ACCION_ID)
        SELECT v_rol_id, va.ID
          FROM TIMETMP.NSB_SEG_VISTA_ACCION va
          JOIN TIMETMP.NSB_SEG_VISTA v ON v.ID = va.VISTA_ID
          JOIN TIMETMP.NSB_SEG_ACCION a ON a.ID = va.ACCION_ID
         WHERE v.CODIGO = 'SEGURIDAD' AND a.CODIGO IN ('VER', 'ADMINISTRAR');

        IF SQL%ROWCOUNT <> 2 THEN
            RAISE_APPLICATION_ERROR(-20004, 'No se pudieron conceder ambos permisos del administrador inicial.');
        END IF;

        INSERT INTO TIMETMP.NSB_SEG_USUARIO_ROL (USERID, ROL_ID)
        VALUES (c_userid, v_rol_id)
        RETURNING ID INTO v_asignacion_id;

        INSERT INTO TIMETMP.NSB_SEG_AUDITORIA
            (EJECUTOR_BD, EVENTO, OBJETO, CLAVE_OBJETO, USUARIO_AFECTADO, VALOR_NUEVO)
        VALUES
            (SYS_CONTEXT('USERENV', 'SESSION_USER'), 'ALTA_ADMIN_INICIAL', 'NSB_SEG_USUARIO_ROL',
             RAWTOHEX(v_asignacion_id), c_userid,
             '{"rol":"ADMINISTRADOR","permisos":["SEGURIDAD:VER","SEGURIDAD:ADMINISTRAR"]}');

        DBMS_OUTPUT.PUT_LINE('Administrador inicial registrado y evento de auditoria generado.');
    END IF;
END;
/
COMMIT;
SET DEFINE ON
