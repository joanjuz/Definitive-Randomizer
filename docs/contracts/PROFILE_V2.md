# Profile V2 (`definitive-randomizer-profile`, versión 2)

Contrato del perfil unificado. El perfil será la fuente principal de configuración. Describe operaciones ordenadas con su configuración efectiva. No es un sistema paralelo al historial: reutiliza los tipos, identidades y semillas de la [extensión V3 del historial](../3ds-progressive/HISTORIAL_EXTENSION_V3.md) y de [dr-seed-1](../3ds-progressive/SEMILLAS_DR_SEED_1.md).

**Estado (P1.4-C4):** infraestructura (P1.4-A: modelo, lectura y escritura estrictas, validación, integridad y registro de tipos), conversores documentales desde Global Template v1 y Profile V1, con la exportación de compatibilidad a Global Template v1 (P1.4-B, «Formatos anteriores»), creación desde el historial efectivo con perfiles mixtos (P1.4-C1, «Creación desde el historial») runner común con los ejecutores de los tipos heredados (P1.4-C2, «Ejecución») ejecutores de los randomizadores principales (P1.4-C3, «Ejecutores principales») y de los editores secundarios (P1.4-C4, «Editores secundarios»); desde P1.4-D, ediciones manuales (D1), templates (D2), mapas (D3) y mecánicas nativas independientes (D4-A, «Mecánicas nativas»). Los demás tipos todavía no tienen ejecutor. Global Template, Profile V1 y Batch no cambian para el usuario. Código: `ProfileV2.cs`, `ProfileV2Registry.cs`, `ProfileV2Conversion.cs`, `ProfileV2History.cs`, `ProfileRunner.cs`, `ProfileExecutors3ds.cs` y `ProfileExecutorsSecondary.cs` (`3DS.Progressive.App/Services`). Pruebas: `--profile-v2-only`, `--profile-v2-conversion-only`, `--profile-v2-history-only`, `--profile-runner-only`, `--profile-executors-only` y `--profile-editors-only`.

## Documento

Archivo `*.drprofile.json`, UTF-8 (se admite BOM), de 4 MiB como máximo. Propiedades en camelCase. Todas son obligatorias salvo las marcadas como opcionales.

| Propiedad | Contenido |
| --- | --- |
| `format`, `version` | `definitive-randomizer-profile` y `2`. Para la versión 1 se usa su conversor (P1.4-B), no este lector. |
| `id` | Identidad del perfil (GUID en minúsculas, formato `D`). |
| `name`, `author`, `description` | 1–120, 0–80 y 0–2000 caracteres, sin caracteres de control (la descripción admite saltos de línea). |
| `createdUtc`, `modifiedUtc` | `yyyy-MM-ddTHH:mm:ssZ`. La modificación no puede ser anterior a la creación. |
| `generator` | `name`, `version` y `commit` opcional (de 7 a 40 caracteres hexadecimales en minúsculas). |
| `target` | `platform`, `family`, `generation` y `games`. En esta versión: `3ds` con XY (6; X, Y), ORAS (6; OR, AS), SM (7; S, M) y USUM (7; US, UM). `games` no vacío, sin repetir y en ese orden. Desde SWSH-009 también `switch` con SWSH (8; SW, SH), solo con los tipos `nx.*` (ver [SWSH_PROFILE_V2.md](SWSH_PROFILE_V2.md)). También `nds` con una familia por juego: D, PT y HG (4), y B, W y W2 (5), solo con los tipos `nds.*` (ver [NDS_PROFILE_V2.md](NDS_PROFILE_V2.md)). El modelo no depende de la plataforma. |
| `compatibility` | `minApp` y `algorithms`: el mapa tipo → versión de algoritmo más alta usada. Se calcula a partir de las operaciones. |
| `seed` | `scheme` (`dr-seed-1`; `xy-v1` o `legacy-int32` en una receta convertida), `policy` (`fixed` o `per-run`) y `master`, solo si es `fixed`. |
| `operations` | Lista ordenada, no vacía. Ver abajo. |
| `embedded` | Mapa SHA-256 → `{ mediaType, text, encoding? }`. Ver «Contenidos incorporados». |
| `streams` (opcional) | Flujos heredados incrustados de un perfil `dr-seed-1` (P1.4-C1). Ver «Flujos heredados incrustados». |
| `coverage` | `level` (`complete` o `partial`) y `omitted` (`[{ what, reason }]`). |
| `reproduction` | `potential`: la mínima de las operaciones. |
| `provenance` | `sourceFormat` (`profile-v2`, `history-v3`, `gt-v1`, `profile-v1` o `rom-analysis`), `sourceSha256`, `duplicatedFrom`, `sourceGenerator` (hasta 160 caracteres) y `sourceCreatedUtc` (hasta 40), todos opcionales. Los dos últimos conservan, tal cual, lo que declaraba el formato convertido. |
| `verifications` | Declaraciones de comparación de salidas (lista, puede estar vacía). Ver «Reproducción». |
| `integrity` | `canonical` (`drc-json-1`), `operationsSha256` y `documentSha256`. |

### Operación

| Propiedad | Contenido |
| --- | --- |
| `id` | Identidad de derivación (`OperationId`). Es estable al editar, mover o duplicar. Es la clave de su semilla. |
| `type`, `algo` | Tipo del registro y su versión (`tipo@n`). Una versión posterior a la conocida se rechaza. |
| `title`, `section` (opcional) | Presentación. `section` agrupa, pero no es una unidad de ejecución. |
| `config` | Configuración efectiva (objeto JSON). |
| `rng` | `mode` y `seed` (solo en `explicit`). |
| `embedded` | SHA-256 de los contenidos incorporados que usa. |
| `requires` | `game:<familia>`, `patch:<id>` o `capability:<id>`. |
| `after`, `conflicts` | Identidades de otras operaciones del perfil: restricciones de orden e incompatibilidades. |
| `dependsOn` (opcional) | Identidades de las operaciones del perfil sin las que esta no puede aplicarse (dependencias obligatorias). Sin dependencias, se omite; `[]` se rechaza. |
| `preconditions` | `[{ kind, ref, sha256 }]`, como en el historial: `record`, `file`, `patch` u `operation`. Una precondición `operation` nombra un estado previo externo al perfil; una operación del propio perfil va en `dependsOn`. |
| `coverage`, `reproduction` | Por operación. |
| `cro` (opcional) | Modo de integridad CRO/CRR reservado: `{ scheme: "cro-integrity-1", mode: "legacy" \| "preventive" }`. |
| `inputs` (opcional) | Huellas `{ kind, ref, sha256 }` (`record` o `file`) de lo que leyó la ejecución registrada (P1.4-C1). Son evidencia para una reproducción exacta, nunca requisitos: no impiden aplicar la operación sobre otro estado. La referencia es relativa o `external:<nombre>` (un archivo leído fuera del proyecto, solo por su nombre). Sin huellas se omite; `[]` se rechaza. |
| `fingerprint` | SHA-256 canónico de la operación. |

**Identidades.** Hay que distinguir cuatro identidades:

- la del perfil (`id`);
- la de derivación de cada operación (`operations[].id`);
- la de la aplicación (`ApplicationId`, al aplicar);
- la de la instancia efectiva (`InstanceId`, una por operación aplicada).

Las dos últimas pertenecen al historial y nunca se guardan en el perfil. La aplicación de un perfil en el historial es `source: "profile"`, con `ProfileId` y `ProfileOperationsSha256`. Leer un perfil no crea identidades ni semillas. Duplicarlo cambia la identidad del perfil y conserva las identidades de derivación, las semillas, el orden y el contenido. La copia es independiente: no comparte configuraciones, arrays ni diccionarios con el original, y editarla no altera el original ni sus huellas. Regenerar identidades o semillas sería una acción explícita.

## Semillas

- La semilla maestra es un `UInt64` escrito como texto decimal canónico (sin signo, ceros a la izquierda ni separadores). Nunca es un número JSON.
- Con `fixed` el perfil guarda su semilla maestra. Con `per-run`, cada ejecución aporta la suya y el perfil no guarda ninguna.
- `rng.mode`:
  - `none`: tipos sin aleatoriedad.
  - `derived`: `s_op = Derive(S_rom, "op", id)`. Depende de la identidad y nunca de la posición: insertar o quitar operaciones no cambia la semilla de las demás.
  - `explicit`: el registro `HistoryRngRecord` del historial, tal cual. Puede ser `dr-seed-1` con toda su derivación, que se recalcula al leer, o `legacy-int32`, que conserva cualquier `Int32`, también los negativos. Se reproduce con `RngContext.Reproduce`.
- No se exige que las semillas efectivas sean distintas.
- No se inventan semillas: una semilla ausente sigue ausente.
- `shared`: la operación consume un flujo compartido heredado y no tiene semilla propia. Es el del documento en una receta convertida (ver «Formatos anteriores»), o, en un perfil `dr-seed-1`, el flujo incrustado que nombra `rng.stream` (ver «Flujos heredados incrustados»).
- `xy-v1` y `legacy-int32` como esquema del perfil describen el flujo heredado de todo el documento. Un perfil con uno de ellos solo admite operaciones heredadas con `rng.mode` `shared` o `none`, sin `rng.stream` ni `streams`.
- Un perfil `dr-seed-1` solo usa `shared` dentro de un flujo incrustado. Es un **perfil mixto** cuando combina operaciones `dr-seed-1`, semillas `legacy-int32` explícitas, operaciones deterministas y flujos incrustados, en su orden real.
- Los algoritmos RNG no cambian.

## Registro de tipos

`ProfileOperationRegistry` amplía `OperationTypeRegistry`: mismos identificadores, clases y versiones de algoritmo. Añade `legacy-engine-block`, que solo existe en perfiles. Cada contrato declara:

- plataformas y familias;
- esquema de configuración;
- modos RNG y esquemas de semilla explícita;
- capacidades requeridas;
- restricciones de orden (`MustRunAfter`) y conflictos entre tipos;
- precondiciones exigidas (las ediciones de mapa requieren las huellas de los registros afectados);
- reproducción máxima;
- disponibilidad del ejecutor;
- modos CRO/CRR;
- portabilidad.

Son cinco preguntas separadas:

1. ¿Se conoce el tipo?
2. ¿Es válida su configuración?
3. ¿Tiene ejecutor? Los tres tipos heredados (P1.4-C2), los randomizadores principales (P1.4-C3), los editores secundarios (P1.4-C4), las ediciones manuales, templates y mapas (P1.4-D1 a D3) y las mecánicas, parches y complementos nativos (P1.4-D4-A a D4-C, con las variantes transversales de D4-D): 61 tipos. Un tipo reconocido sin ejecutor bloquea la selección que lo incluye.
4. ¿Cuál es su reproducción potencial?
5. ¿Está verificada? Un documento nunca lo acredita.

Las restricciones de orden y los conflictos entre tipos están vacíos hasta que cada ejecutor los acredite con su prueba. El registro no declara dependencias obligatorias entre tipos. Los modos CRO/CRR se admiten en `record.edit`, `shops.*`, `tutors.*`, `statics.randomize`, `patch.player-level-caps`, `legacy-engine-block` y `template.authored` (solo tiendas Gen7, P1.4-D4-D). Si falta `cro`, se aplica la semántica de INTEG-CRO-04 (sin marcador, modo heredado); lo ejecutan los tipos de P1.4-C4 que escriben un CRO (ver «Editores secundarios») y las ediciones manuales de P1.4-D1 (ver «Ediciones manuales»); el resto, en P1.4-D.

**Orden.** El orden del array es el de ejecución. Nunca se reordena ni se deduplica, tampoco por `ActionId`, y se admiten tipos repetidos con identidades distintas.

- `after` y `dependsOn` solo pueden apuntar a operaciones anteriores.
- Se rechazan las referencias inexistentes, las autorreferencias, las repeticiones y los ciclos. Una identidad de `dependsOn` no se repite en `after` (ya implica el orden) ni en `conflicts`.
- Un orden que incumple una restricción de tipo se rechaza, sin corregirlo.
- `conflicts` no invalida el perfil: impide seleccionar a la vez las dos operaciones.

**Restricción de orden y dependencia obligatoria.** Son cosas distintas:

- `after` (y `MustRunAfter` entre tipos) es una **restricción de orden**: si las dos operaciones se aplican, la referida va antes. Si la referida queda fuera de una selección, la restricción decae y la operación puede aplicarse sola.
- `dependsOn` es una **dependencia obligatoria**: la operación no puede aplicarse sin la referida. También implica el orden.

**Selecciones parciales.** `SelectionProblem` explica por qué una selección no puede aplicarse:

- nombra operaciones que el perfil no contiene;
- reúne dos operaciones incompatibles (declaradas o por tipo);
- excluye una dependencia obligatoria de una operación elegida. Se comprueba en cadena: cada dependencia elegida debe tener también las suyas.

Nunca completa la selección por su cuenta: el usuario debe añadir la dependencia o quitar la operación. Una selección se aplica en el orden del perfil.

**Tipos heredados.** Solo existen en perfiles. Configuración cerrada; `engine` es siempre `"global-template-v1"`. Los ejecuta `ProfileLegacyExecutor` con el motor del Global Template (P1.4-C2, «Ejecución») y su reproducción máxima es `seeded`.

- `legacy-engine-block` (esquema 2; el esquema 1 de P1.4-A no llegó a escribirse y se rechaza):
  - `actions`: `[{ id, parameters }]`, en el orden de la receta, únicas sin distinguir mayúsculas (limitación del motor), sin `recipe.ordered-sequence` y con al menos una acción distinta de `manual-edits.apply`: nunca hay bloques vacíos;
  - `randSettings`: el array `RandSettings` tal cual;
  - `masterBatches`: `ProgressiveApp.MasterBatches`;
  - `recipe`: el resto de la receta (juego, generación, `Trainer`, `Wild`, `LevelCaps`, los nodos nativos de `ProgressiveApp` y los campos desconocidos), sin repetir `Actions`, `RandSettings`, `Assets`, `MasterBatches`, `Sequence` ni las operaciones manuales que son operaciones del perfil;
  - `assets`: los `Assets`, con su contenido en `embedded`;
  - `rngSemantics: "legacy-shared-stream"`;
  - `step` (opcional): su paso en el flujo heredado.
- `legacy-manual-operation`: una operación de `ProgressiveApp.ManualEdits.Operations`, tal cual (`operation`, con su `Key`), con `step`, `phase` (`base` o `sequence`) y `manualVersion`.
- `legacy-manual-values`: los valores exactos de Pokémon (`ManualEdits.Entries`), en la fase `base` y antes que las operaciones de esa fase, que es el orden en que los aplica el motor. No llevan contenidos incorporados.

## Flujos heredados incrustados (P1.4-C1)

Un perfil `dr-seed-1` puede llevar varios flujos heredados, uno por aplicación de Global Template del historial. Cada flujo conserva su propio contexto de ejecución: la semilla con la que se aplicó y su flujo `Util.Rand` compartido. Sus operaciones no se convierten en generadores independientes. Es una ampliación explícita del documento versión 2, con su propia versión de flujo: los documentos de P1.4-B no cambian (sin `streams` ni `rng.stream`, mismas huellas), y un lector anterior rechaza un perfil con flujos como propiedad desconocida.

| Propiedad | Contenido |
| --- | --- |
| `id` | Identidad del flujo (GUID en minúsculas). Única, y distinta de las identidades de las operaciones. |
| `version` | `1`. |
| `engine`, `semantics` | `global-template-v1` y `legacy-shared-stream`. |
| `seed` | El `HistoryRngRecord` registrado, tal cual. Solo `legacy-int32`: conserva cualquier `Int32`, también los negativos. Se reproduce con `RngContext.Reproduce` (`ProfileV2.StreamContext`). |
| `recipeSha256` (opcional) | SHA-256 de la receta que incorporó el historial. |

Reglas:

- Las operaciones del flujo usan `rng: { mode: "shared", stream: <id> }`. Solo los tipos heredados admiten `shared`.
- Son consecutivas y siguen las reglas de una receta convertida: bloque, fases y pasos (`step`), `Key` únicas, la fase base después del bloque y dependiente de él, y los contenidos y marcadores CRO/CRR de la receta. No se comprueba la coherencia de la semilla con `rng.seed`: la semilla es la registrada.
- A diferencia de una receta convertida, el bloque puede declarar `after`: sigue a las operaciones que escribieron lo que lee.
- Cada flujo declarado tiene al menos una operación; `streams: []` se rechaza.
- Una selección incluye el flujo entero o nada (`SelectionProblem`): quitar una parte cambiaría lo que sortea el resto.
- `ProfileV2.Resolve` no da semilla a una operación del flujo; `ProfileV2.StreamContext` da la del flujo.
- Un perfil con flujos es `dr-seed-1` y no se exporta a Global Template v1 (`export-not-representable`).

## Creación desde el historial (P1.4-C1)

`ProfileV2FromHistory` crea un perfil desde el historial efectivo. Es documental: lee el diario, su extensión V3 verificada y sus contenidos incorporados, y construye un documento. No ejecuta, no recupera ni escribe nada, ni en el proyecto ni en la carpeta de estado. Un guardado interrumpido se rechaza (`InterruptedSaveException`). No consulta las tablas actuales, la interfaz ni archivos externos.

| Uso | API |
| --- | --- |
| Desde el historial de un proyecto, sin recuperarlo | `ProfileV2FromHistory.FromProject(historial, opciones)` |
| Desde un historial exportado con su extensión | `ProfileV2FromHistory.FromImport(importación, opciones)` |
| Desde una extensión ya leída y un lector de contenidos | `ProfileV2FromHistory.Create(extensión, contenidos, opciones)` |

Las opciones fijan la hora, el nombre, el autor, la descripción, la identidad del perfil (nueva si no se indica) y la versión de la aplicación. El resultado lleva el documento sellado, las `Notes` y los `Diagnostics` de cada entrada que no pudo llevar.

**Destino y semilla.**
- La familia es la del historial. Se declaran todos sus juegos: el historial no distingue el juego dentro de la familia.
- La semilla del perfil es `dr-seed-1` `per-run` sin maestra: ninguna operación deriva de ella, porque cada una conserva su semilla registrada.
- `provenance`: `history-v3`, con la huella del diario.

**Historial efectivo.** La unidad es la instancia efectiva, en el orden del diario:
- Las entradas deshechas no entran y las rehechas vuelven (`EffectiveHistory`). Las entradas de deshacer y rehacer no son operaciones.
- Las repetidas se conservan todas. Nada se fusiona por `ActionId` ni por tipo, y no se usa solo el último Global Template.
- La configuración es la registrada, copiada tal cual (incluidos los `Seeds` de MT y tutores y las referencias históricas como `AfterRandom`). Nunca se completa con la interfaz o las tablas actuales.

**Identidades y semillas.**
- Cada operación conserva su `OperationId` si el perfil aún no lo tiene.
- Si ya lo tiene, la instancia recibe otra identidad derivada de su `InstanceId`. Ocurre, por ejemplo, con el mismo perfil aplicado dos veces.
- La semilla viaja siempre como `explicit` con el `HistoryRngRecord` registrado, tal cual, incluida su clave de derivación original. Nunca se recalcula desde la posición ni se convierte a otro esquema.
- `ApplicationId` e `InstanceId` no se guardan en el perfil.
- Una operación aleatoria sin semilla registrada queda `derived`, con reproducción `rules` y la omisión `seed`: recibirá una semilla nueva al aplicarse y no reproduce el resultado original. No se inventa una semilla histórica.

**Global Template.** Cada aplicación es un flujo incrustado con su semilla registrada.
- Orden de las operaciones manuales (PV1-STRIP-ORDER). Las versiones anteriores las agrupaban por tipo al exportar o capturar una receta, y ese orden no se recupera. `ShareableProfile.Strip` ya lo conserva, y la evidencia es `ProgressiveApp.ManualEdits.Order`:
  - `Scheme` `dr-manual-order-1` y `Sha256` de la secuencia de pares `Kind`/`Key`. Una reordenación, alta o baja hecha sin conocer la marca la invalida.
  - Solo la crea la captura desde el diario, y solo si ni la receta de partida ni ninguna receta aplicada al proyecto tiene varios tipos sin acreditar. Los filtros que conservan el orden relativo la mantienen.
  - Acredita el orden registrado en el diario, no la reproducción del resultado.
  - Convertir a Global Template v1 un perfil sin bloque del motor no la restituye.
- Sin una marca válida y con operaciones manuales de varios tipos en su fase base, el orden original no se puede comprobar: el bloque declara la omisión `orden-manual` y el flujo baja a `rules`. Las operaciones que nombra un paso de la secuencia conservan su orden por clave.
- La conversión directa de un Global Template o un Profile V1 hace lo mismo desde P1.4-E (omisión `orden-manual` del documento y `rules`). El perfil reproduce la receta almacenada en el orden que guarda, que es lo que hace la receta. No acredita el orden del historial original ni lo reconstruye. El generador y la fecha de origen se conservan como procedencia, nunca como prueba de orden.
- La receta incorporada se convierte con las reglas de «Formatos anteriores». Nunca se reconstruye desde los nombres de las acciones.
- Sus filas por acción no son operaciones.
- Lo que su captura omitió se declara como omisión de su bloque.
- Sin receta incorporada, sin semilla o con una receta que no se puede convertir, la aplicación se omite.

**Bloques compuestos** (templates del estudio):
- Un bloque completo (`BlockComplete`) cuyas partes son consecutivas es una sola operación, en la posición de su cierre. Se le quitan las identidades del bloque (`Block`, `Role`, `Parts`) y reúne las huellas y precondiciones de sus partes, con la procedencia de cada una (P1.4-D2, R01): la precondición de una parte describe el archivo o registro *antes de esa parte*. Solo viaja la que recae sobre algo que ninguna parte anterior modificó (es el estado inicial del bloque); repetida con la misma huella se conserva una vez. Si una parte posterior exige un registro, rango de bytes o archivo que una parte anterior cambió (estado intermedio que el perfil no puede representar ni comprobar), o dos partes dan huellas distintas a la misma referencia, el bloque completo se omite con el diagnóstico `block-precondition` en todas sus partes: ninguna condición obligatoria desaparece en silencio. Una precondición describe lo que una parte *leyó*, no todo lo que escribió, y el historial no acredita qué registros cambió cada parte: el alcance de escritura es el archivo entero de cada entrada de las partes anteriores (criterio conservador, R01.1), así que una condición posterior sobre cualquier registro o rango de ese archivo es intermedia. Los archivos se comparan con la identidad del proyecto (`ProjectFileNames`: `code.bin` y `.code.bin` son uno y no cuentan las mayúsculas), también al detectar huellas contradictorias. Los bloques sin precondiciones (el estudio no las captura) no cambian.
- Si otro cambio se aplicó entre sus partes, el bloque no se traslada: se omite parte por parte (`block-interleaved`), porque su orden real no tiene representación.
- Un bloque incompleto se omite, parte por parte; nunca se presenta como completo.

**Dependencias.**
- `Dependencies` del historial → `inputs`.
- `Preconditions` → `preconditions`. Una precondición `operation` que nombra una instancia del perfil pasa a `dependsOn`.
- `after` sale solo del flujo de datos registrado: la última operación del perfil que escribió un archivo que esta lee o exige, y las randomizaciones de `AfterRandom`. No se infieren dependencias entre tipos.

**Omisiones.** No entran, y cada una se declara en `coverage.omitted` (`historial:<entrada> <tipo> · <acción>`, con su motivo) y en los diagnósticos:
- los tipos no portables;
- las operaciones sin cobertura;
- las entradas sin extensión V3 válida (anteriores, sin describir, alteradas o con una extensión corrupta o incompatible);
- los contenidos no disponibles;
- las configuraciones o precondiciones con rutas locales;
- los marcadores CRO/CRR desconocidos;
- los bloques incompletos.

Nada se recorta dentro de una operación. Solo quedan en `embedded` los contenidos de las operaciones incluidas. Una operación incluida que lee o exige un archivo escrito por una operación omitida recibe la omisión `precedente:<archivo>` y su reproducción baja a `rules`. La limitación se propaga en cadena: quien lee un archivo escrito por una operación incluida con alguna omisión recibe `precedente-limitado:<archivo>` y también baja a `rules`. Una escritura posterior no borra la limitación de un archivo, porque puede seguir en las partes que no tocó. Un historial con alguna omisión nunca da un perfil completo.

**Cobertura y reproducción.** La reproducción de cada operación es la mínima entre la potencial del historial (que ya rebaja los bloques incompletos y los contenidos no disponibles), el máximo del tipo y las limitaciones anteriores. Nunca se eleva. Las verificaciones del historial no se trasladan: un perfil creado no adquiere reproducción acreditada.

**Sin operaciones portables:** `history-nothing-portable`, con el recuento de diagnósticos por código, o «solo deshacer, rehacer o registros sin operación» si no hay ninguno. Si hay entradas sin describir (`entry-undescribed`, como todas las anteriores a Historial V3), el mensaje indica la vía de las versiones anteriores: crear la receta en «Receta clásica (Global Template)» con «Crear desde historial» (o «Cargar» un historial exportado), guardarla e importarla como perfil. Un historial de una familia no admitida da `target-unsupported`.

**CRO/CRR.** En los tipos que lo admiten, el modo sale del marcador `CroIntegrity` de la entrada del diario, de `Parameters` o de `Settings`. Sin marcador queda heredado. Un marcador de un tipo que no admite `cro` se conserva solo dentro de su configuración.

**Límite.** 4 MiB, como cualquier perfil: por encima se rechaza (`too-large`) y no se retira nada.

## Ejecución (P1.4-C2)

`ProfileRunner` aplica un perfil a un proyecto 3DS abierto en seis fases: **planificar → preparar → ejecutar → comprobar → confirmar → informar**. Es el único motor de ejecución de perfiles; Global Template, Profile V1 y Batch siguen con sus rutas.

### Planificación

`Plan` no escribe nada en el proyecto ni en el historial y no ejecuta ninguna operación. Lee el historial sin recuperarlo (`ReadExtendedWithoutRecovery`): un guardado interrumpido se rechaza (`history-unavailable`) y queda intacto. Comprueba, por este orden:

1. integridad del documento (se relee con el lector estricto);
2. destino (plataforma, familia y generación). El proyecto solo se identifica por su familia: un perfil limitado a algunos de sus juegos (por ejemplo, solo UM) se rechaza (`target-unverifiable`);
3. selección parcial (`SelectionProblem`); un flujo heredado se elige entero (`legacy-stream-partial`);
4. por operación: tipo y algoritmo, configuración (con sus contenidos incorporados), ejecutor disponible, configuración que el ejecutor acepta, requisitos y contenidos (presentes y con su huella);
5. semilla maestra (`fixed`, la indicada o un sorteo) y la semilla de cada unidad;
6. compatibilidad del ejecutor con el proyecto;
7. precondiciones.

Cada problema es un diagnóstico con código y operación (`type-unknown`, `config-invalid`, `executor-missing`, `algo-unsupported`, `requirement-unmet`, `requirement-unverifiable`, `content-missing`, `content-altered`, `seed-fixed`, `seed-unsupported`, `precondition-failed`, `selection-invalid`, `legacy-stream-partial`, `target-incompatible`, `family-incompatible`, `executor-incompatible`...). Un plan con problemas no se ejecuta (`plan-blocked`). Nada se reordena, deduplica, completa ni omite en silencio: una operación sin ejecutor bloquea la selección que la incluye, y basta con excluirla para aplicar el resto.

**Requisitos.** `game:` se comprueba contra el proyecto. Solo se delegan al motor los requisitos que la propia receta impone al ejecutarse, con la misma regla que la exportación de P1.4-B (`ProfileV2Converter.EngineRequirements`): su juego, el instalador de Player Level Caps de una operación `playercaps` y la política de mentas del bloque. Cualquier otro requisito, también de una operación heredada, necesita respuesta de `Capabilities`: `false` da `requirement-unmet` y sin respuesta, `requirement-unverifiable`.

**Plan y ejecución.** El plan guarda lo sorteado (semilla maestra y sorteo heredado) y una huella de todo lo decidido (`Fingerprint`): documento, destino, proyecto, historial, unidades, semillas y comprobaciones. La huella incluye el contenido completo de cada operación de cada unidad, no solo su identificador. `ExecuteAsync` rechaza un plan modificado (`plan-altered`) o hecho para otro proyecto (`plan-mismatch`). Después vuelve a planificar con las mismas opciones contra el proyecto actual, lo que repite todas las comprobaciones estáticas (historial, archivos, precondiciones `record`, requisitos, contenidos y dependencias). Si el resultado no es idéntico, se rechaza (`plan-stale`). Solo se ejecutan las unidades de esa nueva planificación, construidas desde el documento, nunca las del plan recibido.

Las precondiciones estáticas que se cumplen quedan en el plan y se vuelven a comprobar sobre la instantánea de la que parte la ejecución (`precondition-failed` si ya no se cumplen). Hasta que el staging es una copia privada, solo lee bytes con la huella de esa instantánea (`source-changed` en otro caso).

**Operaciones portátiles de X/Y (`capability:installer-verified`).** El instalador de una mecánica registra el título y los bytes del proyecto en el que se ejecutó. Como condiciones, atarían el perfil a un título y a la randomización exacta de su autor. Al crear un perfil desde el historial de X/Y, `patch.catch-zones`, `patch.player-level-caps`, `patch.nature-mints`, `patch.nature-mints-icons`, `patch.persistent-items`, `patch.mega-ability-sync` y `shops.randomize` cuyas ediciones a mano solo añadan artículos declaran esa capacidad, sin precondiciones ni parámetros ligados al título o a los bytes. El instalador identifica por sí mismo el título, el código y el inventario CRO antes de escribir, y el historial registra lo que encontró. La capacidad en otra familia, en otro tipo o junto a una precondición bloquea (`requirement-unmet`). Los perfiles anteriores, con sus condiciones, siguen valiendo igual.

**Reparación CRO/CRR.** `patch.cro-integrity` recalcula todos los hashes a partir de los archivos que encuentra: las huellas `file` y `record` de su autor no son condición, tampoco en perfiles ya creados. Las carpetas `RomFS`/`ExtractedRomFS` y `ExeFS`/`ExtractedExeFS` nombran el mismo recurso.

**Precondiciones.** Los errores estáticos se separan de las precondiciones dinámicas:

- `operation`: la instancia debe estar vigente en el historial efectivo.
- `file` y `record`: se comprueban al planificar si ninguna unidad anterior puede escribirlos (`MayWrite` del ejecutor); si no, justo antes de su unidad, sobre el estado que dejan las anteriores (`BeforeUnit`).

**`inputs`** son evidencia, nunca requisito: el plan informa si coinciden (`InputsMatch`) y, si no, que la reproducción exacta no está acreditada.

### Unidades y semillas

Una **unidad** es lo que ejecuta un ejecutor de una vez:

- una operación moderna; su `RngContext` sale de `ProfileV2.Resolve` (`derived` por identidad, `explicit` con el registro íntegro, `none`);
- un flujo heredado: las operaciones `shared` consecutivas, con la semilla de su flujo incrustado (`StreamContext`, tal cual) o, en una conversión, `RunSeed` con el sorteo de la ejecución (`LegacyDraw`).

Nunca se deriva una semilla de posiciones ni de contadores y una `legacy-int32` negativa no se convierte en positiva. Cada unidad aleatoria corre dentro de su `RngScope` (o `EnterLegacyBlock`): el generador global y los estados estáticos registrados se restauran al terminar, con éxito, excepción o cancelación.

**`rng.seed` de X/Y.** El puente del motor acepta una semilla forzada (`Seed` de la petición): con ella no aplica su serie `SeedForRom`. Así:

- receta convertida `xy-v1` `fixed`: el runner calcula una vez `RunSeed` (= la serie de Batch para la ROM 0) y la pasa al motor; se aplica una sola vez;
- receta convertida `per-run`: semilla nueva no negativa, como el Global Template del editor;
- flujo incrustado (perfil creado desde el historial): se usa la semilla registrada; el `rng.seed` de su receta no la reinterpreta ni la sustituye;
- la acción `rng.seed` se conserva en el bloque, donde el motor no hace nada con ella.

Regenerar la semilla de un flujo incrustado es una acción explícita del gestor de perfiles («Nuevas semillas, mismas reglas», ver [GESTOR_PERFILES.md](../3ds-progressive/GESTOR_PERFILES.md)): cada flujo recibe una semilla `legacy-int32` nueva no negativa y las semillas registradas de los tipos que derivan pasan a `derived`; las operaciones cuyo ejecutor necesita su semilla registrada (`RequiresRecordedSeed`: borradores Gen7 de MT y tutores con `Draws`, `shops7` y `template.authored`) la conservan, cuentan como conservadas y repiten su resultado en todas las ROMs; configuración, orden e identidades no cambian. Una semilla X/Y negativa se rechaza al planificar (`seed-unsupported`).

### Ejecución y transacción

- **Preparación:** `ProfileStage` es una copia privada del proyecto (copia al primer cambio; carpetas temporales propias con prefijo `DR-profile-run-`, que se borran siempre). El proyecto y las ROM originales no se tocan durante la ejecución.
- **Ejecutores modernos:** leen y escriben el staging, solo en los archivos que declaran (`undeclared-write` en otro caso). Las capturas del historial están suprimidas: el runner registra cada unidad una sola vez.
- **Ejecutor heredado** (`ProfileLegacyExecutor`):
  - Reconstruye la receta con sus contenidos incorporados (`ProfileV2Converter.Recipe`) y convierte el staging en una copia privada verificada.
  - Abre esa copia como proyecto: si no se puede abrir, se detiene (`engine-preflight`). La comprobación previa del motor valida así el estado que dejan las unidades anteriores, no el proyecto real.
  - Ejecuta el motor del Global Template sobre una copia limpia del staging y adopta el resultado, sin crear ni borrar archivos.
  - La fase manual base va dentro de la pasada del motor, antes de los finalizadores. Las recetas clásicas, ordenadas y solo manuales y los marcadores CRO/CRR se comportan como en el Global Template.
- **Dependencias estrictas:** cada recurso de la receta debe declarar su SHA-256 y estar disponible con él: su copia incorporada (verificada) o un archivo local idéntico. Un recurso ausente o distinto bloquea el plan (`executor-incompatible`) y la ejecución. Nunca se sustituye por otro archivo y el motor no recibe `AllowAssetMismatch`. El Global Template y Batch conservan su regla anterior (aviso y archivo actual).
- **Comprobación:** antes de confirmar se verifica que el proyecto y el historial no cambiaron desde el plan (`source-changed`). Los cambios finales se toman de los bytes de la instantánea comprobada: un archivo distinto se rechaza al prepararlos y, después, la transacción rechaza cualquier archivo que ya no tenga esos bytes. Un cambio concurrente nunca pasa a ser el nuevo original ni se sobrescribe. El deshacer en bloque (`UndoSequence`) lee cada archivo una sola vez con la misma garantía. Un archivo que las unidades cambian y devuelven a su estado (A → B → A) no se reescribe: la misma transacción lo retiene y exige sus bytes originales, porque sus entradas del historial dicen que tenía A. Los bytes anteriores de cada unidad, también de la primera unidad heredada, salen de la copia verificada y deben tener la huella que el staging tenía al empezarla.
- **Confirmación:** una aplicación es **una transacción** (`CommitSequence`): archivos del juego, diario y extensión V3 se reemplazan juntos o nada (`FileTransaction` y diario de recuperación). Un fallo, una cancelación o un corte antes o durante la confirmación no dejan cambios parciales.

**Registro en Historial V3.** Una entrada por unidad, con huellas intermedias reales:

- unidad moderna: `HistoryOperation` con `ApplicationId`, `OperationId`, `InstanceId` nuevo, algoritmo, configuración efectiva, semilla y contexto, dependencias, precondiciones, contenidos y potencial;
- flujo heredado: la entrada maestra de Global Template y sus filas por acción, como el Global Template, y un registro `global-template.apply` con la semilla `legacy-int32` del flujo. No se fabrican registros por operación: el motor no los separa. Las identidades del perfil viajan en el nodo `Profile` de la configuración y `ProfileV2FromHistory` las recupera si la receta se reconstruye con el mismo número de operaciones. Con ellas viaja `Profile.Declared`: las omisiones, requisitos y potencial que declaraba cada operación. El perfil reconstruido los conserva y nunca los mejora. Si no se pueden asignar, lo declara (`limitaciones-perfil`) y se limita a `rules`. El registro tiene cobertura `partial` cuando hay limitaciones y lleva las precondiciones de sus operaciones;
- condiciones obligatorias de una operación moderna (P1.4-C3): los requisitos que su tipo no implica (`Requires`) y las operaciones de la aplicación sin las que no se aplica (`DependsOn`) son campos propios del registro. Los requisitos de un flujo heredado van en `Profile.Declared`; sus dependencias solo pueden ser internas y vuelven con la receta;
- omisiones declaradas por una operación moderna: cobertura `partial` con su motivo, que el perfil reconstruido conserva como omisión. Son limitaciones, nunca condiciones;
- la aplicación (`Source: "profile"`) lleva `ProfileId`, `ProfileOperationsSha256` y la semilla maestra.

Un perfil creado después desde ese historial conserva identidades, semillas, orden y contenidos.

**Deshacer y rehacer.** Los puntos de restauración se agrupan por aplicación. `ProfileRunner.Undo` deshace la aplicación entera en una transacción (sus entradas, de la más reciente a la más antigua) y `Redo` la rehace sin volver a ejecutar nada. Ambos siguen la cadena de deshacer de cada entrada, así que conviven con el «Deshacer» ordinario de una sola unidad. Los puntos se guardan después de confirmar y, si uno falla, el informe lo declara (`Reversible` falso, `Irreversible` con el motivo). Ni `Undo` ni `Redo` actúan si falta algún punto: nunca deshacen a medias. La poda conserva o elimina cada grupo entero; un grupo con alguna copia de archivos cuenta con los puntos de archivos.

### Informe

`ProfileRunReport` separa:

- cobertura (`complete` o `partial`, con motivos; una selección parcial es `partial`);
- potencial de reproducción (el mínimo de las unidades; nunca sube por ejecutar);
- resultado por unidad (semilla, instancia, avisos);
- verificación (`Verified` siempre `false`: ejecutar no verifica).

Las limitaciones heredadas (`orden-manual` y las demás de `coverage.omitted`) se conservan y se informan. Las verificaciones y las reproducciones exactas quedan para P1.5 y P1.6.

### Límites conocidos

- Cada unidad heredada copia el proyecto completo.
- Dentro de una familia no se distingue el juego concreto (US/UM): un perfil limitado a uno de ellos se rechaza.
- Las omisiones declaradas de una operación moderna se agrupan en un único motivo al reconstruir el perfil. Sus requisitos y dependencias vuelven como campos propios.
- Tras aplicar, el editor debe recargar el proyecto, como tras un Global Template.
- La comparación con el motor original se hace con proyectos sintéticos. La validación con ROM reales y en juego queda para P1.4-E y P1.7.

## Ejecutores principales (P1.4-C3)

No añaden ningún motor. Cada ejecutor abre el staging como proyecto, llama a la vista previa del servicio del editor con la configuración y la semilla de la operación y escribe en el staging los bytes propuestos. No lee la interfaz y no aplica mediante los servicios: el historial se registra una sola vez.

| Tipo (`@1`) | Archivos | Configuración que ejecuta | Semilla | Máximo |
| --- | --- | --- | --- | --- |
| `moves.randomize` | movimientos | `Action`, `Scope`, `MoveTypes`, `MoveCategories`, `TypeCount` (igual al del proyecto) | sí | exact |
| `moves.metronome` | movimientos | `Action`, `Scope` | no | exact |
| `personal.randomize` | Personal | `Action`, `Scope`, opciones de randomización, `StatSlots`, porcentajes, `BanTraps` | sí | seeded |
| `personal.modify` | Personal | `Action`, `Scope`, opciones de modificación y, con CSV de estadísticas, `Template` (`FileName`, `Sha256`) incorporado | no | exact |
| `personal.ban-traps` | Personal | `Action`, `Scope` | no | exact |
| `evolutions.customize` | evoluciones | `Options` (`Operation` 0, `Species`, `BST`, `Trade`, `TradeLevel`), `Scope` | sí | seeded |
| `evolutions.randomize`, `evolutions.every-level` | evoluciones | `Options` (`Operation` 1 o 2 y los cinco filtros), `Scope` | sí | seeded |
| `evolutions.remove-trade` | evoluciones | `Options` (`Operation` 3), `Scope` | no | exact |
| `egg-moves.randomize` | movimientos huevo | `Options` (`Hms` obligatoria en Gen6 e inexistente en Gen7), `Scope`, `BannedMoves` | sí | seeded |
| `level-up-moves.randomize` | Level Up | `Scope` `All`, `Settings` (sin `ScalePowerByLevel`: orden aleatorio, como los registros anteriores; `PowerCaps` opcional, ver abajo), `Exclusions` | sí | seeded |
| `level-up-moves.metronome` | Level Up | `Scope` `All` | no | exact |
| `level-up-moves.pre-evolutions` | Level Up (lee evoluciones y Personal); también `code.bin` | `Scope` `All`, `KeepLevels` opcional (solo se escribe si es verdadera: el recordador los ofrece desde el nivel de la preevolución; sin ella, desde el principio). `level-up-moves.randomize` los quita y los vuelve a añadir si las listas los tienen, sin clave propia | no | exact |
| `trainers.randomize` | `trdata`, `trpoke` | `Controls`, `Scope`, `TemplateSha256` incorporado (reglas, niveles, escalado, movimientos, objetos, exclusiones; `LevelCaps.StoryGuard` opcional en Gen7, ver abajo) | sí | seeded |
| `encounters.randomize` | `encdata` | `Options` (incluidos los rangos BST), `Scope`; en SM y USUM `TemplateSha256` incorporado, que XY y ORAS no tienen. En SM y USUM, `FormBST=1` (desde 1.1.0-preview.6) vuelve a sortear la forma, hasta 8 veces y si no la forma 0, cuando su BST queda fuera del rango del tramo. Se registra solo cuando vale 1; si falta, equivale a 0, el comportamiento anterior | sí | seeded |

Todos en XY, ORAS, SM y USUM. Entrenadores requiere Windows.

**Validación.** El esquema del registro sigue abierto para leer: un perfil anterior se lee igual. Para ejecutar, la configuración debe tener exactamente los campos del editor, con sus tipos y rangos (`config-invalid`). Una opción desconocida no se ignora y una ausente no se completa. Lo que depende del proyecto (opciones de otra generación, número de tipos, tablas ausentes, catálogo del motor) da `executor-incompatible`.

**Controles dinámicos** (entrenadores y salvajes):
- Los rangos `BST.i.campo` son consecutivos desde 0, cada uno con sus cinco campos.
- Las opciones se comprueban contra el catálogo que ofrece el servicio con el template registrado: sin claves desconocidas ni ausentes y dentro de sus rangos.
- Las reglas individuales `Rule.<id>.*` son las del entrenador que estaba seleccionado al capturar, no necesariamente el primero. Cada identificador debe existir en el juego y estar completo (`ZMove` solo en Gen7).

**Templates incorporados.** Se comprueban antes de usar sus reglas, con la versión, el juego y los rangos que exige el editor.
- Entrenadores: además, lectura estricta (un miembro desconocido bloquea) y ninguna regla de un entrenador inexistente.
- Wild: las propiedades que el formato v1 no define se admiten, porque el editor las conserva por contrato y el motor no las lee. Desde P1.4-E también las de cada rango (`WildRangeV1`), nunca por posición. Una fila reconstruida desde las opciones es la misma fila cargada si tiene los mismos cinco valores (únicos a ambos lados) o, si no, el mismo intervalo de niveles (único entre las filas aún sin pareja): así se acreditan una fila editada y una reordenada. Una fila nueva no recibe ninguna. Las propiedades de una fila sin pareja acreditable (eliminada, dividida, combinada, con otros niveles o indistinguible de otra) no pasan a ninguna: la captura queda `partial` y su motivo las enumera. El perfil conserva la limitación y se ejecuta como se registró.

**Compatibilidad en el staging.** Todo lo que depende del proyecto se comprueba al planificar y otra vez sobre el estado que dejan las operaciones anteriores.

**Equivalencia.** Lo que usó el motor debe ser lo declarado, también el template; si no, la aplicación se bloquea sin escribir (`config-mismatch`). Los valores iguales son iguales se escriban como se escriban. Además, solo se acreditan estas normalizaciones:
- un alcance que enumera todos los registros equivale a `All`, y su orden no cuenta;
- las exclusiones de Level Up son un conjunto;
- un registro de Level Up sin `ScalePowerByLevel` corre con él desactivado;
- un registro de Level Up sin `PowerCaps` corre sin topes;
- unos controles de entrenadores anteriores a Progressive Move Power (sin `GlobalMoves.MovePower` ni `GlobalMoves.MovePowerGuarantee`) los toman del template restaurado;
- un template es el mismo si su JSON lo es, con un miembro ausente equivalente a uno nulo;
- en `ModifiedFiles` del recordador USUM (P1.4-D4-B), `code.bin` y `.code.bin` nombran el mismo recurso.

Los campos del motor de evoluciones que la variante registrada no lee se completan con sus valores neutros y no forman parte de la configuración.

**Campos opcionales añadidos en P2.2-F.** Los dos son aditivos: si faltan, la operación corre y registra exactamente lo mismo que antes.

- **`Settings.PowerCaps` de `level-up-moves.randomize`:** tope de potencia por nivel de aprendizaje.
  - **Formato:** una lista de 1 a 100 tramos `{MinLevel, MaxLevel, MaxPower}` que cubre los niveles 1–100 una sola vez, sin huecos ni solapes. `MaxPower` va de 1 a 1000.
  - **Qué se sustituye:** cada movimiento ofensivo con potencia nominal cuya potencia efectiva (potencia × golpes medios) supera el tope del nivel en que se aprende.
  - **Sustituto:** un movimiento ofensivo dentro del tope, no excluido y sin repetir, del mismo tipo si lo hay; si no, de un tipo del Pokémon; si no, de cualquiera.
  - **Generador:** los sustitutos se sacan de un generador propio (especie, posición y movimiento sustituido), nunca del de la randomización. El resto del learnset es el mismo que sin topes.
  - **Orden por potencia:** con `ScalePowerByLevel`, el orden se aplica otra vez.
  - **Movimientos que no se tocan:** los de estado, daño fijo y potencia variable.
  - **Historial:** el parámetro `PowerCaps` («1-10:55;11-16:65;…»), solo cuando hay topes.
  - **Versiones anteriores:** un runner anterior rechaza la opción («Opción no reconocida»); no la ignora.
- **`LevelCaps.StoryGuard` del template de `trainers.randomize`:** solo Gen7; XY y ORAS lo ignoran. Activado (`true`):
  - Un entrenador importante o jefe que la cronología sitúa y que no es hito no queda más de `PreviousTrainerGap` niveles por debajo de su as original.
  - Tampoco llega al tope de la ventana siguiente a la suya: como máximo, ese tope − 1.
  - En USUM, los hitos de tótem se leen de los niveles de los estáticos del proyecto (después de `statics.totem-level-caps`).
  - En USUM, Ultra Necrozma (estático 160) no es hito: su ventana termina en el hito siguiente, y la de después empieza en el anterior.
  - Sin el campo (también `null` o `false`), el comportamiento es el anterior. El campo no se escribe, así que los templates capturados antes conservan sus bytes.
  - **Versiones anteriores:** una versión anterior de la aplicación no conoce el campo y lo ignora al restaurar el template. Pero el template que usa su motor ya no es el declarado, así que la regla de equivalencia de arriba la bloquea con `config-mismatch`. Esto se deduce del contrato; no se ha probado con una versión anterior.

**Semillas y aislamiento.** Cada ejecución corre en un ámbito propio con los estados estáticos canónicos y lo restaura todo al terminar. Una `legacy-int32` conserva su valor, negativos incluidos, y parte de esos estados canónicos. Una operación determinista no recibe semilla. Entrenadores abre el ámbito en el hilo de su motor.

**Registro.** El historial guarda la configuración y los contenidos con los que corrió el motor. Si se normalizaron, el informe lo avisa. Su potencial es el que da el servicio (nunca por encima del de la operación) y nada queda verificado.

**Límites.**
- La comparación con el editor se hace con tablas sintéticas: no acredita la reproducción exacta en una ROM real ni en el juego.
- Los objetos equipados inteligentes y los movesets mejorados de entrenadores leen tablas instaladas con la aplicación. Desde P1.4-E, ver «Tablas instaladas de entrenadores».
- Cada unidad abre el staging como proyecto, y la primera copia el proyecto completo.
- No incluye ediciones manuales, templates independientes, `records.without-megas` ni mecánicas nativas (las manuales y los templates se ejecutan en «Ediciones manuales» y «Templates»).

**Tablas instaladas de entrenadores (P1.4-E).**
- Solo las lee el motor Gen6: `trainer_held_items.txt` con objetos aleatorios y `trainer_better_movesets.txt` con movesets mejorados sin probabilidad global. El motor Gen7 no lee ninguna.
- Con `trainer_held_items.txt` sin reglas activas (así se instala), «objetos aleatorios» sortea de la reserva legal, como en Gen7. Hasta 1.1.0-preview.8 conservaba los objetos que encontraba: un perfil de XY u ORAS con esa opción da ahora otros entrenadores con la misma semilla. Los entrenadores con Smart Items no cambian. Una tabla con reglas se comporta igual que antes; donde ninguna coincide, el objeto se conserva.
- En XY y ORAS, `CHK_RandomGift` = 0 conserva los premios aunque `NUD_GiftPercent` sea mayor que 0. Hasta 1.1.0-preview.8 el porcentaje los volvía a activar, así que un perfil con esa combinación da ahora otros entrenadores con la misma semilla.
- Lo mismo con `CHK_Level` = 0 y `NUD_Level`: apagado no cambia ningún nivel. Hasta 1.1.0-preview.8 el porcentaje lo volvía a activar y, en XY, subía a 5 los niveles inferiores incluso con 100.
- La tabla se lee una sola vez: las reglas y la huella salen de los mismos bytes, decodificados como `File.ReadAllLines`.
- El historial registra la huella de lo que el motor leyó (la tabla instalada o, si falta, la predeterminada que crea) como dependencia `external:<nombre>`. Es evidencia contextual, nunca precondición: el commit no la comprueba y nunca bloquea una ejecución.
- Al planificar, el ejecutor calcula la huella de lo que leería ahora y `InputsMatch` la cuenta: igual, `true` si lo demás coincide; distinta, `false` con la nota de que la reproducción exacta no se puede acreditar. Un perfil Gen6 que no registra ninguna tabla nunca pasa de `null`. El potencial no cambia y nada queda verificado.
- El informe no se queda con la evidencia del plan: acredita lo que el motor leyó de verdad (R03.1). Misma huella leída, `true`; otra huella, o una tabla registrada que no se leyó, `false`; una tabla leída que el perfil no registra, o una lectura que no pudo acreditarse, `null`. El informe no vuelve a leer ningún archivo: si una tabla gestionada por el ejecutor no aparece entre las lecturas efectivas, no se usó. Si el resultado no es `true`, el informe añade una nota «según las lecturas efectivas del motor». Si el plan había concluido otra cosa, su nota se conserva marcada como «Al planificar —». Un perfil Gen6 sin huellas de tablas sigue en `null` aunque no se lea ninguna. Una tabla que no se puede leer al planificar deja la evidencia en `null` y nunca bloquea.
- Al ejecutar, el runner conserva en el perfil reconstruido lo que se leyó y avisa:
  - con otra huella, de que los objetos o movesets pueden diferir, y de que la tabla no está instalada si el motor usó la predeterminada;
  - con una tabla registrada que no se leyó, de que el contexto original no se reproduce;
  - con un perfil anterior sin huella, con el aviso general.
  - con una lectura que no pudo acreditarse, de que no se compara con el original.
- Gen7 no registra ni avisa nada.

## Editores secundarios (P1.4-C4)

Mismo diseño que los randomizadores principales: ningún motor nuevo. Cada ejecutor abre el staging como proyecto, llama a la vista previa del servicio del editor con la configuración, los sorteos y los valores a mano registrados, y escribe en el staging los bytes que propone; no lee la interfaz y no aplica mediante el servicio. Lo que el servicio declara haber usado debe ser lo declarado (`config-mismatch`, sin escribir). Las familias salen de los editores: no todos los tipos existen en las cuatro.

| Tipo (`@1`) | Familias | Semilla | Archivos que puede escribir | Máximo |
| --- | --- | --- | --- | --- |
| `machines.randomize` | XY, ORAS (opciones); SM, USUM (borrador con sorteos) | sí | `code.bin`, texto de objetos | seeded (rules si sincroniza descripciones) |
| `machines.presets` | XY, ORAS | no | `code.bin`, texto de objetos | exact |
| `machines.compatibility` | las cuatro | no | Personal | exact |
| `tutors.randomize` | ORAS (opciones); USUM (borrador con sorteos) | sí | ORAS: `code.bin`; USUM: `code.bin`, `Shop.cro`, `static.crr` | seeded |
| `tutors.presets` | ORAS | no | `code.bin` | exact |
| `tutors.compatibility` | ORAS, USUM | no | Personal | exact |
| `shops.randomize`, `shops.presets` | XY, ORAS (opciones o borrador); SM, USUM (pasos) | `randomize`: sí; `presets`: no | XY/ORAS: `code.bin`, objetos; SM/USUM: `Shop.cro`, objetos, `static.crr` | seeded / exact |
| `trades.randomize` | XY, ORAS | sí | `code.bin` | seeded |
| `statics.randomize` | las cuatro | sí | Gen6: `DllField.cro`, `DllPoke3Select.cro`, `static.crr`; Gen7: estáticos y texto de selección de iniciales | seeded |
| `statics.totem-bst` | USUM | sí | estáticos | seeded |
| `statics.totem-level-caps`, `statics.gift-baseline` | USUM; SM y USUM | no | estáticos | exact |
| `field-items.randomize` | las cuatro | sí | Gen7: encuentros; Gen6: scripts y `code.bin` | seeded |
| `pickup.randomize` | las cuatro | sí | Gen7: tabla Pickup; Gen6: `code.bin` | seeded |

Los intercambios de Gen7 forman parte de `statics.randomize` (opción `Trades`); `trades.randomize` solo existe en Gen6. Una operación determinista no recibe semilla.

**Configuración por tipo.** Es la que registra el editor, con sus tipos y rangos; una opción desconocida no se ignora y una ausente no se completa. Las opciones anidadas se comprueban contra el catálogo del propio servicio (`Options` de estáticos y objetos de campo), no contra listas duplicadas.
- MT/MO Gen6: `Options` (`Tms`, `Hms`, `Field`, `HmRestriction`), `Scope` `All`, `Excluded`, `FieldMoves`. Sin MT ni MO que sortear es `machines.presets`.
- MT/MO Gen7 y tutores USUM (borrador): `Seeds`, `Excluded`, `ExcludeZMoves`, `Draws` (el registro de cada sorteo, en orden), `ManualBefore` (filas editadas antes de cada sorteo, por `BeforeDraw`) y `ManualAfter`; MT: `SynchronizeDescriptions`. Cada sorteo se reproduce con su propio registro, sin fundirlos en una sola semilla. La semilla de la operación es la de su último sorteo, así que **no admite una semilla nueva**: `Seeds` debe coincidir con `Draws` y con la semilla de la operación (`config-invalid`).
  - **Borrador sin sorteos registrados** (perfiles creados desde una ROM): `Draws` y `Seeds` vacíos con `rng.mode: "derived"`. Hace un sorteo por aplicación con la semilla de la operación. Una semilla registrada lo bloquea. Las tiendas Gen7 usan la misma forma: sus pasos aleatorios sin `Seed`, cada uno con su propio subflujo; `marts.ban-ability-capsule` no la admite. El historial guarda la semilla de cada sorteo, así que el perfil que sale de él lo reproduce.
- Compatibilidad: `Sanity` y `FollowEvolutions`, al menos una verdadera. Lee los aprendizajes, las evoluciones y las MT o tutores que dejan las operaciones anteriores, también sobre el staging.
- Tutores ORAS: `Options`, `Scope` (el sorteo sigue el orden del alcance; los 60 deben estar en orden o ser `All`), `Excluded`, `Hms`.
- Tiendas Gen7: `Kind` `shops7`, `Steps` en orden (cada preset con su semilla, su pool y su lista de excluidos, y las ediciones manuales intercaladas ranura a ranura), `SinglePurchase`, `SinglePurchaseExempt`. Cada paso aleatorio conserva su semilla: con `dr-seed-1` cada una debe ser la de su flujo (`shops.regular`, `shops.bp`, `shops.ban-ability-capsule`); con `legacy-int32`, la de la operación es la del primer paso aleatorio. No se funden varios sorteos en uno.
- Tiendas XY y ORAS: `Options` (y `Scope`, `IncludeMints`) o un borrador `Kind` `shops6` con `ManualBeforeRules`, `FixedPrices`, `CustomPool`, `Banned` y `ExactShops`.
- Intercambios: `Options.Offers` 1 y `Scope` `All`.
- Estáticos: `Options` y `Scope`; en Gen6 además `Profiles` (las opciones efectivas de cada perfil, que el servicio deriva y debe coincidir). Totem: `Rules` (`Id`, `RecordId`, y `MinBST`/`MaxBST` o `LevelCap`), en el orden de los sorteos.
- Objetos de campo: `Options`, `Scope`, `IncludeMints` y `TemplateSha256` incorporado (nunca un archivo instalado); el template se restaura con la comprobación estricta del editor.
- Pickup: `IncludeMints`, `Rows`, `Rates` (una fila de diez probabilidades por fila) y `ManualItems`. En XY y ORAS, 29 filas sin probabilidades: las que no se pueden escribir bloquean. Desde P2.2-C, `Rates` es opcional y, sin ella, también `Rows`: el ejecutor conserva las filas y probabilidades del proyecto y solo sortea los objetos; `Rows` sin `Rates` es `config-invalid` y `ManualItems` se comprueba al planificar contra las filas del proyecto. Con `Rates` nada cambia: los perfiles guardados y los que se reconstruyen desde el historial (que sigue registrando ambas) dan los mismos bytes. Los perfiles oficiales las omiten.

**Compatibilidad.** Se comprueba al planificar y otra vez sobre el staging. Una familia sin el editor, un borrador de otra generación, unas mentas sin su parche (se comprueban, nunca se instalan) o la compra única fuera de Ultra Sol y Ultra Luna bloquean (`executor-incompatible`). Las mentas que piden Pickup, objetos de campo y tiendas (`IncludeMints`) se comprueban al planificar, salvo cuando una operación anterior seleccionada en el mismo plan es `patch.nature-mints` (P2.2-C): entonces se comprueban justo antes de su unidad, sobre el estado que dejan las anteriores, igual que las precondiciones que dependen de ellas; si no están, la aplicación falla con `executor-incompatible` sin escribir nada. Sin esa instalación antes en el plan, o si no está seleccionada, la comprobación sigue siendo inmediata.

**Precondiciones.** Las ediciones de tiendas, MT y tutores Gen7 y estáticos capturan huellas de registros (`record`). Los ejecutores las comprueban (`HistoryRecords.Holds`: miembro, parte empaquetada o rango de bytes), también sobre el estado que dejan las unidades anteriores. Una referencia con rango (`archivo@0x…`) se asocia a su archivo.
- Distinguimos cuatro cosas: las precondiciones **declaradas** por el perfil; las **efectivamente necesarias** (las que el editor capturó para unas ediciones a mano cuyo significado depende del contenido: ranuras, filas, flags); las **huellas de lectura** (`inputs`, evidencia, nunca requisitos) y las **limitaciones de cobertura**.
- Si la captura efectiva tiene ediciones a mano con `RequiresPreconditions` verdadero (la clasificación la decide el editor sobre el staging, no el perfil), el perfil debe declarar todas las precondiciones efectivas: si falta alguna, la aplicación se bloquea sin escribir (`precondition-missing`). Marcar las ediciones como absolutas en el perfil no las elimina. Sin ediciones a mano que dependan del contenido, la guarda de una operación aleatoria puede faltar.
- Historial V3 conserva las declaradas y las efectivas, y el perfil reconstruido las lleva. Las huellas de lectura no se convierten en requisitos.
- Una cobertura `partial` que da el propio editor se registra como parcial, no como la cobertura completa que declare el perfil. El informe de la aplicación no tiene más cobertura que lo que se ejecutó: es `partial` si una unidad la declara parcial o su editor la da por parcial, con el motivo una sola vez y las limitaciones (declaradas y detectadas) listadas. La cobertura y el potencial de reproducción son independientes: ninguno se deduce del otro.

**Identidad de `code.bin`.** Un proyecto guarda el código de ExeFS como `code.bin` o `.code.bin` (nunca ambos) y ese nombre físico es el único que usan la instantánea, el staging, el historial, las dependencias, los `FileChange` y el deshacer/rehacer. Una referencia hecha en otro proyecto, con el otro nombre, encuentra el mismo recurso (`ProjectFileNames`): al planificar, en las precondiciones `file` y `record`, en `MayWrite` y en las lecturas y escrituras del staging. Nunca se renombra el archivo real ni se crea una segunda identidad.

**Equivalencia.** Además de las de los randomizadores principales:
- la clasificación de una edición manual (`Classification`, `RequiresPreconditions`, `AfterRandom`) describe el historial donde se capturó, no lo que escribe. Los pasos a mano de un borrador de tiendas (`ManualBeforeRules` en Gen6, `Steps` en Gen7) nombran además, como `record.edit`, las aleatorizaciones anteriores de la misma aplicación que escribieron la tienda, por su `OperationId` (cierre de P1.4);
- un sorteo reproducido bajo su identidad es `explicit` en lugar de `derived`: las mismas semillas;
- un CRO sin marcador de integridad corrió con el comportamiento heredado (`legacy`), y el modo puede declararse en la operación (`cro`) en lugar de en su configuración.
Cualquier otra diferencia bloquea. Los valores `Previous` de una edición manual no se ignoran: una edición sobre otro contenido bloquea.

**CRO/CRR (INTEG-CRO-04 y HOTFIX-03).** Se reutiliza `CroPreventiveIntegrity` sobre el staging, sin tocar cargas, offsets ni formatos.
- Ausencia de marcador: semántica heredada. Nunca se convierte en silencio a preventiva.
- `legacy`: solo el CRO (`static.crr` no se modifica). `preventive`: el CRO con sus hashes y su entrada de `static.crr` en la misma operación, o se rechaza antes de escribir si la integridad no era correcta; no repara ni vuelve al modo heredado.
- Si `cro` y la configuración declaran modos distintos, bloquea. Un modo preventivo pedido a una variante que no escribe ningún CRO (tutores ORAS, estáticos Gen7, tiendas XY y ORAS) bloquea, porque se ignoraría.
- Ejecutables: tutores USUM (`Shop.cro` y código), tiendas SM y USUM (`Shop.cro`), estáticos Gen6 (`DllField.cro` y `DllPoke3Select.cro`).
- La **compra única** y su lista blanca se ejecutan desde P1.4-D4-D («Integración transversal»).

**Límites.**
- Comparación con tablas sintéticas: no acredita la reproducción exacta en una ROM real ni en el juego.
- Las descripciones de MT solo se sincronizan en el banco del idioma activo del proyecto, que el historial no registra. Siempre que la operación reescribe ese banco (MT Gen7 con `SynchronizeDescriptions`; MT Gen6, tanto al randomizar como en `machines.presets`, porque el editor reescribe las descripciones de todas las MT) el potencial baja a `rules`, en el informe y en el registro de Historial V3, y el perfil reconstruido no lo sube. Si el banco no cambia, no se rebaja nada.
- `trades.randomize` en XY y ORAS incluye, como en el editor, habilitar «aceptar cualquier Pokémon»: son un solo cambio y no se pueden ejecutar por separado. `trades.accept-any` (solo aceptar, sin sortear) se ejecuta en «Mecánicas nativas (P1.4-D4-A)».
- Un borrador de tiendas con filas reordenadas o desplazadas, o con un preset interrumpido, lleva `Diagnostic` y no se ejecuta (`config-invalid`); su captura ya era parcial.
- No incluyen ediciones manuales por sí solas (`record.edit`), `records.without-megas` ni mecánicas nativas (ver «Ediciones manuales»).

## Ediciones manuales (P1.4-D1)

Tampoco aquí hay un motor nuevo. El ejecutor de `record.edit` abre el staging como proyecto y llama al guardado del propio editor con **solo** los campos, celdas, bits o filas que registró la captura; lo que la edición no nombra conserva lo que dejaron las operaciones anteriores. Nunca se usa una instantánea histórica para rellenar. El guardado del editor se desvía al staging (`ProjectHistory.Divert`): sus archivos no llegan al proyecto, al diario ni a los puntos de restauración, y la aplicación queda registrada una sola vez, por el runner. Un editor que propone sin guardar (Pickup, tiendas) se ejecuta como en «Editores secundarios».

| `Kind` | Editor | Familias | Clasificación por contrato | Archivos que puede escribir |
| --- | --- | --- | --- | --- |
| `pokemon` | Pokémon (Personal) | las cuatro | valores absolutos | Personal |
| `move` | Movimientos | las cuatro | valores absolutos | movimientos |
| `record` (campo simple) | entrenadores, encuentros, evoluciones, movimientos huevo, objetos, Megas, estáticos, objetos de campo, MT Gen6, tiendas Gen6, intercambios Gen6, tutores ORAS | las del editor | valores absolutos | los del editor (ver abajo) |
| `record` (ranura `P0.`, `E0.`…, o editor de ranuras) | entrenadores, encuentros, evoluciones, movimientos huevo… | las del editor | relativa (depende del registro) | los del editor |
| `learnset` | Aprendizaje por nivel | las cuatro | relativa | aprendizajes |
| `typechart` | Tabla de tipos | XY y ORAS (`DllBattle.cro`, reparación heredada); SM y USUM (`code.bin`) | valores absolutos | `DllBattle.cro` o `code.bin` |
| `machines7` | MT Gen7 | SM, USUM | valores absolutos | `code.bin`, texto de objetos |
| `tutors7` | Tutores USUM | USUM | valores absolutos | `code.bin`, `Shop.cro`, `static.crr` |
| `item-prices` | «Aplicar economía» y multiplicador de precios de Objetos | las cuatro | valores absolutos | objetos |
| `personal-flags` | compatibilidades (bits de Personal) | las cuatro | relativa | Personal |
| `pickup` | Pickup a mano | las cuatro (Gen6: solo objetos) | relativa | tabla Pickup o `code.bin` |
| `shops6`, `shops7` | tiendas a mano | XY, ORAS; SM, USUM | relativa | los de `shops.*` |

Los archivos de `record` son los del ejecutor del mismo editor (estáticos, MT, tiendas, intercambios y tutores Gen6, objetos de campo) o sus tablas (`trdata`/`trpoke`, encuentros, evoluciones, movimientos huevo, objetos, Megas).

**Precios de objetos (`item-prices`).** `Edits` nombra cada objeto con su precio (`Record`, `Field` `Price`, `Value` múltiplo de 10 entre 0 y 655350). «Aplicar economía» registra todos los precios marcados, también los que el objeto ya tenía; el multiplicador, los que cambió. Una entrada anterior a la 1.1.0-preview.11 solo guardó el preset y los objetos: el perfil toma los precios de ese preset y declara cobertura parcial, porque un precio cambiado a mano no quedó anotado. Si un objeto no es del preset, la entrada se omite.

**Bloqueadas, con diagnóstico explícito.**
- Instalaciones de combate (`GameBattleFacilityService`): el editor depende del título de la instalación, que la captura no registró (`config-invalid`).
- Mecánicas nativas (`HistoryManualCapture.Native`): no son ediciones de datos; se ejecutan con sus propios tipos (P1.4-D4).
- Un aprendizaje sin `Reordered` (capturas anteriores): no se reconstruye un orden supuesto.
- `Kind` desconocido, editor arbitrario, campo o registro inexistente: no se instancia nada por reflexión ni se adivina (`config-invalid` o `executor-incompatible`).
- La tabla de tipos de XY y ORAS con modo preventivo: el editor repara el CRO con el método heredado y el modo se ignoraría (`executor-incompatible`).

**Clasificación.** La decide el contrato (`HistoryManualCapture.Structural`), nunca la clasificación declarada. La clasificación registrada (`HistoryManualCapture.ReadsStructure`) describe lo que hizo el editor con el proyecto delante. Las condiciones que necesita al reconstruirse o ejecutarse (`Structural`) son más conservadoras: solo es una edición de valores una variante reconocida y completamente descrita cuyos campos se acreditan sin el proyecto: `pokemon` y `move` con campos de `PersonalValues` y `MoveValues` (los mismos nombres con los que el editor registra sus cambios), `typechart` con sus celdas, `machines7` (`MoveId`) y `tutors7` (`MoveId`, `Price`) con sus filas; todas con valor en cada edición. Los campos de un editor de registros (`record`) solo existen en el proyecto que lee, así que una edición `record` conserva siempre sus condiciones, aunque se haya registrado como absoluta. Un `Kind` desconocido, un campo desconocido o una configuración incompleta también las conserva.
- *Absoluta*: escribe valores; aplicar dos veces da lo mismo. Las huellas de registro o archivo que capturó su editor pasan, al crear el perfil, a `inputs` (evidencia de reproducción, no requisitos): con otra semilla anterior la edición se aplica igual y conserva los valores nuevos que no nombra; el plan no acredita esas entradas como las registradas. Aparecer después de una randomización le da orden (`after`), no una dependencia obligatoria.
- **Condiciones declaradas por el perfil.** Las precondiciones `file` y `record` que declara un perfil aplicado son obligatorias: Historial V3 las registra en `Mandatory` (subconjunto de `Preconditions`) y el perfil reconstruido las conserva como precondiciones, también en una edición absoluta; sobre un proyecto que no las cumple se bloquea sin cambios. Las capturas del editor y los registros anteriores no tienen `Mandatory`: no se inventa su procedencia.
- *Relativa*: ranuras, filas, bits y filas de tablas dependen del contenido. Sus precondiciones `record` son obligatorias: si faltan, se bloquea sin escribir (`precondition-missing`), también cuando el perfil la etiqueta como absoluta o quita `RequiresPreconditions`; si no se cumplen, `precondition-failed`.
- *Después de aleatoria*: se recalcula en cada ejecución con el historial efectivo del proyecto y con las unidades anteriores de la misma aplicación que tienen semilla y escriben el mismo archivo. Las de la aplicación se nombran por su `OperationId` (como `DependsOn`) y las del proyecto por su instancia; nunca se apunta a una instancia que el proyecto no tiene. La relación nunca congela el resultado aleatorio: la edición vuelve a escribir solo sus valores.
- **Granularidad de `AfterRandom`.** Por registro cuando se puede demostrar: la aleatorización de movimientos, evoluciones o movimientos huevo con un alcance explícito que no incluye el registro editado no lo escribe (comprobado en la suite), así que la edición es independiente. En el resto de casos, por archivo: una aleatorización que escribe el archivo cuenta aunque no haya tocado el registro.

**Ejecución.** El historial que leen los ejecutores es el que el runner validó al empezar, leído una vez sin recuperar nada. Hasta el inicio de la transacción, la aplicación nunca recupera un guardado interrumpido (del diario o de una transacción individual): la verificación final y el commit (`CommitSequence` con `recover:false`) lo rechazan (`plan-stale` o `source-changed`) sin tocar el proyecto, el diario, la extensión ni el propio guardado pendiente. Ese rechazo no borra nada: si el commit acababa de crear un diario o una extensión vacíos (proyecto sin historial previo), se conservan, porque no puede acreditarse que sigan siendo solo suyos (otro proceso pudo modificarlos o incluirlos en el guardado pendiente) y la recuperabilidad está por delante de dejar un archivo vacío residual. Un diario vacío equivale a no tener historial. Los demás consumidores conservan la recuperación ordinaria. Antes de escribir, la edición declarada y la que describe el editor deben coincidir (`config-mismatch`, sin escribir); para las absolutas se comparan los valores que cambian, y una edición cuyos valores ya están no escribe nada. Lo que el editor guarda se comprueba contra el contenido del staging (`source-changed`) y se escribe en una sola unidad. Historial V3 registra la edición efectiva sin semilla, con su clasificación recalculada y su modo CRO; el perfil reconstruido conserva identidad, orden, dependencias, precondiciones y limitaciones. Potencial: `exact` para las absolutas, `rules` para el resto o si reescribe el banco de texto de las descripciones de MT.

**CRO/CRR.** Estáticos Gen6 y tutores USUM usan `CroPreventiveIntegrity` como sus editores (heredado o preventivo, sin conversión automática). El resto no escribe CRO con el servicio preventivo: un modo preventivo declarado bloquea. No se tocan cargas, offsets ni `CTR.cs`.

**`records.without-megas`.** Solo SM y USUM (el editor solo la ofrece en Gen7). `Editor` (encuentros, estáticos o evoluciones) y `Scope` `Obtainable`; se ejecuta la vista previa «quitar formas Mega» del propio editor, con sus exclusiones (los Totem conservan su forma). No es el parche de desbloqueo de megaevolución.

**Equivalencia.** En `record.edit` se ignoran la clasificación (`Classification`, `RequiresPreconditions`, `AfterRandom`) y los valores `Previous` de cada edición: son evidencia del contexto, no valores que escribir.

**Límites.** Tablas sintéticas: no acredita la reproducción exacta en una ROM real ni en el juego. La aleatorización de evoluciones no termina sobre las tablas sintéticas de ORAS y USUM, así que la granularidad por registro de evoluciones se comprueba solo en XY. La tabla de tipos Gen6 se comprueba solo en XY: no hay fixture CRO propia de ORAS. Las compatibilidades (`personal-flags`) se comprueban con una captura construida desde su propio ámbito, porque ningún editor actual las registra con ese tipo. Pendiente: D2 (templates), D3 (mapas, NPC, enfermeras, recordatorios, restauraciones) y D4 (parches y compra única; D4-A integra `trades.accept-any` y el reparador CRO independiente).

## Templates (P1.4-D2)

Sin motor nuevo. `template.csv` y `template.authored` ejecutan el servicio que usa el editor sobre el staging, con el contenido que lleva el perfil: nunca el archivo original, el template instalado, el predeterminado de la aplicación ni valores de la interfaz. Lo que el motor dice haber ejecutado debe ser lo que la operación declara (`ProfileEquivalence`); si no, `config-mismatch` y no se escribe nada. Ninguno añade identificadores de operación.

### `template.csv`

| Origen (`TemplateOrigin`) | Contenido incorporado | Cómo se ejecuta | Disponibilidad |
| --- | --- | --- | --- |
| `custom` (o ausente: CSV de evoluciones, registros anteriores) | el CSV elegido (`Source.Sha256`) | el servicio lee una copia privada del CSV (carpeta del staging) con su nombre registrado | las cuatro familias |
| `bundled-file` | el CSV que incluía la aplicación que lo usó (`ContentUsedSha256`) | igual; el registro conserva el origen declarado, tras comprobar que ajustes, alcance y reglas coinciden | XY, ORAS, USUM (no SM) |
| `built-in` | las reglas internas serializadas (`rules-json`) | `GameMoveService.PreviewBuiltInBalance`: el mismo motor con las reglas de esta versión, solo si su serialización es byte a byte la registrada | XY, ORAS, USUM (no SM) |

Las reglas internas se prueban de forma controlada (`BuiltIn` en `--profile-templates-review-only`): el CSV instalado se sustituye durante la prueba por uno sin filas (el editor cae a las reglas internas), por otro con filas de otro balance y por ninguno; en todos los casos el perfil da los bytes del editor, `ContentUsedSha256`, `RulesSha256` y `ContentSha256` coinciden con los del editor, y unas reglas incorporadas distintas, una huella de reglas ajena o declararlas como CSV se rechazan.

Configuración: `Format`, `Semantics` (`Deterministic`), `TemplateKind` (`Moves` o `Evolutions`), `Scope`, `Settings` (solo `Moves`: ajustes de `BatchSettings`, sin semilla ni ruta), `Source` (`FileName` sin ruta y `Sha256`), `RulesSha256`, `ContentSha256`, y en el balance integrado `LegacyDefault`, `ContentFormat` y `ContentUsedSha256`. Cualquier otro campo se rechaza.

- **Distinción de huellas.** `Source.Sha256` es el CSV elegido; `ContentUsedSha256` es lo que usó el balance integrado; `ContentSha256` identifica lo que hace la operación (tipo, alcance, ajustes, contenido) y se recalcula con el CSV incorporado (`TemplateApplicationHistory.Validate`); `RulesSha256` es la huella de las filas que el analizador lee *en este proyecto* (mismos nombres y catálogo). Al planificar y al ejecutar, si el proyecto interpreta el contenido de otro modo se bloquea (`executor-incompatible`/`config-mismatch`). Un perfil sin `RulesSha256` se ejecuta pero no se acredita por encima de `rules`.
- **`LegacyDefault` sin contenido** (registros anteriores a la incorporación del contenido) se bloquea: nunca se sustituye por el balance instalado.
- **Archivos.** Evoluciones: tabla de evoluciones. Movimientos: tabla de movimientos y, con `MoveDescriptions`, el banco de textos en español (el que el servicio escribe siempre).
- **Alcance, repeticiones y orden.** Cada aplicación es una operación, también repetida o sin cambios; el orden decide el resultado y se conserva.
- **Mecánicas de combate nativas.** Si el balance escribe `Battle.cro` o `DllBattle.cro` (`BattlePatches` con un `BattlePatch` que cambia código, o `KingShield…`), se ejecuta con `GameMoveService` desde P1.4-D4-D («Integración transversal»); sin el CRO de combate o con una firma que el servicio no reconoce, `executor-incompatible`. Las fichas «solo datos» (Capa Mágica de 3 turnos) se ejecutan.
- **Sin RNG.** Las operaciones deterministas no registran semilla.

### `template.authored`

Los cinco tipos del estudio con sus modalidades: `Moves`, `Evolutions`, `Stats`, `FieldItems` y `Shops` (`Replace` y `AppendProgression`). El contenido incorporado (`TemplateSha256`) es el template completo; se lee de forma estricta (ningún campo que el template no tenga; tipo, generación y juego del proyecto; filas, columnas, identificadores, valores, opciones, catálogos) y se comprueba con `AuthoredTemplate.ValidateShape` y con la vista previa del propio editor sobre el proyecto (sin escribir) antes de ejecutar y otra vez sobre el staging.

- **Semilla.** Se ejecuta con la semilla que resolvió el runner (`rng.seed`, `legacy-int32`); `Config.Seed` debe ser la misma (se sustituyen las dos o ninguna) y la grabación efectiva guarda la que se ejecutó. No se usa `DEFINITIVE_TEMPLATE_SEED` ni ninguna semilla de respaldo. La semántica RNG original no cambia: `FieldItems` y las tiendas `Replace` sortean con `new Random(seed)`/el editor; `Moves`, `Evolutions`, `Stats` y `AppendProgression` no sortean. El potencial máximo es `seeded`.
- **Bloques.** El perfil lleva una operación por bloque completo (cierre vigente y todas las partes). Las partes se ejecutan en su orden original sobre el staging, con los guardados desviados (`ProjectHistory.Divert`); no se registran commits intermedios, puntos de restauración ni `Block`/`Role`/`Parts`. Las precondiciones de las partes se conservan con la primera huella de cada referencia (el estado anterior a todo el bloque); un bloque sin cierre, con una parte deshecha o intercalado con otras operaciones no se traslada.
- **Archivos.** `Moves`: movimientos y texto en español. `Evolutions`: evoluciones. `Stats`: Personal. `FieldItems`: los de `field-items.randomize`. `Shops`: los de `shops.randomize`.
- **Desde P1.4-D4-D** («Integración transversal»): `BattlePatch` que cambia código y **tiendas Gen7** (SM y USUM) con el modo CRO/CRR que registró su parte. Sin modo registrado (partes anteriores a INTEG-CRO-04) siguen bloqueadas: no se elige uno por la fuerza. Ningún otro template admite `cro`.
- **Límite de la prueba.** Las tiendas Gen6 `AppendProgression` amplían las tablas; las tablas sintéticas de Gen6 no admiten ampliar, así que no está en la matriz (las cubre `Mart6Checks`).

### `template.stats`

**Sin ejecutor.** Ningún registro del historial lo produce: el template de estadísticas viaja dentro de `personal.modify` (`Template`, ya ejecutado por `ProfilePersonalExecutor`) o como `template.authored` de tipo `Stats`. No se inventa un formato histórico ni se duplica un ejecutor.

### Integración

`Integrated` (`--profile-templates-review-only`) reutiliza la fixture mixta de D1 (`ProfileManualChecks.MixedEditors`) y añade dos `template.csv` y dos `template.authored` a un perfil con bloque heredado (C2), C3, C4 y D1: mismos archivos que los editores, cada operación registrada una vez (los templates sin partes de bloque), un deshacer y un rehacer de la aplicación completa, y un fallo dentro de un ejecutor D2 (el ejecutor real se ejecuta y falla después, con unidades anteriores ya escritas en el staging): no queda archivo, entrada del historial ni carpeta de staging.

### Matriz de variantes

| Tipo / variante | Familias | RNG | Potencial | Archivos | Prueba |
| --- | --- | --- | --- | --- | --- |
| `template.csv` evoluciones | XY, ORAS, SM, USUM | no | exact | evoluciones | editor ↔ perfil, byte a byte; ámbito parcial |
| `template.csv` balance (custom) | XY, USUM | no | exact | movimientos (+ texto) | ídem; con y sin alcance |
| `template.csv` balance incluido | XY, USUM | no | exact | movimientos | ídem (origen `bundled-file` o `built-in` según el entorno); `built-in` además controlado |
| `template.authored` Moves / Evolutions / Stats | XY, USUM (Stats y Evolutions: las cuatro) | semilla registrada, no sortea | seeded | movimientos / evoluciones / Personal | ídem |
| `template.authored` FieldItems | XY (Gen6), USUM | sí | seeded | scripts, código, objetos / encuentros | ídem; semilla sustituida |
| `template.authored` Shops `Replace` | XY, ORAS (Gen6) | sí | seeded | código, objetos | ídem |
| `template.authored` Shops Gen7 | SM, USUM | — | — | — | habilitado con el modo registrado (D4-D) |

## Mapas (P1.4-D3)

`ProfileMapExecutor` ejecuta `map.npc-view`, `map.npc-move`, `map.nurse`, `map.catch-zone`, `map.trainer-facing`, `map.move-reminder` y `map.visible-grass` con los servicios del editor (`Map3ds*Service`) sobre el staging: el adaptador se lee de los archivos del staging (`Gen6MoveReminderProfile.CreateBackend` en X/Y y ORAS, `Gen7MapBackend.FromConfig` en USUM), el servicio prepara su propuesta (`Preview`, `PreviewView`, `PreviewAddNurse`, `PreviewAddReminder`) y el runner la escribe en el staging tras la comprobación de equivalencia. Nunca se llama a `Apply`: no se crean respaldos `map3ds-originales` ni entradas del editor. Sun y Moon no tienen ninguna variante.

### Instrucción estricta

`Config` es la grabación del historial: `Instruction` (el `ActionId` del editor), `Parameters` (texto) y los campos de detalle (`ResultKey`, `Cell`, `CellList`, `GrassSlots`). Cada variante tiene un conjunto exacto de parámetros y detalles: un campo desconocido, ausente o mal formado bloquea (`config-invalid`), y nada se completa por defecto. Los valores que el editor deriva (origen del movimiento, NPC, modelo, script, bloques, máscara, desplazamiento, tabla, `ResultKey`…) **se comprueban, no se imponen**: el servicio vuelve a preparar la edición con los datos de entrada y su grabación debe coincidir con la del perfil (`ProfileEquivalence`); si difiere, `config-mismatch`. Una instrucción de otro juego, otra generación u otro tipo bloquea antes de leer nada.

| Variante (`Instruction`) | Tipo | Juegos | Parámetros de entrada | Derivados comprobados | Archivos |
| --- | --- | --- | --- | --- | --- |
| Mover NPC Gen6 | `map.npc-move` | XY, ORAS | `Zone`, `Npc`, `To` | `From` | zonas |
| Orientación y visión Gen6 | `map.npc-view` | XY, ORAS | `Zone`, `Npc`, `Facing` (0–3), `Sight` (0–8) | — | zonas |
| Enfermera Gen6 | `map.nurse` | XY, ORAS | `Zone`, `X`, `Y`, `Facing` | `Npc`, `Script`, `Model`, plantilla, `Area`, `AreaModelAdded` | zonas, lista de modelos |
| Recordador Gen6 | `map.move-reminder` | X, Y | ídem | ídem | zonas, lista de modelos |
| Zona de captura Gen6 | `map.catch-zone` | XY, ORAS | `Zone`, `CellList`, `TableSource`; hierba X/Y (`Grass`, `GrassHeader`, `GrassSeed`, `GrassLevels`, `GrassFilter`) | `Cells`, `Blocks`, `Value`, `GrassSlots` | bloques del mapa, zonas |
| Mover NPC USUM | `map.npc-move` | USUM | `Area`, `LocalZone`, `Row`, `To` | `From`, `Cell`, `ResultKey` | eventos |
| Orientación de entrenador USUM | `map.trainer-facing` | USUM | `Area`, `LocalZone`, `Row`, `To` | `From`, `ResultKey` | eventos |
| Enfermera USUM | `map.nurse` | USUM | `Area`, `Cell`, `Facing` | `EventId`, `Model`, `Script`, `AddsModel`, `ResultKey` | eventos y personajes |
| Zona de captura USUM | `map.catch-zone` | USUM | `Area`, `CellList`, `SourceArea`, `SourceTable` | `Cells`, `Table`, `Mask`, `Box`, `ResultKey`; `Experimental` = `no` | eventos |
| Hierba visible USUM | `map.visible-grass` | USUM | `Area`, `Block`, `Template`, `Centre`, `Cells` | `Offset` | bloques del mapa (a/0/8/6) |

- **Identidad.** En X/Y y ORAS un NPC es su zona y su índice; la precondición de la zona completa garantiza que el índice nombra al mismo NPC. En USUM el evento se busca por paquete, zona local y fila (`LocalZone`, `Row`): debe haber exactamente uno, así que una enfermera añadida antes en la misma área no cambia a quién mueve el perfil.
- **`npc-view` y `trainer-facing`** no son intercambiables: Gen6 solo registra `npc-view` (orientación y visión de la zona) y USUM solo `trainer-facing` (ángulo del evento, conserva la posición).
- **Redondeo de USUM.** `To` de la orientación y `Facing` de la enfermera se registran redondeados. Un original con más decimales da otro `ResultKey` y el perfil se bloquea (`config-mismatch`): falla con seguridad, nunca escribe otro ángulo.

### Precondiciones

Se reutilizan las del historial (`HistoryRecords.Map`). Se comprueban con la representación con la que el editor tomó la huella, por archivo y variante, sin aceptar nunca las dos (R01): las zonas, los bloques del mapa Gen6 y los mundos y fragmentos de mapa de USUM se leen como `GARC.LazyGARC` (un miembro que empieza por 0x11 y se descomprime como LZ11 se lee descomprimido); las listas de modelos Gen6 se leen tal como están guardadas (`GARC.MemGARC`), aunque empiecen por 0x11. Una referencia a otro archivo, a una parte empaquetada o a un rango no es legible para estas variantes. Las precondiciones de los demás ejecutores no cambian. El ejecutor exige que cada precondición que necesita la propuesta esté declarada en la operación (`precondition-missing` si el perfil la quitó) y comprueba que los originales de la propuesta coinciden con el staging (`source-changed`). Las precondiciones son condiciones del estado de partida, distintas de las entradas. Las de una operación sobre un archivo que una unidad anterior cambia se comprueban antes de su unidad, sobre el estado que esta deja.

**Granularidad de los NPC Gen6.** Se mantiene la huella de la zona completa: el editor guarda la zona entera, el índice del NPC solo es estable con la misma zona y una condición más fina (un NPC) admitiría aplicar sobre una zona reordenada. El límite es que cualquier otro cambio en la zona (otra edición, un romhack) bloquea la operación aunque el NPC sea el mismo.

### Semillas de las zonas de captura

`map.catch-zone` es el único tipo de mapas con semilla (registro: `rng.mode` `none` o `explicit`, esquemas `dr-seed-1` y `legacy-int32`). La semántica RNG del editor no cambia:

- Variantes deterministas (tabla copiada, hierba existente, USUM): `rng.mode: "none"`; una semilla bloquea (`config-invalid`).
- Hierba generada de X/Y (`Grass: generated`): exige una semilla explícita, la registrada (incluida una negativa de `legacy-int32`) o una sustituida, y `GrassSeed` debe ser su `Seed32` (se sustituyen las dos o ninguna; si no, `config-invalid`). `GrassSlots` es el resultado: si el perfil lo trae debe coincidir con el generado (`config-mismatch`); si no lo trae, el ejecutor lo genera, lo registra en la grabación efectiva y lo advierte. Nunca es una instrucción libre.
- Una variante sin sorteo declarado cuya propuesta genera hierba bloquea (`config-mismatch`).
- Otros tipos de mapas no admiten semilla.

### Bloqueados

- **Zonas de captura experimentales** (suelo sin precedente): `Experimental` distinto de `no` bloquea.
- **Recordador** que necesita reparar la integridad CRO/CRR del proyecto (`NeedsIntegrityRepair`): bloqueado (`native-mechanic-unsupported`): el editor la regenera sin una autorización que el historial registre, así que tampoco se reproduce en D4-D. El recordador solo existe en X/Y y exige la plantilla y el perfil nativo acreditados (`Gen6MoveReminderProfile.Inspect`); un proyecto sin ellos se bloquea (`executor-incompatible`). El nativo de USUM es `patch.move-relearner` (D4).
- Cualquier propuesta que escriba `.cro` o `.crr`.

**Dependencias de lectura (R03).** Lo que el editor leyó para acreditar la edición (`EditorProposal.Dependencies`: hoy solo el recordador: los archivos con los que acredita su perfil nativo) se comprueba en el staging con su huella (`source-changed` si cambió o está fuera del proyecto) y se registra como dependencia en Historial V3. No se convierte en precondición del perfil. Un archivo que la propuesta escribe ya se comprueba por su original.

### Tabla de encuentros propia (X/Y)

`TableSource` admite `new`: la zona, que no tenía tabla, recibe una propia en vez de la copia de otra zona. Está vacía salvo la hierba normal, sorteada con la semilla de la operación; exige `Grass: generated` y `GrassLevels: range:mínimo-máximo` (1–100). No depende de otra zona, así que solo declara como precondiciones los bloques pintados y la propia zona. Las versiones anteriores a 1.1.0-preview.11 la rechazan (`config-invalid`).

### `map.restore`

Sigue sin ejecutor ni portabilidad: el respaldo es local. Al crear un perfil desde el historial, una edición y su restauración se omiten juntas, sin pérdida (diagnóstico informativo `map-restore-simplified`), solo si el diario lo acredita:
- la restauración nombra la instancia y su `ResultKey`;
- ambas cambiaron los mismos archivos (identidad de `ProjectFileNames`: separadores, mayúsculas, `code.bin`), y la huella posterior de la restauración es la anterior de la edición (y al revés);
- toda entrada entre las dos tiene descripción de Historial V3 con cobertura `complete` (una sin ella, o con cobertura `partial` o `none`, no acredita todo lo que leyó: criterio conservador, sin excepciones), no escribe ni lee esos archivos (dependencias, precondiciones y condiciones obligatorias) y no nombra la edición ni la restauración;
- ninguna operación posterior nombra la edición ni la restauración (precondición, dependencia u orden de operación, `AfterRandom`, `DependsOn`, o `RestoresInstance` de otra restauración). Solo se miran esos campos conocidos, nunca cualquier propiedad de la configuración. Leer después los archivos restaurados no impide simplificar: son los bytes anteriores a la edición. Si no, la restauración se omite como hasta ahora y la edición restaurada declara `restauracion-local:<instancia>` en su cobertura (potencial `rules`). No se borra ninguna entrada del historial.

### Matriz de variantes

| Familia / variante | Servicio | RNG | Potencial | Prueba |
| --- | --- | --- | --- | --- |
| Gen6 enfermera, mover, orientar | `Map3dsNpcMoveService` | no | exact | editor ↔ perfil (XY); visión de entrenador (ORAS) |
| Gen6 recordador | `Map3dsNpcMoveService` | no | exact | solo el bloqueo y las dependencias de lectura (sin plantilla acreditada sintética); la ruta positiva queda para E |
| Gen6 zona de captura | `Map3dsCatchZoneService` | no; X/Y hierba generada: `explicit` | exact / seeded | XY, ORAS (tablas compartidas), hierba con `legacy-int32` negativa y `dr-seed-1`, semilla sustituida |
| USUM enfermera, mover, orientar entrenador | `Map3dsGen7NurseService`, `Map3dsGen7NpcMoveService` | no | exact | editor ↔ perfil; identidad por fila |
| USUM zona de captura | `Map3dsGen7CatchZoneService` | no | exact | tabla copiada; experimental bloqueada |
| USUM hierba visible | `Map3dsGen7VisibleGrassService` | no | exact | editor ↔ perfil |

Comprobaciones: `--profile-maps-only` y `--profile-maps-review-only` (miembros comprimidos, restauraciones, dependencias de lectura); fixtures sintéticas, sin ROM ni juego.

**Límites aceptados.** Recordador X/Y que necesita reparar CRO/CRR: bloqueado (D4-D, sin autorización registrada). Recordador nativo de USUM (`patch.move-relearner`): integrado en D4-B (sección siguiente). Recordador X/Y sin prueba positiva del perfil: E. Tabla de encuentros propia del área en USUM sin fixture adecuada: E. Precisión de los ángulos de USUM (redondeo, bloqueo seguro). Sin pruebas con ROM real ni en juego. Bytes iguales en fixtures sintéticas no acreditan que el resultado funcione en el juego.

## Mecánicas nativas (P1.4-D4-A)

`Profile3dsNative` ejecuta `patch.cro-integrity`, `trades.accept-any`, `patch.o-power`, `patch.shiny-rate` y `patch.gen7-adjustments` (48 tipos ejecutables en total, contando los tres heredados). No hay un segundo motor de parches: cada ejecutor llama al servicio del instalador (`GameCroIntegrityService`, `GameTrade6Service`, `GameOPowerService`, `GameShinyRateService`, `Gen7Adjustments`) sobre el staging. Los payloads, offsets, código ARM y algoritmos de integridad no cambian.

**Arquitectura común (`ProfileNativeExecutor`).** Para las mecánicas que `HistoryRegistryCapture` describe, la captura solo existe en el guardado del instalador (el `ActionId`, los parámetros y el `ManualOperationScope`). El ejecutor prepara la vista previa del servicio y, si propone cambios, llama a su guardado con `ProjectHistory.Divert`: los archivos van al staging (cada original debe coincidir con el staging, si no `source-changed`) y nada llega al proyecto, al diario ni a los puntos de restauración. Después:

- Exactamente un guardado con cambios (`execution-mismatch` si hay más). Un guardado con `IntegrityRepair` se bloquea, salvo la reparación que la propia operación registró como autorizada (solo el Disfraz, P1.4-D4-D).
- La configuración efectiva se reconstruye con `HistoryRegistryCapture.Capture` a partir de ese guardado (la misma función que registra el editor, sin el paso que la suprime en los replays) y debe coincidir con la del perfil (`ProfileEquivalence`, sin normalizaciones nuevas; `config-mismatch`).
- Cada precondición que el guardado produce (`HistoryRecords.Before`: los bytes que cambia, con su valor anterior) debe estar declarada en la operación (`precondition-missing`). Se comprueban, como las de los demás ejecutores, antes de planificar o antes de su unidad sobre el estado que dejan las anteriores (`precondition-failed`). No se eliminan condiciones para facilitar la portabilidad: reaplicar sobre un proyecto ya instalado se bloquea.
- **Dependencias de lectura (R01).** Lo que el servicio leyó, con la huella con la que lo leyó, se registra como dependencia en Historial V3, con cambios o sin ellos: el inventario CRO completo y `static.crr` si la opción lo reconstruye; `code.bin` en intercambios, O-Poderes, Shiny Rate y obediencia; los dos textos de historia en la pista. Las huellas son las de la propuesta del servicio (los originales de `Preview`, `EditorProposal.Dependencies`, la huella con la que `GameOPowerService` leyó `code.bin`); la obediencia y la pista no devuelven huella cuando no proponen cambios, y se usa la de los archivos que leen, tal como están en el staging. Cada lectura se comprueba en el staging con `ProfileMapExecutor.VerifiedReads` (`source-changed` si no coincide); lo escrito queda fuera porque ya se comprueba por su original. Las lecturas nunca se convierten en precondiciones ni sustituyen a las declaradas. Al reconstruir el perfil, una lectura del estado que dejó una operación anterior se convierte en su orden (`After`). `ProfileNativeExecutor.Evidence` y `Unchanged` son reutilizables por otros ejecutores.
- Si el servicio no propone cambios (el estado pedido ya está), no se escribe nada: el ejecutor confirma ese estado con el propio servicio, reconstruye la configuración con lo que este lee (nunca copiando valores derivados del perfil), la compara con la declarada, conserva las lecturas y lo advierte. Una operación sin cambios no necesita condiciones porque no cambia ningún byte.
- **Entorno (R02).** `GameShinyRateService.Apply` omite su payload manual con `DEFINITIVE_BATCH_REPLAY=1` (replay heredado y Batch). El ejecutor lo pide de forma explícita (`recordManual: true`), sin tocar variables de entorno, y obtiene la misma captura en cualquier entorno; sin ese argumento el comportamiento heredado no cambia. Revisados los demás: la integridad CRO y O-Poderes abren su payload sin condición; intercambios y ajustes Gen7 no dependen del entorno; `HistoryCapture.IsSuppressed` y el modo CRO del editor ya están suprimidos por el runner, así que la variable no cambia nada.

`Config` es la grabación del historial: `Instruction`, `State`, `Requires` (`Game` = la familia en la que se registró, `Capability` = el tipo), `Parameters` y, donde el diario solo resume, `Settings`. Cada ejecutor acepta solo sus instrucciones, con sus campos exactos: una instrucción, estado, capacidad o parámetro distinto bloquea (`config-invalid`) aunque el tipo sea conocido; un `Game` distinto de la familia del proyecto, `executor-incompatible`. Las mecánicas no sortean (`rng.mode: "none"`) y no llevan modo CRO.

| Tipo | `Instruction` | Familias | Servicio | Parámetros y `Settings` | Archivos (`MayWrite`) | Semántica |
| --- | --- | --- | --- | --- | --- | --- |
| `patch.cro-integrity` | `Reconstruir hashes CRO` / `Reconstruir hashes CRO y CRR` | XY, ORAS, SM, USUM | `GameCroIntegrityService` (`Preview`, `Apply`) | `UpdateCRR` (`True`/`False`), `CROCount`; `Settings.UpdateCRR` | todos los `.cro` de RomFS; `.crr/static.crr` solo con CRR | la instrucción, el parámetro y `Settings` deben decir lo mismo; el número de CRO del proyecto debe ser `CROCount` |
| `trades.accept-any` | — (`Options.Offers` = 0, `Scope` = `All`) | XY, ORAS | `GameTrade6Service.Preview` | — | `code.bin` | borra las solicitudes (y el selector PC de ORAS) y conserva las ofertas; no sortea |
| `patch.o-power` | `opower.edit` | XY, ORAS | `GameOPowerService.Save` | `Settings.Record` (1–64), `Settings.Values` (solo los campos cambiados) | `code.bin` | los campos no nombrados conservan lo que dejaron las operaciones anteriores |
| `patch.shiny-rate` | `shiny-rate.apply` / `shiny-rate.restore` | XY, ORAS, SM, USUM | `GameShinyRateService` (`Preview`, `Apply`) | `Settings.Rerolls` (1–9000), `Everything`, `Restore` | `code.bin` | la tasa efectiva es la de la tabla del servicio: otra tasa no se redondea, se bloquea |
| `patch.gen7-adjustments` | `player.traded-obedience` (obediencia) / `usum.ultra-warp-hint` | SM, USUM / USUM | `Gen7Adjustments` (`PreviewObedience`, `PreviewUltraWarpHint`) | `Engine` / `Bank` = `storytext`, `Languages` = `2,6` | `code.bin` / los GARC de `storytext` de los idiomas 2 y 6 | el texto de la pista es de la aplicación; el perfil no lleva ningún texto |

- **Integridad CRO/CRR.** La reparación independiente es una operación propia: no cambia el modo CRO de las operaciones posteriores (`CroPreventiveIntegrity` no se toca) ni añade una reparación a ninguna operación que no la declare. La decisión registrada (`UpdateCRR`) es la del perfil, nunca el valor por defecto actual. Repetirla sobre un proyecto correcto no escribe nada (idempotencia). Otro inventario (otro número de CRO) bloquea antes de escribir; un CRO con otro contenido mantiene las condiciones (la cabecera de hashes) pero no las huellas de entrada: se aplica con las mismas reglas sin acreditar la reproducción exacta. Las integridades preventiva e heredada (INTEG-CRO-04, HOTFIX-03) y las instalaciones con `IntegrityRepair` no cambian: estas siguen bloqueadas hasta su variante (D4-D). `patch.cro-recipes` sigue local.
- **Intercambios.** No es `trades.randomize` (que sortea las ofertas e incluye aceptar cualquier Pokémon). Las firmas originales o ya instaladas de las solicitudes y del selector ORAS las comprueba el servicio; si el proyecto ya acepta cualquier Pokémon, no se escribe nada. La variante de USUM (hook de `code.bin` y estáticos, registrada por el editor de estáticos) se ejecuta desde P1.4-D4-D («Integración transversal»).
- **Shiny.** La restauración escribe la instrucción original que lleva el servicio (sin respaldo local) y es portable. Restaurar exige `Everything` falso; activar «Everything Shiny» en un proyecto sin su firma se bloquea.
- **Ajustes Gen7.** Quitar formas Mega obtenibles es `records.without-megas` (D1), no este tipo.

Comprobaciones: `--profile-native-integrity-only` y `--profile-native-review-only` (R01 y R02) (fixtures sintéticas: CRO construidos por las pruebas, `code.bin` con firmas sintéticas, un texto de historia sintético con las anclas de la pista; ninguna aparenta ser un recurso original). **Límites.** Sin ROM real ni juego; bytes iguales en fixtures sintéticas no acreditan el resultado en una ROM. La obediencia y la pista se prueban solo con sus fixtures mínimas; ORAS no tiene fixture CRO propia distinta de XY.

## Parches nativos de jugabilidad (P1.4-D4-B)

`Profile3dsGameplay` ejecuta `patch.catch-zones`, `patch.move-relearner`, `patch.mega-unlock`, `patch.trainer-classes`, `patch.rare-candy`, `patch.disguise` y `patch.multitype` (55 tipos ejecutables en total). El contador es de tipos con ejecutor, no de variantes acreditadas: las variantes sin información suficiente se bloquean con su motivo (tabla). Usa la arquitectura de D4-A sin cambios (`ProfileNativeExecutor`: `Diverted`, `Unchanged`, `Evidence`, `HistoryRegistryCapture.Capture`, `ProfileEquivalence`, `HistoryRecords.Before`, `ProfileMapExecutor.VerifiedReads`, `ProjectHistory.Divert`): cada instalador corre sobre el staging con su propio `Preview`/`Apply`, su guardado se desvía al staging, la configuración efectiva se reconstruye de ese guardado y cada byte cambiado debe estar declarado como condición. No se añade motor de parches, payload, offset, firma ni cambio en `CTR.cs`. Los servicios solo exponen puntos de entrada mínimos: la ruta del manifiesto de la aplicación (`GameCatchZoneService.DefaultManifest`), los identificadores que ya registraban (`GameMegaUnlockService`, `GameUsumRelearnerService`) y la lista de archivos que consultan (`Consulted` en Caramelos Raros, Disfraz y Multitipo).

**Configuración.** Igual que D4-A: `Instruction`, `State`, `Requires` y `Parameters` exactos (`config-invalid`), `Game` de otra familia (`executor-incompatible`, o `target-incompatible` si la familia no es del tipo). Los instaladores con «Enable» registran `State` = `enabled` (instalar, `Enable` = `1`) o `disabled` (retirar, `Enable` = `0`); estado y parámetro deben coincidir. Los valores derivados (`Count`, `ModifiedFiles`) se reconstruyen del guardado del servicio y nunca se copian del perfil; si el servicio produciría otro, `config-mismatch`. Única normalización nueva: en `ModifiedFiles` del recordador, `code.bin` y `.code.bin` son el mismo recurso (`ProjectFileNames`); la lista y su orden cuentan.

**Sin cambios.** Si el servicio confirma el estado pedido (propuesta vacía o sin cambios), `Unchanged` reconstruye la configuración con lo que el servicio leyó y la compara con la declarada. La propuesta vacía no devuelve dependencias: el ejecutor registra como lecturas los archivos que el instalador consultó (`Consulted`: escritos, cabecera NCCH, `FieldBag.cro` o ExHeader), tal como están en el staging, nunca huellas antiguas ni lecturas que no ocurrieron. Un parámetro que describe un cambio que ya no ocurre (`Count` de las clases) no se inventa: `config-mismatch`. Un estado que el motor no permite acreditar (recordador) se bloquea. Las precondiciones declaradas siguen siendo obligatorias: reaplicar sobre el estado instalado con ellas da `precondition-failed`.

**Seam de pruebas.** `ProfileGameplaySeam` (interno, con ámbito `AsyncLocal`, solo lo fija el runner de pruebas) sustituye el manifiesto de Catch Zones, los perfiles de Multitipo o el motor del recordador por los sintéticos de las fixtures. Un perfil no puede nombrar ninguno: fuera de un ámbito los ejecutores usan exactamente los recursos de la aplicación.

| Tipo | `Instruction` | Familia y título | Servicio | Estado | Escritura (`MayWrite`) | Lecturas | Precondiciones | Recursos auxiliares | Integridad | Potencial |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `patch.catch-zones` | `catchzones.enable` | XY, ORAS | `GameCatchZoneService` + `CatchZonePatchEngine` | habilitado | contenedores GARC y archivos raw del manifiesto acreditado | todos los contenedores y raw leídos, parcheados o no | bytes cambiados de cada miembro | `catch_zone_patches/XY.json` u `ORAS.json` de la aplicación, por `ManifestSHA256` | la del servicio (hashes de origen y destino, LZ11, reconstrucción GARC) | `exact` |
| `patch.move-relearner` | `usum.move-relearner` | USUM (US, UM) | `GameUsumRelearnerService` → `USUMMoveRelearnerPatcher` (WinForms, `--relearner-preview`) | habilitado; estado ya instalado bloqueado | GARC de `storytext` del idioma del proyecto y `code.bin`/`.code.bin` | el archivo de los dos que no cambió | bytes cambiados | `LegacyBatch/pk3DS.WinForms.exe` | la del motor original; el staging no puede cambiar (SHA-256 e inventario) | `exact` |
| `patch.mega-unlock` | `mega-evolution.unlock-from-start` | USUM | `GameMegaUnlockService` | habilitado | `Battle.cro` | `Battle.cro` | bytes cambiados (instrucción y hashes del CRO) | — | histórica: hashes propios del CRO, `static.crr` sin tocar | `exact` |
| `patch.trainer-classes` | `xy.trainer-classes.restore` | X, Y | `GameXYTrainerClassService` | habilitado | `trdata` | `trdata`, cabecera NCCH; `gametext` del idioma como evidencia contextual | bytes de clase cambiados | tabla `xy-trainer-classes.json` incorporada en la aplicación | 785 registros, solo el byte de clase | `exact` |
| `patch.rare-candy` | `usum.rare-candy-multiuse` / `oras.rare-candy-multiuse` | Ultra Sol, Ultra Luna / Rubí Omega | `GameRareCandyMultiUseService` | USUM y Rubí Omega habilitados (instalar y retirar); Zafiro Alfa rechazado | USUM: `Bag.cro`, `static.crr` | `FieldBag.cro`, cabecera NCCH | bytes cambiados | perfil del instalador (`Profile`, fijo) | la del instalador, sin reparación asistida | `exact` |
| `patch.disguise` | `usum.disguise-unlock` | USUM | `GameDisguiseUnlockService` con `RepairIntegrity=0` | habilitado (instalar y retirar); reparación asistida solo si la operación registró su autorización (D4-D) | `Battle.cro`, `static.crr` | cabecera NCCH | bytes cambiados | — | la del instalador; nunca `patch.cro-integrity` implícito | `exact` |
| `patch.multitype` | `usum.multitype-unlock` | USUM | `GameMultitypeUnlockService` (perfiles acreditados) | habilitado (instalar y retirar) | `code.bin` | `code.bin`, cabecera NCCH | bytes cambiados | catálogo de perfiles del instalador | firmas de origen e instaladas; conflictos rechazados | `exact` |

- **Catch Zones.** El manifiesto es un recurso del motor, no del proyecto: antes de planificar y otra vez en el staging se lee el de la aplicación (nunca otro instalado ni una ruta del perfil), no puede ser un enlace, su SHA-256 debe ser `ManifestSHA256` y debe ser uno que el servicio acepta (formato 2, la familia del proyecto, sin eliminaciones); si falta o difiere, `executor-incompatible`. Se verifica aparte: su ruta no pasa a `VerifiedReads` ni al historial como archivo del proyecto. El perfil lleva solo la huella. Un proyecto parcialmente parcheado se completa solo si declara las condiciones de lo que todavía cambia; un miembro que no es ni origen ni destino, o que falta en su GARC, se rechaza. No es `map.catch-zone` (D3), que nunca instala este parche.
- **Recordador USUM.** El motor original recibe el staging (nunca el proyecto) y trabaja en su propia copia temporal, que el servicio elimina también si falla. Se ejecuta fuera de cualquier `RngScope` (no se espera a otro hilo con el bloqueo tomado) y sin variables de entorno. El staging es siempre la copia privada (`ProfileStage.Materialize`). Antes y después del motor se calcula el SHA-256 de los bytes reales de todos los archivos del staging, con su inventario (los enlaces se listan sin seguirlos), sin usar las huellas internas de `ProfileStage`, que solo sigue sus propias escrituras: un archivo cambiado (aunque conserve tamaño y fecha), añadido o eliminado es `undeclared-write`, sin cambios ni historial. Coste: una lectura completa del staging antes y otra después del motor. Falta del motor, código de error, informe ausente o archivo no generado: `executor-incompatible`, sin cambios. La salida textual no se interpreta: valen las validaciones del motor y la comparación de archivos. Si el motor no propone cambios, el estado instalado no se puede acreditar y se bloquea. **Cancelación.** El token de la aplicación llega a la unidad por `ProfileUnitContext.Cancellation` (el runner sigue comprobándolo entre unidades; la operación no se agrupa) y a `GameUsumRelearnerService.PrepareAsync`. Con un token cancelable, el motor se inicia suspendido dentro de un Job Object de Windows propio (`EngineJob`) y se reanuda solo tras asignarlo: él y todo proceso que inicie pertenecen al grupo por handle, nunca por identificador de proceso. Si se cancela mientras corre, se termina ese grupo y se espera, con un límite, a que no quede ningún proceso activo; solo entonces se eliminan los temporales y se propaga `OperationCanceledException`, sin confirmar nada. Un grupo cuyos procesos ya habían terminado no es un fallo. Si no se puede confirmar la terminación (Windows rechaza terminar el grupo o siguen procesos activos), la unidad falla con `execution-failed` y el motivo explícito, se conservan los temporales (el mensaje los nombra) y no se escribe nada. La ejecución termina cuando el grupo no tiene procesos activos, no solo el motor: un proceso que el motor deja en marcha se espera (la cancelación sigue aplicándose) y el código de salida es el del motor. Si falla la asignación al grupo o la reanudación, el motor no llega a ejecutarse: su proceso suspendido se termina por su handle o por el grupo con una espera limitada y el fallo es explícito; si no se puede confirmar, se trata como una terminación no confirmada. Ante una terminación no confirmada se conservan también las carpetas propias del staging de la aplicación que recibió el motor (`ProfileStage.Retain`, nunca el proyecto) y el diagnóstico las nombra. Los procesos ajenos al grupo no se tocan. Sin token (el editor y Batch), el instalador se comporta como siempre. El recordador X/Y (reparación asistida CRO/CRR) sigue en D4-D.
- **Mega desde el inicio.** `PatchOffset` y `Engine` son los que registra el servicio, no direcciones que el perfil elija. Reproduce el comportamiento histórico: recalcula los hashes del propio `Battle.cro` y no actualiza `static.crr`, sin modo CRO ni reparación añadida. No existe una variante preventiva (que actualizaría `static.crr`): ningún instalador la registra, y un marcador CRO declarado se rechaza (`config-invalid`, D4-D). No es `records.without-megas` ni Mega Ability Sync.
- **Clases X/Y.** La tabla de clases es la de la aplicación y no entra en el perfil. `Count` es el resultado (número de clases restauradas): otro `Count` es `config-mismatch`, no una elección. Los nombres de entrenadores y clases con los que el servicio describe el cambio salen de la caché de textos de la sesión, que `GameProjectSession.Open` llena en la misma unidad desde el GARC `gametext` del staging (el del idioma del proyecto) sin que nada lo escriba después: es una lectura real y su huella queda como evidencia contextual. Nunca es una precondición y ningún texto entra en el perfil. Tras una aleatorización de entrenadores, el perfil reconstruido conserva el orden.
- **Caramelos Raros.** Rubí Omega se acredita con la cabecera NCCH, que `GlobalTemplateApplication.Snapshot` no toma en ORAS. El snapshot no se amplía: desde el cierre de P1.4 el staging copia las cabeceras de la raíz (`ncchheader.bin`, `HeaderNCCH0.bin`, `HeaderNCCH.bin`, `exheader.bin`, `DecryptedExHeader.bin`) como contexto de solo lectura (`ProfileStage.ContextFiles`). `Write` las rechaza y nunca forman parte del resultado. Sus huellas se fijan con el snapshot: el stage solo copia esos bytes, la lectura de un instalador se compara con la huella fijada y el commit rechaza (`source-changed`) si las cabeceras del proyecto ya no son las fijadas, de modo que un cambio concurrente no puede hacer que se aplique sobre otra identidad de título. Una cabecera que el snapshot ya toma (XY, USUM) sigue siendo un archivo del proyecto. Acreditado sobre una copia real de Rubí Omega (`--profile-v2-real`). Zafiro Alfa se rechaza por título. No se incorporan respaldos ni binarios; no hay reparación asistida.
- **Disfraz.** Corre siempre con `RepairIntegrity=0`. `RepairIntegrity`, `IntegrityRepair`, `IntegrityOnly` y los demás detalles de reparación no son instrucciones reproducibles (`config-invalid`); un estado que exige la reparación lo rechaza el instalador (`executor-incompatible`). Nunca se llama a `patch.cro-integrity` en su nombre ni se tocan los criterios de `CroIntegrityAssist`.
- **Multitipo.** El catálogo es el del instalador; el perfil no elige offsets ni perfiles. Solo reproduce la mecánica; no asigna la habilidad. No es el Sistema Alfa (D4-C).
- **Composición.** Los parches que comparten `code.bin`, `Battle.cro` o `static.crr` se comprueban de nuevo sobre el staging tras cada unidad; no se reutilizan propuestas del estado inicial ni se resuelven conflictos sobrescribiendo firmas. Una incompatibilidad posterior aborta toda la aplicación. No se añaden órdenes obligatorios.

Comprobaciones: `--profile-native-gameplay-only`, que incluye la revisión `--profile-gameplay-review-only` (fixtures sintéticas; el manifiesto, los perfiles de Multitipo y el motor del recordador de los casos positivos son sustitutos sintéticos por el seam). **Límites.** Caramelos Raros (USUM) y Disfraz necesitan `Bag.cro` y `Battle.cro` originales: solo se prueban sus rechazos, y sus dependencias `FieldBag.cro`/NCCH sin cambios no tienen prueba positiva. El motor real del recordador no se ejecuta en CI. Sin ROM real ni juego; bytes iguales en fixtures sintéticas no acreditan el resultado en una ROM.

## Mecánicas ampliadas a más juegos

Esta sección prevalece sobre las tablas de D4-A, D4-B y D4-C, que describen lo que admitía cada entrega. Una operación solo vale para el juego, o la pareja, que registró su instalador; los perfiles anteriores se leen y aplican igual.

| Tipo | Familias | `Instruction` nuevas | Notas |
| --- | --- | --- | --- |
| `patch.code-tweaks` | XY, ORAS, SM, USUM | `3ds.code-tweaks` | estado completo en cada operación: texto, afecto, mochila, obediencia de los intercambiados (XY y ORAS), combates, objetos infinitos, experiencia, `QuickCenter`, `NurseHelp` y, en Gen6, `SinglePurchase` con `Unlimited`; y, solo si se piden, los textos `SecretAbility` y `SecretTrades` (este solo admite «1»: se retira deshaciendo la operación). Lo que no cambia se registra como sin cambios |
| `patch.player-level-caps` | + ORAS, SM | `oras.player-level-caps` | ORAS: diez niveles. SM: la tabla registrada, como en USUM |
| `patch.rare-candy` | XY, ORAS (los dos), SM, USUM | `xy.rare-candy-multiuse` | instalar y retirar |
| `patch.nature-mints`, `patch.nature-mints-icons` | + ORAS, SM | `oras.nature-mints.install`, `oras.nature-mints.icons.install` | SM usa las instrucciones de la séptima generación |
| `patch.persistent-items` | + ORAS, SM | — | el instalador de cada generación |
| `patch.move-relearner` | + SM | — | |
| `map.catch-zone`, `map.trainer-facing`, `map.npc-view`, `map.npc-move`, `map.nurse`, `map.visible-grass`, `map.restore` | + SM | — | mismos límites que en USUM |

`trainers.randomize` admite `Controls.TeamVariants` (2 a 4): los equipos adicionales salen de la semilla `trainer-team/{semilla}/{n}` y el primero es el mismo que sin la opción. La clave solo se escribe cuando se usa.

Comprobaciones: las suites `--profile-*` por familia y `--mechanics3ds-real` con copias de archivos reales. No acreditan el juego.

## Complementos nativos (P1.4-D4-C)

`Profile3dsAddons` ejecuta `patch.player-level-caps`, `patch.nature-mints`, `patch.nature-mints-icons`, `patch.persistent-items`, `patch.alpha-system` y `patch.mega-ability-sync` (61 tipos ejecutables en total; sin ejecutor siguen `template.stats` y `patch.cro-recipes`, que es local). El contador es de tipos con ejecutor, no de variantes acreditadas: las variantes sin acreditación suficiente se bloquean con su motivo (tabla). Usa la arquitectura de D4-A y D4-B sin cambios (`ProfileNativeExecutor`, `ProjectHistory.Divert`, `HistoryRegistryCapture.Capture`, `ProfileEquivalence`, `Preconditions`/`MayWrite`, staging aislado con un único commit, deshacer y rehacer). Cada unidad llama al instalador de producción sobre el staging, con el estado que dejaron las unidades anteriores; la configuración que registra se compara con la declarada (`config-mismatch`) y el ejecutor no escribe nada por su cuenta.

**Configuración.** Igual que D4-B: `Instruction`, `State`, `Requires` y `Parameters` exactos (`config-invalid`). Los instaladores con «Enable» registran `enabled` o `disabled` (Sistema Alfa, Mega Ability Sync, Persistent Items X/Y) y Player Level Caps X/Y registra `enabled` o `removed`. Los valores que el instalador obtiene leyendo el proyecto (hashes de resultado, `Flags`, `CroIntegrityUpdate`, `CroIntegrityInventory`) son resultados: la ejecución los calcula y, si difieren, `config-mismatch`; nunca se copian del perfil.

**Modo CRO.** Player Level Caps (USUM) lleva el modo en `op.Cro` (además del marcador de `Parameters`/`Settings`); Persistent Items (USUM) y Mega Ability Sync, solo en `Parameters.CroIntegrity`. Sin marcador, la operación es anterior a HOTFIX-03 y se reproduce `legacy` (INTEG-CRO-04): solo el CRO, `static.crr` intacto. Con `preventive`, el instalador comprueba antes la integridad y actualiza `static.crr`; una integridad desactualizada se rechaza (`executor-incompatible`), nunca se repara. Los modos que declara la operación (`op.Cro` y los marcadores de `Parameters` y, en Player Level Caps, `Settings`) deben coincidir; si se contradicen, `executor-incompatible` (en `Settings` solo se admite `preventive`: otro valor es `config-invalid`). El modo grabado es el declarado o el de un marcador; sin ninguno, `legacy`. Los ejecutores nativos pasan `op.Cro` a `ProfileEquivalence.Difference`. La normalización del marcador ausente en miembros anidados se limita a `ProfileEquivalence.NestedMarkers`: `Parameters` y `Settings` de Player Level Caps, y `Parameters` de Persistent Items y Mega Ability Sync. Allí, un marcador ausente equivale a `legacy` o al modo declarado en `op.Cro`, nunca a uno escrito distinto. Los demás tipos y miembros conservan la comparación estricta, y la regla de la raíz no cambia. Los parámetros derivados de la actualización (`CroIntegrityUpdate`, `CroIntegrityInventory`) nunca se añaden ni se quitan para forzar la equivalencia. Ningún parámetro de reparación (`IntegrityRepair` y similares) se acepta: las variantes con reparación asistida quedan para D4-D.

**Sin cambios.** Si el instalador confirma el estado pedido, `Unchanged` reconstruye la configuración con lo leído y registra como lecturas los archivos que consultó (dependencias reales aunque no cambien). Una instalación registrada en modo preventivo con `CroIntegrityUpdate` no se puede confirmar sin escribir: esa actualización es resultado de una escritura, así que sobre un proyecto ya instalado da `config-mismatch` (mismo criterio que `Count` en las clases X/Y).

**Seam de pruebas.** `ProfileAddonSeam` (interno, `AsyncLocal`, solo lo fija el runner de pruebas) sustituye los perfiles del Sistema Alfa y de Mega Ability Sync, la identificación del ejecutable de las mentas, el catálogo de imágenes de los iconos y su carpeta local por los sintéticos de las fixtures. Un perfil no puede nombrar ninguno.

| Tipo | Variante | `Instruction` | Servicio | Estado | Escritura (`MayWrite`) | Lecturas | Recursos auxiliares | Integridad | Potencial |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `patch.player-level-caps` | USUM | `Instalar Player Level Caps` | `GamePlayerLevelCapService` | habilitado | `Battle.cro`, `code.bin`, `static.crr` | los escritos | tabla registrada en `Settings.Table` (nunca la predeterminada actual) | `legacy`/`preventive` según el registro | `exact` |
| `patch.player-level-caps` | X, Y | `xy.player-level-caps` | `GameXYPlayerCapsService` | instalar (`enabled`) y retirar (`removed`); ejecutor habilitado, solo admite originales acreditados por su contrato de composición | `code.bin`, ExHeader, cabecera NCCH, CRO, `static.crr` | los escritos | diez caps registrados | la del instalador (reconstruye todos los CRO y la CRR); sin modo CRO | `exact` |
| `patch.nature-mints` | USUM | `usum.nature-mints.install` | `UsumNatureMintService` | habilitado; otro estado distinto de «no instalado» o «instalado» se rechaza | GARC de objetos, `a/1/0/3`, diez `gametext`, `Bag.cro`, `static.crr` | los escritos, `code.bin` | perfil identificado por el SHA-256 normalizado de `code.bin` | la del instalador | `exact` |
| `patch.nature-mints` | X, Y | `xy.nature-mints` (`ProductionEnabled=false`) | `Gen6NatureMintService` | habilitado; el perfil lo instala y nunca cambia `ProductionEnabled` | los del instalador | los escritos | identificado por el instalador; `Profile` solo es evidencia | la del instalador | `exact` |
| `patch.nature-mints-icons` | USUM | `usum.nature-mints.icons.install` | `UsumMintIconService` | habilitado; requiere las mentas instaladas en el staging | `code.bin`, `a/0/6/1` | los escritos | 21 PNG locales de la caché del editor, fijados por `SourceCommit` y por `PngSha256`/`TextureSha256`; nunca se descargan | — | `exact` |
| `patch.nature-mints-icons` | X, Y | `xy.nature-mints.icons` | `Gen6MintIconService` | habilitado; requiere las mentas instaladas en el staging | `code.bin`, `a/0/9/4` | los escritos | los mismos 21 PNG locales, con la conversión de X/Y; el perfil nunca los descarga (el gestor y Batch ofrecen un botón) | — | `exact` |
| `patch.persistent-items` | USUM | `Habilitar Persistent Items` | `GamePersistentItemsService` | habilitado | `Battle.cro`, `static.crr` | los escritos | — | `legacy`/`preventive` según el marcador | `exact` |
| `patch.persistent-items` | X, Y | `xy.persistent-items` | `GameGen6PersistentItemsService` | instalar y retirar; ejecutor habilitado, solo admite originales acreditados | todos los CRO, `static.crr` | los escritos | `TitleId`, `SourceSHA256`, `ResultSHA256` (calculados por la ejecución) | la del instalador | `exact` |
| `patch.alpha-system` | USUM | `usum.rks-unlock` | `GameRksUnlockService` | instalar y retirar | `code.bin` | `code.bin`, cabecera NCCH | catálogo de perfiles del instalador | firmas de origen e instaladas | `exact` |
| `patch.mega-ability-sync` | X, Y | `xy.mega-ability-sync` | `GameGen6MegaAbilitySyncService` | instalar y retirar; solo admite originales acreditados por el contrato de composición; sin prueba en juego | `DllBattle.cro`, los CRO con hashes obsoletos, `static.crr` | los escritos y las dependencias del contrato | protocolo `1` | la del instalador; sin modo CRO | `exact` |
| `patch.mega-ability-sync` | USUM | `Instalar`/`Actualizar`/`Retirar Mega Ability Sync` | `GameMegaAbilitySyncService` | instalar, actualizar y retirar | `Battle.cro`, `static.crr` | `static.crs`, `code.bin` | perfil `Usum` del motor | `legacy`/`preventive` según el marcador; sin reparación | `exact` |

- **Player Level Caps.** La variante X/Y y la Gen7 son instrucciones distintas. En USUM el ejecutor pasa la tabla al servicio y fuerza el registro (`Apply(..., recordManual: true)`): no depende de `DEFINITIVE_BATCH_REPLAY` ni la modifica; el Batch heredado conserva su comportamiento. Otra tabla es otra operación: la capturada debe coincidir con `Flags` (`config-mismatch`). No existe en Sol/Luna.
- **Mentas e iconos.** Son dos operaciones independientes: el instalador de mentas no toca los iconos y los iconos no instalan mentas; el estado de las mentas se comprueba en el staging (un perfil con mentas e iconos planifica y se aplica en ese orden). Las dependencias de los iconos son las huellas que lee el propio servicio (`UsumMintIconService.Consulted`). Incluyen lo que lee la inspección de las mentas, como ExHeader y el inventario CRO (`UsumMintPreview.Reads`), al instalar y al confirmar, y se conservan en el mismo orden en el perfil reconstruido; nunca son precondiciones. La carpeta de iconos no viaja en el perfil; si falta una imagen, es un enlace, supera el tamaño o no coincide con su hash, `executor-incompatible` con el nombre del icono, antes de escribir nada. No se incorporan imágenes ni texturas al perfil.
- **Persistent Items X/Y.** Salvo en la forma portátil, se exige el Title ID registrado (Pokémon X o Y) y el contrato de composición del servicio; no se relaja para aceptar proyectos aleatorizados.
- **Sistema Alfa.** Reproduce solo la mecánica, sin asignar habilidades; no es Multitipo (instrucciones y tipos distintos).
- **Mega Ability Sync.** Solo el motor acreditado y su protocolo `1`; no es Mega desde el inicio ni un aleatorizador de habilidades. Sin reparaciones implícitas.
- **Composición.** Caps, Persistent Items y Mega Ability Sync comparten `Battle.cro` y `static.crr`: cada instalador se valida de nuevo sobre el staging; una segunda unidad incompatible aborta toda la aplicación sin cambios. No se sobrescriben firmas desconocidas.

Comprobaciones: `--profile-native-addons-only` (incluye las comprobaciones de registro de C3, C4, D1, D2, D4-A y D4-B). **Límites.** Player Level Caps y Persistent Items X/Y solo admiten originales acreditados: se prueban sus rechazos, no un caso positivo. Las fixtures USUM son sintéticas (perfiles e imágenes sustitutos por el seam). Sin ROM real ni juego; bytes iguales en fixtures sintéticas no acreditan el resultado en una ROM.

## Canonicalización e integridad

- La codificación `drc-json-1` es la de `HistoryCanonical`. No depende del orden de las propiedades, la sangría ni el escape de las cadenas. El orden de los arrays sí cuenta, y los números conservan su texto literal (`10` ≠ `10.0`). Se aplica al modelo, así que una propiedad opcional ausente y una explícitamente nula son el mismo documento.
- `fingerprint`: la operación sin `fingerprint`.
- `operationsSha256`: el array de operaciones con sus huellas. Cambia si se altera o se mueve una operación. Es la identidad de ejecución (`ProfileOperationsSha256` de la aplicación y de las verificaciones). Con flujos incrustados (P1.4-C1) es la huella de `{ operations, streams }`: cubre también sus definiciones y semillas, de modo que cambiar la semilla de un flujo cambia la identidad de ejecución. Sin flujos sigue siendo la del array, como antes.
- `documentSha256`: el documento sin `integrity`, que es la única propiedad que contiene estas huellas.
- Los contenidos incorporados se verifican por su clave (SHA-256 de sus bytes).
- Las huellas se escriben en hexadecimal en mayúsculas. Se rechaza cualquier otra grafía.
- El lector recalcula todas las huellas y valores derivados y rechaza el documento si no coinciden. Nunca repara.
- Un cambio de codificación exige otra etiqueta.

## Integración transversal (P1.4-D4-D)

D4-D no añade tipos (siguen 61 ejecutables): habilita variantes de tipos ya registrados que dependían de mecánicas nativas o de la integridad CRO/CRR, con los mismos servicios de los editores e instaladores, y deja bloqueadas con diagnóstico las que ningún registro acredita. Comprobaciones: `--profile-native-transversal-only`.

| Variante | Tipo | Familias | Estado | Escritura declarada | Condición |
|---|---|---|---|---|---|
| Aceptar cualquier Pokémon | `trades.accept-any` | US, UM | habilitada | `code.bin` (hook y cueva), tabla `encounterstatic` | firmas del propio servicio (`PreviewTradeAcceptAny`); ya instalado ⇒ sin cambios con aviso |
| `BattlePatch` con código | `template.csv`, `template.authored` (Moves) | XY, ORAS, SM, USUM | habilitada | tabla de movimientos, banco de descripciones y `Battle.cro` / `DllBattle.cro` | firmas y versiones de `GameMoveService`; sin el CRO de combate o con firma desconocida, `executor-incompatible`; `static.crr` u otro CRO, `undeclared-write` |
| Tiendas del estudio Gen7 | `template.authored` (Shops) | SM, USUM | habilitada con el modo registrado | `Shop.cro`, tabla `item`, `static.crr` | el modo es el que registraron las partes que escribieron un CRO o `static.crr` (INTEG-CRO-04); sin modo, `executor-incompatible`; esas partes con modos distintos, o unas con modo y otras sin él, `cro-invalid` |
| Compra única y lista blanca | `shops.presets`, `shops.randomize` (Gen7) | US, UM | habilitada | `Shop.cro`, `item`, `static.crr` y el banco de tiendas de todos los idiomas | lista blanca solo con `SinglePurchase`; el paso, una vez por operación; Sol y Luna, `executor-incompatible` |
| Reparación asistida del Disfraz | `patch.disguise` | US, UM | habilitada solo si la operación registró la autorización | `Battle.cro`, `static.crr` | `RepairIntegrity=1` con `IntegrityRepair`, `IntegrityBattleHeader` e `IntegrityInventory` (y `IntegrityOnly` opcional); reparación de los hashes de `Battle.cro`, de su entrada de `static.crr` o de ambos; parcial o contradictoria, `config-invalid` |
| Otras reparaciones dentro de una instalación | cualquiera | — | bloqueadas | — | `executor-incompatible`: una integridad desactualizada nunca autoriza una reparación |
| Recordador X/Y con reparación asistida | `map.move-reminder` | X, Y | bloqueada | — | el editor regenera la integridad sin una autorización que el historial registre |
| Mega desde el inicio preventiva | `patch.mega-unlock` | USUM | bloqueada | — | ningún instalador la registra ni el servicio la tiene; un marcador CRO declarado, `config-invalid` |

- **Aceptar cualquier Pokémon (USUM).** La configuración es la que registra el editor de estáticos (`Scope` = `All`, sin `Options`). La forma la decide el requisito `game:<familia>` de la operación (sin él, la presencia de `Options`): XY u ORAS sin `Options`, o USUM con ellas, es `config-invalid`, y una forma que no corresponde al proyecto, `executor-incompatible`. No sortea ni admite semilla. Lo que el servicio lee sin cambiar (el hook ya instalado, los registros estáticos intactos) queda como dependencia de lectura.
- **`BattlePatch` con código.** Se ejecuta con `GameMoveService`, como el editor. El CRO de combate se declara como escritura solo si `Settings.BattlePatches` lo pide y existe en el proyecto. Los errores de firma del servicio se traducen a `executor-incompatible` antes de escribir.
- **Tiendas del estudio Gen7.** Historial V3 → Profile V2 toma el modo del diario de la parte (nunca del template, nunca deducido) y lo lleva en `cro`. Al aplicar el perfil, el modo declarado se registra en los parámetros de la entrada cuando la configuración del ejecutor no lo lleva, de modo que el perfil reconstruido declara el mismo. Una parte que escribe un CRO con otro modo, o sin registrar el suyo, da `execution-mismatch`. Ningún otro template admite `cro`.
  - *Un solo modo (R01).* La vista previa de compatibilidad del plan y la ejecución usan el mismo modo efectivo: el declarado en `cro` para las tiendas Gen7 y `legacy` para cualquier otro template; nunca el modo ambiental ni el predeterminado del editor. El ámbito se restaura también ante una excepción. Un template `legacy` sobre un estado que el instalador `legacy` admite y `preventive` rechaza se planifica y se ejecuta; `preventive` sobre una integridad desactualizada sigue rechazándose sin reparar.
  - *Lecturas (R03).* Lo que los instaladores internos leen sin escribirlo (el resto del inventario CRO de la integridad preventiva, la tabla `item`, los bancos de texto) se conserva con su huella. En el editor, cada parte del bloque compuesto guarda las dependencias que el editor describió para su commit. Historial V3 → Profile V2 las convierte en `inputs` del estado inicial; las lecturas de un archivo que una parte anterior escribió son estados intermedios y no se trasladan. Al aplicar el perfil, cada commit desviado al staging aporta la descripción de su editor: `HistoryCapture.DescribeDiverted` solo permite describir, sin cambiar las semillas, entradas ni modos de la reproducción y sin registrar nada. Sus lecturas se comprueban en el staging tal como estaba para esa parte (`VerifiedReads`) y se registran como dependencias, separadas de las precondiciones. Un inventario distinto no bloquea, pero no acredita la reproducción exacta (`InputsMatch` falso).
- **Compra única.** El instalador de `GameMartService` coloca el código y el mensaje de «ya comprado» en el banco de tiendas de cada idioma; sus negativas (`Shop.cro` no verificado, banco ausente) son `executor-incompatible`. La lista blanca registrada es la efectiva tras la operación: se fija solo si difiere de la del staging o si la operación es la lista sola; nunca se recalcula. Un `Shop.cro` sintético no es el ejecutable verificado: el caso positivo queda para P1.4-E.
- **Reparación del Disfraz.** Solo el ejecutor de `patch.disguise` abre la autorización del instalador (`AuthorizeRecordedRepair`), para esa ejecución y dentro del staging; las recetas y Batch siguen sin reparar. Los detalles registrados son resultados que la ejecución debe reproducir, no valores copiados del perfil. Una reparación registrada que el proyecto ya no necesita da `config-mismatch`. `CroIntegrityAssist` y `patch.cro-integrity` no cambian.
  - *Tipos de reparación (R02).* El registro representa todos los resultados del instalador (`GameDisguiseUnlockService.RepairParameters`): solo la entrada de `static.crr` (la cabecera de `Battle.cro` no cambia y sus dos huellas son iguales), solo los hashes internos de `Battle.cro`, o ambos. Cada elemento de `IntegrityRepair` es uno de esos dos, una sola vez. La cabecera cambia exactamente cuando se repararon los hashes del CRO; un registro que dice lo contrario, que repite una reparación o que nombra otra, es `config-invalid`.
- **Negativa general.** `ProfileNativeExecutor` sigue rechazando todo guardado con `IntegrityRepair` salvo el del ejecutor que acredita la reparación registrada por su propia operación.

**Límites.** Fixtures sintéticas:
- La compra única y su lista blanca están integradas en el contrato, pero sin una instalación positiva (requiere el `Shop.cro` verificado). Sus casos de rechazo no acreditan la instalación funcional.
- Los tres tipos de reparación del Disfraz se comprueban con planes de `CroIntegrityAssist` sobre CRO sintéticos y con el registro del propio instalador. El instalador sigue rechazando un `Battle.cro` sin acreditar, así que no hay una reparación positiva ejecutada.
- accept-any USUM se prueba sobre binarios mínimos.

Sin ROM real ni juego (P1.4-E).

## Valores de una ROM analizada

`analysis.values` escribe los valores que cambia una tabla de una ROM analizada (Perfiles → «Crear desde una ROM», [ANALISIS_ROM.md](../3ds-progressive/ANALISIS_ROM.md)). Solo las familias `XY` y `ORAS`; la tabla `tutors`, solo `ORAS`. No sortea: `Rng` es `none`.

| Campo de `Config` | Contenido |
|---|---|
| `Table` | Clave de `AnalysisTable.All`: `moves`, `pokemon`, `evolutions`, `megas`, `learnsets`, `egg-moves`, `items`, `machines`, `encounters`, `statics`, `trades`, `trainers`, `shops`, `field-items`, `pickup` o `type-chart`. |
| `Records`, `Values` | Registros y valores que lleva el contenido. |
| `BaseSha256` | Huella de los valores decodificados de la tabla limpia con la que se comparó. |
| `ValuesSha256` | Contenido incorporado `text/plain`, el único de la operación. |

El contenido tiene una línea por registro, en orden: `id⇥campo=valor⇥campo=valor`, con los campos en orden ordinal. Solo lleva números, nunca nombres ni textos.

- Se rechaza si la tabla del proyecto no es la limpia de `BaseSha256`. Se comprueba al planificar y otra vez sobre la copia de trabajo.
- Escribe con el editor de cada tabla, así que conserva sus validaciones y lo que el editor no interpreta. Los CRO usan la integridad preventiva.
- Los identificadores no dependen de la posición: una zona salvaje es su archivo dentro de la tabla y un objeto del suelo, su archivo y su desplazamiento.

## Lectura estricta

Se rechazan:

- las propiedades desconocidas en cualquier objeto del sobre;
- las propiedades JSON repetidas, también con otra capitalización, que cuenta como desconocida;
- los tipos JSON incorrectos y los obligatorios ausentes o nulos;
- las identidades repetidas;
- los formatos o versiones distintos;
- los tipos o algoritmos desconocidos;
- las estructuras ambiguas: `explicit` sin semilla, semilla en `none` o `derived`, `partial` sin omisiones, `complete` con omisiones o `cro` en un tipo que no lo admite;
- los flujos incrustados que incumplen sus reglas (`stream-invalid`) y `rng.stream` fuera de una operación `shared` de un perfil `dr-seed-1`.

`config` sigue el esquema de su tipo:

- **Abierto** (los tipos del historial hasta que sus conversores lo cierren): conserva literalmente las claves desconocidas, que forman parte de la huella.
- **Cerrado** (`legacy-engine-block`): rechaza las claves no declaradas.

Por encima de 4 MiB, la lectura se rechaza antes de interpretar el documento. La escritura también se rechaza y nombra las tres partes más grandes. Nunca se retira nada.

## Portabilidad

El perfil no transporta ROM, archivos extraídos, tablas resultantes, recursos, textos del juego, blobs de restauración ni rutas locales. La comprobación sigue el esquema, no busca texto:

- **Tipos no portables:** se rechazan `text.*`, `garc.shuffle`, `resource.replace`, `local.restore`, `map.restore` y `patch.cro-recipes`. (`map.restore` con su edición puede simplificarse al crear el perfil desde el historial; ver «Mapas»). `global-template.apply` entra como `legacy-engine-block`.
- **Contenidos incorporados:** solo `text/csv`, `text/plain` y `application/json`.
- **Configuración**, en cualquier nivel:
  - las claves `contentBase64`, `bytes`, `blob`, `restoreBlob`, `originalBytes`, `projectRoot`, `romPath`, `outputPath` y `fullPath` se rechazan;
  - las claves `path`, `file`, `filePath` y `sourcePath` solo admiten rutas relativas, sin unidad, raíz, `~` ni `..`.
- **Precondiciones** `record` y `file`: solo admiten rutas relativas.
- El texto libre (descripción, notas) no se rechaza aunque parezca una ruta.

## Contenidos incorporados

La clave es el SHA-256 de los bytes, en mayúsculas.

- Sin `encoding`, los bytes son el UTF-8 de `text`.
- Con `encoding: "base64"` (P1.4-B), `text` es su Base64 canónico. Solo se usa para bytes que no son texto UTF-8 válido: un mismo contenido tiene una sola grafía. Cualquier otra codificación se rechaza.

Una configuración no contiene los bytes: una **referencia de contenido** `{ "embeddedSha256": "<SHA-256>" }` ocupa el lugar del campo y debe figurar en `embedded` de la operación. Solo puede ser el valor de un campo de contenido histórico (`Content`, `ContentBase64`, `Csv`, `CsvBase64`, `TemplateCSV`, `TemplateCSVBase64`), a cualquier profundidad. En otro campo o como elemento de un array se rechaza (`config-invalid`), porque ningún formato podría restaurarla. En los tipos heredados, `embedded` de la operación es exactamente el conjunto de sus referencias. Las claves de contenido no portables (`contentBase64` y similares) solo se admiten con una referencia.

## Formatos anteriores (P1.4-B)

La conversión es documental: bytes de entrada, documento de salida. No abre proyectos, no lee los archivos que nombra una receta, no ejecuta ni randomiza nada. Código: `ProfileV2Converter` y `ProfileV2Legacy` (`ProfileV2Conversion.cs`).

| Uso | API |
| --- | --- |
| Global Template v1 → Profile V2 | `ProfileV2Converter.FromGlobalTemplate(bytes, opciones)` |
| Profile V1 → Profile V2 | `ProfileV2Converter.FromProfileV1(bytes, opciones)` |
| Profile V2 → Global Template v1 | `ProfileV2Converter.ToGlobalTemplate(perfil)` |
| Semilla de la ROM `i` de un flujo heredado | `ProfileV2Legacy.RunSeed(seed, i, sorteo)` |

Las opciones fijan la hora (`UtcNow`), la familia (solo para una receta `Game: "ANY"`), un nombre alternativo y la versión de la aplicación. El resultado lleva el documento sellado y sus `Notes`: lo que la conversión tuvo que decir. Nunca omite algo en silencio.

**Determinismo.**
- Las identidades se derivan del SHA-256 de los bytes de origen.
- El documento completo depende también de las opciones: `UtcNow` fija `modifiedUtc` (y `createdUtc` si el origen no tiene fecha). La familia y el nombre también influyen.
- Los mismos bytes con las mismas opciones dan el mismo documento. Las operaciones y su huella no dependen del reloj.

### Global Template v1

La receta debe ser válida tal cual para el motor (`GlobalTemplateDocument.Parse`): versión, juego, acciones únicas, operaciones manuales, secuencia y nombres de assets. No se repara nada.

- **Clásica** (sin secuencia): un `legacy-engine-block` si hay acciones del motor (todo lo que no sea `manual-edits.apply` ni el marcador). Después, su fase manual: los valores exactos y cada operación manual en el orden de la lista, con `step` del bloque, `phase: "base"` y `dependsOn` del bloque. Esa fase se ejecuta dentro de la pasada del motor, antes de sus finalizadores.
- **Solo operaciones** (sin acciones del motor): no hay bloque. El resto de la receta debe ser el marco vacío. Si configura algo más (`RandSettings`, `Trainer`, nodos nativos, assets…), se rechaza (`legacy-settings-without-actions`) en lugar de perderlo. `SavedUtc`, `ActionCoverageVersion`, `PartialSnapshot`, `HistoryCoverage` y `NativeOnly` se mencionan en las notas. `NativeOnly` es la marca booleana de receta nativa completa (`NativeRecipeCompletion`) que Preview 4 guardaba también en recetas de solo operaciones; con otro valor se rechaza.
- **Ordenada** (`ProgressiveApp.Sequence` versión 1 con `recipe.ordered-sequence`): cada paso, en su orden.
  - Un paso `operations` produce sus operaciones en el orden de `Keys`, con `phase: "sequence"`, su propio `step` y sin dependencias.
  - El paso `actions` produce el bloque y su fase base (las operaciones que ningún paso nombra).
  - Se conservan las operaciones anteriores, internas y posteriores al bloque, las repetidas y sus `Key`. No se deduplica nada.
  - Una referencia rota o repetida, una versión desconocida, un paso desconocido, dos pasos de acciones o una operación no reconocida se rechazan (`sequence-invalid`, `recipe-invalid`).
  - Una secuencia sin paso para las acciones de la receta (solo `rng.seed`) también se rechaza (`sequence-unrepresentable`).
- **Operaciones no seleccionadas:** sin `manual-edits.apply`, las operaciones manuales no se ejecutan. Quedan como datos inertes en la receta del bloque y no se convierten en operaciones.

Lo que un perfil no puede llevar sale con las reglas de Profile V1: recursos, textos del juego, templates sin contenido y Batch sin su CSV. Cada salida se declara en `coverage.omitted`. A diferencia del exportador V1, el orden de las operaciones se conserva. Una ruta local en cualquier valor se rechaza (`not-portable`).

### Flujo heredado y semillas

Una receta v1 tiene un único flujo `Util.Rand`. Se siembra una vez por ROM y lo consumen, en este orden, el motor (orden técnico fijo) y cada fase manual. Cada fase hace un sorteo `Random32` y sus operaciones derivan su semilla de ese sorteo y de su `Key`. Por eso se conservan las `Key` y la división en pasos (`step`). El flujo no se reparte en generadores independientes: las operaciones heredadas usan `rng.mode: "shared"`.

| Receta | `seed` | Semilla de la ROM `i` (`RunSeed`) |
| --- | --- | --- |
| `Game: "XY"` con `rng.seed` | `xy-v1`, `fixed`, `master` = su `value` (0–2147483647) | `(master + i·0x9E3779B9) mod 2^31` |
| `Game: "XY"` sin `rng.seed` | `xy-v1`, `per-run` | el sorteo de la ROM sin su bit de signo |
| Cualquier otra (ORAS, SM, USUM, `ANY`) | `legacy-int32`, `per-run` | el sorteo de la ROM tal cual, negativas incluidas |

- Es la aritmética de `Gen6MintExecutionContract.SeedForRom` (Batch de Preview 4). La suite la compara con esa función y con vectores fijos.
- `xy-v1` no se sustituye por `dr-seed-1`. Una semilla `legacy-int32` negativa nunca se convierte en positiva.
- Fuera de X/Y, Batch no usa `rng.seed`: la acción se conserva en el bloque y una nota lo indica.
- `Game: "ANY"` es `legacy-int32` también en un proyecto X/Y, y vuelve como `ANY`.
  - El motor no admite modificaciones manuales en una receta `ANY`, así que una receta `ANY` solo manual se rechaza tal cual (`recipe-invalid`).
  - Un perfil X/Y sin bloque procede de `Game: "XY"` y es `xy-v1`. El lector rechaza uno sin bloque con `legacy-int32`: no se deriva xy-v1 por haber perdido el marco.
- La ausencia de semilla se conserva como `per-run`: no se inventa una maestra.
- Un `rng.seed` de X/Y que Batch rechaza (negativo, con signo o fuera de rango) hace fallar la conversión (`seed-invalid`): no se inventa otra semilla.
- `value` se conserva tal cual en el bloque (`"007"` sigue siendo `"007"`; la maestra es `7`).

El lector comprueba la coherencia:

- `xy-v1` si y solo si la receta es de `Game: "XY"`;
- `fixed` si y solo si el bloque tiene `rng.seed` con ese valor;
- un solo bloque;
- la fase base, tras el bloque y dependiente de él;
- pasos que nunca retroceden;
- `Key` únicas;
- solo tipos heredados.

**Reproducción:** como máximo `seeded` con `xy-v1` fijo y `rules` en los demás casos. Una conversión nunca acredita `exact` ni añade verificaciones.

### Contenidos

Se extraen a `embedded` los campos de contenido de los contratos históricos, en cualquier nivel:

- `Content` y `ContentBase64` (assets);
- `Csv` y `CsvBase64` (templates CSV, Batch y sus instantáneas);
- `TemplateCSV` y `TemplateCSVBase64` (parámetros del historial).

Cada campo se sustituye por su referencia. Los bytes no cambian: un texto queda como texto y un binario como Base64 canónico. Se deduplican los contenidos idénticos por SHA-256, nunca las operaciones.

- Un contenido que no coincide con su `Sha256` (o `Source.Sha256`) hermano se rechaza (`content-altered`), y un Base64 inválido también (`content-invalid`).
- Un asset sin contenido sigue siendo una dependencia por nombre y SHA-256. Se declara como omisión de su operación (`dependency:<archivo>`) y nunca se sustituye por un archivo instalado.
- Al importar un archivo (`ProfileLibrary.ImportFile`), un asset sin contenido se incorpora si junto al archivo, o en sus carpetas `custom_balance_templates` o `Templates`, está el mismo archivo con el mismo SHA-256 (`ProfileV2ConversionOptions.Asset`). También se busca en el paquete opcional incluido con la aplicación (`plantillas-opcionales/eris-ultranova`), solo si su SHA-256 coincide. Es el mismo buscador que usa guardar la receta (`OptionalTemplates.FindAsset`). Las identidades siguen derivándose de los bytes del archivo de origen, que solo se lee; cualquier otro archivo se ignora y el asset sigue como dependencia. Los templates creados que la receta guarda solo en una carpeta `.assets` junto a ella se copian en `Payload.Template` de su operación si el archivo `<SHA-256>.bin` coincide y se relee con ese mismo SHA-256; si no, quedan como omisión `authored-template` y la cobertura es parcial.
- El límite de 4 MiB se mantiene.

### Integridad CRO/CRR

El marcador `CroIntegrity: "preventive"` de una operación manual se conserva en su `operation` y se refleja en `cro: preventive`. Sin marcador, la operación queda heredada (sin `cro`). Un marcador desconocido se rechaza. El lector exige que `cro` y el marcador coincidan: nunca se convierte una receta antigua a integridad preventiva. Un bloque no admite `preventive`, porque Global Template v1 no tiene ese modo en el motor. No se ejecuta ninguna reparación.

### Profile V1

Se lee con su lector (huella `recipeSha256` comprobada antes de nada, secciones, contenido admitido) y su receta se convierte como un Global Template.

- Se conservan nombre, autor, descripción, fecha (`createdUtc`, también en `sourceCreatedUtc`), generador (`sourceGenerator`) y juego.
- Cada operación recibe los requisitos de su sección (`actions/*` y `options/*` en el bloque; `manual/<tipo>` en sus operaciones), también los que esta versión no deriva. Un requisito sin forma en Profile V2 se rechaza (`requires-unrepresentable`).
- Las secciones se convierten en `section`: `manual.<tipo>` y `manual.personal-fields`. Las de acciones se recalculan desde el bloque.
- `omitted` pasa a `coverage.omitted` como `qué (número)` con su motivo. Un perfil V1 `partial` sin omisiones sigue parcial.
- `dependencies` es copia de los assets de la receta y no se duplica.

### Exportación a Global Template v1

Solo cuando el perfil es representable sin cambiar su semántica:

- flujo heredado;
- un bloque como máximo;
- fases en sus pasos;
- la misma semilla;
- contenidos restaurados con sus bytes;
- sin `cro` preventivo en el bloque;
- todos los juegos de la familia: una receta v1 no distingue juegos dentro de ella, así que un perfil limitado a una parte se rechaza;
- requisitos exactamente iguales a los que la receta resultante impone al ejecutarse, ni más ni menos:
  - siempre el juego;
  - `patch:player-level-caps` en `playercaps`, cuyo instalador lo exige;
  - `patch:nature-mints` en el bloque solo si su `Gen7MintItems` incluye las mentas, porque esa política se niega a ejecutarse sin el parche;
- solo las omisiones que la propia receta declara: las notas de su `HistoryCoverage` y los assets sin contenido, que siguen en la receta como dependencias. Cualquier otra, de portabilidad, de Profile V1 o añadida, haría parecer completa la receta;
- ninguna referencia interna sin resolver.

La secuencia se reconstruye solo si hay fases fuera de la del bloque. Una receta clásica vuelve idéntica en forma canónica; una ordenada, con el mismo plan de ejecución.

Todas las configuraciones se restauran enteras: parámetros de acciones, `RandSettings`, assets, `MasterBatches` y operaciones. La fase manual vuelve en su orden efectivo: los valores exactos y luego las operaciones en el orden del perfil.

Cualquier otro caso se rechaza con `export-not-representable` y su motivo:
- `dr-seed-1`;
- un subconjunto de juegos;
- un requisito de más o de menos;
- una omisión que no se puede declarar;
- un contenido binario en un campo de texto;
- una referencia sin resolver;
- una receta resultante no válida. Nunca se retira una operación. No existe exportación a Profile V1.

## Gestor de perfiles

La sección Perfiles ([GESTOR_PERFILES.md](../3ds-progressive/GESTOR_PERFILES.md)) es la interfaz de este contrato: guarda perfiles en una biblioteca local, importa los formatos anteriores con sus conversores, edita solo lo que este contrato permite (datos, títulos, política de semilla, regeneración explícita y retirada declarada como omisión) y planifica, aplica, deshace y rehace con `ProfileRunner`. No hay otro motor.

## Cobertura y reproducción

Son ejes independientes:

- **Cobertura:** `complete` si no hay omisiones en el documento ni operaciones parciales. Cada omisión conserva qué se omitió y por qué.
- **Reproducción:** `exact`, `seeded`, `rules` o `none`, por operación. Su valor no puede superar el máximo del tipo, y un generador global no admite `exact`. La del perfil es la mínima de sus operaciones.

Es siempre capacidad potencial. Las `verifications` son declaraciones de una comparación de salidas. Cada una registra:

- `exact`;
- las exclusiones `ncsd-initialdata-v1`;
- las `operationsSha256` comparadas;
- la semilla maestra y la ROM;
- los manifiestos de entrada y salida;
- la fecha.

Se conservan y se validan, pero nunca acreditan. Un perfil importado no adquiere reproducción exacta por declararla ni por tener huellas válidas. La comprobación de esas declaraciones queda para P1.4-E.

## API

| Uso | API |
| --- | --- |
| Leer bytes o un archivo, sin escribir nada | `ProfileV2.Read(bytes)` y `ProfileV2.Load(path)` |
| Calcular los valores derivados y escribir solo el archivo indicado | `ProfileV2.Seal`, `ProfileV2.Write` y `ProfileV2.Save(path)` (extensión `.drprofile.json`; temporal y reemplazo atómico) |
| Duplicar | `ProfileV2.Duplicate` |
| Obtener la semilla de una operación | `ProfileV2.Resolve(perfil, operación, semilla de la ejecución, ROM)`, que devuelve el `RngContext`. Con `fixed` se rechaza otra semilla maestra. |
| Obtener la semilla de un flujo heredado incrustado | `ProfileV2.StreamContext(perfil, flujo)` |
| Consultar las cinco respuestas de una operación | `ProfileV2.Status` |
| Comprobar una selección parcial (conflictos y dependencias obligatorias) | `ProfileV2.SelectionProblem` |
| Obtener la aplicación en el historial | `ProfileV2.Application` |

Ninguna de estas funciones abre ni modifica un proyecto.

| Uso (P1.4-C2) | API |
| --- | --- |
| Planificar sin escribir nada | `ProfileRunner.Plan(perfil, sesión, opciones, ejecutores)` → `ProfilePlan` |
| Ejecutar un plan ejecutable | `ProfileRunner.ExecuteAsync(plan, sesión, cancelación)` → `ProfileRunReport` |
| Deshacer o rehacer una aplicación completa | `ProfileRunner.Undo(sesión, aplicación)` y `ProfileRunner.Redo(sesión, aplicación)` |
| Registrar ejecutores | `ProfileExecutorRegistry` (`Default`: `ProfileLegacyExecutor` y `Profile3dsExecutors`; `With` añade ejecutores para otros tipos en otro registro, sin tocar el de producción) |
