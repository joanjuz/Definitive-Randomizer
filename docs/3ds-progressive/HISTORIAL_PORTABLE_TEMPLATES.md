# Historial portable: templates CSV en Global Template y perfiles

Un Global Template o un perfil compartible creado desde el historial debe reproducir lo que se aplicó en el proyecto sin depender de los archivos que se usaron para aplicarlo. Este documento describe cómo se registran los templates CSV, cómo pasan a la receta y qué semántica tiene cada operación.

## Defectos corregidos

Comprobados con el código anterior sobre una copia privada de Ultra Luna con templates CSV reales:

1. **Templates de evoluciones.** El historial guardaba el CSV, pero la receta solo recibía `evolutions.normalize` sin parámetros. Al ejecutarla, el motor original aplica el CSV incluido en la aplicación (`custom_balance_templates/evolutions_gen7.csv`), no el del usuario.
2. **Acciones repetidas.** `MergeHistoryActions` conservaba la primera aparición de cada `ActionId` y descartaba las siguientes: dos templates de evoluciones distintos quedaban como una sola acción, y una acción repetida conservaba los parámetros de la primera aplicación.
3. **Balance de movimientos.** La entrada de historial no tenía `ActionId` ni el contenido del CSV (solo su ruta absoluta y su SHA-256): desaparecía de la receta.
4. **Batch de Movimientos y Pokémon.** Randomizar movimientos, Metrónomo, Randomizar Pokémon y Modificar Pokémon tampoco tenían `ActionId`: tampoco pasaban a la receta. La receta solo los recogía si la vista seguía abierta en la misma sesión.
8. **Orden.** Las operaciones deterministas se reproducían al final, después de las randomizaciones, y de cada randomización repetida solo quedaba la última: una operación posterior podía trabajar sobre datos distintos de los originales.
9. **Estadísticas y archivos de receta.** Modificar Pokémon con template de estadísticas y los `Assets` de las recetas dependían de archivos externos por nombre.
10. **Acciones sin equivalente.** Randomizaciones de editores, «Excluir Shadow Tag» y otras acciones se exportaban como un identificador sin configuración (que se ejecutaría con otra) o se omitían sin aviso.
5. **Opciones nunca aplicadas.** La captura de opciones de la interfaz podía sustituir la configuración aplicada por otra que el usuario solo había elegido.
6. **Rutas locales.** Las instantáneas de Batch guardan la ruta absoluta del CSV: la exportación del perfil se rechazaba («ruta local»), y en otro equipo la receta pedía el archivo.
7. **Templates creados.** Los perfiles retiraban siempre los templates del estudio porque dependían de un archivo local.

La receta creada solo desde el historial, con el código anterior, no se podía aplicar ni usar en Batch (instantánea parcial sin `RandSettings`).

## Registro en el historial

Al aplicar un template CSV desde su editor (Evoluciones · «Template de evoluciones»; Movimientos · Batch «Balance y templates»), la entrada guarda:

| Parámetro | Contenido |
| --- | --- |
| `TemplateKind` | `Evolutions` o `Moves` |
| `TemplateCSV` / `TemplateCSVBase64` | Contenido exacto del CSV (texto si es UTF-8 reversible byte a byte; Base64 si no) |
| `TemplateRules`, `TemplateRulesSha256` | Filas normalizadas por el mismo lector que las aplicó (identificadores numéricos) y su huella |
| `TemplateFile`, `TemplateSha256` | Nombre y SHA-256 del archivo original: solo procedencia, nunca una dependencia |
| `Scope` | `All` o los identificadores afectados |
| `Settings` | (Movimientos) ajustes efectivos: mecánicas de combate, descripciones, selección explícita |
| `ScopeAll` | (Batch de Movimientos/Pokémon) si la acción cubrió toda la tabla |

Como hasta ahora, la entrada guarda las reglas y no las tablas resultantes: el estado anterior y posterior queda como SHA-256 de cada archivo (`Files`). Las entradas antiguas se siguen leyendo igual.

## Receta generada desde el historial

La receta que se crea **solo desde el historial** reproduce lo aplicado **en el orden en que se aplicó**:

- Cada aplicación es una operación propia de `ProgressiveApp.ManualEdits.Operations`, con la entrada de historial de la que procede (`HistoryEntry`). Se conservan las repeticiones y se excluye lo deshecho (`UndoOf`); rehacer lo devuelve.
- `template-csv`: template CSV de evoluciones o movimientos (CSV, alcance, ajustes, procedencia, `RulesSha256` y `ContentSha256`). Se reproduce con el mismo servicio que la aplicación original; si el lector interpreta filas distintas, `RulesSha256` no coincide y no se aplica nada.
- `batch-action`: herramientas de Batch de Movimientos y Pokémon (Randomizar movimientos, Metrónomo, Randomizar Pokémon, Modificar Pokémon —con su CSV de estadísticas incorporado— y Excluir Shadow Tag y Arena Trap), con sus ajustes y alcance.
- `editor-action`: la randomización de un editor que registró todas sus opciones (o, en Entrenadores, sus controles y su template). Al crear la receta en la aplicación se comprueba contra el proyecto abierto (`VerifyCoverage`); si el editor no puede reproducirla con esos ajustes, se retira y se informa.
- Las modificaciones manuales siguen siendo operaciones (`record`, `move`, recursos…). En modo ordenado no se fusionan aplicaciones distintas del mismo registro (cada una conserva `Target`, la clave compartida que usan los conflictos de perfiles). Los valores exactos de Pokémon y textos pasan a operaciones `exact-overrides` ordenadas cuando los precede una operación que modifica datos.
- Al cargar un template y crear desde el historial (fusión), se mantiene la semántica anterior.

### Secuencia ordenada (`ProgressiveApp.Sequence`, versión 1)

Si el historial tiene un Global Template aplicado (la base de la receta) y operaciones **anteriores** a él, la receta lleva una secuencia de pasos: `operations` (claves de operaciones) y, una sola vez, `actions` (las acciones de la receta base con sus propias operaciones). El motor original ejecuta cada paso por separado sobre el mismo proyecto, en orden:

```json
"Sequence": {"Version": 1, "Steps": [
  {"Kind": "operations", "Keys": ["template-csv:…#…"]},
  {"Kind": "actions"},
  {"Kind": "operations", "Keys": ["…"]}
]}
```

- **Dependencias técnicas obligatorias** (no las decide el usuario): dentro del paso `actions` se mantiene el orden fijo del motor (estáticos antes que entrenadores, entrenadores al final para Better Movesets, ajustes Gen7 después de las modificaciones manuales de ese paso, finalización de mentas y compras únicas); `crointegrity` va siempre al final de cada grupo de operaciones. Los finalizadores comprueban sus propias acciones o el estado del archivo y pueden ejecutarse en cada paso.
- **Orden elegido por el usuario**: el orden entre pasos y entre operaciones es el del historial.
- La acción marcador `recipe.ordered-sequence` acompaña a la secuencia: una versión anterior rechaza la receta explícitamente («acción no admitida») en lugar de ejecutarla en otro orden. Las recetas sin secuencia (todas las anteriores y las nuevas en las que el orden clásico ya coincide con el historial) se ejecutan igual que antes y no llevan el marcador.
- **Migración:** una receta antigua conserva su semántica (acciones y después operaciones). Para obtener el orden efectivo de un proyecto basta con volver a crearla desde su historial: el historial ya registraba el orden, también en entradas antiguas.
- Seleccionar acciones u operaciones (filas de Global Template, secciones de perfil) reconcilia la secuencia.

### Aleatoriedad

Las operaciones aleatorias (`batch-action` de randomización, `editor-action`) se vuelven a ejecutar en cada aplicación. En Batch, su semilla se deriva de la semilla de cada ROM y de la clave de la operación; fuera de Batch es nueva. Las deterministas (`template-csv`, Modificar Pokémon solo con template, Excluir Shadow Tag, ediciones) dan los mismos datos en cualquier proyecto del mismo juego. Un perfil o Global Template conserva la configuración que produce los resultados aleatorios, nunca una copia de ellos.

## Cobertura del historial

| Aplicado desde | Receta desde el historial |
| --- | --- |
| Templates CSV de evoluciones y movimientos (editor) | `template-csv` |
| Modificar Pokémon con template de estadísticas | `batch-action` con el CSV incorporado (historial: `TemplateKind=Stats`, CSV y reglas) |
| Randomizar movimientos, Metrónomo, Randomizar/Modificar Pokémon | `batch-action`, cada aplicación en su orden |
| Excluir Shadow Tag y Arena Trap | `batch-action` determinista (y `ActionId` `personal.ban-trapping-abilities` en el historial) |
| Randomizar Entrenadores (con template registrado) | `editor-action` |
| Level Up Moves · Randomizar todos (3DS, entradas que registran sus opciones) | `editor-action` (`Module` «Level Up Moves»); ver [escalado de potencia](LEVEL_UP_ESCALADO_POTENCIA.md) |
| Randomizaciones de editores que registran todas sus opciones (Objetos, Megas, Movimientos huevo, Evoluciones con el motor original, MT/MO, tutores y tiendas Gen6…) | `editor-action`, si el proyecto confirma el editor y sus opciones |
| Field Items Gen7, encuentros con template de opciones, entrenadores sin template registrado | **no reproducible**: el historial no registra su template de opciones |
| Otras acciones del motor con identificador | con un Global Template aplicado como base: acción de la receta, configurada por esa base (semántica anterior); sin base: **no reproducible**, no se ejecutan con otra configuración |
| Ajustes Gen7 (obediencia, sin Megas, pista del Ultraumbral) | acción de la receta (no necesitan configuración) |
| Global Templates anteriores al último | parcial: solo lo que el último también configura |
| Ediciones manuales, recursos, parches registrados como operación manual | operaciones ordenadas (sin cambios) |

Lo no reproducible se enumera en `ProgressiveApp.HistoryCoverage.Notes`. Una receta con notas es **parcial**: la vista lo indica («Receta PARCIAL») y el perfil se exporta con `coverage: "partial"`. Las entradas antiguas cuyo CSV ya no está disponible se informan en `MissingHistoryPayloads`, que bloquea la receta; si el CSV sigue en su ruta con el mismo SHA-256, se incorpora.

## Archivos externos de las recetas

- `authored-template` incorpora el template (`Payload.Template`); al reproducirlo se usa la copia incorporada, comprobada contra el SHA-256 registrado (un archivo externo alterado ya no interviene). Al guardar el Global Template se sigue exportando el archivo junto a la receta cuando existe.
- Las instantáneas de Batch con un CSV elegido lo incorporan en `MasterBatches.<módulo>.Template`. Orden de uso: en X/Y, el CSV con el mismo SHA-256 junto a la receta; el archivo de la ruta registrada si conserva el SHA-256; la copia incorporada; y, solo sin copia incorporada, el archivo actual aunque haya cambiado (aviso, como antes).
- `Assets` (CSV de movimientos, evoluciones y estadísticas, `field_items.txt`, objetos y movimientos de entrenadores): al guardar, cada asset cuyo archivo local tiene el mismo SHA-256 incorpora su contenido (`Content` o `ContentBase64`). La vista previa de Global Template y Batch preparan una carpeta de dependencias con, por este orden, el mismo archivo, la copia incorporada o (sin copia) el archivo distinto con aviso. Batch solo usa esa carpeta cuando la receta lleva contenido incorporado; las recetas anteriores siguen leyendo los archivos instalados.

## Compatibilidad

- Global Template sigue en `Version=1` y `ActionCoverageVersion=8`. Una versión anterior rechaza explícitamente las operaciones nuevas («Operación manual no reconocida») y el marcador de secuencia. Las recetas anteriores se leen y ejecutan igual.
- Perfiles: formato 1, según [el contrato](../contracts/SHAREABLE_PROFILE_V1.md).
- La lista `Actions` sigue sin repeticiones: las repeticiones viven en las operaciones ordenadas.
- Profile V2: una receta clásica u ordenada se convierte conservando sus pasos, sus `Key` (participan en la semilla de cada operación), sus repeticiones y los CSV incorporados, y vuelve a Global Template cuando es representable ([PROFILE_V2.md](../contracts/PROFILE_V2.md), «Formatos anteriores»).

## Limitaciones (deuda técnica)

Una receta o un perfil que deja algo fuera se declara **parcial** (`HistoryCoverage.Notes`, «Receta PARCIAL», `coverage: "partial"`).


- Las randomizaciones de editores cuyo template de opciones no registra el historial (Field Items Gen7, encuentros salvajes Gen7 con template) quedan fuera y la receta se declara parcial.
- Solo el último Global Template aplicado es la base; los anteriores se informan.
- Sin un Global Template intermedio no hace falta secuencia: las operaciones ya se ejecutan en el orden del historial dentro de la fase final.
- Las acciones del motor aplicadas después de la base se ejecutan dentro del paso de la base, con su configuración.
- Pendiente para la integración: Batch real con dos semillas sobre una copia independiente y pruebas jugables.

## Pruebas

- `--portable-history-only` (CI): recorrido sintético completo en Ultra Sol/Ultra Luna y X/Y. Ver [runner](RUNNER_PRUEBAS.md).
- `--portable-history-probe export|import|batch` (copias privadas e independientes): template de estadísticas, randomización de Pokémon, templates reales, un Global Template intercalado (receta ordenada), ediciones, deshacer y reapertura; exporta receta y perfil; los importa sin los CSV en copias limpias con la aplicación real de Global Template; ejecuta Batch con dos semillas (reextracción opcional con `PORTABLE_PROBE_REEXTRACT=1`). No ejecuta el juego.

## Mecánicas nativas de X/Y en la receta desde el historial

Player Level Caps, mentas, iconos de mentas y Persistent Items de X/Y registran sus parámetros efectivos directamente en la entrada del historial (no como `ActionParameters`). Antes una receta creada solo desde el historial los omitía con la nota «se aplicó sin una configuración que la receta pueda reproducir». Ahora:

- La receta incluye cada acción con los parámetros de su **última aplicación efectiva**, en el orden del historial: Persistent Items `Enable=1`; Player Level Caps con la tabla instalada y `Sync=none` (reproduce lo instalado, no lo que daría una regla de Trainer Level Caps); mentas e iconos sin parámetros.
- Una retirada (`Enable=0`) o una entrada deshecha no deja la acción en la receta.
- Una entrada no prueba la instalación: al verificar la cobertura contra el proyecto abierto (`VerifyCoverage`), la acción se conserva solo si el proyecto la tiene instalada (los Caps se toman de la tabla instalada); si no, se retira y se declara en las notas de cobertura.
- No se modifican los payloads ARM ni el orden de ejecución de Batch (estas acciones siguen ejecutándose primero, sin consumir números aleatorios).
