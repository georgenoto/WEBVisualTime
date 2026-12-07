# Carga Condiciones Particulares

El asistente importa la hoja `BASE` y publica en `INSUDB.SPECIFIC_FIELD_PROD`. La hoja `SQL` del Excel sirve como referencia del proceso manual.

## Plan de implementación

1. Leer los códigos en A, C y G y el valor en L. Convertir `SI` a `1` y `NO` a `2` sin distinguir mayúsculas. Conservar los demás valores. Reportar errores por fila y bloquear combinaciones repetidas.
2. Consultar Oracle y presentar el valor actual, el propuesto y la vigencia que se cerraría. Guardar la revisión junto con el Excel original y su huella.
3. Confirmar con permiso de ejecución. El trabajador vuelve a consultar bajo un bloqueo de escritores, aplica el lote, concilia el resultado y registra el comprobante en la auditoría existente dentro de una sola transacción.
4. Mostrar el avance y el informe por fila. Tras un reinicio, recuperar el lote desde disco y consultar el comprobante en Oracle para reconocer una publicación ya confirmada.

## Reglas

- Campos fijos de la plantilla: ramo `5`, cobertura `0`, tipo de atributo `2`, usuario Oracle `1`, requerido `1` y deshabilitado `2`. El usuario que confirma queda en la auditoría y el informe.
- La fecha de efecto se obtiene de `TRUNC(SYSDATE)` de Oracle. Si cambia después de revisar, se requiere una revisión nueva.
- Si hay una sola vigencia anterior aplicable, se cierra en la fecha de efecto. Se conservan las filas cerradas en esa fecha o antes. La fila del día se actualiza o se inserta y queda con `DNULLDATE = NULL`. Si sus datos de negocio ya coinciden, se informa **Sin cambio**.
- Una vigencia futura, varias vigencias aplicables o un cambio relevante posterior a la revisión impiden publicar el lote. El trabajador reintenta las interrupciones transitorias consultando el comprobante antes de hacer cambios.

## Habilitación desde Seguridad

En **Seguridad → Módulos**, activar `CARGA_CONDICIONES` y asignar a los roles las acciones `VER` para acceder, `PREPARAR` para revisar el Excel, `EJECUTAR` para publicar y `REPORTE` para descargar el informe. Si se usa el menú dinámico, crear un elemento activo para esa vista en **Seguridad → Menú**. La ruta `/CargaCondiciones` y el enlace requieren `VER`. Los lotes en cola quedan pendientes si la cuenta que los confirmó pierde `VER` o `EJECUTAR`. El trabajador vuelve a consultar esos permisos antes de procesarlos.

Por defecto, los lotes se guardan en `App_Data/CargaCondiciones` dentro de la raíz de la aplicación. Una ruta existente en `CargaCondiciones:Directorio` se conserva para recuperar los lotes anteriores. Para indicar una ruta de almacenamiento persistente o compartida, el servidor puede usar la variable de entorno `CargaCondiciones__Directorio` con una ruta absoluta fuera de `wwwroot`. La cuenta de servicio requiere permisos de lectura y escritura. El directorio contiene los originales y los informes y debe persistir entre despliegues. Si hay varias instancias, el directorio compartido debe respetar los bloqueos y los reemplazos atómicos.

En ensayo, confirmar que `DefaultConnection` puede consultar, bloquear y modificar `INSUDB.SPECIFIC_FIELD_PROD`, y consultar e insertar en la tabla de auditoría existente `TIMETMP.NSB_SEG_AUDITORIA`. Probar la inserción, la actualización del mismo día, el cierre de una vigencia anterior, el rechazo de traslapes, los cambios externos, el rollback ante un error de integridad y la recuperación tras confirmar el lote. Para probar la recuperación posterior al COMMIT, interrumpir el trabajador antes de que guarde el resultado en disco y verificar que reconoce el comprobante Oracle del mismo lote.

Para la prueba local del lector y las reglas de vigencia, ejecutar `dotnet run --project tests/CargaCondiciones`. Se puede pasar la ruta del Excel original como argumento para verificar la lectura de sus 138 filas.
