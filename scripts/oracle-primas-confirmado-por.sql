-- Ejecutar como TIMETMP antes de desplegar la aplicación.
-- Conserva los lotes existentes. Un operador autorizado debe pausar y reanudar
-- los lotes que ya estaban en cola o en preparación para registrar su USERID.
DECLARE
    columnas NUMBER;
BEGIN
    SELECT COUNT(*) INTO columnas FROM USER_TAB_COLUMNS
    WHERE TABLE_NAME = 'NSB_TEMP_PRIMA_IMPORT' AND COLUMN_NAME = 'CONFIRMADO_POR';
    IF columnas = 0 THEN
        EXECUTE IMMEDIATE 'ALTER TABLE TIMETMP.NSB_TEMP_PRIMA_IMPORT ADD (CONFIRMADO_POR NUMBER(9))';
    END IF;
END;
/
