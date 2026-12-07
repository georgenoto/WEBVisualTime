# Carga Condiciones Particulares

El asistente importa la hoja `BASE` y publica en `INSUDB.SPECIFIC_FIELD_PROD`. La hoja `SQL` del Excel sirve como referencia del proceso manual.

## Plan de implementación

1. Leer los códigos en A, C y G y el valor en L. Convertir `SI` a `1` y `NO` a `2` sin distinguir mayúsculas. Conservar los demás valores. Reportar errores por fila y bloquear combinaciones repetidas.
2. Leer el Excel en memoria y consultar Oracle. Guardar la revisión, el nombre y la huella del archivo en `TIMETMP.NSB_TEMP_CONDICIONES_LOTE`. La tabla conserva los datos necesarios para el informe y la publicación.
3. Confirmar con permiso de ejecución. El trabajador bloquea la fila del lote, comprueba los permisos vigentes, verifica las vigencias bajo el bloqueo de escritores y concilia el resultado. Los cambios, el comprobante de auditoría y el estado final quedan en la misma transacción Oracle.
4. Mostrar el avance y el informe por fila. Tras un reinicio se retoman los lotes pendientes en Oracle. El comprobante de auditoría permite reconocer una publicación ya confirmada.

## Reglas

- Campos fijos de la plantilla: ramo `5`, cobertura `0`, tipo de atributo `2`, usuario Oracle `1`, requerido `1` y deshabilitado `2`. El usuario que confirma queda en la auditoría y el informe.
- La fecha de efecto se obtiene de `TRUNC(SYSDATE)` de Oracle. Si cambia después de revisar, se requiere una revisión nueva.
- Si hay una sola vigencia anterior aplicable, se cierra en la fecha de efecto. Se conservan las filas cerradas en esa fecha o antes. La fila del día se actualiza o se inserta y queda con `DNULLDATE = NULL`. Si sus datos de negocio ya coinciden, se informa **Sin cambio**.
- Una vigencia futura, varias vigencias aplicables o un cambio relevante posterior a la revisión impiden publicar el lote. El trabajador reintenta las interrupciones transitorias consultando el comprobante antes de hacer cambios.

## Habilitación desde Seguridad

En **Seguridad → Módulos**, activar `CARGA_CONDICIONES` y asignar a los roles las acciones `VER` para acceder, `PREPARAR` para revisar el Excel, `EJECUTAR` para publicar y `REPORTE` para descargar el informe. Si se usa el menú dinámico, crear un elemento activo para esa vista en **Seguridad → Menú**. La ruta `/CargaCondiciones` y el enlace requieren `VER`. Los lotes en cola quedan pendientes si la cuenta que los confirmó pierde `VER` o `EJECUTAR`. El trabajador vuelve a consultar esos permisos antes de procesarlos.

Ejecutar [el script de instalación](../scripts/oracle-carga-condiciones.sql) como `TIMETMP` antes del despliegue. La tabla de trabajo usa la convención `NSB_TEMP_` y conserva sus filas entre conexiones y reinicios, igual que las colas de Primas y Beneficios. El script concede `SELECT`, `INSERT` y `UPDATE` a `INSUDB`. Si la aplicación usa otra cuenta, el DBA debe concederle esos permisos.

En ensayo, confirmar que `DefaultConnection` puede consultar, bloquear y modificar `INSUDB.SPECIFIC_FIELD_PROD`, y consultar e insertar en la tabla de auditoría existente `TIMETMP.NSB_SEG_AUDITORIA`. Probar los cambios de vigencia, el rechazo de datos, la revocación de permisos y el reinicio del trabajador durante una publicación. Verificar que el destino, el comprobante y el estado final se confirmen juntos, incluso si el cliente pierde la respuesta del COMMIT.

## Traslado de lotes anteriores

Si el ambiente tiene historial en disco, detener las instancias de la versión anterior y ejecutar desde la carpeta de la nueva publicación, con las variables de conexión de ese ambiente:

```powershell
dotnet WEBVisualTime.Web.dll --importar-lotes-condiciones "D:\ruta\anterior\CargaCondiciones"
```

El comando lee solo los registros JSON de los lotes. Conserva sus identificadores, autores y estados, puede repetirse sin sobrescribir lotes ya importados y devuelve a la cola los que figuraban como `Publicando`. Si Oracle ya registró la publicación, el trabajador recupera el estado a partir de la auditoría. Conviene verificar el historial y los lotes pendientes en QA antes de retirar el directorio anterior y sus Excel conforme a la política de retención.

Para la prueba local del lector y las reglas de vigencia, ejecutar `dotnet run --project tests/CargaCondiciones`. Se puede pasar la ruta del Excel original como argumento para verificar la lectura de sus 138 filas.
