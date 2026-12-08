# Plan del módulo de seguridad de WEBVisualTime

Un usuario de FrontOffice puede tener varios roles. Cada rol concede acciones sobre vistas concretas. El menú se arma a partir de los permisos efectivos de la cuenta y de la estructura configurada en Oracle.

El módulo usa las tablas `TIMETMP.NSB_SEG_*`. La identidad se vincula por `USERID` a `FRONTOFFICE.USERMEMBER`. El `USERCODE` se conserva como identificador de las operaciones de primas y beneficios.

## Modelo de datos

Las ocho tablas usan una sola columna `ID` como clave primaria. Oracle la genera como `RAW(16)` con `SYS_GUID()`. Los catálogos conservan un `CODIGO` único y las tablas de relación conservan restricciones de unicidad sobre sus combinaciones funcionales.

| Tabla | Función | Clave y relaciones |
|---|---|---|
| `NSB_SEG_ACCION` | Catálogo de acciones como Ver, Editar, Actualizar, Eliminar y Reporte. | `CODIGO` único y estable. |
| `NSB_SEG_VISTA` | Catálogo de pantallas o módulos que se pueden proteger y ubicar en el menú. | `CODIGO` único, vinculado en MVC a una ruta registrada. |
| `NSB_SEG_VISTA_ACCION` | Declara qué acciones admite cada vista. | `VISTA_ID` y `ACCION_ID` forman un par único. |
| `NSB_SEG_ROL` | Catálogo de perfiles como Administrador o Diseñador de producto. | `CODIGO` único y estable, con estado activo. |
| `NSB_SEG_ROL_PERMISO` | Concede una acción sobre una vista a un rol. | `ROL_ID` y `VISTA_ACCION_ID` forman un par único y referencian las tablas de rol y de vista-acción. |
| `NSB_SEG_USUARIO_ROL` | Vincula usuarios de FrontOffice con uno o varios roles. | `USERID` y `ROL_ID` forman un par único. Conserva estado y fecha de asignación. |
| `NSB_SEG_MENU_ITEM` | Árbol de navegación con grupos, subgrupos y enlaces. | Código único, `PADRE_ID` y `VISTA_ID` opcionales, título, icono, orden y estado. Un elemento con vista es un enlace. |
| `NSB_SEG_AUDITORIA` | Historial de cambios de roles, permisos, asignaciones y menú. | ID, fecha, actor, objeto afectado y valores antes y después. El arranque inicial identifica al ejecutor Oracle. |

La relación con FrontOffice se valida al asignar un rol. Se mantiene como vínculo lógico entre esquemas para utilizar el permiso de lectura existente. Los permisos efectivos son la unión de las concesiones de las asignaciones activas a roles activos, sobre vistas y acciones activas. Cada operación considera también las reglas funcionales del flujo.

## Funciones del piloto

| Vista | Acciones a proteger | Aplicación en MVC |
|---|---|---|
| **Cargar Primas** | `VER`, `PREPARAR`, `EJECUTAR`, `REPORTE`, `ELIMINAR_PRIMAS_VIGENTES` | Ver incluye seguimiento y revisión. Preparar incluye importar y cambiar el borrador. Ejecutar cubre publicar, pausar y reanudar. Reporte cubre la descarga. La eliminación exige el permiso específico al configurar y al encolar un plan que la incluya. |
| **Replicar Tabla de Beneficios** | `VER`, `PREPARAR`, `EJECUTAR`, `REPORTE` | Ver incluye detalle y progreso. Preparar cubre crear y editar la réplica. Ejecutar cubre publicar y reintentar los trabajos habilitados. Reporte cubre el informe. La acción de restauración requiere decisión de negocio y una regla explícita antes de habilitarla. |
| **Ver Primas** | `VER` | Cubre la pantalla de consulta y sus solicitudes de datos. |
| **Seguridad** | `VER`, `ADMINISTRAR` | Ver abre el módulo. Administrar permite modificar roles, asignaciones, permisos y menú, y consultar su historial. |

Como perfil piloto, **Diseñador de producto** tendría `VER` en los tres módulos de negocio y `PREPARAR` en carga y réplica. Los permisos de ejecución, reportes y eliminación se asignarán después de validar la matriz con los responsables. `EDITAR`, `ACTUALIZAR` y `ELIMINAR` quedan disponibles en el catálogo para las pantallas que los requieran.

## Etapas de implementación

1. **Instalar la base en QA.** Crear los objetos `NSB_SEG_` en `TIMETMP` y aplicar los permisos de la aplicación. Registrar al primer administrador con una cuenta de empleado que ya pueda iniciar sesión. Revisar con el DBA la cuenta de conexión de la aplicación y los privilegios sobre las tablas nuevas. Para una cuenta técnica separada, dar lectura para resolver accesos, permisos de escritura acotados para administrar el catálogo e inserción en auditoría.
2. **Resolver permisos en ASP.NET Core.** Leer el `USERID` de la sesión y evaluar políticas por vista y acción en los controladores MVC. Proteger las rutas directas, las consultas auxiliares y los POST. En los módulos habilitados para el piloto, una acción requiere una política aplicable y una concesión vigente. Consultar la autorización actual antes de encolar publicaciones, réplicas o eliminaciones, usando la revisión exacta del plan del flujo existente. Si falla la consulta de permisos, impedir la operación y conservar una referencia de soporte.
3. **Construir la administración.** Crear pantallas para roles, su matriz de acciones por vista, asignaciones por usuario, editor de menú y auditoría. Buscar cuentas en FrontOffice en modo lectura. Registrar cada cambio y su auditoría en una transacción. Proteger la última asignación de administrador efectivo frente a bajas simultáneas.
4. **Renderizar el menú dinámico.** Vincular cada código de vista con una ruta MVC registrada. Permitir crear grupos, mover enlaces, cambiar orden y editar títulos. Validar que la jerarquía carezca de ciclos, que los enlaces cuelguen de grupos y que las vistas estén registradas. Mostrar cada enlace si el usuario tiene `VER` en la vista y ocultar grupos sin enlaces visibles. El mismo permiso rige para una URL directa.
5. **Activar y verificar el piloto.** Confirmar la matriz y asignar los roles antes de exigirla en los tres módulos. Probar un usuario sin roles, uno con varios roles, una revocación con sesión abierta, una llamada directa sin permiso, una eliminación opcional sin concesión y la auditoría de cambios. Verificar también que los usuarios con acceso puedan finalizar los flujos existentes. Extender el modelo a catálogos y a Web API cuando se defina su matriz.

## Instalación inicial del administrador

En QA, confirmar que las 15 tablas `NSB_` estén creadas en `TIMETMP` y que se hayan trasladado sus datos antes del despliegue. Para una instalación nueva se puede usar el DDL consolidado o los scripts de creación de Seguridad, Carga de Primas y Réplica de Beneficios.

Para Condiciones Particulares, aplicar también [el script de la tabla de trabajo](../scripts/oracle-carga-condiciones.sql).

Desde una sesión dedicada de SQL*Plus o SQLcl como `TIMETMP`, ejecutar `@scripts/oracle-nsb-permisos-insudb.sql`. El script concede los permisos de lectura y escritura por tabla a `INSUDB`.

En una instalación nueva, ejecutar `@scripts/oracle-seguridad-admin.sql` como `INSUDB` en una sesión dedicada, con acceso de lectura a `FRONTOFFICE.USERMEMBER`.

El script inicial valida en FrontOffice la cuenta `58793`, `gnoto@nacionalseguros.com.bo`, `e_gnoto`. Los tres datos deben corresponder a un empleado aprobado, desbloqueado, activo y con correo único. Luego carga el catálogo inicial y el grupo **Diseñador**, asigna a esa cuenta el rol `ADMINISTRADOR` con `SEGURIDAD:VER` y `SEGURIDAD:ADMINISTRAR`, y registra el arranque en auditoría. Las operaciones de primas y beneficios requieren sus propias concesiones.

Repetir el arranque para la cuenta configurada conserva el estado actual, incluso si el rol fue revocado posteriormente. Si el arranque ya registró otro `USERID`, el script detiene la ejecución. El alta inicial se confirma en una sola transacción. Ejecutar el DDL de creación una sola vez por entorno. Oracle confirma cada creación de objeto de forma implícita. Si falla durante la instalación, revisar con el DBA qué objetos quedaron creados antes de continuar. [Control de errores de SQL*Plus](https://docs.oracle.com/en/database/oracle/oracle-database/26/sqpug/using-substitution-variables-sqlplus.html)

## Habilitación desde Seguridad

Una vez instaladas las tablas, los permisos Oracle y el administrador en QA, iniciar sesión con una cuenta que tenga `SEGURIDAD:VER` y `SEGURIDAD:ADMINISTRAR`. La gestión está organizada en seis secciones.

| Sección | Uso |
|---|---|
| Roles | Crear un rol, editar su descripción o cambiar su estado. |
| Permisos | Conceder o revocar las acciones de un rol por módulo. |
| Usuarios | Asignar y revocar un rol por `USERID`. |
| Módulos | Registrar pantallas de catálogo existentes y definir su nombre y estado. Al registrar un catálogo se agregan sus acciones comunes a la matriz. |
| Menú | Crear grupos y enlaces, moverlos y ajustar su orden. |
| Auditoría | Consultar cambios administrativos, publicaciones y uso de los módulos. |

El script inicial carga los módulos base. Para colocar un catálogo en un grupo, registrarlo primero en **Módulos** y después crear su enlace en **Menú**.

La conexión usa `ConnectionStrings__DefaultConnection` de forma predeterminada. Configure `ConnectionStrings__Seguridad` si se utiliza una cuenta Oracle separada. Si se utiliza una cuenta distinta de `INSUDB`, concederle los mismos privilegios de objeto sobre las tablas `TIMETMP.NSB_SEG_*` y lectura sobre `FRONTOFFICE.USERMEMBER` para mostrar usuarios asignados y comprobar que quede un administrador habilitado.

La vista activa y los permisos vigentes controlan el acceso directo y los enlaces configurados en **Menú**. `VER` da acceso al módulo y cada operación requiere su propio permiso. Una revocación se aplica en la siguiente solicitud. Si la aplicación no puede consultar los permisos, deniega el acceso.

En **Auditoría → Uso de módulos** se muestran las últimas 50 entradas de Cargar Primas, Replicar Tabla de Beneficios y Carga de Condiciones Particulares. Se guarda el `USERID` de FrontOffice, la fecha y hora de Oracle, el código del módulo y la acción solicitada. Las aperturas y las solicitudes de operación se registran en `TIMETMP.NSB_SEG_AUDITORIA` con el evento `USO_MODULO`. Las publicaciones completadas conservan sus comprobantes propios.

La cuenta de conexión de Seguridad usa el permiso `INSERT` existente sobre `TIMETMP.NSB_SEG_AUDITORIA`. Las acciones auditadas requieren que la escritura de bitácora se confirme antes de continuar.

Primas guarda el `USERID` de quien importa (`AUTOR`) y quien confirma o reanuda (`CONFIRMADO_POR`) en `NSB_TEMP_PRIMA_IMPORT`. La publicación registra su identificador y confirmador en `NSB_SEG_AUDITORIA` con el evento `CARGA_PRIMAS_PRODUCTO`. La réplica de beneficios guarda `ACTOR_USERID` en `NSB_TEMP_BEN_EVENTO` y conserva el confirmador en `NSB_TEMP_BEN_REPLICA` para atribuir los eventos del trabajador. Condiciones Particulares guarda el autor y confirmador en su tabla de lotes y el confirmador en su comprobante de publicación.

Para actualizar las tablas existentes de Primas y Beneficios, aplicar [la migración del usuario de auditoría](../scripts/oracle-auditoria-actor-procesos.sql) antes del despliegue. Los registros históricos cuyo responsable se desconoce conservan `NULL`. La cuenta Oracle de publicación de Primas necesita el permiso de inserción sobre `TIMETMP.NSB_SEG_AUDITORIA` para guardar el comprobante.

## Actualización de un ambiente existente

1. Confirmar en el ambiente que haya una cuenta con `SEGURIDAD:VER` y `SEGURIDAD:ADMINISTRAR`. Desde **Seguridad**, revisar y asignar por rol los permisos de `CARGAR_PRIMAS`, `VER_PRIMAS` y los catálogos que usa cada equipo. Revisar también los enlaces activos del menú. Las cuentas que usaban el acceso anterior por defecto requieren concesiones explícitas.
2. Una vez que terminen las publicaciones en curso, detener las instancias de la versión anterior. Aplicar [la migración de la cola de Primas](../scripts/oracle-primas-confirmado-por.sql) como `TIMETMP` y verificar los permisos de la cuenta de conexión. La columna añadida permite registrar el `USERID` que autoriza cada lote. Las instalaciones nuevas la incluyen en el DDL de Primas.
3. Desplegar en QA y probar con una cuenta administradora, una de consulta y una operadora. Comprobar acceso por menú y URL, carga, confirmación, reanudación, informe y revocación. Los planes que eliminan primas requieren además `ELIMINAR_PRIMAS_VIGENTES`.
4. Para los lotes que quedaron en cola o en preparación antes del cambio, un operador autorizado debe usar **Pausar preparación** y luego **Reanudar carga**. Se conservan los segmentos preparados y el nuevo intento registra el `USERID` que lo autoriza. Si la cuenta pierde un permiso requerido después de confirmar, el trabajador deja pendiente el siguiente segmento o publicación.

La réplica aplica sus permisos en todo momento. `VER` habilita el enlace, el historial, el detalle y el progreso. `PREPARAR` habilita crear y editar la revisión. `EJECUTAR` habilita confirmar la réplica y gestionar el avance. `REPORTE` habilita la descarga del informe. Las tablas de control deben estar accesibles en Oracle para que la pantalla y el proceso de cola puedan operar.

### Rol Tablas_Insudb

El script `scripts/oracle-seguridad-tablas-insudb.sql` registra el rol **Tablas_Insudb** y le concede `TABLAS_INSUDB:VER`. Ese permiso cubre la consulta de todos los catálogos MVC del bloque **INSUDB**, incluidos los que se incorporen después. Los permisos de creación, edición, actualización y eliminación se asignan a cada catálogo en **Permisos**.

Ejecute el script como `INSUDB` después del alta del administrador. El rol queda disponible en **Seguridad → Usuarios** para asignarlo por `USERID`. El grupo **INSUDB** muestra los catálogos disponibles a quienes tienen `TABLAS_INSUDB:VER`. Las concesiones sobre catálogos específicos permiten acceder por URL y mediante los enlaces configurados en **Menú**. Un catálogo desactivado queda oculto y rechaza el acceso directo.
