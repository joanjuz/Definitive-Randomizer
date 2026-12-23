# Gestor de perfiles (juegos 3DS)

La sección **Perfiles** es la superficie principal para gestionar, compartir y aplicar perfiles [Profile V2](../contracts/PROFILE_V2.md). Sustituye a Global Template como sección independiente: la receta clásica sigue disponible en la pestaña **Receta clásica (Global Template)** del propio gestor, y los Global Template se importan como perfiles.

No hay un motor nuevo. El gestor usa la infraestructura existente:

- lector y escritor estrictos de Profile V2;
- conversores desde Global Template v1 y Profile V1;
- creación desde el historial;
- `ProfileRunner` para planificar, ejecutar, deshacer y rehacer.

Crear, importar, editar, guardar y planificar nunca modifican el proyecto. Solo lo hace **Aplicar al proyecto**, después de un plan, como una única transacción registrada en Historial V3.

## Biblioteca

- Carpeta `%LOCALAPPDATA%\DefinitiveRandomizer\profiles`, con un archivo `<id>.drprofile.json` por perfil. La variable de entorno `DR_PROFILE_LIBRARY` la redirige (pruebas y entornos aislados).
- Un archivo que no se puede leer aparece en la lista con su motivo y nunca se reescribe.
- **Retirar de la biblioteca** mueve el archivo a la subcarpeta `eliminados`, sin borrarlo ni reemplazar una retirada anterior.
- Un perfil importado o creado es un borrador **sin guardar** hasta que se guarda. Guardar escribe solo su propio archivo, con reemplazo atómico. Si ya existe un perfil con la misma identidad, se pide confirmación antes de reemplazarlo.

## Oficiales

Encima de la biblioteca, la sección **Oficiales** lista los perfiles del catálogo que trae la aplicación para el juego abierto. Son de solo lectura: se planifican y se aplican igual que un perfil propio, con una semilla nueva en cada ejecución y los complementos que elijas antes de planificar, y **Duplicar para editar** guarda una copia editable en la biblioteca. Si el catálogo no corresponde a esta versión, la sección lo indica en una línea y no ofrece nada que ejecutar. Contrato y detalles: [OFFICIAL_CATALOG.md](../contracts/OFFICIAL_CATALOG.md).

## Crear e importar

- **Crear desde el historial**: `ProfileV2FromHistory.FromProject`, que lee el historial sin recuperarlo. Las notas y los diagnósticos se muestran en el resumen.
- **Importar…** detecta el formato:
  - Profile V2, con el lector estricto;
  - Profile V1 y Global Template v1, con los conversores;
  - historial exportado, con `ProfileV2FromHistory.FromImport`.

  Un Global Template de cualquier juego (`ANY`) toma la familia del proyecto abierto. El archivo de origen solo se lee. Los assets de la receta guardados junto a ella (CSV y listas de versiones anteriores) se incorporan si tienen el SHA-256 declarado (`ProfileLibrary.ImportFile`). También se usa la copia del paquete opcional incluido con la aplicación si su SHA-256 coincide, como al guardar la receta.

## Detalle del perfil

- **Compatibilidad** con el proyecto abierto: plataforma y familia. Un perfil limitado a algunos juegos de la familia (por ejemplo, solo UM) se puede revisar, pero no aplicar, porque el proyecto solo se identifica por su familia. Un perfil de otro juego se puede revisar, editar y exportar, pero no aplicar. También se indican las operaciones sin ejecutor en esta versión.
- **Resumen**: nombre, autor y descripción editables; cobertura y omisiones; reproducción posible, explicada y separada de la verificación; notas de la creación o conversión; detalles técnicos plegados (identidades, huellas, esquema de semillas, algoritmos, procedencia y verificaciones declaradas, que no acreditan).
- **Operaciones**: lista ordenada con selección para la aplicación, semilla, reproducción y estado. El panel inferior muestra requisitos, dependencias, orden, conflictos, precondiciones, semilla registrada, flujo heredado, omisiones y configuración.
  - La selección respeta las dependencias. Marcar una operación marca aquello de lo que depende. Desmarcarla desmarca lo que depende de ella. Un flujo heredado y una receta convertida se seleccionan enteros. La interfaz indica qué otras operaciones cambiaron. El runner sigue rechazando cualquier selección inválida.
  - **Renombrar** cambia solo el título, no la identidad, la semilla ni el orden.
  - **Quitar del perfil** rechaza retirar una dependencia de otra operación, parte de un flujo o todas las operaciones. Lo retirado queda declarado como omisión («retirada en el gestor de perfiles») y la cobertura pasa a parcial. Para no aplicar una operación solo esta vez, basta con desmarcarla.
- **Semillas**:
  - Política del perfil: nueva semilla en cada aplicación o semilla fija. La fija es canónica según su esquema: `dr-seed-1` UInt64, `xy-v1` 0–2147483647. `legacy-int32` solo admite semilla por ejecución.
  - **Nuevas semillas, mismas reglas**: acción explícita, solo en perfiles `dr-seed-1`. Las semillas registradas de los tipos que derivan semillas pasan a `derived`. Cada flujo heredado incrustado recibe una semilla `legacy-int32` nueva no negativa. Los tipos que no derivan conservan la suya, y también las operaciones cuyo ejecutor necesita la semilla registrada (borradores de MT y tutores Gen7 con `Draws`, tiendas Gen7 y plantillas del estudio, `RequiresRecordedSeed`): cuentan como conservadas y repetirán su resultado. Configuración, orden e identidades no cambian.
- **Aplicar**:
  - Semilla de esta aplicación: sortear o indicar una. Con un perfil de semilla fija se puede usar otra con las mismas reglas: se planifica una copia por ejecución en memoria y el perfil guardado no cambia. Las operaciones con semilla registrada y los flujos del historial usan siempre la suya.
  - **Planificar**: `ProfileRunner.Plan`. Muestra si se puede aplicar, los motivos de bloqueo (código y operación), las notas, la semilla, la reproducción posible de lo seleccionado y los avisos de huellas de entrada distintas.
  - **Aplicar al proyecto**: `ProfileRunner.ExecuteAsync` en segundo plano, con el progreso del runner y **Cancelar**. Mientras se aplica solo quedan disponibles el progreso y **Cancelar**: la biblioteca, crear, importar, guardar, exportar, retirar, editar, la selección, otra planificación o aplicación y deshacer o rehacer quedan desactivados y se rechazan aunque se invoquen por otra vía; tampoco se puede salir de la sección. Los controles se recuperan tras el éxito, el fallo o la cancelación. El runner, además, rechaza confirmar sobre un cambio concurrente. El informe separa la cobertura, la reproducción posible y la verificación (nunca verificada), e indica si se puede deshacer. Después, el proyecto se recarga y el gestor vuelve a mostrar el mismo perfil y el informe.
  - **Guía de niveles**: tras una aplicación correcta se guarda `level-caps.txt` en la raíz del proyecto y el aviso ofrece abrirla. Un fallo al generarla se indica en el informe y no deshace la aplicación ([GUIA_NIVELES.md](GUIA_NIVELES.md)).
  - **Aplicaciones de perfiles en este proyecto**: las aplicaciones registradas en el historial (`ProfileApplication`), con **Deshacer** o **Rehacer** la aplicación entera (`ProfileRunner.Undo` y `Redo`), sin volver a randomizar.

## Exportar

- **Exportar…** guarda el perfil (`.drprofile.json`) sin la ROM, archivos del juego ni rutas de este equipo.
- **Exportar como Global Template…** usa `ProfileV2Converter.ToGlobalTemplate`, que rechaza lo que el formato anterior no puede representar.
- **Duplicar** crea una copia con otra identidad de perfil (`ProfileV2.Duplicate`).

## Límites

- La configuración de cada operación se muestra, pero no se edita en el gestor. Se edita en los editores y se vuelve a crear el perfil desde el historial.
- Los requisitos que solo `Capabilities` puede responder (parches o capacidades no implicados por el tipo) bloquean el plan (`requirement-unverifiable`). El gestor no los confirma por el usuario; la operación se puede desmarcar.
- El Batch desde un perfil está en Batch ROM Builder ([BATCH_PERFILES.md](BATCH_PERFILES.md)), no en el gestor.
- Tras aplicar, el proyecto se recarga como tras un Global Template, y el borrador sin guardar se conserva en memoria.
- Los templates creados que una receta anterior guarda solo en una carpeta `.assets` junto a ella se incorporan al importarla si el archivo tiene el SHA-256 registrado. Si falta o es otro, aparecen como omisión «Templates creados cuyo contenido no está incorporado» y la cobertura queda parcial.

## Datos de versiones anteriores

Actualizar desde Preview 4 (o una versión anterior compatible) no modifica nada del usuario:

- **Proyectos e historiales**: el diario se lee tal cual (versiones 1 y 2). Sus entradas no adquieren semillas, configuración ni procedencia. Al registrar una operación nueva se añade la extensión V3 solo para ella.
- **Crear un perfil desde un historial antiguo**: sus entradas no describen la operación, así que el gestor lo rechaza e indica la vía anterior. En **Receta clásica (Global Template)**, «Crear desde historial» (o «Cargar» un historial exportado), guardar la receta e importarla aquí.
- **Global Template, Profile V1 e historiales exportados**: se importan como perfiles con los conversores. Lo que no se puede llevar se declara como omisión y la cobertura pasa a parcial. Los assets guardados junto a la receta se incorporan por SHA-256.
- **Dependencias estrictas**: un perfil exige cada CSV o lista con su SHA-256. Si la receta declara un archivo distinto del instalado y no está a su lado, el plan se bloquea con el motivo. La receta clásica, en cambio, avisa y usa el archivo actual.
- **Templates individuales, preferencias, modo de trabajo y proyectos recientes**: mismos formatos y ubicaciones.
- **Receta clásica y Batch clásico**: siguen en sus pestañas, sin cambios.

## Archivos

- `3DS.Progressive.App/Services/ProfileLibrary.cs`:
  - `ProfileLibrary`: biblioteca e importación;
  - `ProfileEditing`: ediciones explícitas y selección por dependencias;
  - `ProfileApplications`: aplicaciones del historial.
- `3DS.Progressive.App/ProfileManagerView.cs`: la vista.
- `MainWindow.xaml(.cs)`: la ruta `GlobalTemplate` abre el gestor y la recarga tras aplicar.
- `3DS.Progressive.Tests/ProfileManagerChecks.cs`: suite `--profile-manager-only`.

## Validación

`--profile-manager-only` usa proyectos sintéticos, ejecutores sintéticos y el ejecutor heredado de producción (receta convertida aplicada y deshecha; un fallo del motor se informa sin cambios), con la vista WPF fuera de pantalla. Cubre:

- biblioteca;
- importación de los cuatro formatos, sin modificar el origen;
- archivos rechazados;
- ediciones de datos, semillas, regeneración y retirada con omisión declarada;
- selección por dependencias y flujos;
- plan sin escritura;
- aplicación en orden por el runner, registro en Historial V3, deshacer y rehacer;
- cancelación sin cambios; durante la aplicación, controles desactivados salvo Cancelar, acciones rechazadas y salida bloqueada; recuperación de los controles tras éxito, fallo y cancelación;
- perfil de otro juego;
- creación desde el historial;
- exportación portable;
- ruta de navegación;
- ausencia de recortes en 1093×614 y 1536×864.

Las capturas se guardan en `profile-manager/` junto al runner.

Los ejecutores reales están acreditados por las suites de Profile V2. No se ha probado con una ROM real ni en el juego.
