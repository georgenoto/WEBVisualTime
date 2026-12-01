# Autenticación de VisualTime

VisualTime Web busca el correo en `FRONTOFFICE.USERMEMBER.EMAILLOW` y valida la contraseña dentro del proceso de ASP.NET Core. La DLL legada identifica el formato de `USERPWD` como Base64 de una contraseña UTF-16LE cifrada por ASP.NET Membership. La configuración adjunta usa AES en modo CBC con el IV que establece Membership y relleno PKCS#7. VisualTime compara el texto cifrado calculado con el almacenado. La clave se usa exclusivamente para esta verificación y la cookie se protege con Data Protection.

## Configuración

- Inyecte `FrontOfficeAuth__DecryptionKey` desde el almacén de secretos del ambiente. En desarrollo, el identificador de User Secrets es `WEBVisualTime.Web.FrontOffice`. El valor corresponde al atributo `decryptionKey` del entorno de Oracle que se utilizará.
- Por defecto se usa `ConnectionStrings__DefaultConnection`. Configure `ConnectionStrings__FrontOffice` cuando se requiera una cuenta Oracle separada con permiso de lectura sobre `FRONTOFFICE.USERMEMBER`.
- En despliegues con varias instancias, configure un repositorio compartido y protegido para las claves de Data Protection de ASP.NET Core.

## Reglas de acceso

El correo debe resolver una sola fila. La cuenta debe estar aprobada y desbloqueada. Las cuentas inactivas o anónimas quedan excluidas. El acceso general se concede a empleados elegibles según `ISEMPLOYEE`. La configuración `Access` por `USERID` permite autorizar o excluir explícitamente una cuenta elegible.

Las rutas MVC y el menú de módulos requieren una sesión activa. Para preparar una carga de primas o una réplica de beneficios, la aplicación toma el `USERCODE` de la cuenta y el flujo comprueba que exista en `INSUDB.USERS.NUSERCODE`. El estado de la cuenta y su código se vuelven a consultar cada cinco minutos durante la sesión.

La consulta utiliza acceso de solo lectura. VisualTime respeta el bloqueo almacenado en Oracle y limita sus propios intentos a tres fallos por cuenta en una ventana de diez minutos. Este contador se mantiene en memoria de cada instancia de VisualTime. Los intentos registrados por el portal legado y sus fechas siguen administrados por ese portal.

## Configuración de la API

La API registra sus rutas CRUD cuando se configuran `ApiAuth__Authority` y `ApiAuth__Audience`. La autoridad debe ser un emisor HTTPS de tokens JWT. Se requiere `visualtime.api.read` para GET y HEAD, y `visualtime.api.write` para escrituras. El emisor puede publicar esos permisos en `scope` o `scp`.
