# Historial portable: templates CSV en Global Template y perfiles

Un Global Template o un perfil compartible creado desde el historial debe reproducir lo que se aplicó en el proyecto sin depender de los archivos que se usaron para aplicarlo. Este documento describe cómo se registran los templates CSV, cómo pasan a la receta y qué semántica tiene cada operación.

## Defectos corregidos

Comprobados con el código anterior sobre una copia privada de Ultra Luna con templates CSV reales:

1. **Templates de evoluciones.** El historial guardaba el CSV, pero la receta solo recibía `evolutions.normalize` sin parámetros. Al ejecutarla, el motor original aplica el CSV incluido en la aplicación (`custom_balance_templates/evolutions_gen7.csv`), no el del usuario.
2. **Acciones repetidas.** `MergeHistoryActions` conservaba la primera aparición de cada `ActionId` y descartaba las siguientes: dos templates de evoluciones distintos quedaban como una sola acción, y una acción repetida conservaba los parámetros de la primera aplicación.
3. **Balance de movimientos.** La entrada de historial no tenía `ActionId` ni el contenido del CSV (solo su ruta absoluta y su SHA-256): desaparecía de la receta.
4. **Batch de Movimientos y Pokémon.** Randomizar movimientos, Metrónomo, Randomizar Pokémon y Modificar Pokémon tampoco tenían `ActionId`: tampoco pasaban a la receta. La receta solo los recogía si la vista seguía abierta en la misma sesión.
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

- Cada aplicación de template es una operación `template-csv` de `ProgressiveApp.ManualEdits.Operations`, en el orden del historial y junto a las modificaciones manuales. Las repeticiones se conservan: un template posterior puede reescribir la ruta o el valor que fijó otro, así que el orden decide el resultado.
- La operación lleva el CSV, el alcance, los ajustes, la procedencia, `RulesSha256` y `ContentSha256`. Al cargarla se comprueban las huellas; una operación modificada se rechaza.
- Al reproducirla se escribe el CSV en una carpeta temporal y se aplica con el mismo servicio que la aplicación original. Si el lector interpreta filas distintas (por ejemplo, nombres de otro catálogo), `RulesSha256` no coincide y no se aplica nada.
- Las aplicaciones deshechas no pasan a la receta; rehacer las devuelve (lógica `UndoOf` existente).
- La última acción de Batch aplicada a Movimientos o Pokémon se convierte en su instantánea nativa (`MasterBatches`, `Origin: history`) con alcance Todos. Las opciones recordadas de la interfaz no la reemplazan.
- Una acción repetida con otros parámetros conserva los de la última aplicación.
- Lo que el historial aplicó y la receta no puede reproducir se enumera en `ProgressiveApp.HistoryCoverage.Notes` (no bloquea) y se muestra al crear la receta. Las entradas antiguas cuyo CSV ya no está disponible se informan en `MissingHistoryPayloads`, que bloquea la receta como en las modificaciones manuales. Si el CSV sigue en su ruta con el mismo SHA-256, se incorpora.

## Semántica de reproducción

| Tipo | Semántica | En Batch |
| --- | --- | --- |
| `template-csv`, `authored-template` sin aleatoriedad, `record`, `move` y demás modificaciones manuales | Determinista: mismos datos en cualquier proyecto del mismo juego | Fase final `manual-edits.apply`, igual en cada ROM |
| Acciones de randomización (`*.randomize`, Metrónomo, Randomizar/Modificar Pokémon) | Receta reutilizable: se vuelve a ejecutar con la semilla de cada ROM | Resultado distinto con otra semilla |

Un perfil o un Global Template no son una copia de los resultados aleatorios: conservan la configuración que los produce.

## Templates del estudio e instantáneas de Batch

- `authored-template` incorpora el template (`Payload.Template`) al crear la receta si su archivo sigue disponible. Al reproducirlo se usa la copia incorporada, comprobada contra el SHA-256 registrado. Al guardar el Global Template se sigue exportando el archivo junto a la receta cuando existe.
- Las instantáneas de Batch con un CSV elegido lo incorporan en `MasterBatches.<módulo>.Template`. Al leerlas se usa, por este orden: en X/Y, el CSV con el mismo SHA-256 junto a la receta (comportamiento existente); el archivo de la ruta registrada si conserva el SHA-256; la copia incorporada, escrita en una carpeta temporal por SHA-256; y, solo en recetas sin copia incorporada, el archivo actual aunque haya cambiado (aviso de SHA-256, como antes).

## Compatibilidad

- Global Template sigue en `Version=1` y `ActionCoverageVersion=8`. Una versión anterior rechaza de forma explícita una receta con `template-csv` («Operación manual no reconocida»). Las recetas anteriores se leen y ejecutan igual.
- Perfiles: formato 1, según [el contrato](../contracts/SHAREABLE_PROFILE_V1.md).
- Validación de acciones únicas, selección de secciones y ejecución no cambian: las repeticiones viven en las operaciones ordenadas, no en `Actions`.

## Limitaciones

- Las operaciones deterministas se reproducen en la fase final, después de las randomizaciones (como el contrato existente de modificaciones manuales). Si en el proyecto original se randomizó un módulo después de aplicarle un template, la receta aplica el template sobre el resultado aleatorio.
- `Modificar Pokémon` con template de estadísticas se incluye solo si su CSV sigue disponible con el mismo SHA-256; no se registra todavía su contenido en el historial.
- «Excluir Shadow Tag y Arena Trap» y otras acciones sin equivalente de receta se enumeran en `HistoryCoverage`.

## Pruebas

- `--portable-history-only` (CI): recorrido sintético completo en Ultra Sol/Ultra Luna y X/Y. Ver [runner](RUNNER_PRUEBAS.md).
- `--portable-history-probe export|import|batch` (copias privadas): aplica templates reales, ediciones, deshacer y reapertura; exporta receta y perfil; los importa sin los CSV en copias limpias con la aplicación real de Global Template; ejecuta Batch con dos semillas, reconstruye y reextrae. No ejecuta el juego.
